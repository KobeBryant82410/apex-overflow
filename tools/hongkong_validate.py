"""Check Hong Kong alignment, loaded model coverage and optional 3D drivable clearance."""

import argparse
import json
from pathlib import Path

import numpy as np
import shapely as geo

from hongkong_audit import channel


ROOT = Path(__file__).resolve().parents[1]
ASSETS = ROOT / 'engine/ApexOverflow/assets/models/hongkong'
RAW = ROOT / 'logs/hk-probe'
OUTPUT = ROOT / 'logs/hk-qa'


def load_json(source):
    return json.loads(source.read_text(encoding='utf-8-sig'))


def spans(selected, stations):
    changes = np.flatnonzero(np.diff(np.r_[False, selected, False])).reshape(-1, 2)
    return stations[changes].round(2).tolist()


def alignment(points, stations, network):
    delta = np.roll(points, -1, axis=0) - points
    previous = np.roll(delta, 1, axis=0)
    steps = np.diff(stations)
    lengths = steps * np.roll(steps, 1)
    area = previous[:, 0] * delta[:, 1] - previous[:, 1] * delta[:, 0]
    radius = lengths * np.linalg.norm(delta + previous, axis=1) / np.maximum(2 * abs(area), 1e-12)
    tangent = previous + delta
    lateral = tangent[:, ::-1] * [1, -1] / np.linalg.norm(tangent, axis=1)[:, None]
    rails = [geo.LinearRing(points + width * lateral) for width in (-7, 7)]
    roads = load_json(network)
    road_index = geo.STRtree([geo.LineString(coords) for _, _, coords in roads])
    transformed = points * [1, -1] + [835000, 819000]
    matches, distance = road_index.query_nearest(geo.points(transformed), return_distance=True, all_matches=False)
    distances = np.empty(len(points))
    distances[matches[0]] = distance
    report = {
        'points': len(points), 'length_m': round(stations[-1], 3),
        'simple_loop': geo.LinearRing(points).is_simple,
        'clear_rails_7m': all(rail.is_simple for rail in rails) and rails[0].disjoint(rails[1]),
        'seam_m': round(steps[-1], 3), 'step_m': [round(steps.min(), 3), round(steps.max(), 3)],
        'min_radius_m': round(radius.min(), 2), 'min_radius_station_m': round(stations[radius.argmin()], 2),
        'road_deviation_percentiles_m': dict(zip(('50', '95', '99', '100'),
                                                  np.percentile(distances, [50, 95, 99, 100]).round(2).tolist())),
        'road_deviation_over_12m': spans(distances > 12, stations),
    }
    return report, lateral


def road_profile(heights, stations, metadata):
    grade = (np.roll(heights, -1) - heights) / np.diff(stations)
    tunnels = []
    for tunnel in metadata.get('tunnels', []):
        inside = (stations[:-1] >= tunnel['start_m']) & (stations[:-1] <= tunnel['end_m'])
        levels = heights[inside]
        tunnels.append({
            'name': tunnel['name'], 'length_m': round(float(np.diff(stations)[inside].sum()), 2),
            'min_y': round(levels.min(), 2) if len(levels) else None,
            'max_grade_pct': round(abs(grade[inside]).max() * 100, 2) if len(levels) else None,
        })
    return {
        'min_y': round(heights.min(), 3), 'max_y': round(heights.max(), 3),
        'max_grade_pct': round(abs(grade).max() * 100, 2),
        'seam_grade_pct': round(grade[-1] * 100, 2), 'tunnels': tunnels,
        'grade_over_12pct': spans(abs(grade) > .12, stations),
        'sudden_grade_changes_over_2pct': spans(abs(grade - np.roll(grade, 1)) > .02, stations),
    }


