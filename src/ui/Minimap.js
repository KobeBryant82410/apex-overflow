// ============================================================================
// Minimap.js — 专业赛车小地图（纯 Canvas2D，零外部资源 / 零图片依赖）
// ----------------------------------------------------------------------------
// 【朝向方案】双模式，默认 car-up（rotating）：
//   · rotating：玩家锁定画布中心、箭头恒指屏幕正上方，整张地图按 -heading 旋转
//   · fixed    ：整条赛道固定全览（z 向下）、玩家图标随车头旋转
//   对应 Forza Motorsport「Map = Rotating / Fixed」双态；外部可通过
//   setOrientation('rotating'|'fixed') / toggleOrientation() 切换（默认 rotating）。
//   旋转模式补偿视角丢失：随图旋转的北向罗盘 + 视野外下一检查点边缘箭头。
//
// 【渲染架构】两层（MDN Optimizing canvas / web.dev Canvas performance）：
//   · 静态层：网格、赛道走廊(SECTIONS 变宽)、连续坡度色带、patch、跳台、
//     倾斜弯、漂移区、终点 —— 一次性预渲染到 OffscreenCanvas(2 px/m 世界贴图)，
//     每帧仅 1 次 drawImage + 一次 setTransform
//   · 动态层：CP 三态、前瞻箭头、车尾拖影、预烘焙玩家精灵、OFF TRACK、
//     罗盘/比例尺 —— 屏幕空间绘制，文字不随地图旋转（避免倒置）
//
// 数据全部来自 ../world/TrackSpec.js —— 与 Terrain.js 同源，无重复路线定义。
// ============================================================================

import {
  CHECKPOINTS, ROUTE, finishPos, driftZones,
  JUMPS, BANKED_TURNS, PATCHES, SECTIONS, WORLD_SIZE as TRACK_WORLD_SIZE,
} from '../world/TrackSpec.js';
import { SURFACES } from '../core/Config.js';

const TAU = Math.PI * 2;
const clamp = (v, a, b) => (v < a ? a : v > b ? b : v);
const wrapPi = (a) => { while (a > Math.PI) a -= TAU; while (a < -Math.PI) a += TAU; return a; };
const FONT = 'Consolas, "Roboto Mono", "SFMono-Regular", monospace';
const SURFACE_COLOR = {
  asphalt: { core: '#f2fbff', band: '#46c7ff', glow: 'rgba(70,199,255,0.35)' },
  gravel:  { core: '#ffe8b8', band: '#f3a73b', glow: 'rgba(243,167,59,0.32)' },
  mud:     { core: '#ffd1a1', band: '#b86a32', glow: 'rgba(184,106,50,0.34)' },
};

// 静态贴图按当前赛道世界尺寸动态定界：最大 1536px（≈1.42px/m @1080m），
// 既完整覆盖 960–1080m 大地图，又避免离屏画布过大导致每帧复制成本抵消收益。
const MAX_TEX_SIDE = 1536;
const SPRITE_SS = 2; // 玩家精灵超采样（HiDPI 下 1:1 设备像素）

function makeCanvas(w, h) {
  try {
    if (typeof OffscreenCanvas !== 'undefined') {
      const c = new OffscreenCanvas(w, h);
      if (c.getContext('2d')) return c;
    }
  } catch (e) { /* 老浏览器回退 DOM canvas */ }
  const c = document.createElement('canvas');
  c.width = w; c.height = h;
  return c;
}

// 64 级坡度色 LUT：平路青 → 中坡琥珀 → 陡坡红，连续插值避免三档色阶断层
function buildSlopeLUT() {
  const stops = [[0x37, 0xd6, 0xe6], [0xff, 0xc2, 0x33], [0xff, 0x41, 0x36]];
  const lut = [];
  for (let i = 0; i < 64; i++) {
    const t = i / 63 * 2;
    const seg = t < 1 ? 0 : 1;
    const u = t < 1 ? t : t - 1;
    const a = stops[seg], b = stops[seg + 1];
    lut.push(`rgb(${(a[0] + (b[0] - a[0]) * u) | 0},${(a[1] + (b[1] - a[1]) * u) | 0},${(a[2] + (b[2] - a[2]) * u) | 0})`);
  }
  return lut;
}

