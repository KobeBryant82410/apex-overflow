"""Bake actual wall planes, ground uses and clear sites for the Kowloon circuit."""
import numpy as np, shapely as g, struct, json
from pathlib import Path
from scipy.spatial import cKDTree, ConvexHull
root=Path(__file__).resolve().parents[4]/'engine/assets/models/hongkong'
import sys
central = '--central-b' in sys.argv
if central:
 sys.path.insert(0,str(Path(__file__).resolve().parents[1]/'route'))
 from central_b import stage as root, prep
r=root/'routes'
route=np.loadtxt(prep/'central-b-xy.csv' if central else r/'victoria-harbour.path',delimiter=',')
tree=cKDTree(route)
loop=g.LineString(np.vstack([route,route[0]])).simplify(.08);zone=loop.buffer(155);g.prepare(zone);zb=zone.bounds
def footprint(p):
 q=np.unique(p,axis=0)
 if len(q)<3:return g.MultiPoint(q).convex_hull
 try:return g.Polygon(q[ConvexHull(q).vertices]).buffer(0)
 except Exception:return g.MultiPoint(q).convex_hull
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
seed_trees=pts(count());seed_tree=cKDTree(seed_trees)
sea=g.union_all(g.polygons(sea));parks=g.union_all(g.polygons(park));g.prepare(sea);g.prepare(parks)
foot=[];wall_parts=[];f=(r/'kowloon.bin').open('rb');assert f.read(4)==b'KHK2';nc,nb=read('ii')
for cell in range(nc):
 parts=[read('iiff') for _ in range(count())];nv,ni=read('ii');v=np.fromfile(f,'<f4',nv*3).reshape(-1,3);ix=np.fromfile(f,'<i4',ni).reshape(-1,3);off=0
 for n,seed,b,h in parts:
  p=v[off:off+n,::2];off+=n
  if b<14 and p[:,0].max()>=zb[0] and p[:,0].min()<=zb[2] and p[:,1].max()>=zb[1] and p[:,1].min()<=zb[3]:foot.append(footprint(p))
  if seed<0:continue
 if tree.query(v[:,::2].mean(0))[0]>320:continue
 a=v[ix];lo=a[:,:,1].min(1);hi=a[:,:,1].max(1);a=a[(lo<26)&(hi>7)&(hi-lo>1.9)]
 if not len(a):continue
 normals=np.cross(a[:,1]-a[:,0],a[:,2]-a[:,0]);length=np.linalg.norm(normals,axis=1);a=a[(length>5)&(abs(normals[:,1])<length*.025)]
 if not len(a):continue
 d,st=tree.query(a.mean(1)[:,::2]);a=a[(d>8.4)&(d<54)]
 if not len(a):continue
 lo=a[:,:,1].min(1);hi=a[:,:,1].max(1)
 verts=a[:,:,::2];e01=np.linalg.norm(verts[:,1]-verts[:,0],axis=1);e02=np.linalg.norm(verts[:,2]-verts[:,0],axis=1);e12=np.linalg.norm(verts[:,2]-verts[:,1],axis=1)
 best=np.argmax(np.column_stack([e01,e02,e12]),axis=1);iu=np.choose(best,[0,0,1]);iv=np.choose(best,[1,2,2]);rows=np.arange(len(a))
 start=verts[rows,iu];end=verts[rows,iv];span=np.linalg.norm(end-start,axis=1);safe_span=np.maximum(span,1e-6);t=(end-start)/safe_span[:,None]
 norm=np.column_stack([-t[:,1],t[:,0]]);center=(start+end)*.5;dist,j=tree.query(center);toward=route[j]-center;dots=np.einsum('ij,ij->i',toward,norm);sign=np.where(dots<0,-1.,1.);norm*=sign[:,None];dots*=sign
 good=(span>=2.2)&(dots>dist*.6);lo=lo[good];hi=hi[good];start=start[good];t=t[good];span=span[good];norm=norm[good];dist=dist[good];seg_s=j[good]*2
 if not len(start):continue
 floors=np.maximum(0,np.round((lo-4.78)/3.2).astype(int));tops=np.minimum(7,np.round((hi-4.78)/3.2).astype(int))
 for k in range(7):
  y=6.42+3.2*k;sel=(floors<=k)&(k<tops)&(lo-.1<y)&(y<hi)&(dist>7.5)&(dist<52)&((seg_s>1000)&(seg_s<9740)|central);counts=np.floor(span[sel]/2.18).astype(int)
  if not len(counts) or not counts.any():continue
  keep_rows=counts>0;st=start[sel][keep_rows];tt=t[sel][keep_rows];sspan=span[sel][keep_rows];nn=norm[sel][keep_rows];counts=counts[keep_rows];total=int(counts.sum())
  rep=np.repeat(np.arange(len(counts)),counts);offsets=np.concatenate([(np.arange(c)+.5)/c for c in counts])*sspan[rep]
  pts=st[rep]+offsets[:,None]*tt[rep];dd,si=tree.query(pts);proj=si*2
  keep=(dd>=8.5)&(dd<=41)&((proj>=1100)&(proj<=9640)|central);nkeep=int(keep.sum())
  if not nkeep:continue
  arr=np.column_stack([dd[keep],proj[keep],pts[keep,0],pts[keep,1],np.full(nkeep,y),nn[rep[keep],0],nn[rep[keep],1],np.full(nkeep,k)]).astype('f4')
  # Collapse overlapping surveyed triangles before they leave the cell. One
  # nearest wall panel per 1.85 m bay/floor is all the frontage builder needs.
  key=(np.rint(arr[:,2].astype('f8')/1.85).astype('i8')+100000)*2000000+np.rint(arr[:,3].astype('f8')/1.85).astype('i8')+100000
  order=np.lexsort((arr[:,0],key));sk=key[order];first=np.r_[True,sk[1:]!=sk[:-1]]
  wall_parts.append(arr[order][first])
