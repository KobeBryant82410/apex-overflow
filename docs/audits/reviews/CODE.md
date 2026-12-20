# 代码健壮性审查（code-audit，只读）

## 范围
审查 src/ 全部 35 个 JS 文件（约 13.2k 行）。搜索 TODO/FIXME、console.warn、catch 吞错、硬编码魔数、重复代码，并核查资源生命周期、逐帧分配与错误处理。**未发现任何 TODO/FIXME 标记**；`console.warn` 共 18 处，其中 main.js 9 处为启动期静默吞错。多数模块自带 `dispose()`，但主流程从不调用。未修改 src/。

## 最严重的 10 个问题（按严重度）

1. **Terrain.js:1065 逻辑反转（最高）**：`if (!this.legacyCrowdEnabled) this._animateCrowd(t)`，而 main.js:90 设 `terrain.legacyCrowdEnabled=false` 意在“停用旧胶囊体人群”——条件反而成立，旧人群整批实例矩阵每帧仍被更新（且网格未入场景，纯浪费）。修：改为 `if (this.legacyCrowdEnabled)`，或彻底删除 Terrain.js:859-900/992-1021 的旧人群构建与动画（与 Crowd.js 重复）。

2. **Environment.js:689 每帧覆盖 HDRI 反射强度**：`scene.environmentIntensity = cur.environmentIntensity` 无条件执行，冲掉 CloudHdri.js:112 按天气设置的 intensity（clear 0.55 / night 0.22），夜景反射永远偏亮。修：与 :692 的 `externalSkyActive` 判断合并，`if (scene.userData.externalSkyActive) return;` 提前到覆盖 environmentIntensity 之前。

3. **Environment.js:666,740-743 隐藏天空仍重绘**：`drawSky()` 每 0.08s（约 12fps）全量重画 Canvas 渐变/云/剪影并置 `skyTexture.needsUpdate=true`，但 main.js:158 已把天空球 `visible=false` 交给 HDR 天空 → 每帧 CPU 绘制 + GPU 贴图上传全浪费。修：在 drawSky() 开头加 `externalSkyActive` 早退，或 update() 中跳过限流重绘。

4. **逐帧堆分配（GC 抖动）**：`Vehicle.position/quaternion` getter（Vehicle.js:77-78）每次访问 new 对象；ChaseCamera.js:32,45-46,52,55 每帧 6 次 clone/new；Scoring.js:51,58,77,80,85-87,94,104 空中每帧最多 9 次；main.js:226,259 再取 2 次。合计每帧 15-30 个短命对象。修：参考现有 `Vehicle._tmp`/Crowd.js:47 的做法，缓存 `_pos/_quat` 复用，或提供 `getPosition(out)`；`Scoring` 把 `_prevQ`/axis/车体轴复用为成员临时量。

5. **main.js:111 丢弃 pass 未释放（GPU 泄漏）**：`fx.composer.passes[2] = grade.pass` 直接替换 PostFX.js:112 创建的 ShaderPass，旧 pass 的 material/FullScreenQuad 永不 dispose。修：替换前 `fx.composer.passes[2].dispose?.()`，或让 PostFX 不创建该 pass（由 ColorGrade 独占）。

6. **main.js:137-138,161-162,177-178 monkey-patch 层层包裹**：`setWeather` 被连续 bind 包裹两次，任一子系统 try/catch 失败（如 sceneIntegration skipped）都会留下半截包装；HMR/重入会无限叠加。修：改为显式事件分发（`envManager.onWeatherChange(cb)`）一次性注册，避免改写对象方法。

7. **Audio.js:63-83 自动化事件累积**：约 10 个参数 `setTargetAtTime` 每帧调用（~600 次/秒）且从不 `cancelScheduledValues`，长时间运行音频参数时间线膨胀；`stop()`（:86-89）只淡出不停止振荡器/BufferSource、不 close ctx。修：节流到 20Hz 或先 cancel 再设定；补 `dispose()` 停止节点并 `ctx.close()`。

8. **CloudHdri.js:143-146,191-193 静默失败 + 显存占用**：加载失败仅 `console.warn` 并 resolve(null)，全部失败时只剩占位纯色且无用户反馈；main.js:153 `preloadAll:true` 常驻缓存 5 张 1k HDR + 5 个 PMREM RT（数十 MB）。修：失败回退 clear 并在 HUD 提示；改为按需加载 + 限制缓存数。

9. **GltfCar.js:74-81 依赖私有 API**：覆写 `draco._loadLibrary` 绕过公开接口，three.js 升级即失效；fetch 无超时，失败仅回退程序化车模无提示。修：改用 `setDecoderPath()`/`setDecoderConfig()` 指向 public/ 本地解码器。

10. **main.js:64-180 九处 `catch → console.warn` 静默降级**：地形材质、远山、植被、人群、小地图、天气、云、场景整合任一失败都继续运行，用户只看到残缺画面且无诊断入口（与微任务27“控制台零错误”冲突）。修：集中 `reportError(system,e)`，P0 子系统失败弹启动错误，P1 toast 提示并允许重试。

## 其他遗留（次要）
- 重复代码：Terrain.js:673-900 仍构建旧山/旧云/旧树/旧人群后因注释“不再加入场景”丢弃（与 SkyMountains/Environment/Vegetation/Crowd 重复），启动期 CPU/内存白耗；应删。
- 硬编码魔数散落：Scoring.js:106 `dist>15.5`、main.js:227 `|x|>200`、main.js:104-105 `samples=4`、CloudVolumetric.js:322 `SphereGeometry(760)`；建议集中进 Config.js。
- Effects.js:109-112 每帧无条件标记 4 个属性 `needsUpdate`，空闲时仍上传约 115KB/帧；应在有存活粒子时才置脏。

**结论**：无致命崩溃路径，但存在 1 处逻辑反转、2 处 HDR 天空/反射被覆盖、1 处 GPU pass 泄漏与显著的逐帧 GC 压力；建议按 1-3、5 优先修复。
