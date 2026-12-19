import * as THREE from 'three';

// 与 RoadSurfaces / RailLayout 同源的 centripetal Catmull-Rom 平滑中心线。
// 用于判断车辆距「真实平滑路面边缘」的距离，避免折线弦中心线在弯道处误判出界。
const clamp = (v, a, b) => Math.max(a, Math.min(b, v));

export function buildRoadCorridor(route, halfWidthFn, opts = {}) {
  const curve = new THREE.CatmullRomCurve3(
    route.map((p) => new THREE.Vector3(p.x, 0, p.z)), false, 'centripetal', 0.5,
  );
  curve.arcLengthDivisions = opts.arcLengthDivisions ?? 2400;
  const length = curve.getLength();
  const step = Math.max(0.4, opts.step ?? 0.8);
  const count = Math.max(16, Math.ceil(length / step));
  const samples = [];
  const p = new THREE.Vector3(), tan = new THREE.Vector3();
  for (let i = 0; i <= count; i++) {
    const u = i / count;
    curve.getPointAt(u, p);
    curve.getTangentAt(u, tan);
    const tl = Math.hypot(tan.x, tan.z) || 1;
    const hw = Math.max(0.5, Number(halfWidthFn(p.x, p.z)) || 0);
    samples.push({ x: p.x, z: p.z, tx: tan.x / tl, tz: tan.z / tl, hw, s: length * u, u });
  }

  // 最近点：先找最近采样，再在相邻两段的折线投影上精修（距离/位置/半宽按段线性插值），
  // 切向取相邻采样切向的归一化插值 → 与可见路面 ribbon 的切向一致。
  function nearest(x, z) {
    let best = Infinity, idx = 0;
    for (let i = 0; i < samples.length; i++) {
      const dx = samples[i].x - x, dz = samples[i].z - z;
      const d2 = dx * dx + dz * dz;
      if (d2 < best) { best = d2; idx = i; }
    }
    let proj = null;
    for (const j of [idx - 1, idx]) {
      if (j < 0 || j >= samples.length - 1) continue;
      const a = samples[j], b = samples[j + 1];
      const ex = b.x - a.x, ez = b.z - a.z;
      const l2 = ex * ex + ez * ez || 1e-9;
      const f = clamp(((x - a.x) * ex + (z - a.z) * ez) / l2, 0, 1);
      const px = a.x + ex * f, pz = a.z + ez * f;
      const d = Math.hypot(x - px, z - pz);
      if (!proj || d < proj.distance) {
        let tx = a.tx + (b.tx - a.tx) * f, tz = a.tz + (b.tz - a.tz) * f;
        const tl = Math.hypot(tx, tz) || 1;
        tx /= tl; tz /= tl;
        proj = {
          distance: d, x: px, z: pz, tx, tz,
          hw: a.hw + (b.hw - a.hw) * f,
          s: a.s + (b.s - a.s) * f,
        };
      }
    }
    return {
      ...proj, index: idx, sample: samples[idx],
      // 兼容旧字段：sample 为最近采样
    };
  }

  // > 0 表示在真实路面边缘之外；< 0 表示仍在路面内。
  function edgeClearance(x, z) {
    const n = nearest(x, z);
    return n.distance - n.hw;
  }

  return { length, samples, nearest, edgeClearance };
}

export default buildRoadCorridor;
