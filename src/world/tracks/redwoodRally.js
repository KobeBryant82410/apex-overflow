import { buildTrack } from './trackFactory.js';

// ============================================================================
// 02 · 赤杉拉力环线 / REDWOOD RALLY
// ----------------------------------------------------------------------------
// 960m × 960m 温带雨林拉力赛道，约 2.67km：
//   · S 形穿越布局：上、中、下三段横切由四次纵向折返串起，起终点分离
//   · 12 个检查点、7 个赛段；窄线、连续深泥、碎石与反向弯
//   · 23 个非水体附着/障碍区、5 个低矮飞坡、4 个外倾弯
//   · 与天脊环线相比更重视精准走线、刹车点与低附着控制
// ============================================================================

const start = { x: -360, z: -415, h: 6, name: '红杉营地发车区', feature: 'grid' };

const checkpoints = [
  { x: -180, z: -400, h: 10, r: 13, name: '红杉林门',   feature: 'launch',    description: '林间出弯直道，湿润落叶覆盖路肩' },
  { x: 90,   z: -375, h: 14, r: 13, name: '苔藓直道',   feature: 'sweeper',   description: '第一段横切长直道，右前方有泥槽陷阱' },
  { x: 330,  z: -300, h: 19, r: 13, name: '松针右弯',   feature: 'technical', description: '第一折返，提前减速切入纵向林道' },
  { x: 390,  z: -120, h: 24, r: 13, name: '雾谷下切',   feature: 'descent',   description: '沿东侧下切，外倾回环后接左向横切' },
  { x: 250,  z: 5,    h: 19, r: 13, name: '雨林回环',   feature: 'hairpin',   description: '外倾回环后接反向弯，适合手刹起漂' },
  { x: 30,   z: 35,   h: 15, r: 13, name: '倒木横切',   feature: 'descent',   description: '第二段横切，湿滑落叶路面提前减速' },
  { x: -200, z: 70,   h: 19, r: 13, name: '树冠左弯',   feature: 'sweeper',   description: '林冠间长距离缓弯，全油门衔接西坡' },
  { x: -365, z: 175,  h: 23, r: 13, name: '西坡发夹',   feature: 'hairpin',   description: '第二次纵向折返，紧凑反向组合弯' },
  { x: -390, z: 300,  h: 20, r: 13, name: '湿泥下坡',   feature: 'technical', description: '最窄的林道技术段，精准保持赛车线' },
  { x: -250, z: 380,  h: 16, r: 13, name: '南缘折返',   feature: 's-curve',   description: '最后一次回头，进入第三段横切冲刺' },
  { x: 40,   z: 390,  h: 12, r: 13, name: '红杉冲刺',   feature: 'climb',     description: '长直道全油门，利用外倾弯衔接归营段' },
  { x: 295,  z: 400,  h: 8,  r: 13, name: '归营直道',   feature: 'descent',   description: '下坡左弯，随后进入营地终点冲刺' },
];

const finish = { x: 395, z: 415, h: 6, name: '红杉营地终点', feature: 'finish' };

const sections = [
  { from: 0,  to: 2,  width: 9.4,  name: '红杉上层',   technique: '起步飞坡后稳住车身，向右折返前重刹', surface: 'asphalt' },
  { from: 2,  to: 4,  width: 9.2,  name: '东侧纵切',   technique: '下坡与碎石交替，尽量走外线', surface: 'gravel' },
  { from: 4,  to: 6,  width: 10.0, name: '雨林回环',   technique: '长弯保持半油门，利用外倾线', surface: 'mud' },
  { from: 6,  to: 8,  width: 8.3,  name: '倒木技术段', technique: '窄路连续反打，漂移不要过度甩尾', surface: 'mud' },
  { from: 8,  to: 10, width: 8.8,  name: '西坡发夹',   technique: '重刹进发夹，提前开油防打滑', surface: 'gravel' },
  { from: 10, to: 12, width: 9.1,  name: '红杉下层',   technique: '低附着力长直道，顺着车辙稳定给油', surface: 'mud' },
  { from: 12, to: 13, width: 10.2, name: '营地冲刺',   technique: '避开最后碎石带，直线冲线', surface: 'asphalt' },
];

