#!/usr/bin/env python3
"""Fetch the curated ambientCG CC0 1K-JPG PBR sets and write a hashed source ledger.

Usage:
    python tools/03_materials/library/fetch_ambientcg_materials.py
    python tools/03_materials/library/fetch_ambientcg_materials.py --force
"""

from __future__ import annotations

import argparse
import hashlib
import io
import json
import shutil
import time
import urllib.request
import zipfile
from pathlib import Path

from PIL import Image

from ambientcg_catalog import ASSETS


ROOT = Path(__file__).resolve().parents[3]
DEST = ROOT / "art_sources/material_library"
CACHE = ROOT / "logs/material-library-cache"
MAPS = {
    "Color": ("albedo", "sRGB"),
    "NormalGL": ("normal", "Non-Color (OpenGL +Y)"),
    "Roughness": ("roughness", "Non-Color"),
    "AmbientOcclusion": ("ao", "Non-Color"),
    "Displacement": ("height", "Non-Color"),
    "Metalness": ("metallic", "Non-Color"),
}
USER_AGENT = "HorizonsMaterialLibraryBuilder/1.0 (CC0 asset fetch)"


def sha256_bytes(data: bytes) -> str:
    return hashlib.sha256(data).hexdigest()


def sha256_file(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as handle:
        for chunk in iter(lambda: handle.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()


def get_bytes(url: str, retries: int = 3) -> bytes:
    for attempt in range(retries):
        try:
            request = urllib.request.Request(url, headers={"User-Agent": USER_AGENT})
            with urllib.request.urlopen(request, timeout=90) as response:
                return response.read()
        except Exception:
            if attempt + 1 == retries:
                raise
            time.sleep(1.5 * (attempt + 1))
    raise RuntimeError("unreachable")


def api_metadata(asset_id: str) -> dict:
    url = f"https://ambientcg.com/api/v2/full_json?type=Material&id={asset_id}&limit=5&include=downloadData,tagData"
    data = json.loads(get_bytes(url).decode("utf-8"))
    for item in data.get("foundAssets", []):
        if item.get("assetId") == asset_id:
            return item
    raise RuntimeError(f"ambientCG API did not return exact asset {asset_id}")


def select_zip(metadata: dict) -> tuple[str, str]:
    downloads = (
        (metadata.get("downloadFolders") or {})
        .get("default", {})
        .get("downloadFiletypeCategories", {})
        .get("zip", {})
        .get("downloads", [])
    )
    for item in downloads:
        if item.get("attribute") == "1K-JPG":
            return item["downloadLink"], item["fileName"]
    fallback = f"{metadata['assetId']}_1K-JPG.zip"
    return f"https://ambientcg.com/get?file={fallback}", fallback


def extract_maps(zip_bytes: bytes, asset_id: str, key: str, target: Path) -> dict:
    if not zip_bytes.startswith(b"PK"):
        raise RuntimeError(f"{asset_id} download is not a ZIP archive")
    extracted = {}
    with zipfile.ZipFile(io.BytesIO(zip_bytes)) as archive:
        names = [name for name in archive.namelist() if not name.endswith("/")]
        chosen = {}
        for map_key, (short, colorspace) in MAPS.items():
            candidates = [
                name for name in names
                if name.lower().endswith(f".{map_key.lower()}.jpg")
                or name.lower().endswith(f"_{map_key.lower()}.jpg")
            ]
            if map_key == "NormalGL" and not candidates:
                candidates = [n for n in names if "normalgl" in n.lower() and n.lower().endswith(".jpg")]
            if candidates:
                chosen[map_key] = candidates[0]
        if "Color" not in chosen or "NormalGL" not in chosen or "Roughness" not in chosen:
            raise RuntimeError(f"{asset_id} lacks core PBR maps: {list(chosen)}")

        folder = target / "textures" / key
        folder.mkdir(parents=True, exist_ok=True)
        for stale in folder.glob("*.jpg"):
            stale.unlink()
        for map_key, (short, colorspace) in MAPS.items():
            if map_key not in chosen:
                continue
            payload = archive.read(chosen[map_key])
            out = folder / f"{key}_{short}.jpg"
            out.write_bytes(payload)
            with Image.open(out) as image:
                width, height = image.size
                mode = image.mode
            extracted[short] = {
                "file": out.relative_to(target).as_posix(),
                "archive_member": Path(chosen[map_key]).name,
                "bytes": len(payload),
                "sha256": sha256_bytes(payload),
                "width": width,
                "height": height,
                "mode": mode,
                "colorspace": colorspace,
            }
    return extracted


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--force", action="store_true", help="Re-download ZIP archives even if cached")
    args = parser.parse_args()
    CACHE.mkdir(parents=True, exist_ok=True)
    DEST.mkdir(parents=True, exist_ok=True)

    existing_path = DEST / "sources.json"
    existing = {}
    if existing_path.exists() and not args.force:
        old = json.loads(existing_path.read_text(encoding="utf-8"))
        existing = {item["key"]: item for item in old.get("materials", [])}

    records = []
    for index, entry in enumerate(ASSETS, 1):
        key, asset_id = entry["key"], entry["asset_id"]
        required = [DEST / "textures" / key / f"{key}_{name}.jpg" for name in ("albedo", "normal", "roughness")]
        if key in existing and all(path.is_file() for path in required):
            record = existing[key]
            record.pop("size", None)
            record.update({
                "title": entry["title"],
                "category": entry["category"],
                "use": entry["use"],
                "physical_tile_m": list(entry["size"]),
                "normal_strength": entry["normal"],
                "coat_weight": entry["coat"],
                "displacement_scale_m": entry["height_m"],
            })
            records.append(record)
            print(f"[CC0 {index:02d}/{len(ASSETS)}] reuse {key}", flush=True)
            continue

        metadata = api_metadata(asset_id)
        download_url, filename = select_zip(metadata)
        cache_file = CACHE / filename
        if args.force or not cache_file.is_file() or not cache_file.read_bytes()[:2] == b"PK":
            print(f"[CC0 {index:02d}/{len(ASSETS)}] downloading {filename}", flush=True)
            payload = get_bytes(download_url)
            temp = cache_file.with_suffix(".zip.part")
            temp.write_bytes(payload)
            temp.replace(cache_file)
            time.sleep(0.15)
        zip_bytes = cache_file.read_bytes()
        maps = extract_maps(zip_bytes, asset_id, key, DEST)
        record = {
            "key": key,
            "title": entry["title"],
            "category": entry["category"],
            "use": entry["use"],
            "asset_id": asset_id,
            "display_name": metadata.get("displayName", asset_id),
            "source_url": metadata.get("shortLink") or f"https://ambientcg.com/a/{asset_id}",
            "download_url": download_url,
            "provider": "ambientCG",
            "license": "CC0-1.0",
            "license_url": "https://ambientcg.com/license",
            "creation_method": metadata.get("creationMethod"),
            "creation_method_name": metadata.get("creationMethodName"),
            "api_dimension_x_cm": metadata.get("dimensionX", 0),
            "api_dimension_y_cm": metadata.get("dimensionY", 0),
            "physical_tile_m": list(entry["size"]),
            "normal_strength": entry["normal"],
            "coat_weight": entry["coat"],
            "displacement_scale_m": entry["height_m"],
            "archive_sha256": sha256_bytes(zip_bytes),
            "maps": maps,
        }
        records.append(record)
        print(f"[CC0 {index:02d}/{len(ASSETS)}] extracted {len(maps)} maps -> {key}", flush=True)

    ledger = {
        "schema": 1,
        "provider": "ambientCG",
        "license": "CC0-1.0",
        "license_url": "https://ambientcg.com/license",
        "note": "CC0 permits commercial and non-commercial use without attribution. URLs and hashes are retained for provenance.",
        "materials": records,
    }
    existing_path.write_text(json.dumps(ledger, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
    print(f"[CC0] wrote {existing_path} ({len(records)} materials)", flush=True)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
