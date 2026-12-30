"""Generate one-to-one facade light strips from official mesh feature edges."""
import collections
import json
import math
from pathlib import Path

import numpy as np

BASE = Path("logs/hk-landmark-prep")
OUT = BASE / "light_strips"
MODELS = BASE / "central-b/assets/models/hongkong/workshop"
PRIMARY = json.loads((BASE / "download_manifest.json").read_bytes())["primary"]


def node_matrix(node):
    if "matrix" in node:
        return np.array(node["matrix"], dtype=float).reshape(4, 4).T
    x, y, z, w = node.get("rotation", [0, 0, 0, 1])
    scale = node.get("scale", [1, 1, 1])
    matrix = np.eye(4)
    matrix[:3, :3] = np.array([
        [1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w)],
        [2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w)],
        [2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)],
    ]) * np.array(scale)
    matrix[:3, 3] = node.get("translation", [0, 0, 0])
    return matrix


def load_geometry(model_id):
    folder = MODELS / model_id
    doc = json.loads((folder / f"{model_id}.gltf").read_text(encoding="utf-8"))
    blobs = [(folder / b["uri"]).read_bytes() for b in doc["buffers"]]

    def accessor(index):
        acc = doc["accessors"][index]
        view = doc["bufferViews"][acc["bufferView"]]
        blob = blobs[view.get("buffer", 0)]
        offset = acc.get("byteOffset", 0) + view.get("byteOffset", 0)
        stride = view.get("byteStride")
        dtype, size = {5126: ("<f4", 4), 5125: ("<u4", 4), 5123: ("<u2", 2), 5121: ("u1", 1)}[acc["componentType"]]
        count = {"SCALAR": 1, "VEC2": 2, "VEC3": 3, "VEC4": 4}[acc["type"]]
        if stride:
            raw = np.array([np.frombuffer(blob, dtype=dtype, count=count, offset=offset + i * stride) for i in range(acc["count"])])
        else:
            raw = np.frombuffer(blob, dtype=dtype, count=acc["count"] * count, offset=offset).reshape(acc["count"], count)
        return raw.astype(np.int64) if size != 4 or dtype != "<f4" else raw.astype(np.float64)

    vertices, triangles, shift = [], [], 0

    def walk(index, parent):
        nonlocal shift
        node = doc["nodes"][index]
        world = parent @ node_matrix(node)
        if "mesh" in node:
            for prim in doc["meshes"][node["mesh"]]["primitives"]:
                if prim.get("mode", 4) != 4:
                    continue
                pos = accessor(prim["attributes"]["POSITION"])
                pos = pos @ world[:3, :3].T + world[:3, 3]
                tri = accessor(prim["indices"]).reshape(-1, 3) + shift
                shift += len(pos)
                vertices.append(pos)
                triangles.append(tri)
        for child in node.get("children", []):
            walk(child, world)

    roots = [i for i in range(len(doc["nodes"])) if not any(i in n.get("children", []) for n in doc["nodes"])]
    for root in roots:
        walk(root, np.eye(4))
    return np.vstack(vertices) + np.array([-835000, 0, 819000]), np.vstack(triangles)


def sharp_edges(vertices, triangles):
    tri = vertices[triangles]
    normals = np.cross(tri[:, 1] - tri[:, 0], tri[:, 2] - tri[:, 0])
    lengths = np.linalg.norm(normals, axis=1)
    normals[lengths > 1e-8] /= lengths[lengths > 1e-8, None]
    edge_faces = collections.defaultdict(list)
    for fi, row in enumerate(triangles):
        for a, b in ((row[0], row[1]), (row[1], row[2]), (row[2], row[0])):
            edge_faces[(min(int(a), int(b)), max(int(a), int(b)))].append(fi)
    edges = []
    for (a, b), faces in edge_faces.items():
        p, q = vertices[a], vertices[b]
        seg_len = float(np.linalg.norm(q - p))
        if seg_len < 2.5:
            continue
        d = (q - p) / seg_len
        if d[1] < 0 or (abs(d[1]) < 1e-6 and (d[0] < 0 or (abs(d[0]) < 1e-6 and d[2] < 0))):
            p, q, d = q, p, -d
        if len(faces) == 1:
            normal, angle = normals[faces[0]], 90.0
        else:
            n0, n1 = normals[faces[0]], normals[faces[1]]
            angle = math.degrees(math.acos(float(np.clip(n0 @ n1, -1, 1))))
            normal = n0 + n1
            norm = np.linalg.norm(normal)
            normal = normal / norm if norm > 1e-6 else n0
        if angle < 26:
            continue
        edges.append(dict(p=p, q=q, d=d, length=seg_len, n=normal))
    return edges


