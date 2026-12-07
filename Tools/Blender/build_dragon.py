# Headless Blender: rig the Tripo dragon mesh, author clips, export FBX for Unity.
# usage: blender -b -P build_dragon.py -- <src.fbx> <out_dir>
import bpy, sys, math, os, json
from mathutils import Vector, Euler, Quaternion, Matrix

src, outdir = sys.argv[sys.argv.index('--') + 1], sys.argv[sys.argv.index('--') + 2]
os.makedirs(outdir, exist_ok=True)
SCALE = 1.6
_a = sys.argv[sys.argv.index("--") + 1:]
GATE = (_a[2] if len(_a) > 2 else "1") != "0"  # 0 = original weighting
LEG_TOP_HI = float(_a[3]) if len(_a) > 3 else 0.17  # leg-top weight fades to nothing at this height (source frame)...
LEG_TOP_LO = float(_a[4]) if len(_a) > 4 else 0.08  # ...and is full strength by here

bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.fbx(filepath=src)
mesh = [o for o in bpy.data.objects if o.type == 'MESH'][0]
mesh.name = 'Dragon'
mesh.data.name = 'Dragon'

# --- orient: source has head at -X, tail at +X.  Rotate so head faces -Y (Blender "front" view = Unity +Z forward).
bpy.context.view_layer.objects.active = mesh
mesh.select_set(True)
mesh.rotation_euler = (0, 0, math.radians(90))
mesh.scale = (SCALE, SCALE, SCALE)
bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)

def T(p):  # source-frame point -> final frame (rot +90 about Z, then scale)
    x, y, z = p
    return Vector((-y * SCALE, x * SCALE, z * SCALE))

# --- skeleton (source-frame coordinates) -------------------------------------------------
bones = {}  # name -> (head, tail, parent)
def B(name, head, tail, parent=None): bones[name] = (head, tail, parent)

B('Root',   (0.0, 0.0, 0.0),    (0.0, 0.0, 0.10))
B('Hips',   (0.10, 0, 0.34),    (0.0, 0, 0.35),      'Root')
B('Spine',  (0.0, 0, 0.35),     (-0.12, 0, 0.38),    'Hips')
B('Chest',  (-0.12, 0, 0.38),   (-0.24, 0, 0.46),    'Spine')
B('Neck',   (-0.24, 0, 0.46),   (-0.33, 0, 0.54),    'Chest')
B('Head',   (-0.33, 0, 0.54),   (-0.37, 0, 0.72),    'Neck')
tail_pts = [(0.10, 0, 0.34), (0.22, 0, 0.31), (0.34, 0, 0.32), (0.42, 0, 0.33), (0.50, 0, 0.35)]
for i in range(4):
    B(f'Tail{i+1}', tail_pts[i], tail_pts[i + 1], 'Hips' if i == 0 else f'Tail{i}')
for s, side in ((1, 'L'), (-1, 'R')):
    ly = s * 0.17
    B(f'FrontUpper_{side}', (-0.19, ly, 0.30), (-0.19, ly, 0.16), 'Spine')
    B(f'FrontLower_{side}', (-0.19, ly, 0.16), (-0.19, ly, 0.04), f'FrontUpper_{side}')
    B(f'FrontFoot_{side}',  (-0.19, ly, 0.04), (-0.25, ly, 0.01), f'FrontLower_{side}')
    B(f'HindUpper_{side}',  (0.11, ly, 0.30),  (0.11, ly, 0.15),  'Hips')
    B(f'HindLower_{side}',  (0.11, ly, 0.15),  (0.11, ly, 0.04),  f'HindUpper_{side}')
    B(f'HindFoot_{side}',   (0.11, ly, 0.04),  (0.05, ly, 0.01),  f'HindLower_{side}')
    B(f'WingUpper_{side}',  (0.0, s * 0.08, 0.50), (0.06, s * 0.20, 0.56), 'Chest')
    B(f'WingLower_{side}',  (0.06, s * 0.20, 0.56), (0.16, s * 0.30, 0.60), f'WingUpper_{side}')

arm_data = bpy.data.armatures.new('DragonArmature')
arm = bpy.data.objects.new('DragonRig', arm_data)
bpy.context.scene.collection.objects.link(arm)
bpy.context.view_layer.objects.active = arm
bpy.ops.object.mode_set(mode='EDIT')
eb = arm_data.edit_bones
for n, (h, t, p) in bones.items():
    b = eb.new(n)
    b.head, b.tail = T(h), T(t)
    b.roll = 0.0
