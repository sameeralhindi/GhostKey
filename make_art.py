# Paints the header scenes in art/: the same valley by moonlight (dark) and at dawn (light). Run: python make_art.py
# Each scene is a still background plus see-through layers that App.cs moves: stars, mist, lantern glow, ghost, eyelids, key.
# Everything is in window units; S pixels per unit while painting, saved at 2x.
import os, math
import numpy as np
from PIL import Image, ImageDraw
S, W = 4, 460

def rgb(h): return np.array([int(h[i:i + 2], 16) for i in (1, 3, 5)], float) / 255
def step(a, b, x): t = np.clip((x - a) / (b - a), 0, 1); return t * t * (3 - 2 * t)
def soft(m, r):
    """Gaussian blur of a float array, r in pixels."""
    n = int(r * 3) + 1; k = np.exp(-.5 * (np.arange(-n, n + 1) / r) ** 2); k /= k.sum()
    for ax in (0, 1): m = np.apply_along_axis(lambda v: np.convolve(np.pad(v, n, "edge"), k, "valid"), ax, m)
    return m
def blur(m, r): return soft(m, r * S)
def ramp(t, stops):
    xs = [s[0] for s in stops]; cs = np.array([rgb(s[1]) for s in stops])
    return np.stack([np.interp(t, xs, cs[:, k]) for k in range(3)], -1)

class Paint:
    def __init__(p, H, seed):
        p.H = H; p.h, p.w = H * S, W * S; p.r = np.random.default_rng(seed)
        y, x = np.mgrid[0:p.h, 0:p.w]; p.x, p.y = x / S, y / S; p.img = np.zeros((p.h, p.w, 3)); p.sky = np.ones((p.h, p.w))  # sky: how much is still uncovered
    def fbm(p, cx, cy, octs=5):
        """Cloudy noise, 0 to 1; cx, cy = size of the biggest blobs in units."""
        out = 0; tot = 0
        for o in range(octs):
            n = (max(2, int(p.H / cy * 2 ** o) + 3), max(2, int(W / cx * 2 ** o) + 3))
            g = Image.fromarray(p.r.random(n).astype(np.float32)).resize((p.w, p.h), Image.BICUBIC)
            out = out + np.asarray(g) * .5 ** o; tot += .5 ** o
        out = out / tot; lo, hi = np.percentile(out, (1, 99)); return np.clip((out - lo) / (hi - lo), 0, 1)
    def wave(p, size, octs=6, rough=.5):
        out = np.zeros(p.w)
        for o in range(octs):
            g = p.r.random((1, int(W / size * 2 ** o) + 4)).astype(np.float32) - .5
            out += np.asarray(Image.fromarray(g).resize((p.w, 1), Image.BICUBIC))[0] * rough ** o
        return out
    def over(p, c, m): p.sky = p.sky * (1 - m); p.img = p.img * (1 - m[..., None]) + c * m[..., None]
    def light(p, c, m): p.img = 1 - (1 - np.clip(p.img, 0, 1)) * (1 - np.clip(c * m[..., None], 0, 1))
    def mask(p, draw):
        """A mask drawn at 2x and shrunk, so edges are smooth."""
        m = Image.new("L", (p.w * 2, p.h * 2)); draw(ImageDraw.Draw(m)); return np.asarray(m.resize((p.w, p.h), Image.BOX)) / 255.
    def wobble(p, m, amp, size):
        """Pushes the edges about a little, so nothing is ruler-straight."""
        dx = (p.fbm(size, size, 3) - .5) * amp * S; dy = (p.fbm(size, size, 3) - .5) * amp * S
        yy, xx = np.mgrid[0:p.h, 0:p.w]
        return m[np.clip((yy + dy).round().astype(int), 0, p.h - 1), np.clip((xx + dx).round().astype(int), 0, p.w - 1)]

