/**
 * APEX OVERFLOW — 车手能力系统：氮气加速 NITRO SURGE
 * =====================================================
 * 目标：给玩家一个「每 ~19 秒可用一次」的爆发技能（3 s 加速 + 16 s 冷却）。
 *       普通高速驾驶 ~8 s 就能充满（120 km/h 基准），漂移 / 腾空翻转显著更快；
 *       满了之后【按住 Shift】即释放（按住期间只要就绪就立刻点火；点按同样有效）。
 *
 * 物理约束（核心设计）：
 *   本模块【不】直接改速度、不改位置、不瞬移。它只做两件事：
 *     ① 维护 充能 → 就绪 → 加速(3s) → 冷却(16s) 状态机；
 *     ② 把「此刻应施加的力」写进 `vehicle.boost`（牛顿 / 牛·米）：
 *          extraThrust  沿车头方向的直接推力 N（喷气反作用，作用质心）
 *          extraTorque  分配到驱动轮的额外轮端扭矩 N·m（受轮胎附着圆 / Pacejka 约束）
 *          airControlMul 腾空姿态包络（保留字段；新版空中控制器以安全约束优先，不放大角速度）
 *   真正的施加由 Vehicle.step() 用 Rapier addForce / 轮端扭矩完成 —— 于是氮气同样受
 *   质量、空气阻力、滚阻、坡度、水/泥阻力、轮胎附着极限约束：
 *     - 干地（整车 1450 kg）：jet 4200 N ≈ 2.9 m/s²（0.30 g），3 s 理想增程 ≈ +31 km/h；
 *       extraTorque（1800 N·m / 0.46 m ≈ +3913 N）已接入驱动轮，合计 ≈ 5.6 m/s²；
 *     - 水滑 / 泥潭 / 腾空：轮端扭矩把轮子转空（滑移率上升、Pacejka 饱和）→ 加速自然打折，
 *       氮气不能"无视抓地"，也不能把车从泥潭/水坑里凭空弹出去。
 *   Vehicle._updateDrivetrain 消费 `extraTorque` 并继续经过 Pacejka/TCS，_applyAeroAndResistance
 *   消费 `extraThrust`；两路合力仍小于附着极限，不会变成无视抓地的速度注入。
 *
 * 导出：
 *   createAbilities(vehicle, hud, options?) → {
 *     update(dt, controls),   // 每帧（或每个物理固定步）调用一次；内部推进状态机并刷新 vehicle.boost
 *     consumeTrigger(),       // 玩家按触发键时调用：就绪 → 立刻激活并返回 true；否则返回 false（附带节流提示）
 *     getState(),             // 只读快照（HUD / 音效 / 相机 / 测试用）
 *     reset(),                // 重开时调用：清空充能、冷却、统计
 *     setHudVisible(v),       // 显隐自带充能条（可选）
 *     dispose(),              // 移除自带 HUD 节点（可选）
 *     config, boost           // 调参只读引用；boost 即写到 vehicle.boost 的稳定对象
 *   }
 *
 * 无 DOM 依赖：Node 环境（测试 / 无头模拟）下自动跳过 HUD 节点，只跑逻辑。
 */

