// ============================================================================
// RoadSurfaces.js — 公路三材质事实源（纯数据 + 纯函数，无 THREE / DOM 依赖）
// ----------------------------------------------------------------------------
// 三类路面：asphalt（沥青公路）/ gravel（沙石路）/ mud（泥巴路）。
//   · ROAD_SURFACES        : 物理建议参数（mu / rolling / viscous / quadratic）
//                            与界面/配色元数据
//   · resolveRoadSurface   : 按路线弧长 s 解析表面类型
//   · roadSurfaceAtXZ      : 按世界坐标查询路面材质（Terrain.sampleSurface 使用）
//   · surfaceBands         : 把 sections[].from/to 换算为弧长带，连续覆盖 [0, L]
//   · surfaceWeightsAtS    : 弧长 s 处三材质的平滑混合权重（ribbon 顶点属性）
//
// 约定：sections[].from/to 是 track.segs 的路段索引（0 起，to 不含）；
// 相邻同材质带自动合并；缺省或非法 surface 按 terrainStyle + 段序号回退，
// 保证任何时候三条赛道都至少混铺两种路面。
// ============================================================================

export const ROAD_SURFACE_IDS = Object.freeze(['asphalt', 'gravel', 'mud']);

export const ROAD_SURFACE_INDEX = Object.freeze({
  asphalt: 0,
  gravel: 1,
  mud: 2,
});

// 材质过渡带总宽度（m）：边界两侧各占一半，ribbon 顶点权重线性过渡。
export const DEFAULT_SURFACE_BLEND = 2.8;

export const ROAD_SURFACES = Object.freeze({
  asphalt: Object.freeze({
    type: 'asphalt',
    label: '沥青公路',
    short: 'ASPHALT',
    themeClass: 'asphalt',
    description: '深冷灰骨料 + 磨亮车辙 + 中心虚线与红白路肩，抓地最好、滚阻最低',
    color: '#2e333a',
    accent: '#ece7da',
    dust: '#77736b',
    // 物理建议参数（待父级接入 Config.SURFACES；mu 为轮胎峰值附着系数）
    mu: 1.24,
    rolling: 0.012,      // 滚动阻力系数（无量纲，供物理层扩展）
    viscous: 0,          // N / (m/s)，路面粘滞阻力
    quadratic: 0,        // N / (m/s)^2，空气/松散面二次阻力
    // 渲染元数据
    roughness: 0.58,
    normalScale: 0.9,
    microStrength: 0.34,
    envIntensity: 1.35,
  }),
  gravel: Object.freeze({
    type: 'gravel',
    label: '沙石路',
    short: 'GRAVEL',
    themeClass: 'gravel',
    description: '暖沙褐松散碎石 + 车辙压实带 + 外侧浮石边缘，抓地中等、滚阻偏高',
    color: '#9a8364',
    accent: '#d9c6a4',
    dust: '#b8a482',
    mu: 0.82,
    rolling: 0.032,
    viscous: 18,
    quadratic: 0.3,
    roughness: 0.96,
    normalScale: 1.25,
    microStrength: 0.95,
    envIntensity: 0.72,
  }),
  mud: Object.freeze({
    type: 'mud',
    label: '泥巴路',
    short: 'MUD',
    themeClass: 'mud',
    description: '深褐湿泥 + 双深车辙槽 + 湿润高光，抓地最低、粘滞阻力最大',
    color: '#4a3424',
    accent: '#8c6a49',
    dust: '#6e5238',
    mu: 0.46,
    rolling: 0.06,
    viscous: 110,
    quadratic: 1.6,
    roughness: 0.62,
    normalScale: 1.15,
    microStrength: 0.55,
    envIntensity: 1.5,
  }),
});

// 缺省主题混铺序列（按 section 序号循环）：即使赛道数据尚未写 surface，
// 三条赛道也各自拥有至少两种路面，且主题组合互不相同。
const FALLBACK_SURFACES = Object.freeze({
  alpine: Object.freeze(['asphalt', 'asphalt', 'asphalt', 'gravel', 'mud', 'gravel', 'asphalt', 'asphalt']),
  redwood: Object.freeze(['gravel', 'gravel', 'mud', 'mud', 'gravel', 'mud', 'gravel']),
  dune: Object.freeze(['asphalt', 'asphalt', 'asphalt', 'gravel', 'gravel', 'asphalt', 'gravel']),
  default: Object.freeze(['asphalt', 'gravel', 'mud']),
});

