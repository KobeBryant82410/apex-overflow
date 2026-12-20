# 无尽模式渲染质感审计与优化（2026-12-19）

> **后续更新（2026-12-20 最终复跑）**：第 3 节记录的是首轮 `EndlessArtKit` 低面数塔楼（252 / 332 / 162 面）的历史实测，保留作迭代记录。其后已由 `HighPolyCityTowerKit.js` 原生高模塔楼替换：8 个原型（`tall / mid / low / terraces / cantilever / slab / twin / spire`），`far` 档实测 132,090–160,982 面，`near` 档 339,270–428,150 面，双材质组且归一化范围不变；当前专项测试为 `tests/high_poly_city_tower_visual.test.mjs` **59/59**。相应地，五图全场景三角面与能耗已变化，最新全图审计以 `.collab/root_qa/poly-audit/report.json` 为准（第 10 轮最终：apex **42,322,472** / redwood **22,319,904** / dune **30,079,029** / endless **30,174,314** / neon **117,208,090** 三角面，`errors=[]`；性能风险见第 6 节）。

> 范围：`src/world/EndlessArtKit.js`（新增）与 `src/world/EndlessScenery.js` 的四章景观几何/材质/贴图/实例化。
> 不涉及：`EndlessDirector` 权重与转场、`CloudHdri` 天空淡化、路面路况 shader、赛道元件落点算法、物理碰撞。
> 验收方式：同一台机器（Edge headless + ANGLE D3D11，RTX 4060 Laptop，1440×900，`vite preview`）在相同进度点跑同一探针对比 before/after，并用无 HUD 截图目视复核。

## 1. 基线问题诊断

历史基线截图（原存 `.collab/render_quality/shots/before-endless-*.png`，未随第 10 轮清理保留）暴露的问题与根因：

| 章节 | 基线画面问题 | 根因 |
| --- | --- | --- |
| 雪线 alpine | 雪松像 6 个基础圆锥叠放；岩石是单块 Dodecahedron + 独立椭球“雪盖”，像两件物体硬拼 | `makeAlpinePineGeometry`/旧漂砾批全部是 primitive 拼装；`flatShading` + 纯色顶点无贴图 |
| 赤杉 redwood | 树干是粗圆柱“柱子”，树冠是稀疏绿色圆锥，林道没有巨杉体量 | `makeRedwoodGeometry` 仅 2 圆柱 + 3 圆锥；蕨是 Icosahedron + 3 圆锥；雾是圆斑 sprite |
| 赤漠 desert | 台地是叠放 7 边圆柱“叠饼”；跨路石拱是规则 Torus 半圆；仙人掌/灌木像多面体块 | `makeSandstoneGeometry`（4 圆柱）、`TorusGeometry`、`makeCactusGeometry`、`makeShrubGeometry` 均为占位模型 |
| 都会 city | 大片近景楼是纯黑板；远景楼是仅零星亮窗的灰白盒；立面/屋顶材质疑似错位 | `BoxGeometry` 自带 6 个材质组，旧代码只传 `[facadeMat, roofMat, facadeMat]` 3 个材质，`materialIndex 3/4/5` 无材质被跳过；立面贴图仅 256×512、窗格 6–8 列，亮窗稀疏；街灯只有灯本体、没有地面光池 |

## 2. 实现方案

### 2.1 `src/world/EndlessArtKit.js`（新增，约 1,800 行，Node 可导入）

1. **共享程序化 PBR 贴图**（`CanvasTexture`，模块级 `_textureCache` 缓存，`disposeArtCache()` 统一释放）
   - `getBarkDetailTextures()`：256×512 纵向沟壑 + 横向皮孔 → albedo / normal / roughness；
   - `getRockDetailTextures()`：256² 分形微裂纹 + 颗粒 + 裂隙脉 → normal / roughness；
   - `getSandDetailTextures()`：256² 域扭曲风成沙纹 + 细粒 → normal / roughness；
   - `getCityFacadeTextures(key, opts)`：512×1024 三通道（albedo / emissive / roughness），按列/行绘制窗框、中梃、楼板线、混凝土肋、未亮玻璃的天空反射渐变、百叶/隔断、亮窗芯、整层暗带和竖向主题灯带；tall/mid/low 三套配色各自缓存；
   - `getLightPoolTexture()`：径向光池；`getAtmosphericMistTexture()`：分形噪声 + 水平拉伸雾片（替换圆斑）。
