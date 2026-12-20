# APEX OVERFLOW 技术架构文档

> 适用版本：Godot 4.8 Mono 原生 Windows 版 v21（2026-12-20）  
> 交付对象：`release/godot/ApexOverflow.exe` 与 `release/APEX-OVERFLOW-v1.0-win64.zip`  
> 当前核心源码：`engine/ApexOverflow/`  
> 当前验收记录：[ACCEPTANCE.md](ACCEPTANCE.md)  
> 第三方许可：[THIRD_PARTY_NOTICES.md](../THIRD_PARTY_NOTICES.md)

## 1. 项目定位

APEX OVERFLOW 是一款离线运行的 Windows 桌面高模竞速游戏：包含 5 条官方路线、1 个创意工坊随机路线入口、4 台高模车辆、每主题 3 套天气、可持久化的个人最佳记录与设置、三首 CC-BY 4.0 背景音乐，以及完整键盘/手柄式街机半模拟驾驶循环。

当前运行时完全基于 **Godot 4.8 Mono + C#（.NET 10）+ Vulkan Forward+**，不再加载浏览器、WebView2、Node.js、Electron 或在线资源。历史 Three.js / Rapier 网页版源码已从当前工作树移除，仅保留在 Git 历史与早期 `v1.0.0` Release 中；历史设计调研文档收录在 `docs/design`、`docs/engineering`、`docs/research` 与 `docs/audits` 中，用于追溯。

## 2. 技术栈与基线

| 层次 | 技术 / 配置 |
| --- | --- |
| 引擎 | Godot 4.8 stable Mono，Forward+（Vulkan 1.3） |
| 语言 | C# 12 / `net10.0`，`Nullable=enable` |
| 窗口基线 | 1600×900，`canvas_items` 拉伸 |
| 目标平台 | Windows x64，自包含 .NET 10 运行时随 Godot 导出 |
| 渲染 | 4K Pure Sky 全景天空、PBR 道路/地形/山体/建筑着色器、SSR/湿膜、分层雨幕、雾与曝光联动 |
| 物理 | 自研确定性路线空间车辆动力学（非第三方刚体库） |
| 音频 | C# 原生 44.1 kHz 浮点混音 + 四车 APAB v1 采样库 + 三首 MP3 背景音乐 |
| 数据持久化 | Godot `ConfigFile`，默认 `user://apex_profile.cfg`，可用 `APEX_PROFILE_PATH` 重定向做冷启动 QA |
| 离线能力 | 全部资源位于 `res://assets` 或导出目录；无联网请求、无遥测 |

本机验证环境为 **NVIDIA GeForce RTX 4060 Laptop GPU + Vulkan Forward+**。未做低配 GPU 的帧率基准；当前性能结论只覆盖该验证环境。

## 3. 仓库目录与职责

```text
D:\RACING GAME\
├─ README.md                         # 玩家入口、功能总览、最终实拍
├─ PACKAGE-INFO.md                   # 完整包交付说明与验收摘要
├─ THIRD_PARTY_NOTICES.md            # 第三方资产与许可证
├─ 启动游戏.bat                      # 启动 release/godot/ApexOverflow.exe
├─ engine/
│  └─ ApexOverflow/                  # Godot 4.8 Mono C# 工程
│     ├─ project.godot               # 主场景、渲染与程序集设置
│     ├─ export_presets.cfg          # Windows Desktop 导出预设
│     ├─ scenes/                     # Main.tscn / CityVisionPreview.tscn
│     ├─ scripts/                    # 核心引擎、路线、物理、渲染、音频、UI、QA
│     ├─ tools/                      # 引擎音频重建工具与音频源采样
│     └─ assets/                     # 运行时建模/贴图/天空/音频/字体资源库
│        ├─ models/                  # 车辆、城市建筑、街屋、塔楼、行道树、街具
│        ├─ nature/                  # DEM 山体、植物、岩石、地表贴图
│        ├─ crowd/                   # Rocketbox 人物、动画与烘焙人群
│        ├─ sky/                     # 4 张 Pure Sky 4K HDR
│        ├─ audio/                   # 引擎 bank、音乐与来源说明
│        └─ fonts/                   # 中文与数字/英文 UI 字体
├─ docs/
│  ├─ README.md                      # 文档分类索引
│  ├─ TECHNICAL_ARCHITECTURE.md      # 本文
│  ├─ ACCEPTANCE.md                  # v21 性能修复与 v20 全流程验收
│  ├─ design/                        # 美术、车辆、HUD、赛道与天空设计调研
│  ├─ engineering/                   # 物理、路面、宿主与工程方法记录
│  ├─ research/                      # GitHub 开源方案调研
│  ├─ audits/                        # 历史与当前专项审计
│  ├─ evidence/v20/、v21/            # 构建、导出、自检、性能与 QA 日志
│  └─ screenshots/ui-v20/、city-v21/ # 导出版实拍
├─ tools/
│  └─ package_native_zip.py          # 生成自包含 Windows 完整包
└─ release/                          # 本地运行版与完整 zip（Git 忽略）
```

