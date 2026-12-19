import * as THREE from 'three';

/**
 * 方案 B —— 真 3D 体积云 raymarching（屏幕天空球）
 * ============================================================================
 * 算法移植自 MIT 开源项目 ProfRino/tideline 的体积云内核（src/tideline.js 的
 * skyFragment），并参考 leoawen/volumetric-clouds、Guerrilla Games
 * "Nubis, Evolved" 的 envelope erosion 思路。查证链接见 docs/CLOUD_B.md。
 *
 * 核心（全部程序化，零外部资源）：
 *   1. 云层 slab：ray-slab 求交，只在 CLOUD_BASE..CLOUD_TOP 内步进；
 *   2. 密度场 cloudField：2D coverage fbm + 高度梯度 + 真 3D value-noise 形态
 *      调制 + 3D fbm erosion（避免视线方向的条纹伪影）；
 *   3. 光照：朝太阳的短自阴影探针 + 多段长邻居探针 -> Beer-Lambert 透射；
 *      Beer-Powder 让云边缘亮、云芯暗；双叶 Henyey-Greenstein 产生银边；
 *   4. front-to-back 合成 + 抖动消除条带 + 提前退出。
 *
 * PostFX 兼容（P0 防线）：
 *   - ShaderMaterial 输出【线性 HDR】，绝不 include <tonemapping_fragment> /
 *     <colorspace_fragment>，material.toneMapped = false。
 *   - 全屏唯一一次 ACES 由 PostFX 末尾的 OutputPass 完成，避免"纯深灰"双重映射。
 *   - 天空/云色板直接镜像 Environment.js 的 WEATHERS（用 THREE.Color 传入即
 *     为线性值），因此与 SkyMountains 的 3D 灰蓝雪山色调天然统一。
 *
 * 用法：
 *   const clouds = createVolumetricClouds(scene, renderer, { weather: 'clear' });
 *   scene.add(clouds.mesh);
 *   clouds.setWeather('sunset');
 *   clouds.update(dt, camera.position);
 *   clouds.dispose();
 */

// 与 Environment.js 的 WEATHERS 完全对应的色板/太阳方向（保证色调统一）。
// sunDir 与 Environment.js 一致，为世界空间方向数组 [x,y,z]。
const PRESETS = {
  clear: {
    cover: 0.58, wind: 1.0,
    skyTop: 0x1b5aa0, skyMid: 0x5b9fd4, skyHorizon: 0xd3e3ee, fog: 0xbcd0dc,
    sunDir: [-95, 72, 40], sun: 0xffd9a0, sunPower: 2.45,
    ambient: 0xcfe4ff, ambientPower: 0.46, cloudTint: 0xffffff, haze: 0.42,
  },
  sunset: {
    cover: 0.62, wind: 1.4,
    skyTop: 0x241f4a, skyMid: 0x9c4a5e, skyHorizon: 0xff9a56, fog: 0xcf8256,
    sunDir: [-120, 24, 30], sun: 0xff9a5a, sunPower: 2.35,
    ambient: 0x6a5a86, ambientPower: 0.38, cloudTint: 0xffb98a, haze: 0.34,
  },
  overcast: {
    cover: 0.88, wind: 0.7,
    skyTop: 0x7c8794, skyMid: 0xa4adb7, skyHorizon: 0xc6ccd2, fog: 0xb8bec4,
    sunDir: [-40, 110, 20], sun: 0xd6dbe0, sunPower: 0.72,
    ambient: 0xc4cbd2, ambientPower: 0.64, cloudTint: 0xc9ced4, haze: 0.56,
  },
  fog: {
    cover: 0.72, wind: 0.4,
    skyTop: 0xa6abae, skyMid: 0xc0c4c6, skyHorizon: 0xd6d8d8, fog: 0xcfd1cf,
    sunDir: [-30, 92, 60], sun: 0xdedfd9, sunPower: 0.52,
    ambient: 0xd0d2d0, ambientPower: 0.72, cloudTint: 0xd8dad8, haze: 0.78,
  },
  night: {
    cover: 0.54, wind: 0.9,
    skyTop: 0x04081b, skyMid: 0x0c1a38, skyHorizon: 0x20304e, fog: 0x121a2c,
    sunDir: [-60, 92, 50], sun: 0x9fb8e8, sunPower: 0.44,
    ambient: 0x1a2a4a, ambientPower: 0.26, cloudTint: 0x7f92b8, haze: 0.30,
  },
};

