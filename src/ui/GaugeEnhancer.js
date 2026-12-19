import { createGaugeTextureSet } from './GaugeTextures.js';

/**
 * 安全注入仪表纹理：不改动 index.html 的 SVG 结构，只用 CSS 给现有元素叠加金属拉丝/玻璃罩/燃油槽纹理。
 * 这是"叠加层"，任何一步失败都不影响原 HUD 正常工作。
 */
export function enhanceGauges() {
  try {
    const tex = createGaugeTextureSet();
    const style = document.createElement('style');
    style.id = 'gauge-enhancer-style';
    // 用 CSS 变量传 data URL（避免超长内联样式）
    const root = document.documentElement;
    root.style.setProperty('--gauge-face-rpm', `url("${tex.faceRpm}")`);
    root.style.setProperty('--gauge-face-speed', `url("${tex.faceSpeed}")`);
    root.style.setProperty('--gauge-glass', `url("${tex.glass}")`);
    root.style.setProperty('--gauge-fuel', `url("${tex.fuelBar}")`);

    style.textContent = `
      .gauge { background-image: var(--gauge-face-rpm); background-size: cover; background-position: center; }
      .gauge:last-child { background-image: var(--gauge-face-speed); }
      .gauge::after {
        content:""; position:absolute; inset:0; border-radius:50%;
        background-image: var(--gauge-glass); background-size: cover;
        opacity:.5; pointer-events:none; z-index:3;
      }
      .bar { background-image: var(--gauge-fuel); background-size: 100% 100%; }
    `;
    document.head.appendChild(style);
    return true;
  } catch (e) {
    console.warn('gauge enhancer skipped', e);
    return false;
  }
}
