# Apex Overflow Native · Godot 4.8 Mono

APEX OVERFLOW 的 Windows 原生桌面实现。全部场景、车辆、天气、音频、物理、HUD、首页、设置与存档由 Godot 4.8（Forward+ / Vulkan）与 C# 运行，不依赖浏览器、WebView2、Node.js 或在线服务。

完整技术架构见 [`../../docs/TECHNICAL_ARCHITECTURE.md`](../../docs/TECHNICAL_ARCHITECTURE.md)。

## 目录

| 路径 | 内容 |
| --- | --- |
| `project.godot` / `export_presets.cfg` | Godot 工程与 Windows Desktop 导出配置（相对输出 `../../release/godot/ApexOverflow.exe`） |
| `scripts/` | C# 核心：`GameRoot`、路线、物理、云湾都会、天气、音频、首页、存档、QA |
| `scenes/` | `Main.tscn`、`CityVisionPreview.tscn` |
| `assets/models/` | 车辆 GLB（含隐藏 McLaren P1）、城市塔楼/街屋/街具、全精度扫描行道树与同源几何 LOD |
| `assets/nature/` | DEM 山体、Poly Haven 植物/岩石与地表贴图 |
| `assets/crowd/` | Rocketbox 人物模型、动画与烘焙观众 |
| `assets/sky/` | 4 张 Pure Sky 4K HDR |
| `assets/audio/` | 三车 `.gab.gz` 引擎采样 bank、五首 BGM（三首 CC-BY + 两首用户本地提供）与来源说明 |
| `assets/fonts/` | 中文与数字/英文 UI 字体 |
| `tools/` | `rebuild_engine_banks.py`（当前引擎采样库生成器）、`audio-sources/`、历史生成器 |

`assets/` 与 `../../release/godot/assets/` 逐文件同步；Git 忽略这份大体积二进制资产，完整包中随 `release/godot/` 分发。

## 构建与导出

```powershell
$env:DOTNET_ROOT='D:\Tools\dotnet'; $env:PATH="D:\Tools\dotnet;$env:PATH"
$env:DOTNET_MULTILEVEL_LOOKUP='0'; $env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$env:MSBUILDDISABLENODEREUSE='1'; $env:NUGET_CERT_REVOCATION_MODE='offline'
$env:DOTNET_NUGET_SIGNATURE_VERIFICATION='false'

Set-Location 'D:\APEX OVERFLOW 轻量版\engine\ApexOverflow'
& 'D:\Tools\dotnet\dotnet.exe' restore .\ApexOverflowNative.csproj --ignore-failed-sources --nologo
& 'D:\Tools\dotnet\dotnet.exe' build .\ApexOverflowNative.csproj -c Release --no-restore --nologo

$godot='D:\Tools\Godot\4.8-stable-mono\Godot_v4.8-stable_mono_win64\Godot_v4.8-stable_mono_win64_console.exe'
& $godot --path . --export-release 'Windows Desktop' 'D:/APEX OVERFLOW 轻量版/release/godot/ApexOverflow.exe'
robocopy .\assets 'D:\APEX OVERFLOW 轻量版\release\godot\assets' /MIR
```

- 导出必须使用窗口模式 Godot；Mono headless 导出失败。
- 导出后同步 `assets/`，否则 4K 天空、城市高模与音频会缺失。
- 打包完整 zip：`python D:\APEX OVERFLOW 轻量版\tools\package_native_zip.py`。

## 高模树木与场景渲染（当前）

`CityTreeKit.cs` 直接读取全精度扫描树，在运行期从同一网格生成并压实几何 LOD；不使用离线烘焙目录、纸片树冠替身或独立低模。近景保留完整扫描细节，中远景全部维持至少 10,000 三角面与完整叶冠体积，并按 `Hero / Street / Far` 距离带分块 MultiMesh。

