// 全图水坑移除专项（water_patrol）：在 data / 物理 / 视觉材质 / 音效 / UI / 文档层面做独立复核。
//   node tests/water_removal_patrol.test.mjs
// 与 tests/water_clipping.test.mjs 互补：本文件额外约束「干泥槽不得有镜面水感」「声音/粒子死代码清零」
// 「HUD 内部小地图兜底分支零 water 字面量」「审计覆盖 material/uniform」与文档同步。
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { TRACKS, TRACK_SUMMARIES } from '../src/world/TrackRegistry.js';
import { PATCHES } from '../src/world/TrackSpec.js';
import { SURFACES } from '../src/core/Config.js';

const ROOT = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const read = (rel) => fs.readFileSync(path.join(ROOT, rel), 'utf8');
const exists = (rel) => fs.existsSync(path.join(ROOT, rel));
const results = [];
const check = (name, ok, detail = '') => {
  results.push({ name, ok });
  console.log(`${ok ? 'PASS' : 'FAIL'}  ${name}${detail ? '  ' + detail : ''}`);
};

const WATER_WORDING = /水坑|水面|水域|涉水|湖岸|湖畔|绿洲|浅滩|溪流|溪谷|水花|水雾|\bwater\b|\bpuddle\b|\bsplash\b/i;

// 1) 赛道数据
const patchTypes = {};
let waterPatches = 0;
for (const t of TRACKS) {
  for (const p of t.patches) {
    patchTypes[p.type] = (patchTypes[p.type] || 0) + 1;
    if (p.type === 'water') waterPatches++;
  }
}
check('三赛道 patch 仅含 gravel / mud（water = 0）',
  waterPatches === 0 && Object.keys(patchTypes).sort().join(',') === 'gravel,mud',
  `${TRACKS.map((t) => `${t.id}:${t.patches.length}`).join(' · ')} · 合计 ${JSON.stringify(patchTypes)}`);
check('每赛道均含干泥槽与碎石带（≥3 / ≥3）',
  TRACKS.every((t) => t.patches.filter((p) => p.type === 'mud').length >= 3 && t.patches.filter((p) => p.type === 'gravel').length >= 3),
  TRACKS.map((t) => `${t.id}:mud${t.patches.filter((p) => p.type === 'mud').length}/gravel${t.patches.filter((p) => p.type === 'gravel').length}`).join(' '));
check('全量 patch 名称零水系词', PATCHES.every((p) => !WATER_WORDING.test(p.name || '')),
  PATCHES.filter((p) => WATER_WORDING.test(p.name || '')).map((p) => p.name).join(' | ') || '0 hits');
check('赛道摘要 waterPatches 恒为 0', TRACK_SUMMARIES.every((s) => s.waterPatches === 0));

let trackTextHits = [];
for (const track of TRACKS) {
  const texts = [
    track.name, track.tagline, track.description, track.layoutLabel,
    ...track.checkpoints.flatMap((cp) => [cp.name, cp.description]),
    ...track.sections.flatMap((sec) => [sec.name, sec.technique]),
    ...track.patches.flatMap((p) => [p.name]),
    ...track.jumps.map((j) => j.name),
    ...track.bankedTurns.map((b) => b.name),
    ...(track.driftZones || []).map((z) => z.label),
  ].filter(Boolean);
  for (const text of texts) if (WATER_WORDING.test(text)) trackTextHits.push(`${track.id}:${text}`);
}
check('赛道全部可见文案零水系词（中英文）', trackTextHits.length === 0, trackTextHits.slice(0, 3).join(' | ') || '0 hits');

// 2) 水体模块与配置
check('WaterSurface.js 已删除且全仓无引用',
  !exists('src/world/WaterSurface.js') && !fs.readdirSync(path.join(ROOT, 'src/world')).some((n) => /^Water/i.test(n)));
check('SURFACES 无 water 配置', !('water' in SURFACES), Object.keys(SURFACES).join(' · '));

