import * as THREE from 'three';

/**
 * 高级程序化车漆（three r180 / MeshPhysicalMaterial，无外部美术资源）。
 *
 * 分层思路：
 *   底漆层  = PBR 金属漆 + 金属片(flake) + 细划痕
 *   清漆层  = 独立 clearcoatNormal + fresnel 边缘锐化（只改粗糙度，不注入能量）
 *
 * 过曝防线：
 *   - 无 emissive；所有高光来自 PBR 直接光 + scene.environment 的 IBL。
 *   - 不手动做 tonemapping / colorspace，交给渲染管线的 ACESFilmic + OutputPass 单次处理。
 *   - flake 只抬金属 F0 且 clamp 到 1；清漆 fresnel 只收窄反射锥，不凭空加光。
 *
 * 动画说明：无需 update(dt)。flake 的闪烁由「视角 vs 随机薄片法线」实时计算，
 * 相机/车身一动就自然闪烁；划痕与橘皮是静态表面属性。零每帧 CPU 开销，
 * 且 flake 单元取局部坐标，车身移动时纹理不会在漆面上"游动"。
 *
 * ── SOTA 对比说明（经 GitHub / 论文 / 引擎文档查证）────────────────────
 * 1) 清漆分层：直接采用 glTF KHR_materials_clearcoat 规范（IOR 1.5 → F0=0.04，
 *    weight*Fresnel(N·V) 混合，base 按 1-Fc 衰减）与 Filament §4.9 的
 *    GGX + Kelemen + Schlick 第二 lobe；three.js MeshPhysicalMaterial 原生即此实现。
 *    优于"把高光颜色直接加到 diffuse"的朴素做法（后者不守恒、必过曝）。
 *    来源：github.com/KhronosGroup/glTF/.../KHR_materials_clearcoat、
 *          google.github.io/filament/Filament.html#materialsystem/clearcoatmodel
 * 2) 分层 flake：Oat/Tatarchuk/Isidoro《Layered Car Paint Shader》确立"高频 flake
 *    normal 放底漆、清漆保持光滑"的双层结构；UE 的 Clear Coat Bottom Normal、
 *    three.js 官方 clearcoat 示例同构。优于单层法线糊满两层导致"清漆也在闪"。
 *    来源：chrisoat.com/papers/Oat-Tatarchuk-Isidoro-Layered_Car_Paint_Shader_Print.pdf
 * 3) 时间稳定性：Günther et al. VMV2005 与 Yan et al. SIGGRAPH2014(P-NDF) 都指出
 *    像素足迹内薄片数过多时必须退化为统计 BRDF，否则远距离闪烁(aliasing)。
 *    本实现用 fwidth(vCpLocalPos) 做距离 LOD 淡出，优于"永远满强度闪"的廉价做法。
 *    来源：sci.utah.edu/~wald/Publications/2005/CarPaint/carpaint.pdf、
 *          rgl.epfl.ch/publications/Yan2014Rendering
 * 4) flop 颜色旅行：GT7(SIGGRAPH 2023/2025) 与 Godot/Unity HDRP 都把随视角变化的
 *    第二底色放在 effect-pigment 层，用 pow(1-N·V,k) 混合；本实现提供 flopColor/
 *    flopStrength。优于只有"固定底色 + 白高光"的塑料感做法。
 *    来源：cdn.polyphony.co.jp/SIGGRAPH2023_RenderingTechBehindGT7.pdf、
 *          docs.unity3d.com/Packages/com.unity.render-pipelines.high-definition
 * 5) 珍珠/云母：开放 iridescence（薄膜干涉）入口，对应 three.js/Filament/Unity 的
 *    iridescence 模型。GT7 用分光光度计 + Mitsuba3 拟合 >5000 种车漆；本项目无
 *    测量数据，故不伪装成 measured-paint，但保留数据接入点。
 *    来源：blog.selfshadow.com/publications/s2025-shading-course/pdi/
 * ──────────────────────────────────────────────────────────────────────
 */

const DEFAULTS = {
  color: 0x7a1620,
  metalness: 0.3,
  roughness: 0.55,
  clearcoat: 1.0,
  clearcoatRoughness: 0.12,
  envMapIntensity: 0.5,
  flakeScale: 85.0,        // 每世界单位的金属片格子数（片径约 1.2cm）
  flakeIntensity: 0.45,    // flake 对底漆 F0 的最大抬升（flake 本身是金属，不随整体 metalness 缩放）
  flakeJitter: 1.15,       // 薄片法线相对表面法线的随机倾斜幅度
  scratchIntensity: 0.16,  // 底漆微划痕扰动幅度
  clearcoatRim: 0.65,      // 掠射角清漆锐化强度（0=关闭）
  flopColor: 0xa82934,     // 掠射角底色（effect pigment 颜色旅行）
  flopStrength: 0.18,      // 默认很轻，避免给 livery 白条染色过重
  flopExponent: 3.0,       // pow(1-N·V, k)
  iridescence: 0.0,        // >0 打开珍珠/云母薄膜干涉（three.js 原生）
};

