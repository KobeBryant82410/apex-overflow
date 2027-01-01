# HORIZONS 技术架构（v23）

本文描述当前工作树中的实际实现。赛道长度、资源路径和运行参数来自 `engine/` 源码与 `release/godot/assets/` 资源库，不沿用历史 SOP 或旧版界面数字。

## 1. 技术栈

| 项目 | 当前实现 |
| --- | --- |
| 引擎 | Godot 4.8 stable Mono，Forward+（Vulkan） |
| 语言与运行时 | C# 12，`net10.0`，`Nullable=enable`，程序集 `ApexOverflowNative` |
| 工程文件 | `engine/` 下的 `ApexOverflowNative.csproj` 使用 `Godot.NET.Sdk/4.8.0` |
| 场景入口 | `res://scenes/Main.tscn`；窗口基准 1600×900，`canvas_items` 拉伸 |
| 平台 | Windows x64，自包含导出，不依赖浏览器、WebView2 或在线服务 |
| 导出配置 | `engine/export_presets.cfg` 的 `Windows Desktop` 预设，输出 `release/godot/Horizons.exe` |

## 2. 仓库与资源边界

核心原则：**根目录按职责分区，引擎工程与运行时资源仓库分开放置**。`engine/` 直接作为 Godot 工程根目录，只跟踪代码、场景、配置和工具脚本；完整资源只保留在 `release/godot/assets/`。

| 路径 | 职责 | 是否进入 Git |
| --- | --- | --- |
| `engine/` | Godot 工程根：`project.godot`、`scripts/`、`scenes/`、`tools/`、C# 工程文件 | 是 |
| `tools/` | 开发脚本仓库：`01_delivery/`、`02_maps/`、`03_materials/`、`04_shared/` | 是 |
| `art_sources/` | 离线资源库：Blender 材质库、烘焙输入、香港几何参考缓存、引擎声原始采样、预览与台账 | 是 |
| `docs/` | 当前技术架构、文档索引；`THIRD_PARTY_NOTICES.md` 等根目录说明与之一同纳入交付 | 是 |
| `release/` | 可直接运行的交付目录；其中 `release/godot/assets/` 是唯一运行时资源库，约 6.08 GiB、2,813 个文件 | 否 |
| `logs/` | 本机临时工作区（原始数据缓存、烘焙中间结果、探针输出），当前已删除，运行相关脚本时会自动重建 | 否 |
| `.tools/` | 本机 Blender/bpy 等便携构建环境，隐藏目录 | 否 |
| `Horizons-source-lite.zip` | 按需运行 `package_source_lite.py` 生成的轻量源码归档（仓库默认不保留压缩包成品）；含源码、工具、文档、美术源与运行时资源，不含可执行文件、`logs/`、`.tools/` | 否 |

`.gitignore` 排除了 `release/`、`engine/assets/`、`logs/`、`.tools/`、构建缓存与临时文件。不要在引擎目录保留一份长期资产副本：只有从源码导出前，才把 `release/godot/assets/` 临时镜像到 `engine/assets/`，导出和生成完成后把结果同步回 `release/godot/assets/`。

### 2.1 运行时资源库

`release/godot/assets/` 当前构成：

| 子目录 | 文件数 | 约占用 | 内容 |
| --- | ---: | ---: | --- |
| `models/` | 1,997 | 5,391 MiB | 车辆 GLB、扫描行道树、日内瓦/苏黎世数据、香港 `routes/` 与 `workshop/` |
| `nature/` | 345 | 446 MiB | DEM 山体、Poly Haven 植物/岩石与地表贴图 |
| `crowd/` | 186 | 158 MiB | Rocketbox 人物与烘焙观众 |
| `sky/` | 9 | 72 MiB | 4 张 Pure Sky 4K HDR 与说明 |
| `audio/` | 15 | 44 MiB | 3 个引擎采样 bank、5 首 BGM 与来源说明 |
| `fonts/` | 13 | 25 MiB | 中文与数字/英文 UI 字体 |
| `materials/` | 195 | 80 MiB | 12 层外墙 PBR（`exterior_wall/`）、17 套 CC0 通用 PBR（`pbr_library/` + `catalog.json`）与 3 层屋面 PBR（`roof/`） |
| `ui/` | 52 | 4.8 MiB | 图鉴缩略图等界面资源 |
| `ai/` | 1 | < 0.1 MiB | `overtake_policy.json` 策略权重 |
| **合计** | **2,813** | **6.08 GiB** | 九类运行时资源，均由 `package_source_lite.py` 按分类白名单校验 |

