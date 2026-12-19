// ============================================================================
// RaceElements.js — 赛车元素部署（起终点桁架门架 / 分段计时门 / 发车格纹 / 拉力羽旗）
// ----------------------------------------------------------------------------
// 由 TrackDressing.createTrackDressing() 自动挂载；全部元素遵守三条硬约束：
//   1) 立柱/旗杆/羽旗一律落在护栏之外（横向 = 路面半宽 + 护栏余量 + 0.35 + extra），
//      并避开看台、牌板、旗杆、轮胎墙、道具与地形边界；
//   2) 横跨路面的桁架门架最低净空 ≥ 6.5m（横幅下沿 = 基准地面 + 6.95m）；
//   3) 零外部资源：全部贴图 CanvasTexture 程序化生成，字体使用已本地打包的
//      Barlow Condensed（SIL OFL 1.1），加载完成后自动重绘横幅。
//
// 结构：
//   · RE_Truss       —— 所有门架的桁架立柱/横梁/斜撑合并为 1 个顶点着色 Mesh（1 draw call）
//   · RE_Banner_*    —— 每个门架 1 张 1024×176 横幅（起点/终点/2 个分段计时门）
//   · RE_Feather_A/B —— 两组 InstancedMesh 羽旗（GPU 风摆）+ RE_FlagPoles 实例旗杆
//   · RE_StartGrid   —— 起点正下方的黑白格发车线贴花（polygonOffset，无碰撞）
// ============================================================================

import * as THREE from 'three';
import { ACTIVE_TRACK, CHECKPOINTS, PATCHES } from './TrackSpec.js';
import {
  ROAD_LEN, roadAt, roadside, ribbonClearance, LIM, roadNearestS,
  CORNERS, HAZARDS, SPECTATOR_STANDS, SIGN_SITES, POLE_SITES, TYRE_STACKS,
  PROP_KITS, CONE_SITES, START_GANTRY, STAND,
} from './TrackLayout.js';

const TAU = Math.PI * 2;
const clamp = (v, a, b) => (v < a ? a : v > b ? b : v);
const lerp = (a, b, t) => a + (b - a) * t;

const COLORS = {
  steel: 0x8f9aa6, steelMid: 0x6e7883, steelDark: 0x414a54, steelDeep: 0x2b323a,
  white: 0xe9edf2, red: 0xe23a2b, amber: 0xffb000, graphite: 0x181c22,
};

const FONT_NUM = '"Barlow Condensed", "Arial Narrow", "Microsoft YaHei UI", "Segoe UI", sans-serif';
const FONT_CJK = '"Microsoft YaHei UI", "PingFang SC", "Barlow", sans-serif';

function hexColor(hex) {
  return `#${(Number(hex) >>> 0).toString(16).padStart(6, '0').slice(-6)}`;
}

function makeCanvas(w, h) {
  const cv = document.createElement('canvas');
  cv.width = w; cv.height = h;
  return { cv, ctx: cv.getContext('2d') };
}

function finishTexture(cv, { repeat = false } = {}) {
  const tex = new THREE.CanvasTexture(cv);
  tex.colorSpace = THREE.SRGBColorSpace;
  tex.anisotropy = 8;
  tex.wrapS = tex.wrapT = repeat ? THREE.RepeatWrapping : THREE.ClampToEdgeWrapping;
  tex.minFilter = THREE.LinearMipmapLinearFilter;
  tex.magFilter = THREE.LinearFilter;
  return tex;
}

// ---------------------------------------------------------------------------
// 合并盒体桁架：把 n 个带变换的盒体烘焙成一个顶点着色 BufferGeometry（单 draw call）
// ---------------------------------------------------------------------------
const BOX_TEMPLATE = (() => {
  const g = new THREE.BoxGeometry(1, 1, 1).toNonIndexed();
  const pos = new Float32Array(g.attributes.position.array);
  const nor = new Float32Array(g.attributes.normal.array);
  g.dispose();
  return { pos, nor, count: pos.length / 3 };
})();

class TrussBuilder {
  constructor() {
    this.pos = [];
    this.nor = [];
    this.col = [];
    this.parts = 0;
    this._v = new THREE.Vector3();
    this._n = new THREE.Vector3();
    this._q = new THREE.Quaternion();
    this._e = new THREE.Euler();
    this._color = new THREE.Color();
  }

  // 局部坐标 (x,y,z) 为中心；rx/ry/rz 为附加局部旋转（先旋转后平移）
  box(x, y, z, sx, sy, sz, color, rx = 0, ry = 0, rz = 0) {
    const q = this._q.setFromEuler(this._e.set(rx, ry, rz));
    const c = this._color.set(color);
    for (let i = 0; i < BOX_TEMPLATE.count; i++) {
      const i3 = i * 3;
      this._v.set(BOX_TEMPLATE.pos[i3] * sx, BOX_TEMPLATE.pos[i3 + 1] * sy, BOX_TEMPLATE.pos[i3 + 2] * sz).applyQuaternion(q);
      this.pos.push(this._v.x + x, this._v.y + y, this._v.z + z);
      this._n.set(BOX_TEMPLATE.nor[i3], BOX_TEMPLATE.nor[i3 + 1], BOX_TEMPLATE.nor[i3 + 2]).applyQuaternion(q);
      this.nor.push(this._n.x, this._n.y, this._n.z);
      this.col.push(c.r, c.g, c.b);
    }
    this.parts++;
  }

  /** 把本 Builder 的局部顶点烘焙进世界数组（应用门架基向量 right/up/back 与平移） */
  bakeInto(world, origin, qBase) {
    const v = new THREE.Vector3(), n = new THREE.Vector3();
    for (let i = 0; i < this.pos.length; i += 3) {
      v.set(this.pos[i], this.pos[i + 1], this.pos[i + 2]).applyQuaternion(qBase);
      world.pos.push(v.x + origin.x, v.y + origin.y, v.z + origin.z);
      n.set(this.nor[i], this.nor[i + 1], this.nor[i + 2]).applyQuaternion(qBase);
      world.nor.push(n.x, n.y, n.z);
    }
    for (let i = 0; i < this.col.length; i++) world.col.push(this.col[i]);
  }
}

