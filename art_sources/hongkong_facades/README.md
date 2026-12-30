# 香港外墙材质库 · Blender 烘焙交付单

版本：v1.0，生成日期：2026-12-29。状态：已烘焙、已复核，并已接入运行时。本目录保留离线源文件、烘焙输入、预览与校验台账；运行时副本位于 `release/godot/assets/models/hongkong/routes/facades/`，由 `KowloonMesh.BindFacades()` 以 9 套材质 × 3 张图载入为 512 分辨率 `Texture2DArray`。下文第 2–5 节记录烘焙时的来源、参数与复现方式，第 6 节为当次烘焙的验收边界，当前接入状态以本节和 `docs/architecture/TECHNICAL_ARCHITECTURE.md` 为准。

## 1　交付结果

| 项目 | 实际结果 |
|---|---|
| 烘焙器 | Blender 4.5.9 LTS，无界面启动，Cycles CPU |
| 输入 | 仓库已发布的 Open3Dhk 摄影测量图集中的 5 张真实外墙图，只读裁取 9 个干净墙面样块 |
| 材质 | 9 套，每套 1 个最终 Principled 材质，3 张烘焙贴图 |
| 贴图 | 27 张 1024 × 1024、8 bit RGB PNG。BaseColor 为 sRGB，Normal 与 Roughness 为 Non-Color，均无 alpha |
| 材质库 | `HongKongFacadeMaterials.blend`，包含 9 个最终材质、比较预览板、正交相机与两盏面光源 |
| 预览 | `previews/material_board.png`，1200 × 1200，Cycles CPU 40 samples，降噪，AgX Medium High Contrast |
| 机器台账 | `bake_manifest.json`，记录每套材质的来源图及 SHA-256、裁区、标定参数、贴图通道统计、逐文件字节数与 SHA-256 |
| 体积 | 不含本说明的烘焙产物共 46,170,979 bytes，其中 27 张成品贴图共 32,007,246 bytes |

最终一轮 9 套材质的采图、节点构建、27 次 Cycles 烘焙、材质库保存和预览渲染合计 19.61 s，不含便携 Blender 的下载与解压时间。历史烘焙日志已随本机 `logs/` 临时目录一并清理；重新烘焙时会重新生成日志。

```text
art_sources/hongkong_facades/
├─ HongKongFacadeMaterials.blend
├─ bake_manifest.json
├─ README.md
├─ inputs/                         9 张无缝化后的真实照片输入
│  └─ hk_*_SeamlessAlbedo.png
├─ maps/                           27 张最终成品
│  └─ hk_*_{BaseColor,Normal,Roughness}.png
└─ previews/
   └─ material_board.png
```

## 2　九套材质的真实来源与参数

裁区 `[x, y, w, h]` 以原始扫描图左上角为原点，单位为原图像素。来源文件位于运行时资源库 `release/godot/assets/models/hongkong/workshop/<扫描模型 ID>/`。这些图集是已经发布的香港 Open3Dhk 扫描贴图，不是从尚在续传的原始 ZIP 中解出的文件。

`Roughness stops` 是最终 Blender ColorRamp 的两个控制点，格式为 `(照片线性亮度, 粗糙度)`。暗缝、凹处和污渍对应较高粗糙度，较亮的光滑釉面或磨面通常对应较低粗糙度。最后的“烘焙范围”是 1024 贴图实际像素的归一化最小值至最大值，包含少量重采样插值，因此可能略超出两端控制值。

