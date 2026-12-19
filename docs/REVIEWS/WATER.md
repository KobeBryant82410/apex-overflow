# 水坑物理反应审查（water-audit）

范围：只读审查 + 浏览器实测（Playwright / 127.0.0.1:5180 / window.__game）。
对象：`src/physics/Vehicle.js`（surfaceAt / viscous / quadratic）、`src/world/Terrain.js`（水坑贴图与水面）、`src/world/TerrainMaterial.js`（地表材质）。未修改任何 src/。

## 结论
水坑反应**明显但不真实**：溅水粒子与减速都可见，但减速是"撞墙式急停 + 全油门卡死"，水面本身对车**零交互**，且无视线遮挡。综合判定 **不通过**。

## 实测数据（主线水坑 x=28,z=-96,r=9,depth=1.1；车 1900kg）
- 滑行 73.4→3.3 km/h：入水后 15m 内几乎停死（44.8→34.9→23→17→14→3）。
- 全油门 27.6→4.4 km/h：2.4s 仍在坑内 z=-95.8，油门无法脱困（等同陷车，非水坑减速）。
- 关键异常：中途 `groundedCount=0` 连续 10+ 采样、四轮 `load=0`；车身离地 1.1→2.53m、后轮离地达 4.2m——车被坑沿"弹飞"再砸远沿。
- 溅水粒子：存活数 10~55 → 200+，视觉明显（唯一达标项）；入水瞬间 slipAngle 峰值 0.414rad(24°)，打滑感存在但不连续。
- 表面判定抖动：`counts` 在 water2/dry2 → 空 → water2 间每 2~3 采样跳变。

## 问题与改进建议（精确到文件:行）
1. **P0 根因：坑深超过车轮射线可达范围**。`TrackSpec.js:243-245` 水坑凹陷 depth 1.10~1.20m；`Vehicle.js:153` `maxToi=restLength+wheelRadius+0.30=1.2m`，静止轮心离地约 0.9m，射线够不到 1.1m 坑底 → 轮离地、load=0、车飞越后砸地。建议：把物理碰撞用坑深压到 ≤0.35m（<wheelRadius 0.46m），水面高度用 `Terrain.js:463` 的 `+p.depth*0.62` 独立表达，不改碰撞地形；或 `Vehicle.js:153` 按 patch depth 动态加长 maxToi。
2. **P0 粘滞阻力过强且逐轮叠加**。`Config.js:73` water `viscous=620, quadratic=22`；`Vehicle.js:243-250` 每轮各施加 `min(26000, …)`，2 轮≈52kN / 1900kg≈27m/s²(2.8g)，μ 仅 0.30 → 水坑变减速墙。建议：viscous 降到 80~150、quadratic 3~6；把阻力改为整车施加一次或按接地轮数均分（`Vehicle.js:245` 除以接地轮数），目标 70km/h 过坑降到 55~65km/h 而非 3km/h。
3. **P1 水面无动态交互**。`Terrain.js:1059-1064` 仅 1.2cm 正弦浮动；`Terrain.js:484-532` 全为时间驱动滚动法线/Fresnel/泡沫，无车位置输入。建议：`Terrain.update(t)` 接收 vehicle，`Terrain.js:1061-1063` 按最近 puddle 内车速注入 wake（V 形尾波 + 临时 ripple，1~2s 衰减），或加 `uWake` uniform 扰动 `Terrain.js:501-505` 法线。
4. **P1 无视线遮挡**。`src/render/PostFX.js` 与 `src/ui/HudEffects.js` 全无 water/spray/wet 钩子。建议：过水坑按速度在屏幕生成水滴/泥点遮罩并渐隐（DiRT 2 挡风玻璃水花），复用 `Effects.js:52-77` 粒子的屏幕层。
5. **P2 表面判定抖动**。`Vehicle.js:344` 用众数汇总，短时 2 水 2 干会跳变。建议：按轮加权（water 优先）+ 0.2s 滞回。
6. **P2 溅水粒子已可用，保留**。`Vehicle.js:264-268` 触发条件 water 无条件发射；`Effects.js:68-71` 水滴速度 4.5、初速 1~4m/s，建议按车速调喷射角/高度使"高速大水花、低速小水花"更分级。

## 真实赛车游戏对照（WebSearch 查证）
- **Forza Motorsport 6**（Turn 10 / Greenawalt）：积水为 fully simulated standing water，按胎宽与攻角触发 aquaplane（近零牵引而非撞墙）；不同水坑有的可直冲——"not gonna slow you down enough"；按地表孔隙率（148 种）算摩擦；车会排开水、轮胎水雾降低能见度。
- **DiRT 2**：过水坑水花溅上挡风玻璃遮挡视野，需雨刷清除。
- 湿滑数据：120km/h 下 2mm 水膜可使抓地降 60%，刹车距离延长 1.8~2.4 倍。核心是**降附着/水滑**，不是线性粘滞拖死。
