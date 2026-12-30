"""Repair Geneva GVR1 references and bake Lausanne pitched roofs. Pass --apply to install."""

import argparse
from collections import Counter
from datetime import datetime
import json
import math
from pathlib import Path
from shutil import copy2
import struct
from tempfile import TemporaryDirectory

import numpy as np
from scipy.spatial import cKDTree


ROOT = Path(__file__).resolve().parents[3]
MODELS = ROOT / 'release/godot/assets/models'
LOGS = ROOT / 'logs'
HEADER = struct.Struct('<4si')
RECORD = struct.Struct('<iffii')


def district(city):
    buildings = []
    with (MODELS / city / 'district.bin').open('rb') as stream:
        tag, count = HEADER.unpack(stream.read(8))
        if tag != (b'ZRH1' if city == 'zurich' else b'GVA2') or count <= 0:
            raise ValueError(f'Invalid district for {city}')
        for index in range(count):
            height, size = struct.unpack('<fi', stream.read(8))
            ring = np.frombuffer(stream.read(8 * size), '<f4').reshape(size, 2)
            if size < 3 or not np.isfinite(ring).all() or not (0 < height < 1000):
                raise ValueError(f'Invalid {city} footprint {index}')
            buildings.append((height, ring))
    return buildings


def parse(data):
    tag, count = HEADER.unpack_from(data)
    if tag != b'GVR1' or count <= 0:
        raise ValueError('Expected a nonempty GVR1 survey')
    records = {}
    cursor = HEADER.size
    for _ in range(count):
        key, east, south, faces, edges = RECORD.unpack_from(data, cursor)
        cursor += RECORD.size
        end = cursor + 36 * faces + 24 * edges
        if key < 0 or key in records or faces <= 0 or edges < 0 or end > len(data):
            raise ValueError(f'Invalid roof record {key}')
        records[key] = ((east, south), faces, edges, memoryview(data)[cursor:end])
        cursor = end
    if cursor != len(data):
        raise ValueError('Unexpected trailing GVR1 data')
    return records


def encode(buildings, records):
    output = bytearray(HEADER.pack(b'GVR1', len(records)))
    for index, (faces, edges, payload) in sorted(records.items()):
        output.extend(RECORD.pack(index, *buildings[index][1][0], faces, edges))
        output.extend(payload)
    return output


def inside(points, ring):
    start = ring.astype(float)
    finish = np.roll(start, -1, axis=0)
    step = finish - start
    east, south = points.T[:, :, None]
    across = (start[:, 1] > south) != (finish[:, 1] > south)
    slope = step[:, 0] / np.where(step[:, 1] == 0, 1, step[:, 1])
    right = east < start[:, 0] + (south - start[:, 1]) * slope
    return (across & right).sum(axis=1) % 2 == 1


def surface(payload, faces):
    triangles = np.frombuffer(payload, '<f4', count=faces * 9).reshape(-1, 3, 3)[:, :, [0, 2]].astype(float)
    first = triangles[:, 1] - triangles[:, 0]
    second = triangles[:, 2] - triangles[:, 0]
    areas = np.abs(first[:, 0] * second[:, 1] - first[:, 1] * second[:, 0]) * 0.5
    return triangles.mean(axis=1), areas


def validate(data, buildings, synthetic=False):
    records = parse(data)
    if list(records) != sorted(records):
        raise ValueError('GVR1 keys must be strictly increasing')
    face_count = edge_count = 0
    max_lift = 0.0
    for index, (anchor, faces, edges, payload) in records.items():
        height, ring = buildings[index]
        if not np.array_equal(anchor, ring[0]):
            raise ValueError(f'Unexpected roof anchor {index}')
        vertices = np.frombuffer(payload, '<f4').reshape(-1, 3)
        lift = vertices[:, 1]
        limit = min(height * 0.42, 9.5) + 0.081 if synthetic else 8.081
        if not np.isfinite(vertices).all() or lift.min() < 0 or lift.max() > limit:
            raise ValueError(f'Invalid roof vertices {index}')
        max_lift = max(max_lift, float(lift.max()))
        face_count += faces
        edge_count += edges
        if synthetic:
            centers, areas = surface(payload, faces)
            planar = ring.astype(float) - ring[0]
            east, south = planar.T
            footprint = abs(east @ np.roll(south, -1) - south @ np.roll(east, -1)) * 0.5
            if (not inside(centers[areas >= 0.05], ring).all()
                    or abs(areas.sum() - footprint) > 0.001 * footprint):
                raise ValueError(f'Roof {index} does not cover its footprint')
    return dict(roofs=len(records), faces=face_count, edges=edge_count, bytes=len(data),
                mean_faces=round(face_count / len(records), 2), max_lift_m=round(max_lift, 3))