/** 可调参数（全部为 SI 单位）。改这里即可调手感，不需要动逻辑。 */
export const NOS = Object.freeze({
  id: 'nos',
  name: '氮气加速',
  nameEn: 'NITRO SURGE',
  triggerKey: 'Shift',

  chargeMax: 1,              // 充能上限（1 = 满格）
  boostDuration: 3.0,        // 加速持续时间 s（"持续 3 秒"）
  cooldown: 16.0,            // 冷却时间 s，从加速结束开始计时 → 完整周期 = 3 + 16 = 19 s（短冷却，手感更爽快）
  rampIn: 0.12,              // 推力包络上升时间 s（smoothstep：比旧 0.15 更"窜"，仍避免瞬间踢一脚）
  rampOut: 0.30,             // 推力包络下降时间 s

  thrust: Object.freeze({
    // 峰值推力：jet 4200 N / 1450 kg = 2.90 m/s²（0.30 g）—— 旧值 1800 N 仅 1.24 m/s²，体感太弱
    //   → 提升 2.33×；3 s 理想增程 ≈ +8.7 m/s ≈ +31 km/h，高速段（阻力已占大头）相对加速更明显
    // extraTorque：1800 N·m / 0.46 m 轮半径 ≈ +3913 N → 合计 ≈ 5.6 m/s²（0.57 g）
    // 两路合计约 8.1 kN，仍小于干地四轮附着极限（≈1.5 μ × 14.2 kN ≈ 21 kN）→ 不空转、全额落地；
    // 水滑 / 泥潭 μ 低时由轮胎模型自然打折，氮气不能凭空弹出去。不改变发动机扭矩曲线与挡位逻辑。
    jet: 4200,               // N   直接推力（沿车头方向，作用质心；空/地均生效）
    wheelTorque: 1800,       // N·m 总轮端附加驱动扭矩（均分到各驱动轮；倒挡时自动为 0；受附着极限约束）
    airControlMul: 1.6,      // 保留的诊断包络字段：空中约束关闭额外增幅，避免氮气突破角速度上限
  }),

  charge: Object.freeze({
    // ① 漂移充能：接地 + 车速>22km/h + 侧偏角>0.12rad
    driftMinSpeedKmh: 22,
    driftMinAngle: 0.12,
    driftRefAngle: 0.30,     // 参考侧偏角（≈17°）：按 0.22/s → 约 4.5 s 漂满（叠加驾驶充能后 ~2.9 s）
    driftRate: 0.22,         // /s   （旧 0.16）
    driftMulMin: 0.6,        // 小角度漂移折扣
    driftMulMax: 1.8,        // 大角度甩尾加成（≈0.54 rad 封顶）
    // ② 腾空 / 翻转充能
    airMinTime: 0.20,        // 腾空超过 0.2 s 才开始按时间充能
    airRate: 0.12,           // /s   （旧 0.08）
    spinRate: 0.09,          // 每弧度空中旋转（俯仰/横滚都算）额外充能；2π 后空翻 ≈ +0.57（旧 +0.35）
    spinMaxRate: 14,         // rad/s 上限：超过视为瞬移/复位，不计数
    landingMinAir: 0.50,     // 腾空 ≥0.5 s 落地才算"特技落地"
    landingBonus: 0.10,      // 一次性奖励（×clamp(滞空/1.0, 0.75, 1.6)）（旧 0.06）
    // ③ 驾驶充能：接地 + 车速>30km/h —— 主要充能来源，不用刻意漂移也能稳定攒满
    driveMinKmh: 30,
    driveRefKmh: 120,        // 参考车速：120 km/h 时按 0.125/s → 8.0 s 满（旧 0.055/s → 18 s）
    driveRate: 0.125,        // /s   （旧 0.055）实测：100km/h≈9.6s · 120km/h≈8.0s · 150km/h+≈6.4s · 60km/h≈16s
    driveMulMin: 0.5,        // 低速折扣（≤60 km/h）
    driveMulMax: 1.25,       // 高速加成（≥150 km/h）
  }),
});

/** 兼容别名：后续若新增第二种能力，可挂在 ABILITIES 下。 */
export const ABILITIES = Object.freeze({ nos: NOS });

const WIDGET_ID = 'nosWidget';
const STYLE_ID = 'apex-abilities-style';
const DENY_TOAST_INTERVAL = 1.5;   // s，「未就绪」提示节流

const clamp = (v, a, b) => Math.max(a, Math.min(b, v));
const smooth = (x) => { x = clamp(x, 0, 1); return x * x * (3 - 2 * x); };

