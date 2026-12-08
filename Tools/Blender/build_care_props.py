"""Hand-modelled care props that image-to-3D generation got wrong, plus their textures.

blender -b -P build_care_props.py -- <Assets/_Game/Models folder>

Writes, under Habitats/<Type>/ (FBX + _BaseColor.png + _Normal.png, replacing the generated models):
  Farm_PetTool      wooden brush with a rope-wrapped handle, bristles on ONE side
  Fantasy_PetTool   gold star brush with sparkly bristles on ONE side
  Wetland_PetTool   sponge with pores and a lily pad (no modelled bubbles -- the game adds bubble particles)
  Desert_Toy        tumbleweed
Safe to re-run. Pet tools: handle along +X, bristles / underside facing -Z, longest side 0.5.
"""
import bpy, bmesh, sys, os, math
import numpy as np

sys.dont_write_bytecode = True
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import build_shared_props as sp
from build_shared_props import Canvas, c, noise, smooth, clamp01, sd_circle, sd_star, rot, save_png, normal_map, U, V, N, PI

OUT = sys.argv[sys.argv.index('--') + 1]
rng = np.random.default_rng(23)


# ---------------------------------------------------------------- mesh helpers
class Mesh:
    def __init__(self): self.verts, self.faces, self.uvs = [], [], []

    def part(self, verts, faces, uvs):
        """One closed piece: faces index into verts; uvs is one (u,v) per face corner."""
        base = len(self.verts)
        self.verts += [tuple(map(float, v)) for v in verts]
        self.faces += [[base + i for i in f] for f in faces]
        self.uvs += uvs

    def build(self, name, path, sharp=45, length=None, centre=True):
        v = np.array(self.verts)
        if centre:
            lo, hi = v.min(0), v.max(0)
            v -= (lo + hi) / 2
            if length: v *= length / (hi - lo).max()
        me = bpy.data.meshes.new(name)
        me.from_pydata(v.tolist(), [], self.faces); me.update()
        layer = me.uv_layers.new(name='UVMap')
        loop = 0
        for face_uv in self.uvs:
            for uv in face_uv:
                layer.data[loop].uv = uv; loop += 1
        bm = bmesh.new(); bm.from_mesh(me)
        bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
        bm.to_mesh(me); bm.free()
        for p in me.polygons: p.use_smooth = True
        me.set_sharp_from_angle(angle=math.radians(sharp))
        ob = bpy.data.objects.new(name, me); bpy.context.scene.collection.objects.link(ob)
        bpy.ops.object.select_all(action='DESELECT'); ob.select_set(True); bpy.context.view_layer.objects.active = ob
        sp.export(ob, path)
        print('MESH', name, 'tris', sum(len(p.vertices) - 2 for p in me.polygons), 'size', np.ptp(v, axis=0).round(3))
        bpy.data.objects.remove(ob)


def in_region(region, a, b):
    u0, v0, u1, v1 = region
    return (u0 + (u1 - u0) * a, v0 + (v1 - v0) * b)


def loft(mesh, rings, ring_uv, cap_start=None, cap_end=None):
    """Join consecutive closed rings (equal point counts). ring_uv(i, t) -> uv of ring i at fraction t around.
    cap_*: (centre point, uv function of a point) closes that end with a fan."""
    n = len(rings[0])
    verts = [p for r in rings for p in r]
    faces, uvs = [], []
    for i in range(len(rings) - 1):
        for j in range(n):
            k = (j + 1) % n
            faces.append([i * n + j, i * n + k, (i + 1) * n + k, (i + 1) * n + j])
            uvs.append([ring_uv(i, j / n), ring_uv(i, (j + 1) / n), ring_uv(i + 1, (j + 1) / n), ring_uv(i + 1, j / n)])
    for cap, ring in ((cap_start, 0), (cap_end, len(rings) - 1)):
        if cap is None: continue
        centre, uv_of = cap
        ci = len(verts); verts.append(centre)
        for j in range(n):
            k = (j + 1) % n
            faces.append([ring * n + j, ring * n + k, ci])
            uvs.append([uv_of(verts[ring * n + j]), uv_of(verts[ring * n + k]), uv_of(centre)])
    mesh.part(verts, faces, uvs)


