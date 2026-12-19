import * as THREE from 'three';

/**
 * 车 — 赛道 — 环境 — 天空 整体化渲染整合
 * ==================================================================
 * 用户问题：车模本身非常好，但「车和环境好像脱节、脱离了」。
 *
 * 本模块搬运 three.js 官方 car 示例（r180 webgl_materials_car.html）与
 * 官方 CubeCamera 反射探针方案的成熟做法，修复四类脱节根因：
 *
 *   ① 反射天空 ≠ 可见天空：本项目 SkyEnvironment.js 用固定 Preetham 天空
 *      生成 PMREM（只给车反射），Environment.js 用随天气变化的 CanvasTexture
 *      天空球（玩家看到的）。两套天空 → 车反射的天空和头顶看到的不是一张。
 *      官方示例里 scene.environment 与 scene.background 用的是【同一张】HDR。
 *
 *   ② 车底没有接触阴影：官方示例在车底贴 ferrari_ao.png
 *      （PlaneGeometry + MultiplyBlending + toneMapped:false + renderOrder 2），
 *      让车「坐」在地上；本项目车像悬浮。
 *
 *   ③ 车漆只反射天空、不反射地面：官方/社区方案用 CubeCamera 在车位置烘焙
 *      局部环境（含赛道/地面暖色），PMREM 后给车漆，车才融入场景。
 *
 *   ④ 地面色溢：由 ③ 的探针自然获得（探针里含地面暖色），无需额外光源。
 *
 * 设计原则：
 *   - 自包含，仅依赖 three；不 import 任何其它项目模块。
 *   - 不引入二次 tonemap：PMREM/CubeCamera 都渲染到 offscreen RT（three.js
 *     对 RT 自动禁用 tone mapping），主管线仍由 OutputPass 唯一 tonemap。
 *   - 探针只在初始化/天气切换时重拍，绝不每帧重拍（CubeCamera 是 6 次全场景渲染）。
 *
 * 参考（team-lead 已查证）：
 *   - three.js 官方 car 示例：
 *     https://github.com/mrdoob/three.js/blob/r180/examples/webgl_materials_car.html
 *   - 官方接触阴影贴图 ferrari_ao.png（同示例 textures/car/）：MultiplyBlending 方案
 *   - 官方 CubeCamera（局部反射探针）：
 *     https://github.com/mrdoob/three.js/blob/r180/src/cameras/CubeCamera.js
 *     https://threejs.org/docs/#api/en/cameras/CubeCamera
 *     （社区 codenow.wiki 反射探针教程同此原理）
 */

const DEFAULTS = {
  probeSize: 256,          // CubeCamera 每面分辨率（官方推荐 256，够 PMREM 用）
  probeNear: 0.3,
  probeFar: 2000,          // 必须 > 天空穹顶半径(760)+相机偏移，否则探针拍不到天空
  reprobeDistance: 0,      // >0 时车移动超过该距离(m)才额外重拍；0=禁用（默认，省性能）
  shadowSize: { x: 3.6, z: 5.8 }, // 接触阴影平面尺寸(m)，略大于车身 2.9 x 5.12
  shadowTexSize: 256,
  shadowOpacity: 1.0,
  shadowYOffset: 0.012,    // 阴影平面高于地面，避免 z-fighting（任务要求 ~0.01）
  // 天气切换后探针重拍计划（秒，相对 setWeather 调用时刻）：
  // 0.35s=过渡中(天空已过半)，1.4s=过渡基本完成。Environment 的 lerp 时间常数~0.4s。
  reprobeSchedule: [0.35, 1.4],
};

// 临时对象：模块内复用，避免每帧 GC。
const _box = new THREE.Box3();
const _vec = new THREE.Vector3();
const _sun = new THREE.Vector3();