for n, (h, t, p) in bones.items():
    if p:
        eb[n].parent = eb[p]
        # connect chains where the child starts at the parent's tail
        if (eb[n].head - eb[p].tail).length < 1e-4:
            eb[n].use_connect = True
bpy.ops.object.mode_set(mode='OBJECT')

# --- skin -------------------------------------------------------------------------------
bpy.ops.object.select_all(action='DESELECT')
mesh.select_set(True); arm.select_set(True)
bpy.context.view_layer.objects.active = arm
bpy.ops.object.parent_set(type='ARMATURE_AUTO')
vg_count = len(mesh.vertex_groups)
unweighted = sum(1 for v in mesh.data.vertices if not any(g.weight > 0.001 for g in v.groups))
print('AUTO-SKIN groups', vg_count, 'unweighted verts', unweighted, 'of', len(mesh.data.vertices))

# Auto weights fail on this (non-watertight) mesh, so skin by proximity to bone segments instead.
if unweighted > 0:
    for g in list(mesh.vertex_groups): mesh.vertex_groups.remove(g)
    S = SCALE
    def seg_dist(p, a, b):
        ab = b - a; t = max(0.0, min(1.0, (p - a).dot(ab) / max(ab.dot(ab), 1e-9)))
        return (p - (a + ab * t)).length
    segs = {n: (T(h), T(t)) for n, (h, t, p) in bones.items() if n != 'Root'}
    def smoothstep(a, b, x):
        x = min(1.0, max(0.0, (x - a) / (b - a))); return x * x * (3 - 2 * x)
    me = mesh.data
    W = []
    for v in me.vertices:
        p = v.co
        sx, sy, sz = p.y / S, -p.x / S, p.z / S   # back to source frame for the constraints below
        ws = {}
        for n, (a, b) in segs.items():
            d = seg_dist(p, a, b)
            w = 1.0 / (d + 0.03) ** 4
            if 'Upper' in n and ('Front' in n or 'Hind' in n):
                if GATE:
                    # leg tops: the pull starts lower down the body (it used to reach up over the shoulders/chest)...
                    w *= smoothstep(LEG_TOP_HI, LEG_TOP_LO, sz)
                    # ...and never across the midline: the two legs swing in opposite directions, so any leg weight on
                    # the centre of the chest tears it in half. The torso there belongs to Spine/Chest.
                    w *= smoothstep(0.07, 0.13, abs(sy))
                else:
                    w *= smoothstep(0.31, 0.17, sz)
                # and only on the leg's own side
                if (n.endswith('_L')) != (sy > 0): w *= 0.02
            elif ('Lower' in n or 'Foot' in n) and ('Front' in n or 'Hind' in n):
                if GATE:
                    w *= smoothstep(0.05, 0.11, abs(sy))
                if (n.endswith('_L')) != (sy > 0): w *= 0.02
            elif 'Wing' in n:
                w *= smoothstep(0.15, 0.24, abs(sy)) * smoothstep(0.38, 0.46, sz)
                if (n.endswith('_L')) != (sy > 0): w *= 0.02
            ws[n] = w
        tot = sum(ws.values())
        W.append({n: w / tot for n, w in ws.items()})
    # smooth across mesh edges so deformation blends instead of stepping
    nbrs = [[] for _ in me.vertices]
    for e in me.edges:
        a, b = e.vertices; nbrs[a].append(b); nbrs[b].append(a)
    for _ in range(4):
        new = []
        for i, d in enumerate(W):
            acc = {n: w * 0.5 for n, w in d.items()}
            if nbrs[i]:
                k = 0.5 / len(nbrs[i])
                for j in nbrs[i]:
                    for n, w in W[j].items(): acc[n] = acc.get(n, 0.0) + w * k
            new.append(acc)
        W = new
    for n in segs: mesh.vertex_groups.new(name=n)
    for i, d in enumerate(W):
        top = sorted(d.items(), key=lambda kv: -kv[1])[:4]
        tot = sum(w for _, w in top)
        for n, w in top:
            if w / tot > 0.01: mesh.vertex_groups[n].add([i], w / tot, 'REPLACE')
    unweighted = sum(1 for v in me.vertices if not any(g.weight > 0.001 for g in v.groups))
    print('PROXIMITY-SKIN groups', len(mesh.vertex_groups), 'unweighted verts', unweighted)

# --- animation helpers ------------------------------------------------------------------
FPS = 30
bpy.context.scene.render.fps = FPS
bpy.context.view_layer.objects.active = arm
bpy.ops.object.mode_set(mode='POSE')
pose = arm.pose.bones
rest3 = {n: arm_data.bones[n].matrix_local.to_3x3() for n in bones}
for pb in pose:
    pb.rotation_mode = 'QUATERNION'

