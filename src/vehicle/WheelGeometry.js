/**
 * WheelGeometry.js — 程序化高性能赛车车轮（纯代码，无外部美术资源）
 * ------------------------------------------------------------------
 * 坐标约定（与 CarModel.js / 物理层保持一致）：
 *   • 车轮轴 = 世界 X 轴；车轮半径在 Y-Z 平面内展开。
 *   • 车头指向 -Z，+Z 为车尾。
 *   • group 原点 = 轮心；steerPivot 绕 Y 转向；spinGroup 绕 X 滚动。
 *   • brakeCaliper 挂在 steerPivot 上（不随轮转），符合真实转向节结构。
 *
 * 层级：
 *   group
 *     ├─ steerPivot (rotation.y = steer)
 *     │    ├─ spinGroup (rotation.x = spinAngle) → 轮胎 / 轮毂 / 刹车盘
 *     │    ├─ brakeCaliper (红色多活塞卡钳，固定)
 *     │    └─ knuckle (转向节 / 减震筒 stub)
 *     ├─ archLiner   (轮拱内衬，随车体不转向)
 *     └─ fenderFlare (宽体轮眉，随车体不转向)
 *
 * 导出：
 *   createWheel(opts)  -> { group, steerPivot, spinGroup, brakeCaliper, ... }
 *   createWheelSet()   -> [FL, FR, RL, RR]
 *
 * SOTA 要点（详见交付说明）：可变节距胎纹 / 浮雕胎壁字法线 / 各向异性车削轮毂 /
 * 真打孔刹车盘 + 热辉光 / InstancedMesh 胎块与辐条 / 四轮共享几何与材质 /
 * 接地印变形（onBeforeCompile + 有限差分法线）/ 逐轮 Ackermann + caster 外倾。
 *
 * 新增接口（SOTA 接地印 + 转向）：
 *   setWheelContact(wheel, contactPointLocal, load, slip)   // 主循环每帧调用
 *   setWheelContactWorld(wheel, worldPoint, load, slip)     // 便捷重载
 *   setWheelSteer(wheel, steer, casterRad)                  // 逐轮转向 + 外倾
 */

import * as THREE from 'three';
import { RoundedBoxGeometry } from 'three/addons/geometries/RoundedBoxGeometry.js';
import { VEHICLE } from '../core/Config.js';

const V = VEHICLE;

/** 视觉胎宽略大于物理宽度（滚动半径严格 = V.wheelRadius，避免悬空/陷地）。 */
const HW = (V.wheelWidth + 0.08) / 2;      // 0.21 m 半胎宽
const R = V.wheelRadius;                   // 0.46 m 滚动半径

/* ================================================================== *
 * 0. 程序化 Canvas 纹理
 * ================================================================== */

function makeCanvas(w, h) {
  const c = document.createElement('canvas');
  c.width = w;
  c.height = h;
  return c;
}

/** 橡胶微颗粒法线贴图：让胎面/胎壁在近景有细密磨砂质感。 */
function makeRubberNormal(size = 128) {
  const c = makeCanvas(size, size);
  const ctx = c.getContext('2d');
  const img = ctx.createImageData(size, size);
  for (let i = 0; i < size * size; i++) {
    const nx = (Math.random() - 0.5) * 0.5;
    const ny = (Math.random() - 0.5) * 0.5;
    const nz = Math.sqrt(Math.max(0.2, 1 - nx * nx - ny * ny));
    img.data[i * 4 + 0] = (nx * 0.5 + 0.5) * 255;
    img.data[i * 4 + 1] = (ny * 0.5 + 0.5) * 255;
    img.data[i * 4 + 2] = nz * 255;
    img.data[i * 4 + 3] = 255;
  }
  ctx.putImageData(img, 0, 0);
  const t = new THREE.CanvasTexture(c);
  t.wrapS = t.wrapT = THREE.RepeatWrapping;
  t.repeat.set(28, 10);
  t.anisotropy = 8;
  return t;
}

/** 胎壁规格文字：横向 u = 圆周角，纵向 v = 半径。文字沿周向排布。 */
function makeSidewallTexture() {
  const W = 2048, H = 256;
  const c = makeCanvas(W, H);
  const ctx = c.getContext('2d');
  ctx.clearRect(0, 0, W, H);

  ctx.textAlign = 'center';
  ctx.textBaseline = 'middle';

  // 主规格：沿圆周重复 3 次，保证任意视角都可读
  ctx.font = '700 72px Arial, sans-serif';
  ctx.fillStyle = 'rgba(196,199,204,0.92)';
  for (let i = 0; i < 3; i++) {
    ctx.fillText('AUDI  245/40 R19', W * (i + 0.5) / 3, H * 0.42);
  }
  // 次要标记：载重 / 速度级别 / 无内胎
  ctx.font = '600 30px Arial, sans-serif';
  ctx.fillStyle = 'rgba(150,154,160,0.78)';
  for (let i = 0; i < 3; i++) {
    ctx.fillText('98Y  TUBELESS  M+S', W * (i + 0.5) / 3, H * 0.78);
  }
  // 外侧一圈细线（胎壁装饰环）
  ctx.strokeStyle = 'rgba(190,193,198,0.30)';
  ctx.lineWidth = 3;
  ctx.beginPath();
  ctx.moveTo(0, H * 0.06); ctx.lineTo(W, H * 0.06);
  ctx.moveTo(0, H * 0.94); ctx.lineTo(W, H * 0.94);
  ctx.stroke();

  const t = new THREE.CanvasTexture(c);
  t.wrapS = THREE.RepeatWrapping;
  t.anisotropy = 8;
  // SOTA：胎壁字不是贴花，而是浮雕 —— 由 alpha 通道 Sobel 生成法线贴图，
  // 让高光扫过时字形呈现橡胶凸字的立体感（参考 M's Tire Shader / Tirefier 的 lettering normal）。
  const n = makeEmbossNormal(c, 2.2);
  return { map: t, normalMap: n };
}

