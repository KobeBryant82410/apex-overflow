import { ACTIVE_TRACK, TRACKS } from '../world/TrackSpec.js';

const clamp = (value, min, max) => Math.max(min, Math.min(max, value));
const STATUS_LABEL = {
  done: '已完成',
  busy: '进行中',
  warn: '需关注',
  blocked: '受阻',
  pending: '待开始',
};
const CHECK_LABEL = {
  pass: '通过',
  done: '通过',
  fail: '未通过',
  warn: '注意',
  pending: '等待',
  in_progress: '验证中',
  info: '信息',
};

function el(tag, className, text) {
  const node = document.createElement(tag);
  if (className) node.className = className;
  if (text !== undefined) node.textContent = text;
  return node;
}

function normalizeStatus(value) {
  const key = String(value || '').toLowerCase();
  if (key === 'complete' || key === 'completed' || key === 'passed' || key === 'pass' || key === 'ok' || key === 'done') return 'done';
  if (key === 'working' || key === 'running' || key === 'in_progress' || key === 'busy') return 'busy';
  if (key === 'failed' || key === 'fail' || key === 'error' || key === 'blocked') return 'blocked';
  if (key === 'warning' || key === 'warn') return 'warn';
  if (key === 'info') return 'info';
  return 'pending';
}

function checkClass(value) {
  const key = normalizeStatus(value);
  if (key === 'done') return 'pass';
  if (key === 'busy') return 'pending';
  return key;
}

function statusGlyph(status) {
  if (status === 'done') return '✓';
  if (status === 'busy') return '●';
  if (status === 'blocked' || status === 'fail') return '!';
  if (status === 'warn') return '!';
  return '·';
}

function formatClock(value) {
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) return '--:--:--';
  return date.toLocaleTimeString('zh-CN', { hour12: false, hour: '2-digit', minute: '2-digit', second: '2-digit' });
}

function relativeTime(value) {
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) return '未知';
  const seconds = Math.max(0, Math.round((Date.now() - date.getTime()) / 1000));
  if (seconds < 5) return '刚刚';
  if (seconds < 60) return `${seconds} 秒前`;
  return `${Math.round(seconds / 60)} 分钟前`;
}

export class AgentMonitor {
  constructor({ interval = 1200, onChange = null } = {}) {
    this.interval = interval;
    this.onChange = onChange;
    this.roots = [...document.querySelectorAll('[data-agent-monitor]')];
    this.openAgents = new Set();
    this.payload = null;
    this.lastFetch = 0;
    this.error = null;
    this._timer = null;
    this._mounted = new Map();
    for (const root of this.roots) this._mount(root);
    this.refresh();
    this._timer = window.setInterval(() => this.refresh(), this.interval);
    document.addEventListener('visibilitychange', () => {
      if (!document.hidden) this.refresh();
    });
  }

  _mount(root) {
    root.innerHTML = '';
    const head = el('div', 'monitor-head');
    const titleWrap = el('div', 'monitor-title-wrap');
    const eyebrow = el('span', 'monitor-eyebrow', 'LIVE OPS');
    const title = el('h2', 'monitor-title', '实时任务与检测');
    titleWrap.append(eyebrow, title);
    const badge = el('span', 'monitor-badge');
    badge.dataset.status = 'busy';
    badge.textContent = '连接中';
    head.append(titleWrap, badge);

    const overall = el('div', 'monitor-overall');
    const overallMeta = el('div', 'monitor-overall-meta');
    const overallLabel = el('span', 'monitor-overall-label', '整体进度');
    const overallValue = el('span', 'monitor-overall-value', '--%');
    overallMeta.append(overallLabel, overallValue);
    const progress = el('div', 'progress-track');
    progress.setAttribute('role', 'progressbar');
    progress.setAttribute('aria-label', '子任务整体进度');
    progress.setAttribute('aria-valuemin', '0');
    progress.setAttribute('aria-valuemax', '100');
    const progressFill = el('i', 'progress-fill');
    progress.append(progressFill);
    overall.append(overallMeta, progress);

    const agentList = el('div', 'agent-list');
    const footer = el('div', 'monitor-footer');
    const footerText = el('span', 'monitor-footer-text', '状态桥连接中…');
    const refreshBtn = el('button', 'icon-button mini', '刷新');
    refreshBtn.type = 'button';
    refreshBtn.setAttribute('aria-label', '立即刷新任务状态');
    refreshBtn.addEventListener('click', () => this.refresh());
    footer.append(footerText, refreshBtn);

    root.append(head, overall, agentList, footer);
    this._mounted.set(root, {
      badge, overallValue, progress, progressFill, agentList, footerText,
      cards: new Map(),
    });
  }

