# 开源载具与车体建模工作流调研

> 核验日期：2026-12-19。本文记录多载具系统的外部参考来源、许可边界与原创落地方式，不把第三方受限资产打包进项目。

## 1. 调研目标

本项目的载具需要同时满足三点：

1. 与原有 `apex-gt` 高模超跑形成清晰的定位差异：拉力掀背、长行程越野皮卡、后驱宽体轿跑；
2. 车体不是“方盒 + 四圆柱”，而是采用可维护的车辆造型工作流：比例设定 → 带真实轮拱的侧围 → 参数化顶面 → 独立玻璃舱 → 独立轮组 → 涂装/贴花 → 静态件合批；
3. 只引入开源项目中可核验的**方法、比例与结构语言**，不直接复制 GPL / CC-BY-SA 资产；所有程序化几何、材质与贴花代码均为本项目原创。

## 2. 来源与许可核验

| 来源 | 核验入口 | 许可 | 本项目中吸收的内容 |
| --- | --- | --- | --- |
| Stunt Rally | [stuntrally/stuntrally](https://github.com/stuntrally/stuntrally) | 仓库 GPL-3.0；单车型在仓库说明中另行标注（`S8` 为 CC-BY-SA 3.0，`UV` 为 greyoxide 的 CC-BY） | 只参考 `S8` 的五门两厢比例、宽体轮眉、车顶进气斗/射灯与高位尾翼，以及 `UV` 的外露长行程悬挂、防滚架、大轮径结构。没有复制其网格、贴图或代码。 |
| Speed Dreams | [argos-research/speed-dreams](https://github.com/argos-research/speed-dreams) | GPL-2.0 | 查阅了以下公开参数/分类文件，用于尺寸分布与车型定位：[`Raid-T1.xml`](https://github.com/argos-research/speed-dreams/blob/master/data/cars/categories/Raid-T1.xml)、[`RS.xml`](https://github.com/argos-research/speed-dreams/blob/master/data/cars/categories/RS.xml)、[`SuperCup.xml`](https://github.com/argos-research/speed-dreams/blob/master/data/cars/categories/SuperCup.xml)，以及其 `sc-fmc-gt4` 等 GT 车的长车头/低车顶比例工作流。不同项目间仅参考数值区间与结构拆分方式。 |
| Khronos glTF Sample Assets — CarConcept | [CarConcept](https://github.com/KhronosGroup/glTF-Sample-Assets/tree/main/Models/CarConcept) | CC-BY-4.0（© 2024 Darmstadt Graphics Group GmbH；模型与贴图：Eric Chadwick） | 只参考其“连续肩线 + 深色玻璃舱 + 独立底裙/空气动力件”的整体轮廓和清漆金属漆分层方法，并阅读了其 README 中关于 metallic flake normal map / clearcoat 的说明。由于体积与署名义务，**未打包**该 11.8 MB 级 GLB 或其贴图。 |
| Khronos glTF Sample Assets — ClearCoatCarPaint | [ClearCoatCarPaint](https://github.com/KhronosGroup/glTF-Sample-Assets/tree/main/Models/ClearCoatCarPaint) | CC0-1.0（© 2023，Eric Chadwick） | 参考清漆层 + 噪点法线模拟金属闪粉的参数组合；本项目的闪粉/碳纤法线由 [`VehicleGeometry.js`](../src/vehicle/VehicleGeometry.js) 中的 Canvas 程序化生成。 |
| SuperTuxKart | [supertuxkart/stk-code](https://github.com/supertuxkart/stk-code) 及仓库根目录 `COPYING` | 代码 GPL-3.0-or-later；数据文件为混合许可 | 仅用于确认卡丁车/街机赛车在“车体视觉与物理分离”上的通用工程做法，未使用其模型、贴图或代码。 |

补充说明：

- 原有 `/models/ferrari.glb` 是项目基线的 Ferrari 458 高模，`apex-gt` 继续沿用；本次调研没有替换它，也没有改变其来源。
- 上述核验以仓库首页/许可证页、Raw README 与分类 XML 的在线内容为依据；开源仓库后续可能更新单文件路径或单车型标注，二次分发第三方素材前应重新核对对应版本的许可证与署名要求。

## 3. 从调研到实现的建模工作流

### 3.1 比例与物理先定

每台车先在 [`VehicleCatalog.js`](../src/vehicle/VehicleCatalog.js) 中定义独立参数：

- 车身尺寸：`halfWidth / halfHeight / halfLength`、`trackHalf / wheelbaseHalf`、`wheelRadius / wheelWidth`；
- 动力学：`mass`、`comHeight`、悬挂静止长度/刚度/阻尼/防倾杆、发动机扭矩曲线、齿比、主减速比、前后扭矩分配、TCS 滑移上限；
- 制动/转向/空力/油箱与四套涂装；
- 物理参数经 `BASE_VEHICLE` 深合并后冻结；切换时用 `applyVehiclePreset()` 从车辆基线重建，再按比例叠加 UI 调校，避免把 A 车的调校或尺寸残留到 B 车。

### 3.2 车体几何拆分（第一阶段历史方案，现仅作离线回退）

第一阶段曾按以下层次构建程序化车体，避免把整车做成单一盒体。当前四台正式载具均使用原生高模 GLB；这些程序化构建器只用于 `forceFallback` 离线验收和 `apex-gt` 既有加载失败回退，不再承担默认画面：

1. **带真实轮拱切口的侧围**：`sideProfileGeometry()` 支持自定义 `topProfile`（车头下压 → 腰线 → 尾门斜线），在底部用 `absarc` 切除前后轮拱，再以倒角挤出形成车身厚度；
2. **参数化顶面**：`topDeckGeometry()` 生成机盖、车顶、快背/掀背尾门，带横向冠度、纵向曲率与 UV，供拉花与高光连续过渡；
3. **独立玻璃舱**：前风挡、后窗、四门窗使用 `quadSurface()` / `sideGlassGeometry()` 曲面；A/B/C 柱、车顶纵梁、前后顶横梁用实体件连接，顶面与侧窗之间不再有悬空缝；
4. **圆润前后端**：圆角鼻锥/保险杠盖住挤出侧围的端面，再由格栅、灯组、风刀、前唇、扩散器、尾翼等分层覆盖，避免出现一整面平板墙；
5. **独立可动轮组**：`createWheelAssembly()` 将轮胎胎面、胎侧环、胎块、开口轮辋、辐条、轮毂、刹车盘、卡钳与外露减震拆开；轮胎不封端，因此白色 15 辐拉力圈、铜色 5 辐街车圈、越野防脱圈与刹车盘都能在游戏镜头中真实可见；
6. **涂装/号码贴花**：车身漆、哑光漆、深色副漆、涂装色、碳纤、玻璃、灯罩集中管理；`setLivery()` 同时更新车漆、卡钳、号码圆贴/号码牌、引擎盖与车顶遮阳条以及迷彩贴片可见性；
7. **静态件合批**：`mergeStaticMeshes()` 按材质/阴影/索引状态合并静态网格，跳过透明玻璃与可切换的迷彩贴片，保持 draw call 受控。

### 3.3 四台车的设计落点

| 载具 id | 尺寸与布局 | 造型/物理特征 | 视觉实现 |
| --- | --- | --- | --- |
| `apex-gt` | 中置 V8、四驱、长轴距低重心 | 原有旗舰超跑，极速与再加速最强 | 真实 GLB；加载失败时回退到原创 GT 宽体程序化车体（长尾快背、鸭尾、五辐铜圈） |
| `redwood-r5` | 1230 kg、轴距 2.72 m、轮胎半径 0.45 m、AWD 偏后 | Group B 血统四驱赛道房车：短轴距、高容错、砂石/泥地稳定 | Audi 90 quattro GTO 原生高模 GLB（`audi_a90.glb`，199,748 三角面、57 网格、31 材质、48 张 PBR 贴图、原生独立四轮）；仅显式 `forceFallback` 离线验收时使用 [`RallyModel.js`](../src/vehicle/RallyModel.js) |
| `dune-t4` | 1650 kg、轴距 3.44 m、轮胎直径 1.12 m、AWD | 巴哈/长行程越野皮卡：高离地、高扭、飞坡与沙地稳定 | Ford Ranger Raptor 原生高模 GLB（`ranger_raptor.glb`，983,460 三角面、53 网格、19 材质、原生独立四轮）；仅显式 `forceFallback` 离线验收时使用 [`DuneModel.js`](../src/vehicle/DuneModel.js) |
| `neon-rs` | 1320 kg、轴距 3.00 m、轮胎半径 0.43 m、偏后驱 | 长车头低趴后驱宽体轿跑：起漂最容易，公路/都市漂移首选 | Toyota GR Supra A90 原生高模 GLB（`gr_supra.glb`，1,443,726 三角面、93 网格、49 材质、7 贴图、原生独立四轮）；仅显式 `forceFallback` 离线验收时使用 [`StreetModel.js`](../src/vehicle/StreetModel.js) |

## 4. 统一车模接口与热切换

[`VehicleVisuals.js`](../src/vehicle/VehicleVisuals.js) 暴露 `createVehicleVisual(scene, vehicleId, options)`：

- `apex-gt` 优先 `createGltfCar()`；加载或解码失败自动回退 `buildGtFallback()`；
- `redwood-r5 / dune-t4 / neon-rs` 必须加载各自的原生高模 GLB；高模加载失败时 `VehicleVisuals` 直接抛错并拒绝静默回退低模，只有显式 `forceFallback: true` 才构建程序化备用车；
- 返回统一 API：`group / wheels / bodyGroup / setLivery / sync / dispose / headMat / tailMat / vehicleId / kind / isFallback`；
- `sync(vehicle)` 固定按 `FL / FR / RL / RR` 写入刚体位姿、四轮悬挂长度、前轮转角和滚动角；刹车/手刹时提高尾灯自发光强度；
- `dispose()` 释放几何、材质、Canvas 贴花与法线贴图，支持在车库中来回切换而不泄漏资源。

物理热切换由 [`VehicleCatalog.js`](../src/vehicle/VehicleCatalog.js) 的 `applyVehiclePreset(id, { vehicle, abilities, tune, refuel })` 完成：替换 Rapier 碰撞盒与碰撞质量、重算刚体质量属性、重建四个轮位、按原比例保留/重置燃油，并将同一套调校输入按各车基线比例换算。整合时不要直接对非 Apex 车型套用 `applyTune(BEST_TUNE)` 的绝对值，否则会把超跑的 1000 N·m / 4.80 主减覆盖掉各车差异。

## 5. 第一阶段许可边界与产物清单

- 第一阶段调研没有从 Stunt Rally、Speed Dreams、SuperTuxKart 或 Khronos Sample Assets 复制或打包模型、贴图、音效或源码；后续接入的第三方 GLB 及许可全部登记在 `THIRD_PARTY_NOTICES.md`；
- 所有程序化车体、轮组、贴花与调色代码均位于 `src/vehicle/`，仅作为显式 `forceFallback` 离线备用与 `apex-gt` 既有回退，不再用于 `redwood-r5 / dune-t4 / neon-rs` 的默认显示；
- 已接入的 CC-BY-4.0 车型均附带作者、Sketchfab/Objaverse 来源、许可版本与裁剪改动说明；GPL 素材未进入分发路径；
- 调研用预览图仅保存在内部核对目录 `.collab/vehicle-refs/`，不属于构建入口或分发产物。

## 6. 第二阶段：原生高模检索与接入（2026-12-19 更新）

第一阶段的程序化车体虽然具备独立轮拱、玻璃舱与涂装层，但用户实机验收认为其观感仍然偏“拼装/低模”，要求放弃程序化替代，直接检索并接入成熟的原生高模车体。因此 `redwood-r5`、`dune-t4`、`neon-rs` 三台车升级为真实 GLB 模型，`apex-gt` 继续沿用原有 Ferrari 458 GLB。

### 6.1 检索入口与筛选流程

1. **Objaverse 1.0 + Sketchfab API 检索**：用关键词（GR Supra、Ranger Raptor、Corvette C7、AE86、Aventador SVJ、F-150 Raptor 等）批量拉取候选，记录 Sketchfab UID、作者、许可、三角面数与文件大小；
2. **结构审查**：解析 GLB JSON，检查 mesh / primitive / material / texture 数量、重复车体、碎片化节点、轮组是否为独立节点、是否存在可用的车漆材质；
3. **实渲筛选**：把候选下载到 `.collab/highpoly_staging/vehicles/alt/`，用统一的 Three.js 预览页渲染 front / side / rear / top 视角并人工比对；淘汰：
   - `raptor_2017_v2.glb`：单个 GLB 内并排包含多台车，无法直接使用；
   - `raptor_2021.glb`：7,822 个碎片 mesh，组织混乱；
   - `challenger_offroad.glb`：履带式越野车，与皮卡定位不符；
   - 早期 `mazda_rx7.glb`、`lancia_delta.glb`、`ford_f150_raptor_c640.glb` 等：细节密度或轮廓达不到用户要求，未进入正式分发；
4. **拉力车最终迭代**：初版 `hyundai_r5.glb`（OpenGameArt / Francesco Coldesina，102,743 面）之后曾尝试 Sketchfab `Volkswagen Polo R WRC Design` 实拍扫描（632,824 面场景裁剪为 271,001 面、5 网格），但实渲核查发现该扫描源左前翼子板与保险杠大面积缺面，轮拱与车底也存在撕裂边界，不能作为成品交付，因此淘汰该扫描源并移除分发文件。最终改接 Sketchfab `Audi A90`（作者 Tiaan.Pretorius，CC-BY 4.0，Objaverse `glbs/000-028/3c21f5beb34345bc834227d708e4d830.glb`）：`public/models/vehicles/audi_a90.glb` 为原样 Objaverse GLB，57 网格、31 材质、48 张 PBR 贴图、199,748 三角面，车壳/防滚架/驾驶舱/灯组/刹车完整，四个车轮均为 GLB 原生节点（`Wheel Fr_12 / Wheel Fl_13 / Wheel Rr_11 / Wheel Rl_14`），无需裁切或拆分几何；旧 i20 与 Polo 均不作为正式载具加载；
5. **正式接入与验收**：将选定 GLB 复制到 `public/models/vehicles/`，登记 `THIRD_PARTY_NOTICES.md`，接入 `src/vehicle/HighPolyCar.js`，补资产/纯函数测试，并在真实游戏页面做加载、驾驶、热切换与涂装切换 smoke。

### 6.2 最终选型

| 载具 id | 正式模型 | 三角面 | 来源与许可 | 选择理由 |
| --- | --- | ---: | --- | --- |
| `neon-rs` | Toyota GR Supra A90（`gr_supra.glb`，53.8 MB） | 1,443,726 | Sketchfab `thelightning` / CC-BY 4.0（Objaverse `glbs/000-033/9231f2d5e71a43dd87603dc0b339d99d.glb`） | 93 个网格、49 个材质、7 张贴图；完整内饰、机舱、轮圈、卡钳与灯组；4 个独立轮组节点；清漆车漆可在运行时切换 4 套纯色涂装 |
| `dune-t4` | Ford Ranger Raptor（`ranger_raptor.glb`，43.3 MB） | 983,460 | Sketchfab `haraldina` / CC-BY 4.0（Objaverse `glbs/000-139/fffd6f07668a467095718c5e062348e2.glb`） | 53 个网格、19 个材质；完整的双排座舱、货斗、大颗粒越野胎、轮眉、护杠与刹车节点；四个轮组独立 |
| `redwood-r5` | Audi 90 quattro GTO（`audi_a90.glb`，26.7 MB） | 199,748 | Sketchfab `Tiaan.Pretorius` / CC-BY 4.0（Objaverse `glbs/000-028/3c21f5beb34345bc834227d708e4d830.glb`） | Group B 拉力血统的四驱赛道房车；57 网格、31 材质、48 张 PBR 贴图，完整防滚架、驾驶舱、碳纤件、轮圈/刹车与灯组；四个车轮为原生独立节点；4 套色调涂装只乘原车漆材质，保留原车银红拉花与赞助商贴图 |

### 6.3 高模适配工作流（`HighPolyCar.js`）

- **朝向与比例归一**：以 raw 场景轮心均值为原点，按 `yaw` 旋转到游戏前向 `-Z`，按物理 `wheelbaseHalf / trackHalf / wheelRadius` 与车身视觉比例确定三轴 `bodyScale`；
- **轮组抽离**：按节点名取出四个车轮（保留同节点内的刹车/悬挂细节），建立 `steerPivot → spin → aligned` 三层结构，轮径轴等比缩放到目标视觉半径，胎宽轴按物理 `wheelWidth` 归一；`sync()` 从物理状态写入悬挂长度、前轮转角与滚动角；
- **视觉轮心补偿**：Audi 90 GTO 原生轮径约 0.334 m（GLB 场景单位），视觉配置取 `visualWheelRadius: 0.35` 并与物理 0.45 m 半径形成 `wheelRestOffsetY = -0.10`；同时 `bodyLiftY = -0.10` 将车身轮拱中心下移到视觉轮心，`bodyScale = { x: 1.026, y: 1.05, z: 1.0 }` 校准轮距/轮拱与胎宽，使轮胎贴地、轮拱对中且离地间隙保持在约 3 cm；
- **车漆/涂装**：共享 GLB 车漆材质只替换一次并复用于所有引用该材质的网格（避免多网格各自新建材质导致切色只改半车）；Supra/Raptor 使用纯色清漆 `MeshPhysicalMaterial`；Audi 90 GTO 不重建任何原始材质，`applyHighPolyMaterials()` 收集 `AUDI_90_PAINT` / `AUDI_90_PAINT_BLACK` / `AUDI_90_PAINT_SILVER` 三份原车漆及原始底色，`applyTintLivery()` 把四套涂装色调乘回底色，保留原 PBR 贴图、银红拉花与赞助商细节；贴图型涂装懒加载路径仍保留给未来资产；
- **阴影与玻璃**：透明玻璃关闭 `depthWrite` 且不投射阴影，车身网格保持投影/接收阴影。

### 6.4 验收证据

- `tests/high_poly_vehicle_assets.test.mjs`：GLB 容器/面数/结构、目录与配置一致性、轮组与纯函数、共享车漆回归、Audi 90 GTO 原材质色调涂装模式、高模失败拒绝低模回退的接线检查与许可声明共 37 项；
- `tests/vehicle_catalog.test.mjs` 26/26、`tests/vehicle_physics_audit.test.mjs` 45/45；
- 浏览器预览与真实游戏 smoke `.collab/highpoly_staging/vehicles/verify_audi_a90.mjs`：Audi 90 GTO 原生 199,748 面加载、57 网格、四轮独立 `sync`、四套原材质色调涂装、局内 `redwood-r5 ↔ neon-rs` 热切换与 W 加速轮转均在真实页面验证，`errors=[]`、`warnings=[]`；截图与 `report.json` 位于 `.collab/highpoly_staging/vehicles/audi_a90_verify/`。
