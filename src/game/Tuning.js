// ============================================================================
// Tuning.js — 车辆动力调校（预设 + 自定义 + 本地持久化 + 运行时热更新）
// ----------------------------------------------------------------------------
// Config.js 中的 VEHICLE 是“可变的实时参数表”：Vehicle._updateDrivetrain /
// _updateWheel 每个物理步都会读取 VEHICLE.engine.* 与 VEHICLE.steerRate。
// 因此这里直接写入 VEHICLE 即可即时生效，无需重建刚体或车辆。
//
// 默认调校 BEST_TUNE 由 120Hz 物理台架实测选出（μ=1.0 干地、全油门 25s）：
//   · 0-100 km/h 2.98s / 0-200 km/h 7.17s / 25s 极速 300.6 km/h
//   · 对比原厂 880 N·m / 4.50 / TCS 0.30：0-200 从 7.93s → 7.17s，极速 +27.2 km/h
//   · 最大侧倾 1.69°，全程四轮贴地、不弹射、不掀翻。
// 原厂参数仍保留在 Config.js 与 STOCK_TUNE 预设中，可随时切回。
// ============================================================================

import { VEHICLE } from '../core/Config.js';

export const TUNE_STORAGE_KEY = 'apex.tune.v1';

/** 可调参数定义：min/max/step 决定 UI 滑杆与存档归一化范围。 */
export const TUNE_FIELDS = Object.freeze([
  {
    key: 'maxTorque', label: '发动机峰值扭矩', short: '峰值扭矩', unit: 'N·m',
    min: 640, max: 1080, step: 10, decimals: 0,
    hint: '640–1080 N·m。越高后段加速与极速越强；轮胎附着仍是起步上限。',
  },
  {
    key: 'finalDrive', label: '主减速比', short: '主减速比', unit: '×',
    min: 3.9, max: 5.2, step: 0.05, decimals: 2,
    hint: '3.90–5.20。更大 = 轮端扭矩更强、升挡更早；更小 = 齿比更长、理论极速更高。',
  },
  {
    key: 'tcSlip', label: '牵引力控制 TCS', short: 'TCS', unit: '',
    min: 0.16, max: 0.55, step: 0.01, decimals: 2,
    hint: '0.16–0.55。越小越抓地、越稳；越大越容易甩尾漂移，但起步更慢。',
  },
  {
    key: 'steerRate', label: '转向响应速率', short: '转向响应', unit: 'rad/s',
    min: 9, max: 20, step: 0.5, decimals: 1,
    hint: '9–20 rad/s。前轮转角的一阶响应速度；15 为最佳调校，沙地可降到 12–13。',
  },
  {
    key: 'boostWheelTorque', label: '氮气轮端扭矩', short: '氮气扭矩', unit: 'N·m',
    min: 1200, max: 2600, step: 50, decimals: 0,
    hint: '氮气期间叠加到四驱系统的额外汇轮端扭矩（仍受 TCS / 附着上限约束）。',
  },
  {
    key: 'boostJet', label: '氮气喷气推力', short: '氮气推力', unit: 'N',
    min: 3000, max: 6000, step: 100, decimals: 0,
    hint: '氮气期间沿车头方向的直接推力，与轮端扭矩双通道叠加。',
  },
]);

/** 默认“最佳调校”：经过台架对比验证的均衡高性能方案。 */
export const BEST_TUNE = Object.freeze({
  id: 'apex-best',
  name: '天脊最佳调校',
  en: 'APEX BEST',
  description: '1000 N·m · 4.80 主减 · TCS 0.26 · 转向 15 · 氮气 2200 N·m / 4800 N。干地 0-100 2.98s，0-200 7.17s，极速约 301 km/h，仍保持四轮贴地不侧翻。',
  maxTorque: 1000,
  finalDrive: 4.8,
  tcSlip: 0.26,
  steerRate: 15,
  boostWheelTorque: 2200,
  boostJet: 4800,
});

export const TUNE_PRESETS = Object.freeze([
  BEST_TUNE,
  Object.freeze({
    id: 'launch', name: '极限弹射', en: 'MAX LAUNCH',
    description: '1080 N·m · 4.95 主减 · TCS 0.22：把加速推到参数上限，适合直线冲刺与高附着路面。',
    maxTorque: 1080, finalDrive: 4.95, tcSlip: 0.22, steerRate: 16, boostWheelTorque: 2600, boostJet: 6000,
  }),
  Object.freeze({
    id: 'drift', name: '赤杉漂移', en: 'LOOSE GRIP',
    description: '940 N·m · 4.55 主减 · TCS 0.42：放松牵引力控制，更容易甩尾与持续侧滑。',
    maxTorque: 940, finalDrive: 4.55, tcSlip: 0.42, steerRate: 13.5, boostWheelTorque: 2000, boostJet: 4400,
  }),
  Object.freeze({
    id: 'cruise', name: '极速巡航', en: 'TOP SPEED',
    description: '980 N·m · 4.20 长齿比 · 转向 12：降低巡航转速，追求最高极速与稳定高速走线。',
    maxTorque: 980, finalDrive: 4.2, tcSlip: 0.26, steerRate: 12, boostWheelTorque: 1900, boostJet: 4400,
  }),
  Object.freeze({
    id: 'stock', name: '原厂平衡', en: 'FACTORY',
    description: '880 N·m · 4.50 主减 · TCS 0.30 · 氮气 1800 N·m / 4200 N：Config.js 原始台架基线。',
    maxTorque: 880, finalDrive: 4.5, tcSlip: 0.3, steerRate: 14, boostWheelTorque: 1800, boostJet: 4200,
  }),
]);

