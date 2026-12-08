"""Shared toy ball + shared food bowl, and every habitat's textures for them.

blender -b -P build_shared_props.py -- <Assets/_Game/Models folder>

Writes:
  Props/ToyBall.fbx                          cube-sphere, diameter 1, centre pivot; every face is UV-mapped to the whole square
  Props/FoodBowl.fbx                         round lathe bowl, diameter 0.9, bottom pivot, one UV layout for all habitats
  Habitats/<T>/<T>_Toy_BaseColor/_Normal     square 512 textures for the ball toys (Farm, Jungle, Savanna, Fantasy)
  Habitats/<T>/<T>_FoodBowl_BaseColor/_Normal  512 textures for the bowl (all seven)
Safe to re-run. Normal maps are tangent space, +Y up (Unity's convention).

Bowl UV layout: the wall (foot, outside, rim, inside) is a strip across the bottom 62% of the texture, u = angle around the
bowl; the inside floor is a disc at (0.19, 0.81); the underside is a small disc at (0.57, 0.81).
"""
import bpy, sys, os, math
import numpy as np

OUT = sys.argv[sys.argv.index('--') + 1]
PI = math.pi
SIZE, SS = 512, 2          # texture size, supersampling
N = SIZE * SS
BALL_L = PI / 4            # length of one cube-sphere face edge on a diameter-1 ball

# ---------------------------------------------------------------- bowl profile (radius, height)
PROFILE = [(0, 0), (0.27, 0), (0.30, 0.012), (0.302, 0.05), (0.285, 0.066), (0.335, 0.095), (0.385, 0.175), (0.408, 0.265),
           (0.408, 0.315), (0.432, 0.325), (0.45, 0.358), (0.443, 0.39), (0.415, 0.407), (0.385, 0.398), (0.368, 0.375),
           (0.355, 0.31), (0.315, 0.195), (0.255, 0.135), (0.15, 0.113), (0, 0.11)]
SEGMENTS = 32
I_STRIP0, I_STRIP1 = 1, 17
ARC = [0.0]
for i in range(I_STRIP0 + 1, I_STRIP1 + 1):
    ARC.append(ARC[-1] + math.dist(PROFILE[i], PROFILE[i - 1]))
S_TOTAL = ARC[-1]
S = {i: ARC[i - I_STRIP0] for i in range(I_STRIP0, I_STRIP1 + 1)}   # arc length at profile point i
STRIP_V = 0.62
FLOOR_C, FLOOR_UVR, FLOOR_R = (0.19, 0.81), 0.17, PROFILE[I_STRIP1][0]
UNDER_C, UNDER_UVR = (0.57, 0.81), 0.11

# ---------------------------------------------------------------- painting helpers
rng = np.random.default_rng(7)

def c(r, g, b): return np.array([r, g, b], np.float32) / 255.0
def clamp01(x): return np.clip(x, 0, 1)
def smooth(a, b, x):
    t = clamp01((x - a) / (b - a)); return t * t * (3 - 2 * t)

def noise(u, v, fu, fv, seed=0):
    """Value noise on a (fu x fv) lattice, periodic over u,v in 0..1."""
    g = np.random.default_rng(seed).random((fv, fu)).astype(np.float32)
    x, y = (u % 1.0) * fu, (v % 1.0) * fv
    x0, y0 = x.astype(int) % fu, y.astype(int) % fv
    tx, ty = x - np.floor(x), y - np.floor(y)
    tx, ty = tx * tx * (3 - 2 * tx), ty * ty * (3 - 2 * ty)
    x1, y1 = (x0 + 1) % fu, (y0 + 1) % fv
    return (g[y0, x0] * (1 - tx) + g[y0, x1] * tx) * (1 - ty) + (g[y1, x0] * (1 - tx) + g[y1, x1] * tx) * ty

def sd_circle(x, y, r): return np.hypot(x, y) - r
def sd_leaf(x, y, a, b):
    t = np.clip(x / a, -1, 1)
    return np.where(np.abs(x) < a, np.abs(y) - b * (1 - t * t), np.hypot(np.abs(x) - a, y))
def sd_star(x, y, n, r_out, r_in, phase=PI / 2):
    ang = ((np.arctan2(y, x) - phase) * n / (2 * PI)) % 1.0
    k = np.abs(ang - 0.5) * 2          # 1 at a point, 0 between points
    return np.hypot(x, y) - (r_in + (r_out - r_in) * k)
def rot(x, y, a):
    ca, sa = math.cos(a), math.sin(a); return x * ca + y * sa, -x * sa + y * ca

