# 转向灵敏度只读审查（steering-audit）

## 结论
当前为「全速段恒定最大转角」模型：`steerSpeedFalloff` 定义了却从未被读取，
Ackermann 衰减只改变内外轮分配、并不减小平均转角。结果是**低速不够灵活、高速极不稳定**，
违背真实赛车「低速灵活/高速稳定」手感。以下为证据与精确改法（建议交 physics-realist 实施）。

## 证据
- `Config.js:42-44` steerMax=0.56rad(32°)、steerSpeedFalloff=0.020、steerRate=5.2。
- `Vehicle.js:199` `base=-c.steer*steerMax`，无任何速度因子；`Vehicle.js:201` `ackPct=max(0.15,1-v/45)`
  只喂给 `Vehicle.js:210` 的 Ackermann 插值，内/外轮此消彼长，**平均转角恒定**。
- Grep 全 src：`steerSpeedFalloff` 仅出现在 `Config.js:43`，零引用 → 死参数，高速衰减未实现。
- 数学复算（L=3.24,T=1.72）：满舵内轮 36.9°/外轮 28.3°，差 8.7°（几何正确）；
  但 0→200km/h 平均转角 32.6°→32.2°、有效转弯半径 5.1m→5.2m，**几乎不随速度变化**。
- 浏览器实测（`window.__game`，恒定车速满舵 240 步）：前轮角 20/60/100/140km/h
  = ~29-35°（无衰减）；100km/h 时 slipAngle 达 61°（严重推头/失控）、140km/h 直接离地。
  车辆层转向 t50≈0.15s，叠加 Input 层 `dt*7.0`(`Input.js:35`) 总满舵约 0.3-0.4s。
- SOTA 对照：NWH VehiclePhysics2 默认转角倍率 0km/h=1.0、54km/h=0.4、180km/h=0.2；
  AC/Project CARS 的 Speed Sensitivity、RBR 的 speed fade 均为「最大角随速度降到 15-25%」；
  高速角速度通常保留低速的 40-60%。转向速率与转角上限必须分开两条曲线。

## 问题
1. **P0 高速失控**：100km/h 满舵仍 32°，5m 半径对应侧向加速度 v²/R≈15g，远超 μ=1.0 抓地极限
   → 必然甩尾/推头；实测 61° 侧滑佐证。
2. **P0 死参数**：`steerSpeedFalloff` 未接线，注释「防高速失控」是空承诺。
3. **P1 低速灵活度不足**：32° 锁角对 3.24m 轴距属街车水平，越野/漂移弯偏钝，可放到 38-42°。
4. **P1 Ackermann 高速反向**：ackPct→0.15 时插值倒向 base，内外轮差被抹平，高速反而丢失转向几何收益。
5. **P2 速率与角度耦合未分层**：仅 steerRate 一阶滤波，无独立高速速率曲线，反打救援偏慢。

## 精确参数建议（仅建议，不改 src/）
- 启用衰减：在 `Vehicle.js:199` 后按速度缩放 base，例如
  `steerFactor = clamp(1 - steerSpeedFalloff*speedKmh, 0.20, 1)`（0km/h=1.0、100km/h=0.20 保底），
  或直接用 NWH 曲线 1.0/0.4/0.2；`steerSpeedFalloff` 由 0.020 按此式调到约 0.008（每 km/h）。
- 目标：满舵有效转角 0km/h≈38°、100km/h≈12°、180km/h≈7°；对应转弯半径约
  5m→45m→130m，高速打死不再失控。
- `steerMax` 0.56→0.66rad(38°) 提升低速灵活；`steerRate` 5.2→6.5 改善初段响应（保底不高于 7）。
- Ackermann：把 `ackPct` 只作用于 `delta` 项（内轮增量），不要让高速插值回退到 base。
- 增加独立高速速率倍率（如 1.0→0.5），保留反打能力；两项分层是 SOTA 共识。
- 验收：浏览器按 A/D 满舵，20/60/100/140km/h 记录前轮角与 R，需单调递减灵敏度且 slipAngle<20°。
