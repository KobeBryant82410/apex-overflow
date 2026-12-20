# 渲染画质总监审查 · 3A 攻坚清单（RENDER_AUDIT）

> 审查人：render-director｜日期：2026-12-19｜基线：docs/screenshots 实机图 + 源码逐行 + 联网查证。
> **权限声明**：本文件是唯一写入物；所有 `src/` 修改由 team-lead 执行，改完必须 visual-critic 复核。
> **看图结论**：车（GLB 458）细节/清漆高光已达 3A 入门；赛道近处糊、远山白锥、天空无云是三大短板。
> **最重要发现**："方案C看不到云"不是 HDR 文件问题——HDR 里云很丰富（已解码确认），
> 是 `Environment.js:690-691` 每帧把 `scene.background` 覆盖成纯色 `#1b5aa0`，真云被抹掉。

---

## 一、P0 必改（影响最大，4 项）

### 1. 真 HDR 云天空每帧被覆盖 → 天空变成纯色板块
- **现象**：quality-fix-v1.png / cloud-compare-C.png 天空为均匀深蓝 `#1b5aa0`，一朵云都没有。
- **根因**：`src/render/Environment.js:690-691`：`applyLighting()` 被 `update()` 每帧调用（`:733`），
  其中 `else scene.background = new THREE.Color().copy(cur.skyTop)` 无条件替换 `CloudHdri` 设的 HDR Texture。
  `src/render/CloudHdri.js:108-109` 的设置活不过一帧。`Environment.js:74` 的 `skyTop:'#1b5aa0'` 正是截图色值。
- **3A 参照**：GT7 物理大气散射天空 LUT（DF 2022）；Forza Motorsport 程序化天空/雾/风（Turn 10 官方）。
- **精确修改**：删除 `Environment.js:691`（那一行 `else ...`），只保留 `:690` 的 `if (scene.background?.isColor)`；
  即 Color 背景才更新，Texture(HDR) 背景原样保留。同时检查 `:499` 初始化处同理（改为仅当 `isColor` 时设）。
- **预期效果**：`kloofendal_48d_partly_cloudy` 的真实积云/太阳辉光立刻出现，天空从"色块"变"照片"。
- **来源**：项目内 `docs/CLOUD_C.md:31,38-40`；three.js 官方车模示例 `scene.environment=PMREM(HDR)`。

### 2. 赛道近处糊 / 车清晰的矛盾（纹理采样而非分辨率）
- **现象**：gltf-45-paintfixed.png 车身高光/轮毂锐利，路面 20-50m 就融成一片；车辙像黑色涂抹。
- **根因**：① `src/world/TerrainMaterial.js:51` 路面贴图 `anisotropy=8`（不足，掠射角路面需 16）；
  ② `:155` 赛道 albedo 仅 `1024×512`，`:462` 每 `16m` 重复 → 沿路仅 32 texel/m，近处 1 texel 跨 3+ 屏幕像素；
  ③ `:357-359` 细砂层 `texture2D()` 无 `textureGrad`，掠射角直接跳粗 mip。
- **3A 参照**：RT4 Fig.6.19（16:1 AF 在朝地平线方向显著更锐）；NVIDIA 编程指南 §3.5.2 明确"地板/路面斜视纹理提高 AF"；
  DF 批 Forza Motorsport"纹理过滤差导致赛道斜角发糊"、GT Sport→GT7 首要提升就是纹理过滤。
- **精确修改**：`:51` → `t.anisotropy = Math.min(16, renderer.capabilities.getMaxAnisotropy())`（需在工厂传入 renderer，
  或先设 16 由 three 内部 clamp）；`:155` → `W=2048,H=1024`（生成耗时可接受，勿上 4096 以免首帧卡顿）；
  `:462` `tileLength` 默认 16→8；`:357-359` 三处 `texture2D(uDetail, tUvX*3.3)` → `textureGrad(uDetail, tUvX*3.3, tDxX*3.3, tDyX*3.3)`（Y/Z 同理）。
- **预期效果**：路面碎石/车辙/缘石延伸到 100m 仍可辨，与车清晰度对齐。
- **来源**：https://www.digitalfoundry.net/articles/digitalfoundry-2023-forza-motorsport-tech-review-a-pleasing-visual-upgrade-for-series-veterans ；https://www.racedepartment.com/threads/blurry-textures.10627/

