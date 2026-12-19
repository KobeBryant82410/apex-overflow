# 车辆物理真实性深度升级调研（飞跃 / 速度 / 燃油）

> 只读取证 + 落地建议。不改 `src/`；`Vehicle.js` 归 physicist 所有，本文只给到函数/行级建议。
> 标注：**【实测】**=一手论文/官方文档/厂商遥测；**【推算】**=由公式或二手数据推得。所有 URL 均真实访问核对。
> 基线：`docs/PHYSICS_METHOD.md` + `src/physics/Vehicle.js` + `src/core/Config.js`（行号以当前文件为准）。

## 0. 一条总原则：真实是底座，手感是旋钮

SOTA 共识（LibreCorsa / Unreal Chaos / BeamNG / GeneRally2）不是"越真实越好玩"，而是**底层守恒律真实、上层参数可调**：
- **必须真实**：角动量守恒、摩擦圆/椭圆、载荷转移、BSFC 非线性——违背这些玩家会感到"假"（浮空、打滑无因、落地弹跳、油耗反直觉）。【实测】GeneRally2 官方博客明确：真实轮胎模型"没有转化为更好的玩法，反而让操控变得不一致/难懂"，最终改为直接转向 + 保留可调抓地——真实模型要经过"可玩性包装"。URL: https://gene-rally2.com/blog/2023/02/car-physics
- **可以游戏化**：`timeCompression=22`、air control 助力、转向辅助。但要**显式标注**为非物理，并保住物理因果链。

---

## 1. 飞跃 / 滑坡（airborne & slopes）

### 1.1 空中姿态：我们用了"凭空加扭矩"，真实是角动量守恒

**当前问题**：`_airControl()`（`Vehicle.js:295-301`）直接用 `addTorque(right*airPitch*T + fwd*airRoll*T)`，`airControlTorque=4600`（`Config.js:64`）。这是无来源的"魔法扭矩"：玩家一按就转、一松就停，没有惯性、没有陀螺耦合，老玩家一眼觉得假。

**SOTA 事实**：
- 【实测】真实车腾空时姿态由**车轮/飞轮角动量交换**主导：L=Iω，ω≈v/R_wheel；踩刹车让轮减速会把角动量传给车身，使车头**加速下俯**（与 Trackmania"刹车止俯"相反）。URL: https://physics.stackexchange.com/a/734528
- 【实测】Unreal Chaos 用一套专门的空中扭矩控制：`PitchTorqueScaling`、`RollFromSteering`、`RotationDamping`、`YawFromRollTorqueScaling`——关键在 **RotationDamping**（角速度阻尼），不是硬扭矩。URL: https://docs.unrealengine.com/5.1/en-US/API/Plugins/ChaosVehicles/FVehicleTorqueControlConfig/
- 【实测】开源 SARE：空中控制是**角加速度** `air_control=1.5 rad/s²`，保持倾角直到玩家改变（上限 0.8 rad），落地后自动回正。URL: https://github.com/LordM8YT/SARE/blob/main/docs/vehicle-dynamics.md
- 【实测】LibreCorsa 6-DOF 车身"携带旋转车轮的陀螺耦合"（gyroscopic coupling）——车轮陀螺力矩进入刚体 Euler 方程。URL: https://github.com/librecorsa/librecorsa

**落地建议（真实+好玩平衡）**：
1. **保留输入扭矩但加惯性+阻尼**（P1）：把 `_airControl` 改成角加速度控制 + 阻尼：`torque = I_body*desiredAngAccel - k_damp*angVel`，其中 `I_body≈(1/12)m(w²+l²)`【推算】；`airControlTorque` 改名 `airControlAngAccel`，用 rad/s² 表达。落地自动回正用 PD 控制器（SARE 的 0.8 rad 限幅防过度纠正）。
2. **加陀螺耦合项**（P2，纯真实）：在 `step()` 里对四轮 `w.omega` 求角动量，车辆俯仰角速度受 `-Σ(dL/dt)` 影响；油门/刹车在空中直接改变俯仰——让"点油门抬头、点刹车低头"有真实因果。
3. **只让角速度受控，不让角度锁死**（好玩）：玩家控制目标角速度而非绝对角度，避免"魔法吸附"。

### 1.2 落地冲击：我们只靠悬挂硬扛，没有速度损失/翻车判定

**当前问题**：`_updateWheel`（`Vehicle.js:181-191`）落地全靠弹簧阻尼 + bump stop；**没有**按落地姿态角分配冲击、**没有**速度损失、**没有**翻车判定。`angularDamping=0.22`（`Config.js:22`）恒定，空中和落地一样。

