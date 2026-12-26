# Apex Overflow Native · Godot 4.8 Mono

APEX OVERFLOW 的 Windows 原生桌面实现。全部场景、车辆、天气、音频、物理、HUD、首页、设置与存档由 Godot 4.8（Forward+ / Vulkan）与 C# 运行，不依赖浏览器、WebView2、Node.js 或在线服务。

完整技术架构见 [`../../docs/TECHNICAL_ARCHITECTURE.md`](../../docs/TECHNICAL_ARCHITECTURE.md)。

## 目录

| 路径 | 内容 |
| --- | --- |
| `project.godot` / `export_presets.cfg` | Godot 工程与 Windows Desktop 导出配置（相对输出 `../../release/godot/ApexOverflow.exe`） |
| `scripts/` | C# 核心：`GameRoot`、路线、物理、云湾都会、天气、音频、首页、存档、QA |
| `scenes/` | `Main.tscn`、`CityVisionPreview.tscn` |
| `assets/models/` | 车辆 GLB、城市塔楼/街屋/街具、扫描行道树、预烘焙 LOD 与树冠替身 |
| `assets/nature/` | DEM 山体、Poly Haven 植物/岩石与地表贴图 |
| `assets/crowd/` | Rocketbox 人物模型、动画与烘焙观众 |
| `assets/sky/` | 4 张 Pure Sky 4K HDR |
| `assets/audio/` | 五车 `.gab.gz` 引擎 bank、四首 BGM（三首 CC-BY + 一首用户本地提供）与来源说明 |
| `assets/fonts/` | 中文与数字/英文 UI 字体 |
| `tools/` | `rebuild_engine_banks.py`（当前引擎采样库生成器）、`audio-sources/`、历史生成器 |

`assets/` 共 **461 文件 / 1,160,857,695 字节**，与 `../../release/godot/assets/` 逐文件同步；Git 忽略这份大体积二进制资产，完整包中随 `release/godot/` 分发。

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

## 云湾都会性能与树冠修复（v21 / v22）

旧版 17,244 棵行道树直接重复绘制 `tree_small_02`（2,062,487 面/株）与 `fir_sapling_medium`（685,046 面/株），造成约 1260.6 ms/帧的卡死。

当前 `CityTreeKit.cs` 从同一扫描网格生成并压实显式 LOD，由 `APEX_BAKE_TREE_LODS=1` 离线烘焙至 `assets/models/city_trees_scan/baked/`；v22 再用 `tools/bake_tree_impostors.gd` 从同一棵扫描树渲染正/侧树冠替身。运行时按 `Hero / Street / Far` 距离带分块 MultiMesh：近景保留扫描高模，中远景保留原生扫描枝干/树皮并叠加同源树冠替身，替身缺失时回退到保有完整叶片的 L3。`CityVisionBuildings.cs` 同时收紧街屋/塔冠/塔楼可见距离与阴影预算。

当前烘焙目录共 **20 文件 / 57,814,017 字节**（原生 L2–L5、材质、元数据 + 2 组 `impostor.png` / `impostor.json`）。v23 进一步把街墙按 240 m 流式分块并接入 1350 m 预载；无尽 CBD 实拍约 25.4 ms/帧，普通云湾约 34.0 ms/帧。

重新烘焙 LOD（仅修改扫描树或 LOD 参数后执行）：

```powershell
$env:APEX_BAKE_TREE_LODS='1'
Set-Location 'D:\APEX OVERFLOW 轻量版\engine\ApexOverflow'
& $godot --path . -- --track=neon-metropolis --screen=race --frames=1 "--screenshot=D:/APEX OVERFLOW 轻量版/.tmp-bake.png"
Remove-Item Env:APEX_BAKE_TREE_LODS
robocopy .\assets 'D:\APEX OVERFLOW 轻量版\release\godot\assets' /MIR
```

烘焙结束必须移除 `APEX_BAKE_TREE_LODS`。

若修改树冠替身烘焙脚本或源扫描树，再重新生成 `impostor.png` / `impostor.json`：

```powershell
Set-Location 'D:\APEX OVERFLOW 轻量版\engine\ApexOverflow'
& $godot --path . --script 'D:/APEX OVERFLOW 轻量版/tools/bake_tree_impostors.gd'
robocopy .\assets 'D:\APEX OVERFLOW 轻量版\release\godot\assets' /MIR
```

## 内容与操作

| 路线 | 长度 / 形态 | 自动驾驶自检 |
| --- | --- | --- |
| `apex-grand` 天脊大奖赛 | 24,000 m 闭环 | 756.1 s |
| `redwood-rally` 赤杉拉力 | 25,999.3 m 开放点对点 | 520.3 s |
| `dune-canyon` 落日峡谷 | 23,500 m 闭环 | 665.6–669.4 s |
| `neon-metropolis` 云湾都会 | 18,600 m 闭环 | 652.9 s |
| `endless-horizon` 无尽地平线 | 42,000 m 开放向前 | Camaro 752.7 s 完赛，余油 133.5 L |
| `workshop` 创意工坊 | 10.0–25.9 km 随机闭环 | seed 7701 演示 253.9 s |

载具（运行期直接加载全精度 GLB）：Ferrari 458 358,788 面；Audi 90 GTO 199,748 面；Corvette C7 Grand Sport 1,070,389 面；GR Supra A90 1,443,726 面；Camaro LS-DC 627,042 面。

- 大厅：`←/→` / `A/D` 选赛道，`↑/↓` / `W/S` / `Tab` 轮换五车，`1–6` 直选赛道卡，`Enter/Space` 发车，`O` 设置，`R` 重掷工坊。
- 驾驶：`W/S` 油门/刹车，`A/D` 或方向键转向，`Shift` 氮气，`Space` 手刹，`R` 复位，`1–5` 换车，`Esc` 暂停/设置。
- 设置：主音量、天气、转向灵敏度、背景音乐开关与切歌、AI 陪跑 0–3 名及按车策略、返回大厅、退出；存档写入 `user://apex_profile.cfg`。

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