const patchDefs = [
  { type: 'gravel', seg: 0,  t: 0.30, lateral: 2.8,  r: 8.5, depth: 0.15, name: '营地砾石带' },
  { type: 'mud',    seg: 1,  t: 0.32, lateral: -2.2, r: 8.5, depth: 1.25, name: '松针泥槽' },
  { type: 'gravel', seg: 1,  t: 0.68, lateral: 4.5,  r: 6.5, depth: 0.14, name: '林道碎石槽' },
  { type: 'mud',    seg: 2,  t: 0.30, lateral: 2.5,  r: 8.5, depth: 1.10, name: '雾谷泥槽' },
  { type: 'mud',    seg: 3,  t: 0.30, lateral: -2.8, r: 8.0, depth: 0.95, name: '回环泥洼' },
  { type: 'mud',    seg: 3,  t: 0.70, lateral: 4.0,  r: 6.5, depth: 1.00, name: '苔藓泥边' },
  { type: 'mud',    seg: 4,  t: 0.30, lateral: 2.2,  r: 8.0, depth: 1.20, name: '下坡泥泞' },
  { type: 'gravel', seg: 5,  t: 0.32, lateral: -2.5, r: 8.5, depth: 0.15, name: '木桥碎石带' },
  { type: 'gravel', seg: 5,  t: 0.72, lateral: 4.2,  r: 7.0, depth: 0.15, name: '木桥碎石' },
  { type: 'mud',    seg: 6,  t: 0.30, lateral: 2.8,  r: 8.5, depth: 1.10, name: '倒木泥洼' },
  { type: 'mud',    seg: 6,  t: 0.66, lateral: -4.2, r: 6.5, depth: 1.00, name: '倒木泥潭' },
  { type: 'gravel', seg: 7,  t: 0.30, lateral: -2.2, r: 8.5, depth: 0.15, name: '树冠碎石坡' },
  { type: 'mud',    seg: 8,  t: 0.32, lateral: 2.2,  r: 8.0, depth: 1.30, name: '技术段泥槽' },
  { type: 'gravel', seg: 8,  t: 0.72, lateral: -4.2, r: 7.0, depth: 0.15, name: '技术段碎石' },
  { type: 'mud',    seg: 9,  t: 0.30, lateral: -2.5, r: 8.5, depth: 1.00, name: '发夹前泥槽' },
  { type: 'mud',    seg: 9,  t: 0.70, lateral: 4.0,  r: 6.5, depth: 1.05, name: '发夹外侧泥塘' },
  { type: 'gravel', seg: 10, t: 0.30, lateral: 2.5,  r: 8.5, depth: 0.15, name: '南缘砾石带' },
  { type: 'gravel', seg: 11, t: 0.30, lateral: -2.0, r: 7.5, depth: 0.14, name: '归营碎石' },
  { type: 'gravel', seg: 12, t: 0.42, lateral: 2.0,  r: 6.5, depth: 0.15, name: '营地末段碎石带' },
  { type: 'gravel', seg: 12, t: 0.80, lateral: -3.0, r: 6.0, depth: 0.14, name: '营地末段碎石' },
  { type: 'mud',    seg: 2,  t: 0.76, lateral: -3.4, r: 5.5, depth: 0.90, name: '雾谷旁泥洼' },
  { type: 'mud',    seg: 4,  t: 0.48, lateral: -2.5, r: 5.5, depth: 0.85, name: '苔藓旁泥洼' },
  { type: 'gravel', seg: 7,  t: 0.50, lateral: 3.8,  r: 5.5, depth: 0.13, name: '树冠旁碎石' },
];

