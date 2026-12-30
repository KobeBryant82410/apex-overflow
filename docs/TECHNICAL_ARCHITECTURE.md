# APEX OVERFLOW 技术架构文档

> 适用版本：Godot 4.8 Mono 原生 Windows 版 v23（2026-12-26）  
> 交付对象：`release/godot/ApexOverflow.exe` 与桌面快捷方式  
> 当前核心源码：`engine/ApexOverflow/`  
> 验收状态：构建 0 warning / 0 error；自检 `RESULT PASS failures=0`；联机双进程 `NetworkQa PASS`。  
> 第三方许可：[THIRD_PARTY_NOTICES.md](../THIRD_PARTY_NOTICES.md)

## 1. 项目定位

APEX OVERFLOW 是一款可离线运行并支持局域网联机的 Windows 桌面高模竞速游戏：包含 5 条官方路线、1 个创意工坊随机路线入口、默认 5 台 + 隐藏 1 台共 6 台高模跑车（隐藏款为 900 HP McLaren P1，标定极速 331 km/h）、每主题 3 套天气、0–3 名可配置 AI 陪跑、双人同步房间、可持久化个人最佳与设置、三首 CC-BY 4.0 配乐及两首用户本地导入曲目，以及完整街机半模拟驾驶循环。

当前运行时完全基于 **Godot 4.8 Mono + C#（.NET 10）+ Vulkan Forward+**，不再加载浏览器、WebView2、Node.js、Electron 或在线资源。历史 Three.js / Rapier 网页版源码已从当前工作树移除，仅保留在 Git 历史与早期 `v1.0.0` Release 中。项目按正式交付要求精简文档：设计调研、专项审计、过程证据与验证截图均已清理，仓库只保留本技术架构文档、根目录说明与第三方许可。

## 2. 技术栈与基线

| 层次 | 技术 / 配置 |
| --- | --- |
| 引擎 | Godot 4.8 stable Mono，Forward+（Vulkan 1.3） |
| 语言 | C# 12 / `net10.0`，`Nullable=enable` |
| 窗口基线 | 1600×900，`canvas_items` 拉伸 |
| 目标平台 | Windows x64，自包含 .NET 10 运行时随 Godot 导出 |
| 渲染 | 4K Pure Sky 全景天空、PBR 道路/地形/山体/建筑着色器、SSR/湿膜、分层雨幕、雾与曝光联动 |
| 物理 | 自研确定性路线空间车辆动力学（非第三方刚体库） |
| 音频 | C# 原生 44.1 kHz 浮点混音 + 六车独立引擎音色（3 套 APAB v1 采样库 + 3 套合成 profile）+ 五首 MP3 背景音乐（主页固定首曲、关卡内循环选中曲目） |
| 数据持久化 | Godot `ConfigFile`，默认 `user://apex_profile.cfg`，可用 `APEX_PROFILE_PATH` 重定向做冷启动 QA |
| 离线能力 | 全部资源位于 `res://assets` 或导出目录；无联网请求、无遥测 |

本机验证环境为 **NVIDIA GeForce RTX 4060 Laptop GPU + Vulkan Forward+**。未做低配 GPU 的帧率基准；当前性能结论只覆盖该验证环境。

## 3. 仓库目录与职责

```text
D:\Horizons\
├─ README.md                         # 玩家入口、功能总览与当前验收摘要
├─ PACKAGE-INFO.md                   # 完整包交付说明与验收摘要
├─ THIRD_PARTY_NOTICES.md            # 第三方资产与许可证
├─ 启动游戏.bat                      # 启动 release/godot/Horizons.exe
├─ engine/                           # 引擎仓库（Git 跟踪，仅源码、场景与工具）
│  └─ ApexOverflow/                  # Godot 4.8 Mono C# 工程
│     ├─ project.godot               # 主场景、渲染与程序集设置
│     ├─ export_presets.cfg          # Windows Desktop 导出预设
│     ├─ scenes/                     # Main.tscn 等场景
│     ├─ scripts/                    # 核心引擎、路线、物理、渲染、音频、UI、QA
│     └─ tools/                      # 引擎音频重建工具与音频源采样
├─ art_sources/                      # 离线资源源文件仓库（Git 跟踪）
│  └─ hongkong_facades/              # 香港外墙 PBR 材质源文件、贴图与烘焙台账
├─ docs/                             # 说明、SOP、许可证说明与验收截图（Git 跟踪）
│  ├─ README.md                      # 文档与截图索引
│  ├─ TECHNICAL_ARCHITECTURE.md      # 当前技术架构
│  ├─ COLLABORATION.md               # 协作与提交流程
│  ├─ archive/                       # 历史审计存档
│  └─ screenshots/                   # 当前发布说明使用的界面/场景验收截图
├─ tools/                            # 构建、烘焙、审计与打包脚本（Git 跟踪）
│  ├─ README.md                      # 工具索引
│  ├─ build_*.py / hongkong_*.py     # 城市数据生成与烘焙工具
│  ├─ package_native_zip.py          # 生成自包含 Windows 完整包
│  └─ create_desktop_shortcut.ps1    # 创建桌面与 Games 快捷方式
├─ release/                          # 本地运行版、运行时资源库与完整包（Git 忽略）
│  └─ godot/assets/                  # 唯一运行时资源库，随游戏一起分发
├─ logs/                             # 本地日志、证据台账与原始数据缓存（Git 忽略）
└─ .tools/                           # 本机离线烘焙工具环境（Git 忽略）
```