def geneva(buildings, old, matches):
    anchors = np.array([ring[0] for _, ring in buildings])
    tree = cKDTree(anchors)
    points = [record[0] for record in old.values()]
    distances = tree.query(points)[0]
    candidates = tree.query_ball_point(points, 0.05)
    mapped = {}
    remapped = {}
    conflicts = rejected = 0
    for (key, (anchor, faces, edges, payload)), possible in zip(old.items(), candidates):
        if not possible:
            continue
        centers, areas = surface(payload, faces)
        ranked = sorted(possible, key=lambda index: (math.dist(anchor, anchors[index]), index))
        for index in ranked:
            if math.dist(anchor, anchors[index]) >= 0.05:
                continue
            if areas[inside(centers, buildings[index][1])].sum() < 0.999 * areas.sum():
                continue
            if index in mapped:
                conflicts += 1
                continue
            mapped[index] = faces, edges, payload
            if str(key) in matches:
                remapped[str(index)] = matches[str(key)]
            break
        else:
            rejected += 1
    if len(mapped) < len(old) * 0.95 or not remapped:
        raise ValueError('Survey is incompatible with this Geneva district')
    report = dict(roofs_old=len(old), roofs_mapped=len(mapped), matches_old=len(matches),
                  matches_remapped=len(remapped), matches_dropped=len(matches) - len(remapped),
                  ambiguous=sum(len(ids) > 1 for ids in candidates), conflicts=conflicts,
                  invalid_footprints=rejected, over_5cm=int((distances >= 0.05).sum()),
                  anchor_distance_median_m=float(np.median(distances)),
                  anchor_distance_p99_m=float(np.percentile(distances, 99)),
                  anchor_distance_max_m=float(distances.max()))
    output = encode(buildings, mapped)
    report.update(validate(output, buildings))
    for index, (_, faces, edges, payload) in parse(output).items():
        if (faces, edges, payload) != mapped[index]:
            raise ValueError(f'Changed survey geometry {index}')
    return output, json.dumps(remapped, sort_keys=True, separators=(',', ':')).encode(), report


def cross(first, second, third):
    return ((second[0] - first[0]) * (third[1] - first[1])
            - (second[1] - first[1]) * (third[0] - first[0]))


def simplify(path):
    length = math.dist(path[0], path[-1])
    if len(path) <= 2 or length < 0.05:
        return path
    distance, pivot = max((abs(cross(path[0], path[-1], point)) / length, index)
                          for index, point in enumerate(path[1:-1], 1))
    if distance <= 0.45:
        return [path[0], path[-1]]
    return simplify(path[:pivot + 1])[:-1] + simplify(path[pivot:])


def clean(ring):
    points = []
    for point in ring.tolist():
        if not points or math.dist(points[-1], point) >= 0.05:
            points.append(point)
    if len(points) > 1 and math.dist(points[0], points[-1]) < 0.05:
        points.pop()
    while len(points) > 3:
        for index, point in enumerate(points):
            first, last = points[index - 1], points[(index + 1) % len(points)]
            length = math.dist(first, last)
            deviation = abs(cross(first, point, last))
            if (deviation < 0.02 * math.dist(first, point) * math.dist(point, last)
                    and deviation < 0.02 * length and length > max(math.dist(first, point), math.dist(point, last))):
                points.pop(index)
                break
        else:
            break
    if len(points) > 48:
        pivot = max(range(len(points)), key=lambda index: math.dist(points[0], points[index]))
        points = simplify(points[:pivot + 1])[:-1] + simplify(points[pivot:] + points[:1])[:-1]
    area = sum(cross(points[0], points[index - 1], point) for index, point in enumerate(points)) * 0.5
    if abs(area) < 25:
        return []
    return points if area > 0 else points[::-1]


def triangulate(points):
    pending = points.copy()
    triangles = []
    while len(pending) >= 3:
        for index, middle in enumerate(pending):
            first, last = pending[index - 1], pending[(index + 1) % len(pending)]
            if cross(first, middle, last) <= 1e-7:
                continue
            if any(cross(first, middle, point) >= 0 and cross(middle, last, point) >= 0
                   and cross(last, first, point) >= 0 for point in pending if point not in (first, middle, last)):
                continue
            triangles.append((first, middle, last))
            pending.pop(index)
            break
        else:
            return []
    return triangles


def ridge(points):
    polygon = np.asarray(points)
    edges = polygon - np.roll(polygon, 1, axis=0)
    angles = np.unique(np.arctan2(edges[:, 1], edges[:, 0]) % (math.pi / 2))
    axes = np.column_stack((np.cos(angles), np.sin(angles)))
    normals = np.column_stack((-axes[:, 1], axes[:, 0]))
    widths = np.ptp(polygon @ axes.T, axis=0)
    depths = np.ptp(polygon @ normals.T, axis=0)
    best = np.argmin(widths * depths)
    normal = axes[best] if widths[best] < depths[best] else normals[best]
    span = polygon @ normal
    return tuple(normal.tolist()), float(span.max() + span.min()) / 2, float(np.ptp(span)) / 2


def clip(triangle, distances, side):
    polygon = []
    for index, point in enumerate(triangle):
        previous = triangle[index - 1]
        start, end = distances[index - 1], distances[index]
        if start * end < 0:
            ratio = start / (start - end)
            polygon.append((previous[0] + (point[0] - previous[0]) * ratio,
                            previous[1] + (point[1] - previous[1]) * ratio, 0.0))
        if side * end >= 0:
            polygon.append((*point, abs(end)))
    return polygon


