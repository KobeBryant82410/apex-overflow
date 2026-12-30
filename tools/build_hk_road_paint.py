"""Widen the driving envelope without shifting HK80 centerlines. Run after build_hk_night."""
from pathlib import Path
import json
from collections import Counter
import numpy as np
import shapely as g
from scipy.spatial import cKDTree
from scipy.ndimage import gaussian_filter1d
qa=Path('logs/hk-night');r=Path('engine/ApexOverflow/assets/models/hongkong/routes')
p=np.loadtxt(r/'victoria-harbour.path',delimiter=',');tree=cKDTree(p)
s,w,lanes=np.loadtxt(r/'night-road.csv',delimiter=',').T
observations=np.loadtxt(qa/'observations.csv',delimiter=',')
assert np.allclose(s,observations[:,0])
base=gaussian_filter1d(np.clip(observations[:,4]/2,3.15,6),9,mode='wrap')
w=np.minimum(6.15,base+1.15)
v=np.roll(p,-1,0)-np.roll(p,1,0);right=v[:,::-1]*[1,-1]/np.linalg.norm(v,axis=1)[:,None]
for sign in (-1,1):
    edge=p+sign*(w+.65)[:,None]*right
    assert g.LinearRing(edge).is_simple
assert g.LinearRing(p+right*(w+.65)[:,None]).disjoint(g.LinearRing(p-right*(w+.65)[:,None]))
ends=Counter()
for name,level,points in json.loads((qa/'network.json').read_bytes()):
    if int(level)!=0:continue
    for x,y in (points[0],points[-1]):ends[round(x-835000,1),round(819000-y,1)]+=1
sites=[]
for point,count in ends.items():
    if count<3:continue
    d,i=tree.query(point)
    if d>6 or i<45 or i>len(p)-40:continue
    if any(a-40<s[i]<b+40 for a,b in [(318,380),(2199,4046),(5508,5638),(11980,12238),(13080,14541),(14541,16503)]):continue
    # Locate paint on the straight approach, keeping all stripes inside the rails.
    if right[i-8]@right[i+2]<.96 or np.ptp(w[i-8:i+2])>.7:continue
    sites.append(int(round(s[i]))-10)
selected=[]
for j in sorted(sites):
    if not selected or j-selected[-1]>96:selected.append(j)
np.savetxt(r/'junctions.csv',selected,fmt='%d')
np.savetxt(r/'night-road.csv',np.c_[s,w,lanes],fmt='%.3f,%.3f,%d')
print('width',2*w.min(),2*w.mean(),2*w.max(),'original mean',2*base.mean(),'junctions',len(selected),selected[:12])
