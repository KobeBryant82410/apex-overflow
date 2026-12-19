// 检查点门架几何 + 出界判定回归（用户反馈：检查点歪挂/在路面内被扣分）：
//   node tests/checkpoint_gate.test.mjs
// 1) 三赛道全部检查点门架严格垂直于行进方向、横跨路面、立柱落在路面边缘附近；
// 2) 门架本地 +X 经 rotation.y=yaw 后与赛道横向法线重合；
// 3) 出界判定基于真实平滑路面边缘净距：弯道中心 0 误判，越过护栏（边缘外 >3.2m）才罚分。
import * as THREE from 'three';
import { TRACKS } from '../src/world/TrackRegistry.js';
import { checkpointGateFrame } from '../src/world/CheckpointGeometry.js';
import { buildRoadCorridor } from '../src/world/RoadCorridor.js';
import { RAIL } from '../src/world/RailLayout.js';
import { isOffTrackAt, OFF_TRACK_MARGIN } from '../src/game/Scoring.js';
import { Scoring } from '../src/game/Scoring.js';

const results = [];
const check = (name, ok, detail = '') => {
  results.push({ name, ok });
  console.log(`${ok ? 'PASS' : 'FAIL'}  ${name}${detail ? '  ' + detail : ''}`);
};

function smoothCenterSamples(track, step = 1.0) {
  const curve = new THREE.CatmullRomCurve3(
    track.route.map((p) => new THREE.Vector3(p.x, 0, p.z)), false, 'centripetal', 0.5,
  );
  curve.arcLengthDivisions = 2400;
  const len = curve.getLength();
  const n = Math.ceil(len / step);
  const out = [];
  const p = new THREE.Vector3(), tan = new THREE.Vector3();
  for (let i = 0; i <= n; i++) {
    const u = i / n;
    curve.getPointAt(u, p);
    curve.getTangentAt(u, tan);
    out.push({ x: p.x, z: p.z, tx: tan.x, tz: tan.z, s: len * u, hw: track.routeHalfWidth(p.x, p.z) });
  }
  return { samples: out, len };
}

// ---- 1) 门架朝向 ----
let cpTotal = 0, cpOk = 0;
for (const track of TRACKS) {
  let allPerp = true, allYaw = true, allSpan = true, allCenter = true;
  let minSpan = Infinity, maxHw = 0;
  const corridor = buildRoadCorridor(track.route, track.routeHalfWidth, { step: 0.6 });
  let postsOk = true, minPostClear = Infinity, maxPostClear = -Infinity;
  for (const cp of track.checkpoints) {
    cpTotal++;
    const g = checkpointGateFrame(track, cp, { inset: 0.55 });
    const dot = g.acrossX * g.tx + g.acrossZ * g.tz;
    if (Math.abs(dot) > 1e-9) allPerp = false;
    // 切向必须与平滑中心线（与路面 ribbon 同源）的切向一致，而不是折线弦切向
    const n = corridor.nearest(cp.x, cp.z);
    if (Math.hypot(g.x - n.x, g.z - n.z) > 0.01) allCenter = false;
    if (Math.abs(g.tx * n.tx + g.tz * n.tz) < 0.9995) allPerp = false;
    // Three.js: local +X 经 rotation.y=yaw → (cos yaw, 0, -sin yaw)
    const wx = Math.cos(g.yaw), wz = -Math.sin(g.yaw);
    if (Math.hypot(wx - g.acrossX, wz - g.acrossZ) > 1e-9) allYaw = false;
    // 切线方向经同一 yaw 应得到 -offset 方向：门架面向来车（横梁正对车头）
    if (Math.abs(g.yaw - Math.atan2(-g.tx, -g.tz)) > 1e-12) allYaw = false;
    const inside = g.halfSpan >= g.hw && g.halfSpan >= 5.5 && g.halfSpan <= g.hw + 2.85;
    if (!inside) allSpan = false;
    minSpan = Math.min(minSpan, g.halfSpan); maxHw = Math.max(maxHw, g.hw);
    if (Math.hypot(g.x - cp.x, g.z - cp.z) > 0.5) allCenter = false;
    // 两根立柱必须真正落在可见路面之外、护栏以内（不会像旧版那样插进沥青路面）
    for (const side of [-1, 1]) {
      const px = g.x + g.acrossX * side * g.halfSpan, pz = g.z + g.acrossZ * side * g.halfSpan;
      const clear = corridor.edgeClearance(px, pz);
      minPostClear = Math.min(minPostClear, clear); maxPostClear = Math.max(maxPostClear, clear);
      if (clear < 0.5 || clear > RAIL.edgeMargin - 0.15) postsOk = false;
    }
    if (allPerp && allYaw && allSpan && allCenter) cpOk++;
  }
  check(`[${track.id}] 检查点门架垂直于行进方向`, allPerp, `${track.checkpoints.length} 个`);
  check(`[${track.id}] 门架 rotation.y 与横向法线一致`, allYaw);
  check(`[${track.id}] 门架跨度覆盖路面`, allSpan, `minHalfSpan=${minSpan.toFixed(2)} maxHw=${maxHw.toFixed(2)}`);
  check(`[${track.id}] 立柱落在路面外、护栏内（不侵入路面）`, postsOk,
    `立柱距路面边缘净距 ${minPostClear.toFixed(2)}~${maxPostClear.toFixed(2)}m（护栏 ${RAIL.edgeMargin.toFixed(1)}m）`);
  check(`[${track.id}] 检查点位于平滑中心线上`, allCenter);
}
check('三赛道检查点总数（14+13+12）', cpTotal === 39, `${cpTotal}`);