`art_sources/` 当前保留：

- `art_sources/hongkong_facades/`：9 套香港外墙材质的 27 张 1024×1024 PNG、输入照片、Blender 库、预览和 `bake_manifest.json`；运行时副本位于 `release/godot/assets/models/hongkong/routes/facades/`，加载时缩到 512 并为法线生成 mipmap。
- `art_sources/exterior_wall/exterior_wall_library.blend`：瑞士外墙材质库源文件；运行时贴图位于 `release/godot/assets/materials/exterior_wall/`。
- `art_sources/material_library/`：统一材质总库 `HorizonsMaterialLibrary.blend`（38 个已标记 Asset Browser 资产，11 个目录分类）、`blender_assets.cats.txt`、`library_manifest.json`、ambientCG 17 套 1K 原图与 `sources.json` 哈希台账、预览板与接入说明 `README.md`。
- `art_sources/audio_sources/`：引擎声重建的 7 段 CC0 原始采样 MP3（自 `engine/tools/` 迁入，避免随 Godot 工程打包进 PCK）。
- `art_sources/hongkong_reference/`：香港离线生成脚本共用的几何参考缓存（`district_geom.pkl`、`kowloon_hulls.pkl`、`landmark_exact_footprints.pkl`、`landmark_runtime_truth.csv`），自 `logs/hk-audit/` 迁入并纳入 Git。

轻量源码包收录上述五类 `art_sources/` 和九类 `release/godot/assets/`。截图、探针输出、测试工作区、日志、缓存和临时压缩包不属于资源分类，打包清单会直接跳过或拒绝。

## 3. 启动与运行时资源解析

1. 运行 `启动游戏.bat` 或直接执行 `release/godot/Horizons.exe`，工作目录保持在 `release/godot/`。
2. `RuntimeAssets.Resolve(resPath)` 对 `res://` 路径先查可执行文件同级目录下的外部文件；存在则直接读外部 `assets/`，否则回退到 `res://`（编辑器或 PCK 内嵌资源）。
3. `RuntimeAssets.GetBytes()` 与 `RuntimeAssets.Instantiate()` 都走同一解析逻辑。glTF/GLB 不依赖 Godot 编辑器导入：首次用 `GltfDocument` + `GltfState` 解析成模板缓存，后续实例直接 `Duplicate()`；失败路径也会缓存，避免重复报错。
4. 岩石模型在载入时强制背面剔除并做封闭网格审计；Poly Haven 多变异植物只实例化一个变体。
5. 导出预设包含 `assets/*`、`*.glb`、`*.gltf`、`*.bin`、`*.hdr`、`*.png`、`*.json` 等，同时排除旧香港图幅路径 `assets/models/hongkong/{sheets,mesh,manifest.json,harbour.*,circuit.csv}`。

## 4. 赛道与地图数据

正式目录由 `GameData.Tracks` 与 `HongKongCircuit.CatalogueTracks()` 组成。`CityVisionPreview` 仅为预览专用线，不在正式目录。

