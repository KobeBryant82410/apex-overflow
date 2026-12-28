"""Stage original Open3Dhk sheets or individual buildings with local HK80 coordinates."""
import argparse
import concurrent.futures
import itertools
import json
import threading
import zipfile
from pathlib import Path, PurePosixPath

import numpy as np
from PIL import Image

from hongkong_tiles import RemoteSheet, sheet_url, validate, write_atomic


ROOT = Path(__file__).resolve().parents[1]
RUNTIME = ROOT / 'engine/ApexOverflow/assets/models/hongkong'
CACHE = ROOT / 'logs/hk-probe'
PUBLISH_LOCK = threading.Lock()
MIN_TRIANGLES_EXCLUSIVE = 100


def mip_bytes(width, height, limit=None):
    if limit:
        ratio = min(1, limit / max(width, height))
        width, height = round(width * ratio), round(height * ratio)
    total = 0
    while True:
        if limit:
            total += max(1, (width+3)//4) * max(1, (height+3)//4) * 16
        else:
            total += width * height * 4
        if width == height == 1:
            return total
        width, height = max(1, width//2), max(1, height//2)


def geometry(doc):
    minimum = np.full(3, np.inf)
    maximum = np.full(3, -np.inf)
    triangles = 0

    def inspect(index, parent):
        nonlocal minimum, maximum, triangles
        node = doc['nodes'][index]
        if {'translation', 'rotation', 'scale'}.intersection(node):
            raise ValueError('Expected matrix transforms')
        matrix = parent @ np.asarray(node.get('matrix', np.eye(4))).reshape(4, 4).T
        for child in node.get('children', []):
            inspect(child, matrix)
        if 'mesh' not in node:
            return
        for primitive in doc['meshes'][node['mesh']]['primitives']:
            if primitive.get('mode', 4) != 4:
                raise ValueError('Expected indexed triangles')
            position = doc['accessors'][primitive['attributes']['POSITION']]
            low, high = np.asarray(position['min']), np.asarray(position['max'])
            midpoint = matrix[:3, :3] @ ((low + high) / 2) + matrix[:3, 3]
            extent = np.abs(matrix[:3, :3]) @ ((high - low) / 2)
            minimum = np.minimum(minimum, midpoint - extent)
            maximum = np.maximum(maximum, midpoint + extent)
            triangles += doc['accessors'][primitive['indices']]['count'] // 3

    for index in doc['scenes'][doc.get('scene', 0)]['nodes']:
        inspect(index, np.eye(4))
    if not triangles or not np.isfinite([minimum, maximum]).all():
        raise ValueError('Invalid geometry')
    return np.r_[minimum, maximum].tolist(), triangles


def describe(path, doc, sheet):
    bounds, triangles = geometry(doc)
    encoded = decoded = near = far = 0
    for asset in doc.get('images', []):
        texture = path.parent / asset['uri']
        encoded += texture.stat().st_size
        with Image.open(texture) as image:
            if asset['mimeType'] != image.get_format_mimetype():
                raise ValueError(f'Texture format mismatch in {texture}')
            decoded += mip_bytes(*image.size)
            near += mip_bytes(*image.size, 1024)
            far += mip_bytes(*image.size, 256)
    buffers = sum((path.parent / item['uri']).stat().st_size for item in doc['buffers'])
    return {
        'path': path.relative_to(RUNTIME).as_posix(), 'kind': 'BUILDING', 'sheet': sheet,
        'bounds': bounds, 'triangles': triangles, 'bytes': encoded + buffers + path.stat().st_size,
        'textureBytes': encoded, 'decodedTextureBytes': decoded, 'nearTextureBytes': near,
        'farTextureBytes': far,
    }


def publish():
    coverage = json.loads((CACHE / 'sheets.json').read_text())
    exclusion_path = ROOT / 'logs/hk-qa/clearance-exclusions.json'
    blocked = set()
    if exclusion_path.exists():
        blocked = {(item['sheet'], Path(item['model']).name)
                   for item in json.loads(exclusion_path.read_text())}
    all_models = []
    seen_paths = set()
    ready = []
    sources = []
    for sheet in coverage['corridor']:
        index = RUNTIME / 'sheets' / sheet / 'index.json'
        if index.exists():
            data = json.loads(index.read_text(encoding='utf8'))
            for item in data['models']:
                if item['path'] not in seen_paths:
                    seen_paths.add(item['path'])
                    all_models.append(item)
            sources.append(data['source'])
            if data['complete']:
                ready.append(sheet)
    high_poly = [item for item in all_models if item['triangles'] > MIN_TRIANGLES_EXCLUSIVE]
    excluded = [item['path'] for item in all_models if item['triangles'] <= MIN_TRIANGLES_EXCLUSIVE]
    models = [item for item in high_poly if (item['sheet'], Path(item['path']).name) not in blocked]
    excluded_intrusions = [item['path'] for item in high_poly
                           if (item['sheet'], Path(item['path']).name) in blocked]
    requested = set(coverage['corridor'])
    manifest = {
        'version': 1, 'origin': [835000, 819000],
        'complete': bool(models) and requested == set(ready),
        'sheets': [item['sheet'] for item in sources], 'required': sorted(requested),
        'missing': sorted(requested.difference(ready)), 'sightlines': coverage['review_sightlines'],
        'policy': {'minimumTrianglesExclusive': MIN_TRIANGLES_EXCLUSIVE,
                   'rawModels': len(all_models), 'excludedLowPoly': len(excluded),
                   'excludedClearanceIntrusions': len(excluded_intrusions)},
        'excludedLowPoly': excluded,
        'excludedClearanceIntrusions': excluded_intrusions,
        'attribution': 'Lands Department, Government of the Hong Kong Special Administrative Region via DATA.GOV.HK',
        'sources': sources, 'bytes': sum(item['bytes'] for item in models), 'models': models,
    }
    write_atomic(RUNTIME / 'manifest.json', json.dumps(manifest, allow_nan=False).encode())
    print(f'Published {len(models)} high-poly models ({len(excluded)} low-poly, '
          f'{len(excluded_intrusions)} clearance excluded) across {len(sources)} sheets', flush=True)


def index_sheet(sheet, records, complete):
    info = {'sheet': sheet, 'url': sheet_url(sheet), 'bytes': sum(item['bytes'] for item in records)}
    data = {'source': info, 'models': records, 'complete': complete}
    with PUBLISH_LOCK:
        write_atomic(RUNTIME / 'sheets' / sheet / 'index.json', json.dumps(data).encode())
        publish()


def document(archive, entry):
    doc = json.loads(archive.read(entry))
    for index in doc['scenes'][doc.get('scene', 0)]['nodes']:
        matrix = doc['nodes'][index]['matrix']
        matrix[12] -= 835000
        matrix[14] += 819000
    for image in doc.get('images', []):
        image['mimeType'] = {'.jpg': 'image/jpeg', '.jpeg': 'image/jpeg', '.png': 'image/png'}[Path(image['uri']).suffix.lower()]
    return doc


def extract(archive, entry, doc, folder):
    base = PurePosixPath(entry)
    if base.is_absolute() or '..' in base.parts or ':' in entry or chr(92) in entry:
        raise ValueError(entry)
    destination = folder / base
    for dependency in doc.get('images', []) + doc['buffers']:
        name = dependency['uri']
        if Path(name).name != name or ':' in name:
            raise ValueError(name)
        data = archive.read(str(base.parent/name))
        if 'byteLength' in dependency and len(data) != dependency['byteLength']:
            raise ValueError(f'Truncated {name}')
        write_atomic(destination.parent / name, data)
    write_atomic(destination, json.dumps(doc, separators=(',', ':')).encode())
    return destination


def stage(source, output, runtime=False):
    if runtime:
        output = RUNTIME / 'sheets'
        RUNTIME.mkdir(parents=True, exist_ok=True)
        (RUNTIME / '.gdignore').touch(exist_ok=True)
    if output is None:
        raise ValueError('Specify an output folder for preview staging')
    validate(source)
    folder = output / source.stem
    manifest = []
    records = []
    with zipfile.ZipFile(source) as archive:
        for entry in archive.namelist():
            if not entry.lower().endswith('.gltf') or (runtime and not entry.startswith('BUILDING/')):
                continue
            doc = document(archive, entry)
            destination = extract(archive, entry, doc, folder)
            manifest.append(entry)
            if runtime:
                records.append(describe(destination, doc, source.stem))
    write_atomic(folder / 'models.json', json.dumps(manifest).encode())
    if runtime:
        index_sheet(source.stem, records, True)


def building_jobs(sheet, route):
    from hongkong_candidates import candidates
    folder = RUNTIME / 'sheets' / sheet
    previous = {}
    if (folder / 'index.json').exists():
        index = json.loads((folder / 'index.json').read_bytes())
        previous = {'BUILDING/' + item['path'].split('/BUILDING/')[-1]:
                    item for item in index['models']}
    source = RemoteSheet(sheet, CACHE)
    with zipfile.ZipFile(source) as archive:
        names = candidates(archive.namelist(), route)
        names = [name for name in names if name not in previous]
        groups = {}
        for member in archive.infolist():
            if member.filename.startswith('BUILDING/') and not member.is_dir():
                groups.setdefault(member.filename.rsplit('/', 1)[0], []).append(member)
        grouped = [(name, groups[name.rsplit('/', 1)[0]]) for name in names]
    count = sum(member.compress_size for name, members in grouped for member in members)
    print(f'Selected {sheet} {len(names)} buildings {count} bytes', flush=True)
    if not names:
        index_sheet(sheet, [previous[key] for key in sorted(previous)], True)
        return []
    records = dict(previous)
    total = len(previous) + len(names)
    lock = threading.Lock()

    def job(name, members):
        import copy
        destination = folder / name
        if destination.is_file():
            doc = json.loads(destination.read_bytes())
            if not all((destination.parent / item['uri']).is_file()
                       for item in doc.get('images', []) + doc['buffers']):
                destination.unlink()
        if not destination.is_file():
            reader = copy.copy(source)
            with zipfile.ZipFile(reader) as archive:
                reader.prefetch(members)
                doc = document(archive, name)
                destination = extract(archive, name, doc, folder)
        item = describe(destination, doc, sheet)
        with lock:
            records[name] = item
            if len(records) == 1 or len(records) % 5 == 0 or len(records) == total:
                index_sheet(sheet, [records[key] for key in sorted(records)], len(records) == total)
    return [(job, name, members) for name, members in grouped]


def corridor(workers):
    from concurrent.futures import ThreadPoolExecutor, as_completed
    route = np.loadtxt(CACHE / 'harbour.path', delimiter=',')
    sheets = json.loads((CACHE / 'sheets.json').read_bytes())['corridor']
    priority = ['11-SW-9C','11-SW-10D','11-SW-9D','11-SW-10C','11-SW-5C','11-SW-5A']
    sheets = list(dict.fromkeys([sheet for sheet in priority if sheet in sheets] + sheets))
    RUNTIME.mkdir(parents=True, exist_ok=True)
    (RUNTIME / '.gdignore').touch(exist_ok=True)
    jobs = []
    failures = []
    with ThreadPoolExecutor(workers) as network, ThreadPoolExecutor(3) as indexes:
        pending = {indexes.submit(building_jobs, sheet, route):sheet for sheet in sheets}
        rows = []
        for future in as_completed(pending):
            try:
                work = future.result()
                if work:
                    job, name, members = work[0]
                    jobs.append((name, network.submit(job, name, members)))
                    rows.append(work[1:])
            except Exception as error:
                failures.append((pending[future], repr(error)))
                print('Index failed', failures[-1], flush=True)
        for row in itertools.zip_longest(*rows):
            for task in row:
                if task:
                    job, name, members = task
                    jobs.append((name, network.submit(job, name, members)))
        for name, future in jobs:
            try:
                future.result()
            except Exception as error:
                failures.append((name, repr(error)))
                print('Building failed', failures[-1], flush=True)
    publish()
    if failures:
        raise RuntimeError(f'{len(failures)} incomplete jobs, run again to retry')


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('archive', type=Path, nargs='?')
    parser.add_argument('output', type=Path, nargs='?')
    parser.add_argument('--runtime', action='store_true')
    parser.add_argument('--publish', action='store_true')
    parser.add_argument('--corridor', action='store_true')
    parser.add_argument('--jobs', type=int, choices=range(1, 33), default=24)
    args = parser.parse_args()
    if args.corridor:
        corridor(args.jobs)
    elif args.publish:
        publish()
    elif args.archive:
        stage(args.archive, args.output, args.runtime)
    else:
        parser.error('Specify the archive or --publish')
