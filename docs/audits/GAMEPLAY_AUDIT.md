# 玩法全流程独立审计：大厅、四车切换、经典赛道与无尽地平线

> 审计日期：2026-12-19  
> 运行环境：Windows Edge（ANGLE D3D11，headless）+ Playwright Core；`vite preview` 端口 `5190`  
> 自动脚本：`.collab/gameplay_audit/audit.mjs`  
> 结构化结果：`.collab/gameplay_audit/report.json`  
> 截图证据：`.collab/gameplay_audit/shots/*.png`

> **2026-12-19 载具更新说明**：本文 42 项全流程审计记录的是原生高模切换前的基线。随后 `redwood-r5` 最终采用完整的 Audi 90 quattro GTO 原生高模 GLB（`audi_a90.glb`，199,748 面、57 网格、31 材质、48 张贴图、原生独立四轮），`dune-t4` / `neon-rs` 也使用原生高模 GLB；Polo R WRC 扫描源因左前翼子板/保险杠缺面已被淘汰、不再分发。最新车模加载、四轮 `sync`、涂装与局内热切换证据见 `.collab/highpoly_staging/vehicles/audi_a90_verify/report.json`。玩法逻辑（检查点、复位、调校重映射、无尽计圈）未因换模改变。

## 1. 结论

- **玩法审计共 42 项检查，42/42 全部通过**；`console error / pageerror / requestfailed = 0`。
- **修复并复测通过 2 个高优先级缺陷**：
  - 局内热切换载具后，调校面板仍按旧车基线写入（见第 7.1 节）。修复后从 GR5 切到 T4 时，漂移预设正确重映射为 `1034 N·m / 2182 N·m / 4767 N`，车重保持 `1650 kg`。
  - `R` 键 / 卡住 / 出界复位曾会落到“尚未通过的下一检查点”圆心，下一帧立即白送检查点与分数；现改为回到最近已通过检查点或发车格（见第 7.2 节），真实键盘回归 `cp 0→0`、`cp 1→1` 均通过。
- 既有告警仅 2 条，均非本次玩法阻塞：Rapier 初始化参数弃用提示；`[GltfCar] 未找到节点: carbon fibre`。

## 2. 方法与口径

- 每组场景使用独立浏览器上下文，统一以 `window.__apexReady === true` 且 loading 隐藏作为就绪条件。
- 绝大部分检查通过 `window.__game` 只读快照读取 Rapier 刚体质量、轮位、计分、导演权重、HUD 与 `localStorage`；仅对“传送过检查点 / 切换进度”使用调试入口缩短台架时间。
- 新增真实键盘冒烟，不直接改速度：Playwright 发送 `W`、`W+D`、`C`、`Shift`、`R`，核对车速、位移、偏航、视角、氮气 boost 载荷与复位落点。
- 覆盖视口：`1440×900`（桌面）与 `720×430`（窄屏）；检查 `scrollWidth - innerWidth`、元素边界与矩形相交面积。
- 构建产物由 `npm run build` 生成；本次审计前的构建成功（101 modules，`dist/assets/index-*.js` 约 3.74 MB / gzip 1.31 MB，Vite 提示 chunk > 500 kB 属体积告警，不影响运行）。

## 3. 大厅、选车与跨图

| 检查 | 结果 | 关键证据 |
|---|---|---|
| 赛道卡与载具卡完整 | 通过 | 4 条赛道 `apex-grand, redwood-rally, dune-canyon, endless-horizon`；4 张载具卡；默认 Apex GT |
| 大厅快速连点载具卡 | 通过 | 连点后收敛到 `dune-t4`：质量 `1650 kg`、碰撞盒 `1.08×0.40×2.42 m`、HUD“沙海 T4”、`localStorage.apex.vehicle=dune-t4`、场景仅 1 个车组 |
| 选非当前赛道 | 通过 | 选择“无尽地平线”后按钮变为“载入 无尽地平线”，`overflowX=0` |
| 跨图保留载具 | 通过 | URL `?track=endless-horizon&vehicle=redwood-r5`；加载后 `vehicleId/carId=redwood-r5`、质量 `1230 kg`、选择保留 |
| Enter 开始 | 通过 | `started/running=true`、`startOverlay` 隐藏、`body.playing`、无尽条显示 |

## 4. 局内热切换与调校

