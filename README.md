# APEX OVERFLOW

> **Godot 4.8 Mono 原生桌面高模竞速 / 无尽远征 / 创意工坊**。完全离线运行，不加载浏览器、WebView2、Node.js 或在线资源。

![APEX OVERFLOW · 云湾都会实拍](docs/screenshots/city-v21/city-start-v21.png)

## 直接开玩

- 本机：双击桌面快捷方式 **APEX OVERFLOW**，或根目录 `启动游戏.bat`，或直接运行 `release/godot/ApexOverflow.exe`。
- 分发：解压 `release/APEX-OVERFLOW-v1.0-win64.zip` 后双击包内 `启动游戏.bat`。
- 完整包自包含 Windows 导出版、.NET 10 运行时、1.1 GB 建模/天空/音频资产、源码、全部整理后的文档、验收日志与最终实拍。
- Git 仓库仅跟踪源码、文档与最终截图；`engine/ApexOverflow/assets/` 与 `release/` 体积大，通过完整 zip / GitHub Release 分发。从源码重建时，将完整包内 `release/godot/assets/` 复制到 `engine/ApexOverflow/assets/`。

## v21 性能修复

云湾都会旧版几乎无法启动/操控的根因是 **17,244 棵行道树直接重复绘制百万面级扫描网格**（`tree_small_02` 单株 2,062,487 面，`fir_sapling_medium` 单株 685,046 面），并非建筑总量无法渲染。

本轮已将扫描树从同一全精度网格预烘焙为显式 LOD，并按来源 + 空间格 + 距离带分块 MultiMesh；同时收紧屋顶塔冠/街屋/远塔可见距离与阴影预算：

| 阶段 | 实测帧耗（RTX 4060 Laptop / Vulkan Forward+） |
| --- | ---: |
| 修复前 | 约 1260.6 ms/帧 |
| 最终导出静止 90 帧（复核） | **47.4 ms/帧**（后半段 43.6 ms）；同版前一轮 45.7 / 41.7 ms，启动约 15 s |
| 自动行驶 240 帧（最终裁减前一轮） | **43.9 ms/帧**（后半段 40.2 ms） |

完整根因、LOD 面数表、分档距离与接口说明见 [docs/TECHNICAL_ARCHITECTURE.md](docs/TECHNICAL_ARCHITECTURE.md)；原始日志见 [docs/evidence/v21/](docs/evidence/v21/)。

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

## 最终实拍

以下均为导出版 `release/godot/ApexOverflow.exe` 在 1600×900、Vulkan Forward+ 下实拍；完整图片见 `docs/screenshots/ui-v20/` 与 `docs/screenshots/city-v21/`。

| 首页 · 赛事转播级界面 | 设置 · 音量 / 天气 / 灵敏度 / 音乐 / 退出 |
| --- | --- |
| ![首页](docs/screenshots/ui-v20/01-lobby-initial.png) | ![设置](docs/screenshots/ui-v20/10-settings-final.png) |
| **创意工坊 · 随机线路** | **创意工坊 · 实机发车** |
| ![工坊首页](docs/screenshots/ui-v20/02-lobby-workshop.png) | ![工坊发车](docs/screenshots/ui-v20/05-race-workshop-start.png) |
| **云湾都会 · 性能修复后起始画面** | **云湾都会 · 自动行驶** |
| ![云湾都会](docs/screenshots/city-v21/city-start-v21.png) | ![云湾都会自动行驶](docs/screenshots/city-v21/city-auto-v21.png) |
| **创意工坊 · 都会主题** | **赛后结算与个人记录** |
| ![工坊都会](docs/screenshots/ui-v20/14-export-workshop-city.png) | ![结算](docs/screenshots/ui-v20/08-results.png) |

## 验证摘要

- **迁移后构建：** `engine/ApexOverflow` 下 `dotnet build -c Release --no-restore`，**0 warning / 0 error**。
- **导出版自检：** 退出码 0，`RESULT PASS failures=0`；`PROFILE_PROBE PASS`、`WORKSHOP_ROUTE_PROBE PASS seeds=120`、`GameAudioProbe PASS`。
- **云湾都会性能：** 1260.6 → 47.4 ms/帧（静止 90 帧；同版两轮 45.7–47.4 ms），约 27 倍提升。
- **资源同步：** `engine/ApexOverflow/assets` 与 `release/godot/assets` 均为 **457 文件 / 1,160,060,816 字节**，完全一致。
- **多机位巡检：** v20 基线 9 图 × 64 机位 = 576 张实拍，`err=Ok` 576/576；城市与工坊城市四项净空 `violations=0`。
- **端到端 QA：** `flow=full pass=101 fail=0`、冷启动回读 `pass=18 fail=0`、退出冒烟退出码 0、`JumpAudit PASS`。
- 详见 [docs/ACCEPTANCE.md](docs/ACCEPTANCE.md) 与 [docs/evidence/](docs/evidence/)。

## 目录结构

```text
D:\RACING GAME\
├─ README.md / PACKAGE-INFO.md / THIRD_PARTY_NOTICES.md / 启动游戏.bat
├─ engine/ApexOverflow/     # 核心引擎：Godot 工程、C# 源码、场景、工具与 assets 资源库
├─ docs/                    # 技术架构、验收、设计/工程/调研/审计、日志证据与实拍
├─ tools/package_native_zip.py  # 完整包打包脚本
└─ release/                 # 本地可运行版、完整 zip（Git 忽略）
```

资源分类：`engine/ApexOverflow/assets/models`（车辆/建筑/树/街具）、`nature`（山体/植物/岩石/地表）、`crowd`（人物与烘焙观众）、`sky`（4K 天空）、`audio`（引擎 bank/BGM）、`fonts`。完整文档索引见 [docs/README.md](docs/README.md)。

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

