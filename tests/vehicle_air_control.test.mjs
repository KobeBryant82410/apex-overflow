// 空中姿态约束验收：
//   node tests/vehicle_air_control.test.mjs
// 覆盖：持续按键最多单圈、松键回正、起跳按键防误触、角速度/角加速度硬上限、
//       倒扣 + 随机高速自旋恢复、落地前回正与落地后状态清零。
import * as RAPIER from '@dimforge/rapier3d-compat/rapier.es.js';
import * as THREE from 'three';
import { Vehicle } from '../src/physics/Vehicle.js';
import { FIXED_DT, VEHICLE } from '../src/core/Config.js';

await RAPIER.init();
const A = VEHICLE.airAssist;
const neutral = { throttle: 0, brake: 0, steer: 0, airPitch: 0, airRoll: 0, handbrake: false };
const results = [];
const check = (name, ok, detail = '') => {
  results.push({ name, ok });
  console.log(`${ok ? 'PASS' : 'FAIL'}  ${name}${detail ? '  ' + detail : ''}`);
};

function makeAirWorld({ gravity = 0, flat = false, startY = 100 } = {}) {
  const world = new RAPIER.World({ x: 0, y: gravity, z: 0 });
  world.timestep = FIXED_DT;
  if (flat) {
    world.createCollider(
      RAPIER.ColliderDesc.cuboid(600, 0.5, 600).setTranslation(0, -0.5, 0).setFriction(1.0)
    );
  }
  const terrain = {
    startPosition: () => new THREE.Vector3(0, flat ? 1.35 : startY, 0),
    surfaceAt: () => ({ type: 'dry', mu: 1.1, viscous: 0, quadratic: 0 }),
    heightOnMesh: () => (flat ? 0 : -100),
    routeDistance: () => 0,
  };
  const vehicle = new Vehicle(RAPIER, world, terrain, { emit() {} });
  return { world, terrain, vehicle };
}

const upVec = (vehicle) => new THREE.Vector3(0, 1, 0).applyQuaternion(vehicle.quaternion);
const angSpeed = (vehicle) => {
  const a = vehicle.body.angvel();
  return Math.hypot(a.x, a.y, a.z);
};

function runCapped(key) {
  const { world, vehicle } = makeAirWorld();
  vehicle.reset(new THREE.Vector3(0, 100, 0), 0);
  let maxRate = 0, maxTrick = 0, maxCount = 0, maxStepDelta = 0, prevRate = 0, totalAngle = 0;
  let firstTrickTime = null, recoverTime = null, modes = new Set(), reasons = new Set();
  for (let i = 0; i < Math.round(5 / FIXED_DT); i++) {
    // 起跳前两步保持中立（解除起跳武装），之后持续按住同一个特技键 4.98s。
    const c = i < 2 ? neutral : { ...neutral, [key]: 1 };
    const before = vehicle.quaternion;
    vehicle.step(FIXED_DT, c);
    world.step();
    const q = vehicle.quaternion;
    const dq = q.clone().multiply(before.clone().invert());
    if (dq.w < 0) { dq.x *= -1; dq.y *= -1; dq.z *= -1; dq.w *= -1; }
    totalAngle += 2 * Math.acos(Math.max(-1, Math.min(1, dq.w)));
    maxRate = Math.max(maxRate, vehicle.airAngularRate);
    maxTrick = Math.max(maxTrick, vehicle.trickAngle);
    maxCount = Math.max(maxCount, vehicle.airTrickCount);
    maxStepDelta = Math.max(maxStepDelta, Math.abs(vehicle.airAngularRate - prevRate));
    prevRate = vehicle.airAngularRate;
    modes.add(vehicle.airMode);
    if (vehicle.airMode === 'trick' && firstTrickTime === null) firstTrickTime = i * FIXED_DT;
    if (vehicle.airMode === 'recover' && recoverTime === null) recoverTime = i * FIXED_DT;
    if (vehicle.airRecoveryReason) reasons.add(vehicle.airRecoveryReason);
  }
  return {
    vehicle, world, maxRate, maxTrick, maxCount, maxStepDelta, totalAngle,
    firstTrickTime, recoverTime, modes, reasons,
  };
}