function mergeConfig(base, over) {
  if (!over || typeof over !== 'object') return base;
  const out = { ...base };
  for (const k of Object.keys(over)) {
    const v = over[k];
    if (v && typeof v === 'object' && !Array.isArray(v) && base[k] && typeof base[k] === 'object') {
      out[k] = { ...base[k], ...v };
    } else if (v !== undefined) {
      out[k] = v;
    }
  }
  return out;
}

// ── 自带 HUD 充能条样式（只作用于 #nosWidget）────────────────────────────────
// 设计：与遥测舱同宽、同碳纤底、同切角语言的 26px 单行 NOS 条，贴在遥测舱正上方，
// 读作同一套仪表单元；不再是一张独立的圆角毛玻璃卡片。
const WIDGET_CSS = `
#${WIDGET_ID}{position:absolute;left:var(--hud-edge,12px);right:auto;top:auto;
  bottom:calc(var(--hud-edge,12px) + var(--cluster-h,104px) + 4px);
  width:var(--cluster-w,336px);max-width:calc(100vw - var(--hud-edge,12px) * 2);height:26px;
  display:flex;align-items:center;gap:7px;padding:4px 9px 4px 8px;overflow:hidden;
  pointer-events:none;user-select:none;color:#eef2f6;
  font-family:var(--font-num,"Barlow Condensed","Bahnschrift","Arial Narrow",sans-serif);
  background:
    repeating-linear-gradient(135deg,rgba(255,255,255,.022) 0 1px,transparent 1px 4px),
    linear-gradient(180deg,rgba(17,20,24,.95),rgba(8,10,13,.93));
  clip-path:polygon(0 0,calc(100% - 8px) 0,100% 8px,100% 100%,0 100%);
  box-shadow:inset 3px 0 0 #2ea8ff,inset 0 0 0 1px rgba(255,255,255,.09);
  transition:box-shadow .2s ease,filter .2s ease}
#${WIDGET_ID} .nos-top{display:contents}
#${WIDGET_ID} .nos-brand{order:1;flex:none;font:800 10px/1 var(--font-num,"Barlow Condensed",sans-serif);
  font-style:italic;letter-spacing:.1em;color:#04121c;background:#39c6ff;padding:3px 5px 2px 6px;
  clip-path:polygon(0 0,100% 0,calc(100% - 4px) 100%,0 100%)}
#${WIDGET_ID} .nos-name{order:2;flex:none;font:600 9px/1 var(--font,"Barlow","Microsoft YaHei UI",sans-serif);
  letter-spacing:.12em;color:#9ba7b5;text-transform:uppercase;white-space:nowrap}
#${WIDGET_ID} .nos-rail{order:3;flex:1 1 40px;min-width:34px;position:relative;height:6px;
  background:repeating-linear-gradient(90deg,#10161d 0 7px,#1b2530 7px 8px);
  box-shadow:inset 0 0 0 1px rgba(255,255,255,.10);overflow:hidden;transform:skewX(-20deg)}
#${WIDGET_ID} .nos-fill{position:absolute;left:0;top:0;bottom:0;width:0%;z-index:1;
  background:linear-gradient(90deg,#1978b8,#42d3ff);transition:width .08s linear}
#${WIDGET_ID} .nos-cool{position:absolute;left:0;top:0;height:2px;width:0%;z-index:2;
  background:rgba(220,235,250,.55)}
#${WIDGET_ID} .nos-msg{order:4;flex:none;min-width:0;text-align:right;white-space:nowrap;
  font:600 11px/1 var(--font-num,"Barlow Condensed",sans-serif);letter-spacing:.03em;
  color:#eef2f6;font-variant-numeric:tabular-nums}
#${WIDGET_ID} .nos-key{order:5;flex:none;font:700 9px/1 var(--font-num,"Barlow Condensed",sans-serif);
  letter-spacing:.08em;padding:3px 5px 2px 6px;color:#9ba7b5;
  box-shadow:inset 0 0 0 1px rgba(255,255,255,.20);
  clip-path:polygon(0 0,100% 0,calc(100% - 3px) 100%,0 100%);
  transition:color .15s,background .15s}
#${WIDGET_ID}[data-state="cooldown"] .nos-fill{opacity:.42}
#${WIDGET_ID}[data-state="ready"]{box-shadow:inset 3px 0 0 #ffb000,inset 0 0 0 1px rgba(255,176,0,.34);
  animation:nosReadyPulse 1s ease-in-out infinite}
#${WIDGET_ID}[data-state="ready"] .nos-fill{background:linear-gradient(90deg,#39c6ff,#ffb000)}
#${WIDGET_ID}[data-state="ready"] .nos-msg{color:#ffbf3d}
#${WIDGET_ID}[data-state="ready"] .nos-key.on{color:#1a1204;background:#ffb000;box-shadow:none}
#${WIDGET_ID}[data-state="active"]{box-shadow:inset 3px 0 0 #ff5a2a,inset 0 0 0 1px rgba(255,90,42,.55)}
#${WIDGET_ID}[data-state="active"] .nos-fill{background:linear-gradient(90deg,#ffb000,#ff3b2b);transition:none}
#${WIDGET_ID}[data-state="active"] .nos-brand{background:#ff7a3c}
#${WIDGET_ID}[data-state="active"] .nos-msg{color:#ffb36b}
@keyframes nosReadyPulse{0%,100%{filter:brightness(1)}50%{filter:brightness(1.16)}}
`;

