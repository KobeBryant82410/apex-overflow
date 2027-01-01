from __future__ import annotations

import gzip
import hashlib
import json
import math
import os
import struct
from pathlib import Path

import numpy as np
import soundfile as sf
from scipy import ndimage, signal

ROOT = Path(__file__).resolve().parents[1]
SRC_DIR = Path(os.environ.get("APEX_AUDIO_SRC_DIR", ROOT.parent / "art_sources" / "audio_sources"))
OUT_DIR = ROOT / "assets" / "audio" / "engines"
SR = 44100


def load_source(source_id: str) -> np.ndarray:
    path = SRC_DIR / f"{source_id}.mp3"
    audio, sr = sf.read(path, always_2d=True, dtype="float64")
    if audio.shape[1] == 1:
        audio = np.repeat(audio, 2, axis=1)
    elif audio.shape[1] > 2:
        audio = audio[:, :2]
    if sr != SR:
        g = math.gcd(SR, sr)
        audio = signal.resample_poly(audio, SR // g, sr // g, axis=0, window=("kaiser", 8.0))
    audio = audio - np.mean(audio, axis=0, keepdims=True)
    return np.ascontiguousarray(audio, dtype=np.float64)


def estimate_f0_window(seg: np.ndarray, sr: int, expected: float, spread: float = 0.35) -> float:
    seg = seg - np.mean(seg)
    lo_hz = expected * (1.0 - spread)
    hi_hz = expected * (1.0 + spread)
    sos = signal.butter(4, [max(30.0, lo_hz * 0.55), min(2400.0, sr * 0.45)],
                        btype="bandpass", fs=sr, output="sos")
    y = signal.sosfiltfilt(sos, seg)
    y *= np.hanning(len(y))
    n = 1 << (2 * len(y) - 1).bit_length()
    spec = np.fft.rfft(y, n=n)
    acf = np.fft.irfft(spec * np.conj(spec), n=n)[: len(y)]
    if acf[0] <= 1e-15:
        return expected
    acf /= acf[0]
    bias = 1.0 - np.arange(len(acf)) / float(len(acf))
    acf /= np.maximum(0.08, bias)
    min_lag = max(1, int(sr / hi_hz))
    max_lag = min(len(acf) - 2, int(sr / lo_hz))
    region = acf[min_lag:max_lag + 1]
    peaks, _ = signal.find_peaks(region, distance=max(2, int(sr / (hi_hz * 4))))
    if len(peaks) == 0:
        return float(sr / (min_lag + np.argmax(region)))
    # Prefer the strongest periodicity near the expected engine order.
    best_lag = min_lag + int(peaks[0])
    best_score = -1e9
    for p in peaks:
        lag = min_lag + int(p)
        freq = sr / lag
        closeness = 1.0 - abs(math.log(freq / expected)) / max(1e-6, abs(math.log(hi_hz / expected)))
        score = float(region[p]) + 0.035 * closeness
        if score > best_score:
            best_score = score
            best_lag = lag
    return float(sr / best_lag)


def hermite_sample(audio: np.ndarray, pos: np.ndarray) -> np.ndarray:
    out = np.empty((len(pos), audio.shape[1]), dtype=np.float64)
    for ch in range(audio.shape[1]):
        out[:, ch] = ndimage.map_coordinates(audio[:, ch], [pos], order=3, mode="nearest")
    return out


def flatten_pitch(audio: np.ndarray, t0: float, t1: float, expected_f0: float):
    start = int(round(t0 * SR))
    end = int(round(t1 * SR))
    clip = audio[start:end].copy()
    mono = clip.mean(axis=1)
    win = int(0.52 * SR)
    hop = int(0.06 * SR)
    centers = []
    freqs = []
    for pos in range(0, max(1, len(mono) - win + 1), hop):
        seg = mono[pos:pos + win]
        centers.append((pos + len(seg) * 0.5) / SR)
        freqs.append(estimate_f0_window(seg, SR, expected_f0))
    centers = np.asarray(centers)
    freqs = np.asarray(freqs)
    good = freqs > 0.5 * expected_f0
    if np.count_nonzero(good) < 3:
        raise RuntimeError("unable to track steady engine pitch")
    med = np.median(freqs[good])
    filtered = ndimage.median_filter(np.where(good, freqs, med), size=5, mode="nearest")
    times = np.arange(len(mono)) / SR
    f_track = np.interp(times, centers, filtered)
    f_track = ndimage.gaussian_filter1d(f_track, sigma=SR * 0.11, mode="nearest")
    f_ref = float(np.median(f_track[int(0.1 * SR): int(len(f_track) - 0.1 * SR)]))
    # Time-warp so that the local fundamental stays locked to f_ref.
    ratio = np.clip(f_track / f_ref, 0.72, 1.35)
    u = np.cumsum(ratio) / SR
    u_duration = float(u[-1])
    out_len = int(u_duration * SR)
    u_out = np.arange(out_len) / SR
    src_pos = np.interp(u_out, u, times) * SR
    flat = hermite_sample(clip, src_pos)
    flat -= np.mean(flat, axis=0, keepdims=True)
    mono_flat = flat.mean(axis=1)
    energy = ndimage.gaussian_filter1d(mono_flat * mono_flat, SR * 0.14, mode="nearest")
    guard = min(len(energy) // 4, int(0.30 * SR))
    core = energy[guard:max(guard + 1, len(energy) - guard)]
    target_energy = float(np.median(core))
    if target_energy > 1e-12:
        level_gain = np.sqrt(target_energy / np.maximum(energy, target_energy * 0.055))
        level_gain = np.clip(level_gain, 0.45, 2.35)
        flat *= level_gain[:, None]
        flat -= np.mean(flat, axis=0, keepdims=True)
    return flat, f_ref, float(np.min(f_track)), float(np.max(f_track))


def best_cyclic_length(base: np.ndarray, nominal_len: int, period: float) -> int:
    radius = max(8, int(round(period * 0.52)))
    win = max(256, int(round(min(period * 3.0, SR * 0.060))))
    lo = max(int(period * 4), nominal_len - radius)
    hi = min(len(base) - win - 1, nominal_len + radius)
    first_cycle = int(math.ceil(lo / period))
    last_cycle = int(math.floor(hi / period))
    head = base[:win]
    head_centered = head - np.mean(head, axis=0, keepdims=True)
    head_norm = math.sqrt(float(np.sum(head_centered * head_centered))) + 1e-12
    head_slope = np.diff(head, axis=0)
    head_slope_norm = math.sqrt(float(np.sum(head_slope * head_slope))) + 1e-12
    candidates = [int(round(cycles * period)) for cycles in range(first_cycle, last_cycle + 1)]
    if not candidates:
        candidates = [int(round(max(4, round(nominal_len / period)) * period))]
    best_len = min(candidates, key=lambda length: abs(length - nominal_len))
    best_score = -1e9
    for length in candidates:
        tail = base[length:length + win]
        if len(tail) < win:
            continue
        tail_centered = tail - np.mean(tail, axis=0, keepdims=True)
        tail_norm = math.sqrt(float(np.sum(tail_centered * tail_centered))) + 1e-12
        corr = float(np.sum(head_centered * tail_centered)) / (head_norm * tail_norm)
        rms_head = math.sqrt(float(np.mean(head * head))) + 1e-9
        rms_tail = math.sqrt(float(np.mean(tail * tail))) + 1e-9
        level_penalty = abs(rms_head - rms_tail) / max(rms_head, rms_tail)
        tail_slope = np.diff(tail, axis=0)
        slope_corr = float(np.sum(head_slope * tail_slope)) / (
            head_slope_norm * (math.sqrt(float(np.sum(tail_slope * tail_slope))) + 1e-12)
        )
        score = corr * 0.78 + slope_corr * 0.22 - 0.25 * level_penalty
        if score > best_score:
            best_score = score
            best_len = length
    return best_len


def spectral_metrics(x: np.ndarray) -> dict:
    mono = x.mean(axis=1)
    f, w = signal.welch(mono, fs=SR, nperseg=8192, noverlap=4096)
    w = w + 1e-20
    total = np.sum(w)
    cum = np.cumsum(w) / total
    return {
        "rms": float(np.sqrt(np.mean(mono * mono))),
        "peak": float(np.max(np.abs(x))),
        "centroid": float(np.sum(f * w) / total),
        "roll95": float(f[np.searchsorted(cum, 0.95)]),
        "hf6": float(np.sum(w[f >= 6000]) / total),
        "air12": float(np.sum(w[f >= 12000]) / total),
        "dc": float(np.max(np.abs(np.mean(x, axis=0)))),
    }


def apply_anchor_tone(x: np.ndarray, cutoff_hz: float, high_gain: float = 1.0) -> np.ndarray:
    sos = signal.butter(2, cutoff_hz, btype="lowpass", fs=SR, output="sos")
    y = signal.sosfiltfilt(sos, x, axis=0)
    if abs(high_gain - 1.0) > 1e-4:
        low = signal.sosfiltfilt(signal.butter(2, 220.0, btype="lowpass", fs=SR, output="sos"),
                                  y, axis=0)
        y = low + (y - low) * high_gain
    y -= np.mean(y, axis=0, keepdims=True)
    return y


def add_exhaust_harmonics(x: np.ndarray, drive: float, mix: float) -> np.ndarray:
    """Legacy helper retained for old configs; new banks keep drive/mix at zero."""
    rms = float(np.sqrt(np.mean(x * x)))
    if rms < 1e-9 or drive <= 0.0 or mix <= 0.0:
        return x
    normalized = x / rms
    shaped = np.tanh(normalized * drive)
    hp = signal.sosfiltfilt(
        signal.butter(2, 175.0, btype="highpass", fs=SR, output="sos"), shaped, axis=0
    )
    out = normalized + hp * mix
    out -= np.mean(out, axis=0, keepdims=True)
    return out


def normalize_loop(x: np.ndarray, target_rms: float, peak_limit: float = 0.90) -> np.ndarray:
    y = x - np.mean(x, axis=0, keepdims=True)
    rms = float(np.sqrt(np.mean(y * y)))
    gain = target_rms / max(1e-9, rms)
    peak = float(np.max(np.abs(y)))
    if peak * gain > peak_limit:
        gain = peak_limit / max(1e-9, peak)
    return y * gain


def rotate_to_fundamental_peak(stereo: np.ndarray, fundamental_hz: float) -> tuple[np.ndarray, int]:
    """Rotate a seamless loop so every RPM anchor starts at the same firing phase."""
    mono = stereo.mean(axis=1)
    n = np.arange(len(mono), dtype=np.float64)
    coeff = np.sum(mono * np.exp(-2j * np.pi * fundamental_hz * n / SR))
    if abs(coeff) < 1e-9:
        return stereo, 0
    phase = float(np.angle(coeff))
    samples_per_cycle = SR / fundamental_hz
    shift = int(round((-phase / (2.0 * np.pi)) * samples_per_cycle)) % len(stereo)
    return np.roll(stereo, -shift, axis=0), shift


VEHICLES = {
    "apex-gt": {
        "base": "Ferrari 458 / F136 flat-plane V8 character",
        "label": "CC0 Ferrari 360 Spider steady-state sample bank (flat-plane V8 calibration)",
        "idle": 1000,
        "redline": 9000,
        "source": "241083",
        "span": (11.55, 13.92),
        "expected_f0": 108.0,
        "anchor_spans": [(11.55, 13.92), (14.50, 17.00), (14.50, 17.00), (14.50, 17.00), (14.50, 17.00)],
        "anchor_expected_f0": [108.0, 150.0, 150.0, 150.0, 150.0],
        "rpm_per_hz": 15.0,
        "anchors": [1000, 2920, 4840, 6760, 8520],
        "frames": int(round(0.40 * SR)),
        "fade": int(round(0.025 * SR)),
        "cutoffs": [6000, 4800, 4200, 4200, 4200],
        "excite": [(0.0, 0.0)] * 5,
    },
    "redwood-r5": {
        "base": "Group B rally turbo / flat-four dyno reference character",
        "label": "CC0 DynoJet FR-S dyno sweep, clean rally-turbo calibration",
        "idle": 1000,
        "redline": 8000,
        "source": "183654",
        "span": (18.5, 24.0),
        "expected_f0": 210.0,
        "anchor_spans": [(6.0, 10.5), (6.0, 10.5), (14.5, 17.5), (18.5, 21.5), (22.0, 24.5)],
        "anchor_expected_f0": [85.0, 85.0, 140.0, 205.0, 240.0],
        "rpm_per_hz": 30.0,
        "anchors": [1000, 2680, 4360, 6040, 7580],
        "frames": int(round(0.90 * SR)),
        "fade": int(round(0.080 * SR)),
        "cutoffs": [6500, 7000, 7500, 8000, 8000],
        "excite": [(0.0, 0.0)] * 5,
    },
    "dune-t4": {
        "base": "3.0L V6 twin-turbo off-road pickup character",
        "label": "CC0 loaded 4WD diesel sample bank, clean unsaturated exhaust",
        "idle": 720,
        "redline": 6100,
        "source": "379914",
        "span": (26.0, 32.0),
        "expected_f0": 100.0,
        "rpm_per_hz": 30.0,
        "anchors": [720, 2011, 3302, 4594, 5777],
        "frames": int(round(0.72 * SR)),
        "fade": int(round(0.065 * SR)),
        "cutoffs": [6000, 7000, 7500, 8000, 8000],
        "excite": [(0.0, 0.0)] * 5,
    },
    "neon-rs": {
        "base": "2JZ-GTE inline-six twin-turbo character",
        "label": "CC0 Supra chassis-dyno steady-plateau sample bank (inline-six calibration)",
        "idle": 950,
        "redline": 8300,
        "source": "496171",
        "span": (12.0, 17.6),
        "expected_f0": 170.7,
        "rpm_per_hz": 20.0,
        "anchors": [950, 2714, 4478, 6242, 7859],
        "frames": int(round(0.72 * SR)),
        "fade": int(round(0.065 * SR)),
        "cutoffs": [9000, 10000, 11000, 12000, 12000],
        "excite": [(0.0, 0.0)] * 5,
    },
}


def write_bank(path: Path, anchor_u: np.ndarray, anchor_rpm: np.ndarray,
               loops: list[list[tuple[np.ndarray, np.ndarray]]]) -> tuple[int, str]:
    frames = len(loops[0][0][0])
    header = 24 + len(anchor_u) * 8
    blob = bytearray(header + len(loops) * 2 * frames * 4)
    blob[0:4] = b"APAB"
    struct.pack_into("<HHIHHII", blob, 4, 1, 2, SR, len(anchor_u), 0, frames, 0)
    for i, u in enumerate(anchor_u):
        struct.pack_into("<f", blob, 24 + i * 4, float(u))
    for i, rpm in enumerate(anchor_rpm):
        struct.pack_into("<f", blob, 24 + len(anchor_u) * 4 + i * 4, float(rpm))
    off = header
    for pair in loops:
        for left, right in pair:
            stereo = np.stack([left, right], axis=1)
            pcm = np.clip(np.rint(stereo * 32767.0), -32768, 32767).astype("<i2")
            blob[off:off + pcm.nbytes] = pcm.tobytes()
            off += pcm.nbytes
    compressed = gzip.compress(bytes(blob), compresslevel=9, mtime=0)
    path.write_bytes(compressed)
    return len(compressed), hashlib.sha256(compressed).hexdigest()


def wrap_discontinuity_ratio(stereo: np.ndarray) -> float:
    mono = stereo.mean(axis=1)
    second = np.abs(np.diff(mono, n=2))
    wrap = abs(float(mono[1] - 2.0 * mono[0] + mono[-1]))
    denom = float(np.percentile(second, 99.9))
    return wrap / max(1e-12, denom)


def main():
    OUT_DIR.mkdir(parents=True, exist_ok=True)
    manifest_path = OUT_DIR / "manifest.json"
    manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
    source_cache = {}
    flatten_cache = {}
    generated = {}
    anchor_u = np.array([0.0, 0.24, 0.48, 0.72, 0.94])
    for vid, cfg in VEHICLES.items():
        sid = cfg["source"]
        if sid not in source_cache:
            source_cache[sid] = load_source(sid)
        audio = source_cache[sid]
        print(f"\n=== {vid} source={sid} span={cfg['span']} ===")
        frames = int(cfg["frames"])
        fade = int(cfg["fade"])
        k = float(cfg["rpm_per_hz"])
        margin = int(0.075 * SR)
        loops = []
        actual_rpms = []
        report = []
        anchor_spans = cfg.get("anchor_spans") or [cfg["span"]] * len(cfg["anchors"])
        anchor_expected = cfg.get("anchor_expected_f0") or [cfg["expected_f0"]] * len(cfg["anchors"])
        for idx, (target_rpm, cutoff, (drive, mix)) in enumerate(
            zip(cfg["anchors"], cfg["cutoffs"], cfg["excite"])
        ):
            span = anchor_spans[idx]
            expected_f0 = float(anchor_expected[idx])
            cache_key = (sid, round(span[0], 3), round(span[1], 3), round(expected_f0, 2))
            if cache_key not in flatten_cache:
                flatten_cache[cache_key] = flatten_pitch(audio, span[0], span[1], expected_f0)
            flat, f_ref, f_lo, f_hi = flatten_cache[cache_key]
            period = SR / f_ref
            print(
                f"  span={span} pitch {f_lo:.1f}..{f_hi:.1f}Hz -> locked {f_ref:.2f}Hz; "
                f"stable {len(flat) / SR:.2f}s"
            )
            target_hz = target_rpm / k
            speed = target_hz / f_ref
            nominal_len = int(round(frames * speed))
            base = flat[margin:max(margin + 64, len(flat) - margin)]
            if nominal_len + int(period * 0.42) > len(base):
                if nominal_len > len(base) - 256:
                    raise RuntimeError(
                        f"{vid} anchor {target_rpm}: needs {nominal_len / SR:.2f}s, "
                        f"only {len(flat) / SR:.2f}s stable"
                    )
                eff_nominal = min(nominal_len, len(base) - 256)
            else:
                eff_nominal = nominal_len
            max_augmented = len(base) - 64
            max_cyclic = int(max_augmented * frames / float(frames + fade))
            eff_nominal = min(eff_nominal, max_cyclic)
            source_len = best_cyclic_length(base, eff_nominal, period)
            extended_len = min(max_augmented, int(round(source_len * (frames + fade) / float(frames))))
            segment = base[:extended_len]
            extended = signal.resample(segment, frames + fade, axis=0)
            extended = apply_anchor_tone(extended, float(cutoff))
            extended = add_exhaust_harmonics(extended, float(drive), float(mix))
            on_ext = apply_anchor_tone(extended, float(cutoff))
            u = anchor_u[idx]
            off_lp = min(float(cutoff), 1350.0 + 550.0 * u)
            off_ext = apply_anchor_tone(on_ext, off_lp, high_gain=0.72)
            # Start at the continuation after `frames`, then crossfade back into
            # the head over `fade` samples. The previous order put the seam at
            # the discontinuity instead of the periodic continuation.
            t = np.linspace(0.0, 1.0, fade, endpoint=False)[:, None]
            head_gain = np.sin(t * math.pi * 0.5)
            tail_gain = np.cos(t * math.pi * 0.5)
            resampled = on_ext[:frames].copy()
            resampled[:fade] = on_ext[:fade] * head_gain + on_ext[frames:frames + fade] * tail_gain
            off_resampled = off_ext[:frames].copy()
            off_resampled[:fade] = (
                off_ext[:fade] * head_gain + off_ext[frames:frames + fade] * tail_gain
            )
            actual_rpm = f_ref * (extended_len / float(frames + fade)) * k
            fundamental_hz = actual_rpm / k
            resampled, phase_shift = rotate_to_fundamental_peak(resampled, fundamental_hz)
            off_resampled = np.roll(off_resampled, -phase_shift, axis=0)
            on = normalize_loop(resampled, 0.132 + 0.022 * u)
            off = normalize_loop(off_resampled, 0.058 + 0.022 * u)
            loops.append([(on[:, 0], on[:, 1]), (off[:, 0], off[:, 1])])
            actual_rpms.append(actual_rpm)
            m_on = spectral_metrics(on)
            m_off = spectral_metrics(off)
            seam_on = float(np.max(np.abs(on[0] - on[-1])))
            seam_off = float(np.max(np.abs(off[0] - off[-1])))
            report.append({
                "target_rpm": target_rpm,
                "actual_rpm": actual_rpm,
                "speed": source_len / frames,
                "source_seconds": source_len / SR,
                "source_span_seconds": list(span),
                "fundamental_hz": fundamental_hz,
                "phase_shift_samples": phase_shift,
                "cutoff": cutoff,
                "on": {**m_on, "seam": seam_on, "wrap_discontinuity": wrap_discontinuity_ratio(on)},
                "off": {**m_off, "seam": seam_off, "wrap_discontinuity": wrap_discontinuity_ratio(off)},
            })
            print(
                f"a{idx} {target_rpm:5d} -> {actual_rpm:7.1f}rpm speed={source_len / frames:.3f} "
                f"pitch={speed:.2f}x src={source_len / SR:.3f}s cut={cutoff:.0f} "
                f"on(rms={m_on['rms']:.3f} pk={m_on['peak']:.3f} cen={m_on['centroid']:.0f} "
                f"r95={m_on['roll95']:.0f} hf6={100 * m_on['hf6']:.1f}% seam={seam_on:.3f}) "
                f"off(seam={seam_off:.3f})"
            )
        out_path = OUT_DIR / f"{vid}.gab.gz"
        size, sha = write_bank(out_path, anchor_u, np.array(actual_rpms), loops)
        generated[vid] = {
            "file": out_path.name,
            "base": cfg["base"],
            "label": cfg["label"],
            "idleRpm": int(cfg["idle"]),
            "redlineRpm": int(cfg["redline"]),
            "anchorRpm": [round(float(v), 2) for v in actual_rpms],
            "requestedAnchorRpm": [int(v) for v in cfg["anchors"]],
            "frames": frames,
            "loopSeconds": round(frames / SR, 5),
            "phaseLockedAnchors": True,
            "sourceRecording": sid,
            "lockedFundamentalHz": round(f_ref, 3),
            "compressedBytes": size,
            "sha256": sha,
            "slices": report,
        }
        print(f"wrote {out_path.name}: {size} bytes sha={sha[:12]}")

    vehicles = manifest.get("vehicles", {})
    for vid, entry in generated.items():
        vehicles[vid] = entry
    manifest["vehicles"] = vehicles
    manifest["format"] = "APAB"
    manifest["version"] = 1
    manifest["sampleRate"] = SR
    manifest["channels"] = 2
    manifest["anchorsU"] = anchor_u.tolist()
    manifest["frames"] = {vid: int(v["frames"]) for vid, v in vehicles.items()}
    manifest["loopSeconds"] = {
        vid: round(int(v["frames"]) / SR, 5) for vid, v in vehicles.items()
    }
    manifest["processing"] = {
        "generator": "tools/rebuild_engine_banks.py",
        "pitchTracking": "median + Gaussian smoothed harmonic autocorrelation",
        "timeWarp": "cubic-interpolated pitch lock to a constant firing order",
        "resampling": "anti-aliased Fourier resampling at 44.1kHz",
        "loopSeam": "phase-aligned cyclic length + equal-power continuation-to-head crossfade",
        "offLoad": "phase-coherent low-pass closed-throttle response",
        "resamplerDirection": "targetRpm > baseRpm raises pitch (fixed inverted legacy mapping)",
        "nonlinearExcitation": "none (clean linear exhaust samples; legacy saturation disabled)",
        "anchorSelection": "steady source spans selected per RPM anchor; all anchors rotated to a common firing phase",
    }
    manifest_path.write_text(json.dumps(manifest, indent=2), encoding="utf-8")
    print("manifest.json updated")


if __name__ == "__main__":
    main()