### 3.1 运行时资产规模

`engine/ApexOverflow/assets/` 与 `release/godot/assets/` 在 v21 中逐文件同步：

| 资产目录 | 文件数 | 字节数 |
| --- | ---: | ---: |
| `audio/` | 23 | 37,743,759 |
| `crowd/` | 40 | 106,959,177 |
| `fonts/` | 8 | 26,444,336 |
| `models/` | 187 | 510,089,524 |
| `nature/` | 193 | 403,082,482 |
| `sky/` | 5 | 75,741,330 |
| **合计** | **457** | **1,160,060,816（约 1.08 GiB）** |

其中 `assets/models/city_trees_scan/baked/` 为新版预烘焙行道树 LOD：

- 16 个文件，共 **57,017,138 字节**；
- `tree_small_02/` 与 `fir_sapling_medium/` 各包含 `L2.res`–`L5.res`、材质 `.res` 与 `meta.json`；
- 运行时同时需要原始 `.gltf` / `.bin` / 贴图作为扫描源与回退来源，烘焙目录只保存导出后的显式 LOD 网格与调优材质。

Git 仓库不跟踪 1.1 GB 运行时资产与 `release/`，避免单个文件超过 GitHub 限制；源码、技术文档、证据与小尺寸最终截图进入仓库，完整运行 payload 位于本地 `release/` 与完整 zip。

## 4. 启动流程与运行时状态机

### 4.1 启动入口

1. `project.godot` 设置主场景 `res://scenes/Main.tscn`，程序集名 `ApexOverflowNative`。
2. `Main.tscn` 挂载 `GameRoot`（`scripts/GameRoot.cs`，`Node3D`）。
3. `GameRoot._Ready()` 解析 `--` 后的命令行参数；若是 `--selftest` 则直接进入 `NativeSelfTest.Run(this)` 并退出，否则进入常规大厅。
4. 常规流程加载 `PlayerProfile` → `GameMusic` → `GameAudio` → `LobbyDesign` / 3D 展厅 → 等待玩家选择赛道与车辆。

### 4.2 主要状态

```text
LOBBY（3D 展厅 + 赛事转播首页）
  ├─ O / 设置按钮 → SETTINGS（音量、天气、灵敏度、音乐开关/切歌、返回大厅、退出）
  └─ 选择赛道/车辆 → Enter/Space
        └─ 淡出 → RACE
              ├─ Esc → PAUSE（继续 / 设置 / 返回大厅 / 重开）
              ├─ 完赛或无尽燃油耗尽 → RESULTS（自动写入 PlayerProfile）
              └─ 结算页 → 再来一次（保持当前 seed）/ 返回大厅
```

`GameRoot` 负责输入、HUD、暂停/设置/结算、镜头与自动化验收；`GameRootQaFlow` 只在 `--qa-flow=full|verify-profile|quit-smoke` 时启用，不影响普通游玩。

### 4.3 CLI / 环境变量

命令格式：`ApexOverflow.exe --headless -- --selftest` 或 `ApexOverflow.exe -- --track=neon-metropolis --auto`。

| 参数 | 作用 |
| --- | --- |
| `--selftest` | 无界面运行路线、车辆、物理、音频、存档、城市与工坊自检 |
| `--track=<id>` | `apex-grand` / `redwood-rally` / `dune-canyon` / `neon-metropolis` / `endless-horizon` / `workshop` |
| `--vehicle=<id>` | `apex-gt` / `redwood-r5` / `dune-t4` / `neon-rs` |
| `--screen=race` | 跳过大厅直接进入比赛 |
| `--s=<米>` | 从路线指定弧长位置开始 |
| `--weather=0/1/2` | 指定天气预设 |
| `--auto`、`--auto-nitro` | 启用纯追踪自动驾驶 / 氮气测试 |
| `--frames=<n>`、`--screenshot=<路径>` | 第 n 帧截图并输出平均帧耗 |
| `--qa-flow=full / verify-profile / quit-smoke` | 端到端 QA 流程 |
| `APEX_JUMP_AUDIT=1` | 将 `--selftest` 切换为飞坡专项审计 |
| `APEX_BAKE_TREE_LODS=1` | 强制从源扫描树重新生成并写入烘焙 LOD（仅离线烘焙时设置） |
| `APEX_PROFILE_PATH` | 将玩家存档重定向到指定路径 |
| `APEX_CITY_TOUR_DIR` / `APEX_TRACK_TOUR_DIR` | 多机位巡检截图输出目录 |

