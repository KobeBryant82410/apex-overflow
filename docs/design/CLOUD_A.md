# 云方案 A —— three.js 官方 Sky.js 移植

> 三套云方案竞争中的 **方案 A**：原汁原味的官方 SOTA。
> 实现文件：`src/render/CloudSky.js`　导出：`createCloudSky(scene, renderer, opts)`

---

## 1. 技术血缘（为什么这是 SOTA）

本方案直接移植 **three.js 官方 `examples/jsm/objects/Sky.js`（master 分支）** 的完整 shader，
不自己造轮子。它沉淀了实时天空领域十余年的公认物理内核：

| 特性 | 学术/工业来源 | 在本方案的体现 |
|---|---|---|
| 解析天空光谱 | **Preetham et al. 1999**《A Practical Analytic Model for Daylight》 | 瑞利 βR∝λ⁻⁴ + 米氏 βM，天顶公式与色标全部来自官方 |
| 大气光程 | **Kasten & Young 1989** air-mass 有理近似 | `inverse = 1/(cosθ + 0.15·(93.885−θ°)^−1.253)`，地平线自然泛白/暖 |
| 散射相函数 | **Henyey–Greenstein** 相函数 | 米氏前向散射峰 `mieDirectionalG`，日出日落拉出锐利日晕 |
| 地球阴影 hack | 官方 cutoff/steepness | 太阳落到地平线下时 `vSunE→0`，自然得到夜空 |
| **程序化云** | three.js master 新版 Sky.js 内置 fbm 云 | sinless-hash 梯度噪声 + 4 阶 fbm + Beer–Powder 自阴影 + HG 银边 |

云不是贴片、不是粒子，而是**逐像素在天空盒上解析生成**的云层：

- `fbm()` 4 个八度，逐阶漂移（`p = p*2 + drift`）让云"翻涌"而非整块平移；
- `region` 低频项制造"晴天空隙 + 密集云团"的大尺度分布；
- `smoothstep(threshold, …)` 把噪声雕成云边，`cloudDensity` 经 Beer 定律控制云体实度；
- `beer`/`powder`/`shade` 给出云的自阴影（厚处暗、薄处亮）；
- HG 前向瓣给朝阳一侧的云缘镀"银边"（`silver × edge`）；
- `Fex` 大气透过率把远云溶进雾霭，`cloudAerial` 保证云与地平线色调统一；
- `cloudElevation` 改变云平面投影高度（越高越靠近、越低越贴天顶）。

官方 example（`webgl_shaders_sky.html`）默认参数：turbidity 10 / rayleigh 3 /
mieCoefficient 0.005 / mieDirectionalG 0.7 / elevation 65° / exposure 0.05 /
cloudCoverage 0.4 / cloudDensity 0.4 / cloudElevation 0.5 / ACESFilmic tonemap。
本方案的预设以此为锚点，按赛车场景 5 种天气调校。

### 与另外两套方案的本质区别
- **方案 B（3D 体积云 raymarching）**：真体积、可穿云，但每像素几十步采样，性能与调参成本高。
- **方案 C（天空盒 HDR 贴图）**：像素最真实但静态、无动态云、体积感与视差缺失。
- **方案 A**：解析物理天空 + 动态解析云，**零外部纹理、零下载、单 draw call**，
  质量/性能/集成成本最均衡；缺点是云只在天球上（无真体积、无穿云）。

---

## 2. 关键工程点：PostFX tonemap 冲突的处理

### 问题
官方 example 直接渲染到屏幕：`renderer.toneMapping = ACESFilmic` + `exposure`，
Sky 的 fragmentShader 末尾靠官方内置的两个 include 完成映射：

```glsl
gl_FragColor = vec4( texColor, 1.0 );
#include <tonemapping_fragment>   // 材质内 tonemap
#include <colorspace_fragment>    // 材质内 → sRGB
```

本项目走 `EffectComposer` 管线（`PostFX.js`：RenderPass → Bloom → 分级 → **OutputPass**）。
OutputPass 已经统一做 ACES + sRGB。若 Sky 也在材质内 tonemap，会**二次映射**——
天空被冲成纯深灰（项目已知 P0 约束，见 `Environment.js` 头注释）。

### 采用：方法 1 —— 剥离材质内映射，交给 OutputPass 统一处理

在 `createCloudSky()` 里做两件事：

1. **剥离 shader 末尾的两个 include**（字符串替换），让 Sky 只输出**线性 HDR** 值：
   ```js
   fragmentShader = SkyCloudShader.fragmentShader
     .replace(/#include <tonemapping_fragment>/g, '')
     .replace(/#include <colorspace_fragment>/g, '');
   ```
2. **`material.toneMapped = false`**，阻止 three.js 注入任何材质级 tonemapping。
3. 配套 `side: BackSide, depthWrite: false`（官方原样），`gl_Position.z = gl_Position.w`
   使天空恒定处于远裁剪面，不写深度、不遮挡场景。

于是：Sky 写线性 HDR → composer 的 HalfFloat 缓冲保留 >1 的高亮（供 Bloom）→
**OutputPass 从 `renderer` 读取 `ACESFilmicToneMapping` / `toneMappingExposure` 做唯一一次映射**。
与 `PostFX.js`、`Environment.js` 的既有约定完全一致，避免"天空纯深灰"。

> 若某帧绕过 composer 直接 `renderer.render(scene, camera)`（例如单独取 PMREM 环境贴图），
> 此时没有 OutputPass，天空会偏暗——本方案默认全程经 composer，不做此用法。
> 需要独立环境贴图时可用项目已有的 `createSkyEnvironment()`（`SkyEnvironment.js`）。

