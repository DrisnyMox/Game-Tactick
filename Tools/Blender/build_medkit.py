"""
Создаёт детализированные 3D-модели и процедурные PBR-текстуры аптечки для AQUA WASTES в Blender 4.3+:
  - Assets/Models/Medkit/MedkitCase.fbx (корпус + шарнир крышки CaseHinge/CaseLid + внутренние ампулы)
  - Assets/Models/Medkit/MedkitInjector.fbx (автоинъектор/био-спрей: корпус, подвижный поршень Plunger,
    светящийся цилиндр сыворотки SerumLiquid и точка сопла NozzleTip)
  - Assets/Models/Medkit/Textures/Medkit_*.png (Albedo, Normal, MetallicSmoothness, Emission, 1024x1024)

Запуск из корня проекта:
    "E:\Software\Blender\blender.exe" --background --factory-startup --python Tools/Blender/build_medkit.py [-- --preview]
"""
import argparse
import math
import os
import sys

import bmesh
import bpy
import numpy as np
from mathutils import Euler, Matrix, Vector

argv = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
parser = argparse.ArgumentParser()
parser.add_argument('--preview', action='store_true')
args = parser.parse_args(argv)

ROOT_DIR = os.path.abspath(os.path.join(os.path.dirname(__file__), '..', '..'))
OUT_DIR = os.path.join(ROOT_DIR, 'Assets', 'Models', 'Medkit')
TEX_DIR = os.path.join(OUT_DIR, 'Textures')
PREVIEW_DIR = os.path.join(ROOT_DIR, 'Temp', 'MedkitPreview')

# Атлас 4x2 (ширина 1024 x высота 512 — чёткие плитки 256x256 под каждую деталь):
#   row=1 (верх): (0,1) Красная эмаль корпуса, (1,1) Тёмный оружейный металл/резина,
#                 (2,1) Шлифованная латунь/сталь, (3,1) Светлый медицинский крест / марля
#   row=0 (низ):  (0,0) Светящаяся бирюзовая био-сыворотка, (1,0) Внутренний ложемент/пена,
#                 (2,0) Индикатор заряда с полосой, (3,0) Тёплая бирюзовая стальная рамка
ATLAS_COLS = 4
ATLAS_ROWS = 2


def _value_noise(h, w, sy, sx=None, seed=1):
    if sx is None:
        sx = sy
    rng = np.random.default_rng(seed)
    gh, gw = max(2, int(sy)), max(2, int(sx))
    grid = rng.random((gh, gw), dtype=np.float32)
    ys = np.linspace(0, gh, h, endpoint=False)
    xs = np.linspace(0, gw, w, endpoint=False)
    y0 = np.floor(ys).astype(np.int32) % gh
    x0 = np.floor(xs).astype(np.int32) % gw
    y1 = (y0 + 1) % gh
    x1 = (x0 + 1) % gw
    fy = (ys - np.floor(ys)).astype(np.float32)[:, None]
    fx = (xs - np.floor(xs)).astype(np.float32)[None, :]
    fy = fy * fy * (3.0 - 2.0 * fy)
    fx = fx * fx * (3.0 - 2.0 * fx)
    c00 = grid[y0[:, None], x0[None, :]]
    c10 = grid[y0[:, None], x1[None, :]]
    c01 = grid[y1[:, None], x0[None, :]]
    c11 = grid[y1[:, None], x1[None, :]]
    return (c00 * (1 - fx) + c10 * fx) * (1 - fy) + (c01 * (1 - fx) + c11 * fx) * fy


def _fbm(h, w, base_scale, octaves, seed):
    acc = np.zeros((h, w), dtype=np.float32)
    amp, norm = 1.0, 0.0
    for i in range(octaves):
        sc = base_scale * (2 ** i)
        acc += _value_noise(h, w, sc, sc, seed + i * 29) * amp
        norm += amp
        amp *= 0.5
    return acc / norm


def _height_to_normal(height, strength=2.2):
    dx = np.roll(height, -1, axis=1) - np.roll(height, 1, axis=1)
    dy = np.roll(height, -1, axis=0) - np.roll(height, 1, axis=0)
    nx = -dx * strength
    ny = -dy * strength
    nz = np.ones_like(height)
    length = np.sqrt(nx * nx + ny * ny + nz * nz) + 1e-6
    rgb = np.stack([nx / length * 0.5 + 0.5, ny / length * 0.5 + 0.5, nz / length * 0.5 + 0.5], axis=-1)
    return np.clip(rgb, 0.0, 1.0)


