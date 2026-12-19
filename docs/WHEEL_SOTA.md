# 车轮 SOTA 调研：转向几何 · 接地印变形 · 轮毂材质 · 方案决策

> 调研员：chassis-researcher｜2026-12-19｜只读调研，唯一改动本文件。
> 标注：【实测】= 有真实来源/代码佐证；【推算】= 基于本项目参数的计算或工程判断。
> 本项目参数（`Config.js`）：轴距 L=3.24m、轮距 T=1.72m、轮半径 R=0.46m、`steerMax`=0.56rad≈32°。

## 1. 真实转向几何（赛车游戏如何偏转/倾斜车轮才真实）

### 1.1 Ackermann：内外轮转角差（【实测】，多来源一致）

转向四轮绕后轴延长线上的同一瞬心转动，内轮走小圆必须比外轮转得更多。核心关系：
```
cot(δ_out) = cot(δ_in) + T/L        （经典 Ackermann 条件）
R = L/tan(δ_avg),  tan(δ_in)=L/(R−T/2),  tan(δ_out)=L/(R+T/2)
Ackermann% = 100·(δ_in−δ_out)/(δ_in−δ_out)_ideal
```
- URL: https://calculator.academy/ackermann-steering-angle-calculator
- URL: https://novasolver.jp/en/tools/ackermann-steering.html
- URL: https://videophysics.com/ackermann-steering-geometry （给出 `cot δout − cot δin = track/wheelbase`）

本项目满舵【推算】：δ_avg=32° → R=5.17m，δ_in≈36.9°、δ_out≈28.3°，**内轮比外轮多转约 8.7°**。
> 现状 `Vehicle.js:194` 两前轮共用 `targetSteer`（都是 32°），内轮少转 ≈5°、外轮多转 ≈4° → 低速明显胎擦、推头。这是**纯代码、零美术成本**的真实性提升，优先级最高。

**反/部分 Ackermann 警告**【实测】：多来源指出赛车在高横向加速度下轮胎有侧偏角、外轮载荷更大，常用部分 Ackermann 甚至**反 Ackermann**（内轮转角反而更小），并非 100% 追随理想几何。来源同上 + https://multibodysystemsdynamics.com/glossary/ackermann-steering-geometry 。建议游戏里做**可随车速插值的 Ackermann 比例**：低速→100%（停车不刮胎），高速→0~30%（贴合赛车侧偏）。

### 1.2 主销后倾/外倾/前束（caster / camber / toe）

【实测】关键公式（来源如下）：
- **机械拖距（回正力臂）**：`trail ≈ R·tan(caster) − casterOffset@hub`。R=0.46、caster=7° → **≈56.5mm**【推算】。拖距把侧向力转成方向盘回正力矩：`Mz = Fy·(trail + pneumaticTrail)`。
- **后倾带来的免费外倾增益**（赛车用大 caster 的核心原因）：`Δγ ≈ δ·sin(caster)`。满舵 30°、caster=10° → 外轮负外倾增益 **≈5.2°**【推算】，恰好转向上时外侧受力轮得到负 camber。
- **主销内倾(KPI)/磨擦半径**：`scrub = d − R·tan(KPI)`；KPI=13°、d=0.085m → **−21mm 负磨擦半径**【推算】，有利于分离路面制动稳定。
- **前束 toe**：静态前轮 toe-in 约 0.1~0.3°（抑制高速摆振），后轮略 toe-in；Ackermann 的 δ_in−δ_out 本身产生转向 toe-out。

来源 URL：
- https://carkinematix.com/academy/caster-mechanical-trail （`trail=R·tan(caster)−offset`、`Δγ≈δ·sin(caster)`，强调 caster 的 camber 收益）
- https://calc.firecad.com/automotive/vehicle-dynamics/steering-axis-scrub-trail （`rs=d−r·tanσ`、`Mz=Fy(nτ+tp)`）
- https://multibodysystemsdynamics.com/glossary/caster （7° caster/36mm trail 的回正实测）
- https://skill-lync.com/student-projects/steering-kinematics-geometric-parameter-calculations （硬点→caster/KPI/scrub 的计算流程）

SOTA 实现【实测】：LibreCorsa 用**双叉臂硬点**求解 camber、Ackermann、bump steer，并由前轮绕主销轴的力推导转向齿条扭矩（真 FFB）。URL: https://github.com/librecorsa/librecorsa

**落地建议（不改美术、纯渲染层）**：
1. `Vehicle.js:194` 按上式把前轮转角拆成 δ_in/δ_out，乘速度相关的 Ackermann 比例；`CarModel.js:770` 已逐轮读 `w.steer`，自动跟随。
2. 在 `steerPivot.rotation` 叠加：`rotation.z`（camber）≈ `−side·w.steer·sin(caster)`；静态 toe 加在 `rotation.y` 常量偏置。caster/KPI 常量写进 `Config.js`。
3. 若做 FFB/手感，按 `Mz=Fy·trail` 回灌转向齿条力矩（进阶）。

