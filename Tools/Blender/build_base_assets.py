"""
Генератор детальных 3D-мешей для базы AQUA WASTES в Blender 4.3+:
создаёт текстуры (base_textures.py) и экспортирует FBX-модели в Assets/Models/Base/:
  - BasePier.fbx
  - BaseChartTable.fbx
  - BaseBeacon.fbx
  - BaseBoat.fbx
  - BaseStash.fbx
  - BaseWorkbench.fbx (с дочерним ротором WindTurbineRotor и AlphaClip-соломой)
  - BaseTrader.fbx (со стилизованным детализированным торговцем)
  - BaseFloraAndHorizon.fbx (бугенвиллия AlphaClip, папоротник AlphaClip, дальний небоскрёб и корабль)

Запуск из корня проекта:
    E:\Software\Blender\blender.exe --background --factory-startup --python Tools/Blender/build_base_assets.py
Одна модель без пересчёта текстур: добавить в конец `-- --only stash` (имя функции build_*).
"""
import math
import os
import random
import sys

import bmesh
import bpy
from mathutils import Euler, Matrix, Vector

sys.dont_write_bytecode = True
THIS_DIR = os.path.dirname(os.path.abspath(__file__))
sys.path.append(THIS_DIR)
import base_textures  # noqa: E402

ROOT_DIR = os.path.abspath(os.path.join(THIS_DIR, '..', '..'))
OUT_DIR = os.path.join(ROOT_DIR, 'Assets', 'Models', 'Base')
TEX_DIR = os.path.join(OUT_DIR, 'Textures')

ALL_MATERIALS = (
    'BaseWood',
    'BaseDarkWood',
    'BaseRustMetal',
    'BaseContainerRust',
    'BaseCrimsonCloth',
    'BaseCopperBrass',
    'BaseSolarTech',
    'BaseBlueprintBoard',
    'BasePropsAtlas',
    'BaseBougainvillea',
    'BaseFoliage',
    'BaseThatch',
    'BaseMapChart',
    'BaseSignal',
    'BaseLamp',
)


def reset_scene():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    mats = {}
    for name in ALL_MATERIALS:
        m = bpy.data.materials.new(name=name)
        m.use_nodes = False
        mats[name] = m
    return mats


def ensure_uv(bm):
    return bm.loops.layers.uv.verify()


def set_box_uv(bm, uv_layer, faces, scale=0.65):
    for f in faces:
        n = f.normal
        ax, ay, az = abs(n.x), abs(n.y), abs(n.z)
        for loop in f.loops:
            co = loop.vert.co
            if az >= ax and az >= ay:
                u, v = co.x, co.y
            elif ax >= ay:
                u, v = co.y, co.z
            else:
                u, v = co.x, co.z
            loop[uv_layer].uv = (u * scale, v * scale)


def set_atlas_uv(bm, uv_layer, faces, row, col, tile=0.5, per_face=True):
    u0 = col * 0.25 + 0.025
    v0 = row * 0.25 + 0.025
    span = 0.20

    def map_group(group):
        pts = [l.vert.co for f in group for l in f.loops]
        if not pts:
            return
        n = group[0].normal
        up = Vector((0, 0, 1)) if abs(n.z) < 0.85 else Vector((0, 1, 0))
        tu = up.cross(n).normalized()
        if tu.length < 1e-4:
            tu = Vector((1, 0, 0))
        tv = n.cross(tu).normalized()
        us = [p.dot(tu) for p in pts]
        vs = [p.dot(tv) for p in pts]
        min_u, max_u = min(us), max(us)
        min_v, max_v = min(vs), max(vs)
        du = max(1e-4, max_u - min_u)
        dv = max(1e-4, max_v - min_v)
        for f in group:
            for loop in f.loops:
                co = loop.vert.co
                nu = (co.dot(tu) - min_u) / du
                nv = (co.dot(tv) - min_v) / dv
                loop[uv_layer].uv = (u0 + nu * span, v0 + nv * span)

    if per_face:
        for f in faces:
            map_group([f])
    else:
        map_group(faces)


def set_atlas_cyl_uv(bm, uv_layer, faces, p0, axis, row, col):
    u0 = col * 0.25 + 0.025
    v0 = row * 0.25 + 0.025
    span = 0.20
    ax_n = axis.normalized()
    ref = Vector((1, 0, 0)) if abs(ax_n.x) < 0.85 else Vector((0, 1, 0))
    tx = ref.cross(ax_n).normalized()
    ty = ax_n.cross(tx).normalized()
    heights = [(l.vert.co - p0).dot(ax_n) for f in faces for l in f.loops]
    min_h, max_h = min(heights), max(heights)
    dh = max(1e-4, max_h - min_h)
    for f in faces:
        for loop in f.loops:
            d = loop.vert.co - p0
            ang = (math.atan2(d.dot(ty), d.dot(tx)) + math.pi) / (2.0 * math.pi)
            vh = (d.dot(ax_n) - min_h) / dh
            loop[uv_layer].uv = (u0 + ang * span, v0 + vh * span)


def set_planar_uv_bounds(bm, uv_layer, faces, flip_y=False):
    # Проецирует UV (0..1) по двум самым широким осям набора граней
    pts = [l.vert.co for f in faces for l in f.loops]
    xs = [p.x for p in pts]
    ys = [p.y for p in pts]
    zs = [p.z for p in pts]
    rx, ry, rz = max(xs) - min(xs), max(ys) - min(ys), max(zs) - min(zs)
    if rx <= ry and rx <= rz:
        u_vals, v_vals = ys, zs
        def get_uv(p): return p.y, p.z
    elif ry <= rx and ry <= rz:
        u_vals, v_vals = xs, zs
        def get_uv(p): return p.x, p.z
    else:
        u_vals, v_vals = xs, ys
        def get_uv(p): return p.x, p.y
    min_u, max_u = min(u_vals), max(u_vals)
    min_v, max_v = min(v_vals), max(v_vals)
    du = max(1e-4, max_u - min_u)
    dv = max(1e-4, max_v - min_v)
    for f in faces:
        for loop in f.loops:
            u, v = get_uv(loop.vert.co)
            nu = 0.01 + 0.98 * (u - min_u) / du
            nv = 0.01 + 0.98 * (v - min_v) / dv
            if flip_y:
                nv = 1.0 - nv
            loop[uv_layer].uv = (nu, nv)


def assign_mat(faces, mat_idx, smooth=False):
    for f in faces:
        f.material_index = mat_idx
        f.smooth = smooth


def add_box(bm, center, size, rot_euler=(0, 0, 0), mat_idx=0, uv_layer=None, atlas=None, uv_scale=0.65, bevel=0.0, smooth=False):
    ret = bmesh.ops.create_cube(bm, size=1.0)
    verts = ret['verts']
    sx, sy, sz = size
    mat = Matrix.Translation(center) @ Euler(rot_euler, 'XYZ').to_matrix().to_4x4() @ Matrix.Diagonal((sx, sy, sz, 1.0))
    bmesh.ops.transform(bm, matrix=mat, verts=verts)
    faces = list({f for v in verts for f in v.link_faces})
    if bevel > 0.0:
        edges = list({e for f in faces for e in f.edges})
        bev = bmesh.ops.bevel(bm, geom=edges, offset=bevel, segments=1, affect='EDGES')
        # bev['faces'] - только скосы, прежние грани коробки Blender заменяет новыми. Без них грань остаётся
        # с первым материалом модели и пустой развёрткой.
        faces = list({f for v in bev['verts'] for f in v.link_faces})
    bmesh.ops.recalc_face_normals(bm, faces=faces)
    assign_mat(faces, mat_idx, smooth=smooth)
    if uv_layer is not None:
        if atlas is not None:
            set_atlas_uv(bm, uv_layer, faces, atlas[0], atlas[1], per_face=True)
        else:
            set_box_uv(bm, uv_layer, faces, uv_scale)
    return faces


def add_cyl(bm, p0, p1, r0, r1=None, segs=12, mat_idx=0, uv_layer=None, atlas=None, uv_scale=0.65, cap=True, smooth=True):
    if r1 is None:
        r1 = r0
    p0, p1 = Vector(p0), Vector(p1)
    vec = p1 - p0
    length = vec.length
    if length < 1e-5:
        return []
    mid = (p0 + p1) * 0.5
    quat = Vector((0, 0, 1)).rotation_difference(vec.normalized())
    mat = Matrix.Translation(mid) @ quat.to_matrix().to_4x4()
    ret = bmesh.ops.create_cone(
        bm, cap_ends=cap, cap_tris=False, segments=segs,
        radius1=r0, radius2=r1, depth=length, matrix=mat,
    )
    verts = ret['verts']
    faces = list({f for v in verts for f in v.link_faces})
    bmesh.ops.recalc_face_normals(bm, faces=faces)
    assign_mat(faces, mat_idx, smooth=smooth)
    if uv_layer is not None:
        if atlas is not None:
            set_atlas_cyl_uv(bm, uv_layer, faces, p0, vec, atlas[0], atlas[1])
        else:
            set_box_uv(bm, uv_layer, faces, uv_scale)
    return faces


def add_sphere(bm, center, radii, segs=14, rings=10, mat_idx=0, uv_layer=None, atlas=None, rot_euler=(0, 0, 0), smooth=True):
    if isinstance(radii, (int, float)):
        radii = (radii, radii, radii)
    mat = Matrix.Translation(center) @ Euler(rot_euler, 'XYZ').to_matrix().to_4x4() @ Matrix.Diagonal((radii[0], radii[1], radii[2], 1.0))
    ret = bmesh.ops.create_uvsphere(bm, u_segments=segs, v_segments=rings, radius=1.0, matrix=mat)
    verts = ret['verts']
    faces = list({f for v in verts for f in v.link_faces})
    bmesh.ops.recalc_face_normals(bm, faces=faces)
    assign_mat(faces, mat_idx, smooth=smooth)
    if uv_layer is not None:
        if atlas is not None:
            set_atlas_uv(bm, uv_layer, faces, atlas[0], atlas[1], per_face=False)
        else:
            set_box_uv(bm, uv_layer, faces, 0.8)
    return faces


