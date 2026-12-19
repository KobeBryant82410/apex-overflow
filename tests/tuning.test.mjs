// 车辆动力调校验收：
//   node tests/tuning.test.mjs
// 覆盖：默认最佳调校、范围归一化、预设匹配、本地存档、热更新、氮气双通道与 120Hz 台架实测。
import * as RAPIER from '@dimforge/rapier3d-compat/rapier.es.js';
import * as THREE from 'three';
import { Vehicle } from '../src/physics/Vehicle.js';
import { FIXED_DT, VEHICLE } from '../src/core/Config.js';
import {
  TUNE_FIELDS, TUNE_PRESETS, TUNE_STORAGE_KEY, BEST_TUNE,
  clampTune, loadTune, saveTune, applyTune, matchPreset, estimateTune,
  formatTuneValue, getPreset,
} from '../src/game/Tuning.js';

await RAPIER.init();

const results = [];
const check = (name, ok, detail = '') => {
  results.push({ name, ok });
  console.log(`${ok ? 'PASS' : 'FAIL'}  ${name}${detail ? '  ' + detail : ''}`);
};
const near = (a, b, eps = 1e-6) => Math.abs(a - b) <= eps;
const clone = (obj) => JSON.parse(JSON.stringify(obj));

function memoryStorage(initial = {}) {
  const store = new Map(Object.entries(initial));
  return {
    getItem: (key) => (store.has(key) ? store.get(key) : null),
    setItem: (key, value) => { store.set(key, String(value)); },
    removeItem: (key) => { store.delete(key); },
    dump: () => Object.fromEntries(store),
  };
}

const neutral = { throttle: 0, brake: 0, steer: 0, airPitch: 0, airRoll: 0, handbrake: false };
const start = new THREE.Vector3(0, 1.35, 0);

function makeRig(mu = 1.0) {
  const world = new RAPIER.World({ x: 0, y: -9.81, z: 0 });
  world.timestep = FIXED_DT;
  world.createCollider(
    RAPIER.ColliderDesc.cuboid(5000, 0.5, 5000).setTranslation(0, -0.5, 0).setFriction(1.0),
  );
  const terrain = {
    startPosition: () => start.clone(),
    surfaceAt: () => ({ type: 'dry', mu, viscous: 0, quadratic: 0 }),
    heightOnMesh: () => 0,
    routeDistance: () => 0,
  };
  const vehicle = new Vehicle(RAPIER, world, terrain, { emit() {} });
  vehicle.reset(start, 0);
  return { world, vehicle };
}

function runBench({ seconds = 25, mu = 1.0, boost = false, steer = 0 } = {}) {
  const { world, vehicle } = makeRig(mu);
  let t100 = null, t200 = null, top = 0, airborneSteps = 0, worstUpY = 1;
  let boostT100 = null;
  const steps = Math.round(seconds / FIXED_DT);
  for (let i = 0; i < steps; i++) {
    const t = i * FIXED_DT;
    // 氮气：2.2s 时触发并持续 3s（与 Abilities 的 boostDuration 对齐）。
    vehicle.boost = boost && t >= 2.2 && t < 5.2
      ? { active: true, envelope: 1, extraTorque: BEST_TUNE.boostWheelTorque, extraThrust: BEST_TUNE.boostJet }
      : null;
    vehicle.step(FIXED_DT, { ...neutral, throttle: 1, steer });
    world.step();
    const elapsed = (i + 1) * FIXED_DT;
    const kmh = vehicle.speedKmh;
    top = Math.max(top, kmh);
    if (t100 === null && kmh >= 100) t100 = elapsed;
    if (t200 === null && kmh >= 200) t200 = elapsed;
    if (boost && boostT100 === null && t >= 2.2 && kmh >= 100) boostT100 = elapsed;
    const up = new THREE.Vector3(0, 1, 0).applyQuaternion(vehicle.quaternion);
    worstUpY = Math.min(worstUpY, up.y);
    if (elapsed > 0.1 && vehicle.groundedCount < 3) airborneSteps++;
  }
  const tiltDeg = Math.acos(Math.max(-1, Math.min(1, worstUpY))) * 180 / Math.PI;
  return {
    vehicle, t100, t200, top, airborneSteps, tiltDeg, boostT100,
    endSpeed: vehicle.speedKmh, gear: vehicle.gear + 1,
  };
}

