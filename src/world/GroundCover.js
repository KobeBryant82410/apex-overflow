// ============================================================================
// GroundCover.js — 地面氛围层：实例化草簇 / 野花 / 碎石 + 失控区轮胎拖痕
// ----------------------------------------------------------------------------
// 由 Vegetation.js 的 createVegetation() 挂载（main.js 无需改动），与树共用 wind.uTime。
//   · 草簇：2×2 图集（茂密丛 / 干草扇 / 矮密丛 / 抽穗草）× 3 张交叉卡，单 InstancedMesh。
//     图集画成"中性暖白叶色"，真实颜色由逐实例色供给 → 同一批草可以染成
//     深绿(背阴湿润) ↔ 橄榄黄绿(向阳) ↔ 干草金(护栏脚/路肩被扬尘吹干)。
//   · 野花：雏菊 / 毛茛 / 罂粟 / 薰衣草 4 个 InstancedMesh，成片簇生（花丛而非均匀撒点）。
//   · 碎石：低模扁石 InstancedMesh，集中在护栏脚与裸土处，逐实例灰/黄/赭色变化。
//   · 拖痕：runoff 弯道护栏外的"冲出赛道"双胎拖痕贴地条带（draped decal）。
// 摆放规则与 Terrain.grassWeightAt() 同源：草色浓的地方才长草簇，不会草土错位。
// 性能：草 1 draw call / 花 4 / 石 1 / 拖痕 ≤12 个小 mesh；全部静态，无逐帧 CPU 开销。
// ============================================================================

import * as THREE from 'three';
import { SCATTER_EXCLUSIONS, roadside, ROAD_LEN, CORNERS } from './TrackLayout.js';
import { PATCHES } from './TrackSpec.js';

const TAU = Math.PI * 2;
const clamp = (x, a, b) => (x < a ? a : (x > b ? b : x));
const smooth = (a, b, x) => { const t = clamp((x - a) / (b - a), 0, 1); return t * t * (3 - 2 * t); };

