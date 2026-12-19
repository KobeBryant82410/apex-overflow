/**
 * GameAudio —— 游戏音效门面（生命周期 / 自动播放解锁 / 主音量与静音 / 遥测读取）。
 * 具体发声由 SoundSystem（纯 WebAudio 程序化合成，零采样文件）完成。
 *
 * 接线方式（main.js）：
 *   const audio = new GameAudio();          // 构造时不创建 AudioContext（不触发自动播放告警）
 *   // beginGame / restartBtn:  audio.start();   // 创建/恢复 AudioContext、淡入、点火音
 *   // 每帧:                    audio.update(vehicle);
 *   // 可选: audio.stop() / audio.setMuted(true) / audio.setVolume(0.6) / audio.cue('checkpoint')
 *
 * 设计要点（上一版"没声音"的根因修复）：
 *   1. 旧版引擎三路振荡器经 500~2000Hz 低通后总增益只有 0.05~0.18 × master 0.55，
 *      怠速基频又是 26Hz 的次低频 —— 笔记本/普通音箱根本发不出声，实测约 -45dBFS。
 *      新版：tanh 软削波产生丰富谐波 + 动态低通（460~4200Hz）+ 进气噪声 + 高转啸叫，
 *      实测怠速 RMS≈-22dBFS、全油门≈-13dBFS（见 tests/_audio_probe.mjs）。
 *   2. 旧版只在 beginGame/restart 里 start()，且首次创建 ctx 时从不显式 resume()；
 *      若浏览器把它创建成 suspended（Safari/省电模式/自动播放策略），之后永远静音。
 *      新版：每次 start/update 都检查 state 并限频 resume；任何 pointerdown/keydown/touchstart
 *      都会触发 unlock()；ctx.onstatechange 在恢复后自动重新淡入。
 *   3. 旧版没有淡入淡出（直接给 gain 设值易爆音）、没有主音量/静音、后台标签页不处理。
 *      新版：setLevel 线性淡入淡出；M 键切换静音；音量/静音写入 localStorage；
 *      visibilitychange 隐藏时淡出并 suspend，回来时 resume 并淡入。
 *   4. 旧版不检测碰撞；新版通过刚体速度突变触发挥栏金属撞击声与落地闷响（含传送复位误判过滤）。
 */

import { SoundSystem } from './SoundSystem.js';

const STORAGE_KEY = 'apex.audio.v1';
const clamp = (v, a, b) => (v < a ? a : v > b ? b : v);
const num = (v, d = 0) => (typeof v === 'number' && Number.isFinite(v) ? v : d);

export class GameAudio {
  /**
   * @param {object} [options]
   * @param {number} [options.volume=0.8]  主音量 0..1
   * @param {boolean} [options.muted=false] 初始静音
   * @param {boolean} [options.autoUnlock=true] 首次交互自动创建/恢复 AudioContext（开场怠速氛围）
   * @param {boolean} [options.hotkey=true]  M 键切换静音
   * @param {string} [options.storageKey='apex.audio.v1'] 偏好持久化键名（null 关闭持久化）
   */
  constructor(options = {}) {
    this.options = { volume: 0.8, muted: false, autoUnlock: true, hotkey: true, storageKey: STORAGE_KEY, ...options };

    this.ctx = null;
    this.synth = null;
    this.started = false;     // 外部调用过 start()（或检测到车已在行驶）
    this.muted = false;
    this.volume = 0.8;
    this.ctxState = 'none';
    this.lastError = null;

    this._engaged = false;        // 已进入完整声场（已淡入到 volume）
    this._pendingEngage = null;   // 等 ctx 恢复后要执行的 engage（携带是否播点火音）
    this._ignitedAt = -1e9;       // 上次点火音时刻（performance.now 秒），防抖
    this._lastT = 0;
    this._resumeAt = 0;
    this._suspendTimer = 0;
    this._failed = false;
    this._warned = false;
    this._gesturesArmed = false;
    this._disposed = false;

    this._onGesture = () => { if (!this._disposed) this.unlock(); };
    this._onKeyDown = (e) => this._hotkey(e);
    this._onVisibility = () => this._visibility();

    this._loadPrefs();
    this.volume = clamp(this.volume, 0, 1);

    if (typeof window !== 'undefined') {
      window.__audio = this; // 调试 / 自动化测试入口（与 window.__game 同级）
      this._armGestures(true);
      if (this.options.hotkey) window.addEventListener('keydown', this._onKeyDown);
      if (typeof document !== 'undefined') document.addEventListener('visibilitychange', this._onVisibility);
    }
  }