def world_rot(deg_xyz):
    return Euler([math.radians(a) for a in deg_xyz], 'XYZ').to_matrix()

def set_rot(name, deg_xyz):
    """Rotation expressed in armature axes (X lateral, Y forward-back, Z up), converted to the bone's own frame."""
    M = rest3[name]
    R = M.inverted() @ world_rot(deg_xyz) @ M
    pose[name].rotation_quaternion = R.to_quaternion()

def key_all(frame):
    for pb in pose:
        pb.keyframe_insert('rotation_quaternion', frame=frame)
        if pb.name == 'Root':
            pb.keyframe_insert('location', frame=frame)

def reset_pose():
    for pb in pose:
        pb.rotation_quaternion = Quaternion((1, 0, 0, 0))
        pb.location = (0, 0, 0)

def new_action(name):
    a = bpy.data.actions.new(name)
    arm.animation_data_create()
    arm.animation_data.action = a
    return a

def sine(t, phase=0.0, amp=1.0): return amp * math.sin(2 * math.pi * t + phase)

# Pace gait: the legs on one side move together, so the front and hind leg on a side never swing toward each other. (The
# diagonal gait did, and the thick legs passed through one another -- measured with the self-intersection census.)
LEGS = {'FrontUpper_L': 0.0, 'HindUpper_L': 0.0, 'FrontUpper_R': 0.5, 'HindUpper_R': 0.5}

def clip(name, frames, pose_fn, loop=True):
    a = new_action(name)
    a.use_fake_user = True
    for f in range(frames + 1):
        t = (f / frames) if loop else (f / frames)
        reset_pose()
        pose_fn(t)
        key_all(f)
    # make loops seamless: last key == first key already (t=1 equals t=0 for periodic fns)
    return a

def leg_cycle(t, swing, lift, hind_fold=-0.8):
    """lift: max fold in degrees (a number, or {'Front': .., 'Hind': ..}); hind_fold scales/flips the hind legs' fold
    (negative bends the hind foot forward, positive backward -- backward keeps it clear of the front legs when tucked)."""
    for up, ph in LEGS.items():
        side = up.split('_')[1]; kind = up.split('_')[0].replace('Upper', '')
        s = sine(t, ph * 2 * math.pi, swing)           # +s moves foot backward (+Y)
        set_rot(up, (-s, 0, 0))
        # lower leg folds while the leg swings forward
        top = lift[kind] if isinstance(lift, dict) else lift
        fold = max(0.0, -sine(t, ph * 2 * math.pi + math.pi / 2, 1.0)) * top
        set_rot(f'{kind}Lower_{side}', (fold if kind == 'Front' else fold * hind_fold, 0, 0))

# --- clips ------------------------------------------------------------------------------
def idle(t):
    set_rot('Spine', (sine(t, 0, 1.5), 0, 0))
    set_rot('Chest', (sine(t, 0.6, 1.5), 0, 0))
    set_rot('Neck', (sine(t, 1.2, 2.0), 0, sine(t, 0, 3)))
    set_rot('Head', (sine(t, 1.8, 2.0), 0, sine(t, 0.5, 4)))
    for i in range(1, 5): set_rot(f'Tail{i}', (0, 0, sine(t, -0.5 * i, 7)))
    for s in 'LR':
        set_rot(f'WingUpper_{s}', (0, (1 if s == 'L' else -1) * sine(t, 0.3, 4), 0))
def walk(t):
    leg_cycle(t, 22, 40)
    pose['Root'].location = (0, 0, sine(2 * t, 0, 0.012) * 1.0)
    set_rot('Spine', (0, 0, sine(t, 0, 4)))
    set_rot('Chest', (0, 0, sine(t, math.pi, 4)))
    set_rot('Neck', (sine(2 * t, 1.0, 3), 0, sine(t, 0, 3)))
    set_rot('Head', (sine(2 * t, 1.0, 2), 0, 0))
    for i in range(1, 5): set_rot(f'Tail{i}', (0, 0, sine(t, 0.2 - 0.4 * i, 9)))
    for s in 'LR':
        sg = 1 if s == 'L' else -1
        set_rot(f'WingUpper_{s}', (0, sg * (6 + sine(2 * t, 0, 3)), 0))
