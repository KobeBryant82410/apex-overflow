import * as THREE from 'three';
import { VEHICLE, SURFACES } from '../core/Config.js';

const clamp = (v, a, b) => Math.max(a, Math.min(b, v));
const pacejka = (x, B, C) => Math.sin(C * Math.atan(B * x));

/**
 * 自定义射线车辆：Rapier 只负责刚体积分与地形碰撞，
 * 悬挂、轮胎、传动、燃油全部在这里以固定步长求解。
 */
export class Vehicle {
  constructor(RAPIER, world, terrain, effects) {
    this.R = RAPIER;
    this.world = world;
    this.terrain = terrain;
    this.effects = effects;

    const start = terrain.startPosition();
    const bd = RAPIER.RigidBodyDesc.dynamic()
      .setTranslation(start.x, start.y, start.z)
      .setLinearDamping(0.015)
      .setAngularDamping(0.22)
      .setCcdEnabled(true);
    this.body = world.createRigidBody(bd);
    const V = VEHICLE;
    const cd = RAPIER.ColliderDesc.cuboid(V.halfWidth, V.halfHeight, V.halfLength)
      .setTranslation(0, V.comHeight, 0)
      .setMass(V.mass)
      .setFriction(0.45)
      .setRestitution(0.04);
    this.collider = world.createCollider(cd, this.body);

    this.wheels = [];
    const pos = [
      { x: -V.trackHalf, y: -V.halfHeight, z: -V.wheelbaseHalf, front: true,  drive: true },
      { x:  V.trackHalf, y: -V.halfHeight, z: -V.wheelbaseHalf, front: true,  drive: true },
      { x: -V.trackHalf, y: -V.halfHeight, z:  V.wheelbaseHalf, front: false, drive: true },
      { x:  V.trackHalf, y: -V.halfHeight, z:  V.wheelbaseHalf, front: false, drive: true },
    ];
    for (const p of pos) {
      this.wheels.push({
        local: new THREE.Vector3(p.x, p.y, p.z),
        front: p.front, drive: p.drive,
        omega: 0, steer: 0,
        contact: false, load: 0, suspLen: V.suspension.restLength, comp: 0,
        slip: 0, slipAngle: 0, surface: 'dry',
        submerged: 0, waterLevel: 0,   // 兼容诊断字段：零水体场景恒为 0
        worldPos: new THREE.Vector3(), contactPoint: new THREE.Vector3(),
        normal: new THREE.Vector3(0, 1, 0),   // 本步接地点法线（主动侧倾稳定的参考平面）
        spinAngle: 0,
      });
    }

    this.gear = 0;
    this.reverse = false;
    this.reverseHold = 0;   // 近停车状态下持续踩刹车的累计时间（挂 R 挡的迟滞计时）
    this.shiftCooldown = 0;
    this.engineRpm = VEHICLE.engine.idleRpm;
    this.engineTorque = 0;
    this.fuel = VEHICLE.fuel.tankLiters;
    this.speedKmh = 0;
    this.accel = 0;
    this._prevSpeed = 0;
    this.grounded = false;
    this.groundedCount = 0;
    this.surface = 'dry';
    this.slipAngle = 0;
    this.skid = 0;
    this.airTime = 0;
    this.airMode = 'grounded';
    this.trickAxis = null;
    this.trickAngle = 0;
    this.trickLimit = VEHICLE.airAssist.maxTrickAngle;
    this.airRecoveryReason = '';
    this.airTrickCount = 0;
    this.airAngularRate = 0;
    this.airPitchRate = 0;
    this.airRollRate = 0;
    this.airYawRate = 0;
    this._resetAirController();
    this.lastContactPoint = null;
    this._tmp = {
      q: new THREE.Quaternion(), fwd: new THREE.Vector3(), right: new THREE.Vector3(),
      up: new THREE.Vector3(), down: new THREE.Vector3(), p: new THREE.Vector3(),
      v: new THREE.Vector3(), r: new THREE.Vector3(), vc: new THREE.Vector3(),
      wf: new THREE.Vector3(), wr: new THREE.Vector3(), n: new THREE.Vector3(),
      f: new THREE.Vector3(), t: new THREE.Vector3(),
    };
    this._surfaceDragMag = 0;
    this._waterDragMag = 0;   // 兼容诊断字段：场景已移除水体，恒为 0
    this._waterDragAccel = 0;
    this.submergedCount = 0;
    this.waterSub = 0;
  }

  get position() { const t = this.body.translation(); return new THREE.Vector3(t.x, t.y, t.z); }
  get quaternion() { const r = this.body.rotation(); return new THREE.Quaternion(r.x, r.y, r.z, r.w); }

  _axes() {
    const t = this._tmp;
    const q = t.q.set(this.body.rotation().x, this.body.rotation().y, this.body.rotation().z, this.body.rotation().w);
    t.fwd.set(0, 0, -1).applyQuaternion(q).normalize();
    t.right.set(1, 0, 0).applyQuaternion(q).normalize();
    t.up.set(0, 1, 0).applyQuaternion(q).normalize();
    t.down.copy(t.up).negate();
    const p = this.body.translation(); t.p.set(p.x, p.y, p.z);
    const v = this.body.linvel(); t.v.set(v.x, v.y, v.z);
    const a = this.body.angvel(); t.r.set(a.x, a.y, a.z);
    return t;
  }

