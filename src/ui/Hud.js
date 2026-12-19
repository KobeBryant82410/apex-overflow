import { VEHICLE, SURFACES, START } from '../core/Config.js';
import { CHECKPOINTS, finishPos } from '../world/TrackSpec.js';

const $ = (id) => document.getElementById(id);
const clamp = (v, a, b) => Math.max(a, Math.min(b, v));
const NS = 'http://www.w3.org/2000/svg';

const SPD_MAX = 240;                       // 速度表量程 km/h
const RPM_MAX = 8000;                      // 转速表量程（红区 6000–7200，表盘留余量到 8000）
const SHIFT_LEDS = 10;                     // GT7 Datalogger：10-LED 换挡灯带
const SHIFT_START = 0.55;                  // 从红线 55% 起填（低于此熄灭，点亮才有信息量）
const SHIFT_END = 0.98;                    // 98% 处填满，留余量给「限转闪烁」这一独立事件
const SHIFT_FLASH = 0.95;                  // ≥95% 红线：全部灯以 440ms 周期闪烁
const FUEL_LOW = 0.15;                     // GT7：低于 15% 进入低油量告警
// ── 燃油读数防抖（修复「油量数字一直乱跳」）────────────────────────────
// 旧实现每帧 `vehicle.fuel.toFixed(1)`：全油门时油耗约 0.3~0.4 L/s，小数位每秒变数次，
// 怠速/收油时又骤停 → 读数像随机跳动。现在三层防抖：
//   ① 读数取整到整升（每次变化恰好 ±1 L，符合真车油表习惯）；
//   ② 读数最短刷新间隔 FUEL_TEXT_DWELL（无论油耗多快，最多 2 次/秒，step 式下跳）；
//   ③ 油量条不再按 12 段硬切，而是用一阶平滑滑向真实油量（只滑不跳）。
const FUEL_TEXT_DWELL = 0.5;               // s：读数两次变化的最短间隔
const FUEL_BAR_TAU = 0.32;                 // s：油量条一阶平滑时间常数
const FUEL_BAR_SNAP = 0.08;                // 目标与显示差 > 8% 视为重置/补油：立即吸附，不做慢过渡

// 二阶弹簧-阻尼指针模型（参考 ddrayne/canvas-gauge 与仪表 HMI 实践）。
// 半隐式欧拉 + 120Hz 固定步长 accumulator，帧率无关且带轻微机械超调。
class NeedlePhysics {
  constructor(stiffness, damping) {
    this.k = stiffness; this.c = damping;
    this.value = 0; this.target = 0; this.velocity = 0; this._acc = 0;
  }
  setTarget(v, immediate = false) {
    this.target = clamp(v, 0, 1);
    if (immediate) { this.value = this.target; this.velocity = 0; this._acc = 0; }
  }
  step(dt) {
    const h = 1 / 120;
    this._acc += Math.min(dt, 0.05);
    let steps = 0;
    while (this._acc >= h && steps < 8) {
      // acceleration = stiffness*(target-angle) - damping*velocity
      const a = this.k * (this.target - this.value) - this.c * this.velocity;
      this.velocity += a * h;
      this.value += this.velocity * h;
      this._acc -= h; steps++;
    }
  }
}

function fmtTime(s) {
  const m = Math.floor(s / 60), sec = s - m * 60;
  return `${String(m).padStart(2, '0')}:${sec.toFixed(1).padStart(4, '0')}`;
}

// 表盘极坐标：f=0 → 左下（7:30），f=1 → 右下（4:30），顺时针扫过 270°
function polar(r, f) {
  const a = (-135 + 270 * clamp(f, 0, 1)) * Math.PI / 180;
  return [86 + Math.sin(a) * r, 86 - Math.cos(a) * r];
}
function arcPath(r, f0, f1) {
  const [x0, y0] = polar(r, f0), [x1, y1] = polar(r, f1);
  const large = (f1 - f0) * 270 > 180 ? 1 : 0;
  return `M ${x0.toFixed(2)} ${y0.toFixed(2)} A ${r} ${r} 0 ${large} 1 ${x1.toFixed(2)} ${y1.toFixed(2)}`;
}