def _save_png(path, rgb_or_rgba, colorspace):
    h, w, c = rgb_or_rgba.shape
    rgba = np.ones((h, w, 4), dtype=np.float32)
    rgba[..., :c] = np.clip(rgb_or_rgba, 0.0, 1.0)
    img = bpy.data.images.new(os.path.basename(path), w, h, alpha=(c == 4))
    img.colorspace_settings.name = colorspace
    img.pixels.foreach_set(rgba.ravel())
    img.filepath_raw = path
    img.file_format = 'PNG'
    img.save()
    bpy.data.images.remove(img)


def generate_textures():
    os.makedirs(TEX_DIR, exist_ok=True)
    tile = 256
    w, h = tile * ATLAS_COLS, tile * ATLAS_ROWS
    albedo = np.zeros((h, w, 3), dtype=np.float32)
    height = np.zeros((h, w), dtype=np.float32)
    metallic = np.zeros((h, w), dtype=np.float32)
    smoothness = np.zeros((h, w), dtype=np.float32)
    emission = np.zeros((h, w, 3), dtype=np.float32)

    yy, xx = np.mgrid[0:tile, 0:tile].astype(np.float32) / tile
    edge = np.minimum(np.minimum(xx, 1.0 - xx), np.minimum(yy, 1.0 - yy))
    bevel_wear = np.clip(1.0 - edge / 0.09, 0.0, 1.0)

    def put(col, row, alb, hgt, met, smt, emi=None):
        x0, x1 = col * tile, (col + 1) * tile
        y0, y1 = row * tile, (row + 1) * tile
        albedo[y0:y1, x0:x1] = alb
        height[y0:y1, x0:x1] = hgt
        metallic[y0:y1, x0:x1] = met
        smoothness[y0:y1, x0:x1] = smt
        if emi is not None:
            emission[y0:y1, x0:x1] = emi

    # (0,1) Красная коралловая эмаль кейса с лёгким износом кромки и микроцарапинами
    n_enamel = _fbm(tile, tile, 8, 4, 11)
    n_scratch = _fbm(tile, tile, 28, 3, 23)
    chip = np.clip((bevel_wear * 0.85 + n_scratch * 0.45 - 0.82) * 5.0, 0.0, 1.0)
    red_base = np.array([0.78, 0.17, 0.16], dtype=np.float32)
    red_hi = np.array([0.92, 0.27, 0.24], dtype=np.float32)
    steel_chip = np.array([0.42, 0.45, 0.48], dtype=np.float32)
    alb_red = red_base + (red_hi - red_base) * n_enamel[..., None]
    alb_red = alb_red * (1.0 - chip[..., None]) + steel_chip * chip[..., None]
    alb_red *= (0.90 + 0.12 * np.clip(edge / 0.06, 0.0, 1.0))[..., None]
    put(0, 1, alb_red, 0.55 - chip * 0.20 + n_scratch * 0.06, 0.18 + chip * 0.68, 0.52 - chip * 0.15)

    # (1,1) Тёмный прорезиненный оружейный металл / бампер
    n_dark = _fbm(tile, tile, 14, 4, 37)
    knurl = (np.sin(xx * 42.0 * math.pi) * np.sin(yy * 42.0 * math.pi)) * 0.5 + 0.5
    dark_col = np.array([0.11, 0.13, 0.15], dtype=np.float32) * (0.85 + 0.28 * n_dark[..., None])
    dark_col += np.array([0.08, 0.09, 0.10], dtype=np.float32) * bevel_wear[..., None] * 0.6
    put(1, 1, dark_col, 0.35 + knurl * 0.14 + n_dark * 0.08, 0.28 + bevel_wear * 0.35, 0.28 + knurl * 0.10)

    # (2,1) Шлифованная латунь / дизельпанк-фурнитура
    n_brass = _fbm(tile, tile, 12, 3, 53)
    streak = _value_noise(tile, tile, 80, 10, 61)
    brass_a = np.array([0.74, 0.57, 0.28], dtype=np.float32)
    brass_b = np.array([0.54, 0.39, 0.18], dtype=np.float32)
    alb_brass = brass_b + (brass_a - brass_b) * (n_brass * 0.6 + streak * 0.4)[..., None]
    put(2, 1, alb_brass, 0.60 + streak * 0.08, 0.86, 0.62 + streak * 0.12)

    # (3,1) Светлый эмалевый крест / стерильная ткань
    n_cream = _fbm(tile, tile, 18, 3, 71)
    weave = (np.sin(xx * 64.0 * math.pi) * 0.5 + 0.5) * 0.5 + (np.sin(yy * 64.0 * math.pi) * 0.5 + 0.5) * 0.5
    alb_cream = np.array([0.92, 0.94, 0.93], dtype=np.float32) * (0.93 + 0.09 * n_cream[..., None])
    put(3, 1, alb_cream, 0.68 + weave * 0.05, 0.05, 0.42 + n_cream * 0.12)

    # (0,0) Светящаяся бирюзово-изумрудная био-сыворотка (с HDR-эмиссией)
    n_bio = _fbm(tile, tile, 10, 4, 83)
    bubble = np.clip((_fbm(tile, tile, 24, 3, 97) - 0.58) * 3.5, 0.0, 1.0)
    bio_deep = np.array([0.08, 0.72, 0.64], dtype=np.float32)
    bio_bright = np.array([0.36, 1.00, 0.86], dtype=np.float32)
    alb_bio = bio_deep + (bio_bright - bio_deep) * np.clip(n_bio * 0.75 + bubble * 0.55, 0.0, 1.0)[..., None]
    emi_bio = alb_bio * (0.85 + 0.45 * bubble[..., None])
    put(0, 0, alb_bio, 0.50 + bubble * 0.10, 0.05, 0.88, emi=emi_bio)

    # (1,0) Внутренний тёмный ложемент / антиударная пена
    n_foam = _fbm(tile, tile, 36, 3, 109)
    alb_foam = np.array([0.14, 0.17, 0.19], dtype=np.float32) * (0.82 + 0.30 * n_foam[..., None])
    put(1, 0, alb_foam, 0.30 + n_foam * 0.18, 0.02, 0.16)

    # (2,0) Диагностический индикатор статуса (тёмное стекло со светящейся бирюзовой полосой)
    bar_mask = (np.abs(yy - 0.5) < 0.22) & (np.abs(xx - 0.5) < 0.38)
    seg = ((xx * 6.0) % 1.0) > 0.18
    lit = bar_mask & seg
    alb_ind = np.where(lit[..., None], np.array([0.28, 0.98, 0.84], dtype=np.float32), np.array([0.08, 0.11, 0.13], dtype=np.float32))
    emi_ind = np.where(lit[..., None], np.array([0.28, 0.98, 0.84], dtype=np.float32), 0.0)
    put(2, 0, alb_ind, 0.45 + lit.astype(np.float32) * 0.10, 0.10, 0.78, emi=emi_ind)

    # (3,0) Матовая оружейная сталь (для сопла, винтов, петли и защитных колец)
    n_steel = _fbm(tile, tile, 16, 3, 127)
    alb_steel = np.array([0.48, 0.52, 0.55], dtype=np.float32) * (0.88 + 0.20 * n_steel[..., None])
    put(3, 0, alb_steel, 0.52 + n_steel * 0.08, 0.88, 0.64)

    _save_png(os.path.join(TEX_DIR, 'Medkit.png'), albedo, 'sRGB')
    _save_png(os.path.join(TEX_DIR, 'Medkit_normal.png'), _height_to_normal(height, 2.0), 'Non-Color')
    ms = np.zeros((h, w, 4), dtype=np.float32)
    ms[..., 0] = metallic
    ms[..., 1] = metallic
    ms[..., 2] = metallic
    ms[..., 3] = smoothness
    _save_png(os.path.join(TEX_DIR, 'Medkit_metallic_smoothness.png'), ms, 'Non-Color')
    _save_png(os.path.join(TEX_DIR, 'Medkit_emission.png'), emission, 'sRGB')
    print(f'[Medkit] textures written to {TEX_DIR}')


