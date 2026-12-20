# APEX OVERFLOW · Godot 原生版最终验收

验收对象：`D:\RACING GAME\release\godot\ApexOverflow.exe`（Godot 4.8 Mono，Forward+ / Vulkan，RTX 4060 Laptop）。本文件只记录当前原生交付版；历史网页版/WebView2 记录不纳入本包验收。

## 1. 结论

| 项目 | 结果 | 证据 |
| --- | --- | --- |
| Release 构建 | **0 warning / 0 error** | `.collab/godot/build-release-final.log` |
| 导出版常规自检 | 退出码 **0**，`RESULT PASS failures=0` | `.collab/godot/export-selftest-final.log` |
| 导出版飞坡审计 | 退出码 **0**，`[JumpAudit] RESULT PASS failures=0` | `.collab/godot/export-jump-audit-final.log` |
| 窗口模式导出 | 退出码 **0**，`[ DONE ] savepack`，无 ERROR | `.collab/godot/export-release-final.log` |
| 资源镜像 | 289 / 289 文件，775.9 / 775.9 MB | 工程 `assets/` 与 `release/godot/assets/` |
| 最终截图 | 16 张，全部 `err=Ok`、1600×900，无 ERROR/Exception/SHADER/FAIL | `.collab/godot/export-capture-logs-final/`、`docs/screenshots/` |

## 2. 五条路线与时长约束

自检对非无尽模式强制 420–1200 s，并以终点门/闭环完成判定；无尽模式必须燃油耗尽。

| 路线 | 长度 | 形态 | 采样/曲率 | 自动驾驶结果 |
| --- | --- | --- | --- | --- |
| `apex-grand` | 24,000.0 m | 闭环，`openGap=2.0m` | 12,000 采样，214 个急弯 | 756.1 s，fuel 33.90 L，offroad 0%，impacts 0 |
| `redwood-rally` | 25,999.3 m | **开放点对点**，`openGap=7105.1m` | 81 个急弯，无反接自交 | 520.3 s，fuel 39.70 L，offroad 0%，impacts 0 |
| `dune-canyon` | 23,500.0 m | 闭环 | 11,750 采样，189 个急弯 | GT 666.2 s / T4 690.5 s / Supra 665.6 s，offroad 0%，impacts 0 |
| `neon-metropolis` | 31,000.1 m | 闭环 | 15,500 采样，57 个弯段 | 430.7 s（7.18 min），fuel 58.79 L，offroad 0%，impacts 0 |
| `endless-horizon` | 42,000.0 m | 开放不循环，14 章 | 四象顺序随种子；当前测试 299 次碰撞事件仍 0% offroad | T4 932.1 s，fuel 0.00 L，`finished=False` 正常燃油结算 |

要点：

- 赤杉已从旧闭环改为三排林区大 S 点对点，末门为 `FINISH · 赤杉拉力`，通过门即完赛，不回起点。
- 霓虹从 23 km 延至 31 km，塔楼配额按 `len / 72` 从 300 提至 430，密度不因延长而摊薄。
- 无尽模式不是循环圈，而是 14 个模块顺序随机、逐章向前衔接；燃油耗尽才结算。

## 3. 载具与驾驶

| 车辆 ID | 模型 | 实载面数 | 模式 |
| --- | --- | --- | --- |
| `apex-gt` | Ferrari 458 Apex GT | 358,788 | GLB PASS |
| `redwood-r5` | Audi 90 quattro GTO | 199,748 | GLB PASS |
| `dune-t4` | Ranger Raptor T4 | 983,460 | GLB PASS |
| `neon-rs` | GR Supra A90 | 1,443,726 | GLB PASS |

物理/操控自检：

- `STEER_MAP`：`A/Left yawDelta=+0.262`，`D/Right yawDelta=-0.262`，与物理航向及前轮转向一致。
- `COLLISION_POST`：门柱命中 3 次，最小净空 0.000 m，穿门后停在门柱前且速度降至 3.1 kph。
- `COLLISION_RAIL`：护栏命中 2 次，最大横向 12.437 m，小于中心限值 12.950 m。
- `NITRO`：满充能触发、3.00 s 持续、冷却/再触发/空油保护全部 PASS；同车速度增益 2.66 m/s。
- 飞坡物理：限制起跳垂直速度至 6.6 m/s，加入空中循迹和横向安全收束；`JumpAudit` 五图 370 组正常飞坡（70/70/70 ×4 + 80）均起飞并落地，`burst(70%)Fails=0`、`outsideGuard=0`。