function injectStyle() {
  if (typeof document === 'undefined') return;
  let style = document.getElementById(STYLE_ID);
  if (!style) {
    style = document.createElement('style');
    style.id = STYLE_ID;
    (document.head || document.documentElement).appendChild(style);
  }
  style.textContent = WIDGET_CSS;
}

export class AbilitySystem {
  /**
   * @param {object} vehicle  Vehicle 实例（需要: grounded, speedKmh, slipAngle, reverse, quaternion；可选 airTime）
   * @param {object|null} hud  Hud 实例（只用可选的 hud.showToast(title, sub, warning)）
   * @param {object} options   { hudWidget=true, container=null, config=null, onChange=null }
   */
  constructor(vehicle, hud = null, options = {}) {
    this.vehicle = vehicle || null;
    this.hud = hud || null;
    this.cfg = mergeConfig(NOS, options.config);
    this.onChange = typeof options.onChange === 'function' ? options.onChange : null;

    // 稳定引用的 boost 载荷：每帧原地改写，不产生垃圾；Vehicle.step 直接读 vehicle.boost.*
    this.boost = {
      active: false,
      id: this.cfg.id,
      extraThrust: 0,      // N   沿车头方向的直接推力（作用质心）
      extraTorque: 0,      // N·m 总轮端附加驱动扭矩（倒挡时为 0）
      airControlMul: 1,    // 腾空姿态扭矩倍率（1 = 无加成）
      envelope: 0,         // 0..1 当前推力包络（音效 / 尾焰粒子 / FOV 可直接用）
      remaining: 0,        // 加速剩余秒数
      elapsed: 0,          // 本次加速已进行秒数
      duration: this.cfg.boostDuration,
    };
    if (this.vehicle) this.vehicle.boost = this.boost;

    this._clock = 0;
    this._state = 'charging';      // charging | ready | active | cooldown
    this._charge = 0;              // 0..chargeMax
    this._activeRemaining = 0;     // s
    this._cooldownRemaining = 0;   // s
    this._airDur = 0;              // 本次腾空累计时长（自维护，不依赖 vehicle.airTime）
    this._prevGrounded = true;
    this._prevQ = null;
    this._prevBoostInput = false;
    this._denyAt = -Infinity;

    this.stats = this._freshStats();

    this._hud = null;
    this._hudVisible = true;
    if (options.hudWidget !== false) this._mountHud(options);
    this._writeBoost(0);
  }

  _freshStats() {
    return { triggers: 0, boostedTime: 0, driftCharge: 0, airCharge: 0, driveCharge: 0, denied: 0 };
  }

  // ── 对外 API ────────────────────────────────────────────────────────────