def reset_scene():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    mat = bpy.data.materials.new(name='Medkit')
    mat.use_nodes = False
    return mat


def set_atlas_uv(bm, uv_layer, faces, col, row):
    u0 = (col + 0.07) / ATLAS_COLS
    u1 = (col + 0.93) / ATLAS_COLS
    v0 = (row + 0.07) / ATLAS_ROWS
    v1 = (row + 0.93) / ATLAS_ROWS
    for f in faces:
        pts = [l.vert.co for l in f.loops]
        n = f.normal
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
        for loop in f.loops:
            co = loop.vert.co
            nu = (co.dot(tu) - min_u) / du
            nv = (co.dot(tv) - min_v) / dv
            loop[uv_layer].uv = (u0 + nu * (u1 - u0), v0 + nv * (v1 - v0))


def add_box(bm, uv_layer, center, size, atlas, rot_euler=(0, 0, 0), bevel=0.0, smooth=False):
    prev_faces = set(bm.faces)
    ret = bmesh.ops.create_cube(bm, size=1.0)
    verts = ret['verts']
    mat = Matrix.Translation(center) @ Euler(rot_euler, 'XYZ').to_matrix().to_4x4() @ Matrix.Diagonal((size[0], size[1], size[2], 1.0))
    bmesh.ops.transform(bm, matrix=mat, verts=verts)
    if bevel > 0.0:
        box_faces = [f for f in bm.faces if f not in prev_faces]
        edges = list({e for f in box_faces for e in f.edges})
        bmesh.ops.bevel(bm, geom=edges, offset=bevel, segments=2, affect='EDGES')
    faces = [f for f in bm.faces if f not in prev_faces]
    bmesh.ops.recalc_face_normals(bm, faces=faces)
    for f in faces:
        f.material_index = 0
        f.smooth = smooth
    set_atlas_uv(bm, uv_layer, faces, atlas[0], atlas[1])
    return faces