export class Minimap {
  constructor(canvas, terrain) {
    this.canvas = canvas;
    this.ctx = canvas.getContext('2d');
    this.terrain = terrain;
    this.mode = 'rotating'; // 'rotating'（默认）| 'fixed'

    this._heading = 0;
    this._headingInit = false;
    this._phi = 0;
    this._cos = 1; this._sin = 0;
    this._vx = 0; this._vz = 0; // 当前变换的世界中心
    this._px = 0; this._pz = 0; // 玩家真实世界坐标
    this._speed = 0;
    this._t = 0;

    this._trail = [];
    this._trailAcc = 0;
    this._lastTrail = null;
    this._slopeLUT = buildSlopeLUT();

    // 世界范围跟随地形/激活赛道（旧版写死 340m 导致大地图被裁切且比例错误）
    const worldSize = Math.max(240, Number(terrain?.size) || Number(terrain?.track?.worldSize) || TRACK_WORLD_SIZE);
    this._worldSize = worldSize;
    this._worldHalf = worldSize / 2;
    this._texPpm = Math.min(2, MAX_TEX_SIDE / worldSize);
    this._texSize = Math.max(256, Math.round(worldSize * this._texPpm));
    this._texOrg = -this._worldHalf;

    this._buildRouteSamples();
    this._buildArrowSprite();
    this._buildStaticLayer();
    this.resize();
  }

  // —— 对外：朝向切换（对齐 Forza Rotating / Fixed 双态）——
  setOrientation(mode) { this.mode = mode === 'fixed' ? 'fixed' : 'rotating'; }
  toggleOrientation() { this.mode = this.mode === 'rotating' ? 'fixed' : 'rotating'; }

  // 同步后备缓冲到 CSS 尺寸 × DPR；所有绘制使用 CSS 像素坐标
  resize() {
    const dpr = clamp((typeof window !== 'undefined' && window.devicePixelRatio) || 1, 1, 2);
    const cssW = this.canvas.clientWidth || 128;
    const cssH = this.canvas.clientHeight || 128;
    const bw = Math.max(1, Math.round(cssW * dpr));
    const bh = Math.max(1, Math.round(cssH * dpr));
    if (this.canvas.width !== bw || this.canvas.height !== bh) {
      this.canvas.width = bw; this.canvas.height = bh;
    }
    this.W = cssW; this.H = cssH;
    this.cx = cssW * 0.5; this.cy = cssH * 0.5;
    this._zoom = cssW / 150;               // rotating：约 150m 视野宽（紧凑雷达也能看清弯道与下一检查点）
    this._fit = (Math.min(cssW, cssH) * 0.94) / this._worldSize; // fixed：整条赛道全览
    this.scale = this._zoom;
    this._dpr = dpr;
  }

  _buildRouteSamples() {
    const pts = [];
    for (let i = 0; i < ROUTE.length - 1; i++) {
      const a = ROUTE[i], b = ROUTE[i + 1];
      const dx = b.x - a.x, dz = b.z - a.z;
      const len = Math.hypot(dx, dz) || 1;
      const steps = Math.max(2, Math.ceil(len / 3));
      const sec = SECTIONS.find((s) => i >= s.from && i < s.to);
      const halfW = sec ? sec.width : 12;
      const surface = ['asphalt', 'gravel', 'mud'].includes(sec?.surface) ? sec.surface : 'asphalt';
      for (let k = i === 0 ? 0 : 1; k <= steps; k++) {
        const t = k / steps;
        pts.push({ x: a.x + dx * t, z: a.z + dz * t, halfW, cum: 0, grade: 0, surface });
      }
    }
    for (let i = 0; i < pts.length; i++) {
      const a = pts[Math.max(0, i - 1)], b = pts[Math.min(pts.length - 1, i + 1)];
      const d = Math.hypot(b.x - a.x, b.z - a.z) || 1;
      pts[i].grade = Math.abs(this.terrain.heightOnMesh(b.x, b.z) - this.terrain.heightOnMesh(a.x, a.z)) / d;
      if (i > 0) pts[i].cum = pts[i - 1].cum + Math.hypot(pts[i].x - pts[i - 1].x, pts[i].z - pts[i - 1].z);
    }
    this._route = pts;
  }