def add_card(bm, corners_uv, mat_idx, uv_layer, bend=0.0):
    """Создаёт 2x2-сетку (с лёгким изгибом) для AlphaClip-карточек листвы, цветов и соломы."""
    p00, p10, p11, p01 = [Vector(p) for p in corners_uv]
    normal = ((p10 - p00).cross(p01 - p00)).normalized()
    grid = []
    for j in range(3):
        v = j / 2.0
        row = []
        for i in range(3):
            u = i / 2.0
            p = p00.lerp(p10, u).lerp(p01.lerp(p11, u), v)
            p += normal * (bend * math.sin(u * math.pi) * math.sin(v * math.pi * 0.85))
            row.append((bm.verts.new(p), (u, v)))
        grid.append(row)
    faces = []
    for j in range(2):
        for i in range(2):
            v00, uv00 = grid[j][i]
            v10, uv10 = grid[j][i + 1]
            v11, uv11 = grid[j + 1][i + 1]
            v01, uv01 = grid[j + 1][i]
            f = bm.faces.new((v00, v10, v11, v01))
            f.material_index = mat_idx
            f.smooth = True
            uvs = (uv00, uv10, uv11, uv01)
            for loop, uv_val in zip(f.loops, uvs):
                loop[uv_layer].uv = uv_val
            faces.append(f)
    return faces


def add_tube_path(bm, points, radius, segs=7, mat_idx=0, uv_layer=None, atlas=None):
    all_faces = []
    for i in range(len(points) - 1):
        all_faces.extend(add_cyl(bm, points[i], points[i + 1], radius, radius, segs=segs, mat_idx=mat_idx, uv_layer=uv_layer, atlas=atlas, cap=True))
    return all_faces


def add_rope_coil(bm, center, radius, height, turns=3.5, tube_r=0.022, mat_idx=0, uv_layer=None, atlas=(1, 3)):
    pts = []
    steps = int(turns * 14)
    cx, cy, cz = center
    for i in range(steps + 1):
        t = i / steps
        ang = t * turns * 2.0 * math.pi
        r = radius * (1.0 - 0.14 * t)
        pts.append((cx + math.cos(ang) * r, cy + math.sin(ang) * r, cz + t * height))
    return add_tube_path(bm, pts, tube_r, segs=6, mat_idx=mat_idx, uv_layer=uv_layer, atlas=atlas)


def add_rope_wrap(bm, center, radius, z0, turns=3.0, tube_r=0.018, mat_idx=0, uv_layer=None, atlas=(1, 3)):
    # Обмотка каната вокруг сваи/столба
    pts = []
    steps = int(turns * 12)
    cx, cy = center
    for i in range(steps + 1):
        t = i / steps
        ang = t * turns * 2.0 * math.pi
        pts.append((cx + math.cos(ang) * radius, cy + math.sin(ang) * radius, z0 + t * (tube_r * 2.2 * turns)))
    return add_tube_path(bm, pts, tube_r, segs=6, mat_idx=mat_idx, uv_layer=uv_layer, atlas=atlas)


def add_crate(bm, center, size, yaw=0.0, mat_wood=0, mat_atlas=1, uv_layer=None):
    sx, sy, sz = size
    cx, cy, cz = center
    add_box(bm, (cx, cy, cz + sz * 0.5), (sx * 0.90, sy * 0.90, sz * 0.90), (0, 0, yaw), mat_atlas, uv_layer, atlas=(0, 0))
    rot = Euler((0, 0, yaw), 'XYZ').to_matrix()
    for ox in (-sx * 0.46, sx * 0.46):
        for oy in (-sy * 0.46, sy * 0.46):
            p = Vector((cx, cy, cz + sz * 0.5)) + rot @ Vector((ox, oy, 0))
            add_box(bm, p, (sx * 0.10, sy * 0.10, sz), (0, 0, yaw), mat_wood, uv_layer)
    for zf in (0.08, 0.5, 0.92):
        for sign in (-1, 1):
            p = Vector((cx, cy, cz + sz * zf)) + rot @ Vector((0, sign * sy * 0.47, 0))
            add_box(bm, p, (sx, 0.04, sz * 0.14), (0, 0, yaw), mat_wood, uv_layer)
            p2 = Vector((cx, cy, cz + sz * zf)) + rot @ Vector((sign * sx * 0.47, 0, 0))
            add_box(bm, p2, (0.04, sy, sz * 0.14), (0, 0, yaw), mat_wood, uv_layer)


def add_barrel(bm, center, radius=0.30, height=0.82, mat_body=0, mat_hoop=1, uv_layer=None, atlas_body=None):
    cx, cy, cz = center
    add_cyl(bm, (cx, cy, cz), (cx, cy, cz + height), radius, radius * 0.96, segs=14, mat_idx=mat_body, uv_layer=uv_layer, atlas=atlas_body)
    for zf in (0.14, 0.50, 0.86):
        add_cyl(bm, (cx, cy, cz + height * zf - 0.02), (cx, cy, cz + height * zf + 0.02), radius * 1.03, radius * 1.03, segs=14, mat_idx=mat_hoop, uv_layer=uv_layer)


def add_iron_chest(bm, center, yaw, mat_wood, mat_rust, mat_copper, mat_atlas, uv_layer):
    # Детальный деревянно-кованый сундук с изогнутой крышкой и заклёпками (как в концептах #1 и #2)
    cx, cy, cz = center
    cw, cd, ch = 1.28, 0.72, 0.44
    rot = Euler((0, 0, yaw), 'XYZ').to_matrix()
    def pt(lx, ly, lz):
        return Vector((cx, cy, cz)) + rot @ Vector((lx, ly, lz))

    # Деревянный корпус сундука и железная окантовка по углам
    add_box(bm, pt(0, 0, ch * 0.5), (cw, cd, ch), (0, 0, yaw), mat_wood, uv_layer, bevel=0.012)
    # Изогнутая крышка
    p_l = pt(-cw * 0.48, 0, ch)
    p_r = pt(cw * 0.48, 0, ch)
    add_cyl(bm, p_l, p_r, cd * 0.48, cd * 0.48, segs=14, mat_idx=mat_wood, uv_layer=uv_layer)
    # 3 кованые стальные ленты поверх сундука + уголки
    for ox in (-cw * 0.38, 0.0, cw * 0.38):
        add_box(bm, pt(ox, 0, ch * 0.52), (0.075, cd + 0.03, ch + 0.03), (0, 0, yaw), mat_atlas, uv_layer, atlas=(1, 0))
        add_cyl(bm, pt(ox - 0.035, 0, ch), pt(ox + 0.035, 0, ch), cd * 0.50, cd * 0.50, segs=14, mat_idx=mat_atlas, uv_layer=uv_layer, atlas=(1, 0))
    for ox in (-cw * 0.49, cw * 0.49):
        add_box(bm, pt(ox, 0, ch * 0.5), (0.04, cd + 0.02, ch + 0.02), (0, 0, yaw), mat_rust, uv_layer)
    # Латунный замок спереди
    add_box(bm, pt(0, -cd * 0.52, ch * 0.92), (0.14, 0.05, 0.16), (0, 0, yaw), mat_copper, uv_layer)


def create_mesh_obj(name, bm, mat_list, parent=None):
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    bm.free()
    for m in mat_list:
        me.materials.append(m)
    obj = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(obj)
    if parent is not None:
        obj.parent = parent
    return obj


def export_fbx(objs, filename):
    bpy.ops.object.select_all(action='DESELECT')
    for o in objs:
        o.select_set(True)
    bpy.context.view_layer.objects.active = objs[0]
    path = os.path.join(OUT_DIR, filename)
    bpy.ops.export_scene.fbx(
        filepath=path,
        use_selection=True,
        object_types={'MESH', 'EMPTY'},
        use_mesh_modifiers=False,
        bake_anim=False,
        apply_unit_scale=True,
        apply_scale_options='FBX_SCALE_ALL',
        bake_space_transform=True,
        axis_forward='-Z',
        axis_up='Y',
        path_mode='STRIP',
        embed_textures=False,
    )
    print(f'[BuildBase] Exported {path}')


# ==============================================================================
# 1. ПРИЧАЛ (BasePier.fbx): компактный 9.8 м, сваи с канатами, уширение под карту
# ==============================================================================
def build_pier():
    mats = reset_scene()
    mat_list = [mats['BaseWood'], mats['BaseDarkWood'], mats['BaseRustMetal'], mats['BasePropsAtlas']]
    bm = bmesh.new()
    uv = ensure_uv(bm)
    rng = random.Random(101)

    deck_z = 0.24
    pier_len = 9.8
    pier_w = 3.0

    # Пологий трап от песка на настил причала
    for i in range(6):
        t = i / 5.0
        py = 0.95 - t * 1.05
        pz = -0.01 + t * 0.24
        add_box(bm, (0, py, pz), (2.6, 0.20, 0.065), (math.radians(-12), 0, 0), 0, uv, bevel=0.008)

    # Продольные лаги под досками
    for sx in (-1.25, 0.0, 1.25):
        add_box(bm, (sx, -pier_len * 0.5, deck_z - 0.12), (0.16, pier_len, 0.16), (0, 0, 0), 1, uv)

    # Доски настила (40 штук с лёгким износом и карманом-выступом под стол с картой слева от пирса)
    num_planks = 40
    for i in range(num_planks):
        py = -0.15 - i * (pier_len - 0.25) / num_planks
        jz = rng.uniform(-0.008, 0.008)
        jr = rng.uniform(-0.012, 0.012)
        w = pier_w + rng.uniform(-0.04, 0.04)
        cx = 0.0
        if -5.5 <= py <= -2.9:
            w += 1.40
            cx += 0.70
        add_box(bm, (cx, py, deck_z - 0.03 + jz), (w, 0.21, 0.06), (0, jr, rng.uniform(-0.01, 0.01)), 0, uv, bevel=0.008)

    # Прижимные брусья по бокам
    for sx in (-1.42, 1.42):
        add_box(bm, (sx, -pier_len * 0.5, deck_z + 0.025), (0.13, pier_len - 0.15, 0.055), (0, 0, 0), 1, uv)

    # Массивные деревянные сваи, обвязанные витками каната (как на концептах!)
    pile_ys = [-0.5, -3.1, -6.1, -9.2]
    for idx, py in enumerate(pile_ys):
        for sx in (-1.40, 1.40):
            top_z = deck_z + (0.72 if idx in (0, 2, 3) else 0.16)
            add_cyl(bm, (sx, py, -1.8), (sx, py, top_z), 0.13, 0.115, segs=12, mat_idx=1, uv_layer=uv)
            if top_z > deck_z + 0.35:
                add_rope_wrap(bm, (sx, py), 0.125, deck_z + 0.26, turns=3.2, tube_r=0.018, mat_idx=3, uv_layer=uv)
        add_cyl(bm, (-1.36, py, -1.0), (1.36, py, -0.12), 0.06, 0.06, segs=8, mat_idx=1, uv_layer=uv)

    # Сваи и балка под выступом столика с картой
    for py in (-3.2, -5.2):
        add_cyl(bm, (2.62, py, -1.8), (2.62, py, deck_z + 0.06), 0.12, 0.11, segs=10, mat_idx=1, uv_layer=uv)
    add_box(bm, (2.62, -4.2, deck_z - 0.11), (0.15, 2.5, 0.15), (0, 0, 0), 1, uv)

    # Кнехты на краю причала и большая бухта швартового троса
    add_cyl(bm, (-1.22, -8.5, deck_z), (-1.22, -8.5, deck_z + 0.42), 0.085, 0.075, segs=10, mat_idx=2, uv_layer=uv)
    add_cyl(bm, (-1.22, -8.5, deck_z + 0.33), (-1.22, -8.5, deck_z + 0.39), 0.135, 0.135, segs=10, mat_idx=2, uv_layer=uv)
    add_rope_coil(bm, (-0.88, -8.1, deck_z), 0.23, 0.13, turns=3.2, tube_r=0.024, mat_idx=3, uv_layer=uv)

    obj = create_mesh_obj('BasePier', bm, mat_list)
    export_fbx([obj], 'BasePier.fbx')


