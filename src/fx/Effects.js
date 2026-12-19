import * as THREE from 'three';

const MAX = 2400;        // 池 A：普通混合点精灵（泥浆 / 沙石 / 尘土 / 胎烟）
const MAX_GLOW = 800;    // 池 B：加色混合点精灵（排气尾焰 / 升挡回火 / 氮气蓝焰 / 火星）
const MAX_STREAK = 170;  // 风线（LineSegments，每根 2 顶点）

const BASE = {
  mud: [0.36, 0.25, 0.14], gravel: [0.72, 0.64, 0.49],
  asphalt: [0.56, 0.58, 0.62], dry: [0.68, 0.60, 0.46],
  rock: [0.55, 0.55, 0.58], grass: [0.42, 0.53, 0.30],
  smoke: [0.84, 0.83, 0.81],
};

// 排气尾管在车体局部坐标的位置：实测（正后方机位投影标定）中置三出尾管最外侧两根
// 管口中心 ≈ (±0.135, -0.55, 2.36)；发射点再往车后挪 4cm，避免粒子生在金属管内被深度遮挡
const EXHAUST = { x: 0.135, y: -0.55, z: 2.40 };

const clamp = (x, a, b) => (x < a ? a : x > b ? b : x);
const smoothstep = (e0, e1, x) => { const t = clamp((x - e0) / (e1 - e0), 0, 1); return t * t * (3 - 2 * t); };
const rand = (a, b) => a + Math.random() * (b - a);
const mix = (a, b, t) => a + (b - a) * t;
const VIEW_H = () => (typeof window !== 'undefined' ? window.innerHeight : 1080);

// 驱动尾焰/风线用的临时量（模块级复用，零分配）
const TMP_Q = new THREE.Quaternion();
const TMP_F = new THREE.Vector3();
const TMP_R = new THREE.Vector3();
const TMP_U = new THREE.Vector3();
const TMP_DIR = new THREE.Vector3();
const TMP_RC = new THREE.Vector3();
const TMP_UC = new THREE.Vector3();
const TMP_WUP = new THREE.Vector3(0, 1, 0);

/**
 * 粒子特效系统（fx + accel-feedback）。
 *
 *  池 A（NormalBlending 点精灵）：泥块 / 沙石 / 扬尘 / 胎烟，共用 emit(type,…) / burst(type,…) 接口。
 *      · 胎烟：浅灰白、大尺寸、低密度、边膨胀边缓慢上飘（aKind>0.5 时片元用噪声扰动边缘，不再是"贴纸圆"）。
 *  池 B（AdditiveBlending 点精灵）：全油门尾焰、升挡回火、氮气蓝焰、火星；HDR 亮度交给 Bloom 泛光。
 *  风线（LineSegments）：高速/氮气时从镜头前方两侧向后掠过的速度线，世界空间运动，纯加色。
 *
 *  驱动方式：每帧 update(dt) 里通过 window.__game 懒解析车辆与相机（也支持 attach(vehicle, camera)），
 *  读 vehicle._lastControls / wheels / boost / gear 等只读字段 —— 不需要改 main.js / Vehicle.js。
 *  性能：3 个 draw call（原本 1 个），CPU 仅遍历 2400+800+170 个槽位；无每帧堆分配。
 */
