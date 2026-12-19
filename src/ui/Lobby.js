import { ACTIVE_TRACK, TRACKS, getTrack } from '../world/TrackSpec.js';
import { trackSummary } from './LiveMonitor.js';

const STORAGE_KEY = 'apex.track';
const DIFFICULTY_LABEL = { 1: '入门', 2: '进阶', 3: '专家' };
const SURFACE_LABEL = { asphalt: '沥青', gravel: '沙石', mud: '泥地' };

const $ = (id) => document.getElementById(id);
const clamp = (value, min, max) => Math.max(min, Math.min(max, value));

function formatMeters(value) {
  const meters = Math.max(0, Number(value) || 0);
  return meters >= 1000 ? `${(meters / 1000).toFixed(2)} km` : `${Math.round(meters)} m`;
}

function formatElevation(track) {
  // 完整赛道对象（TRACKS）没有 elevationRange 摘要字段，直接沿路线采样真实高差。
  if (Array.isArray(track.route) && typeof track.heightAt === 'function') {
    let lo = Infinity, hi = -Infinity;
    for (const point of track.route) {
      const h = Number(track.heightAt(point.x, point.z));
      if (!Number.isFinite(h)) continue;
      if (h < lo) lo = h;
      if (h > hi) hi = h;
    }
    if (Number.isFinite(lo) && Number.isFinite(hi) && hi > lo) return `${Math.round(hi - lo)} m`;
  }
  const range = Number(track.elevationRange ?? track.elevation?.range);
  if (Number.isFinite(range) && range > 0) return `${Math.round(range)} m`;
  const span = Number(track.elevation?.span);
  if (Number.isFinite(span) && span > 0) return `${Math.round(span)} m`;
  if (Number.isFinite(Number(track.elevation?.min)) && Number.isFinite(Number(track.elevation?.max))) {
    return `${Math.round(track.elevation.max - track.elevation.min)} m`;
  }
  return '—';
}

function readStoredTrack() {
  try {
    const value = localStorage.getItem(STORAGE_KEY);
    return value && getTrack(value) ? value : null;
  } catch {
    return null;
  }
}

function storeTrack(id) {
  try {
    localStorage.setItem(STORAGE_KEY, id);
  } catch {
    // Private mode / file protocol restrictions should not block play.
  }
}

function difficultyBars(level) {
  const value = clamp(Math.round(Number(level) || 1), 1, 3);
  return `<span class="difficulty-bars" aria-hidden="true">${[1, 2, 3].map((n) => `<i class="${n <= value ? 'on' : ''}"></i>`).join('')}</span>`;
}

function surfaceDots(surfaces) {
  const order = ['asphalt', 'gravel', 'mud'];
  return order
    .filter((id) => Array.isArray(surfaces) && surfaces.includes(id))
    .map((id) => `<i class="surf-dot ${id}" title="${SURFACE_LABEL[id]}" aria-label="${SURFACE_LABEL[id]}"></i>`)
    .join('');
}

function routePath(route, width, height, padding = 12) {
  if (!Array.isArray(route) || route.length < 2) return { d: '', points: [], project: () => ({ x: 0, y: 0 }) };
  const xs = route.map((point) => Number(point.x) || 0);
  const zs = route.map((point) => Number(point.z) || 0);
  const minX = Math.min(...xs);
  const maxX = Math.max(...xs);
  const minZ = Math.min(...zs);
  const maxZ = Math.max(...zs);
  const spanX = Math.max(1, maxX - minX);
  const spanZ = Math.max(1, maxZ - minZ);
  const scale = Math.min((width - padding * 2) / spanX, (height - padding * 2) / spanZ);
  const offsetX = (width - spanX * scale) * 0.5;
  const offsetY = (height - spanZ * scale) * 0.5;
  const project = (point) => ({
    x: offsetX + ((Number(point.x) || 0) - minX) * scale,
    y: offsetY + ((Number(point.z) || 0) - minZ) * scale,
  });
  const projected = route.map(project);
  const d = projected.map((point, index) => `${index === 0 ? 'M' : 'L'} ${point.x.toFixed(2)} ${point.y.toFixed(2)}`).join(' ');
  return { d, points: projected, project };
}