const FIELD_BY_KEY = new Map(TUNE_FIELDS.map((field) => [field.key, field]));

export function getTuneField(key) {
  return FIELD_BY_KEY.get(key) || null;
}

export function getPreset(id) {
  return TUNE_PRESETS.find((preset) => preset.id === id) || null;
}

/** 归一化任意输入到合法范围并按步长吸附；缺失/非法字段回退到最佳调校。 */
export function clampTune(raw = {}) {
  const source = raw && typeof raw === 'object' ? raw : {};
  const out = {};
  for (const field of TUNE_FIELDS) {
    const rawField = source[field.key];
    // null / 空串在 JSON 存档里代表“未设置”，不能按 Number(null)=0 夹到下限。
    const rawValue = rawField === null || rawField === undefined || rawField === '' ? NaN : Number(rawField);
    const value = Number.isFinite(rawValue) ? rawValue : Number(BEST_TUNE[field.key]);
    const clamped = Math.min(field.max, Math.max(field.min, value));
    const snapped = Math.round((clamped - field.min) / field.step) * field.step + field.min;
    const bounded = Math.min(field.max, Math.max(field.min, snapped));
    out[field.key] = Number(bounded.toFixed(field.decimals));
  }
  return out;
}

/** 返回与当前参数完全一致的预设对象（否则 null）。 */
export function matchPreset(tune) {
  const normalized = clampTune(tune);
  return TUNE_PRESETS.find((preset) => TUNE_FIELDS.every((field) => (
    Math.abs(Number(preset[field.key]) - normalized[field.key]) < 10 ** -(field.decimals + 1) * 2
  ))) || null;
}

export function formatTuneValue(key, value) {
  const field = FIELD_BY_KEY.get(key);
  if (!field) return String(value);
  const num = Number(value);
  const text = Number.isFinite(num)
    ? num.toFixed(field.decimals)
    : '—';
  return field.unit === '×' ? `${text}×` : `${text}${field.unit ? ` ${field.unit}` : ''}`;
}

function defaultStorage() {
  try {
    return typeof localStorage !== 'undefined' ? localStorage : null;
  } catch {
    return null;
  }
}

/** 读取本地调校；无存档/损坏存档时返回最佳调校。 */
export function loadTune(storage = defaultStorage()) {
  try {
    const raw = storage?.getItem?.(TUNE_STORAGE_KEY);
    if (raw) {
      const parsed = JSON.parse(raw);
      if (parsed && typeof parsed === 'object') {
        return { ...clampTune(parsed), preset: matchPreset(parsed)?.id || 'custom' };
      }
    }
  } catch {
    // 损坏 JSON / 隐私模式 → 回退默认最佳调校
  }
  return { ...clampTune(BEST_TUNE), preset: BEST_TUNE.id };
}

/** 写入本地存档（附带匹配到的预设 id）。 */
export function saveTune(tune, storage = defaultStorage()) {
  const normalized = clampTune(tune);
  const preset = matchPreset(normalized)?.id || 'custom';
  try {
    storage?.setItem?.(TUNE_STORAGE_KEY, JSON.stringify({ ...normalized, preset, savedAt: new Date().toISOString() }));
  } catch {
    // 存档不可用不应阻断游戏
  }
  return { ...normalized, preset };
}

/**
 * 热应用调校到当前车辆/氮气系统：只改 VEHICLE 与 abilities.cfg.thrust，
 * Vehicle 每个物理步动态读取 → 立即生效且无需重建刚体。
 */
export function applyTune(tune, { vehicle = null, abilities = null, config = VEHICLE } = {}) {
  const normalized = clampTune(tune);
  if (config?.engine) {
    config.engine.maxTorque = normalized.maxTorque;
    config.engine.finalDrive = normalized.finalDrive;
    config.engine.tcSlip = normalized.tcSlip;
  }
  if (Number.isFinite(config?.steerRate)) config.steerRate = normalized.steerRate;
  if (abilities?.cfg?.thrust) {
    abilities.cfg.thrust.wheelTorque = normalized.boostWheelTorque;
    abilities.cfg.thrust.jet = normalized.boostJet;
  }
  // 若未来 Vehicle 增加内部缓存/派生量，可通过可选钩子同步（当前实现无需）。
  try {
    vehicle?.applyTune?.(normalized);
  } catch {
    // 钩子异常不应影响参数写入
  }
  return normalized;
}

/** UI 用的台架估算（与 Config.VEHICLE 的齿比/质量保持同源）。 */
export function estimateTune(tune) {
  const t = clampTune(tune);
  const engine = VEHICLE.engine;
  const firstGear = Array.isArray(engine.gears) && engine.gears.length ? engine.gears[0] : 1;
  const lastGear = Array.isArray(engine.gears) && engine.gears.length ? engine.gears[engine.gears.length - 1] : 1;
  const wheelRadius = VEHICLE.wheelRadius || 0.46;
  const efficiency = engine.efficiency || 0.9;
  const redline = engine.redlineRpm || 7200;
  const peakWheelTorque = t.maxTorque * firstGear * t.finalDrive * efficiency;
  const peakPowerKw = (t.maxTorque * 0.98 * redline) / 9549;
  const gearTopSpeed = (redline / (lastGear * t.finalDrive)) * (2 * Math.PI / 60) * wheelRadius * 3.6;
  return {
    peakWheelTorque,
    peakPowerKw,
    gearTopSpeed,
    preset: matchPreset(t)?.id || 'custom',
  };
}

export default {
  TUNE_STORAGE_KEY,
  TUNE_FIELDS,
  BEST_TUNE,
  TUNE_PRESETS,
  clampTune,
  loadTune,
  saveTune,
  applyTune,
  matchPreset,
  estimateTune,
};
