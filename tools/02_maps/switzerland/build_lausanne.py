"""Bake the Ouchy loop. Requires mapbox-vector-tile, scipy, numpy, networkx, shapely and Pillow."""
from pathlib import Path
import math, gzip, tempfile, struct, urllib.request
import numpy as np
import shapely as sh
from shapely.geometry import shape
from scipy.spatial import cKDTree
from scipy.ndimage import gaussian_filter1d
import networkx as nx
import mapbox_vector_tile
from PIL import Image, ImageDraw

cache = Path(tempfile.gettempdir())
assets = Path(__file__).resolve().parents[3] / 'release/godot/assets'
root = assets / 'models/lausanne'
url = 'https://tiles.openfreemap.org/planet/20261227_080001_pt/14/{}/{}.pbf'
scale = 40075016.686 * math.cos(math.radians(46.515)) / 16384
center = np.array([8493.647644444445, 5794.901830682891])
streets, blocks, lakes, greens = [], [], [], []
graph = nx.Graph()
widths = dict(primary=11, secondary=9, tertiary=8, minor=6, service=4)
for x in range(8492, 8495):
    for y in range(5793, 5796):
        file = cache / f'ls-{x}-{y}.pbf'
        if not file.exists():
            urllib.request.urlretrieve(url.format(x, y), file)
        data = file.read_bytes()
        if data[:2] == bytes([31,139]):
            data = gzip.decompress(data)
        tile = mapbox_vector_tile.decode(data, default_options={'y_coord_down': True})
        for layer in ['transportation', 'building', 'water', 'landcover', 'park']:
            if layer not in tile:
                continue
            extent = tile[layer]['extent']
            for feature in tile[layer]['features']:
                info = feature['properties']
                kind = info.get('class')
                if layer == 'transportation' and (kind not in widths or info.get('brunnel') == 'tunnel'):
                    continue
                if layer == 'landcover' and kind not in ('grass', 'wood'):
                    continue
                geom = sh.transform(shape(feature['geometry']), lambda p: np.round((p / extent + [x,y] - center) * scale, 2))
                for part in sh.get_parts(geom):
                    if isinstance(part, sh.LineString) and layer == 'transportation':
                        width = widths[kind]
                        streets.append((width, part))
                        if width >= 6:
                            for a,b in zip(part.coords, list(part.coords)[1:]):
                                if a != b:
                                    graph.add_edge(a,b,weight=math.dist(a,b)*(1+0.12*(11-width)))
                    elif isinstance(part, sh.Polygon) and part.area > 12:
                        poly = part.buffer(0)
                        if layer == 'building':
                            blocks.append((info.get('render_height', 12), poly))
                        elif layer == 'water':
                            lakes.append(poly)
                        else:
                            greens.append(poly)

core = graph.subgraph(max(nx.biconnected_components(graph), key=len))
nodes = list(core)
anchors = [(-200,820),(-1000,810),(-1730,635),(-1880,-50),(-1360,-730),(-1020,-1430),(-500,-2100),(-200,-1610),(530,-1250),(1260,-1140),(1630,-400),(1130,250),(930,910),(200,830)]
stops = [nodes[i] for i in cKDTree(nodes).query(anchors)[1]]
path = []
for a,b in zip(stops, stops[1:]+stops[:1]):
    for point in nx.shortest_path(core,a,b,weight='weight')[:-1]:
        if point in path:
            path = path[:path.index(point)]
        path.append(point)
# Resolve grade crossings on the flat street deck and open tight hairpins.
polygon = max(sh.get_parts(sh.make_valid(sh.Polygon(path))), key=lambda p:p.area)
polygon = polygon.buffer(40).buffer(-85).buffer(45)
line = max(sh.get_parts(polygon), key=lambda p:p.area).exterior
pts = sh.get_coordinates(sh.line_interpolate_point(line, np.arange(0,line.length,2)))
pts = gaussian_filter1d(pts, 11, axis=0, mode='wrap')
route = sh.LinearRing(pts)
a = pts - np.roll(pts,1,axis=0)
b = np.roll(a,-1,axis=0)
radius = np.linalg.norm(a,axis=1)*np.linalg.norm(b,axis=1)*np.linalg.norm(a+b,axis=1)/(2*abs(a[:,0]*b[:,1]-a[:,1]*b[:,0])+1e-12)
print('route',len(nodes),stops, route.length,route.is_simple,radius.min(),route.bounds, len(blocks), len(greens))

