#!/usr/bin/env python3
r"""Build the unified Horizons Blender material library (Asset Browser ready).

Run from the repository root with the bundled bpy module on PYTHONPATH:

    set PYTHONPATH=D:\Horizons\.tools\bpy
    python -X utf8 tools/03_materials/library/build_material_library.py

Optional flags:
    --skip-renders   Save the .blend, catalogs and manifest without preview boards.
"""

from __future__ import annotations

import argparse
import hashlib
import importlib.util
import json
import math
import os
import sys
import uuid
from collections import OrderedDict
from pathlib import Path

import bpy
import bmesh
from mathutils import Vector


ROOT = Path(__file__).resolve().parents[3]
ART = ROOT / "art_sources/material_library"
BLEND_PATH = ART / "HorizonsMaterialLibrary.blend"
CATS_PATH = ART / "blender_assets.cats.txt"
MANIFEST_PATH = ART / "library_manifest.json"
PREVIEWS = ART / "previews"
HK_DIR = ROOT / "art_sources/hongkong_facades"
SWISS_SCRIPT = ROOT / "tools/03_materials/exterior_wall/build_exterior_wall_materials.py"

CATALOG_NAMESPACE = uuid.uuid5(uuid.NAMESPACE_URL, "https://horizons.local/material-library/v1")
CATALOGS = OrderedDict(
    (name, str(uuid.uuid5(CATALOG_NAMESPACE, name)))
    for name in (
        "Masonry",
        "Plaster & Concrete",
        "Ceramic",
        "Metal",
        "Wood",
        "Roofing",
        "Paving",
        "Glass",
        "Automotive Coatings",
        "Emissive",
        "Hong Kong Facades",
    )
)

CC0_LICENSE = "CC0-1.0"
CC0_COPYRIGHT = "Public domain dedication (CC0 1.0); source: ambientCG"
ORIGINAL_LICENSE = "Horizons project original"
HK_LICENSE = "Open3Dhk / DATA.GOV.HK terms (see THIRD_PARTY_NOTICES.md)"
HK_COPYRIGHT = "Source imagery: The Government of the Hong Kong Special Administrative Region"


