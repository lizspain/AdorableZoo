# Isolate the food from a "full" bowl mesh and fit it into the matching "empty" bowl.
# blender -b -P bowlfill.py -- <Habitats root> <Type> <out_dir> [tol]
import bpy, bmesh, sys, os, math
import numpy as np
from mathutils import Vector, Matrix
from mathutils.bvhtree import BVHTree
from mathutils.kdtree import KDTree

argv = sys.argv[sys.argv.index('--') + 1:]
root, typ, out = argv[0], argv[1], argv[2]
tol = float(argv[3]) if len(argv) > 3 else 0.03
os.makedirs(out, exist_ok=True)

def load(path):
    before = set(bpy.data.objects)
    bpy.ops.import_scene.fbx(filepath=path)
    obj = [o for o in bpy.data.objects if o not in before and o.type == 'MESH'][0]
    bpy.ops.object.select_all(action='DESELECT'); obj.select_set(True)
    bpy.context.view_layer.objects.active = obj
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    return obj

bpy.ops.wm.read_factory_settings(use_empty=True)
E = load(f'{root}/{typ}/{typ}_FoodBowl_Empty.fbx'); E.name = 'E'
F = load(f'{root}/{typ}/{typ}_FoodBowl_Full.fbx'); F.name = 'F'

def verts(o): return np.array([v.co[:] for v in o.data.vertices])
def bbox(a): return a.min(0), a.max(0)

def rim_z(a):
    mn, mx = bbox(a)
    ext = np.maximum(np.abs(a[:, 0]), np.abs(a[:, 1]))
    zbins = np.linspace(mn[2], mx[2], 41)
    best = ext.max()
    for i in range(40, 0, -1):
        sel = (a[:, 2] >= zbins[i - 1]) & (a[:, 2] <= zbins[i])
        if sel.any() and ext[sel].max() >= 0.9 * best:
            return zbins[i]
    return mx[2]

ev = verts(E); fv = verts(F)
emn, emx = bbox(ev); ec = (emn + emx) / 2
erim = rim_z(ev)
kd = KDTree(len(ev))
for i, p in enumerate(ev): kd.insert(Vector(p), i)
kd.balance()

best = None
for k in range(4):
    a = math.radians(90 * k)
    R = np.array([[math.cos(a), -math.sin(a)], [math.sin(a), math.cos(a)]])
    g = fv.copy()
    c0 = (g.min(0) + g.max(0)) / 2
    g[:, :2] = (g[:, :2] - c0[:2]) @ R.T
    gmn, gmx = bbox(g)
    sx = (emx[0] - emn[0]) / (gmx[0] - gmn[0]); sy = (emx[1] - emn[1]) / (gmx[1] - gmn[1])
    frim = rim_z(g)
    sz = erim / frim
    h = np.empty_like(g)
    h[:, 0] = (g[:, 0] - (gmn[0] + gmx[0]) / 2) * sx + ec[0]
    h[:, 1] = (g[:, 1] - (gmn[1] + gmx[1]) / 2) * sy + ec[1]
    h[:, 2] = (g[:, 2] - gmn[2]) * sz + emn[2]
    low = h[:, 2] < erim * 0.7
    score = np.mean([kd.find(Vector(p))[2] for p in h[low]])
    print('ROT', k, 'score', round(score, 4), 'scale', round(sx, 3), round(sy, 3), round(sz, 3))
    if best is None or score < best[0]: best = (score, k, h)
score, k, h = best
print('BEST rot', k, 'score', round(score, 4))
for v, p in zip(F.data.vertices, h): v.co = Vector(p)

# E's inner floor height: rays straight down through the middle of the opening
ebvh = BVHTree.FromObject(E, bpy.context.evaluated_depsgraph_get())
hw = np.array([(emx[0] - emn[0]) / 2, (emx[1] - emn[1]) / 2])
hits = []
for fx in (-0.3, 0, 0.3):
    for fy in (-0.3, 0, 0.3):
        origin = Vector((ec[0] + fx * hw[0], ec[1] + fy * hw[1], emx[2] + 0.3))
        loc, nrm, idx, dist = ebvh.ray_cast(origin, Vector((0, 0, -1)))
        if loc: hits.append(loc.z)