export class Hud {
  constructor(terrain) {
    this.terrain = terrain;
    this.el = {
      time: $('time'), score: $('score'), cp: $('cp'), penalty: $('penalty'),
      speed: $('speed'), rpm: $('rpm'), gear: $('gear'), accel: $('accel'),
      fuel: $('fuel'), fuelBar: $('fuelBar'), fuelLamp: $('fuelLamp'),
      cluster: $('dashCluster'),
      gearHint: $('gearHint'), surf: $('surf'), surfDot: $('surfDot'),
      spdNeedle: $('spdNeedle'), rpmNeedle: $('rpmNeedle'),
      spdArc: $('spdArc'), rpmArc: $('rpmArc'), rpmMini: $('rpmMini'),
      toast: $('toast'), toastBig: $('toastBig'), toastSub: $('toastSub'),
      combo: $('combo'), comboX: $('comboX'), progress: $('progress'),
      minimap: $('minimap'), startOverlay: $('startOverlay'), endOverlay: $('endOverlay'),
      finalScore: $('finalScore'), finalStyle: $('finalStyle'),
      finalTime: $('finalTime'), finalBonus: $('finalBonus'),
    };
    this.ctx = this.el.minimap.getContext('2d');
    this.toastTimer = 0;
    this._penaltyFlash = 0;
    this._lastPenalty = 0;
    // 燃油显示状态（防抖）：显示值 / 刷新节流计时 / 油量条平滑值 / 低油量迟滞
    this._fuelShown = null;
    this._fuelDwell = 0;
    this._fuelBarShown = null;
    this._fuelBarW = '';
    this._fuelLow = false;
    // 仪表状态缓存：只在状态翻转时写 class，避免每帧触碰 DOM
    this._hot = false;
    this._boosting = false;
    this._lastGearText = null;
    this.el.progress.innerHTML = CHECKPOINTS.map(() => '<i></i>').join('');
    // canvas-gauge 预设：rpm 150/16、speed 120/18（略欠阻尼，机械感强）
    this.needles = { rpm: new NeedlePhysics(150, 16), spd: new NeedlePhysics(120, 18) };
    this._buildGauges();
    this._buildShiftLights();
  }

  // ── 静态仪表刻度：多层刻度 + 数字 + 红区弧 ───────────────────────
  _buildGauges() {
    const specs = [
      {
        needleId: 'rpmNeedle', labels: [0, 1000, 2000, 3000, 4000, 5000, 6000, 7000, 8000],
        redFrom: 6000 / RPM_MAX, redTo: VEHICLE.engine.redlineRpm / RPM_MAX,
        label: (v) => String(v / 1000),
      },
      {
        needleId: 'spdNeedle', labels: [0, 40, 80, 120, 160, 200, 240],
        label: (v) => String(v),
      },
    ];
    for (const spec of specs) {
      const needle = $(spec.needleId);
      const svg = needle?.closest('svg');
      // 紧凑遥测舱的迷你表环（44px/38px）不再叠加密集刻度与数字：缩到该尺寸只会糊成一团
      if (!svg || svg.dataset.compact === '1') continue;
      const g = document.createElementNS(NS, 'g');
      const N = spec.labels.length - 1;
      const total = N * 3; // 每个大格细分 3 小格

      // 细刻度 + 粗刻度
      for (let i = 0; i <= total; i++) {
        const f = i / total;
        const major = i % 3 === 0;
        const [x1, y1] = polar(major ? 58 : 61, f);
        const [x2, y2] = polar(major ? 70 : 66, f);
        const line = document.createElementNS(NS, 'line');
        line.setAttribute('x1', x1.toFixed(2)); line.setAttribute('y1', y1.toFixed(2));
        line.setAttribute('x2', x2.toFixed(2)); line.setAttribute('y2', y2.toFixed(2));
        line.setAttribute('stroke', major ? '#dce8f5' : '#7a8fa6');
        line.setAttribute('stroke-opacity', major ? '.95' : '.55');
        line.setAttribute('stroke-width', major ? '2.1' : '1');
        g.appendChild(line);
      }
      // 等宽数字
      spec.labels.forEach((val, i) => {
        const f = i / N;
        const [x, y] = polar(45, f);
        const t = document.createElementNS(NS, 'text');
        t.setAttribute('x', x.toFixed(2)); t.setAttribute('y', y.toFixed(2));
        t.setAttribute('text-anchor', 'middle'); t.setAttribute('dominant-baseline', 'middle');
        t.setAttribute('font-family', 'Consolas, monospace');
        t.setAttribute('font-size', '10'); t.setAttribute('font-weight', '700');
        t.setAttribute('fill', spec.redFrom != null && f >= spec.redFrom ? '#ff6a5e' : '#a9bdd2');
        t.textContent = spec.label(val);
        g.appendChild(t);
      });
      // 转速红区：实心红段 + 外侧细红带 + 超转暗红段
      if (spec.redFrom != null) {
        for (const band of [
          { r: 72, from: spec.redFrom, to: spec.redTo, color: '#ff3b30', w: 7, o: '.9' },
          { r: 72, from: spec.redTo, to: 1, color: '#5c1712', w: 7, o: '.9' },
          { r: 79, from: spec.redFrom, to: spec.redTo, color: '#ff3b30', w: 2, o: '.75' },
        ]) {
          const p = document.createElementNS(NS, 'path');
          p.setAttribute('d', arcPath(band.r, band.from, band.to));
          p.setAttribute('fill', 'none');
          p.setAttribute('stroke', band.color);
          p.setAttribute('stroke-width', String(band.w));
          p.setAttribute('stroke-opacity', band.o);
          g.appendChild(p);
        }
      }
      // 刻度组插在指针之前，保证指针始终在最上层
      svg.insertBefore(g, needle);
    }
  }

