// 880 N·m 动力总成与氮气扭矩验收：
//   node tests/power_880.test.mjs
// 覆盖：发动机/齿比配置、干土与高附着直线加速、极速、直线稳定性、氮气两路真实施力。
import * as RAPIER from '@dimforge/rapier3d-compat/rapier.es.js';
import * as THREE from 'three';
import { Vehicle } from '../src/physics/Vehicle.js';
import { FIXED_DT, VEHICLE } from '../src/core/Config.js';
import { NOS } from '../src/game/Abilities.js';

await RAPIER.init();

const neutral = { throttle: 0, brake: 0, steer: 0, airPitch: 0, airRoll: 0, handbrake: false };
const results = [];
const check = (name, ok, detail = '') => {
  results.push({ name, ok });
  console.log(`${ok ? 'PASS' : 'FAIL'}  ${name}${detail ? '  ' + detail : ''}`);
};

function makeRig(mu = 1.0) {
  const world = new RAPIER.World({ x: 0, y: -9.81, z: 0 });
  world.timestep = FIXED_DT;
  world.createCollider(
    RAPIER.ColliderDesc.cuboid(5000, 0.5, 5000).setTranslation(0, -0.5, 0).setFriction(1.0)
  );
  const terrain = {
    startPosition: () => new THREE.Vector3(0, 1.35, 0),
    surfaceAt: () => ({ type: 'dry', mu, viscous: 0, quadratic: 0 }),
    heightOnMesh: () => 0,
    routeDistance: () => 0,
  };
  const vehicle = new Vehicle(RAPIER, world, terrain, { emit() {} });
  vehicle.reset(new THREE.Vector3(0, 1.35, 0), 0);
  return { world, vehicle };
}

function accelerate(mu, duration, boost = null) {
  const { world, vehicle } = makeRig(mu);
  let t100 = null, t200 = null, top = 0;
  let worstUpY = 1, maxY = -Infinity, airborneSteps = 0;
  for (let i = 0; i < Math.round(duration / FIXED_DT); i++) {
    vehicle.boost = boost;
    vehicle.step(FIXED_DT, { ...neutral, throttle: 1 });
    world.step();
    const speed = vehicle.speedKmh;
    top = Math.max(top, speed);
    if (t100 === null && speed >= 100) t100 = (i + 1) * FIXED_DT;
    if (t200 === null && speed >= 200) t200 = (i + 1) * FIXED_DT;
    const up = new THREE.Vector3(0, 1, 0).applyQuaternion(vehicle.quaternion);
    worstUpY = Math.min(worstUpY, up.y);
    maxY = Math.max(maxY, vehicle.position.y);
    if ((i + 1) * FIXED_DT > 0.1 && vehicle.groundedCount < 3) airborneSteps++;
  }
  return { vehicle, t100, t200, top, worstUpY, maxY, airborneSteps, endSpeed: vehicle.speedKmh };
}

// ── 1) 配置基线：880 N·m、6 速密齿比、4.50 主减 ─────────────────────────────
{
  const E = VEHICLE.engine;
  check('动力配置：峰值扭矩 880 N·m',
    E.maxTorque === 880, `${E.maxTorque} N·m`);
  check('动力配置：6 速密齿比 + 4.50 主减',
    E.gears.length === 6 && E.finalDrive === 4.5,
    `gears=[${E.gears.join(', ')}] final=${E.finalDrive}`);
  check('氮气配置：喷气 + 轮端扭矩双通道',
    NOS.thrust.jet === 4200 && NOS.thrust.wheelTorque === 1800,
    `jet=${NOS.thrust.jet}N wheelTorque=${NOS.thrust.wheelTorque}N·m`);
}

// ── 2) μ=1.0 干地台架：约 3.0s 破百、约 8s 破二百、25s 极速 >265km/h ─────────
{
  const r = accelerate(1.0, 25);
  const tiltDeg = Math.acos(Math.max(-1, Math.min(1, r.worstUpY))) * 180 / Math.PI;
  check('μ=1.0：0-100 约 3.0s（2.7~3.4s）',
    r.t100 !== null && r.t100 >= 2.7 && r.t100 <= 3.4,
    `${r.t100?.toFixed(2)}s`);
  check('μ=1.0：0-200 约 8s（7.2~8.8s）',
    r.t200 !== null && r.t200 >= 7.2 && r.t200 <= 8.8,
    `${r.t200?.toFixed(2)}s`);
  check('μ=1.0：25s 极速 >265km/h',
    r.top > 265, `${r.top.toFixed(1)}km/h`);
  check('μ=1.0：直线不弹射、不腾空、不侧翻',
    r.airborneSteps === 0 && r.maxY < 1.6 && tiltDeg < 5,
    `airySteps=${r.airborneSteps} maxY=${r.maxY.toFixed(3)}m tilt=${tiltDeg.toFixed(2)}°`);
}

