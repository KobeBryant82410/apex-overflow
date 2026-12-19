# 三材质公路系统（沥青 / 沙石 / 泥巴）

> 归属：`road_surfaces` 子任务。实现文件：`src/world/RoadSurfaces.js`、`src/world/TerrainMaterial.js`；
> 验收：`tests/road_surfaces.test.mjs`；自验过程截图（`.collab/road-shots/`）已在交付打包前清理。

## 1. 设计目标

- 三条赛道不再共用一条“压实土 + 红白缘石”的单一贴图，而是由 **沥青公路 (`asphalt`)**、
  **沙石路 (`gravel`)**、**泥巴路 (`mud`)** 三套独立程序化 PBR 建模按赛段主题混铺。
- 视觉、物理、小地图/HUD 共用 `ROAD_SURFACES` 一个事实源：附着系数、滚阻、粘滞/二次阻力与配色
  不再散落在多个模块。
- 全系统 **零水体**：没有 `water` 表面、没有水面/积水贴图或反光槽；泥巴路的湿润感通过
  0.48+ 粗糙度的软高光表达，不出现镜面“水沟”。
- 路面中心线严格沿用 `RailLayout.js` 的 centripetal Catmull-Rom 参数化，护栏继续按
  `局部半宽 + 3.0m` 净空布置，混铺改造不影响护栏净空验收。

## 2. 公开契约

### `src/world/RoadSurfaces.js`（纯数据 + 纯函数，无 THREE / DOM 依赖）

| 导出 | 说明 |
| --- | --- |
| `ROAD_SURFACE_IDS` | `['asphalt', 'gravel', 'mud']`（同时是 ribbon 顶点权重与着色器的通道顺序） |
| `ROAD_SURFACE_INDEX` | `{ asphalt: 0, gravel: 1, mud: 2 }` |
| `DEFAULT_SURFACE_BLEND` | `2.8` m：材质过渡带总宽（边界两侧各 1.4m） |
| `ROAD_SURFACES` | 三材质元数据：`type/label/short/themeClass/description/color/accent/dust` + 物理与渲染建议参数 |
| `normalizeSurfaceType(v)` | 合法返回类型名，否则 `null` |
| `fallbackSurfaceSequence(style)` / `fallbackSurfaceFor(track, i)` | 主题缺省混铺序列（alpine / redwood / dune / default） |
| `surfaceBands(track)` | 把 `sections[].from/to` 换算成按弧长排序的连续带 `{ surface, s0, s1, from, to }`，覆盖 `[0, routeLength]`，无洞、无重叠、相邻同材质合并 |
| `resolveRoadSurface(track, s)` | 按路线弧长 `s` 返回 `'asphalt' | 'gravel' | 'mud'`；越界夹取，非法输入回退主题首选 |
| `surfaceWeightsAtS(track, s, blendWidth)` | 三材质平滑权重 `{ asphalt, gravel, mud }`，和恒为 1，边界处 50/50 |
| `sectionWidthAtS(track, s)` | 弧长 `s` 所在 section 的宽度（m） |
| `roadSurfaceAtXZ(track, x, z)` | 调 `track.locateRoute(x,z)`；路面半宽内返回 `{ ...ROAD_SURFACES[type], type, s, distance }`，路外/非法返回 `null` |

`sections[].from/to` 是 `track.segs` 的路段索引（`to` 不含）。`surfaceBands` 用
`segs[from].s0` 与 `segs[to].s0`（末段用 `routeLength`）换算弧长；遇到 sections 乱序、重叠、
中间空洞或缺少 `surface` 时自动排序/裁剪/补洞/按主题回退。

### `src/world/TrackSpec.js` 门面外的接线（已完成）

- `src/world/tracks/trackFactory.js` 透传 `surface`（非法值兜底 `asphalt`）。
- 三条赛道 `sections` 已声明 `surface`；`Terrain.sampleSurface` 先判 `PATCHES`，再调
  `roadSurfaceAtXZ(this.track, x, z)`，最后回退路外地形。
- `src/core/Config.js` 的 `SURFACES` 已接入 `asphalt / gravel / mud` 三项（见下表）。
- `src/main.js` 仍只需 `createRoadRibbon(ROUTE, undefined, { heightFn })`，内部默认使用
  `TrackSpec.ACTIVE_TRACK` 计算材质带。

## 3. 物理参数与手感

| 表面 | `mu`（峰值附着） | `rolling`（滚阻系数） | `viscous`（N/(m/s)） | `quadratic`（N/(m/s)²） | 手感 |
| --- | ---: | ---: | ---: | ---: | --- |
| `asphalt` 沥青公路 | 1.24 | 0.012 | 0 | 0 | 抓地最高、几乎无额外阻力，公路赛全油门 |
| `gravel` 沙石路 | 0.82 | 0.032 | 18 | 0.30 | 中等附着，车尾更容易滑，带轻微持续拖拽 |
| `mud` 泥巴路 | 0.46 | 0.060 | 110 | 1.60 | 低附着、强粘滞/二次阻力，需要顺着车辙稳油 |