def merge_lines(edges, axis_mode):
    groups = collections.defaultdict(list)
    for edge in edges:
        mid = (edge["p"] + edge["q"]) * 0.5
        d = edge["d"]
        if axis_mode == "vertical":
            key = (round(mid[0] / 1.8), round(mid[2] / 1.8))
            t0, t1 = edge["p"][1], edge["q"][1]
        elif axis_mode == "horizontal":
            horizontal_d = np.array([d[0], 0, d[2]])
            hn = np.linalg.norm(horizontal_d)
            if hn < 1e-5:
                continue
            horizontal_d /= hn
            if horizontal_d[0] < 0 or (abs(horizontal_d[0]) < 1e-6 and horizontal_d[2] < 0):
                horizontal_d = -horizontal_d
            angle = round(math.atan2(horizontal_d[2], horizontal_d[0]) / math.radians(5))
            perp = np.array([-horizontal_d[2], 0, horizontal_d[0]])
            key = (round(mid[1] / 1.4), angle, round(float(mid @ perp) / 1.8))
            t0, t1 = sorted((float(edge["p"] @ horizontal_d), float(edge["q"] @ horizontal_d)))
            edge = dict(edge, d=horizontal_d)
        else:
            az = np.round(d / 0.035).astype(int)
            perp1 = np.cross(d, np.array([0, 1, 0] if abs(d[1]) < 0.9 else [1, 0, 0]))
            perp1 /= np.linalg.norm(perp1)
            perp2 = np.cross(d, perp1)
            key = (tuple(az), round(float(mid @ perp1) / 2.0), round(float(mid @ perp2) / 2.0))
            t0, t1 = sorted((float(edge["p"] @ d), float(edge["q"] @ d)))
        groups[key].append((t0, t1, edge))

    merged = []
    for items in groups.values():
        items.sort(key=lambda x: x[0])
        runs = []
        for t0, t1, edge in items:
            if not runs or t0 > runs[-1][1] + 2.2:
                runs.append([t0, t1, [(t1 - t0, edge)]])
            else:
                runs[-1][1] = max(runs[-1][1], t1)
                runs[-1][2].append((t1 - t0, edge))
        for t0, t1, parts in runs:
            length = t1 - t0
            if length < 6:
                continue
            direction = parts[0][1]["d"]
            normal = sum(w * e["n"] for w, e in parts)
            nn = np.linalg.norm(normal)
            normal = normal / nn if nn > 1e-6 else parts[0][1]["n"]
            if axis_mode == "vertical":
                mid = parts[0][1]["p"] * 0.5 + parts[0][1]["q"] * 0.5
                p0 = np.array([mid[0], t0, mid[2]])
                p1 = np.array([mid[0], t1, mid[2]])
            else:
                p0 = parts[0][1]["p"] + direction * (t0 - float(parts[0][1]["p"] @ direction))
                p1 = parts[0][1]["p"] + direction * (t1 - float(parts[0][1]["p"] @ direction))
            merged.append(dict(p0=p0, p1=p1, n=normal, length=float(np.linalg.norm(p1 - p0))))
    return merged


def spaced(candidates, limit, separation):
    chosen = []
    for cand in sorted(candidates, key=lambda e: e["length"], reverse=True):
        mid = (cand["p0"] + cand["p1"]) * 0.5
        if any(np.linalg.norm((other["p0"] + other["p1"]) * 0.5 - mid) < separation for other in chosen):
            continue
        chosen.append(cand)
        if len(chosen) >= limit:
            break
    return chosen


def strip_list(items, color, width, energy, offset=0.38):
    out = []
    for e in items:
        out.append(dict(p0=[round(float(v), 3) for v in e["p0"]], p1=[round(float(v), 3) for v in e["p1"]],
                        n=[round(float(v), 5) for v in e["n"]], w=width, color=color, energy=energy, offset=offset))
    return out


ROUTE = np.loadtxt(BASE / "central-b-xy.csv", delimiter=",")