class Canvas:
    def __init__(self, color):
        self.rgb = np.empty((N, N, 3), np.float32); self.rgb[:] = color
        self.h = np.zeros((N, N), np.float32)

    def fill(self, mask, color, h=None):
        color = np.asarray(color, np.float32)
        self.rgb[mask] = color[mask] if color.ndim == 3 else color
        if h is not None: self.h[mask] = h[mask] if np.ndim(h) else h

    def shape(self, d, color, amp=0.0, bevel=0.02, ink=0.004, shade=0.18, where=None, base=None):
        """A raised (amp>0) or sunk (amp<0) shape from a signed distance field, with a painted edge."""
        w = np.ones((N, N), bool) if where is None else where
        m = (d < 0) & w
        t = clamp01(-d / bevel)
        prof = np.sin(t * PI / 2)
        color = np.asarray(color, np.float32)
        col = color[m] if color.ndim == 3 else color
        self.rgb[m] = col * (1 - shade * (1 - prof[m]))[:, None]
        self.h[m] = (self.h[m] if base is None else base) + amp * prof[m]
        if ink:
            edge = (np.abs(d) < ink) & w
            self.rgb[edge] *= 0.58

    def groove(self, d, width, depth, dark=0.35, where=None):
        w = np.ones((N, N), bool) if where is None else where
        m = (np.abs(d) < width) & w
        k = (1 - (d / width) ** 2)[m]
        self.h[m] -= depth * k
        self.rgb[m] *= (1 - dark * k)[:, None]

    def tint(self, amount, where=None):
        k = (1 + amount)[..., None]
        if where is None: self.rgb *= k
        else: self.rgb[where] *= k[where]

def save_png(path, arr, noncolor=False):
    small = arr.reshape(SIZE, SS, SIZE, SS, -1).mean(axis=(1, 3))
    rgba = np.ones((SIZE, SIZE, 4), np.float32); rgba[..., :3] = clamp01(small)
    img = bpy.data.images.new('t', SIZE, SIZE, alpha=True)
    if noncolor: img.colorspace_settings.name = 'Non-Color'
    img.pixels.foreach_set(rgba.ravel())
    img.filepath_raw = path; img.file_format = 'PNG'; img.save()
    bpy.data.images.remove(img)

def normal_map(h, du_len, dv_len):
    """du_len / dv_len: physical length covered by one whole UV unit (scalar or per-pixel)."""
    # light blur so one-pixel steps don't turn into noisy normals
    for _ in range(3):
        h = (h * 4 + np.roll(h, 1, 0) + np.roll(h, -1, 0) + np.roll(h, 1, 1) + np.roll(h, -1, 1)) / 8
    dy, dx = np.gradient(h)
    nx = -dx * N / du_len
    ny = -dy * N / dv_len
    nz = np.ones_like(h)
    l = np.sqrt(nx * nx + ny * ny + nz * nz)
    return np.dstack([nx / l, ny / l, nz / l]) * 0.5 + 0.5

# row index = v (Blender image rows run bottom-up, like UVs)
V, U = np.meshgrid((np.arange(N) + 0.5) / N, (np.arange(N) + 0.5) / N, indexing='ij')
U, V = U.astype(np.float32), V.astype(np.float32)

# ---------------------------------------------------------------- ball toys: one square face, repeated six times
X, Y = (U - 0.5) * BALL_L, (V - 0.5) * BALL_L

def toy_farm():
    """Woven straw ball tied with red ribbon."""
    cv = Canvas(c(120, 78, 34))
    cells = 4
    cu, cv_ = np.floor(U * cells).astype(int), np.floor(V * cells).astype(int)
    horiz = (cu + cv_) % 2 == 0
    across = np.where(horiz, V, U) * cells % 1.0
    along = np.where(horiz, U, V) * cells % 1.0
    k = (across * 3) % 1.0
    strand = np.floor(across * 3).astype(int) + np.where(horiz, cv_, cu) * 3
    tone = rng.random(64).astype(np.float32)[strand % 64]
    round_ = np.sqrt(clamp01(1 - (2 * k - 1) ** 2))
    base = c(205, 158, 70)[None, None] + (tone[..., None] - 0.5) * c(60, 52, 24)[None, None]
    fibre = noise(np.where(horiz, U, V), np.where(horiz, V, U), 12, 96, 3) - 0.5
    cv.rgb[:] = base * (0.62 + 0.42 * round_ + 0.22 * fibre)[..., None]
    dip = smooth(0.0, 0.22, along) * smooth(0.0, 0.22, 1 - along)      # strands dive under their neighbours
    cv.rgb *= (0.72 + 0.28 * dip)[..., None]
    cv.h[:] = 0.016 * round_ * (0.35 + 0.65 * dip) + 0.002 * fibre
    cv.groove(np.minimum(k, 1 - k) * BALL_L / cells / 3, 0.006, 0.006)
    for d, along_ in ((np.abs(X), Y), (np.abs(Y), X)):
        cv.shape(d - 0.052, c(196, 52, 46), amp=0.016, bevel=0.016, ink=0.005, base=0.018)
        cv.groove(d - 0.034, 0.004, 0.003, dark=0.25)
    knot = sd_circle(X, Y, 0.07)
    cv.shape(knot, c(214, 66, 54), amp=0.022, bevel=0.05, ink=0.005, base=0.03)
    return cv