/** 由 Canvas 的 alpha 通道经 Sobel 求导，生成凸字法线贴图（切线空间，OpenGL 绿通道）。 */
function makeEmbossNormal(source, strength = 2.0) {
  const w = source.width, h = source.height;
  const src = source.getContext('2d').getImageData(0, 0, w, h).data;
  const out = makeCanvas(w, h);
  const octx = out.getContext('2d');
  const img = octx.createImageData(w, h);
  const H = (x, y) => {
    const xx = (x + w) % w;
    const yy = Math.max(0, Math.min(h - 1, y));
    return src[(yy * w + xx) * 4 + 3] / 255;
  };
  for (let y = 0; y < h; y++) {
    for (let x = 0; x < w; x++) {
      const gx = (H(x - 1, y - 1) + 2 * H(x - 1, y) + H(x - 1, y + 1))
               - (H(x + 1, y - 1) + 2 * H(x + 1, y) + H(x + 1, y + 1));
      const gy = (H(x - 1, y - 1) + 2 * H(x, y - 1) + H(x + 1, y - 1))
               - (H(x - 1, y + 1) + 2 * H(x, y + 1) + H(x + 1, y + 1));
      let nx = gx * strength, ny = gy * strength, nz = 1;
      const len = Math.hypot(nx, ny, nz) || 1;
      nx /= len; ny /= len; nz /= len;
      const i = (y * w + x) * 4;
      img.data[i] = (nx * 0.5 + 0.5) * 255;
      img.data[i + 1] = (ny * 0.5 + 0.5) * 255;
      img.data[i + 2] = nz * 255;
      img.data[i + 3] = 255;
    }
  }
  octx.putImageData(img, 0, 0);
  const t = new THREE.CanvasTexture(out);
  t.wrapS = THREE.RepeatWrapping;
  t.anisotropy = 8;
  return t;
}

/** 中心盖四环徽标（奥迪风格）：银色四环交叠。 */
function makeCenterLogoTexture() {
  const S = 256;
  const c = makeCanvas(S, S);
  const ctx = c.getContext('2d');
  ctx.fillStyle = '#0e1115';
  ctx.fillRect(0, 0, S, S);
  ctx.strokeStyle = '#e6ebf2';
  ctx.lineWidth = 9;
  for (let i = 0; i < 4; i++) {
    ctx.beginPath();
    ctx.arc(60 + i * 45, S / 2, 54, 0, Math.PI * 2);
    ctx.stroke();
  }
  const t = new THREE.CanvasTexture(c);
  t.anisotropy = 8;
  return t;
}

/** 卡钳品牌字样。 */
function makeCaliperTexture() {
  const c = makeCanvas(256, 72);
  const ctx = c.getContext('2d');
  ctx.clearRect(0, 0, 256, 72);
  ctx.font = 'italic 700 46px Arial, sans-serif';
  ctx.textAlign = 'center';
  ctx.textBaseline = 'middle';
  ctx.fillStyle = 'rgba(245,245,248,0.95)';
  ctx.fillText('AUDI', 128, 38);
  const t = new THREE.CanvasTexture(c);
  t.anisotropy = 8;
  return t;
}

/* ================================================================== *
 * 1. 几何工具
 * ================================================================== */

/**
 * 轮胎截面（轴向 x, 半径 r）：胎圈 → 鼓起胎壁 → 圆角胎肩 → 略拱胎冠。
 * 胎冠基准半径 0.446，胎块再叠加 0.014 达到物理滚动半径 0.46。
 */
const TIRE_PROFILE = [
  [0.272, -0.198], [0.292, -0.212], [0.330, -0.220],
  [0.380, -0.220], [0.416, -0.212], [0.440, -0.188],
  [0.446, -0.150], [0.446, -0.100], [0.446, 0.000],
  [0.446, 0.100], [0.446, 0.150], [0.440, 0.188],
  [0.416, 0.212], [0.380, 0.220], [0.330, 0.220],
  [0.292, 0.212], [0.272, 0.198],
];

function makeTireGeometry() {
  const pts = TIRE_PROFILE.map(([r, x]) => new THREE.Vector2(r, x));
  // SOTA：接地斑需足够周向细分（≥96 段）才不会出现多边形折角（uTire/Chaos Flesh 共识）
  const g = new THREE.LatheGeometry(pts, 96);
  // Lathe 绕 Y 旋转；rotateZ(-π/2) 把旋转轴 Y 映射到 +X（车轮轴向）
  g.rotateZ(-Math.PI / 2);
  g.computeVertexNormals();
  return g;
}

/**
 * 胎壁文字贴片：沿轮胎真实胎壁轮廓贴合，极坐标 UV。
 * flipU 修正左右两侧观察方向，保证两侧文字都正向可读。
 */
