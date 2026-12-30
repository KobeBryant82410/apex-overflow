"""Official Hong Kong night course. Run from repository root with Shapely 2, pyproj and osmium."""
import hashlib, json, sys, zipfile
from pathlib import Path
import numpy as np
import osmium
import shapely as g
from scipy.ndimage import gaussian_filter1d
from pyproj import Transformer
sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import _bootstrap  # noqa: F401
import hongkong_route as hk
from build_hongkong_workshop import OLYMPIC, read_segments

raw = Path('logs/hk-source/raw')
qa = Path('logs/hk-night')
qa.mkdir(exist_ok=True, parents=True)
out = Path('engine/assets/models/hongkong/routes')
for item in json.loads((raw/'MANIFEST.json').read_bytes())['foundation']:
    path = raw/item['file']
    assert hashlib.sha256(path.read_bytes()).hexdigest() == item['sha256']
    if zipfile.is_zipfile(path):
        assert zipfile.ZipFile(path).testzip() is None
cache = qa/'network.json'
if not cache.exists():
    cache.write_text(json.dumps([(n,l,p.tolist()) for n,l,p in read_segments(raw/'CENTERLINE.kmz')]))
hk.STOPS = hk.STOPS[:10] + OLYMPIC[:1] + hk.STOPS[15:]
line, transitions = hk.trace(hk.load_network(qa))
def smooth(x, sigma):
    return gaussian_filter1d(x, sigma, axis=0, mode='wrap')
p = hk.resample(g.LinearRing(smooth(hk.resample(line),2)))
for _ in range(70):
    k = hk.curvature(p)
    if k.max() < 1/13: break
    weight = smooth(np.clip((k-1/18)*60,0,1),4)
    p = hk.resample(g.LinearRing(p+weight[:,None]*(smooth(p,4)-p)))
loop = g.LinearRing(p)
print('metres, simple, radius',loop.length,loop.is_simple,1/hk.curvature(p).max(),flush=True)
assert loop.is_simple and hk.curvature(p).max()<1/10
s = np.arange(len(p))*loop.length/len(p)
starts = np.array([loop.project(g.Point(pt)) for _,_,pt in transitions]+[loop.length]); starts[0]=0
assert np.all(np.diff(starts)>0)
roads = [dict(name=n,level=l,start=round(start,2),end=round(end,2)) for (n,l,_),start,end in zip(transitions,starts,starts[1:])]
print([(r['name'],r['start'],r['end']) for r in roads if r['level']],flush=True)
name = np.array([r['name'] for r in roads])[np.searchsorted(starts,s,side='right')-1]
project = Transformer.from_crs(4326,2326,always_xy=True)
ways = []
class Roads(osmium.SimpleHandler):
    def way(self,w):
        if 'highway' not in w.tags or not w.tags.get('name:en'): return
        try:
            lanes = int(w.tags.get('lanes','0'))
            width = float(w.tags.get('width','0').rstrip(' m'))
        except ValueError: return
        if not (1<=lanes<=6 or 3<=width<=22): return
        coords = [(n.lon,n.lat) for n in w.nodes if n.location.valid()]
        if len(coords)<2: return
        x,y = project.transform(*zip(*coords))
        geom = g.LineString(np.c_[x,y])
        if geom.intersects(zone): ways.append((geom,w.tags['name:en'].upper(),lanes,width,w.id))
zone = loop.buffer(18); g.prepare(zone)
Roads().apply_file(str(raw/'hong-kong-latest.osm.pbf'),locations=True)
lanes = np.full(len(p),2); widths = np.full(len(p),6.6); ids = np.zeros(len(p),dtype='int64'); direct = np.zeros(len(p),bool)
for street in np.unique(name):
    subset = [w for w in ways if w[1]==street]
    if not subset: continue
    idx = np.flatnonzero(name==street)
    pairs = g.STRtree([w[0] for w in subset]).query_nearest(g.points(p[idx]),max_distance=10,all_matches=False)
    for i,j in pairs.T:
        _,_,l,width,ref = subset[j]; i=idx[i]
        lanes[i] = l or round(width/3.3)
        direct[i] = 3<=width<=22
        widths[i] = width if direct[i] else l*3.3
        ids[i] = ref
with zipfile.ZipFile(raw/'Whole_HK_DTM_5m.zip') as z, z.open('Whole_HK_DTM_5m.asc') as f:
    for _ in range(6): next(f)
    rows = np.rint((848000-p[:,1])/5).astype(int); cols = np.rint((p[:,0]-800000)/5).astype(int)
    dem = np.zeros(len(p))
    for row, data in enumerate(f):
        if row>rows.max(): break
        mask = rows==row
        if mask.any(): dem[mask]=np.fromstring(data,sep=' ')[cols[mask]]
local = (p-[835000,819000])*[1,-1]
half = smooth(np.clip(widths/2,3.15,6),9)
lanes = np.clip(np.rint(smooth(lanes.astype(float),6)),2,4)
for side in (-1,1):
    v = np.roll(local,-1,axis=0)-np.roll(local,1,axis=0)
    edge = local+side*(half+.65)[:,None]*v[:,::-1]*[-1,1]/np.linalg.norm(v,axis=1)[:,None]
    print('rail simple',g.LinearRing(edge).is_simple)
    assert g.LinearRing(edge).is_simple
np.savetxt(qa/'observations.csv',np.c_[s,dem,ids,direct,widths],fmt='%.3f,%.2f,%d,%d,%.2f',header='s,dtm,osm_id,explicit_width,raw_width')
np.savetxt(out/'victoria-harbour.path',local,delimiter=',',fmt='%.3f')
np.savetxt(out/'night-road.csv',np.c_[s,half,lanes],fmt='%.3f,%.3f,%d')
dist = g.distance(g.points(p),line)
report = dict(length=loop.length, radius=1/hk.curvature(p).max(),offset=np.percentile(dist,[50,95,100]).tolist(),osm=int((ids>0).sum()),explicit=int(direct.sum()),samples=len(p),roads=roads)
(qa/'route.json').write_text(json.dumps(report,indent=2))
print(str(report)[:260])