  // 玩家箭头预烘焙成带辉光精灵：每帧只 drawImage，避免逐帧 shadowBlur
  _buildArrowSprite() {
    const S = 40 * SPRITE_SS;
    const cv = makeCanvas(S, S);
    const c = cv.getContext('2d');
    c.setTransform(SPRITE_SS, 0, 0, SPRITE_SS, 20, 20);
    c.beginPath();
    c.moveTo(0, -11); c.lineTo(6.5, 8); c.lineTo(0, 4.5); c.lineTo(-6.5, 8);
    c.closePath();
    c.shadowColor = 'rgba(56,232,255,0.95)'; c.shadowBlur = 14;
    const grad = c.createLinearGradient(0, -12, 0, 9);
    grad.addColorStop(0, '#ffffff');
    grad.addColorStop(0.58, '#c8f7ff');
    grad.addColorStop(1, '#49d7ff');
    c.fillStyle = grad; c.fill();
    c.shadowBlur = 0;
    c.lineWidth = 1.1; c.strokeStyle = 'rgba(5,12,20,0.92)'; c.stroke();
    c.beginPath(); c.moveTo(0, -6.5); c.lineTo(0, 2.8);
    c.strokeStyle = 'rgba(10,34,52,0.72)'; c.lineWidth = 1.4; c.stroke();
    c.beginPath(); c.moveTo(-5.2, 6.6); c.lineTo(5.2, 6.6);
    c.strokeStyle = 'rgba(56,232,255,0.95)'; c.lineWidth = 1.6; c.stroke();
    this._arrow = cv;
  }

