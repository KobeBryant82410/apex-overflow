import * as THREE from 'three';

/**
 * 云方案 A —— three.js 官方 Sky.js 移植（Preetham + 内置 fbm 云）
 * ===================================================================
 * 原汁原味的官方 SOTA：Preetham 1999 解析大气散射 + Kasten-Young 光程 +
 * Henyey-Greenstein 相函数 + three.js master 新版 sinless-hash fbm 程序化云。
 *
 * 【为什么自带 shader 而不是直接 import three/addons/objects/Sky.js】
 * 项目锁定 three@0.180.0，其自带 Sky.js **不含云**（uniform 只有
 * turbidity/rayleigh/mieCoefficient/mieDirectionalG/sunPosition/up，无 cloud*）。
 * 云是从 three.js master 才加入的官方新特性。这里逐字移植 master 分支
 * examples/jsm/objects/Sky.js 的 SkyShader（含 fbm 云），让 0.180.0 也能拿到
 * 官方原生、质量最高的云。唯一改动见下方【PostFX tonemap 冲突处理】。
 * 来源：https://github.com/mrdoob/three.js/blob/master/examples/jsm/objects/Sky.js
 *
 * 用法：
 *   const cloudSky = createCloudSky(scene, renderer, {});
 *   cloudSky.setWeather('sunset');
 *   // 每帧（main.js 的 update）：
 *   cloudSky.update(dt, camera.position);
 *   // 卸载：
 *   cloudSky.dispose();
 */

