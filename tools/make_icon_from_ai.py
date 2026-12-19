"""把 AI 生成的图标图（白底方图）转成带透明边的多尺寸 ICO + PNG。

做法：从四条边泛洪填充「接近白色」的像素为透明；再做一圈羽化，避免锯齿边。
"""
import os
from collections import deque
from PIL import Image, ImageFilter

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SRC = os.path.join(ROOT, "assets", "apex-icon.jpg")
OUT_ICO = os.path.join(ROOT, "assets", "apex-overflow.ico")
OUT_PNG = os.path.join(ROOT, "assets", "icon.png")

img = Image.open(SRC).convert("RGBA")
w, h = img.size
px = img.load()

# 1) 从四条边泛洪，把近白像素标为透明候选
def is_white(p):
    r, g, b, _ = p
    return r > 235 and g > 235 and b > 235

visited = [[False] * w for _ in range(h)]
q = deque()
for x in range(w):
    for y in (0, h - 1):
        if is_white(px[x, y]) and not visited[y][x]:
            visited[y][x] = True; q.append((x, y))
for y in range(h):
    for x in (0, w - 1):
        if is_white(px[x, y]) and not visited[y][x]:
            visited[y][x] = True; q.append((x, y))

while q:
    x, y = q.popleft()
    for dx, dy in ((1,0),(-1,0),(0,1),(0,-1)):
        nx, ny = x + dx, y + dy
        if 0 <= nx < w and 0 <= ny < h and not visited[ny][nx] and is_white(px[nx, ny]):
            visited[ny][nx] = True
            q.append((nx, ny))

# 2) 应用透明 + 边缘羽化（与白区相邻的 1~2 像素做 alpha 过渡）
alpha = Image.new("L", (w, h), 255)
ap = alpha.load()
for y in range(h):
    for x in range(w):
        if visited[y][x]:
            ap[x, y] = 0
        else:
            # 邻域里有透明像素 → 做羽化（降低 alpha）
            near = False
            for dx in (-2,-1,0,1,2):
                for dy in (-2,-1,0,1,2):
                    nx, ny = x + dx, y + dy
                    if 0 <= nx < w and 0 <= ny < h and visited[ny][nx]:
                        near = True; break
                if near: break
            if near:
                # 越靠近白区越透明；用亮度估计
                r, g, b, _ = px[x, y]
                lum = (r + g + b) / 3
                ap[x, y] = 255 if lum < 200 else int(255 * (235 - lum) / 35)
img.putalpha(alpha)

# 3) 稍微模糊 alpha 边缘，抗锯齿
img.putalpha(img.getchannel("A").filter(ImageFilter.GaussianBlur(0.6)))

# 4) 缩到 256 并保存
img256 = img.resize((256, 256), Image.LANCZOS)
img256.save(OUT_PNG)
img256.save(OUT_ICO, format="ICO", sizes=[(256,256),(128,128),(64,64),(48,48),(32,32),(16,16)])
print("wrote", OUT_ICO, OUT_PNG)
