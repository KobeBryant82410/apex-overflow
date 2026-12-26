#!/usr/bin/env python3
"""Build the self-contained APEX OVERFLOW Windows delivery archive."""

from __future__ import annotations

import os
import sys
import time
import zipfile
from pathlib import Path


ROOT = Path(__file__).resolve().parents[1]
OUT_TMP = ROOT / "release" / "APEX-OVERFLOW-v1.0-win64.native.tmp.zip"
OUT_FINAL = ROOT / "release" / "APEX-OVERFLOW-v1.0-win64.zip"
PREFIX = "APEX-OVERFLOW/"
entries: list[tuple[Path, str]] = []


def add_file(path: Path, rel: str) -> None:
    if not path.is_file():
        raise FileNotFoundError(path)
    entries.append((path, PREFIX + rel.replace("\\", "/")))


def add_tree(base: Path, rel_base: str, skip_names: set[str] | None = None) -> None:
    if not base.is_dir():
        raise NotADirectoryError(base)
    skipped = {name.lower() for name in (skip_names or set())}
    for dirpath, dirnames, filenames in os.walk(base):
        dirnames[:] = sorted(d for d in dirnames if d.lower() not in skipped)
        for filename in sorted(filenames):
            if filename.lower() in skipped:
                continue
            absolute = Path(dirpath) / filename
            rel = absolute.relative_to(base)
            add_file(absolute, os.path.join(rel_base, str(rel)))


# Root entry points, desktop shortcut and current documentation.
for name in (
    "启动游戏.bat",
    "创建桌面快捷方式.bat",
    "APEX OVERFLOW.lnk",
    "README.md",
    "PACKAGE-INFO.md",
    "THIRD_PARTY_NOTICES.md",
):
    add_file(ROOT / name, name)

# Core technical documentation.
add_tree(ROOT / "docs", "docs")

# Packaging and maintenance tools.
add_tree(ROOT / "tools", "tools", skip_names={"__pycache__"})

# Godot source project. Runtime assets are included once through release/godot/assets below.
project = ROOT / "engine" / "ApexOverflow"
for path in sorted(project.iterdir()):
    if path.is_file():
        add_file(path, os.path.join("engine", "ApexOverflow", path.name))
for subdir in ("scripts", "scenes", "tools"):
    add_tree(
        project / subdir,
        os.path.join("engine", "ApexOverflow", subdir),
        skip_names={"__pycache__", ".godot"},
    )

# Ready-to-run Windows export: exe, pck, .NET runtime and the 1.1 GB runtime asset tree.
add_tree(ROOT / "release" / "godot", os.path.join("release", "godot"))

if not entries:
    raise RuntimeError("No files collected")

store_ext = {
    ".png",
    ".jpg",
    ".jpeg",
    ".ico",
    ".zip",
    ".pck",
    ".gz",
    ".mp3",
    ".ogg",
    ".wav",
    ".glb",
    ".gltf",
    ".bin",
    ".ctex",
    ".res",
}
total = sum(path.stat().st_size for path, _ in entries)
print(f"files={len(entries)} raw={total / 1048576:.1f} MiB", flush=True)
started = time.time()
done = 0
OUT_TMP.parent.mkdir(parents=True, exist_ok=True)

with zipfile.ZipFile(OUT_TMP, "w", allowZip64=True) as archive:
    for index, (path, arcname) in enumerate(entries, 1):
        extension = path.suffix.lower()
        if extension in store_ext:
            archive.write(path, arcname, compress_type=zipfile.ZIP_STORED)
        else:
            archive.write(path, arcname, compress_type=zipfile.ZIP_DEFLATED, compresslevel=1)
        done += path.stat().st_size
        if index % 100 == 0 or index == len(entries):
            print(
                f"[{index}/{len(entries)}] {done / 1048576:.0f} MiB in {time.time() - started:.0f}s",
                flush=True,
            )

zip_mib = OUT_TMP.stat().st_size / 1048576
print(f"zip_mib={zip_mib:.1f}", flush=True)