function mulberry32(seed) {
  let s = seed >>> 0;
  return function () {
    s = (s + 0x6D2B79F5) | 0;
    let t = Math.imul(s ^ (s >>> 15), 1 | s);
    t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

function makeCanvas(w, h) {
  const c = document.createElement('canvas');
  c.width = w; c.height = h;
  return { c, ctx: c.getContext('2d') };
}
function canvasTex(c, linear = false) {
  const t = new THREE.CanvasTexture(c);
  t.colorSpace = linear ? THREE.NoColorSpace : THREE.SRGBColorSpace;
  t.anisotropy = 8;
  t.wrapS = THREE.ClampToEdgeWrapping;
  t.wrapT = THREE.ClampToEdgeWrapping;
  t.generateMipmaps = true;
  t.minFilter = THREE.LinearMipmapLinearFilter;
  t.magFilter = THREE.LinearFilter;
  return t;
}

// ---------------------------------------------------------------------------
// 1) 草簇图集（256×256，2×2 格）：中性暖白叶片 + 深根→亮尖的明度梯度
//    alpha 用硬边画笔（抗锯齿边缘半透明），透明区 RGB 预填草色防止 mip 黑边。
// ---------------------------------------------------------------------------
function drawBlade(ctx, x0, y0, tipX, tipY, ctrlX, ctrlY, wBase, bright) {
  const N = 9;
  const pts = [];
  for (let i = 0; i <= N; i++) {
    const t = i / N, mt = 1 - t;
    const x = mt * mt * x0 + 2 * mt * t * ctrlX + t * t * tipX;
    const y = mt * mt * y0 + 2 * mt * t * ctrlY + t * t * tipY;
    const dx = 2 * mt * (ctrlX - x0) + 2 * t * (tipX - ctrlX);
    const dy = 2 * mt * (ctrlY - y0) + 2 * t * (tipY - ctrlY);
    const l = Math.hypot(dx, dy) || 1;
    const nx = -dy / l, ny = dx / l;
    const w = wBase * (1 - t) * (1 - t) * 0.5 + 0.45 * (1 - t);
    pts.push([x + nx * w, y + ny * w, x - nx * w, y - ny * w]);
  }
  const g = ctx.createLinearGradient(0, y0, 0, tipY);
  const b = bright;
  g.addColorStop(0.00, `rgb(${Math.min(255, 158 * b) | 0},${Math.min(255, 152 * b) | 0},${Math.min(255, 124 * b) | 0})`);
  g.addColorStop(0.42, `rgb(${Math.min(255, 212 * b) | 0},${Math.min(255, 208 * b) | 0},${Math.min(255, 178 * b) | 0})`);
  g.addColorStop(0.82, `rgb(${Math.min(255, 244 * b) | 0},${Math.min(255, 240 * b) | 0},${Math.min(255, 212 * b) | 0})`);
  g.addColorStop(1.00, `rgb(255,${Math.min(255, 252 * b) | 0},${Math.min(255, 234 * b) | 0})`);
  ctx.fillStyle = g;
  ctx.beginPath();
  ctx.moveTo(pts[0][0], pts[0][1]);
  for (let i = 1; i <= N; i++) ctx.lineTo(pts[i][0], pts[i][1]);
  for (let i = N; i >= 0; i--) ctx.lineTo(pts[i][2], pts[i][3]);
  ctx.closePath();
  ctx.fill();
}

function makeGrassAtlas() {
  const S = 256, C = 128;
  const { c, ctx } = makeCanvas(S, S);
  ctx.fillStyle = 'rgb(150,148,124)';
  ctx.fillRect(0, 0, S, S);
  const img = ctx.getImageData(0, 0, S, S);
  for (let i = 3; i < img.data.length; i += 4) img.data[i] = 0; // 透明底 + 草色 RGB
  ctx.putImageData(img, 0, 0);
  const rnd = mulberry32(515151);

  // cell 0 (左上): 茂密丛 —— 16 片宽叶从根部向四周扇开
  {
    const ox = 0, oy = 0;
    for (let k = 0; k < 17; k++) {
      const bx = ox + 64 + (rnd() - 0.5) * 30, by = oy + 128;
      const lean = (rnd() - 0.5) * 86;
      const h = 58 + rnd() * 62;
      drawBlade(ctx, bx, by, bx + lean, oy + 128 - h, bx + lean * 0.35, oy + 128 - h * 0.62, 4.5 + rnd() * 4.5, 0.88 + rnd() * 0.18);
    }
  }
  // cell 1 (右上): 干草扇 —— 12 片细长叶大角度外倾，尖端更亮
  {
    const ox = C, oy = 0;
    for (let k = 0; k < 13; k++) {
      const bx = ox + 64 + (rnd() - 0.5) * 28, by = oy + 128;
      const lean = (rnd() - 0.5) * 104;
      const h = 84 + rnd() * 44;
      drawBlade(ctx, bx, by, bx + lean, oy + 128 - h, bx + lean * 0.3, oy + 128 - h * 0.66, 3.0 + rnd() * 3.0, 0.96 + rnd() * 0.14);
    }
  }
  // cell 2 (左下): 矮密丛 —— 24 片短叶，贴地密实
  {
    const ox = 0, oy = C;
    for (let k = 0; k < 25; k++) {
      const bx = ox + 64 + (rnd() - 0.5) * 58, by = oy + 128;
      const lean = (rnd() - 0.5) * 60;
      const h = 34 + rnd() * 44;
      drawBlade(ctx, bx, by, bx + lean, oy + 128 - h, bx + lean * 0.4, oy + 128 - h * 0.6, 4.0 + rnd() * 4.0, 0.82 + rnd() * 0.16);
    }
  }
  // cell 3 (右下): 抽穗草 —— 细茎 + 顶部羽状穗
  {
    const ox = C, oy = C;
    for (let k = 0; k < 8; k++) {
      const bx = ox + 64 + (rnd() - 0.5) * 30, by = oy + 128;
      const lean = (rnd() - 0.5) * 54;
      const h = 86 + rnd() * 34;
      const tx = bx + lean, ty = oy + 128 - h;
      drawBlade(ctx, bx, by, tx, ty, bx + lean * 0.3, oy + 128 - h * 0.66, 3.0, 0.9 + rnd() * 0.1);
      // 穗：沿茎顶 30% 叠小椭圆
      const b = 0.98 + rnd() * 0.08;
      for (let j = 0; j < 11; j++) {
        const t = j / 10;
        const px = tx - lean * 0.22 * (1 - t) + (rnd() - 0.5) * 3.5;
        const py = ty + h * 0.30 * (1 - t);
        const rr = 2.6 + 2.2 * Math.sin(t * Math.PI);
        ctx.fillStyle = `rgb(${(244 * b) | 0},${(232 * b) | 0},${(198 * b) | 0})`;
        ctx.beginPath(); ctx.ellipse(px, py, rr * 1.35, rr, (rnd() - 0.5) * 0.8, 0, TAU); ctx.fill();
      }
    }
  }
  return canvasTex(c);
}

// ---------------------------------------------------------------------------
// 2) 交叉卡草簇几何：3 张不同图集格的卡片（每张 3 行顶点带外拱），法线统一朝上
//    → 与地面接受同一套日光/阴影，不会出现"背面发黑"的纸片感。
// ---------------------------------------------------------------------------
function buildTuftGeometry(cards, rows = 3, yScale = 1) {
  const pos = [], nrm = [], uv = [], col = [], idx = [];
  let base = 0;
  for (const card of cards) {
    const cr = Math.cos(card.rot), sr = Math.sin(card.rot);
    for (let r = 0; r < rows; r++) {
      const t = r / (rows - 1);
      const y = t * card.h * yScale;
      const halfW = card.w * 0.5 * (0.66 + 0.34 * (1 - t * t));
      const bow = card.bow * Math.sin(t * Math.PI * 0.9) + card.bow * 0.6 * t * t;
      const lit = card.dim * (0.70 + 0.42 * Math.pow(t, 0.8));
      for (let s = 0; s < 2; s++) {
        const lx = (s === 0 ? -1 : 1) * halfW;
        pos.push(lx * cr + bow * sr, y, -lx * sr + bow * cr);
        nrm.push(0, 1, 0);
        uv.push(card.u0 + s * card.uW, card.v0 + t * card.vW);
        col.push(lit, lit, lit * (0.93 + 0.07 * t));
      }
    }
    for (let r = 0; r < rows - 1; r++) {
      const a = base + r * 2, b = a + 1, c = a + 2, d = a + 3;
      idx.push(a, b, c, b, d, c);
    }
    base += rows * 2;
  }
  const g = new THREE.BufferGeometry();
  g.setAttribute('position', new THREE.Float32BufferAttribute(pos, 3));
  g.setAttribute('normal', new THREE.Float32BufferAttribute(nrm, 3));
  g.setAttribute('uv', new THREE.Float32BufferAttribute(uv, 2));
  g.setAttribute('color', new THREE.Float32BufferAttribute(col, 3));
  g.setIndex(idx);
  g.computeBoundingSphere();
  return g;
}

const atlasCell = (col, row) => ({
  u0: col * 0.5 + 0.004, uW: 0.5 - 0.008,
  v0: (1 - row) * 0.5 + 0.004, vW: 0.5 - 0.008,
});

function buildGrassTuftGeometry() {
  const c = (col, row) => atlasCell(col, row);
  // 三张卡分别取：茂密丛 / 矮密丛 / 干草或抽穗（按种子轮换两种）
  return buildTuftGeometry([
    { rot: 0.0, w: 1.00, h: 0.64, bow: 0.07, dim: 1.00, ...c(0, 0) },
    { rot: 1.05, w: 0.92, h: 0.56, bow: 0.05, dim: 0.92, ...c(0, 1) },
    { rot: 2.12, w: 0.86, h: 0.60, bow: 0.06, dim: 0.96, ...c(1, 0) },
  ], 3);
}
function buildGrassTuftGeometryB() {
  const c = (col, row) => atlasCell(col, row);
  // 抽穗型：3 张卡都带穗，略高，用于草甸/路肩里点缀"高草"
  return buildTuftGeometry([
    { rot: 0.2, w: 0.90, h: 0.74, bow: 0.06, dim: 1.00, ...c(1, 1) },
    { rot: 1.25, w: 0.84, h: 0.68, bow: 0.05, dim: 0.94, ...c(0, 0) },
    { rot: 2.32, w: 0.80, h: 0.70, bow: 0.05, dim: 0.96, ...c(1, 0) },
  ], 3);
}

// 风摆：在实例空间内按 position.y 加权摆动（根部不动、梢部摆幅最大），相位取实例世界坐标。
function patchWindSway(mat, wind, { key, amp = 0.13, invH = 1.55, freq = 1.0 }) {
  mat.onBeforeCompile = (shader) => {
    shader.uniforms.uTime = wind.uTime;
    shader.uniforms.uWindStr = wind.strength;
    shader.vertexShader = shader.vertexShader
      .replace('#include <common>', `#include <common>
uniform float uTime;
uniform float uWindStr;`)
      .replace('#include <begin_vertex>', `#include <begin_vertex>
#ifdef USE_INSTANCING
  vec3 gOrg = instanceMatrix[3].xyz;
#else
  vec3 gOrg = vec3(0.0);
#endif
{
  float gBend = clamp(position.y * ${invH.toFixed(3)}, 0.0, 1.0);
  gBend *= gBend;
  float gPh = gOrg.x * 0.41 + gOrg.z * 0.33;
  float gSw = sin(uTime * ${(1.85 * freq).toFixed(3)} + gPh) * 0.62 + sin(uTime * ${(3.4 * freq).toFixed(3)} + gPh * 1.73 + 1.3) * 0.38;
  float gSw2 = sin(uTime * ${(1.45 * freq).toFixed(3)} + gPh * 1.31 + 0.7);
  // 阵风包络：沿世界 X 缓慢推进的一阵风，草甸出现"风浪"而不是原地乱抖
  float gust = 0.62 + 0.38 * sin(uTime * 0.55 - gOrg.x * 0.055 - gOrg.z * 0.04);
  float gAmp = ${amp.toFixed(3)} * uWindStr * gust * gBend;
  transformed.x += gSw * gAmp;
  transformed.z += gSw2 * gAmp * 0.55;
  transformed.y -= abs(gSw) * gAmp * 0.28;
}`);
    // 双面卡片背面默认会被翻转法线（朝下）→ 背光面发黑像纸片。这里翻回来：正反两面都按"朝上"法线受光，
    // 与地面接受同一套日光/阴影，草簇与花丛任何角度看都是通透的。
    shader.fragmentShader = shader.fragmentShader.replace('#include <normal_fragment_begin>', `#include <normal_fragment_begin>
normal *= faceDirection;`);
  };
  mat.customProgramCacheKey = () => 'ground-cover-sway2-' + key;
  return mat;
}

// ---------------------------------------------------------------------------
// 3) 野花贴图（每种 128×128 一张）：细茎 + 叶片 + 花冠
// ---------------------------------------------------------------------------
function stem(ctx, x0, y0, x1, y1, w, col) {
  ctx.strokeStyle = col;
  ctx.lineWidth = w; ctx.lineCap = 'round';
  ctx.beginPath(); ctx.moveTo(x0, y0);
  ctx.quadraticCurveTo(x0 + (x1 - x0) * 0.25, (y0 + y1) * 0.5, x1, y1);
  ctx.stroke();
}
function leaf(ctx, x0, y0, x1, y1, w, col) {
  ctx.fillStyle = col;
  ctx.beginPath();
  const mx = (x0 + x1) / 2, my = (y0 + y1) / 2;
  const dx = x1 - x0, dy = y1 - y0, l = Math.hypot(dx, dy) || 1;
  const nx = -dy / l * w, ny = dx / l * w;
  ctx.moveTo(x0, y0);
  ctx.quadraticCurveTo(mx + nx, my + ny, x1, y1);
  ctx.quadraticCurveTo(mx - nx, my - ny, x0, y0);
  ctx.fill();
}
function petals(ctx, cx, cy, n, rx, ry, rot, fill, rInner = 0.28) {
  ctx.fillStyle = fill;
  for (let i = 0; i < n; i++) {
    const a = rot + i * TAU / n;
    ctx.save();
    ctx.translate(cx, cy); ctx.rotate(a);
    ctx.beginPath();
    ctx.ellipse(rx * (1 - rInner) * 0.6 + rx * rInner * 0.4, 0, rx * 0.68, ry, 0, 0, TAU);
    ctx.fill();
    ctx.restore();
  }
}

function makeFlowerTexture(kind) {
  const S = 128;
  const { c, ctx } = makeCanvas(S, S);
  ctx.fillStyle = 'rgb(92,116,58)';
  ctx.fillRect(0, 0, S, S);
  const img = ctx.getImageData(0, 0, S, S);
  for (let i = 3; i < img.data.length; i += 4) img.data[i] = 0;
  ctx.putImageData(img, 0, 0);
  const rnd = mulberry32(kind === 'daisy' ? 11 : kind === 'buttercup' ? 23 : kind === 'poppy' ? 37 : 53);
  const stemCol = 'rgb(64,104,42)', leafCol = 'rgb(74,116,46)';

  if (kind === 'daisy') {
    // 3 朵白雏菊
    for (const [fx, fy, r] of [[42, 44, 17], [84, 34, 19], [66, 68, 15]]) {
      stem(ctx, 64 + (rnd() - 0.5) * 14, 128, fx, fy + 4, 3.2, stemCol);
      leaf(ctx, fx * 0.5 + 32, 98 + rnd() * 8, fx * 0.5 + 14, 82 + rnd() * 8, 4.5, leafCol);
      petals(ctx, fx, fy, 11, r, r * 0.36, rnd() * TAU, 'rgb(250,248,238)');
      ctx.fillStyle = 'rgb(240,196,48)';
      ctx.beginPath(); ctx.arc(fx, fy, r * 0.36, 0, TAU); ctx.fill();
      ctx.fillStyle = 'rgb(208,150,30)';
      ctx.beginPath(); ctx.arc(fx, fy, r * 0.2, 0, TAU); ctx.fill();
    }
  } else if (kind === 'buttercup') {
    // 6 朵小黄花
    for (let k = 0; k < 6; k++) {
      const fx = 22 + rnd() * 84, fy = 24 + rnd() * 56, r = 10 + rnd() * 4;
      stem(ctx, 58 + rnd() * 14, 128, fx, fy + 2, 2.4, stemCol);
      petals(ctx, fx, fy, 5, r, r * 0.62, rnd() * TAU, 'rgb(255,214,44)', 0.12);
      ctx.fillStyle = 'rgb(226,140,20)';
      ctx.beginPath(); ctx.arc(fx, fy, r * 0.26, 0, TAU); ctx.fill();
    }
  } else if (kind === 'poppy') {
    // 2 朵大红花
    for (const [fx, fy, r] of [[44, 40, 24], [86, 58, 20]]) {
      stem(ctx, 64 + (rnd() - 0.5) * 16, 128, fx, fy + 6, 3.4, stemCol);
      leaf(ctx, 62, 104, 44, 88, 5, leafCol);
      leaf(ctx, 70, 112, 90, 96, 5, leafCol);
      petals(ctx, fx, fy, 5, r, r * 0.86, rnd() * TAU, 'rgb(238,72,40)', 0.1);
      petals(ctx, fx, fy, 4, r * 0.62, r * 0.55, rnd() * TAU, 'rgb(250,108,52)', 0.1);
      ctx.fillStyle = 'rgb(38,24,20)';
      ctx.beginPath(); ctx.arc(fx, fy, r * 0.24, 0, TAU); ctx.fill();
    }
  } else {
    // 薰衣草：5 支紫色花穗
    for (let k = 0; k < 5; k++) {
      const bx = 26 + k * 19 + (rnd() - 0.5) * 8, ty = 18 + rnd() * 26, tx = bx + (rnd() - 0.5) * 18;
      stem(ctx, bx, 128, tx, ty + 30, 2.2, stemCol);
      for (let j = 0; j < 12; j++) {
        const t = j / 11;
        const px = tx + (bx - tx) * 0.28 * (1 - t) + (rnd() - 0.5) * 4;
        const py = ty + 34 * (1 - t);
        const rr = 3.2 + 2.4 * Math.sin(t * Math.PI);
        ctx.fillStyle = j % 3 === 0 ? 'rgb(186,142,240)' : 'rgb(140,104,220)';
        ctx.beginPath(); ctx.ellipse(px, py, rr * 1.15, rr, (rnd() - 0.5) * 0.7, 0, TAU); ctx.fill();
      }
    }
  }
  return canvasTex(c);
}

// ---------------------------------------------------------------------------
// 4) 碎石几何：低模扁石（顶点按位置哈希扰动 → 共点同移，不裂面）
// ---------------------------------------------------------------------------
function buildPebbleGeometry() {
  const g = new THREE.IcosahedronGeometry(1, 0);
  const p = g.attributes.position;
  for (let i = 0; i < p.count; i++) {
    const x = p.getX(i), y = p.getY(i), z = p.getZ(i);
    const n = 0.82 + 0.22 * Math.sin(x * 4.1 + y * 3.3 + z * 5.7) + 0.10 * Math.sin(x * 9.3 - z * 7.1);
    p.setXYZ(i, x * n, y * n * 0.56, z * n);
  }
  p.needsUpdate = true;
  g.computeVertexNormals();
  return g;
}

// ---------------------------------------------------------------------------
// 5) 失控区拖痕贴图（64×256，v 沿拖痕方向循环）：深褐胎印 + 花纹断续 + 两侧羽化
// ---------------------------------------------------------------------------
function makeTrailTexture() {
  const W = 64, H = 256;
  const { c, ctx } = makeCanvas(W, H);
  const img = ctx.createImageData(W, H);
  const rnd = mulberry32(80808);
  for (let y = 0; y < H; y++) {
    for (let x = 0; x < W; x++) {
      const u = (x + 0.5) / W, v = y / H;
      const edge = smooth(0.0, 0.22, u) * (1 - smooth(0.78, 1.0, u));
      // 纵向花纹块（横向胎纹沟）+ 低频断墨
      const tread = 0.62 + 0.38 * Math.sin(v * TAU * 22) * (0.55 + 0.45 * Math.sin(v * TAU * 2 + 0.7));
      const brk = 0.55 + 0.45 * Math.sin(v * TAU * 3 + 1.1) * Math.sin(v * TAU * 5 + 0.3);
      let a = edge * (0.62 + 0.26 * tread) * (0.72 + 0.28 * brk);
      // 中央胎肩略浅（胎纹沟）
      a *= 0.72 + 0.28 * Math.abs(u - 0.5) * 2;
      a = clamp(a, 0, 1);
      const speck = rnd();
      const r = 44 + speck * 26, g = 34 + speck * 20, b = 24 + speck * 14;
      const i = (y * W + x) * 4;
      img.data[i] = r; img.data[i + 1] = g; img.data[i + 2] = b; img.data[i + 3] = (a * 255) | 0;
    }
  }
  ctx.putImageData(img, 0, 0);
  const t = canvasTex(c);
  t.wrapT = THREE.RepeatWrapping;
  return t;
}

// ============================================================================
// 主工厂
// ============================================================================
// 同一块地形只建一份地被：main.js 与 Vegetation.js 都会调用 createGroundCover，
// 第二次调用直接复用第一次的实例（否则草簇/野花/拖痕会被铺两遍，且 main.js 那份没有风摆）。
const _coverByTerrain = new WeakMap();

export function createGroundCover(terrain, opts = {}) {
  const existing = terrain && _coverByTerrain.get(terrain);
  if (existing) return existing;
  const seed = opts.seed ?? 90210;
  const wind = opts.wind || { uTime: { value: 0 }, strength: { value: 1 } };
  const rnd = mulberry32(seed);
  const group = new THREE.Group();
  group.name = 'GroundCover';

  const grassTotal = clamp(Math.round(opts.grass ?? 13500), 0, 40000);
  const flowerTotal = clamp(Math.round(opts.flowers ?? 820), 0, 4000);
  const pebbleTotal = clamp(Math.round(opts.pebbles ?? 1300), 0, 6000);

  const dummy = new THREE.Object3D();
  const col = new THREE.Color();
  const gw = terrain.grassWeightAt ? (x, z) => terrain.grassWeightAt(x, z) : () => 0.6;

  const inPatch = (x, z, pad) => {
    for (const p of PATCHES) {
      const rr = (p.type === 'gravel' ? p.r * 0.9 : p.r) + pad;
      const dx = x - p.x, dz = z - p.z;
      if (dx * dx + dz * dz < rr * rr) return true;
    }
    return false;
  };
  const inExclusion = (x, z, k = 1) => {
    for (const ex of SCATTER_EXCLUSIONS) {
      const rr = ex.r * k;
      const dx = x - ex.x, dz = z - ex.z;
      if (dx * dx + dz * dz < rr * rr) return true;
    }
    return false;
  };
  const slopeAt = (x, z) => Math.hypot(
    terrain.heightOnMesh(x + 0.8, z) - terrain.heightOnMesh(x - 0.8, z),
    terrain.heightOnMesh(x, z + 0.8) - terrain.heightOnMesh(x, z - 0.8)
  ) / 1.6;

  // -------------------------------------------------------------- 草簇实例
  // 先在"草丛簇心"上撒点（成丛成片），再在簇心周围 0.35~1.5m 内放 3~6 株草簇。
  const tuftsA = [], tuftsB = [];
  {
    const clumps = Math.ceil(grassTotal / 4.6);
    let made = 0, guard = 0;
    while (made < clumps && guard++ < clumps * 24) {
      const s = rnd() * ROAD_LEN;
      const side = rnd() < 0.5 ? -1 : 1;
      // 越靠近护栏越密：pow 1.75 把 60% 的簇压在护栏外 0~7m 的路肩草带
      const extra = 0.75 + Math.pow(rnd(), 1.75) * 40;
      const p = roadside(s, side, extra);
      const cx = p.x + (rnd() - 0.5) * 2.6, cz = p.z + (rnd() - 0.5) * 2.6;
      if (Math.abs(cx) > 163 || Math.abs(cz) > 163) continue;
      const rd = terrain.routeDistance(cx, cz);
      if (rd < 12.45 || rd > 56) continue;
      if (inPatch(cx, cz, 0.8) || inExclusion(cx, cz, 0.96)) continue;
      if (slopeAt(cx, cz) > 0.66) continue;
      const g = gw(cx, cz);
      // 路肩草带（rd<19）：干草也长，几乎必收；远处草甸：草权重越高越可能长
      const verge = 1 - smooth(12.4, 18.5, rd);
      const accept = verge > 0.05 ? (0.62 + 0.38 * verge) * (0.72 + 0.28 * g + 0.25 * verge) : 0.12 + 0.88 * g;
      if (rnd() > accept) continue;
      const n = 3 + Math.floor(rnd() * 4);
      const clusterR = 0.45 + rnd() * 1.15;
      const hue = rnd();                     // 簇内统一的色相倾向
      const seeded = rnd() < 0.16;           // 16% 的簇是抽穗高草
      for (let k = 0; k < n; k++) {
        const a = rnd() * TAU, rr = Math.sqrt(rnd()) * clusterR;
        const x = cx + Math.cos(a) * rr, z = cz + Math.sin(a) * rr;
        if (Math.abs(x) > 163 || Math.abs(z) > 163) continue;
        const rdx = terrain.routeDistance(x, z);
        if (rdx < 12.4) continue;
        if (inPatch(x, z, 0.4) || inExclusion(x, z, 0.95)) continue;
        const y = terrain.heightOnMesh(x, z);
        const sc = (0.88 + rnd() * 0.80) * (0.88 + 0.32 * smooth(12.4, 30, rdx));
        const t = {
          x, y: y - 0.025, z, rot: rnd() * TAU,
          sx: sc * (0.9 + rnd() * 0.3), sy: sc * (0.85 + rnd() * 0.45), sz: sc * (0.9 + rnd() * 0.3),
          rd: rdx, g, hue, dry: clamp(1 - g, 0, 1), rnd: rnd(),
        };
        (seeded && rnd() < 0.6 ? tuftsB : tuftsA).push(t);
      }
      made++;
    }
  }

  // 逐实例配色：根色偏绿/干草金，色相由草地权重 + 路肩距离 + 聚类 hue 共同决定
  function tuftColor(t, out) {
    const verge = 1 - smooth(12.6, 20.5, t.rd);                 // 护栏脚下更干枯
    const patch = rnd();                                        // 逐株抖动
    const dry = clamp(t.dry * 0.55 + verge * 0.72 + (t.hue - 0.5) * 0.35 + (patch - 0.5) * 0.22, 0, 1);
    // 深绿(背阴湿润) → 鲜绿 → 橄榄黄绿 → 干草金
    const lush = [0.125, 0.325, 0.072], fresh = [0.225, 0.445, 0.105], olive = [0.400, 0.500, 0.140], straw = [0.720, 0.580, 0.245], pale = [0.860, 0.730, 0.385];
    let a, b, k;
    if (dry < 0.35) { a = lush; b = fresh; k = dry / 0.35; }
    else if (dry < 0.62) { a = fresh; b = olive; k = (dry - 0.35) / 0.27; }
    else if (dry < 0.86) { a = olive; b = straw; k = (dry - 0.62) / 0.24; }
    else { a = straw; b = pale; k = (dry - 0.86) / 0.14; }
    const br = 0.82 + patch * 0.42;
    out.setRGB(
      (a[0] + (b[0] - a[0]) * k) * br * (0.94 + rnd() * 0.12),
      (a[1] + (b[1] - a[1]) * k) * br,
      (a[2] + (b[2] - a[2]) * k) * br * (0.90 + rnd() * 0.2)
    );
    return out;
  }

  const grassAtlas = makeGrassAtlas();
  const meshes = [];
  let grassA = null, grassB = null;
  {
    const mkGrass = (geoVariant, list, key) => {
      const mat = patchWindSway(new THREE.MeshLambertMaterial({
        map: grassAtlas, alphaTest: 0.30, alphaToCoverage: true, side: THREE.DoubleSide, vertexColors: true,
      }), wind, { key, amp: 0.15, invH: 1.45 });
      const m = new THREE.InstancedMesh(geoVariant, mat, Math.max(1, list.length));
      m.name = 'GC_Grass' + key;
      m.castShadow = false;
      m.receiveShadow = true;
      m.frustumCulled = false;
      return m;
    };
    grassA = mkGrass(buildGrassTuftGeometry(), tuftsA, 'A');
    grassB = mkGrass(buildGrassTuftGeometryB(), tuftsB, 'B');
    for (const [m, list] of [[grassA, tuftsA], [grassB, tuftsB]]) {
      for (let i = 0; i < list.length; i++) {
        const t = list[i];
        dummy.position.set(t.x, t.y, t.z);
        dummy.rotation.set((rnd() - 0.5) * 0.12, t.rot, (rnd() - 0.5) * 0.12);
        dummy.scale.set(t.sx, t.sy, t.sz);
        dummy.updateMatrix();
        m.setMatrixAt(i, dummy.matrix);
        m.setColorAt(i, tuftColor(t, col));
      }
      m.count = list.length;
      m.instanceMatrix.needsUpdate = true;
      if (m.instanceColor) m.instanceColor.needsUpdate = true;
      m.userData.maxCount = list.length;
      group.add(m);
      meshes.push(m);
    }
  }

  // -------------------------------------------------------------- 野花
  const flowerDefs = [
    { kind: 'daisy',     weight: 0.34, size: [0.62, 0.95] },
    { kind: 'buttercup', weight: 0.30, size: [0.56, 0.86] },
    { kind: 'poppy',     weight: 0.20, size: [0.64, 1.00] },
    { kind: 'lavender',  weight: 0.16, size: [0.60, 0.90] },
  ];
  const flowerLists = flowerDefs.map(() => []);
  {
    const clusters = Math.max(1, Math.round(flowerTotal / 7.5));
    let made = 0, guard = 0;
    while (made < clusters && guard++ < clusters * 30) {
      const s = rnd() * ROAD_LEN;
      const side = rnd() < 0.5 ? -1 : 1;
      const extra = 1.2 + Math.pow(rnd(), 1.3) * 26;
      const p = roadside(s, side, extra);
      const cx = p.x + (rnd() - 0.5) * 4, cz = p.z + (rnd() - 0.5) * 4;
      if (Math.abs(cx) > 162 || Math.abs(cz) > 162) continue;
      const rd = terrain.routeDistance(cx, cz);
      if (rd < 13.0 || rd > 46) continue;
      if (inPatch(cx, cz, 1.0) || inExclusion(cx, cz, 1.02)) continue;
      if (slopeAt(cx, cz) > 0.5) continue;
      const g = gw(cx, cz);
      if (rnd() > (0.12 + 0.88 * g) * (0.55 + 0.45 * (1 - smooth(13, 22, rd)))) continue;
      // 选一个花种：整簇同种（真实野花是成片开的）
      let r = rnd(), sp = 0;
      for (let i = 0; i < flowerDefs.length; i++) { r -= flowerDefs[i].weight; if (r <= 0) { sp = i; break; } }
      const n = 4 + Math.floor(rnd() * 6);
      const R = 0.6 + rnd() * 1.9;
      for (let k = 0; k < n; k++) {
        const a = rnd() * TAU, rr = Math.sqrt(rnd()) * R;
        const x = cx + Math.cos(a) * rr, z = cz + Math.sin(a) * rr;
        if (Math.abs(x) > 163 || Math.abs(z) > 163) continue;
        if (terrain.routeDistance(x, z) < 12.9) continue;
        if (inPatch(x, z, 0.5)) continue;
        const y = terrain.heightOnMesh(x, z);
        const sc = flowerDefs[sp].size[0] + rnd() * (flowerDefs[sp].size[1] - flowerDefs[sp].size[0]);
        flowerLists[sp].push({ x, y: y - 0.015, z, rot: rnd() * TAU, s: sc, tint: 0.86 + rnd() * 0.28, warm: rnd() });
      }
      made++;
    }
  }
  for (let sp = 0; sp < flowerDefs.length; sp++) {
    const tex = makeFlowerTexture(flowerDefs[sp].kind);
    const geo = buildTuftGeometry([
      { rot: 0.0, w: 1.0, h: 1.0, bow: 0.06, dim: 1.0, u0: 0.01, uW: 0.98, v0: 0.01, vW: 0.98 },
      { rot: 1.57, w: 0.94, h: 0.94, bow: 0.05, dim: 0.95, u0: 0.01, uW: 0.98, v0: 0.01, vW: 0.98 },
    ], 3);
    const mat = patchWindSway(new THREE.MeshLambertMaterial({
      map: tex, alphaTest: 0.30, alphaToCoverage: true, side: THREE.DoubleSide, vertexColors: true,
    }), wind, { key: 'flower-' + flowerDefs[sp].kind, amp: 0.085, invH: 1.0, freq: 1.15 });
    const list = flowerLists[sp];
    const m = new THREE.InstancedMesh(geo, mat, Math.max(1, list.length));
    m.name = 'GC_Flowers_' + flowerDefs[sp].kind;
    m.castShadow = false;
    m.receiveShadow = true;
    m.frustumCulled = false;
    for (let i = 0; i < list.length; i++) {
      const f = list[i];
      dummy.position.set(f.x, f.y, f.z);
      dummy.rotation.set(0, f.rot, (rnd() - 0.5) * 0.14);
      dummy.scale.set(f.s, f.s, f.s);
      dummy.updateMatrix();
      m.setMatrixAt(i, dummy.matrix);
      col.setRGB(f.tint, f.tint * (0.95 + f.warm * 0.07), f.tint * (0.9 + f.warm * 0.08));
      m.setColorAt(i, col);
    }
    m.count = list.length;
    m.instanceMatrix.needsUpdate = true;
    if (m.instanceColor) m.instanceColor.needsUpdate = true;
    m.userData.maxCount = list.length;
    group.add(m);
    meshes.push(m);
  }

  // -------------------------------------------------------------- 碎石
  let pebbleMesh = null;
  {
    const geo = buildPebbleGeometry();
    const mat = new THREE.MeshLambertMaterial({ flatShading: true });
    pebbleMesh = new THREE.InstancedMesh(geo, mat, Math.max(1, pebbleTotal));
    pebbleMesh.name = 'GC_Pebbles';
    pebbleMesh.castShadow = false;
    pebbleMesh.receiveShadow = true;
    pebbleMesh.frustumCulled = false;
    let k = 0, tries = 0;
    while (k < pebbleTotal && tries++ < pebbleTotal * 30) {
      let x, z;
      if (rnd() < 0.55) {
        // 护栏脚 / 路肩：沿路撒
        const s = rnd() * ROAD_LEN, side = rnd() < 0.5 ? -1 : 1;
        const p = roadside(s, side, 0.55 + Math.pow(rnd(), 1.6) * 9);
        x = p.x + (rnd() - 0.5) * 1.2; z = p.z + (rnd() - 0.5) * 1.2;
        if (terrain.routeDistance(x, z) < 12.35) continue;
      } else {
        x = (rnd() - 0.5) * 322; z = (rnd() - 0.5) * 322;
        const rd = terrain.routeDistance(x, z);
        if (rd < 13 || rd > 70) continue;
      }
      if (Math.abs(x) > 164 || Math.abs(z) > 164) continue;
      const type = terrain.surfaceAt(x, z).type;
      if (type === 'mud') continue;
      if (inPatch(x, z, 0.3) || inExclusion(x, z, 0.9)) continue;
      if (slopeAt(x, z) > 0.8) continue;
      const s = 0.055 + Math.pow(rnd(), 2.1) * 0.24;
      const y = terrain.heightOnMesh(x, z);
      dummy.position.set(x, y + s * 0.22, z);
      dummy.rotation.set((rnd() - 0.5) * 0.5, rnd() * TAU, (rnd() - 0.5) * 0.5);
      dummy.scale.set(s * (0.8 + rnd() * 0.5), s * (0.75 + rnd() * 0.5), s * (0.8 + rnd() * 0.5));
      dummy.updateMatrix();
      pebbleMesh.setMatrixAt(k, dummy.matrix);
      // 石色：冷灰 / 暖砂 / 赭红 三系 + 明度抖动
      const pick = rnd(), br = 0.62 + rnd() * 0.62;
      if (pick < 0.45) col.setRGB(0.30 * br, 0.30 * br, 0.31 * br);
      else if (pick < 0.82) col.setRGB(0.38 * br, 0.33 * br, 0.25 * br);
      else col.setRGB(0.37 * br, 0.26 * br, 0.19 * br);
      pebbleMesh.setColorAt(k, col);
      k++;
    }
    pebbleMesh.count = k;
    pebbleMesh.instanceMatrix.needsUpdate = true;
    if (pebbleMesh.instanceColor) pebbleMesh.instanceColor.needsUpdate = true;
    pebbleMesh.userData.maxCount = k;
    group.add(pebbleMesh);
  }

  // -------------------------------------------------------------- 失控区轮胎拖痕
  const trails = [];
  let trailVerts = 0;
  {
    let trailTex = null, trailMat = null;
    for (const c of CORNERS) {
      if (c.role !== 'runoff') continue;
      const bx = c.outerBis.x, bz = c.outerBis.z;
      const px = -bz, pz = bx;                             // 切向（沿护栏方向）
      const baseX = c.outerRailVertex.x + bx * 1.9, baseZ = c.outerRailVertex.z + bz * 1.9;
      if (Math.abs(baseX) > 150 || Math.abs(baseZ) > 150) continue;
      // 每组拖痕：2 条平行胎印（车直线冲出），3 成概率再加一组"甩尾"分叉胎印
      const sets = [{ lat0: -0.86, lat1: 0.86, bend: (rnd() - 0.5) * 0.6, len: 15 + rnd() * 8, ph: rnd() * 6.28 }];
      if (rnd() < 0.7) {
        const sgn = rnd() < 0.5 ? -1 : 1;
        sets.push({ lat0: sgn * 0.6, lat1: sgn * 2.3, bend: sgn * (0.9 + rnd() * 0.7), len: 10 + rnd() * 8, ph: rnd() * 6.28, start: 0.12 + rnd() * 0.12 });
      }
      const pos = [], uv = [], idx = [];
      let vBase = 0;
      const SEG = 26;
      for (const st of sets) {
        const start = st.start || 0;
        for (const latOff of [st.lat0, st.lat1]) {
          for (let i = 0; i <= SEG; i++) {
            const t = i / SEG;
            const tt = start + t * (1 - start);
            const dist = tt * st.len;
            // 沿外法线冲出 + 向外弯的轨迹（甩尾弧线）
            const lat = latOff * (1 + tt * 0.25) + st.bend * tt * tt * 2.6 + Math.sin(tt * 4.4 + st.ph) * 0.24 * tt;
            const cx = baseX + bx * dist + px * lat, cz = baseZ + bz * dist + pz * lat;
            const dx = bx + px * (st.bend * tt * 5.2), dz = bz + pz * (st.bend * tt * 5.2);
            const dl = Math.hypot(dx, dz) || 1;
            const nx = -dz / dl, nz = dx / dl;
            // 胎印宽度：随冲出距离略变宽，末端收窄淡出（被尘土覆盖）
            const halfW = (0.18 + tt * 0.08) * (0.82 + 0.3 * Math.sin(tt * 3.1 + st.ph)) * (1 - smooth(0.80, 1.0, tt) * 0.85);
            pos.push(cx - nx * halfW, terrain.heightOnMesh(cx - nx * halfW, cz - nz * halfW) + 0.022, cz - nz * halfW);
            pos.push(cx + nx * halfW, terrain.heightOnMesh(cx + nx * halfW, cz + nz * halfW) + 0.022, cz + nz * halfW);
            uv.push(0, dist / 2.6);
            uv.push(1, dist / 2.6);
            // 只在 i < SEG 时连到下一段（i == SEG 时没有下一行顶点，越界索引会渲染出巨大的垃圾三角面）
            if (i < SEG) idx.push(vBase + i * 2, vBase + i * 2 + 1, vBase + i * 2 + 2, vBase + i * 2 + 1, vBase + i * 2 + 3, vBase + i * 2 + 2);
          }
          vBase += (SEG + 1) * 2;
        }
      }
      if (vBase === 0) continue;
      if (!trailTex) trailTex = makeTrailTexture();
      const geo = new THREE.BufferGeometry();
      geo.setAttribute('position', new THREE.Float32BufferAttribute(pos, 3));
      geo.setAttribute('uv', new THREE.Float32BufferAttribute(uv, 2));
      geo.setIndex(idx);
      geo.computeVertexNormals();
      if (!trailMat) {
        trailMat = new THREE.MeshLambertMaterial({
          map: trailTex, transparent: true, opacity: 0.9, depthWrite: false, side: THREE.DoubleSide,
          color: 0xffffff, polygonOffset: true, polygonOffsetFactor: -1, polygonOffsetUnits: -1,
        });
      }
      const m = new THREE.Mesh(geo, trailMat);
      m.name = 'GC_Trail_' + c.id;
      m.renderOrder = 1;
      m.receiveShadow = true;
      m.frustumCulled = false;
      group.add(m);
      trails.push(m, geo);
      trailVerts += pos.length / 3;
    }
  }

  const counts = {
    grass: tuftsA.length + tuftsB.length,
    flowers: flowerLists.reduce((s, l) => s + l.length, 0),
    pebbles: pebbleMesh.count,
    trails: trails.length / 2,
    trailVerts,
  };

  const api = {
    group,
    counts,
    update() { /* 风摆由共享 uTime 驱动，无需逐帧 CPU 工作 */ },
    setDensity(n) {
      if (!Number.isFinite(n)) return;
      const k = clamp(n, 0, 1);
      for (const m of meshes) m.count = Math.round((m.userData.maxCount || 0) * k);
      pebbleMesh.count = Math.round((pebbleMesh.userData.maxCount || 0) * k);
    },
    dispose() {
      if (terrain) _coverByTerrain.delete(terrain);
      if (group.parent) group.parent.remove(group);
      const geos = new Set(), mats = new Set(), texs = new Set([grassAtlas]);
      for (const m of meshes) { geos.add(m.geometry); mats.add(m.material); if (m.material.map) texs.add(m.material.map); }
      geos.add(pebbleMesh.geometry); mats.add(pebbleMesh.material);
      for (const t of trails) { geos.add(t.geometry); mats.add(t.material); if (t.material.map) texs.add(t.material.map); }
      for (const g of geos) g.dispose();
      for (const m of mats) m.dispose();
      for (const t of texs) t.dispose();
      group.clear();
    },
  };
  if (terrain) _coverByTerrain.set(terrain, api);
  return api;
}

export default createGroundCover;
