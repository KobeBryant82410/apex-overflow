// ============================================================================
// Vegetation.js — 赛道两侧程序化林木（trees-premium 重写版，零外部资源）
// ----------------------------------------------------------------------------
// 旧版问题（用户投诉「几何图形当树」）：
//   · 叶片图集里单片叶仅占 tile 的 2–6%，mipmap 降采样后 alpha 均值跌破 alphaTest，
//     叶子整片被丢弃 → 只剩黑树干 + 零星绿叶，像枯枝 / 黑棍。
//   · 树冠用实心团块 + 平片，剪影与受光都是“几何体”。
// 新版：
//   · 几何与贴图全部来自 ./Trees.js：渐细管树干（板根 + 弯曲）+ 二级分叉枝条，
//     树冠是 ~110–160 张 2×2 微拱叶簇卡（程序化叶簇 / 针叶簇图集，覆盖率≈50%，
//     透明区 RGB 回填 → 远距离不掉叶），顶点法线球化为冠层径向 → 有体积与层次。
//   · 三树种六形态：针叶松（轮生下垂枝 ×2）、阔叶栎（板根粗干 + 分叉主枝 ×2）、
//     白桦（白干细枝 ×2），InstancedMesh 实例化，每棵仅 2 个 draw call 的批次。
//   · 沿路线两侧成片分布（默认 13–100m，近路密集、林团噪声聚簇），避开水面/泥潭/陡坡。
//
// API（保持与旧版兼容）：
//   const veg = createVegetation(scene, terrain, { count, minRouteDistance, maxRouteDistance });
//   veg.update(dt, camera.position);  veg.setDensity(0..1);  veg.dispose();
// ============================================================================

import * as THREE from 'three';
import { createTreeTextures, buildTreeGeometry, buildTreeFarGeometry, patchWind } from './Trees.js';
import { SCATTER_EXCLUSIONS, roadside, ROAD_LEN } from './TrackLayout.js';
import { createGroundCover } from './GroundCover.js';

const TAU = Math.PI * 2;
const clamp = (x, a, b) => (x < a ? a : (x > b ? b : x));