| 检查 | 结果 | 关键证据 |
|---|---|---|
| `]` 切换到 Audi 90 GTO 不白送进度/分数 | 通过 | 切换前后 `cp 0→0`、`style 0.00→0.00`；落点退回已通过检查点 |
| Audi 90 GTO 车模/物理/标签同步 | 通过（复测更新） | `redwood-r5`、Audi 90 quattro GTO 原生高模 GLB（199,748 面）、`1230 kg`、前轮 `z=-1.36`、HUD 标签含“Audi 90 GTO”、场上仅 1 车组 |
| `[` 切回 Apex GT | 通过 | GLB 车体、`1450 kg`、前轮 `z=-1.62`、仅 1 车组 |
| HUD 载具按钮循环 | 通过（复测更新） | 点击后 `apex-gt → redwood-r5`，标签“Audi 90 GTO” |
| HUD 快速三连点 | 通过 | 串行化收口：`vehicleId=carId=stored=dune-t4`，场景 1 车组 |
| GR5 应用“赤杉漂移”预设 | 通过 | 按 GR5 基线缩放：轮端峰值 `658 N·m`、NOS `1727 N·m / 3300 N`、质量 `1230 kg`、扭矩滑杆 `940` |
| 热切换 T4 后调校重映射 | 通过（修复后） | `preset=drift`、质量 `1650 kg`、轮端 `1034 N·m`、NOS `2182 N·m / 4767 N` |
| RS 恢复最佳调校 | 通过 | RS 基线 `930 N·m / 5.10`、NOS `2400 N·m / 5000 N`、质量 `1320 kg` |
| 无 URL 参数重新载入 | 通过 | 从 `localStorage` 恢复 `neon-rs`，卡片选中与 HUD 标签一致 |

## 5. 经典天脊与无尽地平线

### 5.1 经典天脊大奖赛

- 14 个检查点按顺序全部触发：`1,2,...,14`。
- 冲线后结算层显示、计时停止并写入本场总分：`total=10908`（时间奖励随帧耗时轻微浮动），赛道名“天脊大奖赛环线”。
- “再跑一次”清空 `finished/cp/elapsed/style`，隐藏结算层，保留 `redwood-r5`，油箱恢复约 `95 L`。
- “返回大厅”清除查询串，恢复 4+4 卡、开始层与默认赛道 `apex-grand`。

### 5.2 无尽四象与连续过渡

| 进度 `p` | 章节 | 权重独占 | 天气 / 背景 | 抓地 `gripScale` | HUD |
|---|---|---|---:|---:|---|
| 0.04 | 雪线晨曦 | alpine=1 | clear / mountains | 0.94 | `S01 · 雪线晨曦` |
| 0.33 | 赤杉雾径 | redwood=1 | overcast / coast | 0.86 | `S02 · 赤杉雾径` |
| 0.57 | 赤漠落日 | desert=1 | sunset / desert | 0.92 | `S03 · 赤漠落日` |
| 0.765 | 霓虹都会 | city=1 | night / city | 0.97 | `S04 · 霓虹都会` |

- 四个分界 `0.16 / 0.50 / 0.64 / 0.89` 均为 5/5 权重。`p=0.16` 的 `rawBlend=0.49999999999999994` 在严格 `raw >= 0.5` 阈值下仍属旧章，天气/标题/HUD 与阈值保持一致，不判为缺陷。
- 四段过渡窗按 `0.004` 步进扫描：权重和始终为 1；最大单步权重变化 `0.1321`、`wet` `0.1163`、`sand` `0.1083`，无突变或 NaN。
- 14 检查点顺序可清完；冲线后 `scoring.lap=1 / currentLap=2 / cpIndex=0`，未出结算，`lapTimes` 新增 1 条且 `bestLapTime` 有限，`styleGain=1680`，HUD 显示 `L02 · 0/14` 与 `LAP 02 · BEST 00:01.6`。
- 导演同步：冲线落点已回卷到雪线；`cycle` 相对基线 +1、`currentLapDirector` +2，权重回到 `alpine=1`，`endOverlay` 保持隐藏。

## 6. 真实键盘驾驶与布局

| 输入 / 视口 | 结果 | 实测 |
|---|---|---|
| `W` 加速 1.8s | 通过 | 末速 `73.6 km/h`、位移 `17.4 m`、`throttle=1` |
| `W+D` 转向 | 通过 | `steer=1`、偏航变化 `-0.272 rad`、速度 `87.4 km/h` |
| `C` 视角切换 | 通过 | `chase → hood` |
| `Shift` 氮气 | 通过 | `triggers=1`、`state=active`、`boostActive=true`、`boostedTime=0.363s` |
| `R` 复位（尚未过检查点） | 通过（修复后） | 回到发车格：落点误差 `0.01 m`、速度 `0.5 km/h`、`cp 0→0`、`style 352.8→352.8` |
| `R` 复位（已过 CP1 后前进 20m） | 通过（修复后） | 退回 CP1：`targetIdx=0`、落点误差 `0.01 m`、`cp 1→1`、`style 577.8→577.8`，不跳到 CP2 |
| 720×430 大厅 | 通过 | `overflowX=0`，开始按钮 `x=22..188`，4 张载具卡 |
| 720×430 局内 HUD | 通过 | 载具按钮、竞速条、无尽条、小地图、遥测舱、NOS 全部位于视口内，配对矩形重叠面积均为 0 |

## 7. 发现的问题与处置

