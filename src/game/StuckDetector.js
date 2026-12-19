// ============================================================================
// StuckDetector.js — 动态"卡住"检测（纯逻辑、零依赖，可在 Node 里直接单测）
// ----------------------------------------------------------------------------
// 背景：车被护栏/岩壁/坡坎卡住时，车往往仍在赛道内（Scoring.offTrackTime 不涨），
//       车身也未必翻覆 —— 旧的「出界 3.5s 才复位」救不了这种情况。玩家踩着油门
//       却走不动，只能干等。本模块每帧吃一份车辆采样，连续满足下列任一条件即判「卡住」：
//
//   1) throttle_stall —— 有驱动意图（油门；倒挡时为刹车键）但车速 < lowSpeedKmh，
//                        连续持续 lowSpeedHold 秒（默认 2.6s）→ 「踩油门却不走」
//   2) flipped        —— 车体翻覆（车顶朝下/侧躺：upY < flipUpY）且车速 < flipMaxSpeedKmh，
//                        连续持续 flipHold 秒（默认 1.5s）
//   3) no_progress    —— 有驱动意图，但从锚点起算的位移始终 < crawlMaxDisp 米，
//                        连续持续 crawlHold 秒（默认 3.0s）→ 车轮空转/速度表有读数但车不挪窝
//                        （骑在护栏上、架在坡坎上等）
//
// 防误判设计：
//   · 滑行 / 漂移 / 急刹 / 停车不踩油门：规则 1、3 都要求「驱动意图」，规则 2 要求翻覆 → 全部不触发
//   · 空中特技（后空翻/桶滚）：upY < 0.5 只在翻滚中段短暂出现，且车速远高于 flipMaxSpeedKmh → 不累计
//   · 起跑静止：从静止踩油门到 2km/h 只要零点几秒；条件一旦不满足，计时器按 decayRate 倍速回落
//   · 复位后宽限期 graceAfterReset：落车/结算瞬间不判卡（触发后同样进入宽限期，避免连环复位）
//
// 所有阈值集中在 STUCK_TUNING，可在构造时覆盖：new StuckDetector({ lowSpeedHold: 2.2 })
// ============================================================================

export const STUCK_TUNING = Object.freeze({
  lowSpeedKmh: 2.0,       // 规则1：判定「不动」的车速上限（km/h）
  throttleMin: 0.3,       // 规则1/3：认定「在踩油门」的驱动意图下限（0~1，Input 的 throttle/brake）
  lowSpeedHold: 2.6,      // 规则1：低速+踩油门的持续时间（s）
  flipUpY: 0.5,           // 规则2：车体 up 向量 Y 分量低于此值视为翻覆/侧躺
  flipMaxSpeedKmh: 8.0,   // 规则2：翻覆判定要求车速低于此值（排除空中翻滚）
  flipHold: 1.5,          // 规则2：翻覆持续时间（s）
  crawlMaxDisp: 0.6,      // 规则3：窗口内允许的最大净位移（m），超过即视为有进展并重设锚点
  crawlHold: 3.0,         // 规则3：无进展持续时间（s）
  graceAfterReset: 1.2,   // 复位/触发后的免检宽限期（s）
  decayRate: 3.0,         // 条件不满足时计时器的回落倍速（×dt）
});

/** 触发时给 HUD 的提示文案：title / sub */
export const STUCK_MESSAGES = Object.freeze({
  flipped:        { title: '车辆翻覆 FLIPPED', sub: '自动退出重来 · 回到检查点' },
  throttle_stall: { title: '卡住了 STUCK',     sub: '踩油门却不走 · 自动退出重来' },
  no_progress:    { title: '卡住了 STUCK',     sub: '车辆原地空转 · 自动退出重来' },
});

const clamp01 = (v) => (v > 0 ? (v < 1 ? v : 1) : 0);

export class StuckDetector {
  constructor(tuning = {}) {
    this.cfg = { ...STUCK_TUNING, ...tuning };
    this.stats = { triggers: 0, byReason: { flipped: 0, throttle_stall: 0, no_progress: 0 } };
    this.lastTrigger = null;
    this.reset(0);
  }