export class Effects {
  constructor(scene) {
    this.scene = scene;
    this.cursor = 0;
    this._emitAcc = 0;

    /* ============================ 池 A：普通混合 ============================ */
    this.pos = new Float32Array(MAX * 3);
    this.vel = new Float32Array(MAX * 3);
    this.col = new Float32Array(MAX * 3);
    this.alpha = new Float32Array(MAX);
    this.size = new Float32Array(MAX);
    this.life = new Float32Array(MAX);
    this.maxLife = new Float32Array(MAX);
    this.drag = new Float32Array(MAX);    // 1/s 速度阻尼（烟用，泥石为 0）
    this.grow = new Float32Array(MAX);    // m/s 粒径膨胀率（烟用）
    this.grav = new Float32Array(MAX);    // 重力系数（泥石 0.85，烟 ~0.07）
    this.kindA = new Float32Array(MAX);   // 0 泥石/尘粒；>0.5 烟团（数值-1 兼作噪声种子）
    this.peakA = new Float32Array(MAX);   // 烟团峰值不透明度

    const geoA = new THREE.BufferGeometry();
    geoA.setAttribute('position', new THREE.BufferAttribute(this.pos, 3));
    geoA.setAttribute('aColor', new THREE.BufferAttribute(this.col, 3));
    geoA.setAttribute('aAlpha', new THREE.BufferAttribute(this.alpha, 1));
    geoA.setAttribute('aSize', new THREE.BufferAttribute(this.size, 1));
    geoA.setAttribute('aKind', new THREE.BufferAttribute(this.kindA, 1));
    const matA = new THREE.ShaderMaterial({
      transparent: true, depthWrite: false, blending: THREE.NormalBlending,
      uniforms: { uScale: { value: VIEW_H() } },
      vertexShader: `
        attribute vec3 aColor; attribute float aAlpha; attribute float aSize; attribute float aKind;
        varying vec3 vC; varying float vA; varying float vK; uniform float uScale;
        void main(){
          vC=aColor; vA=aAlpha; vK=aKind;
          vec4 mv = modelViewMatrix * vec4(position,1.0);
          gl_Position = projectionMatrix * mv;
          gl_PointSize = clamp(aSize * uScale / max(1.0, -mv.z), 1.0, 150.0);
        }`,
      fragmentShader: `
        varying vec3 vC; varying float vA; varying float vK;
        float hash21(vec2 p){ return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453); }
        float vnoise(vec2 p){
          vec2 i = floor(p), f = fract(p);
          f = f * f * (3.0 - 2.0 * f);
          return mix(mix(hash21(i), hash21(i + vec2(1.0, 0.0)), f.x),
                     mix(hash21(i + vec2(0.0, 1.0)), hash21(i + vec2(1.0, 1.0)), f.x), f.y);
        }
        void main(){
          vec2 d = gl_PointCoord - 0.5;
          float r = length(d);
          if(r > 0.5) discard;
          if(vK > 0.5){
            // 胎烟：两阶噪声把圆边打散成絮状烟团
            float n = vnoise(gl_PointCoord * 5.0 + vK * 3.7) * 0.6 + vnoise(gl_PointCoord * 10.0 + vK) * 0.4;
            float edge = smoothstep(0.5, 0.1, r + (n - 0.5) * 0.26);
            float a = vA * edge * (0.45 + 0.75 * n);
            gl_FragColor = vec4(vC * (0.82 + 0.3 * n), a);
          } else {
            float a = vA * smoothstep(0.5, 0.08, r);
            gl_FragColor = vec4(vC, a);
          }
        }`,
    });
    this.points = new THREE.Points(geoA, matA);
    this.points.frustumCulled = false;
    this.points.renderOrder = 4;
    this.points.name = 'fx-surface';
    scene.add(this.points);
    this.geo = geoA;
    this.mat = matA;

    /* ============================ 池 B：加色混合（尾焰/火星） ============================ */
    this.gPos = new Float32Array(MAX_GLOW * 3);
    this.gVel = new Float32Array(MAX_GLOW * 3);
    this.gCol = new Float32Array(MAX_GLOW * 3);
    this.gAlpha = new Float32Array(MAX_GLOW);
    this.gSize = new Float32Array(MAX_GLOW);
    this.gLife = new Float32Array(MAX_GLOW);
    this.gMax = new Float32Array(MAX_GLOW);
    this.gKind = new Float32Array(MAX_GLOW);  // 0 普通尾焰；1 火星；2 氮气尾焰
    this.gDrag = new Float32Array(MAX_GLOW);
    this.gGrav = new Float32Array(MAX_GLOW);
    this.gGrow = new Float32Array(MAX_GLOW);
    this.gCursor = 0;

    const geoB = new THREE.BufferGeometry();
    geoB.setAttribute('position', new THREE.BufferAttribute(this.gPos, 3));
    geoB.setAttribute('aColor', new THREE.BufferAttribute(this.gCol, 3));
    geoB.setAttribute('aAlpha', new THREE.BufferAttribute(this.gAlpha, 1));
    geoB.setAttribute('aSize', new THREE.BufferAttribute(this.gSize, 1));
    geoB.setAttribute('aKind', new THREE.BufferAttribute(this.gKind, 1));
    const matB = new THREE.ShaderMaterial({
      transparent: true, depthWrite: false, blending: THREE.AdditiveBlending,
      uniforms: { uScale: { value: VIEW_H() } },
      vertexShader: `
        attribute vec3 aColor; attribute float aAlpha; attribute float aSize; attribute float aKind;
        varying vec3 vC; varying float vA; varying float vK; uniform float uScale;
        void main(){
          vC=aColor; vA=aAlpha; vK=aKind;
          vec4 mv = modelViewMatrix * vec4(position,1.0);
          gl_Position = projectionMatrix * mv;
          gl_PointSize = clamp(aSize * uScale / max(0.6, -mv.z), 1.0, 140.0);
        }`,
      fragmentShader: `
        varying vec3 vC; varying float vA; varying float vK;
        void main(){
          vec2 d = gl_PointCoord - 0.5;
          float r = length(d);
          if(r > 0.5) discard;
          float fall = smoothstep(0.5, 0.03, r);
          float core = pow(fall, 4.0);
          vec3 hot = vK > 1.5 ? vec3(0.38, 0.8, 1.0) * 0.95 : vec3(1.0, 0.9, 0.72) * 1.35;
          vec3 col = vC + hot * core;
          gl_FragColor = vec4(col, vA * fall);
        }`,
    });
    this.glowPoints = new THREE.Points(geoB, matB);
    this.glowPoints.frustumCulled = false;
    this.glowPoints.renderOrder = 5;
    this.glowPoints.name = 'fx-glow';
    scene.add(this.glowPoints);
    this.geoB = geoB;
    this.matB = matB;

    /* ============================ 风线（LineSegments） ============================ */
    this.sPos = new Float32Array(MAX_STREAK * 6);
    this.sVel = new Float32Array(MAX_STREAK * 3);
    this.sCol = new Float32Array(MAX_STREAK * 6);
    this.sAlpha = new Float32Array(MAX_STREAK * 2);
    this.sLife = new Float32Array(MAX_STREAK);
    this.sMax = new Float32Array(MAX_STREAK);
    this.sPeak = new Float32Array(MAX_STREAK);
    this.sTail = new Float32Array(MAX_STREAK);   // 尾长/速度 = 秒，tail = head - vel * sTail
    this._sCursor = 0;
    this._streakDirty = false;

    const geoS = new THREE.BufferGeometry();
    geoS.setAttribute('position', new THREE.BufferAttribute(this.sPos, 3));
    geoS.setAttribute('aColor', new THREE.BufferAttribute(this.sCol, 3));
    geoS.setAttribute('aAlpha', new THREE.BufferAttribute(this.sAlpha, 1));
    const matS = new THREE.ShaderMaterial({
      transparent: true, depthWrite: false, blending: THREE.AdditiveBlending,
      vertexShader: `
        attribute vec3 aColor; attribute float aAlpha;
        varying vec3 vC; varying float vA;
        void main(){ vC=aColor; vA=aAlpha; gl_Position = projectionMatrix * modelViewMatrix * vec4(position,1.0); }`,
      fragmentShader: `
        varying vec3 vC; varying float vA;
        void main(){ gl_FragColor = vec4(vC, vA); }`,
    });
    this.streaks = new THREE.LineSegments(geoS, matS);
    this.streaks.frustumCulled = false;
    this.streaks.renderOrder = 6;
    this.streaks.name = 'fx-speedlines';
    scene.add(this.streaks);

    /* ============================ 驱动状态 ============================ */
    this.vehicle = null;
    this.camera = null;
    this.fxActive = false;
    this._flameAcc = 0;
    this._flameSide = 1;
    this._sparkAcc = 0;
    this._smokeAcc = [0, 0];
    this._streakAcc = 0;
    this._prevGear = -1;
    this._prevBoost = false;
    // 只读调试计数（探针用）
    this.driveStats = { flames: 0, sparks: 0, smoke: 0, backfires: 0, streaks: 0, boosts: 0 };
  }

