#!/usr/bin/env python3
"""Build or verify the portable HORIZONS Windows ZIP64 delivery."""

from __future__ import annotations

import argparse
import json
import os
import shutil
import time
import zipfile
from collections.abc import Callable
from pathlib import Path, PurePosixPath
from tempfile import TemporaryDirectory


ROOT = Path(__file__).resolve().parents[2]
OUTPUT = ROOT / "release" / "Horizons-v1.0-win64.zip"
PREFIX = "Horizons/"
EXPORT = "release/godot/"
MODELS = EXPORT + "assets/models/"
GENEVA = MODELS + "geneva/"
HONG_KONG = MODELS + "hongkong/"
ROOT_FILES = (
    "启动游戏.bat", "创建桌面快捷方式.bat", "README.md", "PACKAGE-INFO.md", "THIRD_PARTY_NOTICES.md",
)
REQUIRED = {
    *ROOT_FILES,
    "tools/01_delivery/create_desktop_shortcut.ps1",
    "release/godot/Horizons.exe",
    "release/godot/Horizons.pck",
    "release/godot/data_ApexOverflowNative_windows_x86_64/ApexOverflowNative.dll",
    "release/godot/assets/audio/engines/apex-gt.gab.gz",
    "release/godot/assets/audio/music/simulacra_scott_buckley.mp3",
    "release/godot/assets/audio/music/zhuru_zhi_ge.mp3",
    "release/godot/assets/models/mclaren_p1.glb",
    "release/godot/assets/models/mclaren_720s.glb",
    "release/godot/assets/models/lamborghini_veneno.glb",
    "release/godot/assets/models/koenigsegg_agera.glb",
    "release/godot/assets/models/pagani_zonda_c12.glb",
    "release/godot/assets/models/mercedes_slr_mclaren.glb",
    "release/godot/assets/models/corvette_c8.glb",
    "release/godot/assets/models/aston_martin_vulcan.glb",
    "release/godot/assets/models/mazda_rx7.glb",
    "release/godot/assets/models/audi_r8.glb",
    "release/godot/assets/models/bmw_m3_e46.glb",
    "release/godot/assets/ui/gallery_thumbs/mclaren-720s.png",
    "release/godot/assets/ui/gallery_thumbs/bmw-m3-e46.png",
    "release/godot/assets/models/city_trees_scan/tree_small_02/tree_small_02_1k.gltf",
    "release/godot/assets/nature/plants/fir_sapling_medium/fir_sapling_medium_1k.gltf",
    "engine/scripts/AiTrackAdaptation.cs",
    "engine/scripts/FeatureAudit.cs",
    "engine/scripts/GalleryDesign.cs",
    "engine/scripts/GameMusic.cs",
    "engine/scripts/HudStandingsBridge.cs",
    "engine/scripts/HudStandingsWidget.cs",
    "engine/scripts/MidgroundLod.cs",
    "engine/scripts/RockMeshAudit.cs",
    "engine/scripts/SettingsWheelSelector.cs",
    "engine/scripts/CityTreeKit.cs",
    "engine/scripts/ExteriorWallMaterial.cs",
    "engine/scripts/PbrMaterialLibrary.cs",
    "engine/scripts/GenevaRoofMaterial.cs",
    EXPORT + "assets/materials/exterior_wall/exterior_wall_manifest.json",
    *(
        EXPORT + f"assets/materials/exterior_wall/{key}_{kind}.{ext}"
        for key in ("plaster", "stucco", "limestone", "rusticated", "brick",
                    "concrete", "board_concrete", "rubble",
                    "white_brick", "buff_brick", "pale_concrete", "cream_tile")
        for kind, ext in (("albedo", "jpg"), ("normal", "png"), ("orm", "jpg"))
    ),
    EXPORT + "assets/materials/roof/roof_manifest.json",
    *(
        EXPORT + f"assets/materials/roof/{key}_{kind}.{ext}"
        for key in ("terracotta_clay_roof", "dark_clay_roof_tiles", "alpine_slate_roof")
        for kind, ext in (("albedo", "jpg"), ("normal", "png"), ("orm", "jpg"))
    ),
    EXPORT + "assets/materials/pbr_library/catalog.json",
    "engine/project.godot",
    "docs/architecture/TECHNICAL_ARCHITECTURE.md",
    "engine/scripts/GameRootModes.cs",
    "engine/scripts/GenevaCircuit.cs",
    "engine/scripts/GenevaPavement.cs",
    "engine/scripts/GenevaRoadway.cs",
    "engine/scripts/GenevaStreet.cs",
    "engine/scripts/HongKongWorkshop.cs",
    "engine/scripts/HarbourFrontage.cs",
    "engine/scripts/HarbourSigns.cs",
    "engine/scripts/HarbourVerge.cs",
    "engine/scripts/HongKongRailings.cs",
    "engine/scripts/KowloonMesh.cs",
    "tools/02_maps/switzerland/build_geneva_routes.py",
    "tools/02_maps/hongkong/workshop/build_hongkong_workshop.py",
    "tools/02_maps/hongkong/workshop/hongkong_district.py",
    "tools/02_maps/hongkong/workshop/build_kowloon_mesh.py",
    "tools/02_maps/hongkong/workshop/build_kowloon_frontage.py",
    "tools/02_maps/hongkong/route/audit_kowloon_course.py",
    EXPORT + "THIRD_PARTY_NOTICES.md",
    EXPORT + "data_ApexOverflowNative_windows_x86_64/coreclr.dll",
    *(GENEVA + name for name in (
        "circuit.path", "district.bin", "grass.bin",
        "roadmarks.bin", "roadway.bin", "streetlights.bin", "surroundings.bin",
    )),
    *(city + f"routes/{n:02}.path" for city in (GENEVA, HONG_KONG) for n in range(1, 9)),
    *(HONG_KONG + "routes/" + name for name in (
        "victoria-harbour.path", "harbour.csv", "kowloon.bin", "kowloon.png",
        "harbour.bin", "frontage.csv", "pavement.bin", "trees.csv",
    )),
    HONG_KONG + "routes/tunnels.csv",
    HONG_KONG + "workshop/district.bin",
    HONG_KONG + "workshop/landmarks.csv",
}
SKIP_DIRS = {".preview-tmp", ".collab", ".godot", "native-engine", "__pycache__", "node_modules"}
STORED = {
    ".png", ".jpg", ".jpeg", ".webp", ".ico", ".zip", ".pck", ".gz", ".mp3", ".ogg", ".wav",
    ".glb", ".bin", ".ctex", ".res", ".ktx2", ".dds",
}


