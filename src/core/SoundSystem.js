/**
 * SoundSystem —— 纯 WebAudio 程序化声浪合成器（零采样文件）。
 *
 * 声部：
 *   1. 发动机：委托 EngineSound（V8 点火脉冲波表组 + 燃烧颗粒噪声 → 非对称 tanh 过载 → 排气管共振 EQ
 *      → 压缩 → 动态低通；含高转啸叫、换挡断油 + 回火爆音、收油回火、氮气增压）
 *   2. 轮胎：滑移率 / 侧偏角驱动的带通噪声（侧滑尖叫 + 滚动胎噪）
 *   3. 风噪：粉噪低通，随车速增长
 *   4. 碰撞 / 落地：由刚体速度突变检测触发的一次性金属泛音 / 低频闷响
 *   5. 提示音：ignite / checkpoint / finish / flip / drift / penalty / pop / click
 *
 * 本类不读 window / DOM，只依赖构造时传入的 AudioContext，可在无头浏览器里单独实测。
 * 输出链：各声部 → master(用户音量 × 淡入淡出) → limiter(防削波) → destination
 */

import { EngineSound } from './EngineSound.js';

const clamp = (v, a, b) => (v < a ? a : v > b ? b : v);
const num = (v, d = 0) => (typeof v === 'number' && Number.isFinite(v) ? v : d);

// 发动机物理常量（与 core/Config.js 的 VEHICLE.engine 对齐，避免循环依赖）
const ENG = { idleRpm: 800, redlineRpm: 7200, maxTorque: 620 };

// 各表面滑移噪声的音色：带通中心 / Q / 尖叫权重（沥青最锐、沙石偏闷、泥地不尖叫）
const TIRE_SURF = {
  asphalt: { f: 1180, q: 0.92, squeal: 1.00 },
  gravel:  { f: 820,  q: 0.72, squeal: 0.42 },
  dry:   { f: 1050, q: 0.80, squeal: 1.00 },
  grass: { f: 560,  q: 0.65, squeal: 0.25 },
  rock:  { f: 1550, q: 0.95, squeal: 0.85 },
  mud:   { f: 360,  q: 0.80, squeal: 0.00 },
};

export class SoundSystem {
  /**
   * @param {AudioContext} ctx 已创建（或即将 resume）的 AudioContext
   */
  constructor(ctx) {
    this.ctx = ctx;

    // —— 总输出：master → limiter（母线限制器）→ 终级软限幅 → destination ——
    this.master = ctx.createGain();
    this.master.gain.value = 0; // 初始静音，由 setLevel() 淡入，避免爆音
    const lim = this.limiter = ctx.createDynamicsCompressor();
    // 阈值 -8dB / 8:1 / 3ms 起控 / 140ms 释放：全油门时把引擎"顶到天花板上"，怠速/巡航则完全不碰
    lim.threshold.value = -8; lim.knee.value = 10; lim.ratio.value = 8;
    lim.attack.value = 0.003; lim.release.value = 0.14;
    // 终级软限幅：小信号 1:1 直通，大信号平滑饱和到 ≤ ±1/ck（ck=1.3 → 上限 0.77，实测输出峰值永不超 0.8）
    // —— 既保证任何叠加（引擎 + 回火 + 撞车）下不削波，也不像旧版 1.6 那样把高潮段多压掉 2dB
    const clip = ctx.createWaveShaper();
    const cn = 2049, cd = new Float32Array(cn), ck = 1.3;
    for (let i = 0; i < cn; i++) { const x = (i / (cn - 1)) * 2 - 1; cd[i] = Math.tanh(ck * x) / ck; }
    clip.curve = cd; clip.oversample = '4x';
    this.master.connect(lim); lim.connect(clip); clip.connect(ctx.destination);

    this._buildBuffers();
    this._buildEngine();
    this._buildTires();
    this._buildWind();
    this.sfxBus = ctx.createGain(); this.sfxBus.gain.value = 1; this.sfxBus.connect(this.master);

    // 事件检测状态
    this._prevVel = null; this._prevPos = null;
    this._lastCrash = -10; this._lastLand = -10;
  }

  // ────────────────────────────── 基础构件 ──────────────────────────────

  _gain(v = 1) { const g = this.ctx.createGain(); g.gain.value = v; return g; }

  _biquad(type, freq, q = 0.7, gainDb = 0) {
    const f = this.ctx.createBiquadFilter();
    f.type = type; f.frequency.value = freq; f.Q.value = q; f.gain.value = gainDb;
    return f;
  }