  async _loadStatus() {
    const bridge = typeof window !== 'undefined' ? window.apexDesktop : null;
    if (bridge && typeof bridge.getAgentStatus === 'function') {
      try {
        const data = await bridge.getAgentStatus();
        if (data && Array.isArray(data.agents) && data.agents.length) return data;
      } catch {
        // Fall through to the static bridge file.
      }
    }
    const url = new URL('agent-status.json', window.location.href);
    url.searchParams.set('t', String(Date.now()));
    const response = await fetch(url, { cache: 'no-store' });
    if (!response.ok) throw new Error(`HTTP ${response.status}`);
    return response.json();
  }

  async refresh() {
    try {
      const payload = await this._loadStatus();
      const agents = Array.isArray(payload?.agents) ? payload.agents : [];
      if (!agents.length) throw new Error('empty status payload');
      this.payload = { generatedAt: payload.generatedAt || new Date().toISOString(), agents };
      this.error = null;
      this.lastFetch = Date.now();
    } catch (error) {
      this.error = error instanceof Error ? error.message : String(error);
    }
    this._render();
    if (typeof this.onChange === 'function') this.onChange(this.payload, this.error);
  }

  _render() {
    const payload = this.payload;
    const agents = payload?.agents || [];
    const done = agents.filter((agent) => normalizeStatus(agent.status) === 'done').length;
    const blocked = agents.some((agent) => normalizeStatus(agent.status) === 'blocked');
    const working = agents.some((agent) => normalizeStatus(agent.status) === 'busy');
    for (const root of this.roots) {
      const view = this._mounted.get(root);
      if (!view) continue;
      if (this.error && !payload) {
        view.badge.dataset.status = 'warn';
        view.badge.textContent = '连接中';
        view.footerText.textContent = `状态桥暂不可用 · ${this.error}`;
        continue;
      }
      const overall = agents.length
        ? Math.round(agents.reduce((sum, agent) => sum + clamp(Number(agent.progress) || 0, 0, 100), 0) / agents.length)
        : 0;
      const state = blocked ? 'blocked' : done === agents.length && agents.length ? 'done' : 'busy';
      view.badge.dataset.status = state;
      view.badge.textContent = blocked ? '需处理' : done === agents.length && agents.length ? '全部完成' : `${done}/${agents.length} 完成`;
      view.overallValue.textContent = `${overall}%`;
      view.progress.setAttribute('aria-valuenow', String(overall));
      view.progressFill.style.width = `${overall}%`;
      view.footerText.textContent = `${formatClock(payload.generatedAt)} 同步 · ${relativeTime(payload.generatedAt)}${working ? ' · 子任务运行中' : ''}`;
      this._renderAgents(view, agents);
    }
  }

  _renderAgents(view, agents) {
    const names = new Set(agents.map((agent) => agent.name || 'agent'));
    for (const [name, refs] of view.cards) {
      if (!names.has(name)) {
        refs.root.remove();
        view.cards.delete(name);
      }
    }
    for (const agent of agents) {
      const name = agent.name || 'agent';
      let refs = view.cards.get(name);
      if (!refs) {
        refs = this._createAgentCard(name);
        view.cards.set(name, refs);
        view.agentList.append(refs.root);
      }
      this._updateAgentCard(refs, agent);
    }
  }

