import { buildTrack } from './trackFactory.js';

// ============================================================================
// 01 · 天脊大奖赛环线 / APEX GRAND CIRCUIT
// ----------------------------------------------------------------------------
// 原 340m 世界正式扩展为 1080m × 1080m 的高原综合赛道：
//   · 蝶形双核布局：东西两片外环通过中央腰部钟摆段连成一体，不是圆形绕圈
//   · 14 个检查点、8 个赛段；外环高速弯 + 中央连续反向弯 + 西岭爬坡
//   · 21 个非水体附着/障碍区、6 个飞坡、4 个外倾弯
//   · 全场景无水：障碍只有泥槽与碎石，不再生成任何水面/水坑
// ============================================================================

const start = { x: 40, z: -470, h: 6, name: '天脊发车区', feature: 'grid' };

const checkpoints = [
  { x: 160,  z: -440, h: 12, r: 14, name: '赤焰大直道', feature: 'launch',    description: '宽阔起步直道末端，为进入松林高速弯预留刹车区' },
  { x: 355,  z: -365, h: 20, r: 14, name: '松林高速弯', feature: 'sweeper',   description: '全油门右扫弯，外侧为松林缓冲区' },
  { x: 485,  z: -180, h: 28, r: 14, name: '云顶上坡',   feature: 'climb',     description: '持续上坡并向右收紧，注意出弯动力' },
  { x: 435,  z: 15,   h: 32, r: 15, name: '东岸回旋',   feature: 'hairpin',   description: '外倾高速回旋，推荐手刹起漂' },
  { x: 320,  z: 170,  h: 24, r: 15, name: '云脊长弯',   feature: 'sweeper',   description: '下坡长右弯，外侧碎石带会削弱附着' },
  { x: 175,  z: 140,  h: 18, r: 14, name: '灯塔下坡',   feature: 'descent',   description: '快速下坡切入蝶形腰部，提前轻点刹车' },
  { x: 75,   z: 20,   h: 22, r: 14, name: '赤岩钟摆',   feature: 's-curve',   description: '蝶形腰部第一摆，重刹后贴近内线' },
  { x: -75,  z: 20,   h: 26, r: 14, name: '极光头颈',   feature: 'kink',      description: '腰部最窄的连续反向点，稳住方向避免推头' },
  { x: -175, z: 140,  h: 22, r: 14, name: '回声折返',   feature: 's-curve',   description: '反打进入西翼，漂移连击的黄金路段' },
  { x: -320, z: 180,  h: 18, r: 14, name: '风谷发夹',   feature: 'hairpin',   description: '低速窄线回头弯，出弯全油门进入岩壁段' },
  { x: -440, z: 30,   h: 28, r: 14, name: '岩壁隧道',   feature: 'technical', description: '岩壁夹道与连续泥槽，稳住方向' },
  { x: -458, z: -180, h: 34, r: 15, name: '西岭爬坡',   feature: 'climb',     description: '长距离上坡右弯，考验中段扭矩' },
  { x: -350, z: -370, h: 26, r: 15, name: '归航下坡',   feature: 'descent',   description: '高速左向下坡，冲线前最后一个漂移区' },
  { x: -165, z: -435, h: 16, r: 14, name: '星环收束',   feature: 'sweeper',   description: '西翼回收到发车区，保持速度冲过终点' },
];

const finish = { x: -55, z: -475, h: 8, name: '天脊终点', feature: 'finish' };

const sections = [
  { from: 0,  to: 2,  width: 10.8, name: '赤焰大直道', technique: '全油门起步，穿过飞坡后贴右线入弯', surface: 'asphalt' },
  { from: 2,  to: 4,  width: 10.4, name: '云顶连续弯', technique: '上坡重刹，外倾弯中维持半油门漂移', surface: 'gravel' },
  { from: 4,  to: 6,  width: 10.6, name: '东岸回旋线', technique: '下坡接长弯，提前避开碎石与泥槽', surface: 'asphalt' },
  { from: 6,  to: 8,  width: 10.2, name: '蝶形腰部',   technique: '左右重心快速转移，反打要快而柔', surface: 'asphalt' },
  { from: 8,  to: 10, width: 8.8,  name: '回声技术段', technique: '收窄走线，发夹前重刹并利用外侧缓冲', surface: 'gravel' },
  { from: 10, to: 12, width: 9.8,  name: '岩壁爬坡',   technique: '保持转速，别在泥槽里提前开油', surface: 'mud' },
  { from: 12, to: 14, width: 10.4, name: '西岭高台',   technique: '长弯贴着外倾线，出弯顺势下坡', surface: 'gravel' },
  { from: 14, to: 15, width: 11.0, name: '归航冲刺',   technique: '避开碎石带，直线全油门冲线', surface: 'asphalt' },
];