def model_paths(assets, raw, sheets):
    manifest = assets / 'manifest.json'
    if manifest.is_file():
        data = load_json(manifest)
        if data['origin'] != [835000, 819000]:
            raise ValueError('Manifest uses an unexpected origin')
        entries = [(item['sheet'], assets / item['path']) for item in data['models']]
        policy = data.get('policy', {})
        minimum = policy.get('minimumTrianglesExclusive')
        low_poly = [item['path'] for item in data['models']
                    if minimum is not None and item.get('triangles', 0) <= minimum]
        if minimum != 100 or low_poly:
            raise ValueError(f'Low-poly models remain in manifest: {len(low_poly)}')
        return 'game', data.get('complete') is True, entries
    entries = []
    for sheet in sheets:
        folder = raw / 'scene' / sheet
        if (folder / 'models.json').is_file():
            entries.extend((sheet, folder / entry) for entry in load_json(folder / 'models.json'))
    return 'staging', False, entries


def coverage(entries, expected):
    present = set()
    missing = []
    invalid = set()
    for sheet, path in entries:
        if not path.is_file():
            missing.append(str(path))
            invalid.add(sheet)
            continue
        present.add(sheet)
        doc = load_json(path)
        for resource in doc.get('images', []) + doc['buffers']:
            source = path.parent / resource['uri']
            if not source.is_file() or source.stat().st_size < resource.get('byteLength', 1):
                missing.append(str(source))
                invalid.add(sheet)
    return {
        'models': len(entries), 'required_sheets': len(expected),
        'local_sheets': sorted(present), 'missing_or_incomplete_sheets': sorted(set(expected) - (present - invalid)),
        'missing_or_truncated_files': len(missing), 'examples': missing[:10],
    }


def triangles(doc, buffers, index, parent):
    node = doc['nodes'][index]
    if {'translation', 'rotation', 'scale'}.intersection(node):
        raise ValueError('Unsupported TRS transform')
    transform = parent @ np.array(node.get('matrix', np.eye(4))).reshape(4, 4).T
    for child in node.get('children', []):
        yield from triangles(doc, buffers, child, transform)
    if 'mesh' not in node:
        return
    for primitive in doc['meshes'][node['mesh']]['primitives']:
        if primitive.get('mode', 4) != 4:
            raise ValueError('Expected triangle mesh')
        vertices = channel(doc, buffers, primitive['attributes']['POSITION'])
        faces = channel(doc, buffers, primitive['indices']).reshape(-1, 3)
        world = vertices @ transform[:3, :3].T + transform[:3, 3]
        if not np.isfinite(world).all() or faces.max() >= len(world):
            raise ValueError('Invalid world coordinates or mesh indices')
        for start in range(0, len(faces), 16384):
            yield world[faces[start:start + 16384]]


def intersects_unit_prisms(triangle):
    """Separating axes between triangles and unit right triangular prisms."""
    edges = np.roll(triangle, -1, axis=1) - triangle
    hit = np.ones(len(triangle), dtype=bool)
    prism_edges = np.array([[1., 0., 0.], [0., 1., 0.], [1., -1., 0.], [0., 0., 1.]])
    prism_normals = np.array([[1., 0., 0.], [0., 1., 0.], [1., 1., 0.], [0., 0., 1.]])
    axes = [np.broadcast_to(normal, (len(triangle), 3)) for normal in prism_normals]
    axes.append(np.cross(edges[:, 0], edges[:, 1]))
    for edge in np.moveaxis(edges, 1, 0):
        axes.extend(np.cross(edge, other) for other in prism_edges)
    for axis in axes:
        projected = np.einsum('ijk,ik->ij', triangle, axis)
        lower = np.minimum(0, axis[:, :2].min(axis=1)) + np.minimum(0, axis[:, 2])
        upper = np.maximum(0, axis[:, :2].max(axis=1)) + np.maximum(0, axis[:, 2])
        hit &= (projected.min(axis=1) <= upper) & (projected.max(axis=1) >= lower)
        if not hit.any():
            break
    return hit