  _createAgentCard(name) {
    const root = el('details', 'agent-card');
    root.dataset.agent = name;
    const summary = el('summary', 'agent-summary');
    const dot = el('span', 'status-glyph');
    const main = el('span', 'agent-main');
    const line = el('span', 'agent-line');
    const role = el('span', 'agent-role');
    const state = el('span', 'agent-state');
    line.append(role, state);
    const phase = el('span', 'agent-phase');
    main.append(line, phase);
    const percent = el('span', 'agent-percent');
    const chevron = el('span', 'agent-chevron', '⌄');
    chevron.setAttribute('aria-hidden', 'true');
    summary.append(dot, main, percent, chevron);
    const progress = el('div', 'agent-progress');
    const progressFill = el('i');
    progress.append(progressFill);
    const body = el('div', 'agent-body');
    const current = el('p', 'agent-current');
    const tasks = el('ul', 'agent-tasks');
    const checks = el('div', 'agent-checks');
    body.append(current, tasks, checks);
    root.append(summary, progress, body);
    root.addEventListener('toggle', () => {
      if (root.open) this.openAgents.add(name);
      else this.openAgents.delete(name);
    });
    root.open = this.openAgents.has(name);
    return { root, dot, role, state, phase, percent, progressFill, current, tasks, checks };
  }

  _updateAgentCard(refs, agent) {
    const status = normalizeStatus(agent.status);
    refs.root.dataset.status = status;
    refs.dot.dataset.status = status;
    refs.dot.textContent = statusGlyph(status);
    refs.role.textContent = agent.role || agent.name || '子任务';
    refs.state.textContent = STATUS_LABEL[status] || '进行中';
    refs.phase.textContent = agent.phase || agent.currentTask || '';
    const progress = clamp(Math.round(Number(agent.progress) || 0), 0, 100);
    refs.percent.textContent = `${progress}%`;
    refs.progressFill.style.width = `${progress}%`;
    refs.progressFill.parentElement.setAttribute('role', 'progressbar');
    refs.progressFill.parentElement.setAttribute('aria-label', `${agent.role || '子任务'}进度`);
    refs.progressFill.parentElement.setAttribute('aria-valuenow', String(progress));
    refs.current.textContent = agent.currentTask || '正在推进当前阶段';

    const tasks = Array.isArray(agent.tasks) ? agent.tasks : [];
    const taskSignature = JSON.stringify(tasks);
    if (refs.tasks.dataset.signature !== taskSignature) {
      refs.tasks.dataset.signature = taskSignature;
      refs.tasks.innerHTML = '';
      for (const task of tasks) {
        const item = el('li', 'agent-task');
        const state = normalizeStatus(task.status);
        item.dataset.status = state;
        const glyph = el('span', 'task-glyph', statusGlyph(state));
        glyph.setAttribute('aria-hidden', 'true');
        const copy = el('span', 'task-copy');
        copy.append(el('b', '', task.label || ''), el('small', '', task.detail || ''));
        const value = el('span', 'task-value', `${Math.round(Number(task.progress) || (state === 'done' ? 100 : 0))}%`);
        item.append(glyph, copy, value);
        refs.tasks.append(item);
      }
    }

    const checks = Array.isArray(agent.checks) ? agent.checks : [];
    const checkSignature = JSON.stringify(checks);
    if (refs.checks.dataset.signature !== checkSignature) {
      refs.checks.dataset.signature = checkSignature;
      refs.checks.innerHTML = '';
      for (const check of checks) {
        const cls = checkClass(check.status);
        const row = el('div', `agent-check ${cls}`);
        const mark = el('span', 'check-mark', statusGlyph(normalizeStatus(check.status)));
        const copy = el('span', '', '');
        copy.append(el('b', '', check.label || '检查'), el('small', '', check.detail || CHECK_LABEL[cls] || ''));
        row.append(mark, copy);
        refs.checks.append(row);
      }
    }
  }