def excluded(relative: str) -> bool:
    path = PurePosixPath(relative.lower())
    if SKIP_DIRS.intersection(path.parts) or path.name in {"impostor.png", "impostor.json"}:
        return True
    if relative.lower().startswith(MODELS + "city_trees_scan/baked/"):
        return True
    if path.parent.as_posix() == EXPORT.rstrip("/") and path.suffix in {".exe", ".pck"}:
        return path.name not in {"horizons.exe", "horizons.pck"}
    return path.name.endswith((".import", ".lnk", ".native.tmp.zip", ".pyc", ".part", ".tmp"))


def hongkong_map_entry(name: str) -> bool:
    return name.startswith(HONG_KONG) and not name.startswith((HONG_KONG + "routes/", HONG_KONG + "workshop/"))


def collect() -> dict[str, Path]:
    files = {name: ROOT / name for name in ROOT_FILES}
    project = ROOT / "engine"
    for file in project.iterdir():
        if file.is_file():
            files[file.relative_to(ROOT).as_posix()] = file

    # Source assets are deliberately omitted. The export holds the complete runtime copy.
    for base in (ROOT / "docs", ROOT / "tools", project / "scripts", project / "scenes",
                 project / "tools", ROOT / EXPORT):
        if not base.is_dir():
            raise NotADirectoryError(base)
        for folder, dirs, names in os.walk(base, onerror=raise_walk_error):
            dirs[:] = sorted(name for name in dirs if name.lower() not in SKIP_DIRS)
            for name in sorted(names):
                file = Path(folder) / name
                files[file.relative_to(ROOT).as_posix()] = file

    # Keep the standalone player attribution identical to the root documentation.
    files[EXPORT + "THIRD_PARTY_NOTICES.md"] = ROOT / "THIRD_PARTY_NOTICES.md"
    return {name: file for name, file in files.items()
            if not excluded(name) and not hongkong_map_entry(name)}


def raise_walk_error(error: OSError) -> None:
    raise error


def check_landmarks(sizes: dict[str, int], read: Callable[[str], bytes]) -> None:
    base = HONG_KONG + "workshop/"
    workshop = read(base + "landmarks.csv").decode("utf-8-sig").splitlines()
    circuit = read(HONG_KONG + "routes/harbour.csv").decode("utf-8-sig").splitlines()
    for line in [*workshop, *[row.split(",", 1)[0] for row in circuit]]:
        landmark = line.split(",", 1)[0]
        folder = base + landmark + "/"
        model = folder + landmark + ".gltf"
        if not sizes.get(model):
            raise ValueError(f"Missing landmark: {model}")
        scene = json.loads(read(model))
        for item in scene["buffers"] + scene.get("images", []):
            uri = item.get("uri")
            if uri and not uri.startswith("data:") and not sizes.get(folder + uri):
                raise ValueError(f"Missing dependency: {folder}{uri}")
    print(f"hongkong/workshop landmarks={len(workshop)} circuit_models={len(circuit)}", flush=True)