// ── 1) 默认最佳调校与参数表 ────────────────────────────────────────────────
{
  check('默认最佳调校：1000 N·m / 4.80 / TCS 0.26 / 转向 15',
    BEST_TUNE.maxTorque === 1000 && BEST_TUNE.finalDrive === 4.8
      && BEST_TUNE.tcSlip === 0.26 && BEST_TUNE.steerRate === 15,
    `${BEST_TUNE.maxTorque} N·m · ${BEST_TUNE.finalDrive} · ${BEST_TUNE.tcSlip} · ${BEST_TUNE.steerRate}`);
  check('默认最佳调校：氮气 2200 N·m / 4800 N',
    BEST_TUNE.boostWheelTorque === 2200 && BEST_TUNE.boostJet === 4800,
    `${BEST_TUNE.boostWheelTorque} N·m / ${BEST_TUNE.boostJet} N`);
  check('可调参数覆盖 6 项动力 / 操控参数',
    TUNE_FIELDS.length === 6
      && ['maxTorque', 'finalDrive', 'tcSlip', 'steerRate', 'boostWheelTorque', 'boostJet']
        .every((key) => TUNE_FIELDS.some((field) => field.key === key)),
    TUNE_FIELDS.map((field) => field.key).join(', '));
  check('至少提供 5 套预设且 id 唯一',
    TUNE_PRESETS.length >= 5 && new Set(TUNE_PRESETS.map((p) => p.id)).size === TUNE_PRESETS.length,
    `${TUNE_PRESETS.length} 套：${TUNE_PRESETS.map((p) => p.name).join(' / ')}`);
  check('每个预设都可通过 matchPreset 完整还原',
    TUNE_PRESETS.every((preset) => matchPreset(preset)?.id === preset.id && near(clampTune(preset).maxTorque, preset.maxTorque)));
  const metrics = estimateTune(BEST_TUNE);
  check('台架估算输出有限且与最佳调校一致',
    Number.isFinite(metrics.peakWheelTorque) && metrics.peakWheelTorque > 10000
      && metrics.peakPowerKw > 500 && metrics.gearTopSpeed > 250
      && metrics.preset === BEST_TUNE.id,
    `轮端 ${(metrics.peakWheelTorque / 1000).toFixed(1)} kN·m · ${Math.round(metrics.peakPowerKw)} kW · ${Math.round(metrics.gearTopSpeed)} km/h`);
}

