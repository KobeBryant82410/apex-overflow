"""Build a lightweight ground mesh from the Hong Kong LandsD 5 m DTM."""
import argparse
import struct
from pathlib import Path

import numpy as np
import shapely
from scipy.interpolate import RegularGridInterpolator
from scipy.spatial import cKDTree

ROOT = Path(__file__).resolve().parents[1]


def build(source, target, water):
    route = np.loadtxt(target / 'circuit.csv', delimiter=',')
    planar = route[:, [0, 2]]
    spacing = 10
    minimum = np.floor((planar.min(axis=0) - 600) / spacing).astype(int) * spacing
    maximum = np.ceil((planar.max(axis=0) + 600) / spacing).astype(int) * spacing
    east, south = [np.arange(low, high + spacing, spacing) for low, high in zip(minimum, maximum)]
    columns, rows = len(east), len(south)
    coords = np.column_stack((np.tile(east, rows), np.repeat(south, columns)))
    with np.load(source) as grid:
        interpolation = RegularGridInterpolator((grid['north'], grid['east']), grid['elevation'],
                                                bounds_error=False, fill_value=np.nan)
        elevation = interpolation(np.column_stack((819000 - coords[:, 1], 835000 + coords[:, 0])))
    distance, nearest = cKDTree(planar).query(coords)
    valid = np.isfinite(elevation) & (elevation > 1.30)
    if water.is_file():
        coast = shapely.from_wkb(water.read_bytes())
        shapely.prepare(coast)
        valid &= ~shapely.contains_xy(coast, coords[:, 0], coords[:, 1])
    support = route[nearest, 1]
    covered = (support < -0.8) & (elevation - support > 5.8)
    influence = np.clip((27 - distance) / 14, 0, 1)
    influence *= influence * (3 - 2 * influence)
    elevation -= np.where(valid & ~covered, np.maximum(elevation - support + .14, 0) * influence, 0)
    elevation[~valid] = -9999
    data = struct.pack('<4siiiif', b'HKG2', columns, rows, *minimum, spacing)
    destination = target / 'ground.bin'
    staged = destination.with_suffix('.tmp')
    staged.write_bytes(data + elevation.astype('<f4').tobytes())
    staged.replace(destination)
    print(f'Ground {columns}x{rows}, {valid.sum()} dry-land samples, {destination.stat().st_size} bytes')


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--source', type=Path, default=ROOT / 'logs/hk-source/dtm5.npz')
    parser.add_argument('--target', type=Path, default=ROOT / 'engine/ApexOverflow/assets/models/hongkong')
    parser.add_argument('--water', type=Path, default=ROOT / 'logs/hk-probe/harbour-water.wkb')
    options = parser.parse_args()
    build(options.source, options.target, options.water)
