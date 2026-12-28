from pathlib import Path
import json,struct,collections
import shapely as g
from shapely.affinity import translate
from scipy.spatial import ConvexHull
import numpy as np
from scipy.spatial import cKDTree
root=Path(__file__).resolve().parents[1]/'engine/ApexOverflow/assets/models/hongkong'
cache=Path('logs/hk-frontage')
index=json.loads((cache/'all.json').read_text()); track=np.loadtxt(root/'routes/victoria-harbour.path',delimiter=',');tree=cKDTree(track)
records=[item for group in ('chosen','more','west') for item in json.loads((cache/(group+'.json')).read_text())]
photos={r['path'].split('/')[1] for r in records if r['textureBytes'] and r['decodedTextureBytes']<160000000}
photos.update(line.split(',')[0] for line in (root/'workshop/landmarks.csv').read_text().splitlines())
chunks=collections.defaultdict(list);seen=set();missing=[];trim=[];raw=0;used=0;photo=[]

corridor=g.LineString(np.vstack([track,track[0]])).buffer(8.9)
g.prepare(corridor)
adapted=[]
def setback(v,id):
 # Keep every triangle. Fit a single affine transform to the whole building,
 # testing its projected hull against both sides of the closed course.
 xy=v[:,::2].astype(float); center=(xy.min(0)+xy.max(0))*.5
 d,i=tree.query(center)
 if d>np.linalg.norm(xy.max(0)-center)+11:return
 hull=g.MultiPoint(np.unique(xy,axis=0)).convex_hull
 if not corridor.intersects(hull):return
 tangent=track[(i+3)%len(track)]-track[i-3];normal=np.array([tangent[1],-tangent[0]])/np.linalg.norm(tangent)
 if (center-track[i])@normal<0:normal*=-1
 options=[]
 for scale in [1.,.86,.72,.58]:
  pts=g.get_coordinates(hull);pts-=(1-scale)*np.outer((pts-center)@normal,normal)
  for side in [1,-1]:
   for shift in range(0,251,2):
    if options and shift>=min(options)[0]:break
    if not corridor.intersects(g.Polygon(pts+shift*side*normal)):
     options.append((shift+(.28*(1-scale)*np.ptp(xy@normal)),shift*side,scale));break
 if not options:raise ValueError(id)
 _,shift,scale=min(options);v[:,::2]=xy+np.outer(shift-(1-scale)*((xy-center)@normal),normal)
 adapted.append((id,shift,scale))

def arr(doc,buf,i):
 a=doc['accessors'][i];v=doc['bufferViews'][a['bufferView']];assert 'byteStride' not in v
 return np.frombuffer(buf,dtype={5126:'<f4',5123:'<u2',5125:'<u4',5121:'u1'}[a['componentType']],offset=v.get('byteOffset',0)+a.get('byteOffset',0),count=a['count']*(3 if a['type']=='VEC3' else 1))
for k,rows in index.items():
 for n,_,_,_,_,x,z in rows or []:
  id=Path(n).stem;file=cache/k/'geo'/Path(n).name
  if id in seen:continue
  seen.add(id)
  if not file.exists() or not file.with_suffix('.bin').exists():missing.append(id);continue
  doc=json.loads(file.read_bytes());buf=file.with_suffix('.bin').read_bytes();m=doc['nodes'][0]['matrix'];assert m[:12]==[1,0,0,0,0,0,-1,0,0,1,0,0] and len(doc['meshes'])==1
  pos=[];idx=[];off=0
  for p in doc['meshes'][0]['primitives']:
   v=arr(doc,buf,p['attributes']['POSITION']).reshape(-1,3)[:,[0,2,1]].copy();v[:,2]*=-1;v+=[m[12]-835000,m[13],m[14]+819000]
   pos.append(v);idx.append(arr(doc,buf,p['indices']).astype('i4').reshape(-1,3)[:,::-1]+off);off+=len(v)
  v=np.vstack(pos);tri=np.vstack(idx);raw+=len(tri);low=v.min(axis=0);high=v.max(axis=0);dy=4.78-low[1] if low[1]<12 else 0
  v[:,1]+=dy
  if id in photos:
   photo.append(f'{id},{dy:.4f}');continue
  setback(v,id)
  used+=len(tri);chunks[(x//200,z//200)].append((v,tri,int(id[1:11])%65521))
# Support elevated components which lost their original terrain or podium.
parts=[p for group in chunks.values() for p in group]
boxes=np.array([[*v.min(0),*v.max(0)] for v,_,_ in parts]);supported=0
for group in chunks.values():
 for j,(v,t,seed) in enumerate(group):
  x,b,z=v.min(0);u,h,w=v.max(0)
  if b<5.1:continue
  mask=(boxes[:,0]<u)&(boxes[:,3]>x)&(boxes[:,2]<w)&(boxes[:,5]>z)&(boxes[:,1]<b)&(boxes[:,4]>b-.8)
  if mask.any():continue
  base=g.MultiPoint(v[v[:,1]<b+2.5,::2]).convex_hull
  if base.area<2:base=g.MultiPoint(v[:,::2]).convex_hull
  if base.area<.01:continue
  ring=g.get_coordinates(base.simplify(.12))[:-1];ring=ring*.97+ring.mean(0)*.03
  n=len(ring);k=len(v);a=np.arange(n)+k;c=np.roll(a,-1)
  t=np.vstack([t,np.c_[a,c,c+n],np.c_[a,c+n,a+n]])
  v=np.vstack([v,*[np.c_[ring[:,0],np.full(n,y),ring[:,1]] for y in (4.76,b+.15)]])
  group[j]=(v,t,seed);supported+=1
print('adapted',len(adapted),'largest',sorted(adapted,key=lambda a:-abs(a[1]))[:6],'supported',supported,flush=True)
print('unique' ,len(seen),'missing',len(missing),'photos',len(photo),'chunks',len(chunks),'raw',raw,'used',used,'trimmed',len(trim),'excluded',sum(not n for _,_,n in trim),flush=True)
(cache/'audit.json').write_text(json.dumps(dict(adapted=adapted,supported=supported,missing=missing,trimmed=trim,official=len(seen),photos=len(photo),triangles=raw)))
if missing:raise SystemExit(1)
out=cache/'bake';out.mkdir(exist_ok=True)
(out/'harbour.csv').write_text(chr(10).join(photo)+chr(10),encoding='ascii')
with (out/'kowloon.bin').open('wb') as f:
 f.write(b'KHK2'+struct.pack('<ii',len(chunks),sum(map(len,chunks.values()))))
 for group in chunks.values():
  vs=[];ts=[];off=0
  f.write(struct.pack('<i',len(group)))
  for v,t,seed in group:
   f.write(struct.pack('<iiff',len(v),seed,float(v[:,1].min()),float(v[:,1].max())))
   vs.append(v);ts.append(t+off);off+=len(v)
  v=np.vstack(vs);t=np.vstack(ts);f.write(struct.pack('<ii',len(v),t.size));v.astype('<f4').tofile(f);t.astype('<i4').tofile(f)
