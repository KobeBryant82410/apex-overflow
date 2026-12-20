# APEX OVERFLOW 文档索引

文档按“当前交付 → 设计/工程/调研 → 审计与证据”组织。当前版本的唯一权威实现说明是 [TECHNICAL_ARCHITECTURE.md](TECHNICAL_ARCHITECTURE.md)，验收数据见 [ACCEPTANCE.md](ACCEPTANCE.md)。

> 历史说明：`design/`、`engineering/`、`research/`、`audits/` 中保留了多轮迭代文档，部分内容记录了早期 Three.js / WebView2 工作流，文中出现的 `src/`、`public/`、`.collab/`、`native-engine/` 等路径属于当时记录，相关旧文件已从当前工作树清理。当前可执行结构以 `engine/ApexOverflow/` 为准。

## 当前交付

| 文档 | 内容 |
| --- | --- |
| [TECHNICAL_ARCHITECTURE.md](TECHNICAL_ARCHITECTURE.md) | 完整技术架构、运行时数据流、云湾都会性能修复、烘焙/构建/验证流程 |
| [ACCEPTANCE.md](ACCEPTANCE.md) | v21 性能修复验收 + v20 全流程/音频/城市/工坊验收 |
| [../README.md](../README.md) | 项目总览、操作、实拍与运行入口 |
| [../PACKAGE-INFO.md](../PACKAGE-INFO.md) | Windows 完整包说明与目录清单 |
| [../THIRD_PARTY_NOTICES.md](../THIRD_PARTY_NOTICES.md) | 第三方模型、字体、天空、DEM、音频许可与归属 |

## 设计（`design/`）

| 文档 | 主题 |
| --- | --- |
| [ART_DIRECTION.md](design/ART_DIRECTION.md) | 顶级赛车游戏车辆建模标准与执行清单 |
| [BIOME_DIFFERENTIATION.md](design/BIOME_DIFFERENTIATION.md) | 群系地理差异化与地标层 |
| [CAR_DIRECTOR.md](design/CAR_DIRECTOR.md) | 车辆造型验收标准 |
| [CLOUD_A.md](design/CLOUD_A.md) / [CLOUD_B.md](design/CLOUD_B.md) / [CLOUD_C.md](design/CLOUD_C.md) | 天空/云方案 A/B/C 调研与对比 |
| [CROWD_SOTA.md](design/CROWD_SOTA.md) | 人群渲染方案对比 |
| [ENV_HARMONY.md](design/ENV_HARMONY.md) | 环境色彩、曝光与氛围和谐 |
| [GAUGE_TEXTURE.md](design/GAUGE_TEXTURE.md) | 仪表盘材质与可读性 |
| [HUD_DESIGN.md](design/HUD_DESIGN.md) / [HUD_MOTION.md](design/HUD_MOTION.md) | HUD 布局与动效设计 |
| [LOBBY_GARAGE.md](design/LOBBY_GARAGE.md) | 首页展厅与车库设计记录 |
| [PAINT_IBL.md](design/PAINT_IBL.md) | 车漆 IBL 与反射 |
| [SCENE_INTEGRATION.md](design/SCENE_INTEGRATION.md) | 车辆—赛道—环境—天空整体化 |
| [TRACK_DESIGN.md](design/TRACK_DESIGN.md) | 长程复杂赛道设计规格 |
| [VEHICLE_FORM.md](design/VEHICLE_FORM.md) | 车辆造型比例与重建规范 |
| [WHEEL_SOTA.md](design/WHEEL_SOTA.md) | 车轮与转向几何调研 |

## 工程（`engineering/`）

| 文档 | 主题 |
| --- | --- |
| [PHYSICS_METHOD.md](engineering/PHYSICS_METHOD.md) | 车辆物理方法与实现对照 |
| [PHYSICS_REALISM.md](engineering/PHYSICS_REALISM.md) | 车辆物理真实性调研 |
| [PROMPT_ENGINEERING.md](engineering/PROMPT_ENGINEERING.md) | 口述式软件工程方法记录 |
| [ROAD_SURFACES.md](engineering/ROAD_SURFACES.md) | 沥青/砂石/泥地三材质公路系统 |
| [TECH_STACK.md](engineering/TECH_STACK.md) | 历史桌面宿主与高级技术栈记录 |

## 开源调研（`research/`）

| 文档 | 主题 |
| --- | --- |
| [GITHUB_BIOME_RESEARCH.md](research/GITHUB_BIOME_RESEARCH.md) | GitHub 生态景观与地貌渲染 |
| [GITHUB_RENDERING_RESEARCH.md](research/GITHUB_RENDERING_RESEARCH.md) | 成熟渲染技术调研 |
| [GITHUB_TRANSITION_RESEARCH.md](research/GITHUB_TRANSITION_RESEARCH.md) | 非淡出环境转场 |
| [GITHUB_VEHICLE_RESEARCH.md](research/GITHUB_VEHICLE_RESEARCH.md) | 开源载具与车体建模工作流 |
| [OFFICIAL_RENDER_REFERENCE.md](research/OFFICIAL_RENDER_REFERENCE.md) | 官方渲染方案查证 |
| [OPEN_SOURCE_METHODS.md](research/OPEN_SOURCE_METHODS.md) | 开源赛车游戏方法映射 |
| [SOTA_RENDERING.md](research/SOTA_RENDERING.md) | SOTA 渲染技术调研 |

## 审计（`audits/`）

| 文档 | 主题 |
| --- | --- |
| [OSS_AUDIT.md](audits/OSS_AUDIT.md) | 开源代码与素材合规审计 |
| [PHYSICS_AUDIT.md](audits/PHYSICS_AUDIT.md) | 四载具与无尽路况物理审计 |
| [GAMEPLAY_AUDIT.md](audits/GAMEPLAY_AUDIT.md) | 大厅到结算全流程玩法审计 |
| [RENDER_AUDIT.md](audits/RENDER_AUDIT.md) | 渲染画质攻坚清单 |
| [RENDER_QUALITY_AUDIT.md](audits/RENDER_QUALITY_AUDIT.md) | 渲染质感专项审计 |
| [ELEMENT_PLACEMENT_AUDIT.md](audits/ELEMENT_PLACEMENT_AUDIT.md) | 景物落点与净空审计 |
| [CROWD_VERIFY.md](audits/CROWD_VERIFY.md) | Rocketbox 人群渲染核验 |
| [reviews/](audits/reviews/) | 18 份只读专项审查：音频、刹车、镜头、代码、文档、燃油、特效、HUD、飞坡、泥地、性能、计分、天空、转向、赛道、特技、UX、水面 |

## 证据与实拍

| 路径 | 内容 |
| --- | --- |
| [evidence/v21/](evidence/v21/) | 迁移后构建、v21 导出、导出版自检、云湾都会静止与自动行驶性能日志 |
| [evidence/v20/](evidence/v20/) | v20 构建/导出/自检/飞坡/端到端 QA/退出/冷启动回读日志、音频指标与 9 图多机位巡检日志 |
| [screenshots/ui-v20/](screenshots/ui-v20/) | 14 张最终导出版实拍：首页、工坊、设置、暂停、结算、存档回读、官图与工坊城市 |
| [screenshots/city-v21/](screenshots/city-v21/) | 2 张性能修复后的云湾都会 1600×900 实拍（起始与自动行驶） |