### 3. 全管线无锐化 pass（3A 都有）
- **现象**：整体偏"软"，尤其赛道白线/护栏边缘；MSAA 降采样后无补偿。
- **根因**：`PostFX.js:117-120` pass 链只有 Render→Bloom→Grade→Output；`ColorGrade.js:123-181` 无高频增强。
- **3A 参照**：F1 23 提供"TAA+FidelityFX Sharpening"且锐度滑块 10-30；Godot 启用 TAA 自动加 -0.5 mip bias、FXAA -0.25 补偿模糊。
- **精确修改**：在 `ColorGrade.js:125` 读色后、`:127` 白平衡前插入 5 抽头 unsharp：
  `vec2 e = 1.5/uResolution; vec3 blur=(texture2D(tDiffuse,uv+vec2(e.x,0)).rgb+texture2D(tDiffuse,uv-vec2(e.x,0)).rgb+texture2D(tDiffuse,uv+vec2(0,e.y)).rgb+texture2D(tDiffuse,uv-vec2(0,e.y)).rgb)*0.25; c += (c-blur)*uSharpen;`
  新增 `uSharpen:{value:0.30}` uniform，PRESETS 四套都加 `uSharpen`（cinematic 0.30 / vivid-rally 0.35 / 其余 0.25），
  `NUMERIC_KEYS` 追加 `'uSharpen'`。**注意**：锐化在线性 HDR 域、`vivid-rally` 别超 0.4，否则高光炸。
- **预期效果**：白线/碎石/护栏锐利度接近 3A，代价是极轻微远处噪点。
- **来源**：https://docs.godotengine.org/zh-cn/4.3/tutorials/3d/resolution_scaling.html ；https://steamcommunity.com/sharedfiles/filedetails/?id=3163340356

### 4. MSAA 被误降到 2x（注释逻辑错误）
- **现象**：护栏、人群、树叶边缘锯齿+闪烁，赛道细节无端被柔化。
- **根因**：`src/main.js:104-105`：`fx.composer.renderTarget1.samples = 2; // 4x MSAA 软化赛道细节，降到 2x 保持锐度`。
  **MSAA 只作用于几何边缘，不会软化纹理细节**——这个注释是错的，降采样只损失 AA 质量。
  另 `:38` 的 `antialias:true` 在 EffectComposer 下无效（渲染进离屏 RT），唯一 AA 就是 RT samples。
- **3A 参照**：FM7 用 4x MSAA 被 DF 评为"比 FM2023 的 TAA 更锐"；GT7 PS5 原生 4K+TAA 追求干净边缘。
  本项目前向渲染 + 无 TAA，MSAA 是唯一正确选择（勿引入 TAA，会加重糊）。
- **精确修改**：`main.js:104-105` 两处 `= 2` → `= 4`（若性能吃紧退 3，不得回到 2）；删掉错误注释。
- **预期效果**：边缘干净，配合 #3 锐化后"锐而不锯齿"。

---

## 二、P1 强烈建议（5 项）

### 5. 远山白锥（几何 + 雪线 + 雾三病）
- **现象**：四张图里山体是纯白尖三角，无岩石/植被层次，与蓝天硬切。
- **根因**：`src/render/SkyMountains.js`：`terrain.sharp=1.0`（`:150`）→ `power=2.6`（`:100`）产生针状峰；
  `snow:0.84~0.90`（`:154-157`）→ 峰顶 84% 高度以上全雪；`snow=0xdfe8f1`（`:152`）近白；
  `col.multiplyScalar(0.58+dif*0.55)`（`:338`）峰面最高 1.13× 过曝；
  `fogAmt=min(0.45,...)`（`:340`）峰顶仅 ~19% 雾，融入不了天空；`radial=8`（`:271`）横剖面太粗。
- **3A 参照**：Musgrave 侵蚀分形（SIGGRAPH 1989）强调宽谷圆脊；Wenzel 高度雾（SIGGRAPH 2006）低洼聚雾、山顶清透但保留 40-70% 距离雾。
- **精确修改**：`sharp:1.0→0.35`；`snow:0xdfe8f1→0xb9c9d8`；四层 `snow:0.84/0.86/0.88/0.90→0.93/0.94/0.95/0.96`；
  `:338` → `col.multiplyScalar(0.48+dif*0.42)`；`:340` → `Math.min(0.82, cfg.atmo*0.42 + hf*(1-cfg.atmo*0.42) + 0.18)`；
  `:271` `radial=8→16`；`haze:'#a9c4d8'→'#6e93bd'`（向 HDR 地平线蓝靠拢）。
- **预期效果**：灰蓝岩体 + 少量蓝白顶雪 + 距离雾渐隐，白锥消失。