// 3) Terrain 干泥槽 / 审计
const terrainSrc = read('src/world/Terrain.js');
const mudMat = terrainSrc.match(/new THREE\.MeshPhysicalMaterial\(\{[\s\S]{0,260}?roughness:\s*([\d.]+)[\s\S]{0,180}?clearcoat:\s*([\d.]+)/);
check('Terrain 干泥槽贴花为哑光材质（roughness ≥ 0.80 且 clearcoat ≤ 0.10，杜绝镜面水感）',
  !!mudMat && Number(mudMat[1]) >= 0.80 && Number(mudMat[2]) <= 0.10,
  mudMat ? `roughness=${mudMat[1]} clearcoat=${mudMat[2]}` : 'material block not found');
check('Terrain._auditWaterRemoval 覆盖 patch / 材质名 / customProgramCacheKey / uniform 键',
  /_auditWaterRemoval\(\)\s*\{/.test(terrainSrc)
  && /customProgramCacheKey/.test(terrainSrc)
  && /material\?\.uniforms/.test(terrainSrc)
  && /patchTypes:/.test(terrainSrc)
  && /auditedMeshes/.test(terrainSrc)
  && /markers/.test(terrainSrc));
check('Terrain 构造末尾（_buildTrackFurniture 之后）再次执行全量零水体审计',
  /this\._buildTrackFurniture\(\);\s*\n\s*this\._auditWaterRemoval\(\);/.test(terrainSrc));
check('Terrain waterAt()/waterSurfaceY() 恒 null 且无水面 uniform/网格构造',
  /waterAt\(\)\s*\{\s*return null;\s*\}/.test(terrainSrc)
  && /waterSurfaceY\(\)\s*\{\s*return null;\s*\}/.test(terrainSrc)
  && !/_waterUniform/.test(terrainSrc));

// 4) HUD / 小地图兜底分支与音效 / 粒子死代码
const minSrc = read('src/ui/Minimap.js');
const hudSrc = read('src/ui/Hud.js');
check('Minimap 贴花分支仅显式 mud / gravel（无 water 字面量）',
  !/p\.type === 'water'/.test(minSrc) && /p\.type === 'mud'/.test(minSrc) && /p\.type === 'gravel'/.test(minSrc));
check('Hud 内置小地图兜底分支仅显式 mud / gravel（无 water 字面量）',
  !/p\.type === 'water'/.test(hudSrc) && /p\.type !== 'mud' && p\.type !== 'gravel'/.test(hudSrc));
const sndSrc = read('src/core/SoundSystem.js');
check('SoundSystem 已删除 splash 水花音效方法与 water 表面音色',
  !/\bsplash\s*\(/.test(sndSrc) && !/TIRE_SURF\s*=\s*\{[^}]*\bwater\b/s.test(sndSrc) && !/水花|水雾|入水/.test(sndSrc));
const fxSrc = read('src/fx/Effects.js');
const ambSrc = read('src/fx/AmbientFX.js');
check('Effects / AmbientFX 无 water 粒子类型与水雾/水面分支',
  !/\bwater\b/i.test(fxSrc) && !/p\.type !== 'water'|p\.type === 'water'|水雾/.test(ambSrc));
const vehSrc = read('src/physics/Vehicle.js');
check('Vehicle 不再调用水查询 / 水阻力实现（仅保留恒 0 兼容诊断字段）',
  !/_applyWater|waterAt\(|waterSurfaceY\(|_waterSample/.test(vehSrc));

// 5) 玩家可见文案 / 文档
const indexSrc = read('index.html');
const indexHits = (indexSrc.match(/水坑|水面|水面完整性|\.l-water|湖岸|涉水/g) || []);
check('index.html 无 .l-water、水坑 / 水面 / 涉水 / 湖岸 文案', indexHits.length === 0, indexHits.join(', ') || '0 hits');
const readme = read('README.md');
check('README 不再宣传水坑 / 水面 / 水花', !/水坑|水面|水域|涉水|water|splash/i.test(readme.replace(/zero water bodies/gi, '')));

// 6) 实机巡查产物（若已生成，则校验三赛道全部通过）
const reportPath = path.join(ROOT, '.collab/water-patrol/report.json');
if (fs.existsSync(reportPath)) {
  const report = JSON.parse(fs.readFileSync(reportPath, 'utf8'));
  const tracks = Object.values(report.tracks || {});
  check('实机巡查报告：三赛道 audit.ok 全真、sceneHits / gridHits / consoleErrors 全 0',
    tracks.length === 3
    && tracks.every((t) => t.audit?.ok === true && t.scene.sceneHits.length === 0 && t.grid.waterAtHits + t.grid.waterSurfaceHits === 0 && t.consoleErrors.length === 0),
    tracks.map((t) => `${t.activeTrack}:ok=${t.audit?.ok},meshHits=${t.scene.sceneHits.length},gridHits=${t.grid.waterAtHits + t.grid.waterSurfaceHits},err=${t.consoleErrors.length}`).join(' | '));
  check('实机巡查报告：可见文案水系词仅允许零水体审计标签（0 处真实水坑文案）',
    tracks.every((t) => t.visibleWording.lines.every((line) => /零水体|零水域|0 水域|无水|已整体移除/.test(line))),
    tracks.map((t) => `${t.activeTrack}:${JSON.stringify(t.visibleWording.hits)}`).join(' | '));
} else {
  console.log('SKIP  .collab/water-patrol/report.json 尚未生成（运行 node .collab/water-patrol/patrol.mjs 后可复核）');
}

const failed = results.filter((r) => !r.ok);
console.log(`\n全图水坑移除巡查：${results.length - failed.length}/${results.length} 项通过`);
if (failed.length) {
  console.log('失败项：', failed.map((f) => f.name).join('; '));
  process.exitCode = 1;
}
