# APEX OVERFLOW · 全局验收报告

生成时间：2026-12-19 17:14（本地） / 2026-12-19T09:14Z；第 7 轮追加：2026-12-19 17:27（本地） / 09:27Z
验收智能体：`global_acceptance`（动态监管 + 全量测试 + 浏览器 E2E + 原生 WebView2 实机）
结论：**通过（Closed Loop）**——单元/数据/物理 **12 个测试文件（376 项断言）**全过，赛道 148/148，浏览器 E2E **61/61**，原生 WebView2 **26/26**，检查点/碰撞/出界专项探针浏览器 **6/6** + 原生 **4/4**，燃油续航探针 **7/7**，控制台 / 页面异常 / 失败请求均为 0。第 7 轮检查点/碰撞/出界修复见 **第 12 章**，第 8 轮油箱扩容见 **第 13 章**。

> 仓库说明：GitHub 仓库不包含本地验收工作目录 `.collab/`（过程日志、子智能体状态与全部实机截图），其完整快照随 Release 成品包 `APEX-OVERFLOW-v1.0-win64.zip` 分发；下文出现的 `.collab/...` 为打包快照内的相对路径。

---

## 1. 最新 UI 验收（本轮用户重点）

| 项目 | 1440×900（浏览器） | 720×430（紧凑 / 原生默认窗口） | 结果 |
|---|---|---|---|
| 实时监测 | 大厅与游戏内均无 `.monitor-rail`、`#liveDock`、`#hudMonitorBtn`、`[data-agent-monitor]`、`[data-health-monitor]`；按 Tab 不出现任何监测层 | 同左，`visibleMonitorRoots=0` | PASS |
| 右上小地图 | `STAGE MAP GPS`，外框 **188×203** @ (1240, 56)，canvas **172×172** | 外框 **176×191** @ (534, 56)，右缘 710，canvas **160×160** | PASS |
| 顶部计时器 | **313.9×46**，数字 **23px** Barlow Condensed Italic，三格（用时 / 得分 / 检查点） | **252×44**，数字 **20px**，三格完整无截断 | PASS |
| 左下遥测舱 | **336×127.3**，速度 54px 斜体，零重叠 | **336×127.3~127.8**，左下不越界 | PASS |
| NOS 条 | **336×26**，贴合遥测舱顶部，间隙 **3.7px** | **336×26**，间隙 **3.7px**（原生 DPR2 取整 4.2px） | PASS |
| HUD 覆盖率 / 重叠 | 可见面板 **9.2%**（把整条 `.hud-top` 容器计入的 ui_shot 口径为 12%）；**0 重叠** | **31.8%**（原生 31.9%）；**0 重叠** | PASS |
| 字体 | Barlow + Barlow Condensed（本地打包，离线可用） | 同左，中文回退 Microsoft YaHei UI | PASS |

关键证据：`e2e_result.json` 61/61；`native_result.json` 26/26；`e2e_run.log` / `native_run.log`；截图见 `.collab/acceptance/shots/`（`compact-720-hud.png`、`redwood-hud-layout.png`、`native-hud-driving.png` 等）。

说明：用户确认的参考界面为“左下紧凑遥测 + 右上 STAGE MAP”，本轮仅将顶部计时器从 40px 高 / 98px 三格放大到 46px 高 / 23px 数字（紧凑视口 44px / 20px），其余布局保持不变。游戏内与大厅的实时监测均彻底移除；原生 `window.apexDesktop.getAgentStatus()` 仅作为桌面桥 API 保留并已单独测试，不再占用界面。

---

## 2. 自动化测试与数据验收（本轮独立复跑）