  // 每步开始：根据当前轮速、档位、油门计算发动机转速与扭矩
  _updateDrivetrain(dt, c) {
    const E = VEHICLE.engine;
    const speed = this._tmp.v.length();

    // 倒挡逻辑（真实自动挡的 "R 挡迟滞"）：
    //   · 挂入 R 挡必须「持续踩住刹车」在近停车状态保持 reverseDwell（默认 0.45s）。
    //     旧实现只要 brake>0.65 且 |v|<1.2m/s 就立刻进倒挡 —— 全力刹停的最后一瞬自动变倒车，
    //     手指还压在 S 上车就往后冲（dyno 刹车段因此倒冲下坡出界、永远"刹不停"）。
    //   · 中途松开刹车 / 补油 / 车速回升都会清零计时：点刹、带刹入弯、拖刹过弯都不会误挂倒挡。
    //   · 倒挡中踩油门（W）且车速很低 → 回 D 挡，与原逻辑一致。
    if (this.reverse) {
      if (c.throttle > 0.35 && speed < 1.5) { this.reverse = false; this.reverseHold = 0; }
    } else if (c.brake > 0.65 && c.throttle < 0.1 && speed < 0.5) {
      this.reverseHold += dt;
      if (this.reverseHold >= E.reverseDwell) { this.reverse = true; this.reverseHold = 0; }
    } else {
      this.reverseHold = 0;
    }

    this.shiftCooldown = Math.max(0, this.shiftCooldown - dt);
    if (!this.reverse && this.shiftCooldown === 0) {
      // 升挡阈值：全油门 6800 rpm（redline-400），部分油门 6250 rpm。
      const upRpm = c.throttle > 0.5 ? E.redlineRpm - 400 : E.shiftUpRpm;
      // 换挡判据统一用「输出轴转速」groundRpm（由车速换算），不再取 max(engineRpm, groundRpm)：
      //   ① 起步时离合器打滑模拟（launchBlend）会把 engineRpm 直接顶到 ~7050，旧判据因此 0.35s 后就
      //      被迫 1→2 提前升挡，1 挡形同虚设；groundRpm 由真实车速决定，起步阶段不会被假高转骗到。
      //   ② 驱动轮打滑已由 _updateWheel 的 TCS（tcSlip）钳在 ~0.30，轮速与车速同比例增长，
      //      groundRpm 始终反映真实输出轴转速 → 既不会"打滑顶红线卡 1 挡"，也不会"打滑提前升挡"。
      const groundRpm = speed / VEHICLE.wheelRadius * E.gears[this.gear] * E.finalDrive * 60 / (2 * Math.PI);
      if (this.gear < E.gears.length - 1 && groundRpm > upRpm && c.throttle > 0.2) {
        this.gear++; this.shiftCooldown = 0.35;
      } else if (this.gear > 0 && groundRpm < E.shiftDownRpm) {
        // 降挡冷却 0.12s：重刹后再给油时 6→2 连降只需 ~0.5s（原 0.3s 连降太拖）；降挡后转速按齿比
        // 回升 ~1.3 倍（2100→~2750），仍远低于升挡阈值，不会来回横跳。
        this.gear--; this.shiftCooldown = 0.12;
      }
    }

    let drivenOmega = 0, n = 0;
    for (const w of this.wheels) if (w.drive) { drivenOmega += w.omega; n++; }
    drivenOmega /= Math.max(1, n);

    const ratio = this.reverse ? 4.20 : E.gears[this.gear];   // 倒挡齿比 3.10→4.20：倒车同样吃满附着，红线车速 ~68 km/h
    const wheelOmega = Math.abs(drivenOmega);
    // 先把车轮角速度(rad/s)换算成发动机转速(rpm)，再与怠速 rpm 比较。
    // 之前把 idleRpm(800, 单位 rpm) 当成 rad/s 一起乘 60/2π，
    // 结果目标转速永远被钳在红线 7200，档位瞬间升到 6 挡且车几乎不动。
    const fromWheels = wheelOmega * ratio * E.finalDrive * 60 / (2 * Math.PI);
    let targetRpm = clamp(Math.max(E.idleRpm, fromWheels), E.idleRpm, E.redlineRpm);
    // 起步/低速大油门时模拟离合器打滑：发动机先抬到有效扭矩区间，
    // 而不是被静止车轮锁死在怠速 800rpm（低转扭矩输出偏弱）。
    const launchBlend = clamp(c.throttle, 0, 1) * clamp(1 - fromWheels / 2800, 0, 1);
    if (!this.reverse) targetRpm = Math.max(targetRpm, E.idleRpm + launchBlend * (E.shiftUpRpm - E.idleRpm));
    this.engineRpm += (targetRpm - this.engineRpm) * Math.min(1, dt * 9.0);
    this.engineRpm = clamp(this.engineRpm, E.idleRpm, E.redlineRpm);

    const u = clamp((this.engineRpm - 1000) / 6200, 0, 1);
    // 大排量自吸的扭矩平台：全转速区间保持 94~100% 峰值扭矩（中段 100%，红线处 94%）。
    const curve = 0.94 + 0.06 * Math.sin(Math.PI * u);
    const throttleEff = this.reverse ? c.brake : c.throttle;
    this.engineTorque = E.maxTorque * curve * throttleEff;
    // 断油限速：R 挡没有更高挡位可升，输出轴转速顶到红线就必须切油（ECU rev limiter）。
    // 旧实现 engineRpm 只是被钳在 7200，扭矩照出不误 → 按住 S 倒车能一路加速到 130+ km/h。
    // 倒挡红线车速 = 7200rpm ÷ (4.2×4.3) × 2π/60 × 0.46m ≈ 19.2 m/s ≈ 69 km/h。
    this.revLimited = this.reverse && fromWheels > E.redlineRpm - 80;
    if (this.fuel <= 0 || this.revLimited) this.engineTorque = 0;

    // 发动机制动（松油门拖拽）：真实车带挡滑行时，发动机泵气+摩擦损失经传动系反拖驱动轮，
    // 减速度约 0.03~0.1g（低挡高转最明显、高挡很小）。旧实现松油门 engineTorque=0 → 驱动轮
    // 完全自由滚动，高速松油门几乎不减速，像一直挂着空挡滑行。
    // 拖拽扭矩随转速比例增长（怠速≈0），由 _updateWheel 的滑移平衡求解自然转化为轮端制动力。
    const offGas = throttleEff < 0.05 && c.brake < 0.05;
    const engBrake = offGas
      ? E.brakingTorque * clamp((this.engineRpm - E.idleRpm) / (E.redlineRpm - E.idleRpm), 0, 1)
      : 0;

    // 前后扭矩分配：AWD 默认后驱偏置（E.frontTorqueShare，0.5 即前后 50:50）。
    // 原因：直线加速时载荷向后再分配，前轴只扛 ~1/3 车重；50:50 均分会让轻载的前轮先突破附着极限空转
    // （Pacejka 过峰值后纵向力反而下降），白白损失起步牵引力并把转速打高、触发提前升挡。
    // 符号：正 = 前进方向。倒挡把「驱动扭矩」反号即可；发动机制动永远与当前旋转方向相反，
    // 所以整项 (engineTorque - engBrake) 一起乘 -1（旧实现用 -Math.abs 把倒挡滑行的拖拽扭矩
    // 也反成了"倒车驱动力"，松 S 后车反而越滑越快）。
    // 氮气轮端扭矩（Abilities 的 extraTorque 通道）：仅在前进挡给油时叠加，仍走轮胎附着/TCS，
    // 不会凭空改车速；倒车、松油门或空燃尽时不生效。
    const boostTorque = !this.reverse && c.throttle > 0.05 && this.boost?.active
      ? (this.boost.extraTorque || 0)
      : 0;
    const totalDrive = (this.engineTorque - engBrake) * (this.reverse ? -1 : 1) * ratio * E.finalDrive * E.efficiency
      + boostTorque;
    const frontShare = E.frontTorqueShare ?? 0.5;
    let nf = 0, nr = 0;
    for (const w of this.wheels) if (w.drive) { if (w.front) nf++; else nr++; }
    this.driveTorque = totalDrive / Math.max(1, n);              // 兼容诊断：四轮均分基准值
    this.driveTorqueFront = totalDrive * frontShare / Math.max(1, nf);
    this.driveTorqueRear = totalDrive * (1 - frontShare) / Math.max(1, nr);
  }

