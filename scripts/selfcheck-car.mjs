/**
 * 车辆造型自检（Node，无浏览器）：mock canvas/document → 实例化 CarModel →
 * 量包围盒、离地视觉、轮拱/轮眉坐标、玻璃占比、三角面数。
 * 运行：node scripts/selfcheck-car.mjs
 */
import * as THREE from 'three';

/* ---------- 轻量 canvas / document mock（仅满足 CanvasTexture 构造） ---------- */
function makeCtx() {
  const noop = () => {};
  return {
    canvas: { width: 1024, height: 1024 },
    createImageData: (w, h) => ({ data: new Uint8ClampedArray(w * h * 4), width: w, height: h }),
    getImageData: (x, y, w, h) => ({ data: new Uint8ClampedArray(w * h * 4), width: w, height: h }),
    putImageData: noop, fillRect: noop, clearRect: noop, beginPath: noop, closePath: noop,
    moveTo: noop, lineTo: noop, arcTo: noop, arc: noop, stroke: noop, fill: noop,
    save: noop, restore: noop, translate: noop, rotate: noop, scale: noop, fillText: noop,
    createLinearGradient: () => ({ addColorStop: noop }),
    measureText: () => ({ width: 100 }),
    fillStyle: '', strokeStyle: '', lineWidth: 1, font: '', textAlign: '', textBaseline: '',
  };
}
global.document = {
  createElement(tag) {
    if (tag === 'canvas') {
      const c = { width: 1024, height: 1024 };
      c.getContext = () => makeCtx();
      return c;
    }
    return {};
  },
};

const { createCarModel } = await import('../src/vehicle/CarModel.js');
const { VEHICLE: V } = await import('../src/core/Config.js');

const scene = new THREE.Scene();
const car = createCarModel(scene);
const group = car.group;

/* ---------- 静态压缩 → 静置轮心/地面 ---------- */
const staticCompress = (V.mass * V.gravity / 4) / V.suspension.stiffness; // ≈0.1013
const restSuspLen = V.suspension.restLength - staticCompress;              // ≈0.339
const restWheelY = -V.halfHeight - restSuspLen;
const groundY = restWheelY - V.wheelRadius;

/* 模拟静置：把视觉轮心提到静置高度（真实游戏由 sync 完成） */
car.sync({
  position: new THREE.Vector3(),
  quaternion: new THREE.Quaternion(),
  wheels: car.wheels.map(() => ({ suspLen: restSuspLen, steer: 0, spinAngle: 0 })),
  grounded: true,
  _lastControls: { brake: 0 },
});
group.updateMatrixWorld(true);

/* ---------- 包围盒（排除车轮 steerPivot 动态层，量车身外壳用全量） ---------- */
const boxAll = new THREE.Box3().setFromObject(group);
const size = new THREE.Vector3(); boxAll.getSize(size);

/* 车身壳体：只统计 paint / paintMatte 材质且属于静态合并体的网格 */
let tri = 0, meshCount = 0;
const glassMats = new Set();
group.traverse(o => {
  if (!o.isMesh) return;
  meshCount++;
  const g = o.geometry;
  const per = g.index ? g.index.count / 3 : (g.attributes.position ? g.attributes.position.count / 3 : 0);
  const inst = o.isInstancedMesh ? o.count : 1;
  tri += per * inst;
});

/* ---------- 玻璃占比：区分侧窗(x法向薄片)与前后风挡(横跨车宽) ---------- */
let glassArea = 0, glassQuads = 0;
let sideGlassArea = 0, sideGlassMinY = 9, sideGlassMaxY = -9;
group.traverse(o => {
  if (!o.isMesh || o.isInstancedMesh) return;
  const m = o.material;
  if (!m || !(m.transmission > 0)) return;
  glassMats.add(m.uuid);
  const g = o.geometry, p = g.attributes.position;
  if (!p) return;
  // 用世界坐标判断是否是侧窗：bbox.x 宽度 < 0.35 → 贴在侧面的薄片
  const wb = new THREE.Box3().setFromObject(o);
  const isSideWindow = (wb.max.x - wb.min.x) < 0.35;
  const idx = g.index;
  const triCount = idx ? idx.count / 3 : p.count / 3;
  for (let t = 0; t < triCount; t++) {
    const a = new THREE.Vector3(), b = new THREE.Vector3(), c = new THREE.Vector3();
    const ia = idx ? idx.getX(t * 3) : t * 3;
    const ib = idx ? idx.getX(t * 3 + 1) : t * 3 + 1;
    const ic = idx ? idx.getX(t * 3 + 2) : t * 3 + 2;
    a.fromBufferAttribute(p, ia); b.fromBufferAttribute(p, ib); c.fromBufferAttribute(p, ic);
    const area = b.clone().sub(a).cross(c.clone().sub(a)).length() * 0.5;
    glassArea += area;
    glassQuads++;
    if (isSideWindow) {
      // 侧视投影 = YZ 平面投影面积（去掉 x 影响）
      const ay = a.y, by = b.y, cy = c.y, az = a.z, bz = b.z, cz = c.z;
      sideGlassArea += Math.abs((by - ay) * (cz - az) - (cy - ay) * (bz - az)) * 0.5;
      sideGlassMinY = Math.min(sideGlassMinY, ay, by, cy);
      sideGlassMaxY = Math.max(sideGlassMaxY, ay, by, cy);
    }
  }
});
const carSideArea = 4.64 * (0.56 - (-0.90));     // 车长 × 侧视高（顶0.56 ~ 钣金底-0.90）
const glassHeightRatio = (sideGlassMaxY - sideGlassMinY) / (0.56 - (-0.90));

