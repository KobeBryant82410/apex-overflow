"""Bake a night-only HKD1 district. The workshop's original data stays untouched."""
from pathlib import Path
import json, struct
import numpy as np
import shapely as g
from PIL import Image, ImageDraw

import sys
central = '--central-b' in sys.argv
if central:
    from central_b import stage as root, proposal, prep
else:
    root = Path('engine/assets/models/hongkong')
r = root/'routes'
track = np.loadtxt(r/'victoria-harbour.path',delimiter=',')
profile = np.loadtxt(r/'night-road.csv',delimiter=',')
s = profile[:,0]
if central: track=np.loadtxt(prep/'central-b-xy.csv',delimiter=',')
line = g.LinearRing(track)
near = line.buffer(600)
g.prepare(near)
# Cut the approaches in the horizontal ground layers. Water remains over the tubes.
bores = [(2199,4046),(14541,16503)]
if central:
    bores = [(float(a),float(b)) for a,b,h,*_ in (row.split(',') for row in (r/'central-structures.csv').read_text(encoding='utf8').splitlines()) if float(h)<0]
cut = g.union_all([g.LineString(track[(s>=a-3)&(s<=b+3)]).buffer(9.35,cap_style='flat') for a,b in bores])
zone = cut.buffer(7)
g.prepare(zone)
with (root/'workshop/district.bin').open('rb') as f, (r/'night-district.bin').open('wb') as out:
    def read(fmt): return struct.unpack('<'+fmt,f.read(struct.calcsize('<'+fmt)))
    def write(fmt,*args): out.write(struct.pack('<'+fmt,*args))
    assert f.read(4)==b'HKD1'
    for _ in range(read('i')[0]): f.seek(read('ffBBH')[-1]*8,1)
    end=f.tell(); f.seek(0);out.write(f.read(end))
    chart = Image.new('RGB',(1500,1500),'#142c43')
    draw = ImageDraw.Draw(chart)
    def pixels(p):return [tuple(x) for x in ((p+[3000,2000])*.25).astype(int)]
    for i in range(3):
        a=np.fromfile(f,'<f4',read('i')[0]*6).reshape(-1,3,2)
        for tri in a: draw.polygon(pixels(tri),['#142c43','#334352','#24504b'][i])
        if i:
            polys=g.polygons(a);mask=g.intersects(zone,polys)
            pieces=g.constrained_delaunay_triangles(g.difference(polys[mask],cut))
            vertices=g.get_coordinates(pieces).reshape(-1,4,2)[:,:3,:]
            a=np.concatenate([a[~mask],vertices])
        write('i',len(a));a.astype('<f4').tofile(out)
    # Each unbroken quay segment must stay outside the tunnel openings.
    banks=[]
    for _ in range(read('i')[0]):
        p=np.fromfile(f,'<f4',read('H')[0]*2).reshape(-1,2)
        if len(p)>1: banks.extend(g.get_coordinates(part) for part in g.get_parts(g.LineString(p).difference(cut)))
    write('i',len(banks))
    for p in banks: write('H',len(p));p.astype('<f4').tofile(out)
    for _ in range(read('i')[0]): f.seek(read('fH')[1]*8,1)
    streets=[]
    if central:
        network=((row[2],row[4],row[6]) for row in json.loads((proposal/'road_extract.json').read_bytes())['records'])
    else: network=json.loads(Path('logs/hk-night/network.json').read_bytes())
    for name,level,pts in network:
        if int(level)!=0: continue
        p=np.array(pts) if central else (np.array(pts)-[835000,819000])*[1,-1]
        road=g.LineString(p)
        if not near.intersects(road):continue
        draw.line(pixels(p),fill='#657788',width=2)
        for part in g.get_parts(road.difference(zone)):
            if part.length>0.1:streets.append(g.get_coordinates(part))
    write('i',len(streets))
    for p in streets:
        write('fH',6.6,len(p));p.astype('<f4').tofile(out)
    out.write(f.read())
    chart.resize((750,750),Image.Resampling.LANCZOS).save(r/'night-chart.png')
    print('surface streets',len(streets))