// 质量档：主步进 × 光源步进。GLSL 循环上界用 define 注入（GLSL ES 1.00 要求常量）。
const QUALITY = {
  high: { steps: 14, lightSteps: 5 },
  medium: { steps: 10, lightSteps: 4 },
  low: { steps: 8, lightSteps: 3 },
};

const vertexShader = /* glsl */ `
  varying vec3 vWorldDir;
  void main() {
    // w = 0：只取旋转/缩放，剔除随相机平移带来的位移，得到纯方向。
    vWorldDir = normalize((modelMatrix * vec4(position, 0.0)).xyz);
    gl_Position = projectionMatrix * modelViewMatrix * vec4(position, 1.0);
  }
`;

const fragmentShader = /* glsl */ `
  precision highp float;

  varying vec3 vWorldDir;

  uniform vec3  uSkyTop;
  uniform vec3  uSkyMid;
  uniform vec3  uSkyHorizon;
  uniform vec3  uFog;
  uniform vec3  uSunDir;
  uniform vec3  uSunColor;
  uniform float uSunPower;
  uniform vec3  uAmbientColor;
  uniform float uAmbientPower;
  uniform vec3  uCloudLow;
  uniform vec3  uCloudHigh;
  uniform float uCover;
  uniform vec2  uWindDrift;
  uniform float uScale;
  uniform float uHaze;

  #ifndef CLOUD_STEPS
  #define CLOUD_STEPS 14
  #endif
  #ifndef LIGHT_STEPS
  #define LIGHT_STEPS 5
  #endif

  const float CLOUD_BASE = 620.0;
  const float CLOUD_TOP  = 1500.0;

  // ---------- 确定性哈希 / 程序化 value noise（无外部纹理） ----------
  float hash12(vec2 p) {
    vec3 p3 = fract(vec3(p.xyx) * 0.1031);
    p3 += dot(p3, p3.yzx + 33.33);
    return fract((p3.x + p3.y) * p3.z);
  }
  float hash13(vec3 p3) {
    p3 = fract(p3 * 0.1031);
    p3 += dot(p3, p3.zyx + 31.32);
    return fract((p3.x + p3.y) * p3.z);
  }
  float vnoise2(vec2 p) {
    vec2 i = floor(p), f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    return mix(mix(hash12(i), hash12(i + vec2(1.0, 0.0)), f.x),
               mix(hash12(i + vec2(0.0, 1.0)), hash12(i + vec2(1.0, 1.0)), f.x), f.y);
  }
  float vnoise3(vec3 p) {
    vec3 i = floor(p), f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    return mix(
      mix(mix(hash13(i),                    hash13(i + vec3(1.0, 0.0, 0.0)), f.x),
          mix(hash13(i + vec3(0.0, 1.0, 0.0)), hash13(i + vec3(1.0, 1.0, 0.0)), f.x), f.y),
      mix(mix(hash13(i + vec3(0.0, 0.0, 1.0)), hash13(i + vec3(1.0, 0.0, 1.0)), f.x),
          mix(hash13(i + vec3(0.0, 1.0, 1.0)), hash13(i + vec3(1.0, 1.0, 1.0)), f.x), f.y),
      f.z);
  }
  // 3-octave coverage 噪声（分离出的计算更省，专供 raymarch 内使用）
  float cloudFbm(vec2 p) {
    float v = vnoise2(p) * 0.52;
    p = p * 2.11 + vec2(13.7, 7.3);
    v += vnoise2(p) * 0.28;
    p = p * 2.11 + vec2(13.7, 7.3);
    return v + vnoise2(p) * 0.20;
  }
  float fbm3(vec3 p) {
    return vnoise3(p) * 0.62 + vnoise3(p * 2.73 + 11.3) * 0.38;
  }

  // ---------- 云密度场（tideline cloudMass / cloudField 移植） ----------
  // 粗尺度 mass，仅用于光照探针（省掉昂贵的 3D erosion）。
  float cloudMass(vec3 pos, vec2 wind, float covLo) {
    float y01 = clamp((pos.y - CLOUD_BASE) / (CLOUD_TOP - CLOUD_BASE), 0.0, 1.0);
    vec2 cuv = pos.xz * 0.00042 * uScale + wind * 0.001;
    float mass = smoothstep(covLo, covLo + 0.42, cloudFbm(cuv));
    float prof = smoothstep(0.0, 0.08, y01) * (1.0 - smoothstep(0.35 + mass * 0.45, 1.0, y01));
    return mass * prof;
  }
  // 精细密度：coverage × 高度梯度 × 真 3D 调制，再经 3D fbm erosion 雕刻。
  float cloudField(vec3 pos, vec2 wind, float covLo) {
    float y01 = clamp((pos.y - CLOUD_BASE) / (CLOUD_TOP - CLOUD_BASE), 0.0, 1.0);
    if (y01 <= 0.0 || y01 >= 1.0) return 0.0;
    vec2 cuv = pos.xz * 0.00042 * uScale + wind * 0.001;
    float mass = smoothstep(covLo, covLo + 0.42, cloudFbm(cuv));
    if (mass < 0.015) return 0.0;                 // 空域：跳过昂贵的 3D 计算
    float m3 = vnoise3(vec3(pos.x + wind.x * 2.4, pos.y * 1.45, pos.z + wind.y * 2.4) * 0.0011);
    mass *= 0.58 + 0.62 * m3;                     // 真 3D 形态，杜绝条纹伪影
    float prof = smoothstep(0.0, 0.08, y01) * (1.0 - smoothstep(0.22 + mass * 0.62, 1.0, y01));
    float shape = mass * prof;
    if (shape < 0.01) return 0.0;
    float eroAmp = 0.62 * (1.0 + (1.0 - covLo) * 0.55);
    float ero = fbm3(vec3(pos.x + wind.x * 2.4, pos.y * 1.6, pos.z + wind.y * 2.4) * 0.0023);
    float d = clamp((shape - (ero - 0.38) * eroAmp * (1.15 - shape)) * 1.7 - 0.22, 0.0, 1.0);
    return d * smoothstep(0.04, 0.3, mass);
  }

  // Henyey-Greenstein 相函数（双叶构造银边）
  float hg(float g, float mu) {
    float gg = g * g;
    return (1.0 - gg) / pow(max(1.0 + gg - 2.0 * g * mu, 1e-4), 1.5);
  }

  // 与 Environment.js / SkyMountains 同色板的天空渐变（线性输出，交 OutputPass tonemap）
  vec3 skyGradient(vec3 dir) {
    float y = clamp(dir.y, -1.0, 1.0);
    vec3 c;
    if (y >= 0.0) {
      float t = pow(y, 0.55);
      c = mix(uSkyHorizon, uSkyMid, smoothstep(0.0, 0.35, t));
      c = mix(c, uSkyTop, smoothstep(0.25, 1.0, t));
    } else {
      c = mix(uSkyHorizon, uFog, smoothstep(0.0, 0.28, -y));
    }
    // 地平线雾带：云与远山共用同一 fog 色，消除"脱节"
    float hz = exp(-pow(y * 8.0, 2.0));
    c = mix(c, uFog, hz * uHaze * 0.5);
    // 太阳圆盘 + 柔和光晕（银边的视觉锚点）
    float mu = max(dot(dir, uSunDir), 0.0);
    c += uSunColor * pow(mu, 220.0) * uSunPower * 0.30;
    c += uSunColor * pow(mu, 12.0) * 0.055 * uSunPower;
    return c;
  }

  void main() {
    vec3 dir = normalize(vWorldDir);
    vec3 sky = skyGradient(dir);

    if (dir.y > 0.02 && uCover > 0.02) {
      vec3 ro = cameraPosition;
      float invY = 1.0 / max(dir.y, 0.05);
      float t0 = (CLOUD_BASE - ro.y) * invY;
      float t1 = (CLOUD_TOP  - ro.y) * invY;
      t1 = min(t1, t0 + 6400.0);
      t0 = max(t0, 0.0);
      if (t1 > t0) {
        float dt = (t1 - t0) / float(CLOUD_STEPS);
        float jitter = hash12(gl_FragCoord.xy * 1.37); // 静态抖动，不随时间爬行
        float t = t0 + dt * jitter;

        float transmittance = 1.0;
        vec3 scattered = vec3(0.0);

        float covLo = 1.0 - uCover * 0.88;
        float muSun = dot(dir, uSunDir);
        // 强前向叶(g=0.62)主导银边 + 弱后向叶(g=-0.18)
        float phase = mix(hg(-0.18, muSun), hg(0.62, muSun), 0.62) * 0.3;
        float lt = 130.0 / clamp(uSunDir.y + 0.2, 0.35, 1.0); // 低阳角拉长探针

        for (int i = 0; i < CLOUD_STEPS; i++) {
          vec3 pos = ro + dir * t;
          float dens = cloudField(pos, uWindDrift, covLo);
          if (dens > 0.004) {
            // 短探针 = 自身背光面自阴影；长探针 = 邻居云体遮蔽
            float shadow = cloudField(pos + uSunDir * 45.0, uWindDrift, covLo) * 1.4;
            for (int j = 1; j <= LIGHT_STEPS; j++) {
              shadow += cloudMass(pos + uSunDir * lt * float(j), uWindDrift, covLo) * 0.55;
            }
            float sunLight = exp(-shadow * 2.2);          // Beer-Lambert
            float powder = 1.0 - exp(-dens * 3.5);        // Beer-Powder
            float y01 = clamp((pos.y - CLOUD_BASE) / (CLOUD_TOP - CLOUD_BASE), 0.0, 1.0);
            // 云底冷灰蓝 -> 云顶暖白；低仰角向雾色过渡，与远山统一
            vec3 albedo = mix(uCloudLow, uCloudHigh, smoothstep(0.0, 1.0, y01));
            albedo = mix(uFog, albedo, smoothstep(0.02, 0.30, dir.y));
            vec3 lit = albedo * (
                uSunColor * uSunPower * sunLight * phase * mix(1.0, powder, 0.55)
              + uAmbientColor * uAmbientPower * (0.42 + 0.58 * y01)
            );
            float op = 1.0 - exp(-dens * dt * 0.012);      // 单步不透明度
            scattered += lit * op * transmittance;
            transmittance *= 1.0 - op;
            if (transmittance < 0.015) break;             // 提前退出
          }
          t += dt;
        }

        float cloudFade = smoothstep(0.02, 0.13, dir.y);  // 地平线交给雾/远山
        float cloudAmount = (1.0 - transmittance) * cloudFade;
        float fringe = smoothstep(0.015, 0.12, cloudAmount); // 抹掉薄边抖动噪点
        cloudAmount *= fringe;
        sky = sky * (1.0 - cloudAmount) + scattered * cloudFade * fringe;
      }
    }

    gl_FragColor = vec4(sky, 1.0); // 线性 HDR；无 tonemapping/colorspace include
  }
`;

