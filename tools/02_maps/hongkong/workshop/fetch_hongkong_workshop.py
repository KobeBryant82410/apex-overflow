"""Publish selected cached Open3Dhk buildings with resized original textures.

The full sheet cache (``logs/hk-frontage``) contains geometry for many more
buildings than are practical to publish verbatim. This helper takes selected
model ids, normalises their world transform into scene coordinates, and fetches
only the JPEG members they reference from the official map zip with bounded
HTTP range requests. Output textures are capped at 1024 px to keep VRAM and
package size under control while preserving the surveyed facade artwork.
"""
from __future__ import annotations

import argparse
import concurrent.futures
import json
import struct
import sys
import tempfile
import urllib.request
import zlib
from pathlib import Path

from PIL import Image

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import _bootstrap  # noqa: F401
from hongkong_tiles import RemoteSheet


ROOT = Path(__file__).resolve().parents[4]
RUNTIME = ROOT / "engine/assets/models/hongkong"
CACHE = ROOT / "logs/hk-frontage"
OUTPUT = RUNTIME / "workshop"
TEXTURE_EDGE = 1024


def atomic_write(path: Path, data: bytes) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.NamedTemporaryFile(dir=path.parent, delete=False) as stream:
        temp = Path(stream.name)
        stream.write(data)
    try:
        temp.replace(path)
    finally:
        temp.unlink(missing_ok=True)


def locate(model_id: str) -> tuple[Path, Path, str]:
    for gltf in sorted(CACHE.glob(f"*/geo/{model_id}.gltf")):
        binary = gltf.with_suffix(".bin")
        if binary.exists():
            return gltf, binary, gltf.parents[1].name
    raise FileNotFoundError(f"No cached geometry for {model_id}")


def normalized_document(source: Path) -> dict:
    doc = json.loads(source.read_text())
    matrix = doc["nodes"][0]["matrix"]
    matrix[12] -= 835000
    matrix[14] += 819000
    for image in doc.get("images", []):
        image["mimeType"] = "image/jpeg"
    return doc


def fetch_member(source: RemoteSheet, name: str, destination: Path) -> None:
    import zipfile

    with zipfile.ZipFile(source) as archive:
        member = archive.getinfo(name)
    if member.compress_type not in (0, 8):
        raise ValueError(f"Unsupported zip compression for {name}: {member.compress_type}")
    # The local header can carry a different extra field than the central
    # directory. Include a small tail allowance and parse the local extra size.
    start = member.header_offset
    end = start + 30 + len(member.filename.encode("cp437")) + len(member.extra) + member.compress_size + 256
    blob = source._range(start, min(end, source.size))
    if len(blob) < 30:
        raise ValueError(f"Short local header for {name}")
    signature, _, _, _, _, _, _, _, _, name_len, extra_len = struct.unpack_from("<IHHHHHIIIHH", blob, 0)
    if signature != 0x04034B50:
        raise ValueError(f"Bad local header for {name}: {signature:#x}")
    data_start = 30 + name_len + extra_len
    compressed = blob[data_start:data_start + member.compress_size]
    raw = zlib.decompress(compressed, -15) if member.compress_type == 8 else compressed
    if len(raw) != member.file_size or (zlib.crc32(raw) & 0xFFFFFFFF) != member.CRC:
        raise ValueError(f"CRC mismatch for {name}")
    from io import BytesIO

    with Image.open(BytesIO(raw)) as image:
        image.load()
        if max(image.size) > TEXTURE_EDGE:
            ratio = TEXTURE_EDGE / max(image.size)
            size = (max(1, round(image.width * ratio)), max(1, round(image.height * ratio)))
            image = image.resize(size, Image.Resampling.LANCZOS)
        output = BytesIO()
        image.convert("RGB").save(output, "JPEG", quality=88, optimize=True)
    atomic_write(destination, output.getvalue())


def publish(model_id: str, workers: int) -> None:
    source_gltf, source_bin, sheet = locate(model_id)
    target = OUTPUT / model_id
    target.mkdir(parents=True, exist_ok=True)
    target_gltf = target / f"{model_id}.gltf"
    target_bin = target / f"{model_id}.bin"
    # Prefer an existing normalised source of truth so reruns keep identical
    # transforms; otherwise derive it from the cached official glTF.
    if not target_gltf.exists() or not target_bin.exists():
        document = normalized_document(source_gltf)
        atomic_write(target_bin, source_bin.read_bytes())
        atomic_write(target_gltf, json.dumps(document, separators=(",", ":")).encode())
    else:
        document = json.loads(target_gltf.read_text())
    uris = [item["uri"] for item in document.get("images", [])]
    missing = [uri for uri in uris if not (target / uri).exists()]
    if not missing:
        print(f"READY {model_id} images={len(uris)} (cached)", flush=True)
        return
    remote = RemoteSheet(sheet, CACHE)
    failures: list[tuple[str, str]] = []

    def one(uri: str) -> None:
        fetch_member(remote, f"BUILDING/{model_id}/{uri}", target / uri)

    with concurrent.futures.ThreadPoolExecutor(max_workers=workers) as pool:
        jobs = {pool.submit(one, uri): uri for uri in missing}
        for future in concurrent.futures.as_completed(jobs):
            uri = jobs[future]
            try:
                future.result()
            except Exception as error:  # keep other images running, report all
                failures.append((uri, repr(error)))
    still_missing = [uri for uri in uris if not (target / uri).exists()]
    if failures or still_missing:
        raise RuntimeError(f"{model_id} incomplete: failures={failures} missing={still_missing}")
    print(f"READY {model_id} images={len(uris)} fetched={len(missing)} sheet={sheet}", flush=True)


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("models", nargs="+")
    parser.add_argument("--workers", type=int, default=12)
    args = parser.parse_args()
    failures = 0
    for model_id in args.models:
        try:
            publish(model_id, args.workers)
        except Exception as error:
            failures += 1
            print(f"FAILED {model_id}: {error}", flush=True)
    if failures:
        raise SystemExit(1)


if __name__ == "__main__":
    main()
