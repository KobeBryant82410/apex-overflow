// ============================================================================
// verify_tracks.mjs — 多赛道数据 / 地形 / 布局约束的自动验收
// 用法：
//   node tools/verify_tracks.mjs
//   node tools/verify_tracks.mjs --json
//   node tools/verify_tracks.mjs --out tests/track_acceptance.json
// ============================================================================
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import {
  TRACKS, TRACK_IDS, TRACK_SUMMARIES, DEFAULT_TRACK_ID, getTrack, hasTrack,
} from '../src/world/TrackRegistry.js';
import * as TrackSpec from '../src/world/TrackSpec.js';
import { OLD_ROUTE_LENGTH, OLD_WORLD_SIZE } from '../src/world/tracks/trackFactory.js';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const argv = process.argv.slice(2);
const JSON_ONLY = argv.includes('--json');
const outIndex = argv.indexOf('--out');
const OUT_FILE = outIndex >= 0 ? argv[outIndex + 1] : null;

const WEATHER_IDS = new Set(['clear', 'sunset', 'overcast', 'fog', 'night']);
const BACKGROUND_IDS = new Set(['mountains', 'desert', 'coast', 'city']);
const SEGMENT_MIN = 60;
const NON_ADJACENT_MIN = 40;
const NODE_SLOPE_MAX = 0.38;
const DRIVABLE_SLOPE_MAX = 0.50;
const RAIL_CLEAR_WIDTH = 11.3;
const WATER_WORDING = /水|湖|绿洲|浅滩|溪流|涉水/;
const VALID_SURFACES = ['asphalt', 'gravel', 'mud'];

const checks = [];
const metricsByTrack = [];

function check(scope, label, ok, detail) {
  checks.push({ scope, label, ok: !!ok, detail: String(detail) });
}

function segmentDistance(a, b, c, d) {
  // 两个二维线段的最短距离；相交时返回 0。
  const r = { x: b.x - a.x, z: b.z - a.z };
  const s = { x: d.x - c.x, z: d.z - c.z };
  const denom = r.x * s.z - r.z * s.x;
  const qp = { x: c.x - a.x, z: c.z - a.z };
  if (Math.abs(denom) > 1e-9) {
    const t = (qp.x * s.z - qp.z * s.x) / denom;
    const u = (qp.x * r.z - qp.z * r.x) / denom;
    if (t >= 0 && t <= 1 && u >= 0 && u <= 1) return 0;
  }
  const pointSeg = (p, u, v) => {
    const dx = v.x - u.x, dz = v.z - u.z;
    const len2 = dx * dx + dz * dz || 1;
    const t = Math.max(0, Math.min(1, ((p.x - u.x) * dx + (p.z - u.z) * dz) / len2));
    return Math.hypot(p.x - (u.x + dx * t), p.z - (u.z + dz * t));
  };
  return Math.min(pointSeg(a, c, d), pointSeg(b, c, d), pointSeg(c, a, b), pointSeg(d, a, b));
}

function patchJumpGap(patch, jump) {
  // 跳台占地矩形：u ∈ [-len, len·lip]，v ∈ [-width, width]；坑边半径按 0.5r 估算。
  const ca = Math.cos(jump.rot), sa = Math.sin(jump.rot);
  const dx = patch.x - jump.x, dz = patch.z - jump.z;
  const u = dx * ca + dz * sa;
  const v = -dx * sa + dz * ca;
  const du = Math.max(-jump.len - u, u - jump.len * jump.lip, 0);
  const dv = Math.max(Math.abs(v) - jump.width, 0);
  return Math.hypot(du, dv) - patch.r * 0.5;
}

function insideExpandedJump(p, jump, pad = 3) {
  const ca = Math.cos(jump.rot), sa = Math.sin(jump.rot);
  const dx = p.x - jump.x, dz = p.z - jump.z;
  const u = dx * ca + dz * sa;
  const v = -dx * sa + dz * ca;
  return u >= -jump.len - pad && u <= jump.len * jump.lip + pad && Math.abs(v) <= jump.width + pad;
}

function hexColor(value) {
  return /^#[0-9a-fA-F]{6}$/.test(String(value || ''));
}