function buildMapSvg(track, width, height, className = '') {
  const { d, points } = routePath(track.route, width, height, Math.min(width, height) * 0.11);
  if (!d) return '';
  const accent = /^#[0-9a-f]{6}$/i.test(track.theme?.accent || track.accent || '') ? (track.theme?.accent || track.accent) : '#0a84ff';
  const checkpoints = (track.checkpoints || []).map((cp) => {
    const { d: _unused, project } = routePath(track.route, width, height, Math.min(width, height) * 0.11);
    const point = project(cp);
    return `<circle cx="${point.x.toFixed(2)}" cy="${point.y.toFixed(2)}" r="${checkpointsRadius(width)}" class="map-cp"/>`;
  }).join('');
  const start = points[0];
  const finish = points[points.length - 1];
  return `
    <svg class="route-map ${className}" viewBox="0 0 ${width} ${height}" role="img" aria-label="${escapeHtml(track.name)} 赛道路线图">
      <defs>
        <linearGradient id="map-fade-${escapeHtml(track.id)}" x1="0" y1="0" x2="1" y2="1">
          <stop offset="0" stop-color="${accent}" stop-opacity="1"/>
          <stop offset="1" stop-color="${accent}" stop-opacity=".55"/>
        </linearGradient>
      </defs>
      <path d="${d}" class="map-shadow" pathLength="100"/>
      <path d="${d}" class="map-line" stroke="url(#map-fade-${escapeHtml(track.id)})" pathLength="100"/>
      ${checkpoints}
      <circle cx="${start.x.toFixed(2)}" cy="${start.y.toFixed(2)}" r="${checkpointsRadius(width) + 1.4}" class="map-start"/>
      <circle cx="${finish.x.toFixed(2)}" cy="${finish.y.toFixed(2)}" r="${checkpointsRadius(width) + 2.2}" class="map-finish"/>
    </svg>`;
}

function checkpointsRadius(width) {
  return width < 180 ? 1.6 : 2.3;
}

function escapeHtml(value) {
  return String(value ?? '').replace(/[&<>"']/g, (char) => ({
    '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;',
  }[char]));
}

function buildTrackUrl(id) {
  const url = new URL(window.location.href);
  url.searchParams.set('track', id);
  return url.href;
}