# ==============================================================================
# 2. СТОЛ С КАРТОЙ У ПРИЧАЛА (BaseChartTable.fbx): горизонтальная карта + щит с картой
# ==============================================================================
def build_chart_table():
    mats = reset_scene()
    mat_list = [
        mats['BaseWood'], mats['BaseDarkWood'], mats['BaseRustMetal'],
        mats['BaseCopperBrass'], mats['BasePropsAtlas'], mats['BaseMapChart'],
    ]
    bm = bmesh.new()
    uv = ensure_uv(bm)

    for lx in (-0.54, 0.54):
        for ly in (-0.34, 0.34):
            add_box(bm, (lx, ly, 0.42), (0.08, 0.08, 0.84), (0, 0, 0), 1, uv)
        add_box(bm, (lx, 0, 0.24), (0.06, 0.68, 0.06), (0, 0, 0), 1, uv)
    add_box(bm, (0, 0, 0.86), (1.36, 0.90, 0.06), (0, 0, 0), 0, uv, bevel=0.01)

    # Высокая рама + вертикальный деревянный щит сзади (на нём тоже карта, как в концепте #1!)
    for lx in (-0.64, 0.64):
        add_box(bm, (lx, 0.38, 1.08), (0.08, 0.08, 2.16), (0, 0, 0), 1, uv)
        add_box(bm, (lx, -0.36, 0.96), (0.08, 0.08, 1.92), (0, 0, 0), 1, uv)
    add_box(bm, (0, 0.34, 1.45), (1.28, 0.04, 0.85), (0, 0, 0), 0, uv)
    for sign in (-1, 1):
        add_cyl(bm, (-0.58, 0.37, 1.04), (0.58, 0.37, 1.86) if sign > 0 else (0.58, 0.37, 1.04), 0.025, 0.025, segs=6, mat_idx=1, uv_layer=uv)
        if sign < 0:
            add_cyl(bm, (-0.58, 0.37, 1.86), (0.58, 0.37, 1.04), 0.025, 0.025, segs=6, mat_idx=1, uv_layer=uv)
    vert_map = add_box(bm, (0, 0.31, 1.46), (1.12, 0.018, 0.72), (0, 0, 0), 5, uv)
    front_faces = [f for f in vert_map if f.normal.y < -0.7]
    if front_faces:
        set_planar_uv_bounds(bm, uv, front_faces)

    # Козырёк из гофрожелеза
    add_box(bm, (0, 0.02, 2.04), (1.56, 1.18, 0.05), (math.radians(15), 0, 0), 2, uv)

    # Развёрнутая карта на столе + свиток + компас + камни
    map_faces = add_box(bm, (-0.04, -0.04, 0.90), (0.94, 0.62, 0.014), (0, 0, 0.05), 5, uv)
    top_faces = [f for f in map_faces if f.normal.z > 0.7]
    if top_faces:
        set_planar_uv_bounds(bm, uv, top_faces)
    add_cyl(bm, (0.48, -0.25, 0.925), (0.48, 0.24, 0.925), 0.042, 0.042, segs=12, mat_idx=4, uv_layer=uv, atlas=(1, 1))
    add_cyl(bm, (-0.42, -0.20, 0.90), (-0.42, -0.20, 0.95), 0.045, 0.04, segs=10, mat_idx=3, uv_layer=uv)
    add_cyl(bm, (0.30, 0.18, 0.90), (0.30, 0.18, 0.94), 0.055, 0.055, segs=12, mat_idx=3, uv_layer=uv)

    obj = create_mesh_obj('BaseChartTable', bm, mat_list)
    export_fbx([obj], 'BaseChartTable.fbx')


# ==============================================================================
# 3. МАЧТА С ЗЕЛЁНЫМ СИГНАЛЬНЫМ МАЯКОМ (BaseBeacon.fbx)
# ==============================================================================
def build_beacon():
    mats = reset_scene()
    mat_list = [mats['BaseDarkWood'], mats['BaseRustMetal'], mats['BaseCopperBrass'], mats['BaseSignal'], mats['BasePropsAtlas']]
    bm = bmesh.new()
    uv = ensure_uv(bm)

    add_cyl(bm, (0, 0, 0), (0, 0, 0.45), 0.16, 0.14, segs=12, mat_idx=1, uv_layer=uv)
    add_cyl(bm, (0, 0, 0.10), (0, 0, 4.40), 0.11, 0.068, segs=12, mat_idx=0, uv_layer=uv)
    add_rope_wrap(bm, (0, 0), 0.118, 1.35, turns=3.0, tube_r=0.015, mat_idx=4, uv_layer=uv)

    add_box(bm, (-0.42, 0, 3.72), (1.06, 0.09, 0.09), (0, 0, 0), 0, uv)
    add_cyl(bm, (-0.05, 0, 3.00), (-0.70, 0, 3.72), 0.04, 0.04, segs=8, mat_idx=0, uv_layer=uv)
    add_cyl(bm, (0, 0, 3.66), (0, 0, 3.78), 0.095, 0.095, segs=12, mat_idx=1, uv_layer=uv)
    add_tube_path(bm, [(0.05, 0.04, 4.25), (0.05, 0.85, 0.05)], 0.012, segs=6, mat_idx=1, uv_layer=uv)
    add_tube_path(bm, [(0.05, -0.04, 4.25), (0.05, -0.85, 0.05)], 0.012, segs=6, mat_idx=1, uv_layer=uv)

    lx, lz = -0.82, 3.12
    add_cyl(bm, (lx, 0, lz + 0.30), (lx, 0, 3.72), 0.015, 0.015, segs=6, mat_idx=1, uv_layer=uv)
    add_cyl(bm, (lx, 0, lz + 0.18), (lx, 0, lz + 0.34), 0.20, 0.05, segs=10, mat_idx=2, uv_layer=uv)
    add_cyl(bm, (lx, 0, lz - 0.19), (lx, 0, lz - 0.12), 0.17, 0.19, segs=10, mat_idx=2, uv_layer=uv)
    add_cyl(bm, (lx, 0, lz - 0.12), (lx, 0, lz + 0.18), 0.13, 0.13, segs=12, mat_idx=3, uv_layer=uv)
    for k in range(6):
        ang = k * math.pi / 3.0
        bx = lx + math.cos(ang) * 0.165
        by = math.sin(ang) * 0.165
        add_cyl(bm, (bx, by, lz - 0.13), (bx, by, lz + 0.19), 0.015, 0.015, segs=6, mat_idx=1, uv_layer=uv)

    obj = create_mesh_obj('BaseBeacon', bm, mat_list)
    export_fbx([obj], 'BaseBeacon.fbx')


