// 真实赛道动力测试（dyno）：在当前赛道地形上测加速/刹车/油耗/极速。
// 运行：node tests/dyno.mjs
// 可选：$env:TRACK_ID='redwood-rally'; node tests/dyno.mjs
import * as RAPIER from '@dimforge/rapier3d-compat/rapier.es.js';
import * as THREE from 'three';
import { Vehicle } from '../src/physics/Vehicle.js';
import { FIXED_DT, VEHICLE, SURFACES } from '../src/core/Config.js';
import { getTrack, DEFAULT_TRACK_ID } from '../src/world/TrackRegistry.js';
import { roadSurfaceAtXZ } from '../src/world/RoadSurfaces.js';

await RAPIER.init();

const track = getTrack(process.env.TRACK_ID || DEFAULT_TRACK_ID);
const heightAt = (x, z) => track.heightAt(x, z);
const PATCHES = track.patches;
const SIZE = track.worldSize;
const HALF = SIZE / 2;

// 用与游戏一致的高度函数生成静态 trimesh 地面（采样密度与游戏接近）
const N = Math.min(256, Math.round(track.meshSegments ?? 256));
const verts = new Float32Array((N + 1) * (N + 1) * 3);
const idx = [];
for (let j = 0; j <= N; j++) {
  for (let i = 0; i <= N; i++) {
    const x = -HALF + (i / N) * SIZE, z = -HALF + (j / N) * SIZE;
    const k = (j * (N + 1) + i) * 3;
    verts[k] = x; verts[k + 1] = heightAt(x, z); verts[k + 2] = z;
  }
}
for (let j = 0; j < N; j++) for (let i = 0; i < N; i++) {
  const a = j * (N + 1) + i, b = a + 1, c = a + (N + 1), d = c + 1;
  idx.push(a, c, b, b, c, d);
}
const world = new RAPIER.World({ x: 0, y: -9.81, z: 0 });
world.timestep = FIXED_DT;
world.createCollider(RAPIER.ColliderDesc.trimesh(verts, new Uint32Array(idx)).setFriction(0.9));

function surfAt(x, z) {
  for (const p of PATCHES) {
    if (p.type === 'water') continue;
    if (Math.hypot(x - p.x, z - p.z) < p.r * 0.94) {
      return { ...(SURFACES[p.type === 'gravel' ? 'gravel' : 'mud'] || SURFACES.dry) };
    }
  }
  const road = roadSurfaceAtXZ(track, x, z);
  if (road && SURFACES[road.type]) return { ...SURFACES[road.type] };
  return { ...SURFACES.dry };
}
const terrain = {
  startPosition: () => new THREE.Vector3(track.start.x, heightAt(track.start.x, track.start.z) + 1.3, track.start.z),
  surfaceAt: surfAt,
  waterAt: () => null,
  heightOnMesh: heightAt,
  routeDistance: () => 0,
};
const v = new Vehicle(RAPIER, world, terrain, { emit() {} });
const neutral = { throttle: 0, brake: 0, steer: 0, airPitch: 0, airRoll: 0, handbrake: false };
const gas = { ...neutral, throttle: 1 };
const brake = { ...neutral, brake: 1 };
const advance = (c) => { v.step(FIXED_DT, c); world.step(); };

// —— 路线预测转向（pure pursuit）：让全油门测试沿当前赛道走，而不是直线冲出地图 ——
function steerAlongTrack() {
  const p = v.position;
  const loc = track.locateRoute(p.x, p.z);
  const lookahead = Math.max(18, Math.min(46, v.speedKmh * 0.34));
  const target = track.sampleRoute(Math.min(track.routeLength, loc.s + lookahead));
  // 车头朝向（四元数作用到本地 -Z）
  const q = v.quaternion;
  const fx = -2 * (q.x * q.z + q.w * q.y);
  const fz = -(1 - 2 * (q.x * q.x + q.y * q.y));
  const tx = target.x - p.x, tz = target.z - p.z;
  const len = Math.hypot(tx, tz) || 1;
  const ux = tx / len, uz = tz / len;
  // 车体右向 = (-fz, fx)；正偏角 = 目标在右侧 → c.steer 取正（右转）。
  const rightDot = ux * (-fz) + uz * fx;
  const fwdDot = ux * fx + uz * fz;
  const ang = Math.atan2(rightDot, fwdDot);
  const yawRate = v.body.angvel().y;
  return Math.max(-1, Math.min(1, ang * 1.55 - yawRate * 0.10));
}

const start = terrain.startPosition();
v.reset(start, track.start.yaw);
for (let i = 0; i < 2 / FIXED_DT; i++) advance(neutral); // 静置

console.log(`=== ${track.name} 赛道动力测试 ===`);
console.log(`起点高度 ${start.y.toFixed(2)}m | 质量 ${VEHICLE.mass}kg | 峰值扭矩 ${VEHICLE.engine.maxTorque}Nm`);

// 加速测试：0-100 计时 + 逐秒数据
let t100 = null, fuel0 = v.fuel;
const accel = [];
let accelDone = false;
for (let sec = 1; sec <= 16; sec++) {
  if (accelDone) break;
  for (let i = 0; i < 1 / FIXED_DT; i++) {
    const steer = steerAlongTrack();
    advance({ ...gas, steer });
    if (Math.abs(v.position.x) > HALF - 8 || Math.abs(v.position.z) > HALF - 8) { accelDone = true; break; }
    if (v.position.y < -10) { accelDone = true; break; }
  }
  const kmh = v.speedKmh;
  if (t100 === null && kmh >= 100) t100 = sec - 1 + (100 / kmh);
  accel.push({ s: sec, kmh: +kmh.toFixed(1), rpm: Math.round(v.engineRpm), gear: v.gear + 1,
    fuel: +v.fuel.toFixed(2), accel: +v.accel.toFixed(2) });
}
console.log('\n[全油门加速]');
console.table(accel);
console.log(`0-100km/h: ${t100 ? t100.toFixed(2) + 's' : '未达到'}`);
console.log(`16s 极速: ${accel.at(-1).kmh} km/h | 油耗 ${(fuel0 - v.fuel).toFixed(2)} L`);

// 刹车测试：从当前速度全力制动到停
const vBrake0 = v.speedKmh;
let brakeDist = 0, brakeT = 0;
const p0 = v.position.clone();
for (let i = 0; i < 12 / FIXED_DT && v.speedKmh > 1; i++) {
  advance(brake); brakeT += FIXED_DT;
}
brakeDist = v.position.distanceTo(p0);
console.log('\n[全力制动]');
console.log(`从 ${vBrake0.toFixed(0)} km/h 刹停: ${brakeT.toFixed(2)}s / ${brakeDist.toFixed(1)}m`);

// 稳定性
const offMap = Math.abs(v.position.x) > HALF || Math.abs(v.position.z) > HALF || v.position.y < -5;
console.log('\n[稳定性]');
console.log(`出界/掉地形: ${offMap ? 'FAIL' : 'PASS'} | 位置 (${v.position.x.toFixed(1)}, ${v.position.y.toFixed(1)}, ${v.position.z.toFixed(1)})`);