| 套件 | 结果 | 说明 |
|---|---|---|
| `accel_feedback.test.mjs` | **48/48** | 加速反馈 / 遥测 / 换挡反馈 |
| `physics.test.mjs` | **9/9** | 车辆动力学基础 |
| `power_880.test.mjs` | **15/15** | 动力参数、BEST_TUNE 约束 |
| `rail_clearance.test.mjs` | **21/21** | 护栏同源与净空 |
| `road_surfaces.test.mjs` | **132/132** | 柏油 / 沙石 / 泥地建模与混铺 |
| `stuck_detector.test.mjs` | **29/29** | 卡死 / 出界 / 复位 |
| `tuning.test.mjs` | **28/28** | 动力调校滑杆 / 预设 / 持久化 |
| `vehicle_air_control.test.mjs` | **23/23** | 空中角速度限幅与自动回正 |
| `water_clipping.test.mjs` | **13/13** | 零水体与穿模回归 |
| `water_removal_patrol.test.mjs` | **20/20** | 全图水坑移除巡查（新增报告生成后复检） |
| `checkpoint_gate.test.mjs`（第 7 轮新增） | **32/32** | 检查点门架水平对齐 + 立柱不入路面 + 出界判定容差 |
| `tools/verify_tracks.mjs` | **148/148** | 三赛道数据 / 规模 / 三材质覆盖 / 零水体 / 坡度等 |
| `tests/dyno.mjs` | **PASS** | 默认调校 0-100km/h **2.88s**；16s 极速 193.2km/h；制动与稳定性 PASS |

合计：**11 个测试文件 370 项断言全部通过**，赛道数据 148 项通过。原始输出：`.collab/acceptance/unit_tests.txt`、`.collab/acceptance/tracks.txt`。

---

## 3. 赛道规模、三材质路面与零水体

### 3.1 赛道规模与轮廓

| 赛道 | 轮廓 | 世界尺寸 | 路线长度 | 相对旧赛道 | 检查点 | 飞坡 / 外倾弯 / 漂移区 | 高差 |
|---|---|---|---|---|---|---|---|
| `apex-grand` 天脊大奖赛环线 | 蝶形双核（butterfly） | 1080m | 2648.5m | 4.45× | 14 | 6 / 4 / 5 | 28m |
| `redwood-rally` 赤杉拉力环线 | S 形穿越（serpentine） | 960m | 2666.1m | 4.48× | 12 | 5 / 4 / 5 | 18.3m |
| `dune-canyon` 落日峡谷冲刺 | 漩涡回旋（spiral） | 1000m | 2870.4m | 4.83× | 13 | 6 / 4 / 5 | 22.4m |

主赛道世界 1080m、路线 2648.5m，均达到旧赛道 3 倍以上规模；三赛道轮廓、地形风格、强调色互不重复，合计 39 个检查点。

### 3.2 三材质路面（柏油 / 沙石 / 泥地）

- 每条赛道的 `sections[].surface` 均同时包含 `asphalt`、`gravel`、`mud`，且均为实体赛段覆盖（非仅配置字段）。
- E2E 实机读取结果：apex `asphalt→gravel→asphalt→asphalt→gravel→mud→gravel→asphalt`；redwood `asphalt→gravel→mud→mud→gravel→mud→asphalt`；dune `asphalt→asphalt→asphalt→gravel→mud→gravel→asphalt`。
- 路面专项 `road_surfaces.test.mjs` 132/132；设计说明见 `docs/ROAD_SURFACES.md`。

### 3.3 零水体（全图水坑移除）

- 水面网格 / 水域 / 水坑模型全部移除；`Terrain._auditWaterRemoval()` 从数据、网格、材质、uniform 四层审计。
- 三赛道实机全图巡查 `report.json`（09:13:15）：`allAuditOk=true`、`totalWaterPatches=0`、`totalWaterMeshes=0`、`totalSceneHits=0`、`totalGridHits=0`、`totalShots=77`、`consoleErrors=[]`。
  - 网格采样：apex 14,641 点 / redwood 14,641 点 / dune 15,876 点，合计 **45,158** 点，`waterAtHits=0`、`waterSurfaceHits=0`。
  - 场景扫描：三赛道分别 263 / 254 / 261 个网格、61 个实例组、155/152/155 个材质，水相关命中 0；可见文案水系词命中 0。
  - 路径停靠巡查：apex 22 站、redwood 26 站、dune 17 站，`runtimeWater.waterSub=0`、`surface` 均为 dry/gravel。
