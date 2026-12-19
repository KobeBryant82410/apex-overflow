import * as THREE from 'three';
import { HDRLoader } from 'three/addons/loaders/HDRLoader.js';

/**
 * 方案 C：真实摄影 HDR 天空（CC0, Poly Haven "Pure Sky" 系列）+ 大气光晕叠加穹顶。
 *
 * 与程序化天空的本质区别：云是真实摄影的高动态范围数据（含太阳周围 >1 的亮度），
 * 零 raymarch / 零噪声 shader 开销，一帧一次背景采样 + 一次性 PMREM 卷积。
 * 车漆 / 玻璃 / 水面通过 scene.environment 反射同一片天光，与背景天然统一。
 *
 * ── 氛围增强（sky-atmosphere）──────────────────────────────────────────────
 * 1) 太阳光晕穹顶：HDR 照片里太阳被 ACES 压成一小块白斑，缺少肉眼可见的日冕/光芒。
 *    叠加一层 BackSide 天穹（预乘混合，深度测试保留 → 被山体/树木遮挡），在线性 HDR 域
 *    叠加：紧致日冕 + 米氏宽晕（Henyey-Greenstein 式前向散射）+ 缓慢呼吸的放射光芒 +
 *    朝太阳方位的贴地平线暖色散射带。亮度 >1 的区域会自然触发 PostFX 的 Bloom。
 *    叠加层同时采样 HDR 贴图本身：只对"蓝天像素"（B-R 明显）做天顶加深 → 顶部深蓝、
 *    地平线浅，云不被染色。
 * 2) 太阳方位对齐：HDR 照片里的太阳方位与主光方向不一致（阴影和天空打架）。
 *    用 backgroundRotation 把 HDR 旋到与 Environment.js 主光同方位，光晕方向随之同转。
 * 3) 夜景/黄昏预设校正：夜景压低 backgroundIntensity 并冷蓝调色；黄昏加强暖色光晕。
 * 4) 云层缓慢漂移：整片天空绕 Y 轴极慢旋转（默认 0.0016 rad/s ≈ 0.09°/s），
 *    主光不动，数分钟内云的位置缓慢变化，肉眼几乎察觉不到太阳偏移。
 *
 * 用法（由 main.js 与其他云方案互斥挂载）：
 *   const sky = createHdriSky(scene, renderer, { weather: 'clear' });
 *   sky.setWeather('sunset');
 *   // frame loop: sky.update(dt, camera.position);
 *   // dispose: sky.dispose();
 *
 * 返回对象的 texture 是"当前生效"的 equirect HDR 纹理（getter，切换后自动更新）。
 * scene.background / scene.environment / 两者的 intensity 由本模块接管；dispose() 还原。
 *
 * HDR 文件全部来自 Poly Haven（CC0，无需署名），已下载到 public/sky/，运行时纯本地加载。
 * 许可与来源见 docs/CLOUD_C.md。
 */

// Vite 部署到子路径时 BASE_URL 不是 '/'，用它拼绝对地址避免 404。
const BASE = (typeof import.meta !== 'undefined' && import.meta.env?.BASE_URL) || '/';
const skyUrl = (file) => `${BASE}sky/${file}`.replace(/\/+/g, '/');

/**
 * 天气 ID 与 Environment.js 的 WEATHERS 键一致：clear / sunset / overcast / fog / night。
 * 每个预设：
 *   file / backgroundIntensity / environmentIntensity —— HDR 贴图与反射；
 *   rotation —— 把 HDR 内太阳旋到与 Environment 主光同方位的 Y 轴转角（弧度）；
 *   overlay  —— 光晕穹顶参数（sun 为贴图局部空间的太阳方向，其余见着色器）。
 * 未匹配的 ID 回退到 clear。
 */
