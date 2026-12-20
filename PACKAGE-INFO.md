# APEX OVERFLOW · Godot 4.8 原生高模版交付说明

打包日期：2026-12-20（本地）  
运行入口：Godot 4.8 Mono 原生 Windows exe；不使用浏览器 / WebView2 / Node.js / 在线资源。

## 直接开玩

- 双击根目录 **启动游戏.bat**，或运行 `release\godot\ApexOverflow.exe`。
- 工作区桌面快捷方式 `APEX OVERFLOW.lnk` 指向 `D:\RACING GAME\release\godot\ApexOverflow.exe`，工作目录 `D:\RACING GAME\release\godot`，图标取 exe 自身。
- 操作：大厅 `A/D` 或方向键选图，`W/S` 或上下键选车，`Enter` 发车；驾驶 `W/S` 油门/刹车、`A/←` 左转、`D/→` 右转、`Shift` 氮气、`Space` 手刹、`R` 复位、`1–4` 换车、`Esc` 暂停。

## 本版内容

| 项目 | 交付状态 |
| --- | --- |
| 天脊大奖赛 | 24.0 km 闭环，高原雪峰、4K 天空、DEM 山系、2 座冰川隧道 |
| 赤杉拉力 | **26.0 km 开放点对点大 S**，三排九连反向弯 + 双发卡，冲过 FINISH 门即完赛，不回起点 |
| 落日峡谷 | 23.5 km 闭环，日落云层、岩石/沙丘与持续中景 |
| 霓虹都会 | **31.0 km 立体高架环线**，430 座近远景高模塔 + 118 座天际线塔，霓虹夜雨与强降雨湿路反射 |
| 无尽地平线 | 42.0 km 四象 14 章，顺序与模块随机、不循环、逐章向前衔接，燃油耗尽结算 |
| 载具 | 458 Apex GT 358,788 面；Audi 90 quattro GTO 199,748 面；Ranger Raptor T4 983,460 面；GR Supra A90 1,443,726 面 |
| 高模场景 | 4 座 DEM 327,680 面；近塔目标 300,000 面 / 远塔目标 100,000 面；高模门架、隧道、飞坡、广告牌与路标柱 |
| 观众 | 起点双侧 5×10 主看台 + 检查点双侧看台，Rocketbox 写实人物；Y 坐标准确落地，新增高度断言 |
| 镜头 | 本轮后移约 0.6 m：常规 6.17 m、霓虹 5.73 m、霓虹皮卡 6.72 m；高速车影保持低速约 0.75 |
| 音频 | 四车独立 CC0 真实录音采样库实时混音，覆盖转速/负载/氮气/碰撞/界面事件 |
| 天气 | 每主题 3 套预设随机；无尽跨章切换；2340 粒子三层 GPU 雨幕；湿膜/积水/涟漪/160 步 SSR |

## 包内结构

| 路径 | 内容 |
| --- | --- |
| `启动游戏.bat` | 启动同包 `release/godot/ApexOverflow.exe` |
| `release/godot/` | 自包含原生游戏：exe、pck、.NET 运行时、`assets/`（289 文件 / 775.9 MB，音频/模型/自然/天空/字体/人群） |
| `native-engine/ApexOverflow/` | Godot 4.8 Mono C# 源码、场景、配置、工具；运行资产在 `release/godot/assets/` |
| `docs/ACCEPTANCE.md` | 最终导出版逐项验收、截图清单、边界与复现命令 |
| `docs/OSS_AUDIT.md` | 原生包开源依赖、许可、素材来源与 GitHub 方案采用边界 |
| `docs/GITHUB_*_RESEARCH.md` | 开源都会/车辆/群系/转场调研记录（仅采用许可允许的算法思想，不混入 GPL 代码） |
| `docs/screenshots/` | 最终导出版新拍 16 张截图（1600×900） |
| `.collab/godot/` | 最终构建、导出、自检、飞坡审计、截图日志与同组 16 张截图 |

包内不包含历史浏览器入口、Three.js/WebView2 源码、过程截图、`qa_shots`、旧 zip 或临时构建。

## 验收结果

- Release 构建：**0 warning / 0 error**。
- 导出版自检：退出码 **0**，`[ApexSelfTest] RESULT PASS failures=0`。
- 导出版飞坡审计：退出码 **0**，`[JumpAudit] RESULT PASS failures=0`；五图 70/70/70，无尽 80/80/80，`burst(70%)Fails=0`、`outsideGuard=0`。
- 自动驾驶时长：天脊 756.1 s / 赤杉 520.3 s / 落日 665.6–690.5 s / 霓虹 430.7 s / 无尽燃油耗尽 932.1 s；全部在 7–20 分钟区间，自检硬约束 420–1200 s。
- 观众：起点 93 人 / 728,350 面，`relY=0.34–2.34m heightOk=True`；无尽 331 人 / 2,576,808 面。
- 画面：16 张最终截图全部 `err=Ok`，采集日志无 `ERROR` / `Exception` / `SHADER` / `FAIL`。
- 资源镜像：工程与 `release/godot/assets` 各 289 文件、813,591,316 字节，零差异。

## 已知边界

- 仅在本机 RTX 4060 Laptop + Vulkan Forward+ 验证，未做低配 GPU 性能基准。
- Rocketbox 观众为写实烘焙姿态，无逐帧骨骼动画。
- Godot 导入部分第三方 glTF 时有 UV 通道差异警告并回退 base color UV；不影响完整面数加载与自检，但日志仍会提示。
- 自动驾驶时长用于验收 7–20 分钟区间与完赛性，不代表每位玩家手动成绩。

## 源码重建

```powershell
$env:DOTNET_ROOT='D:\Tools\dotnet'; $env:PATH="D:\Tools\dotnet;$env:PATH"
Set-Location 'D:\RACING GAME\native-engine\ApexOverflow'
& 'D:\Tools\dotnet\dotnet.exe' build .\ApexOverflowNative.csproj -c Release --no-restore --nologo
$godot='D:\Tools\Godot\4.8-stable-mono\Godot_v4.8-stable_mono_win64\Godot_v4.8-stable_mono_win64_console.exe'
& $godot --path . --export-release 'Windows Desktop' 'D:/RACING GAME/release/godot/ApexOverflow.exe'
robocopy .\assets 'D:\RACING GAME\release\godot\assets' /MIR
```