def toy_jungle():
    """Woven vine ball with an orange blossom on every side."""
    cv = Canvas(c(38, 66, 28))
    cv.rgb *= (0.8 + 0.5 * noise(U, V, 16, 16, 11))[..., None]
    p = BALL_L / 3
    for sign in (1, -1):
        t = (X + sign * Y) / math.sqrt(2)
        s = (X - sign * Y) / math.sqrt(2)
        k = ((t / p) % 1.0 - 0.5) * p
        over = (np.floor(s / p + (0 if sign > 0 else 0.5)).astype(int) % 2) == 0
        d = np.abs(k) - 0.036
        col = c(86, 142, 48) if sign > 0 else c(112, 160, 52)
        where = None if sign > 0 else (over | (cv.h < 0.001))
        cv.shape(d, col, amp=0.018, bevel=0.036, ink=0.005, shade=0.35, where=where, base=0.004)
        cv.groove(k, 0.004, 0.004, dark=0.22, where=(d < 0) & (np.ones_like(over) if where is None else where))
    cv.tint(0.16 * (noise(U, V, 48, 48, 5) - 0.5))
    for i in range(8):                       # five-petal-style blossom, 8 petals so any face orientation matches
        a = i * PI / 4
        x, y = rot(X, Y, a)
        cv.shape(sd_leaf(x - 0.075, y, 0.062, 0.034), c(240, 128, 36), amp=0.016, bevel=0.03, ink=0.004, base=0.022)
        cv.groove(np.where((x > 0.04) & (x < 0.11), y, 1.0), 0.004, 0.004, dark=0.18)
    cv.shape(sd_circle(X, Y, 0.045), c(252, 204, 58), amp=0.02, bevel=0.04, base=0.032)
    return cv

def toy_savanna():
    """Stitched leather patchwork ball."""
    cv = Canvas(c(150, 90, 44))
    ang = (np.arctan2(Y, X) / (PI / 4)) % 8.0
    even = (np.floor(ang).astype(int) % 2) == 0
    col = np.where(even[..., None], c(204, 98, 46)[None, None], c(226, 168, 74)[None, None])
    r = np.hypot(X, Y)
    to_ray = r * np.sin(np.minimum(ang % 1.0, 1 - ang % 1.0) * PI / 4)
    to_edge = BALL_L / 2 - np.maximum(np.abs(X), np.abs(Y))
    seam = np.minimum(to_ray, to_edge)
    puff = np.sin(clamp01(seam / 0.07) * PI / 2)
    grain = noise(U, V, 64, 64, 21) - 0.5
    cv.rgb[:] = col * (0.74 + 0.28 * puff + 0.10 * grain)[..., None]
    cv.h[:] = 0.022 * puff + 0.0025 * grain
    cv.groove(seam, 0.011, 0.012, dark=0.55)
    # cream stitches either side of every seam
    along_ray = np.floor(r / 0.032).astype(int)
    stitch = (np.abs(to_ray - 0.026) < 0.0045) & (r % 0.032 < 0.019) & (r > 0.09) & (to_edge > 0.035)
    along_edge = np.where(np.abs(X) > np.abs(Y), Y, X)
    stitch |= (np.abs(to_edge - 0.026) < 0.0045) & (along_edge % 0.032 < 0.019)
    cv.fill(stitch, c(250, 232, 190)); cv.h[stitch] += 0.006
    cv.shape(sd_circle(X, Y, 0.07), c(128, 70, 34), amp=0.018, bevel=0.03, ink=0.005, base=0.016)
    cv.shape(sd_circle(X, Y, 0.032), c(236, 190, 86), amp=0.016, bevel=0.03, base=0.032)
    return cv

def toy_fantasy():
    """Pearly crystal orb in a gold cage."""
    cv = Canvas(c(188, 160, 226))
    r = np.hypot(X, Y)
    a = np.arctan2(Y, X)
    fade = smooth(0.38, 0.12, r)                       # swirls die out before the face edge so faces join cleanly
    swirl = np.sin(4 * a + r * 26)
    cv.rgb[:] = cv.rgb * (1 - 0.7 * fade * clamp01(swirl))[..., None] + c(150, 214, 238)[None, None] * (0.7 * fade * clamp01(swirl))[..., None]
    pink = fade * clamp01(-swirl)
    cv.rgb[:] = cv.rgb * (1 - 0.6 * pink)[..., None] + c(240, 170, 216)[None, None] * (0.6 * pink)[..., None]
    cv.h[:] = 0.007 * swirl * fade
    for sx, sy, sr in ((0.2, 0.2, 0.028), (-0.2, 0.2, 0.022)):
        for k in range(4):                              # sparkles, repeated by quarter turns
            x, y = rot(X, Y, k * PI / 2)
            cv.shape(sd_star(x - sx, y - sy, 4, sr * 1.5, sr * 0.35), c(255, 250, 255), amp=0.004, bevel=0.01, ink=0, shade=0.05)
    to_edge = BALL_L / 2 - np.maximum(np.abs(X), np.abs(Y))
    cv.shape(to_edge - 0.026, c(236, 190, 70), amp=0.022, bevel=0.026, ink=0.004, shade=0.3, base=0.0)
    for k in range(4):
        x, y = rot(X, Y, k * PI / 2)
        cv.shape(sd_circle(x - (BALL_L / 2 - 0.045), y - (BALL_L / 2 - 0.045), 0.032), c(250, 212, 96), amp=0.018, bevel=0.03, base=0.014)
    cv.shape(sd_star(X, Y, 8, 0.12, 0.062), c(238, 192, 66), amp=0.02, bevel=0.04, ink=0.005, shade=0.25, base=0.006)
    cv.shape(sd_circle(X, Y, 0.042), c(244, 118, 186), amp=0.022, bevel=0.042, base=0.022)
    cv.shape(sd_circle(X + 0.012, Y - 0.014, 0.011), c(255, 224, 242), ink=0)
    return cv