const PRESETS = {
  clear: {
    file: 'kloofendal_48d_partly_cloudy_puresky_1k.hdr',
    backgroundIntensity: 1.0,
    environmentIntensity: 0.55,
    rotation: 0.0, // HDR 可见太阳与 Environment 主光同方位（主光已对齐真实太阳），无需旋转
    overlay: {
      sun: [0.551, 0.746, 0.375],
      glowColor: '#fff3dc', glow: 0.34, rays: 0.30, halo: 1.0,
      zenithTint: [0.56, 0.77, 1.06], deepen: 0.64,
      horizonColor: '#ffe9c6', horizon: 0.10,
      gradeTint: [1, 1, 1], grade: 0,
    },
  },
  sunset: {
    file: 'qwantani_sunset_puresky_1k.hdr',
    backgroundIntensity: 0.92,
    environmentIntensity: 0.42,
    rotation: 0.0,
    overlay: {
      sun: [0.805, 0.11, 0.584],
      glowColor: '#ffa25c', glow: 0.46, rays: 0.34, halo: 1.0,
      zenithTint: [0.72, 0.66, 0.99], deepen: 0.34,
      horizonColor: '#ff8746', horizon: 0.30,
      gradeTint: [1, 1, 1], grade: 0,
    },
  },
  overcast: {
    file: 'kloofendal_overcast_puresky_1k.hdr',
    backgroundIntensity: 0.88,
    environmentIntensity: 0.48,
    rotation: 0.0,
    overlay: {
      sun: [0.80, 0.39, 0.45],
      glowColor: '#e8edf2', glow: 0.2, rays: 0.0, halo: 0.8,
      zenithTint: [0.78, 0.85, 0.95], deepen: 0.5,
      horizonColor: '#dfe4e8', horizon: 0.0,
      gradeTint: [1, 1, 1], grade: 0,
    },
  },
  fog: {
    // 浓雾用阴天天顶压低对比，避免雾天出现刺眼的蓝天缝隙
    file: 'kloofendal_overcast_puresky_1k.hdr',
    backgroundIntensity: 0.8,
    environmentIntensity: 0.5,
    rotation: 0.0,
    overlay: {
      sun: [0.80, 0.39, 0.45],
      glowColor: '#eef1f3', glow: 0.08, rays: 0.0, halo: 0.5,
      zenithTint: [0.9, 0.93, 0.97], deepen: 0.2,
      horizonColor: '#e2e5e5', horizon: 0.0,
      gradeTint: [1, 1, 1], grade: 0,
    },
  },
  night: {
    file: 'qwantani_night_puresky_1k.hdr',
    backgroundIntensity: 0.2,
    environmentIntensity: 0.2,
    rotation: 0.0,
    overlay: {
      sun: [0.654, 0.218, 0.724],
      glowColor: '#a9c0ff', glow: 0.08, rays: 0.0, halo: 0.7,
      zenithTint: [0.72, 0.8, 0.98], deepen: 0.45,
      horizonColor: '#8fa6d8', horizon: 0.12,
      gradeTint: [0.52, 0.66, 1.0], grade: 1.0,
    },
  },
};

const FALLBACK_ID = 'clear';
const resolveId = (id) => (Object.prototype.hasOwnProperty.call(PRESETS, id) ? id : FALLBACK_ID);

// 光晕叠加穹顶：半径 900（< camera.far 1200，> 远山最外圈 700+视差余量，> 雾霭裙墙 820）。
const DOME_RADIUS = 900;

const OVERLAY_VERT = /* glsl */ `
varying vec3 vDir;
void main() {
  vDir = position;
  gl_Position = projectionMatrix * modelViewMatrix * vec4(position, 1.0);
}
`;

