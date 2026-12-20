# 云方案 C：开源 CC0 天空 HDR / 全景贴图

> 参与"三套云方案竞争"的 C 方案。作者：cloud-c-hdri。
> 核心思路：不再实时"算"云，而是直接加载**真实摄影的高动态范围天空**——
> 云的细节、体积感、太阳周围的辉光都是相机拍下来的，且一帧只多一次背景采样。

## 1. 下载来源与许可（已实际联网查证）

### 许可结论：Poly Haven 全站资产 CC0（公有领域），无需署名

- 【实测】许可原文：https://polyhaven.com/license
  > "Our assets are all licensed as CC0, which is effectively Public Domain even in jurisdictions that do not support the Public Domain."
  > "You can use our assets for any purpose, including commercial work. You do not need to give credit or attribution when using them (although it is appreciated). You can redistribute them..."

  即：商用 / 修改 / 再分发均允许，**无强制署名要求**（本文档仍主动记录来源以示尊重）。

- 【实测】资产清单 API：`https://api.polyhaven.com/assets?t=hdris&c=skies`（301 张天空 HDRI）
- 【实测】文件清单 API：`https://api.polyhaven.com/files/{id}`（用于取 1k HDR 直链与字节数）
- 【实测】下载直链：`https://dl.polyhaven.org/file/ph-assets/HDRIs/hdr/1k/{id}_1k.hdr`

### 为什么选 "Pure Sky" 系列

Poly Haven 的 `(Pure Sky)` 变体把地面/前景从 HDRI 中去掉，只保留天空半球。
本项目是 **3D 灰蓝雪山 + 赛道地表自己渲染**，若用带地面的普通 HDRI 会出现
"贴图地面 vs 真实地形"穿帮；Pure Sky 直接从根源消除该问题。

### 已下载文件（全部存于 `public/sky/`，1k Radiance .hdr，运行时纯本地加载）

| 天气 ID | 文件 | 字节 | 来源页 | 许可 |
|---|---|---|---|---|
| `clear` | `kloofendal_48d_partly_cloudy_puresky_1k.hdr` | 1,435,119 | https://polyhaven.com/a/kloofendal_48d_partly_cloudy_puresky | CC0 |
| `sunset` | `qwantani_sunset_puresky_1k.hdr` | 1,061,624 | https://polyhaven.com/a/qwantani_sunset_puresky | CC0 |
| `overcast` / `fog` | `kloofendal_overcast_puresky_1k.hdr` | 1,174,053 | https://polyhaven.com/a/kloofendal_overcast_puresky | CC0 |
| `night` | `qwantani_night_puresky_1k.hdr` | 1,389,258 | https://polyhaven.com/a/qwantani_night_puresky | CC0 |

合计约 4.9 MB。全部文件头已校验为 `#?RADIANCE`（合法 Radiance HDR）。

选 `kloofendal_48d_partly_cloudy_puresky` 作为默认晴天：正午偏暖的蓝天 + 层次丰富的
白色积云，地平线带轻微暖调，与本项目"暖色赛道 + 灰蓝雪山"的色板协调（对应
`Environment.js` 中 clear 预设的 `skyTop #1b5aa0 / skyMid #5b9fd4 / skyHorizon #d3e3ee`）。

### 备选（未下载，备案）

- three.js 官方示例 `venice_sunset_1k.hdr`（Paul Debevec，示例内标注 Image courtesy；偏黄昏，与默认晴天不符）。
- ambientCG 天空贴图（同为 CC0），但 Poly Haven 的 Pure Sky 变体更契合 3D 雪山遮挡关系。

## 2. 实现要点（`src/render/CloudHdri.js`）

```js
const sky = createHdriSky(scene, renderer, { weather: 'clear' });
sky.setWeather('sunset');
// frame: sky.update(dt, camera.position)
// teardown: sky.dispose()
```

- `texture.mapping = THREE.EquirectangularReflectionMapping`，
  `scene.background = texture`（天空直接显示真实摄影）。