function geometryFromWorld(world) {
  const geo = new THREE.BufferGeometry();
  geo.setAttribute('position', new THREE.Float32BufferAttribute(world.pos, 3));
  geo.setAttribute('normal', new THREE.Float32BufferAttribute(world.nor, 3));
  geo.setAttribute('color', new THREE.Float32BufferAttribute(world.col, 3));
  geo.computeBoundingSphere();
  return geo;
}

// ---------------------------------------------------------------------------
// 程序化贴图
// ---------------------------------------------------------------------------
function drawBanner(ctx, W, H, site, accent) {
  ctx.clearRect(0, 0, W, H);
  const g = ctx.createLinearGradient(0, 0, W, H);
  g.addColorStop(0.00, '#191e25');
  g.addColorStop(0.46, '#0b0e12');
  g.addColorStop(1.00, '#141920');
  ctx.fillStyle = g; ctx.fillRect(0, 0, W, H);

  // 碳纤斜纹
  ctx.save();
  ctx.strokeStyle = 'rgba(255,255,255,0.035)'; ctx.lineWidth = 1;
  for (let x = -H; x < W + H; x += 7) {
    ctx.beginPath(); ctx.moveTo(x, 0); ctx.lineTo(x + H, H); ctx.stroke();
  }
  ctx.restore();

  // 右侧速度斜纹
  ctx.save();
  ctx.globalAlpha = 0.16;
  ctx.fillStyle = accent;
  for (let k = 0; k < 4; k++) {
    const x0 = 520 + k * 26;
    ctx.beginPath(); ctx.moveTo(x0, 20); ctx.lineTo(x0 + 12, 20); ctx.lineTo(x0 - 42, H - 20); ctx.lineTo(x0 - 54, H - 20); ctx.closePath(); ctx.fill();
  }
  ctx.restore();

  // 顶/底边饰条
  ctx.fillStyle = accent; ctx.fillRect(0, 0, W, 5);
  ctx.fillStyle = 'rgba(255,255,255,0.09)'; ctx.fillRect(0, H - 3, W, 3);

  // 两端黑白格旗块
  const sq = 16;
  for (const sideX of [0, W - 3 * sq]) {
    for (let r = 0; r < Math.ceil(H / sq); r++) {
      for (let c = 0; c < 3; c++) {
        ctx.fillStyle = (r + c) % 2 === 0 ? '#eef1f4' : '#0c0f13';
        ctx.fillRect(sideX + c * sq, r * sq, sq, sq);
      }
    }
  }

  // 主标题 APEX OVERFLOW
  ctx.textAlign = 'left'; ctx.textBaseline = 'alphabetic';
  ctx.fillStyle = '#f6f8fa';
  ctx.font = `italic 900 72px ${FONT_NUM}`;
  ctx.fillText('APEX OVERFLOW', 70, 105);
  const tw = ctx.measureText('APEX OVERFLOW').width;
  ctx.fillStyle = accent;
  ctx.fillRect(72, 115, Math.min(176, tw * 0.42), 4);
  // 副标题（赛事 / 赛段）
  ctx.font = `600 21px ${FONT_NUM}`;
  ctx.fillStyle = '#b3bfcc';
  ctx.fillText(site.kicker, 74, 148);

  // 中央：起点发车灯组，或分段/终点方向箭头
  const cx = 668, cy = 86;
  if (site.kind === 'start') {
    ctx.fillStyle = 'rgba(2,4,7,0.92)'; ctx.fillRect(cx - 68, 64, 136, 44);
    ctx.strokeStyle = 'rgba(255,255,255,0.18)'; ctx.lineWidth = 2; ctx.strokeRect(cx - 68, 64, 136, 44);
    const lamps = [
      { c: '#4a1512', glow: null }, { c: '#4a1512', glow: null }, { c: '#4a1512', glow: null },
      { c: '#7c5210', glow: null }, { c: '#3dff87', glow: '#3dff87' },
    ];
    lamps.forEach((lamp, i) => {
      const lx = cx - 48 + i * 24;
      if (lamp.glow) { ctx.shadowColor = lamp.glow; ctx.shadowBlur = 16; }
      ctx.beginPath(); ctx.arc(lx, cy, 11, 0, TAU);
      ctx.fillStyle = lamp.c; ctx.fill();
      ctx.shadowBlur = 0;
      ctx.strokeStyle = 'rgba(0,0,0,0.55)'; ctx.lineWidth = 2; ctx.stroke();
      if (lamp.glow) {
        ctx.beginPath(); ctx.arc(lx - 3, cy - 3, 3.2, 0, TAU);
        ctx.fillStyle = 'rgba(255,255,255,0.75)'; ctx.fill();
      }
    });
  } else {
    ctx.strokeStyle = accent; ctx.lineWidth = 8; ctx.lineJoin = 'miter'; ctx.lineCap = 'butt';
    for (let k = 0; k < 3; k++) {
      const x0 = cx - 46 + k * 32;
      ctx.beginPath();
      ctx.moveTo(x0, cy - 20); ctx.lineTo(x0 + 20, cy); ctx.lineTo(x0, cy + 20);
      ctx.stroke();
    }
  }

  // 右侧赛事角色大字
  ctx.textAlign = 'right';
  ctx.font = `italic 900 72px ${FONT_NUM}`;
  ctx.fillStyle = site.kind === 'finish' ? '#ff5747' : (site.kind === 'start' ? '#ffb000' : accent);
  ctx.fillText(site.role, W - 58, 105);
  ctx.font = `600 20px ${FONT_NUM}`;
  ctx.fillStyle = '#d5dde6';
  ctx.fillText(site.sub, W - 58, 148);

  // 分割斜线
  ctx.strokeStyle = 'rgba(255,255,255,0.16)'; ctx.lineWidth = 3;
  ctx.beginPath(); ctx.moveTo(574, 28); ctx.lineTo(552, H - 26); ctx.stroke();
}

