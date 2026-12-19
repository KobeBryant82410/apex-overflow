// ============================================================================
// TerrainMaterial.js — 程序化高质量地表 + 三材质公路（零外部资源）
// ----------------------------------------------------------------------------
// 公共导出（保持兼容）：
//   createTerrainMaterials() → { groundMaterial, roadDecalMaterial, update(dt) }
//   createRoadRibbon(route, width, opts) → THREE.Mesh（三材质混铺 ribbon）
//
// 路面系统：
//   · 沥青 / 沙石 / 泥巴各一套独立 1024² 程序化 PBR 贴图（albedo + normal + rough），
//     仅沿 V 平铺（V = 沿路 8m 周期，U = 横向全宽），避免横向明显镜像。
//   · ribbon 逐行写入 aSurfaceW(vec3) 顶点权重（surfaceBands 弧长带 + 2.8m 过渡带），
//     片元着色器对三套 albedo / normal / roughness 按权重混合，并叠加世界空间
//     大尺度磨损与微细骨料层（mip 远处自动中性）。
//   · 中心线严格沿用 centripetal Catmull-Rom(0.5) + arcLengthDivisions=2400，
//     与 RailLayout.js 同源，保证护栏不侵入路面。
//
// 地表保留：三平面映射 + Whiteout 法线混合（Ben Golus）+ iq textureGrad 去重复。
//   参考开源方法：
//   1) Ben Golus, "Normal Mapping for a Triplanar Shader" (2017) /
//      bgolus/Normal-Mapping-for-a-Triplanar-Shader：pow(abs(N),4) 权重、
//      axisSign 背面 UV 翻转、Whiteout 法线混合。
//   2) Inigo Quilez, "Texture Repetition" (2015)：每格随机偏移 + 四邻域混合 +
//      textureGrad 显式梯度防 mip 撕裂。
//   3) Three.js MeshStandardMaterial onBeforeCompile 注入（r180）：
//      map_fragment / roughnessmap_fragment / normal_fragment_maps。
//
// 本文件顶部不访问 document：Node 端可安全 import 做静态检查，贴图只在函数调用时生成。
// ============================================================================

import * as THREE from 'three';
import { ROUTE, heightAt, routeHalfWidth, PATCHES, HALF, ACTIVE_TRACK } from './TrackSpec.js';
import {
  ROAD_SURFACES,
  DEFAULT_SURFACE_BLEND,
  surfaceWeightsAtS,
} from './RoadSurfaces.js';

// ---------------------------------------------------------------------------
// 通用工具（与 Terrain.js 同源的确定性噪声，保证跨模块视觉语言一致）
// ---------------------------------------------------------------------------
function clamp01(t) { return t < 0 ? 0 : t > 1 ? 1 : t; }
function smoothstep(a, b, x) { const t = clamp01((x - a) / (b - a)); return t * t * (3 - 2 * t); }
function clamp255(v) { return v < 0 ? 0 : v > 255 ? 255 : v | 0; }
function clampNum(v, lo, hi) { return v < lo ? lo : v > hi ? hi : v; }

