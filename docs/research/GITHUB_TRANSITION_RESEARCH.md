# 非淡出环境转场研究与实现（2026-12-19）

> 结论先行：**环境实体不做整层透明度淡出**。无尽模式的四套近中景改为
> 「空间生态交错带 + 实体不透明共存」，天空贴图在生态交错带中点直接切换，
> 雾/光照/曝光/路况由数值连续插值。这样不会出现半透明楼群、幽灵树木或
> 透明队列排序错误；车辆沿赛道行驶时，旧生态自然退到身后，新生态从前方进入。

## 1. 为什么不能用整层透明度淡出

前一轮 `EndlessScenery.update()` 对所有材质写入 `m.transparent = true`，并用
`solidT = clamp01((w - 0.40) / 0.60)` 乘以材质 `opacity`。在四章边界的过渡中点，
前后两套大体积实体（整片红杉、楼群、台地）同时处于半透明状态：

1. **深度写入与透明排序冲突**：实体会写入深度却仍进入透明队列，前后表面与另一
   生态互相裁切，产生“楼群透出树、树透出地形”的幽灵叠影；
2. **大体积透明面成本高**：楼体、树冠透明后无法走稳定不透明批次，叠加排序和
   overdraw 上升；
3. **这不是成熟开放世界的通常做法**：大面积地形/建筑/植被由空间分区、邻接区块
   预加载与实例可见范围管理；透明度主要留给雾片、光晕、玻璃等真正需要混合的材质。

基线截图 `.collab/root_qa/baseline/transition-1-mid.png` 至
`transition-4-mid.png` 记录了该问题；重做后对照位于
`.collab/transition_research/shots/ecotone-*-mid.png`。

## 2. GitHub 开源实现调研

> 调研日期：2026-12-19 UTC。GitHub REST API 当时触发匿名速率限制（HTTP 403），
> 因此改由 `raw.githubusercontent.com` 的对应版本文件与 GitHub 仓库目录页实时核对
> 文件存在性、关键实现与许可证正文；下表只借鉴方法与工程结构，**未复制任何代码或素材**。

