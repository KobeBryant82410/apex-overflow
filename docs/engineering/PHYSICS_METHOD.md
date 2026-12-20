# 硬核车辆物理方法与本项目实现对照

> 单位统一 SI（m, kg, s, N, rad）。所有公式可直接落到 `src/physics/Vehicle.js` 的自定义射线车辆。来源见 `reference/SOURCES.md`。

## 1. 为什么必须固定步长 120Hz

- Rapier 世界步长 `world.timestep = FIXED_DT`（`src/main.js:56`，`Config.js:4` = 1/120），累加器最多补 8 步（`main.js:102-107`），这是正确骨架。
- 车辆动力学是**刚度很高的弹簧-阻尼 + 轮胎松弛**系统：悬挂固有频率 `ω=√(k/m)`，k=46,000N/m、簧载约 1900/4≈475kg → ω≈9.84rad/s，阻尼比 ζ=c/(2√(km))≈5200/(2√(46000·475))≈0.57；120Hz 一步 8.3ms，相位误差小。60Hz 也可跑，但高速悬空落地与轮胎打滑会出现能量注入。
- 轮胎滑移对位移极敏感：NWH 文档指出 450km/h=125m/s 时，50Hz 一步走 2.5m，而轮胎只需几厘米横移就能越过峰值附着点。Nyquist 直觉：60fps 画面想要不抖动，物理至少 120Hz。
- 赛车/弹珠类常用 120Hz 或子步；固定 dt 还让约束求解器的 `1/dt` 偏置项稳定。当前缺少渲染插值（`main.js:117 car.sync(vehicle)` 直接读物理位姿），60fps 下会有量化抖动，应保存 prev/curr 位姿按 alpha 插值。
- 输入在渲染帧采样一次供 8 个物理步共用（`main.js:97-106`），会引入最多 8.3ms 输入滞后；硬核做法是把输入写入槽位、每步开始复制。

## 2. Rapier 内置 RaycastVehicleController 的局限

- 实现来自 Bullet `btRaycastVehicle`：单个车体刚体 + 四条射线，射线沿弹簧方向推车体；轮子的压缩量、转角等只是可读取状态，没有真实车轮刚体。
- 轮胎模型粗糙：侧向/纵向用简化摩擦刚度 + 摩擦滑移，无 Pacejka 拟合、无载荷敏感性、无温度/磨损/松弛长度，也无真实差速器与传动轴。
- 更新顺序特殊：`updateVehicle(dt, filter)` 必须在 `world.step()` **之前**调用，且要排除底盘自身射线；否则射线打到自己。
- 结论：它适合街机载具原型；本项目的目标（漂移、越野、载荷转移、燃油）必须自研，现状（`Vehicle.js:8-9`）选择正确。

## 3. 自定义射线悬挂：力的符号（最易错）

定义：`up` 为车身局部上方向，`down = -up`；`vc` 为轮轴连接点世界速度（含角速度项 `ω × r`）；悬挂压缩量 `x = restLength - suspLen ≥ 0`，压缩速度 `v̇ = vc·down`。

- `v̇ > 0` 表示连接点向下运动 → 悬挂**正在压缩** → 阻尼力必须**向上**阻碍压缩。
- 施加到车体的力应为 `F_susp = (k·x + c_compress·v̇)·up`（压缩段，两同号）；回弹 `v̇ < 0` 时 `F_susp = (k·x + c_rebound·v̇)·up`，因 `v̇` 为负，整体力减小甚至向下——这是**正确的物理**，不能硬 clamp 到 0。
- 正确积分：`addForceAtPoint(F_susp, wheelMountWorldPos)`；轮胎纵向/侧向力才作用在 `contactPoint`。当前 `Vehicle.js:190-191` 把悬挂力施加在**接地点**，力臂约 1m，会产生错误俯仰/横摆力矩；但这是精度问题，不是弹射主因。
- **弹射根因（physicist 运行时确认，已修复于 `Vehicle.js:302-303`）**：Rapier 的 `addForce` / `addForceAtPoint` / `addTorque` 是持续力，不会在每步后自动清零。悬挂力逐物理步叠加导致自弹射。修复方式：`Vehicle.step()` 开头 `this.body.resetForces(false); this.body.resetTorques(false)`（用 `false` 保留用户以外的力，勿改成 `true` 清掉重力等外部力），再施加本步全部力。
- 当前 `Vehicle.js:181-187`：`damper = susVel > 0 ? compressionDamp : relaxationDamp`，`spring = stiffness*compression + damper*susVel`，`clamp(spring, 0, maxForce)`。压缩方向符号对；但回弹时 `spring` 变负被 clamp 成 0 → **回弹阻尼永久失效**，落地反弹无耗散。应保留负值（并单独限制下限），或改成 `F = k*x + c*v̇` 后不裁剪到零。
- 力方向用 `t.n`（地面法线，`Vehicle.js:190`）而非悬挂轴 `up`：斜坡上会产生横向分量。弹簧力应沿 `up`，轮胎力沿接触平面。