  /** 可选显式注入（不调用也行：update 会从 window.__game 懒解析） */
  attach(vehicle, camera) { this.vehicle = vehicle || null; this.camera = camera || null; }

  /* ============================ 旧接口：表面粒子 ============================ */
  emit(type, point, velocity, intensity, dt) {
    // 按时间限流，避免固定步长下每帧狂喷
    this._emitAcc += dt * (18 + intensity * 55);
    const n = Math.min(5, Math.floor(this._emitAcc));
    if (n <= 0) return;
    this._emitAcc -= n;
    if (type === 'smoke') {
      for (let k = 0; k < n; k++) {
        this._smoke(point.x + rand(-0.3, 0.3), point.y + rand(0.05, 0.25), point.z + rand(-0.3, 0.3),
          velocity.x * 0.2 + rand(-0.8, 0.8), rand(1.0, 2.2), velocity.z * 0.2 + rand(-0.8, 0.8),
          rand(0.26, 0.5), rand(0.9, 1.6), rand(0.26, 0.42) * (0.55 + 0.45 * intensity));
      }
      return;
    }
    const base = BASE[type] || [0.6, 0.6, 0.6];
    for (let k = 0; k < n; k++) {
      const i = this.cursor; this.cursor = (this.cursor + 1) % MAX;
      const i3 = i * 3;
      this.pos[i3] = point.x + (Math.random() - 0.5) * 0.35;
      this.pos[i3 + 1] = point.y + Math.random() * 0.12;
      this.pos[i3 + 2] = point.z + (Math.random() - 0.5) * 0.35;
      const sp = type === 'mud' ? 3.2 : type === 'gravel' ? 2.9 : 2.4;
      this.vel[i3] = velocity.x * 0.28 + (Math.random() - 0.5) * sp;
      this.vel[i3 + 1] = (type === 'mud' ? 2.2 : 3.0) * Math.random() + 1.0;
      this.vel[i3 + 2] = velocity.z * 0.28 + (Math.random() - 0.5) * sp;
      const j = (Math.random() - 0.5) * 0.12;
      this.col[i3] = base[0] + j; this.col[i3 + 1] = base[1] + j; this.col[i3 + 2] = base[2] + j;
      this.alpha[i] = 1;
      this.size[i] = type === 'mud' ? 0.10 + Math.random() * 0.13 : 0.07 + Math.random() * 0.11;
      this.maxLife[i] = this.life[i] = 0.5 + Math.random() * 0.65;
      this.drag[i] = 0; this.grow[i] = 0; this.grav[i] = 0.85; this.kindA[i] = 0; this.peakA[i] = 0;
    }
  }

