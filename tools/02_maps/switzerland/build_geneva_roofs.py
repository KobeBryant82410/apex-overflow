"""Fit swisstopo swissBUILDINGS3D 3.0 roofs to the baked Geneva racing district.

After build_geneva.py, using the same pinned slop-geneva checkout:
    python -m pip install DracoPy numpy pyproj scipy "shapely>=2.1"
    python tools/02_maps/switzerland/build_geneva_roofs.py ../slop-geneva
"""
import argparse
from collections import defaultdict
import json
from pathlib import Path
import struct

import DracoPy
import numpy as np
from pyproj import Transformer
from scipy.spatial.transform import Rotation
import shapely


TO_LV95 = Transformer.from_crs(4978, 2056, always_xy=True)
TO_WGS84 = Transformer.from_crs(4978, 4979, always_xy=True)


def read_district(path, signature=b"GVA2"):
    with path.open("rb") as stream:
        tag, count = struct.unpack("<4si", stream.read(8))
        if tag != signature:
            raise ValueError("Expected a GVA2 district")
        for _ in range(count):
            _, size = struct.unpack("<fi", stream.read(8))
            points = np.frombuffer(stream.read(8 * size), "<f4").reshape(-1, 2)
            yield shapely.Polygon(points).buffer(0), points[0]


def survey_roofs(path, origin=(2500000, 1118000)):
    # The pinned B3DM tiles contain a single GLB with Draco-compressed meshes.
    raw = path.read_bytes()
    tag, _, _, fj, fb, bj, bb = struct.unpack_from("<4s6I", raw)
    if tag != b"b3dm":
        raise ValueError(path)
    center = json.loads(raw[28:28 + fj])["RTC_CENTER"]
    glb = raw[28 + fj + fb + bj + bb:]
    size, = struct.unpack_from("<I", glb, 12)
    scene = json.loads(glb[20:20 + size])
    for node in scene["nodes"]:
        if "mesh" not in node:
            continue
        for primitive in scene["meshes"][node["mesh"]]["primitives"]:
            ext = primitive["extensions"]["KHR_draco_mesh_compression"]
            view = scene["bufferViews"][ext["bufferView"]]
            offset = 28 + size + view.get("byteOffset", 0)
            mesh = DracoPy.decode(glb[offset:offset + view["byteLength"]])
            # glTF Y-up -> geocentric Z-up -> local east, up, south.
            local = Rotation.from_quat(node["rotation"]).apply(mesh.points) + node["translation"]
            ecef = (local[:, [0, 2, 1]] * [1, -1, 1] + center).T
            east, north, _ = TO_LV95.transform(*ecef)
            _, _, height = TO_WGS84.transform(*ecef)
            xyz = np.column_stack((east - origin[0], height, origin[1] - north))
            faces = xyz[mesh.faces]
            normals = np.cross(faces[:, 1] - faces[:, 0], faces[:, 2] - faces[:, 0])
            upward = normals[:, 1] > 0.35 * np.linalg.norm(normals, axis=1)
            ids = mesh.get_attribute_by_unique_id(ext["attributes"]["_BATCHID"])["data"].ravel()
            groups = ids[mesh.faces[:, 0]]
            for group in np.unique(groups[upward]):
                # This release contains duplicate surfaces even within a single
                # batch. They would double the draw cost and hide boundary edges.
                yield int(group), np.unique(faces[upward & (groups == group)], axis=0)


def clip_roof(faces, footprint):
    # Each clipped vertex must stay on the original plane, including on the
    # edge of the racing corridor and the seam of the Plainpalais scan.
    projected = shapely.polygons(faces[:, :, [0, 2]])
    inside = shapely.covers(footprint, projected)
    clipped = [faces[inside]]
    for face, poly in zip(faces[~inside], projected[~inside]):
        intersection = footprint.intersection(poly)
        if intersection.area < 0.001:
            continue
        normal = np.cross(face[1] - face[0], face[2] - face[0])
        triangles = shapely.get_parts(shapely.constrained_delaunay_triangles(intersection))
        xz = shapely.get_coordinates(triangles).reshape(-1, 4, 2)[:, :3]
        xyz = np.empty((*xz.shape[:2], 3))
        xyz[:, :, [0, 2]] = xz
        xyz[:, :, 1] = face[0, 1] - (xz - face[0, [0, 2]]) @ normal[[0, 2]] / normal[1]
        clipped.append(xyz)
    result = np.concatenate(clipped)
    if len(result):
        # Rebase ellipsoid heights onto the existing building cap. Limit the
        # relief of split-level complexes while preserving their roof pitch ratios.
        y = result[:, :, 1]
        y -= y.min()
        y *= 8.0 / max(8.0, y.max())
        y += 0.08
    return result


