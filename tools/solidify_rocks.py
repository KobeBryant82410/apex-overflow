#!/usr/bin/env python3
"""Build watertight high-poly rock assets from the scanned rock meshes.

The source Poly Haven cliff/rock scans are open photogrammetry shells (their
boundary is the cut/underside).  This tool keeps the original scan triangles,
seals every boundary loop with a curved high-poly back cap and writes a new
static glTF + binary buffer.  The game loads the prepared assets directly, so
there is no runtime remeshing or per-frame topology rebuild.
"""

from __future__ import annotations

import collections
import copy
import json
import math
import pathlib
import struct
from typing import Dict, Iterable, List, Sequence, Tuple


ROOT = pathlib.Path(__file__).resolve().parents[1]
ROCKS = ROOT / "engine" / "ApexOverflow" / "assets" / "nature" / "rocks"

ASSETS = (
    ("mountainside", "mountainside_2k.gltf", "mountainside_solid_2k.gltf"),
    (
        "namaqualand_cliff_01",
        "namaqualand_cliff_01_2k.gltf",
        "namaqualand_cliff_01_solid_2k.gltf",
    ),
    (
        "namaqualand_cliff_02",
        "namaqualand_cliff_02_2k.gltf",
        "namaqualand_cliff_02_solid_2k.gltf",
    ),
    # rock_face_02 is a texture-only normal-map source in this project; its
    # proxy glTF mesh is never instantiated, so it is intentionally excluded.
    (
        "sand_rocks_small_01",
        "sand_rocks_small_01_2k.gltf",
        "sand_rocks_small_01_solid_2k.gltf",
    ),
)

COMPONENT_FORMATS = {
    5120: ("b", 1),
    5121: ("B", 1),
    5122: ("h", 2),
    5123: ("H", 2),
    5125: ("I", 4),
    5126: ("f", 4),
}
TYPE_COMPONENTS = {
    "SCALAR": 1,
    "VEC2": 2,
    "VEC3": 3,
    "VEC4": 4,
    "MAT2": 4,
    "MAT3": 9,
    "MAT4": 16,
}
WELD_SCALE = 10_000.0


def _read_accessor(
    gltf: dict, buffers: Sequence[bytes], accessor_index: int
) -> List[object]:
    accessor = gltf["accessors"][accessor_index]
    view = gltf["bufferViews"][accessor["bufferView"]]
    data = buffers[view.get("buffer", 0)]
    fmt, component_size = COMPONENT_FORMATS[accessor["componentType"]]
    components = TYPE_COMPONENTS[accessor["type"]]
    stride = view.get("byteStride", component_size * components)
    start = view.get("byteOffset", 0) + accessor.get("byteOffset", 0)
    pattern = "<" + fmt * components
    result: List[object] = []
    for index in range(accessor["count"]):
        values = struct.unpack_from(pattern, data, start + index * stride)
        result.append(values[0] if components == 1 else values)
    return result


def _vec_sub(a: Sequence[float], b: Sequence[float]) -> Tuple[float, float, float]:
    return (a[0] - b[0], a[1] - b[1], a[2] - b[2])


def _vec_add(a: Sequence[float], b: Sequence[float]) -> Tuple[float, float, float]:
    return (a[0] + b[0], a[1] + b[1], a[2] + b[2])


def _vec_scale(a: Sequence[float], s: float) -> Tuple[float, float, float]:
    return (a[0] * s, a[1] * s, a[2] * s)


def _dot(a: Sequence[float], b: Sequence[float]) -> float:
    return a[0] * b[0] + a[1] * b[1] + a[2] * b[2]


def _cross(a: Sequence[float], b: Sequence[float]) -> Tuple[float, float, float]:
    return (
        a[1] * b[2] - a[2] * b[1],
        a[2] * b[0] - a[0] * b[2],
        a[0] * b[1] - a[1] * b[0],
    )


def _length(a: Sequence[float]) -> float:
    return math.sqrt(_dot(a, a))


def _normalize(a: Sequence[float]) -> Tuple[float, float, float]:
    length = _length(a)
    if length <= 1e-12:
        return (0.0, 0.0, 1.0)
    return (a[0] / length, a[1] / length, a[2] / length)


