// 动态卡住检测单测（纯逻辑，零外部依赖）
// 运行：node tests/stuck_detector.test.mjs
import { StuckDetector, STUCK_TUNING, STUCK_MESSAGES } from '../src/game/StuckDetector.js';

const DT = 1 / 60;
let pass = 0, fail = 0;
const check = (name, ok, detail = '') => {
  if (ok) pass++; else fail++;
  console.log(`${ok ? 'PASS' : 'FAIL'}  ${name}${detail ? '  ' + detail : ''}`);
};
const near = (v, target, tol) => Math.abs(v - target) <= tol;

/**
 * 跑一段场景：drive(t, ctx) 返回该帧采样（可写 ctx 状态）
 * 返回 { hit, hitT, triggers: [{t, reason}] }
 */
function run(det, seconds, sample, { stopOnHit = false } = {}) {
  const triggers = [];
  let hit = null, hitT = null;
  const ctx = { t: 0, x: 0, z: 0, speed: 0, throttle: 0, brake: 0, reverse: false, upY: 1 };
  const n = Math.round(seconds / DT);
  for (let i = 0; i < n; i++) {
    const t = (i + 1) * DT;
    ctx.t = t;
    const s = sample(t, ctx, DT);
    const h = det.update(DT, s);
    if (h) { triggers.push({ t: +t.toFixed(3), reason: h.reason }); if (hitT === null) { hit = h; hitT = t; } if (stopOnHit) break; }
  }
  return { hit, hitT, triggers };
}
const ramp = (cur, raw, dt, rate) => cur + Math.sign(raw - cur) * Math.min(Math.abs(raw - cur), dt * rate);

// ── 0. 默认阈值符合任务约定 ──────────────────────────────────────────────
check('默认阈值：低速 2km/h / 意图 0.3 / 持续 2.6s', STUCK_TUNING.lowSpeedKmh === 2 && STUCK_TUNING.throttleMin === 0.3 && STUCK_TUNING.lowSpeedHold === 2.6);
check('默认阈值：翻覆 upY<0.5 持续 1.5s', STUCK_TUNING.flipUpY === 0.5 && STUCK_TUNING.flipHold === 1.5);
check('默认阈值：无位移 0.6m / 3.0s', STUCK_TUNING.crawlMaxDisp === 0.6 && STUCK_TUNING.crawlHold === 3.0);
check('提示文案齐全', ['flipped', 'throttle_stall', 'no_progress'].every(k => STUCK_MESSAGES[k]?.title && STUCK_MESSAGES[k]?.sub));

// ── 1. 卡在护栏：车速≈0，玩家按住 W（油门从 0 以 4.5/s 爬升，同 Input.sample）──
{
  const d = new StuckDetector();
  const r = run(d, 6, (t, c, dt) => {
    c.throttle = ramp(c.throttle, 1, dt, 4.5);
    return { x: 100, z: 50, speedKmh: 0.4 + 0.3 * Math.sin(t * 37), throttle: c.throttle, brake: 0, reverse: false, upY: 1 };
  }, { stopOnHit: true });
  check('护栏卡住 → 触发 throttle_stall', r.hit?.reason === 'throttle_stall', `t=${r.hitT?.toFixed(3)}s`);
  // 油门 0→0.3 需要 0.3/4.5≈0.067s，+2.6s ≈ 2.67s
  check('护栏卡住 → 触发时刻 ≈ 2.67s（0.07s 油门爬升 + 2.6s 持续）', near(r.hitT, 2.67, 0.06), `${r.hitT?.toFixed(3)}s`);
  check('触发时返回 STUCK 提示文案', r.hit?.title === '卡住了 STUCK' && /自动退出重来/.test(r.hit?.sub || ''));
  check('触发后 stats 计数', d.stats.triggers === 1 && d.stats.byReason.throttle_stall === 1 && d.lastReason === 'throttle_stall');
}

