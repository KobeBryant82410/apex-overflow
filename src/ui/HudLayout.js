/**
 * APEX OVERFLOW — SOTA HUD Layout Controller
 * ==========================================
 * 只通过 CSS 改变现有 DOM 的布局/配色，不删除、不重建任何元素。
 *
 * 设计基线：1600×900。四角锚点用 px（安全边距），中央元素用 %，
 * 因此任意分辨率下都能保持"角落仪表 + 中央视野"的赛车 HUD 结构。
 *
 * v2 紧凑遥测舱（用户要求：仪表盘不再占大画面，合并成一个小方框）：
 *   速度 / 转速 / 挡位 / 油量 / 加速度 / 路面 全部收进同一个 `.cluster`
 *   面板（300×128px，单个角落），原「双大圆盘 + 燃油遥测面板」两个分区已合并。
 *
 * 三套主题：
 *   rally   （默认/推荐）遥测舱左下 + 地图右上（对角视线）
 *   circuit 遥测舱右下 + 地图左下（Forza Motorsport 式四角分区）
 *   minimal 仅保留遥测舱主读数（速度/挡位/转速）+ 地图，其余全隐
 *
 * 调用：
 *   import { applyHudLayout, setHudTheme } from './ui/HudLayout.js';
 *   applyHudLayout('rally');   // 启动时一次
 *   setHudTheme('circuit');    // 运行时切换
 *
 * 依据（实机 HUD 调研）：
 *   GT7           底部中央仪表 / 右上角赛道图  https://www.gran-turismo.com/us/gt7/manual/race/02
 *   Forza MS 2023 右下仪表 / 左下地图          https://m.mobile01.com/topicdetail.php?f=282&t=6842869
 *   DiRT Rally 2  右下仪表簇 / 无地图          https://www.racedepartment.com/downloads/dirt-rally-2-0-essentials-dash-for-simhub.41476
 *   Assetto Corsa 浮动 app，无固定位置          https://www.assettocorsa.net/forum/index.php?threads/hud.1911/
 *   Wreckfest     角落小地图，旋转+速度缩放      https://racedepartment.org/threads/wreckfest-mini-maps-are-coming.165828/
 * 详见 docs/HUD_DESIGN.md。
 */

export const HUD_THEMES = Object.freeze(['rally', 'circuit', 'minimal']);

const THEME_CLASS = Object.freeze({
  rally: 'hud-rally',
  circuit: 'hud-circuit',
  minimal: 'hud-minimal',
});

const STYLE_ID = 'apex-hud-layout-style';
const DEFAULT_THEME = 'rally';

let activeTheme = null;

/**
 * 注入的样式表。共享段负责"去网页化"与色板协调，主题段只负责落点。
 * 所有选择器均带 body.hud-themed 前缀，特定性高于 index.html 原始规则，
 * 因此无需触碰 index.html 即可覆盖其布局。
 */