  _updateWheel(w, dt, c) {
    const T = this._tmp, V = VEHICLE, S = V.suspension;
    const t = T;
    const av = this.body.angvel();
    // 轮轴连接点（车体局部 → 世界）
    w.worldPos.copy(w.local).applyQuaternion(t.q).add(t.p);
    // 射线：排除所有动态刚体，只打地形等静态碰撞体
    const ray = new this.R.Ray(
      { x: w.worldPos.x, y: w.worldPos.y, z: w.worldPos.z },
      { x: t.down.x, y: t.down.y, z: t.down.z }
    );
    const maxToi = S.restLength + V.wheelRadius + 0.30;
    // 第四参数 filterFlags 排除动态刚体，射线不会打到自己的底盘。
    // 【必须用 castRayAndGetNormal】rapier 0.17 的 castRay() 返回 RayColliderHit，只有 collider/timeOfImpact，
    // 根本没有 normal 字段！旧实现读 hit.normal 恒为 undefined → 一直走 t.n.copy(t.up) 回退分支，
    // 相当于把「车身 up」当成了地面法线：
    //   · 坡道上弹簧力沿车身 up 而非真实法面、轮胎力也不在真实接触平面内；
    //   · 主动侧倾稳定 _applyRollAssist 用平均法线算相对侧倾 → N≡up → 相对侧倾恒为 0 → 安全网是死代码。
    // 车轮射线只打地形：排除护栏/布景等非地形 collider。
    // 之前射线会命中护栏 cuboid（顶面≈地面+1.0m）→ 弹簧把车顶上护栏、再骑栏、轮胎穿横梁。
    // 用 filterPredicate 过滤掉 terrain.railColliders 里的所有 collider（只留地面）。
    const railSet = this._railSet || (this._railSet = (() => {
      const s = new Set();
      const rc = this.terrain && this.terrain.railColliders;
      if (rc && rc.length) for (const c of rc) s.add(c);
      return s;
    })());
    // 签名: (ray, maxToi, solid, filterFlags, filterGroups, filterExcludeCollider, filterExcludeRigidBody, filterPredicate)
    const hit = this.world.castRayAndGetNormal(
      ray, maxToi, true, this.R.QueryFilterFlags.EXCLUDE_DYNAMIC,
      undefined, undefined, undefined,
      (col) => !railSet.has(col),
    );
    w.contact = false; w.load = 0; w.comp = 0; w.slip = 0; w.slipAngle = 0; w.submerged = 0;
    if (hit) {
      const toi = hit.timeOfImpact ?? hit.toi;
      const length = toi - V.wheelRadius;
      if (length <= S.restLength + 0.02) {
        w.contact = true;
        w.suspLen = clamp(length, 0.02, S.restLength);
        const compression = Math.max(0, S.restLength - w.suspLen);
        w.comp = compression;   // 供防倾杆比较左右轮压缩差（腾空轮 comp=0 = 悬挂全伸长 droop）

        // 接触点与真实地面法线（法线统一翻到与车身 up 同向 → 弹簧/轮胎力永远是"支撑"方向）
        w.contactPoint.set(
          w.worldPos.x + t.down.x * toi,
          w.worldPos.y + t.down.y * toi,
          w.worldPos.z + t.down.z * toi
        );
        if (hit.normal) t.n.set(hit.normal.x, hit.normal.y, hit.normal.z);
        else t.n.copy(t.up);
        if (!(t.n.lengthSq() > 1e-8)) t.n.copy(t.up);
        t.n.normalize();
        if (t.n.dot(t.up) < 0) t.n.negate();

        // 连接点速度（含车身旋转贡献），用于悬挂阻尼
        t.r.copy(w.worldPos).sub(t.p);
        t.vc.set(av.y * t.r.z - av.z * t.r.y, av.z * t.r.x - av.x * t.r.z, av.x * t.r.y - av.y * t.r.x).add(t.v);
        // susVel > 0：悬挂正在压缩；< 0：正在回弹（伸张）。
        // 物理上它是「轮心到地面距离的缩短速率」= 射线长度 L 的变化率取负，对静态地面：
        //   dL/dt = -(n·v_c + L·n·(ω×d)) / (n·d)，  susVel = -dL/dt
        // 旧实现用 -vc.y（车身绝对垂向速度）代替，把"整车沿坡爬升"误当成悬挂回弹、"整車下坡"误当成压缩：
        //   · 上坡 50km/h：vc.y≈+1.3m/s → 回弹阻尼 -9kN/轮反向把车身按进限位块（comp 26~30cm，悬挂形同坐死）；
        //   · 下坡/过坎：vc.y<0 → 压缩阻尼 +7kN/轮把车顶离地面（四轮微腾空 → 落地被横坡绊翻）。
        // 现在用射线长度变化率：车身与地面平行移动（爬坡/下坡/侧坡）时 susVel≈0，只有真正相对地面压缩/伸张才有阻尼。
        const nd = t.n.dot(t.down);                       // 平地为 -1；极端侧挂时趋近 0
        let susVel;
        if (nd < -0.25) {
          const wx = av.y * t.down.z - av.z * t.down.y;   // ω×down
          const wy = av.z * t.down.x - av.x * t.down.z;
          const wz = av.x * t.down.y - av.y * t.down.x;
          susVel = (t.n.x * t.vc.x + t.n.y * t.vc.y + t.n.z * t.vc.z
            + toi * (t.n.x * wx + t.n.y * wy + t.n.z * wz)) / nd;
        } else {
          susVel = -t.vc.y;
        }
        susVel = clamp(susVel, -14, 14);                  // 数值安全：单步内不可能超过 14m/s 的压缩速度
        const damper = susVel > 0 ? S.compressionDamp : S.relaxationDamp;
        let spring = S.stiffness * compression + damper * susVel;
        // 触底限位：最后一段行程刚度线性加倍，防止底盘砸地
        const bump = compression - (S.restLength - S.bumpStop);
        if (bump > 0) spring += S.stiffness * 2.5 * bump;
        spring = clamp(spring, 0, S.maxForce);
        w.load = spring;

        w.normal.copy(t.n);
        t.f.copy(t.n).multiplyScalar(spring);
        this.body.addForceAtPoint(t.f, w.contactPoint, true);

        // 轮胎坐标系：转向绕接触面法线，再投影到接触平面
        // Ackermann 转向几何：内侧前轮转角大于外侧，减少低速转弯轮胎拖拽与磨损。
        // 满舵时内/外轮差约 8.7°（轴距3.24m/轮距1.72m，经 SOTA 调研确认）。
        // 赛车常用部分 Ackermann：高速时衰减以降低转向敏感度。
        let targetSteer = 0;
        if (w.front) {
          // 速度自适应转角：steerSpeedFalloff 接线（此前是死参数导致高速满舵 5m 半径≈15g 失控）
          const speedKmh = this._tmp.v.length() * 3.6;
          const steerFactor = clamp(1 - V.steerSpeedFalloff * speedKmh, 0.20, 1);
          const base = -c.steer * V.steerMax * steerFactor;
          const speedMps = this._tmp.v.length();
          const ackPct = Math.max(0.15, 1 - speedMps / 45); // 低速100%，高速衰减到15%
          const isRight = w.local.x > 0;
          const turningRight = base < 0;
          const isInner = turningRight ? isRight : !isRight;
          // wheelbase 2*wheelbaseHalf, track 2*trackHalf
          const L = V.wheelbaseHalf * 2, T = V.trackHalf * 2;
          const steerAbs = Math.abs(base);
          const R = steerAbs > 0.001 ? L / Math.tan(steerAbs) : 1e6;
          const delta = Math.atan(L / (R + (isInner ? -T / 2 : T / 2)));
          targetSteer = Math.sign(base) * (steerAbs * (1 - ackPct) + delta * ackPct);
        }
        w.steer += (targetSteer - w.steer) * Math.min(1, dt * V.steerRate);
        t.wf.copy(t.fwd).applyAxisAngle(t.n, w.steer);
        t.wf.addScaledVector(t.n, -t.wf.dot(t.n)).normalize();
        t.wr.crossVectors(t.wf, t.n).normalize();

        // 接触点速度 → 纵向 / 侧向滑移
        t.r.copy(w.contactPoint).sub(t.p);
        t.vc.set(
          av.y * t.r.z - av.z * t.r.y,
          av.z * t.r.x - av.x * t.r.z,
          av.x * t.r.y - av.y * t.r.x
        ).add(this._tmp.v);
        const vLong = t.vc.dot(t.wf), vLat = t.vc.dot(t.wr);
        const denom = Math.max(Math.abs(vLong), 2.2);
        w.slip = (w.omega * V.wheelRadius - vLong) / denom;
        w.slipAngle = Math.atan2(vLat, denom);

        const surf = this.terrain.surfaceAt(w.contactPoint.x, w.contactPoint.z);
        const sp = t.vc.length();
        w.surface = surf.type;
        const mu = surf.mu;
        const maxLong = Math.max(1, mu * spring);
        const maxLat = maxLong;
        const fyRaw = Math.sign(vLat) * maxLat * pacejka(Math.abs(w.slipAngle), 6.2, 1.35);
        const fy = -fyRaw; // 侧向力方向始终阻碍侧滑
        const latRatio = clamp(Math.abs(fy) / maxLong, 0, 0.995);
        const circle = Math.sqrt(1 - latRatio * latRatio);

        // 纵向力由滑移率经 Pacejka 曲线给出；驱动扭矩先改变轮速，再转化为地面力
        let fx = mu * spring * pacejka(clamp(w.slip, -3, 3), 8.5, 1.42) * circle;

        // 泥地 / 沙石的粘滞与滚动阻力按整车施加一次（不是逐轮叠加——逐轮叠加会达 2.7~5g 撞墙急停）。
        // 这里只把最强表面的阻力候选存起来，统一在 step() 里按整车施加一次。
        if (surf.viscous || surf.quadratic) {
          const drag = Math.min(9000, surf.viscous * sp + surf.quadratic * sp * sp);
          if (drag > (this._surfaceDragMag || 0)) {
            this._surfaceDragMag = drag;
            this._surfaceDragDir = (this._surfaceDragDir || new THREE.Vector3()).copy(t.vc).normalize();
          }
        }
        if (Number.isFinite(surf.rolling)) {
          this._rollingSum += surf.rolling;
          this._rollingN += 1;
        }

        t.f.copy(t.wf).multiplyScalar(fx).addScaledVector(t.wr, fy);
        this.body.addForceAtPoint(t.f, w.contactPoint, true);

        // 车轮转动惯量积分：扭矩 - 地面反作用扭矩
        const brakeSign = Math.abs(vLong) > 0.8 ? Math.sign(vLong) : Math.sign(w.omega || 1);
        // 倒挡时 S 键是倒车油门（throttleEff=c.brake），不再同时当制动：旧实现里倒挡制动扭矩
        // 与前轴倒车驱动力矩对顶（前轮被推着正转、后轮倒转），倒车只能爬 2~3km/h。
        // 倒车中踩 W（油门）：先当制动把倒车刹住（速度 <1.5m/s 后置 reverse=false 切回 D 挡），
        // 否则旧逻辑在倒车速度较高时按 W 既不制动也不驱动，要空等几秒才有反应。
        let svcBrake = this.reverse ? 0 : c.brake;
        if (this.reverse && c.throttle > 0.35) svcBrake = Math.max(svcBrake, c.throttle);
        const brakeTorque = (w.front ? V.brakeTorqueMax : V.brakeTorqueMax * 0.75) * svcBrake
          + (w.front ? 0 : V.handbrakeTorque * (c.handbrake ? 1 : 0));
        const drive = w.drive ? (w.front ? this.driveTorqueFront : this.driveTorqueRear) : 0;
        const reqTorque = drive - brakeTorque * brakeSign;   // 轮端净需求扭矩（地面反作用之前）
        const net = reqTorque - fx * V.wheelRadius;
        // 驱动轮轮速求解分两种工况（μ 提高后原来的显式积分在 μ=1.5 会数值发散：Pacejka 低滑移区斜率
        // ~9e4 N/单位滑移，120Hz + 轮惯量 1.35 kg·m² 的环路增益 50+，滑移率在相邻两步 ±3 横跳、
        // 平均纵向力塌掉，表现为"高附着路面反而越抓越走不动"。下面两条分支都无条件稳定）：
        //   ① 需求力 ≤ 峰值附着：驱动力矩被地面"吃住"，车轮落在平衡滑移率。直接由 Pacejka 反函数
        //      P(s)=reqF/peakF → s = tan(asin(r)/C)/B 一步解出，力 = 需求力（完全等于轮端扭矩/R）。
        //   ② 需求力 > 峰值附着：轮胎饱和，按转动惯量积分让车轮空转/抱死，并用 TCS 把滑移率钳在
        //      E.tcSlip（Pacejka 峰值 slip≈0.235 附近，0.30 处仍有 99.2% 附着）——多余扭矩不再变成
        //      空转冒烟（slip>1 后附着跌到 ~82%，等于扭矩越大越慢），四条胎都贴着峰值附着工作。
        // 非驱动轮（drive=0：滑行/制动）走 ② 的隐式积分 + 真抱死逻辑，与原手感一致。
        const peakF = mu * spring * circle;                  // 纵向峰值附着（Pacejka 峰值 = 1.0×μN）
        const reqF = reqTorque / V.wheelRadius;              // 轮胎需要传递的纵向力
        const tcSlip = V.engine.tcSlip || 0;
        let newOmega;
        if (drive !== 0 && Math.abs(reqF) < peakF * 0.999) {
          const r = reqF / peakF;
          const s = Math.tan(Math.asin(r) / 1.42) / 8.5;     // 平衡滑移率（上升段）
          newOmega = (vLong + s * denom) / V.wheelRadius;
        } else {
          // 对轮胎纵向刚度做一阶隐式线性化：ω' = ω + (net/I)·dt / (1 + (dt/I)·(dFx/dslip)·R²/denom)
          const sCl = clamp(w.slip, -3, 3);
          const Bs = 8.5 * sCl;
          const dFxds = Math.abs(w.slip) < 3
            ? mu * spring * circle * Math.cos(1.42 * Math.atan(Bs)) * (1.42 * 8.5) / (1 + Bs * Bs)
            : 0;
          const stiff = Math.max(0.2, 1 + (dFxds * V.wheelRadius * V.wheelRadius / denom) * (dt / V.wheelInertia));
          newOmega = clamp(w.omega + (net / V.wheelInertia * dt) / stiff, -280, 280);
          // TCS：驱动轮滑移率上限（正向 drive>0 钳上界，倒挡 drive<0 钳下界）
          if (tcSlip > 0 && drive !== 0) {
            if (drive > 0) {
              const capOmega = (vLong + tcSlip * denom) / V.wheelRadius;
              if (newOmega > capOmega) newOmega = Math.max(0, capOmega);
            } else {
              const capOmega = (vLong - tcSlip * denom) / V.wheelRadius;
              if (newOmega < capOmega) newOmega = Math.min(0, capOmega);
            }
          }
          // 真抱死：制动时车轮锁死在 0，不允许穿过 0 反转。旧判据只看"穿越 0 的那一步"，
          // 下一帧从 0 出发若制动力矩 > 轮胎回正力矩又会反向冲出去（重刹时后轴载荷转移到前轴，
          // 后轮被 2475 N·m 制动扭矩一路倒转到 -280 rad/s 上限，视觉上轮子倒转、后轮制动只剩 82%）。
          // 现在：已锁死在 0 的非驱动轮在制动期间保持 0（抱死滑移由 ω=0 的 slip 自然给出）。
          if (brakeTorque > 0 && (w.omega * newOmega < 0 || (drive === 0 && w.omega === 0 && newOmega !== 0))) newOmega = 0;
        }
        w.omega = newOmega;
        w.spinAngle += w.omega * dt;

        // 表面粒子：泥浆/沙石/干地打滑扬尘
        const skid = Math.abs(w.slip) * Math.abs(vLong) + Math.abs(vLat);
        if ((surf.type === 'mud' || skid > 6) && sp > 3) {
          const fxType = surf.type === 'gravel' ? 'dry' : surf.type === 'asphalt' ? 'dry' : surf.type;
          this.effects?.emit(fxType, w.contactPoint, t.vc, Math.min(1, skid / 16), dt);
        }
      }
    }

    if (!w.contact) {
      // 悬空时轮胎空转衰减；轮子垂到自然行程（droop）
      w.omega *= Math.exp(-dt * 0.35);
    }
  }

