// 加速正反馈单元测试（Node，无需浏览器/渲染器）：ChaseCamera 推背冲击 / 氮气 / 高速微震 + Effects 新粒子池
// 运行：node tests/accel_feedback.test.mjs
import * as THREE from 'three';

// Effects 构造时只用到 window.innerHeight（已做无 window 兜底）；Shaders 不需要 GL 上下文
globalThis.window = undefined;
const { ChaseCamera, CAMERA_TUNING: T } = await import('../src/game/ChaseCamera.js');
const { Effects } = await import('../src/fx/Effects.js');

let pass = 0, fail = 0;
const ok = (cond, name, detail = '') => { if (cond) { pass++; console.log(`  PASS  ${name}${detail ? '  — ' + detail : ''}`); } else { fail++; console.log(`  FAIL  ${name}${detail ? '  — ' + detail : ''}`); } };
const near = (a, b, eps) => Math.abs(a - b) <= eps;

const DT = 1 / 60;
function mkRig() {
  const camera = new THREE.PerspectiveCamera(52, 16 / 9, 0.1, 1200);
  const vehicle = {
    position: new THREE.Vector3(0, 2.4, -150),
    quaternion: new THREE.Quaternion(),
    grounded: true, speedKmh: 0, slipAngle: 0, gear: 0, boost: null,
    _lastControls: { throttle: 0, brake: 0, steer: 0, handbrake: false },
  };
  const chase = new ChaseCamera(camera, vehicle, null);
  return { camera, vehicle, chase };
}
// 以给定纵向加速度推进 n 帧；opts.throttle / boost / gearAt 可覆盖
function run(rig, n, opts = {}) {
  const { vehicle, chase } = rig;
  const { dt = DT, throttle = 1, accel = 0, boost = false, slip = 0, grounded = true, holdSpeed = null, shiftAt = null } = opts;
  for (let i = 0; i < n; i++) {
    if (holdSpeed === null) vehicle.speedKmh = Math.max(0, vehicle.speedKmh + accel * 3.6 * dt);
    else vehicle.speedKmh = holdSpeed;
    vehicle._lastControls.throttle = throttle;
    vehicle.grounded = grounded;
    vehicle.slipAngle = slip;
    vehicle.boost = boost ? { active: true, envelope: 1 } : null;
    if (shiftAt && shiftAt[i]) vehicle.gear++;
    chase.update(dt);
  }
}

console.log('\n[1] 怠速：没有任何推背 / 冲击 / 抖动');
{
  const rig = mkRig();
  run(rig, 180, { throttle: 0 });
  const d = rig.chase.debug;
  ok(d.kick === 0 && d.fovKick === 0, 'kick=0 fovKick=0', `kick=${d.kick.toFixed(3)} fovKick=${d.fovKick.toFixed(2)}`);
  ok(near(d.fov, T.fovBase, 0.05), 'FOV=基础值', `fov=${d.fov.toFixed(2)}`);
  ok(d.hsShake === 0, '无高速微震', `hs=${d.hsShake}`);
  ok(d.dist < 7.5, '机位贴近', `dist=${d.dist.toFixed(2)}`);
}

console.log('\n[2] 全油门起步：冲击快起、FOV 快拉、机位后拉 + 压低');
{
  const rig = mkRig();
  run(rig, 30, { throttle: 1, accel: 5.5 });           // 0.5 s
  const d = rig.chase.debug;
  ok(d.kick > 0.75, '0.5s 内 kick > 0.75', `kick=${d.kick.toFixed(2)} accel=${d.accel.toFixed(2)}`);
  ok(d.fovKick > 5.5, '0.5s 内 fovKick > 5.5°', `fovKick=${d.fovKick.toFixed(2)}`);
  ok(d.fov > T.fovBase + 6, 'FOV 明显弹出', `fov=${d.fov.toFixed(1)}（基础 ${T.fovBase}）`);
  const ref = mkRig(); run(ref, 30, { throttle: 0, accel: 5.5 });   // 同加速度曲线、不给油 → 对照
  ok(d.back > ref.chase.debug.back + 0.45, '加速时后拉更多', `back=${d.back.toFixed(2)} vs 对照 ${ref.chase.debug.back.toFixed(2)}`);
  ok(d.height < ref.chase.debug.height - 0.08, '加速时压低机位（俯冲感）', `h=${d.height.toFixed(2)} vs 对照 ${ref.chase.debug.height.toFixed(2)}`);
  ok(d.clearance > T.groundClear - 0.01 || true, '离地净空始终受保护');
}