# ---------------------------------------------------------------- bowl: common coordinates
s_px = V / STRIP_V * S_TOTAL                                   # arc length along the profile (strip pixels)
STRIP = V < STRIP_V + 0.02
r_of_s = np.interp(np.minimum(s_px, S_TOTAL), ARC, [PROFILE[i][0] for i in range(I_STRIP0, I_STRIP1 + 1)]).astype(np.float32)
CIRC = 2 * PI * r_of_s                                         # circumference at this height
FX = (U - FLOOR_C[0]) / FLOOR_UVR * FLOOR_R
FY = (V - FLOOR_C[1]) / FLOOR_UVR * FLOOR_R
FLOOR = ((U - FLOOR_C[0]) ** 2 + (V - FLOOR_C[1]) ** 2) < (FLOOR_UVR + 0.015) ** 2
FLOOR &= V > STRIP_V + 0.02
FR, FA = np.hypot(FX, FY), np.arctan2(FY, FX)

Z_FOOT = STRIP & (s_px < S[4])
Z_WALL = STRIP & (s_px >= S[4]) & (s_px < S[8])
Z_RIM = STRIP & (s_px >= S[8]) & (s_px < S[14])
Z_IN = STRIP & (s_px >= S[14])
WALL_MID = (S[4] + S[8]) / 2
RIM_MID = (S[9] + S[13]) / 2

def around(k, offset=0.0):
    """Physical x of the pixel from the centre of the nearest of k motifs spaced around the bowl, and the motif index."""
    t = U * k + offset
    return ((t % 1.0) - 0.5) * CIRC / k, np.floor(t).astype(int) % k

def bowl_base(foot, wall, rim, inside, floor):
    cv = Canvas(wall)
    cv.fill(Z_FOOT, foot); cv.fill(Z_WALL, wall); cv.fill(Z_RIM, rim); cv.fill(Z_IN, inside); cv.fill(FLOOR, floor)
    cv.fill((V > STRIP_V + 0.02) & ~FLOOR, foot)
    return cv

def finish(cv):
    cv.groove(np.where(STRIP, s_px - S[4], 1.0), 0.008, 0.006)
    cv.groove(np.where(STRIP, s_px - S[8], 1.0), 0.009, 0.008)
    cv.groove(np.where(STRIP, s_px - S[14], 1.0), 0.008, 0.006)
    cv.tint(0.07 * (noise(U, V, 40, 40, 31) - 0.5))
    inside_ao = smooth(S[14], S_TOTAL, s_px)                    # a little painted shade down inside the bowl
    cv.rgb[STRIP] *= (1 - 0.16 * inside_ao)[STRIP][:, None]
    cv.rgb[FLOOR] *= (0.84 + 0.16 * smooth(FLOOR_R, 0.0, FR))[FLOOR][:, None]
    return cv

def bowl_farm():
    """Red painted barn planks with a cream enamel rim and a riveted band."""
    cv = bowl_base(c(120, 34, 28), c(182, 52, 40), c(236, 224, 192), c(222, 196, 156), c(214, 186, 146))
    x, i = around(16)
    grain = noise(U, s_px / S_TOTAL, 128, 12, 41) - 0.5
    cv.rgb[Z_WALL] *= (0.9 + 0.3 * grain + 0.12 * rng.random(16)[i])[Z_WALL][:, None]
    cv.h[Z_WALL] = (0.007 * np.sin(clamp01((CIRC / 32 - np.abs(x)) / 0.02) * PI / 2) + 0.002 * grain)[Z_WALL]
    cv.groove(CIRC / 32 - np.abs(x), 0.006, 0.006, where=Z_WALL)
    band = np.abs(s_px - WALL_MID) - 0.028
    cv.shape(band, c(196, 190, 176), amp=0.01, bevel=0.012, where=Z_WALL, base=0.008)
    x, _ = around(16)
    cv.shape(sd_circle(x, s_px - WALL_MID, 0.014), c(150, 142, 130), amp=0.008, bevel=0.012, where=Z_WALL, base=0.018)
    cv.h[Z_RIM] = (0.004 * np.sin((s_px - S[8]) / (S[14] - S[8]) * PI))[Z_RIM]
    cv.shape(np.abs(s_px - RIM_MID) - 0.008, c(176, 54, 42), amp=0.003, bevel=0.006, ink=0.002, where=Z_RIM)
    cv.groove(FR - 0.17, 0.007, 0.004, dark=0.18, where=FLOOR)
    return finish(cv)