function drawFeather(ctx, W, H, accent, style) {
  if (style === 'accent') {
    const g = ctx.createLinearGradient(0, 0, 0, H);
    g.addColorStop(0, '#ff5a45'); g.addColorStop(0.5, accent); g.addColorStop(1, '#b8271b');
    ctx.fillStyle = g; ctx.fillRect(0, 0, W, H);
  } else {
    const g = ctx.createLinearGradient(0, 0, 0, H);
    g.addColorStop(0, '#1b2028'); g.addColorStop(0.55, '#0b0e12'); g.addColorStop(1, '#12161c');
    ctx.fillStyle = g; ctx.fillRect(0, 0, W, H);
  }
  // 下半斜纹带
  ctx.save();
  ctx.beginPath(); ctx.rect(0, H * 0.66, W, H * 0.22); ctx.clip();
  ctx.fillStyle = style === 'accent' ? 'rgba(9,11,15,0.90)' : 'rgba(255,255,255,0.055)';
  ctx.fillRect(0, H * 0.66, W, H * 0.22);
  ctx.strokeStyle = style === 'accent' ? '#ffd23f' : accent; ctx.lineWidth = 9;
  for (let x = -H * 0.4; x < W + H * 0.6; x += 24) {
    ctx.beginPath(); ctx.moveTo(x, H * 0.9); ctx.lineTo(x + H * 0.14, H * 0.64); ctx.stroke();
  }
  ctx.restore();
  // 顶部棋盘格
  const cs = 16;
  for (let r = 0; r < 2; r++) {
    for (let c = 0; c < W / cs; c++) {
      ctx.fillStyle = (r + c) % 2 === 0 ? '#f1f4f7' : '#0c0f13';
      ctx.fillRect(c * cs, r * cs, cs, cs);
    }
  }
  // 双 V 形上升箭头（左右镜像安全）
  ctx.strokeStyle = style === 'accent' ? '#ffffff' : '#f1f4f7';
  ctx.lineWidth = 13; ctx.lineJoin = 'miter'; ctx.lineCap = 'butt';
  for (let k = 0; k < 2; k++) {
    const cy = 118 + k * 96;
    ctx.beginPath(); ctx.moveTo(22, cy + 42); ctx.lineTo(64, cy); ctx.lineTo(106, cy + 42); ctx.stroke();
  }
  // 底部品牌条（纯几何斜杠，双面观看都不镜像）
  ctx.fillStyle = style === 'accent' ? '#0b0e12' : accent;
  ctx.fillRect(0, H - 52, W, 52);
  ctx.strokeStyle = style === 'accent' ? accent : '#0b0e12'; ctx.lineWidth = 8;
  for (let k = 0; k < 3; k++) {
    const x0 = 26 + k * 26;
    ctx.beginPath(); ctx.moveTo(x0, H - 14); ctx.lineTo(x0 + 22, H - 38); ctx.stroke();
  }
  // 布料折痕高光
  const sh = ctx.createLinearGradient(0, 0, W, 0);
  sh.addColorStop(0, 'rgba(0,0,0,0.26)'); sh.addColorStop(0.22, 'rgba(255,255,255,0.07)');
  sh.addColorStop(0.55, 'rgba(0,0,0,0.0)'); sh.addColorStop(1, 'rgba(0,0,0,0.20)');
  ctx.fillStyle = sh; ctx.fillRect(0, 0, W, H);
}

function makeCheckerTexture() {
  const W = 512, H = 84, { cv, ctx } = makeCanvas(W, H);
  const cols = 32, rows = 5, cw = W / cols, ch = H / rows;
  for (let r = 0; r < rows; r++) {
    for (let c = 0; c < cols; c++) {
      ctx.fillStyle = (r + c) % 2 === 0 ? '#e9edf1' : '#111418';
      ctx.fillRect(c * cw, r * ch, cw + 0.5, ch + 0.5);
    }
  }
  // 做旧颗粒 + 轮胎擦痕
  let seed = 1337;
  const rnd = () => { seed = (seed * 1664525 + 1013904223) >>> 0; return seed / 4294967296; };
  for (let i = 0; i < 420; i++) {
    ctx.fillStyle = `rgba(${rnd() > 0.5 ? '12,14,17' : '235,238,242'},${(0.04 + rnd() * 0.10).toFixed(3)})`;
    ctx.fillRect(rnd() * W, rnd() * H, 1 + rnd() * 9, 1 + rnd() * 2);
  }
  ctx.fillStyle = 'rgba(10,12,14,0.30)';
  ctx.fillRect(W * 0.18, 0, W * 0.05, H); ctx.fillRect(W * 0.72, 0, W * 0.07, H);
  return finishTexture(cv);
}

// Terrain._buildCheckpoints() 仍保留旧版终点细杆棋盘门（±12m 立柱落在护栏内），
// 与新 FINISH 桁架门重叠。这里只做运行时兼容隐藏，不改动 Terrain 数据结构与判定。
function hideLegacyFinishGantry(terrain) {
  const root = terrain?.group;
  if (!root?.children) return false;
  for (const child of root.children) {
    if (!child.isGroup || !child.children || child.children.length !== 4) continue;
    const meshes = child.children.filter((c) => c.isMesh);
    if (meshes.length !== 4) continue;
    const cyls = meshes.filter((m) => m.geometry?.type === 'CylinderGeometry');
    const boxes = meshes.filter((m) => m.geometry?.type === 'BoxGeometry');
    const planes = meshes.filter((m) => m.geometry?.type === 'PlaneGeometry');
    if (cyls.length === 2 && boxes.length === 1 && planes.length === 1) {
      child.visible = false;
      if (child.userData) child.userData.hiddenBy = 'RaceElements:legacyFinishGantry';
      return true;
    }
  }
  return false;
}

// ---------------------------------------------------------------------------
// 门架选址
// ---------------------------------------------------------------------------
function towerWorld(c, side, extra) {
  // 与 TrackLayout.roadside 同式：hw + 护栏余量 3.0 + 0.35 + extra
  const lat = c.hw + 3.0 + 0.35 + extra;
  return { x: c.x + c.rx * side * lat, z: c.z + c.rz * side * lat, lat, side };
}

function headingDelta(s, d) {
  const a = roadAt(s - d, 0), b = roadAt(s + d, 0);
  return Math.abs(Math.atan2(a.tx * b.tz - a.tz * b.tx, a.tx * b.tx + a.tz * b.tz));
}