同树种各 LOD 档共享 96 m 空间格中心，相邻档位保留交叉渐隐带并采用逐实例淡入淡出；`SceneStreamingDirector.cs` 为已显示分块增加迟滞范围，避免高速行驶时树木或地标闪烁。中景由 `MidgroundKit.cs` 与 `MidgroundLod.cs` 生成高面数同源几何档，远景由 `FarShellKit.cs` 生成纯几何高模外壳，三者共同保持全图流式闭环。

运行时资源目录不再包含 `assets/models/city_trees_scan/baked/`、`impostor.png` 或 `impostor.json`。修改扫描树源后直接重新构建并导出即可，无需额外烘焙步骤。

## 内容与操作

| 路线 | 长度 / 形态 | 自动驾驶自检 |
| --- | --- | --- |
| `apex-grand` 天脊大奖赛 | 24,000 m 闭环 | 756.1 s |
| `redwood-rally` 赤杉拉力 | 25,999.3 m 开放点对点 | 520.3 s |
| `dune-canyon` 落日峡谷 | 23,500 m 闭环 | 665.6–669.4 s |
| `neon-metropolis` 云湾都会 | 18,600 m 闭环 | 652.9 s |
| `endless-horizon` 无尽地平线 | 42,000 m 开放向前 | Camaro 752.7 s 完赛，余油 133.5 L |
| `workshop` 创意工坊 | 10.0–25.9 km 随机闭环 | seed 7701 演示 253.9 s |

载具（运行期直接加载全精度 GLB）：Gallery 目录共 22 款（21 款可见 + 隐藏 McLaren P1 900HP），首页可编辑 6 车编组；卡片与槽位使用真实 GLB 离屏渲染的 640×360 高模缩略图，完整署名见仓库 `THIRD_PARTY_NOTICES.md`。

- 大厅：`←/→` / `A/D` 选赛道，`↑/↓` / `W/S` / `Tab` 轮换五车（解锁隐藏车后为六车），`1–6` 直选赛道卡，`Enter/Space` 发车，`O` 设置，`R` 重掷工坊。
- 驾驶：`W/S` 油门/刹车，`A/D` 或方向键转向，`Shift` 氮气，`Space` 手刹，`R` 复位，`1–5` 换车，`Esc` 暂停/设置。
- 首页顶部：`Gallery 图鉴 · 22`、`联机对战`、`设置 · O`；`G` 打开 Gallery。
- 设置：主音量、天气、转向灵敏度、背景音乐开关与滚轮切歌、AI 陪跑 0–3 名及按车策略、AI 极速增幅 0%–10%、道具模式、隐藏车辆解锁、返回大厅、退出；存档写入 `user://apex_profile.cfg`。

## 自检

```powershell
$exe='D:\APEX OVERFLOW 轻量版\release\godot\ApexOverflow.exe'
$p=Start-Process -FilePath $exe -ArgumentList @('--headless','--','--selftest') -Wait -PassThru -WindowStyle Hidden
$env:APEX_JUMP_AUDIT='1'
$q=Start-Process -FilePath $exe -ArgumentList @('--headless','--','--selftest') -Wait -PassThru -WindowStyle Hidden
Remove-Item Env:APEX_JUMP_AUDIT
```

`--` 后可用参数：`--track=`、`--vehicle=`、`--screen=race`、`--s=<米>`、`--weather=0/1/2`、`--frames=<n>`、`--screenshot=<路径>`、`--auto`、`--auto-nitro`、`--qa-flow=full|verify-profile|quit-smoke`。

## 已知边界

- 仅在 RTX 4060 Laptop + Vulkan Forward+ 环境验证，未做低配 GPU 基准。
- Rocketbox 观众为静态烘焙姿态，无逐帧骨骼动画。
- 部分第三方 glTF 会输出 UV 通道差异警告；完整面数仍正常加载，自检 `errors=0`。
- 自研车辆物理为街机/半模拟手感，不等价于完整轮胎热力学/悬架仿真。