// ── 2. 2.5s 内绝不误触发（例如被撞停后 2 秒内重新起步）────────────────────
{
  const d = new StuckDetector();
  const r = run(d, 2.5, () => ({ x: 0, z: 0, speedKmh: 0, throttle: 1, brake: 0, reverse: false, upY: 1 }));
  check('按住油门静止 2.5s → 不触发（阈值 2.6s）', r.triggers.length === 0);
}

// ── 3. 车轮空转 / 骑在护栏上：速度表 > 2km/h 但车不挪窝 → no_progress ──────
{
  const d = new StuckDetector();
  const r = run(d, 6, (t) => ({ x: 10 + 0.15 * Math.sin(t * 9), z: -20 + 0.1 * Math.cos(t * 7), speedKmh: 4.5, throttle: 1, brake: 0, reverse: false, upY: 1 }), { stopOnHit: true });
  check('车轮空转（4.5km/h 但原地抖动）→ no_progress @ ≈3.0s', r.hit?.reason === 'no_progress' && near(r.hitT, 3.0, 0.06), `reason=${r.hit?.reason} t=${r.hitT?.toFixed(3)}s`);
}

// ── 4. 高速空转（油门到底、速度表 35km/h、位移为 0）→ 仍能检出 ─────────────
{
  const d = new StuckDetector();
  const r = run(d, 5, () => ({ x: 5, z: 5, speedKmh: 35, throttle: 1, brake: 0, reverse: false, upY: 1 }), { stopOnHit: true });
  check('高速空转原地不动 → no_progress @ 3.0s', r.hit?.reason === 'no_progress' && near(r.hitT, 3.0, 0.06), `t=${r.hitT?.toFixed(3)}s`);
}

// ── 5. 真实慢速蠕行（2.5km/h，持续前进）→ 不误判 ───────────────────────────
{
  const d = new StuckDetector();
  const v = 2.5 / 3.6; // m/s
  const r = run(d, 20, (t) => ({ x: 0, z: v * t, speedKmh: 2.5, throttle: 1, brake: 0, reverse: false, upY: 1 }));
  check('2.5km/h 真实蠕行 20s → 不触发', r.triggers.length === 0);
}

// ── 6. 翻覆（车顶着地、无油门）→ flipped @ 1.5s ─────────────────────────────
{
  const d = new StuckDetector();
  const r = run(d, 4, () => ({ x: 3, z: 4, speedKmh: 0.2, throttle: 0, brake: 0, reverse: false, upY: -0.9 }), { stopOnHit: true });
  check('翻覆静止（upY=-0.9）→ flipped @ 1.5s', r.hit?.reason === 'flipped' && near(r.hitT, 1.5, 0.05), `reason=${r.hit?.reason} t=${r.hitT?.toFixed(3)}s`);
  check('翻覆文案', r.hit?.title === '车辆翻覆 FLIPPED');
}
{
  const d = new StuckDetector();
  const r = run(d, 4, () => ({ x: 3, z: 4, speedKmh: 0, throttle: 0, brake: 0, reverse: false, upY: 0.35 }), { stopOnHit: true });
  check('侧躺（upY=0.35）→ flipped', r.hit?.reason === 'flipped' && near(r.hitT, 1.5, 0.05), `t=${r.hitT?.toFixed(3)}s`);
}

// ── 7. 空中后空翻（upY 短暂掉到 0.1，但车速 70km/h）→ 不误判 ─────────────────
{
  const d = new StuckDetector();
  const r = run(d, 6, (t) => {
    const cyc = t % 2.0; // 每 2s 翻一次
    const upY = cyc > 0.5 && cyc < 1.5 ? Math.cos((cyc - 0.5) * Math.PI) : 1; // 0.5~1.5s 间翻到倒立
    return { x: t * 19, z: 0, speedKmh: 70, throttle: 1, brake: 0, reverse: false, upY };
  });
  check('空中后空翻（upY<0.5 持续 1s / 70km/h）→ 不触发', r.triggers.length === 0);
}

