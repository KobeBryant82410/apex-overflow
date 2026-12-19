/**
 * EngineSound —— 大排量 V8 赛车引擎声浪合成器（纯 WebAudio 节点、零采样文件）。
 *
 * 为什么不是"三条锯齿波"：真实赛车引擎的声浪 = 一连串**周期性排气压力脉冲**（每次点火一个脉冲）+
 * 排气管/消音器的**固定共振峰** + 高负载下的**非线性过载** + 松油/换挡时未燃混合气的**回火爆音**。
 * 纯正弦/锯齿只会得到"电子嗡鸣"，没有颗粒感和咆哮感。本合成器按这个物理图景分层搭建：
 *
 *   ① 点火脉冲组（基频 = rpm/60 × 缸数/2，8 缸 → rpm/15：怠速 53.3Hz、红线 480Hz）
 *        · oscMain  脉冲波表（占空比 0.30）—— 主"噗噗"脉冲
 *        · oscAlt   另一张脉冲波表（占空比 0.22，+9 音分失谐）—— 各缸排气流道长差导致的粗糙拍频
 *        · oscSub   半阶"隆隆"波表 @ 0.5×基频 —— V8 两列气缸交替排气的"咕噜"低吼（十字曲轴 burble）
 *        · oscRasp  锯齿 @ 2×基频（-7 音分）—— 排气管壁的金属毛刺
 *   ② 燃烧颗粒噪声：粉噪 → 带通 → 被点火频率的脉冲 LFO 环形调制 → 每个点火周期"啃"一下的颗粒感
 *   ③ 过载：①+② → 预增益（随油门/转速/氮气推深）→ 非对称 tanh 软削波（WaveShaper 4x 过采样）
 *   ④ 排气管 EQ：隔直高通 32Hz → 低架 +6dB@95Hz（低频轰鸣）→ 峰值 +5.5dB@430Hz（中频共振"吼"）
 *        → 峰值 +6dB@1350Hz（金属"裂"感）→ 随转速/油门打开的动态低通（怠速 560Hz → 全油门约 3800Hz，
 *        氮气再 +550Hz）→ 高架 -4.5dB@4.8kHz（削掉电子嘶声 → 不刺耳）
 *   ⑤ 压缩：DynamicsCompressor（-16dB / 6:1 / attack 3ms / release 80ms）把脉冲压成"一堵墙"
 *   ⑥ 高转啸叫：锯齿 @ 2×基频 → 带通（中心随基频扫，Q≈2.4）→ 高转速才打开（2kHz 左右的"嘶吼"）
 *   ⑦ 末级"响度墙"：主增益后再过一次 tanh(kx)/k 软限幅（把脉冲尖顶削平，同峰值下 RMS 更高；
 *        上限 1/1.3≈0.77，引擎永远推不爆后级）
 *   ⑧ 一次性事件：升挡断油（增益/过载 12ms 内骤降、保持 ~85ms）+ 排气回火"砰/啪"连发；降挡补油回火；
 *        高转大油突然全收 → 连串回火；高转滑行零星"啪"；撞红线 → 17Hz 断火抖动。
 *
 * 负载来源：取 vehicle._lastControls.throttle（真实油门，倒挡时自动走扭矩）与 engineTorque/峰值扭矩 的较大者。
 * 氮气：vehicle.boost.active / envelope → 额外增压（过载 +10%、低通 +550Hz、高转啸叫 +40%、响度 +6%）。
 *
 * 本类不读 window / DOM，只依赖构造时传入的 AudioContext。
 */

const clamp = (v, a, b) => (v < a ? a : v > b ? b : v);
const num = (v, d = 0) => (typeof v === 'number' && Number.isFinite(v) ? v : d);

// 与 core/Config.js 的 VEHICLE.engine 对齐（避免循环依赖，这里只取 4 个量）
const ENG = { idleRpm: 800, redlineRpm: 7200, maxTorque: 620 };

// ────────────────────────────── 波形 / 曲线工厂 ──────────────────────────────

/**
 * 排气脉冲波表：a_k = sin(π k d) / k^p（cos 相位对齐 → 时域上是一串窄脉冲，而不是正弦/锯齿）。
 * @param {number} duty  脉冲占空比（0.2~0.4：越窄越"爆"，越宽越"厚"）
 * @param {number} slope 谐波衰减指数（越小越亮、越毛）
 * @param {number} harmonics 谐波数（WebAudio 会按当前频率自动带限，不会混叠）
 */
