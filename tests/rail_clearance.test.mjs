// 护栏净空验收（用户反馈“栏杆加到跑道上”回归）：
//   node tests/rail_clearance.test.mjs
// 校验三赛道护栏与可见 Catmull-Rom 路面 ribbon 同源，任何采样点都在路面外且留足安全净空；
// 同时确认视觉网格与 Rapier 碰撞体共用同一份 segments。
import * as THREE from 'three';
import * as RAPIER from '@dimforge/rapier3d-compat/rapier.es.js';
import { TRACKS } from '../src/world/TrackRegistry.js';
import { RAIL, computeRailLayout, createRailColliders } from '../src/world/RailLayout.js';
import * as TerrainModule from '../src/world/Terrain.js';

await RAPIER.init();
const results = [];
const check = (name, ok, detail = '') => {
  results.push({ name, ok });
  console.log(`${ok ? 'PASS' : 'FAIL'}  ${name}${detail ? '  ' + detail : ''}`);
};

function buildRoadSamples(track, step = 0.9) {
  // 与 TerrainMaterial.createRoadRibbon 完全相同的中心线参数化。
  const curve = new THREE.CatmullRomCurve3(
    track.route.map((p) => new THREE.Vector3(p.x, 0, p.z)), false, 'centripetal', 0.5,
  );
  curve.arcLengthDivisions = 2400;
  const len = curve.getLength();
  const n = Math.ceil(len / step);
  const samples = [];
  const p = new THREE.Vector3();
  for (let i = 0; i <= n; i++) {
    curve.getPointAt(i / n, p);
    samples.push({ x: p.x, z: p.z, hw: track.routeHalfWidth(p.x, p.z) });
  }
  return { samples, len };
}

function nearestClearance(road, x, z) {
  let best = Infinity, hw = 0;
  for (let i = 0; i < road.length; i++) {
    const r = road[i];
    const d = (r.x - x) ** 2 + (r.z - z) ** 2;
    if (d < best) { best = d; hw = r.hw; }
  }
  return Math.sqrt(best) - hw;
}

function densify(points, step = 1.0) {
  const out = [];
  for (let i = 0; i < points.length - 1; i++) {
    const a = points[i], b = points[i + 1];
    if (a.side !== b.side) continue;
    const len = Math.hypot(b.x - a.x, b.z - a.z);
    const k = Math.max(1, Math.ceil(len / step));
    for (let j = 0; j < k; j++) {
      const t = j / k;
      out.push({ x: a.x + (b.x - a.x) * t, z: a.z + (b.z - a.z) * t, side: a.side });
    }
  }
  const last = points[points.length - 1];
  out.push({ x: last.x, z: last.z, side: last.side });
  return out;
}

function segCross(a, b, c, d) {
  const o = (p, q, r) => (q.x - p.x) * (r.z - p.z) - (q.z - p.z) * (r.x - p.x);
  return ((o(a, b, c) > 0 && o(a, b, d) < 0) || (o(a, b, c) < 0 && o(a, b, d) > 0))
    && ((o(c, d, a) > 0 && o(c, d, b) < 0) || (o(c, d, a) < 0 && o(c, d, b) > 0));
}

check('Terrain.js 仍重导出 RailLayout 的护栏 API（旧引用兼容）',
  TerrainModule.RAIL === RAIL && TerrainModule.computeRailLayout === computeRailLayout
    && TerrainModule.createRailColliders === createRailColliders);
check('护栏安全净空常量为 3.0m', RAIL.edgeMargin === 3.0, `edgeMargin=${RAIL.edgeMargin}m`);