function createSiteEvaluator(terrain) {
  const ground = (x, z) => terrain.heightOnMesh(x, z);
  const near = (list, x, z, r) => list.some((o) => Math.hypot(o.x - x, o.z - z) < r);
  const minDist = (list, x, z) => list.reduce((m, o) => Math.min(m, Math.hypot(o.x - x, o.z - z)), Infinity);

  // 看台是带朝向的矩形（从前排锚点向场地外延伸），不能用外接圆粗暴排除：
  // 门架塔脚本来就站在看台前排外侧 2m 处，用真实矩形足迹才能既避撞又不误杀。
  function standFootprintDist(p, st) {
    const dx = p.x - st.x, dz = p.z - st.z;
    const u = dx * st.ax + dz * st.az;
    const v = dx * st.ox + dz * st.oz;
    const halfW = st.width * 0.5;
    const depth = (st.rows - 1) * st.rowPitch + STAND.plankD;
    const cu = clamp(u, -halfW, halfW);
    const cv = clamp(v, 0, depth);
    return Math.hypot(u - cu, v - cv);
  }
  const towerRadius = 0.86; // 1.34m × 1.18m 塔脚基座的外接半径
  const standGapMin = (p) => SPECTATOR_STANDS.reduce((m, st) => Math.min(m, standFootprintDist(p, st) - towerRadius), Infinity);

  function towersOK(s, extra, margin = 0) {
    if (s < 3 || s > ROAD_LEN - 3) return null;
    const c = roadAt(s, 0);
    const gC = ground(c.x, c.z);
    const towers = [];
    for (const side of [-1, 1]) {
      const p = towerWorld(c, side, extra);
      if (Math.abs(p.x) > LIM - 1.3 || Math.abs(p.z) > LIM - 1.3) return null;
      if (ribbonClearance(p.x, p.z) < 3.0 + extra - 0.2) return null;
      const gy = ground(p.x, p.z);
      if (!Number.isFinite(gy)) return null;
      if (standGapMin(p) < 0.45 + margin) return null;
      if (near(SIGN_SITES, p.x, p.z, 2.6 + margin)) return null;
      if (near(POLE_SITES, p.x, p.z, 1.7 + margin)) return null;
      if (near(TYRE_STACKS, p.x, p.z, 1.7 + margin)) return null;
      if (near(PROP_KITS, p.x, p.z, 1.7 + margin)) return null;
      if (near(CONE_SITES, p.x, p.z, 1.4 + margin)) return null;
      if (PATCHES.some((q) => Math.hypot(q.x - p.x, q.z - p.z) < q.r + 0.8)) return null;
      towers.push({
        x: p.x, z: p.z, gy, side, lat: p.lat,
        rib: ribbonClearance(p.x, p.z), standGap: standGapMin(p),
        poleGap: minDist(POLE_SITES, p.x, p.z), signGap: minDist(SIGN_SITES, p.x, p.z),
      });
    }
    // 塔脚高差过大 → 门架会一边悬空/一边埋没，跳过
    if (Math.abs(towers[0].gy - towers[1].gy) > 2.6) return null;
    if (Math.abs(towers[0].gy - gC) > 2.4 || Math.abs(towers[1].gy - gC) > 2.4) return null;
    return { c, towers, gC, centerGround: gC };
  }

  function straightEnough(s, halfSpan = 8.5) {
    if (headingDelta(s, halfSpan) > 0.085) return false; // < ~4.9°
    // 中线横向偏移（避免放在弯道上把门架转歪）
    const a = roadAt(s - halfSpan, 0), b = roadAt(s + halfSpan, 0), m = roadAt(s, 0);
    const mx = (a.x + b.x) * 0.5, mz = (a.z + b.z) * 0.5;
    if (Math.hypot(m.x - mx, m.z - mz) > 0.85) return false;
    const g0 = ground(m.x, m.z);
    for (const d of [-7, -3.5, 3.5, 7]) {
      const p = roadAt(s + d, 0);
      if (Math.abs(ground(p.x, p.z) - g0) > 1.5) return false;
    }
    return true;
  }

  function clearOfFeatures(s, cpPad = 22, cornerPad = 12, hazardPad = 12) {
    if (CHECKPOINTS.some((cp) => Math.abs(roadNearestS(cp.x, cp.z) - s) < cpPad)) return false;
    if (HAZARDS.some((h) => s > h.sBack - hazardPad && s < h.sFront + hazardPad)) return false;
    if (CORNERS.some((c) => s > c.rs0 - cornerPad && s < c.rs1 + cornerPad)) return false;
    return true;
  }

  return { ground, towersOK, straightEnough, clearOfFeatures };
}

function pickPortalSites(terrain, accentHex) {
  const ev = createSiteEvaluator(terrain);
  const sites = [];
  const taken = [];
  const farEnough = (s, gap) => taken.every((t) => Math.abs(t - s) > gap);

  const tryAt = (sTarget, opts) => {
    const { extra, offsets, validate } = opts;
    for (const off of offsets) {
      const s = sTarget + off;
      if (s < 6 || s > ROAD_LEN - 5) continue;
      if (!farEnough(s, opts.gap ?? 40)) continue;
      if (opts.straight && !ev.straightEnough(s)) continue;
      if (opts.features && !ev.clearOfFeatures(s, opts.cpPad, opts.cornerPad, opts.hazardPad)) continue;
      const info = ev.towersOK(s, extra, opts.margin || 0);
      if (!info) continue;
      if (validate && !validate(s, info)) continue;
      taken.push(s);
      return { s, info, extra };
    }
    return null;
  };

  const trackName = String(ACTIVE_TRACK.name || 'APEX OVERFLOW').toUpperCase();
  const shortName = ACTIVE_TRACK.shortName || ACTIVE_TRACK.name || '';
  const region = ACTIVE_TRACK.region || 'RALLY RAID';
  const startScan = [];
  for (let k = 0; k <= 12; k++) {
    startScan.push(k * 0.5);
    if (k) startScan.push(-(k * 0.5));
  }
  const finishScan = [];
  for (let k = 0; k <= 36; k++) {
    finishScan.push(-(k * 0.5));
    if (k) finishScan.push(k * 0.5);
  }

  // 1) START 门架：留在发车直道 s=7，塔脚外移到看台前排之前 2.1m、旗阵之外；
  //    extra=2.2 同时让立柱中心离路面中心 ≥5.5m（塔脚内缘仍离护栏 ≥1.8m）。
  const start = tryAt(START_GANTRY.s, {
    extra: 2.2, offsets: startScan, gap: 0,
  });
  if (start) {
    sites.push({
      kind: 'start', ...start,
      role: 'START',
      sub: `${shortName} · SS 01`,
      kicker: `RALLY RAID · ${region.toUpperCase()}`,
    });
  }

  // 2) FINISH 门架：终点格纹线前方（格纹线在 ROAD_LEN - 1.5）
  //    沿终点直道优先找最靠近终点的干净位置；遇到旗阵/看台自动让位。
  const finish = tryAt(ROAD_LEN - 5.0, {
    extra: 2.2, offsets: finishScan, gap: 30,
  });
  if (finish) {
    sites.push({
      kind: 'finish', ...finish,
      role: 'FINISH',
      sub: `${shortName} · STAGE COMPLETE`,
      kicker: `RALLY RAID · ${trackName}`,
    });
  }

  // 3) 2 个分段计时门：只在直道、远离飞坡/弯道/检查点/泥槽的位置立门
  const splitTargets = [ROAD_LEN * 0.34, ROAD_LEN * 0.67];
  const offsets = [];
  // ±240m 搜索窗：赤杉拉力 67% 目标点正好落在 CP8/飞坡/弯道密集段，需外扩 141m 才找到干净直道。
  for (let d = 0; d <= 240; d += 3) offsets.push(d, -d);
  splitTargets.forEach((target, idx) => {
    const found = tryAt(target, {
      extra: 2.2, offsets, gap: 110, straight: true, features: true,
      cpPad: 20, cornerPad: 12, hazardPad: 12, margin: 0.3,
    });
    if (found) {
      sites.push({
        kind: `split${idx + 1}`, ...found,
        role: `SPLIT ${idx + 1}`,
        sub: `SECTOR TIME · ${shortName}`,
        kicker: `RALLY RAID · ${region.toUpperCase()}`,
      });
    }
  });

  return { sites, accent: accentHex, ground: ev.ground };
}