// ---- 2) 平滑路面走廊 + 出界判定 ----
for (const track of TRACKS) {
  const corridor = buildRoadCorridor(track.route, track.routeHalfWidth, { step: 1.2 });
  const { samples } = smoothCenterSamples(track, 1.0);
  let insideCount = 0, maxClear = -Infinity;
  for (const s of samples) {
    const c = corridor.edgeClearance(s.x, s.z);
    maxClear = Math.max(maxClear, c);
    if (c < -0.2) insideCount++;
  }
  check(`[${track.id}] 平滑中心线全程位于路面内（净距<-0.2m）`, insideCount === samples.length,
    `${insideCount}/${samples.length} maxClear=${maxClear.toFixed(2)}m`);
  // 中心线向两侧横移 1m 仍在路面内
  let lateralOk = true;
  for (let i = 0; i < samples.length; i += 17) {
    const s = samples[i];
    const nx = -s.tz, nz = s.tx;
    for (const off of [-s.hw + 1.0, s.hw - 1.0]) {
      if (corridor.edgeClearance(s.x + nx * off, s.z + nz * off) > -0.2) lateralOk = false;
    }
  }
  check(`[${track.id}] 路面边缘内 1m 不判出界`, lateralOk);
  // 路面边缘外 1.5m（护栏内缓冲区）仍不罚；边缘外 4.5m（护栏外）才罚
  let shoulderOk = true, beyondOk = true;
  for (let i = 0; i < samples.length; i += 23) {
    const s = samples[i];
    const nx = -s.tz, nz = s.tx;
    const shoulder = corridor.edgeClearance(s.x + nx * (s.hw + 1.5), s.z + nz * (s.hw + 1.5));
    if (shoulder > OFF_TRACK_MARGIN) shoulderOk = false;
    const beyond = corridor.edgeClearance(s.x + nx * (s.hw + OFF_TRACK_MARGIN + 1.3), s.z + nz * (s.hw + OFF_TRACK_MARGIN + 1.3));
    if (beyond <= OFF_TRACK_MARGIN) beyondOk = false;
  }
  check(`[${track.id}] 路肩/缓冲区（净距≈1.5m）不罚分`, shoulderOk);
  check(`[${track.id}] 越过护栏（净距>${OFF_TRACK_MARGIN}m）才罚分`, beyondOk);
}

// ---- 3) 旧口径误判复现：apex 弯道中心折线距 >15.5m 但真实在路面内 ----
{
  const track = TRACKS[0];
  const { samples } = smoothCenterSamples(track, 0.8);
  let worst = null;
  for (const s of samples) {
    const d = track.distanceToRoute(s.x, s.z);
    if (!worst || d > worst.d) worst = { ...s, d };
  }
  check('apex 弯道中心距折线弦 >15.5m（旧判定必然误罚）', worst.d > 15.5, `max弦距=${worst.d.toFixed(2)}m @s=${worst.s.toFixed(0)}m`);
  const corridor = buildRoadCorridor(track.route, track.routeHalfWidth, { step: 1.2 });
  const clear = corridor.edgeClearance(worst.x, worst.z);
  const fakeTerrain = { roadEdgeClearance: (x, z) => corridor.edgeClearance(x, z), routeDistance: (x, z) => track.distanceToRoute(x, z) };
  check('新判定：该弯道中心点不出界', clear < 0 && isOffTrackAt(fakeTerrain, worst.x, worst.z) === false,
    `edgeClearance=${clear.toFixed(2)}m`);
}

// ---- 4) Scoring.update：在路面内 0 罚分；越过护栏后正常罚分 ----
function makeScoring(edgeClearance) {
  const toasts = [];
  const terrain = { roadEdgeClearance: () => edgeClearance, routeDistance: () => 24, resetCheckpoints() {}, markCheckpoint() {} };
  const vehicle = {
    position: { x: 0, y: 0, z: 0 },
    quaternion: new THREE.Quaternion(),
    speedKmh: 90, grounded: true, slipAngle: 0,
  };
  const hud = { showToast: (a, b) => toasts.push([a, b]), showResult() {} };
  const scoring = new Scoring(terrain, vehicle, hud, null);
  return { scoring, toasts };
}
{
  // 过掉检查点阶段：把 cpIndex 推到末尾并远离终点，只测出界逻辑
  const inRoad = makeScoring(-2.4);
  inRoad.scoring.running = true; inRoad.scoring.cpIndex = 999; inRoad.scoring.vehicle.position.x = 99999;
  for (let i = 0; i < 40; i++) inRoad.scoring.update(0.05);
  check('Scoring：在路面内（净距 -2.4m）连续 2s 不罚分、不出界', inRoad.scoring.penalty === 0 && !inRoad.scoring.offTrack && inRoad.toasts.every((t) => !String(t[0]).includes('冲出赛道')));

  const out = makeScoring(4.6);
  out.scoring.running = true; out.scoring.cpIndex = 999; out.scoring.vehicle.position.x = 99999;
  for (let i = 0; i < 20; i++) out.scoring.update(0.05);
  check('Scoring：越过护栏（净距 +4.6m）1s 后正常罚分', out.scoring.offTrack && out.scoring.penalty > 0 && out.scoring.timePenalty > 0,
    `penalty=${out.scoring.penalty.toFixed(1)} timePenalty=${out.scoring.timePenalty.toFixed(2)}`);
}

const passed = results.filter((r) => r.ok).length;
console.log(`\n${passed}/${results.length} PASS`);
if (passed !== results.length) process.exit(1);