| ID | 名称 | 长度 | 形态 | 主题 / 条件 |
| --- | --- | ---: | --- | --- |
| `geneva` | 日内瓦湖岸环线 | 21,828.725 m | 闭环 | City；世界地图 |
| `hongkong` | 香港维多利亚港环线 | 19,722.29 m | 闭环 | City；需要 `routes/victoria-harbour.path`、`night-district.bin`、`night-road.csv` |
| `zurich` | 苏黎世双河环线 | 21,382.414 m | 闭环 | City；`ZurichCircuit.Installed` 检查 6 个数据文件 |
| `apex-grand` | 天脊大奖赛环线 | 24,000 m | 闭环 | Alpine |
| `redwood-rally` | 赤杉拉力赛段 | 26,000 m | 点对点 `sprint` | Redwood |
| `dune-canyon` | 落日峡谷冲刺 | 23,500 m | 闭环 | Dune |
| `neon-metropolis` | 云湾都会环线 | 18,600 m | 闭环 | City |
| `endless-horizon` | 无尽地平线（四城九境：日内瓦/香港/苏黎世/洛桑代表切片与冷杉、赤漠过渡段交替，双倍油箱） | 54,000 m | 开放向前 `endless` | Endless |
| `workshop` | 创意工坊 | 默认 18,000 m；随机 10,000–26,000 m（100 m 步进） | 闭环 / 点对点 | 四主题随机地貌；由 `WorkshopRoute` 生成经典随机路线 |

### 4.1 香港维多利亚港环线

- 定义：`engine/scripts/HongKongCircuit.cs`。代码常量长度 `19722.29 m`，`WorldHalf=4200 m`，路宽基准 `3.3 m`；实际路宽/车道取自 `routes/night-road.csv`，路径点取自 `routes/victoria-harbour.path`。
- 路线：龙和道 → 湾仔 → 红隧 → 尖沙咀 → 广东道 → 卫理道 → 旺角 → 大角咀 → 西九龙 → 西隧 → 中环码头。检查点顺序：湾仔海旁、梳士巴利道、广东道、卫理道、亚皆老街、西九龙公路、中环码头；桩号 `1620 / 5330 / 6710 / 9130 / 10520 / 13800 / 18820 m`。
- 高程：`DeckHeight(s)` 基准 5 m；海辉道高架在 11,980–12,238 m 抬升 5.8 m，87 m 过渡；红隧 2,199–4,046 m、西隧 14,541–16,503 m 设计下沉 23 m，340 m 过渡；城市平面基准 4.78 m。
- 天气：`Weather(variant)` 提供 `0=维港晴空`、`1=港岛积云`、`2=维港骤雨`。
- 资源：`release/godot/assets/models/hongkong/routes/` 约 915 MiB、171 个文件，包含路径、夜景路宽/分区、九龙合批网格 `kowloon.bin`、维港海面 `harbour.bin`、铺装/立面/树阵/隧道/路口/室内等数据，以及 `01.path`–`08.path` 和 `tsim-sha-tsui.path`。`routes/night-v1/` 保存夜景地标 `.scn` 与 `oak.res`，由 `HongKongWorkshop.LoadNightResource()` 读取。
- 夜景立面：9 套材质（`charcoal_strip_tile`、`cream_mosaic`、`granite_panel`、`ivory_stone_panel`、`ochre_masonry`、`red_brick`、`taupe_mosaic`、`terracotta_mosaic`、`warm_render`）各含 BaseColor/Normal/Roughness 三张图；`KowloonMesh.BindFacades()` 载入为 `Texture2DArray`，缺图时回退到程序化立面，可用 `--hk-no-facades` 关闭。
- 香港官方地标与场景模块：`release/godot/assets/models/hongkong/workshop/` 约 348 MiB、709 个文件，存放 `district.bin`、地标台账与选定官方地标 GLTF/贴图（其中路网与 `routes/01.path`–`08.path` 为原城市工坊遗留资源，不再作为创意工坊路线来源）。香港固定主赛道从该目录读取官方地标 GLTF，并复用 `HongKongWorkshop`、`KowloonMesh`、`HarbourFrontage`、`HongKongRailings`、`HarbourTextures` 等模块；创意工坊仅保留经典四主题随机路线。

### 4.2 日内瓦、苏黎世与外墙材质

