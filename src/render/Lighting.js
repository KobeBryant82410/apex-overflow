import * as THREE from 'three';

// 程序化 equirect 天空背景（兜底）：即便天空穹顶 / HDRI 因任何原因未渲染，
// scene.background 也保证抬头能看到渐变天空。CanvasTexture 无外部资源。
function makeSkyBackground(fogColor) {
  const w = 512, h = 256;
  const c = document.createElement('canvas');
  c.width = w; c.height = h;
  const ctx = c.getContext('2d');
  const g = ctx.createLinearGradient(0, 0, 0, h);
  g.addColorStop(0.0, '#1e5b9e');   // 天顶
  g.addColorStop(0.38, '#7fb6dd');
  g.addColorStop(0.50, '#c8dfe9');  // 地平线附近
  g.addColorStop(0.56, '#' + new THREE.Color(fogColor).getHexString()); // 与雾衔接
  g.addColorStop(1.0, '#6f6250');   // 地平线以下：远景大地
  ctx.fillStyle = g; ctx.fillRect(0, 0, w, h);
  const tex = new THREE.CanvasTexture(c);
  tex.mapping = THREE.EquirectangularReflectionMapping;
  tex.colorSpace = THREE.SRGBColorSpace;
  return tex;
}

/**
 * 高质量越野日光（Atmosphere 版）—— 暖金主光 + 冷色天光补色 + 反向冷填充。
 *
 * 光影层次的关键点（Environment.js 每帧仍会按天气覆盖主光/半球光的颜色与强度，
 * 这里主要把握"光源质量"：阴影软硬、阴影深浅、相机覆盖、填充方位）：
 *   - 主光：暖金 0xffdcae，约 3.05；阴影用 3072 贴图覆盖 ±170m 整条赛道，
 *     接触阴影更干净（2048 在 340m 跨度上 texel≈0.17m，树影/车影会发块）。
 *   - 阴影不发死黑：sun.shadow.intensity = 0.9 —— 被遮挡处仍保留约 10% 直射光，
 *     配合半球天光与抬黑调色，暗部有层次而不是纯黑剪影。
 *   - 半球光：冷天光 0xbdd6f5 + 暖地面反弹 0x5c4c3c，强度 1.0，让背光面带天光冷色。
 *   - 反向填充：冷蓝 0x9fc0f0 @0.3，从主光对侧托起暗面体积感（不投影）。
 *   - 雾：默认只留很淡一层（0.0005）；距离感由 PostFX AtmospherePass 按深度完成。
 *
 * 用法：const { sun, hemi, fill } = setupLighting(scene);
 */
export function setupLighting(scene, opts = {}) {
  const {
    sunColor = 0xffdcae,
    sunIntensity = 3.05,
    sunPos = [82.7, 111.9, 56.3],  // 与 clear 天气可见太阳一致（仰角≈48°，之后由 Environment 覆盖）
    skyColor = 0xbdd6f5,
    groundColor = 0x5c4c3c,
    hemiIntensity = 1.0,
    fillColor = 0x9fc0f0,
    fillIntensity = 0.30,
    fillPos = [70, 55, -85],
    fogColor = 0xa9b6c6,
    fogDensity = 0.0005,
    environmentIntensity = 0.55,
    shadowExtent = 170,            // 覆盖 x[-92,88] z[-150,160] 的整条赛道
    shadowMapSize = 3072,
    shadowIntensity = 0.9,         // 阴影保留少量直射光 → 不死黑
  } = opts;

  // 天空背景兜底（equirect）；雾色与之在地平线处衔接。
  scene.background = makeSkyBackground(fogColor);
  scene.fog = new THREE.FogExp2(fogColor, fogDensity);
  // 尊重外部已显式设置的 environmentIntensity，避免两处打架。
  if ('environmentIntensity' in scene && scene.environmentIntensity === 1) {
    scene.environmentIntensity = environmentIntensity;
  }

  // 半球光：冷色天空 + 暖色地面反弹。
  const hemi = new THREE.HemisphereLight(skyColor, groundColor, hemiIntensity);
  scene.add(hemi);

  // 主光：暖色日光，覆盖整条赛道。
  const sun = new THREE.DirectionalLight(sunColor, sunIntensity);
  sun.position.set(sunPos[0], sunPos[1], sunPos[2]);
  sun.castShadow = true;
  sun.shadow.mapSize.set(shadowMapSize, shadowMapSize);
  const cam = sun.shadow.camera;
  cam.left = -shadowExtent; cam.right = shadowExtent;
  cam.top = shadowExtent; cam.bottom = -shadowExtent;
  cam.near = 1; cam.far = 460;
  cam.updateProjectionMatrix();
  sun.shadow.bias = -0.00035;
  sun.shadow.normalBias = 0.028;
  sun.shadow.radius = 3.0;       // 软阴影（VSM/PCF 生效；PCFSoft 下无副作用）
  if ('intensity' in sun.shadow) sun.shadow.intensity = shadowIntensity;
  scene.add(sun);
  scene.add(sun.target);

  // 反向冷色填充：提亮阴影面，不投影。
  const fill = new THREE.DirectionalLight(fillColor, fillIntensity);
  fill.position.set(fillPos[0], fillPos[1], fillPos[2]);
  scene.add(fill);

  return { sun, hemi, fill };
}
