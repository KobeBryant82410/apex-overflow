"""Design the main harbour race from Transport Department Road Network v2.

Run python tools/02_maps/hongkong/survey/hongkong_route.py logs/hk-probe with CENTERLINE.kmz or
network.json in that directory. Geographic exports use WGS84. The game
path uses HK80 metres relative to E835000/N819000, with Z positive south.
Road level is the source grade classification. It carries no height unit.
"""
import argparse
import json
import math
import sys
from collections import defaultdict
from pathlib import Path

import networkx as nx
import numpy as np
import shapely as geo
from pyproj import Transformer
from scipy.ndimage import gaussian_filter1d
from shapely.ops import substring

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import _bootstrap  # noqa: F401
from build_hongkong_workshop import read_segments


STOPS = [
    ('LUNG WO ROAD', 4804, 6003), ('LUNG WO ROAD', 5987, 5921), ('HUNG HING ROAD', 6586, 5959),
    ('CROSS HARBOUR TUNNEL', 6625, 7998), ('SALISBURY ROAD', 6441, 7631), ('SALISBURY ROAD', 5760, 7314),
    ('CANTON ROAD', 5406, 7886), ('AUSTIN ROAD', 5734, 8256), ('CHATHAM ROAD SOUTH', 6449, 8490),
    ('WYLIE ROAD', 6207, 9249), ('WATERLOO ROAD', 6442, 11161), ('CORNWALL STREET', 5880, 12306),
    ('NAM CHEONG STREET', 5284, 11630), ('LAI CHI KOK ROAD', 3672, 11822), ('LIN CHEUNG ROAD', 3274, 11138),
    ('WEST KOWLOON HIGHWAY', 4616, 8749), ('WESTERN HARBOUR CROSSING', 3133, 6810), ('-99', 2545, 6680),
    ('CONNAUGHT ROAD WEST', 3214, 6600), ('MAN KWONG STREET', 4337, 6475), ('MAN YIU STREET', 4507, 6211),
]
CHECKPOINTS = [
    ('湾仔海滨', 1610), ('尖沙咀海旁', 5740), ('卫理道', 8550), ('九龙塘', 11550),
    ('荔枝角道', 16000), ('西九龙', 19700), ('西营盘', 24400),
]


def load_network(folder):
    cache = folder / 'network.json'
    if not cache.exists():
        network = [(name, level, points.tolist()) for name, level, points in read_segments(folder / 'CENTERLINE.kmz')]
        cache.write_text(json.dumps(network), encoding='utf8')
    return json.loads(cache.read_text(encoding='utf8'))


def trace(segments):
    graph = nx.Graph()
    by_name = defaultdict(set)
    preferred = {name for name, _, _ in STOPS if name != '-99'}
    preferred.update(('PRINCESS MARGARET ROAD', 'CHEUNG SHA WAN ROAD', 'CONVENTION AVENUE', 'CONNAUGHT ROAD CENTRAL'))
    for name, level, points in segments:
        start, end = [tuple(round(value, 1) for value in points[index]) for index in (0, -1)]
        if start == end:
            continue
        by_name[name].update((start, end))
        weight = geo.LineString(points).length * (1 if name in preferred else 1.65)
        graph.add_edge(start, end, weight=weight, name=name, points=points, source=start, level=int(level))
    nodes = []
    for name, east, north in STOPS:
        anchor = (830000 + east, 810000 + north)
        nodes.append(min(by_name[name], key=lambda node: (math.dist(node, anchor), node)))

    cycle = []
    for start, end in zip(nodes, nodes[1:] + nodes[:1]):
        for node in nx.shortest_path(graph, start, end, weight='weight')[:-1]:
            if node in cycle:
                del cycle[cycle.index(node) + 1:]
            else:
                cycle.append(node)
    points = []
    transitions = []
    for start, end in zip(cycle, cycle[1:] + cycle[:1]):
        edge = graph[start][end]
        coords = edge['points']
        points.extend((coords if edge['source'] == start else coords[::-1])[:-1])
        name = edge['name'] if edge['name'] not in ('-99', '&lt;Null&gt;') else 'CONNECTOR'
        if not transitions or transitions[-1][:2] != (name, edge['level']):
            transitions.append((name, edge['level'], start))
    line = geo.LinearRing(points)
    if not line.is_simple:
        raise ValueError('Surveyed centreline crosses itself. Review connection levels before fitting.')
    return line, transitions


def resample(ring):
    points = np.asarray(ring.coords)
    distances = np.r_[0, np.cumsum(np.linalg.norm(np.diff(points, axis=0), axis=1))]
    stations = np.linspace(0, distances[-1], round(distances[-1] / 2), endpoint=False)
    return np.column_stack([np.interp(stations, distances, axis) for axis in points.T])


def curvature(points):
    delta = np.roll(points, -1, axis=0) - points
    prev = np.roll(delta, 1, axis=0)
    cross = np.abs(delta[:, 0] * prev[:, 1] - delta[:, 1] * prev[:, 0])
    return cross / np.maximum(np.linalg.norm(delta, axis=1)**3, 1e-9)


