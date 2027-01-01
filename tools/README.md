# HORIZONS 工具与数据生成索引

`tools/` 不是游戏运行所需目录，而是开发与重建脚本仓库。目录按编号分门别类，只保留当前仍在使用、可复现现行资源版本的脚本：

| 目录 | 作用 | 日常是否需要 |
| --- | --- | --- |
| `01_delivery/` | Windows ZIP64 打包、桌面快捷方式生成 | 发布时需要 |
| `02_maps/hongkong/` | 香港主赛道、夜景数据、工坊与九龙实景模型的生成/校验 | 重建香港时需要 |
| `02_maps/switzerland/` | 日内瓦与苏黎世城市数据、路网、草地、屋顶和水面的生成 | 重建瑞士地图时需要 |
| `03_materials/` | 统一 PBR 材质库、外墙/屋面 PBR、香港立面/店招/路缘/绿化/大堂材质与贴图生成 | 重做材质时才需要 |
| `04_shared/` | 跨地图共用的几何处理 | 重建岩石资源时需要 |

`logs/` 是可丢弃的本地工作区：原始下载缓存、烘焙中间结果和探针输出都放那里，不进入 Git，也不在交付包内；删除后需要时由脚本重建。`engine/` 保持纯代码目录，只有运行生成器或从源码导出前，才把 `release/godot/assets/` 临时镜像到 `engine/assets/`；生成结果最终必须同步回唯一运行时资源库 `release/godot/assets/`。

## 01_delivery：交付

| 文件 | 作用 |
| --- | --- |
| `package_native_zip.py` | 收集根目录说明、`engine/` 源码/配置、`tools/`、`docs/` 与 `release/godot/`，生成或校验 `release/Horizons-v1.0-win64.zip` |
| `package_source_lite.py` | 生成或校验轻量源码归档 `Horizons-source-lite.zip`：包含源码、工具、文档、离线美术源与 `release/godot/assets/` 运行时资源，不含可执行文件、`.git`、缓存、`logs/` 与 `.tools/` |
| `create_desktop_shortcut.ps1` | 根据项目当前位置创建桌面/Games 快捷方式；由根目录 `创建桌面快捷方式.bat` 调用 |

```powershell
# 只检查导出与资源清单，不写压缩包
python tools/01_delivery/package_native_zip.py --check-only

# 生成完整 ZIP64
python tools/01_delivery/package_native_zip.py

# 校验已有压缩包
python tools/01_delivery/package_native_zip.py --verify release/Horizons-v1.0-win64.zip

# 轻量源码归档：仅检查清单 / 生成 / 校验
python tools/01_delivery/package_source_lite.py --check-only
python tools/01_delivery/package_source_lite.py
python tools/01_delivery/package_source_lite.py --verify Horizons-source-lite.zip
```

## 02_maps/hongkong：香港地图

`_bootstrap.py` 只负责把 `route/`、`workshop/`、`survey/` 加入 Python 模块搜索路径，让跨目录导入可用。三个子目录分工如下。

### route：当前主赛道与夜景数据

| 文件 | 作用 |
| --- | --- |
| `build_hk_night.py` | 从本地原始数据拟合当前约 19.72 km 的维多利亚港环线，写出 `routes/victoria-harbour.path` 与 `routes/night-road.csv` |
| `build_hk_road_paint.py` | 在不移动 HK80 中心线的前提下加宽行车包络，更新 `night-road.csv` |
| `build_hk_night_district.py` | 烘焙夜景分区，写出 `routes/night-district.bin` 与缩略图 `routes/night-chart.png` |
| `build_hk_interiors.py` | 烘焙室内/背衬体积与街区补面，更新 `routes/interiors.bin`、`district-visible.bin` 等 |
| `build_victoria_water.py` | 生成维港海面网格 `routes/harbour.bin` |
| `refit_hk_night.py` | 路线调整后重定位已烘焙的 KHK2 实景数据，不删除三角面 |
| `audit_kowloon_course.py` | 检查索引、有限坐标、三角面与车行净空，写出 `logs/kowloon-audit.json` |
| `bake_harbour.gd` | Godot 4.8 脚本：`--script tools/02_maps/hongkong/route/bake_harbour.gd -- <香港资源绝对路径>`，烘焙 `routes/night-v1/` 夜景地标场景与纹理 |
| `hongkong-preview.cmd` | 从仓库根目录构建 C#，并用展示画质直接启动香港赛道预览 |
| `build_hk_scenic_route.py` | 拼接香港风景路线段、重映射里程并重清理街区碎片；输出到 `--out-routes` 暂存目录，验证后再同步回 `release/godot/assets/models/hongkong/routes/` |

