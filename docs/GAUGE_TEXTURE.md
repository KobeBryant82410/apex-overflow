# 仪表盘质感提升：GAUGE_TEXTURE

> 目标：在现有 SVG 表盘 / 12 段燃油刻度的基础上，补齐「金属拉丝 + 玻璃罩 + 背光 + 指针阴影 + 磨损」这几层物理线索，让仪表的**质感**接近 GT7 / Forza 的驾驶舱水准，同时不牺牲读数清晰度。
>
> 本文件只描述纹理模块与集成建议；实际改动 `index.html` / `src/ui/Hud.js` 由 team-lead 完成。

---

## 1. 查证：3A 竞速游戏是怎么做仪表质感的

先说证据边界：**Polyphony / Turn 10 / Codemasters 都没有公开过「仪表盘着色器逐项拆解」**。下面把可核实的工作室做法、行业通用实时渲染做法、人因研究分开列出，不把「行业通用技法」冒充「某游戏确实这么做」。

### 1.1 可核实的工作室做法

| 来源 | 可核实内容 | 对本项目的启示 |
|---|---|---|
| Polyphony Digital, **SIGGRAPH 2025 Shading Course**: *Driving Toward Reality: Physically Based Tone Mapping and Perceptual Fidelity in Gran Turismo 7*（[PDF](https://blog.selfshadow.com/publications/s2025-shading-course/pdi/s2025_pbs_pdi_slides_v1.1.pdf)） | 明确写到「We simulate the dashboard and the cockpit with high accuracy」；整车材质用真实世界测量值 + 扩展 Disney Principled BRDF；色调映射是渲染管线核心而非后期附加；强调「PBR ≠ 感知真实」，最终观感由色调映射/显示决定；glare（多尺度泛光）与自动曝光联动 | 仪表不能只靠一张「好看的图」，要有**受控的高光/发光层次**，并且亮度关系要自洽：刻度比底色亮、指针投影、玻璃反射克制 |
| IGN, *Gran Turismo 7: PS5 vs PS4 Performance Review*（[链接](https://www.ign.com/articles/gran-turismo-7-ps5-vs-ps4-performance-review)） | RT 反射强调表面微面元（micro-facet），让镀铬等均匀表面映出周围；驾驶中 RT 关闭，改用动态 cubemap / SSR；自阴影与 AO 过滤改进；内饰、碳纤维中控的 GI 反射（红色座椅把红光弹到方向盘） | 「反射/自阴影」是可感知的画质提升点，但**不依赖实时光追**；用程序化高光带 + 低强度反射层即可得到类似的层次感 |
| Forza Motorsport 官方（[中文站](http://www.forzamotorsport.cn/20230424/38878_1084739.html)） | 分光光度计采集车漆；模拟漆层厚度、缺损、损伤方向；灰尘按场景分层堆积（凹陷/隐蔽处更多） | 「方向性 + 非均匀分布 + 使用痕迹」是可信度的来源；拉丝要有方向，磨损要放非关键区 |
| Ars Technica / DiRT Rally 评测 | DiRT Rally 对内饰与开关件做了建模渲染，细节受好评 | 仪表属于「值得投入细节」的区域，不是可有可无的装饰 |

### 1.2 行业通用技法的参数依据（非某游戏官方数据）

| 技法 | 可核实参数 | 来源 |
|---|---|---|
| 拉丝金属各向异性 | Metallic = 1.0；Roughness 0.25–0.45；Anisotropy 0.5–0.9；**圆形表盘用径向切线**（sunburst），高光沿划痕方向拉长；法线/凹凸极弱，否则变「灯芯绒」 | [UE5 brushed metal 指南](https://cosindra.ai/guides/ue5-materials/brushed-metal)、[Anisotropy 词条](https://milarus3d.com/en/encyclopedia/glossary/anisotropy)、[V-Ray anisotropy 技巧](https://novedge.com/blogs/design-news/v-ray-tip-v-ray-anisotropy-techniques-for-brushed-metals-and-hair) |
| 自发光 / 背光 | 发光强度 > 1 才在 HDR 触发 bloom；emission 在光照结果上相加、不受阴影影响；引擎 bloom 阈值通常 ≈1.0 | [自发光词条](https://milarus3d.com/zh/encyclopedia/glossary/emissive)、[Bloom 原理](https://www.nottldr.com/CodeArtist/why-bloom-and-glow-seduce-the-eye-0vrwzc5) |
| 玻璃反射要克制 | 高光面罩在特定角度会因镜面反射降低可读性；真实仪表玻璃远弱于车窗，带 AR/AG 防眩思路 | SAE J2217 光度指南摘要（见人因段） |
| 指针阴影 / 视差 | 指针在表盘前 1–3mm，应投影；2D UI 常用「偏移 + 低透明度 + 限制模糊半径」的软阴影；合成仪表数据集会专门渲染 needle shadow / glass reflection / dust 让模型适应真实噪声 | WACV 2024 合成仪表数据集论文；UE UMG / Unity 投影参数通用做法 |
| 泛光多尺度 | 4/16/64/256px 多尺度高斯形成近场/远场衰减；过强泛光会降低细刻度与文字可读性 | [高质量 Bloom 从理论到实战](https://www.163.com/dy/article/HNC924J50511L9VL.html) |

### 1.3 为什么这些细节提高「质感」和「可读性」

- **真实感门槛在「光与物体的交互」，不在贴图分辨率**：指针挡光并投影 → 说明它悬在表盘上；玻璃反射出环境 → 说明它在视线前方；背光不被日光压暗 → 说明它是自发光的。这些物理正确性让大脑默认「这是真仪表」。
- **多层微对比 = 信息密度**：金属高光条带 + 玻璃弧光 + 刻度发光 + 指针阴影构成不同空间层次，比单张贴图更「贵」。
- **可读性才是硬指标**：SAE J2217 指出年长驾驶者所需亮度对比是年轻人的两倍以上；字号从 0.15° 增至 0.3° 可把所需对比降低约 3 倍；极暗环境所需对比可高 20 倍。所以「刻度亮、底色暗、指针独立成层、泛光受限」既是写实也是可读。
- **受控写实**：高细节写实画面可能让关键元素更难快速辨识，因此竞速游戏在仪表区做「受控写实」——金属/玻璃/背光保留，但刻度对比、字体、指针亮度向清晰性倾斜。

---

## 2. 本模块做了什么：`src/ui/GaugeTextures.js`

纯程序化 Canvas 生成，**无外部资源**，import 无副作用（只在调用时访问 `document` / `OffscreenCanvas`）。默认返回 PNG data URL，可直接用于 CSS `background-image` 或 SVG `<image href>`；传 `opts.returnCanvas = true` 可拿原始 canvas。

| 导出函数 | 效果 | 对应 SOTA 线索 |
|---|---|---|
| `createGaugeFaceTexture(type, opts)` | 512×512 表盘底纹：720 条径向拉丝细线（方向性各向异性高光）+ 同心圆车削刻痕（一暗一亮细环对）+ 斜向镜面光带 + 边缘暗角 + 细噪点。`type='rpm'` 冷青高光，`type='speed'` 暖琥珀高光 | 拉丝金属、同心刻痕、细腻噪点、渐变 |
| `createNeedleTexture(accent, opts)` | 128×256 透明底指针（朝上，轴心在底部中央）：横向金属卷光渐变（暗边→亮带→暗边）+ 镜面高光线 + 4 层柔和投影 + 针尖自发光点 + 轴孔底座。`accent='ice'`（速度）/`'amber'`（转速） | 金属高光、指针阴影、背光针尖 |
| `createFuelBarTexture(opts)` | 480×40 燃油条底纹：凹陷槽 + 琥珀→红低亮度全量程底光 + 12 段分隔刻线（与 `FUEL_STEPS=12` 对齐）+ 右端 15% 红色斜纹警戒区 + 金属倒角边框 + 极弱玻璃反光带 | 分段刻度、金属边框、琥珀渐变、红区 |
| `createGaugeGlassTexture(opts)` | 512×512 透明底玻璃罩：透镜边缘暗角 + 左上弧形弧光（5 条同心弧叠加模拟模糊反射，不依赖 `ctx.filter`）+ 斜向克制高光带 + 26 个微尘点 | 玻璃反射（克制，防塑料感） |
| `createGaugeTextureSet(opts)` | 一次性返回 `{ faceRpm, faceSpeed, needleAmber, needleIce, fuelBar, glass }`，便于初始化时批量注入 | — |

设计要点：
- **方向性**：拉丝用「发散细线 + 明暗交替」而非均匀灰噪，高光才沿划痕拉长；叠同心车削环避免单一方向感。
- **噪点细腻**：ImageData 上 ±6~12/255 的低幅度噪声；任何环境不支持 `getImageData` 时静默跳过，不破坏主效果。
- **反光克制**：玻璃层最高 alpha 仅 0.045，弧光 0.02 起；真实仪表玻璃有防眩处理，反射远弱于车窗。
- **确定性**：内置 mulberry32 PRNG，固定 seed，重载不跳变，便于回归测试。

---

## 3. 集成建议（给 team-lead；我未改动这些文件）

### 3.1 Hud.js：初始化时生成一次并注入

```js
import { createGaugeTextureSet } from './GaugeTextures.js';

// constructor 内，_buildGauges() 之前：
const tex = createGaugeTextureSet();
document.querySelector('.cluster .gauge:nth-child(1)').style.backgroundImage = `url("${tex.faceRpm}")`;
document.querySelector('.cluster .gauge:nth-child(2)').style.backgroundImage = `url("${tex.faceSpeed}")`;
document.querySelector('.fuel-track').style.backgroundImage = `url("${tex.fuelBar}")`;
document.querySelector('.fuel-track').style.backgroundSize = '100% 100%';
// 玻璃罩用伪元素注入（见下），或动态建一个 <i class="glass"> 覆盖层
document.documentElement.style.setProperty('--gauge-glass', `url("${tex.glass}")`);
// 指针：把 needleAmber / needleIce 写入对应 <image href>（见 3.3）
```

提示：只生成一次并缓存；`opts.size` 可调（默认 512，低端设备可降到 384）。

### 3.2 index.html CSS：表盘底纹 + 玻璃罩

```css
.gauge{
  /* 保留现有 box-shadow 金属表圈；背景换成纹理，size 用 cover */
  background-image: var(--gauge-face);          /* Hud.js 逐表设置 style.backgroundImage 亦可 */
  background-size: cover;
  background-position: center;
}
.gauge::after{                                   /* 玻璃罩，覆盖 SVG 与数字，但不挡交互 */
  content:""; position:absolute; inset:0; border-radius:50%;
  background-image: var(--gauge-glass);
  background-size: cover; opacity:.72; pointer-events:none; z-index:3;
}
.gauge .center, .gauge .gear, .shift{ z-index:2; } /* 数字/挡位在玻璃下方 */
```

现在 `.gauge` 的 `radial-gradient` 底纹被纹理替代；SVG 里的 progress 弧、刻度、数字都在纹理之上，读数不受影响。

### 3.3 指针：用 `<image>` 替换现有 `<polygon>`

指针纹理 128×256，轴心在 (64,248)；映射到 SVG 32×64 矩形并把轴心对齐到 (86,86)：rect-local 轴心 = (16,62) → `x=70, y=24`。

```html
<g class="needle" id="rpmNeedle">
  <image href="被替换为 tex.needleAmber 的 data URL" x="70" y="24" width="32" height="64"
         preserveAspectRatio="none"/>
</g>
```

`.needle` 已有 `transform-origin:50% 50%`（viewBox 172 → 中心 86,86），旋转轴正好与纹理轴心重合，**无需改 Hud.js 的旋转逻辑**。速度表同理用 `tex.needleIce`。

### 3.4 燃油条：纹理替代 `.fuel-warn` / `.fuel-cuts`

纹理已烘焙 12 段分隔与右端 15% 红区，可隐藏原有两个叠层：

```css
.fuel-track{ background-size:100% 100%; }
.fuel-warn, .fuel-cuts{ display:none; }
#fuelBar{ background:linear-gradient(180deg,#ffd27a,#ffb020 45%,#c67a0d); }
#fuelBar.low{ background:linear-gradient(180deg,#ff8a80,#ff3b30 60%,#8f1c14); }
```

`Hud.js` 中 `#fuelBar.style.width` / `.low` 的量化逻辑保持不变。

---

## 4. 验证记录（本次已执行）

- `node --check src/ui/GaugeTextures.js` → 通过
- Node canvas-mock 冒烟测试（注入 `document.createElement('canvas')` stub，`getImageData` 返回 `Uint8ClampedArray`）→ 5 个导出签名齐全，`createGaugeTextureSet()` 的 6 个纹理均返回合法 `data:image/png` data URL，`returnCanvas` 分支正常，`type='speed'` / `accent='amber'` 独立调用正常
- `npm run build` → 通过（54 modules transformed；仅有既存的大 chunk 警告，与本模块无关）

---

## 5. 参考来源汇总

1. Polyphony Digital, SIGGRAPH 2025 PBR Course — *Driving Toward Reality: Physically Based Tone Mapping and Perceptual Fidelity in Gran Turismo 7* — https://blog.selfshadow.com/publications/s2025-shading-course/pdi/s2025_pbs_pdi_slides_v1.1.pdf
2. IGN — *Gran Turismo 7: PS5 vs PS4 Performance Review* — https://www.ign.com/articles/gran-turismo-7-ps5-vs-ps4-performance-review
3. Forza Motorsport 官方中文站 — *新《极限竞速》呈现次时代沉浸式驾驶体验* — http://www.forzamotorsport.cn/20230424/38878_1084739.html
4. Cosindra — *How to Make a Brushed Metal Material in UE5* — https://cosindra.ai/guides/ue5-materials/brushed-metal
5. Milarus 3D — *Anisotropy* — https://milarus3d.com/en/encyclopedia/glossary/anisotropy
6. Novedge — *V-Ray Anisotropy Techniques for Brushed Metals and Hair* — https://novedge.com/blogs/design-news/v-ray-tip-v-ray-anisotropy-techniques-for-brushed-metals-and-hair
7. Milarus 3D — *自发光 (Emissive)* — https://milarus3d.com/zh/encyclopedia/glossary/emissive
8. nottldr — *Why Bloom and Glow Seduce the Eye* — https://www.nottldr.com/CodeArtist/why-bloom-and-glow-seduce-the-eye-0vrwzc5
9. 网易 — *高质量泛光(Bloom)从理论到实战* — https://www.163.com/dy/article/HNC924J50511L9VL.html
10. Ars Technica — *Behind the scenes with DiRT Rally's punishingly realistic road physics*（内饰建模/渲染）；SAE J2217 光度指南摘要；WACV 2024 合成仪表数据集论文；VR 真实感与在场感研究（Hvass et al. 2017）
