"""Bake inset, closed backing volumes and select district infill by footprint, not tile."""
from pathlib import Path
from collections import defaultdict, Counter
import json, struct
import numpy as np
import shapely as g

r=Path('engine/ApexOverflow/assets/models/hongkong/routes')
qa=Path('logs/hk-night/v21');qa.mkdir(exist_ok=True,parents=True)
route=np.loadtxt(r/'victoria-harbour.path',delimiter=',')
road=g.LinearRing(route).buffer(7.35);g.prepare(road)
front=np.loadtxt(r/'frontage.csv',delimiter=',');front=front[front[:,0]==0]
wallpoints=g.points(front[:,2:4]); wallindex=g.STRtree(wallpoints)
counts=Counter();blocks=defaultdict(list); footprints=[]; parts=[]

def read(f,fmt): return struct.unpack('<'+fmt,f.read(struct.calcsize('<'+fmt)))

def volume(poly,low,high,key):
    if high-low<.25 or poly.area<1 or poly.intersects(road): return False
    ring=g.get_coordinates(poly.exterior)[:-1]
    poly=g.Polygon(ring)
    if not poly.is_valid or road.intersects(poly):return False
    faces=g.get_coordinates(g.constrained_delaunay_triangles(poly)).reshape(-1,4,2)[:,:3]
    n=len(ring)
    if len(faces)!=n-2:return False
    ids={tuple(p):i for i,p in enumerate(ring)}
    caps=np.array([ids[tuple(p)] for p in faces.reshape(-1,2)]).reshape(-1,3)
    a=np.arange(n);b=np.roll(a,-1)
    tri=np.vstack([np.c_[a,b,b+n],np.c_[a,b+n,a+n],caps,caps[:,::-1]+n])
    edges=np.vstack([tri[:,[0,1]],tri[:,[1,2]],tri[:,[2,0]]]);edges.sort(axis=1)
    assert np.all(np.unique(edges[:,0]*2*n+edges[:,1],return_counts=True)[1]==2)
    verts=np.vstack([np.c_[ring[:,0],np.full(n,y),ring[:,1]] for y in (low,high)])
    cell=tuple(np.floor(ring.mean(0)/170).astype(int))
    blocks[cell].append((verts,tri,key,low,high))
    return True

with (r/'kowloon.bin').open('rb') as f:
    assert f.read(4)==b'KHK2'
    cells,total=read(f,'ii')
    for _ in range(cells):
        rows=[read(f,'iiff') for j in range(read(f,'i')[0])];nv,ni=read(f,'ii')
        v=np.fromfile(f,'<f4',nv*3).reshape(-1,3);f.seek(ni*4,1);off=0
        for n,key,y,top in rows:
            sub=v[off:off+n];off+=n
            # Retain recesses, and reject stadiums, ramps and long thin slabs.
            xy=np.unique(np.round(sub[:,::2],2),axis=0)
            hull=g.convex_hull(g.MultiPoint(xy))
            if hull.area<1:continue
            if y<14:footprints.append(hull)
            parts.append((hull,y,top,key))
            if key<0 or top-y<4 or hull.area>4600 or hull.area/hull.length<.85:continue
            # A conservative inner skin follows the footprint common to lower and upper floors.
            mid=sub[(sub[:,1]>y+.15*(top-y))&(sub[:,1]<top-.1*(top-y)),::2]
            p=hull
            if len(mid)>3:
                inner=g.convex_hull(g.MultiPoint(mid))
                if inner.area>.36*hull.area:p=inner
            if len(xy)>12 and len(xy)<6000:
                cut=g.concave_hull(g.MultiPoint(xy),ratio=.32)
                if cut.area>.52*hull.area:p=p.intersection(cut)
            # Do not block existing street-facing balconies, windows or storefronts.
            ids=wallindex.query(p,predicate='dwithin',distance=1.25)
            if len(ids):
                planes=set()
                for row in front[ids]:
                    normal=row[5:7];center=row[2:4];side=normal[::-1]*[1,-1]
                    k=(*normal.round(2),round(center@normal,1))
                    if k in planes or normal@(center-np.asarray(hull.centroid.coords)[0])<=0:continue
                    planes.add(k)
                    if (p.is_empty):break
                    p=p.difference(g.Polygon([center+side*x+normal*z for x,z in [(-60,0),(60,0),(60,60),(-60,60)]]))
            inset=p.buffer(-.8,join_style='mitre',mitre_limit=2).simplify(.16)
            for section in g.get_parts(inset):
                if section.area<.12*hull.area or len(section.interiors):continue
                if volume(section,y-.035,top-.48,key):counts['sealed_interiors']+=1
# Restore supports to isolated survey fragments without extending every tower through its podium.
index=g.STRtree([p[0] for p in parts])
for hull,y,top,key in parts:
    if y<=5.1:continue
    if any(parts[i][1]<y-.1 and parts[i][2]>=y-.8 for i in index.query(hull,predicate='intersects')):continue
    p=hull.buffer(-.12,join_style='mitre').simplify(.12)
    if volume(p,4.76,y+.08,-(2*65521+abs(key)%65521+1)):counts['supports']+=1
# Reserve photographic landmark footprints too.
for row in (r/'harbour.csv').read_text().splitlines():
    key,dy,dx,dz=row.split(',');d=json.loads((r.parent/'workshop'/key/(key+'.gltf')).read_bytes())
    m=np.array(d['nodes'][0]['matrix']).reshape(4,4).T
    for prim in d['meshes'][0]['primitives']:
        a=d['accessors'][prim['attributes']['POSITION']];p=np.array([a['min'],a['max']])@m[:3,:3].T+m[:3,3]+[float(dx),float(dy),float(dz)]
        footprints.append(g.box(*p[:,::2].min(0),*p[:,::2].max(0)))
index=g.STRtree(footprints);mask=[]
with (r/'night-district.bin').open('rb') as f:
    assert f.read(4)==b'HKD1'
    for i in range(read(f,'i')[0]):
        h,_,_,_,n=read(f,'ffBBH');points=np.fromfile(f,'<f4',n*2).reshape(-1,2)
        p=g.Polygon(points);x,z=points[0];covered=-1500<=x<=3250 and -1000<=z<=2250
        if p.area<25 or (h>36 and (p.area<65 or p.area/p.length<1.05)) or h>14*np.sqrt(p.area):
            mask.append(0);counts['slivers']+=1;continue
        if len(wallindex.query(p,predicate="dwithin",distance=1.6)) or road.intersects(p) or any(footprints[j].intersection(p).area>.07*p.area for j in index.query(p)):
            mask.append(0);continue
        mask.append(1);counts['infill_candidates']+=int(covered)
(r/'district-visible.bin').write_bytes(bytes(mask))
with (r/'interiors.bin').open('wb') as f:
    f.write(struct.pack('<4sii',b'KHK2',len(blocks),sum(map(len,blocks.values()))))
    for group in blocks.values():
        f.write(struct.pack('<i',len(group)));offset=0;faces=[]
        for v,t,key,y,top in group:
            f.write(struct.pack('<iiff',len(v),key,y,top));faces.append(t+offset);offset+=len(v)
        t=np.vstack(faces);counts['triangles']+=len(t)
        f.write(struct.pack('<ii',offset,t.size));np.vstack([a[0] for a in group]).astype('<f4').tofile(f);t.astype('<i4').tofile(f)
print(counts);(qa/'interiors.json').write_text(json.dumps(counts,indent=2))