def ellipse(cx, a, b, z, n, jr=None, jz=None):
    out = []
    for j in range(n):
        t = 2 * PI * j / n
        s = 1.0 if jr is None else jr[j]
        out.append((cx + a * s * math.cos(t), b * s * math.sin(t), z if jz is None else z + jz[j]))
    return out


# ---------------------------------------------------------------- brushes
BR_SIDE = (0.0, 0.0, 1.0, 0.24)
BR_FACE = (0.0, 0.26, 0.36, 0.62)
BACK = (0.38, 0.26, 0.74, 0.62)
BACK_SIDE = (0.0, 0.64, 0.74, 0.72)
STAR_A = (0.76, 0.26, 0.98, 0.48)
STAR_B = (0.76, 0.50, 0.98, 0.72)
HANDLE = (0.0, 0.74, 1.0, 0.88)
ROPE = (0.0, 0.90, 1.0, 0.98)

HEAD_X, HEAD_A, HEAD_B = -0.09, 0.150, 0.108
HAIR_A, HAIR_B, HAIR_DEPTH = 0.132, 0.093, 0.092


def planar(region, cx, a, b):
    return lambda p: in_region(region, 0.5 + 0.5 * (p[0] - cx) / a, 0.5 + 0.5 * p[1] / b)


def brush_head(mesh):
    n = 28
    back_uv = planar(BACK, HEAD_X, HEAD_A, HEAD_B)
    side = [ellipse(HEAD_X, HEAD_A * s, HEAD_B * s, z, n) for s, z in ((0.90, 0.0), (1.0, 0.012), (1.0, 0.032))]
    loft(mesh, side, lambda i, t: in_region(BACK_SIDE, t, i / 2), cap_start=((HEAD_X, 0, 0.0), back_uv))
    top = [ellipse(HEAD_X, HEAD_A * s, HEAD_B * s, z, n) for s, z in ((1.0, 0.032), (0.93, 0.046), (0.68, 0.054))]
    loft(mesh, top, lambda i, t: back_uv(top[i][int(round(t * n)) % n]), cap_end=((HEAD_X, 0, 0.056), back_uv))


def bristles(mesh):
    """A single tuft block under the head, flaring a little, with a ragged bottom edge."""
    n = 44
    zig = np.where(np.arange(n) % 2 == 0, 0.010, -0.006) + rng.uniform(-0.004, 0.004, n)
    flare = 1.07 + rng.uniform(-0.025, 0.025, n) + np.where(np.arange(n) % 2 == 0, -0.015, 0.02)
    rings = [ellipse(HEAD_X, HAIR_A, HAIR_B, 0.004, n),
             ellipse(HEAD_X, HAIR_A * 1.03, HAIR_B * 1.03, -HAIR_DEPTH * 0.45, n),
             ellipse(HEAD_X, HAIR_A, HAIR_B, -HAIR_DEPTH * 0.92, n, jr=flare, jz=zig)]
    face_uv = planar(BR_FACE, HEAD_X, HAIR_A * 1.12, HAIR_B * 1.12)
    loft(mesh, rings, lambda i, t: in_region(BR_SIDE, t, (1.0, 0.55, 0.05)[i]))
    cap = [rings[2]]
    for s, z in ((0.70, -1.0), (0.38, -1.05)):
        cap.append(ellipse(HEAD_X, HAIR_A * s, HAIR_B * s, z * HAIR_DEPTH, n, jz=rng.uniform(-0.006, 0.006, n)))
    loft(mesh, cap, lambda i, t: face_uv(cap[i][int(round(t * n)) % n]), cap_end=((HEAD_X, 0, -HAIR_DEPTH * 1.06), face_uv))