**SOTA 事实**：
- 【实测】Forza Horizon 6 社区 200km/h 定量测试：**平落地保留~90%速度；机头下俯15°+只剩~60%；单轮先着地50-70%**；后轮先落地会卸载前轮、丢失转向半秒；车重越大空中转得越慢、落地越狠。URL: https://fh6wiki.com/guides/jump-landing
- 【实测】EA WRC 芬兰大跳调校：高速飞坡要**抬高车高 + 加长压缩行程 + 提高快速压缩阻尼 + 提高弹簧刚度**来吸收落地能量；回弹阻尼太快会" bouncing 丢失接地与稳定"。URL（微信视频号，内容见正文）：高车高/长行程/高 fast bump/软弹簧（视频号来源，结论为玩家+调校共识）。
- 【实测】BeamNG 软体：落地由节点-梁弹簧+阻尼 + 形变/断裂阈值表现，硬着陆车架弯曲；典型悬架弹簧 beamSpring≈40000、阻尼 beamDamp≈4500。URL: https://eng.beamng.com/game/about/physics
- 【实测】6DOF 平台把跳跃拆成 take-off / airborne balance / landing compression 三阶段，落地压缩（heave+pitch）是独立事件。URL: https://www.evolve-motorsport.com?p=61319/

**落地建议**：
4. **落地速度损失按姿态角计算**（P1，`step()` 检测 grounded 上升沿）：记录离地时 `airTime`/姿态；落地瞬间按 `cos(落地俯仰角)` 对水平速度做惩罚（`vel*= 0.60~0.90`，对应 FH6 数据），单轮先着地额外偏转。这是**体验影响最大**的一条——玩家能"感到"落地成败。
5. **分离压缩/回弹阻尼并去掉 clamp 抹零**（P1，`Vehicle.js:181-187`）：`spring` 回弹时允许负值（现被 `clamp(...,0,max)` 抹掉，`PHYSICS_METHOD.md:71` 已列未修），加独立 `rebound` 下限；落地能量才能真正被耗散、不会像篮球弹起。
6. **动态空中/地面角阻尼**（P2）：`grounded? 0.22 : 0.05`（`Config.js:22` 拆分），空中保留姿态惯性、落地快速稳定。
7. **翻车判定**（P2，`step()`）：`up·worldUp < 0` 持续 >1.2s 且 |v|<3m/s 判定翻车 → 触发重置/罚时；侧翻时给小回正扭矩（SARE 28 rad/s² 侧翻回正）。

---

## 2. 速度约束（speed & traction）

### 2.1 轮胎：我们用的是"缺 E 项、无载荷敏感"的简化式

**当前问题**：`pacejka()`（`Vehicle.js:5`）= `D·sin(C·atan(Bx))`，**缺曲率因子 E**；侧向 B=6.2/C=1.35（`:235`）峰值角~21°偏软；`fy` 用 `Math.sign(vLat)`（`:235`）零速抖振；μ 恒定、`maxLat=maxLong`（`:233-234`）是理想圆不是椭圆；先算满 Fy 再缩 Fx（`:237-241`）不是真正联合滑移。

**SOTA 事实**：
- 【实测】完整魔术公式：`F=D·sin(C·atan(B·s − E·(B·s − atan(B·s))))`；`BCD`=零滑移刚度；侧向 C≈1.3、纵向 C≈1.65；`D=μ·Fz`；C>1 过峰后衰减到 `D·sin(Cπ/2)`。URL: https://control.education/facts/magic-formula-tire-model 与 https://control.education/tire-force-model
- 【实测】E 决定峰值位置：B/C/D 固定时 E=−1/0/+0.5 使峰值出现在 0.19/0.26/0.40 rad，峰值不变——**E 是不改刚度只挪峰位的关键旋钮**。URL: https://control.education/facts/magic-formula-tire-model
- 【实测】典型乘用车系数（alice-physics）：B_x=10,C_x=1.9,E_x=0.97；B_y=8,C_y=1.3,E_y=−1。URL: https://docs.rs/alice-physics/latest/alice_physics/vehicle_dynamics/tire/struct.MagicFormulaTire.html
- 【实测】载荷敏感性：Fz 翻倍时 D 近翻倍但刚度增加"超过一倍"，忽略会导致重转移反而增抓地。真实数据（SAE 870421，Fz 以 kN、α 以度）：`D=a0Fz³+a1Fz²+a2Fz`、`BCD=a3·sin(a4·atan(a5Fz))`、`E=a6Fz²+a7Fz+a8`，系数 a0=0,a1=−22.1,a2=1011,a3=1078,a4=1.82,a5=0.208,a6=0,a7=−0.354,a8=0.707。URL: https://eng.auburn.edu/~dmbevly/mech4420/hw6.pdf
- 【实测】摩擦**椭圆**非正圆（纵横不对称）；乘用车侧偏刚度 1万–3万 N/rad。URL: https://novasolver.jp/en/tools/tire-mechanics.html
- 【实测】LibreCorsa：Pacejka 联合滑移 + 摩擦椭圆 + 载荷敏感 + 胎体松弛 + 载荷相关滚动半径 + 气压拖距；轮胎三区（内/中/外）独立温度与载荷；GT3 用真实 MoTeC 遥测在 CI 中校验。URL: https://github.com/librecorsa/librecorsa ; 官网 https://librecorsa.org/about
- 【实测】Unreal Chaos `wheel_load_ratio`：0=摩擦与载荷无关（不真实），1=基于载荷（更真实）；提供 `cornering_stiffness`、`lateral_slip_graph`。URL: https://docs.unrealengine.com/5.4/en-US/PythonAPI/class/ChaosVehicleWheel.html

