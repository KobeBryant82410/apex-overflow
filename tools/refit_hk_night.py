"""Refit the frozen KHK2 survey to a changed course without deleting triangles."""
from pathlib import Path
import json, struct
import shapely as g
from shapely.affinity import translate
import numpy as np
from scipy.spatial import cKDTree

root = Path('engine/ApexOverflow/assets/models/hongkong')
r = root/'routes'
qa = Path('logs/hk-night')
source = qa/'engine-before'
track = np.loadtxt(r/'victoria-harbour.path',delimiter=',')
line = g.LineString(np.vstack([track,track[0]]))
tree = cKDTree(track)
corridor = line.buffer(6.9)
g.prepare(corridor)
changes = []

def move(vertices,key,faces=None):
    xy = vertices[vertices[:,1]<21,::2].astype(float)
    if not len(xy): return np.zeros(2)
    lo,hi = xy.min(0),xy.max(0)
    if not corridor.intersects(g.box(*lo,*hi)): return np.zeros(2)
    hull = g.convex_hull(g.MultiPoint(np.unique(xy,axis=0)))
    if not corridor.intersects(hull): return np.zeros(2)
    # Concave podiums may wrap a road. Test real faces before moving a building.
    if faces is not None:
        triangles = vertices[faces]
        triangles = triangles[triangles[:,:,1].min(1)<21]
        if not g.intersects(corridor,g.convex_hull(g.multipoints(triangles[:,:,::2]))).any():
            return np.zeros(2)
    i = tree.query((lo+hi)*.5)[1]
    vec = track[(i+2)%len(track)]-track[i-2]
    angle = np.arctan2(vec[1],vec[0])+np.pi/2+np.arange(16)*np.pi/8
    directions = np.c_[np.cos(angle),np.sin(angle)]
    for step in range(1,401):
        for dx,dz in directions*(step*.5):
            shifted = translate(hull,dx,dz)
            if not corridor.intersects(shifted):
                changes.append(dict(id=key,box=[*lo,*hi],delta=[dx,dz],scale=1,before=line.distance(hull),after=line.distance(shifted)))
                return np.array([dx,dz])
    raise ValueError(key)

with (source/'kowloon.bin').open('rb') as f, (qa/'kowloon.bin').open('wb') as out:
    header = f.read(12); out.write(header)
    magic,cells,total = struct.unpack('<4sii',header); assert magic==b'KHK2'
    for cell in range(cells):
        count = f.read(4); out.write(count)
        parts = [f.read(16) for _ in range(int.from_bytes(count,'little'))]
        sizes = f.read(8); nv,ni = struct.unpack('<ii',sizes)
        v = np.fromfile(f,'<f4',nv*3).reshape(-1,3); offset = 0
        indices = np.fromfile(f,'<i4',ni).reshape(-1,3)
        for j,part in enumerate(parts):
            n,seed,_,_ = struct.unpack('<iiff',part)
            sub = v[offset:offset+n]; offset += n
            sub[:,::2] += move(sub,f'{cell}/{j}/{seed}',indices[(indices[:,0]>=offset-n)&(indices[:,0]<offset)]-(offset-n))
            out.write(part)
        assert offset==nv
        out.write(sizes); v.tofile(out); indices.tofile(out)
    assert not f.read(1)
photos = []
for row in (source/'harbour.csv').read_text().splitlines():
    key,dy,*old = row.split(',')
    folder = root/'workshop'/key
    d = json.loads((folder/(key+'.gltf')).read_bytes())
    buf = (folder/d['buffers'][0]['uri']).read_bytes()
    m = np.array(d['nodes'][0]['matrix']).reshape(4,4).T
    pts=[]
    for prim in d['meshes'][0]['primitives']:
        a=d['accessors'][prim['attributes']['POSITION']]; w=d['bufferViews'][a['bufferView']]
        pts.append(np.frombuffer(buf,'<f4',a['count']*3,w.get('byteOffset',0)+a.get('byteOffset',0)).reshape(-1,3))
    v = np.vstack(pts)@m[:3,:3].T+m[:3,3]; v[:,1]+=float(dy)
    dx,dz = move(v,key)
    photos.append(f'{key},{dy},{dx:.4f},{dz:.4f}')
(qa/'setbacks.json').write_text(json.dumps(changes,indent=2))
print('setbacks',len(changes),'max',max(np.linalg.norm(c['delta']) for c in changes))
(r/'harbour.csv').write_text(chr(10).join(photos)+chr(10))
(qa/'kowloon.bin').replace(r/'kowloon.bin')