## 5. 核心模块

### 5.1 游戏数据：`GameData.cs`

`GameData` 集中定义 4 台载具、5 条官方路线 + 创意工坊入口卡、主题样式与随机工坊参数。大厅共显示 6 张赛道卡；其中 `workshop` 是“每次生成不同世界”的入口，不固定对应单一几何。

| 赛道 ID | 展示名 | 长度 / 形态 | 主题 | 自动驾驶自检 |
| --- | --- | --- | --- | --- |
| `apex-grand` | 天脊大奖赛环线 | 24.0 km 闭环 | Alpine 雪峰高原 | 756.1 s |
| `redwood-rally` | 赤杉拉力赛段 | 26.0 km 开放点对点 | Redwood 红木雨林 | 520.3 s |
| `dune-canyon` | 落日峡谷冲刺 | 23.5 km 闭环 | Dune 赤漠峡谷 | 665.6–690.5 s |
| `neon-metropolis` | 云湾都会环线 | 18.6 km 闭环 | City 云湾都会 | 652.9 s |
| `endless-horizon` | 无尽地平线 | 42.0 km 开放向前 | 四主题 14 章随机 | 932.1 s 燃油耗尽 |
| `workshop` | 创意工坊 | 10.0–25.9 km 闭环 | 随机四主题 | 种子 7701 演示 253.9 s |

### 5.2 路线引擎：`TrackRoute.cs` 与 `WorkshopRoute.cs`

**官方路线。** `TrackRoute` 用“直线 + 圆弧”构造闭合或开放中心线，按约 2 m 弧长采样 `RouteSample`（位置、切线、法线、曲率、高程），并建立最近点投影。高层建筑城市环线由 `TrackRoute.BuildCityVision` 生成，最终长度 18,600 m；所有线路在自检中检查闭合、自交、长度与自动驾驶完赛。

**创意工坊。** `WorkshopRoute` 以单调极角闭环为骨架，叠加随机谐波、角向摆动、局部高斯尖峰和深湾；`seed + theme + length + halfWidth` 完全确定结果。生成约束：

- 长度 10,000–26,000 m，路面半宽约 11.2–13.0 m；
- 内部最小曲率半径 62 m，探针门槛 55 m；
- 非相邻路段保持至少 `4 × halfWidth + 30 m` 净距，避免自交；
- 最多 40 次重试，失败时回退到安全闭环；
- `WorkshopRoute.RunProbe(120)` 验证 120 组种子全部闭环、无自交、长度误差 ≤0.02 m，最小半径实测约 62.1 m。

### 5.3 世界构建：`RaceWorld.cs`

`RaceWorld` 负责官方路线与工坊路线的 3D 场景，按主题和路线分段生成/装配：

- 道路网格、路肩、护栏、路标、检查门、隧道与地形；
- 植被、岩石、DEM 山体与中景层（`RaceWorld.Midground.cs`、`MidgroundKit.cs`）；
- 起点与检查点看台及观众（`CrowdSystem.cs`）；
- 天空、光照、雾、天气、湿路和实时主题过渡（`SkyAtmosphere.cs`、`WeatherSystem.cs`、`WeatherFx.cs`、`SurfaceMaterials.cs`）；
- 飞坡（`JumpRampKit.cs`）与实体障碍（`CheckpointGateKit.cs`、`TunnelKit.cs`）。

**云湾都会分支。** 官方 `neon-metropolis` 与工坊 City 主题不调用通用 `RaceWorld` 城市天际线拼装，而是进入 `CityVisionPreview.BuildRaceCity(...)`，由 `CityVisionPreview.cs` + `CityVisionBuildings.cs` 复用统一道路、天空、天气与物理系统，只替换道路两侧的城市资产管线。

### 5.4 云湾都会构建管线

`CityVisionPreview` 的分阶段构建（logs 中 `[CloudBayCityProfile]`）：