与 `Vehicle.js` 的对应关系（由父级接线后生效）：

- 峰值纵/侧向力：`maxLong = mu * spring`，`fx ≈ mu * spring * pacejka(...)`；
- 表面阻力：每步取四轮中最强候选，整车施加一次
  `drag = min(9000, viscous * speed + quadratic * speed²)`；
- `rolling` 为无量纲滚动阻力系数，供后续物理扩展（当前 `Vehicle.js` 未直接读取）。
- 阈值约束：`asphalt.mu=1.24` 略高于干土 `dry=1.20` 且低于已知会掀翻车身的 1.5；
  `mud` 阻力按 30 m/s 估算约 4740 N（约 0.2–0.3g），不会变成撞墙式急停。

> 修改 `ROAD_SURFACES` 的物理值后，请同步 `src/core/Config.js` 的 `SURFACES`（两处当前一致）。

## 4. 三条赛道的主题混铺

由 `surfaceBands(track)` 实际计算（`s` 为路线弧长，单位 m）：

| 赛道 | 主题 | 材质分带（弧长） |
| --- | --- | --- |
| `apex-grand`（2648.5m，8 段） | alpine 公路赛 | 沥青 0–333（赤焰大直道）→ 沙石 333–760（云顶连续弯）→ 沥青 760–1407（东岸回旋线 + 蝶形腰部）→ 沙石 1407–1714（回声技术段）→ **泥巴 1714–2117（岩壁爬坡）** → 沙石 2117–2531（西岭高台）→ 沥青 2531–2648（归航冲刺） |
| `redwood-rally`（2666.1m，7 段） | redwood 拉力 | 沥青 0–452（红杉上层）→ 沙石 452–893（东侧纵切）→ **泥巴 893–1731（雨林回环 + 倒木技术段）** → 沙石 1731–2020（西坡发夹）→ 泥巴 2020–2565（红杉下层）→ 沥青 2565–2666（营地冲刺） |
| `dune-canyon`（2870.4m，7 段） | dune 峡谷 | 沥青 0–1398（沙海大直道 + 赤岩高速段 + 赤壁长弯）→ 沙石 1398–1837（沙丘翻越）→ **泥巴 1837–2204（风蚀峡谷）** → 沙石 2204–2570（涡心爬坡）→ 沥青 2570–2870（涡心冲刺） |

三条赛道都包含沥青/沙石/泥巴三种路面，段数与顺序组合互不相同：
`4-3-1 / 2-2-3 / 4-2-1`（沥青/沙石/泥巴段数）。

缺省回退序列（若某天 sections 丢失 `surface` 字段）：

- `alpine`: 沥青 ×3 → 沙石 → 泥巴 → 沙石 → 沥青 ×2
- `redwood`: 沙石 ×2 → 泥巴 ×2 → 沙石 → 泥巴 → 沙石
- `dune`: 沥青 ×3 → 沙石 ×2 → 沥青 → 沙石；未知主题按 沥青→沙石→泥巴 循环

## 5. 三套程序化建模（`TerrainMaterial.js`）

贴图规格统一为 **1024×1024**：`albedo`（sRGB）+ `normal`（线性）+ `rough`（线性，G 通道）。
U = 横向全宽（`ClampToEdge`），V = 沿路 8m 周期（`RepeatWrapping`，所有笔触/高度场均按 V 回绕）；
不再生成旧的 4096×2048 单一路面贴图。U 向布局与 ribbon 横剖面对齐：
路肩 0–0.085 / 0.915–1（几何外脊 0.035 / 0.965）、车辙 0.30 / 0.70、路拱中心 0.50。

