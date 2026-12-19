// ============================================================================
// Crowd.js — 赛道旁人群角色渲染（SOTA 混合方案，零外部资源）
// ----------------------------------------------------------------------------
// 依据 docs/CROWD_SOTA.md 的查证结论：
//   * 近景 (<40m)：把「完整人体」合并为「一个」BufferGeometry，整套人形靠一个
//     InstancedMesh 绘制；挥手/欢呼/起伏在顶点着色器里按实例相位驱动（VAT 思路，
//     GPU Gems 3 "Animated Crowd Rendering"）。7.5 头身、5 段四肢、头发/队服分层。
//   * 远景 (40–120m)：CanvasTexture 预渲染 8 方位 × 2 姿态人形剪影图集，
//     广告牌 impostor，view-plane 对齐，图集单元 + 队服 tint 由实例属性选择
//     （GPU Pro³ "Optimized Stadium Crowd Rendering" 的 atlas+billboard 简化版）。
//   * 全场共用统一 MeshStandardMaterial + 场景 IBL（main.js 的 scene.environment），
//     MeshBasicMaterial 的 impostor 走同一 ACESFilmic 输出，色调一致。
// Draw call 预算：近景 1 + 远景 1 = 2（远小于 15）。
// API: createCrowd(terrain, opts) -> { group, update(dt, cameraPos), dispose(), ... }
// ============================================================================

import * as THREE from 'three';
import { SPECTATOR_STANDS, STAND } from './TrackLayout.js';

const TAU = Math.PI * 2;