const CACHE_KEY = 'apex-car-paint-v2';

/* ------------------------------------------------------------------ *
 * 程序化法线贴图（Canvas 生成，线性色彩空间，高 repeat）
 * ------------------------------------------------------------------ */

function makeCanvasTexture(size, paint) {
  const canvas = document.createElement('canvas');
  canvas.width = canvas.height = size;
  const ctx = canvas.getContext('2d');
  paint(ctx, size);
  const tex = new THREE.CanvasTexture(canvas);
  tex.wrapS = tex.wrapT = THREE.RepeatWrapping;
  tex.colorSpace = THREE.NoColorSpace; // 法线数据是线性的，不能走 sRGB 解码
  tex.anisotropy = 8;
  tex.needsUpdate = true;
  return tex;
}

/** 金属底漆的 flake 法线贴图：约 18% 像素是倾斜薄片，其余接近平整。 */
export function createFlakeNormalMap(size = 256) {
  const tex = makeCanvasTexture(size, (ctx, s) => {
    const img = ctx.createImageData(s, s);
    const d = img.data;
    for (let i = 0; i < s * s; i++) {
      let nx, ny;
      if (Math.random() < 0.18) {
        const a = Math.random() * Math.PI * 2;
        const r = 0.25 + Math.random() * 0.40;
        nx = Math.cos(a) * r;
        ny = Math.sin(a) * r;
      } else {
        nx = (Math.random() - 0.5) * 0.035;
        ny = (Math.random() - 0.5) * 0.035;
      }
      const nz = Math.sqrt(Math.max(0.4, 1 - nx * nx - ny * ny));
      const o = i * 4;
      d[o]     = (nx * 0.5 + 0.5) * 255;
      d[o + 1] = (ny * 0.5 + 0.5) * 255;
      d[o + 2] = nz * 255;
      d[o + 3] = 255;
    }
    ctx.putImageData(img, 0, 0);
  });
  tex.repeat.set(56, 56);
  tex.name = 'carPaint.flakeNormal';
  return tex;
}

/** 清漆微扰法线：极浅"橘皮"波纹，用来打散镜面峰（减轻白团），不是颗粒感。 */
export function createClearcoatNormalMap(size = 256) {
  const tex = makeCanvasTexture(size, (ctx, s) => {
    const img = ctx.createImageData(s, s);
    const d = img.data;
    for (let y = 0; y < s; y++) {
      for (let x = 0; x < s; x++) {
        const o = (y * s + x) * 4;
        const wave = Math.sin(x * 0.21 + Math.cos(y * 0.13) * 1.7) * 0.5
                   + Math.sin(y * 0.17) * 0.5;
        const nx = wave * 0.035 + (Math.random() - 0.5) * 0.010;
        const ny = wave * 0.022 + (Math.random() - 0.5) * 0.010;
        const nz = Math.sqrt(Math.max(0.5, 1 - nx * nx - ny * ny));
        d[o]     = (nx * 0.5 + 0.5) * 255;
        d[o + 1] = (ny * 0.5 + 0.5) * 255;
        d[o + 2] = nz * 255;
        d[o + 3] = 255;
      }
    }
    ctx.putImageData(img, 0, 0);
  });
  tex.repeat.set(18, 18);
  tex.name = 'carPaint.clearcoatNormal';
  return tex;
}

/* ------------------------------------------------------------------ *
 * GLSL 注入
 * ------------------------------------------------------------------ */

const FRAG_PARS = /* glsl */`
uniform float uCpFlakeScale;
uniform float uCpFlakeIntensity;
uniform float uCpFlakeJitter;
uniform float uCpScratchIntensity;
uniform float uCpClearcoatRim;
uniform vec3  uCpFlopColor;
uniform float uCpFlopStrength;
uniform float uCpFlopExponent;
varying vec3 vCpLocalPos;

// Dave Hoskins 的无纹理 3D hash，用于稳定的 per-cell 随机薄片朝向。
vec3 cpHash33(vec3 p3) {
  p3 = fract(p3 * vec3(0.1031, 0.1030, 0.0973));
  p3 += dot(p3, p3.yxz + 33.33);
  return fract((p3.xxy + p3.yxx) * p3.zyx);
}
`;