# ==============================================================================
# 4. ДИЗЕЛЬНЫЙ КАТЕР (BaseBoat.fbx): замкнутый двухстенный корпус без дыр (Zero-cull!), транец, рубка, груз
# ==============================================================================
def build_boat():
    mats = reset_scene()
    mat_list = [
        mats['BaseRustMetal'], mats['BaseWood'], mats['BaseDarkWood'],
        mats['BaseCopperBrass'], mats['BasePropsAtlas'], mats['BaseContainerRust'],
    ]
    bm = bmesh.new()
    uv = ensure_uv(bm)

    # Замкнутое 10-точечное толстостенное сечение (снаружи + внутри + бортовой планширь, замкнутое в носу и корме!)
    # Длина 5.6 м: корма в +Y (+2.72), нос в -Y (-2.84). Высота борта +0.64..+1.14 при киле -0.18 м (уверенно торчит из воды!)
    stations = [
        (2.72, 0.88, -0.10, 0.06, 0.64),
        (1.65, 1.10, -0.16, 0.02, 0.68),
        (0.35, 1.18, -0.18, 0.00, 0.72),
        (-1.00, 1.04, -0.14, 0.04, 0.82),
        (-2.10, 0.66, -0.02, 0.18, 0.98),
        (-2.84, 0.12, 0.14, 0.44, 1.14),
    ]
    wall_t = 0.11
    rings = []
    for y, hw, z_keel, z_chine, z_sheer in stations:
        w_in = max(0.025, hw - wall_t)
        c_in = max(0.015, hw * 0.88 - wall_t)
        pts = [
            (-hw, y, z_sheer),
            (-hw * 0.88, y, z_chine),
            (0.0, y, z_keel),
            (hw * 0.88, y, z_chine),
            (hw, y, z_sheer),
            (w_in, y, z_sheer),
            (c_in, y, z_chine + 0.09),
            (0.0, y, z_keel + 0.13),
            (-c_in, y, z_chine + 0.09),
            (-w_in, y, z_sheer),
        ]
        rings.append([bm.verts.new(p) for p in pts])

    hull_faces = []
    for i in range(len(rings) - 1):
        r0, r1 = rings[i], rings[i + 1]
        for j in range(10):
            jn = (j + 1) % 10
            hull_faces.append(bm.faces.new((r0[j], r0[jn], r1[jn], r1[j])))
    # Замкнутая торцевая стенка транца (кольцо 0) и форштевня (кольцо -1)
    r_stern = rings[0]
    for j in range(4):
        hull_faces.append(bm.faces.new((r_stern[j], r_stern[9 - j], r_stern[8 - j], r_stern[j + 1])))
    r_bow = rings[-1]
    for j in range(4):
        hull_faces.append(bm.faces.new((r_bow[j], r_bow[j + 1], r_bow[8 - j], r_bow[9 - j])))

    hull_set = set(hull_faces)
    hull_edges = {e for f in hull_faces for e in f.edges}
    non_manifold = sum(1 for e in hull_edges if len([f for f in e.link_faces if f in hull_set]) != 2)
    if non_manifold != 0:
        raise RuntimeError(f'Hull shell is not watertight! non_manifold={non_manifold}')

    bmesh.ops.recalc_face_normals(bm, faces=hull_faces)
    # Дополнительная страховка направления нормалей по самому широкому мидель-шпангоуту
    outer_check = [f for f in hull_faces if f.calc_center_median().y > -0.2 and f.calc_center_median().y < 1.0 and abs(f.calc_center_median().x) > 1.05]
    if outer_check and sum(f.normal.x * f.calc_center_median().x for f in outer_check) < 0:
        bmesh.ops.reverse_faces(bm, faces=hull_faces)

    assign_mat(hull_faces, 0, smooth=False)
    set_box_uv(bm, uv, hull_faces, 0.55)

    # Цельная толстая транцевая стенка в корме + сплошная деревянная палуба + носовая палуба + шпангоуты + киль
    add_box(bm, (0, 2.63, 0.34), (1.66, 0.16, 0.60), (0, 0, 0), 2, uv)
    add_box(bm, (0, 2.52, 0.58), (1.62, 0.32, 0.10), (0, 0, 0), 1, uv)
    add_box(bm, (0, 0.0, -0.06), (0.14, 5.20, 0.16), (0, 0, 0), 2, uv)
    for px_plank in (-0.54, -0.18, 0.18, 0.54):
        add_box(bm, (px_plank, 0.35, 0.19), (0.33, 4.35, 0.11), (0, 0, 0), 1, uv, bevel=0.006)
    # Треугольно-трапецеидальная носовая палуба строго по внутренним обводам (не выпирает сквозь сужающийся нос!)
    fd_z0, fd_z1 = 0.62, 0.72
    fd_pts = [
        (-0.56, -1.62, fd_z0), (0.56, -1.62, fd_z0), (0.14, -2.62, fd_z0), (-0.14, -2.62, fd_z0),
        (-0.56, -1.62, fd_z1), (0.56, -1.62, fd_z1), (0.14, -2.62, fd_z1), (-0.14, -2.62, fd_z1),
    ]
    fv = [bm.verts.new(p) for p in fd_pts]
    fd_faces = [
        bm.faces.new((fv[4], fv[5], fv[6], fv[7])),
        bm.faces.new((fv[3], fv[2], fv[1], fv[0])),
        bm.faces.new((fv[0], fv[1], fv[5], fv[4])),
        bm.faces.new((fv[1], fv[2], fv[6], fv[5])),
        bm.faces.new((fv[2], fv[3], fv[7], fv[6])),
        bm.faces.new((fv[3], fv[0], fv[4], fv[7])),
    ]
    bmesh.ops.recalc_face_normals(bm, faces=fd_faces)
    assign_mat(fd_faces, 1, smooth=False)
    set_box_uv(bm, uv, fd_faces, 0.65)
    for ry, rw in ((-1.20, 1.48), (-0.15, 1.96), (0.90, 1.96), (1.85, 1.72)):
        add_box(bm, (0, ry, 0.28), (rw, 0.09, 0.16), (0, 0, 0), 2, uv)

    # Мощный деревянный привальный брус по верхнему краю обоих бортов + форштевень
    for i in range(len(stations) - 1):
        y0, w0, _, _, z0 = stations[i]
        y1, w1, _, _, z1 = stations[i + 1]
        for side in (-1, 1):
            add_cyl(bm, (side * (w0 - 0.03), y0, z0 + 0.03), (side * (w1 - 0.03), y1, z1 + 0.03), 0.072, 0.068, segs=8, mat_idx=2, uv_layer=uv)
    add_cyl(bm, (-0.12, -2.84, 1.15), (0.12, -2.84, 1.15), 0.075, 0.075, segs=8, mat_idx=2, uv_layer=uv)
    add_cyl(bm, (0, -2.86, 0.16), (0, -2.82, 1.16), 0.068, 0.075, segs=8, mat_idx=2, uv_layer=uv)

    # Рулевая рубка прочно опирается прямо на палубу (z=0.14..1.38 — без воздушных зазоров!)
    add_box(bm, (0, 1.30, 0.76), (1.22, 1.04, 1.16), (0, 0, 0), 0, uv, bevel=0.025)
    add_box(bm, (0, 1.24, 1.36), (1.36, 1.20, 0.10), (0.04, 0, 0), 5, uv)
    add_box(bm, (0, 0.78, 1.00), (0.90, 0.06, 0.38), (0, 0, 0), 4, uv, atlas=(2, 2))
    add_box(bm, (0, 1.82, 0.78), (0.58, 0.05, 0.92), (0, 0, 0), 1, uv)
    for sx in (-0.61, 0.61):
        add_box(bm, (sx, 1.26, 1.00), (0.05, 0.52, 0.36), (0, 0, 0), 4, uv, atlas=(2, 2))
    add_cyl(bm, (0.46, 1.66, 0.85), (0.50, 1.72, 2.02), 0.058, 0.05, segs=10, mat_idx=0, uv_layer=uv)
    add_cyl(bm, (-0.36, 1.40, 1.38), (-0.38, 1.42, 2.85), 0.028, 0.016, segs=6, mat_idx=2, uv_layer=uv)
    for rz in (1.66, 1.96, 2.26, 2.56):
        add_cyl(bm, (-0.52, 1.41, rz), (-0.22, 1.41, rz), 0.014, 0.014, segs=6, mat_idx=2, uv_layer=uv)

    # Подвесной дизельный мотор на транце
    add_box(bm, (0, 2.80, 0.62), (0.28, 0.24, 0.32), (0, 0, 0), 2, uv)
    add_box(bm, (0, 2.98, 0.68), (0.42, 0.46, 0.48), (0, 0, 0), 0, uv, bevel=0.03)
    add_cyl(bm, (0, 2.96, -0.14), (0, 2.96, 0.50), 0.075, 0.095, segs=10, mat_idx=0, uv_layer=uv)

    # Твёрдый объёмный брезент груза (толщина 0.05 м без сквозного куллинга!) + верёвки
    def tarp_z(u, v):
        sx = math.sin(u * math.pi)
        sy = math.sin(v * math.pi)
        plateau = (1.0 - max(0.0, abs(u - 0.5) * 2.0 - 0.55) / 0.45) * (1.0 - max(0.0, abs(v - 0.5) * 2.0 - 0.55) / 0.45)
        h = 0.27 + 0.60 * (max(0.0, plateau) ** 0.55) + 0.07 * sx * sy
        crease = 0.022 * math.sin(u * 6.0 * math.pi + v * 3.0) * sx
        return h + crease

    add_crate(bm, (0.0, -0.94, 0.24), (0.94, 1.08, 0.44), yaw=0.0, mat_wood=1, mat_atlas=4, uv_layer=uv)
    nx_t, ny_t = 9, 9
    top_v, bot_v = [], []
    for j in range(ny_t):
        v = j / (ny_t - 1.0)
        py = -1.62 + v * 1.38
        row_t, row_b = [], []
        for i in range(nx_t):
            u = i / (nx_t - 1.0)
            px = -0.62 + u * 1.24
            hz = tarp_z(u, v)
            row_t.append(bm.verts.new((px, py, hz)))
            row_b.append(bm.verts.new((px, py, hz - 0.045)))
        top_v.append(row_t)
        bot_v.append(row_b)
    tarp_f = []
    for j in range(ny_t - 1):
        for i in range(nx_t - 1):
            tarp_f.append(bm.faces.new((top_v[j][i], top_v[j][i + 1], top_v[j + 1][i + 1], top_v[j + 1][i])))
            tarp_f.append(bm.faces.new((bot_v[j][i], bot_v[j + 1][i], bot_v[j + 1][i + 1], bot_v[j][i + 1])))
    for i in range(nx_t - 1):
        tarp_f.append(bm.faces.new((top_v[0][i], bot_v[0][i], bot_v[0][i + 1], top_v[0][i + 1])))
        tarp_f.append(bm.faces.new((top_v[-1][i], top_v[-1][i + 1], bot_v[-1][i + 1], bot_v[-1][i])))
    for j in range(ny_t - 1):
        tarp_f.append(bm.faces.new((top_v[j][0], top_v[j + 1][0], bot_v[j + 1][0], bot_v[j][0])))
        tarp_f.append(bm.faces.new((top_v[j][-1], bot_v[j][-1], bot_v[j + 1][-1], top_v[j + 1][-1])))
    bmesh.ops.recalc_face_normals(bm, faces=tarp_f)
    assign_mat(tarp_f, 4, smooth=False)
    set_atlas_uv(bm, uv, tarp_f, 1, 1, per_face=False)

    for u_start, v_start, u_end, v_end in ((0.06, 0.15, 0.94, 0.85), (0.06, 0.85, 0.94, 0.15), (0.50, 0.02, 0.50, 0.98)):
        pts = []
        for s in range(11):
            t = s / 10.0
            uu = u_start + (u_end - u_start) * t
            vv = v_start + (v_end - v_start) * t
            pts.append((-0.62 + uu * 1.24, -1.62 + vv * 1.38, tarp_z(uu, vv) + 0.018))
        add_tube_path(bm, pts, 0.018, segs=6, mat_idx=4, uv_layer=uv, atlas=(1, 3))

    add_crate(bm, (0.0, 0.02, 0.24), (0.76, 0.58, 0.46), yaw=0.04, mat_wood=1, mat_atlas=4, uv_layer=uv)
    add_barrel(bm, (-0.38, 0.58, 0.24), radius=0.25, height=0.72, mat_body=5, mat_hoop=2, uv_layer=uv)
    add_barrel(bm, (0.36, 0.54, 0.24), radius=0.25, height=0.72, mat_body=0, mat_hoop=2, uv_layer=uv)
    add_rope_coil(bm, (0.0, -2.14, 0.72), 0.22, 0.12, turns=3.0, tube_r=0.022, mat_idx=4, uv_layer=uv)

    # Покрышки-кранцы плотно на внешней стороне бортов
    for fy, hx in ((-1.10, 0.88), (0.35, 1.15), (1.60, 1.07)):
        for side in (-1, 1):
            add_cyl(bm, (side * (hx - 0.04), fy, 0.38), (side * (hx + 0.12), fy, 0.38), 0.21, 0.21, segs=12, mat_idx=4, uv_layer=uv, atlas=(1, 2))

    obj = create_mesh_obj('BaseBoat', bm, mat_list)
    export_fbx([obj], 'BaseBoat.fbx')


