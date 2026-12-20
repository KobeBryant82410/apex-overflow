# GitHub 生态景观与地貌渲染调研

> 调研时间：2026-12-19 UTC。目标不是“找模型直接搬”，而是沿着**成熟开源项目的实现路径**确认：植被怎样分层、远处怎样降载、荒漠/雪山/雨林怎样用不同几何语言区分，以及哪些资产因许可原因只能借方法、不能拷文件。
>
> 结论先行：本仓库新增地貌/地标几何、贴图、着色与落点算法除 MIT 的 `@dgreenheck/ez-tree`（经 `EzTreeKit.js` 用于真实枝干/叶片生成，许可见 `THIRD_PARTY_NOTICES.md`）外均为原创程序化实现。GPL 项目（SuperTuxKart、Stunt Rally 等）仅作机制对照，不复制其代码、模型、贴图、音频或赛道数据。

## 1. 抓取方法与可复核性

本轮环境里 `raw.githubusercontent.com` 被解析到 `0.0.0.0`，而 GitHub API 的匿名配额（60 次/小时）被并行任务共享；因此采用三层取证：

1. **仓库元数据**：通过 GitHub REST API `GET /repos/{owner}/{repo}` 核对 stars、forks、默认分支、最近 push、SPDX 许可。
2. **源码逐行阅读**：`dgreenheck/ez-tree` 通过 jsDelivr GitHub 镜像拉取 `main` 分支的 `src/lib/tree.js`（40,609 B）、`src/lib/branch.js`（787 B）；GitHub blob 页面显示其 commit 为 `dcf309bd86bd521083d9c70f01f2de45fdc7c457`。
3. **本地依赖对照**：本仓库 `node_modules/three`（0.180.0，MIT）源码与 `examples/jsm` 目录用于核对 `InstancedMesh`、`FogExp2`、`Sky`、`PMREMGenerator` 的实际能力，避免只根据博客转述。

GitHub 的 stars/forks 是抓取时刻快照，会随时间变化；许可与默认分支以仓库当前状态为准。

## 2. 仓库候选池（实测元数据）