// 注入点：#include <normal_fragment_maps> 之后。
// 此时 normal 已是法线贴图扰动后的视空间法线，vViewPosition 指向相机。
// 只扰动底漆 normal；clearcoatNormal 源自 nonPerturbedNormal，不受影响。
const FRAG_SCRATCH = /* glsl */`
{
  vec3 cpV = normalize( vViewPosition );
  float cpGrazing = smoothstep( 0.42, 0.90, 1.0 - abs( dot( normal, cpV ) ) );
  // 沿车身长度(local Z)拉伸的极细条纹：只在斜视角显形。
  float cpLine = vCpLocalPos.x * 235.0 + vCpLocalPos.y * 188.0;
  float cpScratch = sin( cpLine ) * 0.65 + sin( cpLine * 2.31 + 1.7 ) * 0.35;
  // 像素足迹已覆盖多条划痕时淡出，避免远距离摩尔纹/闪烁（Günther/P-NDF 的统计退化）。
  float cpScratchFoot = length( fwidth( vCpLocalPos.xy ) ) * 235.0;
  float cpScratchLod = 1.0 - smoothstep( 0.7, 2.5, cpScratchFoot );
  normal = normalize( normal + vec3( cpScratch, cpScratch * 0.28, 0.0 )
                    * ( uCpScratchIntensity * cpGrazing * cpScratchLod ) );
}
`;

// flop（随视角变化的效应颜料底色）：注入点同在 normal_fragment_maps 之后，
// 此时 diffuseColor 仍是 basecoat 颜色、normal 已是扰动后的视空间法线。
const FRAG_FLOP = /* glsl */`
{
  float cpFlopF = pow( 1.0 - saturate( dot( normal, normalize( vViewPosition ) ) ),
                       uCpFlopExponent );
  diffuseColor.rgb = mix( diffuseColor.rgb, uCpFlopColor,
                          cpFlopF * uCpFlopStrength );
}
`;

// 注入点：#include <lights_physical_fragment> 之后，此时 material.* 已就绪。
const FRAG_LAYERS = /* glsl */`
// 清漆：掠射角处收窄反射锥，得到干净的 fresnel 边缘高光。
// 只改 roughness，不增加任何辐射能量 —— ACESFilmic 下不会过曝。
#ifdef USE_CLEARCOAT
{
  vec3 cpVcc = normalize( vViewPosition );
  float cpFres = pow( 1.0 - saturate( dot( clearcoatNormal, cpVcc ) ), 5.0 );
  material.clearcoatRoughness = mix(
    material.clearcoatRoughness,
    max( material.clearcoatRoughness * 0.55, 0.0525 ),
    cpFres * uCpClearcoatRim
  );
}
#endif

// 金属片：随机薄片法线正对视线时才闪。只抬底漆层的 F0；
// 清漆层有独立的 clearcoatF0/F90，因此不会出现"清漆也在闪"。
// 薄片本身是铝质颗粒，故不按整体 metalness 缩放，但严格限制在 basecoat 层。
{
  vec3 cpCell = floor( vCpLocalPos * uCpFlakeScale );
  vec3 cpRnd = cpHash33( cpCell );
  float cpActive = step( 0.56, cpRnd.z ); // 约 44% 的格子含可反光薄片
  vec3 cpFacet = normalize( normal + ( cpRnd - 0.5 ) * uCpFlakeJitter );
  vec3 cpVf = normalize( vViewPosition );
  // 一个像素覆盖 >1 个薄片时退化为平均响应，消除远距离闪烁（时间稳定性）。
  float cpFlakeFoot = length( fwidth( vCpLocalPos ) ) * uCpFlakeScale;
  float cpFlakeLod = 1.0 - smoothstep( 0.7, 2.5, cpFlakeFoot );
  float cpGlint = cpActive * pow( saturate( dot( cpFacet, cpVf ) ), 18.0 )
                  * cpFlakeLod;
  material.specularColor = min(
    material.specularColor + vec3( cpGlint * uCpFlakeIntensity ),
    vec3( 1.0 )
  );
}
`;