### 7.1 已修复：热切换载具后调校按旧车基线重映射

- **严重度**：高（调校数值与当前车辆基线不一致）。
- **复现**：局内 GR5 应用“赤杉漂移”预设，再切换到 T4。
- **修复前**：刚体质量变为 T4 的 `1650 kg`，但轮端仍为 GR5 的 `658 N·m`、NOS `1727/3300`。
- **根因**：`src/main.js` 的 `performVehicleSwitch()` 在 `currentVehicleId = id` 之前调用 `weatherPanel?.refreshTune?.()`，`applyActiveTune` / `estimateTune` 闭包读取旧 `currentVehicleId`。
- **修复**：先更新 `currentVehicleId`，再刷新调校；失败回滚路径同步恢复 `previousId` 并再次刷新。
- **复测**：GR5 drift → T4 drift 得到 `torque=1034`、`nosTorque=2182`、`nosJet=4767`、`mass=1650`；RS 恢复最佳仍为 `930/2400/5000`，无回归。

### 7.2 已修复：`R` 复位曾把车放到“下一检查点”圆心并白送检查点/分数

- **严重度**：高（可绕过全部赛道进度；同时影响手动 `R`、卡住自动复位与出界复位）。
- **修复前复现（Apex GT / 天脊大奖赛，开局不驾驶连续按 `R`）**：

| 按键 | `cpIndex` | `style` | 车辆位置 `(x,z)` | 当前复位目标 `idx` |
|---|---:|---:|---|---:|
| 初始 | 0 | 0 | `(40, -470)` | 0 |
| R1 | 1 | 180 | `(160, -440)` | 1 |
| R2 | 2 | 405 | `(355, -365)` | 2 |
| R3 | 3 | 675 | `(485, -180)` | 3 |
| R4 | 4 | 990 | `(435, 15)` | 4 |
| R5 | 5 | 1350 | `(320, 170)` | 5 |

- **根因**：`src/main.js` `checkpointResetPose()` 取 `CHECKPOINTS[scoring.cpIndex]`，而 `scoring.cpIndex` 表示“尚未通过的下一检查点”；重置落点就在该检查点半径 `cp.r` 内，下一帧 `Scoring.update()` 立即判定通过并 `_award(180)`。
- **修复**：`src/main.js` `checkpointResetPose()` 改为 `scoring.finished || scoring.cpIndex <= 0` 时返回 `spawn()/START.yaw`；否则取 `CHECKPOINTS[Math.min(scoring.cpIndex - 1, CHECKPOINTS.length - 1)]` 并朝向下一目标；`vehicleSwitchPose()` 同步复用该位姿。相关注释已更新。
- **复测**：修复后全量脚本 **42/42**。回归断言要求 `R` 后 `cpIndex` 不增长、`style` 增量 `<50`、落点误差 `<=2.5 m`、速度 `<12 km/h`；未过检查点与已过 CP1 两种情况均通过，分别落在发车格与 CP1 原点。

### 7.3 非缺陷说明

- `p=0.16` 分界在 JS 浮点下 `rawBlend=0.49999999999999994`，权重仍为 5/5，天气/标题/HUD 内部按同一 `raw >= 0.5` 阈值一致切换，不构成玩法问题。
- Rapier 初始化弃用参数与 GLB 缺失 `carbon fibre` 节点为控制台 warning，不产生 error/failed request，车模可正常渲染。

## 8. 复现

```powershell
npm run build
node tests/gameplay_acceptance.test.mjs      # 34/34 Node 回归：目录/接线/复位/导演/闭环计分
node .collab/gameplay_audit/audit.mjs
```

- 脚本自动在 `5190` 启动 `vite preview`（若已有服务则复用），结束后写入 `report.json` 并在失败时返回非零退出码。最终构建（含两项修复）后运行退出码为 `0`，汇总 `42/42, errors=0`。
- `tests/gameplay_acceptance.test.mjs`：**34/34 项通过**，把本次审计的关键约定固化为无需浏览器的 Node 回归（4 赛道 + 3 群系、4 载具 + 16 涂装、大厅/HUD/热键接线、`checkpointResetPose` 防跳关语义、`currentVehicleId` 先于 `refreshTune`、无尽四章权重连续与闭环计分）。
- 关键截图：`lobby-1440.png`、`lobby-selected-endless.png`、`live-neon-rs.png`、`endless-after-lap.png`、`lobby-720x430.png`、`endless-720x430.png`、`keyboard-smoke.png`。

## 9. 局限

- 检查点清完与无尽圈数采用“调试入口定位 + 真实渲染帧”加速，未做整圈完整人类时长驾驶（3.2 km 连续绕圈）；真实键盘冒烟覆盖了起步、加速、转向、视角、氮气与复位输入。
- 未覆盖手柄、触屏、音频听感与长时间稳定性（>10 分钟）测试。
- 由于未提供暂停功能，本报告不声明暂停/恢复通过。