  _buildShiftLights() {
    const box = $('shiftLights');
    if (!box) return;
    box.innerHTML = Array.from({ length: SHIFT_LEDS }, () => '<i></i>').join('');
    this.shiftLights = [...box.children];
    this.shiftBox = box;
  }

  startGame() { this.el.startOverlay.classList.add('hidden'); document.body.classList.add('playing'); }
  showResult(s) {
    this.el.finalScore.textContent = s.total.toLocaleString();
    this.el.finalStyle.textContent = Math.round(s.style).toLocaleString();
    this.el.finalTime.textContent = `${(s.elapsed + s.timePenalty).toFixed(1)}s`;
    this.el.finalBonus.textContent = Math.round(s.timeBonus).toLocaleString();
    this.el.endOverlay.classList.remove('hidden');
  }
  restart() {
    this.el.endOverlay?.classList.add('hidden');
    // 重开时指针归零瞬移，避免带着上一局的弹簧速度扫针
    this.needles.spd.setTarget(0, true);
    this.needles.rpm.setTarget(0, true);
    this._lastPenalty = 0; this._penaltyFlash = 0;
    // 燃油显示状态清零：补满油后首帧直接显示满箱，不从上一次的残值开始爬
    this._fuelShown = null;
    this._fuelDwell = 0;
    this._fuelBarShown = null;
    this._fuelBarW = '';
    this._fuelLow = false;
    this._lastGearText = null;
  }

  setEffects(fx) { this.effects = fx; }

  showToast(title, sub, warning = false) {
    if (this.effects) {
      // 根据标题内容自动分类到 SOTA 动效类型
      const type = warning ? 'warning' : /DRIFT|漂移|空翻|ROLL|FLIP/i.test(title) ? 'trick'
        : /CHECKPOINT|检查点/i.test(title) ? 'checkpoint' : 'trick';
      this.effects.showToast(title, sub, type);
      return;
    }
    this.el.toastBig.textContent = title;
    this.el.toastSub.textContent = sub;
    this.el.toast.classList.toggle('warning', warning);
    // 颜色保留在 JS 里设置，兼容外部可能的自定制；warning 同时由 CSS 类接管
    this.el.toastBig.style.color = warning ? '#ff3b30' : '#ffb020';
    this.el.toast.classList.add('show');
    this.toastTimer = warning ? 1.8 : 1.5;
  }