def run(t):
    # The Run clip is the dragon's flying gait (the game lifts the model off the ground while it runs, see
    # FlightHover.cs): big two-flaps-per-cycle wingbeats, legs tucked up under the body.
    flap = 2 * t
    leg_cycle(t, 8, {'Front': 30, 'Hind': 60}, 0.8)
    # body rises on the downstroke's end, sinks on the upstroke
    pose['Root'].location = (0, 0, 0.05 * sine(flap, -0.5 * math.pi, 1.0))
    set_rot('Spine', (sine(flap, 0.6, 4), 0, sine(t, 0, 3)))
    set_rot('Chest', (sine(flap, 1.2, 4), 0, sine(t, math.pi, 3)))
    set_rot('Neck', (sine(flap, 1.8, 6), 0, 0))
    set_rot('Head', (sine(flap, 2.3, 5), 0, 0))
    for i in range(1, 5): set_rot(f'Tail{i}', (sine(flap, 0.5 * i, 7), 0, sine(t, 0.2 - 0.4 * i, 9)))
    for s in 'LR':
        sg = 1 if s == 'L' else -1
        # Big flaps without the wing root cutting into the back: a scan of static wing angles showed the shoulder joint clips the
        # torso past about +48 / below about -12 degrees, while the lower (outer) wing is clean across -30..+50. So the shoulder
        # stays inside -10..+48 and most of the sweep comes from the outer wing, which lags the shoulder.
        set_rot(f'WingUpper_{s}', (0, sg * (19 + 29 * sine(flap, 0, 1.0)), 0))
        set_rot(f'WingLower_{s}', (0, sg * (10 + 40 * sine(flap, -0.9, 1.0)), 0))
def eat(t):
    # head dips to the dish, two chomps, back up.  Smooth envelope 0->1->0
    env = math.sin(math.pi * min(1.0, t * 1.0)) ** 0.5
    chomp = max(0.0, math.sin(2 * math.pi * 2 * t)) * env
    set_rot('Spine', (4 * env, 0, 0))
    set_rot('Chest', (10 * env, 0, 0))
    set_rot('Neck', (32 * env, 0, 0))
    set_rot('Head', (20 * env - 14 * chomp, 0, 0))
    for i in range(1, 5): set_rot(f'Tail{i}', (0, 0, sine(2 * t, -0.4 * i, 10)))
    for s in 'LR':
        set_rot(f'WingUpper_{s}', (0, (1 if s == 'L' else -1) * 5 * env, 0))
def rest(t):
    # Sleeping dragon (also the Pet pose): belly on the ground, legs folded under, wings tucked, head resting low,
    # tail curled, slow breathing.  Same Rest slot every vendor animal uses for lying down.
    drop = Vector((0, 0, -0.07 * SCALE))                      # armature-space drop of the whole body
    pose['Root'].location = rest3['Root'].inverted() @ drop
    breathe = sine(t, 0, 1.0)
    # Both pairs of legs fold their feet backward under the body (a hind fold bending the other way drove the feet into the
    # front legs); census-checked.
    for kind, up_deg, fold_deg in (('Front', -50, 80), ('Hind', -55, 75)):
        for s in 'LR':
            set_rot(f'{kind}Upper_{s}', (up_deg, 0, 0))
            set_rot(f'{kind}Lower_{s}', (fold_deg, 0, 0))
    set_rot('Spine', (2 * breathe, 0, 0))
    set_rot('Chest', (3 * breathe, 0, 6))
    set_rot('Neck', (38 + 2 * breathe, 0, 14))
    set_rot('Head', (24, 0, 10))
    for i in range(1, 5): set_rot(f'Tail{i}', (0, 0, 24 + 2 * breathe))
    for s in 'LR':
        sg = 1 if s == 'L' else -1
        set_rot(f'WingUpper_{s}', (0, sg * (4 + 2 * breathe), 0))   # shoulder angles below about -12 push the wing root into the back
        set_rot(f'WingLower_{s}', (0, sg * 0, 0))
def jump(t):
    # 0-0.25 crouch, 0.25-0.6 launch/air with wings open, 0.6-1 land and settle
    def smooth(a, b, x): x = min(1, max(0, (x - a) / (b - a))); return x * x * (3 - 2 * x)
    crouch = smooth(0.0, 0.25, t) * (1 - smooth(0.25, 0.4, t))
    air = smooth(0.25, 0.45, t) * (1 - smooth(0.7, 0.9, t))
    land = smooth(0.7, 0.8, t) * (1 - smooth(0.8, 1.0, t))
    squash = max(crouch, land * 0.7)
    pose['Root'].location = (0, 0, 0.30 * air - 0.05 * squash)
    set_rot('Spine', (8 * squash - 6 * air, 0, 0))
    set_rot('Chest', (10 * squash - 8 * air, 0, 0))
    set_rot('Neck', (6 * squash - 10 * air, 0, 0))
    set_rot('Head', (8 * squash - 12 * air, 0, 0))
    for kind in ('Front', 'Hind'):
        for s in 'LR':
            # Gentle leg folds, both bending the same way: bigger / opposed folds drove the front and hind feet into each other.
            set_rot(f'{kind}Upper_{s}', (0.3 * (-30 * squash + 35 * air) * (1 if kind == 'Hind' else -0.6), 0, 0))
            set_rot(f'{kind}Lower_{s}', (0.3 * (50 * squash - 25 * air), 0, 0))
    for s in 'LR':
        sg = 1 if s == 'L' else -1
        # shoulder kept under ~+48 (past that the wing root clips the back); the outer wing opens wider instead
        set_rot(f'WingUpper_{s}', (0, sg * (36 * air + 6 * sine(4 * t, 0, 1) * air), 0))
        set_rot(f'WingLower_{s}', (0, sg * 40 * air, 0))
    for i in range(1, 5): set_rot(f'Tail{i}', (-8 * air - 5 * squash, 0, 0))