function makeSidewallLabelGeometry(profile, flipU, segments = 96) {
  const pos = [], uv = [], idx = [];
  for (let i = 0; i <= segments; i++) {
    const a = i / segments * Math.PI * 2;
    const ca = Math.cos(a), sa = Math.sin(a);
    const u = flipU ? 1 - i / segments : i / segments;
    for (let j = 0; j < profile.length; j++) {
      const [r, x] = profile[j];
      pos.push(x, ca * r, sa * r);
      uv.push(u, j / (profile.length - 1));
    }
  }
  const cols = profile.length;
  for (let i = 0; i < segments; i++) {
    for (let j = 0; j < cols - 1; j++) {
      const a = i * cols + j;
      const b = a + cols;
      idx.push(a, b, a + 1, b, b + 1, a + 1);
    }
  }
  const g = new THREE.BufferGeometry();
  g.setAttribute('position', new THREE.Float32BufferAttribute(pos, 3));
  g.setAttribute('uv', new THREE.Float32BufferAttribute(uv, 2));
  g.setIndex(idx);
  g.computeVertexNormals();
  return g;
}

/** 奥迪风格双五辐：Shape 在 (切向, 径向) 平面，挤出后旋转到 Y-Z 平面，轴向为 X。 */
function makeSpokeGeometry() {
  const s = new THREE.Shape();
  s.moveTo(-0.015, 0.080);
  s.lineTo(-0.026, 0.248);
  s.lineTo(-0.017, 0.288);
  s.lineTo(0.017, 0.288);
  s.lineTo(0.026, 0.248);
  s.lineTo(0.015, 0.080);
  s.closePath();
  const g = new THREE.ExtrudeGeometry(s, {
    depth: 0.022, bevelEnabled: true,
    bevelThickness: 0.005, bevelSize: 0.005, bevelSegments: 2,
    curveSegments: 2,
  });
  g.translate(0, 0, -0.011);
  g.rotateY(Math.PI / 2);   // shapeY(径向)→+Y, 挤出Z→+X
  return g;
}

/** 打孔通风刹车盘：真实贯穿孔（ExtrudeGeometry holes），双环交错分布。 */
function makeBrakeDiscGeometry() {
  const shape = new THREE.Shape();
  shape.absarc(0, 0, 0.245, 0, Math.PI * 2, false);
  for (const [rad, count, phase] of [[0.128, 16, 0], [0.192, 22, 0.11]]) {
    for (let i = 0; i < count; i++) {
      const a = i / count * Math.PI * 2 + phase;
      const h = new THREE.Path();
      h.absarc(Math.cos(a) * rad, Math.sin(a) * rad, 0.0075, 0, Math.PI * 2, true);
      shape.holes.push(h);
    }
  }
  const g = new THREE.ExtrudeGeometry(shape, {
    depth: 0.020, bevelEnabled: false, curveSegments: 8, steps: 1,
  });
  g.translate(0, 0, -0.010);
  g.rotateY(Math.PI / 2);   // 盘面法线 → ±X
  return g;
}

/* ================================================================== *
 * 2. 共享资源（四个轮子复用，降低显存与构建开销）
 * ================================================================== */

let ASSETS = null;

