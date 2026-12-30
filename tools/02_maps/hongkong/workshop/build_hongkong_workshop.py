"""Build the Hong Kong workshop pool from Transport Department Road Network v2.

Source: HKSAR Government, Transport Department via DATA.GOV.HK (CENTERLINE.kmz).
Source archive SHA256: 9f3dcc7cdfcb34a52950cd8aa2691f0a6190e9cb70789edf2731700d5537c921
Python 3.12: pip install numpy==2.4.6 scipy==1.18.1 shapely==2.2.0 networkx==3.6.1 pyproj==3.8.0
Run python tools/02_maps/hongkong/workshop/build_hongkong_workshop.py --network path/to/CENTERLINE.kmz
or use the EPSG:2326 network.json cache from hongkong_route.py. The exported
road runs in the same frame as hongkong_import.py. The optional harbour tubes
are stored in tunnels.csv as one-based route number, start metre, end metre.
"""

import argparse
import json
import zipfile
from collections import defaultdict
from pathlib import Path

import networkx as nx
import numpy as np
import shapely as geo
from pyproj import Transformer
from scipy.ndimage import gaussian_filter1d
from scipy.spatial import cKDTree

ROOT = Path(__file__).resolve().parents[4]
CROSSINGS = ('CROSS HARBOUR TUNNEL', 'WESTERN HARBOUR CROSSING')

# HK80 survey metres, omitting the common 830000 east / 810000 north offset.
# Specify a road as well as a position so nearby expressway ramps cannot hijack a stop.
LUNG_WO = [
    ('LUNG WO ROAD', 4804, 6003), ('LUNG WO ROAD', 5987, 5921),
    ('HUNG HING ROAD', 6586, 5959), ('CROSS HARBOUR TUNNEL', 6625, 7998),
]
CONNAUGHT = [
    ('CONNAUGHT ROAD WEST', 3214, 6600), ('CONNAUGHT ROAD CENTRAL', 4181, 6124),
    ('HARCOURT ROAD', 5061, 5674), ('GLOUCESTER ROAD', 5654, 5588),
    ('WAN CHAI INTERCHANGE', 6635, 5881), ('CROSS HARBOUR TUNNEL', 6625, 7998),
]
WESTERN_CROSSING = [('WEST KOWLOON HIGHWAY', 4655, 8788), ('WESTERN HARBOUR CROSSING', 3133, 6810)]
PIERS = WESTERN_CROSSING + [('CONNAUGHT ROAD WEST', 3214, 6600), ('MAN KWONG STREET', 4337, 6475), ('MAN YIU STREET', 4507, 6211)]
TSIM_SHA_TSUI = [('SALISBURY ROAD', 6441, 7631), ('SALISBURY ROAD', 5760, 7314), ('CANTON ROAD', 5406, 7886)]
WATERLOO = [('WYLIE ROAD', 6207, 9249), ('WATERLOO ROAD', 6442, 11161)]
LAI_CHI_KOK = [('LAI CHI KOK ROAD', 3672, 11822), ('LIN CHEUNG ROAD', 3274, 11138)]
CORNWALL = [('CORNWALL STREET', 5880, 12306), ('NAM CHEONG STREET', 5284, 11630)]
OLYMPIC = [('SHAM MONG ROAD', 3950, 10350), ('HOI FAI ROAD', 4333, 9561)]
WHAMPOA = [('HUNG HOM BYPASS', 7170, 8420), ('HUNG HOM ROAD', 7512, 9015), ('TO KWA WAN ROAD', 7760, 9980)]
JUNCTION = [('JUNCTION ROAD', 7092, 11781), ('CORNWALL STREET', 5880, 12306)]
WEST_KOWLOON = [
    ('NGA CHEUNG ROAD', 4631, 8989), ('AUSTIN ROAD WEST', 4705, 8170),
    ('CANTON ROAD', 5406, 7886), ('SALISBURY ROAD', 5760, 7314), ('SALISBURY ROAD', 6441, 7631),
]
CHOI_HUNG = [('CHOI HUNG ROAD', 8255, 11572)]

