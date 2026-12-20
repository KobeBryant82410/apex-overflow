# 赛道人群角色渲染 SOTA 对比与落地说明

> 负责人：crowd-artist ｜ 交付：`src/world/Crowd.js`（`createCrowd(terrain, opts)`）
> 查证方式：本轮用 WebFetch 实读 three.js 官方示例源码，用 WebSearch(deep) 查证 GPU Pro³ / GPU Gems 3 / 学术论文 / Digital Foundry 等一手资料。
> 用户原话触发点：**"边上人群的效果都是狗屎"**。本文解释根因、SOTA 解法、以及零外部资源约束下的实现。

---

## 1. 为什么原来的胶囊体小人一定"狗屎"

旧实现（`Terrain.js` 原 `_buildTrackFurniture`，约 822–898、990–1019 行）：`CapsuleGeometry` 身体 + `SphereGeometry` 头 + `ConeGeometry` 帽 + `BoxGeometry` 四肢，5 个 InstancedMesh，动画只是平移/绕 Z 轴硬转。四个致命问题：

1. **几何语义缺失**——Box 手臂/腿是直棱柱，没有关节、没有 taper、没有肩膀/肘/膝的体积过渡。远处是彩色方块，近处是彩色方块，永远看不出"人"。
2. **每部件不同纯色 + flatShading**——身体/头/帽/臂/腿各一坨饱和纯色，体积感不来自光照而来自色块边界（sota-researcher 在 `docs/SOTA_RENDERING.md` §1 已明确指出这正是"积木感"根因）。用户要的是收敛色板 + 统一 IBL/PBR，不是七彩方块。
3. **没有分层**——无头发（只有圆锥帽）、无袖子/裤腰/鞋的区分，头部是光球，比例也不满足人体 7.5 头身。
4. **动画是刚体位移**——挥手只是把 Box 绕 Z 轴转，肩关节不固定，看起来像风车/木偶；全身没有统一的欢呼节奏。

结论：不是"多边形不够"，而是**表现模型层级太低**。堆更多胶囊只会得到更多彩色胶囊。

---

## 2. SOTA 查证结论（带链接）

### 2.1 three.js 官方角色渲染管线（已实读源码）
- **官方骨骼动画混合示例**：https://threejs.org/examples/webgl_animation_skinning_blending.html
  源码：https://raw.githubusercontent.com/mrdoob/three.js/master/examples/webgl_animation_skinning_blending.html
  实读要点：`GLTFLoader` 加载 Mixamo 的 `Soldier.glb` → `model.traverse(o => o.isMesh && (o.castShadow = true))` → `AnimationMixer` 管理 idle/walk/run 三个 `AnimationAction` 并 `crossFadeTo`；`HemisphereLight(0xffffff,0x8d8d8d,3)` + `DirectionalLight(...,3)` 投影；`renderer.shadowMap.enabled = true`。
  **可迁移的结论**：角色必须有①统一光照/环境、②投影、③动画状态机（哪怕程序化）。我们保留 ①②，③ 用顶点着色器动画替代 GLB。
- **PBR + IBL 基线**：`docs/SOTA_RENDERING.md` §1 已实读 `PMREMGenerator.fromScene(new RoomEnvironment())`；本项目 `main.js` 已用 `createSkyEnvironment()` 设 `scene.environment`，`Crowd.js` 的 `MeshStandardMaterial` 自动接收统一 IBL（`envMapIntensity: 0.55`）——这是"去积木感"的关键，无需再传 envMap。
- **资产侧 SOTA（本项目因"无外部资源"约束不采用，仅记录）**：Ready Player Me（glTFast 加载定制头像）https://github.com/readyplayerme/rpm-unity-sdk-core ；Mixamo（自动绑定 + 动画库）https://www.mixamo.com/ ；预积分皮肤着色 Penner SIGGRAPH 2011 https://github.com/wingstone/PreintegratedSubsurfaceScattering ；Hair Mesh（Cem Yuksel，发丝存纹理、比存 10 万根少 ~100000×）http://cemyuksel.com/research/hairmesh_rendering/ 。