  _osc(type, freq) {
    const o = this.ctx.createOscillator();
    o.type = type; o.frequency.value = freq; o.start();
    return o;
  }

  _makeNoise(pink, seconds) {
    const ctx = this.ctx, sr = ctx.sampleRate, len = Math.floor(sr * seconds);
    const buf = ctx.createBuffer(1, len, sr), d = buf.getChannelData(0);
    if (pink) {
      // Paul Kellet 粉噪滤波：能量按 1/f 分布，听感比白噪"厚"
      let b0 = 0, b1 = 0, b2 = 0;
      for (let i = 0; i < len; i++) {
        const w = Math.random() * 2 - 1;
        b0 = 0.99765 * b0 + w * 0.0990460;
        b1 = 0.96300 * b1 + w * 0.2965164;
        b2 = 0.57000 * b2 + w * 1.0526913;
        d[i] = b0 + b1 + b2 + w * 0.1848;
      }
    } else {
      for (let i = 0; i < len; i++) d[i] = Math.random() * 2 - 1;
    }
    // 归一化到固定 RMS，便于各声部用同一套增益口径标定
    let s = 0; for (let i = 0; i < len; i++) s += d[i] * d[i];
    const rms = Math.sqrt(s / len) || 1, k = 0.30 / rms;
    for (let i = 0; i < len; i++) d[i] = clamp(d[i] * k, -1, 1);
    return buf;
  }

  _loop(buf, offset = 0) {
    const s = this.ctx.createBufferSource();
    s.buffer = buf; s.loop = true; s.start(0, offset);
    return s;
  }

  _buildBuffers() {
    this.bufWhite = this._makeNoise(false, 2.0);
    this.bufPink = this._makeNoise(true, 3.0);
  }

  // ────────────────────────────── 1) 发动机 ──────────────────────────────

  _buildEngine() {
    // 引擎声部整体委托 EngineSound（v8 点火脉冲 + 过载 + 排气管共振 + 回火爆音），
    // 这里只保留 engBus 作为引擎声（含回火）汇入 master 的总线。
    this.engBus = this._gain(1); this.engBus.connect(this.master);
    this.engine = new EngineSound(this.ctx, {
      cylinders: 8,
      idleRpm: ENG.idleRpm,
      redlineRpm: ENG.redlineRpm,
      maxTorque: ENG.maxTorque,
      pink: this.bufPink,
      white: this.bufWhite,
      out: this.engBus,
    });
  }

  _updateEngine(v, t, dt, active) {
    if (this.engine) this.engine.update(v, dt, active, t);
  }

  // ────────────────────────────── 2) 轮胎 ──────────────────────────────

  _buildTires() {
    this.srcTire = this._loop(this.bufWhite, 0.0);
    this.tireBus = this._gain(1); this.tireBus.connect(this.master);

    // 侧滑主体
    this.tireBP = this._biquad('bandpass', 1050, 0.8);
    this.tireGain = this._gain(0);
    this.srcTire.connect(this.tireBP); this.tireBP.connect(this.tireGain); this.tireGain.connect(this.tireBus);

    // 尖叫（高 Q 窄带）
    this.squealBP = this._biquad('bandpass', 2100, 5.0);
    this.squealGain = this._gain(0);
    this.srcTire.connect(this.squealBP); this.squealBP.connect(this.squealGain); this.squealGain.connect(this.tireBus);

    // 滚动胎噪（低速也有）
    this.rollLP = this._biquad('lowpass', 300, 0.5);
    this.rollGain = this._gain(0);
    this.srcTire.connect(this.rollLP); this.rollLP.connect(this.rollGain); this.rollGain.connect(this.tireBus);
  }