- E2E 三赛道 `waterAudit.ok=true`：`waterPatches=0`、`waterMeshes=0`、`waterBasins=0`，patch 只含 gravel / mud。
- 单测：`water_clipping` 13/13、`water_removal_patrol` 20/20。

---

## 4. 护栏全图巡查（修复“栏杆进赛道”）

### 4.1 几何审计（`geometry_audit.json`，09:01:47）

| 赛道 | 模式 / 边距 / 采样步长 | 最小净面净空 | 最小碰撞体净空 | 侵入违规 | 曲率反转 | 窄间隙 |
|---|---|---|---|---|---|---|
| apex-grand | ribbon / 3m / 4m | **2.18m** | 2.20m | **0** | 0 | 0 |
| redwood-rally | ribbon / 3m / 4m | **1.92m** | 1.94m | **0** | 0 | 0 |
| dune-canyon | ribbon / 3m / 4m | **2.42m** | 2.44m | **0** | 0 | 0 |

- 护栏按“赛道路面边界 + 3m 余量”生成连续 ribbon，不再使用旧版固定 ±10.4m 直折线；旧缘石条带方法已从 `Terrain.js` 移除。
- `geometry_audit.json` 的 `legacyRumbleDefect` 仅用于记录旧方法若保留会产生的侵入（合成旧缘石最小净空约 -9.9 ~ -10.8m），**当前实现不生成该几何**。
- 护栏 21/21 单测通过；E2E 三赛道实机读取护栏碰撞体与视觉同源：apex 1346、redwood 1348、dune 1456，点数 1348/1350/1458，与运行时一致性日志完全一致。

### 4.2 实机全览与站点巡查（`patrol_runtime.json`，09:11:09）

- 三赛道各完成 **4×4 全览分块**（16 张/赛道，合计 48 张）与沿路站点巡检：apex 23 站、redwood 23 站、dune 25 站。
- 三赛道 `consistency.ok=true`：`maxPostErr ≤ 0.00002m`、`maxBeamPosErr ≤ 0.00002m`、`maxCapErr=0`、`maxBeamScaleErr=0`、`legacyRumbleMethodPresent=false`。
- apex 开发预览轮次日志中的 1 条 console 记录为 Vite HMR WebSocket 提示，不是应用异常；正式 E2E 与原生 WebView2 均 0 console error / 0 pageerror。

---

## 5. 赛车元素部署设计

E2E 从真实场景 `RaceElements` 组读取的部署结果（三赛道均通过）：

| 赛道 | 门架类型 | 桁架件数 | 羽旗 | 发车格 | 横幅最小净空 | 横梁净空 | 塔柱路缘净空 | 羽旗路线净空 |
|---|---|---|---|---|---|---|---|---|
| apex-grand | start / finish / split1 / split2 | 980 | 18 | 有 | 6.86m | 7.93m | 4.88m | 6.25m |
| redwood-rally | start / finish / split1 | 722 | 12 | 有 | 6.86m | 7.93m | 4.88m | 6.25m |
| dune-canyon | start / finish / split1 / split2 | 968 | 19 | 有 | 6.86m | 7.93m | 4.89m | 6.25m |

结论：起终点桁架门架、品牌横幅、分段计时门、发车格、拉力羽旗全部就位；所有横幅/横梁/塔柱/羽旗净空均大于 4m，无赛道侵入。redwood 按路线节奏部署 1 个分段门（apex/dune 各 2 个），属于设计差异，验收按每条赛道 ≥1 个分段门判定通过。证据：`.collab/elements/probe-report.json`、`.collab/acceptance/shots/redwood-hud-layout.png`（中间审阅截图已在交付打包前清理）。

---

## 6. 车辆物理、氮气与动力调校

