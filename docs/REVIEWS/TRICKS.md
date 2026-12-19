# 特技系统只读审查（后空翻 / 漂移）

结论：**漂移可正常操作并计分；后空翻在正常跳台下几乎无法完成，只有人为超长滞空才能计分。** 两者代码链路本身无报错。

## 实测（Playwright，Chrome，127.0.0.1:5180，独立会话 tricksaudit）
- 漂移：起点 z=-140 给 24m/s，按住 W+Space+D → 0.4s 起 `drifting=true`，slipAngle 峰值 0.455rad(26°)，style 0→225；toast 依次出现「漂移 DRIFT」「漂移结束」。松 Space 纯转向也能触发（峰值 0.535rad），说明 Space 不是必要条件。
- 后空翻（真实起步飞坡 z=-118，114km/h 起跳，滞空约 3.2s，最高 y=15.5m）：**按住 W+S 时 pitchAccum 始终≈0**（W/S 抵消）；松开 W 只按 S 时 pitchAccum 最大仅 3.11rad(178°)，未达阈值 4.87rad(280°)，style 仅 +180（检查点），无 FLIP toast。
- 后空翻（人为 y=55m 高空，仅按 S）：pitchAccum 5.75rad(329°)，**toast「后空翻 BACKFLIP」正常显示，style +900**。证明检测/计分链路正确，失败原因是「扭矩太小 + 阈值过高 + 输入抵消」。

## 问题
1. **P0 后空翻实战不可达**：`Config.js:64` airControlTorque=4600 N·m，车 I_x≈3530kg·m² → α≈1.3rad/s²；叠加 `Vehicle.js:22` angularDamping=0.22，真实跳台 3s 最多转约 180°，而 `Config.js:92` flipMinAngle=280°。玩家正常游玩永远拿不到 flip 分。
2. **P0 输入抵消**：`Input.js:47` `airPitch=rawBrake-rawThrottle`；玩家腾空习惯性继续踩 W，再按 S 得 0，完全无俯仰控制（已实测）。这是最反直觉的坑。
3. **P1 重生残留角速度污染**：`Scoring.js:26-27` 只在构造/reset 时取 `_prevQ`；`main.js:234,242` 车辆复位不重置 scoring 的四元数基准，重生的大 yaw 跳变会被计入 pitchAccum，可能误判空翻。实测 y=45m 首帧 pitch 从 -0.4 起跳即为此类伪值。
4. **P1 漂移不判定刮蹭/出界中断**：`Scoring.js:64` 只看 speed+slipAngle；真实赛车（Forza Motorsport 官方）规定角度过大、出界、碰撞会打断 drift score 需重新 bank。当前出界罚分与漂移累计可同时发生。
5. **P2 漂移门槛宽松**：`Config.js:90` driftMinAngle=0.20rad(11.5°) 且取四轮绝对滑移均值，轻打方向即计分；`Scoring.js:68` 系数下限 0.5，微小角度也拿 170 分/秒。
6. **P2 无操作提示**：HUD/说明未提示「腾空需松开 W 再按 S 才能后空翻」，玩家无从得知。

## 精确改进建议（仅建议，未改 src/）
1. `Config.js:64` airControlTorque 4600 → 14000~18000（约 3~4×），使 ~2.5s 真实滞空可完成一圈；`Vehicle.js:22` angularDamping 0.22 → 0.08~0.12（落地姿态更利落）。
2. `Config.js:92` flipMinAngle 从 1.55π(280°) 降到 ~1.0π~1.1π(180°~200°)，允许半周/欠一圈给分，符合 Forza Horizon「滞空翻滚即给技术分」的宽容手感；可分级：180°给半分、360°给满分。
3. `Input.js:47` 改为刹车优先：`airPitch = rawBrake ? 1 : (rawThrottle ? -1 : 0)`；或新增独立键做前空翻，避免 W/S 抵消。同时 `Config.js`/操作提示注明「腾空松开油门按 S 后空翻」。
4. 在 `main.js:234,242` 的复位分支同步调用 `scoring.resetAirReference()`（新增方法：copy 当前 quaternion、清 pitchAccum/rollAccum/airElapsed/_prevAir），消除重生伪空翻。
5. `Scoring.js:64` 漂移判定追加 `!v.offTrack` 且角速度/碰撞中断条件；参考 Forza：按 speed+angle+duration+line 计分，中断需重新 bank。
6. `Config.js:90` driftMinAngle 0.20 → 0.28rad(16°)，`driftPointsPerSec` 系数下限从 0.5 提到 0.7，避免轻打方向刷分。
7. `Scoring.js:32-39` 连续漂移的 `this.style += rate*dt` 不经过 `_award`，无连击；建议按 0.5s 分片调 `_award` 以统一连击逻辑。

参考：Forza Motorsport Update 13 官方漂移说明（速度/角度/时长/走线计分、出界与碰撞打断需 bank）；Forza Horizon 5 对滞空翻滚给高额技术分（搜索结果 3/5）。