function mulberry32(seed) {
  return function () {
    seed |= 0; seed = (seed + 0x6D2B79F5) | 0;
    let t = Math.imul(seed ^ (seed >>> 15), 1 | seed);
    t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

// 几何部件编号（顶点着色器据此区分摆动方式）
const PART = {
  TORSO: 0, HEAD: 1, HAIR: 2, UPPER_ARM: 3, FOREARM: 4, HAND: 5,
  THIGH: 6, SHIN: 7, FOOT: 8, NECK: 9, PELVIS: 10,
};

// 收敛色板：队服为低饱和红/白/蓝方阵，皮肤/发/裤/鞋为统一中性色。
const SKIN = 0xd8a378, HAIR = 0x2c2622, PANTS = 0x343d4b, SHOE = 0x1b1e24, JERSEY = 0xffffff;
const DEFAULT_PALETTE = [0xb04747, 0xe2dfd5, 0x47668f]; // 低饱和 红 / 白 / 蓝

// ---------------------------------------------------------------------------
// 1) 程序化人体：把多段胶囊/球体/盒子烘焙进「一个」带语义属性的几何体。
//    7.5 头身（身高 1.78m / 头高 ≈0.235m），脚底在局部 y=0，面朝 +Z。
// ---------------------------------------------------------------------------
function createHumanGeometry() {
  const pos = [], nor = [], col = [], part = [], side = [], pivot = [], isJersey = [];
  const _m = new THREE.Matrix4(), _nm = new THREE.Matrix3();
  const _v = new THREE.Vector3(), _n = new THREE.Vector3();
  const _q = new THREE.Quaternion(), _e = new THREE.Euler();

  function add(geo, o) {
    const g = geo.index ? geo.toNonIndexed() : geo;
    const gp = g.attributes.position, gn = g.attributes.normal;
    _m.compose(
      new THREE.Vector3(o.p?.[0] || 0, o.p?.[1] || 0, o.p?.[2] || 0),
      _q.setFromEuler(_e.set(o.r?.[0] || 0, o.r?.[1] || 0, o.r?.[2] || 0)),
      new THREE.Vector3(o.s?.[0] ?? 1, o.s?.[1] ?? 1, o.s?.[2] ?? 1)
    );
    _nm.getNormalMatrix(_m);
    const c = new THREE.Color(o.color);
    for (let i = 0; i < gp.count; i++) {
      _v.fromBufferAttribute(gp, i).applyMatrix4(_m);
      _n.fromBufferAttribute(gn, i).applyMatrix3(_nm).normalize();
      pos.push(_v.x, _v.y, _v.z);
      nor.push(_n.x, _n.y, _n.z);
      col.push(c.r, c.g, c.b);                 // 顶点色（线性空间）
      part.push(o.part);
      side.push(o.side || 0);
      pivot.push(o.pivot?.[0] || 0, o.pivot?.[1] || 0, o.pivot?.[2] || 0);
      isJersey.push(o.jersey ? 1 : 0);
    }
    if (g !== geo) g.dispose();
    geo.dispose();
  }

  // 躯干主体： pelvis + torso（队服区域，白底靠实例 aTint 上色）
  add(new THREE.SphereGeometry(0.15, 10, 8), { color: PANTS, part: PART.PELVIS, p: [0, 0.93, 0], s: [1.02, 0.64, 0.84] });
  add(new THREE.CapsuleGeometry(0.155, 0.27, 3, 10), { color: JERSEY, jersey: 1, part: PART.TORSO, p: [0, 1.235, 0], s: [1.18, 1, 0.78] });
  // 颈 / 头 / 发（发为顶部球冠，后脑勺更厚，一眼看得出是头发）
  add(new THREE.CylinderGeometry(0.052, 0.058, 0.10, 8), { color: SKIN, part: PART.NECK, p: [0, 1.55, 0] });
  const headPivot = [0, 1.50, 0];
  add(new THREE.SphereGeometry(0.108, 10, 8), { color: SKIN, part: PART.HEAD, pivot: headPivot, p: [0, 1.665, 0], s: [0.94, 1.08, 0.98] });
  add(new THREE.SphereGeometry(0.112, 10, 6, 0, TAU, 0, Math.PI * 0.58), { color: HAIR, part: PART.HAIR, pivot: headPivot, p: [0, 1.672, -0.012], s: [0.98, 1.10, 1.02] });

  for (const s of [-1, 1]) {
    const sx = 0.205 * s, shoulder = [sx, 1.45, 0];
    // 袖口（队服）+ 上臂 + 前臂 + 手：统一以肩为旋转枢轴
    add(new THREE.CapsuleGeometry(0.064, 0.055, 2, 8), { color: JERSEY, jersey: 1, part: PART.UPPER_ARM, side: s, pivot: shoulder, p: [sx, 1.415, 0] });
    add(new THREE.CapsuleGeometry(0.05, 0.18, 2, 8), { color: SKIN, part: PART.UPPER_ARM, side: s, pivot: shoulder, p: [sx, 1.30, 0] });
    add(new THREE.CapsuleGeometry(0.043, 0.19, 2, 8), { color: SKIN, part: PART.FOREARM, side: s, pivot: shoulder, p: [sx, 1.02, 0] });
    add(new THREE.SphereGeometry(0.052, 8, 6), { color: SKIN, part: PART.HAND, side: s, pivot: shoulder, p: [sx, 0.865, 0], s: [0.9, 1.1, 0.8] });

    // 大腿 / 小腿 / 鞋：以髋为枢轴做轻微踏步
    const hx = 0.095 * s, hip = [hx, 0.92, 0];
    add(new THREE.CapsuleGeometry(0.070, 0.30, 2, 8), { color: PANTS, part: PART.THIGH, side: s, pivot: hip, p: [hx, 0.735, 0] });
    add(new THREE.CapsuleGeometry(0.052, 0.30, 2, 8), { color: PANTS, part: PART.SHIN, side: s, pivot: hip, p: [hx, 0.315, 0] });
    add(new THREE.BoxGeometry(0.10, 0.105, 0.22), { color: SHOE, part: PART.FOOT, side: s, pivot: hip, p: [hx, 0.055, 0.035] });
  }

  const g = new THREE.BufferGeometry();
  g.setAttribute('position', new THREE.Float32BufferAttribute(pos, 3));
  g.setAttribute('normal', new THREE.Float32BufferAttribute(nor, 3));
  g.setAttribute('color', new THREE.Float32BufferAttribute(col, 3));
  g.setAttribute('aPart', new THREE.Float32BufferAttribute(part, 1));
  g.setAttribute('aSide', new THREE.Float32BufferAttribute(side, 1));
  g.setAttribute('aPivot', new THREE.Float32BufferAttribute(pivot, 3));
  g.setAttribute('aIsJersey', new THREE.Float32BufferAttribute(isJersey, 1));
  g.computeBoundingSphere();
  return g;
}

// ---------------------------------------------------------------------------
// 2) 近景材质：MeshStandardMaterial + 顶点着色器驱动的整体起伏/挥臂/踏步/点头。
//    uTime 为共享 uniform；队服顶点用 aTint 做实例级上色（色块方阵）。
// ---------------------------------------------------------------------------
function makeNearMaterial() {
  const uTime = { value: 0 };
  const uWind = { value: 0.25 };
  const mat = new THREE.MeshStandardMaterial({
    vertexColors: true, roughness: 0.82, metalness: 0.0, envMapIntensity: 0.55,
  });
  mat.onBeforeCompile = (shader) => {
    shader.uniforms.uTime = uTime;
    shader.uniforms.uWind = uWind;
    shader.vertexShader = shader.vertexShader
      .replace('#include <common>', `#include <common>
        uniform float uTime; uniform float uWind;
        attribute float aPhase; attribute float aCheer; attribute float aSeed; attribute vec3 aTint;
        attribute float aPart; attribute float aSide; attribute vec3 aPivot; attribute float aIsJersey;
      `)
      .replace('#include <color_vertex>', `#include <color_vertex>
        vColor.xyz *= mix( vec3(1.0), aTint, aIsJersey );
        vColor.xyz *= 1.0 + (aSeed - 0.5) * 0.10 * (1.0 - aIsJersey); // 个体肤色/发色微差
      `)
      .replace('#include <begin_vertex>', `#include <begin_vertex>
        float ph = aPhase, ch = aCheer, t = uTime;
        // 整体欢呼起伏（含根脚步态）
        transformed.y += sin(t * 2.1 + ph) * 0.018 + max(0.0, sin(t * 1.7 + ph * 0.8)) * 0.055 * ch;
        // 双臂：绕肩关节在身体局部 XY 面内上举挥动（欢呼时可达 ~120°）
        if (aPart > 2.5 && aPart < 5.5) {
          float sw = sin(t * 3.2 + ph + (aSide > 0.0 ? 1.1 : 0.0));
          float ang = aSide * (0.10 + ch * (2.05 + 0.42 * sw));
          float ca = cos(ang), sa = sin(ang);
          vec3 rel = transformed - aPivot;
          rel.xy = vec2(ca * rel.x - sa * rel.y, sa * rel.x + ca * rel.y);
          transformed = aPivot + rel;
        }
        // 双腿：以髋为轴的小幅交替踏步
        if (aPart > 5.5 && aPart < 8.5) {
          float la = sin(t * 2.0 + ph + (aSide > 0.0 ? 3.14159 : 0.0)) * 0.10 * ch;
          float ca = cos(la), sa = sin(la);
          vec3 rel = transformed - aPivot;
          rel.yz = vec2(ca * rel.y - sa * rel.z, sa * rel.y + ca * rel.z);
          transformed = aPivot + rel;
        }
        // 头部 + 头发：轻微点头
        if (aPart > 0.5 && aPart < 2.5) {
          float na = sin(t * 2.6 + ph) * 0.06 * ch;
          float ca = cos(na), sa = sin(na);
          vec3 rel = transformed - aPivot;
          rel.xy = vec2(ca * rel.x - sa * rel.y, sa * rel.x + ca * rel.y);
          transformed = aPivot + rel;
        }
        // 风场：发梢/衣摆微摆
        transformed.x += sin(t * 1.3 + ph) * 0.008 * uWind * (aPart > 1.5 && aPart < 2.5 ? 1.0 : 0.2);
      `);
  };
  mat.customProgramCacheKey = () => 'crowdNear_v1';
  return { material: mat, uTime, uWind };
}

// ---------------------------------------------------------------------------
// 3) 远景 impostor：8 方位 × 2 姿态预渲染到 4×4 CanvasTexture 图集。
//    色图里队服区域为纯白（供实例 tint 相乘），另出一张 mask 图标记队服像素。
// ---------------------------------------------------------------------------
function drawFigure(ctx, S, angleIdx, pose, mask) {
  const az = angleIdx * Math.PI / 4;
  const front = Math.cos(az);
  const back = front < -0.3;
  const w = 0.45 + 0.55 * Math.abs(front);       // 侧身时压窄，正面/背面最宽
  const cx = S * 0.5, ground = S * 0.90, headY = S * 0.24;
  const shirt = '#ffffff';                        // 白底，靠 aTint 上色
  const skin = mask ? '#000000' : '#d8a378';
  const hair = mask ? '#000000' : '#2c2622';
  const pants = mask ? '#000000' : '#343d4b';
  const shoe = mask ? '#000000' : '#1b1e24';

  if (!mask) {
    ctx.fillStyle = 'rgba(0,0,0,0.20)';
    ctx.beginPath(); ctx.ellipse(cx, ground + S * 0.02, S * 0.16 * w, S * 0.028, 0, 0, TAU); ctx.fill();
  }
  const rr = (x, y, ww, hh, r, fill) => {
    ctx.fillStyle = fill; ctx.beginPath();
    if (ctx.roundRect) ctx.roundRect(x, y, ww, hh, r); else ctx.rect(x, y, ww, hh);
    ctx.fill();
  };
  const stroke = (pts, color, lw) => {
    ctx.strokeStyle = color; ctx.lineWidth = lw; ctx.lineCap = 'round'; ctx.lineJoin = 'round';
    ctx.beginPath(); ctx.moveTo(pts[0][0], pts[0][1]);
    for (let i = 1; i < pts.length; i++) ctx.lineTo(pts[i][0], pts[i][1]);
    ctx.stroke();
  };

  // 腿 + 鞋
  const legSep = S * 0.055 * Math.max(0.4, Math.abs(front));
  for (const s of [-1, 1]) {
    rr(cx + s * legSep - S * 0.038 * w, S * 0.50, S * 0.076 * w, ground - S * 0.50, S * 0.03 * w, pants);
    rr(cx + s * legSep - S * 0.046 * w, ground - S * 0.055, S * 0.092 * w, S * 0.055, S * 0.02 * w, shoe);
  }
  // 躯干（队服）+ 颈
  const torsoW = S * 0.23 * w;
  rr(cx - torsoW / 2, S * 0.30, torsoW, S * 0.23, S * 0.045 * w, shirt);
  rr(cx - S * 0.022 * w, S * 0.275, S * 0.044 * w, S * 0.04, S * 0.012, skin);
  // 手臂：pose=0 自然下垂；pose=1 高举欢呼
  for (const s of [-1, 1]) {
    const sx = cx + s * torsoW * 0.52;
    if (pose === 0) {
      stroke([[sx, S * 0.325], [sx + s * S * 0.012, S * 0.44], [sx + s * S * 0.02, S * 0.53]], shirt, S * 0.068 * w);
      stroke([[sx + s * S * 0.02, S * 0.51], [sx + s * S * 0.025, S * 0.60]], skin, S * 0.055 * w);
    } else {
      stroke([[sx, S * 0.325], [sx + s * S * 0.10, S * 0.20]], shirt, S * 0.068 * w);
      stroke([[sx + s * S * 0.10, S * 0.21], [sx + s * S * 0.15, S * 0.10]], skin, S * 0.055 * w);
    }
  }
  // 头 + 发
  ctx.fillStyle = skin;
  ctx.beginPath(); ctx.ellipse(cx, headY + S * 0.03, S * 0.072 * w, S * 0.085, 0, 0, TAU); ctx.fill();
  ctx.fillStyle = hair;
  ctx.beginPath(); ctx.ellipse(cx, headY + S * 0.012, S * 0.078 * w, S * 0.062, 0, Math.PI, TAU); ctx.fill();
  if (back) {
    ctx.fillStyle = hair;
    ctx.beginPath(); ctx.ellipse(cx, headY + S * 0.045, S * 0.073 * w, S * 0.078, 0, 0, TAU); ctx.fill();
  }
}

function makeImpostorAtlas() {
  const S = 128, N = 4;
  const cCol = document.createElement('canvas'); cCol.width = cCol.height = S * N;
  const cMask = document.createElement('canvas'); cMask.width = cMask.height = S * N;
  const g = cCol.getContext('2d'), m = cMask.getContext('2d');
  g.clearRect(0, 0, S * N, S * N);
  m.fillStyle = '#000'; m.fillRect(0, 0, S * N, S * N);
  for (let k = 0; k < 16; k++) {
    const col = k % 4, row = Math.floor(k / 4);
    const angleIdx = k % 8, pose = k >= 8 ? 1 : 0;
    g.save(); g.translate(col * S, row * S); drawFigure(g, S, angleIdx, pose, false); g.restore();
    m.save(); m.translate(col * S, row * S); drawFigure(m, S, angleIdx, pose, true); m.restore();
  }
  const atlas = new THREE.CanvasTexture(cCol);
  atlas.colorSpace = THREE.SRGBColorSpace;
  atlas.flipY = false;                            // 与 shader 中的行映射一致
  atlas.magFilter = THREE.LinearFilter;
  atlas.minFilter = THREE.LinearMipmapLinearFilter;
  atlas.anisotropy = 4;
  const maskTex = new THREE.CanvasTexture(cMask);
  maskTex.colorSpace = THREE.NoColorSpace;
  maskTex.flipY = false;
  maskTex.magFilter = THREE.LinearFilter;
  maskTex.minFilter = THREE.LinearFilter;
  maskTex.generateMipmaps = false;
  return { atlas, maskTex };
}

function makeImpostorMaterial(maskTex) {
  const mat = new THREE.MeshBasicMaterial({
    map: null, transparent: false, alphaTest: 0.45, side: THREE.DoubleSide, fog: true,
  });
  mat.onBeforeCompile = (shader) => {
    shader.uniforms.uMask = { value: maskTex };
    shader.vertexShader = shader.vertexShader
      .replace('#include <common>', `#include <common>
        attribute float aCell; attribute vec3 aTint;
        varying vec2 vMaskUv; varying vec3 vJTint;
      `)
      .replace('#include <uv_vertex>', `#include <uv_vertex>
        float _col = mod(aCell, 4.0);
        float _row = floor(aCell / 4.0);
        vMapUv = vec2((_col + uv.x) * 0.25, (_row + (1.0 - uv.y)) * 0.25);
        vMaskUv = vMapUv;
        vJTint = aTint;
      `);
    shader.fragmentShader = shader.fragmentShader
      .replace('#include <common>', `#include <common>
        uniform sampler2D uMask;
        varying vec2 vMaskUv; varying vec3 vJTint;
      `)
      .replace('#include <map_fragment>', `#include <map_fragment>
        float _jersey = texture2D(uMask, vMaskUv).r;
        diffuseColor.rgb *= mix(vec3(1.0), vJTint, _jersey);
      `);
  };
  mat.customProgramCacheKey = () => 'crowdImpostor_v1';
  // 把图集作为 map 注入（构造时先置 null，编译前补上，避免重复纹理绑定差异）
  mat.userData.atlasBound = false;
  return mat;
}

// ---------------------------------------------------------------------------
// 4) 人群分布：唯一来源 = TrackLayout.SPECTATOR_ZONES（不再沿 CHECKPOINTS 两侧随机站）
//    · grandstand 看台：3–4 排阶梯座，脚底 = 踏板顶面（TrackDressing 用同一份 STAND 数据
//      建踏板：ground + STAND.seatBase + r·STAND.tierRise，排距 rowPitch）；
//    · bank 观众坡（发夹外侧 / 大回环高地）：站在地形上，排距 1.8m，沿宽度方向带轻微错位。
//    每个看台块按自身朝向（ax,az = 宽度轴，ox,oz = 向外）入座，面朝赛道（faceYaw）。
// ---------------------------------------------------------------------------
function buildPeople(terrain, opts) {
  const rnd = mulberry32(opts.seed ?? 20261219);
  const palette = opts.palette || DEFAULT_PALETTE;
  const seats = [];
  SPECTATOR_STANDS.forEach((st, si) => {
    const color = palette[(st.colorIndex + si) % palette.length];
    const isStand = st.kind === 'grandstand';
    for (let r = 0; r < st.rows; r++) {
      const ro = r * st.rowPitch;
      const rx = st.x + st.ox * ro, rz = st.z + st.oz * ro;          // 该排中心（踏板/地面采样点）
      const rowGround = terrain.heightOnMesh(rx, rz);
      const footing = isStand ? rowGround + STAND.seatBase + r * STAND.tierRise : 0;
      for (let c = 0; c < st.cols; c++) {
        const along = (c - (st.cols - 1) / 2) * st.colPitch;
        let jitterAcross = 0;
        let px, pz, y;
        if (isStand) {
          px = rx + st.ax * (along + (rnd() - 0.5) * 0.22);
          pz = rz + st.az * (along + (rnd() - 0.5) * 0.22);
          y = footing;
        } else {
          jitterAcross = (rnd() - 0.5) * 0.55;
          px = rx + st.ax * (along + (rnd() - 0.5) * 0.36) + st.ox * jitterAcross;
          pz = rz + st.az * (along + (rnd() - 0.5) * 0.36) + st.oz * jitterAcross;
          y = terrain.heightOnMesh(px, pz) + 0.02;
        }
        seats.push({
          x: px, z: pz, y,
          face: st.faceYaw + (rnd() - 0.5) * 0.16,
          phase: rnd() * TAU,
          cheer: (isStand ? 0.5 : 0.62) + rnd() * 0.45,
          seed: rnd(),
          scale: 0.93 + rnd() * 0.14,
          color,
        });
      }
    }
  });

  // 按 count 均匀抽样（默认 270；布局座位 242 时全满）
  const target = Math.max(1, Math.min(seats.length, opts.count ?? 270));
  const people = [];
  for (let i = 0; i < target; i++) people.push(seats[Math.floor(i * seats.length / target)]);
  return people;
}

// ---------------------------------------------------------------------------
// 5) 主入口
// ---------------------------------------------------------------------------
export function createCrowd(terrain, opts = {}) {
  const nearDist = opts.nearDistance ?? 40;
  const farDist = opts.farDistance ?? 120;
  const people = buildPeople(terrain, opts);
  const N = people.length;
  const group = new THREE.Group();
  group.name = 'SotaCrowd';

  // 每人的队服线性色（近/远两处复用）
  const tintRGB = new Float32Array(N * 3);
  people.forEach((p, i) => {
    const c = new THREE.Color(p.color);
    tintRGB[i * 3] = c.r; tintRGB[i * 3 + 1] = c.g; tintRGB[i * 3 + 2] = c.b;
  });

  // ---- 近景：1 个 InstancedMesh 绘制全部高细节人体 ----
  const humanGeo = createHumanGeometry();
  const nearMat = makeNearMaterial();
  const near = new THREE.InstancedMesh(humanGeo, nearMat.material, N);
  near.name = 'crowd-near';
  near.instanceMatrix.setUsage(THREE.DynamicDrawUsage);
  near.castShadow = true;
  near.receiveShadow = true;
  near.frustumCulled = false;                     // 实例逐帧重排，交给距离 LOD 裁剪
  const nPhase = new Float32Array(N), nCheer = new Float32Array(N), nSeed = new Float32Array(N), nTint = new Float32Array(N * 3);
  const aPhase = new THREE.InstancedBufferAttribute(nPhase, 1).setUsage(THREE.DynamicDrawUsage);
  const aCheer = new THREE.InstancedBufferAttribute(nCheer, 1).setUsage(THREE.DynamicDrawUsage);
  const aSeed = new THREE.InstancedBufferAttribute(nSeed, 1).setUsage(THREE.DynamicDrawUsage);
  const aTintN = new THREE.InstancedBufferAttribute(nTint, 3).setUsage(THREE.DynamicDrawUsage);
  humanGeo.setAttribute('aPhase', aPhase);
  humanGeo.setAttribute('aCheer', aCheer);
  humanGeo.setAttribute('aSeed', aSeed);
  humanGeo.setAttribute('aTint', aTintN);
  group.add(near);

  // ---- 远景：1 个 InstancedMesh 绘制 billboard impostor ----
  const { atlas, maskTex } = makeImpostorAtlas();
  const impMat = makeImpostorMaterial(maskTex);
  impMat.map = atlas;                             // 补上图集（触发 USE_MAP / vMapUv）
  impMat.needsUpdate = true;
  const quadGeo = new THREE.PlaneGeometry(1, 1);
  const fCell = new Float32Array(N), fTint = new Float32Array(N * 3);
  const aCell = new THREE.InstancedBufferAttribute(fCell, 1).setUsage(THREE.DynamicDrawUsage);
  const aTintF = new THREE.InstancedBufferAttribute(fTint, 3).setUsage(THREE.DynamicDrawUsage);
  quadGeo.setAttribute('aCell', aCell);
  quadGeo.setAttribute('aTint', aTintF);
  const far = new THREE.InstancedMesh(quadGeo, impMat, N);
  far.name = 'crowd-impostor';
  far.instanceMatrix.setUsage(THREE.DynamicDrawUsage);
  far.frustumCulled = false;
  group.add(far);

  const dummy = new THREE.Object3D();
  let time = 0, nearCount = 0, farCount = 0;
  const near2 = nearDist * nearDist, far2 = farDist * farDist;

  function update(dt, cameraPos) {
    time += Math.min(Math.max(dt || 0, 0), 0.1);
    nearMat.uTime.value = time;
    nearMat.uWind.value = 0.22 + 0.08 * Math.sin(time * 0.31);

    let nn = 0, nf = 0;
    const cx = cameraPos.x, cz = cameraPos.z;
    for (let i = 0; i < N; i++) {
      const p = people[i];
      const dx = cx - p.x, dz = cz - p.z;
      const d2 = dx * dx + dz * dz;
      // 沿赛道传播的欢呼波浪，让整片看台有节奏而非各自乱抖
      const wave = 0.62 + 0.38 * Math.sin(time * 1.5 - p.x * 0.025 - p.z * 0.025);
      const cheer = p.cheer * wave;

      if (d2 < near2) {
        dummy.position.set(p.x, p.y, p.z);
        dummy.rotation.set(0, p.face, 0);
        dummy.scale.setScalar(p.scale);
        dummy.updateMatrix();
        near.setMatrixAt(nn, dummy.matrix);
        nPhase[nn] = p.phase; nCheer[nn] = cheer; nSeed[nn] = p.seed;
        nTint[nn * 3] = tintRGB[i * 3]; nTint[nn * 3 + 1] = tintRGB[i * 3 + 1]; nTint[nn * 3 + 2] = tintRGB[i * 3 + 2];
        nn++;
      } else if (d2 < far2) {
        // 广告牌朝向相机；图集单元按「人物朝向 vs 相机方位」的相对角选取
        const yaw = Math.atan2(dx, dz);
        dummy.position.set(p.x, p.y + 0.93 * p.scale, p.z);
        dummy.rotation.set(0, yaw, 0);
        dummy.scale.set(1.18 * p.scale, 1.86 * p.scale, 1);
        dummy.updateMatrix();
        far.setMatrixAt(nf, dummy.matrix);
        let ai = Math.round(((yaw - p.face) / TAU) * 8);
        ai = ((ai % 8) + 8) % 8;
        const pose = (cheer > 0.62 && Math.sin(time * 3.0 + p.phase) > 0.1) ? 1 : 0;
        fCell[nf] = pose * 8 + ai;
        fTint[nf * 3] = tintRGB[i * 3]; fTint[nf * 3 + 1] = tintRGB[i * 3 + 1]; fTint[nf * 3 + 2] = tintRGB[i * 3 + 2];
        nf++;
      }
    }
    nearCount = nn; farCount = nf;
    near.count = nn; far.count = nf;
    near.instanceMatrix.needsUpdate = true;
    far.instanceMatrix.needsUpdate = true;
    aPhase.needsUpdate = true; aCheer.needsUpdate = true; aSeed.needsUpdate = true; aTintN.needsUpdate = true;
    aCell.needsUpdate = true; aTintF.needsUpdate = true;
  }

  function dispose() {
    if (group.parent) group.parent.remove(group);
    near.dispose?.(); far.dispose?.();
    humanGeo.dispose(); nearMat.material.dispose();
    quadGeo.dispose(); impMat.dispose();
    atlas.dispose(); maskTex.dispose();
  }

  // 首帧给一个中性相机位置，避免首帧 count=0 的闪烁（main 每帧都会调 update）
  update(0, { x: 0, y: 0, z: 0 });

  return {
    group, update, dispose,
    count: N,
    get nearCount() { return nearCount; },
    get farCount() { return farCount; },
  };
}

export default createCrowd;