walls=np.vstack(wall_parts) if wall_parts else np.empty((0,8),'f4')
print('wall candidates',len(walls),flush=True)
if len(walls):
 key=((np.rint(walls[:,2].astype('f8')/1.85).astype('i8')+100000)*2000000+np.rint(walls[:,3].astype('f8')/1.85).astype('i8')+100000)*8+walls[:,7].astype('i8')
 order=np.lexsort((walls[:,0],key));walls=walls[order];sk=key[order];walls=walls[np.r_[True,sk[1:]!=sk[:-1]]]
seen=set();chosen=[]
order=np.lexsort([walls[:,i] for i in range(7,-1,-1)]) if len(walls) else []
for d,s,x,z,y,nx,nz,k in walls[order]:
 key=(round(x/1.85),round(z/1.85),k)
 if any((key[0]+i,key[1]+j,k) in seen for i,j in [(0,0),(0,1),(0,-1),(-1,0),(1,0)]):continue
 seen.add(key);chosen.append((0,s,x,z,y,nx,nz,k))
for row in (r/'harbour.csv').read_text().splitlines():
 fields=row.split(',');id=fields[0]
 dx=float(fields[2]) if len(fields)>2 else 0.0;dz=float(fields[3]) if len(fields)>3 else 0.0
 doc=json.loads((root/'workshop'/id/(id+'.gltf')).read_bytes());m=np.array(doc['nodes'][0]['matrix']).reshape(4,4).T
 m[0,3]+=dx;m[2,3]+=dz
 for prim in doc['meshes'][0]['primitives']:
  ac=doc['accessors'][prim['attributes']['POSITION']];p=np.array([ac['min'],ac['max']])@m[:3,:3].T+m[:3,3];foot.append(g.box(*p[:,::2].min(0),*p[:,::2].max(0)))
print('footprints',len(foot),'chosen walls',len(chosen),flush=True)
# Derive pedestrian space from the same surveyed coastline, park boundaries,
# building footprints and carriageways used in the scene. No invented buildings.
keep=loop.buffer(8.2)
if central:
 widths=np.loadtxt(r/'night-road.csv',delimiter=',')[:,1]
 keep=g.union_all(g.buffer(g.points(route),np.maximum(8.2,widths+1.6)))