  // 静态世界层：一次预渲染，之后每帧一次 drawImage + 旋转变换
  _buildStaticLayer() {
    const TEX_PPM = this._texPpm;
    const TEX_SIZE = this._texSize;
    const TEX_ORG = this._texOrg;
    const WH = this._worldHalf;
    const cv = makeCanvas(TEX_SIZE, TEX_SIZE);
    const c = cv.getContext('2d');
    c.setTransform(1, 0, 0, 1, 0, 0);
    c.fillStyle = '#070b11'; c.fillRect(0, 0, TEX_SIZE, TEX_SIZE);
    // 世界坐标 → 贴图坐标（z 向贴图 +y，与运行期变换一致）
    c.setTransform(TEX_PPM, 0, 0, TEX_PPM, -TEX_ORG * TEX_PPM, -TEX_ORG * TEX_PPM);

    for (const step of [20, 100]) { // 细网格 / 主网格
      c.strokeStyle = step === 100 ? 'rgba(120,165,205,0.12)' : 'rgba(120,165,205,0.055)';
      c.lineWidth = step === 100 ? 0.9 : 0.5;
      c.beginPath();
      for (let v = -Math.ceil(WH / step) * step; v <= WH; v += step) {
        c.moveTo(v, -WH); c.lineTo(v, WH);
        c.moveTo(-WH, v); c.lineTo(WH, v);
      }
      c.stroke();
    }
    c.save();
    c.setLineDash([2.5, 2.5]);
    c.strokeStyle = 'rgba(150,190,220,0.16)'; c.lineWidth = 0.6;
    c.strokeRect(-WH, -WH, WH * 2, WH * 2); // 场地边界（跟随当前激活赛道世界尺寸）
    c.restore();

    // 漂移区虚线圈（文字留给动态层，保持正向）
    c.save();
    c.setLineDash([2.4, 2.4]);
    c.lineWidth = 0.6; c.strokeStyle = 'rgba(255,176,32,0.32)';
    for (const z of driftZones) { c.beginPath(); c.arc(z.x, z.z, z.r, 0, TAU); c.stroke(); }
    c.restore();

    // 倾斜弯：外虚线圈 + 内实线圈
    for (const b of BANKED_TURNS) {
      c.save(); c.setLineDash([1.5, 2.5]);
      c.strokeStyle = 'rgba(186,130,255,0.20)'; c.lineWidth = 0.6;
      c.beginPath(); c.arc(b.x, b.z, b.rOut, 0, TAU); c.stroke();
      c.restore();
      c.strokeStyle = 'rgba(186,130,255,0.38)'; c.lineWidth = 0.7;
      c.beginPath(); c.arc(b.x, b.z, Math.max(2, b.rIn), 0, TAU); c.stroke();
    }

    // 路面附着区：仅绘制干泥槽与碎石带（零水体：未知/历史类型一律不画）
    for (const p of (this.terrain.patches || PATCHES)) {
      if (p.type === 'mud') {
        c.beginPath(); c.arc(p.x, p.z, p.r, 0, TAU);
        c.fillStyle = 'rgba(138,98,54,0.50)'; c.fill();
        c.save(); c.setLineDash([1, 1.5]);
        c.strokeStyle = 'rgba(190,140,82,0.80)'; c.lineWidth = 0.7; c.stroke();
        c.restore();
      } else if (p.type === 'gravel') {
        c.beginPath(); c.arc(p.x, p.z, p.r, 0, TAU);
        c.fillStyle = 'rgba(190,170,130,0.20)'; c.fill();
        c.fillStyle = 'rgba(220,205,170,0.55)';
        for (let k = 0; k < 7; k++) {
          const a = k * 2.399 + p.x * 0.1;
          const rr = p.r * (0.25 + 0.6 * ((k * 7 % 11) / 11));
          c.fillRect(p.x + Math.cos(a) * rr, p.z + Math.sin(a) * rr, 0.8, 0.8);
        }
      }
    }

    // 赛道走廊：先铺深色路基，再按路面材质铺沥青 / 沙石 / 泥地色带
    const R = this._route;
    c.lineJoin = 'round'; c.lineCap = 'round';
    for (let i = 1; i < R.length; i++) {
      c.strokeStyle = 'rgba(4,8,13,0.92)';
      c.lineWidth = 2 * R[i].halfW + 3.2;
      c.beginPath(); c.moveTo(R[i - 1].x, R[i - 1].z); c.lineTo(R[i].x, R[i].z); c.stroke();
    }
    for (let i = 1; i < R.length; i++) {
      const sc = SURFACE_COLOR[R[i].surface] || SURFACE_COLOR.asphalt;
      c.strokeStyle = sc.band;
      c.globalAlpha = 0.72;
      c.lineWidth = Math.max(2.8, R[i].halfW * 0.52);
      c.beginPath(); c.moveTo(R[i - 1].x, R[i - 1].z); c.lineTo(R[i].x, R[i].z); c.stroke();
    }
    c.globalAlpha = 1;
    // 中心高光走线：坡度越陡越偏琥珀，平路保持高亮路面本色
    for (let i = 1; i < R.length; i++) {
      const sc = SURFACE_COLOR[R[i].surface] || SURFACE_COLOR.asphalt;
      const g = clamp(R[i].grade / 0.52, 0, 1);
      c.strokeStyle = g > 0.62 ? '#ffc45c' : sc.core;
      c.globalAlpha = 0.95;
      c.lineWidth = (g > 0.54 ? 1.8 : 1.35) / 1.25;
      c.beginPath(); c.moveTo(R[i - 1].x, R[i - 1].z); c.lineTo(R[i].x, R[i].z); c.stroke();
    }
    c.globalAlpha = 1;

    // 行进方向箭标（每 ~38m）
    let lastChev = 0;
    c.strokeStyle = 'rgba(255,255,255,0.68)'; c.lineWidth = 1.05;
    c.beginPath();
    for (let i = 1; i < R.length; i++) {
      if (R[i].cum - lastChev < 38) continue;
      lastChev = R[i].cum;
      const a = R[i - 1], b = R[i];
      const dx = b.x - a.x, dz = b.z - a.z, l = Math.hypot(dx, dz) || 1;
      const ux = dx / l, uz = dz / l, px = -uz, pz = ux, L = 4.2;
      c.moveTo(b.x - ux * L * 0.15 + px * L * 0.55, b.z - uz * L * 0.15 + pz * L * 0.55);
      c.lineTo(b.x + ux * L * 0.85, b.z + uz * L * 0.85);
      c.lineTo(b.x - ux * L * 0.15 - px * L * 0.55, b.z - uz * L * 0.15 - pz * L * 0.55);
    }
    c.stroke();

    // 跳台三角
    for (const j of JUMPS) {
      const ux = Math.cos(j.rot), uz = Math.sin(j.rot), px = -uz, pz = ux, L = 5;
      c.beginPath();
      c.moveTo(j.x + ux * L, j.z + uz * L);
      c.lineTo(j.x - ux * L * 0.7 + px * L * 0.75, j.z - uz * L * 0.7 + pz * L * 0.75);
      c.lineTo(j.x - ux * L * 0.7 - px * L * 0.75, j.z - uz * L * 0.7 - pz * L * 0.75);
      c.closePath();
      c.fillStyle = 'rgba(255,176,32,0.88)'; c.fill();
      c.strokeStyle = 'rgba(8,12,18,0.9)'; c.lineWidth = 0.5; c.stroke();
    }

    // 起点 / 终点棋盘横幅（垂直行进方向）
    const drawChecker = (x, z, dx, dz, tone) => {
      const l = Math.hypot(dx, dz) || 1;
      c.save();
      c.translate(x, z);
      c.rotate(Math.atan2(dx / l, -dz / l));
      c.fillStyle = 'rgba(4,8,13,0.9)';
      c.fillRect(-7.8, -3.8, 15.6, 7.6);
      for (let k = 0; k < 6; k++) {
        c.fillStyle = k % 2 ? '#0c1219' : tone;
        c.fillRect(k * 2.4 - 7.2, -3.2, 2.4, 6.4);
        c.fillStyle = k % 2 ? tone : '#0c1219';
        c.fillRect(k * 2.4 - 7.2, 0, 2.4, 3.2);
      }
      c.restore();
    };
    const s0 = ROUTE[0], s1 = ROUTE[1];
    drawChecker(s0.x, s0.z, s1.x - s0.x, s1.z - s0.z, '#8ff0ff');
    const p1 = ROUTE[ROUTE.length - 2], p2 = finishPos;
    drawChecker(p2.x, p2.z, p2.x - p1.x, p2.z - p1.z, '#ffd166');
    this._static = cv;
  }

