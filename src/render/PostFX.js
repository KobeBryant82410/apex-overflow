import * as THREE from 'three';
import { EffectComposer } from 'three/addons/postprocessing/EffectComposer.js';
import { RenderPass } from 'three/addons/postprocessing/RenderPass.js';
import { UnrealBloomPass } from 'three/addons/postprocessing/UnrealBloomPass.js';
import { ShaderPass } from 'three/addons/postprocessing/ShaderPass.js';
import { OutputPass } from 'three/addons/postprocessing/OutputPass.js';
import * as EnvModule from './Environment.js';

/**
 * 电影级后处理管线（Atmosphere 版）：
 *   RenderPass -> AtmospherePass -> ColorGrade(占位, main.js 会替换为 ColorGrade.js) -> UnrealBloomPass -> OutputPass
 *
 * 所有中间效果都在线性 HDR 空间完成；色调映射与 sRGB 转换统一交给末尾的
 * OutputPass（它从 renderer 读取 ACESFilmicToneMapping / outputColorSpace）。
 *
 * AtmospherePass（新增，读场景深度 tDepth）：
 *   1. 大气透视（air perspective）：按「真实距离 + 高度衰减」把远处的地/树/山
 *      渐进染成地平线天色；朝太阳方向按 Mie 前向散射相位转暖变亮
 *      （Wenzel 2006 exponential height fog + Henyey-Greenstein 相函数思想）。
 *   2. 贴地薄雾：低洼处额外一层暖/冷雾，随距离累积。
 *   3. 体积光柱（god rays）：屏幕空间径向采样（Mitchell 2007 GPU Gems 3），
 *      用深度把天空与遮挡物分开，树冠缝隙里漏出光柱。
 *   4. 太阳眩光（glare/veiling glare）：按视线与太阳夹角的多级角向光晕，
 *      被遮挡时按太阳处深度可见度衰减。
 *   5. 天空 HDR 软压缩：HDRI 太阳盘原始亮度可达 1e4+，在 bloom 之前把天空
 *      高亮压到可控范围，避免 UnrealBloom 把整屏糊成一片白。
 *
 * 环境参数来源：Environment.js 每帧写入 scene.userData.atmosphere；缺失时用内置默认值。
 *
 * 用法：
 *   const fx = createPostFX(renderer, scene, camera);
 *   fx.render(dt, vehicle);   // 每帧
 *   fx.resize(w, h);
 *   fx.setQuality('high'|'low');
 */

const _camPos = new THREE.Vector3();
const _view = new THREE.Matrix4();
const _sunWorld = new THREE.Vector3();
const _ndc = new THREE.Vector3();
const _fwd = new THREE.Vector3();