### 3.1 运行时资产规模

运行时资源统一存放在 `release/godot/assets/`，不纳入 Git，也不在 `engine/` 内保留第二份过期副本。从源码重建前，按根目录 README 把该目录临时复制到 `engine/ApexOverflow/assets/`。

| 资产目录 | 文件数 | 字节数 |
| --- | ---: | ---: |
| `models/` | 1,269 | 2,279,029,621 |
| `nature/` | 220 | 445,505,527 |
| `crowd/` | 186 | 166,084,596 |
| `sky/` | 9 | 75,745,769 |
| `audio/` | 15 | 45,631,889 |
| `fonts/` | 13 | 26,448,355 |
| `materials/` | 25 | 20,049,348 |
| `ui/` | 25 | 4,605,938 |
| `ai/` | 1 | 1,571 |
| **合计** | **1,763** | **3,063,102,614（约 2.85 GiB）** |

当前运行时只保留全精度扫描源 `.gltf` / `.bin` / 贴图，并在运行期由同一网格生成纯几何 LOD。旧 `assets/models/city_trees_scan/baked/`、`bake_tree_impostors.gd`、`impostor.png` 与 `impostor.json` 均已移除，打包器也将这些低模/替身路径列为禁止项。

Git 仓库不跟踪约 2.85 GB 的运行时资产与 `release/`，避免超过 GitHub 单文件限制；仓库只跟踪引擎源码、构建工具、文档与约 44 MB 的离线资源源文件，完整运行 payload 通过完整 zip 与 GitHub Release 分发。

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

**系统托盘（v22）。** 常规窗口启动时 `GameRoot.InitializeTray()` 通过 `DisplayServer.CreateStatusIndicator` 创建托盘图标，并在平台支持时用 `NativeMenu` 建立原生右键菜单（“显示主窗口” / “退出游戏”）。`_Notification(NotificationWMCloseRequest)` 在可用时调用 `MinimizeToTray()`：若正在比赛则先暂停、静音动力音频并保存 `PlayerProfile`，再隐藏窗口；左键托盘图标调用 `RestoreFromTray()` 恢复并聚焦窗口，右键菜单“退出游戏”与设置页退出按钮统一走 `QuitGame()`，清理托盘、保存存档后以退出码 0 结束进程。自动化截图与 `--frames` 路径不初始化托盘，避免干扰离屏/定时退出。

### 4.3 CLI / 环境变量

命令格式：`ApexOverflow.exe --headless -- --selftest` 或 `ApexOverflow.exe -- --track=neon-metropolis --auto`。

| 参数 | 作用 |
| --- | --- |
| `--selftest` | 无界面运行路线、车辆、物理、音频、存档、城市与工坊自检 |
| `--track=<id>` | `apex-grand` / `redwood-rally` / `dune-canyon` / `neon-metropolis` / `endless-horizon` / `workshop` |
| `--vehicle=<id>` | `apex-gt` / `redwood-r5` / `c7-grand-sport` / `neon-rs` / `camaro-ls` |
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

`GameData` 集中定义 5 台载具、5 条官方路线 + 创意工坊入口卡、主题样式与随机工坊参数。大厅共显示 6 张赛道卡；其中 `workshop` 是“每次生成不同世界”的入口，不固定对应单一几何。

