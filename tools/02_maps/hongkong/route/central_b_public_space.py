"""Constrain Central B furniture to surveyed pedestrian uses after central_b_streetscape."""
import struct
from pathlib import Path
import numpy as np
import shapely as g
from scipy.spatial import cKDTree

prep=Path('logs/hk-landmark-prep')
r=prep/'central-b/assets/models/hongkong/routes'
with (r/'pavement.bin').open('rb') as f:
    def layer():
        n,=struct.unpack('<i',f.read(4))
        return g.STRtree(g.polygons(np.fromfile(f,'<f4',6*n).reshape(-1,3,2)))
    quay,walk,path,garden,plaza=[layer() for _ in range(5)]
    assert not f.read(1)

def on(surface,p):
    return len(surface.query(g.Point(p),predicate='intersects'))>0

def rows(name):return np.loadtxt(r/(name+'.csv'),delimiter=',',ndmin=2)
def save(name,items):np.savetxt(r/(name+'.csv'),items,fmt='%.6f',delimiter=',')
route=cKDTree(np.loadtxt(prep/'central-b-xy.csv',delimiter=','))
width=rows('night-road')[:,1]
structures=np.loadtxt(r/'central-structures.csv',usecols=(0,1),delimiter=',')
piers=cKDTree(rows('footbridge-piers')[:,:2])
exclusions=[g.LineString(a[:4].reshape(2,2)) for a in [*rows('footbridges'),*rows('footbridge-stairs')]]
bridges=g.STRtree(exclusions)
def clear(p):
    d,i=route.query(p)
    s=i*20790.214/route.n
    return (d>max(9.6,width[i]+4) and d<60 and not ((structures[:,0]-18<s)&(s<structures[:,1]+18)).any()
            and piers.query(p)[0]>4 and not len(bridges.query(g.Point(p),predicate='dwithin',distance=5)))

# Street trees need a park or a genuine promenade. No blanket roadside rows.
trees=[]
pits=[]
anchors=rows('tree-pits')
lookup=cKDTree(anchors[:,:2])
for tree in rows('trees'):
    p=tree[:2]
    if not clear(p) or any(np.linalg.norm(p-q[:2])<11 for q in trees):continue
    d,k=lookup.query(p)
    if on(garden,p) and not on(path,p):pass
    elif on(quay,p) and d<.01:pits.append(anchors[k])
    else:continue
    trees.append(tree)
save('local-trees',trees)
save('local-pits',pits)
# Preserve through-routes. Use short granite seat walls on plazas, benches at the quay.
furniture=[]
for x,z,yaw,_ in rows('planters'):
    p=np.array([x,z])
    if not clear(p) or any(np.linalg.norm(p-q[:2])<8 for q in trees):continue
    if any(np.linalg.norm(p-q[:2])<28 for q in furniture):continue
    axis=np.array([np.sin(yaw),np.cos(yaw)])
    for kind,surface in enumerate((plaza,quay,garden)):
        if all(on(surface,p+axis*a+axis[::-1]*[1,-1]*b) for a in (-2,0,2) for b in (-1,0,1)):
            furniture.append([x,z,yaw,kind]);break
save('local-seats',furniture)
print('trees, pits, plaza/quay/garden',len(trees),len(pits),np.bincount([q[3] for q in furniture]))
