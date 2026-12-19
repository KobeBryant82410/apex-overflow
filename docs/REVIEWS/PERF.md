# 性能审查 · PERF（只读审查 + 实测）

> 审查人：perf-audit｜2026-12-19｜基线：`src/` 逐行 + 浏览器 `window.__game.renderer.info` 实测。
> 方法：Chrome headless（软件 GL），`info.autoReset=false`，每帧手动 reset，取 120 帧中位数；
> 绝对 ms 受软件渲染影响，但 draw call / triangles 计数与 GPU 无关，可作权威依据。
> SOTA 查证：three.js r180 迁移指南、3d-asset.com r180 实测（10k props：Mesh 9555→Instanced 21 call）、官方 postprocessing/PMREM 指南。
## 一、实测基线（静止起步、整帧含阴影+后处理）

| 指标 | 实测值 |
|---|---|
| render.calls | **487** |
| render.triangles | **2,402,789（2.4M）** |
| render.points | 2400（粒子池满配） |
| memory.geometries / textures / programs | 187 / 68 / 57（稳定，无泄漏） |
| 帧间隔 中位 / p95 / max | ~35ms / ~48ms / ~51ms |

几何普查：车 51 mesh/358,788 面；植被 23 mesh/258,270 面；人群 2 mesh/60,464 面；
远山 4 mesh/16,384 面；其余 Group 132 mesh/178,600 面。静态仅 ~0.88M 面却渲染 2.4M——
2.7× 放大来自多 pass（阴影+透射+后处理全屏），这是核心矛盾。

## 二、子系统归因（隐藏该对象的降幅 = 其整帧开销）
| 子系统 | 降幅 calls | 降幅 tris |
|---|---|---|
| 车（含玻璃透射） | −269 | **−1,580,000** |
| 植被 Vegetation | −60 | −709,000 |
| 阴影 shadowMap | −72 | −630,000 |
| 人群 Crowd | −5 | −167,000 |
| 远山 SkyMountains | −8 | −24,000 |
| Bloom | −13 | ~0（纯填充率） |

**关键实验**：仅把车玻璃 `transmission:1.0→0` → calls 487→**356**、tris 2.4M→**1.70M**，
即玻璃透射单独逼迫整个不透明场景重渲一遍（+131 call / +700k 面）。这是全项目单点最大浪费。

## 三、优化建议（按收益排序，精确到文件:行；均不改 src/，由 team-lead 执行）

1. **【P0】车玻璃去 transmission** — `src/vehicle/GltfCar.js:110-114`：
   `transmission:1.0` 改为 `transparent:true, opacity:0.3, depthWrite:false`，靠 envMap 反射伪造玻璃。
   预估：**−131 calls / −700k 面（−29% 三角面）**，全项目最大单点收益。

2. **【P0】车精细件不投影** — `src/vehicle/GltfCar.js:184-191`：
   51 个 mesh 全 `castShadow=true`，359k 面在阴影 pass 重画。仅保留车身主壳投影，轮毂/内饰/后视镜关闭。
   预估：阴影 pass **−30~50 calls / −200k 面**。

3. **【P0】植被开启空间剔除** — `src/world/Vegetation.js:825,869`：
   23 个 InstancedMesh + 草/石全 `frustumCulled=false`，每帧无条件提交 60 call / 709k 面。
   按 64m 赛道分段拆成多个 InstancedMesh（SOTA 做法），或设 `frustumCulled=true`+计算包围球。
   预估：典型视角 **−30~40 calls / −300k 面**。

4. **【P1】阴影贴图降配 + 跟随车** — `src/render/Lighting.js:41-42`：
   `shadowMapSize:2048→1024` + `radius`（r182+ 前向兼容），`shadowExtent:170→95` 并让 sun.target 跟随车。
   预估：**−630k 面**（阴影是第二大面源）。⚠️ 与 render-director 的 4096 画质诉求冲突，需 team-lead 裁决取舍。

5. **【P1】Bloom 半分辨率 + MSAA 降档** — `src/render/PostFX.js:109`、`src/main.js:104-105`：
   UnrealBloomPass 内部 RT 改 `size/2`；MSAA 4x@DPR1.75 带宽极高，低配档退 2x 或 FXAA。
   预估：集成显卡上 **显著填充率收益**（Bloom 13 全屏 pass + MSAA 4× 采样）。

6. **【P1】收窄植被 LOD 抖动带** — `src/world/Vegetation.js:898-934`：
   69~92m 内近/远两级同时绘制（`discard` 抖动），far 期间 overdraw 翻倍。带窄至 6~10m 或改硬切。
   预估：中远景 **−100k~200k 面**。

7. **【P2】天空重绘降频** — `src/render/Environment.js:738-743`：
   `drawSky()` 每 0.08s 重画 1024×512 CanvasTexture 并上传，纯 CPU 开销。降至 0.2s 或仅天气/云偏移时重绘。
   预估：CPU 主线程减负，GPU 计数不变。

8. **【P2】人群实例属性按需上传** — `src/world/Crowd.js:451-454`：
   6 个 InstancedBufferAttribute 每帧全量 `needsUpdate`（270 人）。为 30Hz 节流或仅在 count 变化时上传。
   预估：小幅 CPU 收益（draw call 已最优=2，无需动）。

9. **【P2】粒子池按需更新** — `src/fx/Effects.js:97-113`：
   2400 点每帧全量更新 4 个 attribute，多数为死粒子。仅上传 active 区间 + `geometry.setDrawRange`。
   预估：小幅 CPU/带宽收益。

10. **【保持】PMREM/探针现状正确** — `src/main.js:50-52`、`src/render/SceneIntegration.js:282-330`
    （CubeCamera 6 面 + PMREM，仅天气/首帧重拍）。⚠️ 反对把 `reprobeDistance` 调到 25：
    `SceneIntegration.js:426` 每 25m 触发 6 次全场景渲染，必致卡顿；若要动态反射用 128px 探针+六帧分摊。

## 四、结论
首要矛盾不是几何量大，而是**玻璃透射 + 阴影 + 植被无剔除三处重复渲染**，合计 ~2.1M 面冗余。
仅做 #1+#2+#3 即可把基线从 487 call / 2.4M 面压到约 **320 call / 1.4M 面**，预计帧时降 30%+。
按 P0→P1→P2 改，每项用同一 `renderer.info` 脚本复测，以帧时而非计数为准。