2. **高细节枝叶与体量几何**（顶部不访问 `document`，全部 `position/normal/uv/color` 有限，单元测试覆盖）
   - 雪线主树：`EndlessScenery` 在浏览器就绪时直接调用 `EzTreeKit.createEzTreeInstancedBatches(..., 'snowPine', ...)`，用 MIT 许可的 `@dgreenheck/ez-tree@1.1.0` `Pine Medium` 预设生成粗干、分叉侧枝、细枝和叶簇卡片（双变体、枝干 + 叶片共 4 个实例批；实测枝干 4,900 三角面、叶片批另计，树皮/叶图集 PBR 与风摆随包离线运行）。`makeAlpineConiferGeometry(seed, variant)`（2,184 / 2,136 面）保留为离线或加载失败回退；`makeAlpineRockGeometry(seed, snow)`（侵蚀细分岩块 + 朝上雪帽/侧霜/暗岩底，180 面）、`makeAlpinePeakGeometry(seed)`（多尖脊雪峰，911 面）继续使用；
   - 赤杉主树：同样优先调用 `EzTreeKit.createEzTreeInstancedBatches(..., 'redwood', ...)`，以 `Pine Large` 预设调成长干、宽轮生枝与针叶簇（实测 40.99m 巨树枝干 6,040 三角面，叶片批另计）；`makeRedwoodTreeGeometry(variant, seed)`（3,452 / 3,360 面：板根树干 12 径向 × 22 截面 + 8 层、每层 5–8 根主枝 + 2–3 片下垂羽状枝叶 + 枝梢束）作为离线回退；`makeRedwoodFernGeometry(seed)`（15 片放射拱形羽状叶 + 中心芽，500 面）、`makeMossRockGeometry(seed)`（苔石 180 面）仍为原创几何；
   - 赤漠：`makeDesertMesaGeometry(seed)`（15 层剖面、5 瓣不规则轮廓、偏心/起伏、坡积裙、平顶，754 面，水平层理 + 沙漠漆竖纹顶点色）、`makeDesertArchGeometry(seed, span, rise)`（30 段不规则悬链脊线 + 椭圆截面扫掠 + 岩脚外扩 + 风蚀起伏，720 面）、`makeDesertCactusGeometry(seed, variant)`（8 棱 + 2/3 根弯臂 + 顶花，1,032/1,302 面）、`makeDesertShrubGeometry(seed)`（13 根放射弯枝 + 26 根分叉，1,118 面）、`makeWindDuneGeometry(seed)`（切半球 + 下风滑落面 + 顶部受光色，552 面）；
   - 都会：`makeCityTowerGeometry(profile)` 生成三套真实多体量退台塔楼——`tall` 252 面（裙楼 + 主塔 + 两级退台 + 塔冠 + 四角翼墙 + 错层阳台 + 女儿墙/檐口）、`mid` 332 面（宽裙楼 + 三段主塔 + 退台 + 竖向翼墙 + 阳台板）、`low` 162 面（宽裙楼 + 两级退台 + 露台栏板 + 连续遮阳挑檐 + 侧翼）；三套均严格归一化到 `y=[0,1]`、`x/z∈[-0.5,0.5]`，只有两个材质组（`0=立面`、`1=屋顶/檐口`），保留 `makeCityBuildingGeometry()` 兼容入口默认返回 `tall`。`makeCityTrimGeometry()` 提供屋顶机房/机组/霓虹收边，`makeGroundGlowGeometry()` 提供水平灯斑面片。