## 2. 接地印变形（contact patch）—— wheel-smith 唯一缺口

### 2.1 SOTA 现状（【实测】，四条技术路线）
- **Epic《Electric Dreams》Rivian R1T**：Chaos Flesh 四面体软体模拟 → 采样仿真点生成**形变贴图** → Nanite 网格用 **WPO（World Position Offset）** 沿法线位移；为防 Nanite 裂缝调大 `Max World Position Offset Displacement`(=20)。**核心是 2D 形变图 + 极坐标重投影 + 低带宽**（3 条 25px 行存前帧位移）。URL: http://soft.shenyecg.com/Article/753735 ；https://forums.unrealengine.com/t/community-tutorial-chaos-flesh/1134001/14
- **uTire V2（Unity 商业插件）**：视觉变形与 PhysX **完全解耦**，Job System 光线投射取压缩深度 → `MaterialPropertyBlock` 每帧传 `_ContactLocalPos/_CompressionDepth/_SidewallBulge` → **顶点着色器 radial 位移**，几乎零 CPU 开销；提供 Simple/Standard/Tessellation 三档；不依赖网格法线、支持非中心轴心。作者明确 "everything is calculated in the vertex program"。URL: https://www.gameassetdeals.com/asset/201720/utire-dynamic-tire-deformation-v2 ；手册 http://www.2strokedesign.com/_uTire_Doxy/Tire%20Deformation%20Manual.pdf
- **LibreCorsa（开源，Three.js/WebGL2）**：明确 "tyres deform on the GPU (contact patch flattening, sidewall bulge) driven by vertical load and lateral slip"，500Hz 物理/2kHz 子步、胎面三条带 Pacejka，与真实 GT3 MoTeC 遥测对齐（-13%~+17%，CI 校验）。URL: https://discourse.threejs.org/t/librecorsa-browser-racing-sim-with-500-hz-physics-gpu-tyre-deformation-and-webhid-force-feedback/95678 ；https://github.com/librecorsa/librecorsa
- **three.js 顶点位移通用做法**【实测】：`MeshStandardMaterial.onBeforeCompile` 注入 `#include <begin_vertex>` 替换 `transformed`，**必须同步改法线**否则光照按旧平面算。URL: https://github.com/mrdoob/three.js/issues/11475 ；中文实操 https://www.codenow.wiki/vertex-shader

### 2.2 可落地的 `onBeforeCompile` 注入方案（【推算】，综合 uTire+Chaos Flesh 思路）

关键坑【推算】：`spinGroup.rotation.x` 让轮胎滚动，若直接在**胎体局部空间**压扁，扁点会随轮转动。必须由 JS 每帧把接地点**反变换到胎网格局部坐标**（uTire 的 `InverseTransformPoint` 同款），uniform 局部坐标随滚动自动反向旋转，扁斑始终朝地面。

```js
// 每帧：物理每轮已有 w.contactPoint / w.load / w.suspLen（Vehicle.js:47,167）
const local = tireMesh.worldToLocal(w.contactPoint.clone());   // 胎局部接触方向
mat.userData.u.value.contact.value.copy(local);
mat.userData.u.value.load.value = clamp(w.load/12000, 0, 1);
```
```glsl
// onBeforeCompile：定义 deform()，并在 begin_vertex 用它改写 transformed，
// 在 beginnormal_vertex 用同一函数的有限差分重算法线（保持 PBR 光照正确）。
vec3 deform(vec3 p){
  vec3 radial = vec3(0.0, p.y, p.z);
  float r = length(radial);
  vec3 rd = radial/max(r,1e-4);                    // 径向单位向量
  vec3 cd = normalize(vec3(0.0, uContact.y, uContact.z));
  float ang = max(dot(rd, cd), 0.0);
  float patch = pow(ang, 8.0);                     // 接触斑角度衰减
  float crown = 1.0 - smoothstep(0.10, 0.22, abs(p.x)); // 仅胎冠压扁，避开胎肩
  vec3 q = p - rd * (uLoad * patch * crown * 0.045);     // 径向压扁 ≈4.5cm 满载
  q.x += sign(p.x) * uLoad * patch * smoothstep(0.10,0.22,abs(p.x)) * 0.018; // 胎侧鼓起
  return q;
}
// 法线：objectNormal = normalize(cross(deform(p+T1)-q, deform(p+T2)-q))；T1/T2 取径向/轴向切向
```
风险【推算】：① 胎块是 `InstancedMesh`，需对胎块材质注入同一 `deform()`（用 `instanceMatrix` 后的局部坐标）否则胎冠压扁而胎块悬空；或先只压 Lathe 胎体、胎块保持刚性（可接受近景 compromise）。② 形变网格需足够细分（Lathe 当前 56 段偏少，接地斑建议 ≥96 段）。③ 关掉/扩大 `frustumCulled` 包围球避免位移后误剔除（WheelGeometry 已设 `frustumCulled=false`）。

