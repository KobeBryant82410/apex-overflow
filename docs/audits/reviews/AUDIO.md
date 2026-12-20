# 音效系统审查报告（audio-audit）

审查对象：`src/core/Audio.js`（90 行，WebAudio 全程序化合成，无采样）。只读审查，未改动 `src/`。

## 结论
音效已正确接线、可用，无致命 bug。引擎声随转速与负载连续变化，轮胎/风声齐备，水/泥用滤波音色切换体现。整体属"基础振荡器合成"层级，距离 2025–2026 WebAudio 赛车音效 SOTA（逐缸点火 + 排气波导 + 分层 + AudioWorklet 调度）差距明显，建议按下列 P1 补强后交付。

## 接线与数值核对（通过）
- `main.js:116` 实例化、`:185/:194` 启动、`:262` 每帧 `update(vehicle)`；`Audio.js:59` 有 `enabled` 早退，点击开始前不发声。
- `Config.js:29 maxTorque:390` 与 `Audio.js:66 engineTorque/390` 负载归一化一致；`w.surface` 的 `water/mud` 与 `TrackSpec.js:56-69` 一致，字段全部真实存在（`Vehicle.js:46,55-58,231`）。

## 逐项检查
- **引擎随转速变化：是。** `Audio.js:62-68` 三振荡器（saw/square/triangle）基频 `f=rpm/30`，800→7200rpm 映射 26.7→240Hz；`engGain` 随扭矩负载 0.05→0.18；`engFilter` 随 rpm+负载 500→~2400Hz。注：`f=rpm/30` 恰等于四缸四冲程点火频率，数值合理，但 `:62` 注释"每两转一次点火"与公式矛盾（那应为 rpm/120），属误导。
- **轮胎声：有（单路）。** `:44-47,74-83` 带通白噪声随滑移+侧滑角增益，水/泥切到 2600/700Hz。但四轮滑移被求和，丢失轮位与前后轴差异。
- **水花/泥声：弱。** 非独立事件声，仅滤波频率切换 + 固定增益 0.045/0.035，且乘 `speedN`；低速驶入水坑几乎无声，缺少溅水颗粒感/随机冲击。
- **风声：有。** `:49-52,70-71` 低通 500Hz 白噪声，增益随速度平方 0→0.09，但截止频率固定，高速只变响不变亮。
- **音量：基本合理。** master 0.55，振荡器和 0.94 × engGain ≤0.18 ≈ 0.17 峰值，加 tire/wind 总峰值约 0.2，不削波但偏保守；无 compressor/limiter，无静音/音量 UI。

## 问题与改进建议
**P1**
1. 逐缸点火事件缺失：SOTA（Engine_Sim、engine-sound-synth）用 AudioWorklet 按真实曲柄角逐缸触发，含循环间抖动/失火/非均匀排气；当前仅 3 个连续振荡器，电子感强、无"缸感"。建议引入 AudioWorklet + 每缸脉冲 + 相位累积。
2. 排气物理缺失：SOTA 用数字波导 + 集合器 + 消音器 + 4× oversample tanh 过载产生 rasp；当前仅一个 lowpass。建议加 waveshaper 与随负载变化的 peaking EQ（800Hz→2.5kHz）。
3. 瞬态表情缺失：缺少 throttle punch、松油门回火 pops、换挡断火顿挫、rev limiter；当前换挡仅靠 rpm 跟随。建议由 shift 状态/扭矩变化触发短事件。
4. 轮胎单路 aggregate：SOTA 四轮独立 voice + HRTF/pan + 前后轮音色区分 + 接近极限的预警 scrub。建议按 wheel 分路 + StereoPanner。
5. 水花/泥非独立事件：建议按速度触发短噪声包络脉冲（splash/plop），而非仅切滤波。

**P2**
6. 风声 cutoff 随速度升至 1.5–2.5kHz，增加高速呼啸感。
7. 白噪声缓冲仅 2s 循环（`Audio.js:38`），周期性可闻；建议 4–8s 或 AudioWorklet 实时生成。
8. master 后接 DynamicsCompressor，并提供静音/音量 UI。
9. `stop()`（`Audio.js:86`）从未被调用，无 blur/visibilitychange 静音；建议暂停/失焦时淡出。
10. 天气系统无雨声/环境音床，建议按 weather id 叠加环境噪声。

## SOTA 参考（2025–2026）
- `github.com/lazd/Engine_Sim`：逐缸点火 + 数字波导排气 + 柔性传动系 + 涡轮，零采样、零逐帧分配。
- `github.com/rawcommit-dev/engine-sound-synth`：engine orders、点火顺序、AudioWorklet 音频时钟调度、RPM-扭矩工况曲线。
- EUSIPCO 2026《Analysis-Driven Procedural Generation of an Engine Sound Dataset》：阶次幅度随 RPM/扭矩演化，验证物理接地参数化合成。
- FullSound（2026）：WASM FDTD 排气管网 + 无锁环形缓冲，音频线程确定性优先。
