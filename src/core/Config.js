// 全局可调参数。所有物理量使用 SI 单位（m, kg, s, N, rad）。
// 注释里写明物理依据，方便后续按你的手感要求逐项调校。

export const FIXED_DT = 1 / 120;          // 固定物理步长：Rally Adventure 实测 120Hz 足够稳定

export const VEHICLE = {
  mass: 1450,                              // 大轿车整备质量 kg
  gravity: 9.81,
  halfWidth: 0.98,                         // 车体半宽
  halfHeight: 0.44,                        // 车体半高
  halfLength: 2.32,                        // 车体半长
  // 质心相对车体中心下移。旧值 -0.16 → 质心离地 1.10m（轮心 0.46 + 悬挂 0.36 + 0.28），
  // 静侧翻阈值 SSF=轮距/(2·h_cg)=1.72/2.20=0.78g，而干土 μ=1.5 能产生 1.5g 侧向加速度 → 物理上必翻。
  // -0.46 贴近真实越野车质心（≈ 大梁/车身下沿高度）：质心离地 1.263-0.46=0.80m，SSF=1.72/1.61≈1.07g；
  // 车腹离地 0.36m（仍高于常见障碍），悬挂压到极限时碰撞体才轻触地面，相当于最后一道限位。
  comHeight: -0.46,
  trackHalf: 0.86,                         // 轮距一半
  wheelbaseHalf: 1.62,                     // 轴距一半
  wheelRadius: 0.46,                       // 大轮径 m
  wheelWidth: 0.34,
  wheelInertia: 1.35,                      // 单轮转动惯量 kg·m²

  suspension: {
    restLength: 0.44,                      // 悬挂自然长度
    stiffness: 46000,                      // 弹簧刚度 N/m
    compressionDamp: 5200,                 // 压缩阻尼 N·s/m
    relaxationDamp: 7200,                  // 回弹阻尼 N·s/m（回弹更硬，车身不弹跳）
    maxForce: 120000,                      // 悬挂力上限
    bumpStop: 0.16,                        // 压缩到最后 16% 时线性增加刚度（防止触底）
    // 防倾杆（anti-roll bar）横向刚度 N/m：同一车轴左右轮的压缩差 Δc 产生一对反向垂向力 F = k·Δc。
    // 每轴贡献的侧倾角刚度 = k·(轮距)² = k·2.958 N·m/rad；前后合计 (26k+22k)×2.958 ≈ 142 kN·m/rad，
    // 叠加螺旋弹簧 68 kN·m/rad → 整车侧倾刚度 ≈ 210 kN·m/rad：1.5g 侧向加速度下车身侧倾仅 ~5°，
    // 远小于几何侧翻角 atan(1.72/(2×0.86))≈45°，内侧轮离地后由防倾杆力偶托住车身，不再四轮朝天。
    antiRollFront: 26000,
    antiRollRear: 22000,
    antiRollMax: 24000,                    // 单侧防倾杆力上限 N（防止极端落地冲击产生爆炸力）
    // 主动侧倾稳定（电子防倾安全网，只在接地时生效）：车身相对"接触面法线"的侧倾角超过 dead 后，
    // 绕车身纵轴施加恢复力矩 τ = -(K·(roll-dead·sgn) + C·ω_roll)。正常过弯侧倾 3~8° < dead 不介入；
    // 只有两轮悬空/侧坡甩尾/单边落地等极端姿态才托底，保证不会滚成四轮朝天。腾空时完全关闭，不影响空翻特技。
    rollAssistDead: 0.17,                  // rad ≈ 10° 死区
    rollAssistK: 120000,                   // 恢复力矩刚度 N·m/rad（30° 侧倾时 ≈ 42 kN·m）
    rollAssistC: 16000,                    // 侧倾角速度阻尼 N·m·s/rad
    rollAssistMaxTorque: 60000,            // 恢复力矩上限 N·m
  },

  engine: {
    // 调校（power-880）：用户要求"更大的动力"。
    //   · 峰值扭矩 690→880 N·m（+27.5%），平台 5100~7200 rpm 仍保持 94~100% 输出；
    //   · 主减 4.30→4.50、齿比重新密排，1 挡 87km/h 升挡、2 挡 113、3 挡 139、4 挡 172、5 挡 228；
    //   · 6 挡 0.89×4.50=4.005，红线下理论车速 ≈ 303km/h，实际由风阻/下压力收敛在 285~295km/h；
    //   · TCS 仍把轮端滑移钳在 Pacejka 峰值附近：多出的扭矩不会变成无意义空转，而是转化为
    //     更强的中后段牵引与出弯推力。1 挡轮端需求约 24kN，超过 μ=1.0 台架 14.2kN 附着极限，
    //     所以 0-100 由抓地力而非发动机决定（台架约 2.8s，干土 μ=1.2 约 2.4s），起步不会弹射。
    maxTorque: 880,                        // 峰值扭矩 N·m（高转赛用发动机，平台 5100~7200 rpm）
    idleRpm: 800,
    redlineRpm: 7200,
    shiftUpRpm: 6500,
    shiftDownRpm: 2100,                    // 滞回区间：降挡阈值 2100 rpm，防止挡位反复横跳
    gears: [3.08, 2.38, 1.92, 1.55, 1.17, 0.89], // 6 速密齿比（×主减 4.5：峰值扭矩 +27.5%，各挡轮端推力同步放大，5→6 挡仍留高速巡航余量）
    finalDrive: 4.50,                      // 主减速比 4.3→4.5：强化轮端扭矩并保持 6 挡高极速
    efficiency: 0.90,                      // 传动效率
    drivetrain: 'AWD',                     // 四驱（见 frontTorqueShare）
    frontTorqueShare: 0.22,                // 前轴扭矩占比 0.15→0.22：轻载前轴也能贡献 1/5 以上的牵引力
    tcSlip: 0.30,                          // 驱动防滑滑移率上限（0=关闭）：Pacejka 峰值在 slip≈0.235，0.30 处仍有 99.2% 附着
    reverseDwell: 0.45,                    // 挂 R 挡的迟滞时间 s：近停车（<1.8km/h）且持续踩住刹车满 0.45s 才进倒挡；
                                           //   刹停瞬间不会自动变倒车，中途松刹车/补油立即清零
    brakingTorque: 45,                     // 发动机制动（松油门带挡滑行的拖拽扭矩，曲轴端 N·m，按 rpm 比例 0~1）
                                           //   1 挡红转 ≈ 531N·m 轮端 ≈ 0.08g，6 挡 ≈ 0.02g —— 真实带挡滑行手感，非空挡溜车
  },

  brakeTorqueMax: 3300,                    // 单轮最大制动扭矩 N·m
  handbrakeTorque: 2600,                   // 手刹只作用后轮
  // 调校（steer-tune）：用户反馈"左右转弯还是不是很灵敏，稍微调高一点点"。三参数小幅上调，
  // 由 tests/_steer_probe.mjs（平路干土 μ=1.2）实测标定：半舵 1s 航向变化 60/100/140km/h 分别
  // +17%/+35%/+26%，满舵 100km/h 前轮角 13.9°→18.5°，所有场景最低 upY=1.00（翻车判据 ≥0.70）。
  steerMax: 0.68,                          // 最大前轮转角 rad (~39° 低速) 0.66→0.68：低速满舵 R 6.8→6.7m，30km/h 满舵滑移角仅 5.9° 不打转
  steerSpeedFalloff: 0.0055,               // 速度衰减系数 0.0065→0.0055：100km/h 转角 0.35→0.45 倍（实际 14°→18.5°），140km/h 0.20→0.23 倍；0.20 保底不变，极速段不加大
  steerRate: 14,                           // 转向响应速度 7.5→14 rad/s：一阶滞后 τ=1/rate 0.133s→0.071s；键盘输入平滑(Input.js 7.0/s, τ≈0.143s)成为主滞后，再往上加收益递减

  aero: {
    airDensity: 1.225,                     // kg/m³
    dragCoefficient: 0.42,
    frontalArea: 2.75,                     // m²
    downforceCoeff: 0.55,                  // 高速下压力 N/(m/s)²
  },
  rollingResistance: 0.022,                // 滚阻系数（越野胎偏高）

  fuel: {
    tankLiters: 120,
    lowerHeatingValue: 34.5e6,             // 汽油低热值 J/L
    thermalEfficiency: 0.32,               // 发动机热效率
    idlePowerWatts: 5200,                  // 怠速维持功率
    // 真实 120L 能跑数百公里；这里显式压缩赛段时间，把数小时压成几分钟。
    // 该系数只放大消耗速率，不改变「油耗 ∝ 机械功率」的物理关系。
    // 旧值 68L + 22×：全油门约 1.08 L/s，仅 ~63s 见底，2.7km 赛道跑一半就熄火。
    // 现 120L + 7×：全油门约 0.34 L/s，满油全油门续航 ~5.8 分钟（≈6.8km @70km/h 均速），
    // 一圈 2.7~2.9km 即使全程高转也只耗约 35~45L，一箱油可跑 2.5 圈以上。
    timeCompression: 7,
  },

  // 旧接口保留（兼容外部脚本）；新版空中控制器直接约束角速度/角加速度，不再依赖恒定扭矩积分。
  airControlTorque: 24000,
  // 空中姿态控制（Vehicle._airControl 单一数据源）：
  //   · 一次腾空最多完成一个完整 360° 特技（俯仰或横滚，二选一），不允许多圈叠转；
  //   · 角速度/角加速度硬上限，任何碰撞或随机初速都会在下个物理步被钳回；
  //   · 松开输入 / 达到 2π / 超时 / 被撞飞 / 接近地面 → 强制进入姿态恢复，落地前不可再触发；
  //   · 起跳瞬间一直按住的键不触发特技（须先松开或换向再按），避免全油门过坡自动前空翻；
  //   · 恢复阶段只把车身 up 对齐世界 up（PD + 阻尼），偏航角速度归零，保证四轮稳定落地。
  // levelK/levelC/levelMaxTorque 保留给旧探针/文档；levelAccel* 为实际使用的角加速度 PD 增益。
  airAssist: {
    levelK: 90000,
    levelC: 22000,
    levelMaxTorque: 45000,
    tripRollRate: 0.5,                     // rad/s：离地瞬间绕纵轴角速度超过它 → 判为"被地面甩飞"的失控飞行
    tripUpY: 0.82,                         // 离地瞬间车身 up.y 低于它（侧倾 > ~35°）→ 同样判为失控
    tripPitchRate: 3.6,                    // rad/s：离地俯仰角速度过大（碰撞甩飞）同样强制恢复
    tripAngularRate: 7.0,                  // rad/s：总角速度超过即视为失控
    maxTrickAngle: Math.PI * 2,            // rad：一次腾空最多 360°，到顶强制恢复，杜绝无限翻滚
    maxTrickTime: 2.15,                    // s：超过后无论转到哪里都进入恢复
    maxAirTime: 5.5,                       // s：长滞空保险，之后保持强制回正
    trickRate: 5.0,                        // rad/s：俯仰特技目标角速度（约 1.4s 完成 360°）
    trickRollRate: 4.6,                    // rad/s：横滚特技目标角速度
    trickRateGain: 11.0,                   // 1/s：角速度伺服增益
    trickPitchAccel: 18.0,                 // rad/s²：俯仰特技角加速度上限
    trickRollAccel: 34.0,                  // rad/s²：横滚特技角加速度上限
    maxPitchRate: 5.4,                     // rad/s：空中俯仰角速度硬上限
    maxRollRate: 4.9,                      // rad/s：空中横滚角速度硬上限
    maxYawRate: 2.0,                       // rad/s：空中偏航角速度硬上限
    maxTotalRate: 6.4,                     // rad/s：空中总角速度硬上限
    recoveryPitchAccel: 20.0,              // rad/s²：回正阶段俯仰角加速度上限（不高于特技阶段，切换无突跳）
    recoveryRollAccel: 30.0,               // rad/s²：回正阶段横滚角加速度上限（不高于特技阶段，切换无突跳）
    recoveryMaxPitchRate: 3.5,             // rad/s：回正阶段俯仰角速度上限
    recoveryMaxRollRate: 3.2,              // rad/s：回正阶段横滚角速度上限
    recoveryMaxYawRate: 1.3,               // rad/s：回正阶段偏航角速度上限
    levelAccelK: 54.0,                     // 1/s²：up→世界 up 的 PD 比例增益（120Hz 离散稳定域内更快回正）
    levelAccelC: 12.0,                     // 1/s：回正角速度阻尼（配合 120Hz 前向积分不过冲）
    yawAccelDamp: 8.0,                     // 1/s：偏航角速度阻尼
    yawAccelMax: 10.0,                     // rad/s²：偏航阻尼角加速度上限
    recoveryUprightTolerance: 0.985,       // up.y 达到该值视为摆正
    inputGrace: 0.10,                      // s：松开特技键后的宽限，兼顾按键抖动与及时回正
    nearGroundHeight: 3.8,                 // m：下降阶段车身中心距地面低于此值 → 提前回正
    nearGroundMinAirTime: 0.25,            // s：起跳初段不触发近地恢复
  },
};

