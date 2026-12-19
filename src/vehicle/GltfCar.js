import * as THREE from 'three';
import { GLTFLoader } from 'three/addons/loaders/GLTFLoader.js';
import { DRACOLoader } from 'three/addons/loaders/DRACOLoader.js';
import { VEHICLE } from '../core/Config.js';
import { createLiveryTexture, LIVERY_IDS } from './Liveries.js';

// ferrari.glb 使用 KHR_draco_mesh_compression。three 官方示例用
// DRACO_GLTF_CONFIG 指定解码器目录；本项目没有该导出，且 public/ 下不能放二进制
// 解码器。这里用 Vite 的 ?url 把解码器作为构建资源导入，并接管 DRACOLoader 的
// 内部 _loadLibrary()，使其按 Vite 实际产出的（可能带 hash 的）URL 取文件。
// 这样 dev 与 vite build 产物都能解出 GLB，无需 CDN、无需新增 public 文件。
import dracoDecoderJsUrl from 'three/examples/jsm/libs/draco/gltf/draco_decoder.js?url';
import dracoWrapperJsUrl from 'three/examples/jsm/libs/draco/gltf/draco_wasm_wrapper.js?url';
import dracoWasmUrl from 'three/examples/jsm/libs/draco/gltf/draco_decoder.wasm?url';

const V = VEHICLE;
const MODEL_URL = '/models/ferrari.glb';

// 从 GLB JSON chunk 实测（非估算）：
// 整车 2.257(W) x 1.236(H) x 4.534(L) m；四轮中心 y=0.359，
// halfTrack≈0.829，halfWheelbase≈1.325，轮心 z 中点≈+0.170，轮胎半径≈0.358。
const NATIVE = Object.freeze({
  width: 2.257, height: 1.236, length: 4.534,
  halfTrack: 0.829, halfWheelbase: 1.325,
  wheelCenterY: 0.359, zMid: 0.170, tireRadius: 0.358,
});

// 静置轮心高度，与 CarModel.js 的 ARCH_CY 完全一致，保证悬挂起落时轮心对齐轮拱。
const REST_WHEEL_Y = -V.halfHeight - (V.suspension.restLength - 0.10); // ≈ -0.78

// 与 Vehicle.js 的 this.wheels 顺序严格一致：FL, FR, RL, RR。
const WHEEL_LAYOUT = [
  { name: 'wheel_fl', x: -V.trackHalf, z: -V.wheelbaseHalf, front: true },
  { name: 'wheel_fr', x:  V.trackHalf, z: -V.wheelbaseHalf, front: true },
  { name: 'wheel_rl', x: -V.trackHalf, z:  V.wheelbaseHalf, front: false },
  { name: 'wheel_rr', x:  V.trackHalf, z:  V.wheelbaseHalf, front: false },
];

// 四套涂装：物理参数统一按 docs/PAINT_IBL.md §4 的 B 组（天空 PMREM 有效强度
// scene.environmentIntensity=0.75 下调好）。官方 car 示例的激进组 1.0/0.5/1.0/0.03
// 是配外部 HDR（有效强度 1.0）的；直接套到 0.75 上会过亮，且 metalness=1 时
// F0=baseColor，红色漆的镜面反射整片泛红。降 metalness 到 0.4 后 60% 漫反射
// + 中性电介质 F0(0.04)，既保留金属漆深度又消除泛红。
const PAINT_PHYSICS = Object.freeze({
  metalness: 0.40, roughness: 0.42, clearcoat: 0.85, clearcoatRoughness: 0.12,
});
const LIVERY = Object.freeze({
  'track-red':    { color: 0x7a1620, ...PAINT_PHYSICS }, // 深 rosso，与 Liveries.js/PAINT_IBL.md 一致
  'lemans-blue':  { color: 0x1d4a8c, ...PAINT_PHYSICS },
  'desert-camo':  { color: 0xb59a5e, ...PAINT_PHYSICS },
  'carbon-black': { color: 0x1a1d22, ...PAINT_PHYSICS },
});

/**
 * 加载 three.js 官方 Ferrari 458 GLB（359k 三角面真车扫描），替换程序化车模。
 * 异步：失败时返回 null，调用方（main.js）应回退到 createCarModel(scene)。
 *
 * @param {THREE.Scene} scene
 * @param {object} [opts]
 * @param {number} [opts.scale]         Y 向/基础等比缩放，默认 5.12/4.534≈1.129
 * @param {number} [opts.widthScale]    X 向额外放宽，默认 2.90/2.257≈1.285（宽体）
 * @param {number} [opts.wheelbaseScale] Z 向缩放，默认对齐物理轴距≈1.223
 * @param {string} [opts.livery]        初始涂装 id
 * @param {boolean} [opts.liveryTexture] 是否把 Liveries.js 的 Canvas 贴图贴到车身
 * @returns {Promise<{group, wheels, bodyGroup, sync, setLivery, dispose}|null>}
 */
