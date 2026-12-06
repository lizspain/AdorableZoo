"""Headless Blender: take a Hyper3D GLB, decimate to a triangle budget (UVs/texture kept),
normalise size and pivot (origin = bottom centre), export FBX + base-colour texture + preview PNG.

blender -b -P lowpoly.py -- <in.glb> <out_dir> <name> <target_tris> <longest_side_units> [pivot=bottom|center]
"""
import sys, os, math
import bpy, bmesh
from mathutils import Vector

argv = sys.argv[sys.argv.index("--") + 1:]
src, out_dir, name = argv[0], argv[1], argv[2]
target_tris = int(argv[3])
size = float(argv[4])
pivot = argv[5] if len(argv) > 5 else "bottom"
rot = argv[6] if len(argv) > 6 and argv[6] != "-" else ""  # e.g. "X180,Z-90": rotations (degrees, in order) applied to the mesh first
os.makedirs(out_dir, exist_ok=True)

bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.gltf(filepath=src)

meshes = [o for o in bpy.context.scene.objects if o.type == "MESH"]
assert meshes, "no mesh in glb"
for o in bpy.context.scene.objects:
    o.select_set(o in meshes)
bpy.context.view_layer.objects.active = meshes[0]
# drop parents/empties, bake transforms, join
for o in meshes:
    o.parent = None
bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
if len(meshes) > 1:
    bpy.ops.object.join()
obj = bpy.context.view_layer.objects.active
for o in list(bpy.context.scene.objects):
    if o is not obj:
        bpy.data.objects.remove(o, do_unlink=True)

if rot:
    from mathutils import Matrix
    for step in rot.split(","):
        axis, deg = step[0].upper(), float(step[1:])
        obj.data.transform(Matrix.Rotation(math.radians(deg), 4, axis))
    obj.data.update()

def tri_count(o):
    return sum(len(p.vertices) - 2 for p in o.data.polygons)

before = tri_count(obj)
# weld, then collapse-decimate to budget
bpy.ops.object.mode_set(mode="EDIT")
bpy.ops.mesh.select_all(action="SELECT")
bpy.ops.mesh.remove_doubles(threshold=0.00001)
bpy.ops.object.mode_set(mode="OBJECT")
ratio = min(1.0, target_tris / max(1, tri_count(obj)))
mod = obj.modifiers.new("Decimate", "DECIMATE")
mod.decimate_type = "COLLAPSE"
mod.ratio = ratio
mod.use_collapse_triangulate = True
bpy.ops.object.modifier_apply(modifier=mod.name)
after = tri_count(obj)

# smooth shading, recalc normals
bpy.ops.object.shade_smooth()
bpy.ops.object.mode_set(mode="EDIT")
bpy.ops.mesh.select_all(action="SELECT")
bpy.ops.mesh.normals_make_consistent(inside=False)
bpy.ops.object.mode_set(mode="OBJECT")

# size + pivot
dims = obj.dimensions
scale = size / max(dims.x, dims.y, dims.z)
obj.scale = (scale, scale, scale)
bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
corners = [obj.matrix_world @ Vector(c) for c in obj.bound_box]
minv = Vector((min(c.x for c in corners), min(c.y for c in corners), min(c.z for c in corners)))
maxv = Vector((max(c.x for c in corners), max(c.y for c in corners), max(c.z for c in corners)))
cx, cy = (minv.x + maxv.x) / 2, (minv.y + maxv.y) / 2
cz = minv.z if pivot == "bottom" else (minv.z + maxv.z) / 2
obj.location = (-cx, -cy, -cz)
bpy.ops.object.transform_apply(location=True, rotation=False, scale=False)
obj.name = name
obj.data.name = name

# material: single material, base colour texture only
img = None
for m in obj.data.materials:
    if m and m.use_nodes:
        for n in m.node_tree.nodes:
            if n.type == "TEX_IMAGE" and n.image:
                img = n.image
                break
    if img:
        break
tex_name = f"{name}_BaseColor.png"
if img:
    if max(img.size) > 1024:
        img.scale(1024, 1024)
    img.filepath_raw = os.path.join(out_dir, tex_name)
    img.file_format = "PNG"
    img.save()
for m in list(obj.data.materials):
    pass
mat = bpy.data.materials.new(name)
mat.use_nodes = True
bsdf = mat.node_tree.nodes.get("Principled BSDF")
if img:
    t = mat.node_tree.nodes.new("ShaderNodeTexImage")
    t.image = img
    mat.node_tree.links.new(t.outputs["Color"], bsdf.inputs["Base Color"])
obj.data.materials.clear()
obj.data.materials.append(mat)

fbx = os.path.join(out_dir, f"{name}.fbx")
bpy.ops.object.select_all(action="DESELECT")
obj.select_set(True)
bpy.ops.export_scene.fbx(
    filepath=fbx, use_selection=True, axis_forward="-Z", axis_up="Y",
    bake_space_transform=True, path_mode="STRIP", embed_textures=False,
    add_leaf_bones=False, mesh_smooth_type="FACE", use_mesh_modifiers=True)

# preview render (workbench, texture colour)
scn = bpy.context.scene
scn.render.engine = "BLENDER_WORKBENCH"
scn.display.shading.light = "STUDIO"
scn.display.shading.color_type = "TEXTURE"
scn.render.resolution_x = scn.render.resolution_y = 512
scn.render.film_transparent = False
scn.world = bpy.data.worlds.new("w"); scn.world.color = (0.8, 0.8, 0.8)
cam = bpy.data.objects.new("cam", bpy.data.cameras.new("cam"))
scn.collection.objects.link(cam)
scn.camera = cam
r = size * 1.9
for label, ang in (("front", 0), ("three", 40), ("back", 180)):
    a = math.radians(ang)
    # object faces -Y in Blender after import (glb +Z forward -> Blender -Y); cam on -Y side for "front"
    cam.location = (math.sin(a) * r, -math.cos(a) * r, size * 0.55 if pivot == "bottom" else size * 0.2)
    target = Vector((0, 0, size * 0.4 if pivot == "bottom" else 0))
    d = target - cam.location
    cam.rotation_euler = d.to_track_quat("-Z", "Y").to_euler()
    scn.render.filepath = os.path.join(out_dir, f"prev_{name}_{label}.png")
    bpy.ops.render.render(write_still=True)

bpy.ops.wm.save_as_mainfile(filepath=os.path.join(out_dir, f"{name}.blend"))
print(f"RESULT {name}: tris {before} -> {after}; size {size}; texture {'yes' if img else 'NO'}")