### workshop：香港工坊与九龙实景

| 文件 | 作用 |
| --- | --- |
| `build_hongkong_workshop.py` | 从运输署道路网生成工坊道路池与 `routes/01.path`–`08.path`、`tunnels.csv` |
| `hongkong_district.py` | 从 OpenStreetMap PBF 与 Open3Dhk 数据烘焙 `workshop/district.bin` |
| `fetch_hongkong_workshop.py` | 将选定 Open3Dhk 原始模型与贴图整理为运行时 GLTF，写入 `workshop/` |
| `build_kowloon_mesh.py` | 从 Open3Dhk 图元烘焙主赛道建筑合批 `routes/kowloon.bin`，并为缺少原地形的构件补基座 |
| `build_kowloon_frontage.py` | 生成铺装、沿街立面、窗扇、店招、树阵与公共街具锚点等 `routes/*.csv|bin` |

### survey：原始数据、地形与校验

| 文件 | 作用 |
| --- | --- |
| `hongkong_tiles.py`、`hongkong_import.py` | 下载/解包 Open3Dhk 图幅并导入原始 GEO 数据 |
| `hongkong_candidates.py` | 按到赛道的距离筛选候选建筑 |
| `hongkong_route.py` | 从运输署 CENTERLINE 路网设计路线与检查点 |
| `hongkong_elevation.py`、`hongkong_profile.py` | 采样高程并拟合赛道纵断面 |
| `hongkong_harbour.py`、`hongkong_ground.py`、`hongkong_streets.py` | 生成原始海面、地面与街道数据 |
| `hongkong_plan.py` | 绘制线路、检查点与路网规划图 |
| `hongkong_audit.py`、`hongkong_validate.py` | 数据通道检查与线路/模型覆盖验证 |
| `hongkong_materials.py` / `.gd` | 用 Godot 4.8 将香港 GLTF 烘焙为带 mipmap 的 BC7 场景缓存 |
| `hongkong_road_tiles.gd`、`hongkong_preview.gd` | 路面贴图与预览用 Godot 脚本 |

重建顺序示例：`hongkong_tiles.py` → `hongkong_import.py` → `fetch_hongkong_workshop.py` → `build_kowloon_mesh.py`。原始下载缓存体积较大，当前未保留在仓库；只有真正重新烘焙时才需要恢复。

## 02_maps/switzerland：日内瓦与苏黎世

| 文件 | 作用 |
| --- | --- |
| `build_geneva.py` | 从固定版本 slop-geneva 数据构建日内瓦程序化街区和二进制数据 |
| `build_geneva_routes.py` | 生成日内瓦工坊道路池 `routes/01.path`–`08.path` |
| `build_geneva_roofs.py` | 拟合 swissBUILDINGS3D 屋顶 |
| `build_geneva_grass.py` | 从公园与街道数据烘焙草地/草簇分布 |
| `build_geneva_backdrop.py` | 写入 swissALTIRegio 背景地形网格 |
| `geneva_circuit.path` | 日内瓦固定主路线输入 |
| `build_zurich.py` | 从本机 `.tmp-z` 数据解包生成苏黎世双河环线数据 |
| `build_lausanne.py` | 生成洛桑乌希湖岸环线、街区与草地数据 |
| `repair_swiss_roofs.py` | 修复日内瓦屋顶引用并烘焙洛桑坡屋顶（传 `--apply` 安装） |
| `zurich_water.py` | 将水位网格裁剪到测绘岸线，保留岛屿为干地 |