function getAssets() {
  if (ASSETS) return ASSETS;

  const rubberNormal = makeRubberNormal();
  const sidewallTex = makeSidewallTexture();   // { map, normalMap }
  const logoTex = makeCenterLogoTexture();
  const caliperTex = makeCaliperTexture();

  const rubber = new THREE.MeshPhysicalMaterial({
    color: 0x181a1d, metalness: 0.0, roughness: 0.94,
    normalMap: rubberNormal, normalScale: new THREE.Vector2(0.10, 0.10),
    clearcoat: 0.08, clearcoatRoughness: 0.9,
  });
  const rubberSide = new THREE.MeshPhysicalMaterial({
    color: 0x202225, metalness: 0.0, roughness: 0.88,
    normalMap: rubberNormal, normalScale: new THREE.Vector2(0.06, 0.06),
  });
  const sidewallInk = new THREE.MeshStandardMaterial({
    map: sidewallTex.map, normalMap: sidewallTex.normalMap,
    normalScale: new THREE.Vector2(0.7, 0.7),
    transparent: true, alphaTest: 0.08,
    depthWrite: false, side: THREE.DoubleSide,
    roughness: 0.9, metalness: 0.0,
  });

  const chrome = new THREE.MeshPhysicalMaterial({
    color: 0xd8e0ea, metalness: 1.0, roughness: 0.12,
    clearcoat: 1.0, clearcoatRoughness: 0.08, envMapIntensity: 1.0,
  });
  const rimMat = new THREE.MeshPhysicalMaterial({
    color: 0xaeb8c4, metalness: 0.92, roughness: 0.26,
    clearcoat: 0.9, clearcoatRoughness: 0.14, envMapIntensity: 0.95,
    // SOTA：车削/拉丝铝的各向异性高光，是 GT7「轮毂更金属、更接近真车」的关键
    anisotropy: 0.55, anisotropyRotation: Math.PI / 2,
  });
  const rimDark = new THREE.MeshStandardMaterial({
    color: 0x22262b, metalness: 0.8, roughness: 0.5, side: THREE.DoubleSide,
  });
  const brakeMat = new THREE.MeshStandardMaterial({
    color: 0x70747a, metalness: 0.88, roughness: 0.44, side: THREE.DoubleSide,
  });
  const brakeHat = new THREE.MeshStandardMaterial({
    color: 0x35393f, metalness: 0.8, roughness: 0.5,
  });
  const caliperMat = new THREE.MeshPhysicalMaterial({
    color: 0xc0141c, metalness: 0.55, roughness: 0.32,
    clearcoat: 0.85, clearcoatRoughness: 0.14,
  });
  const caliperDark = new THREE.MeshStandardMaterial({
    color: 0x2a0d0f, metalness: 0.5, roughness: 0.5,
  });
  const caliperInk = new THREE.MeshBasicMaterial({
    map: caliperTex, transparent: true, side: THREE.DoubleSide, depthWrite: false,
  });
  const logoMat = new THREE.MeshBasicMaterial({ map: logoTex, side: THREE.DoubleSide });
  const dark = new THREE.MeshStandardMaterial({ color: 0x12161a, metalness: 0.3, roughness: 0.72 });

  const geo = {
    tire: makeTireGeometry(),
    sidewallMinus: makeSidewallLabelGeometry(
      [[0.292, -0.212], [0.330, -0.220], [0.380, -0.220], [0.416, -0.212], [0.440, -0.188]], false),
    sidewallPlus: makeSidewallLabelGeometry(
      [[0.292, 0.212], [0.330, 0.220], [0.380, 0.220], [0.416, 0.212], [0.440, 0.188]], true),
    tread: new THREE.BoxGeometry(0.044, 0.016, 0.040),       // 轴向 / 径向 / 切向
    shoulder: new THREE.BoxGeometry(0.032, 0.019, 0.052),
    spoke: makeSpokeGeometry(),
    disc: makeBrakeDiscGeometry(),
    barrel: new THREE.CylinderGeometry(0.300, 0.300, 0.40, 40, 1, true),
    lip: new THREE.TorusGeometry(0.298, 0.016, 8, 48),
    cap: new THREE.CylinderGeometry(0.086, 0.086, 0.020, 32),
    logo: new THREE.CircleGeometry(0.076, 40),
    lug: new THREE.CylinderGeometry(0.018, 0.020, 0.018, 8),
    valve: new THREE.CylinderGeometry(0.008, 0.008, 0.048, 8),
    hat: new THREE.CylinderGeometry(0.082, 0.082, 0.055, 24),
    piston: new THREE.CylinderGeometry(0.017, 0.017, 0.022, 12),
    caliperBody: new RoundedBoxGeometry(0.108, 0.108, 0.156, 2, 0.018),
    caliperBridge: new RoundedBoxGeometry(0.088, 0.050, 0.132, 2, 0.012),
    caliperPlate: new THREE.PlaneGeometry(0.096, 0.027),
    archLiner: new THREE.CylinderGeometry(R + 0.135, R + 0.135, V.wheelWidth + 0.24, 28, 1, true, 0, Math.PI),
    fenderFlare: new THREE.CylinderGeometry(R + 0.150, R + 0.150, 0.30, 28, 1, true, 0, Math.PI),
  };

  // 轴向化圆柱 / 圆环
  geo.barrel.rotateZ(Math.PI / 2);
  geo.cap.rotateZ(Math.PI / 2);
  geo.lug.rotateZ(Math.PI / 2);
  geo.valve.rotateZ(Math.PI / 2);
  geo.hat.rotateZ(Math.PI / 2);
  geo.piston.rotateZ(Math.PI / 2);
  geo.lip.rotateY(Math.PI / 2);
  // 轮拱半筒：原半圆在 +X 半侧，rotateZ(π/2) 后落在 Y≥0 的上半圆，开口朝下
  geo.archLiner.rotateZ(Math.PI / 2);
  geo.fenderFlare.rotateZ(Math.PI / 2);

  ASSETS = { geo, rubber, rubberSide, sidewallInk, chrome, rimMat, rimDark,
    brakeMat, brakeHat, caliperMat, caliperDark, caliperInk, logoMat, dark };
  return ASSETS;
}

/* ================================================================== *
 * 3. 实例化工具
 * ================================================================== */

/** 把一组 {p,r,s} 变换写成 InstancedMesh。 */
function instanced(geo, mat, transforms, parent, name) {
  const mesh = new THREE.InstancedMesh(geo, mat, transforms.length);
  const dummy = new THREE.Object3D();
  for (let i = 0; i < transforms.length; i++) {
    const t = transforms[i];
    dummy.position.set(t.p[0], t.p[1], t.p[2]);
    dummy.rotation.set(t.r ? t.r[0] : 0, t.r ? t.r[1] : 0, t.r ? t.r[2] : 0, 'XYZ');
    if (t.s) dummy.scale.set(t.s[0], t.s[1], t.s[2]);
    else dummy.scale.set(1, 1, 1);
    dummy.updateMatrix();
    mesh.setMatrixAt(i, dummy.matrix);
  }
  mesh.instanceMatrix.needsUpdate = true;
  mesh.frustumCulled = false;   // 轮子在相机近处，避免包围盒误剔除
  // 保存基准矩阵：接地印变形时按块中心重算平移（胎块是刚体，不旋转/缩放）
  mesh.userData.baseMatrices = Float32Array.from(mesh.instanceMatrix.array);
  if (name) mesh.name = name;
  parent.add(mesh);
  return mesh;
}

