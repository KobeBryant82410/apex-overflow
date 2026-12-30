"""Build Hong Kong streetscape inputs for Central route B on surveyed geometry."""
from pathlib import Path
import csv, json, struct, math
import numpy as np
import shapely as g
from pyproj import Transformer

prep = Path('logs/hk-landmark-prep')
proposal = prep/'route_proposals'
root = prep/'central-b/assets/models/hongkong'
r = root/'routes'
raw = np.loadtxt(prep/'central-b-xy.csv', delimiter=',')
N = len(raw)
closed = np.vstack([raw, raw[0]])
line = g.LineString(closed)
length = line.length
tangent = np.roll(raw, -1, 0) - np.roll(raw, 1, 0)
tangent /= np.linalg.norm(tangent, axis=1)[:, None]
halfw = np.loadtxt(r/'night-road.csv', delimiter=',')[:, 1]

structures = [list(map(float, row[:4])) + [row[4]] for row in csv.reader((r/'central-structures.csv').open(encoding='utf-8-sig'))]
bores = [(s, e) for s, e, h, *_ in structures if h < 0]
def in_bore(st):
    return any(a - 16 < st < b + 16 for a, b in bores)

def hw_at(st):
    return float(halfw[int((st % length) / length * N) % N])

def road_y(st):
    st = st % length
    for s0, e0, h, ramp, _ in structures:
        d = min(st - s0, e0 - st)
        if d >= 0:
            t = min(1.0, d / max(ramp, 1e-3))
            return 5.0 + h * (t*t*(3-2*t))
    return 5.0

osm = json.loads((prep/'osm_roads_raw.json').read_bytes())['elements']
tags_by_id = {int(a['id']): a.get('tags', {}) for a in osm if a['type'] == 'way'}
width_rows = list(csv.DictReader((proposal/'proposal_B_width.csv').open(encoding='utf-8-sig')))
concrete_runs = []
for row in width_rows:
    st, en = float(row['s']), float(row['end_m'])
    surf = tags_by_id.get(int(float(row['osm_id'] or 0)), {}).get('surface', '')
    c = 1 if surf.startswith('concrete') else 0
    if concrete_runs and concrete_runs[-1][2] == c and abs(concrete_runs[-1][1] - st) < .01:
        concrete_runs[-1][1] = en
    else:
        concrete_runs.append([st, en, c])
with (r/'road-surface.csv').open('w', newline='') as f:
    w = csv.writer(f)
    for a, b, c in concrete_runs: w.writerow([f'{a:.3f}', f'{b:.3f}', c])

tr = Transformer.from_crs(4326, 2326, always_xy=True)
def local_pts(geo):
    e, n = tr.transform(*np.array([(p['lon'], p['lat']) for p in geo]).T)
    return np.c_[e - 835000, 819000 - n]

footprints = []
with (r/'night-district.bin').open('rb') as f:
    f.read(4)
    n = struct.unpack('<i', f.read(4))[0]
    mask = (r/'district-visible.bin').read_bytes()
    for i in range(n):
        h, _, _, _, k = struct.unpack('<ffBBH', f.read(12))
        pts = np.fromfile(f, '<f4', k*2).reshape(-1, 2)
        if h > 5:
            p = g.Polygon(pts)
            if p.is_valid and p.area > 8: footprints.append(p)

# Reserve ALL official harbour model footprints, including hidden underpass crowns.
official_boxes = []
for row in csv.reader((r/'harbour.csv').open()):
    doc = json.loads((root/'workshop'/row[0]/(row[0]+'.gltf')).read_bytes())
    m = np.array(doc['nodes'][0]['matrix']).reshape(4, 4).T
    off = np.array([float(row[2]), float(row[1]), float(row[3])])
    if m[0,3]>700000: off+=np.array([-835000,0,819000])
    for prim in doc['meshes'][0]['primitives']:
        ac = doc['accessors'][prim['attributes']['POSITION']]
        lo = np.array(ac['min']) @ m[:3, :3].T + m[:3, 3] + off
        hi = np.array(ac['max']) @ m[:3, :3].T + m[:3, 3] + off
        b = g.box(min(lo[0], hi[0]), min(lo[2], hi[2]), max(lo[0], hi[0]), max(lo[2], hi[2]))
        official_boxes.append(b)
        footprints.append(b)