/**
 * 程序化生成椭圆形软接触阴影贴图（替代官方 ferrari_ao.png，无需外部资源）。
 * 关键点：MultiplyBlending 的恒等元是白色(1,1,1)——白底不改动地面，越接近黑色压暗越强；
 * 因此必须是「白底 + 中心黑色径向渐变」，而不是「透明底 + 黑椭圆」（那会用错混合语义）。
 * 椭圆长轴沿贴图 U 轴（配合太阳方向拉长，由 shadowGroup.rotation.y 对准背光方向）。
 */
function makeContactShadowTexture(size) {
  const canvas = document.createElement('canvas');
  canvas.width = size;
  canvas.height = size;
  const ctx = canvas.getContext('2d');

  ctx.fillStyle = '#ffffff';
  ctx.fillRect(0, 0, size, size);

  const c = size * 0.5;
  const r = size * 0.45;
  ctx.save();
  // 中心略向 U 负向偏移 → 阴影重心在背光侧，形成方向感；长轴沿 U（scale X=1 > Y=0.58）。
  ctx.translate(c - size * 0.035, c);
  ctx.scale(1.0, 0.58);
  const grad = ctx.createRadialGradient(0, 0, r * 0.03, 0, 0, r);
  grad.addColorStop(0.00, 'rgba(0,0,0,0.90)');
  grad.addColorStop(0.26, 'rgba(0,0,0,0.66)');
  grad.addColorStop(0.60, 'rgba(0,0,0,0.24)');
  grad.addColorStop(1.00, 'rgba(0,0,0,0.00)');
  ctx.fillStyle = grad;
  ctx.beginPath();
  ctx.arc(0, 0, r, 0, Math.PI * 2);
  ctx.fill();
  ctx.restore();

  const tex = new THREE.CanvasTexture(canvas);
  // Multiply 直接乘通道原始值，不做 sRGB 解码，保证 blended 结果可预测。
  tex.colorSpace = THREE.NoColorSpace;
  tex.minFilter = THREE.LinearFilter;
  tex.magFilter = THREE.LinearFilter;
  tex.generateMipmaps = false;
  return tex;
}

/** 判断材质是否需要局部反射探针：车身/镀铬/玻璃/清漆层；排除轮胎等粗糙非金属。 */
function isReflectiveCarMaterial(m) {
  if (!m || m.isShaderMaterial || m.isMeshBasicMaterial) return false;
  const name = String(m.name || '').toLowerCase();
  if (/body_color|bodycolour|body_color|paint|car_?paint/.test(name)) return true;
  if ((m.metalness ?? 0) > 0.3) return true;
  if ((m.transmission ?? 0) > 0) return true;       // 玻璃
  if ((m.clearcoat ?? 0) > 0.3) return true;        // 车漆清漆
  return false;
}

/**
 * 从场景里找到 Environment.js 生成的天空穹顶贴图（CanvasTexture）。
 * Environment.js 的天空球特征：MeshBasicMaterial + map.isCanvasTexture +
 * side=BackSide + renderOrder=-100（或 <=-90）。找到即复用【同一张】贴图做 PMREM，
 * 使车反射的天空 == 玩家看到的天空（官方「同 HDR」做法的本地化等价实现）。
 */
function findSkySource(scene, explicit) {
  if (explicit && explicit.isTexture) {
    return { texture: explicit, mesh: null };
  }
  let foundTexture = null;
  let foundMesh = null;
  scene.traverse((o) => {
    if (foundTexture || !o.isMesh || !o.material) return;
    const m = Array.isArray(o.material) ? o.material[0] : o.material;
    if (!m.isMeshBasicMaterial || !m.map || !m.map.isCanvasTexture) return;
    if (o.renderOrder === -100 || (o.renderOrder <= -90 && m.side === THREE.BackSide)) {
      foundTexture = m.map;
      foundMesh = o;
    }
  });
  return foundTexture ? { texture: foundTexture, mesh: foundMesh } : null;
}