floor = float(np.median(hits)) if hits else erim * 0.4
print('FLOOR', round(floor, 3), 'rim', round(erim, 3))

bm = bmesh.new(); bm.from_mesh(F.data)
bm.faces.ensure_lookup_table()
keep = set()
for f in bm.faces:
    c = f.calc_center_median()
    rho = math.hypot((c.x - ec[0]) / hw[0], (c.y - ec[1]) / hw[1])
    if c.z <= floor + 0.006 or rho > 0.86: continue
    loc, nrm, idx, dist = ebvh.find_nearest(c)
    if rho > 0.6 and dist is not None and dist < tol: continue
    keep.add(f.index)
print('FOOD faces', len(keep), 'of', len(bm.faces))
# drop tiny floating bits: keep connected groups of >= 6 faces
seen = set(); final = set()
for i in keep:
    if i in seen: continue
    comp = []; stack = [i]; seen.add(i)
    while stack:
        j = stack.pop(); comp.append(j)
        for e in bm.faces[j].edges:
            for n in e.link_faces:
                if n.index in keep and n.index not in seen: seen.add(n.index); stack.append(n.index)
    if len(comp) >= 6: final.update(comp)
print('FOOD faces after cleanup', len(final))
bmesh.ops.delete(bm, geom=[f for f in bm.faces if f.index not in final], context='FACES')
bm.to_mesh(F.data); bm.free()
F.name = f'{typ}_FoodFill'; F.data.name = F.name

# --- previews: food (red) inside the empty bowl (grey), three views
sc = bpy.context.scene
sc.render.engine = 'BLENDER_WORKBENCH'; sc.display.shading.light = 'STUDIO'; sc.display.shading.color_type = 'OBJECT'
E.color = (0.75, 0.75, 0.75, 1); F.color = (0.9, 0.15, 0.1, 1)
sc.render.resolution_x = 360; sc.render.resolution_y = 300
cam = bpy.data.objects.new('cam', bpy.data.cameras.new('cam')); sc.collection.objects.link(cam); sc.camera = cam
cam.data.type = 'ORTHO'; cam.data.ortho_scale = 1.2
imgs = []
for loc, rot in (((0, -3, 1.6), (math.radians(60), 0, 0)), ((0, 0, 3), (0, 0, 0)), ((3, 0, 0.3), (math.pi / 2, 0, math.pi / 2))):
    cam.location = Vector(loc) + Vector((ec[0], ec[1], 0)) if False else loc
    cam.rotation_euler = rot
    p = os.path.join(out, 'tmp.png'); sc.render.filepath = p
    bpy.ops.render.render(write_still=True)
    im = bpy.data.images.load(p); imgs.append(np.array(im.pixels[:]).reshape(im.size[1], im.size[0], 4)); bpy.data.images.remove(im)
sheet = np.concatenate(imgs, axis=1)
img = bpy.data.images.new('sheet', sheet.shape[1], sheet.shape[0], alpha=True)
img.pixels = sheet.ravel().tolist(); img.filepath_raw = os.path.join(out, f'fill_{typ}.png'); img.file_format = 'PNG'; img.save()

# --- export only the fill, same settings as the other props
bpy.ops.object.select_all(action='DESELECT'); F.select_set(True); bpy.context.view_layer.objects.active = F
bpy.ops.export_scene.fbx(filepath=os.path.join(out, f'{typ}_FoodFill.fbx'), use_selection=True, axis_forward='-Z', axis_up='Y',
    bake_space_transform=True, path_mode='STRIP', embed_textures=False, add_leaf_bones=False, mesh_smooth_type='FACE', use_mesh_modifiers=True)
print('DONE', typ)
