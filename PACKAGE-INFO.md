# APEX OVERFLOW · Godot 4.8 原生高模版交付说明（v21）

打包日期：2026-12-20（本地）  
运行环境：Godot 4.8 Mono 原生 Windows x64；不使用浏览器、WebView2、Node.js 或在线资源。  
完整技术文档：[docs/TECHNICAL_ARCHITECTURE.md](docs/TECHNICAL_ARCHITECTURE.md)  
最终验收：[docs/ACCEPTANCE.md](docs/ACCEPTANCE.md)

## 直接开玩

- 双击桌面快捷方式 `APEX OVERFLOW`，或根目录 `启动游戏.bat`，或运行 `release/godot/ApexOverflow.exe`。
- 桌面快捷方式目标为 `D:\RACING GAME\release\godot\ApexOverflow.exe`，工作目录 `D:\RACING GAME\release\godot`。
- 大厅：`←/→` 或 `A/D` 选赛道，`↑/↓` / `W/S` / `Tab` 选车，`1–6` 直选赛道，`Enter` 发车，`O` 打开设置，`R` 重掷创意工坊。
- 驾驶：`W/S` 油门/刹车，`A/D` 或方向键转向，`Shift` 氮气，`Space` 手刹，`1–4` 局内换车，`R` 复位，`Esc` 暂停/设置。
- 设置：主音量、天气预设、转向灵敏度、背景音乐开关、切歌、返回大厅、退出游戏；即时生效并写入本地存档。

## v21 重点变更

| 项目 | 结果 |
| --- | --- |
| 云湾都会卡顿修复 | 根因为 17,244 棵行道树直接重复绘制 206 万/68.5 万面扫描网格；改为预烘焙显式 LOD + 分块距离带 MultiMesh + 建筑可见距离/阴影预算 |
| 性能实测 | 约 1260.6 ms/帧 → 静止 90 帧 **47.4 ms/帧**（后半段 43.6 ms；同版前一轮 45.7 / 41.7 ms）；自动行驶 240 帧（最终裁减前一轮）**43.9 ms/帧**（后半段 40.2 ms） |
| 启动优化 | 树 LOD 从启动时重算改为直接加载 `baked/*.res`；最终静止测试进程耗时约 15 s |
| 目录整理 | 核心引擎统一至 `engine/ApexOverflow/`；建模/场景/天空/音频/字体资产集中于 `engine/ApexOverflow/assets/`；文档按设计/工程/调研/审计/证据/实拍分类 |
| 垃圾清理 | 移除旧 Three.js/WebView2 工作树、`node_modules`、`.preview-tmp`、`.collab`、旧 Web 工具脚本、重复旧截图、构建/编辑器缓存与 Python 缓存 |
| 文档 | 新增完整 [TECHNICAL_ARCHITECTURE.md](docs/TECHNICAL_ARCHITECTURE.md) 与 [docs/README.md](docs/README.md)，全部日志归档至 `docs/evidence/v20`、`docs/evidence/v21` |

## 包内内容

| 路径 | 内容 |
| --- | --- |
| `启动游戏.bat` | 启动同包 `release/godot/ApexOverflow.exe` |
| `release/godot/` | 自包含 Windows 导出版：exe、pck、.NET 10 运行时、457 文件 / 1,160,060,816 字节 `assets/` |
| `engine/ApexOverflow/` | Godot 4.8 Mono C# 源码、场景、导出配置、引擎工具与音频源采样；不含 `.godot` 缓存 |
| `docs/` | 技术架构、验收、设计/工程/调研/审计文档、v20/v21 日志证据与最终实拍 |
| `tools/` | `package_native_zip.py` 打包脚本 |
| `README.md` / `PACKAGE-INFO.md` / `THIRD_PARTY_NOTICES.md` | 总览、交付说明、第三方许可 |

## 当前功能与资产

| 模块 | 交付状态 |
| --- | --- |
| 首页 | 深空墨蓝摄影棚、3D 实时展厅、主题巨幕、15% 毛玻璃、六张等宽赛道卡、四车列表、五条中性白→青属性条、个人最佳条与设置入口 |
| 个人记录 | 赛后自动写档；官方图按赛道保存最佳用时/极速/完赛次数/车辆；工坊按 `seed + 主题 + 长度` 独立分桶；无尽按最远里程/最高分；未完赛不落盘 |
| 创意工坊 | 随机主题、夸张不对称闭环、连续弯/发卡与 10.0–25.9 km 随机里程；`R` 或返回大厅重掷；重开保持当前线路与种子；四主题接入对应高模场景 |
| 天脊大奖赛 | 24.0 km 闭环，雪峰高原、4 座 DEM 山体、2 座隧道与门架 |
| 赤杉拉力 | 26.0 km 开放点对点大 S，FINISH 门结算 |
| 落日峡谷 | 23.5 km 闭环，红岩台地、沙丘中景；多机位巡检未见沙丘/岩体压入主道 |
| 云湾都会 | 18.6 km 日光都会闭环；高模扫描树/街屋/塔楼/街具；8,439 建筑体块、17,244 棵树、703 塔体、6,201 路侧立面；四项净空 `violations=0`；不生成飞坡 |
| 工坊·云湾都会 | 复用同一 `CityVisionPreview` 管线；四项净空 `violations=0` |
| 无尽地平线 | 42.0 km、14 章四象随机衔接、无循环，燃油耗尽结算 |
| 四台载具 | Ferrari 458 358,788 面；Audi 90 GTO 199,748 面；Ranger Raptor T4 983,460 面；GR Supra A90 1,443,726 面 |
| 引擎声 | 四车 CC0 采样库统一重建、整周期循环与共同点火相位；运行时相位锁定播放；`GameAudioProbe PASS`、`hardClip=0`、`worstPeak=0.318` |
| 背景音乐 | Scott Buckley CC-BY 4.0：`Simulacra`、`Race The Sun`、`Terminus`；设置可开关与切歌 |
| 天气/天空 | 每主题 3 套天气；4 张 Pure Sky 4K HDR；三层 GPU 雨幕、湿膜/积水/涟漪与 SSR |