def handle(mesh, stations, z0=0.024):
    n = 14
    x0, x1 = stations[0][0], stations[-1][0]
    rings = [[(x, w * math.cos(2 * PI * j / n), z0 + h * math.sin(2 * PI * j / n)) for j in range(n)] for x, w, h in stations]
    uv = lambda p: in_region(HANDLE, (p[0] - x0) / (x1 - x0), 0.5)
    loft(mesh, rings, lambda i, t: in_region(HANDLE, (stations[i][0] - x0) / (x1 - x0), t),
         cap_start=((x0 - 0.004, 0, z0), uv), cap_end=((x1 + 0.006, 0, z0), uv))


def torus(mesh, x, ry, rz, tube, z0=0.024, region=ROPE, n=18, m=8):
    verts = []
    for i in range(n):
        a = 2 * PI * i / n
        for j in range(m):
            b = 2 * PI * j / m
            verts.append((x + tube * math.sin(b), (ry + tube * math.cos(b)) * math.cos(a), z0 + (rz + tube * math.cos(b)) * math.sin(a)))
    faces, uvs = [], []
    for i in range(n):
        for j in range(m):
            k, l = (i + 1) % n, (j + 1) % m
            faces.append([i * m + j, k * m + j, k * m + l, i * m + l])
            uvs.append([in_region(region, i / n, j / m), in_region(region, (i + 1) / n, j / m),
                        in_region(region, (i + 1) / n, (j + 1) / m), in_region(region, i / n, (j + 1) / m)])
    mesh.part(verts, faces, uvs)


def star(mesh, cx, cz, r_out, r_in, edge, dome, region, phase=PI):
    """A chunky faceted five-point star lying flat (facing up)."""
    pts = []
    for i in range(10):
        a = phase + i * PI / 5
        r = r_out if i % 2 == 0 else r_in
        pts.append((cx + r * math.cos(a), r * math.sin(a)))
    verts = [(x, y, cz + edge) for x, y in pts] + [(x, y, cz - edge) for x, y in pts] + [(cx, 0, cz + dome), (cx, 0, cz - dome)]
    uv = lambda v: in_region(region, 0.5 + 0.48 * (v[0] - cx) / r_out, 0.5 + 0.48 * v[1] / r_out)
    faces = []
    for i in range(10):
        j = (i + 1) % 10
        faces += [[20, i, j], [21, 10 + j, 10 + i], [i, 10 + i, 10 + j, j]]
    mesh.part(verts, faces, [[uv(verts[k]) for k in f] for f in faces])


def region_mask(region, pad=0.008):
    u0, v0, u1, v1 = region
    return (U >= u0 - pad) & (U < u1 + pad) & (V >= v0 - pad) & (V < v1 + pad)


def local(region):
    u0, v0, u1, v1 = region
    return (U - u0) / (u1 - u0), (V - v0) / (v1 - v0)


def wood_grain(cv, region, base, across_freq, along_freq, seed):
    m = region_mask(region)
    a, b = local(region)
    wob = noise(a, b, 6, 6, seed + 1) * 0.06
    g = noise(a, b + wob, along_freq, across_freq, seed)
    lines = smooth(0.62, 0.8, g)
    cv.fill(m, np.broadcast_to(base, cv.rgb.shape))
    cv.rgb[m] *= (0.92 + 0.2 * noise(a, b, 4, 9, seed + 2) - 0.28 * lines)[m][:, None]
    cv.h[m] = (-0.004 * lines)[m]


def star_paint(cv, region, light, dark):
    m = region_mask(region, 0.012)
    a, b = local(region)
    x, y = a - 0.5, b - 0.5
    ang = np.arctan2(y, x)
    facet = ((ang - PI) / (PI / 5)) % 2.0 < 1.0          # alternate light/shaded halves of each point
    cv.fill(m, np.where(facet[..., None], light[None, None], dark[None, None]))
    glow = smooth(0.35, 0.0, np.hypot(x, y))
    cv.rgb[m] = (cv.rgb + (1 - cv.rgb) * (0.55 * glow)[..., None])[m]