- **空中约束**：`vehicle_air_control.test.mjs` 23/23、`physics.test.mjs` 9/9、`power_880.test.mjs` 15/15。
- **实机腾空压测**（redwood，持续打方向）：最大角速度 **4.51 rad/s**（阈值 7.2），松键后落地回正；原生实机静置 450ms 后 `upY=0.995`、`|ω|=0.03 rad/s`、`grounded=true`，无无限翻滚。
- **驾驶与响应**：E2E redwood 2.8s 加速至 106.9km/h / 位移 37.0m；dune 1.8s 至 89.3km/h；原生 720×430 加速至 100.4km/h、位移 34.3m，遥测数值全部有限。
- **氮气（Shift）**：满充能后按 Shift → `state=active`、`extraThrust=4800N`、`vehicle.boost.active=true`、包络 1.0、剩余比例 0.92，HUD 文案切为“加速中”；redwood 与 dune 均通过。
- **动力调校**：设置面板 “车辆调校 TUNING” 可切换，6 个滑杆、5 个预设、实时指标（一挡轮端扭矩 13.3 kN·m / 峰值功率估算 739 kW / 6 挡红线车速 292 km/h）；默认选中并恢复 **BEST_TUNE（`apex-best` 天脊最佳调校 · APEX BEST）**，提示“已恢复默认 · 天脊最佳调校”；`tuning.test.mjs` 28/28。

---

## 7. 浏览器端到端 E2E（61/61）

脚本：`.collab/supervisor/e2e_live.mjs`（v3 新口径）；结果：`.collab/acceptance/e2e_result.json`；日志：`.collab/acceptance/e2e_run.log`。

- **三赛道与切换**：apex 大厅启动、三张赛道卡可选、点选 redwood 后写入 localStorage 并真实重载；dune 直达大厅正常。
- **每赛道完整性**：三材质实体赛段、零水体审计、RaceElements 净空、护栏碰撞体同源均逐条通过。
- **redwood 全流程**：进入 HUD（无监测节点）→ HUD 布局断言 → 设置/ESC → 调校页切换 + 恢复最佳调校 → 驾驶 → 转向 → 腾空压测 → Shift 氮气 → 结算弹层（28,640 / 9,840）→ 再跑一次重置。
- **dune 流程**：HUD 布局 → 驾驶 → 转向 → 氮气。
- **1024×640**：无监测栏与按钮、无横向溢出、主内容占满宽度、开始按钮首屏可操作。
- **720×430**：大厅无横向溢出；HUD 四组断言全部通过（小地图、计时器、遥测舱+NOS、无监测节点）。
- **诊断**：浏览器 console error 0、pageerror 0、失败请求 0、HTTP≥400 0。

---

## 8. 原生桌面端 WebView2 验收（26/26）

脚本：`.collab/supervisor/native_accept.mjs`；结果：`.collab/acceptance/native_result.json`；日志：`.collab/acceptance/native_run.log`；截图：`.collab/acceptance/shots/native-hud-driving.png`。

- 真实进程：`release/native/ApexOverflow.exe`（PID 12324），WebView2 / Edge 159，加载 `https://apex.game/index.html` 本地虚拟域，无 localhost / 外网请求（20 个 https 本地资源 + 2 个 blob，external=0）。
- 桌面桥：`window.apexDesktop`（shell `dotnet-webview2`、`1.0.0-native`）8 个方法齐全 + WebView2 `hostObjects.apexNative`；`runtimeLabel=DESKTOP`、`body.is-desktop`。
- 原生大厅：三张赛道卡可选且选中态一致；三赛道高差均为真实米数；无监测栏/按钮/节点；开始按钮在 720×430 内可操作。
- 实机 HUD（720×430@2）：无监测节点；重叠 0；覆盖率 31.9%；小地图 176×191 / canvas 160；计时器 252×44 / 20px；遥测舱 336×127.8 + NOS 336×26 / gap 4.2px。
- 原生驾驶：峰值 100.4km/h、位移 34.3m、FPS 实测 57~77；空中压测最大 |ω|=4.51、落地静置回正（upY 0.995 / ω 0.03）。
- 设置面板 9 张环境卡可开、ESC 可关；危险/本机外链（http example、localhost、127.0.0.1、file:、javascript:）全部返回 `false`。
- 全屏切换：720×430 → 1600×1000 → 恢复 720×430，尺寸精确还原。
- 外部导航 `https://example.com/...` 被宿主拦截，URL 保持 `https://apex.game/index.html`。
- 状态文件实时链路：向 `.collab/status/supervisor.json` 写入 `NATIVE_LIVE_*` 标记后 `getAgentStatus()` 1.5s 内读到，回收后再次读取已消失（不依赖已移除的 UI 监测栏）。
- 诊断：WebView2 期间 console error 0、pageerror 0、失败请求 0、HTTP≥400 0。

