# SOTA 渲染技术调研（Three.js 赛车游戏）

> 调研方式：本轮用 WebFetch/WebSearch 实际联网查证。**【实测】**=本轮打开页面确认；**【间接】**=搜索结果摘要/第三方转述，未逐行读源码。项目基线：three `^0.180.0`，已有 PMREMGenerator+RoomEnvironment IBL、EffectComposer+ACESFilmic。
> 核心判断：当前"像狗屎"的根因不是几何不够多，而是**光照/材质模型层级太低**——天空是手绘 CanvasTexture、植被是几何团块、车漆高光靠 emissive 硬怼。SOTA 的差距全在"物理正确的着色 + 分层 + 真实环境光"，而非多边形数量。

## 1. 人物 / 角色渲染 SOTA

**查证来源**
- 【实测】three.js 官方骨骼动画示例 `webgl_animation_skinning_blending`：SkinnedMesh + Skeleton + AnimationMixer 交叉淡入淡出（Mixamo 模型）。https://github.com/mrdoob/three.js/blob/master/examples/webgl_animation_skinning_blending.html
- 【实测】Ready Player Me Unity SDK Core：glTFast 加载 glTF 头像、创建/定制/加载 API。https://github.com/readyplayerme/rpm-unity-sdk-core
- 【实测】three.js PBR+IBL 角色管线基线（本项目已具备 PMREM）：`PMREMGenerator.fromScene(new RoomEnvironment())`。https://github.com/mrdoob/three.js/blob/master/examples/webgl_materials_physical_clearcoat.html
- 【实测】预积分皮肤着色（Pre-Integrated Skin Shading, Penner SIGGRAPH 2011）：LUT 以 `(N·L, curvature)` 采样，仅 2 次贴图采样模拟次表面散射。开源实现 wingstone/PreintegratedSubsurfaceScattering（MIT）：https://github.com/wingstone/PreintegratedSubsurfaceScattering ；Orillusion SkinMaterial（Burley 归一化偶极 LUT）：https://www.orillusion.com/en/api/classes/SkinMaterial.html
- 【实测】SIGGRAPH 2023/2024 Hair Meshes（Cem Yuksel 等）：发丝在 hair mesh 内 GPU 实时生成，发丝数据存为纹理借硬件滤波，比存 10 万根发丝少 ~100000× 存储，含 WebGL 手机版实现。http://cemyuksel.com/research/hairmesh_rendering/ ；https://blog.siggraph.org/?p=18766/
- 【间接】CC0 绑定角色（78 骨、内嵌 2K PBR、GLB 直接喂 GLTFLoader+AnimationMixer）：founden-bot/free-rigged-game-characters。

**为什么比"五颜六色积木"好**：积木感来自①每个部件不同纯色、②无统一环境反射、③法线硬。SOTA 靠**统一 IBL + 收敛色板 + PBR + 平滑法线**让体积感来自光照而非色块。

**落地骨架（观众/车手，零外部资源时）**
```js
// A. 有外部 GLB：GLTFLoader + 统一 IBL + AnimationMixer
const env = pmrem.fromScene(new RoomEnvironment(), 0.04).texture;
gltf.scene.traverse(o => { if (o.isSkinnedMesh) {
  o.material.envMap = env; o.material.envMapIntensity = 0.6; // 统一反射=去积木感
  o.castShadow = true; o.receiveShadow = true;
  o.material.onBeforeCompile = s => { /* 注入预积分 SSS：LUT(NdotL,curvature) */ };
}});
const mixer = new THREE.AnimationMixer(gltf.scene);
mixer.clipAction(gltf.animations[0]).play();
// B. 完全程序化观众：胶囊/车削体 + 统一 skinMat（同一 MeshStandardMaterial，
//    收敛到 3~4 个低饱和色），靠 IBL 与阴影产生体积；身体部件用 roundLathe 而非 Box。
//    关键：所有部件共享同一 material 实例 + computeVertexNormals + 少量倒角。
```

## 2. 环境 / 天空 / 植被 SOTA

