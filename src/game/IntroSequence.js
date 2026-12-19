import * as THREE from 'three';

/**
 * 开场运镜：从高空环境远景平滑推进到起点的车，配合开始界面渐显。
 * 不拦截输入——玩家随时可点"开始"跳过。
 */
export class IntroSequence {
  constructor(camera, vehicle, terrain) {
    this.camera = camera;
    this.vehicle = vehicle;
    this.terrain = terrain;
    this.t = 0;
    this.duration = 3.6;
    this.active = true;
    this.done = false;
    const p = vehicle.position;
    // 起始：高空远景（从赛道侧后方俯瞰）
    this.startPos = new THREE.Vector3(p.x + 62, p.y + 44, p.z - 48);
    // 终点：追尾机位附近（略高，交给 ChaseCamera 接管）
    this.endPos = new THREE.Vector3(p.x + 5, p.y + 4.2, p.z - 11);
    this.startLook = new THREE.Vector3(p.x, p.y + 2, p.z + 40);
    this.endLook = new THREE.Vector3(p.x, p.y + 1, p.z + 2);
    this._pos = new THREE.Vector3();
    this._look = new THREE.Vector3();
  }

  // easeInOutCubic：开场缓缓启动、中段推进、末端减速交棒
  static ease(t) { return t < 0.5 ? 4 * t * t * t : 1 - Math.pow(-2 * t + 2, 3) / 2; }

  update(dt) {
    if (!this.active) return false;
    this.t = Math.min(1, this.t + dt / this.duration);
    const k = IntroSequence.ease(this.t);
    this._pos.lerpVectors(this.startPos, this.endPos, k);
    this._look.lerpVectors(this.startLook, this.endLook, k);
    // 轻微弧线：中途抬高一点，避免直线推进的机械感
    this._pos.y += Math.sin(k * Math.PI) * 6;
    this.camera.position.copy(this._pos);
    this.camera.up.set(0, 1, 0);
    this.camera.lookAt(this._look);
    if (this.t >= 1) { this.done = true; }
    return true;
  }

  skip() { this.active = false; this.done = true; }
}