  /**
   * 推进状态机。每帧调用一次（推荐：在固定步进物理循环「之前」调用，让本帧所有子步都读到最新 boost），
   * 或在固定步循环内用 FIXED_DT 调用亦可。
   * @param {number} dt 秒
   * @param {object} controls Input.sample() 的返回对象；若含 `boost`（按住状态），内部自动识别上升沿触发
   */
  update(dt, controls = {}) {
    dt = Number.isFinite(dt) ? clamp(dt, 0, 0.1) : 0;
    const cfg = this.cfg, ch = cfg.charge, v = this.vehicle, st = this.stats;
    this._clock += dt;
    controls = controls || {};

    // ① 触发接线：controls.boost = Shift「按住」状态（Input.sample 提供）；未提供时本段自动跳过，
    //    由 main.js 的 keydown → consumeTrigger() 兜底，行为退化为"点按触发"。
    //    按住 = level-triggered：按下瞬间若已就绪 → 立即释放；若还在充能/冷却 → 按住不放，
    //    一旦就绪（含冷却结束）下一帧自动点火，不用重新点按。点按（短按）同样有效。
    //    与 main.js 的 keydown → consumeTrigger() 并行安全：激活后状态立刻离开 ready，不会二次释放。
    const want = !!controls.boost;
    if (want && (this._state === 'ready' || !this._prevBoostInput)) this.consumeTrigger();
    this._prevBoostInput = want;

    // ② 采样车辆状态（全部带缺省保护，便于无头测试）
    const grounded = v ? v.grounded !== false : true;
    const kmh = Math.max(0, Number(v?.speedKmh) || 0);
    const slip = Math.abs(Number(v?.slipAngle) || 0);

    // 空中旋转角速度（四元数测地角，不依赖 three）：俯仰后空翻 / 横滚桶滚都算特技
    const q = v?.quaternion;
    let spin = 0;
    if (q && this._prevQ) {
      const dot = q.x * this._prevQ.x + q.y * this._prevQ.y + q.z * this._prevQ.z + q.w * this._prevQ.w;
      const ang = 2 * Math.acos(clamp(Math.abs(dot), 0, 1));
      // 钳到 spinMaxRate：车辆 reset() 瞬移导致的姿态跳变不会被误算成翻转
      if (!grounded) spin = Math.min(ang, dt * ch.spinMaxRate);
    }
    if (q) this._prevQ = { x: q.x, y: q.y, z: q.z, w: q.w };

    // ③ 充能量：漂移 / 腾空+翻转 / 驾驶（各自独立，漂移时同时吃驾驶充能）
    let gDrift = 0, gAir = 0, gDrive = 0;
    if (grounded) {
      if (this._prevGrounded === false && this._airDur >= ch.landingMinAir) {
        gAir += ch.landingBonus * clamp(this._airDur / 1.0, 0.75, 1.6); // 特技落地一次性奖励
      }
      this._airDur = 0;
      if (kmh > ch.driftMinSpeedKmh && slip > ch.driftMinAngle) {
        const m = clamp(slip / ch.driftRefAngle, ch.driftMulMin, ch.driftMulMax);
        gDrift = ch.driftRate * m * dt;
      }
      if (kmh > ch.driveMinKmh) {
        const m = clamp(kmh / ch.driveRefKmh, ch.driveMulMin, ch.driveMulMax);
        gDrive = ch.driveRate * m * dt;
      }
    } else {
      this._airDur += dt;
      if (this._airDur > ch.airMinTime) gAir += ch.airRate * dt;
      if (spin > 1e-5) gAir += spin * ch.spinRate;
    }
    this._prevGrounded = grounded;

    // ④ 推进阶段：加速中（消耗剩余时间）→ 结束瞬间进入冷却 → 冷却递减
    if (this._activeRemaining > 0) {
      st.boostedTime += Math.min(dt, this._activeRemaining);
      this._activeRemaining -= dt;
      if (this._activeRemaining <= 1e-9) {
        this._activeRemaining = 0;
        this._cooldownRemaining = cfg.cooldown;   // 3 s 加速结束 → 25 s 冷却开始
      }
    } else if (this._cooldownRemaining > 0) {
      this._cooldownRemaining -= dt;
      // 1e-6 吸附：逐帧减 dt 的浮点余数（~1e-15）会让冷却多拖 1 帧
      if (this._cooldownRemaining < 1e-6) this._cooldownRemaining = 0;
    }

    // ⑤ 充能入账：加速中暂停充能；充能与冷却可并行（冷却结束时通常已满格）
    const gain = gDrift + gAir + gDrive;
    if (this._activeRemaining <= 0 && gain > 0 && this._charge < cfg.chargeMax) {
      const before = this._charge;
      this._charge = Math.min(cfg.chargeMax, before + gain);
      const booked = (this._charge - before) / gain;   // 触顶时按比例拆分来源统计
      st.driftCharge += gDrift * booked;
      st.airCharge += gAir * booked;
      st.driveCharge += gDrive * booked;
    }

    // ⑥ 写 boost 载荷 + 解析状态
    this._writeBoost();
    const next = this._deriveState();

    // ⑦ 状态迁移通知
    const prev = this._state;
    this._state = next;
    if (next === 'ready' && prev !== 'ready' && prev !== 'active') {
      this._toast(`${cfg.name}就绪 ${cfg.nameEn} READY`, `按 ${cfg.triggerKey} 释放 · 持续 ${cfg.boostDuration.toFixed(0)} 秒`, false, 'ready');
      this._emit('ready');
    }
    if (next !== prev) this._emit(next);

    // ⑧ HUD 充能条
    this._updateHud();
  }