export function initLobby({ onStart, onSelect = null } = {}) {
  const activeId = (getTrack(ACTIVE_TRACK.id) ? ACTIVE_TRACK.id : getTrack(readStoredTrack())?.id) || TRACKS[0]?.id;
  let selectedId = activeId;
  let busy = false;

  const grid = $('trackGrid');
  const heroTrackName = $('heroTrackName');
  const heroRegion = $('heroRegion');
  const heroTagline = $('heroTagline');
  const heroDescription = $('heroDescription');
  const heroStats = $('heroStats');
  const heroMap = $('heroMap');
  const startBtn = $('startBtn');
  const startBtnLabel = $('startBtnLabel');
  const startHint = $('startHint');
  const selectedDock = $('lobbySelected');
  const trackCount = $('trackCount');
  const weatherLabel = $('lobbyWeatherLabel');

  if (trackCount) trackCount.textContent = `${TRACKS.length} 条赛道`;

  const cards = new Map();
  if (grid) {
    grid.innerHTML = '';
    TRACKS.forEach((track, index) => {
      const summary = trackSummary(track);
      const button = document.createElement('button');
      button.type = 'button';
      button.className = 'track-card';
      button.dataset.trackId = track.id;
      button.setAttribute('aria-pressed', 'false');
      const accent = track.theme?.accent || track.accent || '#0a84ff';
      button.style.setProperty('--track-accent', accent);
      button.innerHTML = `
        <span class="track-card-top">
          <span class="track-index">${String(index + 1).padStart(2, '0')}</span>
          <span class="track-region">${escapeHtml(track.region || '赛道')}</span>
          <span class="track-selected-mark" aria-hidden="true">✓</span>
        </span>
        <span class="track-map-wrap">${buildMapSvg(track, 240, 118, 'track-map')}</span>
        <span class="track-card-copy">
          <strong>${escapeHtml(track.name)}</strong>
          <small>${escapeHtml(track.tagline || track.description || '')}</small>
        </span>
        <span class="track-card-meta">
          <span class="track-layout">${escapeHtml(summary.layoutLabel || '环线')}</span>
          <span>${formatMeters(summary.length)}</span>
          <span>${summary.checkpoints} CP</span>
          <span class="track-surfaces" role="img" aria-label="路面：${(summary.surfaces || []).map((id) => SURFACE_LABEL[id] || id).join(' / ')}">${surfaceDots(summary.surfaces)}</span>
          <span class="difficulty">${difficultyBars(track.difficulty)}${escapeHtml(DIFFICULTY_LABEL[track.difficulty] || '进阶')}</span>
        </span>`;
      button.addEventListener('click', () => selectTrack(track.id));
      button.addEventListener('dblclick', () => {
        selectTrack(track.id);
        if (track.id !== activeId) loadSelected();
      });
      grid.appendChild(button);
      cards.set(track.id, button);
    });
  }

  function updateSelectionUi() {
    const track = getTrack(selectedId) || TRACKS[0];
    if (!track) return;
    const summary = trackSummary(track);
    const isActive = track.id === activeId;
    for (const [id, button] of cards) {
      const selected = id === selectedId;
      button.classList.toggle('selected', selected);
      button.setAttribute('aria-pressed', selected ? 'true' : 'false');
      const state = button.querySelector('.track-selected-mark');
      if (state) state.textContent = selected ? (id === activeId ? '✓ 已载入' : '✓ 已选择') : '';
    }
    const accent = track.theme?.accent || track.accent || '#0a84ff';
    document.documentElement.style.setProperty('--track-accent', accent);
    if (heroTrackName) heroTrackName.textContent = track.name;
    if (heroRegion) heroRegion.textContent = `${track.region || '世界赛道'} · ${summary.layoutLabel || '公路赛段'} · ${DIFFICULTY_LABEL[track.difficulty] || '进阶'}`;
    if (heroTagline) heroTagline.textContent = track.tagline || '';
    if (heroDescription) heroDescription.textContent = track.description || '';
    if (heroMap) heroMap.innerHTML = buildMapSvg(track, 340, 176, 'hero-route-map');
    if (heroStats) {
      heroStats.innerHTML = `
        <div><span>路线长度</span><strong>${formatMeters(summary.length)}</strong></div>
        <div><span>检查点</span><strong>${summary.checkpoints}</strong></div>
        <div><span>高差</span><strong>${formatElevation(track)}</strong></div>
        <div><span>飞坡 / 障碍</span><strong>${summary.jumps} / ${summary.patches}</strong></div>`;
    }
    if (selectedDock) selectedDock.textContent = `${track.shortName || track.name}`;
    if (startBtnLabel) {
      startBtnLabel.textContent = busy
        ? '正在载入…'
        : isActive ? `驾驶 ${track.shortName || track.name}` : `载入 ${track.shortName || track.name}`;
    }
    if (startHint) {
      startHint.textContent = isActive
        ? '按 Enter 或点击开始 · 当前场景已就绪'
        : '按 Enter 载入所选赛道 · 双击赛道卡可直接载入';
    }
    if (startBtn) {
      startBtn.disabled = busy;
      startBtn.dataset.mode = isActive ? 'start' : 'load';
      startBtn.setAttribute('aria-label', isActive ? `开始驾驶 ${track.name}` : `载入赛道 ${track.name}`);
    }
    if (weatherLabel) {
      const map = { clear: '晴朗', sunset: '黄昏', overcast: '阴天', fog: '浓雾', night: '夜晚' };
      weatherLabel.textContent = `默认天气 · ${map[track.theme?.weather] || '晴朗'}`;
    }
    if (typeof onSelect === 'function') onSelect(track, { activeId, selectedId });
  }

  function selectTrack(id) {
    if (busy || !getTrack(id)) return;
    selectedId = id;
    storeTrack(id);
    updateSelectionUi();
  }

  function loadSelected() {
    if (busy) return;
    const track = getTrack(selectedId) || TRACKS[0];
    if (!track) return;
    busy = true;
    updateSelectionUi();
    document.body.classList.add('track-loading');
    const loading = $('loading');
    if (loading) {
      loading.textContent = `正在进入 ${track.name} · LOADING STAGE`;
      loading.style.display = 'flex';
      loading.style.opacity = '1';
    }
    window.setTimeout(() => window.location.assign(buildTrackUrl(track.id)), 80);
  }

  async function handleStart() {
    if (busy) return;
    const track = getTrack(selectedId) || TRACKS[0];
    if (!track) return;
    storeTrack(track.id);
    if (track.id !== activeId) {
      loadSelected();
      return;
    }
    if (typeof onStart === 'function') await onStart();
  }

  if (startBtn) startBtn.addEventListener('click', handleStart);

  window.addEventListener('keydown', (event) => {
    if (event.code !== 'Enter' || document.body.classList.contains('playing')) return;
    if (event.target instanceof HTMLButtonElement && event.target !== startBtn) return;
    if (document.body.classList.contains('result-visible')) return;
    event.preventDefault();
    handleStart();
  });

  updateSelectionUi();

  return {
    getSelectedId: () => selectedId,
    getActiveId: () => activeId,
    selectTrack,
    loadSelected,
    handleStart,
  };
}

