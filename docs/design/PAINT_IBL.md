# 车漆 IBL 与反射精调（PAINT_IBL.md）

调研：paint-specialist · 2026-12-19 · three.js **r180**（本地 `node_modules/three` 实测）
标注：【实测】= 官方源码/文档原文或本地源码；【推算】= 基于 PBR 物理模型的估算

## 0. 结论先行

1. 【实测】本项目用 `scene.environment` 且材质自身 `envMap === null`，r180 在 `WebGLRenderer.js:2501-2505` 把 `envMapIntensity` uniform **直接覆写为 `scene.environmentIntensity`（=0.75）**。因此 `CarModel.js` 中 paint 的 0.4、paintMatte 的 0.12、paintDark 的 0.8、glass 的 0.6 **目前全部不生效**，所有材质实际统一为 0.75。
2. 【实测】three.js 官方 car 示例用**全金属**车漆 `metalness=1.0 / roughness=0.5 / clearcoat=1.0 / clearcoatRoughness=0.03` + 户外 HDR，并非室内白光 IBL。
3. 建议：**本轮不切换 CarPaint.js**，先按 §4 调参；内嵌 shader 的 `totalEmissiveRadiance += ...` 注入违反能量守恒，下一轮再用 CarPaint.js 只替换 `paint`（保留 `paintMatte`）。

## 1. IBL 环境强度的物理依据

### 1.1 three.js 官方 car 示例
- URL：https://threejs.org/examples/webgl_materials_car.html
- 源码：https://raw.githubusercontent.com/mrdoob/three.js/master/examples/webgl_materials_car.html
- 【实测】`scene.environment = new HDRLoader().load('textures/equirectangular/venice_sunset_1k.hdr')` + `EquirectangularReflectionMapping`；`ACESFilmicToneMapping`，`toneMappingExposure = 0.85`。
- 【实测】`bodyMaterial = MeshPhysicalMaterial({ color:0xff0000, metalness:1.0, roughness:0.5, clearcoat:1.0, clearcoatRoughness:0.03 })`，**未设置 envMapIntensity**（默认 1）。
- 【实测】本地 `ShaderChunk/envmap_physical_pars_fragment.glsl.js:12,35`：`getIBLIrradiance`/`getIBLRadiance` 均乘 `envMapIntensity` → 它是同时缩放漫反射与镜面 IBL 的**全局线性标量**，1.0 为物理中性点。

### 1.2 Filament / Khronos PBR 规范
- Filament：https://google.github.io/filament/Filament.html
- Khronos：https://github.com/KhronosGroup/glTF/blob/main/extensions/2.0/Khronos/KHR_materials_clearcoat/README.md
- 【实测】Filament：`diffuseColor=(1-metallic)*baseColor`；`f0=0.16*reflectance²*(1-metallic)+baseColor*metallic`（默认 reflectance=0.5 → 电介质 F0=0.04）。clearcoat 为 IOR 1.5 电介质，`f0(1.5)=0.04`；合成 `color*((Fd+Fr)*(1-Fc)+Frc)` —— 清漆加入第二 lobe 的同时把基层能量按 `(1-Fc)` 衰减，**不凭空增能**。roughness 按平方重映射并 clamp 到 0.089。
- 【实测】KHR：`coated_material = mix(material, clearcoat_brdf, clearcoat*(0.04+0.96*(1-|V·Nc|)^5))`，ior 1.5。
- 【实测】两规范里**没有 envMapIntensity**（three.js 特有美术标量，非物理量）；metalness 决定 F0 与漫反射份额，环境贴图本身以亮度 cd/m² 提供辐亮度。
- 【推算】metalness 越高 → 颜色越依赖镜面 IBL（F0=baseColor），但**不会自动变亮**；提高 envMapIntensity 才是线性增亮，过曝风险随它单调上升。

### 1.3 三组参数（在 `scene.environmentIntensity=0.75` 下）
| 组 | metalness | roughness | clearcoat | clearcoatRoughness | 用途 |
|---|---|---|---|---|---|
| A 保守（现网） | 0.25 | 0.55 | 0.65 | 0.22 | 已根治过曝，但金属感偏弱 |
| **B 推荐** | **0.40** | **0.42** | **0.85** | **0.12** | 侧面增强金属漆+锐清漆，水平面仍用 paintMatte |
| C 官方激进 | 1.0 | 0.50 | 1.0 | 0.03 | 全金属镜面，仅在逐材质 envMapIntensity 生效且 ≤0.5 时用 |

## 2. 过曝的物理根源复盘

### 2.1 RoomEnvironment 为何烧白车顶
- 源码：https://raw.githubusercontent.com/mrdoob/three.js/master/examples/jsm/environments/RoomEnvironment.js
- 【实测】RoomEnvironment 内含 `PointLight(0xffffff, 900, 28, 2)`，一个 **+Y 顶灯** `createAreaLightMaterial(100)` 置于 `y=20`，另有 50/43/20/17 强度的多个面光。上半球几乎被高强度白光面铺满。
- 【实测】天空 PMREM（`SkyEnvironment.js` Preetham）：天顶是**中等亮度蓝色天空**，唯一极亮的太阳盘在 `sunElevation=34°`，不在正上方。水平车顶法线朝上，镜面反射方向指向天顶 → 采到的是柔和蓝天，而非白灯板；PMREM `fromScene(sky, 0.04, …)` 卷积再摊平窄亮斑。
- 【推算】过曝判据：令 `L_reflect ≈ L_env(反射半球均值) × F_eff × envMapIntensity`。ACES + exposure 0.9 下，线性辐亮度 ≳2 即接近白、≳1 已很亮。RoomEnvironment 上半球均值可 >10，即使清漆 F0=0.04 也达 0.3，叠加基层金属 F0 与顶灯 100 → 白板；天空 PMREM 上半球均值约 0.3–1.0，×0.04×0.75 ≈ 0.01–0.03 → 安全。
- 【推算】**实用判据**：① 看环境贴图上半球的平均线性亮度（可把 envMap 贴到粗糙度=车漆粗糙度的球上截图取峰值）；② 若 `L_env_avg × F_eff × envMapIntensity` 明显 >1 则危险；③ 优先用**分区材质**（水平面高 roughness / 低 metalness）而非压全局强度。这也解释了 v12 把水平面板改 `paintMatte(0.05/0.82)` 就根治 —— 真正起作用的是 roughness/metalness，不是被覆盖的 envMapIntensity=0.12。