def build():
    targets = {t["key"]: t for t in json.loads((BASE / "targets.json").read_bytes())}
    specs = {}
    for key, model_id in PRIMARY.items():
        if key in ("palace_museum", "xiqu_centre", "cultural_centre", "clock_tower", "m_plus", "observation_wheel"):
            continue
        vertices, triangles = load_geometry(model_id)
        edges = sharp_edges(vertices, triangles)
        mn, mx = vertices.min(0), vertices.max(0)
        height = float(mx[1] - mn[1])
        center = np.array([(mn[0] + mx[0]) * 0.5, mn[1], (mn[2] + mx[2]) * 0.5])
        vert = merge_lines([e for e in edges if abs(e["d"][1]) > 0.985], "vertical")
        horiz = merge_lines([e for e in edges if abs(e["d"][1]) < 0.08], "horizontal")
        diag = merge_lines([e for e in edges if 0.24 < abs(e["d"][1]) < 0.96], "diag")
        strips = []

        def vpick(min_len, limit, sep):
            return spaced([e for e in vert if e["length"] >= min_len], limit, sep)

        def hpick(y0, y1, min_len, limit, sep=8):
            return spaced([e for e in horiz if y0 <= (e["p0"][1] + e["p1"][1]) * 0.5 <= y1 and e["length"] >= min_len], limit, sep)

        def dpick(y0, y1, min_len, limit, sep=12):
            return spaced([e for e in diag if y0 <= (e["p0"][1] + e["p1"][1]) * 0.5 <= y1 and e["length"] >= min_len], limit, sep)

        if key == "boc":
            strips += strip_list(dpick(mn[1] + 30, mx[1], 25, 62, 9), "#d6f5ff", 0.58, 4.2, 0.48)
            strips += strip_list(vpick(70, 14, 12), "#eefbff", 0.52, 3.4, 0.45)
        elif key == "ifc2":
            strips += strip_list(vpick(110, 42, 7), "#ffe9c4", 0.36, 2.5, 0.42)
            strips += strip_list(hpick(mn[1] + height * 0.91, mx[1] + 1, 10, 34, 5), "#ffe2a8", 0.62, 3.6, 0.55)
        elif key == "ifc1":
            strips += strip_list(vpick(65, 24, 9), "#fff0d4", 0.36, 2.4, 0.4)
            strips += strip_list(hpick(mn[1] + height * 0.9, mx[1] + 1, 10, 20, 6), "#ffe4b5", 0.5, 3.0, 0.5)
        elif key == "hsbc":
            bands = hpick(mn[1] + 20, mx[1] - 4, 18, 64, 9)
            strips += strip_list(bands, "#ffd89e", 0.40, 2.7, 0.48)
            strips += strip_list(vpick(45, 12, 14), "#ffe8c4", 0.46, 2.6, 0.5)
        elif key == "cheung_kong":
            strips += strip_list(vpick(height * 0.42, 20, 11), "#e3f3ff", 0.44, 2.8, 0.42)
            strips += strip_list(hpick(mn[1] + height * 0.94, mx[1] + 1, 12, 24, 6), "#f2f9ff", 0.62, 3.5, 0.5)
        elif key in ("lippo_t1", "lippo_t2"):
            strips += strip_list(vpick(26, 32, 6), "#b9e8ff", 0.44, 3.1, 0.42)
            strips += strip_list(hpick(mn[1] + height * 0.92, mx[1] + 1, 10, 22, 5), "#d8f3ff", 0.52, 3.4, 0.48)
        elif key == "central_plaza":
            strips += strip_list(vpick(45, 22, 11), "#ff6ec7", 0.45, 3.2, 0.44)
            strips += strip_list(hpick(mn[1] + height * 0.78, mx[1] * 0.9, 12, 20, 8), "#c58cff", 0.48, 3.0, 0.45)
            strips += strip_list(dpick(mn[1] + height * 0.74, mx[1] + 1, 14, 28, 8), "#ffd166", 0.52, 3.8, 0.55)
        elif key == "the_center":
            strips += strip_list(vpick(height * 0.28, 34, 9), "#4be3ff", 0.42, 3.2, 0.44)
            strips += strip_list(hpick(mn[1] + height * 0.76, mx[1] + 1, 12, 24, 9), "#ff5fd2", 0.5, 3.4, 0.48)
        elif key == "icc":
            strips += strip_list(vpick(height * 0.34, 24, 14), "#cbe8ff", 0.44, 2.8, 0.45)
            strips += strip_list(hpick(mn[1] + height * 0.91, mx[1] + 1, 12, 30, 6), "#e4f3ff", 0.62, 3.5, 0.52)
        elif key == "jardine":
            strips += strip_list(vpick(height * 0.6, 4, 30), "#ffe8c8", 0.38, 2.0, 0.4)
            strips += strip_list(hpick(mn[1] + height * 0.97, mx[1] + 1, 12, 16, 8), "#ffe8c8", 0.45, 2.5, 0.5)
        elif key == "hopewell":
            strips += strip_list(vpick(height * 0.4, 16, 14), "#ffd08a", 0.42, 2.7, 0.45)
            strips += strip_list(hpick(mn[1] + height * 0.86, mx[1] + 1, 10, 24, 7), "#ffe0a8", 0.5, 3.2, 0.5)
        elif key == "hkcec":
            # Follow the curved roof eave: keep outer radial roof edges in azimuth bins.
            candidates = [e for e in horiz if e["length"] >= 9 and abs((e["p0"][1] - e["p1"][1]) / max(e["length"], 1)) < 0.4
                          and (e["p0"][1] + e["p1"][1]) * 0.5 > mn[1] + height * 0.52]
            eave = []
            for angle in np.linspace(0, math.tau, 72, endpoint=False):
                bucket = []
                for e in candidates:
                    mid = (e["p0"] + e["p1"]) * 0.5
                    ang = math.atan2(mid[2] - center[2], mid[0] - center[0])
                    diff = abs((ang - angle + math.pi) % math.tau - math.pi)
                    if diff < math.radians(3.2):
                        r = math.hypot(mid[0] - center[0], mid[2] - center[2])
                        bucket.append((r, e))
                if bucket:
                    rmax = max(r for r, _ in bucket)
                    eave.extend(e for r, e in bucket if r >= rmax * 0.88)
            unique = []
            for e in eave:
                if not any(np.linalg.norm(e["p0"] - u["p0"]) < 2 and np.linalg.norm(e["p1"] - u["p1"]) < 2 for u in unique):
                    unique.append(e)
            strips += strip_list(unique[:96], "#ffe0a3", 0.55, 3.2, 0.55)

        target = targets[key]
        tx, tz = target["local_x"], target["local_z"]
        nearest = ROUTE[int(np.argmin(np.linalg.norm(ROUTE - np.array([tx, tz]), axis=1)))]
        radial = np.array([nearest[0] - center[0], 0, nearest[1] - center[2]])
        radial /= max(np.linalg.norm(radial), 1e-6)
        lights = []
        for angle_offset in (-0.42, 0.42):
            ca, sa = math.cos(angle_offset), math.sin(angle_offset)
            direction = np.array([radial[0] * ca - radial[2] * sa, 0, radial[0] * sa + radial[2] * ca])
            dist = max(110.0, height * 0.62)
            pos = center + direction * dist
            pos[1] = mn[1] + height * 0.26
            aim = np.array([center[0], mn[1] + height * 0.46, center[2]])
            lights.append(dict(pos=[round(float(v), 2) for v in pos], aim=[round(float(v), 2) for v in aim],
                               color="#9fc8ff" if key in ("ifc2", "icc", "lippo_t1", "lippo_t2", "the_center") else "#ffe2bd",
                               energy=16.0, range=height * 2.3 + 260, angle=44))

        if strips:
            specs[model_id] = dict(key=key, strips=strips, lights=lights, height=round(height, 2), count=len(strips))
            print(f"{key:16s} {model_id} H={height:6.1f} strips={len(strips):3d}")
    (OUT / "light_strips_spec.json").write_text(json.dumps(specs, indent=2), encoding="utf-8")


if __name__ == "__main__":
    build()

# Emit independent overlays. Original scene resources remain byte-identical.
if __name__ == '__main__':
    import csv
    with (MODELS.parent/'routes/landmark-lights.csv').open('w',newline='') as f:
        writer=csv.writer(f)
        for model, data in json.loads((OUT/'light_strips_spec.json').read_bytes()).items():
            for s in data['strips']:
                writer.writerow([model,*s['p0'],*s['p1'],*s['n'],s['w'],s['offset'],s['color'],s['energy']])