3. **Node 安全降级**：无 `document` 时所有贴图工厂返回 `{ map:null, emissiveMap:null, roughnessMap:null }` 或 `null`，不抛错；`disposeArtCache()` 为空操作。

### 2.2 `src/world/EndlessScenery.js` 接入

- **雪线**：主树优先接入 EZ-Tree `snowPine` 双变体实例批（枝干 + 叶片各 2 批，`alphaTest 0.3` + `alphaToCoverage` 实体材质，风摆 + 自定义叶片深度材质）；树冠 footprint 按真实冠幅放大到 `0.32·h`（离线回退 `0.20·h`），避免枝条压路。原 2 变体扫掠雪松仅在 EZ-Tree 未就绪时启用；漂砾为单几何烘焙雪帽，冰蚀尖峰为多脊雪峰；顶点色 tint 保留色差。
- **赤杉**：主树与 16 棵哨兵巨杉优先接入 EZ-Tree `redwood` 双变体实例批（真实长干 + 轮生枝 + 针叶簇）；为补足雨林密度，主林尝试数提升至 `sectorCount(560)`，最终 110 株巨杉 / 220 个 EZ-Tree 实例（枝干 + 叶片），蕨丛同步加密至 660 尝试数；树冠 footprint 按 `0.255·h`（哨兵 `0.27·h`）、冠幅 `0.94–1.12·h` 放大并继续交给 `PlacementGuard` 净距校验；原扫掠红杉仅在离线/加载失败时启用。蕨丛/苔石/噪声低雾保留原创几何与贴图。
- **赤漠**：台地替换为 15 层剖面砂岩（`rockDetail` normal/roughness + 顶点色 + 浅暖 tint）；跨路石拱彻底移除 `TorusGeometry` 与圆柱支脚，改为每座独立 `makeDesertArchGeometry`：`span = hw + 8.6~9.5`、`rise = max(16.4, 1.05·span, roadY - baseY + 14.4)`，保证拱脚落在路肩外 ≥4.9m、拱顶内缘对路面净空 ≥12m；仙人掌两变体分批 + tint；枯灌木、风成沙丘替换为新几何（沙丘加 `sandDetail` normal/roughness）。**顺带修正沙丘净空**：旧椭球在 y≈0 处接近最大半径，按新几何 `y≈0` 半径 ~1.08·rx 反算 `lat = hw + 3.0 + rx·1.12 + r()*9`，保证路肩外至少 3m，不再压到最外侧车道。
- **都会**：
  - 立面贴图切换为 `getCityFacadeTextures`（512×1024、8/7/6 列 × 26/17/10 行、litRatio 0.64/0.60/0.52，三套主题色 + 竖向灯带）；材质 `map + emissiveMap + roughnessMap`，`emissiveIntensity 2.35`、`roughness 1.0×roughnessMap`、`metalness 0.50`、`envMapIntensity 1.12`；
  - 三类楼群分别调用 `makeCityTowerGeometry('tall' | 'mid' | 'low')`，材质槽保持 `[facadeMat, roofMat]`；窗格 UV 以绝对高度映射，裙楼、主塔、退台、塔冠各取贴图不同楼层区间而不拉伸；
  - 屋顶机房/空调机组改按各 profile 的真实塔冠宽度与深度（`crownW/crownD`）布置，霓虹收边沿 `roofY` 塔冠和 `terraces` 退台腰线定位，不再绕旧整盒悬浮；继续保留深蓝金属屋顶构件、按主题色分组霓虹实例批、航空障碍灯/天线、门架/广告牌；
  - 街灯保留灯杆/灯泡，新增地面光斑 InstancedMesh：`getLightPoolTexture` + `AdditiveBlending` + `depthWrite:false` + `polygonOffset`，按灯头位置（局部 `x=-1.78`）投影到地面，`renderOrder=2`；保留门架/广告牌/航空灯逻辑；
  - 远景天际线（`src/render/SkyMountains.js`）：`buildCityLayer` 由纯方盒升级为「裙楼 + 主塔 + 退台 + 塔冠」四段合并轮廓，逐面烘焙明暗并用实例色叠加大气透视；窗带改为贴合三级体量的合并几何，每层仍仅 2 个 `InstancedMesh`，消除都会远景一排平板灰盒；
  - `dispose()` 增加 `roughnessMap` 释放并调用 `Art.disposeArtCache()`，避免重建后引用已销毁的缓存贴图。