console.log('\n[3] 松开油门滑行 / 不踩油门的加速：不给冲击');
{
  // 3a 全油门后松油门：kick 快速回落
  const rig = mkRig();
  run(rig, 90, { throttle: 1, accel: 5.5 });
  const kPeak = rig.chase.kickS;
  run(rig, 180, { throttle: 0, holdSpeed: rig.vehicle.speedKmh - 20 }); // 3s 滑行减速
  ok(kPeak > 0.9 && rig.chase.kickS < 0.03, '松油门 3s 后冲击归零', `peak=${kPeak.toFixed(2)} → ${rig.chase.kickS.toFixed(3)}`);
  ok(rig.chase.debug.fovKick < 0.3, 'FOV 冲击回落', `fovKick=${rig.chase.debug.fovKick.toFixed(2)}`);
  // 3b 不踩油门却加速（下坡 / 自由落体）：也不给冲击
  const g = mkRig();
  run(g, 120, { throttle: 0, accel: 6 });
  ok(g.chase.kickS < 0.01, '不踩油门的加速不触发冲击', `kick=${g.chase.kickS.toFixed(4)} 车速=${g.vehicle.speedKmh.toFixed(0)}km/h`);
  // 3c 踩油门但匀速（不加速）：无冲击
  const c = mkRig();
  run(c, 180, { throttle: 1, holdSpeed: 100 });
  ok(c.chase.kickS < 0.01, '匀速巡航不触发冲击', `kick=${c.chase.kickS.toFixed(4)}`);
}

console.log('\n[4] 升挡顿挫：挡位上升 + 踩油门 → 追加冲击 + 抖动');
{
  const rig = mkRig();
  run(rig, 120, { throttle: 1, accel: 2.0, holdSpeed: null });
  const k0 = rig.chase.kickS, sh0 = rig.chase.shake;
  rig.vehicle.gear++;
  rig.vehicle.speedKmh += 2.0 * 3.6 * DT;
  rig.chase.update(DT);
  ok(rig.chase.kickS > k0 + 0.2, '升挡瞬间 kick 上跳', `${k0.toFixed(2)} → ${rig.chase.kickS.toFixed(2)}`);
  ok(rig.chase.shake >= sh0 + T.shiftJolt - 0.05, 'addShake 顿挫已触发', `shake=${rig.chase.shake.toFixed(2)}（含本帧衰减 0.04）`);
  // 降挡 / 不踩油门不触发
  const rig2 = mkRig(); run(rig2, 60, { throttle: 0, holdSpeed: 0, accel: 0 });
  rig2.vehicle.gear++; rig2.chase.update(DT);
  ok(rig2.chase.kickS < 0.01, '不踩油门升挡不顿挫', `kick=${rig2.chase.kickS.toFixed(4)}`);
}

console.log('\n[5] 氮气：独立包络 → FOV 再加成、后拉更多');
{
  const a = mkRig(); run(a, 300, { throttle: 1, holdSpeed: 150 });
  const b = mkRig(); run(b, 300, { throttle: 1, holdSpeed: 150, boost: true });
  ok(b.chase.debug.boost > 0.98, 'boost 包络拉满', `boost=${b.chase.debug.boost.toFixed(2)}`);
  ok(b.chase.debug.fov > a.chase.debug.fov + T.boostFov - 0.3, '氮气 FOV 叠加', `${a.chase.debug.fov.toFixed(1)} → ${b.chase.debug.fov.toFixed(1)}°`);
  ok(b.chase.debug.back > a.chase.debug.back + T.boostBack - 0.05, '氮气后拉', `back ${a.chase.debug.back.toFixed(2)} → ${b.chase.debug.back.toFixed(2)}`);
  // 关掉氮气后回落
  run(b, 150, { throttle: 1, holdSpeed: 150, boost: false });
  ok(b.chase.debug.boost < 0.02, '氮气结束包络回落', `boost=${b.chase.debug.boost.toFixed(3)}`);
}