| 项目 / 许可 | 已核对的源码 | 成熟机制 | 本项目的取舍 |
| --- | --- | --- | --- |
| [mrdoob/three.js r180](https://github.com/mrdoob/three.js) · MIT | `src/objects/LOD.js`、`src/objects/InstancedMesh.js` | `LOD.update()` 按相机距离离散切换可见对象；`InstancedMesh` 以批次承载大量同构实例 | 保留单变体单几何 `InstancedMesh`；用路线空间分区决定生态层存在，不在实体上做透明度混合 |
| [godotengine/godot 4.4](https://github.com/godotengine/godot) · MIT | `scene/3d/visual_instance_3d.h`：`VisibilityRangeFadeMode` 枚举、`visibility_range_begin/end`、`begin_margin` | 引擎明确提供 `VISIBILITY_RANGE_FADE_DISABLED`，并以 begin/end 距离及 margin 迟滞管理可见范围 | 采用“默认不淡出 + 明确区间 + 迟滞边界”的策略；不做实体 fade，保留空间窗口重合 |
| [OpenMW/openmw](https://github.com/OpenMW/openmw) · GPL-3.0（仅研究） | `apps/openmw/mwworld/scene.cpp`：`iterateOverCellsAround()`、`getCellPositionDistanceToOrigin()`；`cellpreloader.cpp` 的 `PreloadItem` | 以玩家所在 cell 为中心迭代邻近 cell，并在后台预加载邻近单元模型；相邻空间单元真实共存 | 四条生态带沿闭环路线空间锚定；整圈一次预置，边界两侧同时以实体存在，消除整层 pop 与淡出叠影 |
| [luanti-org/luanti](https://github.com/luanti-org/luanti) · 代码 LGPL-2.1-or-later（仅研究） | `src/mapgen/mg_biome.cpp`：`mg_biome_np_heat` / `np_humidity` 与 `heat_blend` / `humidity_blend` 噪声 | 生物群系由热量/湿度噪声场定义，并用独立 blend 噪声在空间上形成过渡带，而不是给方块做全局透明度 | 生态边界成为可行驶经过的空间交错带；两侧资产并存，天气/路况参数随位置连续变化 |
| [veloren/veloren](https://github.com/veloren/veloren) · GPL-3.0（仅研究） | `common/src/weather.rs`：`Weather::{cloud, rain, wind}` 与 `lerp_unclamped`；`common/src/view_distances.rs`：`terrain` / `entity` 独立视距 | 把天气建模为可连续插值的数值状态；地形与实体使用不同流式可见距离 | 天空/雾/曝光/路况继续做数值插值；实体按空间分区全不透明显示，互不参与 alpha 混合 |
| [takram-design-engineering/three-geospatial](https://github.com/takram-design-engineering/three-geospatial) · MIT | 参数化大气/太阳/雾/曝光状态（既有调研已核对） | 环境是统一参数状态，而不是若干整屏/整层透明度开关 | 保留 `EndlessDirector` 的 `atmosphere/road/ui` 连续插值；仅将实体外观从淡出改为空间流式 |

补充：[mrdoob/three.js](https://github.com/mrdoob/three.js) 与
[godotengine/godot](https://github.com/godotengine/godot)、
[OpenMW/openmw](https://github.com/OpenMW/openmw)、
[veloren/veloren](https://github.com/veloren/veloren) 的 `LICENSE` / `LICENSE.txt`
正文均已实时读取确认；Luanti 目录根 `LICENSE.txt` 为媒体许可，源码许可以其文件头
与工程说明的 LGPL-2.1-or-later 标注。本仓库没有转存这些项目的文件。

## 3. 落地设计

### 3.1 `EndlessDirector`：输出实体层而非透明度权重

`createEndlessDirector()` 的每个状态新增：

- `solidLayers`：
  - 空间稳定区：`[当前章节生态]`；
  - 空间过渡带：`[旧生态, 新生态]`（去重），最多两层；
  - 时间轮换模式：只给主导层（中点前 A / 中点后 B），用于不透明硬切。
- `transitionStyle`：`spatial-ecotone`（路线模式）/ `opaque-switch`（时间模式）/
  `steady`；
- `spatialStreaming`：是否采用路线空间流式共存。

原有 `weights`、`blend`、连续 `roadCondition` 与 UI/大气插值全部保留，兼容 HUD、
路况 shader 与既有测试。

### 3.2 `EndlessScenery`：实体全不透明 + 生态交错带共存

- `regMat()` 区分实体与真实透明附件：
  - 实体（默认 `depthWrite=true`）在注册时即设置 `transparent=false`、`opacity=1`；
  - 雾片、全息牌、地面光池等真实半透明附件保留自身固有 `opacity`，但**不再乘以章节权重**；
- 彻底删除 `solidT` 与 `m.opacity = baseOpacity * fade`；
- `spatial=true` 的无尽模式中，四章实体各自锚定自己的路线区间；稳定区仅显示当前
  `solidLayers` 对应的单层，边界带同时显示相邻两层，其余非活跃层 `visible=false`
  （避免闭环另一侧的都会楼群穿帮）。边界处两套景物按现实位置实体并存：例如赤漠
  尽头的砂岩拱门框住前方不透明的都会天际线，不需要任何透明度混合；
- 粒子系统（雪/雾/雨/尘）按 `solidLayers` 显隐：稳定区只开当前生态粒子，过渡带同时开
  相邻两生态粒子；`opacity` 始终等于基值，无淡入淡出；
- 时间轮换/非空间模式没有路线空间可交错，因此只显示主导实体层，硬切而非淡出；
- 新增 `setSolidLayers / getSolidLayers / spatialStreaming`，`applyState(state)` 同步权重
  与实体层；`update(dt, camera, weights, solidLayers)` 兼容旧三参调用。`EndlessDirector`
  在稳定区给出 1 层、边界带给出相邻 2 层，`EndlessScenery` 每帧按该集合精确显隐。

### 3.3 天空与大气：不做双 HDR 溶解

- `main.js` 与 `endless-check.html` 在无尽模式不再调用 `cloudSky.transitionTo()`，
  改在章节中点直接 `cloudSky.setWeather(targetSky)`；
- `Environment` 继续按目标天气/背景对太阳色、半球光、雾色/雾密度、曝光做指数平滑；
  `TerrainMaterial` 继续对湿滑/结霜/积沙/落叶/霓虹 uniform 做连续插值；
- 因此转场中不存在两张整屏 HDR 贴图交叉溶解，天空贴图只做一次不透明替换，其余
  连续参数把视觉变化接住。`CloudHdri.transitionTo()` 作为通用 API 保留，但无尽模式
  不再使用它；静态测试会防止主流程回退到 `cloudTransition`。

## 4. 验收

- `node tests/endless_director.test.mjs`：**55/55 通过**，新增 5 项覆盖：
  - 空间稳定区单层、边界带相邻两层且无第三层；
  - `spatialStreaming / transitionStyle` 字段；
  - `EndlessScenery` 无 `solidT`、实体 `transparent=false`、`opacity=1`；
  - 空间模式仅显示 `solidLayers` 指定的活跃实体层（稳定区 1 层 / 交错带相邻 2 层），
    非活跃层隐藏，粒子按 `solidLayers` 共存；
  - 主流程/验收页不调用 `CloudHdri.transitionTo()` 并正确传递 `solidLayers`。
- 浏览器探针：`node .collab/transition_research/probe.mjs`（Edge headless + ANGLE D3D11，
  1440×900，RTX 4060 Laptop）。覆盖 4 个稳定区与 4 个边界 × 前/中/后共 16 个采样点：
  - 实体材质 `solidViolations = 0`（没有 `depthWrite && (transparent || opacity<1)`）；
  - `skyBlend = 0`、`hasSkyB = 0`，无 HDR 残留交叉淡化；
  - `stableSingleLayerOk = true`、`ecotoneDualLayerOk = true`、
    `inactiveLayersHidden = true`：稳定区只显示 1 层，交错带精确显示相邻 2 层实体；
  - `console error = 0`、WebGL/THREE 警告 `= 0`；
  - 16 点平均 rAF 帧率 **162.2 fps**（中段红杉林加密后的最终版本；逐层显式渲染
    探针在 RTX 4060 Laptop 上为 151–165 fps）；
  - 结果 JSON：`.collab/transition_research/report.json`；截图：
    `.collab/transition_research/shots/steady-*.png` 与 `ecotone-{1..4}-{before,mid,after}.png`。
    其中 `ecotone-3-before.png` 可直接看到赤漠砂岩拱门与前方不透明都会楼群同框，
    无任何半透明幽灵叠影（该历史帧 `docs/screenshots/endless-transition-city-desert.png` 未随第 10 轮清理保留；
    当前有效都会实拍见 `docs/screenshots/neon-metropolis.png`、`neon-night.png`、`neon-storm.png`）。

## 5. 边界与后续

- 当前路线长度 3152m，四层实体总量在目标 GPU 预算内（红杉主林加密后红杉层
  约 117.5 万三角面，整场约 301 万），因此采用“路线分区预置 + 活跃集合精确显隐”
  来获得零淡出、低 pop 的空间交错带；若后续路线扩大到原来的 5–10 倍，应进一步按
  路线弧长切成 chunk，并用距离/视锥选择 chunk（three.js `LOD` / OpenMW cell 思路）。
- 没有复制 OpenMW、Luanti、Veloren、Godot 的任何 GPL/LGPL 源码或资源；仅借鉴公开
  架构与可见性/空间分区模式。第三方依赖仍只有 MIT 的 three.js 与 EZ-Tree 等既有项。