| 仓库 | 抓取快照（stars / forks） | 许可 | 默认分支 / 最近 push | 本轮实际分析内容 | 采用决策 |
| --- | --- | --- | --- | --- | --- |
| [mrdoob/three.js](https://github.com/mrdoob/three.js) | 121,678 / 37,372 | MIT | `dev` / 2026-12-19 | 本地 r180 `InstancedMesh`、顶点色/材质、`FogExp2`、PMREM 天空环境管线 | 直接依赖（MIT）；用 InstancedMesh + 顶点色 + 材质粗糙度承载三套地貌 |
| [dgreenheck/ez-tree](https://github.com/dgreenheck/ez-tree) | 1,851 / 248 | MIT | `main` / 2026-07-16 | 实读 `src/lib/tree.js` 与 `branch.js`：骨架→网格、干/冠分离、LOD 阈值与滞回、叶片缩放补偿、风 uniform | 直接依赖 `@dgreenheck/ez-tree@^1.1.0`（MIT，离线）；`EzTreeKit.js` 用 `Pine Medium` / `Pine Large` 预设接入经典植被与无尽雪线/赤杉主树，输出真实分叉枝干 + 叶簇卡；本地原创扫掠几何保留为离线回退 |
| [stuntrally/stuntrally3](https://github.com/stuntrally/stuntrally3) | 237 / 37 | GPL-3.0 | `main` / 2026-12-18 | 拉力赛道环境分区与地形/路面语义的仓库级对照；与既有 `docs/OPEN_SOURCE_METHODS.md` 的 Stunt Rally 条目互证 | 仅作拉力场景方法参考；GPL 资产零引入 |
| [supertuxkart/stk-code](https://github.com/supertuxkart/stk-code) | 5,538 / 1,304 | GitHub 识别为 NOASSERTION（代码 GPL，素材各自许可） | `master` / 2026-12-11 | 作为街机竞速环境分区与道具密度基线；确认其“赛道主题 + 路侧物件”是显式数据驱动，而非单一滤镜 | 仅方法对照；不引入代码/素材 |
| [godotengine/godot-demo-projects](https://github.com/godotengine/godot-demo-projects) | 9,992 / 2,333 | MIT | `master` / 2026-12-11 | 以官方 3D demo 场景组织为参照，确认“一图一场景参数/资产包”优于在运行时堆叠全部生物群系 | 仅方法对照；本仓库用 `BiomeProfiles` 实现数据驱动 |
| [pmndrs/drei](https://github.com/pmndrs/drei) | 10,301 / 920 | MIT | `master` / 2026-12-08 | 评估 R3F 生态中的实例化/散射 helper 是否值得引入 | 不引入：纯 Three.js 项目，直接 `InstancedMesh` 更轻，避免 React 依赖 |
| [pmndrs/maath](https://github.com/pmndrs/maath) | 1,364 / 53 | MIT | `main` / 2026-12-16 | 评估随机分布/散射数学工具 | 不引入：落点需与赛道走廊、patch、看台排除圆耦合，自研 `OccupancyGrid` 更可控 |

### 排除项（避免把 404/错名写进结论）

- 探测 `supertuxkart/stk-assets`、`simondevyt/threejs-terrain`、`dgreenheck/threejs-procedural-trees` 均返回 404，未作为证据使用。
- `data.jsdelivr.com` 对超过 50 MB 的大仓库（如 SuperTuxKart）返回 403；大型仓库不做整包下载，防止把“抓取”变成拖慢工程的负担。

## 3. ez-tree 源码级拆解（方法层）

以下行号基于 jsDelivr 拉取的 `ez-tree_tree.js`（对应 `src/lib/tree.js`）：

- **层级骨架而非“一坨圆锥”**：`tree.js:9` 定义 `Tree extends THREE.Group`，生成阶段先建立骨骼（`branches` / `leaves`），再由 `#meshBranch` / `#meshLeaf` 转成几何；`branch.js:3` 的 `Branch` 保存 `origin`、`orientation`、`length`、`radius`、`sectionCount`、`segmentCount`、`level`。这证明成熟做法是**树冠与树干分层建模**。
- **默认 LOD 设计**（`tree.js:91-121`）：距离 `0 / 100 / 250` 三档，切档滞回 `hysteresis: 0.05`；文档注释写明 LOD1 约 40% 三角形、LOD2 约 20%：
  - LOD1：`sectionStride: 3`、`segmentFactor: 0.75`、`leafStride: 2`、`leafScale: 1.25`。
  - LOD2：`sectionStride: 6`、`segmentFactor: 0.4`、`leafStride: 2`、`leafScale: 1.3`、`billboard: Single`。
  - 注释明确否定把稀疏后的叶片放大 2 倍来“补满”树冠：`full coverage compensation ... reads as balloon leaves`。结论是**远距离宁可更稀、叶片保持自然尺寸**。
- **风动是一个共享 uniform**：`tree.js:41` 的 `update(elapsedTime)` 把时间传入材质；叶片/枝干无需每帧 CPU 改矩阵。
- **贴图透明区处理**：源码树中 `environment.js / clouds.js / grass.js / rocks.js / skybox.*` 分文件组织，说明“天空、云、草、石、树”分层装配；本仓库延续这种分层，但在 `BiomeProfiles` 中把每张图的参数集中为唯一事实源。

### 我们没有照搬什么

- 没有把 ez-tree 源码复制进自研模块，也没有抓取外部图片；通过 npm 直接依赖其 MIT 包，由 `EzTreeKit.js` 归一化并合批；`Trees.js`、`BiomeScenery.js` 与 `EndlessArtKit.js` 的原创几何/Canvas 贴图继续用于经典红杉、地表植被及无尽回退路径。
- 没有在其上叠加完整运行时骨骼/每树动态 LOD：本游戏是追尾视角，`EzTreeKit` 将枝干与叶片各自合成单变体几何后 `InstancedMesh` 合批（雪线/赤杉各 2 变体 = 4 个实例批），动效只更新共享风 uniform；继续上逐树 LOD 会增加 CPU 矩阵与材质切换成本。
- 主树叶片使用 `double` 叶片卡而非 `billboard: Single`：追尾相机会近距离扫过红杉与雪线，单面 billboard 在贴边时穿帮；EZ-Tree 叶片以 `alphaTest 0.3` + `alphaToCoverage` 作为不透明裁切材质，并用带同款风摆与 alpha-test 的自定义深度材质输出阴影。

## 4. 从调研到落地的映射

| 调研发现 | 工程决策 | 本仓库落点 | 可复核证据 |
| --- | --- | --- | --- |
| 树要拆树干/树冠，并控制叶片密度 | 无尽雪线/赤杉主树经 `EzTreeKit` 使用 EZ-Tree 真实主干/侧枝/叶簇（双变体合批）；经典红杉保留 6 瓣板根树干 + 分档叶卡原创实现 | `src/world/EzTreeKit.js`、`src/world/EndlessScenery.js`；`src/world/BiomeScenery.js`：`makeRedwoodTrunkGeometry`、`makeRedwoodCanopyGeometry` | `tests/ez_tree.test.mjs` 13/13、`tests/biome_differentiation.test.mjs` 44/44 |
| 远距离叶片不要过度放大 | 树冠卡片尺寸 3–6 m、每簇 2–3 张交叉卡，叶量/尺寸保持可读，不靠放大叶片补覆盖率 | `makeRedwoodCanopyGeometry` 的三层 `tiers` 参数 | 树冠单实例 ~208 三角形；与 40 株实例化后仍为 2 个材质批次 |
| 透明叶片要避免 mip 黑边 | 红杉/蕨类 Canvas 贴图统一执行透明区 RGB 回填（`bleedTransparent`），`alphaTest + alphaToCoverage` | `makeRedwoodCanopyAtlas`、`makeFernAtlas`、`bleedTransparent` | 与现有 `Trees.js` 的 bleed 方法一致；Node 下贴图工厂返回 `null`，材质仍安全构建 |
| 风动只需 uniform | 共享 `uTime`，树冠与蕨类共用 `patchWind`，`update(dt)` 只累加时间 | `buildRedwood` 的 `wind.uTime` | `BiomeScenery.update(dt)`；Node 测试验证可调用 |
| 实例化是低成本散射关键 | 每张图 4–8 个 `InstancedMesh`；落点用 `OccupancyGrid` + 赛道距离/patch/看台占位过滤 | `applyInstances`、`placeBatch`、`createTerrainSampler` | 4 / 7 / 8 draw calls；所有实例中心离路线 ≥ 13 m |
| 三张图应是不同资产包而非同一滤镜 | `BiomeProfiles` 定义地表、植被权重、地被、地标清单；`BiomeScenery` 按 style 分派三套完全不同的几何 | `src/world/BiomeProfiles.js`、`src/world/BiomeScenery.js`、三份 track 定义 | 三套 `biomeSignature` 两两不同；差异矩阵测试 40+ 项 |

## 5. Three.js r180 渲染方法核对

- **InstancedMesh**：批量写入 `instanceMatrix` 与 `instanceColor`；本仓库所有地标均使用 `InstancedMesh`，关闭动态矩阵每帧更新（生成后只更新共享风 uniform），单批 `frustumCulled=false` 以避免世界级实例包围球误剔除。
- **顶点色 + PBR**：雪峰、台地、石拱、巨人柱等用顶点色承载雪线/沉积层理/仙人掌纵棱，材质只保留粗糙度与金属度差异，不额外堆积 draw call。Redwood 树皮单独使用一张低对比木纹图，通过近白纹理 × 顶点色相乘避免“地图色二次变暗”。
- **天空与雾**：沿用项目已有 `CloudHdri` + `Environment` 的天空/雾系统；三张图已有 `weather: clear / overcast / sunset` 与 `groundPalette`，本工位只补齐地面/地标事实源，不重复实现天空。
- **低开销风摆**：复用 `Trees.js` 导出的 `patchWind`，向自定义深度材质也打补丁，保证阴影轮廓随叶片 alpha 形状而不是整张四边形。

## 6. 许可与安全边界

- 直接依赖为 MIT / Apache-2.0 / SIL OFL 资产与库（`three`、`@dgreenheck/ez-tree`、`@fontsource/*` 与 Apache-2.0 的 Rapier）；EZ-Tree 的 MIT 全文与贴图来源保留在根目录 `THIRD_PARTY_NOTICES.md`。
- GPL 仓库只做机制阅读与文档映射，没有复制 `.gd`/`.cpp`/`.blend`/贴图/模型；若未来要直接引入任何 GPL 资产，必须先单独做许可审查。
- 所有新代码在模块顶层不访问 `document`/`window`；Canvas 贴图仅在浏览器构建阶段按需创建，因此 Node 测试与静态工具链可安全 import。

## 7. 本轮调研局限

- GitHub 匿名 API 配额有限，未对每个候选仓库做全仓库 clone；大型仓库仅核对元数据与既有方法映射。
- `ez-tree` 的 LOD 阈值与树叶缩放针对其 demo 的建模单位和视距；本游戏直接使用其枝干/叶片生成与贴图，但没有照抄 `100/250` 的运行时距离阈值，而是按章节在构建期合成双变体后实例化。
- 真正的画面验收仍应在浏览器中逐图检查视野与帧率；`tests/biome_differentiation.test.mjs` 覆盖的是数量、离路净距、几何有限性、确定性与清理。
