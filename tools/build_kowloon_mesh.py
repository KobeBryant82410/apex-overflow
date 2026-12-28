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
existing=[]
for line in (root/'routes/harbour.csv').read_text().splitlines():
 if line:existing.append(line.split(','))
curated={row[0]:float(row[1]) for row in existing}
photos={r['path'].split('/')[1] for r in records if r['textureBytes'] and r['decodedTextureBytes']<160000000}
photos.update(row[0] for row in existing)
photos.update(line.split(',')[0] for line in (root/'workshop/landmarks.csv').read_text().splitlines())
# Surveyed textured buildings that touch the game's adapted race corridor.
# The mesh is kept at full original scale and only translated as one coherent
# piece (the podium and its three towers share the same offset). Runtime reads
# these X/Z offsets from harbour.csv alongside the vertical grounding offset.
photo_offsets={
    'B372971820202063A0':(-0.4116,-3.9788),
    'B373501806902063A0':(-16.8350,39.5674),
    'B373391811001063A0':(-16.8350,39.5674),
    'B373451809001063A0':(-16.8350,39.5674),
    'B373521807101063A0':(-16.8350,39.5674),
    'B375041806302063A0':(4.5718,-2.0244),
}
# These surveyed structures are broad podium shells, not repetitive residential
# towers. Keep their sculpted geometry, but tell the facade shader not to stamp
# invented window grids over ramps, bowls, roofs or organic wall surfaces.
sculptural={'B346911834502063A0','B368441814902063A0','B365561835502063A0'}
chunks=collections.defaultdict(list);seen=set();missing=[];trim=[];raw=0;used=0;photo=[];photo_ids=set()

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
   if id in curated:dy=curated[id]
   dx,dz=photo_offsets.get(id,(0.0,0.0))
   photo.append(f'{id},{dy:.4f},{dx:.4f},{dz:.4f}');photo_ids.add(id);continue
  setback(v,id)
  used+=len(tri)
  raw_seed=int(id[1:11])%65521
  # Positive values keep the generic HK facade families. Negative values carry
  # a protected style id plus the deterministic seed without changing KHK2.
  packed_seed=raw_seed if id not in sculptural else -(2*65521+raw_seed+1)
  chunks[(x//200,z//200)].append((v,tri,packed_seed))
# Keep explicitly curated textured models whose geometry predates the current
# partial cache index (they still have a complete runtime glTF folder).
for row in existing:
 if row[0] not in photo_ids and row[0] in photos:
  dx=row[2] if len(row)>2 else '0.0000';dz=row[3] if len(row)>3 else '0.0000'
  photo.append(f'{row[0]},{float(row[1]):.4f},{float(dx):.4f},{float(dz):.4f}');photo_ids.add(row[0])
# Support elevated components which lost their original terrain or podium.
# AABB overlap was too optimistic: it let towers rest on empty corners of a
# neighbouring mesh. Verify the actual contact footprint, process from lower
# components upward, and build a real ground-to-contact podium only when no
# already-grounded lower component carries at least 28% of the footprint (or
# contains its representative point).
locations=[];parts=[]
for group in chunks.values():
 for j,p in enumerate(group):locations.append((group,j));parts.append(p)
boxes=np.array([[*v.min(0),*v.max(0)] for v,_,_ in parts])
supported=0
def part_hull(i,ceiling=None):
 v=parts[i][0];p=v[v[:,1]<=ceiling] if ceiling is not None else v
 if len(p)<3:p=v
 xy=np.unique(p[:,::2].astype(float),axis=0)
 if len(xy)<3:return None
 try:return g.Polygon(xy[ConvexHull(xy).vertices]).buffer(0)
 except Exception:return None
full_cache={};contact_cache={}
def full_hull(i):
 if i not in full_cache:full_cache[i]=part_hull(i)
 return full_cache[i]
def contact_hull(i,ceiling):
 key=(i,int(np.ceil(ceiling*2)))
 if key not in contact_cache:contact_cache[key]=part_hull(i,key[1]*.5)
 return contact_cache[key]
grounded=np.zeros(len(parts),bool);order=np.argsort(boxes[:,1])
for i in order:
 b=float(boxes[i,1]);top=float(boxes[i,4])
 if b<5.1:grounded[i]=True;continue
 v,tri,seed=parts[i];band=b+max(.5,min(2.5,(top-b)*.18));base=part_hull(i,band)
 if base is None or base.area<.05:grounded[i]=True;continue
 x0,_,z0=boxes[i,0],boxes[i,1],boxes[i,2];x1,z1=boxes[i,3],boxes[i,5]
 mask=(boxes[:,0]<x1-.08)&(boxes[:,3]>x0+.08)&(boxes[:,2]<z1-.08)&(boxes[:,5]>z0+.08)&(boxes[:,1]<b-.08)&(boxes[:,4]>b-.45)&grounded
 mask[i]=False;carried=False;probe=base.representative_point()
 for j in np.flatnonzero(mask):
  carrier=contact_hull(j,b+1.25)
  if carrier is None or not carrier.intersects(base):continue
  if carrier.buffer(.06).contains(probe) or base.intersection(carrier).area>=max(.28*base.area,.35):
   carried=True;break
 if carried:grounded[i]=True;continue
 ring=g.get_coordinates(base.simplify(.12))[:-1]
 if len(ring)<3:ring=g.get_coordinates(base)[:-1]
 ring=ring*.97+ring.mean(0)*.03;n=len(ring);k=len(v);a=np.arange(n)+k;c=np.roll(a,-1)
 tri=np.vstack([tri,np.c_[a,c,c+n],np.c_[a,c+n,a+n]])
 v=np.vstack([v,*[np.c_[ring[:,0],np.full(n,y),ring[:,1]] for y in (4.76,b+.15)]])
 group,j=locations[i];group[j]=(v,tri,seed);parts[i]=(v,tri,seed);boxes[i,1]=4.76;full_cache.pop(i,None);grounded[i]=True;supported+=1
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