  /**
   * 玩家按下触发键（Shift）时调用。就绪 → 立刻激活 3 秒氮气并返回 true；否则返回 false。
   * 未就绪时：充能阶段给出节流提示；加速中 / 冷却中静默返回 false。
   * 「按住」：controls.boost 为真期间，update() 已按 level-trigger 在就绪时自动点火；
   * 此时重复进来的调用（系统键重复 / main.js 同帧双接）静默忽略，不再刷"未就绪"提示。
   */
  consumeTrigger() {
    if (this._state === 'ready') return this._activate();
    if (this._prevBoostInput) return false;   // 按住续充中：安静等待就绪自动点火
    this.stats.denied++;
    if (this._state === 'charging' && this._clock - this._denyAt > DENY_TOAST_INTERVAL) {
      this._denyAt = this._clock;
      this._toast(`${this.cfg.name}未就绪`, '漂移 · 腾空翻转 · 高速行驶可充能', true, 'deny');
    }
    return false;
  }

  /** 只读快照：HUD / 音效 / 相机 / 测试用。 */
  getState() {
    const cfg = this.cfg, b = this.boost;
    return {
      id: cfg.id, name: cfg.name, nameEn: cfg.nameEn,
      state: this._state,                          // charging | ready | active | cooldown
      charge: this._charge, chargeMax: cfg.chargeMax, chargeRatio: clamp(this._charge / cfg.chargeMax, 0, 1),
      ready: this._state === 'ready',
      active: this._state === 'active',
      cooldown: this._cooldownRemaining, cooldownTotal: cfg.cooldown,
      activeRemaining: this._activeRemaining, duration: cfg.boostDuration,
      envelope: b.envelope, extraThrust: b.extraThrust, extraTorque: b.extraTorque, airControlMul: b.airControlMul,
      // 单条进度条语义：加速中 = 剩余时间比例；其它 = 充能比例
      ratio: this._state === 'active' ? this._activeRemaining / cfg.boostDuration : clamp(this._charge / cfg.chargeMax, 0, 1),
      clock: this._clock,
      held: this._prevBoostInput,                  // Shift 是否按住（含就绪自动点火的"续充中"状态）
      triggers: this.stats.triggers, boostedTime: this.stats.boostedTime,
    };
  }