  _w2s(wx, wz) {
    const dx = wx - this._vx, dz = wz - this._vz;
    const c = this._cos, s = this._sin;
    return { x: this.cx + (dx * c - dz * s) * this.scale, y: this.cy + (dx * s + dz * c) * this.scale };
  }

  _visible(s, m = 24) { return s.x > -m && s.x < this.W + m && s.y > -m && s.y < this.H + m; }

  update(dt, vehicle, scoring) {
    dt = clamp(dt || 0, 0, 0.1);
    this._t += dt;

    const p = vehicle.position, q = vehicle.quaternion;
    const fx = -(2 * (q.x * q.z + q.w * q.y));
    const fz = -(1 - 2 * (q.x * q.x + q.y * q.y));
    const raw = Math.atan2(fx, -fz);
    if (!this._headingInit) { this._heading = raw; this._headingInit = true; }
    else this._heading += wrapPi(raw - this._heading) * (1 - Math.exp(-dt * 9)); // 帧率无关平滑

    const fixed = this.mode === 'fixed';
    this._phi = fixed ? 0 : -this._heading;
    this._cos = Math.cos(this._phi); this._sin = Math.sin(this._phi);
    this._vx = fixed ? 0 : p.x; this._vz = fixed ? 0 : p.z;
    this._px = p.x; this._pz = p.z;
    this._speed = Math.max(0, vehicle.speedKmh || 0);
    // 速度越快视野越宽（赛车游戏常见速度自适应地图），固定模式保持整图全览
    const speedZoom = 1 - 0.22 * clamp(this._speed / 190, 0, 1);
    this.scale = fixed ? this._fit : this._zoom * speedZoom;

    this._trailAcc += dt;
    if (this._trailAcc >= 0.045) {
      this._trailAcc = 0;
      if (this._lastTrail && Math.hypot(p.x - this._lastTrail.x, p.z - this._lastTrail.z) > 12) this._trail.length = 0;
      this._trail.push({ x: p.x, z: p.z });
      if (this._trail.length > 42) this._trail.shift();
      this._lastTrail = { x: p.x, z: p.z };
    }

    const c = this.ctx;
    c.setTransform(this._dpr, 0, 0, this._dpr, 0, 0);
    c.clearRect(0, 0, this.W, this.H);
    this._drawVignette(c);
    this._drawStatic(c);
    this._drawTrail(c);
    this._drawDynamicLabels(c);
    this._drawCheckpoints(c, scoring);
    this._drawNextTarget(c, scoring);
    this._drawPlayer(c, scoring, fixed);
    this._drawOverlay(c, scoring);
  }

