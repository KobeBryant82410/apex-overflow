// ============================================================================
// TrackSpec.js — 默认赛道兼容门面 + 多赛道注册表入口
// ----------------------------------------------------------------------------
// 旧模块通过 `import { ROUTE, PATCHES, heightAt, ... } from './TrackSpec.js'`
// 默认拿到天脊大奖赛环线；新模块应显式从 TrackRegistry.js 按 id 选择赛道，
// 再读取 track.route / track.heightAt / track.patches 等字段，实现多赛道切换。
// ============================================================================

import {
  TRACKS, TRACK_IDS, TRACK_SUMMARIES, DEFAULT_TRACK_ID, getTrack, hasTrack,
} from './TrackRegistry.js';
import { clamp01, smoothstep, smoother01, clamp, lerp } from './tracks/trackFactory.js';

export { TRACKS, TRACK_IDS, TRACK_SUMMARIES, DEFAULT_TRACK_ID, getTrack, hasTrack };
export { clamp01, smoothstep, smoother01, clamp, lerp };

const DEFAULT = getTrack(DEFAULT_TRACK_ID);

function resolveActiveTrackId() {
  try {
    if (typeof window !== 'undefined' && window.location) {
      const requested = new URLSearchParams(window.location.search).get('track');
      if (hasTrack(requested)) return requested;
    }
    if (typeof localStorage !== 'undefined') {
      const stored = localStorage.getItem('apex.track');
      if (hasTrack(stored)) return stored;
    }
  } catch {
    // file:// / private mode / Node 环境下回退默认赛道
  }
  return DEFAULT_TRACK_ID;
}

export const ACTIVE_TRACK_ID = resolveActiveTrackId();
export const ACTIVE_TRACK = getTrack(ACTIVE_TRACK_ID);

// 兼容旧模块：默认导出全部指向当前激活赛道（?track= 优先，其次 localStorage）
const ACTIVE = ACTIVE_TRACK;

export const WORLD_SIZE = ACTIVE.worldSize;
export const HALF = ACTIVE.half;

export const CHECKPOINTS = ACTIVE.checkpoints;
export const startPos = ACTIVE.start;
export const finishPos = ACTIVE.finish;
export const START = ACTIVE.start;
export const ROUTE = ACTIVE.route;

export const PATCHES = ACTIVE.patches;
export const JUMPS = ACTIVE.jumps;
export const BANKED_TURNS = ACTIVE.bankedTurns;
export const SECTIONS = ACTIVE.sections;
export const driftZones = ACTIVE.driftZones;
export const DRIFT_ZONES = ACTIVE.driftZones;

export const routeLength = ACTIVE.routeLength;
export const targetTime = ACTIVE.targetTime;
export const DEFAULT_TRACK = DEFAULT;

export const heightAt = (x, z) => ACTIVE.heightAt(x, z);
export const slopeAt = (x, z, eps = 0.8) => ACTIVE.slopeAt(x, z, eps);
export const distanceToRoute = (x, z) => ACTIVE.distanceToRoute(x, z);
export const routeHalfWidth = (x, z) => ACTIVE.routeHalfWidth(x, z);
export const sampleRoute = (s) => ACTIVE.sampleRoute(s);