| 赛道 ID | 展示名 | 长度 / 形态 | 主题 | 自动驾驶自检 |
| --- | --- | --- | --- | --- |
| `apex-grand` | 天脊大奖赛环线 | 24.0 km 闭环 | Alpine 雪峰高原 | 756.1 s |
| `redwood-rally` | 赤杉拉力赛段 | 26.0 km 开放点对点 | Redwood 红木雨林 | 520.3 s |
| `dune-canyon` | 落日峡谷冲刺 | 23.5 km 闭环 | Dune 赤漠峡谷 | 665.6–669.4 s |
| `neon-metropolis` | 云湾都会环线 | 18.6 km 闭环 | City 云湾都会 | 652.9 s |
| `endless-horizon` | 无尽地平线 | 42.0 km 开放向前 | 云湾九章（9 个写实片区） | Camaro 752.7 s 完赛，余油 133.5 L |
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
4. **行道树：** `CityTreeKit` 从 Poly Haven 扫描树预烘焙显式 LOD，并按来源、空间格、距离带建立分块 `MultiMesh`；种树前用真实水平包络做净空裁剪（`canopyRoadMargin = 0.85 m`）。v22 在运行时把中远景叶层替换为同源烘焙的正/侧双面树冠替身，同时保留原生扫描枝干/树皮表面，避免树冠在 LOD 切换后消失。
5. **道路净空审计：** 街具、树冠、检查门与地面层四类对象做最小净距与 `violations` 统计；官方城市与工坊城市均要求 `violations=0`。
6. **提交与统计：** 输出 `[CloudBayCity] race-ready buildings=... blocks=... trees=... towers=... streetfront=... crowns=...`，用于回归与性能对比。

城市对象统计（自检与日志一致）：

- 官方 `neon-metropolis`：8,439 栋建筑体块、1,727 街区、17,244 棵树、703 座塔体、6,201 段沿街立面、511 个树冠组；
- 工坊 City（seed 7701）：13,105 栋建筑体块、2,675 街区、22,953 棵树、675 座塔体、6,201 段沿街立面、484 个树冠组；
- 净空审计（官方 / 工坊）：街具最小边缘 1.13 m / 1.16 m，树冠最小边缘 0.85 m / 0.85 m，检查门最小边缘 4.43 m / 4.43 m，地面层最小中心距 23.84 m / 22.90 m，四项 `violations=0`。

### 5.5 云湾都会树木渲染结构（v23 当前实现与历史演进）

**当前实现（v23）。** `CityTreeKit.cs` 只从全精度扫描网格生成纯几何 LOD：运行期调用 `GenerateLods(24f, 60f)`，将 L2–L4 压实为显式 `ArrayMesh`，任何低于 10,000 三角面的档位或叶片不足的档位都会回退到仍有完整叶冠的同源高面数档；纸片替身与独立低模烘焙目录为 0。`Hero / Street / Far` 各档共享空间格中心，通过交叉渐隐带与逐实例淡入淡出切换，消除高速行驶时的整块闪烁。以下 v21/v22 记录仅保留为性能事故与方案演进背景。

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

原生生化 LOD 的三角面数（`meta.json` / 日志口径）：

| 源扫描树 | L0 全精度 | L1 | L2 | L3 | L4 | L5 |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| `tree_small_02` | 2,062,487 | 880,426 | 419,651 | 178,506 | 15,359 | 2,499 |
| `fir_sapling_medium` | 685,046 | 168,883 | 83,828 | 6,602 | 2,767 | 1,024 |

历史 v21 曾默认读取预烘焙目录；v23 已删除该目录与 `APEX_BAKE_TREE_LODS` 离线路径，所有档位均在运行期由同源全精度网格生成。冷杉 L3 保留完整针叶的 L2 几何，阔叶树叶片不足的档位同样回退到高面数完整叶冠。

#### 5.5.3 距离分档与分块 MultiMesh

`BuildLayered(...)` 按 `(来源资产, 空间格 X/Z)` 分桶；同树种各档使用一致的 96 m 格中心（Far 为 192 m），每个距离带独立建立 `MultiMeshInstance3D`，设置重叠的 `VisibilityRangeBegin/End`、边距以及 `VisibilityRangeFadeMode.Self` 逐实例渐隐：

| 分组 | 0–近距 | 中距 | 远距 | 最远 |
| --- | --- | --- | --- | --- |
| Hero | L2，0–68 m，投影 | L3，68–190 m | L4，190–440 m | — |
| Street | L3，0–52 m，投影 | L4，52–340 m | — | — |
| Far | L3，0–175 m | L4，175–420 m | — | — |

各档网格均为同源纯几何高面数档，不使用纸片 impostor。城市整体还受 `SceneStreamingDirector` 的前方 140 m / 空间 90 m 显隐迟滞保护，避免分块边界来回切换。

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
| **v21 最终导出静止 90 帧（复核）** | **47.4 ms/帧**，后半段 43.6 ms | 进程总耗时约 15 s |
| 同版裁减后静止 90 帧（前一轮） | 45.7 ms/帧，后半段 41.7 ms | 进程总耗时约 14.8 s |
| v21 自动行驶 240 帧（最终裁减前一轮） | **43.9 ms/帧**，后半段 40.2 ms | 进程总耗时约 20.6 s |