/**
 * 创建真 3D 体积云天空。
 * @param {THREE.Scene} scene
 * @param {THREE.WebGLRenderer} renderer
 * @param {object} opts  { weather, quality:'high'|'medium'|'low', scale }
 * @returns {{setWeather:Function, setQuality:Function, update:Function, dispose:Function, mesh:THREE.Mesh}}
 */
export function createVolumetricClouds(scene, renderer, opts = {}) {
  const startWeather = PRESETS[opts.weather] ? opts.weather : 'clear';
  const startQuality = QUALITY[opts.quality] ? opts.quality : 'high';

  // --- 由预设派生 uniform 初值（THREE.Color 自动 sRGB->线性，与远山一致） ---
  const base = PRESETS[startWeather];
  const sunDir0 = new THREE.Vector3(...base.sunDir).normalize();
  const cloudColors = deriveCloudColors(base);

  const uniforms = {
    uSkyTop: { value: new THREE.Color(base.skyTop) },
    uSkyMid: { value: new THREE.Color(base.skyMid) },
    uSkyHorizon: { value: new THREE.Color(base.skyHorizon) },
    uFog: { value: new THREE.Color(base.fog) },
    uSunDir: { value: sunDir0.clone() },
    uSunColor: { value: new THREE.Color(base.sun) },
    uSunPower: { value: base.sunPower },
    uAmbientColor: { value: new THREE.Color(base.ambient) },
    uAmbientPower: { value: base.ambientPower },
    uCloudLow: { value: cloudColors.low },
    uCloudHigh: { value: cloudColors.high },
    uCover: { value: base.cover },
    uWindDrift: { value: new THREE.Vector2(0, 0) },
    uScale: { value: opts.scale ?? 2.0 },
    uHaze: { value: base.haze },
  };

  const material = new THREE.ShaderMaterial({
    uniforms,
    vertexShader,
    fragmentShader,
    side: THREE.BackSide,
    depthWrite: false,
    depthTest: false,
    fog: false,
    toneMapped: false, // 线性输出；ACES 唯一由 OutputPass 完成
    defines: {
      CLOUD_STEPS: QUALITY[startQuality].steps,
      LIGHT_STEPS: QUALITY[startQuality].lightSteps,
    },
  });

  // radius 760 = Environment.js 天空球半径；far=1200 内，且随相机平移。
  const mesh = new THREE.Mesh(new THREE.SphereGeometry(760, 48, 32), material);
  mesh.frustumCulled = false;
  // -99：晚于 Environment 天空球(-100)、早于远山(-97)，确保云不被旧天空覆盖、
  // 又始终位于 3D 雪山之后。
  mesh.renderOrder = -99;
  mesh.name = 'CloudVolumetricSky';
  scene.add(mesh);

  // --- 平滑过渡目标（与 Environment 的 lerp 天气切换保持一致） ---
  let weatherId = startWeather;
  let quality = startQuality;
  let windSpeed = base.wind;
  const target = {
    skyTop: new THREE.Color(base.skyTop),
    skyMid: new THREE.Color(base.skyMid),
    skyHorizon: new THREE.Color(base.skyHorizon),
    fog: new THREE.Color(base.fog),
    sunDir: sunDir0.clone(),
    sun: new THREE.Color(base.sun),
    ambient: new THREE.Color(base.ambient),
    cloudLow: cloudColors.low.clone(),
    cloudHigh: cloudColors.high.clone(),
    sunPower: base.sunPower,
    ambientPower: base.ambientPower,
    cover: base.cover,
    haze: base.haze,
    wind: base.wind,
  };

  function setWeather(id) {
    const p = PRESETS[id] || PRESETS.clear;
    weatherId = PRESETS[id] ? id : 'clear';
    target.skyTop.set(p.skyTop);
    target.skyMid.set(p.skyMid);
    target.skyHorizon.set(p.skyHorizon);
    target.fog.set(p.fog);
    target.sunDir.set(...p.sunDir).normalize();
    target.sun.set(p.sun);
    target.ambient.set(p.ambient);
    const cc = deriveCloudColors(p);
    target.cloudLow.copy(cc.low);
    target.cloudHigh.copy(cc.high);
    target.sunPower = p.sunPower;
    target.ambientPower = p.ambientPower;
    target.cover = p.cover;
    target.haze = p.haze;
    target.wind = p.wind;
  }

  function setQuality(level) {
    if (!QUALITY[level]) return;
    quality = level;
    material.defines.CLOUD_STEPS = QUALITY[level].steps;
    material.defines.LIGHT_STEPS = QUALITY[level].lightSteps;
    material.needsUpdate = true;
  }

  function update(dt, cameraPos) {
    const d = Math.min(Math.max(dt || 0, 0), 0.1);
    const k = 1 - Math.exp(-d * 2.2); // ~0.45s 平滑跟随
    uniforms.uSkyTop.value.lerp(target.skyTop, k);
    uniforms.uSkyMid.value.lerp(target.skyMid, k);
    uniforms.uSkyHorizon.value.lerp(target.skyHorizon, k);
    uniforms.uFog.value.lerp(target.fog, k);
    uniforms.uSunDir.value.lerp(target.sunDir, k).normalize();
    uniforms.uSunColor.value.lerp(target.sun, k);
    uniforms.uAmbientColor.value.lerp(target.ambient, k);
    uniforms.uCloudLow.value.lerp(target.cloudLow, k);
    uniforms.uCloudHigh.value.lerp(target.cloudHigh, k);
    uniforms.uSunPower.value += (target.sunPower - uniforms.uSunPower.value) * k;
    uniforms.uAmbientPower.value += (target.ambientPower - uniforms.uAmbientPower.value) * k;
    uniforms.uCover.value += (target.cover - uniforms.uCover.value) * k;
    uniforms.uHaze.value += (target.haze - uniforms.uHaze.value) * k;
    windSpeed += (target.wind - windSpeed) * k;

    // 独立累积风漂移：避免 windSpeed 变化时"时间×速度"造成云瞬间跳位
    const drift = uniforms.uWindDrift.value;
    drift.x += d * 4.5 * windSpeed;
    drift.y += d * 4.5 * 0.35 * windSpeed;

    if (cameraPos && cameraPos.isVector3) mesh.position.copy(cameraPos);
  }

  function dispose() {
    scene.remove(mesh);
    mesh.geometry.dispose();
    material.dispose();
  }

  return {
    setWeather,
    setQuality,
    update,
    dispose,
    mesh,
    get weather() { return weatherId; },
    get quality() { return quality; },
  };
}

// 云底：冷灰蓝（tint 混雾色后压暗）；云顶：暖白（tint 混日光后提亮）。
// 与远山"底冷顶暖 + 地平线雾色"的观感保持一致。
function deriveCloudColors(p) {
  const tint = new THREE.Color(p.cloudTint);
  const fog = new THREE.Color(p.fog);
  const sun = new THREE.Color(p.sun);
  const low = tint.clone().lerp(fog, 0.45).multiplyScalar(0.52);
  const high = tint.clone().lerp(sun, 0.26).multiplyScalar(1.06);
  return { low, high };
}

export default createVolumetricClouds;
