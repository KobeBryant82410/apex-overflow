// ============================================================================
// Trees.js — 高保真程序化树木 / 灌丛（零外部资源，trees-premium）
// ----------------------------------------------------------------------------
// 设计要点（为什么像真树，而不是几何体）：
//   1) 树干 / 枝条：沿样条扫掠的渐细管（根部隆起 flare + 板根、主干弯曲、
//      主枝 → 次生枝二级分叉），树皮为程序化 CanvasTexture（色图 + 切线空间
//      法线图），UV 按周长/长度做等密度重复。
//   2) 树冠：SpeedTree 式 alpha-test 叶簇卡（leaf cluster cards），每张卡是
//      2×2 细分的微拱曲面（不是平片），图集为程序化绘制的叶簇 / 针叶簇；
//      叶片覆盖率≈50%，mipmap 后 alpha 仍高于 alphaTest，远距离不会“掉叶”。
//   3) 体积感：叶卡顶点法线取「冠层径向 × 卡面法线」混合（球化法线），无论
//      卡面朝向如何，受光都像一整团树冠；顶点色带冠层深度 AO + 顶部提亮。
//   4) 透光：片元着色器叠加背光透射项（thin-surface translucency）。
//   5) 风：顶点权重摆动（主干小、枝梢大）+ 阵风 + 叶颤，实例级相位错开。
//   6) 性能：每个形态合并成 wood / foliage 两张 BufferGeometry，InstancedMesh
//      实例化；单棵约 2–3k 三角形，draw call 恒定。
//
// 导出：
//   createTreeTextures()              → { bark:{pine,oak,birch}, leaf:{pine,oak,birch,bush} }
//   buildTreeGeometry(kind,variant,seed) → { wood, foliage, height }
//   buildBushGeometry(variant, seed)  → BufferGeometry（仅叶卡，给路侧灌丛用）
//   createBushAssets()                → { geoA, geoB, material, depthMat, wind, dispose() }
//   patchWind(material, wind, opts)   → 风摆 + 透光着色器补丁
// ============================================================================

import * as THREE from 'three';

const TAU = Math.PI * 2;
const clamp = (x, a, b) => (x < a ? a : (x > b ? b : x));
const lerp = (a, b, t) => a + (b - a) * t;

