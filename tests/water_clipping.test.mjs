// 场景零水体验收（原水面穿模测试已随「整体移除水体」需求重写）：
//   node tests/water_clipping.test.mjs
// 覆盖数据、源码接线、配置与界面四个层面，确保水体不再被构造或展示。
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { TRACKS, TRACK_SUMMARIES } from '../src/world/TrackRegistry.js';
import { SURFACES } from '../src/core/Config.js';

const ROOT = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const read = (rel) => fs.readFileSync(path.join(ROOT, rel), 'utf8');
const results = [];
const check = (name, ok, detail = '') => {
  results.push({ name, ok });
  console.log(`${ok ? 'PASS' : 'FAIL'}  ${name}${detail ? '  ' + detail : ''}`);
};

const WATER_WORDING = /水坑|水面|水域|涉水|湖岸|绿洲|浅滩|溪流|溪谷|水花/;
const waterPatches = TRACKS.reduce((sum, track) => sum + track.patches.filter((p) => p.type === 'water').length, 0);
check('三赛道数据零 water patch', waterPatches === 0, `water=${waterPatches}`);
check('赛道摘要零水体计数', TRACK_SUMMARIES.every((s) => s.waterPatches === 0),
  TRACK_SUMMARIES.map((s) => `${s.id}:${s.waterPatches}`).join(' · '));

let wordingHits = [];
for (const track of TRACKS) {
  const visibleText = [
    track.name, track.tagline, track.description,
    ...track.checkpoints.flatMap((cp) => [cp.name, cp.description]),
    ...track.sections.flatMap((sec) => [sec.name, sec.technique]),
    ...track.patches.flatMap((p) => [p.name]),
    ...track.jumps.map((j) => j.name),
    ...track.bankedTurns.map((b) => b.name),
    ...(track.driftZones || []).map((z) => z.label),
  ].filter(Boolean);
  for (const text of visibleText) if (WATER_WORDING.test(text)) wordingHits.push(`${track.id}:${text}`);
}
check('赛道可见文案零水系词', wordingHits.length === 0, wordingHits.slice(0, 3).join(' | ') || '0 hits');

const terrainSrc = read('src/world/Terrain.js');
check('Terrain 不再 import/实例化 WaterSurface',
  !/WaterSurface/.test(terrainSrc) && !/new\s+Water(Basin|Surface)/.test(terrainSrc));
check('Terrain waterAt / waterSurfaceY 恒返回 null',
  /waterSurfaceY\(\)\s*\{\s*return null;\s*\}/.test(terrainSrc) && /waterAt\(\)\s*\{\s*return null;\s*\}/.test(terrainSrc));
check('Terrain 不再创建水面网格或残留水 uniform',
  !/_waterUniform\s*\.value/.test(terrainSrc) && !/createWaterBasin|buildWaterGeometry/.test(terrainSrc)
  && /_auditWaterRemoval\(\)/.test(terrainSrc) && /for \(const p of this\.puddles\)/.test(terrainSrc) === false);
check('Terrain 不生成 water 贴花', /if \(p\.type === 'water'\) continue;/.test(terrainSrc));

const srcFiles = [];
const walk = (dir) => {
  for (const entry of fs.readdirSync(path.join(ROOT, dir), { withFileTypes: true })) {
    const rel = `${dir}/${entry.name}`;
    if (entry.isDirectory()) walk(rel);
    else if (/\.(js|mjs)$/.test(entry.name)) srcFiles.push(rel);
  }
};
walk('src');
const importers = srcFiles.filter((rel) => rel !== 'src/world/WaterSurface.js'
  && /WaterSurface\.js/.test(read(rel)));
check('运行时模块零 WaterSurface 引用', importers.length === 0, importers.join(', ') || '0 importers');
check('旧 WaterSurface.js 已从源码树整体移除',
  !fs.existsSync(path.join(ROOT, 'src/world/WaterSurface.js')));

check('SURFACES 已移除 water 配置', !('water' in SURFACES), Object.keys(SURFACES).join(' · '));
check('SURFACES 含 asphalt / gravel / mud 三级路面',
  ['asphalt', 'gravel', 'mud'].every((key) => SURFACES[key] && Number.isFinite(SURFACES[key].mu))
  && SURFACES.asphalt.mu > SURFACES.gravel.mu && SURFACES.gravel.mu > SURFACES.mud.mu,
  `μ ${SURFACES.asphalt?.mu} > ${SURFACES.gravel?.mu} > ${SURFACES.mud?.mu}`);

const indexSrc = read('index.html');
check('大厅与图例不再展示水坑 / 水面',
  !/水坑|水面完整性|\.l-water|湖岸|涉水/.test(indexSrc),
  (indexSrc.match(/水坑|水面完整性|\.l-water|湖岸|涉水/g) || []).join(', ') || '0 hits');
const minSrc = read('src/ui/Minimap.js');
const ambSrc = read('src/fx/AmbientFX.js');
check('Minimap / AmbientFX 已移除水坑分支与水雾',
  !/p\.type === 'water'/.test(minSrc) && !/水雾|p\.type !== 'water'/.test(ambSrc));

const failed = results.filter((r) => !r.ok);
console.log(`\n零水体验收：${results.length - failed.length}/${results.length} 项通过`);
if (failed.length) {
  console.log('失败项：', failed.map((f) => f.name).join('; '));
  process.exitCode = 1;
}
