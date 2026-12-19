# APEX OVERFLOW

> 基于 Three.js + Rapier 的公路拉力赛车游戏，配套 .NET 8 + WebView2 原生 Windows 桌面宿主。
> 三条大尺度闭环赛道、柏油/砂石/泥地三材质路面、受约束的空中物理与默认大动力调校。

![APEX OVERFLOW](docs/hero.png)

## 界面预览

| 赛事大厅 | 赛道 HUD（红杉拉力） |
|---|---|
| ![大厅](docs/screenshots/lobby.png) | ![红杉拉力 HUD](docs/screenshots/hud-redwood.png) |
| **原生桌面端驾驶** | **水平门架检查点** |
| ![原生 WebView2 驾驶](docs/screenshots/hud-native.png) | ![检查点门架](docs/screenshots/checkpoint-gate.png) |
| **调校与设置** | **720×430 紧凑 HUD** |
| ![调校](docs/screenshots/tuning.png) | ![紧凑 HUD](docs/screenshots/hud-compact-720.png) |

## 立即开玩

**Windows 玩家（推荐）**：前往 [Releases](https://github.com/KobeBryant82410/apex-overflow/releases) 下载 `APEX-OVERFLOW-v1.0-win64.zip`（约 97.6 MB），解压后双击 `启动游戏.bat`（或 `release\native\ApexOverflow.exe`）即可开跑。成品为自包含 .NET 8 + WebView2 单文件桌面端，无需安装 Node.js / .NET，仅需 Windows 10/11 x64 自带的 WebView2 Runtime。

**从源码运行（浏览器 / 开发）**：

```bash
npm install
npm run dev          # http://127.0.0.1:5180
npm run build        # 产物 dist/
```

**重新编译 Windows 原生宿主**（需 .NET 8 SDK x64，建议使用 PowerShell 7 / `pwsh`）：

```powershell
pwsh -NoProfile -ExecutionPolicy Bypass -File .\scripts\build-native.ps1
```

## 操作

| 按键 | 作用 |
| --- | --- |
| `W` / `S` | 油门 / 刹车与倒车（空中：俯仰姿态微调） |
| `A` / `D` | 转向（空中：有限度滚转，松手自动回正） |
| `Space` | 手刹漂移 |
| `Shift` | 氮气加速（短时增压） |
| `R` | 复位到上一检查点 |
| `C` | 切换追尾 / 座舱视角 |
| `Esc` | 环境、天气与调校设置（含 BEST TUNE 默认调校） |

## 当前特性

- **三条非圆形闭环赛道**：天脊大奖赛环线（蝶形双核，2.69 km / 世界 1080 m）、赤杉拉力环线（S 形穿越，2.70 km / 1000 m）、落日峡谷冲刺（漩涡回旋，2.91 km / 1000 m）。
- **三材质路面**：每条赛道均包含柏油（asphalt）、砂石（gravel）、泥地（mud）实体赛段，抓地、滚阻、音效与视觉分层；**全场景零水体**（已彻底移除所有水体建模及其音效、粒子与 HUD 分支，仅保留干地、泥槽与砂石带）。
- **车辆物理**：自研射线悬架 + Rapier3D 刚体；6 速变速箱/四驱；空中角速度上限与松键自动稳姿，禁止无限翻滚；默认 `BEST_TUNE` 大动力调校。
- **赛车化 HUD**：左下紧凑遥测舱（336×127）与贴顶 NOS 条；顶部放大计时塔（46px）；右上 188×203 STAGE MAP；Barlow / Barlow Condensed 字体离线打包。
- **干净的玩家界面**：游戏内无实时监测抽屉，大厅“实时任务与检测”整栏与工具栏入口已彻底删除；大厅为单列全宽赛事控制台。
- **桌面端**：`.NET 8 WinForms + Edge WebView2` 自包含单文件，离线本地虚拟域 `https://apex.game`，单实例、全屏、安全外链拦截；桌面快捷方式已指向最新 `release/native/ApexOverflow.exe`。

## 验收与文档

最近一轮（第 8 轮 · 油箱 120 L）闭环验收全部通过：

| 验收层 | 结果 | 说明 |
|---|---|---|
| 单元 / 回归测试 | **12 个文件 376 项全过** | `tests/*.test.mjs`：物理、空中约束、调校、护栏净空、三材质路面、零水体、检查点门架、燃油续航等 |
| 赛道数据验收 | **148/148** | 三赛道几何、三材质覆盖、零水体、门架与护栏净空 |
| 动态测功 `tests/dyno.mjs` | **PASS** | 默认 BEST_TUNE：0-100 km/h 2.88 s，16 s 极速 193.2 km/h，16 s 油耗 5.49 L |
| 浏览器实机 E2E | **61/61** | 三赛道 / 双视口 / 调校 / 氮气 / 无监测 / 零水体 / HUD 布局，0 控制台错误 |
| 原生 WebView2 实机验收 | **26/26** | 真实 `ApexOverflow.exe`：720×430@2 与全屏 1600×1000、离线 `https://apex.game`、桌面桥安全测试、0 错误 |
| 燃油续航探针 | **7/7** | 开局 120 L，16 s 全油门余油 114.19 L、均耗 0.363 L/s，满油全油门约 330 s（可跑最长赛道 2 圈以上） |

- `docs/ACCEPTANCE.md` — 全局验收报告（测试、浏览器 E2E、真实原生 WebView2、巡查结论）
- `docs/OPEN_SOURCE_METHODS.md` — GitHub 开源赛车游戏方法调研与落地映射
- `docs/OSS_AUDIT.md` — 依赖与许可审计
- `docs/TECH_STACK.md` — 技术栈与桌面宿主架构
- `docs/ROAD_SURFACES.md` — 三材质路面建模与混铺设计

> 说明：本地验收工作目录 `.collab/`（过程日志、子智能体状态与全部实机截图）不纳入 Git 仓库，其完整快照随 Release 压缩包分发；本 README 的「界面预览」已收录代表性截图。

常用验证命令：

```bash
node tools/verify_tracks.mjs --out tests/track_acceptance.json   # 148 项赛道/路面/零水体验收
node tests/dyno.mjs                                              # 动力、制动与稳定性
node tests/fuel_endurance.test.mjs                               # 油箱续航 6 项
Get-ChildItem tests -Filter *.test.mjs | ForEach-Object { node $_.FullName }
```

## 目录结构

```text
src/
  main.js              入口、主循环与系统整合
  core/                Config / Input / SoundSystem
  physics/             Vehicle.js 射线悬架车辆
  world/               Terrain / TrackRegistry / TrackLayout / RailLayout / RoadSurfaces / TerrainMaterial / RaceElements / TrackDressing / tracks/*
  vehicle/             GltfCar / CarModel / 涂装与轮毂
  render/              灯光、环境、云层、山脉、后期
  game/                ChaseCamera / IntroSequence / Scoring / Abilities
  ui/                  Hud / HudLayout / HudEffects / Minimap / Lobby / WeatherPanel / LiveMonitor(仅内部健康快照与赛道摘要)
  fx/                  Effects / AmbientFX
native/                .NET 8 WinForms + WebView2 原生宿主源码
release/native/        编译产物 ApexOverflow.exe 与 dist/（由 build-native.ps1 生成，不纳入 Git）
tests/ tools/ scripts/ 自动化测试、赛道验收、测功与原生构建脚本
```

## 许可与素材

- **three.js / Rapier** — MIT / Apache-2.0；**Barlow / Barlow Condensed** — SIL OFL 1.1（`@fontsource` 本地打包）。
- **Ferrari 458 GLB** — vicent091036，CC-BY 4.0（three.js 示例资源）；**天空 HDRI** — Poly Haven CC0；**Draco** — Apache-2.0。
- 开源赛车项目（SuperTuxKart / VDrift / Stunt Rally / Speed Dreams / Trigger Rally）仅用于方法调研，未复制代码或素材，详见 `docs/OSS_AUDIT.md`。