收益约 **27 倍**（1260.6 → 47.4 ms/帧；同版两轮 45.7–47.4 ms/帧）。该结论为本机可见窗口测量；Windows 隐藏窗口会被后台降频，不能用于帧耗判断。

#### 5.5.6 v22 中后段树冠完整性修复（历史，v23 已替换为纯几何方案）

**事故现象。** v21 的性能修复后，云湾都会跑至约 8.7% 里程（约 `s=1620 m`）及更远路段，部分行道树只剩枝干、没有叶片；起始路段正常。

**根因。** Godot `ImporterMesh.GenerateLods(24f, 60f)` 对由大量独立叶片面片组成的扫描树简化过猛。`tree_small_02` 原始 2,062,487 面，原生 L4 仅剩约 7% 叶片面积，L5 不足 1%；这些面数看似仍为万级/千级，但保留下来的主要是枝干而非叶冠。冷杉 `fir_sapling_medium` 的针叶簇同样在 L3 之后被显著压塌。因此问题不是树没被绘制，而是远档几何丢失了叶片表面。

**修复。**

1. **保留近景扫描高模：** `ApplySpeciesLodPolicy` 让冷杉中景 L3 直接复用保有约 8.1 万面针叶的 L2；Street 近档使用 L3，避免行车镜头附近出现稀疏树冠。
2. **同源树冠替身烘焙：** 新增 `tools/bake_tree_impostors.gd`，在 Godot `SubViewport` 中仅加载同一棵扫描树的叶片面材质，渲染 512×512 正面与侧面，再拼为 1024×512 透明图集 `impostor.png`，并用 `impostor.json` 记录中心与尺寸。该过程不借用其他低模树，也不改变碰撞/净空包络。
3. **混合 L4/L5：** `CityTreeKit.ApplyDisplayLods()` 调用 `BuildHybridLod()`，保留原生 L4/L5 中非叶片表面（枝干、树皮及对应材质），跳过被压塌的叶片 surface，改为加入两片交叉的树冠替身（正/侧各 1 quad，共 4 个三角形）。运行时替身采用 `AlphaScissor` + `AlphaToCoverage`、关闭背面剔除的无光照材质，由原叶片颜色贴图保持树冠轮廓与色彩。
4. **安全回退：** 若 `impostor.png` 缺失、解码失败或混合网格构建失败，则 L4/L5 直接复用仍有完整叶片的 L3，绝不回退到原生只剩枝干的 L4/L5；加载日志以 `impostor=yes` 或 `impostor=fallback-L3` 标记。
5. **自检门禁：** `CityTreeKit.RunProbe()` 逐棵检查表面数、完整扫描面数、近景叶片三角面数（门槛 50,000）以及 L4/L5 是否带有 `foliage_impostor` 表面，并计入 `NativeSelfTest`。

v22 导出版自检结果：

```text
[ApexSelfTest] CITY_TREE_PROBE assets=8 fullScanTris=10,990,132 impostors=8 PASS
[ApexSelfTest] RESULT PASS failures=0
```

独立导出版复核沿官方云湾都会路线在 `s=0 / 1620 / 4650 / 9300 / 13950 m`（0% / 8.7% / 25% / 50% / 75%）实拍，五处树冠均完整；对应平均帧耗约 26–61 ms（RTX 4060 Laptop / Vulkan Forward+，可见窗口）。修复后街景近景仍显示真实扫描叶片，中远景由同源替身维持密集叶冠，同时保持 v21 的分块距离带性能结构。

### 5.6 车辆物理与视觉

**物理。** `VehiclePhysics.cs` 为路线空间确定性街机/半模拟模型：

- 纵向油门、刹车、倒车、阻力与燃油消耗；
- 横向抓地、手刹漂移、速度敏感转向与转向输入平滑；
- 坡度重力、越野路面抓地/滚阻、护栏横向约束；
- 障碍物扫掠、飞坡抛台高度/坡度、腾空与落地；
- 纯追踪 `AutoPilot()` 用于演示、截图与回归。

无尽模式采用 `RaceRules.EndlessFuelMultiplier = 2f` 双倍油箱，保障车辆可完成 42 km 全程；自检要求自动驾驶必须完赛且余油高于 0.5 L。Camaro LS-DC 实测 752.7 s 完赛、余油 133.53 L。

**视觉。** `VehicleModel.cs` 用 `GLTFDocument` 运行期加载高模 GLB：

