# 环境和谐度设计文档（ENV_HARMONY）

> 目标：把「土黄地表 + 饱和绿植被 + 蓝灰远山 + 青蓝天空 + 深红赛车」这种各自为战的画面，
> 统一到「一眼和谐、像电影截图」的电影级整体色调。本文档同时是 `src/render/ColorGrade.js`
> 的设计依据与集成说明。所有 SOTA 结论均经真实查证（一手源码 / 官方文档），链接见文末。

---

## 0. 一句话结论

- **病根不是某个颜色难看，而是全画面缺少统一的色彩秩序**：色相跨度过大、饱和度各自为政、
  没有任何亮度分层的色调倾向。
- **解法**：用「**类似色为骨架（暖橙→赭土→橄榄绿）+ 小面积互补强调（青蓝）**」的色板，
  配合一个跑在 `OutputPass` 之前的**线性域电影调色层**（白平衡 / 分层饱和 / split-toning /
  S 曲线 / 柔肩 / 抬黑 / 暗角 / 颗粒），一次性把全画面的色彩关系收拢。
- **推荐预设**：`cinematic`（teal-orange 电影感）——它最直观地制造「冷暖秩序」，是治疗
  「不和谐」最有效的一副药；黄昏氛围首选 `golden-hour`。

---

## 1. SOTA 电影级调色方法查证（一手来源）

### 1.1 对比总表

