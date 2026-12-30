"""Sample LandsD Open3Dhk terrain and raised surface candidates in route order.

Run python tools/02_maps/hongkong/survey/hongkong_elevation.py from the repository root. The input is a
closed path of local X,Z metres (HK80 E-835000, 819000-N). Heights are HKPD.
The returned heights are observations, including terrain above tunnels. NaN
means that an observation is missing. A deck candidate requires confirmation
against the road network's vertical level before use in the driving profile.
"""

import argparse
import json
from pathlib import Path
from tempfile import NamedTemporaryFile

import numpy as np
from scipy.spatial import cKDTree

from hongkong_audit import channel


ROOT = Path(__file__).resolve().parents[4]
PROBE = ROOT / 'logs/hk-probe'
RUNTIME = ROOT / 'engine/assets/models/hongkong/sheets'
OFFSETS = np.array([-5., -2.5, 0., 2.5, 5.])
LAYERS = ('TERRAIN(TB)', 'TERRAIN', 'INFRASTRUCTURE(TB)', 'INFRASTRUCTURE')
MAX_DECKS = 4


def survey_sources(probe, runtime, cache):
    """Prefer staged sheets, also collect early terrain-only GLTF/BIN pairs."""
    sources = {}
    for root, raw in ((probe, True), (cache, True), (probe / 'scene', False), (runtime, False)):
        for directory in sorted(root.glob('??-??-*')):
            if not directory.is_dir():
                continue
            base = directory / 'terrain' if raw else directory
            for layer in LAYERS:
                for model in sorted((base / layer).glob('*/*.gltf')):
                    if model.with_suffix('.bin').exists():
                        key = directory.name, layer, model.stem
                        sources[key] = model, raw
    return sources


def surfaces(model, raw):
    """Read original face indices and apply each glTF node transform once."""
    doc = json.loads(model.read_bytes())
    buffers = [np.memmap(model.parent / item['uri'], mode='r', dtype='u1') for item in doc['buffers']]
    origin = np.eye(4)
    if raw:
        origin[:3, 3] = [-835000, 0, 819000]

    def walk(index, parent):
        node = doc['nodes'][index]
        if {'translation', 'rotation', 'scale'}.intersection(node):
            raise ValueError(f'Expected a LandsD matrix transform in {model}')
        matrix = parent @ np.array(node.get('matrix', np.eye(4))).reshape(4, 4).T
        for child in node.get('children', []):
            yield from walk(child, matrix)
        if 'mesh' not in node:
            return
        for primitive in doc['meshes'][node['mesh']]['primitives']:
            if primitive.get('mode', 4) != 4:
                raise ValueError(f'Expected triangle faces in {model}')
            points = channel(doc, buffers, primitive['attributes']['POSITION'])
            faces = channel(doc, buffers, primitive['indices']).reshape(-1, 3)
            world = points @ matrix[:3, :3].T + matrix[:3, 3]
            if not np.isfinite(world).all() or np.max(np.abs(world[:, [0, 2]])) > 100000:
                raise ValueError(f'Invalid local coordinate frame in {model}')
            yield world, faces

    for index in doc['scenes'][doc.get('scene', 0)]['nodes']:
        yield from walk(index, origin)


def ray_hits(tree, triangles, terrain):
    """Intersect vertical rays with upward-facing triangles, including edges."""
    first = triangles[:, 0]
    along = triangles[:, 1] - first
    across = triangles[:, 2] - first
    normal = np.cross(along, across)
    usable = normal[:, 1] > 1e-9
    if not terrain:
        usable &= np.hypot(normal[:, 0], normal[:, 2]) <= normal[:, 1] * 0.22
    if not usable.any():
        return
    planar = triangles[usable][:, :, [0, 2]]
    lower = planar.min(axis=1)
    upper = planar.max(axis=1)
    middle = (lower + upper) * .5
    radius = np.linalg.norm(upper - lower, axis=1) * .5 + 1e-7
    close = tree.query(middle)[0] <= radius
    if not close.any():
        return
    buckets = tree.query_ball_point(middle[close], radius[close])
    rays = np.concatenate(buckets).astype(np.intp)
    faces = np.repeat(np.flatnonzero(usable)[close], [len(bucket) for bucket in buckets])
    east = tree.data[rays, 0] - first[faces, 0]
    south = tree.data[rays, 1] - first[faces, 2]
    weight_along = (south * across[faces, 0] - east * across[faces, 2]) / normal[faces, 1]
    weight_across = (east * along[faces, 2] - south * along[faces, 0]) / normal[faces, 1]
    inside = (weight_along >= -1e-7) & (weight_across >= -1e-7) & (weight_along + weight_across <= 1 + 1e-7)
    heights = first[faces, 1] + weight_along * along[faces, 1] + weight_across * across[faces, 1]
    return rays[inside], heights[inside]


def sample_model(model, raw, rays, terrain):
    for vertices, faces in surfaces(model, raw):
        planar = vertices[:, [0, 2]]
        within = ((rays >= planar.min(axis=0) - 1e-6) & (rays <= planar.max(axis=0) + 1e-6)).all(axis=1)
        if not within.any():
            continue
        global_ids = np.flatnonzero(within)
        tree = cKDTree(rays[within])
        for start in range(0, len(faces), 32768):
            hits = ray_hits(tree, vertices[faces[start:start + 32768]], terrain)
            if hits is not None:
                indices, heights = hits
                yield global_ids[indices], heights


