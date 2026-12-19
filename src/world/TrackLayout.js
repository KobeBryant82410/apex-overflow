// ============================================================================
// TrackLayout.js — 赛道场景布局规范（纯数据 + 纯函数，零 three 依赖，Node 可测）
// ----------------------------------------------------------------------------
// 回答三个问题：“观众应该在哪里 / 赛道边上有什么 / 赛道中间有什么参照物”。
// 所有摆放都由本模块算好后交给 TrackDressing（布景）与 Crowd（观众）消费，
// 两个模块不再各自随机撒点。
//
// 一、观众（只在“安全且好看”的位置）
//   依据 Motorsport UK《Stage Rally Safety Requirements》§7.12 与 Annex G：
//     · §7.12.1 “High ground is usually the better place to be … aim for at least
//       2 metres above the level of the track” → 高地优先（大回环爬坡高侧）。
//     · §7.12.2 危险点必须把观众挡在远处或高地上。
//     · Annex G：弯道外侧的失控缓冲区（box junction / run-off）属于禁区。
//   落地规则：
//     · 起终点围场看台（车道最规整、车速最低、有护栏+看台隔离）：START 两侧、FINISH 下坡侧。
//     · 慢速发夹弯外侧的“观众坡”：铁砧回头弯 CP3(82°)、窄头发夹 CP7(87°)——
//       退到护栏折点外 ≥6.8m（距赛道中心线 ≥18m），轮胎墙挡在最前。
//     · 高地观赏区：大回环爬坡末段右手侧高地（比相邻路面实测高 2–7m）。
//     · 快速弯/出弯外侧（CP1 落地高速弯、CP2、CP4、CP5、CP6、CP10 116° 高速出口）
//       全部是缓冲/失控区 → 0 观众，只放箭头牌 + 轮胎墙。
//     · 跳台/泥潭等危险段（HAZARDS）区间内 → 0 观众。
//
// 二、赛道边（从护栏 11.6m 向外分带，逐带递增距离）
//    护栏(11.6) → 箭头牌/警示牌/轮胎墙(护栏或路缘外 1.0–1.5m) → 看台前排(再外 4.3m)
//    → 看台/观众坡(至 ~24m) → 维修帐篷·灯柱(看台后排之后) → 自然散石/草丛
//    直道：赞助商牌（两侧成对、朝向来车）+ 距离牌 200m/100m/50m；无杂物堆。
//    弯道：外侧箭头牌（左弯 «« / 右弯 »»，弯越急排得越长）+ 外侧轮胎墙。
//    危险段：CAUTION / JUMP 牌（两侧）+ 锥桶导流 + 跳台唇两侧轮胎垛。
//    发夹：另有 SPECTATORS 观众区牌 + 观众坡。
//
// 三、路面中间（只允许贴地平面，不能有任何会挡车的实体）
//    漆画导向箭头（直道加速 / 弯前转向箭头）、发车格、START 字、终点格纹、
//    制动区琥珀减速横杠、制动/漂移刹车痕（全部为贴地 ~5cm 的平面贴花）。
//
// 弧长约定：布局统一使用“可见路面中心线（centripetal Catmull-Rom）弧长” s，
//   范围 [0, ROAD_LEN]。路面点 roadAt(s, lateral)；路侧点 roadside(s, side, extra)
//   会自动退到“路缘外 0.65m”与“折线护栏 11.6m”两者更外侧，保证任何道具既不在
//   路面上、也不在护栏内侧。side: -1 = 行进方向左侧, +1 = 右侧。
//   发夹观众坡另用 railVertex()（折线护栏的 miter 折点）沿角平分线扇形展开。
// ============================================================================

import {
  ROUTE, CHECKPOINTS, JUMPS, PATCHES,
  distanceToRoute, HALF, routeHalfWidth, heightAt,
} from './TrackSpec.js';
import { RAIL, computeRailLayout } from './RailLayout.js';

const clamp = (v, a, b) => (v < a ? a : v > b ? b : v);
const lerp = (a, b, t) => a + (b - a) * t;
const smooth01 = (t) => { t = clamp(t, 0, 1); return t * t * (3 - 2 * t); };

// ---------------------------------------------------------------------------
// 0) 常量
// ---------------------------------------------------------------------------
export const RAIL_OFFSET = 11.6;          // 与 Terrain.RAIL.offset 一致
export const RAIL_EDGE_MARGIN = RAIL.edgeMargin; // 护栏到可见路面边缘的安全净空（3.0m）
export const LIM = HALF - 1.5;            // 168.5：与 Terrain 护栏边界钳制一致
export const ROAD_EDGE_MARGIN = 0.65;     // 道具离路缘（ribbon 外沿）的最小余量

export const STAND = {
  colPitch: 1.78,      // 同排座位间距（m）
  rowPitch: 1.55,      // 看台排距（m）
  bankRowPitch: 1.8,   // 观众坡排距（站立，视线越过前排）
  tierRise: 0.5,       // 看台每排抬高（m）
  plankH: 0.46,        // 踏板厚
  plankD: 1.5,         // 踏板深
  baseLift: 0.12,      // 第一排踏板中心离地
  seatBase: 0.35,      // 第一排座位脚底离地 = baseLift + plankH/2
  pad: 1.9,            // 踏板宽度比座位跨度多出的余量
};

// 牌板图集单元（与 TrackDressing.signAtlas 的 4×4 图集一一对应）
export const SIGN_CELLS = {
  SPONSOR: [0, 1, 2, 3],
  CHEVRON_R: 4, CHEVRON_L: 5,
  DIST_200: 6, DIST_100: 7, DIST_50: 8,
  START: 9, CAUTION: 10, FINISH: 11,
  SPECTATORS: 12, JUMP: 13,
  SLOW_40: 14, SLOW_60: 15, // 14 = '40 / SLOW · HAIRPIN'，15 = '60 / SLOW · CAUTION'
};
export const SIGN_ATLAS = { cols: 4, rows: 4, cellW: 256, cellH: 128 };

// 路面贴花图集单元（TrackDressing.decalAtlas 的 4×2 图集）
export const DECAL_CELLS = { ARROW: 0, ARROW_L: 1, ARROW_R: 2, GRID: 3, CHECKER: 4, START: 5, SKID: 6, BRAKE: 7 };
export const DECAL_ATLAS = { cols: 4, rows: 2, cell: 256 };

// ---------------------------------------------------------------------------
// 1) ROUTE 折线参数化（护栏 / 折点）
// ---------------------------------------------------------------------------
export const VERTEX_S = [];
export const SEGMENTS = [];
{
  let acc = 0;
  for (let i = 0; i < ROUTE.length - 1; i++) {
    const a = ROUTE[i], b = ROUTE[i + 1];
    const dx = b.x - a.x, dz = b.z - a.z, len = Math.hypot(dx, dz);
    const tx = dx / len, tz = dz / len;
    VERTEX_S.push(acc);
    // rx,rz = 行进方向右手侧法线（side = +1 的一侧）
    SEGMENTS.push({ i, a, b, s0: acc, s1: acc + len, len, tx, tz, rx: -tz, rz: tx });
    acc += len;
  }
  VERTEX_S.push(acc);
}
export const ROUTE_LEN = VERTEX_S[VERTEX_S.length - 1];

