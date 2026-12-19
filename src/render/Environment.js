import * as THREE from 'three';

/**
 * 环境 / 天气 / 背景渲染管理器
 * ------------------------------------------------------------------
 * 在 EffectComposer + OutputPass 管线下工作：天空用 MeshBasicMaterial +
 * CanvasTexture（toneMapped:false, fog:false），绝不手写 ShaderMaterial
 * 色调映射，避免"天空纯深灰"。所有天气参数为可插值量，切换时平滑 lerp。
 *
 * 用法：
 *   const env = createEnvironmentManager(scene, renderer, { sun, hemi, fill });
 *   env.setWeather('sunset');
 *   env.setBackground('city');
 *   env.update(dt, camera.position);
 *   env.dispose();
 */

// ---------- 稳定伪随机（云 / 远景剪影位置固定，不逐帧抖动） ----------
function mulberry32(a) {
  return function () {
    a |= 0; a = (a + 0x6D2B79F5) | 0;
    let t = Math.imul(a ^ (a >>> 15), 1 | a);
    t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

// 把 THREE.Color（线性工作空间）转成 css rgba 字符串（sRGB）。
function cssAlpha(color, a) {
  const s = color.getStyle();                       // 'rgb(r,g,b)'
  return s.replace('rgb(', 'rgba(').replace(')', `,${a.toFixed(3)})`);
}

// ================= 物理天空内核（SOTA）=================
// 参考：Preetham 1999 / three.js Sky.js（Kasten-Young 光程 + Henyey-Greenstein
// 相函数）、Bruneton & Neyret 2008（瑞利 βR∝λ⁻⁴、米氏前向散射）、Hillaire 2020
// (UE5 Sky Atmosphere)。这些是业界实时天空的公认物理内核。
// 本项目受 EffectComposer/OutputPass 约束，禁止 ShaderMaterial 手动 tonemapping
// （会二次映射把天空冲成深灰），故将物理内核在 CPU 预计算进 CanvasTexture。

// Kasten & Young 1989 air-mass 有理近似（three.js Sky.js 逐像素采用）：
// 视线越贴近地平线(cosθ→0)，穿过大气越厚 → 消光越强 → 地平线泛白/暖、天顶深蓝。
function airMass(cosTheta) {
  const c = Math.max(0, Math.min(1, cosTheta));
  return 1 / (c + 0.02739 / (1 + c * (18.6 + 26.6 * c)));
}

// Henyey-Greenstein 相函数：米氏前向散射峰，g 越接近 1 日晕越窄越锐。
// three.js Sky.js 用 g≈0.8；Bruneton / GT7 SkySim 用同一物理相函数。
function hgPhase(cosGamma, g) {
  const g2 = g * g;
  return (1 - g2) / (4 * Math.PI * Math.pow(Math.max(1e-6, 1 + g2 - 2 * g * cosGamma), 1.5));
}

// 依据 air-mass 分布生成 N 个渐变色标位置：低空(光程变化剧烈)色标更密，
// 复刻真实天空低空梯度陡、高空平缓；用幂律柔化避免色标在地平线过度堆积
// （过度堆积会让高空变平，恰是用户抱怨的"没有层次"）。
function airMassStops(n) {
  // 空气光程在 cosθ→0 时陡增，经验上用 t^0.78 采样：全天空都有色带，低端略密。
  const stops = [];
  for (let i = 0; i < n; i++) stops.push(Math.pow(i / (n - 1), 0.78));
  return stops;
}

// 天气的物理参数→归一化渐变采样位置表（模块加载时算一次）。
const SKY_STOPS = airMassStops(9);

// ================= 5 套天气预设 =================
// 每套：天空渐变(顶/中/地平线)、雾色/密度、主光(颜色/强度/方位)、
//       半球光(天空/地面/强度)、填充光、曝光、云、天体、环境反射强度。
const WEATHERS = {
  clear: {
    name: '晴朗',
    skyTop: '#1b5aa0', skyMid: '#5b9fd4', skyHorizon: '#d3e3ee', scatter: '#f3e4c6',
    fogColor: 0xafbdcd, fogDensity: 0.0006,
    sunColor: 0xffd9a0, sunIntensity: 3.0, sunDir: [82.7, 111.9, 56.3],
    hemiSky: 0xcfe4ff, hemiGround: 0x4b3e2e, hemiIntensity: 0.85,
    fillColor: 0x9fc4ff, fillIntensity: 0.26,
    exposure: 0.9, environmentIntensity: 0.42,
    cloudDensity: 0.22, cloudTint: '#ffffff', cloudSpeed: 1.0, mieG: 0.80,
    celestial: 'sun', celestialColor: '#fff6d8', celestialGlow: '#ffe6a8', celestialSize: 16,
    haze: 0.42, silhouetteDim: 0.0,
  },
  sunset: {
    name: '黄昏',
    skyTop: '#241f4a', skyMid: '#9c4a5e', skyHorizon: '#ff9a56', scatter: '#ff7a35',
    fogColor: 0xcf8256, fogDensity: 0.0010,
    sunColor: 0xff9a5a, sunIntensity: 2.5, sunDir: [120.8, 16.5, 87.6],
    hemiSky: 0x6a5a86, hemiGround: 0x5a3826, hemiIntensity: 0.62,
    fillColor: 0x84629e, fillIntensity: 0.22,
    exposure: 0.94, environmentIntensity: 0.36,
    cloudDensity: 0.38, cloudTint: '#ffb98a', cloudSpeed: 1.4, mieG: 0.86,
    celestial: 'sun', celestialColor: '#fff0c0', celestialGlow: '#ff7040', celestialSize: 28,
    haze: 0.34, silhouetteDim: 0.06,
  },
  overcast: {
    name: '阴天',
    skyTop: '#7c8794', skyMid: '#a4adb7', skyHorizon: '#c6ccd2', scatter: '#cdd3d8',
    fogColor: 0xb8bec4, fogDensity: 0.0014,
    sunColor: 0xd6dbe0, sunIntensity: 1.05, sunDir: [120, 58.5, 67.5],
    hemiSky: 0xc4cbd2, hemiGround: 0x6a6a66, hemiIntensity: 1.0,
    fillColor: 0xb0b8c0, fillIntensity: 0.42,
    exposure: 0.86, environmentIntensity: 0.5,
    cloudDensity: 0.82, cloudTint: '#c9ced4', cloudSpeed: 0.7, mieG: 0.72,
    celestial: 'none', celestialColor: '#000000', celestialGlow: '#000000', celestialSize: 0,
    haze: 0.56, silhouetteDim: 0.12,
  },
  fog: {
    name: '浓雾',
    skyTop: '#a6abae', skyMid: '#c0c4c6', skyHorizon: '#d6d8d8', scatter: '#d3d5d2',
    fogColor: 0xcfd1cf, fogDensity: 0.011,
    sunColor: 0xdedfd9, sunIntensity: 0.85, sunDir: [120, 58.5, 67.5],
    hemiSky: 0xd0d2d0, hemiGround: 0x8a8a84, hemiIntensity: 1.1,
    fillColor: 0xc0c4c0, fillIntensity: 0.5,
    exposure: 0.88, environmentIntensity: 0.55,
    cloudDensity: 0.55, cloudTint: '#d8dad8', cloudSpeed: 0.4, mieG: 0.68,
    celestial: 'none', celestialColor: '#000000', celestialGlow: '#000000', celestialSize: 0,
    haze: 0.78, silhouetteDim: 0.35,
  },
  night: {
    name: '夜晚',
    skyTop: '#04081b', skyMid: '#0c1a38', skyHorizon: '#20304e', scatter: '#2b4a7a',
    fogColor: 0x121a2c, fogDensity: 0.0009,
    sunColor: 0x9fb8e8, sunIntensity: 0.5, sunDir: [77, 96, 85],
    hemiSky: 0x1a2a4a, hemiGround: 0x090c14, hemiIntensity: 0.32,
    fillColor: 0x44578a, fillIntensity: 0.14,
    exposure: 0.95, environmentIntensity: 0.16,
    cloudDensity: 0.16, cloudTint: '#7f92b8', cloudSpeed: 0.9, mieG: 0.78,
    celestial: 'moon', celestialColor: '#eaf0ff', celestialGlow: '#8aa4d6', celestialSize: 13,
    haze: 0.30, silhouetteDim: 0.62,
  },
};

// ================= 4 套背景主题预设 =================
// 每种：地平线以下大地色、地平线染色、远景剪影类型与配色。
const BACKGROUNDS = {
  mountains: {
    name: '雪山',
    ground: '#6f6250', horizon: '#cdd9df',
    silhouette: 'mountains', far: '#8b97a7', near: '#586373', snow: '#e6edf4',
  },
  desert: {
    name: '沙丘',
    ground: '#a87c4c', horizon: '#ecc48a',
    silhouette: 'desert', far: '#d0a366', near: '#b07e3e', snow: '#f0d3a0',
  },
  coast: {
    name: '海岸',
    ground: '#206b7a', horizon: '#a6d0cc',
    silhouette: 'coast', far: '#3e8a92', near: '#1c5f6c', snow: '#bfe2dd',
  },
  city: {
    name: '城市',
    ground: '#28323f', horizon: '#8190a0',
    silhouette: 'city', far: '#48586a', near: '#2b3949', snow: '#ffcf7a',
  },
};

const WEATHER_IDS = Object.keys(WEATHERS);
const BACKGROUND_IDS = Object.keys(BACKGROUNDS);
const TEX_W = 1024, TEX_H = 512, HORIZON = TEX_H * 0.5;

// ================= 跨模块大气状态（只读快照） =================
// Environment 每帧把插值后的天气量写入这里；SkyMountains 的远山/雾霭裙墙
// 读取它来同步变色与调光（晴=冷蓝大气透视、黄昏=暖橙逆光、夜=暗蓝），
// 这样远山不再是一成不变的"冰蓝纸片"，而是与天空/雾/主光同一套大气。
export const atmosphereState = {
  active: false,
  weatherId: 'clear',
  fogColor: new THREE.Color(0xafbdcd),
  skyTop: new THREE.Color(0x1b5aa0),
  skyMid: new THREE.Color(0x5b9fd4),
  skyHorizon: new THREE.Color(0xd3e3ee),
  sunColor: new THREE.Color(0xffd9a0),
  sunDir: new THREE.Vector3(82.7, 111.9, 56.3).normalize(),
  sunIntensity: 3.0,
  hemiSky: new THREE.Color(0xcfe4ff),
  hemiGround: new THREE.Color(0x4b3e2e),
  hemiIntensity: 0.85,
  haze: 0.42,
  fogDensity: 0.0006,
  cloudDensity: 0.22,
  cloudTint: new THREE.Color(0xffffff),
  isMoon: 0,
  exposure: 0.9,
  time: 0,
};

// ============ 程序化体积云（SOTA）============
// 参考：Andrew Schneider《The Real-time Volumetric Cloudscapes of Horizon Zero Dawn》(SIGGRAPH 2015)
//   —— 分层噪声塑造云形 + Beer-Lambert 自阴影 + Powder 边缘效应 + 银边(silver lining)；
//       Inigo Quilez fbm —— G=0.5 / 5~6 octave 梯度噪声叠加生成自然自相似云形。
// 无外部资源：内联 value-noise + fbm，逐像素生成云的 coverage/光照/边缘，缓存后用
// CanvasTexture 水平滚动实现漂移（避免每帧重算噪声）。云色按天气重着色，且云底/远云
// 混入与远山一致的雾色系，解决"云与远山脱节"。

// 2D value noise（平滑插值 + 整数哈希，确定性、可平铺方向）。
function hash2i(x, y, seed) {
  let h = Math.imul(x | 0, 374761393) + Math.imul(y | 0, 668265263) + Math.imul(seed | 0, 1442695041);
  h = Math.imul(h ^ (h >>> 13), 1274126177);
  return ((h ^ (h >>> 16)) >>> 0) / 4294967295;
}
function valueNoise(x, y, seed) {
  const xi = Math.floor(x), yi = Math.floor(y);
  const xf = x - xi, yf = y - yi;
  const u = xf * xf * (3 - 2 * xf), v = yf * yf * (3 - 2 * yf); // smoothstep
  const a = hash2i(xi, yi, seed), b = hash2i(xi + 1, yi, seed);
  const c = hash2i(xi, yi + 1, seed), d = hash2i(xi + 1, yi + 1, seed);
  return (a * (1 - u) + b * u) * (1 - v) + (c * (1 - u) + d * u) * v;
}
// fbm：IQ 最优 G=0.5，频率逐倍翻、振幅逐倍减，轻微域扭曲避免规则纹路。
function fbm(x, y, seed, octaves = 5, gain = 0.5, lacunarity = 2.0) {
  let amp = 1, freq = 1, sum = 0, norm = 0;
  for (let o = 0; o < octaves; o++) {
    sum += amp * valueNoise(x * freq, y * freq, seed + o * 131);
    norm += amp; amp *= gain; freq *= lacunarity;
  }
  return sum / norm; // 0..1
}
const smoothstep = (e0, e1, x) => {
  const t = Math.max(0, Math.min(1, (x - e0) / (e1 - e0)));
  return t * t * (3 - 2 * t);
};

// 云场缓冲：一次生成，存 coverage / shade(受光) / edge(银边) 三通道。
// 尺寸 = 天空贴图同宽、上半球高度。逐像素 imageData 写入后缓存为离屏 canvas。
function buildCloudField() {
  const W = TEX_W, H = HORIZON;
  const cv = document.createElement('canvas');
  cv.width = W; cv.height = H;
  const ctx = cv.getContext('2d');
  const img = ctx.createImageData(W, H);
  const data = img.data;

  for (let y = 0; y < H; y++) {
    // 高度梯度：高空(y小)云稀薄丝缕，中层(y中)蓬松积云，近地平线(y大)密集但被雾洗淡。
    const hn = y / H;                                  // 0 天顶 -> 1 地平线
    const band = smoothstep(0.02, 0.22, hn) * (1 - smoothstep(0.80, 0.99, hn));
    for (let x = 0; x < W; x++) {
      const nx = x / W, ny = y / H;
      // 域扭曲：制造翻卷、非椭圆的自然轮廓（关键：不再是石块椭圆）。
      const warpX = fbm(nx * 3.1, ny * 5.2, 71, 3) - 0.5;
      const warpY = fbm(nx * 3.7, ny * 4.6, 137, 3) - 0.5;
      const wx = nx + warpX * 0.10;
      const wy = ny + warpY * 0.06;
      // 水平拉伸的 fbm：云带沿地平线方向排列，有透视感。
      let d = fbm(wx * 6.0, wy * 11.0, 911, 6);
      // 高频侵蚀（类 Worley 细节），打散平滑团块边缘。
      const erode = fbm(wx * 22.0, wy * 30.0, 523, 3);
      d = d * 0.82 + erode * 0.18;

      // coverage：阈值化 + 高度带遮罩 + 柔和羽化（不是硬切）。
      let cov = smoothstep(0.48, 0.70, d) * band;
      // 地平线附近云被大气洗淡，覆盖率略降、对比降低。
      cov *= 1 - 0.35 * smoothstep(0.62, 0.98, hn);

      // 受光/自阴影：云顶(y小)亮、云底(y大)暗；Beer-Lambert 近似厚度消光。
      const above = fbm(wx * 6.0, (wy - 0.06) * 11.0, 911, 6); // 上方厚度
      const thickness = Math.max(0, d - above + 0.28);
      const beer = Math.exp(-thickness * 2.6);                  // 自阴影
      let shade = 0.42 + 0.58 * beer;                           // 0.42 暗底 .. 1.0 亮顶
      // Powder 效应：边缘受光更亮。
      const powder = 1 - Math.exp(-smoothstep(0.02, 0.5, cov) * 2.2);
      shade *= 0.78 + 0.22 * powder;
      // 银边：coverage 中等的云缘，正对太阳侧更亮（太阳 x 由运行时决定，这里先存边缘强度）。
      const edge = smoothstep(0.05, 0.18, cov) * (1 - smoothstep(0.3, 0.62, cov));

      const i = (y * W + x) * 4;
      data[i]     = Math.round(Math.max(0, Math.min(1, cov)) * 255); // R = coverage
      data[i + 1] = Math.round(Math.max(0, Math.min(1, shade)) * 255); // G = shade
      data[i + 2] = Math.round(Math.max(0, Math.min(1, edge)) * 255); // B = silver-lining edge
      data[i + 3] = 255;
    }
  }
  ctx.putImageData(img, 0, 0);
  return { canvas: cv, imageData: img };
}
const CLOUD_FIELD = buildCloudField();

// 云重着色缓存：把 coverage/shade/edge 场按当前天气重着色。
// 云顶受光=暖白(cloudTint)，云底背光=冷灰蓝(混 skyMid+雾色，与远山同色系)，
// 近地平线云混雾色、降对比 → 与 3D 远山大气透视一致，消除"脱节"。
const CLOUD_TINT = (() => {
  const cv = document.createElement('canvas');
  cv.width = TEX_W; cv.height = HORIZON;
  const c = cv.getContext('2d');
  return { canvas: cv, ctx: c, img: c.createImageData(TEX_W, HORIZON) };
})();
const _ccLit = new THREE.Color(), _ccDark = new THREE.Color(), _ccFog = new THREE.Color(), _ccMix = new THREE.Color();

function recolorClouds(cur) {
  const src = CLOUD_FIELD.imageData.data;
  const dst = CLOUD_TINT.img.data;
  const density = cur.cloudDensity;

  // 云顶受光色、云底背光色（背光压向天空中色并与雾色混合 → 冷灰蓝，同远山）。
  _ccLit.copy(cur.cloudTint);
  _ccDark.copy(cur.cloudTint).lerp(cur.skyMid, 0.55).lerp(cur.fogColor, 0.22).multiplyScalar(0.62);
  _ccFog.copy(cur.fogColor).lerp(cur.skyHorizon, 0.35);
  const sunR = cur.celestialColor.r * 255, sunG = cur.celestialColor.g * 255, sunB = cur.celestialColor.b * 255;

  for (let y = 0; y < HORIZON; y++) {
    const hn = y / HORIZON;
    // 地平线大气混合权重：越高越接近 1，云越像远山一样被雾洗淡。
    const hazeMix = smoothstep(0.55, 0.98, hn) * 0.72;
    for (let x = 0; x < TEX_W; x++) {
      const i = (y * TEX_W + x) * 4;
      const cov = src[i] / 255;
      if (cov < 0.004) { dst[i + 3] = 0; continue; }
      const shade = src[i + 1] / 255;      // 0 暗底 .. 1 亮顶
      const edge = src[i + 2] / 255;       // 银边强度

      // 受光-背光插值。
      _ccMix.copy(_ccDark).lerp(_ccLit, shade);
      let r = _ccMix.r * 255, g = _ccMix.g * 255, b = _ccMix.b * 255;

      // 银边：云缘朝太阳方向偏暖亮（与日晕/月光同色）。
      if (edge > 0.01) {
        const silver = edge * 0.55;
        r += (sunR - r) * silver; g += (sunG - g) * silver; b += (sunB - b) * silver;
      }
      // 地平线大气雾：混向雾色、降对比（=远山透视）。
      if (hazeMix > 0.01) {
        r += (_ccFog.r * 255 - r) * hazeMix;
        g += (_ccFog.g * 255 - g) * hazeMix;
        b += (_ccFog.b * 255 - b) * hazeMix;
      }
      dst[i] = r; dst[i + 1] = g; dst[i + 2] = b;
      // alpha：coverage × 天气云量，近地平线略淡。
      dst[i + 3] = Math.round(Math.min(255, cov * density * 255 * (1 - hazeMix * 0.25)));
    }
  }
  CLOUD_TINT.ctx.putImageData(CLOUD_TINT.img, 0, 0);
  return CLOUD_TINT.canvas;
}

// 预渲染各背景剪影到离屏 canvas，避免每帧重画复杂几何。
function makeSilhouette(theme) {
  const cv = document.createElement('canvas');
  cv.width = TEX_W; cv.height = TEX_H;
  const c = cv.getContext('2d');
  const rnd = mulberry32({ mountains: 31, desert: 57, coast: 83, city: 11 }[theme.silhouette] || 7);
  const parse = (hex) => new THREE.Color(hex);

  const ridge = (baseY, amp, colorHex, snowHex, jag) => {
    c.fillStyle = colorHex;
    const peaks = [];
    c.beginPath(); c.moveTo(0, TEX_H);
    let x = -20;
    while (x < TEX_W + 40) {
      const step = jag ? 26 + rnd() * 58 : 90 + rnd() * 80;
      const px = x + step * 0.5;
      const py = baseY - (0.35 + rnd() * 0.65) * amp;
      peaks.push([px, py]);
      c.lineTo(px, py);
      x += step;
      c.lineTo(x, baseY - rnd() * 10);
    }
    c.lineTo(TEX_W, TEX_H); c.closePath(); c.fill();
    if (snowHex) {
      c.fillStyle = snowHex;
      for (const [px, py] of peaks) {
        if (py > baseY - amp * 0.55) continue;
        const h = Math.min(amp * 0.42, (baseY - py) * 0.55);
        const w = jag ? 9 + rnd() * 10 : 0;
        if (w > 0) {
          c.beginPath();
          c.moveTo(px, py); c.lineTo(px - w, py + h); c.lineTo(px, py + h * 0.62);
          c.lineTo(px + w, py + h); c.closePath(); c.fill();
        }
      }
    }
  };

  if (theme.silhouette === 'mountains') {
    // 3D 侵蚀山脉由 SkyMountains.js 独占渲染（Musgrave 分形 + 高度雾 + 雪线），
    // 这里不再烘焙 2D 三角剪影——否则 2D 剪影画在天空穹顶上会遮住真实 3D 山体。
    // 仅保留天空渐变与散射，地平线以下交给 3D 山体。
  } else if (theme.silhouette === 'desert') {
    // 平滑沙丘：二次贝塞尔波峰。
    const dune = (baseY, amp, colorHex) => {
      c.fillStyle = colorHex; c.beginPath(); c.moveTo(0, TEX_H);
      c.lineTo(0, baseY);
      let x = 0;
      while (x < TEX_W) {
        const nx = x + 150 + rnd() * 170;
        c.quadraticCurveTo((x + nx) / 2, baseY - amp * (0.5 + rnd() * 0.5), nx, baseY - rnd() * 8);
        x = nx;
      }
      c.lineTo(TEX_W, TEX_H); c.closePath(); c.fill();
    };
    dune(HORIZON + 10, 52, theme.far);
    dune(HORIZON + 26, 32, theme.near);
  } else if (theme.silhouette === 'coast') {
    // 海面已在 ground 渐变里；这里画远处低矮岛屿 + 一条亮的水天线。
    c.fillStyle = theme.far;
    for (let i = 0; i < 7; i++) {
      const x = rnd() * TEX_W, w = 60 + rnd() * 150, h = 6 + rnd() * 18;
      c.beginPath(); c.ellipse(x, HORIZON + 2, w, h, 0, Math.PI, 0); c.fill();
    }
    c.fillStyle = theme.near;
    for (let i = 0; i < 4; i++) {
      const x = rnd() * TEX_W, w = 40 + rnd() * 90, h = 4 + rnd() * 10;
      c.beginPath(); c.ellipse(x, HORIZON + 16, w, h, 0, Math.PI, 0); c.fill();
    }
    // 海面细碎高光
    c.fillStyle = cssAlpha(parse(theme.snow), 0.28);
    for (let i = 0; i < 90; i++) {
      const x = rnd() * TEX_W, y = HORIZON + 20 + rnd() * (TEX_H - HORIZON - 24);
      c.fillRect(x, y, 4 + rnd() * 22, 1);
    }
  } else if (theme.silhouette === 'city') {
    // 天际线：两排高低错落的楼 + 零星暖色窗灯。
    const row = (baseY, hMin, hMax, colorHex, windows) => {
      c.fillStyle = colorHex;
      let x = -10;
      while (x < TEX_W + 10) {
        const w = 10 + rnd() * 30, h = hMin + rnd() * (hMax - hMin);
        c.fillRect(x, baseY - h, w, h + 30);
        if (windows) {
          c.fillStyle = theme.snow;
          for (let wy = baseY - h + 6; wy < baseY - 4; wy += 9) {
            for (let wx = x + 3; wx < x + w - 3; wx += 7) {
              if (rnd() > 0.72) c.fillRect(wx, wy, 2, 3);
            }
          }
          c.fillStyle = colorHex;
        }
        x += w + 2 + rnd() * 6;
      }
    };
    row(HORIZON + 10, 26, 78, theme.far, false);
    row(HORIZON + 26, 18, 54, theme.near, true);
  }
  return cv;
}

// 把目标预设解析为一组统一的可插值数值（THREE.Color / Vector3 / number）。
function resolveTarget(weatherId, backgroundId) {
  const w = WEATHERS[weatherId] || WEATHERS.clear;
  const bg = BACKGROUNDS[backgroundId] || BACKGROUNDS.mountains;
  return {
    skyTop: new THREE.Color(w.skyTop),
    skyMid: new THREE.Color(w.skyMid),
    skyHorizon: new THREE.Color(w.skyHorizon).lerp(new THREE.Color(bg.horizon), 0.22),
    scatter: new THREE.Color(w.scatter),
    ground: new THREE.Color(bg.ground),
    fogColor: new THREE.Color(w.fogColor),
    fogDensity: w.fogDensity,
    sunColor: new THREE.Color(w.sunColor),
    sunIntensity: w.sunIntensity,
    sunDir: new THREE.Vector3(...w.sunDir).normalize(),
    hemiSky: new THREE.Color(w.hemiSky),
    hemiGround: new THREE.Color(w.hemiGround),
    hemiIntensity: w.hemiIntensity,
    fillColor: new THREE.Color(w.fillColor),
    fillIntensity: w.fillIntensity,
    exposure: w.exposure,
    environmentIntensity: w.environmentIntensity,
    cloudDensity: w.cloudDensity,
    cloudTint: new THREE.Color(w.cloudTint),
    cloudSpeed: w.cloudSpeed,
    mieG: w.mieG,
    celestialColor: new THREE.Color(w.celestialColor),
    celestialGlow: new THREE.Color(w.celestialGlow),
    celestialSize: w.celestialSize,
    celestialOn: w.celestial === 'none' ? 0 : 1,
    isMoon: w.celestial === 'moon' ? 1 : 0,
    haze: w.haze,
    silhouetteDim: w.silhouetteDim,
  };
}

const COLOR_KEYS = [
  'skyTop', 'skyMid', 'skyHorizon', 'scatter', 'ground', 'fogColor', 'sunColor',
  'hemiSky', 'hemiGround', 'fillColor', 'cloudTint', 'celestialColor', 'celestialGlow',
];
const NUM_KEYS = [
  'fogDensity', 'sunIntensity', 'hemiIntensity', 'fillIntensity', 'exposure',
  'environmentIntensity', 'cloudDensity', 'cloudSpeed', 'mieG', 'celestialSize',
  'celestialOn', 'isMoon', 'haze', 'silhouetteDim',
];
const EPS_COLOR = 0.002, EPS_NUM = 1e-4;

export function createEnvironmentManager(scene, renderer, lighting = {}) {
  const { sun, hemi, fill } = lighting;

  let weatherId = 'clear';
  let backgroundId = 'mountains';
  let target = resolveTarget(weatherId, backgroundId);
  const cur = resolveTarget(weatherId, backgroundId); // 初始即默认，避免开场突变
  const cloneTarget = () => resolveTarget(weatherId, backgroundId);

  // 隐藏 Terrain.js 自带的天空穹顶 / 太阳圆盘（本管理器接管天空）。
  // 它们 renderOrder <= -90 且为 sky/sun 专用材质，隐藏后不影响地面与远山。
  const hiddenPrev = [];
  scene.traverse((o) => {
    if (o.isMesh && o.renderOrder <= -90) {
      hiddenPrev.push([o, o.visible]);
      o.visible = false;
    }
  });

  // ---------- 天空穹顶（唯一承载天空渐变 + 剪影 + 天体） ----------
  const canvas = document.createElement('canvas');
  canvas.width = TEX_W; canvas.height = TEX_H;
  const ctx = canvas.getContext('2d');
  const skyTexture = new THREE.CanvasTexture(canvas);
  skyTexture.colorSpace = THREE.SRGBColorSpace;
  skyTexture.wrapS = THREE.RepeatWrapping;
  skyTexture.minFilter = THREE.LinearFilter;
  skyTexture.magFilter = THREE.LinearFilter;

  const skyDome = new THREE.Mesh(
    new THREE.SphereGeometry(760, 48, 32),
    new THREE.MeshBasicMaterial({
      map: skyTexture, side: THREE.BackSide, depthWrite: false, fog: false, toneMapped: false,
    })
  );
  skyDome.renderOrder = -100;
  skyDome.frustumCulled = false;
  scene.add(skyDome);

  // scene.background 同步为天顶色（作为天空穹顶失效时的兜底），满足"切换改 scene.background"。
  // 但若已有外部天空（CloudHdri 的真 HDR）接管，则不要覆盖它（否则天空变纯色/变黑）。
  if (!scene.userData.externalSkyActive) scene.background = new THREE.Color().copy(cur.skyTop);

  const silCache = {};
  for (const id of BACKGROUND_IDS) silCache[id] = makeSilhouette(BACKGROUNDS[id]);
  let prevBackground = backgroundId;
  let bgBlend = 1; // 0=旧剪影, 1=新剪影

  let cloudPhase = 0;
  let fogPhase = 0;
  let regenTimer = 0;
  let cloudsEnabled = true; // 与 sky-artist 的云 plane 混合时可关掉本模块体积云，避免重复堆叠
  let silhouettesEnabled = true; // 接入 sky-artist 的 3D 远山时由 team-lead 关闭，避免 2D 三角锥遮挡
  let disposed = false;

  // 复用的中间色，避免每帧 new THREE.Color。
  const _c1 = new THREE.Color(), _c2 = new THREE.Color(),
        _c3 = new THREE.Color(), _c4 = new THREE.Color();

  function drawSky() {
    // 天体屏幕位置（散射与光晕都要以它为焦点）。
    const az = Math.atan2(cur.sunDir.x, cur.sunDir.z);
    const el = Math.asin(THREE.MathUtils.clamp(cur.sunDir.y, -1, 1));
    const sunX = ((az / (Math.PI * 2)) + 0.5) * TEX_W;
    const sunY = (0.5 - el / Math.PI) * TEX_H;

    // ---- ① 物理大气渐变（Preetham/three.js Sky.js 结构）----
    // 色标位置由 air-mass(Kasten-Young) 决定：低空光程剧变→色标更密→真实天空
    // 低空梯度陡、高空平缓；节点色由天顶/中层/地平线三色按散射权重插值。
    const g = ctx.createLinearGradient(0, 0, 0, HORIZON + 2);
    const anchors = [cur.skyTop, _c1.copy(cur.skyTop).lerp(cur.skyMid, 0.62),
                     cur.skyMid, _c2.copy(cur.skyMid).lerp(cur.skyHorizon, 0.5),
                     _c3.copy(cur.skyHorizon).lerp(cur.scatter, 0.4), cur.skyHorizon];
    // 把 colors[0..5] 映射到 SKY_STOPS[0..8]，低空过渡更细。
    for (let i = 0; i < SKY_STOPS.length; i++) {
      const f = (i / (SKY_STOPS.length - 1)) * (anchors.length - 1);
      const ai = Math.min(anchors.length - 2, Math.floor(f));
      const t = f - ai;
      _c4.copy(anchors[ai]).lerp(anchors[ai + 1], t);
      g.addColorStop(SKY_STOPS[i], _c4.getStyle());
    }
    ctx.fillStyle = g; ctx.fillRect(0, 0, TEX_W, HORIZON + 2);

    // ---- ② 米氏前向散射辉光（Henyey-Greenstein 相函数驱动）----
    // three.js Sky.js / Bruneton / GT7 SkySim 共用：日晕强度 = HG(cosγ, g)。
    // g 越大（晴/黄昏 0.80~0.86）峰越窄越锐；雾天 0.68 更宽更散。
    if (cur.haze > 0.05) {
      const sc = cur.scatter;
      const R = TEX_W * 0.46;
      const peak = hgPhase(1, cur.mieG);            // γ=0 时峰值，用于归一化
      const glow = ctx.createRadialGradient(sunX, HORIZON - 6, 4, sunX, HORIZON - 6, R);
      for (let i = 0; i <= 8; i++) {
        const t = i / 8;
        // 径向距离→散射角 γ（贴图上 1px ≈ π/TEX_W 弧度的一半尺度）
        const gamma = t * 1.15;
        const phase = hgPhase(Math.cos(gamma), cur.mieG) / peak; // 0..1 物理衰减
        glow.addColorStop(t, cssAlpha(sc, Math.max(0, phase) * 0.46 * cur.haze / 0.42));
      }
      for (const ox of [-TEX_W, 0, TEX_W]) {
        ctx.save(); ctx.translate(ox, 0);
        ctx.fillStyle = glow; ctx.fillRect(sunX - R, HORIZON - 6 - R, R * 2, R * 2);
        ctx.restore();
      }
      // 贴地平线暖色带（前向散射在低空拉长，米氏光程随 air-mass 增大）
      const band = ctx.createLinearGradient(0, HORIZON - 46, 0, HORIZON + 4);
      band.addColorStop(0, cssAlpha(sc, 0));
      band.addColorStop(1, cssAlpha(sc, 0.30 * Math.min(1.35, airMass(0.08) / 12)));
      ctx.fillStyle = band; ctx.fillRect(0, HORIZON - 46, TEX_W, 50);
    }

    // ---- ③ 高空薄雾带：两三条极淡的水平带，增加层次 ----
    if (cloudsEnabled) {
      const thin = ctx.createLinearGradient(0, HORIZON * 0.42, 0, HORIZON * 0.72);
      thin.addColorStop(0, cssAlpha(cur.cloudTint, 0));
      thin.addColorStop(0.5, cssAlpha(cur.cloudTint, 0.05 * cur.cloudDensity + 0.015));
      thin.addColorStop(1, cssAlpha(cur.cloudTint, 0));
      ctx.fillStyle = thin; ctx.fillRect(0, HORIZON * 0.42, TEX_W, HORIZON * 0.3);
    }

    // 地平线以下大地
    const gg = ctx.createLinearGradient(0, HORIZON, 0, TEX_H);
    gg.addColorStop(0, cur.ground.getStyle());
    const darkGround = cur.ground.clone().multiplyScalar(0.62);
    gg.addColorStop(1, darkGround.getStyle());
    ctx.fillStyle = gg; ctx.fillRect(0, HORIZON, TEX_W, TEX_H - HORIZON);

    // ---- ④ 体积云：fbm 噪声场重着色 + 水平漂移（不再画石块椭圆）----
    // 两层视差：远景云层更淡、漂移更慢；近景云层对比更强、漂移更快。
    if (cloudsEnabled && cur.cloudDensity > 0.01) {
      const cloudCv = recolorClouds(cur);
      // 漂移偏移（像素），随天气云速变化；取模保证无缝。
      const drift1 = (cloudPhase * 9.0 * cur.cloudSpeed) % TEX_W;
      const drift2 = (cloudPhase * 15.0 * cur.cloudSpeed) % TEX_W;
      // 远层：整体压暗压淡、微微上移拉远（低对比=大气透视，与远山一致）。
      ctx.save();
      ctx.globalAlpha = 0.62;
      for (const dx of [-drift1 - TEX_W, -drift1, -drift1 + TEX_W]) {
        ctx.drawImage(cloudCv, dx, -6, TEX_W, HORIZON);
      }
      ctx.restore();
      // 近层：正常对比、更快漂移、轻微放大。
      ctx.save();
      ctx.globalAlpha = 0.92;
      for (const dx of [-drift2 - TEX_W, -drift2, -drift2 + TEX_W]) {
        ctx.drawImage(cloudCv, dx, 0, TEX_W, HORIZON);
      }
      ctx.restore();
    }

    // ---- ⑤ 天体：多层光晕 + 大气辉光 + 本体（含月面环形山）----
    if (cur.celestialOn > 0.5 && cur.celestialSize > 0) {
      const R = cur.celestialSize;
      for (const ox of [-TEX_W, 0, TEX_W]) {
        const x = sunX + ox;
        if (x + R * 12 < 0 || x - R * 12 > TEX_W) continue;
        // 外层大气辉光（很大很淡）
        const big = R * 11;
        const aura = ctx.createRadialGradient(x, sunY, R * 0.6, x, sunY, big);
        aura.addColorStop(0, cssAlpha(cur.celestialGlow, 0.30));
        aura.addColorStop(0.22, cssAlpha(cur.celestialGlow, 0.14));
        aura.addColorStop(0.6, cssAlpha(cur.celestialGlow, 0.035));
        aura.addColorStop(1, cssAlpha(cur.celestialGlow, 0));
        ctx.fillStyle = aura; ctx.fillRect(x - big, sunY - big, big * 2, big * 2);
        // 中层光晕
        const halo = ctx.createRadialGradient(x, sunY, 1, x, sunY, R * 5);
        halo.addColorStop(0, cssAlpha(cur.celestialColor, 0.98));
        halo.addColorStop(0.16, cssAlpha(cur.celestialGlow, 0.7));
        halo.addColorStop(0.45, cssAlpha(cur.celestialGlow, 0.2));
        halo.addColorStop(1, cssAlpha(cur.celestialGlow, 0));
        ctx.fillStyle = halo; ctx.fillRect(x - R * 5, sunY - R * 5, R * 10, R * 10);
        // 本体：径向渐变让圆盘中心更亮、边缘略暗（发光体质感）
        const core = ctx.createRadialGradient(x - R * 0.2, sunY - R * 0.2, R * 0.1, x, sunY, R);
        core.addColorStop(0, cssAlpha(cur.celestialColor, 1));
        core.addColorStop(0.72, cssAlpha(cur.celestialColor, 0.97));
        core.addColorStop(1, cssAlpha(cur.celestialGlow, 0.85));
        ctx.fillStyle = core; ctx.beginPath(); ctx.arc(x, sunY, R, 0, Math.PI * 2); ctx.fill();
        if (cur.isMoon > 0.5) {
          ctx.fillStyle = cssAlpha(cur.celestialGlow, 0.42);
          ctx.beginPath(); ctx.arc(x - R * 0.28, sunY - R * 0.18, R * 0.22, 0, Math.PI * 2); ctx.fill();
          ctx.beginPath(); ctx.arc(x + R * 0.3, sunY + R * 0.26, R * 0.16, 0, Math.PI * 2); ctx.fill();
          ctx.beginPath(); ctx.arc(x + R * 0.05, sunY - R * 0.42, R * 0.12, 0, Math.PI * 2); ctx.fill();
        }
      }
    }

    // ---- ⑥ 远景剪影（背景主题切换时交叉淡化；接入 3D 远山时可关闭）----
    if (silhouettesEnabled) {
      ctx.save();
      if (bgBlend < 1) { ctx.globalAlpha = 1 - bgBlend; ctx.drawImage(silCache[prevBackground], 0, 0); }
      if (bgBlend > 0) { ctx.globalAlpha = bgBlend; ctx.drawImage(silCache[backgroundId], 0, 0); }
      ctx.restore();
    }

    // ---- ⑦ 地平线大气雾霭：把剪影融入雾色，夜景额外压暗 ----
    const fogCss = cur.fogColor;
    const hz = ctx.createLinearGradient(0, HORIZON - 70, 0, HORIZON + 92);
    hz.addColorStop(0, cssAlpha(fogCss, 0));
    hz.addColorStop(0.45, cssAlpha(fogCss, cur.haze * 0.9));
    hz.addColorStop(1, cssAlpha(fogCss, cur.haze));
    ctx.fillStyle = hz; ctx.fillRect(0, HORIZON - 70, TEX_W, 164);
    if (silhouettesEnabled && cur.silhouetteDim > 0.01) {
      const dimH = HORIZON + 110 - (HORIZON - 80);
      const dim = ctx.createLinearGradient(0, HORIZON - 80, 0, HORIZON + 110);
      dim.addColorStop(0, 'rgba(0,0,0,0)');
      dim.addColorStop(1, `rgba(0,0,0,${cur.silhouetteDim.toFixed(3)})`);
      ctx.fillStyle = dim; ctx.fillRect(0, HORIZON - 80, TEX_W, dimH);
    }

    skyTexture.needsUpdate = true;
  }

  // 把当前插值后的天气量同步给跨模块大气快照（供远山/雾霭穹顶等读取）。
  function syncAtmosphere() {
    const a = atmosphereState;
    a.active = true;
    a.weatherId = weatherId;
    a.fogColor.copy(cur.fogColor);
    a.skyTop.copy(cur.skyTop);
    a.skyMid.copy(cur.skyMid);
    a.skyHorizon.copy(cur.skyHorizon);
    a.sunColor.copy(cur.sunColor);
    a.sunDir.copy(cur.sunDir);
    a.sunIntensity = cur.sunIntensity;
    a.hemiSky.copy(cur.hemiSky);
    a.hemiGround.copy(cur.hemiGround);
    a.hemiIntensity = cur.hemiIntensity;
    a.haze = cur.haze;
    a.fogDensity = cur.fogDensity;
    a.cloudDensity = cur.cloudDensity;
    a.cloudTint.copy(cur.cloudTint);
    a.isMoon = cur.isMoon;
    a.exposure = cur.exposure;
    a.time = fogPhase;
  }

  function applyLighting() {
    syncAtmosphere();
    if (sun) {
      sun.color.copy(cur.sunColor);
      sun.intensity = cur.sunIntensity;
      sun.position.copy(cur.sunDir).multiplyScalar(150);
    }
    if (hemi) {
      hemi.color.copy(cur.hemiSky);
      hemi.groundColor.copy(cur.hemiGround);
      hemi.intensity = cur.hemiIntensity;
    }
    if (fill) {
      fill.color.copy(cur.fillColor);
      fill.intensity = cur.fillIntensity;
    }
    if (scene.fog && scene.fog.isFogExp2) {
      scene.fog.color.copy(cur.fogColor);
      scene.fog.density = Math.max(0.0001, cur.fogDensity * (1 + 0.04 * Math.sin(fogPhase * 0.9)));
    }
    renderer.toneMappingExposure = cur.exposure;
    if ('environmentIntensity' in scene) scene.environmentIntensity = cur.environmentIntensity;
    // 外部天空接管（如 CloudHdri 的真 HDR）时不再每帧覆盖 background——
    // 否则 HDR 天空/云每帧被抹成纯色，这就是"方案C看不到云"的根因。
    if (scene.userData.externalSkyActive) return;
    if (scene.background && scene.background.isColor) scene.background.copy(cur.skyTop);
    else scene.background = new THREE.Color().copy(cur.skyTop);
  }

  drawSky();
  applyLighting();

  function setWeather(id) {
    if (!WEATHERS[id] || id === weatherId) return;
    weatherId = id;
    target = cloneTarget();
  }

  function setBackground(id) {
    if (!BACKGROUNDS[id] || id === backgroundId) return;
    prevBackground = backgroundId;
    backgroundId = id;
    bgBlend = 0;
    target = cloneTarget();
  }

  function update(dt = 0, cameraPos) {
    if (disposed) return;
    dt = Math.min(0.1, Math.max(0, dt));

    // 天空穹顶跟随相机：真 skybox 行为，消除车移动时的视差并防止驶出穹顶。
    if (cameraPos && cameraPos.isVector3) skyDome.position.copy(cameraPos);

    // 帧率无关的平滑过渡（时间常数 ~0.4s）。
    const k = 1 - Math.exp(-dt * 2.6);
    for (const key of COLOR_KEYS) cur[key].lerp(target[key], k);
    const v3 = cur.sunDir;
    v3.lerp(target.sunDir, k);
    if (v3.lengthSq() > 1e-6) v3.normalize(); else v3.copy(target.sunDir);
    for (const key of NUM_KEYS) {
      const d = target[key] - cur[key];
      cur[key] = Math.abs(d) < EPS_NUM * 10 ? target[key] : cur[key] + d * k;
    }

    if (bgBlend < 1) bgBlend = Math.min(1, bgBlend + dt / 0.9);
    cloudPhase += dt;
    fogPhase += dt;

    applyLighting();

    // 云漂移需要重画贴图；限流到约 12fps，兼顾流畅与开销。
    regenTimer -= dt;
    if (regenTimer <= 0) {
      drawSky();
      regenTimer = 0.08;
    }
  }

  function getState() {
    return { weather: weatherId, background: backgroundId };
  }

  // 与 sky-artist 的云 plane 混合时关掉本模块体积云（天空渐变/散射/天体保留）。
  function setCloudsEnabled(enabled) {
    const next = !!enabled;
    if (next === cloudsEnabled) return;
    cloudsEnabled = next;
    drawSky(); // 立即重画，不等下一帧限流
  }

  // 接入 sky-artist 的 3D 远山时关掉本模块 2D 剪影（灰三角锥），
  // 天空渐变/散射/云/天体保留；背景主题转由 mountains.setTheme(id) 驱动。
  function setSilhouettesEnabled(enabled) {
    const next = !!enabled;
    if (next === silhouettesEnabled) return;
    silhouettesEnabled = next;
    drawSky();
  }

  function dispose() {
    if (disposed) return;
    disposed = true;
    atmosphereState.active = false;
    scene.remove(skyDome);
    skyDome.geometry.dispose();
    skyDome.material.dispose();
    skyTexture.dispose();
    for (const [o, v] of hiddenPrev) o.visible = v;
    hiddenPrev.length = 0;
  }

  return {
    setWeather,
    setBackground,
    getState,
    setCloudsEnabled,
    setSilhouettesEnabled,
    update,
    dispose,
    // 暴露给 UI 的可选项（只读数组）
    weatherOptions: WEATHER_IDS.slice(),
    backgroundOptions: BACKGROUND_IDS.slice(),
    weatherNames: WEATHER_IDS.map((id) => WEATHERS[id].name),
    backgroundNames: BACKGROUND_IDS.map((id) => BACKGROUNDS[id].name),
  };
}