1. **地面与路网：** 生成片区地面、支路、口部铺装、港湾、公园、预留区与行人设施；`RoutePolylineClearance` 与走廊保护栅格把主行车道 + 人行道 + 缓冲带标记为禁建区。
2. **道路与检查设施：** 复用项目原生道路材质/标记/湿路系统、检查门和地面层；城市路线 `JumpRampKit` 生成数量固定为 0。
3. **建筑群：** 沿街街屋（`CityStreetfrontKit`，APSF v1 二进制原型）、高模塔楼（`HighPolyCityTowerKit` / `CityTowerKit`，APCT v1）、地标与屋顶设备；立面与屋顶使用合批着色器生成窗格、砖缝、店面、瓦片与颗粒，降低 draw call。
4. **行道树：** `CityTreeKit` 从 Poly Haven 扫描树预烘焙显式 LOD，并按来源、空间格、距离带建立分块 `MultiMesh`；种树前用真实水平包络做净空裁剪（`canopyRoadMargin = 0.85 m`）。
5. **道路净空审计：** 街具、树冠、检查门与地面层四类对象做最小净距与 `violations` 统计；官方城市与工坊城市均要求 `violations=0`。
6. **提交与统计：** 输出 `[CloudBayCity] race-ready buildings=... blocks=... trees=... towers=... streetfront=... crowns=...`，用于回归与性能对比。

城市对象统计（自检与日志一致）：

- 官方 `neon-metropolis`：8,439 栋建筑体块、1,727 街区、17,244 棵树、703 座塔体、6,201 段沿街立面、511 个树冠组；
- 工坊 City（seed 7701）：13,105 栋建筑体块、2,675 街区、22,953 棵树、675 座塔体、6,201 段沿街立面、484 个树冠组；
- 净空审计（官方 / 工坊）：街具最小边缘 1.13 m / 1.16 m，树冠最小边缘 0.85 m / 0.85 m，检查门最小边缘 4.43 m / 4.43 m，地面层最小中心距 23.84 m / 22.90 m，四项 `violations=0`。

### 5.5 云湾都会性能事故与修复（v21）

#### 5.5.1 根因

旧版在 17,244 棵行道树的多重绘制中直接使用完整扫描网格：

- `tree_small_02`：单株 **2,062,487** 三角面；
- `fir_sapling_medium`：单株 **685,046** 三角面；
- 每个实例重复绘制百万级面数，几何吞吐量爆炸；同时首次启动在运行时解析扫描树并生成 LOD 额外耗时约 8 秒；
- 实测旧版约 **1260.6 ms/帧**，表现为城市几乎卡死，并非单纯“建筑总量过多”。

#### 5.5.2 显式烘焙 LOD

`CityTreeKit.cs` 对每份源扫描树执行：

1. `ImporterMesh.FromMesh(mesh)`；
2. `GenerateLods(24f, 60f)` 生成 Godot 原生 LOD；
3. 将各级 LOD 索引重映射并压实为显式 `ArrayMesh`（只保留被索引到的顶点）；
4. 调优叶片/枝干/树干材质并持久化为 `.res`、`meta.json`。

烘焙后的三角面数：

| 源扫描树 | L0 全精度 | L1 | L2 | L3 | L4 | L5 |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| `tree_small_02` | 2,062,487 | 880,426 | 419,651 | 178,506 | 15,359 | 2,499 |
| `fir_sapling_medium` | 685,046 | 168,883 | 83,828 | 6,602 | 2,767 | 1,024 |

运行时默认直接 `TryLoadBaked`，仅当烘焙目录不存在、或显式设置 `APEX_BAKE_TREE_LODS=1/true` 时才从源扫描树重算。

#### 5.5.3 距离分档与分块 MultiMesh

`BuildLayered(...)` 不只按单车种建树，而是按 `(来源资产, 空间格 X/Z)` 分桶；每个距离带独立建立 `MultiMeshInstance3D`，节点以格子中心为基准并设置 `VisibilityRangeBegin/End`，禁用半透明交叉淡出：

| 分组 | 0–近距 | 中距 | 远距 | 最远 |
| --- | --- | --- | --- | --- |
| Hero | L2，0–75 m，投影 | L3，75–200 m，投影 | L4，200–460 m | L5，460–786 m |
| Street | L4，0–110 m，投影 | L5，110–420 m | L5，420–860 m | — |
| Far | L4，0–300 m | L5，300–1606 m | — | — |

