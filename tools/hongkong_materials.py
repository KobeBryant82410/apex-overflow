"""Bake mipmapped BC7 PackedScenes from HK glTFs with a Godot 4.8 editor executable."""
import argparse
import json
import os
import subprocess
import tempfile
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
SCRIPT = Path(__file__).with_suffix('.gd').resolve()
HERO_MODELS = ('B356541589001063A0', 'B358631736902063A1', 'B356631735402063A0',
               'B355381731702063A0', 'B354381739802063A0')


def available(source):
    outputs = [source.with_suffix(suffix) for suffix in ('.near.scn', '.far.scn')]
    if source.stem in HERO_MODELS:
        outputs.append(source.with_suffix('.hero.scn'))
    if not all(path.is_file() and path.stat().st_size for path in outputs):
        return False
    modified = min(path.stat().st_mtime_ns for path in outputs)
    if source.stat().st_mtime_ns >= modified:
        return False
    doc = json.loads(source.read_bytes())
    return all((source.parent / ref['uri']).stat().st_mtime_ns < modified
               for ref in doc.get('images', []) + doc['buffers'])


def sources(folder):
    if folder.is_file():
        if folder.suffix == '.gltf':
            return [folder]
        manifest = json.loads(folder.read_bytes())
        return [folder.parent / model['path'] for model in manifest['models']
                if model['path'].lower().endswith('.gltf')]
    return sorted(folder.rglob('*.gltf'))


def bake(args):
    files = sorted(set(sources(args.input.resolve())))
    if args.buildings_only:
        files = [path for path in files if 'BUILDING' in path.parts]
    if not files:
        raise ValueError('No glTF models found')
    pending = [path for path in files if args.force or not available(path)]
    print(f'Hong Kong GPU cache: {len(pending)} pending of {len(files)}', flush=True)
    if not pending:
        return
    workers = min(len(pending), args.jobs)
    with tempfile.TemporaryDirectory() as temp:
        def build(index):
            batch = Path(temp)/f'worker-{index}.json'
            batch.write_text(json.dumps([path.as_posix() for path in pending[index::workers]]), encoding='utf8')
            command = [args.godot, '--headless', '--path', str(ROOT/'engine/ApexOverflow'),
                       '--log-file', str(batch.with_suffix('.log')), '--script', SCRIPT.as_posix(),
                       '--', batch.as_posix(), 'sibling', ','.join(HERO_MODELS)]
            subprocess.run(command, check=True)

        with ThreadPoolExecutor(workers) as pool:
            list(pool.map(build, range(workers)))
    failures = [path for path in pending if not available(path)]
    if failures:
        raise RuntimeError(f'Incomplete GPU cache for {failures[0]}')
    print(f'Hong Kong GPU cache ready: {len(files)} models')


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('input', type=Path, help='Staged model, sheet directory, or manifest.json')
    parser.add_argument('--godot', default=os.environ.get('GODOT', 'godot'), help='Godot editor binary')
    parser.add_argument('--jobs', type=int, choices=range(1, 17), default=4)
    parser.add_argument('--buildings-only', action='store_true')
    parser.add_argument('--force', action='store_true', help='Rebuild unchanged sources after changing bake settings')
    bake(parser.parse_args())