// ── 1) 持续按住横滚：最多一圈后锁入恢复，最终稳定回正 ─────────────────────────
{
  const r = runCapped('airRoll');
  const up = upVec(r.vehicle);
  check('持续横滚：只触发一次特技', r.maxCount === 1 && r.modes.has('trick') && r.modes.has('recover'),
    `count=${r.maxCount} modes=${[...r.modes].join('>')}`);
  check('持续横滚：累计指令角被限制在 360°', r.maxTrick <= A.maxTrickAngle + 1e-6,
    `max=${(r.maxTrick * 180 / Math.PI).toFixed(1)}° / limit=${(A.maxTrickAngle * 180 / Math.PI).toFixed(0)}°`);
  check('持续横滚：达到角限后锁入 recover', r.reasons.has('angle-limit') && r.vehicle.airRecoveryReason === 'angle-limit',
    `reason=${r.vehicle.airRecoveryReason} recover@${r.recoverTime?.toFixed(2)}s`);
  check('持续横滚：实际总转角不超过 1.2 圈（不再无限翻滚）',
    r.totalAngle * 180 / Math.PI <= 435 && r.totalAngle * 180 / Math.PI >= 320,
    `实际=${(r.totalAngle * 180 / Math.PI).toFixed(1)}°`);
  check('持续横滚：角速度硬上限 ≤ config', r.maxRate <= A.maxTotalRate + 0.08,
    `max=${r.maxRate.toFixed(3)} ≤ ${A.maxTotalRate} rad/s`);
  check('持续横滚：角加速度受控', r.maxStepDelta <= A.trickRollAccel * FIXED_DT + 0.01,
    `Δω/step=${r.maxStepDelta.toFixed(3)} ≤ ${(A.trickRollAccel * FIXED_DT).toFixed(3)}`);
  check('持续横滚：5s 后自动摆正并停转', up.y > 0.995 && angSpeed(r.vehicle) < 0.05 && r.vehicle.airMode === 'recover',
    `upY=${up.y.toFixed(4)} ω=${angSpeed(r.vehicle).toFixed(4)}`);
}

// ── 2) 持续按住俯仰/后空翻：同样只能一圈 ─────────────────────────────────────
{
  const r = runCapped('airPitch');
  const up = upVec(r.vehicle);
  check('持续后空翻：只触发一次特技', r.maxCount === 1 && r.reasons.has('angle-limit'),
    `count=${r.maxCount} reason=${r.vehicle.airRecoveryReason}`);
  check('持续后空翻：累计指令角被限制在 360°', r.maxTrick <= A.maxTrickAngle + 1e-6,
    `max=${(r.maxTrick * 180 / Math.PI).toFixed(1)}°`);
  check('持续后空翻：实际总转角 ≤ 1.25 圈（含回正路径）', r.totalAngle * 180 / Math.PI <= 450,
    `实际=${(r.totalAngle * 180 / Math.PI).toFixed(1)}°`);
  check('持续后空翻：角速度/角加速度受控', r.maxRate <= A.maxTotalRate + 0.08 && r.maxStepDelta <= A.recoveryPitchAccel * FIXED_DT + 0.01,
    `maxω=${r.maxRate.toFixed(3)} Δω=${r.maxStepDelta.toFixed(3)}`);
  check('持续后空翻：5s 后自动摆正并停转', up.y > 0.995 && angSpeed(r.vehicle) < 0.05,
    `upY=${up.y.toFixed(4)} ω=${angSpeed(r.vehicle).toFixed(4)}`);
}