export function routeAt(s) {
  s = clamp(s, 0, ROUTE_LEN);
  let i = 0;
  while (i < SEGMENTS.length - 1 && s > SEGMENTS[i].s1) i++;
  const g = SEGMENTS[i], t = clamp((s - g.s0) / g.len, 0, 1);
  return {
    x: g.a.x + (g.b.x - g.a.x) * t, z: g.a.z + (g.b.z - g.a.z) * t,
    tx: g.tx, tz: g.tz, rx: g.rx, rz: g.rz, seg: i, t, s,
  };
}

// ---------------------------------------------------------------------------
// 2) 平滑护栏折线：与 Terrain / road ribbon 同源（RailLayout.computeRailLayout）
// ---------------------------------------------------------------------------
const RIBBON_RAIL = computeRailLayout(ROUTE, heightAt, {
  half: HALF, halfWidthFn: routeHalfWidth, edgeMargin: RAIL_EDGE_MARGIN,
});
export const RAIL_CHAINS = {
  '-1': RIBBON_RAIL.points.filter((p) => p.side === -1),
  '1': RIBBON_RAIL.points.filter((p) => p.side === 1),
};

/** 该侧最接近原始路线顶点 i 的平滑护栏点，以及该点处向外的单位法线 */
export function railVertex(side, i) {
  const v = ROUTE[i];
  const pts = RAIL_CHAINS[String(side)] || RAIL_CHAINS['1'];
  let best = pts[0], bd = Infinity;
  for (const p of pts) {
    const d = (p.x - v.x) ** 2 + (p.z - v.z) ** 2;
    if (d < bd) { bd = d; best = p; }
  }
  return { x: best.x, z: best.z, bx: best.ox, bz: best.oz };
}

// ---------------------------------------------------------------------------
// 3) 可见路面中心线（centripetal Catmull-Rom，与 TerrainMaterial.createRoadRibbon 同参数）
// ---------------------------------------------------------------------------
function crAxis(x0, x1, x2, x3, dt0, dt1, dt2, w) {
  let t1 = (x1 - x0) / dt0 - (x2 - x0) / (dt0 + dt1) + (x2 - x1) / dt1;
  let t2 = (x2 - x1) / dt1 - (x3 - x1) / (dt1 + dt2) + (x3 - x2) / dt2;
  t1 *= dt1; t2 *= dt1;
  const c0 = x1, c1 = t1, c2 = -3 * x1 + 3 * x2 - 2 * t1 - t2, c3 = 2 * x1 - 2 * x2 + t1 + t2;
  return c0 + c1 * w + c2 * w * w + c3 * w * w * w;
}
function crPoint(p0, p1, p2, p3, w) {
  const pow = 0.25;
  const dt0 = Math.max(1e-4, Math.pow((p0.x - p1.x) ** 2 + (p0.z - p1.z) ** 2, pow));
  const dt1 = Math.max(1e-4, Math.pow((p1.x - p2.x) ** 2 + (p1.z - p2.z) ** 2, pow));
  const dt2 = Math.max(1e-4, Math.pow((p2.x - p3.x) ** 2 + (p2.z - p3.z) ** 2, pow));
  return {
    x: crAxis(p0.x, p1.x, p2.x, p3.x, dt0, dt1, dt2, w),
    z: crAxis(p0.z, p1.z, p2.z, p3.z, dt0, dt1, dt2, w),
  };
}

const ROAD = (() => {
  const pts = [];
  const NT = 40;
  for (let i = 0; i < ROUTE.length - 1; i++) {
    const P1 = ROUTE[i], P2 = ROUTE[i + 1];
    const P0 = i > 0 ? ROUTE[i - 1] : { x: 2 * P1.x - P2.x, z: 2 * P1.z - P2.z };
    const P3 = i + 2 < ROUTE.length ? ROUTE[i + 2] : { x: 2 * P2.x - P1.x, z: 2 * P2.z - P1.z };
    for (let k = 0; k < NT; k++) pts.push(crPoint(P0, P1, P2, P3, k / NT));
  }
  pts.push({ x: ROUTE[ROUTE.length - 1].x, z: ROUTE[ROUTE.length - 1].z });
  const out = [{ x: pts[0].x, z: pts[0].z, s: 0, tx: 0, tz: 1, hw: 12 }];
  let s = 0;
  for (let i = 1; i < pts.length; i++) {
    const a = pts[i - 1], b = pts[i];
    const d = Math.hypot(b.x - a.x, b.z - a.z);
    if (d < 1e-6) continue;
    s += d;
    out.push({ x: b.x, z: b.z, s, tx: (b.x - a.x) / d, tz: (b.z - a.z) / d, hw: routeHalfWidth(b.x, b.z) });
  }
  return out;
})();
export const ROAD_LEN = ROAD[ROAD.length - 1].s;

/** 道路中心线弧长 s → 点、切向、右法线；lateral 沿右法线偏移（+ = 行进方向右侧） */
export function roadAt(s, lateral = 0) {
  s = clamp(s, 0, ROAD_LEN);
  let lo = 0, hi = ROAD.length - 1;
  while (hi - lo > 1) { const m = (lo + hi) >> 1; if (ROAD[m].s <= s) lo = m; else hi = m; }
  const a = ROAD[lo], b = ROAD[hi];
  const t = b.s > a.s ? (s - a.s) / (b.s - a.s) : 0;
  let tx = lerp(a.tx, b.tx, t), tz = lerp(a.tz, b.tz, t);
  const l = Math.hypot(tx, tz) || 1; tx /= l; tz /= l;
  const x0 = lerp(a.x, b.x, t), z0 = lerp(a.z, b.z, t);
  const rx = -tz, rz = tx;
  return { x: x0 + rx * lateral, z: z0 + rz * lateral, tx, tz, rx, rz, s, yaw: Math.atan2(-tx, -tz), hw: lerp(a.hw, b.hw, t) };
}

/** 距离 (x,z) 最近的道路中心线弧长（精度 ~0.2m） */
export function roadNearestS(x, z) {
  let best = Infinity, bs = 0;
  for (const p of ROAD) {
    const d = (p.x - x) ** 2 + (p.z - z) ** 2;
    if (d < best) { best = d; bs = p.s; }
  }
  return bs;
}
/** 折线弧长 → 最近的道路弧长（两者在急弯处最多相差 ~12m） */
const polyToRoad = (s) => { const p = routeAt(s); return roadNearestS(p.x, p.z); };
/** 点到路面行车道边缘的有符号净距（>0 在路外，<0 在路面上） */
export function ribbonClearance(x, z) {
  let best = Infinity, bg = 0;
  for (const p of ROAD) {
    const d = (p.x - x) ** 2 + (p.z - z) ** 2;
    if (d < best) { best = d; bg = p.hw; }
  }
  return Math.sqrt(best) - bg;
}

