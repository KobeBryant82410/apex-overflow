<div align="center">

# HORIZONS

**踩下油门，把地平线甩在身后。**

Windows 原生竞速游戏 · 离线单人及局域网双人竞速
日内瓦湖岸环线 · 香港维多利亚港环线 · 四城九境无尽远征 · Gallery 图鉴

![Version](https://img.shields.io/badge/version-v23-0ea5a4)
![Platform](https://img.shields.io/badge/Platform-Windows%20x64-0078D4)
![Engine](https://img.shields.io/badge/Engine-Godot%204.8%20Mono-478CBF)
![Stack](https://img.shields.io/badge/Stack-C%23%2012%20%2F%20.NET%2010-512BD4)
![Renderer](https://img.shields.io/badge/Renderer-Vulkan%20Forward%2B-EF6C00)
![Offline](https://img.shields.io/badge/Play-Offline%20Single--Player-2F855A)

[开玩指南](PACKAGE-INFO.md) · [技术架构](#技术架构) · [已知边界](#已知边界) · [第三方许可](THIRD_PARTY_NOTICES.md)

</div>

## 关于 HORIZONS

**HORIZONS** 的开场镜头从车头拉回展台。按任意键跳过动画，点击「世界地图」进入日内瓦车库，或选择「经典地图」「创意工坊」「联机竞速」。从模式页或车库都能打开 **Gallery 图鉴**，从 21 款公开车辆和 1 款隐藏车辆中编排六车阵容。

日内瓦湖岸环线长 **21.83 km**。从普兰帕莱广场出发，经西岸街区和北城林荫道回到勃朗峰桥，桥后是连续反向弯。想在雨中跑一圈，可以在城市车库按 `Q` 切换到雨天，再按 `Enter` 发车。

<details>
<summary><b>English Overview</b></summary>

**HORIZONS** is a Windows x64 racing game built with Godot 4.8 Mono, C# 12, .NET 10 and Vulkan Forward+. The 21.83 km Geneva circuit uses texture-free procedural architecture and surveyed road markings. Workshop offers procedural tracks across four random themes, with loop or point-to-point layouts and seed rerolls in the garage. Launch the game from the extracted `release/godot/Horizons.exe`. The UI is in Simplified Chinese.

</details>

## 立即开玩

| 项目 | 信息 |
| --- | --- |
| 当前构建 | HORIZONS 世界地图版 · Godot 4.8 Mono · Windows x64 · Vulkan Forward+ |
| 仓库直接运行 | 克隆仓库后双击 `启动游戏.bat` 或运行 `release\godot\Horizons.exe`（本目录已含可玩导出与 `assets/`） |
| 完整分发包 | `release/Horizons-v1.0-win64.zip`（默认不随仓库附带；运行 `python tools/01_delivery/package_native_zip.py` 在本地生成，解压后进入 `Horizons` 文件夹） |
| 存储 | 使用支持 ZIP64 的解压程序，目标盘选择 NTFS 或 exFAT。按压缩包显示的展开大小预留空间 |
| 运行依赖 | 随包提供 .NET 10、原生程序、`.pck` 与本地地图资源 |
| 启动方式 | 双击 `启动游戏.bat` 或运行 `release\godot\Horizons.exe` |
| 快捷方式 | 运行 `创建桌面快捷方式.bat`。移动游戏目录后重新运行一次 |

> Git 仓库存放源码、工具与文档。完整地图、车辆和音频在发行包的 `release/godot/assets/` 下，启动时请保留整个目录结构。

## 仓库结构与分支

- **分支同步：** 当前主开发分支为 `feat/v23-overhaul`，已与 `main` 同步到同一提交；克隆默认分支即可获得 v23 最新内容。
- **目录布局：** `engine/` 是 Godot 4.8 Mono 工程根（C# 源码在 `engine/scripts/`）；`release/godot/` 是可玩导出目录，其 `assets/` 也是唯一的规范运行时资源库；`art_sources/` 存放美术与音频源文件；`tools/` 按交付、地图等功能分类；`docs/` 存放架构文档。
- **轻量源码包：** 根目录默认不附带 `Horizons-source-lite.zip` 二进制归档；需要迁移源码时运行 `python tools/01_delivery/package_source_lite.py` 生成，校验用 `--verify Horizons-source-lite.zip`。

## 核心亮点

- **Gallery 22 车高模图鉴。** 开场选择页和车库顶部都保留图鉴入口。`G` 打开图鉴，可将车辆编入首页六个槽位。缩略图来自实际 GLB 模型的离屏渲染。
- **日内瓦程序化街区。** 市区选区约 4 × 4.8 km，建筑全部由真实轮廓、高度与立面数据生成，不加载航测网格。草地使用高模草簇，湖面、岸线、码头与地形采用独立几何和程序化材质；立面与斜屋面使用 Blender 程序化与 ambientCG CC0 PBR 材质，并保留窗格、阳台、雨棚、店招、吊牌、告示与屋顶烟囱。
- **AI 陪跑与联机对战。** 单机可选 0–3 名 AI 和两种精简策略（`attack` 激烈超车、`pace` 稳健陪跑，旧存档策略自动映射），并在设置中按车辆选择策略；「激烈超车」采用 CEM 强化学习（32 轮多核并行策略搜索）在真实车辆物理仿真中训练出的 16 特征 × 6 动作策略网络（Follow / 左右切线超车 / Surge / FlatOut / Apex 高速过弯，含压弯心与高速过弯横向 G 预算），以**全程均速 `MeanKph`** 为唯一核心目标，不设碰撞/护栏罚分与超车安全拦截（碰撞只按物理掉速自然反馈）；实战使用训练同源的激进速度控制器（绕过通用 AutoPilot 的保守刹车与城市横向 G 上限），权重保存在 `assets/ai/overtake_policy.json` 并内置编译常量兜底；AI 极速增幅可在设置页用滑杆/热键在 `0%–10%` 间调整（默认 10%，可拉低至 0% 避免失衡）；联机由房主选地图/天气/房主车、客人调校自己的车辆，双端载入完成后同步 5 秒倒计时。
- **沿街细节。** 路缘、交通岛、标线与路灯取自测绘数据。人行道沿赛道两侧生成花岗岩缘石、错缝石板和过街缓坡。
- **天气。** 城市车库可直接选择晴天、薄云和雨天。降雨联动天空、雾、路面湿膜、积水涟漪、湖面波纹及人行道反光。
- **独立引擎音色与五曲歌单。** Ferrari、Audi、GR Supra 使用由 CC0 Freesound 实录重建的 APAB 采样库，C7、Camaro 与 McLaren P1 使用各自独立调校的合成 profile；C# 44.1 kHz 浮点混音，曲库含三首 Scott Buckley CC-BY 4.0 配乐与用户本地导入的《皇后大道东》《侏儒之歌》。主页固定循环第一首纯音乐 `Simulacra`，发车后加载并循环设置页选定的曲目。
- **街机爽感与半模拟细节并存。** 油门/刹车/倒车、速度敏感转向、手刹漂移、氮气增压、燃油消耗、坡度重力、越野抓地与滚阻、护栏约束、飞坡腾空与落地一应俱全；自动驾驶只用于演示、截图与回归测试。
- **氮气联动。** 飞坡落地后获得 `5s` 氮气喷射，道具模式加速路块提供 `6s` 氮气喷射；两者复用完整氮气推力、尾焰、灯光、镜头和音频反馈，同时触发只保留单通道不叠加。
- **完整的单机循环。** 赛事转播级 3D 展厅首页、设置面板、暂停、完赛结算与个人最佳自动存档；创意工坊按 `seed + 主题 + 长度` 独立记录；点击关闭按钮最小化到系统托盘，比赛中隐藏会自动暂停并存档。

## 赛道与模式

世界地图以日内瓦为起点。经典地图保留四条主题赛道和四城九境无尽远征。创意工坊从模式页直接进入四主题随机地貌赛道，车库内可重掷。

| 路线 / 模式 | 里程与形态 | 主题 | 场景与玩法亮点 |
| --- | --- | --- | --- |
| **香港维多利亚港环线** | 20.79 km · 中环穿城 B 线 · 闭环 | 世界地图 | 世界地图双拼卡片点选城市、香港日间或夜晚。游戏按工作日遮打道可通行设定，从中环出发沿维港驶向湾仔与会展，经红隧过海至尖沙咀，穿过旺角与西九龙，再由西隧返回中环；146 个官方独立地标场景与约 6,576 个合批测绘构件共同构成沿街建筑，搭配原生 4K/8K 贴图、镀锌钢护栏、双语隧道门头、行人天桥与有盖步道、维港日夜水面反光及地标夜景灯带 |
| **日内瓦湖岸环线** | 21.83 km · 闭环 | 世界地图 | 湖滨、跨河桥段、长直道和连续反向弯，共用车辆物理、计时、检查点和天气系统 |
| **天脊大奖赛环线** | 24.0 km · 闭环 | 雪峰高原 Alpine | 长直道、连续高速 S 弯、发卡弯与雪峰峡谷；4 座高精度 DEM 山体、2 座隧道与门架 |
| **赤杉拉力赛段** | 26.0 km · 开放点对点 | 红木雨林 Redwood | 巨杉林间连续大 S、反向弯与双发卡；湿滑路面考验四驱抓地与刹车点，冲过终点即完赛 |
| **落日峡谷冲刺** | 23.5 km · 闭环 | 赤漠峡谷 Dune | 金红晚霞下的红岩台地、沙丘中景、高速大弧弯、盲弯 S 段与风蚀砂岩拱门 |
| **云湾都会环线** | 18.6 km · 闭环 | 日光都会 City | 8,439 栋建筑体块、1,727 街区、17,244 棵扫描行道树、703 座塔体、6,201 段沿街立面；梧桐里老城、滨水港湾与南站枢纽连续展开 |
| **无尽地平线** | 54.0 km · 开放向前 | 四城九境 Endless | 日内瓦/香港/苏黎世/洛桑四城代表切片与冷杉林、赤漠过渡段交替衔接；双倍油箱（2×）仍有上限，燃油耗尽时按里程、速度与漂移结算 |
| **创意工坊** | 10.0–25.9 km · 随机路线 | 随机四主题 | 按种子生成随机地貌、环线或点对点路线，车库内按 `R` 重掷 |

主赛道现为约 20.79 km 的中环穿城 B 线，游戏按工作日遮打道可通行设定；现实中遮打道在周末及公众假期实施行人专区安排，游戏未复刻该时段限行。沿街建筑由约 6,576 个分块合批的测绘构件，以及 146 个保留原始实景贴图的官方独立地标场景组成；选定地标保留原生 4K/8K 贴图，采用原生 1.0 渲染比例、大厅可按 T 键或点选「白天 / 夜晚」胶囊切换昼夜、2× MSAA 与 8× 各向异性过滤。全图仍保留 10,192 段沿街立面、8,766 组实体窗扇、412 个立体店招和 2,190 处街具节点。绿化依据公开公园、海滨与道路中心线资料布置，仅保留约 106 棵经真实公园或海滨铺装核实的行道树，并在合适路段设置绿篱分隔带，不再全图均匀撒点。全图设有 19 处两端落墩的行人天桥与跨路段落，配合 5 段楼梯、45 段有盖步道和 7 条接楼连廊；护栏参照路政署 H 2130I Type 2 热浸镀锌钢护栏比例，红隧为双向两车道、西隧为双向三车道，入口设双语门头、车道指示与内部设施，维港水面区分日夜反光，13 处地标配有夜间灯带。为满足比赛净空和接地，部分模型调整了位置、比例或补入基座；这是面向游戏场景的改编，不代表现场测量，也不应视为 100% 实景测绘。主赛道已移除云湾街铺模块。店招文字和架空竞速桥仅为游戏设计，未按实地商号或工程复刻。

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

模式页和车库支持鼠标点击与键盘选择。驾驶使用键盘。

| 场景 | 按键 | 作用 |
| --- | --- | --- |
| 模式页 | 方向键 / `Enter` / `G` / `R` | 选择并进入模式、打开图鉴或进入工坊 |
| 车库 | `Esc` / `G` / `O` | 返回模式页、打开图鉴或设置 |
| 城市车库 | `Q` | 切换比赛天气 |
| 经典车库 | `←` / `→` 或 `A` / `D` | 切换赛道 |
| 车库 | `↑` / `↓` 或 `W` / `S` / `Tab` | 切换首页 6 车编组中的载具 |
| 经典车库 | `1–6` | 直选赛道或工坊卡片 |
| 车库 | `Enter` / `Space` | 发车 |
| 工坊车库 | `R` | 重掷四主题随机路线 |
| 加载 | `Esc` | 取消加载并返回车库 |
| 驾驶 | `W` / `S` 或 `↑` / `↓` | 油门 / 刹车与倒车 |
| 驾驶 | `A` / `D` 或 `←` / `→` | 转向 |
| 驾驶 | `Shift` / `Space` | 氮气增压 / 手刹漂移 |
| 驾驶 | `R` / `1–5` / `Esc` | 复位到赛道 / 局内换车（倒计时与冲线演出期间禁用）/ 暂停与设置 |

## 设置、存档与桌面体验

- **设置项：** 总音量、背景音乐独立音量、天气预设、转向灵敏度、背景音乐开关与滚轮切歌、AI 陪跑数量（0–3）、按车辆选择 AI 策略、AI 极速增幅（0%–10%）、道具模式、隐藏车辆解锁、返回车库与退出游戏；全部即时生效并持久化。
- **背景音乐曲库：** 内置三首 Scott Buckley CC-BY 4.0 纯音乐并保留用户本地提供的两首曲目；设置中心「曲库管理」可导入本地 MP3、修改标题/歌手、删除自管曲目或打开 `user://bgm` 目录。背景音乐链路内置 2× 增益（相对 1.0 满幅为 +6 dB，较旧版同档位约 +8 dB），默认设置下增益为 1.224，拉满为 2.0。
- **联机与陪跑：** 局域网/邀请码双人房间，房主选地图、天气与房主车，客人可调整自己的车；单机 AI 陪跑与联机均在全部赛车就位后执行 5 秒倒计时，归零前冻结物理与比赛计时。单机倒计时与 AI 数量无关，纯单人计时同样走发车仪式。
- **发车与冲线：** 倒计时在五盏发车灯下方显示剩余秒数、赛道 / 座驾 / 同场车数，每亮一盏灯响一声提示音，归零显示 `GO` 并响起发车音；结算页「再来一次」改用 3 秒短倒计时。冲线后先进入约 2 秒演出窗口（冻结输入、保留 HUD、显示 `FINISH` 与用时）再切到结算页；联机保持即时结算。剩余里程进入末段时提示一次「终点将至」。
- **加载：** 加载界面显示当前步骤与已用秒数，按 `Esc` 可随时取消并返回车库。
- **个人记录：** 完赛后自动写入 `user://apex_profile.cfg`。官方路线按赛道记录最佳用时、极速、最高分、最远里程、完赛次数与使用车辆；创意工坊按 `seed + 主题 + 长度` 独立分桶；无尽模式记录最远里程与最高分；非无尽模式未完赛不落盘。结算页在刷新个人最佳之外，还会显示本次用时与原纪录的差值。
- **系统托盘：** 点击窗口关闭按钮隐藏到系统托盘；比赛中隐藏会先自动暂停并保存存档。左键托盘图标恢复窗口，右键原生菜单可选择“显示主窗口”或“退出游戏”。
- **本地资源。** 单人比赛从本机加载地图、车辆和音频。联机需通过「联机竞速」创建或加入房间。

## 技术架构

| 层次 | 实现 |
| --- | --- |
| 引擎与渲染 | Godot 4.8 stable Mono · Forward+（Vulkan）· 基准窗口 1600×900，`canvas_items` 拉伸 |
| 语言与运行时 | C# 12 · `net10.0` · `Nullable=enable` · 自包含 Windows x64 导出（.NET 10 运行时随包） |
| 车辆物理 | 自研确定性“路线空间”车辆动力学（非第三方刚体库）：纵向动力/阻力/燃油、横向抓地与手刹漂移、坡度重力、越野滚阻、护栏约束、扫掠障碍、飞坡腾空与落地 |
| 天空与天气 | 4 张 Poly Haven CC0 Pure Sky 4K HDR；Alpine / Redwood / Dune / City 各 3 套天气预设；天空/雾/曝光联动，三层 GPU 雨幕（约 2,340 粒子）、湿膜/积水/涟漪与 SSR |
| 道路与地形 | 共享 PBR 道路/地形/山体/建筑着色器；路面细节、磨损标线；4 座 DEM 高度场山体，每座 327,680 三角面、164,673 顶点 |
| 音频 | APAB v1 引擎采样库 + C# 44.1 kHz 浮点合成混音；进气/涡轮/路面/风噪、氮气、碰撞、检查点与 UI 提示音；六车独立引擎音色；五首 MP3 配乐独立控制、主页固定首曲与关卡内循环 |
| 场景规模 | 云湾都会包含 8,439 栋建筑体块、1,727 个街区、17,244 棵树、703 座塔体和 6,201 段沿街立面 |
| 数据持久化 | Godot `ConfigFile` → `user://apex_profile.cfg`（可用 `APEX_PROFILE_PATH` 重定向做冷启动 QA） |
| 运行方式 | Godot 原生导出，外置资源由 `RuntimeAssets` 从可执行文件同级 `assets/` 目录读取 |

### 工程亮点：17,244 棵百万面行道树的运行期几何 LOD

云湾都会旧版几乎无法启动与操控，根因不是建筑总量，而是 **17,244 棵行道树直接重复绘制百万面级扫描网格**（`tree_small_02` 单株 2,062,487 面，`fir_sapling_medium` 单株 685,046 面）。

- **当前方案：** `CityTreeKit.cs` 直接读取全精度扫描树，在运行期从同一网格生成并压实纯几何 LOD，不使用离线烘焙目录、纸片树冠替身或独立低模。近景保留完整扫描细节，中远景各档保持至少 10,000 三角面与完整叶冠体积，并按 `Hero / Street / Far` 距离带和空间格分块 `MultiMesh`。
- **全图流送：** `SceneStreamingDirector.cs` 对已显示分块做提前激活与迟滞控制；`MidgroundKit.cs` / `MidgroundLod.cs` 生成同源高面数中景档，`FarShellKit.cs` 生成不少于 1 万面的纯几何远景外壳，日志确认 `impostors=0`。
- **验证边界：** 当前仅在 RTX 4060 Laptop + Vulkan Forward+ 验证，帧耗随赛道、天气和视角变化；架构与分档细节见 **[docs/architecture/TECHNICAL_ARCHITECTURE.md](docs/architecture/TECHNICAL_ARCHITECTURE.md)**。

## 从源码构建与重新打包

**环境要求：** Windows x64、Godot 4.8 stable Mono（含 Windows Desktop 导出模板）、.NET 10 SDK、Python 3（仅重新打包需要；本机已验证 3.11.7）。

源码重建需要与本版本匹配的完整包。将 `release/godot/assets/` 复制到 `engine/assets/`，保持原有子目录结构。

```powershell
# 从仓库根目录执行，按本机安装位置设置 Godot 与 .NET 路径
$Repo   = (Resolve-Path .).Path
$Dotnet = 'D:\Tools\dotnet\dotnet.exe'
$Godot  = 'D:\Tools\Godot\4.8-stable-mono\Godot_v4.8-stable_mono_win64\Godot_v4.8-stable_mono_win64_console.exe'

# 0. 暂存运行时资源到引擎目录（大体积副本，不提交）
robocopy "$Repo\release\godot\assets" "$Repo\engine\assets" /MIR /XF *.import
if ($LASTEXITCODE -ge 8) { throw "Asset staging failed" }

# 1. 构建 C# 工程
Set-Location engine
& $Dotnet restore .\ApexOverflowNative.csproj --ignore-failed-sources --nologo
& $Dotnet build .\ApexOverflowNative.csproj -c Release --no-restore --nologo

# 2. 导出 Windows 版
& $Godot --path . --export-release 'Windows Desktop' "$Repo\release\godot\Horizons.exe"

# 3. 更新外置资源并打包
robocopy .\assets "$Repo\release\godot\assets" /E /XF *.import
if ($LASTEXITCODE -ge 8) { throw "Asset copy failed" }
Set-Location $Repo
python tools/01_delivery/package_native_zip.py
```

- 导出后需确认 `release/godot/data_ApexOverflowNative_windows_x86_64/ApexOverflowNative.dll` 已更新，且 `assets/` 已完整镜像；否则 4K 天空、城市高模与音频会缺失。
- `tools/01_delivery/package_native_zip.py` 写入临时 ZIP64 文件，校验所有条目及 CRC 后替换 `release/Horizons-v1.0-win64.zip`。执行 `python tools/01_delivery/package_native_zip.py --check-only` 可预检文件清单。复核压缩包时运行 `python tools/01_delivery/package_native_zip.py --verify release/Horizons-v1.0-win64.zip`。
- `tools/01_delivery/package_source_lite.py` 生成根目录 `Horizons-source-lite.zip` 轻量源码归档：包含源码、工具、文档、离线美术源和 `release/godot/assets/` 资源，不包含可执行文件、`.git`、缓存、`logs/` 与 `.tools/`；用于迁移或从源码重建，不是可直接运行的完整 Windows 包。
- 修改扫描树、中景或远景参数后直接重新构建导出，运行期会即时生成几何 LOD，无需额外烘焙步骤。完整目录边界、赛道数据、CLI 探针与已知限制见 [docs/architecture/TECHNICAL_ARCHITECTURE.md](docs/architecture/TECHNICAL_ARCHITECTURE.md) 与 [engine/README.md](engine/README.md)。

## 本地自检

从仓库根目录对当前导出运行自检，检查控制台和日志中的 `RESULT`。地图文件清单、ZIP 校验和实机试跑各自使用对应的运行结果。

```powershell
$exe = '.\release\godot\Horizons.exe'
Start-Process -FilePath $exe -ArgumentList @('--headless', '--', '--selftest') -Wait -PassThru -WindowStyle Hidden
```

## 已知边界

1. **地图精度与性能。** 日内瓦街区采用程序化建筑几何，外墙与屋面叠加 12 层外墙、3 层屋面的 PBR 材质贴图（Blender 烘焙与 ambientCG CC0），近景保留窗框、阳台、店招和告示构件，远景由立面着色器继续绘制窗格与楼层。实际帧耗受显卡、天气和驾驶视角影响。
2. **输入。** 驾驶使用键盘。设置中可以调整转向灵敏度、天气、音量和音乐。
3. **语言：** 界面与文案目前为简体中文，尚未提供英文或其他语言切换。
4. **场景适配。** 赛道对路宽、净空及标高做了适配。香港工坊和云湾都会的部分街道使用模块化立面。
5. **观众动画：** Rocketbox 写实观众为静态烘焙姿态，不含逐帧骨骼动画。
6. **贴图。** 部分第三方 glTF 的 UV 通道不同，加载器会回退至基础颜色贴图的 UV。
7. **声音。** 引擎声和配乐的实际响度受设备与系统音量影响。
8. **导出签名。** 当前为本地未签名的 Windows 构建。
9. **历史版本：** 早期基于 Three.js + Rapier 的网页版与 .NET 8 WebView2 外壳已从当前工作树移除，仅保留在 Git 历史中；当前版本不加载任何网页运行时。

## 第三方许可与致谢

地图数据、模型、照片及音频的来源、作者与修改说明详见 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)。

| 资产 / 组件 | 用途 | 许可与署名 |
| --- | --- | --- |
| **Godot Engine 4.8** | 游戏引擎与导出运行时 | MIT · Godot Engine contributors |
| **日内瓦** | 程序化街区、道路、地形与水体（PBR 立面/屋面贴图见下行） | SITG / État de Genève · © swisstopo · © OpenStreetMap contributors |
| **ambientCG CC0 PBR 材质**（17 套） | Blender 统一材质库、外墙 4 层与屋面 3 层材质扩充 | CC0 1.0 · https://ambientcg.com/license（完整 ID 清单见 `THIRD_PARTY_NOTICES.md`） |
| **香港工坊** | 路网、街区与地标模型 | 香港特别行政区政府地政总署、运输署、DATA.GOV.HK、Open3Dhk · © OpenStreetMap contributors |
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
- 可复现的操作步骤，以及截图或 `%APPDATA%\Godot\app_userdata\Horizons\logs` 下的日志。

---

<div align="center">

**HORIZONS v23** · Built with Godot 4.8 Mono & C# · Offline & LAN on Windows x64

如果这个项目让你感受到了一点速度与风景，欢迎点一个 ⭐ Star。

</div>
