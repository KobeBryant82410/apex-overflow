"""Fit the closed HK80 race elevation to official surface observations."""
import argparse
import json
from pathlib import Path

import numpy as np
from scipy.interpolate import RegularGridInterpolator
from scipy.ndimage import gaussian_filter1d, median_filter

ROOT = Path(__file__).resolve().parents[1]
PROBE = ROOT / 'logs/hk-probe'
PORTALS = {
    'LUNG WO ROAD': (-.50, -.30, -1.05),
    'CROSS HARBOUR TUNNEL': (-4.10, -5.90, -27.0),
    'SALISBURY ROAD': (-2.90, -3.40, -4.25),
    'WESTERN HARBOUR CROSSING': (-4.60, -3.40, -32.0),
}


def aligned(path, xz):
    if not path.exists():
        return None
    with np.load(path) as data:
        if data['xz'].shape != xz.shape or not np.allclose(data['xz'], xz, atol=.002, rtol=0):
            raise ValueError(f'{path} and harbour.path disagree')
        return dict(data)


def dtm_samples(path, xz):
    with np.load(path) as grid:
        sample = RegularGridInterpolator((grid['north'], grid['east']), grid['elevation'])
        return sample(np.column_stack((819000 - xz[:, 1], 835000 + xz[:, 0])))


def ease(value):
    value = np.clip(value, 0, 1)
    return value**3 * (10 + value * (-15 + 6 * value))


def limit_grade(height, step, limit):
    positions = np.arange(3 * len(height)) * step
    def envelope(values):
        repeated = np.tile(values, 3)
        lower = np.minimum.accumulate(repeated - positions * limit) + positions * limit
        upper = np.minimum.accumulate((repeated + positions * limit)[::-1])[::-1] - positions * limit
        return np.minimum(lower, upper)[len(height):2 * len(height)]
    return .5 * (envelope(height) - envelope(-height))


def fit(xz, metadata, dtm, lidar, survey):
    segments = np.linalg.norm(np.roll(xz, -1, axis=0) - xz, axis=1)
    station = np.r_[0., np.cumsum(segments[:-1])]
    step = segments.mean()
    levels = np.zeros(len(station), dtype=int)
    for interval in metadata['roads']:
        mask = (station >= interval['start_m']) & (station < interval['end_m'])
        levels[mask] = interval['level']
    base = median_filter(dtm_samples(dtm, xz), size=9, mode='wrap')
    lidar_count = 0
    if lidar is not None:
        available = np.isfinite(lidar['ground_y'])
        lidar_count = int(available.sum())
        delta = np.nan_to_num(lidar['ground_y'] - base)
        base += gaussian_filter1d(np.clip(delta, -8, 8), sigma=3, mode='wrap')
    road_hits = deck_hits = 0
    if survey is not None:
        eligible = (levels == 0) & (survey['ground_confidence'] >= .6) & np.isfinite(survey['ground_y'])
        road_hits = int(eligible.sum())
        corrected = np.where(eligible, np.clip(survey['ground_y'] - base, -9, 9), 0)
        base += gaussian_filter1d(corrected, sigma=4, mode='wrap')
        deck = (levels > 0) & (survey['deck_confidence'] >= .60) & np.isfinite(survey['deck_y'])
        deck_hits = int(deck.sum())
        base += gaussian_filter1d(np.where(deck, np.clip(survey['deck_y'] - base, -3, 12), 0), sigma=5, mode='wrap')
    street = gaussian_filter1d(median_filter(base, size=7, mode='wrap'), sigma=5, mode='wrap') + .12
    for tunnel in metadata['tunnels']:
        start, end = tunnel['start_m'], tunnel['end_m']
        inlet, outlet, invert = PORTALS[tunnel['name']]
        distance = end - start
        ramp = min(85, max(32, distance * .18))
        before = (station >= start - ramp) & (station < start)
        after = (station > end) & (station <= end + ramp)
        fraction = ease((station[before] - start + ramp) / ramp)
        street[before] = street[before] * (1 - fraction) + inlet * fraction
        fraction = ease((end + ramp - station[after]) / ramp)
        street[after] = street[after] * (1 - fraction) + outlet * fraction
        inside = (station >= start) & (station <= end)
        descent = ease((station[inside] - start) / (distance * .26))
        ascent = ease((end - station[inside]) / (distance * .26))
        street[inside] = invert + (inlet - invert) * (1 - descent) + (outlet - invert) * (1 - ascent)
    height = gaussian_filter1d(limit_grade(street, step, .105), sigma=4.5, mode='wrap')
    grade = np.abs(np.roll(height, -1) - height) / segments
    if not np.isfinite(height).all() or grade.max() > .106 or abs(segments.sum() - metadata['length_m']) > .1:
        raise ValueError('Race elevation or length check failed')
    report = {'length_m': round(float(segments.sum()), 3), 'samples': len(xz),
              'lidar_samples': lidar_count, 'official_mesh_road_samples': road_hits, 'official_deck_samples': deck_hits,
              'lowest_m': round(float(height.min()), 3), 'highest_m': round(float(height.max()), 3),
              'max_grade_percent': round(float(100 * grade.max()), 3),
              'portal_heights_m': {t['name']: np.round(np.interp([t['start_m'], t['end_m']], station, height), 2).tolist()
                                   for t in metadata['tunnels']}}
    return height, report


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--probe', type=Path, default=PROBE)
    parser.add_argument('--source', type=Path, default=ROOT / 'logs/hk-source')
    parser.add_argument('--survey', type=Path, default=ROOT / 'logs/hk-elevation/elevation.npz')
    parser.add_argument('--output', type=Path, default=ROOT / 'engine/ApexOverflow/assets/models/hongkong')
    args = parser.parse_args()
    xz = np.loadtxt(args.probe / 'harbour.path', delimiter=',')
    metadata = json.loads((args.probe / 'harbour.json').read_bytes())
    height, report = fit(xz, metadata, args.source / 'dtm5.npz', aligned(args.source / 'lidar_track.npz', xz), aligned(args.survey, xz))
    args.output.mkdir(parents=True, exist_ok=True)
    np.savetxt(args.output / 'circuit.csv.tmp', np.column_stack((xz[:, 0], height, xz[:, 1])), delimiter=',', fmt='%.3f')
    (args.output / 'circuit.csv.tmp').replace(args.output / 'circuit.csv')
    (args.output / 'harbour.json').write_bytes((args.probe / 'harbour.json').read_bytes())
    (args.probe / 'profile.json').write_text(json.dumps(report, indent=2), encoding='utf-8')
    print(json.dumps(report, indent=2))


if __name__ == '__main__':
    main()