  /** 清空全部计时器；grace>0 时先给一段免检宽限期（复位 / 重开 / 触发之后调用） */
  reset(grace = 0) {
    this._stall = 0;        // 规则1 累计
    this._flip = 0;         // 规则2 累计
    this._crawl = 0;        // 规则3 累计
    this._ax = null; this._az = null; // 规则3 锚点
    this._grace = Math.max(0, grace || 0);
    this.stuck = false;
    this.lastReason = null;
  }

  /** 当前三条规则的计时进度（0~1）与剩余宽限期，供 HUD 预警 / 测试读取 */
  progress() {
    const c = this.cfg;
    return {
      throttle_stall: Math.min(1, this._stall / c.lowSpeedHold),
      flipped: Math.min(1, this._flip / c.flipHold),
      no_progress: Math.min(1, this._crawl / c.crawlHold),
      grace: Math.max(0, this._grace),
    };
  }

  /**
   * 每帧推进一次。
   * @param {number} dt 帧间隔（s）
   * @param {{x:number,z:number,y?:number,speedKmh:number,throttle?:number,brake?:number,
   *          reverse?:boolean,upY?:number,grounded?:boolean}} s 车辆采样
   * @returns {null | {reason:string,title:string,sub:string,value:number}} 触发的那一帧返回一次事件
   */
  update(dt, s) {
    this.stuck = false;
    if (!(dt > 0) || !s) return null;
    const c = this.cfg;

    // —— 宽限期：计时器全部保持为 0，不做任何判定 ——
    if (this._grace > 0) {
      this._grace = Math.max(0, this._grace - dt);
      this._stall = 0; this._flip = 0; this._crawl = 0;
      this._ax = null; this._az = null;
      return null;
    }

    const speed = Math.abs(+s.speedKmh || 0);
    const upY = Number.isFinite(s.upY) ? s.upY : 1;
    const x = +s.x || 0, z = +s.z || 0;
    // 驱动意图：D 挡看油门；R 挡时 S 键（brake）就是倒车油门
    const intent = Math.max(clamp01(s.throttle), s.reverse ? clamp01(s.brake) : 0);
    const wantsToMove = intent > c.throttleMin;
    const decay = dt * (c.decayRate || 3);

    // 1) 踩油门却不走
    if (wantsToMove && speed < c.lowSpeedKmh) this._stall += dt;
    else this._stall = Math.max(0, this._stall - decay);

    // 2) 翻覆 / 侧躺（要求低速，排除空中翻滚与高速侧滑）
    if (upY < c.flipUpY && speed < c.flipMaxSpeedKmh) this._flip += dt;
    else this._flip = Math.max(0, this._flip - decay);

    // 3) 有驱动意图但长时间没有净位移（车轮空转 / 骑在护栏上）
    if (!wantsToMove) {
      this._crawl = 0; this._ax = null; this._az = null;
    } else if (this._ax === null) {
      this._ax = x; this._az = z; this._crawl = 0;
    } else if (Math.hypot(x - this._ax, z - this._az) > c.crawlMaxDisp) {
      this._ax = x; this._az = z; this._crawl = 0; // 有实际进展 → 重设锚点
    } else {
      this._crawl += dt;
    }

    // —— 触发判定（翻覆优先，其次踩油门不走，最后无位移）——
    let reason = null, value = 0;
    if (this._flip >= c.flipHold) { reason = 'flipped'; value = this._flip; }
    else if (this._stall >= c.lowSpeedHold) { reason = 'throttle_stall'; value = this._stall; }
    else if (this._crawl >= c.crawlHold) { reason = 'no_progress'; value = this._crawl; }
    if (!reason) return null;

    const hit = { reason, title: STUCK_MESSAGES[reason].title, sub: STUCK_MESSAGES[reason].sub, value: +value.toFixed(2) };
    this.stats.triggers++;
    this.stats.byReason[reason]++;
    // 重置计时器 + 进入宽限期：主循环复位车辆后不会立刻被再次判卡
    this.reset(c.graceAfterReset);
    this.lastTrigger = hit;
    this.lastReason = reason;
    this.stuck = true;
    return hit;
  }
}