// ---------------------------------------------------------------------------
// AtmosphereShader：线性 HDR 空间，唯一「吃深度」的 pass。
// ---------------------------------------------------------------------------
const AtmosphereShader = {
  name: 'Atmosphere',
  uniforms: {
    tDiffuse: { value: null },
    tDepth: { value: null },
    uResolution: { value: new THREE.Vector2(1, 1) },
    uTime: { value: 0 },
    uInvProj: { value: new THREE.Matrix4() },
    uCamWorld: { value: new THREE.Matrix4() },
    uCamPos: { value: new THREE.Vector3() },
    uSunDir: { value: new THREE.Vector3(-0.551, -0.746, -0.375) }, // 占位，每帧由 atmosphere 同步
    uSunUv: { value: new THREE.Vector2(0.5, 0.5) },
    uSunOnScreen: { value: 0 },
    uSunTint: { value: new THREE.Vector3(1.0, 0.86, 0.66) },
    // 大气透视
    uHazeColor: { value: new THREE.Vector3(0.42, 0.47, 0.56) },
    uHazeSunColor: { value: new THREE.Vector3(1.15, 0.92, 0.64) },
    uHazeDensity: { value: 0.00105 },
    uHazeFalloff: { value: 0.016 },
    uHazeBaseY: { value: -12 },
    uHazeStart: { value: 12 },
    uHazeSunMix: { value: 0.85 },
    // 贴地薄雾
    uMistColor: { value: new THREE.Vector3(0.62, 0.63, 0.64) },
    uMistDensity: { value: 0.00045 },
    uMistHeight: { value: 5.5 },
    uMistBaseY: { value: -6 },
    // god rays / glare
    uGodStrength: { value: 0.15 },
    uGodDecay: { value: 0.955 },
    uGodThreshold: { value: 0.32 },
    uGlareStrength: { value: 0.9 },
    // 天空 HDR 压缩
    uSkyKnee: { value: 1.0 },
    uSkyMax: { value: 1.30 },
    // 开关 / 调试
    uEnabled: { value: 1 },
    uDebug: { value: 0 },
  },
  vertexShader: /* glsl */ `
    varying vec2 vUv;
    void main() {
      vUv = uv;
      gl_Position = projectionMatrix * modelViewMatrix * vec4(position, 1.0);
    }
  `,
  fragmentShader: /* glsl */ `
    precision highp float;

    uniform sampler2D tDiffuse;
    uniform sampler2D tDepth;
    uniform vec2  uResolution;
    uniform float uTime;
    uniform mat4  uInvProj;
    uniform mat4  uCamWorld;
    uniform vec3  uCamPos;
    uniform vec3  uSunDir;
    uniform vec2  uSunUv;
    uniform float uSunOnScreen;
    uniform vec3  uSunTint;
    uniform vec3  uHazeColor;
    uniform vec3  uHazeSunColor;
    uniform float uHazeDensity;
    uniform float uHazeFalloff;
    uniform float uHazeBaseY;
    uniform float uHazeStart;
    uniform float uHazeSunMix;
    uniform vec3  uMistColor;
    uniform float uMistDensity;
    uniform float uMistHeight;
    uniform float uMistBaseY;
    uniform float uGodStrength;
    uniform float uGodDecay;
    uniform float uGodThreshold;
    uniform float uGlareStrength;
    uniform float uSkyKnee;
    uniform float uSkyMax;
    uniform float uEnabled;
    uniform float uDebug;

    varying vec2 vUv;

    const vec3 LUMA = vec3(0.2126, 0.7152, 0.0722);
    const int GOD_TAPS = 12;

    float hash12(vec2 p) {
      vec3 p3 = fract(vec3(p.xyx) * 0.1031);
      p3 += dot(p3, p3.yzx + 33.33);
      return fract((p3.x + p3.y) * p3.z);
    }

    float skyMask(vec2 uv) {
      return step(0.999995, texture2D(tDepth, clamp(uv, 0.001, 0.999)).x);
    }

    void main() {
      vec2 uv = vUv;
      vec4 src = texture2D(tDiffuse, uv);
      vec3 color = max(src.rgb, vec3(0.0));
      float depth = texture2D(tDepth, uv).x;
      float isSky = step(0.999995, depth);

      // ---- 深度 → 线性距离 / 世界方向 / 世界坐标 ----
      vec4 ndc = vec4(uv * 2.0 - 1.0, depth * 2.0 - 1.0, 1.0);
      vec4 vpos = uInvProj * ndc;
      vpos /= vpos.w;
      float viewDist = length(vpos.xyz);
      vec3 viewDir = normalize(mat3(uCamWorld) * vpos.xyz); // 相机 → 像素的世界方向（天空=视线方向）
      vec3 worldPos = uCamPos + viewDir * viewDist;

      if (uDebug > 0.5) {
        // 调试：near=黑 → far=白；天空=蓝
        vec3 dbg = vec3(clamp(1.0 - viewDist / 400.0, 0.0, 1.0)) * (1.0 - isSky);
        dbg = mix(dbg, vec3(0.1, 0.35, 1.0), isSky);
        gl_FragColor = vec4(dbg, 1.0);
        return;
      }
      if (uEnabled < 0.5) {
        gl_FragColor = src;
        return;
      }

      // ---- ① 天空 HDR 软压缩（先于任何加性光，防止太阳盘 1e4 级亮度炸屏）----
      if (isSky > 0.5) {
        float l = dot(color, LUMA);
        if (l > uSkyKnee) {
          float span = max(uSkyMax - uSkyKnee, 0.01);
          float comp = uSkyKnee + span * (1.0 - exp(-(l - uSkyKnee) / span));
          color *= comp / l;
        }
      }

      // ---- ② 大气透视：高度衰减的指数距离雾 + 朝日前向散射暖化 ----
      float sunCos = max(dot(viewDir, uSunDir), 0.0);
      {
        float midY = 0.5 * (uCamPos.y + worldPos.y);
        float hFall = exp(-uHazeFalloff * max(midY - uHazeBaseY, 0.0));
        float tauHaze = uHazeDensity * hFall * max(viewDist - uHazeStart, 0.0);
        float hFallM = exp(-max(midY - uMistBaseY, 0.0) / max(uMistHeight, 0.5));
        float tauMist = uMistDensity * hFallM * max(viewDist - 6.0, 0.0);
        float tau = tauHaze + tauMist;
        float F = (1.0 - exp(-tau)) * (1.0 - isSky);

        // Mie 前向散射相函数（宽瓣 + 窄瓣）
        float phase = pow(sunCos, 5.0) * 0.45 + pow(sunCos, 36.0) * 0.80;
        vec3 scatterCol = mix(uHazeColor, uHazeSunColor, clamp(phase * uHazeSunMix, 0.0, 1.0));
        float mistShare = tauMist / max(tau, 1e-5);
        scatterCol = mix(scatterCol, uMistColor, mistShare * 0.6);
        color = mix(color, scatterCol, clamp(F, 0.0, 1.0));
      }

      // ---- ③ 体积光柱 god rays（屏幕空间径向累加，深度区分天空/遮挡）----
      if (uGodStrength > 0.001 && uSunOnScreen > 0.001) {
        vec2 delta = (uSunUv - uv) / float(GOD_TAPS);
        float jitter = hash12(gl_FragCoord.xy + fract(uTime * 0.37) * 137.0);
        vec2 p = uv + delta * jitter;
        float illum = 1.0;
        float god = 0.0;
        for (int i = 0; i < GOD_TAPS; i++) {
          p += delta;
          float d = texture2D(tDepth, clamp(p, 0.0, 1.0)).x;
          if (d >= 0.999995) {
            vec3 s = texture2D(tDiffuse, clamp(p, 0.0, 1.0)).rgb;
            float sl = dot(s, LUMA);
            god += illum * clamp((sl - uGodThreshold) * 0.8, 0.0, 1.0);
          }
          illum *= uGodDecay;
        }
        float wNorm = (1.0 - pow(uGodDecay, float(GOD_TAPS))) / max(1.0 - uGodDecay, 1e-3);
        god /= max(wNorm, 1e-3);
        float facing = smoothstep(-0.05, 0.42, sunCos);
        color += uSunTint * (god * uGodStrength * facing);
      }

      // ---- ④ 太阳眩光：角向多级光晕；被树/地形遮挡时按深度可见度衰减 ----
      if (uGlareStrength > 0.001 && uSunOnScreen > 0.001) {
        float skyFrac = 0.0;
        if (uSunUv.x > -0.03 && uSunUv.x < 1.03 && uSunUv.y > -0.03 && uSunUv.y < 1.03) {
          skyFrac += skyMask(uSunUv) * 0.40;
          skyFrac += skyMask(uSunUv + vec2(0.010, 0.0)) * 0.15;
          skyFrac += skyMask(uSunUv + vec2(-0.010, 0.0)) * 0.15;
          skyFrac += skyMask(uSunUv + vec2(0.0, 0.010)) * 0.15;
          skyFrac += skyMask(uSunUv + vec2(0.0, -0.010)) * 0.15;
        } else {
          skyFrac = 1.0;
        }
        float vis = mix(0.14, 1.0, skyFrac);
        float g = pow(sunCos, 720.0) * 1.25 + pow(sunCos, 46.0) * 0.30 + pow(sunCos, 8.0) * 0.065;
        color += uSunTint * (g * uGlareStrength * vis);
      }

      gl_FragColor = vec4(max(color, vec3(0.0)), 1.0);
    }
  `,
};

