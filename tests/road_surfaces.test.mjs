// 三材质路面验收：元数据/物理梯度、surfaceBands 弧长分带、resolveRoadSurface、
// roadSurfaceAtXZ、平滑权重、ribbon 几何/同源中心线/顶点权重、源码建模存在性。
// 运行：node tests/road_surfaces.test.mjs
import * as THREE from 'three';
import { readFileSync } from 'node:fs';
import { TRACKS } from '../src/world/TrackRegistry.js';
import {
  ROAD_SURFACES,
  ROAD_SURFACE_IDS,
  ROAD_SURFACE_INDEX,
  DEFAULT_SURFACE_BLEND,
  normalizeSurfaceType,
  fallbackSurfaceSequence,
  surfaceBands,
  resolveRoadSurface,
  surfaceWeightsAtS,
  sectionWidthAtS,
  roadSurfaceAtXZ,
} from '../src/world/RoadSurfaces.js';
import {
  createRoadRibbon,
  createTerrainMaterials,
} from '../src/world/TerrainMaterial.js';

const results = [];
const check = (name, ok, detail = '') => {
  results.push({ name, ok: !!ok });
  console.log(`${ok ? 'PASS' : 'FAIL'}  ${name}${detail ? '  ' + detail : ''}`);
};
const near = (a, b, eps = 1e-6) => Number.isFinite(a) && Number.isFinite(b) && Math.abs(a - b) <= eps;

// ============================================================================
// 1) 元数据与物理参数梯度
// ============================================================================
check('ROAD_SURFACE_IDS 完整且顺序为 asphalt/gravel/mud',
  Array.isArray(ROAD_SURFACE_IDS) && ROAD_SURFACE_IDS.join(',') === 'asphalt,gravel,mud');
check('ROAD_SURFACE_INDEX 与 IDS 对齐',
  ROAD_SURFACE_IDS.every((id, i) => ROAD_SURFACE_INDEX[id] === i));
check('DEFAULT_SURFACE_BLEND 位于 1.5~3.0m 过渡带约束内',
  DEFAULT_SURFACE_BLEND >= 1.5 && DEFAULT_SURFACE_BLEND <= 3.0, `${DEFAULT_SURFACE_BLEND}m`);