export async function createGltfCar(scene, opts = {}) {
  const draco = new DRACOLoader();
  const decoderUrls = Object.freeze({
    'draco_decoder.js': dracoDecoderJsUrl,
    'draco_wasm_wrapper.js': dracoWrapperJsUrl,
    'draco_decoder.wasm': dracoWasmUrl,
  });
  draco._loadLibrary = (url, responseType) => {
    const target = decoderUrls[url];
    if (!target) return Promise.reject(new Error('[GltfCar] unknown Draco asset: ' + url));
    return fetch(target).then((res) => {
      if (!res.ok) throw new Error('[GltfCar] Draco decoder HTTP ' + res.status + ': ' + url);
      return responseType === 'arraybuffer' ? res.arrayBuffer() : res.text();
    });
  };
  draco.setWorkerLimit(2);

  let gltf;
  try {
    const loader = new GLTFLoader();
    loader.setDRACOLoader(draco);
    gltf = await loader.loadAsync(MODEL_URL);
  } catch (err) {
    console.warn('[GltfCar] GLB 加载/解码失败，回退程序化车模:', err);
    draco.dispose();
    return null;
  }

  // gltf.scene.children[0] 即官方示例里的 RootNode；车身细节全在其 'main' 子节点下。
  const model = gltf.scene.children[0] || gltf.scene;
  const get = (name) => model.getObjectByName(name);

  /* ---------- 1. 材质：车身用 PAINT_IBL.md §4 B 组；细节/玻璃沿用官方示例 ---------- */
  // envMapIntensity 在 r180 下若 material.envMap===null 会被
  // scene.environmentIntensity(0.75) 覆盖，设 1.0 无效；这里写 0.5 作为
  // 将来 main.js 显式赋 envMap 时的安全备用值（PAINT_IBL.md §4 注）。
  const bodyMaterial = new THREE.MeshPhysicalMaterial({
    color: 0x7a1620, ...PAINT_PHYSICS, envMapIntensity: 0.5,
  });
  const detailsMaterial = new THREE.MeshStandardMaterial({
    // rim/trim 白色金属细节：非车漆；envMapIntensity 作将来显式赋 envMap 时的安全备用
    color: 0xffffff, metalness: 1.0, roughness: 0.5, envMapIntensity: 0.5,
  });
  const glassMaterial = new THREE.MeshPhysicalMaterial({
    color: 0xffffff, metalness: 0.25, roughness: 0, transmission: 1.0,
    thickness: 0.045, ior: 1.46, transparent: true, envMapIntensity: 0.6,
    side: THREE.DoubleSide, depthWrite: false,
  });
  const carbonMaterial = new THREE.MeshPhysicalMaterial({
    color: 0x1c2026, metalness: 0.45, roughness: 0.34,
    clearcoat: 0.9, clearcoatRoughness: 0.08, envMapIntensity: 0.5,
  });

  const setMat = (name, material) => {
    const node = get(name);
    if (node) node.material = material;
    else console.warn('[GltfCar] 未找到节点:', name);
  };
  setMat('body', bodyMaterial);
  ['trim', 'rim_fl', 'rim_fr', 'rim_rl', 'rim_rr'].forEach((n) => setMat(n, detailsMaterial));
  setMat('glass', glassMaterial);
  ['carbon fibre', 'carbon_fibre_trim', 'steering_carbon'].forEach((n) => setMat(n, carbonMaterial));

  // 原材质按语义微调，保留所有精细几何（后视镜/进气口/座椅/方向盘/灯组）不动。
  gltf.scene.traverse((o) => {
    if (!o.isMesh) return;
    const m = o.material;
    if (!m || !m.name) return;
    if (m.name === 'Tires') { m.metalness = 0; m.roughness = 0.92; }
    else if (m.name === 'metal_chrome') { m.metalness = 0.6; m.roughness = 0.48; }
    else if (m.name === 'metal_gray') { m.metalness = 0.9; m.roughness = 0.42; }
    // 不再统一设 envMapIntensity=1.0：r180 下该值被 scene.environmentIntensity
    // 覆盖，写成 1.0 只会掩盖真实有效值；若将来显式赋 envMap，1.0 会瞬间过曝。
  });

  /* ---------- 2. 容器：group 跟随刚体；bodyGroup 只做静态缩放/对齐 ---------- */
  const group = new THREE.Group();
  group.name = 'player-car-gltf';

  const bodyGroup = new THREE.Group();
  bodyGroup.name = 'ferrari-body';
  const scaleY = opts.scale ?? (5.12 / NATIVE.length);            // ≈1.129，车长→5.12m
  const scaleX = opts.widthScale ?? (2.90 / NATIVE.width);        // ≈1.285，宽体→2.90m
  const scaleZ = opts.wheelbaseScale ?? (V.wheelbaseHalf / NATIVE.halfWheelbase); // ≈1.223
  // 物理车头朝 -Z（fwd 向量）；GLB 车头也朝 -Z（原始朝向）——不需要额外旋转。
  // （之前加的 180° 旋转是为掩盖 flatFwd 初始反向的 bug，相机修好后应移除。）
  bodyGroup.scale.set(scaleX, scaleY, scaleZ);
  // 把原模型轮心平移到物理轮心 (0, REST_WHEEL_Y, 0)。
  bodyGroup.position.set(0, REST_WHEEL_Y - NATIVE.wheelCenterY * scaleY, -NATIVE.zMid * scaleZ);
  bodyGroup.add(model);
  group.add(bodyGroup);

  /* ---------- 3. 轮子分离：GLB 轮子节点 → steerPivot → spin ---------- */
  // 轮子节点原始 quaternion 为绕 X 轴 -90°（FBX2glTF 轴向修正）；轮轴即本地 X，
  // 保留该 quaternion，让 spin 绕同一 X 轴滚动，steerPivot 绕 Y 转向。
  const wheels = [];
  const wheelVisualScale = V.wheelRadius / NATIVE.tireRadius; // 0.46 / 0.358 ≈ 1.285
  for (const spec of WHEEL_LAYOUT) {
    const src = get(spec.name);
    if (!src) { console.warn('[GltfCar] 未找到轮子节点:', spec.name); continue; }
    src.parent?.remove(src);
    src.position.set(0, 0, 0);
    src.scale.setScalar(wheelVisualScale);
    src.traverse((o) => {
      if (!o.isMesh) return;
      o.castShadow = true; o.receiveShadow = true; o.frustumCulled = true;
    });

    const steerPivot = new THREE.Group();
    steerPivot.name = spec.name + '_steer';
    steerPivot.position.set(spec.x, REST_WHEEL_Y, spec.z);
    const spin = new THREE.Group();
    spin.name = spec.name + '_spin';
    spin.add(src);
    steerPivot.add(spin);
    group.add(steerPivot);
    wheels.push({ steerPivot, spin, front: spec.front });
  }

  // 阴影与剔除：玻璃不投影；车身/细节投影，静态 359k 三角面 frustumCulled 全开。
  model.traverse((o) => {
    if (!o.isMesh) return;
    o.frustumCulled = true;
    const transparent = o.material?.transmission > 0 || o.material?.transparent === true;
    o.castShadow = !transparent;
    o.receiveShadow = !transparent;
  });

  scene.add(group);

  /* ---------- 4. 涂装 ---------- */
  let liveryTexture = null;
  function setLivery(id = 'track-red') {
    const key = LIVERY_IDS.includes(id) && LIVERY[id] ? id : 'track-red';
    const cfg = LIVERY[key];
    bodyMaterial.color.setHex(cfg.color);
    bodyMaterial.metalness = cfg.metalness;
    bodyMaterial.roughness = cfg.roughness;
    bodyMaterial.clearcoat = cfg.clearcoat;
    bodyMaterial.clearcoatRoughness = cfg.clearcoatRoughness;
    if (opts.liveryTexture) {
      if (liveryTexture) liveryTexture.dispose();
      liveryTexture = createLiveryTexture(key);
      liveryTexture.userData.fromGltfCar = true;
      bodyMaterial.map = liveryTexture;
      bodyMaterial.color.setHex(0xffffff);
    }
    bodyMaterial.needsUpdate = true;
    group.userData.livery = key;
    return key;
  }
  setLivery(opts.livery || 'track-red');
  group.userData.paintMaterial = bodyMaterial; // 兼容 Liveries.js 的 applyLivery()

  /* ---------- 5. API ---------- */
  const api = {
    group,
    wheels,
    bodyGroup,
    bodyMaterial,
    setLivery,
    sync(vehicle) {
      if (!vehicle) return;
      group.position.copy(vehicle.position);
      group.quaternion.copy(vehicle.quaternion);
      const src = vehicle.wheels || [];
      for (let i = 0; i < wheels.length; i++) {
        const w = src[i];
        if (!w) continue;
        wheels[i].steerPivot.rotation.y = w.steer;
        wheels[i].spin.rotation.x = w.spinAngle;
        wheels[i].steerPivot.position.y = -V.halfHeight - w.suspLen;
      }
    },
    dispose() {
      scene.remove(group);
      const geometries = new Set(), materials = new Set();
      group.traverse((o) => {
        if (o.geometry) geometries.add(o.geometry);
        if (o.material) {
          (Array.isArray(o.material) ? o.material : [o.material]).forEach((m) => materials.add(m));
        }
      });
      geometries.forEach((g) => g.dispose());
      materials.forEach((m) => {
        if (m.map?.userData?.fromGltfCar) m.map.dispose();
        m.dispose();
      });
      if (liveryTexture) liveryTexture.dispose();
      draco.dispose();
    },
  };

  return api;
}