def _quantize(pos: Sequence[float]) -> Tuple[int, int, int]:
    def f32(value: float) -> float:
        return struct.unpack("<f", struct.pack("<f", value))[0]

    return (
        round(f32(f32(pos[0]) * f32(WELD_SCALE))),
        round(f32(f32(pos[1]) * f32(WELD_SCALE))),
        round(f32(f32(pos[2]) * f32(WELD_SCALE))),
    )


def _topology(
    positions: Sequence[Sequence[float]], triangles: Sequence[Tuple[int, int, int]]
) -> dict:
    weld: Dict[Tuple[int, int, int], int] = {}
    welded_vertices: List[Tuple[int, int, int]] = []
    welded_positions: List[Tuple[float, float, float]] = []
    remap: List[int] = []
    for pos in positions:
        key = _quantize(pos)
        wid = weld.get(key)
        if wid is None:
            wid = len(welded_vertices)
            weld[key] = wid
            welded_vertices.append(key)
            welded_positions.append((pos[0], pos[1], pos[2]))
        remap.append(wid)

    undirected = collections.Counter()
    directed = collections.Counter()
    faces: List[Tuple[int, int, int]] = []
    for tri in triangles:
        face = (remap[tri[0]], remap[tri[1]], remap[tri[2]])
        if len(set(face)) < 3:
            continue
        faces.append(face)
        for index in range(3):
            a = face[index]
            b = face[(index + 1) % 3]
            undirected[(min(a, b), max(a, b))] += 1
            directed[(a, b)] += 1

    boundary = [edge for edge, count in undirected.items() if count == 1]
    nonmanifold = [edge for edge, count in undirected.items() if count > 2]
    return {
        "remap": remap,
        "welded": welded_vertices,
        "welded_positions": welded_positions,
        "faces": faces,
        "undirected": undirected,
        "directed": directed,
        "boundary": boundary,
        "nonmanifold": nonmanifold,
    }


def _ordered_boundary_loops(boundary: Iterable[Tuple[int, int]]) -> List[List[int]]:
    adjacency: Dict[int, List[int]] = collections.defaultdict(list)
    for a, b in boundary:
        adjacency[a].append(b)
        adjacency[b].append(a)
    visited = set()
    loops: List[List[int]] = []
    for start in sorted(adjacency):
        if start in visited:
            continue
        stack = [start]
        component = []
        visited.add(start)
        while stack:
            vertex = stack.pop()
            component.append(vertex)
            for neighbor in adjacency[vertex]:
                if neighbor not in visited:
                    visited.add(neighbor)
                    stack.append(neighbor)
        if len(component) < 3:
            continue
        if any(len(adjacency[v]) != 2 for v in component):
            continue
        loop = [component[0]]
        previous = -1
        current = component[0]
        for _ in range(len(component) - 1):
            options = [n for n in adjacency[current] if n != previous]
            nxt = options[0] if options[0] not in loop else options[-1]
            if nxt == loop[0]:
                break
            loop.append(nxt)
            previous, current = current, nxt
        if len(loop) == len(component):
            loops.append(loop)
    return loops


def _loop_newell_normal(
    positions: Sequence[Sequence[float]], loop: Sequence[int]
) -> Tuple[float, float, float]:
    normal = [0.0, 0.0, 0.0]
    for index, a_id in enumerate(loop):
        b_id = loop[(index + 1) % len(loop)]
        a = positions[a_id]
        b = positions[b_id]
        normal[0] += (a[1] - b[1]) * (a[2] + b[2])
        normal[1] += (a[2] - b[2]) * (a[0] + b[0])
        normal[2] += (a[0] - b[0]) * (a[1] + b[1])
    return (normal[0], normal[1], normal[2])


