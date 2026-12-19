# 燃油系统审查（fuel-audit）

> 只读审查。方法：① 读 `src/physics/Vehicle.js:303-312` `_updateFuel`、`src/core/Config.js:54-62` fuel 参数、`docs/PHYSICS_REALISM.md:80-94` BSFC 建议；② 浏览器实测（Playwright 自动驾驶跑完整场，`window.__game.vehicle.fuel` 逐点采样）。未改 src/。

## 一、实测数据（浏览器真机，注入自动驾驶）

| 场景 | 起始油量 | 结束油量 | 用时 | 消耗 | 速率 |
|---|---|---|---|---|---|
| 满油跑完整场（10CP+终点） | 68 L | 31.6 L | 102.5 s | 36.3 L（53% 油箱） | 0.354 L/s |
| 半油(31L)跑，带卡住复位 | 31 L | 0 L | 88 s 耗尽 | 31 L | 0.325 L/s |
| 原地怠速 10 s（不踩油门） | 68 L | 67.9 L | 10 s | 0.10 L | ~0.01 L/s |
| 卡住全油门原地轰油（轮速0，~6250rpm） | 60 L | — | 87 s | 36 L | **0.42 L/s** |

结论：**满油单场消耗约 53%（36L），不会中途耗尽**——可玩性目标达成；12 段量化 HUD 会掉约 6–7 格，`fuel` 数值从 68 走到 31，**可感知**。低油告警阈值 15% 实测触发（fuelLamp.on）。但半油起跑/多次卡住复位时可跑到见底，且原地轰油耗油反而最高——反直觉。

## 二、问题（按严重度）

**P0｜`reset()` 不补油，油量耗尽后重开仍为 0。** `Vehicle.js:362-372` reset 只复位位置/转速/挡位，不重置 `fuel`（仅构造函数 :57 设为满油）。浏览器实测：置 fuel=0 后点 `#restartBtn`，afterRestart.fuel=0、engineTorque=0 → **车永久趴窝，只能刷新页面**。这是致命可玩性 bug（与油耗速度无关），建议 team-lead 单独派单：restart 分支或 reset() 内补满 `VEHICLE.fuel.tankLiters`。

**P1｜恒定 η=0.32 等价 BSFC≈259 g/kWh，恰在发动机最优点。** `Vehicle.js:307` `η_th` 恒定、`Config.js:57` 0.32；真实部分负荷 BSFC 达 350（EPA EcoBoost map），同转速不同负荷油耗差 30%+。当前模型下"巡航/松油门"油耗被系统性低估（怠速仅 0.01 L/s 也源于此），策略维度缺失。但本作油门是二值键盘输入（W 常按=全油门），实际大部分时间工作在高负荷，偏差被压缩。

**P2｜怠速油耗几乎为零，P2"怠速恒定计入"收益极小。** `idlePowerWatts=5200` 经 η 与 LHV 压缩后仅 0.01 L/s，10s 才 0.1L；加 idle 与否对体感无差别，physic-realist 建议的 0.6 g/s 专用怠速流量属正确性洁癖而非可玩性刚需。

**P2｜timeCompression=22 未在 UI 标注。** 玩家若按真实油耗核算会发现油量/里程/时间矛盾（`PHYSICS_REALISM.md:94` 建议标注"赛段压缩×22"）。当前 UI 无此提示。

## 三、是否值得上 BSFC 查表

**建议：暂不急上（低优先级 P2），先修 P0 补油 bug。** 理由：① 上 BSFC 查表的唯一可感知收益是"部分负荷油耗策略"，但本作油门二值化、单场约 100s，玩家几乎全程全油门，查表与非查表差异 <5% 油箱，玩家感受不到；② 当前线性模型已满足"可感知但中途不耗尽"的核心可玩性目标（53%/场）；③ 查表需引入 6×6 表+双线性插值+ρ_fuel+怠速专用流量，增加 `Vehicle.js` 复杂度与调参面，收益/成本比低。若后续追求"策略真实性"评分或加入长按油门/节能驾驶玩法，再按 `PHYSICS_REALISM.md:92` 的 6×6 表（200–350 g/kWh）落地不迟。

参考：SOTA 佐证见 `docs/PHYSICS_REALISM.md:84-94`（x-engineer / EPA EcoBoost map / Golverk SAE941928 / MathWorks mapped engine）；实测油门二值化见 `src/core/Input.js:28-35`。