### 2.2 3A 赛车游戏赛道旁人群怎么做（deep 查证）
| 游戏 | 公开事实 | 来源 |
|---|---|---|
| Forza Motorsport (2023) | 官方宣称"数万名**完全动画的 3D 观众**"（前作 FM7 用 PNG 剪影被骂后改进）；Turn 10 GDC 2010 确认引擎用**实例化 + 分 LOD 流送**，人群与粒子同列 60fps 预算 | https://www.dsogaming.com/news/forza-motorsport-will-have-over-500-cars-20-environments-tens-of-thousands-of-fully-animated-3d-spectators/ |
| Gran Turismo 7 | 拍照模式实锤"少量扫描名人 + 大量极低模 3D + PNG 剪影"混排，近看是块状；官方称会欢呼/走动/看向镜头（近景有简单程序化动作） | https://www.glitched.online/the-people-in-gran-turismo-7-are-straight-out-of-a-nightmare |
| F1 / GRID（Codemasters EGO） | GRID 2008 单赛道最多 **40,000 名完整建模带动画观众**（吉尼斯收录）；F1 系列沿用 EGO，但未公开人群 LOD 细节 | https://www.vg247.com/2008/02/19/grid-dev-lead-reveals-codemasters-ego-engine-confirms-summer-2008-release-for-all-skus |
| 横向对比 | Digital Foundry：Forza 观众挥手走动明显更强、GT 观众较懒散但有影子 | https://www.digitalfoundry.net/articles/digitalfoundry-2023-gran-turismo-7-vs-forza-motorsport |

**提炼出的工业标准**：**近景少量高细节动画角色 + 远景大量 impostor/billboard + 实例化 + 分色块 + 随机相位/速度共享动画**。GT7 的教训正是"远景 imprecise 就别给自由相机凑近看"——我们的追尾相机不会贴到观众脸前，impostor 方案成立。

### 2.3 学术 / 工业实现范式（已查证一手章节）
- **GPU Pro³ 第 3 章《Optimized Stadium Crowd Rendering》（Alan Chambers, Crytek）**：
  https://annas-archive.org/md5/10229cc445cca0aac92aa0f1ebece997
  三阶段管线：①Atlas Rendering——离屏相机环绕角色预渲染**颜色 + 法线**到图集；按看台分 8 扇区、对角镜像复用，全场只需 4 个视角，PS3 上约 1ms；②Billboard Rendering——观众网格**每个顶点代表一个座位**，在 shader 里扩展成 view-plane aligned 四边形，数据含 billboard UV / AO UV / 4 分量颜色（密度、网格索引、颜色索引、队伍色）；③Deferred Phase——延迟着色保证 impostor 与场景光照一致。
  → **我们采用**：图集 + billboard + 每实例 tint（色块方阵）。法线/AO 阶段因本项目是 forward 管线而简化。
- **NVIDIA GPU Gems 3 第 2 章《Animated Crowd Rendering》（Bryan Dudash）**：
  https://developer.nvidia.com/gpugems/gpugems3/part-i-geometry/chapter-2-animated-crowd-rendering
  骨骼矩阵编码进纹理（VTF），`SV_InstanceID` 索引每实例参数，约 10,000 角色 @30fps 仅 **~13 draw call**；每帧 CPU 按实例分组 LOD 再 `DrawInstanced`。
  → **我们采用**：把动画从骨骼降到**顶点着色器程序化变形**（零骨骼纹理），但保留"每实例相位 + 每帧 LOD 分组 + 单批次绘制"的骨架。
- **Park & Han, "Fast Rendering of Large Crowds using GPU"（2008）**：https://dl.ifip.org/db/conf/iwec/icec2008/ParkH08.pdf
  LOD 分配与视锥剔除都搬到 GPU，CPU 只留仿真；近距多边形网格 / 远距 impostor 的混合即 Dobbyn 等的 Geopostors 路线。
  → **我们采用**：CPU 每帧按距离分 near/far 两组（270 人，成本可忽略），两组各 1 次实例化绘制。

---

## 3. `Crowd.js` 落地设计（与 SOTA 的对应关系）

### 3.1 近景（< 40m）：程序化高细节人体，1 个 draw call
- **人体比例**：身高 1.78m，头高 ≈0.239m → **7.46 头身**（Node 自检实测包围盒 1.793m）。基线自检见第 5 节。
- **分层几何**：`CapsuleGeometry`（躯干/四肢，平滑法线）+ `SphereGeometry`（头/发/手/骨盆）+ `CylinderGeometry`（颈）+ `BoxGeometry`（鞋）。部件按语义烘焙进**一个** `BufferGeometry`，每顶点带 `aPart / aSide / aPivot / aIsJersey`，实例带 `aPhase / aCheer / aSeed / aTint`。
- **头发**：顶部球冠 + 后脑勺加厚（`thetaLength=0.58π`），不是圆锥帽——一眼看得出头发/脸的区分。
- **动画（VAT 思路）**：`MeshStandardMaterial.onBeforeCompile` 在 `begin_vertex` 注入逐顶点变形——整体起伏、绕肩关节的双臂高举挥动（欢呼时 ~120°）、绕髋的交替踏步、点头、发梢风摆；共享 `uTime` uniform，每实例随机 `phase`，速度/强度微差。
- **材质**：全场统一 `MeshStandardMaterial{ roughness:0.82, metalness:0, envMapIntensity:0.55, vertexColors:true }`，自动吃 `scene.environment` 的 PMREM 天光；`castShadow = receiveShadow = true`。队服像素用 `aTint` 乘顶点白底，得到低饱和红/白/蓝方阵（色板 `0xb04747 / 0xe2dfd5 / 0x47668f`），与 `docs/ART_DIRECTION.md` 的环境色收敛。