# ==============================================================================
# 5. СКЛАД (BaseStash.fbx): тёплый терракотовый контейнер, резной сундук, ящики, стеллаж
# ==============================================================================
def build_stash():
    mats = reset_scene()
    mat_list = [
        mats['BaseContainerRust'], mats['BaseWood'], mats['BaseDarkWood'],
        mats['BaseRustMetal'], mats['BaseCopperBrass'], mats['BasePropsAtlas'],
    ]
    bm = bmesh.new()
    uv = ensure_uv(bm)

    cw, cd, ch = 2.45, 4.65, 2.48
    # Пол, крыша с рёбрами, задняя стенка, гофрированные боковые стены. Пол чуть уже стен, иначе их грани
    # лежат в одной плоскости и мерцают.
    add_box(bm, (0, 0, 0.07), (cw - 0.02, cd - 0.02, 0.14), (0, 0, 0), 2, uv)
    add_box(bm, (0, 0, ch - 0.06), (cw, cd, 0.12), (0, 0, 0), 0, uv)
    add_box(bm, (0, cd * 0.5 - 0.06, ch * 0.5), (cw, 0.12, ch), (0, 0, 0), 0, uv)
    for sx in (-cw * 0.5 + 0.06, cw * 0.5 - 0.06):
        add_box(bm, (sx, 0, ch * 0.5), (0.12, cd, ch), (0, 0, 0), 0, uv)
        for ry in [(-cd * 0.44 + k * 0.36) for k in range(12)]:
            add_box(bm, (sx + (0.045 if sx > 0 else -0.045), ry, ch * 0.5), (0.055, 0.12, ch - 0.18), (0, 0, 0), 0, uv)
    for sx in (-cw * 0.48, cw * 0.48):
        for sy in (-cd * 0.48, cd * 0.48):
            add_box(bm, (sx, sy, ch * 0.5), (0.16, 0.16, ch + 0.04), (0, 0, 0), 0, uv)

    # Открытые двери с запорными штангами
    door_w, door_h = cw * 0.48, ch - 0.22
    for ang_deg, sx_sign in ((-116, -1), (124, 1)):
        ang = math.radians(ang_deg)
        hinge = Vector((sx_sign * cw * 0.47, -cd * 0.48, ch * 0.5))
        dir_x = -sx_sign * door_w * 0.5
        dc = hinge + Euler((0, 0, ang), 'XYZ').to_matrix() @ Vector((dir_x, 0, 0))
        add_box(bm, dc, (door_w, 0.08, door_h), (0, 0, ang), 0, uv)
        bar_c = dc + Euler((0, 0, ang), 'XYZ').to_matrix() @ Vector((0, 0.05, 0))
        add_cyl(bm, bar_c - Vector((0, 0, door_h * 0.46)), bar_c + Vector((0, 0, door_h * 0.46)), 0.02, 0.02, segs=6, mat_idx=3, uv_layer=uv)

    # Деревянный настил-трап у входа (min_z >= 0)
    add_box(bm, (0, -cd * 0.5 - 0.36, 0.10), (1.85, 0.78, 0.07), (math.radians(9.0), 0, 0), 1, uv)

    # Богато окованный деревянно-железный сундук перед входом справа (с зазором от стенки контейнера)
    add_iron_chest(bm, (2.06, -1.68, 0.0), math.radians(10), 2, 3, 4, 5, uv)

    # Стеллаж внутри слева: с батареями, коробками, фильтрами и кабелем
    sx, sy = -0.68, 0.65
    for px in (-0.38, 0.38):
        for py in (-0.95, 0.95):
            add_box(bm, (sx + px, sy + py, 1.02), (0.06, 0.06, 1.95), (0, 0, 0), 3, uv)
    for sz in (0.35, 0.95, 1.55):
        add_box(bm, (sx, sy, sz), (0.80, 1.96, 0.05), (0, 0, 0), 1, uv)
    add_box(bm, (sx, sy - 0.45, 0.56), (0.42, 0.55, 0.36), (0, 0, 0), 5, uv, atlas=(0, 1))
    add_box(bm, (sx, sy + 0.35, 1.16), (0.45, 0.60, 0.36), (0, 0, 0.1), 5, uv, atlas=(0, 1))
    add_cyl(bm, (sx, sy - 0.35, 1.58), (sx, sy - 0.35, 1.92), 0.22, 0.22, segs=12, mat_idx=4, uv_layer=uv)

    # Ящики внутри + ящики снаружи + бочка + канат + рюкзаки + два ящика на крыше
    add_crate(bm, (0.55, 1.10, 0.14), (0.95, 0.95, 0.85), yaw=0.08, mat_wood=1, mat_atlas=5, uv_layer=uv)
    add_crate(bm, (0.52, 1.08, 0.99), (0.72, 0.72, 0.68), yaw=-0.16, mat_wood=1, mat_atlas=5, uv_layer=uv)
    add_crate(bm, (0.55, -0.45, 0.14), (0.85, 0.85, 0.76), yaw=-0.05, mat_wood=1, mat_atlas=5, uv_layer=uv)
    add_crate(bm, (-1.62, 1.10, 0.0), (0.92, 0.92, 0.84), yaw=0.14, mat_wood=1, mat_atlas=5, uv_layer=uv)
    add_barrel(bm, (1.68, 0.45, 0.0), radius=0.30, height=0.84, mat_body=3, mat_hoop=2, uv_layer=uv)
    add_rope_coil(bm, (-0.55, -1.65, 0.14), 0.26, 0.14, turns=3.0, tube_r=0.025, mat_idx=5, uv_layer=uv)
    add_box(bm, (-1.08, -0.85, 1.56), (0.06, 1.10, 0.12), (0, 0, 0), 1, uv)
    for by in (-1.2, -0.5):
        add_box(bm, (-0.98, by, 1.52), (0.28, 0.42, 0.54), (0, 0.08, 0), 5, uv, atlas=(3, 0), bevel=0.04)
        add_box(bm, (-0.92, by, 1.76), (0.26, 0.40, 0.10), (0, 0.12, 0), 5, uv, atlas=(3, 0))
        add_box(bm, (-0.82, by, 1.62), (0.04, 0.08, 0.08), (0, 0, 0), 4, uv)

    # Два ящика на крыше (как на концепте #1)
    add_crate(bm, (-0.42, 0.35, ch), (0.86, 0.86, 0.64), yaw=0.20, mat_wood=1, mat_atlas=5, uv_layer=uv)
    add_crate(bm, (0.46, -0.15, ch), (0.64, 0.64, 0.48), yaw=-0.12, mat_wood=1, mat_atlas=5, uv_layer=uv)

    obj = create_mesh_obj('BaseStash', bm, mat_list)
    export_fbx([obj], 'BaseStash.fbx')


