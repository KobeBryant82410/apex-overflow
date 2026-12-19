import * as THREE from 'three';
import { SCORING } from '../core/Config.js';
import { CHECKPOINTS, finishPos } from '../world/TrackSpec.js';

const clamp = (v, a, b) => Math.max(a, Math.min(b, v));

// 出界容差：以「真实平滑路面边缘」为基准，向外再放宽 OFF_TRACK_MARGIN 米才罚分。
// 护栏立在路面边缘外 3.0m（RAIL.edgeMargin），因此护栏以内（含路肩/缓冲区）一律不罚；
// 旧实现用折线弦中心线距离 > 15.5m 判定，在弯道处平滑路面本身就偏离折线弦 16~18m，
// 导致车明明在沥青路面上也被判出界。此处彻底改为距平滑路面边缘的净距。
export const OFF_TRACK_MARGIN = 3.2;

export function isOffTrackAt(terrain, x, z) {
  if (terrain && typeof terrain.roadEdgeClearance === 'function') {
    return terrain.roadEdgeClearance(x, z) > OFF_TRACK_MARGIN;
  }
  return terrain.routeDistance(x, z) > 15.5;
}

export class Scoring {
  constructor(terrain, vehicle, hud, effects) {
    this.terrain = terrain; this.vehicle = vehicle; this.hud = hud; this.effects = effects;
    this.running = false; this.finished = false;
    this.reset();
    this._prevQ = vehicle.quaternion.clone();
    this._prevAir = false;
  }

  reset() {
    this.elapsed = 0; this.cpIndex = 0; this.style = 0; this.penalty = 0; this.timePenalty = 0;
    this.combo = 1; this.comboTimer = 0;
    this.drifting = false; this.driftTime = 0; this.driftBuffer = 0;
    this.pitchAccum = 0; this.rollAccum = 0;
    this.airElapsed = 0;
    this.offTrack = false; this.offTrackTime = 0; this._warnCooldown = 0;
    this.total = 0; this.timeBonus = 0;
    this.running = false; this.finished = false;
    this.terrain.resetCheckpoints();
    this._prevQ = this.vehicle.quaternion.clone();
    this._prevAir = false;
  }

  start() { this.running = true; this.finished = false; }

  _award(title, sub, points) {
    if (this.comboTimer > 0) this.combo = Math.min(SCORING.comboMax, this.combo + SCORING.comboStep);
    else this.combo = 1;
    this.comboTimer = SCORING.comboWindow;
    const gained = Math.round(points * this.combo);
    this.style += gained;
    this.hud.showToast(title, `${sub}  +${gained}`);
  }

  update(dt) {
    if (!this.running || this.finished) return;
    const v = this.vehicle;
    this.elapsed += dt;
    this.comboTimer = Math.max(0, this.comboTimer - dt);
    this._warnCooldown = Math.max(0, this._warnCooldown - dt);

    // —— 检查点 ——
    if (this.cpIndex < CHECKPOINTS.length) {
      const cp = CHECKPOINTS[this.cpIndex];
      const p = v.position;
      if (Math.hypot(p.x - cp.x, p.z - cp.z) < cp.r) {
        this.terrain.markCheckpoint(this.cpIndex);
        this.cpIndex++;
        this._award(`检查点 ${this.cpIndex}`, 'CHECKPOINT CLEARED', 180);
      }
    } else {
      const p = v.position;
      if (Math.hypot(p.x - finishPos.x, p.z - finishPos.z) < 18) this.finish();
    }

    // —— 漂移 ——
    const speed = v.speedKmh;
    const isDrift = v.grounded && speed > SCORING.driftMinSpeed && v.slipAngle > SCORING.driftMinAngle;
    if (isDrift) {
      if (!this.drifting) { this.drifting = true; this.hud.showToast('漂移 DRIFT', '保持角度累积分数'); }
      this.driftTime += dt;
      const rate = SCORING.driftPointsPerSec * clamp(v.slipAngle / 0.5, 0.5, 2.2);
      this.style += rate * dt;
    } else if (this.drifting) {
      this.drifting = false;
      if (this.driftTime > 0.25) this._award('漂移结束', `${this.driftTime.toFixed(1)}s 连续漂移`, this.driftTime * 120);
      this.driftTime = 0;
    }

    // —— 空中翻转：用四元数增量投影到车体轴 ——
    const q = v.quaternion;
    if (!v.grounded) {
      this.airElapsed += dt;
      const dq = q.clone().multiply(this._prevQ.clone().invert());
      if (dq.w < 0) { dq.x *= -1; dq.y *= -1; dq.z *= -1; dq.w *= -1; }
      const angle = 2 * Math.acos(clamp(dq.w, -1, 1));
      const s = Math.sqrt(Math.max(1e-8, 1 - dq.w * dq.w));
      if (angle > 1e-5) {
        const axis = new THREE.Vector3(dq.x / s, dq.y / s, dq.z / s);
        this.pitchAccum += angle * axis.dot(new THREE.Vector3(1, 0, 0).applyQuaternion(q)); // 车体右轴 = +X
        this.rollAccum += angle * axis.dot(new THREE.Vector3(0, 0, -1).applyQuaternion(q)); // 车头 = -Z
      }
      this._prevAir = true;
    } else if (this._prevAir) {
      const vAir = this.airElapsed;
      if (Math.abs(this.pitchAccum) > SCORING.flipMinAngle) {
        this._award(this.pitchAccum > 0 ? '后空翻 BACKFLIP' : '前空翻 FRONTFLIP', `${(Math.abs(this.pitchAccum) * 57.3).toFixed(0)}° 腾空 ${vAir.toFixed(1)}s`, SCORING.flipPoints);
        this.effects?.burst('dry', v.position, 30);
      }
      if (Math.abs(this.rollAccum) > SCORING.flipMinAngle) {
        this._award('桶滚 BARREL ROLL', `${(Math.abs(this.rollAccum) * 57.3).toFixed(0)}°`, SCORING.rollPoints);
      }
      this.pitchAccum = 0; this.rollAccum = 0; this.airElapsed = 0; this._prevAir = false;
    }
    this._prevQ.copy(q);

    // —— 冲出赛道罚分 ——
    const p = v.position;
    const outside = isOffTrackAt(this.terrain, p.x, p.z);
    if (outside && speed > 6) {
      this.offTrack = true;
      this.offTrackTime += dt;
      this.penalty += dt * 55;
      this.timePenalty += dt * 0.30;
      if (this._warnCooldown <= 0) {
        this.hud.showToast('冲出赛道 OFF TRACK', '罚分 -55/s · 计时 +0.3s/s', true);
        this._warnCooldown = 2.6;
      }
    } else {
      this.offTrack = false;
    }
  }

  finish() {
    if (this.finished) return;
    this.finished = true; this.running = false;
    const effTime = this.elapsed + this.timePenalty;
    this.timeBonus = Math.max(0, (SCORING.targetTime - effTime) * SCORING.timeBonusPerSec);
    this.total = Math.max(0, Math.round(this.style + this.timeBonus - this.penalty));
    this.hud.showResult(this);
  }
}