// ── 0. 注册表 / 兼容门面 ─────────────────────────────────────────────────────
check('registry', '至少提供 3 条可选赛道', TRACKS.length >= 3, `${TRACKS.length} 条`);
check('registry', '赛道 id 唯一', new Set(TRACK_IDS).size === TRACKS.length, TRACK_IDS.join(', '));
check('registry', '默认赛道为第一条', DEFAULT_TRACK_ID === TRACKS[0].id, DEFAULT_TRACK_ID);
check('registry', '未知 id 安全回退默认赛道', getTrack('__missing__').id === DEFAULT_TRACK_ID, getTrack('__missing__').id);
check('registry', 'hasTrack 正确识别', hasTrack(DEFAULT_TRACK_ID) && !hasTrack('__missing__'), DEFAULT_TRACK_ID);
check('registry', '摘要可 JSON 序列化且与赛道数一致',
  JSON.parse(JSON.stringify(TRACK_SUMMARIES)).length === TRACKS.length,
  `${TRACK_SUMMARIES.length} 条摘要`);
check('registry', '旧 TrackSpec 门面指向默认赛道',
  TrackSpec.DEFAULT_TRACK.id === DEFAULT_TRACK_ID &&
  TrackSpec.ROUTE === TrackSpec.DEFAULT_TRACK.route &&
  TrackSpec.PATCHES === TrackSpec.DEFAULT_TRACK.patches &&
  TrackSpec.WORLD_SIZE === TrackSpec.DEFAULT_TRACK.worldSize,
  `${TrackSpec.ROUTE.length} 个路线节点`);
check('registry', 'TrackSpec.smoothstep 为平滑阶跃',
  Math.abs(TrackSpec.smoothstep(0, 1, 0.25) - 0.15625) < 1e-9 &&
  Math.abs(TrackSpec.smoothstep(0, 1, 0.5) - 0.5) < 1e-9,
  `f(.25)=${TrackSpec.smoothstep(0, 1, 0.25)}`);

const totalCheckpoints = TRACKS.reduce((sum, t) => sum + t.checkpoints.length, 0);
check('registry', '三条赛道检查点合计 ≥ 36', totalCheckpoints >= 36, `${totalCheckpoints} 个`);

