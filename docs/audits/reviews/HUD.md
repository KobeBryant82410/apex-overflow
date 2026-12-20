# HUD 专业度审查（hud-audit）

审查范围：`src/ui/Hud.js`、`index.html`、`src/ui/HudLayout.js`、`src/ui/GaugeTextures.js`
方式：源码走查 + playwright 实机截图（1600×900，rally 主题；历史截图 `docs/screenshots/hud-audit-*.png` 未随第 10 轮清理保留）

## 结论
仪表/燃油/小地图四角分区的"去网页化"做得扎实，接近 GT7/Forza 遥测语言；但**中央 toast 提示层是当前最大违和点**——它横贯视野、文字镜像重叠、层级喧宾夺主，是"网页弹窗感"残留最重的一处。整体信息层级清晰、无严重常驻遮挡（中央视野基本干净），但提示层与常驻 hint 需收敛。

## 优点
- 双圆盘仪表：270°刻度+数字+红区弧+弹簧阻尼指针+10灯换挡灯，机械感强（`Hud.js:85-160`、`index.html:272-310`）。
- 燃油 12 段量化、低油异常驱动告警，规避连续网页进度条（`Hud.js:253-259`）。
- GaugeTextures 分层材质（拉丝底/指针/玻璃罩）方向正确，程序化无外链（`GaugeTextures.js`）。
- HudLayout 三主题（rally/circuit/minimal）+ 角落锚点，中央视野留白合理（`HudLayout.js:129-169`）。

## 问题
**P0 视野遮挡（最严重）**
1. toast 弹出为横跨约 70% 屏宽的大黑底横条，位于 y≈30% 正前方视野，正好压住赛道/检查点门（`hud-audit-toast2.png`）。3A 赛车提示应轻量靠边，绝不横贯驾驶视线。
2. toast 与顶部 progress 进度条、CP 信息落在同一垂直带，提示出现时三者层级打架。

**P1 专业度/观感**
3. toast 标题用 3 份残影 ghost 叠加（`HudEffects.js:432-437`），"漂移 DRIFT"出现镜像/重叠糊字，观感像渲染错误；warning 与 trick 共用同一横条，主次不分（`hud-audit-toast.png`）。
4. 右下 hint 操作提示全程常驻（`index.html:270`），10px 灰字贴边，是"网页教程"残留，3A 游戏应开场后淡出或移入暂停菜单。
5. 中英双语标签密集（用时 TIME / 燃油 FUEL / 路面 SURFACE），噪音偏高；字体主体为 Consolas 等宽，偏技术风而非赛车仪表窄体。

**P2 信息层级**
6. 顶栏 TIME/SCORE/CP 三块等权（`index.html:233-237`），时间未突出；赛车核心应为时间/名次，分数是特技附加项，宜降权。
7. 罚分为瞬时闪现、低油仅靠油条变红+小灯（`Hud.js:208-259`），缺可追溯的常驻状态与续航估算。

## 建议
- 将 toast 收敛为右下/左下轻量堆叠（宽 ≤320px）或压到屏幕底部 15% 高度，避开地平线；warning 用红色小徽标+短文案，特技分做浮字消失。
- 修正 HudEffects 残影：减少 ghost 份数与不透明度，保证主标题清晰；warning 与 trick 用不同版式区分权重。
- hint 开场数秒后淡出或仅暂停页显示；顶栏放大 TIME、弱化 SCORE/CP。
- 低油告警补续航/剩余距离；小地图图例可在熟悉后自动隐藏以减负。

（注：历史截图 `deliverable-driving.png` 中的镜像文字/青色大弧为旧版本遗留，当前实况已不复现，故不计入现版本问题。）