const patchDefs = [
  { type: 'gravel', seg: 0,  t: 0.30, lateral: 3.0,  r: 8.5,  depth: 0.16, name: '发车湾砾石带' },
  { type: 'gravel', seg: 1,  t: 0.45, lateral: -2.5, r: 8.0,  depth: 0.16, name: '松林碎石带' },
  { type: 'gravel', seg: 1,  t: 0.72, lateral: 4.8,  r: 6.5,  depth: 0.14, name: '林间碎石槽' },
  { type: 'mud',    seg: 2,  t: 0.27, lateral: 2.5,  r: 8.5,  depth: 1.25, name: '云顶泥槽' },
  { type: 'mud',    seg: 3,  t: 0.28, lateral: -3.0, r: 9.0,  depth: 1.15, name: '东岸泥槽' },
  { type: 'gravel', seg: 3,  t: 0.74, lateral: 5.0,  r: 7.5,  depth: 0.15, name: '回旋外侧碎石' },
  { type: 'gravel', seg: 4,  t: 0.28, lateral: 2.2,  r: 8.0,  depth: 0.16, name: '云脊碎石弯' },
  { type: 'mud',    seg: 5,  t: 0.50, lateral: -2.2, r: 9.0,  depth: 1.35, name: '灯塔泥泞' },
  { type: 'gravel', seg: 5,  t: 0.80, lateral: 3.5,  r: 7.5,  depth: 0.14, name: '下坡碎石' },
  { type: 'gravel', seg: 6,  t: 0.42, lateral: 2.8,  r: 8.0,  depth: 0.15, name: '北岸漂移石带' },
  { type: 'gravel', seg: 6,  t: 0.72, lateral: -4.8, r: 6.5,  depth: 0.14, name: '北岸浅砾' },
  { type: 'mud',    seg: 7,  t: 0.25, lateral: -2.5, r: 9.5,  depth: 1.20, name: '星环泥环' },
  { type: 'mud',    seg: 8,  t: 0.45, lateral: 1.8,  r: 8.0,  depth: 1.20, name: '极光泥潭' },
  { type: 'gravel', seg: 8,  t: 0.73, lateral: -4.5, r: 7.5,  depth: 0.14, name: '头颈碎石' },
  { type: 'gravel', seg: 9,  t: 0.50, lateral: 2.5,  r: 8.5,  depth: 0.15, name: '回声砾石区' },
  { type: 'mud',    seg: 10, t: 0.27, lateral: -2.2, r: 8.5,  depth: 1.25, name: '隧道前泥塘' },
  { type: 'mud',    seg: 11, t: 0.50, lateral: 2.8,  r: 9.0,  depth: 1.15, name: '西岭黏土槽' },
  { type: 'gravel', seg: 12, t: 0.48, lateral: -2.4, r: 9.0,  depth: 0.15, name: '风谷碎石坡' },
  { type: 'gravel', seg: 13, t: 0.25, lateral: 2.2,  r: 8.5,  depth: 0.15, name: '归航砾石洼' },
  { type: 'mud',    seg: 13, t: 0.82, lateral: -4.0, r: 7.5,  depth: 1.00, name: '收尾泥潭' },
  { type: 'gravel', seg: 14, t: 0.45, lateral: -2.5, r: 8.0,  depth: 0.14, name: '冲刺碎石' },
];

