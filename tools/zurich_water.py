"""Clip a regular 1.25 m water grid to the surveyed shore, keeping islands dry."""
import struct
from pathlib import Path
import numpy as np
import shapely


def bake(water, output):
    step = 1.25
    tiles = 0
    faces = 0
    area = 0.0
    shapely.prepare(water)
    with output.open("wb") as f:
        f.write(b"ZHW1" + bytes(4))
        for x in range(-2100, 2100, 150):
            for z in range(-2100, 2100, 150):
                box = shapely.box(x, z, x + 150, z + 150)
                if not water.intersects(box):
                    continue
                region = water.intersection(box)
                if region.area == 0:
                    continue
                shapely.prepare(region)
                xx, zz = np.mgrid[x : x + 150 : step, z : z + 150 : step].reshape(2, -1)
                cells = shapely.box(xx, zz, xx + step, zz + step)
                full = shapely.covers(region, cells)
                border = cells[~full & shapely.intersects(region, cells)]
                origin = np.column_stack((xx[full], zz[full]))[:, None, :]
                corners = origin + step * np.array([[0, 0], [1, 0], [1, 1], [0, 1]])
                tris = corners[:, [0, 1, 2, 0, 2, 3]].reshape(-1, 3, 2)
                clipped = shapely.intersection(border, region)
                parts = shapely.get_parts(
                    shapely.constrained_delaunay_triangles(clipped)
                )
                edge = shapely.get_coordinates(parts).reshape(-1, 4, 2)[:, :3]
                triangles = np.concatenate((tris, edge)).astype("<f4")
                a, b, c = triangles.transpose(1, 0, 2)
                cross = (b[:, 0] - a[:, 0]) * (c[:, 1] - a[:, 1]) - (
                    b[:, 1] - a[:, 1]
                ) * (c[:, 0] - a[:, 0])
                area += np.abs(cross).sum(dtype=float) * 0.5
                triangles[cross < 0] = triangles[cross < 0, ::-1]
                triangles = triangles[cross != 0]
                if not len(triangles):
                    continue
                verts, ids = np.unique(
                    triangles.reshape(-1, 2), axis=0, return_inverse=True
                )
                f.write(struct.pack("<ii", len(verts), ids.size))
                f.write(verts.tobytes())
                f.write(ids.astype("<i4").tobytes())
                tiles += 1
                faces += len(triangles)
        f.seek(4)
        f.write(struct.pack("<i", tiles))
    print("water tiles, faces, area, source", tiles, faces, area, water.area)
    assert abs(area - water.area) < 1.0
