# 粒子特效审查报告（fx-audit）

审查对象：`src/fx/Effects.js`（116 行，单池 GPU 点精灵）+ 触发点 `physics/Vehicle.js:264-268`、`main.js:236/243`、`game/Scoring.js:94`。只读审查，未改 `src/`。已用浏览器实测（`window.__game` 传送车辆压水坑/泥潭并逐帧采样粒子池）。

## 结论
粒子系统可用、接线正确，水花/泥浆在正确场景触发且质感达标。但"胎烟"实为缺失——代码无烟类粒子，漂移靠 `dry` 土尘替代；另有一处颜色错配和若干质感/数量问题。整体属"基础点精灵"层级，建议按 P1/P2 补强。

## 触发与数值核对（通过）
- `Vehicle.js:266` 触发条件 `surf.type in {mud,water} || skid>6`，且 `sp>3`；`surfaceAt` 判定链 `Terrain.js:435-455` + `TrackSpec.js:56-69` 水/泥坐标一致，字段 `mu/viscous/quadratic`（`Config.js:69-73`）真实存在。
- 浏览器实测：压水坑峰值存活 ~32 粒、均色 RGB[0.63,0.87,0.99]（水蓝）；压泥潭峰值 ~54 粒、均色[0.42,0.30,0.17]（泥褐）；干地直行（slip=0）不喷。触发与配色正确。
- 限流 `Effects.js:54-57`：按 dt 累加、单 emit ≤5 粒，帧率无关，避免固定步长狂喷；`MAX=2400` 环形复用，`gl_PointSize` 透视缩放并 clamp 1–42（`:33`），数值合理。

## 问题与改进建议
**P1**
1. 胎烟缺失：`Effects.js:58-61` 类型仅 `water/mud/dry/rock/grass`，无 `smoke/tire`。漂移/`Scoring.js` 特技只喷 `dry` 土尘。建议新增 `smoke` 类型：浅灰白、较大尺寸、低密度、向上慢飘+膨胀+长寿命，按 `-aSize` 负增长模拟扩散；与 `dry` 按滑移强度混合。
2. 复位/落地尘土颜色错配：`main.js:236/243`、`Scoring.js:94` 调 `burst('dry')`，但 `Effects.js:90` 中非 water 一律取深褐泥色 `[0.42,0.29,0.16]`，与 `emit('dry')` 的土色 `[0.68,0.60,0.46]` 矛盾。建议 `burst` 用与 `emit` 共享的 base 色表（把 `:58-61` 提为常量）。

**P2**
3. 数量偏保守：水坑仅 ~32 粒峰值，泥潭 ~54。建议水花 intensify 时 `n` 上限从 5 提到 8–10，泥潭再加落地二次溅射。
4. 仅圆形软边点精灵（`:38-42`）：无纹理、无旋转、无翻滚，水滴/泥块/尘外观一致。建议按类型给程序化贴图（水滴高光、泥块不规则、烟噪声）或用 InstancedMesh。
5. 无地面碰撞：粒子只受重力（`:102`）一直下穿地面/水面，无落地摊开或消失。建议加 `y<terrainH` 时钳制并淡出，水面粒子触发涟漪（与 `Terrain.js` puddle foam 联动）。
6. 无风/天气耦合：`weather-engineer` 的雨雪天气不影响粒子。建议大风天给横向漂移量。

**P3**
7. `NormalBlending`（`:24`）对烟尘/水花偏"贴纸感"，建议按类型切换 `AdditiveBlending`（水花高光）或预乘 alpha（烟）。
8. `_emitAcc` 为全局单累加器（`:16`），四轮共用一个 emit 调用序列，高滑移时四轮粒子来源无法区分；若需轮位胎烟建议按轮独立累加。

## 备注
实测期间 console 出现 `ReferenceError: sp is not defined`（`Vehicle.js:245` 行号经浏览器 sourcemap 映射），疑为他 agent 并行改动导致的瞬时 HMR 状态；刷新后 `sp` 在 `:230` 有定义、粒子正常喷发，未复现致命崩溃。已抄送 qa-director 复核。