clip('Idle', 60, idle)
clip('Walk', 30, walk)
clip('Run', 18, run)
clip('Eat', 48, eat, loop=False)
clip('Rest', 60, rest)
clip('Jump', 30, jump, loop=False)
bpy.ops.object.mode_set(mode='OBJECT')
arm.animation_data.action = bpy.data.actions['Idle']

bpy.ops.wm.save_as_mainfile(filepath=os.path.join(outdir, 'dragon_rigged.blend'))

# --- preview renders of rig + a few poses ----------------------------------------------
sc = bpy.context.scene
sc.render.engine = 'BLENDER_WORKBENCH'
sc.display.shading.light = 'FLAT'; sc.display.shading.color_type = 'TEXTURE'
sc.render.resolution_x = 700; sc.render.resolution_y = 600
cam = bpy.data.objects.new('cam', bpy.data.cameras.new('cam')); sc.collection.objects.link(cam); sc.camera = cam
cam.data.type = 'ORTHO'; cam.data.ortho_scale = 2.2
cam.location = (3, 0, 0.7); cam.rotation_euler = (math.pi / 2, 0, math.pi / 2)  # looks -X: head (-Y) appears on the right... mirror ok
def snap(action, frame, tag):
    arm.animation_data.action = bpy.data.actions[action]
    sc.frame_set(frame)
    sc.render.filepath = os.path.join(outdir, f'prev_{tag}.png')
    bpy.ops.render.render(write_still=True)
for act, fr, tag in (('Idle', 0, 'idle'), ('Walk', 8, 'walk'), ('Run', 5, 'run'), ('Rest', 5, 'rest'), ('Jump', 12, 'jump'), ('Eat', 12, 'eat')):
    snap(act, fr, tag)
# front / three-quarter views, where a torn chest shows up
for cam_loc, cam_rot, suffix in (((0, -3.2, 0.55), (math.pi / 2, 0, 0), 'front'),
                                 ((-2.2, -2.2, 0.9), (math.radians(75), 0, math.radians(-45)), 'tq')):
    cam.location = cam_loc; cam.rotation_euler = cam_rot
    cam.data.ortho_scale = 1.8
    for act, fr, tag in (('Walk', 8, 'walk'), ('Walk', 23, 'walkb'), ('Run', 5, 'run'), ('Run', 14, 'runb'), ('Jump', 12, 'jump')):
        snap(act, fr, f'{tag}_{suffix}')

# --- export -----------------------------------------------------------------------------
arm.animation_data.action = bpy.data.actions['Idle']
sc.frame_set(0)
bpy.ops.object.select_all(action='DESELECT')
mesh.select_set(True); arm.select_set(True)
for a in bpy.data.actions:
    a.frame_range  # touch
fbx_path = os.path.join(outdir, 'Dragon.fbx')
bpy.ops.export_scene.fbx(
    filepath=fbx_path, use_selection=True, object_types={'ARMATURE', 'MESH'},
    axis_forward='-Z', axis_up='Y', global_scale=1.0, apply_unit_scale=True,
    apply_scale_options='FBX_SCALE_ALL', bake_space_transform=True,
    add_leaf_bones=False, use_armature_deform_only=True, primary_bone_axis='Y', secondary_bone_axis='X',
    bake_anim=True, bake_anim_use_all_actions=True, bake_anim_use_nla_strips=False,
    bake_anim_force_startend_keying=True, bake_anim_simplify_factor=0.0,
    path_mode='STRIP', embed_textures=False, mesh_smooth_type='FACE')
print('EXPORTED', fbx_path, os.path.getsize(fbx_path))
print('ACTIONS', [(a.name, a.frame_range[0], a.frame_range[1]) for a in bpy.data.actions])