### 云流动的连续性
官方用 `time = performance.now()*0.001` 直接喂 shader。本方案改为维护
`flow = ∫ cloudSpeed·dt`（含全局倍率），并令 `time = flow / cloudSpeed`，
使 shader 中 `cloudUV += time*cloudSpeed` 与 `evolve = time*cloudSpeed*300`
都等于连续量（`flow`、`flow*300`）。这样**换天/插值 cloudSpeed 时云不会瞬跳相位**。

天空盒每帧 `sky.position.copy(cameraPos)`，`direction = vWorldPosition - cameraPosition`
保持恒定，玩家移动时天空不会跟着"漂"。`frustumCulled = false` 防止相机在盒内被误剔除。

---

## 3. 五套天气参数表

| 天气 id | turbidity | rayleigh | mieCoeff | mieG | 太阳(elev/azim) | coverage | density | cloudElev | cloudScale | cloudSpeed | sunDisc | 观感 |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| `clear` 晴朗 | 2.5 | 1.4 | 0.005 | 0.80 | 52° / 135° | 0.32 | 0.38 | 0.55 | 0.00020 | 0.000020 | ✓ | 干净深蓝，少量碎云，锐利太阳 |
| `sunset` 黄昏 | 8.0 | 2.6 | 0.009 | 0.86 | 5° / 205° | 0.42 | 0.45 | 0.55 | 0.00022 | 0.000035 | ✓ | 低太阳+高浑浊→暖橙地平线、红云带 |
| `overcast` 阴天 | 12.0 | 0.6 | 0.012 | 0.72 | 62° / 130° | 0.92 | 0.78 | 0.35 | 0.00018 | 0.000014 | ✗ | 蓝色被抹除，厚灰云毯 |
| `fog` 浓雾 | 18.0 | 0.35 | 0.016 | 0.68 | 50° / 130° | 0.62 | 0.50 | 0.30 | 0.00016 | 0.000008 | ✗ | 极高浑浊、极低对比、几乎无层次 |
| `night` 夜晚 | 2.0 | 1.0 | 0.005 | 0.78 | −14° / 205° | 0.28 | 0.32 | 0.50 | 0.00020 | 0.000018 | ✗ | 太阳在地平线下→深蓝夜空+微弱云 |

说明：
- 天气 id 与项目 `Environment.js` 的 `WEATHERS` 完全一致，便于 main.js 直接透传 `setWeather(id)`。
- `night` 的太阳仰角为负 → shader 的 `vSunE = sunIntensity(vSunDirection.y) → 0` → 天空自然变暗。
- `showSunDisc = 0` 时隐藏太阳盘；阴天/雾/夜没有太阳盘。
- 所有数值参数在 `setWeather()` 后按 `transitionTime`（默认 0.7s）指数平滑插值，切换不跳变。
- `opts.presets` 可整包覆盖或新增自定义天气；`opts.cloudSpeedMultiplier` 便于实机截图时统一调速。

---

## 4. 集成方式（main.js 接线，由 team-lead 完成）

```js
import { createCloudSky } from './render/CloudSky.js';

// 初始化（与其他两套云方案互斥：一次只挂一个）
const cloudSky = createCloudSky(scene, renderer, {
  // presets: {}, cloudSpeedMultiplier: 1, transitionTime: 0.7
});

// 天气联动：接到现有 setWeather 分发里
envManager.setWeather = (id) => {
  origSetWeather(id);
  cloudSky.setWeather(id);
  sceneIntegration?.setWeather(id);
};

// 每帧 update（与现有 envManager.update 并列）
cloudSky.update(dt, camera.position);

// 卸载
cloudSky.dispose();
```

导出签名：

```
createCloudSky(scene, renderer, opts) -> {
  setWeather(id),          // 'clear'|'sunset'|'overcast'|'fog'|'night'
  update(dt, cameraPos),   // 每帧；天空跟随相机 + 云流动 + 天气插值
  dispose(),               // 移除天空、释放 geometry/material
  sky,                     // THREE.Mesh（官方 Sky 结构，可外部检查 uniforms）
  getWeather(),            // 当前天气 id
  weatherOptions,          // 可用天气 id 数组
}
```

**与现有系统的关系**：本模块只新增一个 `THREE.Mesh`（`name = 'CloudSky_A'`），
不修改 `Environment.js` 的天空球（实机对比时由 main.js 选择禁用旧天空）。
`setSilhouettesEnabled()` 只作用于 Environment 内部的 2D 剪影，不会影响本模块。
若该 Mesh 被其它"按 renderOrder 隐藏天空"的逻辑误伤，可用 `opts.renderOrder` 显式指定。

---

## 5. 竞争自检清单（供实机截图评判）

- **云真实感**：4 阶 fbm + Beer–Powder 自阴影 + HG 银边，`cloudDensity` 决定云体厚度。
- **天空通透度**：低 turbidity/rayleigh 的 `clear` 应呈深蓝天顶 + 干净地平线，无灰蒙蒙。
- **与远山色调统一**：`Fex` 大气透过率把云溶入地平线雾霭；建议截图时对比 `sunset`/`fog` 的天山交界。
- **性能**：单个 draw call、无外部纹理、shader 仅 4 阶噪声循环；分辨率与 bloom 是主要开销。
- **PostFX 正确性**：天空不得出现纯深灰/二次映射；高亮区（太阳盘）应保留 HDR 供 Bloom 发光。