脚本要求与示例命令写在各文件头部；两个城市共用同一套 `build_geneva*` 模块。

## 03_materials：外墙材质

| 文件 | 作用 |
| --- | --- |
| `exterior_wall/build_exterior_wall_materials.py` | 用 Blender 程序化生成瑞士 8 套 PBR 材质（albedo/normal/ORM）到唯一运行时库 `release/godot/assets/materials/exterior_wall/`；源 `.blend` 存至 `art_sources/exterior_wall/exterior_wall_library.blend`，预览在 `art_sources/exterior_wall/previews/` |
| `hongkong_facades/bake_hongkong_facades.py` | 从香港扫描外墙照片裁切并烘焙 9 套、27 张 1024 贴图到 `art_sources/hongkong_facades/`；运行时副本位于 `release/godot/assets/models/hongkong/routes/facades/` |
| `library/ambientcg_catalog.py` | 17 套精选 ambientCG CC0 资产目录（key、asset ID、分类、物理尺寸米、法线/涂层/位移参数，4 个新立面与 3 个屋面映射） |
| `library/fetch_ambientcg_materials.py` | 下载/缓存 1K-JPG ZIP 并提取 albedo/normal/roughness/AO/height/metallic 到 `art_sources/material_library/textures/`，写 SHA-256 台账 `sources.json`；复用缓存时也会同步物理尺寸参数 |
| `library/export_godot_materials.py` | 导出运行时 `pbr_library/`（17 套 albedo/normal/ORM JPG + `catalog.json`）、12 层外墙 `exterior_wall/`（version 4，含 4 套 CC0 新立面）与 3 层屋面 `roof/` |
| `library/build_material_library.py` | 汇总 38 个材质（17 CC0 + 8 瑞士程序化 + 4 自建玻璃/车漆/发光 + 9 香港立面）生成 Asset Browser 总库 `HorizonsMaterialLibrary.blend`、`blender_assets.cats.txt`、`library_manifest.json`、5 张分类预览板与总览图；运行需 `PYTHONPATH` 指向 `.tools/bpy` |
| `library/apply_horizons_material.py` |
| `hongkong_signs/generate_sign_atlas.py` | 生成香港立面/侧招店招图集到运行时资源库 `routes/signs/` |
| `hongkong_curbside/generate_streetscape_textures.py` | 生成店招门面、卷帘门与路缘街具贴图到 `routes/streetscape/` |
| `hongkong_curbside/generate_curbside_data.py` | 避让既有街具与地标生成 `curbside-shops.csv` 与 `curbside-props.csv` |
| `hongkong_landscape/make_textures.py`、`build_landscape.py` | 生成空地覆层贴图与绿化/空地构件数据（输出至 `routes/landscape/` 与 `routes/`） |
| `hongkong_office_lobby/` | 底商大堂贴图、视线遮挡分析与大堂数据生成（`generate_lobby_textures.py`、`generate_office_lobbies.py` 等） | Blender 接入辅助：按 `hx_key`/`HX_` 名称/标题从总库追加材质，可一键生成按物理尺寸归一的世界空间盒式 UV 并赋给指定/选中物体（`--list` 查看全部 key） |

上述香港离线生成器共用的几何参考缓存（`district_geom.pkl`、`kowloon_hulls.pkl`、`landmark_exact_footprints.pkl`、`landmark_runtime_truth.csv`）统一放在 `art_sources/hongkong_reference/` 并纳入 Git，不再依赖可丢弃的 `logs/`。中间输出、预览截图与统计摘要仍写入 `logs/` 下的工作目录。

统一材质库复现顺序与 Blender Asset Browser 接入步骤详见 [`art_sources/material_library/README.md`](../art_sources/material_library/README.md)。

## 04_shared

- `04_shared/solidify_rocks.py`：将 Poly Haven 开放摄影测量岩石壳体封口为可封闭渲染的高模岩石 GLTF。