  burst(type, point, count = 40) {
    // 颜色与 emit 共用同一张 base 色表（修复 burst('dry') 却喷出深褐泥色的问题）
    const c = BASE[type] || [0.42, 0.29, 0.16];
    for (let k = 0; k < count; k++) {
      const i = this.cursor; this.cursor = (this.cursor + 1) % MAX;
      const i3 = i * 3;
      this.pos[i3] = point.x + (Math.random() - 0.5) * 1.2;
      this.pos[i3 + 1] = point.y + Math.random() * 0.4;
      this.pos[i3 + 2] = point.z + (Math.random() - 0.5) * 1.2;
      this.vel[i3] = (Math.random() - 0.5) * 7;
      this.vel[i3 + 1] = 3 + Math.random() * 5;
      this.vel[i3 + 2] = (Math.random() - 0.5) * 7;
      const j = (Math.random() - 0.5) * 0.1;
      this.col[i3] = c[0] + j; this.col[i3 + 1] = c[1] + j; this.col[i3 + 2] = c[2] + j;
      this.alpha[i] = 1; this.size[i] = 0.09 + Math.random() * 0.14;
      this.maxLife[i] = this.life[i] = 0.7 + Math.random() * 0.8;
      this.drag[i] = 0; this.grow[i] = 0; this.grav[i] = 0.85; this.kindA[i] = 0; this.peakA[i] = 0;
    }
  }

  /* ============================ 新粒子原语 ============================ */
  /** 胎烟：大尺寸、低密度、膨胀上飘、长寿命 */
  _smoke(x, y, z, vx, vy, vz, size, life, peak) {
    const i = this.cursor; this.cursor = (this.cursor + 1) % MAX;
    const i3 = i * 3;
    this.pos[i3] = x; this.pos[i3 + 1] = y; this.pos[i3 + 2] = z;
    this.vel[i3] = vx; this.vel[i3 + 1] = vy; this.vel[i3 + 2] = vz;
    const b = BASE.smoke, j = rand(-0.045, 0.045);
    this.col[i3] = b[0] + j; this.col[i3 + 1] = b[1] + j; this.col[i3 + 2] = b[2] + j * 0.8;
    this.size[i] = size;
    this.life[i] = life; this.maxLife[i] = life;
    this.drag[i] = rand(1.2, 2.0);
    this.grow[i] = rand(1.5, 2.4);
    this.grav[i] = 0.06;
    this.kindA[i] = 1 + Math.random() * 3;   // 噪声种子
    this.peakA[i] = peak;
    this.alpha[i] = 0;
  }

  /** 加色粒子（尾焰 / 火星 / 氮气焰）。颜色在 update 中按寿命色带实时写入 */
  _glow(kind, x, y, z, vx, vy, vz, size, life, grow, drag, grav) {
    const i = this.gCursor; this.gCursor = (this.gCursor + 1) % MAX_GLOW;
    const i3 = i * 3;
    this.gPos[i3] = x; this.gPos[i3 + 1] = y; this.gPos[i3 + 2] = z;
    this.gVel[i3] = vx; this.gVel[i3 + 1] = vy; this.gVel[i3 + 2] = vz;
    this.gCol[i3] = 2.6; this.gCol[i3 + 1] = 2.0; this.gCol[i3 + 2] = 1.0;
    this.gKind[i] = kind;
    this.gSize[i] = size; this.gLife[i] = life; this.gMax[i] = life;
    this.gGrow[i] = grow; this.gDrag[i] = drag; this.gGrav[i] = grav;
    this.gAlpha[i] = 0.9;
    if (kind === 1) this.driveStats.sparks++; else this.driveStats.flames++;
  }

  /* ============================ 每帧更新 ============================ */
  update(dt) {
    if (!(dt > 0)) dt = 1 / 60;
    this._stepA(dt);
    this._stepGlow(dt);
    this._drive(dt);
    this._stepStreaks(dt);

    this.geo.attributes.position.needsUpdate = true;
    this.geo.attributes.aColor.needsUpdate = true;
    this.geo.attributes.aAlpha.needsUpdate = true;
    this.geo.attributes.aSize.needsUpdate = true;
    this.geo.attributes.aKind.needsUpdate = true;

    this.geoB.attributes.position.needsUpdate = true;
    this.geoB.attributes.aColor.needsUpdate = true;
    this.geoB.attributes.aAlpha.needsUpdate = true;
    this.geoB.attributes.aSize.needsUpdate = true;
    this.geoB.attributes.aKind.needsUpdate = true;
  }

