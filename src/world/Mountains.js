import * as THREE from 'three';

/**
 * Mountains —— 程序化远山山体生成（mountain-redo，无外部资源）。
 *
 * 目标：让远处看起来"真的是山"，而不是光滑的蓝色塑料锥 / 土包。
 *  1) 山形：每层两条山脊系统（前脊支脉 + 后脊主峰），两条脊线沿环向蜿蜒（不是正圆弧）；
 *     高度场 = Musgrave 脊状多重分形（脊状 + 权重反馈，细节向脊线聚集）× massif 包络
 *     （大隆起之间留出低鞍部）× 径向剖面（面向镜头的内坡长而缓、脊线处折成尖脊、
 *     背坡短而陡）+ 沿落线的冲沟/支脊 + 脊线碎峰。→ 多峰、山脊线、鞍部、沟壑。
 *  2) 材质反照率（顶点烘焙）：绝对雪线（噪声破边 + 陡壁挂不住雪露岩 + 雪线以下冲沟雪槽）、
 *     林线以下深绿针叶林（缓坡成片）、岩层条带（冷板岩 ↔ 暖灰岩 ↔ 浅色风化岩）。
 *  3) 光照（片元，线性 HDR，toneMapped:false；与 SkyMountains 的 uniforms 同源实时天气）：
 *     暖色直射光 × 投影阴影（太阳方位高度场 horizon-march，粗网格 + 双线性插值：
 *     山脊把影子投到邻坡/谷底）+ 冷色天空半球补光 × 曲率 AO。
 *  4) 大气透视：aAtmo = 层基础霾 + 山脚入雾（fade to haze）+ Exponential Height Fog，
 *     近层清透浓烈、远层淡蓝融进天空。
 *
 * 用法（由 SkyMountains.buildAlpineLayer 分支调用）：
 *   const mesh = buildMountainRange(cfg, T, uniforms, quality); // uniforms 与 ALPINE 着色器同源
 */

const TAU = Math.PI * 2;

function smoothstep(a, b, x) {
  const t = Math.max(0, Math.min(1, (x - a) / (b - a)));
  return t * t * (3 - 2 * t);
}

// ---------------------------------------------------------------- 噪声

const _GX = new Float32Array(16), _GY = new Float32Array(16);
for (let i = 0; i < 16; i++) { const a = (i / 16) * TAU + 0.37; _GX[i] = Math.cos(a); _GY[i] = Math.sin(a); }

function ihash2(x, y, seed) {
  let h = Math.imul(x | 0, 374761393) ^ Math.imul(y | 0, 668265263) ^ Math.imul(seed | 0, 1442695041);
  h = Math.imul(h ^ (h >>> 13), 1274126177);
  h ^= h >>> 16;
  return (h >>> 0) / 4294967296;
}

// 2D 梯度噪声；per > 0 时沿 x 以 per 个格为周期（环向首尾无缝）；输出 ≈ [-1, 1]
function gnoise(x, y, per, seed) {
  const xi = Math.floor(x), yi = Math.floor(y);
  const xf = x - xi, yf = y - yi;
  const u = xf * xf * xf * (xf * (xf * 6 - 15) + 10);
  const v = yf * yf * yf * (yf * (yf * 6 - 15) + 10);
  let x0 = xi, x1 = xi + 1;
  if (per > 0) { x0 = ((x0 % per) + per) % per; x1 = ((x1 % per) + per) % per; }
  let k = (ihash2(x0, yi, seed) * 16) | 0;
  const a = _GX[k] * xf + _GY[k] * yf;
  k = (ihash2(x1, yi, seed) * 16) | 0;
  const b = _GX[k] * (xf - 1) + _GY[k] * yf;
  k = (ihash2(x0, yi + 1, seed) * 16) | 0;
  const c = _GX[k] * xf + _GY[k] * (yf - 1);
  k = (ihash2(x1, yi + 1, seed) * 16) | 0;
  const d = _GX[k] * (xf - 1) + _GY[k] * (yf - 1);
  return ((a + (b - a) * u) * (1 - v) + (c + (d - c) * u) * v) * 1.5;
}