  _applyAeroAndResistance(dt) {
    const t = this._tmp, A = VEHICLE.aero, v = t.v;
    const speed = v.length();
    if (speed > 0.05) {
      const dragMag = 0.5 * A.airDensity * A.dragCoefficient * A.frontalArea * speed * speed;
      t.f.copy(v).multiplyScalar(-dragMag / speed);
      this.body.addForce(t.f, true);
      // 下压力沿车身 -up，转弯与跳跃落地更稳
      const df = A.downforceCoeff * speed * speed;
      t.f.copy(t.up).multiplyScalar(-df);
      this.body.addForce(t.f, true);
      // 滚动阻力：只有接地的轮胎才产生滚阻（按接地轮比例折算），腾空时不应被"滚动阻力"减速
      const rolling = Number.isFinite(this.surfaceRolling) ? this.surfaceRolling : VEHICLE.rollingResistance;
      const rr = rolling * VEHICLE.mass * VEHICLE.gravity * (this.groundedCount / 4);
      if (rr > 0) {
        t.f.copy(v).multiplyScalar(-rr / speed);
        this.body.addForce(t.f, true);
      }
    }
    // 氮气技能：沿车头方向施加真实推力（受牛顿力学约束，不是瞬移）
    const b = this.boost;
    if (b && b.active && b.extraThrust) {
      t.f.copy(t.fwd).multiplyScalar(b.extraThrust);
      this.body.addForce(t.f, true);
    }
  }