  _stepA(dt) {
    const pos = this.pos, vel = this.vel, life = this.life, maxLife = this.maxLife;
    const alpha = this.alpha, size = this.size, drag = this.drag, grow = this.grow, grav = this.grav;
    const kindA = this.kindA, peakA = this.peakA;
    for (let i = 0; i < MAX; i++) {
      const l0 = life[i];
      if (l0 <= 0) { if (alpha[i] !== 0) alpha[i] = 0; continue; }
      const nl = l0 - dt;
      life[i] = nl;
      if (nl <= 0) { alpha[i] = 0; continue; }
      const i3 = i * 3;
      vel[i3 + 1] -= 9.81 * grav[i] * dt;
      const dg = drag[i];
      if (dg > 0) { const f = Math.exp(-dg * dt); vel[i3] *= f; vel[i3 + 1] *= f; vel[i3 + 2] *= f; }
      pos[i3] += vel[i3] * dt;
      pos[i3 + 1] += vel[i3 + 1] * dt;
      pos[i3 + 2] += vel[i3 + 2] * dt;
      const gr = grow[i];
      if (gr !== 0) size[i] = Math.min(3.6, size[i] + gr * dt);
      const t = nl / maxLife[i];            // 1 → 0
      if (kindA[i] > 0.5) {
        // 胎烟：快速鼓出 → 缓慢消散
        const age = 1 - t;
        alpha[i] = peakA[i] * Math.min(1, age * 9) * Math.pow(t, 1.35);
      } else {
        alpha[i] = Math.max(0, t * 0.9);
      }
    }
  }

  _stepGlow(dt) {
    const pos = this.gPos, vel = this.gVel, col = this.gCol, alpha = this.gAlpha, size = this.gSize;
    const life = this.gLife, max = this.gMax, kind = this.gKind, drag = this.gDrag, grav = this.gGrav, grow = this.gGrow;
    for (let i = 0; i < MAX_GLOW; i++) {
      const l0 = life[i];
      if (l0 <= 0) { if (alpha[i] !== 0) alpha[i] = 0; continue; }
      const nl = l0 - dt;
      life[i] = nl;
      if (nl <= 0) { alpha[i] = 0; continue; }
      const i3 = i * 3;
      vel[i3 + 1] -= 9.81 * grav[i] * dt;
      const dg = drag[i];
      if (dg > 0) { const f = Math.exp(-dg * dt); vel[i3] *= f; vel[i3 + 1] *= f; vel[i3 + 2] *= f; }
      pos[i3] += vel[i3] * dt;
      pos[i3 + 1] += vel[i3 + 1] * dt;
      pos[i3 + 2] += vel[i3 + 2] * dt;
      const gr = grow[i];
      if (gr !== 0) size[i] = Math.max(0.012, size[i] + gr * dt);

      const age = 1 - nl / max[i];          // 0 → 1
      const k = kind[i];
      let r, g, b, a;
      if (k < 0.5) {
        // 普通尾焰：白黄 → 橙 → 暗红
        if (age < 0.3) { const u = age / 0.3; r = mix(3.0, 2.3, u); g = mix(2.3, 0.95, u); b = mix(1.1, 0.16, u); }
        else { const u = clamp((age - 0.3) / 0.7, 0, 1); r = mix(2.3, 0.8, u); g = mix(0.95, 0.13, u); b = mix(0.16, 0.02, u); }
        a = 0.9 * Math.pow(1 - age, 1.3) * Math.min(1, age * 16 + 0.35);
      } else if (k < 1.5) {
        // 火星：亮橙点，迅速变暗
        const f = 1 - age;
        r = 2.4 * (0.5 + 0.5 * f); g = 1.25 * (0.35 + 0.65 * f); b = 0.35 * f + 0.08;
        a = 0.95 * f;
      } else {
        // 氮气尾焰：青白 → 亮蓝 → 紫蓝
        if (age < 0.3) { const u = age / 0.3; r = mix(1.1, 0.2, u); g = mix(2.3, 0.8, u); b = mix(3.6, 2.7, u); }
        else { const u = clamp((age - 0.3) / 0.7, 0, 1); r = mix(0.2, 0.24, u); g = mix(0.8, 0.24, u); b = mix(2.7, 1.5, u); }
        a = 0.92 * Math.pow(1 - age, 1.25) * Math.min(1, age * 16 + 0.4);
      }
      col[i3] = r; col[i3 + 1] = g; col[i3 + 2] = b;
      alpha[i] = a;
    }
  }

  _stepStreaks(dt) {
    let any = false;
    for (let i = 0; i < MAX_STREAK; i++) {
      let l = this.sLife[i];
      if (l <= 0) continue;
      const i3 = i * 3, i6 = i * 6, i2 = i * 2;
      l -= dt;
      this.sLife[i] = l;
      if (l <= 0) { this.sAlpha[i2] = 0; this.sAlpha[i2 + 1] = 0; any = true; continue; }
      any = true;
      const hx = this.sPos[i6] + this.sVel[i3] * dt;
      const hy = this.sPos[i6 + 1] + this.sVel[i3 + 1] * dt;
      const hz = this.sPos[i6 + 2] + this.sVel[i3 + 2] * dt;
      this.sPos[i6] = hx; this.sPos[i6 + 1] = hy; this.sPos[i6 + 2] = hz;
      const tl = this.sTail[i];
      this.sPos[i6 + 3] = hx - this.sVel[i3] * tl;
      this.sPos[i6 + 4] = hy - this.sVel[i3 + 1] * tl;
      this.sPos[i6 + 5] = hz - this.sVel[i3 + 2] * tl;
      const age = 1 - l / this.sMax[i];
      const a = this.sPeak[i] * Math.min(1, age * 7) * (1 - age);
      this.sAlpha[i2] = a; this.sAlpha[i2 + 1] = a * 0.2;
    }
    if (any || this._streakDirty) {
      this.streaks.geometry.attributes.position.needsUpdate = true;
      this.streaks.geometry.attributes.aColor.needsUpdate = true;
      this.streaks.geometry.attributes.aAlpha.needsUpdate = true;
      this._streakDirty = any;
    }
  }