**查证来源**
- 【实测】three.js `Sky.js`：Preetham "A Practical Analytic Model for Daylight"，BoxGeometry+ShaderMaterial(BackSide)，uniforms `rayleigh/mieCoefficient/mieDirectionalG/sunPosition`，噪声云纹理 GPU 烘焙进 WebGLRenderTarget；WebGPU 用 SkyMesh。https://github.com/mrdoob/three.js/blob/dev/examples/jsm/objects/Sky.js ；示例 https://threejs.org/examples/#webgl_shaders_sky
- 【实测】Hosek-Wilkie / Preetham 解析散射 shader 移植（含 Rayleigh/Mie 相位函数、程序噪声）：ArnCarveris/toybox `sky_common.hlsli`。https://github.com/ArnCarveris/toybox/blob/main/include/sky_common.hlsli
- 【实测】leoawen/volumetric-clouds（MIT）：程序 3D 纹理烘焙 + 体积 raymarching + PBR 光照 + 场景遮挡 + God Rays。https://github.com/leoawen/volumetric-clouds
- 【间接】leoawen/volumetric_cloud_atmosphere_scattering（MIT）：行星级 Rayleigh/Mie + 体积云 raymarching + TAA + 浮动原点。https://github.com/leoawen/volumetric_cloud_atmosphere_scattering
- 【间接】FarazzShaikh/three-volumetric-clouds（125★）：复刻 Guerrilla Games "Nubis, Evolved"——Perlin-Worley 3D 纹理、envelope erosion、自适应采样、多重散射+各向异性相位。https://github.com/FarazzShaikh/three-volumetric-clouds
- 【实测】ProfRino/tideline（MIT）：单 HTML，物理天空（改编自 three.js Sky）+ raymarch 积雨云（自阴影、银边）、四档自适应质量。https://github.com/ProfRino/tideline
- 【实测】SkyeShark/SeedThree（MIT, WebGPU）：LOD0→LOD1→烘焙枝卡 LOD2→**多视角 impostor**（144 方向半球八面体采样、按像素加权三视图、深度校正视差）；叶片卡片 Barré-Brisebois 背光透射 SSS；覆盖率守恒 mip 链防远景变黑；Web Worker 异步烘焙。https://github.com/SkyeShark/SeedThree
- 【实测】SamG-Coder/ProcThreeTree（MIT）：131 物种、10 万株森林、程序 PBR、LOD/meshlet/相机相对 impostor、`tree.updateWind(t,0.5)`。https://github.com/SamG-Coder/ProcThreeTree

**为什么强于 CanvasTexture 渐变穹顶**：手绘贴图是固定像素，太阳方位/仰角与散射解耦，云是 2D 圆斑无自阴影无银边、无视差。解析散射是**逐像素按视线方向计算**（天顶蓝、地平线米氏前向散射增亮），云是 3D 密度场 raymarch（有厚度、透光、银边、投影），随太阳真实联动。

**落地骨架**
```js
// 天空：用官方 Sky 替换 CanvasTexture 穹顶（注意本管线 tonemapped:false，
// Sky 需独立 ShaderMaterial；可在 RenderPass 前渲染或调 exposure 匹配）
import { Sky } from 'three/addons/objects/Sky.js';
const sky = new Sky(); sky.scale.setScalar(10000); scene.add(sky);
const u = sky.material.uniforms;
u.turbidity.value = 3; u.rayleigh.value = 2; u.mieCoefficient.value = 0.005;
u.mieDirectionalG.value = 0.8; u.sunPosition.value.copy(sunDir); // 与天气预设联动
// 云：全屏 quad + raymarch，3D noise（Perlin-Worley）烘焙进 Data3DTexture，
// 沿视线步进累积 transmittance，太阳方向做光源 march 求自阴影（见 leoawen/volumetric-clouds）。
// 植被：把 IcosahedronGeometry 叶团 → alpha-tested 叶片卡片 + 覆盖率守恒 mip；
//       远景 >92m 用 impostor quad 替代 farGeo；保留现有 aSway 风摆。
```

## 3. 车辆渲染 SOTA