def _clean_triangles(
    positions: Sequence[Sequence[float]], indices: Sequence[int]
) -> Tuple[List[Tuple[int, int, int]], int, int]:
    weld_cache: Dict[Tuple[int, int, int], int] = {}
    seen_faces = set()
    kept: List[Tuple[int, int, int]] = []
    removed_duplicate = 0
    removed_degenerate = 0
    for i in range(0, len(indices), 3):
        tri = (indices[i], indices[i + 1], indices[i + 2])
        welded = []
        for vertex in tri:
            key = _quantize(positions[vertex])
            welded.append(weld_cache.setdefault(key, len(weld_cache)))
        if len(set(welded)) < 3:
            removed_degenerate += 1
            continue
        a, b, c = (positions[tri[0]], positions[tri[1]], positions[tri[2]])
        if _length(_cross(_vec_sub(b, a), _vec_sub(c, a))) <= 1e-12:
            removed_degenerate += 1
            continue
        key = tuple(sorted(welded))
        if key in seen_faces:
            removed_duplicate += 1
            continue
        seen_faces.add(key)
        kept.append(tri)
    return kept, removed_duplicate, removed_degenerate


def _solidify_primitive(
    positions: List[Tuple[float, float, float]],
    normals: List[Tuple[float, float, float]] | None,
    uvs: List[Tuple[float, float]] | None,
    indices: List[int],
) -> Tuple[
    List[Tuple[float, float, float]],
    List[Tuple[float, float, float]] | None,
    List[Tuple[float, float]] | None,
    List[int],
    dict,
]:
    triangles, removed_duplicate, removed_degenerate = _clean_triangles(
        positions, indices
    )
    topo = _topology(positions, triangles)
    before_boundary = len(topo["boundary"])
    before_nonmanifold = len(topo["nonmanifold"])
    loops = _ordered_boundary_loops(topo["boundary"])

    out_positions = list(positions)
    out_normals = list(normals) if normals is not None else None
    out_uvs = list(uvs) if uvs is not None else None
    out_indices: List[int] = []
    for tri in triangles:
        out_indices.extend(tri)
    cap_vertices = 0
    cap_triangles = 0

    if loops:
        bbox_min = [
            min(p[axis] for p in positions) for axis in range(3)
        ]
        bbox_max = [
            max(p[axis] for p in positions) for axis in range(3)
        ]
        bbox_diag = _length(
            tuple(bbox_max[axis] - bbox_min[axis] for axis in range(3))
        )
        edges = topo["undirected"]
        directed = topo["directed"]
        faces = topo["faces"]
        welded = topo["welded"]
        welded_positions = topo["welded_positions"]
        remap = topo["remap"]

        for loop in loops:
            # Reuse the exact source vertex positions on the first cap ring so
            # float32 round-tripping through glTF still welds the seam shut.
            loop_world = [welded_positions[v] for v in loop]

            # Surface normal near the rim (for bulge direction and fallback orientation).
            weighted_normal = [0.0, 0.0, 0.0]
            boundary_set = {tuple(sorted(edge)) for edge in topo["boundary"]}
            # Build edge -> adjacent triangle once per loop run below.
            edge_to_faces: Dict[Tuple[int, int], List[int]] = collections.defaultdict(list)
            for face_index, face in enumerate(faces):
                for corner in range(3):
                    a, b = face[corner], face[(corner + 1) % 3]
                    edge_to_faces[(min(a, b), max(a, b))].append(face_index)

            loop_adjacent = []
            for corner in range(len(loop)):
                a, b = loop[corner], loop[(corner + 1) % len(loop)]
                loop_adjacent.extend(edge_to_faces[(min(a, b), max(a, b))])
            for face_index in set(loop_adjacent):
                face = faces[face_index]
                fa = welded_positions[face[0]]
                fb = welded_positions[face[1]]
                fc = welded_positions[face[2]]
                n = _cross(_vec_sub(fb, fa), _vec_sub(fc, fa))
                weighted_normal[0] += n[0] * 0.5
                weighted_normal[1] += n[1] * 0.5
                weighted_normal[2] += n[2] * 0.5
            surface_normal = _normalize(weighted_normal)

            # Match the loop direction against adjacent triangle boundary edges.
            same_direction = 0
            opposite_direction = 0
            for corner in range(len(loop)):
                a, b = loop[corner], loop[(corner + 1) % len(loop)]
                same_direction += 1 if directed.get((a, b), 0) > 0 else 0
                opposite_direction += 1 if directed.get((b, a), 0) > 0 else 0
            if same_direction > opposite_direction:
                loop = list(reversed(loop))
                loop_world = list(reversed(loop_world))
            elif same_direction == opposite_direction:
                newell = _loop_newell_normal(loop_world, list(range(len(loop))))
                if _dot(newell, surface_normal) > 0.0:
                    loop = list(reversed(loop))
                    loop_world = list(reversed(loop_world))

            centroid = (
                sum(p[0] for p in loop_world) / len(loop_world),
                sum(p[1] for p in loop_world) / len(loop_world),
                sum(p[2] for p in loop_world) / len(loop_world),
            )
            comp_min = [
                min(p[axis] for p in loop_world) for axis in range(3)
            ]
            comp_max = [
                max(p[axis] for p in loop_world) for axis in range(3)
            ]
            comp_diag = _length(
                tuple(comp_max[axis] - comp_min[axis] for axis in range(3))
            )
            projections = [_dot(p, surface_normal) for p in positions]
            normal_extent = max(projections) - min(projections)
            bulge = min(max(0.01, 0.12 * comp_diag), 0.25 * normal_extent)
            bulge = max(bulge, 0.008 * max(comp_diag, 0.001))
            inward = _vec_scale(surface_normal, -1.0)
            cap_center = _vec_add(centroid, _vec_scale(inward, bulge))

            # Pick the best source vertex (prefer non-x seam UV) for each welded rim vertex.
            representative: Dict[int, int] = {}
            for source_index, wid in enumerate(remap):
                if wid in loop and wid not in representative:
                    representative[wid] = source_index
            ring_count = 3 if len(loop) >= 32 else 1
            ring_size = len(loop)
            base_cap_index = len(out_positions)
            boundary_uv_center = (0.0, 0.0)
            if out_uvs is not None:
                for wid in loop:
                    uv = out_uvs[representative[wid]]
                    boundary_uv_center = (
                        boundary_uv_center[0] + uv[0],
                        boundary_uv_center[1] + uv[1],
                    )
                boundary_uv_center = (
                    boundary_uv_center[0] / len(loop),
                    boundary_uv_center[1] / len(loop),
                )

            cap_ring_starts: List[int] = []
            for ring in range(ring_count + 1):
                t = ring / (ring_count + 1.0)
                smooth_t = t * t * (3.0 - 2.0 * t)
                ring_start = len(out_positions)
                cap_ring_starts.append(ring_start)
                for wid, world_pos in zip(loop, loop_world):
                    base = _vec_add(
                        _vec_scale(world_pos, 1.0 - smooth_t),
                        _vec_scale(cap_center, smooth_t),
                    )
                    # Slight dome-shaped offset toward the rock interior.
                    pos = _vec_add(base, _vec_scale(inward, bulge * t * t))
                    out_positions.append(pos)
                    if out_normals is not None:
                        out_normals.append((0.0, 0.0, 0.0))
                    if out_uvs is not None:
                        source_uv = out_uvs[representative[wid]]
                        out_uvs.append(
                            (
                                source_uv[0] * (1.0 - t)
                                + boundary_uv_center[0] * t,
                                source_uv[1] * (1.0 - t)
                                + boundary_uv_center[1] * t,
                            )
                        )
            center_index = len(out_positions)
            out_positions.append(cap_center)
            if out_normals is not None:
                out_normals.append((0.0, 0.0, 0.0))
            if out_uvs is not None:
                out_uvs.append(boundary_uv_center)

            cap_faces: List[Tuple[int, int, int]] = []
            for ring in range(ring_count):
                outer = cap_ring_starts[ring]
                inner = cap_ring_starts[ring + 1]
                for index in range(ring_size):
                    nxt = (index + 1) % ring_size
                    v0, v1 = outer + index, outer + nxt
                    w0, w1 = inner + index, inner + nxt
                    cap_faces.append((v0, v1, w1))
                    cap_faces.append((v0, w1, w0))
            last = cap_ring_starts[-1]
            for index in range(ring_size):
                nxt = (index + 1) % ring_size
                cap_faces.append((last + index, last + nxt, center_index))

            if out_normals is not None:
                accumulator = {
                    i: [0.0, 0.0, 0.0]
                    for i in range(base_cap_index, center_index + 1)
                }
                for tri in cap_faces:
                    a, b, c = (
                        out_positions[tri[0]],
                        out_positions[tri[1]],
                        out_positions[tri[2]],
                    )
                    n = _cross(_vec_sub(b, a), _vec_sub(c, a))
                    for vertex in tri:
                        acc = accumulator[vertex]
                        acc[0] += n[0]
                        acc[1] += n[1]
                        acc[2] += n[2]
                for vertex, acc in accumulator.items():
                    out_normals[vertex] = _normalize(acc)

            for tri in cap_faces:
                out_indices.extend(tri)
            cap_vertices += center_index + 1 - base_cap_index
            cap_triangles += len(cap_faces)

        out_triangles = [
            (out_indices[i], out_indices[i + 1], out_indices[i + 2])
            for i in range(0, len(out_indices), 3)
        ]
        after = _topology(out_positions, out_triangles)
        directed = after["directed"]
        wrong_direction = sum(
            1
            for (a, b), count in directed.items()
            if count == 2 and after["directed"].get((b, a), 0) != 2
        )
        stats = {
            "source_tris": len(indices) // 3,
            "clean_tris": len(triangles),
            "removed_duplicate": removed_duplicate,
            "removed_degenerate": removed_degenerate,
            "boundary_before": before_boundary,
            "nonmanifold_before": before_nonmanifold,
            "loops": len(loops),
            "cap_vertices": cap_vertices,
            "cap_tris": cap_triangles,
            "triangles": len(out_triangles),
            "boundary_after": len(after["boundary"]),
            "nonmanifold_after": len(after["nonmanifold"]),
            "same_direction_edges_after": wrong_direction,
        }
    else:
        stats = {
            "source_tris": len(indices) // 3,
            "clean_tris": len(triangles),
            "removed_duplicate": removed_duplicate,
            "removed_degenerate": removed_degenerate,
            "boundary_before": 0,
            "nonmanifold_before": before_nonmanifold,
            "loops": 0,
            "cap_vertices": 0,
            "cap_tris": 0,
            "triangles": len(triangles),
            "boundary_after": 0,
            "nonmanifold_after": before_nonmanifold,
            "same_direction_edges_after": 0,
        }
    return out_positions, out_normals, out_uvs, out_indices, stats


