// ============================================================================
// RailLayout.js — 护栏布局（视觉网格与 Rapier 碰撞体共用的唯一事实源）
// ----------------------------------------------------------------------------
// 旧实现沿原始 ROUTE 折线做斜接外偏 11.6m；可见路面 ribbon 却是 Catmull-Rom 平滑曲线，
// 在长直道接大角度弯时曲线可偏离折线 10m 以上，导致护栏直接落到路面上。
// 现行实现与 createRoadRibbon 使用同一条 centripetal Catmull-Rom 中心线：
//   护栏横向位置 = 局部路面半宽 hw(s) + 安全余量 edgeMargin（默认 3.0m）
// 因而任何赛段、任何弯道都不会侵入路面；仍按 4m 步长重采样为 points/segments，
// 视觉 InstancedMesh 与物理 cuboid 完全同源。
// ============================================================================

import * as THREE from 'three';
import { ROUTE, heightAt, routeHalfWidth, HALF } from './TrackSpec.js';

export const RAIL = {
  edgeMargin: 3.0,  // 护栏中心线/内侧面到可见路面边缘的最小横向净空（m）
  offset: 11.6,     // 旧版折线绝对偏置，仅作为显式 opts.offset 时的兼容回退
  step: 4.0,        // 沿线重采样步长（m）= 立柱间距 = 单个碰撞体长度
  height: 1.25,     // 碰撞体自地面起的高度（m），与立柱 1.155 + 顶帽 1.29 视觉顶面一致
  embed: 0.25,      // 碰撞体向地下埋入的深度（m），坡面起伏处不漏缝
  halfThick: 0.09,  // 碰撞体半厚（m）≈ 横杆厚 0.2m 的一半
  friction: 0.35,
  restitution: 0.08,
};

function appendSegments(segments, sidePoints, side) {
  const Y = new THREE.Vector3(0, 1, 0), Z = new THREE.Vector3(0, 0, 1);
  const qYaw = new THREE.Quaternion(), qPitch = new THREE.Quaternion(), q = new THREE.Quaternion();
  for (let i = 0; i < sidePoints.length - 1; i++) {
    const a = sidePoints[i], b = sidePoints[i + 1];
    const dx = b.x - a.x, dy = b.y - a.y, dz = b.z - a.z;
    const hlen = Math.hypot(dx, dz), len = Math.hypot(hlen, dy);
    if (len < 0.05) continue;
    qYaw.setFromAxisAngle(Y, Math.atan2(-dz, dx));
    qPitch.setFromAxisAngle(Z, Math.atan2(dy, hlen));
    q.copy(qYaw).multiply(qPitch);
    segments.push({
      side,
      ax: a.x, ay: a.y, az: a.z, bx: b.x, by: b.y, bz: b.z,
      len, qx: q.x, qy: q.y, qz: q.z, qw: q.w,
    });
  }
}