  // 防倾杆（anti-roll bar / sway bar）：真实车前后轴标配的横向稳定杆。
  // 同一车轴左右轮悬挂压缩量 cL、cR 不同（车身侧倾）时，扭杆产生一对大小相等、方向相反的
  // 垂向力：压缩多的一侧被向上顶（+F），压缩少的一侧被向下压（−F），F = k_arb·(cL−cR)。
  //  · 合力为零 → 不改变总载荷/车高；力偶 = F·轮距 → 纯侧倾恢复力矩，抑制车身侧倾。
  //  · 内侧轮离地（comp=0）时仍成立：力偶继续托住车身（等效力矩），不会像纯弹簧那样一路滚过去。
  //  · 只依赖本步各轮的压缩量，在 _updateWheel 之后施加；两轮同高（含腾空/飞坡）时 Δc=0 → 不影响特技空翻。
  _applyAntiRoll() {
    const S = VEHICLE.suspension, t = this._tmp;
    if (!S.antiRollFront && !S.antiRollRear) return;
    for (let axle = 0; axle < 2; axle++) {
      const k = axle === 0 ? S.antiRollFront : S.antiRollRear;
      if (!k) continue;
      const a = this.wheels[axle * 2], b = this.wheels[axle * 2 + 1];
      if (!a.contact && !b.contact) continue;          // 整轴腾空：无地面基准
      let F = k * (a.comp - b.comp);
      F = clamp(F, -S.antiRollMax, S.antiRollMax);
      if (F === 0) continue;
      t.f.copy(t.up).multiplyScalar(F);
      this.body.addForceAtPoint(t.f, a.worldPos, true);
      t.f.copy(t.up).multiplyScalar(-F);
      this.body.addForceAtPoint(t.f, b.worldPos, true);
    }
  }

