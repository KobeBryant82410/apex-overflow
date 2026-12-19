import { buildRoadCorridor } from './RoadCorridor.js';

// 检查点门架几何框架（纯函数，Node 可测）：
// 门架横梁沿「真实平滑路面」的横向法线跨过路面，车辆沿切向穿过；不再随世界 X 轴歪斜。
// 注意：检查点坐标是折线 ROUTE 的顶点（弯道处折线切向与平滑路面切向最多相差 ~45°），
// 所以必须用与 ribbon/护栏同源的平滑中心线求最近点与切向，而不是 track.locateRoute 的折线切向。
const corridorCache = new WeakMap();
function corridorFor(track) {
  let c = corridorCache.get(track);
  if (!c) {
    c = buildRoadCorridor(track.route, track.routeHalfWidth, { step: 0.6 });
    corridorCache.set(track, c);
  }
  return c;
}

export function checkpointGateFrame(track, cp, opts = {}) {
  const inset = Number.isFinite(opts.inset) ? opts.inset : 0.6;
  const minClear = Number.isFinite(opts.minClear) ? opts.minClear : 0.55;
  const cor = opts.corridor || corridorFor(track);
  const n = cor.nearest(cp.x, cp.z);
  const hw = n.hw;
  // 横向法线（行进方向右侧）：(tx,tz) → across = (-tz, tx)
  const acrossX = -n.tz, acrossZ = n.tx;
  // 从路面边缘起向外找最小立柱偏置：要求立柱中心到真实路面边缘净距 ≥ minClear（含柱半径余量）。
  // 实测三赛道全部 39 个检查点只需 hw+0.6 即可清出路面，且远在护栏（hw+3.0）以内。
  let need = hw + inset;
  for (const side of [-1, 1]) {
    let t = Math.max(5.5, hw + 0.35);
    for (; t <= hw + 2.8; t += 0.05) {
      let ok = true;
      for (const e of [-0.16, 0, 0.16]) {
        const px = n.x + acrossX * side * (t + e), pz = n.z + acrossZ * side * (t + e);
        if (cor.edgeClearance(px, pz) < minClear) { ok = false; break; }
      }
      if (ok) break;
    }
    need = Math.max(need, t);
  }
  const halfSpan = Math.max(5.5, need);
  const yaw = Math.atan2(-n.tx, -n.tz);
  return {
    x: n.x, z: n.z, yaw, tx: n.tx, tz: n.tz,
    acrossX, acrossZ, hw, halfSpan,
    sourceX: cp.x, sourceZ: cp.z, snap: Math.hypot(n.x - cp.x, n.z - cp.z),
  };
}

export default checkpointGateFrame;
