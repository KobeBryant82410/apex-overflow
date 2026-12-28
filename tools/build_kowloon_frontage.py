"""Bake actual wall planes, ground uses and clear sites for the Kowloon circuit."""
import numpy as np, shapely as g, struct, json
from pathlib import Path
from scipy.spatial import cKDTree
root=Path(__file__).resolve().parents[1]/'engine/ApexOverflow/assets/models/hongkong'
r=root/'routes';route=np.loadtxt(r/'victoria-harbour.path',delimiter=',');tree=cKDTree(route)
f=(root/'workshop/district.bin').open('rb');f.read(4)
def read(fmt):return struct.unpack('<'+fmt,f.read(struct.calcsize('<'+fmt)))
def count():return read('i')[0]
def pts(n):return np.fromfile(f,'<f4',n*2).reshape(-1,2)
for _ in range(count()):f.seek(read('ffBBH')[-1]*8,1)
sea,land,park=[pts(count()*3).reshape(-1,3,2) for _ in range(3)]
for _ in range(count()):pts(read('H')[0])
roads=[]
for _ in range(count()):
 w,n=read('fH');p=pts(n)
 if n>=2:roads.append(g.LineString(p).buffer(w*.50))
sea=g.union_all(g.polygons(sea));parks=g.union_all(g.polygons(park));g.prepare(sea);g.prepare(parks)
foot=[];walls=[];f=(r/'kowloon.bin').open('rb');assert f.read(4)==b'KHK2';nc,nb=read('ii')
for cell in range(nc):
 parts=[read('iiff') for _ in range(count())];nv,ni=read('ii');v=np.fromfile(f,'<f4',nv*3).reshape(-1,3);ix=np.fromfile(f,'<i4',ni).reshape(-1,3);off=0
 for n,seed,b,h in parts:
  p=v[off:off+n,::2];off+=n
  if b<14:foot.append(g.MultiPoint(p).convex_hull)
 if tree.query(v[:,::2].mean(0))[0]>320:continue
 a=v[ix];lo=a[:,:,1].min(1);hi=a[:,:,1].max(1);a=a[(lo<26)&(hi>7)&(hi-lo>1.9)]
 if not len(a):continue
 normals=np.cross(a[:,1]-a[:,0],a[:,2]-a[:,0]);length=np.linalg.norm(normals,axis=1);a=a[(length>5)&(abs(normals[:,1])<length*.025)]
 if not len(a):continue
 d,st=tree.query(a.mean(1)[:,::2]);a=a[(d>8.4)&(d<54)]
 for tri in a:
  verts=tri[:,::2];u,vv=max([(0,1),(0,2),(1,2)],key=lambda ij:np.linalg.norm(verts[ij[0]]-verts[ij[1]]));start,end=verts[u],verts[vv];span=np.linalg.norm(end-start)
  if span<2.2:continue
  t=(end-start)/span;norm=np.array([-t[1],t[0]]);center=(start+end)/2;dist,j=tree.query(center)
  if np.dot(route[j]-center,norm)<0:norm=-norm
  if np.dot(route[j]-center,norm)<dist*.6:continue
  lo,hi=tri[:,1].min(),tri[:,1].max();floor=max(0,round((lo-4.78)/3.2));
  for k in range(floor,min(7,round((hi-4.78)/3.2))):
   y=6.42+3.2*k
   if not lo-.1<y<hi:continue
   for i in range(int(span/2.18)):
    p=start+(i+.5)*t*span/int(span/2.18);dd,ss=tree.query(p)
    if dd<8.5 or dd>41 or (ss*2<1100 or ss*2>9640):continue
    walls.append((dd,ss*2,*p,y,*norm,k))
seen=set();chosen=[]
for d,s,x,z,y,nx,nz,k in sorted(walls):
 key=(round(x/1.85),round(z/1.85),k)
 if any((key[0]+i,key[1]+j,k) in seen for i,j in [(0,0),(0,1),(0,-1),(-1,0),(1,0)]):continue
 seen.add(key);chosen.append((0,s,x,z,y,nx,nz,k))
for row in (r/'harbour.csv').read_text().splitlines():
 id=row.split(',')[0];doc=json.loads((root/'workshop'/id/(id+'.gltf')).read_bytes());m=np.array(doc['nodes'][0]['matrix']).reshape(4,4).T
 for prim in doc['meshes'][0]['primitives']:
  ac=doc['accessors'][prim['attributes']['POSITION']];p=np.array([ac['min'],ac['max']])@m[:3,:3].T+m[:3,3];foot.append(g.box(*p[:,::2].min(0),*p[:,::2].max(0)))
# Derive pedestrian space from the same surveyed coastline, park boundaries,
# building footprints and carriageways used in the scene. No invented buildings.
loop=g.LineString(np.vstack([route,route[0]])).simplify(.08)
zone=loop.buffer(155); keep=loop.buffer(8.2)
def local(items):return g.union_all([p for p in items if p.intersects(zone)],grid_size=.04).buffer(.22)
blocks=local(foot);traffic=local(roads)
land=zone.difference(g.union_all([sea,keep,traffic,blocks])).buffer(0)
waterfront=land.intersection(sea.buffer(17)).buffer(0)
walk=land.intersection(traffic.buffer(3.2).union(blocks.buffer(2.8))).difference(waterfront)
garden=land.intersection(parks).difference(walk.union(waterfront))
paths=garden.intersection(parks.boundary.buffer(3.5))
forecourt=land.difference(g.union_all([waterfront,walk,paths,garden])).buffer(0)
with (r/'pavement.bin').open('wb') as out:
 for area in (waterfront,walk,paths,forecourt):
  tris=g.get_parts(g.constrained_delaunay_triangles(area.simplify(.12)))
  pts=g.get_coordinates(tris).reshape(-1,4,2)[:,:3,:]
  out.write(struct.pack('<i',len(pts)));pts.astype('<f4').tofile(out)
  print('surface',round(area.area),'m2',len(pts),flush=True)
sites=[]
for area,kind in [(waterfront,2),(paths,3),(forecourt,4)]:
 safe=area.buffer(-.86);g.prepare(safe)
 for line in g.get_parts(area.boundary):
  if line.length<25:continue
  for d in np.arange(6,line.length-5,16):
   q=np.array(line.interpolate(d).coords[0]);t=np.array(line.interpolate(d+2).coords[0])-line.interpolate(d-2).coords[0];t/=max(np.linalg.norm(t),1e-6)
   for n in [np.array([t[1],-t[0]]),np.array([-t[1],t[0]])]:
    p=q+n*1.98
    if not safe.contains(g.LineString([p-2.5*t,p+2.5*t])):continue
    if any(np.linalg.norm(p-row[2:4])<13 for row in sites):continue
    dd,j=tree.query(p)
    if dd<10:continue
    sites.append((kind,j*2,*p,4.97,*n,dd));break
print('frontage',len(chosen),'public sites',len(sites));np.savetxt(r/'frontage.csv',sorted(chosen+sites,key=lambda t:t[1]),delimiter=',',fmt='%.4f')