| 表面 | 建模要点 |
| --- | --- |
| **沥青** `makeAsphaltTextures` | 冷炭灰骨料基底（多级格点噪声 + 逐像素白噪 + 露头石英亮粒/深色沥青团）；外侧胶屑压暗、内芯抛光的双车辙；4m 周期中心虚线（2.3m 实/1.7m 空，边缘磨损）；两侧实线边线（掉漆）；红白相间路肩（8 块/周期，外脊受光、块缝压暗、露混凝土掉漆、内侧 AO）；发丝裂缝 + 沥青灌缝；粗糙度 0.58 左右（轮迹内更低）产生掠射天光，法线强度 2.0。 |
| **沙石** `makeGravelTextures` | 暖沙褐土基（车辙压实提亮、外缘松散压暗）；**三档粒径、共 3310 颗碎石**（2600 小砾 + 620 中石 + 90 大石，大石偏外缘、车辙内少大石）：每颗写入高度场（法线真实起伏）并绘制“底部落影 + 石身 + 顶部受光高光”，8 色暖灰/赭石/板岩调色板逐颗抖动；粗糙度 0.78–1.0 最高；法线强度 2.6。 |
| **泥巴** `makeMudTextures` | 深褐湿泥基底 + 湿斑干燥梯度；**双深车辙槽**（高度 −1.05/−0.30、颜色压暗）+ 车辙两侧被挤出的**泥垄**（+0.62 高度、提亮）+ 横向胎纹肋；沿 V 拉长的粘滞泥流纹（u 高频/v 低频）；520 个带落影与湿高光的泥块（集中在泥垄/外缘）；粗糙度 0.48–0.97（车辙内仅比周围略滑，避免镜面水沟），法线强度 2.4。无任何积水或水体图案。 |

共用的世界空间细节（片元着色器）：

- **三材质混合**：ribbon 每行写入 `aSurfaceW (vec3)` 顶点权重；片元着色器用
  `uSurfA/uSurfG/uSurfM`（albedo）、`uSurfAN/uSurfGN/uSurfMN`（normal）、
  `uSurfAR/uSurfGR/uSurfMR`（roughness）按权重混合，切线空间法线加权后再归一。
- **大尺度磨损/湿度**：`uMacro`（地表细节贴图）按世界坐标 0.031 / 0.097 两档调制明暗，
  低频 `rWet` 微降粗糙度与亮度，打破 8m 周期重复。
- **微细骨料**：`uMicroA/uMicroN`（512² 共享微颗粒）以 0.58m / 0.23m 两档世界周期叠加，
  强度 `microK = dot(sw, (0.34, 0.95, 0.55))`：沙石最粗、泥巴中等、沥青细腻；mip 远处自动中性。
- **顶点色微调**：`roadVertexColor` 只读取 `mud` / `gravel` 贴花：靠近泥潭略压暗偏湿、靠近碎石带略提亮偏尘；
  已删除旧 `water` 分支，未知/水体类型一律忽略。

材质为单个 `MeshStandardMaterial` 经 `onBeforeCompile` 注入（`customProgramCacheKey =
'road-surface-tri-blend-v1'`），一次 draw call 渲染整条混铺路面。

## 6. 几何与护栏同源

- 中心线：`new THREE.CatmullRomCurve3(vecs, false, 'centripetal', 0.5)` +
  `curve.arcLengthDivisions = 2400`，按 `getPointAt(t)` / `getTangentAt(t)` 等弧长采样，
  与 `RailLayout.js` 完全一致；`tests/road_surfaces.test.mjs` 实测中心线漂移 ≤ 0.018mm。
- 横剖面 `crossKeys` 保持原安全高度：边缘 +0.010、路肩外脊 +0.085（u=0.035/0.965）、
  路肩内缘 +0.020、车辙 +0.006、路拱中心 +0.020；`yOffset` 默认 0.006，低于贴花层
  （泥 +0.026 / 碎石 +0.03），并沿用 `polygonOffset(-2,-2)`。
- 横向细分列距 ≤ ~1.2m；边缘横向位置钳制在 `±(HALF-0.5)`，与地形网格同界。
- 顶点属性 `aSurfaceW` 每行由 `surfaceWeightsAtS(track, sAtRow, 2.8)` 生成，`sAtRow`
  优先取 `track.locateRoute(中心点).s`（与车轮 `sampleSurface` 同一投影），否则按
  `t * routeLength` 比例；相邻行权重最大变化 0.321（0.9m 采样步长），无硬切。
- 护栏不受影响：`RailLayout.js` 继续用同一条曲线 + `hw + 3.0m` 净空。

## 7. 验收与实测结果

### 7.1 单元/几何验收：`node tests/road_surfaces.test.mjs`

**132 / 132 通过**，覆盖：

- 元数据完整性与物理梯度：`mu` 1.24 > 0.82 > 0.46；`rolling` 0.012 < 0.032 < 0.060；
  `mud.viscous/quadratic` 显著高于 `gravel`；`asphalt` 阻力为 0；非法/`water` 类型被拒绝。
- 三条真实赛道：全部 section 含合法 `surface`、三类路面均被使用、主题组合互不相同；
  `surfaceBands` 精确覆盖 `[0, routeLength]`、无洞无重叠、升序、同材质合并、
  `from/to` 有效；section 中点/交界/`s=0`/`s=routeLength`/越界/NaN 解析正确。
