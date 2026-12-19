import * as THREE from 'three';
import { WORLD_SIZE as TRACK_WORLD_SIZE, HALF as TRACK_HALF } from '../world/TrackSpec.js';

/**
 * AmbientFX —— 环境氛围粒子（纯程序化 / GPU 驱动 / 5 个 draw call）
 *
 *  1) 漂浮尘埃·花粉   Points(Additive)  —— 阳光下在镜头 44m 盒内漂浮、闪烁的微尘；贴近地表（0.2~7m）
 *  2) 草尖风线        LineSegments(Additive) —— 贴着地形高度场掠过的阵风线，方向与植被风摆一致
 *  3) 飘落叶片        Points(Normal)    —— 带翻转/摆荡/叶脉的程序化叶片，金黄/琥珀/橄榄秋色
 *  4) 谷地薄雾         Instanced 公告板(Normal) —— 低洼谷地雾团（柔和地面相交淡出）
 *  5) 远处鸟群        Points(Normal)    —— 两群沿椭圆航线盘旋的剪影，片元内程序化扇翅
 *
 * 设计要点：
 *  · 所有运动都在顶点着色器里用 uTime 计算：CPU 每帧只更新 6 个 uniform，无粒子循环、无堆分配。
 *  · 把地形高度烘焙成 128² 高度图（DataTexture），着色器里 groundY(xz) 采样：
 *    微尘/风线/叶片贴着真实地形漂浮，雾团在低于地面的地方柔和淡出（无需深度纹理的软粒子）。
 *  · 每帧从 cameraPosition（three 内建 uniform）取景，粒子在相机周围的世界空间盒内无缝循环。
 *  · setWeather(id) 适配 Environment 的 5 套天气：clear / sunset / overcast / fog / night。
 *
 * 接线（main.js）：
 *   import { createAmbientFX } from './fx/AmbientFX.js';
 *   const ambient = createAmbientFX(scene, terrain, { camera, weather: 'clear' });
 *   // 每帧（相机更新之后）：ambient.update(dt);
 *   // 天气切换：envManager.setWeather = (id) => { orig(id); ambient.setWeather(id); };
 *   // 调试/探针：window.__game.ambient = ambient;
 */

// 高度图烘焙范围跟随当前激活赛道（轨道 960–1080m，不再写死旧版 340m）。
const WORLD_SIZE = TRACK_WORLD_SIZE;
const HALF = TRACK_HALF;

const DUST_N = 900, DUST_BOX = 44;
const WIND_N = 56, WIND_BOX = 46;
const LEAF_N = 96, LEAF_BOX = 40;
const MIST_VALLEY_MAX = 34;
const BIRD_N = 24;

// 与 Vegetation.js 默认风一致：dir (1, 0.28)
const DEFAULT_WIND = [1, 0.28];

const clamp = (x, a, b) => (x < a ? a : x > b ? b : x);