  _resolveVehicle() {
    if (this.vehicle) return this.vehicle;
    if (typeof window === 'undefined') return null;
    const g = window.__game;
    if (g && g.vehicle && g.vehicle.effects === this) {
      this.vehicle = g.vehicle;
      if (!this.camera && g.camera) this.camera = g.camera;
    }
    return this.vehicle;
  }

  /* ============================ 车况驱动：尾焰 / 回火 / 胎烟 / 风线 ============================ */
  _drive(dt) {
    const v = this._resolveVehicle();
    if (!v || !v.body) return;
    this.fxActive = true;
    if (!this.camera && typeof window !== 'undefined' && window.__game && window.__game.camera) this.camera = window.__game.camera;
    const ctl = v._lastControls;
    if (!ctl) return;

    const throttle = clamp(ctl.throttle || 0, 0, 1);
    const speed = Math.max(0, v.speedKmh || 0);
    const speedMs = speed / 3.6;
    const rpm = v.engineRpm || 0;
    const grounded = !!v.grounded;
    const fuelOk = !(v.fuel <= 0);
    const b = v.boost;
    const boostOn = !!(b && b.active);
    const boostEnv = boostOn ? clamp(b.envelope === undefined ? 1 : b.envelope, 0, 1) : 0;

    const rot = v.body.rotation();
    const q = TMP_Q.set(rot.x, rot.y, rot.z, rot.w);
    const fwd = TMP_F.set(0, 0, -1).applyQuaternion(q);
    const right = TMP_R.set(1, 0, 0).applyQuaternion(q);
    const up = TMP_U.set(0, 1, 0).applyQuaternion(q);
    const tr = v.body.translation();
    const cx = tr.x, cy = tr.y, cz = tr.z;
    const lv = v.body.linvel();
    const vx = lv.x, vy = lv.y, vz = lv.z;
    const ex = EXHAUST.x, ey = EXHAUST.y, ez = EXHAUST.z;

    // —— 1. 全油门尾焰（+ 氮气蓝焰）——
    const gas = fuelOk ? smoothstep(0.5, 0.95, throttle) : 0;
    const rpmGate = smoothstep(2200, 5200, rpm);
    let flameRate = gas * (0.18 + 0.82 * rpmGate) * 210;               // 两侧合计 颗/秒（小粒径高密度 → 连成一束）
    if (boostOn) flameRate = Math.max(flameRate, 70 + 300 * boostEnv);
    this._flameAcc += dt * flameRate;
    let nf = Math.min(20, Math.floor(this._flameAcc));
    this._flameAcc -= nf;
    if (this._flameAcc > 3) this._flameAcc = 3;
    for (let k = 0; k < nf; k++) {
      const side = (this._flameSide = -this._flameSide);
      const ox = cx + right.x * ex * side + up.x * ey - fwd.x * ez;
      const oy = cy + right.y * ex * side + up.y * ey - fwd.y * ez;
      const oz = cz + right.z * ex * side + up.z * ey - fwd.z * ez;
      const back = boostOn ? rand(8, 15) * (0.55 + 0.45 * boostEnv) + 3 : rand(4.5, 9.5) * (0.5 + 0.5 * rpmGate);
      const jx = rand(-0.42, 0.42), jy = rand(0.0, 0.3), sp = rand(0.35, 0.55);
      this._glow(boostOn ? 2 : 0, ox, oy, oz,
        vx * sp - fwd.x * back + right.x * jx + up.x * jy,
        vy * sp - fwd.y * back + right.y * jx + up.y * jy + 0.25,
        vz * sp - fwd.z * back + right.z * jx + up.z * jy,
        boostOn ? rand(0.07, 0.125) : rand(0.05, 0.092),
        boostOn ? rand(0.075, 0.155) : rand(0.05, 0.11),
        boostOn ? 1.5 : 1.05, 2.0, 0.05);
    }
    // 氮气期间的火星
    this._sparkAcc += dt * (boostOn ? 18 : 0);
    let nsp = Math.min(3, Math.floor(this._sparkAcc));
    this._sparkAcc -= nsp;
    for (let k = 0; k < nsp; k++) {
      const side = (this._flameSide = -this._flameSide);
      const ox = cx + right.x * ex * side + up.x * ey - fwd.x * ez;
      const oy = cy + right.y * ex * side + up.y * ey - fwd.y * ez;
      const oz = cz + right.z * ex * side + up.z * ey - fwd.z * ez;
      const back = rand(5, 13);
      this._glow(1, ox, oy, oz,
        vx * 0.5 - fwd.x * back + right.x * rand(-2, 2), vy * 0.5 - fwd.y * back + up.y * rand(0.3, 2.2) + 0.8, vz * 0.5 - fwd.z * back + right.z * rand(-2, 2),
        rand(0.03, 0.06), rand(0.18, 0.4), -0.05, 1.2, 0.45);
    }

    // —— 2. 升挡回火：挡位上升 + 踩着油门 → 两管同时喷火 + 火星 ——
    const gear = v.gear | 0;
    if (this._prevGear < 0) this._prevGear = gear;
    if (gear > this._prevGear && throttle > 0.4 && fuelOk && grounded) {
      for (let side = -1; side <= 1; side += 2) {
        const ox = cx + right.x * ex * side + up.x * ey - fwd.x * ez;
        const oy = cy + right.y * ex * side + up.y * ey - fwd.y * ez;
        const oz = cz + right.z * ex * side + up.z * ey - fwd.z * ez;
        for (let k = 0; k < 6; k++) {
          const back = rand(8, 15), jx = rand(-1.4, 1.4), jy = rand(0, 1.2), sp = rand(0.3, 0.55);
          this._glow(boostOn ? 2 : 0, ox, oy, oz,
            vx * sp - fwd.x * back + right.x * jx + up.x * jy, vy * sp - fwd.y * back + right.y * jx + up.y * jy + 0.5, vz * sp - fwd.z * back + right.z * jx + up.z * jy,
            rand(0.09, 0.2), rand(0.12, 0.25), 2.0, 1.8, 0.05);
        }
        for (let k = 0; k < 4; k++) {
          const back = rand(6, 17), jx = rand(-2.2, 2.2), jy = rand(0.3, 2.4);
          this._glow(1, ox, oy, oz,
            vx * 0.5 - fwd.x * back + right.x * jx, vy * 0.5 - fwd.y * back + up.y * jy + 1.0, vz * 0.5 - fwd.z * back + right.z * jx,
            rand(0.035, 0.065), rand(0.2, 0.42), -0.04, 1.2, 0.45);
        }
      }
      this.driveStats.backfires++;
    }
    this._prevGear = gear;

    // —— 3. 氮气点火瞬间：尾部爆一团蓝焰 + 火星 ——
    if (boostOn && !this._prevBoost) {
      for (let side = -1; side <= 1; side += 2) {
        const ox = cx + right.x * ex * side + up.x * ey - fwd.x * ez;
        const oy = cy + right.y * ex * side + up.y * ey - fwd.y * ez;
        const oz = cz + right.z * ex * side + up.z * ey - fwd.z * ez;
        for (let k = 0; k < 9; k++) {
          const back = rand(6, 13), jx = rand(-1.6, 1.6), jy = rand(0, 1.4), sp = rand(0.25, 0.5);
          this._glow(2, ox, oy, oz,
            vx * sp - fwd.x * back + right.x * jx + up.x * jy, vy * sp - fwd.y * back + right.y * jx + up.y * jy + 0.5, vz * sp - fwd.z * back + right.z * jx + up.z * jy,
            rand(0.11, 0.22), rand(0.13, 0.26), 2.6, 2.0, 0.04);
        }
        for (let k = 0; k < 6; k++) {
          const back = rand(6, 15), jx = rand(-2.6, 2.6), jy = rand(0.4, 2.6);
          this._glow(1, ox, oy, oz,
            vx * 0.5 - fwd.x * back + right.x * jx, vy * 0.5 - fwd.y * back + up.y * jy + 1.2, vz * 0.5 - fwd.z * back + right.z * jx,
            rand(0.035, 0.065), rand(0.22, 0.46), -0.04, 1.1, 0.42);
        }
      }
      this.driveStats.boosts++;
    }
    this._prevBoost = boostOn;

    // —— 4. 起步烧胎 / 漂移 / 抱死 → 后轮胎烟 ——
    const wheels = v.wheels;
    if (wheels && wheels.length >= 4) {
      const slipAng = grounded ? Math.abs(v.slipAngle || 0) : 0;
      for (let wi = 2; wi < 4; wi++) {
        const w = wheels[wi];
        if (!w) continue;
        let amt = 0;
        if (grounded && w.contact && fuelOk) {
          const surf = w.surface || 'dry';
          if (surf !== 'mud') {
            const sk = Math.abs(w.slip || 0);
            const brakeN = clamp(ctl.brake || 0, 0, 1);
            // 必须"脚下有动作"才起烟：怠速时坡道驻车会让轮速微抖（|slip| 偶尔冲到 0.3+），不能误判成烧胎
            const pedal = Math.max(throttle, brakeN * 0.9, ctl.handbrake ? 1 : 0);
            const slipAmt = pedal > 0.35 ? smoothstep(0.3, 0.85, sk) * pedal : 0;
            // 起步烧胎：全油门 + 低速（本车抓地好，纯烧胎滑移只有 0.05~0.3，所以以"油门×低速"为主、滑移为辅）
            const launch = speed < 36
              ? smoothstep(0.58, 0.96, throttle) * (1 - smoothstep(10, 38, speed)) * (0.55 + 0.45 * smoothstep(0.03, 0.14, sk))
              : 0;
            // 漂移 / 手刹甩尾：侧滑角驱动的后轮胎烟
            const driftAmt = smoothstep(0.1, 0.36, slipAng) * smoothstep(0.3, 0.85, Math.max(throttle, ctl.handbrake ? 1 : 0)) * 0.6;
            amt = clamp(Math.max(slipAmt, launch, driftAmt), 0, 1);
          }
        }
        const k = wi - 2;
        this._smokeAcc[k] += dt * amt * 62;
        let ns = Math.min(6, Math.floor(this._smokeAcc[k]));
        this._smokeAcc[k] -= ns;
        if (this._smokeAcc[k] > 3) this._smokeAcc[k] = 3;
        for (let n = 0; n < ns; n++) {
          const cp = w.contactPoint;
          // 向外侧（车轮外侧）+ 向车后喷：追尾机位在车正后方，烟团必须绕出车尾两侧才看得见
          const out = (wi === 2 ? -1 : 1) * rand(0.7, 2.4);
          const bk = rand(0.5, 2.4);
          this._smoke(
            cp.x + right.x * (wi === 2 ? -0.14 : 0.14) - fwd.x * 0.12 + rand(-0.18, 0.18),
            cp.y + rand(0.08, 0.34),
            cp.z + right.z * (wi === 2 ? -0.14 : 0.14) - fwd.z * 0.12 + rand(-0.18, 0.18),
            vx * 0.26 + right.x * out - fwd.x * bk + rand(-0.5, 0.5),
            rand(1.2, 2.5) + vy * 0.15,
            vz * 0.26 + right.z * out - fwd.z * bk + rand(-0.5, 0.5),
            rand(0.34, 0.62), rand(0.95, 1.75), rand(0.3, 0.46) * (0.65 + 0.35 * amt));
          this.driveStats.smoke++;
        }
      }
    }

    // —— 5. 风线：高速 / 氮气时从镜头前方两侧向后掠过 ——
    const cam = this.camera;
    if (cam && speed > 22) {
      const k = smoothstep(22, 150, speed);
      const rate = (14 + 105 * k) * (0.5 + 0.5 * throttle) * (boostOn ? 1.8 : 1);
      this._streakAcc += dt * rate;
      let ns = Math.min(7, Math.floor(this._streakAcc));
      this._streakAcc -= ns;
      if (this._streakAcc > 3) this._streakAcc = 3;
      if (ns > 0) {
        cam.getWorldDirection(TMP_DIR);
        TMP_RC.crossVectors(TMP_DIR, TMP_WUP).normalize();
        TMP_UC.crossVectors(TMP_RC, TMP_DIR).normalize();
        const cp = cam.position;
        const vmag = Math.hypot(vx, vy, vz);
        const inv = vmag > 0.5 ? 1 / vmag : 0;
        const dxv = vx * inv, dyv = vy * inv, dzv = vz * inv;
        for (let n = 0; n < ns; n++) {
          const i = this._sCursor; this._sCursor = (this._sCursor + 1) % MAX_STREAK;
          const dist = rand(4.5, 26);
          const ang = rand(0, 6.2832);
          const rad = dist * rand(0.2, 0.52);
          const ox = Math.cos(ang) * rad * 1.15, oy = Math.sin(ang) * rad * 0.85;
          const hx = cp.x + TMP_DIR.x * dist + TMP_RC.x * ox + TMP_UC.x * oy;
          const hy = cp.y + TMP_DIR.y * dist + TMP_RC.y * ox + TMP_UC.y * oy;
          const hz = cp.z + TMP_DIR.z * dist + TMP_RC.z * ox + TMP_UC.z * oy;
          const spd = speedMs * rand(1.15, 1.6) + 5;
          const len = clamp(spd * rand(0.035, 0.065), 0.7, 4.4);
          const life = rand(0.2, 0.4);
          const i3 = i * 3, i6 = i * 6;
          this.sPos[i6] = hx; this.sPos[i6 + 1] = hy; this.sPos[i6 + 2] = hz;
          this.sPos[i6 + 3] = hx; this.sPos[i6 + 4] = hy; this.sPos[i6 + 5] = hz;
          this.sVel[i3] = -dxv * spd; this.sVel[i3 + 1] = -dyv * spd; this.sVel[i3 + 2] = -dzv * spd;
          this.sTail[i] = len / spd;
          this.sLife[i] = life; this.sMax[i] = life;
          this.sPeak[i] = rand(0.16, 0.34) * (boostOn ? 1.3 : 1);
          this.sAlpha[i * 2] = 0; this.sAlpha[i * 2 + 1] = 0;
          const cr = boostOn ? 0.62 : 0.82, cg = boostOn ? 0.8 : 0.9, cb = 1.0;
          this.sCol[i6] = cr; this.sCol[i6 + 1] = cg; this.sCol[i6 + 2] = cb;
          this.sCol[i6 + 3] = cr; this.sCol[i6 + 4] = cg; this.sCol[i6 + 5] = cb;
          this._streakDirty = true;
          this.driveStats.streaks++;
        }
      }
    }
  }

  resize() {
    const s = window.innerHeight * 0.5;
    this.mat.uniforms.uScale.value = s;
    this.matB.uniforms.uScale.value = s;
  }
}
