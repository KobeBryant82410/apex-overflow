# Apex Overflow Native · Godot 4.8 Mono

APEX OVERFLOW 的 Windows 原生桌面实现。全部场景、车辆、天气、音频、物理与 HUD 由 Godot 4.8（Forward+ / Vulkan）和 C# 运行，不依赖浏览器、WebView2、Node.js 或在线服务。

## 运行与导出

- 玩家入口：桌面快捷方式 **APEX OVERFLOW**、根目录 `启动游戏.bat`，或 `release/godot/ApexOverflow.exe`。
- `release/godot/` 自带 `ApexOverflow.pck`、.NET 运行时与同步的 `assets/`。
- 导出必须使用窗口模式；Mono headless 导出失败。

```powershell
$env:DOTNET_ROOT='D:\Tools\dotnet'; $env:PATH="D:\Tools\dotnet;$env:PATH"
Set-Location 'D:\RACING GAME\native-engine\ApexOverflow'
& 'D:\Tools\dotnet\dotnet.exe' build .\ApexOverflowNative.csproj -c Release --no-restore --nologo
$godot='D:\Tools\Godot\4.8-stable-mono\Godot_v4.8-stable_mono_win64\Godot_v4.8-stable_mono_win64_console.exe'
& $godot --path . --export-release 'Windows Desktop' 'D:/RACING GAME/release/godot/ApexOverflow.exe'
robocopy .\assets 'D:\RACING GAME\release\godot\assets' /MIR
```

导出后必须镜像同步 `assets/`（289 文件 / 775.9 MB），否则音频、高模城市、自然资产和 4K 天空会缺失。

## 操作

- 大厅：`←/→` 或 `A/D` 切赛道，`↑/↓` / `W/S` / `Tab` 切载具，`1–5` / `1–4` 直选，`Enter/Space` 发车。
- 驾驶：`W/S` 油门/刹车，`A/←` 左转，`D/→` 右转，`Shift` 氮气，`Space` 手刹，`R` 复位，`1–4` 局内换车，`Esc` 暂停。

## 当前实现

### 路线

| 赛道 | 长度 / 形态 | 自动驾驶模拟 | 主题与特征 |
| --- | --- | --- | --- |
| `apex-grand` 天脊大奖赛 | 24,000 m，闭环 | 756.1 s | 雪峰高原、DEM 山系、2 座冰川隧道 |
| `redwood-rally` 赤杉拉力 | 25,999.3 m，**开放点对点大 S** | 520.3 s | 三排九连反向 S、排间双发卡、FINISH 门，起终点相距 7.1 km |
| `dune-canyon` 落日峡谷 | 23,500 m，闭环 | 665.6–690.5 s | 赤漠落日、白杨/棕榈/岩石、中景沙丘 |
| `neon-metropolis` 霓虹都会 | 31,000.1 m，闭环 | 430.7 s | 立体高架层次、430 座高模塔 + 118 座环形天际线塔、强降雨与湿路反射 |
| `endless-horizon` 无尽地平线 | 42,000 m，开放向前 | 932.1 s 燃油耗尽 | 14 章四象顺序随机、模块随机、不循环，跨章切换天气/天空/路况 |

自检强制所有自动驾驶时长落在 420–1200 s；无尽模式必须燃油耗尽，非无尽模式必须按闭环或终点门规则完赛。

### 载具

运行期直接加载 GLB 全精度网格，无低模回退：

- `apex-gt` Ferrari 458 Apex GT：358,788 面
- `redwood-r5` Audi 90 quattro GTO：199,748 面
- `dune-t4` Ranger Raptor T4：983,460 面
- `neon-rs` GR Supra A90：1,443,726 面

### 物理、镜头与可玩性

- `VehiclePhysics.cs`：玩家键盘转向权重 0.80，输入平滑 6.5/s，前轮响应 7.5/s；空中循迹与横向安全限幅防止飞坡后穿出护栏。
- 门柱/护栏实体碰撞由自检实车探针验证；开放赛段穿过终点门即结算，结算页冻结模拟与音频。
- 每图 14 个飞坡（无尽 16 个），交替布置于左右车道并避开隧道；`JumpRampAudit` 对 70/80 组飞坡进行全速/低速/突发采样。
- 追车镜头本轮再后移约 0.6 m：常规 `dist=6.17m height=2.23m FOV=53.8°`，霓虹 `5.73m / 2.04m / 52.5°`，高速霓虹 Raptor `6.72m / 2.39m`；高速屏幕车影保持低速的约 `0.75`。

### 高模场景与观众

- 4 座 DEM 山体，各 164,673 顶点 / 327,680 面，真实高度场与烘焙 PBR 贴图。
- Poly Haven 植物/岩体按实际面数载入；各图独立中景层（林带、沙丘、都会），实例按块分区延长可见距离。
- `HighPolyCityTowerKit` 近塔目标 300,000 面、远塔目标 100,000 面；31 km 霓虹使用 `len/72` 动态密度，当前 430 座（65 近 / 365 远）+ 118 座天际线塔。
- `TunnelKit` 生成主题隧道，山系隧道 1.6M 面级，净空 ≥8.60 m；`CheckpointGateKit` 门架 34,316–44,404 面/座。
- `CrowdSystem` 起点双侧 5×10 高看台 + 检查点双侧 2×5 看台。已修复 `basePos.Y` 与绝对高度二次叠加导致看台/观众悬空的缺陷；自检新增 `relY=0.34–2.34m heightOk=True` 高度断言。起点实负担 93 人 / 728,350 面，无尽 331 人 / 2,576,808 面。

### 天气与音频

- `WeatherSystem` 每主题 3 套预设，开局按时间种子随机；无尽跨章节切换。4K Pure Sky + 三层 GPU 雨幕（2340 粒子）+ 湿膜/积水/涟漪/160 步 SSR。
- `EngineSampleBank` / `GameAudio` 使用 `assets/audio/engines/*.gab.gz` 四车独立 CC0 录音采样库；离线探针验证四车 RMS/峰值/相关性/有限值/无硬削波。

## 验收命令

```powershell
$exe='D:\RACING GAME\release\godot\ApexOverflow.exe'
$p=Start-Process -FilePath $exe -ArgumentList @('--headless','--','--selftest') -Wait -PassThru -WindowStyle Hidden
$env:APEX_JUMP_AUDIT='1'
$q=Start-Process -FilePath $exe -ArgumentList @('--headless','--','--selftest') -Wait -PassThru -WindowStyle Hidden
Remove-Item Env:APEX_JUMP_AUDIT
```

`--` 后可用参数：

- `--track=` `apex-grand` / `redwood-rally` / `dune-canyon` / `neon-metropolis` / `endless-horizon`
- `--vehicle=` `apex-gt` / `redwood-r5` / `dune-t4` / `neon-rs`
- `--screen=race`、`--s=<米>`、`--weather=0/1/2`、`--frames=<n>`、`--screenshot=<路径>`、`--camera=crowd`、`--auto`

最终导出版通过：`RESULT PASS failures=0`、`[JumpAudit] RESULT PASS failures=0`、退出码 0。详细数据和证据见根目录 `docs/ACCEPTANCE.md`。

## 已知边界

- 仅在 RTX 4060 Laptop + Vulkan Forward+ 环境验证，未做低配 GPU 性能基准。
- Rocketbox 观众采用烘焙姿态，无逐帧骨骼动画。
- Godot 加载部分第三方 glTF 会输出 UV 通道差异警告；完整面数仍正常加载。
- 自研车辆物理为街机化手感，不等价于完整轮胎热力学/悬架仿真。