// 输出线性 HDR（预乘 alpha）；唯一一次 ACES + sRGB 由 PostFX 的 OutputPass 完成。
const OVERLAY_FRAG = /* glsl */ `
uniform sampler2D tSky;
uniform float uRotY;
uniform float uBgInt;
uniform vec3 uSunDir;
uniform vec3 uGlowColor;
uniform vec3 uHorizonColor;
uniform vec3 uZenithTint;
uniform vec3 uGradeTint;
uniform float uGlow;
uniform float uRays;
uniform float uHalo;
uniform float uDeepen;
uniform float uHorizon;
uniform float uGrade;
uniform float uTime;
varying vec3 vDir;

void main() {
  vec3 w = normalize(vDir);
  float c = cos(uRotY), s = sin(uRotY);
  // 与 three.js 背景旋转一致：世界方向 → 贴图采样方向（R_y(uRotY) * w）
  vec3 d = vec3(c * w.x + s * w.z, w.y, -s * w.x + c * w.z);
  vec2 uv = vec2(atan(d.z, d.x) * 0.15915494 + 0.5, asin(clamp(d.y, -1.0, 1.0)) * 0.31830989 + 0.5);
  vec3 bg = texture2D(tSky, uv).rgb * uBgInt;

  vec3 glow = vec3(0.0);
  if (uGlow > 0.001) {
    // ---- 太阳光晕：紧致日冕 + 米氏宽晕 + 缓慢呼吸的放射光芒 ----
    vec3 sd = normalize(uSunDir);
    float ang = acos(clamp(dot(w, sd), -1.0, 1.0));
    float aureole = exp(-ang * 24.0) + exp(-ang * 8.0) * 0.30;
    float halo = exp(-ang * 2.3) * 0.15 * uHalo;
    vec3 upv = abs(sd.y) > 0.95 ? vec3(1.0, 0.0, 0.0) : vec3(0.0, 1.0, 0.0);
    vec3 tx = normalize(cross(upv, sd));
    vec3 ty = cross(sd, tx);
    float th = atan(dot(w, ty), dot(w, tx));
    float r = (0.5 + 0.5 * sin(th * 7.0 + uTime * 0.05))
            * (0.5 + 0.5 * sin(th * 13.0 - uTime * 0.037 + 1.7))
            * (0.5 + 0.5 * sin(th * 3.0 + 0.6));
    r = pow(r, 1.35) * 3.4;
    float rayMask = exp(-ang * 3.0) * smoothstep(0.02, 0.11, ang);
    glow += uGlowColor * uGlow * (aureole + halo + uRays * r * rayMask * 0.62);

    // ---- 贴地平线的散射暖带：朝太阳方位最亮 ----
    vec2 hd = normalize(w.xz + vec2(1e-4, 0.0));
    vec2 hs = normalize(sd.xz + vec2(1e-4, 0.0));
    float az = pow(max(dot(hd, hs), 0.0), 2.0);
    glow += uHorizonColor * (exp(-abs(w.y) * 6.5) * az * uHorizon);
  }

  // ---- 天顶加深（只作用于蓝天像素，云不受影响）+ 整层调色（夜景冷蓝）----
  float skyMask = smoothstep(0.03, 0.20, bg.b - bg.r);
  float elev = smoothstep(0.05, 0.55, w.y);
  float aD = uDeepen * skyMask * elev;
  // 预乘"over"混合（src*1 + dst*(1-a)）下，要让最终 = bg * F + glow：
  //   F = mix(1, uZenithTint, aD) * mix(1, uGradeTint, uGrade)，a = 1-(1-aD)(1-uGrade)
  //   输出色 = bg*(F - (1-a)) + glow  （dst 自带 bg*(1-a)，合起来正好是 bg*F）
  float a = 1.0 - (1.0 - aD) * (1.0 - uGrade);
  vec3 F = mix(vec3(1.0), uZenithTint, aD) * mix(vec3(1.0), uGradeTint, uGrade);
  gl_FragColor = vec4(bg * (F - (1.0 - a)) + glow, a);
}
`;

/**
 * @param {THREE.Scene} scene
 * @param {THREE.WebGLRenderer} renderer
 * @param {{weather?: string, preloadAll?: boolean, driftSpeed?: number, setPlaceholder?: boolean, overlay?: boolean}} opts
 */
