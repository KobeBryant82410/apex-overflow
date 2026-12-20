# 景物落点审计与修复（ELEMENT PLACEMENT AUDIT）

> 针对反馈「好多元件生成到赛道上了」：对四条赛道的自动景物做逐实例可信化审计，
> 统一改用与可见路面同源的平滑走廊 + 完整 footprint + 静态碰撞体避让。
> 本文只覆盖落点、筛选、避让与布局；材质/造型/转场由各自模块负责，未在此改动。

## 1. 结论速览

| 赛道 | 修复前 solid 违规（road / rail / static） | 修复后 solid 违规 | 修复后 minEdge | 最终实例数（含 overhead / decal） |
|---|---:|---:|---:|---:|
| endless-horizon | 85 / 31 / 0（共 116） | **0 / 0 / 0** | **3.486m** | 1018（solid 641 + overhead 339 + decal 38） |
| apex-grand | 11 / 14 / 3（共 28） | **0 / 0 / 0** | **3.845m** | 330（solid 330） |
| redwood-rally | 40 / 23 / 8（共 71） | **0 / 0 / 0** | **4.147m** | 978（solid 938 + overhead 40） |
| dune-canyon | 28 / 11 / 8（共 47） | **0 / 0 / 0** | **3.979m** | 566（solid 566） |

修复前基线：`.collab/element_audit/before2.json`；最终报告：`.collab/element_audit/final.json`
（中途快照 `after.json` / `mid2.json` 保留用于对照）。四条赛道页面 console errors 均为 0。

经典三图实例总数与修复前完全一致（330 / 978 / 566），没有靠删景来清零；
无尽模式由 753 增至 1018，是因为护栏把原本被折线校验误拒的落点向外推回合法区，
以及并行渲染 Agent 同期补充了细枝树冠与城市构件，新落点同样全部通过审计。

## 2. 审计方法（`.collab/element_audit/audit.mjs`）

- **世界高度截断**：用 `terrain.heightOnMesh(实例中心)` 作为地面基准，只审计地面以上
  `3.4m` 内的实体；高于此的计入 `overhead`（如门架横梁、灯臂、广告牌上半部、树冠），
  不再把悬空构件误报为挡路。
- **半透明贴片**：`AdditiveBlending` 或 `transparent && depthWrite=false` 的材质计为 `decal`，
  不参与碰撞净空判定。
- **完整 footprint**：取实例局部顶点在 `localCut` 以下的低矮部分，按 3m 网格连通聚类后
  各自求凸包（跨路砂岩拱因此拆成左右两个独立拱脚），再变换到世界空间。
- **距离口径**：用 `terrain.roadCorridor`（与 `TerrainMaterial` 路面 ribbon 同源的
  centripetal Catmull-Rom 平滑走廊，step 1.2m）计算每个凸包顶点到路缘的净距，取最小值。
- **静态碰撞**：对 `terrain.staticColliderMeta` 的 OBB 做凸包/多边形相交检测（只比较
  地面以上 3.4m 高度带）。
- **判定阈值**：`road: minEdge < 0.15m`；`rail: 0.15m ≤ minEdge < 3.20m`；
  `static: 未入路面但 OBB 相交`；其余为 `clean`。
- **健壮性**：并行开发期间 Vite HMR 可能整页重载，脚本内置 `auditWithRetry` 重新等待
  ready 后重试；支持 `APEX_AUDIT_PORT`、`AUDIT_TAG`、`AUDIT_TRACKS` 环境变量。

> 早期基线 `before.json` 未做高度截断与连通聚类，把跨路拱、高位广告牌、门架横梁都算成
> 压路；`before2.json` 是修正口径后的可信基线，本文数字均以它为准。

## 3. 根因

1. **折线 vs 平滑路面**：景物摆放使用 `routeDistance` / `sampleRoute` 的折线中心线与法线，
   而可见路面/护栏是平滑 Catmull-Rom 曲线。实测折线采样点到平滑中心线的最大偏差：
   apex `18.24m`、redwood `21.14m`、dune `17.78m`、endless `20.38m`。
   按折线法线摆到「路缘外 4m」的物体，在发卡弯会被甩到真实路面或护栏内侧。