def deck_candidates(infrastructure, ground, step):
    """Estimate width and longitudinal support separately for each height level."""
    count = len(ground)
    decks = np.full((count, MAX_DECKS), np.nan)
    support = np.zeros_like(decks)
    sources = np.full(decks.shape, -1, dtype=int)
    for station, observations in infrastructure.items():
        row = np.array(observations)
        center = row[row[:, 0] == 2]
        ranked = []
        for _, height, source in center:
            if np.isfinite(ground[station]) and height < ground[station] + 0.6:
                continue
            if any(abs(height - prior[1]) < .2 for prior in ranked):
                continue
            nearby = row[np.abs(row[:, 1] - height) <= .45]
            width = len(np.unique(nearby[:, 0])) / len(OFFSETS)
            ranked.append((width, height, int(source)))
        for slot, (width, height, source) in enumerate(sorted(ranked, reverse=True)[:MAX_DECKS]):
            decks[station, slot] = height
            support[station, slot] = width
            sources[station, slot] = source
    radius = max(1, round(15 / step))
    confidence = np.zeros_like(support)
    for shift in range(-radius, radius + 1):
        neighbours = np.roll(decks, shift, axis=0)
        close = np.abs(decks[:, :, None] - neighbours[:, None, :]) <= .5 + .1 * abs(shift) * step
        confidence += np.max(close * np.roll(support, shift, axis=0)[:, None, :], axis=2)
    confidence /= 2 * radius + 1
    confidence[support < .6] = 0
    scores = np.max(confidence, axis=1)
    best = decks[np.arange(count), np.argmax(confidence, axis=1)]
    best[scores < .6] = np.nan
    return dict(deck_candidates=decks, deck_support=support, deck_source=sources,
                deck_y=best, deck_confidence=scores)


def sample(path, sources):
    tangent = np.roll(path, -1, axis=0) - np.roll(path, 1, axis=0)
    right = np.column_stack((tangent[:, 1], -tangent[:, 0]))
    right /= np.linalg.norm(right, axis=1)[:, None]
    rays = (path[:, None] + OFFSETS[None, :, None] * right[:, None]).reshape(-1, 2)
    distances = np.linalg.norm(np.roll(path, -1, axis=0) - path, axis=1)
    station = np.r_[0., np.cumsum(distances[:-1])]
    heights = np.full(len(rays), np.nan)
    source_ids = np.full(len(rays), -1, dtype=int)
    infrastructure = {}
    provenance = []
    for key, (model, raw) in sorted(sources.items()):
        sheet, layer, identifier = key
        terrain = layer.startswith('TERRAIN')
        hits = 0
        for indices, levels in sample_model(model, raw, rays, terrain):
            hits += len(indices)
            if terrain:
                heights[indices] = levels
                source_ids[indices] = len(provenance)
            else:
                for index, height in zip(indices, levels):
                    position, offset = divmod(index, len(OFFSETS))
                    infrastructure.setdefault(position, []).append((offset, height, len(provenance)))
        if hits:
            provenance.append(dict(sheet=sheet, layer=layer, model=identifier, intersections=hits))
    lateral = heights.reshape(len(path), -1)
    ground = lateral[:, 2].copy()
    support = np.mean(np.abs(lateral - ground[:, None]) < .45, axis=1)
    sea = np.isclose(ground, 1.3, atol=.001)
    support[sea] = 0
    observations = dict(xz=path, station_m=station, offsets=OFFSETS, ground_lateral=lateral,
                        ground_y=ground, ground_confidence=support, water_level=sea,
                        ground_source=source_ids.reshape(len(path), -1), sources_json=json.dumps(provenance))
    observations.update(deck_candidates(infrastructure, ground, distances.mean()))
    return observations, provenance


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--probe', type=Path, default=PROBE)
    parser.add_argument('--runtime', type=Path, default=RUNTIME)
    parser.add_argument('--route', type=Path)
    parser.add_argument('--output', type=Path, default=ROOT / 'logs/hk-elevation')
    args = parser.parse_args()
    path = np.loadtxt(args.route or args.probe / 'harbour.path', delimiter=',')
    sources = survey_sources(args.probe, args.runtime, args.output)
    if not sources:
        raise ValueError('No Open3Dhk terrain or infrastructure meshes found')
    observations, provenance = sample(path, sources)
    ground = observations['ground_y']
    report = dict(samples=len(path), terrain_hits=int(np.isfinite(ground).sum()),
                  water_level_hits=int(observations['water_level'].sum()),
                  deck_hits=int(np.isfinite(observations['deck_y']).sum()),
                  sheets=sorted({record['sheet'] for record in provenance}))
    print(json.dumps(report))
    args.output.mkdir(exist_ok=True, parents=True)
    with NamedTemporaryFile(dir=args.output, delete=False) as temporary:
        np.savez_compressed(temporary, **observations)
    Path(temporary.name).replace(args.output / 'elevation.npz')
    report['sources'] = provenance
    (args.output / 'coverage.json').write_text(json.dumps(report, indent=2), encoding='utf-8')


if __name__ == '__main__':
    main()
