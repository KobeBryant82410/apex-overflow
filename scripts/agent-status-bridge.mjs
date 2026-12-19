import { mkdir, readdir, readFile, rename, writeFile } from 'node:fs/promises';
import { watch } from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const statusDir = path.join(root, '.collab', 'status');
const outputFile = path.join(root, 'public', 'agent-status.json');
const once = process.argv.includes('--once');
const intervalMs = 1000;

const fallback = {
  name: 'root',
  role: '总控 / 集成与界面',
  phase: '等待子智能体',
  status: 'busy',
  progress: 0,
  currentTask: '汇总状态',
  tasks: [],
  checks: [],
  updatedAt: new Date().toISOString(),
};

async function readAgents() {
  let entries = [];
  try {
    entries = await readdir(statusDir, { withFileTypes: true });
  } catch {
    return [];
  }
  const agents = [];
  for (const entry of entries) {
    if (!entry.isFile() || !entry.name.endsWith('.json')) continue;
    try {
      const raw = await readFile(path.join(statusDir, entry.name), 'utf8');
      const item = JSON.parse(raw);
      if (!item || typeof item !== 'object') continue;
      agents.push(item);
    } catch {
      // A sub-agent may be halfway through replacing a file. The next tick retries.
    }
  }
  const order = { root: 0, tracks: 1, physics: 2, desktop: 3 };
  agents.sort((a, b) => (order[a.name] ?? 99) - (order[b.name] ?? 99));
  return agents;
}

let lastAgentsKey = '';
let lastWriteAt = 0;
const heartbeatMs = 5000;
let intervalTimer = null;
let debounceTimer = null;

async function flush() {
  const agents = await readAgents();
  if (!agents.length) agents.push(fallback);
  // 只在子智能体状态真正变化时立即写盘；无变化时最多每 5 秒刷新一次心跳时间戳，
  // 避免每秒无意义重写与无谓的磁盘/监视开销。
  const agentsKey = JSON.stringify(agents);
  const now = Date.now();
  if (agentsKey === lastAgentsKey && now - lastWriteAt < heartbeatMs) return;
  lastAgentsKey = agentsKey;
  lastWriteAt = now;
  const payload = {
    generatedAt: new Date(now).toISOString(),
    source: 'agent-status-bridge',
    agents,
  };
  const serialized = JSON.stringify(payload, null, 2);
  await mkdir(path.dirname(outputFile), { recursive: true });
  const temporary = `${outputFile}.${process.pid}.tmp`;
  await writeFile(temporary, `${serialized}\n`, 'utf8');
  await rename(temporary, outputFile);
  if (!once) {
    const done = agents.filter((agent) => agent.status === 'done').length;
    process.stdout.write(`[status] ${new Date().toLocaleTimeString()}  ${done}/${agents.length} 完成  →  public/agent-status.json\n`);
  }
}

async function start() {
  await mkdir(statusDir, { recursive: true });
  await flush();
  if (once) return;

  intervalTimer = setInterval(() => {
    flush().catch((error) => console.error('[status] flush failed', error));
  }, intervalMs);

  try {
    const watcher = watch(statusDir, { persistent: true }, () => {
      clearTimeout(debounceTimer);
      debounceTimer = setTimeout(() => {
        flush().catch((error) => console.error('[status] flush failed', error));
      }, 120);
    });
    watcher.on('error', () => {});
  } catch {
    // Polling above remains active when fs.watch is unavailable.
  }

  const shutdown = () => {
    clearInterval(intervalTimer);
    clearTimeout(debounceTimer);
    process.exit(0);
  };
  process.once('SIGINT', shutdown);
  process.once('SIGTERM', shutdown);
}

start().catch((error) => {
  console.error('[status] bridge failed', error);
  process.exitCode = 1;
});