function pulseWave(ctx, duty, slope, harmonics) {
  const real = new Float32Array(harmonics + 1), imag = new Float32Array(harmonics + 1);
  for (let k = 1; k <= harmonics; k++) {
    real[k] = Math.sin(Math.PI * k * duty) / Math.pow(k, slope);
  }
  return ctx.createPeriodicWave(real, imag, { disableNormalization: false });
}

/** 半阶"隆隆"波表：奇数阶强、偶数阶弱 —— 两列气缸交替排气的"咕噜/不匀"低吼（V8 十字曲轴 burble） */
function lumpWave(ctx, harmonics) {
  const real = new Float32Array(harmonics + 1), imag = new Float32Array(harmonics + 1);
  for (let k = 1; k <= harmonics; k++) {
    real[k] = (k % 2 ? 1 : 0.35) / Math.pow(k, 1.05);
  }
  return ctx.createPeriodicWave(real, imag, { disableNormalization: false });
}

/**
 * 非对称 tanh 过载曲线：正半周先饱和、负半周更"硬"（模拟排气管单向压力脉冲 → 产生偶次谐波，声音更厚更炸）。
 * 输入 [-1,1] → 输出 [-1,1]；x=0 时输出 0（无直流偏移）。小信号增益 ≈ drive·(1−y0²)/norm。
 */
function makeDriveCurve(drive = 3.2, bias = 0.14, n = 4096) {
  const c = new Float32Array(n);
  const y0 = Math.tanh(drive * bias);
  const hi = Math.tanh(drive * (1 + bias)) - y0;
  const lo = y0 - Math.tanh(drive * (-1 + bias));
  const norm = Math.max(hi, lo) || 1;
  for (let i = 0; i < n; i++) {
    const x = (i / (n - 1)) * 2 - 1;
    c[i] = (Math.tanh(drive * (x + bias)) - y0) / norm;
  }
  return c;
}

// ────────────────────────────── 合成器 ──────────────────────────────

export class EngineSound {
  /**
   * @param {AudioContext} ctx
   * @param {object} [opts]
   * @param {number} [opts.cylinders=8]      气缸数（4 / 6 / 8）→ 点火基频 = rpm/60 × 缸数/2
   * @param {number} [opts.idleRpm=800]
   * @param {number} [opts.redlineRpm=7200]
   * @param {number} [opts.maxTorque=620]    峰值扭矩（没有 _lastControls.throttle 时用扭矩折算负载）
   * @param {AudioBuffer} [opts.pink]        粉噪缓冲（颗粒噪声）
   * @param {AudioBuffer} [opts.white]       白噪缓冲（回火爆音）
   * @param {AudioNode} [opts.out]           输出目标（SoundSystem.engBus）；缺省直连 ctx.destination 之外的节点由调用方接管
   */
  constructor(ctx, opts = {}) {
    this.ctx = ctx;
    this.cyl = [4, 6, 8, 10, 12].includes(opts.cylinders) ? opts.cylinders : 8;
    this.idleRpm = num(opts.idleRpm, ENG.idleRpm);
    this.redlineRpm = num(opts.redlineRpm, ENG.redlineRpm);
    this.maxTorque = num(opts.maxTorque, ENG.maxTorque);
    this._pink = opts.pink || null;
    this._white = opts.white || null;

    this._load = 0;        // 平滑后的油门负载 0..1
    this._nos = 0;         // 氮气包络 0..1
    this._prevGear = null;
    this._thrPeak = 0;     // 最近 ~0.35s 内油门峰值（慢衰减）→ 识别"大油突然全收"
    this._shiftT0 = -10;   // 最近一次换挡断油起始时刻（ctx 时间）
    this._shiftDur = 0.085;
    this._lastPop = -10;

    this._build();
    if (opts.out) this.bus.connect(opts.out);
  }

  // ────────────────────────────── 搭建节点图 ──────────────────────────────

