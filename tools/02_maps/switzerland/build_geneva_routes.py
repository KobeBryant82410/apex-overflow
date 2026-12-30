"""Bake Geneva workshop loops from the same slop-geneva checkout as build_geneva.py.

    python -m pip install networkx==3.6.1 numpy==2.4.6 scipy==1.18.1 shapely==2.2.0
    python tools/02_maps/switzerland/build_geneva_routes.py ../slop-geneva
"""

import argparse
import json
import math
from pathlib import Path
from tempfile import TemporaryDirectory

import networkx as nx
import numpy as np
from scipy.ndimage import gaussian_filter1d
from scipy.spatial import cKDTree
import shapely

from build_geneva import read_circuit


# Survey waypoints on the 4 m DEM grid, starting beside Plaine de Plainpalais.
# The four sectors rejoin on the same streets; only bake combinations that pass
# the full closed-loop checks after rounding, including the last-to-first seam.
WEST = [
    [(240, 1170), (154, 990), (176, 952), (201, 911), (323, 895), (325, 950), (371, 954), (360, 812)],
    [(358, 1168), (154, 990), (176, 952), (201, 911), (323, 895), (325, 950), (371, 954), (360, 812)],
    [(244, 1171), (154, 990), (176, 952), (201, 911)],
]
NORTH = [[(180, 393), (172, 362)], [(58, 437), (141, 260), (227, 290)]]
CENTRE = [[(538, 757), (444, 699), (420, 759)], [], [(510, 732), (420, 759)]]
EAST = [
    [(942, 927), (870, 997), (786, 999), (780, 959), (683, 1032), (859, 1100), (835, 1183), (682, 1080)],
    [(930, 927), (833, 997), (786, 999), (780, 959), (683, 1032), (859, 1100), (768, 1150), (662, 1100)],
]
LAYOUTS = [(0, 1, 0, 0), (1, 0, 0, 1), (0, 0, 1, 0), (2, 1, 2, 0),
           (1, 1, 0, 1), (0, 0, 0, 1), (1, 1, 1, 0), (0, 1, 2, 1)]
STREETS = {'primary', 'secondary', 'tertiary', 'residential', 'primary_link',
           'secondary_link', 'tertiary_link', 'living_street', 'unclassified'}
RAIL = 6.7  # 5.6 m asphalt half-width + 1.1 m shoulder


def network(roads, buildings):
    segments, costs, bridges, widths = [], [], [], []
    for street in roads:
        if street['kind'] not in STREETS or street['tunnel']:
            continue
        points = list(zip(street['pts'][::2], street['pts'][1::2]))
        if street['bridge'] and len(points) >= 2:
            bridges.append(shapely.LineString(points))
            widths.append(street['width'])
        for a, b in zip(points, points[1:]):
            if a == b or not all(-1650 <= x <= 2250 and -3250 <= z <= 1450 for x, z in (a, b)):
                continue
            segments.append((a, b))
            costs.append(math.dist(a, b) * (1 + max(0, 9 - street['width']) * 0.04))
    lines = shapely.linestrings(segments)
    clearance = shapely.distance(lines, buildings.geometries[buildings.nearest(lines)])
    graph = nx.Graph()
    for (a, b), gap, cost in zip(segments, clearance, costs):
        # The northern fork needs a small lateral adjustment. Full rail clearance
        # is enforced on every continuous segment after corner smoothing.
        if gap >= RAIL or (a[1] < -1200 and gap >= 6.55):
            graph.add_edge(a, b, weight=cost)
    core = max(nx.biconnected_components(graph), key=len)
    return graph.subgraph(core).copy(), shapely.STRtree(bridges), np.array(widths)


