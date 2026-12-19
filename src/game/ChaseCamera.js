import * as THREE from 'three';

const WORLD_UP = new THREE.Vector3(0, 1, 0);

/**
 * 追尾相机 —— 分速度 / 入弯 / 漂移多段逻辑的"追车机位"。
 *
 * 设计要点（camera-polish）：
 *  1. 平移严格锁定车辆（相机位于「车体坐标系」）。位置 = 车位置 + 平滑后的相对偏移，
 *     不再用世界坐标 lerp 追目标——否则任何一阶滤波都会产生 v/k 的稳态拖尾（180km/h 时能多拖 7m）。
 *     唯一的世界空间滤波是相机锚点的 Y 值，用来过滤悬挂颠簸，让镜头"浮"在路面上方。
 *  2. 航向分两层：
 *     · headingYaw —— 车头水平朝向，正常行驶紧跟车头；腾空翻转（后空翻过顶）时保持起跳航向，
 *       落地后若车头反向则限速回正（绝不在空中甩 180°）。
 *     · camYaw —— 相机环绕车的方位角，一阶滞后于 headingYaw（yawLagRate）。
 *       滞后角在稳态下 = 车头角速度 / yawLagRate：入弯越急、镜头越拖后，自然看到车身内侧与车头指向弯心；
 *       漂移时进一步把追随速率打折（yawLagDriftScale），露出车身侧面 → "甩尾感"。
 *       滞后角硬上限 yawLagMax(≈25°)，所以相机永远在车尾后半球，不可能翻到车头前方。
 *  3. 弯外摆镜（弧线构图）：入弯信号 turnS 同时驱动三件事——
 *     · 相机方位滞后 → 相机在行进弧线上位于弯外圈（车在画面里"转进去"，车头指向弯心）；
 *     · 相机沿"相机右方向"（弯外）再平移 lateralMax 米 → 机位走在更外圈的弧线上、带弧度感；
 *     · 视线落点沿"相机右方向"的反向（弯心）预瞄 (lookSideMax + driftLookSide·drift) 米 →
 *       车被构图到画面外侧（弯外）、弯心留白；漂移时预瞄加大，车明显滑向画面外侧。
 *     实测（55km/h R=13m 左弯）：镜头拖后 13.5°、车头在画面里偏转 ~10°、相机偏弯内后 1.5m、侧倾 0.9°。
 *  4. 分速度：低速贴近（背距 6.4m / 高 2.2m / FOV 51°），高速拉远拉稳（9.4m / 2.8m / ~63°），
 *     高速时车头角速度天然更小，拖后角也自动收窄（140km/h 宽弯仅 ~5°）→ "高速更稳"。
 *  5. 漂移：轮胎滑移角 slipAngle 驱动 driftS → 拉远 0.7m、压低 0.1m、FOV +4.5°、镜头更懒
 *     （拖后角上限 26°）、弯心预瞄加大 → 车头在画面里偏转 ~19°、车滑向画面外侧 ~0.11 NDC。
 *  6. 入弯极轻微侧倾（≤1.7°，模拟车身向弯外倾），地面才生效；up 向量其余时间恒为世界 up，
 *     桶滚/侧翻不会让地平线歪斜。
 *  7. 复位/传送检测：单帧水平位移 > 7m 直接吸附到新机位，不飞跃地图。
 *  8. 推背冲击（accel-feedback）：纵向加速度 → 快起慢落的冲击包络 kickS（只认踩油门的加速，松油门滑行不触发）：
 *     FOV 独立快包络再拉宽最多 kickFov（不走 fovS 的慢滤波，所以"踹一脚"立刻有冲击感）、相机后拉 kickBack、
 *     机位压低 kickDive、视线略前探；升挡瞬间（挡位↑且踩油门）补一记 +0.35 冲击与 addShake 顿挫。
 *     氮气（vehicle.boost.active）独立包络 boostS：FOV +boostFov、后拉 boostBack、再压低 boostDive。
 *     高速微震：speedS 超过 highSpeedShakeStart 后叠加 ~1cm 高频位移与 ~0.1° roll 颤动（仅接地、仅追尾模式）。
 *     所有新信号都只是叠加项：不改变航向/滞后/弯外摆镜/漂移/腾空逻辑，腾空时冲击衰减为 0.55 倍且不压低机位。
 */
