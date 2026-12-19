// 油箱续航回归（用户反馈：“油量不足，开一半没油了”）：
//   node tests/fuel_endurance.test.mjs
// 以发动机最耗油工况（峰值扭矩转速）计算全油门油耗与满油续航，
// 保证一箱油能覆盖最长赛道 2 圈以上（按 70km/h 保守均速），且全油门续航 ≥ 5 分钟。
import { VEHICLE } from '../src/core/Config.js';
import { TRACKS } from '../src/world/TrackRegistry.js';

const results = [];
const check = (name, ok, detail = '') => {
  results.push({ name, ok });
  console.log(`${ok ? 'PASS' : 'FAIL'}  ${name}${detail ? '  ' + detail : ''}`);
};
const F = VEHICLE.fuel;
const E = VEHICLE.engine;

// 最耗油工况：峰值扭矩 × 峰值扭矩转速（dyno 实测全油门约 1.08 L/s @ 旧 22× 压缩）
const rpm = E.peakTorqueRpm ?? 6200;
const omega = rpm * 2 * Math.PI / 60;
const mechW = E.maxTorque * omega;
const chemicalW = mechW / F.thermalEfficiency;
const burnLps = chemicalW / F.lowerHeatingValue * F.timeCompression;
const fullThrottleSec = F.tankLiters / burnLps;
const longestTrack = Math.max(...TRACKS.map((t) => t.routeLength));
const conservativeSpeed = 70 / 3.6; // m/s
const rangeAt70 = fullThrottleSec * conservativeSpeed;
const lapsAt70 = rangeAt70 / longestTrack;
const lapsAtRacingPace = F.tankLiters / (burnLps * 110); // 110s/圈、全程全油门的激进估计

check('油箱容量 ≥ 100L（旧 68L → 现 120L）', F.tankLiters >= 100, `${F.tankLiters}L`);
check('最耗油工况全油门油耗 ≤ 0.42 L/s', burnLps <= 0.42, `${burnLps.toFixed(3)} L/s @${rpm}rpm/${E.maxTorque}Nm`);
check('全油门连续续航 ≥ 300 秒（5 分钟）', fullThrottleSec >= 300, `${fullThrottleSec.toFixed(0)}s`);
check('按 70km/h 保守均速满油续航 ≥ 最长赛道 2 圈', lapsAt70 >= 2,
  `${(rangeAt70 / 1000).toFixed(2)}km = ${lapsAt70.toFixed(2)} × ${longestTrack.toFixed(0)}m`);
check('按 110s/圈全程全油门激进估计一箱油 ≥ 2 圈', lapsAtRacingPace >= 2, `${lapsAtRacingPace.toFixed(2)} 圈`);
check('旧设定（68L / 22×）确实无法支撑一圈（回归对照）', (68 / (burnLps * 22 / F.timeCompression)) < 70,
  `旧全油门续航 ${(68 / (burnLps * 22 / F.timeCompression)).toFixed(0)}s`);

const passed = results.filter((r) => r.ok).length;
console.log(`\n油箱续航验收：${passed}/${results.length} 通过`);
if (passed !== results.length) process.exit(1);