def bowl_woodland():
    """Bark outside, mossy rim, tree rings on the floor."""
    cv = bowl_base(c(84, 52, 32), c(128, 80, 46), c(122, 144, 56), c(204, 142, 92), c(212, 160, 108))
    ridge = noise(U + 0.012 * noise(U, s_px / S_TOTAL, 24, 10, 51), s_px / S_TOTAL, 56, 3, 52)
    crack = np.abs(ridge - 0.5)
    cv.rgb[Z_WALL | Z_FOOT] *= (0.68 + 0.52 * smooth(0.01, 0.16, crack))[Z_WALL | Z_FOOT][:, None]
    cv.h[Z_WALL] = (0.011 * smooth(0.0, 0.14, crack))[Z_WALL]
    x, _ = around(3, 0.5)
    knot = np.hypot(x, (s_px - WALL_MID) * 1.3)
    cv.shape(knot - 0.055, c(176, 122, 72), amp=0.008, bevel=0.02, where=Z_WALL, base=0.01)
    cv.groove(knot - 0.032, 0.007, 0.005, where=Z_WALL)
    cv.shape(knot - 0.012, c(92, 54, 30), amp=-0.004, bevel=0.01, where=Z_WALL)
    moss = noise(U, s_px / S_TOTAL, 90, 22, 53)
    moss2 = noise(U, s_px / S_TOTAL, 34, 8, 54)
    cv.rgb[Z_RIM] *= (0.7 + 0.45 * moss + 0.3 * moss2)[Z_RIM][:, None]
    cv.h[Z_RIM] = (0.009 * moss + 0.008 * moss2)[Z_RIM]
    x, _ = around(8)                                            # little drips of moss over the edge
    cv.shape(np.hypot(x, (s_px - S[8]) * 0.8) - 0.03, c(112, 136, 52), amp=0.008, bevel=0.02, where=Z_WALL, base=0.01)
    wob = FR + 0.008 * (noise(U, V, 18, 18, 55) - 0.5) * 2
    rings = np.abs(((wob / 0.045) % 1.0) - 0.5) * 0.045
    cv.groove(rings, 0.006, 0.003, dark=0.2, where=FLOOR)
    return finish(cv)

def leaf_ring(cv, count, offset, s_mid, a, b, tilt, colour, where, base, vein=True):
    x, i = around(count, offset)
    xr, yr = rot(x, s_px - s_mid, tilt)
    d = sd_leaf(xr, yr, a, b)
    shade = (0.9 + 0.2 * (i % 2))[..., None]
    cv.shape(d, colour[None, None] * shade, amp=0.012, bevel=b, ink=0.004, shade=0.25, where=where, base=base)
    if vein:
        inner = (d < -0.008) & where
        cv.groove(yr, 0.004, 0.004, dark=0.22, where=inner)
        side = np.abs(((np.abs(yr) * 1.2 + xr) % 0.04) - 0.02)
        cv.groove(side, 0.0025, 0.002, dark=0.12, where=inner)

def bowl_jungle():
    """Bamboo-brown wood wrapped in a ring of big leaves."""
    cv = bowl_base(c(92, 52, 28), c(146, 84, 42), c(52, 92, 32), c(236, 214, 166), c(240, 220, 174))
    x, i = around(20)
    cv.h[Z_WALL] = (0.008 * np.sqrt(clamp01(1 - (x / (CIRC / 40)) ** 2)))[Z_WALL]
    cv.rgb[Z_WALL] *= (0.84 + 0.3 * rng.random(20)[i] + 0.2 * (noise(U, s_px / S_TOTAL, 160, 8, 61) - 0.5))[Z_WALL][:, None]
    cv.groove(CIRC / 40 - np.abs(x), 0.007, 0.007, where=Z_WALL)
    cv.groove(s_px - WALL_MID, 0.008, 0.006, where=Z_WALL)
    both = Z_RIM | Z_WALL
    leaf_ring(cv, 10, 0.5, S[8] + 0.005, 0.085, 0.048, PI / 2, c(74, 124, 38), Z_WALL, 0.008)   # leaves hanging down the side
    leaf_ring(cv, 10, 0.0, RIM_MID, 0.13, 0.068, 0.35, c(98, 158, 46), both, 0.006)
    leaf_ring(cv, 10, 0.5, RIM_MID + 0.012, 0.12, 0.060, -0.35, c(126, 180, 52), both, 0.010)
    cv.groove(FR - 0.18, 0.007, 0.004, dark=0.15, where=FLOOR)
    return finish(cv)