补充：可访问性专项 `a11y_audit.mjs`（较早 16:57 轮次，DOM id/结构与当前一致）结果 8/8，见 `.collab/supervisor/a11y_result.json`。

---

## 9. 复现命令

```powershell
# 数据/赛道验收
node tools/verify_tracks.mjs

# 全部 Node 测试 + 动态测功
Get-ChildItem tests -Filter *.test.mjs | ForEach-Object { node $_.FullName; if ($LASTEXITCODE) { throw $_.Name } }
node tests/dyno.mjs

# 浏览器 E2E（自动启动 preview:5199，使用最新 dist）
node .collab/supervisor/e2e_live.mjs

# 原生 WebView2 验收（先构建并启动 release/native/ApexOverflow.exe，CDP 9333）
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\build-native.ps1
Start-Process ".\release\native\ApexOverflow.exe"
node .collab/supervisor/native_accept.mjs
```

---

## 10. 交付物与证据索引

- 桌面入口：`release/native/ApexOverflow.exe`（桌面快捷方式 `APEX OVERFLOW.lnk` 指向该 exe），同目录 `dist/` 已同步最新前端（17:11:35）。
- 验收证据：`.collab/acceptance/e2e_result.json`、`.collab/acceptance/native_result.json`、`.collab/acceptance/unit_tests.txt`、`.collab/acceptance/tracks.txt`、`.collab/acceptance/shots/`。
- 巡查证据：`.collab/rail-patrol/geometry_audit.json`、`.collab/rail-patrol/patrol_runtime.json`、`.collab/water-patrol/report.json`、`.collab/elements/probe-report.json`（原始截图 / 瓦片等大体积过程产物已在交付打包前清理，仅保留最终验收截图）。
- 脚本：`.collab/supervisor/e2e_live.mjs`、`.collab/supervisor/native_accept.mjs`。
- 其他专项：`docs/TECH_STACK.md`、`docs/ROAD_SURFACES.md`、`docs/OPEN_SOURCE_METHODS.md`、`docs/OSS_AUDIT.md`、`.collab/ui/racing_game_ui_research.md`。

## 11. 备注 / 边界

1. **实时监测界面已完全移除**：游戏内无抽屉/按钮/Tab 切换，大厅也不再渲染监测栏；`public/agent-status.json` 与原生 `getAgentStatus()` 仍可作为外部状态桥/调试数据源，但不占游戏界面。
2. **redwood 分段门数量**：redwood 仅部署 `start / finish / split1` 三个门（12 面旗），apex / dune 各 4 门；如后续要求每条赛道固定 2 个 split，属于新增设计需求，不在本轮缺陷范围。
3. **原生产物同步**：当前运行实例验证的是 `release/native/ApexOverflow.exe` + 同目录最新 `dist/`；分发时请整体保留 `release/native/` 目录，不要只拷贝 exe。若 root 后续重新运行 `build-native.ps1`，应以最新 `dist` 时间戳和本报告脚本再次复跑为准。

---

## 12. 第 7 轮修复：检查点水平门架 + 路标实体碰撞 + 出界判定容差

> 对应反馈：“检查点是歪七扭八挂在跑道上的 / 路标什么的做出碰撞效果”“出界罚分过于严苛，明明在跑道里都被扣分”。

### 12.1 根因（实测数据）

