import * as THREE from 'three';
import { SURFACES } from '../core/Config.js';
// TrackSpec 按 ?track= / localStorage 解析当前激活赛道，并保留全部旧默认导出。
import {
  ACTIVE_TRACK, CHECKPOINTS, PATCHES, ROUTE as SPEC_ROUTE, finishPos,
  heightAt, distanceToRoute as specDistance, routeHalfWidth,
  JUMPS, BANKED_TURNS, SECTIONS, driftZones,
} from './TrackSpec.js';
import { RAIL, computeRailLayout, createRailColliders } from './RailLayout.js';
import { roadSurfaceAtXZ } from './RoadSurfaces.js';
import { buildRoadCorridor } from './RoadCorridor.js';
import { checkpointGateFrame } from './CheckpointGeometry.js';

// 兼容旧引用：tests / tools 仍从 Terrain.js 导入这三个符号。
export { RAIL, computeRailLayout, createRailColliders };

const TRACK = ACTIVE_TRACK;
const START = TRACK.start;
// 世界尺寸与网格精度全部来自所选赛道：主赛道 1080m / 384 段（视觉网格与物理 trimesh 共用）。
const SIZE = TRACK.worldSize;
const SEG = Math.max(256, Math.round(TRACK.meshSegments ?? 384));
const HALF = SIZE / 2;