blocks = g.union_all([p.buffer(1.1) for p in footprints])
g.prepare(blocks)
seg_lines = g.linestrings(np.stack([raw, np.roll(raw, -1, 0)], axis=1))
corridor = g.union_all(g.buffer(seg_lines, np.maximum(halfw, np.roll(halfw, -1)) + 1.9))
rec = json.loads((proposal/'road_extract.json').read_bytes())['records']
near70 = line.buffer(70)
other_roads = [g.LineString(a[6]) for a in rec if int(a[4]) == 0 and near70.intersects(g.LineString(a[6]))]
traffic = g.union_all([corridor, *[g.buffer(o, 4.5) for o in other_roads]])
g.prepare(traffic)
zone = g.box(-1450, -1180, 1850, 4480)
open_zone = zone.difference(traffic)
open_land = open_zone.difference(blocks)
g.prepare(open_land)

bridge_segs, bridge_lines, bridge_dirs, pier_rows = [], [], [], []
near_buffer = line.buffer(72)
for a in osm:
    t = a.get('tags', {})
    geo = a.get('geometry') or []
    if t.get('highway') not in ('footway', 'pedestrian') or len(geo) < 2: continue
    if t.get('bridge') != 'yes' and t.get('layer') not in ('1', '2'): continue
    ln = g.LineString(local_pts(geo))
    if ln.distance(line) > 4.2: continue
    clipped = ln.intersection(near_buffer)
    covered = 1 if t.get('covered') in ('yes', 'roof') else 0
    try: width = max(3.6, min(6.5, float(t.get('width', '4.5'))))
    except ValueError: width = 4.5
    for part in g.get_parts(clipped):
        if part.geom_type != 'LineString' or part.length < 3.5: continue
        coords = np.asarray(part.simplify(1.4).coords)
        for (x0, z0), (x1, z1) in zip(coords[:-1], coords[1:]):
            seg = g.LineString([(x0, z0), (x1, z1)])
            if seg.length < 3.0: continue
            mid = seg.centroid
            s_mid = float(line.project(mid))
            if in_bore(s_mid): continue
            vec = np.array([x1-x0, z1-z0]) / seg.length
            if any(old.distance(seg) < 3.2 and abs(float(np.dot(vec, ovec))) > .93 for old, ovec in zip(bridge_lines[-90:], bridge_dirs[-90:])):
                continue
            bridge_lines.append(seg)
            bridge_dirs.append(vec)
            deck_y = max(road_y(s_mid - 14), road_y(s_mid), road_y(s_mid + 14)) + 6.4
            bridge_segs.append((x0, z0, x1, z1, deck_y, width, covered))
            count = max(1, int(math.ceil(seg.length / 24)))
            for k in range(count + 1):
                p = seg.interpolate(k / count, normalized=True)
                d_route = float(line.distance(p))
                hw_local = hw_at(line.project(p))
                if d_route < hw_local + 2.8 or d_route > 60: continue
                pt = g.Point(p.x, p.y)
                if traffic.intersects(pt.buffer(.9)) or blocks.intersects(pt.buffer(.7)): continue
                pier_rows.append((p.x, p.y, deck_y - 0.55))

# Only retain continuous decks with clear, load-bearing abutments on both banks.
# Candidate ways may end over a carriageway where an adjacent OSM way was clipped.
from scipy.spatial import cKDTree
rt=cKDTree(raw)
road_heights=np.array([road_y(i*length/N) for i in range(N)])
valid=[]; decks=[]
pier_rows=[]
for x,z,u,v,y,w,c in bridge_segs:
    a,b=np.array([x,z]),np.array([u,v])
    d=(b-a)/np.linalg.norm(b-a)
    def anchor(p,step):
        for n in np.arange(0,19,.5):
            q=p+n*step
            dist,i=rt.query(q)
            if dist>halfw[i]+2.9 and dist<75 and not traffic.intersects(g.Point(q).buffer(.9)) and not blocks.intersects(g.Point(q).buffer(.65)):
                return q
        return None
    lo,hi=anchor(a,-d),anchor(b,d)
    if lo is None or hi is None:continue
    seg=g.LineString([lo,hi])
    if seg.length<7 or seg.length>120: continue
    if blocks.intersects(seg.buffer(.4)) or any(seg.hausdorff_distance(old)<4 for old in valid):continue
    # Ignore parallel fragments over the carriageway; only bridge actual crossings.
    if seg.distance(line)>2.5:continue
    samples=np.linspace(lo,hi,int(seg.length)+2)
    dist,k=rt.query(samples)
    over=dist<halfw[k]+w/2+1
    if not over.any() or abs(tangent[k[dist.argmin()]]@d)>.87:continue
    deck=max(11.55,road_heights[k[over]].max()+6.55)
    supports=[lo,hi]
    for q in samples[21:-16:21]:
        if anchor(q,d) is not None and np.linalg.norm(anchor(q,d)-q)<.01:supports.append(q)
    if any(np.linalg.norm(q-np.array(other[:2]))<2.5 for q in supports for other in pier_rows):continue
    valid.append(seg)
    pier_rows.extend([(*q,deck-.55) for q in supports])

    decks.append((*lo,*hi,deck,w,c))