  /** 重开（restart 按钮）时调用：清空充能 / 冷却 / 统计，并撤掉残留推力。 */
  reset() {
    this._charge = 0;
    this._activeRemaining = 0;
    this._cooldownRemaining = 0;
    this._airDur = 0;
    this._prevGrounded = this.vehicle ? this.vehicle.grounded !== false : true;
    this._prevQ = null;
    this._prevBoostInput = false;
    this._denyAt = -Infinity;
    this.stats = this._freshStats();
    this._state = 'charging';
    this._writeBoost(0);
    this._updateHud();
    this._emit('reset');
  }

  /** 显隐自带充能条（例如开场运镜阶段可隐藏）。 */
  setHudVisible(visible) {
    this._hudVisible = !!visible;
    if (this._hud) this._hud.root.style.display = this._hudVisible ? '' : 'none';
  }

  /** 移除自带 HUD 节点与样式（一般不需要；热重载 / 测试清理用）。 */
  dispose() {
    try {
      if (this._hud?.root?.parentNode) this._hud.root.parentNode.removeChild(this._hud.root);
      const style = typeof document !== 'undefined' ? document.getElementById(STYLE_ID) : null;
      if (style?.parentNode) style.parentNode.removeChild(style);
    } catch (e) { /* 忽略清理异常 */ }
    this._hud = null;
    if (this.vehicle && this.vehicle.boost === this.boost) this.vehicle.boost = null;
  }

  // ── 内部 ────────────────────────────────────────────────────────────────

  _deriveState() {
    const cfg = this.cfg;
    if (this._activeRemaining > 0) return 'active';
    if (this._charge >= cfg.chargeMax && this._cooldownRemaining <= 0) return 'ready';
    if (this._cooldownRemaining > 0) return 'cooldown';
    return 'charging';
  }

  _activate() {
    const cfg = this.cfg;
    this._charge = 0;
    this._activeRemaining = cfg.boostDuration;
    this._cooldownRemaining = 0;
    this.stats.triggers++;
    this._state = 'active';
    this._writeBoost(0);   // 立即挂上 active 载荷（包络从 0 开始，下一帧起爬升）
    this._toast(`${cfg.name} ${cfg.nameEn}`,
      `+${Math.round(cfg.thrust.jet)}N 推力 · +${Math.round(cfg.thrust.wheelTorque)}N·m 轮端扭矩 · ${cfg.boostDuration.toFixed(1)}s`,
      false, 'launch');
    this._emit('activate');
    this._updateHud();
    return true;
  }

  /**
   * 依据当前剩余时间计算推力包络，并原地写入 this.boost（= vehicle.boost）。
   * @param {number} [forceElapsed] 激活瞬间传 0：active=true 但推力为 0（下一帧才开始爬升）
   */
  _writeBoost(forceElapsed) {
    const cfg = this.cfg, b = this.boost;
    const active = this._activeRemaining > 0;
    let env = 0;
    if (active) {
      const elapsed = forceElapsed !== undefined ? forceElapsed : cfg.boostDuration - this._activeRemaining;
      env = smooth(elapsed / cfg.rampIn) * smooth(this._activeRemaining / cfg.rampOut);
    }
    b.active = active;
    b.envelope = env;
    b.extraThrust = active ? cfg.thrust.jet * env : 0;
    // 倒挡时不给轮端附加扭矩（避免与负的 driveTorque 对顶）；符号由这里统一处理，Vehicle 侧无需判断
    b.extraTorque = active && !this.vehicle?.reverse ? cfg.thrust.wheelTorque * env : 0;
    b.airControlMul = active ? 1 + (cfg.thrust.airControlMul - 1) * env : 1;
    b.remaining = this._activeRemaining;
    b.elapsed = active ? cfg.boostDuration - this._activeRemaining : 0;
  }

  _toast(title, sub, warning, kind) {
    this._emit('toast', { title, sub, warning, kind });
    try { this.hud?.showToast?.(title, sub, warning); } catch (e) { /* HUD 不可用不影响能力逻辑 */ }
  }

