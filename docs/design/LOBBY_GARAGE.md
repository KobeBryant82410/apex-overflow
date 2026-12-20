# 首页大厅与高模车库交付说明

> 交付时间：2026-12-19 18:00 UTC（本地 2026-12-20 02:00）  
> 涉及文件：`index.html`、`src/ui/Lobby.js`、`public/vehicle-showcase/*`、`docs/CROWD_VERIFY.md`  
> 实机脚本：`.collab/lobby_garage/lobby_e2e.mjs`；报告：`.collab/lobby_garage/after/report.json`

## 1. 首页玩法与视觉升级

- **五图全览**：桌面端赛道网格改为 5 列，`天脊大奖赛环线 / 赤杉拉力环线 / 落日峡谷冲刺 / 无尽地平线 / 霓虹都会环线` 一行完整展示；卡片给出模式、预计时长（约 10 / 13 / 15 / 17 / 12 分钟）、长度、CP、路面、高差、难度与场景特色。
- **真实高模车库**：车库卡片不再使用侧视 SVG 概念图，改用真实 `VehicleVisual` + GLB 渲染的透明车图（`public/vehicle-showcase/<id>-card.png`）；Hero 区域新增 `SELECTED MACHINE` 车图与关键规格，点选座驾同步更新。
- **信息修正**：修复车重显示（1450 kg 由错误的 `14.5t` 修正为 `1.45 t`）；展示每车准确整车三角面数、引擎/驱动、4 套涂装色板、来源作者与许可证。
- **玩法入口**：Hero 新增 6 个快捷入口——经典竞速、拉力远征、落日峡谷、霓虹都会、无尽模式、随机发车。缺省点击直接进入对应实景；随机发车会同时抽取不同地图与不同座驾并实际载入。
- **无尽模式文案**：Hero、模式按钮与提示明确“四象生态无缝衔接、实时天气轮转、燃油耗尽后结算、不设圈数上限”，并保留 HUD 无尽条。
- **响应式与无障碍**：1440×900、1280×720、390×844 无横向溢出；390 宽度下赛道/载具单列、模式入口 2 列；`#startBtn` 焦点环 3px，Tab 可移出，赛道卡支持 Space 选择（绕开局内 `Input.js` 对 Space 的全局拦截）。
- **包体轻量化**：无新增 JS 依赖；4 组车图共约 1.9 MB，静态加载、无额外运行时渲染开销。

## 2. 四台高模座驾（首页展示数据）

| ID | 名称 | 定位 | 面数（整车） | 来源 / 许可 | 车重 / 功率 / 驱动 |
| --- | --- | --- | ---: | --- | --- |
| `apex-gt` | 458 Apex GT | 公路旗舰超跑 | 359,000 | Ferrari 458 项目内置高模 | 1.45 t / 971 hp / AWD |
| `redwood-r5` | Audi 90 quattro GTO | Group B 血统拉力房车 | 199,748 | Tiaan.Pretorius · Sketchfab · CC-BY 4.0 | 1.23 t / 777 hp / AWD |
| `dune-t4` | Ranger Raptor T4 | 巴哈规格越野皮卡 | 983,460 | haraldina · Sketchfab · CC-BY 4.0 | 1.65 t / 948 hp / AWD |
| `neon-rs` | GR Supra 霓虹漂移 | 后驱宽体街道跑车 | 1,443,726 | thelightning · Sketchfab · CC-BY 4.0 | 1.32 t / 1003 hp / RWD |

展示图资产：`public/vehicle-showcase/{apex-gt,redwood-r5,dune-t4,neon-rs}-{card,hero}.png`。生成器为 `.collab/lobby_garage/vehicle_art.html` / `vehicle_art.mjs` / `capture_vehicles.mjs`，使用真实游戏车模加载器与 PBR/后处理光照，不是手绘或外网图片。

## 3. 五张地图（首页展示数据）

| 地图 | 模式 | 长度 | 预计时长 | CP | 地理与特色 |
| --- | --- | ---: | ---: | ---: | --- |
| 天脊大奖赛环线 | 经典环线 | 15.16 km | 约 10 分钟 | 32 | 冰川高原 · 高速走线 |
| 赤杉拉力环线 | 经典环线 | 17.91 km | 约 13 分钟 | 37 | 温带红杉雨林 · 泥泞 S 弯 |
| 落日峡谷冲刺 | 经典环线 | 20.94 km | 约 15 分钟 | 42 | 干旱红岩沙漠 · 峡谷急弯 |
| 无尽地平线 | 无尽模式 | 27.23 km | 约 17 分钟/圈 | 56 | 四象衔接 · 燃油耗尽结算 |
| 霓虹都会环线 | 霓虹竞速 | 19.35 km | 约 12 分钟 | 42 | 雨夜湿路反射 · 立体都会街区 |

## 4. 验证结果

- `npm run build`：通过（Vite 7.3.8）。
- `.collab/lobby_garage/lobby_e2e.mjs`：**15/15 通过，控制台 errors = 0**。覆盖：5 列赛道、4 张真实车图加载、车重/面数/许可/时长、Hero 高差、1440/1280/390 溢出、四车逐台热切换（车库选中态 + `localStorage['apex.vehicle']` + 实景 `__game.vehicleId`）、赤杉赛道选择态、焦点环/Tab/Space、无尽模式 URL 与实机载入、随机发车抽到不同地图和不同座驾并实机载入。
- `node tests/vehicle_catalog.test.mjs`：**26/26 通过**。
- `node tests/high_poly_crowd.test.mjs`：**3/3 通过**。
- 人物渲染实机核验见 `docs/CROWD_VERIFY.md`：Rocketbox 12 变体正常显示，起点 587 活跃实例 / 32 批 / 171.9 万三角面，`errors = []`。

## 5. 集成复测与已知边界

- 大厅交付时的 4 项旧契约测试已由主流程同步：`tests/gameplay_acceptance.test.mjs` 现为 **35/35**，覆盖 5 赛道 / 209 检查点、独立霓虹都会、无尽模式与经典图人群预载边界。
- `src/main.js` 现仅在经典图预载与创建 Rocketbox 人群；无尽与霓虹都会不再触发空人群警告。
- 截图与报告位于 `.collab/lobby_garage/after/`；代表性大厅图已收录到 `docs/screenshots/`：`lobby.png`（1440 顶部）、`lobby-garage.png`（车库）、`lobby-tracks.png`（五赛道）、`lobby-responsive-390.png`（390 移动端单列）。