def paint_farm_brush():
    cv = Canvas(c(176, 108, 46))
    wood_grain(cv, BACK, c(190, 118, 50), 22, 5, 101)
    wood_grain(cv, BACK_SIDE, c(150, 86, 38), 5, 12, 111)
    wood_grain(cv, HANDLE, c(214, 148, 66), 14, 5, 121)
    a, b = local(BACK)
    ring = (np.hypot(a - 0.5, b - 0.5) - 0.36) * 0.28
    cv.groove(ring, 0.006, 0.006, dark=0.3, where=region_mask(BACK))
    # straw bristles: long vertical fibres on the sides ...
    m = region_mask(BR_SIDE)
    a, b = local(BR_SIDE)
    fibre = noise(a + 0.004 * noise(a, b, 30, 4, 5), b, 150, 3, 6)
    clump = noise(a, b, 28, 2, 7)
    cv.fill(m, np.broadcast_to(c(228, 178, 84), cv.rgb.shape))
    cv.rgb[m] *= (0.72 + 0.42 * fibre + 0.18 * clump + 0.14 * (1 - b))[m][:, None]
    cv.h[m] = (0.009 * fibre + 0.006 * clump)[m]
    # ... and cut ends on the face
    m = region_mask(BR_FACE)
    a, b = local(BR_FACE)
    cv.fill(m, np.broadcast_to(c(244, 200, 102), cv.rgb.shape))
    tips = noise(a, b, 44, 44, 8)
    cv.rgb[m] *= (0.78 + 0.4 * tips)[m][:, None]
    cv.h[m] = (0.01 * tips)[m]
    # twisted rope
    m = region_mask(ROPE)
    a, b = local(ROPE)
    twist = np.abs(((a * 22 + b * 2) % 1.0) - 0.5) * 2
    cv.fill(m, np.broadcast_to(c(222, 186, 126), cv.rgb.shape))
    cv.rgb[m] *= (0.66 + 0.45 * twist ** 0.6)[m][:, None]
    cv.h[m] = (0.007 * twist ** 0.6)[m]
    return cv


def sparkles(cv, region, count, seed):
    r = np.random.default_rng(seed)
    a, b = local(region)
    m = region_mask(region, 0.0)
    u0, v0, u1, v1 = region
    for _ in range(count):
        x, y = r.random(), r.random()
        s = r.uniform(0.004, 0.012)
        d = sd_star((U - (u0 + (u1 - u0) * x)), (V - (v0 + (v1 - v0) * y)), 4, s, s * 0.22)
        cv.rgb[(d < 0) & m] = c(255, 248, 255)


def paint_fantasy_brush():
    cv = Canvas(c(236, 186, 68))
    for region, base, seed in ((BACK, c(244, 194, 72), 201), (BACK_SIDE, c(206, 146, 52), 211), (HANDLE, c(246, 198, 76), 221), (ROPE, c(250, 212, 100), 231)):
        m = region_mask(region)
        a, b = local(region)
        sheen = noise(a, b, 3, 7, seed)
        cv.fill(m, np.broadcast_to(base, cv.rgb.shape))
        cv.rgb[m] *= (0.9 + 0.24 * sheen)[m][:, None]
    a, b = local(BACK)
    cv.groove((np.hypot(a - 0.5, b - 0.5) - 0.37) * 0.28, 0.006, 0.006, dark=0.25, where=region_mask(BACK))
    a, b = local(HANDLE)
    shine = region_mask(HANDLE) & (np.abs(b - 0.3) < 0.045) & (a > 0.08) & (a < 0.85)
    cv.rgb[shine] = cv.rgb[shine] * 0.35 + c(255, 246, 205) * 0.65
    for region, face in ((BR_SIDE, False), (BR_FACE, True)):
        m = region_mask(region)
        a, b = local(region)
        t = smooth(0.15, 0.85, b if face else 1 - b)       # pink at the tips, purple toward the root / one side
        col = c(160, 100, 222)[None, None] * (1 - t[..., None]) + c(246, 134, 206)[None, None] * t[..., None]
        cv.fill(m, col)
        tex = noise(a, b, 44, 44, 241) if face else noise(a, b, 150, 3, 242)
        cv.rgb[m] *= (0.86 + 0.28 * tex)[m][:, None]
        cv.h[m] = (0.008 * tex)[m]
        if face:
            glow = smooth(0.32, 0.0, np.hypot(a - 0.4, b - 0.65))
            cv.rgb[m] = (cv.rgb + (c(255, 236, 190) - cv.rgb) * (0.7 * glow)[..., None])[m]
    sparkles(cv, BR_SIDE, 60, 3)
    sparkles(cv, BR_FACE, 26, 4)
    star_paint(cv, STAR_A, c(255, 220, 108), c(232, 168, 52))
    star_paint(cv, STAR_B, c(196, 250, 250), c(104, 206, 226))
    return cv