function mulberry32(seed) {
  let s = seed >>> 0;
  return function () {
    s = (s + 0x6D2B79F5) | 0;
    let t = Math.imul(s ^ (s >>> 15), 1 | s);
    t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

function canvas2d(w, h) {
  const c = document.createElement('canvas');
  c.width = w; c.height = h;
  return { c, ctx: c.getContext('2d') };
}

// ============================================================================
// 1) 叶簇图集（4 tile × 256²，512²）
//    灰度绘制（色相由顶点色决定），透明区 RGB 用叶色回填（防止 mip 黑边/掉叶）
// ============================================================================
function drawLeafShape(ctx, x, y, ang, len, wid, lum, round) {
  ctx.save();
  ctx.translate(x, y);
  ctx.rotate(ang);
  const g = lum | 0;
  ctx.beginPath();
  ctx.moveTo(0, 0);
  const shoulder = round ? 1.0 : 0.84;
  ctx.bezierCurveTo(len * 0.2, -wid * shoulder, len * 0.7, -wid * shoulder, len, 0);
  ctx.bezierCurveTo(len * 0.7, wid * shoulder, len * 0.2, wid * shoulder, 0, 0);
  ctx.closePath();
  ctx.fillStyle = `rgb(${g},${g},${g})`;
  ctx.fill();
  // 主脉 + 侧脉（比叶肉暗，提供叶面细节）
  const v = (g * 0.6) | 0;
  ctx.strokeStyle = `rgba(${v},${v},${v},0.8)`;
  ctx.lineWidth = Math.max(0.7, len * 0.032);
  ctx.beginPath();
  ctx.moveTo(len * 0.05, 0);
  ctx.lineTo(len * 0.93, 0);
  ctx.stroke();
  ctx.lineWidth = Math.max(0.45, len * 0.015);
  for (let k = 1; k <= 4; k++) {
    const px = len * (0.1 + k * 0.18);
    ctx.beginPath();
    ctx.moveTo(px, 0);
    ctx.lineTo(px + len * 0.14, -wid * 0.6);
    ctx.moveTo(px, 0);
    ctx.lineTo(px + len * 0.14, wid * 0.6);
    ctx.stroke();
  }
  ctx.restore();
}

function qpt(x0, y0, cx, cy, x1, y1, t) {
  const u = 1 - t;
  return [u * u * x0 + 2 * u * t * cx + t * t * x1, u * u * y0 + 2 * u * t * cy + t * t * y1];
}
function qtan(x0, y0, cx, cy, x1, y1, t) {
  return [2 * (1 - t) * (cx - x0) + 2 * t * (x1 - cx), 2 * (1 - t) * (cy - y0) + 2 * t * (y1 - cy)];
}

const LEAF_CFG = {
  oak: { twigs: 6, lMin: 34, lMax: 52, wK: 0.38, nMin: 11, nMax: 15, lumLo: 186, lumHi: 252, round: 0.22 },
  birch: { twigs: 7, lMin: 22, lMax: 34, wK: 0.52, nMin: 15, nMax: 20, lumLo: 214, lumHi: 255, round: 0.72 },
  bush: { twigs: 6, lMin: 26, lMax: 40, wK: 0.46, nMin: 14, nMax: 19, lumLo: 198, lumHi: 255, round: 0.5 },
};

function drawBroadleafTile(ctx, kind, rnd, S) {
  const cf = LEAF_CFG[kind];
  const ox = S * 0.5, oy = S * 0.985;
  for (let i = 0; i < cf.twigs; i++) {
    const k = cf.twigs === 1 ? 0.5 : i / (cf.twigs - 1);
    const ang = lerp(-1.12, 1.12, k) + (rnd() - 0.5) * 0.24;      // 相对竖直方向
    const sa = Math.abs(Math.sin(ang));
    // 限制长度，保证整根枝条留在 tile 内（水平/竖直都留边）
    const LmaxH = (S * 0.455) / Math.max(0.22, sa);
    const L = Math.min(S * 0.93, LmaxH) * (0.72 + rnd() * 0.26);
    const ex = ox + Math.sin(ang) * L;
    const ey = Math.max(S * 0.035, oy - Math.cos(ang) * L);
    const mx = ox + Math.sin(ang) * L * 0.52 + (k - 0.5) * S * 0.10;
    const my = oy - Math.cos(ang) * L * 0.55;
    // 细枝
    ctx.strokeStyle = 'rgba(96,78,52,0.92)';
    ctx.lineCap = 'round';
    ctx.lineWidth = 2.6;
    ctx.beginPath();
    ctx.moveTo(ox, oy);
    ctx.quadraticCurveTo(mx, my, ex, ey);
    ctx.stroke();
    ctx.strokeStyle = 'rgba(150,128,92,0.55)';
    ctx.lineWidth = 1.0;
    ctx.beginPath();
    ctx.moveTo(ox, oy);
    ctx.quadraticCurveTo(mx, my, ex, ey);
    ctx.stroke();
    // 叶片沿枝互生
    const count = Math.round(lerp(cf.nMin, cf.nMax, rnd()));
    for (let j = 0; j < count; j++) {
      const t = 0.08 + 0.92 * (j + 0.15 + rnd() * 0.7) / count;
      const [px, py] = qpt(ox, oy, mx, my, ex, ey, t);
      const [tx, ty] = qtan(ox, oy, mx, my, ex, ey, t);
      const ta = Math.atan2(ty, tx);
      const side = (j % 2 === 0 ? 1 : -1) * (rnd() < 0.9 ? 1 : -1);
      const la = ta + side * (0.5 + rnd() * 0.58) + (rnd() - 0.5) * 0.22;
      const len = lerp(cf.lMin, cf.lMax, rnd()) * (0.74 + 0.36 * t);
      const wid = len * cf.wK * (0.82 + rnd() * 0.36);
      const lum = (rnd() < 0.2 ? lerp(cf.lumLo - 30, cf.lumLo + 8, rnd()) : lerp(cf.lumLo, cf.lumHi, rnd())) | 0;
      drawLeafShape(ctx, px, py, la, len, wid, lum, cf.round);
      if (j === count - 1) drawLeafShape(ctx, ex, ey, ta + (rnd() - 0.5) * 0.5, len * 0.95, wid * 0.95, lum + 6, cf.round);
    }
  }
}

function drawPineTile(ctx, rnd, S) {
  const ox = S * 0.5, oy = S * 0.985;
  const sprays = 5;
  ctx.lineCap = 'round';
  for (let i = 0; i < sprays; i++) {
    const k = i / (sprays - 1);
    const ang = lerp(-1.02, 1.02, k) + (rnd() - 0.5) * 0.18;
    const sa = Math.abs(Math.sin(ang));
    const L = Math.min(S * 0.94, (S * 0.44) / Math.max(0.2, sa)) * (0.74 + rnd() * 0.24);
    const ex = ox + Math.sin(ang) * L;
    const ey = Math.max(S * 0.03, oy - Math.cos(ang) * L);
    const mx = ox + Math.sin(ang + 0.14) * L * 0.55 + (k - 0.5) * S * 0.06;
    const my = oy - Math.cos(ang + 0.14) * L * 0.55;
    // 小枝
    ctx.strokeStyle = 'rgba(170,170,170,0.95)';
    ctx.lineWidth = 2.4;
    ctx.beginPath(); ctx.moveTo(ox, oy); ctx.quadraticCurveTo(mx, my, ex, ey); ctx.stroke();
    // 针叶：沿枝两侧交替发出
    const steps = Math.max(8, Math.floor(L / 3.4));
    for (let s = 2; s < steps; s++) {
      const t = s / steps;
      const [px, py] = qpt(ox, oy, mx, my, ex, ey, t);
      const [tx, ty] = qtan(ox, oy, mx, my, ex, ey, t);
      const ta = Math.atan2(ty, tx);
      const prof = 0.5 + 0.62 * Math.sin(Math.min(1, t * 1.18) * Math.PI * 0.92);
      for (let sd = -1; sd <= 1; sd += 2) {
        if (rnd() < 0.08) continue;
        const na = ta + sd * (0.52 + rnd() * 0.34) + (rnd() - 0.5) * 0.18;
        const nl = (24 + rnd() * 20) * prof;
        const lum = (182 + rnd() * 72) | 0;
        ctx.strokeStyle = `rgb(${lum},${lum},${lum})`;
        ctx.lineWidth = 1.5 + rnd() * 0.75;
        ctx.beginPath();
        ctx.moveTo(px, py);
        ctx.lineTo(px + Math.cos(na) * nl, py + Math.sin(na) * nl);
        ctx.stroke();
      }
    }
  }
}

// 把透明像素的 RGB 填成平均叶色（alpha 保持 0）→ mip 降采样时颜色/覆盖率都不丢
function bleedTransparent(c) {
  const ctx = c.getContext('2d');
  const img = ctx.getImageData(0, 0, c.width, c.height);
  const d = img.data;
  let sr = 0, sg = 0, sb = 0, n = 0;
  for (let i = 0; i < d.length; i += 4) {
    if (d[i + 3] > 210) { sr += d[i]; sg += d[i + 1]; sb += d[i + 2]; n++; }
  }
  const ar = n ? (sr / n) | 0 : 210, ag = n ? (sg / n) | 0 : 210, ab = n ? (sb / n) | 0 : 210;
  for (let i = 0; i < d.length; i += 4) {
    if (d[i + 3] < 10) { d[i] = ar; d[i + 1] = ag; d[i + 2] = ab; d[i + 3] = 0; }
  }
  ctx.putImageData(img, 0, 0);
}

export function makeLeafAtlas(kind) {
  const SIZE = 512, TILE = 256;
  const seeds = { pine: 31415, oak: 27182, birch: 16180, bush: 14142 };
  const rnd = mulberry32(seeds[kind] || 1234);
  const { c, ctx } = canvas2d(SIZE, SIZE);
  ctx.clearRect(0, 0, SIZE, SIZE);
  for (let t = 0; t < 4; t++) {
    const ox = (t % 2) * TILE, oy = Math.floor(t / 2) * TILE;
    ctx.save();
    ctx.beginPath(); ctx.rect(ox, oy, TILE, TILE); ctx.clip();
    ctx.translate(ox, oy);
    if (kind === 'pine') drawPineTile(ctx, rnd, TILE);
    else drawBroadleafTile(ctx, kind, rnd, TILE);
    ctx.restore();
  }
  bleedTransparent(c);
  const tex = new THREE.CanvasTexture(c);
  tex.colorSpace = THREE.SRGBColorSpace;
  tex.wrapS = tex.wrapT = THREE.ClampToEdgeWrapping;
  tex.anisotropy = 8;
  tex.minFilter = THREE.LinearMipmapLinearFilter;
  tex.magFilter = THREE.LinearFilter;
  tex.generateMipmaps = true;
  tex.needsUpdate = true;
  return tex;
}

// ============================================================================
// 2) 树皮（色图 + 法线图，256×512，横向周期无缝）
// ============================================================================
function wrapRect(ctx, x, y, w, h, W) {
  ctx.fillRect(x, y, w, h);
  if (x < 0) ctx.fillRect(x + W, y, w, h);
  if (x + w > W) ctx.fillRect(x - W, y, w, h);
}

function makeBarkColor(kind, rnd) {
  const W = 256, H = 512;
  const { c, ctx } = canvas2d(W, H);
  if (kind === 'birch') {
    ctx.fillStyle = '#e9e6da';
    ctx.fillRect(0, 0, W, H);
    // 细微灰纵向纹理
    for (let i = 0; i < 120; i++) {
      ctx.fillStyle = `rgba(120,116,104,${0.015 + rnd() * 0.05})`;
      wrapRect(ctx, rnd() * W, 0, 1 + rnd() * 5, H, W);
    }
    // 暖白/粉白斑块
    for (let i = 0; i < 40; i++) {
      ctx.fillStyle = `rgba(${rnd() < 0.5 ? '250,244,228' : '206,196,178'},${0.10 + rnd() * 0.16})`;
      wrapRect(ctx, rnd() * W, rnd() * H, 10 + rnd() * 34, 16 + rnd() * 44, W);
    }
    // 横向皮孔（白桦标志）
    for (let i = 0; i < 190; i++) {
      const y = rnd() * H, x = rnd() * W;
      const w = 3 + rnd() * 26, h = 1 + rnd() * 2.6;
      ctx.fillStyle = `rgba(28,27,24,${0.38 + rnd() * 0.5})`;
      wrapRect(ctx, x, y, w, h, W);
      if (rnd() < 0.2) wrapRect(ctx, x + w * 0.3, y + 3 + rnd() * 5, w * 0.5, h * 0.7, W);
    }
    // 黑色疤结：上部稀疏，根部（画布下方 = 树根）大块粗糙黑皮
    for (let i = 0; i < 12; i++) {
      const x = rnd() * W, y = rnd() * H * 0.82;
      const w = 10 + rnd() * 26, h = 5 + rnd() * 12;
      ctx.fillStyle = `rgba(24,23,21,${0.6 + rnd() * 0.3})`;
      ctx.beginPath();
      ctx.ellipse(x, y, w * 0.5, h * 0.5, (rnd() - 0.5) * 0.3, 0, TAU);
      ctx.fill();
      if (x + w > W) { ctx.beginPath(); ctx.ellipse(x - W, y, w * 0.5, h * 0.5, 0, 0, TAU); ctx.fill(); }
      // 下垂的泪痕
      ctx.fillStyle = 'rgba(30,28,25,0.35)';
      wrapRect(ctx, x - 1.5, y + h * 0.4, 3, 10 + rnd() * 30, W);
    }
    for (let i = 0; i < 16; i++) {
      const x = rnd() * W, y = H * (0.74 + rnd() * 0.26);
      const w = 26 + rnd() * 52, h = 14 + rnd() * 30;
      ctx.fillStyle = `rgba(${52 + rnd() * 20 | 0},${46 + rnd() * 16 | 0},${38 + rnd() * 12 | 0},${0.55 + rnd() * 0.35})`;
      ctx.beginPath();
      ctx.ellipse(x, y, w * 0.5, h * 0.5, (rnd() - 0.5) * 0.4, 0, TAU);
      ctx.fill();
      if (x + w > W) { ctx.beginPath(); ctx.ellipse(x - W, y, w * 0.5, h * 0.5, 0, 0, TAU); ctx.fill(); }
    }
    // 根部粗糙竖向裂纹
    for (let i = 0; i < 90; i++) {
      ctx.strokeStyle = `rgba(18,16,14,${0.2 + rnd() * 0.4})`;
      ctx.lineWidth = 0.8 + rnd() * 2.2;
      const x = rnd() * W, y = H * (0.72 + rnd() * 0.28);
      ctx.beginPath(); ctx.moveTo(x, y); ctx.lineTo(x + (rnd() - 0.5) * 6, y + 10 + rnd() * 40); ctx.stroke();
    }
  } else if (kind === 'pine') {
    // 樟子松 / 欧洲赤松：红褐鳞片状树皮，纵裂 + 横向鳞片
    ctx.fillStyle = '#7a4e33';
    ctx.fillRect(0, 0, W, H);
    for (let i = 0; i < 90; i++) {
      const x = rnd() * W, w = 4 + rnd() * 16;
      ctx.fillStyle = rnd() < 0.55
        ? `rgba(46,26,14,${0.14 + rnd() * 0.3})`
        : `rgba(196,138,92,${0.10 + rnd() * 0.26})`;
      wrapRect(ctx, x, 0, w, H, W);
    }
    // 鳞片：成排的横向裂缝
    for (let row = 0; row < 34; row++) {
      const y = (row / 34) * H + rnd() * 8;
      const segs = 3 + (rnd() * 3 | 0);
      for (let s = 0; s < segs; s++) {
        const x = rnd() * W, w = 12 + rnd() * 46;
        const grad = ctx.createLinearGradient(0, y, 0, y + 9);
        grad.addColorStop(0, 'rgba(12,7,4,0.62)');
        grad.addColorStop(0.55, 'rgba(34,20,11,0.30)');
        grad.addColorStop(1, 'rgba(190,132,88,0.22)');
        ctx.fillStyle = grad;
        wrapRect(ctx, x, y, w, 7 + rnd() * 5, W);
      }
    }
    // 翘起的薄鳞片高光
    for (let i = 0; i < 260; i++) {
      ctx.fillStyle = `rgba(${rnd() < 0.5 ? '214,156,108' : '58,34,20'},${0.10 + rnd() * 0.26})`;
      wrapRect(ctx, rnd() * W, rnd() * H, 3 + rnd() * 10, 1.5 + rnd() * 4, W);
    }
  } else {
    // 栎树 / 阔叶：灰褐深纵沟 + 苔藓斑
    ctx.fillStyle = '#6a5c4b';
    ctx.fillRect(0, 0, W, H);
    for (let i = 0; i < 110; i++) {
      const x = rnd() * W, w = 3 + rnd() * 13;
      ctx.fillStyle = rnd() < 0.55
        ? `rgba(30,24,17,${0.16 + rnd() * 0.34})`
        : `rgba(160,148,126,${0.10 + rnd() * 0.26})`;
      wrapRect(ctx, x, 0, w, H, W);
    }
    // 深纵沟（波状）
    for (let i = 0; i < 46; i++) {
      let x = rnd() * W;
      const w = 1.4 + rnd() * 4.2;
      const wob = 0.6 + rnd() * 1.8;
      ctx.strokeStyle = `rgba(18,13,8,${0.30 + rnd() * 0.44})`;
      ctx.lineWidth = w;
      ctx.lineCap = 'round';
      ctx.beginPath();
      ctx.moveTo(x, 0);
      for (let y = 16; y <= H; y += 16) {
        x += (rnd() - 0.5) * wob * 2.4;
        ctx.lineTo(x, y);
      }
      ctx.stroke();
    }
    // 隆起的脊
    for (let i = 0; i < 40; i++) {
      const x = rnd() * W;
      ctx.strokeStyle = `rgba(176,164,142,${0.10 + rnd() * 0.22})`;
      ctx.lineWidth = 1 + rnd() * 2.6;
      ctx.beginPath();
      ctx.moveTo(x, 0);
      let xx = x;
      for (let y = 32; y <= H; y += 32) { xx += (rnd() - 0.5) * 6; ctx.lineTo(xx, y); }
      ctx.stroke();
    }
    // 地衣 / 苔斑
    for (let i = 0; i < 60; i++) {
      ctx.fillStyle = `rgba(${rnd() < 0.5 ? '128,140,104' : '92,104,74'},${0.05 + rnd() * 0.14})`;
      ctx.beginPath();
      ctx.ellipse(rnd() * W, rnd() * H, 4 + rnd() * 16, 3 + rnd() * 10, rnd() * TAU, 0, TAU);
      ctx.fill();
    }
    // 碎屑颗粒
    for (let i = 0; i < 420; i++) {
      ctx.fillStyle = `rgba(${rnd() < 0.5 ? '20,15,10' : '168,156,134'},${0.05 + rnd() * 0.2})`;
      wrapRect(ctx, rnd() * W, rnd() * H, 1 + rnd() * 2.4, 1 + rnd() * 4, W);
    }
  }
  return c;
}

function makeBarkNormal(kind) {
  const W = 256, H = 512;
  const { c, ctx } = canvas2d(W, H);
  const img = ctx.createImageData(W, H);
  const seed = kind === 'pine' ? 1.7 : kind === 'oak' ? 4.2 : 8.9;
  const amp = kind === 'pine' ? 1.0 : kind === 'oak' ? 1.25 : 0.4;
  const hgt = (x, y) => {
    const u = (x / W) * TAU, v = y / H;
    let h = Math.sin(u * 9 + Math.sin(v * 22 + seed) * 1.6 + seed) * 0.5
      + Math.sin(u * 19 - v * 31 + seed * 2.0) * 0.26
      + Math.sin(u * 4 + v * 9 + seed) * 0.22;
    if (kind === 'pine') h += Math.sin(v * 78 + Math.sin(u * 5 + seed) * 1.4) * 0.2 * (0.5 + 0.5 * Math.sin(u * 3 + v * 37));
    if (kind === 'oak') h += Math.sin(u * 27 + v * 13 + seed) * 0.16;
    return h;
  };
  for (let y = 0; y < H; y++) {
    for (let x = 0; x < W; x++) {
      const dx = (hgt(x + 1, y) - hgt(x - 1, y)) * amp * 2.1;
      const dy = (hgt(x, y + 1) - hgt(x, y - 1)) * amp * 0.9;
      let nx = -dx, ny = -dy, nz = 1;
      const inv = 1 / Math.hypot(nx, ny, nz);
      nx *= inv; ny *= inv; nz *= inv;
      const k = (y * W + x) * 4;
      img.data[k] = (nx * 0.5 + 0.5) * 255;
      img.data[k + 1] = (ny * 0.5 + 0.5) * 255;
      img.data[k + 2] = (nz * 0.5 + 0.5) * 255;
      img.data[k + 3] = 255;
    }
  }
  ctx.putImageData(img, 0, 0);
  return c;
}

function makeBarkPair(kind) {
  const rnd = mulberry32(kind === 'pine' ? 4177 : kind === 'oak' ? 8821 : 9931);
  const map = new THREE.CanvasTexture(makeBarkColor(kind, rnd));
  map.colorSpace = THREE.SRGBColorSpace;
  map.wrapS = map.wrapT = THREE.RepeatWrapping;
  map.anisotropy = 8;
  map.needsUpdate = true;
  const normalMap = new THREE.CanvasTexture(makeBarkNormal(kind));
  normalMap.wrapS = normalMap.wrapT = THREE.RepeatWrapping;
  normalMap.anisotropy = 4;
  normalMap.needsUpdate = true;
  return { map, normalMap };
}

export function createTreeTextures() {
  return {
    bark: { pine: makeBarkPair('pine'), oak: makeBarkPair('oak'), birch: makeBarkPair('birch') },
    leaf: { pine: makeLeafAtlas('pine'), oak: makeLeafAtlas('oak'), birch: makeLeafAtlas('birch'), bush: makeLeafAtlas('bush') },
  };
}

// ============================================================================
// 3) 几何 Builder
// ============================================================================
class GeoBuilder {
  constructor() {
    this.P = []; this.N = []; this.U = []; this.C = []; this.S = []; this.Ph = [];
  }
  v(px, py, pz, nx, ny, nz, u, vv, r, g, b, s, ph) {
    this.P.push(px, py, pz);
    this.N.push(nx, ny, nz);
    this.U.push(u, vv);
    this.C.push(r, g, b);
    this.S.push(s);
    this.Ph.push(ph);
    return this.P.length / 3 - 1;
  }
  build() {
    const g = new THREE.BufferGeometry();
    g.setAttribute('position', new THREE.Float32BufferAttribute(this.P, 3));
    g.setAttribute('normal', new THREE.Float32BufferAttribute(this.N, 3));
    g.setAttribute('uv', new THREE.Float32BufferAttribute(this.U, 2));
    g.setAttribute('color', new THREE.Float32BufferAttribute(this.C, 3));
    g.setAttribute('aSway', new THREE.Float32BufferAttribute(this.S, 1));
    g.setAttribute('aPhase', new THREE.Float32BufferAttribute(this.Ph, 1));
    g.computeBoundingSphere();
    g.computeBoundingBox();
    return g;
  }
}

// 沿折线扫掠渐细管（平行输运标架，无扭曲）
function addTube(b, pts, radii, opt) {
  const radial = opt.radial ?? 8;
  const uRep = opt.uRepeat ?? 2;
  const vScale = opt.vScale ?? 0.5;
  const swayFn = opt.swayFn ?? (() => 0);
  const colFn = opt.colFn ?? (() => [1, 1, 1]);
  const rings = [];
  let prevT = null, prevN = null, vAcc = 0;
  for (let k = 0; k < pts.length; k++) {
    const p = pts[k];
    let t;
    if (k === 0) t = pts[1].clone().sub(p);
    else if (k === pts.length - 1) t = p.clone().sub(pts[k - 1]);
    else t = pts[k + 1].clone().sub(pts[k - 1]);
    if (t.lengthSq() < 1e-10) t = prevT ? prevT.clone() : new THREE.Vector3(0, 1, 0);
    t.normalize();
    let n;
    if (!prevN) {
      const ref = Math.abs(t.y) < 0.92 ? new THREE.Vector3(0, 1, 0) : new THREE.Vector3(1, 0, 0);
      n = new THREE.Vector3().crossVectors(t, ref).normalize();
    } else {
      n = prevN.clone();
      const axis = new THREE.Vector3().crossVectors(prevT, t);
      const sn = axis.length();
      if (sn > 1e-6) {
        axis.normalize();
        n.applyAxisAngle(axis, Math.asin(Math.min(1, sn)));
      }
    }
    const bn = new THREE.Vector3().crossVectors(t, n).normalize();
    if (k > 0) vAcc += p.distanceTo(pts[k - 1]);
    const r = radii[Math.min(k, radii.length - 1)];
    const col = colFn(p.y, vAcc);
    const ring = [];
    for (let j = 0; j <= radial; j++) {
      const a = (j / radial) * TAU;
      const ca = Math.cos(a), sa = Math.sin(a);
      const nx = n.x * ca + bn.x * sa, ny = n.y * ca + bn.y * sa, nz = n.z * ca + bn.z * sa;
      const s = swayFn(p.y, k / Math.max(1, pts.length - 1));
      ring.push([p.x + nx * r, p.y + ny * r, p.z + nz * r, nx, ny, nz, (j / radial) * uRep, vAcc * vScale, col[0], col[1], col[2], s]);
    }
    rings.push(ring);
    prevT = t; prevN = n;
  }
  const put = (q) => b.v(q[0], q[1], q[2], q[3], q[4], q[5], q[6], q[7], q[8], q[9], q[10], q[11], 0);
  for (let k = 0; k < rings.length - 1; k++) {
    const A = rings[k], Bn = rings[k + 1];
    for (let j = 0; j < radial; j++) {
      const a0 = A[j], a1 = A[j + 1], b0 = Bn[j], b1 = Bn[j + 1];
      put(a0); put(a1); put(b1);
      put(a0); put(b1); put(b0);
    }
  }
}

function quadSample(a, c, e, t) {
  const u = 1 - t;
  return new THREE.Vector3(
    u * u * a.x + 2 * u * t * c.x + t * t * e.x,
    u * u * a.y + 2 * u * t * c.y + t * t * e.y,
    u * u * a.z + 2 * u * t * c.z + t * t * e.z
  );
}
function quadPts(a, c, e, n) {
  const out = [];
  for (let i = 0; i <= n; i++) out.push(quadSample(a, c, e, i / n));
  return out;
}

// 板根 / 根隆（lenK 控制外伸长度：栎树粗壮外扩，白桦只是短小的根颈隆起）
function addRoots(wood, r0, rnd, n, colTop = 0.66, lenK = 1) {
  const a0 = rnd() * TAU;
  for (let i = 0; i < n; i++) {
    const a = a0 + (i * TAU) / n + (rnd() - 0.5) * 0.42;
    const len = (r0 * (2.0 + rnd() * 1.3) + 0.2) * lenK;
    const dx = Math.cos(a), dz = Math.sin(a);
    const p0 = new THREE.Vector3(dx * r0 * 0.32, 0.60 + r0 * 0.5, dz * r0 * 0.32);
    const pc = new THREE.Vector3(dx * len * 0.55, 0.30, dz * len * 0.55);
    const p1 = new THREE.Vector3(dx * len, -0.30, dz * len);
    const pts = quadPts(p0, pc, p1, 2);
    const rb = r0 * (0.40 + rnd() * 0.16);
    addTube(wood, pts, [rb, rb * 0.7, rb * 0.18], {
      radial: 5, uRepeat: 1, vScale: 0.8,
      swayFn: () => 0.04,
      colFn: (y) => { const k = colTop * (0.86 + 0.12 * clamp(y + 0.3, 0, 1)); return [k, k * 0.96, k * 0.9]; },
    });
  }
}

// 叶片簇卡：冠层径向混合法线 + 顶点色 AO。
//   o.quad=true → 1 张单四边形（2 三角形，树冠用：110–160 张/棵，性能优先）
//   否则        → 2×2 细分微拱曲面（8 三角形，近景灌丛用）
const GRID9 = [[-1, -1], [0, -1], [1, -1], [-1, 0], [0, 0], [1, 0], [-1, 1], [0, 1], [1, 1]];
const QUAD4 = [[-1, -1], [1, -1], [1, 1], [-1, 1]];
const CELLS4 = [0, 1, 3, 4];
function addCard(fol, o) {
  const n = new THREE.Vector3(o.nx, o.ny, o.nz);
  if (n.lengthSq() < 1e-6) n.set(0, 1, 0);
  n.normalize();
  const ref = Math.abs(n.y) < 0.94 ? new THREE.Vector3(0, 1, 0) : new THREE.Vector3(1, 0, 0);
  const U0 = new THREE.Vector3().crossVectors(ref, n).normalize();
  const V0 = new THREE.Vector3().crossVectors(n, U0).normalize();
  const roll = o.roll || 0, cr = Math.cos(roll), sr = Math.sin(roll);
  const U = U0.clone().multiplyScalar(cr).addScaledVector(V0, sr);
  const V = V0.clone().multiplyScalar(cr).addScaledVector(U0, -sr);
  const hw = o.w * 0.5, hh = o.h * 0.5;
  const bulge = (o.bulge ?? 0.16) * o.h;
  const nb = o.nBlend ?? 0.76;
  const upBias = o.upBias ?? 0.12;
  const crown = o.crown;
  const tile = (o.tile ?? 0) & 3;
  const tc = tile % 2, tr = tile >> 1;
  const inset = 0.03;
  const quad = !!o.quad;
  const GRID = quad ? QUAD4 : GRID9;
  const GN = GRID.length;
  const P = new Float32Array(GN * 3), N = new Float32Array(GN * 3), UV = new Float32Array(GN * 2), C = new Float32Array(GN * 3), S = new Float32Array(GN);
  const ph = o.phase ?? 0;
  for (let i = 0; i < GN; i++) {
    const a = GRID[i][0], bb = GRID[i][1];
    const center = (a === 0 && bb === 0);
    const zo = center ? bulge : (a === 0 || bb === 0) ? bulge * 0.42 : -bulge * 0.12;
    const px = o.x + U.x * a * hw + V.x * bb * hh + n.x * zo;
    const py = o.y + U.y * a * hw + V.y * bb * hh + n.y * zo;
    const pz = o.z + U.z * a * hw + V.z * bb * hh + n.z * zo;
    P[i * 3] = px; P[i * 3 + 1] = py; P[i * 3 + 2] = pz;
    let rx = px - crown[0], ry = (py - crown[1]) * 0.82, rz = pz - crown[2];
    const rl = Math.hypot(rx, ry, rz) || 1;
    rx /= rl; ry /= rl; rz /= rl;
    let nx = n.x * (1 - nb) + rx * nb, ny = n.y * (1 - nb) + ry * nb + upBias, nz = n.z * (1 - nb) + rz * nb;
    const nl = Math.hypot(nx, ny, nz) || 1;
    N[i * 3] = nx / nl; N[i * 3 + 1] = ny / nl; N[i * 3 + 2] = nz / nl;
    const lu = 0.5 + a * 0.5, lv = 0.5 + bb * 0.5;
    UV[i * 2] = tc * 0.5 + (inset + lu * (1 - 2 * inset)) * 0.5;
    UV[i * 2 + 1] = 1 - tr * 0.5 - (1 - (inset + lv * (1 - 2 * inset))) * 0.5;
    const shade = 0.86 + 0.15 * lv + (center ? 0.08 : 0.0);
    C[i * 3] = Math.min(1.4, o.col[0] * shade);
    C[i * 3 + 1] = Math.min(1.4, o.col[1] * shade);
    C[i * 3 + 2] = Math.min(1.4, o.col[2] * shade);
    S[i] = o.sway * (0.84 + 0.2 * lv + (center ? 0.09 : 0.0));
  }
  const emit = (k) => fol.v(P[k * 3], P[k * 3 + 1], P[k * 3 + 2], N[k * 3], N[k * 3 + 1], N[k * 3 + 2], UV[k * 2], UV[k * 2 + 1], C[k * 3], C[k * 3 + 1], C[k * 3 + 2], S[k], ph);
  if (quad) {
    emit(0); emit(1); emit(2);
    emit(0); emit(2); emit(3);
    return;
  }
  for (const i of CELLS4) {
    emit(i); emit(i + 3); emit(i + 4);
    emit(i); emit(i + 4); emit(i + 1);
  }
}

function makePalette(hexes, weights) {
  const cols = hexes.map((h) => new THREE.Color(h));
  return (r) => {
    let acc = 0;
    for (let i = 0; i < weights.length; i++) { acc += weights[i]; if (r <= acc) return cols[i]; }
    return cols[cols.length - 1];
  };
}
const tint = (c, b) => [c.r * b, c.g * b, c.b * b];

// ============================================================================
// 4) 树种
// ============================================================================

// 尺寸参数：近景 / 远景 LOD 必须从同一 seed 的同一串随机数取到相同的外形（高度/倾斜）
function pineDims(rnd, variant) {
  const H = 8.8 + variant * 1.0 + rnd() * 0.6;
  const r0 = 0.28 + rnd() * 0.05;
  const la = rnd() * TAU, lean = 0.25 + rnd() * 0.32;
  return { H, r0, lx: Math.cos(la) * lean, lz: Math.sin(la) * lean };
}
function oakDims(rnd, variant) {
  const H = 7.6 + variant * 0.8 + rnd() * 0.5;
  const r0 = 0.42 + rnd() * 0.07;
  const la = rnd() * TAU, lean = 0.10 + rnd() * 0.2;
  const forkT = 0.36 + rnd() * 0.07;
  const forkY = -0.35 + (H + 0.35) * forkT;
  return { H, r0, lx: Math.cos(la) * lean, lz: Math.sin(la) * lean, forkT, forkY };
}
function birchDims(rnd, variant) {
  const H = 9.0 + variant * 0.8 + rnd() * 0.6;
  const r0 = 0.155 + rnd() * 0.03;
  const la = rnd() * TAU, lean = 0.35 + rnd() * 0.45;
  return { H, r0, lx: Math.cos(la) * lean, lz: Math.sin(la) * lean };
}

// ① 针叶松 / 云杉：微弯主干 + 轮生下垂枝条 + 枝上针叶簇卡（逐层收窄，不规则）
function buildPine(rnd, variant) {
  const wood = new GeoBuilder(), fol = new GeoBuilder();
  const { H, r0, lx, lz } = pineDims(rnd, variant);
  const trunkAt = (t) => {
    const y = -0.35 + (H + 0.35) * t;
    return new THREE.Vector3(
      lx * t * t + Math.sin(t * 5.1 + variant * 2.1) * 0.09 * t,
      y,
      lz * t * t + Math.cos(t * 4.3 + variant) * 0.07 * t
    );
  };
  const tpts = [], trad = [];
  const TN = 8;
  for (let i = 0; i <= TN; i++) {
    const t = i / TN;
    tpts.push(trunkAt(t));
    const flare = 1 + 0.62 * Math.exp(-t * 17);
    trad.push(r0 * flare * Math.pow(1 - 0.88 * t, 1.08) + 0.012);
  }
  addTube(wood, tpts, trad, {
    radial: 8, uRepeat: 2, vScale: 0.55,
    swayFn: (y) => 0.34 * Math.pow(clamp(y / H, 0, 1), 2.0),
    colFn: (y) => { const k = 0.70 + 0.28 * clamp(y / H, 0, 1); return [k, k * 0.97, k * 0.93]; },
  });
  addRoots(wood, r0, rnd, 5, 0.64);

  const crown = [lx * 0.55, H * 0.62, lz * 0.55];
  const pick = makePalette([0x1f4428, 0x2b5c34, 0x3d7842, 0x5f904c], [0.28, 0.36, 0.25, 0.11]);
  const crownBase = 0.30 + rnd() * 0.04;
  const tiers = 8 + variant;
  for (let i = 0; i < tiers; i++) {
    const k = i / (tiers - 1);
    const t = crownBase + (0.955 - crownBase) * Math.pow(k, 0.92);
    const c0 = trunkAt(t);
    const ccx = c0.x, cy = c0.y, ccz = c0.z;
    const spread = 2.45 * Math.pow(1 - k, 0.86) + 0.42;
    const arms = 5 + Math.round((1 - k) * 1.4 + rnd() * 0.9);
    const phase = rnd() * TAU;
    for (let j = 0; j < arms; j++) {
      const a = phase + (j * TAU) / arms + (rnd() - 0.5) * 0.42;
      const len = spread * (0.80 + rnd() * 0.38);
      const dx = Math.cos(a), dz = Math.sin(a);
      const start = new THREE.Vector3(ccx, cy, ccz);
      const mid = new THREE.Vector3(ccx + dx * len * 0.42, cy + 0.12 + rnd() * 0.14, ccz + dz * len * 0.42);
      const end = new THREE.Vector3(ccx + dx * len, cy - 0.26 - rnd() * 0.34, ccz + dz * len);
      const pts = quadPts(start, mid, end, 3);
      const rb = (0.075 * (1 - k) + 0.026) * (0.8 + rnd() * 0.35);
      const swayB = 0.12 + 0.5 * Math.pow(clamp((cy + 0.3) / H, 0, 1), 1.5);
      addTube(wood, pts, [rb, rb * 0.68, rb * 0.42, rb * 0.17], {
        radial: 4, uRepeat: 1, vScale: 1.1,
        swayFn: (y, tt) => swayB * (0.3 + 0.7 * tt),
        colFn: () => [0.84, 0.78, 0.72],
      });
      const nCards = 3 + (rnd() < 0.38 ? 1 : 0);
      for (let q = 0; q < nCards; q++) {
        const u = nCards === 3 ? 0.42 + q * 0.29 : 0.30 + q * 0.233;
        const pos = quadSample(start, mid, end, Math.min(1, u));
        const rr = (len * u) / Math.max(0.4, spread);
        const palC = pick(rnd());
        const bright = 0.62 + 0.34 * clamp(rr, 0, 1.15) + 0.24 * k + (rnd() - 0.5) * 0.14;
        addCard(fol, {
          x: pos.x + (rnd() - 0.5) * 0.18, y: pos.y + 0.10 + (rnd() - 0.5) * 0.1, z: pos.z + (rnd() - 0.5) * 0.18,
          w: (1.46 - 0.56 * k) * (0.86 + rnd() * 0.32),
          h: (1.04 - 0.34 * k) * (0.86 + rnd() * 0.30),
          nx: dx * 0.4 + (rnd() - 0.5) * 0.8, ny: 0.5 + rnd() * 0.5, nz: dz * 0.4 + (rnd() - 0.5) * 0.8,
          roll: (rnd() - 0.5) * 1.6,
          tile: (i + j + q) % 4,
          col: tint(palC, bright),
          sway: swayB * (0.65 + 0.5 * u) + 0.10,
          quad: true, crown, nBlend: 0.62, bulge: 0.13, upBias: 0.18, phase: 0,
        });
      }
    }
  }
  // 顶梢：竖立交叉针簇
  const tip = trunkAt(0.985);
  for (let j = 0; j < 5; j++) {
    const a = j * 1.2566 + rnd() * 0.6;
    const palC = pick(rnd());
    addCard(fol, {
      x: tip.x + Math.cos(a) * 0.11, y: H + 0.12, z: tip.z + Math.sin(a) * 0.11,
      w: 0.66 + rnd() * 0.16, h: 0.95 + rnd() * 0.22,
      nx: Math.cos(a) * 0.5, ny: 0.35 + rnd() * 0.3, nz: Math.sin(a) * 0.5,
      roll: (rnd() - 0.5) * 0.8, tile: j % 4,
      col: tint(palC, 1.04 + rnd() * 0.12), sway: 0.62, quad: true, crown, nBlend: 0.6, bulge: 0.12, upBias: 0.3, phase: 0,
    });
  }
  return { wood, fol, H };
}

// ② 阔叶树（栎/枫）：粗壮板根主干 → 5–6 根主枝 → 次生枝 → 末端 + 冠顶叶簇
function buildOak(rnd, variant) {
  const wood = new GeoBuilder(), fol = new GeoBuilder();
  const { H, r0, lx, lz, forkY } = oakDims(rnd, variant);
  const trunkAt = (t) => {
    const y = -0.35 + (forkY + 0.35) * t;
    return new THREE.Vector3(
      lx * t * t * 0.8 + Math.sin(t * 3.6 + variant * 1.3) * 0.09 * t,
      y,
      lz * t * t * 0.8 + Math.cos(t * 4.1 + variant) * 0.08 * t
    );
  };
  const tpts = [], trad = [];
  const TN = 6;
  for (let i = 0; i <= TN; i++) {
    const t = i / TN;
    tpts.push(trunkAt(t));
    const flare = 1 + 0.80 * Math.exp(-t * 15);
    trad.push(r0 * flare * (1 - 0.42 * t) + 0.02);
  }
  addTube(wood, tpts, trad, {
    radial: 10, uRepeat: 3, vScale: 0.34,
    swayFn: (y) => 0.28 * Math.pow(clamp(y / H, 0, 1), 2.0),
    colFn: (y) => { const k = 0.68 + 0.30 * clamp(y / H, 0, 1); return [k, k * 0.97, k * 0.94]; },
  });
  addRoots(wood, r0, rnd, 6, 0.66);

  const fork = tpts[TN];
  const nL = 5 + variant;
  const a0 = rnd() * TAU;
  const tips = [];
  const limbR = r0 * 0.5;
  for (let i = 0; i < nL; i++) {
    const a = a0 + (i * TAU) / nL + (rnd() - 0.5) * 0.45;
    const dx = Math.cos(a), dz = Math.sin(a);
    const len = 1.55 + rnd() * 0.9;
    const up = H * (0.30 + rnd() * 0.10);
    const start = new THREE.Vector3(fork.x + dx * limbR * 0.2, fork.y - 0.12 - (i % 2) * 0.17, fork.z + dz * limbR * 0.2);
    const mid = new THREE.Vector3(fork.x + dx * len * 0.42, start.y + up * 0.62, fork.z + dz * len * 0.42);
    const end = new THREE.Vector3(fork.x + dx * len, start.y + up, fork.z + dz * len);
    const pts = quadPts(start, mid, end, 5);
    const rb = limbR * (0.92 + rnd() * 0.22);
    const radii = [];
    for (let q = 0; q <= 5; q++) radii.push(rb * Math.pow(1 - q / 5, 0.85) * 0.86 + 0.026);
    const swayL = 0.14 + 0.42 * clamp(end.y / H, 0, 1.1);
    addTube(wood, pts, radii, {
      radial: 6, uRepeat: 2, vScale: 0.5,
      swayFn: (y, tt) => 0.2 + swayL * tt * tt,
      colFn: () => [0.84, 0.80, 0.76],
    });
    tips.push({ x: end.x, y: end.y, z: end.z, sway: 0.42 + 0.3 * swayL });
    // 次生枝 ×2
    for (let s = 0; s < 2; s++) {
      const tAtt = s === 0 ? 0.44 + rnd() * 0.12 : 0.78 + rnd() * 0.10;
      const base = quadSample(start, mid, end, tAtt);
      const sa = a + (s === 0 ? 1 : -1) * (0.55 + rnd() * 0.42);
      const sl = (0.95 + rnd() * 0.75) * (1 - tAtt * 0.28);
      const sEnd = new THREE.Vector3(base.x + Math.cos(sa) * sl, base.y + 0.55 + rnd() * 0.7, base.z + Math.sin(sa) * sl);
      const sMid = new THREE.Vector3(base.x + Math.cos(sa) * sl * 0.5, base.y + 0.26, base.z + Math.sin(sa) * sl * 0.5);
      const spts = quadPts(base, sMid, sEnd, 3);
      const srb = 0.058 + rnd() * 0.03;
      addTube(wood, spts, [srb, srb * 0.66, srb * 0.38, 0.014], {
        radial: 4, uRepeat: 1, vScale: 0.9,
        swayFn: (y, tt) => 0.38 + 0.42 * tt,
        colFn: () => [0.85, 0.80, 0.75],
      });
      tips.push({ x: sEnd.x, y: sEnd.y, z: sEnd.z, sway: 0.6 + 0.25 * rnd() });
    }
  }

  const crown = [fork.x + lx * 0.3, forkY + H * 0.44, fork.z + lz * 0.3];
  const CR = [3.3, 1.95, 3.3];
  const pick = makePalette([0x2a5423, 0x3c722b, 0x558e34, 0x80a840], [0.25, 0.35, 0.28, 0.12]);
  const addCluster = (cx, cy, cz, R, nCards, sizeK = 1) => {
    for (let q = 0; q < nCards; q++) {
      const ox = (rnd() - 0.5) * R * 1.2, oy = (rnd() - 0.5) * R * 0.9, oz = (rnd() - 0.5) * R * 1.2;
      const px = cx + ox, py = cy + oy, pz = cz + oz;
      const ex = (px - crown[0]) / CR[0], ey = (py - crown[1]) / CR[1], ez = (pz - crown[2]) / CR[2];
      const depth = clamp(Math.sqrt(ex * ex + ey * ey + ez * ez), 0, 1.15);
      const palC = pick(rnd());
      const bright = (0.56 + 0.40 * depth + 0.14 * clamp(ey, -1, 1) + (rnd() - 0.5) * 0.15) * sizeK;
      addCard(fol, {
        x: px, y: py, z: pz,
        w: (1.45 + rnd() * 0.65) * sizeK, h: (1.12 + rnd() * 0.5) * sizeK,
        nx: ox / R + (rnd() - 0.5) * 0.95, ny: (oy / R) * 0.75 + 0.25 + (rnd() - 0.5) * 0.95, nz: oz / R + (rnd() - 0.5) * 0.95,
        roll: (rnd() - 0.5) * 2.4,
        tile: (rnd() * 4) | 0,
        col: tint(palC, bright),
        sway: 0.42 + 0.48 * clamp(py / H, 0, 1.1) + 0.12 * rnd(),
        quad: true, crown, nBlend: 0.8, bulge: 0.17, upBias: 0.12, phase: 0,
      });
    }
  };
  for (const tp of tips) addCluster(tp.x, tp.y + 0.15, tp.z, 1.16, 5, 1);
  // 冠顶 + 中心填充（避免中间空洞）
  for (let q = 0; q < 5; q++) {
    const a = rnd() * TAU, r = 0.45 + rnd() * 1.05;
    addCluster(crown[0] + Math.cos(a) * r, crown[1] + 0.4 + rnd() * 0.8, crown[2] + Math.sin(a) * r, 1.08, 4, 1.02);
  }
  for (let q = 0; q < 4; q++) {
    const a = rnd() * TAU, r = 0.8 + rnd() * 1.4;
    addCluster(crown[0] + Math.cos(a) * r, crown[1] - 0.35 + rnd() * 0.3, crown[2] + Math.sin(a) * r, 1.05, 3, 0.98);
  }
  return { wood, fol, H };
}

// ③ 白桦：细白干微倾 + 细密上扬枝条 + 通透黄绿叶簇
function buildBirch(rnd, variant) {
  const wood = new GeoBuilder(), fol = new GeoBuilder();
  const { H, r0, lx, lz } = birchDims(rnd, variant);
  const trunkAt = (t) => {
    const y = -0.3 + (H + 0.3) * t;
    return new THREE.Vector3(
      lx * Math.pow(t, 1.7) + Math.sin(t * 6.0 + variant * 2.4) * 0.10 * t,
      y,
      lz * Math.pow(t, 1.7) + Math.cos(t * 5.2 + variant * 1.1) * 0.08 * t
    );
  };
  const tpts = [], trad = [];
  const TN = 9;
  for (let i = 0; i <= TN; i++) {
    const t = i / TN;
    tpts.push(trunkAt(t));
    const flare = 1 + 0.5 * Math.exp(-t * 20);
    trad.push(r0 * flare * Math.pow(1 - 0.80 * t, 1.0) + 0.010);
  }
  addTube(wood, tpts, trad, {
    radial: 8, uRepeat: 2, vScale: 0.5,
    swayFn: (y) => 0.42 * Math.pow(clamp(y / H, 0, 1), 1.8),
    colFn: (y) => { const k = 0.80 + 0.20 * clamp(y / H, 0, 1); return [k, k, k * 0.98]; },
  });
  addRoots(wood, r0 * 1.05, rnd, 4, 0.74, 0.5);

  const crown = [lx, H * 0.68, lz];
  const pick = makePalette([0x54782e, 0x709234, 0x92ae40, 0xb2c458], [0.22, 0.36, 0.29, 0.13]);
  const anchors = [];
  const nb = 15 + variant * 2;
  for (let i = 0; i < nb; i++) {
    const t = 0.42 + 0.53 * Math.pow((i + rnd() * 0.6) / nb, 0.9);
    const base = trunkAt(t);
    const a = i * 2.39996 + rnd() * 0.9;
    const dx = Math.cos(a), dz = Math.sin(a);
    const len = (1.35 + rnd() * 1.05) * (1.12 - t * 0.55);
    const rise = 0.35 + rnd() * 0.85;
    const mid = new THREE.Vector3(base.x + dx * len * 0.45, base.y + rise * 0.75, base.z + dz * len * 0.45);
    const end = new THREE.Vector3(base.x + dx * len, base.y + rise - rnd() * 0.45, base.z + dz * len);
    const pts = quadPts(base, mid, end, 3);
    const rb = 0.045 + rnd() * 0.022;
    const swayB = 0.34 + 0.5 * t;
    addTube(wood, pts, [rb, rb * 0.68, rb * 0.4, 0.012], {
      radial: 4, uRepeat: 1, vScale: 1.2,
      swayFn: (y, tt) => swayB * (0.4 + 0.6 * tt),
      colFn: () => { const k = 0.52 + 0.34 * t; return [k * 0.94, k * 0.82, k * 0.74]; },
    });
    for (let q = 0; q < 3; q++) {
      const u = 0.5 + q * 0.25;
      const pos = quadSample(base, mid, end, u);
      anchors.push({ x: pos.x, y: pos.y + 0.08, z: pos.z, dx, dz, sway: swayB * (0.6 + 0.5 * u) + 0.12 });
    }
  }
  const top = trunkAt(0.985);
  anchors.push({ x: top.x, y: H + 0.25, z: top.z, dx: 0, dz: 0, sway: 0.95 });
  for (const an of anchors) {
    const nC = 2 + (rnd() < 0.45 ? 1 : 0);
    for (let q = 0; q < nC; q++) {
      const px = an.x + (rnd() - 0.5) * 0.64, py = an.y + (rnd() - 0.5) * 0.52, pz = an.z + (rnd() - 0.5) * 0.64;
      const ey = (py - crown[1]) / (H * 0.34);
      const palC = pick(rnd());
      const bright = 0.74 + 0.26 * clamp(ey + 0.5, 0, 1.2) + (rnd() - 0.5) * 0.18;
      addCard(fol, {
        x: px, y: py, z: pz,
        w: 0.98 + rnd() * 0.5, h: 0.86 + rnd() * 0.4,
        nx: an.dx * 0.45 + (rnd() - 0.5) * 1.25, ny: 0.35 + rnd() * 0.6, nz: an.dz * 0.45 + (rnd() - 0.5) * 1.25,
        roll: (rnd() - 0.5) * 2.2,
        tile: (rnd() * 4) | 0,
        col: tint(palC, bright),
        sway: an.sway, quad: true, crown, nBlend: 0.72, bulge: 0.15, upBias: 0.14, phase: 0,
      });
    }
  }
  return { wood, fol, H };
}

// ---------------- 远景低模（距离 LOD：~50–100 三角形，剪影/配色与近景一致） ----------------
function farTrunk(wood, pts, radii, H, colFn, radial = 5) {
  addTube(wood, pts, radii, {
    radial, uRepeat: 2, vScale: 0.4,
    swayFn: (y) => 0.34 * Math.pow(clamp(y / H, 0, 1), 2.0),
    colFn,
  });
}
function buildPineFar(rnd, variant, seed) {
  const { H, r0, lx, lz } = pineDims(mulberry32(seed), variant);
  const wood = new GeoBuilder(), fol = new GeoBuilder();
  const pts = [], rad = [];
  for (let i = 0; i <= 4; i++) {
    const t = i / 4;
    pts.push(new THREE.Vector3(lx * t * t, -0.35 + (H + 0.35) * t, lz * t * t));
    rad.push(r0 * (1 + 0.55 * Math.exp(-t * 17)) * Math.pow(1 - 0.84 * t, 1.05) + 0.02);
  }
  farTrunk(wood, pts, rad, H, (y) => { const k = 0.70 + 0.28 * clamp(y / H, 0, 1); return [k, k * 0.97, k * 0.93]; });
  const crown = [lx * 0.55, H * 0.62, lz * 0.55];
  const pick = makePalette([0x1f4428, 0x2b5c34, 0x3d7842, 0x5f904c], [0.28, 0.36, 0.25, 0.11]);
  const tiers = 5;
  for (let i = 0; i < tiers; i++) {
    const k = i / (tiers - 1);
    const t = 0.34 + 0.60 * k;
    const cy = -0.35 + (H + 0.35) * t;
    const spread = 2.2 * Math.pow(1 - k, 0.86) + 0.55;
    const n = 5;
    const ph = rnd() * TAU;
    for (let j = 0; j < n; j++) {
      const a = ph + (j * TAU) / n + (rnd() - 0.5) * 0.32;
      const rr = spread * (0.42 + rnd() * 0.34);
      const px = lx * t * t + Math.cos(a) * rr, pz = lz * t * t + Math.sin(a) * rr, py = cy + 0.12 + rnd() * 0.2;
      const palC = pick(rnd());
      const bright = 0.66 + 0.3 * (rr / spread) + 0.24 * k + (rnd() - 0.5) * 0.1;
      addCard(fol, {
        x: px, y: py, z: pz,
        w: 1.9 - 0.5 * k + rnd() * 0.4, h: 1.35 - 0.3 * k + rnd() * 0.3,
        nx: Math.cos(a) * 0.35 + (rnd() - 0.5) * 0.5, ny: 0.55 + rnd() * 0.3, nz: Math.sin(a) * 0.35 + (rnd() - 0.5) * 0.5,
        roll: (rnd() - 0.5) * 1.3, tile: (rnd() * 4) | 0,
        col: tint(palC, bright),
        sway: 0.15 + 0.5 * clamp(py / H, 0, 1),
        quad: true, crown, nBlend: 0.62, bulge: 0.1, upBias: 0.18, phase: 0,
      });
    }
  }
  for (let j = 0; j < 3; j++) {
    const palC = pick(rnd());
    addCard(fol, {
      x: lx + (j - 1) * 0.12, y: H - 0.05, z: lz, w: 0.9, h: 1.5,
      nx: j - 1, ny: 0.4, nz: (j % 2) - 0.5, roll: 0.3 * j, tile: j,
      col: tint(palC, 1.05), sway: 0.62, quad: true, crown, nBlend: 0.6, bulge: 0.1, upBias: 0.3, phase: 0,
    });
  }
  return { wood, fol };
}
function buildOakFar(rnd, variant, seed) {
  const { H, r0, lx, lz, forkY } = oakDims(mulberry32(seed), variant);
  const wood = new GeoBuilder(), fol = new GeoBuilder();
  const pts = [], rad = [];
  for (let i = 0; i <= 4; i++) {
    const t = i / 4;
    pts.push(new THREE.Vector3(lx * t * t * 0.8, -0.35 + (forkY + 0.35) * t, lz * t * t * 0.8));
    rad.push(r0 * (1 + 0.75 * Math.exp(-t * 15)) * (1 - 0.4 * t) + 0.03);
  }
  farTrunk(wood, pts, rad, H, (y) => { const k = 0.68 + 0.30 * clamp(y / H, 0, 1); return [k, k * 0.97, k * 0.94]; });
  const crown = [lx * 0.3, forkY + H * 0.44, lz * 0.3];
  const CR = [3.3, 1.95, 3.3];
  const pick = makePalette([0x2a5423, 0x3c722b, 0x558e34, 0x80a840], [0.25, 0.35, 0.28, 0.12]);
  // 分簇布置（不是规则椭球）：6 根主枝末端各一簇 + 冠顶 5 张 + 下层 4 张（把分叉口盖住，避免"球+棍"）
  const addFar = (px, py, pz, dx, dy, dz, depth, wBase) => {
    const palC = pick(rnd());
    const bright = 0.56 + 0.42 * clamp(depth, 0, 1.15) + 0.12 * dy + (rnd() - 0.5) * 0.14;
    addCard(fol, {
      x: px, y: py, z: pz, w: wBase + rnd() * 0.5, h: wBase * 0.78 + rnd() * 0.45,
      nx: dx + (rnd() - 0.5) * 0.8, ny: dy * 0.8 + 0.28 + (rnd() - 0.5) * 0.6, nz: dz + (rnd() - 0.5) * 0.8,
      roll: (rnd() - 0.5) * 2.6, tile: (rnd() * 4) | 0,
      col: tint(palC, bright),
      sway: 0.42 + 0.46 * clamp(py / H, 0, 1),
      quad: true, crown, nBlend: 0.82, bulge: 0.12, upBias: 0.12, phase: 0,
    });
  };
  const a0 = rnd() * TAU;
  const nL = 6;
  for (let i = 0; i < nL; i++) {
    const a = a0 + (i * TAU) / nL + (rnd() - 0.5) * 0.5;
    const dx = Math.cos(a), dz = Math.sin(a);
    const len = 1.9 + rnd() * 0.9;
    const ty = forkY + H * (0.30 + rnd() * 0.10);
    for (let q = 0; q < 3; q++) {
      const px = crown[0] + dx * len + (rnd() - 0.5) * 1.5;
      const py = ty + (rnd() - 0.35) * 1.3;
      const pz = crown[2] + dz * len + (rnd() - 0.5) * 1.5;
      const ex = (px - crown[0]) / CR[0], ey = (py - crown[1]) / CR[1], ez = (pz - crown[2]) / CR[2];
      addFar(px, py, pz, dx * 0.8, 0.35, dz * 0.8, Math.sqrt(ex * ex + ey * ey + ez * ez), 2.05);
    }
  }
  for (let i = 0; i < 5; i++) {
    const a = rnd() * TAU, r = rnd() * 1.3;
    addFar(crown[0] + Math.cos(a) * r, crown[1] + 0.35 + rnd() * 0.8, crown[2] + Math.sin(a) * r, Math.cos(a) * 0.3, 0.8, Math.sin(a) * 0.3, 0.92 + rnd() * 0.2, 2.3);
  }
  for (let i = 0; i < 4; i++) {
    const a = rnd() * TAU, r = 1.0 + rnd() * 1.3;
    addFar(crown[0] + Math.cos(a) * r, forkY + 1.1 + rnd() * 0.7, crown[2] + Math.sin(a) * r, Math.cos(a) * 0.7, -0.15, Math.sin(a) * 0.7, 0.45 + rnd() * 0.2, 1.95);
  }
  return { wood, fol };
}
function buildBirchFar(rnd, variant, seed) {
  const { H, r0, lx, lz } = birchDims(mulberry32(seed), variant);
  const wood = new GeoBuilder(), fol = new GeoBuilder();
  const pts = [], rad = [];
  for (let i = 0; i <= 4; i++) {
    const t = i / 4;
    pts.push(new THREE.Vector3(lx * Math.pow(t, 1.7), -0.3 + (H + 0.3) * t, lz * Math.pow(t, 1.7)));
    rad.push(r0 * (1 + 0.45 * Math.exp(-t * 20)) * Math.pow(1 - 0.78 * t, 1.0) + 0.015);
  }
  farTrunk(wood, pts, rad, H, (y) => { const k = 0.80 + 0.20 * clamp(y / H, 0, 1); return [k, k, k * 0.98]; });
  const crown = [lx * 0.8, H * 0.68, lz * 0.8];
  const CR = [2.05, H * 0.28, 2.05];
  const pick = makePalette([0x54782e, 0x709234, 0x92ae40, 0xb2c458], [0.22, 0.36, 0.29, 0.13]);
  const N = 15;
  for (let i = 0; i < N; i++) {
    const yy = 1 - 2 * ((i + 0.5) / N);
    const rr = Math.sqrt(Math.max(0, 1 - yy * yy));
    const th = i * 2.39996 + rnd() * 0.3;
    const dx = Math.cos(th) * rr, dz = Math.sin(th) * rr, dy = yy;
    const sh = 0.40 + rnd() * 0.36;
    const px = crown[0] + dx * CR[0] * sh, py = crown[1] + dy * CR[1] * sh, pz = crown[2] + dz * CR[2] * sh;
    const palC = pick(rnd());
    const bright = 0.72 + 0.28 * (sh + dy * 0.5) + (rnd() - 0.5) * 0.14;
    addCard(fol, {
      x: px, y: py, z: pz, w: 1.85 + rnd() * 0.55, h: 1.55 + rnd() * 0.45,
      nx: dx + (rnd() - 0.5) * 0.6, ny: dy * 0.8 + 0.3, nz: dz + (rnd() - 0.5) * 0.6,
      roll: rnd() * TAU, tile: (rnd() * 4) | 0,
      col: tint(palC, bright),
      sway: 0.3 + 0.5 * clamp(py / H, 0, 1),
      quad: true, crown, nBlend: 0.74, bulge: 0.12, upBias: 0.14, phase: 0,
    });
  }
  return { wood, fol };
}

export function buildTreeFarGeometry(kind, variant = 0, seed = 1) {
  const rnd = mulberry32(seed + 9001);
  const r = kind === 'pine' ? buildPineFar(rnd, variant, seed) : kind === 'oak' ? buildOakFar(rnd, variant, seed) : buildBirchFar(rnd, variant, seed);
  return { wood: r.wood.build(), foliage: r.fol.build() };
}

export function buildTreeGeometry(kind, variant = 0, seed = 1) {
  const rnd = mulberry32(seed);
  const r = kind === 'pine' ? buildPine(rnd, variant) : kind === 'oak' ? buildOak(rnd, variant) : buildBirch(rnd, variant);
  return { wood: r.wood.build(), foliage: r.fol.build(), height: r.H };
}

// ④ 灌丛（路侧）：无实心多面体，约 50 张叶卡组成的半球形灌丛，单位尺寸 ≈ 半径 1.0m / 高 1.25m
export function buildBushGeometry(variant = 0, seed = 7) {
  const rnd = mulberry32(seed);
  const fol = new GeoBuilder();
  const crown = [0, 0.62, 0];
  const pick = makePalette([0x2c5023, 0x41702c, 0x5b8a36, 0x82a542], [0.26, 0.36, 0.27, 0.11]);
  const addC = (cx, cy, cz, R, nCards) => {
    for (let q = 0; q < nCards; q++) {
      const ox = (rnd() - 0.5) * R * 1.2, oy = (rnd() - 0.5) * R * 0.85, oz = (rnd() - 0.5) * R * 1.2;
      const px = cx + ox, py = Math.max(0.14, cy + oy), pz = cz + oz;
      const ex = px / 1.05, ey = (py - 0.62) / 0.75, ez = pz / 1.05;
      const depth = clamp(Math.sqrt(ex * ex + ey * ey + ez * ez), 0, 1.15);
      const palC = pick(rnd());
      const bright = (0.58 + 0.42 * depth + 0.12 * clamp(ey, -1, 1) + (rnd() - 0.5) * 0.16) * (variant ? 0.96 : 1.0);
      addCard(fol, {
        x: px, y: py, z: pz,
        w: 0.74 + rnd() * 0.42, h: 0.6 + rnd() * 0.34,
        nx: ox / R + (rnd() - 0.5) * 0.95, ny: (oy / R) * 0.7 + 0.32 + (rnd() - 0.5) * 0.9, nz: oz / R + (rnd() - 0.5) * 0.95,
        roll: (rnd() - 0.5) * 2.4,
        tile: (rnd() * 4) | 0,
        col: tint(palC, bright),
        sway: 0.2 + 0.55 * clamp(py / 1.25, 0, 1),
        crown, nBlend: 0.82, bulge: 0.17, upBias: 0.13, phase: rnd() * TAU,
      });
    }
  };
  addC(0, 1.02, 0, 0.44, 5);
  for (let i = 0; i < 8; i++) {
    const a = (i * TAU) / 8 + rnd() * 0.5 + variant * 0.4;
    const rr = 0.34 + rnd() * 0.26;
    addC(Math.cos(a) * rr, 0.52 + rnd() * 0.44, Math.sin(a) * rr, 0.42, 4);
  }
  for (let i = 0; i < 7; i++) {
    const a = rnd() * TAU, rr = 0.5 + rnd() * 0.26;
    addC(Math.cos(a) * rr, 0.22 + rnd() * 0.18, Math.sin(a) * rr, 0.36, 2 + (rnd() < 0.4 ? 1 : 0));
  }
  return fol.build();
}

// ============================================================================
// 5) 着色器补丁：风摆 + 透光（+ 可选关闭背面法线翻转）
// ============================================================================
export function patchWind(material, wind, opts = {}) {
  const sss = opts.sss ?? 0;
  const noFlip = !!opts.noFlip;
  const key = `trees-wind-v1-${sss}-${noFlip ? 1 : 0}-${opts.key || 'x'}`;
  material.onBeforeCompile = (shader) => {
    shader.uniforms.uTime = wind.uTime;
    shader.uniforms.uWindStrength = wind.strength;
    shader.uniforms.uWindDir = wind.dir;
    shader.uniforms.uSss = { value: sss };
    shader.vertexShader = shader.vertexShader
      .replace('#include <common>', `#include <common>
        attribute float aPhase;
        attribute float aSway;
        uniform float uTime;
        uniform float uWindStrength;
        uniform vec2 uWindDir;`)
      .replace('#include <begin_vertex>', `#include <begin_vertex>
        {
          float ph = aPhase;
          #ifdef USE_INSTANCING
            ph += instanceMatrix[3][0] * 0.37 + instanceMatrix[3][2] * 0.29;
          #endif
          float gust = 0.56 + 0.44 * sin(uTime * 0.42 + transformed.x * 0.035 + transformed.z * 0.028);
          float swayWave = sin(uTime * 1.12 + ph + transformed.x * 0.26 + transformed.z * 0.21);
          float flutter = sin(uTime * 3.3 + ph * 2.3 + transformed.y * 1.7 + transformed.x * 0.8);
          float amt = (swayWave * 0.62 * gust + flutter * 0.14) * aSway * uWindStrength;
          transformed.x += uWindDir.x * amt;
          transformed.z += uWindDir.y * amt;
          transformed.y -= abs(swayWave) * aSway * uWindStrength * 0.03;
        }`);

    if (!shader.fragmentShader.includes('#include <opaque_fragment>')) return;
    let fs = shader.fragmentShader;
    if (noFlip) fs = fs.replace('normal *= faceDirection;', '');
    fs = fs
      .replace('#include <common>', `#include <common>
        uniform float uSss;`)
      .replace('#include <opaque_fragment>', `
        #if NUM_DIR_LIGHTS > 0
          float backLight = max(0.0, -dot(normal, directionalLights[0].direction));
          float sssAmt = pow(backLight, 2.2) * uSss;
          outgoingLight += diffuseColor.rgb * (0.45 + 0.55 * diffuseColor.rgb) * sssAmt;
        #endif
        #include <opaque_fragment>`);
    shader.fragmentShader = fs;
  };
  material.customProgramCacheKey = () => key;
  return material;
}

// ============================================================================
// 6) 路侧灌丛资源包（给 TrackDressing 的 InstancedMesh 批次用）
// ============================================================================
export function createBushAssets() {
  const atlas = makeLeafAtlas('bush');
  const wind = {
    uTime: { value: 0 },
    strength: { value: 0.85 },
    dir: { value: new THREE.Vector2(1, 0.28).normalize() },
  };
  const material = patchWind(new THREE.MeshStandardMaterial({
    map: atlas, alphaTest: 0.34, alphaToCoverage: true, side: THREE.DoubleSide,
    vertexColors: true, roughness: 0.9, metalness: 0, envMapIntensity: 0.5,
  }), wind, { sss: 0.42, noFlip: true, key: 'bush' });
  const depthMat = patchWind(new THREE.MeshDepthMaterial({
    depthPacking: THREE.RGBADepthPacking, map: atlas, alphaTest: 0.34,
  }), wind, { key: 'bush-depth' });
  const geoA = buildBushGeometry(0, 9101);
  const geoB = buildBushGeometry(1, 9202);
  return {
    geoA, geoB, material, depthMat, wind, atlas,
    dispose() {
      geoA.dispose(); geoB.dispose();
      material.dispose(); depthMat.dispose(); atlas.dispose();
    },
  };
}