// ----------------------------------------------------------------------------
// 官方 Sky.SkyShader（master 版，内置 fbm 云）—— 逐字移植
// ----------------------------------------------------------------------------
const SkyCloudShader = {
  name: 'SkyShader',

  uniforms: {
    turbidity: { value: 2 },
    rayleigh: { value: 1 },
    mieCoefficient: { value: 0.005 },
    mieDirectionalG: { value: 0.8 },
    sunPosition: { value: new THREE.Vector3() },
    cloudScale: { value: 0.0002 },
    cloudSpeed: { value: 0.00002 },
    cloudCoverage: { value: 0.4 },
    cloudDensity: { value: 0.4 },
    cloudElevation: { value: 0.5 },
    showSunDisc: { value: 1 },
    time: { value: 0.0 },
  },

  vertexShader: /* glsl */`
    uniform vec3 sunPosition;
    uniform float rayleigh;
    uniform float turbidity;
    uniform float mieCoefficient;

    varying vec3 vWorldPosition;
    varying vec3 vSunDirection;
    varying float vSunfade;
    varying vec3 vBetaR;
    varying vec3 vBetaM;
    varying float vSunE;

    // constants for atmospheric scattering
    const float e = 2.71828182845904523536028747135266249775724709369995957;
    const float pi = 3.141592653589793238462643383279502884197169;

    // wavelength of used primaries, according to preetham
    const vec3 lambda = vec3( 680E-9, 550E-9, 450E-9 );
    // this pre-calculation replaces older TotalRayleigh(vec3 lambda) function:
    // (8.0 * pow(pi, 3.0) * pow(pow(n, 2.0) - 1.0, 2.0) * (6.0 + 3.0 * pn)) / (3.0 * N * pow(lambda, vec3(4.0)) * (6.0 - 7.0 * pn))
    const vec3 totalRayleigh = vec3( 5.804542996261093E-6, 1.3562911419845635E-5, 3.0265902468824876E-5 );

    // mie stuff
    const float v = 4.0;
    const vec3 K = vec3( 0.686, 0.678, 0.666 );
    const vec3 MieConst = vec3( 1.8399918514433978E14, 2.7798023919660528E14, 4.0790479543861094E14 );

    // earth shadow hack
    const float cutoffAngle = 1.6110731556870734;
    const float steepness = 1.5;
    const float EE = 1000.0;

    float sunIntensity( float zenithAngleCos ) {
      zenithAngleCos = clamp( zenithAngleCos, -1.0, 1.0 );
      return EE * max( 0.0, 1.0 - pow( e, -( ( cutoffAngle - acos( zenithAngleCos ) ) / steepness ) ) );
    }

    vec3 totalMie( float T ) {
      float c = ( 0.2 * T ) * 10E-18;
      return 0.434 * c * MieConst;
    }

    void main() {
      vec4 worldPosition = modelMatrix * vec4( position, 1.0 );
      vWorldPosition = worldPosition.xyz;

      gl_Position = projectionMatrix * modelViewMatrix * vec4( position, 1.0 );
      gl_Position.z = gl_Position.w; // set z to camera.far

      vSunDirection = normalize( sunPosition );
      vSunE = sunIntensity( vSunDirection.y );

      vSunfade = 1.0 - clamp( 1.0 - exp( ( sunPosition.y / 450000.0 ) ), 0.0, 1.0 );

      float rayleighCoefficient = rayleigh - ( 1.0 * ( 1.0 - vSunfade ) );
      vBetaR = totalRayleigh * rayleighCoefficient;
      vBetaM = totalMie( turbidity ) * mieCoefficient;
    }
  `,

  // 注意：末尾保留官方的 tonemapping/colorspace include 字符串，稍后在
  // createCloudSky() 里显式剥离（见【PostFX tonemap 冲突处理】）。
  fragmentShader: /* glsl */`
    varying vec3 vWorldPosition;
    varying vec3 vSunDirection;
    varying vec3 vBetaR;
    varying vec3 vBetaM;
    varying float vSunE;

    uniform float mieDirectionalG;
    uniform float cloudScale;
    uniform float cloudSpeed;
    uniform float cloudCoverage;
    uniform float cloudDensity;
    uniform float cloudElevation;
    uniform float showSunDisc;
    uniform float time;

    // gradient at a lattice corner; sinless hash so every GPU produces the same clouds
    vec2 gradient( vec2 i ) {
      vec3 p = fract( i.xyx * vec3( 0.1031, 0.1030, 0.0973 ) );
      p += dot( p, p.yzx + 33.33 );
      return fract( ( p.xx + p.yz ) * p.zy ) * 2.0 - 1.0;
    }

    // 2D gradient noise: isotropic lobes like Perlin at value-noise cost
    float noise( vec2 p ) {
      vec2 i = floor( p );
      vec2 f = fract( p );
      vec2 u = f * f * f * ( f * ( f * 6.0 - 15.0 ) + 10.0 ); // quintic fade
      float a = dot( gradient( i ), f );
      float b = dot( gradient( i + vec2( 1.0, 0.0 ) ), f - vec2( 1.0, 0.0 ) );
      float c = dot( gradient( i + vec2( 0.0, 1.0 ) ), f - vec2( 0.0, 1.0 ) );
      float d = dot( gradient( i + vec2( 1.0, 1.0 ) ), f - vec2( 1.0, 1.0 ) );
      return mix( mix( a, b, u.x ), mix( c, d, u.x ), u.y ) * 1.6; // ~[-1,1]
    }

    // fbm; per-octave drift makes clouds billow instead of scrolling as a rigid stamp
    float fbm( vec2 p, float drift ) {
      float result = 0.0;
      float amplitude = 1.0;
      for ( int i = 0; i < 4; i ++ ) {
        result += amplitude * noise( p );
        amplitude *= 0.5;
        p = p * 2.0 + drift;
      }
      return result;
    }

    // constants for atmospheric scattering
    const float pi = 3.141592653589793238462643383279502884197169;
    const float n = 1.0003; // refractive index of air
    const float N = 2.545E25; // number of molecules per unit volume for air at 288.15K and 1013mb
    const float rayleighZenithLength = 8.4E3;
    const float mieZenithLength = 1.25E3;
    const float sunAngularDiameterCos = 0.999956676946448443553574619906976478926848692873900859324;
    const float THREE_OVER_SIXTEENPI = 0.05968310365946075;
    const float ONE_OVER_FOURPI = 0.07957747154594767;

    float rayleighPhase( float cosTheta ) {
      return THREE_OVER_SIXTEENPI * ( 1.0 + pow( cosTheta, 2.0 ) );
    }

    float hgPhase( float cosTheta, float g ) {
      float g2 = pow( g, 2.0 );
      float inverse = 1.0 / pow( 1.0 - 2.0 * g * cosTheta + g2, 1.5 );
      return ONE_OVER_FOURPI * ( ( 1.0 - g2 ) * inverse );
    }

    void main() {
      vec3 direction = normalize( vWorldPosition - cameraPosition );

      // optical length (cutoff at 90 to avoid singularity)
      float zenithAngle = acos( max( 0.0, direction.y ) );
      float inverse = 1.0 / ( cos( zenithAngle ) + 0.15 * pow( 93.885 - ( ( zenithAngle * 180.0 ) / pi ), -1.253 ) );
      float sR = rayleighZenithLength * inverse;
      float sM = mieZenithLength * inverse;

      // combined extinction factor
      vec3 Fex = exp( -( vBetaR * sR + vBetaM * sM ) );

      // in scattering
      float cosTheta = dot( direction, vSunDirection );
      float rPhase = rayleighPhase( cosTheta * 0.5 + 0.5 );
      vec3 betaRTheta = vBetaR * rPhase;
      float mPhase = hgPhase( cosTheta, mieDirectionalG );
      vec3 betaMTheta = vBetaM * mPhase;

      vec3 Lin = pow( vSunE * ( ( betaRTheta + betaMTheta ) / ( vBetaR + vBetaM ) ) * ( 1.0 - Fex ), vec3( 1.5 ) );
      Lin *= mix( vec3( 1.0 ), pow( vSunE * ( ( betaRTheta + betaMTheta ) / ( vBetaR + vBetaM ) ) * Fex, vec3( 1.0 / 2.0 ) ), clamp( pow( 1.0 - vSunDirection.y, 5.0 ), 0.0, 1.0 ) );

      // nightsky
      float theta = acos( direction.y );
      float phi = atan( direction.z, direction.x );
      vec2 uv = vec2( phi, theta ) / vec2( 2.0 * pi, pi ) + vec2( 0.5, 0.0 );
      vec3 L0 = vec3( 0.1 ) * Fex;

      // composition + solar disc
      float sundisc = clamp( ( cosTheta - sunAngularDiameterCos ) * 50000.0, 0.0, 1.0 ) * showSunDisc;
      vec3 sundiscColor = ( 760.0 * sundisc ) * min( vSunE * Fex, 80.0 );
      vec3 texColor = ( Lin + L0 ) * 0.04 + sundiscColor + vec3( 0.0, 0.0003, 0.00075 );

      // ---- Clouds (official three.js master fbm clouds) ----
      if ( direction.y > 0.0 && cloudCoverage > 0.0 ) {
        float elevation = mix( 1.0, 0.1, cloudElevation );
        vec2 cloudUV = direction.xz / ( direction.y * elevation );
        cloudUV *= cloudScale;
        cloudUV += time * cloudSpeed;

        float evolve = time * cloudSpeed * 300.0;
        float cloudNoise = clamp( fbm( cloudUV * 1000.0, evolve ) * 0.7 + 0.5, 0.0, 1.0 );
        float region = noise( cloudUV * 300.0 ) * 0.37 + 0.5;
        float cov = clamp( cloudCoverage + ( region - 0.5 ) * 0.6, 0.0, 1.0 );

        float threshold = 1.0 - cov;
        float cloudMask = smoothstep( threshold, threshold + 0.3, cloudNoise );
        float horizonFade = smoothstep( 0.0, 0.03 + 0.06 * cloudElevation, direction.y );
        cloudMask *= horizonFade;

        float dayFactor = smoothstep( -0.08, 0.3, vSunDirection.y );
        vec3 sunColor = vSunE * Fex * 0.22 * 0.04;
        vec3 skyAmbient = Lin * 0.04 + vec3( 0.0, 0.0003, 0.00075 );

        float depth = max( 0.0, cloudNoise - threshold );
        float beer = exp( depth * -4.0 );
        float powder = 1.0 - beer * beer;
        float shade = mix( 0.45, 1.0, clamp( beer * powder * 2.6, 0.0, 1.0 ) );

        float silver = clamp( 0.51 / pow( 1.49 - cosTheta * 1.4, 1.5 ), 0.0, 3.0 );
        float edge = cloudMask * ( 1.0 - cloudMask ) * 4.0;
        vec3 cloudColor = skyAmbient + sunColor * shade;
        cloudColor += sunColor * silver * edge * 0.6;
        cloudColor *= max( dayFactor, 0.03 );

        float alpha = ( 1.0 - exp( depth * cloudDensity * -12.0 ) ) * horizonFade;
        texColor -= L0 * 0.04 * alpha;
        vec3 cloudAerial = mix( texColor, cloudColor, Fex );
        texColor = mix( texColor, cloudAerial, alpha );
      }

      gl_FragColor = vec4( texColor, 1.0 );

      #include <tonemapping_fragment>
      #include <colorspace_fragment>
    }
  `,
};

