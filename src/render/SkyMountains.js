import * as THREE from 'three';
import { atmosphereState } from './Environment.js';
import { buildMountainRange } from '../world/Mountains.js';

/**
 * SkyMountains —— 程序化精细远山 + 地平线雾霭裙墙 + 云层（无外部资源）。
 *
 * 职责边界（team-lead 裁决）：只负责远山几何层 + 雾霭裙墙 + 云 plane，
 * 不创建天空穹顶 / 背景 / 日月盘 —— 天空与天气由 Environment.js / CloudHdri.js 管理。
 *
 * ── 氛围升级（sky-atmosphere v2）─────────────────────────────────────────────
 * 1) 山体从"窄环带纸片"改为真正的宽坡面山体：内坡占 2/3 带宽（缓起→陡收），
 *    山腰叠加支脊/冲沟调制，normals 真实反映坡向 → 受光面/背光面分明。
 * 2) 顶点只烘焙"反照率"（岩石/暖岩/植被带/雪线，噪声破边 + 坡度持雪：陡壁露岩、
 *    峰顶积雪），光照改为片元内实时计算：太阳直射（暖色）+ 半球天光/地光。
 *    太阳方向/颜色/强度/半球光/霾色来自 Environment 导出的 atmosphereState
 *    （已做帧间插值）→ 远山随天气同步：晴=冷蓝大气透视、黄昏=暖橙逆光、夜=暗蓝剪影。
 * 3) 大气透视：每顶点烘焙 cfg.atmo + Exponential Height Fog 权重 → 山顶清透、
 *    山脚/远山融入天际霾色；霾色 = mix(fogColor, skyHorizon) 与雾/天空同源。
 * 4) 雾霭裙墙（haze skirt）：半径 820 的环形渐变幕，上缘渐隐进 HDR 地平线、下部为
 *    雾色 → 遮住 HDR 贴图地平线以下的"淡紫海底"，并把地形边缘溶进远景大气。
 * 5) 城市/海面主题保持原实现（不与 mountains 主题冲突）。
 *
 * 兼容性：片元只输出线性 HDR（toneMapped:false，不做任何色调映射），
 * 唯一一次 ACES + sRGB 由 PostFX 的 OutputPass 完成（避免历史 P0 双重映射 bug）。
 *
 * 用法：const sky = createSkyMountains(scene,{theme:'mountains'});
 *   scene.add(sky.group); sky.update(dt, camera.position);
 *   sky.setTheme('desert'|'coast'|'city'); sky.dispose();
 */

// ---------------------------------------------------------------- 基础工具

