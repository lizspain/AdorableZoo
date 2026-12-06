"""Rebuild a prop's UVs cleanly and re-bake its colour from the original Hyper3D model.

The existing low-poly FBX geometry is kept exactly (same size, pivot, triangles), so nothing in Unity moves; only the UV
layout and the base-colour texture change:

  1. open the already-processed low-poly .blend (geometry we ship today)
  2. import the original high-res Hyper3D .glb and auto-align it onto the low-poly (tries the 24 axis rotations,
     picks the best surface match -- no need to remember the original -Rot args)
  3. throw away the fragmented UVs and build fresh ones: a few big, near-flat charts (faces grouped by smoothed normal),
     each flattened by planar projection, split only where a chart would overlap itself, packed with generous gutters
  4. bake the high-res texture onto the new UVs (Cycles emission bake, selected-to-active)
  5. export FBX + BaseColor PNG (+ UV layout and before/after previews for checking)

blender -b -P rebake.py -- <raw.glb> <final.blend> <out_dir> <name> [tex_px=1024] [unused=66] [gutter=0.012] [overlap_tol=0.05]
"""
import sys, os, math
import bpy, bmesh
import numpy as np
from mathutils import Vector, Matrix
from mathutils.bvhtree import BVHTree

argv = sys.argv[sys.argv.index("--") + 1:]
raw, final_blend, out_dir, name = argv[:4]
tex_px = int(argv[4]) if len(argv) > 4 else 1024
angle = float(argv[5]) if len(argv) > 5 else 66.0
margin = float(argv[6]) if len(argv) > 6 else 0.02
os.makedirs(out_dir, exist_ok=True)


def mesh_objects():
    return [o for o in bpy.context.scene.objects if o.type == "MESH"]


def uv_island_count(obj, layer=None):
    """Connected faces whose shared edges also share UV coordinates = one island."""
    me = obj.data
    uvl = me.uv_layers[layer] if layer is not None else me.uv_layers.active
    if uvl is None:
        return 0
    bm = bmesh.new()
    bm.from_mesh(me)
    uv = bm.loops.layers.uv.get(uvl.name)
    parent = list(range(len(bm.faces)))

    def find(a):
        while parent[a] != a:
            parent[a] = parent[parent[a]]
            a = parent[a]
        return a

    for e in bm.edges:
        if len(e.link_faces) != 2:
            continue
        f1, f2 = e.link_faces
        same = True
        for v in e.verts:
            l1 = next(l for l in f1.loops if l.vert == v)
            l2 = next(l for l in f2.loops if l.vert == v)
            if (l1[uv].uv - l2[uv].uv).length > 1e-4:
                same = False
                break
        if same:
            parent[find(f1.index)] = find(f2.index)
    n = len({find(i) for i in range(len(bm.faces))})
    bm.free()
    return n


# ---- 1. the low-poly we ship today -----------------------------------------------------------------------------
bpy.ops.wm.open_mainfile(filepath=final_blend)
low = mesh_objects()[0]
old_islands = uv_island_count(low)
old_tris = sum(len(p.vertices) - 2 for p in low.data.polygons)
# keep the old texture around for a before/after preview
old_img = None
for m in low.data.materials:
    if m and m.use_nodes:
        for n in m.node_tree.nodes:
            if n.type == "TEX_IMAGE" and n.image:
                old_img = n.image
                break
# a untouched copy (old UVs + old material) for the before/after pictures
old_obj = low.copy()
old_obj.data = low.data.copy()
bpy.context.scene.collection.objects.link(old_obj)
old_obj.name = "OLD"

# ---- 2. the original high-res model, aligned onto it --------------------------------------------------------------
before = set(bpy.data.objects)
bpy.ops.import_scene.gltf(filepath=raw)
imported = [o for o in bpy.data.objects if o not in before]
hi_parts = [o for o in imported if o.type == "MESH"]
bpy.ops.object.select_all(action="DESELECT")
for o in hi_parts:
    o.parent = None
    o.select_set(True)
