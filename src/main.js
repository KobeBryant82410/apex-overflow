// 本地打包的开源字体（SIL OFL 1.1，离线可用）：Barlow Condensed 负责赛车遥测数字/标题，Barlow 负责拉丁正文。
import '@fontsource/barlow-condensed/latin-500.css';
import '@fontsource/barlow-condensed/latin-600.css';
import '@fontsource/barlow-condensed/latin-700.css';
import '@fontsource/barlow-condensed/latin-800.css';
import '@fontsource/barlow-condensed/latin-700-italic.css';
import '@fontsource/barlow-condensed/latin-800-italic.css';
import '@fontsource/barlow-condensed/latin-900-italic.css';
import '@fontsource/barlow/latin-400.css';
import '@fontsource/barlow/latin-500.css';
import '@fontsource/barlow/latin-600.css';
import '@fontsource/barlow/latin-700.css';
import * as THREE from 'three';
import RAPIER from '@dimforge/rapier3d-compat';
import { FIXED_DT } from './core/Config.js';
import { Input } from './core/Input.js';
import { Terrain } from './world/Terrain.js';
import { Effects } from './fx/Effects.js';
import { Vehicle } from './physics/Vehicle.js';
import { createCarModel } from './vehicle/CarModel.js';
import { createGltfCar } from './vehicle/GltfCar.js';
import { createCrowd } from './world/Crowd.js';
import { ChaseCamera } from './game/ChaseCamera.js';
import { Hud } from './ui/Hud.js';
import { Scoring } from './game/Scoring.js';
import { GameAudio } from './core/Audio.js';
import { createPostFX } from './render/PostFX.js';
import { setupLighting } from './render/Lighting.js';
import { createSkyEnvironment } from './render/SkyEnvironment.js';
import { createColorGrade } from './render/ColorGrade.js';
import { ACTIVE_TRACK, CHECKPOINTS, ROUTE } from './world/TrackSpec.js';
import { Minimap } from './ui/Minimap.js';
import { createRoadRibbon, createTerrainMaterials } from './world/TerrainMaterial.js';
import { createEnvironmentManager } from './render/Environment.js';
import { createWeatherPanel } from './ui/WeatherPanel.js';
import { createSkyMountains } from './render/SkyMountains.js';
import { createVegetation } from './world/Vegetation.js';
import { createTrackDressing } from './world/TrackDressing.js';
import { createHudEffects } from './ui/HudEffects.js';
import { createSceneIntegration } from './render/SceneIntegration.js';
import { IntroSequence } from './game/IntroSequence.js';
import { createCloudSky } from './render/CloudSky.js';
import { createHdriSky } from './render/CloudHdri.js';
import { createVolumetricClouds } from './render/CloudVolumetric.js';
import { createAbilities } from './game/Abilities.js';
import { StuckDetector } from './game/StuckDetector.js';
import { createGroundCover } from './world/GroundCover.js';
import { createAmbientFX } from './fx/AmbientFX.js';
import { initLobby, setupShellControls } from './ui/Lobby.js';
import { HealthMonitor, trackSummary } from './ui/LiveMonitor.js';
import { BEST_TUNE, loadTune, applyTune } from './game/Tuning.js';

const TRACK = ACTIVE_TRACK;
const START = TRACK.start;
const SUN_DIR = new THREE.Vector3(82.7, 111.9, 56.3).normalize();
const THEME = TRACK.theme || {};
// 远山最小净空半径：至少 1.15×世界边长，配合 0.54 视差后仍不与地形相交。
const MOUNTAIN_RADIUS = Math.max(1100, TRACK.worldSize * 1.15);
const CAMERA_FAR = Math.max(2800, Math.ceil(MOUNTAIN_RADIUS * 4.8 + 900));