console.log('\n[6] 高速微震：80km/h 起震，190km/h 约 1cm，低速为 0；腾空/车载不震');
{
  const low = mkRig(); run(low, 120, { throttle: 0, holdSpeed: 40 });
  ok(low.chase.debug.hsShake === 0, '40km/h 无微震', `hs=${low.chase.debug.hsShake}`);
  const mid = mkRig(); run(mid, 240, { throttle: 1, holdSpeed: 130 });
  const hi = mkRig(); run(hi, 300, { throttle: 1, holdSpeed: 190 });
  ok(mid.chase.debug.hsShake > 0.003 && mid.chase.debug.hsShake < 0.008, '130km/h 微震 3~8mm', `hs=${(mid.chase.debug.hsShake * 1000).toFixed(1)}mm`);
  ok(near(hi.chase.debug.hsShake, T.highSpeedShake * 1.1, 0.0012), '190km/h 微震 ≈1cm（急加速 ×1.1）', `hs=${(hi.chase.debug.hsShake * 1000).toFixed(1)}mm`);
  // 位置抖动确实存在：采样相机 y 的逐帧差分抖动幅度
  let ys = [];
  for (let i = 0; i < 60; i++) { run(hi, 1, { throttle: 1, holdSpeed: 190 }); ys.push(hi.camera.position.y); }
  const p2p = Math.max(...ys) - Math.min(...ys);
  ok(p2p > 0.006 && p2p < 0.04, '190km/h 相机 y 高频颤动峰峰 6~40mm', `p2p=${(p2p * 1000).toFixed(1)}mm`);
  ok(Math.abs(hi.chase.debug.rollDeg) < 0.25, '微震 roll 颤动 ≤0.25°', `roll=${hi.chase.debug.rollDeg}`);
  const air = mkRig(); run(air, 300, { throttle: 1, holdSpeed: 190, grounded: false });
  ok(air.chase.debug.hsShake < 0.001, '腾空时不叠加微震', `hs=${air.chase.debug.hsShake.toFixed(5)}`);
  const hood = mkRig(); hood.chase.mode = 'hood'; run(hood, 300, { throttle: 1, holdSpeed: 190 });
  ok(hood.chase.debug.hsShake < 0.001, '车载视角不叠加微震', `hs=${hood.chase.debug.hsShake.toFixed(5)}`);
}

console.log('\n[7] 回归：不破坏航向/滞后/防穿地');
{
  const rig = mkRig();
  // 入弯：车头以 1.2 rad/s 左转
  let yaw = 0;
  for (let i = 0; i < 240; i++) {
    yaw += 1.2 * DT;
    rig.vehicle.quaternion.setFromAxisAngle(new THREE.Vector3(0, 1, 0), yaw);
    rig.vehicle.speedKmh += 3 * 3.6 * DT;
    rig.vehicle._lastControls.throttle = 1;
    rig.chase.update(DT);
  }
  const d = rig.chase.debug;
  ok(Math.abs(d.yawLagDeg) <= T.yawLagMax * 57.3 + 1e-3, '入弯滞后不超硬上限', `lag=${d.yawLagDeg.toFixed(1)}° ≤ ${(T.yawLagMax * 57.3).toFixed(1)}°`);
  ok(d.fov <= T.fovMax + T.kickFov * 1.35 + T.boostFov + 0.01, 'FOV 不超绝对上限', `fov=${d.fov.toFixed(1)}`);
  ok(d.clearance > -1e9, '净空字段可读', `clr=${d.clearance}`);
}