/**
 * 路侧落点：距道路中心线 base + extra 米（base = max(路缘 hw + 0.65, 护栏 11.6 + 0.15)）。
 * 返回点、切向、向外法线，以及朝向来车的 yaw。
 */
export function roadside(s, side, extra = 0) {
  s = clamp(s, 0, ROAD_LEN);
  const c = roadAt(s, 0);
  // 护栏在 hw + RAIL_EDGE_MARGIN，路侧道具再向外让 0.35m → 永远在路面与护栏之外。
  const base = c.hw + RAIL_EDGE_MARGIN + 0.35;
  const lat = base + extra;
  const q = roadAt(s, side * lat);
  return {
    x: q.x, z: q.z, tx: q.tx, tz: q.tz, ox: side * q.rx, oz: side * q.rz,
    yawFace: Math.atan2(-q.tx, -q.tz), lat, base, hw: c.hw, side, s,
  };
}

/** 点 (x,z) 是否在路面之外、护栏之外、边界之内、且不压泥潭 */
export function clearOK(x, z, minRib = 0.9, minRail = 0.4, patchPad = 2.0) {
  if (Math.abs(x) > LIM - 0.4 || Math.abs(z) > LIM - 0.4) return false;
  if (ribbonClearance(x, z) < minRib) return false;
  if (ribbonClearance(x, z) < RAIL_EDGE_MARGIN + minRail) return false;
  for (const p of PATCHES) if (Math.hypot(x - p.x, z - p.z) < p.r + patchPad) return false;
  return true;
}

// ---------------------------------------------------------------------------
// 4) 弯道清单（每个折点：转角、左右、内外侧、角色）
// ---------------------------------------------------------------------------
// role 说明：
//   'spectator' 慢速发夹 → 外侧观众坡（轮胎墙之后）
//   'hilltop'   高点缓弯 → 高侧观赏区（邻近弯道的高地，见 ZONE_DEFS.hilltop-bank）
//   'runoff'    快速弯/出弯 → 外侧是失控缓冲区：只放箭头牌 + 轮胎墙，0 观众
//   'bend'      轻微折角 → 不放观众也不放箭头牌
const CORNER_PLAN = {
  1: { role: 'runoff', why: '起步飞坡落点后的高速左弯：外侧（-X）是缓冲/失控区 → 箭头牌 + 轮胎墙，无观众', chevHalf: 11.5, chevStep: 4.2, tyreHalf: 8.5, brake: 30 },
  2: { role: 'runoff', why: '铁砧入口高速右弯：外侧留作缓冲区 → 箭头牌 + 短轮胎墙，无观众', chevHalf: 5.0, chevStep: 4.0, tyreHalf: 4.5, brake: 20 },
  3: { role: 'spectator', why: '82° 慢速回头弯：外侧（左）是经典观众坡，退到轮胎墙后 6.8m 以外', chevHalf: 12.5, chevStep: 4.2, tyreHalf: 11.5, brake: 36, zone: 'anvil-bank' },
  4: { role: 'runoff', why: '回头弯出口 60° 高速右弯：外侧是出弯失控区 → 箭头牌 + 轮胎墙，无观众', chevHalf: 8.5, chevStep: 4.0, tyreHalf: 7.0, brake: 30 },
  5: { role: 'runoff', why: 'S 弯左折：外侧（右）为缓冲区，车辆左右连续甩尾 → 箭头牌 + 轮胎墙，无观众', chevHalf: 6.0, chevStep: 4.0, tyreHalf: 5.0, brake: 20 },
  6: { role: 'runoff', why: '窄技术段入口左折（路宽仅 8m）：锥桶收口 + 箭头牌，无观众', chevHalf: 6.5, chevStep: 4.0, tyreHalf: 4.0, brake: 20 },
  7: { role: 'spectator', why: '87° 窄头发夹：外侧（右）观众坡 + 轮胎墙 + 箭头牌', chevHalf: 12.5, chevStep: 4.2, tyreHalf: 11.5, brake: 36, zone: 'narrow-bank' },
  8: { role: 'bend', why: '9° 缓折（13m 陡坡坡脚）：全油门爬坡段，无观众无箭头', brake: 0 },
  9: { role: 'hilltop', why: '大回环爬坡末段：外侧（左）是下坡缓冲区，不放人；观众上到右侧高地（hilltop-bank）', brake: 0, zone: 'hilltop-bank' },
  10: { role: 'runoff', why: '116° 高速出口（全场最高点）：外侧是最大缓冲/失控区 → 长轮胎墙 + 箭头牌，无观众', chevHalf: 14.5, chevStep: 4.3, tyreHalf: 12.5, brake: 34 },
};

export const CORNERS = [];
for (let i = 1; i <= ROUTE.length - 2; i++) {
  const g0 = SEGMENTS[i - 1], g1 = SEGMENTS[i];
  const cross = g0.tz * g1.tx - g0.tx * g1.tz;
  const dot = g0.tx * g1.tx + g0.tz * g1.tz;
  const turnSigned = Math.atan2(cross, dot) * 180 / Math.PI; // >0 左转
  const turn = Math.abs(turnSigned);
  const dir = turnSigned >= 0 ? 'L' : 'R';
  const outerSide = dir === 'L' ? 1 : -1; // 左转外侧在右(+1)，右转外侧在左(-1)
  const kind = turn >= 80 ? 'hairpin' : turn >= 55 ? 'sharp' : turn >= 30 ? 'kink' : 'bend';
  const plan = CORNER_PLAN[i] || { role: 'runoff', why: '', brake: 20 };
  const rv = railVertex(outerSide, i);
  const rs = roadNearestS(ROUTE[i].x, ROUTE[i].z);
  const infl = kind === 'hairpin' ? 22 : kind === 'sharp' ? 19 : kind === 'kink' ? 15 : 6;
  CORNERS.push({
    vertex: i, cpIndex: i, id: 'CP' + i, name: CHECKPOINTS[i - 1].name,
    x: ROUTE[i].x, z: ROUTE[i].z, s: VERTEX_S[i], roadS: rs,
    rs0: polyToRoad(VERTEX_S[i] - infl), rs1: polyToRoad(VERTEX_S[i] + infl), infl,
    turn, dir, kind, outerSide, innerSide: -outerSide,
    outerBis: { x: rv.bx, z: rv.bz }, outerRailVertex: { x: rv.x, z: rv.z },
    role: plan.role, why: plan.why, zone: plan.zone || null,
    chevHalf: plan.chevHalf || 0, chevStep: plan.chevStep || 4.2, tyreHalf: plan.tyreHalf || 0, brake: plan.brake || 0,
    spectators: plan.role === 'spectator',
  });
}
export const cornerById = (id) => CORNERS.find((c) => c.id === id);