def add_cyl(bm, uv_layer, p0, p1, r0, r1, segs, atlas, cap=True, smooth=True):
    p0, p1 = Vector(p0), Vector(p1)
    vec = p1 - p0
    length = vec.length
    if length < 1e-5:
        return []
    mid = (p0 + p1) * 0.5
    quat = Vector((0, 0, 1)).rotation_difference(vec.normalized())
    mat = Matrix.Translation(mid) @ quat.to_matrix().to_4x4()
    ret = bmesh.ops.create_cone(bm, cap_ends=cap, cap_tris=False, segments=segs, radius1=r0, radius2=r1, depth=length, matrix=mat)
    faces = list({f for v in ret['verts'] for f in v.link_faces})
    bmesh.ops.recalc_face_normals(bm, faces=faces)
    for f in faces:
        f.material_index = 0
        f.smooth = smooth
    set_atlas_uv(bm, uv_layer, faces, atlas[0], atlas[1])
    return faces


def add_cross_emblem(bm, uv_layer, center, normal_y, size=0.056, thickness=0.014, depth=0.006):
    cx, cy, cz = center
    # Светлый рельефный крест + тёмная стальная окантовка-подложка
    add_box(bm, uv_layer, (cx, cy - normal_y * depth * 0.25, cz), (size * 1.15, depth * 0.7, size * 1.15), (1, 1), bevel=0.002)
    add_box(bm, uv_layer, (cx, cy, cz), (size, depth, thickness), (3, 1), bevel=0.0015)
    add_box(bm, uv_layer, (cx, cy, cz), (thickness, depth, size), (3, 1), bevel=0.0015)


def make_obj(name, bm, mat, parent=None, location=(0, 0, 0)):
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    bm.free()
    me.materials.append(mat)
    obj = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(obj)
    obj.location = location
    if parent is not None:
        obj.parent = parent
    return obj


