"""Derive the visible sea surface from Open3Dhk glTF terrain in HKPD metres.

Run python tools/02_maps/hongkong/survey/hongkong_harbour.py logs/hk-probe --fetch after route selection.
Only the missing water sheets need network access. Retain the cached source for
subsequent offline bakes as corridor terrain becomes available.
"""
import argparse
import json
import struct
from pathlib import Path

import numpy as np
import shapely as geo

from hongkong_audit import channel


MAP = Path(__file__).resolve().parents[4] / 'engine/assets/models/hongkong'
SEA_LEVEL = 1.30
ORIGIN = np.array([835000.0, 0.0, -819000.0])
VISIBILITY_TILES = ('11-SW-2D', '11-SW-3A', '11-SW-3C', '11-SW-3D', '11-SW-4C',
                    '11-SW-5D', '11-SW-9B', '11-SW-10A')


def find_tile(folder, sheet):
    for directory in (MAP / 'sheets' / sheet, folder / 'scene' / sheet, folder / sheet / 'terrain'):
        model = next(directory.glob('TERRAIN(TB)/*/*.gltf'), None)
        if model and model.with_suffix('.bin').exists():
            return model
    return None


def terrain_triangles(model):
    document = json.loads(model.read_bytes())
    buffers = [(model.parent / buffer['uri']).read_bytes() for buffer in document['buffers']]

    def walk(index, parent):
        node = document['nodes'][index]
        if {'translation', 'rotation', 'scale'}.intersection(node):
            raise ValueError(f'Unexpected transform in {model}')
        transform = parent @ np.array(node.get('matrix', np.eye(4))).reshape(4, 4).T
        for child in node.get('children', []):
            yield from walk(child, transform)
        if 'mesh' not in node:
            return
        translation = transform[:3, 3]
        if abs(translation[0] - ORIGIN[0]) < 10000:
            translation = translation - ORIGIN
        for primitive in document['meshes'][node['mesh']]['primitives']:
            positions = channel(document, buffers, primitive['attributes']['POSITION'])
            vertices = positions @ transform[:3, :3].T + translation
            if not np.isfinite(vertices).all() or np.any(np.abs(vertices) > 10000):
                raise ValueError(f'Unexpected coordinates in {model}')
            faces = channel(document, buffers, primitive['indices']).reshape(-1, 3)
            level = np.abs(vertices[:, 1] - SEA_LEVEL) < .01
            yield vertices[:, [0, 2]][faces[level[faces].all(axis=1)]]

    for node in document['scenes'][document.get('scene', 0)]['nodes']:
        yield from walk(node, np.eye(4))


def tile_water(model):
    planar = np.concatenate(list(terrain_triangles(model)))
    polygons = geo.polygons(planar)
    wet = geo.union_all(polygons[geo.area(polygons) > .0001])
    west = 800000 + int(model.stem[1:6]) - ORIGIN[0]
    south = -ORIGIN[2] - (800000 + int(model.stem[6:11]))
    bounds = geo.box(west, south - 600, west + 750, south)
    return wet.intersection(bounds), bounds


def shaded_faces(sea, surveyed):
    shoreline = sea.boundary.difference(surveyed.boundary.buffer(.05))
    if shoreline.is_empty:
        bands = [sea]
    else:
        sheltered = shoreline.buffer(18, quad_segs=2).simplify(.5)
        bands = [sea.intersection(sheltered), sea.difference(sheltered)]
    faces = geo.get_parts(geo.constrained_delaunay_triangles(bands))
    if abs(geo.area(faces).sum() - sea.area) > .01:
        raise ValueError('Triangulation mismatch')
    points = geo.get_coordinates(faces).reshape(-1, 4, 2)[:, :3].reshape(-1, 2)
    exposure = np.ones(len(points))
    if not shoreline.is_empty:
        coast = geo.STRtree(geo.get_parts(shoreline))
        indices, distances = coast.query_nearest(geo.points(points), max_distance=18,
                                                 all_matches=False, return_distance=True)
        exposure[indices[0]] = distances / 18
    return np.column_stack((points, exposure)).astype('<f4')


def bake(folder, destination, fetch):
    route = json.loads((folder / 'sheets.json').read_bytes())['corridor']
    edges = [sheet for sheet in route if sheet.startswith('11-SW-')]
    coverage = {}
    sources = []
    surveyed = []
    missing = []
    for sheet in sorted(set(edges).union(VISIBILITY_TILES)):
        source = find_tile(folder, sheet)
        if fetch and not source and sheet not in route:
            from hongkong_tiles import terrain
            source = terrain(sheet, folder, images=False)
        if not source:
            missing.append(sheet)
            continue
        water, bounds = tile_water(source)
        surveyed.append(bounds)
        if water.area > 0:
            sources.append(water)
            coverage[sheet] = dict(source=source.stem, area_m2=round(water.area, 2))
    joined = geo.union_all(sources)
    sea = geo.union_all([part for part in geo.get_parts(joined) if part.area > 10000])
    if sea.is_empty:
        raise ValueError('Missing harbour terrain')
    points = shaded_faces(sea, geo.union_all(surveyed))
    triangles = len(points) // 3
    destination.parent.mkdir(parents=True, exist_ok=True)
    staging = destination.with_suffix('.tmp')
    staging.write_bytes(struct.pack('<4sfI', b'HKW2', SEA_LEVEL, triangles) + points.tobytes())
    staging.replace(destination)
    (folder / 'harbour-water.wkb').write_bytes(geo.to_wkb(sea))
    summary = dict(area_m2=round(sea.area, 2), triangles=triangles, tiles=coverage, pending=missing)
    (folder / 'harbour-water.json').write_text(json.dumps(summary, indent=2))
    print(f'Victoria Harbour: {sea.area / 1e6:.3f} km2, {triangles} triangles, {len(coverage)} sources')
    if missing:
        print('Pending terrain:', ', '.join(missing))


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('cache', type=Path)
    parser.add_argument('--output', type=Path, default=MAP / 'harbour.bin')
    parser.add_argument('--fetch', action='store_true')
    options = parser.parse_args()
    bake(options.cache, options.output, options.fetch)
