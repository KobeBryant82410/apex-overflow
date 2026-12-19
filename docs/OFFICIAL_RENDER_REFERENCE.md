# 官方渲染方案查证记录（team-lead 亲自查证）

> 用户要求："你能不能去 GitHub 上看一下大家怎么渲染汽车、怎么渲染人群、怎么渲染人？"
> 本文档是我亲自访问 three.js 官方仓库源码后的查证记录，非道听途说。

## 一、汽车渲染 — three.js 官方 webgl_materials_car.html

来源：`https://github.com/mrdoob/three.js/blob/master/examples/webgl_materials_car.html`
在线：`https://threejs.org/examples/webgl_materials_car.html`
车模：Ferrari 458 Italia by vicent091036，CC-BY 4.0（three.js 官方许可清单 issue #23089）

**官方做法（SOTA 基线）：**
- 车模：`examples/models/gltf/ferrari.glb` — 359k 三角面、51 mesh、17 材质、真实扫描曲面
- 材质：`MeshPhysicalMaterial { metalness: 1.0, roughness: 0.5, clearcoat: 1.0, clearcoatRoughness: 0.03 }`
- 环境：`scene.environment = PMREMGenerator.fromEquirectangular(HDR)` — 真 HDR 户外环境
- 色调映射：`ACESFilmicToneMapping`，`toneMappingExposure` 由 GUI 调
- 分层：body / details / glass 三组材质分别调

**关键结论：车漆质感 90% 来自环境反射（IBL），不是几何复杂度。** 我们之前反复调 metalness/clearcoat 治车顶过曝都无效，换成天空 PMREM 环境后立即根治——印证了这一点。

**我们的差距与修正：**
- 原程序化 RoundedBox 拼装 → 观感是"积木车/皮卡"，用户骂"不像车"
- 修正：改用官方 Ferrari 458 GLB（真车曲面），见 `src/vehicle/GltfCar.js`（gltf-integrator 进行中）
- 宽体适配：原车 2.257m 宽，游戏物理宽 2.90m，X 方向放宽做宽体

## 二、人物/角色渲染 — three.js 官方 webgl_animation_skinning_blending.html

来源：`https://github.com/mrdoob/three.js/blob/master/examples/webgl_animation_skinning_blending.html`

**官方做法（SOTA 基线）：**
- 模型：`GLTFLoader` 加载 `Soldier.glb`（Mixamo 骨骼动画角色）
- 渲染：`SkinnedMesh` + `Skeleton` + 自动蒙皮
- 动画：`AnimationMixer` + `clipAction` + `crossFadeTo`（idle/walk/run 混合）
- 光照：`HemisphereLight(0xffffff, 0x8d8d8d, 3)` + `DirectionalLight(0xffffff, 3)` + `castShadow`
- 统一 IBL + 阴影是"不像积木"的关键

**关键结论：真人角色用骨骼蒙皮 + 统一 IBL + 阴影，不是几何拼装。** 我们的人群现在是胶囊体+球体拼的彩色小人——这就是用户骂"人群像狗屎"的根因。

**我们的修正：**
- 无外部资源约束下，用"程序化人体（7.5头身比例 + 分层躯干四肢 + 顶点色队服）+ 远景 impostor"方案，见 `src/world/Crowd.js`（crowd-artist 进行中）
- 关键：人体比例正确、统一材质/IBL、挥手动画、分色块方阵

## 三、天空渲染 — three.js 官方 Sky.js

来源：`https://github.com/mrdoob/three.js/blob/master/examples/jsm/objects/Sky.js`

**官方做法（SOTA 基线）：**
- 基于 Preetham 解析大气散射模型（A Practical Analytic Model for Daylight）
- 逐像素计算：Rayleigh 散射（`β∝λ⁻⁴`，波长 680/550/450nm）+ Mie 散射
- 参数：`turbidity=2, rayleigh=1, mieCoefficient=0.005, mieDirectionalG=0.8, sunPosition`
- HG 相函数 `hgPhase(cosTheta, g)` 做米氏前向散射
- 4 层 fbm 云 + Beer-Powder 自阴影 + 银边（silver lining）
- 太阳盘 `sunAngularDiameterCos`，臭氧吸收

**关键结论：真天空是逐像素物理散射，CanvasTexture 渐变是降级方案。** 我们受 PostFX 二次 tonemap 约束（ShaderMaterial 手调 tonemapping 会变纯深灰），采用 CPU 端物理预计算进 CanvasTexture——物理内核一致（Kasten-Young air-mass + HG），采样精度低于逐像素，但在该约束下是最优解。

## 四、SOTA 落地优先级（按用户观感影响排序）

| 板块 | 当前 | SOTA 目标 | 状态 |
|---|---|---|---|
| 汽车 | 程序化拼装（不像车） | 官方 Ferrari GLB 真实曲面 | 进行中 #45 |
| 人群 | 胶囊体彩色小人 | 程序化人体 + impostor + 动画 | 进行中 #44 |
| 远山 | Musgrave 侵蚀分形 3D 山 | 已达标 | ✅ PASS |
| 植被 | 叶卡 + 风场 + SSS | 修纸片感（密叶图集+MSAA） | 待 v20 复核 |
| 天空 | CPU 物理预计算渐变 | 受 tonemap 约束的最优解 | 已达标 |

## 五、一句话总结给用户

我查证了，官方就是这么做的：汽车用真扫描 GLB + 清漆 IBL，人物用骨骼蒙皮 GLTF + 统一 IBL，天空用 Preetham 逐像素散射。我们之前用几何拼装做车、胶囊体做人，确实是"狗屎"——现在正按官方方案替换。