  _updateTires(v, t, dt, active) {
    const speed = Math.max(0, num(v.speedKmh, 0));
    const speedN = clamp(speed / 180, 0, 1.3);
    const wheels = Array.isArray(v.wheels) ? v.wheels : [];
    let skid = 0, contacts = 0;
    const counts = { asphalt: 0, gravel: 0, dry: 0, grass: 0, rock: 0, mud: 0 };

    for (const w of wheels) {
      if (!w || !w.contact) continue;
      contacts++;
      const key = counts[w.surface] !== undefined ? w.surface : 'dry';
      counts[key]++;

      const lat = Math.abs(num(w.slipAngle)); // rad，侧偏角
      const lon = Math.abs(num(w.slip));      // 纵向滑移率（空转 >0，抱死 <0）
      const latK = clamp((lat - 0.10) / 0.42, 0, 1); // >0.10rad(~6°) 起声，0.52rad(~30°) 满
      const lonK = clamp((lon - 0.25) / 1.10, 0, 1); // 25% 起声，135% 满
      skid += latK * latK * (3 - 2 * latK) * 0.90 + lonK * lonK * (3 - 2 * lonK) * 0.75;
    }

    let surfKey = 'dry', best = -1;
    for (const k in counts) if (counts[k] > best) { best = counts[k]; surfKey = k; }
    const S = TIRE_SURF[surfKey] || TIRE_SURF.dry;

    const skidN = clamp(skid / 2.2, 0, 1);          // 两轮同时大滑 ≈ 1
    const spdF = clamp(0.32 + speed / 22, 0.32, 1); // 低速烧胎也有声，高速更响
    this.tireBP.frequency.setTargetAtTime(S.f * (0.78 + speedN * 0.75), t, 0.07);
    this.tireBP.Q.setTargetAtTime(S.q, t, 0.1);
    this.tireGain.gain.setTargetAtTime(active ? skidN * spdF * 0.55 : 0, t, 0.045);

    // 尖叫：干地 / 岩石，中高速大侧滑时出现
    const squeal = active ? skidN * S.squeal * clamp((speed - 6) / 36, 0, 1) : 0;
    this.squealBP.frequency.setTargetAtTime(1850 + speedN * 1100, t, 0.1);
    this.squealGain.gain.setTargetAtTime(squeal * 0.62, t, 0.05);

    // 滚动胎噪：始终存在，随速度上升；大滑移时让位给侧滑声
    const roll = active && contacts ? Math.pow(Math.min(1, speedN), 1.15) * (1 - skidN * 0.55) : 0;
    this.rollLP.frequency.setTargetAtTime(250 + speedN * 330, t, 0.1);
    this.rollGain.gain.setTargetAtTime(roll * 0.20, t, 0.08);
  }

  // ────────────────────────────── 3) 风噪 ──────────────────────────────

  _buildWind() {
    this.srcWind = this._loop(this.bufPink, 1.13);
    this.windLP = this._biquad('lowpass', 260, 0.45);
    this.windGain = this._gain(0);
    this.srcWind.connect(this.windLP); this.windLP.connect(this.windGain); this.windGain.connect(this.master);

    this.windBP = this._biquad('bandpass', 680, 0.5);
    this.windHiGain = this._gain(0);
    this.srcWind.connect(this.windBP); this.windBP.connect(this.windHiGain); this.windHiGain.connect(this.master);
  }

  _updateWind(v, t, dt, active) {
    const speedN = clamp(num(v.speedKmh, 0) / 180, 0, 1.35);
    const k = Math.min(speedN, 1.3);
    const air = v.grounded === false ? 1.12 : 1;
    this.windLP.frequency.setTargetAtTime(220 + speedN * 1500, t, 0.1);
    this.windGain.gain.setTargetAtTime(active ? Math.pow(k, 1.7) * 0.42 * air : 0, t, 0.1);
    this.windHiGain.gain.setTargetAtTime(active ? Math.pow(k, 2.4) * 0.16 : 0, t, 0.12);
  }

  // ────────────────────────────── 5) 碰撞 / 落地 ──────────────────────────────

  _updateImpacts(v, t, dt, active) {
    const body = v.body;
    if (!body || typeof body.linvel !== 'function' || typeof body.translation !== 'function') {
      this._prevVel = null; this._prevPos = null; return;
    }
    let lv, tr;
    try { lv = body.linvel(); tr = body.translation(); } catch { return; }
    const vx = num(lv.x), vy = num(lv.y), vz = num(lv.z);
    const px = num(tr.x), py = num(tr.y), pz = num(tr.z);
    const pv = this._prevVel, pp = this._prevPos;
    this._prevVel = { x: vx, y: vy, z: vz };
    this._prevPos = { x: px, y: py, z: pz };
    if (!pv || !pp) return;

    // 传送 / 复位（R 键、出界自动复位）会造成速度瞬变：位置跳变 >4m 直接忽略并重置检测器
    if (Math.hypot(px - pp.x, py - pp.y, pz - pp.z) > 4) { this._prevVel = null; return; }
    if (!active) return;

    const dvx = vx - pv.x, dvy = vy - pv.y, dvz = vz - pv.z;
    const dvH = Math.hypot(dvx, dvz);
    // ① 撞击护栏 / 硬物：单帧水平速度突变。轮胎附着极限约 1g，>150 m/s² 只可能是碰撞
    if (dvH > 2.0 && dvH / dt > 150 && t - this._lastCrash > 0.16) {
      this._lastCrash = t;
      const power = clamp(dvH / 11, 0.22, 1);
      this.metalCrash(power);
    }

    // ② 落地：向下的速度在一帧内被地面吃掉
    if (dvy > 2.0 && vy > -2.5 && t - this._lastLand > 0.16) {
      this._lastLand = t;
      const power = clamp((dvy - 1.2) / 9, 0.15, 1);
      this.landingThump(power);
    }
  }