### 3.2 远景（40–120m）：CanvasTexture impostor，1 个 draw call
- 预渲染 **4×4 图集 = 8 方位 × 2 姿态**（自然站立 / 高举欢呼），每格 128px。绘制含头发、脸、队服白底、裤、鞋、接地阴影；侧身自动压窄（模拟透视）。
- 每个 impostor 是一个 `PlaneGeometry` 实例：广告牌朝向相机（`atan2(camera.x-p.x, camera.z-p.z)`），图集单元 `aCell` 由"人物朝向 vs 相机方位"的相对角量化到 8 档，姿态由 `cheer` 与相位决定；`uMask` 图标记队服像素 → `diffuseColor *= mix(1, aTint, mask)`，与近景队服色完全一致。
- 材质 `MeshBasicMaterial{ alphaTest:0.45, side:DoubleSide, fog:true }`，走统一 ACESFilmic 输出，远景不投影（SOTA 亦对密集 billboard 省去逐片阴影以控 overdraw）。

### 3.3 整体感与节奏
- 位置复刻旧看台逻辑：`CHECKPOINTS` 双侧 × 3 排 × 6 列座位，按 `count`（默认 **270**）均匀抽样；站在护栏后看台台阶（`terrain.heightOnMesh(x,z)+0.35+row*0.55`），面朝赛道中心。
- 欢呼波浪：`cheer = base * (0.62 + 0.38*sin(t*1.5 - x*0.025 - z*0.025))`，沿赛道传播，整片看台此起彼伏，而非各自乱抖。

### 3.4 性能预算
| 项 | 数值 |
|---|---|
| draw call | **2**（近 1 + 远 1），远低于 <15 要求 |
| 人群数量 | 270（可调 `opts.count`） |
| 近景单体顶点 | 4638；近景同时最多约 45–70 人 → <33 万顶点/帧 |
| CPU/帧 | 270 次距离计算 + 实例矩阵写入，<0.1ms 量级 |
| LOD 阈值 | 近 <40m，远 40–120m，>120m 不绘制（`opts.nearDistance/farDistance` 可调） |
| 外部资源 | **零**（无 GLB/PNG 文件，全部程序化 + Canvas 烘焙） |

---

## 4. 集成接口（team-lead 接线用）

```js
import { createCrowd } from './world/Crowd.js';
const crowd = createCrowd(terrain, { count: 270 }); // opts 可省
scene.add(crowd.group);
// frame():
crowd.update(dt, camera.position);
// 卸载：
crowd.dispose();
```
返回 `{ group, update(dt, cameraPos), dispose(), count, nearCount, farCount }`。
`dispose()` 会移除 group 并释放 geometry/material/texture。`terrain` 只需提供 `heightOnMesh(x,z)`（真实 `Terrain` 实例天然满足）。

**注意**：接线时请停用 `Terrain._buildTrackFurniture` 内旧的人群 InstancedMesh（bodies/heads/hats/arms/legs）与 `_animateCrowd`；看台台阶 `stepMesh` 与护栏请保留——新人群站在同一坐标上。

---

## 5. 验证记录（本轮实测）
- `node --check src/world/Crowd.js` → 通过。
- `npm run build` → 通过（45 modules，产物正常）。
- Node + canvas mock 自检（不依赖浏览器）：
  - people=270；draw call（mesh 数）=2；
  - 近景几何顶点 4638；属性含 `aPart/aSide/aPivot/aIsJersey/aPhase/aCheer/aSeed/aTint`；
  - 人体高 1.793m（7.46 头身）；`near.castShadow=true`；
  - LOD：相机在起点附近时 near/far = 45/99；相机拉远到 (500,500) 时 0/0（正确剔除）。
- three.js r180 源码核对：`meshphysical` 顶点着色器含 `#include <common>/<color_vertex>/<begin_vertex>`；`meshbasic` 含 `#include <uv_vertex>/<map_fragment>`；`uv`/`vMapUv`/`vColor` 声明齐备，注入点合法，shader 可编译。

> 截图/最终画面验收由 team-lead 负责（按分工本角色不截图）。
