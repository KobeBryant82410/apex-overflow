/**
 * GaugeTextures.js — 程序化仪表盘材质库（无外部资源）
 * ---------------------------------------------------------------------------
 * 灵感来源：GT7 / Forza Motorsport / DiRT 的驾驶舱仪表分层渲染思路——
 *   「金属拉丝底 + 背光刻度 + 实体指针 + 玻璃面罩」四个物理层各自成像。
 *   详见 docs/GAUGE_TEXTURE.md（含查证来源与参数依据）。
 *
 * 本模块只在“被调用时”访问 document/OffscreenCanvas，import 本身零副作用，
 * 便于 Node 端用 canvas mock 做无浏览器验证（见文档“验证”一节）。
 *
 * 所有导出函数默认返回 PNG data URL 字符串，可直接用于：
 *   - CSS:  background-image: url("data:image/png;base64,...")
 *   - SVG:  <image href="data:image/png;base64,..."/>
 * 如需原始 canvas，可传入 opts.returnCanvas = true。
 */

// ── 通用工具 ───────────────────────────────────────────────────────────────

const clamp255 = (v) => (v < 0 ? 0 : v > 255 ? 255 : v);

/** 确定性 PRNG（mulberry32）：保证每次生成的贴图一致，避免重载时纹理跳变。 */
function mulberry32(seed) {
  let a = seed >>> 0;
  return function () {
    a |= 0;
    a = (a + 0x6d2b79f5) | 0;
    let t = Math.imul(a ^ (a >>> 15), 1 | a);
    t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

/** 取得一个 2D canvas；浏览器优先 DOM canvas，Node 可注入 mock 或 OffscreenCanvas。 */
function getCanvas(w, h) {
  if (typeof document !== 'undefined' && typeof document.createElement === 'function') {
    const c = document.createElement('canvas');
    c.width = w; c.height = h;
    return c;
  }
  if (typeof OffscreenCanvas !== 'undefined') return new OffscreenCanvas(w, h);
  throw new Error('[GaugeTextures] 无可用 canvas 实现（需要 document 或 OffscreenCanvas）');
}

/** 统一出口：返回 data URL 或原始 canvas。 */
function finish(canvas, opts) {
  return opts && opts.returnCanvas
    ? canvas
    : (canvas && typeof canvas.toDataURL === 'function' ? canvas.toDataURL('image/png') : '');
}

/** 细噪点：用 ImageData 叠加低幅度噪声。任何环境不支持时静默跳过（不影响主效果）。 */
function addFineNoise(ctx, w, h, rnd, amplitude = 12) {
  try {
    if (typeof ctx.getImageData !== 'function' || typeof ctx.putImageData !== 'function') return;
    const img = ctx.getImageData(0, 0, w, h);
    const d = img.data;
    for (let i = 0; i < d.length; i += 4) {
      const n = (rnd() - 0.5) * amplitude;
      d[i] = clamp255(d[i] + n);
      d[i + 1] = clamp255(d[i + 1] + n);
      d[i + 2] = clamp255(d[i + 2] + n);
    }
    ctx.putImageData(img, 0, 0);
  } catch (_e) {
    /* canvas mock / 跨域限制：跳过噪点层 */
  }
}

// ── 1. 表盘底纹 ────────────────────────────────────────────────────────────

/**
 * 生成表盘底纹：径向拉丝（各向异性高光）+ 同心圆刻痕 + 细微噪点 + 明暗渐变。
 * rpm 偏冷（青蓝拉丝高光），speed 偏暖（琥珀高光），与现有 HUD 配色呼应。
 *
 * @param {'rpm'|'speed'} type 表盘类型
 * @param {{size?:number, seed?:number, returnCanvas?:boolean}} [opts]
 * @returns {string|HTMLCanvasElement} PNG data URL（默认）或 canvas
 */
export function createGaugeFaceTexture(type = 'rpm', opts = {}) {
  const size = opts.size || 512;
  const cool = type === 'rpm';
  const rnd = mulberry32(opts.seed != null ? opts.seed : (cool ? 0x47504d31 : 0x53504545));
  const canvas = getCanvas(size, size);
  const ctx = canvas.getContext('2d');
  const cx = size / 2, cy = size / 2, R = size / 2;

  // 基础径向渐变：中心略亮、边缘压暗（模拟表盘受光与遮光罩阴影）
  const base = ctx.createRadialGradient(cx, cy * 0.78, size * 0.04, cx, cy, R);
  base.addColorStop(0, cool ? '#1b2530' : '#221f1b');
  base.addColorStop(0.55, '#121920');
  base.addColorStop(1, '#05090e');
  ctx.fillStyle = base;
  ctx.fillRect(0, 0, size, size);

  // 径向拉丝：数百条从中心发散的细线，模拟车床“太阳纹”的切向微划痕。
  // 关键点是方向性——高光沿划痕拉长；用明暗交替而非单一灰噪点来体现各向异性。
  ctx.save();
  ctx.translate(cx, cy);
  const spokes = 720;
  for (let i = 0; i < spokes; i++) {
    const a = (i / spokes) * Math.PI * 2 + (rnd() - 0.5) * 0.005;
    const inner = R * 0.05;
    const outer = R * (0.9 + rnd() * 0.09);
    const bright = rnd() > 0.5;
    ctx.strokeStyle = bright
      ? `rgba(214,232,250,${(0.010 + rnd() * 0.020).toFixed(4)})`
      : `rgba(0,0,0,${(0.018 + rnd() * 0.032).toFixed(4)})`;
    ctx.lineWidth = 0.6 + rnd() * 0.9;
    ctx.beginPath();
    ctx.moveTo(Math.cos(a) * inner, Math.sin(a) * inner);
    ctx.lineTo(Math.cos(a) * outer, Math.sin(a) * outer);
    ctx.stroke();
  }
  ctx.restore();

  // 同心圆刻痕（CNC 车削纹）：一暗一亮的细环对，避免过度 bump 变成“灯芯绒”
  ctx.save();
  ctx.translate(cx, cy);
  for (let r = R * 0.08; r < R * 0.985; r += 3.2) {
    ctx.strokeStyle = `rgba(0,0,0,${(0.045 + rnd() * 0.055).toFixed(4)})`;
    ctx.lineWidth = 1;
    ctx.beginPath(); ctx.arc(0, 0, r, 0, Math.PI * 2); ctx.stroke();
    ctx.strokeStyle = `rgba(255,255,255,${(0.006 + rnd() * 0.012).toFixed(4)})`;
    ctx.beginPath(); ctx.arc(0, 0, r + 1, 0, Math.PI * 2); ctx.stroke();
  }
  ctx.restore();

  // 各向异性高光带：一条斜向、克制的镜面光条（拉丝金属的“工艺感”来源）
  const sheen = ctx.createLinearGradient(cx - R, cy - R, cx + R * 0.35, cy + R * 0.75);
  sheen.addColorStop(0, 'rgba(255,255,255,0)');
  sheen.addColorStop(0.40, cool ? 'rgba(120,190,230,0.045)' : 'rgba(255,190,110,0.040)');
  sheen.addColorStop(0.50, 'rgba(255,255,255,0.070)');
  sheen.addColorStop(0.60, cool ? 'rgba(120,190,230,0.035)' : 'rgba(255,190,110,0.030)');
  sheen.addColorStop(1, 'rgba(255,255,255,0)');
  ctx.fillStyle = sheen;
  ctx.fillRect(0, 0, size, size);

  // 边缘暗角：强化“表盘嵌入罩内”的深度
  const vignette = ctx.createRadialGradient(cx, cy, R * 0.55, cx, cy, R);
  vignette.addColorStop(0, 'rgba(0,0,0,0)');
  vignette.addColorStop(1, 'rgba(0,0,0,0.55)');
  ctx.fillStyle = vignette;
  ctx.fillRect(0, 0, size, size);

  addFineNoise(ctx, size, size, rnd, 12);
  return finish(canvas, opts);
}

// ── 2. 指针 ────────────────────────────────────────────────────────────────

/**
 * 生成指针贴图：横向金属渐变 + 高光线 + 柔和投影 + 针尖背光。
 * 指针朝上，旋转轴在底部中央（CSS 用 transform-origin: 50% ~97%）。
 *
 * @param {'ice'|'amber'} accent 针尖/主色，默认 'ice'（速度表）；rpm 可传 'amber'
 * @param {{width?:number, height?:number, seed?:number, returnCanvas?:boolean}} [opts]
 * @returns {string|HTMLCanvasElement} PNG data URL（默认，带透明通道）或 canvas
 */
export function createNeedleTexture(accent = 'ice', opts = {}) {
  const w = opts.width || 128;
  const h = opts.height || 256;
  const rnd = mulberry32(opts.seed != null ? opts.seed : 0x4e454544);
  const canvas = getCanvas(w, h);
  const ctx = canvas.getContext('2d');
  const px = w / 2, baseY = h - 8, tipY = 8;

  // 指针轮廓：细长楔形，底部略宽形成“配重”视觉
  const shape = (dx = 0, dy = 0) => {
    ctx.beginPath();
    ctx.moveTo(px + dx, tipY + dy);
    ctx.lineTo(px + 5 + dx, baseY - 52 + dy);
    ctx.lineTo(px + 7 + dx, baseY + dy);
    ctx.lineTo(px - 7 + dx, baseY + dy);
    ctx.lineTo(px - 5 + dx, baseY - 52 + dy);
    ctx.closePath();
  };

  // 柔和投影：指针悬于表盘上方 1–3mm，投影朝内且低不透明度（不盖住刻度）
  for (let i = 4; i >= 1; i--) {
    ctx.fillStyle = `rgba(0,0,0,${(0.05 + (5 - i) * 0.02).toFixed(3)})`;
    shape(1.6 * i, 1.2 * i);
    ctx.fill();
  }

  // 金属主体：横向渐变模拟圆柱/镀铬针的卷光（暗边→亮带→暗边）
  const warm = accent === 'amber';
  const metal = ctx.createLinearGradient(px - 8, 0, px + 8, 0);
  metal.addColorStop(0, '#121924');
  metal.addColorStop(0.22, warm ? '#8a5a12' : '#5d7690');
  metal.addColorStop(0.40, warm ? '#ffcf72' : '#ffffff');
  metal.addColorStop(0.52, warm ? '#ffb020' : '#cfe2f5');
  metal.addColorStop(0.72, warm ? '#7a4d0f' : '#4a6076');
  metal.addColorStop(1, '#0a0f16');
  ctx.fillStyle = metal;
  shape();
  ctx.fill();

  // 高光线：沿针身的一条冷白镜面线，让指针“立”起来
  ctx.strokeStyle = 'rgba(255,255,255,0.85)';
  ctx.lineWidth = 1.2;
  ctx.beginPath();
  ctx.moveTo(px - 1, tipY + 6);
  ctx.lineTo(px - 1.6, baseY - 6);
  ctx.stroke();

  // 针尖背光点：HDR 自发光观感（CSS 侧可再叠 box-shadow/bloom）
  const glow = ctx.createRadialGradient(px, tipY + 4, 0, px, tipY + 4, 14);
  glow.addColorStop(0, warm ? 'rgba(255,214,120,0.9)' : 'rgba(235,248,255,0.9)');
  glow.addColorStop(1, 'rgba(255,255,255,0)');
  ctx.fillStyle = glow;
  ctx.beginPath(); ctx.arc(px, tipY + 4, 14, 0, Math.PI * 2); ctx.fill();

  // 轴孔底座（暗金属），中心留空由 SVG/CSS 的 hub 覆盖
  const hub = ctx.createRadialGradient(px, baseY - 2, 1, px, baseY - 2, 10);
  hub.addColorStop(0, '#3a4654');
  hub.addColorStop(0.7, '#111820');
  hub.addColorStop(1, '#05080c');
  ctx.fillStyle = hub;
  ctx.beginPath(); ctx.arc(px, baseY - 2, 9, 0, Math.PI * 2); ctx.fill();

  addFineNoise(ctx, w, h, rnd, 6);
  return finish(canvas, opts);
}

// ── 3. 燃油条 ──────────────────────────────────────────────────────────────

/**
 * 生成燃油条底纹：12 段离散刻度 + 金属倒角边框 + 琥珀渐变 + 红色警戒区。
 * 作为 `.fuel-track` 的背景；动态油量条（#fuelBar）仍叠在其上。
 *
 * @param {{width?:number, height?:number, segments?:number, warnRatio?:number,
 *          seed?:number, returnCanvas?:boolean}} [opts]
 * @returns {string|HTMLCanvasElement} PNG data URL（默认）或 canvas
 */
export function createFuelBarTexture(opts = {}) {
  const w = opts.width || 480;
  const h = opts.height || 40;
  const segments = opts.segments || 12;
  const warnRatio = opts.warnRatio != null ? opts.warnRatio : 0.15;
  const rnd = mulberry32(opts.seed != null ? opts.seed : 0x4655454c);
  const canvas = getCanvas(w, h);
  const ctx = canvas.getContext('2d');

  // 凹陷槽底色
  const recess = ctx.createLinearGradient(0, 0, 0, h);
  recess.addColorStop(0, '#05080c');
  recess.addColorStop(0.5, '#0d141c');
  recess.addColorStop(1, '#05080c');
  ctx.fillStyle = recess;
  ctx.fillRect(0, 0, w, h);

  // 琥珀→红的全量程参考渐变（低亮度，只作刻度“底光”，不喧宾夺主）
  const scale = ctx.createLinearGradient(0, 0, w, 0);
  scale.addColorStop(0, 'rgba(255,176,32,0.05)');
  scale.addColorStop(0.7, 'rgba(255,176,32,0.09)');
  scale.addColorStop(1 - warnRatio, 'rgba(255,120,40,0.13)');
  scale.addColorStop(1, 'rgba(255,59,48,0.16)');
  ctx.fillStyle = scale;
  ctx.fillRect(2, 2, w - 4, h - 4);

  // 12 段分隔刻线（与 Hud.js 的 FUEL_STEPS 对齐）
  ctx.save();
  for (let i = 1; i < segments; i++) {
    const x = Math.round((i / segments) * w) + 0.5;
    ctx.strokeStyle = 'rgba(0,0,0,0.75)';
    ctx.lineWidth = 2;
    ctx.beginPath(); ctx.moveTo(x, 1); ctx.lineTo(x, h - 1); ctx.stroke();
    ctx.strokeStyle = 'rgba(255,255,255,0.07)';
    ctx.lineWidth = 1;
    ctx.beginPath(); ctx.moveTo(x + 1, 1); ctx.lineTo(x + 1, h - 1); ctx.stroke();
  }
  ctx.restore();

  // 红色警戒区：右端 15%，斜向警示条纹 + 暗红底
  const warnX = w * (1 - warnRatio);
  ctx.fillStyle = 'rgba(90,20,16,0.55)';
  ctx.fillRect(warnX, 2, w - warnX - 2, h - 4);
  ctx.save();
  ctx.beginPath(); ctx.rect(warnX, 2, w - warnX - 2, h - 4); ctx.clip();
  ctx.strokeStyle = 'rgba(255,59,48,0.45)';
  ctx.lineWidth = 4;
  for (let x = warnX - h; x < w + h; x += 10) {
    ctx.beginPath(); ctx.moveTo(x, h); ctx.lineTo(x + h, 0); ctx.stroke();
  }
  ctx.restore();

  // 金属倒角边框：上亮下暗，营造铣削金属镶边
  ctx.fillStyle = 'rgba(255,255,255,0.22)'; ctx.fillRect(0, 0, w, 1.5);
  ctx.fillStyle = 'rgba(255,255,255,0.08)'; ctx.fillRect(0, 1.5, w, 1);
  ctx.fillStyle = 'rgba(0,0,0,0.65)'; ctx.fillRect(0, h - 2, w, 2);
  ctx.fillStyle = 'rgba(150,170,190,0.25)';
  ctx.fillRect(0, 0, 2, h); ctx.fillRect(w - 2, 0, 2, h);

  // 顶部一道极弱的玻璃反光带（克制，避免塑料感）
  const sheen = ctx.createLinearGradient(0, 0, 0, h * 0.45);
  sheen.addColorStop(0, 'rgba(255,255,255,0.06)');
  sheen.addColorStop(1, 'rgba(255,255,255,0)');
  ctx.fillStyle = sheen;
  ctx.fillRect(2, 2, w - 4, h * 0.45 - 2);

  addFineNoise(ctx, w, h, rnd, 8);
  return finish(canvas, opts);
}

// ── 4. 玻璃罩反光 ──────────────────────────────────────────────────────────

/**
 * 生成玻璃罩反光叠层（透明底）：左上弧形弧光 + 斜向高光带 + 边缘暗角 + 微尘。
 * 透明度刻意压低——真实的仪表玻璃有防眩处理，反射远弱于车窗（SOTA 克制原则）。
 *
 * @param {{size?:number, seed?:number, returnCanvas?:boolean}} [opts]
 * @returns {string|HTMLCanvasElement} PNG data URL（默认，带透明通道）或 canvas
 */
export function createGaugeGlassTexture(opts = {}) {
  const size = opts.size || 512;
  const rnd = mulberry32(opts.seed != null ? opts.seed : 0x474c4153);
  const canvas = getCanvas(size, size);
  const ctx = canvas.getContext('2d');
  const cx = size / 2, cy = size / 2, R = size / 2;

  // 透镜边缘暗角：暗示玻璃厚度与弧面
  const edge = ctx.createRadialGradient(cx, cy, R * 0.72, cx, cy, R);
  edge.addColorStop(0, 'rgba(0,0,0,0)');
  edge.addColorStop(0.85, 'rgba(0,0,0,0.05)');
  edge.addColorStop(1, 'rgba(0,0,0,0.22)');
  ctx.fillStyle = edge;
  ctx.fillRect(0, 0, size, size);

  // 左上弧光：用多条同心弧由宽到窄叠加，模拟模糊的镜面弧反射（不依赖 ctx.filter）
  ctx.save();
  ctx.translate(cx, cy);
  const rad = R * 0.86;
  for (let k = 0; k < 5; k++) {
    ctx.strokeStyle = `rgba(220,238,255,${(0.020 - k * 0.003).toFixed(4)})`;
    ctx.lineWidth = 26 - k * 5;
    ctx.beginPath();
    ctx.arc(0, 0, rad, Math.PI * 1.08, Math.PI * 1.52);
    ctx.stroke();
  }
  ctx.restore();

  // 斜向高光带：从左上到右下的柔和亮带，中间最亮，两端透明
  ctx.save();
  ctx.translate(cx, cy);
  ctx.rotate(-0.62);
  const band = ctx.createLinearGradient(0, -R * 0.9, 0, R * 0.2);
  band.addColorStop(0, 'rgba(255,255,255,0)');
  band.addColorStop(0.45, 'rgba(255,255,255,0.030)');
  band.addColorStop(0.52, 'rgba(255,255,255,0.045)');
  band.addColorStop(0.60, 'rgba(255,255,255,0.018)');
  band.addColorStop(1, 'rgba(255,255,255,0)');
  ctx.fillStyle = band;
  ctx.fillRect(-R, -R * 0.9, R * 2, R * 1.1);
  ctx.restore();

  // 极少量微尘 / 指纹点：降低反射清晰度，但绝不遮挡刻度
  for (let i = 0; i < 26; i++) {
    const a = rnd() * Math.PI * 2;
    const r = Math.sqrt(rnd()) * R * 0.85;
    const x = cx + Math.cos(a) * r, y = cy + Math.sin(a) * r;
    ctx.fillStyle = `rgba(210,225,240,${(0.02 + rnd() * 0.03).toFixed(4)})`;
    ctx.beginPath(); ctx.arc(x, y, 0.6 + rnd() * 1.4, 0, Math.PI * 2); ctx.fill();
  }

  return finish(canvas, opts);
}

// ── 聚合便捷入口 ───────────────────────────────────────────────────────────

/**
 * 一次性生成整套纹理，便于 Hud.js 初始化时批量注入。
 * @param {{size?:number, seed?:number, returnCanvas?:boolean}} [opts]
 */
export function createGaugeTextureSet(opts = {}) {
  return {
    faceRpm: createGaugeFaceTexture('rpm', opts),
    faceSpeed: createGaugeFaceTexture('speed', opts),
    needleAmber: createNeedleTexture('amber', opts),
    needleIce: createNeedleTexture('ice', opts),
    fuelBar: createFuelBarTexture(opts),
    glass: createGaugeGlassTexture(opts),
  };
}

export default {
  createGaugeFaceTexture,
  createNeedleTexture,
  createFuelBarTexture,
  createGaugeGlassTexture,
  createGaugeTextureSet,
};