def local(items):return g.union_all([p for p in items if p.intersects(zone)],grid_size=.04).buffer(.22)
blocks=local(foot);traffic=local(roads)
land=zone.difference(g.union_all([sea,keep,traffic,blocks])).buffer(0)
waterfront=land.intersection(sea.buffer(17)).buffer(0)
walk=land.intersection(traffic.buffer(3.2).union(blocks.buffer(2.8))).difference(waterfront)
garden=land.intersection(parks).difference(walk.union(waterfront))
paths=garden.intersection(parks.boundary.buffer(3.5))
forecourt=land.difference(g.union_all([waterfront,walk,paths,garden])).buffer(0)
# Shapely 2.0 has unconstrained Delaunay but no polygon-constrained variant.
# Densify the exact boundaries, triangulate their vertices, then keep only
# triangles whose barycentric sample grid lies inside the surveyed surface.
# This still emits a compact true triangle mesh and avoids adding a new native
# dependency just to triangulate four flat pavement layers.
weights=np.array([(i/3,j/3,1-i/3-j/3) for i in range(4) for j in range(4-i)],'f4')
def triangulate(area):
 geom=g.segmentize(area.simplify(.18).buffer(0),2.2);g.prepare(geom)
 raw=g.get_coordinates(g.delaunay_triangles(geom)).reshape(-1,4,2)[:,:3,:]
 if not len(raw):return np.empty((0,3,2),'f4')
 d1=raw[:,1]-raw[:,0];d2=raw[:,2]-raw[:,0];a=np.abs(d1[:,0]*d2[:,1]-d1[:,1]*d2[:,0])*.5
 samples=np.einsum('wk,tkc->twc',weights,raw)
 ok=g.covers(geom,g.points(samples.reshape(-1,2))).reshape(len(raw),len(weights)).all(1)&(a>.015)
 return raw[ok].astype('f4')
with (r/'pavement.bin').open('wb') as out:
 for area in (waterfront,walk,paths,garden,forecourt):
  pts=triangulate(area)
  out.write(struct.pack('<i',len(pts)));pts.astype('<f4').tofile(out)
  print('surface',round(area.area),'m2',len(pts),flush=True)
sites=[];site_cells={}
for area,kind in [(waterfront,2),(paths,3),(forecourt,4)]:
 safe=area.buffer(-.86);g.prepare(safe)
 for line in g.get_parts(area.boundary):
  if line.length<25:continue
  for d in np.arange(6,line.length-5,16):
   q=np.array(line.interpolate(d).coords[0]);t=np.array(line.interpolate(d+2).coords[0])-line.interpolate(d-2).coords[0];t/=max(np.linalg.norm(t),1e-6)
   for n in [np.array([t[1],-t[0]]),np.array([-t[1],t[0]])]:
    p=q+n*1.98
    if not safe.contains(g.LineString([p-2.5*t,p+2.5*t])):continue
    cx,cz=np.floor(p/13).astype(int)
    if any(np.linalg.norm(p-other)<13 for x in range(cx-1,cx+2) for z in range(cz-1,cz+2) for other in site_cells.get((x,z),())):continue
    dd,j=tree.query(p)
    if dd<10:continue
    site_cells.setdefault((cx,cz),[]).append(p)
    sites.append((kind,j*2,*p,4.97,*n,dd));break
print('frontage',len(chosen),'public sites',len(sites));np.savetxt(r/'frontage.csv',sorted(chosen+sites,key=lambda t:t[1]),delimiter=',',fmt='%.4f')

# High-density, genuinely walkable urban forestry. Trees are sampled only on
# surveyed pedestrian land, never in the sea, building footprints, carriageways
# or on public seating sites. The loop follows Hong Kong's tight sidewalk rows
# plus wider tree avenues and pocket-garden groves at plazas and the promenade.
closed=np.vstack([route,route[0]])
arc=np.r_[0,np.cumsum(np.linalg.norm(np.diff(closed,axis=0),axis=1))]
loop_length=float(arc[-1])
def along(s):
 s=s%loop_length;i=int(np.searchsorted(arc,s,side='right')-1);f=(s-arc[i])/max(arc[i+1]-arc[i],1e-7)
 return closed[i]*(1-f)+closed[i+1]*f