def itinerary(graph, west, north, centre, east):
    anchors = [
        (404, 1043), (397, 1130), *WEST[west], (262, 834), (222, 825), (217, 744),
        (237, 654), (172, 606), (108, 484), *NORTH[north], (257, 311), (316, 296),
        (370, 359), (535, 319), (565, 417), (545, 469), (618, 620), *CENTRE[centre],
        (518, 801), (570, 887), (626, 910), (796, 788), (897, 897), *EAST[east],
        (594, 1103), (496, 1082),
    ]
    nodes = list(graph)
    targets = np.array(anchors) * 4 - [1700, 3300]
    stops = [nodes[i] for i in cKDTree(nodes).query(targets)[1]]
    path, visited = [], set()
    for start, finish in zip(stops, stops[1:] + stops[:1]):
        for point in nx.shortest_path(graph, start, finish, weight='weight')[:-1]:
            # Remove a repeated approach to a junction when two adjacent
            # waypoints resolve to opposite sides of the same intersection.
            if point in visited:
                while path[-1] != point:
                    visited.remove(path.pop())
            else:
                visited.add(point)
                path.append(point)
    return np.array(path)


def resample(points):
    closed = np.vstack([points, points[0]])
    distance = np.r_[0, np.cumsum(np.linalg.norm(np.diff(closed, axis=0), axis=1))]
    samples = np.linspace(0, distance[-1], round(distance[-1] / 2), endpoint=False)
    return np.column_stack([np.interp(samples, distance, axis) for axis in closed.T])


def radius(points):
    tangent = np.roll(points, -1, axis=0) - points
    tangent /= np.linalg.norm(tangent, axis=1, keepdims=True)
    curvature = np.linalg.norm(tangent - np.roll(tangent, 1, axis=0), axis=1) / 2
    return 1 / np.maximum(curvature, 1e-8)


def smooth(points):
    route = resample(gaussian_filter1d(resample(points), 7, axis=0, mode='wrap'))
    for _ in range(16):
        radii = radius(route)
        if radii.min() > 22:
            break
        tight = np.clip((24 - radii) / 2, 0, 1)
        influence = gaussian_filter1d(tight, 7, mode='wrap')
        target = gaussian_filter1d(route, 8, axis=0, mode='wrap')
        route = resample(route + influence[:, None] * (target - route))
    return route


def clear_facades(route, buildings):
    # Spread corrections over adjoining points to bend around corner buildings
    # without sharp kinks. Leave a small margin for 2 m chords and float32 I/O.
    for iteration in range(26):
        points = shapely.points(route)
        samples, ids = buildings.query(points, 'dwithin', distance=6.88)
        if not len(ids):
            break
        links = shapely.shortest_line(points[samples], buildings.geometries[ids])
        ends = shapely.get_coordinates(links).reshape(-1, 2, 2)
        away = ends[:, 0] - ends[:, 1]
        distance = np.linalg.norm(away, axis=1)
        if np.any(distance == 0):
            raise ValueError('Corner smoothing crossed a building')
        correction = 6.89 - distance
        shift, weight = np.zeros_like(route), np.zeros(len(route))
        np.add.at(shift, samples, away / distance[:, None] * correction[:, None] ** 2)
        np.add.at(weight, samples, correction)
        sigma = 13 - iteration * 0.25
        mean = gaussian_filter1d(shift, sigma, axis=0, mode='wrap')
        mean /= np.maximum(1e-7, gaussian_filter1d(weight, sigma, mode='wrap'))[:, None]
        influence = gaussian_filter1d((weight > 0).astype(float), sigma, mode='wrap')
        route += 0.9 * mean * np.minimum(1, influence * 2.506 * sigma)[:, None]
    # The grid straddles the loop seam on a straight beside Plainpalais.
    return np.roll(resample(route), -52, axis=0)