  // 主动侧倾稳定（安全网）：以接地轮的平均法线为参考平面，只纠正"绕车身纵轴"的侧倾，不管俯仰
  // （爬 40° 陡坡时俯仰 40° 不应触发）。侧倾角在 dead 死区内完全不介入；超限后按 PD 施加恢复力矩。
  // 整轴/全车腾空（groundedCount=0）直接返回 → 空中的侧滚特技完全由 airControl 控制，不受影响。
  _applyRollAssist() {
    const S = VEHICLE.suspension, t = this._tmp;
    const K = S.rollAssistK || 0, C = S.rollAssistC || 0, dead = S.rollAssistDead ?? 0.17;
    if ((!K && !C) || this.groundedCount === 0) return;
    // 接触面平均法线（世界系）
    let nx = 0, ny = 0, nz = 0;
    for (const w of this.wheels) if (w.contact) { nx += w.normal.x; ny += w.normal.y; nz += w.normal.z; }
    const nl = Math.hypot(nx, ny, nz);
    if (nl < 1e-4) return;
    nx /= nl; ny /= nl; nz /= nl;
    // 把法线投影到车身系：偏航不影响侧倾；nx_b = N·right, ny_b = N·up
    const nxB = nx * t.right.x + ny * t.right.y + nz * t.right.z;
    const nyB = nx * t.up.x + ny * t.up.y + nz * t.up.z;
    const roll = Math.atan2(-nxB, nyB);         // 车身相对接触面的侧倾角（右侧下沉为正）
    const a = Math.abs(roll);
    if (a <= dead) return;
    const av = this.body.angvel();
    const rate = av.x * t.fwd.x + av.y * t.fwd.y + av.z * t.fwd.z;   // 绕纵轴的侧倾角速度
    const tau = clamp(-(K * (roll - Math.sign(roll) * dead) + C * rate), -S.rollAssistMaxTorque, S.rollAssistMaxTorque);
    t.f.copy(t.fwd).multiplyScalar(tau);
    this.body.addTorque(t.f, true);
  }

  // 空中姿态：有界特技 + 硬速率约束 + 失速/近地自动回正。
  // 旧实现每步恒定加扭矩且没有阻尼，按住 S 3 秒可加速到 13 rad/s 并无限翻滚。
  // 新实现直接约束刚体的体轴角速度（等价于带执行器上限的姿态控制系统）：
  //   ① 一次腾空只允许一个轴向的特技，累计最多 2π；到顶/松键/超时/被甩飞立即锁入 recover；
  //   ② 角加速度与角速度都有硬上限，碰撞产生的异常角速度在下个固定步被钳回；
  //   ③ recover 阶段用 PD 把 up 对齐世界 up、阻尼偏航，落地前不再响应特技输入；
  //   ④ 起跳瞬间已按住的输入不算特技，必须松开或换向后再按（防止全油门过坡自动前翻）。
  _resetAirController() {
    this._airPhase = false;
    this._trip = false;
    this._airMode = 'grounded';
    this._airTrickAxis = null;
    this._airTrickDir = 0;
    this._airTrickAngle = 0;
    this._airInputGrace = 0;
    this._airArmedPitch = true;
    this._airArmedRoll = true;
    this._airLaunchPitch = 0;
    this._airLaunchRoll = 0;
    this._airForced = false;
    this._airRecoveryReason = '';
    this._airLaunchRollRate = 0;
    this._airLaunchPitchRate = 0;
    this._airLaunchYawRate = 0;
  }