CIRCUITS = [
    LUNG_WO + TSIM_SHA_TSUI + [('AUSTIN ROAD', 5734, 8256), ('CHATHAM ROAD SOUTH', 6449, 8490)]
    + WATERLOO + [('ARGYLE STREET', 5850, 10100)] + OLYMPIC + PIERS,
    LUNG_WO + WATERLOO + CORNWALL + OLYMPIC + PIERS,
    LUNG_WO + WATERLOO + LAI_CHI_KOK + PIERS,
    CONNAUGHT + WHAMPOA + [('PRINCE EDWARD ROAD WEST', 6819, 10932), ('PRINCE EDWARD ROAD WEST', 5038, 10492)]
    + LAI_CHI_KOK + WESTERN_CROSSING,
    CONNAUGHT + WHAMPOA + JUNCTION + OLYMPIC + WESTERN_CROSSING,
    CONNAUGHT + TSIM_SHA_TSUI + [('NATHAN ROAD', 5523, 9939)] + LAI_CHI_KOK + WESTERN_CROSSING,
    WEST_KOWLOON + WHAMPOA + CHOI_HUNG + [('LUNG CHEUNG ROAD', 8250, 12397), ('LUNG CHEUNG ROAD', 6233, 12690),
    ('CASTLE PEAK ROAD', 3705, 12068), ('LAI PO ROAD', 2779, 11302)] + OLYMPIC,
    WEST_KOWLOON + [('CHATHAM ROAD SOUTH', 6290, 8130), ('PRINCESS MARGARET ROAD', 6546, 9512),
    ('FAT KWONG STREET', 6863, 9217)] + WHAMPOA[1:] + CHOI_HUNG + JUNCTION + LAI_CHI_KOK + OLYMPIC,
]


def read_segments(network):
    if network.suffix.lower() == '.json':
        yield from json.loads(network.read_text(encoding='utf8'))
        return

    # The KMZ stores names in the description table and a WGS84 polyline per
    # LineString. Stream it one line at a time to avoid materializing all of HK.
    project = Transformer.from_crs(4326, 2326, always_xy=True)
    with zipfile.ZipFile(network) as archive, archive.open('doc.kml') as stream:
        for row in stream:
            if b'<td>STREET_ENAME</td>' in row:
                name = next(stream).strip()[4:-5].decode()
            elif b'<td>ELEVATION</td>' in row:
                level = next(stream).strip()[4:-5].decode()
            elif b'<coordinates>' in row:
                raw = row.partition(b'<coordinates>')[2].partition(b'</coordinates>')[0]
                longitude, latitude = map(float, raw.split(b',', 2)[:2])
                if not (114.115 < longitude < 114.215 and 22.26 < latitude < 22.35):
                    continue
                coords = np.fromstring(raw.replace(b',', b' '), sep=' ').reshape(-1, 3)
                east, north = project.transform(coords[:, 0], coords[:, 1])
                line = geo.LineString(np.column_stack((east, north))).simplify(0.25)
                if line.length > 0.05:
                    yield name, level, np.round(line.coords, 2)


def build_graph(segments):
    graph = nx.Graph()
    by_name = defaultdict(set)
    for name, level, points in segments:
        # Join only shared survey endpoints. A geometric crossing may be a flyover.
        coords = np.asarray(points) - (830000, 810000)
        start, end = tuple(coords[0].round(1)), tuple(coords[-1].round(1))
        if start == end:
            continue
        by_name[name].update([start, end])
        length = np.linalg.norm(np.diff(coords, axis=0), axis=1).sum()
        graph.add_edge(start, end, name=name, source=start, coords=coords, length=length, level=int(level))
    return graph, by_name


def trace(graph, by_name, via):
    preferred = {name for name, _, _ in via}

    def cost(a, b, edge):
        return edge['length'] * (1 if edge['name'] in preferred else 1.5)

    stops = [min(by_name[name], key=lambda p: (p[0]-x)**2 + (p[1]-y)**2) for name, x, y in via]
    cycle = []
    for a, b in zip(stops, stops[1:] + stops[:1]):
        for node in nx.shortest_path(graph, a, b, weight=cost)[:-1]:
            # A divided junction can force a short out-and-back to a waypoint.
            if node in cycle:
                del cycle[cycle.index(node)+1:]
            else:
                cycle.append(node)
    points = []
    portals = defaultdict(list)
    for a, b in zip(cycle, cycle[1:] + cycle[:1]):
        edge = graph[a][b]
        coords = edge['coords']
        points.extend((coords if a == edge['source'] else coords[::-1])[:-1])
        if edge['level'] < 0 and edge['name'] in CROSSINGS:
            portals[edge['name']].extend([a, b])
    return geo.LineString(points + [points[0]]), portals