- **检查点歪斜**：旧 `_buildCheckpoints()` 从未设置 `rotation.y`，横梁永远沿世界 X 轴；更隐蔽的是检查点坐标取自折线 `route` 顶点，弯道处折线切向与**真实可见路面（Catmull-Rom 平滑带）切向**最多相差 **44.6°**（dune CP13），所以即使按 `locateRoute` 旋转仍会歪挂。旧立柱半径取 `cp.r=14`，落在护栏外。
- **出界误罚**：旧 `Scoring.update` 用 `routeDistance(x,z) > 15.5`，即“到折线弦中心线的距离”。apex 平滑中心线在 s≈461m 处距折线弦 **18.25m**，但该点距真实路面边缘净距 **-10.40m**（明确在沥青路面内）——旧口径在弯道中间必然扣分。三道共 1345 个中心线采样中 106 个 >15.5m。

### 12.2 修复内容

| 模块 | 改动 |
|---|---|
| `src/world/RoadCorridor.js`（新） | 与路面 ribbon / 护栏同源（centripetal Catmull-Rom，`arcLengthDivisions=2400`）的中心线走廊；最近点做相邻段精确投影，返回位置 / 切向 / 局部半宽 / 净距 `edgeClearance`（>0 在路面外，<0 在路面内） |
| `src/world/CheckpointGeometry.js`（新） | 门架中心吸附平滑中心线最近点，`yaw=atan2(-tx,-tz)`，横向法线 `across=(-tz,tx)` 严格垂直行进方向；`halfSpan` 从 `hw+0.55` 起向外搜索，保证两根立柱中心距真实路面边缘 ≥0.55m（±0.16m 柱半径余量）且仍远在护栏（边缘外 3.0m）以内 |
| `src/world/Terrain.js` | `_buildCheckpoints`：`g.rotation.y=gate.yaw`，立柱各自贴地、横梁保持水平，横幅随门架跨度加宽到 **13.9~15.2m**（1024×112 碳纤斜纹 + 琥珀/信号红 + 斜体大号 CHECKPOINT 字样），并在字体就绪后重绘；立柱 / 横梁注册 Rapier 静态碰撞体。`_addSign`：牌板 + 两根牌柱实体碰撞。新增 `_addStaticBox`、`roadEdgeClearance`、`staticColliders/staticColliderMeta` |
| `src/world/TrackDressing.js` | 全部 `SIGN_SITES` 牌板与 `POLE_SITES` 牌柱按视觉同尺寸/同位置创建静态碰撞体 |
| `src/world/RaceElements.js` | START/FINISH/SPLIT 桁架门架的两侧塔柱与横梁创建静态碰撞体（位于护栏外，不占路面） |
| `src/game/Scoring.js` | 新增常量 `OFF_TRACK_MARGIN = 3.2` 与纯函数 `isOffTrackAt(terrain,x,z)`：按真实平滑路面边缘净距 `>3.2m` 才判出界（护栏在边缘外 3.0m，护栏以内含路肩/缓冲区一律不罚）；旧 `routeDistance` 仅作无走廊时的兼容回退 |
| `.collab/cp_probe.mjs`、`.collab/native_cp_probe.mjs`（新） | 浏览器与原生实机探针：门架对齐角、立柱净距、碰撞体清单、弯道中心零罚分行驶、冲撞立柱挡停、0 错误 |
| `tests/checkpoint_gate.test.mjs`（新） | 32 项回归：三赛道 39 门架垂直/朝向/跨度/立柱位置；走廊内净距；旧口径误判复现；Scoring 罚分与不罚分两条路径 |

### 12.3 三赛道门架与碰撞体实测

| 赛道 | 检查点 | 门架与平滑路切向最大夹角 | 半跨范围 | 立柱距路面边缘净距 | 护栏余量 |
|---|---|---|---|---|---|
| apex-grand（天脊大奖赛环线） | 14 | **0.097°** | 9.55~11.40m | 0.73~0.77m | 3.0m |
| redwood-rally（红木拉力环线） | 12 | < 0.5° | 9.05~10.55m | 0.73~0.77m | 3.0m |
| dune-canyon（沙丘峡谷冲刺） | 13 | < 0.5° | 10.15~11.35m | 0.72~0.79m | 3.0m |

Rapier 静态碰撞体（apex 实测，三条赛道同一生成管线）：**1157 个** = 检查点立柱 28 + 检查点横梁 14 + 路牌牌板 536 + 牌柱 567 + 门架塔柱 8 + 门架横梁 4。

