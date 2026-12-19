// ============================================================================
// TrackRegistry.js — 全部可选赛道的统一注册表
// ----------------------------------------------------------------------------
// 消费端只需 getTrack(id) 即可拿到自包含的赛道对象：
//   worldSize / half / route / checkpoints / patches / jumps / bankedTurns /
//   sections / driftZones / heightAt / slopeAt / distanceToRoute / routeHalfWidth ...
// ============================================================================

import apexGrandCircuit from './tracks/apexGrandCircuit.js';
import redwoodRally from './tracks/redwoodRally.js';
import duneCanyonSprint from './tracks/duneCanyonSprint.js';

export const TRACKS = Object.freeze([
  Object.freeze(apexGrandCircuit),
  Object.freeze(redwoodRally),
  Object.freeze(duneCanyonSprint),
]);

export const DEFAULT_TRACK_ID = TRACKS[0].id;
export const TRACK_IDS = Object.freeze(TRACKS.map((t) => t.id));

const BY_ID = new Map(TRACKS.map((track) => [track.id, track]));

/** 按 id 取赛道；未知 id 安全回退到默认赛道。 */
export function getTrack(id = DEFAULT_TRACK_ID) {
  return BY_ID.get(id) || TRACKS[0];
}

export function hasTrack(id) {
  return BY_ID.has(id);
}

/** 供菜单 / 存档 / 实时监视面板使用的轻量摘要（无函数、可 JSON 序列化）。 */
export const TRACK_SUMMARIES = Object.freeze(TRACKS.map((track) => Object.freeze({
  id: track.id,
  name: track.name,
  shortName: track.shortName,
  tagline: track.tagline,
  description: track.description,
  difficulty: track.difficulty,
  region: track.region,
  layout: track.layout,
  layoutLabel: track.layoutLabel,
  accent: track.accent,
  accentSoft: track.accentSoft,
  terrainStyle: track.terrainStyle,
  weather: track.theme.weather,
  worldSize: track.worldSize,
  routeLength: Math.round(track.routeLength),
  parTime: track.parTime,
  checkpoints: track.checkpoints.length,
  patches: track.patches.length,
  waterPatches: track.patches.filter((p) => p.type === 'water').length,
  mudPatches: track.patches.filter((p) => p.type === 'mud').length,
  jumps: track.jumps.length,
  bankedTurns: track.bankedTurns.length,
  driftZones: track.driftZones.length,
  elevationRange: (() => {
    let lo = Infinity, hi = -Infinity;
    for (const p of track.route) { lo = Math.min(lo, track.heightAt(p.x, p.z)); hi = Math.max(hi, track.heightAt(p.x, p.z)); }
    return Math.round(hi - lo);
  })(),
})));