// ---------------------------------------------------------------------------
// 5) 危险段（落在主线上的跳台 / 泥潭），全部为道路弧长
// ---------------------------------------------------------------------------
export const HAZARDS = [];
for (const j of JUMPS) {
  if (distanceToRoute(j.x, j.z) > 4) continue; // 侧向飞台不在主线上，不设导流
  const s = roadNearestS(j.x, j.z);
  HAZARDS.push({
    type: 'jump', name: j.name, s, x: j.x, z: j.z,
    sBack: s - j.len - 5, sFront: s + j.len * 0.55 + 9,
    len: j.len, width: j.width, rot: j.rot, height: j.height,
  });
}
for (const p of PATCHES) {
  if (p.type === 'gravel') continue;
  const d = distanceToRoute(p.x, p.z);
  if (p.type === 'water' || d > 4) continue; // 零水体场景；只取压在主线上的泥潭
  const s = roadNearestS(p.x, p.z);
  HAZARDS.push({
    type: p.type, name: '泥潭', s, x: p.x, z: p.z,
    sBack: s - p.r - 5, sFront: s + p.r + 6, r: p.r, depth: p.depth,
  });
}
HAZARDS.sort((a, b) => a.s - b.s);

const inHazard = (s, pad = 0) => HAZARDS.some((h) => s > h.sBack - pad && s < h.sFront + pad);
const inCornerInfl = (s, pad = 0) => CORNERS.some((c) => s > c.rs0 - pad && s < c.rs1 + pad);

// ---------------------------------------------------------------------------
// 6) 观众区（SPECTATOR_ZONES）与看台块（SPECTATOR_STANDS）
// ---------------------------------------------------------------------------
function rot2(x, z, a) { const c = Math.cos(a), s = Math.sin(a); return { x: x * c - z * s, z: x * s + z * c }; }
const S_FIN = ROAD_LEN;

const ZONE_DEFS = [
  {
    id: 'start-west', title: '起点主看台', kind: 'grandstand', side: -1,
    note: '发车直道左侧（+X）· 起步飞坡起跳点之前：车群最密、车速最低、护栏+看台隔离',
    blocks: [{ s: 5.8 }, { s: 16.2 }], rows: 4, cols: 5, extra: 4.3,
  },
  {
    id: 'start-east', title: '起点东看台', kind: 'grandstand', side: 1,
    note: '发车直道右侧（-X）· 与主看台夹道欢迎发车，同样止于飞坡之前',
    blocks: [{ s: 5.8 }, { s: 16.2 }], rows: 3, cols: 5, extra: 4.3,
  },
  {
    id: 'anvil-bank', title: '铁砧回头弯观众坡', kind: 'bank', corner: 'CP3',
    note: '82° 慢速回头弯外侧（左/东）· 经典拉力观众坡：护栏折点外 6.8m 起、轮胎墙保护、面向弯心扇形三块',
    blocks: [{ phi: -26 }, { phi: 0 }, { phi: 26 }], rows: 4, cols: 5, extra: 6.8,
  },
  {
    id: 'narrow-bank', title: '窄头发夹观众坡', kind: 'bank', corner: 'CP7',
    note: '87° 窄头发夹外侧（右）· 低速大角度漂移看点，护栏折点外 6.8m 起、轮胎墙保护',
    blocks: [{ phi: -17 }, { phi: 17 }], rows: 4, cols: 5, extra: 6.8,
  },
  {
    id: 'hilltop-bank', title: '大回环高地观赏区', kind: 'bank', corner: 'CP9', side: 1,
    note: '大回环爬坡末段右手侧高地（弯道内侧/碗边）· 实测比相邻路面高 2–8m，可俯瞰大回环（§7.12.1 高地优先）',
    blocks: [{ s: 491.0 }, { s: 499.4 }], rows: 4, cols: 4, extra: 4.9,
  },
  {
    id: 'finish-main', title: '终点看台', kind: 'grandstand', side: 1,
    note: '终点直道内侧（右手下坡侧）· 正对终点拱门；外侧留给 CP10 高速出口缓冲区',
    blocks: [{ s: S_FIN - 18.6 }, { s: S_FIN - 8.8 }], rows: 4, cols: 5, extra: 4.3,
  },
];

export const SPECTATOR_ZONES = [];
export const SPECTATOR_STANDS = [];
{
  let colorIndex = 0;
  for (const def of ZONE_DEFS) {
    const zone = { id: def.id, title: def.title, kind: def.kind, note: def.note, blocks: [], rsMin: Infinity, rsMax: -Infinity, seatCount: 0 };
    const corner = def.corner ? cornerById(def.corner) : null;
    const rowPitch = def.kind === 'bank' ? STAND.bankRowPitch : STAND.rowPitch;
    const width = (def.cols - 1) * STAND.colPitch + STAND.pad;
    def.blocks.forEach((b, bi) => {
      let anchor, fx, fz, sAlong, side;
      if (corner && b.phi !== undefined) {
        // 发夹观众坡：围绕弯道外侧护栏折点的扇形块，每块正对弯心
        side = corner.outerSide;
        const c = railVertex(side, corner.vertex);
        const d = rot2(c.bx, c.bz, b.phi * Math.PI / 180);
        anchor = { x: c.x + d.x * def.extra, z: c.z + d.z * def.extra };
        fx = -d.x; fz = -d.z;
        const railLat = roadAt(corner.roadS, 0).hw + RAIL_EDGE_MARGIN;
        sAlong = corner.roadS + (b.phi * Math.PI / 180) * (railLat + def.extra);
      } else {
        // 直道看台 / 高地观赏区：沿可见路面弧长 s、路侧 roadside() 摆放
        side = def.side;
        const p = roadside(b.s, side, def.extra);
        anchor = { x: p.x, z: p.z };
        fx = -p.ox; fz = -p.oz;
        sAlong = b.s;
      }
      const ax = -fz, az = fx;
      const ox = -fx, oz = -fz; // 向外（远离赛道）
      const st = {
        id: `${def.id}#${bi}`, zone: def.id, zoneTitle: def.title, kind: def.kind,
        x: anchor.x, z: anchor.z, fx, fz, ax, az, ox, oz,
        faceYaw: Math.atan2(fx, fz), ry: Math.atan2(-az, ax),
        rows: def.rows, cols: def.cols, rowPitch, tierRise: def.kind === 'grandstand' ? STAND.tierRise : 0,
        width, plankD: STAND.plankD, colPitch: STAND.colPitch,
        s: sAlong, side, extra: def.extra, colorIndex: colorIndex++, corner: def.id,
      };
      // 校验：锚点、前排两角、后排两角、后排中点 —— 必须全在路面外 & 护栏外 & 不压水坑 & 不出界
      const halfW = width / 2, depth = (def.rows - 1) * rowPitch + STAND.plankD;
      const probes = [[0, 0], [-halfW, 0], [halfW, 0], [-halfW, depth], [halfW, depth], [0, depth]]
        .map(([u, v]) => ({ x: anchor.x + ax * u + ox * v, z: anchor.z + az * u + oz * v }));
      st.probes = probes;
      st.minRibClear = Math.min(...probes.map((p) => ribbonClearance(p.x, p.z)));
      st.ok = probes.every((p) => clearOK(p.x, p.z, 2.2, 0.6, 3.0));
      // 排除圆（自然散石/草丛避让看台）
      const halfDepth = depth / 2;
      st.cx = anchor.x + ox * halfDepth; st.cz = anchor.z + oz * halfDepth;
      st.exclR = Math.hypot(halfW, halfDepth) + 1.8;
      SPECTATOR_STANDS.push(st);
      zone.blocks.push(st.id);
      zone.seatCount += def.rows * def.cols;
      zone.rsMin = Math.min(zone.rsMin, sAlong - width / 2 - 2.5);
      zone.rsMax = Math.max(zone.rsMax, sAlong + width / 2 + 2.5);
    });
    SPECTATOR_ZONES.push(zone);
  }
}
export const SPECTATOR_CAPACITY = SPECTATOR_ZONES.reduce((s, z) => s + z.seatCount, 0);

