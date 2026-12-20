# GitHub 成熟渲染技术调研与无尽环境落地

> 调研日期：2026-12-19。仓库数据通过 GitHub API 实时核对。
> 原则：只借鉴公开项目中的通用方法、渲染分层与工程结构，**不复制** GPL/不明确许可项目的代码、模型、贴图、音频或地图数据。本仓库新增的 `EndlessDirector.js`、`EndlessScenery.js`、`CloudHdri.js` 过渡逻辑及 `TerrainMaterial.js` 动态路况均为原创实现。

## 1. 结论：从“换贴图”升级为“连续环境系统”

无尽模式如果只在一圈结束时替换天空或整组模型，会出现三个问题：天空/光照与近景脱节、两套大体积模型互相穿透、同一条赛道处处都是同一种植被。参考 three.js 生态中成熟的渐进加载、大气参数化和实例化管线后，本项目采用四层方案：

1. **纯逻辑导演**：`EndlessDirector` 用四章状态和 C2 连续的 `smootherStep` 驱动权重、色板、雾、曝光、路况与 HUD 信息。
2. **非淡出空间交接**：无尽模式不做整层透明度淡出，也不调用双 HDR 交叉溶解；天空贴图在生态交错带中点直接替换，光照、雾、曝光与路况保持连续插值，详见 `docs/GITHUB_TRANSITION_RESEARCH.md`。
3. **空间分区锚定**：`EndlessScenery` 将四套近中景资产分别锚定在各自路线区间；稳定区仅显示当前单层实体，过渡窗同时显示相邻两层不透明实体，非活跃层隐藏。
4. **材质级连续路况**：`TerrainMaterial` 在既有三路面混合 shader 上增加积水、结霜、积沙、落叶、都会霓虹五组连续 uniform，无额外绘制调用、无运行时重新编译。

## 2. 参考仓库矩阵

星标与许可为 2026-12-19 GitHub API 返回值；星标会随时间变化，仅作当时热度参考。