def build_case(mat):
    """
    Кейс аптечки ~0.185 x 0.062 x 0.130 м в локальных осях (ширина X, толщина Y, высота Z).
    CaseHinge на нижней кромке крышки (0, 0.002, -0.058), поворот вокруг X наружу открывает крышку.
    """
    bm_body = bmesh.new()
    uv_b = bm_body.loops.layers.uv.verify()

    # Основной корпус-поддон (задняя стенка -Y, стык крышки на +Y)
    add_box(bm_body, uv_b, (0, -0.015, 0), (0.182, 0.032, 0.128), (0, 1), bevel=0.006, smooth=True)
    # Прорезиненные угловые/боковые бамперы
    for sx in (-0.088, 0.088):
        add_box(bm_body, uv_b, (sx, -0.012, 0), (0.014, 0.038, 0.118), (1, 1), bevel=0.003)
    # Внутренний тёмный ложемент (выступает чуть вперёд на стыке крышки)
    add_box(bm_body, uv_b, (0, 0.002, 0), (0.164, 0.008, 0.112), (1, 0), bevel=0.002)

    # Внутри: 3 светящиеся бирюзовые ампулы в латунных держателях + рулон бинта + индикатор
    for idx, ax in enumerate((-0.044, -0.016, 0.012)):
        add_cyl(bm_body, uv_b, (ax, 0.008, -0.034), (ax, 0.008, 0.028), 0.009, 0.009, 12, (0, 0))
        add_cyl(bm_body, uv_b, (ax, 0.008, -0.036), (ax, 0.008, -0.026), 0.0105, 0.0105, 12, (2, 1))
        add_cyl(bm_body, uv_b, (ax, 0.008, 0.022), (ax, 0.008, 0.034), 0.0105, 0.008, 12, (2, 1))
    # Стерильный перевязочный пакет справа внутри
    add_box(bm_body, uv_b, (0.052, 0.007, -0.005), (0.040, 0.014, 0.072), (3, 1), bevel=0.004, smooth=True)
    add_box(bm_body, uv_b, (0.052, 0.009, -0.005), (0.042, 0.012, 0.016), (0, 1), bevel=0.002)
    # Индикатор заряда сбоку и внутри
    add_box(bm_body, uv_b, (0, 0.006, 0.042), (0.095, 0.006, 0.014), (2, 0), bevel=0.001)

    # Верхняя ручка переноски
    for sx in (-0.036, 0.036):
        add_box(bm_body, uv_b, (sx, -0.008, 0.074), (0.012, 0.014, 0.024), (1, 1), bevel=0.002)
    add_cyl(bm_body, uv_b, (-0.040, -0.008, 0.086), (0.040, -0.008, 0.086), 0.0085, 0.0085, 12, (1, 1))
    add_cyl(bm_body, uv_b, (-0.024, -0.008, 0.086), (0.024, -0.008, 0.086), 0.010, 0.010, 12, (3, 0))

    # Задний рельефный крест (-Y): виден сзади от камеры игрока и со стороны
    add_cross_emblem(bm_body, uv_b, (0, -0.032, 0.002), normal_y=-1.0, size=0.058, thickness=0.015, depth=0.006)
    # Боковая светящаяся полоса статуса справа (+X)
    add_box(bm_body, uv_b, (0.094, -0.012, 0.0), (0.005, 0.014, 0.056), (2, 0), bevel=0.001)

    case_root = make_obj('CaseBody', bm_body, mat)

    # Шарнир крышки в нижней кромке стыка (реальный MESH-объект оси петли: без EMPTY между MESH-узлами bake_space_transform сохраняет нулевой поворот в Unity и Blender)
    bm_hinge = bmesh.new()
    uv_h = bm_hinge.loops.layers.uv.verify()
    for px in (-0.048, 0.048):
        add_cyl(bm_hinge, uv_h, (px - 0.016, 0.0, 0.0), (px + 0.016, 0.0, 0.0), 0.0065, 0.0065, 10, (2, 1))
    hinge = make_obj('CaseHinge', bm_hinge, mat, parent=case_root, location=(0.0, 0.002, -0.060))

    # Крышка в координатах относительно CaseHinge
    bm_lid = bmesh.new()
    uv_l = bm_lid.loops.layers.uv.verify()
    cz_off = 0.060  # центр крышки на 6 см выше петли
    add_box(bm_lid, uv_l, (0, 0.014, cz_off), (0.180, 0.024, 0.126), (0, 1), bevel=0.005, smooth=True)
    # Уплотнительный ободок и боковые ребра крышки
    for sx in (-0.086, 0.086):
        add_box(bm_lid, uv_l, (sx, 0.014, cz_off), (0.012, 0.028, 0.114), (1, 1), bevel=0.002)
    # Латунные замки сверху
    for lx in (-0.048, 0.048):
        add_box(bm_lid, uv_l, (lx, 0.012, cz_off + 0.062), (0.022, 0.028, 0.014), (2, 1), bevel=0.002)
    # Передний рельефный медицинский крест (+Y) и полоса-индикатор
    add_cross_emblem(bm_lid, uv_l, (0, 0.027, cz_off + 0.004), normal_y=1.0, size=0.058, thickness=0.015, depth=0.006)
    add_box(bm_lid, uv_l, (0, 0.026, cz_off - 0.042), (0.086, 0.005, 0.012), (2, 0), bevel=0.001)

    make_obj('CaseLid', bm_lid, mat, parent=hinge)
    return case_root, hinge


