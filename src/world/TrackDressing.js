// ============================================================================
// TrackDressing.js — 赛道两侧环境布景（由 TrackLayout 布局规范驱动，不再随机撒点）
// ----------------------------------------------------------------------------
// 所有摆放都来自 ./TrackLayout.js（纯数据）：
//   · SPECTATOR_STANDS  看台踏板（grandstand）/ 观众坡隔离栏（bank）——观众由 Crowd.js 入座
//   · SIGN_SITES        赞助商牌 / 距离牌 200·100·50m / 减速牌 40·60 / 弯道箭头牌 /
//                       CAUTION / JUMP / SPECTATORS 观众区牌 + START 起点拱门
//   · POLE_SITES        牌柱 / 旗杆 / 隔离栏立柱（flagPoles 批次）
//   · FLAG_SITES        起点·终点旗阵与观众坡端旗（GPU 摆动）
//   · TYRE_STACKS       弯道外侧轮胎墙 + 跳台唇两侧轮胎垛
//   · CONE_SITES        危险段导流锥桶 / 窄段收口
//   · PROP_KITS         维修区（备用轮胎/油桶/木箱）与弯道·危险段裁判位（工具箱/油桶）
//   · TENT_SITES / LIGHT_POLES  看台后方维修帐篷与照明灯柱
//   · ROAD_DECALS       路面中间的速度参照物（贴地平面，无碰撞）：
//                       导向箭头 / 转向箭头 / 发车格 / START / 终点格纹 / 减速横杠 / 刹车痕
//   · 自然散景（碎石/草斑/灌木）沿路侧随机，但会避开看台、帐篷、道具/牌板/轮胎与水面。
//
// 全部 InstancedMesh 批处理 + 每帧按相机距离场重排可见实例；贴图全部 CanvasTexture 程序化生成。
// API: createTrackDressing(terrain, opts) -> { group, update(dt, cameraPos), dispose(), count, drawCalls, batches }
// ============================================================================

import * as THREE from 'three';
import { PATCHES, distanceToRoute, HALF } from './TrackSpec.js';
import { createBushAssets } from './Trees.js';
import {
  RAIL_OFFSET, RAIL_EDGE_MARGIN, ROAD_LEN, STAND, SIGN_ATLAS, DECAL_ATLAS, DECAL_CELLS,
  SPECTATOR_STANDS, SIGN_SITES, POLE_SITES, FLAG_SITES, FLAG_COLORS, TYRE_STACKS, CONE_SITES,
  PROP_KITS, TENT_SITES, LIGHT_POLES, ROAD_DECALS, SCATTER_EXCLUSIONS,
  roadside, ribbonClearance, clearOK,
} from './TrackLayout.js';
import { createRaceElements } from './RaceElements.js';

const TAU = Math.PI * 2;