for (const track of TRACKS) {
  const road = buildRoadSamples(track);
  const opts = {
    half: track.half, halfWidthFn: track.routeHalfWidth, edgeMargin: RAIL.edgeMargin,
  };
  const layout = computeRailLayout(track.route, track.heightAt, opts);
  const ribbon = densify(layout.points, 0.8);
  let minClear = Infinity, onRoad = 0, outOfBounds = 0, minOffsetMargin = Infinity;
  const lim = track.half - 1.5;
  for (const q of ribbon) {
    const c = nearestClearance(road.samples, q.x, q.z);
    if (c < minClear) minClear = c;
    if (c < 0) onRoad++;
    if (Math.abs(q.x) > lim + 0.01 || Math.abs(q.z) > lim + 0.01) outOfBounds++;
  }
  for (const p of layout.points) {
    minOffsetMargin = Math.min(minOffsetMargin, p.railOffset - p.halfWidth);
  }
  let selfCross = 0;
  for (const side of [-1, 1]) {
    const pts = layout.points.filter((p) => p.side === side);
    for (let i = 0; i < pts.length - 1; i += 2) {
      for (let j = i + 4; j < pts.length - 1; j += 2) {
        if (segCross(pts[i], pts[i + 1], pts[j], pts[j + 1])) selfCross++;
      }
    }
  }
  const sideCounts = [-1, 1].map((side) => layout.points.filter((p) => p.side === side).length);
  const expectedSegs = sideCounts[0] + sideCounts[1] - 2;
  check(`[${track.id}] 护栏沿可见路面中心线生成（ribbon 模式）`,
    layout.mode === 'ribbon' && layout.points.length > 500 && sideCounts.every((n) => n > 200),
    `points=${layout.points.length} L/R=${sideCounts[1]}/${sideCounts[0]} segs=${layout.segments.length}`);
  check(`[${track.id}] 护栏零侵入路面（所有采样点净空 > 1.2m）`,
    onRoad === 0 && minClear > 1.2,
    `minClear=${minClear.toFixed(2)}m onRoad=${onRoad}/${ribbon.length}`);
  check(`[${track.id}] 护栏横向净空始终 ≥ 路面半宽 + edgeMargin - 放样弦差`,
    minOffsetMargin >= RAIL.edgeMargin - 0.8,
    `min(railOffset-hw)=${minOffsetMargin.toFixed(2)}m`);
  check(`[${track.id}] 护栏全部位于地形边界内且无自交/回折`,
    outOfBounds === 0 && selfCross === 0,
    `oob=${outOfBounds} selfCross=${selfCross} maxCoord=${Math.max(...layout.points.map((p) => Math.max(Math.abs(p.x), Math.abs(p.z)))).toFixed(1)} / lim=${lim}`);
  check(`[${track.id}] 视觉与碰撞体同源（segments 数一致且可创建 Rapier collider）`,
    layout.segments.length === expectedSegs,
    `segments=${layout.segments.length} expected=${expectedSegs}`);
  const world = new RAPIER.World({ x: 0, y: -9.81, z: 0 });
  const colliders = createRailColliders(RAPIER, world, layout);
  check(`[${track.id}] Rapier 护栏碰撞体全部创建成功`,
    colliders.length === layout.segments.length && colliders.every((c) => Number.isFinite(c.translation().x)),
    `colliders=${colliders.length}`);
  world.free();
}

// 回归对照：旧版折线斜接偏置在同一检测下会大面积侵入路面，证明本测试能捕获用户反馈的缺陷。
{
  const track = TRACKS[0];
  const road = buildRoadSamples(track);
  const legacy = computeRailLayout(track.route, track.heightAt, { half: track.half, offset: 11.6 });
  const samples = densify(legacy.points, 0.8);
  const bad = samples.filter((q) => nearestClearance(road.samples, q.x, q.z) < 0).length;
  const worst = Math.min(...samples.map((q) => nearestClearance(road.samples, q.x, q.z)));
  check('回归对照：旧折线 11.6m 偏置确实会侵入路面（已被新算法替代）',
    legacy.mode === 'legacy' && bad / samples.length > 0.3 && worst < -5,
    `onRoad=${(bad / samples.length * 100).toFixed(1)}% worst=${worst.toFixed(2)}m`);
}

const failed = results.filter((r) => !r.ok);
console.log(`\n护栏净空验收：${results.length - failed.length}/${results.length} 通过`);
if (failed.length) {
  console.error('未通过项：\n' + failed.map((r) => `  - ${r.name}`).join('\n'));
  process.exit(1);
}