// ── 8. 停车不踩油门 / 急刹 / 漂移 / 高速滑行 → 不误判 ────────────────────────
{
  const d = new StuckDetector();
  const r = run(d, 30, () => ({ x: 0, z: 0, speedKmh: 0, throttle: 0, brake: 0, reverse: false, upY: 1 }));
  check('停车 30s 不踩油门 → 不触发', r.triggers.length === 0);
}
{
  const d = new StuckDetector();
  let sp = 90, br = 0;
  const r = run(d, 20, (t, c, dt) => {
    br = ramp(br, 1, dt, 6.0);
    sp = Math.max(0, sp - 9.5 * dt); // 急刹到 0 约 9.5s 后停住并继续踩住刹车（未挂倒挡）
    return { x: 0, z: 0, speedKmh: sp, throttle: 0, brake: br, reverse: false, upY: 1 };
  });
  check('急刹到停 + 继续踩住刹车（D 挡、未倒车）→ 不触发', r.triggers.length === 0);
}
{
  const d = new StuckDetector();
  let sp = 0;
  const r = run(d, 12, (t, c, dt) => {
    c.steerPhase = t;
    sp = t < 6 ? 55 + 8 * Math.sin(t * 3) : Math.max(0, sp - 8 * dt); // 6s 漂移（滑动），然后松油滑行到停
    const thr = t < 6 ? 1 : 0;
    return { x: Math.sin(t) * 8, z: Math.cos(t) * 8 + 10, speedKmh: sp, throttle: thr, brake: 0, reverse: false, upY: 1 };
  });
  check('漂移 6s + 松油滑行到停 → 不触发', r.triggers.length === 0);
}

// ── 9. 倒车被顶住：R 挡 + 踩 S（倒车油门）→ throttle_stall ──────────────────
{
  const d = new StuckDetector();
  const r = run(d, 5, () => ({ x: 0, z: 0, speedKmh: 0.6, throttle: 0, brake: 0.9, reverse: true, upY: 1 }), { stopOnHit: true });
  check('倒车被顶住（reverse + brake 0.9）→ throttle_stall @ 2.6s', r.hit?.reason === 'throttle_stall' && near(r.hitT, 2.6, 0.05), `t=${r.hitT?.toFixed(3)}s`);
}
{
  const d = new StuckDetector();
  const r = run(d, 8, (t) => ({ x: 0, z: -(25 / 3.6) * t, speedKmh: 25, throttle: 0, brake: 1, reverse: true, upY: 1 }));
  check('倒车正常行驶（25km/h）→ 不触发', r.triggers.length === 0);
}

// ── 10. 顿挫抖动不误判：低速 1.4s → 窜到 25km/h 0.4s → 再低速 1.4s ──────────
{
  // 位置按真实速度积分：低速段 ~0.28m/s，窜车段 6.94m/s（0.4s 走 2.78m → 规则3 锚点重设）
  const runPulse = (det, secs, stopOnHit) => {
    let z = 0, speed = 1.0, hit = null, hitT = null;
    const n = Math.round(secs / DT);
    for (let i = 0; i < n; i++) {
      const t = (i + 1) * DT;
      speed = (t > 1.4 && t <= 1.8) ? 25 : 1.0;
      z += (speed / 3.6) * DT;
      const h = det.update(DT, { x: 0, z, speedKmh: speed, throttle: 1, brake: 0, reverse: false, upY: 1 });
      if (h && hitT === null) { hit = h; hitT = t; if (stopOnHit) break; }
    }
    return { hit, hitT };
  };
  const r = runPulse(new StuckDetector(), 3.2, false);
  check('低速 1.4s → 窜 0.4s → 低速 1.4s：计时器 3× 回落，未到 2.6s 不触发', r.hit === null);
  // 窜车 0.4s 把 1.4s 的累计回落 1.2s → 剩 0.2s；再低速 2.4s 即触发（1.8 + 2.4 = 4.2s）
  const r2 = runPulse(new StuckDetector(), 6, true);
  check('…之后持续低速 → 在 ≈4.2s 触发（1.8 + 2.4）', r2.hit?.reason === 'throttle_stall' && near(r2.hitT, 4.2, 0.06), `t=${r2.hitT?.toFixed(3)}s`);
}