  _airControl(dt, c) {
    const t = this._tmp, A = VEHICLE.airAssist;
    if (this.grounded) {
      if (this._airPhase || this._airMode !== 'grounded') {
        this.airTrickCount = 0;
      }
      this.airTime = 0;
      this.airMode = 'grounded';
      this.trickAxis = null;
      this.trickAngle = 0;
      this.airRecoveryReason = '';
      this.airAngularRate = 0;
      this.airPitchRate = 0;
      this.airRollRate = 0;
      this.airYawRate = 0;
      this._resetAirController();
      return;
    }

    const av = this.body.angvel();
    let pitchRate = av.x * t.right.x + av.y * t.right.y + av.z * t.right.z;
    let rollRate = av.x * t.fwd.x + av.y * t.fwd.y + av.z * t.fwd.z;
    let yawRate = av.x * t.up.x + av.y * t.up.y + av.z * t.up.z;
    const first = !this._airPhase;
    if (first) {
      this._airPhase = true;
      this.airTime = dt;
      this.airTrickCount = 0;
      this.trickAngle = 0;
      this.trickAxis = null;
      this.airRecoveryReason = '';
      this._airLaunchRollRate = rollRate;
      this._airLaunchPitchRate = pitchRate;
      this._airLaunchYawRate = yawRate;
      // 失控离地判定：离地姿态已明显歪斜、横滚/俯仰角速度过大或总角速度异常。
      this._trip = Math.abs(rollRate) > A.tripRollRate
        || t.up.y < A.tripUpY
        || Math.abs(pitchRate) > A.tripPitchRate
        || Math.hypot(pitchRate, rollRate, yawRate) > A.tripAngularRate;
      this._airForced = this._trip;
      this._airMode = this._trip ? 'recover' : 'ready';
      if (this._trip) this._airRecoveryReason = 'trip';
      // 起跳时已按住的轴先解除武装；观察到回中或反向后才允许触发，避免 W 全油门过坡自动前翻。
      const p0 = clamp(+c.airPitch || 0, -1, 1), r0 = clamp(+c.airRoll || 0, -1, 1);
      this._airLaunchPitch = Math.abs(p0) > 0.1 ? Math.sign(p0) : 0;
      this._airLaunchRoll = Math.abs(r0) > 0.1 ? Math.sign(r0) : 0;
      this._airArmedPitch = this._airLaunchPitch === 0;
      this._airArmedRoll = this._airLaunchRoll === 0;
      this._airInputGrace = 0;
    } else {
      this.airTime += dt;
    }

    const airPitch = clamp(+c.airPitch || 0, -1, 1);
    const airRoll = clamp(+c.airRoll || 0, -1, 1);
    if (!this._airArmedPitch && (Math.abs(airPitch) <= 0.1 || Math.sign(airPitch) !== this._airLaunchPitch)) {
      this._airArmedPitch = true;
    }
    if (!this._airArmedRoll && (Math.abs(airRoll) <= 0.1 || Math.sign(airRoll) !== this._airLaunchRoll)) {
      this._airArmedRoll = true;
    }

    // 长滞空保险：无论玩家是否一直按键，超过 maxAirTime 后永久进入恢复态。
    if (!this._airForced && this.airTime > A.maxAirTime) {
      this._airForced = true;
      if (this._airMode !== 'trick' && this._airMode !== 'recover') this._airRecoveryReason = 'air-time-limit';
    }

    // 近地保护：下降阶段离地不足阈值时提前回正，避免车顶/车侧砸地后再弹起翻滚。
    let clearance = null;
    if (this.terrain && typeof this.terrain.heightOnMesh === 'function') {
      const gy = this.terrain.heightOnMesh(t.p.x, t.p.z);
      if (Number.isFinite(gy)) clearance = t.p.y - gy;
    }
    const nearGround = clearance !== null
      && this.airTime > A.nearGroundMinAirTime
      && ((t.v.y < -0.4 && clearance < A.nearGroundHeight) || clearance < 1.7);

    // 允许触发特技的窗口：未锁死、未超时、未近地。
    if (this._airMode !== 'recover' && this._airMode !== 'trick') {
      if (this._airForced) {
        this._airMode = 'recover';
        if (!this._airRecoveryReason) this._airRecoveryReason = 'air-time-limit';
      } else if (nearGround) {
        this._airMode = 'recover';
        this._airRecoveryReason = 'near-ground';
      } else if (this.airTime > A.maxTrickTime) {
        this._airMode = 'recover';
        this._airRecoveryReason = 'trick-window-closed';
      } else {
        const canPitch = this._airArmedPitch && Math.abs(airPitch) > 0.1;
        const canRoll = this._airArmedRoll && Math.abs(airRoll) > 0.1;
        if (canPitch || canRoll) {
          const usePitch = canPitch && (!canRoll || Math.abs(airPitch) >= Math.abs(airRoll));
          this._airMode = 'trick';
          this._airTrickAxis = usePitch ? 'pitch' : 'roll';
          this._airTrickDir = Math.sign(usePitch ? airPitch : airRoll);
          this._airTrickAngle = 0;
          this._airInputGrace = A.inputGrace;
          this.airTrickCount++;
        } else {
          this._airMode = 'stabilize';
        }
      }
    }

    if (this._airMode === 'trick') {
      const axis = this._airTrickAxis;
      const dir = this._airTrickDir;
      const pInput = clamp(+c.airPitch || 0, -1, 1), rInput = clamp(+c.airRoll || 0, -1, 1);
      const held = axis === 'pitch'
        ? Math.abs(pInput) > 0.1 && Math.sign(pInput) === dir
        : Math.abs(rInput) > 0.1 && Math.sign(rInput) === dir;
      if (held) this._airInputGrace = A.inputGrace;
      else this._airInputGrace = Math.max(0, this._airInputGrace - dt);

      // 只累计当前特技轴上的正向转角；反向初速先被制动，不倒退计分。
      const rateAlong = (axis === 'pitch' ? pitchRate : rollRate) * dir;
      this._airTrickAngle = Math.max(0, this._airTrickAngle + rateAlong * dt);

      let reason = '';
      if (this._airForced) reason = 'air-time-limit';
      else if (nearGround) reason = 'near-ground';
      else if (this._airTrickAngle >= A.maxTrickAngle) reason = 'angle-limit';
      else if (this._airInputGrace <= 0) reason = 'input-released';
      else if (this.airTime > A.maxTrickTime) reason = 'trick-window-closed';
      if (reason) {
        this._airTrickAngle = Math.min(this._airTrickAngle, A.maxTrickAngle);
        this._airMode = 'recover';
        this._airRecoveryReason = reason;
        this._airTrickAxis = null;
      }
    }

    let pitchAlpha, rollAlpha, yawAlpha;
    let capPitch, capRoll, capYaw;
    if (this._airMode === 'trick' && this._airTrickAxis) {
      const axis = this._airTrickAxis, dir = this._airTrickDir;
      const targetPitch = axis === 'pitch' ? dir * A.trickRate : 0;
      const targetRoll = axis === 'roll' ? dir * A.trickRollRate : 0;
      pitchAlpha = clamp(A.trickRateGain * (targetPitch - pitchRate), -A.trickPitchAccel, A.trickPitchAccel);
      rollAlpha = clamp(A.trickRateGain * (targetRoll - rollRate), -A.trickRollAccel, A.trickRollAccel);
      yawAlpha = clamp(-A.yawAccelDamp * yawRate, -A.yawAccelMax, A.yawAccelMax);
      capPitch = A.maxPitchRate; capRoll = A.maxRollRate; capYaw = A.maxYawRate;
    } else {
      // 回正 PD：误差轴 e = up × 世界 up = (-up.z, 0, up.x)，投影到车身 right / fwd 两轴。
      let ex = -t.up.z, ez = t.up.x;
      const errLen = Math.hypot(ex, ez);
      if (errLen < 0.02 && t.up.y < 0) {
        // 完全倒扣（up≈-ŷ）：旋转轴退化，固定选车身 right 的水平分量作为扶正方向。
        ex = t.right.x; ez = t.right.z;
        const hl = Math.hypot(ex, ez);
        if (hl < 0.2) { ex = 1; ez = 0; } else { ex /= hl; ez /= hl; }
      } else if (t.up.y < 0) {
        ex /= errLen; ez /= errLen;
      }
      const errPitch = ex * t.right.x + ez * t.right.z;
      const errRoll = ex * t.fwd.x + ez * t.fwd.z;
      pitchAlpha = clamp(A.levelAccelK * errPitch - A.levelAccelC * pitchRate,
        -A.recoveryPitchAccel, A.recoveryPitchAccel);
      rollAlpha = clamp(A.levelAccelK * errRoll - A.levelAccelC * rollRate,
        -A.recoveryRollAccel, A.recoveryRollAccel);
      yawAlpha = clamp(-A.yawAccelDamp * yawRate, -A.yawAccelMax, A.yawAccelMax);
      capPitch = A.maxPitchRate;
      capRoll = A.maxRollRate;
      capYaw = A.maxYawRate;
    }

    // 进入 recover 时不做“瞬间掉速”：已超过恢复巡航上限的角速度按角加速度限幅逐步
    // 制动（软上限 = max(恢复上限, 当前速率)），避免模式切换那一步出现角速度断崖。
    // 真正的外部冲击仍会被总上限/体轴硬上限在单步内安全钳制。
    const recovering = this._airMode === 'recover';
    const softPitch = recovering ? Math.max(A.recoveryMaxPitchRate, Math.abs(pitchRate)) : capPitch;
    const softRoll = recovering ? Math.max(A.recoveryMaxRollRate, Math.abs(rollRate)) : capRoll;
    const softYaw = recovering ? Math.max(A.recoveryMaxYawRate, Math.abs(yawRate)) : capYaw;
    pitchRate = clamp(clamp(pitchRate + pitchAlpha * dt, -capPitch, capPitch), -softPitch, softPitch);
    rollRate = clamp(clamp(rollRate + rollAlpha * dt, -capRoll, capRoll), -softRoll, softRoll);
    yawRate = clamp(clamp(yawRate + yawAlpha * dt, -capYaw, capYaw), -softYaw, softYaw);
    const total = Math.hypot(pitchRate, rollRate, yawRate);
    if (total > A.maxTotalRate) {
      const f = A.maxTotalRate / total;
      pitchRate *= f; rollRate *= f; yawRate *= f;
    }
    t.f.copy(t.right).multiplyScalar(pitchRate)
      .addScaledVector(t.fwd, rollRate)
      .addScaledVector(t.up, yawRate);
    this.body.setAngvel({ x: t.f.x, y: t.f.y, z: t.f.z }, true);

    // 公开诊断（HUD / 实时验收 / 单元测试共用，避免触碰私有字段）。
    this.airMode = this._airMode;
    this.trickAxis = this._airMode === 'trick' ? this._airTrickAxis : null;
    this.trickAngle = this._airTrickAngle;
    this.trickLimit = A.maxTrickAngle;
    this.airRecoveryReason = this._airRecoveryReason;
    this.airPitchRate = pitchRate;
    this.airRollRate = rollRate;
    this.airYawRate = yawRate;
    this.airAngularRate = Math.hypot(pitchRate, rollRate, yawRate);
  }