def farm_brush():
    m = Mesh()
    brush_head(m)
    bristles(m)
    handle(m, [(0.035, 0.050, 0.020), (0.062, 0.031, 0.019), (0.092, 0.027, 0.018), (0.13, 0.031, 0.021),
               (0.17, 0.042, 0.025), (0.213, 0.046, 0.027), (0.24, 0.037, 0.022), (0.253, 0.017, 0.011)])
    for x in (0.072, 0.093):
        torus(m, x, 0.0275, 0.0185, 0.011)
    return m


def fantasy_brush():
    m = Mesh()
    brush_head(m)
    bristles(m)
    handle(m, [(0.035, 0.046, 0.020), (0.065, 0.024, 0.018), (0.10, 0.027, 0.019), (0.14, 0.039, 0.024),
               (0.18, 0.033, 0.022), (0.215, 0.021, 0.017)])
    torus(m, 0.062, 0.025, 0.019, 0.008)
    star(m, 0.258, 0.024, 0.062, 0.030, 0.010, 0.032, STAR_A)
    star(m, HEAD_X - HEAD_A - 0.006, 0.046, 0.068, 0.031, 0.009, 0.032, STAR_B, phase=PI * 0.93)
    return m


# ---------------------------------------------------------------- sponge
CUBE_FACES = ((1, 0, 0), (-1, 0, 0), (0, 1, 0), (0, -1, 0), (0, 0, 1), (0, 0, -1))
SPONGE_TILE = [(i % 3 / 3, i // 3 / 3, i % 3 / 3 + 1 / 3, i // 3 / 3 + 1 / 3) for i in range(6)]
PAD = (0.0, 0.68, 0.32, 1.0)


def cube_dir(face, a, e):
    """Unit direction for cube face `face` at (a, e) in 0..1; works on arrays."""
    n = np.array(CUBE_FACES[face], float)
    t = np.array((-n[1], n[0], 0.0)) if abs(n[2]) < 0.5 else np.array((1.0, 0, 0))
    b = np.cross(n, t)
    a = np.tan((np.asarray(a, float) * 2 - 1) * PI / 4); e = np.tan((np.asarray(e, float) * 2 - 1) * PI / 4)
    p = n + a[..., None] * t + e[..., None] * b
    return p / np.linalg.norm(p, axis=-1, keepdims=True)


def sponge_surface(d):
    """Direction -> point on the sponge: a rounded block with a slight waist and a lumpy outline."""
    s = np.sign(d) * np.abs(d) ** np.array((0.72, 0.72, 0.58))
    p = s * np.array((0.250, 0.172, 0.112))
    p[..., 1] *= 1 - 0.24 * np.exp(-((p[..., 0] - 0.015) / 0.07) ** 2)
    p[..., 2] *= 1 - 0.08 * np.exp(-((p[..., 0] - 0.015) / 0.07) ** 2)
    lump = (np.sin(d[..., 0] * 11 + d[..., 1] * 5) * np.sin(d[..., 1] * 12 + d[..., 2] * 7) * np.sin(d[..., 2] * 9 + d[..., 0] * 8 + 1))
    return p * (1 + 0.085 * lump)[..., None]


def sponge():
    m = Mesh()
    divs = 10
    for f in range(6):
        g = np.linspace(0, 1, divs + 1)
        aa, ee = np.meshgrid(g, g, indexing='xy')
        verts = sponge_surface(cube_dir(f, aa, ee)).reshape(-1, 3)
        faces, uvs = [], []
        for j in range(divs):
            for i in range(divs):
                q = [(i, j), (i + 1, j), (i + 1, j + 1), (i, j + 1)]
                faces.append([y * (divs + 1) + x for x, y in q])
                uvs.append([in_region(SPONGE_TILE[f], 0.01 + 0.98 * x / divs, 0.01 + 0.98 * y / divs) for x, y in q])
        m.part(verts, faces, uvs)
    # lily pad resting on top: a thin disc with a wedge notch
    cx, cy, rad, n = -0.065, 0.012, 0.105, 24
    notch = math.radians(48)
    start = math.radians(115) + notch / 2
    angles = [start + (2 * PI - notch) * i / n for i in range(n + 1)]
    top_z = float(sponge_surface(cube_dir(4, 0.5 + 0.5 * cx / 0.25, 0.5))[2])
    rim = [(cx + rad * math.cos(a), cy + rad * math.sin(a) * 0.92) for a in angles]
    pts = [(x, y, top_z + 0.022) for x, y in rim] + [(x, y, top_z + 0.006) for x, y in rim] + [(cx, cy, top_z + 0.030), (cx, cy, top_z + 0.004)]
    k = n + 1
    uv = lambda v: in_region(PAD, 0.5 + 0.47 * (v[0] - cx) / rad, 0.5 + 0.47 * (v[1] - cy) / rad)
    faces = []
    for i in range(n):
        faces += [[2 * k, i, i + 1], [2 * k + 1, k + i + 1, k + i], [i, k + i, k + i + 1, i + 1]]
    for i in (0, n):                                        # the two straight edges of the notch
        faces.append([2 * k, i, k + i, 2 * k + 1])
    m.part(pts, faces, [[uv(pts[v]) for v in f] for f in faces])
    return m


def paint_sponge():
    """Painted in 3D (each texel knows its point on the sponge) so pores stay round and cross face joins."""
    pos = np.zeros((N, N, 3), np.float32)
    mask = np.zeros((N, N), bool)
    for f, tile in enumerate(SPONGE_TILE):
        m = (U >= tile[0]) & (U < tile[2]) & (V >= tile[1]) & (V < tile[3])
        a, e = local(tile)
        pos[m] = sponge_surface(cube_dir(f, np.clip((a[m] - 0.01) / 0.98, 0, 1), np.clip((e[m] - 0.01) / 0.98, 0, 1)))
        mask |= m
    # pores: well spread points on the surface, a few big ones then many small
    cloud = sponge_surface(np.concatenate([cube_dir(f, rng.random(500), rng.random(500)) for f in range(6)]))
    pores = []
    for radius, count in ((0.030, 16), (0.019, 34), (0.009, 80)):
        added = 0
        for p in cloud[rng.permutation(len(cloud))]:
            if all(np.linalg.norm(p - q) > radius + r + 0.012 for q, r in pores):
                pores.append((p, radius * rng.uniform(0.8, 1.15))); added += 1
                if added == count: break
    cv = Canvas(c(112, 190, 192))
    t = smooth(-0.03, 0.07, pos[..., 2])
    col = c(70, 142, 160)[None, None] * (1 - t[..., None]) + c(128, 204, 200)[None, None] * t[..., None]
    cv.fill(mask, col)
    mottled = noise(U, V, 34, 34, 301) - 0.5
    fine = noise(U, V, 90, 90, 302) - 0.5
    cv.rgb[mask] *= (1 + 0.14 * mottled + 0.09 * fine)[mask][:, None]
    cv.h[mask] = (0.004 * mottled + 0.0025 * fine)[mask]
    px = pos[mask]
    base = cv.rgb[mask]; height = cv.h[mask]
    for p, r in pores:
        d = np.linalg.norm(px - p, axis=1)
        hole = d < r
        inside = np.clip(1 - (d / r) ** 2, 0, 1)
        lower = px[:, 2] - p[2] < 0                          # lower half of a hole catches the light
        base[hole] = base[hole] * (0.60 + 0.16 * lower[hole])[:, None]
        height[hole] -= (0.55 * r * inside)[hole]
        lip = (d >= r) & (d < r * 1.28)
        base[lip] = np.clip(base[lip] * 1.13, 0, 1)
    cv.rgb[mask] = base; cv.h[mask] = height
    # lily pad
    m = region_mask(PAD, 0.0)
    a, e = local(PAD)
    x, y = a - 0.5, e - 0.5
    r = np.hypot(x, y)
    cv.fill(m, np.broadcast_to(c(104, 166, 50), cv.rgb.shape))
    cv.rgb[m] *= (1.1 - 0.45 * r + 0.12 * (noise(U, V, 30, 30, 303) - 0.5))[m][:, None]
    cv.h[m] = 0
    for k in range(9):
        xr, yr = rot(x, y, math.radians(115 + 40 * k + 20))
        vein = np.where((xr > 0.02) & (xr < 0.40), yr * 0.2, 1.0)
        cv.groove(vein, 0.0022, 0.003, dark=0.22, where=m)
    cv.rgb[m & (r > 0.43)] *= 0.62
    # physical size of one UV unit, from neighbouring texels (for the normal map)
    du = np.linalg.norm(np.gradient(pos, axis=1), axis=2) * N
    dv = np.linalg.norm(np.gradient(pos, axis=0), axis=2) * N
    du = np.where(mask, np.clip(du, 0.2, 3.0), 0.21 / (PAD[2] - PAD[0]))
    dv = np.where(mask, np.clip(dv, 0.2, 3.0), 0.21 / (PAD[3] - PAD[1]))
    return cv, du, dv


# ---------------------------------------------------------------- tumbleweed
CORE = (0.0, 0.0, 0.75, 0.75)
TWIG_TONES = 3


def tube(mesh, points, radii, region, sides=3):
    points = np.array(points)
    rings = []
    for i, p in enumerate(points):
        t = points[min(i + 1, len(points) - 1)] - points[max(i - 1, 0)]
        t /= np.linalg.norm(t)
        side = np.cross(t, (0.3, 0.5, 0.81)); side /= np.linalg.norm(side)
        up = np.cross(t, side)
        rings.append([tuple(p + radii[i] * (math.cos(2 * PI * j / sides) * side + math.sin(2 * PI * j / sides) * up)) for j in range(sides)])
    n = len(points) - 1
    uv = lambda q: in_region(region, 0.0, 0.5)
    loft(mesh, rings, lambda i, t: in_region(region, i / n, t), cap_start=(tuple(points[0]), uv), cap_end=(tuple(points[-1]), uv))


def unit(v): return v / np.linalg.norm(v)


def tumbleweed():
    m = Mesh()
    # dim tangled core, so the ball reads as dense in the middle and airy at the edge
    divs, radius = 6, 0.27
    for f in range(6):
        g = np.linspace(0, 1, divs + 1)
        aa, ee = np.meshgrid(g, g, indexing='xy')
        verts = (cube_dir(f, aa, ee) * radius).reshape(-1, 3)
        faces, uvs = [], []
        for j in range(divs):
            for i in range(divs):
                q = [(i, j), (i + 1, j), (i + 1, j + 1), (i, j + 1)]
                faces.append([y * (divs + 1) + x for x, y in q])
                uvs.append([in_region(CORE, x / divs, y / divs) for x, y in q])
        m.part(verts, faces, uvs)
    twigs = 44
    for k in range(twigs):
        # a wobbly arc round a randomly tilted circle
        z = 1 - 2 * (k + 0.5) / twigs
        a = k * 2.39996
        axis = np.array((math.sqrt(1 - z * z) * math.cos(a), math.sqrt(1 - z * z) * math.sin(a), z))
        e1 = unit(np.cross(axis, unit(rng.normal(size=3)))); e2 = np.cross(axis, e1)
        sweep = rng.uniform(1.7, 3.6); r0 = rng.uniform(0.33, 0.455); lift = rng.uniform(-0.09, 0.09)
        segs = 9
        pts = []
        for i in range(segs + 1):
            t = i / segs
            ang = sweep * t
            r = r0 + lift * (t - 0.5) * 2 + rng.uniform(-0.022, 0.022)
            pts.append(unit(math.cos(ang) * e1 + math.sin(ang) * e2 + axis * rng.uniform(-0.12, 0.12)) * r)
        thick = rng.uniform(0.020, 0.028)
        radii = [thick * (0.35 + 0.65 * math.sin(PI * (0.12 + 0.76 * i / segs))) for i in range(segs + 1)]
        tone = k % TWIG_TONES
        region = (tone / TWIG_TONES + 0.005, 0.78, (tone + 1) / TWIG_TONES - 0.005, 0.98)
        tube(m, pts, radii, region)
        if k % 2 == 0:                                       # a short spur poking out
            base = pts[rng.integers(2, segs - 1)]
            out = unit(unit(base) + 0.8 * unit(rng.normal(size=3)))
            if np.dot(out, unit(base)) < 0.3: out = unit(base)
            mid = base + out * 0.055 + rng.normal(size=3) * 0.015
            tip = unit(base + out * 0.13) * min(0.52, np.linalg.norm(base) + 0.11)
            tube(m, [base, mid, tip], [thick * 0.7, thick * 0.5, 0.006], region)
    return m


def paint_tumbleweed():
    cv = Canvas(c(92, 62, 36))
    core = region_mask(CORE, 0.0)
    a, b = local(CORE)
    cv.rgb[core] *= (0.8 + 0.45 * noise(a, b, 9, 9, 401))[core][:, None]
    cols = (c(150, 104, 58), c(184, 136, 78), c(122, 82, 46))
    r = np.random.default_rng(402)
    for i in range(70):                                       # painted twigs on the core
        x, y, ang = r.random(), r.random(), r.uniform(0, PI)
        xr, yr = rot(a - x, b - y, ang)
        bend = yr - r.uniform(-1.6, 1.6) * xr ** 2
        d = np.maximum(np.abs(bend) - 0.011, np.abs(xr) - r.uniform(0.1, 0.24))
        cv.shape(d * 0.6, cols[i % 3], amp=0.012, bevel=0.007, ink=0.002, shade=0.3, where=core, base=0.0)
    for tone, col in enumerate((c(200, 150, 84), c(230, 190, 120), c(166, 114, 62))):
        m = region_mask((tone / TWIG_TONES, 0.76, (tone + 1) / TWIG_TONES, 1.0), 0.0)
        grain = noise(U, V, 40, 90, 410 + tone)
        cv.fill(m, np.broadcast_to(col, cv.rgb.shape))
        cv.rgb[m] *= (0.82 + 0.36 * grain)[m][:, None]
        cv.h[m] = (0.004 * grain)[m]
    return cv


# ---------------------------------------------------------------- build
def write(folder, name, cv, du, dv):
    save_png(os.path.join(OUT, 'Habitats', folder, f'{name}_BaseColor.png'), cv.rgb)
    save_png(os.path.join(OUT, 'Habitats', folder, f'{name}_Normal.png'), normal_map(cv.h, du, dv), noncolor=True)


if __name__ == '__main__':
    bpy.ops.wm.read_factory_settings(use_empty=True)
    path = lambda folder, name: os.path.join(OUT, 'Habitats', folder, f'{name}.fbx')
    farm_brush().build('Farm_PetTool', path('Farm', 'Farm_PetTool'), length=0.5)
    write('Farm', 'Farm_PetTool', paint_farm_brush(), 0.7, 0.7)
    fantasy_brush().build('Fantasy_PetTool', path('Fantasy', 'Fantasy_PetTool'), sharp=38, length=0.54)
    write('Fantasy', 'Fantasy_PetTool', paint_fantasy_brush(), 0.7, 0.7)
    sponge().build('Wetland_PetTool', path('Wetland', 'Wetland_PetTool'), sharp=60, length=0.5)
    write('Wetland', 'Wetland_PetTool', *paint_sponge())
    tumbleweed().build('Desert_Toy', path('Desert', 'Desert_Toy'), sharp=50, centre=False)
    write('Desert', 'Desert_Toy', paint_tumbleweed(), 0.9, 0.9)
    print('DONE')
