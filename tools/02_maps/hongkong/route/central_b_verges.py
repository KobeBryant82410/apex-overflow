"""Audit both verges against actual TD pavement, visible HKD1 and survey footprints."""
from pathlib import Path
import numpy as np, shapely as g, struct, json
from scipy.spatial import cKDTree
prep=Path('logs/hk-landmark-prep');r=prep/'central-b/assets/models/hongkong/routes'
xy=np.loadtxt(prep/'central-b-xy.csv',delimiter=',');n=len(xy)
s,w,_=np.loadtxt(r/'night-road.csv',delimiter=',').T
route=cKDTree(xy);tan=np.roll(xy,-1,0)-np.roll(xy,1,0);tan/=np.linalg.norm(tan,axis=1)[:,None]
side=tan[:,::-1]*[1,-1]
level=np.ones(n,bool)
for a,b in np.loadtxt(r/'central-structures.csv',delimiter=',',usecols=(0,1)):level&=(s<a-8)|(s>b+8)
mask=bytearray((r/'district-visible.bin').read_bytes());build=[];removed=0
with (r/'night-district.bin').open('rb') as f:
    f.read(8)
    for i in range(len(mask)):
        k=struct.unpack('<ffBBH',f.read(12))[-1];pts=np.fromfile(f,'<f4',k*2).reshape(-1,2)
        if not mask[i] or route.query(pts[0])[0]>300:continue
        p=g.Polygon(pts).buffer(0)
        if p.is_empty:continue
        idx=route.query_ball_point(p.centroid.coords[0],max(np.ptp(pts,0))+16)
        if idx and (g.distance(p,g.points(xy[idx]))<w[idx]+1.2).any():mask[i]=0;removed+=1
        else:build.append(p)
    sea=g.STRtree(g.polygons(np.fromfile(f,'<f4',6*struct.unpack('<i',f.read(4))[0]).reshape(-1,3,2)))
(r/'street-visible.bin').write_bytes(mask)
with (r/'kowloon.bin').open('rb') as f:
    _,nc,nb=struct.unpack('<4sii',f.read(12))
    for _ in range(nc):
        parts=[struct.unpack('<iiff',f.read(16)) for j in range(struct.unpack('<i',f.read(4))[0])]
        nv,ni=struct.unpack('<ii',f.read(8));v=np.fromfile(f,'<f4',nv*3).reshape(-1,3);f.seek(ni*4,1);off=0
        for count,seed,b,h in parts:
            pts=v[off:off+count,::2];off+=count
            if b<20 and route.query(pts[0])[0]<210:build.append(g.MultiPoint(pts).convex_hull)
for rec in json.loads((prep/'download_manifest.json').read_bytes())['models']:
    x,y,z,X,Y,Z=rec['local_bounds'];build.append(g.box(x,z,X,Z))
blocks=g.STRtree(build)
roads=g.STRtree([g.LineString(a[6]) for a in json.loads((prep/'route_proposals/road_extract.json').read_bytes())['records'] if int(a[4])==0])
with (r/'pavement.bin').open('rb') as f:
    layers=[g.STRtree(g.polygons(np.fromfile(f,'<f4',6*struct.unpack('<i',f.read(4))[0]).reshape(-1,3,2))) for _ in range(5)]
# Continuous stone apron from kerb to surveyed sidewalk. Exclude sea, roads, buildings, gardens.
rows=[];audit=[]
for sign in [-1,1]:
    for offset in [1.45,3.,4.55,6.1,7.65,9.2,10.75,12.3,13.85,15.4,16.95,18.5,20.05,21.6,23.15,24.7,26.25,27.8,29.35,30.9,32.45,34,35.55,37.1,38.65]:
        pts=xy+side*sign*(w+offset)[:,None];p=g.points(pts);ok=level.copy()
        for tree,d in [(sea,1.35),(blocks,.95),(roads,3.55),(layers[3],1.)]:ok[tree.query(p,predicate='dwithin',distance=d)[0]]=False
        ok[route.query(pts)[0]<w+1.24]=False
        missing=ok.copy()
        for layer in layers:missing[layer.query(p,predicate='intersects')[0]]=False
        audit.append((sign,offset,int(ok.sum()),int(missing.sum())))
        # Avoid overlapping tiles at concave street corners by triangulating the union below.
        inds=np.flatnonzero(missing);rows.extend(pts[inds])
print('exact mask',sum(mask),'excluded',removed,'uncovered land samples',len(rows),flush=True)
geom=g.union_all(g.buffer(g.points(rows),1.57,quad_segs=2),grid_size=.05)
cut=g.union_all(g.buffer(g.points(xy),w+.63,quad_segs=3),grid_size=.05)
geom=geom.difference(cut).simplify(.08)
tris=g.get_coordinates(g.constrained_delaunay_triangles(geom)).reshape(-1,4,2)[:,:3,:].astype('<f4')
with (r/'street-apron.bin').open('wb') as f:f.write(struct.pack('<i',len(tris)));tris.tofile(f)
np.savetxt(prep/'verge-audit.csv',audit,delimiter=',',header='side,offset,open_land_samples,missing_paving_samples')
print('apron',len(tris),geom.area)
