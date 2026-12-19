# 追尾相机稳定性审查（CAMERA）

> 审查人：camera-audit｜2026-12-19｜只读审查，唯一写入本文件，`src/` 未改。
> 方法：逐行读 `src/game/ChaseCamera.js` + 浏览器实测（180km/h 直线 / 后空翻 0–180° / 桶滚 / 起步飞坡腾空落地，逐帧采样相机净空·upY·车辆 NDC）+ 查证 GT7 官方手册、和平精英 4.7 公告、UE SpringArm/Cinemachine/NFSU 逆向。
> 结论：桶滚与常规行驶稳定；**后空翻过顶与落地瞬间会丢失车辆（P0）**，必须修。

## 实测证据（浏览器）
- 180km/h：相机净空 2.9–3.1m、车 NDC |y|≤0.39、跟随距离 8.3→10.7m，稳定。
- 桶滚 0–180°：相机 upY 恒 0.994、车恒在画内 —— 翻滚不歪，设计正确。
- 后空翻 90→180°：车头水平投影 `flatFwd` 在 105° 由 `[0,-1]` **突变为 `[0,1]`**，相机 Z 从 -141.7 甩到 -149.4；180° 时 upY 跌到 0.243，画面接近翻转。
- 腾空落地帧：相机 upY 骤降到 **0.058**、车 NDC y=14.27（**飞出画面 3 帧**），随后 4 帧才回正。落地冲击期完全丢失车辆。

## P0 必改
1. **后空翻过顶相机翻转/丢车**（根因 `ChaseCamera.js:38-40`）。`fwd` 水平投影过顶后符号翻转，`flat.lengthSq()>1e-4` 仍成立，于是缓存被反向覆盖 → 相机瞬移到车前方、lookAt 视线过陡、up 退化。**修**：① 加过顶迟滞——仅当新 `flat.dot(oldFlat)>0`（夹角<90°）才更新 `flatFwd`，否则保持；② 车近垂直时按速度水平分量 `linvel.xz` 定朝向（NFSU/overbright：>13m/s 用速度方向），彻底绕开 `fwd` 退化；③ 对 `flatFwd` 做 yaw 角速率钳制（≤180°/s），杜绝瞬移。
2. **落地瞬间丢车/画面倾倒**（`:52-58,61-65`）。腾空 `lookY=-0.1`、落地 `1.35` 阶跃 + 过顶朝向突变叠加，look 目标瞬移、车出画。**修**：把 `lookY` 改为随 `airTime`/高度连续插值（如 `THREE.MathUtils.lerp(-0.1,1.35, clamp(groundBlend))`），禁止布尔阶跃；落地时给 look 单独加速收敛（临时 `kl` 提到 20+）或加 look-ahead 平滑。
3. **`addShake()` 死代码**（`:28,67-73`）。全测试 `shakeMax=0`，`addShake` 无任何调用点，落地/颠簸抖动永不触发。**修**：在 `Vehicle` 落地（groundedCount 由 0→>0 且垂直速度超阈）与碰撞处调用 `chase.addShake(clamp(impact))`；否则 `:67-73` 为死代码应删。

## P1 建议
4. **防穿地 clamp 位置错误**（`:57-58`）：只对 `targetPos` 夹地，`lerp` 后的 `this.pos`（`:64`）未再夹；落地帧净空曾跌到 1.0m（阈值 1.1）。**修**：在 `:64` 之后对 `this.pos.y` 再夹一次 `gh+1.1`，并沿相机→车方向做 SphereCast 弹簧臂回缩（UE `USpringArmComponent` / 和平精英 4.7“防止视角穿地”修复项）。
5. **抖动质量**（`:70-72`）：用 `Math.random` 白噪声且 `s=shake*0.06*speedN` 幅度极小（不可见），应改为随速度²的分层 sine/Perlin（NIGHTGLIDE），幅度提到 0.10–0.15m、衰减 `dt*3.2→dt*2.0`，落地一次性 punch 与持续路噪分离。
6. **跟随阻尼偏软**（`:62-63` kp=6.5/kl=9.0）：180km/h 距离被拉到 10.7m（目标 9.3m）。GT7 手册：敏感度越高镜头越不敏感；UE 建议 CameraLagSpeed 10–15、RotationLagSpeed 20–30。建议 kp=6.5→9~11（距离跟随更快、减少高速拉伸），kl 保持≥kp，用帧率无关 `1-exp(-dt·k)` 已正确勿改。

## 参照与来源
- GT7 官方手册 drivingoption/05：车尾视角可调“镜头敏感度/旋转中心偏移/视角类型”，高敏感度=镜头更稳、过滤车身抖动 —— 印证“只继承 yaw、不继承 roll”本项目已做对。
- 和平精英 4.7 测试服公告：明确“优化载具翻车镜头、防止视角与地形穿模”，印证 P0/P1 是行业已知坑。
- NFS Underground 逆向：>13m/s 视线 100% 沿速度方向、故意杀死 pitch；overbright：速度/车头 8→13m/s 混合、垂直 2s 淡出；UE SpringArm Inherit-Yaw-only + CameraLagSpeed 10–15；Cinemachine `Lock To Target With World Up`；NIGHTGLIDE ChaseCam（lag=7、FOV 72→88、shake 随速度²）。

> 注：两厂未公开内部常数，以上数值为通用工程起点，非官方值。所有改动由 team-lead 执行，改后需本审查人复测。