const jumpDefs = [
  { seg: 0,  t: 0.66, height: 1.7, len: 14, width: 8.0, lip: 0.34, name: '营地土坡' },
  { seg: 2,  t: 0.68, height: 1.8, len: 14, width: 7.6, lip: 0.33, name: '雾谷飞坡' },
  { seg: 4,  t: 0.72, height: 1.6, len: 13, width: 7.8, lip: 0.34, name: '苔藓土坡' },
  { seg: 7,  t: 0.72, height: 1.9, len: 14, width: 7.6, lip: 0.32, name: '倒木飞坡' },
  { seg: 10, t: 0.72, height: 1.8, len: 14, width: 7.8, lip: 0.33, name: '高台跃坡' },
];

const bankedTurns = [
  { cp: 3,  rIn: 10, rOut: 40, height: 1.6, name: '雨林回环外倾' },
  { cp: 6,  rIn: 10, rOut: 38, height: 1.4, name: '倒木弯外倾' },
  { cp: 9,  rIn: 10, rOut: 38, height: 1.5, name: '发夹外倾' },
  { cp: 11, rIn: 11, rOut: 40, height: 1.8, name: '归营外倾' },
];

const driftZones = [
  { cp: 4,  r: 24, speed: 50, type: 'sweeper', label: '雨林回环 · 外倾长漂' },
  { cp: 6,  r: 22, speed: 42, type: 's-curve', label: '倒木横切 · 连续反打' },
  { cp: 8,  r: 24, speed: 54, type: 'sweeper', label: '湿泥下坡 · 顺势甩尾' },
  { cp: 10, r: 20, speed: 38, type: 'hairpin', label: '南缘折返 · 手刹起漂' },
  { cp: 12, r: 22, speed: 45, type: 'descent', label: '归营直道 · 收尾漂移' },
];

const hills = [
  { x: 20,   z: 20,   r: 150, height: 14, power: 2.0 },
  { x: -100, z: -50,  r: 120, height: 12, power: 2.0 },
  { x: 150,  z: 20,   r: 100, height: 10, power: 2.0 },
  { x: -460, z: 250,  r: 140, height: 22, power: 1.9 },
  { x: 420,  z: 280,  r: 150, height: 24, power: 1.9 },
  { x: 430,  z: -300, r: 160, height: 26, power: 1.8 },
  { x: -420, z: -280, r: 150, height: 22, power: 1.9 },
  { x: 450,  z: 20,   r: 110, height: 18, power: 2.0 },
];

export default buildTrack({
  id: 'redwood-rally',
  name: '赤杉拉力环线',
  shortName: '赤杉拉力',
  tagline: 'S 形穿越 · 三横四纵的林道拉锯',
  description: '在 960 米级温带雨林中完成一条三段横切、四次纵向折返的 S 形穿越。狭窄林道、连续深泥、碎石与紧凑反向弯构成节奏密集的拉力考验；这里不拼极速，拼的是刹车点与稳定走线。',
  layout: 'serpentine',
  layoutLabel: 'S 形穿越',
  difficulty: 3,
  region: '赤杉雨林',
  accent: '#b85c24',
  accentSoft: '#fff0e4',
  terrainStyle: 'redwood',
  worldSize: 960,
  meshSegments: 336,
  seed: 2207,
  baseHeight: 12,
  corridorInner: 20,
  corridorOuter: 66,
  terrain: {
    baseHeight: 12,
    waveAmp1: 3.6, waveAmp2: 1.8,
    waveFreqX: 0.0074, waveFreqZ: 0.0062, waveFreqD: 0.0102,
    fbmAmp: 7.0, fbmFreq: 0.0095,
  },
  theme: {
    weather: 'overcast',
    background: 'coast',
    sky: 'kloofendal_overcast_puresky_1k.hdr',
    skyTint: '#a9c5cc',
    grass: '#557a57',
    signAccent: '#b85c24',
    fogHint: '#c4d0cc',
    groundPalette: {
      dirt: '#847056', dirtDark: '#4d4030', grass: '#4b704c', grassLush: '#355f40',
      grassSun: '#738653', straw: '#96865d', rock: '#6f777a', gravel: '#8b816d', mud: '#3e2d1c',
    },
  },
  start, checkpoints, finish, sections, patchDefs, jumpDefs, bankedTurns, driftZones, hills,
  targetTime: 132,
});
