/**
 * 环境 / 天气 / 背景 设置面板
 * ------------------------------------------------------------------
 * 只操作 index.html 里预留的 #settingsPanel 占位容器，向其中注入面板 DOM。
 * 齿轮按钮或 Esc 键呼出/收起；点击卡片调用 envManager.setWeather / setBackground。
 * 样式为深色玻璃质感的游戏设置界面（CSS 在 index.html 末尾定义）。
 *
 * 用法：createWeatherPanel(envManager);
 */

import {
  TUNE_FIELDS, TUNE_PRESETS, BEST_TUNE, clampTune, loadTune, saveTune, applyTune,
  matchPreset, formatTuneValue, estimateTune, getPreset,
} from '../game/Tuning.js';

const WEATHERS = [
  { id: 'clear', name: '晴朗', en: 'CLEAR', swatch: 'linear-gradient(160deg,#1b5aa0 0%,#5b9fd4 52%,#d3e3ee 100%)', note: '蓝天 · 暖阳 · 低雾' },
  { id: 'sunset', name: '黄昏', en: 'SUNSET', swatch: 'linear-gradient(160deg,#241f4a 0%,#9c4a5e 52%,#ff9a56 100%)', note: '橙红 · 低角度长影' },
  { id: 'overcast', name: '阴天', en: 'OVERCAST', swatch: 'linear-gradient(160deg,#7c8794 0%,#a4adb7 52%,#c6ccd2 100%)', note: '灰白 · 弱光 · 软影' },
  { id: 'fog', name: '浓雾', en: 'DENSE FOG', swatch: 'linear-gradient(160deg,#a6abae 0%,#c0c4c6 55%,#d6d8d8 100%)', note: '灰白 · 高密度散射' },
  { id: 'night', name: '夜晚', en: 'NIGHT', swatch: 'linear-gradient(160deg,#04081b 0%,#0c1a38 52%,#20304e 100%)', note: '深蓝 · 冷月 · 车灯' },
];

const BACKGROUNDS = [
  { id: 'mountains', name: '雪山', en: 'MOUNTAINS', swatch: 'linear-gradient(180deg,#cdd9df 0%,#8b97a7 46%,#586373 66%,#6f6250 100%)', note: '雪峰 · 冷峻山谷' },
  { id: 'desert', name: '沙丘', en: 'DESERT', swatch: 'linear-gradient(180deg,#ecc48a 0%,#d0a366 46%,#b07e3e 70%,#a87c4c 100%)', note: '暖沙 · 起伏沙丘' },
  { id: 'coast', name: '海岸', en: 'COAST', swatch: 'linear-gradient(180deg,#a6d0cc 0%,#3e8a92 46%,#1c5f6c 72%,#206b7a 100%)', note: '碧海 · 远岛' },
  { id: 'city', name: '城市', en: 'CITY', swatch: 'linear-gradient(180deg,#8190a0 0%,#48586a 46%,#2b3949 72%,#28323f 100%)', note: '霓虹 · 天际线' },
];

const GEAR_SVG = '<svg viewBox="0 0 24 24" aria-hidden="true"><path fill="currentColor" d="M19.4 13a7.8 7.8 0 0 0 0-2l2.1-1.6a.5.5 0 0 0 .1-.6l-2-3.4a.5.5 0 0 0-.6-.2l-2.5 1a7.6 7.6 0 0 0-1.7-1L14.5 2.5a.5.5 0 0 0-.5-.4h-4a.5.5 0 0 0-.5.4L9.2 5.2a7.6 7.6 0 0 0-1.7 1l-2.5-1a.5.5 0 0 0-.6.2l-2 3.4a.5.5 0 0 0 .1.6L4.6 11a7.8 7.8 0 0 0 0 2l-2.1 1.6a.5.5 0 0 0-.1.6l2 3.4a.5.5 0 0 0 .6.2l2.5-1a7.6 7.6 0 0 0 1.7 1l.3 2.7a.5.5 0 0 0 .5.4h4a.5.5 0 0 0 .5-.4l.3-2.7a7.6 7.6 0 0 0 1.7-1l2.5 1a.5.5 0 0 0 .6-.2l2-3.4a.5.5 0 0 0-.1-.6L19.4 13zM12 15.5A3.5 3.5 0 1 1 12 8.5a3.5 3.5 0 0 1 0 7z"/></svg>';

