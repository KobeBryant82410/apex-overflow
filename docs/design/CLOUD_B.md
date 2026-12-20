# 云方案 B —— 真 3D 体积云 raymarching（SOTA 调研 + 实现说明）

> 作者：cloud-b-volumetric　文件：`src/render/CloudVolumetric.js`
> 用户诉求："去 GitHub 上看有没有渲染云朵的好东西，搬过来，三套方案竞争谁最好用谁。"
> 本文所有链接均用 WebFetch 实际打开仓库/README/源码查证，非凭记忆转述。

## 1. 开源 SOTA 查证结果（真实 GitHub 链接）

| 项目 | 许可 | 核心算法 | 关键查证结论 |
|---|---|---|---|
| [ProfRino/tideline](https://github.com/ProfRino/tideline) | MIT | **程序化 3D value-noise 密度场 + raymarch slab**，无纹理；短自阴影探针 + 多段邻居探针；双叶 HG 银边；Beer-Lambert + Powder | 【实测源码】全部 shader 在 `src/tideline.js` 的 `skyFragment`。**本方案直接移植它的云内核**。有四档自适应质量；提交 `2270899` 明确"True 3D cloud density kills striation-line artifact"。 |
| [leoawen/volumetric-clouds](https://github.com/leoawen/volumetric-clouds) | MIT | CPU 烘焙 `Data3DTexture` + ray-box 求交 raymarch + God Rays 后处理 | 【实测源码】单文件 `index.html`。**注意**：README 的"Perlin-Worley"描述与源码不符——实际是 Improved Perlin **fBm 单通道 RedFormat 96³** 烘焙 + 球形 SDF mask；raymarch 默认 44 步、light 默认 1 步；双叶 HG `g=0.3`、权重 0.8；**没有** Beer-Powder/显式银边。 |
| [FarazzShaikh/three-volumetric-clouds](https://github.com/FarazzShaikh/three-volumetric-clouds) | 未标注（作者自述 WIP） | 复刻 Guerrilla Games《Nubis, Evolved》：Envelope model + Perlin-Worley 3D 纹理 + envelope erosion + 自适应采样 + 多重散射 | 【实测 README】作者明言 "I know this code is bad, not meant to be released"，是半成品，不宜直接搬。仅作算法思想参考。 |
| [three.js 官方 Sky.js](https://github.com/mrdoob/three.js/blob/dev/examples/jsm/objects/Sky.js) | MIT | Preetham 解析大气散射，纯天空、**无体积云** | 方案 A 的基石；证明解析散射适合做背景天色，但云需另配体积层（本方案补上）。 |

**结论**：tideline 是本项目的**最佳可搬对象**——MIT、零外部资源（与本项目约束一致）、纯 shader 密度场、完整实现了自阴影/Powder/银边，且有低功耗降级档。leoawen 需要 God Rays 多 pass + 深度预通道，与本项目 EffectComposer 管线冲突且更贵；其"Perlin-Worley"名不副实。故以 tideline 为主干，吸收 leoawen 的"云底/云顶分层色 + 雾色融合"思想。

## 2. 移植的核心算法（逐项对应源码）

1. **云层 slab 求交**：`t0=(BASE-camY)/dir.y`、`t1=(TOP-camY)/dir.y`，`t1=min(t1,t0+6400)`；`CLOUD_BASE=620, CLOUD_TOP=1500`（tideline 为 700/1750，按本项目远山高度下调）。`dir.y<=0.02` 不进体积（地平线交给雾与远山）。
2. **密度场 `cloudField`**（tideline 原样移植，仅修正反向 smoothstep 以符合 GLSL 规范）：
   - coverage：3-octave `cloudFbm(pos.xz*0.00042*scale)`，`mass=smoothstep(covLo,covLo+0.42,coverage)`，`covLo=1-cover*0.88`；
   - 高度梯度 `prof=smoothstep(0,0.08,y01)*(1-smoothstep(0.22+mass*0.62,1,y01))`；
   - **真 3D 形态** `m3=vnoise3(...*0.0011)`，`mass*=0.58+0.62*m3`（消除沿视线条纹）；
   - **erosion** `ero=fbm3(...*0.0023)`，`d=clamp((shape-(ero-0.38)*eroAmp*(1.15-shape))*1.7-0.22,0,1)`；空域提前返回。
3. **光照积分**：每密度点做 `短探针 cloudField(pos+sun*45)*1.4` + `LIGHT_STEPS` 段长探针 `cloudMass(pos+sun*lt*j)*0.55`（`lt=130/clamp(sun.y+0.2,...)`，低阳角拉长）。
   - Beer-Lambert：`sunLight=exp(-shadow*2.2)`；
   - Beer-Powder：`powder=1-exp(-dens*3.5)`，按 `mix(1,powder,0.55)` 混合；
   - 双叶 HG：`g1=0.62` 前向（银边）+ `g2=-0.18` 后向，`phase=mix(hg(g2),hg(g1),0.62)*0.3`；
   - 单步不透明 `op=1-exp(-dens*dt*0.012)`，front-to-back 累积，`transmittance<0.015` 提前退出。
4. **抖动**：`hash12(gl_FragCoord.xy*1.37)` 静态抖动，消除低步数条带且不随时间爬行。
5. **色板统一**：天空渐变/雾色/太阳色**直接镜像 `Environment.js` 的 5 套 WEATHERS**，通过 `THREE.Color`（自动 sRGB→线性）传入；云底 = tint 混雾压暗（冷灰蓝），云顶 = tint 混日光提亮（暖白），低仰角向雾色过渡。因此与 `SkyMountains.js` 的 3D 灰蓝雪山色调一致。

## 3. PostFX / P0 兼容（关键）

- 项目管线：`RenderPass → Bloom → CinematicGrade → OutputPass`，OutputPass 做**唯一一次** ACES + sRGB。
- 本材质 `toneMapped=false`，输出**线性 HDR**，`gl_FragColor` 后**不加任何** `<tonemapping_fragment>` / `<colorspace_fragment>` include——这是避开"手动 tonemapping 变纯深灰"P0 陷阱的根本。
- 高光（太阳盘、银边）保持 >1 的线性值，可被 Bloom 正确拾取。
- `depthTest=false, depthWrite=false, renderOrder=-99`：晚于旧天空球(-100)、早于远山(-97)，云不会盖住雪山。

## 4. 性能取舍

| 档位 | 主步进 | 光照步进 | 说明 |
|---|---|---|---|
| high（默认） | 14 | 5 | 画质最高；云量调满后主步进 16→14 补偿性能，保留 5 步光照守住自阴影 |
| medium | 10 | 4 | 平衡 |
| low | 8 | 3 | 集显 / 移动端 fallback |

### 云量标定（实机对比后 v2 调满）

初版 `clear` 仅 `cover=0.34 / scale=1.0`，数值模拟（复刻完整 GLSL + 52°FOV 视锥 raymarch）显示屏幕可见云仅 **1.7%**——即"90% 空天空、仅角落一团"。根因：3-octave `cloudFbm` 值集中在 0.5 附近（p50≈0.498, p90≈0.672），而旧 `covLo=1-0.34*0.88=0.70` 使 93% 采样点无法过阈值。

调满后（数值模拟预测，可见 = cloudAmount>0.10）：

| 天气 | cover | scale | 预测可见云覆盖 | 厚云(>0.35) |
|---|---|---|---|---|
| clear | 0.34→**0.58** | 1.0→**2.0** | 1.7%→**39.6%** | 37.0% |
| sunset | 0.52→**0.62** | 2.0 | 44.6% | 41.7% |
| overcast | 0.96→**0.88** | 2.0 | 64.6% | 61.0% |
| fog | 0.72 | 2.0 | 50.2% | 49.1% |
| night | 0.30→**0.54** | 2.0 | 33.4% | 30.4% |

`scale` 由 1.0 提到 2.0 让视野内跨越多个 3D 噪声 cell，云团从"角落一团"变为**多团分布 + 大小层次**；`cover` 提升给出疏密变化。云底/云顶冷灰蓝→暖白分层、地平线雾感与自阴影/银边逻辑均未改，体积感保持。`opts.scale` 仍可外部覆盖。

- 只在 `dir.y>0.02` 的云区间步进；`mass<0.015`、`shape<0.01`、`transmittance<0.015` 三重提前退出，空域几乎零成本。
- 长探针用粗尺度 `cloudMass`（无 3D erosion）而非 `cloudField`，光照开销降约一半。
- 风漂移独立累积（`uWindDrift` += dt*speed），避免天气切换时"时间×速度"导致云跳位。
- `setQuality(level)` 通过 `material.defines` 重编译 shader 即时切档。
- 权衡：真体积云比方案 A/C 贵，但换来真实厚度、自阴影、银边与视差，是三套中画质上限最高的方案。

## 5. 对外 API

```js
import { createVolumetricClouds } from './render/CloudVolumetric.js';
const clouds = createVolumetricClouds(scene, renderer, { weather: 'clear', quality: 'high' });
scene.add(clouds.mesh);
clouds.setWeather('sunset');        // clear|sunset|overcast|fog|night，平滑过渡
clouds.setQuality('medium');        // high|medium|low
clouds.update(dt, camera.position); // 每帧
clouds.dispose();                   // 卸载
```

返回 `{ setWeather, setQuality, update, dispose, mesh, weather, quality }`。

## 6. 验证

- `node --check src/render/CloudVolumetric.js` 通过；
- `npm run build`（vite build）通过。

## 参考许可

tideline © 2026 Rino Lovreglio（MIT）；leoawen/volumetric-clouds © Leonardo Soares Gonçalves（MIT）。本项目为致敬与移植，保留出处。
