import * as THREE from 'three';
import { ShaderPass } from 'three/addons/postprocessing/ShaderPass.js';

/**
 * ColorGrade —— 电影级环境和谐度 / Atmosphere 调色层
 * ===========================================================================
 * 目标：把地表 / 植被 / 远山 / 天空 / 车漆这些「各自为战」的色块，用一套统一的
 * 电影色调秩序重新组织：低饱和高级感 + 克制的强调色 + 暖金高光 + 冷青阴影，
 * 暗部不再死黑、亮部不发飘。
 *
 * 【管线定位 —— 绝不双重 tonemap】
 * 本项目 PostFX.js 链路为：
 *   RenderPass -> AtmospherePass -> ColorGrade(本模块 pass) -> UnrealBloomPass -> OutputPass
 * OutputPass 会从 renderer 读取 ACESFilmicToneMapping + outputColorSpace，
 * 并在链路末尾做「唯一一次」色调映射与 sRGB 编码。
 * 因此本模块：运行在【线性 HDR】空间，只做分级 (grading) 操作，绝不调用
 * ACES / sRGB / pow(1/2.2)。
 *
 * 【统一调色思路】
 *   - 白平衡：轻微向暖（阳光感），幅度克制。
 *   - 植被驯服：高饱和纯绿（会显得廉价/塑料）向橄榄-青绿压一档，和土地/远山同色系。
 *   - 分层饱和：暗部去饱和（阴影几乎无彩 → 电影感的"脏暗部"）、中调保留色彩身份、
 *     高光收敛（GT7 高光色度渐隐思想）。
 *   - Split-toning：阴影推冷青蓝、高光推暖金（乘性着色，保持亮度单调）。
 *   - 中灰锚定 S 曲线 + 收敛式柔肩（只压 >1 的 HDR 高光，保护 bloom）。
 *   - 抬黑：近黑处加一点冷色胶片底灰，阴影有细节、不死黑。
 *   - 镜头：径向色差（随速度轻微呼吸）、宽高比校正暗角。
 *
 * 用法：
 *   const grade = createColorGrade(renderer, scene, camera);
 *   grade.setPreset('vivid-rally', true);
 *   grade.update(dt);
 *   grade.pass 可直接放进 PostFX composer。
 */

export const COLOR_GRADE_PRESETS = Object.freeze([
  'cinematic',       // teal-orange 电影感
  'golden-hour',     // 黄昏暖金
  'overcast-cool',   // 阴天冷调
  'vivid-rally',     // 拉力电影（默认，低饱和高级感）
]);

// 近黑抬升的胶片底灰染色（冷青蓝，与阴影 split-tone 同向）
const LIFT_TINT = new THREE.Vector3(0.90, 0.99, 1.12);