// 表面摩擦系数与阻力。μ 是轮胎-地面峰值附着系数。
export const SURFACES = {
  // 三种拼接路面采用独立附着/阻力模型：沥青抓地、沙石轻微松散、泥地低附着强粘滞。
  asphalt: { name: '沥青 ASPHALT', color: 0x353941, mu: 1.24, rolling: 0.012, viscous: 0,   quadratic: 0 },
  gravel:  { name: '沙石 GRAVEL', color: 0xb69a6d, mu: 0.82, rolling: 0.032, viscous: 18,  quadratic: 0.30 },
  mud:     { name: '泥地 MUD', color: 0x5b4326, mu: 0.46, rolling: 0.060, viscous: 110, quadratic: 1.60 },
  // 路外自然地表：干土 / 草地 / 岩石。干土 μ=1.20，既保留越野牵引又低于侧翻阈值。
  dry:   { name: '干土 DRY DIRT',   color: 0xb9a074, mu: 1.20, rolling: 0.022, viscous: 0.0,  quadratic: 0.0 },
  grass: { name: '草地 GRASS',      color: 0x6f8f4a, mu: 0.72, rolling: 0.055, viscous: 90,   quadratic: 0.0 },
  rock:  { name: '岩石 ROCK',       color: 0x8a8d92, mu: 0.88, rolling: 0.025, viscous: 0.0,   quadratic: 0.0 },
};

