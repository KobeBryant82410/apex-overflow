from pathlib import Path
import numpy as np, shapely as g,struct,json
from scipy.spatial import cKDTree
root=Path(__file__).resolve().parents[1]/'engine/ApexOverflow/assets/models/hongkong';r=root/'routes';track=np.loadtxt(r/'victoria-harbour.path',delimiter=',');tree=cKDTree(track)
f=(r/'kowloon.bin').open('rb');assert f.read(4)==b'KHK2'
def read(fmt):return struct.unpack('<'+fmt,f.read(struct.calcsize('<'+fmt)))
count,total=read('ii'); footprints=[]; hits=[];faces=0; boxes=[];corr=g.LineString(np.vstack((track,track[0]))).buffer(6.46);g.prepare(corr)
def check(v,t):
 global faces
 assert np.isfinite(v).all() and t.min()>=0 and t.max()<len(v);faces+=len(t)
 for j in range(0,len(t),50000):
  tri=v[t[j:j+50000]];low=tri.min(1);high=tri.max(1);mask=(low[:,1]<20)&(high[:,1]>4.6);low=low[mask];high=high[mask];tri=tri[mask];
  candidates=np.flatnonzero(g.intersects(corr,g.box(low[:,0],low[:,2],high[:,0],high[:,2])))
  if not len(candidates):continue
  for a in tri[candidates]:
   if g.intersects(corr,g.MultiPoint(a[:,::2]).convex_hull):hits.append(a.mean(0).tolist())
for i in range(count):
 parts=[read('iiff') for j in range(read('i')[0])];nv,ni=read('ii');v=np.fromfile(f,'<f4',nv*3).reshape(-1,3);t=np.fromfile(f,'<i4',ni).reshape(-1,3);assert nv==sum(p[0] for p in parts);check(v,t);start=0
 for length,seed,b,h in parts:
  sub=v[start:start+length];start+=length;boxes.append([*sub.min(0),*sub.max(0)])
assert not f.read(1) and len(boxes)==total
photos=(r/'harbour.csv').read_text().splitlines()
for line in photos:
 id,dy,*shift=line.split(',');dx,dz=map(float,shift or (0,0));folder=root/'workshop'/id;d=json.loads((folder/(id+'.gltf')).read_bytes());buf=(folder/d['buffers'][0]['uri']).read_bytes();m=np.array(d['nodes'][0]['matrix']).reshape(4,4).T
 def data(i):
  a=d['accessors'][i];w=d['bufferViews'][a['bufferView']];return np.frombuffer(buf,dtype={5126:'<f4',5123:'<u2',5125:'<u4',5121:'u1'}[a['componentType']],offset=w.get('byteOffset',0)+a.get('byteOffset',0),count=a['count']*(3 if a['type']=='VEC3' else 1))
 for prim in d['meshes'][0]['primitives']:
  v=data(prim['attributes']['POSITION']).reshape(-1,3)@m[:3,:3].T+m[:3,3];v+=[dx,float(dy),dz];check(v,data(prim['indices']).reshape(-1,3))
boxes=np.asarray(boxes);elevated=[]
for i in np.where(boxes[:,1]>5.1)[0]:
 x,y,z,u,h,w=boxes[i];mask=(boxes[:,0]<u)&(boxes[:,3]>x)&(boxes[:,2]<w)&(boxes[:,5]>z)&(boxes[:,1]<y)&(boxes[:,4]>y-.8)
 if not mask.any():elevated.append((int(i),round(float(y),2),round(float(tree.query([(x+u)/2,(w+z)/2])[0]),2)))
rows=np.loadtxt(r/'frontage.csv',delimiter=',');p=rows[:,2:4];dist=tree.query(p)[0];report=dict(models=total+len(photos),photos=len(photos),faces=faces,corridor_hits=len(hits),samples=hits[:6],unsupported_candidates=len(elevated),nearby=[e for e in elevated if e[-1]<85],minimum_detail_distances={int(k):round(float(dist[rows[:,0]==k].min()),3) for k in np.unique(rows[:,0])})
Path('logs/kowloon-audit.json').write_text(json.dumps(report,indent=2));print(str(report)[:550])
