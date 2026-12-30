import sys,json,zipfile,concurrent.futures
from pathlib import Path
p=Path('logs/hk-landmark-prep');sys.path.insert(0,str(p/'scripts'));import download_selected as d
models=json.loads((p/'kowloon_key_to_model_id.json').read_bytes())['kowloon']['records']
ids='B361521733001063A0 B346021841701063A0 B346811864401063A0 B346591824001063A0 B347021823101063A0 B347441822901063A0'.split()
def fetch(code):
 try:
  remote=d.RemoteSheet(code,p/'cache')
  with zipfile.ZipFile(remote) as z:
   for m in models:
    if m['sheet']!=code or m['model_id'] not in ids:continue
    id=m['model_id'];entry=f'BUILDING/{id}/{id}.gltf'
    if not json.loads(z.read(entry)).get('images'):continue
    result=d.extract(remote,z,entry);assert result['triangles']>100 and abs(result['local_bounds'][4]-m['top_m'])<3
    print(id,result['textures'],result['triangles'],flush=True);(p/(id+'.json')).write_text(json.dumps(result))
 except Exception as exc:print(code,str(exc)[:180],flush=True)
with concurrent.futures.ThreadPoolExecutor(3) as pool:list(pool.map(fetch,set(m['sheet'] for m in models if m['model_id'] in ids)))
