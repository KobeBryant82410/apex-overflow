# Horizons Native · Godot 4.8 Mono

HORIZONS 的 Windows 原生桌面实现。场景、车辆、天气、音频、物理、HUD、首页、设置与存档全部由 Godot 4.8（Forward+ / Vulkan）与 C# 运行，不依赖浏览器、WebView2、Node.js 或在线服务。

完整架构、赛道数据、构建参数与 QA 约定见 [`../docs/architecture/TECHNICAL_ARCHITECTURE.md`](../docs/architecture/TECHNICAL_ARCHITECTURE.md)。

## 目录与资源边界

| 路径 | 内容 |
| --- | --- |
| `project.godot` / `export_presets.cfg` | Godot 工程与 Windows Desktop 导出配置（相对输出 `../release/godot/Horizons.exe`） |
| `scripts/` | C# 核心：`GameRoot*`、`GameData`、路线与地图、物理、天气、音频、AI、联机、存档、QA |
| `scenes/` | `Main.tscn`、`CityVisionPreview.tscn` |
| `tools/` | `rebuild_engine_banks.py`（当前引擎声重建；原始采样输入统一放在 `../art_sources/audio_sources/`） |
| `assets/` | **仅构建时暂存**：从 `../release/godot/assets/` 镜像而来，Git 忽略，不长期保存 |

唯一运行时资源库是仓库根目录的 `release/godot/assets/`（约 6.08 GiB）。引擎目录只跟踪源码、场景、配置和工具，不跟踪大体积二进制资源。资源解析由 `scripts/RuntimeAssets.cs` 负责：优先读取可执行文件同级的外部 `assets/`，不存在时再回退到 PCK 内嵌资源；glTF/GLB 使用 `GltfDocument` 在运行期解析并缓存模板。

## 构建与导出

在仓库根目录执行完整步骤（包括先镜像 `release/godot/assets/` 到 `engine/assets/`、再构建导出并同步回外置资源库），命令见根目录 [README.md](../README.md#从源码构建与重新打包) 或 [TECHNICAL_ARCHITECTURE.md](../docs/architecture/TECHNICAL_ARCHITECTURE.md#7-构建导出与打包)。

本机验证环境：

- `.NET SDK 10.0.405`：`D:\Tools\dotnet\dotnet.exe`
- Godot 4.8 stable Mono：`D:\Tools\Godot\4.8-stable-mono\Godot_v4.8-stable_mono_win64\Godot_v4.8-stable_mono_win64_console.exe`
- Python 3.11.7：`python`

注意事项：

- 导出使用 Godot 窗口版/控制台包装器，不使用 headless 模式执行 Mono 导出。
- 导出后确认 `release/godot/data_ApexOverflowNative_windows_x86_64/ApexOverflowNative.dll`、`Horizons.pck` 与外部 `assets/` 均已更新。
- 修改地图生成器后，把生成结果同步回 `release/godot/assets/`，不要把暂存目录提交到 Git。

## 高模树木与场景流送（当前）

- `scripts/CityTreeKit.cs` 直接读取全精度扫描树，在运行期从同一网格生成并压实纯几何 LOD；不使用离线烘焙目录、纸片树冠替身或独立低模。各档保持至少 10,000 三角面与完整叶冠体积，按 `Hero / Street / Far` 距离带和 96/192 m 空间格分块 `MultiMesh`，同树种档位在共享空间格边界直接交接。
- `scripts/SceneStreamingDirector.cs` 按空间格预激活可见分块并加迟滞范围，避免高速行驶时树木或地标闪烁。
- `scripts/MidgroundKit.cs` 与 `MidgroundLod.cs` 生成同源高面数中景几何档；`FarShellKit.cs` 生成 5 档纯几何远景外壳并要求最远档不少于 10,000 三角面，日志诊断包含 `impostors=0`。
- 运行时资源目录不包含 `assets/models/city_trees_scan/baked/`、`impostor.png` 或 `impostor.json`。修改扫描树源后直接重新构建并导出即可，无需额外烘焙步骤。

## 内容与操作

正式赛道目录：

| 路线 | 长度 / 形态 | 说明 |
| --- | --- | --- |
| `geneva` 日内瓦湖岸环线 | 21,828.725 m 闭环 | 世界地图；程序化街区与湖岸 |
| `hongkong` 香港维多利亚港环线 | 19,722.29 m 闭环 | 世界地图；日间/夜景，外墙材质与实景建筑 |
| `zurich` 苏黎世双河环线 | 21,382.414 m 闭环 | 数据文件齐全时可用 |
| `apex-grand` 天脊大奖赛 | 24,000 m 闭环 | Alpine |
| `redwood-rally` 赤杉拉力 | 26,000 m 开放点对点 | Redwood |
| `dune-canyon` 落日峡谷 | 23,500 m 闭环 | Dune |
| `neon-metropolis` 云湾都会 | 18,600 m 闭环 | City |
| `endless-horizon` 无尽地平线 | 42,000 m 开放向前 | Endless |
| `workshop` 创意工坊 | 默认 18,000 m；随机 10,000–26,000 m | 四主题随机地貌，模式页直达，种子可重掷 |

载具在运行期直接加载全精度 GLB：Gallery 共 22 款（21 款公开 + 隐藏 McLaren P1 900HP），首页可编辑 6 车编组；卡片与槽位使用真实 GLB 离屏渲染的 640×360 缩略图，完整署名见仓库 `THIRD_PARTY_NOTICES.md`。

- 大厅：方向键/`A/D` 选择，`Enter/Space` 发车，`O` 设置，`G` 打开 Gallery，`R` 重掷工坊。
- 驾驶：`W/S` 油门/刹车，`A/D` 或方向键转向，`Shift` 氮气，`Space` 手刹，`R` 复位，`1–5` 换车，`Esc` 暂停/设置。
- 设置：主音量、天气、转向灵敏度、背景音乐开关与滚轮切歌、AI 陪跑 0–3 名及按车策略、AI 极速增幅 0%–10%、道具模式、隐藏车辆解锁、返回大厅、退出；存档写入 `user://apex_profile.cfg`。

## 自检

从仓库根目录对当前导出运行自检：

```powershell
$exe = '.\release\godot\Horizons.exe'
$p = Start-Process -FilePath $exe -ArgumentList @('--headless', '--', '--selftest') -Wait -PassThru -WindowStyle Hidden
$p.ExitCode
```

`--` 后可用参数：`--track=`、`--vehicle=`、`--screen=race`、`--s=<米>`、`--weather=0/1/2`、`--frames=<n>`、`--screenshot=<路径>`、`--auto`、`--auto-nitro`、`--qa-flow=full|verify-profile|quit-smoke`。常用诊断开关还包括 `--hk-no-facades`。

## 已知边界

- 仅在 RTX 4060 Laptop + Vulkan Forward+ 环境验证，未做低配 GPU 基准；实际帧耗随赛道、天气和视角变化。
- `GameRootModes.cs` 中香港卡片仍显示旧文案 `10.00 KM`，当前实际赛道数据为 19,722.29 m；修改 UI 文案需重新构建导出。
- Rocketbox 观众为静态烘焙姿态，无逐帧骨骼动画。
- 部分第三方 glTF 会输出 UV 通道差异警告；完整面数仍正常加载，自检 `errors=0`。
- 自研车辆物理为街机/半模拟手感，不等价于完整轮胎热力学/悬架仿真。