- `scene.environment = PMREMGenerator.fromEquirectangular(texture).texture`
  ——与 three.js 官方 `webgl_materials_car.html` 完全一致的 IBL 做法：车漆 / 玻璃 /
  水面反射的就是头顶这片真实云天，**背景与反射天然同源**，这是程序化天空难以做到的。
- `HDRLoader`（r180 起为 `RGBELoader` 的官方继任者，后者已 deprecated）+ `HalfFloatType`：
  线性半浮点，显存减半，保留 >1 的太阳高亮供 bloom 使用。
- 天气 ID 与 `Environment.js` 的 `WEATHERS` 键对齐：`clear / sunset / overcast / fog / night`；
  四张贴图按需懒加载（默认预取全部，切天气零延迟），未知名 ID 回退 `clear`。
- **不手动 tonemap**：PostFX 末尾 `OutputPass` 是唯一一次 ACES + sRGB 转换；
  HDR 作为 `scene.background` 走同一管线，亮度/色相与场景其余部分一致。
- `dispose()` 还原接管前的 `scene.background / environment / intensities / rotations`，
  并释放所有纹理与 PMREM RT，便于与其他云方案互斥切换。
- 默认 `driftSpeed = 0`（天空静止，太阳方位与环境光/阴影一致）；可选缓慢旋转。

## 3. SOTA 对比：为什么真 HDR 天空优于程序化

| 维度 | A：three.js `Sky.js`（Preetham 解析散射） | B：体积云 raymarching | **C：真 HDR 天空（本方案）** |
|---|---|---|---|
| 云的真实感 | 低：噪声云纹理，平面感、重复感明显 | 高：可体积光照/自阴影，但仍是程序噪声 | **最高：真实摄影云，细节/光照不可伪造** |
| 天空通透度 | 中：解析渐变物理正确但偏"塑料蓝" | 中高：取决于步进精度 | **高：真实大气透视与地平线浑浊** |
| 与远山统一 | 需手动调色匹配 3D 山 | 需把灯光/雾与云同步 | 背景自带真实地平线色；IBL 同源反射；仍需选对贴图 |
| 每帧 GPU 开销 | 低（一个全屏 shader） | **高**（多步进 raymarch，移动端吃力） | **最低**（1 次背景采样，零额外 shader） |
| 动态变化 | 可调 turbidity/rayleigh 实时变天 | 可让云流动 | 静态照片；靠 4 张预设切换天气 |
| 首帧成本 | 无 | 无 | 1–4 MB 本地加载 + 一次性 PMREM 卷积 |
| 外部资源 | 无 | 无 | **有本地文件（但完全离线，不算运行时外部依赖）** |

**结论**：若"画质优先 + 性能优先"，真 HDR 天空是工业界事实标准——
three.js 官方车模示例、几乎所有赛车游戏预渲染天空都走 `scene.environment = PMREM(HDR)`。
程序化方案的唯一优势是"零资源 + 可参数化动态"，但云的观感差距在本项目
"远山 + 赛车"这种大画幅天空占比下非常显眼。本方案用 4.9 MB 本地 CC0 贴图换真实云，
是三套方案里性价比最高的一档。

## 4. 已知边界与协同注意

- Pure Sky HDRI 的下半球是被抹掉的（地平线以下不代表真实地面）；本项目由 3D 雪山 +
  赛道地表遮住下半部，故无穿帮。若相机俯仰过大露出地平线以下，需靠 Terrain/雾兜底。
- 背景由本模块接管；若 `Environment.js` 同时在跑，它会用 CanvasTexture 覆盖
  `scene.background`。集成时二者必须互斥（team-lead 在 main.js 负责）。
- 天气切换只换天空贴图与 IBL；太阳光 / 雾 / 曝光仍由 `Environment.js` 或 `Lighting.js`
  管理。实机对比时建议由集成方同步 `setWeather(id)`。