2. **只校验中心点**：大 footprint 物体（路灯、门架、广告牌、拱脚、沙丘）边缘压路或蹭护栏。
3. **特殊物件参数**：沙漠拱脚实际半径约 4.6m，旧跨距 `hw+8.6` 不足以让拱脚落到护栏外；
   城市路灯 `hw+3.5`、门架 `hw+3.0` 直接落在护栏处；广告牌同理。
4. **静态碰撞体被忽略**：蕨类、蘑菇、灌木、树、岩石只看路距，会长进检查点立柱、
   路牌柱、门架塔里。
5. **写死的世界坐标路牌**：`Terrain._buildTrackFurniture` 旧版把 7 块大路牌的世界坐标
   按默认赛道硬编码，在红杉/沙丘/无尽上直接立在行车道中（dune 最差净距 `-7.49m`），
   并创建了真实 Rapier 碰撞体；另有约 150 块按折线 `13.4m` 单侧铺的旧导向箭头贴片，
   与 `TrackLayout/TrackDressing` 的弯道牌重复。
6. **地被/植被穿路**：`GroundCover` 草花碎石、`Vegetation` 树与碎石、`Terrain._buildScenery`
   岩石同样使用折线距离。
7. **沙丘旋转 footprint**：只按中心投影估算，未覆盖旋转后的外接半径，个别沙丘与路牌
   出现 `minEdge ≈ -0.004m` 的擦碰。

## 4. 修复方案

### 4.1 共享落点护栏 `src/world/PlacementGuard.js`

- 常量：`RAIL_EDGE_CLEARANCE=3.2`、`RAIL_GUARD_CLEARANCE=3.55`（含 0.35m 余量）、
  `STATIC_GUARD_PAD=0.45`、`GROUND_GUARD_HEIGHT=3.4`。
- `getRoadCorridor`：优先 `terrain.roadCorridor`，否则由 `track.route/routeHalfWidth`
  构建平滑走廊；`getCorridorQuery` 用 24m 网格 + 环形扩展加速，语义与
  `corridor.nearest` 完全一致（单测 500 随机点最大差 0）。
- `frameAtRouteS(s)` / `frameAt(x,z)`：把折线弧长或任意坐标映射到平滑路框
  （位置、切向、法向、半宽、净距）。
- `testCircle(x,z,radius,cfg)`：完整 footprint 到路缘净距 ≥ 3.55m，且不与 3.4m 高度带内
  的静态 OBB 相交（`circleIntersectsOBB` 与 Rapier/THREE 绕 +Y 旋转约定一致，
  同时兼容预计算 `cos/sin` 与原始 `yaw`）。
- `findSafeAlongRay`：从路线/路框向外按 1.1m 步进试探，直到完整 footprint 合法；
  支持范围 `bounds`，用于把「中心点合法但边缘压路/撞牌」的落点平滑外推。
- `placeAtRouteS`：折线弧长 + 侧向 + footprint 半径的一站式安全摆放。

### 4.2 `src/world/BiomeScenery.js`

- `createTerrainSampler` 创建 guard（3.55m / 0.45m）；`validSpot` 改用平滑净距
  `distance - hw ≥ 3.55 + radius`，`minRoute/maxRoute` 同步用平滑距离，并用
  `findStaticBlocker` 避开检查点/路牌/门架；保留 patch、exclusion、坡度、边界逻辑。
- `DuneSandDunes` footprint 改为旋转外接圆 `hypot(sx, sz) + 0.25`，消除擦碰（dune 最终 566）。

### 4.3 `src/world/EndlessScenery.js`

仅改落点/避让（未改 `update()`、opacity、材质、造型）：

- `createPlacer.place()`：`frameAtRouteS` 取平滑路框，初始偏移
  `hw + max(clearance, radius+3.55)`，再 `findSafeAlongRay` 外推并按范围与 `canReserve` 校验。