function canvas2d(w, h) {
  const c = document.createElement('canvas');
  c.width = w; c.height = h;
  return { c, ctx: c.getContext('2d', { willReadFrequently: true }) };
}
function texFrom(canvas, repeatS, repeatT, linear = false) {
  const t = new THREE.CanvasTexture(canvas);
  t.colorSpace = linear ? THREE.NoColorSpace : THREE.SRGBColorSpace;
  t.anisotropy = 16;
  t.wrapS = repeatS ? THREE.RepeatWrapping : THREE.ClampToEdgeWrapping;
  t.wrapT = repeatT ? THREE.RepeatWrapping : THREE.ClampToEdgeWrapping;
  t.generateMipmaps = true;
  t.minFilter = THREE.LinearMipmapLinearFilter;
  t.magFilter = THREE.LinearFilter;
  return t;
}
function mulberry32(seed) {
  return function () {
    seed |= 0; seed = (seed + 0x6D2B79F5) | 0;
    let t = Math.imul(seed ^ (seed >>> 15), 1 | seed);
    t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}
// 可平铺整数格点噪声：P 为一个贴图周期内的格数，wrap 保证首尾无缝。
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

// 由高度数组生成切线空间法线贴图（中心差分 + V 环绕，线性色彩空间）
function normalFromHeight(H, W, Ht, strength, wrapU) {
  const { c, ctx } = canvas2d(W, Ht);
  const img = ctx.createImageData(W, Ht);
  for (let py = 0; py < Ht; py++) {
    const yu = (py - 1 + Ht) % Ht, yd = (py + 1) % Ht;
    for (let px = 0; px < W; px++) {
      const xl = wrapU ? (px - 1 + W) % W : Math.max(0, px - 1);
      const xr = wrapU ? (px + 1) % W : Math.min(W - 1, px + 1);
      const dhx = (H[py * W + xr] - H[py * W + xl]) * strength;
      const dhy = (H[yd * W + px] - H[yu * W + px]) * strength;
      const nx = -dhx, ny = -dhy, nz = 1;
      const inv = 1 / Math.hypot(nx, ny, nz);
      const i = (py * W + px) * 4;
      img.data[i] = clamp255((nx * inv * 0.5 + 0.5) * 255);
      img.data[i + 1] = clamp255((ny * inv * 0.5 + 0.5) * 255);
      img.data[i + 2] = clamp255((nz * inv * 0.5 + 0.5) * 255);
      img.data[i + 3] = 255;
    }
  }
  ctx.putImageData(img, 0, 0);
  return c;
}

// 预计算随机格点 + smoothstep 双线性采样：与 tnoise 同分布，但省去逐次哈希。
function makeLattice(P, seed) {
  const r = mulberry32(seed); const a = new Float32Array(P * P);
  for (let i = 0; i < P * P; i++) a[i] = r();
  return a;
}
function lat(L, P, x, y) {
  const xi = Math.floor(x), yi = Math.floor(y); const xf = x - xi, yf = y - yi;
  const u = xf * xf * (3 - 2 * xf), v = yf * yf * (3 - 2 * yf);
  let x0 = xi % P; if (x0 < 0) x0 += P; const x1 = x0 + 1 === P ? 0 : x0 + 1;
  let y0 = yi % P; if (y0 < 0) y0 += P; const y1 = y0 + 1 === P ? 0 : y0 + 1;
  const r0 = y0 * P, r1 = y1 * P;
  const a = L[r0 + x0], b = L[r0 + x1], c = L[r1 + x0], d = L[r1 + x1];
  return (a + (b - a) * u) * (1 - v) + (c + (d - c) * u) * v;
}
function smoothPulse(d, sigma) { return Math.exp(-(d * d) / (sigma * sigma)); }
// 贴图边界回绕偏移：仅在图形贴近边界时补画镜像副本。
function wrapOffsets(pos, pad, size) {
  const out = [0];
  if (pos < pad) out.push(size);
  else if (pos > size - pad) out.push(-size);
  return out;
}

// ---------------------------------------------------------------------------
// 1) 地表：256px 可平铺细节贴图（土壤颗粒 / 碎石 / 细草屑）
//    同时产出 albedo（乘到顶点色上）与 tangent-space normal（三平面 Whiteout）。
// ---------------------------------------------------------------------------
function makeGroundDetailTextures() {
  const S = 256;
  const { c, ctx } = canvas2d(S, S);
  const img = ctx.createImageData(S, S);
  const H = new Float32Array(S * S);
  const rnd = mulberry32(20261219);
  for (let py = 0; py < S; py++) {
    for (let px = 0; px < S; px++) {
      const nx = px / S, ny = py / S;
      const n = 0.46 * tnoise(nx * 6, ny * 6, 6, 11)
              + 0.32 * tnoise(nx * 18, ny * 18, 18, 23)
              + 0.22 * tnoise(nx * 54, ny * 54, 54, 37);
      H[py * S + px] = n;
      const g = clamp255(n * 255 * 0.92 + rnd() * 20);
      const i = (py * S + px) * 4;
      img.data[i] = g; img.data[i + 1] = clamp255(g * 0.98); img.data[i + 2] = clamp255(g * 0.93); img.data[i + 3] = 255;
    }
  }
  ctx.putImageData(img, 0, 0);
  for (let k = 0; k < 1100; k++) {
    const x = rnd() * S, y = rnd() * S, r = 0.5 + rnd() * 2.3;
    const bright = rnd() > 0.48;
    const v = bright ? 205 + rnd() * 50 : 42 + rnd() * 48;
    ctx.fillStyle = `rgba(${v | 0},${(v * 0.96) | 0},${(v * 0.88) | 0},${(0.22 + rnd() * 0.42).toFixed(3)})`;
    for (const ox of [-S, 0, S]) for (const oy of [-S, 0, S]) {
      ctx.beginPath(); ctx.arc(x + ox, y + oy, r, 0, 6.283); ctx.fill();
    }
  }
  return {
    albedo: texFrom(c, true, true),
    normal: texFrom(normalFromHeight(H, S, S, 2.4, true), true, true, true),
  };
}

// ---------------------------------------------------------------------------
// 2pre) world-space 微细骨料贴图（512²，可平铺；线性空间）：albedo 均值 0.5 + normal。
//   三材质共用，但在着色器里按材质权重给不同强度（沥青细、沙石粗、泥巴中等）。
// ---------------------------------------------------------------------------
let _roadMicro = null;
function makeRoadMicroTextures() {
  const S = 1024;
  const L1 = makeLattice(128, 911), L2 = makeLattice(256, 913), L3 = makeLattice(512, 917);
  const H = new Float32Array(S * S);
  const rnd = mulberry32(919);
  for (let y = 0; y < S; y++) {
    const ny = y / S;
    for (let x = 0; x < S; x++) {
      const nx = x / S;
      H[y * S + x] = 0.40 * lat(L1, 128, nx * 128, ny * 128)
                   + 0.34 * lat(L2, 256, nx * 256, ny * 256)
                   + 0.22 * lat(L3, 512, nx * 512, ny * 512)
                   + 0.04 * rnd();
    }
  }
  const M = 512, H2 = new Float32Array(M * M);
  for (let y = 0; y < M; y++) for (let x = 0; x < M; x++) {
    const a = (y * 2) * S + x * 2;
    H2[y * M + x] = 0.25 * (H[a] + H[a + 1] + H[a + S] + H[a + S + 1]);
  }
  const { c, ctx } = canvas2d(M, M);
  const im = ctx.createImageData(M, M);
  for (let i = 0; i < M * M; i++) {
    const g = clamp255((0.5 + (H2[i] - 0.5) * 2.1) * 255);
    im.data[i * 4] = g; im.data[i * 4 + 1] = g; im.data[i * 4 + 2] = g; im.data[i * 4 + 3] = 255;
  }
  ctx.putImageData(im, 0, 0);
  return {
    albedo: texFrom(c, true, true, true),
    normal: texFrom(normalFromHeight(H2, M, M, 2.2, true), true, true, true),
  };
}
function getRoadMicro() { return _roadMicro || (_roadMicro = makeRoadMicroTextures()); }

// ---------------------------------------------------------------------------
// 2) 三材质程序化 PBR 贴图（各 1024²；U = 横向全宽，V = 沿路 8m 周期可平铺）
//    U 向关键列与 ribbon 横剖面严格对齐：
//      路肩/缘石 0..0.085 与 0.915..1（几何外脊在 0.035 / 0.965）
//      车辙 0.30 / 0.70；路拱中心 0.50
// ---------------------------------------------------------------------------

// ---- 2A. 沥青公路：冷炭灰骨料 + 磨亮轮迹 + 中心虚线 + 边线 + 红白路肩 + 发丝裂缝 ----
function makeAsphaltTextures() {
  const S = 1024, N = S * S;
  const { c, ctx } = canvas2d(S, S);
  const img = ctx.createImageData(S, S);
  const { c: rc, ctx: rctx } = canvas2d(S, S);
  const rimg = rctx.createImageData(S, S);
  const H = new Float32Array(N);
  const L2 = makeLattice(2, 1101), L5 = makeLattice(5, 1103), L13 = makeLattice(13, 1109);
  const L37 = makeLattice(37, 1117), L131 = makeLattice(131, 1123), L389 = makeLattice(389, 1129);
  const rnd = mulberry32(113011);
  const OUTER = 0.085, RUT_L = 0.30, RUT_R = 0.70;

  for (let py = 0; py < S; py++) {
    const v = py / S;
    const vb = v * 8;
    const vbi = Math.floor(vb), vbf = vb - vbi;
    const seam = Math.min(vbf, 1 - vbf);
    const seamK = 1 - 0.55 * (1 - smoothstep(0.0, 0.045, seam));
    const dashDv = (v * 2) % 1;
    for (let px = 0; px < S; px++) {
      const u = px / S;
      const n1 = lat(L2, 2, u * 2, v * 2);
      const n2 = lat(L5, 5, u * 5, v * 5);
      const n3 = lat(L13, 13, u * 13, v * 13);
      const n4 = lat(L37, 37, u * 37, v * 37);
      const n5 = lat(L131, 131, u * 131, v * 131);
      const fine = lat(L389, 389, u * 389, v * 389);
      const micro = rnd();
      const rutOuter = smoothPulse(u - RUT_L, 0.062) + smoothPulse(u - RUT_R, 0.062);
      const rutCore = smoothPulse(u - RUT_L, 0.022) + smoothPulse(u - RUT_R, 0.022);
      const crown = smoothPulse(u - 0.5, 0.11);
      const shoulder = Math.max(1 - smoothstep(OUTER, 0.17, u), smoothstep(0.83, 1 - OUTER, u));

      // 冷炭沥青基底 + 多级骨料颗粒
      let lum = 54 + (0.34 * n1 + 0.28 * n2 + 0.20 * n3 + 0.18 * n4 - 0.5) * 26;
      lum += (n5 - 0.5) * 16 + (fine - 0.5) * 22 + (micro - 0.5) * 12;
      if (fine > 0.875) lum += 24;
      if (fine < 0.075) lum -= 16;
      lum += rutOuter * (-8 + 11 * rutCore) + crown * 5 + shoulder * 5;
      let r = lum * 0.93, g = lum * 0.97, b = lum * 1.055;
      const warm = (n3 - 0.5) * 10;
      r += warm; g += warm * 0.55; b -= warm * 0.4;

      let rough = 0.86 + (n2 - 0.5) * 0.10 + (fine - 0.5) * 0.10 - 0.24 * rutOuter - 0.12 * rutCore + 0.05 * shoulder;
      let h = 0.48 * n4 + 0.30 * n5 + 0.22 * fine + (micro - 0.5) * 0.22 - 0.30 * rutOuter - 0.16 * rutCore;

      // 中心虚线：2.3m 实 / 1.7m 空（4m 周期，8m tile 内两组）
      if (Math.abs(u - 0.5) < 0.0068 && dashDv > 0.015 && dashDv < 0.585) {
        const edgeFade = smoothstep(0.0, 0.035, dashDv) * (1 - smoothstep(0.55, 0.585, dashDv));
        const paint = 0.86 * edgeFade * (0.72 + 0.28 * n4);
        r += (206 - r) * paint; g += (202 - g) * paint; b += (188 - b) * paint;
        rough += (0.58 - rough) * paint; h += 0.07 * paint;
      }
      // 两侧边线（磨损掉漆）
      for (const lineU of [0.103, 0.897]) {
        const dLine = Math.abs(u - lineU);
        if (dLine < 0.0072) {
          const chip = 0.70 + 0.30 * smoothstep(0.32, 0.62, n5 * 0.6 + n4 * 0.4);
          const p = (1 - smoothstep(0.0052, 0.0072, dLine)) * chip;
          r += (198 - r) * p; g += (195 - g) * p; b += (184 - b) * p;
          rough += (0.60 - rough) * p; h += 0.05 * p;
        }
      }
      // 红白路肩：1m 色块 + 掉漆露混凝土 + 外脊受光/块缝/内侧 AO
      const edgeDist = Math.min(u, 1 - u);
      if (edgeDist < OUTER) {
        const red = (vbi & 1) === 0;
        const paintWear = smoothstep(0.16, 0.42, n4 * 0.55 + n5 * 0.45) * 0.55;
        const cp = 0.62 + 0.38 * (0.5 + 0.5 * n3);
        const baseR = red ? 168 : 204, baseG = red ? 52 : 200, baseB = red ? 42 : 190;
        const conc = 98 + (fine - 0.5) * 30;
        let cr = baseR + (conc - baseR) * paintWear;
        let cg = baseG + (conc - baseG) * paintWear;
        let cb = baseB + (conc - baseB) * paintWear;
        const ridge = smoothPulse(edgeDist - 0.035, 0.022);
        const inner = smoothstep(0.052, OUTER, edgeDist);
        const ao = (0.72 + 0.28 * ridge - 0.20 * inner) * seamK;
        cr *= cp * ao; cg *= cp * ao; cb *= cp * ao;
        const edgeMix = smoothstep(0.080, OUTER, edgeDist);
        r += (cr - r) * edgeMix; g += (cg - g) * edgeMix; b += (cb - b) * edgeMix;
        const cRough = 0.58 + 0.24 * paintWear + 0.12 * inner;
        rough += (cRough - rough) * edgeMix;
        const curbH = edgeDist < 0.035
          ? 0.55 * (edgeDist / 0.035)
          : 0.55 + 0.25 * ((edgeDist - 0.035) / (OUTER - 0.035));
        h += ((curbH - 0.10 * (1 - seam)) - h) * edgeMix;
      }

      rough = clampNum(rough, 0.18, 0.97);
      const i = (py * S + px) * 4;
      img.data[i] = clamp255(r); img.data[i + 1] = clamp255(g); img.data[i + 2] = clamp255(b); img.data[i + 3] = 255;
      const rv = clamp255(rough * 255);
      rimg.data[i] = rv; rimg.data[i + 1] = rv; rimg.data[i + 2] = rv; rimg.data[i + 3] = 255;
      H[py * S + px] = h;
    }
  }
  ctx.putImageData(img, 0, 0);
  rctx.putImageData(rimg, 0, 0);

  // 发丝裂缝 + 沥青灌缝（回绕绘制，保证 V 向无缝）
  ctx.lineCap = 'round';
  const acr = mulberry32(113099);
  for (let k = 0; k < 10; k++) {
    let x = (0.12 + acr() * 0.76) * S;
    const pts = [[x, acr() * S]];
    let y = pts[0][1];
    const steps = 12 + Math.floor(acr() * 16);
    for (let s = 0; s < steps; s++) {
      x = clampNum(x + (acr() - 0.5) * 16, 0.11 * S, 0.89 * S);
      y += 6 + acr() * 9;
      pts.push([x, y]);
    }
    ctx.strokeStyle = `rgba(9,10,12,${(0.30 + acr() * 0.22).toFixed(3)})`;
    ctx.lineWidth = 0.8 + acr() * 1.1;
    for (const ox of [-S, 0, S]) for (const oy of [-S, 0, S]) {
      ctx.beginPath();
      ctx.moveTo(pts[0][0] + ox, pts[0][1] + oy);
      for (let i = 1; i < pts.length; i++) ctx.lineTo(pts[i][0] + ox, pts[i][1] + oy);
      ctx.stroke();
    }
  }
  for (let k = 0; k < 2; k++) {
    let x = (0.18 + acr() * 0.64) * S;
    const y0 = acr() * S, pts = [[x, y0]];
    for (let s = 0; s < 24; s++) { x = clampNum(x + (acr() - 0.5) * 11, 0.12 * S, 0.88 * S); pts.push([x, y0 + (s + 1) * 13]); }
    ctx.strokeStyle = 'rgba(14,15,18,0.52)';
    ctx.lineWidth = 3.6 + acr() * 1.4;
    for (const ox of [-S, 0, S]) for (const oy of [-S, 0, S]) {
      ctx.beginPath();
      ctx.moveTo(pts[0][0] + ox, pts[0][1] + oy);
      for (let i = 1; i < pts.length; i++) ctx.lineTo(pts[i][0] + ox, pts[i][1] + oy);
      ctx.stroke();
    }
  }

  return {
    albedo: texFrom(c, false, true),
    normal: texFrom(normalFromHeight(H, S, S, 2.0, false), false, true, true),
    rough: texFrom(rc, false, true, true),
  };
}

// ---- 2B. 沙石路：暖沙褐土基 + 松散碎石/鹅卵石（投影+受光+高光）+ 压实车辙 ----
function makeGravelTextures() {
  const S = 1024, N = S * S, TAU = Math.PI * 2;
  const { c, ctx } = canvas2d(S, S);
  const img = ctx.createImageData(S, S);
  const { c: rc, ctx: rctx } = canvas2d(S, S);
  const rimg = rctx.createImageData(S, S);
  const H = new Float32Array(N);
  const L2 = makeLattice(2, 2101), L6 = makeLattice(6, 2103), L17 = makeLattice(17, 2107);
  const L47 = makeLattice(47, 2111), L151 = makeLattice(151, 2113), L431 = makeLattice(431, 2119);
  const rnd = mulberry32(211021);
  const RUT_L = 0.30, RUT_R = 0.70;

  for (let py = 0; py < S; py++) {
    const v = py / S;
    for (let px = 0; px < S; px++) {
      const u = px / S;
      const n1 = lat(L2, 2, u * 2, v * 2), n2 = lat(L6, 6, u * 6, v * 6), n3 = lat(L17, 17, u * 17, v * 17);
      const n4 = lat(L47, 47, u * 47, v * 47), n5 = lat(L151, 151, u * 151, v * 151), fine = lat(L431, 431, u * 431, v * 431);
      const rutOuter = smoothPulse(u - RUT_L, 0.07) + smoothPulse(u - RUT_R, 0.07);
      const rutCore = smoothPulse(u - RUT_L, 0.028) + smoothPulse(u - RUT_R, 0.028);
      const edge = Math.max(1 - smoothstep(0.06, 0.22, u), smoothstep(0.78, 0.94, u));
      const crown = smoothPulse(u - 0.5, 0.10);

      // 暖沙褐土基（车辙压实更亮、外缘松散更暗）
      let lum = 132 + (0.32 * n1 + 0.26 * n2 + 0.22 * n3 + 0.20 * n4 - 0.5) * 40;
      lum += (n5 - 0.5) * 24 + (fine - 0.5) * 30 + rutOuter * 9 + rutCore * 6 - edge * 12 - crown * 4;
      const dry = smoothstep(0.45, 0.72, n2 * 0.6 + n3 * 0.4);
      let r = lum * (1.07 - 0.05 * rutOuter + 0.02 * dry);
      let g = lum * (0.95 - 0.02 * rutOuter);
      let b = lum * (0.75 + 0.07 * rutOuter - 0.05 * edge);
      r += (n5 - 0.5) * 26; g += (fine - 0.5) * 16; b += (n4 - 0.5) * 18;
      let rough = clampNum(0.97 - 0.13 * rutOuter - 0.07 * rutCore + (n4 - 0.5) * 0.05 - 0.04 * edge, 0.78, 1.0);
      let h = 0.34 * n3 + 0.30 * n4 + 0.22 * n5 + 0.14 * fine + (fine - 0.5) * 0.18
            - 0.36 * rutOuter - 0.18 * rutCore + edge * 0.10;

      const i = (py * S + px) * 4;
      img.data[i] = clamp255(r); img.data[i + 1] = clamp255(g); img.data[i + 2] = clamp255(b); img.data[i + 3] = 255;
      const rv = clamp255(rough * 255);
      rimg.data[i] = rv; rimg.data[i + 1] = rv; rimg.data[i + 2] = rv; rimg.data[i + 3] = 255;
      H[py * S + px] = h;
    }
  }
  ctx.putImageData(img, 0, 0);
  rctx.putImageData(rimg, 0, 0);

  // 碎石列表（三档粒径；车辙内少大石，外侧多松散石块）
  const palette = [
    [168, 150, 122], [146, 132, 112], [190, 172, 140], [118, 112, 104],
    [160, 132, 100], [98, 92, 86], [178, 148, 112], [204, 188, 160],
  ];
  const stones = [];
  const pickU = () => {
    for (let tries = 0; tries < 8; tries++) {
      const u = rnd();
      const inTrack = smoothPulse(u - RUT_L, 0.085) + smoothPulse(u - RUT_R, 0.085);
      if (rnd() > 0.55 * inTrack) return u;
    }
    return rnd();
  };
  const addStones = (count, rMin, rMax, hBase, edgeBias) => {
    for (let k = 0; k < count; k++) {
      let u;
      if (edgeBias && rnd() < 0.60) u = rnd() < 0.5 ? rnd() * 0.24 : 1 - rnd() * 0.24;
      else u = pickU();
      const x = u * S, y = rnd() * S;
      const r = rMin + rnd() * rnd() * (rMax - rMin);
      const col = palette[Math.floor(rnd() * palette.length)];
      const jitter = (rnd() - 0.5) * 22;
      stones.push({
        x, y, r, sq: 0.55 + rnd() * 0.34, rot: rnd() * Math.PI,
        cr: clamp255(col[0] + jitter), cg: clamp255(col[1] + jitter * 0.9), cb: clamp255(col[2] + jitter * 0.8),
        h: hBase * (0.6 + rnd() * 0.7) * (0.55 + 0.45 * (r / rMax)),
      });
    }
  };
  addStones(2600, 1.4, 3.6, 0.42, false);
  addStones(620, 3.2, 7.6, 0.72, false);
  addStones(90, 7.0, 13.5, 0.95, true);

  // 把石块压入高度场 → 法线贴图有真实颗粒起伏（环绕索引保证平铺）
  for (const st of stones) {
    const { x, y, r, sq, rot, h } = st;
    const cos = Math.cos(rot), sin = Math.sin(rot);
    const rx = Math.ceil(r) + 1, cx = Math.round(x), cy = Math.round(y);
    for (let oy = -rx; oy <= rx; oy++) {
      for (let ox = -rx; ox <= rx; ox++) {
        const lx = (ox * cos + oy * sin) / r;
        const ly = (-ox * sin + oy * cos) / (r * sq);
        const d2 = lx * lx + ly * ly;
        if (d2 >= 1) continue;
        const px = ((cx + ox) % S + S) % S, py = ((cy + oy) % S + S) % S;
        H[py * S + px] += h * Math.sqrt(1 - d2);
      }
    }
  }

  // 绘制碎石：落影 → 石身 → 顶部受光/磨亮高光
  for (const st of stones) {
    const pad = st.r + 4;
    const xs = wrapOffsets(st.x, pad, S), ys = wrapOffsets(st.y, pad, S);
    const a = 0.82 + rnd() * 0.14;
    for (const ox of xs) for (const oy of ys) {
      const x = st.x + ox, y = st.y + oy;
      ctx.fillStyle = 'rgba(22,17,12,0.36)';
      ctx.beginPath();
      ctx.ellipse(x + st.r * 0.30, y + st.r * 0.42, st.r * 1.02, st.r * st.sq * 1.02, st.rot, 0, TAU);
      ctx.fill();
      ctx.fillStyle = `rgba(${st.cr},${st.cg},${st.cb},${a.toFixed(3)})`;
      ctx.beginPath();
      ctx.ellipse(x, y, st.r, st.r * st.sq, st.rot, 0, TAU);
      ctx.fill();
      ctx.fillStyle = `rgba(${Math.min(255, st.cr + 44)},${Math.min(255, st.cg + 42)},${Math.min(255, st.cb + 36)},0.55)`;
      ctx.beginPath();
      ctx.ellipse(x - st.r * 0.26, y - st.r * 0.30, st.r * 0.50, st.r * st.sq * 0.42, st.rot, 0, TAU);
      ctx.fill();
    }
  }

  return {
    albedo: texFrom(c, false, true),
    normal: texFrom(normalFromHeight(H, S, S, 2.6, false), false, true, true),
    rough: texFrom(rc, false, true, true),
  };
}

// ---- 2C. 泥巴路：深褐湿泥 + 双深车辙槽 + 挤出的泥垄 + 纵向泥流纹 + 湿滑高光 ----
function makeMudTextures() {
  const S = 1024, N = S * S, TAU = Math.PI * 2;
  const { c, ctx } = canvas2d(S, S);
  const img = ctx.createImageData(S, S);
  const { c: rc, ctx: rctx } = canvas2d(S, S);
  const rimg = rctx.createImageData(S, S);
  const H = new Float32Array(N);
  const L2 = makeLattice(2, 3101), L5 = makeLattice(5, 3103), L12 = makeLattice(12, 3107);
  const L31 = makeLattice(31, 3111), L97 = makeLattice(97, 3113), L311 = makeLattice(311, 3119);
  const rnd = mulberry32(311021);
  const RUT_L = 0.30, RUT_R = 0.70;

  for (let py = 0; py < S; py++) {
    const v = py / S;
    for (let px = 0; px < S; px++) {
      const u = px / S;
      const n1 = lat(L2, 2, u * 2, v * 2), n2 = lat(L5, 5, u * 5, v * 5), n3 = lat(L12, 12, u * 12, v * 12);
      const n4 = lat(L31, 31, u * 31, v * 31), n5 = lat(L97, 97, u * 97, v * 97), fine = lat(L311, 311, u * 311, v * 311);
      // 沿 V 拉长的泥流纹：u 高频、v 低频 → 粘滞拖痕
      const flowA = lat(L12, 12, u * 60, v * 4);
      const flowB = lat(L31, 31, u * 155, v * 9);
      const rutOuter = smoothPulse(u - RUT_L, 0.088) + smoothPulse(u - RUT_R, 0.088);
      const rutCore = smoothPulse(u - RUT_L, 0.040) + smoothPulse(u - RUT_R, 0.040);
      const rutSide = Math.abs(Math.abs(u - 0.5) - 0.20);
      const berm = smoothPulse(rutSide - 0.088, 0.032);
      const edge = Math.max(1 - smoothstep(0.02, 0.10, u), smoothstep(0.90, 0.98, u));
      const center = smoothPulse(u - 0.5, 0.07);
      const lug = 0.5 + 0.5 * Math.sin((v * 18 + (u < 0.5 ? 1 : -1) * rutSide * 2.6) * TAU);

      // 湿泥基色：暗湿处 → 略干泥块提亮；车辙更湿更暗、泥垄与路拱略亮
      const wetK = smoothstep(0.34, 0.68, n1 * 0.5 + n2 * 0.3 + n3 * 0.2);
      let lum = 52 + wetK * 34 + (0.30 * n2 + 0.30 * n3 + 0.25 * n4 + 0.15 * n5 - 0.5) * 30;
      lum += (flowA - 0.5) * 16 + (flowB - 0.5) * 10;
      lum += -28 * rutOuter - 12 * rutCore + 20 * berm + 8 * center + 12 * edge;
      lum += (lug - 0.5) * 4 * rutCore;
      let r = lum * (1.12 - 0.04 * rutOuter + 0.05 * edge);
      let g = lum * (0.86 - 0.05 * rutOuter + 0.02 * edge);
      let b = lum * (0.62 - 0.03 * rutOuter - 0.02 * edge);
      r += (n5 - 0.5) * 14 + berm * 8; g += (fine - 0.5) * 9 + berm * 6; b += (n4 - 0.5) * 8 + berm * 4;

      // 粗糙度：湿车辙很低（掠射天光反射）→ 泥垄/边缘较干较糙
      const rough = clampNum(
        0.76 + (n2 - 0.5) * 0.11 + (flowA - 0.5) * 0.07 - 0.14 * rutOuter - 0.04 * rutCore
        + 0.10 * berm + 0.08 * edge + 0.04 * center,
        0.48, 0.97,
      );
      // 高度：深车辙沟 + 挤出的泥垄 + 泥流波纹 + 胎纹横肋
      let h = 0.42 * n4 + 0.26 * n5 + 0.18 * fine + 0.22 * flowA + 0.12 * flowB;
      h += -1.05 * rutOuter - 0.30 * rutCore + 0.62 * berm + 0.12 * center + 0.08 * edge + (lug - 0.5) * 0.16 * rutCore;

      const i = (py * S + px) * 4;
      img.data[i] = clamp255(r); img.data[i + 1] = clamp255(g); img.data[i + 2] = clamp255(b); img.data[i + 3] = 255;
      const rv = clamp255(rough * 255);
      rimg.data[i] = rv; rimg.data[i + 1] = rv; rimg.data[i + 2] = rv; rimg.data[i + 3] = 255;
      H[py * S + px] = h;
    }
  }
  ctx.putImageData(img, 0, 0);
  rctx.putImageData(rimg, 0, 0);

  // 泥块/土粒：集中在车辙两侧泥垄与外缘（落影 + 湿泥高光）；无任何水体/积水
  const clods = mulberry32(311099);
  for (let k = 0; k < 520; k++) {
    const side = clods() < 0.5 ? RUT_L : RUT_R;
    let u;
    const mode = clods();
    if (mode < 0.50) u = side + (clods() < 0.5 ? -1 : 1) * (0.065 + clods() * 0.065);
    else if (mode < 0.78) u = clods() < 0.5 ? clods() * 0.11 : 1 - clods() * 0.11;
    else u = clods();
    const x = u * S, y = clods() * S, r = 1.6 + clods() * clods() * 6.2;
    const sq = 0.55 + clods() * 0.35, rot = clods() * Math.PI;
    const tone = 54 + clods() * 46;
    const xs = wrapOffsets(x, r + 4, S), ys = wrapOffsets(y, r + 4, S);
    for (const ox of xs) for (const oy of ys) {
      const px = x + ox, py = y + oy;
      ctx.fillStyle = 'rgba(18,12,8,0.38)';
      ctx.beginPath(); ctx.ellipse(px + r * 0.28, py + r * 0.36, r * 1.05, r * sq * 1.02, rot, 0, TAU); ctx.fill();
      ctx.fillStyle = `rgba(${clamp255(tone * 1.14)},${clamp255(tone * 0.84)},${clamp255(tone * 0.58)},0.9)`;
      ctx.beginPath(); ctx.ellipse(px, py, r, r * sq, rot, 0, TAU); ctx.fill();
      ctx.fillStyle = 'rgba(196,158,116,0.34)';
      ctx.beginPath(); ctx.ellipse(px - r * 0.26, py - r * 0.28, r * 0.48, r * sq * 0.40, rot, 0, TAU); ctx.fill();
    }
  }

  return {
    albedo: texFrom(c, false, true),
    normal: texFrom(normalFromHeight(H, S, S, 2.4, false), false, true, true),
    rough: texFrom(rc, false, true, true),
  };
}

let _roadTextures = null;
function getRoadSurfaceTextures() {
  if (!_roadTextures) {
    _roadTextures = {
      asphalt: makeAsphaltTextures(),
      gravel: makeGravelTextures(),
      mud: makeMudTextures(),
    };
  }
  return _roadTextures;
}

// ---------------------------------------------------------------------------
// 3) 赛道顶点色：仅叠加泥/碎石贴花附近的湿度/尘土色（零水体，忽略未知类型）
// ---------------------------------------------------------------------------
const _roadColor = new THREE.Color();
function roadVertexColor(x, z, out) {
  let wet = 0, dust = 0;
  for (const p of PATCHES) {
    if (p.type !== 'mud' && p.type !== 'gravel') continue;
    const d = Math.hypot(x - p.x, z - p.z);
    if (d < p.r * 1.8) {
      const t = 1 - smoothstep(p.r * 0.35, p.r * 1.8, d);
      if (p.type === 'mud') wet += t * 0.8;
      else dust += t;
    }
  }
  const m = 0.94 + 0.06 * tnoise(x * 0.05 + 40, z * 0.05 + 40, 16, 313);
  const w = Math.min(wet, 1), du = Math.min(dust, 1);
  out.setRGB(
    Math.max(0.74, m - w * 0.18 + du * 0.025),
    Math.max(0.74, m - w * 0.16 + du * 0.015),
    Math.max(0.74, m - w * 0.10 - du * 0.02),
  );
  return out;
}

// ---------------------------------------------------------------------------
// 4) 材质工厂（纹理/材质模块级缓存，避免重复生成）
// ---------------------------------------------------------------------------
let _ground = null, _roadMat = null;
const _sharedTime = { value: 0 };
function getGround() { return _ground || (_ground = makeGroundDetailTextures()); }

// 地表 onBeforeCompile：世界坐标三平面( textureGrad 去重复 ) + Whiteout 法线。
function injectGroundShader(mat) {
  const g = getGround();
  mat.onBeforeCompile = (shader) => {
    shader.uniforms.uDetail = { value: g.albedo };
    shader.uniforms.uDetailNormal = { value: g.normal };
    shader.uniforms.uNormalStrength = { value: 0.85 };
    shader.uniforms.uTime = _sharedTime;
    shader.vertexShader = shader.vertexShader
      .replace('#include <common>', `#include <common>
varying vec3 vTerrainWorldPos;
varying vec3 vTerrainWorldNormal;`)
      .replace('#include <begin_vertex>', `#include <begin_vertex>
vTerrainWorldPos = (modelMatrix * vec4(transformed, 1.0)).xyz;
vTerrainWorldNormal = normalize(mat3(modelMatrix) * normal);`);
    shader.fragmentShader = shader.fragmentShader
      .replace('#include <common>', `#include <common>
varying vec3 vTerrainWorldPos;
varying vec3 vTerrainWorldNormal;
uniform sampler2D uDetail;
uniform sampler2D uDetailNormal;
uniform float uNormalStrength;
uniform float uTime;
// iq "Texture Repetition": 每格随机偏移 + 四邻域混合；textureGrad 传原始 UV 梯度防 mip 撕裂。
vec2 tHash22(vec2 p) {
  p = vec2(dot(p, vec2(127.1, 311.7)), dot(p, vec2(269.5, 183.3)));
  return fract(sin(p) * 43758.5453);
}
vec3 tNoTileGrad(sampler2D tex, vec2 uv, vec2 dx, vec2 dy) {
  vec2 p = floor(uv), f = fract(uv);
  vec2 w = f * f * (3.0 - 2.0 * f);
  vec2 o00 = tHash22(p);
  vec2 o10 = tHash22(p + vec2(1.0, 0.0));
  vec2 o01 = tHash22(p + vec2(0.0, 1.0));
  vec2 o11 = tHash22(p + vec2(1.0, 1.0));
  vec3 a = textureGrad(tex, uv + o00, dx, dy).rgb;
  vec3 b = textureGrad(tex, uv + o10, dx, dy).rgb;
  vec3 c = textureGrad(tex, uv + o01, dx, dy).rgb;
  vec3 d = textureGrad(tex, uv + o11, dx, dy).rgb;
  return mix(mix(a, b, w.x), mix(c, d, w.x), w.y);
}`)
      .replace('#include <map_fragment>', `#include <map_fragment>
vec3 tWn = normalize(vTerrainWorldNormal);
vec3 tBw = pow(abs(tWn), vec3(4.0));
tBw /= max(tBw.x + tBw.y + tBw.z, 0.0001);
vec3 tAxis = vec3(tWn.x < 0.0 ? -1.0 : 1.0, tWn.y < 0.0 ? -1.0 : 1.0, tWn.z < 0.0 ? -1.0 : 1.0);
vec3 tP = vTerrainWorldPos * 0.30;
vec2 tUvX = tP.zy; tUvX.x *= tAxis.x; tUvX += 0.13;
vec2 tUvY = tP.xz; tUvY.x *= tAxis.y; tUvY += 0.37;
vec2 tUvZ = tP.xy; tUvZ.x *= -tAxis.z; tUvZ += 0.71;
vec2 tDxX = vec2(dFdx(tP.z), dFdx(tP.y)); vec2 tDyX = vec2(dFdy(tP.z), dFdy(tP.y));
vec2 tDxY = vec2(dFdx(tP.x), dFdx(tP.z)); vec2 tDyY = vec2(dFdy(tP.x), dFdy(tP.z));
vec2 tDxZ = vec2(dFdx(tP.x), dFdx(tP.y)); vec2 tDyZ = vec2(dFdy(tP.x), dFdy(tP.y));
vec3 tGrain3 = tNoTileGrad(uDetail, tUvX, tDxX, tDyX) * tBw.x
             + tNoTileGrad(uDetail, tUvY, tDxY, tDyY) * tBw.y
             + tNoTileGrad(uDetail, tUvZ, tDxZ, tDyZ) * tBw.z;
float tFine = texture2D(uDetail, tUvX * 3.3).r * tBw.x
            + texture2D(uDetail, tUvY * 3.3).r * tBw.y
            + texture2D(uDetail, tUvZ * 3.3).r * tBw.z;
float tGrain = mix(tGrain3.r, tFine, 0.40);
#ifdef USE_COLOR
  float tLum = dot(vColor.rgb, vec3(0.333));
  float tDark = 1.0 - clamp(tLum * 1.7, 0.0, 1.0); // 深色≈湿泥
  float tGrass = clamp((vColor.g - max(vColor.r, vColor.b) - 0.022) / 0.085, 0.0, 1.0);
#else
  float tDark = 0.0;
  float tGrass = 0.0;
#endif
float tMac1 = texture2D(uDetail, vTerrainWorldPos.xz * 0.0135 + 0.21).g;
float tMac2 = texture2D(uDetail, vTerrainWorldPos.xz * 0.043 + 0.63).b;
float tMac3 = texture2D(uDetail, vTerrainWorldPos.xz * 0.0071 + 0.47).r;
float tMac4 = texture2D(uDetail, vTerrainWorldPos.xz * 0.112 + 0.07).g;
float tPatch = clamp(tMac1 * 0.46 + tMac2 * 0.24 + tMac3 * 0.14 + tMac4 * 0.16, 0.0, 1.0);
float tDry = smoothstep(0.43, 0.62, tPatch + (tMac3 - 0.5) * 0.22 + (tMac4 - 0.5) * 0.16);
vec3 tGrassTint = mix(vec3(0.84, 1.00, 0.90), vec3(1.20, 1.08, 0.74), tDry);
diffuseColor.rgb *= mix(vec3(1.0), tGrassTint, tGrass);
float tBlade = texture2D(uDetail, vTerrainWorldPos.xz * 1.07 + 0.19).g * 0.55 + tFine * 0.45;
float tBladeC = smoothstep(0.26, 0.74, tBlade);
diffuseColor.rgb *= mix(1.0, mix(0.72, 1.24, tBladeC), tGrass * 0.88);
float tGrainC = mix(0.62, 1.28, tGrain);
diffuseColor.rgb *= mix(tGrainC, mix(1.0, tGrainC, 0.45), tGrass);
diffuseColor.rgb *= mix(mix(0.84, 1.12, tMac2), 1.0, tGrass * 0.55);
diffuseColor.rgb *= mix(vec3(1.0), vec3(1.10, 1.02, 0.84), tGrass * tDry * 0.6);
diffuseColor.rgb *= 1.0 - tDark * 0.05 * sin(uTime * 0.6 + vTerrainWorldPos.x * 0.15);`)
      .replace('#include <roughnessmap_fragment>', `#include <roughnessmap_fragment>
float tGrassRough = mix(0.90, 0.80 - 0.05 * tDry, clamp(tGrass * (0.65 + 0.35 * tBladeC), 0.0, 1.0));
roughnessFactor = clamp(roughnessFactor * mix(0.88, 1.06, tGrain) * mix(1.0, tGrassRough, tGrass) - tDark * 0.16, 0.42, 1.0);`)
      .replace('#include <normal_fragment_maps>', `#include <normal_fragment_maps>
{
  float tNStr = uNormalStrength * mix(1.06, 0.55, tGrass);
  vec3 tnx = textureGrad(uDetailNormal, tUvX, tDxX, tDyX).xyz * 2.0 - 1.0;
  vec3 tny = textureGrad(uDetailNormal, tUvY, tDxY, tDyY).xyz * 2.0 - 1.0;
  vec3 tnz = textureGrad(uDetailNormal, tUvZ, tDxZ, tDyZ).xyz * 2.0 - 1.0;
  tnx.xy *= tNStr; tny.xy *= tNStr; tnz.xy *= tNStr;
  tnx.x *= tAxis.x; tny.x *= tAxis.y; tnz.x *= -tAxis.z;
  tnx = vec3(tnx.xy + tWn.zy, tnx.z * tWn.x);
  tny = vec3(tny.xy + tWn.xz, tny.z * tWn.y);
  tnz = vec3(tnz.xy + tWn.xy, tnz.z * tWn.z);
  vec3 tWorldN = normalize(tnx.zyx * tBw.x + tny.xzy * tBw.y + tnz.xyz * tBw.z);
  normal = normalize(mat3(viewMatrix) * tWorldN);
}`);
  };
  mat.customProgramCacheKey = () => 'terrain-ground-triplanar-v3-macro';
}

// 三材质路面：单一材质 + 顶点权重混合三套 albedo/normal/roughness；
// 再叠世界空间大尺度磨损与微细骨料层（近景颗粒、远处 mip 中性）。
function makeRoadMaterial() {
  if (_roadMat) return _roadMat;
  const tex = getRoadSurfaceTextures();
  const micro = getRoadMicro();
  _roadMat = new THREE.MeshStandardMaterial({
    map: tex.asphalt.albedo,
    normalMap: tex.asphalt.normal,
    normalScale: new THREE.Vector2(1.0, 1.0),
    roughnessMap: tex.asphalt.rough,
    roughness: 1.0,
    metalness: 0.0,
    vertexColors: true,
    envMapIntensity: 1.15,
    side: THREE.DoubleSide,
    polygonOffset: true,
    polygonOffsetFactor: -2,
    polygonOffsetUnits: -2,
  });
  _roadMat.onBeforeCompile = (shader) => {
    shader.uniforms.uMacro = { value: getGround().albedo };
    shader.uniforms.uMicroA = { value: micro.albedo };
    shader.uniforms.uMicroN = { value: micro.normal };
    shader.uniforms.uSurfA = { value: tex.asphalt.albedo };
    shader.uniforms.uSurfAN = { value: tex.asphalt.normal };
    shader.uniforms.uSurfAR = { value: tex.asphalt.rough };
    shader.uniforms.uSurfG = { value: tex.gravel.albedo };
    shader.uniforms.uSurfGN = { value: tex.gravel.normal };
    shader.uniforms.uSurfGR = { value: tex.gravel.rough };
    shader.uniforms.uSurfM = { value: tex.mud.albedo };
    shader.uniforms.uSurfMN = { value: tex.mud.normal };
    shader.uniforms.uSurfMR = { value: tex.mud.rough };

    shader.vertexShader = shader.vertexShader
      .replace('#include <common>', `#include <common>
attribute vec3 aSurfaceW;
varying vec3 vRoadWorldPos;
varying vec3 vSurfW;`)
      .replace('#include <begin_vertex>', `#include <begin_vertex>
vRoadWorldPos = (modelMatrix * vec4(transformed, 1.0)).xyz;
vSurfW = aSurfaceW;`);

    shader.fragmentShader = shader.fragmentShader
      .replace('#include <common>', `#include <common>
varying vec3 vRoadWorldPos;
varying vec3 vSurfW;
uniform sampler2D uMacro;
uniform sampler2D uMicroA;
uniform sampler2D uMicroN;
uniform sampler2D uSurfA;
uniform sampler2D uSurfAN;
uniform sampler2D uSurfAR;
uniform sampler2D uSurfG;
uniform sampler2D uSurfGN;
uniform sampler2D uSurfGR;
uniform sampler2D uSurfM;
uniform sampler2D uSurfMN;
uniform sampler2D uSurfMR;`)
      .replace('#include <map_fragment>', `
vec3 sw = max(vSurfW, vec3(0.0));
float swSum = sw.x + sw.y + sw.z;
sw = swSum > 0.001 ? sw / swSum : vec3(1.0, 0.0, 0.0);
vec3 roadAlbedo = texture2D(uSurfA, vMapUv).rgb * sw.x
                + texture2D(uSurfG, vMapUv).rgb * sw.y
                + texture2D(uSurfM, vMapUv).rgb * sw.z;
float wear = texture2D(uMacro, vRoadWorldPos.xz * 0.031).r;
float wear2 = texture2D(uMacro, vRoadWorldPos.xz * 0.097 + 0.37).r;
float rFine = texture2D(uMacro, vRoadWorldPos.xz * 0.37).r * 0.38
            + texture2D(uMacro, vRoadWorldPos.xz * 1.31 + 0.53).r * 0.62;
float rWet = smoothstep(0.62, 0.90, wear * 0.7 + wear2 * 0.3);
float microK = dot(sw, vec3(0.34, 0.95, 0.55));
vec2 rmU1 = vRoadWorldPos.xz * 1.71;
vec2 rmU2 = vRoadWorldPos.xz * 4.37 + 0.37;
float rmGrain = (texture2D(uMicroA, rmU1).r - 0.5) * 0.62
              + (texture2D(uMicroA, rmU2).r - 0.5) * 0.38;
roadAlbedo *= mix(0.90, 1.10, wear) * mix(0.93, 1.07, rFine);
roadAlbedo *= 1.0 + rmGrain * (0.20 + 0.46 * microK);
roadAlbedo *= 1.0 - rWet * (0.10 * sw.x + 0.05 * sw.y + 0.16 * sw.z);
diffuseColor.rgb *= roadAlbedo;`)
      .replace('#include <roughnessmap_fragment>', `float roughnessFactor = roughness;
vec3 roadR = texture2D(uSurfAR, vMapUv).rgb * sw.x
           + texture2D(uSurfGR, vMapUv).rgb * sw.y
           + texture2D(uSurfMR, vMapUv).rgb * sw.z;
roughnessFactor *= roadR.g;
roughnessFactor = clamp(
  roughnessFactor * mix(0.94, 1.06, rFine) * (1.0 + rmGrain * (0.16 + 0.34 * microK))
  - rWet * (0.20 * sw.x + 0.06 * sw.y + 0.08 * sw.z),
  0.22, 1.0
);`)
      .replace('#include <normal_fragment_maps>', `
{
  vec3 nA = texture2D(uSurfAN, vMapUv).xyz * 2.0 - 1.0;
  vec3 nG = texture2D(uSurfGN, vMapUv).xyz * 2.0 - 1.0;
  vec3 nM = texture2D(uSurfMN, vMapUv).xyz * 2.0 - 1.0;
  vec3 mapN = normalize(nA * sw.x + nG * sw.y + nM * sw.z);
  mapN.xy *= normalScale;
  normal = normalize(tbn * mapN);
  vec3 rmN1 = texture2D(uMicroN, rmU1).xyz * 2.0 - 1.0;
  vec3 rmN2 = texture2D(uMicroN, rmU2).xyz * 2.0 - 1.0;
  vec2 rmT = (rmN1.xy * 0.62 + rmN2.xy * 0.38) * (0.14 + 0.56 * microK);
  normal = normalize(normal + mat3(viewMatrix) * vec3(rmT.x, 0.0, rmT.y));
}`);
  };
  _roadMat.customProgramCacheKey = () => 'road-surface-tri-blend-v1';
  return _roadMat;
}

// ---------------------------------------------------------------------------
// 公共导出 1：地表 + 赛道贴花材质
// ---------------------------------------------------------------------------
export function createTerrainMaterials() {
  const groundMaterial = new THREE.MeshStandardMaterial({
    vertexColors: true,
    roughness: 0.96,
    metalness: 0.0,
  });
  injectGroundShader(groundMaterial);
  return {
    groundMaterial,
    roadDecalMaterial: makeRoadMaterial(),
    surfaces: ROAD_SURFACES,
    update(dt) { _sharedTime.value += (dt || 0); },
  };
}

// ---------------------------------------------------------------------------
// 公共导出 2：沿 ROUTE 生成贴合地形的三材质混铺 ribbon
//   width 为“半宽”（m）：数字=固定半宽；函数(x,z)=>半宽；缺省用 routeHalfWidth。
//   opts.heightFn 建议传 terrain.heightOnMesh（双线性，与渲染网格一致）；
//   缺省回退 TrackSpec.heightAt（解析高度，差异仅厘米级）。
//   opts.track 缺省用 TrackSpec.ACTIVE_TRACK（与 ROUTE 同源）。
//   opts.surfaceBlend 过渡带总宽（m），默认 DEFAULT_SURFACE_BLEND = 2.8m。
// ---------------------------------------------------------------------------
export function createRoadRibbon(route, width, opts = {}) {
  const pts = (Array.isArray(route) && route.length >= 2) ? route : ROUTE;
  const heightFn = opts.heightFn || opts.heightOnMesh || heightAt;
  const halfWidthAt = typeof width === 'function' ? width
    : (Number.isFinite(width) ? () => width
    : (x, z) => routeHalfWidth(x, z));
  // 默认 0.006：低于泥(+0.026)/碎石(+0.03)贴花，保证它们透叠在路面上；
  // 靠 polygonOffset(-2/-2) 与地形本体(0)拉开，避免 z-fighting。
  const yOffset = Number.isFinite(opts.yOffset) ? opts.yOffset : 0.006;
  const tileLength = Number.isFinite(opts.tileLength) ? opts.tileLength : 8;
  const step = Number.isFinite(opts.step) ? opts.step : 0.9;
  const blendWidth = Number.isFinite(opts.surfaceBlend) ? Math.max(0, opts.surfaceBlend) : DEFAULT_SURFACE_BLEND;

  const track = opts.track || ACTIVE_TRACK;
  const trackLen = track && Number.isFinite(track.routeLength) && track.routeLength > 0 ? track.routeLength : 0;
  const useLocate = !!(opts.track || pts === ACTIVE_TRACK.route) && !!track && typeof track.locateRoute === 'function';

  // Catmull-Rom（centripetal）平滑中心线 —— 参数与 RailLayout.js 完全一致。
  const vecs = pts.map(p => new THREE.Vector3(p.x, 0, p.z));
  const curve = new THREE.CatmullRomCurve3(vecs, false, 'centripetal', 0.5);
  curve.arcLengthDivisions = 2400;
  const approxLen = curve.getLength();
  const N = Math.max(32, Math.ceil(approxLen / step));

  // 横向剖面关键列：[贴图 u, 横向系数(-1左 ~ +1右), 相对 y 抬升]
  // 缘石外脊抬 8.5cm；车辙略低；路拱中心 +2cm。三材质贴图按同一 U 对齐。
  const crossKeys = [
    [0.000, -1.000, 0.010],
    [0.035, -0.930, 0.085], // 左路肩外脊（抬升）
    [0.085, -0.860, 0.020], // 左路肩内缘
    [0.300, -0.400, 0.006], // 左车辙
    [0.500,  0.000, 0.020], // 路拱中心
    [0.700,  0.400, 0.006], // 右车辙
    [0.915,  0.860, 0.020], // 右路肩内缘
    [0.965,  0.930, 0.085], // 右路肩外脊（抬升）
    [1.000,  1.000, 0.010],
  ];
  // 横向细分：列距 ≤ ~1.2m，消除凸起地形从路面下方顶出的土色补丁。
  const cross = [];
  for (let k = 0; k < crossKeys.length - 1; k++) {
    const a = crossKeys[k], b = crossKeys[k + 1];
    const n = Math.max(1, Math.ceil(((b[0] - a[0]) * 24) / 1.2));
    for (let s = 0; s < n; s++) {
      const t = s / n;
      cross.push([a[0] + (b[0] - a[0]) * t, a[1] + (b[1] - a[1]) * t, a[2] + (b[2] - a[2]) * t]);
    }
  }
  cross.push(crossKeys[crossKeys.length - 1]);
  const M = cross.length;
  const positions = [], uvs = [], colors = [], weights = [], indices = [];
  const col = new THREE.Color();
  const tmpP = new THREE.Vector3(), tmpT = new THREE.Vector3();
  const locTmp = { x: 0, z: 0 };
  let dist = 0, prevX = null, prevZ = null;

  for (let i = 0; i <= N; i++) {
    const t = i / N;
    curve.getPointAt(t, tmpP);
    curve.getTangentAt(t, tmpT); tmpT.y = 0; tmpT.normalize();
    // right = forward × up = (-tz, 0, tx)
    const rx = -tmpT.z, rz = tmpT.x;
    if (prevX !== null) dist += Math.hypot(tmpP.x - prevX, tmpP.z - prevZ);
    prevX = tmpP.x; prevZ = tmpP.z;

    // 物理弧长 s：优先用 locateRoute（与车轮 sampleSurface 同一投影），否则按参数比例。
    let sAtRow = trackLen > 0 ? t * trackLen : 0;
    if (useLocate && trackLen > 0) {
      try {
        const loc = track.locateRoute(tmpP.x, tmpP.z);
        if (loc && Number.isFinite(loc.s)) sAtRow = clampNum(loc.s, 0, trackLen);
      } catch {
        sAtRow = t * trackLen;
      }
    }
    let wA = 1, wG = 0, wM = 0;
    if (trackLen > 0) {
      const w = surfaceWeightsAtS(track, sAtRow, blendWidth);
      wA = w.asphalt; wG = w.gravel; wM = w.mud;
    }

    const hw = halfWidthAt(tmpP.x, tmpP.z);
    for (let j = 0; j < M; j++) {
      const [u, off, extraY] = cross[j];
      // 钳制到地形平面内，避免边缘采到 heightAt 的 -40 哨兵值
      const x = Math.max(-HALF + 0.5, Math.min(HALF - 0.5, tmpP.x + rx * off * hw));
      const z = Math.max(-HALF + 0.5, Math.min(HALF - 0.5, tmpP.z + rz * off * hw));
      const y = heightFn(x, z) + yOffset + extraY;
      positions.push(x, y, z);
      uvs.push(u, dist / tileLength);
      roadVertexColor(x, z, col);
      colors.push(col.r, col.g, col.b);
      weights.push(wA, wG, wM);
    }
  }
  for (let i = 0; i < N; i++) {
    for (let j = 0; j < M - 1; j++) {
      const a = i * M + j, b = a + 1, cc = (i + 1) * M + j, d = cc + 1;
      indices.push(a, b, cc, b, d, cc);
    }
  }

  const geo = new THREE.BufferGeometry();
  geo.setAttribute('position', new THREE.Float32BufferAttribute(positions, 3));
  geo.setAttribute('uv', new THREE.Float32BufferAttribute(uvs, 2));
  geo.setAttribute('color', new THREE.Float32BufferAttribute(colors, 3));
  geo.setAttribute('aSurfaceW', new THREE.Float32BufferAttribute(weights, 3));
  geo.setIndex(indices);
  geo.computeVertexNormals();
  geo.computeBoundingSphere();

  const mesh = new THREE.Mesh(geo, opts.material || makeRoadMaterial());
  mesh.name = 'road-ribbon';
  mesh.receiveShadow = true;
  mesh.renderOrder = 0; // 与地形同层；透明 patch 贴花(renderOrder 2+)随后叠加
  return mesh;
}
