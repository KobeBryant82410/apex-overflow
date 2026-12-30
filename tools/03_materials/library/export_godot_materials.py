#!/usr/bin/env python3
"""Export the CC0 material library to Godot-ready runtime textures and manifests.

Run after build_exterior_wall_materials.py and fetch_ambientcg_materials.py:
    python tools/03_materials/library/export_godot_materials.py
"""

from __future__ import annotations

import json
import shutil
from pathlib import Path

import numpy as np
from PIL import Image

from ambientcg_catalog import ASSETS, RUNTIME_FACADES, RUNTIME_ROOFS


ROOT = Path(__file__).resolve().parents[3]
ART = ROOT / "art_sources/material_library"
RUNTIME = ROOT / "release/godot/assets/materials"
WALL_OUT = RUNTIME / "exterior_wall"
ROOF_OUT = RUNTIME / "roof"
LIB_OUT = RUNTIME / "pbr_library"


def srgb_to_linear(values: np.ndarray) -> np.ndarray:
    return np.where(values <= 0.04045, values / 12.92, ((values + 0.055) / 1.055) ** 2.4)


def load_rgb(path: Path, size: tuple[int, int]) -> np.ndarray:
    with Image.open(path) as image:
        if image.size != size:
            image = image.resize(size, Image.Resampling.LANCZOS)
        return np.asarray(image.convert("RGB"), dtype=np.float32) / 255.0


def load_gray(path: Path | None, size: tuple[int, int], default: float) -> np.ndarray:
    if path is None or not path.is_file():
        return np.full((size[1], size[0]), default, dtype=np.float32)
    with Image.open(path) as image:
        if image.size != size:
            image = image.resize(size, Image.Resampling.LANCZOS)
        return np.asarray(image.convert("L"), dtype=np.float32) / 255.0


def save_orm(path: Path, ao: np.ndarray, rough: np.ndarray, blue: np.ndarray) -> None:
    stacked = np.clip(np.stack([ao, rough, blue], axis=-1) * 255.0, 0, 255).astype(np.uint8)
    Image.fromarray(stacked, "RGB").save(path, quality=95, subsampling=0, optimize=True)


def copy_jpg(source: Path, target: Path) -> None:
    target.parent.mkdir(parents=True, exist_ok=True)
    shutil.copyfile(source, target)


def remove_child(path: Path) -> None:
    resolved = path.resolve()
    allowed = (RUNTIME.resolve(),)
    if not any(resolved != base and resolved.is_relative_to(base) for base in allowed):
        raise RuntimeError(f"Refusing to remove outside runtime material folders: {resolved}")
    if path.is_dir():
        shutil.rmtree(path)
    elif path.exists():
        path.unlink()