/** 与可见路面 ribbon 同源的平滑护栏：沿 Catmull-Rom 中心线按 hw(s)+edgeMargin 偏置。 */
function computeRibbonRailLayout(route, heightFn, opts, halfWidthFn) {
  const step = Math.max(0.5, opts.step ?? RAIL.step);
  const edgeMargin = Math.max(0, opts.edgeMargin ?? RAIL.edgeMargin);
  const sampleStep = Math.max(0.25, opts.sampleStep ?? 0.9);
  const lim = (opts.half ?? HALF) - 1.5;
  const curve = new THREE.CatmullRomCurve3(
    route.map((p) => new THREE.Vector3(p.x, 0, p.z)), false, 'centripetal', 0.5,
  );
  curve.arcLengthDivisions = 2400; // 与 createRoadRibbon 完全一致
  const totalLen = curve.getLength();
  const N = Math.max(16, Math.ceil(totalLen / sampleStep));
  const p = new THREE.Vector3(), tg = new THREE.Vector3();
  const samples = [];
  for (let i = 0; i <= N; i++) {
    const u = i / N;
    curve.getPointAt(u, p);
    curve.getTangentAt(u, tg);
    tg.y = 0;
    if (tg.lengthSq() < 1e-12) continue;
    tg.normalize();
    samples.push({
      x: p.x, z: p.z, s: totalLen * u,
      rx: -tg.z, rz: tg.x, // 行进方向右手侧单位法线（与 ribbon 的 right 同号）
      hw: Math.max(0.5, Number(halfWidthFn(p.x, p.z)) || 0),
    });
  }
  if (samples.length < 2) return { points: [], segments: [], mode: 'empty' };

  const points = [], segments = [];
  for (const side of [-1, 1]) {
    const dense = [];
    for (const c of samples) {
      const ox = side * c.rx, oz = side * c.rz;
      let lat = c.hw + edgeMargin;
      let x = c.x + ox * lat, z = c.z + oz * lat;
      if (Math.abs(x) > lim || Math.abs(z) > lim) {
        // 护栏目标点越界：沿外法线把净空收窄到地形网格内，仍保证在路面之外。
        let lo = 0, hi = lat;
        for (let it = 0; it < 18; it++) {
          const mid = (lo + hi) * 0.5;
          const px = c.x + ox * mid, pz = c.z + oz * mid;
          if (Math.abs(px) <= lim && Math.abs(pz) <= lim) lo = mid; else hi = mid;
        }
        lat = lo;
        x = c.x + ox * lat; z = c.z + oz * lat;
        if (Math.abs(x) > lim || Math.abs(z) > lim) {
          x = Math.max(-lim, Math.min(lim, x));
          z = Math.max(-lim, Math.min(lim, z));
        }
      }
      dense.push({ x, z, ox, oz, s: c.s, hw: c.hw, lat });
    }

    // 按累计弧长以固定步长重采样 → 立柱间距均匀、碰撞体长度受控。
    const cum = [0];
    for (let i = 1; i < dense.length; i++) {
      cum.push(cum[i - 1] + Math.hypot(dense[i].x - dense[i - 1].x, dense[i].z - dense[i - 1].z));
    }
    const railLen = cum[cum.length - 1];
    if (railLen < 0.05) continue;
    const count = Math.max(2, Math.round(railLen / step));
    const sidePoints = [];
    let j = 0;
    for (let k = 0; k <= count; k++) {
      const target = (railLen * k) / count;
      while (j < cum.length - 2 && cum[j + 1] < target) j++;
      const segLen = cum[j + 1] - cum[j];
      const f = segLen > 1e-9 ? (target - cum[j]) / segLen : 0;
      const a = dense[j], b = dense[j + 1];
      const x = a.x + (b.x - a.x) * f, z = a.z + (b.z - a.z) * f;
      let ox = a.ox + (b.ox - a.ox) * f, oz = a.oz + (b.oz - a.oz) * f;
      const ol = Math.hypot(ox, oz) || 1;
      ox /= ol; oz /= ol;
      sidePoints.push({
        x, y: heightFn(x, z), z, side,
        ox, oz,
        s: a.s + (b.s - a.s) * f,
        halfWidth: a.hw + (b.hw - a.hw) * f,
        railOffset: a.lat + (b.lat - a.lat) * f,
      });
    }
    points.push(...sidePoints);
    appendSegments(segments, sidePoints, side);
  }
  return { points, segments, mode: 'ribbon', edgeMargin, step };
}

/** 旧版折线斜接外偏（仅当调用方显式传 opts.offset 且 followRibbon!==true 时使用）。 */
function computeLegacyRailLayout(route, heightFn, opts) {
  const offset = opts.offset ?? RAIL.offset;
  const step = opts.step ?? RAIL.step;
  const lim = (opts.half ?? HALF) - 1.5;
  const n = route.length;
  if (n < 2) return { points: [], segments: [], mode: 'empty' };

  const normals = [];
  for (let i = 0; i < n - 1; i++) {
    const a = route[i], b = route[i + 1];
    const dx = b.x - a.x, dz = b.z - a.z, len = Math.hypot(dx, dz) || 1;
    normals.push({ x: -dz / len, z: dx / len, tx: dx / len, tz: dz / len });
  }
  const miter = [];
  for (let i = 0; i < n; i++) {
    const pa = normals[Math.max(0, i - 1)], pb = normals[Math.min(n - 2, i)];
    const denom = 1 + pa.x * pb.x + pa.z * pb.z;
    if (denom < 0.15) miter.push({ x: (pa.x + pb.x) * 0.5, z: (pa.z + pb.z) * 0.5 });
    else miter.push({ x: (pa.x + pb.x) / denom, z: (pa.z + pb.z) / denom });
  }
  const slideIntoBounds = (bx, bz, dx, dz) => {
    let lo = -1e9, hi = 1e9;
    for (const [b, dc] of [[bx, dx], [bz, dz]]) {
      if (Math.abs(dc) < 1e-9) { if (Math.abs(b) > lim) return null; continue; }
      let t1 = (-lim - b) / dc, t2 = (lim - b) / dc;
      if (t1 > t2) { const tmp = t1; t1 = t2; t2 = tmp; }
      if (t1 > lo) lo = t1;
      if (t2 < hi) hi = t2;
    }
    if (lo > hi) return null;
    if (lo <= 0 && 0 <= hi) return 0;
    return lo > 0 ? lo : hi;
  };

  const points = [], segments = [];
  for (const side of [-1, 1]) {
    const chain = [];
    for (let i = 0; i < n; i++) {
      const v = route[i];
      let x = v.x + side * offset * miter[i].x;
      let z = v.z + side * offset * miter[i].z;
      if (Math.abs(x) > lim || Math.abs(z) > lim) {
        const e = normals[i === n - 1 ? n - 2 : Math.min(i, n - 2)];
        const bx = v.x + side * offset * e.x, bz = v.z + side * offset * e.z;
        let best = null;
        for (const [dx, dz] of [[-e.tx, -e.tz], [e.tx, e.tz]]) {
          const tau = slideIntoBounds(bx, bz, dx, dz);
          if (tau !== null && (best === null || Math.abs(tau) < Math.abs(best.tau))) best = { tau, dx, dz };
        }
        if (best) { x = bx + best.dx * best.tau; z = bz + best.dz * best.tau; }
        else { x = Math.max(-lim, Math.min(lim, x)); z = Math.max(-lim, Math.min(lim, z)); }
      }
      chain.push({ x, z, y: heightFn(x, z) });
    }
    const sidePoints = [];
    for (let i = 0; i < n - 1; i++) {
      const a = chain[i], b = chain[i + 1];
      const len = Math.hypot(b.x - a.x, b.z - a.z);
      const k = Math.max(1, Math.ceil(len / step));
      for (let s = 0; s < k; s++) {
        const t = s / k;
        const x = a.x + (b.x - a.x) * t, z = a.z + (b.z - a.z) * t;
        sidePoints.push({ x, y: heightFn(x, z), z, side });
      }
    }
    const last = chain[n - 1];
    sidePoints.push({ x: last.x, y: last.y, z: last.z, side });
    points.push(...sidePoints);
    appendSegments(segments, sidePoints, side);
  }
  return { points, segments, mode: 'legacy', offset, step };
}