export const CAMERA_TUNING = {
  /* —— 速度 → 机位 —— */
  speedRef: 190,                      // km/h：归一化上限
  backLow: 6.4, backHigh: 9.4,        // m：0 → 190km/h 的背距
  heightLow: 2.2, heightHigh: 2.8,    // m：相机相对锚点高度
  lookAheadLow: 2.2, lookAheadHigh: 4.0,
  lookYGround: 1.22, lookYAir: -0.15, // 视线落点相对锚点高度（腾空时略低，落地时平滑抬起）
  /* —— 入弯摆镜 —— */
  yawLagRate: 4.8,      // 相机方位追随车头的一阶速率（越小拖得越久）
  yawLagMax: 0.46,      // rad ≈26°：硬上限，保证相机永远在车尾
  yawMaxRate: 4.2,      // rad/s：相机方位角速度上限，防甩飞
  lateralMax: 0.35,     // m：相机朝弯外侧的物理外摆（让相机走在更外圈的弧线上）
  lookSideMax: 0.9,     // m：视线向弯心预瞄（把车"推"到画面外侧、弯心留白）
  rollMax: 0.028,       // rad ≈1.6°：入弯侧倾
  /* —— 漂移 —— */
  driftSlipStart: 5,    // 度：滑移角超过它开始进入漂移镜头
  driftSlipFull: 21,    // 度：达到即满强度
  driftBack: 0.7, driftHeight: -0.1, driftFov: 4.5,
  driftLookSide: 1.5,   // m：漂移时追加的弯心预瞄 → 车明显滑向画面外侧
  yawLagDriftScale: 0.5, // 漂移时追随速率打折 → 镜头拖在车头后看车身侧面
  /* —— 腾空 —— */
  airBack: 0.9, airHeight: 0.3, airTurnScale: 0.35,
  /* —— FOV —— */
  fovBase: 51, fovSpeed: 12.5, fovMax: 68.5,
  hoodFovBase: 74, hoodFovSpeed: 8,
  /* —— 平滑速率（1/s，帧率无关） —— */
  kYawRate: 10, kSpeed: 3.2, kTurn: 6.5, kDriftIn: 5, kDriftOut: 1.8,
  kGround: 7, kAir: 4, kAnchorY: 14, kRoll: 4, kFov: 3.2, kHoodBlend: 9,
  /* —— 安全 —— */
  groundClear: 1.1,     // 相机离地最小净空 m
  teleportDist: 7,      // 单帧水平位移超过它视为复位/传送
  teleportY: 6,
  headingSnap: 1.05,    // rad：航向单帧突变超过 60° 视为翻转/复位
  headingRecover: 2.6,  // rad/s：落地后车头与航向不一致时的回正速率

  /* —— 推背冲击 / 氮气 / 高速微震（accel-feedback） —— */
  accelDead: 0.7,          // m/s²：低于它不算"推背"（匀速/滑行不触发）
  accelRef: 5.0,           // m/s²：加速度归一化上限（约 0.5g）
  accelAttack: 9, accelRelease: 2.4,   // 加速度信号包络速率（1/s）：快起慢落
  kickAttack: 11, kickRelease: 1.5,    // 冲击包络速率（1/s）：爆发快、余韵短
  kickFov: 7.5,            // °：急加速瞬间的额外 FOV（独立快包络）
  kickBack: 0.62,          // m：急加速时相机后拉（拉远显现速度感）
  kickDive: 0.16,          // m：急加速时压低机位（低角度贴地俯冲）
  kickAhead: 0.55,         // m：急加速时视线前探（地面流速感）
  shiftKick: 0.35,         // 升挡瞬间追加的冲击量（0~0.35）
  shiftJolt: 0.13,         // 升挡瞬间的相机顿挫（addShake）
  boostFov: 6.0,           // °：氮气额外 FOV
  boostBack: 0.55,         // m：氮气后拉
  boostDive: 0.10,         // m：氮气再压低机位
  boostAhead: 0.6,         // m：氮气视线前探
  boostAttack: 7, boostRelease: 2.2,   // 氮气包络速率（1/s）
  highSpeedShakeStart: 0.42, // speedS 起震点（≈80km/h，130km/h 约 5mm、160km/h 约 9mm）
  highSpeedShake: 0.011,    // m：190km/h 时的高速微震幅度
  highSpeedRoll: 0.0018,    // rad ≈0.1°：高速微震的 roll 颤动
};

