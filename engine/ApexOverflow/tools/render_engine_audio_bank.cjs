/*
 * Offline engine-loop bank builder for Apex Overflow.
 *
 * Uses rawcommit-dev/engine-sound-synth (MIT, Copyright (c) 2026 RawCommit)
 * to render calibrated steady-RPM on/off-load loops for the four native cars.
 * The generated .gab.gz files are consumed by SampleEngineBank in GameAudio.cs.
 *
 * Usage:
 *   node tools/render_engine_audio_bank.cjs
 * Set ENGINE_SOUND_SYNTH_DIR to override the local checkout of engine-sound-synth.
 */
const fs = require('fs');
const path = require('path');
const zlib = require('zlib');
const crypto = require('crypto');

const SYNTH_ROOT = process.env.ENGINE_SOUND_SYNTH_DIR
  || path.resolve(__dirname, '../../../.collab/refs/engine-sound-synth');
const OUT_DIR = path.resolve(__dirname, '../assets/audio/engines');
const { EngineDSP, STEMS } = require(path.join(SYNTH_ROOT, 'js/engine-worklet.js'));
const { presetParams } = require(path.join(SYNTH_ROOT, 'js/presets.js'));

const SR = 44100;
const BLOCK = 128;
const LOOP_SECONDS = 1.5;
const WARM_SECONDS = 1.2;
const FADE_SECONDS = 0.12;
const ANCHORS_U = [0, 0.12, 0.24, 0.36, 0.48, 0.60, 0.72, 0.83, 0.94];

const VEHICLES = {
  'apex-gt': {
    base: 'ferrari-458',
    label: 'Ferrari 458 F136 flat-plane V8 calibration',
    overrides: {},
    idle: 1000,
    redline: 9000,
  },
  'redwood-r5': {
    base: 'audi-sport-quattro-s1',
    label: 'Audi Sport quattro S1 I5 turbo / anti-lag calibration',
    overrides: {},
    idle: 1000,
    redline: 8000,
  },
  'dune-t4': {
    base: 'porsche-911-gt3',
    label: 'Six-cylinder even-fire twin-turbo calibration (B6 timing, lower redline)',
    overrides: {
      'engine.layout': 'B6',
      'engine.cylinders': 6,
      'engine.firingOrder': '1-6-2-4-3-5',
      'engine.bankA': '1,2,3',
      'engine.intervals': '',
      'engine.idle': 720,
      'engine.redline': 6100,
      'engine.limiter': 6300,
      'engine.bore': 85.4,
      'engine.stroke': 86,
      'engine.rod': 145,
      'engine.cr': 10.5,
      'engine.basePitch': 60,
      'engine.harmonics': 0.42,
      'engine.body': 0.34,
      'engine.click': 0.42,
      'engine.clickTone': 2600,
      'engine.cycleVar': 0.32,
      'engine.idleWobble': 10,
      'engine.idleRough': 1.4,
      'exhaust.length': 2.0,
      'exhaust.diameter': 84,
      'turbo.enabled': true,
      'turbo.level': 0.82,
      'turbo.spoolRPM': 2300,
      'turbo.twin': true,
      'turbo.whistleMin': 1500,
      'turbo.whistleMax': 5200,
      'mix.engine': -2,
      'mix.exhaust': 1.5,
      'mix.turbo': -3.5,
      'mix.intake': -3,
      'pops.crackle': 0.25,
      'pops.backfire': 0.30,
      'pops.onShift': 0.30,
      'pops.antilag': false,
    },
    idle: 720,
    redline: 6100,
  },
  'neon-rs': {
    base: 'nissan-skyline-r34',
    label: 'RB26DETT inline-six twin-turbo calibration (2JZ character class)',
    overrides: {},
    idle: 950,
    redline: 8300,
  },
};

function buildParams(cfg) {
  const params = presetParams(cfg.base);
  for (const [key, value] of Object.entries(cfg.overrides)) params[key] = value;
  return params;
}

