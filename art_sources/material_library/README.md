# HORIZONS 统一材质库（Blender + Godot）

本目录是 HORIZONS 的离线主材质库，共 **38 个材质资产**，面向 Blender 4.2+ 与 Asset Browser 设计，同时导出标准化的 Godot PBR 贴图与一行式 C# 加载器。

![材质库总览](previews/material_library_overview.jpg)

## 1. 内容概览与许可边界

| 来源组 | 数量 | 许可 | 说明 |
| --- | ---: | --- | --- |
| ambientCG 扫描 PBR | 17 | **CC0-1.0**（可商用、无需署名） | 1K JPG Albedo / OpenGL Normal / Roughness / AO / Height（部分含 Metallic），来源台账 `sources.json` |
| 瑞士程序化外墙 | 8 | Horizons project original | Blender 节点程序化灰泥/石灰石/砖/混凝土，已修复 Base Color、Roughness、Normal 与 Principled BSDF 链接 |
| 自建玻璃/车漆/霓虹 | 4 | Horizons project original | 低铁清玻、磨砂玻璃、钴蓝金属清漆车漆、青色霓虹发光体 |
| 香港立面扫描 | 9 | **Open3Dhk / DATA.GOV.HK 条款（非 CC0）** | 源自地政总署实景材质，保留港府版权与 DATA.GOV.HK 署名要求，见根目录 `THIRD_PARTY_NOTICES.md` |

