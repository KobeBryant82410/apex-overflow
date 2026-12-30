"""Build Central B in a separate copy of the playable release. Run from repository root."""
from pathlib import Path
import hashlib, json, shutil, sys, zlib

prep = Path('logs/hk-landmark-prep')
source = Path('release/godot/assets/models/hongkong')
stage = prep/'central-b/assets/models/hongkong'
r = stage/'routes'
proposal = prep/'route_proposals'
manifest = json.loads((prep/'download_manifest.json').read_bytes())
primary = manifest['primary']
# Standard Chartered and The Center base, plus three promoted cultural/retail podiums.
podiums = {'B342191624502063A0', 'B348961562202063A0', 'B356831507602063A0'}
selected = podiums | set(primary.values()) | {
    'B344201571001063A0','B339511622001063A0','B344391801602063A0',
    'B340561806502063A0','B354161991502063A0'}

skyline = []
for record in sorted(prep.glob('B???????????????A0.json')):
    model=json.loads(record.read_bytes())
    if model['id'] in 'B361521733001063A0 B346021841701063A0 B346811864401063A0 B346591824001063A0 B347021823101063A0 B347441822901063A0'.split():
        skyline.append(model)
        selected.add(model['id'])
manifest['models'].extend(skyline)

def assets():
    assert stage.is_dir() and stage.resolve() != source.resolve()
    rows = {line.split(',')[0]:line for line in (source/'routes/harbour.csv').read_text().splitlines()}
    for m in manifest['models']:
        key=m['id']
        if key not in selected: continue
        print(key,flush=True)
        assert m['triangles']>100 and m['textures']>0
        dest=stage/'workshop'/key
        dest.mkdir(exist_ok=True)
        for entry in m['files']:
            path=prep/entry['path']
            raw=path.read_bytes()
            assert hashlib.sha256(raw).hexdigest()==entry['sha256'] and f'{zlib.crc32(raw):08x}'==entry['crc32']
            out=dest/path.name
            shutil.copyfile(path,out)
            assert out.read_bytes()==raw
        rows[key]=key+',0.0000,0.0000,0.0000'
    assert selected<=rows.keys() and set(primary.values())<=rows.keys()
    (r/'harbour.csv').write_text(chr(10).join(rows.values())+chr(10),encoding='ascii')
    (prep/'central-b-bake.txt').write_text(chr(10).join(sorted(selected)),encoding='ascii')

if __name__=='__main__' and 'assets' in sys.argv: assets()