- 沙漠拱门：平滑路框 + `FOOT_RADIUS=4.6`，迭代增大跨距直到两侧拱脚
  `testCircle(..., {minClearance:3.55})` 均合法；拱顶/门头随跨距自动跟随。
- 沙漠沙丘：按旋转投影计算 footprint 后外推。
- 城市路灯（`POLE_RADIUS=0.26`）、霓虹门架（`POST_RADIUS=0.52`，迭代求 `halfSpan`）、
  路侧全息牌（柱半径 0.45）一律用平滑路框 + 完整 footprint 外推。

### 4.4 `src/world/Terrain.js`

- `_buildScenery` 岩石改用 `roadCorridor.edgeClearance(x,z) >= 3.55 + footprint`，
  并避开 `PATCHES` 与静态碰撞体。
- `_buildTrackFurniture`：移除写死世界坐标的旧 `signDefs`，改为按当前赛道平滑中心线
  `frac` 取点，用 5.6×1.4m 路牌 footprint（半径 3.15m）`findSafeAlongRay` 外推并朝向
  来车（7 块牌实测最小净距 4.18m，立柱 4.62m）；删除旧版 150 块折线单侧导向贴片，
  弯道牌统一由 `TrackLayout/TrackDressing` 负责。

### 4.5 `src/world/GroundCover.js`、`src/world/Vegetation.js`

- 草簇心/草株/花簇心/花株/碎石按各自 footprint 阈值校验 `roadEdgeClearance`
  （约 `0.7 / 0.25 / 0.8 / 0.3 / 0.55+s`）。
- 树落点要求 `roadEdgeClearance >= 4.9`；路侧碎石要求 `>= 1.1 + s*1.05`。
- 无 `roadEdgeClearance` 的旧 mock 环境仍用 `Infinity`/旧距离回退，不破坏兼容。

## 5. 验证

### 5.1 逐实例扫点审计（`final.json`）

| 赛道 | total | solid | road | rail | static | clean | overhead | decal | minEdge | errors |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| endless-horizon | 1018 | 641 | 0 | 0 | 0 | 641 | 339 | 38 | 3.486m | 0 |
| apex-grand | 330 | 330 | 0 | 0 | 0 | 330 | 0 | 0 | 3.845m | 0 |
| redwood-rally | 978 | 938 | 0 | 0 | 0 | 938 | 40 | 0 | 4.147m | 0 |
| dune-canyon | 566 | 566 | 0 | 0 | 0 | 566 | 0 | 0 | 3.979m | 0 |

无尽分章盘点（全部 0 违规）：alpine 186（全 solid）；redwood 245（solid 188 / overhead 57）；
desert 136（全 solid）；city 451（solid 131 / overhead 282 / decal 38）。

### 5.2 静态碰撞体探针（`.collab/element_audit/probe_static_summary.mjs`）

- endless：Terrain 动态路牌 7 块（`sign` minEdge 4.18m、`signPole` 4.62m）；
  旧写死路牌与旧静态路牌已不再出现。
- apex / redwood / dune：仅剩既有检查点立柱（28/28/26，位于路缘外 0.50–0.58m 的门外侧）、
  门架横梁（14/14/13，悬空跨越路面）、`TrackDressing` 路牌（`sign` 536/536/600，
  牌板外缘净距 2.88/2.88/2.67m，贴护栏外侧的既有设计，未进入路面）、立柱
  （`signPole` 567/567/631，3.59–3.60m）、门架塔 `portalTower` 8 个（4.87m）、
  `portalBeam` 4 个（悬空）。**静态碰撞体 0 个进入路面。**

### 5.3 植被 / 地被实例中心探针（`.collab/element_audit/probe_ground_vegetation.mjs`）

| 赛道 | Vegetation 实例 / 入路 / 最小净距 | GroundCover 实例 / 入路 / 最小净距 |
|---|---|---|
| apex-grand | 1030 / 0 / 2.70m | 12123 / 0 / 0.78m |
| redwood-rally | 645 / 0 / 2.04m | 14014 / 0 / 1.10m |
| dune-canyon | 310 / 0 / 2.20m | 5624 / 0 / 0.65m |