/* ================================================================== *
 * 3b. 接地印变形（contact patch deformation）— SOTA 核心
 * ------------------------------------------------------------------
 * 参考（已实查）：
 *  • uTire V2：raycast→压缩深度→MaterialPropertyBlock→顶点着色器径向位移，
 *    "everything is calculated in the vertex program"。
 *    https://www.gameassetdeals.com/asset/201720/utire-dynamic-tire-deformation-v2
 *  • Epic《Electric Dreams》：Chaos Flesh 代理→形变贴图→Nanite WPO。
 *    http://soft.shenyecg.com/Article/753735
 *  • LibreCorsa（MIT, Three.js）：GPU 接地印压扁 + 胎侧鼓起，随载荷/侧滑驱动。
 *    https://github.com/librecorsa/librecorsa
 *  • three.js 顶点位移 + 有限差分法线：
 *    https://github.com/mrdoob/three.js/issues/11475
 *
 * 关键：位移在【轮胎局部空间】计算。spinGroup 会滚动，故每帧由主循环把世界
 * 接地点反变换到 spinGroup 局部（uContact），扁斑始终朝地面、不随轮转。
 * 胎体用 onBeforeCompile 注入 deform()+有限差分法线；胎块 InstancedMesh 因
 * instanceMatrix 在 project_vertex 内应用，改用 CPU 按块中心同步平移（刚体，
 * 法线不变），既避免改写 project_vertex 又保证胎块不悬空。
 * ================================================================== */

/** 每轮独立的变形 uniform（避免共享材质导致四轮扁斑同步）。 */
function makeContactUniforms() {
  return {
    uContact: { value: new THREE.Vector3(0, -R, 0) },  // 胎局部空间接地点
    uLoad:    { value: 0 },                              // 0..1 归一化垂向载荷
    uSlip:    { value: 0 },                              // -1..1 侧滑
  };
}

/** 与 deformJS 完全对应的 GLSL：径向压扁 + 胎侧鼓起 + 侧滑剪切。 */
const DEFORM_GLSL = /* glsl */`
uniform vec3  uContact;
uniform float uLoad;
uniform float uSlip;

vec3 wheelDeform(vec3 p) {
  if (uLoad <= 0.0 && abs(uSlip) <= 0.0001) return p;
  vec3 radial = vec3(0.0, p.y, p.z);
  float rr = length(radial);
  vec3 rd = radial / max(rr, 1e-4);                       // 径向单位向量（YZ 平面）
  vec3 cd = normalize(vec3(0.0, uContact.y, uContact.z) + vec3(0.0, 1e-5, 0.0));
  float ang = max(dot(rd, cd), 0.0);                      // 与接地方向的夹角余弦
  float patch = pow(ang, 8.0);                            // 接地斑角向衰减
  float crown = 1.0 - smoothstep(0.10, 0.22, abs(p.x));   // 仅胎冠压扁
  float side  = smoothstep(0.10, 0.22, abs(p.x));         // 胎侧鼓起
  vec3 q = p;
  q -= rd * (uLoad * patch * crown * 0.045);              // 径向压扁 ≈4.5cm 满载
  q.x += sign(p.x) * uLoad * patch * side * 0.018;        // 胎侧外鼓 ≈1.8cm
  q.x += uSlip * patch * crown * 0.020;                   // 侧滑横向剪切
  return q;
}
`;

/** 有限差分重算法线的 GLSL 片段（替换 beginnormal_vertex 之后）。 */
const DEFORM_NORMAL_GLSL = /* glsl */`
{
  vec3 n0 = normalize(objectNormal);
  vec3 axis = abs(n0.y) < 0.99 ? vec3(0.0, 1.0, 0.0) : vec3(1.0, 0.0, 0.0);
  vec3 t1 = normalize(cross(n0, axis));
  vec3 t2 = normalize(cross(n0, t1));
  float eps = 1e-3;
  vec3 q0 = wheelDeform(position);
  vec3 q1 = wheelDeform(position + t1 * eps);
  vec3 q2 = wheelDeform(position + t2 * eps);
  vec3 nn = cross(q1 - q0, q2 - q0);
  if (dot(nn, n0) < 0.0) nn = -nn;
  objectNormal = normalize(nn);
}
`;

/** 给材质注入接地印变形；返回克隆后的材质（每轮独立 uniform）。 */
function injectContactDeform(baseMaterial, U) {
  const mat = baseMaterial.clone();
  mat.onBeforeCompile = (shader) => {
    shader.uniforms.uContact = U.uContact;
    shader.uniforms.uLoad = U.uLoad;
    shader.uniforms.uSlip = U.uSlip;
    shader.vertexShader = DEFORM_GLSL + shader.vertexShader;
    shader.vertexShader = shader.vertexShader.replace(
      '#include <begin_vertex>',
      '#include <begin_vertex>\n  transformed = wheelDeform( transformed );',
    );
    shader.vertexShader = shader.vertexShader.replace(
      '#include <beginnormal_vertex>',
      '#include <beginnormal_vertex>\n' + DEFORM_NORMAL_GLSL,
    );
  };
  // 所有变形材质共用同一编译程序，uniform 值仍逐材质独立上传
  mat.customProgramCacheKey = () => 'wheelContactDeform_v1';
  return mat;
}

/** wheelDeform 的 JS 版本（胎块 CPU 同步用），与 GLSL 数值一致。 */
function deformJS(px, py, pz, contact, load, slip) {
  if (load <= 0 && Math.abs(slip) <= 0.0001) return [px, py, pz];
  const rr = Math.hypot(py, pz);
  const rdy = rr > 1e-4 ? py / rr : 0;
  const rdz = rr > 1e-4 ? pz / rr : 0;
  // 与 GLSL normalize(vec3(0,uContact.y,uContact.z)+vec3(0,1e-5,0)) 完全一致
  let cy = contact.y + 1e-5, cz = contact.z;
  const cl = Math.hypot(cy, cz) || 1;
  cy /= cl; cz /= cl;
  const ang = Math.max(0, rdy * cy + rdz * cz);
  const patch = Math.pow(ang, 8);
  const ax = Math.abs(px);
  const t = Math.max(0, Math.min(1, (ax - 0.10) / 0.12));
  const smooth = t * t * (3 - 2 * t);
  const crown = 1 - smooth;
  const side = smooth;
  const squash = load * patch * crown * 0.045;
  return [
    px + Math.sign(px) * load * patch * side * 0.018 + slip * patch * crown * 0.020,
    py - rdy * squash,
    pz - rdz * squash,
  ];
}