  _build() {
    const ctx = this.ctx;
    const bq = (type, freq, q = 0.7, gainDb = 0) => {
      const f = ctx.createBiquadFilter();
      f.type = type; f.frequency.value = freq; f.Q.value = q; f.gain.value = gainDb;
      return f;
    };

    this.bus = ctx.createGain();               // 引擎总输出（含回火爆音）→ SoundSystem.engBus
    this.bus.gain.value = 1;

    // —— 波形表 ——
    const waveMain = pulseWave(ctx, 0.30, 0.82, 32);
    const waveAlt = pulseWave(ctx, 0.22, 0.76, 32);
    const waveSub = lumpWave(ctx, 12);
    const waveGate = pulseWave(ctx, 0.34, 0.55, 14); // 颗粒噪声的门控脉冲（近似方波）

    // —— ① 点火脉冲组 → ② 颗粒噪声 → 预增益（engPre）——
    this.engPre = ctx.createGain(); this.engPre.gain.value = 0.05;

    const mkOsc = (wave, type, gain, detune = 0) => {
      const o = ctx.createOscillator();
      if (wave) o.setPeriodicWave(wave); else o.type = type;
      if (detune) o.detune.value = detune;
      const g = ctx.createGain(); g.gain.value = gain;
      o.connect(g); g.connect(this.engPre);
      o.start();
      return o;
    };
    this.oscSub = mkOsc(waveSub, null, 0.52);          // 0.5× 基频：半阶低吼
    this.oscMain = mkOsc(waveMain, null, 0.58);        // 1× 基频：主脉冲
    this.oscAlt = mkOsc(waveAlt, null, 0.42, 9);       // 1× 基频 +9 音分：粗糙拍频
    this.oscRasp = mkOsc(null, 'sawtooth', 0.15, -7);  // 2× 基频：金属毛刺

    // ② 燃烧颗粒噪声：粉噪 → 带通 → 点火频率脉冲 AM → 颗粒增益 → engPre
    if (this._pink) {
      this.gritSrc = ctx.createBufferSource();
      this.gritSrc.buffer = this._pink; this.gritSrc.loop = true;
      this.gritBP = bq('bandpass', 280, 0.7);
      this.gritAM = ctx.createGain(); this.gritAM.gain.value = 0.5;   // 被 LFO 在 0.5±0.5 之间推拉
      this.gritLfo = ctx.createOscillator(); this.gritLfo.setPeriodicWave(waveGate);
      this.gritDepth = ctx.createGain(); this.gritDepth.gain.value = 0.5;
      this.gritLfo.connect(this.gritDepth); this.gritDepth.connect(this.gritAM.gain);
      this.gritLvl = ctx.createGain(); this.gritLvl.gain.value = 0;
      this.gritSrc.connect(this.gritBP); this.gritBP.connect(this.gritAM);
      this.gritAM.connect(this.gritLvl); this.gritLvl.connect(this.engPre);
      this.gritSrc.start(0, 0.37); this.gritLfo.start();
    }

    // —— ③ 过载 ——
    this.shaper = ctx.createWaveShaper();
    this.shaper.curve = makeDriveCurve(3.2, 0.14, 4096);
    this.shaper.oversample = '4x';
    this.engPre.connect(this.shaper);

    // —— ④ 排气管 EQ：隔直 → 低架轰鸣 → 中频共振 → 金属裂感 → 动态低通 → 高架去刺耳 ——
    this.hp = bq('highpass', 32, 0.7);
    this.thump = bq('lowshelf', 95, 0.7, 6.5);      // 60~120Hz 低频"轰鸣/胸腔感"
    this.growl = bq('peaking', 430, 0.9, 5.5);      // 400~800Hz 排气共振"吼"
    this.bark = bq('peaking', 1350, 1.15, 6.0);     // 1.2~1.6kHz "裂/咬"的金属感
    this.lp = bq('lowpass', 600, 1.1);              // 动态：随转速/油门打开
    this.hs = bq('highshelf', 4800, 0.7, -4.5);     // 削掉 5k 以上的"电子嘶"→ 不刺耳
    this.shaper.connect(this.hp); this.hp.connect(this.thump); this.thump.connect(this.growl);
    this.growl.connect(this.bark); this.bark.connect(this.lp); this.lp.connect(this.hs);

    // —— ⑤ 压缩：把脉冲压成"一堵墙"，提高密度与冲击力 ——
    this.comp = ctx.createDynamicsCompressor();
    this.comp.threshold.value = -16; this.comp.knee.value = 10; this.comp.ratio.value = 6;
    this.comp.attack.value = 0.003; this.comp.release.value = 0.08;
    this.hs.connect(this.comp);

    // —— ⑥ 高转啸叫：锯齿 2× 基频 → 跟踪带通 → 进压缩器 ——
    this.oscHowl = ctx.createOscillator(); this.oscHowl.type = 'sawtooth';
    this.howlBP = bq('bandpass', 640, 2.4);
    this.howlGain = ctx.createGain(); this.howlGain.gain.value = 0;
    this.oscHowl.connect(this.howlBP); this.howlBP.connect(this.howlGain); this.howlGain.connect(this.comp);
    this.oscHowl.start();

    // —— 主增益 → 末级软限幅（'响度墙'）→ bus ——
    //    tanh(kx)/k：小信号 1:1 直通，大信号平滑压到 ±1/k —— 把点火脉冲的尖顶削平，同峰值下 RMS 更高（更响更炸），
    //    4x 过采样避免削顶产生高频混叠；上限 1/k 也保证引擎永远不会把后级推爆。
    this.engGain = ctx.createGain(); this.engGain.gain.value = 0;
    this.postClip = ctx.createWaveShaper();
    {
      const n = 2049, c = new Float32Array(n), k = 1.3;
      for (let i = 0; i < n; i++) { const x = (i / (n - 1)) * 2 - 1; c[i] = Math.tanh(k * x) / k; }
      this.postClip.curve = c; this.postClip.oversample = '4x';
    }
    this.comp.connect(this.engGain); this.engGain.connect(this.postClip); this.postClip.connect(this.bus);
  }