（endless 不单独使用这两个组，其植被/地被都在 `EndlessScenery` 内随主审计覆盖。）

### 5.4 自动化测试

- `node tests/element_placement_guard.test.mjs`：**21/21**。
  覆盖护栏常量、网格加速等价性（500 点 maxDiff=0）、四条真实赛道折线偏差
  （18.24 / 21.14 / 17.78 / 20.38m）、618 个真实赛道扫点（旧摆法 299 个违规、
  新护栏 0 失败 0 违规，minEdge 恒 ≥ 3.550m）、旋转 OBB（含与 AABB 的区别）、
  静态高度带（低桩命中、8m 横梁不挡）、向外 nudge、静态绕行、bounds 拒绝、`heightAt` 优先级。
- `tests/biome_differentiation.test.mjs`：**44/44**。测试 `mockTerrain` 同步改为提供
  与真实 `Terrain` 一致的平滑 `roadCorridor`（原折线口径在发卡处把合法落点误判为 8.73m）。
- 其他回归：`endless_director` 55/55、`checkpoint_gate` 41/41、`road_surfaces` 162/162、
  `rail_clearance` 27/27、`tools/verify_tracks.mjs` 194/194、`endless_art_kit` 40/40、
  `ez_tree` 12/12、`vehicle_catalog` 26/26、`vehicle_physics_audit` 45/45、
  `water_removal_patrol` 20/20。
- `tests/gameplay_acceptance.test.mjs` 33/34：唯一失败项为 `main.js` 接线的静态文本检查
  （属并行玩法 Agent 的改动范围，与落点无关）。
- `npm run build`：成功（约 2.3s，仅有既有的 chunk 体积提示）。

### 5.5 视觉截图

`.collab/element_audit/shots/final-*.png`：无尽沙漠/城市与经典三图目检，
路面无大件景物、路灯/门架/广告牌/拱脚均在护栏外、检查点横梁正常跨路。

## 6. 复跑方式

```powershell
# 1) 启动 Vite（审计默认端口 5196，可用 APEX_AUDIT_PORT 覆盖）
npx vite --host 127.0.0.1 --port 5196

# 2) 落点护栏单测
node tests\element_placement_guard.test.mjs

# 3) 四赛道逐实例审计（约 50s）
$env:APEX_AUDIT_PORT='5196'; $env:AUDIT_TAG='final'; node .collab\element_audit\audit.mjs
# 只审计部分赛道： $env:AUDIT_TRACKS='dune-canyon'

# 4) 静态碰撞体与植被/地被探针
node .collab\element_audit\probe_static_summary.mjs
node .collab\element_audit\probe_ground_vegetation.mjs
```

## 7. 残余风险与边界

- **检查点立柱/横梁、门架梁体**：`checkpointPost` 位于路缘外约 0.2–0.6m、横梁跨越路面，
  是赛道门架既有设计，不在本次景物 scatter 调整范围；车辆碰撞与通过逻辑仍由
  `CheckpointGeometry/RaceElements` 负责。
- **`TrackDressing` 路牌贴护栏**：牌板外缘净距约 2.67–2.88m（在路面外、护栏外缘 3.2m
  内侧一点），属于既有贴护栏布置；本次只确保它与点位不进入路面、不与静态体互穿。
  若后续要求所有牌板都退到 3.2m 以外，可单独调 `TrackDressing` 的 `SIGN_ATLAS` 布局。
- **`GroundCover` 探针为中心距**：草簇/碎石贴图边缘可能接近路缘（最小中心净距 0.65m），
  但无中心落入路面；生成阶段已按各自 footprint 阈值过滤。
- **并行修改**：`EndlessScenery.js` 在本审计期间仍被渲染/转场 Agent 修改
  （16 处 `placementGuard` 调用保持完整，最终审计基于最新 1018 实例版本）。
  后续若新增批量景物或改变路线/半宽，请复跑 `tests/element_placement_guard.test.mjs`
  与审计脚本。
- 未新增/修改任何依赖，未改动车辆、物理、转场与渲染造型实现。