| 载具 ID | 模型 | 三角面 |
| --- | --- | ---: |
| `apex-gt` | Ferrari 458 Italia | 358,788 |
| `redwood-r5` | Audi 90 quattro GTO | 199,748 |
| `c7-grand-sport` | Corvette C7 Grand Sport | 1,070,389 |
| `neon-rs` | Toyota GR Supra A90 | 1,443,726 |
| `camaro-ls` | Camaro LS-DC | 627,042 |
| `mclaren-p1` | McLaren P1 900HP（隐藏车辆；231,449 面；`ModelYawRad = π` 修正车头朝前） | 231,449 |

上述 6 款为项目最初的核心车型；v23 Gallery 扩展后总目录共 22 款（21 款可见 + 隐藏 McLaren P1），新增 720S、Veneno、Agera、Zonda C12、SLR McLaren、Corvette C8、Vulcan、RX-7、R8 与 M3 E46 等 16 款 Gallery 高模车，并支持首页 6 槽自由编组。`ModelYawRad`、归一化与材质配置修复了各车朝向和观感；所有车辆运行期加载全精度 GLB，由 `VehicleVisual` 统一完成朝向、落地、材质与渲染；`GameData.VehicleDef` 独立定义车体碰撞尺寸与物理参数。

**Gallery 与高模缩略图。** `GalleryDesign.cs` 在大厅顶部提供独立 `Gallery 图鉴 · 22` 入口（不再放在设置内）。卡片与 6 槽编组使用 `assets/ui/gallery_thumbs/<vehicle-id>.png` 的真实 GLB 离屏渲染图（640×360、透明背景、MSAA 4×、聚光布光与接触阴影），由 `--generate-gallery-thumbs` 统一生成；仅在缩略图缺失时才退回程序化线稿。`VehicleModel.cs` 的 GLB 模板缓存按 LRU 限制为 3 套，并在展示模式下隐藏模型自带的展示底座材质。

### 5.7 天空、天气与道路材质

- **天空：** `SkyAtmosphere.cs` 使用 4 张 Poly Haven CC0 Pure Sky 4K HDR（clear / sunset / overcast / night），天空 shader 按太阳方向、主题色、天气与暖度重新打光并混合；`FogSkyAffect` 固定低值 0.025，避免 HDR 天空被雾洗平。
- **天气：** `WeatherSystem.cs` 为 Alpine / Redwood / Dune / City 各定义 3 套预设（云覆盖、云速、雾、雨、日照、曝光、暖度等）；`WeatherFx.cs` 叠加三层 GPU 雨幕（约 2340 粒子）、湿膜/积水/涟漪与 SSR 联动。
- **道路与地形：** `SurfaceMaterials.cs` 提供共享空间 shader 工厂；`RoadDetailMaterial.cs` / `RoadMarkingMaterial.cs` 生成路面细节与标线；`RoadsideKit.cs`、`MidgroundKit.cs` 管理路侧与中景。
- **山体：** `DemMountainKit.cs` 装配 4 座 DEM 高度场山体，每座 164,673 顶点 / 327,680 三角面，带烘焙 PBR 贴图与 `meta.json` 溯源。

### 5.8 音频与背景音乐

**引擎声。** 当前生成器为 `engine/ApexOverflow/tools/rebuild_engine_banks.py`，输入为 `engine/ApexOverflow/tools/audio-sources/` 中 7 段 CC0 Freesound 实录采样，输出 `assets/audio/engines/*.gab.gz` 与 `manifest.json`。构建流程包括稳态 RPM 锚点选取、音高拉平、整周期截取、抗混叠重采样、共同点火相位旋转与首尾交叉淡化。第一代生成器 `render_engine_audio_bank.py` 与 `.cjs` 已归档到 `engine/ApexOverflow/tools/legacy/`，仅保留用于溯源，不应再运行。

`EngineSampleBank.cs` 解析 APAB v1；`GameAudio.cs` 以 44.1 kHz 浮点合成缓冲播放引擎循环，并叠加进气/涡轮/路面/风噪、氮气、碰撞、检查点与 UI 提示音。Ferrari/Audi/GR Supra 使用采样 bank，C7、Camaro 与 McLaren P1 使用独立调校的 `SynthCore` profile（同时作为 bank 加载失败兜底）。

导出版探针（v23 六车，含隐藏 McLaren P1）：

```text
[GameAudioProbe] apex-gt(rms=0.057,peak=0.275,freq=1895Hz,hf=0.07)
                 redwood-r5(rms=0.059,peak=0.318,freq=1765Hz,hf=0.06)
                 c7-grand-sport(rms=0.077,peak=0.280,freq=1737Hz,hf=0.06)
                 neon-rs(rms=0.067,peak=0.295,freq=1477Hz,hf=0.04)
                 camaro-ls(rms=0.074,peak=0.275,freq=1765Hz,hf=0.06)
                 events(rms=0.068,peak=0.586) maxPairCorr=0.099 finite=yes hardClip=0 worstPeak=0.318 PASS
```