// ============================================================================
// 5 套天气预设（参数含义对齐官方 webgl_shaders_sky.html GUI + Clouds 文件夹）
//   turbidity 浑浊度 / rayleigh 瑞利系数 / mieCoefficient 米氏系数 /
//   mieDirectionalG 米氏各向异性(日晕锐度) / elevation,azimuth 太阳方位(度) /
//   cloudCoverage 覆盖率 / cloudDensity 密度 / cloudElevation 云层高度 /
//   cloudScale 云尺度 / cloudSpeed 云流速 / showSunDisc 是否画太阳盘
// ============================================================================
const WEATHER_PRESETS = {
  // 晴朗：干净深蓝、少量碎云、锐利太阳盘
  clear: {
    turbidity: 2.5, rayleigh: 1.4, mieCoefficient: 0.005, mieDirectionalG: 0.80,
    elevation: 52, azimuth: 135,
    cloudScale: 0.00020, cloudSpeed: 0.000020, cloudCoverage: 0.32,
    cloudDensity: 0.38, cloudElevation: 0.55, showSunDisc: 1,
  },
  // 黄昏：低太阳 + 高浑浊 → 暖橙地平线、被染红的云带
  sunset: {
    turbidity: 8.0, rayleigh: 2.6, mieCoefficient: 0.009, mieDirectionalG: 0.86,
    elevation: 5, azimuth: 205,
    cloudScale: 0.00022, cloudSpeed: 0.000035, cloudCoverage: 0.42,
    cloudDensity: 0.45, cloudElevation: 0.55, showSunDisc: 1,
  },
  // 阴天：高浑浊抹掉蓝色、厚实灰云毯、隐藏太阳盘
  overcast: {
    turbidity: 12.0, rayleigh: 0.6, mieCoefficient: 0.012, mieDirectionalG: 0.72,
    elevation: 62, azimuth: 130,
    cloudScale: 0.00018, cloudSpeed: 0.000014, cloudCoverage: 0.92,
    cloudDensity: 0.78, cloudElevation: 0.35, showSunDisc: 0,
  },
  // 浓雾：极高浑浊、极低对比、几乎无层次的天光
  fog: {
    turbidity: 18.0, rayleigh: 0.35, mieCoefficient: 0.016, mieDirectionalG: 0.68,
    elevation: 50, azimuth: 130,
    cloudScale: 0.00016, cloudSpeed: 0.000008, cloudCoverage: 0.62,
    cloudDensity: 0.50, cloudElevation: 0.30, showSunDisc: 0,
  },
  // 夜晚：太阳在地平线下(y<0) → vSunE→0 → 深蓝夜空 + 微弱月光云
  night: {
    turbidity: 2.0, rayleigh: 1.0, mieCoefficient: 0.005, mieDirectionalG: 0.78,
    elevation: -14, azimuth: 205,
    cloudScale: 0.00020, cloudSpeed: 0.000018, cloudCoverage: 0.28,
    cloudDensity: 0.32, cloudElevation: 0.50, showSunDisc: 0,
  },
};

