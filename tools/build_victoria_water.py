from pathlib import Path
import numpy as np,struct,shapely as g
from scipy.spatial import Delaunay,cKDTree
root=Path('engine/ApexOverflow/assets/models/hongkong'); f=(root/'workshop/district.bin').open('rb');f.read(4)
def read(fmt):return struct.unpack('<'+fmt,f.read(struct.calcsize('<'+fmt)))
for _ in range(read('i')[0]):f.seek(8*read('ffBBH')[-1],1)
water=np.fromfile(f,'<f4',read('i')[0]*6).reshape(-1,3,2)
area=g.union_all(g.polygons(water)).intersection(g.box(-3500,-1900,4800,4800));g.prepare(area)
route=np.loadtxt(root/'routes/victoria-harbour.path',delimiter=',');tree=cKDTree(route)
coast=g.get_coordinates(g.segmentize(area.boundary,10));ps=[coast]
for step,near,far in [(3,0,145),(9,145,490),(30,490,20000)]:
 x,y=np.mgrid[-3400:4600:step,-1600:4600:step] if step>=9 else np.mgrid[-1230:2660:3,-230:1920:3]
 p=np.column_stack((x.ravel(),y.ravel()));p=p[g.contains_xy(area,p[:,0],p[:,1])];d=tree.query(p,workers=4)[0];ps.append(p[(d>=near)&(d<far)])
p=np.unique(np.vstack(ps),axis=0);faces=Delaunay(p).simplices;c=p[faces].mean(1);faces=faces[g.contains_xy(area,c[:,0],c[:,1])];ex=np.minimum(1,cKDTree(coast).query(p)[0]/18);v=np.column_stack((p,ex)).astype('<f4');(root/'routes/harbour.bin').write_bytes(struct.pack('<4sfI',b'HKW2',2.25,len(faces))+v[faces].tobytes());print(len(faces))