**背景音乐。** `GameMusic.cs` 加载 `assets/audio/music/` 五首曲目；默认配乐增益已提高，并由总音量 × 背景音乐独立音量共同控制：

1. `Simulacra`
2. `Race The Sun`
3. `Terminus`
4. `皇后大道东`（由用户本地 `皇后大道东.mp4` 仅提取音轨转码为 256 kb/s MP3；未另行声明再分发许可）
5. `侏儒之歌`（由用户本地 `侏儒之歌.mp3` 导入；用户本地提供）

前三首为 Scott Buckley CC-BY 4.0。主页固定循环第一首纯音乐 `Simulacra`；设置页用滚轮选择目标曲目，不打断主页音乐，发车后加载并循环设置页选定的曲目。`AudioStreamMP3.Loop = true` 在持续游玩时保持同曲循环，不随机跳歌。来源记录在 `assets/audio/music/SOURCES.md` 与 `THIRD_PARTY_NOTICES.md`。

### 5.9 首页、设置与个人记录

- **首页：** `LobbyDesign.cs` / `LobbyDesignWidgets.cs` 实现深空墨蓝摄影棚与 3D 实车展台：v23 统一顶部停靠栏（含独立 `Gallery 图鉴 · 22`、`联机对战`、`设置 · O`）、缩小字号、右侧 6 槽可编辑车库列表与详情独立分区、移除发虚的 3D 标题重影；展台增强清漆层、车漆饱和/明度、正面柔光与色彩校正。Gallery 负责在 22 款目录与首页 6 槽之间替换/对调编组并持久化。
- **设置：** `GameRoot` 设置面板提供总音量、背景音乐独立音量、天气预设、转向灵敏度、背景音乐开关与滚轮切歌、AI 陪跑 0–3 名、按车辆映射陪跑策略、AI 极速增幅 0%–10%、道具模式、隐藏车辆解锁、返回大厅、退出游戏；选项型控件采用滚轮/翻页卡片降低误触和生硬感，修改即时应用到 `GameAudio` / `GameMusic` / `WeatherSystem` / `VehiclePhysics` 并持久化。
- **个人记录：** `PlayerProfile.cs` 写入 `user://apex_profile.cfg`：
  - 官方图按赛道 ID 记录最佳用时、极速、最高分、最远里程、完赛次数与使用车辆；
  - 创意工坊按 `workshop-s{Seed}-t{Theme}-l{Length}` 独立分桶；
  - 未完赛（非无尽且未冲线）不写盘；
  - 冷启动/主菜单/暂停/结算页共享同一 profile。
- **系统托盘与退出：** 关闭窗口默认隐藏到托盘；托盘初始化失败时自动退回直接退出，保证不会出现无法关闭的窗口。比赛中隐藏会暂停并写档，显式退出统一保存存档并清理托盘资源。

### 5.9.1 AI 陪跑与联机