## 4. 追车镜头（最新调整）

用户先反馈“镜头太近”，本轮整体后移约 0.6 m，并保留高速轻微电影感拉远：

| 场景 | 距离 | 高度 | FOV | 满速距离增量 |
| --- | --- | --- | --- | --- |
| 常规赛道（0.62 速度系数） | 6.17 m | 2.23 m | 53.8° | 0.92 m |
| 霓虹都会 | 5.73 m | 2.04 m | 52.5° | 0.74 m |
| 霓虹 + Raptor T4 | 6.72 m | 2.39 m | — | — |

屏幕车影比例：常规 `0.752`、霓虹 `0.774`（高速相对低速），仍处于 2/3–3/4 目标区间。最终截图中天脊发车、赤杉、落日、霓虹、无尽与看台机位均按新镜头重拍；用户确认“很好”。

## 5. 观众看台高度缺陷与修复

### 5.1 发现

最终画面复核发现：`CrowdSystem` 虽生成 222 名观众且位置/朝向/面数断言通过，实拍却看不到看台。根因是 `BuildStand` 中 `basePos` 已包含公路世界 Y，再叠加绝对 `tierTopY`，造成看台平台、栏杆和人物 Y 坐标约为正确值的两倍，模型整体悬在镜头视野上方。旧自检只校验横向位置、朝向与面数，未校验高度，故漏检。

### 5.2 修复

- `scripts/CrowdSystem.cs`：建立座位水平基点 `basePos` 后显式 `basePos.Y = 0f`，统一由 `groundY / tierTopY` 提供唯一绝对高度。
- `scripts/NativeSelfTest.cs`：`ValidateCrowdGroup` 新增 `spectator.Position.Y - proj.RoadY` 高度区间断言 `-0.25..3.2 m`，并写入日志 `relY` 与 `heightOk`。

### 5.3 复验

- 起点：`spawned=93 variants=12 tris=728,350`，左右 `relY=0.34–2.34m heightOk=True rangeOk=True dot=0.997`。
- 无尽 14 门：`checkpointGroups=26 spawned=331 checkpointHolders=237 tris=2,576,808` PASS。
- 完整赛事：`crowd=222 crowdTris=1,736,258`；最终导出版 `godot-race-start.png` 与 `godot-race-crowd.png` 可见完整双层看台、栏杆、灯柱和写实观众。

## 6. 场景高模与结构

- **DEM 山体**：Matterhorn / Eiger / Dolomites / Mont Blanc 各 164,673 顶点、327,680 面、`peakY≈0.999`，全部 PASS。
- **高模城市**：31 km 霓虹 `placed=430`（65 near / 365 far），近塔目标 300,000 面、远塔目标 100,000 面；环形天际线 `118/118`，远塔最低面数日志 `132,090`。
- **门架**：四张经典图各 8/8，无尽 14/14；每座 34,316–44,404 面，`bad=0`；开放红杉最后一门为 FINISH，状态图与标题经断言。
- **隧道**：天脊 2、赤杉 1、落日 1、霓虹 1、无尽 7；`clearanceMin=8.60m`、`spanOk=True`、`themeOk=True`，山系主题隧道单座 1,021,146–1,620,512 面。
- **中景**：天脊 `15,305 instances / 788M 统计面`；沙丘 `21,528 instances / 597 clusters / 983M 统计面`；霓虹/红木/无尽各自主题中景持续铺到终点，末端不再被起点净空逻辑误抑制。
- **随机天气**：4 张 4K Pure Sky，每主题 3 预设；采集日志验证 Alpine 高原流云、Redwood 雨林层云、Dune 赤漠晴霞、City 霓虹夜雨/低云湿夜，以及无尽跨章节切换。

## 7. 音频

`GameAudioProbe` 在导出版中 PASS：

- `apex-gt` rms 0.059 / peak 0.354 / 2317 Hz
- `redwood-r5` rms 0.060 / peak 0.296 / 2136 Hz
- `dune-t4` rms 0.067 / peak 0.375 / 2047 Hz
- `neon-rs` rms 0.064 / peak 0.251 / 1996 Hz
- 事件音 rms 0.068 / peak 0.586；四车最大两两相关 0.079、`finite=yes`、`hardClip=0`、`worstPeak=0.375`。