const inSpectatorSpan = (s, pad = 3) => SPECTATOR_ZONES.some((z) => s > z.rsMin - pad && s < z.rsMax + pad);

// ---------------------------------------------------------------------------
// 7) 牌板（SIGN_SITES）与立柱（POLE_SITES）
// ---------------------------------------------------------------------------
const SIGNS = [];
const POLES = []; // { x, z, h, sx, kind }
function addSign(role, p, cell, w, h, y, poleH, poleSx = 1, opts = {}) {
  const minRib = opts.minRib ?? 0.75, minRail = opts.minRail ?? 0.45, pad = opts.patchPad ?? 1.2;
  if (!clearOK(p.x, p.z, minRib, minRail, pad)) return null;
  const sgn = { role, x: p.x, z: p.z, yaw: opts.yaw ?? p.yawFace, cell, w, h, y };
  SIGNS.push(sgn);
  if (poleH) POLES.push({ x: p.x, z: p.z, h: poleH, sx: poleSx, kind: role });
  return sgn;
}
// 朝向来车并略偏向路面（右/左侧各自内收 0.45）
function faceTraffic(p) {
  return Math.atan2(-p.tx - 0.45 * p.ox, -p.tz - 0.45 * p.oz);
}

// 7.1 赞助商牌：直道专属，两侧成对、每 11m 一组（避开弯道影响区/危险段/观众区/终点围场）
{
  const cells = SIGN_CELLS.SPONSOR;
  let k = 0;
  for (let s = 34; s < S_FIN - 44; s += 9.5) {
    if (inHazard(s, 3) || inCornerInfl(s, -5) || inSpectatorSpan(s, -1)) continue;
    // 同一组两侧都放；若一侧被挡（内弯贴邻段）另一侧照样放
    for (const side of (k % 2 ? [1, -1] : [-1, 1])) {
      const p = roadside(s + (side > 0 ? 1.8 : 0), side, 1.4);
      addSign('sponsor', { ...p, yaw: faceTraffic(p) }, cells[k % cells.length], 3.3, 1.75, 2.1, 3.0, 1.0, { minRib: 0.7 });
    }
    k++;
  }
}

// 7.2 距离牌（制动参照）：弯前 200m / 100m / 50m 三级倒计时 + 弯前 12m 的减速提示牌（40/60）。
//     只在“真实剩余距离 ≈ 牌面数字”且位置干净时立牌；中间隔着别的弯不放远距离牌，
//     被危险段占住就直接放弃该级 —— 牌面永远不说谎。
for (const c of CORNERS) {
  if (c.turn < 28) continue;
  const placed = [];
  for (const [back, cell, role] of [[200, SIGN_CELLS.DIST_200, 'dist200'], [100, SIGN_CELLS.DIST_100, 'dist100'], [50, SIGN_CELLS.DIST_50, 'dist50']]) {
    const s = c.roadS - back;
    if (s < 26) continue;
    if (inHazard(s, 2) || inSpectatorSpan(s, 2)) continue;
    if (CORNERS.some((o) => o !== c && s > o.roadS - 9 && s < o.roadS + 6)) continue; // 其它弯附近/两弯之间
    if (CORNERS.some((o) => o !== c && o.roadS > s && o.roadS < c.roadS)) continue;   // 中间隔着别的弯
    let any = false;
    for (const side of [-1, 1]) if (addSign(role, roadside(s, side, 1.35), cell, 2.7, 1.5, 2.05, 2.9, 0.9)) any = true;
    if (any) placed.push(s);
  }
  // 弯前减速提示牌：40 = 发夹级（≥80°），60 = 急弯/折角（≥30°）
  const sA = c.roadS - 12.5;
  if (sA > 26 && !inHazard(sA, 1) && !placed.some((q) => Math.abs(q - sA) < 6) && !inSpectatorSpan(sA, 1)) {
    const cell = c.turn >= 80 ? SIGN_CELLS.SLOW_40 : SIGN_CELLS.SLOW_60;
    for (const side of [-1, 1]) addSign('slow', roadside(sA, side, 1.35), cell, 2.5, 1.45, 2.0, 2.9, 0.9);
  }
}

// 7.3 弯道箭头牌（外侧）：左弯 «« / 右弯 »»，弯越急排得越长；面向来车
for (const c of CORNERS) {
  if (!c.chevHalf) continue;
  const cell = c.dir === 'L' ? SIGN_CELLS.CHEVRON_L : SIGN_CELLS.CHEVRON_R;
  const n = Math.max(1, Math.round((c.chevHalf * 2) / c.chevStep));
  for (let k = 0; k <= n; k++) {
    const s = c.roadS - c.chevHalf + k * ((c.chevHalf * 2) / n);
    if (s < 1 || s > S_FIN - 2) continue;
    addSign('chevron', roadside(s, c.outerSide, 1.15), cell, 2.15, 1.3, 1.22, 1.95, 0.85, { minRib: 0.7 });
  }
}

// 7.4 危险段警示牌：CAUTION（提前约 20m）+ JUMP（起跳前）；两侧成对
for (const h of HAZARDS) {
  const sC = h.sBack - 4;
  if (sC > 14) { // 起步飞坡紧邻发车拱门，只立 JUMP 牌，避免与拱门/看台牌挤在一起
    for (const side of [-1, 1]) addSign('caution', roadside(sC, side, 1.35), SIGN_CELLS.CAUTION, 2.9, 1.55, 2.05, 2.95, 0.9);
  }
  if (h.type === 'jump') {
    const sJ = h.s - h.len - 3;
    for (const side of [-1, 1]) addSign('jump', roadside(sJ, side, 1.35), SIGN_CELLS.JUMP, 2.9, 1.55, 2.05, 2.95, 0.9);
  }
}

// 7.5 观众区提示牌（SPECTATORS / SAFETY ZONE）：观众区两端、面向来车
for (const z of SPECTATOR_ZONES) {
  const corner = CORNERS.find((c) => c.zone === z.id);
  const ends = [];
  if (corner && corner.spectators) {
    ends.push([corner.outerSide, Math.max(z.rsMin - 2, 2)]);
    ends.push([corner.outerSide, z.rsMax + 2]);
  } else {
    const def = ZONE_DEFS.find((d) => d.id === z.id);
    ends.push([def.side, Math.max(z.rsMin - 3.4, 1.6)]);
    ends.push([def.side, z.rsMax + 3.4]);
  }
  for (const [side, s] of ends) addSign('spectators', roadside(s, side, 1.3), SIGN_CELLS.SPECTATORS, 2.9, 1.5, 2.0, 2.9, 0.9);
}

