"""Verify official inputs, exact directed TD chain and rebuild the remaining district mask."""
from central_b import *
import numpy as np, shapely as geo, struct, csv
sys.path.insert(0,str(prep/'scripts'))
import design_routes as td
import audit_kowloon_coverage as audit

roads={a[0]:a for a in td.extract()}
chain=[]
segments=json.loads((proposal/'proposal_B_segments.json').read_bytes())
for seg in segments:
    rec=roads[seg['route_id']]
    assert rec[4]==seg['level'] and rec[5]==seg['travel_direction']
    assert rec[5]==1 or rec[5]==3 and seg['reverse_kml']
    path=rec[6][::-1 if seg['reverse_kml'] else 1]
    assert not chain or chain[-1]==path[0]
    chain.extend(path[1:] if chain else path)
assert chain[0]==chain[-1] and np.array_equal(chain[:-1],np.loadtxt(r/'victoria-harbour.path',delimiter=','))
print('TD edges',len(segments),'vertices',len(chain)-1,flush=True)
for m in manifest['models']:
    if m['id'] not in selected: continue
    for item in m['files']:
        data=(stage/'workshop'/m['id']/Path(item['path']).name).read_bytes()
        assert hashlib.sha256(data).hexdigest()==item['sha256']
audit.ASSETS=stage
audit.ROUTES=r
footprints=[]
for rec,v,t in audit.harbour_models():
    assert rec['scene_present']
    if rec['model_id'] in selected:
        assert rec['offsets_xyz_m']==[0,0,0] and rec['images']
        v+=np.array([-835000,0,819000])
        assert abs(v).max()<5000
        footprints.append(geo.convex_hull(geo.multipoints(v[:,::2])))
assert len(footprints)==len(selected)
index=geo.STRtree(footprints)
mask=bytearray((source/'routes/district-visible.bin').read_bytes())
removed=[]
with (r/'night-district.bin').open('rb') as f:
    assert f.read(4)==b'HKD1' and struct.unpack('<i',f.read(4))[0]==len(mask)
    for i in range(len(mask)):
        h,_,_,_,n=struct.unpack('<ffBBH',f.read(12))
        pts=np.fromfile(f,'<f4',n*2).reshape(-1,2)
        if not mask[i]:continue
        p=geo.Polygon(pts).buffer(0)
        if any(p.intersection(footprints[j]).area>.07*p.area for j in index.query(p)):
            removed.append(i)
            mask[i]=0
(r/'district-visible.bin').write_bytes(mask)
print('masked overlaps',removed)
print('verified original structures',len(footprints))
# Exclude planting from the new plaza and landmark footprints.
from scipy.spatial import cKDTree
xy=np.loadtxt(prep/'central-b-xy.csv',delimiter=',')
width=np.loadtxt(r/'night-road.csv',delimiter=',')[:,1]
for name,cols in [('trees',(0,1)),('frontage',(2,3))]:
    baseline=prep/('central-b-'+name+'-base.csv')
    if not baseline.exists(): shutil.copyfile(r/(name+'.csv'),baseline)
    a=np.loadtxt(baseline,delimiter=',')
    pos=a[:,cols]
    d,k=cKDTree(xy).query(pos)
    valid=d>width[k]+(4 if name=='trees' else 2.5)
    v=(pos-xy[850])@np.array([[.96325,.2686],[.2686,-.96325]])
    valid &= ~((v[:,0]>22)&(v[:,0]<108)&(v[:,1]>7)&(v[:,1]<61))
    valid[index.query(geo.points(pos),predicate='dwithin',distance=1.5)[0]]=False
    a[:,4 if name=='trees' else 1]=k*20790.214/len(xy)
    np.savetxt(r/(name+'.csv'),a[valid],delimiter=',',fmt='%.4f')
    print(name,len(a),sum(valid))