  // ────────────────────────────── 公共 API ──────────────────────────────

  /**
   * 开始/恢复游戏音效（在「点击开始 / 按键开始 / 重开」的用户手势里调用）。
   * 首次调用会创建 AudioContext、淡入并播放点火轰鸣；重复调用只会 resume + 再次点火（1.5s 防抖）。
   */
  start() {
    this.started = true;
    const ctx = this._ensureCtx();
    if (!ctx || this._disposed) return;

    const now = this._now();
    const ignite = now - this._ignitedAt > 1.5;
    if (ignite) this._ignitedAt = now;

    if (ctx.state === 'running') {
      this._engage(ignite);
      return;
    }
    // 还没 running（极少见：手势上下文已丢失或浏览器异步恢复）：挂起意图并立刻尝试 resume
    this._pendingEngage = ignite;
    this._resume();
  }

  /**
   * 每帧调用（可传 dt，省略时用 performance.now 自算）。不在 AudioContext 上做任何耗时操作。
   * @param {object} vehicle Vehicle 实例（读 engineRpm/engineTorque/engineFuel/speedKmh/gear/wheels/body）
   * @param {number} [dt] 帧间隔（秒）
   */
  update(vehicle, dt) {
    if (!vehicle || this._disposed) return;
    const ctx = this.ctx;
    if (!ctx || !this.synth) return;
    const now = this._now();
    const dtReal = this._lastT ? clamp(now - this._lastT, 0.001, 0.1) : clamp(num(dt, 1 / 60), 0.001, 0.1);
    this._lastT = now;

    if (ctx.state !== 'running') {
      // 被浏览器挂起（切后台回来 / 自动播放策略）：限频尝试恢复；恢复后 onstatechange → _onRunning 会淡入
      if (now - this._resumeAt > 0.4) { this._resumeAt = now; this._resume(); }
      return;
    }

    // 容错：若外部漏调 start()，只要车真的在行驶/给油，就自动进入完整声场
    if (!this.started) {
      const thr = Math.abs(num(vehicle._lastControls?.throttle, 0));
      if (num(vehicle.speedKmh, 0) > 4 || thr > 0.08) this.started = true;
    }
    const active = this.started;
    if (active && !this._engaged) this._engage(false);

    try {
      this.synth.update(vehicle, dtReal, active);
    } catch (err) {
      if (!this._warned) { this._warned = true; console.warn('[audio] update failed:', err); }
    }
  }

  /** 淡出并回到未开始状态（暂停菜单/结算界面可调用；再调 start() 会重新淡入+点火） */
  stop() {
    this.started = false;
    this._engaged = false;
    this._pendingEngage = null;
    if (this.synth && this.ctx) this.synth.setLevel(0, 0.22);
  }

  /** 静音开关。返回设置后的状态 */
  setMuted(m) {
    const next = !!m;
    if (next === this.muted) return this.muted;
    this.muted = next;
    this._applyLevel(0.06);
    this._savePrefs();
    this._emit();
    return this.muted;
  }

  toggleMute() { return this.setMuted(!this.muted); }
  isMuted() { return this.muted; }

  /** 主音量 0..1（静音时也会记忆该值） */
  setVolume(v) {
    const next = clamp(num(v, this.volume), 0, 1);
    if (next === this.volume) return this.volume;
    this.volume = next;
    this._applyLevel(0.06);
    this._savePrefs();
    this._emit();
    return this.volume;
  }

  getVolume() { return this.volume; }