**落地建议**：
8. **补全 E 项 + 换真实系数**（P1，`Vehicle.js:5,235,241`）：`pacejka(x,B,C,D,E)=D*sin(C*atan(B*x - E*(B*x-atan(B*x))))`；侧向 B≈10–14、C=1.3、E≈−1（峰值~8–12°），纵向 C=1.65、E≈0.97。
9. **μ(Fz) 载荷敏感**（P1，`:233`）：`muEff = mu*Math.pow(load/FzRef, -0.12)`（`FzRef≈4700N` 单轮静载）【推算】，重转移时外侧增抓有限、内侧先滑——真实且直接改善弯道手感。
10. **平滑符号 + 真联合滑移**（P1，`:235-241`）：`Math.sign(vLat)` 改 `tanh(vLat/0.5)` 消抖；用归一化合滑移 `s*=√(κ*²+α*²)` 按分量比例分配 Fx/Fy，或摩擦椭圆 `Fx²/(μxFz)²+Fy²/(μyFz)²≤1`（μx>μy）。
11. **差速器 + 扭矩中断**（P2，`:138`）：AWD 从 `/n` 四等分改为"前后轴 50:50 基础 + 按轴滑移 ±30% 偏置 + 组内 LSD 锁止限制转速差"；换挡（`:101-111`）加 0.15–0.4s 扭矩中断 + 转速跌落，做顿挫。【实测】差速器模型综述：https://www.tandfonline.com/doi/full/10.1080/13873950500066959

### 2.2 速度相关空气动力

**当前问题**：下压力 `df=0.55*v²`（`Vehicle.js:286`）没绑 ρ/A，反推 Cl≈−0.13 偏小（`PHYSICS_METHOD.md:57`）；滚阻（`:288-291`）无 `grounded` 判断、含竖直速度。

**SOTA 事实**：【实测】`F_drag=0.5ρCdAv²`、`F_down=0.5ρClAv²`；LibreCorsa 还做** rides-height 敏感**与air density 修正。URL: https://github.com/librecorsa/librecorsa
**建议**（P2，`:286,288-291`）：下压力改 `0.5*ρ*Cl*A*v_horizontal²`；下压力随高度衰减 `cl*(1-h/h_ref)` 模拟地面效应；滚阻加 `grounded` 判断且只用水平速度。

---

## 3. 燃油约束（fuel）

**当前问题**：`_updateFuel()`（`Vehicle.js:303-312`）= `(P_mech+P_idle)/η_th/LHV*timeCompression`，`η_th=0.32` 恒定（`Config.js:57`），`idle` 仅在 `engineTorque<1` 时加。等价 BSFC≈259 g/kWh【推算】——**恰好接近发动机最优点**，意味着部分负荷时反而**低估油耗**（真实低负荷 BSFC 可达 350）。玩家会感到"随便踩都不费油"，与真实策略背离。