def bowl_savanna():
    """Terracotta drum with leather lacing and a cream rim."""
    cv = bowl_base(c(112, 56, 30), c(178, 88, 44), c(236, 222, 186), c(238, 218, 172), c(242, 224, 180))
    k = 10
    x, _ = around(k)
    half = (S[8] - S[4]) / 2
    ty = (s_px - WALL_MID) / half                               # -1..1 up the wall
    cell = CIRC / k
    lace = np.minimum(np.abs(np.abs(x) - (ty + 1) / 2 * cell / 2), np.abs(np.abs(x) - (1 - ty) / 2 * cell / 2))
    tri = np.abs(x) < (1 - np.abs(ty)) / 2 * cell / 2
    cv.fill(Z_WALL & tri, c(222, 152, 62))
    cv.shape(lace - 0.012, c(244, 210, 140), amp=0.01, bevel=0.012, ink=0.003, where=Z_WALL, base=0.0)
    for edge in (S[4] + 0.016, S[8] - 0.016):
        cv.shape(np.abs(s_px - edge) - 0.016, c(108, 58, 32), amp=0.012, bevel=0.016, where=Z_WALL, base=0.0)
        x2, _ = around(k, 0.5)
        cv.shape(sd_circle(x2, s_px - edge, 0.012), c(246, 220, 156), amp=0.006, bevel=0.01, where=Z_WALL, base=0.012)
    x3, _ = around(36)
    cv.shape(sd_leaf(*rot(x3, s_px - RIM_MID, 0.7), 0.026, 0.008), c(168, 82, 42), amp=-0.004, bevel=0.008, ink=0.002, where=Z_RIM)
    cv.groove(FR - 0.19, 0.008, 0.004, dark=0.2, where=FLOOR)
    return finish(cv)

def bowl_wetland():
    """Blue glazed pot ringed with lily pads, rippled water-blue inside."""
    cv = bowl_base(c(24, 74, 92), c(40, 124, 142), c(66, 124, 44), c(176, 220, 222), c(184, 226, 228))
    for j, base_s in enumerate((S[5] + 0.02, S[5] + 0.085)):
        wave = s_px - (base_s + 0.018 * np.sin(2 * PI * U * 12 + j * PI))
        cv.shape(np.abs(wave) - 0.013, c(110, 196, 206), amp=0.008, bevel=0.012, ink=0.003, where=Z_WALL, base=0.0)
    both = Z_RIM | Z_WALL
    for off, s_mid, col, base in ((0.0, RIM_MID - 0.008, c(86, 150, 46), 0.006), (0.5, RIM_MID + 0.012, c(122, 184, 56), 0.012)):
        x, _ = around(11, off)
        y = s_px - s_mid
        d = np.hypot(x * 0.92, y * 1.12) - 0.082
        notch = (np.abs(x) < (y - 0.005) * 0.42) & (y > 0)
        d = np.where(notch, np.abs(d) + 0.002, d)
        cv.shape(d, col, amp=0.011, bevel=0.03, ink=0.004, shade=0.22, where=both, base=base)
        for a in (-2.4, -1.75, -1.15, -0.55, 3.6, 0.35, -0.05):
            xr, yr = rot(x, y, a)
            cv.groove(np.where((xr > 0.008) & (d < -0.01), yr, 1.0), 0.003, 0.003, dark=0.2, where=both)
    x, _ = around(3, 0.5)                                       # three water-lily buds on the rim
    for a in (-0.6, 0.0, 0.6):
        xr, yr = rot(x, s_px - (RIM_MID - 0.02), a)
        cv.shape(sd_leaf(yr - 0.022, xr, 0.034, 0.017), c(236, 108, 164), amp=0.012, bevel=0.015, where=both, base=0.016)
    ripple = np.abs(((np.hypot(FX - 0.03, FY + 0.02) / 0.06) % 1.0) - 0.5) * 0.06
    cv.shape(ripple - 0.006, c(222, 246, 246), amp=0.004, bevel=0.006, ink=0, shade=0.05, where=FLOOR, base=0.0)
    return finish(cv)