// 需要平滑插值的数值参数（showSunDisc 也数值化以做软切换）
const LERP_KEYS = [
  'turbidity', 'rayleigh', 'mieCoefficient', 'mieDirectionalG',
  'cloudScale', 'cloudSpeed', 'cloudCoverage', 'cloudDensity',
  'cloudElevation', 'showSunDisc',
];

/**
 * 创建官方 Sky.js 云天空（方案 A）。
 *
 * @param {THREE.Scene} scene
 * @param {THREE.WebGLRenderer} renderer （保留参数，便于未来 PMREM 取环境贴图；当前未用）
 * @param {object} [opts]
 * @param {number} [opts.scale=10000]               天空盒尺寸
 * @param {number} [opts.transitionTime=0.7]        天气切换平滑时间(秒)
 * @param {boolean} [opts.instantTransitions=false] 是否跳过平滑
 * @param {number} [opts.cloudSpeedMultiplier=1]    全局云流速倍率（便于实机对比调参）
 * @param {object} [opts.presets]                   覆盖/扩展天气预设
 * @param {string} [opts.weather='clear']           初始天气
 * @param {number} [opts.renderOrder]               可选 renderOrder（默认沿用官方 0）
 * @returns {{setWeather, update, dispose, sky, getWeather, weatherOptions}}
 */
