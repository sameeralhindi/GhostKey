# Draws logo-full.png and ghostkey.ico: the lantern ghost under the moon, with a glowing keyhole.
from PIL import Image, ImageDraw, ImageFilter, ImageChops
S = 2048; U = S // 512  # drawn on a 512-unit grid, 4x supersampled
INK, GHOST, GOLD, HOLE, EYE = "#1C3A3E", "#F6F1E0", "#F2B24A", "#5A3608", "#A8650C"
# Same outline as the Ghost geometry in GhostKey.xaml: start point, then cubic curves.
GHOST_PATH = (118, 208), (118, 112, 176, 58, 258, 58), (342, 58, 398, 114, 398, 206), (398, 268, 404, 330, 420, 392), (426, 418, 414, 436, 396, 424), (378, 412, 366, 400, 350, 404), \
    (326, 410, 318, 452, 294, 454), (268, 456, 262, 410, 238, 408), (212, 406, 202, 444, 176, 450), (150, 456, 140, 428, 118, 432), (96, 436, 84, 458, 58, 452), (44, 448, 46, 434, 58, 424), (104, 384, 118, 300, 118, 208)

def outline(path):
    at = path[0]; pts = [at]
    for x1, y1, x2, y2, x3, y3 in path[1:]:
        for i in range(1, 25):
            t = i / 24; f = lambda a, b, c, d: a * (1 - t) ** 3 + 3 * b * t * (1 - t) ** 2 + 3 * c * t * t * (1 - t) + d * t ** 3
            pts.append((f(at[0], x1, x2, x3), f(at[1], y1, y2, y3)))
        at = (x3, y3)
    return [v for p in pts for v in p]

def shape(soften, *parts):
    """Mask of the parts; blur + threshold rounds every corner."""
    m = Image.new("L", (S, S)); d = ImageDraw.Draw(m)
    for kind, pts, *extra in parts: getattr(d, kind)([p * U for p in pts], *extra, fill=255)
    return m.filter(ImageFilter.GaussianBlur(soften * U)).point(lambda v: max(0, min(255, (v - 120) * 17)))

def soft(mask, r, k): return mask.resize((512, 512)).filter(ImageFilter.GaussianBlur(r)).resize((S, S), Image.BICUBIC).point(lambda v: int(v * k))

def full():
    img = Image.composite(Image.new("RGB", (S, S), "#0E1B20"), Image.new("RGB", (S, S), "#35575A"), Image.linear_gradient("L").resize((S, S)).transpose(Image.FLIP_TOP_BOTTOM))
    moon = shape(1, ("ellipse", (236, 34, 476, 274)))
    img.paste("#A9C2AE", (0, 0), soft(moon, 40, .45)); img.paste("#E6DCB4", (0, 0), moon.point(lambda v: int(v * .92)))
    hills = shape(8, ("ellipse", (-160, 350, 330, 760)), ("ellipse", (200, 372, 700, 800))); img.paste("#0C181B", (0, 0), hills)
    ghost = shape(3, ("polygon", outline(GHOST_PATH))); hole = shape(5, ("ellipse", (204, 150, 312, 258)), ("polygon", (236, 220, 280, 220, 302, 330, 214, 330)))
    img.paste("#0A1518", (0, 0), soft(ghost, 14, .55)); img.paste(GHOST, (0, 0), ghost)
    shade = ImageChops.subtract(ghost, ImageChops.offset(soft(ghost, 14, 1), 26 * U, -10 * U)); img.paste("#7F9C98", (0, 0), shade.point(lambda v: int(v * .7)))
    img.paste(GOLD, (0, 0), ImageChops.multiply(ghost, soft(hole, 24, .75))); img.paste(HOLE, (0, 0), hole)
    flame = shape(5, ("ellipse", (222, 168, 294, 240)), ("polygon", (246, 220, 270, 220, 282, 316, 234, 316))); img.paste("#FFC65C", (0, 0), flame)
    tile = Image.new("L", (S, S)); ImageDraw.Draw(tile).rounded_rectangle((8 * U, 8 * U, 504 * U, 504 * U), 114 * U, fill=255)
    img.putalpha(tile); return img

# Tray sizes are placed on whole pixels so they stay sharp: ghost, keyhole circle, keyhole stem, two hem notches.
SMALL = {16: ((3, 2, 13, 14), (6, 5, 10, 9), (7, 7, 9, 11), (5, 12, 7, 14), (9, 12, 11, 14)),
         20: ((4, 2, 16, 18), (7, 5, 13, 11), (9, 9, 11, 14), (7, 15, 9, 18), (11, 15, 13, 18)),
         24: ((5, 3, 19, 21), (9, 7, 15, 13), (11, 11, 13, 16), (9, 18, 11, 21), (13, 18, 15, 21))}

def small(n):
    z = 32; img = Image.new("RGBA", (n * z, n * z), INK); d = ImageDraw.Draw(img)
    px = lambda b: (b[0] * z, b[1] * z, b[2] * z - 1, b[3] * z - 1)
    ghost, eye, stem, *notches = SMALL[n]; l, t, r, b = ghost
    d.ellipse(px((l, t, r, t + r - l)), fill=GHOST); d.rectangle(px((l, t + (r - l) // 2, r, b)), fill=GHOST)
    d.ellipse(px(eye), fill=EYE); d.rectangle(px(stem), fill=EYE)
    for c in notches: d.rectangle(px(c), fill=INK)
    tile = Image.new("L", img.size); ImageDraw.Draw(tile).rounded_rectangle(px((0, 0, n, n)), n * z * 0.22, fill=255)
    img.putalpha(tile); return img.resize((n, n), Image.BOX)

if __name__ == "__main__":
    big = full(); at = lambda n: small(n) if n in SMALL else big.resize((n, n), Image.HAMMING)
    at(512).save("logo-full.png")
    sizes = (16, 20, 24, 32, 40, 48, 64, 128, 256)
    # BMP frames: .NET Framework misreads PNG-compressed ones in Icon.ToBitmap
    at(256).save("ghostkey.ico", bitmap_format="bmp", sizes=[(n, n) for n in sizes], append_images=[at(n) for n in sizes[:-1]])
