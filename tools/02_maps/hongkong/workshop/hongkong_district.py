"""Bake the Hong Kong workshop's shared district in local HK80 metres.

Requires numpy, scipy, pyproj, shapely >= 2.1, osmium 4.4. Run after
build_hongkong_workshop.py. Download hong-kong-latest.osm.pbf from
https://download.geofabrik.de/asia/china/hong-kong.html (ODbL 1.0).

    python tools/02_maps/hongkong/survey/hongkong_tiles.py logs/hk-probe 11-SW-9A 11-SW-4D
    python tools/02_maps/hongkong/survey/hongkong_import.py logs/hk-probe/11-SW-9A.zip logs/hk-probe/scene
    python tools/02_maps/hongkong/survey/hongkong_import.py logs/hk-probe/11-SW-4D.zip logs/hk-probe/scene
    python tools/02_maps/hongkong/workshop/hongkong_district.py hong-kong-latest.osm.pbf logs/hk-probe/scene

The selected Open3Dhk assets are copied without changing mesh or image bytes.
The separate district.bin contains OSM footprints, streets and shoreline.
"""

import argparse
import json
from pathlib import Path
import shutil
import struct
from tempfile import TemporaryDirectory

import numpy as np
import osmium
from pyproj import Transformer
from scipy.spatial import cKDTree
import shapely as geo


ROOT = Path(__file__).resolve().parents[4] / 'engine/assets/models/hongkong'
PROJECT = Transformer.from_crs(4326, 2326, always_xy=True)
FRAME = geo.box(-5000, -5500, 6200, 5100)
# Central ferry piers, Clock Tower and Salisbury Road. Exclude elevated podium
# parts which cannot stand on their own without the rest of their parent tower.
LANDMARKS = {
    '11-SW-9A': ['B345561649901063A0', 'B346721638201063A1'],
    '11-SW-4D': ['B354381739802063A0', 'B354501735102063A0', 'B355151718701063A0',
                 'B356011726701063A0', 'B356441726001063A0', 'B357271725101063A1',
                 'B357521725801063A1', 'B358161715701063A0'],
}


def landmarks(source, stage, exclusion):
    footprints = []
    manifest = []
    for sheet, names in LANDMARKS.items():
        for name in names:
            folder = source / sheet / 'BUILDING' / name
            doc = json.loads((folder / (name + '.gltf')).read_bytes())
            matrix = np.array(doc['nodes'][0]['matrix']).reshape(4, 4).T
            corners = []
            for primitive in doc['meshes'][0]['primitives']:
                position = doc['accessors'][primitive['attributes']['POSITION']]
                bounds = np.array([position['min'], position['max']])
                corners.extend(bounds @ matrix[:3, :3].T + matrix[:3, 3])
            low, high = np.min(corners, axis=0), np.max(corners, axis=0)
            footprint = geo.box(low[0], low[2], high[0], high[2])
            if exclusion.intersects(footprint):
                raise ValueError(f'{name} overlaps the racing corridor')
            footprints.append(footprint)
            shutil.copytree(folder, stage / name)
            manifest.append(f'{name},{4.78 - low[1]:.4f}')
    (stage / 'landmarks.csv').write_text('\n'.join(manifest) + '\n', encoding='ascii')
    return geo.union_all(footprints)


def number(tags, name):
    try:
        value = float(tags.get(name, '0').split(';')[0].rstrip(' m'))
        return value if 0 < value < 550 else 0
    except ValueError:
        return 0