export function setupShellControls() {
  const runtimeLabel = $('runtimeLabel');
  const desktop = window.apexDesktop;
  const isDesktop = !!(desktop && desktop.isDesktop !== false);
  if (runtimeLabel) runtimeLabel.textContent = isDesktop ? 'DESKTOP' : 'WEB PREVIEW';
  document.body.classList.toggle('is-desktop', isDesktop);

  const fullscreenBtn = $('fullscreenBtn');
  fullscreenBtn?.addEventListener('click', async () => {
    try {
      if (desktop?.toggleFullscreen) await desktop.toggleFullscreen();
      else if (document.fullscreenElement) await document.exitFullscreen();
      else await document.documentElement.requestFullscreen();
    } catch {
      // Fullscreen can be rejected if the window manager disallows it; gameplay is unaffected.
    }
  });

  const settingsBtn = $('settingsTopBtn');
  settingsBtn?.addEventListener('click', () => $('wpGear')?.click());
  const hudSettingsBtn = $('hudSettingsBtn');
  hudSettingsBtn?.addEventListener('click', () => $('wpGear')?.click());

  const restartTrackBtn = $('restartTrackBtn');
  restartTrackBtn?.addEventListener('click', () => window.location.reload());

  // 返回大厅：清除 ?track= 查询串；file:// 桌面环境下显式回到 dist/index.html，
  // 避免导航到目录路径导致 404 或列出文件目录。
  const backLobbyBtn = $('backLobbyBtn');
  backLobbyBtn?.addEventListener('click', (event) => {
    event.preventDefault();
    const url = new URL(window.location.href);
    url.search = '';
    url.hash = '';
    if (url.protocol === 'file:') {
      url.pathname = url.pathname.replace(/[^/]*$/, 'index.html');
    }
    window.location.assign(url.href);
  });
}