// ── 1. 逐赛道检查 ────────────────────────────────────────────────────────────
for (let ti = 0; ti < TRACKS.length; ti++) {
  const t = TRACKS[ti];
  const scope = t.id;
  const isPrimary = ti === 0;

  // 1.1 规模门槛
  const minLen = isPrimary ? OLD_ROUTE_LENGTH * 3 : 1100;
  const minWorld = isPrimary ? OLD_WORLD_SIZE * 3 : 900;
  check(scope, isPrimary ? '主赛道路线长度 ≥ 旧赛道 3 倍' : '路线长度 ≥ 1100m',
    t.routeLength >= minLen, `${t.routeLength.toFixed(1)}m（门槛 ${minLen.toFixed(1)}m）`);
  check(scope, isPrimary ? '主赛道世界尺寸 ≥ 旧世界 3 倍' : '世界尺寸 ≥ 900m',
    t.worldSize >= minWorld, `${t.worldSize}m（门槛 ${minWorld}m）`);
  check(scope, 'worldSize 与 half 一致', Math.abs(t.worldSize - t.half * 2) < 1e-9, `half=${t.half}`);
  if (isPrimary) {
    const routeRatio = t.routeLength / OLD_ROUTE_LENGTH;
    const worldRatio = t.worldSize / OLD_WORLD_SIZE;
    check(scope, '主赛道规模倍率记录', routeRatio >= 3 && worldRatio >= 3,
      `路线 ${routeRatio.toFixed(2)}× · 世界 ${worldRatio.toFixed(2)}×`);
  }

  // 1.2 数据完整性与拓扑
  const cpCountOk = isPrimary ? t.checkpoints.length >= 12 : t.checkpoints.length >= 10;
  check(scope, isPrimary ? '主赛道检查点 ≥ 12' : '检查点 ≥ 10', cpCountOk, `${t.checkpoints.length} 个`);
  check(scope, 'ROUTE = [START, …CHECKPOINTS, FINISH]',
    t.route.length === t.checkpoints.length + 2 &&
    t.route[0].x === t.start.x && t.route[0].z === t.start.z &&
    t.route[t.route.length - 1].x === t.finish.x &&
    t.route[t.route.length - 1].z === t.finish.z,
    `${t.route.length} 节点`);
  let polyLen = 0, minSegment = Infinity;
  for (const g of t.segs) {
    polyLen += g.len;
    minSegment = Math.min(minSegment, g.len);
  }
  check(scope, 'routeLength 与折线长度一致', Math.abs(polyLen - t.routeLength) < 0.01,
    `${polyLen.toFixed(2)} vs ${t.routeLength.toFixed(2)}`);
  check(scope, `路段长度均 ≥ ${SEGMENT_MIN}m`, minSegment >= SEGMENT_MIN, `min=${minSegment.toFixed(1)}m`);
  const margin = t.half - 36;
  const outNodes = t.route.filter(p => Math.abs(p.x) > margin || Math.abs(p.z) > margin);
  check(scope, '路线节点距世界边界 ≥ 36m', outNodes.length === 0,
    outNodes.length ? outNodes.map(p => `${p.name}(${p.x},${p.z})`).join('; ') : `最外 ${t.route.reduce((m, p) => Math.min(m, t.half - Math.max(Math.abs(p.x), Math.abs(p.z))), 999).toFixed(1)}m`);
  const startYawExpected = Math.atan2(-t.segs[0].tx, -t.segs[0].tz);
  const yawDelta = Math.abs(Math.atan2(Math.sin(t.start.yaw - startYawExpected), Math.cos(t.start.yaw - startYawExpected)));
  check(scope, '起点朝向对准第一路段', yawDelta < 1e-6, `yaw=${t.start.yaw.toFixed(3)}rad`);

  // 非相邻路段最短间距：杜绝路线自交 / 串线
  let minNonAdjacent = Infinity, closestPair = '';
  for (let i = 0; i < t.segs.length; i++) {
    for (let k = i + 2; k < t.segs.length; k++) {
      const a = t.segs[i], b = t.segs[k];
      const d = segmentDistance(a.a, a.b, b.a, b.b);
      if (d < minNonAdjacent) { minNonAdjacent = d; closestPair = `${i}-${k}`; }
    }
  }
  check(scope, `非相邻路段间距 ≥ ${NON_ADJACENT_MIN}m（无自交 / 走廊串线）`,
    minNonAdjacent >= NON_ADJACENT_MIN, `min=${minNonAdjacent.toFixed(1)}m（段 ${closestPair}）`);

  // 1.3 检查点避让
  let minCpPatch = Infinity, cpPatchPair = '';
  for (const cp of t.checkpoints) {
    for (const p of t.patches) {
      const clearance = Math.hypot(cp.x - p.x, cp.z - p.z) - p.r;
      if (clearance < minCpPatch) { minCpPatch = clearance; cpPatchPair = `${cp.name}/${p.name}`; }
    }
  }
  check(scope, '检查点距 patch 边缘 ≥ 3m', minCpPatch >= 3,
    `min=${minCpPatch.toFixed(1)}m（${cpPatchPair}）`);
  let minCpJump = Infinity, cpJumpPair = '';
  for (const cp of t.checkpoints) {
    for (const j of t.jumps) {
      const clearance = Math.hypot(cp.x - j.x, cp.z - j.z) - j.len;
      if (clearance < minCpJump) { minCpJump = clearance; cpJumpPair = `${cp.name}/${j.name}`; }
    }
  }
  check(scope, '检查点距跳台中心 ≥ len + 2m', minCpJump >= 2,
    `min=${minCpJump.toFixed(1)}m（${cpJumpPair}）`);

  // 1.4 patch / 跳台 / 功能密度
  const typeCounts = { water: 0, mud: 0, gravel: 0 };
  for (const p of t.patches) typeCounts[p.type] = (typeCounts[p.type] || 0) + 1;
  check(scope, 'patch ≥ 18 且 mud / gravel 均 ≥ 3 · water = 0',
    t.patches.length >= 18 && typeCounts.water === 0 && typeCounts.mud >= 3 && typeCounts.gravel >= 3,
    `total=${t.patches.length} · water=${typeCounts.water} mud=${typeCounts.mud} gravel=${typeCounts.gravel}`);
  check(scope, '全部 patch 位于世界内', t.patches.every(p => Math.abs(p.x) < t.half - 5 && Math.abs(p.z) < t.half - 5), 'OK');
  let maxPatchRouteDist = 0;
  for (const p of t.patches) maxPatchRouteDist = Math.max(maxPatchRouteDist, t.distanceToRoute(p.x, p.z));
  check(scope, '全部 patch 距路线 ≤ 28m（处于有效驾驶走廊）', maxPatchRouteDist <= 28, `max=${maxPatchRouteDist.toFixed(1)}m`);
  let minPatchGap = Infinity, patchPair = '';
  for (let i = 0; i < t.patches.length; i++) {
    for (let k = i + 1; k < t.patches.length; k++) {
      const a = t.patches[i], b = t.patches[k];
      const gap = Math.hypot(a.x - b.x, a.z - b.z) - (a.r + b.r);
      if (gap < minPatchGap) { minPatchGap = gap; patchPair = `${a.name}/${b.name}`; }
    }
  }
  check(scope, 'patch 圆域互不重叠', minPatchGap >= 0, `minGap=${minPatchGap.toFixed(1)}m（${patchPair}）`);
  check(scope, '飞坡 ≥ 5', t.jumps.length >= 5, `${t.jumps.length} 个`);
  check(scope, '外倾弯 ≥ 3', t.bankedTurns.length >= 3, `${t.bankedTurns.length} 个`);
  check(scope, '推荐漂移区 ≥ 5', t.driftZones.length >= 5, `${t.driftZones.length} 个`);
  const longSegments = t.segs.filter(g => g.len >= 140).length;
  const corners = t.checkpoints.filter(c => c.turn >= 22).length;
  const totalTurn = t.checkpoints.reduce((sum, c) => sum + (c.turn || 0), 0);
  check(scope, '公路赛节奏：≥140m 长直段 ≥ 5、有效弯道 ≥ 6、总转向 ≥ 300°',
    longSegments >= 5 && corners >= 6 && totalTurn >= 300,
    `长段=${longSegments} 弯道=${corners} 总转向=${totalTurn.toFixed(0)}°`);

  // 1.5 跳台方向 / 与 patch 的净距
  let minJumpAlign = 1, minJumpLat = 0, minJumpPatchGap = Infinity, jumpPatchPair = '';
  for (const j of t.jumps) {
    const loc = t.locateRoute(j.x, j.z);
    const align = Math.cos(j.rot) * loc.tx + Math.sin(j.rot) * loc.tz;
    minJumpAlign = Math.min(minJumpAlign, align);
    const ca = Math.cos(j.rot), sa = Math.sin(j.rot);
    const lat = Math.abs(-(j.x - loc.px) * sa + (j.z - loc.pz) * ca);
    minJumpLat = Math.max(minJumpLat, lat);
    for (const p of t.patches) {
      const gap = patchJumpGap(p, j);
      if (gap < minJumpPatchGap) { minJumpPatchGap = gap; jumpPatchPair = `${p.name}/${j.name}`; }
    }
    const footprint = [
      { x: j.x + ca * (-j.len), z: j.z + sa * (-j.len) },
      { x: j.x + ca * (j.len * j.lip) + -sa * j.width, z: j.z + sa * (j.len * j.lip) + ca * j.width },
      { x: j.x + ca * (j.len * j.lip) - -sa * j.width, z: j.z + sa * (j.len * j.lip) - ca * j.width },
    ];
    check(scope, `跳台「${j.name}」位于世界内`,
      footprint.every(p => Math.abs(p.x) < t.half - 5 && Math.abs(p.z) < t.half - 5), `rot=${j.rot.toFixed(2)}`);
  }
  check(scope, '跳台朝向与路线切向一致（dot ≥ 0.999）且横向居中', minJumpAlign >= 0.999 && minJumpLat <= 0.2,
    `minDot=${minJumpAlign.toFixed(4)} maxLat=${minJumpLat.toFixed(2)}m`);
  check(scope, '跳台坡道与 patch 凹陷无重叠', minJumpPatchGap >= 0,
    `minGap=${minJumpPatchGap.toFixed(1)}m（${jumpPatchPair}）`);

  // 1.6 赛段覆盖 / 路宽（护栏在 11.6m 外侧，半宽需留足余量）
  const secs = [...t.sections].sort((a, b) => a.from - b.from);
  let sectionCovered = secs.length > 0 && secs[0].from === 0 && secs[secs.length - 1].to === t.segs.length;
  for (let i = 1; i < secs.length; i++) if (secs[i].from !== secs[i - 1].to) sectionCovered = false;
  const minW = Math.min(...secs.map(s => s.width));
  const maxW = Math.max(...secs.map(s => s.width));
  check(scope, 'SECTIONS 连续覆盖全部路段', sectionCovered, secs.map(s => `${s.from}-${s.to}`).join(' '));
  check(scope, `路宽位于 7.5m ~ ${RAIL_CLEAR_WIDTH}m（不侵入护栏）`,
    minW >= 7.5 && maxW <= RAIL_CLEAR_WIDTH, `${minW.toFixed(1)} ~ ${maxW.toFixed(1)}m`);
  // 每个路段通过 routeHalfWidth 采样确认映射正确
  let widthMapOk = true;
  for (const g of t.segs) {
    const mid = { x: (g.a.x + g.b.x) * 0.5, z: (g.a.z + g.b.z) * 0.5 };
    const expected = secs.find(s => g.index >= s.from && g.index < s.to)?.width;
    if (!expected || Math.abs(t.routeHalfWidth(mid.x, mid.z) - expected) > 1e-9) widthMapOk = false;
  }
  check(scope, 'routeHalfWidth 按路段正确返回赛段宽度', widthMapOk, 'OK');
  const surfaceSet = new Set(secs.map(s => s.surface));
  const surfaceLength = { asphalt: 0, gravel: 0, mud: 0 };
  for (const s of secs) {
    for (let gi = s.from; gi < s.to && gi < t.segs.length; gi++) {
      if (surfaceLength[s.surface] !== undefined) surfaceLength[s.surface] += t.segs[gi].len;
    }
  }
  const surfaceLengths = Object.values(surfaceLength).filter(v => v > 0).length;
  check(scope, '赛段路面材质合法（asphalt / gravel / mud），且每条赛道 ≥ 2 种材质',
    secs.every(s => VALID_SURFACES.includes(s.surface)) && surfaceSet.size >= 2 && surfaceLengths >= 2,
    secs.map(s => `${s.from}-${s.to}:${s.surface}`).join(' '));

  // 1.7 高度场：有限性、节点贴合、坡度约束
  let maxNodeDy = 0, maxNodeSlope = 0, maxDrivableSlope = 0, slopeAtPoint = null;
  let finiteHeights = true, minH = Infinity, maxH = -Infinity;
  for (const p of t.route) {
    const h = t.heightAt(p.x, p.z);
    if (!Number.isFinite(h)) finiteHeights = false;
    maxNodeDy = Math.max(maxNodeDy, Math.abs(h - p.h));
    maxNodeSlope = Math.max(maxNodeSlope, t.slopeAt(p.x, p.z));
    minH = Math.min(minH, h); maxH = Math.max(maxH, h);
  }
  check(scope, '路线节点高度有限且贴合设定高程（误差 ≤ 0.2m）',
    finiteHeights && maxNodeDy <= 0.2, `maxΔh=${maxNodeDy.toFixed(3)}m`);
  check(scope, `节点坡度 ≤ ${NODE_SLOPE_MAX}`, maxNodeSlope <= NODE_SLOPE_MAX, `max=${maxNodeSlope.toFixed(3)}`);
  for (let s = 0; s <= t.routeLength; s += 2) {
    const p = t.sampleRoute(s);
    if (!Number.isFinite(p.h)) { finiteHeights = false; break; }
    minH = Math.min(minH, p.h); maxH = Math.max(maxH, p.h);
    const inJump = t.jumps.some(j => insideExpandedJump(p, j, 3));
    if (!inJump) {
      const sl = t.slopeAt(p.x, p.z);
      if (sl > maxDrivableSlope) { maxDrivableSlope = sl; slopeAtPoint = { s: +s.toFixed(1), x: +p.x.toFixed(1), z: +p.z.toFixed(1) }; }
    }
  }
  check(scope, `非跳台路段最大坡度 ≤ ${DRIVABLE_SLOPE_MAX}`,
    maxDrivableSlope <= DRIVABLE_SLOPE_MAX,
    `max=${maxDrivableSlope.toFixed(3)}${slopeAtPoint ? ` @ s=${slopeAtPoint.s}m` : ''}`);
  check(scope, '路线高差 ≥ 12m（具备明显爬升 / 下坡节奏）', maxH - minH >= 12, `${(maxH - minH).toFixed(1)}m`);
  let gridFinite = true, gridMin = Infinity, gridMax = -Infinity;
  for (let iz = 0; iz <= 24; iz++) {
    for (let ix = 0; ix <= 24; ix++) {
      const x = -t.half + (ix / 24) * t.worldSize;
      const z = -t.half + (iz / 24) * t.worldSize;
      const h = t.heightAt(x, z);
      if (!Number.isFinite(h) || h < -10 || h > 160) gridFinite = false;
      gridMin = Math.min(gridMin, h); gridMax = Math.max(gridMax, h);
    }
  }
  check(scope, '全图 25×25 高度采样有限且范围合理', gridFinite, `${gridMin.toFixed(1)}m ~ ${gridMax.toFixed(1)}m`);
  check(scope, '世界边界外返回 -40 哨兵', t.heightAt(t.half + 5, 0) === -40 && t.heightAt(0, -t.half - 5) === -40, '-40');
  check(scope, 'sampleRoute 起终点与路线一致',
    Math.hypot(t.sampleRoute(0).x - t.start.x, t.sampleRoute(0).z - t.start.z) < 1e-6 &&
    Math.hypot(t.sampleRoute(t.routeLength).x - t.finish.x, t.sampleRoute(t.routeLength).z - t.finish.z) < 1e-6,
    `s=0 → ${t.finish.name}`);

  // 1.8 主题元数据
  check(scope, '主题天气 id 合法', WEATHER_IDS.has(t.theme.weather), t.theme.weather);
  check(scope, '背景主题 id 合法', BACKGROUND_IDS.has(t.theme.background), t.theme.background);
  check(scope, 'HDR 天空资源存在',
    fs.existsSync(path.resolve(__dirname, '..', 'public', 'sky', t.theme.sky)),
    t.theme.sky);
  check(scope, '主题强调色 / 地形样式 / 名称完整',
    hexColor(t.accent) && hexColor(t.accentSoft) && !!t.terrainStyle && !!t.name && !!t.region,
    `${t.accent} · ${t.terrainStyle}`);
  const probeX = t.start.x + 13.25, probeZ = t.start.z + 17.5;
  check(scope, 'heightAt / slopeAt 确定性可复现',
    t.heightAt(probeX, probeZ) === t.heightAt(probeX, probeZ) &&
    t.slopeAt(probeX, probeZ) === t.slopeAt(probeX, probeZ),
    `h=${t.heightAt(probeX, probeZ).toFixed(4)}`);

  metricsByTrack.push({
    id: t.id, name: t.name, worldSize: t.worldSize, routeLength: +t.routeLength.toFixed(1),
    routeRatio: +(t.routeLength / OLD_ROUTE_LENGTH).toFixed(2),
    layout: t.layout, layoutLabel: t.layoutLabel,
    checkpoints: t.checkpoints.length, patches: t.patches.length, typeCounts,
    jumps: t.jumps.length, bankedTurns: t.bankedTurns.length, driftZones: t.driftZones.length,
    longSegments, corners, totalTurn: +totalTurn.toFixed(1),
    minNonAdjacent: +minNonAdjacent.toFixed(1), minCpPatch: +minCpPatch.toFixed(1),
    minPatchGap: +minPatchGap.toFixed(1), minJumpPatchGap: +minJumpPatchGap.toFixed(1),
    maxDrivableSlope: +maxDrivableSlope.toFixed(3), elevationRange: +(maxH - minH).toFixed(1),
    surfaces: [...surfaceSet],
    surfaceLength: Object.fromEntries(Object.entries(surfaceLength).map(([k, v]) => [k, +v.toFixed(1)])),
  });
}