| 项目 | 仓库与许可 | 核实星标 | 核心机制 | 本项目如何借鉴 |
| --- | --- | ---: | --- | --- |
| three.js | [mrdoob/three.js](https://github.com/mrdoob/three.js) · MIT | 121,686 | `examples/jsm/objects/Sky.js` 的 Preetham 解析天空、GPU 噪声云；`EffectComposer` 半浮点 HDR 后处理链 | 保留 HDR 线性空间合成并接回现有 `PostFX` ACES + 色彩分级；`CloudHdri.transitionTo()` 作为通用 API 保留，但无尽模式不使用双纹理淡出，只在交错带中点 `setWeather()` 不透明替换，由环境参数连续插值衔接 |
| three.js 实例化/几何工具 | [mrdoob/three.js](https://github.com/mrdoob/three.js) · MIT | 121,686 | `src/objects/InstancedMesh.js`、`examples/jsm/utils/BufferGeometryUtils.js`（`mergeGeometries` / `mergeVertices`）、`examples/webgl_instancing_performance.html`、`examples/webgl_materials_normalmap.html` | 质感升级的核心工程依据：把多段扫掠枝簇/岩石/楼体合并成“单变体单几何”，再用 `InstancedMesh` 合批；PBR 细节走 `normalMap`/`roughnessMap`/`emissiveMap`。`EndlessArtKit.js` 直接 `import` 同版本 three 的 `BufferGeometryUtils`，未拷贝 three 源码 |
| EZ-Tree | [dgreenheck/ez-tree](https://github.com/dgreenheck/ez-tree) · MIT | 1,851 | `src/lib/tree.js` / `branch.js` / `options.js`：以 seed + 主干参数 + 分层分枝/花簇驱动的程序化树生成，输出可合并几何 | 直接依赖 `@dgreenheck/ez-tree@^1.1.0`（MIT，离线）；经典植被与无尽雪线/赤杉主树都经 `EzTreeKit.js` 使用其 `Pine Medium` / `Pine Large` 预设生成真实分叉枝干、细枝与叶簇卡，并合批为 InstancedMesh；`EndlessArtKit` 的扫掠树/蕨类保留为离线回退 |
| three-geospatial | [takram-design-engineering/three-geospatial](https://github.com/takram-design-engineering/three-geospatial) · MIT | 1,822 | 将大气散射、太阳、雾、曝光统一为可参数化状态；体积云与物理大气分层 | 不移植其 WebGPU/地理引擎，只借鉴“环境参数统一状态”的架构：每章集中定义 `weather/background/sky/atmosphere/road/ui`，过渡时统一插值 |
| Cesium | [CesiumGS/cesium](https://github.com/CesiumGS/cesium) · Apache-2.0 | 16,073 | `PolylineGlowMaterialProperty` 的发光宽度、尾迹衰减与材质分层 | 霓虹门架、路灯、都会路面灯带采用自写 emissive + roughness 衰减实现，不引用 Cesium 代码 |
| playcanvas/engine | [playcanvas/engine](https://github.com/playcanvas/engine) · MIT | 17,534 | WebGL2/WebGPU 的实例化、材质排序、透明队列与后处理工程化 | 借鉴实例化 + 明确层顺序的思路：四层各自合批，实体保持深度写入，透明雾片单独排序 |
| realism-effects | [0beqz/realism-effects](https://github.com/0beqz/realism-effects) · MIT | 1,765 | SSGI、运动模糊、TRAA 的 Three.js 后处理组合 | 本轮仅评估，不纳入默认管线，避免在无 GPU 性能预算数据时牺牲帧率 |
| VDrift | [VDrift/vdrift](https://github.com/VDrift/vdrift) · GPL-3.0 | 425 | 模拟赛车的路面附着、滚阻、湿滑与车辆参数分层 | 仅调研“路况状态 → 物理抓地/视觉反馈”的工作流；未复制任何源码或素材。本仓库 `road.grip` 只作为主循环的连续倍率，五种视觉路况为原创 shader 实现 |
| Stunt Rally | [stuntrally/stuntrally](https://github.com/stuntrally/stuntrally) · GPL-3.0 | 652 | 拉力赛段按柏油/砂石/泥地分段，以及环境随赛段主题变化的组织方式 | 与既有 `RoadSurfaces` 三材质分段体系结合，扩展为四象章节 + 连续路况 uniform；未使用其 GPL 资源 |
| SuperTuxKart | [supertuxkart/stk-code](https://github.com/supertuxkart/stk-code) · GPL（GitHub 自动识别为 NOASSERTION） | 5,538 | 街机赛车对路线、环境与画面可读性的工作流 | 仅作为“环境主题必须服务驾驶可读性”的案例，不复制代码/模型/贴图 |

补充：项目现有 `sky/*.hdr` 为仓库已有 HDR 天空素材；本支线没有从 GPL 仓库抓取或转存任何几何、贴图或 shader 文件。

## 3. 本仓库新增实现

### 3.1 `src/render/EndlessDirector.js`

- 四章固定顺序：`雪线晨曦 (alpine-dawn)` → `赤杉雾径 (redwood-mist)` → `赤漠落日 (desert-sunset)` → `霓虹都会 (neon-metropolis)`。
- 两种运行模式：
  - 时间模式：默认 `chapterDuration = 54s`、`transitionDuration = 11s`。
  - 路线模式（无尽地平线使用）：按闭环进度 `0..1` 驱动，分界为 `[0.16, 0.50, 0.64, 0.89]`，默认半过渡宽 `zoneFade = 0.032`（主流程传 `0.028`）。
- 每帧输出：
  - `weights.{alpine,redwood,desert,city}`：归一化分层权重；
  - `profile`：当前混合后的天气/背景/天空/大气/UI 色板；
  - `roadCondition`：`wet/frost/sand/neon/leaf/roughness/grip/neonColor`；
  - `chapterIndex/nextIndex/phase/blend/cycleProgress/currentLap` 等 HUD 与调试字段。
- 首尾均归属雪线，跨过终点线时权重不跳变；空间模式在 `0.72 → 0.22` 回卷时累计 `cycle`。
- `weather/background/sky` 在过渡中点切换，`weights`、`roadCondition`、大气色在全程连续插值；天空层不再做 7.5s HDR 交叉淡化，而是于交错带中点直接 `setWeather()`，由连续光照/雾/曝光参数接住视觉变化。
- 新增 `solidLayers / transitionStyle / spatialStreaming`：路线稳定区输出单层、边界带输出相邻两层，时间模式仅输出主导层（`opaque-switch`），供 `EndlessScenery` 精确显隐实体。
- `redwood-mist` 的基础天气选用 `overcast`、HDR 天空选用 `fog`：Environment 的 `fog` 天气预设雾密度高达 0.011，会把 30m 内的巨杉都洗成白色；林道能见度改由 `EndlessScenery` 的低雾片和巡游雾粒补足，保证高速驾驶可读性。

### 3.2 `src/render/CloudHdri.js`

- `transitionTo(id, duration)` 作为通用 API 保留（供非无尽场景可选使用）：
  - 在片元着色器内同时采样 `tSky` 与 `tSkyB`，用 `uSkyBlend` 在线性 HDR 域交叉淡化；
  - 独立旋转、太阳方向、光晕颜色、天顶调色、夜景冷蓝 grade 与 HDR 强度同步插值；
  - 过渡结束调用 `applySceneEnvironment(done)` 并回到零额外采样的单纹理路径。
- 叠加穹顶改为不透明输出（`alpha = 1`），半径提升至 2400m，确保覆盖 3D 远山且不会在双层淡化的中途露出 `scene.background`。
- 保留 `setWeather(id)` 的即时切换语义；**无尽模式主流程与验收页只调用 `setWeather()`**，最终 16 点转场探针中 `skyBlend = 0`、`hasSkyB = 0`，无 HDR 残留交叉淡化。

### 3.3 `src/world/EndlessScenery.js`

每层使用 `InstancedMesh` 合批、确定性 PRNG 布局、独立材质集合与相机跟随 GPU 粒子；不修改 Rapier 碰撞。**2026-12-19 渲染质感专项**已把四章旧占位几何替换为 `EndlessArtKit.js` 的高细节程序化资产，并将雪线/赤杉主树升级为 MIT 的 EZ-Tree 真实枝干 + 叶片实例、都会升级为三套多体量退台塔楼（细节见 3.5 与 `docs/RENDER_QUALITY_AUDIT.md`）。最终版实测（默认密度 1.0）如下：

| 层 | 近中景元素 | 粒子/氛围 | 层内实例数 | 网格 / 已注册材质 |
| --- | --- | --- | ---: | ---: |
| `alpine` | EZ-Tree 雪松（`snowPine` 双变体，枝干 + 叶片 4 批）、烘焙雪帽漂砾、多脊冰蚀尖峰 | 飘雪 850 | 186（EZ-Tree 152） | 6 / 2（另 4 个 EZ-Tree 材质） |
| `redwood` | EZ-Tree 巨型红杉（`redwood` 双变体，含 16 棵哨兵；已加密至 110 株主林）、羽状蕨丛、苔石、噪声低雾 sprite | 雾流 + 林间微雾 420 | 419（EZ-Tree 220） | 6 / 3（另 4 个 EZ-Tree 材质） |
| `desert` | 层理台地（15 层剖面）、天然扫掠石拱 ×4、巨人柱仙人掌（2 变体）、枯灌木、风成沙丘 | 扬尘 760 | 132 | 9 / 5 |
| `city` | tall/mid/low 三套多体量退台塔楼（裙楼/主塔/退台/塔冠/翼墙/阳台）、屋顶机房/机组、退台腰线与塔冠霓虹、航空障碍灯/天线、路灯 + 地面光斑、霓虹门架/全息门头、路侧广告牌 | 雨线 1050 | 399 | 65 / 33 |

空间锚定策略（`spatial: true`，`endless-horizon` 默认开启）：

- 各层随机布点只从自身路线区间采样；跨路拱门、霓虹门架、广告牌、路灯、楼群全部随区间收敛。
- 稳定区仅显示 `solidLayers` 当前单层；过渡段只显示相邻两章实体，非活跃层 `visible=false`，既避免整圈四套模型同时在场，也防止闭环另一侧的都会楼群穿帮。
- 实体材质注册即 `transparent=false, opacity=1, depthWrite=true`，不做整层淡出；雾片/全息牌/光池等真实透明附件保留固有透明度但不乘章节权重。粒子按 `solidLayers` 显隐且保持固定基值。
- 非无尽赛道显式传 `spatial: false` 时恢复全路线布点，兼容时间轮换演示。

### 3.5 `src/world/EndlessArtKit.js`（渲染质感专项，新）

- **程序化 PBR 贴图（Canvas → `CanvasTexture`，按需缓存）**：
  - `getBarkDetailTextures()`：纵向沟壑 + 横向皮孔 → 中性灰 albedo/roughness + 高度差分法线；
  - `getRockDetailTextures()`：分形微裂纹 + 颗粒 + 裂隙脉 → 法线/粗糙度，供雪线花岗岩、砂岩台地/石拱、苔石共用；
  - `getSandDetailTextures()`：域扭曲风成沙纹 + 细粒 → 法线/粗糙度，供风成沙丘使用；
  - `getCityFacadeTextures(key, opts)`：512×1024 三通道（albedo/emissive/roughness），按列/行生成窗框、楼板、混凝土肋、未亮玻璃反光渐变、百叶/隔断、亮窗芯与整层暗带，支持三套配色 + 竖向主题灯带；缓存按 `key` 复用；
  - `getLightPoolTexture()` 径向光池、`getAtmosphericMistTexture()` 分形噪声雾片（替代圆形软斑）；`disposeArtCache()` 随景观层销毁统一释放缓存。
- **枝叶细化与几何资产（Node 可测回退路径）**：
  - 雪线：主树接口为 `EzTreeKit.createEzTreeInstancedBatches(layer.group, 'snowPine', pineGroups)`（MIT `Pine Medium` 预设，双变体 × 枝干/叶片；粗干、分叉侧枝、细枝、成簇叶卡与树皮 PBR、风摆均来自上游包）；`makeAlpineConiferGeometry`（2,136–2,184 面：树干 + 12 层下垂枝簇 + 侧枝 + 雪线）作为离线回退；`makeAlpineRockGeometry`（侵蚀细分 + 烘焙雪帽）、`makeAlpinePeakGeometry`（多尖脊雪峰）；
  - 赤杉：主树接口为 `createEzTreeInstancedBatches(layer.group, 'redwood', treeGroups)`（`Pine Large` 预设，长干 + 轮生侧枝 + 针叶簇；加密至 110 株并含 16 棵哨兵）；`makeRedwoodTreeGeometry`（3,360–3,452 面）作为离线回退；`makeRedwoodFernGeometry`（放射拱形羽叶）、`makeMossRockGeometry`；
  - 赤漠：`makeDesertMesaGeometry`（15 层剖面 + 坡积裙/偏心 + 沙漠漆竖纹）、`makeDesertArchGeometry`（不规则悬链脊线扫掠截面 + 岩脚外扩）、`makeDesertCactusGeometry`（棱柱 + 弯曲臂 + 顶花，两变体）、`makeDesertShrubGeometry`（放射弯枝 + 分叉）、`makeWindDuneGeometry`（带滑落面的风成沙丘）；
  - 都会：`makeCityTowerGeometry(profile)` 输出三套真实多体量退台塔楼——`tall` 252 面、`mid` 332 面、`low` 162 面，全部严格归一化到 `y∈[0,1]`、`x/z∈[-0.5,0.5]`，仅 2 个材质组（立面 / 屋顶檐口）；`makeCityBuildingGeometry()` 保留兼容入口；`makeCityTrimGeometry()` 屋顶机房/机组/霓虹收边、`makeGroundGlowGeometry()` 水平灯斑面片。
  - 远景天际线：`SkyMountains.buildCityLayer()` 将原纯方盒背景升级为「裙楼 + 主塔 + 退台 + 塔冠」四段合并轮廓与三级窗带几何，逐面烘焙明暗并用实例色叠加大气透视；每层仍是 2 个 `InstancedMesh`（楼体 + 窗带），不增加远景 draw call。
- **材质与灯光语汇**：EZ-Tree 枝干/叶片为不透明 `MeshStandardMaterial`（叶片 `alphaTest 0.3` + `alphaToCoverage`，阴影用透明叶片深度材质）；本地回退针叶树/红杉/蕨类用顶点色 + 树皮/岩石法线与粗糙度；都会立面 `map + emissiveMap + roughnessMap`（`emissiveIntensity 2.35`、金属度 0.50、环境反射 1.12），窗格 UV 按绝对高度取楼层区间；屋顶机房深蓝金属；霓虹收边用 `toneMapped:false` 的实例色 `MeshBasicMaterial`，按塔冠与退台位置布置；街灯下增设加色混合地面光池（`AdditiveBlending` + 多边形偏移）。
- **许可边界**：GPL 仓库只作方法对照，未复制其代码/模型/贴图；`EndlessArtKit.js` 的几何、贴图、配色与 shader 参数为原创，MIT 的 `@dgreenheck/ez-tree@^1.1.0` 作为直接依赖随包离线分发，许可见 `THIRD_PARTY_NOTICES.md`。

### 3.4 `src/world/TerrainMaterial.js`

- 保留 `createTerrainMaterials` / `createRoadRibbon` 既有接口，新增：
  - `setRoadCondition(condition)`；
  - `getRoadCondition()`。
- shader uniform `uRoadCond = (wet, frost, sand, neon)`，配合 `uRoadLeaf`、`uRoadRoughScale`、`uRoadNeonColor`：
  - `wet`：降低粗糙度、压暗反照率、生成程序化积水高光；
  - `frost`：路肩与噪声区域结霜、提升局部粗糙度；
  - `sand`：路肩积沙染色、增加粗糙度；
  - `leaf`：落叶暗边；
  - `neon`：两侧灯带与中心拉长反光，配合湿路反射；
  - `roughness/grip`：供材质/主流程调整路面响应与车辆抓地倍率。
- 修复丝带地形边界原先硬编码旧地形半宽的问题：现在优先取 `track.half`，`endless-horizon` 的 600m 半宽边界不再裁掉西侧路面。

## 4. 主流程接入示例

```js
import { createEndlessDirector } from './render/EndlessDirector.js';
import { createEndlessScenery } from './world/EndlessScenery.js';
import { setRoadCondition } from './world/TerrainMaterial.js';

const endlessDirector = createEndlessDirector({ progressDriven: true, zoneFade: 0.028 });
const endlessScenery = createEndlessScenery(scene, terrain, {
  track: TRACK,
  hideBaseGroups: [vegetation?.group, groundCover?.group, trackDressing?.group, crowd?.group].filter(Boolean),
});

// 每帧
const routeProgress = endlessProgressOverride ?? Math.max(0, Math.min(1, TRACK.locateRoute(vp.x, vp.z).s / TRACK.routeLength));
const state = endlessDirector.update(dt, { progress: routeProgress });
endlessScenery.update(dt, camera.position, state.weights, state.solidLayers);
setRoadCondition(state.roadCondition);

// profile 切换点（由主流程消息去重）：背景/天气走 Environment 平滑；
// sky 在生态交错带中点直接 cloudSky.setWeather(state.profile.sky)，不做淡出。
```

## 5. 验证记录

- `node tests/endless_director.test.mjs`：**55/55 通过**（章节定义、时间模式、空间分区、回绕、大 dt、暂停恢复、CloudHdri/TerrainMaterial/EndlessScenery 契约）。
- `node tests/road_surfaces.test.mjs`：**162/162 通过**（含 `endless-horizon` 路面中心线最大漂移 0.031mm、边界 ±599.5m、四种主题路面权重）。
- 真实 WebGL 浏览器验证（Edge headless + ANGLE D3D11，CDP 读取状态与截图）：
  - 赛道 `endless-horizon`，进度 `0.04 / 0.32 / 0.57 / 0.765 / 0.95` 以及过渡中点 `0.16 / 0.50 / 0.64 / 0.89` 全部 `ready = 1`、`window.__errors = []`；
  - 四章权重与 `landscape/weather/sky` 匹配章节定义，天空贴图分别命中 `HDRI:clear / fog / sunset / night`；
  - 非淡出 16 点探针：`solidViolations = 0`、`skyBlend = 0`、`hasSkyB = 0`、`stableSingleLayerOk = true`、`ecotoneDualLayerOk = true`、`inactiveLayersHidden = true`，0 error / 0 warning，平均 162.2 fps；
- 各章层内实例数（首轮优化前 140 / 229 / 133 / 157 → 最终 186 / 419 / 132 / 399，雪线/赤杉主树为 EZ-Tree 双变体合批且红杉林已加密，都会新增三套退台塔楼、屋顶机房、收边灯带、街灯光斑批次；详见 `docs/RENDER_QUALITY_AUDIT.md` 的逐章指标）。
- `node tests/endless_art_kit.test.mjs`：**40/40 通过**（无 DOM 降级、22 个工厂导出、三套退台塔楼面数 252/332/162 与双材质组全覆盖、种子确定性/变体差异）；`node tests/ez_tree.test.mjs`：**13/13 通过**（动态加载、无尽主树实际接入、不透明 alpha-test 材质、共享缓存销毁保护、MIT 许可保留）。
- 最终全量回归：`tests/*.test.mjs` 共 20 个文件 **699/699 断言通过**；`npm run build` 成功（主包约 3.79MB / gzip 1.33MB，EZ-Tree 懒加载 chunk 约 4.00MB / gzip 2.99MB，仅有 chunk 体积提示）。
- 最终 WebGL 探针（`.collab/art_details/probe.mjs`，RTX 4060 Laptop / Edge headless / ANGLE D3D11 / 1440×900）：`errors = []`、`warnings = []`，五组章节采样 **6.06–8.76ms（114–165 fps，其中 4 组 ≥162 fps）**；稳定区仅显示当前 `solidLayers`，`p=0.64` 过渡只显示 `desert + city`，`skyBlend=0`。
- 开发期可打开 `endless-check.html?track=endless-horizon&p=0.57`（缺省 `track` 会自动重定向）直接检查任一章/过渡段；`window.__test.setProgress(p, immediate)` 可用于逐点验收。

## 6. 边界与后续可选项

- 本轮不启用 SSGI、运动模糊、TRAA 或体积云 raymarch，原因是当前目标是 WebGL2 中端设备稳定 60fps；这些需要单独 GPU 性能预算与降级策略。
- 都会楼群为程序化多体量退台塔楼 + 发光窗格贴图（252/332/162 面），不依赖外部 GLB；若后续引入 CC0/MIT 建筑套装，可保持相同 `InstancedMesh` 接口替换。
- 目前验证为 Node 单测 + headless WebGL 截图与状态验证，尚未在多款实体 GPU/移动端上做帧时间统计；红杉层加密后约 117.5 万三角面（红杉场景整场约 301 万），在 RTX 4060 Laptop 上仍保持约 162 fps，但低端集显建议后续按 `quality:'low'` 切回轻量扫掠树或降低密度。
- 进一步可选：把 `zoneFade` 与 `transitionDuration` 暴露到调试面板；把 `roadCondition.grip` 与轮胎模型更细地耦合；为 `EndlessScenery` 增加 `quality: 'low'` 自动降级（当前支持传 `density`/`quality`）。
