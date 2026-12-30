# 工具与数据烘焙索引

`logs/` 是可丢弃的本地工作区：运行日志、临时截图、下载缓存、旧阶段导出和探针结果都放在那里，不进入 Git。当前仅保留香港地图的小型台账、原始数据缓存和本机补装的 Python 依赖；需要时，下面的预览脚本和烘焙脚本会自动重建其余子目录。正式运行文件统一放在 `release/godot/assets/`；`engine/` 保持纯代码目录，从源码重建前再按根目录 README 临时复制资源。

## 香港维多利亚港环线

当前主线是 10.00 km 的维多利亚港环线。日常重建、审计与预览使用以下工具：

| 文件 | 作用 |
| --- | --- |
| `build_hongkong_harbour.py` | 从道路中心线拟合 10.00 km 环线并写出 `routes/victoria-harbour.path` |
| `build_victoria_water.py` | 生成维多利亚港高模海面 `routes/harbour.bin` |
| `fetch_hongkong_workshop.py` | 将选定的 Open3Dhk 原始模型与贴图整理为运行时 GLTF |
| `build_kowloon_mesh.py` | 从 Open3Dhk 原始图元烘焙 KHK2 实景建筑合批，并为缺少原地形的构件补基座 |
| `build_kowloon_frontage.py` | 生成铺装、沿街立面、窗扇、店招与公共街具锚点 |
| `audit_kowloon_course.py` | 检查索引、有限坐标、三角面与车行净空 |
| `hongkong-preview.cmd` | 构建 C# 并以展示画质直接打开香港预览 |

`routes/pavement.bin` 分为滨水铺装、街道人行区、公园步道和建筑外开放场地四类。`frontage.csv` 保存贴墙窗扇、店招与公共座椅锚点，`trees.csv` 保存沿街树阵位置，`kowloon.bin` 是实景建筑合批数据，`harbour.bin` 是海面网格，`kowloon.png` 是世界地图缩略图。修改生成器后，将结果同步到唯一运行时资源库 `release/godot/assets/models/hongkong/routes/`；如需从源码启动 Godot 工程，再把整个 `assets/` 临时复制到 `engine/ApexOverflow/assets/`。

重新烘焙 Open3Dhk 数据时还需要原始下载缓存 `logs/hk-frontage/`；它体积约 2 GB，已完成烘焙后被清理。再次生成可按 `hongkong_tiles.py` → `hongkong_import.py` → `fetch_hongkong_workshop.py` → `build_kowloon_mesh.py` 的顺序恢复。

## 香港工坊与数据准备

- `build_hongkong_workshop.py`、`hongkong_district.py` 负责工坊道路池和主赛道共用的 `workshop/district.bin`。
- `hongkong_route.py`、`hongkong_elevation.py`、`hongkong_profile.py`、`hongkong_harbour.py`、`hongkong_ground.py`、`hongkong_streets.py`、`hongkong_plan.py` 属于高程、路网与地面数据准备链路。
- `hongkong_tiles.py`、`hongkong_import.py`、`hongkong_audit.py`、`hongkong_candidates.py`、`hongkong_materials.py/.gd`、`hongkong_road_tiles.gd`、`hongkong_preview.gd`、`hongkong_validate.py` 是原始数据抓取、材质转换和检查工具。
- `build_hongkong_sprint.py` 保留的是早期短尖沙咀路线生成方式，不再对应 10.00 km 主赛道。

## 日内瓦与共享工具

- 日内瓦：`build_geneva.py`、`build_geneva_routes.py`、`build_geneva_roofs.py`、`build_geneva_grass.py`、`build_geneva_backdrop.py`，以及固定路线输入 `geneva_circuit.path`。
- 共享几何：`solidify_rocks.py` 从扫描岩石生成封闭高模岩石资源。
- Windows 交付：`package_native_zip.py` 生成或校验 ZIP64 完整包；`create_desktop_shortcut.ps1` 根据项目当前位置创建桌面与 Games 快捷方式。

## 打包与检查

完成 .NET Release 构建和 Godot 导出后，同步最新的 `ApexOverflowNative.dll`、调试符号与路线文件，再运行：

```powershell
python tools/package_native_zip.py --check-only
python tools/package_native_zip.py
```

打包脚本会校验必需资源并排除旧香港图幅、低模替身、导入缓存与临时文件。