| 材质键 | 名称与表面类型 | 扫描来源文件 / 裁区 | Roughness stops | 成品粗糙度范围 | Bump 距离 / 强度 |
|---|---|---|---|---|---|
| `hk_warm_render` | 暖米色批荡，涂装水泥抹灰 | `B372311815801063A0/B372311815801063A0_001.jpg`，`[135, 400, 300, 300]` | `(0.415, 0.88)` → `(0.472, 0.79)` | 0.788–0.878 | 0.006 m / 0.20 |
| `hk_cream_mosaic` | 奶油色细方马赛克，釉面陶瓷 | `B372311815801063A0/B372311815801063A0_001.jpg`，`[3120, 900, 320, 320]` | `(0.46, 0.72)` → `(0.90, 0.34)` | 0.388–0.722 | 0.006 m / 0.44 |
| `hk_taupe_mosaic` | 灰褐长条陶瓷马赛克，竖条错缝 | `B373691815402063A0/B373691815402063A0_001.jpg`，`[2100, 1300, 520, 520]` | `(0.28, 0.80)` → `(0.69, 0.35)` | 0.620–0.800 | 0.008 m / 0.48 |
| `hk_charcoal_strip_tile` | 炭灰细条砖，深灰横向挂砖 | `B373691815402063A0/B373691815402063A0_001.jpg`，`[2860, 500, 384, 384]` | `(0.105, 0.76)` → `(0.235, 0.46)` | 0.459–0.761 | 0.008 m / 0.50 |
| `hk_ivory_stone_panel` | 象牙色石材挂板，大板干挂 | `B373611814701063A0/B373611814701063A0_002.jpg`，`[2260, 230, 520, 520]` | `(0.16, 0.88)` → `(0.77, 0.52)` | 0.627–0.878 | 0.012 m / 0.42 |
| `hk_granite_panel` | 冷灰花岗岩板，烧面颗粒与横向分板 | `B373771801401063A0/B373771801401063A0_007.jpg`，`[2300, 800, 600, 600]` | `(0.14, 0.90)` → `(0.64, 0.57)` | 0.675–0.902 | 0.012 m / 0.46 |
| `hk_terracotta_mosaic` | 赤陶色小砖，竖向挂砖与窑烧色差 | `B355151718701063A0/B355151718701063A0_001.jpg`，`[400, 24, 256, 256]` | `(0.048, 0.92)` → `(0.122, 0.58)` | 0.580–0.922 | 0.010 m / 0.52 |
| `hk_ochre_masonry` | 赭灰色饰面砌块，多色错缝小块 | `B355151718701063A0/B355151718701063A0_001.jpg`，`[1500, 1020, 360, 360]` | `(0.055, 0.94)` → `(0.34, 0.74)` | 0.741–0.941 | 0.012 m / 0.46 |
| `hk_red_brick` | 旧红砖，风化烧结砖与灰缝 | `B355151718701063A0/B355151718701063A0_001.jpg`，`[552, 1440, 192, 192]` | `(0.055, 0.95)` → `(0.175, 0.74)` | 0.741–0.949 | 0.012 m / 0.54 |

Bump 距离的单位是 Blender 米，以一平方米 UV 平铺为基准。若下游把同一图案映射到更大的墙面，应保持视觉凹凸尺度与材质尺度一致，不能把表中的米数直接当作独立于 UV 缩放的世界尺寸。

## 3　实现与贴图语义

1. 读取已发布图集，从原始像素裁出干净墙面，避开树影、门、检修口、排水管、招牌、孔洞和强眩光。
2. 把真实样块缩到 512 × 512，再以横纵镜像铺成 2 × 2 个象限，得到 1024 × 1024 的连续平铺输入。四条外边按镜像值衔接，重复处不会出现硬切边和亮度跳变。代价是砖、石、马赛克可能看出镜面对称，尤其红砖和长条砖。后续大面积铺墙时建议用分栋 UV 随机旋转、错位、窗框立面、雨痕遮罩或色彩扰动打散重复。
3. Cycles 以该真实照片为颜色输入，分别烘焙三张图。BaseColor 使用 `DIFFUSE` 的 `COLOR` 通道，目标是 sRGB。Normal 由照片亮度驱动 Bump，再烘成切线空间法线，目标是 Non-Color。Roughness 由照片线性亮度经 `RGBToBW → ColorRamp` 烘出，目标是 Non-Color。
4. 重建最终材质。BaseColor 接 Principled 的 Base Color，Roughness 接 Roughness，Normal 经 Normal Map 节点接 Normal，Metallic 为 0。保存后已用 Blender 4.5.9 LTS 重新打开检查，9 个最终材质全部存在，每个材质的三张图片引用都是指向同目录 `maps/` 的相对路径。