  _drawVignette(c) {
    c.fillStyle = '#070b11';
    c.fillRect(0, 0, this.W, this.H);
    const g = c.createRadialGradient(this.cx, this.cy, 8, this.cx, this.cy, Math.max(this.W, this.H) * 0.62);
    g.addColorStop(0, 'rgba(22,40,58,0.20)');
    g.addColorStop(1, 'rgba(2,4,8,0.35)');
    c.fillStyle = g;
    c.fillRect(0, 0, this.W, this.H);
  }

  // 一次 setTransform + 一次 drawImage 完成整张静态地图的平移/旋转/缩放
  _drawStatic(c) {
    const TEX_PPM = this._texPpm;
    const TEX_ORG = this._texOrg;
    const k = this.scale / TEX_PPM;
    c.save();
    c.translate(this.cx, this.cy);
    c.rotate(this._phi);
    c.scale(k, k);
    c.drawImage(this._static, (TEX_ORG - this._vx) * TEX_PPM, (TEX_ORG - this._vz) * TEX_PPM);
    c.restore();
  }

  _drawTrail(c) {
    const T = this._trail;
    if (T.length < 2) return;
    const intensity = clamp(this._speed / 70, 0.20, 1);
    c.lineCap = 'round';
    for (let i = 1; i < T.length; i++) {
      const a = this._w2s(T[i - 1].x, T[i - 1].z), b = this._w2s(T[i].x, T[i].z);
      if (!this._visible(a, 8) && !this._visible(b, 8)) continue;
      const f = i / T.length;
      c.beginPath(); c.moveTo(a.x, a.y); c.lineTo(b.x, b.y);
      c.strokeStyle = `rgba(120,235,255,${(f * intensity * 0.60).toFixed(3)})`;
      c.lineWidth = 1 + 2 * f;
      c.stroke();
    }
  }

  // 文字标签在屏幕层：随位置移动但永不变向，按可见性剔除（label declutter）
  _drawDynamicLabels(c) {
    c.textAlign = 'center'; c.textBaseline = 'middle';
    c.font = `600 7.5px ${FONT}`;
    for (const z of driftZones) {
      const s = this._w2s(z.x, z.z);
      if (!this._visible(s, 30)) continue;
      c.fillStyle = 'rgba(255,176,32,0.52)';
      c.fillText(`DRIFT ${z.speed}`, s.x, s.y - z.r * this.scale - 4);
    }
    c.font = `600 7px ${FONT}`;
    for (const b of BANKED_TURNS) {
      const s = this._w2s(b.x, b.z);
      if (!this._visible(s, 30)) continue;
      c.fillStyle = 'rgba(186,130,255,0.48)';
      c.fillText('BANK', s.x, s.y + b.rOut * this.scale + 5);
    }
    const f = this._w2s(finishPos.x, finishPos.z);
    if (this._visible(f, 20)) {
      c.font = `bold 7.5px ${FONT}`; c.fillStyle = '#ffd98a';
      c.fillText('FINISH', f.x, f.y - 10);
    }
  }

  _drawCheckpoints(c, scoring) {
    c.textAlign = 'center'; c.textBaseline = 'middle';
    c.font = `bold 7.5px ${FONT}`;
    CHECKPOINTS.forEach((cp, i) => {
      const s = this._w2s(cp.x, cp.z);
      if (!this._visible(s, 14)) return;
      const passed = i < scoring.cpIndex;
      const current = i === scoring.cpIndex;
      const col = passed ? '#ffb020' : current ? '#38e8ff' : '#b7c8da';
      if (current) {
        const pulse = 6.4 + Math.sin(this._t * 5) * 1.6;
        c.beginPath(); c.arc(s.x, s.y, pulse, 0, TAU);
        c.strokeStyle = 'rgba(56,232,255,0.72)'; c.lineWidth = 1.4; c.stroke();
        c.beginPath();
        for (let k = 0; k < 4; k++) {
          const a = k * Math.PI * 0.5 + Math.PI * 0.25;
          c.moveTo(s.x + Math.cos(a) * (pulse - 2.3), s.y + Math.sin(a) * (pulse - 2.3));
          c.lineTo(s.x + Math.cos(a) * (pulse + 2.3), s.y + Math.sin(a) * (pulse + 2.3));
        }
        c.strokeStyle = 'rgba(170,245,255,0.85)'; c.lineWidth = 1.1; c.stroke();
        c.shadowColor = '#38e8ff'; c.shadowBlur = 8;
      }
      c.beginPath(); c.arc(s.x, s.y, passed ? 3.4 : current ? 4.3 : 2.9, 0, TAU);
      c.fillStyle = col; c.fill();
      c.shadowBlur = 0;
      c.strokeStyle = 'rgba(5,10,16,0.92)'; c.lineWidth = 0.9; c.stroke();
      c.fillStyle = current ? '#e8fcff' : passed ? '#ffe4ad' : 'rgba(220,232,244,0.85)';
      if (current || passed || Math.abs(i - scoring.cpIndex) <= 1) {
        c.fillText(String(i + 1).padStart(2, '0'), s.x, s.y - 10.5);
      }
    });
  }