日志示例（官方城市）：Hero 118 株 → 76 节点，Street 16,915 株 → 4,594 节点，Far 211 株 → 187 节点；`[CityTreeKitProfile] assets=0 ...` 表示预烘焙资源加载耗时落在 1 ms 内（计时取整为 0）。

#### 5.5.4 建筑可见距离与阴影预算

同轮 `CityVisionBuildings.cs` 调整：

- 沿街街屋 `Streetfront_` 可见距离收到 780 m，分块距离 420 m → 260 m；
- 屋顶塔冠统一使用远景原型、关闭投影、可见 850 m；
- 近景建筑预算 `nearBudget` 18 → 6；
- 主塔近档可见距离 980 m → 820 m，远档 2,700 m → 2,100 m，天际线 3,100 m → 2,500 m；
- 保留建筑全量高模原型与沿街密度，通过距离档位控制绘制量，而非删空城市。

#### 5.5.5 诊断与实测

新增/保留的诊断输出（开销极小）：

- `[CityTreeKitProfile] assets=... hero=... street=... far=... total=...`；
- `[CloudBayCityProfile] ground=... road=... ... total=...`；
- `[ApexNative] screenshot ... avgFrameMs=... totalAvgFrameMs=... steadyStart=...`。

| 阶段 | 实测帧耗（RTX 4060 Laptop / Vulkan） | 启动 / 备注 |
| --- | ---: | --- |
| 修复前 | 约 1260.6 ms/帧 | 几乎不可玩 |
| 第一版逐株显式 LOD | 约 110 ms/帧 | 启动约 25 s |
| 预烘焙 LOD | 约 78 ms/帧 | 启动约 15.4 s |
| 屋顶塔冠远景化 + 关阴影（60 帧） | 50.6 ms/帧 | 中间验收 |
| **最终导出静止 90 帧（复核）** | **47.4 ms/帧**，后半段 43.6 ms | 进程总耗时约 15 s；证据 `docs/evidence/v21/perf-city-v21.log` |
| 同版裁减后静止 90 帧（前一轮） | 45.7 ms/帧，后半段 41.7 ms | 进程总耗时约 14.8 s；证据 `docs/evidence/v21/perf-city-v21-preclean.log` |
| 自动行驶 240 帧（最终裁减前一轮） | **43.9 ms/帧**，后半段 40.2 ms | 进程总耗时约 20.6 s；证据 `docs/evidence/v21/perf-city-auto-v21.log` |

收益约 **27 倍**（1260.6 → 47.4 ms/帧；同版两轮 45.7–47.4 ms/帧）。该结论为本机可见窗口测量；Windows 隐藏窗口会被后台降频，不能用于帧耗判断。

### 5.6 车辆物理与视觉

**物理。** `VehiclePhysics.cs` 为路线空间确定性街机/半模拟模型：

- 纵向油门、刹车、倒车、阻力与燃油消耗；
- 横向抓地、手刹漂移、速度敏感转向与转向输入平滑；
- 坡度重力、越野路面抓地/滚阻、护栏横向约束；
- 障碍物扫掠、飞坡抛台高度/坡度、腾空与落地；
- 纯追踪 `AutoPilot()` 用于演示、截图与回归。

`T4` 越野皮卡使用时间压缩与 150 L 油箱，使无尽模式在 42 km 路线内燃油耗尽；自检强制所有自动驾驶时长落在 420–1200 s。

**视觉。** `VehicleModel.cs` 用 `GLTFDocument` 运行期加载高模 GLB：

| 载具 ID | 模型 | 三角面 |
| --- | --- | ---: |
| `apex-gt` | Ferrari 458 Italia | 358,788 |
| `redwood-r5` | Audi 90 quattro GTO | 199,748 |
| `dune-t4` | Ford Ranger Raptor T4 | 983,460 |
| `neon-rs` | Toyota GR Supra A90 | 1,443,726 |

视觉层负责四轮转动/前轮转向、车身侧倾、刹车灯与涂装材质；车体碰撞尺寸与物理参数由 `GameData.VehicleDef` 独立定义。

### 5.7 天空、天气与道路材质