  getSummary() {
    const agents = this.payload?.agents || [];
    return {
      total: agents.length,
      done: agents.filter((agent) => normalizeStatus(agent.status) === 'done').length,
      blocked: agents.some((agent) => normalizeStatus(agent.status) === 'blocked'),
      working: agents.some((agent) => normalizeStatus(agent.status) === 'busy'),
      generatedAt: this.payload?.generatedAt || null,
      error: this.error,
    };
  }
}

export class HealthMonitor {
  constructor({ vehicle, terrain, scoring, track, world, renderer, agents = null, interval = 250 } = {}) {
    this.vehicle = vehicle;
    this.terrain = terrain;
    this.scoring = scoring;
    this.track = track || ACTIVE_TRACK;
    this.world = world;
    this.renderer = renderer;
    this.agents = agents;
    this.roots = [...document.querySelectorAll('[data-health-monitor]')];
    this.fps = 60;
    this.frameCount = 0;
    this.startedAt = performance.now();
    this.lastFrameAt = 0;
    this.maxTilt = 0;
    this.maxAirTime = 0;
    this.waterAudit = null;
    this._mounted = new Map();
    this._snapshot = null;
    for (const root of this.roots) this._mount(root);
    this._timer = window.setInterval(() => this.update(), interval);
    this.update();
  }

  _mount(root) {
    root.innerHTML = '';
    const head = el('div', 'health-head');
    const summary = el('span', 'health-summary', '预检中');
    summary.dataset.status = 'pending';
    const meta = el('span', 'health-clock', '--:--:--');
    head.append(summary, meta);
    const list = el('div', 'health-rows');
    root.append(head, list);
    this._mounted.set(root, { summary, meta, list, rows: new Map() });
  }

  sampleFrame(dt) {
    const now = performance.now();
    const safeDt = clamp(Number(dt) || 0.016, 0.001, 0.25);
    this.frameCount++;
    if (this.lastFrameAt) {
      const instant = 1 / safeDt;
      this.fps += (clamp(instant, 1, 240) - this.fps) * 0.08;
    }
    this.lastFrameAt = now;
  }

  _vehicleState() {
    const vehicle = this.vehicle;
    if (!vehicle) return null;
    let position = null;
    let quaternion = null;
    let angular = null;
    try {
      const p = vehicle.position;
      position = { x: p.x, y: p.y, z: p.z };
      const q = vehicle.quaternion || { x: 0, y: 0, z: 0, w: 1 };
      quaternion = { x: q.x, y: q.y, z: q.z, w: q.w };
      const a = vehicle.body.angvel();
      angular = { x: a.x, y: a.y, z: a.z };
    } catch {
      return null;
    }
    const upY = 1 - 2 * (quaternion.x * quaternion.x + quaternion.z * quaternion.z);
    const tilt = Math.acos(clamp(upY, -1, 1)) * 180 / Math.PI;
    const angMag = Math.hypot(angular.x, angular.y, angular.z);
    return {
      position, tilt, angMag, grounded: !!vehicle.grounded,
      airTime: Number(vehicle.airTime) || 0,
      speedKmh: Number(vehicle.speedKmh) || 0,
      airSafety: vehicle.airSafety || null,
    };
  }

