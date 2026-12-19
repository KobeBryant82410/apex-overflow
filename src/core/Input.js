// 键盘 + 标准游戏手柄输入：区分「地面驾驶输入」和「腾空姿态输入」。
// 手柄映射遵循 W3C Standard Gamepad：左摇杆转向、RT 油门、LT 刹车、A 手刹、Y 复位、X 视角、RB 氮气。
const DEADZONE = 0.09;
const clamp = (value, min, max) => Math.max(min, Math.min(max, value));

function radialAxis(value) {
  const magnitude = Math.abs(value);
  if (magnitude <= DEADZONE) return 0;
  return Math.sign(value) * clamp((magnitude - DEADZONE) / (1 - DEADZONE), 0, 1);
}

function buttonValue(pad, index) {
  const button = pad?.buttons?.[index];
  if (!button) return 0;
  if (typeof button === 'number') return button;
  return Number(button.value) || (button.pressed ? 1 : 0);
}

export class Input {
  constructor() {
    this.keys = new Set();
    this.throttle = 0;
    this.brake = 0;
    this.steer = 0;
    this.handbrake = false;
    this.resetRequested = false;
    this.cameraRequested = false;
    this.device = 'keyboard';
    this._padButtons = new Map();
    this._padActive = false;

    // 兼容：优先 e.code（不受输入法影响），回退 e.key（部分浏览器/输入法下 code 为空）
    const KEYMAP = { w:'KeyW', a:'KeyA', s:'KeyS', d:'KeyD', ' ':'Space',
      arrowup:'ArrowUp', arrowdown:'ArrowDown', arrowleft:'ArrowLeft', arrowright:'ArrowRight',
      r:'KeyR', c:'KeyC' };
    const code = (e) => e.code || KEYMAP[(e.key || '').toLowerCase()] || e.key;
    window.addEventListener('keydown', (e) => {
      if (['KeyW','KeyA','KeyS','KeyD','Space','ArrowUp','ArrowDown','ArrowLeft','ArrowRight'].includes(code(e))) e.preventDefault();
      if (!this.keys.has(code(e))) {
        this.device = 'keyboard';
        if (code(e) === 'KeyR') this.resetRequested = true;
        if (code(e) === 'KeyC') this.cameraRequested = true;
      }
      this.keys.add(code(e));
    });
    window.addEventListener('keyup', (e) => this.keys.delete(code(e)));
    window.addEventListener('blur', () => this.keys.clear());
    window.addEventListener('gamepadconnected', (e) => {
      this._padActive = true;
      this.device = 'gamepad';
      window.dispatchEvent(new CustomEvent('apex:gamepad', { detail: { connected: true, id: e.gamepad?.id || '' } }));
    });
    window.addEventListener('gamepaddisconnected', (e) => {
      this._padActive = false;
      if (![...(navigator.getGamepads?.() || [])].some((pad) => pad && pad.connected)) {
        this.device = 'keyboard';
        window.dispatchEvent(new CustomEvent('apex:gamepad', { detail: { connected: false, id: e.gamepad?.id || '' } }));
      }
    });
  }

  _readGamepad() {
    if (typeof navigator === 'undefined' || typeof navigator.getGamepads !== 'function') return null;
    let pads;
    try { pads = navigator.getGamepads(); } catch { return null; }
    const pad = [...(pads || [])].find((item) => item && item.connected);
    if (!pad) return null;
    const steer = radialAxis(Number(pad.axes?.[0]) || 0);
    const throttle = buttonValue(pad, 7);
    const brake = buttonValue(pad, 6);
    const handbrake = buttonValue(pad, 0) > 0.45;
    const boost = buttonValue(pad, 5) > 0.45 || buttonValue(pad, 9) > 0.45;
    const buttons = {
      reset: buttonValue(pad, 3) > 0.5,
      camera: buttonValue(pad, 2) > 0.5,
    };
    for (const [name, pressed] of Object.entries(buttons)) {
      const was = this._padButtons.get(name) || false;
      if (pressed && !was) {
        if (name === 'reset') this.resetRequested = true;
        if (name === 'camera') this.cameraRequested = true;
      }
      this._padButtons.set(name, pressed);
    }
    const active = Math.abs(steer) > 0.02 || throttle > 0.03 || brake > 0.03 || handbrake || boost || buttons.reset || buttons.camera;
    if (active) {
      this.device = 'gamepad';
      this._padActive = true;
    }
    return { steer, throttle, brake, handbrake, boost, active, id: pad.id || 'Gamepad' };
  }

  sample(dt, grounded) {
    const k = this.keys;
    const pad = this._readGamepad();
    const keyThrottle = (k.has('KeyW') || k.has('ArrowUp')) ? 1 : 0;
    const keyBrake = (k.has('KeyS') || k.has('ArrowDown')) ? 1 : 0;
    const keySteer = ((k.has('KeyD') || k.has('ArrowRight')) ? 1 : 0) - ((k.has('KeyA') || k.has('ArrowLeft')) ? 1 : 0);
    const rawThrottle = clamp(Math.max(keyThrottle, pad?.throttle || 0), 0, 1);
    const rawBrake = clamp(Math.max(keyBrake, pad?.brake || 0), 0, 1);
    const rawSteer = clamp(Math.abs(pad?.steer || 0) > 0.02 ? pad.steer : keySteer, -1, 1);
    const rawHandbrake = k.has('Space') || !!pad?.handbrake;
    const rawBoost = k.has('ShiftLeft') || k.has('ShiftRight') || !!pad?.boost;

    if (grounded) {
      this.throttle += Math.sign(rawThrottle - this.throttle) * Math.min(Math.abs(rawThrottle - this.throttle), dt * 4.5);
      this.brake += Math.sign(rawBrake - this.brake) * Math.min(Math.abs(rawBrake - this.brake), dt * 6.0);
      this.steer += Math.sign(rawSteer - this.steer) * Math.min(Math.abs(rawSteer - this.steer), dt * 10.0);
    } else {
      // 腾空时保留油门/刹车作为俯仰输入，转向作为横滚输入
      this.throttle = rawThrottle;
      this.brake = rawBrake;
      this.steer = rawSteer;
    }
    this.handbrake = rawHandbrake;
    return {
      throttle: this.throttle,
      brake: this.brake,
      steer: this.steer,
      // 氮气「按住」状态（Abilities.update 读取）：按住 Shift 期间为 true，就绪即自动点火
      boost: rawBoost,
      // 刹车优先：S 后仰做后空翻；同时按 W 不再抵消（原实现 W/S 抵消导致后空翻不可达）
      airPitch: rawBrake > 0 ? 1 : (rawThrottle > 0 ? -1 : 0),
      airRoll: rawSteer,
      handbrake: this.handbrake,
      device: this.device,
    };
  }

  consumeReset() { const v = this.resetRequested; this.resetRequested = false; return v; }
  consumeCamera() { const v = this.cameraRequested; this.cameraRequested = false; return v; }
}