### 2.2 内嵌 shader 的能量漏洞（独立过曝源）
- 【实测】`CarModel.js:125-134` 的 `injectCarPaint` 做 `diffuseColor.rgb += cpSpark*0.50` 与 `totalEmissiveRadiance += vec3(0.10,0.012,0.016)*cpFres*0.45` —— 这是**往漫反射/自发光里凭空加能量**，与 Filament/Khronos 的能量守恒背道而驰。它幅度小、平时不明显，但属于错误做法；CarPaint.js 明确规避（只抬 F0 且 clamp≤1，清漆只收窄反射锥不加光）。

## 3. CarPaint.js vs 内嵌 shader 的决策

读 `src/vehicle/CarPaint.js`（`injectCarPaint` @229-248）与 `CarModel.js`（@109-137）：
| 维度 | 内嵌（现用） | CarPaint.js（归档） |
|---|---|---|
| 能量守恒 | ✗ 自发光注入 | ✓ 只改 F0/粗糙度，clamp≤1 |
| flake LOD | ✗ 恒定满强度，远处闪烁 | ✓ `fwidth(vCpLocalPos)` 距离退化（Günther/P-NDF 统计退化） |
| 划痕 LOD | ✗ 无 | ✓ `fwidth` 淡出 |
| flop 双底色 | ✗ 无 | ✓ `pow(1-N·V,k)` 效应颜料 |
| 清漆规范 | 近似 | ✓ 依 KHR/Filament，仅收窄粗糙度 |
| livery 兼容 | `applyLivery` 改 `paint.map` | `createCarPaint({liveryTexture})` 置白底+map；但 flop 会染白条 |

**明确结论：值得迁移，但不在本轮切换。** 本轮先按 §4 调数值参数（风险最低，车顶已根治）；下一轮单独切 CarPaint.js。切换风险：① `onBeforeCompile` 是单属性，**必须整体替换 `injectCarPaint`，不可双重注入**；② 两套 `customProgramCacheKey`（`cpaint-v1` / `apex-car-paint-v2`）不同材质要保持一致避免程序缓存错配；③ CarPaint.js 自带 flake/clearcoat 法线，会覆盖现有 `roughnessMap: detail` 的观感；④ `flopStrength` 默认 0.18 会给 07 白条染色，建议降到 0.10；⑤ **只替换 `paint`，`paintMatte` 保持现状**（水平面仍需哑光防过曝）。步骤：换 `createCarPaint()` → 保留 `group.userData.paintMaterial` 供 `applyLivery` → 设 `flopStrength=0.10、flakeIntensity=0.35` → 对比截图 → 确认无双重编译。

## 4. 最终推荐参数表（天空 PMREM + exposure 0.9 + environmentIntensity 0.75）

> 【实测】因 §0.1，下表 `envMapIntensity` **当前不生效**；要让逐材质值生效，需在 main.js 显式 `material.envMap = skyEnv.texture`（届时 `refreshUniformsStandard` 才会采用 `material.envMapIntensity`），否则一律按 0.75 计算。本表已按 **0.75 有效强度**调好，可直接抄。

| 材质 | metalness | roughness | clearcoat | clearcoatRoughness | 其他 |
|---|---|---|---|---|---|
| `paint`（车身/带 livery） | **0.40** | **0.42** | **0.85** | **0.12** | envMapIntensity 0.5(备用)；normalScale (0.16,0.16)；clearcoatNormalScale (0.02,0.02)；保留 roughnessMap:detail |
| `paintMatte`（引擎盖/车顶/尾箱） | 0.05 | 0.82 | 0.15 | 0.50 | 保持不动（过曝防线） |
| `paintDark` | 0.50 | 0.42 | 0.80 | 0.08 | 保持 |
| `glass` | 0 | 0.16 | 0.55 | 0.16 | transmission 0.68 / ior 1.46，保持 |
| `chrome`/`rimMat` | 0.6 / 0.9 | 0.48 / 0.23 | 0.1 / — | — | 保持（金属反射靠 envMap） |

## 5. 来源清单

- three.js car 示例：https://threejs.org/examples/webgl_materials_car.html
- 示例源码：https://raw.githubusercontent.com/mrdoob/three.js/master/examples/webgl_materials_car.html
- MeshStandardMaterial 文档（envMapIntensity 定义）：https://threejs.org/docs/pages/MeshStandardMaterial.html
- Filament PBR：https://google.github.io/filament/Filament.html
- KHR_materials_clearcoat：https://github.com/KhronosGroup/glTF/blob/main/extensions/2.0/Khronos/KHR_materials_clearcoat/README.md
- RoomEnvironment 源码：https://raw.githubusercontent.com/mrdoob/three.js/master/examples/jsm/environments/RoomEnvironment.js
- 分层车漆论文：https://chrisoat.com/papers/Oat-Tatarchuk-Isidoro-Layered_Car_Paint_Shader_Print.pdf
- 本地实测：`src/renderers/WebGLRenderer.js:2501-2505`、`WebGLMaterials.js`、`envmap_physical_pars_fragment.glsl.js:12,35`
