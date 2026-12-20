# APEX OVERFLOW — 告警 / 提示动效设计（SOTA）

> 负责人：motion-designer ｜ 目标文件：`src/ui/HudEffects.js` ｜ 配套阅读：`docs/HUD_DESIGN.md`
>
> 用户原始诉求：**「冲出赛道的文字非常静态、非常垃圾、不够动态、不够好玩、没有文字审美。」**
> 本文先查证 3A 赛车游戏真实做法，再给出本项目的动效方案与 SOTA 对比。

---

## 0. 结论先行

静态淡入淡出（当前 `Hud.showToast()`：`classList.add('show')` + 1.5s 后移除）只完成了「把字显示出来」，没有完成「让玩家在 0.2 秒内感知危险类型、方向、紧迫度与后续动作」。3A 竞速游戏的告警是**分阶段、空间化、多通道、有节律**的：GT7 刹车提示是「仪表变红 → 闪烁 → 赛道红线淡出」的时间结构；Forza 的 Activity Feed 是九类可开关的通知队列；iRacing 的旗语是持续闪烁的图形状态；DiRT 用副驾驶语音按车速提前量呼叫。本文把这些原则落地为四种可打断、帧率无关的 CSS transform/opacity/clip-path 动效。

---

## 1. 3A 赛车游戏告警 / 提示实机调研（已查证）

### 1.1 Forza Motorsport（FRR 处罚与 Activity Feed）

