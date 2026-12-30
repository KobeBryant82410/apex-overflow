#!/usr/bin/env python3
"""Append a material from HorizonsMaterialLibrary.blend and apply it to objects.

Inside Blender:
    blender --background my_scene.blend --python apply_horizons_material.py -- \
        --material painted_white_brick --objects Wall_01 Wall_02 --uv-mode box

Or in Blender's Python console:
    from apply_horizons_material import load_library_material, apply_material_to_objects
    mat = load_library_material("HX_PaintedWhiteBrick")
    apply_material_to_objects(mat, bpy.context.selected_objects, uv_mode="box")

Identifiers accept a manifest key (e.g. "painted_white_brick"), a blend material name
(e.g. "HX_PaintedWhiteBrick"), or the human-readable title ("Painted White Brick").
"""

from __future__ import annotations

import argparse
import json
import sys
from pathlib import Path

import bpy
from mathutils import Vector


ROOT = Path(__file__).resolve().parents[3]
DEFAULT_LIBRARY = ROOT / "art_sources/material_library/HorizonsMaterialLibrary.blend"
DEFAULT_MANIFEST = ROOT / "art_sources/material_library/library_manifest.json"


def _resolve_identifier(identifier: str, manifest_path: Path | None = None) -> str:
    path = manifest_path or DEFAULT_MANIFEST
    if not path.is_file():
        return identifier
    manifest = json.loads(path.read_text(encoding="utf-8"))
    needle = identifier.strip().lower()
    for item in manifest.get("materials", []):
        if needle in (item["key"].lower(), item["blend_name"].lower(), item["title"].lower()):
            return item["blend_name"]
    return identifier


def list_library_materials(library_path: Path | None = None) -> list[tuple[str, str]]:
    """Return [(hx_key, blend_name), ...] from the manifest (or .blend if manifest is absent)."""
    if DEFAULT_MANIFEST.is_file():
        data = json.loads(DEFAULT_MANIFEST.read_text(encoding="utf-8"))
        return [(m["key"], m["blend_name"]) for m in data["materials"]]
    path = Path(library_path or DEFAULT_LIBRARY)
    with bpy.data.libraries.load(str(path), link=False, assets_only=True) as (data_from, _):
        return [(name, name) for name in data_from.materials]


def load_library_material(identifier: str, library_path: Path | str | None = None) -> bpy.types.Material:
    library = Path(library_path or DEFAULT_LIBRARY).resolve()
    if not library.is_file():
        raise FileNotFoundError(f"Material library not found: {library}")
    name = _resolve_identifier(identifier)
    if name in bpy.data.materials and bpy.data.materials[name].asset_data is not None:
        return bpy.data.materials[name]
    with bpy.data.libraries.load(str(library), link=False) as (data_from, data_to):
        if name not in data_from.materials:
            matches = [m for m in data_from.materials if m.lower() == name.lower()]
            if not matches:
                raise KeyError(f"Material '{identifier}' ({name}) not found in {library}")
            name = matches[0]
        data_to.materials = [name]
    material = data_to.materials[0]
    if material is None:
        raise RuntimeError(f"Failed to append material {name} from {library}")
    image_nodes = [n for n in material.node_tree.nodes if n.type == "TEX_IMAGE"] if material.node_tree else []
    for node in image_nodes:
        image = node.image
        if image is None or not image.filepath:
            continue
        if image.filepath.startswith("//"):
            candidate = (library.parent / image.filepath[2:]).resolve()
            if candidate.is_file():
                image.filepath = str(candidate)
    return material


def apply_metric_box_uv(obj: bpy.types.Object, tile_xy: tuple[float, float]) -> None:
    """World-space box UVs in metres: UV 0..1 spans one physical tile."""
    if obj.type != "MESH":
        return
    mesh = obj.data
    uv_layer = mesh.uv_layers.active or mesh.uv_layers.new(name="UVMap")
    mesh.uv_layers.active = uv_layer
    sx, sy = max(0.01, tile_xy[0]), max(0.01, tile_xy[1])
    rot = obj.matrix_world.to_3x3()
    mat = obj.matrix_world
    for poly in mesh.polygons:
        wn = (rot @ poly.normal).normalized()
        ax, ay, az = abs(wn.x), abs(wn.y), abs(wn.z)
        for loop_index in poly.loop_indices:
            co = mat @ mesh.vertices[mesh.loops[loop_index].vertex_index].co
            if ax >= ay and ax >= az:
                u, v = co.y / sx, co.z / sy
            elif ay >= ax and ay >= az:
                u, v = (-co.x if wn.y > 0 else co.x) / sx, co.z / sy
            else:
                u, v = co.x / sx, co.y / sy
            uv_layer.data[loop_index].uv = (u, v)
    mesh.update()


def apply_material_to_objects(
    material: bpy.types.Material,
    objects,
    uv_mode: str = "auto",
) -> int:
    """Assign material to mesh objects. uv_mode: auto (only if missing UVs), box, or keep."""
    tile_xy = (
        float(material.get("tile_size_x_m", 1.0)),
        float(material.get("tile_size_y_m", 1.0)),
    )
    count = 0
    for obj in objects:
        if obj is None or obj.type != "MESH":
            continue
        if obj.data.materials:
            obj.data.materials[0] = material
        else:
            obj.data.materials.append(material)
        has_uv = bool(obj.data.uv_layers) and any(
            len(uv.data) > 0 for uv in obj.data.uv_layers
        )
        if uv_mode == "box" or (uv_mode == "auto" and not has_uv):
            apply_metric_box_uv(obj, tile_xy)
        count += 1
    return count


def main(argv: list[str] | None = None) -> int:
    argv = list(sys.argv[sys.argv.index("--") + 1:]) if argv is None else list(argv)
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--material", default="", help="hx_key, HX_* material name, or title")
    parser.add_argument("--objects", nargs="*", default=None, help="Object names (default: selected)")
    parser.add_argument("--uv-mode", choices=("auto", "box", "keep"), default="auto")
    parser.add_argument("--library", default=str(DEFAULT_LIBRARY))
    parser.add_argument("--list", action="store_true", help="List library keys and material names")
    args = parser.parse_args(argv)

    if args.list:
        for key, name in list_library_materials(Path(args.library)):
            print(f"{key:30s} {name}")
        return 0
    if not args.material:
        parser.error("--material is required unless --list is given")

    if args.objects is not None:
        targets = [bpy.data.objects[name] for name in args.objects if name in bpy.data.objects]
    else:
        targets = list(bpy.context.selected_objects)
    targets = [obj for obj in targets if obj is not None and obj.type == "MESH"]
    if not targets:
        raise RuntimeError("No target mesh objects (select objects or pass --objects NAME...)")

    material = load_library_material(args.material, args.library)
    count = apply_material_to_objects(material, targets, args.uv_mode)
    print(f"[HX Material] applied {material.name} (key={material.get('hx_key', '?')}) to {count} object(s)")
    return 0


if __name__ == "__main__":
    raise SystemExit(main(None))