- 删除 7 个已无引用的旧几何/贴图函数（`makeAlpinePineGeometry`、`makeRedwoodGeometry`、`makeRedwoodFernGeometry`、`makeCactusGeometry`、`makeSandstoneGeometry`、`makeShrubGeometry`、`makeFacadeMaps`）。

## 3. 前后对比

### 3.1 截图（均隐藏 HUD，1440×900）

历史「优化前 / 优化后」对比图与近景帧未随第 10 轮清理保留，本节保留文字结论；当前有效实拍以第 10 轮最终构建为准（`docs/screenshots/` 与 `.collab/root_qa/final-five-map/`、`.collab/root_qa/city_audit/final-city/`、`.collab/root_qa/city_audit/final-weather/`）：

| 章节 | 第 10 轮最终实拍 |
| --- | --- |
| 天脊 / 雪线 alpine | ![天脊高原](screenshots/classic-apex-grand.png) · ![雪峰近景](screenshots/alpine-mountain.png) |
| 赤杉 redwood | ![赤杉雨林](screenshots/classic-redwood-rally.png) |
| 赤漠 desert | ![落日峡谷](screenshots/classic-dune-canyon.png) |
| 无尽闭环 | ![无尽地平线](screenshots/endless-horizon.png) |
| 霓虹都会（夜 / 风暴） | ![霓虹都会](screenshots/neon-metropolis.png) · ![霓虹风暴](screenshots/neon-storm.png) |

目视结论：

- 雪线：主树为 EZ-Tree 实例，近景可见粗干、分叉侧枝、细枝和成簇针叶卡，不再是“六层圆锥”；漂砾雪帽与岩体合为一体；左侧冰蚀峰成为多脊尖峰。
- 赤杉：加密后林道两侧可见成排 40m 级 EZ-Tree 巨杉与路旁哨兵，真实主干、轮生侧枝与叶簇可辨；蕨类为放射羽叶，树干沟壑在近景可见。
- 赤漠：石拱由规则圆环变为带岩脚外扩与风蚀不规则截面的天然拱，两侧拱脚落在护栏外；台地有清楚的水平层理/平顶/坡积裙；仙人掌带棱与弯臂；右侧沙丘可见风纹。
- 都会：近中景三类塔楼分别具备裙楼、主塔、多级退台、塔冠、女儿墙/檐口、阳台/翼墙等真实三维层次，远景天际线也改为退台轮廓；亮窗密度与三色立面/竖向灯带保持可读；屋顶机房/机组落在塔冠范围内，霓虹收边沿退台腰线布置；街灯下保留加色地面光池。

### 3.2 渲染指标（同一探针，`renderer.info` 单次全场景渲染 + 80 帧 rAF 采样）