def main() -> int:
    sources = {m["key"]: m for m in json.loads((ART / "sources.json").read_text(encoding="utf-8"))["materials"]}
    by_key = {entry["key"]: entry for entry in ASSETS}
    LIB_OUT.mkdir(parents=True, exist_ok=True)
    WALL_OUT.mkdir(parents=True, exist_ok=True)
    ROOF_OUT.mkdir(parents=True, exist_ok=True)

    runtime_entries = []
    for entry in ASSETS:
        key = entry["key"]
        source = sources[key]
        maps = source["maps"]
        size = (maps["albedo"]["width"], maps["albedo"]["height"])
        folder = LIB_OUT / key
        if folder.exists():
            remove_child(folder)
        folder.mkdir(parents=True)
        albedo_path = ART / maps["albedo"]["file"]
        copy_jpg(albedo_path, folder / f"{key}_albedo.jpg")
        copy_jpg(ART / maps["normal"]["file"], folder / f"{key}_normal.jpg")

        ao = load_gray(ART / maps["ao"]["file"] if "ao" in maps else None, size, 1.0)
        rough = load_gray(ART / maps["roughness"]["file"], size, 0.7)
        metal = np.zeros_like(rough)
        if entry["category"] == "Metal" and "metallic" in maps:
            metal = load_gray(ART / maps["metallic"]["file"], size, 1.0)
        save_orm(folder / f"{key}_orm.jpg", ao, rough, metal)

        with Image.open(albedo_path) as im:
            im = im.resize((192, max(1, round(192 * size[1] / size[0]))), Image.Resampling.BOX).convert("RGB")
            arr = np.asarray(im, dtype=np.float32) / 255.0
        mean_linear = [round(float(v), 5) for v in srgb_to_linear(arr).mean(axis=(0, 1))]
        runtime_entries.append({
            "key": key,
            "title": entry["title"],
            "category": entry["category"],
            "tile_size": list(entry["size"]),
            "normal_strength": entry["normal"],
            "mean_linear": mean_linear,
            "mean_roughness": round(float(rough.mean()), 4),
            "mean_metallic": round(float(metal.mean()), 4),
            "maps": {
                "albedo": f"{key}/{key}_albedo.jpg",
                "normal": f"{key}/{key}_normal.jpg",
                "orm": f"{key}/{key}_orm.jpg",
            },
            "source_url": source["source_url"],
            "license": source["license"],
        })

    valid_keys = {entry["key"] for entry in ASSETS}
    for child in LIB_OUT.iterdir():
        if child.is_dir() and child.name not in valid_keys:
            remove_child(child)
    catalog = {
        "schema": 1,
        "root": "res://assets/materials/pbr_library/",
        "convention": "albedo sRGB JPG; tangent normal +Y JPG; ORM Non-Color JPG (R=AO, G=Roughness, B=Metallic)",
        "license": "CC0-1.0 (ambientCG)",
        "materials": runtime_entries,
    }
    (LIB_OUT / "catalog.json").write_text(json.dumps(catalog, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")

    wall_manifest_path = WALL_OUT / "exterior_wall_manifest.json"
    if not wall_manifest_path.is_file():
        raise FileNotFoundError(f"Run Swiss exterior-wall bake first: missing {wall_manifest_path}")
    wall_manifest = json.loads(wall_manifest_path.read_text(encoding="utf-8"))
    base_layers = [item for item in wall_manifest["layers"] if 0 <= int(item["layer"]) < 8]
    if len(base_layers) != 8:
        raise RuntimeError(f"Expected 8 Swiss base wall layers, found {len(base_layers)}")
    new_layers = []
    for offset, (catalog_key, shader_key, size_override) in enumerate(RUNTIME_FACADES):
        entry = by_key[catalog_key]
        source = sources[catalog_key]
        maps = source["maps"]
        sx, sy = size_override or entry["size"]
        size = (maps["albedo"]["width"], maps["albedo"]["height"])
        albedo_path = ART / maps["albedo"]["file"]
        normal_out = WALL_OUT / f"{shader_key}_normal.png"
        orm_out = WALL_OUT / f"{shader_key}_orm.jpg"
        albedo_out = WALL_OUT / f"{shader_key}_albedo.jpg"
        copy_jpg(albedo_path, albedo_out)
        with Image.open(ART / maps["normal"]["file"]) as nim:
            nim.convert("RGB").save(normal_out, optimize=True)
        ao = load_gray(ART / maps["ao"]["file"] if "ao" in maps else None, size, 1.0)
        rough = load_gray(ART / maps["roughness"]["file"], size, 0.7)
        height = load_gray(ART / maps["height"]["file"] if "height" in maps else None, size, 0.5)
        save_orm(orm_out, ao, rough, height)
        with Image.open(albedo_path) as im:
            arr = np.asarray(im.convert("RGB"), dtype=np.float32) / 255.0
        mean_linear = [round(float(v), 5) for v in srgb_to_linear(arr).mean(axis=(0, 1))]
        new_layers.append({
            "layer": 8 + offset,
            "key": shader_key,
            "label": entry["title"],
            "tile_size": sx,
            "tile_size_xy": [sx, sy],
            "mean_linear": mean_linear,
            "source": source["source_url"],
            "license": "CC0-1.0",
        })
    wall_manifest["version"] = 4
    wall_manifest["layers"] = base_layers + new_layers
    wall_manifest_path.write_text(json.dumps(wall_manifest, indent=2) + "\n", encoding="utf-8")

    roof_layers = []
    for index, key in enumerate(RUNTIME_ROOFS):
        entry = by_key[key]
        source = sources[key]
        maps = source["maps"]
        size = (maps["albedo"]["width"], maps["albedo"]["height"])
        albedo_out = ROOF_OUT / f"{key}_albedo.jpg"
        normal_out = ROOF_OUT / f"{key}_normal.png"
        copy_jpg(ART / maps["albedo"]["file"], albedo_out)
        with Image.open(ART / maps["normal"]["file"]) as nim:
            nim.convert("RGB").save(normal_out, optimize=True)
        ao = load_gray(ART / maps["ao"]["file"] if "ao" in maps else None, size, 1.0)
        rough = load_gray(ART / maps["roughness"]["file"], size, 0.75)
        height = load_gray(ART / maps["height"]["file"] if "height" in maps else None, size, 0.5)
        save_orm(ROOF_OUT / f"{key}_orm.jpg", ao, rough, height)
        with Image.open(ART / maps["albedo"]["file"]) as im:
            arr = np.asarray(im.convert("RGB"), dtype=np.float32) / 255.0
        roof_layers.append({
            "layer": index,
            "key": key,
            "title": entry["title"],
            "tile_size": list(entry["size"]),
            "mean_linear": [round(float(v), 5) for v in srgb_to_linear(arr).mean(axis=(0, 1))],
            "license": "CC0-1.0",
        })
    (ROOF_OUT / "roof_manifest.json").write_text(json.dumps({
        "schema": 1, "license": "CC0-1.0 (ambientCG)", "layers": roof_layers,
    }, indent=2) + "\n", encoding="utf-8")

    print(f"[Export] pbr_library={len(runtime_entries)} materials, facades={len(base_layers) + len(new_layers)} layers, roofs={len(roof_layers)} layers")
    print("DefaultTileSizes new:", [m["tile_size_xy"] for m in new_layers])
    print("DefaultMeans new:", [m["mean_linear"] for m in new_layers])
    print("Roof defaults tile/mean:", [(m["tile_size"], m["mean_linear"]) for m in roof_layers])
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