def curve(pts, n=14):
    """Closed Catmull-Rom curve through the points."""
    out = []; k = len(pts)
    for i in range(k):
        a, b, c, d = (np.array(pts[(i + j - 1) % k], float) for j in range(4))
        for t in np.linspace(0, 1, n, False):
            out.append(tuple(.5 * (2 * b + (c - a) * t + (2 * a - 5 * b + 4 * c - d) * t * t + (3 * b - a - 3 * c + d) * t ** 3)))
    return out

def fir(d, r, x, base, h, wide=1):
    """One conifer: uneven drooping boughs."""
    k = 2 * S; lean = r.normal(0, .02) * h; L, R = [], []; n = int(6 + h / 5)
    for i in range(1, n + 1):
        t = (i / n) ** 1.05; w = h * .21 * wide * t * r.uniform(.72, 1.15); y = base - h * (1 - t * .93)
        L += [(x + lean * (1 - t) - w, y + h * .035), (x + lean * (1 - t) - w * r.uniform(.35, .55), y - h * .005)]
        w = h * .21 * wide * t * r.uniform(.72, 1.15)
        R += [(x + lean * (1 - t) + w, y + h * .035), (x + lean * (1 - t) + w * r.uniform(.35, .55), y - h * .005)]
    pts = [(x + lean, base - h)] + L + [(x - h * .02, base - h * .05), (x - h * .02, base + 4), (x + h * .02, base + 4), (x + h * .02, base - h * .05)] + R[::-1]
    d.polygon([(a * k, b * k) for a, b in pts], fill=255)

def castle(p, cx, base, s):
    """The ruined keep. Local units: 0..104 wide, y up from the ground. Returns wall mask, window mask, window centre."""
    q = lambda pts: [((cx + (a - 52) * s) * 2 * S, (base - b * s) * 2 * S) for a, b in pts]
    def draw(d):
        P = lambda *pts: d.polygon(q(pts), fill=255); X = lambda *pts: d.polygon(q(pts), fill=0)
        box = lambda a, b, c, e: P((a, b), (c, b), (c, e), (a, e))
        P((-14, -30), (-9, 2), (-4, 3), (-2, 7), (2, 6), (4, 11), (5, 31), (7, 41), (8.5, 39), (10, 44), (12, 36), (14, 34), (14.5, 22), (17, 21), (18, 25), (20, 25), (20, 21), (23, 20), (24, 24), (26, 24), (26, 20),
          (29, 19), (30, 23), (34, 23), (34, 60), (36, 67), (38, 66), (39, 69), (41, 68), (41.5, 60), (44, 57), (46, 59), (49, 50), (52, 47), (54, 48), (56, 41), (59, 39), (60, -30))
        box(59.6, -30, 71, 80); P((58, 77), (60, 74), (71, 74), (73, 77), (73, 82), (58, 82))
        P((56.6, 81.5), (59, 86), (62.5, 97), (65.2, 111), (65.8, 111), (68, 98), (71.5, 86.5), (74.4, 81.5))                     # tall roof, a little crooked
        P((65.3, 108), (65.3, 120), (65.8, 120), (65.8, 108)); P((65.8, 119.5), (70, 118.6), (74.5, 119.4), (72.6, 117.4), (74, 115.6), (69.5, 116), (65.8, 115.4))
        P((71, 36), (74, 41), (74, 57), (80.5, 57), (80.5, 41), (77, 36), (71, 28)); P((72.6, 56.5), (75, 61), (77.4, 72), (79.6, 61), (82, 56.5))   # hanging turret
        P((70, -30), (70, 27), (73, 27), (73, 23.5), (76, 23.5), (76, 27), (79, 26.6), (79, 23), (82, 23), (82, 26), (85, 26), (85, 22), (89, 22), (89, 38), (88, 39), (88, 43.5), (90.4, 43.5), (90.4, 41), (93, 41), (93, 43.5),
          (95.6, 43.5), (95.6, 41), (98, 41), (98, 43.5), (100.6, 43.5), (100.6, 39), (99.6, 38), (100, 14), (104, 8), (112, 3), (118, -30))
        X((21, -2), (21, 8), (22.4, 12), (24, 14), (25.6, 12), (27, 8), (27, -2))                                               # gate
        X((42.4, 34), (42.4, 43), (44.3, 47), (46.2, 43), (46.2, 34)); X((9, 24), (9, 30), (10.2, 32.4), (11.4, 30), (11.4, 24)) # sky through the empty windows
        X((93.3, 30), (93.3, 33), (94.3, 34.6), (95.3, 33), (95.3, 30))
    lit = lambda d: d.polygon(q([(63.2, 58), (63.2, 64.5), (65.3, 68.4), (67.4, 64.5), (67.4, 58)]), fill=255)
    return p.wobble(p.mask(draw), .9 * s, 5 * s + 2), p.mask(lit), (cx + 13.3 * s, base - 63 * s)

