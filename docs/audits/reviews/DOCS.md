# 项目文档交接审查（docs-audit，只读）

> 审查对象：`PROJECT_HANDOFF.md` + `docs/` 全部 22 份文档（约 2481 行）+ 源码/配置交叉核对。日期 2026-12-19。
> 结论：**文档丰富但不足以让另一个 AI 独立、无歧义地接手。**

## 一、已具备（可用部分）
- **运行方式**：HANDOFF §一与 `package.json` 一致——`npm run dev`(5180)/`build`/`preview` + 3 条测试命令齐全。
- **架构**：HANDOFF §二目录树 + 各 docs 的模块接口/接线点（`createCrowd`、`createCloudSky`、`syncEnvironmentToSky` 等）清晰。
- **目标与质量口径**：§六用户原话 + §五质量关卡（visual-critic 三硬指标）。
- **技术债素材**：CODE/CAMERA/WATER/AUDIO/RENDER_AUDIT 五份审查含 `file:line` 级 P0/P1 建议，质量高。
- **调研链**：SOTA/VEHICLE_FORM/WHEEL_SOTA/PHYSICS 等大多标注一手来源（【实测】/【推算】）。

## 二、致命缺口（阻碍接手）
1. **状态自相矛盾**：HANDOFF §三同时存在「可交付版」与「历史·进行中」（car-director 重建 CarModel.js、植被纸片感、远山、P0 闭环待确认）。新旧两处对同一模块给出不同结论，新 AI 无法判定现状。TaskList 46 项 pending 只存在于团队任务系统，未落盘成文档。
2. **已知问题无统一清单与状态**：P0 散落 5 份审查文档，无「已修/未修/待复测」标记。交叉核对源码发现审查 P0 仍开放：`Environment.js:689` 仍无条件覆写 `environmentIntensity`（CODE.md #2），main.js 9 处 `catch→console.warn` 静默降级仍在（CODE.md #10）。与「可交付版」结论直接冲突。
3. **文件所有权缺失**：仅 §五按角色粗分组，无 per-file owner 表；`Vehicle.js`/`Terrain.js`/`main.js` 等归属不清，改后由谁复测不明。
4. **无版本控制**：目录非 git 仓库，无 commit/回滚点，接手者无法追溯改动。
5. **无操作/游戏说明**：无 README、无操作提示文档；按键仅见 `Input.js` 与 HANDOFF §二一行（WASD/空格/R/C/Tab）。用户要求第 6 项与微任务 38 未完成。
6. **断链**：HANDOFF §四列 `docs/SOURCES.md`，实际文件为 `reference/SOURCES.md`。
7. **目录树过期**：§二漏列已存在的 `GltfCar.js`、`CloudHdri/CloudSky/CloudVolumetric.js`、`ColorGrade.js`、`SceneIntegration.js`、`Crowd.js`、`TrackDressing.js`、`GaugeEnhancer/GaugeTextures.js` 等 10+ 文件。
8. **验收标准不可执行**：三硬指标无量化脚本/截图 manifest；截图散落 `docs/screenshots/` 与根目录，无「截图↔build 版本」对应。测试入口只列 3 条，`scripts/selfcheck-car.mjs`、`tests/_e2e_*.tmp.mjs` 用途未说明。（第 10 轮已补齐：最终截图与 JSON/日志见 `docs/screenshots/`、`.collab/root_qa/` 与 `docs/ACCEPTANCE.md` 第 15 章。）

## 三、补全建议（按优先级）
- P0：将 §三重写为单一「当前状态表」（模块｜状态｜证据截图/测试｜责任人｜日期），删除或归档矛盾的历史「进行中」。
- P0：建 `docs/REVIEWS/OPEN_ISSUES.md` 汇总各审查 P0/P1，每条标状态+复测人+回链原审查 `file:line`。
- P0：加 per-file OWNERS 表（src/ 每文件→owner→是否需 visual-critic 复核）。
- P1：新增 `README.md`（运行/操作/按键/评分规则/调试入口 `window.__game`）。
- P1：修正断链 `docs/SOURCES.md`→`reference/SOURCES.md`；同步更新目录树。
- P1：初始化 git（至少保留带时间戳的 dist 快照）保证可回滚。
- P2：把三硬指标固化为脚本或截图基线清单并标注 build 时间；补齐 selfcheck/Playwright 测试说明。

**一句话**：素材充足、结论可信，但缺「唯一现状真相 + 问题状态机 + 责任归属」，接手者需先做上述 P0 三项才能真正独立接手。