### 6. 天空/远山/雾色调不统一（P0-1 修复后必须跟着调）
- **现象**：即便 HDR 天空恢复，山体 haze 与雾色仍是"另一套色板"。
- **根因**：`Environment.js:74` skyTop `#1b5aa0`；`Lighting.js:37` fogColor `0xbcd0dc`；
  `SkyMountains.js:147` haze `#a9c4d8`；HDR 地平线实际是暖白蓝——四者互不相干。
- **3A 参照**：GT7 用"时间×天气"二维大气 LUT 统一天空/雾/反射；Forza 天空/雾/风同一系统。
- **精确修改**：以 HDR 地平线取样色为锚（建议 `0x9fc0d8`）；`Lighting.js:37 fogColor→0x9fc0d8`、
  `SkyMountains.js:147 haze→'#6e93bd'`（山体需比天空稍暗才有层次）；`Environment.js:74 skyHorizon→'#c8dce8'`。
  统一后 `Environment.js:688 exposure` 保持 0.9，勿再单独抬山体。
- **预期效果**：山脚融进地平线雾、山顶冷蓝，无"贴纸山"感。

### 7. 阴影贴图分辨率不足（阴影糊导致"赛道糊"的次因）
- **现象**：车影/护栏影边缘发虚，10m 外细节丢失。
- **根因**：`src/render/Lighting.js:40` `shadowExtent=170` → 正交范围 340m；`:41` `shadowMapSize=2048`
  → 每 texel 16.6cm；`:70` `sun.shadow.radius=2.2` 再软化。DF 评 GT7 老主机"离玩家不远就明显变糊"正是此病。
- **3A 参照**：Forza Motorsport 动态时间阴影 + RTAO（Turn 10 官方）；GT7 PS5 阴影级联质量明显提升。
- **精确修改**：`shadowExtent:170→95`、`shadowMapSize:2048→4096`（每 texel 4.6cm）、`radius:2.2→1.2`；
  在 `main.js:frame()` 中让 `sun.position/target` 随车位置平移（否则缩小范围后远处无影）。
  不建议引入完整 CSM（改动过大），单点跟踪即可。
- **预期效果**：车底/护栏阴影有清晰接触边，地面立体感回升。

### 8. 局部反射探针分辨率低且永不更新
- **现象**：车漆反射停在起点环境，跑远后赛道/看台不映在车上；"车与环境脱节"。
- **根因**：`src/render/SceneIntegration.js:42` `probeSize:256`；`:45` `reprobeDistance:0`（禁用移动重拍）；
  `:52` 只在天气切换重拍两次。GT7/Forza 都用动态探针（DF 指 GT7 动态探针系统）。
- **精确修改**：`probeSize:256→512`；`reprobeDistance:0→25`（每 25m 重拍一次，配合 `:426` 已有逻辑）；
  注意 `main.js:172` 已把 `syncEnvironmentToSky` 置空（HDRI 接管），保留即可，探针仍生效。
- **预期效果**：车身持续映射当前赛道/天空，真正融入环境。

### 9. 接触阴影偏弱，车有"浮起感"
- **现象**：gltf-45-paintfixed.png 车底阴影淡、方向性弱。
- **根因**：`SceneIntegration.js:46` `shadowSize:{x:3.6,z:5.8}` 略大于车身；`:49` `shadowYOffset:0.012`
  在颠簸路面可能与地面 z-fighting 或被地形起伏吞掉；`:82-85` 渐变中心 alpha 0.90 但 0.26 处已降到 0.66。
- **3A 参照**：three.js 官方 car 示例 `ferrari_ao.png` MultiplyBlending AO 贴片；Forza RTAO 显著改善车与地面接触。
- **精确修改**：`:48 shadowOpacity:1.0→1.0`（保持）；`:82-85` 渐变改为 `0.00→0.95, 0.26→0.80, 0.60→0.34, 1.00→0`；
  `:49 shadowYOffset:0.012→0.02`（更稳贴地）；`shadowSize` 改 `{x:3.9,z:6.2}` 稍包住车轮。
- **预期效果**：轮胎"压"进地面，车不再悬浮。

---

## 三、P2 可选精修（4 项）

### 10. 地表宏观磨损用 `texture2D` 采样，掠射角发糊
- **根因**：`TerrainMaterial.js:418-419` `texture2D(uMacro, vRoadWorldPos.xz*0.031/0.097)` 无显式梯度，
  路面以极小角度看时选到粗 mip，磨损/湿斑变成均匀色块。
- **修改**：改 `textureGrad(uMacro, uv, dFdx(uv), dFdy(uv))`；其中 `vec2 uv=vRoadWorldPos.xz*0.031`（第二层同）。
- **来源**：同 #2（iq tiling-and-blending 要求显式传原始 UV 梯度防 mip 撕裂）。