bpy.context.view_layer.objects.active = hi_parts[0]
bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
if len(hi_parts) > 1:
    bpy.ops.object.join()
high = bpy.context.view_layer.objects.active
for o in imported:
    if o is not high and o.name in bpy.data.objects:
        bpy.data.objects.remove(o, do_unlink=True)
high.name = "HIGH"


def verts_np(obj):
    n = len(obj.data.vertices)
    a = np.empty(n * 3, dtype=np.float64)
    obj.data.vertices.foreach_get("co", a)
    return a.reshape(n, 3)


lo_v = verts_np(low)
hi_v = verts_np(high)
lo_min, lo_max = lo_v.min(0), lo_v.max(0)
lo_dims = lo_max - lo_min
lo_center = (lo_min + lo_max) / 2

# BVH of the untouched high mesh; low points are mapped back into its space for each candidate rotation.
hi_bvh = BVHTree.FromObject(high, bpy.context.evaluated_depsgraph_get())


def cube_rotations():
    mats = set()
    base = []
    for ax in range(3):
        for k in range(4):
            r = Matrix.Rotation(math.radians(90 * k), 3, "XYZ"[ax])
            base.append(r)
    for a in base:
        for b in base:
            m = a @ b
            mats.add(tuple(round(x) for row in m for x in row))
    return [Matrix([m[0:3], m[3:6], m[6:9]]) for m in sorted(mats)]