function clamp(value, lo, hi) {
  return value < lo ? lo : value > hi ? hi : value;
}

function clampInt(value, lo, hi) {
  const n = Number.isFinite(value) ? Math.trunc(value) : lo;
  return n < lo ? lo : n > hi ? hi : n;
}

/** 合法表面类型归一化；非法输入返回 null（调用方再走主题回退）。 */
export function normalizeSurfaceType(value) {
  return typeof value === 'string' && Object.prototype.hasOwnProperty.call(ROAD_SURFACES, value)
    ? value
    : null;
}

/** 主题缺省表面序列；未知主题回退到三材质循环。 */
export function fallbackSurfaceSequence(terrainStyle) {
  return FALLBACK_SURFACES[terrainStyle] || FALLBACK_SURFACES.default;
}

/** 主题的首选表面（无 sections 时使用）。 */
export function defaultSurfaceForStyle(terrainStyle) {
  return fallbackSurfaceSequence(terrainStyle)[0];
}

/** 某 section 未显式声明 surface 时的确定性回退。 */
export function fallbackSurfaceFor(track, sectionIndex = 0) {
  const palette = fallbackSurfaceSequence(track && track.terrainStyle);
  const i = Number.isFinite(sectionIndex) ? Math.max(0, Math.trunc(sectionIndex)) : 0;
  return palette[i % palette.length];
}

/** 取 track.routeLength；缺失时由路段弧长推导。 */
function routeLengthOf(track) {
  if (Number.isFinite(track && track.routeLength) && track.routeLength > 0) return track.routeLength;
  const arcs = segmentArcs(track);
  return arcs.length ? arcs[arcs.length - 1].s1 : 0;
}

// 把 track.segs（或 track.route 折线）换算成 [{ s0, s1 }]；不依赖 THREE。
function segmentArcs(track) {
  if (!track || typeof track !== 'object') return [];
  const segs = Array.isArray(track.segs) ? track.segs : null;
  if (segs && segs.length) {
    const arcs = [];
    let cursor = 0;
    for (let i = 0; i < segs.length; i++) {
      const g = segs[i] || {};
      let s0 = Number.isFinite(g.s0) ? g.s0 : cursor;
      let len = Number.isFinite(g.len) && g.len >= 0 ? g.len : NaN;
      if (!Number.isFinite(len) && g.a && g.b) {
        len = Math.hypot((g.b.x ?? 0) - (g.a.x ?? 0), (g.b.z ?? 0) - (g.a.z ?? 0));
      }
      if (!Number.isFinite(len)) len = Number.isFinite(g.s1) ? Math.max(0, g.s1 - s0) : 0;
      let s1 = Number.isFinite(g.s1) ? g.s1 : s0 + len;
      if (s1 < s0) s1 = s0;
      arcs.push({ s0, s1 });
      cursor = s1;
    }
    return arcs;
  }
  const route = Array.isArray(track.route) ? track.route : null;
  if (route && route.length >= 2) {
    const arcs = [];
    let cursor = 0;
    for (let i = 0; i < route.length - 1; i++) {
      const a = route[i] || {}, b = route[i + 1] || {};
      const len = Math.hypot((b.x ?? 0) - (a.x ?? 0), (b.z ?? 0) - (a.z ?? 0));
      arcs.push({ s0: cursor, s1: cursor + len });
      cursor += len;
    }
    return arcs;
  }
  return [];
}

function sectionsOf(track) {
  if (!track || typeof track !== 'object') return [];
  if (Array.isArray(track.sections)) return track.sections;
  if (Array.isArray(track.SECTIONS)) return track.SECTIONS;
  return [];
}

function bandsSignature(track, total) {
  const sections = sectionsOf(track);
  let sig = `${track.terrainStyle || ''}#${total}#${sections.length}`;
  for (const s of sections) {
    sig += `|${s && s.from}:${s && s.to}:${s && s.surface}:${s && s.width}`;
  }
  return sig;
}