### 11. 调色预设把赛道"洗灰"
- **根因**：`main.js:108` `grade.setPreset('cinematic',true)`；`ColorGrade.js:196` `uShadowSat:0.45` 重度暗部去饱和。
- **修改**：赛车场景改 `setPreset('vivid-rally',true)`（`:224-234`：uContrast 1.19 / uSaturation 1.13 / uShadowSat 0.66），
  或把 cinematic 的 `uShadowSat` 单独提到 0.62。
- **来源**：GT7 高光色度渐隐但中灰保色相（SIGGRAPH 2025 Color Volume Mapping）。

### 12. Bloom 半径偏大，天空/赛道边缘泛白
- **根因**：`PostFX.js:109` `UnrealBloomPass(size, 0.35, 0.35, 1.15)`，radius 0.35 在 HDR 天空Region 产生宽晕。
- **修改**：`→ (size, 0.28, 0.18, 1.35)`；threshold 1.35 只让车灯/太阳 >1 的区域发光。
- **来源**：three.js `webgl_postprocessing_unreal_bloom` 官方示例；F1 去模糊指南建议关 bloom。

### 13. environmentIntensity 三方打架
- **根因**：`main.js:52` 设 0.75；`CloudHdri.js:112` 设 0.55；`Environment.js:689` 每帧覆盖成 0.42（`WEATHERS.clear`）。
- **修改**：P0-1 修复后，把 `Environment.js:79` `environmentIntensity:0.42→0.55` 与 `CloudHdri.js:37` 对齐；
  或 `Environment.js:689` 改为仅当 `scene.environment` 为 Color 生成的旧 PMREM 时才覆盖。
- **预期效果**：车漆反射亮度稳定，不再随天气代码路径跳变。

---

## 四、SOTA 对比说明（真实查证来源索引）

| 条目 | 查证来源 | 3A 事实 |
|---|---|---|
| #2 各向异性 | NVIDIA GPU Programming Guide §3.5.2；Real-Time Rendering 4th ed Fig.6.19（three.js anisotropy 示例） | 斜视地板/路面必须提高 AF；16:1 朝地平线更锐且几乎无锯齿 |
| #2 赛道糊 | Digital Foundry《Forza Motorsport tech review 2023》 | 原文："Texture filtering is unfortunately poor, leading to a lot of tracks looking blurry at an angle" |
| #2 纹理预算 | Digital Foundry《GT7 PS4/Pro 2022》 | GT7 各平台纹理质量/LOD/阴影级联分级；PS5 全面升一档 |
| #3 锐化/mip bias | Godot 4.3 分辨率缩放文档 | 启用 TAA 自动 -0.5 mip bias、FXAA -0.25；分辨率缩放自动负 bias |
| #3/#4 锐度 | Steam《Deblur F1 23》DF 社区指南 | AF 16x、Dynamic Resolution Off、Chromatic Aberration Off、 Motion Blur 0 |
| #4 AA 路线 | Digital Foundry《Forza Motorsport tech preview》 | FM7 4x MSAA 更锐；FM2023 改 TAA 更稳但不如 MSAA pristine |
| #5 山形 | Musgrave et al. SIGGRAPH 1989；C. Wenzel SIGGRAPH 2006 | 侵蚀分形宽谷圆脊；高度雾解析积分随高度衰减 |
| #6 大气统一 | GT7 SIGGRAPH 2025 Color Volume Mapping；Turn 10 官方 Forza 技术页 | 时间×天气 LUT 统一天空/雾/反射；程序化云雾风同系统 |
| #7 阴影 | Digital Foundry GT7/Forza 评测 | 动态阴影 + RTAO 改善车与赛道接触；低配阴影级联近处就糊 |
| #8 探针 | three.js 官方 `webgl_materials_car.html`；DF 对 GT7 探针的描述 | 官方同 HDR 做 IBL；GT7 动态探针映射到车漆 |
| #9 接触阴影 | three.js `ferrari_ao.png` MultiplyBlending；Forza RTAO | 官方 AO 贴片让车"坐"在地上 |
| #13 色彩管理 | three.js OutputPass 源码说明；ColorGrade.js:10-19 注释 | ACES + sRGB 只在 OutputPass 做一次；HDR 背景走同一 tonemap |

> 优先级逻辑：先让天空恢复真实云（#1），再解决路面采样（#2/#3/#4），再修山与雾的色调统一（#5/#6）。
> 这三项做完，画面会有"从玩具到 3A"的跃迁；#7-#13 是精修，可在验收时间窗内酌情取舍。
> **铁律**：每项改完必须由 visual-critic 用同一机位截图复核，且不破坏三硬指标（物理/碰撞/计分）。