// 占位分级 pass（index 2）：main.js 用 ColorGrade.js 的 pass 替换它，保留作为独立兜底。
const CinematicShader = {
  name: 'CinematicGrade',
  uniforms: {
    tDiffuse: { value: null },
    uTime: { value: 0 },
    uAberration: { value: 0.001 },
    uVignette: { value: 0.26 },
    uGrain: { value: 0.0 },
    uResolution: { value: new THREE.Vector2(1, 1) },
  },
  vertexShader: /* glsl */ `
    varying vec2 vUv;
    void main() {
      vUv = uv;
      gl_Position = projectionMatrix * modelViewMatrix * vec4(position, 1.0);
    }
  `,
  fragmentShader: /* glsl */ `
    uniform sampler2D tDiffuse;
    uniform float uTime;
    uniform float uAberration;
    uniform float uVignette;
    uniform float uGrain;
    uniform vec2 uResolution;
    varying vec2 vUv;

    float hash21(vec2 p) {
      p = fract(p * vec2(123.34, 456.21));
      p += dot(p, p + 45.32);
      return fract(p.x * p.y);
    }

    void main() {
      vec2 uv = vUv;
      vec2 c = uv - 0.5;
      float d = length(c);
      vec2 off = c * uAberration * (0.45 + d);
      vec3 color = vec3(
        texture2D(tDiffuse, uv + off).r,
        texture2D(tDiffuse, uv).g,
        texture2D(tDiffuse, uv - off).b
      );
      float luma = dot(color, vec3(0.2126, 0.7152, 0.0722));
      color = mix(vec3(luma), color, 1.0);
      color *= mix(vec3(0.93, 0.98, 1.07), vec3(1.08, 1.02, 0.92), smoothstep(0.0, 0.7, luma));
      color *= 1.0 - uVignette * smoothstep(0.24, 0.9, d);
      if (uGrain > 0.0) {
        float n = hash21(gl_FragCoord.xy + vec2(uTime * 131.0, uTime * 73.0)) - 0.5;
        color += n * uGrain;
      }
      gl_FragColor = vec4(max(color, vec3(0.0)), 1.0);
    }
  `,
};