const _bandsCache = new WeakMap();

/**
 * 把 sections[].from/to 换算为按弧长 s 排序的路面带，覆盖 [0, routeLength]：
 *   [{ surface, s0, s1, from, to }]
 * 保证：无洞、无重叠、升序、相邻同材质已合并；边界 s=routeLength 属于最后一带。
 */
export function surfaceBands(track) {
  if (!track || typeof track !== 'object') return [];
  const arcs = segmentArcs(track);
  let total = Number.isFinite(track.routeLength) && track.routeLength > 0
    ? track.routeLength
    : (arcs.length ? arcs[arcs.length - 1].s1 : 0);
  if (!(total > 0)) return [];

  const sig = bandsSignature(track, total);
  const cached = _bandsCache.get(track);
  if (cached && cached.sig === sig) return cached.bands;

  const sections = sectionsOf(track);
  if (!sections.length) {
    const bands = [{
      surface: defaultSurfaceForStyle(track.terrainStyle),
      s0: 0,
      s1: total,
      from: 0,
      to: Math.max(1, arcs.length),
    }];
    _bandsCache.set(track, { sig, bands });
    return bands;
  }

  const raw = [];
  for (let i = 0; i < sections.length; i++) {
    const section = sections[i] || {};
    let from = 0, to = Math.max(1, arcs.length);
    let s0 = 0, s1 = total;
    if (arcs.length) {
      from = clampInt(section.from, 0, arcs.length - 1);
      to = clampInt(section.to, from + 1, arcs.length);
      s0 = arcs[from].s0;
      s1 = to >= arcs.length ? total : arcs[to].s0;
    } else {
      from = i;
      to = i + 1;
      s0 = total * (i / sections.length);
      s1 = total * ((i + 1) / sections.length);
    }
    s0 = clamp(Number.isFinite(s0) ? s0 : 0, 0, total);
    s1 = clamp(Number.isFinite(s1) ? s1 : total, s0, total);
    if (s1 - s0 <= 1e-9) continue;
    const surface = normalizeSurfaceType(section.surface) || fallbackSurfaceFor(track, i);
    raw.push({ surface, s0, s1, from, to, order: i });
  }
  raw.sort((a, b) => (a.s0 - b.s0) || (a.order - b.order));

  const bands = [];
  let cursor = 0;
  for (const b of raw) {
    if (b.s1 <= cursor + 1e-9 || cursor >= total - 1e-9) continue;
    if (bands.length && b.s0 > cursor + 1e-9) {
      // 中间空洞：上一带延伸补洞（沿用上一带表面）
      bands[bands.length - 1].s1 = Math.min(b.s0, total);
      cursor = bands[bands.length - 1].s1;
    }
    const start = bands.length === 0 ? 0 : Math.max(cursor, b.s0);
    const end = Math.min(total, b.s1);
    if (end - start <= 1e-9) continue;
    const prev = bands[bands.length - 1];
    if (prev && prev.surface === b.surface && Math.abs(prev.s1 - start) <= 1e-6) {
      prev.s1 = end;
      prev.to = b.to;
    } else {
      bands.push({ surface: b.surface, s0: start, s1: end, from: b.from, to: b.to });
    }
    cursor = end;
  }

  if (!bands.length) {
    bands.push({
      surface: defaultSurfaceForStyle(track.terrainStyle),
      s0: 0, s1: total, from: 0, to: Math.max(1, arcs.length),
    });
  } else if (cursor < total - 1e-9) {
    bands[bands.length - 1].s1 = total;
  }

  _bandsCache.set(track, { sig, bands });
  return bands;
}

/**
 * 按路线弧长 s 解析表面类型（'asphalt' | 'gravel' | 'mud'）。
 * s 越界自动夹到 [0, routeLength]；非法/缺失输入回退主题首选表面。
 */
export function resolveRoadSurface(track, s) {
  const bands = surfaceBands(track);
  if (!bands.length) return defaultSurfaceForStyle(track && track.terrainStyle);
  const total = bands[bands.length - 1].s1;
  const dist = Number.isFinite(s) ? clamp(s, 0, total) : 0;
  for (let i = 0; i < bands.length; i++) {
    const b = bands[i];
    if (dist < b.s1 || i === bands.length - 1) return b.surface;
  }
  return bands[bands.length - 1].surface;
}