def sha256_file(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as handle:
        for chunk in iter(lambda: handle.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()


def pascal(text: str) -> str:
    return "".join(ch for ch in text.title().replace("-", " ").replace("_", " ") if ch.isalnum())


def srgb(hex_color: str) -> tuple[float, float, float, float]:
    value = hex_color.lstrip("#")
    out = []
    for i in (0, 2, 4):
        c = int(value[i:i + 2], 16) / 255.0
        out.append(c / 12.92 if c <= 0.04045 else ((c + 0.055) / 1.055) ** 2.4)
    return (*out, 1.0)


def load_swiss_module():
    spec = importlib.util.spec_from_file_location("swiss_exterior_wall_builder", SWISS_SCRIPT)
    if spec is None or spec.loader is None:
        raise RuntimeError(f"Cannot import {SWISS_SCRIPT}")
    module = importlib.util.module_from_spec(spec)
    sys.modules[spec.name] = module
    spec.loader.exec_module(module)
    return module


def principled_shell(name: str):
    material = bpy.data.materials.new(name)
    material.use_nodes = True
    nodes = material.node_tree.nodes
    links = material.node_tree.links
    nodes.clear()
    out = nodes.new("ShaderNodeOutputMaterial")
    out.name = "Material Output"
    out.location = (520, 120)
    bsdf = nodes.new("ShaderNodeBsdfPrincipled")
    bsdf.name = "Principled BSDF"
    bsdf.location = (120, 120)
    bsdf.width = 300
    links.new(bsdf.outputs["BSDF"], out.inputs["Surface"])
    return material, nodes, links, bsdf, out


def mark_asset(material: bpy.types.Material, *, key: str, category: str, description: str,
               author: str, copyright_text: str, license_text: str, tags: list[str]) -> None:
    material.asset_mark()
    data = material.asset_data
    data.description = description
    data.author = author
    data.copyright = copyright_text
    data.license = license_text
    data.catalog_id = CATALOGS[category]
    existing_tags = {t.name for t in data.tags}
    for tag in dict.fromkeys(["Horizons", "PBR", category, *tags]):
        if tag not in existing_tags:
            data.tags.new(tag)
            existing_tags.add(tag)
    material["hx_key"] = key
    material["hx_category"] = category
    material["license"] = license_text
    material["copyright"] = copyright_text
    material["blend_name"] = material.name


def load_color_texture(nodes, path: Path, name: str, colorspace: str, location):
    image = bpy.data.images.load(str(path), check_existing=True)
    image.colorspace_settings.name = colorspace
    node = nodes.new("ShaderNodeTexImage")
    node.name = name
    node.label = name
    node.image = image
    node.location = location
    node.width = 250
    return node, image


def build_cc0_material(record: dict) -> tuple[bpy.types.Material, dict]:
    name = "HX_" + pascal(record["title"])
    material, nodes, links, bsdf, out = principled_shell(name)
    out.location = (620, 120)
    bsdf.inputs["Metallic"].default_value = 0.0
    bsdf.inputs["IOR"].default_value = 1.46
    bsdf.inputs["Specular IOR Level"].default_value = 0.46
    coat = float(record.get("coat_weight", 0.0))
    bsdf.inputs["Coat Weight"].default_value = coat
    bsdf.inputs["Coat Roughness"].default_value = 0.12 if record["category"] == "Ceramic" else 0.18
    bsdf.inputs["Coat IOR"].default_value = 1.52

    uv = nodes.new("ShaderNodeTexCoord")
    uv.location = (-1460, 260)
    mapping = nodes.new("ShaderNodeMapping")
    mapping.name = "HX_UV_Repeat"
    mapping.label = "UV Repeat (1.0 = one physical tile)"
    mapping.location = (-1250, 260)
    links.new(uv.outputs["UV"], mapping.inputs["Vector"])

    maps = record["maps"]
    albedo_node, _ = load_color_texture(nodes, ART / maps["albedo"]["file"], "Base Color (sRGB)", "sRGB", (-980, 480))
    links.new(mapping.outputs["Vector"], albedo_node.inputs["Vector"])

    tint = nodes.new("ShaderNodeMixRGB")
    tint.name = "HX_Tint"
    tint.label = "Tint (white = original)"
    tint.blend_type = "MULTIPLY"
    tint.inputs[0].default_value = 1.0
    tint.inputs[2].default_value = (1.0, 1.0, 1.0, 1.0)
    tint.location = (-520, 470)
    links.new(albedo_node.outputs["Color"], tint.inputs[1])

    rough_node, _ = load_color_texture(nodes, ART / maps["roughness"]["file"], "Roughness", "Non-Color", (-980, 180))
    links.new(mapping.outputs["Vector"], rough_node.inputs["Vector"])
    rough_scale = nodes.new("ShaderNodeMath")
    rough_scale.name = "HX_RoughnessScale"
    rough_scale.label = "Roughness Scale"
    rough_scale.operation = "MULTIPLY"
    rough_scale.inputs[1].default_value = 1.0
    rough_scale.location = (-380, 180)
    links.new(rough_node.outputs["Color"], rough_scale.inputs[0])
    links.new(rough_scale.outputs["Value"], bsdf.inputs["Roughness"])

    normal_node, _ = load_color_texture(nodes, ART / maps["normal"]["file"], "Normal GL", "Non-Color", (-980, -120))
    links.new(mapping.outputs["Vector"], normal_node.inputs["Vector"])
    normal_map = nodes.new("ShaderNodeNormalMap")
    normal_map.name = "HX_NormalStrength"
    normal_map.label = "Normal Strength"
    normal_map.inputs["Strength"].default_value = float(record["normal_strength"])
    normal_map.location = (-400, -100)
    links.new(normal_node.outputs["Color"], normal_map.inputs["Color"])
    links.new(normal_map.outputs["Normal"], bsdf.inputs["Normal"])

    if "ao" in maps:
        ao_node, _ = load_color_texture(nodes, ART / maps["ao"]["file"], "Ambient Occlusion", "Non-Color", (-980, -420))
        links.new(mapping.outputs["Vector"], ao_node.inputs["Vector"])
        ao_mix = nodes.new("ShaderNodeMixRGB")
        ao_mix.name = "HX_AO_Strength"
        ao_mix.label = "AO Cavity Strength (60%)"
        ao_mix.blend_type = "MULTIPLY"
        ao_mix.inputs[0].default_value = 0.60
        ao_mix.location = (-180, 360)
        links.new(tint.outputs["Color"], ao_mix.inputs[1])
        links.new(ao_node.outputs["Color"], ao_mix.inputs[2])
        links.new(ao_mix.outputs["Color"], bsdf.inputs["Base Color"])
    else:
        links.new(tint.outputs["Color"], bsdf.inputs["Base Color"])

    if "metallic" in maps and record["category"] == "Metal":
        metal_node, _ = load_color_texture(nodes, ART / maps["metallic"]["file"], "Metallic", "Non-Color", (-980, -720))
        links.new(mapping.outputs["Vector"], metal_node.inputs["Vector"])
        links.new(metal_node.outputs["Color"], bsdf.inputs["Metallic"])

    if "height" in maps:
        height_node, _ = load_color_texture(nodes, ART / maps["height"]["file"], "Displacement Height", "Non-Color", (-980, -1020))
        links.new(mapping.outputs["Vector"], height_node.inputs["Vector"])
        displacement = nodes.new("ShaderNodeDisplacement")
        displacement.name = "HX_DisplacementScale"
        displacement.label = "Physical Displacement Scale (m)"
        displacement.inputs["Midlevel"].default_value = 0.5
        displacement.inputs["Scale"].default_value = float(record["displacement_scale_m"])
        displacement.location = (-180, -760)
        links.new(height_node.outputs["Color"], displacement.inputs["Height"])
        links.new(displacement.outputs["Displacement"], out.inputs["Displacement"])
        material.displacement_method = "BOTH"
        material.max_vertex_displacement = max(0.05, float(record["displacement_scale_m"]) * 1.5)

    sx, sy = (float(v) for v in record["physical_tile_m"])
    material["tile_size_x_m"] = sx
    material["tile_size_y_m"] = sy
    material["normal_strength"] = float(record["normal_strength"])
    material["source_url"] = record["source_url"]
    material["asset_id"] = record["asset_id"]
    material.diffuse_color = (0.48, 0.48, 0.46, 1.0)
    mark_asset(
        material, key=record["key"], category=record["category"],
        description=f"{record['title']} — {record['use']}. Physical tile {sx:.2f} x {sy:.2f} m; source {record['asset_id']}.",
        author="ambientCG (CC0)", copyright_text=CC0_COPYRIGHT, license_text=CC0_LICENSE,
        tags=["CC0", record["asset_id"], record["category"]],
    )
    meta = {
        "key": record["key"], "blend_name": material.name, "title": record["title"],
        "category": record["category"], "origin": "ambientCG CC0 scan",
        "license": CC0_LICENSE, "source_url": record["source_url"],
        "tile_size_m": [sx, sy], "asset_catalog_id": CATALOGS[record["category"]],
    }
    return material, meta


def build_utility_materials() -> list[tuple[bpy.types.Material, dict]]:
    results = []

    def finish(material, key, title, category, description, extra):
        sx, sy = 1.0, 1.0
        material["tile_size_x_m"] = sx
        material["tile_size_y_m"] = sy
        mark_asset(
            material, key=key, category=category, description=description,
            author="Horizons", copyright_text="Horizons original procedural material",
            license_text=ORIGINAL_LICENSE, tags=["Procedural", category],
        )
        meta = {
            "key": key, "blend_name": material.name, "title": title, "category": category,
            "origin": "Horizons original Blender procedural nodes", "license": ORIGINAL_LICENSE,
            "source_url": "", "tile_size_m": [sx, sy], "asset_catalog_id": CATALOGS[category],
            **extra,
        }
        results.append((material, meta))

    m, nodes, links, bsdf, _ = principled_shell("HX_ClearArchitecturalGlass")
    bsdf.inputs["Base Color"].default_value = srgb("#e6f4f1")
    bsdf.inputs["Roughness"].default_value = 0.018
    bsdf.inputs["IOR"].default_value = 1.52
    bsdf.inputs["Transmission Weight"].default_value = 1.0
    bsdf.inputs["Specular IOR Level"].default_value = 0.5
    m.diffuse_color = srgb("#b8e0d8")
    finish(m, "clear_architectural_glass", "Clear Architectural Glass", "Glass",
           "Low-iron clear architectural glass, IOR 1.52, transmission 1.0. Use solid panes in Cycles.",
           {"shader_notes": "Transmission Weight 1.0, IOR 1.52, Roughness 0.018"})

    m, nodes, links, bsdf, _ = principled_shell("HX_FrostedGlass")
    bsdf.inputs["Base Color"].default_value = srgb("#d7e5e4")
    bsdf.inputs["Roughness"].default_value = 0.30
    bsdf.inputs["IOR"].default_value = 1.47
    bsdf.inputs["Transmission Weight"].default_value = 0.96
    noise = nodes.new("ShaderNodeTexNoise")
    noise.name = "Frost Micrograin"
    noise.inputs["Scale"].default_value = 95.0
    noise.inputs["Detail"].default_value = 3.0
    noise.location = (-420, -220)
    bump = nodes.new("ShaderNodeBump")
    bump.inputs["Strength"].default_value = 0.10
    bump.inputs["Distance"].default_value = 0.0015
    bump.location = (-140, -180)
    links.new(noise.outputs["Fac"], bump.inputs["Height"])
    links.new(bump.outputs["Normal"], bsdf.inputs["Normal"])
    m.diffuse_color = srgb("#c8dedd")
    finish(m, "frosted_glass", "Frosted Glass", "Glass",
           "Acid-etched translucent glass with fine micrograin roughness and subtle normal breakup.",
           {"shader_notes": "Transmission Weight 0.96, IOR 1.47, Roughness 0.30"})

    m, nodes, links, bsdf, _ = principled_shell("HX_CobaltMetallicPaint")
    bsdf.inputs["Base Color"].default_value = srgb("#1646b8")
    bsdf.inputs["Metallic"].default_value = 0.78
    bsdf.inputs["Coat Weight"].default_value = 1.0
    bsdf.inputs["Coat Roughness"].default_value = 0.032
    bsdf.inputs["Coat IOR"].default_value = 1.50
    flakes = nodes.new("ShaderNodeTexNoise")
    flakes.name = "Metallic Flake Sparkle"
    flakes.inputs["Scale"].default_value = 620.0
    flakes.inputs["Detail"].default_value = 2.0
    flakes.location = (-520, -120)
    ramp = nodes.new("ShaderNodeValToRGB")
    ramp.location = (-250, -80)
    ramp.color_ramp.elements[0].color = (0.17, 0.17, 0.17, 1.0)
    ramp.color_ramp.elements[1].color = (0.28, 0.28, 0.28, 1.0)
    links.new(flakes.outputs["Fac"], ramp.inputs["Fac"])
    links.new(ramp.outputs["Color"], bsdf.inputs["Roughness"])
    m.diffuse_color = srgb("#1646b8")
    finish(m, "cobalt_metallic_paint", "Cobalt Metallic Car Paint", "Automotive Coatings",
           "Metallic cobalt base with fine flake roughness variation and clear automotive lacquer coat.",
           {"shader_notes": "Metallic 0.78, Coat Weight 1.0, Coat Roughness 0.032"})

    m, nodes, links, bsdf, _ = principled_shell("HX_CyanNeonEmitter")
    bsdf.inputs["Base Color"].default_value = srgb("#102830")
    bsdf.inputs["Roughness"].default_value = 0.24
    bsdf.inputs["Emission Color"].default_value = (0.015, 0.68, 1.0, 1.0)
    strength = nodes.new("ShaderNodeValue")
    strength.name = "HX_EmissionStrength"
    strength.label = "Neon Emission Strength"
    strength.outputs[0].default_value = 9.0
    strength.location = (-160, -260)
    links.new(strength.outputs[0], bsdf.inputs["Emission Strength"])
    m.diffuse_color = srgb("#26c8ff")
    finish(m, "cyan_neon_emitter", "Cyan Neon Emitter", "Emissive",
           "High-energy cyan architectural/neon emitter. Adjust HX_EmissionStrength Value node.",
           {"shader_notes": "Emission Strength 9.0 (Value node HX_EmissionStrength)"})
    return results


def build_swiss_materials() -> list[tuple[bpy.types.Material, dict]]:
    module = load_swiss_module()
    manifest_path = ROOT / "release/godot/assets/materials/exterior_wall/exterior_wall_manifest.json"
    means = {}
    if manifest_path.is_file():
        manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
        means = {item["key"]: item.get("mean_linear", [0.5, 0.5, 0.5]) for item in manifest.get("layers", [])}
    out = []
    for spec in module.SPECS:
        material, _ = module.create_procedural_material(spec)
        material.name = "HX_" + pascal(spec.label)
        mean = means.get(spec.key, [0.55, 0.52, 0.47])
        material.diffuse_color = (mean[0], mean[1], mean[2], 1.0)
        material["tile_size_x_m"] = float(spec.tile_size)
        material["tile_size_y_m"] = float(spec.tile_size)
        material["source"] = "Original Horizons procedural Blender node graph"
        category = {
            "limestone": "Masonry", "rusticated": "Masonry", "brick": "Masonry", "rubble": "Masonry",
            "plaster": "Plaster & Concrete", "stucco": "Plaster & Concrete",
            "concrete": "Plaster & Concrete", "board_concrete": "Plaster & Concrete",
        }[spec.key]
        mark_asset(
            material, key=f"swiss_{spec.key}", category=category,
            description=f"{spec.label} — {spec.description} Tile {spec.tile_size:.2f} m; UV 0..1 = one tile.",
            author="Horizons", copyright_text="Horizons original procedural material",
            license_text=ORIGINAL_LICENSE, tags=["Procedural", "Swiss", spec.key],
        )
        out.append((material, {
            "key": f"swiss_{spec.key}", "blend_name": material.name, "title": spec.label,
            "category": category, "origin": "Horizons original Blender procedural nodes",
            "license": ORIGINAL_LICENSE, "source_url": "",
            "tile_size_m": [spec.tile_size, spec.tile_size],
            "asset_catalog_id": CATALOGS[category], "wall_hint_layer": module.SPECS.index(spec),
        }))
    return out


def build_hk_materials() -> list[tuple[bpy.types.Material, dict]]:
    blend = HK_DIR / "HongKongFacadeMaterials.blend"
    if not blend.is_file():
        raise FileNotFoundError(f"Hong Kong facade library not found: {blend}")
    order = [
        "hk_warm_render", "hk_cream_mosaic", "hk_taupe_mosaic", "hk_charcoal_strip_tile",
        "hk_ivory_stone_panel", "hk_granite_panel", "hk_terracotta_mosaic",
        "hk_ochre_masonry", "hk_red_brick",
    ]
    with bpy.data.libraries.load(str(blend), link=False) as (data_from, data_to):
        available = [n for n in data_from.materials if n in order]
        data_to.materials = [n for n in order if n in available]
    materials = list(data_to.materials)
    for m in materials:
        for node in m.node_tree.nodes:
            if node.type == "TEX_IMAGE" and node.image is not None:
                filename = Path(node.image.filepath).name
                candidate = HK_DIR / "maps" / filename
                if not candidate.is_file():
                    candidate = HK_DIR / "inputs" / filename
                if candidate.is_file():
                    node.image.filepath = str(candidate.resolve())
        bsdf = next((n for n in m.node_tree.nodes if n.type == "BSDF_PRINCIPLED"), None)
        if bsdf is not None:
            bsdf.inputs["IOR"].default_value = 1.48
            bsdf.inputs["Specular IOR Level"].default_value = 0.42 if "mosaic" in m.name or "tile" in m.name else 0.34
        original = m.name
        m.name = "HX_HK_" + pascal(original[3:])
        m["source_material_name"] = original
        m["tile_size_x_m"] = 1.0
        m["tile_size_y_m"] = 1.0
        m.diffuse_color = (0.45, 0.43, 0.40, 1.0)
    result = []
    for m in materials:
        key = m["source_material_name"]
        title = key[3:].replace("_", " ").title()
        mark_asset(
            m, key=key, category="Hong Kong Facades",
            description=f"{title} — Open3Dhk photogrammetry swatch, 2x2 mirror seamless. Subject to HKSAR Open3Dhk terms.",
            author="Derived from Open3Dhk source imagery; node assembly by Horizons",
            copyright_text=HK_COPYRIGHT, license_text=HK_LICENSE,
            tags=["Hong Kong", "Open3Dhk", "Photogrammetry"],
        )
        result.append((m, {
            "key": key, "blend_name": m.name, "title": title, "category": "Hong Kong Facades",
            "origin": "Open3Dhk scan texture adaptation (existing Horizons library)",
            "license": HK_LICENSE, "source_url": "https://3d.map.gov.hk/",
            "tile_size_m": [1.0, 1.0], "asset_catalog_id": CATALOGS["Hong Kong Facades"],
            "license_note": "Not CC0; retain HKSAR copyright and DATA.GOV.HK terms from THIRD_PARTY_NOTICES.md.",
        }))
    return result


def write_asset_catalogs() -> None:
    lines = [
        "# This is an Asset Catalog Definition file for Blender.",
        "#",
        "# Generated by tools/03_materials/library/build_material_library.py.",
        "# Format: <catalog UUID>:<catalog path>:<simple catalog name>",
    ]
    for name, uid in CATALOGS.items():
        lines.append(f"{uid}:{name}:{name}")
    CATS_PATH.write_text("\n".join(lines) + "\n", encoding="utf-8")


def make_box(name: str, dims: tuple[float, float, float], location, material, tile_xy=None,
             subdiv: int = 0, bevel: float = 0.03):
    w, d, h = dims
    bm = bmesh.new()
    bmesh.ops.create_cube(bm, size=1.0)
    for vert in bm.verts:
        vert.co = Vector((vert.co.x * w, vert.co.y * d, vert.co.z * h))
    uv_layer = bm.loops.layers.uv.new("UVMap")
    sx, sy = tile_xy or (1.0, 1.0)
    for face in bm.faces:
        face.normal_update()
        nx, ny, nz = abs(face.normal.x), abs(face.normal.y), abs(face.normal.z)
        for loop in face.loops:
            co = loop.vert.co
            if nx >= ny and nx >= nz:
                uv = (co.y / sx, co.z / sy)
            elif ny >= nx and ny >= nz:
                uv = (co.x / sx, co.z / sy) if face.normal.y < 0 else (-co.x / sx, co.z / sy)
            else:
                uv = (co.x / sx, co.y / sy)
            loop[uv_layer].uv = uv
    mesh = bpy.data.meshes.new(name + "_Mesh")
    bm.to_mesh(mesh)
    bm.free()
    obj = bpy.data.objects.new(name, mesh)
    obj.location = location
    obj.data.materials.append(material)
    if subdiv:
        mod = obj.modifiers.new("Displacement Tessellation", "SUBSURF")
        mod.subdivision_type = "SIMPLE"
        mod.levels = subdiv
        mod.render_levels = subdiv
    if bevel:
        mod = obj.modifiers.new("Edge Bevel", "BEVEL")
        mod.width = bevel
        mod.segments = 3
        mod.limit_method = "ANGLE"
    return obj


def make_sphere(name: str, radius: float, location, material, tile_xy=None):
    bm = bmesh.new()
    bmesh.ops.create_uvsphere(bm, u_segments=64, v_segments=32, radius=radius)
    uv_layer = bm.loops.layers.uv[0] if len(bm.loops.layers.uv) else bm.loops.layers.uv.new("UVMap")
    sx, sy = tile_xy or (1.0, 1.0)
    for face in bm.faces:
        for loop in face.loops:
            u, v = loop[uv_layer].uv
            loop[uv_layer].uv = (u * 2.0 * math.pi * radius / sx, v * math.pi * radius / sy)
    mesh = bpy.data.meshes.new(name + "_Mesh")
    bm.to_mesh(mesh)
    bm.free()
    for poly in mesh.polygons:
        poly.use_smooth = True
    obj = bpy.data.objects.new(name, mesh)
    obj.location = location
    obj.data.materials.append(material)
    return obj


def make_neon_ring(name: str, location, material):
    major, minor, nu, nv = 0.92, 0.085, 72, 16
    verts, faces, uvs = [], [], []
    for i in range(nu):
        a = math.tau * i / nu
        for j in range(nv):
            b = math.tau * j / nv
            r = major + minor * math.cos(b)
            verts.append((r * math.cos(a), minor * math.sin(b), r * math.sin(a)))
    for i in range(nu):
        for j in range(nv):
            a = i * nv + j
            b = ((i + 1) % nu) * nv + j
            c = ((i + 1) % nu) * nv + (j + 1) % nv
            d = i * nv + (j + 1) % nv
            faces.append((a, d, c, b))
    mesh = bpy.data.meshes.new(name + "_Mesh")
    mesh.from_pydata(verts, [], faces)
    uv_layer = mesh.uv_layers.new(name="UVMap")
    for poly in mesh.polygons:
        poly.use_smooth = True
        for li in poly.loop_indices:
            vi = mesh.loops[li].vertex_index
            u, v = (vi // nv) / nu, (vi % nv) / nv
            uv_layer.data[li].uv = (u, v)
    obj = bpy.data.objects.new(name, mesh)
    obj.location = location
    obj.rotation_euler = (0.0, 0.0, 0.0)
    obj.data.materials.append(material)
    return obj


def make_text(name: str, body: str, location, size, material):
    curve = bpy.data.curves.new(name + "_Curve", "FONT")
    curve.body = body
    curve.size = size
    curve.align_x = "CENTER"
    curve.space_line = 1.15
    curve.extrude = 0.0
    obj = bpy.data.objects.new(name, curve)
    obj.location = location
    obj.rotation_euler = (math.radians(90.0), 0.0, 0.0)
    obj.data.materials.append(material)
    return obj


def simple_material(name: str, color, roughness: float = 0.65, metallic: float = 0.0):
    material = bpy.data.materials.new(name)
    material.use_nodes = True
    bsdf = material.node_tree.nodes.get("Principled BSDF")
    bsdf.inputs["Base Color"].default_value = color
    bsdf.inputs["Roughness"].default_value = roughness
    bsdf.inputs["Metallic"].default_value = metallic
    return material


def checker_material(name: str):
    material = bpy.data.materials.new(name)
    material.use_nodes = True
    nodes = material.node_tree.nodes
    links = material.node_tree.links
    bsdf = nodes.get("Principled BSDF")
    checker = nodes.new("ShaderNodeTexChecker")
    checker.inputs["Color1"].default_value = srgb("#e8b35b")
    checker.inputs["Color2"].default_value = srgb("#2c6d9e")
    checker.inputs["Scale"].default_value = 9.0
    tex = nodes.new("ShaderNodeTexCoord")
    links.new(tex.outputs["Generated"], checker.inputs["Vector"])
    links.new(checker.outputs["Color"], bsdf.inputs["Base Color"])
    bsdf.inputs["Roughness"].default_value = 0.42
    return material


def setup_render_scene(name: str, samples: int = 48, scene=None):
    if scene is None:
        scene = bpy.data.scenes.new(name)
    scene.name = name
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.samples = samples
    scene.cycles.use_denoising = True
    scene.cycles.max_bounces = 12
    scene.cycles.transmission_bounces = 10
    scene.cycles.transparent_max_bounces = 12
    scene.render.image_settings.file_format = "PNG"
    scene.render.image_settings.color_mode = "RGB"
    scene.render.image_settings.color_depth = "8"
    scene.view_settings.view_transform = "AgX"
    scene.view_settings.look = "AgX - Medium High Contrast"
    scene.view_settings.exposure = 0.0
    world = bpy.data.worlds.new(name + "_World")
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs["Color"].default_value = (0.22, 0.26, 0.32, 1.0)
    world.node_tree.nodes["Background"].inputs["Strength"].default_value = 0.38
    scene.world = world
    return scene


def add_area_light(collection, name: str, location, target, energy: float, size: float, color):
    data = bpy.data.lights.new(name, "AREA")
    data.energy = energy
    data.shape = "DISK"
    data.size = size
    data.color = color
    obj = bpy.data.objects.new(name, data)
    obj.location = location
    obj.rotation_euler = (target - obj.location).to_track_quat("-Z", "Y").to_euler()
    collection.objects.link(obj)
    return obj


def build_library_scene(materials_with_meta: list[tuple[bpy.types.Material, dict]]):
    scene = setup_render_scene("Horizons Material Library", samples=48, scene=bpy.context.scene)
    scene.render.resolution_x = 1920
    scene.render.resolution_y = 2240

    plinth_mat = simple_material("HX_Display_Plinth_Dark", srgb("#1f2630"), 0.58, 0.15)
    label_mat = simple_material("HX_Display_Label_Light", srgb("#dce6f2"), 0.5)
    ground_mat = simple_material("HX_Display_Backdrop", srgb("#171d26"), 0.78)

    by_cat: dict[str, list[tuple[bpy.types.Material, dict]]] = {cat: [] for cat in CATALOGS}
    for material, meta in materials_with_meta:
        by_cat[meta["category"]].append((material, meta))

    # Compact 6-column overview grid grouped by Asset Browser category.
    ordered_items = [item for cat in CATALOGS for item in by_cat[cat]]
    cols = 6
    rows = math.ceil(len(ordered_items) / cols)
    collection = bpy.data.collections.new("Material Samples (by Category)")
    scene.collection.children.link(collection)
    furniture = bpy.data.collections.new("Display Labels & Furniture")
    scene.collection.children.link(furniture)

    cat_collections = {}
    for cat in CATALOGS:
        c = bpy.data.collections.new(cat)
        collection.children.link(c)
        cat_collections[cat] = c

    for index, (material, meta) in enumerate(ordered_items):
        col, row = index % cols, index // cols
        cx = (col - (cols - 1) / 2.0) * 3.0
        cz = ((rows - 1) / 2.0 - row) * 3.05
        sx, sy = meta["tile_size_m"]
        target_col = cat_collections[meta["category"]]
        if meta["category"] == "Glass":
            sample = make_sphere(f"Sample_{meta['key']}", 0.86, (cx, 0.0, cz + 0.08), material)
        elif meta["category"] == "Emissive":
            sample = make_neon_ring(f"Sample_{meta['key']}", (cx, -0.1, cz + 0.12), material)
        else:
            sample = make_box(f"Sample_{meta['key']}", (1.95, 0.38, 1.62), (cx, 0.0, cz + 0.08),
                              material, (sx, sy), subdiv=2, bevel=0.035)
        target_col.objects.link(sample)
        plinth = make_box(f"Plinth_{meta['key']}", (2.45, 0.80, 0.12), (cx, 0.06, cz - 0.93), plinth_mat, bevel=0.02)
        furniture.objects.link(plinth)
        label = make_text(f"Label_{meta['key']}", f"{meta['title']}\n{meta['category']}",
                          (cx, -0.43, cz - 1.18), 0.15, label_mat)
        furniture.objects.link(label)

    backdrop = make_box("Library_Backdrop", (cols * 3.2 + 2, 0.15, rows * 3.05 + 3),
                        (0.0, 1.3, 0.0), ground_mat, bevel=0.0)
    furniture.objects.link(backdrop)

    from mathutils import Vector as V
    add_area_light(furniture, "Studio Key", V((-8, -11, 11)), V((0, 0, 0)), 3600, 8, (1.0, 0.91, 0.82))
    add_area_light(furniture, "Studio Fill", V((9, -8, 4)), V((0, 0, 0)), 2300, 9, (0.76, 0.86, 1.0))
    add_area_light(furniture, "Top Strip", V((0, 2, 13)), V((0, 0, 0)), 2400, 7, (1.0, 1.0, 1.0))

    cam_data = bpy.data.cameras.new("Library Overview Camera")
    cam_data.type = "ORTHO"
    cam_data.ortho_scale = cols * 3.0 + 1.2
    cam = bpy.data.objects.new("Library Overview Camera", cam_data)
    cam.location = (0.0, -32.0, 1.5)
    cam.rotation_euler = (V((0, 0, 0)) - cam.location).to_track_quat("-Z", "Y").to_euler()
    furniture.objects.link(cam)
    scene.camera = cam
    scene["library_blend"] = BLEND_PATH.name
    scene["asset_catalog_file"] = CATS_PATH.name
    scene["usage"] = "Append materials from HX_* datablocks or add this folder as an Asset Library in Blender Preferences."
    return scene


def make_compositor_glow(scene) -> None:
    scene.use_nodes = True
    tree = scene.node_tree
    tree.nodes.clear()
    layers = tree.nodes.new("CompositorNodeRLayers")
    glare = tree.nodes.new("CompositorNodeGlare")
    glare.glare_type = "FOG_GLOW"
    glare.quality = "HIGH"
    glare.threshold = 2.4
    glare.mix = -0.88
    glare.size = 6
    comp = tree.nodes.new("CompositorNodeComposite")
    layers.location = (-320, 0)
    glare.location = (-60, 0)
    comp.location = (220, 0)
    tree.links.new(layers.outputs["Image"], glare.inputs["Image"])
    tree.links.new(glare.outputs["Image"], comp.inputs["Image"])


def render_board(board_id: str, items: list[tuple[bpy.types.Material, dict]], cols: int, path: Path,
                 mode: str = "surface") -> tuple[int, int]:
    rows = math.ceil(len(items) / cols)
    cell_w, cell_h = (3.45, 3.15) if mode == "utility" else (3.0, 3.05)
    board_w, board_h = cols * cell_w, rows * cell_h + 1.2
    width = min(2400, max(1500, cols * 460))
    height = int(round(width * board_h / (board_w + 1.2)))
    scene = setup_render_scene("Render_" + board_id, samples=40 if mode == "surface" else 56)
    scene.render.resolution_x = width
    scene.render.resolution_y = height
    collection = bpy.data.collections.new("Preview_" + board_id)
    scene.collection.children.link(collection)

    plinth_mat = simple_material("TMP_Plinth_" + board_id, srgb("#232b36"), 0.56, 0.12)
    label_mat = simple_material("TMP_Label_" + board_id, srgb("#e6eef8"), 0.5)
    backdrop_mat = simple_material("TMP_Backdrop_" + board_id, srgb("#2b3340"), 0.72)
    check_mat = checker_material("TMP_Checker_" + board_id)
    temp_materials = [plinth_mat, label_mat, backdrop_mat, check_mat]
    temp_objects = []
    temp_meshes = []
    temp_curves = []

    def add_obj(obj):
        collection.objects.link(obj)
        temp_objects.append(obj)
        if obj.type == "MESH":
            temp_meshes.append(obj.data)
        elif obj.type == "FONT":
            temp_curves.append(obj.data)
        return obj

    board_cz = 0.0
    for index, (material, meta) in enumerate(items):
        col, row = index % cols, index // cols
        cx = (col - (cols - 1) / 2.0) * cell_w
        cz = ((rows - 1) / 2.0 - row) * cell_h
        sx, sy = meta["tile_size_m"]
        if mode == "glass":
            add_obj(make_box(f"Card_{index}", (2.75, 0.08, 2.05), (cx, 0.95, cz + 0.12), check_mat, bevel=0.01))
            add_obj(make_sphere(f"GlassSphere_{index}", 0.86, (cx - 0.34, -0.05, cz + 0.15), material))
            glass_cube = make_box(f"GlassCube_{index}", (0.88, 0.88, 0.88), (cx + 0.78, 0.08, cz - 0.30),
                                  material, subdiv=2, bevel=0.06)
            add_obj(glass_cube)
        elif mode == "paint":
            add_obj(make_sphere(f"PaintSphere_{index}", 0.92, (cx - 0.25, -0.05, cz + 0.14), material))
            add_obj(make_box(f"PaintBlock_{index}", (0.85, 0.85, 1.25), (cx + 0.90, 0.05, cz - 0.05),
                             material, subdiv=2, bevel=0.10))
        elif mode == "emissive":
            add_obj(make_neon_ring(f"NeonRing_{index}", (cx, -0.10, cz + 0.20), material))
            add_obj(make_box(f"EmitterCube_{index}", (0.42, 0.42, 0.42), (cx + 0.95, -0.1, cz - 0.40),
                             material, bevel=0.04))
        else:
            slab = make_box(f"Slab_{meta['key']}", (2.08, 0.40, 1.82), (cx - 0.08, 0.0, cz + 0.13),
                            material, (sx, sy), subdiv=4, bevel=0.032)
            add_obj(slab)
            add_obj(make_sphere(f"Sphere_{meta['key']}", 0.35, (cx + 0.86, -0.33, cz - 0.42),
                                material, (sx, sy)))
        add_obj(make_box(f"Plinth_{index}", (cell_w * 0.86, 0.84, 0.11), (cx, 0.08, cz - 0.94), plinth_mat, bevel=0.02))
        subtitle = f"{meta['tile_size_m'][0]:.2f} x {meta['tile_size_m'][1]:.2f} m" if mode == "surface" else meta["category"]
        tag = "CC0" if meta["license"] == CC0_LICENSE else ("Open3Dhk" if meta["category"] == "Hong Kong Facades" else "Procedural")
        label_text = f"{meta['title']}\n{subtitle} | {tag}"
        add_obj(make_text(f"Text_{index}", label_text, (cx, -0.46, cz - 1.17), 0.155, label_mat))

    add_obj(make_box("Backdrop", (board_w + 5.0, 0.14, board_h + 5.0), (0.0, 1.65, board_cz), backdrop_mat, bevel=0.0))
    add_obj(make_box("Floor", (board_w + 8.0, 8.0, 0.12), (0.0, -1.5, -board_h * 0.5 - 0.45), plinth_mat, bevel=0.0))

    target = Vector((0.0, 0.0, 0.0))
    for light in (
        add_area_light(collection, "Key", Vector((-board_w * 0.38, -8.0, board_h * 0.52 + 4)), target, board_w * 210, 5.5, (1.0, 0.90, 0.80)),
        add_area_light(collection, "Fill", Vector((board_w * 0.42, -6.0, 2.0)), target, board_w * 120, 6.0, (0.72, 0.85, 1.0)),
        add_area_light(collection, "Strip", Vector((0.0, 0.6, board_h * 0.55 + 3)), target, board_w * 150, 4.0, (1.0, 1.0, 1.0)),
    ):
        temp_objects.append(light)

    cam_data = bpy.data.cameras.new("Camera_" + board_id)
    cam_data.type = "ORTHO"
    cam_data.ortho_scale = max(board_w * 1.08, board_h * (width / height))
    cam = bpy.data.objects.new("Camera_" + board_id, cam_data)
    cam.location = (0.0, -max(22.0, board_h * 3.2), 1.6)
    cam.rotation_euler = (target - cam.location).to_track_quat("-Z", "Y").to_euler()
    collection.objects.link(cam)
    scene.camera = cam
    if mode in ("paint", "emissive"):
        make_compositor_glow(scene)

    path.parent.mkdir(parents=True, exist_ok=True)
    scene.render.filepath = str(path)
    with bpy.context.temp_override(scene=scene):
        bpy.ops.render.render(write_still=True)

    bpy.data.scenes.remove(scene)
    for obj in temp_objects:
        if obj.name in bpy.data.objects:
            bpy.data.objects.remove(obj, do_unlink=True)
    for datablocks in (temp_meshes, temp_curves):
        for block in list(datablocks):
            if block.users == 0:
                if isinstance(block, bpy.types.Mesh):
                    bpy.data.meshes.remove(block)
                else:
                    bpy.data.curves.remove(block)
    bpy.data.collections.remove(collection)
    for mat in temp_materials:
        if mat.users == 0:
            bpy.data.materials.remove(mat)
    return width, height


def make_paths_relative(blend_path: Path) -> None:
    for image in bpy.data.images:
        if image.source != "FILE" or not image.filepath:
            continue
        raw = Path(image.filepath.replace("//", str(blend_path.parent) + "\\", 1)) if image.filepath.startswith("//") else Path(image.filepath)
        if not raw.is_absolute():
            raw = Path.cwd() / raw
        abs_path = raw.resolve()
        if abs_path.is_file():
            rel = os.path.relpath(abs_path, blend_path.parent).replace("\\", "/")
            image.filepath = "//" + rel


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--skip-renders", action="store_true")
    parser.add_argument("--only-board", default="", help="Render only one preview filename")
    args = parser.parse_args()

    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.context.preferences.filepaths.save_version = 0
    sources = json.loads((ART / "sources.json").read_text(encoding="utf-8"))["materials"]

    pairs: list[tuple[bpy.types.Material, dict]] = []
    cc0_pairs = [build_cc0_material(record) for record in sources]
    utility_pairs = build_utility_materials()
    swiss_pairs = build_swiss_materials()
    hk_pairs = build_hk_materials()
    pairs.extend(cc0_pairs)
    pairs.extend(swiss_pairs)
    pairs.extend(utility_pairs)
    pairs.extend(hk_pairs)

    names = [m.name for m, _ in pairs]
    if len(names) != len(set(names)) or len(pairs) != 38:
        raise RuntimeError(f"Expected 38 uniquely named materials, got {len(pairs)} ({len(set(names))} unique)")

    write_asset_catalogs()
    scene = build_library_scene(pairs)
    # Remove unused default startup datablocks before saving.
    for material in list(bpy.data.materials):
        if material.users == 0 and not material.asset_data:
            bpy.data.materials.remove(material)
    make_paths_relative(BLEND_PATH)
    ART.mkdir(parents=True, exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=str(BLEND_PATH), check_existing=False)
    print(f"[Library] saved {BLEND_PATH} ({BLEND_PATH.stat().st_size} bytes, {len(pairs)} materials)", flush=True)

    board_specs = [
        ("01_swiss_procedural.png", "Swiss procedural library", swiss_pairs, 4, "surface"),
        ("02_cc0_architecture.png", "CC0 masonry, plaster & ceramic",
         [p for p in cc0_pairs if p[1]["category"] in ("Masonry", "Plaster & Concrete", "Ceramic")], 4, "surface"),
        ("03_cc0_metal_wood_roof_paving.png", "CC0 metal, wood, roofing & paving",
         [p for p in cc0_pairs if p[1]["category"] in ("Metal", "Wood", "Roofing", "Paving")], 5, "surface"),
        ("04_hongkong_facades.png", "Hong Kong facade library", hk_pairs, 3, "surface"),
        ("05_glass_paint_emissive.png", "Glass, car paint & emissive", [
            p for p in utility_pairs if p[1]["category"] == "Glass"
        ] + [p for p in utility_pairs if p[1]["category"] != "Glass"], 4, "utility"),
    ]
    previews = []
    if not args.skip_renders:
        for filename, title, items, cols, kind in board_specs:
            if args.only_board and args.only_board != filename:
                continue
            out = PREVIEWS / filename
            if kind == "utility":
                # Glass, paint and emitter each get tailored geometry within one studio board.
                w, h = render_mixed_utility_board(items, out)
            else:
                w, h = render_board(filename[:-4], items, cols, out, "surface")
            previews.append({"file": f"previews/{filename}", "title": title, "width": w, "height": h,
                             "bytes": out.stat().st_size, "sha256": sha256_file(out)})
            print(f"[Library] rendered {out} ({w}x{h})", flush=True)
    if not args.skip_renders:
        known = {p["file"]: p for p in previews}
        ordered_previews = []
        for filename, title, _, _, _ in board_specs:
            key = f"previews/{filename}"
            out = PREVIEWS / filename
            if key in known:
                ordered_previews.append(known[key])
            elif out.is_file():
                from PIL import Image
                with Image.open(out) as im:
                    w, h = im.size
                ordered_previews.append({"file": key, "title": title, "width": w, "height": h,
                                         "bytes": out.stat().st_size, "sha256": sha256_file(out)})
        previews = ordered_previews

    manifest = {
        "schema": 1,
        "blend_file": BLEND_PATH.name,
        "blend_bytes": BLEND_PATH.stat().st_size,
        "blend_sha256": sha256_file(BLEND_PATH),
        "asset_catalog_file": CATS_PATH.name,
        "material_count": len(pairs),
        "counts_by_license": {
            CC0_LICENSE: sum(1 for _, m in pairs if m["license"] == CC0_LICENSE),
            ORIGINAL_LICENSE: sum(1 for _, m in pairs if m["license"] == ORIGINAL_LICENSE),
            HK_LICENSE: sum(1 for _, m in pairs if m["license"] == HK_LICENSE),
        },
        "catalogs": [{"path": name, "uuid": uid} for name, uid in CATALOGS.items()],
        "naming_convention": "HX_<ReadableName>; original HK source name preserved in material['source_material_name']",
        "uv_convention": "For texture-based materials UV 0..1 covers one physical tile of tile_size_m; Mapping node HX_UV_Repeat scales repeats.",
        "materials": [m for _, m in pairs],
        "previews": previews,
        "overview_preview": "previews/material_library_overview.jpg",
    }
    overview = write_overview_sheet()
    if overview is not None:
        manifest["overview_sha256"] = sha256_file(overview)
        manifest["overview_bytes"] = overview.stat().st_size
    MANIFEST_PATH.write_text(json.dumps(manifest, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
    print(f"[Library] wrote {MANIFEST_PATH}", flush=True)
    return 0


def render_mixed_utility_board(items: list[tuple[bpy.types.Material, dict]], path: Path) -> tuple[int, int]:
    by_key = {meta["key"]: (m, meta) for m, meta in items}
    ordered = [
        by_key["clear_architectural_glass"], by_key["frosted_glass"],
        by_key["cobalt_metallic_paint"], by_key["cyan_neon_emitter"],
    ]
    # Render inside the context scene: standalone bpy module renders ignore scene= on some nodes setups.
    scene = bpy.context.scene
    for lc in scene.view_layers[0].layer_collection.children:
        lc.exclude = True
    setup_render_scene("Render_05_utility", samples=56, scene=scene)
    width, height = 2200, 820
    scene.render.resolution_x, scene.render.resolution_y = width, height
    collection = bpy.data.collections.new("Preview_05_utility")
    scene.collection.children.link(collection)
    plinth_mat = simple_material("TMP_U_Plinth", srgb("#202834"), 0.52, 0.18)
    label_mat = simple_material("TMP_U_Label", srgb("#eef4fc"), 0.5)
    backdrop_mat = simple_material("TMP_U_Backdrop", srgb("#2d3644"), 0.68)
    check_mat = checker_material("TMP_U_Checker")
    temp_mats = [plinth_mat, label_mat, backdrop_mat, check_mat]
    temp_objs, temp_meshes, temp_curves = [], [], []

    def add(obj):
        collection.objects.link(obj)
        temp_objs.append(obj)
        if obj.type == "MESH":
            temp_meshes.append(obj.data)
        elif obj.type == "FONT":
            temp_curves.append(obj.data)
        return obj

    for index, (material, meta) in enumerate(ordered):
        cx = (index - 1.5) * 4.1
        cat = meta["category"]
        if cat == "Glass":
            add(make_box(f"CheckerCard_{index}", (3.3, 0.08, 2.6), (cx, 1.1, 0.35), check_mat, bevel=0.01))
            add(make_sphere(f"GlassSphere_{index}", 1.03, (cx - 0.42, -0.05, 0.35), material))
            add(make_box(f"GlassCube_{index}", (1.05, 1.05, 1.05), (cx + 0.95, 0.02, -0.05), material, subdiv=3, bevel=0.07))
        elif cat == "Automotive Coatings":
            add(make_sphere("PaintSphere", 1.12, (cx - 0.32, -0.05, 0.38), material))
            add(make_box("PaintSculptureBlock", (1.05, 1.05, 1.45), (cx + 1.12, 0.02, 0.05), material, subdiv=3, bevel=0.14))
        else:
            add(make_neon_ring("NeonHeroRing", (cx - 0.1, -0.05, 0.38), material))
            add(make_box("EmitterCore", (0.50, 0.50, 0.50), (cx + 1.08, -0.1, -0.20), material, bevel=0.05))
        add(make_box(f"Plinth_{index}", (3.5, 1.0, 0.14), (cx, 0.1, -1.05), plinth_mat, bevel=0.03))
        note = meta["shader_notes"]
        if len(note) > 42:
            note = note.replace("Transmission Weight", "Trans.").replace("Coat Weight", "Coat")
        add(make_text(f"Label_{index}", f"{meta['title']}\n{note}", (cx, -0.52, -1.38), 0.19, label_mat))

    add(make_box("Backdrop", (20.0, 0.14, 8.0), (0.0, 1.8, 0.0), backdrop_mat, bevel=0.0))
    target = Vector((0.0, 0.0, 0.0))
    lights = [
        add_area_light(collection, "KeyStrip", Vector((-6.5, -6.0, 5.5)), target, 2300, 3.5, (1.0, 0.91, 0.82)),
        add_area_light(collection, "RimStrip", Vector((6.5, -3.0, 4.0)), target, 1900, 3.0, (0.68, 0.84, 1.0)),
        add_area_light(collection, "TopBar", Vector((0.0, 0.5, 6.5)), target, 2200, 5.0, (1.0, 1.0, 1.0)),
    ]
    for light in lights:
        temp_objs.append(light)
    cam_data = bpy.data.cameras.new("UtilityCamera")
    cam_data.type = "ORTHO"
    cam_data.ortho_scale = 18.6
    cam = bpy.data.objects.new("UtilityCamera", cam_data)
    cam.location = (0.0, -26.0, 1.2)
    cam.rotation_euler = (target - cam.location).to_track_quat("-Z", "Y").to_euler()
    collection.objects.link(cam)
    scene.camera = cam
    make_compositor_glow(scene)
    scene.render.filepath = str(path)
    path.parent.mkdir(parents=True, exist_ok=True)
    with bpy.context.temp_override(scene=scene):
        bpy.ops.render.render(write_still=True)

    for obj in temp_objs:
        if obj.name in bpy.data.objects:
            bpy.data.objects.remove(obj, do_unlink=True)
    for block in temp_meshes:
        if block.users == 0:
            bpy.data.meshes.remove(block)
    for block in temp_curves:
        if block.users == 0:
            bpy.data.curves.remove(block)
    bpy.data.collections.remove(collection)
    for mat in temp_mats:
        if mat.users == 0:
            bpy.data.materials.remove(mat)
    if scene.world is not None and scene.world.name.startswith("Render_05_utility"):
        world = scene.world
        scene.world = None
        bpy.data.worlds.remove(world)
    return width, height


def write_overview_sheet() -> Path | None:
    filenames = [
        "01_swiss_procedural.png",
        "02_cc0_architecture.png",
        "03_cc0_metal_wood_roof_paving.png",
        "04_hongkong_facades.png",
        "05_glass_paint_emissive.png",
    ]
    paths = [PREVIEWS / name for name in filenames]
    if not all(p.is_file() for p in paths):
        return None
    from PIL import Image, ImageDraw, ImageFont

    headers = [
        "01  Swiss Procedural Masonry / Concrete (Horizons Original)",
        "02  CC0 Masonry, Plaster & Ceramic (ambientCG)",
        "03  CC0 Metal, Wood, Roofing & Paving (ambientCG)",
        "04  Hong Kong Facade Swatches (Open3Dhk / DATA.GOV.HK terms)",
        "05  Glass, Metallic Car Paint & Neon Emitter (Horizons Original)",
    ]
    width = 1800
    pad = 24
    header_h = 52
    try:
        font = ImageFont.truetype("segoeui.ttf", 25)
    except OSError:
        font = ImageFont.load_default()
    blocks = []
    for path in paths:
        with Image.open(path) as im:
            blocks.append(im.convert("RGB").copy())
    scaled_h = []
    for im in blocks:
        scaled_h.append(int(round(im.height * (width - 2 * pad) / im.width)))
    total_h = pad + sum(header_h + h + pad for h in scaled_h)
    sheet = Image.new("RGB", (width, total_h), (18, 23, 31))
    draw = ImageDraw.Draw(sheet)
    y = pad
    for header, im, sh in zip(headers, blocks, scaled_h):
        draw.rectangle((pad, y, width - pad, y + header_h - 8), fill=(30, 39, 52))
        draw.text((pad + 16, y + 11), header, fill=(232, 240, 250), font=font)
        y += header_h
        resized = im.resize((width - 2 * pad, sh), Image.Resampling.LANCZOS)
        sheet.paste(resized, (pad, y))
        y += sh + pad
    out = PREVIEWS / "material_library_overview.jpg"
    sheet.save(out, quality=90, optimize=True)
    return out


if __name__ == "__main__":
    raise SystemExit(main())