// ── 11. 触发后宽限期 + 复位宽限期 ───────────────────────────────────────────
{
  const d = new StuckDetector();
  const stuckSample = () => ({ x: 0, z: 0, speedKmh: 0, throttle: 1, brake: 0, reverse: false, upY: 1 });
  const r = run(d, 10, stuckSample);
  // 第一次触发 ≈2.62s；之后重置 + grace 1.2s 才能再累计 → 2.6+1.2+2.6=6.4s 第二次；第三次要 10.2s（超出 10s）
  const ts = r.triggers.map(x => x.t);
  check('持续卡住 → 周期性触发（≈2.62s / ≈6.43s），不会连环刷屏', ts.length === 2 && near(ts[0], 2.62, 0.05) && near(ts[1], 6.43, 0.06), `triggers=${JSON.stringify(ts)}`);

  // 手动 reset(grace) 之后：宽限期内即使卡住也不触发
  d.reset(d.cfg.graceAfterReset);
  const r2 = run(d, 1.15, stuckSample);
  check('reset(1.2s 宽限) 后 1.15s 内不触发', r2.triggers.length === 0);
  const r3 = run(d, 3.0, stuckSample, { stopOnHit: true });
  // 剩余宽限 0.05s + 2.6s = 2.65s
  check('宽限结束后 2.6s 触发（总 ≈2.65s）', r3.hit?.reason === 'throttle_stall' && near(r3.hitT, 2.65, 0.07), `t=${r3.hitT?.toFixed(3)}s`);
}

// ── 12. 自定义阈值可调 ───────────────────────────────────────────────────────
{
  const d = new StuckDetector({ lowSpeedHold: 1.5, lowSpeedKmh: 3 });
  const r = run(d, 4, () => ({ x: 0, z: 0, speedKmh: 2.5, throttle: 0.5, brake: 0, reverse: false, upY: 1 }), { stopOnHit: true });
  check('自定义阈值 lowSpeedHold=1.5 → 1.5s 触发', r.hit?.reason === 'throttle_stall' && near(r.hitT, 1.5, 0.05), `t=${r.hitT?.toFixed(3)}s`);
}

// ── 13. 自适应 dt（30fps 低帧率同样 2.6s 触发）───────────────────────────────
{
  const d = new StuckDetector();
  const dt = 1 / 30;
  let t = 0, hitAt = null;
  for (let i = 0; i < 200 && hitAt === null; i++) {
    t += dt;
    const h = d.update(dt, { x: 0, z: 0, speedKmh: 0, throttle: 1, brake: 0, reverse: false, upY: 1 });
    if (h) hitAt = t;
  }
  check('30fps 下同样 ≈2.6s 触发', near(hitAt, 2.6, 0.04), `t=${hitAt?.toFixed(3)}s`);
}

// ── 14. 坏输入健壮性 ─────────────────────────────────────────────────────────
{
  const d = new StuckDetector();
  let ok = true;
  try {
    d.update(0, { x: 0, z: 0, speedKmh: 0, throttle: 1 });
    d.update(DT, null);
    d.update(DT, {});
    d.update(DT, { speedKmh: NaN, throttle: NaN, upY: NaN, x: undefined, z: undefined });
    d.update(DT, { speedKmh: 0, throttle: 1, x: 0, z: 0 });
  } catch (e) { ok = false; console.log(e); }
  check('坏输入（dt=0/null/空对象/NaN）不抛异常', ok);
}

console.log(`\n${pass} passed, ${fail} failed`);
process.exit(fail ? 1 : 0);