check('registry', '三条赛道地形风格互不重复',
  new Set(TRACKS.map(t => t.terrainStyle)).size === TRACKS.length,
  TRACKS.map(t => t.terrainStyle).join(' / '));
check('registry', '三条赛道强调色互不重复',
  new Set(TRACKS.map(t => t.accent)).size === TRACKS.length,
  TRACKS.map(t => t.accent).join(' / '));
check('registry', '至少包含 2 种天气氛围',
  new Set(TRACKS.map(t => t.theme.weather)).size >= 2,
  TRACKS.map(t => t.theme.weather).join(' / '));
check('registry', '赛道轮廓多样化（蝶形 / S 形 / 漩涡，非圆形同质化）',
  new Set(TRACKS.map(t => t.layout)).size === TRACKS.length &&
  TRACKS.some(t => t.layout === 'serpentine') && TRACKS.some(t => t.layout === 'spiral'),
  TRACKS.map(t => `${t.layoutLabel}(${t.layout})`).join(' / '));
check('registry', '全赛道零水体：无 water patch 且所有可见文案不含水系要素',
  TRACKS.every(t => t.patches.every(p => p.type !== 'water')) &&
  TRACKS.every(t => {
    const text = [
      t.name, t.tagline, t.description,
      ...t.checkpoints.flatMap(c => [c.name, c.description]),
      ...t.sections.flatMap(s => [s.name, s.technique]),
      ...t.patches.map(p => p.name),
      ...t.jumps.map(j => j.name),
      ...t.bankedTurns.map(b => b.name),
      ...t.driftZones.map(z => z.label),
    ].join(' ');
    return !WATER_WORDING.test(text);
  }),
  `water patches=${TRACKS.reduce((n, t) => n + t.patches.filter(p => p.type === 'water').length, 0)} · 文案水系词=0`);