def build_injector(mat):
    """
    Пневмо-инъектор / био-спрей вдоль оси Z (-0.075 .. +0.090 м, центр хвата Z=0):
      +Z — сопло (NozzleTip), -Z — нажимной колпачок поршня (Plunger).
    """
    bm_body = bmesh.new()
    uv_b = bm_body.loops.layers.uv.verify()

    # Эргономичная рукоять с накаткой и красной защитной накладкой
    add_cyl(bm_body, uv_b, (0, 0, -0.052), (0, 0, 0.012), 0.0145, 0.0155, 14, (1, 1))
    add_box(bm_body, uv_b, (0, -0.004, -0.018), (0.026, 0.026, 0.052), (0, 1), bevel=0.004, smooth=True)
    # Латунные стяжные кольца вокруг капсулы сыворотки
    add_cyl(bm_body, uv_b, (0, 0, 0.010), (0, 0, 0.020), 0.0175, 0.0175, 14, (2, 1))
    add_cyl(bm_body, uv_b, (0, 0, 0.056), (0, 0, 0.065), 0.0175, 0.0155, 14, (2, 1))
    # 3 силовые стойки вокруг прозрачной/светящейся колбы с сывороткой
    for i in range(3):
        ang = i * (2.0 * math.pi / 3.0) + 0.4
        rx, ry = math.cos(ang) * 0.0145, math.sin(ang) * 0.0145
        add_cyl(bm_body, uv_b, (rx, ry, 0.018), (rx, ry, 0.058), 0.0026, 0.0026, 6, (3, 0))
    # Стальной наконечник и диффузор био-распылителя (со светящейся форсункой)
    add_cyl(bm_body, uv_b, (0, 0, 0.065), (0, 0, 0.080), 0.011, 0.007, 12, (3, 0))
    add_cyl(bm_body, uv_b, (0, 0, 0.080), (0, 0, 0.086), 0.0075, 0.009, 12, (1, 1))
    add_cyl(bm_body, uv_b, (0, 0, 0.085), (0, 0, 0.089), 0.0045, 0.0052, 12, (0, 0))

    injector_root = make_obj('InjectorBody', bm_body, mat)

    # Внутренний цилиндр светящейся био-сыворотки (опорная точка у сопла Z=0.057, сжимается к соплу при инъекции)
    bm_serum = bmesh.new()
    uv_s = bm_serum.loops.layers.uv.verify()
    add_cyl(bm_serum, uv_s, (0, 0, -0.038), (0, 0, 0.0), 0.0125, 0.0125, 14, (0, 0))
    make_obj('SerumLiquid', bm_serum, mat, parent=injector_root, location=(0.0, 0.0, 0.057))

    # Верхний нажимной поршень под большой палец (-Z)
    bm_plunger = bmesh.new()
    uv_p = bm_plunger.loops.layers.uv.verify()
    add_cyl(bm_plunger, uv_p, (0, 0, -0.022), (0, 0, 0.0), 0.0055, 0.0055, 10, (3, 0))
    add_cyl(bm_plunger, uv_p, (0, 0, -0.028), (0, 0, -0.018), 0.015, 0.013, 14, (0, 1))
    add_cyl(bm_plunger, uv_p, (0, 0, -0.030), (0, 0, -0.027), 0.011, 0.011, 14, (2, 1))
    make_obj('Plunger', bm_plunger, mat, parent=injector_root, location=(0.0, 0.0, -0.050))

    # Точка выхода струи/аэрозоля
    nozzle = bpy.data.objects.new('NozzleTip', None)
    bpy.context.scene.collection.objects.link(nozzle)
    nozzle.parent = injector_root
    nozzle.location = (0.0, 0.0, 0.090)

    return injector_root


def export_fbx(root_obj, filename):
    bpy.ops.object.select_all(action='DESELECT')
    def select_tree(o):
        o.select_set(True)
        for ch in o.children:
            select_tree(ch)
    select_tree(root_obj)
    bpy.context.view_layer.objects.active = root_obj
    path = os.path.join(OUT_DIR, filename)
    bpy.ops.export_scene.fbx(
        filepath=path,
        use_selection=True,
        object_types={'MESH', 'EMPTY'},
        use_mesh_modifiers=False,
        bake_anim=False,
        apply_unit_scale=True,
        apply_scale_options='FBX_SCALE_ALL',
        bake_space_transform=False,
        axis_forward='-Z',
        axis_up='Y',
        path_mode='STRIP',
        embed_textures=False,
    )
    print(f'[Medkit] exported {path}')