const clamp = (x, a, b) => (x < a ? a : x > b ? b : x);
const lerp = (a, b, t) => a + (b - a) * t;
const smoothstep = (e0, e1, x) => { const t = clamp((x - e0) / (e1 - e0), 0, 1); return t * t * (3 - 2 * t); };
const wrapPi = (a) => { a = (a + Math.PI) % (Math.PI * 2); if (a < 0) a += Math.PI * 2; return a - Math.PI; };
/** 帧率无关的一阶平滑系数 1 - e^(-rate·dt) */
const follow = (rate, dt) => 1 - Math.exp(-rate * dt);
const RAD2DEG = 180 / Math.PI;

export class ChaseCamera {
  constructor(camera, vehicle, terrain) {
    this.camera = camera;
    this.vehicle = vehicle;
    this.terrain = terrain;
    this.mode = 'chase';
    this.hoodBlend = 0;           // 0=追尾 1=车载，模式切换平滑混合

    // —— 航向状态 ——
    this.headingYaw = 0;          // 车头水平朝向（atan2(x, z)：+Z 为 0，逆时针为正，正=左转）
    this.camYaw = 0;              // 相机环绕方位（滞后于 headingYaw）
    if (vehicle && typeof vehicle.quaternion === 'object') {
      const f = new THREE.Vector3(0, 0, -1).applyQuaternion(vehicle.quaternion);
      if (Math.hypot(f.x, f.z) > 0.05) this.headingYaw = Math.atan2(f.x, f.z);
    }
    this.camYaw = this.headingYaw;
    this._prevHeading = this.headingYaw;
    this.flatFwd = new THREE.Vector3(Math.sin(this.headingYaw), 0, Math.cos(this.headingYaw)); // 兼容旧字段

    // —— 平滑信号 ——
    this.yawRate = 0;       // 车头角速度 rad/s（左正）
    this.turnS = 0;         // 入弯强度 [-1,1]
    this.driftS = 0;        // 漂移强度 [0,1]
    this.speedS = 0;        // 平滑后的归一化速度 [0,1]
    this.groundBlend = 1;   // 1=接地 0=腾空
    this.rollS = 0;         // 相机侧倾 rad
    this.fovS = CAMERA_TUNING.fovBase;
    const p0 = vehicle && vehicle.position ? vehicle.position : { x: 0, y: 0, z: 0 };
    this.anchorY = p0.y;
    this._lastX = p0.x; this._lastY = p0.y; this._lastZ = p0.z;

    // —— 推背冲击 / 氮气（accel-feedback）——
    this.accelMs = 0;             // 平滑纵向加速度 m/s²（快起慢落）
    this.kickS = 0;               // 冲击包络 [0, ~1.35]
    this.boostS = 0;              // 氮气包络 [0,1]
    this._prevSpeedKmh = vehicle && vehicle.speedKmh ? vehicle.speedKmh : 0;
    this._prevGear = vehicle && vehicle.gear !== undefined ? vehicle.gear | 0 : 0;

    this.pos = new THREE.Vector3();
    this.look = new THREE.Vector3();
    this.first = true;
    this.shake = 0;
    this._t = 0;

    this._fwd = new THREE.Vector3();
    this._upCar = new THREE.Vector3();
    this._view = new THREE.Vector3();
    this._tmpA = new THREE.Vector3();
    this._tmpB = new THREE.Vector3();
    // 只读调试快照（探针 / audit 采样用）
    this.debug = {
      headingYaw: this.headingYaw, camYaw: this.camYaw, yawLagDeg: 0, yawRate: 0,
      turn: 0, drift: 0, speedS: 0, back: 0, height: 0, lat: 0, ahead: 0, side: 0,
      rollDeg: 0, fov: this.fovS, dist: 0, clearance: 0, hoodBlend: 0,
      accel: 0, kick: 0, boost: 0, fovKick: 0, hsShake: 0,
    };
  }