- **日内瓦**：`GenevaCircuit.cs` 及 `Geneva*.cs` 生成程序化街区、道路、湖面、草地、屋顶与背景；`release/godot/assets/models/geneva/` 共 20 个文件、约 26.8 MiB，含 `circuit.path`、`district.bin`、`grass.bin`、`roadway.bin`、`roadmarks.bin`、`roofs.bin`、`streetlights.bin`、`surroundings.bin`、`facades.json`、`matches.json`、`swiss-index.json` （另有不再用于创意工坊的历史路线文件）。
- **苏黎世**：`ZurichCircuit.cs` 与 `ZurichMarkings.cs` 复用日内瓦城市管道；`release/godot/assets/models/zurich/` 共 8 个文件、约 127.6 MiB，含 `circuit.path`、`district.bin`、`roofs.bin`（约 102 MiB）、`grass.bin`、`water.bin`（约 21.6 MiB）、`surroundings.bin`。`Installed` 仅在上述 6 个数据文件全部存在时为真。
- **瑞士外墙 PBR（12 层）**：`ExteriorWallMaterial.cs` 接入日内瓦、苏黎世沿街立面；Layer 0–7 为 8 套程序化材质 `plaster`、`stucco`、`limestone`、`rusticated`、`brick`、`concrete`、`board_concrete`、`rubble`，Layer 8–11 新增 ambientCG CC0 立面 `white_brick`、`buff_brick`、`pale_concrete`、`cream_tile`；每套提供 albedo、normal、ORM 贴图，非方形材质（`1.1×0.55 m`）通过 manifest 的 `tile_size_xy` 与二维 UV 尺度处理，着色器含宏观噪声抗平铺重复。离线重建脚本为 `tools/03_materials/exterior_wall/build_exterior_wall_materials.py` 和 `tools/03_materials/library/export_godot_materials.py`。
- **斜屋面 PBR（3 层）**：`GenevaRoofMaterial.cs` 由 `GenevaRoofs.Commit()` 挂载 3 张 `Texture2DArray`（暖陶土 `terracotta_clay_roof`、深陶土 `dark_clay_roof_tiles`、灰板岩 `alpine_slate_roof`），世界空间坡度补偿 UV 并按原屋面色调选层；贴图缺失回退原程序化瓦片。
- **通用 CC0 PBR 加载器**：`PbrMaterialLibrary.cs`（public static）读取 `release/godot/assets/materials/pbr_library/catalog.json`，为全部 17 套 ambientCG CC0 材质提供 `Create`（UV）、`CreateMetric`（米制 UV）、`CreateWorld`（世界空间三面投影）和 `SetWetness`（雨天湿润）一行式接入，内部缓存贴图并支持 ORM（R=AO、G=Roughness、B=Metallic）。

## 5. 核心运行时系统