**查证来源**
- 【实测】Faraz-Portfolio/demo-2025-car-paint（57★）：扩展 MeshPhysicalMaterial——**3D Voronoi 噪声**同时扰动 roughness/metalness 做金属闪片、按视角调制闪片色做 fresnel、**PSRD 噪声扰动清漆法线**做"橘皮"。https://github.com/Faraz-Portfolio/demo-2025-car-paint
- 【实测】three.js 官方车模示例 `webgl_materials_car`：车漆 `MeshPhysicalMaterial{metalness:1, roughness:0.5, clearcoat:1, clearcoatRoughness:0.03}` + HDRLoader 环境 + ACESFilmic exposure 0.85 + 平面 AO 接触阴影贴片。https://github.com/mrdoob/three.js/blob/master/examples/webgl_materials_car.html
- 【实测】three.js `FlakesTexture.js`：512² 画布 4000 个随机倾斜闪片作 normalMap，`normalScale(0.15,0.15)`、repeat(10,6)、anisotropy 16。https://github.com/mrdoob/three.js/blob/master/examples/webgl_materials_physical_clearcoat.html
- 【实测】Khronos glTF `KHR_materials_clearcoat`（车漆分层 BRDF 的交换标准）。https://github.com/KhronosGroup/glTF/blob/main/extensions/2.0/Khronos/KHR_materials_clearcoat/README.md

**为什么强于当前**：当前 `injectCarPaint` 用 emissive 硬加闪片（`totalEmissiveRadiance += …`），俯视强光下与 IBL 叠加必然过曝；且闪片是 hash 白噪声、非视角相关的 3D Voronoi。SOTA 是**基底金属层 + 清漆层双层 BRDF + 真实 HDR IBL**，高光由物理反射产生、可被 ACESFilmic 正确压缩。

**落地骨架**
```js
const paint = new THREE.MeshPhysicalMaterial({
  color: 0x7a1620, metalness: 0.9, roughness: 0.5,
  clearcoat: 1.0, clearcoatRoughness: 0.03,            // 官方值，别用 0.65/0.22
  normalMap: flakesCanvas, normalScale: new THREE.Vector2(0.15,0.15),
  envMap: pmremEnv, envMapIntensity: 0.7,              // 依赖真实 IBL，不靠 emissive
});
// 去掉 injectCarPaint 的 emissive 累加；闪片随视角：
// onBeforeCompile 中按 dot(N,V) 调制 flake 亮度（fresnel），清漆法线用 PSRD 微扰。
// 防俯视过曝：exposure≈0.85 + envMapIntensity↑但 clearcoatRoughness 保持低；
// 接触阴影用 MultiplyBlending 的 AO 贴片（官方做法），别抬 emissive。
```

## 4. 落地清单（按影响排序）

| # | 模块 | 当前做法 | SOTA 做法 | 具体改造步骤 |
|---|------|----------|-----------|--------------|
| P0-1 | Environment.js 天空 | CanvasTexture 手绘渐变+2D 圆斑云 | Preetham 解析散射 + 体积云 raymarch | 引入 `Sky.js`，sunPosition 绑天气；云改全屏 raymarch；保留 Canvas 作低端兜底 |
| P0-2 | CarModel.js 车漆 | emissive 硬加闪片、clearcoat0.65 | 双层 BRDF + flake normal + 真 IBL，无 emissive | 采用官方参数，删 `injectCarPaint` emissive 段，闪片改视角相关 |
| P1-3 | 全局光照 IBL | RoomEnvironment + 反复调 environmentIntensity 压过曝 | 与天空一致的方向性 HDR 环境（PMREM 烘焙 Sky） | 用 Sky  renderTarget 生成 env 替 RoomEnvironment，统一强度，根治"奶白" |
| P1-4 | Vegetation.js 叶冠 | Icosahedron 团块 + flatShading | alpha-tested 叶卡 + 覆盖率 mip + impostor + 背光 SSS | 团块→叶卡；>92m impostor quad；叶片加 Barré-Brisebois 透射 |
| P2-5 | SkyMountains.js 云 | 实例化 plane + 圆斑贴图 | raymarch 自阴影/银边积云 | 复用 P0-1 体积云，删 2D plane 堆叠 |
| P2-6 | 角色（新增） | 无 | SkinnedMesh+GLB+PBR+IBL，程序化兜底低饱和统一材质 | 车手/观众用统一 material + 平滑法线 + IBL；有资源则 GLTFLoader+AnimationMixer |
| P3-7 | 皮肤/毛发（可选） | 无 | 预积分 SSS LUT + Hair Mesh | 仅近景车手：2 次采样 LUT；头发远景用卡片、近景再上 hair mesh |

> 优先级逻辑：先修"光从哪来"（天空+IBL+车漆），再修"物体表面怎么响应光"（叶卡/角色），最后堆细节（皮肤/毛发）。当前团队在几何细节上已投入很多，但 P0-1/P0-2 不修，细节再多也会被错误光照抹平。
