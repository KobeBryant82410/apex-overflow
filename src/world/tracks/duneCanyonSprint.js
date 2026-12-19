import { buildTrack } from './trackFactory.js';

// ============================================================================
// 03 · 落日峡谷冲刺 / DUNE CANYON SPRINT
// ----------------------------------------------------------------------------
// 1000m × 1000m 赤漠峡谷高速赛道，约 2.87km：
//   · 漩涡回旋布局：沿公路式外环高速推进，后半段向内收束到涡心终点
//   · 13 个检查点、7 个赛段；超长直道、重刹直角弯、六处飞坡
//   · 23 个非水体附着/障碍区（以碎石与干泥为主，无水坑/绿洲/水面）
//   · 高落差与外环高速弯，适合高动力车释放极速
// ============================================================================

const start = { x: -430, z: -410, h: 10, name: '落日发车湾', feature: 'grid' };

const checkpoints = [
  { x: -180, z: -430, h: 14, r: 14, name: '沙海大直道', feature: 'launch',    description: '超长起跑直道，先稳住飞坡落地再全油门' },
  { x: 90,   z: -420, h: 18, r: 14, name: '赤岩高速弯', feature: 'sweeper',   description: '公路式宽阔右扫弯，外侧为沙丘缓冲区' },
  { x: 320,  z: -360, h: 24, r: 14, name: '风蚀拱门',   feature: 'climb',     description: '上坡直道穿过天然砂岩拱门外侧' },
  { x: 410,  z: -190, h: 30, r: 15, name: '赤壁回旋',   feature: 'hairpin',   description: '重刹进入外倾高速回旋，走外线再切弯心' },
  { x: 415,  z: 40,   h: 26, r: 15, name: '沙脊长弯',   feature: 'sweeper',   description: '长距离下坡右弯，可维持高速漂移' },
  { x: 320,  z: 235,  h: 22, r: 14, name: '金丘脊线',   feature: 'crest',     description: '跨过沙丘高脊后进入连续飞坡区' },
  { x: 145,  z: 355,  h: 28, r: 14, name: '红岩看台',   feature: 'sweeper',   description: '高落差外倾弯，外侧可俯瞰整条公路外环' },
  { x: -80,  z: 380,  h: 24, r: 14, name: '孤峰折返',   feature: 'kink',      description: '高速左向折返，控制入弯节奏' },
  { x: -265, z: 310,  h: 18, r: 14, name: '枯河床',     feature: 'technical', description: '干涸河床碎石带，注意侧向抓地变化' },
  { x: -345, z: 160,  h: 24, r: 14, name: '落日峡谷',   feature: 'canyon',    description: '峡谷石壁夹道，出弯进入向内收束的涡心线' },
  { x: -215, z: 50,   h: 30, r: 15, name: '鹰嘴高台',   feature: 'climb',     description: '连续爬坡后的直角弯，引擎与轮胎双重考验' },
  { x: -20,  z: 50,   h: 26, r: 15, name: '赤漠回旋',   feature: 'sweeper',   description: '涡心高速弯，出弯后长直线直指终点' },
  { x: 105,  z: -70,  h: 22, r: 14, name: '涡心切线',   feature: 'descent',   description: '长下坡右弯接飞坡，冲线前最后的加速段' },
];

const finish = { x: 20, z: -165, h: 16, name: '落日终点', feature: 'finish' };

const sections = [
  { from: 0,  to: 2,  width: 10.8, name: '沙海大直道', technique: '全油门冲刺，飞坡落地后继续保持直线', surface: 'asphalt' },
  { from: 2,  to: 4,  width: 10.4, name: '赤岩高速段', technique: '外内外走线，别让后轮压到碎石肩', surface: 'asphalt' },
  { from: 4,  to: 6,  width: 10.8, name: '赤壁长弯',   technique: '高速长弯接重刹回旋，提前避开外侧砾石', surface: 'asphalt' },
  { from: 6,  to: 8,  width: 10.0, name: '沙丘翻越',   technique: '连续飞坡控制车身，落地再补油', surface: 'gravel' },
  { from: 8,  to: 10, width: 9.4,  name: '风蚀峡谷',   technique: '收窄走线，快打方向通过折返点', surface: 'mud' },
  { from: 10, to: 12, width: 10.2, name: '涡心爬坡',   technique: '长爬坡保持中高转速，出弯顺势下坡', surface: 'gravel' },
  { from: 12, to: 14, width: 10.8, name: '涡心冲刺',   technique: '飞坡后直线加速，利用氮气冲过终点', surface: 'asphalt' },
];