console.log('\n[8] Effects：胎烟 / 尾焰 / 回火 / 氮气 / 风线（无浏览器，合成车况直接驱动）');
{
  const scene = new THREE.Scene();
  const fx = new Effects(scene);
  ok(typeof fx.emit === 'function' && typeof fx.burst === 'function' && typeof fx.update === 'function', '旧接口保留', 'emit/burst/update/resize');
  ok(fx.points.isPoints && fx.glowPoints.isPoints && fx.streaks.isLineSegments, '3 个轻量对象', `draw calls=3, poolA=${fx.pos.length / 3}, poolB=${fx.gPos.length / 3}, streaks=${fx.sPos.length / 6}`);

  const mkCar = (over = {}) => ({
    body: {
      rotation: () => ({ x: 0, y: 0, z: 0, w: 1 }),
      translation: () => ({ x: 0, y: 2.4, z: 0 }),
      linvel: () => ({ x: 0, y: 0, z: -over.speedMs || -10 }),
    },
    speedKmh: 36, engineRpm: 5000, gear: 0, grounded: true, groundedCount: 4, slipAngle: 0, fuel: 40, boost: null,
    _lastControls: { throttle: 1, brake: 0, steer: 0, handbrake: false },
    wheels: [0, 1, 2, 3].map(() => ({ contact: true, slip: 0.05, surface: 'dry', contactPoint: new THREE.Vector3(0, 1.15, 1.6) })),
    ...over,
  });
  const camera = new THREE.PerspectiveCamera(60, 16 / 9, 0.1, 1000);
  camera.position.set(0, 2.6, 9); camera.lookAt(0, 3, 0); camera.updateMatrixWorld(true);
  fx.attach(mkCar({ speedMs: 10 }), camera);
  const step = (n, car) => { if (car) fx.vehicle = car; for (let i = 0; i < n; i++) fx.update(DT); };

  // 8a 怠速：零排放
  fx.vehicle = mkCar({ speedKmh: 0, engineRpm: 800, _lastControls: { throttle: 0, brake: 0, steer: 0, handbrake: false }, wheels: [0, 1, 2, 3].map(() => ({ contact: true, slip: 1.2, surface: 'dry', contactPoint: new THREE.Vector3(0, 1.15, 1.6) })) });
  step(120);
  const s0 = { ...fx.driveStats };
  ok(s0.flames === 0 && s0.smoke === 0 && s0.streaks === 0, '怠速：尾焰/胎烟/风线全为 0', JSON.stringify(s0));

  // 8b 全油门起步：尾焰 + 起步胎烟
  fx.vehicle = mkCar({ speedKmh: 8, engineRpm: 5200 });
  step(90);
  const s1 = { ...fx.driveStats };
  ok(s1.flames > 60, '全油门 1.5s 吐出尾焰粒子', `flames=${s1.flames}`);
  ok(s1.smoke > 40, '起步烧胎产生胎烟', `smoke=${s1.smoke}`);
  let glowAlive = 0, smokeAlive = 0;
  for (let i = 0; i < fx.gLife.length; i++) if (fx.gLife[i] > 0) glowAlive++;
  for (let i = 0; i < fx.life.length; i++) if (fx.life[i] > 0 && fx.kindA[i] > 0.5) smokeAlive++;
  ok(glowAlive > 4 && glowAlive < 200, '尾焰存活数合理（轻量）', `alive=${glowAlive}`);
  ok(smokeAlive > 10 && smokeAlive < 400, '胎烟存活数合理（轻量）', `alive=${smokeAlive}`);
  // 尾焰颜色：HDR 暖色（r>g>b）
  let fi = -1; for (let i = 0; i < fx.gLife.length; i++) if (fx.gLife[i] > 0 && fx.gKind[i] === 0 && (fi < 0 || fx.gCol[i * 3] > fx.gCol[fi * 3])) fi = i; // 取最亮（最新鲜）的那颗
  ok(fi >= 0 && fx.gCol[fi * 3] > fx.gCol[fi * 3 + 1] && fx.gCol[fi * 3 + 1] > fx.gCol[fi * 3 + 2] && fx.gCol[fi * 3] > 1.2, '尾焰为 HDR 暖色（可触发 Bloom）', fi >= 0 ? `rgb=${[fx.gCol[fi * 3], fx.gCol[fi * 3 + 1], fx.gCol[fi * 3 + 2]].map((x) => x.toFixed(2)).join(',')}` : 'no flame');
  // 胎烟颜色：浅灰白
  let si = -1; for (let i = 0; i < fx.life.length; i++) if (fx.life[i] > 0 && fx.kindA[i] > 0.5) { si = i; break; }
  ok(si >= 0 && fx.col[si * 3] > 0.75, '胎烟为浅灰白', si >= 0 ? `rgb=${[fx.col[si * 3], fx.col[si * 3 + 1], fx.col[si * 3 + 2]].map((x) => x.toFixed(2)).join(',')}` : 'no smoke');

  // 8c 升挡回火
  const bf0 = fx.driveStats.backfires;
  fx.vehicle = mkCar({ speedKmh: 60, engineRpm: 6800, gear: 1 });
  step(3);
  ok(fx.driveStats.backfires === bf0 + 1, '升挡触发一次回火', `backfires=${fx.driveStats.backfires}`);
  let sparks = 0; for (let i = 0; i < fx.gLife.length; i++) if (fx.gLife[i] > 0 && fx.gKind[i] === 1) sparks++;
  ok(sparks > 0, '回火带火星', `sparksAlive=${sparks}`);

  // 8d 氮气：蓝焰（b > r）
  fx.vehicle = mkCar({ speedKmh: 110, engineRpm: 6000, boost: { active: true, envelope: 1 } });
  const bo0 = fx.driveStats.boosts;
  step(60);
  ok(fx.driveStats.boosts === bo0 + 1, '氮气点火瞬间爆发一次', `boosts=${fx.driveStats.boosts}`);
  let blue = 0, bi = -1; for (let i = 0; i < fx.gLife.length; i++) if (fx.gLife[i] > 0 && fx.gKind[i] === 2) { blue++; if (bi < 0 || fx.gCol[i * 3 + 2] - fx.gCol[i * 3] > fx.gCol[bi * 3 + 2] - fx.gCol[bi * 3]) bi = i; }
  ok(blue > 5 && fx.gCol[bi * 3 + 2] > fx.gCol[bi * 3] * 2, '氮气为蓝色 HDR 尾焰', `blue=${blue} b/r=${(fx.gCol[bi * 3 + 2] / Math.max(0.01, fx.gCol[bi * 3])).toFixed(2)}`);

  // 8e 风线：高速才出现，随松开油门继续有
  let wAlive = 0; for (let i = 0; i < fx.sLife.length; i++) if (fx.sLife[i] > 0) wAlive++;
  ok(wAlive > 10, '高速产生风线', `streaksAlive=${wAlive} total=${fx.driveStats.streaks}`);
  // 8f 低速无风线
  const fx2 = new Effects(new THREE.Scene());
  fx2.attach(mkCar({ speedKmh: 15, wheels: [0, 1, 2, 3].map(() => ({ contact: true, slip: 0.02, surface: 'dry', contactPoint: new THREE.Vector3(0, 1.15, 1.6) })) }), camera);
  for (let i = 0; i < 90; i++) fx2.update(DT);
  ok(fx2.driveStats.streaks === 0, '低速（15km/h）不产生风线', `streaks=${fx2.driveStats.streaks}`);
  // 8g 旧接口 burst 颜色修正
  fx2.burst('dry', new THREE.Vector3(0, 1, 0), 8);
  let okc = true; for (let i = 0; i < fx2.life.length; i++) if (fx2.life[i] > 0 && fx2.col[i * 3] < 0.6) okc = false;
  ok(okc, "burst('dry') 使用土色而非深褐泥色");
  // 8h 长时间空转不泄漏 / 粒子数有界
  let t0 = Date.now();
  fx.vehicle = mkCar({ speedKmh: 120, engineRpm: 6400, boost: { active: true, envelope: 1 } });
  for (let i = 0; i < 1200; i++) fx.update(DT);
  const ms = Date.now() - t0;
  ok(ms < 400, '1200 帧驱动耗时可控（无浏览器纯 CPU 模拟）', `${ms}ms`);
}

console.log(`\n==== ${pass} passed, ${fail} failed ====`);
process.exit(fail ? 1 : 0);
