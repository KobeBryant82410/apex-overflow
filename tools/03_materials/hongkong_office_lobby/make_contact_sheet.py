"""Build labeled PIL contact sheets from rendered lobby inspection PNGs."""
import argparse
import glob
import math
import os
from PIL import Image, ImageDraw, ImageFont

ap = argparse.ArgumentParser()
ap.add_argument("--indir", required=True)
ap.add_argument("--pattern", default="*.png")
ap.add_argument("--outprefix", required=True)
ap.add_argument("--per", type=int, default=6)
ap.add_argument("--cols", type=int, default=2)
ap.add_argument("--tw", type=int, default=960)
ap.add_argument("--th", type=int, default=540)
args = ap.parse_args()

files = sorted(glob.glob(os.path.join(args.indir, args.pattern)))
try:
    font = ImageFont.truetype("C:/Windows/Fonts/arialbd.ttf", 24)
except Exception:
    font = ImageFont.load_default()

os.makedirs(os.path.dirname(os.path.abspath(args.outprefix)), exist_ok=True)
rows_per = max(1, args.per // args.cols)
for page in range(math.ceil(len(files) / args.per)):
    chunk = files[page * args.per:(page + 1) * args.per]
    sheet = Image.new("RGB", (args.cols * args.tw, rows_per * (args.th + 34)), (18, 20, 24))
    dr = ImageDraw.Draw(sheet)
    for i, f in enumerate(chunk):
        im = Image.open(f).convert("RGB").resize((args.tw, args.th), Image.LANCZOS)
        r, c = divmod(i, args.cols)
        x0, y0 = c * args.tw, r * (args.th + 34)
        sheet.paste(im, (x0, y0 + 34))
        label = os.path.basename(f).replace("hongkong_", "").replace(".png", "")
        dr.text((x0 + 10, y0 + 4), label, fill=(255, 232, 170), font=font)
    out = f"{args.outprefix}_{page}.jpg"
    sheet.save(out, quality=90)
    print("saved", out)