function smoothstep(a, b, x) {
  const t = Math.max(0, Math.min(1, (x - a) / (b - a)));
  return t * t * (3 - 2 * t);
}
function hash2(x, z) {
  let h = Math.sin(x * 127.1 + z * 311.7) * 43758.5453123;
  return h - Math.floor(h);
}
function valueNoise(x, z) {
  const xi = Math.floor(x), zi = Math.floor(z);
  const xf = x - xi, zf = z - zi;
  const u = xf * xf * (3 - 2 * xf), v = zf * zf * (3 - 2 * zf);
  const a = hash2(xi, zi), b = hash2(xi + 1, zi);
  const c = hash2(xi, zi + 1), d = hash2(xi + 1, zi + 1);
  return (a * (1 - u) + b * u) * (1 - v) + (c * (1 - u) + d * u) * v;
}
function fbm(x, z) {
  let s = 0, amp = 1, f = 1;
  for (let i = 0; i < 4; i++) { s += valueNoise(x * f, z * f) * amp; f *= 2.03; amp *= 0.5; }
  return s / 1.875;
}
function mulberry32(seed) {
  return function () {
    seed |= 0; seed = (seed + 0x6D2B79F5) | 0;
    let t = Math.imul(seed ^ (seed >>> 15), 1 | seed);
    t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}
function canvas2d(w, h) {
  const c = document.createElement('canvas');
  c.width = w; c.height = h;
  return { c, ctx: c.getContext('2d') };
}
function texFrom(canvas, repeat = false) {
  const t = new THREE.CanvasTexture(canvas);
  t.colorSpace = THREE.SRGBColorSpace;
  t.anisotropy = 4;
  if (repeat) t.wrapS = t.wrapT = THREE.RepeatWrapping;
  return t;
}
// 线性数据贴图（法线 / ORM：G=粗糙度, B=金属度），不能被当成 sRGB 解码。
function dataTexFrom(canvas, repeat = false) {
  const t = new THREE.CanvasTexture(canvas);
  t.colorSpace = THREE.NoColorSpace;
  t.anisotropy = 8;
  if (repeat) t.wrapS = t.wrapT = THREE.RepeatWrapping;
  return t;
}
// 由高度场生成切线空间法线贴图（环绕/夹取可选）。
function normalCanvasFromHeight(H, W, Ht, strength, wrapU = true, wrapV = true) {
  const { c, ctx } = canvas2d(W, Ht);
  const img = ctx.createImageData(W, Ht);
  for (let py = 0; py < Ht; py++) {
    const yu = wrapV ? (py - 1 + Ht) % Ht : Math.max(0, py - 1);
    const yd = wrapV ? (py + 1) % Ht : Math.min(Ht - 1, py + 1);
    for (let px = 0; px < W; px++) {
      const xl = wrapU ? (px - 1 + W) % W : Math.max(0, px - 1);
      const xr = wrapU ? (px + 1) % W : Math.min(W - 1, px + 1);
      const dhx = (H[py * W + xr] - H[py * W + xl]) * strength;
      const dhy = (H[yd * W + px] - H[yu * W + px]) * strength;
      const nx = -dhx, ny = -dhy, nz = 1;
      const inv = 1 / Math.hypot(nx, ny, nz);
      const i = (py * W + px) * 4;
      img.data[i] = clampByte((nx * inv * 0.5 + 0.5) * 255);
      img.data[i + 1] = clampByte((ny * inv * 0.5 + 0.5) * 255);
      img.data[i + 2] = clampByte((nz * inv * 0.5 + 0.5) * 255);
      img.data[i + 3] = 255;
    }
  }
  ctx.putImageData(img, 0, 0);
  return c;
}
function clampByte(v) { return v < 0 ? 0 : v > 255 ? 255 : v | 0; }
// 把高饱和强调色往暖灰方向"降调"，得到克制的赛事配色（不再荧光/霓虹）。
function muteHex(hex, toward = 0.34, target = [212, 200, 174]) {
  const n = parseInt(String(hex).replace('#', ''), 16);
  const r = (n >> 16) & 255, g = (n >> 8) & 255, b = n & 255;
  const m = (i, t) => Math.round(i * (1 - toward) + t * toward);
  return `rgb(${m(r, target[0])},${m(g, target[1])},${m(b, target[2])})`;
}
// 可平铺格点值噪声（与 TerrainMaterial.tnoise 同源）：在 [0,P) 内首尾无缝，用于缘石/钢梁等 PBR 贴图。
function hashLattice(i, j, seed) {
  let n = Math.imul(i, 374761393) + Math.imul(j, 668265263) + Math.imul(seed, 1442695041);
  n = Math.imul(n ^ (n >>> 13), 1274126177);
  return ((n ^ (n >>> 16)) >>> 0) / 4294967295;
}
function tnoise(x, y, P, seed = 0) {
  const xi = Math.floor(x), yi = Math.floor(y);
  const xf = x - xi, yf = y - yi;
  const u = xf * xf * (3 - 2 * xf), v = yf * yf * (3 - 2 * yf);
  const wrap = t => ((t % P) + P) % P;
  const a = hashLattice(wrap(xi), wrap(yi), seed);
  const b = hashLattice(wrap(xi + 1), wrap(yi), seed);
  const c = hashLattice(wrap(xi), wrap(yi + 1), seed);
  const d = hashLattice(wrap(xi + 1), wrap(yi + 1), seed);
  return (a * (1 - u) + b * u) * (1 - v) + (c * (1 - u) + d * u) * v;
}

// 地表分层调色板（提高饱和度与对比，避免被强光冲成奶白）。
// track-premium：向"自然卡其 / 橄榄"微调，压掉过份的沙黄橙调，与冷灰褐路面形成克制的明度/色相对比。
const PAL = {
  dirt:      new THREE.Color(0xa68f67),
  dirtDark:  new THREE.Color(0x6d5d3f),
  grass:     new THREE.Color(0x5a7c44),
  grassLush: new THREE.Color(0x48733d),   // 湿润背阴的深绿
  grassSun:  new THREE.Color(0x7f8e4a),   // 向阳偏黄的橄榄绿
  straw:     new THREE.Color(0x9c8a5c),   // 枯草茬 / 干草（护栏脚下与草甸边缘）
  rock:      new THREE.Color(0x777b81),
  gravel:    new THREE.Color(0x8d8167),
  mud:       new THREE.Color(0x4a331b),
};
const _cA = new THREE.Color(), _cB = new THREE.Color(), _cC = new THREE.Color();

// 直接复用 TrackSpec 的路线（含起点与终点），距离函数同源。
const ROUTE = SPEC_ROUTE;
const distanceToRoute = specDistance;

// 草地权重（0=裸土/砾石/枯草边，1=茂密草甸）。
// 单一事实来源：地表顶点着色（surfaceColor）与地被植被（GroundCover 的草簇/野花）共用，
// 保证"颜色上长草的地方真的长出草簇"，不会草色与植被错位。
export function grassWeightAt(x, z) {
  const rd = distanceToRoute(x, z);
  // 顶点间距 1.33m：噪声频段压在 ≤0.09（周期 ≥11m），逐顶点差异小 → 不会出现三角面折纸色块；
  // 更细的草甸斑块（3~10m）交给 TerrainMaterial 的逐像素 macro 调制。
  const n = fbm(x * 0.045 + 11, z * 0.045 - 7);        // 大尺度草甸 / 裸地分布（周期 ~22m）
  const n2 = fbm(x * 0.085 - 5.2, z * 0.085 + 3.4);    // 中尺度斑块（周期 ~12m），打散 smoothstep 的均匀过渡
  return smoothstep(13.6, 21.5, rd) * smoothstep(0.34, 0.56, n * 0.82 + n2 * 0.18);
}

// 视觉地表分层：压实土路 / 碎石路肩 / 枯草路肩带 / 草甸（深绿↔橄榄黄绿斑块）/ 岩石陡坡 / 湿泥边缘。
function surfaceColor(x, z, slope, out) {
  const rd = distanceToRoute(x, z);
  const road = 1 - smoothstep(9, 16, rd);
  const shoulder = smoothstep(8, 13, rd) * (1 - smoothstep(13, 19, rd));
  const rockW = smoothstep(0.40, 0.72, slope);
  const grassW = grassWeightAt(x, z) * (1 - rockW);
  // 草甸色相斑块：中尺度噪声在深绿（湿润/背阴）与向阳橄榄黄绿之间摆动，避免整片一个绿
  // 注意：顶点间距 1.33m，频段须 ≤0.11（周期 ≥9m）否则逐顶点跳变会在三角面上出现"绿色折纸"色块
  const g2 = fbm(x * 0.055 + 3.1, z * 0.055 - 9.4);
  const g3 = fbm(x * 0.10 - 17.0, z * 0.10 + 5.2);
  const gMix = smoothstep(0.40, 0.60, g2 * 0.75 + g3 * 0.25);
  _cA.copy(PAL.grassLush).lerp(PAL.grassSun, gMix);
  // 枯草茬：护栏外 0~6m 的"路肩草带"由干草金过渡到绿（真实赛道边被尾气/扬尘吹干的草缘）
  const verge = 1 - smoothstep(12.0, 19.5, rd);
  _cA.lerp(PAL.straw, Math.min(1, Math.max(0, verge * 0.62 + (1 - gMix) * 0.10)));

  out.copy(PAL.dirtDark).lerp(_cA, grassW * 0.94);
  _cB.copy(PAL.dirt).lerp(PAL.gravel, 0.20 + 0.4 * hash2(x * 0.3, z * 0.3));
  out.lerp(_cB, road * 0.92 * (1 - grassW * 0.55));
  out.lerp(PAL.gravel, shoulder * 0.55 * (1 - grassW * 0.6));
  out.lerp(PAL.rock, rockW * 0.9);
  for (const p of PATCHES) {
    const d = Math.hypot(x - p.x, z - p.z);
    if (d < p.r * 1.25) {
      const t = 1 - smoothstep(p.r * 0.6, p.r * 1.25, d);
      if (p.type === 'gravel') out.lerp(PAL.gravel, t * 0.7);
      else out.lerp(PAL.mud, t * 0.75);
    }
  }
  out.multiplyScalar(0.95 + hash2(x * 0.7, z * 0.7) * 0.10);
  return out;
}

// 细颗粒噪声 / 碎石贴图，作为地表 map 与顶点色相乘叠加细节。
function makeGroundTexture(repeat = 120) {
  const { c, ctx } = canvas2d(256, 256);
  const img = ctx.createImageData(256, 256);
  const rnd = mulberry32(7331);
  for (let i = 0; i < 256 * 256; i++) {
    let v = 190 + rnd() * 55;
    if (rnd() < 0.07) v *= 0.52;
    img.data[i * 4] = v; img.data[i * 4 + 1] = v * 0.99; img.data[i * 4 + 2] = v * 0.96; img.data[i * 4 + 3] = 255;
  }
  ctx.putImageData(img, 0, 0);
  for (let i = 0; i < 900; i++) {
    const x = rnd() * 256, y = rnd() * 256, r = 0.5 + rnd() * 2.0, s = Math.floor(70 + rnd() * 90);
    ctx.fillStyle = `rgba(${s},${s},${s},${0.3 + rnd() * 0.4})`;
    ctx.beginPath(); ctx.arc(x, y, r, 0, 6.283); ctx.fill();
  }
  const t = texFrom(c, true);
  t.repeat.set(repeat, repeat); // 随世界尺寸缩放，保持每米纹理密度一致
  return t;
}

// 泥潭贴图：径向软边 + 两条车辙沟槽 + 泥点。
function makeMudTexture() {
  const { c, ctx } = canvas2d(512, 512);
  const g = ctx.createRadialGradient(256, 256, 20, 256, 256, 256);
  g.addColorStop(0, 'rgba(48,33,18,0.97)');
  g.addColorStop(0.62, 'rgba(64,45,25,0.93)');
  g.addColorStop(0.86, 'rgba(82,60,34,0.60)');
  g.addColorStop(1, 'rgba(96,72,44,0)');
  ctx.fillStyle = g; ctx.fillRect(0, 0, 512, 512);
  ctx.globalCompositeOperation = 'source-atop';
  for (const cx of [186, 326]) {
    ctx.fillStyle = 'rgba(26,16,8,0.55)'; ctx.fillRect(cx - 17, 0, 34, 512);
    ctx.fillStyle = 'rgba(168,136,92,0.18)';
    ctx.fillRect(cx - 21, 0, 4, 512); ctx.fillRect(cx + 17, 0, 4, 512);
  }
  const rnd = mulberry32(909);
  for (let i = 0; i < 900; i++) {
    const x = rnd() * 512, y = rnd() * 512;
    ctx.fillStyle = `rgba(${18 + rnd() * 32},${12 + rnd() * 22},${6 + rnd() * 14},${0.18 + rnd() * 0.32})`;
    ctx.fillRect(x, y, 1 + rnd() * 3, 1 + rnd() * 3);
  }
  return texFrom(c);
}

// 碎石滩贴图：密集小石粒 + 软边，用于 gravel patch 视觉。
function makeGravelTexture() {
  const { c, ctx } = canvas2d(512, 512);
  const g = ctx.createRadialGradient(256, 256, 40, 256, 256, 256);
  g.addColorStop(0, 'rgba(150,132,100,0.90)');
  g.addColorStop(0.72, 'rgba(158,140,108,0.85)');
  g.addColorStop(1, 'rgba(150,132,100,0)');
  ctx.fillStyle = g; ctx.fillRect(0, 0, 512, 512);
  ctx.globalCompositeOperation = 'source-atop';
  const rnd = mulberry32(5150);
  for (let i = 0; i < 3400; i++) {
    const x = rnd() * 512, y = rnd() * 512, r = 0.8 + rnd() * 2.6;
    const s = Math.floor(70 + rnd() * 130);
    ctx.fillStyle = `rgba(${s},${s - 6},${s - 18},${0.35 + rnd() * 0.45})`;
    ctx.beginPath(); ctx.arc(x, y, r, 0, 6.283); ctx.fill();
  }
  return texFrom(c);
}

// 天空穹顶贴图：竖直渐变 + 太阳光晕 + 薄云，画在等距柱状投影画布上。
// 用 MeshBasicMaterial 承载，绕开自定义 ShaderMaterial 在 EffectComposer 线性 HDR
// 缓冲里 tone mapping / color space 被重复应用导致的"纯深灰"问题。
function makeSkyTexture() {
  const { c, ctx } = canvas2d(1024, 512);
  const g = ctx.createLinearGradient(0, 0, 0, 512);
  g.addColorStop(0.00, '#164a86');   // 天顶深蓝
  g.addColorStop(0.26, '#3d84c2');
  g.addColorStop(0.44, '#8ec6e8');
  g.addColorStop(0.51, '#dce8ee');   // 地平线附近转亮
  g.addColorStop(0.56, '#e8d9bb');   // 暖色地平线
  g.addColorStop(0.64, '#bfa986');
  g.addColorStop(1.00, '#6f5f48');   // 地平线以下（裙边）
  ctx.fillStyle = g; ctx.fillRect(0, 0, 1024, 512);
  // 太阳光晕（长云层中的暖辉）
  const sx = 268, sy = 214;
  const halo = ctx.createRadialGradient(sx, sy, 2, sx, sy, 150);
  halo.addColorStop(0, 'rgba(255,252,232,1)');
  halo.addColorStop(0.10, 'rgba(255,241,196,0.92)');
  halo.addColorStop(0.40, 'rgba(255,228,160,0.32)');
  halo.addColorStop(1, 'rgba(255,220,150,0)');
  ctx.fillStyle = halo; ctx.fillRect(0, 0, 1024, 512);
  // 柔和云带：在天空上半部画若干横向拉长的白色云团
  const rnd = mulberry32(4517);
  for (let i = 0; i < 42; i++) {
    const cx = rnd() * 1024, cy = 120 + rnd() * 110;
    const rw = 40 + rnd() * 120, rh = 8 + rnd() * 16;
    const cg = ctx.createRadialGradient(cx, cy, 0, cx, cy, rw);
    cg.addColorStop(0, `rgba(255,255,255,${0.20 + rnd() * 0.28})`);
    ctx.save(); ctx.translate(cx, cy); ctx.scale(1, rh / rw); ctx.translate(-cx, -cy);
    ctx.fillStyle = cg; ctx.beginPath(); ctx.arc(cx, cy, rw, 0, 6.283); ctx.fill();
    ctx.restore();
  }
  return texFrom(c);
}


// 路牌贴图（track-premium 重做）：哑光石墨喷漆铝板 + 细钢双线边框 + 四角铆钉 + 降调强调色，
// 受日光/环境反射（见 signBoardMaterial），不再是"自发光霓虹描边贴纸"。
function makeSignTexture(title, sub, accent = '#ffc233') {
  const W = 768, H = 192;
  const { c, ctx } = canvas2d(W, H);
  const g = ctx.createLinearGradient(0, 0, 0, H);
  g.addColorStop(0, '#1b2025'); g.addColorStop(0.55, '#14181c'); g.addColorStop(1, '#0d1013');
  ctx.fillStyle = g; ctx.fillRect(0, 0, W, H);
  const rnd = mulberry32(title.length * 131 + 7);
  // 拉丝铝纹
  for (let k = 0; k < 150; k++) {
    ctx.fillStyle = `rgba(255,255,255,${(0.010 + rnd() * 0.022).toFixed(3)})`;
    ctx.fillRect(rnd() * W, rnd() * H, 20 + rnd() * 120, 1);
  }
  const acc = muteHex(accent, 0.30);
  // 钢质细内框 + 左侧识别条（克制的强调色）
  ctx.strokeStyle = 'rgba(150,160,168,0.55)'; ctx.lineWidth = 3; ctx.strokeRect(7, 7, W - 14, H - 14);
  ctx.strokeStyle = 'rgba(0,0,0,0.6)'; ctx.lineWidth = 2; ctx.strokeRect(11, 11, W - 22, H - 22);
  ctx.fillStyle = acc; ctx.fillRect(26, 26, 9, H - 52);
  // 四角铆钉
  for (const [x, y] of [[22, 22], [W - 22, 22], [22, H - 22], [W - 22, H - 22]]) {
    ctx.fillStyle = 'rgba(0,0,0,0.55)'; ctx.beginPath(); ctx.arc(x + 1, y + 1.6, 3.6, 0, 6.283); ctx.fill();
    ctx.fillStyle = '#8a939a'; ctx.beginPath(); ctx.arc(x, y, 3.2, 0, 6.283); ctx.fill();
    ctx.fillStyle = '#b3bac0'; ctx.beginPath(); ctx.arc(x - 0.9, y - 0.9, 1.6, 0, 6.283); ctx.fill();
  }
  // 文字：暖白主标题 + 降调色副标题（带投影提升可读性）
  ctx.textAlign = 'left'; ctx.textBaseline = 'middle';
  ctx.font = 'bold 64px "Segoe UI", "Microsoft YaHei", sans-serif';
  ctx.fillStyle = 'rgba(0,0,0,0.65)'; ctx.fillText(title, 55, 76);
  ctx.fillStyle = '#ece8dd'; ctx.fillText(title, 53, 74);
  ctx.font = 'bold 34px "Segoe UI", "Microsoft YaHei", sans-serif';
  ctx.fillStyle = 'rgba(0,0,0,0.6)'; ctx.fillText(sub, 57, 143);
  ctx.fillStyle = acc; ctx.fillText(sub, 55, 141);
  // 轻度旧化：污渍颗粒 + 底部积灰
  for (let k = 0; k < 220; k++) {
    ctx.fillStyle = `rgba(20,18,14,${(0.03 + rnd() * 0.07).toFixed(3)})`;
    ctx.fillRect(rnd() * W, rnd() * H, 1 + rnd() * 4, 1 + rnd() * 2);
  }
  const sg = ctx.createLinearGradient(0, H * 0.72, 0, H);
  sg.addColorStop(0, 'rgba(14,12,10,0)'); sg.addColorStop(1, 'rgba(14,12,10,0.34)');
  ctx.fillStyle = sg; ctx.fillRect(0, 0, W, H);
  const t = texFrom(c);
  t.anisotropy = 8;
  return t;
}

// 弯道导向箭头：哑光深灰铝板 + 做旧琥珀箭头 + 钢边框 + 四角螺栓（受光材质）。
function makeChevronTexture() {
  const S = 256;
  const { c, ctx } = canvas2d(S, S);
  const rnd = mulberry32(8823);
  ctx.fillStyle = '#16191c'; ctx.fillRect(0, 0, S, S);
  for (let k = 0; k < 260; k++) {
    ctx.fillStyle = `rgba(255,255,255,${(0.012 + rnd() * 0.03).toFixed(3)})`;
    ctx.fillRect(rnd() * S, rnd() * S, 2 + rnd() * 26, 1);
  }
  // 做旧琥珀箭头（降饱和）
  ctx.fillStyle = '#d49a2c';
  ctx.beginPath(); ctx.moveTo(44, 36); ctx.lineTo(212, 128); ctx.lineTo(44, 220); ctx.lineTo(92, 128); ctx.closePath(); ctx.fill();
  // 箭头内做旧：暗斑/掉漆
  for (let k = 0; k < 150; k++) {
    const x = 60 + rnd() * 140, y = 44 + rnd() * 168;
    ctx.fillStyle = rnd() > 0.5 ? `rgba(22,20,16,${(0.08 + rnd() * 0.22).toFixed(3)})` : `rgba(238,196,110,${(0.05 + rnd() * 0.12).toFixed(3)})`;
    ctx.fillRect(x, y, 1 + rnd() * 4, 1 + rnd() * 3);
  }
  // 钢边框
  ctx.strokeStyle = '#4c545b'; ctx.lineWidth = 6; ctx.strokeRect(4, 4, S - 8, S - 8);
  ctx.strokeStyle = 'rgba(0,0,0,0.55)'; ctx.lineWidth = 3; ctx.strokeRect(10, 10, S - 20, S - 20);
  for (const [x, y] of [[22, 22], [S - 22, 22], [22, S - 22], [S - 22, S - 22]]) {
    ctx.fillStyle = 'rgba(0,0,0,0.6)'; ctx.beginPath(); ctx.arc(x + 1, y + 1.5, 4, 0, 6.283); ctx.fill();
    ctx.fillStyle = '#8b949b'; ctx.beginPath(); ctx.arc(x, y, 3.5, 0, 6.283); ctx.fill();
  }
  const sg = ctx.createLinearGradient(0, S * 0.6, 0, S);
  sg.addColorStop(0, 'rgba(12,10,8,0)'); sg.addColorStop(1, 'rgba(12,10,8,0.30)');
  ctx.fillStyle = sg; ctx.fillRect(0, 0, S, S);
  const t = texFrom(c);
  t.anisotropy = 8;
  return t;
}

// ---------------------------------------------------------------------------
// 护栏镀锌钢 W 型波形梁贴图组（PBR）：albedo + ORM（G=粗糙度, B=金属度）
// u 沿栏杆（每 4m 段一周期，可平铺），v 跨截面（canvas 顶 = 上缘）。
// 镀锌冷灰 + 锌花(spangle)亮斑 + 纵向拉丝 + 下缘泥污 + 锈蚀斑 + 螺栓 + 立柱接缝。
// ---------------------------------------------------------------------------
function makeRailSteelTextures() {
  const W = 512, H = 128;
  const { c, ctx } = canvas2d(W, H);
  const rnd = mulberry32(5502);
  const g0 = ctx.createLinearGradient(0, 0, 0, H);
  g0.addColorStop(0.00, '#a9b0b5');   // 上缘受天光
  g0.addColorStop(0.18, '#8e969c');
  g0.addColorStop(0.42, '#7f888e');   // 上波谷
  g0.addColorStop(0.50, '#9aa2a7');   // 中脊受光凸起
  g0.addColorStop(0.60, '#7c858b');
  g0.addColorStop(0.84, '#6e767c');   // 下波谷积灰
  g0.addColorStop(1.00, '#4c5155');   // 下缘泥污
  ctx.fillStyle = g0; ctx.fillRect(0, 0, W, H);
  // 镀锌锌花：不规则多边形亮/暗斑
  for (let k = 0; k < 240; k++) {
    const x = rnd() * W, y = rnd() * H, rr = 3 + rnd() * 12;
    const lv = rnd() > 0.4 ? 150 + rnd() * 70 : 70 + rnd() * 30;
    ctx.fillStyle = `rgba(${lv | 0},${(lv * 1.01) | 0},${(lv * 1.03) | 0},${(0.05 + rnd() * 0.10).toFixed(3)})`;
    ctx.beginPath();
    const n = 5 + (rnd() * 3 | 0), ph = rnd() * 6.283;
    for (let j = 0; j < n; j++) {
      const a = (j / n) * 6.283 + ph + (rnd() - 0.5) * 0.5, rad = rr * (0.6 + rnd() * 0.5);
      const X = x + Math.cos(a) * rad, Y = y + Math.sin(a) * rad * 0.6;
      j ? ctx.lineTo(X, Y) : ctx.moveTo(X, Y);
    }
    ctx.closePath(); ctx.fill();
  }
  // 纵向拉丝（轧制方向）
  for (let k = 0; k < 280; k++) {
    const y = rnd() * H, x = rnd() * W, w = 20 + rnd() * 120;
    ctx.fillStyle = rnd() > 0.5 ? `rgba(40,46,52,${(0.04 + rnd() * 0.10).toFixed(3)})` : `rgba(226,232,236,${(0.03 + rnd() * 0.08).toFixed(3)})`;
    ctx.fillRect(x, y, w, 1);
    if (x + w > W) ctx.fillRect(x - W, y, w, 1);           // 横向无缝
  }
  // 锈蚀斑：下缘与镀锌层剥落处最重，沿波谷往下淌
  const rustSpots = [];
  for (let k = 0; k < 16; k++) rustSpots.push({ x: rnd() * W, y: H * (0.5 + rnd() * 0.5), r: 8 + rnd() * 26, a: 0.12 + rnd() * 0.26 });
  for (const s of rustSpots) {
    for (const ox of [-W, 0, W]) {
      const x = s.x + ox;
      if (x + s.r < 0 || x - s.r > W) continue;
      const g = ctx.createRadialGradient(x, s.y, 0, x, s.y, s.r);
      g.addColorStop(0, `rgba(122,72,40,${s.a.toFixed(3)})`);
      g.addColorStop(0.55, `rgba(98,58,34,${(s.a * 0.6).toFixed(3)})`);
      g.addColorStop(1, 'rgba(80,48,30,0)');
      ctx.fillStyle = g; ctx.beginPath(); ctx.ellipse(x, s.y, s.r * 0.7, s.r, 0, 0, 6.283); ctx.fill();
    }
  }
  for (let k = 0; k < 22; k++) {                            // 锈蚀流痕
    const x = rnd() * W, y = H * (0.30 + rnd() * 0.34), h = 16 + rnd() * 44;
    const gg = ctx.createLinearGradient(0, y, 0, y + h);
    gg.addColorStop(0, `rgba(104,60,34,${(0.16 + rnd() * 0.2).toFixed(3)})`); gg.addColorStop(1, 'rgba(104,60,34,0)');
    ctx.fillStyle = gg; ctx.fillRect(x, y, 2 + rnd() * 3, h);
  }
  // 螺栓（每 4m 段中部、中脊处上下两颗）
  for (const y of [H * 0.455, H * 0.545]) {
    ctx.fillStyle = 'rgba(30,34,38,0.55)'; ctx.beginPath(); ctx.ellipse(W * 0.5 + 1.5, y + 2, 6.5, 5.5, 0, 0, 6.283); ctx.fill();
    ctx.fillStyle = '#6b7379'; ctx.beginPath(); ctx.arc(W * 0.5, y, 5, 0, 6.283); ctx.fill();
    ctx.fillStyle = '#aab2b7'; ctx.beginPath(); ctx.arc(W * 0.5 - 1.4, y - 1.4, 2, 0, 6.283); ctx.fill();
  }
  // 立柱接缝（每 4m 一道，位于 u=0/1）+ 搭接亮边
  ctx.fillStyle = 'rgba(16,18,20,0.62)'; ctx.fillRect(0, 0, 3, H); ctx.fillRect(W - 2, 0, 2, H);
  ctx.fillStyle = 'rgba(226,232,236,0.25)'; ctx.fillRect(3, 0, 2, H);
  const albedo = texFrom(c, true);
  albedo.anisotropy = 8;

  // ORM：金属 0.94 / 粗糙 0.34；锈斑处粗糙→0.86、金属→0.10；下缘泥污粗糙 0.8；缝/螺栓略糙
  const { c: oc, ctx: octx } = canvas2d(W, H);
  const oimg = octx.createImageData(W, H);
  for (let py = 0; py < H; py++) {
    const v = py / H;
    for (let px = 0; px < W; px++) {
      const n = tnoise((px / W) * 16, v * 4, 16, 211) * 0.6 + tnoise((px / W) * 48, v * 12, 48, 217) * 0.4;
      let rough = 0.40 + (n - 0.5) * 0.22 + smoothstep(0.72, 1.0, v) * 0.36;
      let metal = 0.94 - smoothstep(0.78, 1.0, v) * 0.42;
      for (const s of rustSpots) {
        let dx = px - s.x; if (dx > W / 2) dx -= W; if (dx < -W / 2) dx += W;
        const dy = py - s.y;
        const d = (dx / (s.r * 0.7)) ** 2 + (dy / s.r) ** 2;
        if (d < 1) { const w = (1 - d) * Math.min(1, s.a * 4.2); rough = rough * (1 - w) + 0.86 * w; metal = metal * (1 - w) + 0.10 * w; }
      }
      if (px < 3 || px > W - 3) { rough = Math.max(rough, 0.75); metal *= 0.7; }
      const i = (py * W + px) * 4;
      oimg.data[i] = 255; oimg.data[i + 1] = clampByte(rough * 255); oimg.data[i + 2] = clampByte(metal * 255); oimg.data[i + 3] = 255;
    }
  }
  octx.putImageData(oimg, 0, 0);
  const orm = dataTexFrom(oc, true);
  orm.anisotropy = 4;
  return { albedo, orm };
}

// 护栏立柱贴图组：热浸镀锌方管（顶部受天光、底部泥锈、竖向拉丝、锈点、螺栓孔）。canvas 顶 = 立柱顶端。
function makeRailPostTextures() {
  const W = 64, H = 256;
  const { c, ctx } = canvas2d(W, H);
  const g = ctx.createLinearGradient(0, 0, W, 0);
  g.addColorStop(0.0, '#2e343a');
  g.addColorStop(0.30, '#5f686f');
  g.addColorStop(0.55, '#4a5259');
  g.addColorStop(0.80, '#33393f');
  g.addColorStop(1.0, '#22272c');
  ctx.fillStyle = g; ctx.fillRect(0, 0, W, H);
  const rnd = mulberry32(6603);
  for (let k = 0; k < 80; k++) {
    const x = rnd() * W, y = rnd() * H, h = 14 + rnd() * 70;
    ctx.fillStyle = rnd() > 0.5 ? `rgba(230,236,240,${(0.03 + rnd() * 0.06).toFixed(3)})` : `rgba(10,12,14,${(0.05 + rnd() * 0.10).toFixed(3)})`;
    ctx.fillRect(x, y, 1, h);
  }
  const g2 = ctx.createLinearGradient(0, 0, 0, H);
  g2.addColorStop(0.00, 'rgba(214,222,228,0.24)');
  g2.addColorStop(0.10, 'rgba(214,222,228,0)');
  g2.addColorStop(0.68, 'rgba(60,40,26,0)');
  g2.addColorStop(0.88, 'rgba(74,48,30,0.50)');
  g2.addColorStop(1.00, 'rgba(46,30,20,0.76)');
  ctx.fillStyle = g2; ctx.fillRect(0, 0, W, H);
  for (let k = 0; k < 26; k++) {
    const x = rnd() * W, y = H * (0.6 + rnd() * 0.4), r = 2 + rnd() * 6;
    const gg = ctx.createRadialGradient(x, y, 0, x, y, r);
    gg.addColorStop(0, `rgba(128,74,40,${(0.25 + rnd() * 0.3).toFixed(3)})`); gg.addColorStop(1, 'rgba(110,64,36,0)');
    ctx.fillStyle = gg; ctx.fillRect(x - r, y - r, r * 2, r * 2);
  }
  // 横梁连接螺栓孔（v≈0.2）
  ctx.fillStyle = 'rgba(12,14,16,0.75)'; ctx.beginPath(); ctx.arc(W * 0.5, H * 0.17, 4.5, 0, 6.283); ctx.fill();
  ctx.fillStyle = 'rgba(170,178,184,0.55)'; ctx.beginPath(); ctx.arc(W * 0.5 - 1, H * 0.16, 2.2, 0, 6.283); ctx.fill();
  const albedo = texFrom(c);
  albedo.anisotropy = 4;
  const { c: oc, ctx: octx } = canvas2d(8, H);
  const oimg = octx.createImageData(8, H);
  for (let py = 0; py < H; py++) {
    const v = py / H;
    const dirt = smoothstep(0.66, 1.0, v);
    const rough = 0.40 + dirt * 0.46 + 0.05 * Math.sin(v * 60);
    const metal = 0.90 - dirt * 0.55;
    for (let px = 0; px < 8; px++) {
      const i = (py * 8 + px) * 4;
      oimg.data[i] = 255; oimg.data[i + 1] = clampByte(rough * 255); oimg.data[i + 2] = clampByte(metal * 255); oimg.data[i + 3] = 255;
    }
  }
  octx.putImageData(oimg, 0, 0);
  return { albedo, orm: dataTexFrom(oc) };
}

// W 型波形梁几何：单位长度 1（沿 X，实例按段长缩放），截面为双侧对称的 W 形波纹钢板。
// 竖向 +-0.155（梁高 31cm），最凸处 +-0.058。UV：u 沿梁（每段 1 周期，贴图可平铺），v 跨截面（上缘=1）。
function makeWBeamGeometry() {
  const prof = [
    [0.000,  0.155],
    [0.058,  0.112],
    [0.058,  0.050],
    [0.010,  0.000],
    [0.058, -0.050],
    [0.058, -0.112],
    [0.000, -0.155],
  ];
  const pos = [], uv = [], idx = [];
  const n = prof.length;
  for (const sign of [1, -1]) {
    const base = pos.length / 3;
    for (let i = 0; i < n; i++) {
      const [z, y] = prof[i];
      for (const x of [-0.5, 0.5]) {
        pos.push(x, y, z * sign);
        uv.push(x + 0.5, 1 - i / (n - 1));
      }
    }
    for (let i = 0; i < n - 1; i++) {
      const a = base + i * 2, b = a + 1, c2 = a + 2, d = a + 3;
      if (sign > 0) idx.push(a, c2, b, b, c2, d); else idx.push(a, b, c2, b, d, c2);
    }
  }
  const g = new THREE.BufferGeometry();
  g.setAttribute('position', new THREE.Float32BufferAttribute(pos, 3));
  g.setAttribute('uv', new THREE.Float32BufferAttribute(uv, 2));
  g.setIndex(idx);
  g.computeVertexNormals();
  return g;
}

// 检查点横幅（1024×112）：碳纤斜纹底 + 琥珀/信号红识别条 + 斜体窄体大数字，横跨路面正对来车。
function paintCheckpointBanner(c, idx, total) {
  const W = 1024, H = 112;
  const ctx = c.getContext('2d');
  ctx.clearRect(0, 0, W, H);
  ctx.fillStyle = '#0c0f13'; ctx.fillRect(0, 0, W, H);
  ctx.save();
  ctx.strokeStyle = 'rgba(255,255,255,0.05)'; ctx.lineWidth = 2;
  for (let x = -H; x < W; x += 18) { ctx.beginPath(); ctx.moveTo(x, 0); ctx.lineTo(x + H, H); ctx.stroke(); }
  ctx.restore();
  const g = ctx.createLinearGradient(0, 0, 0, H);
  g.addColorStop(0, 'rgba(255,176,0,0.18)');
  g.addColorStop(0.16, 'rgba(12,15,19,0)');
  g.addColorStop(1, 'rgba(0,0,0,0.34)');
  ctx.fillStyle = g; ctx.fillRect(0, 0, W, H);
  ctx.fillStyle = '#ffb000'; ctx.fillRect(0, 0, W, 7);
  ctx.fillStyle = '#ff4032'; ctx.fillRect(0, 0, 156, 7);
  ctx.fillStyle = '#ffb000'; ctx.beginPath(); ctx.moveTo(26, 24); ctx.lineTo(42, 24); ctx.lineTo(30, H - 16); ctx.lineTo(14, H - 16); ctx.closePath(); ctx.fill();
  ctx.fillStyle = '#ff4032'; ctx.beginPath(); ctx.moveTo(48, 24); ctx.lineTo(58, 24); ctx.lineTo(46, H - 16); ctx.lineTo(36, H - 16); ctx.closePath(); ctx.fill();
  ctx.strokeStyle = 'rgba(255,255,255,0.16)'; ctx.lineWidth = 2; ctx.strokeRect(1, 1, W - 2, H - 2);
  ctx.textBaseline = 'middle';
  ctx.textAlign = 'left';
  ctx.fillStyle = '#f6f8fa';
  ctx.font = 'italic 800 56px "Barlow Condensed", "Arial Narrow", "Microsoft YaHei", sans-serif';
  ctx.fillText(`CHECKPOINT ${String(idx).padStart(2, '0')}`, 78, H * 0.5 + 3);
  ctx.fillStyle = '#ffb000';
  ctx.font = 'italic 800 40px "Barlow Condensed", "Arial Narrow", sans-serif';
  ctx.fillText(`/ ${String(total).padStart(2, '0')}`, 526, H * 0.5 + 5);
  ctx.textAlign = 'right';
  ctx.fillStyle = '#d5dde6';
  ctx.font = '700 34px "Microsoft YaHei", "Segoe UI", sans-serif';
  ctx.fillText(`检查点 ${idx} / ${total}`, W - 26, H * 0.5 + 3);
}
function makeCheckpointBannerTexture(idx, total) {
  const { c } = canvas2d(1024, 112);
  paintCheckpointBanner(c, idx, total);
  const t = texFrom(c);
  t.anisotropy = 8;
  return t;
}

// 受光牌板材质（哑光喷漆铝板，track-premium）：受日光 / 天空环境反射 / 雾影响，不再是自发光"贴纸"。
// 牌板正反面各用一块单面 plane（见 _addSign），因此无需 DoubleSide 翻转采样；
// 牌面只给 22% 的弱自发光补偿（emissiveMap=map），保证背光时文字仍可读、又不发荧光。
function signBoardMaterial(map) {
  const mat = new THREE.MeshStandardMaterial({
    map, roughness: 0.5, metalness: 0.22, envMapIntensity: 0.85, side: THREE.FrontSide,
    emissive: 0xffffff, emissiveMap: map, emissiveIntensity: 0.26,
  });
  return mat;
}
// 牌板背面：裸拉丝铝板（真实路牌的背面是金属背板，不是第二块印字面）。
let _signBackMat = null;
function signBackMaterial() {
  if (!_signBackMat) {
    _signBackMat = new THREE.MeshStandardMaterial({ color: 0x9aa1a8, roughness: 0.42, metalness: 0.78, envMapIntensity: 0.95 });
  }
  return _signBackMat;
}

// 棋盘格终点横幅。
function makeFinishTexture() {
  const { c, ctx } = canvas2d(512, 96);
  for (let y = 0; y < 4; y++) for (let x = 0; x < 20; x++) {
    ctx.fillStyle = (x + y) % 2 ? '#151a1f' : '#f2f4f6';
    ctx.fillRect(x * 25.6, y * 24, 25.6, 24);
  }
  return texFrom(c);
}

// 贴合地形起伏的圆盘贴花（泥/湿痕），避免平片与凹坑边缘穿插。
function makeDrapedDisc(heightFn, cx, cz, r, offset, rings = 6, segs = 48) {
  const pos = [], uv = [], idx = [];
  pos.push(cx, heightFn(cx, cz) + offset, cz); uv.push(0.5, 0.5);
  for (let ring = 1; ring <= rings; ring++) {
    const rr = r * ring / rings;
    for (let s = 0; s < segs; s++) {
      const a = (s / segs) * Math.PI * 2;
      const x = cx + Math.cos(a) * rr, z = cz + Math.sin(a) * rr;
      pos.push(x, heightFn(x, z) + offset, z);
      uv.push(0.5 + Math.cos(a) * 0.5 * ring / rings, 0.5 + Math.sin(a) * 0.5 * ring / rings);
    }
  }
  for (let s = 0; s < segs; s++) idx.push(0, 1 + s, 1 + (s + 1) % segs);
  for (let ring = 1; ring < rings; ring++) {
    const a0 = 1 + (ring - 1) * segs, b0 = 1 + ring * segs;
    for (let s = 0; s < segs; s++) {
      const sn = (s + 1) % segs;
      idx.push(a0 + s, b0 + s, b0 + sn, a0 + s, b0 + sn, a0 + sn);
    }
  }
  const g = new THREE.BufferGeometry();
  g.setAttribute('position', new THREE.Float32BufferAttribute(pos, 3));
  g.setAttribute('uv', new THREE.Float32BufferAttribute(uv, 2));
  g.setIndex(idx);
  g.computeVertexNormals();
  return g;
}

// ============================================================================
// 护栏规格与布局（视觉 InstancedMesh 与 Rapier 静态碰撞体唯一同源）
// ----------------------------------------------------------------------------
// 旧实现按「每段弦的法线」各偏 11.6m 生成护栏点，急弯处相邻路段折线互穿：
// 内弯护栏会斜穿下一段路面（距赛道中心最近 0.2m），而折点同侧又留 6~20m 的洞，
// 且完全没有碰撞体 → 车直接穿过护栏飞出赛道。现改为标准斜接（miter）偏置：
//   · 每个路线折点取两相邻路段法线的角平分向量 m = (na+nb)/(1+na·nb)，
//     偏置点 O = V + side·offset·m 到两段路面的距离都恒等于 offset；
//   · 两侧护栏各自是一条连续折线（无洞、无自交、不侵入行车道）；
//   · 每段按 ≤step 细分，细分段的 3D 姿态（yaw+pitch）同时驱动横杆实例与
//     长方体碰撞体，使视觉与物理严格对应（斜坡上护栏沿坡面起伏，不埋不悬）。
// ============================================================================
// 护栏布局算法（RAIL / computeRailLayout / createRailColliders）已抽到 RailLayout.js，
// 与可见 road ribbon 同源，并在本文件顶部重导出以兼容旧引用。

export class Terrain {
  constructor(RAPIER, world) {
    this.RAPIER = RAPIER;
    this.world = world;
    this.track = TRACK;
    this.size = SIZE;
    this.seg = SEG;
    this.half = HALF;
    this.patches = PATCHES;
    // 场景已整体移除水体建模：保留零值字段供兼容审计读取，但不再创建水面/水洼。
    this.waterBasins = [];
    this.waterAudit = null;
    this.sceneAudit = null;
    this.group = new THREE.Group();
    this.checkpointMeshes = [];
    this.staticColliders = [];
    this.staticColliderMeta = [];
    this.puddles = [];
    this.waterMeshCount = 0;
    this.roadCorridor = buildRoadCorridor(ROUTE, routeHalfWidth, { step: 1.2 });
    this._buildHeight();
    this._buildSky();
    this._buildMesh();
    this._buildCollider();
    this._buildRailColliders();
    this._buildPatches();
    this._buildCheckpoints();
    // 旧 _buildRumbleStrips() 已移除：它用原始折线 ROUTE + 固定 ±10.4m 放红白缘石条，
    // 不随 Catmull-Rom 曲线与分段半宽变化 → 宽段压进沥青路面、窄段飘到护栏旁/土里。
    // 三材质 ribbon 已按真实半宽放样路肩与缘石（沥青贴图自带 0.86–0.93hw 红白路肩 + 几何外脊），
    // 护栏与路面边界现在只由「ribbon 边缘 + 3m 净空 + 护栏」这一套同源几何定义。
    this._buildScenery();
    this._buildTrackFurniture();
    this._auditWaterRemoval(); // 全部地形子节点建完后再审计一次，覆盖看台/护栏/路牌等后建网格
  }

  routeDistance(x, z) { return distanceToRoute(x, z); }

  // 距真实平滑路面边缘的净距（>0 在路外，<0 在路面内）。
  roadEdgeClearance(x, z) { return this.roadCorridor.edgeClearance(x, z); }

  // 静态长方体碰撞体：路牌、检查点立柱、门架塔等（固定不动，无 rigidBody）。
  _addStaticBox(x, y, z, hx, hy, hz, yaw = 0, meta = null) {
    if (!this.RAPIER || !this.world) return null;
    const q = new THREE.Quaternion().setFromAxisAngle(new THREE.Vector3(0, 1, 0), yaw);
    const desc = this.RAPIER.ColliderDesc
      .cuboid(Math.max(0.02, hx), Math.max(0.02, hy), Math.max(0.02, hz))
      .setTranslation(x, y, z)
      .setRotation({ x: q.x, y: q.y, z: q.z, w: q.w })
      .setFriction(0.62)
      .setRestitution(0.06);
    const col = this.world.createCollider(desc);
    this.staticColliders.push(col);
    this.staticColliderMeta.push({ ...(meta || {}), x, y, z, hx, hy, hz, yaw });
    return col;
  }

  // 草地权重（与地表顶点着色同源，供地被植被 GroundCover 摆放草簇/野花使用）
  grassWeightAt(x, z) { return grassWeightAt(x, z); }

  height(x, z) {
    // 直接委托 TrackSpec.heightAt：C¹ 连续、含发夹螺旋坡/倾斜弯/4 跳台/13 patch 凹陷。
    // _buildHeight 用它预计算同一份 heights，渲染网格与 collider 严格同源。
    return heightAt(x, z);
  }

  _buildHeight() {
    // 预计算网格高度，供渲染网格与碰撞网格共用（保证视觉与物理严格一致）
    this.heights = new Float32Array((SEG + 1) * (SEG + 1));
    for (let j = 0; j <= SEG; j++) {
      for (let i = 0; i <= SEG; i++) {
        const x = -HALF + (i / SEG) * SIZE;
        const z = -HALF + (j / SEG) * SIZE;
        this.heights[j * (SEG + 1) + i] = this.height(x, z);
      }
    }
  }

  // 双线性插值，避免渲染网格与解析高度函数之间出现毫米级错位
  heightOnMesh(x, z) {
    let fx = ((x + HALF) / SIZE) * SEG, fz = ((z + HALF) / SIZE) * SEG;
    if (fx < 0) fx = 0; else if (fx > SEG) fx = SEG;
    if (fz < 0) fz = 0; else if (fz > SEG) fz = SEG;
    const i = Math.min(SEG - 1, Math.floor(fx));
    const j = Math.min(SEG - 1, Math.floor(fz));
    const u = fx - i, v = fz - j;
    const stride = SEG + 1;
    const h = this.heights;
    const row0 = j * stride + i, row1 = row0 + stride;
    return (h[row0] * (1 - u) + h[row0 + 1] * u) * (1 - v)
         + (h[row1] * (1 - u) + h[row1 + 1] * u) * v;
  }

  _buildSky() {
    // 【稳健版】天空穹顶：MeshBasicMaterial + 程序化 CanvasTexture。
    // 半径 760 < camera.far(1200)；side=BackSide 从内部可见；depthWrite=false 使其
    // 永远在最底；fog=false 避免被雾吞掉；toneMapped=false 绕开 composer 的二次色调映射。
    // 之前用自定义 ShaderMaterial 手插 tonemapping/colorspace include，在 EffectComposer
    // 的线性 HDR 缓冲里被 RenderPass + OutputPass 各处理一次，结果纯深灰——已弃用。
    const skyRadius = Math.max(760, SIZE * 1.15);
    const geo = new THREE.SphereGeometry(skyRadius, 40, 24);
    const mat = new THREE.MeshBasicMaterial({
      map: makeSkyTexture(), side: THREE.BackSide, depthWrite: false, fog: false, toneMapped: false,
    });
    const sky = new THREE.Mesh(geo, mat);
    sky.renderOrder = -100;
    sky.frustumCulled = false; // 保证追尾抬头时穹顶不被剔除
    this.group.add(sky);
    this.skyDome = sky;

    // 太阳圆盘 + 光晕：方向与主光 (-95,72,40) 低仰角一致，同样 toneMapped=false。
    const sunDir = new THREE.Vector3(-95, 72, 40).normalize();
    const glow = new THREE.Mesh(
      new THREE.CircleGeometry(58, 32),
      new THREE.MeshBasicMaterial({ color: 0xffdc96, transparent: true, opacity: 0.30, blending: THREE.AdditiveBlending, depthWrite: false, fog: false, toneMapped: false })
    );
    glow.position.copy(sunDir).multiplyScalar(skyRadius - 60); glow.lookAt(0, 0, 0); glow.renderOrder = -91;
    const disc = new THREE.Mesh(
      new THREE.CircleGeometry(16, 32),
      new THREE.MeshBasicMaterial({ color: 0xfff6d8, transparent: true, opacity: 0.96, depthWrite: false, fog: false, toneMapped: false })
    );
    disc.position.copy(sunDir).multiplyScalar(skyRadius - 59); disc.lookAt(0, 0, 0); disc.renderOrder = -90;
    this.group.add(glow, disc);
  }

  _buildMesh() {
    const geo = new THREE.PlaneGeometry(SIZE, SIZE, SEG, SEG);
    geo.rotateX(-Math.PI / 2);
    const pos = geo.attributes.position;
    const colors = new Float32Array(pos.count * 3);
    const c = new THREE.Color();
    for (let k = 0; k < pos.count; k++) {
      const x = pos.getX(k), z = pos.getZ(k);
      pos.setY(k, this.heightOnMesh(x, z));
      const slope = Math.hypot(
        this.heightOnMesh(x + 0.8, z) - this.heightOnMesh(x - 0.8, z),
        this.heightOnMesh(x, z + 0.8) - this.heightOnMesh(x, z - 0.8)
      ) / 1.6;
      surfaceColor(x, z, slope, c);
      colors[k * 3] = c.r; colors[k * 3 + 1] = c.g; colors[k * 3 + 2] = c.b;
    }
    geo.setAttribute('color', new THREE.BufferAttribute(colors, 3));
    geo.computeVertexNormals();
    const mat = new THREE.MeshStandardMaterial({
      vertexColors: true, map: makeGroundTexture(Math.round(SIZE * 120 / 340)), roughness: 0.97, metalness: 0.0,
    });
    this.mesh = new THREE.Mesh(geo, mat);
    this.mesh.receiveShadow = true;
    this.group.add(this.mesh);
    this.geometry = geo;
  }

  _buildCollider() {
    const vertices = new Float32Array(this.geometry.attributes.position.array);
    const indices = new Uint32Array(this.geometry.index.array);
    const desc = this.RAPIER.ColliderDesc.trimesh(vertices, indices).setFriction(0.9).setRestitution(0.02);
    this.collider = this.world.createCollider(desc);
  }

  // 护栏布局缓存：视觉网格与碰撞体共用同一份数据（高度取 heightOnMesh，与地形 trimesh 同源）。
  _railLayout() {
    if (!this._railLayoutCache) {
      // 与 road ribbon 同源：Catmull-Rom 中心线 + 局部半宽 + 3.0m 净空。
      this._railLayoutCache = computeRailLayout(ROUTE, (x, z) => this.heightOnMesh(x, z), {
        half: HALF,
        halfWidthFn: routeHalfWidth,
        edgeMargin: RAIL.edgeMargin,
      });
    }
    return this._railLayoutCache;
  }

  // 护栏 Rapier 静态碰撞体：每细分段一个 cuboid（无 rigidBody → 固定不动）。
  _buildRailColliders() {
    const layout = this._railLayout();
    this.railColliders = createRailColliders(this.RAPIER, this.world, layout);
    this.railColliderCount = this.railColliders.length;
  }

  // 水体建模已整体移除：以下两个接口仅保留为恒空兼容桩，任何坐标都不会再命中水体。
  waterSurfaceY() { return null; }
  waterAt() { return null; }

  // 物理表面采样：先判泥槽/碎石贴花，再判公路带（asphalt / gravel / mud），最后是路外地形。
  sampleSurface(x, z, y = null) {
    for (const p of PATCHES) {
      if (p.type === 'water') continue;
      const dx = x - p.x, dz = z - p.z;
      if (dx * dx + dz * dz >= p.r * p.r) continue;
      if (dx * dx + dz * dz < (p.r * 0.94) * (p.r * 0.94)) {
        return p.type === 'gravel' ? 'gravel' : 'mud';
      }
    }
    const road = roadSurfaceAtXZ(this.track, x, z);
    if (road) return road.type;
    const h = y ?? this.heightOnMesh(x, z);
    const slope = Math.hypot(
      this.heightOnMesh(x + 0.8, z) - this.heightOnMesh(x - 0.8, z),
      this.heightOnMesh(x, z + 0.8) - this.heightOnMesh(x, z - 0.8)
    ) / 1.6;
    if (slope > 0.62) return 'rock';
    if (distanceToRoute(x, z) > 26 && fbm(x * 0.05, z * 0.05) > 0.52 && h > 4) return 'grass';
    return 'dry';
  }

  surfaceAt(x, z) {
    const type = this.sampleSurface(x, z);
    return { type, ...SURFACES[type] };
  }

  _buildPatches() {
    const mudTex = makeMudTexture();
    const gravelTex = makeGravelTexture();
    for (const p of PATCHES) {
      if (p.type === 'water') continue; // 零水体契约：即使旧数据混入也绝不构造水面
      if (p.type === 'gravel') {
        // 碎石滩：贴合地形的松散石粒贴花（浅凹陷、低附着观感）。
        const mat = new THREE.MeshStandardMaterial({
          map: gravelTex, color: 0xffffff, transparent: true, roughness: 0.98,
          metalness: 0.0, side: THREE.DoubleSide, depthWrite: false,
        });
        const m = new THREE.Mesh(
          makeDrapedDisc((x, z) => this.heightOnMesh(x, z), p.x, p.z, p.r * 0.94, 0.03), mat
        );
        m.renderOrder = 2;
        this.group.add(m);
      } else {
        // 干泥槽：贴合浅凹的压实泥贴花（低光泽哑光，避免高光被误读成积水/水坑）+ 车辙 + 软边。
        const mat = new THREE.MeshPhysicalMaterial({
          map: mudTex, color: 0xffffff, transparent: true, roughness: 0.84,
          metalness: 0.0, clearcoat: 0.06, clearcoatRoughness: 0.62, side: THREE.DoubleSide, depthWrite: false,
        });
        const m = new THREE.Mesh(
          makeDrapedDisc((x, z) => this.heightOnMesh(x, z), p.x, p.z, p.r * 0.96, 0.026), mat
        );
        m.renderOrder = 2;
        this.group.add(m);
      }
    }
    this._auditWaterRemoval();
  }

  // 零水体审计：数据、几何、材质、uniform 四个层面都不得残留任何水体元素。
  _auditWaterRemoval() {
    const waterPatches = PATCHES.filter((p) => p.type === 'water').length;
    let waterMeshes = 0;
    let auditedMeshes = 0;
    const markers = [];
    this.group.traverse((obj) => {
      if (!obj?.isMesh) return;
      auditedMeshes++;
      const name = String(obj.name || '');
      const matName = String(obj.material?.name || '');
      const prog = String(obj.material?.customProgramCacheKey?.() || '');
      if (/water|puddle|foam|splash/i.test(`${name} ${matName} ${prog}`)) {
        waterMeshes++;
        if (markers.length < 8) markers.push(name || matName || obj.type);
      }
      const uniforms = obj.material?.uniforms;
      if (uniforms) {
        for (const key of Object.keys(uniforms)) {
          if (/water|puddle/i.test(key)) {
            waterMeshes++;
            if (markers.length < 8) markers.push(`${name || obj.type}:${key}`);
          }
        }
      }
    });
    this.waterMeshCount = waterMeshes;
    const legacyBasins = Array.isArray(this.waterBasins) ? this.waterBasins.length : 0;
    const legacyPuddles = Array.isArray(this.puddles) ? this.puddles.length : 0;
    const ok = waterPatches === 0 && legacyBasins === 0 && legacyPuddles === 0 && waterMeshes === 0;
    this.waterAudit = {
      ok, removed: true, zeroWater: true,
      count: 0, waterPuddles: 0, puddles: 0, total: 0,
      missing: 0, leaks: 0, overlaps: 0, maxDryOverlap: 0,
      minEdgeDepth: null, containsMismatches: 0, vertices: 0, triangles: 0,
      waterPatches, waterMeshes, auditedMeshes, markers,
      patchTypes: PATCHES.reduce((acc, p) => { acc[p.type] = (acc[p.type] || 0) + 1; return acc; }, {}),
      message: ok ? '水体建模已整体移除 · 0 水域 / 0 水面网格' : `检测到残留水体：patch ${waterPatches} · mesh ${waterMeshes}`,
    };
    this.sceneAudit = this.waterAudit;
    return this.waterAudit;
  }

  _buildCheckpoints() {
    // 检查点改为沿赛道横向法线摆放的水平门架：两柱落在路肩外缘（护栏内侧），
    // 横梁与横幅始终垂直于行进方向；立柱与横梁均有 Rapier 静态碰撞体。
    const POLE_H = 5.2;
    const poleGeo = new THREE.CylinderGeometry(0.075, 0.095, POLE_H, 8);
    const barGeo = new THREE.BoxGeometry(1, 0.13, 0.19);
    const cpPoleGeo = new THREE.CylinderGeometry(0.11, 0.135, 1, 10);
    const cpBarGeo = new THREE.BoxGeometry(1, 0.16, 0.2);
    const cpBannerGeo = new THREE.PlaneGeometry(1, 1);
    const bannerRedrawers = [];
    // 未通过色（与 resetCheckpoints 一致）；通过后由 markCheckpoint 改为暗金 0xc98f2c。
    const CP_BASE = { color: 0x3a444e, emissive: 0x0a1116, emissiveIntensity: 0.22 };
    const bannerY = POLE_H - 0.62;
    CHECKPOINTS.forEach((cp, idx) => {
      const gate = checkpointGateFrame(this.track, cp, { inset: 0.55 });
      // 门架中心吸附到平滑中心线最近点（与可见路面同源，误差 ≤0.3m），切向也取平滑曲线切向。
      const centerY = this.heightOnMesh(gate.x, gate.z);
      // 左右立柱各自贴地，横梁保持严格水平（坡度/外倾弯上也不歪）。
      const groundRel = (lx) => {
        const wx = gate.x + gate.acrossX * lx;
        const wz = gate.z + gate.acrossZ * lx;
        return this.heightOnMesh(wx, wz) - centerY;
      };
      const relL = groundRel(-gate.halfSpan), relR = groundRel(gate.halfSpan);
      const topRel = Math.max(relL, relR, 0) + POLE_H;

      const g = new THREE.Group();
      const mat = new THREE.MeshStandardMaterial({ ...CP_BASE, metalness: 0.55, roughness: 0.58 });
      const left = new THREE.Mesh(cpPoleGeo, mat), right = new THREE.Mesh(cpPoleGeo, mat);
      for (const [mesh, lx, rel, side] of [[left, -gate.halfSpan, relL, -1], [right, gate.halfSpan, relR, 1]]) {
        const bottomRel = rel - 0.55;
        const poleH = topRel - bottomRel;
        mesh.scale.y = poleH;
        mesh.position.set(lx, (topRel + bottomRel) / 2, 0);
        mesh.castShadow = true;
        const wx = gate.x + gate.acrossX * lx, wz = gate.z + gate.acrossZ * lx;
        this._addStaticBox(wx, centerY + (topRel + bottomRel) / 2, wz, 0.14, poleH / 2, 0.14, gate.yaw, {
          kind: 'checkpointPost', checkpoint: idx + 1, side,
        });
      }
      const bar = new THREE.Mesh(cpBarGeo, mat);
      bar.scale.x = gate.halfSpan * 2 + 0.32; bar.position.y = topRel - 0.08;
      bar.castShadow = true;
      g.add(left, right, bar);
      this._addStaticBox(gate.x, centerY + topRel - 0.08, gate.z, gate.halfSpan + 0.16, 0.1, 0.13, gate.yaw, {
        kind: 'checkpointBeam', checkpoint: idx + 1,
      });

      // 横幅：正反两块单面牌背靠背（各自文字都是正的，任意方向通过都不会看到镜像字）。
      const btex = makeCheckpointBannerTexture(idx + 1, CHECKPOINTS.length);
      bannerRedrawers.push(() => { paintCheckpointBanner(btex.image, idx + 1, CHECKPOINTS.length); btex.needsUpdate = true; });
      const bmat = new THREE.MeshStandardMaterial({ map: btex, roughness: 0.82, metalness: 0.05, side: THREE.FrontSide });
      // 横幅宽度随门架跨度放大（约为跨度的 70%），两端留出 3m 左右空隙，比例更接近正式赛道龙门。
      const bannerW = Math.min(15.2, Math.max(6.2, gate.halfSpan * 2 - 4.2));
      const bannerH = bannerW * (112 / 1024);
      const bannerRel = topRel - 0.68;
      const bFront = new THREE.Mesh(cpBannerGeo, bmat);
      bFront.scale.set(bannerW, bannerH, 1); bFront.position.set(0, bannerRel, 0.014);
      const bBack = new THREE.Mesh(cpBannerGeo, bmat);
      bBack.scale.set(bannerW, bannerH, 1); bBack.position.set(0, bannerRel, -0.014); bBack.rotation.y = Math.PI;
      g.add(bFront, bBack);

      g.position.set(gate.x, centerY, gate.z);
      g.rotation.y = gate.yaw;
      this.group.add(g);
      this.checkpointMeshes.push({ group: g, mat, passed: false, gate, bannerW, halfSpan: gate.halfSpan });
    });
    // 字体就绪后重绘检查点横幅（首帧可能以回退字体生成）。
    try {
      const fonts = typeof document !== 'undefined' ? document.fonts : null;
      if (fonts?.load) {
        const redraw = () => { for (const fn of bannerRedrawers) fn(); };
        Promise.all([
          fonts.load('italic 800 56px "Barlow Condensed"'),
          fonts.load('700 34px "Microsoft YaHei"'),
        ]).then(redraw).catch(() => {});
        fonts.ready?.then(redraw).catch(() => {});
      }
    } catch { /* 字体重绘失败不影响几何与游戏 */ }
    // 终点线：沿用细杆 + 棋盘格横幅（保留琥珀识别色，但降低自发光，不再霓虹感）。
    const finish = new THREE.Group();
    const fm = new THREE.MeshStandardMaterial({ color: 0xe0a02a, emissive: 0x3a2408, emissiveIntensity: 0.32, metalness: 0.45, roughness: 0.5 });
    for (const s of [-1, 1]) {
      const pole = new THREE.Mesh(poleGeo, fm); pole.position.set(s * 12, POLE_H / 2, 0); finish.add(pole);
    }
    const bar = new THREE.Mesh(barGeo, fm); bar.scale.x = 24; bar.position.y = POLE_H - 0.065; finish.add(bar);
    const flag = new THREE.Mesh(
      new THREE.PlaneGeometry(22, 1.3),
      new THREE.MeshStandardMaterial({ map: makeFinishTexture(), roughness: 0.85, metalness: 0.0, side: THREE.DoubleSide })
    );
    flag.position.y = bannerY; finish.add(flag);
    finish.position.set(finishPos.x, this.heightOnMesh(finishPos.x, finishPos.z), finishPos.z);
    this.group.add(finish);
  }

  _buildScenery() {
    const rnd = mulberry32(20261219);
    const dummy = new THREE.Object3D();

    // 远景山脉剪影：环形分布的低多边形尖峰。
    const mtnGeo = new THREE.ConeGeometry(1, 1, 5, 1);
    const mtnMat = new THREE.MeshStandardMaterial({ color: 0xffffff, roughness: 1, flatShading: true });
    const MN = 64;
    const mountains = new THREE.InstancedMesh(mtnGeo, mtnMat, MN);
    for (let i = 0; i < MN; i++) {
      const a = (i / MN) * Math.PI * 2 + (rnd() - 0.5) * 0.05;
      const radius = SIZE * 0.72 + rnd() * SIZE * 0.28;
      const h = 46 + rnd() * 92, w = 34 + rnd() * 56;
      dummy.position.set(Math.cos(a) * radius, h / 2 - 10, Math.sin(a) * radius);
      dummy.rotation.set(0, rnd() * 6.283, 0);
      dummy.scale.set(w, h, w);
      dummy.updateMatrix(); mountains.setMatrixAt(i, dummy.matrix);
      const shade = 0.75 + rnd() * 0.25;
      mountains.setColorAt(i, new THREE.Color(0x5c6d7c).multiplyScalar(shade));
    }
    mountains.instanceMatrix.needsUpdate = true;
    // 旧 5 面锥山已由 SkyMountains.js 的 Musgrave 侵蚀分形远山取代，不再加入场景
    // this.group.add(mountains);

    // 云层：实例化扁球，缓慢绕场心漂移。
    const cloudGeo = new THREE.IcosahedronGeometry(1, 1);
    const cloudMat = new THREE.MeshStandardMaterial({ color: 0xffffff, roughness: 1, flatShading: true, transparent: true, opacity: 0.9 });
    const CN = 96;
    const clouds = new THREE.InstancedMesh(cloudGeo, cloudMat, CN);
    for (let i = 0; i < CN; i++) {
      const spread = SIZE * 1.94;
      const cx = (rnd() - 0.5) * spread, cz = (rnd() - 0.5) * spread, cy = 92 + rnd() * 70;
      const x = cx + (rnd() - 0.5) * 34, y = cy + (rnd() - 0.5) * 7, z = cz + (rnd() - 0.5) * 24;
      const s = 8 + rnd() * 13;
      dummy.position.set(x, y, z); dummy.rotation.set(0, rnd() * 6.283, 0);
      dummy.scale.set(s, s * 0.42, s * 0.8); dummy.updateMatrix();
      clouds.setMatrixAt(i, dummy.matrix);
    }
    clouds.instanceMatrix.needsUpdate = true;
    const cloudGroup = new THREE.Group();
    cloudGroup.add(clouds);
    // 旧 Icosahedron 扁球云=画面里的"石块云"，已由 Environment.js 的 fbm 体积云取代
    // this.group.add(cloudGroup);
    this.cloudGroup = cloudGroup;

    // 飞鸟：简化的 V 形剪影，盘旋飞行 + 振翅。
    const bpos = new Float32Array([
      -0.9, 0, 0.35, -0.05, 0, -0.18, -0.05, 0, 0.18,
      0.05, 0, -0.18, 0.9, 0, 0.35, 0.05, 0, 0.18,
    ]);
    const birdGeo = new THREE.BufferGeometry();
    birdGeo.setAttribute('position', new THREE.BufferAttribute(bpos, 3));
    birdGeo.computeVertexNormals();
    const BN = 12;
    const birds = new THREE.InstancedMesh(birdGeo, new THREE.MeshBasicMaterial({ color: 0x2c3742, side: THREE.DoubleSide }), BN);
    const birdData = [];
    for (let i = 0; i < BN; i++) birdData.push({ r: SIZE * 0.32 + rnd() * SIZE * 0.2, a: rnd() * 6.283, y: 52 + rnd() * 22, phase: rnd() * 6.283, speed: 0.11 + rnd() * 0.08 });
    this.birds = { mesh: birds, data: birdData, dummy: new THREE.Object3D() };
    this.group.add(birds);

    // 树木：树干 + 树冠（实例化），树冠带颜色变化。
    const trunkGeo = new THREE.CylinderGeometry(0.16, 0.24, 2.4, 6);
    const crownGeo = new THREE.ConeGeometry(1.5, 5.2, 7);
    const trunkMat = new THREE.MeshStandardMaterial({ color: 0x5a4028, roughness: 1 });
    const crownMat = new THREE.MeshStandardMaterial({ color: 0xffffff, roughness: 1, flatShading: true });
    const N = 230;
    const trunks = new THREE.InstancedMesh(trunkGeo, trunkMat, N);
    const crowns = new THREE.InstancedMesh(crownGeo, crownMat, N);
    let placed = 0, guard = 0;
    while (placed < N && guard++ < N * 30) {
      const x = (rnd() - 0.5) * (SIZE - 24), z = (rnd() - 0.5) * (SIZE - 24);
      if (distanceToRoute(x, z) < 20) continue;
      const gy = this.heightOnMesh(x, z);
      const s = 0.8 + rnd() * 0.7;
      dummy.position.set(x, gy + 1.2 * s, z); dummy.rotation.set(0, rnd() * 6.283, 0);
      dummy.scale.set(s, s, s); dummy.updateMatrix(); trunks.setMatrixAt(placed, dummy.matrix);
      dummy.position.set(x, gy + (2.4 + 2.6) * s, z); dummy.updateMatrix(); crowns.setMatrixAt(placed, dummy.matrix);
      crowns.setColorAt(placed, new THREE.Color(0x3d6b3c).lerp(new THREE.Color(0x6f9c46), rnd()));
      placed++;
    }
    // 旧圆锥树已由 Vegetation.js 的四种真实树种取代，不再加入场景
    // this.group.add(trunks, crowns);

    // 散落岩石：实例化多面体，增强野地层次。
    const rockGeo = new THREE.DodecahedronGeometry(1, 0);
    const rockMat = new THREE.MeshStandardMaterial({ color: 0xffffff, roughness: 1, flatShading: true });
    const RN = 120;
    const rocks = new THREE.InstancedMesh(rockGeo, rockMat, RN);
    let rp = 0, rg = 0;
    while (rp < RN && rg++ < RN * 20) {
      const x = (rnd() - 0.5) * (SIZE - 18), z = (rnd() - 0.5) * (SIZE - 18);
      if (distanceToRoute(x, z) < 13) continue;
      const gy = this.heightOnMesh(x, z), s = 0.35 + rnd() * 1.25;
      dummy.position.set(x, gy + s * 0.35, z); dummy.rotation.set(rnd(), rnd() * 6.283, rnd());
      dummy.scale.set(s, s * 0.7, s); dummy.updateMatrix();
      rocks.setMatrixAt(rp, dummy.matrix);
      rocks.setColorAt(rp, new THREE.Color(0x6e706f).multiplyScalar(0.75 + rnd() * 0.35));
      rp++;
    }
    rocks.count = rp; rocks.instanceMatrix.needsUpdate = true; rocks.castShadow = true;
    this.group.add(rocks);

    // 路旁道具：油桶 / 木箱 / 轮胎堆（实例化）。
    // 已停用：随机撒点与 TrackDressing 的统一布局（TrackLayout.PROP_KITS / TYRE_STACKS）重复且随意，
    // 由 track-layout 的布局表统一摆放（函数保留备查）。
    // this._buildProps(rnd, dummy);
  }

  _buildProps(rnd, dummy) {
    const spots = [];
    CHECKPOINTS.forEach((cp, i) => {
      const prev = i === 0 ? { x: START.x, z: START.z } : CHECKPOINTS[i - 1];
      const dx = cp.x - prev.x, dz = cp.z - prev.z, len = Math.hypot(dx, dz);
      const nx = -dz / len, nz = dx / len;
      for (const side of [-1, 1]) {
        for (let k = 0; k < 2; k++) {
          const t = 0.3 + rnd() * 0.45, off = 17 + rnd() * 5;
          spots.push({ x: prev.x + dx * t + nx * side * off, z: prev.z + dz * t + nz * side * off });
        }
      }
    });

    const barrelGeo = new THREE.CylinderGeometry(0.46, 0.46, 1.1, 12);
    const barrelMat = new THREE.MeshStandardMaterial({ color: 0xffffff, roughness: 0.6, metalness: 0.25 });
    const barrels = new THREE.InstancedMesh(barrelGeo, barrelMat, spots.length);
    const crateGeo = new THREE.BoxGeometry(1, 1, 1);
    const crateMat = new THREE.MeshStandardMaterial({ color: 0x8a6134, roughness: 1 });
    const crates = new THREE.InstancedMesh(crateGeo, crateMat, spots.length);
    const tireGeo = new THREE.TorusGeometry(0.5, 0.19, 6, 12);
    tireGeo.rotateX(Math.PI / 2);
    const tireMat = new THREE.MeshStandardMaterial({ color: 0x1c2024, roughness: 0.95 });
    const tiers = 3;
    const tires = new THREE.InstancedMesh(tireGeo, tireMat, spots.length * tiers);
    const barrelColors = [0xc0392b, 0xd68910, 0x2e6f9e];
    spots.forEach((s, i) => {
      const gy = this.heightOnMesh(s.x, s.z);
      dummy.rotation.set(0, rnd() * 6.283, 0); dummy.scale.setScalar(1);
      dummy.position.set(s.x, gy + 0.55, s.z); dummy.updateMatrix();
      barrels.setMatrixAt(i, dummy.matrix);
      barrels.setColorAt(i, new THREE.Color(barrelColors[i % barrelColors.length]));
      const cs = 0.85 + rnd() * 0.4;
      dummy.position.set(s.x + 1.6, gy + cs * 0.5, s.z + 0.8); dummy.scale.setScalar(cs); dummy.updateMatrix();
      crates.setMatrixAt(i, dummy.matrix);
      for (let t = 0; t < tiers; t++) {
        dummy.position.set(s.x - 1.7, gy + 0.2 + t * 0.36, s.z - 0.6);
        dummy.rotation.set(0, rnd() * 6.283, 0); dummy.scale.setScalar(1);
        dummy.updateMatrix(); tires.setMatrixAt(i * tiers + t, dummy.matrix);
      }
    });
    barrels.instanceMatrix.needsUpdate = true; crates.instanceMatrix.needsUpdate = true; tires.instanceMatrix.needsUpdate = true;
    barrels.castShadow = crates.castShadow = tires.castShadow = true;
    this.group.add(barrels, crates, tires);
  }

  _buildTrackFurniture() {
    const rnd = mulberry32(88991);
    const dummy = new THREE.Object3D();
    // 旧统一灰钢材质已拆分为 railBoardMat（红白条纹横杆）/ railPostMat（深灰反光立柱），见下方护栏段。

    // 看台 + 观众方阵：头 / 身体 / 帽子 / 手臂 / 腿，分色方阵，自然挥手。
    const blockColors = [0xe8483e, 0x2e86de, 0xf5b041, 0x27ae60, 0x8e44ad, 0x16a085, 0xefefef];
    const stands = [], people = [];
    CHECKPOINTS.forEach((cp, ci) => {
      const prev = ci === 0 ? { x: START.x, z: START.z } : CHECKPOINTS[ci - 1];
      const dx = cp.x - prev.x, dz = cp.z - prev.z, len = Math.hypot(dx, dz);
      const tx = dx / len, tz = dz / len;
      const nx = -dz / len, nz = dx / len;
      for (const side of [-1, 1]) {
        const t = 0.55 + (side > 0 ? 0.06 : 0);
        const cx = prev.x + dx * t, cz = prev.z + dz * t;
        const bx = cx + nx * side * 15.2, bz = cz + nz * side * 15.2;
        const color = blockColors[(ci + (side > 0 ? 0 : 3)) % blockColors.length];
        stands.push({ x: bx, z: bz, y: this.heightOnMesh(bx, bz), tx, tz, nx: nx * side, nz: nz * side, rotY: Math.atan2(-tz, tx), color });
      }
    });
    const rows = 3, perRow = 9;
    stands.forEach((st) => {
      for (let row = 0; row < rows; row++) {
        const ro = row * 1.5;
        const sx = st.x + st.nx * ro, sz = st.z + st.nz * ro;
        const footing = this.heightOnMesh(sx, sz) + 0.35 + row * 0.55;
        for (let k = 0; k < perRow; k++) {
          const along = (k - (perRow - 1) / 2) * 1.35 + (rnd() - 0.5) * 0.25;
          const px = sx + st.tx * along, pz = sz + st.tz * along;
          people.push({
            x: px, z: pz, y: footing, phase: rnd() * 6.283,
            face: st.rotY + Math.PI / 2 * Math.sign(st.nx * st.tz - st.nz * st.tx || 1),
            jump: 0.3 + rnd() * 0.7, color: st.color, hat: rnd() > 0.5,
          });
        }
      }
    });

    // 看台台阶（实例化）——已停用：旧版在每个 CHECKPOINT 两侧 15.2m 随机摆 20 组 13m 长台阶，
    // 与 TrackDressing 按 TrackLayout.SPECTATOR_STANDS 建的新看台重复叠加。新看台由 TrackDressing
    // 负责、观众由 Crowd.js 坐进同一批看台，这里不再加入场景（旧代码保留备查，不再 add 到 group）。
    if (false) {
      const standGeo = new THREE.BoxGeometry(13, 0.5, 1.5);
      const standMat = new THREE.MeshStandardMaterial({ color: 0x4a4f55, roughness: 1 });
      const stepMesh = new THREE.InstancedMesh(standGeo, standMat, stands.length * rows);
      let si = 0;
      stands.forEach((st) => {
        for (let row = 0; row < rows; row++) {
          const ro = row * 1.5;
          const sx = st.x + st.nx * ro, sz = st.z + st.nz * ro;
          dummy.position.set(sx, this.heightOnMesh(sx, sz) + 0.1 + row * 0.55, sz);
          dummy.rotation.set(0, st.rotY, 0); dummy.scale.setScalar(1);
          dummy.updateMatrix(); stepMesh.setMatrixAt(si++, dummy.matrix);
        }
      });
      stepMesh.instanceMatrix.needsUpdate = true; stepMesh.castShadow = stepMesh.receiveShadow = true;
      this.group.add(stepMesh);
    }

    // 观众：身体 / 头 / 帽 / 双臂 / 双腿，实例化，方阵配色。
    const skinMat = new THREE.MeshStandardMaterial({ color: 0xffffff, roughness: 0.9 });
    const shirtMat = new THREE.MeshStandardMaterial({ color: 0xffffff, roughness: 0.9, flatShading: true });
    const hatMat = new THREE.MeshStandardMaterial({ color: 0xffffff, roughness: 0.95 });
    const bodyGeo = new THREE.CapsuleGeometry(0.2, 0.58, 3, 8);
    const headGeo = new THREE.SphereGeometry(0.15, 8, 6);
    const hatGeo = new THREE.ConeGeometry(0.23, 0.2, 8);
    const armGeo = new THREE.BoxGeometry(0.09, 0.56, 0.09);
    const legGeo = new THREE.BoxGeometry(0.11, 0.5, 0.11);
    const bodies = new THREE.InstancedMesh(bodyGeo, shirtMat, people.length);
    const heads = new THREE.InstancedMesh(headGeo, skinMat, people.length);
    const hats = new THREE.InstancedMesh(hatGeo, hatMat, people.length);
    const arms = new THREE.InstancedMesh(armGeo, shirtMat, people.length * 2);
    const legs = new THREE.InstancedMesh(legGeo, new THREE.MeshStandardMaterial({ color: 0x2b3038, roughness: 1 }), people.length * 2);
    const skinColors = [0xd9a679, 0xb67d54, 0x8d5a3b, 0xf0c49a];
    const hatColors = [0x1d2733, 0xe8e2d4, 0xc23a2b, 0x2e6f9e];
    people.forEach((p, i) => {
      const col = new THREE.Color(p.color);
      bodies.setColorAt(i, col); arms.setColorAt(i * 2, col); arms.setColorAt(i * 2 + 1, col);
      const skin = new THREE.Color(skinColors[Math.floor(rnd() * skinColors.length)]);
      heads.setColorAt(i, skin);
      hats.setColorAt(i, p.hat ? new THREE.Color(hatColors[Math.floor(rnd() * hatColors.length)]) : skin);
      hats.count = people.length;
    });
    this.crowd = { people, bodies, heads, hats, arms, legs, dummy: new THREE.Object3D() };
    // 旧胶囊体人群已由 Crowd.js 的真人体 LOD 取代，不再加入场景
    // this.group.add(bodies, heads, hats, arms, legs);

    // 护栏主体：与 Rapier 碰撞体同源（this._railLayout()）——仅升级视觉，实例位置/碰撞体完全不变。
    // track-premium：红白条纹"糖果杆" → 真实公路镀锌钢 W 型波形梁护栏：
    //   · 横梁：W 型波纹截面（双侧对称凸筋，梁高 31cm），上下两道；PBR 贴图（albedo + ORM：
    //     钢面金属度 0.94/粗糙 0.34，锈蚀斑处粗糙→0.86 金属→0.10，下缘泥污粗糙 0.8），
    //     金属反射走 scene.environment（天空 PMREM），掠射角有真实天光反射；
    //   · 立柱：热浸镀锌方管（顶部受天光、底部泥锈）；顶帽改为深钢盖帽（去掉荧光橙塑料感）；
    //   · 每段梁 / 每根柱带轻微明度·冷暖扰动，避免整条护栏"克隆感"。
    const steel = makeRailSteelTextures();
    const postTex = makeRailPostTextures();
    const railBoardMat = new THREE.MeshStandardMaterial({
      map: steel.albedo, roughnessMap: steel.orm, metalnessMap: steel.orm,
      roughness: 1.0, metalness: 1.0, side: THREE.DoubleSide, envMapIntensity: 1.0,
    });
    const railPostMat = new THREE.MeshStandardMaterial({
      map: postTex.albedo, roughnessMap: postTex.orm, metalnessMap: postTex.orm,
      roughness: 1.0, metalness: 1.0, envMapIntensity: 1.05,
    });
    const postGeo = new THREE.BoxGeometry(0.17, 1.15, 0.17);
    const railGeo = makeWBeamGeometry();
    const capGeo = new THREE.BoxGeometry(0.22, 0.075, 0.22);
    const capMat = new THREE.MeshStandardMaterial({ color: 0x4a5157, roughness: 0.42, metalness: 0.85, envMapIntensity: 0.9 });
    const { points: rp, segments: rseg } = this._railLayout();
    const posts = new THREE.InstancedMesh(postGeo, railPostMat, rp.length);
    const rails = new THREE.InstancedMesh(railGeo, railBoardMat, rseg.length * 2);
    const caps = new THREE.InstancedMesh(capGeo, capMat, rp.length);
    const rndRail = mulberry32(31415);
    const railCol = new THREE.Color();
    rp.forEach((p, i) => {
      dummy.position.set(p.x, p.y + 0.58, p.z); dummy.rotation.set(0, 0, 0); dummy.scale.setScalar(1);
      dummy.updateMatrix(); posts.setMatrixAt(i, dummy.matrix);
      dummy.position.y = p.y + 1.19; dummy.updateMatrix(); caps.setMatrixAt(i, dummy.matrix);
      const pv = 0.86 + rndRail() * 0.22;
      posts.setColorAt(i, railCol.setRGB(pv, pv * 0.985, pv * 0.97));
    });
    let ri = 0;
    const up = new THREE.Vector3();
    rseg.forEach((s) => {
      dummy.quaternion.set(s.qx, s.qy, s.qz, s.qw);
      up.set(0, 1, 0).applyQuaternion(dummy.quaternion);
      const mx = (s.ax + s.bx) * 0.5, my = (s.ay + s.by) * 0.5, mz = (s.az + s.bz) * 0.5;
      for (const h of [0.55, 0.93]) {
        dummy.position.set(mx + up.x * h, my + up.y * h, mz + up.z * h);
        dummy.scale.set(s.len, 1, 1);
        dummy.updateMatrix(); rails.setMatrixAt(ri, dummy.matrix);
        const v = 0.84 + rndRail() * 0.22, warm = (rndRail() - 0.5) * 0.06;
        rails.setColorAt(ri, railCol.setRGB(v * (1 + warm), v, v * (1 - warm * 0.6)));
        ri++;
      }
    });
    posts.count = caps.count = rp.length; rails.count = ri;
    posts.instanceMatrix.needsUpdate = rails.instanceMatrix.needsUpdate = caps.instanceMatrix.needsUpdate = true;
    if (posts.instanceColor) posts.instanceColor.needsUpdate = true;
    if (rails.instanceColor) rails.instanceColor.needsUpdate = true;
    posts.castShadow = rails.castShadow = true;
    posts.receiveShadow = rails.receiveShadow = true;
    this.group.add(posts, rails, caps);

    // 路牌 / 冲出赛道警示 / 导向箭头。
    const signDefs = [
      { title: '陡坡 28°', sub: 'STEEP CLIMB · 减速慢行', x: 4, z: 55, rot: 0.1, accent: '#ff6b35' },
      { title: '跳台 JUMP', sub: '后空翻 · BACKFLIP →', x: 20, z: -48, rot: 0, accent: '#ffc233' },
      { title: '沙石 GRAVEL', sub: '低附着 · 稳住走线', x: 6, z: 30, rot: 0, accent: '#d6b270' },
      { title: '泥潭 MUD', sub: '强粘滞 · 避免陷车', x: -25, z: 88, rot: 0.5, accent: '#c98a4b' },
      { title: '终点 FINISH', sub: 'CHECKPOINT 5 ↑', x: 0, z: 142, rot: 0, accent: '#ffb020' },
      { title: '冲出赛道!', sub: 'OFF TRACK · 返回赛道的路线上', x: -18, z: -96, rot: -0.2, accent: '#ff3b30' },
      { title: '冲出赛道!', sub: 'OFF TRACK · 返回赛道的路线上', x: 40, z: 128, rot: 0.3, accent: '#ff3b30' },
    ];
    for (const s of signDefs) this._addSign(s.title, s.sub, s.x, s.z, s.rot, s.accent, railPostMat);

    // 弯道导向箭头：沿赛道分段布置在护栏外侧，指示行进方向。
    // track-premium：受光铝板材质 + 做旧琥珀箭头（不再是自发光黄黑贴纸）；合批为 InstancedMesh 降 draw call。
    const chevTex = makeChevronTexture();
    const chevMat = new THREE.MeshStandardMaterial({ map: chevTex, roughness: 0.55, metalness: 0.25, envMapIntensity: 0.8, side: THREE.DoubleSide });
    const chevGeo = new THREE.PlaneGeometry(2.2, 2.2);
    const chevMatrices = [];
    for (let i = 0; i < ROUTE.length - 1; i++) {
      const a = ROUTE[i], b = ROUTE[i + 1];
      const dx = b.x - a.x, dz = b.z - a.z, len = Math.hypot(dx, dz);
      const nx = -dz / len, nz = dx / len;
      const steps = Math.max(2, Math.floor(len / 16));
      for (let s = 1; s < steps; s++) {
        const t = s / steps;
        const x = a.x + dx * t + nx * 13.4, z = a.z + dz * t + nz * 13.4;
        dummy.position.set(x, this.heightOnMesh(x, z) + 1.4, z);
        dummy.rotation.set(0, Math.atan2(dx, dz), 0);
        dummy.scale.setScalar(1);
        dummy.updateMatrix();
        chevMatrices.push(dummy.matrix.clone());
      }
    }
    if (chevMatrices.length) {
      const chevMesh = new THREE.InstancedMesh(chevGeo, chevMat, chevMatrices.length);
      chevMatrices.forEach((m, i) => chevMesh.setMatrixAt(i, m));
      chevMesh.instanceMatrix.needsUpdate = true;
      chevMesh.castShadow = true;
      this.group.add(chevMesh);
    }
  }

  _addSign(title, sub, x, z, rot, accent, poleMat) {
    const g = new THREE.Group();
    const BW = 5.6, BH = 1.4;
    const gy = this.heightOnMesh(x, z);
    // 立体牌面：镀锌钢背板/包边（比牌面大一圈，形成金属包边与厚度感）+ 正面受光喷漆铝板 + 背面裸铝板。
    const frame = new THREE.Mesh(
      new THREE.BoxGeometry(BW + 0.14, BH + 0.14, 0.085),
      new THREE.MeshStandardMaterial({ color: 0x6b747c, roughness: 0.5, metalness: 0.62, envMapIntensity: 0.9 })
    );
    frame.position.set(0, 3.4, -0.048); frame.castShadow = true; g.add(frame);
    const bgeo = new THREE.PlaneGeometry(BW, BH);
    const front = new THREE.Mesh(bgeo, signBoardMaterial(makeSignTexture(title, sub, accent)));
    front.position.set(0, 3.4, 0.002); g.add(front);
    const back = new THREE.Mesh(bgeo, signBackMaterial());
    back.position.set(0, 3.4, -0.094); back.rotation.y = Math.PI; g.add(back);
    for (const sx of [-2.3, 2.3]) {
      const pole = new THREE.Mesh(new THREE.CylinderGeometry(0.07, 0.09, 3.4, 10), poleMat);
      pole.position.set(sx, 1.7, -0.17); pole.castShadow = true; g.add(pole);
    }
    // 实体碰撞（与视觉同源）：牌板 + 两根立柱均为 Rapier 静态长方体，车辆撞上路标会被真实挡住。
    // Three.js rotation.y=rot 下局部 (lx,0,lz) → 世界 (lx·cos + lz·sin, -lx·sin + lz·cos)。
    this._addStaticBox(x, gy + 3.4, z, (BW + 0.14) / 2, (BH + 0.14) / 2, 0.13, rot, {
      kind: 'sign', label: title,
    });
    const cr = Math.cos(rot), sr = Math.sin(rot);
    for (const sx of [-2.3, 2.3]) {
      const wx = x + sx * cr - 0.17 * sr;
      const wz = z - sx * sr - 0.17 * cr;
      this._addStaticBox(wx, gy + 1.7, wz, 0.13, 1.7, 0.13, rot, {
        kind: 'signPole', label: title,
      });
    }
    g.position.set(x, gy, z);
    g.rotation.y = rot;
    this.group.add(g);
  }

  _animateCrowd(t) {
    if (!this.crowd) return;
    const { people, bodies, heads, hats, arms, legs, dummy } = this.crowd;
    people.forEach((p, i) => {
      const wave = Math.sin(t * 2.1 + p.phase);
      const bounce = Math.max(0, Math.sin(t * 1.7 + p.phase * 0.6)) * p.jump;
      const bob = Math.abs(Math.sin(t * 2.6 + p.phase)) * 0.05 + bounce * 0.16;
      const yaw = p.face;
      const cos = Math.cos(yaw), sin = Math.sin(yaw);

      dummy.rotation.set(0, yaw, 0); dummy.scale.setScalar(1);
      dummy.position.set(p.x, p.y + 0.62 + bob, p.z); dummy.updateMatrix(); bodies.setMatrixAt(i, dummy.matrix);
      dummy.position.y = p.y + 1.22 + bob; dummy.updateMatrix(); heads.setMatrixAt(i, dummy.matrix);
      dummy.position.y = p.y + 1.38 + bob; dummy.rotation.set(0, yaw, Math.sin(t * 3 + p.phase) * 0.12); dummy.updateMatrix(); hats.setMatrixAt(i, dummy.matrix);

      for (let a = 0; a < 2; a++) {
        const idx = i * 2 + a, s = a === 0 ? -1 : 1;
        const raise = 0.45 + (wave * 0.5 + 0.5) * 1.85 + Math.sin(t * 5 + p.phase + a) * 0.12;
        dummy.position.set(p.x + cos * s * 0.26, p.y + 1.02 + bob, p.z - sin * s * 0.26);
        dummy.rotation.set(0, yaw, s * raise); dummy.updateMatrix(); arms.setMatrixAt(idx, dummy.matrix);
        dummy.position.set(p.x + cos * s * 0.11, p.y + 0.26 + bob, p.z - sin * s * 0.11);
        dummy.rotation.set(0, yaw, 0); dummy.updateMatrix(); legs.setMatrixAt(idx, dummy.matrix);
      }
    });
    bodies.instanceMatrix.needsUpdate = true;
    heads.instanceMatrix.needsUpdate = true;
    hats.instanceMatrix.needsUpdate = true;
    arms.instanceMatrix.needsUpdate = true;
    legs.instanceMatrix.needsUpdate = true;
  }

  _animateBirds(t) {
    if (!this.birds) return;
    const { mesh, data, dummy } = this.birds;
    data.forEach((b, i) => {
      const a = b.a + t * b.speed;
      const x = Math.cos(a) * b.r, z = Math.sin(a) * b.r;
      const y = b.y + Math.sin(t * 0.7 + b.phase) * 3;
      dummy.position.set(x, y, z);
      dummy.rotation.set(0, -a + Math.PI / 2, 0);
      const flap = 0.65 + Math.abs(Math.sin(t * 8 + b.phase)) * 0.7;
      dummy.scale.set(1, 1, flap);
      dummy.updateMatrix(); mesh.setMatrixAt(i, dummy.matrix);
    });
    mesh.instanceMatrix.needsUpdate = true;
  }

  markCheckpoint(i) {
    const c = this.checkpointMeshes[i];
    if (!c || c.passed) return;
    c.passed = true;
    // 已通过：暗金（低饱和琥珀，不刺眼；resetCheckpoints 恢复为深枪灰 0x3a444e）
    c.mat.color.setHex(0xc98f2c);
    c.mat.emissive.setHex(0x2e1d05);
  }

  resetCheckpoints() {
    for (const c of this.checkpointMeshes) {
      c.passed = false;
      // 未通过：深枪灰金属（与 _buildCheckpoints 的 CP_BASE 一致；原 0x38e8ff 荧光青太抢眼）
      c.mat.color.setHex(0x3a444e);
      c.mat.emissive.setHex(0x0a1116);
    }
  }

  startPosition() {
    return new THREE.Vector3(START.x, this.heightOnMesh(START.x, START.z) + 2.2, START.z);
  }

  update(t) {
    if (!this.legacyCrowdEnabled) this._animateCrowd(t);
    this._animateBirds(t);
    if (this.cloudGroup) this.cloudGroup.rotation.y = t * 0.004;
  }
}