- 官方 Update 13 说明：Forza Race Regulations 在 UI 通知里**显示碰撞严重程度**，Off-Track 通知会给出 **Small / Large / Max Time Gain** 的判定结果，罚时是按获利时间缩放的。也就是说提示不是一行死字，而是带**分级语义**的动态通知。[来源](https://forza.net/news/forza-motorsport-update-13-release-notes)
- 官方无障碍文档：In-Race Activity Feed 实时播报经验、升级、罚时、取消资格、跳圈等 **9 类事件**，每类可单独开关；且**同时有语音播报**作为冗余通道。[来源](https://support.forza.net/hc/en-us/articles/46524064744851-Forza-Motorsport-Accessibility-Support)
- Forza Motorsport 7 的 HUD 选项包含 `WRONG WAY WARNING`、`TRACK CAUTION`、`PIT MERGE WARNINGS`、`PROXIMITY ARROWS`；社区总结其赛道线用**蓝=安全 / 黄=警告 / 红=违规**的颜色语义，并有 ribbon 与 markers 两种风格。[来源](https://forums.forza.net/t/race-regulations-system-and-revised-track-limits-in-fm7/73662/321?page=17)

**启发**：告警要有分级、有颜色语义、有状态持续性，而且是消息栈而非单点淡入。

### 1.2 Gran Turismo 7（赛道限制 / 刹车警告）

- 官方《跑车浪漫旅 7》线上手册明确写：刹车建议出现时「**红色文字会开始闪烁，仪表板也会转成红色**」；赛道制动区是路面红线，速度降下来后**红线逐渐淡出**；最后一圈、最快圈速均有触发式通知；左右两侧红色半圆是盲点指示灯。[来源](https://www.gran-turismo.com/tw/gt7/manual/race/02)
- 官方 Beyond the Apex：Braking Area 是路面红线，进入后随速度下降**渐隐**；Braking Indicator 则是**仪表中心变红 → 开始闪烁**提示准备刹车。[来源](https://eu.gran-turismo.com/gr/gt7/apex/how_to_get_started/using_driver_assistance/01)

**启发**：同一个告警有「预告—主事件—消退」三段，且用屏幕空间位置（路面、仪表、左右半弧）编码信息，玩家用余光即可定位。

### 1.3 DiRT Rally 2.0（赛道边界 / 节奏）

- DiRT 的核心反馈不是屏幕文字，而是副驾驶 pace notes：按弯道等级、距离、收窄/放开、jump/crest 呼叫，并有屏幕图标卡与声音同步；玩家可调「下一步提示」开关。[来源](https://simulatorshub.com/how-to-use-in-game-feedback-to-improve-your-driving-technique-in-dirt-rally-20)
- 玩家与社区讨论强调节奏是核心：呼叫应按车速给出提前量（例如 50km/h 提前约 0.5s、100km/h 提前约 1s），高速段语速加快；玩家抱怨「节奏太慢、角度太晚」正说明时序设计的重要性。[来源](https://www.peakd.com/hive-140217/@kahlon/game-review-dirt-rally-2-0-off-road-racing)

**启发**：告警本质是**时间结构**。「什么时候来、来多快、何时结束」比「写了什么字」更影响体验。

### 1.4 Wreckfest（撞击 / 伤害提示）

- Wreckfest 2 早期试玩：每次碰撞/冲撞都会在**屏幕角落弹出小消息**，如 “Radiator leak / Engine damage / Head gasket blown / Transmission damage / Wheel falls off”，即状态化的伤害通知流。[来源](https://0xzx.com/2025032611115385925.html)
- 官方 Update #9：改进可视化损伤与碰撞形状，装甲区破坏后受伤更重；官方玩法说明 HUD 以**车辆健康/伤害**为中心（总体血条 + 发动机/轮胎/底盘组件血条，对手头顶血条），并有红色状态变化。[来源](https://thqnordic.com/news/wreckfest-content-update-9-full-changelog)

**启发**：撞击是「事件弹窗 + 持续状态」的组合，危险程度靠颜色与部件位置传达，而非单一文字。

### 1.5 补充：运营型赛车（Assetto Corsa Competizione / iRacing / RaceRoom）

- ACC 违规按 `W / LR / DT / SG / PR / DQ` 逐级升级，MFD 集中管理罚则与策略；官方更新里出现过倒计时期间**脉动的 Drive 按钮**、前两圈**隐藏不稳定 delta 以防闪烁**、赛后罚则标签**由红转灰**表示已结算（据 ACC 官方 patch notes 与社区整理，逐帧参数未公开）。
- iRacing 官方 SDK 的 `SessionFlags` 位域说明 **waving flags 在 Sim UI 里显示为闪烁的旗形图形**（不是静态文字），黑旗等罚则有优先级排序与 Crew Chief 语音冗余（据 iRacing 官方文档与 SDK 说明）。
- RaceRoom 2026-11 更新是「动态 HUD 状态」的直证：`STRIKE 1/3`、`STRIKE 2/3` 在 HUD 停留 10 秒；slow-down 时 HUD 同时显示**待还秒数、剩余时间、以及当前速度对比正常速度的条（低于白标变绿）**。[来源](https://steamdb.info/patchnotes/26483082)

### 1.6 通用 UI 动效原则（解释性依据）

- 游戏 UI 动效指南：缓动让运动自然；**登场先快后慢、退场先慢后快**，加速度段短、减速段长；纯淡入变化平缓，不适合做突发转场；较小尺寸元素 100–200ms，出场比入场更快。[来源](https://gameanimation.info/archives/5418)、[来源](https://gameanimation.info/archives/5479)
- 12 条动画原则的 UI 转译：Anticipation（预备）、Staging（一次只聚焦一件事、错峰 0.05–0.15s）、Follow through（拖尾/过冲）、Exaggeration（稀有事件才夸张）、Timing（micro 100–200ms）、**只动画 transform/opacity 以留在合成器**并尊重 `prefers-reduced-motion`。[来源](https://github.com/c2p-cmd/animation-ux-principles/blob/HEAD/skills/animation-ux-principles/SKILL.md)
- Motion 三支柱：Intent / Narrative（before-action-after）/ Craft；Energetic（体育、游戏）原型为 100–250ms、强减速、15–30% 过冲；Urgency 为 100–200ms 直线强减速。[来源](https://github.com/kelvinkosbab/AppBootstrapAI/blob/main/.claude/skills/motion-design-pro/references/principles.md)

---

## 2. 为什么「静态淡入淡出文字」不够

| 缺失的维度 | 静态淡入淡出的表现 | 3A 做法 |
|---|---|---|
| Anticipation 预动 | 事件发生后字才出现，零提前量 | GT7 路面红线 / 仪表变红、DiRT 提前呼叫 |
| Ease / Overshoot | 只有 opacity 线性变化，没有冲击感 | 先快后慢登场 + 10~20% 过冲（游戏型） |
| Staging 空间感 | 文本孤零零在屏幕中部，与触发源无关 | 左右盲点弧、路面标线、邻近箭头、角落栈 |
| 注意力分级 | 所有事件同一套表现，紧急与 trivial 无差别 | Forza 九类可开关队列、iRacing 旗语优先级 |
| 节律 / 状态 | 出现—停留—消失一条平线 | 变红→闪烁→淡出、心跳、脉动、倒计时 |
| 多通道冗余 | 只有视觉文字 | 语音 Crew Chief / 副驾驶、DualSense 震动 |

此外当前实现还有两个硬伤：① `showToast` 反复调用只会重置 timer，**旧提示会被瞬间顶掉**，没有中断过场；② 副标题罚分 `-55/s` 是固定字符串，玩家看不到罚分实时累加的过程，失去「危险正在发生」的感觉。

---

## 3. 本项目的动效设计（`src/ui/HudEffects.js`）

### 3.1 总体架构

- 只操作现有 `#toast` / `#toastBig` / `#toastSub`；`<style id="hud-fx-style-v1">` 幂等注入 head；装饰层 `#hud-fx-layer` 只创建一次。
- `createHudEffects()` 返回 `{ showToast(title, sub, type), update(dt), setEnabled(bool) }`。
- 每条提示是一个状态对象 `{ t, duration, render, roll, combo, reduced }`，`update(dt)` 累积 `t` 调用对应 render。**新 showToast 直接覆盖 active**，天然可打断。
- 所有动态值写入 `transform / opacity / clip-path / visibility`；用 `translate3d` 触发合成层；无 `setInterval`、无 CSS keyframes。
- 大 `dt`（切标签页）钳制到 0.1s；正常帧率下动画进度完全由 dt 决定，30/60/144Hz 表现一致。
- 检测 `prefers-reduced-motion`：关闭 glitch、残影、条纹滚动，保留位移/缩放/颜色编码（可访问性降级）。

### 3.2 四种时间线

| 类型 | 时长 | 入场 (Anticipation) | 保持 ( rhythm ) | 退场 |
|---|---|---|---|---|
| **warning** 冲出赛道 | 2.2s | 0–0.2s：两条红色警示条用 `clip-path` 从左右扫入；文字 scale 1.14→1、上移 14px；斜切条纹淡入 | 0.2–1.55s：条纹以 46px/s 滚动；边框亮度 14Hz 脉冲；文字每 1/13s 取确定性伪随机 dx/dy 抖动，18% 概率出现切片 glitch；副标题罚分从 0 滚动到目标值（0.78s easeOutCubic） | 1.55–2.2s：`scale 1→0.84` + 上移 18px 快速收缩，警示条反向扫出 |
| **trick** 漂移 / 空翻 | 1.7s | 0–0.34s：金色文字 `easeOutBack(s=1.9)` 从 0.42 弹到 1（约 6% 过冲后 settle）；两层残影慢半拍向左拖尾 | 得分数字 0→目标滚动 0.55s；标题含 `x2/×3` 时叠加衰减正弦脉冲（连击倍数放大） | 1.28–1.7s：上移 22px、缩至 0.94、淡出 |
| **checkpoint** | 1.35s | 青色圆环+对勾 `clip-path` 从左向右扫过并带 -40°→0° 旋转；文字从下方 26px 滑入 | 对勾保持，副标题分数滚动 | 0.98–1.35s：上移淡出 |
| **danger** 低油量 / 碰撞 | 1.9s | 四条红边从屏外压入（0.28s `easeOutBack`） | 1s 周期双拍心跳 `0.055·Gauss(u;0.1,0.06)+0.03·Gauss(u;0.34,0.07)` 驱动 scale 1→1.055→1→1.03→1；边框 10Hz 明灭；文字轻微抖动 | 1.52–1.9s：四边撤回、淡出 |

### 3.3 与现有 HUD 的兼容

- `Hud.showToast` 由主代理改为转发到本模块；`Hud.update` 保留原 timer 逻辑也不会冲突（本模块每帧内联写 opacity/transform 覆盖 `.toast.show`）。
- `#hud-fx-layer` 为绝对定位、尺寸 `inset:-16px -30px`、`pointer-events:none`，不参与原有布局与点击。
- 主题化 `body.hud-themed .toast ...` 只作用于文本颜色，本模块在 showToast 时内联覆盖，视觉一致（红/金/青语义与 `HUD_DESIGN.md` 配色一致）。
- DOM 不存在时 `ensure()` 返回 false，所有 API 静默无操作（SSR / 单元测试友好）。

---

## 4.【SOTA 对比说明】

> 为什么本方案优于静态淡入淡出（逐条对应第 1、2 节查证的实践）

| 维度 | 旧实现：静态淡入淡出 | 本方案 `HudEffects.js` | 对标 3A 依据 |
|---|---|---|---|
| **预动 / 时间结构** | 无；事件后 0.18s 淡入 | 每条提示「扫入/弹入/压入 → 保持节律 → 快速扫出」三段式，入场 ≤340ms、出场 ≤650ms | GT7 变红→闪烁→淡出；gameanimation.info「登场先快后慢、退场先慢后快」 |
| **过冲 / 缓动** | opacity 线性，无加速度变化 | `easeOutCubic` 入场、`easeInCubic` 出场、`easeOutBack` 过冲 6%，符合游戏型 10–20% 过冲区间的克制端 | 12 原则 Slow in & slow out / Overshoot；Motion Principles「Energetic 100–250ms、强减速、过冲」 |
| **空间感 / Staging** | 一块文本，无方向 | 警示条左右扫入、对勾从左扫过、危险边框四向压入、残影向左拖尾——方向本身编码语义 | GT7 盲点半弧 / 路面红线；Forza proximity arrows；Staging「一次只聚焦一件事」 |
| **注意力分级** | warning 与普通提示只差颜色 | 4 类各自时长、曲线、图层、亮度节律；danger 心跳脉冲、warning glitch 紧迫感、trick 金色庆祝、checkpoint 青色确认 | Forza 九类通知分级；iRacing 旗语优先级；ACC 隐藏不稳定 delta 防闪烁 |
| **节律 / 状态感** | 静止 1.5s | 条纹 46px/s 滚动、边框 14Hz 脉冲、glitch 1/13s 步、心跳双拍、连击衰减脉冲——形成可预期的时序 | iRacing waving flags 闪烁状态；ACC 倒计时脉动；Wreckfest 事件弹窗 + 持续血条 |
| **信息量** | 副标题固定字符串 | 数字滚动（罚分/得分/检查点奖励）实时递增，玩家看到「正在发生」而非「已发生」 | Forza FRR 在通知里给分级与罚时；RaceRoom slowdown 显示待还秒数/倒计时/速度条 |
| **中断与节奏** | 直接重置 timer，无过场 | 新 showToast 覆盖 active 并先 resetDecor，旧提示的装饰不残留；不会两层叠加 | Forza Activity Feed 消息栈语义 |
| **可访问性 / 性能** | 纯 opacity 过渡，reduced-motion 下几乎无信息 | 只合成 transform/opacity/clip-path；reduced-motion 降级保留颜色与位置；`will-change` 预提升合成层 | 12 原则「animate transform and opacity only / respect prefers-reduced-motion」 |

**一句话总结**：旧方案是「把结果贴在屏幕上」，本方案是「用时间、方向、颜色和节律把事件的性质演出来」——这正是 GT7 / Forza / iRacing / Wreckfest 在做的，也是 UI 动效原则所指的 SOTA。

---

## 5. 集成方式（主代理执行）

```js
import { createHudEffects } from '../ui/HudEffects.js';

const hudFx = createHudEffects();

// 帧循环（main.js 已有 dt）
hudFx.update(dt);

// 触发提示（Hud.js 的 showToast 转发）
hudFx.showToast('冲出赛道 OFF TRACK', '罚分 -55/s', 'warning');
hudFx.showToast('DRIFT +240', '+240', 'trick');
hudFx.showToast('CHECKPOINT 2/8', '+100', 'checkpoint');
hudFx.showToast('ENGINE DAMAGE', '危险', 'danger');

// 可选：暂停/结算时关闭
hudFx.setEnabled(false);
```

类型速查：`warning` 红（冲出赛道 / 违规）、`trick` 金（漂移 / 空翻）、`checkpoint` 青（检查点）、`danger` 深红（低油量 / 碰撞）。未知 type 回退为 `warning`。

---

## 6. 参考链接（全部经 WebFetch / WebSearch 查证）

1. Forza Motorsport Update 13 Release Notes（FRR 通知分级） — https://forza.net/news/forza-motorsport-update-13-release-notes
2. Forza Motorsport Accessibility Support（Activity Feed 九类 + 语音冗余） — https://support.forza.net/hc/en-us/articles/46524064744851-Forza-Motorsport-Accessibility-Support
3. FM7 Race Regulations / Track Limits 社区讨论（赛道线颜色语义、HUD 选项） — https://forums.forza.net/t/race-regulations-system-and-revised-track-limits-in-fm7/73662/321?page=17
4. GT7 线上手册・竞赛画面（红字闪烁 / 仪表变红 / 最后一圈通知） — https://www.gran-turismo.com/tw/gt7/manual/race/02
5. GT7 Beyond the Apex・Braking（路面红线渐隐 / 仪表闪烁） — https://eu.gran-turismo.com/gr/gt7/apex/how_to_get_started/using_driver_assistance/01
6. DiRT Rally 2.0 In-Game Feedback（视觉/声音/遥测多通道） — https://simulatorshub.com/how-to-use-in-game-feedback-to-improve-your-driving-technique-in-dirt-rally-20
7. DiRT Rally 2.0 Review（无地图、靠自身返回赛道等边界反馈语境） — https://www.peakd.com/hive-140217/@kahlon/game-review-dirt-rally-2-0-off-road-racing
8. Wreckfest 2 Early Access 试玩（角落弹出的伤害消息流） — https://0xzx.com/2025032611115385925.html
9. Wreckfest Content Update #9 Changelog（伤害系统 / 可视化损伤） — https://thqnordic.com/news/wreckfest-content-update-9-full-changelog
10. RaceRoom Slow Down Penalties 更新（HUD 待还秒数 / 倒计时条 / STRIKE 1/3） — https://steamdb.info/patchnotes/26483082
11. Game UI Motion：Timing, Amount of Change, and Easing — https://gameanimation.info/archives/5418
12. Game UI Motion：Subtle UI Motions（缓动 / 预备动作 / 过冲） — https://gameanimation.info/archives/5479
13. Animation & UX principles（12 原则 / transform+opacity / reduced-motion） — https://github.com/c2p-cmd/animation-ux-principles/blob/HEAD/skills/animation-ux-principles/SKILL.md
14. Motion Principles（三支柱 / Energetic 原型 / 过冲区间） — https://github.com/kelvinkosbab/AppBootstrapAI/blob/main/.claude/skills/motion-design-pro/references/principles.md

> 证据边界：各游戏官方公开的主要是行为规则、通知分类与颜色语义，逐帧动画曲线/时长参数并未公开。本文中的具体毫秒数、缓动系数属于依据通用 UI 动效原则与本项目节奏做出的工程取值，不作为各游戏的官方规范引用。
