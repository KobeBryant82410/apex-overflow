// ============================================================================
// trackFactory.js — 大规模多赛道的数据构建器（零外部依赖，Node / 浏览器通用）
// ----------------------------------------------------------------------------
// 设计原则：
//   1. 路线是唯一事实源：地形走廊、检查点、危险区、跳台与坡道都围绕 ROUTE 构建。
//   2. 高度场解析且连续：路线走廊严格贴合平滑的纵向高程曲线，走廊外自然起伏；
//      跳台唇、干泥槽/碎石带浅凹等局部特征随后叠加（全场景不生成任何水体）。
//   3. 所有赛道共享同一套字段约定，Terrain / Minimap / 物理 / UI 可以无差别切换。
// ============================================================================

export const OLD_ROUTE_LENGTH = 594.6328680054784;
export const OLD_WORLD_SIZE = 340;

export const clamp = (v, a, b) => (v < a ? a : v > b ? b : v);
export const clamp01 = (v) => (v < 0 ? 0 : v > 1 ? 1 : v);
export const lerp = (a, b, t) => a + (b - a) * t;

/** C¹ 连续平滑阶跃 */
export function smooth01(t) {
  t = clamp01(t);
  return t * t * (3 - 2 * t);
}
export function smoothstep(a, b, x) {
  return smooth01((x - a) / (b - a));
}
export function smoother01(t) {
  t = clamp01(t);
  return t * t * t * (t * (t * 6 - 15) + 10);
}

function hash2(ix, iz, seed) {
  let n = Math.imul(ix | 0, 374761393) + Math.imul(iz | 0, 668265263) + Math.imul(seed | 0, 1442695041);
  n = Math.imul(n ^ (n >>> 13), 1274126177);
  return ((n ^ (n >>> 16)) >>> 0) / 4294967295;
}

function valueNoise(x, z, seed) {
  const xi = Math.floor(x), zi = Math.floor(z);
  const xf = x - xi, zf = z - zi;
  const u = xf * xf * (3 - 2 * xf), v = zf * zf * (3 - 2 * zf);
  const a = hash2(xi, zi, seed), b = hash2(xi + 1, zi, seed);
  const c = hash2(xi, zi + 1, seed), d = hash2(xi + 1, zi + 1, seed);
  return lerp(lerp(a, b, u), lerp(c, d, u), v);
}

function fbm(x, z, seed = 1, octaves = 4) {
  let sum = 0, amp = 1, freq = 1, norm = 0;
  for (let i = 0; i < octaves; i++) {
    sum += valueNoise(x * freq, z * freq, seed + i * 101) * amp;
    norm += amp;
    amp *= 0.5;
    freq *= 2.03;
  }
  return sum / norm;
}

function finitePositive(v, fallback = 1) {
  return Number.isFinite(v) && v > 0 ? v : fallback;
}

/**
 * 沿折线路段放置一个点。
 * @param {Array<{x:number,z:number}>} route
 * @param {number} seg 路段索引（0 = START→CP1，1 = CP1→CP2，…）
 * @param {number} t 0..1
 * @param {number} lateral 沿行进方向右法线的偏移（m）
 */
export function placeOnRoute(route, seg, t, lateral = 0) {
  const index = clamp(Math.floor(seg), 0, route.length - 2);
  const a = route[index], b = route[index + 1];
  const dx = b.x - a.x, dz = b.z - a.z;
  const len = Math.hypot(dx, dz) || 1;
  const tx = dx / len, tz = dz / len;
  const rx = -tz, rz = tx;
  return {
    x: a.x + dx * clamp01(t) + rx * lateral,
    z: a.z + dz * clamp01(t) + rz * lateral,
    tx, tz, rx, rz, rot: Math.atan2(dz, dx), seg: index, t: clamp01(t),
  };
}