  // 视野外目标边缘指示：补偿「车头朝上只见周边」的固有局限
  // （拉力用 pace notes 解决，这里用边缘箭头 + 距离提供前瞻信息）
  _drawNextTarget(c, scoring) {
    const done = scoring.cpIndex >= CHECKPOINTS.length;
    const target = done ? finishPos : CHECKPOINTS[scoring.cpIndex];
    const ps = this._w2s(this._px, this._pz);
    const ts = this._w2s(target.x, target.z);
    const dx = ts.x - ps.x, dy = ts.y - ps.y;
    const dist = Math.hypot(dx, dy);
    const R = Math.min(this.W, this.H) * 0.37;
    if (dist <= R && this._visible(ts, 0)) return;

    const k = R / (dist || 1);
    const ex = clamp(ps.x + dx * k, 15, this.W - 15);
    const ey = clamp(ps.y + dy * k, 16, this.H - 16);
    const ux = dx / (dist || 1), uy = dy / (dist || 1);
    const px = -uy, py = ux, L = 6;
    const col = done ? '#ffd98a' : '#38e8ff';
    c.beginPath();
    c.moveTo(ex + ux * L, ey + uy * L);
    c.lineTo(ex - ux * L * 0.4 + px * L * 0.8, ey - uy * L * 0.4 + py * L * 0.8);
    c.lineTo(ex - ux * L * 0.4 - px * L * 0.8, ey - uy * L * 0.4 - py * L * 0.8);
    c.closePath();
    c.fillStyle = col; c.globalAlpha = 0.9; c.fill(); c.globalAlpha = 1;

    const meters = Math.hypot(target.x - this._px, target.z - this._pz) | 0;
    c.font = `bold 8px ${FONT}`; c.fillStyle = col;
    c.textAlign = 'center'; c.textBaseline = 'middle';
    // 顶部有角标与北向标：靠近上缘的目标标签改画在箭头下方，避免文字叠在一起。
    const labelY = ey < 36 ? ey + 16 : ey - 11;
    c.fillText(`${done ? 'FINISH' : 'CP ' + String(scoring.cpIndex + 1).padStart(2, '0')} ${meters}m`, ex, labelY);
  }

  _drawPlayer(c, scoring, fixed) {
    const ps = this._w2s(this._px, this._pz);
    const cx = ps.x, cy = ps.y;
    const spd = clamp(this._speed / 180, 0, 1);

    // 赛车游戏式定位环：外圈脉冲 + 中心光晕，任何地图底色下都能一眼找到车
    c.save();
    c.beginPath(); c.arc(cx, cy, 12.5 + Math.sin(this._t * 4.5) * 0.9, 0, TAU);
    c.strokeStyle = `rgba(56,232,255,${(0.38 + spd * 0.25).toFixed(3)})`; c.lineWidth = 1.4; c.stroke();
    const halo = c.createRadialGradient(cx, cy, 0, cx, cy, 20);
    halo.addColorStop(0, `rgba(56,232,255,${(0.22 + spd * 0.16).toFixed(3)})`);
    halo.addColorStop(1, 'rgba(56,232,255,0)');
    c.fillStyle = halo; c.beginPath(); c.arc(cx, cy, 20, 0, TAU); c.fill();
    c.restore();

    if (spd > 0.1) {
      const g = c.createLinearGradient(0, cy, 0, cy + 21);
      g.addColorStop(0, `rgba(56,232,255,${(0.42 * spd).toFixed(3)})`);
      g.addColorStop(1, 'rgba(56,232,255,0)');
      c.fillStyle = g; c.fillRect(cx - 4.5, cy + 3.5, 9, 24);
    }

    c.save();
    c.translate(cx, cy);
    c.rotate(fixed ? this._heading : 0);
    c.drawImage(this._arrow, -18, -18, 36, 36);
    c.restore();

    if (scoring.offTrack) {
      const r = 12.5 + Math.sin(this._t * 7) * 1.8;
      c.beginPath(); c.arc(cx, cy, r, 0, TAU);
      c.strokeStyle = 'rgba(255,59,48,0.85)'; c.lineWidth = 2; c.stroke();
      c.beginPath(); c.arc(cx, cy, r + 3.5, 0, TAU);
      c.strokeStyle = 'rgba(255,59,48,0.25)'; c.lineWidth = 1; c.stroke();
    }
  }

