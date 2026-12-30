"""Bake Hong Kong exterior-wall material maps with Blender 4.5 LTS.

Usage from the repository root:

    blender --background --factory-startup --python tools/03_materials/hongkong_facades/bake_hongkong_facades.py -- \
        --source-root release/godot/assets/models/hongkong/workshop \
        --output art_sources/hongkong_facades --size 1024

The source photos are already-shipped, photo-surveyed Open3Dhk texture atlases.
This script selects clean wall swatches, mirror-wraps them into a tileable
albedo input, constructs calibrated material nodes, and lets Cycles bake Base
Color, tangent-space Normal and Roughness maps. Normal and roughness are
derived material estimates from the photographed luminance. They are not
measured PBR maps and the script does not import meshes, change game assets or
run any map build.
"""

import argparse
import datetime
import hashlib
import json
from pathlib import Path
import sys
import time

import bpy
import numpy as np


# crop = x, y, width, height in source pixels measured from the image's top-left.
# roughness_stops = (linear luminance, roughness) pairs used by a Blender
# ColorRamp. Stops sit inside each swatch's measured linear-luminance span
# (roughly its p05..p95 range), so recesses and glaze can actually separate
# instead of saturating at one end of the ramp. bump_distance is in Blender
# metres for a one-metre UV tile.
PROFILES = [
    {
        "key": "hk_warm_render",
        "title": "暖米色批荡",
        "class": "painted cement render",
        "source_id": "B372311815801063A0",
        "source_image": "B372311815801063A0_001.jpg",
        "crop": [135, 400, 300, 300],
        "roughness_stops": [(0.415, 0.88), (0.472, 0.79)],
        "bump_distance_m": 0.006,
        "bump_strength": 0.20,
        "notes": "保留原批荡的细微流痕和温暖底色，减弱粗糙度以避免像金属板。",
    },
    {
        "key": "hk_cream_mosaic",
        "title": "奶油色细方马赛克",
        "class": "glazed ceramic mosaic",
        "source_id": "B372311815801063A0",
        "source_image": "B372311815801063A0_001.jpg",
        "crop": [3120, 900, 320, 320],
        "roughness_stops": [(0.46, 0.72), (0.90, 0.34)],
        "bump_distance_m": 0.006,
        "bump_strength": 0.44,
        "notes": "深色灰缝较粗糙，奶油色釉面较光滑。",
    },
    {
        "key": "hk_taupe_mosaic",
        "title": "灰褐长条陶瓷马赛克",
        "class": "vertical ceramic mosaic",
        "source_id": "B373691815402063A0",
        "source_image": "B373691815402063A0_001.jpg",
        "crop": [2100, 1300, 520, 520],
        "roughness_stops": [(0.28, 0.80), (0.69, 0.35)],
        "bump_distance_m": 0.008,
        "bump_strength": 0.48,
        "notes": "保留竖条砖的错缝、局部掉角和旧化色差。",
    },
    {
        "key": "hk_charcoal_strip_tile",
        "title": "炭灰细条砖",
        "class": "charcoal linear tile",
        "source_id": "B373691815402063A0",
        "source_image": "B373691815402063A0_001.jpg",
        "crop": [2860, 500, 384, 384],
        "roughness_stops": [(0.105, 0.76), (0.235, 0.46)],
        "bump_distance_m": 0.008,
        "bump_strength": 0.50,
        "notes": "原贴图中的深灰横向挂砖，凹缝略粗糙，砖面有轻微釉光。",
    },
    {
        "key": "hk_ivory_stone_panel",
        "title": "象牙色石材挂板",
        "class": "large dressed stone cladding",
        "source_id": "B373611814701063A0",
        "source_image": "B373611814701063A0_002.jpg",
        "crop": [2260, 230, 520, 520],
        "roughness_stops": [(0.16, 0.88), (0.77, 0.52)],
        "bump_distance_m": 0.012,
        "bump_strength": 0.42,
        "notes": "分缝为真实挂板线，板面保留淡云纹。",
    },
    {
        "key": "hk_granite_panel",
        "title": "冷灰花岗岩板",
        "class": "flamed granite cladding",
        "source_id": "B373771801401063A0",
        "source_image": "B373771801401063A0_007.jpg",
        "crop": [2300, 800, 600, 600],
        "roughness_stops": [(0.14, 0.90), (0.64, 0.57)],
        "bump_distance_m": 0.012,
        "bump_strength": 0.46,
        "notes": "保留烧面花岗岩颗粒和真实横向分板。",
    },
    {
        "key": "hk_terracotta_mosaic",
        "title": "赤陶色小砖",
        "class": "terracotta mosaic tile",
        "source_id": "B355151718701063A0",
        "source_image": "B355151718701063A0_001.jpg",
        "crop": [400, 24, 256, 256],
        "roughness_stops": [(0.048, 0.92), (0.122, 0.58)],
        "bump_distance_m": 0.010,
        "bump_strength": 0.52,
        "notes": "来自真实赤陶竖向挂砖，保留窑烧色差与细密接缝。",
    },
    {
        "key": "hk_ochre_masonry",
        "title": "赭灰色饰面砌块",
        "class": "ochre-grey masonry units",
        "source_id": "B355151718701063A0",
        "source_image": "B355151718701063A0_001.jpg",
        "crop": [1500, 1020, 360, 360],
        "roughness_stops": [(0.055, 0.94), (0.34, 0.74)],
        "bump_distance_m": 0.012,
        "bump_strength": 0.46,
        "notes": "保留小块错缝、灰缝和局部黄褐色窑变。",
    },
    {
        "key": "hk_red_brick",
        "title": "旧红砖",
        "class": "weathered red clay brick",
        "source_id": "B355151718701063A0",
        "source_image": "B355151718701063A0_001.jpg",
        "crop": [552, 1440, 192, 192],
        "roughness_stops": [(0.055, 0.95), (0.175, 0.74)],
        "bump_distance_m": 0.012,
        "bump_strength": 0.54,
        "notes": "从同一扫描图集的无孔洞红砖区域取得，焙烧深浅和灰缝保留。",
    },
]