- `AiCompanion.cs` 生成 0–3 名陪跑车手，策略精简为 `attack`（激烈超车）与 `pace`（稳健陪跑）两种（旧存档的 `defend / rain / drift` 自动映射）；策略按玩家所选车辆存入 `PlayerProfile`。设置页 `AiSpeedBoostSlider` 可将 AI 极速增幅在 `0%–10%` 间拖动调整（默认 10%，0% 即不增加极速）并持久化到 `ai_speed_boost`，`RaceOpponent.AiTopSpeedMultiplierFor` 将其映射为 `1.00–1.10`（联机玩家对手仍为 `1.0`）。`AiTrafficAdvisor.cs` 中激烈超车分支调用 `AiOvertakePolicy.cs` 的 16 特征 × 6 动作线性策略（Follow / PassLeft / PassRight / Surge / FlatOut / Apex 高速过弯），并配合训练与实战共用的 `ComputeAttackDrive` 激进速度控制器（动作为弯心横向 G 预算与直线极速目标倍率，消除通用 `AutoPilot` 的 0.25 死区油门、0.62 倍刹车距离保守余量与 `IsWorld` 16 m/s² 横向 G 上限）。训练目标为纯物理全程均速 `MeanKph`：不设碰撞、护栏或越野罚分（碰撞仅通过真实物理掉速自然影响适应度），策略层移除碰撞避让安全拦截与收油让行（仅保留道路边界约束），弯道均速单独统计用于观测。训练器 `AiOvertakeTrainer.cs` 在 6 条赛道（含苏黎世/日内瓦）上以 55% 弯道入口起步、2–5 辆带变线扰动的 0.70–0.96 节奏对手、5 款陪跑车型构造场景，用多核 `Parallel.For` 并行执行 32 轮 × 56 候选的 CEM 策略搜索，按 192 场景验证集最优检查点选权（已有同维权重 JSON 时自动热启动续训，近距正前方被堵状态启用 PassLeft/PassRight 选侧动作掩码）。权重输出到 `assets/ai/overtake_policy.json` 并同步烘焙至 `AiOvertakePolicy.Baked.cs`（旧长度参数 JSON 自动忽略回退）。混合技术赛道留存测试集（与旧逻辑同场景）：均速 157.60→189.43 km/h、弯道均速 118.85→157.11 km/h、超车率 37.9%→96.8%；无尽公路带车流 32 场景均速 223.42→258.86 km/h（纯公路标定均速 261.8 km/h、高速区间均速 270.7 km/h）。受发夹弯与直角弯物理曲率限制，混合技术赛道全程均速物理上限约 190–211 km/h，260 km/h 级别均速对应高速公路/直道工况。重训命令：`Horizons.exe --headless -- --train-ai-overtake --rounds=32 --episodes=192 --out=绝对路径.json --bake-cs=绝对路径.cs`；快速 AI 自检：`Horizons.exe --headless -- --probe-ai`。
- 单机 AI 发车前执行 3 秒倒计时；`_soloLaunchCounting` 期间玩家、AI、物理与比赛计时全部冻结，倒计时结束后统一发车。
- `NetworkRaceSession.cs` 通过邀请码/ENet 建立双人房间；房主修改地图、天气与房主车辆，客人只修改自己的车辆并实时同步。
- 双方场景载入完成后才发送/接收同步倒计时；`NetworkRaceOverlay.cs` 显示顶部状态卡与圆盘倒计时（3/2/1/GO），归零前物理、AI 与计时冻结。联机质检由 `WorldNetworkQa` 验证握手、输入/快照、碰撞复制与误差阈值。
- 多车对局（AI 陪跑或联机）时 HUD 为实时排名列表：`HudStandingsBridge.cs` 汇总玩家与对手进度/完赛时间并计算相对领跑者的米数差，`HudStandingsWidget.cs` 显示名次、用时/状态与每行“领跑 / 落后 N m”，并高亮主人公视角所在行。

### 5.9.2 云湾九章与渲染闭环

- `CloudBayDistricts.cs` 定义 9 个概念不重样的写实云湾片区（晨曦老城至暮色空港等），无尽模式只使用写实云湾语义，不再混入霓虹城市或雪山/荒漠远景。
- `RaceRules.EndlessFuelMultiplier = 2f` 提高无尽油箱；`RaceWorld.BuildCity` 将街墙、招牌、街具按约 240 m 流式分块并挂入 `SceneStreamingDirector`，1350 m 预载进入目视范围，避免“开到才出现”。
- `SceneLayerPolicy` / `SceneClosureAudit` 对全图 36 点做近/中/远闭环抽样，检查岩石双面、几何覆盖、流式块与可见窗口；六条路线自检 `oneSidedRock=0`、`unmanagedRange=0`、`windowViolations=0`。

### 5.10 自检与 QA

- `NativeSelfTest.cs`：验证 6 类赛道自动驾驶、闭环/终点规则、车辆 GLB 面数、物理转向/碰撞、手动氮气、飞坡/路块 `5s/6s` 氮气联动、DEM 山体、隧道、音频探针、存档探针、创意工坊 120 种子、城市净空与 `CITY_TREE_PROBE`（全精度扫描面数、纯几何高面数 LOD、零纸片替身）。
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

Set-Location 'D:\APEX OVERFLOW 轻量版\engine\ApexOverflow'
& 'D:\Tools\dotnet\dotnet.exe' restore .\ApexOverflowNative.csproj --ignore-failed-sources --nologo
& 'D:\Tools\dotnet\dotnet.exe' build .\ApexOverflowNative.csproj -c Release --no-restore --nologo

$godot='D:\Tools\Godot\4.8-stable-mono\Godot_v4.8-stable_mono_win64\Godot_v4.8-stable_mono_win64_console.exe'
& $godot --path . --export-release 'Windows Desktop' 'D:/APEX OVERFLOW 轻量版/release/godot/ApexOverflow.exe'