> **许可注意**：17 套 CC0 与 12 套原创材质可以自由导出到任意工程；9 套 `HX_HK_*` 材质再分发时必须保留香港特区政府版权声明和 [DATA.GOV.HK 条款](https://data.gov.hk/en/terms-and-conditions)，不要当作 CC0 使用。

## 2. 目录结构

- `HorizonsMaterialLibrary.blend` — 可直接打开的 38 材质资产库；内含按类别分 Collection 的样品展示场景（打开即可渲染），所有材质均已 `asset_mark()` 并归入 11 个 Asset Catalog。
- `blender_assets.cats.txt` — Asset Browser 目录定义（必须与 `.blend` 位于同一文件夹，固定 UUID）。
- `library_manifest.json` — 材质名、`hx_key`、物理尺寸 `tile_size_m`、分类、许可、catalog UUID 与预览图哈希清单。
- `sources.json` — 17 套 ambientCG 材质的下载 URL、asset ID、物理尺寸、每张贴图 SHA-256 与像素尺寸台账。
- `textures/<key>/` — 17 套 CC0 原始下载贴图（sRGB albedo、Non-Color normal/roughness/AO/height/metallic）。
- `previews/` — 5 张分类预览板与拼图 `material_library_overview.jpg`。

## 3. Blender 接入方式

### 方式 A：Asset Browser（推荐长期使用）

1. 打开 Blender → `Edit > Preferences > File Paths > Asset Libraries`。
2. 点 `+` 新增资产库：名称填 `Horizons Materials`，路径选择本目录 `art_sources/material_library`（不要只选 `.blend` 文件，要选所在文件夹）。
3. 保存偏好后打开任意工程的 **Asset Browser**，左上角切到 `Horizons Materials`，即可看到 `Masonry`、`Plaster & Concrete`、`Ceramic`、`Metal`、`Wood`、`Roofing`、`Paving`、`Glass`、`Automotive Coatings`、`Emissive`、`Hong Kong Facades` 共 11 个分类目录。
4. 将材质缩略图拖到物体上即可；首次追加（Append）后材质名保持 `HX_` 前缀。

### 方式 B：File > Append 或直接打开

`File > Append > Material` 打开 `HorizonsMaterialLibrary.blend`，选择 `HX_` 前缀材质追加。直接打开 `.blend` 可查看全部样品的 Cycles 展示场景。

### 方式 C：脚本一键追加 + 按物理尺寸生成 UV

脚本：`tools/03_materials/library/apply_horizons_material.py`

在 Blender 内运行：
```powershell
blender --background my_scene.blend --python tools/03_materials/library/apply_horizons_material.py -- `
  --material painted_white_brick --objects Wall_01 Wall_02 --uv-mode box
```

参数说明：
- `--material` 支持三种写法：`hx_key`（如 `painted_white_brick`）、Blender 材质名（`HX_PaintedWhiteBrick`）或英文标题（`Painted White Brick`）。
- `--objects` 指定物体名；不传则作用于当前选中的网格物体。
- `--uv-mode`：
  - `auto`（默认）：仅当物体没有 UV 时，按材质真实物理尺寸生成世界空间盒式 UV；
  - `box`：强制重投影为世界空间米制 UV（跨物体拼贴不拉伸，适合建筑体块）；
  - `keep`：只换材质、完全保留原 UV。
- `--list`：打印全部 38 组 `hx_key` 与材质名对照。

在 Blender Python 控制台/插件里调用：
```python
from apply_horizons_material import load_library_material, apply_material_to_objects
mat = load_library_material("painted_white_brick")
apply_material_to_objects(mat, bpy.context.selected_objects, uv_mode="box")
```

## 4. UV 与节点约定

- **物理尺寸**：所有贴图类材质 `UV 0..1` 恰好覆盖一块物理砖/板，尺寸记在材质自定义属性 `tile_size_x_m` 和 `tile_size_y_m`（米）。例如浅灰混凝土 `smooth_pale_concrete` 为 `1.10 × 0.55 m`（非正方形贴图 1024×512），波纹钢 `dark_corrugated_steel` 为 `2.00 × 1.00 m`。
- **瑞士程序化材质**：UV `0..1` 对应 `tile_size_m`（同时记录于 `tile_size_m` 与 `tile_size_x_m/y_m` 自定义属性），为纯程序化节点，可直接改 Principled BSDF 或底层 Noise/Brick 节点。

### CC0 材质的可调节点（命名固定，方便脚本查找）

| 节点名 | 类型 | 作用 |
| --- | --- | --- |
| `HX_UV_Repeat` | Mapping | 改 `Scale` 调整重复次数（保持 1.0 即为真实物理尺寸） |
| `HX_Tint` | MixRGB (Multiply) | 改第 2 个颜色输入给砖/木材整体偏色（白=原色） |
| `HX_RoughnessScale` | Math (Multiply) | 缩放粗糙度；雨天可调低到 0.55 模拟湿表面 |
| `HX_NormalStrength` | Normal Map | `Strength` 调整凹凸强度 |
| `HX_AO_Strength` | MixRGB | 系数 `Fac` 控制 AO 积灰暗部混入比例（默认 0.6） |
| `HX_DisplacementScale` | Displacement | `Scale` 为物理位移高度（米），材质已启用 `BOTH` 位移模式；渲染需配合足够细分 |

自建材质提示：清玻/磨砂玻璃在 Cycles 中效果最佳（Transmission Weight 接近 1，建议给玻璃实体厚度）；车漆调 `Coat Weight` 与 `Metallic`；霓虹发光强度改 Value 节点 `HX_EmissionStrength`。

## 5. 材质索引（38 项）

### 5.1 CC0 扫描材质（17 项，ambientCG）

| hx_key | Blender 材质名 | 名称 | 物理尺寸 (m) | ambientCG 来源 |
| --- | --- | --- | --- | --- |
| `painted_white_brick` | `HX_PaintedWhiteBrick` | Painted White Brick | 1.05 × 1.05 | Bricks060 ([链接](https://ambientcg.com/a/Bricks060)) |
| `buff_yellow_brick` | `HX_BuffYellowBrick` | Buff Yellow Brick | 1.30 × 1.30 | Bricks053 ([链接](https://ambientcg.com/a/Bricks053)) |
| `grey_clinker_brick` | `HX_GreyClinkerBrick` | Grey Clinker Brick | 1.05 × 1.05 | Bricks061 ([链接](https://ambientcg.com/a/Bricks061)) |
| `peeling_limewash` | `HX_PeelingHistoricPlaster` | Peeling Historic Plaster | 2.40 × 2.40 | PaintedPlaster016 ([链接](https://ambientcg.com/a/PaintedPlaster016)) |
| `smooth_pale_concrete` | `HX_SmoothPaleConcrete` | Smooth Pale Concrete | 1.10 × 0.55 | Concrete034 ([链接](https://ambientcg.com/a/Concrete034)) |
| `aged_square_ceramic` | `HX_AgedSquareCeramicTile` | Aged Square Ceramic Tile | 2.00 × 2.00 | Tiles141 ([链接](https://ambientcg.com/a/Tiles141)) |
| `glossy_cream_tile` | `HX_GlossyCreamGlazedTile` | Glossy Cream Glazed Tile | 1.50 × 1.50 | Tiles010 ([链接](https://ambientcg.com/a/Tiles010)) |
| `dark_corrugated_steel` | `HX_DarkCorrugatedSteel` | Dark Corrugated Steel | 2.00 × 1.00 | CorrugatedSteel009 ([链接](https://ambientcg.com/a/CorrugatedSteel009)) |
| `satin_brushed_metal` | `HX_SatinBrushedAluminium` | Satin Brushed Aluminium | 1.00 × 1.00 | Metal032 ([链接](https://ambientcg.com/a/Metal032)) |
| `aged_blackened_metal` | `HX_AgedBlackenedSteel` | Aged Blackened Steel | 1.00 × 1.00 | Metal063 ([链接](https://ambientcg.com/a/Metal063)) |
| `natural_oak_grain` | `HX_NaturalOakGrain` | Natural Oak Grain | 0.80 × 0.80 | Wood049 ([链接](https://ambientcg.com/a/Wood049)) |
| `weathered_wood_planks` | `HX_WeatheredTimberPlanks` | Weathered Timber Planks | 1.80 × 1.80 | Planks037A ([链接](https://ambientcg.com/a/Planks037A)) |
| `dark_clay_roof_tiles` | `HX_DarkClayRoofTiles` | Dark Clay Roof Tiles | 2.90 × 2.90 | RoofingTiles013A ([链接](https://ambientcg.com/a/RoofingTiles013A)) |
| `terracotta_clay_roof` | `HX_TerracottaClayRoof` | Terracotta Clay Roof | 2.90 × 2.90 | RoofingTiles011A ([链接](https://ambientcg.com/a/RoofingTiles011A)) |
| `alpine_slate_roof` | `HX_AlpineSlateRoof` | Alpine Slate Roof | 2.20 × 2.20 | RoofingTiles003 ([链接](https://ambientcg.com/a/RoofingTiles003)) |
| `modern_granite_paving` | `HX_ModernGranitePaving` | Modern Granite Paving | 2.40 × 2.40 | PavingStones136 ([链接](https://ambientcg.com/a/PavingStones136)) |
| `historic_fan_cobble` | `HX_HistoricFanCobblestone` | Historic Fan Cobblestone | 5.40 × 5.40 | PavingStones151 ([链接](https://ambientcg.com/a/PavingStones151)) |

### 5.2 瑞士程序化外墙（8 项，原创）

| hx_key | Blender 材质名 | 名称 | 物理尺寸 (m) | 备注 |
| --- | --- | --- | --- | --- |
| `swiss_plaster` | `HX_OldLimePlaster` | Old lime plaster | 3.20 × 3.20 | — |
| `swiss_stucco` | `HX_MineralStucco` | Mineral stucco | 2.80 × 2.80 | — |
| `swiss_limestone` | `HX_LimestoneAshlar` | Limestone ashlar | 2.40 × 2.40 | — |
| `swiss_rusticated` | `HX_RusticatedStone` | Rusticated stone | 3.20 × 3.20 | — |
| `swiss_brick` | `HX_ClinkerBrick` | Clinker brick | 2.40 × 2.40 | — |
| `swiss_concrete` | `HX_FairFacedConcrete` | Fair-faced concrete | 3.60 × 3.60 | — |
| `swiss_board_concrete` | `HX_BoardMarkedConcrete` | Board-marked concrete | 3.60 × 3.60 | — |
| `swiss_rubble` | `HX_RubbleStone` | Rubble stone | 2.80 × 2.80 | — |

### 5.3 自建玻璃、车漆与霓虹（4 项，原创）

| hx_key | Blender 材质名 | 名称 | 物理尺寸 (m) | 来源 |
| --- | --- | --- | --- | --- |
| `clear_architectural_glass` | `HX_ClearArchitecturalGlass` | Clear Architectural Glass | 1.00 × 1.00 | 自建 Blender 节点 |
| `frosted_glass` | `HX_FrostedGlass` | Frosted Glass | 1.00 × 1.00 | 自建 Blender 节点 |
| `cobalt_metallic_paint` | `HX_CobaltMetallicPaint` | Cobalt Metallic Car Paint | 1.00 × 1.00 | 自建 Blender 节点 |
| `cyan_neon_emitter` | `HX_CyanNeonEmitter` | Cyan Neon Emitter | 1.00 × 1.00 | 自建 Blender 节点 |

### 5.4 香港扫描立面（9 项，Open3Dhk 条款，非 CC0）

| hx_key | Blender 材质名 | 名称 | 参考平铺尺寸 (m) | 许可 |
| --- | --- | --- | --- | --- |
| `hk_warm_render` | `HX_HK_WarmRender` | Warm Render | 1.00 × 1.00 | Open3Dhk / DATA.GOV.HK（非 CC0） |
| `hk_cream_mosaic` | `HX_HK_CreamMosaic` | Cream Mosaic | 1.00 × 1.00 | Open3Dhk / DATA.GOV.HK（非 CC0） |
| `hk_taupe_mosaic` | `HX_HK_TaupeMosaic` | Taupe Mosaic | 1.00 × 1.00 | Open3Dhk / DATA.GOV.HK（非 CC0） |
| `hk_charcoal_strip_tile` | `HX_HK_CharcoalStripTile` | Charcoal Strip Tile | 1.00 × 1.00 | Open3Dhk / DATA.GOV.HK（非 CC0） |
| `hk_ivory_stone_panel` | `HX_HK_IvoryStonePanel` | Ivory Stone Panel | 1.00 × 1.00 | Open3Dhk / DATA.GOV.HK（非 CC0） |
| `hk_granite_panel` | `HX_HK_GranitePanel` | Granite Panel | 1.00 × 1.00 | Open3Dhk / DATA.GOV.HK（非 CC0） |
| `hk_terracotta_mosaic` | `HX_HK_TerracottaMosaic` | Terracotta Mosaic | 1.00 × 1.00 | Open3Dhk / DATA.GOV.HK（非 CC0） |
| `hk_ochre_masonry` | `HX_HK_OchreMasonry` | Ochre Masonry | 1.00 × 1.00 | Open3Dhk / DATA.GOV.HK（非 CC0） |
| `hk_red_brick` | `HX_HK_RedBrick` | Red Brick | 1.00 × 1.00 | Open3Dhk / DATA.GOV.HK（非 CC0） |

## 6. Godot 运行时接入

所有运行时贴图都在 `release/godot/assets/materials/`，不依赖 Godot 编辑器导入缓存，直接由 `RuntimeAssets` / `FileAccess` 读取：

### 6.1 通用 PBR 材质库 `pbr_library/` + `PbrMaterialLibrary.cs`（17 套全可用）

- 每套目录 `pbr_library/<key>/` 含 `<key>_albedo.jpg`（sRGB）、`<key>_normal.jpg`（OpenGL +Y 切线法线）、`<key>_orm.jpg`（R=AO、G=Roughness、B=Metallic，线性 Non-Color），全部为 JPG，加载时生成 mipmap。
- `pbr_library/catalog.json` 含 17 条的 `tile_size`（`[x, y]` 米）、`normal_strength`、`mean_linear`、`mean_roughness`、`mean_metallic`、`maps` 相对路径和来源/许可。

在 C# 中调用（`engine/scripts/PbrMaterialLibrary.cs`）：
```csharp
// 模型已有 UV（UV 0..1 = 一块砖）：直接创建
var mat = PbrMaterialLibrary.Create("buff_yellow_brick");

// UV 以米为单位（1 UV 单位 = 1 米）：自动按物理尺寸缩放
var metricMat = PbrMaterialLibrary.CreateMetric("historic_fan_cobble");

// 完全没有 UV 的建筑体块：世界空间三面投影，按真实米制平铺
var worldMat = PbrMaterialLibrary.CreateWorld("modern_granite_paving");

// 雨天湿润（降低粗糙度、略压暗明度、提高高光）
PbrMaterialLibrary.SetWetness(worldMat, 0.6f);

// 枚举全部可用材质
foreach (var e in PbrMaterialLibrary.Entries)
    GD.Print($"{e.Key}: {e.TileSize} m, {e.License}");
```

`Create` / `CreateWorld` 的可选参数 `tint`、`wetness` 可在创建时一并指定；key 拼错或贴图缺失时返回 `null` 并打印警告，方便调用方回退。

### 6.2 沿街立面数组 `exterior_wall/`（12 层）

`ExteriorWallMaterial.cs` 加载 3 张 `Texture2DArray`（albedo/normal/ORM）：
- Layer `0..7`：8 套瑞士程序化烘焙材质（1024×1024）；
- Layer `8` `white_brick`（1.05×1.05 m）、Layer `9` `buff_brick`（1.30×1.30 m）、Layer `10` `pale_concrete`（1.10×0.55 m，非方形 UV）、Layer `11` `cream_tile`（1.50×1.50 m，釉砖低粗糙度）。
- `exterior_wall_manifest.json` 版本 4，`tile_size_xy` 记录二维物理平铺尺寸；立面着色器加入低频宏观明暗/粗糙度扰动以减弱大面积重复感。

### 6.3 斜屋面 PBR `roof/`（3 层）

`GenevaRoofMaterial.cs` 由 `GenevaRoofs.Commit()` 直接挂载（缺贴图自动回退原程序化瓦片）：
- `0` 暖陶土 `terracotta_clay_roof`（2.9×2.9 m）
- `1` 深陶土 `dark_clay_roof_tiles`（2.9×2.9 m）
- `2` 灰板岩 `alpine_slate_roof`（2.2×2.2 m）

> 发布提示：C# 源码改动（含新增的 4 个立面层、3 个屋面层和 `PbrMaterialLibrary.cs`）已通过 `dotnet build` 编译验证（0 警告 0 错误）；要生效到 `release/godot/Horizons.exe`，按正常发布流程重新构建并替换 `data_ApexOverflowNative_windows_x86_64/ApexOverflowNative.dll`（外部 `assets/materials/` 贴图已就位，经 `RuntimeAssets.Resolve` 直接读取，无需重打 PCK）。

## 7. 离线重建与复现顺序

环境：Python 3.11+（`PIL`、`numpy`）与 Blender 4.2 `bpy` 模块（仓库内位于 `.tools/bpy`）。

```powershell
# 1. 下载/复用 CC0 1K 贴图并同步物理尺寸台账（首次需联网，缓存目录 logs/material-library-cache）
python -X utf8 tools/03_materials/library/fetch_ambientcg_materials.py

# 2. 重烘瑞士 8 套程序化外墙（输出到 release/godot/assets/materials/exterior_wall/）
$env:PYTHONPATH = 'D:\Horizons\.tools\bpy'
python -X utf8 tools/03_materials/exterior_wall/build_exterior_wall_materials.py

# 3. 导出 pbr_library、12 层外墙与 3 层屋面运行时贴图及 manifest
python -X utf8 tools/03_materials/library/export_godot_materials.py

# 4. 生成 38 材质 Asset Browser 总库 .blend、blender_assets.cats.txt、manifest 与预览板/总览图
python -X utf8 tools/03_materials/library/build_material_library.py
# 可选：--skip-renders 只重建 .blend 与 manifest；--only-board 05_glass_paint_emissive.png 只重渲某一张板
```
