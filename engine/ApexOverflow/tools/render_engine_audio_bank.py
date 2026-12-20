#!/usr/bin/env python3
"""
SUPERSEDED / DO NOT RUN against the shipped banks (kept for provenance).

This first-generation builder had two defects: its linear `np.interp`
resampling moved pitch in the opposite direction of `target_rpm / source_rpm`,
and its slice centres landed on gear-shift / throttle-lift transients.  The
active generator is `tools/rebuild_engine_banks.py`.

Offline engine-loop bank builder for Apex Overflow.

Uses CC0 Freesound field recordings of real engines as the source material and
renders calibrated, seamless steady-RPM on/off-load loops for the four native
vehicles.  Output is the compact APAB v1 format consumed by EngineLoopBank
(scripts/EngineSampleBank.cs) through GameAudio.cs.

Source recordings (all Creative Commons 0):
  241083  PritzProductions   Ferrari 360 Spider - engine sound
  505321  marcelweiss        S63 AMG V8 Engine Revs
  183654  dezoris            DynoJet Scion FR-S
  379914  Alex_hears_things  4WD Engine & Rev (Toyota Hilux)
  496171  editboy23          Import car revs on Chassis Dyno with Turbo (Supra)
  857147  jtvdb              Ferrari_motor_idle

Usage:
  python tools/render_engine_audio_bank.py
"""
from __future__ import annotations

import gzip
import hashlib
import json
import math
import os
import struct
from pathlib import Path

import numpy as np
from scipy.io import wavfile
from scipy.signal import butter, sosfilt

ROOT = Path(__file__).resolve().parents[1]
COLLAB = ROOT.parents[1] / ".collab" / "audio-src"
SRC_DIRS = [COLLAB / "freesound2", COLLAB / "freesound"]
OUT_DIR = ROOT / "assets" / "audio" / "engines"

SR = 44100
LOOP_SECONDS = 1.5
FADE_SECONDS = 0.12
FRAMES = int(round(LOOP_SECONDS * SR))
FADE = int(round(FADE_SECONDS * SR))
ANCHORS_U = [0.0, 0.24, 0.48, 0.72, 0.94]

_WAV_CACHE: dict[str, tuple[int, np.ndarray]] = {}
_HP_SOS = butter(2, 28.0, btype="highpass", fs=SR, output="sos")
_LP_SOS = butter(2, 1250.0, btype="lowpass", fs=SR, output="sos")


def load_wav(filename: str) -> tuple[int, np.ndarray]:
    if filename in _WAV_CACHE:
        return _WAV_CACHE[filename]
    path = next((d / filename for d in SRC_DIRS if (d / filename).exists()), None)
    if path is None:
        raise FileNotFoundError(f"missing source recording {filename} under {COLLAB}")
    sr, data = wavfile.read(path)
    if data.dtype.kind == "i":
        scale = float(2 ** (8 * data.dtype.itemsize - 1))
        audio = data.astype(np.float64) / scale
    else:
        audio = data.astype(np.float64)
    if audio.ndim == 1:
        audio = np.stack([audio, audio], axis=1)
    elif audio.shape[1] > 2:
        audio = audio[:, :2]
    if sr != SR:
        n_out = int(round(len(audio) * SR / sr))
        pos = np.linspace(0, len(audio) - 1, n_out)
        audio = np.stack(
            [np.interp(pos, np.arange(len(audio)), audio[:, c]) for c in range(2)],
            axis=1,
        )
    audio -= np.mean(audio, axis=0, keepdims=True)
    _WAV_CACHE[filename] = (SR, audio)
    return SR, audio


def apply_tone(stereo: np.ndarray, brightness: float) -> np.ndarray:
    """Gentle broad high-shelf implemented as low + scaled high band."""
    if abs(brightness - 1.0) < 1e-3:
        return stereo
    low = sosfilt(_LP_SOS, stereo, axis=0)
    high = stereo - low
    return low + high * brightness


