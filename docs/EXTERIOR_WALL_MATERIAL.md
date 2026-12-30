# 瑞士外墙写实 PBR 材质库（Blender 烘焙）

## 1. 真实城市外观依据

材质参考了日内瓦与苏黎世街景的真实外墙特征，再做成可平铺、可跨建筑复用的 PBR 贴图集：

- **日内瓦**：老城与湖畔建筑以蜂蜜色石灰岩方石（limestone ashlar）、暖白/米色石灰抹灰（lime plaster）以及粗凿石基座（rusticated stone）为主，底层常见石材勒脚与拱廊基座；局部现代立面为细矿物灰泥。
- **苏黎世**：老城（Altstadt）以米白、浅赭、浅粉等彩色细灰泥（mineral stucco）与石灰抹灰为主，转角和底层辅以石材；西区（Zürich-West）与工业区则是红褐窑烧砖（clinker brick）、清水混凝土（fair-faced concrete）与木纹模板混凝土（board-marked concrete）。

游戏内灰泥/抹灰层会按建筑原有调色板着色（保留斑驳、污渍和微表面起伏），石材、砖和混凝土保留自身材质色泽并做小幅色调变化，避免出现千篇一律的“数码色块”。

## 2. 8 套通用材质层

所有贴图为 1024×1024、可无缝平铺，输出 Albedo（sRGB）、Normal（切线空间 OpenGL 约定）、ORM（R=AO、G=Roughness、B=Height）三张贴图：

| 层索引 | Key | 说明 | 世界平铺尺寸 (m) |
| --- | --- | --- | --- |
| 0 | `plaster` | 旧石灰抹灰（细微风化、雨痕与修补斑） | 3.2 |
| 1 | `stucco` | 细矿物灰泥（细腻颗粒与轻微色差） | 2.8 |
| 2 | `limestone` | 日内瓦蜂蜜石灰岩方石（错缝砌块与倒角缝） | 2.4 |
| 3 | `rusticated` | 粗凿石基座（V 形深缝、底层勒脚） | 3.2 |
| 4 | `brick` | 苏黎世西区窑变 clinker 红砖（色差、砂浆与风化） | 2.4 |
| 5 | `concrete` | 清水混凝土（模板薄缝、拉杆孔、气孔与流痕） | 3.6 |
| 6 | `board_concrete` | 木纹模板混凝土 béton brut | 3.6 |
| 7 | `rubble` | 不规则乱石墙（多边形石块与灰缝） | 2.8 |

文件位置：

- 运行时贴图与清单：`release/godot/assets/materials/exterior_wall/`
- Blender 可编辑源文件（8 个完整程序节点材质 + 预览场景）：`art_sources/exterior_wall/exterior_wall_library.blend`
- 预览图：`docs/screenshots/exterior-wall-library.png`
- 生成脚本：`tools/build_exterior_wall_materials.py`

## 3. 仅瑞士两城接入

运行时只修改日内瓦与苏黎世共用的街区外墙管线（`GenevaCircuit` → `GenevaFrontage.CreateMaterial` / `GenevaFacade`）：

- `CityVisionBuildings.StreetWall` 仅新增可选参数 `wallMaterial`（写入顶点 `CUSTOM1.b`），未改 CityVision 自身的 `FacadeShaderCode`；香港、霓虹城/云湾等其它地图完全不加载这套纹理数组，也不改材质。
- 苏黎世按区域分配：老城（坐标范围判断）偏细灰泥/石灰抹灰/石灰岩；西区偏窑烧砖/清水混凝土/木纹混凝土；外围高层偏混凝土，其余偏抹灰与石材。
- 日内瓦按 `FacadeStyle.Type` 分配：现代高层偏清水混凝土/木纹混凝土，传统立面偏石灰抹灰/细灰泥/石灰岩，底层由着色器自动叠加粗凿石/石灰岩基座。

## 4. 渲染与显存预算

- **3 个 `sampler2DArray` 绑定全部 8 层**：Albedo、Normal、ORM 各一张 `Texture2DArray`，无论建筑混用多少种材质，每个着色器只占用 3 个纹理槽，不增加 Draw Call（瑞士街区仍按 260m 网格合批）。
- **贴图显存增量**：3 组 × 8 层 × 1024² RGBA8（含 mipmap 链）≈ **128 MiB** 显存。
- **像素开销**：常规画质每像素对 Albedo/ORM/Normal 各采样 1 次；多人 Lite 模式（`RenderQuality.IsMultiplayerLite`）下 `eh_detail_quality=0.4` 自动跳过法线贴图采样，并退回平面法线。
- **实测（RTX 4060 Laptop，1600×900 Showcase、4x MSAA + SSAO/SSR）**：约 102 FPS（p95 10.89 ms），Draw Call 约 825，与接入前合批数量一致。

## 5. 重新烘焙方法

本机通过 `bpy` 模块运行 Blender 4.2 Python 节点图与 Cycles CPU 烘焙：

```powershell
$env:PYTHONPATH = 'D:\Horizons\.tools\bpy'
D:\Anaconda\python.exe tools\build_exterior_wall_materials.py
```

烘焙完成后将 24 张 `*_albedo.jpg` / `*_normal.png` / `*_orm.jpg` 与 `exterior_wall_manifest.json` 复制到 `release/godot/assets/materials/exterior_wall/`，再执行 Release 编译即可。