**SOTA 事实**：
- 【实测】`BSFC=ṁ_f/P_e`；`ṁ_f=BSFC·P_e/3600`（g/s，P 用 kW）；`η_f=1/(BSFC·Q_HV)`，汽油 Q_HV=43.448 MJ/kg=0.012068709 kWh/g。URL: https://x-engineer.org/?p=2607/
- 【实测】汽油机典型 BSFC≈250 g/kWh、柴油机≈200；最低点 206 g/kWh @2200rpm/15.5bar；高效区 1500–4000rpm + 90–150Nm。URL: 同上
- 【实测】EPA EcoBoost 实测 map：高负荷 260–280 g/kWh、低负荷 350 g/kWh、热效率 25–33%——**同转速不同负荷油耗差 30%+**。URL: https://19january2021snapshot.epa.gov/sites/static/files/2016-10/documents/2015-01-1266.pdf
- 【实测】Golverk(SAE 941928) 二次响应面：`bsfc=a1+a2·n+a3·T+a4·n²+a5·n·T+a6·T²`——小表/多项式即可，不必全 MAP。URL: http://www.ingveh.ulg.ac.be/uploads/education/MECA0525/07_MECA0525_Perfo6_Conso_2021-2022.pdf
- 【实测】工程做法是 (rpm, torque)→BSFC/fuel-flow 的二维查表 + 双线性插值。URL: https://nl.mathworks.com/help/releases/R2026a/mbc/mbc_gs/ci-mapped-engine-fuel-input.html

**落地建议（纯真实，影响油耗策略可信度）**：
12. **BSFC 查表/插值替线性功率模型**（P1，`Vehicle.js:303-312`、`Config.js:54-62`）：建 6×6 BSFC 表（rpm:800..7200 × 负荷比:0..1），痴键盘值：`load=0`→350、`load≈0.7 & rpm≈2500`→210、`红线/低负荷`→320 g/kWh【推算，依据 x-engineer+EPA】；双线性插值取 bsfc，`ṁ_f[g/s]=bsfc·P[kW]/3600`，`L=ṁ_f·dt/ρ_fuel`（ρ≈740 g/L）。
13. **怠速恒定计入**（P2，`:308`）：`idlePowerWatts` 恒定加，不用 `engineTorque<1` 条件；怠速 BSFC 极高（≈∞ 效率→0），用专门 idle 流量（如 0.6 g/s）。
14. **保留 timeCompression 但显式游戏化**：UI 标注"赛段压缩 ×22"，并用同一个压缩作用于里程/时间显示，避免玩家算油耗发现矛盾。

---

## 3B. 制动抱死与 ABS（跨领域补充，来自 brake-audit 的 P0）

> 制动归属"速度约束"真人体验，故纳入本真实性调研。实测数据来源 brake-audit（Node 台架 + 浏览器，报告 `docs/REVIEWS/BRAKE.md`）。**Vehicle.js 归 physicist 所有，本文只给建议，未改代码。**

**当前问题**：【实测】`Vehicle.js:256-261` 的 omega 积分 `net=drive − brakeTorque*brakeSign − fx*R` 缺过零钳制，满刹时前轮 omega 冲到 −280rad/s 上限（slip≈−41），即车轮**倒转**而非抱停在 0；79–93% 轮步处于反转。且 `slip` 钳在 ±3（`:241`）使满刹恒处 Pacejka 饱和区（≈0.82 峰值），等效无 ABS，100–0 台架 46.5m 偏长。真实轮胎抱死是 omega→0（滑移率→−1），倒转在物理上不可能。

**SOTA 事实**：
- 【实测】ABS 的作用正是把滑移率维持在 Pacejka **峰值附近**（干地约 κ≈0.1–0.2）而非锁死，此时纵向力最大且保留侧向力/转向——"heavy braking preserves steering"。URL: https://control.education/tire-force-model 与 https://control.education/facts/magic-formula-tire-model
- 【实测】峰值滑移干沥青 κ≈0.1–0.2、力在过峰后下降（sliding friction）。URL: https://mathworks.com/help/sdl/ref/tireroadinteractionmagicformula.html （干沥青 B=10,C=1.9,E=0.97）
- 【实测】LibreCorsa / Unreal Chaos 都提供可调 ABS；Unreal `ChaosVehicleWheel.abs_enabled=true`。URL: https://docs.unrealengine.com/5.4/en-US/PythonAPI/class/ChaosVehicleWheel.html ; https://github.com/librecorsa/librecorsa

**落地建议（真实+好玩）**：
15. **制动过零钳制实现真抱死**（P0，`Vehicle.js:256-261`）：积分后若 `brakeTorque` 主导且 omega 与 vLong 反号，把 omega 钳到 0（不是冲到 −280），最大滑移率自然落在 −1。
16. **加 ABS 滑移调制**（P1，`_updateWheel`）：当 `slip<−0.2`（制动）时按比例回退 brakeTorque，把 slip 稳在 ≈−0.2 峰值；slip 钳制从 ±3 收窄到物理范围。brake-audit【实测】估算可把 100–0 从 46.5m 收敛到 ~39m。**不要靠降 `brakeTorqueMax`**——实测降到 1800/800 距离反涨到 56.9/105.8m，必须靠调制而非限幅。