// ---------------------------------------------------------------------------
// 羽旗选址：起终点直道 + 分段计时门两侧，护栏外 2.9m、避开所有已部署道具
// ---------------------------------------------------------------------------
function pickFeatherFlags(terrain, sites) {
  const ground = (x, z) => terrain.heightOnMesh(x, z);
  const spots = [];
  const near = (list, x, z, r) => list.some((o) => Math.hypot(o.x - x, o.z - z) < r);
  const portalS = sites.map((p) => p.s);

  const runs = [];
  if (sites.some((p) => p.kind === 'start')) runs.push([2.5, 30, 5.6, 1.6, 7.5]);
  for (const p of sites) {
    if (p.kind.startsWith('split')) runs.push([p.s - 27, p.s + 27, 7.4, 3.2, 6.8]);
  }
  runs.push([ROAD_LEN - 46, ROAD_LEN - 8, 5.8, 1.6, 7.5]);

  let counter = 0;
  for (const [s0, s1, step, leadSkip, portalSkip] of runs) {
    for (let s = s0; s <= s1; s += step) {
      if (portalS.some((ps) => Math.abs(ps - s) < portalSkip)) continue;
      for (const side of [-1, 1]) {
        if (portalS.some((ps) => Math.abs(ps - s) < 3.4)) continue;
        // 左右交错：同里程只在一侧插旗，避免形成“旗墙”挡住牌板
        if (s1 - s0 > 40 && ((Math.round((s + 100) / step) & 1) === 0 ? side > 0 : side < 0)) continue;
        const p = roadside(s, side, 2.9);
        if (Math.abs(p.x) > LIM - 1 || Math.abs(p.z) > LIM - 1) continue;
        if (!Number.isFinite(ground(p.x, p.z))) continue;
        if (ribbonClearance(p.x, p.z) < 5.4) continue;
        if (near(SIGN_SITES, p.x, p.z, 2.3)) continue;
        if (near(POLE_SITES, p.x, p.z, 1.5)) continue;
        if (near(TYRE_STACKS, p.x, p.z, 1.8)) continue;
        if (near(PROP_KITS, p.x, p.z, 1.8)) continue;
        if (near(CONE_SITES, p.x, p.z, 1.4)) continue;
        if (PATCHES.some((q) => Math.hypot(q.x - p.x, q.z - p.z) < q.r + 1.0)) continue;
        if (SPECTATOR_STANDS.some((st) => Math.hypot(st.cx - p.x, st.cz - p.z) < st.exclR + 0.8)) continue;
        if (spots.some((q) => Math.hypot(q.x - p.x, q.z - p.z) < 4.2)) continue;
        spots.push({
          x: p.x, z: p.z, y: ground(p.x, p.z) - 0.08, yaw: p.yawFace + side * 0.24,
          style: (counter % 2 === 0) ? 'accent' : 'dark', phase: (counter * 1.73) % TAU,
          side, s: +s.toFixed(1),
        });
        counter++;
      }
    }
  }
  return spots;
}