def _pack(gltf: dict, positions, normals, uvs, indices, bin_name: str) -> bytes:
    chunks: List[bytes] = []
    views: List[dict] = []
    accessors: List[dict] = []
    offset = 0

    def add_view(data: bytes, target: int | None = None) -> int:
        nonlocal offset
        padding = (-offset) % 4
        if padding:
            chunks.append(b"\0" * padding)
            offset += padding
        view: dict = {"buffer": 0, "byteOffset": offset, "byteLength": len(data)}
        if target is not None:
            view["target"] = target
        start = len(views)
        views.append(view)
        chunks.append(data)
        offset += len(data)
        return start

    pos_data = b"".join(
        struct.pack("<3f", p[0], p[1], p[2]) for p in positions
    )
    pos_view = add_view(pos_data, 34962)
    accessors.append(
        {
            "bufferView": pos_view,
            "componentType": 5126,
            "count": len(positions),
            "type": "VEC3",
            "min": [
                min(p[axis] for p in positions) for axis in range(3)
            ],
            "max": [
                max(p[axis] for p in positions) for axis in range(3)
            ],
        }
    )
    attributes = {"POSITION": 0}

    if normals is not None:
        norm_data = b"".join(
            struct.pack("<3f", n[0], n[1], n[2]) for n in normals
        )
        norm_view = add_view(norm_data, 34962)
        accessors.append(
            {
                "bufferView": norm_view,
                "componentType": 5126,
                "count": len(normals),
                "type": "VEC3",
            }
        )
        attributes["NORMAL"] = len(accessors) - 1
    if uvs is not None:
        uv_data = b"".join(struct.pack("<2f", u[0], u[1]) for u in uvs)
        uv_view = add_view(uv_data, 34962)
        accessors.append(
            {
                "bufferView": uv_view,
                "componentType": 5126,
                "count": len(uvs),
                "type": "VEC2",
            }
        )
        attributes["TEXCOORD_0"] = len(accessors) - 1
    index_data = b"".join(struct.pack("<I", index) for index in indices)
    index_view = add_view(index_data, 34963)
    accessors.append(
        {
            "bufferView": index_view,
            "componentType": 5125,
            "count": len(indices),
            "type": "SCALAR",
        }
    )
    index_accessor = len(accessors) - 1

    original_primitive = gltf["meshes"][0]["primitives"][0]
    primitive = {
        "attributes": attributes,
        "indices": index_accessor,
        "mode": 4,
    }
    if "material" in original_primitive:
        primitive["material"] = original_primitive["material"]
    gltf["buffers"] = [{"byteLength": offset, "uri": bin_name}]
    gltf["bufferViews"] = views
    gltf["accessors"] = accessors
    mesh = gltf["meshes"][0]
    mesh["primitives"] = [primitive]
    gltf["meshes"] = [mesh]
    # Only the first mesh primitive is used by these single-primitive sculpt scans.
    for node in gltf.get("nodes", []):
        if "mesh" in node:
            node["mesh"] = 0
    buffer_data = b"".join(chunks)
    padding = (-len(buffer_data)) % 4
    if padding:
        buffer_data += b"\0" * padding
        gltf["buffers"][0]["byteLength"] = len(buffer_data)
    return buffer_data


