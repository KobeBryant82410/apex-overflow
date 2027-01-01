"""Quantify dominant sign colours from downloaded Hong Kong street reference photos.

Usage: python analyze_refs.py <refs_root1> <refs_root2> <out_json>
Only computes colour statistics for art-direction parameters; no reference pixels
are copied into game assets.
"""
import glob
import json
import os
import sys
from collections import Counter
from PIL import Image


def bucket_color(rgb):
    r, g, b = [v / 255.0 for v in rgb]
    mx, mn = max(r, g, b), min(r, g, b)
    sat = 0.0 if mx == 0 else (mx - mn) / mx
    if mx < 0.16:
        return "near_black"
    if sat < 0.16 and mx > 0.80:
        return "off_white"
    if sat < 0.18:
        return "grey"
    if r > 0.55 and g < 0.33 and b < 0.33:
        return "bright_red"
    if r > 0.65 and g > 0.48 and b < 0.30:
        return "yellow_gold"
    if g > 0.38 and r < 0.42 and b < 0.55:
        return "jade_green"
    if g > 0.45 and b > 0.45 and r < 0.30:
        return "teal_cyan"
    if b > 0.38 and r < 0.40:
        return "royal_navy"
    if r > 0.60 and b > 0.40 and g < 0.40:
        return "magenta_pink"
    if r > 0.65 and 0.25 < g < 0.55 and b < 0.25:
        return "warm_orange"
    return "other"


def main():
    counts = Counter()
    per_image = {}
    for root in sys.argv[1:-1]:
        for p in sorted(glob.glob(os.path.join(root, "*", "ref*"))):
            try:
                im = Image.open(p).convert("RGB").resize((160, 120))
            except Exception:
                continue
            c = Counter(bucket_color(px) for px in im.getdata())
            counts.update(c)
            name = os.path.basename(os.path.dirname(p))
            per_image[name] = c.most_common(3)
    total = sum(counts.values())
    summary = {k: round(v / total, 4) for k, v in counts.most_common()}
    out = {"pixel_fraction": summary, "per_image_top": per_image, "images": len(per_image)}
    with open(sys.argv[-1], "w", encoding="utf-8") as f:
        json.dump(out, f, ensure_ascii=False, indent=2)
    print(json.dumps({"images": len(per_image), "pixel_fraction": summary}, indent=2))


if __name__ == "__main__":
    main()