function mulberry32(seed) {
  return function () {
    seed |= 0; seed = (seed + 0x6D2B79F5) | 0;
    let t = Math.imul(seed ^ (seed >>> 15), 1 | seed);
    t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

// ---------------------------------------------------------------------------
// 程序化道具贴图（track-premium）：木箱 / 看台木板 / 油桶 —— 全部 CanvasTexture，零外部资源。
// 贴图本身用中性偏亮的木色/浅灰漆色，实例色（instanceColor）在其上做色调乘算 → 同一张贴图
// 可复用出多种木料/漆色，同时保留木纹、钉头、锈迹、泥污等细节。
// ---------------------------------------------------------------------------
function canvasTex(w, h, repeat = true) {
  const cv = document.createElement('canvas');
  cv.width = w; cv.height = h;
  return { cv, ctx: cv.getContext('2d') };
}
function finishTex(cv, repeat, aniso = 4) {
  const t = new THREE.CanvasTexture(cv);
  t.colorSpace = THREE.SRGBColorSpace;
  t.anisotropy = aniso;
  if (repeat) t.wrapS = t.wrapT = THREE.RepeatWrapping;
  return t;
}

// 木箱：4 块竖板 + 上下横档 + 钉头 + 木节 + 底部泥渍 + 磨损边。
function woodCrateTexture() {
  const S = 256;
  const { cv, ctx } = canvasTex(S, S);
  const rnd = mulberry32(31337);
  for (let b = 0; b < 4; b++) {
    const x0 = b * 64;
    const base = 168 + rnd() * 26;
    ctx.fillStyle = `rgb(${base | 0},${(base * 0.84) | 0},${(base * 0.64) | 0})`;
    ctx.fillRect(x0, 0, 64, S);
    for (let k = 0; k < 46; k++) {          // 竖向木纹（微弯细线）
      const gx = x0 + rnd() * 64, amp = 1 + rnd() * 3, ph = rnd() * 6.283, dark = rnd() > 0.4;
      ctx.strokeStyle = dark ? `rgba(70,44,22,${(0.06 + rnd() * 0.16).toFixed(3)})` : `rgba(236,206,160,${(0.04 + rnd() * 0.10).toFixed(3)})`;
      ctx.lineWidth = 0.6 + rnd() * 1.4;
      ctx.beginPath();
      for (let y = 0; y <= S; y += 8) { const X = gx + Math.sin(y * 0.045 + ph) * amp; y ? ctx.lineTo(X, y) : ctx.moveTo(X, y); }
      ctx.stroke();
    }
    ctx.fillStyle = 'rgba(30,18,8,0.66)'; ctx.fillRect(x0, 0, 2.5, S);      // 板缝
    ctx.fillStyle = 'rgba(255,230,190,0.12)'; ctx.fillRect(x0 + 3, 0, 1.5, S);
    if (rnd() > 0.35) {                       // 木节
      const kx = x0 + 14 + rnd() * 36, ky = 30 + rnd() * 196;
      const g = ctx.createRadialGradient(kx, ky, 0, kx, ky, 9);
      g.addColorStop(0, 'rgba(60,36,16,0.75)'); g.addColorStop(0.5, 'rgba(96,62,30,0.4)'); g.addColorStop(1, 'rgba(96,62,30,0)');
      ctx.fillStyle = g; ctx.beginPath(); ctx.ellipse(kx, ky, 6, 9, 0, 0, 6.283); ctx.fill();
    }
  }
  // 上下横档 + 钉头
  for (const y0 of [0, S - 34]) {
    const g = ctx.createLinearGradient(0, y0, 0, y0 + 34);
    g.addColorStop(0, 'rgba(96,64,34,0.55)'); g.addColorStop(0.25, 'rgba(96,64,34,0.12)'); g.addColorStop(0.75, 'rgba(96,64,34,0.12)'); g.addColorStop(1, 'rgba(40,24,10,0.6)');
    ctx.fillStyle = g; ctx.fillRect(0, y0, S, 34);
    ctx.fillStyle = 'rgba(26,16,8,0.7)'; ctx.fillRect(0, y0 === 0 ? 33 : y0 - 1, S, 2);
    for (let k = 0; k < 4; k++) {
      const nx = 32 + k * 64, ny = y0 + 17;
      ctx.fillStyle = 'rgba(26,26,28,0.85)'; ctx.beginPath(); ctx.arc(nx, ny, 4.2, 0, 6.283); ctx.fill();
      ctx.fillStyle = 'rgba(190,196,200,0.6)'; ctx.beginPath(); ctx.arc(nx - 1.2, ny - 1.2, 1.7, 0, 6.283); ctx.fill();
    }
  }
  // 旧化：底部泥渍、边缘磨损、污斑
  const gg = ctx.createLinearGradient(0, S * 0.6, 0, S);
  gg.addColorStop(0, 'rgba(30,20,12,0)'); gg.addColorStop(1, 'rgba(30,20,12,0.42)');
  ctx.fillStyle = gg; ctx.fillRect(0, 0, S, S);
  ctx.strokeStyle = 'rgba(28,18,10,0.5)'; ctx.lineWidth = 4; ctx.strokeRect(2, 2, S - 4, S - 4);
  for (let k = 0; k < 60; k++) { ctx.fillStyle = `rgba(40,26,14,${(0.04 + rnd() * 0.1).toFixed(3)})`; ctx.beginPath(); ctx.arc(rnd() * S, rnd() * S, 2 + rnd() * 10, 0, 6.283); ctx.fill(); }
  return finishTex(cv, true);
}

// 看台踏板：沿长度方向 8 块木板（顺纹木纹、板缝、钉头、踩踏磨亮带、前沿积灰）。
function woodPlankTexture() {
  const W = 512, H = 128;
  const { cv, ctx } = canvasTex(W, H);
  const rnd = mulberry32(41414);
  const N = 8, bw = W / N;
  for (let b = 0; b < N; b++) {
    const x0 = b * bw;
    const base = 150 + rnd() * 34;
    ctx.fillStyle = `rgb(${base | 0},${(base * 0.80) | 0},${(base * 0.60) | 0})`;
    ctx.fillRect(x0, 0, bw, H);
    for (let k = 0; k < 26; k++) {
      const gy = rnd() * H, amp = 1 + rnd() * 2.5, ph = rnd() * 6.283;
      ctx.strokeStyle = rnd() > 0.42 ? `rgba(66,42,22,${(0.07 + rnd() * 0.16).toFixed(3)})` : `rgba(240,214,170,${(0.04 + rnd() * 0.10).toFixed(3)})`;
      ctx.lineWidth = 0.6 + rnd() * 1.6;
      ctx.beginPath();
      for (let x = x0; x <= x0 + bw + 2; x += 8) { const Y = gy + Math.sin(x * 0.03 + ph) * amp; x === x0 ? ctx.moveTo(x, Y) : ctx.lineTo(x, Y); }
      ctx.stroke();
    }
    ctx.fillStyle = 'rgba(24,14,8,0.72)'; ctx.fillRect(x0, 0, 3, H);
    ctx.fillStyle = 'rgba(255,236,200,0.14)'; ctx.fillRect(x0 + 3.5, 0, 2, H);
    for (const nx of [x0 + 10, x0 + bw - 10]) {
      ctx.fillStyle = 'rgba(24,26,28,0.85)'; ctx.beginPath(); ctx.arc(nx, H * 0.5, 4, 0, 6.283); ctx.fill();
      ctx.fillStyle = 'rgba(190,198,204,0.5)'; ctx.beginPath(); ctx.arc(nx - 1.2, H * 0.5 - 1.2, 1.6, 0, 6.283); ctx.fill();
    }
  }
  const g = ctx.createLinearGradient(0, 0, 0, H);
  g.addColorStop(0, 'rgba(20,14,10,0.42)'); g.addColorStop(0.18, 'rgba(20,14,10,0.08)'); g.addColorStop(0.5, 'rgba(255,232,196,0.10)'); g.addColorStop(0.85, 'rgba(20,14,10,0.10)'); g.addColorStop(1, 'rgba(20,14,10,0.5)');
  ctx.fillStyle = g; ctx.fillRect(0, 0, W, H);
  for (let k = 0; k < 90; k++) { ctx.fillStyle = `rgba(30,20,12,${(0.04 + rnd() * 0.1).toFixed(3)})`; ctx.fillRect(rnd() * W, rnd() * H, 6 + rnd() * 40, 1 + rnd() * 4); }
  return finishTex(cv, true);
}

// 油桶：中性浅灰漆面（乘以实例色 → 做旧红/蓝漆桶）+ 滚压箍 + 卷边 + 掉漆锈迹 + 锈水竖痕 + 底部泥污。
// canvas 顶 = 桶顶（CylinderGeometry 侧面 v=1 在顶部，CanvasTexture flipY 默认 true）。
function barrelTexture() {
  const S = 256;
  const { cv, ctx } = canvasTex(S, S);
  const rnd = mulberry32(27182);
  const g = ctx.createLinearGradient(0, 0, 0, S);
  g.addColorStop(0.00, 'rgb(226,222,214)');
  g.addColorStop(0.10, 'rgb(204,200,192)');
  g.addColorStop(0.48, 'rgb(186,182,174)');
  g.addColorStop(0.80, 'rgb(164,158,148)');
  g.addColorStop(1.00, 'rgb(118,110,100)');
  ctx.fillStyle = g; ctx.fillRect(0, 0, S, S);
  for (const y of [S * 0.30, S * 0.68]) {          // 两道滚压箍
    ctx.fillStyle = 'rgba(255,250,240,0.30)'; ctx.fillRect(0, y - 5, S, 3);
    ctx.fillStyle = 'rgba(20,16,12,0.34)'; ctx.fillRect(0, y + 2, S, 5);
  }
  ctx.fillStyle = 'rgba(255,248,236,0.34)'; ctx.fillRect(0, 6, S, 5);
  ctx.fillStyle = 'rgba(18,14,10,0.55)'; ctx.fillRect(0, 0, S, 5);
  ctx.fillStyle = 'rgba(18,14,10,0.6)'; ctx.fillRect(0, S - 8, S, 8);
  for (let k = 0; k < 26; k++) {                    // 掉漆露铁 + 锈斑
    const x = rnd() * S, y = S * (0.55 + rnd() * 0.45), r = 4 + rnd() * 16;
    const gg = ctx.createRadialGradient(x, y, 0, x, y, r);
    gg.addColorStop(0, `rgba(104,62,34,${(0.35 + rnd() * 0.4).toFixed(3)})`); gg.addColorStop(0.6, `rgba(124,76,42,${(0.2 + rnd() * 0.2).toFixed(3)})`); gg.addColorStop(1, 'rgba(120,72,40,0)');
    ctx.fillStyle = gg; ctx.beginPath(); ctx.ellipse(x, y, r * 0.8, r * 1.2, 0, 0, 6.283); ctx.fill();
  }
  for (let k = 0; k < 30; k++) {                    // 竖向锈水痕
    const x = rnd() * S, y = rnd() * S * 0.5, h = 30 + rnd() * 90;
    const gg = ctx.createLinearGradient(0, y, 0, y + h);
    gg.addColorStop(0, `rgba(112,66,36,${(0.18 + rnd() * 0.22).toFixed(3)})`); gg.addColorStop(1, 'rgba(112,66,36,0)');
    ctx.fillStyle = gg; ctx.fillRect(x, y, 1 + rnd() * 2.5, h);
  }
  for (let k = 0; k < 120; k++) { ctx.fillStyle = `rgba(26,20,14,${(0.04 + rnd() * 0.12).toFixed(3)})`; ctx.fillRect(rnd() * S, rnd() * S, 1 + rnd() * 3, 4 + rnd() * 26); }
  const gg2 = ctx.createLinearGradient(0, S * 0.72, 0, S);
  gg2.addColorStop(0, 'rgba(28,20,14,0)'); gg2.addColorStop(1, 'rgba(28,20,14,0.55)');
  ctx.fillStyle = gg2; ctx.fillRect(0, 0, S, S);
  return finishTex(cv, true);
}

// ---------------------------------------------------------------------------
// 几何合并工具：把若干带变换的子几何烘焙成一个非索引 BufferGeometry（带逐顶点 color）
// ---------------------------------------------------------------------------
function mergeParts(parts) {
  const pos = [], nor = [], col = [];
  const _m = new THREE.Matrix4(), _nm = new THREE.Matrix3();
  const _v = new THREE.Vector3(), _n = new THREE.Vector3();
  const _q = new THREE.Quaternion(), _e = new THREE.Euler();
  for (const part of parts) {
    const src = part.geo;
    const g = src.index ? src.toNonIndexed() : src;
    const gp = g.attributes.position, gn = g.attributes.normal;
    const p = part.p || [0, 0, 0], r = part.r || [0, 0, 0], s = part.s || [1, 1, 1];
    _m.compose(new THREE.Vector3(p[0], p[1], p[2]), _q.setFromEuler(_e.set(r[0], r[1], r[2])), new THREE.Vector3(s[0], s[1], s[2]));
    _nm.getNormalMatrix(_m);
    const c = new THREE.Color(part.color ?? 0xffffff);
    for (let i = 0; i < gp.count; i++) {
      _v.fromBufferAttribute(gp, i).applyMatrix4(_m);
      _n.fromBufferAttribute(gn, i).applyMatrix3(_nm).normalize();
      pos.push(_v.x, _v.y, _v.z);
      nor.push(_n.x, _n.y, _n.z);
      col.push(c.r, c.g, c.b);
    }
    if (g !== src) g.dispose();
    src.dispose();
  }
  const out = new THREE.BufferGeometry();
  out.setAttribute('position', new THREE.Float32BufferAttribute(pos, 3));
  out.setAttribute('normal', new THREE.Float32BufferAttribute(nor, 3));
  out.setAttribute('color', new THREE.Float32BufferAttribute(col, 3));
  out.computeBoundingSphere();
  return out;
}

// ---------------------------------------------------------------------------
// 旗帜：顶点沿 u 方向正弦摆动（GPU），实例相位驱动，零 CPU 成本。
// ---------------------------------------------------------------------------
function flagGeometry() {
  const g = new THREE.PlaneGeometry(1.35, 0.8, 6, 1);
  g.translate(0.675, 0, 0); // 左边缘为旗杆轴心
  const p = g.attributes.position, aU = new Float32Array(p.count);
  for (let i = 0; i < p.count; i++) aU[i] = p.getX(i) / 1.35;
  g.setAttribute('aU', new THREE.Float32BufferAttribute(aU, 1));
  return g;
}
function flagMaterial(uTime) {
  // 颜色走 instanceColor（USE_INSTANCING_COLOR），几何本身无 color 属性，因此不能开 vertexColors。
  const mat = new THREE.MeshStandardMaterial({ roughness: 0.9, side: THREE.DoubleSide, flatShading: true });
  mat.onBeforeCompile = (shader) => {
    shader.uniforms.uTime = uTime;
    shader.vertexShader = shader.vertexShader
      .replace('#include <common>', '#include <common>\nuniform float uTime; attribute float aPhase; attribute float aU;')
      .replace('#include <begin_vertex>', '#include <begin_vertex>\n transformed.z += sin(uTime * 4.0 + aU * 3.0 + aPhase) * 0.22 * aU;');
  };
  mat.customProgramCacheKey = () => 'tdFlag_v1';
  return mat;
}

// ---------------------------------------------------------------------------
// 牌板图集 4×4：赞助商(0-3) / 箭头 右·左(4,5) / 距离 200·100·50(6,7,8) / START(9) /
//             CAUTION(10) / FINISH(11) / SPECTATORS(12) / JUMP(13) / 减速 40·60(14,15)
// ---------------------------------------------------------------------------
function signAtlas() {
  const CW = SIGN_ATLAS.cellW, CH = SIGN_ATLAS.cellH, COLS = SIGN_ATLAS.cols, ROWS = SIGN_ATLAS.rows;
  const cv = document.createElement('canvas');
  cv.width = CW * COLS; cv.height = CH * ROWS;
  const ctx = cv.getContext('2d');
  // 高级克制配色：哑光石墨喷漆铝板 + 暖白字 + 降饱和的赛事强调色（去掉霓虹青/荧光绿/纯红描边）。
  const cells = [
    { t: 'APEX RACING', s: 'OFFICIAL SPONSOR', a: '#b84a3a' },
    { t: 'NITRO', s: 'TURBO SYSTEMS', a: '#cf9a2e' },
    { t: 'GRIP-X', s: 'RACING TIRES', a: '#7ea6b8' },
    { t: 'VOLT', s: 'ENERGY DRINK', a: '#5f9468' },
    { t: '»»', s: 'KEEP  RIGHT', a: '#d9a83a' },
    { t: '««', s: 'KEEP  LEFT', a: '#d9a83a' },
    { t: '200 m', s: 'TO TURN', a: '#d8d2c2' },
    { t: '100 m', s: 'TO TURN', a: '#d8d2c2' },
    { t: '50 m', s: 'BRAKE NOW', a: '#d9a83a' },
    { t: 'START', s: 'SPECIAL STAGE', a: '#c9a24a' },
    { t: '!', s: 'CAUTION', a: '#d4812e' },
    { t: 'FINISH', s: 'LAST LAP', a: '#d8d2c2' },
    { t: 'SPECTATORS', s: 'SAFETY ZONE', a: '#6d9dc4' },
    { t: 'JUMP', s: 'CAUTION', a: '#cf9a2e' },
    { t: '40', s: 'SLOW · HAIRPIN', a: '#cc4a3a' },
    { t: '60', s: 'SLOW · CAUTION', a: '#d4812e' },
  ];
  const font = '"Arial Narrow", "Arial", "Microsoft YaHei", sans-serif';
  const rnd = mulberry32(90210);
  for (let k = 0; k < cells.length; k++) {
    const ox = (k % COLS) * CW, oy = Math.floor(k / COLS) * CH, d = cells[k];
    ctx.save(); ctx.translate(ox, oy);
    // 哑光石墨底 + 垂直光比（上受光、下压暗）
    const bg = ctx.createLinearGradient(0, 0, 0, CH);
    bg.addColorStop(0, '#262c32'); bg.addColorStop(0.55, '#1b2025'); bg.addColorStop(1, '#12161a');
    ctx.fillStyle = bg; ctx.fillRect(0, 0, CW, CH);
    // 拉丝铝纹
    for (let i = 0; i < 46; i++) { ctx.fillStyle = `rgba(255,255,255,${(0.012 + rnd() * 0.022).toFixed(3)})`; ctx.fillRect(rnd() * CW, rnd() * CH, 8 + rnd() * 46, 1); }
    // 细钢双线边框
    ctx.strokeStyle = 'rgba(150,160,168,0.50)'; ctx.lineWidth = 2.5; ctx.strokeRect(5, 5, CW - 10, CH - 10);
    ctx.strokeStyle = 'rgba(0,0,0,0.55)'; ctx.lineWidth = 2; ctx.strokeRect(9, 9, CW - 18, CH - 18);
    // 左侧强调色条（窄）
    ctx.fillStyle = d.a; ctx.fillRect(20, 22, 6, CH - 44);
    // 文字：投影 + 暖白主字 + 强调色副字
    ctx.textAlign = 'center'; ctx.textBaseline = 'middle';
    const big = d.t.length > 7 ? 42 : (d.t.length > 2 ? 56 : 70);
    ctx.font = `bold ${big}px ${font}`;
    ctx.fillStyle = 'rgba(0,0,0,0.70)'; ctx.fillText(d.t, CW / 2 + 8, CH * 0.42 + 2);
    ctx.fillStyle = '#ece8dd'; ctx.fillText(d.t, CW / 2 + 6, CH * 0.42);
    ctx.font = `bold ${d.s.length > 12 ? 20 : 25}px ${font}`;
    ctx.fillStyle = 'rgba(0,0,0,0.65)'; ctx.fillText(d.s, CW / 2 + 7, CH * 0.76 + 1.5);
    ctx.fillStyle = d.a; ctx.fillText(d.s, CW / 2 + 5, CH * 0.76);
    // 四角铆钉
    for (const [rx, ry] of [[15, 15], [CW - 15, 15], [15, CH - 15], [CW - 15, CH - 15]]) {
      ctx.fillStyle = 'rgba(0,0,0,0.6)'; ctx.beginPath(); ctx.arc(rx + 1, ry + 1.5, 2.8, 0, TAU); ctx.fill();
      ctx.fillStyle = '#8d959b'; ctx.beginPath(); ctx.arc(rx, ry, 2.4, 0, TAU); ctx.fill();
    }
    // 旧化：污渍颗粒 + 下部积灰
    for (let i = 0; i < 60; i++) { ctx.fillStyle = `rgba(18,16,12,${(0.03 + rnd() * 0.06).toFixed(3)})`; ctx.fillRect(rnd() * CW, rnd() * CH, 1 + rnd() * 4, 1 + rnd() * 2); }
    const sg = ctx.createLinearGradient(0, CH * 0.75, 0, CH);
    sg.addColorStop(0, 'rgba(14,12,10,0)'); sg.addColorStop(1, 'rgba(14,12,10,0.34)');
    ctx.fillStyle = sg; ctx.fillRect(0, 0, CW, CH);
    ctx.restore();
  }
  const tex = new THREE.CanvasTexture(cv);
  tex.colorSpace = THREE.SRGBColorSpace;
  tex.flipY = false;
  tex.anisotropy = 8;
  tex.magFilter = THREE.LinearFilter;
  tex.minFilter = THREE.LinearMipmapLinearFilter;
  return { tex, cols: COLS, rows: ROWS, count: cells.length };
}
// 通用图集材质：按实例属性 aCell 选取 图集单元（牌板与路面贴花共用这套映射）
// visual-contrast：牌板是 DoubleSide 平面，从背面看时 uv.x 反向 → 文字镜像。这里在片元里用
// gl_FrontFacing 判断背面，并在"当前图集单元内"水平翻转采样，任意方向看到的文字都是正的。
// （路面贴花始终正面朝上，不受影响。）
function atlasMaterial(atlas, extra = {}, cacheKey = 'tdAtlas_v2', lit = false, selfLit = 0) {
  // lit=true → 受光 PBR 材质（牌板/贴花接受日光、阴影与环境反射）；否则保留 unlit（若有需要）。
  // selfLit：受光材质上叠加的弱自发光（× 反照率），仅用于牌板背光时保持可读，不产生荧光感。
  const base = lit
    ? { map: atlas.tex, side: THREE.DoubleSide, fog: true, roughness: 0.52, metalness: 0.18, envMapIntensity: 0.85, ...extra }
    : { map: atlas.tex, side: THREE.DoubleSide, fog: true, ...extra };
  const mat = lit ? new THREE.MeshStandardMaterial(base) : new THREE.MeshBasicMaterial(base);
  mat.onBeforeCompile = (shader) => {
    shader.vertexShader = shader.vertexShader
      .replace('#include <common>', '#include <common>\nattribute float aCell;\nvarying float vCellIdx;')
      .replace('#include <uv_vertex>', `#include <uv_vertex>
        float _c = mod(aCell, ${atlas.cols}.0);
        float _r = floor(aCell / ${atlas.cols}.0);
        vCellIdx = _c;
        vMapUv = vec2((_c + uv.x) / ${atlas.cols}.0, (_r + (1.0 - uv.y)) / ${atlas.rows}.0);
      `);
    shader.fragmentShader = shader.fragmentShader
      .replace('#include <common>', '#include <common>\nvarying float vCellIdx;\nuniform float uSelfLit;')
      .replace('#include <map_fragment>', `
#ifdef USE_MAP
  vec2 _atlasUv = vMapUv;
  if (!gl_FrontFacing) _atlasUv.x = (2.0 * vCellIdx + 1.0) / ${atlas.cols}.0 - _atlasUv.x;
  diffuseColor *= texture2D(map, _atlasUv);
#endif
`);
    if (lit) {
      shader.uniforms.uSelfLit = { value: selfLit };
      shader.fragmentShader = shader.fragmentShader.replace('#include <emissivemap_fragment>', `#include <emissivemap_fragment>
totalEmissiveRadiance += diffuseColor.rgb * uSelfLit;`);
    }
  };
  mat.customProgramCacheKey = () => cacheKey;
  return mat;
}

// ---------------------------------------------------------------------------
// 路面贴花图集 4×2（256² 单元，透明背景；贴图上方 = 前进方向）
//   0 导向箭头 · 1 左转箭头 · 2 右转箭头 · 3 发车格 · 4 终点格纹 · 5 START · 6 刹车痕 · 7 减速横杠
// ---------------------------------------------------------------------------
function decalAtlas() {
  const S = DECAL_ATLAS.cell, COLS = DECAL_ATLAS.cols, ROWS = DECAL_ATLAS.rows;
  const cv = document.createElement('canvas');
  cv.width = S * COLS; cv.height = S * ROWS;
  const ctx = cv.getContext('2d');
  const rnd = mulberry32(4711);
  const at = (k, fn) => { ctx.save(); ctx.translate((k % COLS) * S, Math.floor(k / COLS) * S); fn(); ctx.restore(); };

  // 漆画三连箭头（canvas 上方 = 前进方向）
  const paintChevrons = (rot) => {
    ctx.save(); ctx.translate(S / 2, S / 2); ctx.rotate(rot);
    ctx.strokeStyle = 'rgba(230,221,202,0.80)'; ctx.lineCap = 'butt'; ctx.lineJoin = 'miter';
    for (let k = 0; k < 3; k++) {
      const ay = -S * 0.30 + k * S * 0.245;      // 箭头尖端
      const half = S * 0.255, drop = S * 0.20;
      ctx.lineWidth = S * 0.078; ctx.globalAlpha = 1.0 - k * 0.12;
      ctx.beginPath(); ctx.moveTo(-half, ay + drop); ctx.lineTo(0, ay); ctx.lineTo(half, ay + drop); ctx.stroke();
    }
    ctx.restore();
  };
  at(DECAL_CELLS.ARROW, () => paintChevrons(0));
  at(DECAL_CELLS.ARROW_L, () => paintChevrons(-0.62));
  at(DECAL_CELLS.ARROW_R, () => paintChevrons(0.62));

  // 发车格：F1 式「⊓」发车框
  at(DECAL_CELLS.GRID, () => {
    ctx.strokeStyle = 'rgba(228,220,202,0.80)'; ctx.lineCap = 'butt'; ctx.lineJoin = 'miter';
    ctx.lineWidth = S * 0.05;
    ctx.beginPath();
    ctx.moveTo(S * 0.20, S * 0.62); ctx.lineTo(S * 0.20, S * 0.22); ctx.lineTo(S * 0.80, S * 0.22); ctx.lineTo(S * 0.80, S * 0.62);
    ctx.stroke();
    ctx.lineWidth = S * 0.03; ctx.strokeStyle = 'rgba(228,220,202,0.60)';
    ctx.beginPath(); ctx.moveTo(S * 0.34, S * 0.32); ctx.lineTo(S * 0.66, S * 0.32); ctx.stroke();
  });

  // 终点格纹：8 列 × 2 行 黑白格
  at(DECAL_CELLS.CHECKER, () => {
    const x0 = S * 0.02, y0 = S * 0.16, cw = (S * 0.96) / 8, ch = S * 0.34;
    for (let r = 0; r < 2; r++) for (let c = 0; c < 8; c++) {
      ctx.fillStyle = ((r + c) % 2 === 0) ? 'rgba(232,228,218,0.92)' : 'rgba(16,16,19,0.94)';
      ctx.fillRect(x0 + c * cw, y0 + r * ch, cw, ch);
    }
  });

  // START 字 + 底线
  at(DECAL_CELLS.START, () => {
    ctx.fillStyle = 'rgba(228,222,206,0.86)';
    ctx.textAlign = 'center'; ctx.textBaseline = 'middle';
    ctx.font = `900 ${S * 0.40}px "Arial Black", Impact, "Microsoft YaHei", sans-serif`;
    ctx.save(); ctx.translate(S / 2, S * 0.44); ctx.scale(1.28, 0.92); ctx.fillText('START', 0, 0); ctx.restore();
    ctx.fillRect(S * 0.04, S * 0.70, S * 0.92, S * 0.075);
  });

  // 刹车痕：双条深色胎印，边缘噪点 + 两端渐隐
  at(DECAL_CELLS.SKID, () => {
    const grad = ctx.createLinearGradient(0, 0, 0, S);
    grad.addColorStop(0.0, 'rgba(0,0,0,0)'); grad.addColorStop(0.10, 'rgba(0,0,0,1)');
    grad.addColorStop(0.88, 'rgba(0,0,0,1)'); grad.addColorStop(1.0, 'rgba(0,0,0,0)');
    // 用全局渐隐遮罩：先画到临时层再合成
    const tmp = document.createElement('canvas'); tmp.width = tmp.height = S;
    const t = tmp.getContext('2d');
    for (const cx of [S * 0.285, S * 0.715]) {
      // 实心胎印带
      t.fillStyle = 'rgba(18,13,10,0.46)';
      t.fillRect(cx - S * 0.078, S * 0.05, S * 0.156, S * 0.90);
      // 横向花纹噪点
      for (let i = 0; i < 130; i++) {
        const a = S * 0.05 + rnd() * S * 0.90;
        const w = S * (0.05 + rnd() * 0.11), h = S * (0.012 + rnd() * 0.03);
        t.fillStyle = `rgba(${rnd() > 0.5 ? '8,6,4' : '58,44,32'},${0.10 + rnd() * 0.22})`;
        t.fillRect(cx - w / 2 + (rnd() - 0.5) * S * 0.07, a, w, h);
      }
    }
    t.globalCompositeOperation = 'destination-in';
    t.fillStyle = grad; t.fillRect(0, 0, S, S);
    ctx.drawImage(tmp, 0, 0);
  });

  // 减速横杠：三条琥珀色横向圆角条
  at(DECAL_CELLS.BRAKE, () => {
    for (const cy of [S * 0.26, S * 0.5, S * 0.74]) {
      ctx.fillStyle = 'rgba(210,146,52,0.84)';
      const w = S * 0.86, h = S * 0.085, x = (S - w) / 2, y = cy - h / 2, r = h / 2;
      ctx.beginPath();
      ctx.moveTo(x + r, y); ctx.lineTo(x + w - r, y); ctx.arc(x + w - r, y + r, r, -Math.PI / 2, Math.PI / 2);
      ctx.lineTo(x + r, y + h); ctx.arc(x + r, y + r, r, Math.PI / 2, Math.PI * 1.5); ctx.closePath(); ctx.fill();
    }
  });

  const tex = new THREE.CanvasTexture(cv);
  tex.colorSpace = THREE.SRGBColorSpace;
  tex.flipY = false;
  tex.anisotropy = 8;
  tex.magFilter = THREE.LinearFilter;
  tex.minFilter = THREE.LinearMipmapLinearFilter;
  return { tex, cols: COLS, rows: ROWS, count: COLS * ROWS };
}

// ---------------------------------------------------------------------------
// 油桶 / 锥桶 / 灯柱（油桶现在直接用 CylinderGeometry + barrelTexture，不再需要逐顶点上色）
// ---------------------------------------------------------------------------
function coneGeometry() {
  const g = new THREE.ConeGeometry(0.3, 0.85, 10, 3);
  const p = g.attributes.position, c = new Float32Array(p.count * 3);
  for (let i = 0; i < p.count; i++) {
    const y = p.getY(i);
    const band = (y > -0.05 && y < 0.14) ? [0.84, 0.83, 0.80] : [0.86, 0.38, 0.10];  // 做旧反光带 + 降饱和橙
    c[i * 3] = band[0]; c[i * 3 + 1] = band[1]; c[i * 3 + 2] = band[2];
  }
  g.setAttribute('color', new THREE.Float32BufferAttribute(c, 3));
  return g;
}
function lightPoleGeometry() {
  return mergeParts([
    { geo: new THREE.CylinderGeometry(0.085, 0.13, 7, 7), p: [0, 3.5, 0], color: 0x7c8792 },
    { geo: new THREE.BoxGeometry(1.05, 0.22, 0.4), p: [0, 7.05, 0], color: 0xffe6b0 },
  ]);
}

// ---------------------------------------------------------------------------
// 主入口
// ---------------------------------------------------------------------------
export function createTrackDressing(terrain, opts = {}) {
  const rnd = mulberry32(opts.seed ?? 20261219);
  const density = opts.density ?? 1;
  const cullDistance = opts.cullDistance ?? 200;
  const cull2 = cullDistance * cullDistance;
  const group = new THREE.Group();
  group.name = 'TrackDressing';

  const disposables = [];
  const batches = [];
  const uTime = { value: 0 };
  const dummy = new THREE.Object3D();

  function mat(x, y, z, ry, sx, sy, sz, rx = 0, rz = 0) {
    dummy.position.set(x, y, z);
    dummy.rotation.set(rx, ry, rz);
    dummy.scale.set(sx, sy, sz);
    dummy.updateMatrix();
    return dummy.matrix.clone();
  }
  const ground = (x, z) => terrain.heightOnMesh(x, z);

  // 各类实例收集器
  const B = {
    barrels: [], crates: [], tires: [], smallBoxes: [], cones: [], stands: [], railBars: [], posts: [],
    signs: [], signFrames: [], flags: [], gravel: [], grass: [], tents: [], lightPoles: [], shrubA: [], shrubB: [], decals: [],
  };
  const push = (key, x, z, matrix, extra) => B[key].push(Object.assign({ x, z, m: matrix }, extra || {}));

  // track-premium 配色：做旧氧化铁红 / 钢蓝 / 自然松木 / 哑光赛事旗色（全部去荧光、降饱和）。
  // WOOD 作为实例色乘在木箱/木板贴图上，取偏暖的浅木色。
  const RED = [0xb5462f, 0xa93f2c, 0x9e3b2e];
  const BLUE = [0x35617f, 0x2f5876, 0x3b6a88];
  const WOOD = [0xe8d5b8, 0xdcc6a4, 0xd0b894];
  const FLAG = [0xb8402f, 0x2c5f86, 0xd9b23a, 0x3f7a58, 0xe6e1d4];
  const BLOCKS = [0xb04747, 0xe2dfd5, 0x47668f, 0xd64a2f, 0x2e75b8, 0xd8b13a, 0xcf5a3c, 0x3f8f7a, 0x8f6bb0, 0xc9c2b2, 0x4d7fb5, 0xb85c6a];
  const pick = (arr) => arr[Math.floor(rnd() * arr.length)];

  // =========================================================================
  // 1) 看台踏板 / 观众坡隔离栏（观众由 Crowd.js 按同一份 STAND 数据入座）
  // =========================================================================
  for (const st of SPECTATOR_STANDS) {
    if (st.kind === 'grandstand') {
      for (let r = 0; r < st.rows; r++) {
        const off = r * st.rowPitch;
        const cx = st.x + st.ox * off, cz = st.z + st.oz * off;
        const gy = ground(cx, cz);
        push('stands', cx, cz, mat(cx, gy + STAND.baseLift + r * STAND.tierRise, cz, st.ry, st.width, STAND.plankH, st.plankD));
      }
    } else {
      // 观众坡：前排之前 0.62m 处设金属隔离栏 + 立柱（观众站在栏后）
      const bx = st.x + st.fx * 0.62, bz = st.z + st.fz * 0.62;
      const gy = ground(bx, bz);
      push('railBars', bx, bz, mat(bx, gy + 0.95, bz, st.ry, st.width, 0.075, 0.075));
      const n = 5;
      for (let k = 0; k < n; k++) {
        const u = (k / (n - 1) - 0.5) * st.width;
        push('posts', bx, bz, mat(bx + st.ax * u, gy + 0.5, bz + st.az * u, 0, 1.4, 1.02, 1.4), { kind: 'barrier' });
      }
    }
  }

  // =========================================================================
  // 2) 牌板：赞助商 / 距离 / 减速 / 箭头 / 警示 / 观众区 与 START 拱门
  // =========================================================================
  // 牌板立体化：牌面（受光喷漆铝板）+ 背后略大一圈的钢制背板/包边（厚度感 + 投影）。
  // 背板沿牌面法线反方向退 0.04m：Object3D rotY=yaw 的局部 +Z 法线 = (sin yaw, 0, cos yaw)。
  const addSignFrame = (x, y, z, yaw, w, h) => {
    const fx = x - Math.sin(yaw) * 0.040, fz = z - Math.cos(yaw) * 0.040;
    push('signFrames', x, z, mat(fx, y, fz, yaw, w + 0.10, h + 0.12, 0.07));
  };
  for (const sgn of SIGN_SITES) {
    const gy = ground(sgn.x, sgn.z);
    push('signs', sgn.x, sgn.z, mat(sgn.x, gy + sgn.y, sgn.z, sgn.yaw, sgn.w, sgn.h, 1), { cell: sgn.cell });
    addSignFrame(sgn.x, gy + sgn.y, sgn.z, sgn.yaw, sgn.w, sgn.h);
    // 实体路标：牌板（含钢制背板）与视觉同尺寸同位置的 Rapier 静态碰撞体，撞上会被真实阻挡。
    terrain._addStaticBox?.(sgn.x, gy + sgn.y, sgn.z, sgn.w / 2 + 0.05, sgn.h / 2 + 0.06, 0.12, sgn.yaw, {
      kind: 'sign', role: sgn.role, label: sgn.cell,
    });
  }
  for (const pl of POLE_SITES) {
    const gy = ground(pl.x, pl.z);
    push('posts', pl.x, pl.z, mat(pl.x, gy + pl.h / 2, pl.z, 0, pl.sx, pl.h, pl.sx), { kind: pl.kind });
    terrain._addStaticBox?.(pl.x, gy + pl.h / 2, pl.z, Math.max(0.08, pl.sx * 0.5), pl.h / 2, Math.max(0.08, pl.sx * 0.5), 0, {
      kind: 'signPole', role: pl.kind,
    });
  }
  // 起终点门架已升级为完整的桁架双塔 + 品牌横幅（见 ./RaceElements.js），不再使用旧的双杆小横幅。

  // =========================================================================
  // 3) 旗帜：起点/终点旗阵、观众坡端旗
  // =========================================================================
  FLAG_SITES.forEach((f, i) => {
    const gy = ground(f.x, f.z);
    const yaw = (i * 2.399 + 0.6) % TAU;
    push('flags', f.x, f.z, mat(f.x, gy + f.h - 0.52 * f.scale, f.z, yaw, f.scale, f.scale, 1), {
      phase: (i * 1.37) % TAU, col: new THREE.Color(FLAG[f.colIdx % FLAG.length]),
    });
  });

  // =========================================================================
  // 4) 轮胎墙（弯道外侧 / 发夹观众坡前 / 跳台唇两侧）
  // =========================================================================
  for (const t of TYRE_STACKS) {
    const gy = ground(t.x, t.z);
    for (let k = 0; k < t.tiers; k++) {
      push('tires', t.x, t.z, mat(t.x + (k % 2) * 0.04, gy + 0.18 + k * 0.32, t.z + (k % 2) * -0.03, (rnd() - 0.5) * 0.5, 1, 1, 1));
    }
  }
  // 维修区备用轮胎垛
  for (const k of PROP_KITS) {
    if (k.kind !== 'tyres') continue;
    const gy = ground(k.x, k.z);
    for (let i = 0; i < (k.tiers || 3); i++) push('tires', k.x, k.z, mat(k.x, gy + 0.18 + i * 0.32, k.z, (rnd() - 0.5) * 0.6, 1, 1, 1));
  }

  // =========================================================================
  // 5) 油桶 / 木箱 / 工具箱（只看台后方维修区 + 弯道·危险段裁判位）
  // =========================================================================
  for (const k of PROP_KITS) {
    const gy = ground(k.x, k.z);
    const ax = Math.cos(k.yaw), az = -Math.sin(k.yaw); // 局部 X（横排方向）
    if (k.kind === 'barrels') {
      const n = k.role === 'marshal' || k.role === 'hazard' ? 1 + (rnd() < 0.5 ? 1 : 0) : 2;
      const col = rnd() > 0.5 ? RED : BLUE;
      for (let i = 0; i < n; i++) {
        const u = (i - (n - 1) / 2) * 0.98;
        const bx = k.x + ax * u, bz = k.z + az * u;
        push('barrels', bx, bz, mat(bx, ground(bx, bz) + 0.55, bz, rnd() * TAU, 1, 1, 1), { col: new THREE.Color(pick(col)) });
      }
    } else if (k.kind === 'crates') {
      const sc = k.scale || 0.9;
      push('crates', k.x, k.z, mat(k.x, gy + sc * 0.5, k.z, k.yaw, sc, sc, sc), { col: new THREE.Color(pick(WOOD)) });
      const sc2 = sc * (0.62 + rnd() * 0.15);
      const bx = k.x + ax * (sc * 0.95), bz = k.z + az * (sc * 0.95);
      push('crates', bx, bz, mat(bx, ground(bx, bz) + sc2 * 0.5, bz, k.yaw + 0.5, sc2, sc2, sc2), { col: new THREE.Color(pick(WOOD)) });
    } else if (k.kind === 'smallBoxes') {
      if (k.colIdx === 1) push('smallBoxes', k.x, k.z, mat(k.x, gy + 0.34, k.z, k.yaw, 0.6, 0.68, 0.48), { col: new THREE.Color(0x9aa3ab) });
      else push('smallBoxes', k.x, k.z, mat(k.x, gy + 0.28, k.z, k.yaw, 0.95, 0.56, 0.6), { col: new THREE.Color(0xc23a2b) });
    }
  }

  // =========================================================================
  // 6) 锥桶（危险段导流 / 窄段收口）
  // =========================================================================
  for (const c of CONE_SITES) push('cones', c.x, c.z, mat(c.x, ground(c.x, c.z) + 0.42, c.z, 0, 1, 1, 1));

  // =========================================================================
  // 7) 维修帐篷 / 灯柱（看台后方）
  // =========================================================================
  for (const t of TENT_SITES) {
    const gy = ground(t.x, t.z), sc = t.scale;
    push('tents', t.x, t.z, mat(t.x, gy + sc * 0.31, t.z, t.yaw, sc, sc * 0.62, sc * 0.8), {
      col: new THREE.Color(t.colIdx === 0 ? 0xc7bda4 : 0x8e9ba6),
    });
  }
  for (const l of LIGHT_POLES) push('lightPoles', l.x, l.z, mat(l.x, ground(l.x, l.z), l.z, l.yaw + Math.PI / 2, 1, 1, 1));

  // =========================================================================
  // 8) 路面贴花（贴地 5cm，无碰撞）
  // =========================================================================
  for (const d of ROAD_DECALS) {
    const y = ground(d.x, d.z) + 0.05;
    push('decals', d.x, d.z, mat(d.x, y, d.z, d.yaw, d.w, 1, d.l), { cell: d.cell });
  }

  // =========================================================================
  // 9) 自然散景（碎石 / 草斑 / 灌木）：沿路侧随机，但避开看台、道具、牌板、水面、护栏与路面
  // =========================================================================
  const obstacles = [];
  for (const a of [TYRE_STACKS, SIGN_SITES, POLE_SITES, PROP_KITS, TENT_SITES, LIGHT_POLES]) for (const o of a) obstacles.push([o.x, o.z, 2.0]);
  for (const o of CONE_SITES) obstacles.push([o.x, o.z, 1.1]);
  for (const p of SPECTATOR_STANDS) obstacles.push([p.cx, p.cz, p.exclR + 0.6]);
  for (const t of TENT_SITES) obstacles.push([t.x, t.z, 6.0]);
  function scatterOK(x, z, minRib) {
    if (Math.abs(x) > HALF - 3 || Math.abs(z) > HALF - 3) return false;
    if (ribbonClearance(x, z) < RAIL_EDGE_MARGIN + 0.6) return false;
    if (ribbonClearance(x, z) < minRib) return false;
    for (const p of PATCHES) if (Math.hypot(x - p.x, z - p.z) < p.r + 1.0) return false;
    for (const e of SCATTER_EXCLUSIONS) if (Math.hypot(x - e.x, z - e.z) < e.r) return false;
    for (let i = 0; i < obstacles.length; i++) {
      const o = obstacles[i];
      const dx = x - o[0], dz = z - o[1];
      if (dx * dx + dz * dz < o[2] * o[2]) return false;
    }
    return true;
  }
  for (let s = 0; s <= ROAD_LEN; s += 3.1) {
    for (const side of [-1, 1]) {
      // 碎石/土块（小，提供路侧质感）
      if (rnd() < 0.5 * density) {
        const p = roadside(s + (rnd() - 0.5) * 2.2, side, 2.4 + rnd() * 20);
        if (scatterOK(p.x, p.z, 1.0)) {
          const sc = 0.3 + rnd() * 0.85, gy = ground(p.x, p.z);
          push('gravel', p.x, p.z, mat(p.x, gy + sc * 0.3, p.z, rnd() * TAU, sc, sc * (0.45 + rnd() * 0.4), sc * (0.8 + rnd() * 0.5)), {
            col: new THREE.Color(rnd() > 0.45 ? 0x8c7e64 : 0x6f5e46),
          });
        }
      }
      // 草斑（贴地圆片）
      if (rnd() < 0.36 * density) {
        const p = roadside(s + (rnd() - 0.5) * 2.2, side, 3.6 + rnd() * 21);
        if (scatterOK(p.x, p.z, 1.6)) {
          const sc = 0.8 + rnd() * 2.0, gy = ground(p.x, p.z);
          push('grass', p.x, p.z, mat(p.x, gy + 0.03, p.z, rnd() * TAU, sc, 1, sc * (0.6 + rnd() * 0.6)), {
            col: new THREE.Color(0x556e3c).lerp(new THREE.Color(0x6e8148), rnd()),
          });
        }
      }
      // 路侧灌丛（trees-premium：真实叶簇卡灌丛，替代原先的多面体 Icosahedron）
      if (rnd() < 0.38 * density) {
        const p = roadside(s + (rnd() - 0.5) * 2.2, side, 7.0 + rnd() * 19);
        if (scatterOK(p.x, p.z, 2.2)) {
          const sc = 0.74 + rnd() * 0.78, gy = ground(p.x, p.z);
          const key = rnd() < 0.5 ? 'shrubA' : 'shrubB';
          push(key, p.x, p.z, mat(p.x, gy - 0.06, p.z, rnd() * TAU, sc * (0.92 + rnd() * 0.26), sc * (0.82 + rnd() * 0.30), sc * (0.92 + rnd() * 0.26)), {
            // 实例色只做轻微明暗/冷暖偏移（真实叶色由顶点色给出）
            col: new THREE.Color(0.88 + rnd() * 0.14, 0.9 + rnd() * 0.12, 0.82 + rnd() * 0.16),
          });
        }
      }
    }
  }

  // =========================================================================
  // 10) 定义批次并创建 InstancedMesh
  // =========================================================================
  // track-premium：道具材质全部换成"像真的"材质——
  //   木箱/看台木板 = 程序化木纹贴图（钉头/板缝/木节/泥渍）× 实例色；油桶 = 浅灰漆面贴图（锈迹/箍线/泥污）× 实例色；
  //   牌板/贴花 = 受光 PBR（不再 unlit 自发光贴纸）；钢筋/灯柱 = 高金属度 PBR 走天空环境反射；
  //   所有受光批次开 receiveShadow，环境阴影落在道具上 → 体积感/落地感。
  const std = (opts.standardMaterial) || ((o) => new THREE.MeshStandardMaterial(o));
  const crateTex = woodCrateTexture();
  const plankTex = woodPlankTexture();
  const barrelTex = barrelTexture();
  const unitBox = new THREE.BoxGeometry(1, 1, 1);
  // 路侧灌丛资源（程序化叶簇卡 + 风摆着色器 + alpha-test 阴影深度材质）
  const bush = createBushAssets();
  const batchDefs = [
    { key: 'barrels', geo: new THREE.CylinderGeometry(0.46, 0.46, 1.1, 18, 1), mat: std({ map: barrelTex, roughness: 0.52, metalness: 0.40, envMapIntensity: 0.9 }), colored: true, shadow: true, receive: true },
    { key: 'crates', geo: unitBox, mat: std({ map: crateTex, roughness: 0.86, metalness: 0.0 }), colored: true, shadow: true, receive: true },
    { key: 'tires', geo: (() => { const g = new THREE.TorusGeometry(0.5, 0.19, 7, 16); g.rotateX(Math.PI / 2); return g; })(), mat: std({ color: 0x1a1c1f, roughness: 0.9, metalness: 0.0 }), shadow: true, receive: true },
    { key: 'smallBoxes', geo: unitBox, mat: std({ roughness: 0.5, metalness: 0.55, envMapIntensity: 0.9, flatShading: true }), colored: true, shadow: true, receive: true },
    { key: 'cones', geo: coneGeometry(), mat: std({ vertexColors: true, roughness: 0.72 }), shadow: true, receive: true },
    { key: 'stands', geo: unitBox, mat: std({ map: plankTex, roughness: 0.84, metalness: 0.0 }), shadow: true, receive: true },
    { key: 'railBars', geo: unitBox, mat: std({ color: 0x8f989f, roughness: 0.38, metalness: 0.85, envMapIntensity: 1.0 }), shadow: true, receive: true },
    { key: 'posts', geo: new THREE.CylinderGeometry(0.055, 0.07, 1, 8), mat: std({ color: 0x8f989f, roughness: 0.42, metalness: 0.82, envMapIntensity: 0.95 }), shadow: true, receive: true },
    { key: 'signs', geo: new THREE.PlaneGeometry(1, 1), mat: atlasMaterial(signAtlas(), {}, 'tdSign_v5', true, 0.28),
      attrs: [{ name: 'aCell', size: 1, key: 'cell' }] },
    // 钢制背板/包边：镀锌灰钢（从背面看是金属背板，而不是黑洞洞的黑块）
    { key: 'signFrames', geo: unitBox, mat: std({ color: 0x77808a, roughness: 0.5, metalness: 0.55, envMapIntensity: 1.0 }), shadow: true, receive: true },
    { key: 'flags', geo: flagGeometry(), mat: flagMaterial(uTime), colored: true, attrs: [{ name: 'aPhase', size: 1, key: 'phase' }] },
    { key: 'gravel', geo: new THREE.IcosahedronGeometry(1, 0), mat: std({ roughness: 1, flatShading: true }), colored: true, receive: true },
    { key: 'grass', geo: (() => { const g = new THREE.CircleGeometry(1, 8); g.rotateX(-Math.PI / 2); return g; })(), mat: std({ roughness: 1, flatShading: true }), colored: true },
    { key: 'tents', geo: (() => { const g = new THREE.CylinderGeometry(0, 1, 1, 4, 1); g.rotateY(Math.PI / 4); return g; })(), mat: std({ roughness: 0.92, flatShading: true }), colored: true, shadow: true, receive: true },
    { key: 'lightPoles', geo: lightPoleGeometry(), mat: std({ vertexColors: true, roughness: 0.5, metalness: 0.6 }), shadow: true, receive: true },
    { key: 'shrubA', geo: bush.geoA, mat: bush.material, depthMat: bush.depthMat, colored: true, shadow: true },
    { key: 'shrubB', geo: bush.geoB, mat: bush.material, depthMat: bush.depthMat, colored: true, shadow: true },
    { key: 'decals', geo: (() => { const g = new THREE.PlaneGeometry(1, 1); g.rotateX(-Math.PI / 2); return g; })(),
      mat: atlasMaterial(decalAtlas(), { transparent: true, depthWrite: false, polygonOffset: true, polygonOffsetFactor: -8, polygonOffsetUnits: -8, roughness: 0.88, metalness: 0.0, envMapIntensity: 0.35, side: THREE.DoubleSide }, 'tdDecal_v3', true),
      attrs: [{ name: 'aCell', size: 1, key: 'cell' }], renderOrder: 1, receive: true },
  ];

  for (const def of batchDefs) {
    const items = B[def.key];
    if (!items.length) continue;
    const mesh = new THREE.InstancedMesh(def.geo, def.mat, items.length);
    mesh.name = 'TD_' + def.key;
    mesh.instanceMatrix.setUsage(THREE.DynamicDrawUsage);
    mesh.frustumCulled = false; // 每帧重排，交给距离场裁剪
    mesh.castShadow = !!def.shadow;
    mesh.receiveShadow = !!def.receive;
    if (def.depthMat) mesh.customDepthMaterial = def.depthMat;
    if (def.renderOrder !== undefined) mesh.renderOrder = def.renderOrder;
    const batch = { mesh, items, colored: !!def.colored, attrs: [], attrArrays: {} };
    for (const ad of (def.attrs || [])) {
      const arr = new Float32Array(items.length * ad.size);
      const attr = new THREE.InstancedBufferAttribute(arr, ad.size);
      attr.setUsage(THREE.DynamicDrawUsage);
      def.geo.setAttribute(ad.name, attr);
      batch.attrs.push(ad); batch.attrArrays[ad.name] = arr;
    }
    group.add(mesh);
    batches.push(batch);
    disposables.push(def.geo, def.mat);
  }

  function pack(batch, cam) {
    const mesh = batch.mesh;
    let pk = 0;
    for (const it of batch.items) {
      if (cam) {
        const dx = it.x - cam.x, dz = it.z - cam.z;
        if (dx * dx + dz * dz > cull2) continue;
      }
      mesh.setMatrixAt(pk, it.m);
      if (batch.colored) mesh.setColorAt(pk, it.col);
      for (const ad of batch.attrs) {
        const arr = batch.attrArrays[ad.name], v = it[ad.key];
        if (ad.size === 1) arr[pk] = v;
        else for (let k = 0; k < ad.size; k++) arr[pk * ad.size + k] = v[k];
      }
      pk++;
    }
    mesh.count = pk;
    mesh.instanceMatrix.needsUpdate = true;
    if (batch.colored && mesh.instanceColor) mesh.instanceColor.needsUpdate = true;
    for (const ad of batch.attrs) {
      const a = batch.mesh.geometry.getAttribute(ad.name);
      if (a) a.needsUpdate = true;
    }
  }

  // 首帧全量装配（cameraPos 未提供则显示全部）
  for (const b of batches) pack(b, null);

  // 赛车元素（起终点桁架门架 / 分段计时门 / 发车格纹 / 拉力羽旗）——独立同源模块，自动挂载。
  let raceElements = null;
  if (opts.raceElements !== false) {
    try {
      raceElements = createRaceElements(terrain, opts.raceElementOpts || {});
      group.add(raceElements.group);
    } catch (e) {
      console.warn('race elements skipped', e);
      raceElements = null;
    }
  }

  let time = 0;
  function update(dt, cameraPos) {
    time += Math.min(Math.max(dt || 0, 0), 0.1);
    uTime.value = time;
    bush.wind.uTime.value = time;
    const cam = cameraPos || null;
    for (const b of batches) pack(b, cam);
    raceElements?.update(dt, cameraPos);
  }

  function dispose() {
    if (group.parent) group.parent.remove(group);
    raceElements?.dispose?.();
    for (const d of disposables) d.dispose?.();
    group.clear();
  }

  const totalInstances = Object.values(B).reduce((s, a) => s + a.length, 0) + (raceElements?.count || 0);
  const batchesMap = {};
  for (const b of batches) batchesMap[b.mesh.name.replace('TD_', '')] = b.items.length;
  if (raceElements) Object.assign(batchesMap, raceElements.batches);
  return {
    group, update, dispose,
    count: totalInstances,
    drawCalls: batches.length + (raceElements?.drawCalls || 0),
    batches: batchesMap,
    raceElements: raceElements?.summary || null,
  };
}

export default createTrackDressing;