## 4. Pacejka 魔术公式与摩擦圆

核心形式：

```
y = D · sin( C · arctan( B·x − E·(B·x − arctan(B·x)) ) )
```

- `x`：侧偏角 α（rad）或滑移率 κ；`D ≈ μ·Fz` 峰值；`B` 刚度因子，决定原点斜率（侧偏刚度 `Cα = B·C·D`）；`C` 形状因子（侧向常取 1.3，纵向常取 1.65）；`E` 曲率因子（≤1）决定峰的尖锐程度与峰位；`C>1` 时过峰后力下降至 `D·sin(Cπ/2)`。
- 侧偏角 `α = atan2(v_lat, |v_long|)`；滑移率 `κ = (ωR − v_long)/max(|v_long|, v_min)`，驱动为正、制动为负；`v_min` 取 1–2m/s 防止低速除零。
- 参数依赖载荷：`D` 近似随 Fz 线性，但 `B`/`Cα` 随 Fz 非线性；必须引入**载荷敏感性**，例如 `μ(Fz)=μ0·(Fz/Fz_ref)^(-0.1~0.15)`，否则重转移反而增加总抓地，弯道行为失真。
- 联合滑移：先归一化 `κ*=κ/κ_peak, α*=α/α_peak`，合滑移 `s*=√(κ*²+α*²)`，再按 `κ/s*、α/s*` 分配两个方向的力（或摩擦圆 `Fx²+Fy² ≤ (μFz)²`）。当前实现 `Vehicle.js:216-224` 先算满额 Fy 再只缩放 Fx，虽在 Fx 饱和时近似守恒，但 Fy 在 `vLat=0` 处用 `Math.sign` 有跳变，会抖。
- 当前 B/C 值偏软：`Vehicle.js:218` 侧向 B=6.2、C=1.35 → 峰值约 `tan(π/(2·1.35))/6.2 ≈ 0.374 rad ≈ 21°`；真车侧向峰值多在 6–12°（B≈12–20 /rad）。纵向 `Vehicle.js:224` B=8.5、C=1.42 → κ_peak≈0.24，尚可但 clamp(±3) 过宽。

## 5. 传动、转速、四驱

- 发动机：`T_eng = T_max · f(rpm) · throttle`；轮端扭矩 `T_wheel = T_eng · i_gear · i_final · η / n_driven`。当前 `Vehicle.js:133-138` 大致正确；扭矩曲线定稿为 `curve = 0.90 + 0.10·sin(πu)`（`Vehicle.js:133`，全转速保持 90–100% 峰值扭矩）。但 `n=4` 平均分配，没有中央差速器/限滑/扭矩矢量，无法做越野脱困。
- 转速闭环应由轮速反推：`rpm = ω_wheel · i_gear · i_final · 60/(2π)`，再与节气门空转转速取 max；当前 `Vehicle.js:118-127` 用平均驱动轮转速，打滑时四轮同转速假设不成立，应使用各轮独立转速 + 差速约束。
- **单位 bug（physicist 已复现并修复于 `Vehicle.js:122-127`）**：旧代码把 `E.idleRpm`（RPM）直接当作 rad/s 与 `fromWheels` 比较，再又乘 `60/(2π)` 转 RPM，导致转速虚高、锁红线升到 6 挡且几乎不动。现在先换算成 rpm 再比较，并加入起步离合打滑：`launchBlend = throttle·(1−fromWheels/2800)`，`targetRpm = max(targetRpm, idleRpm + launchBlend·(shiftUpRpm−idleRpm))`（`Vehicle.js:126-127`）。内部角速度仍建议统一 rad/s、只在显示时转 RPM。
- 全油门升挡点改为 `redlineRpm − 200`（`Vehicle.js:105-106`），松油门仍用保守换挡点；这是加速达标的关键之一。
- 建议 AWD：前/后轴各 50% 基础分配，按轴滑移动态偏移（如 ±30%），单轴内用 LSD 锁止系数限制左右转速差；这正好能修掉"一个轮空转吃掉全部扭矩"。
- 换挡需要扭矩中断（0.15–0.4s）与转速跌落，当前仅 `shiftCooldown` 0.45/0.35s 且扭矩不断，换挡顿挫缺失。

## 6. 空气阻力、下压力、滚阻、燃油