// 沿 x 周期的 fbm，输出 ≈ [-1, 1]
function fbmP(x, y, oct, per, seed) {
  let s = 0, amp = 0.5, f = 1, norm = 0;
  for (let i = 0; i < oct; i++) {
    s += gnoise(x * f, y * f + i * 17.3, per > 0 ? per * f : 0, seed + i * 131) * amp;
    norm += amp; amp *= 0.5; f *= 2;
  }
  return s / norm;
}

// Musgrave 脊状多重分形：脊线尖锐、谷底平滑、细节向脊线聚集；输出 0..~0.9
function ridgeP(x, y, oct, per, seed) {
  let s = 0, amp = 0.5, f = 1, weight = 1, norm = 0;
  for (let i = 0; i < oct; i++) {
    let n = 1 - Math.abs(gnoise(x * f, y * f + i * 9.1, per > 0 ? per * f : 0, seed + i * 131));
    n *= n;
    n *= weight;
    weight = Math.min(1, Math.max(0, n * 1.9));
    s += n * amp; norm += amp; amp *= 0.52; f *= 2;
  }
  return s / norm;
}

// ---------------------------------------------------------------- 高度场

// 归一化高度函数 h(x, t)：x = 环向坐标（周期 P），t ∈ [0,1] 径向（0 内脚 → 1 外脚）。
function makeRangeField(cfg) {
  const P = cfg.period, seed = cfg.seed, sharp = cfg.sharp ?? 1.0;
  const pMain = 1.15 + 0.45 * sharp;
  // 两条山脊系统的脊线位置（t 坐标）随 θ 蜿蜒 → 山脊不是同心圆弧
  const tcMain = (x) => 0.61 + 0.085 * gnoise(x, 3.1, P, seed + 601) + 0.035 * gnoise(x * 3, 8.4, P * 3, seed + 607);
  const tcFront = (x) => 0.30 + 0.07 * gnoise(x + 0.4, 5.7, P, seed + 613);

  function height(x, t) {
    // 径向坐标扰动：剖面不是等距同心带
    const tw = t + 0.030 * gnoise(x * 2 + 0.3, t * 2.2, P * 2, seed + 37) + 0.012 * gnoise(x * 4, t * 6, P * 4, seed + 41);

    // 主脊系统：domain warp + 脊状分形 + massif 包络（大隆起之间留鞍部）+ 天际线碎峰
    const xM = x + 0.40 * gnoise(x, 1.7, P, seed + 11) + 0.14 * gnoise(x * 2, 4.2, P * 2, seed + 13);
    let EM = ridgeP(xM, 6.3, 5, P, seed + 17);
    EM *= 0.30 + 0.70 * smoothstep(0.16, 0.74, 0.5 + 0.5 * gnoise(xM + 0.37, 2.9, P, seed + 19));
    // 山体肩部：中尺度脊状调制 → 大隆起上长出次级峰肩，而不是一整块光滑穹顶
    EM *= 0.80 + 0.20 * smoothstep(0.18, 0.70, ridgeP(x * 2 + 0.31, 4.4, 2, P * 2, seed + 57));
    EM += 0.085 * (ridgeP(x * 8, 3.9, 3, P * 8, seed + 53) - 0.40) * smoothstep(0.10, 0.50, EM);

    // 前脊系统：更矮、更碎的近侧支脉
    const xF = x + 0.5 * gnoise(x + 0.6, 7.7, P, seed + 23);
    let EF = ridgeP(xF, 12.1, 4, P, seed + 29);
    EF *= 0.40 + 0.60 * smoothstep(0.14, 0.72, 0.5 + 0.5 * gnoise(xF + 0.61, 9.3, P, seed + 31));

    // 径向剖面：内坡（面向镜头/场地）长而缓，脊线处折成尖脊，背坡短而陡
    const dM = tw - tcMain(x), dF = tw - tcFront(x);
    const PM = dM < 0 ? Math.pow(Math.max(0, 1 + dM / 0.58), pMain) : Math.pow(Math.max(0, 1 - dM / 0.29), pMain * 1.2);
    const PF = dF < 0 ? Math.pow(Math.max(0, 1 + dF / 0.32), 1.5) : Math.pow(Math.max(0, 1 - dF / 0.22), 1.8);

    let h = EM * PM + 0.55 * EF * PF * (1 - 0.5 * EM * PM);

    // 冲沟与支脊（沿落线方向的肋状冲刷）：坡面中段最强，脊线/山脚归零
    if (PM > 0.002) {
      const rib = ridgeP(x * 5 + t * 1.1, 2.4 + t * 2.6, 3, P * 5, seed + 43);
      h += 0.33 * (rib - 0.44) * 4 * PM * (1 - PM);
      h += 0.034 * fbmP(x * 13, t * 8, 3, P * 13, seed + 47) * (0.3 + PM); // 细碎岩面
    }
    if (PF > 0.002) {
      const ribF = ridgeP(x * 7 + t * 0.9, 4.6 + t * 3.1, 3, P * 7, seed + 59);
      h += 0.24 * (ribF - 0.44) * 4 * PF * (1 - PF);
    }
    return h > 0 ? h : 0;
  }

  // 归一化：让 peak 表示"最高峰顶相对 base 的真实高度"（原始分形输出只到 0.5~0.85）。
  let mx = 0;
  for (let i = 0; i < 128; i++) {
    const x = (i / 128) * P;
    for (let j = 0; j <= 8; j++) { const h = height(x, j / 8); if (h > mx) mx = h; }
  }
  const inv = mx > 0 ? 1 / (mx * 0.985) : 1;
  return { height: (x, t) => height(x, t) * inv };
}