def resample(line):
    points = np.asarray(line.coords)
    distance = np.r_[0, np.cumsum(np.linalg.norm(np.diff(points, axis=0), axis=1))]
    query = np.linspace(0, distance[-1], round(distance[-1]/2), endpoint=False)
    return np.column_stack([np.interp(query, distance, axis) for axis in points.T])


def curvature(samples):
    current = np.roll(samples, -1, axis=0) - samples
    previous = np.roll(current, 1, axis=0)
    turn = np.abs(current[:, 0]*previous[:, 1] - current[:, 1]*previous[:, 0])
    return turn / np.maximum(np.linalg.norm(current, axis=1)**3, 1e-7)


def racing_line(line):
    samples = resample(line)
    # Bypass tight slip-road loops before fitting a continuous racing line.
    pairs = cKDTree(samples).query_pairs(26, output_type='ndarray')
    keep = np.ones(len(samples), dtype=bool)
    for first, last in pairs:
        if 28 < last-first < 450:
            keep[first+1:last] = False
    samples = resample(geo.LinearRing(samples[keep]))
    samples = resample(geo.LinearRing(gaussian_filter1d(samples, 14, axis=0, mode='wrap')))
    for _ in range(13):
        turn = curvature(samples)
        if turn.max() < 1/24:
            break
        # Ease only the remaining sharp turns, preserving street alignment elsewhere.
        blend = gaussian_filter1d((turn > 1/32).astype(float), 11, mode='wrap')
        smooth = gaussian_filter1d(samples, 7, axis=0, mode='wrap')
        samples = resample(geo.LinearRing(samples + blend[:, None]*(smooth-samples)))
    return np.round(samples, 3)


def validate(samples):
    spacing = np.linalg.norm(np.roll(samples, -1, axis=0) - samples, axis=1)
    if not np.isfinite(samples).all() or np.max(np.abs(spacing - 2)) > 0.03:
        raise ValueError('Invalid coordinates or uneven track spacing')
    loop = geo.LinearRing(samples)
    if not 18000 <= loop.length <= 23000 or not loop.is_simple:
        raise ValueError('Outside workshop length limits or self-crossing')
    turn = curvature(samples)
    if turn.max() > 1/22 or np.roll(turn, 40)[:130].max() > 1/120:
        raise ValueError('Unsafe bend or starting grid')
    tangent = np.roll(samples, -1, axis=0) - np.roll(samples, 1, axis=0)
    normal = tangent[:, ::-1] * [-1, 1] / np.linalg.norm(tangent, axis=1)[:, None]
    left, right = [geo.LinearRing(samples + width*normal) for width in (-8, 8)]
    if not left.is_simple or not right.is_simple or not left.disjoint(right):
        raise ValueError('Overlapping barriers')
    return loop


def generate(network, output):
    graph, by_name = build_graph(read_segments(network))
    routes = []
    intervals = []
    for number, via in enumerate(CIRCUITS, 1):
        line, portals = trace(graph, by_name, via)
        samples = racing_line(line)
        loop = validate(samples)
        if set(portals) != {name for name, _, _ in via if name in CROSSINGS}:
            raise ValueError(f'Unexpected harbour crossing on route {number}')
        previous_end = 0
        for ends in portals.values():
            start = loop.project(geo.Point(ends[0]))
            end = loop.project(geo.Point(ends[-1]))
            if not (previous_end < start < end < loop.length and 1700 < end-start < 2000):
                raise ValueError(f'Unexpected tunnel extent on route {number}')
            previous_end = end
            intervals.append(f'{number},{start:.3f},{end:.3f}\n')
        routes.append((samples - [5000, 9000]) * [1, -1])
        print(f'{number:02d}  {loop.length:.2f} m  min radius {1/curvature(samples).max():.1f} m')

    output.mkdir(parents=True, exist_ok=True)
    for number, points in enumerate(routes, 1):
        np.savetxt(output / f'{number:02d}.path', points, delimiter=',', fmt='%.3f')
    (output / 'tunnels.csv').write_text(''.join(intervals), encoding='ascii')


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--network', type=Path, default=ROOT / 'logs/hk-probe/network.json')
    parser.add_argument('--output', type=Path, default=ROOT / 'engine/assets/models/hongkong/routes')
    args = parser.parse_args()
    generate(args.network, args.output)