def parse_args():
    argv = sys.argv[sys.argv.index("--") + 1 :] if "--" in sys.argv else []
    parser = argparse.ArgumentParser()
    parser.add_argument("--source-root", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--size", type=int, default=1024)
    parser.add_argument("--only", nargs="*", default=[])
    return parser.parse_args(argv)


def sha256_file(path):
    digest = hashlib.sha256()
    with path.open("rb") as stream:
        while chunk := stream.read(1024 * 1024):
            digest.update(chunk)
    return digest.hexdigest()


def read_pixels(image):
    width, height = image.size
    data = np.empty(width * height * 4, dtype=np.float32)
    image.pixels.foreach_get(data)
    return data.reshape(height, width, 4)


def make_seamless_swatch(profile, source_path, inputs_dir, final_size):
    """Crop a real photo swatch, resize it and mirror-wrap a 2 x 2 tile."""
    source = bpy.data.images.load(str(source_path), check_existing=False)
    width, height = source.size
    pixels = read_pixels(source).copy()
    x, y, crop_width, crop_height = profile["crop"]
    if x < 0 or y < 0 or x + crop_width > width or y + crop_height > height:
        raise ValueError(f"Crop outside {source_path}: {profile['crop']} vs {(width, height)}")

    # Photo coordinates in the profile are top-left based. Blender stores bottom-up.
    bottom = height - (y + crop_height)
    crop = pixels[bottom : bottom + crop_height, x : x + crop_width].copy()
    bpy.data.images.remove(source)

    # A 512 half-tile mirrored into four quadrants is continuous across every
    # repeat boundary. Final baking remains 1024 px so joints retain headroom
    # for normal-map sampling and mip generation in the downstream renderer.
    half = final_size // 2
    resized_image = bpy.data.images.new(
        profile["key"] + "_crop_resize", crop_width, crop_height, alpha=False, float_buffer=False
    )
    resized_image.colorspace_settings.name = "sRGB"
    resized_image.pixels.foreach_set(crop.ravel())
    resized_image.scale(half, half)
    resized = read_pixels(resized_image).copy()
    bpy.data.images.remove(resized_image)

    index = np.concatenate((np.arange(half), np.arange(half - 1, -1, -1)))
    tile = resized[np.ix_(index, index)].astype(np.float32)
    tile[:, :, 3] = 1.0
    seamless = bpy.data.images.new(
        profile["key"] + "_seamless_input", final_size, final_size, alpha=False, float_buffer=False
    )
    seamless.colorspace_settings.name = "sRGB"
    seamless.pixels.foreach_set(tile.ravel())
    path = inputs_dir / (profile["key"] + "_SeamlessAlbedo.png")
    seamless.file_format = "PNG"
    seamless.filepath_raw = str(path)
    seamless.save()
    bpy.data.images.remove(seamless)

    rgb = tile[:, :, :3]
    return {
        "path": path,
        "mean_linear_rgb": [round(float(v), 5) for v in rgb.mean(axis=(0, 1))],
        "std_linear_rgb": [round(float(v), 5) for v in rgb.std(axis=(0, 1))],
        "mirror_factor": 2,
        "half_tile_pixels": half,
    }


def build_source_material(profile, source_image):
    material = bpy.data.materials.new(profile["key"] + "_bake_nodes")
    material.use_nodes = True
    nodes = material.node_tree.nodes
    links = material.node_tree.links
    nodes.clear()

    output = nodes.new("ShaderNodeOutputMaterial")
    output.location = (760, 80)
    principled = nodes.new("ShaderNodeBsdfPrincipled")
    principled.location = (410, 80)
    links.new(principled.outputs["BSDF"], output.inputs["Surface"])

    photo = nodes.new("ShaderNodeTexImage")
    photo.label = "Real Hong Kong scanned wall swatch"
    photo.image = source_image
    photo.interpolation = "Linear"
    photo.extension = "REPEAT"
    photo.location = (-860, 180)
    links.new(photo.outputs["Color"], principled.inputs["Base Color"])

    luminance = nodes.new("ShaderNodeRGBToBW")
    luminance.label = "Photo luminance drives estimated material response"
    luminance.location = (-580, -100)
    links.new(photo.outputs["Color"], luminance.inputs["Color"])

    ramp = nodes.new("ShaderNodeValToRGB")
    ramp.label = "Calibrated roughness range"
    ramp.location = (-330, -80)
    stops = profile["roughness_stops"]
    elements = ramp.color_ramp.elements
    elements[0].position = stops[0][0]
    elements[0].color = (stops[0][1], stops[0][1], stops[0][1], 1.0)
    elements[1].position = stops[1][0]
    elements[1].color = (stops[1][1], stops[1][1], stops[1][1], 1.0)
    links.new(luminance.outputs["Val"], ramp.inputs["Fac"])
    links.new(ramp.outputs["Color"], principled.inputs["Roughness"])
    principled.inputs["Metallic"].default_value = 0.0

    bump = nodes.new("ShaderNodeBump")
    bump.label = "Luminance relief, not measured displacement"
    bump.location = (110, -230)
    bump.inputs["Strength"].default_value = profile["bump_strength"]
    bump.inputs["Distance"].default_value = profile["bump_distance_m"]
    links.new(luminance.outputs["Val"], bump.inputs["Height"])
    links.new(bump.outputs["Normal"], principled.inputs["Normal"])
    return material, luminance, principled


def bake_to_cycles(object_to_bake, material, suffix, colorspace, bake_type, filepath, target_size, **kwargs):
    scene = bpy.context.scene
    target = bpy.data.images.new(
        material.name + "_" + suffix, target_size, target_size,
        alpha=False, float_buffer=False
    )
    target.colorspace_settings.name = colorspace
    target_node = material.node_tree.nodes.new("ShaderNodeTexImage")
    target_node.label = "Active bake target " + suffix
    target_node.image = target
    target_node.location = (760, -280)
    for node in material.node_tree.nodes:
        node.select = False
    target_node.select = True
    material.node_tree.nodes.active = target_node

    bpy.ops.object.select_all(action="DESELECT")
    object_to_bake.select_set(True)
    bpy.context.view_layer.objects.active = object_to_bake
    bpy.ops.object.bake(type=bake_type, margin=16, use_clear=True, **kwargs)
    target.file_format = "PNG"
    target.filepath_raw = str(filepath)
    target.save()
    material.node_tree.nodes.remove(target_node)
    return target


def make_final_pbr_material(profile, base_image, normal_image, rough_image):
    material = bpy.data.materials.new(profile["key"])
    material["hk_display_name"] = profile["title"]
    material["hk_surface_class"] = profile["class"]
    material["hk_source_model"] = profile["source_id"]
    material["hk_source_image"] = profile["source_image"]
    material["hk_roughness_is_estimated"] = True
    material.use_nodes = True
    nodes = material.node_tree.nodes
    links = material.node_tree.links
    nodes.clear()
    output = nodes.new("ShaderNodeOutputMaterial")
    output.location = (600, 50)
    principled = nodes.new("ShaderNodeBsdfPrincipled")
    principled.location = (260, 50)
    links.new(principled.outputs["BSDF"], output.inputs["Surface"])

    base = nodes.new("ShaderNodeTexImage")
    base.label = "Baked Base Color"
    base.image = base_image
    base.location = (-520, 260)
    links.new(base.outputs["Color"], principled.inputs["Base Color"])

    rough = nodes.new("ShaderNodeTexImage")
    rough.label = "Baked Roughness (estimated)"
    rough.image = rough_image
    rough.location = (-520, -30)
    links.new(rough.outputs["Color"], principled.inputs["Roughness"])

    normal = nodes.new("ShaderNodeTexImage")
    normal.label = "Baked Tangent Normal (estimated relief)"
    normal.image = normal_image
    normal.location = (-520, -330)
    normal_map = nodes.new("ShaderNodeNormalMap")
    normal_map.location = (-210, -300)
    normal_map.inputs["Strength"].default_value = 1.0
    links.new(normal.outputs["Color"], normal_map.inputs["Color"])
    links.new(normal_map.outputs["Normal"], principled.inputs["Normal"])
    principled.inputs["Metallic"].default_value = 0.0
    return material


def render_board(profiles, preview_path):
    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.samples = 40
    scene.cycles.use_denoising = True
    scene.render.resolution_x = 1200
    scene.render.resolution_y = 1200
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.render.filepath = str(preview_path)
    scene.view_settings.view_transform = "AgX"
    scene.view_settings.look = "AgX - Medium High Contrast"

    world = bpy.data.worlds.new("HK material studio")
    world.use_nodes = True
    background = world.node_tree.nodes.get("Background")
    background.inputs["Color"].default_value = (0.055, 0.063, 0.075, 1.0)
    background.inputs["Strength"].default_value = 0.40
    scene.world = world

    camera_data = bpy.data.cameras.new("Material board ortho")
    camera_data.type = "ORTHO"
    camera_data.ortho_scale = 4.35
    camera = bpy.data.objects.new("Material board camera", camera_data)
    camera.location = (0.0, 0.0, 6.0)
    scene.collection.objects.link(camera)
    scene.camera = camera

    def add_area(name, location, energy, color, size):
        data = bpy.data.lights.new(name, "AREA")
        data.energy = energy
        data.color = color
        data.shape = "DISK"
        data.size = size
        obj = bpy.data.objects.new(name, data)
        obj.location = location
        obj.rotation_euler = (Vector((0.0, 0.0, 0.0)) - Vector(location)).to_track_quat("-Z", "Y").to_euler()
        scene.collection.objects.link(obj)

    from mathutils import Vector

    add_area("Key softbox", (-3.1, 2.4, 3.5), 430.0, (1.0, 0.86, 0.72), 2.6)
    add_area("Cool fill", (3.0, -1.2, 4.1), 190.0, (0.64, 0.79, 1.0), 3.4)
    bpy.ops.render.render(write_still=True)
    return scene.render.resolution_x, scene.render.resolution_y


def main():
    args = parse_args()
    source_root = args.source_root.resolve()
    output = args.output.resolve()
    if args.size < 256 or args.size % 4:
        raise ValueError("size must be a multiple of four and at least 256")
    maps_dir = output / "maps"
    inputs_dir = output / "inputs"
    previews_dir = output / "previews"
    for directory in (maps_dir, inputs_dir, previews_dir):
        directory.mkdir(parents=True, exist_ok=True)

    # Start with a genuinely empty Blender scene.
    bpy.ops.object.select_all(action="SELECT")
    bpy.ops.object.delete(use_global=False)
    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.samples = 1
    scene.cycles.use_denoising = False
    scene.render.bake.margin = 16
    scene.render.threads_mode = "AUTO"
    bpy.context.preferences.filepaths.save_version = 0
    scene.view_settings.view_transform = "Standard"
    scene.view_settings.look = "None"
    scene.view_settings.exposure = 0.0
    scene.view_settings.gamma = 1.0

    chosen = [p for p in PROFILES if not args.only or p["key"] in args.only]
    if not chosen:
        raise ValueError("No matching material profiles")
    results = []
    final_materials = []
    t_all = time.time()

    for index, profile in enumerate(chosen):
        started = time.time()
        source_path = source_root / profile["source_id"] / profile["source_image"]
        if not source_path.is_file():
            raise FileNotFoundError(source_path)
        swatch = make_seamless_swatch(profile, source_path, inputs_dir, args.size)
        source_image = bpy.data.images.load(str(swatch["path"]), check_existing=False)
        source_image.colorspace_settings.name = "sRGB"
        material, _, _ = build_source_material(profile, source_image)

        col, row = index % 3, index // 3
        bpy.ops.mesh.primitive_plane_add(size=1.0, location=((col - 1) * 1.38, (1 - row) * 1.38, 0.0))
        plane = bpy.context.active_object
        plane.name = "SHEET_" + profile["key"]
        plane.data.materials.append(material)

        paths = {
            "BaseColor": maps_dir / (profile["key"] + "_BaseColor.png"),
            "Normal": maps_dir / (profile["key"] + "_Normal.png"),
            "Roughness": maps_dir / (profile["key"] + "_Roughness.png"),
        }
        base_image = bake_to_cycles(
            plane, material, "BaseColor", "sRGB", "DIFFUSE", paths["BaseColor"], args.size, pass_filter={"COLOR"}
        )
        normal_image = bake_to_cycles(
            plane, material, "Normal", "Non-Color", "NORMAL", paths["Normal"], args.size, normal_space="TANGENT"
        )
        rough_image = bake_to_cycles(
            plane, material, "Roughness", "Non-Color", "ROUGHNESS", paths["Roughness"], args.size
        )
        final_material = make_final_pbr_material(profile, base_image, normal_image, rough_image)
        plane.data.materials.clear()
        plane.data.materials.append(final_material)
        final_materials.append(final_material)

        maps = {}
        for map_name, map_path in paths.items():
            maps[map_name] = {
                "file": map_path.relative_to(output).as_posix(),
                "bytes": map_path.stat().st_size,
                "sha256": sha256_file(map_path),
                "colorspace": "sRGB" if map_name == "BaseColor" else "Non-Color",
            }
        measured_rgb = {}
        measured_stats = {}
        for map_name, image in (("BaseColor", base_image), ("Normal", normal_image), ("Roughness", rough_image)):
            pixels = read_pixels(image)
            rgb = pixels[:, :, :3]
            measured_rgb[map_name] = [round(float(v), 5) for v in rgb.mean(axis=(0, 1))]
            measured_stats[map_name] = {
                "channel_min": [round(float(v), 5) for v in rgb.min(axis=(0, 1))],
                "channel_max": [round(float(v), 5) for v in rgb.max(axis=(0, 1))],
                "channel_std": [round(float(v), 5) for v in rgb.std(axis=(0, 1))],
            }
        record = {
            "key": profile["key"],
            "title": profile["title"],
            "surface_class": profile["class"],
            "source_model_id": profile["source_id"],
            "source_image": f"{profile['source_id']}/{profile['source_image']}",
            "source_image_sha256": sha256_file(source_path),
            "source_crop_top_left_xywh": profile["crop"],
            "seamless_wrap": "2 x 2 mirror of a resized real-photo swatch",
            "seamless_input_mean_linear_rgb": swatch["mean_linear_rgb"],
            "seamless_input_std_linear_rgb": swatch["std_linear_rgb"],
            "estimated_roughness_stops_luminance_to_value": profile["roughness_stops"],
            "estimated_bump_strength": profile["bump_strength"],
            "estimated_bump_distance_m_at_one_metre_uv_tile": profile["bump_distance_m"],
            "estimated_map_mean": measured_rgb,
            "estimated_map_stats": measured_stats,
            "maps": maps,
            "notes": profile["notes"],
            "bake_seconds": round(time.time() - started, 2),
        }
        results.append(record)
        print(
            "HKBAKE", profile["key"], "base", measured_rgb["BaseColor"],
            "rough", measured_rgb["Roughness"], "normal", measured_rgb["Normal"],
            f"{record['bake_seconds']}s", flush=True,
        )

    # Save a usable material-library scene. All mapping images are external
    # files relative to this .blend inside the same output tree.
    blend_path = output / "HongKongFacadeMaterials.blend"
    preview_file = previews_dir / "material_board.png"
    preview_size = render_board(chosen, preview_file)
    # The studio camera/lights were only for the preview. Keep them in the blend
    # so opening the file shows the comparison board directly.
    bpy.ops.wm.save_as_mainfile(filepath=str(blend_path), check_existing=False)

    manifest = {
        "schema": 1,
        "generated_utc": datetime.datetime.now(datetime.timezone.utc).isoformat(),
        "tool": "Blender Cycles headless material bake",
        "blender": bpy.app.version_string,
        "blender_build_hash": bpy.app.build_hash.decode("ascii") if isinstance(bpy.app.build_hash, bytes) else str(bpy.app.build_hash),
        "engine": "CYCLES",
        "device": "CPU",
        "map_size": args.size,
        "maps_per_material": ["BaseColor sRGB", "Normal tangent Non-Color", "Roughness Non-Color"],
        "estimate_disclosure": [
            "Base Color starts from real photographed Open3Dhk facade swatches in the shipped Hong Kong assets.",
            "Roughness is a calibrated ColorRamp of photographed linear luminance. It is an estimated material response, not a measured roughness value.",
            "Tangent normal is generated from a Bump node driven by photographed linear luminance. It is estimated relief, not LiDAR microgeometry or measured displacement.",
            "The swatch is mirror-wrapped 2 x 2 for tileability. Source crop coordinates preserve which real scan region was used.",
            "No game asset or running map was modified by this bake.",
        ],
        "preview": {"file": "previews/material_board.png", "size": preview_size},
        "blend_file": blend_path.name,
        "blend_bytes": blend_path.stat().st_size,
        "materials": results,
        "elapsed_seconds": round(time.time() - t_all, 2),
    }
    (output / "bake_manifest.json").write_text(json.dumps(manifest, indent=2, ensure_ascii=False) + "\n", encoding="utf8")
    print("HKBAKE_DONE", len(results), "materials", f"{time.time() - t_all:.1f}s", str(output), flush=True)


if __name__ == "__main__":
    main()