四套 `.gab.gz` 由 Freesound CC0 真实录音离线切片、变调和循环交叉淡化生成；来源见 `native-engine/ApexOverflow/assets/audio/engines/SOURCES.md` 与 `THIRD_PARTY_NOTICES.md`。

## 8. 最终截图清单

全部由最终 `release/godot/ApexOverflow.exe` 新拍；`docs/screenshots/` 与 `.collab/godot/final-shots/` 各保留同一组 16 张：

| 截图 | 场景 | 采集帧耗时 |
| --- | --- | --- |
| `godot-lobby.png` | 大厅·天脊 + Apex GT | 9.2 ms |
| `godot-lobby-redwood.png` | 大厅·赤杉 26.0 km + Audi 90 | 10.0 ms |
| `godot-lobby-dune.png` | 大厅·落日 + Raptor T4 | 10.0 ms |
| `godot-garage-supra.png` | 大厅·霓虹 31.0 km + Supra | 11.9 ms |
| `godot-lobby-endless.png` | 大厅·无尽 + Raptor T4 | 9.7 ms |
| `godot-race-start.png` | 天脊发车：新镜头、门架、双侧看台 | 55.8 ms |
| `godot-weather-alpine.png` | 天脊雪峰公路 | 53.3 ms |
| `godot-redwood-start.png` | 赤杉 26 km 起点细雨 | 50.8 ms |
| `godot-redwood-finish.png` | 赤杉 FINISH 终点门 | 30.5 ms |
| `godot-weather-dune.png` | 落日峡谷日落 | 42.2 ms |
| `godot-dune-ramp.png` | 落日沙丘段 | 47.5 ms |
| `godot-weather-city.png` | 霓虹夜雨 | 33.1 ms |
| `godot-weather-city-heavy.png` | 霓虹强降雨 | 36.9 ms |
| `godot-weather-endless.png` | 无尽都会章节 | 49.4 ms |
| `godot-endless-far.png` | 无尽赤漠章节 | 54.5 ms |
| `godot-race-crowd.png` | 起点看台近景与写实观众 | 45.5 ms |

采集日志：`.collab/godot/export-capture-logs-final/summary.txt`。全部日志 `ERROR` / `Exception` / `SHADER` / `FAIL` 搜索为 0。

## 9. 复现

```powershell
# 1) Release 构建
$env:DOTNET_ROOT='D:\Tools\dotnet'; $env:PATH="D:\Tools\dotnet;$env:PATH"
Set-Location 'D:\RACING GAME\native-engine\ApexOverflow'
& 'D:\Tools\dotnet\dotnet.exe' build .\ApexOverflowNative.csproj -c Release --no-restore --nologo

# 2) 窗口模式导出并同步资源
$godot='D:\Tools\Godot\4.8-stable-mono\Godot_v4.8-stable_mono_win64\Godot_v4.8-stable_mono_win64_console.exe'
& $godot --path . --export-release 'Windows Desktop' 'D:/RACING GAME/release/godot/ApexOverflow.exe'
robocopy .\assets 'D:\RACING GAME\release\godot\assets' /MIR

# 3) 导出版验收
$exe='D:\RACING GAME\release\godot\ApexOverflow.exe'
Start-Process -FilePath $exe -ArgumentList @('--headless','--','--selftest') -Wait -PassThru
$env:APEX_JUMP_AUDIT='1'
Start-Process -FilePath $exe -ArgumentList @('--headless','--','--selftest') -Wait -PassThru
Remove-Item Env:APEX_JUMP_AUDIT

# 4) 打包并重建桌面快捷方式
python 'D:\RACING GAME\.collab\package_native_zip.py'
```

## 10. 如实边界

1. 画面/性能仅在本机 RTX 4060 Laptop + Vulkan Forward+ 验证，未覆盖低配 GPU 或长时间热稳定。
2. Rocketbox 人物为静态烘焙姿态，无逐帧骨骼动画；高面数人物仍由完整网格加载。
3. Godot 在首次导入部分第三方 glTF 时会提示基础色/法线金属粗糙 UV 通道不一致，并按引擎规则回退 base color UV；自检确认完整面数载入，但该导入警告仍会出现在日志。
4. 自动驾驶时长用于保证 7–20 分钟下界与完赛性，不代表每位玩家手动成绩；实际时长会随走线、刹车与氮气使用变化。