| 指标 | alpine 前→后 | redwood 前→后 | desert 前→后 | city 前→后 |
| --- | ---: | ---: | ---: | ---: |
| Draw calls | 262 → **265** (+3) | 221 → **224** (+3) | 275 → **273** (−2) | 298 → **304** (+6) |
| render triangles | 2,709,484 → **3,172,588** (+17.1%) | 2,484,608 → **3,214,746** (+29.4%) | 2,501,888 → **2,625,328** (+4.9%) | 2,423,058 → **2,424,344** (+0.05%) |
| scene triangles（含全部未显示层） | 1,430,916 → **1,931,054** (+500,138) | 1,309,198 → **1,809,336** (+500,138) | 1,376,796 → **1,876,934** (+500,138) | 1,294,954 → **1,795,092** (+500,138) |
| textures | 79 → **83** | 81 → **85** | 82 → **88** | 102 → **112** |
| geometries | 165 → **166** | 169 → **171** | 182 → **181** | 232 → **236** |
| avg frame (ms) | 11.55 → **7.11** | 10.02 → **6.06** | 12.04 → **6.46** | 12.28 → **7.52** |
| median / p95 (ms) | 12.1 / 18.2 → **6.1 / 12.1** | 12.1 / 12.4 → **6.1 / 6.2** | 12.1 / 18.2 → **6.1 / 6.8** | 12.1 / 18.1 → **6.1 / 12.2** |
| 探针错误 / 警告 | 0 / 0 | 0 / 0 | 0 / 0 | 0 / 0 |

首轮 `endlessScenery.stats`（实例数 / 网格数 / 材质数，保留作迭代记录；最终值以 3.3 为准）：

| 层 | 首轮优化前 | 首轮优化后 |
| --- | --- | --- |
| alpine | 140 / 4 / 4 | **104 / 4 / 3** |
| redwood | 229 / 4 / 5 | **197 / 4 / 4** |
| desert | 133 / 16 / 5 | **132 / 9 / 5**（另 4 座石拱为独立网格） |
| city | 157 / 60 / 28 | **264 / 65 / 33**（新增屋顶机房、收边灯带、地面光斑批次） |

**关于帧时间**：首轮 after 轮 avg 为 6.06–7.52ms，低于 before 的 10.02–12.28ms；但同一次 after 探针中**未改动的经典三图**也从 13.22–14.10ms 降到 8.81–11.35ms（`apex-grand` calls/tris 完全不变），说明帧时间下降主要来自 GPU 预热/频率状态，而不是纯代码收益。真正增加的代价是三角面，而 draw call 基本不变（实例化合批生效）；都会的窗格/屋顶/灯斑只增加少量 draw call。

### 3.3 枝叶与都会体量复核（最终版，1440×900）

本轮在首轮质感升级之上继续深化，替换了两套主树与都会楼体几何；赤漠、路面与粒子参数未变。

| 章节（进度） | Draw calls | render triangles | 活跃层内网格 / 实例 | 层内三角面 | 材质槽（不透明 / 透明） |
| --- | ---: | ---: | ---: | ---: | ---: |
| alpine（0.04） | 82 | 2,206,842 | 6 / 186（EZ-Tree 4 批、152 实例） | 670,121 | 6 / 0 |
| redwood（0.33） | 45 | 3,013,526 | 6 / 419（EZ-Tree 4 批、220 实例） | 1,175,080 | 6 / 0 |
| city（0.765） | 107 | 760,188 | 65 / 451 | 24,800 | 56 / 12 |
| city-avenue（0.79） | 115 | 760,326 | 65 / 451 | 24,800 | 56 / 12 |
| city→desert（0.64 过渡） | 86 | 905,194 | desert 9 / 136 + city 65 / 451 | 116,730 + 24,800 | 65 / 12 |