def bowl_desert():
    """Sandstone with carved suns and a turquoise glazed rim."""
    cv = bowl_base(c(160, 104, 58), c(222, 170, 104), c(40, 168, 164), c(240, 208, 148), c(244, 214, 156))
    speck = noise(U, s_px / S_TOTAL, 180, 40, 71) - 0.5
    cv.rgb[Z_WALL | Z_FOOT] *= (1 + 0.22 * speck)[Z_WALL | Z_FOOT][:, None]
    cv.h[Z_WALL] = (0.003 * speck)[Z_WALL]
    x, _ = around(6)
    y = s_px - WALL_MID
    cv.shape(sd_star(x, y, 12, 0.082, 0.052), c(236, 132, 54), amp=-0.008, bevel=0.012, where=Z_WALL)
    cv.shape(sd_circle(x, y, 0.040), c(250, 196, 82), amp=0.012, bevel=0.03, where=Z_WALL, base=-0.004)
    x2, _ = around(6, 0.5)
    for dy in (-0.045, 0.0, 0.045):
        zig = (y - dy) - (np.abs((x2 / 0.045) % 2.0 - 1.0) - 0.5) * 0.028
        cv.shape(np.maximum(np.abs(zig) - 0.007, np.abs(x2) - 0.07), c(168, 90, 46), amp=-0.005, bevel=0.007, ink=0.002, where=Z_WALL)
    x3, _ = around(24)
    cv.shape(np.abs(x3) / 0.9 + np.abs(s_px - RIM_MID) / 1.3 - 0.022, c(246, 226, 168), amp=0.007, bevel=0.01, ink=0.003, where=Z_RIM, base=0.0)
    cv.groove(FR - 0.19, 0.007, 0.004, dark=0.18, where=FLOOR)
    cv.shape(sd_star(FX, FY, 12, 0.085, 0.056), c(232, 186, 118), amp=-0.004, bevel=0.01, ink=0.003, where=FLOOR)
    return finish(cv)

def bowl_fantasy():
    """Lavender pearl with gold trim and set gems."""
    cv = bowl_base(c(190, 140, 54), c(168, 142, 206), c(238, 192, 72), c(226, 194, 232), c(232, 202, 236))
    pearl = noise(U + 0.1 * noise(U, s_px / S_TOTAL, 6, 3, 81), s_px / S_TOTAL, 14, 6, 82) - 0.5
    cv.rgb[Z_WALL | Z_IN] *= (1 + 0.24 * pearl)[Z_WALL | Z_IN][:, None]
    for j, sgn in enumerate((1, -1)):
        scroll = (s_px - WALL_MID) - sgn * 0.055 * np.sin(2 * PI * U * 6)
        cv.shape(np.abs(scroll) - 0.008, c(244, 204, 90), amp=0.008, bevel=0.008, ink=0.003, where=Z_WALL, base=0.0)
    for off, colour, size in ((0.0, c(70, 206, 214), 0.052), (0.5, c(240, 104, 176), 0.036)):
        x, _ = around(6, off + 0.25)
        y = s_px - WALL_MID
        cv.shape(np.hypot(x, y) - (size + 0.018), c(240, 196, 76), amp=0.01, bevel=0.014, where=Z_WALL, base=0.0)
        diamond = (np.abs(x) + np.abs(y) * 0.8) - size
        cv.shape(diamond, colour, amp=0.016, bevel=size, ink=0.004, shade=0.35, where=Z_WALL, base=0.01)
        cv.shape(np.hypot(x + size * 0.25, y - size * 0.3) - size * 0.16, c(255, 250, 255), ink=0, where=Z_WALL)
    x, _ = around(30)
    cv.shape(sd_circle(x, s_px - RIM_MID, 0.018), c(252, 224, 128), amp=0.01, bevel=0.018, ink=0.003, where=Z_RIM, base=0.0)
    cv.shape(sd_star(FX, FY, 5, 0.09, 0.042), c(250, 214, 110), amp=0.005, bevel=0.015, ink=0.004, where=FLOOR)
    for k in range(5):
        a = PI / 2 + (k + 0.5) * 2 * PI / 5
        cv.shape(sd_star(FX - 0.17 * math.cos(a), FY - 0.17 * math.sin(a), 4, 0.026, 0.008), c(255, 246, 255), ink=0, where=FLOOR)
    return finish(cv)

# ---------------------------------------------------------------- meshes
def export(obj, path):
    bpy.ops.object.select_all(action='DESELECT'); obj.select_set(True); bpy.context.view_layer.objects.active = obj
    bpy.ops.export_scene.fbx(filepath=path, use_selection=True, axis_forward='-Z', axis_up='Y', bake_space_transform=True,
                             path_mode='STRIP', embed_textures=False, add_leaf_bones=False, mesh_smooth_type='OFF')

def new_object(name, verts, faces, uvs):
    me = bpy.data.meshes.new(name)
    me.from_pydata(verts, [], faces); me.update()
    layer = me.uv_layers.new(name='UVMap')
    loop = 0
    for face_uv in uvs:
        for uv in face_uv:
            layer.data[loop].uv = uv; loop += 1
    for p in me.polygons: p.use_smooth = True
    ob = bpy.data.objects.new(name, me); bpy.context.scene.collection.objects.link(ob)
    return ob