def validate(sizes: dict[str, int], read: Callable[[str], bytes]) -> None:
    missing = sorted(name for name in REQUIRED if not sizes.get(name))
    forbidden = sorted(name for name in sizes if excluded(name))
    errors = []
    if missing:
        errors.append(f"Missing or empty entries: {missing}")
    if forbidden:
        errors.append(f"Excluded entries: {forbidden}")
    if len(sizes) != len({name.casefold() for name in sizes}):
        errors.append("Duplicate Windows filenames")

    # Geneva is texture-free: reject accidentally reintroduced photogrammetry
    # meshes, orthophotos, masks or image sidecars before writing an archive.
    scan_assets = sorted(name for name in sizes
                         if name.startswith(GENEVA)
                         and PurePosixPath(name.lower()).suffix in
                         {".glb", ".jpg", ".jpeg", ".png", ".webp", ".dds", ".ktx", ".ktx2", ".ctex"})
    if scan_assets:
        errors.append(f"Geneva texture assets forbidden: {scan_assets[:8]}")
    if errors:
        raise ValueError("\n".join(errors))
    check_landmarks(sizes, read)
    if any(hongkong_map_entry(name) for name in sizes):
        raise ValueError("Unexpected legacy Hong Kong map assets")


def verify(path: Path, expected: dict[str, int] | None = None) -> None:
    with zipfile.ZipFile(path, allowZip64=True) as archive:
        sizes = {}
        for item in archive.infolist():
            if not item.filename.startswith(PREFIX):
                raise ValueError(f"Unexpected archive root: {item.filename}")
            name = item.filename[len(PREFIX):]
            if name in sizes:
                raise ValueError(f"Duplicate entry: {name}")
            sizes[name] = item.file_size
        validate(sizes, lambda name: archive.read(PREFIX + name))
        if expected is not None and sizes != expected:
            raise ValueError("Archive files or sizes differ from the input inventory")
        print(f"Checking CRC for {len(sizes)} entries...", flush=True)
        bad = archive.testzip()
        if bad:
            raise zipfile.BadZipFile(f"CRC mismatch: {bad}")
    print(f"Verified {path.name} ({path.stat().st_size / 2**30:.2f} GiB)", flush=True)


def build(files: dict[str, Path], sizes: dict[str, int]) -> None:
    started = time.monotonic()
    done = 0
    # Staging on the destination volume keeps replacement atomic, including on retries.
    with TemporaryDirectory(dir=OUTPUT.parent) as staging:
        temporary = Path(staging) / OUTPUT.name
        with zipfile.ZipFile(temporary, "w", allowZip64=True) as archive:
            for index, (name, file) in enumerate(files.items(), 1):
                entry = PREFIX + name
                if file.suffix.lower() in STORED:
                    info = zipfile.ZipInfo.from_file(file, entry)
                    large = info.file_size >= zipfile.ZIP64_LIMIT
                    with file.open("rb") as src, archive.open(info, "w", force_zip64=large) as dst:
                        shutil.copyfileobj(src, dst, length=4 * 1024 * 1024)
                else:
                    archive.write(file, entry, compress_type=zipfile.ZIP_DEFLATED, compresslevel=1)
                done += sizes[name]
                if index % 250 == 0 or index == len(files):
                    print(f"[{index}/{len(files)}] {done / 2**30:.2f} GiB in "
                          f"{time.monotonic() - started:.0f}s", flush=True)
        verify(temporary, sizes)
        for attempt in range(20):
            try:
                os.replace(temporary, OUTPUT)
                break
            except PermissionError:
                if attempt == 19:
                    raise
                time.sleep(0.25)
    print("Written", OUTPUT, flush=True)


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument("--check-only", action="store_true", help="Check the export inventory without writing a ZIP")
    mode.add_argument("--verify", type=Path, metavar="ZIP", help="Validate an existing delivery and all CRCs")
    args = parser.parse_args()
    if args.verify:
        verify(args.verify)
        return
    files = collect()
    sizes = {name: file.stat().st_size for name, file in files.items()}
    print(f"files={len(sizes)} raw={sum(sizes.values()) / 2**30:.2f} GiB", flush=True)
    validate(sizes, lambda name: files[name].read_bytes())
    if not args.check_only:
        build(files, sizes)


if __name__ == "__main__":
    main()