  // ────────────────────────────── 每帧更新 ──────────────────────────────

  /**
   * @param {object} v 车辆对象（engineRpm / engineTorque / fuel / gear / _lastControls.throttle / boost）
   * @param {number} dt 帧间隔 s
   * @param {boolean} active 游戏是否已开始（false 时只留 45% 的怠速氛围，不触发回火）
   * @param {number} [now] AudioContext 当前时间（缺省取 ctx.currentTime）
   */
  update(v, dt, active = true, now = undefined) {
    if (!v || !this.bus) return;
    const ctx = this.ctx;
    const t = typeof now === 'number' ? now : ctx.currentTime;
    dt = clamp(num(dt, 1 / 60), 0.001, 0.1);

    const rpm = clamp(num(v.engineRpm, this.idleRpm), 450, 9500);
    // 点火基频：四冲程每转点火 缸数/2 次 → f = rpm/60 × 缸数/2（V8：rpm/15 → 53.3Hz@800 / 480Hz@7200）
    const fFire = (rpm / 60) * (this.cyl / 2);
    const rpmN = clamp((rpm - this.idleRpm) / (this.redlineRpm - this.idleRpm), 0, 1);
    const engineOn = num(v.fuel, 1) > 0;

    // 负载：取「真实油门 _lastControls.throttle」与「发动机扭矩 / 峰值扭矩」的较大者
    // （真实驾驶两者几乎相等；倒挡时 brake 折算成扭矩也走这里；只有扭矩的遥测替身同样可用）
    const ctl = v._lastControls || null;
    const thrCtl = ctl && typeof ctl.throttle === 'number' && Number.isFinite(ctl.throttle) ? clamp(ctl.throttle, 0, 1) : 0;
    const thrTrq = clamp(num(v.engineTorque, 0) / (this.maxTorque * 0.95), 0, 1);
    const rawThr = engineOn ? Math.max(thrCtl, thrTrq) : 0;

    // 负载平滑：给油攻击快（τ=45ms，油门一点就"顶上来"），收油稍慢（τ=100ms）
    const tauL = rawThr > this._load ? 0.045 : 0.10;
    this._load += (rawThr - this._load) * (1 - Math.exp(-dt / tauL));
    const load = clamp(this._load, 0, 1);

    // 氮气：abilities 写入的 boost 载荷（active + envelope 0..1）
    const bst = v.boost;
    const nosRaw = engineOn && bst && bst.active ? clamp(num(bst.envelope, 1), 0, 1) : 0;
    this._nos += (nosRaw - this._nos) * (1 - Math.exp(-dt / 0.08));
    const nos = clamp(this._nos, 0, 1);

    // —— 换挡 / 回火事件（只在比赛中触发）——
    const gear = num(v.gear, 0);
    if (this._prevGear !== null && active && engineOn) {
      if (gear > this._prevGear) {
        // 升挡：点火切断 ~85ms（"bvvvt"）+ 松离合瞬间未燃混合气在热排气里爆燃 → 1~2 连发"砰/啪"
        this._shiftT0 = t; this._shiftDur = 0.085;
        const p = clamp(0.58 + load * 0.42, 0.45, 1);
        const n = 1 + ((Math.random() * 2) | 0);
        for (let i = 0; i < n; i++) {
          this.backfire(p * (i ? 0.66 : 1), t + 0.072 + i * (0.028 + Math.random() * 0.022), i ? 0.75 : 1);
        }
        this._lastPop = t;
      } else if (gear < this._prevGear && rpm > 2200) {
        // 降挡：短断火 + 补油回火
        this._shiftT0 = t; this._shiftDur = 0.05;
        this.backfire(clamp(0.32 + load * 0.3 + rpmN * 0.28, 0.3, 0.82), t + 0.04, 0.7);
        this._lastPop = t;
      }
    }
    this._prevGear = gear;

    // 油门峰值记忆（慢衰减 1.5/s）：真实踏板松油是 ~0.22s 的斜坡（Input.js 4.5/s），不是一帧跳变，
    // 所以用"最近有没有大油门"来判断收油回火，而不是比较相邻两帧
    this._thrPeak = rawThr > this._thrPeak ? rawThr : Math.max(rawThr, this._thrPeak - dt * 1.5);
    // 收油回火：大油突然全收 → 未燃混合气在热排气里连串"啪啪啪"
    if (engineOn && active && rawThr < 0.10 && this._thrPeak > 0.55 && rpm > 3000) {
      this._thrPeak = 0;
      const n = 2 + ((Math.random() * 3) | 0);
      const p0 = clamp(0.36 + rpmN * 0.50, 0.32, 0.82);
      for (let i = 0; i < n; i++) {
        this.backfire(p0 * (0.55 + Math.random() * 0.45) * (1 - i * 0.13),
          t + 0.025 + i * (0.048 + Math.random() * 0.05), 0.55 + Math.random() * 0.3);
      }
      this._lastPop = t;
    }
    // 高转滑行零星小回火
    if (engineOn && active && rpm > 4200 && rawThr < 0.15 && t - this._lastPop > 0.18 && Math.random() < dt * 3.5) {
      this._lastPop = t;
      this.backfire(0.16 + Math.random() * 0.18, t + 0.01, 0.45);
    }

    // —— 换挡断油包络：12ms 内掉到 18%，保持 ~85ms，30ms 内恢复 ——
    let cut = 1;
    const se = t - this._shiftT0;
    if (se >= 0 && se < this._shiftDur + 0.03) {
      if (se < 0.012) cut = 1 - 0.82 * (se / 0.012);
      else if (se < this._shiftDur) cut = 0.18;
      else cut = 0.18 + 0.82 * Math.min(1, (se - this._shiftDur) / 0.03);
    }
    // 撞红线断火抖动（静止轰油门顶到 7200rpm 时"突突突"）
    let bounce = 1;
    if (engineOn && rpm > this.redlineRpm - 110 && load > 0.5) bounce = 0.86 + 0.14 * Math.sin(t * 2 * Math.PI * 17);

    const gate = active ? 1 : 0.45;

    // —— 频率（τ=30~50ms，跟随 rpm 且不产生拉链噪声）——
    this.oscSub.frequency.setTargetAtTime(fFire * 0.5, t, 0.05);
    this.oscMain.frequency.setTargetAtTime(fFire, t, 0.03);
    this.oscAlt.frequency.setTargetAtTime(fFire, t, 0.03);
    this.oscRasp.frequency.setTargetAtTime(fFire * 2, t, 0.03);
    this.oscHowl.frequency.setTargetAtTime(fFire * 2, t, 0.035);
    if (this.gritLfo) this.gritLfo.frequency.setTargetAtTime(fFire, t, 0.03);

    // —— 过载深度（"嗓门"）：怠速轻推（圆润低吼）→ 全油门深推（削波饱和、谐波爆满）——
    const drive = engineOn
      ? (0.10 + Math.pow(load, 0.85) * 0.34) * (0.72 + 0.42 * rpmN) * (0.22 + 0.78 * cut) * (1 + 0.10 * nos) * bounce * gate
      : 0;
    // 换挡断油时用 8ms 的快时间常数（"啪"地切断），平时 35ms 平滑跟随
    const tcFast = cut < 0.99 ? 0.008 : 0.035;
    this.engPre.gain.setTargetAtTime(drive, t, tcFast);

    // —— 颗粒噪声：中心跟着点火频率走，油门越大越粗 ——
    if (this.gritLvl) {
      this.gritBP.frequency.setTargetAtTime(clamp(fFire * 4.0, 210, 2200), t, 0.05);
      const gl = engineOn ? (0.10 + 0.95 * load) * (0.42 + 0.58 * rpmN) * (1 + 0.3 * nos) * gate : 0;
      this.gritLvl.gain.setTargetAtTime(gl * 0.62 * (0.3 + 0.7 * cut), t, 0.04);
    }

    // —— 动态低通：怠速 560Hz（闷而有肉）→ 全油门约 3800Hz（全开嗓），氮气再 +550Hz；Q 随负载略升（截止点共振 = 嘶哑感）——
    this.lp.frequency.setTargetAtTime(560 + rpmN * 2250 + load * 1000 + nos * 550, t, 0.045);
    this.lp.Q.setTargetAtTime(1.0 + load * 0.55, t, 0.08);

    // —— 主增益：怠速清晰可闻，全油门/氮气明显更猛；换挡断油时先掉到 ~47% ——
    const lvl = engineOn
      ? (0.47 + 0.50 * load + 0.68 * load * rpmN) * (0.35 + 0.65 * cut) * (1 + 0.06 * nos) * bounce * gate
      : 0;
    this.engGain.gain.setTargetAtTime(lvl, t, tcFast);

    // —— 高转啸叫：rpmN^1.6 × 负载，中心频率随基频上扫 ——
    this.howlBP.frequency.setTargetAtTime(420 + fFire * 3.4, t, 0.05);
    this.howlGain.gain.setTargetAtTime(
      engineOn ? Math.pow(rpmN, 1.6) * (0.22 + load * 0.85) * (1 + 0.40 * nos) * cut * 0.22 * bounce * gate : 0,
      t, 0.05);
  }

