# 文档与截图索引

这里只放需要长期保留的架构、协作和验收资料。临时运行日志、调试截图与草稿不纳入项目目录，统一写入运行时自动创建的 `logs/`，可随时删除。

| 路径 | 用途 |
| --- | --- |
| [苏黎世双河环线](ZURICH.md) | 独立数据、烘焙与验收 |
| [日内瓦地图构建 SOP](GENEVA_MAP_SOP.md) | 数据准备、离线构建、场景接入、验收和新城市复用 |
| [香港维港夜赛 SOP](HONG_KONG_MAP_SOP.md) | 19.72 km 选线、路宽依据、海底隧道、夜景材质与整圈验收。保留 logs/hk-night 与 logs/hk-source/raw 的小型 JSON/CSV 台账及基础高程/OSM 原料（大体积快照与分幅缓存已轻量化清理） |
| [瑞士外墙 PBR 材质库](EXTERIOR_WALL_MATERIAL.md) | Blender 烘焙的 8 套写实外墙材质、日内瓦/苏黎世映射与性能预算 |
| `TECHNICAL_ARCHITECTURE.md` | 当前运行时、渲染、物理、音频与打包架构 |
| `COLLABORATION.md` | 分支、提交与协作约定 |
| `archive/AUDIT-2026-12-26.md` | 早期阶段审计存档，不代表当前版本状态 |
| `screenshots/` | README 与验收说明引用的少量代表性截图 |

当前目录已经清理过测试草稿、旧阶段构建、下载缓存和旧打包临时文件。需要重新烘焙数据时，按 `tools/README.md` 重新生成缓存。