check('registry', '全赛道三种路面材质（柏油 / 沙石 / 泥地）全部有实体赛段覆盖',
  VALID_SURFACES.every(surface => TRACKS.every(t => t.sections.some(s => s.surface === surface))),
  TRACKS.map(t => `${t.id}:${[...new Set(t.sections.map(s => s.surface))].join('+')}`).join(' / '));
check('registry', '赛道名称 / 简介 / 地标描述完整',
  TRACKS.every(t => t.name && t.shortName && t.tagline && t.description.length >= 30 &&
    t.checkpoints.every(c => c.name && c.feature && c.description)),
  TRACKS.map(t => t.shortName).join(' / '));

const passed = checks.filter(c => c.ok).length;
const failed = checks.filter(c => !c.ok);
const report = {
  generatedAt: new Date().toISOString(),
  passed: failed.length === 0,
  checksTotal: checks.length,
  checksPassed: passed,
  checksFailed: failed.length,
  reference: {
    oldRouteLength: +OLD_ROUTE_LENGTH.toFixed(2),
    oldWorldSize: OLD_WORLD_SIZE,
    primaryScaleRequirement: 3,
  },
  totals: {
    tracks: TRACKS.length,
    checkpoints: totalCheckpoints,
    routeLength: +TRACKS.reduce((s, t) => s + t.routeLength, 0).toFixed(1),
  },
  tracks: metricsByTrack,
  checks,
};