// 7.6 起点拱门（START gantry）：两根立柱 + 横幅，横跨发车直道
export const START_GANTRY = (() => {
  // 放在起点正上方（s=7）：作为起跑门标识，车一出发就穿过它，不会长时间挡在视野正前方
  const s = 7.0;
  const l = roadside(s, -1, 0.7), r = roadside(s, 1, 0.7);
  const c = roadAt(s, 0);
  const span = Math.hypot(r.x - l.x, r.z - l.z);
  return {
    s, cx: (l.x + r.x) / 2, cz: (l.z + r.z) / 2, yaw: c.yaw,
    span, poleH: 8.0, poleSx: 2.6,
    // 横幅缩小到 6m 宽、抬到 6.4m 高：不再横跨 22m 占满视野（原 bannerW=span-0.6≈22.6m 车经过时挡屏幕）
    bannerY: 7.2, bannerW: 4.2, bannerH: 1.0, cell: SIGN_CELLS.START,
  };
})();

// ---------------------------------------------------------------------------
// 8) 旗帜（起点/终点旗阵 + 观众坡端旗）
// ---------------------------------------------------------------------------
export const FLAG_COLORS = 5;
const FLAGS = []; // { x, z, h, scale, colIdx }
function addFlag(x, z, h, scale, colIdx) {
  if (!clearOK(x, z, 0.7, 0.45, 1.2)) return;
  FLAGS.push({ x, z, h, scale, colIdx });
  POLES.push({ x, z, h, sx: 0.95, kind: 'flagpole' });
}
// 起点：拱门两侧 1 面 + 看台尽头到飞坡之间 3 对
for (const side of [-1, 1]) {
  for (const [s, h] of [[1.4, 5.2], [21.4, 4.8], [25.6, 4.8], [29.8, 4.8]]) {
    const p = roadside(s, side, 1.0);
    addFlag(p.x, p.z, h, 1.25, FLAGS.length % FLAG_COLORS);
  }
}
// 终点：左侧整排旗阵（右侧是终点看台，只在看台之后补 2 面）
for (let s = S_FIN - 41; s <= S_FIN - 3.2; s += 4.1) {
  const p = roadside(s, -1, 1.0);
  addFlag(p.x, p.z, 5.0, 1.25, FLAGS.length % FLAG_COLORS);
}
for (const s of [S_FIN - 5.4, S_FIN - 2.0]) {
  const p = roadside(s, 1, 1.0);
  addFlag(p.x, p.z, 5.0, 1.25, FLAGS.length % FLAG_COLORS);
}
// 观众坡：扇形两端各 1 面大旗（观众区边界的地标）
{
  const halfByZone = { 'anvil-bank': 26 + 24, 'narrow-bank': 17 + 24 };
  for (const c of CORNERS) {
    if (!c.spectators) continue;
    for (const sgn of [-1, 1]) {
      const ang = sgn * halfByZone[c.zone] * Math.PI / 180;
      const d = rot2(c.outerBis.x, c.outerBis.z, ang);
      const v = c.outerRailVertex;
      addFlag(v.x + d.x * 7.6, v.z + d.z * 7.6, 5.6, 1.45, FLAGS.length % FLAG_COLORS);
    }
  }
}
{
  // 高地观赏区两端：顺路肩的两面旗
  const z = SPECTATOR_ZONES.find((q) => q.id === 'hilltop-bank');
  for (const s of [z.rsMin - 2.2, z.rsMax + 2.2]) {
    const p = roadside(s, 1, 1.0);
    addFlag(p.x, p.z, 5.2, 1.3, FLAGS.length % FLAG_COLORS);
  }
}
export const FLAG_SITES = FLAGS;

// ---------------------------------------------------------------------------
// 9) 轮胎墙（TYRE_STACKS）：弯道外侧连续轮胎垛 + 跳台唇两侧轮胎垛
// ---------------------------------------------------------------------------
export const TYRE_STACKS = [];
export const TYRE_STEP = 1.32;
for (const c of CORNERS) {
  if (!c.tyreHalf) continue;
  const extra = c.spectators ? 1.0 : 0.95;
  const n = Math.max(2, Math.round((c.tyreHalf * 2) / TYRE_STEP));
  for (let k = 0; k <= n; k++) {
    const s = c.roadS - c.tyreHalf + k * ((c.tyreHalf * 2) / n);
    if (s < 1.5 || s > S_FIN - 2) continue;
    const p = roadside(s, c.outerSide, extra);
    if (!clearOK(p.x, p.z, 0.45, 0.3, 0.6)) continue;
    TYRE_STACKS.push({ x: p.x, z: p.z, yaw: Math.atan2(-p.tz, p.tx), tiers: 3, role: c.spectators ? 'protect-bank' : 'runoff' });
  }
}
for (const h of HAZARDS) {
  if (h.type !== 'jump') continue;
  // 跳台唇两侧轮胎垛（沿跳台局部坐标：u = 沿行进方向）；位于坡道肩部、护栏内侧
  const ca = Math.cos(h.rot), sa = Math.sin(h.rot);
  for (const side of [-1, 1]) {
    for (let k = 0; k < 3; k++) {
      const u = h.len * 0.25 + k * 1.35;
      const v = side * (h.width + 1.75);
      const x = h.x + ca * u - sa * v, z = h.z + sa * u + ca * v;
      if (Math.abs(x) > LIM - 1 || Math.abs(z) > LIM - 1) continue;
      if (ribbonClearance(x, z) < 0.35) continue;
      if (PATCHES.some((p) => Math.hypot(x - p.x, z - p.z) < p.r + 0.5)) continue;
      TYRE_STACKS.push({ x, z, yaw: h.rot, tiers: 3, role: 'jump-lip' });
    }
  }
}

// ---------------------------------------------------------------------------
// 10) 锥桶（CONE_SITES）：只出现在危险段导流 / 窄段收口（均在护栏内的路肩）
// ---------------------------------------------------------------------------
export const CONE_SITES = [];
function addCone(s, lateral) {
  // 锥桶只能摆在护栏内侧的路肩上：若该处路面外鼓超出折线护栏，就向路内收
  let lat = lateral;
  for (let k = 0; k < 6; k++) {
    const p = roadAt(s, lat);
    if (distanceToRoute(p.x, p.z) <= 11.0) { CONE_SITES.push({ x: p.x, z: p.z }); return; }
    lat -= Math.sign(lateral) * 0.45;
  }
}
for (const h of HAZARDS) {
  if (h.type === 'jump') {
    // 沿起跳坡道两侧路肩排锥（坡脚前 7m 到唇前），距中心线 = 坡半宽 + 1.35，且不超过路缘内 0.9m
    const hw = roadAt(h.s, 0).hw;
    const lat = Math.min(h.width + 1.35, hw - 0.9);
    for (let s = h.s - h.len - 7; s <= h.s - 1.2; s += 3.1) {
      if (s < 2) continue;
      addCone(s, lat); addCone(s, -lat);
    }
  } else {
    // 泥潭：入泥前到出泥后沿两侧导流，标出湿滑区边界
    const hw = roadAt(h.s, 0).hw;
    const lat = Math.min(h.r + 1.8, hw - 0.9);
    const span = h.r + 0.6;
    for (let ds = -span; ds <= span + 0.01; ds += 3.2) {
      const s = h.s + ds;
      if (s < 3) continue;
      addCone(s, lat); addCone(s, -lat);
    }
  }
}
// 窄技术段入口（CP6，路宽收窄到 8m）：两对收口锥桶
{
  const c = cornerById('CP6');
  for (const ds of [-7, -3.6]) { addCone(c.roadS + ds, 8.6); addCone(c.roadS + ds, -8.6); }
}