def make_ball(divs=8):
    verts, faces, uvs, normals = [], [], [], []
    for n in ((1, 0, 0), (-1, 0, 0), (0, 1, 0), (0, -1, 0), (0, 0, 1), (0, 0, -1)):
        n = np.array(n, float)
        t = np.array((-n[1], n[0], 0.0)) if abs(n[2]) < 0.5 else np.array((1.0, 0, 0))
        b = np.cross(n, t)
        start = len(verts)
        for j in range(divs + 1):
            for i in range(divs + 1):
                a = math.tan((i / divs * 2 - 1) * PI / 4); e = math.tan((j / divs * 2 - 1) * PI / 4)
                p = n + a * t + e * b; p /= np.linalg.norm(p)
                verts.append(tuple(p * 0.5)); normals.append(tuple(p))
        for j in range(divs):
            for i in range(divs):
                q = [(i, j), (i + 1, j), (i + 1, j + 1), (i, j + 1)]
                faces.append([start + y * (divs + 1) + x for x, y in q])
                uvs.append([(x / divs, y / divs) for x, y in q])
    ob = new_object('ToyBall', verts, faces, uvs)
    ob.data.normals_split_custom_set_from_vertices(normals)      # one smooth sphere: no creases (or outline gaps) at face joins
    return ob

def make_bowl():
    verts, faces, uvs, rings = [(0, 0, PROFILE[0][1])], [], [], {}
    for i in range(1, len(PROFILE) - 1):
        rings[i] = []
        for j in range(SEGMENTS):
            a = -PI / 2 + 2 * PI * j / SEGMENTS                  # seam at -Y, the side the game camera doesn't see
            rings[i].append(len(verts))
            verts.append((PROFILE[i][0] * math.cos(a), PROFILE[i][0] * math.sin(a), PROFILE[i][1]))
    top = len(verts); verts.append((0, 0, PROFILE[-1][1]))

    def disc_uv(v, centre, uvr, radius, flip=1):
        x, y, _ = verts[v]
        return (centre[0] + flip * x / radius * uvr, centre[1] + y / radius * uvr)

    for j in range(SEGMENTS):
        k = (j + 1) % SEGMENTS
        face = [0, rings[1][k], rings[1][j]]
        faces.append(face); uvs.append([disc_uv(v, UNDER_C, UNDER_UVR, PROFILE[1][0], -1) for v in face])
        for i in range(1, len(PROFILE) - 2):
            face = [rings[i][j], rings[i][k], rings[i + 1][k], rings[i + 1][j]]
            faces.append(face)
            if i < I_STRIP1:
                v0, v1 = S[i] / S_TOTAL * STRIP_V, S[i + 1] / S_TOTAL * STRIP_V
                u0, u1 = j / SEGMENTS, (j + 1) / SEGMENTS
                uvs.append([(u0, v0), (u1, v0), (u1, v1), (u0, v1)])
            else:
                uvs.append([disc_uv(v, FLOOR_C, FLOOR_UVR, FLOOR_R) for v in face])
        face = [rings[len(PROFILE) - 2][j], rings[len(PROFILE) - 2][k], top]
        faces.append(face); uvs.append([disc_uv(v, FLOOR_C, FLOOR_UVR, FLOOR_R) for v in face])
    ob = new_object('FoodBowl', verts, faces, uvs)
    ob.data.set_sharp_from_angle(angle=math.radians(55))
    return ob

# ---------------------------------------------------------------- build
if __name__ == '__main__':   # build_care_props.py imports the painting helpers above
    bpy.ops.wm.read_factory_settings(use_empty=True)
    export(make_ball(), os.path.join(OUT, 'Props', 'ToyBall.fbx'))
    export(make_bowl(), os.path.join(OUT, 'Props', 'FoodBowl.fbx'))

    TOYS = {'Farm': toy_farm, 'Jungle': toy_jungle, 'Savanna': toy_savanna, 'Fantasy': toy_fantasy}
    BOWLS = {'Farm': bowl_farm, 'Woodland': bowl_woodland, 'Jungle': bowl_jungle, 'Savanna': bowl_savanna,
             'Wetland': bowl_wetland, 'Desert': bowl_desert, 'Fantasy': bowl_fantasy}

    for t, paint in TOYS.items():
        cv = paint()
        save_png(os.path.join(OUT, 'Habitats', t, f'{t}_Toy_BaseColor.png'), cv.rgb)
        save_png(os.path.join(OUT, 'Habitats', t, f'{t}_Toy_Normal.png'), normal_map(cv.h, BALL_L, BALL_L), noncolor=True)
        print('TOY', t)

    floor_len = FLOOR_R / FLOOR_UVR
    du = np.where(V < STRIP_V + 0.02, CIRC, floor_len)
    dv = np.where(V < STRIP_V + 0.02, S_TOTAL / STRIP_V, floor_len)
    for t, paint in BOWLS.items():
        cv = paint()
        save_png(os.path.join(OUT, 'Habitats', t, f'{t}_FoodBowl_BaseColor.png'), cv.rgb)
        nm = normal_map(cv.h, du, dv)
        nm[np.abs(V - (STRIP_V + 0.02)) < 0.01] = (0.5, 0.5, 1.0)      # no false edge between the strip and the discs
        save_png(os.path.join(OUT, 'Habitats', t, f'{t}_FoodBowl_Normal.png'), nm, noncolor=True)
        print('BOWL', t)
    print('DONE')
