"""Build roadside carriageways and raised footways from Hong Kong TD centre lines."""
import argparse
import json
import struct
from pathlib import Path

import numpy as np
import shapely as geo
from scipy.interpolate import RegularGridInterpolator
from scipy.spatial import cKDTree

ROOT = Path(__file__).resolve().parents[1]


def build(probe, target):
    route = np.loadtxt(target / 'circuit.csv', delimiter=',')
    planar = route[:, [0, 2]]
    circuit = geo.LinearRing(planar)
    mask = circuit.buffer(125)
    road_rows = json.loads((probe / 'network.json').read_bytes())
    plan = json.loads((target / 'harbour.json').read_bytes())
    stations = np.r_[0, np.cumsum(np.linalg.norm(np.diff(planar, axis=0), axis=1))]
    indexed = cKDTree(planar)
    ramps = [pair for interval in plan['tunnels'] for pair in [(interval['start_m'], interval['end_m'])]]
    ramps += [(road['start_m'], road['end_m']) for road in plan['roads'] if road['level'] > 0]
    above = np.ones(len(route), dtype=bool)
    for start, end in ramps:
        above &= (stations < start - 9) | (stations > end + 9)
    roads = []
    for name, level, coords in road_rows:
        if level != '0':
            continue
        points = (np.asarray(coords) - (835000, 819000)) * (1, -1)
        line = geo.LineString(points)
        if line.is_empty or line.length < 3 or not line.intersects(mask):
            continue
        half_width = 4.0 if name in ('-99', 'CONNECTOR', '&lt;Null&gt;') else 5.5
        roads.append(line.intersection(mask).buffer(half_width, quad_segs=2))
    streets = geo.union_all(roads).simplify(.2, preserve_topology=True)
    corridor = circuit.buffer(6.14, quad_segs=2)
    roadside = circuit.buffer(8.60, quad_segs=2)
    footway = geo.union(streets.buffer(2.15, quad_segs=2), roadside).difference(geo.union(streets, corridor))
    street = streets.difference(corridor)
    water_path = probe / 'harbour-water.wkb'
    if water_path.exists():
        water = geo.from_wkb(water_path.read_bytes())
        street, footway = [material.difference(water) for material in (street, footway)]

    data = (target / 'ground.bin').read_bytes()
    magic, cols, rows, east, south, spacing = struct.unpack_from('<4siiiif', data)
    if magic != b'HKG2':
        raise ValueError('Expected HKG2 terrain')
    height = np.frombuffer(data, dtype='<f4', offset=24).reshape(rows, cols).copy()
    height[height < -100] = np.nan
    sample = RegularGridInterpolator((south + spacing * np.arange(rows), east + spacing * np.arange(cols)),
                                     height, bounds_error=False, fill_value=np.nan)

    def vertices(points, lift):
        ground = sample(points[:, ::-1])
        distance, index = indexed.query(points)
        weight = np.clip((15 - distance) / 8.85, 0, 1)
        weight *= above[index]
        road_height = route[index, 1]
        ground = np.where(np.isfinite(ground), ground * (1 - weight) + road_height * weight,
                          np.where((distance < 9) & above[index], road_height, np.nan))
        return np.column_stack((points[:, 0], ground + lift, points[:, 1]))

    def pieces(shape):
        for part in geo.get_parts(shape):
            if part.geom_type == 'Polygon' and part.area > .03:
                yield part

    chunks = []
    for kind, shape, lift in [(0, street, .065), (1, footway, .195)]:
        if shape.is_empty:
            continue
        geo.prepare(shape)
        bounds = np.asarray(shape.bounds)
        tile_size = 48
        for x in range(int(np.floor(bounds[0] / tile_size)), int(np.ceil(bounds[2] / tile_size))):
            for z in range(int(np.floor(bounds[1] / tile_size)), int(np.ceil(bounds[3] / tile_size))):
                cell = geo.box(x * tile_size, z * tile_size, (x + 1) * tile_size, (z + 1) * tile_size)
                if not geo.intersects(shape, cell):
                    continue
                clipped = list(pieces(shape.intersection(cell)))
                if not clipped:
                    continue
                faces = geo.get_parts(geo.constrained_delaunay_triangles(geo.segmentize(clipped, 4)))
                if not len(faces):
                    continue
                points = geo.get_coordinates(faces).reshape(-1, 4, 2)[:, :3]
                xyz = vertices(points.reshape(-1, 2), lift).reshape(-1, 3, 3)
                distance, indices = indexed.query(points.mean(axis=1))
                accepted = np.isfinite(xyz).all(axis=(1, 2)) & ((distance > 10) | above[indices])
                xyz = xyz[accepted].astype('<f4')
                if len(xyz):
                    chunks.append((kind, xyz))

    curb = footway.boundary.intersection(streets.boundary.buffer(.07))
    for part in geo.get_parts(curb):
        if part.geom_type != 'LineString' or part.length < 1.4:
            continue
        coords = geo.get_coordinates(geo.segmentize(part, 3))
        top, low = vertices(coords, .195), vertices(coords, .055)
        corners = np.stack((top[:-1], top[1:], low[1:], low[:-1]), axis=1)
        distance, indices = indexed.query((coords[:-1] + coords[1:]) / 2)
        valid = np.isfinite(corners).all(axis=(1, 2)) & ((distance > 10) | above[indices])
        triangles = corners[valid][:, [0, 1, 2, 0, 2, 3], :].reshape(-1, 3, 3).astype('<f4')
        if len(triangles):
            chunks.append((2, triangles))

    data = bytearray(struct.pack('<4sI', b'HKS1', len(chunks)))
    for kind, xyz in chunks:
        data.extend(struct.pack('<BI', kind, len(xyz)))
        data.extend(xyz.tobytes())
    output = target / 'streets.bin'
    staging = output.with_suffix('.tmp')
    staging.write_bytes(data)
    staging.replace(output)
    print(f'Hong Kong roadside: {len(roads)} surveyed road segments, {sum(len(xyz) for _, xyz in chunks)} triangles')


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--probe', type=Path, default=ROOT / 'logs/hk-probe')
    parser.add_argument('--target', type=Path, default=ROOT / 'engine/ApexOverflow/assets/models/hongkong')
    options = parser.parse_args()
    build(options.probe, options.target)