def tangent_at(s):
 return along(s+.8)-along(s-.8)
noise=lambda i,k:np.sin(i*12.9898+k*78.233)*43758.5453%1.0
reserved=np.asarray([(row[2],row[3]) for row in chosen+sites],float).reshape(-1,2)
safe_plant=g.union_all([waterfront,walk,paths,forecourt,garden]).buffer(-.72)
g.prepare(safe_plant)
wide_plant=g.union_all([waterfront,forecourt,garden,paths]).buffer(-1.05)
g.prepare(wide_plant)
garden_safe=garden.buffer(-1.35)
g.prepare(garden_safe)
tree_anchors=[]
anchor_cells={}
def near_anchor(p,radius):
 cx=int(np.floor(p[0]/5.8));cz=int(np.floor(p[1]/5.8))
 for ix in (cx-1,cx,cx+1):
  for iz in (cz-1,cz,cz+1):
   for q in anchor_cells.get((ix,iz),()):
    if np.linalg.norm(p-q)<radius:return True
 return False
def add_anchor(p):
 anchor_cells.setdefault((int(np.floor(p[0]/5.8)),int(np.floor(p[1]/5.8))),[]).append(p)
def offer(s,side,offset,tall=False,require_wide=False):
 i=len(tree_anchors);s=(s+(noise(i,1)-.5)*1.15)%loop_length
 c=along(s);t=tangent_at(s);t/=max(np.linalg.norm(t),1e-6);n=np.array([t[1],-t[0]])*side
 off=offset+(noise(i,2)-.5)*.42;p=c+n*off
 if not g.contains(safe_plant,g.Point(p)):return False
 # safe_plant is already cut back from carriageways, sea and surveyed
 # building footprints. Wide roads in West Kowloon and Kowloon East push
 # the real sidewalk 15-30 m from the racing line, so a fixed 10.7 m cap
 # wrongly left long bare walls beside those roads.
 if require_wide and not g.contains(wide_plant,g.Point(p)):return False
 dd=float(tree.query(p)[0])
 if dd<8.75 or dd>86:return False
 if float(seed_tree.query(p)[0])<3.25:return False
 if len(reserved) and np.min(np.linalg.norm(reserved-p,axis=1))<3.1:return False
 if near_anchor(p,4.85):return False
 height=(8.0 if tall else 7.0)+noise(i,3)*1.15
 spread=.82+noise(i,4)*.15
 tree_anchors.append((float(p[0]),float(p[1]),height,spread,float(s),offset,1 if tall else 0))
 add_anchor(p)
 return True
def offer_any(s,side,offsets,tall=False,require_wide=False):
 for offset in offsets:
  if offer(s,side,offset,tall,require_wide):return True
 return False
def project_side(points):
 # Project surveyed points back onto the circuit and split them by which
 # sidewalk they occupy. Coverage has to be measured per side: a dense
 # promenade row cannot hide an empty row against the opposite wall.
 d,idx=tree.query(points)
 tangent=route[np.minimum(idx+1,len(route)-1)]-route[np.maximum(idx-1,0)]
 rel=points-route[idx]
 cross=tangent[:,0]*rel[:,1]-tangent[:,1]*rel[:,0]
 return arc[idx],np.where(cross>=0,1,-1),d
# Primary street rows. 7.8 m per side with a half-step stagger produces
# continuous Hong Kong-style sidewalk canopies where surveyed pedestrian
# land exists, including the wide West Kowloon boulevards whose footways sit
# well beyond the usual 10 m offset.
PRIMARY_OFFSETS=(9.7,10.4,11.3,12.4,13.7,15.2,16.9,18.8,20.9,23.2,25.7,28.4,31.3,34.0)
for i,s in enumerate(np.arange(0,loop_length,7.8)):
 offer_any(s+0.0,-1,PRIMARY_OFFSETS)
 offer_any(s+3.9,1,PRIMARY_OFFSETS)
