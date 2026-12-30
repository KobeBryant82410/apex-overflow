"""Bake high-detail grass roots from Geneva's vector parks and street network.

Run after tools/02_maps/switzerland/build_geneva.py:

    python -m pip install numpy==2.4.6 scipy==1.18.1 shapely==2.2.0
    python tools/02_maps/switzerland/build_geneva_grass.py ../slop-geneva

No orthophoto, water mask or photogrammetry mesh is read. Grass placement is
derived only from land-use polygons, surveyed roads and building footprints.
"""

import argparse
import json
from pathlib import Path
import struct
from tempfile import TemporaryDirectory

import numpy as np
from scipy.spatial import cKDTree
import shapely
from shapely.geometry import LineString, Polygon

from build_geneva import read_circuit


def outline(item):
    exterior = np.asarray(item["ring"]).reshape(-1, 2)
    holes = [np.asarray(hole).reshape(-1, 2) for hole in item["holes"]]
    return Polygon(exterior, holes).buffer(0)


def surveyed_roads(path):
    # GRWY v1. Keep holes that form grass strips within large junctions.
    data = path.read_bytes()
    tag, version, count, points = struct.unpack_from("<4siii", data)
    if tag != b"GRWY" or version != 1:
        raise ValueError(f"Unexpected Geneva road survey: {path}")
    offsets = np.frombuffer(data, "<u4", count + 1, 40)
    padded = (count + 3) & ~3
    classes = 40 + offsets.nbytes
    holes = np.frombuffer(data, "u1", count, classes + padded)
    xy = np.frombuffer(data, "<f4", points * 2, classes + 2 * padded).reshape(-1, 2)
    rings = np.split(xy, offsets[1:-1])
    start = 0
    for end in [*np.flatnonzero(holes[1:] == 0) + 1, count]:
        yield Polygon(rings[start], rings[start + 1:end]).buffer(0)
        start = end


def green_space(source, circuit):
    script = (source / "js/geneva-geodata.js").read_text(encoding="utf-8-sig")
    city = json.JSONDecoder().raw_decode(script[script.index("{"):])[0]
    # The paved shoulder and sidewalk extend 7.62 m from the centreline.
    corridor = circuit.buffer(37).difference(circuit.buffer(7.8))
    kinds = {"park", "grass", "garden", "grassland", "wood", "meadow", "recreation_ground"}
    parks = [outline(item) for item in city["parks"] if item["kind"] in kinds]
    lawn = shapely.union_all(parks).intersection(corridor)
    shapely.prepare(corridor)
    obstacles = [outline(item) for item in city["buildings"] + city["water"]]
    obstacles.extend(outline(item) for item in city["parks"] if item["kind"] not in kinds)
    obstacles.extend(surveyed_roads(source / "data/geneva-roadway.bin"))
    # The road survey excludes paths, steps, cycleways and rail beds inside parks.
    for way in city["roads"] + city["railways"]:
        if way["tunnel"]:
            continue
        path = LineString(np.asarray(way["pts"]).reshape(-1, 2))
        width = way.get("width", 3.0)
        if corridor.intersects(path.envelope.buffer(width * 0.5, quad_segs=1)):
            obstacles.append(path.buffer(width * 0.5, quad_segs=3))
    nearby = [item for item in obstacles if corridor.intersects(item)]
    # Leave room for the outermost blades, including their wind excursion.
    clear = corridor.difference(shapely.union_all(nearby)).buffer(-0.65, quad_segs=3)
    mapped = lawn.intersection(clear)
    trunks = cKDTree([(item["x"], item["z"]) for item in city["trees"]])
    return mapped, trunks


def candidates(lawns):
    rng = np.random.default_rng(1201)
    groups = []
    for patch in shapely.get_parts(lawns):
        if patch.area < 0.7:
            continue
        west, north, east, south = patch.bounds
        # Stagger rows so adjacent tufts overlap without sparse square corners.
        grid = np.mgrid[west:east:0.795, north:south:0.689]
        grid[0, :, 1::2] += 0.3975
        grid = grid.reshape(2, -1).T
        grid += rng.uniform(-0.105, 0.105, grid.shape)
        groups.append(grid[shapely.contains_xy(patch, *grid.T)])
    if not groups:
        raise ValueError("No green space intersects the circuit")
    return np.vstack(groups)


def main():
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("source", type=Path, help="slop-geneva checkout")
    default = Path(__file__).resolve().parents[3] / "engine/assets/models/geneva"
    parser.add_argument("--output", type=Path, default=default)
    parser.add_argument("--route", type=Path, default=Path(__file__).with_name("geneva_circuit.path"))
    args = parser.parse_args()
    circuit, _ = read_circuit(args.route)
    lawns, trunks = green_space(args.source, circuit)
    points = candidates(lawns)
    points = points[trunks.query(points)[0] > 0.95]
    print(f"{lawns.area:,.0f} m² of grass, {len(points):,} clumps", flush=True)
    roots = np.column_stack((points[:, 0], np.full(len(points), 4.76), points[:, 1])).astype("<f4")
    cells = np.floor(points / 24).astype(int)
    order = np.lexsort(cells.T)
    breaks = np.flatnonzero(np.any(np.diff(cells[order], axis=0), axis=1)) + 1
    groups = np.split(roots[order], breaks)
    args.output.mkdir(exist_ok=True, parents=True)
    target = args.output / "grass.bin"
    with TemporaryDirectory(dir=args.output) as stage:
        temp = Path(stage) / target.name
        with temp.open("wb") as stream:
            stream.write(struct.pack("<4si", b"GVG1", len(groups)))
            for group in groups:
                stream.write(struct.pack("<i", len(group)))
                stream.write(group.tobytes())
        temp.replace(target)
    print(f"{len(groups)} grass tiles, {target} ({target.stat().st_size:,} bytes)")


if __name__ == "__main__":
    main()