- **天空：** `SkyAtmosphere.cs` 使用 4 张 Poly Haven CC0 Pure Sky 4K HDR（clear / sunset / overcast / night），天空 shader 按太阳方向、主题色、天气与暖度重新打光并混合；`FogSkyAffect` 固定低值 0.025，避免 HDR 天空被雾洗平。
- **天气：** `WeatherSystem.cs` 为 Alpine / Redwood / Dune / City 各定义 3 套预设（云覆盖、云速、雾、雨、日照、曝光、暖度等）；`WeatherFx.cs` 叠加三层 GPU 雨幕（约 2340 粒子）、湿膜/积水/涟漪与 SSR 联动。
- **道路与地形：** `SurfaceMaterials.cs` 提供共享空间 shader 工厂；`RoadDetailMaterial.cs` / `RoadMarkingMaterial.cs` 生成路面细节与标线；`RoadsideKit.cs`、`MidgroundKit.cs` 管理路侧与中景。
- **山体：** `DemMountainKit.cs` 装配 4 座 DEM 高度场山体，每座 164,673 顶点 / 327,680 三角面，带烘焙 PBR 贴图与 `meta.json` 溯源。

### 5.8 音频与背景音乐

**引擎声。** 当前生成器为 `engine/ApexOverflow/tools/rebuild_engine_banks.py`，输入为 `tools/audio-sources/` 中 7 段 CC0 Freesound 实录采样，输出 `assets/audio/engines/*.gab.gz` 与 `manifest.json`。构建流程包括稳态 RPM 锚点选取、音高拉平、整周期截取、抗混叠重采样、共同点火相位旋转与首尾交叉淡化。`render_engine_audio_bank.py` 为已标记 superseded 的第一代生成器，仅保留用于溯源。

`EngineSampleBank.cs` 解析 APAB v1；`GameAudio.cs` 以 44.1 kHz 浮点合成缓冲播放引擎循环，并叠加进气/涡轮/路面/风噪、氮气、碰撞、检查点与 UI 提示音；程序化 `SynthCore` 仅作 bank 加载失败兜底。

导出版探针（`docs/evidence/v21/export-selftest-v21.out.log`）：

```text
[GameAudioProbe] apex-gt(rms=0.057,peak=0.275,freq=1895Hz,hf=0.07)
                 redwood-r5(rms=0.059,peak=0.318,freq=1765Hz,hf=0.06)
                 dune-t4(rms=0.066,peak=0.244,freq=1410Hz,hf=0.04)
                 neon-rs(rms=0.067,peak=0.295,freq=1477Hz,hf=0.04)
                 events(rms=0.068,peak=0.586) maxPairCorr=0.046 finite=yes hardClip=0 PASS
```

**背景音乐。** `GameMusic.cs` 加载 `assets/audio/music/` 三首 Scott Buckley CC-BY 4.0 曲目：

1. `Simulacra`
2. `Race The Sun`
3. `Terminus`

设置页可独立开关背景音乐、切歌与调整主音量；署名与来源记录在 `assets/audio/music/SOURCES.md` 与 `THIRD_PARTY_NOTICES.md`。

### 5.9 首页、设置与个人记录

- **首页：** `LobbyDesign.cs` / `LobbyDesignWidgets.cs` 实现赛事转播级界面：深空墨蓝摄影棚、3D 实车展厅、主题巨幕、半透明毛玻璃面板、左侧路线信息、底部 6 张等宽赛道卡、右侧 4 车列表与 5 条属性、顶部个人最佳记录条与设置入口。
- **设置：** `GameRoot` 设置面板提供主音量、天气预设、转向灵敏度、背景音乐开关、下一首、返回大厅、退出游戏；修改即时应用到 `GameAudio` / `GameMusic` / `WeatherSystem` / `VehiclePhysics` 并持久化。
- **个人记录：** `PlayerProfile.cs` 写入 `user://apex_profile.cfg`：
  - 官方图按赛道 ID 记录最佳用时、极速、最高分、最远里程、完赛次数与使用车辆；
  - 创意工坊按 `workshop-s{Seed}-t{Theme}-l{Length}` 独立分桶；
  - 未完赛（非无尽且未冲线）不写盘；
  - 冷启动/主菜单/暂停/结算页共享同一 profile。

### 5.10 自检与 QA

- `NativeSelfTest.cs`：验证 6 类赛道自动驾驶、闭环/终点规则、车辆 GLB 面数、物理转向/碰撞、氮气、DEM 山体、隧道、音频探针、存档探针、创意工坊 120 种子、城市净空与飞坡规则。
- `JumpRampAudit.cs`：以 `APEX_JUMP_AUDIT=1` 独立审计所有路线飞坡数量、可跳性与城市 `rampFreeCity=True`。
- `GameRootQaFlow.cs`：端到端模拟首页、设置、工坊重掷、暂停、重开同线路、返回大厅、完赛写档、新种子无 PB 且旧种子记录保留、退出进程。
- `TrackInspectionTour.cs` / `CityLapTour.cs`：按弧长站点输出多机位截图，配合净空几何审计排查穿模/压路。
- `CityTreeKit.cs` / `CityVisionPreview.cs` 的计时日志用于性能回归。