for (const id of ROAD_SURFACE_IDS) {
  const s = ROAD_SURFACES[id];
  check(`[${id}] 元数据完整（label/short/themeClass/color/description）`,
    !!s && s.type === id && !!s.label && !!s.short && s.themeClass === id
      && /^#[0-9a-f]{6}$/i.test(s.color || '') && !!s.description);
  check(`[${id}] 物理与渲染数值均为有限正数`,
    Number.isFinite(s.mu) && s.mu > 0 && s.mu <= 1.4
      && Number.isFinite(s.rolling) && s.rolling >= 0 && s.rolling <= 0.12
      && Number.isFinite(s.viscous) && s.viscous >= 0
      && Number.isFinite(s.quadratic) && s.quadratic >= 0
      && s.roughness >= 0.3 && s.roughness <= 1
      && s.normalScale > 0 && s.microStrength > 0 && s.envIntensity > 0,
    `mu=${s.mu} rolling=${s.rolling} viscous=${s.viscous} quadratic=${s.quadratic} rough=${s.roughness}`);
}
check('附着系数梯度：asphalt > gravel > mud 且 mud 不过低',
  ROAD_SURFACES.asphalt.mu > ROAD_SURFACES.gravel.mu
  && ROAD_SURFACES.gravel.mu > ROAD_SURFACES.mud.mu
  && ROAD_SURFACES.mud.mu >= 0.3,
  `${ROAD_SURFACES.asphalt.mu} > ${ROAD_SURFACES.gravel.mu} > ${ROAD_SURFACES.mud.mu}`);
check('滚动阻力梯度：asphalt < gravel < mud',
  ROAD_SURFACES.asphalt.rolling < ROAD_SURFACES.gravel.rolling
  && ROAD_SURFACES.gravel.rolling < ROAD_SURFACES.mud.rolling);
check('粘滞/二次阻力：asphalt=0，mud 显著高于 gravel',
  ROAD_SURFACES.asphalt.viscous === 0 && ROAD_SURFACES.asphalt.quadratic === 0
  && ROAD_SURFACES.gravel.viscous > 0 && ROAD_SURFACES.gravel.quadratic > 0
  && ROAD_SURFACES.mud.viscous > ROAD_SURFACES.gravel.viscous * 2
  && ROAD_SURFACES.mud.quadratic > ROAD_SURFACES.gravel.quadratic * 2);
check('渲染粗糙度：gravel 最粗糙、asphalt/mud 居中且湿泥保持非镜面软高光',
  ROAD_SURFACES.gravel.roughness >= 0.88
  && ROAD_SURFACES.asphalt.roughness >= 0.45
  && ROAD_SURFACES.mud.roughness >= 0.45);
check('面元类型归一化拒绝未知/水体类型',
  normalizeSurfaceType('asphalt') === 'asphalt'
  && normalizeSurfaceType('gravel') === 'gravel'
  && normalizeSurfaceType('mud') === 'mud'
  && normalizeSurfaceType('water') === null
  && normalizeSurfaceType('lava') === null
  && normalizeSurfaceType(null) === null);
check('主题回退序列 alpine/redwood/dune 互不相同且各含 ≥2 种表面',
  new Set([
    fallbackSurfaceSequence('alpine').join(','),
    fallbackSurfaceSequence('redwood').join(','),
    fallbackSurfaceSequence('dune').join(','),
  ]).size === 3
  && ['alpine', 'redwood', 'dune'].every((st) => {
    const seq = fallbackSurfaceSequence(st);
    return new Set(seq).size >= 2 && seq.every((x) => ROAD_SURFACE_IDS.includes(x));
  }));
check('未知主题回退到三材质循环且不抛错',
  new Set(fallbackSurfaceSequence('unknown')).size === 3
  && fallbackSurfaceSequence(undefined).length === 3);

// ============================================================================
// 2) 三条真实赛道：显式 surface、surfaceBands 连续性、resolve 边界
// ============================================================================
check('赛道注册表包含 3 条赛道', TRACKS.length >= 3, `count=${TRACKS.length}`);
const themeSignatures = [];

for (const track of TRACKS) {
  const secs = track.sections;
  const explicit = secs.map((s) => s.surface);
  check(`[${track.id}] 所有 section 均声明了合法 surface`,
    explicit.length > 0 && explicit.every((x) => ROAD_SURFACE_IDS.includes(x)),
    explicit.join(','));
  const distinct = new Set(explicit);
  check(`[${track.id}] 至少混铺 2 种路面`, distinct.size >= 2, `${[...distinct].join('+')}`);
  check(`[${track.id}] 沥青/沙石/泥巴三类均已实际使用`,
    ROAD_SURFACE_IDS.every((id) => distinct.has(id)), `${[...distinct].join('+')}`);

  const counts = ROAD_SURFACE_IDS.map((id) => explicit.filter((x) => x === id).length);
  themeSignatures.push(counts.join('-') + ':' + explicit.join('>'));

  const bands = surfaceBands(track);
  const total = track.routeLength;
  check(`[${track.id}] surfaceBands 非空且 s1>s0`,
    bands.length >= 2 && bands.every((b) => b.s1 - b.s0 > 1e-6),
    `bands=${bands.length}`);
  check(`[${track.id}] surfaceBands 精确覆盖 [0, routeLength]（无洞无重叠）`,
    near(bands[0].s0, 0) && near(bands[bands.length - 1].s1, total, 1e-6)
      && bands.every((b, i) => i === 0 || near(b.s0, bands[i - 1].s1, 1e-6)),
    `0..${bands[bands.length - 1].s1.toFixed(2)} / L=${total.toFixed(2)}`);
  check(`[${track.id}] surfaceBands 按弧长升序且相邻同材质已合并`,
    bands.every((b, i) => i === 0 || (b.s0 >= bands[i - 1].s0 && b.surface !== bands[i - 1].surface)));
  check(`[${track.id}] surfaceBands 材质均在合法集合且来自 sections`,
    bands.every((b) => ROAD_SURFACE_IDS.includes(b.surface) && distinct.has(b.surface))
      && distinct.size === new Set(bands.map((b) => b.surface)).size);
  check(`[${track.id}] surfaceBands 的 from/to 为有效路段索引`,
    bands.every((b) => Number.isInteger(b.from) && Number.isInteger(b.to)
      && b.from >= 0 && b.from < track.segs.length && b.to > b.from && b.to <= track.segs.length));

  // 弧长换算：每个 section 的起止由 segs 推出；中点 surface 必须等于声明值
  let midOk = true, boundaryOk = true;
  const badMid = [];
  for (let i = 0; i < secs.length; i++) {
    const sec = secs[i];
    const s0 = track.segs[Math.min(sec.from, track.segs.length - 1)].s0;
    const s1 = sec.to >= track.segs.length ? total : track.segs[sec.to].s0;
    const mid = (s0 + s1) / 2;
    if (resolveRoadSurface(track, mid) !== sec.surface) { midOk = false; badMid.push(`${i}@${mid.toFixed(0)}`); }
    // section 起点归本段，终点归下一段（末段终点归末段）
    if (resolveRoadSurface(track, s0) !== sec.surface && i === 0) boundaryOk = false;
    if (i < secs.length - 1 && s1 < total - 1e-6) {
      const next = secs[i + 1];
      const expectStart = next.from === sec.to ? next.surface : resolveRoadSurface(track, s1);
      if (resolveRoadSurface(track, s1 - 1e-6) !== sec.surface
        || resolveRoadSurface(track, s1) !== expectStart) boundaryOk = false;
    }
  }
  check(`[${track.id}] 各 section 弧长中点解析为该段 surface`, midOk, badMid.join(' '));
  check(`[${track.id}] 段交界边界语义正确（s1 归下一段，末段 s=routeLength 归末段）`, boundaryOk);

  check(`[${track.id}] s=0 解析为首段表面`, resolveRoadSurface(track, 0) === explicit[0]);
  check(`[${track.id}] s=routeLength 解析为末段表面`, resolveRoadSurface(track, total) === explicit[explicit.length - 1]);
  check(`[${track.id}] s 越界/非法输入安全夹取`,
    resolveRoadSurface(track, -50) === explicit[0]
      && resolveRoadSurface(track, total + 500) === explicit[explicit.length - 1]
      && resolveRoadSurface(track, NaN) === explicit[0]
      && resolveRoadSurface(track, undefined) === explicit[0]
      && resolveRoadSurface(track, Infinity) === explicit[0]);

  // 平滑权重：全域采样 sum=1、非负；边界居中 50/50；带内纯材质；过渡带单调
  let weightOk = true, minW = Infinity, maxSumErr = 0;
  for (let k = 0; k <= 300; k++) {
    const s = total * (k / 300);
    const w = surfaceWeightsAtS(track, s);
    const sum = w.asphalt + w.gravel + w.mud;
    maxSumErr = Math.max(maxSumErr, Math.abs(sum - 1));
    for (const id of ROAD_SURFACE_IDS) {
      if (!Number.isFinite(w[id]) || w[id] < -1e-9) weightOk = false;
      minW = Math.min(minW, w[id]);
    }
  }
  check(`[${track.id}] surfaceWeightsAtS 全域权重非负且和为 1`,
    weightOk && minW >= 0 && maxSumErr < 1e-9, `min=${minW} maxErr=${maxSumErr.toExponential(1)}`);

  let pureOk = true, halfOk = true, rampOk = true;
  for (let i = 0; i < bands.length; i++) {
    const b = bands[i];
    const wMid = surfaceWeightsAtS(track, (b.s0 + b.s1) / 2);
    if (wMid[b.surface] < 0.9999) pureOk = false;
    if (i < bands.length - 1) {
      const nb = bands[i + 1];
      const bd = b.s1;
      const wB = surfaceWeightsAtS(track, bd);
      if (Math.abs(wB[b.surface] - 0.5) > 1e-6 || Math.abs(wB[nb.surface] - 0.5) > 1e-6) halfOk = false;
      const half = DEFAULT_SURFACE_BLEND / 2;
      if (bd - half > b.s0 + 1e-6) {
        const wa = surfaceWeightsAtS(track, bd - half);
        if (wa[b.surface] < 0.9999) rampOk = false;
      }
      if (bd + half < nb.s1 - 1e-6) {
        const wc = surfaceWeightsAtS(track, bd + half);
        if (wc[nb.surface] < 0.9999) rampOk = false;
      }
      if (bd - half * 0.5 > b.s0 && bd + half * 0.5 < nb.s1) {
        const w1 = surfaceWeightsAtS(track, bd - half * 0.5);
        const w2 = surfaceWeightsAtS(track, bd + half * 0.5);
        if (!(w1[b.surface] > 0.5 && w1[b.surface] < 1 && w2[nb.surface] > 0.5 && w2[nb.surface] < 1)) rampOk = false;
      }
    }
  }
  check(`[${track.id}] 各带内部为纯材质（权重=1）`, pureOk);
  check(`[${track.id}] 每个材质交界处权重为 50/50`, halfOk);
  check(`[${track.id}] 过渡带两侧归零且在 ±blend/2 内单调过渡`, rampOk);
  check(`[${track.id}] blendWidth=0 时退化为硬切换 resolve 结果`,
    ROAD_SURFACE_IDS.every((id) => {
      const w = surfaceWeightsAtS(track, bands[Math.min(1, bands.length - 1)].s0 + 2, 0);
      return near(w[resolveRoadSurface(track, bands[Math.min(1, bands.length - 1)].s0 + 2)], 1, 1e-9);
    }));

  // sectionWidthAtS 与真实段宽一致
  let widthOk = true;
  for (let i = 0; i < secs.length; i++) {
    const s0 = track.segs[secs[i].from].s0;
    const s1 = secs[i].to >= track.segs.length ? total : track.segs[secs[i].to].s0;
    if (!near(sectionWidthAtS(track, (s0 + s1) / 2), secs[i].width, 1e-9)) widthOk = false;
  }
  check(`[${track.id}] sectionWidthAtS 返回各段声明宽度`, widthOk);
}
check('三条赛道主题组合（数量/顺序）互不相同',
  new Set(themeSignatures).size === TRACKS.length, themeSignatures.join(' | '));

// ============================================================================
// 3) 合成赛道：缺省回退、非法 surface、重叠/空洞/乱序 sections 的健壮性
// ============================================================================
function synthTrack(style, segLens, sections) {
  const segs = [];
  let cursor = 0;
  for (let i = 0; i < segLens.length; i++) {
    segs.push({ index: i, len: segLens[i], s0: cursor, s1: cursor + segLens[i] });
    cursor += segLens[i];
  }
  return { terrainStyle: style, routeLength: cursor, segs, sections };
}
{
  const noSurface = synthTrack('alpine', [100, 100, 100, 100], [
    { from: 0, to: 1, width: 10 }, { from: 1, to: 2, width: 10 },
    { from: 2, to: 3, width: 10 }, { from: 3, to: 4, width: 10 },
  ]);
  const bands = surfaceBands(noSurface);
  check('缺省 surface：按 terrainStyle 回退并仍混铺多材质（alpine）',
    bands.length >= 2 && bands[0].s0 === 0 && near(bands[bands.length - 1].s1, 400)
      && bands.every((b) => ROAD_SURFACE_IDS.includes(b.surface))
      && new Set(bands.map((b) => b.surface)).size >= 2,
    bands.map((b) => `${b.surface}:${b.s0}-${b.s1}`).join(' '));
  check('缺省 surface：redwood 与 dune 得到不同材质序列',
    surfaceBands(synthTrack('redwood', [100, 100, 100, 100], [
      { from: 0, to: 1, width: 10 }, { from: 1, to: 2, width: 10 }, { from: 2, to: 3, width: 10 }, { from: 3, to: 4, width: 10 },
    ])).map((b) => b.surface).join(',')
    !== surfaceBands(synthTrack('dune', [100, 100, 100, 100], [
      { from: 0, to: 1, width: 10 }, { from: 1, to: 2, width: 10 }, { from: 2, to: 3, width: 10 }, { from: 3, to: 4, width: 10 },
    ])).map((b) => b.surface).join(','));

  const badSurface = synthTrack('alpine', [100, 100, 100], [
    { from: 0, to: 1, width: 10, surface: 'water' },
    { from: 1, to: 2, width: 10, surface: 'lava' },
    { from: 2, to: 3, width: 10, surface: 'gravel' },
  ]);
  check('非法/水体 surface 回退到主题序列，绝不返回 water',
    surfaceBands(badSurface).every((b) => ROAD_SURFACE_IDS.includes(b.surface))
      && !surfaceBands(badSurface).some((b) => b.surface === 'water'));

  const gapped = synthTrack('alpine', [50, 50, 50, 50, 50, 50], [
    { from: 0, to: 1, width: 10, surface: 'asphalt' },
    { from: 4, to: 5, width: 10, surface: 'mud' },
  ]);
  const gb = surfaceBands(gapped);
  check('sections 中间有空洞时自动补洞且无重叠',
    gb[0].s0 === 0 && near(gb[gb.length - 1].s1, 300)
      && gb.every((b, i) => i === 0 || near(b.s0, gb[i - 1].s1, 1e-9))
      && gb.every((b) => b.s1 > b.s0)
      && gb[gb.length - 1].surface === 'mud',
    gb.map((b) => `${b.surface}:${b.s0}-${b.s1}`).join(' '));

  const overlaps = synthTrack('alpine', [100, 100, 100, 100], [
    { from: 0, to: 3, width: 10, surface: 'asphalt' },
    { from: 1, to: 4, width: 10, surface: 'gravel' },
  ]);
  const ob = surfaceBands(overlaps);
  check('sections 重叠时裁剪为无重叠连续带',
    ob.every((b, i) => i === 0 || near(b.s0, ob[i - 1].s1, 1e-9)) && near(ob[ob.length - 1].s1, 400)
      && ob.reduce((sum, b) => sum + (b.s1 - b.s0), 0) === 400,
    ob.map((b) => `${b.surface}:${b.s0}-${b.s1}`).join(' '));

  const unsorted = synthTrack('alpine', [100, 100, 100], [
    { from: 2, to: 3, width: 10, surface: 'mud' },
    { from: 0, to: 1, width: 10, surface: 'asphalt' },
    { from: 1, to: 2, width: 10, surface: 'gravel' },
  ]);
  const ub = surfaceBands(unsorted);
  check('sections 乱序时按弧长排序且解析正确',
    ub.map((b) => b.surface).join(',') === 'asphalt,gravel,mud'
      && resolveRoadSurface(unsorted, 50) === 'asphalt'
      && resolveRoadSurface(unsorted, 150) === 'gravel'
      && resolveRoadSurface(unsorted, 250) === 'mud');

  const merged = synthTrack('alpine', [100, 100, 100, 100], [
    { from: 0, to: 1, width: 10, surface: 'gravel' },
    { from: 1, to: 2, width: 10, surface: 'gravel' },
    { from: 2, to: 3, width: 10, surface: 'mud' },
    { from: 3, to: 4, width: 10, surface: 'mud' },
  ]);
  const mb = surfaceBands(merged);
  check('相邻同材质 sections 合并为单带',
    mb.length === 2 && mb[0].surface === 'gravel' && near(mb[0].s0, 0) && near(mb[0].s1, 200)
      && mb[1].surface === 'mud' && near(mb[1].s0, 200) && near(mb[1].s1, 400));
}
check('空/非法 track 的契约函数安全返回',
  surfaceBands(null).length === 0 && surfaceBands(undefined).length === 0
  && resolveRoadSurface(null, 10) === 'asphalt'
  && resolveRoadSurface({}, 10) === 'asphalt'
  && resolveRoadSurface({ terrainStyle: 'redwood' }, 10) === 'gravel'
  && roadSurfaceAtXZ(null, 0, 0) === null
  && roadSurfaceAtXZ({}, 0, 0) === null);

// ============================================================================
// 4) roadSurfaceAtXZ：真实赛道中心/内侧/路外/非法坐标
// ============================================================================
for (const track of TRACKS) {
  const bands = surfaceBands(track);
  let centerOk = true, metaOk = true, insideOk = true, outsideOk = true;
  let insideTested = 0, outsideTested = 0;
  const bad = [];
  for (const b of bands) {
    for (const frac of [0.25, 0.5, 0.75]) {
      const s = b.s0 + (b.s1 - b.s0) * frac;
      const p = track.sampleRoute(s);
      const r = roadSurfaceAtXZ(track, p.x, p.z);
      if (!r || r.type !== b.surface) { centerOk = false; bad.push(`${b.surface}@${s.toFixed(0)}→${r && r.type}`); continue; }
      const meta = ROAD_SURFACES[r.type];
      if (r.mu !== meta.mu || r.rolling !== meta.rolling || r.viscous !== meta.viscous
        || r.quadratic !== meta.quadratic || r.label !== meta.label
        || !near(r.s, s, 0.5) || r.distance > 0.05) metaOk = false;

      // 路内偏移：半宽 - 0.25m
      const hw = track.routeHalfWidth(p.x, p.z);
      const xi = p.x + p.rx * (hw - 0.25), zi = p.z + p.rz * (hw - 0.25);
      const ri = roadSurfaceAtXZ(track, xi, zi);
      insideTested++;
      if (!ri || !ROAD_SURFACE_IDS.includes(ri.type) || ri.distance > hw) insideOk = false;

      // 路外偏移：半宽 + 4m，仅在确实落在所有路段半宽之外时断言 null
      const xo = p.x + p.rx * (hw + 4.0), zo = p.z + p.rz * (hw + 4.0);
      const loc = track.locateRoute(xo, zo);
      const hwOut = track.routeHalfWidth(xo, zo);
      if (loc.distance > hwOut + 0.01) {
        outsideTested++;
        if (roadSurfaceAtXZ(track, xo, zo) !== null) outsideOk = false;
      }
    }
  }
  check(`[${track.id}] 路面中心点返回对应材质与完整元数据`,
    centerOk && metaOk, bad.join(' '));
  check(`[${track.id}] 路内偏移（半宽-0.25m）判定为路面`,
    insideOk && insideTested >= 6, `tested=${insideTested}`);
  check(`[${track.id}] 路外 4m（超出半宽）判定为 null`,
    outsideOk && outsideTested >= 6, `tested=${outsideTested}`);
  check(`[${track.id}] 极远点/非法坐标返回 null`,
    roadSurfaceAtXZ(track, 1e6, 1e6) === null
      && roadSurfaceAtXZ(track, NaN, 0) === null
      && roadSurfaceAtXZ(track, 0, Infinity) === null);
}

// ============================================================================
// 5) 源码静态验收：三套独立建模/三材质混合/中心线同源/零水体
// ============================================================================
const srcMat = readFileSync(new URL('../src/world/TerrainMaterial.js', import.meta.url), 'utf8');
const srcSurf = readFileSync(new URL('../src/world/RoadSurfaces.js', import.meta.url), 'utf8');

check('TerrainMaterial 保留 createTerrainMaterials / createRoadRibbon 导出',
  typeof createTerrainMaterials === 'function' && typeof createRoadRibbon === 'function'
  && /export function createTerrainMaterials/.test(srcMat)
  && /export function createRoadRibbon/.test(srcMat));
check('RoadSurfaces 导出 ROAD_SURFACES/resolveRoadSurface/roadSurfaceAtXZ/surfaceBands',
  /export const ROAD_SURFACES/.test(srcSurf)
  && /export function resolveRoadSurface/.test(srcSurf)
  && /export function roadSurfaceAtXZ/.test(srcSurf)
  && /export function surfaceBands/.test(srcSurf)
  && /export function surfaceWeightsAtS/.test(srcSurf));

const genStart = srcMat.indexOf('function makeAsphaltTextures');
const genGravel = srcMat.indexOf('function makeGravelTextures');
const genMud = srcMat.indexOf('function makeMudTextures');
check('三套程序化贴图生成器均存在且顺序正确（asphalt/gravel/mud 各自独立函数）',
  genStart > 0 && genGravel > genStart && genMud > genGravel);
const asphaltSrc = srcMat.slice(genStart, genGravel);
const gravelSrc = srcMat.slice(genGravel, genMud);
const mudSrc = srcMat.slice(genMud, srcMat.indexOf('let _roadTextures = null'));
check('沥青建模：冷灰骨料 + 中心虚线 + 边线 + 红白路肩 + 法线/粗糙贴图',
  /dashDv/.test(asphaltSrc) && /lineU/.test(asphaltSrc) && /路肩/.test(asphaltSrc)
  && /normalFromHeight/.test(asphaltSrc) && /rough:/.test(asphaltSrc) && /albedo:/.test(asphaltSrc));
check('沙石建模：多档粒径碎石 + 落影/受光高光 + 车辙压实 + 法线/粗糙贴图',
  /addStones\s*\(\s*2600/.test(gravelSrc) && /addStones\s*\(\s*620/.test(gravelSrc)
  && /addStones\s*\(\s*90/.test(gravelSrc) && /落影|投影|受光/.test(gravelSrc)
  && /normalFromHeight/.test(gravelSrc) && /rough:/.test(gravelSrc) && /albedo:/.test(gravelSrc));
check('泥巴建模：双深车辙槽 + 挤出的泥垄 + 泥流纹 + 泥块 + 低粗糙湿面',
  /berm/.test(mudSrc) && /flowA/.test(mudSrc) && /clods/.test(mudSrc)
  && /rutOuter/.test(mudSrc) && /normalFromHeight/.test(mudSrc) && /rough:/.test(mudSrc));
check('三材质贴图规格 ≤ 1024²（不重建 4096 大贴图拖慢加载）',
  !/4096/.test(srcMat) && (srcMat.match(/const S = 1024/g) || []).length >= 3);
check('着色器按 aSurfaceW 混合三套 albedo/normal/roughness（uSurfA/G/M 系列）',
  /aSurfaceW/.test(srcMat) && /attribute vec3 aSurfaceW/.test(srcMat)
  && /uniform sampler2D uSurfA;/.test(srcMat) && /uniform sampler2D uSurfG;/.test(srcMat)
  && /uniform sampler2D uSurfM;/.test(srcMat)
  && /uSurfAN/.test(srcMat) && /uSurfGN/.test(srcMat) && /uSurfMN/.test(srcMat)
  && /uSurfAR/.test(srcMat) && /uSurfGR/.test(srcMat) && /uSurfMR/.test(srcMat));
check('ribbon 调用 surfaceWeightsAtS 且写入 aSurfaceW 顶点属性',
  /surfaceWeightsAtS\s*\(/.test(srcMat)
  && /geo\.setAttribute\('aSurfaceW'/.test(srcMat)
  && /import\s*\{[^}]*surfaceWeightsAtS[^}]*\}\s*from\s*'\.\/RoadSurfaces\.js'/.test(srcMat));
check('中心线与 RailLayout 同源：centripetal 0.5 + arcLengthDivisions=2400 + getPointAt/getTangentAt',
  /new THREE\.CatmullRomCurve3\(vecs, false, 'centripetal', 0\.5\)/.test(srcMat)
  && /curve\.arcLengthDivisions = 2400/.test(srcMat)
  && /curve\.getPointAt\(t, tmpP\)/.test(srcMat)
  && /curve\.getTangentAt\(t, tmpT\)/.test(srcMat));
check('横剖面保持原安全抬升：路肩外脊 +0.085 / 路拱 +0.020 / 车辙 +0.006 / yOffset 0.006',
  /\[0\.035, -0\.930, 0\.085\]/.test(srcMat) && /\[0\.500,\s+0\.000, 0\.020\]/.test(srcMat)
  && /\[0\.300, -0\.400, 0\.006\]/.test(srcMat) && /opts\.yOffset : 0\.006/.test(srcMat));
check('路面模块零水体：无 water 分支/water 表面/水面引用',
  !/['"]water['"]/.test(srcMat) && !/\bwater\b/i.test(srcSurf.replace(/\/\/[^\n]*/g, ''))
  && !/p\.type === 'water'/.test(srcMat));

// ============================================================================
// 6) ribbon 几何验收（Node 端用 MeshBasicMaterial 跳过 Canvas；不触碰 document）
// ============================================================================
check('Node 端 import TerrainMaterial 不访问 document（模块顶层无副作用）',
  typeof globalThis.document === 'undefined');

function ribbonCheck(track, step, { smooth = false } = {}) {
  const mesh = createRoadRibbon(track.route, undefined, {
    track, heightFn: track.heightAt, material: new THREE.MeshBasicMaterial(), step,
  });
  const geo = mesh.geometry;
  const pos = geo.attributes.position, uv = geo.attributes.uv, sw = geo.attributes.aSurfaceW, col = geo.attributes.color;
  let M = 1;
  while (M < uv.count && uv.getX(M) > 1e-4) M++;
  // 参考曲线：与 RailLayout.js 完全一致的参数化
  const curve = new THREE.CatmullRomCurve3(
    track.route.map((p) => new THREE.Vector3(p.x, 0, p.z)), false, 'centripetal', 0.5,
  );
  curve.arcLengthDivisions = 2400;
  const len = curve.getLength();
  const N = Math.max(32, Math.ceil(len / step));
  const rows = pos.count / M;
  check(`[${track.id}] ribbon 行数与同源曲线采样数一致（step=${step}）`,
    rows === N + 1, `rows=${rows} N+1=${N + 1} cols=${M}`);
  check(`[${track.id}] ribbon 具备 position/uv/color/aSurfaceW/index`,
    !!pos && !!uv && !!col && !!sw && !!geo.index
      && uv.count === pos.count && col.count === pos.count && sw.count === pos.count);

  // 中心列（u=0.5）与同源 Catmull-Rom 采样逐行比对
  let jc = 0;
  for (let j = 0; j < M; j++) if (Math.abs(uv.getX(j) - 0.5) < Math.abs(uv.getX(jc) - 0.5)) jc = j;
  const tmp = new THREE.Vector3();
  let maxDrift = 0, maxYErr = 0, maxRidgeYErr = 0;
  let jr = 0;
  for (let j = 0; j < M; j++) if (Math.abs(uv.getX(j) - 0.035) < Math.abs(uv.getX(jr) - 0.035)) jr = j;
  const sampleRows = new Set([0, 1, Math.floor(rows / 4), Math.floor(rows / 2), rows - 2, rows - 1]);
  for (let i = 0; i < rows; i += 37) sampleRows.add(i);
  for (const i of sampleRows) {
    curve.getPointAt(i / N, tmp);
    const k = i * M + jc;
    const drift = Math.hypot(pos.getX(k) - tmp.x, pos.getZ(k) - tmp.z);
    maxDrift = Math.max(maxDrift, drift);
    if (i % 37 === 0 || i === 0 || i === rows - 1) {
      const expectY = track.heightAt(pos.getX(k), pos.getZ(k)) + 0.006 + 0.020;
      maxYErr = Math.max(maxYErr, Math.abs(pos.getY(k) - expectY));
      const kr = i * M + jr;
      const ridgeExpect = track.heightAt(pos.getX(kr), pos.getZ(kr)) + 0.006 + 0.085;
      maxRidgeYErr = Math.max(maxRidgeYErr, Math.abs(pos.getY(kr) - ridgeExpect));
    }
  }
  check(`[${track.id}] ribbon 中心线与 Catmull-Rom(0.5,2400) 同源（最大漂移 < 2mm）`,
    maxDrift < 0.002, `maxDrift=${(maxDrift * 1000).toFixed(3)}mm`);
  check(`[${track.id}] 路拱 yOffset+0.020 与路肩外脊 +0.085 抬升保持`, maxYErr < 0.001 && maxRidgeYErr < 0.001,
    `yErr=${(maxYErr * 1000).toFixed(2)}mm ridgeErr=${(maxRidgeYErr * 1000).toFixed(2)}mm`);

  // 顶点权重：非负、和为 1、三材质均出现、混合行存在
  let sumErr = 0, neg = false;
  const pure = { asphalt: 0, gravel: 0, mud: 0 };
  let mixedRows = 0;
  const names = ROAD_SURFACE_IDS;
  for (let i = 0; i < rows; i++) {
    const k = i * M + jc;
    const w = [sw.getX(k), sw.getY(k), sw.getZ(k)];
    // 同一行各列权重应一致
    if (Math.abs(sw.getX(i * M) - w[0]) > 1e-6 || Math.abs(sw.getZ(i * M + M - 1) - w[2]) > 1e-6) neg = true;
    let s = 0;
    for (let c = 0; c < 3; c++) { if (w[c] < -1e-7) neg = true; s += w[c]; }
    sumErr = Math.max(sumErr, Math.abs(s - 1));
    const maxIdx = w[0] >= w[1] && w[0] >= w[2] ? 0 : (w[1] >= w[2] ? 1 : 2);
    if (w[maxIdx] > 0.9999) pure[names[maxIdx]]++;
    if (w.filter((x) => x > 0.02 && x < 0.98).length >= 2) mixedRows++;
  }
  check(`[${track.id}] aSurfaceW 全部非负、逐行归一（max|Σ-1|<1e-6）、行内一致`,
    !neg && sumErr < 1e-6, `maxErr=${sumErr.toExponential(1)}`);
  check(`[${track.id}] ribbon 顶点权重覆盖沥青/沙石/泥巴三种纯材质`,
    pure.asphalt > 0 && pure.gravel > 0 && pure.mud > 0,
    `asphalt=${pure.asphalt} gravel=${pure.gravel} mud=${pure.mud}`);
  if (smooth) {
    check(`[${track.id}] 混合行存在（step=${step} 能采样到过渡带）`, mixedRows >= 10, `mixedRows=${mixedRows}`);
    let maxDelta = 0;
    for (let i = 1; i < rows; i++) {
      const a = (i - 1) * M + jc, b = i * M + jc;
      for (let c = 0; c < 3; c++) {
        const va = c === 0 ? sw.getX(a) : c === 1 ? sw.getY(a) : sw.getZ(a);
        const vb = c === 0 ? sw.getX(b) : c === 1 ? sw.getY(b) : sw.getZ(b);
        maxDelta = Math.max(maxDelta, Math.abs(vb - va));
      }
    }
    const limit = step / DEFAULT_SURFACE_BLEND + 0.08;
    check(`[${track.id}] 相邻行权重平缓过渡（max Δ ≤ ${limit.toFixed(2)}，无硬切跳变）`,
      maxDelta <= limit, `maxΔ=${maxDelta.toFixed(3)}`);
  }
  // 顶点均在地形网格边界内
  let outOfBounds = false;
  const lim = track.half - 0.5 + 1e-3;
  for (let i = 0; i < pos.count; i++) {
    if (Math.abs(pos.getX(i)) > lim || Math.abs(pos.getZ(i)) > lim) { outOfBounds = true; break; }
  }
  check(`[${track.id}] ribbon 顶点横向钳制在地形边界内（±${(track.half - 0.5).toFixed(1)}m）`, !outOfBounds);
  return { rows, M };
}
for (const track of TRACKS) {
  ribbonCheck(track, track.id === 'apex-grand' ? 0.9 : 6.0, { smooth: track.id === 'apex-grand' });
}

// 自定义 width（数字=半宽）与无 opts.track 的兼容调用
{
  const t = TRACKS[0];
  const mesh = createRoadRibbon(t.route, 7, {
    heightFn: t.heightAt, material: new THREE.MeshBasicMaterial(), step: 12, track: t,
  });
  const pos = mesh.geometry.attributes.position;
  const uv = mesh.geometry.attributes.uv;
  let M = 1; while (M < uv.count && uv.getX(M) > 1e-4) M++;
  let jc = 0; for (let j = 0; j < M; j++) if (Math.abs(uv.getX(j) - 0.5) < Math.abs(uv.getX(jc) - 0.5)) jc = j;
  let maxLat = 0;
  for (let i = 0; i < pos.count / M; i++) {
    const kc = i * M + jc, k0 = i * M;
    maxLat = Math.max(maxLat, Math.hypot(pos.getX(k0) - pos.getX(kc), pos.getZ(k0) - pos.getZ(kc)));
  }
  check('自定义半宽 width=7 生效（边缘顶点距中心线 ≤ 7.01m）',
    maxLat <= 7.01 && maxLat > 6.8, `maxLat=${maxLat.toFixed(3)}m`);
}

// ============================================================================
const failed = results.filter((r) => !r.ok);
console.log(`\n三材质路面验收：${results.length - failed.length}/${results.length} 通过`);
if (failed.length) {
  console.error('未通过项：\n' + failed.map((r) => `  - ${r.name}`).join('\n'));
  process.exit(1);
}
