# APEX OVERFLOW

> **Godot 4.8 Mono 原生桌面高模竞速 / 无尽远征**。当前版本完全以 `release/godot/ApexOverflow.exe` 为运行入口，不加载浏览器、WebView2、Node.js 或在线资源。

[**下载 Windows x64 完整版（约 689.6 MB）**](https://github.com/KobeBryant82410/apex-overflow/releases/latest/download/APEX-OVERFLOW-v1.0-win64.zip) · [查看全部 Releases](https://github.com/KobeBryant82410/apex-overflow/releases)

![APEX OVERFLOW · 天脊大奖赛发车](docs/screenshots/godot-race-start.png)

## 下载与运行

- 从 GitHub Release 下载 `APEX-OVERFLOW-v1.0-win64.zip`（约 689.6 MB），解压后双击根目录 `启动游戏.bat`，或直接运行 `release\godot\ApexOverflow.exe`。
- 完整包自包含 `ApexOverflow.exe`、`ApexOverflow.pck`、.NET 运行时、775.9 MB 高模/音频/天空资产，以及源码、文档和最终截图。
- 为控制 Git 仓库体积，仓库仅跟踪源码、文档与最终截图；`native-engine/ApexOverflow/assets/` 与 `release/godot/` 随 Release 附件分发。若要从源码构建，请先从完整包解压并复制 `assets/` 到 `native-engine/ApexOverflow/assets/`。
- 历史 Three.js + WebView2 版本保留在 `v1.0.0` Release 与 Git 提交历史中；当前版本已完全迁移至 Godot 4.8 Mono 原生桌面端。

## 本轮交付内容

| 模块 | 当前实现 |
| --- | --- |
| 五条长程路线 | 天脊大奖赛 24.0 km 闭环；赤杉拉力 **26.0 km 开放点对点大 S**；落日峡谷 23.5 km 闭环；霓虹都会 **31.0 km 立体高架环线**；无尽地平线 42.0 km 四象随机衔接、不循环、燃油耗尽结算 |
| 自动驾驶时长 | 天脊 756.1 s、赤杉 520.3 s、落日 665.6–690.5 s、霓虹 430.7 s、无尽 932.1 s（全部处于 7–20 分钟区间，自检硬约束 420–1200 s） |
| 四台高模载具 | 458 Apex GT 358,788 面；Audi 90 quattro GTO 199,748 面；Ranger Raptor T4 983,460 面；GR Supra A90 1,443,726 面 |
| 场景与山体 | 4 座 DEM 山体各 327,680 面；Poly Haven 高模植物/岩石；近塔目标 300,000 面、远塔目标 100,000 面，霓虹当前 430 座近远景高模塔 + 118 座环形天际线塔 |
| 中景与路侧 | 五图独立中景林带/沙丘/都会层；高模门架、看台、广告牌、路标柱、隧道与飞坡 |
| 观众 | 起点双侧 5×10 主看台与检查点双侧看台，Rocketbox 写实人物；修正 Y 坐标重复叠加，自检新增高度断言 |
| 音频 | 四车独立 CC0 实录音频采样库，按转速锚点与负载状态实时混合；引擎/胎噪/风噪/氮气/碰撞/界面事件分轨 |
| 天气与湿路 | 每主题 3 套随机天气；4K Pure Sky 全景天空、2340 粒子三层 GPU 雨幕、湿膜/积水/涟漪与 160 步 SSR |
| 镜头 | 新一轮整体后移约 0.6 m：常规 6.17 m / 霓虹 5.73 m / 高速霓虹皮卡 6.72 m；车影占屏保持低速的约 0.75，不再贴车过近 |
| HUD 与结算 | 左下遥测 + NOS、右上真实路线小地图、顶部计时/得分/检查点、底部进度；开放赛段冲过 FINISH 门后 +5000 完赛奖励并冻结结算页 |

## 操作

| 场景 | 按键 | 作用 |
| --- | --- | --- |
| 大厅 | `←/→` 或 `A/D` | 切换五条赛道 |
| 大厅 | `↑/↓` 或 `W/S` / `Tab` | 切换四台载具 |
| 大厅 | `1–5` / `1–4` | 直选赛道 / 载具 |
| 大厅 | `Enter` / `Space` | 发车 |
| 驾驶 | `W/S` 或 `↑/↓` | 油门 / 刹车与倒车 |
| 驾驶 | `A/←` / `D/→` | 左转 / 右转 |
| 驾驶 | `Shift` | 氮气加速（满充能后触发） |
| 驾驶 | `Space` | 手刹漂移 |
| 驾驶 | `R` / `1–4` / `Esc` | 复位 / 局内换车 / 暂停 |

## 实机截图

全部 16 张截图均由最终导出 `release/godot/ApexOverflow.exe` 在 RTX 4060 Laptop / Vulkan Forward+ 下新拍，1600×900，不含历史网页版截图。

| 大厅·天脊 | 大厅·赤杉 26.0 km | 大厅·落日 | 大厅·霓虹 31.0 km |
| --- | --- | --- | --- |
| ![大厅天脊](docs/screenshots/godot-lobby.png) | ![大厅赤杉](docs/screenshots/godot-lobby-redwood.png) | ![大厅落日](docs/screenshots/godot-lobby-dune.png) | ![大厅霓虹](docs/screenshots/godot-garage-supra.png) |
| **大厅·无尽** | **天脊发车·新镜头与观众** | **天脊山景** | **赤杉起点** |
| ![大厅无尽](docs/screenshots/godot-lobby-endless.png) | ![天脊发车](docs/screenshots/godot-race-start.png) | ![天脊山景](docs/screenshots/godot-weather-alpine.png) | ![赤杉起点](docs/screenshots/godot-redwood-start.png) |
| **赤杉 FINISH 门** | **落日峡谷** | **落日沙丘段** | **霓虹夜雨** |
| ![赤杉终点](docs/screenshots/godot-redwood-finish.png) | ![落日峡谷](docs/screenshots/godot-weather-dune.png) | ![落日沙丘段](docs/screenshots/godot-dune-ramp.png) | ![霓虹夜雨](docs/screenshots/godot-weather-city.png) |
| **霓虹强降雨** | **无尽·都会章节** | **无尽·赤漠章节** | **看台近景** |
| ![霓虹强降雨](docs/screenshots/godot-weather-city-heavy.png) | ![无尽都会](docs/screenshots/godot-weather-endless.png) | ![无尽赤漠](docs/screenshots/godot-endless-far.png) | ![看台近景](docs/screenshots/godot-race-crowd.png) |

## 验证摘要

- **Release 构建**：`dotnet build ApexOverflowNative.csproj -c Release --no-restore`，**0 warning / 0 error**。
- **导出版自检**：`release/godot/ApexOverflow.exe --headless -- --selftest` 退出码 **0**，`[ApexSelfTest] RESULT PASS failures=0`；覆盖五条路线、四台 GLB、8/8 与 14/14 门架、7 组门架隧道、转向、门柱/护栏碰撞、实录音频、新追车镜头、氮气、看台高度、4 座 DEM 及 7 组自动驾驶/燃油。
- **飞坡专项**：导出版 `APEX_JUMP_AUDIT=1` 退出码 **0**，`[JumpAudit] RESULT PASS failures=0`；五图 70/70/70 飞坡采样（无尽 80/80/80）全部起飞、落地、不越护栏，70% 速度突发检查失败数 0。
- **画面验收**：16 张截图由最终导出版新拍，全部 `err=Ok`、`1600×900`；采集日志无 `ERROR` / `Exception` / `SHADER` / `FAIL`。
- **无损资源同步**：工程 `assets/` 共 289 个文件、775.9 MB，与 `release/godot/assets/` 文件数/体积完全一致。
- 完整数据、逐项日志和边界见 `docs/ACCEPTANCE.md` 与 `PACKAGE-INFO.md`。

## 工程结构与复现

- `native-engine/ApexOverflow/`：Godot 4.8 Mono C# 工程源码、场景、导出配置；运行资产 `assets/`（775.9 MB）随 Release 完整包提供，不重复存入 Git。
- `release/godot/`：Release 压缩包内可直接运行的最终 Windows 导出版（Git 仓库中不重复存放）。
- `docs/`：当前验收、开源许可说明、GitHub 调研与最终截图。
- `THIRD_PARTY_NOTICES.md`：第三方模型、字体、天空、DEM 与 CC0 实录音频的逐项归属。

```powershell
$env:DOTNET_ROOT='D:\Tools\dotnet'; $env:PATH="D:\Tools\dotnet;$env:PATH"
Set-Location 'D:\RACING GAME\native-engine\ApexOverflow'
& 'D:\Tools\dotnet\dotnet.exe' build .\ApexOverflowNative.csproj -c Release --no-restore --nologo
$godot='D:\Tools\Godot\4.8-stable-mono\Godot_v4.8-stable_mono_win64\Godot_v4.8-stable_mono_win64_console.exe'
& $godot --path . --export-release 'Windows Desktop' 'D:/RACING GAME/release/godot/ApexOverflow.exe'
robocopy .\assets 'D:\RACING GAME\release\godot\assets' /MIR
Start-Process -FilePath 'D:\RACING GAME\release\godot\ApexOverflow.exe' -ArgumentList @('--headless','--','--selftest') -Wait -PassThru
python 'D:\RACING GAME\.collab\package_native_zip.py'
```

## 如实边界

- 仅在 RTX 4060 Laptop + Vulkan Forward+ 上完成画面和高模性能验证，未做低配 GPU 基准。
- Rocketbox 观众为写实烘焙姿态，不含逐帧骨骼动画。
- Godot 导入部分第三方 glTF 时会输出 UV 通道差异警告（引擎回退到 base color UV）；不影响完整面数载入与自检，但属于已知导入提示。
- 自动驾驶测试使用固定脚本与固定物理步长；真实玩家耗时受手动走线影响。