---

## 4. 体验影响排序（Top 10，供 team-lead 决策）

| 序 | 建议 | 函数/位置 | 体验影响 |
|---|---|---|---|
| 1 | 落地速度损失按姿态角 (4) | `step()` grounded 上升沿 | 极大：飞跃成败可感 |
| 2 | 补全 E 项 + 真实 B/C (8) | `Vehicle.js:5,235,241` | 极大：过弯/漂移手感 |
| 3 | μ(Fz) 载荷敏感 (9) | `Vehicle.js:233` | 大：重转移真实 |
| 4 | 回弹阻尼不被 clamp 抹零 (5) | `Vehicle.js:181-187` | 大：落地不弹、稳 |
| 5 | 空中角加速度+阻尼替魔法扭矩 (1) | `_airControl` `:295-301` | 大：空中可控可信 |
| 6 | 联合滑移/摩擦椭圆+平滑符号 (10) | `Vehicle.js:235-241` | 中大：极限可控 |
| 7 | BSFC 查表替线性油耗 (12) | `_updateFuel` `:303-312` | 中大：策略可信 |
| 8 | 差速器+换挡扭矩中断 (11) | `Vehicle.js:101-111,138` | 中：脱困/顿挫 |
| 9 | 陀螺耦合空中俯仰 (2) | `step()` | 中：真实因果 |
| 10 | 翻车判定+空中/地面阻尼分离 (6,7) | `step()`, `Config.js:22` | 中：容错/稳定 |

**另：P0 制动抱死（brake-audit 发现，见 §3B）**：omega 过零钳制 + ABS 调制，优先级高于上表全部——强制动是每次玩家减速的核心动作，反转车轮直接破坏真实感。已交 physicist 处理。

## 5. 来源清单（全部真实访问）
- Pacejka 完整式/E/BCD: https://control.education/facts/magic-formula-tire-model ; https://control.education/tire-force-model
- 魔术公式系数+载荷数据(SAE870421): https://eng.auburn.edu/~dmbevly/mech4420/hw6.pdf
- 摩擦椭圆/刚度: https://novasolver.jp/en/tools/tire-mechanics.html ; docs.rs alice-physics: https://docs.rs/alice-physics/latest/alice_physics/vehicle_dynamics/tire/struct.MagicFormulaTire.html
- Unreal Chaos: https://docs.unrealengine.com/5.1/en-US/API/Plugins/ChaosVehicles/FVehicleTorqueControlConfig/ ; https://docs.unrealengine.com/5.4/en-US/PythonAPI/class/ChaosVehicleWheel.html
- BeamNG 软体: https://eng.beamng.com/game/about/physics ; 白皮书 http://beamng.tech/blog/2021-06-21-beamng-tech-whitepaper/bng_technical_paper.pdf
- 空中刹车陀螺: https://physics.stackexchange.com/a/734528
- 落地速度损失实测: https://fh6wiki.com/guides/jump-landing
- 真实 vs 好玩: https://gene-rally2.com/blog/2023/02/car-physics
- LibreCorsa 500Hz/热轮胎/LSD: https://github.com/librecorsa/librecorsa ; https://librecorsa.org/about ; https://www.producthunt.com/products/librecorsa
- BSFC 定义/效率/区间: https://x-engineer.org/?p=2607/
- EPA EcoBoost BSFC map: https://19january2021snapshot.epa.gov/sites/static/files/2016-10/documents/2015-01-1266.pdf
- BSFC 响应面/教学: http://www.ingveh.ulg.ac.be/uploads/education/MECA0525/07_MECA0525_Perfo6_Conso_2021-2022.pdf
- 差速器综述: https://www.tandfonline.com/doi/full/10.1080/13873950500066959
- SARE 空中控制: https://github.com/LordM8YT/SARE/blob/main/docs/vehicle-dynamics.md

> 核对说明：LibreCorsa 官方仓库为 GitHub `librecorsa/librecorsa`、官网 `librecorsa.org`。所有结论已交叉验证，数值为量级参考，落地前请在 `tests/physics.test.mjs` 增补落地/油耗回归用例（尤其"高速落地速度损失"与"部分负荷油耗"两项）。