if (OUT_FILE) {
  const abs = path.resolve(__dirname, '..', OUT_FILE);
  fs.mkdirSync(path.dirname(abs), { recursive: true });
  fs.writeFileSync(abs, JSON.stringify(report, null, 2), 'utf8');
}

if (JSON_ONLY) {
  console.log(JSON.stringify(report, null, 2));
} else {
  console.log('=== 多赛道验收（TrackRegistry）===');
  for (const m of metricsByTrack) {
    console.log(`\n[${m.id}] ${m.name}`);
    console.log(`  轮廓 ${m.layoutLabel}（${m.layout}）· 长直段 ${m.longSegments} · 有效弯道 ${m.corners} · 总转向 ${m.totalTurn}°`);
    console.log(`  世界 ${m.worldSize}m · 路线 ${m.routeLength}m（旧赛道 ${m.routeRatio}×）· 高差 ${m.elevationRange}m`);
    console.log(`  CP ${m.checkpoints} · patch ${m.patches}（泥 ${m.typeCounts.mud} / 石 ${m.typeCounts.gravel} / 水 ${m.typeCounts.water}）· 飞坡 ${m.jumps} · 外倾弯 ${m.bankedTurns} · 漂移区 ${m.driftZones}`);
    console.log(`  非相邻路段间距 ${m.minNonAdjacent}m · CP-patch 净距 ${m.minCpPatch}m · patch 净距 ${m.minPatchGap}m · 跳台-patch 净距 ${m.minJumpPatchGap}m`);
    console.log(`  非跳台最大坡度 ${m.maxDrivableSlope}`);
  }
  if (failed.length) {
    console.log('\n--- 未通过项 ---');
    for (const f of failed) console.log(`FAIL [${f.scope}] ${f.label} :: ${f.detail}`);
  }
  console.log(`\n${passed}/${checks.length} 项通过 · 赛道 ${TRACKS.length} 条 · 检查点合计 ${totalCheckpoints} 个`);
  if (OUT_FILE) console.log(`报告已写入：${OUT_FILE}`);
  if (failed.length) process.exitCode = 1;
}