// 赛道特征点：起点在 z≈-150，沿 +z 前进，5 个检查点，终点 z≈160。
export const CHECKPOINTS = [
  { x: 0,   z: -78,  r: 14 },
  { x: 26,  z: -14,  r: 14 },
  { x: 6,   z: 46,   r: 15 },
  { x: -34, z: 104,  r: 16 },
  { x: 0,   z: 158,  r: 18 },
];

// 车体本地车头朝 -Z；赛道从 z=-150 往 +Z 延伸，故起始朝向需旋转 180°
export const START = { x: 0, y: null, z: -150, yaw: Math.PI };

export const SCORING = {
  driftMinSpeed: 22,                       // km/h
  driftMinAngle: 0.12,                     // rad ≈7°：实测 0.20 时仅 1-2 帧达标，玩家甩尾拿不到分
  driftPointsPerSec: 340,
  flipMinAngle: Math.PI * 1.0,             // 180°：实测 280° 门槛在真实跳台无法达成，分级给分更合理
  flipPoints: 900,
  rollPoints: 750,
  comboWindow: 4.0,                        // 秒内续接保持连击
  comboStep: 0.25,
  comboMax: 4.0,
  targetTime: 105,                         // 基准时间（秒），越快奖励越高
  timeBonusPerSec: 42,
};
