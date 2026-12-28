"""Audit a staged Open3Dhk sheet against its archive and the proposed race corridor."""
import argparse
import json
import zipfile
from pathlib import Path

import numpy as np
import shapely as geo
from PIL import Image
from scipy.spatial import cKDTree


def channel(doc, buffers, index):
    accessor = doc['accessors'][index]
    view = doc['bufferViews'][accessor['bufferView']]
    offset = view.get('byteOffset',0)+accessor.get('byteOffset',0)
    width = {'VEC3':3,'VEC2':2,'SCALAR':1}[accessor['type']]
    dtype = np.dtype({5126:'<f4',5123:'<u2',5125:'<u4',5121:'u1'}[accessor['componentType']])
    step = view.get('byteStride',width*dtype.itemsize)
    return np.ndarray((accessor['count'],width),dtype,buffer=buffers[view['buffer']],offset=offset,strides=(step,dtype.itemsize))


def audit(folder, sheet):
    directory = folder/'scene'/sheet
    path = np.loadtxt(folder/'harbour.path',delimiter=',')
    tree = cKDTree(path)
    distances = np.r_[0,np.cumsum(np.linalg.norm(np.diff(path,axis=0),axis=1))]
    corridor = geo.LinearRing(path).buffer(7)
    geo.prepare(corridor)
    report = []
    triangles = textures = 0
    with zipfile.ZipFile(folder/(sheet+'.zip')) as archive:
        files = json.loads((directory/'models.json').read_text())
        if set(files)!={name for name in archive.namelist() if name.lower().endswith('.gltf')}:
            raise ValueError('Sheet coverage mismatch')
        for entry in files:
            model = directory/entry
            doc = json.loads(model.read_bytes())
            original = json.loads(archive.read(entry))
            for node in original['scenes'][original.get('scene',0)]['nodes']:
                matrix = original['nodes'][node]['matrix']
                matrix[12] -= 835000
                matrix[14] += 819000
            for image in original.get('images',[]):
                image['mimeType'] = Image.open(model.parent/image['uri']).get_format_mimetype()
                textures += 1
            if doc!=original:
                raise ValueError(f'Unexpected transform, material or mesh edit in {entry}')
            for asset in doc['buffers']+doc.get('images',[]):
                resource = model.parent/asset['uri']
                if resource.read_bytes()!=archive.read(resource.relative_to(directory).as_posix()):
                    raise ValueError(f'Changed geometry, UV or texture bytes in {resource}')
            buffers = [(model.parent/item['uri']).read_bytes() for item in doc['buffers']]
            def inspect(index,parent):
                nonlocal triangles
                node = doc['nodes'][index]
                if {'translation','rotation','scale'}.intersection(node):
                    raise ValueError('Unsupported TRS transform')
                transform = parent @ np.array(node.get('matrix',np.eye(4))).reshape(4,4).T
                for child in node.get('children',[]):
                    inspect(child,transform)
                if 'mesh' not in node:
                    return
                for primitive in doc['meshes'][node['mesh']]['primitives']:
                    attrs = primitive['attributes']
                    points = channel(doc,buffers,attrs['POSITION'])
                    material = doc['materials'][primitive['material']]['pbrMetallicRoughness']
                    if 'baseColorTexture' in material and 'TEXCOORD_0' not in attrs:
                        raise ValueError(f'Missing texture coordinates in {entry}')
                    if 'TEXCOORD_0' in attrs:
                        uv = channel(doc,buffers,attrs['TEXCOORD_0'])
                        if len(uv)!=len(points) or not np.isfinite(uv).all():
                            raise ValueError(f'Invalid UV in {entry}')
                    faces = channel(doc,buffers,primitive['indices']).reshape(-1,3)
                    if not np.isfinite(points).all() or faces.max()>=len(points):
                        raise ValueError(f'Invalid UV or triangle in {entry}')
                    triangles += len(faces)
                    world = points@transform[:3,:3].T+transform[:3,3]
                    if not entry.startswith(('BUILDING/','INFRASTRUCTURE','VEGETATION','GENERIC')):
                        continue
                    planar = world[:,[0,2]]
                    if not corridor.intersects(geo.box(*planar.min(axis=0),*planar.max(axis=0))):
                        continue
                    polygon = planar[faces]
                    centers = polygon.mean(axis=1)
                    distance, nearest = tree.query(centers)
                    candidates = np.flatnonzero(distance<=8.1+np.linalg.norm(polygon-centers[:,None],axis=2).max(axis=1))
                    if len(candidates)==0:
                        continue
                    hits = candidates[geo.intersects(corridor,geo.linearrings(polygon[candidates]))]
                    if len(hits):
                        levels = world[faces[hits],1]
                        report.append(dict(model=entry,faces=len(hits),start_m=round(distances[nearest[hits].min()]),
                                           end_m=round(distances[nearest[hits].max()]),low_m=float(levels.min()),high_m=float(levels.max())))
            for index in doc['scenes'][doc.get('scene',0)]['nodes']:
                inspect(index,np.eye(4))
    result = dict(sheet=sheet,models=len(files),textures=textures,triangles=triangles,planar_overlap=report)
    (folder/(sheet+'.audit.json')).write_text(json.dumps(result,indent=2))
    print(sheet,len(files),'models',textures,'textures',triangles,'triangles',len(set(item['model'] for item in report)),'overlapping objects in plan view')


if __name__=='__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('folder',type=Path)
    parser.add_argument('sheets',nargs='+')
    args = parser.parse_args()
    for sheet in args.sheets:
        audit(args.folder,sheet)