function renderLoop(params, { rpm, throttle, seed, gear }) {
  const dsp = new EngineDSP(SR, { params, rpm, throttle, gear, seed });
  const frames = Math.round(LOOP_SECONDS * SR);
  const fade = Math.round(FADE_SECONDS * SR);
  const warmBlocks = Math.ceil(WARM_SECONDS * SR / BLOCK);
  const blocks = Math.ceil((frames + fade) / BLOCK);
  const out = STEMS.map(() => [new Float32Array(BLOCK), new Float32Array(BLOCK)]);
  const gains = STEMS.map(s => Math.pow(10, (+params['mix.' + s] || 0) / 20));
  const rawL = new Float32Array(blocks * BLOCK);
  const rawR = new Float32Array(blocks * BLOCK);
  const rpmBuf = [rpm];
  const thrBuf = [throttle];

  for (let b = 0; b < warmBlocks + blocks; b++) {
    dsp.render(out, BLOCK, rpmBuf, thrBuf);
    if (b < warmBlocks) continue;
    const offset = (b - warmBlocks) * BLOCK;
    for (let s = 0; s < STEMS.length; s++) {
      const gain = gains[s], left = out[s][0], right = out[s][1];
      for (let i = 0; i < BLOCK; i++) {
        rawL[offset + i] += left[i] * gain;
        rawR[offset + i] += right[i] * gain;
      }
    }
  }

  const left = new Float32Array(frames);
  const right = new Float32Array(frames);
  for (let i = 0; i < frames; i++) {
    left[i] = rawL[i];
    right[i] = rawR[i];
  }
  // Equal-power circular crossfade: end connects to raw[frames], which is
  // blended into raw[0..fade), so the loop boundary stays continuous.
  for (let i = 0; i < fade; i++) {
    const t = i / fade;
    const tail = Math.cos(t * Math.PI * 0.5);
    const head = Math.sin(t * Math.PI * 0.5);
    left[i] = rawL[i] * head + rawL[frames + i] * tail;
    right[i] = rawR[i] * head + rawR[frames + i] * tail;
  }

  let sum = 0;
  for (let i = 0; i < frames; i++) sum += left[i] * left[i] + right[i] * right[i];
  const rawRms = Math.sqrt(sum / (2 * frames));
  return { left, right, rawRms, frames };
}

function normalizeLoop(loop, targetRms) {
  let peak = 0;
  for (let i = 0; i < loop.frames; i++) {
    peak = Math.max(peak, Math.abs(loop.left[i]), Math.abs(loop.right[i]));
  }
  let gain = targetRms / Math.max(1e-6, loop.rawRms);
  if (peak * gain > 0.92) gain = 0.92 / Math.max(1e-6, peak);
  const L = new Float32Array(loop.frames);
  const R = new Float32Array(loop.frames);
  let rmsSum = 0, newPeak = 0;
  for (let i = 0; i < loop.frames; i++) {
    L[i] = loop.left[i] * gain;
    R[i] = loop.right[i] * gain;
    rmsSum += L[i] * L[i] + R[i] * R[i];
    newPeak = Math.max(newPeak, Math.abs(L[i]), Math.abs(R[i]));
  }
  const seam = Math.max(Math.abs(L[0] - L[L.length - 1]), Math.abs(R[0] - R[R.length - 1]));
  return {
    L,
    R,
    gain,
    rms: Math.sqrt(rmsSum / (2 * loop.frames)),
    peak: newPeak,
    seam,
  };
}