bridge_segs=decks
bridge_lines=valid
print('supported crossings',len(valid))
# Map actual covered pedestrian links, keeping storefront entrances and road clear.
canopies=[]
for way in osm:
    tags=way.get('tags',{})
    if tags.get('highway') not in ('pedestrian','footway') or tags.get('covered') not in ('yes','arcade','colonnade'):continue
    if tags.get('layer','0')!='0' or tags.get('bridge')=='yes' or tags.get('indoor')=='yes':continue
    if len(way.get('geometry',[]))<2:continue
    points=local_pts(way['geometry'])
    if rt.query(points)[0].min()>75:continue
    for part in g.get_parts(g.LineString(points).intersection(open_land)):
        if part.geom_type!='LineString':continue
        coords=np.asarray(part.simplify(.7).coords)
        for a,b in zip(coords,coords[1:]):
            span=g.LineString([a,b]);mid=span.centroid
            if not 6<span.length<85 or not open_land.covers(span.buffer(.75)):continue
            if min((span.distance(old) for old in valid),default=99)<4:continue
            if any(mid.distance(old)<4 for old in canopies):continue
            canopies.append(span)
np.savetxt(r/'covered-walks.csv',[np.array(seg.coords).ravel() for seg in canopies],fmt='%.4f',delimiter=',')
print('covered walks',len(canopies))
with (r/'footbridges.csv').open('w', newline='') as f:
    w = csv.writer(f)
    for x0, z0, x1, z1, dy, wd, cv in bridge_segs:
        w.writerow([f'{x0:.4f}', f'{z0:.4f}', f'{x1:.4f}', f'{z1:.4f}', f'{dy:.3f}', f'{wd:.2f}', cv])
with (r/'footbridge-piers.csv').open('w', newline='') as f:
    w = csv.writer(f)
    for x, z, top in pier_rows: w.writerow([f'{x:.4f}', f'{z:.4f}', f'{top:.3f}'])

planter_rows, reserved_geoms = [], []
for st in np.arange(0, length, 8.5):
    i = int(st / length * N) % N
    for side in (-1, 1):
        for off in (halfw[i] + 7.2, halfw[i] + 11.5, halfw[i] + 16.0):
            cx = raw[i, 0] + side * tangent[i, 1] * off
            cz = raw[i, 1] - side * tangent[i, 0] * off
            ux, uz = tangent[i]
            corners = [(cx + ux*a + uz*b, cz + uz*a - ux*b) for a, b in [(-4.5,-0.95),(4.5,-0.95),(4.5,0.95),(-4.5,0.95)]]
            box = g.Polygon(corners)
            if not open_land.covers(box) or in_bore(st): continue
            if any(abs(float((box.centroid.distance(p.centroid)))) < 14 for p in reserved_geoms): continue
            if any(math.hypot(cx-px, cz-pz) < 7 for px, pz, _ in pier_rows): continue
            planter_rows.append((cx, cz, math.atan2(ux, uz), 9.0))
            reserved_geoms.append(box)
            break

with (r/'planters.csv').open('w', newline='') as f:
    w = csv.writer(f)
    for x, z, yaw, ln in planter_rows: w.writerow([f'{x:.3f}', f'{z:.3f}', f'{yaw:.5f}', f'{ln:.2f}'])

band = line.buffer(40).difference(traffic).difference(blocks)
polys = list(g.get_parts(band.buffer(-2.4)))
clean, tri_arr = [], []
for poly in polys:
    subs = list(poly.geoms) if poly.geom_type == 'MultiPolygon' else ([poly] if poly.geom_type == 'Polygon' else [])
    for sub in subs:
        if sub.area > 80 and sub.area / max(sub.length, 1) > 2.0:
            clean.append(sub)
            p = sub.simplify(.4)
            for tri in g.get_parts(g.constrained_delaunay_triangles(p)):
                if p.covers(tri.centroid): tri_arr.append(np.asarray(tri.exterior.coords)[:3])
with (r/'lawn.bin').open('wb') as f:
    arr = np.array(tri_arr, dtype='<f4').reshape(-1, 3, 2) if tri_arr else np.empty((0,3,2),'f4')
    f.write(struct.pack('<i', len(arr)))
    arr.tofile(f)

junctions = [int(float(x)) for x in (r/'junctions.csv').read_text().split()]
tactile = []
for idx, s in enumerate(junctions):
    if idx % 3 != 1: continue
    for ts in (s - 3.6, s + 5.2):
        i = int((ts % length) / length * N) % N
        ux, uz = tangent[i]
        for side in (-1, 1):
            cx = raw[i, 0] + side * uz * (halfw[i] + 1.05)
            cz = raw[i, 1] - side * ux * (halfw[i] + 1.05)
            tactile.append((cx, cz, math.atan2(ux, uz)))