export const HUD_LAYOUT_CSS = `
/* ===== APEX OVERFLOW | SOTA HUD LAYOUT (src/ui/HudLayout.js) ============ */

body.hud-themed{
  /* 与主场景（土黄赛道 / 蓝天 / 红车）协调的低饱和仪表盘色板 */
  --hud-hot:#ff5142;        /* 车体红：红区 / 罚分 / 连击 */
  --hud-amber:#e8ad4a;      /* 土黄：速度 / 检查点 / 燃油 */
  --hud-cyan:#58cfe4;       /* 天蓝：地图 / 中性遥测 */
  --hud-ink:#eaf1f8;        /* 主数字 */
  --hud-dim:#93a7bb;        /* 次级标签 */
  --hud-line:rgba(196,216,234,.16); /* 极细发丝线，取代 1px 白色描边 */
  --hud-scrim:linear-gradient(180deg,rgba(9,15,22,.68),rgba(5,9,14,.52));
}

/* ── 共享：消除"网页卡片感"，保留赛车遥测语言 ───────────────────────── */
body.hud-themed .chip{
  min-width:112px;padding:6px 14px 8px;
  background:var(--hud-scrim);
  clip-path:polygon(0 0,calc(100% - 7px) 0,100% 7px,100% 100%,7px 100%,0 calc(100% - 7px));
  box-shadow:inset 0 0 0 1px var(--hud-line),inset 0 0 16px rgba(0,0,0,.45),0 6px 16px rgba(0,0,0,.30);
}
body.hud-themed .chip::before{width:20px;height:2px;background:var(--hud-amber);box-shadow:0 0 8px var(--hud-amber)}
body.hud-themed .chip .k{color:var(--hud-dim);font-size:9px}
body.hud-themed .chip .v{color:var(--hud-ink);font-size:21px;text-shadow:0 0 14px rgba(88,207,228,.24)}
body.hud-themed .chip.cp .v{color:var(--hud-amber)}

body.hud-themed .penalty-tag{background:rgba(58,10,8,.86);color:#ff8a7e;
  box-shadow:inset 0 0 0 1px rgba(255,81,66,.60)}

body.hud-themed .progress i{background:#131c26;transform:skewX(-18deg);width:24px;height:5px;
  box-shadow:inset 0 0 0 1px var(--hud-line)}
body.hud-themed .progress i.on{background:var(--hud-cyan);box-shadow:0 0 10px rgba(88,207,228,.80)}
body.hud-themed .progress i.done{background:var(--hud-amber);box-shadow:0 0 8px rgba(232,173,74,.50)}

body.hud-themed .minimap{
  background:var(--hud-scrim);
  clip-path:polygon(0 0,calc(100% - 9px) 0,100% 9px,100% 100%,9px 100%,0 calc(100% - 9px));
  box-shadow:inset 0 0 0 1px var(--hud-line),inset 0 2px 0 var(--hud-cyan),0 8px 22px rgba(0,0,0,.35);
}
body.hud-themed .mm-title{color:var(--hud-dim)}
body.hud-themed .mm-title::after{color:var(--hud-hot)}
body.hud-themed #minimap{background:#070d14;box-shadow:inset 0 0 0 1px rgba(196,216,234,.12)}
body.hud-themed .mm-legend{color:var(--hud-dim)}

body.hud-themed .combo .x{color:var(--hud-hot);text-shadow:0 0 20px rgba(255,81,66,.55)}
body.hud-themed .combo .lbl{color:var(--hud-dim)}
body.hud-themed .toast .big{color:var(--hud-amber)}
body.hud-themed .toast .sub{color:var(--hud-ink)}
body.hud-themed .toast.warning .big{color:var(--hud-hot)}
body.hud-themed .toast.warning .sub{color:#ffb3ad}

/* ── 紧凑遥测舱 + 氮气技能条 ──────────────────────────────────────────────
   hud-polish 起：遥测舱与 #nosWidget 的完整视觉（烟色玻璃 / 金属渐变读数 /
   细刻度表环 / 平滑油量槽 / 状态辉光）统一由 index.html 的 HUD 样式表定义，
   这里不再用 body.hud-themed 去覆盖它们（此前两层样式互相打架，改一处漏一处）。
   本文件只负责：非遥测舱的共享色板协调 + 三套主题的落点（下方主题段）。 */

body.hud-themed .hint{color:#72869c;text-shadow:0 1px 3px rgba(0,0,0,.90)}
body.hud-themed .swarm{
  background:var(--hud-scrim);
  box-shadow:inset 0 0 0 1px var(--hud-line),inset 2px 0 0 var(--hud-cyan),0 8px 22px rgba(0,0,0,.35);
}

/* ── 主题 1 / 推荐：rally — 遥测舱左下，地图右上（对角视线） ───────────── */
body.hud-rally .cluster{left:22px;right:auto;bottom:20px}
body.hud-rally .minimap{left:auto;right:24px;top:18px;width:200px}
body.hud-rally #minimap{width:176px;height:176px}
body.hud-rally .combo{right:24px;top:250px}
body.hud-rally .hint{left:auto;right:24px;bottom:18px}
body.hud-rally .topbar{top:18px}
body.hud-rally .progress{top:94px}
body.hud-rally .penalty-tag{top:62px}

/* ── 主题 2：circuit — 遥测舱右下，地图左下（Forza 四角分区） ──────────── */
body.hud-circuit .cluster{left:auto;right:22px;bottom:20px}
body.hud-circuit .minimap{right:auto;left:24px;top:auto;bottom:20px;width:200px}
body.hud-circuit #minimap{width:176px;height:176px}
body.hud-circuit .combo{right:24px;top:120px}
body.hud-circuit .hint{display:none}
body.hud-circuit .topbar{top:18px}
body.hud-circuit .progress{top:94px}
body.hud-circuit .penalty-tag{top:62px}

/* ── 主题 3：minimal — 只留速度/挡位/转速主读数 + 地图（对角线） ──────── */
body.hud-minimal .cluster{left:auto;right:22px;bottom:20px}
body.hud-minimal .shift,
body.hud-minimal .rpmbar,
body.hud-minimal .dash-foot{display:none}
body.hud-minimal .minimap{right:auto;left:24px;top:auto;bottom:20px;width:200px}
body.hud-minimal #minimap{width:176px;height:176px}
body.hud-minimal .topbar,
body.hud-minimal .penalty-tag,
body.hud-minimal .progress,
body.hud-minimal .swarm,
body.hud-minimal .combo,
body.hud-minimal .toast,
body.hud-minimal .hint{display:none !important}
`;

function injectStyle() {
  let style = document.getElementById(STYLE_ID);
  if (!style) {
    style = document.createElement('style');
    style.id = STYLE_ID;
    (document.head || document.documentElement).appendChild(style);
  }
  style.textContent = HUD_LAYOUT_CSS;
  return style;
}

/**
 * 应用布局主题。幂等：重复调用只切换 body 上的类，不重复注入样式。
 * @param {'rally'|'circuit'|'minimal'} themeId
 * @returns {string} 实际生效的主题 id（非法值回退到 'rally'）
 */
export function applyHudLayout(themeId = DEFAULT_THEME) {
  const theme = HUD_THEMES.includes(themeId) ? themeId : DEFAULT_THEME;
  injectStyle();
  const body = document.body;
  body.classList.add('hud-themed');
  for (const t of HUD_THEMES) body.classList.remove(THEME_CLASS[t]);
  body.classList.add(THEME_CLASS[theme]);
  body.dataset.hudTheme = theme;
  activeTheme = theme;
  return theme;
}

/** 运行时切换主题，语义同 applyHudLayout。 */
export function setHudTheme(id) {
  return applyHudLayout(id);
}

/** 当前生效主题（未调用过 applyHudLayout 时返回默认值）。 */
export function getHudTheme() {
  return activeTheme || DEFAULT_THEME;
}

export default applyHudLayout;