// ---------------------------------------------------------------------------
// 11) 赛事后勤与工作点
//    PROP_KITS: { kind:'barrels'|'crates'|'smallBoxes'|'tyres', x, z, yaw, scale?, tiers?, role }
// ---------------------------------------------------------------------------
export const PROP_KITS = [];
export const TENT_SITES = [];
export const LIGHT_POLES = [];
const TENT_COL = [0, 1];

// 11.1 看台后方：维修帐篷 + 备用轮胎垛 + 油桶木箱 + 灯柱
for (const st of SPECTATOR_STANDS) {
  const backU = (st.rows - 1) * st.rowPitch + 2.4; // 最后一排之后 2.4m
  const base = (u, v) => ({ x: st.x + st.ox * u + st.ax * v, z: st.z + st.oz * u + st.az * v });
  if (st.id.endsWith('#0')) {
    // 帐篷：区首块后方（远离赛道一侧，不挡观众视线）
    const t = base(backU + 4.2, st.width * 0.16);
    if (clearOK(t.x, t.z, 4.0, 1.5, 3.0) && !PATCHES.some((p) => Math.hypot(t.x - p.x, t.z - p.z) < p.r + 5)) {
      TENT_SITES.push({ x: t.x, z: t.z, yaw: st.ry + 0.25, scale: 3.5 + ((st.colorIndex * 7) % 5) * 0.24, colIdx: TENT_COL[st.colorIndex % 2] });
    }
    // 灯柱：看台两翼后侧（发夹观众坡 / 高地 / 起终点看台都设）
    if (st.kind === 'grandstand' || st.zone === 'anvil-bank' || st.zone === 'hilltop-bank') {
      for (const sg of [-1, 1]) {
        const q = base(backU + 0.5, sg * st.width * 0.56);
        if (clearOK(q.x, q.z, 2.0, 0.9, 1.0)) LIGHT_POLES.push({ x: q.x, z: q.z, yaw: st.ry });
      }
    }
    // 备用轮胎垛 + 油桶木箱（每个看台区首块后方；发夹/高地后方只放轮胎垛）
    if (st.kind === 'grandstand') {
      const b = base(backU + 1.3, -st.width * 0.32);
      if (clearOK(b.x, b.z, 1.5, 0.9, 1.2)) {
        PROP_KITS.push({ kind: 'tyres', x: b.x, z: b.z, yaw: st.ry, tiers: 3, role: 'spares' });
        PROP_KITS.push({ kind: 'barrels', x: b.x + st.ax * 1.75, z: b.z + st.az * 1.75, yaw: st.ry, role: 'service' });
        PROP_KITS.push({ kind: 'crates', x: b.x - st.ax * 2.0, z: b.z - st.az * 2.0, yaw: st.ry + 0.3, scale: 0.9, role: 'service' });
      }
    } else {
      const b = base(backU + 1.5, st.width * 0.30);
      if (clearOK(b.x, b.z, 1.5, 0.9, 1.2)) PROP_KITS.push({ kind: 'tyres', x: b.x, z: b.z, yaw: st.ry, tiers: 3, role: 'spares' });
    }
  }
}

// 11.2 裁判位（每个弯道外侧 + 每个危险段起点两侧）：工具箱 + 油桶，位于轮胎墙之后
for (const c of CORNERS) {
  if (c.kind === 'bend') continue;
  const s = c.roadS - (c.tyreHalf ? c.tyreHalf * 0.42 : 4);
  const p = roadside(s, c.outerSide, 2.9);
  if (!clearOK(p.x, p.z, 1.6, 1.0, 1.5)) continue;
  PROP_KITS.push({ kind: 'smallBoxes', x: p.x, z: p.z, yaw: c.outerSide * 0.4, role: 'marshal' });
  PROP_KITS.push({ kind: 'barrels', x: p.x + p.tx * 1.5 + p.ox * 0.6, z: p.z + p.tz * 1.5 + p.oz * 0.6, yaw: 0.3, role: 'marshal' });
  if (c.role === 'runoff' && c.turn >= 55) {
    PROP_KITS.push({ kind: 'crates', x: p.x - p.tx * 1.8 + p.ox * 0.5, z: p.z - p.tz * 1.8 + p.oz * 0.5, yaw: 0.8, scale: 0.8, role: 'marshal' });
  }
}
for (const h of HAZARDS) {
  for (const side of [-1, 1]) {
    const p = roadside(h.sBack - 1.2, side, 2.6);
    // 危险段起点旁是观众区时不放杂物
    if (SPECTATOR_STANDS.some((st) => Math.hypot(st.cx - p.x, st.cz - p.z) < st.exclR + 1.5)) continue;
    if (!clearOK(p.x, p.z, 1.6, 0.9, 1.5)) continue;
    PROP_KITS.push({ kind: 'barrels', x: p.x, z: p.z, yaw: 0.5, role: 'hazard' });
    PROP_KITS.push({ kind: 'smallBoxes', x: p.x + p.tx * 1.35, z: p.z + p.tz * 1.35, yaw: -0.3, role: 'hazard', colIdx: 1 });
  }
}

// ---------------------------------------------------------------------------
// 12) 路面贴花（ROAD_DECALS）：全部贴地，不产生碰撞
//    { kind, cell, x, z, yaw, w, l }
// ---------------------------------------------------------------------------
export const ROAD_DECALS = [];
const patchBlocked = (s, lateral, pad = 1.2) => {
  const p = roadAt(s, lateral);
  return PATCHES.some((q) => Math.hypot(p.x - q.x, p.z - q.z) < q.r + pad);
};
function addDecal(kind, cell, x, z, yaw, w, l) {
  ROAD_DECALS.push({ kind, cell, x, z, yaw, w, l });
}
function decalAt(kind, cell, s, lateral, w, l, yawDelta = 0) {
  const p = roadAt(s, lateral);
  addDecal(kind, cell, p.x, p.z, p.yaw + yawDelta, w, l);
}