  _updateFuel(dt) {
    const F = VEHICLE.fuel;
    if (this.fuel <= 0) return;
    const omega = this.engineRpm * 2 * Math.PI / 60;
    const mech = Math.max(0, this.engineTorque * omega);
    const idle = this.engineTorque < 1 ? F.idlePowerWatts : 0;
    const chemical = (mech + idle) / F.thermalEfficiency;
    const litersPerSec = chemical / F.lowerHeatingValue * F.timeCompression;
    this.fuel = Math.max(0, this.fuel - litersPerSec * dt);
  }

  step(dt, c) {
    // Rapier 的 addForce / addForceAtPoint / addTorque 是「持续力」：
    // 会一直留在刚体的用户力累加器里，直到显式 resetForces / resetTorques。
    // 悬挂 / 轮胎 / 空气动力每步都要重新计算，所以必须在施加新力前清空，
    // 否则弹簧力逐帧叠加 → 车辆自我弹射。
    this.body.resetForces(false);
    this.body.resetTorques(false);
    const t = this._axes();
    this._updateDrivetrain(dt, c);
    this._surfaceDragMag = 0; // 每步重置：水/泥阻力取最强表面，整车只施加一次
    this._rollingSum = 0; this._rollingN = 0;
    for (const w of this.wheels) this._updateWheel(w, dt, c);
    this.surfaceRolling = this._rollingN > 0 ? this._rollingSum / this._rollingN : VEHICLE.rollingResistance;
    // 接地计数必须在轮循环之后统计（用本步刚测出的 contact）：旧实现放在循环之前，
    // 读的是上一步的 contact —— reset() 清空轮子接触标志后，起步第一步 groundedCount 恒为 0
    // （physics.test「全程≥3轮接地」因此误报 1 步离地，实际四轮都贴着地），
    // 且防倾/侧倾稳定/滚阻/腾空判定都比真实接地状态晚一帧。
    this.groundedCount = this.wheels.reduce((s, w) => s + (w.contact ? 1 : 0), 0);
    this.grounded = this.groundedCount > 0;
    this._applyAntiRoll();   // 需在轮循环之后：读取本步左右轮压缩量
    this._applyRollAssist(); // 主动侧倾稳定安全网（依赖本步各轮接地点法线）
    if (this._surfaceDragMag > 0 && this._surfaceDragDir) {
      this.body.addForce(this._surfaceDragDir.clone().multiplyScalar(-this._surfaceDragMag), true);
    }
    this._applyAeroAndResistance(dt);
    // 坡道驻车（hill-hold）：低速且没给油时施加驻车阻尼，防止在斜坡上往后溜。
    // 用户反馈"一按 W 车先往后开"——起点是斜坡，挂着 N 挡时车会先顺坡倒溜 ~0.3m 才被油门拉回。
    // 只抵消「水平」速度分量：驻车锁本来就是静摩擦锁住水平滑移；垂向必须留给悬挂自由求解。
    // 旧实现把整车速度（含 vy）一并抵消 → 重力被每步抹掉，悬挂像泡在糖浆里：
    // 从 1.4m 高度落到静止要 5~8 秒才沉到位，静置载荷长期只有 30% 车重，过坎/落地也被"粘"住不自然。
    if (this.grounded && !this.reverse) {
      const vv = t.v, sp = vv.length();
      const noThrottle = c.throttle < 0.05 && c.brake < 0.05;
      if (sp < 1.5 && noThrottle) {
        const k = VEHICLE.mass / Math.max(dt, 1e-4);
        t.f.set(-vv.x * k, 0, -vv.z * k);
        this.body.addForce(t.f, true);
      }
    }
    this._airControl(dt, c);
    this._updateFuel(dt);

    const speed = t.v.length() * 3.6;
    this.accel = this.accel * 0.86 + ((speed - this._prevSpeed) / 3.6 / dt) * 0.14;
    this._prevSpeed = speed;
    this.speedKmh = speed;

    let slipSum = 0, slipN = 0, skidSum = 0;
    const counts = {};
    for (const w of this.wheels) {
      if (w.contact) {
        slipSum += Math.abs(w.slipAngle); slipN++;
        skidSum += Math.abs(w.slip);
        const key = w.surface;
        counts[key] = (counts[key] || 0) + 1;
      }
    }
    this.slipAngle = slipN ? slipSum / slipN : 0;
    this.skid = skidSum;
    this.surface = Object.entries(counts).sort((a, b) => b[1] - a[1])[0]?.[0] || 'dry';
    if (this.grounded && slipN > 0) {
      const w = this.wheels.find(x => x.contact);
      this.lastContactPoint = w.contactPoint.clone();
    }
  }

  reset(position, yawOffset = 0, refuel = false) {
    const q = new THREE.Quaternion().setFromAxisAngle(new THREE.Vector3(0, 1, 0), yawOffset);
    this.body.setTranslation({ x: position.x, y: position.y, z: position.z }, true);
    this.body.setRotation({ x: q.x, y: q.y, z: q.z, w: q.w }, true);
    this.body.setLinvel({ x: 0, y: 0, z: 0 }, true);
    this.body.setAngvel({ x: 0, y: 0, z: 0 }, true);
    for (const w of this.wheels) { w.omega = 0; w.spinAngle = 0; w.steer = 0; w.comp = 0; w.contact = false; w.load = 0; w.slip = 0; w.slipAngle = 0; }
    this.engineRpm = VEHICLE.engine.idleRpm;
    this.gear = 0; this.reverse = false; this.reverseHold = 0;
    this.accel = 0; this._prevSpeed = 0;
    this.speedKmh = 0; this.skid = 0; this.groundedCount = 0; this.grounded = false; this.airTime = 0;
    this.airMode = 'grounded'; this.trickAxis = null; this.trickAngle = 0;
    this.airRecoveryReason = ''; this.airTrickCount = 0; this.airAngularRate = 0;
    this.airPitchRate = 0; this.airRollRate = 0; this.airYawRate = 0;
    this._resetAirController();
    if (refuel) this.fuel = VEHICLE.fuel.tankLiters; // 重开补满油，防止油尽后永久趴窝
  }
}