  // ────────────────────────────── 回火爆音 ──────────────────────────────

  /**
   * 排气回火 / 换挡爆音：低频气浪"砰" + 中频"啪" + 高频"啪嚓"。
   * 直接连到 bus（绕过 engGain，因此换挡断油时爆音不会被压掉）。
   * @param {number} [power=0.7] 0..1
   * @param {number} [when=0]    AudioContext 时间（0 = 立即 +2ms）
   * @param {number} [crisp=1]   0.2..1 高频"脆"的比例（滑行小回火更脆；换挡大爆音更闷更沉）
   */
  backfire(power = 0.7, when = 0, crisp = 1) {
    const ctx = this.ctx;
    if (!ctx) return;
    const t = when > 0 ? when : ctx.currentTime + 0.002;
    const p = clamp(num(power, 0.7), 0.05, 1);
    const cr = clamp(num(crisp, 1), 0.1, 1);
    const rnd = Math.random;

    // ① 低频气浪"砰"：正弦下扫
    {
      const o = ctx.createOscillator(); o.type = 'sine';
      o.frequency.setValueAtTime(86 + rnd() * 30, t);
      o.frequency.exponentialRampToValueAtTime(38, t + 0.06);
      const g = ctx.createGain();
      g.gain.setValueAtTime(0.0001, t);
      g.gain.linearRampToValueAtTime(0.85 * p, t + 0.0025);
      g.gain.exponentialRampToValueAtTime(0.0006, t + 0.085 + 0.05 * p);
      o.connect(g).connect(this.bus);
      o.start(t); o.stop(t + 0.17);
      o.onended = () => { try { g.disconnect(); } catch { /* ignore */ } };
    }
    // ② 噪声爆音（白噪 → 带通/高通，中心频率下扫 + 指数衰减）
    const burst = (freq, q, peak, decay, type = 'bandpass') => {
      if (peak <= 0.0005) return;
      const src = ctx.createBufferSource();
      if (this._white) src.buffer = this._white; else return;
      src.loop = true;
      const f = ctx.createBiquadFilter(); f.type = type; f.Q.value = q;
      f.frequency.setValueAtTime(freq, t);
      f.frequency.exponentialRampToValueAtTime(Math.max(60, freq * 0.45), t + decay);
      const g = ctx.createGain();
      g.gain.setValueAtTime(0.0001, t);
      g.gain.linearRampToValueAtTime(peak, t + 0.0018);
      g.gain.exponentialRampToValueAtTime(0.0005, t + decay);
      src.connect(f).connect(g).connect(this.bus);
      src.start(t, rnd() * 1.6); src.stop(t + decay + 0.05);
      src.onended = () => { try { g.disconnect(); } catch { /* ignore */ } };
    };
    burst(330 + rnd() * 280, 0.6, 0.95 * p * (0.62 + 0.38 * (1 - cr)), 0.065 + 0.05 * p);
    burst(1500 + rnd() * 1300, 0.7, 0.66 * p * cr, 0.028 + 0.022 * rnd());
    burst(4200, 0.5, 0.28 * p * cr, 0.016 + 0.012 * rnd(), 'highpass');
  }
}

export default EngineSound;