// 可见太阳/月亮在摄影 HDR 中的真实方位（Node 解码 HDR 像素实测：最亮区质心 → 等距柱状 uv → 世界方向）。
// 仅当 scene.background 是 CloudHdri 的 HDRI 贴图（name 'HDRI:<id>'）时启用：
// 眩光 / 体积光柱始终锚定在「屏幕上真正发光的太阳」，不会从没有太阳的方向射来。
// 若 Environment 的 sunDir 已对齐 HDRI 可见太阳，两者重合；未对齐时以可见太阳为准。
const HDRI_SUN = {
  clear: [0.551, 0.746, 0.375],
  sunset: [0.805, 0.11, 0.584],
};

/**
 * 创建电影级后处理管线。
 * @param {THREE.WebGLRenderer} renderer
 * @param {THREE.Scene} scene
 * @param {THREE.Camera} camera
 */
export function createPostFX(renderer, scene, camera) {
  const size = renderer.getSize(new THREE.Vector2());
  const pr = renderer.getPixelRatio();
  const bw = Math.max(1, Math.round(size.x * pr));
  const bh = Math.max(1, Math.round(size.y * pr));

  // 自定义 composer 缓冲：HalfFloat HDR + DepthTexture（供 AtmospherePass 重建距离）。
  // MSAA（main.js 设置 samples=4）时 three 会把多重采样深度 resolve 进该深度贴图。
  const depthTexture = new THREE.DepthTexture(bw, bh, THREE.UnsignedIntType);
  depthTexture.name = 'PostFX.depth';
  const rt = new THREE.WebGLRenderTarget(bw, bh, {
    type: THREE.HalfFloatType,
    depthTexture,
    depthBuffer: true,
    stencilBuffer: false,
  });
  rt.texture.name = 'PostFX.hdr';
  const composer = new EffectComposer(renderer, rt);

  // 0) 场景渲染：写入线性 HDR 缓冲 + 深度
  const renderPass = new RenderPass(scene, camera);

  // 1) 大气：空气透视 / 贴地雾 / 体积光 / 太阳眩光 / 天空 HDR 软压缩（必须最先，bloom 之前）
  const atmoPass = new ShaderPass(AtmosphereShader);
  const a = atmoPass.uniforms;

  // 2) 分级（占位，main.js 会替换为 ColorGrade.pass）
  const gradePass = new ShaderPass(CinematicShader);

  // 3) Bloom：放在大气与分级之后 —— 先压缩太阳 HDR、定好色调，再让高光克制地溢出
  const bloomPass = new UnrealBloomPass(size.clone(), 0.21, 0.45, 1.05);

  // 4) 输出：ACESFilmicToneMapping + sRGB（唯一一次）
  const outputPass = new OutputPass();

  composer.addPass(renderPass);
  composer.addPass(atmoPass);
  composer.addPass(gradePass);
  composer.addPass(bloomPass);
  composer.addPass(outputPass);

  // 复用中间量（避免每帧 new）
  const _sunDir = new THREE.Vector3(0.551, 0.746, 0.375).normalize();
  const _visSun = new THREE.Vector3().copy(_sunDir);
  const _sunTint = new THREE.Vector3(1.0, 0.79, 0.54);
  const _hazeCol = new THREE.Vector3(0.42, 0.47, 0.56);
  const _hazeSunCol = new THREE.Vector3(1.15, 0.92, 0.64);
  const _mistCol = new THREE.Vector3(0.58, 0.58, 0.6);
  const _tmpV3 = new THREE.Vector3();
  const _fogCol = new THREE.Color();
  const _hznCol = new THREE.Color();
  const _sunCol = new THREE.Color();
  const _warmWhite = new THREE.Vector3(1.0, 0.93, 0.82);

  let quality = 'high';
  let time = 0;
  let speed01 = 0;

  function setQuality(level) {
    quality = level === 'low' ? 'low' : 'high';
    bloomPass.enabled = quality === 'high';
    const gp = composer.passes[2];
    if (gp?.uniforms?.uGrain) gp.uniforms.uGrain.value = 0.0;
  }

  function resize(w, h) {
    composer.setSize(w, h);
    const s = renderer.getDrawingBufferSize(new THREE.Vector2());
    a.uResolution.value.copy(s);
  }

  // 每帧：从 Environment 导出的 atmosphereState（只读）推导大气参数；scene.userData.atmosphere 可覆盖。
  function syncAtmosphere() {
    const st = EnvModule.atmosphereState;
    const active = !!(st && st.active);
    const weatherId = active ? st.weatherId : 'clear';
    const bgName = (scene.background && scene.background.name) || '';
    const hdriOn = bgName.indexOf('HDRI:') === 0;
    const override = scene.userData && scene.userData.atmosphere;

    // ---- 光源方向 ----
    if (override && override.sunDir) _sunDir.copy(override.sunDir).normalize();
    else if (active) _sunDir.copy(st.sunDir).normalize();
    else _sunDir.set(0.551, 0.746, 0.375).normalize();

    if (override && override.sunDir) _visSun.copy(override.sunDir).normalize();
    else if (hdriOn && HDRI_SUN[weatherId]) _visSun.fromArray(HDRI_SUN[weatherId]).normalize();
    else _visSun.copy(_sunDir);

    // ---- 基础量 ----
    const sunIntensity = (override && override.sunIntensity !== undefined) ? override.sunIntensity : (active ? st.sunIntensity : 3.0);
    const fogDensity = (override && override.fogDensity !== undefined) ? override.fogDensity : (active ? st.fogDensity : 0.0013);
    const isMoon = (override && override.isMoon !== undefined) ? override.isMoon : (active ? st.isMoon : 0);
    const sunElev = THREE.MathUtils.clamp(_sunDir.y, 0, 1);
    // 直射光"有太阳感"的程度：晴/黄昏≈1，阴/雾/夜≈0（阴雾天不出光柱、眩光极弱）
    const strength = THREE.MathUtils.clamp((sunIntensity - 0.9) / 1.6, 0, 1);

    // ---- 颜色（线性工作空间）----
    if (active) {
      _fogCol.copy(st.fogColor);
      _hznCol.copy(st.skyHorizon);
      _sunCol.copy(st.sunColor);
    } else {
      _fogCol.setRGB(0.42, 0.47, 0.56);
      _hznCol.setRGB(0.65, 0.77, 0.85);
      _sunCol.setRGB(1.0, 0.70, 0.39);
    }

    // 霾色 = 雾色向地平线天色靠拢并略压暗（≈ 地平线天空辐亮度 → 远景融进天空，而不是发亮的贴纸）
    _hazeCol.set(_fogCol.r, _fogCol.g, _fogCol.b)
      .lerp(_tmpV3.set(_hznCol.r, _hznCol.g, _hznCol.b), 0.30)
      .multiplyScalar(0.90);
    // 太阳色归一化 → 混入暖白 → 作为眩光/光柱/前向散射的光色
    const smax = Math.max(_sunCol.r, _sunCol.g, _sunCol.b, 1e-4);
    _sunTint.set(_sunCol.r / smax, _sunCol.g / smax, _sunCol.b / smax).lerp(_warmWhite, 0.40);
    // 朝日暖霾亮度封顶 ~1.0：只够把逆光霾染暖，不会把远山洗成奶油白；
    // 远山自身已烘焙高度雾(sky-atmosphere)，这里再做上限，避免二次叠雾。
    _hazeSunCol.copy(_sunTint).multiplyScalar(0.84 + 0.20 * strength);
    { const m = Math.max(_hazeSunCol.x, _hazeSunCol.y, _hazeSunCol.z); if (m > 1.02) _hazeSunCol.multiplyScalar(1.02 / m); }
    _mistCol.copy(_hazeCol).lerp(_sunTint, 0.22).multiplyScalar(1.08);

    // ---- 派生参数 ----
    // 密度跟随 scene.fog 密度（sky-atmosphere 已把 clear 降到 0.0006 → 0.00045）；远山自带烘焙大气，这里保持克制
    let hazeDensity = THREE.MathUtils.clamp(fogDensity * 0.75, 0.0004, 0.0042);
    let hazeFalloff = 0.016;
    let hazeBaseY = -12;
    let hazeStart = 10;
    let hazeSunMix = Math.min(0.60, 0.10 + 0.52 * strength);
    let mistDensity = 0.00035 + 0.0004 * (1 - Math.min(1, sunElev * 1.6)) + THREE.MathUtils.clamp(fogDensity * 0.22, 0, 0.0028);
    const mistHeight = 5.5;
    const mistBaseY = -6;
    let godStrength = 0.18 * strength * (1.0 - sunElev * 0.35) * (isMoon > 0.5 ? 0.5 : 1.0);
    const godDecay = 0.955;
    let godThreshold = isMoon > 0.5 ? 0.14 : 0.34;
    let glareStrength = (0.14 + 0.98 * strength) * (isMoon > 0.5 ? 0.55 : 1.0);
    const skyKnee = 1.0;
    const skyMax = 1.30;

    // ---- 可选覆盖（Environment 将来若提供精细参数）----
    if (override) {
      if (override.hazeDensity !== undefined) hazeDensity = override.hazeDensity;
      if (override.hazeFalloff !== undefined) hazeFalloff = override.hazeFalloff;
      if (override.hazeBaseY !== undefined) hazeBaseY = override.hazeBaseY;
      if (override.hazeStart !== undefined) hazeStart = override.hazeStart;
      if (override.hazeSunMix !== undefined) hazeSunMix = override.hazeSunMix;
      if (override.mistDensity !== undefined) mistDensity = override.mistDensity;
      if (override.godStrength !== undefined) godStrength = override.godStrength;
      if (override.glareStrength !== undefined) glareStrength = override.glareStrength;
      if (override.hazeColor) _hazeCol.set(override.hazeColor.r ?? override.hazeColor[0], override.hazeColor.g ?? override.hazeColor[1], override.hazeColor.b ?? override.hazeColor[2]);
      if (override.mistColor) _mistCol.set(override.mistColor.r ?? override.mistColor[0], override.mistColor.g ?? override.mistColor[1], override.mistColor.b ?? override.mistColor[2]);
      if (override.sunTint) _sunTint.set(override.sunTint.r ?? override.sunTint[0], override.sunTint.g ?? override.sunTint[1], override.sunTint.b ?? override.sunTint[2]);
    }

    // ---- 写 uniform ----
    a.uSunDir.value.copy(_visSun);
    a.uSunTint.value.copy(_sunTint);
    a.uHazeColor.value.copy(_hazeCol);
    a.uHazeSunColor.value.copy(_hazeSunCol);
    a.uMistColor.value.copy(_mistCol);
    a.uHazeDensity.value = hazeDensity;
    a.uHazeFalloff.value = hazeFalloff;
    a.uHazeBaseY.value = hazeBaseY;
    a.uHazeStart.value = hazeStart;
    a.uHazeSunMix.value = hazeSunMix;
    a.uMistDensity.value = mistDensity;
    a.uMistHeight.value = mistHeight;
    a.uMistBaseY.value = mistBaseY;
    a.uGodStrength.value = godStrength;
    a.uGodDecay.value = godDecay;
    a.uGodThreshold.value = godThreshold;
    a.uGlareStrength.value = glareStrength;
    a.uSkyKnee.value = skyKnee;
    a.uSkyMax.value = skyMax;
  }

  function updateCameraUniforms(dt) {
    camera.updateMatrixWorld();
    _view.copy(camera.matrixWorld).invert();
    _camPos.setFromMatrixPosition(camera.matrixWorld);
    a.uCamPos.value.copy(_camPos);
    a.uCamWorld.value.copy(camera.matrixWorld);
    a.uInvProj.value.copy(camera.projectionMatrixInverse);

    // 太阳屏幕位置（视线方向）
    _fwd.set(0, 0, -1).transformDirection(camera.matrixWorld);
    _sunWorld.copy(a.uSunDir.value).multiplyScalar(1000).add(_camPos);
    _ndc.copy(_sunWorld).applyMatrix4(_view).applyMatrix4(camera.projectionMatrix);
    const inFront = _fwd.dot(a.uSunDir.value) > 0.06;
    a.uSunUv.value.set(_ndc.x * 0.5 + 0.5, _ndc.y * 0.5 + 0.5);
    // 仅当太阳在相机前方时启用 god rays / glare（屏外仍允许光柱从画面外射入）
    const onScreen = inFront ? 1 : 0;
    a.uSunOnScreen.value += (onScreen - a.uSunOnScreen.value) * Math.min(1, dt * 6 + 0.02);

    // 深度缓冲：RenderPass 将渲染进当前 readBuffer（两缓冲逐帧交替）
    const depthSrc = (composer.readBuffer && composer.readBuffer.depthTexture) || (composer.renderTarget2 && composer.renderTarget2.depthTexture) || null;
    a.tDepth.value = depthSrc;
    a.uTime.value = time;
  }

  function render(dt, vehicle) {
    time += dt;
    const speedKmh = vehicle?.speedKmh ?? 0;
    const target = THREE.MathUtils.clamp(speedKmh / 220, 0, 1);
    speed01 += (target - speed01) * Math.min(1, dt * 3.0);

    syncAtmosphere();
    updateCameraUniforms(dt);

    // 把速度/时间递给分级 pass（ColorGrade 的 uSpeed 驱动轻微色差与暗角呼吸）
    const grade = composer.passes[2];
    if (grade && grade.uniforms) {
      if (grade.uniforms.uSpeed) grade.uniforms.uSpeed.value = speed01;
      if (grade.uniforms.uTime) grade.uniforms.uTime.value = time;
    }

    composer.render(dt);
  }

  resize(size.x, size.y);
  setQuality('high');

  return { composer, render, resize, setQuality, atmospherePass: atmoPass, bloomPass };
}