  // ────────────────────────────── 一次性音效 ──────────────────────────────

  /** 带包络的短噪声。sweepTo 存在时频率指数滑向该值 */
  _noiseBurst({ t0, type = 'bandpass', freq = 1000, sweepTo = 0, q = 0.8, peak = 0.3, attack = 0.003, decay = 0.1, dur = 0.3 }) {
    const ctx = this.ctx;
    const src = ctx.createBufferSource();
    src.buffer = this.bufWhite; src.loop = true;
    const f = ctx.createBiquadFilter();
    f.type = type; f.Q.value = q;
    f.frequency.setValueAtTime(Math.max(20, freq), t0);
    if (sweepTo) f.frequency.exponentialRampToValueAtTime(Math.max(20, sweepTo), t0 + Math.max(0.02, dur * 0.8));
    const g = ctx.createGain();
    g.gain.setValueAtTime(0.0001, t0);
    g.gain.linearRampToValueAtTime(Math.max(0.0002, peak), t0 + attack);
    g.gain.exponentialRampToValueAtTime(0.0005, t0 + attack + decay);
    src.connect(f).connect(g).connect(this.sfxBus);
    const off = Math.random() * 1.5;
    src.start(t0, off); src.stop(t0 + attack + decay + 0.06);
    src.onended = () => { try { g.disconnect(); } catch { /* ignore */ } };
    return g;
  }

  /** 通用短音（可滑音） */
  _blip(t0, { freq, freq2 = 0, type = 'sine', dur = 0.15, peak = 0.2, attack = 0.006, out = null }) {
    const ctx = this.ctx;
    const o = ctx.createOscillator(); o.type = type;
    o.frequency.setValueAtTime(Math.max(20, freq), t0);
    if (freq2) o.frequency.exponentialRampToValueAtTime(Math.max(20, freq2), t0 + dur);
    const g = ctx.createGain();
    g.gain.setValueAtTime(0.0001, t0);
    g.gain.linearRampToValueAtTime(peak, t0 + attack);
    g.gain.exponentialRampToValueAtTime(0.0005, t0 + dur);
    o.connect(g).connect(out || this.sfxBus);
    o.start(t0); o.stop(t0 + dur + 0.04);
    o.onended = () => { try { g.disconnect(); } catch { /* ignore */ } };
    return g;
  }

  /** 撞击护栏 / 硬物：低频闷响 + 非谐波金属泛音 + 碎裂噪声 */
  metalCrash(power = 0.6) {
    const ctx = this.ctx, t = ctx.currentTime + 0.002, rnd = Math.random;
    const p = clamp(power, 0.1, 1);

    // ① 底盘闷响（sine 下扫）
    {
      const o = ctx.createOscillator(); o.type = 'sine';
      o.frequency.setValueAtTime(104 + rnd() * 34, t);
      o.frequency.exponentialRampToValueAtTime(42, t + 0.16);
      const g = ctx.createGain();
      g.gain.setValueAtTime(0.0001, t);
      g.gain.linearRampToValueAtTime(0.58 * p, t + 0.006);
      g.gain.exponentialRampToValueAtTime(0.0006, t + 0.30);
      o.connect(g).connect(this.sfxBus);
      o.start(t); o.stop(t + 0.33);
      o.onended = () => { try { g.disconnect(); } catch { /* ignore */ } };
    }

    // ② 金属板泛音：非谐波频率比，各自衰减
    const base = 158 + rnd() * 78;
    const ratios = [1, 1.58, 2.64, 3.77, 5.43, 7.71, 10.2];
    const n = 5 + ((rnd() * 3) | 0);
    for (let i = 0; i < n; i++) {
      const o = ctx.createOscillator(); o.type = i % 2 ? 'triangle' : 'sine';
      const fr = base * ratios[i] * (0.95 + rnd() * 0.1);
      o.frequency.setValueAtTime(fr, t);
      o.frequency.exponentialRampToValueAtTime(fr * (0.90 + rnd() * 0.06), t + 0.4);
      const g = ctx.createGain();
      const pk = p * 0.25 / (1 + i * 0.55);
      const dec = 0.10 + rnd() * 0.20 + 0.20 / (1 + i * 0.5);
      g.gain.setValueAtTime(0.0001, t);
      g.gain.linearRampToValueAtTime(pk, t + 0.003);
      g.gain.exponentialRampToValueAtTime(0.0005, t + dec);
      o.connect(g).connect(this.sfxBus);
      o.start(t); o.stop(t + dec + 0.06);
      o.onended = () => { try { g.disconnect(); } catch { /* ignore */ } };
    }

    // ③ 碎裂 / 擦碰噪声
    this._noiseBurst({ t0: t, type: 'bandpass', freq: 2200, sweepTo: 850, q: 0.7, peak: 0.52 * p, attack: 0.002, decay: 0.10, dur: 0.28 });
    this._noiseBurst({ t0: t, type: 'highpass', freq: 3800, q: 0.5, peak: 0.17 * p, attack: 0.002, decay: 0.05, dur: 0.16 });
  }