best = None
sample = lo_v[:: max(1, len(lo_v) // 300)]
for R in cube_rotations():
    Rn = np.array(R)
    rv = hi_v @ Rn.T
    rmin, rmax = rv.min(0), rv.max(0)
    s = lo_dims.max() / (rmax - rmin).max()
    t = lo_center - s * (rmin + rmax) / 2
    total = 0.0
    for q in sample:
        h = Rn.T @ ((q - t) / s)  # low point -> high space
        loc, nrm, idx, dist = hi_bvh.find_nearest(Vector(h))
        total += (dist if dist is not None else 1e9) * s
    score = total / len(sample)
    if best is None or score < best[0]:
        best = (score, Rn, s, t)
score, Rn, s, t = best
M = Matrix.Translation(Vector(t)) @ Matrix.Scale(s, 4) @ Matrix(
    [[Rn[0][0], Rn[0][1], Rn[0][2], 0], [Rn[1][0], Rn[1][1], Rn[1][2], 0], [Rn[2][0], Rn[2][1], Rn[2][2], 0], [0, 0, 0, 1]])
high.data.transform(M)
high.data.update()
align_err = score / lo_dims.max()

# ---- 3. fresh UVs on the low-poly ---------------------------------------------------------------------------------
# Chart-based planar mapping: the decimated mesh is jagged, which shatters angle-based unwrappers (hundreds of slivers) or
# makes LSCM blow up, so instead:
#   * every face is assigned to the axis its *smoothed* normal points along, labels are majority-filtered to remove
#     decimation noise, and tiny regions are folded into their biggest neighbour -> a handful of big charts
#   * each chart is flattened by straight projection along its own average normal (can't degenerate)
#   * a chart that overlaps itself in projection (stacked leaves, a rim folding over) is bisected (k-means on position +
#     facing) until it doesn't, so nothing bakes on top of anything else
#   * Blender only packs the finished islands.
AXES = [Vector(v) for v in ((1, 0, 0), (-1, 0, 0), (0, 1, 0), (0, -1, 0), (0, 0, 1), (0, 0, -1))]
size_ref = float(lo_dims.max())

me = low.data
while me.uv_layers:
    me.uv_layers.remove(me.uv_layers[0])
me.uv_layers.new(name="UVMap")

bm = bmesh.new()
bm.from_mesh(me)
bm.faces.ensure_lookup_table()
bm.edges.ensure_lookup_table()
NF = len(bm.faces)
area = np.array([f.calc_area() for f in bm.faces])
total_area = float(area.sum()) or 1.0
centroid = np.array([list(f.calc_center_median()) for f in bm.faces])

# smoothed face normals (area-weighted diffusion through the vertices)
fn = [f.normal.copy() * area[f.index] for f in bm.faces]
for _ in range(4):
    vn = {v.index: sum((fn[f.index] for f in v.link_faces), Vector()) for v in bm.verts}
    fn = [sum((vn[v.index] for v in f.verts), Vector()) for f in bm.faces]
    fn = [n.normalized() * area[i] if n.length > 0 else Vector((0, 0, 1)) for i, n in enumerate(fn)]
smooth_n = np.array([list(n.normalized()) if n.length > 0 else [0, 0, 1] for n in fn])

adj = [[g.index for e in f.edges for g in e.link_faces if g is not f] for f in bm.faces]
edge_len = {}
for e in bm.edges:
    if len(e.link_faces) == 2:
        edge_len[(e.link_faces[0].index, e.link_faces[1].index)] = e.calc_length()
        edge_len[(e.link_faces[1].index, e.link_faces[0].index)] = e.calc_length()

label = [int(np.argmax([smooth_n[i].dot(np.array(a)) for a in AXES])) for i in range(NF)]
for _ in range(6):
    new = list(label)
    for i in range(NF):
        score = [0.0] * 6
        score[label[i]] += area[i] * 1.5
        for j in adj[i]:
            score[label[j]] += area[j]
        new[i] = max(range(6), key=lambda k: score[k])
    label = new


def components(lbl):
    comp = [-1] * NF
    n = 0
    for s in range(NF):
        if comp[s] != -1:
            continue
        comp[s] = n
        stack = [s]
        while stack:
            cur = stack.pop()
            for j in adj[cur]:
                if comp[j] == -1 and lbl[j] == lbl[cur]:
                    comp[j] = n
                    stack.append(j)
        n += 1
    return comp, n


MIN_CHART = 0.02
for _ in range(80):  # fold the smallest tiny chart into the neighbour it shares the most border with
    comp, n = components(label)
    areas = np.zeros(n)
    for i in range(NF):
        areas[comp[i]] += area[i]
    small = [c for c in range(n) if areas[c] < total_area * MIN_CHART]
    if not small or n == 1:
        break
    c = min(small, key=lambda k: areas[k])
    border = {}
    for (i, j), ln in edge_len.items():
        if comp[i] == c and comp[j] != c:
            border[comp[j]] = border.get(comp[j], 0.0) + ln
    if not border:
        break
    target = max(border, key=border.get)
    tl = next(label[i] for i in range(NF) if comp[i] == target)
    for i in range(NF):
        if comp[i] == c:
            label[i] = tl
comp, ncharts = components(label)
charts = [[i for i in range(NF) if comp[i] == c] for c in range(ncharts)]


def chart_basis(faces):
    n = (smooth_n[faces] * area[faces][:, None]).sum(0)
    n = n / (np.linalg.norm(n) or 1.0)
    ref = np.array([0.0, 0.0, 1.0]) if abs(n[2]) < 0.9 else np.array([1.0, 0.0, 0.0])
    u = np.cross(ref, n)
    u /= np.linalg.norm(u)
    v = np.cross(n, u)
    return u, v


def project(faces):
    """{(face, loop corner) -> (u, v)} in world units for one chart, plus its triangles for the overlap test."""
    u, v = chart_basis(faces)
    coords = {}
    tris = []
    for fi in faces:
        pts = []
        for k, vert in enumerate(bm.faces[fi].verts):
            p = np.array(vert.co)
            uv = (float(p @ u), float(p @ v))
            coords[(fi, k)] = uv
            pts.append(uv)
        for k in range(1, len(pts) - 1):
            tris.append((pts[0], pts[k], pts[k + 1]))
    return coords, tris


def overlap_fraction(tris, px=256):
    pts = np.array([p for t in tris for p in t])
    lo, hi = pts.min(0), pts.max(0)
    span = float((hi - lo).max()) or 1.0
    ys, xs = np.mgrid[0:px, 0:px]
    gx, gy = (xs + 0.5) / px * span + lo[0], (ys + 0.5) / px * span + lo[1]
    buf = np.zeros((px, px), dtype=np.int16)
    for a, b, c in tris:
        x0 = int(max(0, (min(a[0], b[0], c[0]) - lo[0]) / span * px - 1))
        x1 = int(min(px, (max(a[0], b[0], c[0]) - lo[0]) / span * px + 2))
        y0 = int(max(0, (min(a[1], b[1], c[1]) - lo[1]) / span * px - 1))
        y1 = int(min(px, (max(a[1], b[1], c[1]) - lo[1]) / span * px + 2))
        if x1 <= x0 or y1 <= y0:
            continue
        d = (b[1] - c[1]) * (a[0] - c[0]) + (c[0] - b[0]) * (a[1] - c[1])
        if abs(d) < 1e-14:
            continue
        sx, sy = gx[y0:y1, x0:x1], gy[y0:y1, x0:x1]
        w1 = ((b[1] - c[1]) * (sx - c[0]) + (c[0] - b[0]) * (sy - c[1])) / d
        w2 = ((c[1] - a[1]) * (sx - c[0]) + (a[0] - c[0]) * (sy - c[1])) / d
        w3 = 1 - w1 - w2
        buf[y0:y1, x0:x1] += ((w1 > 1e-9) & (w2 > 1e-9) & (w3 > 1e-9)).astype(np.int16)
    covered = (buf >= 1).sum()
    return float((buf >= 2).sum() / covered) if covered else 0.0


def bisect(faces):
    """Two spatially compact, similarly-facing halves (2-means on position + facing, farthest-point init)."""
    feat = np.concatenate([centroid[faces] / size_ref, smooth_n[faces] * 0.6], axis=1)
    d0 = ((feat - feat[0]) ** 2).sum(1)
    c0 = feat[int(d0.argmax())]
    c1 = feat[int(((feat - c0) ** 2).sum(1).argmax())]
    centers = np.array([c0, c1])
    for _ in range(15):
        assign = ((feat[:, None, :] - centers[None]) ** 2).sum(2).argmin(1)
        for c in (0, 1):
            if (assign == c).any():
                centers[c] = feat[assign == c].mean(0)
    a = [faces[j] for j in range(len(faces)) if assign[j] == 0]
    b = [faces[j] for j in range(len(faces)) if assign[j] == 1]
    return a, b


def connected_pieces(faces):
    member = set(faces)
    seen = set()
    pieces = []
    for s in faces:
        if s in seen:
            continue
        seen.add(s)
        stack, piece = [s], []
        while stack:
            cur = stack.pop()
            piece.append(cur)
            for j in adj[cur]:
                if j in member and j not in seen:
                    seen.add(j)
                    stack.append(j)
        pieces.append(piece)
    return pieces


OVERLAP_TOLERANCE = float(argv[7]) if len(argv) > 7 else 0.05
final_charts = []
splits = 0
work = [piece for chart in charts for piece in connected_pieces(chart)]
while work:
    faces = work.pop()
    coords, tris = project(faces)
    if len(faces) <= 2 or overlap_fraction(tris) <= OVERLAP_TOLERANCE:
        final_charts.append((faces, coords))
        continue
    a, b = bisect(faces)
    if not a or not b:
        final_charts.append((faces, coords))
        continue
    splits += 1
    work.extend(connected_pieces(a) + connected_pieces(b))

# Bisecting is greedy and over-eager: re-join neighbouring pieces whenever the union still flattens without overlapping
# itself and without any face leaning too far away from the projection direction (which would smear its texels).
MIN_FACING = 0.42  # cos(65 deg)


def chart_ok(faces):
    u, v = chart_basis(faces)
    axis = np.cross(u, v)
    if (smooth_n[faces] @ axis).min() < MIN_FACING:
        return None
    coords, tris = project(faces)
    return coords if overlap_fraction(tris) <= OVERLAP_TOLERANCE else None


pieces = [list(f) for f, _ in final_charts]
merged_any = True
while merged_any and len(pieces) > 1:
    merged_any = False
    owner = {}
    for pi, faces in enumerate(pieces):
        for f in faces:
            owner[f] = pi
    border = {}
    for (i, j), ln in edge_len.items():
        a, b = owner[i], owner[j]
        if a < b:
            border[(a, b)] = border.get((a, b), 0.0) + ln
    tried_dead = set()
    for (a, b), _ln in sorted(border.items(), key=lambda kv: len(pieces[kv[0][0]]) + len(pieces[kv[0][1]])):
        if (a, b) in tried_dead:
            continue
        union = pieces[a] + pieces[b]
        if chart_ok(union) is not None:
            pieces[a] = union
            pieces[b] = []
            merged_any = True
            break
        tried_dead.add((a, b))
    pieces = [p for p in pieces if p]
# Sliver cleanup: a tiny leftover piece costs a whole island for almost no pixels, so fold it into its best neighbour
# even if that overlaps a little (a few stray texels beat a UV sheet full of confetti).
SLIVER_AREA = 0.012
for relax_tol, relax_facing in ((0.10, 0.30), (0.25, 0.15)):
    changed = True
    while changed:
        changed = False
        owner = {}
        for pi, faces in enumerate(pieces):
            for f in faces:
                owner[f] = pi
        piece_area = [float(area[f].sum()) for f in pieces]
        for pi in sorted(range(len(pieces)), key=lambda k: piece_area[k]):
            if not pieces[pi] or piece_area[pi] > total_area * SLIVER_AREA:
                continue
            border = {}
            for f in pieces[pi]:
                for j in adj[f]:
                    if owner[j] != pi:
                        border[owner[j]] = border.get(owner[j], 0.0) + edge_len[(f, j)]
            for other in sorted(border, key=border.get, reverse=True):
                union = pieces[pi] + pieces[other]
                u_, v_ = chart_basis(union)
                if (smooth_n[union] @ np.cross(u_, v_)).min() < relax_facing:
                    continue
                if overlap_fraction(project(union)[1]) <= relax_tol:
                    pieces[other] = union
                    pieces[pi] = []
                    changed = True
                    break
            if changed:
                break
        pieces = [p for p in pieces if p]

# pieces that were split purely to stay overlap-free keep whatever projection they were given; recompute coordinates
final_charts = []
for faces in pieces:
    final_charts.append((faces, project(faces)[0]))

# write the per-chart planar coordinates (scaled so the whole object fits 0-1; Blender's packer finishes the layout)
uvl = me.uv_layers.active
loop_of = {}
for poly in me.polygons:
    for k, li in enumerate(poly.loop_indices):
        loop_of[(poly.index, k)] = li

def shelf_pack(sizes, gutter):
    """Largest uniform scale at which every (w, h) rectangle fits the unit square with `gutter` between/around them
    (rectangles may turn 90 degrees). Returns (scale, [(x, y, turned)])."""
    def attempt(s):
        order = sorted(range(len(sizes)), key=lambda i: -max(sizes[i]))
        out = [None] * len(sizes)
        x = y = row_h = 0.0
        x = y = gutter
        for i in order:
            w, h = sizes[i][0] * s, sizes[i][1] * s
            turned = w > h  # stand every rectangle tall so shelves stay short
            if turned:
                w, h = h, w
            if x + w + gutter > 1.0:
                x = gutter
                y += row_h + gutter
                row_h = 0.0
            if x + w + gutter > 1.0 or y + h + gutter > 1.0:
                return None
            out[i] = (x, y, turned)
            x += w + gutter
            row_h = max(row_h, h)
        return out

    lo, hi = 0.0, 1.0 / max(max(sz) for sz in sizes)
    best = None
    for _ in range(40):
        mid = (lo + hi) / 2
        res = attempt(mid) if mid > 0 else None
        if res is not None:
            lo, best = mid, res
        else:
            hi = mid
    return lo, best


boxes = []
for faces, coords in final_charts:
    us = [c[0] for c in coords.values()]
    vs = [c[1] for c in coords.values()]
    boxes.append((min(us), min(vs), max(us) - min(us), max(vs) - min(vs)))
pack_scale, slots = shelf_pack([(b[2], b[3]) for b in boxes], margin)
for (faces, coords), (umin, vmin, bw, bh), (px_, py_, turned) in zip(final_charts, boxes, slots):
    for (fi, k), (uu, vv) in coords.items():
        a, b = (uu - umin) * pack_scale, (vv - vmin) * pack_scale
        if turned:
            a, b = b, a  # transpose to stand the island tall (mirroring is harmless for a colour bake)
        uvl.data[loop_of[(fi, k)]].uv = (px_ + a, py_ + b)
bm.free()
new_islands = uv_island_count(low)
print(f"CHARTS {ncharts} big charts, {splits} bisections -> {len(final_charts)} pieces")

# ---- 4. bake -----------------------------------------------------------------------------------------------------
# High-poly materials -> pure emission of their colour texture, so the bake is exactly the texture colours (no lighting).
for slot in high.material_slots:
    mat = slot.material
    if mat is None:
        continue
    mat.use_nodes = True
    nt = mat.node_tree
    tex = next((n for n in nt.nodes if n.type == "TEX_IMAGE" and n.image), None)
    base_rgba = (0.8, 0.8, 0.8, 1.0)
    bsdf = next((n for n in nt.nodes if n.type == "BSDF_PRINCIPLED"), None)
    if bsdf is not None:
        base_rgba = tuple(bsdf.inputs["Base Color"].default_value)
    out = next((n for n in nt.nodes if n.type == "OUTPUT_MATERIAL"), None) or nt.nodes.new("ShaderNodeOutputMaterial")
    emit = nt.nodes.new("ShaderNodeEmission")
    if tex is not None:
        nt.links.new(tex.outputs["Color"], emit.inputs["Color"])
    else:
        emit.inputs["Color"].default_value = base_rgba
    nt.links.new(emit.outputs["Emission"], out.inputs["Surface"])

img = bpy.data.images.new(f"{name}_BaseColor", tex_px, tex_px, alpha=False)
img.generated_color = (0.5, 0.5, 0.5, 1.0)
bake_mat = bpy.data.materials.new(f"{name}_bake")
bake_mat.use_nodes = True
bnt = bake_mat.node_tree
for n in list(bnt.nodes):
    if n.type not in ("OUTPUT_MATERIAL", "BSDF_PRINCIPLED"):
        bnt.nodes.remove(n)
tex_node = bnt.nodes.new("ShaderNodeTexImage")
tex_node.image = img
bnt.links.new(tex_node.outputs["Color"], bnt.nodes["Principled BSDF"].inputs["Base Color"])
bnt.nodes.active = tex_node
low.data.materials.clear()
low.data.materials.append(bake_mat)

scn = bpy.context.scene
scn.render.engine = "CYCLES"
scn.cycles.device = "CPU"
scn.cycles.samples = 4
scn.cycles.use_denoising = False
ext = lo_dims.max() * 0.06
bpy.ops.object.select_all(action="DESELECT")
high.select_set(True)
low.select_set(True)
bpy.context.view_layer.objects.active = low
bpy.ops.object.bake(type="EMIT", use_selected_to_active=True, cage_extrusion=ext, max_ray_distance=ext * 2,
                    margin=max(8, tex_px // 64), margin_type="EXTEND", use_clear=True)

png = os.path.join(out_dir, f"{name}_BaseColor.png")
img.filepath_raw = png
img.file_format = "PNG"
img.save()

# ---- 5. export + checks ------------------------------------------------------------------------------------------
mat = bpy.data.materials.new(name)
mat.use_nodes = True
bsdf = mat.node_tree.nodes.get("Principled BSDF")
t2 = mat.node_tree.nodes.new("ShaderNodeTexImage")
t2.image = img
mat.node_tree.links.new(t2.outputs["Color"], bsdf.inputs["Base Color"])
low.data.materials.clear()
low.data.materials.append(mat)
low.name = name
low.data.name = name

bpy.ops.object.select_all(action="DESELECT")
low.select_set(True)
bpy.context.view_layer.objects.active = low
bpy.ops.export_scene.fbx(
    filepath=os.path.join(out_dir, f"{name}.fbx"), use_selection=True, axis_forward="-Z", axis_up="Y",
    bake_space_transform=True, path_mode="STRIP", embed_textures=False,
    add_leaf_bones=False, mesh_smooth_type="FACE", use_mesh_modifiers=True)

# UV layout picture
def draw_uv_layout(obj, path, px=768, tex=None):
    """Wire UV layout over the baked texture (export_layout needs a GPU, which headless Blender doesn't have)."""
    buf = np.full((px, px, 4), 255, dtype=np.uint8)
    if tex is not None:
        arr = np.array(tex.pixels[:], dtype=np.float32).reshape(tex.size[1], tex.size[0], 4)
        ys = (np.arange(px) * tex.size[1] // px)
        xs = (np.arange(px) * tex.size[0] // px)
        buf[:, :, :3] = (arr[ys][:, xs][:, :, :3] * 255 * 0.55 + 255 * 0.45).astype(np.uint8)
    uvl = obj.data.uv_layers.active
    for poly in obj.data.polygons:
        pts = [uvl.data[li].uv for li in poly.loop_indices]
        for i in range(len(pts)):
            a, b = pts[i], pts[(i + 1) % len(pts)]
            n = int(max(abs(a[0] - b[0]), abs(a[1] - b[1])) * px) + 2
            for k in range(n + 1):
                u = a[0] + (b[0] - a[0]) * k / n
                v = a[1] + (b[1] - a[1]) * k / n
                x, y = int(u * (px - 1)), int((1 - v) * (px - 1))
                if 0 <= x < px and 0 <= y < px:
                    buf[y, x] = (20, 20, 20, 255)
    out = bpy.data.images.new("uvlayout", px, px, alpha=True)
    out.pixels = (buf[::-1].astype(np.float32) / 255.0).ravel()
    out.filepath_raw = path
    out.file_format = "PNG"
    out.save()


draw_uv_layout(low, os.path.join(out_dir, f"uv_{name}.png"), tex=img)
draw_uv_layout(old_obj, os.path.join(out_dir, f"uv_old_{name}.png"), tex=old_img)

# previews: texture-coloured workbench, high / old low / new low from the same camera
scn.render.engine = "BLENDER_WORKBENCH"
scn.display.shading.light = "FLAT"
scn.display.shading.color_type = "TEXTURE"
scn.render.resolution_x = scn.render.resolution_y = 384
scn.render.film_transparent = False
scn.world = bpy.data.worlds.new("w")
scn.world.color = (0.8, 0.8, 0.8)
cam = bpy.data.objects.new("cam", bpy.data.cameras.new("cam"))
scn.collection.objects.link(cam)
scn.camera = cam
ext_size = lo_dims.max()
tgt = Vector(lo_center)
r = ext_size * 2.1

views = {"old": [old_obj], "high": [high], "new": [low]}
for label, objs in views.items():
    for o in mesh_objects():
        o.hide_render = o not in objs
    for ang_label, ang in (("a", 25), ("b", 205)):
        a = math.radians(ang)
        cam.location = tgt + Vector((math.sin(a) * r, -math.cos(a) * r, ext_size * 0.8))
        cam.rotation_euler = (tgt - cam.location).to_track_quat("-Z", "Y").to_euler()
        scn.render.filepath = os.path.join(out_dir, f"cmp_{name}_{label}_{ang_label}.png")
        bpy.ops.render.render(write_still=True)

print(f"RESULT {name}: tris {old_tris}; islands {old_islands} -> {new_islands}; align error {align_err*100:.2f}% of size")