/**
 * s 处三材质平滑权重（总宽 blendWidth 的线性过渡带，边界居中）：
 *   { asphalt, gravel, mud }，三项之和恒为 1。
 */
export function surfaceWeightsAtS(track, s, blendWidth = DEFAULT_SURFACE_BLEND) {
  const out = { asphalt: 0, gravel: 0, mud: 0 };
  const bands = surfaceBands(track);
  if (!bands.length) {
    out[defaultSurfaceForStyle(track && track.terrainStyle)] = 1;
    return out;
  }
  const total = bands[bands.length - 1].s1;
  const center = Number.isFinite(s) ? clamp(s, 0, total) : 0;
  const blend = Number.isFinite(blendWidth) && blendWidth > 0 ? blendWidth : 0;
  const a = Math.max(0, center - blend * 0.5);
  const b = Math.min(total, center + blend * 0.5);
  const span = b - a;
  if (span <= 1e-6) {
    out[resolveRoadSurface(track, center)] = 1;
    return out;
  }
  for (const band of bands) {
    const overlap = Math.min(b, band.s1) - Math.max(a, band.s0);
    if (overlap > 0) out[band.surface] += overlap / span;
  }
  const sum = out.asphalt + out.gravel + out.mud;
  if (sum > 0) {
    out.asphalt /= sum;
    out.gravel /= sum;
    out.mud /= sum;
  } else {
    out[resolveRoadSurface(track, center)] = 1;
  }
  return out;
}

/** 弧长 s 所在 section 的宽度（m）；无 sections 时返回 0。 */
export function sectionWidthAtS(track, s) {
  const sections = sectionsOf(track);
  if (!sections.length) return 0;
  if (sections.length === 1) return Number(sections[0].width) || 0;
  const arcs = segmentArcs(track);
  const total = routeLengthOf(track);
  if (!(total > 0)) return Number(sections[0].width) || 0;
  const dist = Number.isFinite(s) ? clamp(s, 0, total) : 0;
  if (arcs.length) {
    for (let i = 0; i < sections.length; i++) {
      const sec = sections[i] || {};
      const from = clampInt(sec.from, 0, arcs.length - 1);
      const to = clampInt(sec.to, from + 1, arcs.length);
      const s0 = arcs[from].s0;
      const s1 = to >= arcs.length ? total : arcs[to].s0;
      if (dist >= s0 - 1e-9 && (dist < s1 - 1e-9 || i === sections.length - 1 && dist <= s1 + 1e-9)) {
        return Number(sec.width) || 0;
      }
    }
  } else {
    const idx = Math.min(sections.length - 1, Math.floor((dist / total) * sections.length));
    return Number(sections[idx].width) || 0;
  }
  return Number(sections[sections.length - 1].width) || 0;
}

/**
 * 世界坐标查询：在路面半宽内返回当前材质完整对象 + { type, s, distance }，
 * 路外/非法输入返回 null。供 Terrain.sampleSurface 每次车轮接地点调用。
 */
export function roadSurfaceAtXZ(track, x, z) {
  if (!track || typeof track.locateRoute !== 'function') return null;
  if (!Number.isFinite(x) || !Number.isFinite(z)) return null;
  let loc;
  try {
    loc = track.locateRoute(x, z);
  } catch {
    return null;
  }
  if (!loc || !Number.isFinite(loc.s) || !Number.isFinite(loc.distance)) return null;
  const total = routeLengthOf(track);
  if (!(total > 0)) return null;

  let hw = NaN;
  if (typeof track.routeHalfWidth === 'function') {
    try {
      const w = track.routeHalfWidth(x, z);
      if (Number.isFinite(w)) hw = w;
    } catch {
      hw = NaN;
    }
  }
  if (!Number.isFinite(hw)) hw = sectionWidthAtS(track, loc.s);
  if (!(hw > 0) || loc.distance > hw + 1e-6) return null;

  const s = clamp(loc.s, 0, total);
  const type = resolveRoadSurface(track, s);
  return { ...ROAD_SURFACES[type], type, s, distance: loc.distance };
}