  _drawOverlay(c, scoring) {
    const W = this.W, H = this.H;
    c.textBaseline = 'alphabetic'; c.textAlign = 'left';
    const cpLabel = `CP ${String(Math.min(scoring.cpIndex, CHECKPOINTS.length)).padStart(2, '0')}/${CHECKPOINTS.length}`;
    // 单行迷你角标：只保留检查点进度，给路线和下一目标让出画面。
    c.fillStyle = 'rgba(5, 9, 14, 0.78)';
    c.fillRect(4, 4, 48, 16);
    c.fillStyle = '#38e8ff'; c.fillRect(4, 4, 2.2, 16);
    c.font = `bold 9px ${FONT}`;
    c.fillStyle = '#effcff';
    c.fillText(cpLabel, 10, 15.5);

    // 随图旋转的北向标记：世界 +Z 在当前变换下的屏幕方向
    const gx = W - 14, gy = 14;
    c.beginPath(); c.arc(gx, gy, 9, 0, TAU);
    c.fillStyle = 'rgba(8,14,22,0.80)'; c.fill();
    c.strokeStyle = 'rgba(255,255,255,0.18)'; c.lineWidth = 0.9; c.stroke();
    const nx = -Math.sin(this._phi), ny = Math.cos(this._phi);
    c.beginPath();
    c.moveTo(gx + nx * 6.4, gy + ny * 6.4);
    c.lineTo(gx - ny * 2.6 - nx * 1.7, gy + nx * 2.6 - ny * 1.7);
    c.lineTo(gx + ny * 2.6 - nx * 1.7, gy - nx * 2.6 - ny * 1.7);
    c.closePath();
    c.fillStyle = '#ffb000'; c.fill();
    c.font = `bold 6.5px ${FONT}`; c.textAlign = 'center'; c.fillStyle = '#c6d2de';
    c.fillText('N', gx - nx * 11.5, gy - ny * 11.5 + 2.2);

    const bar = Math.max(20, 50 * this.scale), bx = 7, by = H - 9;
    c.strokeStyle = 'rgba(220,240,255,0.55)'; c.lineWidth = 1;
    c.beginPath();
    c.moveTo(bx, by); c.lineTo(bx + bar, by);
    c.moveTo(bx, by - 2.5); c.lineTo(bx, by + 2.5);
    c.moveTo(bx + bar, by - 2.5); c.lineTo(bx + bar, by + 2.5);
    c.stroke();
    c.textAlign = 'left'; c.font = `600 7px ${FONT}`; c.fillStyle = 'rgba(180,200,220,0.75)';
    c.fillText('50m', bx + bar + 5, by + 2.5);

    if (scoring.offTrack) {
      const a = 0.22 + 0.14 * Math.sin(this._t * 7);
      c.strokeStyle = `rgba(255,59,48,${a.toFixed(3)})`; c.lineWidth = 3;
      c.strokeRect(1.5, 1.5, W - 3, H - 3);
      c.textAlign = 'center'; c.font = `bold 12px ${FONT}`;
      c.fillStyle = '#ff3b30'; c.shadowColor = '#ff3b30'; c.shadowBlur = 12;
      c.fillText('OFF TRACK', this.cx, this.cy + 29);
      c.shadowBlur = 0;
    }
  }
}