// ── 3) μ=1.2 干土实战：更强牵引仍保持稳定 ────────────────────────────────────
{
  const r = accelerate(1.2, 25);
  const tiltDeg = Math.acos(Math.max(-1, Math.min(1, r.worstUpY))) * 180 / Math.PI;
  check('μ=1.2：0-100 约 2.5s（2.1~3.0s）',
    r.t100 !== null && r.t100 >= 2.1 && r.t100 <= 3.0,
    `${r.t100?.toFixed(2)}s`);
  check('μ=1.2：0-200 约 7.4s（6.8~8.2s）',
    r.t200 !== null && r.t200 >= 6.8 && r.t200 <= 8.2,
    `${r.t200?.toFixed(2)}s`);
  check('μ=1.2：25s 极速 >265km/h',
    r.top > 265, `${r.top.toFixed(1)}km/h`);
  check('μ=1.2：直线稳定且四轮贴地',
    r.airborneSteps === 0 && r.maxY < 1.6 && tiltDeg < 5,
    `airySteps=${r.airborneSteps} maxY=${r.maxY.toFixed(3)}m tilt=${tiltDeg.toFixed(2)}°`);
}

// ── 4) 氮气：extraThrust 与 extraTorque 均真实作用于车辆 ─────────────────────
function boostWindow(payload) {
  const { world, vehicle } = makeRig(1.0);
  let guard = 0;
  while (vehicle.speedKmh < 80 && guard++ < Math.round(8 / FIXED_DT)) {
    vehicle.boost = null;
    vehicle.step(FIXED_DT, { ...neutral, throttle: 1 });
    world.step();
  }
  const start = vehicle.speedKmh;
  let minWheels = 4, maxUpY = 1;
  for (let i = 0; i < Math.round(1.5 / FIXED_DT); i++) {
    vehicle.boost = payload;
    vehicle.step(FIXED_DT, { ...neutral, throttle: 1 });
    world.step();
    minWheels = Math.min(minWheels, vehicle.groundedCount);
    const upY = new THREE.Vector3(0, 1, 0).applyQuaternion(vehicle.quaternion).y;
    maxUpY = Math.min(maxUpY, upY);
  }
  return { gain: vehicle.speedKmh - start, minWheels, maxUpY, start };
}
{
  const base = boostWindow(null);
  const torque = boostWindow({ active: true, envelope: 1, extraThrust: 0, extraTorque: NOS.thrust.wheelTorque });
  const both = boostWindow({
    active: true, envelope: 1, extraThrust: NOS.thrust.jet, extraTorque: NOS.thrust.wheelTorque,
  });
  check('氮气：extraTorque 单独接入且提升轮端加速',
    torque.gain > base.gain + 0.4,
    `基准 +${base.gain.toFixed(1)} → 扭矩 +${torque.gain.toFixed(1)} km/h`);
  check('氮气：双通道合力显著提升中段加速',
    both.gain > base.gain + 10,
    `基准 +${base.gain.toFixed(1)} → 氮气 +${both.gain.toFixed(1)} km/h`);
  check('氮气：加速仍受附着约束且不掀翻车辆',
    both.minWheels === 4 && both.maxUpY > 0.98,
    `minWheels=${both.minWheels} minUpY=${both.maxUpY.toFixed(4)}`);
}

// ── 5) 高速满舵全油门：动力升级后仍不掀翻、不腾空 ────────────────────────────
function highSpeedFullSteer(steer) {
  const { world, vehicle } = makeRig(1.2);
  for (let i = 0; i < Math.round(3 / FIXED_DT); i++) {
    vehicle.step(FIXED_DT, { ...neutral, throttle: 1 });
    world.step();
  }
  let worstUpY = 1, airborneSteps = 0, maxSpeed = 0;
  for (let i = 0; i < Math.round(4 / FIXED_DT); i++) {
    vehicle.step(FIXED_DT, { ...neutral, throttle: 1, steer });
    world.step();
    const upY = new THREE.Vector3(0, 1, 0).applyQuaternion(vehicle.quaternion).y;
    worstUpY = Math.min(worstUpY, upY);
    if (vehicle.groundedCount < 3) airborneSteps++;
    maxSpeed = Math.max(maxSpeed, vehicle.speedKmh);
  }
  return { worstUpY, airborneSteps, maxSpeed };
}
{
  const left = highSpeedFullSteer(1);
  const right = highSpeedFullSteer(-1);
  const worstUpY = Math.min(left.worstUpY, right.worstUpY);
  const tiltDeg = Math.acos(Math.max(-1, Math.min(1, worstUpY))) * 180 / Math.PI;
  check('高速满舵全油门：左右 4s 不翻车不腾空',
    left.airborneSteps === 0 && right.airborneSteps === 0 && tiltDeg < 8,
    `tilt=${tiltDeg.toFixed(2)}° airy=${left.airborneSteps + right.airborneSteps} `
    + `speed=${Math.max(left.maxSpeed, right.maxSpeed).toFixed(0)}km/h`);
}

const failed = results.filter(r => !r.ok);
console.log(`\n动力验收：${results.length - failed.length}/${results.length} 项通过`);
if (failed.length) {
  console.log('失败项：', failed.map(f => f.name).join('; '));
  process.exitCode = 1;
}
