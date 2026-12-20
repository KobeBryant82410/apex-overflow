# 三图地理差异化与群系地标层

## 1. 核心变化

此前三张地图虽然各有路线，但渲染层存在三个同质化根因：

1. `Terrain.js` 使用固定 `PAL`，忽略各赛道 `theme.groundPalette`，三张图地表颜色接近。
2. `Vegetation.js` 与 `GroundCover.js` 把世界边界写死为 `152 / 162 / 322 m`，而真实世界为 `960–1080 m`——植物只出现在中心一小圈。
3. 缺少“地图身份级”地标：三张图仅有同一套通用针叶/阔叶/白桦树与草花石。

本轮把地理事实集中到 `src/world/BiomeProfiles.js`，并让 `Terrain`、`Vegetation`、`GroundCover`、新增的 `BiomeScenery` 共享它：

```
三份 track 定义（title / tagline / theme / terrainStyle / biome 元数据）
                │
                ▼
        BiomeProfiles.js（纯数据 + 纯函数，Node 可测）
        ├── Terrain.js         地表雪线 / 苔藓 / 风沙层理 / 干泥配色
        ├── Vegetation.js      树种权重、棵数、尺度、聚簇、岩石色
        ├── GroundCover.js     草/花/碎石数量、密度、草色五段渐变
        └── BiomeScenery.js    地图专属地标（InstancedMesh）
```

## 2. 三张图的真实地理设定

| 维度 | 天脊大奖赛环线 | 赤杉拉力环线 | 落日峡谷冲刺 |
| --- | --- | --- | --- |
| 标题 / 地区 | **冰川高原** · 天脊高原 | **温带红杉雨林** · 赤杉雨林 | **干旱红岩沙漠** · 赤漠峡谷 |
| 世界尺寸 / 主景观 | 1080 m · 冰蚀雪峰 + 高山草甸 | 960 m · 30m+ 巨杉密林 | 1000 m · 台地 / 石拱 / 沙丘 |
| 海拔与气候 | 2,480–3,120 m · 高寒大陆性 · 年均 4°C | 80–420 m · 温带海洋性 · 年均 12°C · 海雾 | 780–1,160 m · 热荒漠 · 年均 23°C · 强风蚀 |
| 地表着色重点 | 雪线 15–31 m + 8.5 m 噪声扰动；深灰蓝花岗岩 + 白色雪冠；雪斑与冷色草甸交错 | 零雪线；高苔藓叠加（0.62）；深湿腐殖土；深绿草甸 | 零雪线；沙纹 0.78 + 砂岩层理 0.74；干泥槽改哑光浅陶土色 |
| 通用树种权重 | 冷杉 62% / 栎 12% / 白桦 26% · 430 棵 | 冷杉 10% / 栎 78% / 白桦 12% · 270 棵 | 0 棵；温带乔木全部禁用 |
| 地被配置 | 草 9,800 / 花 880 / 碎石 1,900 | 草 13,200 / 花 560 / 碎石 680（更多苔藓/蕨类） | 草 2,500（枯黄）/ 花 0 / 碎石 3,200 |
| 专属地标 | 24 雪峰 · 190 漂砾 · 116 红白雪杆 | 40 巨杉 · 620 蕨 · 26 苔藓倒木 · 84 伞菌簇（252 株） | 18 台地 · 4 石拱 · 18 沙丘 · 34 石柱 · 82 巨人柱 · 170 龙舌兰 · 240 枯灌木 |
| BiomeScenery 批次 | 4 个 InstancedMesh | 7 个 InstancedMesh | 8 个 InstancedMesh |
| 天际线关键词 | 锐利、竖向、雪白与冷灰 | 垂直巨干、高冠层、浓密林下 | 水平层理、平顶台地、暖红与浅金 |

### 标题与环境的对应关系

- **天脊大奖赛环线**不再只是一条“有山的赛道”：雪峰沿世界外圈组成环状天际线，残雪花岗岩漂砾落在护栏外 15–58 m，红白雪杆沿两侧等距排布；雪线以上为裸岩/残雪，以下才出现冷杉-白桦混交林与高山草甸。
- **赤杉拉力环线**以视觉尺度而非数量取胜：单株红杉 27–39 m、基部板根直径可达约 5 m，树冠集中在 13 m 以上；林下蕨类/苔藓倒木/赤红伞菌把追尾视野压成狭窄绿色廊道。
- **落日峡谷冲刺**明确与“森林换皮”切割：温带乔木数量为 0、野花为 0；呈现的是层状砂岩台地（平顶陡壁 + 竖向沟槽）、风蚀石拱、新月形沙丘、顶盖石柱、巨人柱和灰蓝龙舌兰莲座。

## 3. 新增 / 修改模块

### `src/world/BiomeProfiles.js`（新增）

纯数据模块，无 THREE / DOM 依赖。导出：

- `BIOME_IDS`：`['alpine', 'redwood', 'dune']`
- `BIOME_PROFILES`：含 `alpine / redwood / dune / endless` 四套完整 profile
- `getBiomeProfile(input)`：接受 style 字符串或完整 track 对象；若 track 带 `biome` 元数据，覆盖 label / climate / identity / landmarks 等展示字段
- `resolveBiomeStyle(terrain, optsStyle)`
- `biomeSignature(input)`：稳定“地理指纹”（树种、地被、地表因子、草色五段、地貌计数、地标）
- `biomeDifferentiationMatrix()`：导出矩阵供测试 / 调试面板
- `GENERIC_PROFILE`：无尽模式回退，不混入任一经典地图地标

### `src/world/BiomeScenery.js`（新增）

