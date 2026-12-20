# UX 审查：首屏与开始界面（ux-audit）

结论：首屏存在「加载屏过早消失 → 按钮提前可见但不可点 → 全程无进度反馈」三连问题。约 6.8MB 资源（ferrari.glb 1.7M + 4×HDR ≈5.1M + Draco decoder）加载期间，用户面对黑底开始界面和一个点了没反应的「点火出发」按钮；加载/渲染失败时错误提示也可能被先前隐藏的 loading 吞掉。操作键位清单完整，但核心目标规则与设置入口缺失。建议 P0 修复后再交付。

## 审查范围与方法
只读审查：index.html:181–231（遮罩/loading/开始卡片）、src/main.js:34–276（boot 时序）、src/vehicle/GltfCar.js、src/render/CloudHdri.js、src/ui/Hud.js、src/core/Input.js、src/game/Scoring.js。资源体积实测：`public/models/ferrari.glb` 1.7M；`public/sky/*.hdr` 1.1–1.4M ×4。未修改 src/。

## P0（必修）
1. **加载屏提前消失**：main.js:36 在 `await RAPIER.init()` 后立刻 `loading.style.display='none'`，但 GLB+Draco（main.js:98）、5 张 HDR+PMREM（main.js:153–154）都在之后才 await。用户看到的是黑底 + 开始卡片，而非「正在加载」。应把隐藏时机移到所有 await 完成后。
2. **按钮假可点**：startOverlay（index.html:313）从 HTML 起就可见，但 `startBtn` 的 click 监听到 main.js:183（所有 await 之后）才绑定。加载窗口内按钮 `cursor:pointer`（index.html:204）却无响应，极易被误判为卡死。修复第 1 条可缓解，仍建议加 disabled 态 + 「资源就绪」文案。
3. **失败反馈不可见**：`boot().catch`（main.js:272–276）只改 `#loading.textContent`，而 display 早在 line 36 被设为 none；若在 RAPIER.init 之后失败（如 WebGL 创建异常），错误信息不会显示，用户只见到无响应界面且无重试入口。catch 中应恢复 display 并提供可点重试。

## P1（体验缺口）
4. **全程无进度**：`#loading` 是单行静态文案（index.html:231），GLTFLoader.loadAsync（GltfCar.js:88）与 HDRLoader（CloudHdri.js:126–147，onProgress 传 undefined）都未接进度回调。建议分阶段反馈（物理初始化 → 车模/Draco → 天空 HDR → 装配完成）+ 百分比/进度条，至少给出「请勿关闭页面」与当前阶段。
5. **目标与规则缺失**：lede 只提漂移/后空翻与最短时间（index.html:317），没说明核心目标「按序通过 10 个检查点冲线」，也没解释罚分、燃油耗尽后果；HUD 的 `CP 0/10`（index.html:236）玩家不知何意。开始界面应补一段目标/规则要点。
6. **隐藏操作未告知**：Tab 切蜂群侧栏（Input.js:18）、左上齿轮切换天气/时段（index.html:351–356）、方向键替代 WASD，均未在开始界面提示。

## P2（打磨）
7. 无键盘发起：只能鼠标点「点火出发」，建议支持 Enter/Space 快捷开始。
8. 设置齿轮 z-index:80（index.html:348）高于 loading 的 50（index.html:215）；若按建议延长 loading 显示，齿轮会浮在加载屏上且可点，应就绪前隐藏。
9. 点火即计时、无倒计时或「GO」提示（main.js:183–188 / Scoring.js:30,41–44），新手易愣神丢时间；建议加 3-2-1 或起步保护。
10. 纯键盘操作、无触屏方案；如面向移动端需补虚拟按键或在开始界面标注「需键盘」。

## 改进优先级
先修 P0 的加载时机、按钮可用态与失败反馈，再补 P1 的进度反馈与目标说明，P2 视工期取舍。本次审查只读，未改动 src/。