// 12.1 发车区：START 字 + 两排发车格
decalAt('start-text', DECAL_CELLS.START, 5.3, 0, 8.4, 2.1);
for (const [s, lat] of [[9.6, -3.0], [9.6, 3.0], [14.0, -3.0], [14.0, 3.0]]) {
  decalAt('grid', DECAL_CELLS.GRID, s, lat, 2.3, 4.0);
}

// 12.2 终点格纹线（铺在 FINISH 拱门正下方）+ 冲线前直道箭头
{
  const sF = S_FIN - 1.5;
  const hw = roadAt(sF, 0).hw;
  decalAt('checker', DECAL_CELLS.CHECKER, sF, 0, 2 * hw * 0.9, 2.6);
  for (const s of [S_FIN - 54, S_FIN - 27]) {
    if (!inHazard(s, 2) && !patchBlocked(s, 0, 2)) decalAt('arrow', DECAL_CELLS.ARROW, s, 0, 2.2, 4.8);
  }
}

// 12.3 直道导向箭头（路面中线，速度参照）
for (let s = 33; s < S_FIN - 20; s += 15.5) {
  if (inHazard(s, 3) || inCornerInfl(s, -1)) continue;
  if (patchBlocked(s, 0, 2.2)) continue;
  decalAt('arrow', DECAL_CELLS.ARROW, s, 0, 2.2, 4.8);
}

// 12.4 刹车痕（双条）：制动区（外→内）与出弯漂移弧（内→外），逐段沿路面贴合
function skidArc(kind, latFn, s0, s1, step = 2.9) {
  const n = Math.max(1, Math.round((s1 - s0) / step));
  const ds = (s1 - s0) / n;
  for (let k = 0; k < n; k++) {
    const a = s0 + k * ds, b = a + ds, m = (a + b) / 2;
    const l0 = latFn(a), l1 = latFn(b), lm = (l0 + l1) / 2;
    if (patchBlocked(m, lm, 0.8)) continue;
    const f = roadAt(m, lm);
    const dl = (l1 - l0) / ds;
    let hx = f.tx + f.rx * dl, hz = f.tz + f.rz * dl;
    const hl = Math.hypot(hx, hz) || 1; hx /= hl; hz /= hl;
    addDecal(kind, DECAL_CELLS.SKID, f.x, f.z, Math.atan2(-hx, -hz), 2.35, ds + 0.55);
  }
}

export const BRAKING_ZONES = [];
for (const c of CORNERS) {
  if (c.turn < 28 || !c.brake) continue;
  const sV = c.roadS, s0 = sV - c.brake, s1 = sV - 3.5;
  const out = c.outerSide;
  const hwA = roadAt((s0 + s1) / 2, 0).hw;
  const k = Math.min(1, (hwA - 1.5) / 11.5); // 窄段按路宽等比收窄横向幅度
  const latBrake = (s) => {
    const t = smooth01((s - s0) / (s1 - s0));
    return lerp(out * 11.5 * k * 0.44, -out * 11.5 * k * 0.20, t);
  };
  skidArc('brake-skid', latBrake, s0, s1);
  BRAKING_ZONES.push({ corner: c.id, s0, s1, note: c.why });
  if (c.turn >= 55) {
    const s2 = sV + 3, s3 = Math.min(S_FIN - 3, sV + (c.kind === 'hairpin' ? 24 : 18));
    const latDrift = (s) => {
      const t = smooth01((s - s2) / (s3 - s2));
      return lerp(-out * 11.5 * k * 0.22, out * 11.5 * k * 0.40, t * 0.55 + t * t * (3 - 2 * t) * 0.45);
    };
    skidArc('drift-skid', latDrift, s2, s3);
  }
}

// 12.5 弯前转向箭头 + 琥珀减速横杠（只在 28° 以上的弯，且避开危险段）
for (const c of CORNERS) {
  if (c.turn < 28) continue;
  const cell = c.dir === 'L' ? DECAL_CELLS.ARROW_L : DECAL_CELLS.ARROW_R;
  const yawDelta = c.dir === 'L' ? 0.42 : -0.42;
  const out = c.outerSide;
  for (const [back, latK] of [[17.5, 0.34], [9.5, 0.10]]) {
    const s = c.roadS - back;
    if (s < 24 || inHazard(s, 3)) continue;
    const hw = roadAt(s, 0).hw;
    const lat = out * (hw - 1.6) * latK;
    if (patchBlocked(s, lat, 1.2)) continue;
    decalAt('turn-arrow', cell, s, lat, 2.5, 4.4, yawDelta);
  }
  if (c.turn >= 55) {
    const sBar = c.roadS - c.brake + 1.6;
    if (sBar > 24 && !inHazard(sBar, 2) && !patchBlocked(sBar, 0, 1.5)) {
      decalAt('brake-bars', DECAL_CELLS.BRAKE, sBar, out * 3.2, 5.8, 2.4);
    }
  }
}

// ---------------------------------------------------------------------------
// 13) 围场区间与自然散景避让圆
// ---------------------------------------------------------------------------
export const PRECINCT = {
  start: { s0: 0, s1: 32 },
  finish: { s0: S_FIN - 46, s1: S_FIN },
};
export const SCATTER_EXCLUSIONS = SPECTATOR_STANDS.map((st) => ({ x: st.cx, z: st.cz, r: st.exclR }))
  .concat(TENT_SITES.map((t) => ({ x: t.x, z: t.z, r: 5.5 })));

// ---------------------------------------------------------------------------
// 14) 导出与汇总
// ---------------------------------------------------------------------------
export const SIGN_SITES = SIGNS;
export const POLE_SITES = POLES;

export const LAYOUT_SUMMARY = {
  routeLength: +ROUTE_LEN.toFixed(1),
  roadLength: +ROAD_LEN.toFixed(1),
  corners: CORNERS.map((c) => `${c.id} ${c.name} ${c.dir}${c.turn.toFixed(0)}° ${c.kind} role=${c.role}`),
  hazards: HAZARDS.map((h) => `${h.type}@${h.s.toFixed(0)}`),
  zones: SPECTATOR_ZONES.map((z) => ({ id: z.id, seats: z.seatCount, blocks: z.blocks.length })),
  capacity: SPECTATOR_CAPACITY,
  signs: SIGNS.length, poles: POLES.length, flags: FLAG_SITES.length,
  tyreStacks: TYRE_STACKS.length, cones: CONE_SITES.length,
  decals: ROAD_DECALS.length, propKits: PROP_KITS.length, tents: TENT_SITES.length, lightPoles: LIGHT_POLES.length,
};

export const PHILOSOPHY = {
  spectators: '只在起终点围场看台、慢速发夹外侧观众坡（护栏折点外 6.8m 起、轮胎墙之后）、大回环高地；快速弯外侧与危险段 0 观众',
  trackside: '护栏→牌板/轮胎墙(外 1.0–1.5m)→看台前排(再外 4.3m)→观众坡→看台后排帐篷灯柱；直道只有赞助商牌与距离牌，弯道只有箭头牌+轮胎墙',
  onRoad: '仅贴地贴花：导向箭头、转向箭头、发车格、START 字、终点格纹、琥珀减速横杠、制动/漂移刹车痕',
};