export function createCloudSky(scene, renderer, opts = {}) {
  const presets = { ...WEATHER_PRESETS, ...(opts.presets || {}) };
  const transitionTime = Math.max(0.0001, opts.transitionTime ?? 0.7);
  const instantTransitions = !!opts.instantTransitions;
  const cloudSpeedMultiplier = opts.cloudSpeedMultiplier ?? 1;

  // --- PostFX tonemap 冲突处理 ------------------------------------------------
  // 采用「方法 1」：Sky 只输出线性 HDR，色调映射 / sRGB 全部交给 PostFX 末尾的
  // OutputPass 统一完成（与 PostFX.js / Environment.js 的既有约束一致）。
  // 具体两步：
  //   (1) material.toneMapped = false —— 阻止 three.js 在材质里注入 tonemapping；
  //   (2) 从 fragmentShader 末尾剥离 <tonemapping_fragment> 与 <colorspace_fragment>
  //       —— 杜绝天空在材质内二次 tonemap（否则经 OutputPass 再映射一次会冲成深灰），
  //          并保证写入 HalfFloat composer 缓冲的是纯线性 HDR 值。
  // 官方 example 直接渲染到屏幕、由 renderer.toneMapping(ACES) + exposure 做一次映射；
  // 本项目走 composer，等价地由 OutputPass 读 renderer.toneMapping/exposure 做唯一一次。
  const fragmentShader = SkyCloudShader.fragmentShader
    .replace(/#include <tonemapping_fragment>/g, '')
    .replace(/#include <colorspace_fragment>/g, '');

  const material = new THREE.ShaderMaterial({
    name: 'SkyShader_CloudA',
    uniforms: THREE.UniformsUtils.clone(SkyCloudShader.uniforms),
    vertexShader: SkyCloudShader.vertexShader,
    fragmentShader,
    side: THREE.BackSide,
    depthWrite: false,
    toneMapped: false, // 关键：交给 OutputPass 统一 tonemap
    fog: false,
  });

  const sky = new THREE.Mesh(new THREE.BoxGeometry(1, 1, 1), material);
  sky.name = 'CloudSky_A';
  sky.isSky = true;
  sky.scale.setScalar(opts.scale ?? 10000);
  sky.frustumCulled = false; // 天空盒永远可见，避免相机在盒内被误剔除
  if (opts.renderOrder !== undefined) sky.renderOrder = opts.renderOrder;
  scene.add(sky);

  const u = material.uniforms;

  // 当前值 / 目标值（用于天气平滑切换）
  const makeState = (p) => {
    const s = {};
    for (const k of LERP_KEYS) s[k] = p[k];
    const phi = THREE.MathUtils.degToRad(90 - p.elevation);
    const theta = THREE.MathUtils.degToRad(p.azimuth);
    s.sun = new THREE.Vector3().setFromSphericalCoords(1, phi, theta);
    return s;
  };

  let weatherId = opts.weather && presets[opts.weather] ? opts.weather : 'clear';
  let cur = makeState(presets[weatherId]);
  let tgt = makeState(presets[weatherId]);

  // 云相位：flow = ∫ cloudSpeed dt，令 uniform time = flow / cloudSpeed，
  // 从而 time*cloudSpeed 与 evolve=time*cloudSpeed*300 在变速/换天时都连续、不跳变。
  let flow = 0;
  let disposed = false;

  function writeUniforms() {
    for (const k of LERP_KEYS) u[k].value = cur[k];
    u.cloudSpeed.value = cur.cloudSpeed * cloudSpeedMultiplier;
    u.sunPosition.value.copy(cur.sun);
    u.time.value = flow / Math.max(cur.cloudSpeed * cloudSpeedMultiplier, 1e-12);
  }

  function setWeather(id) {
    if (!presets[id]) return;
    weatherId = id;
    tgt = makeState(presets[id]);
    if (instantTransitions) {
      cur = makeState(presets[id]);
      writeUniforms();
    }
  }

  function update(dt, cameraPos) {
    if (disposed) return;
    const step = Math.min(Math.max(dt || 0, 0), 0.1);

    // 天空盒跟随相机，保证 direction = vWorldPosition - cameraPosition 恒定
    if (cameraPos) sky.position.copy(cameraPos);

    // 云随时间流动（先推进 flow，再算 time）
    flow += step * cur.cloudSpeed * cloudSpeedMultiplier;

    if (!instantTransitions) {
      const k = 1 - Math.exp(-step / transitionTime);
      for (const key of LERP_KEYS) cur[key] += (tgt[key] - cur[key]) * k;
      cur.sun.lerp(tgt.sun, k).normalize();
    }

    writeUniforms();
  }

  function getWeather() {
    return weatherId;
  }

  function dispose() {
    if (disposed) return;
    disposed = true;
    scene.remove(sky);
    sky.geometry.dispose();
    material.dispose();
  }

  writeUniforms();
  return {
    setWeather,
    update,
    dispose,
    sky,
    getWeather,
    weatherOptions: Object.keys(presets),
  };
}

export default createCloudSky;