## 6. 构建、导出与验证

### 6.1 工具链

本机路径（可按环境替换）：

- .NET SDK：`D:\Tools\dotnet\dotnet.exe`（.NET 10）
- Godot 4.8 Mono 控制台：`D:\Tools\Godot\4.8-stable-mono\Godot_v4.8-stable_mono_win64\Godot_v4.8-stable_mono_win64_console.exe`
- Python 3.12（重新打包与音频重建）

### 6.2 构建与窗口导出

```powershell
$env:DOTNET_ROOT='D:\Tools\dotnet'
$env:PATH="D:\Tools\dotnet;$env:PATH"
$env:DOTNET_MULTILEVEL_LOOKUP='0'
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$env:MSBUILDDISABLENODEREUSE='1'
$env:NUGET_CERT_REVOCATION_MODE='offline'
$env:DOTNET_NUGET_SIGNATURE_VERIFICATION='false'

Set-Location 'D:\RACING GAME\engine\ApexOverflow'
& 'D:\Tools\dotnet\dotnet.exe' restore .\ApexOverflowNative.csproj --ignore-failed-sources --nologo
& 'D:\Tools\dotnet\dotnet.exe' build .\ApexOverflowNative.csproj -c Release --no-restore --nologo

$godot='D:\Tools\Godot\4.8-stable-mono\Godot_v4.8-stable_mono_win64\Godot_v4.8-stable_mono_win64_console.exe'
& $godot --path . --export-release 'Windows Desktop' 'D:/RACING GAME/release/godot/ApexOverflow.exe'

robocopy .\assets 'D:\RACING GAME\release\godot\assets' /MIR
if ($LASTEXITCODE -ge 8) { throw "asset sync failed: $LASTEXITCODE" }
```

注意：

- 导出必须使用窗口模式 Godot，Mono headless 导出会失败；
- 导出后核对 `release/godot/data_ApexOverflowNative_windows_x86_64/ApexOverflowNative.dll` 与项目 `.godot/mono/temp/bin/ExportRelease/win-x64/ApexOverflowNative.dll` 的时间戳/大小；
- `assets/` 同步是必要步骤，否则 `ApexOverflow.pck` 之外的 4K 天空、城市高模和音频会缺失。

### 6.3 重新烘焙城市树 LOD

仅在修改扫描树源或 LOD 参数后执行：

```powershell
$env:APEX_BAKE_TREE_LODS='1'
Set-Location 'D:\RACING GAME\engine\ApexOverflow'
& $godot --path . -- --track=neon-metropolis --screen=race --frames=1 "--screenshot=D:/RACING GAME/.tmp-bake.png"
Remove-Item Env:APEX_BAKE_TREE_LODS
robocopy .\assets 'D:\RACING GAME\release\godot\assets' /MIR
```

烘焙完成后**必须移除** `APEX_BAKE_TREE_LODS`；否则每次启动都会重算 LOD。产物在 `assets/models/city_trees_scan/baked/`，随后重新导出并重打完整包。

### 6.4 自检与性能复现

```powershell
$exe='D:\RACING GAME\release\godot\ApexOverflow.exe'

# 导出版自检
$p=Start-Process -FilePath $exe -ArgumentList @('--headless','--','--selftest') -Wait -PassThru -WindowStyle Hidden

# 飞坡专项
$env:APEX_JUMP_AUDIT='1'
$q=Start-Process -FilePath $exe -ArgumentList @('--headless','--','--selftest') -Wait -PassThru -WindowStyle Hidden
Remove-Item Env:APEX_JUMP_AUDIT

# 云湾都会性能与截图（必须可见窗口，避免后台降频）
$r=Start-Process -FilePath $exe -ArgumentList @('--','--track=neon-metropolis','--screen=race','--vehicle=apex-gt','--frames=90','--screenshot=D:/city-v21.png') -PassThru
$r.WaitForExit()
# 自动行驶版追加 --auto，帧数 240
```

### 6.5 完整包重新打包

```powershell
python 'D:\RACING GAME\tools\package_native_zip.py'
```