def build_asset(folder: str, source_name: str, output_name: str) -> dict:
    source = ROCKS / folder / source_name
    output = source.with_name(output_name)
    gltf = json.loads(source.read_text(encoding="utf-8"))
    buffers = []
    for buffer in gltf["buffers"]:
        uri = buffer.get("uri", "")
        if uri.startswith("data:"):
            raise RuntimeError(f"embedded buffer unsupported: {source}")
        buffers.append((source.parent / uri).read_bytes())
    primitive = gltf["meshes"][0]["primitives"][0]
    positions = _read_accessor(gltf, buffers, primitive["attributes"]["POSITION"])
    normals = (
        _read_accessor(gltf, buffers, primitive["attributes"]["NORMAL"])
        if "NORMAL" in primitive["attributes"]
        else None
    )
    uvs = (
        _read_accessor(gltf, buffers, primitive["attributes"]["TEXCOORD_0"])
        if "TEXCOORD_0" in primitive["attributes"]
        else None
    )
    indices = (
        list(_read_accessor(gltf, buffers, primitive["indices"]))
        if "indices" in primitive
        else list(range(len(positions)))
    )
    out_positions, out_normals, out_uvs, out_indices, stats = _solidify_primitive(
        positions, normals, uvs, indices
    )
    if stats["boundary_after"] != 0 or stats["nonmanifold_after"] != 0:
        raise RuntimeError(f"{source_name}: output is not a closed manifold: {stats}")
    if stats["same_direction_edges_after"] != 0:
        raise RuntimeError(f"{source_name}: inconsistent winding: {stats}")
    bin_name = output_name.replace(".gltf", ".bin")
    out_gltf = copy.deepcopy(gltf)
    binary = _pack(
        out_gltf, out_positions, out_normals, out_uvs, out_indices, bin_name
    )
    output.write_text(
        json.dumps(out_gltf, ensure_ascii=False, indent=2) + "\n", encoding="utf-8"
    )
    output.with_name(bin_name).write_bytes(binary)
    stats.update(
        {
            "source": source_name,
            "output": output_name,
            "vertices": len(out_positions),
            "bytes": len(binary),
        }
    )
    return stats


def main() -> int:
    failures = 0
    for folder, source_name, output_name in ASSETS:
        try:
            stats = build_asset(folder, source_name, output_name)
            print(
                f"[solidify] {stats['output']}: rawTris={stats['source_tris']} "
                f"tris={stats['triangles']} capTris={stats['cap_tris']} "
                f"boundary={stats['boundary_before']}->{stats['boundary_after']} "
                f"nonmanifold={stats['nonmanifold_before']}->{stats['nonmanifold_after']} "
                f"loops={stats['loops']} bytes={stats['bytes']}"
            )
        except Exception as error:  # noqa: BLE001 - tooling report
            failures += 1
            print(f"[solidify] FAIL {source_name}: {error}")
    return 1 if failures else 0


if __name__ == "__main__":
    raise SystemExit(main())
