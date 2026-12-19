"""程序化生成 APEX OVERFLOW 桌面图标（.ico + .png），纯 PIL，无外部资源。"""
from PIL import Image, ImageDraw, ImageFilter
import os

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
OUT = os.path.join(ROOT, "assets")
os.makedirs(OUT, exist_ok=True)

S = 512  # 超采样，最后缩小抗锯齿
img = Image.new("RGBA", (S, S), (0, 0, 0, 0))
d = ImageDraw.Draw(img)

# 圆角背景渐变
bg = Image.new("RGBA", (S, S), (0, 0, 0, 0))
bd = ImageDraw.Draw(bg)
for y in range(S):
    t = y / S
    r = int(27 * (1 - t) + 8 * t)
    g = int(58 * (1 - t) + 15 * t)
    b = int(92 * (1 - t) + 28 * t)
    bd.line([(0, y), (S, y)], fill=(r, g, b, 255))
mask = Image.new("L", (S, S), 0)
ImageDraw.Draw(mask).rounded_rectangle((0, 0, S - 1, S - 1), radius=104, fill=255)
img.paste(bg, (0, 0), mask)

# 天空/太阳
d.ellipse((350, 90, 450, 190), fill=(255, 215, 106, 235))
d.ellipse((326, 66, 474, 214), fill=(255, 215, 106, 40))
# 远山
d.polygon([(0, 330), (110, 250), (200, 320), (300, 210), (420, 310), (512, 260), (512, 512), (0, 512)], fill=(60, 90, 120, 150))
d.polygon([(280, 210), (300, 210), (312, 232), (268, 232)], fill=(230, 240, 248, 220))
# 地面
d.polygon([(0, 400), (130, 360), (270, 400), (400, 370), (512, 395), (512, 512), (0, 512)], fill=(138, 107, 78, 255))
# 赛道白线
d.line([(200, 470), (312, 470)], fill=(245, 233, 200, 230), width=10)

# 赛车车身（红色楔形）
car = [(84, 350), (116, 308), (192, 292), (240, 252), (332, 252), (380, 292), (432, 308), (448, 348), (432, 380), (76, 380)]
d.polygon(car, fill=(224, 52, 60, 255))
d.polygon(car, outline=(92, 13, 22, 255), width=6)
# 车窗
d.polygon([(224, 260), (330, 260), (364, 296), (208, 296)], fill=(26, 44, 62, 255))
d.polygon([(234, 266), (324, 266), (350, 292), (216, 292)], fill=(91, 143, 184, 170))
# 灯
d.rounded_rectangle((96, 320, 136, 334), radius=5, fill=(255, 233, 168, 255))
d.rounded_rectangle((408, 320, 432, 334), radius=5, fill=(255, 85, 64, 255))
# 车轮
for cx in (164, 360):
    d.ellipse((cx - 48, 340, cx + 48, 436), fill=(20, 24, 29, 255))
    d.ellipse((cx - 28, 360, cx + 28, 416), fill=(184, 194, 204, 255))
    d.ellipse((cx - 10, 378, cx + 10, 398), fill=(92, 107, 122, 255))

# 缩小到 256 抗锯齿
icon = img.resize((256, 256), Image.LANCZOS)

png_path = os.path.join(OUT, "icon.png")
ico_path = os.path.join(OUT, "apex-overflow.ico")
icon.save(png_path)
icon.save(ico_path, format="ICO", sizes=[(256, 256), (128, 128), (64, 64), (48, 48), (32, 32), (16, 16)])
print("wrote", png_path, ico_path)
