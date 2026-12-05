"""Generates the GlobeHawk icon: src/GlobeHawk.Desktop/Assets/globehawk.ico + .png and assets/globehawk-256.png.
Run: python tools/make_icon.py   (needs Pillow)

A teal-to-deep-ocean tile holding a lit globe (blue oceans, green land, latitude and longitude lines and a soft
atmosphere glow), with a red map pin standing on it: Earth and Maps in one picture.
"""
from PIL import Image, ImageDraw, ImageFilter
import math
import os

S = 1024
here = os.path.dirname(os.path.abspath(__file__))
root = os.path.dirname(here)


def lerp(a, b, t):
    t = max(0.0, min(1.0, t))
    return tuple(int(a[i] + (b[i] - a[i]) * t) for i in range(len(a)))


def grad(box, c0, c1, vertical=0.7):
    x0, y0, x1, y1 = box
    g = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    px = g.load()
    for y in range(max(0, int(y0)), min(S, int(y1))):
        for x in range(max(0, int(x0)), min(S, int(x1))):
            t = (x - x0) / (x1 - x0) * (1 - vertical) + (y - y0) / (y1 - y0) * vertical
            px[x, y] = lerp(c0, c1, t)
    return g


def mask_of(draw_fn):
    m = Image.new("L", (S, S), 0)
    draw_fn(ImageDraw.Draw(m))
    return m


def shadow(m, color, blur, offset):
    sh = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    sh.paste(color, (0, 0), m)
    img.alpha_composite(sh.filter(ImageFilter.GaussianBlur(blur)), offset)


img = Image.new("RGBA", (S, S), (0, 0, 0, 0))

# Tile
tile = [96, 96, 928, 928]
tile_mask = mask_of(lambda d: d.rounded_rectangle(tile, radius=196, fill=255))
shadow(mask_of(lambda d: d.rounded_rectangle([110, 130, 914, 934], radius=190, fill=255)), (4, 30, 50, 140), 34, (0, 0))
img.paste(grad(tile, (38, 196, 200, 255), (10, 46, 92, 255)), (0, 0), tile_mask)
hl = Image.new("RGBA", (S, S), (0, 0, 0, 0))
ImageDraw.Draw(hl).ellipse([60, -260, 964, 360], fill=(255, 255, 255, 46))
hl = hl.filter(ImageFilter.GaussianBlur(40))
img.paste(hl, (0, 0), Image.composite(hl.split()[3], Image.new("L", (S, S), 0), tile_mask))

# Globe (rendered per pixel: orthographic sphere with simple continents, lighting and a graticule)
cx, cy, R = 512, 560, 300
glow = mask_of(lambda d: d.ellipse([cx - R - 26, cy - R - 26, cx + R + 26, cy + R + 26], fill=255))
shadow(glow, (150, 235, 255, 150), 26, (0, 0))
shadow(mask_of(lambda d: d.ellipse([cx - R, cy - R + 24, cx + R, cy + R + 24], fill=255)), (0, 20, 40, 150), 26, (0, 0))