  toggle() { this.mode = this.mode === 'chase' ? 'hood' : 'chase'; }
  addShake(amount) { this.shake = Math.min(1, this.shake + amount); }

  update(dt) {
    if (!(dt > 0)) dt = 1 / 60;
    const T = CAMERA_TUNING;
    const v = this.vehicle;
    const p = v.position, q = v.quaternion;
    const fwd = this._fwd.set(0, 0, -1).applyQuaternion(q).normalize();
    const upCar = this._upCar.set(0, 1, 0).applyQuaternion(q).normalize();
    const grounded = !!v.grounded;
    const speedKmh = Math.max(0, v.speedKmh || 0);
    const speedN = clamp(speedKmh / T.speedRef, 0, 1);
    const ctl = v._lastControls || null;

    // —— 0. 复位 / 传送检测：单帧位移过大（复位到检查点、重开）→ 整机吸附 ——
    const jumpXZ = Math.hypot(p.x - this._lastX, p.z - this._lastZ);
    const jumped = this.first || jumpXZ > T.teleportDist || Math.abs(p.y - this._lastY) > T.teleportY;
    this._lastX = p.x; this._lastY = p.y; this._lastZ = p.z;

    // —— 1. 车头航向（水平），带腾空翻转保护 ——
    //   · 正常行驶（与当前航向夹角 ≤60°）：紧跟车头
    //   · 腾空且夹角 >60°（后空翻过顶、车头投影反向）：保持起跳航向，不跟随机头翻
    //   · 接地且夹角 >60°（落地后车头仍反向）：限速回正，绝不瞬移
    const hlen = Math.hypot(fwd.x, fwd.z);
    if (jumped) {
      if (hlen > 0.03) this.headingYaw = Math.atan2(fwd.x, fwd.z);
    } else if (hlen > 0.03) {
      const desired = Math.atan2(fwd.x, fwd.z);
      const diff = wrapPi(desired - this.headingYaw);
      if (Math.abs(diff) <= T.headingSnap) this.headingYaw = desired;
      else if (grounded) this.headingYaw = wrapPi(this.headingYaw + clamp(diff, -T.headingRecover * dt, T.headingRecover * dt));
    }

    // 车头角速度（由航向差分求得：只含偏航，不受桶滚/俯仰污染）
    const rawRate = jumped ? 0 : clamp(this._headingDelta(dt), -6, 6);
    this.yawRate += (rawRate - this.yawRate) * (jumped ? 1 : follow(T.kYawRate, dt));

    // —— 2. 相机方位角 camYaw：一阶滞后 + 角速度上限 + 滞后角硬上限 ——
    if (jumped) {
      this.camYaw = this.headingYaw;
    } else {
      const lagRate = T.yawLagRate * (1 - T.yawLagDriftScale * this.driftS); // 漂移时镜头更"懒"
      const d = wrapPi(this.headingYaw - this.camYaw);
      const maxStep = T.yawMaxRate * dt;
      const step = clamp(d * follow(lagRate, dt), -maxStep, maxStep);
      this.camYaw = wrapPi(this.camYaw + step);
      // 硬上限：相机方位永远落后车头不超过 yawLagMax → 永远在车尾后半球
      const lag = wrapPi(this.headingYaw - this.camYaw);
      if (lag > T.yawLagMax) this.camYaw = wrapPi(this.headingYaw - T.yawLagMax);
      else if (lag < -T.yawLagMax) this.camYaw = wrapPi(this.headingYaw + T.yawLagMax);
    }

    // —— 3. 信号平滑：速度 / 入弯 / 漂移 / 接地 ——
    const kSp = jumped ? 1 : follow(T.kSpeed, dt);
    this.speedS += (speedN - this.speedS) * kSp;

    // 入弯信号：车头实际角速度为主 + 方向盘意图少量前置；左转为正
    const steerTurn = ctl ? -clamp(ctl.steer || 0, -1, 1) : 0;
    const speedGate = 0.3 + 0.7 * clamp(speedKmh / 30, 0, 1);
    const turnTarget = clamp(this.yawRate * 0.62 + steerTurn * 0.28, -1, 1) * speedGate * (grounded ? 1 : T.airTurnScale);
    this.turnS += (turnTarget - this.turnS) * (jumped ? 1 : follow(T.kTurn, dt));

    // 漂移信号：轮胎滑移角（度）为主，手刹+打方向为辅
    const slipDeg = grounded ? Math.abs(v.slipAngle || 0) * RAD2DEG : 0;
    let driftT = smoothstep(T.driftSlipStart, T.driftSlipFull, slipDeg);
    if (grounded && ctl && ctl.handbrake && speedKmh > 25) driftT = Math.max(driftT, 0.25 + 0.55 * Math.abs(steerTurn));
    driftT = clamp(driftT, 0, 1);
    this.driftS += (driftT - this.driftS) * (jumped ? 1 : follow(driftT > this.driftS ? T.kDriftIn : T.kDriftOut, dt));

    // 接地混合（腾空/落地连续过渡，杜绝旧版 lookY 布尔阶跃导致落地丢车）
    this.groundBlend += ((grounded ? 1 : 0) - this.groundBlend) * (jumped ? 1 : follow(grounded ? T.kGround : T.kAir, dt));
    const air = 1 - this.groundBlend;

    // 入弯侧倾：像车身向弯外倾一样极轻微地侧倾（约 0.9°~1.6°），仅接地时生效
    const rollTarget = grounded ? this.turnS * T.rollMax * (0.6 + 0.4 * this.driftS) : 0;
    this.rollS += (rollTarget - this.rollS) * (jumped ? 1 : follow(T.kRoll, dt));

    // —— 3b. 推背冲击 / 氮气包络（accel-feedback） ——
    // 纵向加速度由车速差分求得，快起慢落；只有踩着油门才转化为"冲击"（松油门滑行、下坡溜车不算）
    const rawAccel = jumped ? 0 : clamp((speedKmh - this._prevSpeedKmh) / dt / 3.6, -14, 14);
    this._prevSpeedKmh = speedKmh;
    this.accelMs += (rawAccel - this.accelMs) * (jumped ? 1 : follow(rawAccel > this.accelMs ? T.accelAttack : T.accelRelease, dt));
    const throttleN = ctl ? clamp(ctl.throttle || 0, 0, 1) : 0;
    const accelN = clamp((this.accelMs - T.accelDead) / (T.accelRef - T.accelDead), 0, 1);
    // 油门是硬闸门：不踩油门（滑行 / 下坡 / 自由落体）一律不给冲击
    const kickTarget = clamp(accelN * throttleN * (0.55 + 0.45 * this.groundBlend), 0, 1);
    this.kickS += (kickTarget - this.kickS) * (jumped ? 1 : follow(kickTarget > this.kickS ? T.kickAttack : T.kickRelease, dt));
    const boostOn = !!(v.boost && v.boost.active);
    this.boostS += ((boostOn ? 1 : 0) - this.boostS) * (jumped ? 1 : follow(boostOn ? T.boostAttack : T.boostRelease, dt));
    if (this.boostS < 0.002) this.boostS = 0;

    // 升挡顿挫：挡位上升 + 踩油门 + 接地 → 补一记冲击与短促抖动（和排气回火同一时刻）
    const gearNow = v.gear !== undefined ? v.gear | 0 : 0;
    if (!jumped && grounded && gearNow > this._prevGear && throttleN > 0.4) {
      this.kickS = Math.min(1.35, this.kickS + T.shiftKick);
      this.addShake(T.shiftJolt);
    }
    this._prevGear = gearNow;
    const kick = clamp(this.kickS, 0, 1.35), boost = this.boostS;

    // 模式混合（追尾 ↔ 车载）
    const hoodTarget = this.mode === 'hood' ? 1 : 0;
    this.hoodBlend += (hoodTarget - this.hoodBlend) * follow(T.kHoodBlend, dt);
    if (Math.abs(this.hoodBlend - hoodTarget) < 0.002) this.hoodBlend = hoodTarget;
    const hb = smoothstep(0, 1, this.hoodBlend);

    // 锚点：水平紧跟车辆；Y 单独滤波吸收悬挂颠簸（相机"浮"在路面上方）
    this.anchorY = jumped ? p.y : this.anchorY + (p.y - this.anchorY) * follow(T.kAnchorY, dt);

    // —— 4. 追尾机位（全部由平滑标量驱动，相对车辆刚性随行） ——
    const cy = this.camYaw;
    const dx = Math.sin(cy), dz = Math.cos(cy);       // 相机航向（水平单位向量）
    const rx = -dz, rz = dx;                          // 相机右方向 = cross(dir, up)
    const sp = this.speedS, turn = this.turnS, drift = this.driftS;

    // 冲击/氮气：后拉（拉远显现速度）+ 压低机位（贴地俯冲）+ 视线前探；压低只在接地时生效（防穿地）
    const dive = (T.kickDive * kick + T.boostDive * boost) * this.groundBlend;
    const back = lerp(T.backLow, T.backHigh, sp) + T.driftBack * drift + T.airBack * air
      + T.kickBack * kick + T.boostBack * boost;
    const height = lerp(T.heightLow, T.heightHigh, sp) + T.driftHeight * drift + T.airHeight * air - dive;
    const lat = turn * T.lateralMax * (0.3 + 0.7 * sp);            // 相机朝弯外侧的物理外摆
    const ahead = lerp(T.lookAheadLow, T.lookAheadHigh, sp) + 0.8 * drift
      + T.kickAhead * kick + T.boostAhead * boost;
    // 视线向弯心预瞄：入弯越急、越在漂移，看得越靠弯内 → 车被构图到画面外侧（弯外），弯心留白
    const side = -turn * (T.lookSideMax + T.driftLookSide * drift) * (0.3 + 0.7 * sp);
    const lookY = lerp(T.lookYAir, T.lookYGround, this.groundBlend);

    let cx = p.x - dx * back + rx * lat;
    let cyPos = this.anchorY + height;
    let cz = p.z - dz * back + rz * lat;
    const lx = p.x + dx * ahead + rx * side;
    const ly = this.anchorY + lookY;
    const lz = p.z + dz * ahead + rz * side;

    // 防穿地：相机位置夹到地形上方（含平滑后的最终位置）
    const gh = this._groundAt(cx, cz);
    if (cyPos < gh + T.groundClear) cyPos = gh + T.groundClear;

    // —— 5. 车载机位（跟随车身姿态） ——
    const hpx = p.x + fwd.x * 0.85 + upCar.x * 0.86;
    const hpy = p.y + fwd.y * 0.85 + upCar.y * 0.86;
    const hpz = p.z + fwd.z * 0.85 + upCar.z * 0.86;
    const hlx = hpx + fwd.x * 25, hly = hpy + fwd.y * 25, hlz = hpz + fwd.z * 25;

    // 混合两种机位
    let px = lerp(cx, hpx, hb), py = lerp(cyPos, hpy, hb), pz = lerp(cz, hpz, hb);
    let tx = lerp(lx, hlx, hb), ty = lerp(ly, hly, hb), tz = lerp(lz, hlz, hb);

    // —— 6. 抖动（addShake，外部落地/撞击可调用；分层正弦替代白噪声） ——
    this._t += dt;
    this.shake = Math.max(0, this.shake - dt * 2.4);
    if (this.shake > 0.001 && hb < 0.99) {
      const t = this._t;
      const s = this.shake * 0.11 * (0.4 + 0.6 * speedN) * (1 - hb);
      px += Math.sin(t * 61.3) * s * 0.6;
      py += (Math.sin(t * 73.9) + Math.sin(t * 41.7) * 0.5) * s * 0.8;
      pz += Math.cos(t * 67.1) * s * 0.4;
    }

    // —— 6b. 高速微震：速度越高越"绷紧"，急加速/氮气时再强一点；极小幅值（≈1cm / 0.1°），只接地追尾时生效 ——
    const hsGate = smoothstep(T.highSpeedShakeStart, 1.0, sp) * this.groundBlend * (1 - hb);
    const hsAmt = T.highSpeedShake * hsGate * (1 + 0.55 * clamp(kick, 0, 1) + 0.35 * boost);
    if (hsAmt > 1e-5 && speedKmh > 30) {
      const t = this._t;
      px += Math.sin(t * 53.1 + 1.3) * hsAmt * 0.55;
      py += (Math.sin(t * 67.7) * 0.7 + Math.sin(t * 39.3 + 0.7) * 0.45) * hsAmt;
      pz += Math.cos(t * 59.9) * hsAmt * 0.45;
    }

    this.pos.set(px, py, pz);
    this.look.set(tx, ty, tz);
    this.first = false;
    this.flatFwd.set(Math.sin(this.headingYaw), 0, Math.cos(this.headingYaw));

    // —— 7. 应用到 Three.js 相机 ——
    const camera = this.camera;
    camera.position.copy(this.pos);
    // up 恒为世界 up；仅入弯时叠加极轻微侧倾（绕视线轴），桶滚/侧翻不会歪地平线
    camera.up.copy(WORLD_UP);
    const view = this._view.subVectors(this.look, this.pos);
    if (view.lengthSq() < 1e-8) view.set(dx, 0, dz);
    view.normalize();
    // 高速微震的 roll 颤动（约 0.1°），只加在 up 向量上，不影响地平线基准
    const rollVib = hsGate > 0.01 ? Math.sin(this._t * 47.3) * T.highSpeedRoll * hsGate : 0;
    const roll = this.rollS * (1 - hb) + rollVib;
    if (Math.abs(roll) > 1e-4) camera.up.applyAxisAngle(view, roll);
    camera.lookAt(this.look);

    // —— 8. FOV：低速窄、高速宽 + 漂移加宽；车载单独一套 ——
    // 推背冲击 / 氮气：kickS、boostS 本身已是"快起快落"包络，直接叠加到最终 FOV（不再过 fovS 的慢滤波），
    // 所以全油门一踹 FOV 立刻弹出、松开后迅速回落 —— 这是"踩油门有回馈"的核心。
    const chaseFov = Math.min(T.fovMax, T.fovBase + T.fovSpeed * Math.pow(this.speedS, 1.15) + T.driftFov * this.driftS);
    this.fovS += (chaseFov - this.fovS) * (jumped ? 1 : follow(T.kFov, dt));
    const fovKick = (T.kickFov * kick + T.boostFov * boost) * (1 - hb);
    const hoodFov = T.hoodFovBase + speedN * T.hoodFovSpeed + (T.kickFov + T.boostFov) * 0.85 * (kick + boost);
    const fov = lerp(this.fovS + fovKick, hoodFov, hb);
    if (jumped || Math.abs(camera.fov - fov) > 0.02) {
      camera.fov = fov;
      camera.updateProjectionMatrix();
    }

    // —— 9. 调试快照 ——
    const d = this.debug;
    d.headingYaw = this.headingYaw; d.camYaw = this.camYaw;
    d.yawLagDeg = wrapPi(this.headingYaw - this.camYaw) * RAD2DEG;
    d.yawRate = this.yawRate; d.turn = this.turnS; d.drift = this.driftS; d.speedS = this.speedS;
    d.back = back; d.height = height; d.lat = lat; d.ahead = ahead; d.side = side;
    d.rollDeg = (roll) * RAD2DEG; d.fov = fov; d.hoodBlend = hb;
    d.accel = this.accelMs; d.kick = kick; d.boost = boost; d.fovKick = fovKick; d.hsShake = hsAmt;
    d.dist = Math.hypot(this.pos.x - p.x, this.pos.y - p.y, this.pos.z - p.z);
    d.clearance = this.pos.y - gh;
  }

  /** 航向角单帧增量（rad/s），用于求偏航角速度；每次调用都会推进 _prevHeading */
  _headingDelta(dt) {
    const d = wrapPi(this.headingYaw - this._prevHeading);
    this._prevHeading = this.headingYaw;
    return d / dt;
  }

  _groundAt(x, z) {
    const t = this.terrain;
    if (!t || typeof t.heightOnMesh !== 'function') return -Infinity;
    const h = t.heightOnMesh(x, z);
    return Number.isFinite(h) ? h : -Infinity;
  }
}