- `surfaceWeightsAtS`：301 个采样点非负且和恒为 1；带内纯材质=1；每个边界 50/50；
  `±blend/2` 两侧归零且过渡带内单调；`blendWidth=0` 退化为硬切。
- 合成边界场景：缺省 `surface` 按主题回退且多材质；`water/lava` 回退且绝不返回 `water`；
  sections 空洞自动补洞、重叠裁剪、乱序排序、相邻同材质合并；空/非法 track 安全返回。
- `roadSurfaceAtXZ`：三赛道每个材质带 3 个采样点中心均返回对应材质与完整元数据
  （`s` 误差 < 0.5m、`distance` < 0.05m）；路内（半宽 −0.25m）18–21 点/赛道全部命中；
  路外 4m 全部 `null`；极远/NaN/Infinity 返回 `null`。
- 源码静态验收：两个公共导出保留；三套生成器独立且均产出 albedo/normal/rough；
  贴图尺寸 ≤1024²；`aSurfaceW` + `uSurfA/G/M` × albedo/normal/rough 混合；
  中心线参数与 `RailLayout` 同源；横剖面抬升不变；模块零 `water` 引用；
  Node 顶层 import 不访问 `document`。
- ribbon 几何：三赛道行数 = 同源曲线采样数 N+1（apex 2990 行×25 列，step 0.9m）；
  中心线对参考曲线最大漂移 0.013–0.018mm；路拱/路肩 y 误差 ≤ 0.01mm；`aSurfaceW`
  逐行归一（误差 ≤ 3e-8）、行内一致、三材质纯权重均出现；apex 含 19 个混合行、
  相邻行最大 Δ=0.321；顶点全部钳制在地形边界内；自定义 `width=7` 生效（最大横向 7.000m）。

### 7.2 浏览器实测（Vite dev :5191 + Edge headless + playwright-core）

探针：`.collab/road_probe.mjs`（依次载入 `?track=apex-grand / redwood-rally / dune-canyon`，
点击开始后接管 `chase.update` 镜头，按 ribbon 实际 `aSurfaceW` 过渡行定位拍照）。

| 赛道 | 就绪耗时（整个应用） | 识别到的材质过渡（行号） | 控制台错误 |
| --- | ---: | --- | ---: |
| apex-grand | 7.7s | asphalt→gravel 372 / gravel→asphalt 855 / asphalt→gravel 1590 / gravel→mud 1937 / mud→gravel 2393 / gravel→asphalt 2859 | 0 |
| redwood-rally | 5.2s | asphalt→gravel 503 / gravel→mud 1004 / mud→gravel 1946 / gravel→mud 2276 / mud→asphalt 2883 | 0 |
| dune-canyon | 5.1s | asphalt→gravel 1565 / gravel→mud 2057 / mud→gravel 2475 / gravel→asphalt 2890 | 0 |

三材质着色器全部一次编译通过，无 WebGL/JS 报错；过渡位置与 `surfaceBands` 的 6/5/4 处一致。
首轮目检发现泥巴车辙高光过亮（易被看成水沟）后，已将泥巴粗糙度下限提高到 0.48、
`rWet` 对泥巴粗糙度削减降到 0.08，保留软湿高光并彻底消除镜面水感。

过程截图（已清理，仅作留档说明）：

- `*-overview.png`：三赛道中高位视角，展示材质分带与拼接；
- `*-boundary-*.png`：材质过渡特写（如 `apex-grand-boundary-gravel-to-mud.png`）；
- `*-surface-asphalt.png / *-surface-gravel.png / *-surface-mud.png`：三材质近景。

## 8. 已知事项 / 跨模块建议

- **`Terrain.js::_buildRumbleStrips()` 冲突（不在本任务所有权内，已上报父级）**：
  该方法仍按旧折线固定 `±10.4m` 偏置铺设红白缘石，而当前各段路面半宽 8.3–11.0m，
  在 dune 宽段会压进路面，且与沥青 ribbon 贴图内已建模的红白路肩重复、给沙石/泥巴段
  加上不合适的赛道缘石。建议移除该调用（或改为按 ribbon 半宽 + 净空、仅沥青段布置）。
  证据：`.collab/road-shots/dune-canyon-surface-gravel.png` 左下红白块、
  `dune-canyon-surface-mud.png`、`apex-grand-overview.png`。
- 浏览器探针仅验证渲染/编译/材质定位，未做帧率基准；三套 1024² 贴图 + 单 draw call
  与原 4096×2048 单贴图方案显存占用相当（约 50MB 含 mip），整应用就绪时间 5.1–7.7s。
- 修改物理数值时保持 `RoadSurfaces.ROAD_SURFACES` 与 `Config.SURFACES` 同步；
  `tests/road_surfaces.test.mjs` 会守住三表面梯度与范围。
