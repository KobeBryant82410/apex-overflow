# 开源赛车游戏方法调研与落地映射

> 原则：只借鉴公开项目中的**通用方法、交互范式与工程结构**，不复制 GPL 代码、模型、贴图、音频或赛道数据。Apex Overflow 的游戏逻辑、赛道数据、HUD 样式、着色器与物理调校均为本仓库原创实现；直接依赖仅使用 MIT / Apache-2.0 / SIL OFL 许可的库与字体。

## 1. 参考项目（2026-12-19 通过 GitHub API 核对）

| 项目 | 仓库 | 许可 | 借鉴的方法 | 本仓库落地 |
| --- | --- | --- | --- | --- |
| SuperTuxKart | https://github.com/supertuxkart/stk-code | GPL-2.0-or-later（代码；素材另有许可，GitHub 自动识别为 NOASSERTION） | 街机卡丁车 HUD 分区：速度/挡位/圈速/道具槽独立成组；小地图与领先信息固定角落；氮气作为短时增压槽 | 左下遥测舱（速度、挡位、RPM、换挡灯、燃油、G 值）+ 贴顶单行 NOS 条；右上 STAGE MAP；顶部计时塔 |
| VDrift | https://github.com/VDrift/vdrift | GPL-3.0 | 模拟赛车的车辆参数分层（动力、变速、轮胎、空气控制）与“默认可用调校 + 可编辑参数”思路 | `BEST_TUNE` 默认调校；`tuning` 持久化；设置面板动力/操控滑轨；`tests/tuning.test.mjs` 与 `dyno.mjs` |
| Stunt Rally | https://github.com/stuntrally/stuntrally | GPL-3.0 | 拉力赛段按路面分段（柏油/砂石/泥地）、飞坡与高地落差、赛段选择先展示路线/长度/难度 | 三赛道 `sections[].surface` 分段；`RoadSurfaces` + `TerrainMaterial` 三材质分层；大厅赛道卡（路线图、长度、CP、材质圆点、难度） |
| Speed Dreams | https://github.com/argos-research/speed-dreams | GPL-2.0 | 赛道中心线/宽度/检查点数据驱动；遥测读数以数字而非装饰性表盘为主；弯道节奏设计 | `trackFactory` 路线采样/宽度/坡度/外倾弯；`verify_tracks.mjs` 148 项数据验收；HUD 以数字遥测为核心、隐藏圆环表盘 |
| Trigger Rally | https://github.com/CodeArtemis/TriggerRally | GPL 系（GitHub 自动识别为 NOASSERTION，使用前须核对仓库 LICENSE） | 浏览器/WebGL 拉力赛的轻量加载、赛段—检查点闭环、路面反馈与驾驶提示 | Vite + Three.js + Rapier 的闭环赛道与检查点进度；HUD 底部淡化按键提示；WebView2 本地桌面封装 |

## 2. 界面与字体

- **去“苹果软件化”**：不采用大圆角玻璃卡片作为游戏内主体；统一为碳纤斜纹、1px 冷灰描边、3px 信号红/琥珀标记、切角与斜体窄体数字（Barlow Condensed Italic）。
- **HUD 层级**：赛道主体优先，HUD 覆盖面积 1440×900 约 12%；左下遥测舱 336×127，NOS 条 336×26 与舱体仅隔 3.7px；顶部计时塔 46px 高（3 格 × 98px，主数字 23px）；右上 STAGE MAP 188×203。
- **彻底移除监控 UI**：游戏内 `#liveDock` / `#hudMonitorBtn`、大厅 `.monitor-rail`（“实时任务与检测”）与工具栏 `#lobbyMonitorBtn` 全部删除，页面不再实例化 `AgentMonitor` 或轮询 `agent-status.json`；大厅改为单列全宽。
- **字体**：`@fontsource/barlow` 与 `@fontsource/barlow-condensed`（SIL OFL 1.1）本地打包，离线可用；中文回退 `Microsoft YaHei UI / PingFang SC / Noto Sans SC`。

## 3. 赛道、路面与物理

- **规模**：主赛道天脊大奖赛环线 2.69 km / 世界 1080 m，约为旧赛道 4.4 倍；赤杉拉力环线 2.70 km / 1000 m（S 形）；落日峡谷冲刺 2.91 km / 1000 m（漩涡回旋）。全部为闭环，非圆形同质化布局。
- **三材质路面**：每条赛道均含柏油（asphalt）、砂石（gravel）、泥地（mud）实体赛段，对应不同抓地/滚阻/视觉；`tests/road_surfaces.test.mjs` 132 项、`tools/verify_tracks.mjs` 148 项覆盖。
- **零水体**：所有 water patch、水面网格、水花音效/粒子与水相关 HUD 分支均已移除；干泥槽调高粗糙度避免被误读为积水；`tests/water_clipping.test.mjs` 13 项 + `tests/water_removal_patrol.test.mjs` 18 项。
- **物理约束**：Rapier3D 射线悬架车辆；空中按键仅做有限特技，角速度上限 + 松键自动稳姿，禁止无限翻滚；`BEST_TUNE` 默认大动力调校（实测 0–100 km/h 约 2.9–3.0 s，极速约 300 km/h）；`vehicle_air_control.test.mjs` 23 项、`power_880.test.mjs` 15 项、`physics.test.mjs` 9 项。
- **护栏同源**：护栏由路线采样 + 路宽直接生成，几何审计三赛道 0 违规、0 曲率反转，最小净面净空 apex 2.18 m / redwood 1.92 m / dune 2.42 m。

## 4. 工程与交付

- **引擎与渲染**：Three.js 0.180（MIT）+ Rapier3D 0.17（Apache-2.0）+ Vite 7（MIT）。
- **桌面封装**：.NET 8 WinForms + Edge WebView2 自包含单文件 `release/native/ApexOverflow.exe`；本地虚拟域 `https://apex.game` 离线加载 `dist/`，无外部 CDN 依赖。
- **桌面快捷方式**：`APEX OVERFLOW.lnk` 直接指向最新 `release\native\ApexOverflow.exe`。