const ColorGradeShader = {
  name: 'CinematicColorGrade',
  uniforms: {
    tDiffuse:        { value: null },
    uTime:           { value: 0 },
    uResolution:     { value: new THREE.Vector2(1, 1) },
    // 镜头
    uAberration:     { value: 0.0009 },
    uSpeed:          { value: 0.0 },
    // 白平衡（色温 / 色调）
    uTemp:           { value: 0.0 },
    uTint:           { value: 0.0 },
    // 中灰锚定的电影 S 曲线对比 + 柔肩 + 抬黑
    uContrast:       { value: 1.0 },
    uShoulder:       { value: 0.0 },
    uBlackLift:      { value: 0.0 },
    // 植被驯服（0 = 不处理）
    uFoliageTame:    { value: 0.0 },
    // 按亮度分层的饱和度（暗部降饱和 / 中部保色 / 高光收敛）
    uSaturation:     { value: 1.0 },
    uShadowSat:      { value: 1.0 },
    uMidtoneSat:     { value: 1.0 },
    uHighlightSat:   { value: 1.0 },
    // Split toning（阴影冷 / 高光暖），乘性着色保亮度顺序
    uShadowColor:    { value: new THREE.Vector3(1, 1, 1) },
    uHighlightColor: { value: new THREE.Vector3(1, 1, 1) },
    uSplitStrength:  { value: 0.0 },
    uSplitBalance:   { value: 0.5 },
    // 镜头光学
    uVignette:       { value: 0.0 },
    uGrain:          { value: 0.0 },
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
    uniform float uTime;
    uniform vec2  uResolution;
    uniform float uAberration;
    uniform float uSpeed;
    uniform float uTemp;
    uniform float uTint;
    uniform float uContrast;
    uniform float uShoulder;
    uniform float uBlackLift;
    uniform float uFoliageTame;
    uniform float uSaturation;
    uniform float uShadowSat;
    uniform float uMidtoneSat;
    uniform float uHighlightSat;
    uniform vec3  uShadowColor;
    uniform vec3  uHighlightColor;
    uniform float uSplitStrength;
    uniform float uSplitBalance;
    uniform float uVignette;
    uniform float uGrain;

    varying vec2 vUv;

    const vec3 LUMA = vec3(0.2126, 0.7152, 0.0722);
    const float MID_GRAY = 0.18; // 18% 中灰

    float hash21(vec2 p) {
      p = fract(p * vec2(123.34, 456.21));
      p += dot(p, p + 45.32);
      return fract(p.x * p.y);
    }

    void main() {
      vec2 uv = vUv;
      vec2 cc = uv - 0.5;
      float aspect = uResolution.x / max(uResolution.y, 1.0);
      vec2 ca = vec2(cc.x * aspect, cc.y);
      float d = length(ca);

      // (0) 径向色差：极轻微，只在高对比边缘可见；随速度线性呼吸（uSpeed 由 PostFX 写入）
      float ab = uAberration + uSpeed * 0.0016;
      vec2 off = cc * ab * (0.35 + d * d * 1.8);
      vec3 c = vec3(
        texture2D(tDiffuse, uv + off).r,
        texture2D(tDiffuse, uv).g,
        texture2D(tDiffuse, uv - off).b
      );
      c = max(c, vec3(0.0));

      // (1) 白平衡：线性空间乘性（UE5 Color Grading 的 Temperature/Tint 等价实现）
      vec3 wb = vec3(
        1.0 + 0.22 * uTemp + 0.05 * uTint,
        1.0 + 0.02 * uTint,
        1.0 - 0.24 * uTemp + 0.10 * uTint
      );
      c *= wb;

      // (2) 植被驯服：绿色主导的像素向「同亮度橄榄-青绿」收敛一档，
      //     压掉塑料荧光绿，让树冠/草地和土地、远山进入同一色系（不靠全局降饱和硬压）。
      float gDom = smoothstep(0.015, 0.11, c.g - max(c.r, c.b));
      float l0 = dot(c, LUMA);
      vec3 olive = vec3(l0) * vec3(0.95, 1.0, 0.90);
      c = mix(c, olive, clamp(gDom * uFoliageTame, 0.0, 1.0));

      // (3) 感知亮度控制量：线性 HDR -> 0..1（仅用于分层权重，不改亮度本身）
      float L = dot(c, LUMA);
      float l = L / (L + 0.55);

      // (4) 分层饱和度：暗部去饱和（电影感关键）、中调保留色彩身份、高光渐隐
      float satW = mix(uShadowSat, uMidtoneSat, smoothstep(0.05, 0.42, l));
      satW = mix(satW, uHighlightSat, smoothstep(0.42, 0.95, l));
      vec3 gray = vec3(dot(c, LUMA));
      c = mix(gray, c, clamp(uSaturation * satW, 0.0, 2.0));

      // (5) Split toning：阴影推冷、高光推暖（乘性，保持亮度单调）
      float sTone = smoothstep(0.0, max(0.05, uSplitBalance), l);
      vec3 tone = mix(uShadowColor, uHighlightColor, sTone);
      c *= mix(vec3(1.0), tone, clamp(uSplitStrength, 0.0, 1.0));

      // (6) 中灰锚定 S 曲线对比（只做微调，完整 ACES ODT 仍由 OutputPass 完成）
      c = vec3(MID_GRAY) * pow(max(c, vec3(0.0)) / MID_GRAY, vec3(uContrast));

      // (7) 收敛式柔肩：只压缩 >1 的 HDR 高光，保护 bloom 高光不糊成一片
      c = c / (1.0 + uShoulder * max(c - 1.0, vec3(0.0)));

      // (8) 胶片抬黑：近黑处加一点冷色底灰（指数衰减，只影响近黑）
      c += uBlackLift * vec3(0.90, 0.99, 1.12) * exp(-c / 0.05);

      // (9) 暗角：宽高比校正，柔和收拢视线
      c *= 1.0 - uVignette * smoothstep(0.32, 1.02, d);

      // (10) 胶片颗粒（默认关闭；high 画质下由预设决定）
      if (uGrain > 0.0) {
        float n = hash21(gl_FragCoord.xy + vec2(uTime * 137.0, uTime * 91.0)) - 0.5;
        float w = 1.0 - smoothstep(0.0, 0.85, l);
        c += n * uGrain * (0.35 + 0.65 * w);
      }

      gl_FragColor = vec4(max(c, vec3(0.0)), 1.0);
    }
  `,
};

// ---------------------------------------------------------------------------
// 4 套预设：数值差异真实改变氛围。全部在线性域，颜色三元组为乘性 tint（1=中性）。
// ---------------------------------------------------------------------------
const PRESETS = {
  'vivid-rally': {
    // 默认（main.js 选用）：拉力电影 —— 低饱和高级感、暖金高光、冷青阴影、橄榄绿植被。
    label: '拉力电影 · Filmic Rally',
    uTemp: 0.045, uTint: -0.005,
    uContrast: 1.02, uShoulder: 0.16, uBlackLift: 0.0038,
    uFoliageTame: 0.30,
    uSaturation: 0.90, uShadowSat: 0.52, uMidtoneSat: 0.95, uHighlightSat: 0.80,
    uShadowColor: [0.88, 0.98, 1.12],    // 冷青蓝（克制）
    uHighlightColor: [1.12, 1.02, 0.84], // 暖金
    uSplitStrength: 0.42, uSplitBalance: 0.44,
    uVignette: 0.15, uGrain: 0.0, uAberration: 0.0009,
  },
  cinematic: {
    // teal-orange：阴影青蓝、高光琥珀；中灰锚定对比；暗部深度去饱和。
    label: '电影感 · Teal-Orange',
    uTemp: 0.05, uTint: -0.01,
    uContrast: 1.05, uShoulder: 0.12, uBlackLift: 0.0030,
    uFoliageTame: 0.30,
    uSaturation: 0.88, uShadowSat: 0.42, uMidtoneSat: 1.0, uHighlightSat: 0.84,
    uShadowColor: [0.74, 0.94, 1.14],    // 冷青蓝
    uHighlightColor: [1.17, 1.02, 0.80], // 暖琥珀
    uSplitStrength: 0.56, uSplitBalance: 0.42,
    uVignette: 0.18, uGrain: 0.0, uAberration: 0.0010,
  },
  'golden-hour': {
    // 黄昏暖金：整体暖推、金色高光、阴影保留一点冷作为补色；柔和对比。
    label: '黄昏 · Golden Hour',
    uTemp: 0.26, uTint: 0.015,
    uContrast: 1.04, uShoulder: 0.15, uBlackLift: 0.0050,
    uFoliageTame: 0.22,
    uSaturation: 0.96, uShadowSat: 0.58, uMidtoneSat: 1.0, uHighlightSat: 0.88,
    uShadowColor: [0.86, 0.94, 1.08],    // 微冷阴影（暖光的补色）
    uHighlightColor: [1.22, 1.06, 0.74], // 金色
    uSplitStrength: 0.50, uSplitBalance: 0.46,
    uVignette: 0.20, uGrain: 0.0, uAberration: 0.0010,
  },
  'overcast-cool': {
    // 阴天冷调：低饱和、低对比、抬黑做"雾感"；冷蓝阴影、中性高光。
    label: '阴天 · Overcast Cool',
    uTemp: -0.20, uTint: -0.02,
    uContrast: 0.98, uShoulder: 0.10, uBlackLift: 0.0070,
    uFoliageTame: 0.26,
    uSaturation: 0.86, uShadowSat: 0.60, uMidtoneSat: 0.92, uHighlightSat: 0.80,
    uShadowColor: [0.80, 0.94, 1.12],    // 冷蓝
    uHighlightColor: [1.05, 1.03, 0.97], // 近中性
    uSplitStrength: 0.38, uSplitBalance: 0.50,
    uVignette: 0.16, uGrain: 0.0, uAberration: 0.0008,
  },
};

const NUMERIC_KEYS = [
  'uTemp', 'uTint', 'uContrast', 'uShoulder', 'uBlackLift', 'uFoliageTame',
  'uSaturation', 'uShadowSat', 'uMidtoneSat', 'uHighlightSat',
  'uSplitStrength', 'uSplitBalance', 'uVignette', 'uGrain', 'uAberration',
];
const VECTOR_KEYS = ['uShadowColor', 'uHighlightColor'];

function makeState(preset) {
  const s = {};
  for (const k of NUMERIC_KEYS) s[k] = preset[k];
  for (const k of VECTOR_KEYS) s[k] = new THREE.Vector3().fromArray(preset[k]);
  return s;
}

/**
 * 创建电影级调色层。
 * @param {THREE.WebGLRenderer} renderer
 * @param {THREE.Scene} scene
 * @param {THREE.Camera} camera
 */
export function createColorGrade(renderer, scene, camera) {
  void scene; void camera;

  const pass = new ShaderPass(ColorGradeShader);
  const u = pass.uniforms;

  let presetId = 'vivid-rally';
  const current = makeState(PRESETS[presetId]);
  const target = makeState(PRESETS[presetId]);

  function writeUniforms() {
    for (const k of NUMERIC_KEYS) u[k].value = current[k];
    for (const k of VECTOR_KEYS) u[k].value.copy(current[k]);
  }
  writeUniforms();

  const dbSize = renderer.getDrawingBufferSize(new THREE.Vector2());
  u.uResolution.value.copy(dbSize);

  let time = 0;
  let disposed = false;

  /** 切换预设；未知 id 回退到 vivid-rally。instant=true 时瞬时切换（无过渡）。 */
  function setPreset(id, instant = false) {
    if (disposed) return;
    const key = PRESETS[id] ? id : 'vivid-rally';
    presetId = key;
    const p = PRESETS[key];
    for (const k of NUMERIC_KEYS) target[k] = p[k];
    for (const k of VECTOR_KEYS) target[k].fromArray(p[k]);
    if (instant) {
      for (const k of NUMERIC_KEYS) current[k] = target[k];
      for (const k of VECTOR_KEYS) current[k].copy(target[k]);
      writeUniforms();
    }
  }

  /** 每帧推进：预设平滑过渡（时间常数 ~0.35s）+ 颗粒/色差时间。 */
  function update(dt = 0) {
    if (disposed) return;
    dt = Math.min(0.1, Math.max(0, dt));
    time += dt;
    u.uTime.value = time;

    const k = 1 - Math.exp(-dt * 2.8);
    for (const kk of NUMERIC_KEYS) {
      const d = target[kk] - current[kk];
      current[kk] = Math.abs(d) < 1e-5 ? target[kk] : current[kk] + d * k;
    }
    for (const kk of VECTOR_KEYS) current[kk].lerp(target[kk], k);
    writeUniforms();
  }

  /** 窗口尺寸变化时同步宽高比校正（暗角/色差）。 */
  function resize(w, h) {
    if (disposed) return;
    if (typeof w === 'number' && typeof h === 'number') {
      u.uResolution.value.set(w, h);
    } else {
      u.uResolution.value.copy(renderer.getDrawingBufferSize(new THREE.Vector2()));
    }
  }

  function getState() {
    return { preset: presetId, label: PRESETS[presetId].label };
  }

  function dispose() {
    if (disposed) return;
    disposed = true;
    if (typeof pass.dispose === 'function') pass.dispose();
  }

  return {
    setPreset,
    update,
    dispose,
    pass,
    resize,
    presets: COLOR_GRADE_PRESETS.slice(),
    presetLabels: Object.fromEntries(Object.entries(PRESETS).map(([id, p]) => [id, p.label])),
    getState,
  };
}

export default createColorGrade;