robocopy .\assets 'D:\APEX OVERFLOW 轻量版\release\godot\assets' /MIR
if ($LASTEXITCODE -ge 8) { throw "asset sync failed: $LASTEXITCODE" }
```

注意：

- 导出必须使用窗口模式 Godot，Mono headless 导出会失败；
- 导出后核对 `release/godot/data_ApexOverflowNative_windows_x86_64/ApexOverflowNative.dll` 与项目 `.godot/mono/temp/bin/ExportRelease/win-x64/ApexOverflowNative.dll` 的时间戳/大小；
- `assets/` 同步是必要步骤，否则 `ApexOverflow.pck` 之外的 4K 天空、城市高模和音频会缺失。

### 6.3 城市树与高模场景资源更新

当前没有离线树木烘焙或树冠替身生成步骤。修改扫描树源或几何 LOD 策略后，直接运行 `--selftest` 确认 `CITY_TREE_PROBE ... paperCards=0 PASS`，再重新进行 .NET Release 构建、Godot 导出、手动同步 `ApexOverflowNative.dll` / `.pdb`，最后更新桌面快捷方式。

运行时镜像 `release/godot/assets/` 必须保留全精度 `.gltf` / `.bin` / 贴图；若出现 `assets/models/city_trees_scan/baked/`、`impostor.png`、`impostor.json` 或 `tools/bake_tree_impostors.gd`，说明混入了已废弃的低模/替身产物，应删除后重新导出。

### 6.4 自检与性能复现

```powershell
$exe='D:\APEX OVERFLOW 轻量版\release\godot\ApexOverflow.exe'

# 导出版自检
$p=Start-Process -FilePath $exe -ArgumentList @('--headless','--','--selftest') -Wait -PassThru -WindowStyle Hidden

# 飞坡专项
$env:APEX_JUMP_AUDIT='1'
$q=Start-Process -FilePath $exe -ArgumentList @('--headless','--','--selftest') -Wait -PassThru -WindowStyle Hidden
Remove-Item Env:APEX_JUMP_AUDIT

# 云湾都会性能与截图（必须可见窗口，避免后台降频）
$r=Start-Process -FilePath $exe -ArgumentList @('--','--track=neon-metropolis','--screen=race','--vehicle=apex-gt','--frames=90','--screenshot=D:/city-check.png') -PassThru
$r.WaitForExit()
# 自动行驶版追加 --auto，帧数 240
```

### 6.5 完整包重新打包

```powershell
python 'D:\APEX OVERFLOW 轻量版\tools\package_native_zip.py'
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

## 8. 验收矩阵（v23）

| 验证项 | 结果 | 说明 |
| --- | --- | --- |
| 源码构建 | 0 warning / 0 error | Debug 与 Release `dotnet build --no-restore` |
| 窗口导出 | 成功，导出版 `ApexOverflow.exe` 可直接运行 | Godot 4.8 Mono Windows Desktop 导出输出 |
| 自检 | `RESULT PASS failures=0`；六车 GLB、`STEER_MAP cars=6`、`AI_TRAFFIC_PROBE PASS`、`MUSIC_PROBE tracks=5/5`；P1 解锁/锁定往返与车头朝向 | `--headless -- --selftest` |
| 无尽目标 | Camaro LS-DC 752.7 s 完赛、余油 133.53 L | 双倍油箱与严格完赛断言 |
| 渲染闭环 | 六条路线 36 点近/中/远抽样通过；`oneSidedRock=0`、`unmanagedRange=0`、`windowViolations=0` | `SCENE_CLOSURE ... PASS` |
| 联机双进程 | 主机与客户端 `NetworkQa RESULT PASS`；同步倒计时 `3.00s`；日志 `ERROR=0` | 本机回环双进程 `--network-qa` |
| 首页验收 | 默认五车 + 解锁第六车截图；无重叠、无 3D 重影，展台车漆增艳；多车排名 HUD 高亮玩家 | `docs/screenshots/v23/lobby-*.png`、`screenshots/mclaren-p1-*.png` |

## 9. 已知边界与维护注意事项

1. 性能验证仅覆盖 RTX 4060 Laptop + Vulkan Forward+，未覆盖低配 GPU、不同驱动或长时间热稳定曲线。
2. 云湾都会沿街立面仍有模块化组合重复；当前重点是高模资产、树列密度、建筑体量变化、净空和性能，不等同于 AAA 手工建模上限。
3. 城市路肩/人行道存在带高差的几何衔接；多机位与四项净空审计未见压入主行车道或闪烁，但不宣称数学意义上的绝对零共面。
4. 部分第三方 glTF 触发 Godot 的 UV 通道差异警告（回退到 base-color UV），自检输出中为已知非阻塞提示；2026-12-20 导出版自检 `errors=0`。
5. 音频已通过波形、峰值、频谱、相关性、循环接缝、六车运行时探针检查，但客观指标不能替代玩家在具体耳机/音响上的主观听感确认；《皇后大道东》《侏儒之歌》为用户本地提供音轨。
6. 仓库已按正式交付要求精简文档，过程审计、证据、调研与截图均已清理；当前可执行路径与架构基线以本文、根目录 `README.md`、`PACKAGE-INFO.md` 与 `engine/ApexOverflow/README.md` 为准。

