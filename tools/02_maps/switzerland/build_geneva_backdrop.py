"""Install the two swissALTIRegio grids from the pinned slop-geneva checkout.

Run after the city bake with python tools/02_maps/switzerland/build_geneva_backdrop.py ../slop-geneva.
The upstream tools/build-geneva-surroundings.mjs pre-samples the 10 m survey
into 50 m and 275 m grids. Preserve the LV95 origins, scales and vertex order.
"""

import argparse
from pathlib import Path
import struct


def main():
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("source", type=Path, help="slop-geneva checkout")
    default = Path(__file__).resolve().parents[3] / "engine/assets/models/geneva"
    parser.add_argument("--output", type=Path, default=default)
    args = parser.parse_args()
    data = (args.source / "data/geneva-surroundings.bin").read_bytes()
    offset = 0
    for size, spacing in ((485, 50), (661, 275)):
        tag, cols, rows, step, x, z, scale = struct.unpack_from("<4sHHffff", data, offset)
        if (tag, cols, rows, step) != (b"ZTR1", size, size, spacing):
            raise ValueError("Unexpected swissALTIRegio grid format")
        half = (size - 1) * spacing / 2
        if (x + half, z + half) != (300, -900) or abs(scale - 0.2) > 1e-6:
            raise ValueError("Terrain coordinates do not match the Geneva circuit")
        offset += 24 + 2 * cols * rows
    if offset != len(data):
        raise ValueError("Incomplete or unexpected terrain payload")
    args.output.mkdir(exist_ok=True, parents=True)
    target = args.output / "surroundings.bin"
    target.write_bytes(data)
    print(f"{target} ({len(data):,} bytes)")


if __name__ == "__main__":
    main()