def ghost(p, gx, gy, s, T, ground, part):
    """The keeper, drifting right with a key whose bow is a lantern. Local units: about 100 high, centre 0,0."""
    q = lambda pts: [((gx + a * s) * 2 * S, (gy + b * s) * 2 * S) for a, b in pts]
    body = curve([(2, -50), (16, -45), (23, -31), (24, -17), (33, -14), (43, -17), (46, -11), (39, -5), (27, -1), (26, 14), (24, 28), (18, 39), (12, 34), (5, 45), (-3, 38), (-13, 50), (-20, 43), (-32, 53), (-46, 51), (-60, 57), (-49, 44), (-37, 34), (-27, 18), (-22, 0), (-20, -20), (-17, -37), (-9, -47)])
    m = p.wobble(p.mask(lambda d: d.polygon(q(body), fill=255)), 1.6 * s, 14 * s)
    lx, ly = gx + 46 * s, gy + 8 * s
    X, Y = (p.x - gx) / s, (p.y - gy) / s; dl = np.hypot(p.x - lx, p.y - ly) / s
    if part == "glow":  # light the lantern throws into the air and on the ground, as see-through amount
        air = T["air"] * (np.exp(-(dl / 42) ** 1.1) * .75 + np.exp(-dl / 130) * .28); low = T["air"] * .5 * ground * np.exp(-np.abs(p.x - lx) / (58 * s)) * step(-30, 45, Y)
        return 1 - (1 - np.clip(air, 0, 1)) * (1 - np.clip(low, 0, 1))
    eye = lambda x, y, a, b: np.clip((1 - np.hypot((X - x) / a, (Y - y) / b)) * a * s * S * .5, 0, 1)
    if part == "blink":
        for x, y, a, b in ((4.4, -28, 4, 6), (14.6, -28.5, 3.6, 5.8)): p.over(rgb(T["ghost"][2]), eye(x, y, a, b)); p.over(rgb(T["eye"]), eye(x, y + 1.6, a * .8, 1.1) * .9)
        return
    if part == "body":
        p.over(rgb(T["pale"]), blur(m, 5 * s) * T["halo"])
        shade = np.clip(.62 + (X + 4) / 90 - (Y + 6) / 260, 0, 1) - .16 * step(8, -22, X)
        for a, b, bend, w, k in ((-12, 8, 20, 3.4, .20), (3, 6, 9, 3, .17), (14, 12, 3, 2.6, .13), (-20, 26, 24, 3, .16)):  # folds of the sheet
            c = a - bend * step(b - 6, 60, Y) + 2 * np.sin(Y / 9 + a); shade = shade - k * np.exp(-((X - c) / w) ** 2) * step(b - 14, b + 14, Y)
        shade = shade + .05 * (p.fbm(20 * s, 30 * s, 3) - .5)
        col = ramp(shade, [(0, T["ghost"][0]), (.45, T["ghost"][1]), (.85, T["ghost"][2])])
        warm = np.exp(-(dl / 34) ** 1.4) * T["warm"]; col = col * (1 - warm[..., None]) + rgb("#FFE2A6") * warm[..., None]
        p.over(col, m * (.97 - .62 * step(12, 58, Y) * step(16, -50, X)))
        # soft inner edge, so it reads as cloth rather than a cut-out
        p.over(rgb(T["ghost"][0]), np.clip(m - blur(m, 2.2 * s), 0, 1) * m * .45 * step(14, -10, X))
        p.over(rgb(T["eye"]), eye(4.4, -28, 2.9, 4.6)); p.over(rgb(T["eye"]), eye(14.6, -28.5, 2.5, 4.4)); p.over(rgb(T["eye"]), eye(10, -19.4, 1.7, 2) * .85)
        return
    # the lantern key: ring, cap, cage and flame, then shaft and teeth
    def key(d):
        w = lambda k: max(1, int(k * s * 2 * S)); L = lambda k, *pts: d.line(q(pts), fill=255, width=w(k), joint="curve")
        e = lambda x, y, r, k: d.ellipse(q([(x - r, y - r), (x + r, y + r)])[0] + q([(x - r, y - r), (x + r, y + r)])[1], outline=255, width=w(k))
        e(46, -13, 4.4, 1.8); d.polygon(q([(46, -10), (51, -4), (55.5, -1.6), (36.5, -1.6), (41, -4)]), fill=255)
        L(2, (38, -1.6), (35.6, 9), (39, 18)); L(2, (54, -1.6), (56.4, 9), (53, 18)); L(1.1, (46, -2), (46, 3)); d.polygon(q([(37, 17), (55, 17), (51.5, 22), (40.5, 22)]), fill=255)
        L(3.4, (46, 21), (46, 55)); d.ellipse(q([(43, 33), (49, 36.4)])[0] + q([(43, 33), (49, 36.4)])[1], fill=255); d.rectangle(q([(42.8, 26), (49.2, 28.6)])[0] + q([(42.8, 26), (49.2, 28.6)])[1], fill=255)
        d.polygon(q([(46, 41), (56.5, 41), (56.5, 45.4), (46, 45.4)]), fill=255); d.polygon(q([(46, 49.6), (59.5, 49.6), (59.5, 55), (46, 55)]), fill=255); d.polygon(q([(52.6, 49), (55, 49), (55, 52), (52.6, 52)]), fill=0)
    k = p.mask(key)
    p.over(rgb("#FFC761"), np.exp(-(((p.x - lx) / s / 8.4) ** 2 + ((p.y - ly) / s / 9.4) ** 2) ** 2) * .95)
    p.over(np.clip(rgb(T["brass"][0]) + (rgb(T["brass"][1]) - rgb(T["brass"][0])) * step(30, 12, dl)[..., None], 0, 1), k)
    p.over(rgb("#E9B95C"), np.clip(k - np.roll(k, S // 2 + 1, 1), 0, 1) * .8)
    p.over(rgb("#FFF6D8"), np.exp(-(((p.x - lx) / s / 3.1) ** 2 + ((p.y - ly - 1 * s) / s / (5.6 - .0)) ** 2) ** 1.6))

NIGHT = dict(page="#12201F", sky=[(0, "#0D1A21"), (.3, "#15292F"), (.62, "#2C4B50"), (1, "#5E807B")], moon="#F4EBCB", glow="#A9C2AE", mglow=.62,
             far="#527472", near="#0C1716", mist="#6F918A", mistk=.62, rim="#B9CDB6", rimk=.5, stone="#0F1C1D", cloud="#7F9B96", clk=.36,
             lamp="#F0A33C", air=.95, pale="#DDEBDD", halo=.34, ghost=("#5D7B7B", "#B9CEC6", "#F3F3E4"), warm=.75, eye="#13211F", brass=("#1B1710", "#7A4E1B"), stars=1)
DAWN = dict(page="#F2EDDD", sky=[(0, "#A8C2BF"), (.32, "#C3D2C6"), (.62, "#E8DEC2"), (1, "#F7DDB0")], moon="#FFFCEE", glow="#FFF3D2", mglow=.62,
            far="#B4C8BC", near="#48695F", mist="#F6E9CD", mistk=.8, rim="#FFF2D2", rimk=.7, stone="#5B776F", cloud="#FFF4DF", clk=.62,
            lamp="#FFB64A", air=.55, pale="#FFFDF2", halo=.5, ghost=("#8FACA6", "#DCE7DD", "#FFFEF6"), warm=.5, eye="#21332F", brass=("#3B2C15", "#84561E"), stars=0)

def scene(name, T, H, seed, moon, keep, spook, horizon, fade, firs):
    p = Paint(H, seed); mx, my, mr = moon; page = rgb(T["page"])
    p.img = ramp(p.y / horizon + (p.fbm(200, 60, 4) - .5) * .12, T["sky"]); d = np.hypot(p.x - mx, p.y - my)
    if T["stars"]:
        st = np.zeros((p.h, p.w))
        for _ in range(int(H * .55)):
            x, y, b = p.r.uniform(4, W - 4), p.r.uniform(3, horizon * .62), p.r.random() ** 3
            if math.hypot(x - mx, y - my) > mr * 2 and not (x < 150 and y < 48): st[int(y * S), int(x * S)] = .25 + b
        st = np.clip(blur(st, .28) * 6, 0, .9)
    p.light(rgb(T["glow"]), T["mglow"] * (np.exp(-(d / (mr * 1.5)) ** 1.3) * .8 + np.exp(-d / (mr * 3.4)) * .42))
    sea = p.fbm(mr * .8, mr * .7, 4); disc = np.clip((mr - d) * S * .5, 0, 1)
    face = 1 - .2 * step(.45, .8, sea) - .1 * step(.55, 1, d / mr) - .05 * p.fbm(5, 5, 3)
    if not T["stars"]: face = 1 - (1 - face) * rgb("#7A6A5A").mean() * .75
    p.over(rgb(T["moon"]) * face[..., None], disc * (.98 if T["stars"] else .86))
    cl = p.fbm(130, 16, 6) * .7 + p.fbm(50, 9, 4) * .3; band = step(6, 40, p.y) * step(horizon, horizon * .5, p.y) * step(60, 210, p.x)
    p.over(rgb(T["cloud"]), step(.5, .86, cl) * band * T["clk"] * (.45 + .85 * np.exp(-d / (mr * 2))))
    n = 6; ridge = []
    for i in range(n):
        t = i / (n - 1); kx, ky, ks = keep
        y0 = horizon - 26 + 44 * t ** 1.15 + p.wave(150 - 60 * t, 7, .48) * (34 - 16 * t)
        if i < 2: y0 = y0 - (15 - 6 * i) * np.exp(-((p.x[0] - (90 + 250 * i)) / 70) ** 2)                         # far peaks
        if i == 2: y0 = y0 * (1 - np.exp(-((p.x[0] - kx) / (100 * ks)) ** 4)) + (ky + 1) * np.exp(-((p.x[0] - kx) / (100 * ks)) ** 4)  # the castle's own crag
        if i == n - 1: y0 = y0 + 7
        y0 = np.where(y0 < 62, 62 - (62 - y0) * (1 - .62 * step(250, 170, p.x[0])), y0)  # lower peaks on the left keep the sky behind the title quiet
        if i == 2:
            wall, win, (wx, wy) = castle(p, kx, ky + 4 * ks, ks)
            col = rgb(T["stone"]) * (.86 + .3 * p.fbm(7, 4, 4))[..., None]
            up = step(ky - 45 * ks, ky + 8 * ks, p.y) * .5 * T["mistk"]; col = col * (1 - up[..., None]) + rgb(T["mist"]) * up[..., None]
            sx = 1 if mx > kx else -1; far = blur(wall, 1.6 * ks); side = np.clip(far - np.roll(far, -sx * int(4.5 * ks * S), 1), 0, 1) * .42
            col = col * (1 - side[..., None]) + rgb(T["rim"]) * side[..., None]  # moonlight wrapping each tower
            p.over(col, wall)
            edge = np.clip(wall - np.roll(np.roll(wall, -sx * 3, 1), 2, 0), 0, 1); p.over(rgb(T["rim"]), edge * T["rimk"] * 1.1)
        m = np.clip((p.y - y0) * S, 0, 1)
        if i in (1, 3, 4) and firs:                                                                                 # forests on the ridges
            dens, hh = {1: (150, 5), 3: (75, 11), 4: (30, 19)}[i]
            def wood(dr):
                for _ in range(dens):
                    x = p.r.uniform(-5, W + 5); c = p.r.random()
                    if i > 2 and (math.sin(x / 23 + seed + i) < -.1 or abs(x - spook[0] - 8) < (44 if i == 4 else 24) * spook[2] * 1.7): continue
                    fir(dr, p.r, x, y0[int(np.clip(x * S, 0, p.w - 1))] + 1, hh * (.55 + .75 * c))
            m = np.maximum(m, p.mask(wood))
        base = rgb(T["far"]) * (1 - t ** .8) + rgb(T["near"]) * t ** .8
        dep = p.y - y0; col = base * (.93 + .14 * p.fbm(26, 7, 5))[..., None]
        pool = step(2, 30 - 8 * t, dep) * T["mistk"] * (1 - .8 * t) * (.55 + .6 * p.fbm(90, 14, 4)); pool = np.clip(pool, 0, 1)
        col = col * (1 - pool[..., None]) + rgb(T["mist"]) * pool[..., None]
        lit = np.exp(-np.clip(dep, 0, 99) / (2.2 + 2 * t)) * np.exp(-np.abs(p.x - mx) / 130) * T["rimk"] * (.75 - .35 * t); col = col * (1 - lit[..., None]) + rgb(T["rim"]) * lit[..., None]
        p.over(np.clip(col, 0, 1), m)
        veil = step(.46, .95, p.fbm(120, 11, 5)) * np.exp(-((p.y - (np.median(y0) + 9)) / 8) ** 2)                   # mist drifting between the hills
        p.over(rgb(T["mist"]), veil * T["mistk"] * (.75 - .45 * t)); ridge.append(m)
        if i == 2:
            g = np.hypot(p.x - wx, p.y - wy); p.over(rgb("#FFD27A"), win); p.over(rgb("#FFF0C0"), win * np.exp(-(np.hypot(p.x - wx, p.y - wy - 2 * ks) / (2.4 * ks)) ** 2))
            p.light(rgb("#F5A63E"), (np.exp(-(g / (9 * ks)) ** 1.2) * .7 + np.exp(-g / (22 * ks)) * .2) * (1 if T["stars"] else .55))
    ground = ridge[-1]
    def grass(dr):
        for _ in range(900):
            x = p.r.uniform(-2, W + 2); y = y0[int(np.clip(x * S, 0, p.w - 1))] + p.r.uniform(-.5, 5); g = p.r.uniform(1.6, 5.2); b = p.r.normal(.6, 1)
            dr.line([(x * 8, (y + 1) * 8), ((x + b * .35) * 8, (y - g * .6) * 8), ((x + b * 1.3) * 8, (y - g) * 8)], fill=255, width=3 + int(p.r.random() * 4))
    gm = p.mask(grass); p.over(rgb(T["near"]) * 1.06, gm); ground = np.maximum(ground, gm)
    f0, f1 = fade; f = step(f0, f1, p.y + (p.fbm(110, 22, 5) - .5) * 22 * step(H, f1 - 4, p.y)); f = np.maximum(f, step(H - 16, H - 2, p.y))
    p.img = p.img * (1 - f[..., None]) + page * f[..., None]
    def layer(suffix, rgb_, a):
        out = np.dstack([np.clip(np.broadcast_to(rgb_, (p.h, p.w, 3)), 0, 1), np.clip(a * (1 - f), 0, 1)])
        Image.fromarray((out * 255).round().astype(np.uint8), "RGBA").resize((W * 2, H * 2), Image.LANCZOS).save("art/" + name + "-" + suffix + ".png", optimize=True)
    if T["stars"]:
        half = blur((p.fbm(26, 26, 2) > .5).astype(float), 1)
        layer("stars1", rgb("#E6EEDC"), st * p.sky * half); layer("stars2", rgb("#E6EEDC"), st * p.sky * (1 - half))
    state = p.r.bit_generator.state
    for part in ("body", "blink", "key"):  # painted on black and on white: the difference is the see-through amount
        two = []
        for v in (0., 1.):
            p.r.bit_generator.state = state; q = Paint.__new__(Paint); q.__dict__.update(p.__dict__); q.img = np.full((p.h, p.w, 3), v); q.sky = np.ones((p.h, p.w))
            ghost(q, *spook, T, ground, part); two.append(q.img)
        a = 1 - (two[1] - two[0]).mean(-1); layer(part, two[0] / np.maximum(a, 1e-3)[..., None], a)
    layer("glow", rgb(T["lamp"]), ghost(p, *spook, T, ground, "glow") * .8)
    # mist that wraps round sideways, so it can drift for ever
    n = p.r.normal(0, 1, (p.h, p.w)); ky_, kx_ = np.fft.fftfreq(p.h, 1 / S)[:, None], np.fft.fftfreq(p.w, 1 / S)[None]
    n = sum(k * (lambda z: z / z.std())(np.fft.ifft2(np.fft.fft2(n) * np.exp(-((kx_ * a) ** 2 + (ky_ * b) ** 2) * 6)).real) for a, b, k in ((60, 9, .7), (24, 5, .4)))
    layer("mist", rgb(T["mist"]), step(-.1, 1.9, n) * np.exp(-((p.y - horizon + 4) / (horizon * .17)) ** 2) * .6 * T["mistk"])
    small = np.asarray(Image.fromarray((np.clip(p.img, 0, 1) * 255).round().astype(np.uint8)).resize((W * 2, H * 2), Image.LANCZOS)).astype(float)
    fs = np.asarray(Image.fromarray((f * 255).astype(np.uint8)).resize((W * 2, H * 2), Image.BOX)) / 255.
    grain = p.r.normal(0, 1, small.shape[:2]); grain = soft(grain, .6) * 3.2
    small += (grain * (1 - fs))[..., None]; small[-3:] = page * 255
    Image.fromarray(np.clip(small.round(), 0, 255).astype(np.uint8)).save("art/" + name + ".png", optimize=True)

def wood(name, T, panel, H=30):
    """Treetops above the footer, in the footer's own colour, see-through elsewhere."""
    p = Paint(H, 77); m = []
    for n, lo, hi, base in ((46, 15, 27, 0), (40, 11, 23, 1)):
        def draw(d):
            for _ in range(n):
                x = p.r.uniform(-6, W + 6); c = p.r.uniform(lo, hi) * (.62 + .38 * math.sin(x / 31 + base * 2 + 1.2 * math.sin(x / 13)))
                fir(d, p.r, x, H + 1, max(7, c), 1.5)
        m.append(p.mask(draw))
    back, front = m; back = back * .5; a = front + back * (1 - front)
    c = rgb(panel); out = np.dstack([np.broadcast_to(c, (p.h, p.w, 3)), a])
    Image.fromarray((out * 255).round().astype(np.uint8), "RGBA").resize((W * 2, H * 2), Image.LANCZOS).save("art/" + name + ".png", optimize=True)

if __name__ == "__main__":
    os.makedirs("art", exist_ok=True)
    wood("night-wood", NIGHT, "#091314"); wood("dawn-wood", DAWN, "#CBD7C7")  # the Panel colours in App.Theme
    from multiprocessing import Pool
    jobs = [(t + "-" + n, T) + a for t, T in (("night", NIGHT), ("dawn", DAWN)) for n, a in (
        ("valley", (180, 11, (322, 62, 40), (352, 96, .62), (150, 92, .5), 104, (126, 172), 1)),
        ("gate", (224, 5, (300, 78, 52), (338, 128, .92), (128, 122, .86), 142, (168, 216), 1)),
        ("ridge", (112, 23, (352, 40, 25), (372, 62, .40), (262, 58, .3), 70, (72, 106), 1)))]
    with Pool(6) as pool: pool.starmap(scene, jobs)