with zipfile.ZipFile(OUT_TMP) as archive:
    bad = archive.testzip()
    names = set(archive.namelist())
    required = {
        PREFIX + "启动游戏.bat",
        PREFIX + "创建桌面快捷方式.bat",
        PREFIX + "APEX OVERFLOW.lnk",
        PREFIX + "tools/create_desktop_shortcut.ps1",
        PREFIX + "release/godot/ApexOverflow.exe",
        PREFIX + "release/godot/ApexOverflow.pck",
        PREFIX + "release/godot/data_ApexOverflowNative_windows_x86_64/ApexOverflowNative.dll",
        PREFIX + "release/godot/assets/audio/engines/apex-gt.gab.gz",
        PREFIX + "release/godot/assets/audio/music/simulacra_scott_buckley.mp3",
        PREFIX + "release/godot/assets/audio/music/zhuru_zhi_ge.mp3",
        PREFIX + "release/godot/assets/models/mclaren_p1.glb",
        PREFIX + "release/godot/assets/models/mclaren_720s.glb",
        PREFIX + "release/godot/assets/models/lamborghini_veneno.glb",
        PREFIX + "release/godot/assets/models/koenigsegg_agera.glb",
        PREFIX + "release/godot/assets/models/pagani_zonda_c12.glb",
        PREFIX + "release/godot/assets/models/mercedes_slr_mclaren.glb",
        PREFIX + "release/godot/assets/models/corvette_c8.glb",
        PREFIX + "release/godot/assets/models/aston_martin_vulcan.glb",
        PREFIX + "release/godot/assets/models/mazda_rx7.glb",
        PREFIX + "release/godot/assets/models/audi_r8.glb",
        PREFIX + "release/godot/assets/models/bmw_m3_e46.glb",
        PREFIX + "release/godot/assets/ui/gallery_thumbs/mclaren-720s.png",
        PREFIX + "release/godot/assets/ui/gallery_thumbs/bmw-m3-e46.png",
        PREFIX + "release/godot/assets/models/city_trees_scan/tree_small_02/tree_small_02_1k.gltf",
        PREFIX + "release/godot/assets/nature/plants/fir_sapling_medium/fir_sapling_medium_1k.gltf",
        PREFIX + "engine/ApexOverflow/scripts/AiTrackAdaptation.cs",
        PREFIX + "engine/ApexOverflow/scripts/FeatureAudit.cs",
        PREFIX + "engine/ApexOverflow/scripts/GalleryDesign.cs",
        PREFIX + "engine/ApexOverflow/scripts/GameMusic.cs",
        PREFIX + "engine/ApexOverflow/scripts/HudStandingsBridge.cs",
        PREFIX + "engine/ApexOverflow/scripts/HudStandingsWidget.cs",
        PREFIX + "engine/ApexOverflow/scripts/MidgroundLod.cs",
        PREFIX + "engine/ApexOverflow/scripts/RockMeshAudit.cs",
        PREFIX + "engine/ApexOverflow/scripts/SettingsWheelSelector.cs",
        PREFIX + "engine/ApexOverflow/scripts/CityTreeKit.cs",
        PREFIX + "engine/ApexOverflow/project.godot",
        PREFIX + "docs/TECHNICAL_ARCHITECTURE.md",
    }
    missing = sorted(required - names)
    forbidden = sorted(
        name
        for name in names
        if any(
            token in name.lower()
            for token in (
                "/.preview-tmp/",
                "/.collab/",
                "/.godot/",
                "/native-engine/",
                "/__pycache__/",
                ".native.tmp.zip",
                "/node_modules/",
                "/assets/models/city_trees_scan/baked/",
                "/impostor.png",
                "/impostor.json",
            )
        )
    )
    print("testzip:", bad, "entries:", len(names), flush=True)
    print("missing:", missing, flush=True)
    print("forbidden:", forbidden, flush=True)
    if bad is not None or missing or forbidden:
        for attempt in range(20):
            try:
                OUT_TMP.unlink()
                break
            except PermissionError:
                if attempt == 19:
                    raise
                time.sleep(0.25)
        sys.exit(1)

for attempt in range(20):
    try:
        os.replace(OUT_TMP, OUT_FINAL)
        break
    except PermissionError:
        if attempt == 19:
            raise
        time.sleep(0.25)
print("written", OUT_FINAL, flush=True)