| 模块 | 主要实现与约定 |
| --- | --- |
| 车辆与图鉴 | `GameData.cs` 定义 21 款公开车辆 + 1 款隐藏车辆 `mclaren-p1`，共 22 款；首页可编排 6 个槽位（`GarageSlotCount=6`）；`GalleryDesign.cs` 管理图鉴。 |
| 车辆物理 | `VehiclePhysics.cs` 为自研确定性路线空间动力学，包含纵向动力/阻力/燃油、横向抓地与手刹漂移、坡度重力、越野滚阻、护栏约束、障碍扫掠、飞坡腾空与落地；`RaceRules.cs` 负责计时、检查点和完赛判定。 |
| 单机 AI | `AiCompanion.cs` 提供 `attack`（激烈超车）与 `pace`（稳健陪跑）两种策略；`AiOvertakePolicy.cs` 为 16 特征 × 6 动作策略网络（102 个参数），权重读 `assets/ai/overtake_policy.json`，缺失或解析失败时回退到 `AiOvertakePolicy.Baked.cs` 编译常量；`AiOvertakeTrainer.cs` 为离线多核 CEM 训练器，目标函数是全程平均速度 `MeanKph`；`AiTrafficAdvisor.cs`、`AiTrackAdaptation.cs` 负责交通决策与赛道适配。设置支持 0–3 名 AI、按车策略和 0%–10% 极速增幅。 |
| 联机 | `NetworkRaceSession.cs` 基于 Godot ENet，默认端口 `25641`，双人房间；`NetworkInviteCode` 编解码地址与端口；断线重连宽限 15,000 ms、单次连接超时 2,500 ms、重试间隔 500 ms；`GameRootNetwork.cs` 协调房间、选车/地图/天气与同步倒计时。 |
| 天气与天空 | `WeatherSystem.cs` 为 Alpine / Redwood / Dune / City 各提供 3 套预设（香港覆盖为 3 套维港预设）；`WeatherFx.cs`、`SkyAtmosphere.cs` 驱动 4 张 Pure Sky 4K HDR、云层/雾/曝光、GPU 雨幕、湿膜/积水/涟漪与 SSR。 |
| 音频 | `GameAudio.cs` 以 44.1 kHz 浮点缓冲合成并混音；`assets/audio/engines/` 提供 `apex-gt.gab.gz`、`neon-rs.gab.gz`、`redwood-r5.gab.gz` 三个 APAB 采样 bank，其余车辆用独立合成 profile；`GameMusic.cs` 管理 3 首 CC-BY 内置曲、2 首用户本地曲及 `user://bgm` 自管 MP3 曲库，设置中心支持导入、修改标题/歌手、删除和打开目录；首页固定循环 `Simulacra`，比赛循环所选曲目。音乐增益为 `master × music × 1.0 × 2.0`（内置 2× 增益，相对 1.0 满幅 +6 dB，较旧版 `× 0.8` 同档位约 +8 dB），默认 0.68/0.90 下为 1.224，双拉满为 2.0。 |
| 存档与桌面体验 | `PlayerProfile.cs` 通过 `ConfigFile` 写入 `user://apex_profile.cfg`，可用 `APEX_PROFILE_PATH` 重定向用于 QA；官方赛道记录最佳成绩，工坊按 `seed + 主题 + 长度` 分桶，无尽模式记录最远里程/最高分；窗口关闭与系统托盘逻辑在 `GameRoot*.cs`。 |

## 6. 场景流送与几何 LOD

当前版本不再使用离线烘焙树 LOD、纸片树冠替身或独立低模。运行时资源目录中不存在 `assets/models/city_trees_scan/baked/`、`impostor.png` 或 `impostor.json`，打包脚本也会主动排除这些路径。

- **CityTreeKit**：直接读取 `assets/models/city_trees_scan/` 的全精度扫描树，在运行期用 Godot 原生 LOD 索引压实成显式几何档位（`Hero / Street / Far`），按 `96 m` 或 `192 m` 空间格分块 `MultiMesh`。当前档位：Hero `L2 0–68 m / L3 68–190 m / L4 190–440 m`，Street `L3 0–52 m / L4 52–340 m`，Far `L3 0–175 m / L4 175–420 m`；所有保留档位不少于 10,000 三角面并保留叶冠体积。
- **SceneStreamingDirector**：按空间格注册显式分块与地标可见范围，在相机前方窗口提前激活并加迟滞，减少高速行驶时的跳变与闪烁。
- **MidgroundKit / MidgroundLod**：中景树木与岩石由高精度源网格在运行期生成同源几何 LOD，岩石档位须保持封闭。
- **FarShellKit**：远景树/岩石外壳从同一高精度源网格生成 5 档几何 LOD，要求最远档不少于 10,000 三角面；日志诊断包含 `impostors=0`，不采用纸片替身。

## 7. 构建、导出与打包

### 7.1 本机验证环境

- Windows x64
- `.NET SDK 10.0.405`：`D:\Tools\dotnet\dotnet.exe`
- Godot 4.8 stable Mono：`D:\Tools\Godot\4.8-stable-mono\Godot_v4.8-stable_mono_win64\Godot_v4.8-stable_mono_win64_console.exe`
- Python 3.11.7：`python`

