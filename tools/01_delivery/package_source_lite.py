#!/usr/bin/env python3
"""Build or verify the lightweight HORIZONS source archive with runtime assets."""

from __future__ import annotations

import argparse
import os
import shutil
import time
import zipfile
from pathlib import Path


ROOT = Path(__file__).resolve().parents[2]
OUTPUT = ROOT / "Horizons-source-lite.zip"
PREFIX = "Horizons/"
ROOT_FILES = (
    ".gitignore",
    "README.md",
    "PACKAGE-INFO.md",
    "THIRD_PARTY_NOTICES.md",
    "启动游戏.bat",
    "创建桌面快捷方式.bat",
)
INCLUDE_DIRS = ("engine", "tools", "docs", "art_sources", "release/godot/assets")
ASSET_CATEGORIES = {"ai", "audio", "crowd", "fonts", "materials", "models", "nature", "sky", "ui"}
ART_CATEGORIES = {"audio_sources", "exterior_wall", "hongkong_facades", "hongkong_reference", "material_library"}
SKIP_DIRS = {
    ".git", ".godot", ".mono", ".tools", ".preview-tmp", ".collab",
    ".pytest_cache", ".ruff_cache", "bin", "obj", "__pycache__", "native-engine",
    "node_modules", "logs", "screenshots", "captures", "evidence",
    "test-results", "test_output", "test-output",
}
SKIP_SUFFIXES = {".pyc", ".user", ".lnk", ".tmp", ".part", ".bak", ".log"}
SKIP_NAMES = {"desktop.ini", "thumbs.db", ".ds_store"}
STORED = {".jpg", ".jpeg", ".png", ".webp", ".ico", ".mp3", ".ogg", ".wav", ".zip", ".gz"}
REQUIRED = {
    "README.md",
    "PACKAGE-INFO.md",
    "THIRD_PARTY_NOTICES.md",
    "engine/project.godot",
    "engine/export_presets.cfg",
    "engine/icon.ico",
    "engine/scripts/GameRoot.cs",
    "engine/scripts/SkyAtmosphere.cs",
    "tools/01_delivery/package_native_zip.py",
    "tools/01_delivery/package_source_lite.py",
    "docs/architecture/TECHNICAL_ARCHITECTURE.md",
    "art_sources/hongkong_facades/README.md",
    "art_sources/material_library/README.md",
    "art_sources/material_library/library_manifest.json",
    "art_sources/material_library/HorizonsMaterialLibrary.blend",
    "art_sources/material_library/blender_assets.cats.txt",
    "release/godot/assets/materials/pbr_library/catalog.json",
    "release/godot/assets/materials/roof/roof_manifest.json",
    "release/godot/assets/models/city_trees_scan/tree_small_02/tree_small_02_1k.gltf",
    "release/godot/assets/nature/plants/fir_sapling_medium/fir_sapling_medium_1k.gltf",
    "release/godot/assets/ai/overtake_policy.json",
}


def skipped(relative: Path) -> bool:
    parts = relative.parts
    if SKIP_DIRS.intersection(part.lower() for part in parts):
        return True
    if relative.as_posix().startswith("engine/assets/"):
        return True
    if relative.name.lower() in SKIP_NAMES or relative.suffix.lower() in SKIP_SUFFIXES:
        return True
    return False


def collect() -> dict[str, Path]:
    files: dict[str, Path] = {}
    for name in ROOT_FILES:
        file = ROOT / name
        if not file.is_file():
            raise FileNotFoundError(file)
        files[name] = file
    for base_name in INCLUDE_DIRS:
        base = ROOT / base_name
        if not base.is_dir():
            raise NotADirectoryError(base)
        for folder, dirs, names in os.walk(base):
            current = Path(folder)
            dirs[:] = sorted(name for name in dirs if name.lower() not in SKIP_DIRS)
            for name in sorted(names):
                file = current / name
                relative = file.relative_to(ROOT)
                if not skipped(relative):
                    files[relative.as_posix()] = file
    return files


def forbidden(relative: str) -> bool:
    path = Path(relative)
    if relative == "desktop.ini" or relative.endswith("/desktop.ini"):
        return True
    if relative.startswith("engine/assets/"):
        return True
    if relative.startswith("release/") and not relative.startswith("release/godot/assets/"):
        return True
    if SKIP_DIRS.intersection(part.lower() for part in path.parts):
        return True
    return path.suffix.lower() in SKIP_SUFFIXES


