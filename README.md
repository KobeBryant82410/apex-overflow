# APEX OVERFLOW

> **Godot 4.8 Mono 原生桌面高模竞速 / 无尽远征 / 创意工坊**。完全离线运行，不加载浏览器、WebView2、Node.js 或在线资源。

## 直接开玩

- 本机：双击桌面快捷方式 **APEX OVERFLOW**，或根目录 `启动游戏.bat`，或直接运行 `release/godot/ApexOverflow.exe`。
- 分发：解压 `release/APEX-OVERFLOW-v1.0-win64.zip` 后双击包内 `启动游戏.bat`；在线完整包位于 [GitHub Releases · v1.0.0-godot](https://github.com/KobeBryant82410/apex-overflow/releases/tag/v1.0.0-godot)。
- 点击窗口关闭按钮会最小化到系统托盘；左键托盘图标恢复窗口，右键菜单可返回主窗口或退出游戏。
- 完整包自包含 Windows 导出版、.NET 10 运行时、建模/天空/音频资产、源码与核心技术文档。
- Git 仓库仅跟踪源码与核心技术文档；`engine/ApexOverflow/assets/` 与 `release/` 体积大，通过完整 zip / GitHub Release 分发。从源码重建时，将完整包内 `release/godot/assets/` 复制到 `engine/ApexOverflow/assets/`。

## v22 修复与当前状态

- **城市树冠完整性：** 修复云湾都会中后段树 LOD 把独立叶片压塌导致“跑到一半没叶子”的问题。近景保留完整扫描树高模；中远景保留原生扫描枝干与树皮，并用同一棵扫描树烘焙的正/侧双面树冠替身替换被压塌的叶片层；替身缺失时回退到仍保有完整叶片的 L3，不再使用只剩枝干的版本。
- **系统托盘：** 点击窗口关闭按钮隐藏到系统托盘；比赛中隐藏会自动暂停并保存存档。左键托盘图标恢复窗口，右键原生菜单可选择“显示主窗口”或“退出游戏”。
- **文档与包体：** 文档只保留 `docs/TECHNICAL_ARCHITECTURE.md`；完整包包含 800 个文件，CRC 与必含/禁止项检查全部通过。

### v21 云湾都会性能修复

云湾都会旧版几乎无法启动/操控的根因是 **17,244 棵行道树直接重复绘制百万面级扫描网格**（`tree_small_02` 单株 2,062,487 面，`fir_sapling_medium` 单株 685,046 面），并非建筑总量无法渲染。

本轮已将扫描树从同一全精度网格预烘焙为显式 LOD，并按来源 + 空间格 + 距离带分块 MultiMesh；同时收紧屋顶塔冠/街屋/远塔可见距离与阴影预算：

| 阶段 | 实测帧耗（RTX 4060 Laptop / Vulkan Forward+） |
| --- | ---: |
| 修复前 | 约 1260.6 ms/帧 |
| 最终导出静止 90 帧（复核） | **47.4 ms/帧**（后半段 43.6 ms）；同版前一轮 45.7 / 41.7 ms，启动约 15 s |
| 自动行驶 240 帧（最终裁减前一轮） | **43.9 ms/帧**（后半段 40.2 ms） |

完整根因、LOD 面数表、分档距离与接口说明见 [docs/TECHNICAL_ARCHITECTURE.md](docs/TECHNICAL_ARCHITECTURE.md)。

## 当前内容

| 模块 | 实现 |
| --- | --- |
| 官方路线 | 天脊大奖赛 24.0 km 闭环；赤杉拉力 26.0 km 点对点；落日峡谷 23.5 km 闭环；云湾都会 18.6 km 城市闭环；无尽地平线 42.0 km 四象 14 章燃油远征 |
| 创意工坊 | 随机主题 + 夸张不对称闭环；10.0–25.9 km；同 seed/theme/length 完全确定；`RunProbe(120)` 验证无自交、最小半径 62.1 m |
| 四台高模载具 | Ferrari 458 Apex GT 358,788 面；Audi 90 quattro GTO 199,748 面；Ranger Raptor T4 983,460 面；GR Supra A90 1,443,726 面 |
| 云湾都会 | 8,439 栋建筑体块、1,727 街区、17,244 棵树、703 座塔体、6,201 段沿街立面；四项净空审计 `violations=0`；不生成飞坡与旧重复天际线 |
| 场景与自然 | 4 座 327,680 面 DEM 山体；Poly Haven 扫描植物/岩石与预烘焙城市树 LOD；中景林带/沙丘/都会层；高模门架、看台、广告牌、路标、隧道、飞坡 |
| 观众 | Rocketbox 写实人物起点/检查点看台；静态烘焙姿态，已修复高度叠加与接地断言 |
| 音频 | 四车 CC0 实录音频采样库统一重建 + 44.1 kHz 浮点混音；`GameAudioProbe PASS`、`hardClip=0`、`worstPeak=0.318` |
| 背景音乐 | Scott Buckley 三首 CC-BY 4.0：`Simulacra`、`Race The Sun`、`Terminus`；设置可开关与切歌 |
| 天气与天空 | 每主题 3 套天气预设；4 张 Pure Sky 4K HDR 全景天空；三层 GPU 雨幕、湿膜/积水/涟漪与 SSR |
| 首页/设置/存档 | 赛事转播级 3D 展厅首页；音量/天气/灵敏度/音乐/返回大厅/退出；赛后自动写个人最佳，工坊按 seed 独立记录 |

## 操作

| 场景 | 按键 | 作用 |
| --- | --- | --- |
| 大厅 | `←/→` / `A/D` | 切换 6 项赛道（含创意工坊） |
| 大厅 | `↑/↓` / `W/S` / `Tab` | 切换 4 台载具 |
| 大厅 | `1–6` / `1–4` | 直选赛道 / 载具 |
| 大厅 | `Enter` / `Space` | 发车 |
| 大厅 | `O` / `R` | 打开设置 / 重掷创意工坊 |
| 驾驶 | `W/S` / `↑/↓` | 油门 / 刹车与倒车 |
| 驾驶 | `A/←` / `D/→` | 转向 |
| 驾驶 | `Shift` / `Space` | 氮气 / 手刹漂移 |
| 驾驶 | `R` / `1–4` / `Esc` | 复位 / 局内换车 / 暂停与设置 |

## 验证摘要

- **构建与导出：** `dotnet build -c Release --no-restore` 为 **0 warning / 0 error**；Godot Windows Desktop 导出成功并同步资源。
- **导出版自检：** 退出码 0，`RESULT PASS failures=0`；`CITY_TREE_PROBE assets=8 fullScanTris=10,990,132 impostors=8 PASS`、`PROFILE_PROBE PASS`、`WORKSHOP_ROUTE_PROBE PASS seeds=120`、`GameAudioProbe PASS`（`hardClip=0`、`worstPeak=0.318`）。
- **云湾都会全程树冠：** 已在 0% / 8.7% / 25% / 50% / 75% 五处里程实拍确认完整树冠；城市与工坊城市四项净空 `violations=0`。
- **云湾都会性能：** v21 静止 90 帧基线 47.4 ms/帧；v22 五处里程实拍平均帧耗约 26–61 ms。历史基线相对修复前 1260.6 ms/帧提升约 27 倍。
- **资源同步：** `engine/ApexOverflow/assets` 与 `release/godot/assets` 均为 **461 文件 / 1,160,857,695 字节**，逐文件一致。
- **完整包：** `APEX-OVERFLOW-v1.0-win64.zip` 共 800 个文件、约 1.28 GB（1218.4 MiB）；ZIP CRC 全量检查通过，必含项齐全、禁止项为空。
- 技术实现与验证说明详见 [docs/TECHNICAL_ARCHITECTURE.md](docs/TECHNICAL_ARCHITECTURE.md)。

## 目录结构

```text
D:\RACING GAME\
├─ README.md / PACKAGE-INFO.md / THIRD_PARTY_NOTICES.md / 启动游戏.bat
├─ engine/ApexOverflow/     # 核心引擎：Godot 工程、C# 源码、场景、工具与 assets 资源库
├─ docs/                    # 核心技术架构文档
├─ tools/package_native_zip.py  # 完整包打包脚本
└─ release/                 # 本地可运行版、完整 zip（Git 忽略）
```

资源分类：`engine/ApexOverflow/assets/models`（车辆/建筑/树/街具）、`nature`（山体/植物/岩石/地表）、`crowd`（人物与烘焙观众）、`sky`（4K 天空）、`audio`（引擎 bank/BGM）、`fonts`。核心技术文档见 [docs/TECHNICAL_ARCHITECTURE.md](docs/TECHNICAL_ARCHITECTURE.md)。

## 从源码构建与重新打包

```powershell
$env:DOTNET_ROOT='D:\Tools\dotnet'; $env:PATH="D:\Tools\dotnet;$env:PATH"
Set-Location 'D:\RACING GAME\engine\ApexOverflow'
& 'D:\Tools\dotnet\dotnet.exe' restore .\ApexOverflowNative.csproj --ignore-failed-sources --nologo
& 'D:\Tools\dotnet\dotnet.exe' build .\ApexOverflowNative.csproj -c Release --no-restore --nologo

$godot='D:\Tools\Godot\4.8-stable-mono\Godot_v4.8-stable_mono_win64\Godot_v4.8-stable_mono_win64_console.exe'
& $godot --path . --export-release 'Windows Desktop' 'D:/RACING GAME/release/godot/ApexOverflow.exe'
robocopy .\assets 'D:\RACING GAME\release\godot\assets' /MIR

python 'D:\RACING GAME\tools\package_native_zip.py'
```

## 如实边界

- 画面与性能仅在 RTX 4060 Laptop + Vulkan Forward+ 环境验证，未做低配 GPU 基准。
- 云湾都会沿街立面仍存在模块化组合重复，不等同于 AAA 手工美术上限。
- Rocketbox 观众为烘焙姿态，不含逐帧骨骼动画。
- 部分第三方 glTF 会输出 UV 通道差异警告并回退 base-color UV；导出版自检 `errors=0`，属于已知非阻塞提示。
- 音频已通过客观指标、循环接缝与运行时探针，不等于所有设备上的主观听感承诺。
- 历史 Three.js / WebView2 源码已从当前工作树移除，保留于 Git 历史与 `v1.0.0` Release。