**真实性边界。** Base Color 的像素与色差来自真实香港扫描图，但仍是摄影贴图，不是光谱仪测得的纯反照率，可能含有拍摄时的旧化、污渍与部分环境明暗。Roughness 与 Normal 是由照片亮度推导的材质估计，不是接触式测量、偏振测量、LiDAR 微几何或实测位移。暖米色批荡表面低频且平，法线波动很小属于预期，它的质感主要来自真实流痕、色差和粗糙度变化。

最终一轮之前曾做过一次标定检查。首轮部分砖材的亮度集中落在 ColorRamp 低端，粗糙度贴图接近单值。最终参数已把控制点收进各样块自身的线性亮度分布，赤陶、炭灰条砖、赭灰砌块和旧红砖的粗糙度标准差由偏平提高到约 0.054–0.085，同时保留灰缝和凹处更粗糙、较亮釉面更平滑的物理解释。数值来自 `bake_manifest.json` 的 `estimated_map_stats`，不是对真实材料粗糙度的仪器标定。

## 4　复现命令

从仓库根目录执行。原 `logs/` 下的便携 Blender 已随临时目录清理，重烘前需自行准备 Blender 4.5.9 LTS，并把下面的 `$Blender` 改成实际路径。脚本不会导入网格或修改游戏资源。

```powershell
$Blender = "D:\Tools\blender-4.5.9\blender-4.5.9-windows-x64\blender.exe"
& $Blender `
  --background --factory-startup `
  --python D:\Horizons\tools\03_materials\hongkong_facades\bake_hongkong_facades.py -- `
  --source-root D:\Horizons\release\godot\assets\models\hongkong\workshop `
  --output D:\Horizons\art_sources\hongkong_facades `
  --size 1024
```

只试烘一套时可追加 `--only hk_red_brick`，并改用独立输出目录和较小尺寸，例如 `--size 256 --output "$env:TEMP\hk-facade-testbake"`。正式重烘会覆盖同名输出。

## 5　文件校验

逐张贴图的字节数与 SHA-256 以 `bake_manifest.json` 为准。关键文件的最终校验值如下。

| 文件 | SHA-256 |
|---|---|
| `tools/03_materials/hongkong_facades/bake_hongkong_facades.py` | `ca769d5aa014a1a1676baf45e79f993d731cc1c256a04828d7574045a2985349` |
| `art_sources/hongkong_facades/HongKongFacadeMaterials.blend` | `c576bfb6c16de21c60183be070e8eaab60852461f51e7adaf0716f2818f5b323` |
| `art_sources/hongkong_facades/previews/material_board.png` | `f0e70b87c0bf8797d9a55087dfed2065bd8a9c5d7c46fb7fe568bf8d7605c7c8` |
| `art_sources/hongkong_facades/bake_manifest.json` | `a3d6cd67b8989e2d56235128fc30fc72338d00557453bfd5feb0bcca62c8f8e1` |

## 6　烘焙阶段的验收边界

首次烘焙批次只完成离线材质烘焙与验收，当时未导入游戏运行时；后续接入已把 27 张贴图复制到 `routes/facades/` 并在运行期降采样到 512、为法线生成 mipmap。贴图仍是由照片推导的 BaseColor / Normal / Roughness 材质估计，不等于实测 PBR；修改贴图或重新烘焙后，应另行做 UV 尺度、法线绿通道约定、夜景灯光与显存/帧率实机验收。
