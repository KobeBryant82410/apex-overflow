# 工具与数据生成索引

`logs/` 是可丢弃的本地工作区：日志、临时截图、原始下载缓存、旧阶段导出和探针结果都放在那里，不进入 Git。唯一运行时资源库是 `release/godot/assets/`；`engine/ApexOverflow/` 保持纯代码目录，只有运行生成器或从源码导出前，才把 `release/godot/assets/` 临时镜像到 `engine/ApexOverflow/assets/`。多数 Python 生成器当前仍以 `engine/ApexOverflow/assets/models/...` 作为读写路径，完成后必须把结果同步回 `release/godot/assets/`。

架构、数据格式与构建流程见 [docs/TECHNICAL_ARCHITECTURE.md](../docs/TECHNICAL_ARCHITECTURE.md)。

## 香港维多利亚港环线（19.72 km）

当前主赛道由运输署中心线、OpenStreetMap 街区和 Open3Dhk 实景模型生成，主线产物位于 `release/godot/assets/models/hongkong/routes/`。常用工具：

| 文件 | 作用 |
| --- | --- |
| `build_hk_night.py` | 从 `logs/hk-source/raw` 本地原始数据拟合当前约 19.72 km 的环线，写出 `routes/victoria-harbour.path` 与 `routes/night-road.csv` |
| `build_hk_road_paint.py` | 在不移动 HK80 中心线的前提下加宽行车包络，更新 `night-road.csv` 路宽/车道 |
| `build_hk_night_district.py` | 烘焙夜景分区，写出 `routes/night-district.bin` 与缩略图 `routes/night-chart.png` |
| `build_hk_interiors.py` | 烘焙室内/背衬体积与街区补面，更新 `routes/interiors.bin` 等夜景数据 |
| `build_victoria_water.py` | 生成维港海面网格 `routes/harbour.bin` |
| `refit_hk_night.py` | 路线调整后重定位已烘焙的 KHK2 实景数据，不删除三角面 |
| `fetch_hongkong_workshop.py` | 将选定的 Open3Dhk 原始模型与贴图整理为运行时 GLTF，写入 `workshop/` |
| `build_kowloon_mesh.py` | 从 Open3Dhk 原始图元烘焙 `routes/kowloon.bin`，并为缺少原地形的构件补基座 |
| `build_kowloon_frontage.py` | 生成铺装、沿街立面、窗扇、店招、树阵与公共街具锚点等 `routes/*.csv|bin` |
| `audit_kowloon_course.py` | 检查索引、有限坐标、三角面与车行净空 |
| `bake_harbour.gd` | 用 Godot 4.8 执行 `--script tools/bake_harbour.gd -- <香港资源绝对路径>`，烘焙 `routes/night-v1/` 夜景地标场景与纹理 |
| `hongkong-preview.cmd` | 构建 C# 并以展示画质打开香港预览 |

说明：

- `routes/pavement.bin` 分为滨水铺装、街道人行区、公园步道和建筑外开放场地四类；`frontage.csv` 保存贴墙窗扇、店招与公共座椅锚点，`trees.csv` 保存沿街树阵位置，`kowloon.bin` 是实景建筑合批数据，`harbour.bin` 是海面网格。
- 重新烘焙 Open3Dhk 原始数据需要约 2 GB 的本地下载缓存；当前仓库只保留生成结果，原始缓存已从 Git/交付物排除。需要重建时按 `hongkong_tiles.py` → `hongkong_import.py` → `fetch_hongkong_workshop.py` → `build_kowloon_mesh.py` 的顺序恢复。
- `build_hongkong_harbour.py` 是早期从 `routes/01.path` 拼接短环线的辅助脚本，`build_hongkong_sprint.py` 是早期短尖沙咀路线脚本，均不再生成当前 19.72 km 主赛道。
- 香港外墙材质离线烘焙见 `tools/blender/bake_hongkong_facades.py` 与 `art_sources/hongkong_facades/README.md`；运行时 9 套贴图位于 `routes/facades/`。

## 香港工坊与数据准备

- `build_hongkong_workshop.py`、`hongkong_district.py`：生成工坊道路池和主赛道共用的 `workshop/district.bin`。
- `hongkong_route.py`、`hongkong_elevation.py`、`hongkong_profile.py`、`hongkong_harbour.py`、`hongkong_ground.py`、`hongkong_streets.py`、`hongkong_plan.py`：高程、路网与地面数据准备链路。
- `hongkong_tiles.py`、`hongkong_import.py`、`hongkong_audit.py`、`hongkong_candidates.py`、`hongkong_materials.py/.gd`、`hongkong_road_tiles.gd`、`hongkong_preview.gd`、`hongkong_validate.py`：原始数据抓取、材质转换和检查工具。

## 日内瓦、苏黎世与共享资源

- 日内瓦：`build_geneva.py`、`build_geneva_routes.py`、`build_geneva_roofs.py`、`build_geneva_grass.py`、`build_geneva_backdrop.py`，路线输入为 `tools/geneva_circuit.path`。
- 苏黎世：`build_zurich.py`（读取本机 `.tmp-z` 数据解包，脚本首部有格式说明）和 `zurich_water.py`。
- 外墙材质：`build_exterior_wall_materials.py` 将瑞士 8 套 PBR 材质输出到暂存目录 `engine/ApexOverflow/assets/materials/exterior_wall/` 并更新预览图 `docs/screenshots/exterior-wall-library.png`，完成后同步到 `release/godot/assets/materials/exterior_wall/`；香港外墙由 `blender/bake_hongkong_facades.py` 烘焙到 `art_sources/hongkong_facades/`。
- 共享几何：`solidify_rocks.py` 从扫描岩石生成封闭高模岩石资源。
- Windows 交付：`package_native_zip.py` 生成或校验 ZIP64 完整包；`create_desktop_shortcut.ps1` 根据项目当前位置创建桌面/Games 快捷方式。

## 打包与检查

完成 .NET Release 构建和 Godot 导出后，确认 `release/godot/data_ApexOverflowNative_windows_x86_64/ApexOverflowNative.dll`、`Horizons.pck` 与 `release/godot/assets/` 已同步，再在仓库根目录运行：

```powershell
python tools/package_native_zip.py --check-only
python tools/package_native_zip.py
python tools/package_native_zip.py --verify release/Horizons-v1.0-win64.zip
```

打包脚本会校验必需资源，并排除 `.import`、`.lnk`、旧香港顶层图幅、树 LOD 烘焙目录、`impostor.png/json` 和临时文件。只做本机运行验证时直接启动 `release/godot/Horizons.exe` 即可，无需打包。