### 12.4 实机闭环结果

| 验收项 | 脚本 | 结果 | 关键实测 |
|---|---|---|---|
| 门架几何 / 立柱 / 出界判定单测 | `tests/checkpoint_gate.test.mjs` | **32/32 PASS** | 39 门架 across·tangent<1e-6；弯道中心旧弦距 18.25m → 新判定不出界；净距 -2.4m 连续 2s 罚分 0；净距 +4.6m 1s 罚分 55 / 计时 +0.30s |
| 浏览器实机探针 | `.collab/cp_probe.mjs` | **6/6 PASS** | 真实 Terrain：14 门架 maxAngle 0.097°、立柱最小净距 0.64m；弯道中心按住 W 行驶 1.4s 速度 63km/h、`offTrack=false`、`penalty=0`；5.2m 加速冲向检查点立柱 2.5s 未穿过柱心（车心最近 2.46m，峰值 27.4km/h 被挡停）；0 console error |
| 原生 WebView2 检查点探针 | `.collab/native_cp_probe.mjs` | **4/4 PASS** | 真实 `ApexOverflow.exe`（`https://apex.game`，`apexDesktop=true`）：门架 maxAngle 0.097°、立柱净距 0.64m、1157 个碰撞体；弯道中心行驶 1.5s 速度 66.1km/h、penalty 0 |
| 浏览器 E2E | `.collab/supervisor/e2e_live.mjs` | **61/61 PASS** | 三赛道 / 双视口 / 调校 / 氮气 / 无监测 / 零水体 / 三材质 / HUD；0 错误 |
| 原生 WebView2 全量验收 | `.collab/supervisor/native_accept.mjs` | **26/26 PASS** | 720×430@2 + 全屏 1600×1000；0 外部请求；0 console/page error |
| 全部 Node 测试 | `tests/*.test.mjs` | **11 文件 370 项全过** | accel 48 / checkpoint_gate 32 / physics 9 / power 15 / rail 21 / road_surfaces 132 / stuck 29 / tuning 28 / air 23 / water_clipping 13 / water_removal_patrol 20 |
| 赛道数据 | `tools/verify_tracks.mjs` | **148/148 PASS** | 三赛道 39 CP、三材质分段、零水体 |
| 动态测功 | `tests/dyno.mjs` | **PASS** | 默认 BEST_TUNE 0-100km/h 2.88s；制动与稳定性通过 |

### 12.5 复现命令（第 7 轮新增）

```powershell
node tests/checkpoint_gate.test.mjs          # 32/32 门架几何 + 出界判定回归
node .collab/cp_probe.mjs                    # 6/6 浏览器实机（自动起 preview:5188）
node .collab/native_cp_probe.mjs             # 4/4 原生实机（需 ApexOverflow.exe 带 CDP 9333 运行）
node .collab/supervisor/e2e_live.mjs         # 61/61 浏览器 E2E
node .collab/supervisor/native_accept.mjs    # 26/26 原生验收
```

### 12.6 证据与截图

- 探针原始结果：`.collab/root-shots/cp-probe.json`、`.collab/root-shots/native-cp-probe.json`。
- 实机截图（归档于 `.collab/acceptance/shots/`）：`cp-gate-cp5-32m.png`（弯道 CP5 远景：门架水平横跨路面）、`cp-gate-cp10-14m.png`（CP10 近景：横幅正对来车可读）、`native-cp-gate-cp5.png`（原生全屏 1600×1000）、`cp-post-collision.png`（冲撞立柱挡停）。
- 回归/验收原始输出：`.collab/supervisor/e2e_result.json`、`.collab/supervisor/native_result.json`、`.collab/acceptance/`。

> 边界说明：门架几何、立柱净距与出界判定为三赛道全量纯函数 + 走廊数据覆盖；浏览器与原生实机行驶探针（弯道零罚分、冲撞立柱）在默认赛道 apex-grand 上执行，redwood / dune 的实机驾驶由 E2E 61/61 与原生 26/26 覆盖。出界罚分仅在车辆真实越过护栏（距路面边缘 >3.2m）且速度 >6km/h 时生效。