export function createHdriSky(scene, renderer, opts = {}) {
  const pmrem = new THREE.PMREMGenerator(renderer);
  pmrem.compileEquirectangularShader();

  // r180: HDRLoader 是 RGBELoader 的官方替代品（后者已 deprecated）。
  const loader = new HDRLoader();
  loader.setDataType(THREE.HalfFloatType); // 线性半浮点，显存减半，PMREM 原生支持

  // 记录接管前的场景状态，dispose() 时原样还原（与其他云方案互斥切换用）。
  const previous = {
    background: scene.background,
    environment: scene.environment,
    backgroundIntensity: scene.backgroundIntensity,
    environmentIntensity: scene.environmentIntensity,
    backgroundBlurriness: scene.backgroundBlurriness,
    backgroundRotationY: scene.backgroundRotation?.y ?? 0,
    environmentRotationY: scene.environmentRotation?.y ?? 0,
  };

  const cache = new Map();    // id -> { texture, envTarget, preset }
  const pending = new Map();  // id -> Promise
  let currentId = resolveId(opts.weather ?? FALLBACK_ID);
  let activeEntry = null;
  let disposed = false;
  let drift = 0;

  // ---- 光晕叠加穹顶（默认开启；opts.overlay === false 可关闭）----
  let overlayGroup = null, overlayMat = null;
  if (opts.overlay !== false) {
    overlayMat = new THREE.ShaderMaterial({
      name: 'HdriAtmosphereOverlay',
      uniforms: {
        tSky: { value: null },
        uRotY: { value: 0 },
        uBgInt: { value: 1 },
        uSunDir: { value: new THREE.Vector3(0.55, 0.74, 0.38) },
        uGlowColor: { value: new THREE.Color(1, 0.95, 0.85) },
        uHorizonColor: { value: new THREE.Color(1, 0.92, 0.8) },
        uZenithTint: { value: new THREE.Vector3(1, 1, 1) },
        uGradeTint: { value: new THREE.Vector3(1, 1, 1) },
        uGlow: { value: 0 },
        uRays: { value: 0 },
        uHalo: { value: 1 },
        uDeepen: { value: 0 },
        uHorizon: { value: 0 },
        uGrade: { value: 0 },
        uTime: { value: 0 },
      },
      vertexShader: OVERLAY_VERT,
      fragmentShader: OVERLAY_FRAG,
      side: THREE.BackSide,
      transparent: true,
      depthWrite: false,
      depthTest: true,
      fog: false,
      toneMapped: false,
      // 预乘 alpha 混合：src*1 + dst*(1-a)
      blending: THREE.CustomBlending,
      blendEquation: THREE.AddEquation,
      blendSrc: THREE.OneFactor,
      blendDst: THREE.OneMinusSrcAlphaFactor,
      blendSrcAlpha: THREE.OneFactor,
      blendDstAlpha: THREE.OneMinusSrcAlphaFactor,
    });
    overlayGroup = new THREE.Group();
    overlayGroup.name = 'HdriAtmosphereOverlay';
    const dome = new THREE.Mesh(new THREE.SphereGeometry(DOME_RADIUS, 48, 24), overlayMat);
    dome.frustumCulled = false;
    overlayGroup.add(dome);
    overlayGroup.visible = false;
    overlayGroup.renderOrder = 1;
    scene.add(overlayGroup);
  }

  // 加载期间的占位天空，避免首帧黑屏（仅在原本没有 background 时设置）。
  if (opts.setPlaceholder !== false && scene.background == null) {
    scene.background = new THREE.Color(0x8fb6d4);
  }

  const _rot = new THREE.Matrix4();
  function rotationY(entry) {
    const preset = entry?.preset;
    return (preset?.rotation || 0) + drift;
  }

  function applyOverlay(entry) {
    if (!overlayMat) return;
    const o = entry.preset.overlay;
    const u = overlayMat.uniforms;
    u.tSky.value = entry.texture;
    u.uBgInt.value = entry.preset.backgroundIntensity;
    u.uSunDir.value.set(o.sun[0], o.sun[1], o.sun[2]).normalize();
    u.uGlowColor.value.set(o.glowColor);
    u.uHorizonColor.value.set(o.horizonColor);
    u.uZenithTint.value.set(o.zenithTint[0], o.zenithTint[1], o.zenithTint[2]);
    u.uGradeTint.value.set(o.gradeTint[0], o.gradeTint[1], o.gradeTint[2]);
    u.uGlow.value = o.glow;
    u.uRays.value = o.rays;
    u.uHalo.value = o.halo;
    u.uDeepen.value = o.deepen;
    u.uHorizon.value = o.horizon;
    u.uGrade.value = o.grade;
    overlayGroup.visible = true;
  }

  function apply(entry) {
    if (disposed || !entry) return;
    activeEntry = entry;
    const { texture, envTarget, preset } = entry;
    scene.background = texture;
    scene.backgroundIntensity = preset.backgroundIntensity;
    scene.backgroundBlurriness = 0;
    scene.environment = envTarget.texture;
    scene.environmentIntensity = preset.environmentIntensity;

    const y = rotationY(entry);
    if (scene.backgroundRotation) scene.backgroundRotation.y = y;
    if (scene.environmentRotation) scene.environmentRotation.y = y;
    applyOverlay(entry);
  }

  function load(id) {
    id = resolveId(id);
    if (cache.has(id)) return Promise.resolve(cache.get(id));
    if (pending.has(id)) return pending.get(id);

    const preset = PRESETS[id];
    const promise = new Promise((resolve) => {
      loader.load(
        skyUrl(preset.file),
        (texture) => {
          if (disposed) { texture.dispose(); resolve(null); return; }
          texture.mapping = THREE.EquirectangularReflectionMapping;
          texture.name = `HDRI:${id}`;
          // HDRLoader 已设 LinearSRGBColorSpace（线性 HDR）；不要再手动 tonemap，
          // PostFX 末尾的 OutputPass 是唯一一次 ACES + sRGB 转换。
          const envTarget = pmrem.fromEquirectangular(texture);
          const entry = { texture, envTarget, preset };
          cache.set(id, entry);
          pending.delete(id);
          if (id === currentId) apply(entry);
          resolve(entry);
        },
        undefined,
        (err) => {
          console.warn(`[CloudHdri] 加载 ${preset.file} 失败，保留当前天空`, err);
          pending.delete(id);
          resolve(null);
        }
      );
    });
    pending.set(id, promise);
    return promise;
  }

  function setWeather(id) {
    if (disposed) return;
    currentId = resolveId(id);
    if (cache.has(currentId)) apply(cache.get(currentId));
    else load(currentId);
  }

  function update(dt, cameraPos) {
    if (disposed) return;
    // 云层缓慢漂移：整片天空绕 Y 轴极慢旋转（HDR 照片本身无法单独移动云）。
    const speed = opts.driftSpeed ?? 0.0016;
    if (speed) drift += dt * speed;
    if (activeEntry) {
      const y = rotationY(activeEntry);
      if (scene.backgroundRotation) scene.backgroundRotation.y = y;
      if (scene.environmentRotation) scene.environmentRotation.y = y;
    }
    if (overlayMat && overlayGroup) {
      overlayMat.uniforms.uRotY.value = activeEntry ? rotationY(activeEntry) : 0;
      overlayMat.uniforms.uTime.value += dt;
      if (cameraPos && cameraPos.isVector3) overlayGroup.position.copy(cameraPos);
    }
  }

  function dispose() {
    if (disposed) return;
    disposed = true;
    for (const { texture, envTarget } of cache.values()) {
      texture.dispose();
      envTarget.dispose();
    }
    cache.clear();
    pending.clear();
    pmrem.dispose();
    if (overlayGroup) {
      scene.remove(overlayGroup);
      overlayGroup.children[0]?.geometry?.dispose();
      overlayMat?.dispose();
      overlayGroup = null; overlayMat = null;
    }

    scene.background = previous.background;
    scene.environment = previous.environment;
    scene.backgroundIntensity = previous.backgroundIntensity;
    scene.environmentIntensity = previous.environmentIntensity;
    scene.backgroundBlurriness = previous.backgroundBlurriness;
    if (scene.backgroundRotation) scene.backgroundRotation.y = previous.backgroundRotationY;
    if (scene.environmentRotation) scene.environmentRotation.y = previous.environmentRotationY;
  }

  // 先拉当前天气（通常 clear），其余按需/预取。
  load(currentId);
  if (opts.preloadAll !== false) {
    for (const id of Object.keys(PRESETS)) if (id !== currentId) load(id);
  }

  return {
    setWeather,
    update,
    dispose,
    get texture() { return cache.get(currentId)?.texture ?? null; },
    get envMap() { return cache.get(currentId)?.envTarget.texture ?? null; },
    get weather() { return currentId; },
    get weatherIds() { return Object.keys(PRESETS); },
    get ready() { return Promise.all([...pending.values()]).then(() => undefined); },
  };
}

export { PRESETS as HDRI_PRESETS };