# ==============================================================================
# 6. МАСТЕРСКАЯ И ВЕТРЯК (BaseWorkbench.fbx): солома AlphaClip, ферма ветряка, чертежи, опреснитель
# ==============================================================================
def build_workbench():
    mats = reset_scene()
    mat_list = [
        mats['BaseWood'], mats['BaseDarkWood'], mats['BaseRustMetal'],
        mats['BaseSolarTech'], mats['BaseCopperBrass'], mats['BasePropsAtlas'],
        mats['BaseLamp'], mats['BaseThatch'], mats['BaseBlueprintBoard'],
    ]
    bm = bmesh.new()
    uv = ensure_uv(bm)

    # Навес 7.6 м (x=-3.8..+3.8), глубина 3.2 м (передняя сторона -Y, задняя +Y)
    post_xs = (-3.6, -0.1, 3.4)
    for px in post_xs:
        add_box(bm, (px, -1.55, 1.42), (0.18, 0.18, 2.84), (0, 0, 0), 1, uv)
        add_box(bm, (px, 1.55, 1.68), (0.18, 0.18, 3.36), (0, 0, 0), 1, uv)
        add_box(bm, (px, 0.0, 3.10), (0.14, 3.65, 0.18), (math.radians(9.5), 0, 0), 1, uv)
        add_cyl(bm, (px, -1.55, 2.30), (px, -1.05, 2.80), 0.06, 0.06, segs=6, mat_idx=1, uv_layer=uv)
    for py in (-1.55, 0.0, 1.55):
        add_box(bm, (-0.1, py, 2.91 + (py + 1.55) * 0.168), (7.6, 0.14, 0.14), (0, 0, 0), 1, uv)

    # Гофрированные перекрывающиеся листы крыши (ржавые + светлая оцинковка)
    for k in range(8):
        sx = -3.45 + k * 0.98
        add_box(bm, (sx, 0.0, 3.24 + (k % 2) * 0.015), (1.04, 3.68, 0.055), (math.radians(9.5), 0.02 if k % 2 else -0.015, 0), 2, uv)

    # Рваная бахрома пальмовой соломы (v=0 внизу на свисающем крае, v=1 сверху под самым козырьком кровли!)
    for k in range(6):
        x0 = -3.95 + k * 1.30
        x1 = x0 + 1.38
        add_card(bm, ((x0, -2.38, 2.58), (x1, -2.38, 2.58), (x1, -1.78, 2.89), (x0, -1.78, 2.89)), 7, uv, bend=0.06)
        add_card(bm, ((x0 + 0.08, -2.26, 2.54), (x1 - 0.04, -2.26, 2.54), (x1 - 0.04, -1.62, 2.91), (x0 + 0.08, -1.62, 2.91)), 7, uv, bend=0.08)

    # Деревянный помост пола (из чётких досок с зазором)
    for k in range(14):
        py = -1.48 + k * 0.23
        add_box(bm, (-0.1, py, 0.04), (7.4, 0.20, 0.08), (0, 0, 0), 0, uv, bevel=0.008)

    # Две солнечные панели на крыше + аккумуляторы + толстые кабели
    for spx in (-1.65, 0.75):
        add_box(bm, (spx, -0.05, 3.58), (1.68, 1.10, 0.06), (math.radians(24), 0, 0), 2, uv)
        add_box(bm, (spx, -0.05, 3.61), (1.58, 1.00, 0.03), (math.radians(24), 0, 0), 3, uv)
        for ox in (-0.62, 0.62):
            add_box(bm, (spx + ox, -0.35, 3.30), (0.08, 0.08, 0.34), (0, 0, 0), 2, uv)
            add_box(bm, (spx + ox, 0.24, 3.53), (0.08, 0.08, 0.62), (0, 0, 0), 2, uv)
    for bx_bat in (2.05, 2.58):
        add_box(bm, (bx_bat, 0.72, 3.44), (0.48, 0.35, 0.28), (0, 0, 0), 5, uv, atlas=(0, 1))
        add_cyl(bm, (bx_bat - 0.12, 0.72, 3.58), (bx_bat - 0.12, 0.72, 3.64), 0.022, 0.022, segs=6, mat_idx=4, uv_layer=uv)
        add_cyl(bm, (bx_bat + 0.12, 0.72, 3.58), (bx_bat + 0.12, 0.72, 3.64), 0.022, 0.022, segs=6, mat_idx=4, uv_layer=uv)
    add_tube_path(bm, [(-1.2, 0.30, 3.38), (0.3, 0.55, 3.28), (2.05, 0.68, 3.50)], 0.024, segs=6, mat_idx=2, uv_layer=uv)
    add_tube_path(bm, [(0.8, 0.35, 3.38), (1.6, 0.65, 3.32), (2.55, 0.70, 3.52)], 0.020, segs=6, mat_idx=4, uv_layer=uv)

    # Ажурная 4-ногая решётчатая башня ветряка справа на крыше (как на концепте #1!)
    hx, hy, hz = 3.25, 1.05, 5.45
    hub_pos = Vector((hx, hy, hz))
    base_pts = [(hx - 0.45, hy - 0.45, 3.35), (hx + 0.45, hy - 0.45, 3.35), (hx + 0.45, hy + 0.45, 3.35), (hx - 0.45, hy + 0.45, 3.35)]
    top_pts = [(hx - 0.11, hy - 0.11, hz - 0.08), (hx + 0.11, hy - 0.11, hz - 0.08), (hx + 0.11, hy + 0.11, hz - 0.08), (hx - 0.11, hy + 0.11, hz - 0.08)]
    for b_p, t_p in zip(base_pts, top_pts):
        add_cyl(bm, b_p, t_p, 0.036, 0.026, segs=6, mat_idx=2, uv_layer=uv)
    for lvl in (0.32, 0.66):
        ring_p = [Vector(base_pts[k]).lerp(Vector(top_pts[k]), lvl) for k in range(4)]
        for k in range(4):
            add_cyl(bm, ring_p[k], ring_p[(k + 1) % 4], 0.018, 0.018, segs=5, mat_idx=2, uv_layer=uv)
            add_cyl(bm, ring_p[k], Vector(base_pts[(k + 1) % 4]).lerp(Vector(top_pts[(k + 1) % 4]), lvl - 0.28), 0.014, 0.014, segs=5, mat_idx=2, uv_layer=uv)
    add_box(bm, hub_pos + Vector((0, 0.24, 0)), (0.28, 0.50, 0.26), (0, 0, 0), 2, uv)

    # Главный верстак с тисками, инструментом и полкой
    bx, by = -0.6, 0.25
    for lx in (-1.15, 1.15):
        for ly in (-0.45, 0.45):
            add_box(bm, (bx + lx, by + ly, 0.46), (0.12, 0.12, 0.88), (0, 0, 0), 1, uv)
    add_box(bm, (bx, by, 0.24), (2.40, 0.92, 0.06), (0, 0, 0), 0, uv)
    add_box(bm, (bx, by, 0.92), (2.65, 1.12, 0.09), (0, 0, 0), 0, uv, bevel=0.015)

    # Слесарные тиски на левом углу
    vx, vy, vz = bx - 0.92, by - 0.42, 0.96
    add_box(bm, (vx, vy, vz + 0.08), (0.22, 0.28, 0.16), (0, 0, 0), 5, uv, atlas=(1, 0))
    add_box(bm, (vx, vy - 0.16, vz + 0.16), (0.22, 0.08, 0.14), (0, 0, 0), 5, uv, atlas=(1, 0))
    add_cyl(bm, (vx, vy - 0.26, vz + 0.09), (vx, vy + 0.18, vz + 0.09), 0.025, 0.025, segs=8, mat_idx=2, uv_layer=uv)
    add_cyl(bm, (vx - 0.14, vy - 0.26, vz + 0.09), (vx + 0.14, vy - 0.26, vz + 0.09), 0.014, 0.014, segs=6, mat_idx=2, uv_layer=uv)

    # Наковальня на толстом пне + сундук перед верстаком (как на концепте #2!)
    ax, ay = 1.05, -0.45
    add_cyl(bm, (ax, ay, 0.08), (ax, ay, 0.62), 0.28, 0.26, segs=12, mat_idx=1, uv_layer=uv)
    add_box(bm, (ax, ay, 0.68), (0.42, 0.30, 0.10), (0, 0, 0.15), 5, uv, atlas=(1, 0))
    add_box(bm, (ax, ay, 0.82), (0.26, 0.18, 0.18), (0, 0, 0.15), 5, uv, atlas=(1, 0))
    add_box(bm, (ax, ay, 0.94), (0.58, 0.22, 0.12), (0, 0, 0.15), 5, uv, atlas=(1, 0), bevel=0.015)
    add_cyl(bm, (ax + 0.28, ay + 0.04, 0.94), (ax + 0.56, ay + 0.08, 0.96), 0.075, 0.015, segs=10, mat_idx=5, uv_layer=uv, atlas=(1, 0))

    # Доска с реальными чертежами (BaseBlueprintBoard) + тёплая люминесцентная лампа над ней
    board_faces = add_box(bm, (-1.65, 1.38, 1.75), (2.15, 0.06, 1.25), (0, 0, 0), 8, uv)
    bf = [f for f in board_faces if f.normal.y < -0.7]
    if bf:
        set_planar_uv_bounds(bm, uv, bf)
    add_box(bm, (-1.65, 1.24, 2.48), (1.35, 0.12, 0.07), (0, 0, 0), 2, uv)
    add_box(bm, (-1.65, 1.24, 2.44), (1.20, 0.06, 0.04), (0, 0, 0), 6, uv)
    # Подвесная лампа над верстаком
    add_cyl(bm, (bx, by, 2.55), (bx, by, 2.95), 0.015, 0.015, segs=6, mat_idx=2, uv_layer=uv)
    add_cyl(bm, (bx, by, 2.42), (bx, by, 2.56), 0.24, 0.07, segs=12, mat_idx=2, uv_layer=uv)
    add_sphere(bm, (bx, by, 2.40), 0.08, segs=10, rings=7, mat_idx=6, uv_layer=uv)

    # Оружейная стойка + столик радиостанции + ящики + моток троса на переднем правом столбе!
    add_box(bm, (-2.85, 0.95, 0.95), (0.95, 0.28, 1.75), (0, 0, 0), 1, uv)
    for gx in (-3.10, -2.85, -2.60):
        add_box(bm, (gx, 0.85, 0.62), (0.05, 0.12, 0.42), (0.14, 0, 0), 1, uv)
        add_box(bm, (gx, 0.81, 0.92), (0.045, 0.09, 0.34), (0.14, 0, 0), 2, uv)
        add_cyl(bm, (gx, 0.78, 1.05), (gx, 0.73, 1.48), 0.015, 0.013, segs=6, mat_idx=2, uv_layer=uv)
    for lx in (0.55, 1.35):
        for ly in (1.02, 1.48):
            add_box(bm, (lx, ly, 0.48), (0.08, 0.08, 0.82), (0, 0, 0), 1, uv)
    add_box(bm, (0.95, 1.25, 0.89), (0.98, 0.62, 0.06), (0, 0, 0), 0, uv)
    add_box(bm, (0.95, 1.25, 1.24), (0.86, 0.52, 0.64), (0, 0, 0), 5, uv, atlas=(0, 1))
    add_cyl(bm, (1.28, 1.42, 1.56), (1.30, 1.44, 2.38), 0.015, 0.008, segs=6, mat_idx=2, uv_layer=uv)
    add_crate(bm, (-3.15, -0.75, 0.08), (0.72, 0.68, 0.56), yaw=0.14, mat_wood=0, mat_atlas=5, uv_layer=uv)
    # Кованый сундук перед верстаком (как на концепте #2!) и бухта троса у столба
    add_iron_chest(bm, (-2.05, -1.02, 0.08), math.radians(6), 0, 2, 4, 5, uv)
    add_rope_coil(bm, (-3.20, -1.42, 0.08), 0.22, 0.10, turns=3.0, tube_r=0.022, mat_idx=5, uv_layer=uv)

    # Медный опреснитель воды с манометром и змеевиком + 3 деревянные бочки
    dx, dy = 2.28, 0.15
    add_box(bm, (dx, dy, 0.20), (0.78, 0.78, 0.36), (0, 0, 0), 2, uv)
    add_cyl(bm, (dx, dy, 0.38), (dx, dy, 1.48), 0.32, 0.30, segs=14, mat_idx=4, uv_layer=uv)
    add_cyl(bm, (dx, dy, 1.48), (dx, dy, 1.72), 0.30, 0.10, segs=14, mat_idx=4, uv_layer=uv)
    add_cyl(bm, (dx, dy - 0.34, 1.05), (dx, dy - 0.40, 1.05), 0.10, 0.10, segs=12, mat_idx=2, uv_layer=uv)  # манометр
    coil_pts = []
    for i in range(60):
        t = i / 59.0
        ang = t * 5.0 * 2.0 * math.pi
        coil_pts.append((dx + 0.58 + math.cos(ang) * 0.14, dy + math.sin(ang) * 0.14, 0.55 + t * 0.95))
    add_tube_path(bm, coil_pts, 0.026, segs=6, mat_idx=4, uv_layer=uv)
    add_tube_path(bm, [(dx, dy, 1.70), (dx + 0.58, dy, 1.70), (dx + 0.58, dy, 1.50)], 0.03, segs=6, mat_idx=4, uv_layer=uv)
    add_barrel(bm, (3.02, -0.55, 0.08), radius=0.31, height=0.86, mat_body=1, mat_hoop=2, uv_layer=uv)
    add_barrel(bm, (2.42, -0.88, 0.08), radius=0.28, height=0.78, mat_body=1, mat_hoop=2, uv_layer=uv)

    bench_obj = create_mesh_obj('BaseWorkbench', bm, mat_list)

    # 8-лопастный ротор ветряка (плоский по оси Y, центр ровно в hub_pos)
    bm_r = bmesh.new()
    uv_r = ensure_uv(bm_r)
    add_cyl(bm_r, (0, -0.20, 0), (0, 0.14, 0), 0.15, 0.14, segs=12, mat_idx=0, uv_layer=uv_r)
    for k in range(8):
        ang = k * math.pi / 4.0
        ca, sa = math.cos(ang), math.sin(ang)
        p_mid = Vector((ca * 0.62, -0.08, sa * 0.62))
        add_cyl(bm_r, (0, -0.06, 0), (ca * 1.04, -0.08, sa * 1.04), 0.022, 0.016, segs=6, mat_idx=0, uv_layer=uv_r)
        add_box(bm_r, p_mid, (0.76, 0.022, 0.22), (math.radians(22), -ang, 0), 1, uv_r)
    rotor_obj = create_mesh_obj('WindTurbineRotor', bm_r, [mats['BaseRustMetal'], mats['BaseWood']], parent=bench_obj)
    rotor_obj.location = hub_pos

    export_fbx([bench_obj, rotor_obj], 'BaseWorkbench.fbx')


