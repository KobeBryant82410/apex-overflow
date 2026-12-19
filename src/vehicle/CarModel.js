import * as THREE from 'three';
import { RoundedBoxGeometry } from 'three/addons/geometries/RoundedBoxGeometry.js';
import { mergeGeometries } from 'three/addons/utils/BufferGeometryUtils.js';
import { VEHICLE } from '../core/Config.js';
import { applyLivery } from './Liveries.js';

const V = VEHICLE;

/* ================================================================== *
 * 程序化纹理（全部运行时 Canvas 生成，无外部资源）
 * ================================================================== */

/** 金属漆片法线：平整底 + 随机微小平片扰动。 */
function makeFlakeNormal(size = 256) {
  const c = document.createElement('canvas');
  c.width = c.height = size;
  const ctx = c.getContext('2d');
  const img = ctx.createImageData(size, size);
  for (let i = 0; i < size * size; i++) {
    let nx = 0, ny = 0;
    if (Math.random() < 0.26) {
      const a = Math.random() * Math.PI * 2;
      const r = 0.35 + Math.random() * 0.5;
      nx = Math.cos(a) * r; ny = Math.sin(a) * r;
    } else {
      nx = (Math.random() - 0.5) * 0.06;
      ny = (Math.random() - 0.5) * 0.06;
    }
    const nz = Math.sqrt(Math.max(0.35, 1 - nx * nx - ny * ny));
    img.data[i * 4] = (nx * 0.5 + 0.5) * 255;
    img.data[i * 4 + 1] = (ny * 0.5 + 0.5) * 255;
    img.data[i * 4 + 2] = nz * 255;
    img.data[i * 4 + 3] = 255;
  }
  ctx.putImageData(img, 0, 0);
  const t = new THREE.CanvasTexture(c);
  t.wrapS = t.wrapT = THREE.RepeatWrapping;
  t.repeat.set(88, 88);
  t.anisotropy = 8;
  return t;
}

/** 漆面细节：细划痕 + 颗粒，作为 roughnessMap 使用。 */
function makePaintDetail(size = 512) {
  const c = document.createElement('canvas');
  c.width = c.height = size;
  const ctx = c.getContext('2d');
  ctx.fillStyle = '#e8e8e8';
  ctx.fillRect(0, 0, size, size);
  for (let i = 0; i < 220; i++) {
    const x = Math.random() * size, y = Math.random() * size;
    const len = 12 + Math.random() * 90;
    const v = 190 + Math.random() * 55 | 0;
    ctx.strokeStyle = `rgba(${v},${v},${v},0.16)`;
    ctx.lineWidth = 0.5 + Math.random();
    ctx.beginPath();
    ctx.moveTo(x, y);
    ctx.lineTo(x + len * 0.9, y + (Math.random() - 0.5) * 5);
    ctx.stroke();
  }
  const img = ctx.getImageData(0, 0, size, size);
  for (let i = 0; i < img.data.length; i += 4) {
    const n = (Math.random() - 0.5) * 12;
    img.data[i] += n; img.data[i + 1] += n; img.data[i + 2] += n;
  }
  ctx.putImageData(img, 0, 0);
  const t = new THREE.CanvasTexture(c);
  t.wrapS = t.wrapT = THREE.RepeatWrapping;
  t.repeat.set(3, 3);
  return t;
}

/** 碳纤维斜纹法线。 */
function makeCarbonNormal(size = 128) {
  const c = document.createElement('canvas');
  c.width = c.height = size;
  const ctx = c.getContext('2d');
  const img = ctx.createImageData(size, size);
  const cell = 8;
  for (let y = 0; y < size; y++) {
    for (let x = 0; x < size; x++) {
      const i = (y * size + x) * 4;
      const bx = Math.floor(x / cell) % 2, by = Math.floor(y / cell) % 2;
      const u = (x % cell) / cell, v = (y % cell) / cell;
      let nx = 0, ny = 0;
      if (bx === by) nx = Math.sin(u * Math.PI) * 0.35;
      else ny = Math.sin(v * Math.PI) * 0.35;
      const nz = Math.sqrt(Math.max(0.2, 1 - nx * nx - ny * ny));
      img.data[i] = (nx * 0.5 + 0.5) * 255;
      img.data[i + 1] = (ny * 0.5 + 0.5) * 255;
      img.data[i + 2] = nz * 255;
      img.data[i + 3] = 255;
    }
  }
  ctx.putImageData(img, 0, 0);
  const t = new THREE.CanvasTexture(c);
  t.wrapS = t.wrapT = THREE.RepeatWrapping;
  t.repeat.set(14, 14);
  return t;
}

function mat(color, opts = {}) {
  return new THREE.MeshPhysicalMaterial({
    color, roughness: 0.5, metalness: 0.1, ...opts,
  });
}

/** 车漆着色器注入：随视角闪烁的金属片 + 清漆边缘 fresnel。 */
function injectCarPaint(material) {
  material.onBeforeCompile = (shader) => {
    shader.vertexShader = shader.vertexShader
      .replace('#include <common>', '#include <common>\nvarying vec3 vCPos;\nvarying vec3 vCNrm;')
      .replace('#include <begin_vertex>', '#include <begin_vertex>\nvCPos = transformed;\nvCNrm = normalize(objectNormal);');

    shader.fragmentShader = shader.fragmentShader
      .replace('#include <common>', `#include <common>
varying vec3 vCPos;
varying vec3 vCNrm;
float cpHash(vec3 p) {
  p = fract(p * 0.3183099 + vec3(0.71, 0.113, 0.419));
  p *= 17.0;
  return fract(p.x * p.y * p.z * (p.x + p.y + p.z));
}
`)
      .replace('#include <emissivemap_fragment>', `#include <emissivemap_fragment>
vec3 cpView = normalize(vViewPosition);
vec3 cpNrm = normalize(normal);
float cpFres = pow(1.0 - clamp(dot(cpNrm, cpView), 0.0, 1.0), 4.0);
float cpH = cpHash(floor(vCPos * 250.0));
float cpSpark = smoothstep(0.875, 0.998, cpH)
  * pow(clamp(dot(reflect(-cpView, cpNrm), normalize(vec3(0.35, 0.80, 0.45))), 0.0, 1.0), 7.0);
diffuseColor.rgb += cpSpark * 0.50;
totalEmissiveRadiance += vec3(0.10, 0.012, 0.016) * cpFres * 0.45;
`);
  };
  material.customProgramCacheKey = () => 'cpaint-v1';
}