| 方法 | 一手来源 | 核心结论 / 系数 | 对本项目的意义 |
|---|---|---|---|
| **ACES 官方 tone scale** | [ACES Central – Tone Mapping](https://docs.acescentral.com/system-components/output-transforms/technical-details/tone-mapping/)（2025-09-10） | S 形（toe+shoulder）、单调、非渐近、全域连续；18% 中灰 log-log 斜率 **< 1.55**；基于 Michaelis–Menten 曲线，由峰值亮度单参数派生 | 定义「电影感曲线」的**设计要求**；本模块的中灰锚定 S 曲线与柔肩遵守这些约束 |
| **Stephen Hill ACES fit** | [BakingLab `ACES.hlsl`](https://github.com/TheRealMJP/BakingLab/blob/master/BakingLab/ACES.hlsl)（MIT，commit `0f66f50`） | 3×3 输入矩阵 + 有理式 + 3×3 输出矩阵；`a=v(v+0.0245786)−0.000090537; b=v(0.983729v+0.4329510)+0.238081; return a/b` | 证明**色相必须在矩阵域处理**；我们的白平衡/着色都在线性域乘性完成，而非逐通道硬改 |
| **Narkowicz「ACES filmic」** | [Narkowicz 博客](https://knarkowicz.wordpress.com/2016/01/06/aces-filmic-tone-mapping-curve/)（CC0，2016） | `(x(2.51x+0.03))/(x(2.43x+0.59)+0.14)`，最大误差 0.0138；输入预曝光（还原原始曲线需 ×0.6）；**逐通道亮度型、高光过饱和**；曾是 UE4 默认 | 「ACES 曲线」常被误当成官方曲线。我们只借其 **S 形形态**做对比微调，不做完整映射 |
| **Jim Hejl / Burgess-Dawson (HBD)** | [John Hable – Filmic Tonemapping Operators](https://filmicworlds.com/blog/filmic-tonemapping-operators/)（GDC 2010） | `x=max(0,c−0.004); (x(6.2x+0.5))/(x(6.2x+1.7)+0.06)`；**gamma 已内建，勿再 pow(1/2.2)**；暗部微抬形成「脏暗部」 | 启发本模块的 **matte-black 抬黑（filmic toe）**，让阴影不死黑 |
| **Uncharted 2 (Hable)** | 同上 / [GDC Vault](https://gdcvault.com/play/1012459/Uncharted-2-HDR) | `f(x)=((x(Ax+C·B)+D·E)/(x(Ax+B)+D·F))−E/F`，A=0.15,B=0.5,C=0.1,D=0.2,E=0.02,F=0.3,W=11.2；白点归一化≈0.72513 | shoulder/toe 参数化思想，用于本模块柔肩 |
| **UE5 Color Grading** | [Epic Docs – Color Grading and the Filmic Tonemapper](https://dev.epicgames.com/documentation/en-us/unreal-engine/color-grading-and-the-filmic-tonemapper-in-unreal-engine) | Filmic tonemapper 符合 ACES 标准；**校色在 scene-referred linear、tonemap 之前**运算（跨 SDR/HDR 一致），LUT 在 tonemap 之后；Film S 曲线默认 Slope 0.88 / Toe 0.55 / Shoulder 0.26 / White Clip 0.04；官方建议 Film 参数项目级固定，艺术调整用 Color Grading | 本模块**在线性域分级、把最终 tonemap 交给 OutputPass** 的做法与 UE5 完全同构 |
| **GT7 Tone Mapping (SIGGRAPH 2025)** | [Polyphony Digital `gt7_tone_mapping.cpp`](https://blog.selfshadow.com/publications/s2025-shading-course/pdi/supplemental/gt7_tone_mapping.cpp)（MIT，2025-08-10） | Color Volume Mapping：逐通道曲线结果与感知空间（ICtCp/Jzazbz）保色结果按 **blend 0.6** 混合；高光色度渐隐 `chromaCurve` fade **0.98→1.16**；曲线参数 alpha=0.25, midPoint=0.538, linearSection=0.444, toeStrength=1.28；解决旧版 hue twisting（红灯变橙） | 启发本模块**高光饱和度收敛**与「保色相」原则；赛车红色不应被调成橙色 |
| **AgX（Blender）** | [Blender Manual – Displays and Views](https://docs.blender.org/manual/fi/5.1/render/color_management/displays_views.html) | 16.5 stops；**高曝光颜色去饱和以模拟胶片响应**，取代 Filmic | 「高光去饱和、滚向白而非霓虹」的权威依据 |
| **Teal–Orange split toning** | [The Editing Studio](https://theeditingstudio.co/blog/why-teal-and-orange-looks-dated)、[ME STUDIO（中文）](https://mestudio.me/zh/teal-and-orange)、[AppState 论文](https://appstate.figshare.com/articles/thesis/Color_Grading_In_Film_How_Complementary_Colors_Affect_An_Audience_s_Perception_Of_Mood/29863010/1/files/57036659.pdf) | 阴影推青、高光/肤色推橙，本质是**亮度分层的 split-complementary**；现代化做法是**低饱和**：高光 hue 40–50 / sat 5–12，阴影 sat 3–8，避免 50-50 与 Global 洗色 | 直接对应本模块 `cinematic` 预设的 `uShadowColor/uHighlightColor/uSplitStrength` |
| **色彩和谐理论** | [Totten《An Architectural Approach to Level Design》](https://www.routledge.com/)、Arntson《Graphic Design Basics》/ Itten《The Art of Color》、[Adobe Color 色轮](https://color.adobe.com/create/color-wheel) | 类似色（相邻 3 色）营造和谐统一氛围；互补色（相对）制造对比但忌 50-50；**60-30-10** 面积分配；「principles are not rules」 | 决定本游戏色板结构：类似色骨架 + 小面积互补强调 |

> 澄清两点常见误读：① 游戏圈说的「ACES filmic curve」多为 **Narkowicz 拟合**，并非 ACES 官方曲线
> （官方只给设计要求与查表值，完整系数在 [aces-dev CTL](https://github.com/ampas/aces-dev)）；
> ② UE5 内部曲线源码**未公开**，不要把 Narkowicz 系数当作 UE5 源码事实。

### 1.2 亮度分层饱和度（luma-based saturation）——为什么它最「电影」

- 胶片响应与调色实践一致：**阴影先失去彩度，高光接近白时也去饱和**；
  专业做法是末端挂一个 **Luma vs. Saturation** 曲线节点，压暗部、微提中部（[No Film School](https://nofilmschool.com/2015/11/simple-trick-make-your-color-grades-look-more-professional)）。
- Blender AgX 官方明确「去饱和高曝光颜色以模拟胶片」（见上表）。
- 游戏引擎的结构性做法：用 scene-linear luma 掩码分别调 shadow/midtone/highlight，再叠加 split-tone multiply。
- **注意措辞**：“高光保色”指**保住有意的暖色（如金色阳光/车漆）**，而不是让高光无限饱和；
  真正接近纯白的高光仍应滚向白。本模块用 `uHighlightSat` 分别控制这两者。

---

## 2. 当前「不和谐」逐条诊断与改造方案

代码实测色值（`src/world/Terrain.js`、`src/world/Vegetation.js`、`src/render/Environment.js`）：

| # | 现状 | 为什么不和谐 | 改造方案 |
|---|---|---|---|
| 1 | 地表 `#b8935f`（土黄）/ `dirtDark #7d6236` | 中高饱和暖黄，与天空冷蓝形成 180° 强对比 | 收敛为**低饱和赭土 `#8a6b4e`**，作为类似色骨架的中段 |
| 2 | 植被 `#24472e/#356a3b/#5d9149/#a3bb60/#c4d17c`（高饱和纯绿） | 高饱和绿与橙黄地表**不相邻**，是画面最刺眼的「异物」 | 整体去饱和并偏黄，改为**橄榄绿 `#6e7a46`**（黄绿，琥珀的类似色），明暗层保留但统一到橄榄轴 |
| 3 | 远山 `#5c6d7c`（蓝灰）与天空 `#164a86/#3d84c2/#8ec6e8`（青蓝） | 与地表/植被冷暖对立，且远山过冷过实，缺少大气透视 | 远山改为**暖灰紫 `#6e6577 → #4a4456`**，降低对比、融入雾色；天空改为**靛蓝→灰玫→琥珀**渐变 |
| 4 | 检查点 `#38e8ff`（青）/ 路标橙 `#ffb020` | 荧光青与荧光橙同时满饱和，抢主体注意力（50-50 互补） | 青色只作**小面积互补强调**，压低明度/饱和度到 `#2e7d82`；橙色作为主强调保留但降饱和 |
| 5 | 车漆深红 `#7a1f28` 附近 | 与地表暖黄同侧，尚可；但在高饱和绿背景中过跳 | 保留深红（属暖类似色），由 `cinematic` 的保色高光让它成为**暖色焦点**，而非被绿挤压 |
| 6 | 各模块各自为战，无统一亮度秩序 | 没有「阴影冷 / 高光暖」的全局规则，暗部彩度失控 | 调色层统一执行：**暗部去饱和+推冷、高光保色+推暖**，全画面共享一套秩序 |
| 7 | 无全局对比/暗角/颗粒，画面「平」 | 缺少电影镜头的收拢感与质感 | S 曲线对比 + 宽高比校正暗角 + 极轻动态颗粒 |

> 说明：模块 1–5 属于**源色**（由 worldbuilder / forest-artist / sky-artist 等在各自文件中落地），
> 本模块不修改它们；调色层在其之上做**统一收口**，即使源色尚未完全替换，也能立即改善整体感。

---

## 3. 推荐统一色板 ——「黄昏越野拉力」

结构：**类似色骨架（60%）+ 过渡色（30%）+ 互补强调（10%）**。
色相轴：主色琥珀橙 ≈ 25–35°，相邻赭土 ≈ 20°、橄榄 ≈ 65–75°；互补青蓝 ≈ 190–205°（小面积）。

| 元素 | 推荐 hex | 色相角色 | 面积占比 | 说明 |
|---|---|---|---|---|
| 天空 · 天顶 | `#2E3358` | 靛蓝（冷，互补侧） | 天空上部 | 低饱和深靛，避免纯黑；作为暖色的衬托 |
| 天空 · 中层 | `#8E5A6E` | 灰玫（类似色过渡） | 天空中部 | 连接靛蓝与琥珀的关键 bridging 色 |
| 天空 · 地平线 | `#F0A463` | 琥珀橙（主色） | 地平线带 | 黄昏散射暖光，全画面最亮 |
| 远山 · 远 | `#6E6577` | 暖灰紫 | 远景 | 去饱和、融雾，禁止蓝灰实色 |
| 远山 · 近 | `#4A4456` | 深暖灰紫 | 远景 | 保留层次但低对比 |
| 地表 · 主 | `#8A6B4E` | 赭土（主色邻） | 大面积 | 原 `#b8935f` 去饱和收敛 |
| 赛道 · 车辙 | `#7A5A40` | 深赭 | 中面积 | 与地表同轴，靠明度区分 |
| 赛道 · 亮部 | `#A37C56` | 亮赭 | 小面积 | 阳光打在浮土上 |
| 植被 · 主 | `#6E7A46` | 橄榄绿（黄绿，类似色） | 中面积 | 原高饱和绿统一到橄榄轴 |
| 植被 · 阴 | `#3E4A30` | 深橄榄 | 阴影 | 去饱和，配合阴影推冷 |
| 植被 · 阳 | `#9BA05A` | 亮橄榄 | 高光 | 保留黄绿暖意，不过饱和 |
| 互补强调 · 青 | `#2E7D82` | 青蓝（互补，10%） | 小面积 | 仅用于天空阴影分层 / HUD / 检查点，禁止大面积 |
| 车体 · 深红 | `#7A2430` | 暖红（类似色） | 焦点 | 作为暖色主角，由高光保色突出 |

**和谐性自检**：主色域 20–75° 连续（琥珀→赭→橄榄），无断裂；靛蓝 `#2E3358` 与青 `#2E7D82`
均为低饱和冷色，仅占小面积作互补；60-30-10 面积分配避免 50-50 互补振动；灰度/眯眼测试下
亮度层次仍清晰（天际最亮 → 地表 → 植被 → 阴影 → 车体），符合「先明度后色相」原则。

---

## 4. 4 套电影调色预设（`src/render/ColorGrade.js`）

| 预设 id | 名称 | 色温 | 对比 | 分层饱和（暗/中/亮） | split-toning | 暗角/颗粒 | 适用 |
|---|---|---|---|---|---|---|---|
| `cinematic` ⭐ | 电影感 Teal-Orange | +0.06 | 1.11 | 0.45 / 1.02 / 0.88 | 强 0.58，青蓝阴影+琥珀高光 | 0.30 / 0.012 | **默认推荐**；最强「一眼和谐」 |
| `golden-hour` | 黄昏暖金 | +0.34 | 1.06 | 0.62 / 1.06 / 0.92 | 中 0.46，金色高光+微冷阴影 | 0.24 / 0.010 | 黄昏越野拉力主题首选 |
| `overcast-cool` | 阴天冷调 | −0.24 | 0.97 | 0.58 / 0.90 / 0.78 | 弱 0.36，冷蓝阴影+中性高光 | 0.20 / 0.008 | 阴天/雾天，柔和去饱和 |
| `vivid-rally` | 鲜明拉力 | +0.10 | 1.19 | 0.66 / 1.16 / 1.00 | 弱 0.28，保赛车/赛道艳色 | 0.18 / 0.006 | 竞速高光时刻、展示车漆 |

四套预设在色温、对比、饱和、split 强度上差异显著，切换即改变整幅氛围；`setPreset()` 带
~0.35s 指数平滑过渡，避免硬切。

---

## 5. 集成说明（关键：不能双重 tonemap）

**管线事实（three.js r180 源码 `OutputPass.js` 已核对）**：`OutputPass.render()` 从 `renderer`
读取 `toneMappingExposure / outputColorSpace / toneMapping`，在链路末尾**唯一一次**应用
`ACESFilmicToneMapping` + sRGB 编码。`RenderPass -> ... -> ShaderPass` 的中间缓冲是 HalfFloat 线性 HDR，
不会被自动 tonemap。因此：

1. **本模块只做线性域分级，不做 tonemap / sRGB**。放在 `OutputPass` 之前。
2. **推荐集成 A（替换）**：
   ```js
   const grade = createColorGrade(renderer, scene, camera);
   grade.setPreset('cinematic');
   // PostFX 内部：composer.passes[composer.passes.indexOf(gradePass)] = grade.pass;
   // 每帧：grade.update(dt);
   // resize：grade.resize(w, h);
   ```
   替换掉 `PostFX.js` 自带的 `CinematicGrade`（gradePass），因为两者都做 grain/vignette/色调，
   叠加会导致颗粒与暗角加倍、色调互相抵消。
3. **集成 B（并存，不推荐）**：把 `grade.pass` 插到 `gradePass` 之前，并把 `gradePass` 的
   `uGrain` 设 0、`uVignette` 降低到 ≤0.1，避免重复。
4. `renderer.toneMapping` 必须保持 `THREE.ACESFilmicToneMapping`（全链路唯一映射点）；
   不要把 `renderer.toneMapping` 改成 `NoToneMapping` 来「让本模块接管」——那会改变 bloom 观感。
5. 本模块对 `scene` / `camera` 为保留参数（工厂签名与其它模块一致），当前未参与计算。

---

## 6. 参考链接（均经真实查证）

1. ACES Central – Tone Mapping: https://docs.acescentral.com/system-components/output-transforms/technical-details/tone-mapping/
2. ACES 参考实现 CTL: https://github.com/ampas/aces-dev
3. Stephen Hill ACES fit (BakingLab ACES.hlsl, MIT): https://github.com/TheRealMJP/BakingLab/blob/master/BakingLab/ACES.hlsl
4. Narkowicz – ACES Filmic Tone Mapping Curve (CC0): https://knarkowicz.wordpress.com/2016/01/06/aces-filmic-tone-mapping-curve/
5. John Hable – Filmic Tonemapping Operators (HBD / Uncharted 2): https://filmicworlds.com/blog/filmic-tonemapping-operators/
6. GDC 2010 – Uncharted 2 HDR Lighting: https://gdcvault.com/play/1012459/Uncharted-2-HDR
7. UE5 – Color Grading and the Filmic Tonemapper: https://dev.epicgames.com/documentation/en-us/unreal-engine/color-grading-and-the-filmic-tonemapper-in-unreal-engine
8. GT7 Tone Mapping (SIGGRAPH 2025, Polyphony Digital, MIT): https://blog.selfshadow.com/publications/s2025-shading-course/pdi/supplemental/gt7_tone_mapping.cpp
9. Blender Manual – AgX / Displays and Views: https://docs.blender.org/manual/fi/5.1/render/color_management/displays_views.html
10. three.js OutputPass 源码（r180，确认唯一 tonemap）: https://github.com/mrdoob/three.js/blob/r180/examples/jsm/postprocessing/OutputPass.js
11. No Film School – Luma vs. Saturation（暗部去饱和）: https://nofilmschool.com/2015/11/simple-trick-make-your-color-grades-look-more-professional
12. The Editing Studio – 现代 Teal & Orange（低饱和用法）: https://theeditingstudio.co/blog/why-teal-and-orange-looks-dated
13. AppState 论文 – 互补色对观众情绪的影响: https://appstate.figshare.com/articles/thesis/Color_Grading_In_Film_How_Complementary_Colors_Affect_An_Audience_s_Perception_Of_Mood/29863010/1/files/57036659.pdf
14. Adobe Color 色轮（和谐方案定义）: https://color.adobe.com/create/color-wheel
15. Pixar Color Script（MoMA）: https://www.moma.org/audio/playlist/296/4685