# ==============================================================================
# 7. ТОРГОВЕЦ (BaseTrader.fbx): детализированная лавка и живой стилизованный NPC
# ==============================================================================
def _add_trader_npc(bm, uv, tx, ty, tz, mat_cloth, mat_atlas):
    # Стилизованный живой торговец: естественная посадка, рубаха, кожаный жилет, шейный платок, голова в бандане, руки на прилавке
    for lx in (-0.12, 0.12):
        add_cyl(bm, (tx + lx, ty + 0.04, tz), (tx + lx, ty + 0.04, tz + 0.84), 0.095, 0.115, segs=12, mat_idx=mat_atlas, uv_layer=uv, atlas=(2, 0))
    add_cyl(bm, (tx, ty + 0.02, tz + 0.80), (tx, ty - 0.01, tz + 1.12), 0.17, 0.215, segs=14, mat_idx=mat_atlas, uv_layer=uv, atlas=(2, 0))
    add_cyl(bm, (tx, ty - 0.01, tz + 1.10), (tx, ty - 0.03, tz + 1.38), 0.215, 0.235, segs=14, mat_idx=mat_atlas, uv_layer=uv, atlas=(2, 0))
    # Полы жилета по бокам, не закрывая грудь целиком
    for vx in (-0.13, 0.13):
        add_box(bm, (tx + vx, ty - 0.02, tz + 1.14), (0.20, 0.36, 0.48), (0.04, 0, 0), mat_atlas, uv, atlas=(3, 0), bevel=0.02, smooth=True)
    # Воротник и узелок шейного платка + шея
    add_cyl(bm, (tx, ty - 0.03, tz + 1.37), (tx, ty - 0.04, tz + 1.45), 0.105, 0.088, segs=12, mat_idx=mat_cloth, uv_layer=uv)
    add_cyl(bm, (tx, ty - 0.04, tz + 1.41), (tx, ty - 0.05, tz + 1.54), 0.068, 0.064, segs=12, mat_idx=mat_atlas, uv_layer=uv, atlas=(3, 1))
    # Голова, мягкий сферический нос (без тёмных артефактов фаски), глаза, скулы, щетина и бандана
    head_c = Vector((tx, ty - 0.06, tz + 1.64))
    add_sphere(bm, head_c, (0.106, 0.116, 0.134), segs=16, rings=12, mat_idx=mat_atlas, uv_layer=uv, atlas=(3, 1))
    add_sphere(bm, head_c + Vector((0, -0.025, -0.045)), (0.088, 0.095, 0.075), segs=14, rings=10, mat_idx=mat_atlas, uv_layer=uv, atlas=(3, 1))
    add_sphere(bm, head_c + Vector((0, -0.115, -0.008)), (0.016, 0.024, 0.026), segs=10, rings=8, mat_idx=mat_atlas, uv_layer=uv, atlas=(3, 1))
    for ex_eye in (-0.038, 0.038):
        add_sphere(bm, head_c + Vector((ex_eye, -0.104, 0.020)), (0.011, 0.010, 0.010), segs=8, rings=6, mat_idx=mat_atlas, uv_layer=uv, atlas=(3, 0))
    add_sphere(bm, head_c + Vector((0, -0.055, -0.062)), (0.078, 0.065, 0.052), segs=14, rings=8, mat_idx=mat_atlas, uv_layer=uv, atlas=(3, 0))
    for ex in (-0.098, 0.098):
        add_sphere(bm, head_c + Vector((ex, 0.0, -0.005)), (0.020, 0.030, 0.040), segs=8, rings=6, mat_idx=mat_atlas, uv_layer=uv, atlas=(3, 1))
    # Бандана, плотно облегающая лоб и макушку, с висящими концами сзади
    add_sphere(bm, head_c + Vector((0, 0.006, 0.042)), (0.112, 0.122, 0.088), segs=16, rings=10, mat_idx=mat_cloth, uv_layer=uv, rot_euler=(math.radians(-10), 0, 0))
    add_cyl(bm, head_c + Vector((0, 0.108, 0.02)), head_c + Vector((0.035, 0.185, -0.04)), 0.024, 0.012, segs=8, mat_idx=mat_cloth, uv_layer=uv)
    # Руки на прилавке
    for side in (-1, 1):
        p_sh = Vector((tx + side * 0.24, ty - 0.03, tz + 1.32))
        p_el = Vector((tx + side * 0.28, ty - 0.19, tz + 1.12))
        p_wr = Vector((tx + side * 0.18, ty - 0.49, tz + 0.96))
        add_sphere(bm, p_sh, (0.068, 0.064, 0.068), segs=10, rings=8, mat_idx=mat_atlas, uv_layer=uv, atlas=(2, 0))
        add_cyl(bm, p_sh, p_el, 0.058, 0.050, segs=10, mat_idx=mat_atlas, uv_layer=uv, atlas=(2, 0))
        add_cyl(bm, p_el, p_wr, 0.046, 0.036, segs=10, mat_idx=mat_atlas, uv_layer=uv, atlas=(3, 1))
        add_sphere(bm, p_wr + Vector((0, -0.035, -0.015)), (0.040, 0.052, 0.024), segs=10, rings=8, mat_idx=mat_atlas, uv_layer=uv, atlas=(3, 1))


def build_trader():
    mats = reset_scene()
    mat_list = [
        mats['BaseWood'], mats['BaseDarkWood'], mats['BaseCrimsonCloth'],
        mats['BaseCopperBrass'], mats['BasePropsAtlas'], mats['BaseLamp'], mats['BaseRustMetal'],
    ]
    bm = bmesh.new()
    uv = ensure_uv(bm)

    # 4 столба навеса + деревянные поперечины + перевязки верёвкой (как на обоих концептах!)
    for px in (-1.65, 1.65):
        add_cyl(bm, (px, -0.95, 0.0), (px, -0.95, 2.66), 0.075, 0.07, segs=10, mat_idx=1, uv_layer=uv)
        add_cyl(bm, (px, 1.25, 0.0), (px, 1.25, 2.38), 0.075, 0.07, segs=10, mat_idx=1, uv_layer=uv)
        add_rope_wrap(bm, (px, -0.95), 0.082, 2.48, turns=2.5, tube_r=0.014, mat_idx=4, uv_layer=uv)
    add_cyl(bm, (-1.85, -0.95, 2.58), (1.85, -0.95, 2.58), 0.055, 0.055, segs=10, mat_idx=1, uv_layer=uv)
    add_cyl(bm, (-1.85, 1.25, 2.30), (1.85, 1.25, 2.30), 0.055, 0.055, segs=10, mat_idx=1, uv_layer=uv)

    # Заплатанный провисающий красный брезентовый тент с оттяжками на колышки
    nx, ny = 10, 8
    verts = []
    for j in range(ny):
        v = j / (ny - 1.0)
        y = -1.25 + v * 2.85
        base_z = 2.75 - v * 0.36
        row = []
        for i in range(nx):
            u = i / (nx - 1.0)
            x = -1.85 + u * 3.70
            sag = -0.09 * math.sin(u * math.pi) * math.sin(v * math.pi)
            ripple = 0.02 * math.sin(u * 4.0 * math.pi)
            row.append(bm.verts.new((x, y, base_z + sag + ripple)))
        verts.append(row)
    tent_faces = []
    for j in range(ny - 1):
        for i in range(nx - 1):
            tent_faces.append(bm.faces.new((verts[j][i], verts[j][i + 1], verts[j + 1][i + 1], verts[j + 1][i])))
    bmesh.ops.recalc_face_normals(bm, faces=tent_faces)
    assign_mat(tent_faces, 2, smooth=True)
    set_box_uv(bm, uv, tent_faces, 0.45)
    add_box(bm, (0, -1.25, 2.54), (3.70, 0.03, 0.22), (0.05, 0, 0), 2, uv)
    for sx in (-1, 1):
        add_tube_path(bm, [(sx * 1.80, -1.25, 2.62), (sx * 2.25, -1.65, 0.02)], 0.012, segs=5, mat_idx=4, uv_layer=uv, atlas=(1, 3))

    # Прилавок из отдельных досок, красная дорожка-скатерть и открытый стеллаж с банками сзади!
    add_box(bm, (0, -0.52, 0.48), (3.06, 0.78, 0.94), (0, 0, 0), 1, uv)
    for pk in range(10):
        px = -1.40 + pk * 0.31
        add_box(bm, (px, -0.94, 0.48), (0.28, 0.06, 0.94), (0, 0, 0), 0, uv, bevel=0.006)
    add_box(bm, (0, -0.55, 0.99), (3.24, 1.02, 0.08), (0, 0, 0), 0, uv, bevel=0.01)
    # Красная передняя драпировка прилавка строго под столешницей (не торчит наверх через товары!)
    add_box(bm, (0, -0.99, 0.72), (1.35, 0.06, 0.46), (0, 0, 0), 2, uv)
    # Открытый задний стеллаж (тонкая стенка позади на y=1.18, полки выдвинуты до y=0.72 — банки полностью видны!)
    add_box(bm, (0, 1.19, 0.98), (2.86, 0.06, 1.92), (0, 0, 0), 1, uv)
    for sx_post in (-1.40, 0.0, 1.40):
        add_box(bm, (sx_post, 0.96, 0.98), (0.08, 0.48, 1.92), (0, 0, 0), 1, uv)
    for sz in (0.62, 1.10, 1.56):
        add_box(bm, (0, 0.96, sz), (2.84, 0.46, 0.05), (0, 0, 0), 0, uv)

    # Товары на прилавке и у стойки: ящики патронов, аптечка с крестом, синие фильтры с трубкой, весы, банки
    add_box(bm, (-1.12, -0.58, 1.14), (0.48, 0.30, 0.22), (0, 0, 0.12), 4, uv, atlas=(0, 1))
    add_box(bm, (-0.74, -0.45, 1.12), (0.42, 0.28, 0.18), (0, 0, -0.08), 4, uv, atlas=(0, 1))
    add_box(bm, (1.12, -1.26, 0.14), (0.56, 0.34, 0.28), (0, 0, -0.15), 4, uv, atlas=(0, 1))  # ящик перед прилавком на песке
    add_box(bm, (-0.28, -0.58, 1.11), (0.36, 0.28, 0.16), (0, 0, 0.05), 4, uv, atlas=(0, 3))
    add_cyl(bm, (0.28, -0.60, 1.03), (0.28, -0.60, 1.38), 0.09, 0.09, segs=12, mat_idx=4, uv_layer=uv, atlas=(0, 2))
    add_cyl(bm, (0.50, -0.52, 1.03), (0.50, -0.52, 1.38), 0.09, 0.09, segs=12, mat_idx=4, uv_layer=uv, atlas=(0, 2))
    add_tube_path(bm, [(0.28, -0.60, 1.40), (0.39, -0.56, 1.46), (0.50, -0.52, 1.40)], 0.015, segs=6, mat_idx=6, uv_layer=uv)

    sx, sy = 1.05, -0.56
    add_cyl(bm, (sx, sy, 1.03), (sx, sy, 1.06), 0.12, 0.10, segs=12, mat_idx=3, uv_layer=uv)
    add_cyl(bm, (sx, sy, 1.06), (sx, sy, 1.44), 0.022, 0.016, segs=10, mat_idx=3, uv_layer=uv)
    add_box(bm, (sx, sy, 1.43), (0.44, 0.025, 0.025), (0, 0, 0.15), 3, uv)
    for ox in (-0.19, 0.19):
        add_cyl(bm, (sx + ox, sy, 1.18), (sx + ox, sy, 1.21), 0.10, 0.08, segs=12, mat_idx=3, uv_layer=uv)
        add_cyl(bm, (sx + ox, sy, 1.21), (sx + ox, sy, 1.43), 0.008, 0.008, segs=5, mat_idx=3, uv_layer=uv)

    for jx in (-1.05, -0.68, -0.30, 0.32, 0.70, 1.06):
        add_cyl(bm, (jx, 0.90, 1.12), (jx, 0.90, 1.38), 0.085, 0.085, segs=12, mat_idx=4, uv_layer=uv, atlas=(2, 1))
        add_cyl(bm, (jx, 0.90, 1.38), (jx, 0.90, 1.42), 0.072, 0.072, segs=10, mat_idx=3, uv_layer=uv)
        add_cyl(bm, (jx, 0.90, 1.58), (jx, 0.90, 1.82), 0.075, 0.075, segs=12, mat_idx=4, uv_layer=uv, atlas=(2, 1))
        add_cyl(bm, (jx, 0.90, 1.82), (jx, 0.90, 1.85), 0.062, 0.062, segs=10, mat_idx=3, uv_layer=uv)
    add_cyl(bm, (0.68, -0.58, 1.03), (0.68, -0.58, 1.24), 0.07, 0.07, segs=10, mat_idx=4, uv_layer=uv, atlas=(2, 1))
    add_cyl(bm, (0.68, -0.58, 1.24), (0.68, -0.58, 1.27), 0.058, 0.058, segs=10, mat_idx=3, uv_layer=uv)

    for lx in (-1.35, 1.35):
        add_cyl(bm, (lx, -0.95, 2.25), (lx, -0.95, 2.55), 0.012, 0.012, segs=6, mat_idx=6, uv_layer=uv)
        add_cyl(bm, (lx, -0.95, 2.18), (lx, -0.95, 2.26), 0.12, 0.04, segs=10, mat_idx=3, uv_layer=uv)
        add_sphere(bm, (lx, -0.95, 2.09), 0.075, segs=10, rings=7, mat_idx=5, uv_layer=uv)
        add_cyl(bm, (lx, -0.95, 1.98), (lx, -0.95, 2.02), 0.10, 0.11, segs=10, mat_idx=3, uv_layer=uv)

    add_crate(bm, (-2.05, -0.45, 0.0), (0.68, 0.68, 0.56), yaw=0.2, mat_wood=0, mat_atlas=4, uv_layer=uv)
    add_barrel(bm, (2.02, -0.35, 0.0), radius=0.28, height=0.78, mat_body=0, mat_hoop=6, uv_layer=uv)

    add_box(bm, (-0.10, 0.18, 0.05), (1.20, 0.70, 0.10), (0, 0, 0), 0, uv)
    _add_trader_npc(bm, uv, -0.10, 0.12, 0.10, 2, 4)

    obj = create_mesh_obj('BaseTrader', bm, mat_list)
    export_fbx([obj], 'BaseTrader.fbx')