/**
 * 生成护栏两侧的连续偏置折线与细分段（纯函数，Node 可直接测试）。
 * 默认与可见路面 ribbon 同源；显式传 opts.offset 时回退旧版折线斜接算法。
 * @param route    路线折线 [{x,z}, ...]（默认 TrackSpec.ROUTE）
 * @param heightFn (x,z)=>地面高度
 * @param opts     { edgeMargin, halfWidthFn, half, step, offset?, followRibbon? }
 * @returns { points:[{x,y,z,side,ox?,oz?,s?}], segments:[{side,ax..bz,len,qx..qw}], mode }
 */
export function computeRailLayout(route = ROUTE, heightFn = heightAt, opts = {}) {
  const halfWidthFn = opts.halfWidthFn === undefined ? routeHalfWidth : opts.halfWidthFn;
  const useRibbon = opts.followRibbon === true
    || (opts.offset === undefined && typeof halfWidthFn === 'function');
  return useRibbon
    ? computeRibbonRailLayout(route, heightFn, opts, halfWidthFn)
    : computeLegacyRailLayout(route, heightFn, opts);
}

/**
 * 用布局生成 Rapier 静态护栏碰撞体（每细分段一个 cuboid）。
 * 局部 X = 段方向，Y = 护栏法向（高），Z = 厚度；沿 X 两端各外扩 0.6·halfThick
 * 让相邻碰撞体互相咬合，折线转弯处也不留缝。
 */
export function createRailColliders(RAPIER, world, layout, opts = {}) {
  const H = opts.height ?? RAIL.height, embed = opts.embed ?? RAIL.embed;
  const halfThick = opts.halfThick ?? RAIL.halfThick;
  const friction = opts.friction ?? RAIL.friction, restitution = opts.restitution ?? RAIL.restitution;
  const colliders = [];
  const up = new THREE.Vector3(), q = new THREE.Quaternion();
  const centerOffset = H * 0.5 - embed;
  for (const s of layout.segments) {
    q.set(s.qx, s.qy, s.qz, s.qw);
    up.set(0, 1, 0).applyQuaternion(q);
    const desc = RAPIER.ColliderDesc
      .cuboid(s.len * 0.5 + halfThick * 0.6, H * 0.5, halfThick)
      .setTranslation(
        (s.ax + s.bx) * 0.5 + up.x * centerOffset,
        (s.ay + s.by) * 0.5 + up.y * centerOffset,
        (s.az + s.bz) * 0.5 + up.z * centerOffset,
      )
      .setRotation({ x: s.qx, y: s.qy, z: s.qz, w: s.qw })
      .setFriction(friction)
      .setRestitution(restitution);
    colliders.push(world.createCollider(desc));
  }
  return colliders;
}

export default { RAIL, computeRailLayout, createRailColliders };