- **枝叶实测**：`closeup-alpine-branches` 命中 `EzTree_snowPine_Bark-0`，实例高 8.89m、宽 9.03m，枝干几何 4,900 三角面，`MeshStandardMaterial` 且 `materialTransparent=false`；`closeup-redwood-branches` 命中 `EzTree_redwood_Bark-0`，实例高 40.99m、宽 43.85m，枝干几何 6,040 三角面，同样为不透明实体材质。叶片批独立合批并带 `alphaTest 0.3`、`alphaToCoverage`、风摆和深度材质。
- **都会实测**：三套 `makeCityTowerGeometry` 分别 252 / 332 / 162 面，所有体量严格落在 `±0.5` 平面与 `y∈[0,1]`；`closeup-city-towers` 的近景实例为 252 面 `tall` 塔楼（11.4m × 93m × 10.2m），材质组 0 立面 120 索引、组 1 屋顶/檐口 636 索引，沿街可见裙楼收分、多级退台、腰线、塔冠、阳台/翼墙和屋顶设备层次。
- **性能说明**：在 RTX 4060 Laptop（Edge headless + ANGLE D3D11，1440×900）最终探针中，五组章节采样 avg 为 **6.06–8.76ms（114–165 fps，其中 4 组 ≥162 fps）**，0 error / 0 warning；`solidLayers` 在稳定区仅显示当前层（alpine / redwood / city），过渡中点 `p=0.64` 仅显示 `desert + city`，非活跃层隐藏，因此不会把闭环另一侧的都会楼群带入其他生态。16 点非淡出转场探针平均 **162.2 fps**。所有层仍为实例化合批，无新增逐树 draw call。

## 4. GitHub 调研依据（2026-12-19 UTC 通过 GitHub API 实时核对）