/**
 * 创建车/环境/天空整合控制器。
 * @param {THREE.WebGLRenderer} renderer
 * @param {THREE.Scene} scene
 * @param {object} [opts] 见 DEFAULTS；另可传 skyTexture / sun(DirectionalLight) /
 *        sunDir(Vector3) / getGroundY(x,z) / groundY / probeEnvIntensity。
 * @returns {{setupCar, syncEnvironmentToSky, update, setWeather, dispose, getDebugInfo}}
 */
export function createSceneIntegration(renderer, scene, opts = {}) {
  const cfg = { ...DEFAULTS, ...opts };
  const pmrem = new THREE.PMREMGenerator(renderer);
  pmrem.compileEquirectangularShader();
  pmrem.compileCubemapShader();

  let disposed = false;
  let elapsed = 0;
  let skyRetry = 0;
  let probeDirty = false;

  let carGroup = null;
  let carMaterials = [];
  let carBottomOffset = null;

  let skyTexture = null;      // Environment 天空穹顶的那张 CanvasTexture（同一来源）
  let skyDomeMesh = null;
  let skyEnvRT = null;        // 由它生成的 PMREM（= scene.environment）

  let cubeRT = null;          // WebGLCubeRenderTarget（车位置局部环境）
  let cubeCamera = null;
  let probeRT = null;         // 由 cubeRT 生成的 PMREM（复用 RT，texture 引用稳定）
  let probeApplied = false;
  let lastProbePos = new THREE.Vector3(Infinity, Infinity, Infinity);

  let shadowGroup = null;
  let shadowPlane = null;
  let shadowTexture = null;

  let lastCarPos = new THREE.Vector3();
  let pending = [];           // 待执行的重拍计划 [{t, kind}]
  let lastWeather = null;

  /* ---------------- A. 统一环境反射源 ---------------- */
  function syncEnvironmentToSky() {
    if (disposed) return false;
    if (!skyTexture) {
      const src = findSkySource(scene, cfg.skyTexture);
      if (src) { skyTexture = src.texture; skyDomeMesh = src.mesh; }
    }
    if (!skyTexture) return false; // Environment 尚未初始化：优雅降级，下个周期重试

    try {
      // 复用同一个 RT：texture 引用稳定，scene.environment 不会因重生成而抖动。
      // 关键：必须用 clone 做 PMREM——原 skyTexture 是天空球 mesh 的 UV 贴图，
      // 直接改它的 mapping 为 EquirectangularReflectionMapping 会破坏天空球渲染（石块云/灰白天空回归）。
      const pmremSrc = skyTexture.clone();
      pmremSrc.mapping = THREE.EquirectangularReflectionMapping;
      pmremSrc.needsUpdate = true;
      skyEnvRT = pmrem.fromEquirectangular(pmremSrc, skyEnvRT || undefined);
      pmremSrc.dispose();
      if (scene.environment !== skyEnvRT.texture) scene.environment = skyEnvRT.texture;

      // 反射源与显示源同源：scene.environment 用天空球的贴图（车反射的就是玩家看到的天空）。
      // 关键：不要把这张贴图设成 scene.background——它含 2D 山/云烘焙，直接当天空盒
      // 会和 skyDome mesh + SkyMountains 3D 山叠加，造成灰白天空/石块云/白锥山回归。
      // 天空显示完全交给 Environment.js 的天空球，这里只接管反射（用 clone，见上）。
      return true;
    } catch (e) {
      console.warn('[SceneIntegration] environment sync failed:', e);
      return false;
    }
  }

  function guardBackground() {
    // 天空显示由 Environment.js 的 skyDome 负责，这里不再接管 background。
    // 保留空函数避免改动调用点；反射一致性由 scene.environment 保证。
  }

  /* ---------------- B. 接触阴影 ---------------- */
  function ensureContactShadow() {
    if (shadowGroup) return;
    shadowGroup = new THREE.Group();
    shadowGroup.name = 'scene-integration-contact-shadow';

    const sx = cfg.shadowSize?.x ?? DEFAULTS.shadowSize.x;
    const sz = cfg.shadowSize?.z ?? DEFAULTS.shadowSize.z;
    const geo = new THREE.PlaneGeometry(sx, sz);

    shadowTexture = makeContactShadowTexture(cfg.shadowTexSize);
    const mat = new THREE.MeshBasicMaterial({
      map: shadowTexture,
      transparent: true,
      blending: THREE.MultiplyBlending,  // 官方 ferrari_ao.png 同款混合
      premultipliedAlpha: true,          // r180 必需：MultiplyBlending 要求预乘 alpha，否则每帧刷错误
      depthWrite: false,
      toneMapped: false,                 // 关键：避免二次 tonemap 把地面压成深灰
      fog: false,
      side: THREE.DoubleSide,
      opacity: cfg.shadowOpacity,
    });
    shadowPlane = new THREE.Mesh(geo, mat);
    shadowPlane.rotation.x = -Math.PI / 2; // 平铺地面，法线朝 +Y
    shadowPlane.renderOrder = 2;           // 官方 renderOrder 2
    shadowPlane.frustumCulled = false;
    shadowGroup.add(shadowPlane);
    scene.add(shadowGroup);
  }

  function readSunDir(out) {
    if (cfg.sunDir && cfg.sunDir.isVector3) out.copy(cfg.sunDir);
    else if (cfg.sun && cfg.sun.position) out.copy(cfg.sun.position);
    else {
      let light = null;
      scene.traverse((o) => { if (!light && o.isDirectionalLight) light = o; });
      if (light) out.copy(light.position);
      else out.set(-0.6, 0.7, 0.35);
    }
    out.y = 0; // 只用水平投影决定阴影拉长方向
    if (out.lengthSq() < 1e-6) out.set(-0.6, 0, 0.35);
    return out.normalize();
  }

  function resolveGroundY(carPos) {
    if (cfg.getGroundY) {
      try {
        const y = cfg.getGroundY(carPos.x, carPos.z);
        if (Number.isFinite(y)) return y;
      } catch (_) { /* 回调失败则回退 */ }
    }
    if (Number.isFinite(cfg.groundY)) return cfg.groundY;
    // 兜底：车底相对 group 原点的偏移（setupCar 时由包围盒求得）
    if (carBottomOffset != null && Number.isFinite(carBottomOffset)) return carPos.y + carBottomOffset;
    return carPos.y - 0.75;
  }

  function updateShadow(carPos) {
    if (!shadowGroup) return;
    const gy = resolveGroundY(carPos);
    shadowGroup.position.set(carPos.x, gy + (cfg.shadowYOffset ?? DEFAULTS.shadowYOffset), carPos.z);
    // 贴图椭圆长轴沿局部 U(世界 X)。PlaneGeometry 绕 X 轴 -90° 后，局部 +X 仍在世界 X；
    // 再绕 Y 轴 φ 后局部 +X 指向世界 (cosφ, 0, -sinφ)。光沿 -sunDir 方向投影，
    // 令长轴(方向线 ± 等价)对准 sunDir 水平投影 → φ = atan2(-sun.z, sun.x)。
    readSunDir(_sun);
    shadowGroup.rotation.y = Math.atan2(-_sun.z, _sun.x);
  }

  /* ---------------- C. 局部反射探针 ---------------- */
  function bakeProbe(position) {
    if (disposed || !carGroup) return false;
    const pos = position || carGroup.position;
    if (!pos || !pos.isVector3) return false;

    if (!cubeRT) {
      cubeRT = new THREE.WebGLCubeRenderTarget(cfg.probeSize, {
        type: THREE.HalfFloatType,   // HDR 捕获，保留高光动态范围供车漆反射
        format: THREE.RGBAFormat,
        generateMipmaps: false,
        minFilter: THREE.LinearFilter,
        magFilter: THREE.LinearFilter,
      });
      cubeCamera = new THREE.CubeCamera(cfg.probeNear, cfg.probeFar, cubeRT);
    }

    cubeCamera.position.copy(pos);

    // 天空穹顶跟随主相机；烘焙时临时移到探针位置，保证 6 面都采到正确的天空中心。
    let domePosBackup = null;
    if (skyDomeMesh) {
      domePosBackup = skyDomeMesh.position.clone();
      skyDomeMesh.position.copy(pos);
    }

    // 隐藏车自身与阴影平面，避免自反射 / 阴影被烘进探针。
    const restore = [];
    const hide = (o) => { if (o) { restore.push([o, o.visible]); o.visible = false; } };
    hide(carGroup);
    hide(shadowGroup);

    try {
      // CubeCamera.update = 6 次 renderer.render 到 offscreen RT（three 自动禁用 tonemap）。
      cubeCamera.update(renderer, scene);
    } catch (e) {
      console.warn('[SceneIntegration] probe bake failed:', e);
    }
    for (const [o, v] of restore) o.visible = v;
    if (skyDomeMesh && domePosBackup) skyDomeMesh.position.copy(domePosBackup);

    // PMREM 预过滤。复用 probeRT → texture 引用稳定，材质无需反复 needsUpdate/重编译。
    probeRT = pmrem.fromCubemap(cubeRT.texture, probeRT || undefined);
    if (!probeApplied) {
      applyProbeToMaterials();
      probeApplied = true;
    }
    lastProbePos.copy(pos);
    return true;
  }

  function applyProbeToMaterials() {
    if (!probeRT) return;
    for (const m of carMaterials) {
      if (m.envMap !== probeRT.texture) {
        // r180：scene.environment 存在时，envMap===null 的材质走 scene.environment；
        // 必须【显式】赋 material.envMap 才会用局部探针（team-lead 查证要点）。
        m.envMap = probeRT.texture;
        if (Number.isFinite(cfg.probeEnvIntensity)) m.envMapIntensity = cfg.probeEnvIntensity;
        m.needsUpdate = true;
      }
    }
  }

  function scheduleCaptures() {
    const schedule = Array.isArray(cfg.reprobeSchedule) ? cfg.reprobeSchedule : [0.35, 1.4];
    pending = schedule.map((d) => ({ t: elapsed + Math.max(0, d), kind: 'both' }));
  }

  function processPendingCaptures() {
    if (!pending.length) return;
    const due = pending.filter((p) => p.t <= elapsed);
    if (!due.length) return;
    pending = pending.filter((p) => p.t > elapsed);
    for (const p of due) {
      if (p.kind === 'env' || p.kind === 'both') syncEnvironmentToSky();
      if (p.kind === 'probe' || p.kind === 'both') bakeProbe(lastCarPos);
    }
  }

  /* ---------------- 对外 API ---------------- */
  function setupCar(car) {
    if (disposed) return false;
    const group = car?.isObject3D ? car : (car?.group || car?.bodyGroup || null);
    if (!group || !group.isObject3D) {
      console.warn('[SceneIntegration] setupCar: 需要 THREE.Group 或 {group}');
      return false;
    }
    carGroup = group;

    // 车底相对原点的偏移（阴影贴地兜底 / 地面色溢参考）。
    try {
      group.updateWorldMatrix(true, true);
      _box.setFromObject(group);
      const originY = group.getWorldPosition(_vec).y;
      carBottomOffset = _box.min.y - originY;
    } catch (_) { carBottomOffset = null; }

    // 遍历收集需要局部探针的车身材质（名字含 Body_Color 或 metalness>0.3，
    // 另含玻璃/清漆层）。不依赖 GltfCar.js 内部实现。
    carMaterials = [];
    const seen = new Set();
    group.traverse((o) => {
      if (!o.isMesh || !o.material) return;
      const mats = Array.isArray(o.material) ? o.material : [o.material];
      for (const m of mats) {
        if (!m || seen.has(m) || !isReflectiveCarMaterial(m)) continue;
        seen.add(m);
        carMaterials.push(m);
      }
    });

    ensureContactShadow();
    if (probeRT) applyProbeToMaterials(); // 若环境/天气先初始化过，立即生效
    probeDirty = true;                    // 首次 update 用真实 carPos 烘焙
    return true;
  }

  function update(dt = 0, carPos, cameraPos) {
    if (disposed) return;
    dt = Math.min(0.1, Math.max(0, dt || 0));
    elapsed += dt;

    // 天空源延迟发现：Environment 可能在 setupCar 之后才创建天空穹顶。
    if (!skyTexture) {
      skyRetry -= dt;
      if (skyRetry <= 0) { syncEnvironmentToSky(); skyRetry = 0.5; }
    }
    guardBackground();

    const p = carPos && carPos.isVector3 ? carPos : (carGroup ? carGroup.getWorldPosition(_vec) : null);
    if (p) {
      lastCarPos.copy(p);
      updateShadow(p);
    }

    // 首次探针烘焙（车已就位、天空源通常也已就绪）。
    if (probeDirty && p) {
      if (bakeProbe(p)) probeDirty = false;
    }

    processPendingCaptures();

    // 可选：车移动较远后重拍一次（默认关闭，避免行驶中卡顿）。
    const rd = cfg.reprobeDistance || 0;
    if (rd > 0 && probeApplied && lastProbePos.distanceToSquared(lastCarPos) > rd * rd) {
      bakeProbe(lastCarPos);
    }
  }

  function setWeather(id) {
    if (disposed) return;
    lastWeather = id ?? null;
    // Environment 天气是 lerp 过渡（时间常数~0.4s）；过渡期间天空与灯光都在变，
    // 因此在「过渡中 + 过渡后」各拍一次，让反射与接触阴影方向跟上新天气。
    skyTexture = null;   // 强制下个周期重新发现（天空贴图对象不变但确保同步）
    skyRetry = 0;
    scheduleCaptures();
  }

  function getDebugInfo() {
    return {
      hasSkyTexture: !!skyTexture,
      hasProbe: !!probeRT,
      carMaterialCount: carMaterials.length,
      weather: lastWeather,
      pendingCaptures: pending.length,
      disposed,
    };
  }

  function dispose() {
    if (disposed) return;
    disposed = true;
    pending.length = 0;

    // 恢复材质 envMap，避免指向即将释放的探针纹理。
    for (const m of carMaterials) {
      if (probeRT && m.envMap === probeRT.texture) {
        m.envMap = null;
        m.needsUpdate = true;
      }
    }
    carMaterials.length = 0;

    cubeCamera = null;
    if (cubeRT) { cubeRT.dispose(); cubeRT = null; }
    if (probeRT) { probeRT.dispose(); probeRT = null; }

    // scene.environment / scene.background 交还 team-lead：这里只释放我们创建的 RT，
    // 不 dispose skyTexture（归 Environment.js 所有）。
    if (skyEnvRT) { skyEnvRT.dispose(); skyEnvRT = null; }

    if (shadowGroup) {
      scene.remove(shadowGroup);
      if (shadowPlane) { shadowPlane.geometry.dispose(); shadowPlane.material.dispose(); }
      shadowGroup = null;
      shadowPlane = null;
    }
    if (shadowTexture) { shadowTexture.dispose(); shadowTexture = null; }

    pmrem.dispose();
  }

  // 初始同步一次（若 Environment 已就绪）；否则由 update 的延迟发现处理。
  syncEnvironmentToSky();

  return {
    setupCar,
    syncEnvironmentToSky,
    update,
    setWeather,
    dispose,
    getDebugInfo,
  };
}