/* ---------- 关键部件 y 坐标抽样：找 paintDark 轮眉与 dark 内衬 ---------- */
const samples = { flareY: [], linerY: [] };
group.traverse(o => {
  if (!o.isMesh) return;
  const g = o.geometry; if (!g?.attributes?.position) return;
  g.computeBoundingBox();
  const bb = g.boundingBox;
  // 轮眉：paintDark 色 0x260a0e；内衬：dark 半圆柱。用几何特征识别
  const col = o.material?.color?.getHex?.();
  if (col === 0x260a0e && bb.max.y - bb.min.y > 0.9) samples.flareY.push(+((bb.max.y + bb.min.y) / 2).toFixed(3));
});

/* ---------- 极值网格诊断：找穿地/超高部件 ---------- */
const extremes = [];
group.traverse(o => {
  if (!o.isMesh || !o.geometry?.attributes?.position) return;
  const wb = new THREE.Box3().setFromObject(o);
  extremes.push({
    minY: +wb.min.y.toFixed(3), maxY: +wb.max.y.toFixed(3),
    color: o.material?.color?.getHexString?.() || '?',
    type: o.geometry.type, inst: o.isInstancedMesh ? o.count : 1,
  });
});
const lowest = [...extremes].sort((a, b) => a.minY - b.minY).slice(0, 6);
const highest = [...extremes].sort((a, b) => b.maxY - a.maxY).slice(0, 6);

const SIDE_VIEW_H = 1.40; // 侧视可见高度基准（顶0.52 - 门槛-0.90 ≈1.42）
const report = {
  '[物理] 静态压缩量': +staticCompress.toFixed(3),
  '[物理] 静置轮心 y': +restWheelY.toFixed(3),
  '[物理] 地面 y': +groundY.toFixed(3),
  '[包围盒] 长 size.z': +size.z.toFixed(3),
  '[包围盒] 宽 size.x': +size.x.toFixed(3),
  '[包围盒] 高 size.y': +size.y.toFixed(3),
  '[包围盒] min.y': +boxAll.min.y.toFixed(3),
  '[包围盒] max.y': +boxAll.max.y.toFixed(3),
  '[离地] 侧围钣金底 y=-0.90 → 离地': +(-0.90 - groundY).toFixed(3),
  '[离地] 轮胎接地(胎块穿地,正常)': +(boxAll.min.y - groundY).toFixed(3),
  '[玻璃] 三角面片数': glassQuads,
  '[玻璃] 侧窗侧视投影面积 m²': +sideGlassArea.toFixed(3),
  '[玻璃] 侧窗占车侧面积比': +(sideGlassArea / carSideArea).toFixed(3),
  '[玻璃] 侧窗高/车高': +glassHeightRatio.toFixed(3),
  '[性能] 三角面总数': Math.round(tri),
  '[性能] Mesh 数': meshCount,
  '[轮眉] paintDark拱环中心y样本': samples.flareY.slice(0, 8),
  '[目标] 车高/D': +(size.y / V.wheelRadius / 2).toFixed(2),
};
console.log('=== 车辆造型自检 ===');
for (const [k, v] of Object.entries(report)) console.log(k.padEnd(34), v);
console.log('\n最低 6 个网格:', JSON.stringify(lowest));
console.log('最高 6 个网格:', JSON.stringify(highest));
console.log('\n[JSON]\n' + JSON.stringify(report, null, 2));

car.dispose();