  /** 落地：悬挂触底闷响 + 轮胎拍地 + 砂石飞溅 */
  landingThump(power = 0.6) {
    const ctx = this.ctx, t = ctx.currentTime + 0.002;
    const p = clamp(power, 0.1, 1);
    {
      const o = ctx.createOscillator(); o.type = 'sine';
      o.frequency.setValueAtTime(112, t);
      o.frequency.exponentialRampToValueAtTime(44, t + 0.15);
      const g = ctx.createGain();
      g.gain.setValueAtTime(0.0001, t);
      g.gain.linearRampToValueAtTime(0.72 * p, t + 0.006);
      g.gain.exponentialRampToValueAtTime(0.0006, t + 0.24);
      o.connect(g).connect(this.sfxBus);
      o.start(t); o.stop(t + 0.27);
      o.onended = () => { try { g.disconnect(); } catch { /* ignore */ } };
    }
    this._noiseBurst({ t0: t, type: 'lowpass', freq: 460, q: 0.6, peak: 0.56 * p, attack: 0.003, decay: 0.075, dur: 0.2 });
    this._noiseBurst({ t0: t + 0.008, type: 'bandpass', freq: 1700, q: 0.6, peak: 0.26 * p, attack: 0.012, decay: 0.14, dur: 0.4 });
  }

  /** 排气回火"砰/啪"（交给 EngineSound：低频气浪 + 中频爆音 + 高频脆响，与换挡爆音同一套音色） */
  _pop(t, power = 0.6) {
    if (this.engine) { this.engine.backfire(power, t, 0.9); return; }
    const p = clamp(power, 0.1, 1);
    this._noiseBurst({ t0: t, type: 'bandpass', freq: 640, q: 0.9, peak: 0.5 * p, attack: 0.002, decay: 0.05, dur: 0.14 });
    this._blip(t, { freq: 82, freq2: 52, type: 'sine', dur: 0.10, peak: 0.38 * p, attack: 0.004 });
  }

  /** 点火出发：起动机拖转 + 轰油门"轰——" */
  _ignite(t) {
    const ctx = this.ctx;
    // 起动机
    this._noiseBurst({ t0: t, type: 'bandpass', freq: 190, q: 1.4, peak: 0.30, attack: 0.005, decay: 0.09, dur: 0.16 });
    // 轰油门：锯齿波 46 → 168 → 64 Hz，经低通 + 增益包络，再叠一层失谐副音
    const build = (detune, gain) => {
      const o = ctx.createOscillator(); o.type = 'sawtooth'; o.detune.value = detune;
      o.frequency.setValueAtTime(46, t + 0.07);
      o.frequency.exponentialRampToValueAtTime(168, t + 0.35);
      o.frequency.exponentialRampToValueAtTime(64, t + 0.98);
      const g = ctx.createGain();
      g.gain.setValueAtTime(0.0001, t + 0.06);
      g.gain.linearRampToValueAtTime(0.50 * gain, t + 0.14);
      g.gain.linearRampToValueAtTime(0.62 * gain, t + 0.34);
      g.gain.exponentialRampToValueAtTime(0.0006, t + 1.08);
      return { o, g };
    };
    const lp = ctx.createBiquadFilter(); lp.type = 'lowpass'; lp.Q.value = 1.1;
    lp.frequency.setValueAtTime(480, t + 0.06);
    lp.frequency.exponentialRampToValueAtTime(2500, t + 0.35);
    lp.frequency.exponentialRampToValueAtTime(560, t + 1.0);
    const bus = ctx.createGain(); bus.gain.value = 1;
    lp.connect(bus).connect(this.sfxBus);
    for (const [det, gn] of [[0, 1], [7, 0.55]]) {
      const { o, g } = build(det, gn);
      o.connect(g).connect(lp);
      o.start(t + 0.06); o.stop(t + 1.12);
      const gg = g;
      o.onended = () => { try { gg.disconnect(); } catch { /* ignore */ } };
    }
  }