function smoothstep(a, b, x) {
  const t = Math.max(0, Math.min(1, (x - a) / (b - a)));
  return t * t * (3 - 2 * t);
}
function mulberry32(seed) {
  return function () {
    seed |= 0; seed = (seed + 0x6D2B79F5) | 0;
    let t = Math.imul(seed ^ (seed >>> 15), 1 | seed);
    t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}
function hash1(x, seed) {
  const h = Math.sin(x * 127.1 + seed * 311.7) * 43758.5453123;
  return h - Math.floor(h);
}
function hash2(x, y, seed) {
  const h = Math.sin(x * 127.1 + y * 311.7 + seed * 74.7) * 43758.5453123;
  return h - Math.floor(h);
}
// 周期性 1D value noise：period 为整数周期，保证环形山脊首尾无缝。
function valueNoise1D(x, period, seed) {
  const xi = Math.floor(x), xf = x - xi;
  const u = xf * xf * (3 - 2 * xf);
  const wrap = (i) => ((i % period) + period) % period;
  const a = hash1(wrap(xi), seed), b = hash1(wrap(xi + 1), seed);
  return a + (b - a) * u;
}
function valueNoise2D(x, y, seed) {
  const xi = Math.floor(x), yi = Math.floor(y);
  const xf = x - xi, yf = y - yi;
  const u = xf * xf * (3 - 2 * xf), v = yf * yf * (3 - 2 * yf);
  const a = hash2(xi, yi, seed), b = hash2(xi + 1, yi, seed);
  const c = hash2(xi, yi + 1, seed), d = hash2(xi + 1, yi + 1, seed);
  return (a * (1 - u) + b * u) * (1 - v) + (c * (1 - u) + d * u) * v;
}
function fbm2(x, y, octaves, seed) {
  let s = 0, amp = 0.5, f = 1;
  for (let i = 0; i < octaves; i++) { s += valueNoise2D(x * f, y * f, seed + i * 31) * amp; f *= 2.03; amp *= 0.5; }
  return s / 0.9375;
}
// Worley F1（到最近特征点距离）—— HZD 云形 / 侵蚀噪声的核心成分。
function worley2D(x, y, seed) {
  const xi = Math.floor(x), yi = Math.floor(y);
  let f1 = 1e9;
  for (let j = -1; j <= 1; j++) for (let i = -1; i <= 1; i++) {
    const px = xi + i, py = yi + j;
    const ox = hash2(px, py, seed), oy = hash2(px, py, seed + 37);
    const dx = px + ox - x, dy = py + oy - y;
    const d = Math.sqrt(dx * dx + dy * dy);
    if (d < f1) f1 = d;
  }
  return f1;
}
// 平滑 fbm：沙丘等圆润起伏。
function smoothFbm(x, period, octaves, seed) {
  let sum = 0, amp = 0.5, freq = 1;
  for (let i = 0; i < octaves; i++) {
    sum += valueNoise1D(x * freq, period * freq, seed + i * 13) * amp;
    freq *= 2; amp *= 0.5;
  }
  return sum / 0.875;
}
// Musgrave 侵蚀分形山脊：domain warp 破除节律 + 高度相关分形维数 + 宽谷侵蚀雕刻。
function erodedRidge(x, period, seed, sharp) {
  const warp = (valueNoise1D(x * 0.5, period, seed + 211) - 0.5) * 1.7; // domain warp
  const xw = x + warp;
  let sum = 0, amp = 0.5, freq = 1, weight = 1;
  const power = 1 + sharp * 1.6;
  for (let i = 0; i < 5; i++) {
    let n = valueNoise1D(xw * freq, period * freq, seed + i * 17);
    n = 1 - Math.abs(n * 2 - 1);
    // 高度相关分形维数：谷底更尖锐破碎、峰顶更圆整（模拟侵蚀），Musgrave 论文核心。
    const localPower = power * (1 + 0.4 * (1 - n));
    n = Math.pow(n, localPower);
    sum += n * amp * weight;
    weight = Math.max(0, Math.min(1, n * 2.2));
    freq *= 2.03; amp *= 0.5;
  }
  const valley = valueNoise1D(xw * 0.75, period, seed + 91); // 水力侵蚀宽谷
  sum *= 0.80 + 0.20 * smoothstep(0.12, 0.78, valley);
  return sum / 0.96;
}
function canvas2d(w, h) {
  const c = document.createElement('canvas');
  c.width = w; c.height = h;
  return { c, ctx: c.getContext('2d') };
}
function texFrom(canvas) {
  const t = new THREE.CanvasTexture(canvas);
  t.colorSpace = THREE.SRGBColorSpace;
  t.anisotropy = 4;
  return t;
}
function disposeTree(root) {
  root.traverse((o) => {
    if (o.geometry) o.geometry.dispose();
    const mats = o.material ? (Array.isArray(o.material) ? o.material : [o.material]) : [];
    for (const m of mats) {
      for (const k of ['map', 'alphaMap', 'emissiveMap', 'normalMap', 'envMap']) {
        if (m[k]) m[k].dispose();
      }
      m.dispose();
    }
  });
}

// ---------------------------------------------------------------- 主题配置
// sun.dir 仅作为无 Environment 时的兜底光照；有 Environment 时由 atmosphereState 驱动。
// fog 为该主题的 Exponential Height Fog 参数（烘焙进山体大气透视权重）。

const THEMES = {
  mountains: {
    sun: { dir: [-0.75, 0.57, 0.32] },
    fog: { baseY: -24, falloff: 0.011, density: 0.0009 },
    haze: '#9fb2c4',
    cloud: { count: 26, tint: 0xffffff, speed: 0.006 },
    terrain: {
      // mountain-redo（src/world/Mountains.js）：type:'ridge' → 双山脊系统 Musgrave 高度场 + 投影阴影。
      type: 'ridge',
      // 调色板：冷板岩 / 中性灰岩 / 暖风化岩；深针叶林 / 亮林；柔白偏冷雪
      palette: { rockDark: 0x39424f, rockMid: 0x5d6068, rockWarm: 0x776d62, vegDark: 0x192a20, vegLight: 0x33503a, snow: 0xeef3fa },
      // 5 层山环（由远及近）：远山高而淡、近山低而实。snowY / treeY 为世界高度(m)的绝对雪线 / 林线。
      layers: [
        { r: 610, thick: 330, peak: 185, base: -22, period: 4, sharp: 1.0, snowY: 98,  treeY: 104, atmo: 0.33, seed: 1101, parallax: 0.54, na: 576, nr: 18 },
        { r: 500, thick: 280, peak: 160, base: -20, period: 5, sharp: 1.0, snowY: 88,  treeY: 86,  atmo: 0.24, seed: 2203, parallax: 0.48, na: 576, nr: 18 },
        { r: 400, thick: 230, peak: 128, base: -18, period: 5, sharp: 1.0, snowY: 72,  treeY: 64,  atmo: 0.155, seed: 3307, parallax: 0.42, na: 640, nr: 20 },
        { r: 322, thick: 185, peak: 96,  base: -16, period: 6, sharp: 1.0, snowY: 55,  treeY: 38,  atmo: 0.08, seed: 4409, parallax: 0.36 },
        { r: 272, thick: 130, peak: 56,  base: -14, period: 7, sharp: 0.85, snowY: 999, treeY: 22, atmo: 0.03, seed: 5511, parallax: 0.30 },
      ],
    },
  },
  desert: {
    sun: { dir: [-0.85, 0.28, 0.25] },
    fog: { baseY: -22, falloff: 0.010, density: 0.0018 },
    haze: '#e6c79a',
    cloud: { count: 14, tint: 0xffe6c4, speed: 0.004 },
    terrain: {
      type: 'dune', period: 4, sharp: 0.0,
      sandLight: 0xe8c58a, sandDark: 0xb98d54,
      layers: [
        { r: 560, peak: 88, base: -26, thick: 320, inFrac: 0.66, power: 1.25, spur: 0.0, atmo: 0.68, seed: 61, parallax: 0.86 },
        { r: 450, peak: 64, base: -24, thick: 250, inFrac: 0.66, power: 1.25, spur: 0.0, atmo: 0.46, seed: 67, parallax: 0.78 },
        { r: 355, peak: 46, base: -24, thick: 190, inFrac: 0.66, power: 1.30, spur: 0.0, atmo: 0.24, seed: 71, parallax: 0.68 },
        { r: 280, peak: 26, base: -22, thick: 130, inFrac: 0.64, power: 1.30, spur: 0.0, atmo: 0.10, seed: 79, parallax: 0.56 },
      ],
    },
  },
  coast: {
    sun: { dir: [-0.6, 0.55, 0.4] },
    fog: { baseY: -14, falloff: 0.016, density: 0.0028 },
    haze: '#bcd8e6',
    sea: { y: -12, inner: 172, outer: 700, colorNear: 0x3f86a8, colorFar: 0xa9cbd8 },
    cloud: { count: 30, tint: 0xffffff, speed: 0.007 },
    terrain: {
      type: 'islands', period: 6, sharp: 0.4,
      rock: 0x5d7a7e, rockWarm: 0x7d8a84, veg: 0x3f6452, snow: 0xe9f0f2,
      layers: [
        { r: 540, peak: 58, base: -16, thick: 190, inFrac: 0.62, power: 1.45, spur: 0.26, snow: 0.78, veg: 1, atmo: 0.46, sparse: 0.52, seed: 83, parallax: 0.84 },
        { r: 430, peak: 42, base: -16, thick: 150, inFrac: 0.62, power: 1.45, spur: 0.24, snow: 0.82, veg: 1, atmo: 0.28, sparse: 0.58, seed: 89, parallax: 0.74 },
        { r: 335, peak: 28, base: -15, thick: 115, inFrac: 0.62, power: 1.45, spur: 0.22, snow: 0.86, veg: 1, atmo: 0.14, sparse: 0.44, seed: 97, parallax: 0.60 },
      ],
    },
  },
  city: {
    sun: { dir: [-0.9, 0.13, 0.2] },
    fog: { baseY: -8, falloff: 0.010, density: 0.0020 },
    haze: '#8e8398',
    cloud: { count: 16, tint: 0xb9a9c0, speed: 0.004 },
    city: {
      building: 0x2b3450,
      windowColors: [0xffd98a, 0xffb066, 0xcfe4ff, 0xfff3d0],
      layers: [
        { r: 360, count: 72, hMin: 22, hMax: 70,  wMin: 9, wMax: 20, atmo: 0.50, seed: 101 },
        { r: 280, count: 60, hMin: 28, hMax: 120, wMin: 8, wMax: 22, atmo: 0.22, seed: 107, towers: true },
      ],
    },
  },
};

// ---------------------------------------------------------------- 山体着色器（线性 HDR 输出）
const ALPINE_VERT = /* glsl */ `
attribute vec3 aAlbedo;
attribute float aAtmo;
varying vec3 vNormal;
varying vec3 vAlbedo;
varying float vAtmo;
void main() {
  vNormal = normal;
  vAlbedo = aAlbedo;
  vAtmo = aAtmo;
  gl_Position = projectionMatrix * modelViewMatrix * vec4(position, 1.0);
}
`;

const ALPINE_FRAG = /* glsl */ `
uniform vec3 uSunDir;
uniform vec3 uSunColor;
uniform float uSunIntensity;
uniform vec3 uAmbSky;
uniform vec3 uAmbGround;
uniform vec3 uHaze;
uniform float uHazeStrength;
uniform vec3 uTint;
varying vec3 vNormal;
varying vec3 vAlbedo;
varying float vAtmo;
void main() {
  vec3 N = normalize(vNormal);
  float ndl = dot(N, uSunDir);
  float dif = max(ndl, 0.0);
  // 半兰伯特包裹：雪面/岩面的二次散射让明暗过渡更柔，不出现硬切黑影
  float wrap = clamp(ndl * 0.5 + 0.5, 0.0, 1.0);
  dif = dif * 0.82 + wrap * wrap * 0.18;
  vec3 amb = mix(uAmbGround, uAmbSky, clamp(N.y * 0.5 + 0.5, 0.0, 1.0));
  vec3 lit = vAlbedo * (amb + uSunColor * uSunIntensity * dif) * uTint;
  // 大气透视：烘焙的 距离+高度雾 权重融入天际霾色（山脚/远山融入，山顶清透）
  float a = clamp(vAtmo * uHazeStrength, 0.0, 0.96);
  gl_FragColor = vec4(mix(lit, uHaze, a), 1.0);
}
`;

// 雾霭裙墙：外圈环形幕，上缘渐隐接入 HDR 地平线，下部为雾色 → 遮住 HDR 下半球并衔接地形边缘。
const SKIRT_VERT = /* glsl */ `
varying vec3 vWorld;
void main() {
  vec4 wp = modelMatrix * vec4(position, 1.0);
  vWorld = wp.xyz;
  gl_Position = projectionMatrix * viewMatrix * wp;
}
`;
const SKIRT_FRAG = /* glsl */ `
uniform vec3 uHaze;
uniform vec3 uLow;
uniform float uCamY;
uniform float uFade0;
uniform float uFade1;
varying vec3 vWorld;
void main() {
  float rel = vWorld.y - uCamY;        // 相对相机眼高，保证随镜头高度稳定（俯仰/开场运镜不穿帮）
  float a = 1.0 - smoothstep(uFade0, uFade1, rel);
  float t = smoothstep(uFade0 - 90.0, uFade0, rel);
  gl_FragColor = vec4(mix(uLow, uHaze, t), a);
}
`;

// ---------------------------------------------------------------- 贴图生成

// HZD/Nubis 风格 2D 云图：Perlin-Worley 形状 + Worley 侵蚀 + curl 扭曲 + 底部 powder 暗化。
function makeCloudTexture(seed) {
  const S = 256;
  const { c, ctx } = canvas2d(S, S);
  const img = ctx.createImageData(S, S);
  const data = img.data;
  for (let py = 0; py < S; py++) {
    const v = py / S;
    for (let px = 0; px < S; px++) {
      const u = px / S;
      const idx = (py * S + px) * 4;
      const dx = (u - 0.5) * 2, dy = (v - 0.5) * 2;
      const r = Math.hypot(dx * 0.80, dy * 1.35); // 横向拉宽的云域
      if (r > 1) continue;
      const cu = (fbm2(u * 3 + 11, v * 3, 3, seed) - 0.5) * 0.22; // curl 风格扭曲
      const cv = (fbm2(u * 3, v * 3 + 7, 3, seed + 5) - 0.5) * 0.22;
      const sx = u + cu, sy = v + cv;
      const perlin = fbm2(sx * 4, sy * 4, 5, seed);          // billow 联通鼓包
      const billow = 1 - worley2D(sx * 7, sy * 7, seed + 5); // 花椰菜状团块
      let shape = perlin * 0.62 + billow * 0.38;
      const erode = worley2D(sx * 16, sy * 16, seed + 13);   // 高频侵蚀碎边
      shape -= (1 - erode) * 0.17;
      shape *= smoothstep(1.0, 0.42, r);
      const alpha = smoothstep(0.46, 0.70, shape);
      const shade = 0.60 + 0.40 * (1 - v) + 0.10 * smoothstep(0.55, 0.0, r); // 底部 powder 暗化
      data[idx] = 255 * shade;
      data[idx + 1] = 255 * shade;
      data[idx + 2] = 255 * Math.min(1, shade * 1.05);
      data[idx + 3] = 255 * alpha;
    }
  }
  ctx.putImageData(img, 0, 0);
  return texFrom(c);
}

// 城市窗户：随机点亮的暖/冷窗格，additive 贴到楼体朝内面。
function makeWindowTexture(seed) {
  const w = 64, h = 128;
  const { c, ctx } = canvas2d(w, h);
  const rnd = mulberry32(seed);
  const cols = 4, rows = 10, cw = w / cols, ch = h / rows;
  for (let r = 0; r < rows; r++) for (let col = 0; col < cols; col++) {
    if (rnd() < 0.42) continue;
    const a = rnd() < 0.7 ? 0.55 + rnd() * 0.45 : 0.10 + rnd() * 0.12;
    ctx.fillStyle = `rgba(255,236,190,${a})`;
    ctx.fillRect(col * cw + cw * 0.22, r * ch + ch * 0.18, cw * 0.56, ch * 0.52);
  }
  return texFrom(c);
}

// ---------------------------------------------------------------- 远景几何

// Exponential Height Fog 解析积分（Wenzel 2006）：
// F = 1 - exp(-density * dist * exp(-falloff * (h - base))) —— 低洼聚雾、山顶清透。
function heightFog(h, dist, fog) {
  const dh = Math.max(h - fog.baseY, 0);
  return 1 - Math.exp(-fog.density * dist * Math.exp(-dh * fog.falloff));
}

// 宽坡面山体：内坡占 inFrac（缓起→陡收）+ 外坡短促回落；山腰叠加支脊/冲沟。
// 顶点属性只烘焙反照率(aAlbedo)与大气透视权重(aAtmo)，光照在片元里由天气 uniform 实时计算。
function buildAlpineLayer(cfg, T, sharedUniforms, quality) {
  const angular = quality === 'low' ? 128 : 256;
  const radial = quality === 'low' ? 10 : 15;
  const period = T.terrain.period, type = T.terrain.type;
  // 世界扩大后山环整体外推，雾密度按同一倍率反比缩放，保持同等大气透视层次。
  const fog = { ...T.fog, density: T.fog.density / (cfg._scale ?? 1) };
  const inFrac = cfg.inFrac ?? 0.64;
  const power = cfg.power ?? 1.5;
  const spurAmt = cfg.spur ?? 0;
  const cols = radial + 1;

  const ridge = new Float32Array(angular + 1);
  for (let i = 0; i <= angular; i++) {
    const x = (i / angular) * period;
    let h = type === 'dune'
      ? smoothFbm(x, period, 3, cfg.seed)
      : erodedRidge(x, period, cfg.seed, T.terrain.sharp);
    if (cfg.sparse) {
      const mask = smoothstep(cfg.sparse - 0.12, cfg.sparse + 0.12, valueNoise1D(x * 0.5, period, cfg.seed + 99));
      h *= mask;
    }
    ridge[i] = cfg.base + cfg.peak * h;
  }

  const count = (angular + 1) * cols;
  const pos = new Float32Array(count * 3);
  const idx = [];
  for (let i = 0; i <= angular; i++) {
    const a = (i / angular) * Math.PI * 2;
    const ca = Math.cos(a), sa = Math.sin(a);
    const x = (i / angular) * period;
    const hR = ridge[i];
    // 周期性支脊：山腰交替凸脊/凹沟（峰顶与山脚收敛为 0）
    const spurN = spurAmt
      ? ((valueNoise1D(x * 3, period * 3, cfg.seed + 55) - 0.5) * 2 + (valueNoise1D(x * 7, period * 7, cfg.seed + 77) - 0.5) * 0.9) / 1.45
      : 0;
    for (let j = 0; j <= radial; j++) {
      const t = j / radial;
      let profile, mid;
      if (t < inFrac) {
        const u = (inFrac - t) / inFrac;               // 0 峰顶 → 1 内缘山脚
        profile = type === 'dune'
          ? Math.pow(Math.sin((1 - u) * Math.PI * 0.5), 0.85) // 沙丘：圆润丘顶
          : Math.pow(1 - u, power);                           // 山：尖峰 + 凹形侧翼 + 缓展山脚（角峰轮廓）
        mid = 4 * u * (1 - u);                          // 山腰最大 → 支脊/冲沟只在坡面
      } else {
        const v = (t - inFrac) / (1 - inFrac);
        profile = Math.pow(1 - v, 1.6);
        mid = 0;
      }
      const gully = valueNoise2D(x * 2.0, t * 3.0 + cfg.seed * 0.13, cfg.seed + 401);
      const mod = 1 + spurN * 0.36 * mid + (gully - 0.5) * 0.18 * mid;
      const y = cfg.base + (hR - cfg.base) * Math.max(0, profile * mod);
      const radius = cfg.r + (t - inFrac) * cfg.thick;
      const k = (i * cols + j) * 3;
      pos[k] = ca * radius; pos[k + 1] = y; pos[k + 2] = sa * radius;
    }
  }
  for (let i = 0; i < angular; i++) {
    for (let j = 0; j < radial; j++) {
      const a0 = i * cols + j, a1 = (i + 1) * cols + j;
      idx.push(a0, a1, a0 + 1, a0 + 1, a1, a1 + 1);
    }
  }
  const geo = new THREE.BufferGeometry();
  geo.setAttribute('position', new THREE.BufferAttribute(pos, 3));
  geo.setIndex(idx);
  geo.computeVertexNormals();

  // ---- 顶点烘焙：反照率 + 大气透视权重 ----
  const albedo = new Float32Array(count * 3);
  const atmo = new Float32Array(count);
  const nrm = geo.attributes.normal;
  const col = new THREE.Color();
  const rock = new THREE.Color(T.terrain.rock || 0x5c6776);
  const rockWarm = new THREE.Color(T.terrain.rockWarm || T.terrain.rock || 0x7a7c7e);
  const veg = new THREE.Color(T.terrain.veg || 0x44523f);
  const snow = new THREE.Color(T.terrain.snow || 0xf1f6fb);
  const sandLight = new THREE.Color(T.terrain.sandLight || 0xe8c58a);
  const sandDark = new THREE.Color(T.terrain.sandDark || 0xb98d54);

  for (let i = 0; i <= angular; i++) {
    const x = (i / angular) * period;
    const hR = ridge[i];
    for (let j = 0; j <= radial; j++) {
      const k = i * cols + j;
      const y = pos[k * 3 + 1];
      const relH = hR > cfg.base ? Math.max(0, Math.min(1, (y - cfg.base) / (hR - cfg.base))) : 0;
      if (type === 'dune') {
        const ripple = valueNoise2D(x * 4.0, relH * 5.0 + cfg.seed * 0.11, cfg.seed + 13);
        col.copy(sandDark).lerp(sandLight, 0.30 + 0.66 * relH).multiplyScalar(0.9 + 0.2 * ripple);
      } else {
        // 岩石：冷板岩 ↔ 暖花岗岩（横向层理），叠细碎颗粒与冲沟暗纹 → 有"岩面"质感
        const strata = valueNoise2D(x * 2.6, relH * 6.0 + cfg.seed * 0.07, cfg.seed + 17);
        const fine = valueNoise2D(x * 7.0, relH * 14.0, cfg.seed + 23);
        const gullyD = valueNoise2D(x * 5.5, relH * 3.2 + cfg.seed * 0.21, cfg.seed + 401);
        col.copy(rock).lerp(rockWarm, smoothstep(0.45, 0.85, strata) * 0.62);
        col.multiplyScalar((0.70 + 0.40 * strata + 0.12 * (fine - 0.5)) * (0.80 + 0.30 * gullyD));
        // 山脚植被带（针叶林）：噪声破边，向上渐隐
        if (cfg.veg) {
          const vn = valueNoise2D(x * 3.5, relH * 7.0, cfg.seed + 31);
          const vegW = cfg.veg * (1 - smoothstep(0.08, 0.42, relH + 0.12 * (vn - 0.5)));
          col.lerp(veg, vegW * 0.90);
        }
        // 雪线：相对高度 + 大尺度破边 + 坡度持雪（陡壁露岩、峰顶/缓坡积雪）+ 碎雪斑块
        if (cfg.snow) {
          const sn = valueNoise2D(x * 4.2, relH * 8.0, cfg.seed + 29);
          const rib = valueNoise2D(x * 9.0, relH * 17.0, cfg.seed + 41);
          const sl = cfg.snow + 0.12 * (sn - 0.5);
          let snowW = smoothstep(sl - 0.04, sl + 0.09, relH) * smoothstep(0.24, 0.74, nrm.getY(k));
          snowW *= 0.30 + 0.70 * smoothstep(0.32, 0.72, rib);   // 雪斑：岩脊/陡肋处露岩
          snowW = Math.max(snowW, smoothstep(0.88, 0.99, relH) * 0.62);
          col.lerp(snow, snowW);
        }
      }
      albedo[k * 3] = col.r; albedo[k * 3 + 1] = col.g; albedo[k * 3 + 2] = col.b;
      // 大气透视权重 = 基础距离霾 + 高度雾（山脚更浓、山顶清透）
      const hf = heightFog(y, cfg.r, fog);
      atmo[k] = Math.min(0.94, cfg.atmo + hf * (1 - cfg.atmo));
    }
  }
  geo.setAttribute('aAlbedo', new THREE.BufferAttribute(albedo, 3));
  geo.setAttribute('aAtmo', new THREE.BufferAttribute(atmo, 1));

  const mat = new THREE.ShaderMaterial({
    name: 'AlpineMountain',
    uniforms: sharedUniforms,
    vertexShader: ALPINE_VERT,
    fragmentShader: ALPINE_FRAG,
    side: THREE.DoubleSide,
    fog: false,
    toneMapped: false,
  });
  const mesh = new THREE.Mesh(geo, mat);
  mesh.frustumCulled = false;
  return mesh;
}

// 雾霭裙墙：半径 820 环形幕（跟随相机 x/z/y），遮住 HDR 地平线以下区域并衔接地形边缘。
const SKIRT_RADIUS = 820;
const SKIRT_HEIGHT = 280;
const SKIRT_TOP = 30;        // 相对相机眼高：幕顶高出眼平线 30m（≈ +2.1°）
const SKIRT_FADE0 = -10;     // 完全不透明上界（相对眼高，≈ -0.7°）
const SKIRT_FADE1 = 20;      // 完全透明上界（≈ +1.4°）
function buildHazeSkirt(skirtUniforms, radius = SKIRT_RADIUS, height = SKIRT_HEIGHT) {
  const geo = new THREE.CylinderGeometry(radius, radius, height, 64, 1, true);
  const mat = new THREE.ShaderMaterial({
    name: 'HazeSkirt',
    uniforms: skirtUniforms,
    vertexShader: SKIRT_VERT,
    fragmentShader: SKIRT_FRAG,
    side: THREE.BackSide,
    transparent: true,
    depthWrite: false,
    depthTest: true,
    fog: false,
    toneMapped: false,
  });
  const mesh = new THREE.Mesh(geo, mat);
  mesh.userData.height = height;
  mesh.frustumCulled = false;
  mesh.renderOrder = -60; // > -90：不会被 Environment 的旧天空隐藏逻辑误伤
  return mesh;
}

// 海面：大圆环，顶点色从近到远由深蓝渐变到雾蓝。
function buildSea(cfg) {
  const geo = new THREE.RingGeometry(cfg.inner, cfg.outer, 96, 12);
  geo.rotateX(-Math.PI / 2);
  const pos = geo.attributes.position;
  const colors = new Float32Array(pos.count * 3);
  const near = new THREE.Color(cfg.colorNear), far = new THREE.Color(cfg.colorFar), c = new THREE.Color();
  for (let i = 0; i < pos.count; i++) {
    const r = Math.hypot(pos.getX(i), pos.getZ(i));
    const t = THREE.MathUtils.clamp((r - cfg.inner) / (cfg.outer - cfg.inner), 0, 1);
    c.copy(near).lerp(far, t);
    colors[i * 3] = c.r; colors[i * 3 + 1] = c.g; colors[i * 3 + 2] = c.b;
  }
  geo.setAttribute('color', new THREE.BufferAttribute(colors, 3));
  const mat = new THREE.MeshBasicMaterial({ vertexColors: true, side: THREE.DoubleSide, fog: false, toneMapped: false, depthWrite: false });
  const mesh = new THREE.Mesh(geo, mat);
  mesh.position.y = cfg.y;
  mesh.renderOrder = -60;
  mesh.frustumCulled = false;
  return mesh;
}

// 城市天际线：楼体 InstancedMesh + 发光窗户 InstancedMesh，共 2 draw call。
function buildCityLayer(cfg, T) {
  const N = cfg.count;
  const rnd = mulberry32(cfg.seed);
  const boxGeo = new THREE.BoxGeometry(1, 1, 1);
  boxGeo.translate(0, 0.5, 0);
  const buildings = new THREE.InstancedMesh(
    boxGeo,
    new THREE.MeshBasicMaterial({ color: 0xffffff, fog: false, toneMapped: false }),
    N
  );
  const winMat = new THREE.MeshBasicMaterial({
    map: makeWindowTexture(cfg.seed + 5), transparent: true,
    blending: THREE.AdditiveBlending, depthWrite: false, fog: false,
    toneMapped: false, side: THREE.DoubleSide,
  });
  const windows = new THREE.InstancedMesh(new THREE.PlaneGeometry(1, 1), winMat, N);
  const dummy = new THREE.Object3D();
  const haze = new THREE.Color(T.haze);
  const baseCol = new THREE.Color(T.city.building);
  const wcols = T.city.windowColors.map((h) => new THREE.Color(h));

  for (let i = 0; i < N; i++) {
    const a = (i / N) * Math.PI * 2 + (rnd() - 0.5) * 0.03;
    let hh = cfg.hMin + rnd() * (cfg.hMax - cfg.hMin);
    if (cfg.towers && rnd() > 0.86) hh *= 1.45;
    const w = cfg.wMin + rnd() * (cfg.wMax - cfg.wMin);
    const d = w * (0.7 + rnd() * 0.6);
    const r = cfg.r + (rnd() - 0.5) * 30;
    const x = Math.cos(a) * r, z = Math.sin(a) * r;
    dummy.position.set(x, -8, z);
    dummy.rotation.set(0, -a, 0);
    dummy.scale.set(w, hh, d);
    dummy.updateMatrix(); buildings.setMatrixAt(i, dummy.matrix);
    buildings.setColorAt(i, baseCol.clone().lerp(haze, cfg.atmo));

    const innerR = r - d * 0.5 - 0.15;
    dummy.position.set(Math.cos(a) * innerR, -8 + hh * 0.55, Math.sin(a) * innerR);
    dummy.rotation.set(0, Math.atan2(-Math.cos(a), -Math.sin(a)), 0);
    dummy.scale.set(w * 0.82, hh * 0.8, 1);
    dummy.updateMatrix(); windows.setMatrixAt(i, dummy.matrix);
    windows.setColorAt(i, wcols[Math.floor(rnd() * wcols.length)].clone().multiplyScalar(0.7 + rnd() * 0.5));
  }
  buildings.instanceMatrix.needsUpdate = true;
  windows.instanceMatrix.needsUpdate = true;
  buildings.frustumCulled = false; windows.frustumCulled = false;
  buildings.renderOrder = -80; windows.renderOrder = -79;
  return [buildings, windows];
}

// 云层：三层高度剖面（高空卷云/中层积云/低层层云），各自漂移速度不同 → 视差。
function buildClouds(cfg, radialScale = 1, heightScale = 1) {
  const root = new THREE.Group();
  const bands = [
    { frac: 0.40, y0: 150, y1: 215, r0: 420, r1: 660, s0: 150, s1: 245, speed: 1.35, seedOff: 0 },
    { frac: 0.38, y0: 105, y1: 170, r0: 380, r1: 600, s0: 130, s1: 215, speed: 1.00, seedOff: 31 },
    { frac: 0.22, y0: 70,  y1: 125, r0: 340, r1: 540, s0: 100, s1: 175, speed: 0.70, seedOff: 67 },
  ];
  const layers = [];
  for (const b of bands) {
    const N = Math.max(3, Math.round(cfg.count * b.frac));
    const mat = new THREE.MeshBasicMaterial({
      map: makeCloudTexture(9001 + b.seedOff), color: cfg.tint, transparent: true,
      opacity: 0.9, depthWrite: false, fog: false, toneMapped: false, side: THREE.DoubleSide,
    });
    const mesh = new THREE.InstancedMesh(new THREE.PlaneGeometry(1, 1), mat, N);
    const rnd = mulberry32(7301 + b.seedOff);
    const dummy = new THREE.Object3D();
    for (let i = 0; i < N; i++) {
      const a = rnd() * Math.PI * 2;
      const r = (b.r0 + rnd() * (b.r1 - b.r0)) * radialScale;
      const x = Math.cos(a) * r, z = Math.sin(a) * r;
      const y = (b.y0 + rnd() * (b.y1 - b.y0)) * heightScale;
      dummy.position.set(x, y, z);
      dummy.rotation.set(0, Math.atan2(-x, -z), 0); // +Z 法线指向场心
      const wS = (b.s0 + rnd() * (b.s1 - b.s0)) * radialScale;
      dummy.scale.set(wS, wS * 0.34, 1);
      dummy.updateMatrix(); mesh.setMatrixAt(i, dummy.matrix);
    }
    mesh.instanceMatrix.needsUpdate = true;
    mesh.frustumCulled = false;
    mesh.renderOrder = -20;
    const spin = new THREE.Group();
    spin.add(mesh);
    root.add(spin);
    layers.push({ group: spin, speed: cfg.speed * b.speed });
  }
  return { root, layers };
}

// 天气 → 远山霾强度倍率（雾天/阴天洗得更淡、黄昏略收以保留逆光轮廓）
function hazeStrengthFor(id) {
  switch (id) {
    case 'fog': return 1.55;
    case 'overcast': return 1.18;
    case 'sunset': return 0.92;
    default: return 1.0;
  }
}

// ---------------------------------------------------------------- 主入口

export function createSkyMountains(scene, opts = {}) {
  const center = new THREE.Vector3(...(opts.center ?? [0, 0, 0]));
  const quality = opts.quality ?? 'high';
  // radius 语义：最近一层山脚距世界中心的最小净空半径。未传时沿用旧世界比例（倍率 1）。
  const targetInnerRadius = Number(opts.radius);
  const hasTargetRadius = Number.isFinite(targetInnerRadius) && targetInnerRadius > 0;
  // clouds:false —— team-lead 用 Environment.js 的云时关闭本模块的云，避免两套叠加。
  const cloudsEnabled = opts.clouds !== false;
  const sunOverride = opts.sunDirection ? new THREE.Vector3(...opts.sunDirection).normalize() : null;
  let themeName = THEMES[opts.theme] ? opts.theme : 'mountains';

  const group = new THREE.Group();
  group.name = 'SkyMountains';
  group.position.copy(center);
  const content = new THREE.Group();
  group.add(content);

  // ---- 共享天气 uniform（远山片元着色器 + 雾霭裙墙共用）----
  const uniforms = {
    uSunDir: { value: new THREE.Vector3(-0.75, 0.57, 0.32).normalize() },
    uSunColor: { value: new THREE.Color(1.0, 0.93, 0.82) },
    uSunIntensity: { value: 0.95 },
    uAmbSky: { value: new THREE.Color(0.30, 0.40, 0.55) },
    uAmbGround: { value: new THREE.Color(0.10, 0.09, 0.08) },
    uHaze: { value: new THREE.Color(0xb4cadb) },
    uHazeStrength: { value: 1.0 },
    uTint: { value: new THREE.Color(1, 1, 1) },
  };
  const skirtUniforms = {
    uHaze: uniforms.uHaze, // 与山体同源霾色 → 远山脚/地平线无缝
    uLow: { value: new THREE.Color(0x9fb4c4) },
    uCamY: { value: 0 },
    uFade0: { value: SKIRT_FADE0 },
    uFade1: { value: SKIRT_FADE1 },
  };
  const _sunWhite = new THREE.Color(1, 1, 1);
  const _hazeTmp = new THREE.Color();
  let skirt = null;
  let skirtHeight = SKIRT_HEIGHT;

  let cloudRig = null;       // { root, layers:[{group,speed}] }
  let parallax = [];         // [{ obj, factor }]
  const _camLocal = new THREE.Vector3();

  /** 计算某主题在当前世界尺寸下的径向/高度倍率，并返回最内层山脚基线半径。 */
  function innerRadiusOf(T) {
    let inner = Infinity;
    if (T.terrain) {
      for (const cfg of T.terrain.layers) {
        // ridge（world/Mountains.js）：r0 + (t - 0.5) * thick；alpine：r + (t - inFrac) * thick。
        const bound = T.terrain.type === 'ridge'
          ? cfg.r - cfg.thick * 0.5
          : cfg.r - (cfg.inFrac ?? 0.64) * cfg.thick;
        inner = Math.min(inner, bound);
      }
    }
    if (T.city) for (const cfg of T.city.layers) inner = Math.min(inner, cfg.r - 30);
    if (T.sea) inner = Math.min(inner, T.sea.inner);
    return Number.isFinite(inner) && inner > 0 ? inner : 1;
  }

  function metricsFor(T) {
    const baseInner = innerRadiusOf(T);
    const radial = hasTargetRadius ? Math.max(1, targetInnerRadius / baseInner) : 1;
    // 高度按平方根放大：山体在更大半径上仍有足够天际线体量，又不会夸张成巨墙。
    const vertical = Math.min(2.8, Math.max(1, Math.sqrt(radial)));
    return { radial, vertical };
  }

  function scaleTerrainCfg(raw, type, metrics) {
    const { radial, vertical } = metrics;
    const cfg = {
      ...raw,
      r: raw.r * radial,
      _scale: radial,
      _heightScale: vertical,
    };
    if (type === 'ridge') {
      cfg.thick = raw.thick * radial;
      cfg.peak = raw.peak * vertical;
      cfg.snowY = raw.snowY * vertical;
      cfg.treeY = raw.treeY * vertical;
    } else if (type === 'islands' || type === 'dune') {
      cfg.thick = raw.thick * radial;
      cfg.peak = raw.peak * vertical;
      cfg.base = raw.base;
    }
    return cfg;
  }

  function scaleCityCfg(raw, metrics) {
    const { radial, vertical } = metrics;
    return {
      ...raw,
      r: raw.r * radial,
      hMin: raw.hMin * vertical,
      hMax: raw.hMax * vertical,
      wMin: raw.wMin * vertical,
      wMax: raw.wMax * vertical,
    };
  }

  function applyThemeAtmosphere(T) {
    // 无 Environment 时的兜底光照（sunOverride 优先）
    const sd = (sunOverride || new THREE.Vector3(...T.sun.dir)).normalize();
    uniforms.uSunDir.value.copy(sd);
    uniforms.uSunColor.value.setRGB(1.0, 0.93, 0.82);
    uniforms.uSunIntensity.value = 1.0;
    uniforms.uAmbSky.value.setRGB(0.24, 0.32, 0.45);
    uniforms.uAmbGround.value.setRGB(0.09, 0.08, 0.07);
    uniforms.uHaze.value.set(T.haze);
    uniforms.uHazeStrength.value = 1.0;
    skirtUniforms.uLow.value.copy(uniforms.uHaze.value).multiplyScalar(0.86);
  }

  function syncAtmosphere(dt) {
    const st = atmosphereState;
    if (!st.active) return;
    uniforms.uSunDir.value.copy(st.sunDir);
    // 太阳色略去饱和（保留黄昏暖调，又不把雪山染成橙块）
    _sunWhite.setRGB(1, 1, 1);
    uniforms.uSunColor.value.copy(st.sunColor).lerp(_sunWhite, 0.30);
    uniforms.uSunIntensity.value = 0.36 + st.sunIntensity * 0.30;
    uniforms.uAmbSky.value.copy(st.hemiSky).multiplyScalar(0.18 + st.hemiIntensity * 0.075);
    uniforms.uAmbGround.value.copy(st.hemiGround).multiplyScalar(0.16 + st.hemiIntensity * 0.06);
    // 天际霾色：雾色与地平线天色的混合后压暗（≈ HDR 地平线辐亮度，远山融进天空而不发白）
    _hazeTmp.copy(st.fogColor).lerp(st.skyHorizon, 0.14).multiplyScalar(0.74);
    uniforms.uHaze.value.copy(_hazeTmp);
    skirtUniforms.uLow.value.copy(_hazeTmp).multiplyScalar(0.86);
    const targetHs = hazeStrengthFor(st.weatherId);
    const k = 1 - Math.exp(-Math.max(0, dt) * 2.2);
    uniforms.uHazeStrength.value += (targetHs - uniforms.uHazeStrength.value) * k;
  }

  function build(name) {
    const T = THEMES[name];
    const metrics = metricsFor(T);
    parallax = [];
    applyThemeAtmosphere(T);

    if (T.terrain) {
      const defs = T.terrain.layers;
      defs.forEach((cfg, idx) => {
        const scaled = scaleTerrainCfg(cfg, T.terrain.type, metrics);
        // mountain-redo：mountains 主题走 src/world/Mountains.js（双山脊系统 + 投影阴影 + 雪线/林线）；
        // desert(dune) / coast(islands) 仍走 buildAlpineLayer。
        const mesh = T.terrain.type === 'ridge'
          ? buildMountainRange(scaled, T, uniforms, quality)
          : buildAlpineLayer(scaled, T, uniforms, quality);
        mesh.renderOrder = -100 + idx;
        mesh.userData.mountainInnerRadius = Math.round(cfg.r * metrics.radial - (T.terrain.type === 'ridge' ? cfg.thick * 0.5 : (cfg.inFrac ?? 0.64) * cfg.thick) * metrics.radial);
        content.add(mesh);
        const f = cfg.parallax ?? (0.54 + (defs.length - 1 - idx) * 0.08);
        parallax.push({ obj: mesh, factor: f });
      });
    }
    if (T.sea) content.add(buildSea({ ...T.sea, inner: T.sea.inner * metrics.radial, outer: T.sea.outer * metrics.radial }));
    if (T.city) {
      const defs = T.city.layers;
      defs.forEach((cfg, idx) => {
        const objs = buildCityLayer(scaleCityCfg(cfg, metrics), T);
        objs.forEach((o) => content.add(o));
        parallax.push({ obj: objs[0], factor: 0.10 + (defs.length - 1 - idx) * 0.07 });
      });
    }
    if (T.cloud && cloudsEnabled) {
      cloudRig = buildClouds(T.cloud, metrics.radial, metrics.vertical);
      content.add(cloudRig.root);
      parallax.push({ obj: cloudRig.root, factor: 0.38 });
    }
    // 雾霭裙墙最后加入并置于最底层（不参与视差，完全跟随相机）
    if (!skirt) {
      // 裙墙始终以相机为圆心：半径必须大于世界对角线，避免在大世界内部切到远景地形。
      const skirtRadius = hasTargetRadius ? Math.max(SKIRT_RADIUS, targetInnerRadius * 1.45) : SKIRT_RADIUS;
      skirtHeight = hasTargetRadius ? Math.max(SKIRT_HEIGHT, targetInnerRadius * 0.32) : SKIRT_HEIGHT;
      skirt = buildHazeSkirt(skirtUniforms, skirtRadius, skirtHeight);
      content.add(skirt);
    }
  }

  build(themeName);

  function setTheme(theme) {
    const name = THEMES[theme] ? theme : 'mountains';
    if (name === themeName && content.children.length) return;
    themeName = name;
    // 保留裙墙，清理其余内容
    if (skirt) content.remove(skirt);
    disposeTree(content);
    content.clear();
    cloudRig = null;
    build(themeName);
    if (skirt) content.add(skirt);
  }

  function update(dt, cameraPos) {
    if (cameraPos) _camLocal.copy(cameraPos).sub(center);
    else _camLocal.set(0, 0, 0);
    for (const l of parallax) l.obj.position.set(_camLocal.x * l.factor, 0, _camLocal.z * l.factor);
    if (cloudRig) for (const layer of cloudRig.layers) layer.group.rotation.y += dt * layer.speed;
    syncAtmosphere(dt);
    if (skirt) {
      // 幕中心略低于眼平线：上缘 = 眼高 + SKIRT_TOP，下缘 = 眼高 - (SKIRT_HEIGHT - SKIRT_TOP)
      skirt.position.set(_camLocal.x, _camLocal.y + SKIRT_TOP - skirtHeight * 0.5, _camLocal.z);
      skirtUniforms.uCamY.value = _camLocal.y;
    }
  }

  function dispose() {
    disposeTree(content);
    content.clear();
    group.clear();
    if (group.parent) group.parent.remove(group);
    skirt = null;
  }

  return { group, setTheme, update, dispose };
}

export { THEMES };