def survey(source):
    coastline, towers, streets, parks = [], [], [], []
    ways = osmium.FileProcessor(source).with_locations().with_filter(
        osmium.filter.EntityFilter(osmium.osm.WAY)).with_filter(
        osmium.filter.KeyFilter('building', 'highway', 'natural', 'leisure', 'landuse'))
    print('OpenStreetMap', ways.header.get('osmosis_replication_timestamp'), flush=True)
    for way in ways:
        tags = way.tags
        coast = tags.get('natural') == 'coastline'
        building = tags.get('building')
        park = tags.get('leisure') == 'park' or tags.get('landuse') in ('grass', 'forest')
        road = tags.get('highway', '').removesuffix('_link')
        if not (coast or building or park):
            if road not in ('motorway', 'trunk', 'primary', 'secondary', 'tertiary', 'residential', 'unclassified'):
                continue
            if tags.get('tunnel') == 'yes':
                continue
        if len(way.nodes) < 2 or not all(node.location.valid() for node in way.nodes):
            continue
        start = way.nodes[0]
        if not coast and not (22.245 < start.lat < 22.375 and 114.10 < start.lon < 114.24):
            continue
        lon, lat = zip(*[(node.lon, node.lat) for node in way.nodes])
        east, north = PROJECT.transform(lon, lat)
        points = np.column_stack((east, north)) * (1, -1) + (-835000, 819000)
        if coast:
            coastline.append(geo.LineString(points))
        elif building or park:
            if len(points) < 4 or not way.is_closed() or tags.get('location') == 'underground':
                continue
            if building in ('roof', 'no', 'construction', 'shed', 'carport'):
                continue
            polygon = geo.Polygon(points).buffer(0)
            if polygon.area < 18 or not FRAME.intersects(polygon):
                continue
            if park and not building:
                parks.append(polygon)
                continue
            levels = number(tags, 'building:levels')
            height = number(tags, 'height') or min(450, levels * 3.15)
            office = building in ('commercial', 'office', 'retail', 'hotel') or tags.get('building:material') == 'glass'
            towers.append((polygon, height, levels, office, way.id))
        else:
            width = number(tags, 'width') or 3.15 * (number(tags, 'lanes') or 2)
            streets.append((geo.LineString(points).simplify(0.32), np.clip(width, 3, 20)))
    # Polygonise both shores and the offshore islands, then select the face
    # containing the middle of Victoria Harbour. This preserves island holes.
    coast = geo.union_all(coastline).intersection(FRAME)
    faces = geo.polygonize(geo.get_parts(coast.union(FRAME.boundary)))
    sea = next(part for part in faces.geoms if part.contains(geo.Point(0, 2100)))
    if sea.area > FRAME.area * 0.65 or sea.area < 5e6:
        raise ValueError('Incomplete harbour coastline')
    return towers, streets, parks, sea.simplify(0.45)


def bake_buildings(towers, exclusion, official, route):
    centers = geo.get_coordinates(geo.centroid([t[0] for t in towers]))
    distances = route.query(centers)[0]
    heights = np.array([t[1] for t in towers])
    measured = heights > 0
    # Estimate unlabelled roof heights from the same neighbourhood rather
    # than assigning all untagged buildings an identical number of floors.
    neighbours = cKDTree(centers[measured]).query(centers[~measured], k=7)[1]
    heights[~measured] = np.median(heights[measured][neighbours], axis=1)
    result = []
    for i, (footprint, _, levels, office, osm_id) in enumerate(towers):
        height = max(3, heights[i])
        if not measured[i] and footprint.area < 75:
            height = min(10, height)
        if distances[i] > min(2700, 450 + 11 * height):
            continue
        if official.intersects(footprint) and official.intersection(footprint).area > footprint.area * 0.32:
            continue
        footprint = footprint.simplify(0.28 if distances[i] < 120 else 1.3)
        if exclusion.intersects(footprint):
            footprint = footprint.difference(exclusion)
        for part in geo.get_parts(footprint):
            if part.geom_type != 'Polygon' or part.area < 16:
                continue
            ring = geo.orient_polygons(part).exterior
            coords = np.asarray(ring.coords, dtype='<f4')[:-1]
            style = 2 if office or height > 120 else 3 + osm_id % 2
            storey = np.clip(height / levels, 2.7, 5) if levels else 3.15
            result.append((height, storey, style, osm_id % 8, coords))
    print(len(result), 'buildings;', np.count_nonzero(measured), 'source footprints with height/floor data')
    return result


def write_bridges(stage, routes, sea, tunnels):
    """Only add a deck at surface crossings, outside the immersed tunnels."""
    intervals = np.loadtxt(tunnels, delimiter=',', ndmin=2)
    rows = []
    for index, points in enumerate(routes, 1):
        center = geo.LineString(np.vstack((points, points[0])))
        for section in geo.get_parts(center.intersection(sea)):
            if section.length < 4:
                continue
            start = center.project(geo.Point(section.coords[0]))
            end = center.project(geo.Point(section.coords[-1]))
            if any(route == index and s0 <= start and s1 >= end for route, s0, s1 in intervals):
                continue
            rows.append(f'{index},{max(0, start - 8):.3f},{min(center.length, end + 8):.3f}')
    (stage / 'bridges.csv').write_text('\n'.join(rows), encoding='ascii')