### 7.2 从源码重新导出

先在仓库根目录把运行时资源暂存到引擎目录，再构建 C# 并导出。导出完成后把资源同步回 `release/godot/assets/`。不要提交暂存副本。

```powershell
$Repo   = (Resolve-Path .).Path
$Dotnet = 'D:\Tools\dotnet\dotnet.exe'
$Godot  = 'D:\Tools\Godot\4.8-stable-mono\Godot_v4.8-stable_mono_win64\Godot_v4.8-stable_mono_win64_console.exe'

robocopy "$Repo\release\godot\assets" "$Repo\engine\assets" /MIR /XF *.import
if ($LASTEXITCODE -ge 8) { throw 'Asset staging failed' }

Set-Location "$Repo\engine"
& $Dotnet restore .\ApexOverflowNative.csproj --ignore-failed-sources --nologo
& $Dotnet build .\ApexOverflowNative.csproj -c Release --no-restore --nologo
& $Godot --path . --export-release 'Windows Desktop' "$Repo\release\godot\Horizons.exe"

robocopy .\assets "$Repo\release\godot\assets" /E /XF *.import
if ($LASTEXITCODE -ge 8) { throw 'Asset sync failed' }
Set-Location $Repo
```

- 导出使用 Godot 窗口版/控制台包装器，不使用 headless 模式执行 Mono 导出。
- 导出后确认 `release/godot/data_ApexOverflowNative_windows_x86_64/ApexOverflowNative.dll`、`release/godot/Horizons.pck` 和外部 `assets/` 均已更新。
- 多数生成器脚本以 `engine/assets/` 为读写暂存目录，运行前先完成上述镜像；生成后同步回唯一运行时资源库。

### 7.3 打包与校验

`tools/01_delivery/package_native_zip.py` 收集根目录入口文件、引擎源码/配置、分类后的工具脚本、文档和 `release/godot/`，输出 `release/Horizons-v1.0-win64.zip`（ZIP64，逐项校验 CRC），并排除 `.import`、`.lnk`、旧香港图幅、树 LOD 烘焙目录、纸片替身和临时文件。

`tools/01_delivery/package_source_lite.py` 生成面向迁移与源码重建的轻量归档 `Horizons-source-lite.zip`：包含 `engine/`、`tools/`、`docs/`、`art_sources/`、`release/godot/assets/`、根目录说明与入口脚本；不包含 `Horizons.exe`、`Horizons.pck`、运行时 DLL、`.git`、`.godot`、`bin/`、`obj/`、`logs/`、`.tools/` 或 `engine/assets/` 暂存副本。归档写入临时文件，逐项核对清单与 CRC 后再原子替换正式文件。

```powershell
# 只检查导出与资源清单，不写压缩包
python tools/01_delivery/package_native_zip.py --check-only

# 生成完整 ZIP64
python tools/01_delivery/package_native_zip.py

# 校验已有压缩包
python tools/01_delivery/package_native_zip.py --verify release/Horizons-v1.0-win64.zip

# 轻量源码归档：仅检查清单 / 生成 / 校验
python tools/01_delivery/package_source_lite.py --check-only
python tools/01_delivery/package_source_lite.py
python tools/01_delivery/package_source_lite.py --verify Horizons-source-lite.zip
```

如果只需要本机运行，直接双击 `启动游戏.bat` 即可，无需重新打包。

## 8. 自检与开发探针

从仓库根目录对当前导出运行无界面自检，在控制台/日志中查找 `RESULT`：

```powershell
$exe = '.\release\godot\Horizons.exe'
$p = Start-Process -FilePath $exe -ArgumentList @('--headless', '--', '--selftest') -Wait -PassThru -WindowStyle Hidden
$p.ExitCode
```

`--` 后的常用运行参数：