/* ================================================================== *
 * 曲面几何工具：替代方盒子，形成真实车身弧线
 * ================================================================== */

/** 细分曲面面板：y = fn(u,v)，自带 uv 与法线。 */
function curvedPanel(w, l, segX, segZ, fn) {
  const pos = [], uv = [], idx = [];
  for (let j = 0; j <= segZ; j++) {
    for (let i = 0; i <= segX; i++) {
      const u = i / segX, v = j / segZ;
      const x = (u - 0.5) * w, z = (v - 0.5) * l;
      pos.push(x, fn(u, v, x, z), z);
      uv.push(u, v);
    }
  }
  for (let j = 0; j < segZ; j++) {
    for (let i = 0; i < segX; i++) {
      const a = j * (segX + 1) + i, b = a + 1;
      const c = a + segX + 1, d = c + 1;
      idx.push(a, c, b, b, c, d);
    }
  }
  const g = new THREE.BufferGeometry();
  g.setAttribute('position', new THREE.Float32BufferAttribute(pos, 3));
  g.setAttribute('uv', new THREE.Float32BufferAttribute(uv, 2));
  g.setIndex(idx);
  g.computeVertexNormals();
  return g;
}

/** 带倒角的圆角厚板：保险杠 / 侧裙，规避纯 Box 观感。 */
function roundedSlab(w, h, d, r) {
  const s = new THREE.Shape();
  const x = w / 2, y = h / 2;
  s.moveTo(-x + r, -y);
  s.lineTo(x - r, -y);
  s.quadraticCurveTo(x, -y, x, -y + r);
  s.lineTo(x, y - r);
  s.quadraticCurveTo(x, y, x - r, y);
  s.lineTo(-x + r, y);
  s.quadraticCurveTo(-x, y, -x, y - r);
  s.lineTo(-x, -y + r);
  s.quadraticCurveTo(-x, -y, -x + r, -y);
  const g = new THREE.ExtrudeGeometry(s, {
    depth: d, bevelEnabled: true, bevelThickness: 0.025,
    bevelSize: 0.025, bevelSegments: 2, curveSegments: 5, steps: 1,
  });
  g.translate(0, 0, -d / 2);
  return g;
}

/** 挤出成型的轮眉：拱形带 + 倒角唇边。 */
function fenderFlare(radius, thickness) {
  const s = new THREE.Shape();
  const ro = radius, ri = radius - thickness;
  const a0 = 0.06, a1 = Math.PI - 0.06;
  s.absarc(0, 0, ro, a0, a1, false);
  s.absarc(0, 0, ri, a1, a0, true);
  s.closePath();
  const g = new THREE.ExtrudeGeometry(s, {
    depth: 0.20, bevelEnabled: true, bevelThickness: 0.022,
    bevelSize: 0.022, bevelSegments: 2, curveSegments: 26, steps: 1,
  });
  g.translate(0, 0, -0.10);
  g.rotateY(Math.PI / 2);
  return g;
}

/* ================================================================== *
 * 主构造
 * ================================================================== */

