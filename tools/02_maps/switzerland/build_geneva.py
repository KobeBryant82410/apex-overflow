"""Build the texture-free Geneva district from a pinned slop-geneva checkout.

Run from the repository root. Requires Python 3.12.

    git clone https://github.com/emmanpi/slop-geneva.git ../slop-geneva
    git -C ../slop-geneva checkout 94f8819bc6c75e99938b831f8d5fde7e1db13457
    python -m pip install numpy==2.4.6 scipy==1.18.1 shapely==2.2.0
    python tools/02_maps/switzerland/build_geneva.py ../slop-geneva

Only vector/binary survey data is read. No photogrammetry GLBs, orthophotos,
water masks or image textures are produced or copied into the game.
"""

import argparse
import json
from pathlib import Path
from shutil import copyfile
import struct
from tempfile import TemporaryDirectory

import numpy as np
from scipy.spatial import cKDTree
import shapely
from shapely.geometry import LineString, Polygon, box
from shapely.geometry.polygon import orient


def read_circuit(path):
    """Read 2 m samples in local LV95 coordinates (E - 2500000, 1118000 - N)."""
    points = np.loadtxt(path, delimiter=",")
    if points.ndim != 2 or points.shape[1] != 2 or not np.isfinite(points).all():
        raise ValueError(f"Invalid circuit coordinates in {path}")
    line = LineString([*points, points[0]])
    if not line.is_ring or np.any(np.all(points == np.roll(points, 1, axis=0), axis=1)):
        raise ValueError(f"Expected a simple closed circuit in {path}")
    return line, cKDTree(points)


def distances_to_route(route, positions):
    # Project onto both adjoining segments so a vertex midway between route
    # samples gets exactly the same clearance as a vertex next to a sample.
    distances, nearest = route.query(positions)
    origins = route.data[nearest]
    delta = positions - origins
    for direction in (-1, 1):
        edge = route.data[(nearest + direction) % route.n] - origins
        projection = np.sum(delta * edge, axis=1) / np.sum(edge * edge, axis=1)
        residual = delta - np.clip(projection, 0, 1)[:, None] * edge
        distances = np.minimum(distances, np.linalg.norm(residual, axis=1))
    return distances


def polygons(features, tolerance, minimum_area, exclusion=None):
    for item in features:
        ring = np.array(item["ring"]).reshape(-1, 2)
        poly = Polygon(ring).buffer(0).simplify(tolerance)
        if exclusion is not None:
            if poly.area < minimum_area:
                continue
            if exclusion.intersects(poly):
                poly = poly.difference(exclusion)
        for part in shapely.get_parts(poly):
            if part.geom_type != "Polygon" or part.area < minimum_area:
                continue
            height = 0
            if exclusion is not None:
                part = orient(part, 1)
                height = max(3, item["h"] or 8)
            yield height, np.array(part.exterior.coords)[:-1]


def water_region(features):
    # Harbour and lake outlines overlap. Subtract the complete set of island
    # rings after merging, so a second outline cannot refill the same island.
    outlines = []
    islands = []
    for feature in features:
        outlines.append(Polygon(np.asarray(feature["ring"]).reshape(-1, 2)).buffer(0))
        for hole in feature.get("holes", []):
            islands.append(Polygon(np.asarray(hole).reshape(-1, 2)).buffer(0))
    return shapely.union_all(outlines).difference(shapely.union_all(islands))


def write_district(destination, city, line, route):
    # Every city block is a clean procedural solid. Only the racing corridor
    # is cleared from the source footprints.
    exclusion = line.buffer(7.7)
    shapely.prepare(exclusion)
    buildings = list(polygons(city["buildings"], 0.08, 8, exclusion))
    basin = water_region(city["water"])
    triangles = shapely.get_parts(shapely.constrained_delaunay_triangles(basin))
    water = [(0, np.array(t.exterior.coords)[:3]) for t in triangles]
    banks = basin.boundary.intersection(box(-1690, -3290, 2290, 1490)).difference(line.buffer(9))
    water.extend((1, np.array(edge.coords)) for edge in shapely.get_parts(banks)
                 if edge.geom_type == "LineString")
    roads = [(road["width"], np.array(road["pts"]).reshape(-1, 2))
             for road in city["roads"] if road["width"] >= 4 and not road["tunnel"]]
    trees = np.array([(t["x"], t["z"], min(15, max(6, t["h"] or 10))) for t in city["trees"]])
    distances = distances_to_route(route, trees[:, :2])
    trees = trees[(distances > 14) & (distances < 83)][::2]
    with destination.open("wb") as stream:
        stream.write(b"GVA2")
        for group in (buildings, water, roads):
            stream.write(struct.pack("<i", len(group)))
            for dimension, points in group:
                stream.write(struct.pack("<fi", dimension, len(points)))
                stream.write(points.astype("<f4").tobytes())
        stream.write(struct.pack("<i", len(trees)))
        stream.write(trees.astype("<f4").tobytes())
    print(f"{len(buildings)} buildings, {len(water)} water polygons, {len(roads)} roads, {len(trees)} trees")


def main():
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("source", type=Path, help="slop-geneva checkout")
    default = Path(__file__).resolve().parents[3] / "engine/assets/models/geneva"
    parser.add_argument("--output", type=Path, default=default)
    parser.add_argument("--route", type=Path, default=Path(__file__).with_name("geneva_circuit.path"))
    args = parser.parse_args()
    source = (args.source / "js/geneva-geodata.js").read_text(encoding="utf-8-sig")
    city = json.JSONDecoder().raw_decode(source[source.index("{"):])[0]
    line, route = read_circuit(args.route)
    args.output.parent.mkdir(parents=True, exist_ok=True)
    args.output.mkdir(exist_ok=True)
    with TemporaryDirectory(dir=args.output.parent) as temp:
        stage = Path(temp)
        write_district(stage / "district.bin", city, line, route)
        for name in ("roadway.bin", "roadmarks.bin", "facades.json", "streetlights.bin"):
            copyfile(args.source / "data" / f"geneva-{name}", stage / name)
        copyfile(args.source / "data/swissbuildings3d/index.json", stage / "swiss-index.json")
        copyfile(args.route, stage / "circuit.path")
        (stage / ".gdignore").touch()
        for file in stage.iterdir():
            file.replace(args.output / file.name)
    print(f"{line.length:.2f} m circuit in {args.output}")


if __name__ == "__main__":
    main()