function mulberry32(seed) {
  let a = seed | 0;
  return function () {
    a = (a + 0x6D2B79F5) | 0;
    let t = Math.imul(a ^ (a >>> 15), 1 | a);
    t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

/* ============================ 天气外观表 ============================ */
// 线性空间颜色；amount 为粒子总体强度倍率
const LOOKS = {
  clear:    { mistColor: [0.78, 0.84, 0.92], mist: 0.95, dustColor: [1.00, 0.90, 0.72], dust: 1.00, wind: 1.00, leaf: 1.00, bird: 1.00 },
  sunset:   { mistColor: [1.00, 0.72, 0.50], mist: 1.05, dustColor: [1.00, 0.76, 0.46], dust: 1.15, wind: 0.90, leaf: 1.00, bird: 0.90 },
  overcast: { mistColor: [0.78, 0.81, 0.85], mist: 1.20, dustColor: [0.82, 0.86, 0.92], dust: 0.45, wind: 1.00, leaf: 0.90, bird: 0.65 },
  fog:      { mistColor: [0.84, 0.86, 0.86], mist: 1.65, dustColor: [0.86, 0.88, 0.90], dust: 0.30, wind: 0.80, leaf: 0.70, bird: 0.20 },
  night:    { mistColor: [0.13, 0.17, 0.27], mist: 0.80, dustColor: [0.50, 0.62, 0.95], dust: 0.55, wind: 0.55, leaf: 0.45, bird: 0.00 },
};
const LOOK_KEYS = ['mist', 'dust', 'wind', 'leaf', 'bird'];
function cloneLook(l) {
  return { mistColor: l.mistColor.slice(), dustColor: l.dustColor.slice(), mist: l.mist, dust: l.dust, wind: l.wind, leaf: l.leaf, bird: l.bird };
}

/* ============================ 地形高度烘焙 ============================ */
function bakeHeightTexture(hf) {
  const N = 128;
  const H = new Float32Array(N * N);
  let mn = Infinity, mx = -Infinity;
  for (let j = 0; j < N; j++) {
    const z = -HALF + ((j + 0.5) / N) * WORLD_SIZE;
    for (let i = 0; i < N; i++) {
      const x = -HALF + ((i + 0.5) / N) * WORLD_SIZE;
      const h = hf(x, z);
      H[j * N + i] = h;
      if (h < mn) mn = h;
      if (h > mx) mx = h;
    }
  }
  const hMin = mn - 2, hRange = Math.max(4, mx - mn + 6);
  const data = new Uint8Array(N * N * 4);
  for (let k = 0; k < N * N; k++) {
    const v = Math.round(clamp((H[k] - hMin) / hRange, 0, 1) * 255);
    data[k * 4] = v; data[k * 4 + 1] = v; data[k * 4 + 2] = v; data[k * 4 + 3] = 255;
  }
  const tex = new THREE.DataTexture(data, N, N, THREE.RGBAFormat, THREE.UnsignedByteType);
  tex.minFilter = THREE.LinearFilter;
  tex.magFilter = THREE.LinearFilter;
  tex.wrapS = THREE.ClampToEdgeWrapping;
  tex.wrapT = THREE.ClampToEdgeWrapping;
  tex.generateMipmaps = false;
  tex.colorSpace = THREE.NoColorSpace;
  tex.needsUpdate = true;
  return { texture: tex, hMin, hRange };
}

// 可平铺（周期）fbm 噪声纹理：薄雾片元着色器用它做絮状密度扰动（比 ALU 噪声便宜得多）
function makeMistNoise(N = 128) {
  const hash = (i, j, p) => {
    const ii = ((i % p) + p) % p, jj = ((j % p) + p) % p;
    const s = Math.sin(ii * 127.1 + jj * 311.7 + p * 13.7) * 43758.5453123;
    return s - Math.floor(s);
  };
  const pnoise = (x, y, p) => {
    const xi = Math.floor(x), yi = Math.floor(y);
    const xf = x - xi, yf = y - yi;
    const u = xf * xf * (3 - 2 * xf), v = yf * yf * (3 - 2 * yf);
    const a = hash(xi, yi, p), b = hash(xi + 1, yi, p), c = hash(xi, yi + 1, p), d = hash(xi + 1, yi + 1, p);
    return a + (b - a) * u + (c - a) * v + (a - b - c + d) * u * v;
  };
  const data = new Uint8Array(N * N * 4);
  let wsum = 0;
  for (let o = 0, w = 1; o < 4; o++, w *= 0.5) wsum += w;
  for (let j = 0; j < N; j++) {
    for (let i = 0; i < N; i++) {
      const u = (i + 0.5) / N, v = (j + 0.5) / N;
      let s = 0, amp = 1, p = 4;
      for (let o = 0; o < 4; o++) {
        s += pnoise(u * p, v * p, p) * amp;
        amp *= 0.5; p *= 2;
      }
      s /= wsum;
      const val = clamp((s - 0.5) * 1.9 + 0.5, 0, 1);
      const b = Math.round(val * 255);
      const k = (j * N + i) * 4;
      data[k] = b; data[k + 1] = b; data[k + 2] = b; data[k + 3] = 255;
    }
  }
  const tex = new THREE.DataTexture(data, N, N, THREE.RGBAFormat, THREE.UnsignedByteType);
  tex.minFilter = THREE.LinearFilter;
  tex.magFilter = THREE.LinearFilter;
  tex.wrapS = THREE.RepeatWrapping;
  tex.wrapT = THREE.RepeatWrapping;
  tex.generateMipmaps = false;
  tex.colorSpace = THREE.NoColorSpace;
  tex.needsUpdate = true;
  return tex;
}

/* ============================ 主入口 ============================ */
export function createAmbientFX(scene, terrain, opts = {}) {
  const hf = terrain && typeof terrain.heightOnMesh === 'function'
    ? (x, z) => terrain.heightOnMesh(x, z)
    : () => 0;
  const routeDist = terrain && typeof terrain.routeDistance === 'function'
    ? (x, z) => terrain.routeDistance(x, z)
    : () => 999;

  const rnd = mulberry32(opts.seed ?? 0xA3F1);
  let intensity = opts.intensity ?? 1;

  let wx = opts.windDirection?.[0] ?? DEFAULT_WIND[0];
  let wz = opts.windDirection?.[1] ?? DEFAULT_WIND[1];
  const wl = Math.hypot(wx, wz) || 1;
  wx /= wl; wz /= wl;
  const windSpeed = opts.windSpeed ?? 5.2;

  const heightBake = bakeHeightTexture(hf);
  const noiseTex = makeMistNoise(128);

  /* ---------- 共享 uniform（同一对象被多个材质引用，改一处全生效） ---------- */
  const shared = {
    uTime: { value: 0 },
    uScale: { value: 900 },
    uHeight: { value: heightBake.texture },
    uHMin: { value: heightBake.hMin },
    uHRange: { value: heightBake.hRange },
    uWind: { value: new THREE.Vector2(wx * windSpeed, wz * windSpeed) },
    uWindDir: { value: new THREE.Vector2(wx, wz) },
  };

  // 所有着色器共用的地面高度采样函数
  const GLSL_GROUND = `
    uniform sampler2D uHeight;
    uniform float uHMin;
    uniform float uHRange;
    float groundY(vec2 xz) {
      vec2 uv = clamp((xz + ${(HALF).toFixed(1)}) / ${(WORLD_SIZE).toFixed(1)}, vec2(0.0015), vec2(0.9985));
      return texture2D(uHeight, uv).r * uHRange + uHMin;
    }
  `;

  const group = new THREE.Group();
  group.name = 'ambient-fx';
  const geos = [];
  const mats = [];
  const add = (obj) => { obj.frustumCulled = false; group.add(obj); return obj; };

  /* ========================================================================
   * 1) 漂浮尘埃 / 花粉
   * ====================================================================== */
  const dustU = {
    uTime: shared.uTime, uScale: shared.uScale, uHeight: shared.uHeight, uHMin: shared.uHMin, uHRange: shared.uHRange,
    uWind: shared.uWind,
    uDustAlpha: { value: 1 },
    uDustColor: { value: new THREE.Vector3(1, 0.9, 0.72) },
  };
  const dust = (() => {
    const base = new Float32Array(DUST_N * 3);
    const seed = new Float32Array(DUST_N * 4);
    const param = new Float32Array(DUST_N * 2);
    const col = new Float32Array(DUST_N * 3);
    for (let i = 0; i < DUST_N; i++) {
      const pollen = rnd() < 0.24;
      base[i * 3] = rnd() * DUST_BOX;
      base[i * 3 + 1] = rnd() * DUST_BOX;
      base[i * 3 + 2] = Math.pow(rnd(), 1.15);
      seed[i * 4] = rnd(); seed[i * 4 + 1] = rnd(); seed[i * 4 + 2] = rnd(); seed[i * 4 + 3] = rnd();
      param[i * 2] = pollen ? 0.042 + rnd() * 0.036 : 0.016 + rnd() * 0.024;
      param[i * 2 + 1] = pollen ? 1 : 0;
      // 暖白微尘 / 金色花粉，亮度略有差异
      const b = 0.72 + rnd() * 0.3;
      if (pollen) { col[i * 3] = 1.0 * b; col[i * 3 + 1] = 0.84 * b; col[i * 3 + 2] = 0.52 * b; }
      else { col[i * 3] = 1.0 * b; col[i * 3 + 1] = 0.93 * b; col[i * 3 + 2] = 0.80 * b; }
    }
    const g = new THREE.BufferGeometry();
    g.setAttribute('position', new THREE.BufferAttribute(new Float32Array(DUST_N * 3), 3));
    g.setAttribute('aBase', new THREE.BufferAttribute(base, 3));
    g.setAttribute('aSeed', new THREE.BufferAttribute(seed, 4));
    g.setAttribute('aParam', new THREE.BufferAttribute(param, 2));
    g.setAttribute('aColor', new THREE.BufferAttribute(col, 3));
    const m = new THREE.ShaderMaterial({
      transparent: true, depthWrite: false, blending: THREE.AdditiveBlending,
      uniforms: dustU,
      vertexShader: `
        uniform float uTime; uniform float uScale; uniform float uDustAlpha; uniform vec2 uWind; uniform vec3 uDustColor;
        attribute vec3 aBase; attribute vec4 aSeed; attribute vec2 aParam; attribute vec3 aColor;
        varying float vAlpha; varying float vKind; varying vec3 vCol;
        ${GLSL_GROUND}
        void main() {
          float t = uTime;
          float uBox = ${DUST_BOX.toFixed(1)};
          vec2 cam = cameraPosition.xz;
          // 缓慢随风平流 + 相机周围无缝循环
          vec2 drift = uWind * t * (0.16 + 0.22 * aSeed.x);
          vec2 xz;
          xz.x = cam.x + mod(aBase.x + drift.x - cam.x, uBox) - uBox * 0.5;
          xz.y = cam.y + mod(aBase.y + drift.y - cam.y, uBox) - uBox * 0.5;
          // 布朗式涡动
          float ph = aSeed.w * 6.2831;
          float sw = 0.4 + 0.85 * aSeed.z;
          xz += vec2(
            sin(t * (0.31 + 0.5 * aSeed.x) + ph) + 0.45 * sin(t * (0.83 + 0.6 * aSeed.y) + ph * 1.9),
            cos(t * (0.27 + 0.4 * aSeed.y) + ph * 1.3) + 0.45 * cos(t * (0.77 + 0.5 * aSeed.z) + ph * 2.3)
          ) * sw;
          float gy = groundY(xz);
          float hf = aBase.z;
          float h = 0.22 + 7.2 * hf * hf + 0.4 * sin(t * (0.4 + 0.7 * aSeed.x) + ph);
          vec3 wp = vec3(xz.x, gy + h, xz.y);
          vec4 mv = viewMatrix * vec4(wp, 1.0);
          gl_Position = projectionMatrix * mv;
          float dist = max(0.25, -mv.z);
          float px = aParam.x * uScale / dist;
          gl_PointSize = clamp(px, 1.0, 26.0);
          float dCam = distance(xz, cam);
          float edge = 1.0 - smoothstep(uBox * 0.33, uBox * 0.5, dCam);
          float nearF = smoothstep(0.45, 1.6, dist);
          float sub = clamp(px / 1.7, 0.0, 1.0);
          float tw = 0.5 + 0.5 * sin(t * (0.9 + 2.4 * aSeed.y) + ph * 3.0);
          tw = 0.25 + 0.75 * tw * tw;
          vAlpha = uDustAlpha * edge * nearF * sub * tw * (aParam.y > 0.5 ? 1.15 : 0.95);
          vKind = aParam.y;
          vCol = aColor * uDustColor;
        }`,
      fragmentShader: `
        varying float vAlpha; varying float vKind; varying vec3 vCol;
        void main() {
          vec2 d = gl_PointCoord - 0.5;
          float r = length(d) * 2.0;
          if (r > 1.0) discard;
          float core;
          if (vKind > 0.5) {
            core = pow(max(0.0, 1.0 - r), 2.4);           // 花粉：柔和大光斑
          } else {
            core = exp(-r * r * 4.2) * (1.0 - r * r);      // 微尘：小而亮的核 + 柔和晕
          }
          gl_FragColor = vec4(vCol, vAlpha * core);
        }`,
    });
    const p = new THREE.Points(g, m);
    p.renderOrder = 3.2;
    p.name = 'ambient-dust';
    add(p);
    geos.push(g); mats.push(m);
    return p;
  })();

  /* ========================================================================
   * 2) 草尖风线（贴地阵风）
   * ====================================================================== */
  const windU = {
    uTime: shared.uTime, uHeight: shared.uHeight, uHMin: shared.uHMin, uHRange: shared.uHRange,
    uWindDir: shared.uWindDir,
    uWindAlpha: { value: 1 },
    uWindTint: { value: new THREE.Vector3(0.95, 0.93, 0.84) },
  };
  const windLines = (() => {
    const seed = new Float32Array(WIND_N * 2 * 4);
    const param = new Float32Array(WIND_N * 2 * 3);
    const end = new Float32Array(WIND_N * 2);
    for (let i = 0; i < WIND_N; i++) {
      const bx = rnd() * WIND_BOX, bz = rnd() * WIND_BOX, hy = rnd(), ph = rnd();
      const spd = 6.5 + rnd() * 5.5, len = 2.6 + rnd() * 4.2, life = 2.6 + rnd() * 4.0;
      for (let e = 0; e < 2; e++) {
        const k = i * 2 + e;
        seed[k * 4] = bx; seed[k * 4 + 1] = bz; seed[k * 4 + 2] = hy; seed[k * 4 + 3] = ph;
        param[k * 3] = spd; param[k * 3 + 1] = len; param[k * 3 + 2] = life;
        end[k] = e;
      }
    }
    const g = new THREE.BufferGeometry();
    g.setAttribute('position', new THREE.BufferAttribute(new Float32Array(WIND_N * 2 * 3), 3));
    g.setAttribute('aSeed', new THREE.BufferAttribute(seed, 4));
    g.setAttribute('aParam', new THREE.BufferAttribute(param, 3));
    g.setAttribute('aEnd', new THREE.BufferAttribute(end, 1));
    const m = new THREE.ShaderMaterial({
      transparent: true, depthWrite: false, blending: THREE.AdditiveBlending,
      uniforms: windU,
      vertexShader: `
        uniform float uTime; uniform float uWindAlpha; uniform vec2 uWindDir;
        attribute vec4 aSeed; attribute vec3 aParam; attribute float aEnd;
        varying float vAlpha;
        ${GLSL_GROUND}
        void main() {
          float t = uTime;
          float uBox = ${WIND_BOX.toFixed(1)};
          vec2 cam = cameraPosition.xz;
          float spd = aParam.x;
          vec2 flow = uWindDir * spd;
          float bx = mod(aSeed.x + flow.x * t, uBox);
          float bz = mod(aSeed.y + flow.y * t, uBox);
          float len = aParam.y * (0.7 + 0.45 * sin(t * 0.8 + aSeed.w * 6.2831));
          vec2 pos = vec2(cam.x + bx - uBox * 0.5, cam.y + bz - uBox * 0.5) - uWindDir * len * aEnd;
          vec2 perp = vec2(-uWindDir.y, uWindDir.x);
          pos += perp * sin(t * 1.1 + aSeed.w * 9.0 + aEnd * 2.4) * (0.16 + 0.22 * aEnd);
          float gy = groundY(pos);
          float h = 0.32 + aSeed.z * 3.3 + 0.22 * sin(t * (0.6 + aSeed.w) + aSeed.w * 13.0);
          vec4 mv = viewMatrix * vec4(pos.x, gy + h, pos.y, 1.0);
          gl_Position = projectionMatrix * mv;
          float dist = max(0.5, -mv.z);
          float ph = fract(t / aParam.z + aSeed.w);
          float life = smoothstep(0.0, 0.22, ph) * (1.0 - smoothstep(0.62, 1.0, ph));
          float ex = smoothstep(0.0, uBox * 0.12, bx) * (1.0 - smoothstep(uBox * 0.86, uBox, bx));
          float ez = smoothstep(0.0, uBox * 0.12, bz) * (1.0 - smoothstep(uBox * 0.86, uBox, bz));
          float nearF = smoothstep(1.5, 4.0, dist);
          vAlpha = uWindAlpha * life * ex * ez * nearF * (1.0 - 0.88 * aEnd) * 0.34;
        }`,
      fragmentShader: `
        uniform vec3 uWindTint;
        varying float vAlpha;
        void main() { gl_FragColor = vec4(uWindTint, vAlpha); }`,
    });
    const l = new THREE.LineSegments(g, m);
    l.renderOrder = 3.3;
    l.name = 'ambient-wind-lines';
    add(l);
    geos.push(g); mats.push(m);
    return l;
  })();

  /* ========================================================================
   * 3) 飘落叶片 / 花瓣
   * ====================================================================== */
  const leafU = {
    uTime: shared.uTime, uScale: shared.uScale, uHeight: shared.uHeight, uHMin: shared.uHMin, uHRange: shared.uHRange,
    uWind: shared.uWind,
    uLeafAlpha: { value: 1 },
  };
  const leaves = (() => {
    const PALETTE = [
      [0.74, 0.42, 0.07],   // 金黄
      [0.82, 0.60, 0.15],   // 浅黄
      [0.50, 0.22, 0.05],   // 琥珀棕
      [0.40, 0.47, 0.10],   // 橄榄绿
      [0.72, 0.26, 0.06],   // 赭红
    ];
    const base = new Float32Array(LEAF_N * 3);
    const seed = new Float32Array(LEAF_N * 4);
    const param = new Float32Array(LEAF_N * 4);
    const col = new Float32Array(LEAF_N * 3);
    for (let i = 0; i < LEAF_N; i++) {
      base[i * 3] = rnd() * LEAF_BOX;
      base[i * 3 + 1] = rnd() * LEAF_BOX;
      base[i * 3 + 2] = rnd();
      const topH = 8.5 + rnd() * 5.5;
      const fallSpeed = 1.15 + rnd() * 0.65;
      seed[i * 4] = topH; seed[i * 4 + 1] = topH / fallSpeed; seed[i * 4 + 2] = (rnd() < 0.5 ? -1 : 1) * (0.6 + rnd() * 1.6); seed[i * 4 + 3] = rnd();
      param[i * 4] = 0.12 + rnd() * 0.095;                 // 叶长 m
      param[i * 4 + 1] = 0.40 + rnd() * 0.22;              // 宽长比
      param[i * 4 + 2] = 1.4 + rnd() * 2.2;                // 翻转频率
      param[i * 4 + 3] = 1.1 + rnd() * 1.1;                // 摆荡频率
      const pc = PALETTE[(rnd() * PALETTE.length) | 0];
      const b = 0.8 + rnd() * 0.35;
      col[i * 3] = pc[0] * b; col[i * 3 + 1] = pc[1] * b; col[i * 3 + 2] = pc[2] * b;
    }
    const g = new THREE.BufferGeometry();
    g.setAttribute('position', new THREE.BufferAttribute(new Float32Array(LEAF_N * 3), 3));
    g.setAttribute('aBase', new THREE.BufferAttribute(base, 3));
    g.setAttribute('aSeed', new THREE.BufferAttribute(seed, 4));
    g.setAttribute('aParam', new THREE.BufferAttribute(param, 4));
    g.setAttribute('aColor', new THREE.BufferAttribute(col, 3));
    const m = new THREE.ShaderMaterial({
      transparent: true, depthWrite: false, blending: THREE.NormalBlending,
      uniforms: leafU,
      vertexShader: `
        uniform float uTime; uniform float uScale; uniform float uLeafAlpha; uniform vec2 uWind;
        attribute vec3 aBase; attribute vec4 aSeed; attribute vec4 aParam; attribute vec3 aColor;
        varying vec3 vCol; varying float vAlpha; varying float vRot; varying float vSquash; varying float vAspect;
        ${GLSL_GROUND}
        void main() {
          float t = uTime;
          float uBox = ${LEAF_BOX.toFixed(1)};
          vec2 cam = cameraPosition.xz;
          vec2 wl = length(uWind) > 0.001 ? normalize(uWind) : vec2(1.0, 0.0);
          vec2 drift = uWind * 0.42 * t;
          vec2 xz;
          xz.x = cam.x + mod(aBase.x + drift.x - cam.x, uBox) - uBox * 0.5;
          xz.y = cam.y + mod(aBase.y + drift.y - cam.y, uBox) - uBox * 0.5;
          float ph = fract(t / aSeed.y + aBase.z);       // 0 树梢 → 1 落地
          float fp = aParam.w * t + aBase.z * 37.0;
          vec2 perp = vec2(-wl.y, wl.x);
          // 钟摆式左右摆荡（越接近地面越明显）
          xz += perp * (sin(fp) * 0.85 + sin(fp * 0.53 + 1.7) * 0.55) * (0.35 + 0.65 * ph);
          float gy = groundY(xz);
          float height = aSeed.x * (1.0 - ph) + 0.30 * cos(fp) * (0.35 + 0.65 * ph);
          vec3 wp = vec3(xz.x, gy + max(0.03, height), xz.y);
          vec4 mv = viewMatrix * vec4(wp, 1.0);
          gl_Position = projectionMatrix * mv;
          float dist = max(0.3, -mv.z);
          float px = aParam.x * uScale / dist;
          gl_PointSize = clamp(px, 2.0, 96.0);
          float dCam = distance(xz, cam);
          float edge = 1.0 - smoothstep(uBox * 0.32, uBox * 0.5, dCam);
          float nearF = smoothstep(1.1, 2.6, dist);
          float cyc = smoothstep(0.0, 0.07, ph) * (1.0 - smoothstep(0.94, 1.0, ph));
          float sub = clamp(px / 2.5, 0.0, 1.0);
          vAlpha = uLeafAlpha * edge * nearF * cyc * sub * 0.95;
          vRot = t * aSeed.z + aBase.z * 6.2831;
          vSquash = 0.38 + 0.62 * abs(cos(t * aParam.z + aBase.z * 11.0));
          vAspect = aParam.y;
          vCol = aColor;
        }`,
      fragmentShader: `
        varying vec3 vCol; varying float vAlpha; varying float vRot; varying float vSquash; varying float vAspect;
        void main() {
          vec2 p = gl_PointCoord - 0.5;
          float c = cos(vRot), s = sin(vRot);
          vec2 r = vec2(c * p.x + s * p.y, -s * p.x + c * p.y) * 2.0;
          float u = r.x;
          if (abs(u) > 1.0) discard;
          float w = 0.62 * pow(max(0.0, 1.0 - u * u), 0.72) * (1.0 + 0.18 * u);   // 叶形半宽轮廓
          float v = r.y / max(0.12, vAspect * vSquash);
          float e = w - abs(v);
          if (e <= 0.0) discard;
          float a = smoothstep(0.0, 0.10, e);
          float rib = 1.0 - 0.26 * (1.0 - smoothstep(0.0, 0.08, abs(v)));         // 主叶脉
          float side = 0.84 + 0.16 * smoothstep(-0.6, 0.6, v);                     // 两侧明暗
          gl_FragColor = vec4(vCol * rib * side, vAlpha * a);
        }`,
    });
    const p = new THREE.Points(g, m);
    p.renderOrder = 3.4;
    p.name = 'ambient-leaves';
    add(p);
    geos.push(g); mats.push(m);
    return p;
  })();

  /* ========================================================================
   * 4) 谷地薄雾（实例化公告板）
   * ====================================================================== */
  const mistU = {
    uTime: shared.uTime, uHeight: shared.uHeight, uHMin: shared.uHMin, uHRange: shared.uHRange,
    uWindDir: shared.uWindDir,
    uNoise: { value: noiseTex },
    uMistAmount: { value: 1 },
    uMistColor: { value: new THREE.Vector3(0.82, 0.87, 0.93) },
  };
  const mist = (() => {
    const items = [];
    // —— 4a. 低洼谷地雾团：在高度 < 4.2m 的盆地 + 局部凹陷（四周高、中间低）布点，避开赛道走廊 ——
    const step = 6;
    const cands = [];
    for (let z = -HALF + 8; z <= HALF - 8; z += step) {
      for (let x = -HALF + 8; x <= HALF - 8; x += step) {
        const rd = routeDist(x, z);
        if (rd < 32) continue;                         // 谷雾只落在离赛道走廊 ≥32m 的低地，雾团边缘不压到路面
        const h = hf(x, z);
        let ok = h < 3.0;
        if (!ok && rd > 40 && h < 18) {
          let mn = h, mx = h;
          for (let a = 0; a < 8; a++) {
            const ang = a * 0.7854, cx = Math.cos(ang), sz = Math.sin(ang);
            for (let r = 0; r < 2; r++) {
              const rr = r ? 17 : 9;
              const hh = hf(x + cx * rr, z + sz * rr);
              if (hh < mn) mn = hh;
              if (hh > mx) mx = hh;
            }
          }
          ok = h <= mn + 1.2 && mx - h >= 6.5;
        }
        if (ok) cands.push({ x: x + (rnd() - 0.5) * step, z: z + (rnd() - 0.5) * step, h, rd, w: 1 / (20 + rd) + rnd() * 0.004 });
      }
    }
    cands.sort((a, b) => b.w - a.w);
    const picked = [];
    for (const c of cands) {
      if (picked.length >= MIST_VALLEY_MAX) break;
      let far = true;
      for (const p of picked) { const dx = p.x - c.x, dz = p.z - c.z; if (dx * dx + dz * dz < 12 * 12) { far = false; break; } }
      if (!far) continue;
      picked.push(c);
    }
    for (const c of picked) {
      const basin = c.h < 3.0;
      const size = basin ? 12 + rnd() * 6 : 9 + rnd() * 4.5;
      const gy = hf(c.x, c.z);
      items.push({
        // 雾团中心抬到 0.24*size：椭圆底缘刚好贴地（再由片元 groundY 软相交淡出），主体完整露出地面
        x: c.x, y: gy + 0.24 * size + rnd() * 0.3, z: c.z,
        size, s1: rnd(), s2: rnd(), op: basin ? 0.14 + rnd() * 0.08 : 0.115 + rnd() * 0.06, type: 0,
      });
    }
    const n = items.length;
    const center = new Float32Array(n * 3);
    const param = new Float32Array(n * 4);
    const type = new Float32Array(n);
    for (let i = 0; i < n; i++) {
      const it = items[i];
      center[i * 3] = it.x; center[i * 3 + 1] = it.y; center[i * 3 + 2] = it.z;
      param[i * 4] = it.size; param[i * 4 + 1] = it.s1; param[i * 4 + 2] = it.s2; param[i * 4 + 3] = it.op;
      type[i] = it.type;
    }
    const quad = new THREE.PlaneGeometry(1, 1);
    const g = new THREE.InstancedBufferGeometry();
    g.index = quad.index;
    g.setAttribute('position', quad.attributes.position);
    g.setAttribute('uv', quad.attributes.uv);
    g.setAttribute('aCenter', new THREE.InstancedBufferAttribute(center, 3));
    g.setAttribute('aParam', new THREE.InstancedBufferAttribute(param, 4));
    g.setAttribute('aType', new THREE.InstancedBufferAttribute(type, 1));
    g.instanceCount = n;
    quad.dispose();

    const m = new THREE.ShaderMaterial({
      transparent: true, depthWrite: false, blending: THREE.NormalBlending,
      uniforms: mistU,
      vertexShader: `
        uniform float uTime; uniform vec2 uWindDir;
        attribute vec3 aCenter; attribute vec4 aParam; attribute float aType;
        varying vec2 vUv; varying vec3 vCenter; varying vec3 vRight; varying vec3 vUp;
        varying float vSize; varying float vAsp; varying float vSeed; varying float vType; varying float vPulse;
        void main() {
          float t = uTime;
          float s1 = aParam.y, s2 = aParam.z;
          vec3 center = aCenter;
          float amp = 1.0;                            // 谷雾缓慢游移
          center.xz += uWindDir * sin(t * 0.085 + s1 * 6.2831) * 3.2 * amp;
          center.xz += vec2(-uWindDir.y, uWindDir.x) * sin(t * 0.11 + s2 * 6.2831) * 1.6 * amp;
          center.y += sin(t * 0.21 + s1 * 9.0) * 0.26;
          float size = aParam.x * (1.0 + 0.12 * sin(t * 0.15 + s2 * 6.2831));
          vec3 right = vec3(viewMatrix[0][0], viewMatrix[1][0], viewMatrix[2][0]);
          vec3 up = vec3(viewMatrix[0][1], viewMatrix[1][1], viewMatrix[2][1]);
          float asp = 0.44;
          vec3 wp = center + right * (position.x * size) + up * (position.y * size * asp);
          gl_Position = projectionMatrix * viewMatrix * vec4(wp, 1.0);
          vUv = uv; vCenter = center; vRight = right; vUp = up; vSize = size; vAsp = asp;
          vSeed = s1; vType = aType;
          vPulse = aParam.w * (0.72 + 0.28 * sin(t * (0.13 + 0.09 * s2) + s1 * 20.0));
        }`,
      fragmentShader: `
        uniform float uTime; uniform sampler2D uNoise; uniform float uMistAmount; uniform vec3 uMistColor;
        varying vec2 vUv; varying vec3 vCenter; varying vec3 vRight; varying vec3 vUp;
        varying float vSize; varying float vAsp; varying float vSeed; varying float vType; varying float vPulse;
        ${GLSL_GROUND}
        void main() {
          vec2 p = vUv - 0.5;
          vec2 sq = vec2(1.0, 1.5);
          float r = length(p * sq) * 2.0;
          if (r > 1.0) discard;
          float fall = pow(1.0 - r * r, 1.35);
          vec2 q = p * sq * 1.7;
          float n1 = texture2D(uNoise, q + vec2(vSeed * 13.1, vSeed * 7.7) + uTime * vec2(0.021, 0.009)).r;
          float n2 = texture2D(uNoise, q * 1.73 + vec2(vSeed * 5.3, vSeed * 3.1) - uTime * vec2(0.013, 0.006)).r;
          float n = n1 * 0.62 + n2 * 0.38;
          float d = smoothstep(0.36, 0.74, n * 0.80 + fall * 0.40 - 0.06);
          // 软粒子：低于地形的片元柔和淡出（无需深度纹理）
          float yy = p.y * vSize * vAsp;
          vec3 wp = vec3(
            vCenter.x + (vRight.x * p.x + vUp.x * p.y * vAsp) * vSize,
            vCenter.y + yy,
            vCenter.z + (vRight.z * p.x + vUp.z * p.y * vAsp) * vSize
          );
          float gy = groundY(wp.xz);
          float above = wp.y - gy;
          // 谷雾：1.9m 软相交，避免雾团穿过地面
          float gFade = smoothstep(0.0, 1.9, above);
          float dist = distance(wp, cameraPosition);
          // 镜头 8m 内淡出，避免雾团糊满屏幕
          float nearFade = smoothstep(8.0, 28.0, dist);
          float farFade = 1.0 - smoothstep(150.0, 240.0, dist);
          float a = vPulse * uMistAmount * fall * d * gFade * nearFade * farFade;
          float shade = 0.80 + 0.28 * smoothstep(0.25, 1.0, vUv.y);
          gl_FragColor = vec4(uMistColor * shade, clamp(a, 0.0, 1.0));
        }`,
    });
    const mesh = new THREE.Mesh(g, m);
    mesh.renderOrder = 2;
    mesh.name = 'ambient-mist';
    add(mesh);
    geos.push(g); mats.push(m);
    return mesh;
  })();

  /* ========================================================================
   * 5) 远处鸟群（两队沿椭圆航线盘旋 + 片元程序化扇翅）
   * ====================================================================== */
  const birdU = {
    uTime: shared.uTime, uScale: shared.uScale,
    uBirdAlpha: { value: 1 },
    uBirdColor: { value: new THREE.Vector3(0.03, 0.035, 0.05) },
  };
  const birds = (() => {
    const pos = new Float32Array(BIRD_N * 3);
    const aBird = new Float32Array(BIRD_N * 4);
    const aJit = new Float32Array(BIRD_N * 4);
    let k = 0;
    const addFlock = (flock, rows) => {
      for (const [back, lat] of rows) {
        if (k >= BIRD_N) break;
        aBird[k * 4] = flock; aBird[k * 4 + 1] = back; aBird[k * 4 + 2] = lat; aBird[k * 4 + 3] = rnd();
        aJit[k * 4] = (rnd() - 0.5) * 3.2; aJit[k * 4 + 1] = (rnd() - 0.5) * 3.2; aJit[k * 4 + 2] = (rnd() - 0.5) * 2.4; aJit[k * 4 + 3] = 2.3 + rnd() * 0.9;
        k++;
      }
    };
    // 群 A：15 只，人字队形
    const rowsA = [[0, 0]];
    for (let r = 1; r <= 7; r++) { rowsA.push([-r * 2.7, r * 1.85]); rowsA.push([-r * 2.7, -r * 1.85]); }
    addFlock(0, rowsA);
    // 群 B：9 只
    const rowsB = [[0, 0]];
    for (let r = 1; r <= 4; r++) { rowsB.push([-r * 2.4, r * 1.6]); rowsB.push([-r * 2.4, -r * 1.6]); }
    addFlock(1, rowsB);

    const g = new THREE.BufferGeometry();
    g.setAttribute('position', new THREE.BufferAttribute(pos, 3));
    g.setAttribute('aBird', new THREE.BufferAttribute(aBird, 4));
    g.setAttribute('aJit', new THREE.BufferAttribute(aJit, 4));
    const m = new THREE.ShaderMaterial({
      transparent: true, depthWrite: false, blending: THREE.NormalBlending,
      uniforms: birdU,
      vertexShader: `
        uniform float uTime; uniform float uScale; uniform float uBirdAlpha;
        attribute vec4 aBird; attribute vec4 aJit;
        varying float vAlpha; varying float vPhase; varying float vFlapSpd;
        void main() {
          float t = uTime;
          vec3 center; vec2 heading;
          if (aBird.x < 0.5) {
            float ang = t * 0.036 + 0.6;
            center = vec3(8.0 + cos(ang) * 88.0, 33.0 + 2.5 * sin(t * 0.13), -18.0 + sin(ang) * 74.0);
            heading = normalize(vec2(-sin(ang) * 88.0, cos(ang) * 74.0));
          } else {
            float ang = t * 0.029 + 3.6;
            center = vec3(-38.0 + cos(ang) * 66.0, 43.0 + 2.0 * sin(t * 0.11 + 1.0), 62.0 + sin(ang) * 52.0);
            heading = normalize(vec2(-sin(ang) * 66.0, cos(ang) * 52.0));
          }
          vec2 perp = vec2(-heading.y, heading.x);
          float ph = aBird.w * 6.2831;
          vec3 wp = center + vec3(
            heading.x * aBird.y + perp.x * aBird.z + aJit.x,
            aBird.y * 0.10 + aJit.z + sin(t * 0.7 + ph) * 0.9,
            heading.y * aBird.y + perp.y * aBird.z + aJit.y
          );
          vec4 mv = viewMatrix * vec4(wp, 1.0);
          gl_Position = projectionMatrix * mv;
          float dist = max(1.0, -mv.z);
          gl_PointSize = clamp(aJit.w * uScale / dist, 3.0, 64.0);
          float fade = 1.0 - smoothstep(170.0, 290.0, dist);
          vAlpha = uBirdAlpha * fade * 0.82;
          vPhase = aBird.w;
          vFlapSpd = 4.4 + fract(aBird.w * 7.31) * 2.0;
        }`,
      fragmentShader: `
        uniform float uTime; uniform vec3 uBirdColor;
        varying float vAlpha; varying float vPhase; varying float vFlapSpd;
        void main() {
          vec2 p = gl_PointCoord - 0.5;
          p.x *= 2.0; p.y = -p.y * 2.0;
          float ax = abs(p.x);
          if (ax > 1.0) discard;
          float flap = sin(uTime * vFlapSpd + vPhase * 6.2831);
          float tipY = 0.10 - 0.52 * flap;
          float yc = tipY * pow(ax, 1.55) + 0.22 * (0.5 + 0.5 * flap) * (ax * (1.0 - ax)) * 2.0;
          float th = 0.25 * pow(1.0 - ax, 1.25) + 0.055;
          float wing = 1.0 - smoothstep(th * 0.45, th, abs(p.y - yc));
          float bx = p.x / 0.16, by = (p.y + 0.03) / 0.32;
          float body = 1.0 - smoothstep(0.6, 1.0, sqrt(bx * bx + by * by));
          float a = max(wing, body) * vAlpha;
          if (a < 0.01) discard;
          gl_FragColor = vec4(uBirdColor, a);
        }`,
    });
    const p = new THREE.Points(g, m);
    p.renderOrder = 2.4;
    p.name = 'ambient-birds';
    add(p);
    geos.push(g); mats.push(m);
    return p;
  })();

  if (scene) scene.add(group);

  /* ============================ 状态 / 天气 / 更新 ============================ */
  let weatherId = opts.weather && LOOKS[opts.weather] ? opts.weather : 'clear';
  const cur = cloneLook(LOOKS[weatherId]);
  const tgt = cloneLook(LOOKS[weatherId]);
  let rendererRef = opts.renderer || null;
  let p11 = 1.025;
  if (opts.camera && opts.camera.isPerspectiveCamera && opts.camera.projectionMatrix) {
    p11 = opts.camera.projectionMatrix.elements[5] || 1.025;
  }
  let elapsed = 0;

  function applyLook() {
    dustU.uDustAlpha.value = cur.dust * intensity;
    dustU.uDustColor.value.set(cur.dustColor[0], cur.dustColor[1], cur.dustColor[2]);
    windU.uWindAlpha.value = cur.wind * intensity;
    windU.uWindTint.value.set(0.55 + 0.40 * cur.dustColor[0], 0.55 + 0.38 * cur.dustColor[1], 0.52 + 0.3 * cur.dustColor[2]);
    leafU.uLeafAlpha.value = cur.leaf * Math.min(1, intensity + 0.2);
    mistU.uMistAmount.value = cur.mist * intensity;
    mistU.uMistColor.value.set(cur.mistColor[0], cur.mistColor[1], cur.mistColor[2]);
    birdU.uBirdAlpha.value = cur.bird * Math.min(1, intensity + 0.5);
  }
  applyLook();

  let camRef = opts.camera || null;
  function updateScale() {
    const g = typeof window !== 'undefined' ? window.__game : null;
    const r = rendererRef || (g ? g.renderer : null);
    let bufH = typeof window !== 'undefined' ? window.innerHeight : 900;
    if (r && r.domElement) { rendererRef = r; bufH = r.domElement.height || bufH; }
    if (!bufH) bufH = 900;
    // 投影矩阵随 FOV（速度拉伸/氮气）变化时，点精灵像素尺寸同步校正
    const cam = camRef || (g ? g.camera : null);
    if (cam && cam.projectionMatrix) { camRef = cam; p11 = cam.projectionMatrix.elements[5] || p11; }
    shared.uScale.value = bufH * 0.5 * p11;
  }
  updateScale();

  return {
    group,
    meshes: { dust, windLines, leaves, mist, birds },
    counts: {
      dust: DUST_N, windLines: WIND_N, leaves: LEAF_N,
      mist: mist.geometry.instanceCount, birds: BIRD_N,
    },
    /** 每帧推进（相机更新之后调用；只改 uniform，无粒子 CPU 循环） */
    update(dt) {
      const d = Math.min(0.05, Math.max(0, dt || 0));
      elapsed += d;
      // 时间：着色器用 uTime；沙盒里 dt 跳变时也保持单调
      shared.uTime.value += d;
      // 天气外观平滑过渡（~1.2s）
      const k = 1 - Math.exp(-d * 1.8);
      for (const key of LOOK_KEYS) cur[key] += (tgt[key] - cur[key]) * k;
      for (let i = 0; i < 3; i++) cur.mistColor[i] += (tgt.mistColor[i] - cur.mistColor[i]) * k;
      for (let i = 0; i < 3; i++) cur.dustColor[i] += (tgt.dustColor[i] - cur.dustColor[i]) * k;
      applyLook();
      updateScale();
    },
    /** 窗口尺寸/像素比变化时调用（update 内也会自动校正，可不接） */
    resize() { updateScale(); },
    /** 切换天气外观：'clear' | 'sunset' | 'overcast' | 'fog' | 'night' */
    setWeather(id) {
      if (!LOOKS[id]) return;
      weatherId = id;
      const l = LOOKS[id];
      for (const key of LOOK_KEYS) tgt[key] = l[key];
      for (let i = 0; i < 3; i++) { tgt.mistColor[i] = l.mistColor[i]; tgt.dustColor[i] = l.dustColor[i]; }
    },
    getWeather() { return weatherId; },
    /** 全局强度倍率（0 关闭，1 默认） */
    setIntensity(v) { if (Number.isFinite(v)) { intensity = Math.max(0, v); applyLook(); } },
    setVisible(v) { group.visible = !!v; },
    dispose() {
      if (group.parent) group.parent.remove(group);
      for (const g of geos) g.dispose();
      for (const m of mats) m.dispose();
      heightBake.texture.dispose();
      noiseTex.dispose();
    },
    stats() { return { time: elapsed, weather: weatherId, counts: this.counts }; },
  };
}

export default createAmbientFX;