// ── 2) 边界归一化 / 异常输入 / 步长吸附 ─────────────────────────────────────
{
  const low = clampTune({ maxTorque: -50, finalDrive: 1, tcSlip: 0, steerRate: 0, boostWheelTorque: 0, boostJet: -1 });
  check('越界低值被夹到各参数下限',
    low.maxTorque === 640 && low.finalDrive === 3.9 && low.tcSlip === 0.16
      && low.steerRate === 9 && low.boostWheelTorque === 1200 && low.boostJet === 3000,
    JSON.stringify(low));
  const high = clampTune({ maxTorque: 99999, finalDrive: 99, tcSlip: 9, steerRate: 99, boostWheelTorque: 99999, boostJet: 99999 });
  check('越界高值被夹到各参数上限',
    high.maxTorque === 1080 && high.finalDrive === 5.2 && high.tcSlip === 0.55
      && high.steerRate === 20 && high.boostWheelTorque === 2600 && high.boostJet === 6000,
    JSON.stringify(high));
  const snapped = clampTune({ maxTorque: 1004, finalDrive: 4.83, tcSlip: 0.264, steerRate: 15.26, boostWheelTorque: 2230, boostJet: 4777 });
  check('参数按 UI 步长吸附',
    snapped.maxTorque === 1000 && snapped.finalDrive === 4.85 && snapped.tcSlip === 0.26
      && snapped.steerRate === 15.5 && snapped.boostWheelTorque === 2250 && snapped.boostJet === 4800,
    JSON.stringify(snapped));
  const broken = clampTune({ maxTorque: 'abc', finalDrive: null, tcSlip: undefined, steerRate: NaN, boostWheelTorque: Infinity });
  check('缺失或非法字段回退到最佳调校',
    Object.keys(clampTune(BEST_TUNE)).every((key) => near(broken[key], BEST_TUNE[key])),
    JSON.stringify(broken));
  check('数值格式化包含单位',
    formatTuneValue('maxTorque', 1000) === '1000 N·m'
      && formatTuneValue('finalDrive', 4.8) === '4.80×'
      && formatTuneValue('tcSlip', 0.26) === '0.26'
      && formatTuneValue('steerRate', 15) === '15.0 rad/s');
  check('matchPreset：自定义参数不误匹配预设', matchPreset({ ...BEST_TUNE, maxTorque: 1010 }) === null);
  check('getPreset：未知 id 返回 null', getPreset('not-a-preset') === null && getPreset('drift')?.id === 'drift');
}

// ── 3) 本地存档：缺失 / 损坏 / 往返 / 不可用存储 ─────────────────────────────
{
  const empty = memoryStorage();
  const dflt = loadTune(empty);
  check('首次进入（无存档）加载默认最佳调校', dflt.preset === BEST_TUNE.id && dflt.maxTorque === 1000, `preset=${dflt.preset}`);
  const corrupt = memoryStorage({ [TUNE_STORAGE_KEY]: '{not-json' });
  const fallback = loadTune(corrupt);
  check('损坏存档回退到最佳调校', fallback.preset === BEST_TUNE.id && fallback.maxTorque === 1000);
  const store = memoryStorage();
  const custom = { maxTorque: 1040, finalDrive: 4.7, tcSlip: 0.24, steerRate: 16.5, boostWheelTorque: 2400, boostJet: 5400 };
  saveTune(custom, store);
  const savedRaw = JSON.parse(store.getItem(TUNE_STORAGE_KEY));
  const loaded = loadTune(store);
  check('自定义调校可写入并原样读回',
    savedRaw.preset === 'custom' && loaded.preset === 'custom' && near(loaded.maxTorque, 1040) && near(loaded.finalDrive, 4.7),
    `saved preset=${savedRaw.preset}`);
  saveTune({ ...BEST_TUNE, maxTorque: 99999 }, store);
  const afterSave = loadTune(store);
  check('写入时越界值已归一化且匹配最佳预设',
    afterSave.maxTorque === 1080 && afterSave.preset === 'custom');
  const denied = { getItem() { throw new Error('denied'); }, setItem() { throw new Error('denied'); } };
  let ok = true;
  try { saveTune(BEST_TUNE, denied); loadTune(denied); } catch { ok = false; }
  check('存储被禁用时不抛出异常', ok);
}