def design(line):
    initial = gaussian_filter1d(resample(line), 8, axis=0, mode='wrap')
    samples = resample(geo.LinearRing(initial))
    for _ in range(55):
        turns = curvature(samples)
        if turns.max() < 1 / 19:
            break
        blend = gaussian_filter1d(np.clip((turns - 1 / 25) * 120, 0, 1), 5, mode='wrap')
        smooth = gaussian_filter1d(samples, 5, axis=0, mode='wrap')
        samples = resample(geo.LinearRing(samples + blend[:, None] * (smooth - samples)))

    canton_corner = np.linalg.norm(samples - (835507, 817327), axis=1)
    samples += np.exp(-0.5 * (canton_corner / 22)**2)[:, None] * [2.7, -1.2]
    points = np.round(resample(geo.LinearRing(samples)), 3)
    loop = geo.LineString(np.vstack([points, points[0]]))
    tangent = np.roll(points, -1, axis=0) - np.roll(points, 1, axis=0)
    normal = tangent[:, ::-1] * [-1, 1] / np.linalg.norm(tangent, axis=1)[:, None]
    rails = [geo.LinearRing(points + width * normal) for width in (-7, 7)]
    if loop.length < 20000 or not loop.is_ring or not all(rail.is_simple for rail in rails) or rails[0].intersects(rails[1]):
        raise ValueError('Length, continuity or rail intersection failure')
    if curvature(points).max() > 1 / 19:
        raise ValueError('Minimum corner radius below 19 m')
    return loop


def metadata(loop, transitions, segments):
    points = np.asarray(loop.coords)[:-1]
    index = geo.STRtree([geo.LineString(coords) for _, _, coords in segments])
    _, distances = index.query_nearest(geo.points(points), return_distance=True, all_matches=False)
    if distances.max() > 12:
        raise ValueError('Review centreline departure over 12 metres')
    bounds = [round(loop.project(geo.Point(node)), 3) for _, _, node in transitions]
    bounds[0] = 0.0
    bounds.append(round(loop.length, 3))
    if any(np.diff(bounds) < 0):
        raise ValueError('Road sequence or portal order changed')
    roads = [dict(name=name, level=level, start_m=start, end_m=end)
             for (name, level, _), start, end in zip(transitions, bounds, bounds[1:]) if end > start]
    tunnels = [road for road in roads if road['level'] < 0]
    for checkpoint, station in CHECKPOINTS:
        if any(road['level'] != 0 and road['start_m'] - 100 < station < road['end_m'] + 100 for road in roads):
            raise ValueError(f'{checkpoint} is too close to a grade transition')
    return dict(length_m=bounds[-1], samples=len(points), radius_min_m=round(float(1 / curvature(points).max()), 2),
                offset_median_m=round(float(np.median(distances)), 2), offset_max_m=round(float(distances.max()), 2),
                tunnels=tunnels, roads=roads,
                checkpoints=[dict(name=name, station_m=station) for name, station in CHECKPOINTS])


def sheets_for(loop, tunnels):
    sections = []
    left = 0
    for tunnel in tunnels:
        if tunnel['end_m'] - tunnel['start_m'] > 1000:
            sections.append(substring(loop, left, tunnel['start_m'] + 80))
            left = tunnel['end_m'] - 80
    sections.append(substring(loop, left, loop.length))
    surface = geo.union_all(sections)
    core = surface.buffer(65)
    nearby = surface.buffer(180)
    sheets = {'corridor': [], 'review_sightlines': []}
    for zone, top in [('NW', 824000), ('SW', 818000)]:
        for row in range(10):
            for col in range(10):
                west, south = 830000 + col * 750, top - (row + 1) * 600
                tile = geo.box(west, south, west + 750, south + 600)
                if not nearby.intersects(tile):
                    continue
                suffix = 'ABCD'[row % 2 * 2 + col % 2]
                code = f'11-{zone}-{row // 2 * 5 + col // 2 + 1}{suffix}'
                sheets['corridor' if core.intersects(tile) else 'review_sightlines'].append(code)
    return sheets


def export(folder):
    segments = load_network(folder)
    line, transitions = trace(segments)
    loop = design(line)
    info = metadata(loop, transitions, segments)
    sheets = sheets_for(loop, info['tunnels'])
    coords = geo.get_coordinates(loop)
    np.savetxt(folder / 'harbour.path', (coords[:-1] - [835000, 819000]) * [1, -1], delimiter=',', fmt='%.3f')
    longitude, latitude = Transformer.from_crs(2326, 4326, always_xy=True).transform(*coords.T)
    feature = {'type': 'Feature', 'properties': {
        'name': 'Victoria Harbour Circuit', 'length_m': info['length_m'],
        'attribution': 'Transport Department, HKSAR Government via DATA.GOV.HK. Adapted racing alignment.'},
        'geometry': {'type': 'LineString', 'coordinates': np.round(np.column_stack((longitude, latitude)), 7).tolist()}}
    (folder / 'harbour.geojson').write_text(json.dumps(feature, separators=(',', ':')))
    (folder / 'harbour.json').write_text(json.dumps(info, indent=2, ensure_ascii=False), encoding='utf8')
    (folder / 'sheets.json').write_text(json.dumps(sheets, indent=2))
    print({key: value for key, value in info.items() if key not in ('roads', 'checkpoints')})


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('folder', type=Path)
    export(parser.parse_args().folder)
