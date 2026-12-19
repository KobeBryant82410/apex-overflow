/**
 * HudEffects.js — Apple HIG 风格轻量提示控制器
 *
 * 新界面把提示的视觉（毛玻璃、圆角、色彩、动效）全部交给 index.html 的语义化
 * `.toast` 样式；本模块只负责文字、类型标记与帧率无关的显示时长，不再注入
 * 任何内联样式或旧版 glitch 装饰层，也不覆盖系统 `prefers-reduced-motion`。
 *
 * API:
 *   const fx = createHudEffects();
 *   fx.showToast(title, sub, type); // type: 'warning'|'trick'|'checkpoint'|'danger'
 *   fx.update(dt);
 *   fx.setEnabled(bool);
 */

const DURATION = {
  warning: 2.2,
  danger: 1.9,
  trick: 1.7,
  checkpoint: 1.35,
};

export function createHudEffects() {
  let enabled = true;
  let remaining = 0;
  let toast = null;
  let big = null;
  let subEl = null;

  function ensure() {
    if (toast) return true;
    toast = document.getElementById('toast');
    big = document.getElementById('toastBig');
    subEl = document.getElementById('toastSub');
    return !!(toast && big && subEl);
  }

  function hide() {
    remaining = 0;
    if (!toast) return;
    toast.classList.remove('show');
    toast.dataset.kind = '';
  }

  function showToast(title, sub, type) {
    if (!enabled || !ensure()) return;
    const kind = DURATION[type] ? type : 'warning';
    big.textContent = String(title ?? '');
    subEl.textContent = String(sub ?? '');
    // 清掉旧版可能写入的内联颜色，让语义化样式与高对比模式接管
    big.style.color = '';
    subEl.style.color = '';
    toast.classList.toggle('warning', kind === 'warning' || kind === 'danger');
    toast.dataset.kind = kind;
    toast.classList.add('show');
    remaining = DURATION[kind];
  }

  function update(dt) {
    if (!toast || remaining <= 0) return;
    const step = Number.isFinite(dt) ? Math.min(Math.max(dt, 0), 0.1) : 0;
    remaining -= step;
    if (remaining <= 0) hide();
  }

  function setEnabled(value) {
    enabled = !!value;
    if (!enabled) hide();
  }

  return { showToast, update, setEnabled };
}

export default createHudEffects;