  update(dt, vehicle, scoring) {
    const e = this.el;
    if (this.toastTimer > 0) {
      this.toastTimer -= dt;
      if (this.toastTimer <= 0) e.toast.classList.remove('show');
    }

    e.time.textContent = fmtTime(scoring.elapsed + scoring.timePenalty);
    e.score.textContent = Math.max(0, Math.round(scoring.style + scoring.timeBonus - scoring.penalty)).toLocaleString();
    e.cp.textContent = `${scoring.cpIndex} / ${CHECKPOINTS.length}`;
    e.penalty.textContent = Math.round(scoring.penalty).toLocaleString();
    // 罚分只在增加的瞬间闪现红色提示，不常驻
    if (scoring.penalty > this._lastPenalty + 0.01) this._penaltyFlash = 2.4;
    this._lastPenalty = scoring.penalty;
    this._penaltyFlash = Math.max(0, this._penaltyFlash - dt);
    e.penalty.parentElement?.classList.toggle('hot', this._penaltyFlash > 0);

    const kmh = clamp(vehicle.speedKmh, 0, SPD_MAX);
    // 数字读数保持遥测速率直读，不做缓动（HMI 原则：数值不欺骗）
    e.speed.textContent = Math.round(kmh);
    e.rpm.textContent = (vehicle.engineRpm / 1000).toFixed(1);
    const gearText = vehicle.reverse ? 'R' : (vehicle.speedKmh < 2 && vehicle.engineRpm < 1100 ? 'N' : String(vehicle.gear + 1));
    if (gearText !== this._lastGearText) {
      const first = this._lastGearText === null;
      this._lastGearText = gearText;
      e.gear.textContent = gearText;
      // 换挡瞬间给挡位徽章一个短促的「弹一下 + 提亮」反馈（Web Animations，不触发重排）
      if (!first && typeof e.gear.animate === 'function') {
        e.gear.animate(
          [{ transform: 'scale(1.16)', filter: 'brightness(1.65)' }, { transform: 'scale(1)', filter: 'brightness(1)' }],
          { duration: 240, easing: 'cubic-bezier(.16,.84,.3,1)' },
        );
      }
    }
    // GT7 式降挡建议：只在发动机低于降挡阈值且仍有可降挡位时出现
    const suggestDown = !vehicle.reverse && gearText !== 'N' && vehicle.gear > 0 &&
      vehicle.engineRpm < VEHICLE.engine.shiftDownRpm && kmh > 12;
    if (e.gearHint) {
      e.gearHint.textContent = suggestDown ? `→${vehicle.gear}` : '';
      e.gearHint.classList.toggle('show', suggestDown);
    }
    e.accel.textContent = vehicle.accel.toFixed(1);

    const fSpeed = kmh / SPD_MAX, fRpm = clamp(vehicle.engineRpm / RPM_MAX, 0, 1);
    // 指针走弹簧-阻尼物理；弧与细条是「量」不是「针」，直接跟随遥测值
    this.needles.spd.setTarget(fSpeed);
    this.needles.rpm.setTarget(fRpm);
    this.needles.spd.step(dt);
    this.needles.rpm.step(dt);
    const deg = (f) => -135 + 270 * clamp(f, 0, 1);
    e.spdNeedle.style.transform = `rotate(${deg(clamp(this.needles.spd.value, 0, 1))}deg)`;
    e.rpmNeedle.style.transform = `rotate(${deg(clamp(this.needles.rpm.value, 0, 1))}deg)`;
    e.spdArc.setAttribute('stroke-dasharray', `${452 * fSpeed} 452`);
    e.rpmArc.setAttribute('stroke-dasharray', `${452 * fRpm} 452`);
    e.rpmMini.style.width = `${fRpm * 100}%`;

    // GT7 Datalogger 规范：10 灯，红线 55%→98% 绿→琥珀→红；≥95% 全部闪烁
    const ratio = vehicle.engineRpm / VEHICLE.engine.redlineRpm;
    const hot = ratio >= SHIFT_FLASH;
    if (this.shiftLights) {
      const lit = Math.round(clamp((ratio - SHIFT_START) / (SHIFT_END - SHIFT_START), 0, 1) * SHIFT_LEDS);
      const n = this.shiftLights.length;
      this.shiftLights.forEach((lamp, i) => {
        lamp.className = i >= lit ? '' : (i >= n - 3 ? 'red' : (i >= n - 6 ? 'warn' : 'on'));
      });
      this.shiftBox?.classList.toggle('flash', hot);
      // 紧凑舱：逼近红线时转速数字同步变红，与换挡灯带闪烁同一阈值
      e.rpm.classList.toggle('red', hot);
    }
    // 表环 / 面板随状态「活」起来：红线时转速弧+面板边缘转红，氮气加速时面板边缘转橙
    e.rpmArc?.classList.toggle('red', hot);
    e.cluster?.classList.toggle('hot', hot);
    const boosting = !!(vehicle.boost && vehicle.boost.active);
    if (boosting !== this._boosting) { this._boosting = boosting; e.cluster?.classList.toggle('boost', boosting); }

    // ── 燃油显示（防抖版，详见文件顶部常量注释）────────────────────────
    const fuelLiters = Number.isFinite(vehicle.fuel) ? Math.max(0, vehicle.fuel) : 0;
    const fuelPct = clamp(fuelLiters / VEHICLE.fuel.tankLiters, 0, 1);
    // ① 读数：整升 + 最短刷新间隔。数字只会整升整升地慢慢往下走，不再每帧抖小数位。
    const wantLiters = Math.round(fuelLiters);
    if (this._fuelShown === null) {
      this._fuelShown = wantLiters;
      this._fuelDwell = FUEL_TEXT_DWELL;
      e.fuel.textContent = String(wantLiters);
    } else if (wantLiters !== this._fuelShown) {
      this._fuelDwell -= dt;
      if (this._fuelDwell <= 0) {
        this._fuelShown = wantLiters;
        this._fuelDwell = FUEL_TEXT_DWELL;
        e.fuel.textContent = String(wantLiters);
      }
    } else {
      this._fuelDwell = Math.max(0, this._fuelDwell - dt);
    }
    // ② 油量条：一阶平滑追值（帧率无关），只滑不跳；重置/补油等大跨度变化直接吸附
    if (this._fuelBarShown === null || Math.abs(fuelPct - this._fuelBarShown) > FUEL_BAR_SNAP) {
      this._fuelBarShown = fuelPct;
    } else {
      const k = 1 - Math.exp(-Math.max(0, dt) / FUEL_BAR_TAU);
      this._fuelBarShown += (fuelPct - this._fuelBarShown) * k;
      // 目标只会因耗油而下降：不让显示值低于真实值（避免向上回弹的假象）
      if (this._fuelBarShown < fuelPct) this._fuelBarShown = fuelPct;
    }
    const wStr = `${(clamp(this._fuelBarShown, 0, 1) * 100).toFixed(3)}%`;
    if (wStr !== this._fuelBarW) { this._fuelBarW = wStr; e.fuelBar.style.width = wStr; }
    // ③ 低油量告警：1% 迟滞，避免在阈值附近来回闪
    const low = this._fuelLow ? fuelPct < FUEL_LOW + 0.01 : fuelPct < FUEL_LOW;
    if (low !== this._fuelLow) {
      this._fuelLow = low;
      e.fuelBar.classList.toggle('low', low);
      e.fuelLamp?.classList.toggle('on', low);
    }
    const surf = SURFACES[vehicle.surface] || SURFACES.dry;
    e.surf.textContent = surf.name;
    e.surfDot.style.background = `#${surf.color.toString(16).padStart(6, '0')}`;
    e.surfDot.style.color = `#${surf.color.toString(16).padStart(6, '0')}`;

    e.combo.classList.toggle('show', scoring.comboTimer > 0);
    e.comboX.textContent = `x${scoring.combo.toFixed(2).replace(/0$/, '')}`;
    [...e.progress.children].forEach((n, i) => {
      n.className = i < scoring.cpIndex ? 'done' : (i === scoring.cpIndex ? 'on' : '');
    });

    if (!this.useExternalMinimap) this._drawMinimap(vehicle, scoring);
  }