def plantings(park_edges, routes, route, buildings, official, sea, streets):
    """Place the game's scanned trees on open verges, never in the harbour."""
    candidates = list(park_edges)
    for path in routes:
        tangent = np.roll(path, -1, axis=0) - np.roll(path, 1, axis=0)
        normal = tangent[:, ::-1] * (1, -1) / np.linalg.norm(tangent, axis=1)[:, None]
        for side in (-1, 1):
            candidates.extend((path + normal * (side * 16.5))[::17])
    xy = np.array(candidates)
    xy = xy[route.query(xy)[0] > 15]
    points = geo.points(xy)
    allowed = ~geo.intersects(geo.union_all([sea, official]).buffer(1.5), points)
    footprints = geo.STRtree([geo.Polygon(row[-1]) for row in buildings])
    allowed[footprints.query(points, predicate='dwithin', distance=2.8)[0]] = False
    roads = geo.STRtree([line for line, width in streets])
    candidate, road = roads.query(points, predicate='dwithin', distance=11)
    widths = np.array([width for line, width in streets])
    too_close = geo.distance(roads.geometries[road], points[candidate]) < widths[road] * 0.5 + 0.8
    allowed[candidate[too_close]] = False
    trees = xy[allowed]
    # Shared segments of several routes produce repeated candidate rows.
    neighbours = cKDTree(trees).query_pairs(8, output_type='ndarray')
    return np.delete(trees, np.unique(neighbours[:, 1]), axis=0)


def write_district(output, buildings, streets, parks, sea, route, routes, official):
    roads = [(width, np.array(line.coords, dtype='<f4')) for line, width in streets
             if route.query(line.coords[0])[0] < 450 and line.length > 1]
    water = geo.get_parts(geo.constrained_delaunay_triangles(sea))
    land = geo.get_parts(geo.constrained_delaunay_triangles(FRAME.difference(sea)))
    grass = []
    trees = []
    for park in parks:
        if route.query(park.centroid.coords[0])[0] > 420:
            continue
        simplified = park.simplify(0.7)
        grass.extend(geo.get_parts(geo.constrained_delaunay_triangles(simplified)))
        for edge in geo.get_parts(simplified.boundary):
            samples = geo.get_coordinates(geo.line_interpolate_point(edge, np.arange(0, edge.length, 14)))
            d = route.query(samples)[0]
            trees.extend(samples[(d > 15) & (d < 90)])
    trees = plantings(trees, routes, route, buildings, official, sea, streets)
    with output.open('wb') as stream:
        stream.write(b'HKD1')
        stream.write(struct.pack('<I', len(buildings)))
        for height, storey, style, tint, ring in buildings:
            stream.write(struct.pack('<ffBBH', height, storey, style, tint, len(ring)))
            stream.write(ring.tobytes())
        for triangles in (water, land, grass):
            stream.write(struct.pack('<I', len(triangles)))
            for triangle in triangles:
                stream.write(np.asarray(triangle.exterior.coords, dtype='<f4')[:3].tobytes())
        banks = geo.get_parts(sea.boundary)
        stream.write(struct.pack('<I', len(banks)))
        for bank in banks:
            stream.write(struct.pack('<H', len(bank.coords)))
            stream.write(np.asarray(bank.coords, dtype='<f4').tobytes())
        stream.write(struct.pack('<I', len(roads)))
        for width, points in roads:
            stream.write(struct.pack('<fH', width, len(points)))
            stream.write(points.tobytes())
        stream.write(struct.pack('<I', len(trees)))
        stream.write(np.asarray(trees, dtype='<f4').tobytes())
    print(len(water), 'sea triangles;', len(roads), 'streets;', len(trees), 'trees')


def main():
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument('pbf', type=Path)
    parser.add_argument('scene', type=Path)
    parser.add_argument('--root', type=Path, default=ROOT)
    args = parser.parse_args()
    routes = [np.loadtxt(path, delimiter=',') for path in sorted((args.root / 'routes').glob('*.path'))]
    if not routes:
        raise ValueError('Bake the workshop routes first')
    strips = [geo.LinearRing(route).simplify(0.08).buffer(8.1) for route in routes]
    for number, start, end in np.loadtxt(args.root / 'routes/tunnels.csv', delimiter=',', ndmin=2):
        route = routes[int(number) - 1]
        distance = np.r_[0, np.cumsum(np.linalg.norm(np.diff(route, axis=0), axis=1))]
        tube = geo.LineString(route[(distance >= start - 6) & (distance <= end + 6)])
        strips.append(tube.simplify(0.08).buffer(11.5))
    corridor = geo.union_all(strips)
    geo.prepare(corridor)
    route = cKDTree(np.concatenate(routes))
    output = args.root / 'workshop'
    with TemporaryDirectory(dir=args.root) as folder:
        stage = Path(folder)
        official = landmarks(args.scene, stage, corridor)
        geo.prepare(official)
        towers, streets, parks, sea = survey(args.pbf)
        buildings = bake_buildings(towers, corridor, official, route)
        write_bridges(stage, routes, sea, args.root / 'routes/tunnels.csv')
        write_district(stage / 'district.bin', buildings, streets, parks, sea, route, routes, official)
        (stage / '.gdignore').touch()
        shutil.copytree(stage, output, dirs_exist_ok=True)


if __name__ == '__main__':
    main()