# ==============================================================================
# 8. РАСТИТЕЛЬНОСТЬ (AlphaClip) И ДАЛЬНИЕ ОРИЕНТИРЫ ГОРИЗОНТА (BaseFloraAndHorizon.fbx)
# ==============================================================================
def build_flora_and_horizon():
    mats = reset_scene()
    mat_list = [mats['BaseDarkWood'], mats['BaseBougainvillea'], mats['BaseFoliage'], mats['BasePropsAtlas'], mats['BaseRustMetal']]

    # 1. Каскадный куст цветущей бугенвиллии (перекрещённые изогнутые карточки AlphaClip + ветки)
    bm_b = bmesh.new()
    uv_b = ensure_uv(bm_b)
    rng = random.Random(202)
    for k in range(5):
        ang = -0.75 + k * 0.375
        ox = math.sin(ang) * 0.95
        oy = math.cos(ang) * 0.25
        top_l = (ox - 0.52, -0.04, 0.55 + rng.uniform(-0.1, 0.15))
        top_r = (ox + 0.52, 0.08, 0.55 + rng.uniform(-0.1, 0.15))
        bot_l = (ox - 0.58, -oy - 0.38, -0.58 + rng.uniform(-0.15, 0.1))
        bot_r = (ox + 0.58, -oy - 0.18, -0.58 + rng.uniform(-0.15, 0.1))
        add_card(bm_b, (bot_l, bot_r, top_r, top_l), 1, uv_b, bend=0.14)
        # Перпендикулярный слой для объёма сбоку
        add_card(bm_b, ((ox - 0.1, -oy - 0.42, -0.45), (ox + 0.1, 0.35, -0.45), (ox + 0.1, 0.25, 0.50), (ox - 0.1, -oy - 0.15, 0.50)), 1, uv_b, bend=0.10)
    boug_obj = create_mesh_obj('BaseFlowerCluster', bm_b, mat_list)

    # 2. Тропический куст папоротника/травы для опушек и краёв руин (BaseFoliage AlphaClip)
    bm_f = bmesh.new()
    uv_f = ensure_uv(bm_f)
    for k in range(4):
        yaw = k * math.pi / 4.0 + 0.2
        c, s = math.cos(yaw) * 0.52, math.sin(yaw) * 0.52
        add_card(bm_f, ((-c, -s, 0.0), (c, s, 0.0), (c * 1.2, s * 1.2, 0.78), (-c * 1.2, -s * 1.2, 0.78)), 2, uv_f, bend=0.12)
    fern_obj = create_mesh_obj('BaseFoliageClump', bm_f, mat_list)

    # 3. Дальний затонувший небоскрёб (островатые руины этажей, шпиль, окна)
    bm_sky = bmesh.new()
    uv_sky = ensure_uv(bm_sky)
    tilt = (0.04, 0.11, 0.12)
    add_box(bm_sky, (0, 0, 10.5), (12.0, 10.0, 23.0), tilt, 3, uv_sky, atlas=(3, 3))
    add_box(bm_sky, (2.5, 1.4, 24.5), (6.5, 6.0, 8.5), tilt, 3, uv_sky, atlas=(3, 3))
    add_box(bm_sky, (-4.0, -2.0, 19.0), (4.2, 4.2, 8.0), tilt, 3, uv_sky, atlas=(3, 3))
    for fz in (4.0, 8.5, 13.0, 17.5, 22.0):
        add_box(bm_sky, (-fz * 0.08, 0, fz), (13.4, 11.4, 0.75), tilt, 3, uv_sky, atlas=(3, 3))
    add_cyl(bm_sky, (0.5, 0.5, 27.5), (1.8, 0.8, 36.5), 0.55, 0.18, segs=8, mat_idx=4, uv_layer=uv_sky)
    sky_obj = create_mesh_obj('BaseHorizonSkyscraper', bm_sky, mat_list)

    # 4. Дальний полузатонувший сухогруз (нос с подъёмом, надстройка, трубы, кран)
    bm_ship = bmesh.new()
    uv_ship = ensure_uv(bm_ship)
    s_tilt = (0.10, -0.08, 0.0)
    add_box(bm_ship, (-2.0, 0, 2.2), (30.0, 9.2, 7.2), s_tilt, 3, uv_ship, atlas=(3, 2))
    add_box(bm_ship, (15.5, 0, 3.0), (11.0, 5.2, 7.6), (0.10, -0.08, 0.14), 3, uv_ship, atlas=(3, 2))
    add_box(bm_ship, (-11.5, 0, 8.2), (8.2, 7.6, 6.8), s_tilt, 3, uv_ship, atlas=(3, 3))
    add_box(bm_ship, (-10.5, 0, 12.2), (6.0, 6.2, 2.6), s_tilt, 3, uv_ship, atlas=(3, 3))
    add_cyl(bm_ship, (-12.5, 0, 12.5), (-13.2, 0, 17.5), 0.8, 0.55, segs=10, mat_idx=4, uv_layer=uv_ship)
    add_cyl(bm_ship, (4.0, 0, 5.8), (4.4, 0, 17.5), 0.45, 0.25, segs=8, mat_idx=4, uv_layer=uv_ship)
    add_cyl(bm_ship, (4.2, 0, 12.5), (13.0, 1.5, 19.5), 0.30, 0.18, segs=6, mat_idx=4, uv_layer=uv_ship)
    ship_obj = create_mesh_obj('BaseHorizonShipwreck', bm_ship, mat_list)

    export_fbx([boug_obj, fern_obj, sky_obj, ship_obj], 'BaseFloraAndHorizon.fbx')


def main():
    os.makedirs(OUT_DIR, exist_ok=True)
    if '--only' in sys.argv:
        globals()['build_' + sys.argv[sys.argv.index('--only') + 1]]()
        return
    base_textures.generate_all(TEX_DIR, size=512)
    build_pier()
    build_chart_table()
    build_beacon()
    build_boat()
    build_stash()
    build_workbench()
    build_trader()
    build_flora_and_horizon()
    print('[BuildBase] All redesigned Base FBX models and PBR textures built successfully.')


if __name__ == '__main__':
    main()