const patchDefs = [
  { type: 'gravel', seg: 0,  t: 0.30, lateral: 2.8,  r: 8.5, depth: 0.16, name: '发车湾砾石带' },
  { type: 'gravel', seg: 1,  t: 0.30, lateral: 2.8,  r: 8.5, depth: 0.16, name: '赤岩砾石带' },
  { type: 'gravel', seg: 1,  t: 0.68, lateral: -4.5, r: 7.0, depth: 0.16, name: '赤岩碎石' },
  { type: 'gravel', seg: 2,  t: 0.30, lateral: 2.5,  r: 8.5, depth: 0.15, name: '拱门碎石坡' },
  { type: 'gravel', seg: 3,  t: 0.30, lateral: -3.0, r: 9.0, depth: 0.17, name: '回旋碎石带' },
  { type: 'gravel', seg: 3,  t: 0.68, lateral: 4.5,  r: 6.5, depth: 0.16, name: '回旋砾石洼' },
  { type: 'mud',    seg: 4,  t: 0.30, lateral: 2.2,  r: 8.5, depth: 1.05, name: '海市干泥槽' },
  { type: 'gravel', seg: 5,  t: 0.30, lateral: -2.5, r: 8.5, depth: 0.16, name: '脊线碎石' },
  { type: 'gravel', seg: 5,  t: 0.68, lateral: 4.5,  r: 6.5, depth: 0.16, name: '沙丘砾石槽' },
  { type: 'gravel', seg: 6,  t: 0.30, lateral: 2.8,  r: 8.5, depth: 0.17, name: '看台碎石' },
  { type: 'mud',    seg: 6,  t: 0.84, lateral: -4.2, r: 6.5, depth: 0.95, name: '看台泥洼' },
  { type: 'gravel', seg: 7,  t: 0.48, lateral: -2.2, r: 8.5, depth: 0.15, name: '折返碎石' },
  { type: 'gravel', seg: 8,  t: 0.30, lateral: 2.5,  r: 8.5, depth: 0.16, name: '河床砾石带' },
  { type: 'gravel', seg: 8,  t: 0.70, lateral: -4.2, r: 7.0, depth: 0.15, name: '河床砾石' },
  { type: 'mud',    seg: 9,  t: 0.32, lateral: -2.5, r: 8.5, depth: 1.00, name: '峡谷泥槽' },
  { type: 'gravel', seg: 10, t: 0.30, lateral: 2.5,  r: 8.5, depth: 0.16, name: '高台碎石' },
  { type: 'gravel', seg: 10, t: 0.66, lateral: -4.0, r: 6.5, depth: 0.16, name: '高台砾石带' },
  { type: 'gravel', seg: 11, t: 0.30, lateral: -2.0, r: 8.0, depth: 0.16, name: '顶点碎石' },
  { type: 'gravel', seg: 11, t: 0.68, lateral: 4.0,  r: 6.5, depth: 0.16, name: '涡心砾石带' },
  { type: 'gravel', seg: 12, t: 0.24, lateral: 2.0,  r: 7.5, depth: 0.14, name: '归途碎石' },
  { type: 'gravel', seg: 13, t: 0.45, lateral: -2.5, r: 8.5, depth: 0.15, name: '终点直道碎石' },
  { type: 'gravel', seg: 2,  t: 0.86, lateral: -4.0, r: 5.5, depth: 0.15, name: '拱门旁砾石洼' },
  { type: 'gravel', seg: 9,  t: 0.52, lateral: 4.0,  r: 5.5, depth: 0.13, name: '峡谷旁砾石' },
];