def validate_categories(sizes: dict[str, int]) -> None:
    missing_assets = sorted(
        category for category in ASSET_CATEGORIES
        if not any(name.startswith(f"release/godot/assets/{category}/") for name in sizes)
    )
    if missing_assets:
        raise ValueError(f"Missing runtime asset categories: {missing_assets}")
    missing_art = sorted(
        category for category in ART_CATEGORIES
        if not any(name.startswith(f"art_sources/{category}/") for name in sizes)
    )
    if missing_art:
        raise ValueError(f"Missing art source categories: {missing_art}")
    for name in sizes:
        path = Path(name)
        if name.startswith("release/godot/assets/"):
            category = path.parts[3]
            if category not in ASSET_CATEGORIES:
                raise ValueError(f"Uncategorized runtime asset: {name}")
        elif name.startswith("art_sources/"):
            if len(path.parts) < 3 or path.parts[1] not in ART_CATEGORIES:
                raise ValueError(f"Uncategorized art source: {name}")


def verify(path: Path, expected: dict[str, int] | None = None) -> None:
    with zipfile.ZipFile(path, allowZip64=True) as archive:
        sizes: dict[str, int] = {}
        for item in archive.infolist():
            if item.is_dir() or not item.filename.startswith(PREFIX):
                raise ValueError(f"Unexpected archive entry: {item.filename}")
            name = item.filename[len(PREFIX):]
            if name in sizes:
                raise ValueError(f"Duplicate entry: {name}")
            if forbidden(name):
                raise ValueError(f"Forbidden entry: {name}")
            sizes[name] = item.file_size
        missing = sorted(REQUIRED - sizes.keys())
        if missing:
            raise ValueError(f"Missing required entries: {missing}")
        validate_categories(sizes)
        if expected is not None and sizes != expected:
            raise ValueError("Archive entries or sizes differ from the source inventory")
        print(f"Checking CRC for {len(sizes)} entries...", flush=True)
        bad = archive.testzip()
        if bad:
            raise zipfile.BadZipFile(f"CRC mismatch: {bad}")
    print(f"Verified {path.name} ({path.stat().st_size / 2**30:.2f} GiB, "
          f"{len(sizes)} entries)", flush=True)


def build(files: dict[str, Path]) -> None:
    started = time.monotonic()
    expected = {name: file.stat().st_size for name, file in files.items()}
    done = 0
    total = sum(expected.values())
    with zipfile.ZipFile(OUTPUT.with_name(OUTPUT.name + ".part"), "w", allowZip64=True) as archive:
        for index, (name, file) in enumerate(files.items(), 1):
            entry = PREFIX + name
            if file.suffix.lower() in STORED:
                archive.write(file, entry, compress_type=zipfile.ZIP_STORED)
            else:
                archive.write(file, entry, compress_type=zipfile.ZIP_DEFLATED, compresslevel=6)
            done += expected[name]
            if index % 250 == 0 or index == len(files):
                print(f"[{index}/{len(files)}] {done / 2**30:.2f}/{total / 2**30:.2f} GiB "
                      f"in {time.monotonic() - started:.0f}s", flush=True)
    temporary = OUTPUT.with_name(OUTPUT.name + ".part")
    verify(temporary, expected)
    os.replace(temporary, OUTPUT)
    print(f"Written {OUTPUT}", flush=True)


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--check-only", action="store_true", help="Check the source inventory without writing a ZIP")
    parser.add_argument("--verify", type=Path, metavar="ZIP", help="Validate an existing archive and all CRCs")
    args = parser.parse_args()
    if args.verify:
        verify(args.verify)
        return
    files = collect()
    raw = sum(file.stat().st_size for file in files.values())
    print(f"files={len(files)} raw={raw / 2**30:.2f} GiB", flush=True)
    missing = sorted(name for name in REQUIRED if name not in files)
    if missing:
        raise ValueError(f"Missing required source entries: {missing}")
    if args.check_only:
        return
    partial = OUTPUT.with_name(OUTPUT.name + ".part")
    try:
        build(files)
    except BaseException:
        if partial.exists():
            partial.unlink()
        raise


if __name__ == "__main__":
    main()