# Second rows and active frontage groves on broad footways, forecourts and
# harbourfront promenades. These use real paved/garden land, never carriageway.
AVENUE_OFFSETS=(13.0,14.5,16.2,18.2,20.4,22.8,25.4,28.2,31.0)
for i,s in enumerate(np.arange(1.1,loop_length,10.8)):
 offer_any(s,-1,AVENUE_OFFSETS,True,True)
 offer_any(s+5.4,1,AVENUE_OFFSETS,True,True)
# Waterfront / forecourt avenues and plaza canopy groves.
for i,s in enumerate(np.arange(3.1,loop_length,11.6)):
 for side in (-1,1):
  offer_any(s+side*2.9,side,(15.6,17.2,19.0,21.0,23.4,26.0,29.0),True,True)
  if i%2==0:offer_any(s+side*2.9+5.8,side,(20.5,22.5,24.5,27.0,30.0),True,True)
# Fill genuine roadside holes left by benches, lamp clusters, driveways and
# irregular footprints. Existing surveyed seed trees count as coverage on
# the side where they actually stand.
seed_keep=((seed_trees[:,0]>=-1200)&(seed_trees[:,0]<=2650)&
           (seed_trees[:,1]>=-250)&(seed_trees[:,1]<=2000))
seed_s,seed_side,seed_d=project_side(seed_trees[seed_keep])
seed_s=seed_s[(seed_d>=8.75)&(seed_d<=34)]
seed_side=seed_side[(seed_d>=8.75)&(seed_d<=34)]
for _ in range(2):
 before=len(tree_anchors)
 if tree_anchors:
  a_pos=np.asarray([(row[0],row[1]) for row in tree_anchors])
  a_s,a_side,a_d=project_side(a_pos)
 else:
  a_s=np.empty(0);a_side=np.empty(0)
 for side in (-1,1):
  vals=np.sort(np.r_[seed_s[seed_side==side],a_s[a_side==side]]%loop_length)
  if not len(vals):continue
  gaps=np.diff(np.r_[vals,vals[0]+loop_length])
  for idx,width in enumerate(gaps):
   # 30 m is the threshold between a leafy avenue and a visibly bare wall.
   if width<27 or width>175:continue
   # Sample along the whole open interval, not just its midpoint: junctions
   # often have a planted pocket at one end and a hard-building gap at the
   # midpoint. Trying several safe offsets keeps real planting pockets green
   # without ever touching carriageway or building footprints.
   fractions=(.5,) if width<38 else ((.33,.66) if width<66 else (.12,.25,.38,.5,.62,.75,.88))
   for frac in fractions:
    mid=(vals[idx]+width*frac)%loop_length
    offer_any(mid,side,PRIMARY_OFFSETS,True)
 if len(tree_anchors)==before:break
# Pocket gardens and park compartments: staggered planting grid, not lawn.
ys=np.arange(-20,1910,7.6)
xs=np.arange(-60,2580,7.6)
gi=0
garden_start=len(tree_anchors)
GARDEN_EXTRA=420
for row,y in enumerate(ys):
 for col,x in enumerate(xs):
  gi+=1
  if noise(gi,9)<.30:continue
  p=np.array([x+(noise(gi,7)-.5)*2.6+(row%2)*3.8,y+(noise(gi,8)-.5)*2.6])
  if not g.contains(garden_safe,g.Point(p)):continue
  dd=float(tree.query(p)[0])
  if dd<9.0 or dd>95:continue
  if float(seed_tree.query(p)[0])<3.25:continue
  if len(reserved) and np.min(np.linalg.norm(reserved-p,axis=1))<3.1:continue
  if near_anchor(p,5.0):continue
  height=7.3+noise(gi,3)*1.65;spread=.84+noise(gi,4)*.14
  tree_anchors.append((float(p[0]),float(p[1]),height,spread,float(arc[tree.query(p)[1]]),float(np.linalg.norm(p-route[tree.query(p)[1]])),1))
  add_anchor(p)
  if len(tree_anchors)>=garden_start+GARDEN_EXTRA:break
 if len(tree_anchors)>=garden_start+GARDEN_EXTRA:break
# Fields: x,z,height,spread,route_s,offset_large_priority. Keep deterministic order.
np.savetxt(r/'trees.csv',tree_anchors,delimiter=',',fmt='%.4f')
print('tree anchors',len(tree_anchors),flush=True)