  setAgent(name, status, state = 'busy') {
    const bee = document.getElementById(`bee-${name}`);
    const st = document.getElementById(`st-${name}`);
    if (bee) { bee.className = `bee ${state}`; bee.title = status; }
    if (st) st.textContent = status;
    const ids = ['physicist', 'modeler', 'worldbuilder', 'researcher'];
    const done = ids.filter(n => document.getElementById(`bee-${n}`)?.classList.contains('done')).length;
    const c = document.getElementById('swarmCount');
    if (c) c.textContent = `${done}/4`;
  }

  _drawMinimap(vehicle, scoring) {
    const c = this.ctx, W = 220, S = W / 340;
    const X = (x) => (x + 170) * S, Z = (z) => (z + 170) * S;
    c.clearRect(0, 0, W, W);
    c.fillStyle = '#0a1018'; c.fillRect(0, 0, W, W);
    c.strokeStyle = 'rgba(255,255,255,.045)'; c.lineWidth = 1;
    for (let i = 0; i <= W; i += 36.6) {
      c.beginPath(); c.moveTo(i, 0); c.lineTo(i, W); c.stroke();
      c.beginPath(); c.moveTo(0, i); c.lineTo(W, i); c.stroke();
    }
    // 赛道走廊
    const route = [{ x: START.x, z: START.z }, ...CHECKPOINTS, finishPos];
    c.lineJoin = 'round'; c.lineCap = 'round';
    c.beginPath(); c.moveTo(X(route[0].x), Z(route[0].z));
    for (let i = 1; i < route.length; i++) c.lineTo(X(route[i].x), Z(route[i].z));
    c.strokeStyle = 'rgba(80,110,140,.30)'; c.lineWidth = 16 * S; c.stroke();
    c.strokeStyle = '#4b7fa8'; c.lineWidth = 3; c.stroke();
    c.setLineDash([4, 5]); c.strokeStyle = 'rgba(220,240,255,.55)'; c.lineWidth = 1; c.stroke(); c.setLineDash([]);

    // 泥地 / 沙石路肩（零水体：只绘制干泥与碎石两类贴花）
    for (const p of this.terrain.patches) {
      if (p.type !== 'mud' && p.type !== 'gravel') continue;
      c.beginPath(); c.arc(X(p.x), Z(p.z), p.r * S, 0, 6.283);
      c.fillStyle = p.type === 'mud' ? 'rgba(138,98,54,.65)' : 'rgba(192,166,120,.38)'; c.fill();
    }
    // 检查点
    CHECKPOINTS.forEach((cp, i) => {
      c.beginPath(); c.arc(X(cp.x), Z(cp.z), 4.5, 0, 6.283);
      c.fillStyle = i < scoring.cpIndex ? '#ffb020' : (i === scoring.cpIndex ? '#38e8ff' : '#5c7189');
      c.fill();
      c.font = 'bold 9px sans-serif'; c.fillStyle = '#dce8f5'; c.textAlign = 'center';
      c.fillText(String(i + 1), X(cp.x), Z(cp.z) - 7);
    });
    // 终点
    c.fillStyle = '#ffb020'; c.fillRect(X(finishPos.x) - 9, Z(finishPos.z) - 2, 18, 4);

    // 玩家车辆
    const p = vehicle.position;
    const q = vehicle.quaternion;
    const fx = -(2 * (q.x * q.z + q.w * q.y));
    const fz = -(1 - 2 * (q.x * q.x + q.y * q.y));
    const ang = Math.atan2(fx, -fz);
    const cx = X(p.x), cy = Z(p.z);
    c.save(); c.translate(cx, cy); c.rotate(ang);
    c.beginPath(); c.moveTo(0, -9); c.lineTo(6, 7); c.lineTo(0, 4); c.lineTo(-6, 7); c.closePath();
    c.fillStyle = '#ffffff'; c.shadowColor = '#fff'; c.shadowBlur = 8; c.fill(); c.shadowBlur = 0;
    c.restore();
    if (scoring.offTrack) {
      c.beginPath(); c.arc(cx, cy, 13, 0, 6.283);
      c.strokeStyle = '#ff3b30'; c.lineWidth = 2; c.stroke();
    }
  }
}