function writeBank(file, anchorsU, anchorRpm, loops) {
  const frames = loops[0][0].L.length;
  const headerBytes = 24 + anchorsU.length * 8;
  const pcmBytes = loops.length * 2 * frames * 4;
  const binary = Buffer.alloc(headerBytes + pcmBytes);
  binary.write('APAB', 0, 'ascii');
  binary.writeUInt16LE(1, 4);
  binary.writeUInt16LE(2, 6);
  binary.writeUInt32LE(SR, 8);
  binary.writeUInt16LE(anchorsU.length, 12);
  binary.writeUInt16LE(0, 14);
  binary.writeUInt32LE(frames, 16);
  binary.writeUInt32LE(0, 20);
  let cursor = headerBytes;
  for (let a = 0; a < anchorsU.length; a++) binary.writeFloatLE(anchorsU[a], 24 + a * 4);
  for (let a = 0; a < anchorsU.length; a++) binary.writeFloatLE(anchorRpm[a], 24 + anchorsU.length * 4 + a * 4);
  for (let a = 0; a < loops.length; a++) {
    for (let state = 0; state < 2; state++) {
      const loop = loops[a][state];
      for (let i = 0; i < frames; i++) {
        binary.writeInt16LE(Math.max(-32768, Math.min(32767, Math.round(loop.L[i] * 32767))), cursor);
        binary.writeInt16LE(Math.max(-32768, Math.min(32767, Math.round(loop.R[i] * 32767))), cursor + 2);
        cursor += 4;
      }
    }
  }
  const compressed = zlib.gzipSync(binary, { level: 9 });
  fs.writeFileSync(file, compressed);
  return {
    compressedBytes: compressed.length,
    sha256: crypto.createHash('sha256').update(compressed).digest('hex'),
  };
}

function main() {
  if (!fs.existsSync(path.join(SYNTH_ROOT, 'js/engine-worklet.js'))) {
    throw new Error('engine-sound-synth checkout not found at ' + SYNTH_ROOT);
  }
  fs.mkdirSync(OUT_DIR, { recursive: true });
  const manifest = {
    format: 'APAB',
    version: 1,
    sampleRate: SR,
    channels: 2,
    loopSeconds: LOOP_SECONDS,
    anchorsU: ANCHORS_U,
    source: {
      repository: 'https://github.com/rawcommit-dev/engine-sound-synth',
      license: 'MIT',
      copyright: 'Copyright (c) 2026 RawCommit',
    },
    vehicles: {},
  };

  for (const [vehicleId, cfg] of Object.entries(VEHICLES)) {
    const params = buildParams(cfg);
    const anchorRpm = ANCHORS_U.map(u => Math.round(cfg.idle + (cfg.redline - cfg.idle) * u));
    const loops = [];
    console.log(`\n=== ${vehicleId} (${cfg.base}) ===`);
    for (let a = 0; a < ANCHORS_U.length; a++) {
      const u = ANCHORS_U[a];
      const rpm = anchorRpm[a];
      const pair = [];
      for (let state = 0; state < 2; state++) {
        const isOn = state === 0;
        const throttle = isOn ? 0.95 : 0.06;
        const seed = 4200 + a * 37 + state * 101 + vehicleId.length * 13;
        const rendered = renderLoop(params, { rpm, throttle, seed, gear: isOn ? 2 : 0 });
        const targetRms = isOn ? 0.105 + 0.028 * u : 0.052 + 0.020 * u;
        const normalized = normalizeLoop(rendered, targetRms);
        pair.push(normalized);
        console.log(
          `${vehicleId} a${a} ${isOn ? 'on ' : 'off'} rpm=${rpm} ` +
          `rawRms=${(20 * Math.log10(rendered.rawRms + 1e-12)).toFixed(1)}dB ` +
          `gain=${normalized.gain.toFixed(2)} ` +
          `rms=${(20 * Math.log10(normalized.rms + 1e-12)).toFixed(1)}dB ` +
          `peak=${(20 * Math.log10(normalized.peak + 1e-12)).toFixed(1)}dB ` +
          `seam=${normalized.seam.toFixed(4)}`
        );
      }
      loops.push(pair);
    }
    const file = path.join(OUT_DIR, `${vehicleId}.gab.gz`);
    const meta = writeBank(file, ANCHORS_U, anchorRpm, loops);
    manifest.vehicles[vehicleId] = {
      file: `${vehicleId}.gab.gz`,
      basePreset: cfg.base,
      label: cfg.label,
      idleRpm: cfg.idle,
      redlineRpm: cfg.redline,
      anchorRpm,
      frames: loops[0][0].L.length,
      ...meta,
    };
    console.log(`wrote ${file} ${(meta.compressedBytes / 1048576).toFixed(2)} MiB`);
  }
  fs.writeFileSync(path.join(OUT_DIR, 'manifest.json'), JSON.stringify(manifest, null, 2));
  console.log('\nManifest written.');
}

main();