function normalizePoint(p, fallback = {}) {
  return {
    x: Number(p.x),
    z: Number(p.z),
    h: Number.isFinite(p.h) ? Number(p.h) : (Number.isFinite(fallback.h) ? fallback.h : 0),
    ...(p.name !== undefined ? { name: p.name } : (fallback.name !== undefined ? { name: fallback.name } : {})),
    ...(p.feature !== undefined ? { feature: p.feature } : (fallback.feature !== undefined ? { feature: fallback.feature } : {})),
    ...(p.r !== undefined ? { r: Number(p.r) } : (fallback.r !== undefined ? { r: Number(fallback.r) } : {})),
    ...(p.description !== undefined ? { description: p.description } : {}),
  };
}

/**
 * 根据一份声明式赛道定义构建完整、可查询的赛道对象。
 * 输入不会依赖任何外部模块；所有派生函数都闭包捕获本赛道数据。
 */
export function buildTrack(def) {
  const worldSize = finitePositive(def.worldSize, 1024);
  const half = worldSize / 2;
  const seed = Number.isFinite(def.seed) ? def.seed : 101;

  const start = normalizePoint(def.start, { h: def.baseHeight || 0, name: '起点' });
  const finish = normalizePoint(def.finish, { h: def.baseHeight || 0, name: '终点' });
  const checkpoints = def.checkpoints.map((p, i) => ({
    ...normalizePoint(p, { h: def.baseHeight || 0 }),
    r: finitePositive(p.r, 13),
    name: p.name || `检查点 ${i + 1}`,
    feature: p.feature || 'sector',
  }));
  const routeRaw = [start, ...checkpoints, finish];

  const segs = [];
  let routeLength = 0;
  let minX = Infinity, maxX = -Infinity, minZ = Infinity, maxZ = -Infinity;
  for (const p of routeRaw) {
    minX = Math.min(minX, p.x); maxX = Math.max(maxX, p.x);
    minZ = Math.min(minZ, p.z); maxZ = Math.max(maxZ, p.z);
  }
  for (let i = 0; i < routeRaw.length - 1; i++) {
    const a = routeRaw[i], b = routeRaw[i + 1];
    const dx = b.x - a.x, dz = b.z - a.z;
    const len = Math.hypot(dx, dz) || 1e-6;
    const tx = dx / len, tz = dz / len;
    const seg = {
      index: i, a, b, dx, dz, len, tx, tz, rx: -tz, rz: tx,
      s0: routeLength, s1: routeLength + len,
      h0: a.h, h1: b.h,
      yaw: Math.atan2(-tx, -tz),
    };
    segs.push(seg);
    routeLength += len;
  }

  const route = routeRaw.map((p, i) => ({
    ...p,
    s: i === 0 ? 0 : segs[Math.min(i - 1, segs.length - 1)].s1,
    yaw: i === 0 ? segs[0].yaw : segs[Math.min(i - 1, segs.length - 1)].yaw,
  }));
  const startPos = route[0];
  const finishPos = route[route.length - 1];

  // 确定最近的折线路段与投影参数；heightAt / 放置 / 验证共用。
  function locate(x, z, out = {}) {
    let bestD2 = Infinity, best = null;
    for (let i = 0; i < segs.length; i++) {
      const g = segs[i];
      const px = x - g.a.x, pz = z - g.a.z;
      const rawT = (px * g.dx + pz * g.dz) / (g.len * g.len);
      const t = clamp01(rawT);
      const nx = g.a.x + g.dx * t, nz = g.a.z + g.dz * t;
      const ex = x - nx, ez = z - nz;
      const d2 = ex * ex + ez * ez;
      if (d2 < bestD2) {
        bestD2 = d2;
        best = { seg: g, t, px: nx, pz: nz, d: Math.sqrt(d2), s: g.s0 + g.len * t, rawT };
      }
    }
    out.distance = best.d;
    out.seg = best.seg.index;
    out.t = best.t;
    out.rawT = best.rawT;
    out.px = best.px;
    out.pz = best.pz;
    out.s = best.s;
    out.tx = best.seg.tx;
    out.tz = best.seg.tz;
    return out;
  }

  function distanceToRoute(x, z) {
    return locate(x, z).distance;
  }

  const maxWidth = Math.max(...(def.sections || []).map(s => finitePositive(s.width, 10)), 9.5);
  const corridorInner = Number.isFinite(def.corridorInner) ? def.corridorInner : maxWidth + 11;
  const corridorOuter = Number.isFinite(def.corridorOuter) ? def.corridorOuter : corridorInner + 48;
  const terrainCfg = {
    baseHeight: Number.isFinite(def.baseHeight) ? def.baseHeight : 14,
    waveAmp1: 4.2, waveAmp2: 2.0, waveFreqX: 0.0068, waveFreqZ: 0.0056, waveFreqD: 0.009,
    fbmAmp: 7.5, fbmFreq: 0.0085,
    ...(def.terrain || {}),
  };
  const hills = (def.hills || []).map(h => ({ x: h.x, z: h.z, r: h.r, height: h.height, power: h.power || 2 }));

  // 1) 路线纵向高程：每个路段用五次平滑曲线衔接，节点处一阶/二阶导为 0。
  //    最大坡度 = 1.875·|Δh|/len（五次多项式极值）；节点高程差远小于路段长度，保证可驾驶。
  function roadElevation(seg, t) {
    return lerp(seg.h0, seg.h1, smoother01(t));
  }

  // 2) 自然地貌（路线外）：大尺度波动 + 低频 fbm + 若干圆顶山丘。
  function naturalHeight(x, z) {
    const c = terrainCfg;
    let h = c.baseHeight;
    h += c.waveAmp1 * Math.sin(x * c.waveFreqX + seed * 0.013) * Math.cos(z * c.waveFreqZ - seed * 0.007);
    h += c.waveAmp2 * Math.sin((x + z * 0.72) * c.waveFreqD + seed * 0.021);
    h += (fbm(x * c.fbmFreq + seed * 0.37, z * c.fbmFreq - seed * 0.19, seed, 4) - 0.48) * 2 * c.fbmAmp;
    for (const hill of hills) {
      const dx = x - hill.x, dz = z - hill.z;
      const q = Math.hypot(dx, dz) / hill.r;
      if (q < 1) {
        const k = 1 - smooth01(q);
        h += hill.height * Math.pow(k, hill.power);
      }
    }
    return h;
  }

  const locTmp = {};
  // 自然地貌 + 路线走廊 + 外倾弯 + 跳台（不含 patch 凹陷）。
  function baseHeightAt(x, z) {
    if (x < -half || x > half || z < -half || z > half) return -40;
    const loc = locate(x, z, locTmp);
    const nat = naturalHeight(x, z);
    const roadH = roadElevation(segs[loc.seg], loc.t);
    const wRoad = 1 - smooth01((loc.distance - corridorInner) / Math.max(1, corridorOuter - corridorInner));
    let h = lerp(nat, roadH, wRoad);

    // 3) 外倾碗（banked turn）：保留旧赛道环形路拱语言，但采用更缓的宽度与高度。
    for (const b of bankedTurns) {
      const d = Math.hypot(x - b.x, z - b.z);
      const inner = smooth01((d - b.rIn) / Math.max(1, b.rOut - b.rIn));
      const outerFade = 1 - smooth01((d - (b.rOut + 8)) / 30);
      if (outerFade > 0) h += b.height * inner * outerFade;
    }

    // 4) 跳台驼峰：缓升 + 起跳唇后快速回落。
    for (const j of jumps) {
      const dx = x - j.x, dz = z - j.z;
      const ca = Math.cos(j.rot), sa = Math.sin(j.rot);
      const u = dx * ca + dz * sa;
      const v = -dx * sa + dz * ca;
      if (Math.abs(v) >= j.width || u <= -j.len || u >= j.len * j.lip) continue;
      const along = u / j.len;
      const profile = u < 0
        ? smoother01(1 + along)
        : 1 - smooth01(along / j.lip);
      const lateral = 1 - smooth01((Math.abs(v) - j.width * 0.54) / (j.width * 0.46));
      h += j.height * profile * lateral;
    }
    return h;
  }

  function heightAt(x, z) {
    let h = baseHeightAt(x, z);
    if (h <= -40) return h;

    // 5) 干泥槽 / 碎石带浅凹。所有障碍均为非水体，不构造水面或蓄水洼地。
    for (const p of patches) {
      const d = Math.hypot(x - p.x, z - p.z);
      if (d < p.r) {
        const innerR = p.r * 0.30;
        h -= p.depth * (1 - smooth01((d - innerR) / Math.max(0.1, p.r - innerR)));
      }
    }
    return h;
  }

  function slopeAt(x, z, eps = 0.8) {
    return Math.hypot(
      heightAt(x + eps, z) - heightAt(x - eps, z),
      heightAt(x, z + eps) - heightAt(x, z - eps),
    ) / (2 * eps);
  }

  // 危险区 / 跳台先用路线放置规则规范化，heightAt 的闭包会读取最终数组。
  const patches = (def.patchDefs || def.patches || []).map((p, i) => {
    const placed = Number.isFinite(p.seg)
      ? placeOnRoute(route, p.seg, p.t, p.lateral || 0)
      : { x: p.x, z: p.z };
    return {
      type: p.type,
      x: placed.x,
      z: placed.z,
      r: finitePositive(p.r, 8),
      depth: Number.isFinite(p.depth) ? p.depth : (p.type === 'gravel' ? 0.16 : 1.1),
      name: p.name || `${p.type || 'patch'}-${i + 1}`,
    };
  });

  const jumps = (def.jumpDefs || def.jumps || []).map((j, i) => {
    const placed = Number.isFinite(j.seg)
      ? placeOnRoute(route, j.seg, j.t, j.lateral || 0)
      : { x: j.x, z: j.z, rot: j.rot ?? 0 };
    return {
      x: placed.x,
      z: placed.z,
      rot: placed.rot ?? j.rot ?? 0,
      len: finitePositive(j.len, 14),
      width: finitePositive(j.width, 8),
      height: finitePositive(j.height, 2.0),
      lip: Number.isFinite(j.lip) ? j.lip : 0.30,
      name: j.name || `飞坡 ${i + 1}`,
    };
  });

  const bankedTurns = (def.bankedTurns || []).map((b, i) => {
    let cx = b.x, cz = b.z;
    if (Number.isFinite(b.cp)) {
      const cp = checkpoints[clamp(Math.floor(b.cp) - 1, 0, checkpoints.length - 1)];
      cx = cp.x; cz = cp.z;
    }
    return {
      x: cx, z: cz,
      rIn: finitePositive(b.rIn, 10),
      rOut: finitePositive(b.rOut, 42),
      height: finitePositive(b.height, 2.0),
      name: b.name || `外倾弯 ${i + 1}`,
    };
  });

  function routeHalfWidth(x, z) {
    const loc = locate(x, z, {});
    let width = 10;
    for (const s of sections) {
      if (loc.seg >= s.from && loc.seg < s.to) width = s.width;
    }
    return width;
  }

  function sampleRoute(s) {
    const dist = clamp(s, 0, routeLength);
    let g = segs[segs.length - 1];
    for (let i = 0; i < segs.length; i++) {
      if (dist <= segs[i].s1 || i === segs.length - 1) { g = segs[i]; break; }
    }
    const t = clamp01((dist - g.s0) / g.len);
    const x = g.a.x + g.dx * t, z = g.a.z + g.dz * t;
    return {
      x, z, s: dist, seg: g.index, t,
      tx: g.tx, tz: g.tz, rx: g.rx, rz: g.rz,
      yaw: g.yaw, h: heightAt(x, z),
    };
  }

  // 检查点弧长与转角摘要，供 Minimap / 布局模块使用。
  for (let i = 0; i < checkpoints.length; i++) {
    checkpoints[i].s = segs[i].s1;
    const g0 = segs[i], g1 = segs[i + 1];
    const cross = g0.tz * g1.tx - g0.tx * g1.tz;
    const dot = g0.tx * g1.tx + g0.tz * g1.tz;
    const signed = Math.atan2(cross, dot) * 180 / Math.PI;
    checkpoints[i].turn = Math.abs(signed);
    checkpoints[i].dir = signed >= 0 ? 'L' : 'R';
    checkpoints[i].kind = checkpoints[i].turn >= 72 ? 'hairpin' : checkpoints[i].turn >= 42 ? 'sharp' : checkpoints[i].turn >= 22 ? 'sweeper' : 'straight';
  }

  const sections = (def.sections || [{ from: 0, to: segs.length, width: 10, name: '主赛道', technique: '保持走线' }]).map((s, i) => ({
    from: clamp(Math.floor(s.from), 0, segs.length - 1),
    to: clamp(Math.floor(s.to), 1, segs.length),
    width: finitePositive(s.width, 10),
    name: s.name || `赛段 ${i + 1}`,
    technique: s.technique || '',
    surface: ['asphalt', 'gravel', 'mud'].includes(s.surface) ? s.surface : 'asphalt',
  }));

  const driftZones = (def.driftZones || []).map((z, i) => {
    if (Number.isFinite(z.cp)) {
      const cp = checkpoints[clamp(z.cp - 1, 0, checkpoints.length - 1)];
      return {
        x: cp.x, z: cp.z, r: finitePositive(z.r, 28), speed: z.speed || 58,
        type: z.type || 'sweeper', label: z.label || `${cp.name} · 推荐漂移`,
      };
    }
    return { ...z, r: finitePositive(z.r, 26), speed: z.speed || 55, type: z.type || 'sweeper', label: z.label || `漂移区 ${i + 1}` };
  });

  // 打包后的路线节点避免把外部的 def 对象引用暴露出去。
  const frozenCheckpoints = checkpoints.map(c => ({ ...c }));
  const routeOut = route.map((p, i) => (i === 0 ? { ...p } : i === route.length - 1 ? { ...finishPos } : { ...frozenCheckpoints[i - 1], s: p.s, yaw: p.yaw }));

  const targetTime = Number.isFinite(def.targetTime)
    ? def.targetTime
    : Math.round(routeLength / 18 + 34);

  return {
    id: def.id,
    name: def.name,
    shortName: def.shortName || def.name,
    tagline: def.tagline || '',
    description: def.description || '',
    difficulty: clamp(Math.round(def.difficulty || 1), 1, 3),
    region: def.region || '',
    layout: def.layout || 'circuit',
    layoutLabel: def.layoutLabel || '环线',
    accent: def.accent || '#0a84ff',
    accentSoft: def.accentSoft || '#e8f2ff',
    labelColor: def.labelColor || '#ffffff',
    theme: {
      weather: 'clear', background: 'mountains', sky: 'kloofendal_48d_partly_cloudy_puresky_1k.hdr',
      ...(def.theme || {}),
    },
    terrainStyle: def.terrainStyle || 'alpine',
    worldSize, half,
    meshSegments: Number.isFinite(def.meshSegments) ? def.meshSegments : 384,
    seed,
    start: { ...startPos },
    finish: { ...finishPos },
    startPos: { ...startPos },
    finishPos: { ...finishPos },
    START: { ...startPos },
    checkpoints: frozenCheckpoints,
    route: routeOut,
    ROUTE: routeOut,
    routeLength,
    parTime: targetTime,
    targetTime,
    bounds: {
      minX, maxX, minZ, maxZ,
      width: maxX - minX, depth: maxZ - minZ,
      centerX: (minX + maxX) * 0.5, centerZ: (minZ + maxZ) * 0.5,
    },
    patches,
    PATCHES: patches,
    jumps,
    JUMPS: jumps,
    bankedTurns,
    BANKED_TURNS: bankedTurns,
    sections,
    SECTIONS: sections,
    driftZones,
    DRIFT_ZONES: driftZones,
    segs,
    routeHalfWidth,
    distanceToRoute,
    locateRoute: (x, z) => locate(x, z, {}),
    heightAt,
    slopeAt,
    sampleRoute,
    routePointAt: sampleRoute,
  };
}

export { fbm, valueNoise };