  /**
   * 事件提示音（供 HUD / 计分系统调用）。
   * 支持：'ignite' | 'checkpoint' | 'finish' | 'flip' | 'drift' | 'penalty' | 'pop' | 'click'
   * @returns {boolean} 是否识别并播放
   */
  cue(name) {
    const ctx = this.ctx;
    if (!ctx) return false;
    const t = ctx.currentTime + 0.008;
    switch (name) {
      case 'ignite': this._ignite(t); return true;
      case 'checkpoint':
        this._blip(t, { freq: 880, type: 'triangle', dur: 0.14, peak: 0.26 });
        this._blip(t + 0.085, { freq: 1318.5, type: 'triangle', dur: 0.22, peak: 0.26 });
        return true;
      case 'finish': {
        const notes = [523.25, 659.25, 783.99, 1046.5];
        notes.forEach((f, i) => {
          this._blip(t + i * 0.095, { freq: f, type: 'triangle', dur: 0.34, peak: 0.26 });
          this._blip(t + i * 0.095, { freq: f * 2, type: 'sine', dur: 0.22, peak: 0.07 });
        });
        return true;
      }
      case 'flip':
        this._noiseBurst({ t0: t, type: 'bandpass', freq: 520, sweepTo: 2800, q: 1.2, peak: 0.30, attack: 0.05, decay: 0.24, dur: 0.5 });
        this._blip(t + 0.16, { freq: 1568, type: 'triangle', dur: 0.20, peak: 0.18 });
        this._blip(t + 0.24, { freq: 2093, type: 'triangle', dur: 0.24, peak: 0.16 });
        return true;
      case 'drift':
        this._blip(t, { freq: 659.25, type: 'triangle', dur: 0.10, peak: 0.16 });
        this._blip(t + 0.07, { freq: 987.77, type: 'triangle', dur: 0.14, peak: 0.14 });
        return true;
      case 'penalty':
        this._blip(t, { freq: 196, type: 'square', dur: 0.20, peak: 0.16, attack: 0.004 });
        this._blip(t + 0.12, { freq: 146.8, type: 'square', dur: 0.26, peak: 0.16, attack: 0.004 });
        return true;
      case 'pop': this._pop(t, 0.6); return true;
      case 'click': this._blip(t, { freq: 1150, type: 'triangle', dur: 0.05, peak: 0.14, attack: 0.002 }); return true;
      default: return false;
    }
  }

  // ────────────────────────────── 主控 ──────────────────────────────

  /**
   * 主音量（含淡入淡出，单位：线性增益 0..1+）
   * @param {number} level 目标增益
   * @param {number} seconds 线性过渡时长（0 = 立即）
   */
  setLevel(level, seconds = 0.15) {
    const g = this.master.gain, t = this.ctx.currentTime;
    const target = Math.max(0, num(level, 0));
    try { g.cancelScheduledValues(t); } catch { /* ignore */ }
    if (seconds <= 0.001) { g.setValueAtTime(target, t); return; }
    g.setValueAtTime(g.value, t);
    g.linearRampToValueAtTime(target, t + seconds);
  }

  /** 当前 master 增益（调试 / 测试用） */
  get level() { return this.master.gain.value; }

  /**
   * 每帧更新全部声部。
   * @param {object} v 车辆对象（Vehicle 实例或结构等价的替身）
   * @param {number} dt 帧间隔（秒）
   * @param {boolean} active 游戏是否已开始（false 时仅保留怠速氛围，不触发撞车音效）
   */
  update(v, dt, active = true) {
    if (!v) return;
    const ctx = this.ctx;
    const t = ctx.currentTime;
    dt = clamp(num(dt, 1 / 60), 0.001, 0.1);
    this._updateEngine(v, t, dt, active);
    this._updateTires(v, t, dt, active);
    this._updateWind(v, t, dt, active);
    this._updateImpacts(v, t, dt, active);
  }
}

export default SoundSystem;
