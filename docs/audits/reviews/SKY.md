# 天空 + 远山最终观感审查（sky-audit）

依据：历史截图 `docs/screenshots/cloud-fixed-bg.png`（1280×720，已裁剪放大复核；未随第 10 轮清理保留）+ 只读源码审查。
范围：SkyMountains.js / CloudHdri.js / Environment.js / main.js 接线。

## 结论（4 项判定）
1. **真 HDR 云：已生效 ✔** 云为 Poly Haven 实拍积云，形态/层次/高光自然，非 fbm 石块状；
   `main.js:153-159` 隐藏旧天空球并置 `externalSkyActive`，`Environment.js:692` 停止覆写 background，接线正确。
2. **远山灰蓝雪山：色调达标 ✔** 山体整体冷灰蓝，`haze:'#a9c4d8'` 与 HDR 地平线浅蓝接口基本吻合。
3. **色调统一度：中等偏上 △** 天顶深蓝/白云与远山灰蓝仍有轻微饱和落差，但地平线处融合尚可。
4. **白锥：存在 ✘（P1）** 中央偏右一座过尖、近等边三角锥峰；左侧一座平顶台地状雪帽，
   两者均读作几何人工物，破坏"真雪山"观感。

## 问题 + 精确参数建议
### P1 尖锥 / 平顶（`SkyMountains.js`）
- `L150` `sharp:1.0 → 0.5~0.6`：`erodedRidge` 的 `power=1+sharp*1.6` 由 2.6 降到 ~2.0，直接削弱尖峰锐度。
- `L150` `period:9 → 7~8`：峰更少更宽，消除孤立锥体。
- `L154-157` 各层 `snow:0.84/0.86/0.88/0.90 → 0.92/0.93/0.94/0.95`：雪线只保留真峰顶，压掉整面白坡。
- `L334` `smoothstep(cfg.snow, cfg.snow+0.16, relH) → +0.28`：雪线柔化，避免硬白边。
- `L152` `snow:0xdfe8f1 → 0xd2dde8`：雪色压暗，避免 HDR 深蓝底下刺眼白。
- `L97` domain warp 系数 `1.7 → 2.4`：破除左侧平顶台地。

### P2 大气透视 / 统一度
- `L340` `fogAmt` 上限 `0.45 → 0.55`；`L154` 最远层 `atmo:0.52 → 0.60`：远山更融背景。
- `Environment.js:79` `clear.exposure:0.9 → 0.88`（仅在整体偏亮时微调，风险低）。

### 附带（非视觉，建议转 perf 线）
- `externalSkyActive` 后 `Environment.update` 仍每 0.08s `drawSky()` 重画被隐藏的天空球贴图，纯 CPU 浪费；可加开关停 regen。

总评：真 HDR 云与灰蓝雪山到位，唯一明显缺陷是中景白锥峰；按上面 sharp/period/snow 三组参数即可消除。本审查未改动 `src/`。