  /** 事件提示音：'ignite' | 'checkpoint' | 'finish' | 'flip' | 'drift' | 'penalty' | 'pop' | 'click' */
  cue(name) {
    if (!this.synth || !this.ctx || this.muted) return false;
    if (this.ctx.state !== 'running') return false;
    try { return this.synth.cue(name); } catch { return false; }
  }

  /** 状态快照（HUD / 测试 / 调试用） */
  getState() {
    return {
      created: !!this.ctx,
      ctxState: this.ctx ? this.ctx.state : 'none',
      started: this.started,
      engaged: this._engaged,
      muted: this.muted,
      volume: this.volume,
      level: this.synth ? +this.synth.level.toFixed(3) : 0,
      error: this.lastError ? String(this.lastError.message || this.lastError) : null,
    };
  }

  /** 在当前用户手势内解锁音频（幂等）。返回 Promise<boolean>：ctx 是否已在运行 */
  unlock() {
    const ctx = this._ensureCtx();
    if (!ctx) return Promise.resolve(false);
    if (ctx.state === 'running') { this._onRunning(); return Promise.resolve(true); }
    return this._resume();
  }

  /** 彻底释放：关闭 AudioContext、解绑监听（切换场景/热更新时用） */
  dispose() {
    if (this._disposed) return;
    this._disposed = true;
    clearTimeout(this._suspendTimer);
    this._armGestures(false);
    if (typeof window !== 'undefined') window.removeEventListener('keydown', this._onKeyDown);
    if (typeof document !== 'undefined') document.removeEventListener('visibilitychange', this._onVisibility);
    try { if (this.ctx && this.ctx.state !== 'closed') this.ctx.close(); } catch { /* ignore */ }
    this.ctx = null; this.synth = null;
  }

  // ────────────────────────────── 内部：生命周期 ──────────────────────────────

  _now() { return (typeof performance !== 'undefined' ? performance.now() : Date.now()) / 1000; }

  /** 创建 AudioContext + SoundSystem（只创建一次；失败则熔断不再重试） */
  _ensureCtx() {
    if (this.ctx) return this.ctx;
    if (this._failed || this._disposed) return null;
    const Ctor = typeof window !== 'undefined' && (window.AudioContext || window.webkitAudioContext);
    if (!Ctor) { this._failed = true; this.lastError = new Error('WebAudio unsupported'); return null; }
    try {
      const ctx = new Ctor({ latencyHint: 'interactive' });
      this.ctx = ctx;
      this.ctxState = ctx.state;
      this.synth = new SoundSystem(ctx);
      this.synth.setLevel(0, 0);
      ctx.onstatechange = () => {
        this.ctxState = ctx.state;
        if (ctx.state === 'running') this._onRunning();
        else if (ctx.state === 'suspended' && this._engaged) this._armGestures(true);
      };
      if (ctx.state === 'running') this._onRunning();
      else this._armGestures(true);
    } catch (e) {
      this._failed = true; this.lastError = e; this.ctx = null; this.synth = null;
      if (typeof console !== 'undefined') console.warn('[audio] init failed:', e);
      return null;
    }
    return this.ctx;
  }

  /** 尝试 resume；成功后走 _onRunning 统一处理淡入 */
  _resume() {
    const ctx = this.ctx;
    if (!ctx) return Promise.resolve(false);
    if (ctx.state === 'running') { this._onRunning(); return Promise.resolve(true); }
    try {
      return Promise.resolve(ctx.resume()).then(() => {
        if (ctx.state === 'running') { this._onRunning(); return true; }
        return false;
      }).catch((e) => { this.lastError = e; return false; });
    } catch (e) {
      this.lastError = e;
      return Promise.resolve(false);
    }
  }

  /** ctx 进入 running：若有点火待办则 engage，否则按当前状态淡入（默认 50% 的开场怠速氛围） */
  _onRunning() {
    const ctx = this.ctx;
    if (!ctx) return;
    this.ctxState = ctx.state;
    this._resumeAt = 0;
    this._armGestures(false);
    if (this._pendingEngage !== null) {
      const ignite = this._pendingEngage;
      this._pendingEngage = null;
      this._engage(ignite);
    } else {
      this._applyLevel(0.3);
    }
  }