def clearance(samples, lateral, stations, entries):
    """Sweep the game asphalt triangles vertically from 2 cm to 4.5 m above the deck."""
    offset = np.zeros_like(samples)
    offset[:, [0, 2]] = lateral * 5
    left, right = samples - offset, samples + offset
    quads = np.stack([left, np.roll(left, -1, axis=0), np.roll(right, -1, axis=0), right], axis=1)
    road = quads[:, [[0, 1, 2], [0, 2, 3]]].reshape(-1, 3, 3)
    road[:, :, 1] += .055
    road_min, road_max = road.min(axis=1), road.max(axis=1)
    tree = geo.STRtree(geo.box(road_min[:, 0], road_min[:, 2], road_max[:, 0], road_max[:, 2]))
    height = 4.48
    basis = road - road[:, :1]
    basis[:, 0] = [0, height, 0]
    inverse = np.linalg.inv(np.roll(basis, -1, axis=1))
    report = []
    for sheet, path in entries:
        if not path.is_file():
            continue
        doc = load_json(path)
        buffers = [(path.parent / item['uri']).read_bytes() for item in doc['buffers']]
        overlaps = np.zeros(len(samples), dtype=bool)
        for node in doc['scenes'][doc.get('scene', 0)]['nodes']:
            for faces in triangles(doc, buffers, node, np.eye(4)):
                lower, upper = faces.min(axis=1), faces.max(axis=1)
                if not tree.query(geo.box(*lower[:, [0, 2]].min(axis=0), *upper[:, [0, 2]].max(axis=0))).size:
                    continue
                objects, sections = tree.query(geo.box(lower[:, 0], lower[:, 2], upper[:, 0], upper[:, 2]))
                nearby = (lower[objects, 1] <= road_max[sections, 1] + height) & (upper[objects, 1] >= road_min[sections, 1])
                if not nearby.any():
                    continue
                objects, sections = objects[nearby], sections[nearby]
                local = (faces[objects] - road[sections, :1]) @ inverse[sections]
                overlaps[sections[intersects_unit_prisms(local)] // 2] = True
        if overlaps.any():
            report.append({'model': path.name, 'sheet': sheet, 'stations_m': spans(overlaps, stations)})
    return report


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--raw', type=Path, default=RAW)
    parser.add_argument('--assets', type=Path, default=ASSETS)
    parser.add_argument('--output', type=Path, default=OUTPUT / 'report.json')
    parser.add_argument('--clearance', action='store_true', help='Test staged triangles against the 3D driving envelope')
    args = parser.parse_args()
    circuit = args.assets / 'circuit.csv'
    source = circuit if circuit.is_file() else args.raw / 'harbour.path'
    with source.open(encoding='utf-8-sig') as stream:
        has_header = stream.readline().strip().lower().startswith('x,')
    samples = np.loadtxt(source, delimiter=',', skiprows=int(has_header))
    if not np.isfinite(samples).all() or len(samples) < 3 or samples.shape[1] not in (2, 3):
        raise ValueError('Invalid samples')
    points = samples[:, [0, -1]]
    steps = np.linalg.norm(np.roll(points, -1, axis=0) - points, axis=1)
    if steps.min() < .001:
        raise ValueError('Duplicate route vertex')
    stations = np.r_[0, np.cumsum(steps)]
    report, lateral = alignment(points, stations, args.raw / 'network.json')
    report['source'] = str(source)
    if samples.shape[1] == 3:
        metadata = args.assets / 'harbour.json'
        report['profile'] = road_profile(samples[:, 1], stations, load_json(metadata) if metadata.is_file() else {})
    expected = load_json(args.raw / 'sheets.json')['corridor']
    stage, complete, entries = model_paths(args.assets, args.raw, expected)
    report['coverage'] = dict(stage=stage, complete=complete, **coverage(entries, expected))
    if args.clearance:
        if 'profile' not in report:
            raise SystemExit('A profiled circuit.csv is required for 3D clearance')
        report['source_intrusions'] = clearance(samples, lateral, stations, entries)
    args.output.parent.mkdir(parents=True, exist_ok=True)
    args.output.write_text(json.dumps(report, ensure_ascii=False, indent=2), encoding='utf-8')
    print(json.dumps(report, ensure_ascii=False))
    if not (report['simple_loop'] and report['clear_rails_7m'] and stations[-1] >= 20000 and steps.max() <= 3):
        raise SystemExit('Failed 2D route validation')
    if report.get('source_intrusions'):
        raise SystemExit('Original geometry intersects the driving envelope, check runtime clipping')
    if not (complete and 'profile' in report and not report['coverage']['missing_or_incomplete_sheets']):
        raise SystemExit('Incomplete Hong Kong asset coverage or elevation data')


if __name__ == '__main__':
    main()