- 空气阻力：`F_drag = 0.5 · ρ · Cd · A · v²`，方向与相对气流相反（`Vehicle.js:265-267` 正确，ρ=1.225, Cd=0.42, A=2.75）。
- 下压力：`F_down = 0.5 · ρ · Cl · A · v²`；当前 `Vehicle.js:269` 用 `0.55·v²`，没绑 ρ 与 A，应补成 `0.5·ρ·Cl·A·v²`（反推当前 Cl≈ -0.13，偏小）。
- 滚阻：`F_rr = Crr · m · g ≈ 0.022·1900·9.81 ≈ 410N`，只在接地时施加。`Vehicle.js:272-274` 没有 `grounded` 判断，腾空仍在减速；且除以 `speed` 使用三维速度，含竖直分量。
- 燃油：`P_mech = T_eng · ω_eng`，`P_chem = (P_mech + P_idle)/η_th`，`V̇ = P_chem / LHV`。LHV 汽油 34.5 MJ/L（约 34.5e6 J/L，配置正确），η=0.32 合理，`timeCompression=22` 是赛段压缩系数，必须显式标注为非物理。`Vehicle.js:291` 的 `idle` 只在 `engineTorque<1` 时加入，油门略开就丢怠速功耗，应恒定加 `P_idle`。

## 7. 当前代码问题清单与修正优先级

P0 为 physicist 已修复项（行号按最新文件），P1/P2 为未改动的分析项（因删冗余代码可能有 1–3 行偏移，以最新文件为准）。

| # | 位置 | 问题 | 修正/状态 |
|---|---|---|---|
| P0 ✅ | `Vehicle.js:302-303` | Rapier 力/扭矩不自动清零，悬挂力逐帧累加 → 自弹射 | 已修：`resetForces(false); resetTorques(false)` |
| P0 ✅ | `Vehicle.js:122-127` | RPM 与 rad/s 混用 + 起步被怠速锁死 → 加速失效、锁红线升 6 挡 | 已修：先换算 rpm、加起步离合打滑 |
| P0 ✅ | `Vehicle.js:105-106` | 全油门过早升挡掉扭矩 | 已修：升挡点 `redlineRpm−200` |
| P0 ✅ | `Vehicle.js:133` | 扭矩曲线低谷 | 已定稿：`0.90+0.10·sin(πu)` |
| P1 | `Vehicle.js:181-187` | 回弹阻尼被 `clamp(...,0,...)` 抹掉 | 允许负力，回弹阻尼独立限速（未改） |
| P1 | `Vehicle.js:190-191` | 悬挂力施于接地点且沿地面法线，力臂 ~1m 产生假力矩 | 改施于 `w.worldPos`、沿 `t.up`（未改） |
| P1 | `Vehicle.js:218` | 侧向 B 峰值角 ~21°，过大；`Math.sign(vLat)` 零速抖振 | B≈12–20，改用平滑符号/`tanh` |
| P1 | `Vehicle.js:216-224` | μ 恒定，无载荷敏感性、无真正联合滑移 | 加 μ(Fz) 衰减 + 归一化合滑移 |
| P1 | `Vehicle.js:272-274` | 滚阻腾空仍生效、含竖直速度 | 加 `grounded` 判断，用水平速度 |
| P1 | `Vehicle.js:118-127` | 四轮同转速假设、无视差速与打滑 | 各轮转速 + 前后轴差速约束 |
| P2 | `Vehicle.js:138` | AWD 固定四等分，无 LSD/扭矩矢量 | 前后 50:50 + 滑移偏置 |
| P2 | `Vehicle.js:291` | 怠速功率判定条件错误 | 恒定加 P_idle |
| P2 | `main.js:117` | 无渲染插值 | prev/curr 位姿 + alpha 插值/slerp |

**P1「车辆掉出地形 y=-3.9」根因（已确认，非物理问题）**：`src/world/Terrain.js` 的 `_buildTrackFurniture()` 中护栏代码块误写两遍，导致 `postGeo` 重复声明、Vite 构建失败（`Terrain.js:854:10`）；Terrain 模块未加载 → 无地形网格/碰撞体。底盘碰撞体与静态 collider 本身正常（physicist 已澄清）。该问题归属 worldbuilder，不作为车辆物理错误收录。

验证数字（physicist 最终定稿实测）：静置 3s 车高 `y=1.239m`、`vy=0.0000m/s`、四轮载荷合计 `18639N`（对照 1900kg×9.81=18639N，静力平衡达标）、四轮接地计数 1111；`tests/physics.test.mjs` **9/9 PASS**。全油门 8s 末速 **104.0km/h**，最高 **2 挡**，`rpm∈[1209,7007]`，离地步数 **0**；**0–100km/h = 7.42s**（此前 96.6km/h 与"目标 4–8s"作废）。

验证顺序：先保证力清零 + 单位统一 + 悬挂符号正确，并用"静止 + 松手"与"高速落地"两种场景录像；确认不再自弹射后，再调 P1 轮胎曲线。