  _buildSnapshot() {
    const vehicle = this.vehicle;
    const vs = this._vehicleState();
    let finite = true;
    if (vs) {
      const values = [vs.position.x, vs.position.y, vs.position.z, vs.tilt, vs.angMag, vs.speedKmh];
      finite = values.every(Number.isFinite);
      if (!vs.grounded) {
        this.maxTilt = Math.max(this.maxTilt, vs.tilt);
        this.maxAirTime = Math.max(this.maxAirTime, vs.airTime);
      }
    }
    const audit = this.waterAudit || this.terrain?.waterAudit || null;
    const desktop = typeof window !== 'undefined' ? window.apexDesktop : null;
    const isDesktop = !!(desktop && desktop.isDesktop !== false);
    const agentSummary = this.agents?.getSummary?.() || null;
    const routeDistance = vehicle && this.terrain?.routeDistance
      ? this.terrain.routeDistance(vs.position.x, vs.position.z)
      : 0;
    const running = !!this.scoring?.running;
    const offTrack = !!this.scoring?.offTrack;
    const frameWarmup = performance.now() - this.startedAt < 1800;
    const fps = Math.round(this.fps);

    const checks = [];
    checks.push({
      id: 'fps',
      label: '渲染帧率',
      value: frameWarmup ? '采样中' : `${fps} FPS`,
      detail: frameWarmup ? '正在收集帧时间' : (fps >= 50 ? '流畅' : fps >= 32 ? '轻微波动' : '低于 32 FPS'),
      status: frameWarmup ? 'pending' : (fps >= 50 ? 'pass' : fps >= 32 ? 'warn' : 'fail'),
    });
    if (vs) {
      let airStatus = 'pass';
      let airDetail = '姿态稳定';
      if (!finite) {
        airStatus = 'fail'; airDetail = '检测到非有限数值';
      } else if (!vs.grounded) {
        const safety = vs.airSafety || {};
        const overRate = typeof safety.maxAngularSpeed === 'number' && vs.angMag > safety.maxAngularSpeed * 1.12;
        const forcedRecovery = !!safety.recovery;
        if (vs.airTime > 7 || !Number.isFinite(vs.airTime)) { airStatus = 'fail'; airDetail = '腾空超时'; }
        else if (vs.tilt > 78) { airStatus = 'warn'; airDetail = forcedRecovery ? '强制回正中' : '大倾角'; }
        else if (overRate) { airStatus = 'warn'; airDetail = '角速度接近上限'; }
        airDetail = `腾空 ${vs.airTime.toFixed(1)}s · 倾角 ${vs.tilt.toFixed(0)}° · ω ${vs.angMag.toFixed(1)}`;
      } else {
        airDetail = `贴地 · ${Math.round(vs.speedKmh)} km/h · 倾角 ${vs.tilt.toFixed(0)}°`;
      }
      checks.push({
        id: 'air', label: '车辆物理', value: finite ? (vs.grounded ? '受控接地' : '空中约束') : '数值异常',
        detail: airDetail, status: finite ? airStatus : 'fail',
      });
    } else {
      checks.push({ id: 'air', label: '车辆物理', value: '加载中', detail: '尚未创建车辆刚体', status: 'pending' });
    }
    if (audit) {
      const ok = !!audit.ok;
      const count = audit.waterPatches ?? 0;
      const meshes = audit.waterMeshes ?? 0;
      checks.push({
        id: 'water', label: '场景零水体',
        value: ok ? '0 水域 · 无水' : '检测到残留',
        detail: ok ? `${audit.message || '水体建模已整体移除'} · patch ${count} / mesh ${meshes}` : (audit.message || '场景仍残留水体元素'),
        status: ok ? 'pass' : 'fail',
      });
    } else {
      checks.push({ id: 'water', label: '场景零水体', value: '等待场景审计', detail: '加载后自动检查数据与场景网格', status: 'pending' });
    }
    if (vehicle) {
      const badRoute = !Number.isFinite(routeDistance);
      checks.push({
        id: 'route', label: '赛道包络',
        value: badRoute ? '数据异常' : offTrack ? '已冲出赛道' : '路线内',
        detail: badRoute ? '距离函数返回非有限值' : `距路线 ${routeDistance.toFixed(1)} m · CP ${this.scoring?.cpIndex ?? 0}/${this.track.checkpoints?.length ?? 0}`,
        status: badRoute || offTrack || routeDistance > 32 ? (badRoute ? 'fail' : 'warn') : 'pass',
      });
    }
    checks.push({
      id: 'runtime', label: '运行环境',
      value: isDesktop ? '桌面原生' : '浏览器预览',
      detail: isDesktop ? `桌面壳 ${desktop.version || '本地'} · 离线资源` : '开发预览；发布版请使用桌面端',
      status: isDesktop ? 'pass' : 'info',
    });
    const pad = typeof navigator !== 'undefined' && navigator.getGamepads
      ? [...navigator.getGamepads()].find((item) => item && item.connected)
      : null;
    checks.push({
      id: 'input', label: '控制输入',
      value: pad ? '游戏手柄' : '键盘',
      detail: pad ? `${pad.id.slice(0, 28)} · ${pad.mapping || 'standard'}` : 'WASD / 方向键 · 支持接入手柄',
      status: 'pass',
    });
    if (agentSummary) {
      const s = agentSummary;
      const status = s.error && !s.total ? 'warn' : s.blocked ? 'fail' : s.total && s.done === s.total ? 'pass' : 'warn';
      checks.push({
        id: 'agents', label: '子任务进度',
        value: s.total ? `${s.done}/${s.total} 完成` : '连接中',
        detail: s.total ? (s.working ? '仍有并行任务运行中' : '全部子任务已交接') : (s.error || '等待状态桥'),
        status,
      });
    }
    const failed = checks.filter((check) => check.status === 'fail').length;
    const warnings = checks.filter((check) => check.status === 'warn' || check.status === 'pending').length;
    const overall = failed ? 'fail' : warnings ? 'warn' : 'pass';
    const summary = failed ? `发现 ${failed} 项异常` : warnings ? '正在验证' : '运行正常';
    return {
      at: new Date().toISOString(),
      fps,
      overall,
      summary,
      checks,
      maxTilt: this.maxTilt,
      maxAirTime: this.maxAirTime,
      routeDistance,
      running,
    };
  }