def _make_single_loop(
    filename: str,
    center_s: float,
    source_rpm: float,
    target_rpm: float,
    brightness: float,
) -> tuple[np.ndarray, np.ndarray, dict]:
    sr, audio = load_wav(filename)
    if sr != SR:
        raise ValueError("source must be resampled to 44.1kHz")
    rate = target_rpm / max(1.0, source_rpm)
    needed_out = FRAMES + FADE
    needed_in = int(math.ceil(needed_out / max(0.05, rate))) + 2048
    start = int(round(center_s * SR - needed_in * 0.5))
    start = max(0, min(len(audio) - needed_in, start))
    if start < 0:
        raise ValueError(f"{filename}: recording too short for {center_s}s slice")
    raw = audio[start : start + needed_in].copy()
    raw = sosfilt(_HP_SOS, raw, axis=0)

    n_out = max(needed_out + 32, int(round(len(raw) * rate)))
    pos = np.linspace(0.0, len(raw) - 1.0, n_out)
    resampled = np.stack(
        [np.interp(pos, np.arange(len(raw)), raw[:, c]) for c in range(2)],
        axis=1,
    )
    skip = min(max(0, (n_out - needed_out) // 2), max(0, n_out - needed_out))
    seg = resampled[skip : skip + needed_out].copy()
    if len(seg) < needed_out:
        pad = np.repeat(seg[-1:], needed_out - len(seg), axis=0)
        seg = np.concatenate([seg, pad], axis=0)

    seg = apply_tone(seg, brightness)

    # Equal-power circular crossfade; last frame flows into first frame.
    loop = seg[:FRAMES].copy()
    t = np.linspace(0.0, 1.0, FADE, endpoint=False)
    head = np.sin(t * math.pi * 0.5)[:, None]
    tail = np.cos(t * math.pi * 0.5)[:, None]
    loop[:FADE] = seg[:FADE] * head + seg[FRAMES : FRAMES + FADE] * tail
    loop -= np.mean(loop, axis=0, keepdims=True)
    loop /= max(1e-9, float(np.sqrt(np.mean(loop * loop))))
    info = {
        "source": filename,
        "center_s": center_s,
        "source_rpm": source_rpm,
        "target_rpm": target_rpm,
        "rate": rate,
    }
    return loop[:, 0], loop[:, 1], info


def make_loop(
    slices: list[tuple],
    target_rpm: float,
    target_rms: float,
    brightness: float,
    label: str,
) -> tuple[np.ndarray, np.ndarray, dict]:
    mix_l = np.zeros(FRAMES, dtype=np.float64)
    mix_r = np.zeros(FRAMES, dtype=np.float64)
    parts = []
    weight_sum = 0.0
    for item in slices:
        if len(item) == 3:
            filename, center_s, source_rpm = item
            weight = 1.0
        else:
            filename, center_s, source_rpm, weight = item
        left, right, info = _make_single_loop(
            filename, float(center_s), float(source_rpm), float(target_rpm), float(brightness)
        )
        mix_l += left * weight
        mix_r += right * weight
        weight_sum += weight
        parts.append({**info, "weight": weight})
    mix_l /= max(1e-9, weight_sum)
    mix_r /= max(1e-9, weight_sum)
    stereo = np.stack([mix_l, mix_r], axis=1)
    stereo -= np.mean(stereo, axis=0, keepdims=True)
    rms_raw = float(np.sqrt(np.mean(stereo * stereo)))
    peak_raw = float(np.max(np.abs(stereo)))
    gain = target_rms / max(1e-9, rms_raw)
    gain = min(gain, 0.90 / max(1e-9, peak_raw))
    stereo *= gain
    rms = float(np.sqrt(np.mean(stereo * stereo)))
    peak = float(np.max(np.abs(stereo)))
    seam = float(np.max(np.abs(stereo[0] - stereo[-1])))
    info = {
        "label": label,
        "target_rpm": target_rpm,
        "rms": rms,
        "peak": peak,
        "seam": seam,
        "parts": parts,
    }
    return stereo[:, 0].astype(np.float32), stereo[:, 1].astype(np.float32), info


def write_bank(path: Path, anchor_u: list[float], anchor_rpm: list[float], loops: list[list[tuple[np.ndarray, np.ndarray]]]):
    frames = len(loops[0][0][0])
    header_bytes = 24 + len(anchor_u) * 8
    pcm_bytes = len(loops) * 2 * frames * 4
    blob = bytearray(header_bytes + pcm_bytes)
    blob[0:4] = b"APAB"
    struct.pack_into("<HHIHHII", blob, 4, 1, 2, SR, len(anchor_u), 0, frames, 0)
    for i, u in enumerate(anchor_u):
        struct.pack_into("<f", blob, 24 + i * 4, u)
    for i, rpm in enumerate(anchor_rpm):
        struct.pack_into("<f", blob, 24 + len(anchor_u) * 4 + i * 4, rpm)
    cursor = header_bytes
    for pair in loops:
        for left, right in pair:
            for i in range(frames):
                li = max(-32768, min(32767, int(round(float(left[i]) * 32767.0))))
                ri = max(-32768, min(32767, int(round(float(right[i]) * 32767.0))))
                struct.pack_into("<hh", blob, cursor, li, ri)
                cursor += 4
    compressed = gzip.compress(bytes(blob), compresslevel=9, mtime=0)
    path.write_bytes(compressed)
    return len(compressed), hashlib.sha256(compressed).hexdigest()


# Each vehicle has five anchors.  For every anchor we provide an on-load slice
# and an off-load slice (same recording at high anchors with a low-passed,
# quieter throttle-off treatment, or an actual idle/coast recording at low
# anchors).
VEHICLES: dict[str, dict] = {
    "apex-gt": {
        "base": "Ferrari 458 / F136 flat-plane V8 character",
        "idle": 1000,
        "redline": 9000,
        "label": "CC0 Ferrari 360 Spider + S63 AMG V8 sample bank (flat-plane V8 calibration)",
        "on": [
            ("241083.wav", 5.78, 950.0),
            ("241083.wav", 7.65, 2550.0),
            ("241083.wav", 8.58, 3450.0),
            ("241083.wav", 5.10, 3650.0),
            ("241083.wav", 16.28, 3550.0),
        ],
        "off": [
            ("857147.wav", 28.0, 1050.0),
            ("241083.wav", 7.70, 2550.0),
            ("241083.wav", 8.84, 3450.0),
            ("241083.wav", 16.62, 3350.0),
            ("241083.wav", 5.55, 3100.0),
        ],
        "off_brightness": 0.48,
    },
    "redwood-r5": {
        "base": "Group B rally turbo character",
        "idle": 1000,
        "redline": 8000,
        "label": "CC0 DynoJet FR-S flat-four dyno pull, rally-turbo calibration",
        "on": [
            ("183654.wav", 6.00, 2900.0),
            ("183654.wav", 12.00, 3700.0),
            ("183654.wav", 16.80, 5200.0),
            ("183654.wav", 20.40, 6250.0),
            ("183654.wav", 23.20, 7300.0),
        ],
        "off": [
            ("183654.wav", 9.30, 3200.0),
            ("183654.wav", 13.20, 4100.0),
            ("183654.wav", 20.40, 6250.0),
            ("183654.wav", 22.30, 6900.0),
            ("183654.wav", 25.10, 5600.0),
        ],
        "off_brightness": 0.46,
    },
    "dune-t4": {
        "base": "3.0L V6 twin-turbo off-road pickup character",
        "idle": 720,
        "redline": 6100,
        "label": "CC0 Hilux 4WD diesel 4x4 sample bank, deep six-cylinder truck calibration",
        "on": [
            ("379914.wav", 25.85, 1320.0, 0.72),
            ("379914.wav", 27.30, 1820.0, 0.68),
            ("379914.wav", 48.60, 2600.0, 0.56),
            ("379914.wav", 53.40, 2720.0, 0.52),
            ("379914.wav", 58.50, 2780.0, 0.46),
        ],
        "on_layers": {
            0: [("183654.wav", 9.00, 3200.0, 0.28)],
            1: [("183654.wav", 12.00, 3700.0, 0.32)],
            2: [("536281.wav", 12.30, 4300.0, 0.44)],
            3: [("536281.wav", 12.75, 4600.0, 0.48)],
            4: [("536281.wav", 11.65, 5100.0, 0.54)],
        },
        "off": [
            ("379914.wav", 31.00, 1320.0, 0.72),
            ("379914.wav", 27.30, 1820.0, 0.68),
            ("379914.wav", 48.60, 2600.0, 0.56),
            ("379914.wav", 53.40, 2720.0, 0.52),
            ("379914.wav", 58.50, 2780.0, 0.46),
        ],
        "off_layers": {
            0: [("183654.wav", 9.30, 3200.0, 0.28)],
            1: [("183654.wav", 13.20, 4100.0, 0.32)],
            2: [("536281.wav", 12.30, 4300.0, 0.44)],
            3: [("536281.wav", 12.75, 4600.0, 0.48)],
            4: [("536281.wav", 11.65, 5100.0, 0.54)],
        },
        "off_brightness": 0.42,
    },
    "neon-rs": {
        "base": "2JZ-GTE inline-six twin-turbo character",
        "idle": 950,
        "redline": 8300,
        "label": "CC0 Toyota Supra chassis-dyno turbo sample bank (inline-six calibration)",
        "on": [
            ("496171.wav", 13.20, 1450.0),
            ("496171.wav", 9.00, 3350.0),
            ("496171.wav", 19.60, 4450.0),
            ("496171.wav", 22.15, 5650.0),
            ("496171.wav", 24.05, 6900.0),
        ],
        "off": [
            ("496171.wav", 32.40, 1350.0),
            ("496171.wav", 9.00, 3350.0),
            ("496171.wav", 19.60, 4450.0),
            ("496171.wav", 24.80, 5200.0),
            ("496171.wav", 25.75, 5600.0),
        ],
        "off_brightness": 0.46,
    },
}


def render_all() -> None:
    OUT_DIR.mkdir(parents=True, exist_ok=True)
    manifest = {
        "format": "APAB",
        "version": 1,
        "sampleRate": SR,
        "channels": 2,
        "loopSeconds": LOOP_SECONDS,
        "anchorsU": ANCHORS_U,
        "source": {
            "repository": "https://freesound.org",
            "license": "CC0-1.0",
            "recordings": [
                {"id": "241083", "author": "PritzProductions", "title": "Ferrari 360 Spider - engine sound", "url": "https://freesound.org/s/241083/"},
                {"id": "505321", "author": "marcelweiss", "title": "S63 AMG V8 Engine Revs", "url": "https://freesound.org/s/505321/"},
                {"id": "183654", "author": "dezoris", "title": "DynoJet Scion FR-S", "url": "https://freesound.org/s/183654/"},
                {"id": "379914", "author": "Alex_hears_things", "title": "4WD Engine & Rev", "url": "https://freesound.org/s/379914/"},
                {"id": "496171", "author": "editboy23", "title": "Import car revs on Chassis Dyno with Turbo", "url": "https://freesound.org/s/496171/"},
                {"id": "857147", "author": "jtvdb", "title": "Ferrari_motor_idle", "url": "https://freesound.org/s/857147/"},
                {"id": "536281", "author": "eklensounds", "title": "Rally Bohemia V2 / Opel Ascona passby", "url": "https://freesound.org/s/536281/"},
            ],
        },
        "vehicles": {},
    }
    for vid, cfg in VEHICLES.items():
        idle, red = float(cfg["idle"]), float(cfg["redline"])
        anchor_rpm = [round(idle + (red - idle) * u) for u in ANCHORS_U]
        loops = []
        infos = []
        print(f"\n=== {vid} ({cfg['base']}) ===")
        for a, u in enumerate(ANCHORS_U):
            target = float(anchor_rpm[a])
            on_slices = [cfg["on"][a]] + cfg.get("on_layers", {}).get(a, [])
            off_slices = [cfg["off"][a]] + cfg.get("off_layers", {}).get(a, [])
            on_rms = 0.145 + 0.075 * u
            off_rms = 0.078 + 0.042 * u
            lon, ron, ion = make_loop(on_slices, target, on_rms, 1.0, "on")
            loff, roff, ioff = make_loop(
                off_slices, target, off_rms, float(cfg["off_brightness"]), "off"
            )
            loops.append([(lon, ron), (loff, roff)])
            infos.append({"on": ion, "off": ioff})
            print(
                f"a{a} {target:5.0f}rpm  ON parts={len(ion['parts'])}->{ion['rms']:.3f}rms "
                f"{ion['peak']:.3f}pk  OFF parts={len(ioff['parts'])}->{ioff['rms']:.3f}rms"
            )
        file = OUT_DIR / f"{vid}.gab.gz"
        size, sha = write_bank(file, ANCHORS_U, anchor_rpm, loops)
        manifest["vehicles"][vid] = {
            "file": file.name,
            "base": cfg["base"],
            "label": cfg["label"],
            "idleRpm": int(idle),
            "redlineRpm": int(red),
            "anchorRpm": anchor_rpm,
            "frames": FRAMES,
            "compressedBytes": size,
            "sha256": sha,
            "slices": infos,
        }
        print(f"wrote {file} {size / 1048576:.2f} MiB")
    (OUT_DIR / "manifest.json").write_text(json.dumps(manifest, indent=2), encoding="utf-8")
    print("\nManifest written.")


if __name__ == "__main__":
    render_all()