// 太阳投影阴影：从粗网格上的山体表面点沿太阳水平方位步进采样高度场，
// 前方地形仰角超过太阳仰角 → 处于山脊投影中（1=全亮，0=全影）。软过渡给半影。
function buildShadowField(field, cfg, sunDir, NA, NR) {
  const NAs = 128, NRs = 8;
  const out = new Float32Array((NAs + 1) * (NRs + 1));
  const sHor = Math.hypot(sunDir.x, sunDir.z) || 1;
  const sx = sunDir.x / sHor, sz = sunDir.z / sHor;
  const tanE = sunDir.y / sHor;
  const P = cfg.period, base = cfg.base, peak = cfg.peak, r0 = cfg.r, thick = cfg.thick;
  // 远山随世界规模整体外扩时，投影步进也按径向倍率同步放大，避免大世界只算近处阴影。
  const radialScale = cfg._scale ?? 1;
  const STEPS = [8, 18, 32, 50, 74, 104, 142, 190, 250, 330].map((d) => d * radialScale);
  const w = NRs + 1;
  for (let i = 0; i <= NAs; i++) {
    const u = i / NAs, a0 = u * TAU;
    const c0 = Math.cos(a0), s0 = Math.sin(a0);
    for (let j = 0; j <= NRs; j++) {
      const t0 = j / NRs;
      const y0 = base + peak * field.height(u * P, t0);
      const rr = r0 + (t0 - 0.5) * thick;
      const px = c0 * rr, pz = s0 * rr;
      let maxRise = -9;
      for (let k = 0; k < STEPS.length; k++) {
        const d = STEPS[k];
        const qx = px + sx * d, qz = pz + sz * d;
        const tq = (Math.hypot(qx, qz) - r0) / thick + 0.5;
        if (tq < -0.04 || tq > 1.04) continue;
        let aq = Math.atan2(qz, qx); if (aq < 0) aq += TAU;
        const yq = base + peak * field.height((aq / TAU) * P, tq < 0 ? 0 : tq > 1 ? 1 : tq);
        const rise = (yq - y0) / d;
        if (rise > maxRise) maxRise = rise;
      }
      out[i * w + j] = 1 - smoothstep(tanE - 0.035, tanE + 0.085, maxRise);
    }
  }
  return { data: out, NAs, NRs };
}