// ---------------------------------------------------------------------------
// 主入口
// ---------------------------------------------------------------------------
export function createRaceElements(terrain, opts = {}) {
  const track = opts.track || ACTIVE_TRACK;
  const accent = opts.accent || track.accent || '#ff6a2b';
  const accentHex = /^#[0-9a-f]{6}$/i.test(accent) ? accent : '#ff6a2b';
  const legacyFinishHidden = hideLegacyFinishGantry(terrain);
  const group = new THREE.Group();
  group.name = 'RaceElements';
  const disposables = [];
  const uTime = { value: 0 };
  const redrawers = [];
  const redrawersLate = [];
  const batches = {};

  // ── 1) 门架选址 ────────────────────────────────────────────────────────
  const { sites, ground } = pickPortalSites(terrain, accentHex);
  const world = { pos: [], nor: [], col: [] };
  let trussParts = 0;
  const dummy = new THREE.Object3D();
  const right = new THREE.Vector3(), up = new THREE.Vector3(0, 1, 0), back = new THREE.Vector3();
  const basis = new THREE.Matrix4();
  const qBase = new THREE.Quaternion();

  function buildPortal(site) {
    const { s, info, extra, kind } = site;
    const c = info.c;
    const towerHalf = 0.48;
    const t = new TrussBuilder();
    const lat = towerWorld(c, 1, extra).lat;
    const gL = info.towers[0].gy, gR = info.towers[1].gy;
    const baseRef = Math.max(gL, gR, info.gC);
    const beamY = baseRef + 8.45;         // 横梁中心高度
    const halfSpan = lat + 0.62;          // 横梁总长 = 2*halfSpan
    const bannerW = Math.min(14.6, Math.max(12.0, c.hw * 2 + 3.6));
    const bannerH = bannerW * (176 / 1024);
    const bannerY = beamY - 0.34;
    const accentColor = kind === 'finish' ? COLORS.red : (kind === 'start' ? COLORS.amber : new THREE.Color(accentHex).getHex());

    // 两侧桁架塔
    for (const side of [-1, 1]) {
      const gSide = side < 0 ? gL : gR;
      const bottom = gSide - 0.55;
      const top = beamY + 0.72;
      const tx = side * lat, tz = 0;
      // 基座 + 顶部盖板
      t.box(tx, gSide + 0.12, tz, 1.34, 0.55, 1.18, COLORS.steelDeep);
      t.box(tx, gSide + 0.48, tz, 1.18, 0.18, 1.04, accentColor);
      t.box(tx, top + 0.02, tz, 1.12, 0.16, 1.0, accentColor);
      // 四根主弦杆
      for (const dx of [-towerHalf, towerHalf]) {
        for (const dz of [-0.38, 0.38]) {
          t.box(tx + dx, (bottom + top) / 2, dz, 0.105, top - bottom, 0.105, COLORS.steel);
        }
      }
      // 横档 + 斜撑（逐层）
      let lev = bottom + 0.95, row = 0;
      while (lev < top - 0.35) {
        const next = Math.min(lev + 1.08, top - 0.25);
        for (const dz of [-0.38, 0.38]) t.box(tx, lev, dz, towerHalf * 2, 0.07, 0.07, COLORS.steelMid);
        for (const dx of [-towerHalf, towerHalf]) t.box(tx + dx, lev, 0, 0.07, 0.07, 0.76, COLORS.steelMid);
        const h = next - lev, diag = Math.hypot(towerHalf * 2, h), angZ = Math.atan2(h, towerHalf * 2) * (row % 2 ? 1 : -1);
        const angX = Math.atan2(h, 0.76) * (row % 2 ? -1 : 1);
        for (const dz of [-0.38, 0.38]) {
          t.box(tx, (lev + next) / 2, dz, diag, 0.055, 0.055, COLORS.steelDark, 0, 0, angZ);
        }
        for (const dx of [-towerHalf, towerHalf]) {
          t.box(tx + dx, (lev + next) / 2, 0, 0.055, 0.055, Math.hypot(0.76, h), COLORS.steelDark, angX, 0, 0);
        }
        lev = next; row++;
      }
      // 侧向斜撑（沿门架纵向 X-Z 平面）：把塔和路方向拉结，视觉更稳
      for (const yy of [bottom + 2.1, bottom + 5.2]) {
        t.box(tx, yy, 0, 0.075, 0.075, 2.3, COLORS.red, 0, Math.PI / 2 * 0.82, 0);
      }
      // 实体塔柱：与视觉基座/桁架同位置、同尺寸的静态碰撞体（立在护栏外，不占路面）。
      terrain._addStaticBox?.(
        c.x + c.rx * side * lat, (bottom + top) / 2, c.z + c.rz * side * lat,
        0.67, (top - bottom) / 2, 0.62, c.yaw, { kind: 'portalTower', portal: kind, side },
      );
    }

    // 顶部横梁（四弦 + 竖腹杆 + 斜腹杆）
    const bHalf = halfSpan, bH = 0.42, bD = 0.36;
    for (const dy of [-bH, bH]) for (const dz of [-bD, bD]) {
      t.box(0, beamY + dy, dz, bHalf * 2, 0.10, 0.10, COLORS.steel);
    }
    const bays = Math.max(6, Math.round((bHalf * 2) / 1.55));
    const bayW = (bHalf * 2) / bays;
    for (let i = 0; i <= bays; i++) {
      const x = -bHalf + i * bayW;
      for (const dz of [-bD, bD]) t.box(x, beamY, dz, 0.065, bH * 2, 0.065, COLORS.steelMid);
      if (i < bays) {
        const xm = x + bayW / 2;
        const dLen = Math.hypot(bayW, bH * 2);
        const ang = Math.atan2(bH * 2, bayW) * (i % 2 ? 1 : -1);
        for (const dz of [-bD, bD]) t.box(xm, beamY, dz, dLen, 0.06, 0.06, COLORS.steelDark, 0, 0, ang);
      }
    }
    // 横梁两端醒目端帽
    for (const sg of [-1, 1]) {
      t.box(sg * (bHalf - 0.08), beamY, 0, 0.22, 0.96, 0.86, accentColor);
    }
    terrain._addStaticBox?.(c.x, beamY, c.z, bHalf, 0.5, 0.42, c.yaw, { kind: 'portalBeam', portal: kind });
    // 横幅背板与桁架同批烘焙：正面横幅贴在桁架前弦之外，背面看是实心碳纤背板。
    t.box(0, bannerY, 0.40, bannerW * 0.985, bannerH * 0.97, 0.07, COLORS.graphite);

    right.set(c.rx, 0, c.rz);
    back.set(-c.tx, 0, -c.tz);
    basis.makeBasis(right, up, back);
    qBase.setFromRotationMatrix(basis);
    trussParts += t.parts;
    t.bakeInto(world, new THREE.Vector3(c.x, 0, c.z), qBase);

    // 横幅（CanvasTexture；字体就绪后重绘）
    const W = 1024, H = 176;
    const { cv, ctx } = makeCanvas(W, H);
    const redraw = () => {
      drawBanner(ctx, W, H, site, accentHex);
      tex.needsUpdate = true;
    };
    const tex = finishTexture(cv);
    redraw();
    redrawers.push(redraw);
    const bGeo = new THREE.PlaneGeometry(bannerW, bannerH);
    const bMat = new THREE.MeshStandardMaterial({
      map: tex, roughness: 0.6, metalness: 0.06, side: THREE.FrontSide,
      emissive: 0xffffff, emissiveMap: tex, emissiveIntensity: 0.14,
    });
    const banner = new THREE.Mesh(bGeo, bMat);
    banner.name = `RE_Banner_${kind}`;
    // 挂在桁架前弦（朝向驶来车辆）之外 0.12m，避免横梁/斜腹杆挡住横幅文字。
    banner.position.set(c.x + back.x * 0.48, bannerY, c.z + back.z * 0.48);
    banner.rotation.y = c.yaw;
    banner.castShadow = false;
    group.add(banner);
    disposables.push(bGeo, bMat, tex);
    batches[`banner_${kind}`] = 1;
    const towerCenterClear = Math.min(...info.towers.map((tw) => tw.rib));
    const towerEdgeClear = towerCenterClear - 0.67; // 1.34m 宽基座的内侧半宽
    const towerStandGap = Math.min(...info.towers.map((tw) => tw.standGap));
    const towerPoleGap = Math.min(...info.towers.map((tw) => tw.poleGap));
    const towerSignGap = Math.min(...info.towers.map((tw) => tw.signGap));
    const bannerHWorld = bannerH;
    const bannerBottom = bannerY - bannerHWorld * 0.5;
    site.meta = {
      s: +s.toFixed(2), lat: +lat.toFixed(2), beamY: +beamY.toFixed(2),
      clearance: +(bannerBottom - info.gC).toFixed(2),
      span: +(halfSpan * 2).toFixed(2), bannerW: +bannerW.toFixed(2),
      bannerBottom: +bannerBottom.toFixed(2),
      beamClearance: +(beamY - 0.52 - info.gC).toFixed(2),
      towerCenterClearance: +towerCenterClear.toFixed(2),
      towerEdgeClearance: +towerEdgeClear.toFixed(2),
      towerStandGap: +towerStandGap.toFixed(2),
      towerPoleGap: +towerPoleGap.toFixed(2),
      towerSignGap: +towerSignGap.toFixed(2),
      towerGround: info.towers.map((tw) => +tw.gy.toFixed(2)),
    };
  }

  for (const site of sites) buildPortal(site);

  if (world.pos.length) {
    const geo = geometryFromWorld(world);
    const mat = new THREE.MeshStandardMaterial({
      vertexColors: true, roughness: 0.44, metalness: 0.78, envMapIntensity: 0.95,
    });
    const mesh = new THREE.Mesh(geo, mat);
    mesh.name = 'RE_Truss';
    mesh.castShadow = true;
    mesh.receiveShadow = false;
    group.add(mesh);
    disposables.push(geo, mat);
    batches.truss = trussParts;
  }

  // 字体就绪后重绘全部横幅（首帧可能以回退字体生成）
  try {
    const fonts = document.fonts;
    if (fonts?.load) {
      Promise.all([
        fonts.load(`italic 900 72px "Barlow Condensed"`),
        fonts.load(`600 21px "Barlow Condensed"`),
      ]).then(() => { for (const fn of redrawers) fn(); for (const fn of redrawersLate) fn(); }).catch(() => {});
      fonts.ready?.then(() => { for (const fn of redrawers) fn(); for (const fn of redrawersLate) fn(); }).catch(() => {});
    }
  } catch { /* 字体重绘失败不影响几何与游戏 */ }

  // ── 2) 起点格纹发车线（贴地贴花，无碰撞）────────────────────────────────
  const startSite = sites.find((p) => p.kind === 'start');
  let gridMeta = null;
  if (startSite) {
    const sGrid = startSite.s + 0.55;
    const c = roadAt(sGrid, 0);
    const gy = terrain.heightOnMesh(c.x, c.z);
    const w = Math.min(2 * c.hw * 0.90, 22);
    const gridTex = makeCheckerTexture();
    const gridGeo = new THREE.PlaneGeometry(1, 1);
    gridGeo.rotateX(-Math.PI / 2);
    const gridMat = new THREE.MeshStandardMaterial({
      map: gridTex, transparent: true, opacity: 0.94, roughness: 0.86, metalness: 0.0,
      depthWrite: false, polygonOffset: true, polygonOffsetFactor: -10, polygonOffsetUnits: -10,
      side: THREE.DoubleSide,
    });
    const grid = new THREE.Mesh(gridGeo, gridMat);
    grid.name = 'RE_StartGrid';
    grid.position.set(c.x, gy + 0.065, c.z);
    grid.rotation.y = c.yaw;
    grid.scale.set(w, 1, 1.28);
    grid.renderOrder = 2;
    grid.receiveShadow = true;
    group.add(grid);
    disposables.push(gridGeo, gridMat, gridTex);
    batches.startGrid = 1;
    gridMeta = { s: +sGrid.toFixed(2), width: +w.toFixed(2), length: 1.28, lateral: 0 };
  }

  // ── 3) 拉力羽旗（InstancedMesh + GPU 风摆）──────────────────────────────
  const flagSpots = pickFeatherFlags(terrain, sites);
  /** @type {Record<string, {items:any[], tex:THREE.Texture|null, mesh:THREE.InstancedMesh|null}>} */
  const flagStyles = {
    accent: { items: [], tex: null, mesh: null },
    dark: { items: [], tex: null, mesh: null },
  };
  for (const sp of flagSpots) flagStyles[sp.style].items.push(sp);

  function featherGeometry() {
    const g = new THREE.PlaneGeometry(0.86, 2.86, 3, 10);
    // 旗面挂在旗杆右侧：x ∈ [0.04, 0.90]；下缘离地 0.62m → 上缘 3.48m
    g.translate(0.47, 0.62 + 1.43, 0);
    const pos = g.attributes.position;
    const aU = new Float32Array(pos.count);
    for (let i = 0; i < pos.count; i++) aU[i] = clamp((pos.getX(i) - 0.04) / 0.86, 0, 1);
    g.setAttribute('aU', new THREE.Float32BufferAttribute(aU, 1));
    return g;
  }
  function featherMaterial(tex) {
    const mat = new THREE.MeshStandardMaterial({ map: tex, roughness: 0.84, metalness: 0.0, side: THREE.DoubleSide });
    mat.onBeforeCompile = (shader) => {
      shader.uniforms.uTime = uTime;
      shader.vertexShader = shader.vertexShader
        .replace('#include <common>', '#include <common>\nuniform float uTime; attribute float aPhase; attribute float aU;')
        .replace('#include <begin_vertex>', `#include <begin_vertex>
          float _w = smoothstep(0.02, 0.94, aU);
          float _wave = sin(uTime * 3.5 + aPhase + aU * 2.3 + transformed.y * 2.1);
          transformed.z += _wave * 0.17 * _w;
          transformed.x += cos(uTime * 2.75 + aPhase * 1.31) * 0.055 * _w;
          transformed.y += _wave * 0.016 * _w;
        `);
    };
    mat.customProgramCacheKey = () => 'reFeather_v1';
    return mat;
  }

  const flagGeo = featherGeometry();
  disposables.push(flagGeo);
  const flagLog = [];
  for (const style of ['accent', 'dark']) {
    const st = flagStyles[style];
    if (!st.items.length) continue;
    const W = 128, H = 512, { cv, ctx } = makeCanvas(W, H);
    const redraw = () => { drawFeather(ctx, W, H, accentHex, style); st.tex.needsUpdate = true; };
    st.tex = finishTexture(cv);
    redraw();
    redrawersLate.push(redraw);
    const mat = featherMaterial(st.tex);
    const geo = flagGeo.clone();
    const phases = new Float32Array(st.items.length);
    const aPhase = new THREE.InstancedBufferAttribute(phases, 1);
    aPhase.setUsage(THREE.DynamicDrawUsage);
    geo.setAttribute('aPhase', aPhase);
    const mesh = new THREE.InstancedMesh(geo, mat, st.items.length);
    mesh.name = `RE_Feather_${style}`;
    mesh.frustumCulled = false;
    mesh.castShadow = false;
    mesh.receiveShadow = false;
    st.items.forEach((sp, i) => {
      dummy.position.set(sp.x, sp.y, sp.z);
      dummy.rotation.set(0, sp.yaw, 0);
      dummy.scale.set(1, 1, 1);
      dummy.updateMatrix();
      mesh.setMatrixAt(i, dummy.matrix);
      phases[i] = sp.phase;
      flagLog.push({ style, x: +sp.x.toFixed(2), z: +sp.z.toFixed(2), y: +sp.y.toFixed(2), s: sp.s, side: sp.side });
    });
    mesh.instanceMatrix.needsUpdate = true;
    group.add(mesh);
    disposables.push(geo, mat, st.tex);
    st.mesh = mesh;
    batches[`feather_${style}`] = st.items.length;
  }

  // 旗杆实例
  if (flagSpots.length) {
    const poleGeo = new THREE.CylinderGeometry(0.032, 0.052, 3.72, 6);
    poleGeo.translate(0, 1.86, 0);
    const poleMat = new THREE.MeshStandardMaterial({ color: 0x5f6a76, roughness: 0.46, metalness: 0.72, envMapIntensity: 0.9 });
    const poles = new THREE.InstancedMesh(poleGeo, poleMat, flagSpots.length);
    poles.name = 'RE_FlagPoles';
    poles.frustumCulled = false;
    poles.castShadow = true;
    flagSpots.forEach((sp, i) => {
      dummy.position.set(sp.x, sp.y + 0.02, sp.z);
      dummy.rotation.set(0, 0, 0);
      dummy.scale.set(1, 1, 1);
      dummy.updateMatrix();
      poles.setMatrixAt(i, dummy.matrix);
    });
    poles.instanceMatrix.needsUpdate = true;
    group.add(poles);
    disposables.push(poleGeo, poleMat);
    batches.flagPoles = flagSpots.length;
  }

  // 羽旗贴图同样在字体就绪后无需重绘（纯几何 livery），无需等待。
  let time = 0;
  function update(dt) {
    time += Math.min(Math.max(dt || 0, 0), 0.1);
    uTime.value = time;
  }

  function dispose() {
    if (group.parent) group.parent.remove(group);
    for (const d of disposables) d?.dispose?.();
    group.clear();
  }

  const summary = {
    accent: accentHex,
    portals: sites.map((p) => ({
      kind: p.kind, role: p.role, s: p.s, extra: p.extra, ...(p.meta || {}),
    })),
    flags: flagLog,
    startGrid: gridMeta,
    trussParts,
  };
  const portalMetas = sites.map((p) => ({
    kind: p.kind, role: p.role, s: p.s, extra: p.extra, ...(p.meta || {}),
  }));
  summary.validation = {
    portalKinds: sites.map((p) => p.kind),
    hasStart: sites.some((p) => p.kind === 'start'),
    hasFinish: sites.some((p) => p.kind === 'finish'),
    splitCount: sites.filter((p) => p.kind.startsWith('split')).length,
    hasStartGrid: !!gridMeta,
    flagCount: flagSpots.length,
    minBannerClearance: portalMetas.length ? Math.min(...portalMetas.map((p) => p.clearance)) : 0,
    minBeamClearance: portalMetas.length ? Math.min(...portalMetas.map((p) => p.beamClearance)) : 0,
    minTowerEdgeClearance: portalMetas.length ? Math.min(...portalMetas.map((p) => p.towerEdgeClearance)) : 0,
    minTowerStandGap: portalMetas.length ? Math.min(...portalMetas.map((p) => p.towerStandGap)) : 0,
    minTowerPoleGap: portalMetas.length ? Math.min(...portalMetas.map((p) => p.towerPoleGap)) : 0,
    minTowerSignGap: portalMetas.length ? Math.min(...portalMetas.map((p) => p.towerSignGap)) : 0,
    minFlagRouteClearance: flagSpots.length ? Math.min(...flagSpots.map((sp) => ribbonClearance(sp.x, sp.z))) : 0,
    minFlagEdgeClearance: flagSpots.length
      ? Math.min(...flagSpots.map((sp) => ribbonClearance(sp.x, sp.z))) - 0.92 // 旗面 0.86m + 风摆余量
      : 0,
    legacyFinishHidden,
  };
  group.userData.raceElements = summary;

  return {
    group, update, dispose,
    count: sites.length + flagSpots.length + (gridMeta ? 1 : 0),
    drawCalls: (world.pos.length ? 1 : 0) + sites.length + (gridMeta ? 1 : 0)
      + (flagStyles.accent.mesh ? 1 : 0) + (flagStyles.dark.mesh ? 1 : 0) + (flagSpots.length ? 1 : 0),
    batches,
    summary,
  };
}

export default createRaceElements;