脚本从 `engine/ApexOverflow`、`release/godot`、`docs/`、`tools/` 与根目录说明文档生成 `release/APEX-OVERFLOW-v1.0-win64.zip`，并对 zip 执行 CRC 全量检查和必含/禁止项检查。

## 7. 数据流与关键接口

```text
PlayerProfile (设置/存档)
        │
        ▼
GameData (TrackDef / VehicleDef / ThemeStyle)
        │
        ├─ TrackRoute / WorkshopRoute ──► 路线采样与空间投影
        │                                  │
        │                                  ├─ RaceWorld（通用主题/中景/飞坡/隧道/人群）
        │                                  └─ CityVisionPreview + CityVisionBuildings（云湾都会）
        │
        ├─ VehiclePhysics ◄── 路线/障碍/飞坡/输入
        │        │
        │        ├─ VehicleVisual（GLB 车模同步）
        │        ├─ GameAudio（APAB bank + 事件合成）
        │        ├─ GameMusic（BGM 独立开关）
        │        └─ GameRoot HUD / TrackMinimap / 结算
        │
        └─ 完赛 → PlayerProfile.RecordRun → user://apex_profile.cfg
```

关键约束：

- 通用路线与城市路线共享同一 `TrackRoute` 投影、车辆物理和天气/道路接口；城市只替换建筑/树/街具构建与净空审计。
- 云湾都会通过 `RoutePolylineClearance` + 禁建栅格 + 实际 AABB 树冠包络做三重净空保护，禁止支路、标线、铺装与路边构件压入主行车道。
- 创意工坊路线生成后写回当前 `TrackDef`，视觉主题随 `TrackDef.Theme` 选择对应高模管线；重开/再来一次保留当前种子，重掷才生成新种子。
- `PlayerProfile.RecordKey` 在工坊模式必须包含 seed/theme/length，避免不同随机线路互相覆盖记录。

## 8. 验收矩阵（v21）

| 验证项 | 结果 | 证据 |
| --- | --- | --- |
| 源码迁移后构建 | 0 warning / 0 error | `docs/evidence/v21/build-release-v21.log` |
| 窗口导出 | 成功，`[ DONE ] savepack` | `docs/evidence/v21/export-release-v21.log` |
| 导出版自检 | `RESULT PASS failures=0`，退出码 0 | `docs/evidence/v21/export-selftest-v21.out.log` |
| 云湾都会静止性能 | `avgFrameMs=47.4`，`totalAvgFrameMs=43.6`，90 帧（同版前一轮 45.7 / 41.7） | `docs/evidence/v21/perf-city-v21.log`、`perf-city-v21-preclean.log` |
| 云湾都会自动行驶 | `avgFrameMs=43.9`，`totalAvgFrameMs=40.2`，240 帧（最终裁减前一轮） | `docs/evidence/v21/perf-city-auto-v21.log` |
| 资源同步 | 457 / 457 文件，1,160,060,816 / 1,160,060,816 字节 | 工程 `assets/` 与 `release/godot/assets/` |
| v20 全流程 QA、飞坡、城市/工坊巡检 | `pass=101 fail=0`、`JumpAudit PASS`、576/576 截图与四项净空 PASS | `docs/evidence/v20/`、`docs/ACCEPTANCE.md` |
| 完整包 | zip CRC 通过，必含项齐全，禁止项为空 | `tools/package_native_zip.py` 输出 |

## 9. 已知边界与维护注意事项

1. 性能验证仅覆盖 RTX 4060 Laptop + Vulkan Forward+，未覆盖低配 GPU、不同驱动或长时间热稳定曲线。
2. 云湾都会沿街立面仍有模块化组合重复；当前重点是高模资产、树列密度、建筑体量变化、净空和性能，不等同于 AAA 手工建模上限。
3. 城市路肩/人行道存在带高差的几何衔接；多机位与四项净空审计未见压入主行车道或闪烁，但不宣称数学意义上的绝对零共面。
4. 部分第三方 glTF 触发 Godot 的 UV 通道差异警告（回退到 base-color UV），自检输出中为已知非阻塞提示；2026-12-20 导出版自检 `errors=0`。
5. 音频已通过波形、峰值、频谱、相关性、循环接缝、四车运行时探针与完整自动试听日志检查，但客观指标不能替代玩家在具体耳机/音响上的主观听感确认。
6. 历史设计调研文档中若出现 `src/`、`public/`、`native-engine/`、`.collab/` 等路径，属于对应轮次的历史记录；当前可执行路径以本文与 `docs/README.md` 为准。

