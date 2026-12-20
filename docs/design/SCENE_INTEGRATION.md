# 车—赛道—环境—天空 整体化渲染整合（SceneIntegration）

> 目标：解决用户反馈「车的效果非常好，但和环境好像脱节、脱离了」。
> 实现：`src/render/SceneIntegration.js`（自包含，仅依赖 three，不 import 其它项目模块）。

---

## 1. SOTA 依据（搬运已有成熟方案，非从零发明）

本方案的每一项都能对应到 three.js 官方示例 / 官方文档里的成熟做法，由 team-lead 亲自查证：

| 做法 | 来源 | 官方原话/要点 |
|---|---|---|
| ① 反射天空 = 可见天空（同一个环境源） | [three.js `webgl_materials_car.html`](https://github.com/mrdoob/three.js/blob/r180/examples/webgl_materials_car.html) | 官方车示例用 `RGBELoader` 加载 **venice_sunset_1k.hdr**，`scene.environment = scene.background = hdr`，车漆反射的天空与玩家头顶看到的天空天然是同一张。 |
| ② 车底接触阴影贴图 | 同上官方示例（`textures/car/ferrari_ao.png`） | 一张 AO 贴图贴在车底 `PlaneGeometry`，材质 `MeshBasicMaterial` + `MultiplyBlending` + `toneMapped:false` + `renderOrder=2`，让车「坐」在地上而非悬浮。 |
| ③ 局部反射探针（CubeCamera） | [`CubeCamera`](https://github.com/mrdoob/three.js/blob/r180/src/cameras/CubeCamera.js) / [官方文档](https://threejs.org/docs/#api/en/cameras/CubeCamera)；社区 codenow.wiki 反射探针教程同原理 | 在目标位置用 `CubeCamera` 拍一张包含地面/周围物体的立方体环境，`PMREMGenerator.fromCubemap()` 后赋给材质反射，使物体反射到脚下地面颜色，融入场景。 |

**关键 API 事实（我在 three r180 源码逐条核对过）：**
- `PMREMGenerator.fromEquirectangular(tex, rt)` / `fromCubemap(tex, rt)` 第二个参数是**可复用的 renderTarget**（`PMREMGenerator.js:261-285`）。复用它 → PMREM 纹理引用稳定，材质无需反复 `needsUpdate` 重编译。
- `CubeCamera.update(renderer, scene)` 做 6 次 `renderer.render` 到 offscreen RT（`CubeCamera.js:178-235`），结束后恢复原 renderTarget。
- `WebGLRenderer` 对**渲染到 RT** 的场景自动禁用 tone mapping（`WebGLRenderer.js:2197-2203`：只有 `_currentRenderTarget === null` 才用 `renderer.toneMapping`）。因此 PMREM/探针不会二次 tonemap，主管线仍由 `OutputPass` 唯一 tonemap。
- r180 中 `scene.environment` 存在会覆盖 `envMap===null` 材质的 `envMapIntensity`（这正是 `GltfCar.js:100-102` 注释提到的坑）。要让局部探针生效，必须**显式** `material.envMap = probeTexture`（见 §3.3）。

---

## 2. 当前脱节的四条具体根因

| # | 根因 | 代码定位 | 后果 |
|---|---|---|---|
| 1 | **两套天空源，反射 ≠ 可见** | `SkyEnvironment.js:11-47` 用固定 `sunElevation:34 / sunAzimuth:150` 的 Preetham 天空生成 PMREM → `main.js:45-46` 设为 `scene.environment`；而玩家看到的天空是 `Environment.js:364-378` 的 `CanvasTexture` 天空球，随天气变化（`Environment.js:597-601`）。两者毫无同步。 | 车漆反射的是「另一片天空」——脱节的根本原因。官方示例是「同一个 HDR 同时给 environment 和 background」。 |
| 2 | **车底无接触阴影** | `GltfCar.js:183-190` 只设置了 `castShadow/receiveShadow`（方向光投影），没有官方 `ferrari_ao.png` 那种贴地 AO 平面。 | 车像悬浮在地面上，尤其静止/近距离时明显。 |
| 3 | **车漆只反射天空，不反射地面** | `GltfCar.js:103-117` 车身/镀铬/玻璃材质的 `envMap` 均为 `null`，只能走 `scene.environment`（纯天空 PMREM），不含赛道/地面暖色。 | 车与地面缺少光线往来的「接触感」，像贴纸浮在场景上。 |
| 4 | **天气切换时反射源不更新** | `main.js:128-129` 只把 `setBackground` 包装去同步远山主题；天气切换（`setWeather`）从不触碰 `scene.environment`。 | 黄昏/夜晚/浓雾下，天空与车反射完全错乱（车永远反射固定晴天），动态脱节。 |

> 补充：`Environment.js:589` 每帧把 `scene.environmentIntensity` 设为天气对应值（0.16~0.55），但环境**贴图本身**从不随天气换——这是根因 1/4 的直接机制。

---

## 3. 整合方案（四件事对应 §2 四条根因）

### 3.1 A — 统一环境反射源 `syncEnvironmentToSky()`
从场景中找到 `Environment.js` 生成的天空穹顶贴图（特征：`MeshBasicMaterial` + `isCanvasTexture` + `BackSide` + `renderOrder=-100`），用 `PMREMGenerator.fromEquirectangular()` 生成 `scene.environment`。这样**车反射的天空就是玩家看到的同一张天空贴图**，等价于官方「同一 HDR」做法（本地用 LDR CanvasTexture，代价是高光动态范围略低，但换来 100% 视觉一致，且规避二次 tonemap）。

- 天空穹顶由 `Environment.js` 在初始化时加入场景，本模块有**延迟发现机制**：`update()` 里若尚未拿到贴图，每 0.5s 重试一次，因此对创建顺序不敏感。
- 由于 `Environment.js:590-591` 每帧把 `scene.background` 覆盖成天顶色，`update()` 里的 `guardBackground()` 会把它还原为同一张贴图（玩家肉眼看到的天空由 skyDome mesh 承载，background 仅兜底，故还原无可见闪烁）。
- **始终复用同一个 PMREM RT**，`scene.environment` 纹理引用稳定。

### 3.2 B — 接触阴影
程序化生成一张椭圆软阴影 `CanvasTexture`（白底 + 中心黑径向渐变；**白底是关键**，因为 `MultiplyBlending` 的恒等元是白色），贴一个 `PlaneGeometry` 在车底：
- `blending: THREE.MultiplyBlending`
- `toneMapped: false`（避免二次 tonemap 把地面压成深灰）
- `renderOrder = 2`、`depthWrite: false`、`fog: false`
- 随车位置移动（`updateShadow`），并按太阳水平方向旋转平面，让椭圆长轴沿背光方向拉长，形成方向感。
- 高度 = 地面 + 0.012m（来自 `opts.getGroundY(x,z)` → `opts.groundY` → 包围盒车底偏移 的优先级回退），避免 z-fighting。

### 3.3 C — 局部反射探针
用 `CubeCamera(0.3, 2000, WebGLCubeRenderTarget(256))` 在车位置烘焙一次环境：
- 烘焙前**隐藏车身 group 与阴影平面**（避免自反射），并临时把天空穹顶移到探针位置（6 面都采到正确天空中心），结束后恢复。
- `PMREMGenerator.fromCubemap(cubeRT.texture, probeRT)` 预过滤，复用 RT。
- 遍历 `carGroup` 找材质（名字含 `Body_Color`/`paint`，或 `metalness>0.3`，另含 `transmission>0` 玻璃、`clearcoat>0.3` 车漆），**显式赋 `material.envMap = probeRT.texture`**（r180 必需，见 §1），使车漆反射到赛道/地面暖色。
- **只在初始化 + 天气切换时重拍**，绝不每帧重拍（CubeCamera 是 6 次全场景渲染）。可选 `reprobeDistance>0` 让车移动较远后补拍一次。
- `probeFar=2000` 必须大于天空穹顶半径 760，否则探针拍不到天空。

### 3.4 D — 地面色溢
由 §3.3 的探针自然获得：探针捕获了车周围的赛道与地面颜色，PMREM 后成为车漆反射的一部分——车底部会反射到地面暖色。不额外增加光源（ HemisphereLight 的 `groundColor` 已由 `Environment.js` 设为暖色，无需重复）。

---

## 4. 集成接线方式（由 team-lead 在 `main.js` 执行，本任务不改 main.js）

```js
// (0) 顶部 import
import { createSceneIntegration } from './render/SceneIntegration.js';

// (1) 在创建 envManager 之后创建整合器（天空穹顶此时已在 scene 中；
//     即便稍早创建也有延迟发现机制兜底）
let sceneIntegration = null;
try {
  sceneIntegration = createSceneIntegration(renderer, scene, {
    sun,                                             // 决定接触阴影拉长方向（也可传 sunDir）
    getGroundY: (x, z) => terrain.heightOnMesh(x, z), // 阴影精确贴地
    // probeEnvIntensity: 0.5,                        // 可选：显式 envMap 后的反射强度调优
  });
  sceneIntegration.setupCar(car.group || car);       // GLTF 车传 car.group；程序化车传本体
} catch (e) { console.warn('scene integration skipped', e); }

// (2) 天气切换接线：WeatherPanel 调用 envManager?.setWeather?.(id)
//     （WeatherPanel.js:109），因此包装 setWeather 即可拦截（同 main.js 现有的 setBackground 包装）
const origSetWeather = envManager.setWeather.bind(envManager);
envManager.setWeather = (id) => {
  origSetWeather(id);
  sceneIntegration?.setWeather(id);                   // 触发天空/探针重拍（两次，覆盖 lerp 过渡）
};

// (3) frame() 内，在 envManager?.update(...) 之后、fx.render(...) 之前：
sceneIntegration?.update(dt, vehicle.position, camera.position);

// (4) window.__game 暴露（方便验收调试）
window.__game.sceneIntegration = sceneIntegration;
```

> 接线顺序说明：`update()` 建议在 `envManager.update()` **之后**调用——这样 `guardBackground()` 能在 Environment 覆盖 background 之后还原；不过真正关键的 `scene.environment`（PMREM）不受 Environment 覆盖影响，即便顺序颠倒，反射依然正确。
> `setWeather()` 采用 `[0.35s, 1.4s]` 两次重拍计划覆盖 Environment 的 lerp 过渡（时间常数约 0.4s），过渡中与过渡后各拍一次。

---

## 5. API

```js
createSceneIntegration(renderer, scene, opts) => {
  setupCar(carGroup),           // carGroup: THREE.Group 或 {group}; 找材质 + 建接触阴影
  syncEnvironmentToSky(),       // 手动重同步反射天空（天气/背景切换后可主动调用）
  update(dt, carPos, cameraPos),// 每帧：阴影跟随 + 背景守卫 + 待办重拍 + 可选位移重拍
  setWeather(id),               // 天气切换：安排天空/探针重拍
  dispose(),                    // 释放 RT/贴图/阴影平面，恢复材质 envMap
  getDebugInfo(),               // 只读调试状态
}
```

`opts`（除上述外）：`probeSize`(默认256)、`probeNear/Far`(0.3/2000)、`reprobeDistance`(默认0)、`shadowSize`({x:3.6,z:5.8})、`shadowTexSize`(256)、`shadowOpacity`(1)、`shadowYOffset`(0.012)、`skyTexture`(显式天空贴图)、`reprobeSchedule`([0.35,1.4])、`probeEnvIntensity`(可选)。

---

## 6. 验证与已知边界

- 验证：`node --check src/render/SceneIntegration.js`、`npm run build`。
- 边界 1（架构性，非本模块可单独消除）：天空穹顶是 `toneMapped:false`（`Environment.js:373`），而车漆走 `OutputPass` 的 ACES tonemap；因此反射内容与可见内容**同源同图**，但经过不同 tonemap 路径，绝对亮度仍可能有轻微差异。最大脱节（不同天空）已消除。若验收时仍有亮度差，可考虑让 skyDome 参与 tonemap（需 team-lead 在 Environment.js 侧调整，超出本文件所有权）。
- 边界 2：探针是「在车位置烘焙一次」的局部环境；车长距离行驶后反射不会逐帧更新（这是 CubeCamera 方案的固有取舍，避免每帧 6 次全场景渲染）。可通过 `reprobeDistance>0` 折中。
- 边界 3：显式 `material.envMap` 后，该材质走 `material.envMapIntensity` 而非 `scene.environmentIntensity`；天气对车反射亮度的影响主要通过「探针捕获到的新天气内容」体现。可用 `probeEnvIntensity` 统一微调。
