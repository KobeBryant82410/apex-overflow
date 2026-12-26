<div align="center">

# APEX OVERFLOW

**踩下油门，把地平线甩在身后。**

一款完全离线运行的 Windows 原生高模竞速游戏  
6 台高模赛车（默认 5 台 + 隐藏 McLaren P1 900HP）· 云湾九章无尽远征 · AI 陪跑 · 联机对战 · 随机创意工坊

![Version](https://img.shields.io/badge/version-v23-0ea5a4)
![Platform](https://img.shields.io/badge/Platform-Windows%20x64-0078D4)
![Engine](https://img.shields.io/badge/Engine-Godot%204.8%20Mono-478CBF)
![Stack](https://img.shields.io/badge/Stack-C%23%2012%20%2F%20.NET%2010-512BD4)
![Renderer](https://img.shields.io/badge/Renderer-Vulkan%20Forward%2B-EF6C00)
![Offline](https://img.shields.io/badge/Play-Offline%20Single--Player-2F855A)

[⬇️ 下载完整版](https://github.com/KobeBryant82410/apex-overflow/releases/download/v1.0.0-godot/APEX-OVERFLOW-v1.0-win64.zip) · [🖼️ 实机画面](#实机画面) · [🛠️ 技术架构](#技术架构) · [📋 已知边界](#已知边界) · [📜 第三方许可](THIRD_PARTY_NOTICES.md)

![APEX OVERFLOW 3D 展厅大厅](docs/screenshots/v23/lobby-final.png)

</div>

## 关于 APEX OVERFLOW

**APEX OVERFLOW** 是一款可离线运行、支持局域网联机的 Windows 桌面高模竞速游戏：顶部 **Gallery 图鉴**收录 21 款可选高模跑车（解锁隐藏车辆后为 22 款，含 900 HP 的 McLaren P1），可自由编入首页 6 车阵容；穿越雪峰高原、红木雨林、赤漠峡谷与日光都会，在「无尽地平线」的云湾九章写实都会中一路向前，或按 `R` 重掷随机创意工坊赛道。单机可配置 0–3 名 AI 陪跑与五种驾驶策略，联机在双方载入完成后同步倒计时发车。

游戏基于 **Godot 4.8 Mono + C#（.NET 10）+ Vulkan Forward+** 原生构建，不加载浏览器、WebView2 或 Node.js，没有联网请求与遥测。完整包自带 Windows 导出版、.NET 10 运行时、全部建模/天空/音频资产与源码，**解压即玩**。

<details>
<summary><b>English Overview</b></summary>

**APEX OVERFLOW** is a high-poly arcade racing game for Windows x64, built with **Godot 4.8 Mono**, **C# 12 (.NET 10)** and **Vulkan Forward+**. Its top-level Gallery catalog contains 21 selectable high-poly cars (22 with the hidden 900 HP McLaren P1 unlocked), a six-car home garage lineup, real GLB-rendered thumbnails, five official routes — including the realistic nine-district 42 km *Endless Horizon* run with doubled fuel — deterministic track generation, 0–3 configurable AI companions, synchronized online races, and a streamed full-map render loop. The game UI is currently Simplified Chinese only.

</details>

## 立即开玩

| 项目 | 信息 |
| --- | --- |
| 当前版本 | **v23** · Godot 4.8 Mono 原生 Windows 本地构建 · 分支 `feat/v23-overhaul` |
| 发行方式 | 本地 `release/godot/ApexOverflow.exe` 与桌面快捷方式；Git 仅跟踪源码、文档与验收截图，不提交 1GB 级二进制资产 |
| 运行平台 | Windows x64 · 支持 Vulkan Forward+ 的显卡 · 解压后约 1.5 GB，建议预留 2 GB 以上空间 |
| 运行依赖 | 无需安装：包内已附带 .NET 10 运行时、完整 `assets/` 资源与 `.pck`，无需联网、无需额外启动器 |
| 启动方式 | 解压后双击 `启动游戏.bat`，或直接运行 `release\godot\ApexOverflow.exe` |
| 旧版下载 | v22 历史包仍见 [`v1.0.0-godot`](https://github.com/KobeBryant82410/apex-overflow/releases/tag/v1.0.0-godot)，不包含本次 v23 功能 |

> **提示：** 导出版目前未做代码签名，Windows SmartScreen 可能提示“未知发布者”。请先核对上方 SHA-256 与 Release 页面一致，再选择“更多信息 → 仍要运行”。
>
> **仓库与完整包：** Git 仓库只跟踪源码与核心技术文档；约 1.1 GB 的运行时二进制资产与 `release/` 不进入 Git，通过 Release 完整包分发。从源码重建前，需要先从完整包取得 `assets/`。

## 实机画面

| v23 重做首页：五车列表、紧凑字号与高饱和展台 | C7 Grand Sport 实车展示 |
| --- | --- |
| ![v23 重做首页](docs/screenshots/v23/lobby-final.png) | ![C7 Grand Sport 首页展示](docs/screenshots/v23/lobby-c7-grand-sport.png) |
| **云湾都会 · 起点门架与看台** | **云湾都会 · 林荫大道完整树冠** |
| ![云湾都会起点](docs/screenshots/city-v21/city-start-v21.png) | ![云湾都会行驶](docs/screenshots/city-v21/city-auto-v21.png) |
| **天脊大奖赛 · 雪峰高原** | **落日峡谷 · 红岩晚霞** |
| ![天脊大奖赛雪峰高原](docs/screenshots/godot-weather-alpine.png) | ![落日峡谷红岩晚霞](docs/screenshots/godot-weather-dune.png) |
| **赤杉拉力 · 雨中冲线** | **冲线结算 · 个人最佳自动写入** |
| ![赤杉拉力雨中冲线](docs/screenshots/godot-redwood-finish.png) | ![冲线结算](docs/screenshots/ui-v20/08-results.png) |
| **Gallery 图鉴 · 22 款高模车与真实渲染缩略图** | **顶部独立 Gallery 入口** |
| ![Gallery 图鉴](screenshots/showcase/gallery-delivery-check.png) | ![顶部 Gallery 入口](screenshots/showcase/lobby-gallery-entry.png) |

> 截图取自 v23 开发分支实机运行画面；完整验收图位于 `docs/screenshots/v23/`。

## 核心亮点

- **Gallery 22 车高模图鉴。** 顶部独立 Gallery 入口替代旧设置页入口，21 款可见车 + 隐藏 McLaren P1；新增 McLaren 720S、Lamborghini Veneno、Koenigsegg Agera、Pagani Zonda C12、Mercedes SLR McLaren、Corvette C8、Aston Martin Vulcan、Mazda RX-7、Audi R8、BMW M3 E46。右侧 6 槽首页编组可自由替换，卡片与槽位均使用真实 GLB 离屏渲染的 640×360 高模缩略图，不再使用手绘线稿；全部运行期加载全精度 GLB、不降面。
- **云湾九章写实无尽 + 随机创意工坊。** 无尽模式采用 9 个概念各异的写实云湾片区，双倍油箱确保 42 km 全程可完成；创意工坊每次重掷生成 10.0–25.9 km 全新闭环。
- **AI 陪跑与联机对战。** 单机可选 0–3 名 AI 和 pace / attack / defend / drift / rain 五种策略，并在设置中按车辆映射策略；AI 极速增幅可在设置页用滑杆/热键在 `0%–10%` 间调整（默认 10%，可拉低至 0% 避免失衡），并以更晚刹车、更积极切弯、更高氮气频率和更强追近节奏提高竞争力；联机由房主选地图/天气/房主车、客人调校自己的车辆，双端载入完成后同步 3 秒倒计时。
- **结构化景观与渲染闭环。** 近/中/远景分层重建、按 240 m 流式分块，1350 m 预载进入目视范围；岩石覆盖全图表面审计，单面岩石为 0。
- **会呼吸的动态世界。** 每个主题 3 套天气预设、4 张 Pure Sky 4K HDR 全景天空；三层 GPU 雨幕、湿膜、积水涟漪与 SSR 联动，雨夜与晚霞都是真实的光照变化，而不是静态滤镜。
- **独立引擎音色与五曲歌单。** Ferrari、Audi、GR Supra 使用由 CC0 Freesound 实录重建的 APAB 采样库，C7、Camaro 与 McLaren P1 使用各自独立调校的合成 profile；C# 44.1 kHz 浮点混音，曲库含三首 Scott Buckley CC-BY 4.0 配乐与用户本地导入的《皇后大道东》《侏儒之歌》。主页固定循环第一首纯音乐 `Simulacra`，发车后加载并循环设置页选定的曲目。
- **街机爽感与半模拟细节并存。** 油门/刹车/倒车、速度敏感转向、手刹漂移、氮气增压、燃油消耗、坡度重力、越野抓地与滚阻、护栏约束、飞坡腾空与落地一应俱全；自动驾驶只用于演示、截图与回归测试。
- **氮气联动。** 飞坡落地后获得 `5s` 氮气喷射，道具模式加速路块提供 `6s` 氮气喷射；两者复用完整氮气推力、尾焰、灯光、镜头和音频反馈，同时触发只保留单通道不叠加。
- **完整的单机循环。** 赛事转播级 3D 展厅首页、设置面板、暂停、完赛结算与个人最佳自动存档；创意工坊按 `seed + 主题 + 长度` 独立记录；点击关闭按钮最小化到系统托盘，比赛中隐藏会自动暂停并存档。

## 赛道与模式

大厅共 6 张卡：5 条官方路线（含无尽远征）与 1 个创意工坊入口。

| 路线 / 模式 | 里程与形态 | 主题 | 场景与玩法亮点 |
| --- | --- | --- | --- |
| **天脊大奖赛环线** | 24.0 km · 闭环 | 雪峰高原 Alpine | 长直道、连续高速 S 弯、发卡弯与雪峰峡谷；4 座高精度 DEM 山体、2 座隧道与门架 |
| **赤杉拉力赛段** | 26.0 km · 开放点对点 | 红木雨林 Redwood | 巨杉林间连续大 S、反向弯与双发卡；湿滑路面考验四驱抓地与刹车点，冲过终点即完赛 |
| **落日峡谷冲刺** | 23.5 km · 闭环 | 赤漠峡谷 Dune | 金红晚霞下的红岩台地、沙丘中景、高速大弧弯、盲弯 S 段与风蚀砂岩拱门 |
| **云湾都会环线** | 18.6 km · 闭环 | 日光都会 City | 8,439 栋建筑体块、1,727 街区、17,244 棵扫描行道树、703 座塔体、6,201 段沿街立面；梧桐里老城、滨水港湾与南站枢纽连续展开 |
| **无尽地平线** | 42.0 km · 开放向前 | 云湾九章 Endless | 9 个写实云湾片区各不重样、连续无缝衔接；2× 油箱确保跑完全程，也可在燃油耗尽时按里程、速度与漂移结算 |
| **创意工坊** | 10.0–25.9 km · 随机闭环 | 随机四主题 | 游戏内随机赛道生成器：夸张不对称线形、连续弯与巨型发卡；同 `seed + 主题 + 长度` 结果完全确定，`R` 重掷新种子，重开与“再来一次”保持当前线路 |

**路线自检：** 官方路线在自检中验证闭环/终点、长度与自动驾驶完赛；创意工坊 `RunProbe(120)` 对 120 组种子验证全部闭环、无自交、长度误差 ≤ 0.02 m，实测最小曲率半径约 62.1 m（探针门槛 55 m）。

## 核心 6 款车型（已并入 Gallery 22 车总目录）

| 载具 | 定位 | 游戏内动力设定 | 三角面 |
| --- | --- | --- | ---: |
| **458 Apex GT**（Ferrari 458 Italia 模型） | 公路旗舰超跑 | 4.5L V8 自然吸气 · 610 HP · AWD · 95 L 油箱 | 358,788 |
| **Audi 90 quattro GTO** | Group B 血统拉力房车 | 2.1L 直列五缸涡轮 · 585 HP · AWD · 95 L 油箱 | 199,748 |
| **Corvette C7 Grand Sport** | 宽体赛道 GT | 6.2L V8 自然吸气 · 650 HP · RWD · 100 L 油箱 | 1,070,389 |
| **GR Supra A90**（Toyota GR Supra 模型） | 后驱宽体街道跑车 | 3.0L 双涡轮直列六缸 · 640 HP · RWD · 95 L 油箱 | 1,443,726 |
| **Camaro LS-DC** | 机械增压肌肉 GT | 6.2L V8 机械增压 · 690 HP · RWD · 105 L 油箱 | 627,042 |
| **McLaren P1 900HP**（隐藏车辆） | 终极混动旗舰超跑 | 3.8L V8 双涡轮混动 · 900 HP · AWD · 100 L 油箱 · 标定极速 331 km/h | 231,449 |
| **合计** | | | **3,931,142** |

> Gallery 另有 16 款可选高模跑车，完整目录共 22 款；P1 默认锁定，可在设置页“隐藏车辆解锁”打开后入库并编入首页。动力、驱动形式、油箱与评分均为游戏内街机化设定，不等同于现实车辆参数。车辆视觉模型来自 Sketchfab / Objaverse / three.js 社区，遵循 CC-BY 4.0；各作者署名、来源与改动说明见 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)。

## 操作方式

当前版本为**纯键盘操控**，尚未接入手柄、方向盘映射或键位重绑定。

| 场景 | 按键 | 作用 |
| --- | --- | --- |
| 大厅 | `←` / `→` 或 `A` / `D` | 切换 6 项赛道（含创意工坊） |
| 大厅 | `↑` / `↓` 或 `W` / `S` / `Tab` | 切换首页 6 车编组中的载具 |
| 大厅 | `1–6` | 直选赛道 / 模式卡 |
| 大厅 | `Enter` / `Space` | 发车 |
| 大厅 | `G` / 顶部 Gallery / `O` / `R` | 打开 Gallery 图鉴 / 设置 / 重掷创意工坊 |
| 驾驶 | `W` / `S` 或 `↑` / `↓` | 油门 / 刹车与倒车 |
| 驾驶 | `A` / `D` 或 `←` / `→` | 转向 |
| 驾驶 | `Shift` / `Space` | 氮气增压 / 手刹漂移 |
| 驾驶 | `R` / `1–5` / `Esc` | 复位到赛道 / 局内换车 / 暂停与设置 |

## 设置、存档与桌面体验

- **设置项：** 总音量、背景音乐独立音量、天气预设、转向灵敏度、背景音乐开关与滚轮切歌、AI 陪跑数量（0–3）、按车辆选择 AI 策略、AI 极速增幅（0%–10%）、道具模式、隐藏车辆解锁、返回大厅与退出游戏；全部即时生效并持久化。
- **联机与陪跑：** 局域网/邀请码双人房间，房主选地图、天气与房主车，客人可调整自己的车；单机 AI 陪跑与联机均在全部赛车就位后执行 3 秒倒计时，归零前冻结物理与比赛计时。
- **个人记录：** 完赛后自动写入 `user://apex_profile.cfg`。官方路线按赛道记录最佳用时、极速、最高分、最远里程、完赛次数与使用车辆；创意工坊按 `seed + 主题 + 长度` 独立分桶；无尽模式记录最远里程与最高分；非无尽模式未完赛不落盘。
- **系统托盘：** 点击窗口关闭按钮隐藏到系统托盘；比赛中隐藏会先自动暂停并保存存档。左键托盘图标恢复窗口，右键原生菜单可选择“显示主窗口”或“退出游戏”。
- **完全离线：** 全部资源位于 `res://assets` 或导出目录，无联网请求、无遥测、无在线账户。

## 技术架构

| 层次 | 实现 |
| --- | --- |
| 引擎与渲染 | Godot 4.8 stable Mono · Forward+（Vulkan）· 基准窗口 1600×900，`canvas_items` 拉伸 |
| 语言与运行时 | C# 12 · `net10.0` · `Nullable=enable` · 自包含 Windows x64 导出（.NET 10 运行时随包） |
| 车辆物理 | 自研确定性“路线空间”车辆动力学（非第三方刚体库）：纵向动力/阻力/燃油、横向抓地与手刹漂移、坡度重力、越野滚阻、护栏约束、扫掠障碍、飞坡腾空与落地 |
| 天空与天气 | 4 张 Poly Haven CC0 Pure Sky 4K HDR；Alpine / Redwood / Dune / City 各 3 套天气预设；天空/雾/曝光联动，三层 GPU 雨幕（约 2,340 粒子）、湿膜/积水/涟漪与 SSR |
| 道路与地形 | 共享 PBR 道路/地形/山体/建筑着色器；路面细节、磨损标线；4 座 DEM 高度场山体，每座 327,680 三角面、164,673 顶点 |
| 音频 | APAB v1 引擎采样库 + C# 44.1 kHz 浮点合成混音；进气/涡轮/路面/风噪、氮气、碰撞、检查点与 UI 提示音；六车独立引擎音色；五首 MP3 配乐独立控制、主页固定首曲与关卡内循环 |
| 场景规模 | 云湾都会：8,439 栋建筑体块、1,727 街区、17,244 棵树、703 座塔体、6,201 段沿街立面；四项净空审计 `violations=0` |
| 数据持久化 | Godot `ConfigFile` → `user://apex_profile.cfg`（可用 `APEX_PROFILE_PATH` 重定向做冷启动 QA） |
| 离线能力 | 全部资源本地化；不加载浏览器、WebView2、Node.js，无网络请求与遥测 |

### 工程亮点：17,244 棵百万面行道树的性能攻坚

云湾都会旧版几乎无法启动与操控，根因并不是建筑总量，而是 **17,244 棵行道树直接重复绘制百万面级扫描网格**（`tree_small_02` 单株 2,062,487 面，`fir_sapling_medium` 单株 685,046 面）。

- **v21：** 把扫描树从同一全精度网格预烘焙为显式 LOD，并按来源 + 空间格 + 距离带分块 `MultiMesh`，同时收紧屋顶、街屋与塔楼的可见距离和阴影预算。
- **v22：** 近景保留完整扫描树高模；中远景保留原生扫描枝干与树皮，并用同一棵扫描树烘焙的正/侧双面树冠替身替换被压塌的叶片层；替身缺失时回退到仍保有完整叶片的 L3，不再出现“跑到一半只剩枝干”。

| 阶段 | 实测帧耗（RTX 4060 Laptop · Vulkan Forward+） |
| --- | ---: |
| 修复前 | 约 1260.6 ms/帧 |
| v21 静止 90 帧（最终导出复核） | **47.4 ms/帧**（后半段 43.6 ms） |
| v22 五处里程实拍（0% / 8.7% / 25% / 50% / 75%） | 约 **26–61 ms/帧**，五处均确认完整树冠 |

完整根因、LOD 面数表、分档距离、接口说明与验收矩阵见 **[docs/TECHNICAL_ARCHITECTURE.md](docs/TECHNICAL_ARCHITECTURE.md)**。

## 从源码构建与重新打包

**环境要求：** Windows x64、Godot 4.8 stable Mono（含 Windows Desktop 导出模板）、.NET 10 SDK、Python 3.12（仅重新打包需要）。

克隆仓库后 `engine/ApexOverflow/assets/` 并不存在（被 `.gitignore` 排除），需先从 Release 完整包解压出 `release/godot/assets/`，复制到 `engine/ApexOverflow/assets/`。

```powershell
# 在仓库根目录执行；$Godot 指向 Godot 4.8 stable Mono 的控制台程序
$Repo  = (Resolve-Path .).Path
$Godot = 'C:\Tools\Godot\Godot_v4.8-stable_mono_win64_console.exe'

# 1. 构建 C# 工程
Set-Location engine\ApexOverflow
dotnet restore .\ApexOverflowNative.csproj
dotnet build .\ApexOverflowNative.csproj -c Release --no-restore

# 2. 导出 Windows 桌面版（必须使用窗口模式 Godot；Mono headless 导出会失败）
& $Godot --path . --export-release 'Windows Desktop' "$Repo\release\godot\ApexOverflow.exe"

# 3. 同步运行时资产并重新打包（robocopy 退出码 >= 8 视为失败）
robocopy .\assets "$Repo\release\godot\assets" /MIR
python "$Repo\tools\package_native_zip.py"
```

- 导出后需确认 `release/godot/data_ApexOverflowNative_windows_x86_64/ApexOverflowNative.dll` 已更新，且 `assets/` 已完整镜像；否则 4K 天空、城市高模与音频会缺失。
- `tools/package_native_zip.py` 会生成 `release/APEX-OVERFLOW-v1.0-win64.zip`，并自动执行 ZIP CRC 全量校验与必含/禁止项检查；压缩包随带 `APEX OVERFLOW.lnk` 与 `创建桌面快捷方式.bat`（`tools/create_desktop_shortcut.ps1`），解压后即可重建桌面快捷方式。
- 修改扫描树或 LOD 参数后重新烘焙 LOD / 树冠替身的命令、作者本机的离线构建参数与 CLI 探针用法，见 [docs/TECHNICAL_ARCHITECTURE.md](docs/TECHNICAL_ARCHITECTURE.md) 与 [engine/ApexOverflow/README.md](engine/ApexOverflow/README.md)。

## 自检与验证基线

以下结果来自 v23 开发分支与导出版验收记录：

| 验证项 | 结果 |
| --- | --- |
| 源码构建 | `dotnet build -c Release --no-restore`：**0 warning / 0 error**；Godot Windows Desktop 导出成功 |
| 导出版自检 | 退出码 0；`RESULT PASS failures=0`；六车 GLB、`STEER_MAP cars=6 PASS`、`AI_TRAFFIC_PROBE PASS`；P1 默认锁定/解锁往返、车头朝前 |
| 无尽与闭环 | Camaro 无尽自动驾驶完赛 752.7 s，余油 133.53 L；6 条路线 36 点闭环审计通过，`oneSidedRock=0`、`unmanagedRange=0` |
| 音频探针 | `GameAudioProbe PASS`：`hardClip=0`、`worstPeak` 低于 0.4、六车互相关 `maxPairCorr` 低于 0.2 |
| 联机双进程 | 主机与客户端均 `NetworkQa RESULT PASS`；双端同步 `3.00s` 倒计时并同时释放，日志 `ERROR=0` |
| 存档与工坊 | `PROFILE_PROBE PASS`；`WORKSHOP_ROUTE_PROBE PASS seeds=120`（全部闭环、无自交、最小半径约 62.1 m） |
| 首页验收 | 默认五车逐辆截图确认，解锁后第六行 McLaren P1 不重影、不压开始按钮；多车 HUD 直接显示排名并高亮玩家行 |

本地自检命令（需先完成导出）：

```powershell
$exe = '.\release\godot\ApexOverflow.exe'
Start-Process -FilePath $exe -ArgumentList @('--headless', '--', '--selftest') -Wait -PassThru -WindowStyle Hidden
```

## 已知边界

这里如实列出当前版本的适用范围，方便你在下载前建立合理预期：

1. **性能验证范围：** 仅在 **RTX 4060 Laptop + Vulkan Forward+** 环境验证，未做低配 GPU、不同驱动或长时间热稳定基准。v23 无尽 CBD 流式实拍约 25.4 ms/帧，普通云湾夜景约 34.0 ms/帧，并非全程锁定 60 fps。
2. **输入与设置：** 目前仅支持键盘操作，不含手柄/方向盘映射、键位重绑、画质档位、分辨率或窗口模式切换；设置项为总音量、背景音乐独立音量、天气预设、转向灵敏度、音乐开关/切歌等。
3. **语言：** 界面与文案目前为简体中文，尚未提供英文或其他语言切换。
4. **美术边界：** 云湾都会沿街立面仍存在模块化组合重复，不等同于 AAA 手工美术上限；城市路肩/人行道存在带高差的几何衔接，巡检与四项净空审计未见压入主行车道的现象，但不宣称数学意义上的绝对零共面。
5. **观众动画：** Rocketbox 写实观众为静态烘焙姿态，不含逐帧骨骼动画。
6. **第三方资源提示：** 部分第三方 glTF 在加载时会输出 UV 通道差异警告并回退 base-color UV；导出版自检 `errors=0`，属于已知非阻塞提示。
7. **音频边界：** 引擎声与配乐已通过波形、峰值、频谱、相关性、循环接缝与运行时探针，但客观指标不能替代你在具体耳机/音响上的主观听感。
8. **导出签名：** 当前未做代码签名，SmartScreen 可能提示未知发布者；请以 Release 页面的 SHA-256 为准校验文件。
9. **历史版本：** 早期基于 Three.js + Rapier 的网页版与 .NET 8 WebView2 外壳已从当前工作树移除，仅保留在 Git 历史中；当前版本不加载任何网页运行时。

## 第三方许可与致谢

APEX OVERFLOW 使用了大量优秀的开源与社区资产，完整清单、作者署名、来源链接、改动说明与许可证原文见 **[THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)**。核心致谢：

| 资产 / 组件 | 用途 | 许可与署名 |
| --- | --- | --- |
| **Godot Engine 4.8** | 游戏引擎与导出运行时 | MIT · Godot Engine contributors |
| **Ferrari 458 Italia**（`ferrari_decoded.glb`） | `458 Apex GT` 视觉模型 | CC-BY 4.0 · vicent091036 / three.js examples |
| **Audi 90 quattro GTO** | 拉力房车视觉模型 | CC-BY 4.0 · Tiaan.Pretorius（Sketchfab） |
| **Chevrolet Corvette C7 Grand Sport** | 宽体赛道 GT 视觉模型 | CC-BY 4.0 · Martin Trafas (TinoD2) |
| **Chevrolet Camaro LS-DC** | 机械增压肌肉 GT 视觉模型 | CC-BY 4.0 · SDC PERFORMANCE |
| **Toyota GR Supra** | 宽体街道跑车视觉模型 | CC-BY 4.0 · thelightning（Sketchfab / Objaverse 镜像） |
| **McLaren P1**（`mclaren_p1.glb`） | 隐藏旗舰 `McLaren P1 900HP` 视觉模型 | CC-BY 4.0 · hartwelkisaka（Sketchfab / Objaverse） |
| **Poly Haven** 植物、岩石与 Pure Sky HDR | 扫描植被、岩石与 4K 全景天空 | CC0 1.0（无需署名，仍保留来源） |
| **Microsoft Rocketbox / rocketbox-threejs** | 写实观众模型与烘焙姿态 | MIT · Microsoft；转换代码 © bassem chagra |
| **Mapzen / AWS Open Data Terrain Tiles** | 4 座 DEM 高度场山体 | 需保留 Mapzen、Copernicus、USGS 等上游署名，全文见许可文件 |
| **Freesound** 引擎实录 | 三车 `.gab.gz` 引擎采样库 | CC0 1.0 · 详见 `THIRD_PARTY_NOTICES.md` |
| **Scott Buckley** | `Simulacra`、`Race The Sun`、`Terminus` 三首配乐 | CC-BY 4.0 · [scottbuckley.com.au](https://www.scottbuckley.com.au) |
| **Barlow Condensed / Noto Sans SC / ZCOOL QingKe HuangYou** | 界面字体 | SIL Open Font License 1.1（OFL 文本随字体一同存放） |

> **许可边界：** CC-BY 4.0 等许可覆盖的是相应作品的著作权，**不包含**汽车品牌名称、车标、外观设计或赞助商涂装等商标性权利；相关名称与商标归各自权利人所有，本项目与各汽车厂商无关联或授权关系。
>
> 除上述第三方组件外，本项目自行编写的代码目前未附带单独的项目级开源许可证；如需复用代码或素材，请先通过 Issue 联系作者确认授权。

## 反馈与交流

欢迎通过 **[GitHub Issues](https://github.com/KobeBryant82410/apex-overflow/issues)** 提交问题、建议或实机反馈。提交问题时请尽量附上：

- 游戏版本（v23）与 Windows 版本、GPU 型号 / 驱动版本；
- 所在路线、载具、天气预设与大致里程；
- 可复现的操作步骤，以及截图或 `%APPDATA%\Godot\app_userdata\Apex Overflow\logs` 下的日志。

---

<div align="center">

**APEX OVERFLOW v23** · Built with Godot 4.8 Mono & C# · Offline & LAN on Windows x64

如果这个项目让你感受到了一点速度与风景，欢迎点一个 ⭐ Star。

</div>