// ── 3) 松键立即回正；recover 后同一次腾空内再按也不能二次翻滚 ──────────────────
{
  const { world, vehicle } = makeAirWorld();
  vehicle.reset(new THREE.Vector3(0, 100, 0), 0);
  for (let i = 0; i < 2; i++) { vehicle.step(FIXED_DT, neutral); world.step(); }
  // 按 0.42s 后松开
  for (let i = 0; i < Math.round(0.42 / FIXED_DT); i++) {
    vehicle.step(FIXED_DT, { ...neutral, airPitch: 1 }); world.step();
  }
  const angleAtRelease = vehicle.trickAngle;
  let releaseReason = '';
  for (let i = 0; i < Math.round(1.6 / FIXED_DT); i++) {
    vehicle.step(FIXED_DT, neutral); world.step();
    if (vehicle.airMode === 'recover' && !releaseReason) releaseReason = vehicle.airRecoveryReason;
  }
  const up1 = upVec(vehicle), rate1 = angSpeed(vehicle);
  check('松键后 1.6s 内回正停转', up1.y > 0.985 && rate1 < 0.1 && releaseReason === 'input-released',
    `upY=${up1.y.toFixed(4)} ω=${rate1.toFixed(3)} reason=${releaseReason} angle=${(angleAtRelease * 57.3).toFixed(0)}°`);
  // 再次猛按相反方向：应保持 recover，不得重新进入 trick
  let reTriggered = false;
  for (let i = 0; i < Math.round(1.2 / FIXED_DT); i++) {
    vehicle.step(FIXED_DT, { ...neutral, airPitch: -1, airRoll: 1 }); world.step();
    if (vehicle.airMode === 'trick') reTriggered = true;
  }
  const up2 = upVec(vehicle);
  check('同一次腾空 recover 后不可再次触发特技', !reTriggered && vehicle.airMode === 'recover' && up2.y > 0.98,
    `mode=${vehicle.airMode} upY=${up2.y.toFixed(3)} count=${vehicle.airTrickCount}`);
}

// ── 4) 起跳时一直按住的键不触发自动翻转 ───────────────────────────────────────
{
  const { world, vehicle } = makeAirWorld();
  vehicle.reset(new THREE.Vector3(0, 100, 0), 0);
  const before = vehicle.quaternion.clone();
  let maxRate = 0;
  for (let i = 0; i < Math.round(1.2 / FIXED_DT); i++) {
    // 模拟全油门按 W 过坡：airPitch=-1 从离地第一帧就保持
    vehicle.step(FIXED_DT, { ...neutral, throttle: 1, airPitch: -1 }); world.step();
    maxRate = Math.max(maxRate, vehicle.airAngularRate);
  }
  const delta = before.angleTo(vehicle.quaternion) * 180 / Math.PI;
  check('起跳已按住的 W 不触发自动前翻', vehicle.airTrickCount === 0 && vehicle.trickAngle === 0 && delta < 6,
    `旋转=${delta.toFixed(2)}° count=${vehicle.airTrickCount} mode=${vehicle.airMode}`);
  // 松开一帧后重新按下 S：仍可主动触发后空翻
  vehicle.step(FIXED_DT, neutral); world.step();
  for (let i = 0; i < 24; i++) { vehicle.step(FIXED_DT, { ...neutral, airPitch: 1 }); world.step(); }
  check('回中后再次按键可正常触发特技', vehicle.airTrickCount === 1 && vehicle.trickAngle > 0.05 && maxRate <= A.maxTotalRate + 0.08,
    `count=${vehicle.airTrickCount} angle=${(vehicle.trickAngle * 57.3).toFixed(1)}°`);
}