function injectCarPaint(shader, u) {
  shader.uniforms.uCpFlakeScale       = u.flakeScale;
  shader.uniforms.uCpFlakeIntensity   = u.flakeIntensity;
  shader.uniforms.uCpFlakeJitter      = u.flakeJitter;
  shader.uniforms.uCpScratchIntensity = u.scratchIntensity;
  shader.uniforms.uCpClearcoatRim     = u.clearcoatRim;
  shader.uniforms.uCpFlopColor        = u.flopColor;
  shader.uniforms.uCpFlopStrength     = u.flopStrength;
  shader.uniforms.uCpFlopExponent     = u.flopExponent;

  shader.vertexShader = shader.vertexShader
    .replace('#include <common>', '#include <common>\nvarying vec3 vCpLocalPos;')
    .replace('#include <begin_vertex>', '#include <begin_vertex>\nvCpLocalPos = position;');

  shader.fragmentShader = shader.fragmentShader
    .replace('#include <common>', '#include <common>\n' + FRAG_PARS)
    .replace('#include <normal_fragment_maps>',
             '#include <normal_fragment_maps>\n' + FRAG_SCRATCH + '\n' + FRAG_FLOP)
    .replace('#include <lights_physical_fragment>', '#include <lights_physical_fragment>\n' + FRAG_LAYERS);
}

/* ------------------------------------------------------------------ *
 * 对外接口
 * ------------------------------------------------------------------ */

/**
 * 创建高级车漆材质。返回标准 MeshPhysicalMaterial，可直接用于现有 add() 流程。
 *
 * @param {Object}  opts
 * @param {number}  opts.color             底色（无 liveryTexture 时生效），默认 0x7a1620
 * @param {Texture} opts.liveryTexture     贴花/拉花贴图；传入时 color 自动置白避免双重染色
 * @param {number}  opts.flakeScale        金属片密度（每世界单位格子数）
 * @param {number}  opts.clearcoatRoughness 清漆粗糙度，默认 0.12
 * @returns {THREE.MeshPhysicalMaterial}
 */
export function createCarPaint(opts = {}) {
  const {
    color = DEFAULTS.color,
    liveryTexture = null,
    metalness = DEFAULTS.metalness,
    roughness = DEFAULTS.roughness,
    clearcoat = DEFAULTS.clearcoat,
    clearcoatRoughness = DEFAULTS.clearcoatRoughness,
    envMapIntensity = DEFAULTS.envMapIntensity,
    flakeScale = DEFAULTS.flakeScale,
    flakeIntensity = DEFAULTS.flakeIntensity,
    flakeJitter = DEFAULTS.flakeJitter,
    scratchIntensity = DEFAULTS.scratchIntensity,
    clearcoatRim = DEFAULTS.clearcoatRim,
    flopColor = DEFAULTS.flopColor,
    flopStrength = DEFAULTS.flopStrength,
    flopExponent = DEFAULTS.flopExponent,
    iridescence = DEFAULTS.iridescence,
    flakeNormalMap = null,
    clearcoatNormalMap = null,
  } = opts;

  const uniforms = {
    flakeScale:       { value: flakeScale },
    flakeIntensity:   { value: flakeIntensity },
    flakeJitter:      { value: flakeJitter },
    scratchIntensity: { value: scratchIntensity },
    clearcoatRim:     { value: clearcoatRim },
    flopColor:        { value: new THREE.Color(flopColor) },
    flopStrength:     { value: flopStrength },
    flopExponent:     { value: flopExponent },
  };

  const material = new THREE.MeshPhysicalMaterial({
    color: liveryTexture ? 0xffffff : color,
    map: liveryTexture || null,
    metalness,
    roughness,
    clearcoat,
    clearcoatRoughness,
    envMapIntensity,
    normalMap: flakeNormalMap || createFlakeNormalMap(),
    normalScale: new THREE.Vector2(0.14, 0.14),
    clearcoatNormalMap: clearcoatNormalMap || createClearcoatNormalMap(),
    clearcoatNormalScale: new THREE.Vector2(0.05, 0.05),
    // 珍珠/云母薄膜干涉（默认关闭；>0 打开，走 three.js 原生 iridescence）。
    iridescence,
    iridescenceIOR: 1.3,
    iridescenceThicknessRange: [100, 400],
    // 不设置 emissive：高光全部走 PBR + envMap，交给场景单次 ACESFilmic 色调映射。
  });

  material.name = 'CarPaint';
  material.onBeforeCompile = (shader) => injectCarPaint(shader, uniforms);
  material.customProgramCacheKey = () => CACHE_KEY;
  // 暴露 uniforms 供外部微调（无需重编译）；静态材质，不提供 update(dt)。
  material.userData.carPaint = { uniforms };

  return material;
}