// ---------------------------------------------------------------- 着色器（线性 HDR 输出）

const VERT = /* glsl */ `
attribute vec3 aAlbedo;
attribute float aAtmo;
attribute float aShadow;
attribute float aAO;
varying vec3 vNormal;
varying vec3 vAlbedo;
varying float vAtmo;
varying float vShadow;
varying float vAO;
void main() {
  vNormal = normal;
  vAlbedo = aAlbedo;
  vAtmo = aAtmo;
  vShadow = aShadow;
  vAO = aAO;
  gl_Position = projectionMatrix * modelViewMatrix * vec4(position, 1.0);
}
`;

const FRAG = /* glsl */ `
uniform vec3 uSunDir;
uniform vec3 uSunColor;
uniform float uSunIntensity;
uniform vec3 uAmbSky;
uniform vec3 uAmbGround;
uniform vec3 uHaze;
uniform float uHazeStrength;
uniform vec3 uTint;
varying vec3 vNormal;
varying vec3 vAlbedo;
varying float vAtmo;
varying float vShadow;
varying float vAO;
void main() {
  vec3 N = normalize(vNormal);
  if (N.y < 0.0) N = -N;
  float ndl = dot(N, uSunDir);
  float dif = max(ndl, 0.0);
  dif = dif * (0.70 + 0.30 * dif);          // 受光面反差略加强，坡面转折更立体
  dif *= vShadow;                            // 山脊投影：背光坡 / 谷底进入阴影
  // 冷色天空半球补光（越高越蓝、越低越暗）× 曲率 AO；阴影内不至于死黑
  vec3 amb = mix(uAmbGround, uAmbSky, clamp(N.y * 0.5 + 0.5, 0.0, 1.0)) * (vAO * 3.05);
  vec3 lit = vAlbedo * (amb + uSunColor * uSunIntensity * dif) * uTint;
  // 大气透视：烘焙的距离 + 山脚 + 高度雾权重融入天际霾色（山脚/远山融入，峰顶清透）
  float a = clamp(vAtmo * uHazeStrength, 0.0, 0.96);
  gl_FragColor = vec4(mix(lit, uHaze, a), 1.0);
}
`;

// ---------------------------------------------------------------- 网格构建

/**
 * @param {object} cfg  层参数：r, thick, peak, base, period, sharp, snowY, treeY, atmo, seed
 * @param {object} T    THEMES[theme]
 * @param {object} uniforms SkyMountains 共享天气 uniform
 * @param {string} quality 'high' | 'low'
 */