## 最终验收

- 迁移后构建：`0 warning / 0 error`（`docs/evidence/v21/build-release-v21.log`）。
- 窗口模式导出：退出码 0、`[ DONE ] savepack`（`docs/evidence/v21/export-release-v21.log`）。
- 导出版自检：退出码 0，`RESULT PASS failures=0`（`docs/evidence/v21/export-selftest-v21.out.log`）；`PROFILE_PROBE PASS`、`WORKSHOP_ROUTE_PROBE PASS seeds=120`、`GameAudioProbe PASS`。
- 云湾都会性能：`avgFrameMs=47.4 totalAvgFrameMs=43.6`（最终导出 90 帧静止，`docs/evidence/v21/perf-city-v21.log`；同版前一轮 `45.7 / 41.7` 存 `perf-city-v21-preclean.log`）；`avgFrameMs=43.9 totalAvgFrameMs=40.2`（240 帧自动行驶，最终裁减前一轮，`docs/evidence/v21/perf-city-auto-v21.log`）。
- v20 基线：端到端 `flow=full pass=101 fail=0`、冷启动 `verify-profile pass=18 fail=0`、退出冒烟退出码 0、飞坡 `JumpAudit PASS`、576/576 多机位实拍 `err=Ok`。
- 资源同步：`engine/ApexOverflow/assets/` 与 `release/godot/assets/` 均为 **457 文件 / 1,160,060,816 字节**，零差异。
- 预烘焙城市树：`baked/` 共 16 文件 / 57,017,138 字节，已同步到运行版。
- 完整包 CRC 检查通过，必含项齐全，禁止项为空。

## 如实边界

- 画面与性能仅在 RTX 4060 Laptop + Vulkan Forward+ 验证，未做低配 GPU 基准。
- 云湾都会沿街立面仍有模块化重复，未宣称达到 AAA 手工美术上限。
- 城市路肩/人行道存在带高差几何衔接；巡检未见压入主行车道或闪烁，但不等于数学零共面。
- 自动行驶 240 帧测量属于最终裁减前一轮；最终裁减后已重跑 90 帧静止测试与自检。
- 音频已通过波形、峰值、频谱、相关性、循环接缝与运行时探针；客观指标不替代玩家主观听感确认。
- 部分第三方 glTF 触发已知 UV 通道差异提示；导出版自检 `errors=0`、全部断言通过。

## 源码重建与导出

```powershell
$env:DOTNET_ROOT='D:\Tools\dotnet'; $env:PATH="D:\Tools\dotnet;$env:PATH"
$env:DOTNET_MULTILEVEL_LOOKUP='0'; $env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$env:MSBUILDDISABLENODEREUSE='1'; $env:NUGET_CERT_REVOCATION_MODE='offline'
$env:DOTNET_NUGET_SIGNATURE_VERIFICATION='false'

Set-Location 'D:\RACING GAME\engine\ApexOverflow'
& 'D:\Tools\dotnet\dotnet.exe' restore .\ApexOverflowNative.csproj --ignore-failed-sources --nologo
& 'D:\Tools\dotnet\dotnet.exe' build .\ApexOverflowNative.csproj -c Release --no-restore --nologo

$godot='D:\Tools\Godot\4.8-stable-mono\Godot_v4.8-stable_mono_win64\Godot_v4.8-stable_mono_win64_console.exe'
& $godot --path . --export-release 'Windows Desktop' 'D:/RACING GAME/release/godot/ApexOverflow.exe'
robocopy .\assets 'D:\RACING GAME\release\godot\assets' /MIR

python 'D:\RACING GAME\tools\package_native_zip.py'
```

导出时必须把上述 .NET 环境传入 Godot 子进程，并确认 `release/godot/data_ApexOverflowNative_windows_x86_64/ApexOverflowNative.dll` 已更新；`assets/` 必须与工程镜像同步。