const jumpDefs = [
  { seg: 0,  t: 0.62, height: 2.4, len: 15, width: 9.0, lip: 0.31, name: '沙海起飞坡' },
  { seg: 2,  t: 0.68, height: 2.8, len: 16, width: 8.8, lip: 0.29, name: '拱门飞坡' },
  { seg: 4,  t: 0.66, height: 2.5, len: 14, width: 8.8, lip: 0.30, name: '赤壁飞坡' },
  { seg: 6,  t: 0.62, height: 3.0, len: 15, width: 8.6, lip: 0.28, name: '金丘大跃台' },
  { seg: 12, t: 0.68, height: 2.6, len: 14, width: 8.4, lip: 0.30, name: '峡谷跃台' },
  { seg: 11, t: 0.62, height: 2.8, len: 14, width: 8.8, lip: 0.29, name: '涡心大飞坡' },
];

const bankedTurns = [
  { cp: 4,  rIn: 13, rOut: 46, height: 2.6, name: '赤壁外倾回旋' },
  { cp: 7,  rIn: 14, rOut: 48, height: 2.0, name: '红岩看台外倾' },
  { cp: 10, rIn: 12, rOut: 44, height: 2.2, name: '落日峡谷外倾' },
  { cp: 12, rIn: 13, rOut: 46, height: 2.8, name: '涡心外倾' },
];

const driftZones = [
  { cp: 4,  r: 32, speed: 80, type: 'sweeper', label: '赤壁回旋 · 超长高速漂移' },
  { cp: 6,  r: 34, speed: 78, type: 'sweeper', label: '沙脊长弯 · 维持油门' },
  { cp: 8,  r: 26, speed: 64, type: 'hairpin', label: '红岩看台 · 重心转移' },
  { cp: 10, r: 28, speed: 52, type: 'kink', label: '落日峡谷 · 快速反打' },
  { cp: 13, r: 28, speed: 60, type: 'sweeper', label: '涡心切线 · 冲线漂移' },
];

const hills = [
  { x: 60,   z: 60,   r: 170, height: 26, power: 2.1 },
  { x: -120, z: 80,   r: 140, height: 22, power: 2.0 },
  { x: 120,  z: -100, r: 140, height: 18, power: 2.0 },
  { x: -160, z: -80,  r: 140, height: 24, power: 2.1 },
  { x: 0,    z: -190, r: 120, height: 16, power: 2.0 },
  { x: -495, z: 250,  r: 150, height: 34, power: 1.8 },
  { x: 495,  z: 260,  r: 160, height: 32, power: 1.8 },
  { x: 490,  z: -300, r: 150, height: 36, power: 1.8 },
  { x: -490, z: -330, r: 160, height: 30, power: 1.8 },
];

export default buildTrack({
  id: 'dune-canyon',
  name: '落日峡谷冲刺',
  shortName: '落日峡谷',
  tagline: '漩涡回旋 · 公路直道、六连飞坡与内收弯道',
  description: '在 1000 米级赤漠峡谷中完成约 3 公里的高速冲刺。先沿公路式外环长直道全油门推进，穿过六处飞坡与重刹回旋，后半段持续向内收束到涡心终点；宽阔高速弯与爬坡段让动力与走线同样重要。',
  layout: 'spiral',
  layoutLabel: '漩涡回旋',
  difficulty: 2,
  region: '赤漠峡谷',
  accent: '#c94f1c',
  accentSoft: '#fff0e8',
  terrainStyle: 'dune',
  worldSize: 1000,
  meshSegments: 352,
  seed: 3301,
  baseHeight: 22,
  corridorInner: 22,
  corridorOuter: 70,
  terrain: {
    baseHeight: 22,
    waveAmp1: 4.8, waveAmp2: 2.2,
    waveFreqX: 0.0066, waveFreqZ: 0.0052, waveFreqD: 0.0088,
    fbmAmp: 7.8, fbmFreq: 0.0081,
  },
  theme: {
    weather: 'sunset',
    background: 'desert',
    sky: 'qwantani_sunset_puresky_1k.hdr',
    skyTint: '#ffb178',
    grass: '#a48d58',
    signAccent: '#c94f1c',
    fogHint: '#d39a72',
    groundPalette: {
      dirt: '#b58b5e', dirtDark: '#765336', grass: '#938957', grassLush: '#726f49',
      grassSun: '#b29458', straw: '#bf9a68', rock: '#9a6950', gravel: '#a38768', mud: '#533a26',
    },
  },
  start, checkpoints, finish, sections, patchDefs, jumpDefs, bankedTurns, driftZones, hills,
  targetTime: 154,
});