def validate(path, buildings, water, bridges, widths):
    line, tree = read_circuit(path)
    r = tree.data
    edges = shapely.linestrings(np.stack([r, np.roll(r, -1, axis=0)], axis=1))
    i, j = buildings.query(edges, 'dwithin', distance=8)
    gap = shapely.distance(edges[i], buildings.geometries[j]).min(initial=8)
    pairs = tree.query_pairs(32, output_type='ndarray')
    offsets = np.abs(pairs[:, 0] - pairs[:, 1])
    far = pairs[np.minimum(offsets, len(r) - offsets) > 40]
    spacing = np.linalg.norm(r[far[:, 0]] - r[far[:, 1]], axis=1).min(initial=32)
    crossings = shapely.points(r[shapely.contains_xy(water, *r.T)])
    bridge_ids = bridges.nearest(crossings)
    offsets = shapely.distance(bridges.geometries[bridge_ids], crossings)
    # Follow narrow bridge centre lines within 1 m. On the 20.7 m Pont du
    # Mont-Blanc allow the extra space between the rails and the deck edge.
    tolerance = np.maximum(1, widths[bridge_ids] * 0.5 - RAIL)
    if not len(crossings) or np.any(offsets > tolerance):
        raise ValueError(f'Unaligned bridge crossing on {path.name}')
    # Front row at s=8 m and rear row at s=2 m, with 2.8 m lateral offsets.
    # Require a straight 40 m approach and 100 m of unobstructed run-out.
    radii = radius(r)
    grid = np.r_[radii[-20:], radii[:51]]
    slots = []
    for distance in (2, 8):
        centre = np.array(line.interpolate(distance).coords[0])
        direction = np.array(line.interpolate(distance + 1).coords[0]) - centre
        right = direction[::-1] * [1, -1] / np.linalg.norm(direction)
        for lateral in (-2.8, 2.8):
            slots.append(centre + right * lateral)
    if cKDTree(slots).query_pairs(5.5) or buildings.query(shapely.points(slots), 'dwithin', distance=3).size:
        raise ValueError(f'Insufficient start-grid clearance on {path.name}')
    print(f'{path.name}  {line.length:.1f} m, clearance {gap:.3f} m, radius {radii.min():.2f} m, '
          f'bridge offset {offsets.max():.2f} m, grid radius {grid.min():.0f} m, spacing {spacing:.1f} m')
    if not (18000 <= line.length <= 23000 and gap > RAIL and spacing > 22 and
            radii.min() > 19 and grid.min() > 500):
        raise ValueError(f'Failed route checks for {path.name}')
    return tree


def main():
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument('source', type=Path, help='slop-geneva checkout')
    default = Path(__file__).resolve().parents[3] / 'engine/assets/models/geneva/routes'
    parser.add_argument('--output', type=Path, default=default)
    args = parser.parse_args()
    source = (args.source / 'js/geneva-geodata.js').read_text(encoding='utf-8-sig')
    city = json.JSONDecoder().raw_decode(source[source.index('{'):])[0]
    buildings = shapely.STRtree([shapely.Polygon(np.reshape(b['ring'], (-1, 2))).buffer(0)
                                 for b in city['buildings']])
    water = shapely.union_all([shapely.Polygon(np.reshape(w['ring'], (-1, 2))).buffer(0)
                                for w in city['water']])
    shapely.prepare(water)
    graph, bridges, widths = network(city['roads'], buildings)
    args.output.mkdir(parents=True, exist_ok=True)
    previous = []
    with TemporaryDirectory(dir=args.output) as staging:
        for number, layout in enumerate(LAYOUTS, 1):
            path = Path(staging) / f'{number:02}.path'
            points = clear_facades(smooth(itinerary(graph, *layout)), buildings)
            np.savetxt(path, points, fmt='%.6f', delimiter=',')
            current = validate(path, buildings, water, bridges, widths)
            for other in previous:
                # Count only sections that leave the other route's entire corridor.
                changed = sum(np.count_nonzero(a.query(b.data)[0] > 15)
                              for a, b in ((current, other), (other, current)))
                if changed < 900:  # mean distinct length, with 2 m samples
                    raise ValueError(f'{path.name} is too similar to another layout')
            previous.append(current)
        for path in Path(staging).glob('*.path'):
            path.replace(args.output / path.name)


if __name__ == '__main__':
    main()