def pitched(points, height, pitch):
    normal, center, half_width = ridge(points)
    rise = min(half_width * math.tan(math.radians(pitch)), height * 0.42, 9.5)
    if rise < 0.45:
        return None
    faces = []
    for triangle in triangulate(points):
        distances = [east * normal[0] + south * normal[1] - center for east, south in triangle]
        for side in (-1, 1):
            clipped = clip(triangle, distances, side)
            if len(clipped) < 3:
                continue
            polygon = [(east, 0.08 + rise * max(0, 1 - distance / half_width), south)
                       for east, south, distance in clipped]
            for index in range(2, len(clipped)):
                if cross(clipped[0], clipped[index - 1], clipped[index]) > 1e-7:
                    faces.append((polygon[0], polygon[index - 1], polygon[index]))
    if not faces:
        return None
    boundary = {}
    for face in faces:
        for index, last in enumerate(face):
            first = face[index - 1]
            key = tuple(sorted(tuple(round(value * 1000) for value in vertex) for vertex in (first, last)))
            if key in boundary:
                del boundary[key]
            elif math.dist(first, last) >= 0.05:
                boundary[key] = first, last
    edges = list(boundary.values())
    payload = np.asarray(faces, '<f4').tobytes() + np.asarray(edges, '<f4').tobytes()
    return len(faces), len(edges), payload


def zone_and_pitch(anchor, index, height):
    east, south = anchor
    seed = (index * 2654435761) & 0xffffffff
    fraction = (seed >> 16) / 65536
    if south > 800 and -800 < east < 650:
        return 'ouchy', 34 + 6 * fraction
    if 40 <= east <= 1050 and -1220 <= south <= -420:
        return 'cite', 33 + 7 * fraction
    if -560 <= east <= -60 and -900 <= south <= -220:
        return 'flon', 16 + 6 * fraction if seed % 100 < 22 else 0
    return 'residential', 26 + 8 * fraction if height <= 40 and index % 11 and seed % 10 else 0


def lausanne(buildings):
    counts = Counter()
    records = {}
    skipped = 0
    for index, (height, ring) in enumerate(buildings):
        zone, pitch = zone_and_pitch(ring[0], index, height)
        if not pitch:
            continue
        points = clean(ring)
        record = pitched(points, height, pitch) if points else None
        if record is None:
            skipped += 1
            continue
        records[index] = record
        counts[zone] += 1
    output = encode(buildings, records)
    report = validate(output, buildings, synthetic=True)
    report.update(zones=dict(counts), rejected=skipped, flat=len(buildings) - len(records))
    return output, report


def install(changes):
    changes = {name: data for name, data in changes.items()
               if not (MODELS / name).exists() or (MODELS / name).read_bytes() != data}
    if not changes:
        return None
    backup = LOGS / f'backup_swiss_survey_{datetime.now():%Y%m%d_%H%M%S}'
    backup.mkdir(parents=True)
    for name in ['geneva/roofs.bin', 'geneva/matches.json', 'lausanne/roofs.bin']:
        if (MODELS / name).exists():
            (backup / name).parent.mkdir(parents=True, exist_ok=True)
            copy2(MODELS / name, backup / name)
    with TemporaryDirectory(dir=backup) as staging:
        for name, data in changes.items():
            path = Path(staging) / name
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_bytes(data)
            if path.read_bytes() != data:
                raise IOError(f'Failed to stage {name}')
        installed = []
        try:
            for name in changes:
                (Path(staging) / name).replace(MODELS / name)
                installed.append(name)
                if (MODELS / name).read_bytes() != changes[name]:
                    raise IOError(f'Failed to verify {name}')
        except Exception:
            for name in reversed(installed):
                if (backup / name).exists():
                    copy2(backup / name, MODELS / name)
                else:
                    (MODELS / name).unlink()
            raise
    return str(backup)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--apply', action='store_true')
    args = parser.parse_args()
    report = {'zurich': validate((MODELS / 'zurich/roofs.bin').read_bytes(), district('zurich'))}
    changes = {}
    buildings = district('geneva')
    data = (MODELS / 'geneva/roofs.bin').read_bytes()
    old = parse(data)
    aligned = sum(key < len(buildings) and np.array_equal(item[0], buildings[key][1][0]) for key, item in old.items())
    if aligned == len(old):
        report['geneva'] = validate(data, buildings)
    else:
        matches = json.loads((MODELS / 'geneva/matches.json').read_text(encoding='utf-8'))
        changes['geneva/roofs.bin'], changes['geneva/matches.json'], report['geneva'] = geneva(buildings, old, matches)
    report['geneva']['aligned_before'] = aligned
    changes['lausanne/roofs.bin'], report['lausanne'] = lausanne(district('lausanne'))
    if args.apply:
        report['backup'] = install(changes)
        if report['backup']:
            (LOGS / 'swiss_roofs_report.json').write_text(json.dumps(report, indent=2), encoding='utf-8')
    print(json.dumps(report, indent=2))


if __name__ == '__main__':
    main()