export function buildMountainRange(cfg, T, uniforms, quality) {
  const NA = quality === 'low' ? 320 : (cfg.na ?? 768);
  const NR = quality === 'low' ? 10 : (cfg.nr ?? 24);
  const P = cfg.period, base = cfg.base, peak = cfg.peak, r0 = cfg.r, thick = cfg.thick;
  const rows = NR + 1, count = (NA + 1) * rows;
  const field = makeRangeField(cfg);

  // ---- 1) 高度场 → 顶点
  const pos = new Float32Array(count * 3);
  const H = new Float32Array(count);
  for (let i = 0; i <= NA; i++) {
    const u = i / NA, a = u * TAU, ca = Math.cos(a), sa = Math.sin(a), x = u * P;
    for (let j = 0; j <= NR; j++) {
      const t = j / NR;
      const y = base + peak * field.height(x, t);
      const rad = r0 + (t - 0.5) * thick;
      const k = i * rows + j;
      H[k] = y;
      pos[k * 3] = ca * rad; pos[k * 3 + 1] = y; pos[k * 3 + 2] = sa * rad;
    }
  }
  const idx = new Uint32Array(NA * NR * 6);
  let ii = 0;
  for (let i = 0; i < NA; i++) {
    for (let j = 0; j < NR; j++) {
      const a0 = i * rows + j, a1 = (i + 1) * rows + j;
      idx[ii++] = a0; idx[ii++] = a1; idx[ii++] = a0 + 1;
      idx[ii++] = a0 + 1; idx[ii++] = a1; idx[ii++] = a1 + 1;
    }
  }
  const geo = new THREE.BufferGeometry();
  geo.setAttribute('position', new THREE.BufferAttribute(pos, 3));
  geo.setIndex(new THREE.BufferAttribute(idx, 1));
  geo.computeVertexNormals();

  // ---- 2) 投影阴影场（粗网格 + 双线性采样）
  const sh = buildShadowField(field, cfg, uniforms.uSunDir.value, NA, NR);
  const shW = sh.NRs + 1;
  const sampleShadow = (fi, fj) => {
    const fx = (fi / NA) * sh.NAs, fy = (fj / NR) * sh.NRs;
    const ix = Math.min(sh.NAs - 1, Math.floor(fx)), iy = Math.min(sh.NRs - 1, Math.floor(fy));
    const tx = fx - ix, ty = fy - iy, d = sh.data, o = ix * shW + iy;
    return (d[o] * (1 - tx) + d[o + shW] * tx) * (1 - ty) + (d[o + 1] * (1 - tx) + d[o + shW + 1] * tx) * ty;
  };

  // ---- 3) 反照率 + AO + 大气透视权重烘焙
  const pal = T.terrain.palette || {};
  const rockA = new THREE.Color(pal.rockDark ?? 0x4a5466);   // 冷暗板岩
  const rockB = new THREE.Color(pal.rockMid ?? 0x7e7872);    // 中性灰岩
  const rockC = new THREE.Color(pal.rockWarm ?? 0xa09080);   // 暖色风化岩 / 碎屑
  const vegA = new THREE.Color(pal.vegDark ?? 0x1e3226);     // 深针叶林
  const vegB = new THREE.Color(pal.vegLight ?? 0x3f5a35);    // 亮林 / 山地草甸
  const snowC = new THREE.Color(pal.snow ?? 0xf3f7fc);
  const fog = { ...T.fog, density: T.fog.density / (cfg._scale ?? 1) };

  const albedo = new Float32Array(count * 3);
  const atmo = new Float32Array(count);
  const shadow = new Float32Array(count);
  const aoArr = new Float32Array(count);
  const nrm = geo.attributes.normal;
  const col = new THREE.Color(), tmp = new THREE.Color();
  const snowY = cfg.snowY ?? 1e9, treeY = cfg.treeY ?? -1e9;
  const atmoBase = cfg.atmo ?? 0.2;
  const seed = cfg.seed;
  const lapScale = 1 / (peak * 0.05);

  for (let i = 0; i <= NA; i++) {
    const x = (i / NA) * P;
    for (let j = 0; j <= NR; j++) {
      const k = i * rows + j;
      const y = H[k];
      const ny = Math.abs(nrm.getY(k));

      // 曲率：比四邻低 → 冲沟/凹地（AO 遮蔽 + 积雪槽）；比四邻高 → 支脊
      const kL = (i - 2 + NA) % NA * rows + j, kR = (i + 2) % NA * rows + j;
      const kU = i * rows + Math.min(NR, j + 1), kD = i * rows + Math.max(0, j - 1);
      const lap = (H[kL] + H[kR] + H[kU] + H[kD] - 4 * y) * lapScale;
      const gully = Math.max(-1, Math.min(1, lap)); // >0 凹（沟），<0 凸（脊）
      const ao = Math.max(0.55, Math.min(1.05, 0.88 - 0.32 * Math.max(0, gully) + 0.10 * Math.max(0, -gully)));

      // 噪声（周期与环向一致）
      const n1 = fbmP(x * 2, y * 0.045, 3, P * 2, seed + 71);         // 中尺度斑块
      const n2 = fbmP(x * 5 + 3.1, y * 0.085, 3, P * 5, seed + 73);   // 细碎纹理
      const strata = smoothstep(-0.30, 0.30, fbmP(x * 2 + 0.7, y * 0.115, 3, P * 2, seed + 77)); // 岩层条带

      // 岩石：冷板岩 ↔ 灰岩 ↔ 暖风化岩
      col.copy(rockA).lerp(rockB, strata);
      col.lerp(rockC, smoothstep(0.10, 0.62, 0.5 + 0.5 * n1) * 0.30);
      // 陡壁更暗更冷（新鲜裸岩），缓坡偏碎屑暖灰
      col.multiplyScalar(1 - 0.32 * (1 - smoothstep(0.38, 0.86, ny)));

      // 植被：林线以下 + 缓坡 + 噪声成片（针叶林）
      if (y < treeY + 28) {
        let veg = 1 - smoothstep(treeY - 9, treeY + 13, y + 10 * n1);
        veg *= smoothstep(0.28, 0.68, ny + 0.22 * n2);
        veg *= smoothstep(-0.42, 0.12, n2 + 0.35 * n1);
        if (veg > 0) {
          tmp.copy(vegA).lerp(vegB, smoothstep(-0.35, 0.45, n1));
          col.lerp(tmp, Math.min(1, veg * 0.95));
        }
      }

      // 雪：绝对雪线 + 噪声扰动；陡壁挂不住雪（露出深色岩壁条带）；雪线以下冲沟挂雪槽
      if (y > snowY - 42) {
        let snow = smoothstep(snowY - 6, snowY + 12, y + 12 * n1 + 5 * n2);
        snow *= smoothstep(0.34, 0.70, ny + 0.24 * n2 + 0.08 * n1);
        if (y < snowY + 2) {
          const couloir = smoothstep(snowY - 30, snowY + 2, y) * smoothstep(0.12, 0.5, gully) * 0.9;
          if (couloir > snow) snow = couloir;
        }
        if (snow > 0) {
          // 雪面自身也有明暗/脏雪变化：近雪线混入岩粉、整体略随噪声起伏（避免大片死白）
          tmp.copy(snowC).lerp(rockB, smoothstep(0.25, 0.75, n2) * 0.16).multiplyScalar(0.92 + 0.09 * n1);
          col.lerp(tmp, Math.min(1, snow));
        }
      }

      // 大气透视权重 = 层基础霾 + 山脚入雾 + 高度雾
      const relY = (y - base) / peak;
      const footFade = 1 - smoothstep(0.03, 0.42, relY);
      const dh = Math.max(y - fog.baseY, 0);
      const hf = 1 - Math.exp(-fog.density * r0 * Math.exp(-dh * fog.falloff));
      let at = atmoBase + (1 - atmoBase) * (0.74 * footFade + 0.30 * hf);
      at = Math.min(0.95, at);

      albedo[k * 3] = col.r; albedo[k * 3 + 1] = col.g; albedo[k * 3 + 2] = col.b;
      atmo[k] = at;
      shadow[k] = sampleShadow(i, j);
      aoArr[k] = ao;
    }
  }

  geo.setAttribute('aAlbedo', new THREE.BufferAttribute(albedo, 3));
  geo.setAttribute('aAtmo', new THREE.BufferAttribute(atmo, 1));
  geo.setAttribute('aShadow', new THREE.BufferAttribute(shadow, 1));
  geo.setAttribute('aAO', new THREE.BufferAttribute(aoArr, 1));

  const mat = new THREE.ShaderMaterial({
    name: 'MountainRange',
    uniforms,
    vertexShader: VERT,
    fragmentShader: FRAG,
    side: THREE.DoubleSide,
    fog: false,
    toneMapped: false,
  });
  const mesh = new THREE.Mesh(geo, mat);
  mesh.frustumCulled = false;
  return mesh;
}