# Rough continents as (lon, lat, radius°) blobs; the globe is turned to show the Atlantic.
blobs = [
    (-100, 45, 22), (-85, 30, 14), (-110, 60, 18), (-75, 55, 14), (-95, 18, 8),  # North America
    (-60, -10, 17), (-55, -25, 13), (-68, -40, 8), (-72, 5, 9),  # South America
    (-42, 72, 12),  # Greenland
    (20, 5, 18), (15, 20, 18), (30, -20, 13), (35, 8, 12),  # Africa
    (10, 50, 10), (25, 55, 11), (40, 52, 12), (0, 42, 6), (-3, 54, 3),  # Europe
    (60, 55, 18), (80, 40, 16), (45, 25, 9),  # Asia (edge)
]
rot_lon, rot_lat = -30, 18
cl, sl = math.cos(math.radians(rot_lat)), math.sin(math.radians(rot_lat))
sphere = Image.new("RGBA", (S, S), (0, 0, 0, 0))
px = sphere.load()
light = (-0.55, -0.6, 0.58)
ln = math.sqrt(sum(c * c for c in light))
light = tuple(c / ln for c in light)
for y in range(cy - R, cy + R + 1):
    for x in range(cx - R, cx + R + 1):
        dx, dy = (x - cx) / R, (y - cy) / R
        rr = dx * dx + dy * dy
        if rr > 1:
            continue
        dz = math.sqrt(1 - rr)
        # inverse orthographic: screen (dx, -dy, dz) -> lat/lon with the view centered on (rot_lon, rot_lat)
        Y = -dy
        lat = math.asin(max(-1, min(1, Y * cl + dz * sl)))
        lon = math.radians(rot_lon) + math.atan2(dx, dz * cl - Y * sl)
        la, lo = math.degrees(lat), (math.degrees(lon) + 540) % 360 - 180
        land = 0.0
        for bl, bt, br in blobs:
            d = math.degrees(math.acos(max(-1, min(1,
                math.sin(lat) * math.sin(math.radians(bt)) + math.cos(lat) * math.cos(math.radians(bt)) * math.cos(lon - math.radians(bl))))))
            land = max(land, 1 - d / br)
        if la < -68:
            col = (236, 246, 250)
        elif land > 0:
            col = lerp((96, 178, 92), (58, 132, 74), min(1, land * 1.6)) if la < 60 else (214, 232, 224)
        else:
            col = lerp((40, 140, 214), (18, 82, 170), 1 - dz)
        # graticule every 30°
        gl = min(abs(la / 30 - round(la / 30)), abs(lo / 30 - round(lo / 30)))
        if gl < 0.035:
            col = lerp(col, (255, 255, 255), 0.35)
        shade = max(0.0, dx * light[0] + dy * light[1] + dz * light[2])
        k = 0.42 + 0.68 * shade
        col = tuple(min(255, int(c * k)) for c in col)
        rim = max(0.0, 1 - dz) ** 3
        col = lerp(col, (170, 230, 255), rim * 0.65)
        px[x, y] = col + (255,)
img.alpha_composite(sphere)
spec = Image.new("RGBA", (S, S), (0, 0, 0, 0))
ImageDraw.Draw(spec).ellipse([cx - 190, cy - 230, cx - 40, cy - 120], fill=(255, 255, 255, 70))
img.alpha_composite(spec.filter(ImageFilter.GaussianBlur(30)))

# Map pin standing on the globe
px0, tip = 610, 520  # pin tip lands on the globe
head_r = 118
hx, hy = px0, tip - 230
pin_mask = mask_of(lambda d: (
    d.ellipse([hx - head_r, hy - head_r, hx + head_r, hy + head_r], fill=255),
    d.polygon([(hx - head_r * 0.86, hy + head_r * 0.5), (hx + head_r * 0.86, hy + head_r * 0.5), (px0, tip)], fill=255)))
shadow(pin_mask, (60, 0, 10, 150), 18, (10, 18))
img.paste(grad([hx - head_r, hy - head_r, hx + head_r, tip], (255, 112, 98, 255), (206, 30, 52, 255), vertical=0.8), (0, 0), pin_mask)
dot = mask_of(lambda d: d.ellipse([hx - 44, hy - 44, hx + 44, hy + 44], fill=255))
img.paste(Image.new("RGBA", (S, S), (255, 255, 255, 255)), (0, 0), dot)
gl = Image.new("RGBA", (S, S), (0, 0, 0, 0))
ImageDraw.Draw(gl).ellipse([hx - 80, hy - 100, hx - 10, hy - 50], fill=(255, 255, 255, 90))
img.alpha_composite(gl.filter(ImageFilter.GaussianBlur(14)))

final = img.resize((256, 256), Image.LANCZOS)
for path in ["src/GlobeHawk.Desktop/Assets/globehawk.png", "assets/globehawk-256.png"]:
    full = os.path.join(root, path)
    os.makedirs(os.path.dirname(full), exist_ok=True)
    final.save(full)
img.save(os.path.join(root, "src/GlobeHawk.Desktop/Assets/globehawk.ico"),
         sizes=[(16, 16), (20, 20), (24, 24), (32, 32), (40, 40), (48, 48), (64, 64), (128, 128), (256, 256)])
print("ok")