const jumpDefs = [
  { seg: 0,  t: 0.64, height: 2.2, len: 15, width: 8.6, lip: 0.32, name: '赤焰起飞坡' },
  { seg: 2,  t: 0.66, height: 2.6, len: 16, width: 8.2, lip: 0.30, name: '云顶跃台' },
  { seg: 4,  t: 0.66, height: 2.4, len: 14, width: 8.4, lip: 0.31, name: '东岸飞坡' },
  { seg: 7,  t: 0.64, height: 2.5, len: 15, width: 8.4, lip: 0.30, name: '星环跳台' },
  { seg: 10, t: 0.64, height: 2.3, len: 15, width: 8.0, lip: 0.32, name: '岩壁跃台' },
  { seg: 13, t: 0.63, height: 2.8, len: 15, width: 8.6, lip: 0.29, name: '西岭大飞坡' },
];

const bankedTurns = [
  { cp: 4,  rIn: 12, rOut: 46, height: 2.2, name: '东岸外倾回旋' },
  { cp: 8,  rIn: 14, rOut: 50, height: 1.8, name: '星环碗底' },
  { cp: 11, rIn: 12, rOut: 42, height: 2.0, name: '岩壁外倾' },
  { cp: 13, rIn: 14, rOut: 48, height: 2.4, name: '风谷高台外倾' },
];

const driftZones = [
  { cp: 4,  r: 30, speed: 72, type: 'sweeper', label: '东岸回旋 · 长漂' },
  { cp: 7,  r: 30, speed: 70, type: 's-curve', label: '蝶形腰部 · 连续反打' },
  { cp: 10, r: 24, speed: 46, type: 'hairpin', label: '风谷发夹 · 手刹起漂' },
  { cp: 12, r: 32, speed: 76, type: 'sweeper', label: '西岭爬坡 · 高速甩尾' },
  { cp: 14, r: 28, speed: 66, type: 'descent', label: '归航下坡 · 冲线漂移' },
];

const hills = [
  { x: 110,  z: 80,   r: 150, height: 26, power: 2.2 },
  { x: -120, z: 110,  r: 160, height: 28, power: 2.2 },
  { x: 150,  z: -100, r: 140, height: 20, power: 2.0 },
  { x: -160, z: -30,  r: 150, height: 24, power: 2.1 },
  { x: 40,   z: -170, r: 120, height: 18, power: 2.0 },
  { x: 528,  z: 250,  r: 150, height: 34, power: 1.8 },
  { x: -528, z: -250, r: 170, height: 38, power: 1.8 },
  { x: 480,  z: -450, r: 140, height: 26, power: 2.0 },
  { x: -480, z: 450,  r: 150, height: 30, power: 2.0 },
];

export default buildTrack({
  id: 'apex-grand',
  name: '天脊大奖赛环线',
  shortName: '天脊环线',
  tagline: '蝶形双核 · 4.4 倍规模高原综合赛道',
  description: '从赤焰大直道出发，沿 1080 米级高原先扫过东翼外环，再切入中央蝶形腰部连续反打，最后翻越西岭高台归航。两片外环与一条钟摆技术线交替，是检验控车与节奏的主赛道。',
  layout: 'butterfly',
  layoutLabel: '蝶形双核环线',
  difficulty: 2,
  region: '天脊高原',
  accent: '#0a84ff',
  accentSoft: '#e6f2ff',
  terrainStyle: 'alpine',
  worldSize: 1080,
  meshSegments: 384,
  seed: 1201,
  baseHeight: 18,
  corridorInner: 22,
  corridorOuter: 72,
  terrain: {
    baseHeight: 18,
    waveAmp1: 5.0, waveAmp2: 2.6,
    waveFreqX: 0.0062, waveFreqZ: 0.0051, waveFreqD: 0.0082,
    fbmAmp: 8.5, fbmFreq: 0.0078,
  },
  theme: {
    weather: 'clear',
    background: 'mountains',
    sky: 'kloofendal_48d_partly_cloudy_puresky_1k.hdr',
    skyTint: '#8ec5ff',
    grass: '#6e8f58',
    signAccent: '#0a84ff',
    groundPalette: {
      dirt: '#a58b61', dirtDark: '#67563a', grass: '#597a47', grassLush: '#436b3d',
      grassSun: '#849352', straw: '#a08e61', rock: '#767b82', gravel: '#918469', mud: '#4c351f',
    },
  },
  start, checkpoints, finish, sections, patchDefs, jumpDefs, bankedTurns, driftZones, hills,
  targetTime: 164,
});