  _emit(type, payload) {
    if (this.onChange) { try { this.onChange(type, payload || this.getState()); } catch (e) { /* 忽略回调异常 */ } }
  }

  // ── 自带 HUD 充能条（DOM 可选；无 document 时自动跳过） ─────────────────────

  _mountHud(options) {
    if (typeof document === 'undefined') return;
    try {
      injectStyle();
      const host = options.container || document.querySelector('.hud') || document.body;
      if (!host) return;
      let root = document.getElementById(WIDGET_ID);
      if (!root) {
        root = document.createElement('div');
        root.id = WIDGET_ID;
        root.setAttribute('aria-hidden', 'true');
        root.innerHTML =
          '<div class="nos-top">' +
            '<b class="nos-brand">NOS</b>' +
            '<span class="nos-name">氮气加速</span>' +
            '<span class="nos-msg">充能 0%</span>' +
            '<kbd class="nos-key">SHIFT</kbd>' +
          '</div>' +
          '<div class="nos-rail"><i class="nos-cool"></i><i class="nos-fill"></i></div>';
        host.appendChild(root);
      }
      this._hud = {
        root,
        msg: root.querySelector('.nos-msg'),
        fill: root.querySelector('.nos-fill'),
        cool: root.querySelector('.nos-cool'),
        key: root.querySelector('.nos-key'),
        last: { state: '', msg: '', fill: -1, cool: -1, keyOn: false },
      };
    } catch (e) {
      this._hud = null;   // 任何 DOM 异常都降级为纯逻辑模式
    }
  }

  _updateHud() {
    const h = this._hud;
    if (!h) return;
    const cfg = this.cfg;
    const state = this._state;
    let fill, cool = 0, msg;
    if (state === 'active') {
      fill = this._activeRemaining / cfg.boostDuration;
      msg = `加速中 ${this._activeRemaining.toFixed(1)}s`;
    } else if (state === 'ready') {
      fill = 1;
      msg = `就绪 · 按 ${cfg.triggerKey} 释放`;
    } else if (state === 'cooldown') {
      fill = this._charge / cfg.chargeMax;
      cool = 1 - this._cooldownRemaining / cfg.cooldown;
      msg = this._charge >= cfg.chargeMax
        ? `冷却 ${this._cooldownRemaining.toFixed(1)}s · 已充满`
        : `冷却 ${this._cooldownRemaining.toFixed(1)}s · 充能 ${Math.round(fill * 100)}%`;
    } else {
      fill = this._charge / cfg.chargeMax;
      msg = `充能 ${Math.round(fill * 100)}%`;
    }
    const L = h.last;
    if (L.state !== state) { h.root.dataset.state = state; L.state = state; }
    if (L.msg !== msg) { h.msg.textContent = msg; L.msg = msg; }
    const fillPct = Math.round(clamp(fill, 0, 1) * 100);
    if (fillPct !== L.fill) { h.fill.style.width = fillPct + '%'; L.fill = fillPct; }
    const coolPct = Math.round(clamp(cool, 0, 1) * 100);
    if (coolPct !== L.cool) { h.cool.style.width = coolPct + '%'; L.cool = coolPct; }
    const keyOn = state === 'ready';
    if (keyOn !== L.keyOn) { h.key.classList.toggle('on', keyOn); L.keyOn = keyOn; }
  }
}

/**
 * 工厂：创建能力系统并挂到 vehicle 上（写入 vehicle.boost）。
 * @param {object} vehicle  Vehicle 实例
 * @param {object|null} hud  Hud 实例（可为 null；仅用于 showToast）
 * @param {object} [options] { hudWidget=true, container=null, config=null, onChange=null }
 * @returns {AbilitySystem}
 */
export function createAbilities(vehicle, hud = null, options = {}) {
  return new AbilitySystem(vehicle, hud, options);
}

export default createAbilities;