async function boot() {
  await RAPIER.init();
  // 注意：不要在这里隐藏 loading —— 之后还有 await（GLB 车模、HDR 天空、PMREM），
  // 提前隐藏会在这几秒里露出全黑画面（用户看到的"启动黑框"就是这个）。
  // 改为首帧渲染完成后再隐藏（见 requestAnimationFrame(frame) 之前那段）。

  const renderer = new THREE.WebGLRenderer({ antialias: true, powerPreference: 'high-performance' });
  renderer.setPixelRatio(Math.min(window.devicePixelRatio, 1.75));
  renderer.setSize(window.innerWidth, window.innerHeight);
  renderer.shadowMap.enabled = true;
  renderer.shadowMap.type = THREE.PCFSoftShadowMap;
  renderer.toneMapping = THREE.ACESFilmicToneMapping;
  renderer.toneMappingExposure = 0.9;
  renderer.outputColorSpace = THREE.SRGBColorSpace;
  document.getElementById('app').appendChild(renderer.domElement);

  const scene = new THREE.Scene();
  // SOTA：大气散射天空生成 PMREM 环境，反射与场景天光一致，替代室内白光 IBL
  const skyEnv = createSkyEnvironment(renderer, { sunElevation: 34, sunAzimuth: 150 });
  scene.environment = skyEnv.texture;
  scene.environmentIntensity = 0.75;
  const { sun, hemi, fill } = setupLighting(scene);

  const world = new RAPIER.World({ x: 0, y: -9.81, z: 0 });
  world.timestep = FIXED_DT;

  const effects = new Effects(scene);
  const terrain = new Terrain(RAPIER, world);
  scene.add(terrain.group);

  // SOTA 地表材质：三平面映射 + 去重复 + Forza 式湿度/磨损；赛道 ribbon 带车辙/路肩/中心虚线
  let terrainMat = null;
  try {
    terrainMat = createTerrainMaterials();
    terrain.mesh.material = terrainMat.groundMaterial;
    const ribbon = createRoadRibbon(ROUTE, undefined, { heightFn: (x, z) => terrain.heightOnMesh(x, z) });
    scene.add(ribbon);
  } catch (e) { console.warn('terrain material / ribbon skipped', e); }

  // 远山几何层（天空仍由 Environment/Terrain 负责，这里只加山脉 mesh）
  let mountains = null;
  try {
    mountains = createSkyMountains(scene, {
      theme: THEME.background || 'mountains',
      radius: MOUNTAIN_RADIUS,
      clouds: false,
    });
    scene.add(mountains.group); // SOTA 远山必须显式加入场景
  } catch (e) { console.warn('mountains skipped', e); }

  // 四种真实树种植被（替代旧圆锥树）
  let vegetation = null;
  try {
    // 树移到中远景（35-90m）并降密度：近景树造型突兀，改为草地+路边道具
    vegetation = createVegetation(scene, terrain, { count: 300, minRouteDistance: 14, maxRouteDistance: 100 });
  } catch (e) { console.warn('vegetation skipped', e); }

  // 地表覆盖：草簇 + 野花 + 碎石（ground-atmosphere 工位产出）
  let groundCover = null;
  try {
    groundCover = createGroundCover(terrain, {});
    scene.add(groundCover.group);
  } catch (e) { console.warn('ground cover skipped', e); }

  // 环境粒子：漂浮微尘 / 落叶 / 薄雾 / 鸟群 / 风线（ambient-fx 工位产出）
  let ambientFX = null;
  try {
    ambientFX = createAmbientFX(scene, terrain, {});
  } catch (e) { console.warn('ambient fx skipped', e); }

  // 赛道两侧装饰：看台/观众/锥桶/轮胎/标牌/彩旗/碎石/帐篷，专治"道路空旷"
  let trackDressing = null;
  try {
    trackDressing = createTrackDressing(terrain, { density: 1.0 });
    scene.add(trackDressing.group);
  } catch (e) { console.warn('track dressing skipped', e); }

  // SOTA 人群：真人体比例 + GPU 挥手动画 + impostor LOD（替代胶囊体）
  let crowd = null;
  try {
    crowd = createCrowd(terrain, { count: 270 });
    scene.add(crowd.group);
    terrain.legacyCrowdEnabled = false; // 通知 Terrain 停用旧胶囊体人群
  } catch (e) { console.warn('crowd skipped', e); }

  const vehicle = new Vehicle(RAPIER, world, terrain, effects);
  // 出生高度必须在悬挂射线可及范围内（射线 maxToi≈1.2m），否则车会自由落体穿过地形
  const spawn = () => new THREE.Vector3(START.x, terrain.heightOnMesh(START.x, START.z) + 1.3, START.z);
  vehicle.reset(spawn(), START.yaw);
  // SOTA 真车模：优先官方 Ferrari 458 GLB（真实扫描曲面），失败回退程序化车模
  let car = await createGltfCar(scene, { livery: 'track-red' });
  if (!car) { console.warn('GLTF car failed, fallback to procedural'); car = createCarModel(scene); }
  window.__carIsGltf = !!car.bodyGroup;
  const camera = new THREE.PerspectiveCamera(52, window.innerWidth / window.innerHeight, 0.2, CAMERA_FAR);
  const fx = createPostFX(renderer, scene, camera);
  // MSAA 4x：让植被 alphaToCoverage 生效、消除叶片硬边，同时提升整体抗锯齿
  fx.composer.renderTarget1.samples = 4; // MSAA 只管几何边缘不管纹理，4x 抗锯齿更干净
  fx.composer.renderTarget2.samples = 4;
  // 电影级调色：替换 PostFX 的分级 pass（纯线性域，OutputPass 仍做唯一 tonemap）
  const grade = createColorGrade(renderer, scene, camera);
  grade.setPreset('vivid-rally', true); // 赛道饱和鲜明，不再被洗灰（画质总监建议）
  grade.pass.uniforms.uGrain.value = 0;      // 关掉胶片颗粒：赛车游戏要清晰，不要"脏"质感
  grade.pass.uniforms.uVignette.value = 0.12; // 降低暗角，避免赛道边缘发糊
  if (fx.composer.passes.length >= 3) fx.composer.passes[2] = grade.pass;
  const chase = new ChaseCamera(camera, vehicle, terrain);
  // 开场运镜：从环境高空缓缓推进到起点的车，点开始后交棒给追尾相机
  const intro = new IntroSequence(camera, vehicle, terrain);
  const hud = new Hud(terrain);
  const scoring = new Scoring(terrain, vehicle, hud, effects);
  // 内部运行健康快照（仅用于自动化验收，不在界面渲染任何监控面板）。
  const health = new HealthMonitor({ vehicle, terrain, scoring, track: TRACK, world, renderer });
  health.applyWaterAudit(terrain.waterAudit);

  // ── 动态卡住检测 + 统一复位（自动退出重来）────────────────────────────────
  // 车被护栏/坡坎卡住时往往仍在赛道内（offTrackTime 不涨），旧的「出界 3.5s 复位」救不了。
  // StuckDetector 判定「踩油门不走 / 翻覆 / 长时间无位移」后，与 R 键、出界共用同一条复位路径。
  const stuck = new StuckDetector();
  // 判定卡住后先弹提示、STUCK_RESET_DELAY 秒后再自动复位：
  // 复位落点就在检查点圈内，scoring.update 会立刻弹出「检查点 N」提示；
  // 若同一帧复位，「卡住了 STUCK」提示会被瞬间覆盖，玩家不知道发生了什么。
  const STUCK_RESET_DELAY = 0.8;   // 秒（须 < StuckDetector.graceAfterReset，避免倒计时内二次触发）
  let stuckResetIn = 0;            // >0：已判定卡住，倒计时结束后自动退出重来
  let stuckFromX = 0, stuckFromZ = 0; // 判定时的位置：倒计时内若车辆自己脱困（位移 > 1.5m）则取消复位
  /** 最近检查点的复位位姿：位置 = 检查点中心；朝向 =「当前检查点 → 下一检查点」 */
  function checkpointResetPose() {
    const idx = Math.min(scoring.cpIndex, CHECKPOINTS.length - 1);
    const cp = CHECKPOINTS[idx];
    const prev = CHECKPOINTS[Math.max(0, idx - 1)];
    const nxt = idx + 1 < CHECKPOINTS.length ? CHECKPOINTS[idx + 1] : { x: cp.x + (cp.x - prev.x), z: cp.z + (cp.z - prev.z) };
    const dx = nxt.x - cp.x, dz = nxt.z - cp.z;
    // vehicle.reset() 绕 Y 轴旋转 yaw，车头 (0,0,-1) 旋转后为 (-sin yaw, 0, -cos yaw)，
    // 要让它对准 (dx,dz) 必须 yaw = atan2(-dx, -dz)；写成 atan2(dx,dz) 会把车放成 180° 倒着开。
    const yaw = Math.atan2(-dx, -dz);
    return { idx, pos: new THREE.Vector3(cp.x, terrain.heightOnMesh(cp.x, cp.z) + 1.3, cp.z), yaw };
  }
  /** 统一复位（卡住 / 出界 / R 键）：回到最近检查点并朝向下一检查点；清出界计时与待执行的卡住复位，并给检测器一段宽限期 */
  function resetToCheckpoint(toast) {
    stuckResetIn = 0;
    const { pos, yaw } = checkpointResetPose();
    vehicle.reset(pos, yaw);
    scoring.offTrackTime = 0;
    stuck.reset(stuck.cfg.graceAfterReset); // 落车/起步瞬间不判卡
    effects.burst('dry', vehicle.position, 24);
    if (toast) hud.showToast(toast[0], toast[1], true);
  }

  const input = new Input();
  // 技能系统：氮气加速（充能→触发→持续3s→冷却25s），通过 vehicle.boost 物理施力
  // 车辆调校：读取本地存档（首次进入即默认“天脊最佳调校”），在首次物理步进前热应用。
  let tuning = loadTune();
  applyTune(tuning, { vehicle });
  let abilities = null;
  try {
    abilities = createAbilities(vehicle, hud, {
      config: { thrust: { wheelTorque: tuning.boostWheelTorque, jet: tuning.boostJet } },
    });
    applyTune(tuning, { vehicle, abilities });
  } catch (e) { console.warn('abilities skipped', e); }
  const audio = new GameAudio();
  const hudFx = createHudEffects(); // SOTA 动态提示：扫入/glitch/数字滚动
  hud.setEffects(hudFx);

  // 新小地图（覆盖 Hud 自带的 _drawMinimap）
  let minimap = null;
  try {
    minimap = new Minimap(document.getElementById('minimap'), terrain);
    hud.useExternalMinimap = true; // 让 Hud.update 跳过自带绘制
  } catch (e) { console.warn('minimap skipped', e); }
  // 遥测舱高度由字体渲染决定：把真实高度写入 CSS 变量，氮气条始终贴在遥测舱正上方。
  try {
    const hudRoot = document.querySelector('.hud');
    const cluster = document.getElementById('dashCluster');
    if (hudRoot && cluster && typeof ResizeObserver !== 'undefined') {
      const syncClusterHeight = () => {
        hudRoot.style.setProperty('--cluster-h', `${Math.round(cluster.getBoundingClientRect().height)}px`);
      };
      syncClusterHeight();
      new ResizeObserver(syncClusterHeight).observe(cluster);
      document.fonts?.ready?.then(syncClusterHeight).catch(() => {});
    }
  } catch (e) { console.warn('hud metrics skipped', e); }

  // 天气/环境管理 + 设置面板
  let envManager = null;
  let weatherPanel = null;
  try {
    envManager = createEnvironmentManager(scene, renderer, { sun, hemi, fill });
    weatherPanel = createWeatherPanel(envManager, {
      vehicle, abilities, tune: tuning,
      onTuneChange: (next) => {
        tuning = next;
        health?.update?.();
        document.dispatchEvent(new CustomEvent('apex:tune', { detail: next }));
      },
    });
    // 天空由 Environment 管，远山交给 SkyMountains 的 3D 侵蚀山（关掉 2D 剪影避免遮挡）
    envManager.setSilhouettesEnabled?.(false);
    // 背景切换时同步 3D 远山主题（4 背景差异由 3D 主题保留）
    const origSetBg = envManager.setBackground.bind(envManager);
    envManager.setBackground = (id) => { origSetBg(id); mountains?.setTheme?.(id); };
    // Environment 会隐藏所有 renderOrder<=-90 的 mesh（本意隐藏旧天空穹顶），
    // 但 SkyMountains 的 3D 山体也是 -97，需恢复可见（SOTA 3D 山不能被 2D 天空逻辑误伤）
    if (mountains) mountains.group.traverse(o => { if (o.isMesh) o.visible = true; });
    // Environment 的 setSilhouettes 会隐藏所有 renderOrder<=-90 的 mesh，
    // 包括它自己刚创建的天空球(-100)——必须恢复，否则天空变成灰白+只剩 Terrain 旧石块云
    scene.traverse(o => {
      if (o.isMesh && o.renderOrder === -100 && o.geometry?.type === 'SphereGeometry') o.visible = true;
    });
  } catch (e) { console.warn('weather skipped', e); }

  // 三套云方案竞争：A=官方Sky解析云 / B=3D体积云 / C=HDR天空盒（一次只挂一个）
  let cloudSky = null;
  try {
    // 回退方案C：Poly Haven CC0 真 HDR 天空（方案B 体积云调量后产生黑脏云，画质倒退）
    cloudSky = createHdriSky(scene, renderer, { weather: THEME.weather || 'clear', preloadAll: true });
    await cloudSky.ready;
    scene.userData.externalSkyActive = true; // 告诉 Environment 停止每帧覆盖 background（真云不再被抹掉）
    // 隐藏 Environment 的旧天空球与 Terrain 旧云，避免与 HDR 天空叠加
    scene.traverse(o => {
      if (o.isMesh && o.renderOrder === -100 && o.geometry?.type === 'SphereGeometry') o.visible = false;
    });
    if (envManager) {
      const origW = envManager.setWeather.bind(envManager);
      envManager.setWeather = (id) => { origW(id); cloudSky?.setWeather(id); };
    }
  } catch (e) { console.warn('cloud sky skipped', e); }

  // 场景整合：统一车反射/场景天空、车底接触阴影、局部反射探针（消除车与环境脱节）
  let sceneIntegration = null;
  try {
    sceneIntegration = createSceneIntegration(renderer, scene, {
      sun, getGroundY: (x, z) => terrain.heightOnMesh(x, z),
    });
    // HDR 天空已接管 scene.environment，停掉 SceneIntegration 的环境同步（保留接触阴影/探针）
    sceneIntegration.syncEnvironmentToSky = () => false;
    sceneIntegration.setupCar(car.group || car);
    // 天气切换时重拍反射探针
    if (envManager) {
      const origSetWeather = envManager.setWeather.bind(envManager);
      envManager.setWeather = (id) => { origSetWeather(id); sceneIntegration?.setWeather(id); };
    }
  } catch (e) { console.warn('scene integration skipped', e); }

  // 天气联动：环境粒子（雾/尘/叶）也跟随天气切换（ambient-fx 工位要求）
  if (envManager && ambientFX) {
    const prevSetWeather = envManager.setWeather.bind(envManager);
    envManager.setWeather = (id) => { prevSetWeather(id); ambientFX.setWeather(id); };
  }
  // 应用当前赛道主题（天气 / 背景 / 远山），并同步给所有联动模块。
  if (envManager) {
    if (THEME.background) envManager.setBackground(THEME.background);
    if (THEME.weather) envManager.setWeather(THEME.weather);
  }

  // 赛道元信息写入 HUD / 结算 / 文档标题 / 主题色
  function paintTrackMeta() {
    const setText = (id, text) => { const node = document.getElementById(id); if (node) node.textContent = text; };
    const name = TRACK.name || 'APEX OVERFLOW';
    setText('hudTrackRegion', `${TRACK.region || 'STAGE'} · ${TRACK.feature || 'OFF-ROAD'}`);
    setText('hudTrackName', name);
    setText('clusterTrackName', name);
    setText('resultTrackName', name);
    document.title = `${name} · APEX OVERFLOW`;
    document.body.dataset.track = TRACK.id;
    const accent = THEME.accent || TRACK.accent || '#0a84ff';
    document.documentElement.style.setProperty('--track-accent', accent);
  }
  paintTrackMeta();

  let started = false;
  const beginGame = () => {
    if (started) return;
    started = true;
    intro.skip(); // 点击开始立刻结束运镜，交棒追尾相机
    audio.start();
    hud.startGame();
    scoring.start();
    health?.update();
  };
  const lobby = initLobby({ onStart: beginGame });
  setupShellControls();
  let shiftPressed = false;
  window.addEventListener('keydown', (e) => {
    // Shift 氮气触发（上升沿）
    if (e.code === 'ShiftLeft' || e.code === 'ShiftRight') { e.preventDefault(); shiftPressed = true; }
  });
  window.addEventListener('keyup', (e) => {
    if (e.code === 'ShiftLeft' || e.code === 'ShiftRight') shiftPressed = false;
  });
  document.getElementById('restartBtn').addEventListener('click', () => {
    vehicle.reset(spawn(), START.yaw, true); // 重开补满油
    stuck.reset(stuck.cfg.graceAfterReset);
    abilities?.reset?.();
    health?.resetPeaks();
    scoring.reset();
    hud.restart();
    scoring.start();
    audio.start();
    started = true;
  });

  window.addEventListener('resize', () => {
    camera.aspect = window.innerWidth / window.innerHeight;
    camera.updateProjectionMatrix();
    renderer.setSize(window.innerWidth, window.innerHeight);
    fx.resize(window.innerWidth, window.innerHeight);
    effects.resize();
    minimap?.resize();
  });

  let last = performance.now(), acc = 0, elapsed = 0;
  // 尺寸守护：boot 是 async 的，若窗口尺寸在 boot 期间发生变化，resize 事件可能错过，
  // 导致画布比窗口小一圈（右侧/底部露黑边）。每帧核对一次，变化时才真正 resize。
  let lastW = 0, lastH = 0;
  function fitToWindow() {
    const w = window.innerWidth, h = window.innerHeight;
    if (w === lastW && h === lastH) return;
    lastW = w; lastH = h;
    camera.aspect = w / h;
    camera.updateProjectionMatrix();
    renderer.setSize(w, h);
    fx.resize(w, h);
    minimap?.resize();
  }
  function frame(now) {
    requestAnimationFrame(frame);
    fitToWindow();
    const dt = Math.min(0.05, (now - last) / 1000);
    last = now; elapsed += dt;
    health.sampleFrame(dt);

    const controls = input.sample(dt, vehicle.grounded);
    vehicle._lastControls = controls;
    // 技能系统每帧推进（写 vehicle.boost，供 vehicle.step 读取施加推力）
    abilities?.update(dt, controls);
    // Shift 触发氮气（按一下触发一次）
    if (shiftPressed && abilities) { abilities.consumeTrigger(); shiftPressed = false; }

    acc += dt;
    let steps = 0;
    while (acc >= FIXED_DT && steps < 8) {
      vehicle.step(FIXED_DT, controls);
      world.step();
      acc -= FIXED_DT; steps++;
    }
    if (acc > FIXED_DT * 8) acc = 0;

    // 严重出界自动复位：防止玩家冲出赛道后卡死（可玩版容错）
    const vp = vehicle.position;
    const worldLimit = Math.max(50, terrain.half - 1.5);
    const fellOff = vp.y < -8 || Math.abs(vp.x) > worldLimit || Math.abs(vp.z) > worldLimit;
    if (fellOff || scoring.offTrackTime > 3.5) {
      resetToCheckpoint(['车辆复位 RESET', '已返回最近检查点']);
    } else if (!(started && scoring.running && !scoring.finished)) {
      stuckResetIn = 0; // 未开始 / 已完赛：不检测，也不保留待执行的卡住复位
    } else {
      // 已判定卡住：等提示展示完再自动退出重来；倒计时内车辆自己脱困（挪出 1.5m）就取消
      if (stuckResetIn > 0) {
        stuckResetIn -= dt;
        if (Math.hypot(vp.x - stuckFromX, vp.z - stuckFromZ) > 1.5) stuckResetIn = 0;
        else if (stuckResetIn <= 0) resetToCheckpoint(); // 复位已重置检测器宽限期，本帧不会再判卡
      }
      // 动态卡住检测：踩油门却不走 / 翻覆 / 原地空转 → 弹提示 + 自动退出重来（回到最近检查点）
      if (stuckResetIn <= 0) {
        // 车体 up 向量的 Y 分量：旋转矩阵 m11 = 1 − 2(x² + z²)（零分配，逐帧调用无 GC 压力）
        const br = vehicle.body.rotation();
        const upY = 1 - 2 * (br.x * br.x + br.z * br.z);
        const hit = stuck.update(dt, {
          x: vp.x, y: vp.y, z: vp.z,
          speedKmh: vehicle.speedKmh,
          throttle: controls.throttle, brake: controls.brake, reverse: vehicle.reverse,
          upY, grounded: vehicle.grounded,
        });
        if (hit) {
          stuckResetIn = STUCK_RESET_DELAY;
          stuckFromX = vp.x; stuckFromZ = vp.z;
          hud.showToast(hit.title, hit.sub, true); // 先提示原因，STUCK_RESET_DELAY 秒后自动复位
        }
      }
    }
    if (input.consumeReset()) {
      resetToCheckpoint(['手动复位 RESET', '已返回最近检查点']);
    }
    if (input.consumeCamera()) chase.toggle();

    car.sync(vehicle);
    effects.update(dt);
    terrain.update(elapsed);
    scoring.update(dt);
    hud.update(dt, vehicle, scoring);
    hudFx.update(dt);
    terrainMat?.update(dt);
    minimap?.update(dt, vehicle, scoring);
    mountains?.update(dt, camera.position);
    vegetation?.update(dt, camera.position);
    trackDressing?.update(dt, camera.position);
    crowd?.update(dt, camera.position);
    envManager?.update(dt, camera.position);
    // 大世界阴影跟随：Environment 每帧会把主光重置到原点方向，这里再把主光与阴影相机
    // 平移到车辆所在区域（方向不变），保证 960–1080m 赛道任意位置都有完整车影/树影。
    {
      const gy = terrain.heightOnMesh(vp.x, vp.z);
      sun.target.position.set(vp.x, gy, vp.z);
      sun.target.updateMatrixWorld();
      sun.position.set(vp.x + SUN_DIR.x * 200, gy + SUN_DIR.y * 200, vp.z + SUN_DIR.z * 200);
    }
    sceneIntegration?.update(dt, vehicle.position, camera.position);
    cloudSky?.update(dt, camera.position);
    ambientFX?.update(dt);
    if (started) chase.update(dt);
    else intro.update(dt); // 开场运镜：缓缓推进到起点的车
    audio.update(vehicle);
    grade.update(dt);
    fx.render(dt, vehicle);
  }
  requestAnimationFrame(frame);
  // 所有资源（GLB / HDR / PMREM）都已就绪，开始渲染后再收起加载提示
  const l = document.getElementById('loading');
  if (l) { l.style.opacity = '0'; l.style.transition = 'opacity .35s'; setTimeout(() => { l.style.display = 'none'; }, 380); }

  window.__game = { RAPIER, world, scene, renderer, camera, terrain, vehicle, car, hud, scoring,
    chase, input, minimap, envManager, mountains, vegetation, fx, audio, abilities, vehicleConfig: null,
    groundCover, ambientFX,
    stuck, resetToCheckpoint, checkpointResetPose, STUCK_RESET_DELAY,
    track: TRACK, activeTrack: TRACK, trackSummary: trackSummary(TRACK),
    health, lobby, weatherPanel, hudFx, sun,
    get tuning() { return weatherPanel?.getTune?.() || tuning; },
    applyTuning: (next) => weatherPanel?.applyTune?.(next) || applyTune(next, { vehicle, abilities }),
    applyTunePreset: (id) => weatherPanel?.applyPreset?.(id) || null,
    bestTune: BEST_TUNE,
    get started() { return started; } };

  // 供自动化验收与桌面桥读取的只读摘要（不替代 window.__game）
  window.__apexReady = true;
}

boot().catch((err) => {
  console.error('BOOT FAILED', err);
  const el = document.getElementById('loading');
  el.textContent = '启动失败：' + err.message;
});