// ── 5) 倒扣 + 随机高速自旋：立即钳速并强制回正（24 seeds）──────────────────────
{
  let seed = 20261219;
  const rnd = () => { seed = (Math.imul(seed, 1664525) + 1013904223) >>> 0; return seed / 4294967296; };
  let worstUp = 1, worstRate = 0, badTricks = 0, badFinalRate = 0, tripped = 0;
  const N = 24;
  for (let k = 0; k < N; k++) {
    const { world, vehicle } = makeAirWorld();
    vehicle.reset(new THREE.Vector3(0, 100, 0), 0);
    const axis = new THREE.Vector3(rnd() - 0.5, rnd() - 0.5, rnd() - 0.5).normalize();
    const q = new THREE.Quaternion().setFromAxisAngle(axis, Math.PI - 0.25 + rnd() * 0.5);
    vehicle.body.setRotation({ x: q.x, y: q.y, z: q.z, w: q.w }, true);
    vehicle.body.setAngvel({
      x: (rnd() - 0.5) * 90, y: (rnd() - 0.5) * 90, z: (rnd() - 0.5) * 90,
    }, true);
    let sawTrip = false;
    for (let i = 0; i < Math.round(3 / FIXED_DT); i++) {
      const c = {
        ...neutral, airPitch: rnd() > 0.5 ? 1 : -1, airRoll: rnd() > 0.5 ? 1 : -1,
      };
      vehicle.step(FIXED_DT, c);
      world.step();
      if (vehicle.airRecoveryReason === 'trip') sawTrip = true;
      if (vehicle.trickAngle > 0 || vehicle.airMode === 'trick') badTricks++;
      if (vehicle.airAngularRate > worstRate) worstRate = vehicle.airAngularRate;
    }
    if (sawTrip) tripped++;
    const up = upVec(vehicle), rate = angSpeed(vehicle);
    worstUp = Math.min(worstUp, up.y);
    badFinalRate = Math.max(badFinalRate, rate);
  }
  check('倒扣压力：全部识别为失控飞行', tripped === N, `${tripped}/${N}`);
  check('倒扣压力：全程禁止特技输入', badTricks === 0, `trickFrames=${badTricks}`);
  check('倒扣压力：总角速度始终被钳制', worstRate <= A.maxTotalRate + 0.2,
    `worst=${worstRate.toFixed(3)} ≤ ${A.maxTotalRate + 0.2}`);
  check('倒扣压力：3s 内全部摆正停转', worstUp > 0.985 && badFinalRate < 0.12,
    `worstUpY=${worstUp.toFixed(4)} worstFinalω=${badFinalRate.toFixed(4)}`);
}

// ── 6) 外力注入 100rad/s 角速度：下一物理步被硬钳制 ───────────────────────────
{
  const { world, vehicle } = makeAirWorld();
  vehicle.reset(new THREE.Vector3(0, 100, 0), 0);
  vehicle.step(FIXED_DT, neutral); world.step();
  vehicle.body.setAngvel({ x: 80, y: -70, z: 60 }, true);
  vehicle.step(FIXED_DT, { ...neutral, airPitch: 1 });
  world.step();
  check('异常角速度注入：单步内被钳回总上限', vehicle.airAngularRate <= A.maxTotalRate + 0.12,
    `注入100+ → ${vehicle.airAngularRate.toFixed(3)} rad/s`);
}

// ── 7) 真实落地场景：特技中途进入 recover，四轮摆正着地并清零状态 ───────────────
{
  const { world, vehicle } = makeAirWorld({ gravity: -9.81, flat: true, startY: 18 });
  vehicle.reset(new THREE.Vector3(0, 18, 0), 0);
  vehicle.body.setLinvel({ x: 0, y: 2.0, z: -14 }, true);
  let landUp = 0, landGround = 0, tookOff = false, maxTrick = 0;
  for (let i = 0; i < Math.round(6 / FIXED_DT); i++) {
    const air = !vehicle.grounded && vehicle.airTime > 0.10 && vehicle.airTime < 1.15;
    const c = air ? { ...neutral, airPitch: 1 } : neutral;
    vehicle.step(FIXED_DT, c);
    world.step();
    if (!vehicle.grounded) { tookOff = true; maxTrick = Math.max(maxTrick, vehicle.trickAngle); }
    if (tookOff && vehicle.grounded && landUp === 0) {
      landUp = upVec(vehicle).y; landGround = vehicle.groundedCount;
    }
  }
  check('落地场景：完成空中旋转并触发回正', maxTrick > 2.5 && vehicle.airMode === 'grounded',
    `maxTrick=${(maxTrick * 57.3).toFixed(0)}° finalMode=${vehicle.airMode}`);
  check('落地场景：以正立姿态着地且状态清零', landUp >= 0.88 && landGround >= 3 && vehicle.airTrickCount === 0 && vehicle.trickAngle === 0,
    `landUpY=${landUp.toFixed(3)} wheels=${landGround} trickAngle=${vehicle.trickAngle}`);
}

const failed = results.filter(r => !r.ok);
console.log(`\n空中约束验收：${results.length - failed.length}/${results.length} 项通过`);
if (failed.length) {
  console.log('失败项：', failed.map(f => f.name).join('; '));
  process.exitCode = 1;
}