function mulberry32(seed) {
  let s = seed >>> 0;
  return function () {
    s = (s + 0x6D2B79F5) | 0;
    let t = Math.imul(s ^ (s >>> 15), 1 | s);
    t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

function hash2(ix, iz) {
  let h = Math.imul(ix | 0, 374761393) + Math.imul(iz | 0, 668265263);
  h = Math.imul(h ^ (h >>> 13), 1274126177);
  return ((h ^ (h >>> 16)) >>> 0) / 4294967296;
}
// 值噪声：用于“林团”聚簇（成片有林、有林间空地）
function vnoise(x, z) {
  const ix = Math.floor(x), iz = Math.floor(z);
  const fx = x - ix, fz = z - iz;
  const ux = fx * fx * (3 - 2 * fx), uz = fz * fz * (3 - 2 * fz);
  const a = hash2(ix, iz), b = hash2(ix + 1, iz), c = hash2(ix, iz + 1), d = hash2(ix + 1, iz + 1);
  return a * (1 - ux) * (1 - uz) + b * ux * (1 - uz) + c * (1 - ux) * uz + d * ux * uz;
}

// 路边小石块（压扁的多面体，暗灰，尺寸收敛成"路边碎石"而不是大石头）
function buildRock(rnd) {
  const g = new THREE.DodecahedronGeometry(1, 1);
  const p = g.attributes.position;
  const colors = new Float32Array(p.count * 3);
  for (let i = 0; i < p.count; i++) {
    const n = 0.82 + 0.18 * Math.sin(p.getX(i) * 5.1 + p.getZ(i) * 4.3 + p.getY(i) * 3.7);
    p.setXYZ(i, p.getX(i) * n * (0.8 + rnd() * 0.3), p.getY(i) * n * (0.42 + rnd() * 0.2), p.getZ(i) * n * (0.8 + rnd() * 0.3));
    const k = 0.55 + rnd() * 0.35;
    colors[i * 3] = 0.46 * k; colors[i * 3 + 1] = 0.44 * k; colors[i * 3 + 2] = 0.40 * k;
  }
  p.needsUpdate = true;
  g.setAttribute('color', new THREE.BufferAttribute(colors, 3));
  g.computeVertexNormals();
  return g;
}

export function createVegetation(scene, terrain, opts = {}) {
  const seed = opts.seed ?? 73192;
  const totalTrees = clamp(Math.round(opts.count ?? 340), 0, 1500);
  const rockCount = clamp(Math.round(opts.rockCount ?? 110), 0, 800);
  const minD = opts.minRouteDistance ?? 13;
  const maxD = opts.maxRouteDistance ?? 100;
  const castShadow = opts.shadows !== false;
  const rnd = mulberry32(seed);

  const group = new THREE.Group();
  group.name = 'Vegetation';
  if (scene) scene.add(group);

  const wind = {
    uTime: { value: 0 },
    strength: { value: opts.windStrength ?? 0.95 },
    dir: { value: (opts.windDirection instanceof THREE.Vector2 ? opts.windDirection.clone() : new THREE.Vector2(1, 0.28)).normalize() },
  };

  // ---------------- 贴图与材质 ----------------
  const tex = createTreeTextures();
  const normalScale = { pine: 0.9, oak: 1.0, birch: 0.5 };
  const woodMats = {}, folMats = {}, depthWood = {}, depthFol = {};
  const depthWoodMat = patchWind(new THREE.MeshDepthMaterial({ depthPacking: THREE.RGBADepthPacking }), wind, { key: 'tw' });
  for (const kind of ['pine', 'oak', 'birch']) {
    // 木材同样用 Lambert + 法线贴图：树皮不需要 PBR 高光/IBL，省下 Standard 的 GGX + PMREM 采样
    woodMats[kind] = patchWind(new THREE.MeshLambertMaterial({
      map: tex.bark[kind].map, normalMap: tex.bark[kind].normalMap,
      normalScale: new THREE.Vector2(normalScale[kind], normalScale[kind]),
      vertexColors: true,
    }), wind, { key: 'wood-' + kind });
    // 叶片用 Lambert（纯漫反射，无 GGX/IBL 高光）：叶片本来就不反光，片元着色器却轻得多
    folMats[kind] = patchWind(new THREE.MeshLambertMaterial({
      map: tex.leaf[kind], alphaTest: 0.34, alphaToCoverage: true, side: THREE.DoubleSide,
      vertexColors: true,
    }), wind, { sss: 0.42, noFlip: true, key: 'fol-' + kind });
    depthFol[kind] = patchWind(new THREE.MeshDepthMaterial({
      depthPacking: THREE.RGBADepthPacking, map: tex.leaf[kind], alphaTest: 0.34,
    }), wind, { key: 'df-' + kind });
  }
  const rockMat = new THREE.MeshStandardMaterial({ vertexColors: true, roughness: 1, metalness: 0, flatShading: true });

  // ---------------- 原型构建（三树种 × 2 形态） ----------------
  const species = [
    { key: 'pine', variants: 2, weight: 0.34, scale: [0.86, 1.32] },
    { key: 'oak', variants: 2, weight: 0.40, scale: [0.86, 1.30] },
    { key: 'birch', variants: 2, weight: 0.26, scale: [0.82, 1.12] },
  ];
  const protos = [];
  for (const sp of species) {
    for (let v = 0; v < sp.variants; v++) {
      const geo = buildTreeGeometry(sp.key, v, seed + sp.key.length * 977 + v * 131 + 17);
      protos.push({ sp, geo, trees: [], woodMesh: null, folMesh: null });
    }
  }

  // ---------------- 实例放置 ----------------
  const occupied = new Map();
  const CELL = 4;
  function tooClose(x, z, minDist) {
    const cx = Math.floor(x / CELL), cz = Math.floor(z / CELL);
    for (let i = -1; i <= 1; i++) for (let j = -1; j <= 1; j++) {
      const arr = occupied.get((cx + i) + ',' + (cz + j));
      if (arr) for (const p of arr) if ((p.x - x) ** 2 + (p.z - z) ** 2 < minDist * minDist) return true;
    }
    return false;
  }
  function mark(x, z) {
    const k = Math.floor(x / CELL) + ',' + Math.floor(z / CELL);
    if (!occupied.has(k)) occupied.set(k, []);
    occupied.get(k).push({ x, z });
  }
  // 沿路线取样：72% 落在护栏外 3–16m 的林带（保证赛道两侧真有树），28% 落在 16–70m 背景林
  const e0 = Math.max(2.4, minD - 11.2);                       // roadside() 的 lat ≈ 11.75 + extra
  const eMax = Math.max(e0 + 2, Math.min(maxD - 11.2, 88));
  function pickSpot() {
    for (let att = 0; att < 70; att++) {
      const s = rnd() * ROAD_LEN;
      const side = rnd() < 0.5 ? -1 : 1;
      const nearBelt = rnd() < 0.72;
      const beltW = Math.min(15, eMax - e0);
      const extra = nearBelt
        ? e0 + Math.pow(rnd(), 1.3) * beltW
        : Math.min(eMax, e0 + 15 + rnd() * Math.max(0.01, eMax - e0 - 15));
      const p = roadside(s, side, extra);
      const x = p.x + (rnd() - 0.5) * 3.2, z = p.z + (rnd() - 0.5) * 3.2;
      if (Math.abs(x) > 152 || Math.abs(z) > 152) continue;
      const rd = terrain.routeDistance(x, z);
      if (rd < minD || rd > maxD) continue;
      // 林团噪声：有些路段成密林，有些路段留出草地视野
      const grove = vnoise(x * 0.028 + 31.7, z * 0.028 - 11.3);
      const accept = nearBelt ? (0.24 + 0.86 * grove) : (0.20 + 0.85 * grove);
      if (rnd() > accept) continue;
      const type = terrain.surfaceAt(x, z).type;
      if (type === 'mud') continue;
      let wet = false;
      for (const [ox, oz] of [[2, 0], [-2, 0], [0, 2], [0, -2]]) {
        const t = terrain.surfaceAt(x + ox, z + oz).type;
        if (t === 'mud') { wet = true; break; }
      }
      if (wet) continue;
      const y = terrain.heightOnMesh(x, z);
      const slope = Math.hypot(
        terrain.heightOnMesh(x + 1, z) - terrain.heightOnMesh(x - 1, z),
        terrain.heightOnMesh(x, z + 1) - terrain.heightOnMesh(x, z - 1)
      ) / 2;
      if (slope > 0.76) continue;
      // 避开看台 / 观众坡 / 帐篷等布局占位（含树冠余量），不把树种进看台里
      let reserved = false;
      for (let e = 0; e < SCATTER_EXCLUSIONS.length; e++) {
        const ex = SCATTER_EXCLUSIONS[e];
        const rr = ex.r + 2.6;
        if ((x - ex.x) * (x - ex.x) + (z - ex.z) * (z - ex.z) < rr * rr) { reserved = true; break; }
      }
      if (reserved) continue;
      if (tooClose(x, z, 3.0)) continue;
      return { x, y, z, rd };
    }
    return null;
  }
  function chooseProto() {
    let r = rnd();
    for (const sp of species) {
      r -= sp.weight;
      if (r <= 0) {
        const list = protos.filter((p) => p.sp === sp);
        return list[Math.floor(rnd() * list.length) % list.length];
      }
    }
    return protos[protos.length - 1];
  }

  let placed = 0, guard = 0;
  while (placed < totalTrees && guard++ < totalTrees * 30) {
    const proto = chooseProto();
    const spot = pickSpot();
    if (!spot) continue;
    const [s0, s1] = proto.sp.scale;
    proto.trees.push({
      x: spot.x, y: spot.y - 0.06, z: spot.z,
      rot: rnd() * TAU,
      scale: s0 + rnd() * (s1 - s0),
      phase: rnd() * TAU,
    });
    mark(spot.x, spot.z);
    placed++;
  }

  // ---------------- InstancedMesh（近景全细节 + 远景低模，距离 LOD 重排） ----------------
  const dummy = new THREE.Object3D();
  const colr = new THREE.Color();
  const LOD_ON2 = 40 * 40, LOD_OFF2 = 47 * 47;   // 迟滞：40m 内切近景，47m 外切远景
  for (const p of protos) {
    const n = Math.max(1, p.trees.length);
    const farGeo = buildTreeFarGeometry(p.sp.key, p.v, seed + p.sp.key.length * 977 + p.v * 131 + 17);
    p.farGeo = farGeo;
    p.phaseNear = new Float32Array(n);
    p.phaseFar = new Float32Array(n);
    p.phNearAttr = new THREE.InstancedBufferAttribute(p.phaseNear, 1);
    p.phFarAttr = new THREE.InstancedBufferAttribute(p.phaseFar, 1);
    p.phNearAttr.setUsage(THREE.DynamicDrawUsage);
    p.phFarAttr.setUsage(THREE.DynamicDrawUsage);
    p.geo.wood.setAttribute('aPhase', p.phNearAttr);
    p.geo.foliage.setAttribute('aPhase', p.phNearAttr);
    farGeo.wood.setAttribute('aPhase', p.phFarAttr);
    farGeo.foliage.setAttribute('aPhase', p.phFarAttr);
    const mk = (geo, mat, name) => {
      const m = new THREE.InstancedMesh(geo, mat, n);
      m.name = name;
      m.count = n;               // 仅用于预分配 instanceColor，pack 时会写回真实数量
      m.frustumCulled = false;
      m.instanceMatrix.setUsage(THREE.DynamicDrawUsage);
      m.castShadow = castShadow;
      m.receiveShadow = false;
      group.add(m);
      return m;
    };
    p.nearWood = mk(p.geo.wood, woodMats[p.sp.key], 'VegWood_' + p.sp.key);
    p.nearFol = mk(p.geo.foliage, folMats[p.sp.key], 'VegLeaf_' + p.sp.key);
    p.farWood = mk(farGeo.wood, woodMats[p.sp.key], 'VegFarWood_' + p.sp.key);
    p.farFol = mk(farGeo.foliage, folMats[p.sp.key], 'VegFarLeaf_' + p.sp.key);
    p.nearWood.receiveShadow = true;
    p.farWood.receiveShadow = true;
    p.nearWood.customDepthMaterial = depthWoodMat;
    p.farWood.customDepthMaterial = depthWoodMat;
    p.nearFol.customDepthMaterial = depthFol[p.sp.key];
    p.farFol.customDepthMaterial = depthFol[p.sp.key];
    // 每棵树的实例色：树干轻微明暗；树冠偏黄/偏深/偏冷，避免整片林一个绿
    for (const t of p.trees) {
      const wk = 0.86 + rnd() * 0.2;
      t.wr = wk; t.wg = wk * (0.96 + rnd() * 0.06); t.wb = wk * (0.92 + rnd() * 0.08);
      const warm = rnd(), dark = rnd();
      t.fr = clamp(0.86 + rnd() * 0.16 + warm * 0.12 - dark * 0.12, 0.6, 1.2);
      t.fg = clamp(0.88 + rnd() * 0.16 - dark * 0.08, 0.6, 1.2);
      t.fb = clamp(0.82 + rnd() * 0.16 - warm * 0.14, 0.55, 1.15);
      t.lod = 'near';
      t.rank = rnd();
    }
    for (const m of [p.nearWood, p.nearFol, p.farWood, p.farFol]) {
      colr.setRGB(1, 1, 1);
      for (let i = 0; i < n; i++) m.setColorAt(i, colr);
    }
  }

  // 把每个原型的树按当前 LOD / 密度压实写入 InstancedMesh
  let density = 1;
  function packProto(p) {
    let ni = 0, fi = 0;
    for (const t of p.trees) {
      if (t.rank >= density) continue;
      dummy.position.set(t.x, t.y, t.z);
      dummy.rotation.set(0, t.rot, 0);
      dummy.scale.set(t.scale, t.scale, t.scale);
      dummy.updateMatrix();
      if (t.lod === 'near') {
        p.nearWood.setMatrixAt(ni, dummy.matrix); p.nearFol.setMatrixAt(ni, dummy.matrix);
        colr.setRGB(t.wr, t.wg, t.wb); p.nearWood.setColorAt(ni, colr);
        colr.setRGB(t.fr, t.fg, t.fb); p.nearFol.setColorAt(ni, colr);
        p.phaseNear[ni] = t.phase;
        ni++;
      } else {
        p.farWood.setMatrixAt(fi, dummy.matrix); p.farFol.setMatrixAt(fi, dummy.matrix);
        colr.setRGB(t.wr, t.wg, t.wb); p.farWood.setColorAt(fi, colr);
        colr.setRGB(t.fr, t.fg, t.fb); p.farFol.setColorAt(fi, colr);
        p.phaseFar[fi] = t.phase;
        fi++;
      }
    }
    p.nearWood.count = ni; p.nearFol.count = ni; p.farWood.count = fi; p.farFol.count = fi;
    for (const m of [p.nearWood, p.nearFol, p.farWood, p.farFol]) {
      m.instanceMatrix.needsUpdate = true;
      if (m.instanceColor) m.instanceColor.needsUpdate = true;
    }
    p.phNearAttr.needsUpdate = true;
    p.phFarAttr.needsUpdate = true;
  }
  function refreshLOD(cx, cz) {
    for (const p of protos) {
      let dirty = false;
      for (const t of p.trees) {
        const dx = t.x - cx, dz = t.z - cz;
        const d2 = dx * dx + dz * dz;
        if (t.lod === 'near') { if (d2 > LOD_OFF2) { t.lod = 'far'; dirty = true; } }
        else if (d2 < LOD_ON2) { t.lod = 'near'; dirty = true; }
      }
      if (dirty) packProto(p);
    }
  }
  for (const p of protos) packProto(p);

  // ---------------- 路侧碎石（静态 InstancedMesh） ----------------
  const rockMesh = new THREE.InstancedMesh(buildRock(rnd), rockMat, Math.max(1, rockCount));
  rockMesh.name = 'VegRocks';
  {
    let k = 0, tries = 0;
    while (k < rockCount && tries++ < rockCount * 18) {
      const x = (rnd() - 0.5) * 316, z = (rnd() - 0.5) * 316;
      const rd = terrain.routeDistance(x, z);
      if (rd < 10 || rd > 95) continue;
      const type = terrain.surfaceAt(x, z).type;
      if (type === 'water') continue; // legacy guard
      const y = terrain.heightOnMesh(x, z);
      const s = 0.16 + rnd() * 0.42;
      dummy.position.set(x, y - 0.06, z);
      dummy.rotation.set((rnd() - 0.5) * 0.4, rnd() * TAU, (rnd() - 0.5) * 0.4);
      dummy.scale.set(s, s, s);
      dummy.updateMatrix();
      rockMesh.setMatrixAt(k, dummy.matrix);
      k++;
    }
    rockMesh.count = k;
    rockMesh.instanceMatrix.needsUpdate = true;
    rockMesh.receiveShadow = true;
    rockMesh.frustumCulled = false;
    group.add(rockMesh);
  }

  let rockTotal = rockMesh.count;

  // ---------------- 地被：草簇 / 野花 / 碎石 / 失控区拖痕（GroundCover.js） ----------------
  let groundCover = null;
  try {
    groundCover = createGroundCover(terrain, {
      seed: seed + 1777, wind,
      grass: opts.grass ?? 16000, flowers: opts.flowers ?? 820, pebbles: opts.pebbles ?? 1300,
    });
    group.add(groundCover.group);
  } catch (e) { console.warn('ground cover skipped', e); }

  let lastCX = Infinity, lastCZ = Infinity;

  return {
    group,
    treeCount: placed,
    groundCover,
    update(dt, cameraPos) {
      wind.uTime.value += Math.min(0.1, Math.max(0, dt || 0));
      // 相机移动超过 2.5m 才重算 LOD（迟滞区间 40–47m，避免边界抖动）
      if (cameraPos && Number.isFinite(cameraPos.x) && Number.isFinite(cameraPos.z)) {
        const dx = cameraPos.x - lastCX, dz = cameraPos.z - lastCZ;
        if (dx * dx + dz * dz > 6.25) {
          lastCX = cameraPos.x; lastCZ = cameraPos.z;
          refreshLOD(cameraPos.x, cameraPos.z);
        }
      }
    },
    // n ∈ [0,1] 为比例；n > 1 视为目标棵数
    setDensity(n) {
      if (!Number.isFinite(n)) return;
      density = n > 1 ? clamp(n / Math.max(1, totalTrees), 0, 1) : clamp(n, 0, 1);
      for (const p of protos) packProto(p);
      rockMesh.count = Math.round(rockTotal * density);
      groundCover?.setDensity(density);
    },
    dispose() {
      groundCover?.dispose();
      if (group.parent) group.parent.remove(group);
      const geos = new Set(), mats = new Set(), texs = new Set();
      for (const p of protos) {
        geos.add(p.geo.wood); geos.add(p.geo.foliage);
        geos.add(p.farGeo.wood); geos.add(p.farGeo.foliage);
      }
      geos.add(rockMesh.geometry);
      for (const m of [rockMat, depthWoodMat, ...Object.values(woodMats), ...Object.values(folMats), ...Object.values(depthFol)]) if (m) mats.add(m);
      for (const k of Object.keys(tex.bark)) { texs.add(tex.bark[k].map); texs.add(tex.bark[k].normalMap); }
      for (const k of Object.keys(tex.leaf)) texs.add(tex.leaf[k]);
      for (const g of geos) g.dispose();
      for (const m of mats) m.dispose();
      for (const t of texs) t.dispose();
      group.clear();
    },
  };
}

export default createVegetation;