assert route.is_simple and radius.min()>30 and 15000 < route.length < 15300
assert route.distance(sh.union_all(lakes)) > 9
start = np.argmin(np.linalg.norm(pts - [-120,850],axis=1) + 25000/np.maximum(radius,1))
pts = np.roll(pts,-start,axis=0)
print('start',pts[0], 'water overlap',route.intersection(sh.union_all(lakes)).length)
root.mkdir(parents=True, exist_ok=True)
np.savetxt(root/'circuit.path', pts, delimiter=',',fmt='%.3f')
zone = route.buffer(540)
keepout = route.buffer(10.5)
sh.prepare(zone)
sh.prepare(keepout)
buildings = []
seen = set()
rng = np.random.default_rng(1006)
for h,g in blocks:
    if not sh.intersects(zone,g) or sh.intersects(keepout,g):
        continue
    for p in sh.get_parts(g.simplify(.6)):
        if p.area < 30 or p.wkb in seen or sh.intersects(keepout, sh.Polygon(p.exterior)):
            continue
        seen.add(p.wkb)
        height = h if h and h != 5 else rng.uniform(8,20)
        buildings.append((np.clip(height,4,60),sh.orient_polygons(p).exterior.coords[:-1]))
water = sh.union_all(lakes).simplify(1.5)
shore = [(0,p.exterior.coords[:-1]) for p in sh.get_parts(water) if p.area > 100]
roads = [(w,l.coords) for w,l in streets if sh.intersects(zone,l)]
park = sh.union_all(greens).intersection(route.buffer(180)).difference(keepout).difference(water)
park = park.difference(sh.union_all([sh.Polygon(b) for _,b in buildings]).buffer(2))
park = park.difference(sh.union_all([l.buffer(w/2+1) for w,l in streets if sh.intersects(zone,l)]))
sh.prepare(park)
samples = rng.uniform(route.bounds[:2],route.bounds[2:],(350000,2))
samples = samples[sh.contains_xy(park,*samples.T)]
trees = samples[::max(1,len(samples)//1500)]
# Street trees in open sidewalk pockets outside mapped park polygons.
clear = route.buffer(19).difference(route.buffer(11)).difference(water.buffer(3))
clear = clear.difference(sh.union_all([sh.Polygon(b) for _,b in buildings]).buffer(3))
clear = clear.difference(sh.union_all([l.buffer(w/2+1.8) for w,l in streets if sh.intersects(zone,l)]))
sh.prepare(clear)
extra = []
for d in np.arange(12, route.length-12, 23):
    a,b = [np.array(route.interpolate(d+k).coords[0]) for k in (-1,1)]
    tangent = (b-a)/max(np.linalg.norm(b-a),.001)
    for side in (-1,1):
        point = (a+b)/2 + side*np.array([-tangent[1],tangent[0]])*rng.uniform(12,17)
        if sh.contains_xy(clear,*point): extra.append(point)
if extra: trees = np.vstack((trees,extra))
print('buildings, water, roads, trees, grass',len(buildings),len(shore),len(roads),len(trees),len(samples))
with (root/'district.bin').open('wb') as out:
    out.write(b'GVA2')
    for items in (buildings,shore,roads):
        out.write(struct.pack('<i',len(items)))
        for h,ring in items:
            out.write(struct.pack('<fi',h,len(ring)))
            out.write(np.asarray(ring,dtype='<f4').tobytes())
    out.write(struct.pack('<i',len(trees)))
    for x,y in trees:
        out.write(struct.pack('<fff',x,y,rng.uniform(6,15)))
with (root/'grass.bin').open('wb') as out:
    cells = {}
    for x,y in samples:
        cells.setdefault((x//64,y//64),[]).append((x,4.79,y))
    out.write(struct.pack('<4si',b'GVG1',len(cells)))
    for cell in cells.values():
        out.write(struct.pack('<i',len(cell)))
        out.write(np.asarray(cell,dtype='<f4').tobytes())

# Render a route chart directly from the same coordinates as the simulation.
image = Image.new('RGB',(2048,1080),'#142739')
draw = ImageDraw.Draw(image)
def pixels(coords):
    return [tuple(p) for p in ((np.asarray(coords)-route.centroid.coords[0])*.26+[1024,524])]
for _,p in shore:
    draw.polygon(pixels(p),'#156488')
for _,p in buildings:
    draw.polygon(pixels(p),'#2c475a')
for _,p in roads:
    draw.line(pixels(p),'#426574',2)
for width,color in [(24,'#092638'),(12,'#65eddf'),(4,'#e4fff7')]:
    draw.line(pixels(route.coords),color,width)
x,y=pixels(pts[:1])[0]
draw.ellipse((x-18,y-18,x+18,y+18),fill='#ffb65b',outline='white',width=5)
image.save(root/'route-preview.jpg',quality=94)
