// 车辆物理最终验证：静置稳定性 + 全油门加速。
// 运行：node tests/physics.test.mjs
// Node ESM 必须用 rapier.es.js（包默认 main 是 CJS，直接 import 会 ambiguous）。
import * as RAPIER from '@dimforge/rapier3d-compat/rapier.es.js';
import * as THREE from 'three';
import { Vehicle } from '../src/physics/Vehicle.js';
import { FIXED_DT, VEHICLE } from '../src/core/Config.js';

await RAPIER.init();

const world = new RAPIER.World({ x: 0, y: -9.81, z: 0 });
world.timestep = FIXED_DT;
// 平坦刚性地面（顶面 y=0）
world.createCollider(
  RAPIER.ColliderDesc.cuboid(400, 0.5, 400).setTranslation(0, -0.5, 0).setFriction(1.0)
);

const startPos = new THREE.Vector3(0, 1.35, 0);
const terrain = {
  startPosition: () => startPos.clone(),
  surfaceAt: () => ({ type: 'dry', mu: 1.0, viscous: 0, quadratic: 0 }),
  heightOnMesh: () => 0,
  routeDistance: () => 0,
};
const vehicle = new Vehicle(RAPIER, world, terrain, { emit() {} });
const neutral = { throttle: 0, brake: 0, steer: 0, airPitch: 0, airRoll: 0, handbrake: false };
const fullGas = { ...neutral, throttle: 1 };

const results = [];
const check = (name, ok, detail) => {
  results.push({ name, ok, detail });
  console.log(`${ok ? 'PASS' : 'FAIL'}  ${name}  ${detail}`);
};
const advance = (controls) => {
  vehicle.step(FIXED_DT, controls);
  world.step();
};

// ── 1. 静置 3 秒 ──────────────────────────────────────────────
for (let i = 0; i < 3 / FIXED_DT; i++) advance(neutral);
const restY = vehicle.position.y;
const restVy = vehicle.body.linvel().y;
const restLoad = vehicle.wheels.reduce((s, w) => s + w.load, 0);
const targetLoad = VEHICLE.mass * VEHICLE.gravity;
check('静置高度 1.1~1.4m', restY >= 1.1 && restY <= 1.4, `y=${restY.toFixed(3)}m`);
check('静置垂直速度 |vy|<0.2m/s', Math.abs(restVy) < 0.2, `vy=${restVy.toFixed(4)}m/s`);
check('四轮载荷 ≈18600N ±20%', Math.abs(restLoad - targetLoad) / targetLoad <= 0.2,
  `Σload=${restLoad.toFixed(0)}N (目标 ${targetLoad.toFixed(0)}N)`);
check('静置四轮接地', vehicle.wheels.every(w => w.contact),
  `contact=${vehicle.wheels.map(w => +w.contact).join('')}`);

// ── 2. 复位后全油门 8 秒 ──────────────────────────────────────
vehicle.reset(startPos, 0);
let t100 = null;
let minY = Infinity, maxY = -Infinity;
let minRpm = Infinity, maxRpm = -Infinity;
let maxGear = 0;
let airborneSteps = 0;
const steps = Math.round(8 / FIXED_DT);
for (let i = 0; i < steps; i++) {
  advance(fullGas);
  const y = vehicle.position.y;
  minY = Math.min(minY, y); maxY = Math.max(maxY, y);
  if (vehicle.groundedCount < 3) airborneSteps++;
  minRpm = Math.min(minRpm, vehicle.engineRpm);
  maxRpm = Math.max(maxRpm, vehicle.engineRpm);
  maxGear = Math.max(maxGear, vehicle.gear + 1);
  if (t100 === null && vehicle.speedKmh >= 100) t100 = (i + 1) * FIXED_DT;
}

check('无弹射/不腾空（平地全程≥3轮接地）', airborneSteps === 0 && maxY < 1.8,
  `y∈[${minY.toFixed(3)}, ${maxY.toFixed(3)}]m，离地步数=${airborneSteps}`);
// 动力已从 390→660 N·m（用户要求"更强"），0-100 从 7.56s 提升到 ~3.3s（跑车水平）。
// 区间下限相应放宽到 2.5s：<2.5s 反而不合理（超跑一般 2.5-3.5s）。
check('0-100 km/h 用时 2.5~8s', t100 !== null && t100 >= 2.5 && t100 <= 8,
  t100 === null ? '8s 内未达到 100km/h' : `t=${t100.toFixed(2)}s`);
check('最高档位合理 (2~6挡)', maxGear >= 2 && maxGear <= 6, `maxGear=${maxGear}`);
check('rpm 始终在 800~7200', minRpm >= 799 && maxRpm <= 7201,
  `rpm∈[${Math.round(minRpm)}, ${Math.round(maxRpm)}]`);
check('终点速度 >100 km/h', vehicle.speedKmh > 100, `末速=${vehicle.speedKmh.toFixed(1)}km/h`);

const failed = results.filter(r => !r.ok);
console.log(`\n${results.length - failed.length}/${results.length} 项通过`);
if (failed.length) process.exitCode = 1;