/** 程序化精细建模：奥迪风格低趴宽体赛车化轿车。无外部美术资源。 */
export function createCarModel(scene) {
  const group = new THREE.Group();
  group.name = 'player-car';

  // 静置轮心 = 轮拱中心：halfHeight(0.44) + 静止悬挂长度(restLength 0.44 - 约0.10静态压缩)
  // 轮眉/内衬/轮拱洞必须全部共用此高度，否则轮子会「挂在车体外」而非嵌在轮拱里。
  const ARCH_CY = -V.halfHeight - (V.suspension.restLength - 0.10); // ≈ -0.78
  const ARCH_R = 0.56;                                               // 轮拱洞半径（spec §4）
  const FLANGE_R = 0.60;                                             // 轮眉外缘略大于洞，包覆洞边并外鼓
  const BODY_SIDE_X = 1.05;                                          // 侧围外表面 x（挤出宽 2.10 的一半）

  const flake = makeFlakeNormal();
  const flakeCC = flake.clone();
  flakeCC.repeat.set(58, 58);
  const detail = makePaintDetail();
  const carbon = makeCarbonNormal();

  // —— 材质 ——
  const paint = mat(0x7a1620, {
    metalness: 0.40, roughness: 0.42, envMapIntensity: 0.5,
    normalMap: flake, normalScale: new THREE.Vector2(0.16, 0.16),
    roughnessMap: detail,
    clearcoat: 0.85, clearcoatRoughness: 0.12,
    clearcoatNormalMap: flakeCC, clearcoatNormalScale: new THREE.Vector2(0.02, 0.02),
  });
  injectCarPaint(paint);
  // 水平面板（引擎盖/车顶/尾箱）专用哑光车漆：真实赛车常用哑光贴膜，
  // 物理上消除正对天空时把整片天光镜面反射成白板的问题（SOTA 做法：分区材质而非全局调参）
  const paintMatte = mat(0x6e141d, {
    metalness: 0.05, roughness: 0.82, envMapIntensity: 0.12,
    normalMap: flake, normalScale: new THREE.Vector2(0.10, 0.10),
    clearcoat: 0.15, clearcoatRoughness: 0.5,
  });
  const paintDark = mat(0x260a0e, {
    metalness: 0.5, roughness: 0.42, envMapIntensity: 0.8,
    normalMap: flake, normalScale: new THREE.Vector2(0.16, 0.16),
    clearcoat: 0.8, clearcoatRoughness: 0.08,
  });
  // 玻璃：透射 0.68 / clearcoat 0.55 / clearcoatRoughness 0.16 → 消除后窗白团
  const glass = mat(0x8fa9bb, {
    metalness: 0, roughness: 0.16, envMapIntensity: 0.6,
    transmission: 0.68, thickness: 0.045, ior: 1.46,
    transparent: true, opacity: 0.5, depthWrite: false,
    clearcoat: 0.55, clearcoatRoughness: 0.16,
    side: THREE.DoubleSide,
  });
  // 车顶/饰条哑光化：高金属度+低粗糙度在强光下会烧成白条，尤其俯视追尾镜头
  const chrome = mat(0x9aa4ae, { metalness: 0.6, roughness: 0.48, envMapIntensity: 0.35, clearcoat: 0.1 });
  const satin = mat(0x7f8994, { metalness: 0.35, roughness: 0.68, envMapIntensity: 0.25 });
  const dark = mat(0x14181d, { metalness: 0.2, roughness: 0.78 });
  const gap = mat(0x07090b, { metalness: 0.1, roughness: 0.92 });
  const rubber = mat(0x1a1c1f, { metalness: 0, roughness: 0.96 });
  const rubberSide = mat(0x23262a, { metalness: 0, roughness: 0.86 });
  const rimMat = mat(0xb4bec9, { metalness: 0.9, roughness: 0.23, envMapIntensity: 0.8 });
  const brakeMat = mat(0x8d959d, { metalness: 0.85, roughness: 0.45 });
  const holeMat = mat(0x16191c, { metalness: 0.3, roughness: 0.9 });
  const caliper = mat(0xc83226, { metalness: 0.5, roughness: 0.38 });
  const cf = mat(0x1c2026, {
    metalness: 0.45, roughness: 0.34,
    normalMap: carbon, normalScale: new THREE.Vector2(0.32, 0.32),
    clearcoat: 1, clearcoatRoughness: 0.1,
  });
  const leather = mat(0x24262c, { metalness: 0, roughness: 0.9 });
  const stitch = mat(0x8d7a63, { metalness: 0, roughness: 0.86 });
  const screenMat = mat(0x0a1824, { emissive: 0x1a6ea8, emissiveIntensity: 0.55, metalness: 0.1, roughness: 0.15 });
  const amberMat = mat(0xffae2b, { emissive: 0xff8a00, emissiveIntensity: 0.5, roughness: 0.2 });
  const clearMat = mat(0xcfe2ee, { emissive: 0x88aabb, emissiveIntensity: 0.15, roughness: 0.15 });

  const headMat = mat(0xeaf3ff, {
    emissive: 0xcfe4ff, emissiveIntensity: 1.4, roughness: 0.08,
    transparent: true, opacity: 0.6, clearcoat: 1, clearcoatRoughness: 0.02,
  });
  const tailMat = mat(0x9a1010, {
    emissive: 0xff2414, emissiveIntensity: 0.6, roughness: 0.18,
    clearcoat: 1, clearcoatRoughness: 0.05,
  });

  group.userData.paintMaterial = paint;

  // —— 小工具 ——
  const add = (geo, m, x, y, z, parent = group, shadows = true) => {
    const mesh = new THREE.Mesh(geo, m);
    mesh.position.set(x, y, z);
    mesh.castShadow = shadows; mesh.receiveShadow = shadows;
    parent.add(mesh); return mesh;
  };
  const strut = (a, b, w, d, m, parent = group, shadows = true) => {
    const dir = new THREE.Vector3().subVectors(b, a);
    const len = dir.length();
    const mesh = add(new THREE.BoxGeometry(w, len, d), m, 0, 0, 0, parent, shadows);
    mesh.position.copy(a).add(b).multiplyScalar(0.5);
    mesh.quaternion.setFromUnitVectors(new THREE.Vector3(0, 1, 0), dir.normalize());
    return mesh;
  };
  const quad = (a, b, c, d, m, parent = group) => {
    const g = new THREE.BufferGeometry();
    g.setAttribute('position', new THREE.Float32BufferAttribute([...a, ...b, ...c, ...a, ...c, ...d], 3));
    g.computeVertexNormals();
    const mesh = new THREE.Mesh(g, m);
    mesh.castShadow = false; mesh.receiveShadow = false;
    parent.add(mesh); return mesh;
  };
  const inst = (geo, m, items, parent = group, shadows = true) => {
    const im = new THREE.InstancedMesh(geo, m, items.length);
    const d = new THREE.Object3D();
    items.forEach((it, i) => {
      d.position.set(it.p ? it.p[0] : 0, it.p ? it.p[1] : 0, it.p ? it.p[2] : 0);
      d.rotation.set(it.r ? it.r[0] : 0, it.r ? it.r[1] : 0, it.r ? it.r[2] : 0);
      d.scale.set(it.s ? it.s[0] : 1, it.s ? it.s[1] : 1, it.s ? it.s[2] : 1);
      d.updateMatrix(); im.setMatrixAt(i, d.matrix);
    });
    im.instanceMatrix.needsUpdate = true;
    im.castShadow = shadows; im.receiveShadow = shadows;
    parent.add(im); return im;
  };
  const helix = (radius, height, turns, tubeR, m, parent, x, y, z) => {
    const n = Math.round(turns * 14), pts = [];
    for (let i = 0; i <= n; i++) {
      const t = i / n, a = t * turns * Math.PI * 2;
      pts.push(new THREE.Vector3(Math.cos(a) * radius, t * height - height / 2, Math.sin(a) * radius));
    }
    const curve = new THREE.CatmullRomCurve3(pts);
    return add(new THREE.TubeGeometry(curve, n, tubeR, 5, false), m, x, y, z, parent);
  };

  /* ================================================================
   * 1. 车身：Y0 侧影整体挤出 + 真轮拱开口 + 连体车顶立柱
   *    结构性修复：车侧下沿到 y=-0.90，轮心 y≈-0.78，
   *    离地视觉≈0.34m，轮拱切入侧围而非悬在车底。
   * ================================================================ */

  // 侧围轮廓：shape 的 x=车体 z，y=车体 y；轮拱为轮廓上的真实开口
  const sideShape = new THREE.Shape();
  sideShape.moveTo(-2.32, 0.18);
  sideShape.lineTo(2.32, 0.18);
  sideShape.lineTo(2.32, -0.90);
  const archCut = (cz) => {
    sideShape.lineTo(cz + ARCH_R, -0.90);
    sideShape.lineTo(cz + ARCH_R, ARCH_CY);
    sideShape.absarc(cz, ARCH_CY, ARCH_R, 0, Math.PI, false);
    sideShape.lineTo(cz - ARCH_R, -0.90);
  };
  archCut(1.62);
  archCut(-1.62);
  sideShape.lineTo(-2.32, -0.90);
  sideShape.closePath();
  const sideGeo = new THREE.ExtrudeGeometry(sideShape, {
    depth: 2.10, bevelEnabled: true, bevelThickness: 0.02,
    bevelSize: 0.02, bevelSegments: 1, curveSegments: 18, steps: 1,
  });
  sideGeo.translate(0, 0, -1.05);
  sideGeo.rotateY(-Math.PI / 2);   // 挤出方向 → 车体 X，轮廓 x → 车体 Z
  add(sideGeo, paint, 0, 0, 0);

  // 长而低的引擎盖：边缘压到腰线 y≈0.19（与侧围顶齐平，不再悬空），中脊隆起。
  add(curvedPanel(2.00, 1.60, 20, 24, (u, v) =>
    0.03 * Math.sin(Math.PI * v)
    + 0.05 * Math.exp(-Math.pow((u - 0.5) / 0.17, 2)) * Math.sin(Math.PI * v)
  ), paintMatte, 0, 0.19, -1.45);
  // 连体短圆顶（与 A/B/C 柱共边，无天窗无射灯）
  add(curvedPanel(1.46, 1.00, 20, 20, (u, v) =>
    0.04 * Math.sin(Math.PI * u) * Math.sin(Math.PI * v)
  ), paintMatte, 0, 0.52, 0.30);
  // 短尾箱盖：前缘压到腰线 y≈0.19（接后窗下沿），尾部微翘鸭尾
  add(curvedPanel(1.90, 1.00, 20, 20, (u, v) =>
    0.012 + 0.04 * Math.pow(v, 3) * Math.sin(Math.PI * u)
  ), paintMatte, 0, 0.19, 1.80);

  // 引擎盖百叶 / 卡扣（细节后置，不抢剪影）
  {
    const vents = [];
    for (const s of [-1, 1]) {
      for (let i = 0; i < 6; i++) vents.push({ p: [s * 0.66, 0.235, -1.10 + i * 0.068], r: [-0.2, 0, 0] });
    }
    inst(new THREE.BoxGeometry(0.32, 0.010, 0.036), gap, vents, group, false);
    inst(new THREE.CylinderGeometry(0.016, 0.016, 0.010, 8), chrome, [
      { p: [-0.82, 0.225, -2.14] }, { p: [0.82, 0.225, -2.14] },
      { p: [-0.82, 0.225, -0.78] }, { p: [0.82, 0.225, -0.78] },
    ], group, false);
  }

  // 车门曲面外鼓：覆盖侧围中下部，从上沿 0.18 到门槛 -0.58
  for (const s of [-1, 1]) {
    for (const [z, len] of [[-0.44, 1.10], [0.80, 1.10]]) {
      const door = add(curvedPanel(0.46, len, 10, 18, (u, v) =>
        0.020 * Math.sin(Math.PI * u) * Math.sin(Math.PI * v)
      ), paint, s * 1.055, -0.35, z);
      door.rotation.z = -s * Math.PI / 2;
    }
  }
  // 面板缝 0.018：门缝 + 机盖/尾箱缝
  {
    const seams = [];
    for (const s of [-1, 1]) {
      for (const z of [-1.02, 0.22, 1.40]) seams.push({ p: [s * 1.075, -0.35, z] });
      seams.push({ p: [s * 1.03, 0.205, -1.45] });
      seams.push({ p: [s * 0.99, 0.205, 1.80] });
    }
    seams.push({ p: [0, 0.205, -0.65] });
    seams.push({ p: [0, 0.205, 1.30] });
    inst(new THREE.BoxGeometry(0.018, 0.46, 0.018), gap, seams.filter(x => x.p[0] !== 0), group, false);
    inst(new THREE.BoxGeometry(2.00, 0.018, 0.018), gap, seams.filter(x => x.p[0] === 0), group, false);
  }
  for (const s of [-1, 1]) {
    add(new THREE.BoxGeometry(0.016, 0.020, 4.40), chrome, s * 1.055, 0.185, 0, group, false);
  }

  // A / B / C 柱：与侧围、车顶共边的宽柱（A 过前轮心，C 过后轮心）
  for (const s of [-1, 1]) {
    strut(new THREE.Vector3(s * 0.88, 0.19, -0.66), new THREE.Vector3(s * 0.72, 0.50, -0.18), 0.16, 0.14, paint);
    strut(new THREE.Vector3(s * 0.92, 0.19, 0.30), new THREE.Vector3(s * 0.76, 0.50, 0.30), 0.14, 0.12, paint);
    strut(new THREE.Vector3(s * 0.90, 0.19, 1.10), new THREE.Vector3(s * 0.74, 0.50, 0.78), 0.18, 0.16, paint);
  }

  /* ================================================================
   * 2. 玻璃：下沿 y=0.19 / 上沿 y=0.49，面积≈侧视 25%
   * ================================================================ */
  quad([-0.80, 0.19, -0.62], [0.80, 0.19, -0.62], [0.72, 0.50, -0.18], [-0.72, 0.50, -0.18], glass);
  quad([-0.80, 0.19, 1.30], [0.80, 0.19, 1.30], [0.72, 0.50, 0.78], [-0.72, 0.50, 0.78], glass);
  for (const s of [-1, 1]) {
    quad([s * 0.925, 0.19, -0.60], [s * 0.925, 0.19, 0.28],
      [s * 0.78, 0.49, 0.28], [s * 0.76, 0.49, -0.18], glass);
    quad([s * 0.925, 0.19, 0.34], [s * 0.925, 0.19, 1.28],
      [s * 0.76, 0.49, 0.78], [s * 0.78, 0.49, 0.34], glass);
    // 窗框：下沿与 B 柱内侧 0.02 暗框，避免贴片感
    add(new THREE.BoxGeometry(0.020, 0.024, 0.94), dark, s * 0.93, 0.187, -0.16, group, false);
    add(new THREE.BoxGeometry(0.020, 0.024, 0.94), dark, s * 0.93, 0.187, 0.81, group, false);
    add(new THREE.BoxGeometry(0.62, 0.012, 0.016), dark, s * 0.36, 0.205, -0.58, group, false).rotation.y = s * 0.18;
  }

  /* ================================================================
   * 3. 前脸：宽扁格栅 / 分层矩阵大灯 / 前唇
   * ================================================================ */
  add(roundedSlab(1.66, 0.30, 0.08, 0.06), dark, 0, 0.055, -2.29);
  add(new RoundedBoxGeometry(1.54, 0.24, 0.04, 2, 0.02), gap, 0, 0.06, -2.335, group, false);
  {
    const slats = [];
    for (let i = 0; i < 5; i++) slats.push({ p: [0, -0.035 + i * 0.048, -2.355] });
    inst(new THREE.BoxGeometry(1.54, 0.016, 0.030), chrome, slats, group, false);
    const bars = [];
    for (let i = 0; i < 13; i++) bars.push({ p: [-0.72 + i * 0.12, 0.06, -2.358] });
    inst(new THREE.BoxGeometry(0.011, 0.22, 0.018), satin, bars, group, false);
  }
  // 四环徽标暗示
  for (let i = 0; i < 4; i++) {
    add(new THREE.TorusGeometry(0.032, 0.007, 6, 14), chrome, -0.09 + i * 0.06, 0.205, -2.30, group, false);
  }
  // 分层矩阵大灯
  for (const s of [-1, 1]) {
    add(roundedSlab(0.66, 0.18, 0.12, 0.05), dark, s * 0.79, 0.20, -2.25);
    for (const dx of [-0.15, 0.15]) {
      add(new THREE.CylinderGeometry(0.072, 0.044, 0.08, 18, 1, true), chrome, s * 0.79 + dx, 0.21, -2.295, group, false).rotation.x = Math.PI / 2;
      add(new THREE.SphereGeometry(0.036, 12, 10), headMat, s * 0.79 + dx, 0.21, -2.335, group, false);
      add(new THREE.SphereGeometry(0.066, 18, 12), headMat, s * 0.79 + dx, 0.21, -2.36, group, false).scale.z = 0.42;
    }
    add(new RoundedBoxGeometry(0.64, 0.17, 0.028, 2, 0.035), headMat, s * 0.79, 0.20, -2.375, group, false);
    add(new THREE.BoxGeometry(0.56, 0.018, 0.018), clearMat, s * 0.79, 0.115, -2.385, group, false);
    add(new THREE.BoxGeometry(0.07, 0.13, 0.018), amberMat, s * 1.12, 0.20, -2.33, group, false);
  }
  // 前唇 / 风刀 / 进气（低位 canine：贴合下延侧围）
  add(roundedSlab(1.80, 0.12, 0.30, 0.05), dark, 0, -0.66, -2.30);
  add(new THREE.BoxGeometry(1.96, 0.035, 0.36), cf, 0, -0.74, -2.36);
  for (const s of [-1, 1]) {
    add(new THREE.BoxGeometry(0.04, 0.16, 0.30), cf, s * 0.98, -0.68, -2.30, group, false).rotation.x = 0.16;
    add(new THREE.CylinderGeometry(0.05, 0.05, 0.018, 14), gap, s * 0.70, -0.62, -2.335, group, false).rotation.x = Math.PI / 2;
  }

  /* ================================================================
   * 4. 尾部：贯穿灯带 / 分段 LED / 扩散器 / 排气 / 小鸭尾
   * ================================================================ */
  add(roundedSlab(1.72, 0.14, 0.06, 0.04), gap, 0, 0.19, 2.30, group, false);
  add(new THREE.BoxGeometry(1.34, 0.026, 0.018), tailMat, 0, 0.20, 2.345, group, false);
  for (const s of [-1, 1]) {
    add(roundedSlab(0.64, 0.16, 0.08, 0.045), dark, s * 0.79, 0.19, 2.30);
    const segs = [];
    for (let i = 0; i < 5; i++) segs.push({ p: [s * 0.79 - 0.20 + i * 0.10, 0.205, 2.358] });
    inst(new THREE.BoxGeometry(0.074, 0.085, 0.012), tailMat, segs, group, false);
    add(new THREE.BoxGeometry(0.075, 0.11, 0.012), amberMat, s * 1.12, 0.19, 2.356, group, false);
    add(new THREE.BoxGeometry(0.066, 0.06, 0.012), clearMat, s * 0.53, 0.18, 2.356, group, false);
    add(new THREE.CylinderGeometry(0.088, 0.088, 0.20, 18), chrome, s * 0.58, -0.62, 2.36).rotation.x = Math.PI / 2;
    add(new THREE.CylinderGeometry(0.066, 0.066, 0.015, 18), gap, s * 0.58, -0.62, 2.47, group, false).rotation.x = Math.PI / 2;
  }
  add(roundedSlab(1.82, 0.10, 0.28, 0.035), cf, 0, -0.72, 2.32);
  {
    const fins = [];
    for (let i = 0; i < 9; i++) fins.push({ p: [-0.68 + i * 0.17, -0.76, 2.45] });
    inst(new THREE.BoxGeometry(0.020, 0.10, 0.14), dark, fins);
  }
  add(new RoundedBoxGeometry(0.42, 0.11, 0.010, 2, 0.008), satin, 0, 0.02, 2.352, group, false);
  add(curvedPanel(1.40, 0.16, 12, 6, (u, v) => 0.035 * v * Math.sin(Math.PI * u)), cf, 0, 0.275, 2.14);
  add(new THREE.BoxGeometry(0.78, 0.022, 0.018), tailMat, 0, 0.515, 0.78, group, false);

  /* ================================================================
   * 5. 附件：后视镜 / 把手 / 侧裙 / 护板
   * ================================================================ */
  for (const s of [-1, 1]) {
    strut(new THREE.Vector3(s * 1.02, 0.24, -0.50), new THREE.Vector3(s * 1.15, 0.32, -0.54), 0.04, 0.04, dark);
    add(new RoundedBoxGeometry(0.26, 0.12, 0.18, 3, 0.05), paint, s * 1.20, 0.35, -0.54);
    add(new THREE.BoxGeometry(0.010, 0.09, 0.13), chrome, s * 1.335, 0.35, -0.54, group, false);
    add(new THREE.BoxGeometry(0.016, 0.024, 0.10), amberMat, s * 1.21, 0.35, -0.64, group, false);
    add(new RoundedBoxGeometry(0.030, 0.038, 0.20, 2, 0.012), gap, s * 1.075, -0.18, -0.30, group, false);
    add(new THREE.BoxGeometry(0.038, 0.018, 0.17), chrome, s * 1.085, -0.175, -0.30, group, false);
    add(new RoundedBoxGeometry(0.030, 0.038, 0.20, 2, 0.012), gap, s * 1.075, -0.18, 0.72, group, false);
    add(new THREE.BoxGeometry(0.038, 0.018, 0.17), chrome, s * 1.085, -0.175, 0.72, group, false);
    add(roundedSlab(0.09, 0.13, 2.86, 0.035), cf, s * 1.06, -0.62, 0);
    add(new THREE.BoxGeometry(0.016, 0.016, 2.80), chrome, s * 1.11, -0.555, 0, group, false);
    add(new THREE.CylinderGeometry(0.072, 0.072, 0.010, 18), paint, s * 1.09, 0.14, 1.28, group, false).rotation.z = Math.PI / 2;
  }
  add(roundedSlab(2.18, 0.20, 0.20, 0.05), dark, 0, -0.16, -2.34);
  add(roundedSlab(2.18, 0.20, 0.20, 0.05), dark, 0, -0.16, 2.34);
  add(new THREE.BoxGeometry(1.48, 0.035, 0.36), satin, 0, -0.27, -2.38);
  add(new THREE.BoxGeometry(1.48, 0.035, 0.36), satin, 0, -0.27, 2.38);
  add(new RoundedBoxGeometry(1.56, 0.030, 1.30, 2, 0.02), satin, 0, -0.30, -1.20, group, false);
  add(new RoundedBoxGeometry(1.46, 0.030, 0.80, 2, 0.02), satin, 0, -0.30, 1.48, group, false);

  /* ================================================================
   * 6. 内饰（低矮座舱，透过玻璃可见）
   * ================================================================ */
  add(new THREE.BoxGeometry(1.66, 0.025, 2.60), dark, 0, 0.08, 0.10, group, false);
  for (const s of [-1, 1]) {
    for (const z of [-0.40, 0.66]) {
      add(new RoundedBoxGeometry(0.46, 0.09, 0.46, 3, 0.045), leather, s * 0.40, 0.14, z, group, false);
      for (const ss of [-1, 1]) {
        add(new RoundedBoxGeometry(0.06, 0.12, 0.42, 2, 0.03), leather, s * 0.40 + ss * 0.21, 0.19, z, group, false);
      }
      // 靠背/头枕压到车顶内表面(y≈0.50)以下，避免高头枕穿出车顶把包围盒顶到 0.645
      add(new RoundedBoxGeometry(0.44, 0.31, 0.11, 3, 0.045), leather, s * 0.40, 0.30, z + 0.22, group, false).rotation.x = -0.16;
      add(new RoundedBoxGeometry(0.19, 0.11, 0.10, 3, 0.04), leather, s * 0.40, 0.46, z + 0.25, group, false);
      for (const ss of [-1, 1]) {
        add(new THREE.CylinderGeometry(0.010, 0.010, 0.07, 8), chrome, s * 0.40 + ss * 0.06, 0.43, z + 0.25, group, false);
      }
      const stitches = [];
      for (let i = 0; i < 3; i++) stitches.push({ p: [s * 0.40 - 0.11 + i * 0.11, 0.30, z + 0.279] });
      inst(new THREE.BoxGeometry(0.005, 0.32, 0.003), stitch, stitches, group, false);
      for (const ss of [-1, 1]) {
        add(new THREE.BoxGeometry(0.03, 0.03, 0.36), satin, s * 0.40 + ss * 0.16, 0.085, z, group, false);
      }
    }
  }
  {
    add(new THREE.TorusGeometry(0.15, 0.020, 10, 30), leather, -0.40, 0.36, -0.40, group, false).rotation.set(0.36, 0.30, 0);
    add(new THREE.CylinderGeometry(0.048, 0.048, 0.025, 16), dark, -0.40, 0.36, -0.40, group, false).rotation.x = Math.PI / 2 - 0.36;
    for (let i = 0; i < 3; i++) {
      const a = i / 3 * Math.PI * 2;
      const spoke = add(new THREE.BoxGeometry(0.11, 0.016, 0.028), satin, -0.40, 0.36, -0.40, group, false);
      spoke.rotation.set(0.36, 0.30 + a, 0);
      spoke.position.x += Math.sin(0.30 + a) * 0.05;
      spoke.position.z += Math.cos(0.30 + a) * 0.05;
    }
    strut(new THREE.Vector3(-0.40, 0.36, -0.39), new THREE.Vector3(-0.40, 0.24, -0.60), 0.038, 0.038, dark, group, false);
  }
  add(new RoundedBoxGeometry(1.48, 0.13, 0.30, 3, 0.05), dark, 0, 0.24, -0.56, group, false);
  add(new RoundedBoxGeometry(0.40, 0.09, 0.028, 2, 0.012), screenMat, -0.40, 0.32, -0.42, group, false);
  add(new RoundedBoxGeometry(0.30, 0.20, 0.020, 2, 0.012), screenMat, 0.02, 0.34, -0.42, group, false);
  add(new THREE.BoxGeometry(0.32, 0.22, 0.010), gap, 0.02, 0.34, -0.406, group, false);
  add(new RoundedBoxGeometry(0.24, 0.16, 0.78, 2, 0.04), dark, 0, 0.18, -0.06, group, false);
  add(new RoundedBoxGeometry(0.20, 0.04, 0.30, 2, 0.02), leather, 0, 0.27, 0.12, group, false);
  add(new THREE.CylinderGeometry(0.012, 0.015, 0.08, 10), satin, 0, 0.28, -0.28, group, false).rotation.x = -0.18;
  add(new THREE.SphereGeometry(0.027, 12, 10), leather, 0, 0.32, -0.29, group, false);
  for (let i = 0; i < 3; i++) {
    add(new THREE.BoxGeometry(0.065, 0.09, 0.020), satin, -0.60 + i * 0.10, 0.13, -0.62, group, false).rotation.x = -0.3;
  }
  for (const s of [-1, 1]) {
    add(new RoundedBoxGeometry(0.04, 0.28, 2.48, 2, 0.025), leather, s * 0.82, 0.16, 0.06, group, false);
    for (const z of [-0.40, 0.66]) {
      add(new THREE.CylinderGeometry(0.065, 0.065, 0.008, 16), dark, s * 0.795, 0.15, z, group, false).rotation.z = Math.PI / 2;
      add(new THREE.BoxGeometry(0.016, 0.018, 0.14), chrome, s * 0.79, 0.27, z, group, false);
    }
  }
  add(new RoundedBoxGeometry(0.20, 0.05, 0.04, 2, 0.015), dark, 0, 0.56, -0.46, group, false);

  /* ================================================================
   * 7. 底盘 / 悬挂
   * ================================================================ */
  for (const s of [-1, 1]) add(new THREE.BoxGeometry(0.09, 0.09, 4.10), dark, s * 0.56, -0.30, 0, group, false);
  for (const z of [-1.62, 1.62]) {
    add(new THREE.BoxGeometry(1.30, 0.08, 0.09), dark, 0, -0.30, z, group, false);
    add(new THREE.CylinderGeometry(0.024, 0.024, 1.66, 12), satin, 0, -0.37, z + (z < 0 ? 0.12 : -0.12), group, false).rotation.z = Math.PI / 2;
  }
  {
    const bolts = [];
    for (const s of [-1, 1]) {
      for (let i = 0; i < 14; i++) bolts.push({ p: [s * 0.56, -0.35, -1.95 + i * 0.30] });
    }
    inst(new THREE.CylinderGeometry(0.014, 0.014, 0.010, 6), satin, bolts, group, false);
  }

  /* ================================================================
   * 8. 车轮：物理轮位不变，轮眉自然包覆
   * ================================================================ */
  const wheels = [];
  const WW = V.wheelWidth + 0.06;               // 视觉胎宽 0.40，滚动半径仍 0.46
  const tireProfile = [
    [0.285, -WW / 2], [0.360, -WW / 2 - 0.008], [0.420, -WW / 2 + 0.005],
    [0.452, -WW / 2 + 0.055], [V.wheelRadius, -WW / 2 + 0.095],
    [V.wheelRadius, WW / 2 - 0.095], [0.452, WW / 2 - 0.055],
    [0.420, WW / 2 - 0.005], [0.360, WW / 2 + 0.008], [0.285, WW / 2],
  ].map(([r, y]) => new THREE.Vector2(r, y));
  const tireGeo = new THREE.LatheGeometry(tireProfile, 48);
  tireGeo.rotateZ(Math.PI / 2);
  tireGeo.computeVertexNormals();
  const treadGeo = new THREE.BoxGeometry(0.22, 0.048, 0.112);
  const shoulderGeo = new THREE.BoxGeometry(0.085, 0.052, 0.15);
  const discGeo = new THREE.CylinderGeometry(0.245, 0.245, 0.024, 32); discGeo.rotateZ(Math.PI / 2);
  const holeGeo = new THREE.CylinderGeometry(0.013, 0.013, 0.006, 8); holeGeo.rotateZ(Math.PI / 2);
  const lugGeo = new THREE.CylinderGeometry(0.020, 0.022, 0.018, 6); lugGeo.rotateZ(Math.PI / 2);
  const boltHeadGeo = new THREE.BoxGeometry(0.010, 0.010, 0.010);
  const rimLipGeo = new THREE.TorusGeometry(0.300, 0.016, 8, 40); rimLipGeo.rotateY(Math.PI / 2);
  const sideRingGeo = new THREE.TorusGeometry(0.405, 0.011, 6, 44); sideRingGeo.rotateY(Math.PI / 2);
  const spokeGeo = new THREE.BoxGeometry(0.032, 0.225, 0.052);
  const flareGeo = fenderFlare(FLANGE_R, 0.11);

  for (const w of [
    { x: -V.trackHalf, z: -V.wheelbaseHalf, front: true },
    { x:  V.trackHalf, z: -V.wheelbaseHalf, front: true },
    { x: -V.trackHalf, z:  V.wheelbaseHalf, front: false },
    { x:  V.trackHalf, z:  V.wheelbaseHalf, front: false },
  ]) {
    const steerPivot = new THREE.Group();
    steerPivot.position.set(w.x, -V.halfHeight - V.suspension.restLength, w.z);
    group.add(steerPivot);
    const spin = new THREE.Group(); steerPivot.add(spin);

    add(tireGeo, rubber, 0, 0, 0, spin);
    for (const face of [-1, 1]) {
      add(sideRingGeo, rubberSide, face * (WW / 2 + 0.006), 0, 0, spin);
      add(new THREE.TorusGeometry(0.372, 0.005, 5, 40), stitch, face * (WW / 2 + 0.004), 0, 0, spin, false).rotation.y = Math.PI / 2;
    }
    {
      const center = [], shoulder = [], n = 40;
      for (let i = 0; i < n; i++) {
        const a = i / n * Math.PI * 2;
        center.push({ p: [0, Math.cos(a) * (V.wheelRadius - 0.015), Math.sin(a) * (V.wheelRadius - 0.015)], r: [a + (i % 2 ? 0.12 : -0.12), 0, 0] });
      }
      const m = 30;
      for (let i = 0; i < m; i++) {
        const a = i / m * Math.PI * 2;
        for (const face of [-1, 1]) {
          shoulder.push({
            p: [face * (WW / 2 - 0.055), Math.cos(a) * (V.wheelRadius - 0.035), Math.sin(a) * (V.wheelRadius - 0.035)],
            r: [a, 0, face * 0.45],
          });
        }
      }
      inst(treadGeo, rubber, center, spin);
      inst(shoulderGeo, rubber, shoulder, spin);
    }
    add(new THREE.CylinderGeometry(0.292, 0.292, WW + 0.01, 32), gap, 0, 0, 0, spin, false).rotation.z = Math.PI / 2;
    for (const face of [-1, 1]) add(rimLipGeo, chrome, face * (WW / 2 + 0.008), 0, 0, spin);
    add(discGeo, brakeMat, 0, 0, 0, spin);
    {
      const holes = [];
      for (const face of [-1, 1]) {
        for (let ring = 0; ring < 2; ring++) {
          const rad = 0.15 + ring * 0.055, cnt = 12 + ring * 4;
          for (let i = 0; i < cnt; i++) {
            const a = i / cnt * Math.PI * 2 + ring * 0.12;
            holes.push({ p: [face * 0.015, Math.cos(a) * rad, Math.sin(a) * rad] });
          }
        }
      }
      inst(holeGeo, holeMat, holes, spin, false);
    }
    {
      const spokes = [];
      for (let i = 0; i < 10; i++) {
        const a = i / 10 * Math.PI * 2;
        for (const face of [-1, 1]) {
          spokes.push({
            p: [face * (WW / 2 - 0.01), Math.cos(a) * 0.165, Math.sin(a) * 0.165],
            r: [a, 0, face * 0.12],
          });
        }
      }
      inst(spokeGeo, rimMat, spokes, spin);
      add(new THREE.CylinderGeometry(0.076, 0.076, 0.022, 24), chrome, WW / 2 + 0.012, 0, 0, spin, false).rotation.z = Math.PI / 2;
      add(new THREE.CylinderGeometry(0.036, 0.036, 0.024, 20), paintDark, WW / 2 + 0.013, 0, 0, spin, false).rotation.z = Math.PI / 2;
    }
    {
      const lugs = [];
      for (const face of [-1, 1]) {
        for (let i = 0; i < 5; i++) {
          const a = i / 5 * Math.PI * 2;
          lugs.push({ p: [face * (WW / 2 + 0.016), Math.cos(a) * 0.105, Math.sin(a) * 0.105] });
        }
      }
      inst(lugGeo, chrome, lugs, spin);
    }
    add(new THREE.CylinderGeometry(0.008, 0.008, 0.04, 8), dark, WW / 2 + 0.02, 0.20, 0, spin, false).rotation.z = Math.PI / 2;

    // 卡钳与悬挂（随转向但不随滚动）
    const caliperX = -Math.sign(w.x) * 0.15;
    add(new THREE.BoxGeometry(0.07, 0.19, 0.14), caliper, caliperX, 0.08, 0.12, steerPivot);
    add(new THREE.BoxGeometry(0.08, 0.06, 0.15), caliper, caliperX, 0.16, 0.12, steerPivot);
    const sx = -Math.sign(w.x) * 0.14;
    add(new THREE.CylinderGeometry(0.044, 0.044, 0.26, 12), dark, sx, 0.25, 0, steerPivot);
    add(new THREE.CylinderGeometry(0.022, 0.022, 0.24, 10), chrome, sx, 0.46, 0, steerPivot);
    helix(0.068, 0.28, 7, 0.010, satin, steerPivot, sx, 0.26, 0);
    add(new THREE.CylinderGeometry(0.060, 0.060, 0.028, 14), dark, sx, 0.57, 0, steerPivot);
    strut(new THREE.Vector3(0, -0.06, 0.11), new THREE.Vector3(-Math.sign(w.x) * 0.44, -0.10, 0.09), 0.04, 0.04, dark, steerPivot, false);
    strut(new THREE.Vector3(0, -0.06, -0.11), new THREE.Vector3(-Math.sign(w.x) * 0.44, -0.10, -0.09), 0.04, 0.04, dark, steerPivot, false);
    inst(new THREE.CylinderGeometry(0.016, 0.016, 0.028, 8), satin, [
      { p: [0, -0.06, 0.11], r: [Math.PI / 2, 0, 0] },
      { p: [0, -0.06, -0.11], r: [Math.PI / 2, 0, 0] },
    ], steerPivot, false);
    strut(new THREE.Vector3(sx, 0.09, 0), new THREE.Vector3(sx, 0.39, 0), 0.016, 0.016, satin, steerPivot, false);

    // 轮拱内衬 + 挤出成型轮眉：全部与轮拱洞/轮心同心（ARCH_CY），轮眉贴侧围外表面并外鼓。
    // 中间态这里仍在 y=-0.48、x=±0.88，导致轮子「挂在车外」——现按 spec 修正。
    add(
      new THREE.CylinderGeometry(FLANGE_R + 0.02, FLANGE_R + 0.02, WW + 0.30, 20, 1, true, 0, Math.PI),
      dark, w.x, ARCH_CY, w.z,
    ).rotation.set(0, Math.PI / 2, Math.PI / 2);
    // 轮眉：中心与洞同心，外缘略大于洞 R，贴 x=±1.05 侧围表面（半个挤出厚度外露）
    add(flareGeo, paintDark, Math.sign(w.x) * BODY_SIDE_X, ARCH_CY, w.z);
    {
      // 铆钉沿轮眉外唇排列
      const rivets = [];
      for (let i = 0; i <= 8; i++) {
        const a = 0.12 + i / 8 * (Math.PI - 0.24);
        // 洞是上半圆：y=cy+R*sin(a) 恒在轮心以上；z=轮心+R*cos(a) 横向展开
        rivets.push({
          p: [Math.sign(w.x) * (BODY_SIDE_X + 0.11),
            ARCH_CY + Math.sin(a) * (FLANGE_R - 0.02),
            w.z + Math.cos(a) * (FLANGE_R - 0.02)],
        });
      }
      inst(boltHeadGeo, satin, rivets, group, false);
    }

    wheels.push({ steerPivot, spin, front: w.front });
  }

  /* ================================================================
   * 9. 静态件按材质合并（透明/透射材质跳过）
   * ================================================================ */
  {
    const buckets = new Map();
    for (const child of [...group.children]) {
      if (!(child instanceof THREE.Mesh) || child.isInstancedMesh) continue;
      const m = child.material;
      if (!m || m.transparent || m.transmission > 0) continue;
      if (!child.geometry.getAttribute('uv')) continue;
      child.updateMatrix();
      // RoundedBoxGeometry 非索引，必须与索引几何体分开合并
      const key = `${m.uuid}|${child.castShadow ? 1 : 0}|${child.receiveShadow ? 1 : 0}|${child.geometry.index ? 1 : 0}`;
      if (!buckets.has(key)) {
        buckets.set(key, { m, cast: child.castShadow, recv: child.receiveShadow, geos: [], src: [] });
      }
      const b = buckets.get(key);
      b.geos.push(child.geometry.clone().applyMatrix4(child.matrix));
      b.src.push(child);
    }
    for (const b of buckets.values()) {
      if (b.geos.length < 2) { b.geos.forEach(g => g.dispose()); continue; }
      const merged = mergeGeometries(b.geos, false);
      b.geos.forEach(g => g.dispose());
      if (!merged) continue;
      const mesh = new THREE.Mesh(merged, b.m);
      mesh.castShadow = b.cast; mesh.receiveShadow = b.recv;
      group.add(mesh);
      for (const src of b.src) { group.remove(src); src.geometry.dispose(); }
    }
  }

  scene.add(group);

  const api = {
    group, wheels, headMat, tailMat,
    sync(vehicle) {
      const p = vehicle.position, q = vehicle.quaternion;
      group.position.copy(p); group.quaternion.copy(q);
      vehicle.wheels.forEach((w, i) => {
        const vis = wheels[i];
        vis.steerPivot.position.y = -V.halfHeight - w.suspLen;
        vis.steerPivot.rotation.y = w.steer;
        vis.spin.rotation.x = w.spinAngle;
      });
      const braking = vehicle.grounded && vehicle._lastControls?.brake > 0.1;
      tailMat.emissiveIntensity = braking ? 3.2 : 0.6;
      headMat.emissiveIntensity = 1.4;
    },
    dispose() {
      scene.remove(group);
      group.traverse(o => { if (o.geometry) o.geometry.dispose(); });
      if (paint.map) paint.map.dispose();
      flake.dispose(); flakeCC.dispose(); detail.dispose(); carbon.dispose();
    },
  };

  // 默认赛道红涂装；main.js 可调用 applyLivery(car, id) 切换
  applyLivery(api, 'track-red');

  return api;
}