export function createWeatherPanel(envManager, options = {}) {
  const opts = options && typeof options === 'object' ? options : {};
  let host = document.getElementById('settingsPanel');
  if (!host) {
    host = document.createElement('div');
    host.id = 'settingsPanel';
    document.body.appendChild(host);
  }

  const weatherIds = envManager?.weatherOptions || WEATHERS.map((w) => w.id);
  const bgIds = envManager?.backgroundOptions || BACKGROUNDS.map((b) => b.id);
  const pick = (list, id) => list.find((x) => x.id === id) || list[0];
  const tuneTargets = { vehicle: opts.vehicle || null, abilities: opts.abilities || null };
  let tuneState = clampTune(opts.tune || loadTune());
  applyTune(tuneState, tuneTargets);

  const tunePresetHtml = TUNE_PRESETS.map((preset) => (
    `<button type="button" class="tune-preset" data-preset="${preset.id}" aria-pressed="false" title="${preset.description}">${preset.name}<small>${preset.en}</small></button>`
  )).join('');
  const tuneRowsHtml = TUNE_FIELDS.map((field) => `
    <label class="tune-row" for="tune-${field.key}">
      <span class="tune-row-head">
        <span class="tune-name">${field.label}</span>
        <output class="tune-output" id="tune-out-${field.key}" for="tune-${field.key}"></output>
      </span>
      <input type="range" id="tune-${field.key}" data-tune-key="${field.key}" min="${field.min}" max="${field.max}" step="${field.step}" aria-describedby="tune-hint-${field.key}">
      <span class="tune-hint" id="tune-hint-${field.key}">${field.hint}</span>
    </label>`).join('');

  const card = (item, kind) => `
    <button type="button" class="wp-card" data-kind="${kind}" data-id="${item.id}" aria-pressed="false">
      <span class="wp-thumb" style="background:${item.swatch}"></span>
      <span class="wp-meta"><b>${item.name}</b><i>${item.en}</i><em>${item.note}</em></span>
      <span class="wp-check" aria-hidden="true">✓</span>
    </button>`;

  host.innerHTML = `
    <button type="button" class="wp-gear" id="wpGear" aria-label="环境与天气设置" title="环境与天气设置 / ENV SETTINGS">${GEAR_SVG}</button>
    <div class="wp-modal" id="wpModal" role="dialog" aria-modal="true" aria-labelledby="wpTitle">
      <div class="wp-backdrop" id="wpBackdrop"></div>
      <div class="wp-card-panel">
        <div class="wp-head">
          <div>
            <div class="wp-eyebrow">RENDER SETTINGS · 渲染设置</div>
            <div class="wp-title" id="wpTitle">环境与天气 <span>ENVIRONMENT</span></div>
          </div>
          <button type="button" class="wp-close" id="wpClose" aria-label="关闭环境设置" title="关闭（Esc）">✕</button>
        </div>
        <div class="wp-tabs" role="tablist" aria-label="设置类别">
          <button type="button" class="wp-tab active" data-tab="weather" role="tab" aria-selected="true">天气 WEATHER</button>
          <button type="button" class="wp-tab" data-tab="background" role="tab" aria-selected="false">背景 SCENERY</button>
          <button type="button" class="wp-tab" data-tab="tune" role="tab" aria-selected="false">车辆调校 TUNING</button>
        </div>
        <div class="wp-scroll">
          <div class="wp-grid" id="wpWeatherGrid" role="tabpanel" aria-label="天气">${weatherIds.map((id) => card(pick(WEATHERS, id), 'weather')).join('')}</div>
          <div class="wp-grid wp-hidden" id="wpBgGrid" role="tabpanel" aria-label="背景">${bgIds.map((id) => card(pick(BACKGROUNDS, id), 'background')).join('')}</div>
          <div class="wp-grid wp-hidden wp-tune-panel" id="wpTuneGrid" role="tabpanel" aria-label="车辆调校">
            <div class="tune-head">
              <div class="tune-head-copy">
                <div class="tune-title">动力总成调校 · <span id="tunePresetName">${BEST_TUNE.name}</span></div>
                <p class="tune-desc" id="tunePresetDesc">${BEST_TUNE.description}</p>
              </div>
              <div class="tune-metrics" id="tuneMetrics" aria-live="polite"></div>
            </div>
            <div class="tune-presets" role="group" aria-label="调校预设">${tunePresetHtml}</div>
            <div class="tune-list">${tuneRowsHtml}</div>
            <div class="tune-actions">
              <button type="button" class="button primary tune-best-btn" id="tuneResetBest">恢复最佳调校</button>
              <span class="tune-save-note" id="tuneSaveNote">自动保存到本机</span>
            </div>
          </div>
        </div>
        <div class="wp-foot"><span class="wp-dot"></span><span>选择即生效 · 点击卡片切换 · Esc 关闭</span><span class="wp-status" id="wpStatus"></span></div>
      </div>
    </div>`;

  const modal = host.querySelector('#wpModal');
  const status = host.querySelector('#wpStatus');
  const titleEl = host.querySelector('#wpTitle');
  const eyebrowEl = host.querySelector('.wp-eyebrow');
  const footHintEl = host.querySelector('.wp-foot > span:nth-child(2)');
  const tabBtns = [...host.querySelectorAll('.wp-tab')];
  const grids = {
    weather: host.querySelector('#wpWeatherGrid'),
    background: host.querySelector('#wpBgGrid'),
    tune: host.querySelector('#wpTuneGrid'),
  };
  const tuneInputs = [...host.querySelectorAll('[data-tune-key]')];
  const tunePresetBtns = [...host.querySelectorAll('[data-preset]')];
  const tunePresetName = host.querySelector('#tunePresetName');
  const tunePresetDesc = host.querySelector('#tunePresetDesc');
  const tuneMetrics = host.querySelector('#tuneMetrics');
  const tuneSaveNote = host.querySelector('#tuneSaveNote');
  const tuneTab = host.querySelector('.wp-tab[data-tab="tune"]');

  function syncSelection() {
    const state = envManager?.getState?.() || { weather: weatherIds[0], background: bgIds[0] };
    host.querySelectorAll('.wp-card').forEach((el) => {
      const on = (el.dataset.kind === 'weather' && el.dataset.id === state.weather)
        || (el.dataset.kind === 'background' && el.dataset.id === state.background);
      el.classList.toggle('active', on);
      el.setAttribute('aria-pressed', on ? 'true' : 'false');
    });
    if (!tuneTab?.classList.contains('active')) {
      status.textContent = `${pick(WEATHERS, state.weather).name} / ${pick(BACKGROUNDS, state.background).name}`;
    }
  }

  function syncTuneUi() {
    const preset = matchPreset(tuneState);
    for (const input of tuneInputs) {
      const key = input.dataset.tuneKey;
      const value = tuneState[key];
      input.value = String(value);
      const output = host.querySelector(`#tune-out-${key}`);
      if (output) output.textContent = formatTuneValue(key, value);
    }
    for (const btn of tunePresetBtns) {
      const on = !!preset && btn.dataset.preset === preset.id;
      btn.classList.toggle('active', on);
      btn.setAttribute('aria-pressed', on ? 'true' : 'false');
    }
    const info = preset || {
      name: '自定义调校', en: 'CUSTOM',
      description: '当前为手动调校参数；可随时切换预设或恢复最佳调校。',
    };
    if (tunePresetName) tunePresetName.textContent = `${info.name} · ${info.en}`;
    if (tunePresetDesc) tunePresetDesc.textContent = preset ? BEST_TUNE.id === preset.id ? `${preset.description}（默认发车调校）` : preset.description : info.description;
    const metrics = estimateTune(tuneState);
    if (tuneMetrics) {
      tuneMetrics.innerHTML = `
        <div><span>一挡轮端扭矩</span><strong>${(metrics.peakWheelTorque / 1000).toFixed(1)} kN·m</strong></div>
        <div><span>峰值功率估算</span><strong>${Math.round(metrics.peakPowerKw)} kW</strong></div>
        <div><span>6 挡红线车速</span><strong>${Math.round(metrics.gearTopSpeed)} km/h</strong></div>`;
    }
    if (tuneSaveNote) tuneSaveNote.textContent = preset && preset.id === BEST_TUNE.id
      ? '自动保存 · 默认最佳调校'
      : preset ? '自动保存 · 预设调校' : '自动保存 · 自定义调校';
    if (tuneTab?.classList.contains('active')) {
      status.textContent = `${info.name} · ${formatTuneValue('maxTorque', tuneState.maxTorque)}`;
    }
  }

  function commitTune(next, note = '') {
    tuneState = clampTune(next);
    applyTune(tuneState, tuneTargets);
    saveTune(tuneState);
    syncTuneUi();
    if (note && tuneSaveNote) tuneSaveNote.textContent = note;
    if (typeof opts.onTuneChange === 'function') {
      try {
        opts.onTuneChange({ ...tuneState, preset: matchPreset(tuneState)?.id || 'custom' });
      } catch {
        // 回调异常不影响调校生效
      }
    }
  }

  function toggle(force) {
    const open = typeof force === 'boolean' ? force : !modal.classList.contains('open');
    modal.classList.toggle('open', open);
    host.classList.toggle('wp-active', open);
    if (open) { syncSelection(); syncTuneUi(); }
  }

  function syncHeader(tab) {
    const tuning = tab === 'tune';
    if (eyebrowEl) eyebrowEl.textContent = tuning ? 'VEHICLE TUNING · 车辆调校' : 'RENDER SETTINGS · 渲染设置';
    if (titleEl) titleEl.innerHTML = tuning ? '车辆调校 <span>TUNING</span>' : '环境与天气 <span>ENVIRONMENT</span>';
    if (footHintEl) footHintEl.textContent = tuning ? '拖动即生效 · 自动保存 · Esc 关闭' : '选择即生效 · 点击卡片切换 · Esc 关闭';
  }

  host.querySelector('#wpGear').addEventListener('click', () => toggle());
  host.querySelector('#wpClose').addEventListener('click', () => toggle(false));
  host.querySelector('#wpBackdrop').addEventListener('click', () => toggle(false));

  tabBtns.forEach((btn) => {
    btn.addEventListener('click', () => {
      tabBtns.forEach((b) => b.classList.toggle('active', b === btn));
      tabBtns.forEach((b) => b.setAttribute('aria-selected', b === btn ? 'true' : 'false'));
      const tab = btn.dataset.tab;
      grids.weather.classList.toggle('wp-hidden', tab !== 'weather');
      grids.background.classList.toggle('wp-hidden', tab !== 'background');
      grids.tune?.classList.toggle('wp-hidden', tab !== 'tune');
      syncHeader(tab);
      if (tab === 'tune') syncTuneUi(); else syncSelection();
    });
  });

  for (const input of tuneInputs) {
    input.addEventListener('input', () => {
      commitTune({ ...tuneState, [input.dataset.tuneKey]: Number(input.value) });
    });
  }
  for (const btn of tunePresetBtns) {
    btn.addEventListener('click', () => {
      const preset = getPreset(btn.dataset.preset);
      if (!preset) return;
      commitTune(preset, `已应用预设 · ${preset.name}`);
    });
  }
  host.querySelector('#tuneResetBest')?.addEventListener('click', () => {
    commitTune(BEST_TUNE, `已恢复默认 · ${BEST_TUNE.name}`);
  });

  host.querySelectorAll('.wp-card').forEach((el) => {
    el.addEventListener('click', () => {
      const { kind, id } = el.dataset;
      if (kind === 'weather') envManager?.setWeather?.(id);
      else envManager?.setBackground?.(id);
      syncSelection();
    });
  });

  window.addEventListener('keydown', (e) => {
    if (e.code === 'Escape' || e.key === 'Escape') {
      if (!modal.classList.contains('open')) return;
      e.preventDefault();
      toggle(false);
    }
  });

  syncSelection(); // 默认隐藏，选中态与初始状态一致
  syncTuneUi();

  function setTune(next) {
    commitTune(next, `已应用 · ${matchPreset(next)?.name || '自定义调校'}`);
    return { ...tuneState, preset: matchPreset(tuneState)?.id || 'custom' };
  }

  return {
    toggle,
    isOpen: () => modal.classList.contains('open'),
    getTune: () => ({ ...tuneState, preset: matchPreset(tuneState)?.id || 'custom' }),
    applyTune: setTune,
    applyPreset: (id) => {
      const preset = getPreset(id);
      return preset ? setTune(preset) : null;
    },
  };
}