/** 按块中心重算胎块平移（刚体：旋转/缩放保持不变）。 */
function syncInstancedDeform(meshes, contact, load, slip) {
  for (const mesh of meshes) {
    const base = mesh.userData.baseMatrices;
    const arr = mesh.instanceMatrix.array;
    if (!base) continue;
    for (let i = 0; i < mesh.count; i++) {
      const o = i * 16;
      const q = deformJS(base[o + 12], base[o + 13], base[o + 14], contact, load, slip);
      arr[o + 12] = q[0]; arr[o + 13] = q[1]; arr[o + 14] = q[2];
    }
    mesh.instanceMatrix.needsUpdate = true;
  }
}

/** 默认主销后倾（caster）——用于转向外倾增益；0 表示关闭。 */
const DEFAULT_CASTER_RAD = 7 * Math.PI / 180;

/**
 * 每帧更新单轮接地印（主循环调用）。
 * @param wheel        createWheel() 返回的轮对象
 * @param contactPointLocal 接地点，【轮胎/spinGroup 局部空间】坐标（Vector3）
 * @param load         垂向载荷（N）或已归一化的 0..1；>1 时按 12000N 归一化
 * @param slip         侧滑量 -1..1
 */
export function setWheelContact(wheel, contactPointLocal, load = 0, slip = 0) {
  const U = wheel && wheel._contactU;
  if (!U) return;
  U.uContact.value.copy(contactPointLocal);
  const L = load > 1 ? load / 12000 : load;
  U.uLoad.value = Math.max(0, Math.min(1, L));
  U.uSlip.value = Math.max(-1, Math.min(1, slip));
  syncInstancedDeform(wheel._deformBlocks, U.uContact.value, U.uLoad.value, U.uSlip.value);
  // 转向外倾增益随每帧同步，主循环即使直接写 steerPivot.rotation.y 也生效
  applySteerCamber(wheel);
}

/** 便捷重载：直接传世界坐标接地点，内部反变换到轮胎局部空间。 */
export function setWheelContactWorld(wheel, worldPoint, load = 0, slip = 0) {
  wheel.spinGroup.updateWorldMatrix(true, false);
  const local = wheel.spinGroup.worldToLocal(worldPoint.clone());
  setWheelContact(wheel, local, load, slip);
}

/** caster 外倾增益：rotation.z = -δ·sin(caster)（纯渲染层，不改物理）。 */
function applySteerCamber(wheel) {
  const caster = wheel.casterRad || 0;
  if (caster === 0) return;
  const steer = wheel.steerPivot.rotation.y;
  wheel.steerPivot.rotation.z = -steer * Math.sin(caster) * (wheel.camberSideFactor ?? 1);
}

/**
 * 逐轮转向（Ackermann 由物理层给出内外轮不同 steer 后逐轮调用）。
 * 每轮 steerPivot 本就独立，此函数同时叠加 caster 外倾增益。
 */
export function setWheelSteer(wheel, steer, casterRad = DEFAULT_CASTER_RAD) {
  wheel.casterRad = casterRad;
  wheel.steerPivot.rotation.y = steer;
  applySteerCamber(wheel);
}

/**
 * 生成胎面胎块变换：5 条纵向肋 + 方向性 V 纹 + 胎肩人字块。
 * SOTA：可变节距（variable pitch sequencing）——真实轮胎刻意用不等长的节距
 * 打散谐波，避免均匀阵列的音调共振与"马车车轮"式重复（Tirefier / Tire Generator
 * 均把 variable pitch 列为核心特性）。这里用固定种子的伪随机序列生成 3 种
 * 节距并按 2:1:1 配比排布，保证四轮一致且首尾无缝闭合。
 */
function treadTransforms() {
  const center = [], shoulder = [];
  const ribs = [-0.110, -0.055, 0, 0.055, 0.110];

  // 固定种子 LCG，保证可复现、四轮一致
  let seed = 0x5eed1234;
  const rnd = () => { seed = (seed * 1664525 + 1013904223) >>> 0; return seed / 4294967296; };

  // 3 档节距（短/中/长）打散排列；归一化后累加成周向角度，天然闭合 2π
  const N = 58;
  const kinds = [];
  for (let i = 0; i < N; i++) kinds.push(i % 4 === 0 ? 0 : (i % 4 === 1 ? 1 : 2));
  // Fisher–Yates 洗牌（确定性）打散顺序，避免 2:1:1 的机械重复
  for (let i = kinds.length - 1; i > 0; i--) {
    const j = Math.floor(rnd() * (i + 1));
    [kinds[i], kinds[j]] = [kinds[j], kinds[i]];
  }
  const pitchLen = [0.78, 1.00, 1.22];
  const weights = kinds.map(k => pitchLen[k] * (0.94 + rnd() * 0.12));
  const wsum = weights.reduce((a, b) => a + b, 0);

  let acc = 0;
  for (let i = 0; i < N; i++) {
    const a = acc / wsum * Math.PI * 2;
    const step = weights[i] / wsum * Math.PI * 2;
    acc += weights[i];
    for (let k = 0; k < ribs.length; k++) {
      const shear = (k % 2 ? 1 : -1) * 0.22;      // 方向性 V 型花纹
      const half = step * 0.5;                     // 相邻肋周向错开半个节距（step 已是弧度）
      const aj = a + (k % 2 ? half : 0);
      center.push({
        p: [ribs[k], Math.cos(aj) * 0.452, Math.sin(aj) * 0.452],
        r: [aj, shear, 0],
      });
    }
    // 胎肩大块：更粗壮、剪切角更大
    for (const face of [-1, 1]) {
      const as = a + (face > 0 ? step * 0.25 : 0);
      shoulder.push({
        p: [face * 0.160, Math.cos(as) * 0.4505, Math.sin(as) * 0.4505],
        r: [as, face * 0.42, 0],
      });
    }
  }
  return { center, shoulder };
}