  /** 进入完整声场：淡入到 volume，并（可选）播放点火轰鸣 */
  _engage(ignite) {
    if (!this.synth || !this.ctx) return;
    if (this.ctx.state !== 'running') { this._pendingEngage = ignite; return; }
    const was = this._engaged;
    this._engaged = true;
    this._applyLevel(was ? 0.18 : 0.32);
    if (ignite) {
      try { this.synth.cue('ignite'); } catch { /* ignore */ }
    }
  }

  /** 按 muted / engaged 计算并施加 master 目标电平 */
  _applyLevel(sec = 0.15) {
    if (!this.synth) return;
    this._applyLevelTo(this.muted ? 0 : this.volume * (this._engaged ? 1 : 0.5), sec);
  }

  _applyLevelTo(level, sec) {
    if (!this.synth) return;
    try { this.synth.setLevel(level, sec); } catch { /* ignore */ }
  }

  // ────────────────────────────── 内部：输入 / 可见性 / 偏好 ──────────────────────────────

  _armGestures(on) {
    if (typeof window === 'undefined') return;
    if (!!on === this._gesturesArmed) return;
    this._gesturesArmed = !!on;
    const opt = { capture: true, passive: true };
    const events = ['pointerdown', 'mousedown', 'touchstart', 'keydown'];
    if (on) {
      if (!this.options.autoUnlock) return;
      for (const ev of events) window.addEventListener(ev, this._onGesture, opt);
    } else {
      for (const ev of events) window.removeEventListener(ev, this._onGesture, opt);
    }
  }

  _hotkey(e) {
    if (e.code !== 'KeyM' || e.repeat || e.ctrlKey || e.metaKey || e.altKey) return;
    const tag = e.target && e.target.tagName;
    if (tag === 'INPUT' || tag === 'TEXTAREA' || tag === 'SELECT' || (e.target && e.target.isContentEditable)) return;
    this.toggleMute();
  }

  _visibility() {
    if (typeof document === 'undefined' || !this.ctx) return;
    const hidden = document.hidden;
    clearTimeout(this._suspendTimer);
    if (hidden) {
      this._applyLevelTo(0, 0.08);
      this._suspendTimer = setTimeout(() => {
        if (document.hidden && this.ctx && this.ctx.state === 'running') {
          try { this.ctx.suspend(); } catch { /* ignore */ }
        }
      }, 240);
    } else if (this.ctx.state !== 'running') {
      this._resume().then((ok) => { if (ok) this._applyLevel(0.3); });
    } else {
      this._applyLevel(0.3);
    }
  }

  _loadPrefs() {
    let vol = this.options.volume, muted = this.options.muted;
    const key = this.options.storageKey;
    if (key) {
      try {
        const raw = window.localStorage.getItem(key);
        if (raw) {
          const p = JSON.parse(raw);
          if (typeof p.volume === 'number' && Number.isFinite(p.volume)) vol = p.volume;
          if (typeof p.muted === 'boolean') muted = p.muted;
        }
      } catch { /* 隐私模式 / file:// 下可能禁用 localStorage，忽略 */ }
    }
    this.volume = vol; this.muted = muted;
  }

  _savePrefs() {
    const key = this.options.storageKey;
    if (!key) return;
    try { window.localStorage.setItem(key, JSON.stringify({ volume: this.volume, muted: this.muted })); } catch { /* ignore */ }
  }

  /** 广播状态变化：HUD 可以监听 window 的 'apex:audio' 事件同步静音按钮 */
  _emit() {
    if (typeof window === 'undefined' || typeof CustomEvent === 'undefined') return;
    try { window.dispatchEvent(new CustomEvent('apex:audio', { detail: this.getState() })); } catch { /* ignore */ }
  }
}

export { SoundSystem };
export default GameAudio;