def render_preview(case_root, hinge, injector_root):
    os.makedirs(PREVIEW_DIR, exist_ok=True)
    # Назначаем реальные текстуры нодовому материалу для предпросмотра Cycles/EEVEE/Workbench
    mat = case_root.data.materials[0]
    mat.use_nodes = True
    nt = mat.node_tree
    nt.nodes.clear()
    out = nt.nodes.new('ShaderNodeOutputMaterial')
    bsdf = nt.nodes.new('ShaderNodeBsdfPrincipled')
    nt.links.new(bsdf.outputs['BSDF'], out.inputs['Surface'])

    img_alb = bpy.data.images.load(os.path.join(TEX_DIR, 'Medkit.png'))
    tex_alb = nt.nodes.new('ShaderNodeTexImage')
    tex_alb.image = img_alb
    nt.links.new(tex_alb.outputs['Color'], bsdf.inputs['Base Color'])

    img_emi = bpy.data.images.load(os.path.join(TEX_DIR, 'Medkit_emission.png'))
    tex_emi = nt.nodes.new('ShaderNodeTexImage')
    tex_emi.image = img_emi
    nt.links.new(tex_emi.outputs['Color'], bsdf.inputs['Emission Color'])
    bsdf.inputs['Emission Strength'].default_value = 2.4

    # Ставим кейс слева приоткрытым наружу (-105° вокруг X) и инъектор справа для общего студийного снимка
    case_root.location = (-0.11, 0.0, 0.065)
    case_root.rotation_euler = (0, 0, math.radians(-22))
    hinge.rotation_euler = (math.radians(-105), 0, 0)
    injector_root.location = (0.12, 0.0, 0.055)
    injector_root.rotation_euler = (math.radians(28), math.radians(-18), math.radians(15))

    scene = bpy.context.scene
    scene.render.engine = 'BLENDER_EEVEE_NEXT'
    scene.render.resolution_x = 960
    scene.render.resolution_y = 640
    scene.render.image_settings.file_format = 'PNG'

    world = bpy.data.worlds.new('MedkitPreviewWorld')
    world.use_nodes = True
    bg = world.node_tree.nodes.get('Background')
    bg.inputs[0].default_value = (0.10, 0.14, 0.17, 1.0)
    bg.inputs[1].default_value = 0.9
    scene.world = world

    for loc, energy, color in (
        ((0.8, -1.2, 1.1), 160.0, (1.0, 0.96, 0.90)),
        ((-0.9, -0.8, 0.6), 70.0, (0.45, 0.85, 0.95)),
        ((0.0, 1.1, 0.8), 90.0, (0.85, 0.95, 1.0)),
    ):
        ldata = bpy.data.lights.new('Key', type='POINT')
        ldata.energy = energy
        ldata.color = color
        lobj = bpy.data.objects.new('Key', ldata)
        scene.collection.objects.link(lobj)
        lobj.location = loc

    cam_data = bpy.data.cameras.new('PreviewCam')
    cam = bpy.data.objects.new('PreviewCam', cam_data)
    scene.collection.objects.link(cam)
    scene.camera = cam
    cam_data.lens = 55

    target = Vector((0.01, 0.0, 0.055))
    for suffix, loc in (
        ('front', (0.04, -0.72, 0.22)),
        ('back', (-0.06, 0.72, 0.22)),
    ):
        cam.location = loc
        cam.rotation_euler = (target - cam.location).to_track_quat('-Z', 'Y').to_euler()
        scene.render.filepath = os.path.join(PREVIEW_DIR, f'medkit_props_{suffix}.png')
        bpy.ops.render.render(write_still=True)


def main():
    os.makedirs(OUT_DIR, exist_ok=True)
    generate_textures()

    mat = reset_scene()
    case_root, hinge = build_case(mat)
    export_fbx(case_root, 'MedkitCase.fbx')

    # Перестраиваем чистый инъектор для экспорта отдельно (или оставляем в сцене до preview)
    mat2 = reset_scene()
    injector_root = build_injector(mat2)
    export_fbx(injector_root, 'MedkitInjector.fbx')

    if args.preview:
        mat_p = reset_scene()
        case_p, hinge_p = build_case(mat_p)
        inj_p = build_injector(mat_p)
        render_preview(case_p, hinge_p, inj_p)


if __name__ == '__main__':
    main()