  update() {
    this._snapshot = this._buildSnapshot();
    for (const root of this.roots) {
      const view = this._mounted.get(root);
      if (!view) continue;
      view.summary.textContent = this._snapshot.summary;
      view.summary.dataset.status = this._snapshot.overall;
      view.meta.textContent = formatClock(this._snapshot.at);
      for (const check of this._snapshot.checks) {
        let row = view.rows.get(check.id);
        if (!row) {
          row = { root: el('div', 'health-row'), mark: el('span', 'health-mark'), copy: el('span', 'health-copy'), value: el('span', 'health-value'), detail: el('span', 'health-detail') };
          row.copy.append(row.value, row.detail);
          row.root.append(row.mark, row.copy);
          view.rows.set(check.id, row);
          view.list.append(row.root);
        }
        row.root.dataset.status = check.status;
        row.mark.textContent = statusGlyph(normalizeStatus(check.status));
        row.value.textContent = `${check.label} · ${check.value}`;
        row.detail.textContent = check.detail;
      }
    }
  }

  applyWaterAudit(audit) {
    this.waterAudit = audit;
    if (this.terrain) this.terrain.waterAudit = audit;
    this.update();
  }

  getSnapshot() {
    return this._snapshot || this._buildSnapshot();
  }

  resetPeaks() {
    this.maxTilt = 0;
    this.maxAirTime = 0;
  }
}

export function trackSummary(track = ACTIVE_TRACK) {
  const route = track.route || [];
  let length = Number(track.length) || 0;
  if (!length && route.length > 1) {
    length = route.slice(1).reduce((sum, point, index) => {
      const previous = route[index];
      return sum + Math.hypot(point.x - previous.x, point.z - previous.z);
    }, 0);
  }
  return {
    id: track.id,
    name: track.name,
    shortName: track.shortName || track.name,
    length,
    checkpoints: track.checkpoints?.length || 0,
    patches: track.patches?.length || 0,
    jumps: track.jumps?.length || 0,
    worldSize: track.worldSize,
    difficulty: track.difficulty,
    count: TRACKS.length,
    layout: track.layout || 'circuit',
    layoutLabel: track.layoutLabel || '环线',
    routeLength: Number(track.routeLength) || length,
    surfaces: [...new Set((track.sections || []).map((section) => section.surface).filter(Boolean))],
  };
}