导出 `createBiomeScenery(terrain, opts = {})` 与 default export，返回：

```js
{
  group,      // THREE.Group，name = 'BiomeScenery'
  style,      // 'alpine' | 'redwood' | 'dune' | ...
  profile,    // 解析后的 BiomeProfile
  counts,     // 实际成功落位数量
  drawCalls,  // InstancedMesh 批次数
  summary,    // { biome, label, headline, counts, batches, landmarks }
  update(dt, cameraPos),
  dispose(),
}
```

实现要点：

- **全部落点确定性**：每种风格独立种子（alpine `24117`、redwood `58231`、dune `97403`），同 seed 两次构建实例矩阵完全一致。
- **严格避让**：`createTerrainSampler.validSpot` 同时检查世界边界、`routeDistance`（至少 `13.1m + 足印半径`）、`terrain.patches`、`SCATTER_EXCLUSIONS`（看台/帐篷）、坡度，雪杆另检查真实 `terrain.roadEdgeClearance`。
- **不挡路**：所有地标均在护栏外；雪峰按完整几何足印校验，24 座山体全顶点距路面边界至少 `23.84 m`；不生成碰撞体，也不会出现在车辆可行驶走廊内。
- **低 draw call**：每套地貌按材质/几何聚合为 InstancedMesh；无逐实例每帧 CPU 更新，只有红杉风摆累加 `uTime`。
- **Node 安全**：模块顶层不访问 `document`；贴图工厂在无 DOM 环境返回 `null`，几何/实例/计数/清理仍可测试。
- **完整清理**：`dispose()` 收集普通材质、`customDepthMaterial`、几何与贴图，去重后释放并清空 group。

### 修改的既有模块

- `src/world/Terrain.js`：以 `theme.groundPalette` 创建 `PAL`，并以 profile 补齐雪/红岩专色；`surfaceColor` 加入雪线混合、苔藓覆盖、沙纹与砂岩层理；干泥贴图在三套群系中有不同色温；地表粗糙度/环境反射随 profile 调整；岩石数量/尺度/色调按 profile 生成。
- `src/world/Vegetation.js`：按 profile 选择实际出现的树种、权重、棵数、尺度、林团尺度、最大坡度与岩石参数；修复 152 m 硬编码为 `terrain.half - 3.5`；沙漠 `treeCount=0` 时不再生成任何温带树。
- `src/world/GroundCover.js`：按 profile 设置草/花/碎石数量、草密度、花种权重、草色五段渐变；修复 162/163/164/322 m 硬编码；沙漠花量 0 时直接跳过花批次；雪线以上过高的草簇跳过。
- `src/world/tracks/apexGrandCircuit.js`、`redwoodRally.js`、`duneCanyonSprint.js`：补充 `biome` 元数据（style / label / climate / elevationBand / identity / landmarks / tags）并使标题与描述对应真实地理；路线、检查点与物理参数未改。

## 4. 接入方式（`src/main.js`）

在 `createTrackDressing` 之后创建群系地标（无尽模式由 `EndlessScenery` 接管，不叠加静态地标）：

```js
import { createBiomeScenery } from './world/BiomeScenery.js';

let biomeScenery = null;
if (TRACK.mode !== 'endless') {
  try {
    biomeScenery = createBiomeScenery(terrain, { track: TRACK });
    scene.add(biomeScenery.group);
  } catch (e) {
    console.warn('biome scenery skipped', e);
  }
}
```

每帧与 `trackDressing?.update` 并列：

```js
biomeScenery?.update(dt, camera.position);
```

并在调试对象 / 只读摘要中暴露：

```js
window.__game = { /* ... */, biomeScenery };
```

并将旧的

```js
createVegetation(scene, terrain, { count: 300, minRouteDistance: 14, maxRouteDistance: 100 })
```

改为 `createVegetation(scene, terrain, {})`，让 profile 的 `treeCount` 生效（已接入 `src/main.js`）：

- 天脊：430 棵冷杉/白桦/栎树混交林；
- 赤杉：270 棵偏阔叶林（林冠由 BiomeScenery 的 40 株巨杉补充）；
- 赤漠：0 棵（`opts.count` 只作为上限，不会把沙漠重新种成温带林）。

## 5. 验收

新增 `tests/biome_differentiation.test.mjs`，覆盖：

1. 三套 profile 指纹互异、无尽回退存在；
2. 雪 / 苔藓 / 风沙层理三类地表因子方向正确；
3. 三个赛道定义与 profile 对齐，且 `trackFactory` / `TrackRegistry` 透传 biome 元数据；
4. Terrain / Vegetation / GroundCover 真正消费 profile，且旧世界边界硬编码已清除；
5. 在无 DOM 的 Node 环境下实际构建三张图的 `BiomeScenery`，校验实例数、draw calls、几何/矩阵有限性、实例中心及雪峰全顶点离路净距、同 seed 确定性、未知风格回退与 `dispose()` 清理。

运行：

```bash
node tests/biome_differentiation.test.mjs
node tools/verify_tracks.mjs
npm run build
```

## 6. 视觉验收建议

截图时分别加载：

- `/?track=apex-grand`：看雪峰外圈、红白雪杆、灰蓝漂砾、雪线以上无草；
- `/?track=redwood-rally`：看 30m+ 巨杉板根/树冠、蕨类、倒木、伞菌与浓密深绿草色；
- `/?track=dune-canyon`：看平顶台地、石拱开口朝向、沙丘流动线、巨人柱/龙舌兰/枯灌木与浅金红岩；
- 三图对比时确认：无雪松林出现在沙漠、无巨杉出现在高原、无草甸花海出现在荒漠。