## 3. 轮毂/轮胎材质 SOTA

- **GT7 vs Forza 轮毂材质**【实测】：Digital Foundry 对 BMW E46 M3 近景逐字评价 "I prefer the material used on the wheels in the GT edition — they appear **more metallic and accurate to the real car**"；GT7 用真实逐像素运动模糊转轮，Forza 用模糊贴图替换 3D 轮（高速"抱死"感）。→ 轮毂应做**金属、各向异性**。URL: https://www.eurogamer.net/digitalfoundry-2023-gran-turismo-7-vs-forza-motorsport
- **各向异性车削金属**【实测】：`WheelGeometry.js:314-315` 已用 `MeshPhysicalMaterial.anisotropy=0.55` 做车削拉丝，方向正确，与 GT7 结论一致；可再加 `anisotropyMap` 让辐条沿径向各向异性。
- **刹车盘热辉光**【实测】：Racer 把归一化热量 `heat∈[0,1]` 传 shader，`color=(1−heat)·base + heat·3·red`；Assetto Corsa CSP `ksBrakeDiscFX` 用**径向各向异性高光**(`ROUGHNESS=0.2,0.9`)、打孔区由 alpha 遮罩**不发光**、发光中心偏移 `GLOW_OFFSET`、磨损联动。本项目 `setBrakeHeat()`（`WheelGeometry.js:633`）已用 emissive ramp，方向对；建议按 CSP 把 emissive 限制在打孔间的盘面环带、并做红→橙渐变。URL: http://racer.nl/tutorial/howto_glowing_brakediscs.htm ；https://cup.acstuff.club/docs/csp/cars/brake-disc-fx
- **胎壁浮雕字**【实测】：WheelGeometry 用 alpha-Sobel 生成法线做凸字，是正确路线（参考 Tirefier/胎纹工具）。uTire 文档警告：**相邻网格法线不一致会在接缝裂开**——浮雕贴片与主胎体法线需对齐。URL(同上 uTire 手册)。
- **可变节距胎纹**【实测】：WheelGeometry 的 3 档节距打散（打散谐波、避免"马车车轮"式重复）符合真实轮胎设计，保留。

## 4. 方案 A vs 方案 B 决策

| 维度 | 方案A（保留 CarModel 自带轮组） | 方案B（接入 WheelGeometry.js） |
|---|---|---|
| 轮毂质感 | 基础辐条，无各向异性/浮雕/打孔盘 | 车削各向异性+浮雕胎字+38 打孔盘+热辉光，全面贴近 GT7 |
| 接地印 | 同样缺失 | 同样缺失（需独立 onBeforeCompile，与选 A/B 无关）|
| 性能 | 略省 | 四轮共享几何/材质+InstancedMesh，增量可控【推算】 |
| 风险 | 无接线风险 | 层级/坐标、`spin` 别名已兼容，但需实测接点与卡钳朝向【推算】 |

**明确建议：选方案 B（接入 WheelGeometry.js）+ 独立补接地印 shader + 补 Ackermann/caster**。理由：WheelGeometry 已按 `wheels` 结构做了 `spin` 别名兼容、`createWheelSet()` 位置取自 Config，与 `CarModel.js:725/767-771` 的 `wheels[]` 接法同构，接线成本低；而其质感是用户"每个东西 SOTA"诉求的直接得分点。接地印是 A/B 共同缺口，必须单独做 shader（第 2 节）。
风险清单：① 接地变形须在胎局部空间做并随滚动反变换，否则扁斑跟轮转；② 胎块 InstancedMesh 需同步位移；③ `spin` 别名/卡钳 `side` 朝向/轮眉车漆色需实机核对；④ 各向异性/浮雕在近景才可见，需保证相机能拉近；⑤ 保留回滚开关（方案 A 代码）以便 A/B 截图对比。

## 来源汇总（均已真实访问）
Ackermann: calculator.academy / novasolver.jp / videophysics.com / multibodysystemsdynamics.com
Caster/Camber/Toe: carkinematix.com / calc.firecad.com / skill-lync.com
接地印: 深夜研习社(Electric Dreams) / Epic 论坛 Chaos Flesh / gameassetdeals(uTire V2) / 2strokedesign 手册 / threejs 论坛 LibreCorsa / GitHub librecorsa / three.js issue#11475
材质: Eurogamer Digital Foundry / racer.nl / cup.acstuff.club(CSP) / 项目 WheelGeometry.js