| 仓库 | 许可 / 星标 | 核实的文件/机制 | 本轮借鉴点 |
| --- | --- | --- | --- |
| [mrdoob/three.js](https://github.com/mrdoob/three.js) | MIT / 121,686 | `src/objects/InstancedMesh.js`、`examples/jsm/utils/BufferGeometryUtils.js`、`examples/webgl_instancing_performance.html`、`examples/webgl_materials_normalmap.html` | 高细节几何先合并为“单变体单几何”再 `InstancedMesh` 合批；`mergeGeometries`/`mergeVertices` 直接来自项目依赖的 three r180；PBR normal/roughness/emissive 贴图流程 |
| [dgreenheck/ez-tree](https://github.com/dgreenheck/ez-tree) | MIT / 1,851 | `src/lib/tree.js`、`branch.js`、`options.js`（seed + 主干/分枝层级 + 叶簇参数） | 直接依赖 `@dgreenheck/ez-tree@^1.1.0`（MIT，随包离线）；`EzTreeKit.js` 调 `Pine Medium` / `Pine Large` 预设生成雪线 `snowPine` 与赤杉 `redwood` 双变体真实枝干 + 叶片卡，并接入经典植被与无尽主树；树皮/叶片 PBR 与风摆深度材质随上游分发，许可见 `THIRD_PARTY_NOTICES.md` |
| [takram-design-engineering/three-geospatial](https://github.com/takram-design-engineering/three-geospatial) | MIT / 1,822 | 统一大气/太阳/雾/曝光参数状态 | 环境转场 Agent 的参数化环境状态（本轮渲染资产只消费章节权重，不改环境参数） |
| [playcanvas/engine](https://github.com/playcanvas/engine) | MIT / 17,534 | WebGL2/WebGPU 实例化、透明排序与材质队列 | 分层实例化 + 透明雾片/灯斑 `depthWrite:false` 的排序策略 |
| [CesiumGS/cesium](https://github.com/CesiumGS/cesium) | Apache-2.0 / 16,073 | 发光折线/材质分层 | 霓虹门架、楼顶收边灯带的 emissive/`toneMapped:false` 层次设计（未引用其代码） |
| [0beqz/realism-effects](https://github.com/0beqz/realism-effects) | MIT / 1,765 | SSGI / 运动模糊 / TRAA | 仅评估不启用：当前性能目标下继续用材质自发光 + 加色灯斑，不引入重后处理 |

> 说明：本轮没有从 GPL 仓库复制任何代码、模型、贴图或地图数据；`EndlessArtKit.js` 为原创程序化实现。外部直接依赖为 `three`（MIT）及其 `BufferGeometryUtils`，以及用于雪松/红杉主树的 `@dgreenheck/ez-tree`（MIT，含上游树皮/叶片贴图，全文保留于 `THIRD_PARTY_NOTICES.md`）。

## 5. 自动化测试与回归

- 历史首轮新增 `tests/endless_art_kit.test.mjs`：**40/40 通过**。覆盖：
  - 无 `document` 环境安全：贴图工厂返回 null 占位、`disposeArtCache()` 可重复调用；
  - 全部程序化几何（含双变体）属性有限、面数预算、顶点色范围 [0, 1.05]、归一化高度/半径；
  - 针叶树、红杉、石拱、沙丘量级断言；同种子逐顶点确定性、不同变体/种子差异、调用返回独立几何；
  - 都会塔楼：`tall/mid/low` 252 / 332 / 162 面、底面 y=0 且顶 y=1、平面严格落在 ±0.5、双材质组完整覆盖索引且三套互不相同、`makeCityBuildingGeometry()` 向后兼容；屋顶盒与水平灯斑面片形状；
  - 22 个导出 API 完整。
- 新增 `tests/ez_tree.test.mjs`：**13/13 通过**（动态加载、Node 回退、五类变体、树皮 PBR/叶片 alpha-test/风摆、主流程与验收页预加载、无尽雪线/赤杉真实接入、共享缓存销毁保护、MIT 许可保留）。
- 历史首轮全量测试：`tests/*.test.mjs` 共 20 个文件 **699/699 断言通过**（含 `endless_director` 55/55、`gameplay_acceptance` 34/34、`vehicle_*` 与 `road_surfaces` 162/162 等全部 exit 0）。
- `npm run build`：通过（`dist/assets/index-*.js` 约 3.79MB / gzip 1.33MB，懒加载 `ez-tree.es-*.js` 约 4.00MB / gzip 2.99MB；仅既有 chunk >500kB 提示）。
- 浏览器探针：`node .collab/art_details/probe.mjs` 最终复跑 `errors = []`、`warnings = []`，结果保存在 `.collab/art_details/report.json`。

## 6. 剩余风险与建议

1. **包体与显存**：EZ-Tree 由 `EzTreeKit` 动态 import，单独 chunk 约 4.00MB（gzip 2.99MB），不阻塞首屏但会增加首次进入植被场景的加载；树皮/叶片贴图与几何在模块级缓存，`EndlessScenery.dispose()` 刻意跳过 `userData.ezTreeKind` 共享资源。程序化 Canvas 贴图 4–10 张（256²–512×1024，带 mipmap）由 `Art.disposeArtCache()` 管理。
2. **低配设备**：EZ-Tree 雪线/赤杉单层约 67 万 / 117.5 万三角面（红杉场整场约 301 万）；最终探针在 RTX 4060 Laptop 上保持 114–165 fps（转场均值 162.2 fps），但当前 `quality:'low'` 只关闭阴影与降低 `density`，尚未自动切回轻量扫掠树。移动端或集显吃紧时可在 `quality:'low'` 走 `makeAlpineConiferGeometry` / `makeRedwoodTreeGeometry` 回退批。
3. **远景都会窗格**：近景多体量塔楼使用 512×1024 立面贴图，远距离 mipmap 会平均成偏暖/偏冷轮廓；本轮已把 `SkyMountains` 远景纯方盒升级为四段退台轮廓 + 三级窗带，若需更远清晰度可继续提高各向异性或增加发光边带。
4. **地面光斑**：水平面片贴在 `groundY + 0.16`，在陡坡/路缘高差大的位置可能被地形裁切或轻微悬空；仅都会层显示，不影响其它章节。
5. **石拱与沙丘净空**：石拱按当前 `routeHalfWidth` 动态反算 `span/rise`，沙丘按 `rx` 反算横向距离；若后续再改路宽/路线曲线函数，需复跑 `docs/GAMEPLAY_AUDIT.md` 的落点审计。
6. **观察到的非本模块现象**：在 `progress≈0.11` 的雪线路段，路面上可见少量贴地土色多边形（疑似地形或路面磨损 decal 从路面穿出，与 `EndlessScenery` 的岩石/树无关——本模块所有资产均按 clearance 落在路外）。建议地形/玩法 Agent 在复测时留意。