---

## 13. 第 8 轮：油箱扩容与全程续航（2026-12-19）

### 13.1 问题与改动

- 现象：旧设定油箱 68 L、时间压缩 22×，全油门约 1.08 L/s，约 60 s 见底，用户反馈“开一半没油了 / 不足以支持完成全程”。
- `src/core/Config.js` `VEHICLE.fuel`：`tankLiters` 68 → **120 L**；`timeCompression` 22 → **7×**（油耗回到接近真实的时间尺度）。
- 峰值扭矩工况全油门油耗约 **0.36 L/s**，满油全油门连续续航约 **330 s（5.5 分钟）**；按 70 km/h 保守均速可行驶约 6.4 km，覆盖最长赛道 2 圈以上。
- `index.html` 初始油量占位 68 → 120；`src/ui/Hud.js` 注释同步更新；HUD 油量 3 位数在 1440×900 与 720×430 下均不裁剪、不溢出。

### 13.2 验收结果

| 验收项 | 结果 | 关键实测 |
|---|---|---|
| `tests/fuel_endurance.test.mjs` | **6/6 PASS** | 容量 ≥100 L、全油门油耗 ≤0.42 L/s、全油门续航 ≥300 s、70 km/h 保守续航 ≥ 最长赛道 2 圈、110 s/圈全油门激进估计 ≥2 圈、旧设定无法跑完一圈的回归对照 |
| 浏览器实机探针 `.collab/fuel_probe.mjs` | **7/7 PASS** | 开局 120 L / HUD“120”；16 s 全油门余油 114.19 L、消耗 5.81 L、均耗 0.363 L/s；外推满油 330 s ≈ 14.8 km @161 km/h；HUD 与真实油量同步；1440 与 720×430 不裁剪；0 错误 |
| 原生 WebView2 新 exe 实测 | **PASS** | 最终重编的 `ApexOverflow.exe`（与 `dist` 42/42 文件哈希一致）内读取 `vehicle.fuel=119.09`、HUD“119 L”（验收行驶后的余油），确认桌面交付版为 120 L 油箱 |
| `tests/dyno.mjs` | **PASS** | 默认 BEST_TUNE 0-100 km/h 2.88 s；16 s 极速 193.2 km/h，16 s 全油门油耗 5.49 L；稳定性与制动 PASS |
| 全部 Node 单测 | **12 文件 376 项全过** | 原 11 文件 370 项 + `fuel_endurance` 6 项 |
| 赛道数据 `tools/verify_tracks.mjs` | **148/148 PASS** | 无回归 |
| 浏览器 E2E `e2e_live.mjs` | **61/61 PASS** | 基于最新 dist，0 失败 |
| 原生全量验收 `native_accept.mjs` | **26/26 PASS** | 新 exe + 新 dist，720×430@2 与全屏 1600×1000，0 console/page error |

### 13.3 证据与归档

- 探针原始结果：`.collab/acceptance/fuel-probe.json`；截图 `.collab/acceptance/shots/fuel-720.png`、`.collab/acceptance/shots/fuel-cluster-1440.png`。
- 最新回归输出：`.collab/acceptance/unit_tests.txt`、`.collab/acceptance/tracks.txt`、`.collab/acceptance/dyno_latest.log`、`.collab/acceptance/e2e_live_latest.txt`、`.collab/acceptance/native_accept_latest.txt`、`.collab/acceptance/e2e_result.json`、`.collab/acceptance/native_result.json`。
- 交付包：`release/APEX-OVERFLOW-v1.0-win64.zip`（压缩 97.59 MB / 解压 123.97 MB / 475 条目）已用重新编译的 `release/native/ApexOverflow.exe` 与镜像同步的 `release/native/dist`（120 L 版前端）重建，并覆盖桌面同名压缩包；打包前自动剔除 `native/bin`、`native/obj`、`.collab/supervisor/shots`（过程截图）等中间产物，同时清除 `release/native/dist/assets` 中 5 个旧哈希 JS 残留（约 17 MB）。