/** 生成十辐条（5 组双辐）变换：两面各 10 根。 */
function spokeTransforms(side) {
  const out = [];
  for (const face of [-1, 1]) {
    for (let p = 0; p < 5; p++) {
      const base = p * Math.PI * 2 / 5;
      for (const off of [-0.155, 0.155]) {
        out.push({
          p: [face * (HW - 0.024), 0, 0],
          r: [base + off, 0, 0],
        });
      }
    }
  }
  return out;
}

/* ================================================================== *
 * 4. 车轮装配
 * ================================================================== */

let TREAD_CACHE = null;

/**
 * 创建一个完整车轮。
 * @param {object} opts
 *   side      {+1|-1} 轮子在车体左右（+1 右 / -1 左），决定卡钳在内侧方向。
 *   name      {string} group 名称。
 *   front     {boolean} 是否前轮（供外部判断转向用）。
 *   position  {[x,y,z]} group 世界位置，默认轮心。
 *   bodyColor {number} 宽体轮眉车漆色。
 * @returns {{group, steerPivot, spinGroup, brakeCaliper}} 另含 spin 别名（= spinGroup）、front、side 等字段
 */
export function createWheel(opts = {}) {
  const A = getAssets();
  const g = A.geo;
  const side = opts.side ?? 1;

  // 每轮独立接地印 uniform（共享材质会导致四轮扁斑同步，故对变形材质做 clone）
  const contactU = makeContactUniforms();
  const deformBlocks = [];

  const group = new THREE.Group();
  group.name = opts.name || 'wheel';

  const steerPivot = new THREE.Group();
  steerPivot.name = 'steerPivot';
  group.add(steerPivot);

  const spinGroup = new THREE.Group();
  spinGroup.name = 'spinGroup';
  steerPivot.add(spinGroup);

  /* ---------- 旋转部分：轮胎 ---------- */
  // 胎体与胎壁贴片使用注入了接地印变形的独立材质（有限差分法线）
  const deformTireMat = injectContactDeform(A.rubber, contactU);
  const deformInkMat = injectContactDeform(A.sidewallInk, contactU);
  const tire = new THREE.Mesh(g.tire, deformTireMat);
  tire.name = 'tire';
  spinGroup.add(tire);

  // 胎壁文字贴片（贴合胎壁轮廓，两侧分别处理镜像）
  const swMinus = new THREE.Mesh(g.sidewallMinus, deformInkMat);
  swMinus.position.x = -0.0025;
  const swPlus = new THREE.Mesh(g.sidewallPlus, deformInkMat);
  swPlus.position.x = 0.0025;
  spinGroup.add(swMinus, swPlus);

  // 胎块用共享材质（无顶点变形），接地印时由 CPU 按块中心同步平移
  if (!TREAD_CACHE) TREAD_CACHE = treadTransforms();
  deformBlocks.push(instanced(g.tread, A.rubber, TREAD_CACHE.center, spinGroup, 'treadBlocks'));
  deformBlocks.push(instanced(g.shoulder, A.rubber, TREAD_CACHE.shoulder, spinGroup, 'shoulderBlocks'));

  /* ---------- 旋转部分：轮毂 ---------- */
  instanced(g.spoke, A.rimMat, spokeTransforms(side), spinGroup, 'spokes');

  const barrel = new THREE.Mesh(g.barrel, A.rimDark);
  spinGroup.add(barrel);

  for (const face of [-1, 1]) {
    const lip = new THREE.Mesh(g.lip, A.chrome);
    lip.position.x = face * (HW - 0.006);
    spinGroup.add(lip);

    const cap = new THREE.Mesh(g.cap, A.chrome);
    cap.position.x = face * (HW - 0.008);
    spinGroup.add(cap);

    const logo = new THREE.Mesh(g.logo, A.logoMat);
    logo.position.x = face * (HW + 0.003);
    logo.rotation.y = face > 0 ? Math.PI / 2 : -Math.PI / 2;
    spinGroup.add(logo);

    for (let i = 0; i < 5; i++) {
      const a = i / 5 * Math.PI * 2;
      const lug = new THREE.Mesh(g.lug, A.chrome);
      lug.position.set(face * (HW + 0.006), Math.cos(a) * 0.118, Math.sin(a) * 0.118);
      spinGroup.add(lug);
    }
  }

  // 气门嘴（固定在轮辋上，随轮转）
  const valve = new THREE.Mesh(g.valve, A.dark);
  valve.position.set(HW + 0.004, 0.285, 0.035);
  spinGroup.add(valve);

  /* ---------- 旋转部分：打孔通风刹车盘 ---------- */
  // SOTA：刹车热衰减可视化 —— 每轮独立材质，emissive 由制动温度驱动
  // （GT/Forza 均把刹车盘高温橙光做成 brake-temp 标量的 emissive ramp）。
  const brakeMat = A.brakeMat.clone();
  brakeMat.emissive = new THREE.Color(0xff3300);
  brakeMat.emissiveIntensity = 0;
  const disc = new THREE.Mesh(g.disc, brakeMat);
  disc.name = 'brakeDisc';
  spinGroup.add(disc);
  const hat = new THREE.Mesh(g.hat, A.brakeHat);
  spinGroup.add(hat);

  /* ---------- 非旋转部分：制动卡钳（固定转向节） ---------- */
  const brakeCaliper = new THREE.Group();
  brakeCaliper.name = 'brakeCaliper';
  brakeCaliper.rotation.x = 1.05;   // 卡钳置于后上方（车尾 +Z 一侧）

  const body = new THREE.Mesh(g.caliperBody, A.caliperMat);
  brakeCaliper.add(body);
  const bridge = new THREE.Mesh(g.caliperBridge, A.caliperMat);
  bridge.position.set(0, 0.052, 0);
  brakeCaliper.add(bridge);

  for (const px of [-0.042, 0.042]) {
    for (const pz of [-0.045, 0.045]) {
      const piston = new THREE.Mesh(g.piston, A.caliperDark);
      piston.position.set(px, -0.006, pz);
      brakeCaliper.add(piston);
    }
  }
  const plate = new THREE.Mesh(g.caliperPlate, A.caliperInk);
  plate.position.set(side * 0.056, 0.010, 0);
  plate.rotation.y = side > 0 ? Math.PI / 2 : -Math.PI / 2;
  brakeCaliper.add(plate);
  steerPivot.add(brakeCaliper);

  /* ---------- 非旋转部分：转向节 / 减震 stub ---------- */
  const knuckle = new THREE.Group();
  knuckle.name = 'knuckle';
  const knuckleBody = new THREE.Mesh(new THREE.BoxGeometry(0.075, 0.24, 0.10), A.dark);
  knuckleBody.position.set(-side * 0.055, 0.075, 0);
  knuckle.add(knuckleBody);
  const damper = new THREE.Mesh(new THREE.CylinderGeometry(0.035, 0.035, 0.22, 12), A.dark);
  damper.position.set(-side * 0.055, 0.28, 0);
  knuckle.add(damper);
  const rod = new THREE.Mesh(new THREE.CylinderGeometry(0.018, 0.018, 0.20, 10), A.chrome);
  rod.position.set(-side * 0.055, 0.48, 0);
  knuckle.add(rod);
  steerPivot.add(knuckle);

  /* ---------- 随车体：轮拱内衬 + 宽体轮眉 ---------- */
  const bodyColor = opts.bodyColor ?? 0xb02430;
  const flareMat = new THREE.MeshPhysicalMaterial({
    color: bodyColor, metalness: 0.55, roughness: 0.42,
    clearcoat: 0.9, clearcoatRoughness: 0.12, side: THREE.DoubleSide,
  });
  const archLiner = new THREE.Mesh(g.archLiner, A.rimDark);
  archLiner.name = 'archLiner';
  archLiner.position.y = V.suspension.restLength - 0.05;
  group.add(archLiner);

  const fenderFlare = new THREE.Mesh(g.fenderFlare, flareMat);
  fenderFlare.name = 'fenderFlare';
  fenderFlare.position.set(side * 0.05, V.suspension.restLength - 0.06, 0);
  group.add(fenderFlare);

  if (opts.position) group.position.set(opts.position[0], opts.position[1], opts.position[2]);

  return {
    group, steerPivot, spinGroup, brakeCaliper,
    // 兼容 CarModel.js 现有 wheels 结构：外部可直接用 w.spin 代替 w.spinGroup
    spin: spinGroup,
    archLiner, fenderFlare, knuckle,
    front: opts.front ?? false,
    side,
    // SOTA 接地印 / 转向接口的每轮状态，供 setWheelContact / setWheelSteer 使用
    tire,
    _contactU: contactU,
    _deformBlocks: deformBlocks,
    casterRad: (opts.front ?? false) ? DEFAULT_CASTER_RAD : 0,
    camberSideFactor: side,
    /** 制动盘热辉光：heat ∈ [0,1]，由物理层刹车温度驱动。 */
    setBrakeHeat(heat) {
      brakeMat.emissiveIntensity = Math.max(0, Math.min(1, heat)) * 1.6;
    },
  };
}

/**
 * 创建四个车轮（顺序：前左 / 前右 / 后左 / 后右）。
 * 位置取自 Config.VEHICLE：trackHalf / wheelbaseHalf / suspension.restLength。
 */
export function createWheelSet() {
  const y = -V.halfHeight - V.suspension.restLength;
  return [
    createWheel({ name: 'wheelFL', side: -1, front: true,
      position: [-V.trackHalf, y, -V.wheelbaseHalf] }),
    createWheel({ name: 'wheelFR', side: 1, front: true,
      position: [V.trackHalf, y, -V.wheelbaseHalf] }),
    createWheel({ name: 'wheelRL', side: -1, front: false,
      position: [-V.trackHalf, y, V.wheelbaseHalf] }),
    createWheel({ name: 'wheelRR', side: 1, front: false,
      position: [V.trackHalf, y, V.wheelbaseHalf] }),
  ];
}