// ── 4) 运行时热更新：写入 VEHICLE / 氮气配置，无需重建车辆 ───────────────────
{
  const stock = getPreset('stock');
  applyTune(stock);
  check('applyTune(stock) 恢复 880 N·m / 4.50 基线',
    VEHICLE.engine.maxTorque === 880 && VEHICLE.engine.finalDrive === 4.5
      && VEHICLE.engine.tcSlip === 0.3 && VEHICLE.steerRate === 14);
  const abilities = { cfg: { thrust: { wheelTorque: 1800, jet: 4200 } } };
  let hookArg = null;
  const fakeVehicle = { applyTune(t) { hookArg = t; } };
  const applied = applyTune(BEST_TUNE, { vehicle: fakeVehicle, abilities });
  check('applyTune(BEST) 热更新发动机、转向、氮气并触发车辆钩子',
    VEHICLE.engine.maxTorque === 1000 && VEHICLE.engine.finalDrive === 4.8
      && VEHICLE.engine.tcSlip === 0.26 && VEHICLE.steerRate === 15
      && abilities.cfg.thrust.wheelTorque === 2200 && abilities.cfg.thrust.jet === 4800
      && hookArg?.maxTorque === 1000 && applied.maxTorque === 1000);
  const rejected = applyTune({ ...BEST_TUNE, maxTorque: 5000 }, { abilities: { cfg: { thrust: {} } } });
  check('热更新同样遵守上限（1080 N·m）', rejected.maxTorque === 1080 && VEHICLE.engine.maxTorque === 1080);
  applyTune(BEST_TUNE, { abilities });
}

// ── 5) 120Hz 台架：默认最佳调校干地实测 ─────────────────────────────────────
{
  const r = runBench({ seconds: 25, mu: 1.0 });
  check('默认最佳调校：0-100 km/h 进入 3 秒内（2.80~3.20s）',
    r.t100 !== null && r.t100 >= 2.8 && r.t100 <= 3.2, `${r.t100?.toFixed(2)}s`);
  check('默认最佳调校：0-200 km/h 约 7.2s（6.85~7.55s）',
    r.t200 !== null && r.t200 >= 6.85 && r.t200 <= 7.55, `${r.t200?.toFixed(2)}s`);
  check('默认最佳调校：25s 极速 >295 km/h（原厂约 273）',
    r.top > 295, `${r.top.toFixed(1)} km/h · 终速 ${r.endSpeed.toFixed(1)} km/h · ${r.gear} 挡`);
  check('默认最佳调校：全油门直线不弹射、不掀翻（倾角 <3°）',
    r.tiltDeg < 3 && r.airborneSteps === 0, `最大倾角 ${r.tiltDeg.toFixed(2)}° · 离地 ${r.airborneSteps} 步`);
}

// ── 6) 氮气双通道：默认调校下氮气确实更快，且不破坏稳定性 ───────────────────
{
  const base = runBench({ seconds: 6, mu: 1.0 });
  const boosted = runBench({ seconds: 6, mu: 1.0, boost: true });
  check('氮气 3s 叠加：末速与提速均高于无氮气',
    boosted.endSpeed > base.endSpeed + 8 && boosted.t200 !== null
      && (base.t200 === null || boosted.t200 < base.t200),
    `6s 末速 ${base.endSpeed.toFixed(1)} → ${boosted.endSpeed.toFixed(1)} km/h；0-200 ${base.t200?.toFixed(2) ?? '>6'}s → ${boosted.t200?.toFixed(2)}s`);
  check('氮气期间保持贴地稳定（倾角 <3°）', boosted.tiltDeg < 3, `${boosted.tiltDeg.toFixed(2)}°`);
}

// ── 7) 不同路面：低附着（湿滑 μ=0.55）仍可驾驶、不失控 ───────────────────────
{
  const wet = runBench({ seconds: 12, mu: 0.55 });
  check('湿滑低附着 μ=0.55：TCS 0.26 下仍可加速且车身稳定（倾角 <4°）',
    wet.top > 160 && wet.tiltDeg < 4 && wet.airborneSteps === 0,
    `${wet.top.toFixed(1)} km/h · 0-100 ${wet.t100?.toFixed(2)}s · ${wet.tiltDeg.toFixed(2)}°`);
}

const failed = results.filter((r) => !r.ok);
console.log(`\n调校验收：${results.length - failed.length}/${results.length} 通过`);
if (failed.length) {
  console.error('未通过项：\n' + failed.map((r) => `  - ${r.name}`).join('\n'));
  process.exit(1);
}