| 参数 | 作用 |
| --- | --- |
| `--track=<id>`、`--vehicle=<id>` | 指定赛道/车辆启动，例如 `--track=hongkong --vehicle=c7-grand-sport` |
| `--screen=race`、`--s=<米>` | 直接进入比赛并从指定桩号开始 |
| `--weather=0/1/2` | 选择天气预设索引 |
| `--frames=<n>`、`--screenshot=<路径>` | 到指定帧截图后退出，用于实机取景 |
| `--auto`、`--auto-nitro` | 自动驾驶/自动氮气，用于演示与回归 |
| `--qa-flow=full\|verify-profile\|quit-smoke` | 端到端界面、存档或退出流程 QA |
| `--hk-no-facades` | 禁用香港夜景外墙贴图数组，回退程序化立面，便于定位问题 |

常用环境变量：`APEX_PROFILE_PATH` 重定向存档做冷启动 QA，`APEX_JUMP_AUDIT=1` 在自检中附加跳台审计，`APEX_SELFTEST_TRACK=<id>` 限定单图场景回归，`APEX_ITEM_MODE=1` 强制道具模式。

## 9. 性能基线与已知边界

### 9.1 本机性能基线

测试环境：RTX 4060 Laptop、1600×900、Vulkan Forward+、正常自动驾驶（非瞬移连拍），目标 60 FPS。

| 香港路段 / 场景 | 实测帧率 |
| --- | ---: |
| 中环日间 / 夜间（s≈1980 m） | 约 165 / 163 FPS |
| 红隧入口（s≈5157 m） | 165 FPS |
| 红隧内部 | 151 FPS |
| 尖沙咀（s≈10600 m） | 165 FPS |
| 西隧入口 | 150–165 FPS |
| 会展（s≈3800 m） | 最低 137.6 FPS |
| 大厅香港昼夜预览切换 | 159.7–164.9 FPS |

以上为当前开发机的单点实测，用于回归对比，不代表所有硬件、分辨率和场景负载下的最低帧率。早期 `--hk-review` 每 7 帧瞬移一次得到的约 48.9 FPS 包含场景流式加载抖动，不应作为正常驾驶基线。

### 9.2 已知边界与维护注意

- 仅在 RTX 4060 Laptop + Vulkan Forward+ 环境做过性能验证，尚未覆盖低配 GPU 或多分辨率基准；运行期几何 LOD 的实际帧耗随赛道、天气和视角变化。
- 香港路线按工作日遮打道可通行设定；现实中该道路在周末及公众假期实施行人专区安排，游戏未复刻限行。约 820 m 路段宽度由相邻真实断面插值，隧道深度与坡度是为净空和衔接做的工程适配值；个别街角为避免栏杆打结做了几米级线形平顺。这些均属于游戏场景改编，不应视为现场测量。
- `engine/scripts/GameRootModes.cs` 中香港卡片仍显示旧文案 `10.00 KM`，与当前实际数据 `19,722.29 m` 不一致；正确值以 `HongKongCircuit.cs`、`victoria-harbour.path` 和本文档为准，后续修改 UI 文案需重建导出。
- 车辆物理是街机/半模拟模型，不等价于完整轮胎热力学或悬架仿真；Rocketbox 观众为静态烘焙姿态；部分第三方 glTF 存在 UV 通道差异警告，但面数与加载正常。
- 地图数据经过赛道净空、路宽、标高与落地适配，属于游戏场景改编，不代表现场测量；第三方署名与许可见 `THIRD_PARTY_NOTICES.md`，模型/照片/音频再分发前先核对该文件。
- 修改扫描树、中景或远景参数后直接重新构建导出，运行期会即时生成几何 LOD，不需要也不应重新引入离线 `baked/`、`impostor.png` 或 `impostor.json`。
- 仅修改文档不会更新已导出的 `Horizons.exe` / `Horizons.pck`；涉及 C#、场景或资源的改动必须重新导出，涉及 C# 的改动重新打包后才会进入 ZIP。