def exposed_edges(faces):
    # Interior diagonals and ridges occur twice. Only the exposed edges need
    # a vertical return down to the cap to close a gable or a height step.
    edges = faces[:, [[0, 1], [1, 2], [2, 0]]].reshape(-1, 2, 3)
    points = np.rint(edges * 1000).astype(np.int32)
    _, ids = np.unique(points.reshape(-1, 3), axis=0, return_inverse=True)
    keys = np.sort(ids.reshape(-1, 2), axis=1)
    _, first, counts = np.unique(keys, axis=0, return_index=True, return_counts=True)
    return edges[first[counts == 1]]


def main():
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("source", type=Path, help="slop-geneva checkout")
    default = Path(__file__).resolve().parents[3] / "engine/assets/models/geneva"
    parser.add_argument("--output", type=Path, default=default)
    args = parser.parse_args()
    fit_roofs(args.source / "data/swissbuildings3d", args.output)


def fit_roofs(source, output_dir, origin=(2500000, 1118000), signature=b"GVA2"):
    args = argparse.Namespace(output=output_dir)
    tiles = json.loads((source / "index.json").read_text(encoding="utf-8-sig"))["tiles"]
    buildings, anchors = zip(*read_district(args.output / "district.bin", signature))
    index = shapely.STRtree(buildings)
    roofs = defaultdict(list)
    intersecting = set()
    matches = {}
    best_area = np.zeros(len(buildings))
    for tile in tiles:
        for group, faces in survey_roofs(source / "tiles" / tile["u"], origin):
            outline = shapely.union_all(shapely.polygons(faces[:, :, [0, 2]])).buffer(0)
            for key in index.query(outline, predicate="intersects"):
                intersecting.add(key)
                footprint = buildings[key]
                area = outline.intersection(footprint).area
                # Survey blocks and district buildings can be split differently.
                if area < max(8, 0.55 * min(outline.area, footprint.area)):
                    continue
                # facades.json uses the B3DM batch ID inside each individual tile.
                # A district footprint spanning several groups takes the largest.
                if area > best_area[key]:
                    matches[int(key)] = (tile["u"], group)
                    best_area[key] = area
                # Flat roofs already have a matching cap. Avoid a second coplanar
                # surface and keep flat terraces distinct from pitched roof faces.
                if np.ptp(faces[:, :, 1], axis=1).max() < 0.45:
                    continue
                clipped = clip_roof(faces, footprint)
                if len(clipped) and np.ptp(clipped[:, :, 1], axis=1).max() >= 0.45:
                    roofs[key].append(clipped)

    output = args.output / "roofs.bin"
    total = 0
    with output.with_suffix(".tmp").open("wb") as stream:
        stream.write(struct.pack("<4si", b"GVR1", len(roofs)))
        for key in sorted(roofs):
            faces = np.concatenate(roofs[key]).astype("<f4")
            edges = exposed_edges(faces)
            stream.write(struct.pack("<iffii", key, *anchors[key], len(faces), len(edges)))
            stream.write(faces.tobytes())
            stream.write(edges.tobytes())
            total += len(faces)
    match_file = args.output / "matches.json"
    match_file.with_suffix(".tmp").write_text(
        json.dumps(matches, sort_keys=True, separators=(",", ":")), encoding="utf-8")
    output.with_suffix(".tmp").replace(output)
    match_file.with_suffix(".tmp").replace(match_file)
    matched = matches.keys()
    print(f"{len(tiles)} tiles, {len(roofs)} buildings, {total} roof triangles in {output}")
    print(f"Retained caps: {len(matched) - len(roofs)} flat or low relief, "
          f"{len(intersecting - matched)} insufficient overlap, "
          f"{len(buildings) - len(intersecting)} outside survey geometry")
    route = shapely.LineString(np.loadtxt(args.output / "circuit.path", delimiter=","))
    nearby = set(index.query(route, predicate="dwithin", distance=85))
    print(f"Within 85 m of the circuit: {len(nearby & roofs.keys())} pitched, "
          f"{len((nearby & matched) - roofs.keys())} flat or low relief, "
          f"{len(nearby - matched)} unmatched")


if __name__ == "__main__":
    main()