with (r/'tactile.csv').open('w', newline='') as f:
    w = csv.writer(f)
    for x, z, yaw in tactile: w.writerow([f'{x:.3f}', f'{z:.3f}', f'{yaw:.5f}'])

tree_pits = []
tree_xy = np.loadtxt(r/'trees.csv', delimiter=',')[:, :2]
from scipy.spatial import cKDTree
pier_tree = cKDTree(np.asarray(pier_rows)[:, :2]) if pier_rows else None
for tx, tz in tree_xy:
    pt = g.Point(tx, tz)
    d_route = float(line.distance(pt))
    s_here = float(line.project(pt))
    if d_route < hw_at(s_here) + 2.4 or d_route > 24 or in_bore(s_here):
        continue
    if traffic.covers(pt.buffer(0.6)) or blocks.covers(pt.buffer(0.2)):
        continue
    if pier_tree is not None and pier_tree.query([tx, tz])[0] < 3.4:
        continue
    if any(math.hypot(tx - px, tz - pz) < 5.6 for px, pz, _, _ in planter_rows):
        continue
    i = int(s_here / length * N) % N
    tree_pits.append((tx, tz, math.atan2(tangent[i, 0], tangent[i, 1])))

with (r/'tree-pits.csv').open('w', newline='') as f:
    w = csv.writer(f)
    for x, z, yaw in tree_pits: w.writerow([f'{x:.3f}', f'{z:.3f}', f'{yaw:.5f}'])

# Free-standing footbridge ends (degree-1 nodes not entering a podium) get
# straight stair flights landing on verified open pedestrian ground.
endpoints = []
for idx, (x0, z0, x1, z1, dy, wd, cv) in enumerate(bridge_segs):
    endpoints.append((x0, z0, idx, 0))
    endpoints.append((x1, z1, idx, 1))
clusters = []
used_ep = set()
for i, (ex, ez, seg_i, end_i) in enumerate(endpoints):
    if i in used_ep: continue
    group = [(j, endpoints[j]) for j in range(i, len(endpoints)) if endpoints[j][0] is not None and math.hypot(endpoints[j][0]-ex, endpoints[j][1]-ez) < 2.5]
    for j, _ in group: used_ep.add(j)
    clusters.append(group)

stair_rows = []
all_bridge_geom = [g.LineString([(s[0], s[1]), (s[2], s[3])]) for s in bridge_segs]
for group in clusters:
    if len(group) != 1: continue
    _, (ex, ez, seg_i, end_i) = group[0]
    x0, z0, x1, z1, dy, wd, cv = bridge_segs[seg_i]
    ox, oz = (x1 - x0, z1 - z0) if end_i == 1 else (x0 - x1, z0 - z1)
    norm = math.hypot(ox, oz)
    if norm < 1e-3: continue
    ox, oz = ox / norm, oz / norm
    top_y = dy
    drop = top_y - 4.93
    if drop < 2.5: continue
    run = max(8.5, drop * 1.85)
    bx, bz = ex + ox * run, ez + oz * run
    flight = g.LineString([(ex, ez), (bx, bz)]).buffer(wd * 0.42 + 0.35)
    if blocks.intersects(flight) or flight.intersects(traffic.buffer(1.2)): continue
    if float(line.distance(g.Point(bx, bz))) < hw_at(float(line.project(g.Point(bx, bz)))) + 3.0:
        continue
    if pier_tree is not None and pier_tree.query([ex + ox*run*.5, ez + oz*run*.5])[0] < 2.2:
        continue
    if any(math.hypot(bx - sx, bz - sz) < 6.0 for sx, sz, *_ in stair_rows): continue
    stair_rows.append((bx, bz, ex, ez, 4.93, top_y, min(2.6, wd - 0.6)))

with (r/'footbridge-stairs.csv').open('w', newline='') as f:
    w = csv.writer(f)
    for bx, bz, ex, ez, yb, yt, sw in stair_rows:
        w.writerow([f'{bx:.3f}', f'{bz:.3f}', f'{ex:.3f}', f'{ez:.3f}', f'{yb:.3f}', f'{yt:.3f}', f'{sw:.2f}'])

print(json.dumps(dict(concrete=sum(1 for a,b,c in concrete_runs if c and b-a>=15), bridge_segments=len(bridge_segs), piers=len(pier_rows), stairs=len(stair_rows), tree_pits=len(tree_pits), planters=len(planter_rows), lawns=len(clean), lawn_tris=len(tri_arr), tactile=len(tactile))))
