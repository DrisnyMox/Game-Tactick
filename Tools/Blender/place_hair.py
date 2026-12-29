"""
Готовит причёски игрока из SourceGround/Hair 0N/Hair_0N_Fitted.FBX (модели генератора, подогнаны пользователем
под голову) для тела Assets/Models/20261121003938_8b8745d5.fbx.

Запуск (из корня проекта, по одной причёске, секунд 20):
    blender.exe --background --factory-startup --python Tools/Blender/place_hair.py -- --hair 1 [--png "<папка>"]
Потом в Unity: Tools/Unity/SetupHair.cs.

Что делается:
  * координаты: вершины в FBX уже в единицах тела, матрица объекта из Max (масштаб 6,45) отбрасывается, как у шлемов
    (place_head_fitted.py). У Hair 01 и 02 верх — Y, у 03–05 уже Z. Все пять подогнаны под голову, которая стоит
    на 5–6 см дальше назад, чем у тела в игре: OFFSET возвращает их на место. Величина подобрана так, чтобы кожа
    головы не выходила сквозь волосы, а волосы не тонули в голове;
  * своя развёртка и перенос цвета, нормалей и шероховатости (gear_texture.own_uv): на текстуре 4096 целого персонажа
    волосы занимают малую часть. Цвет сводится к одному каштановому с яркостью модели: красит волосы игра;
  * Hair0N_quality.png — маска окраски для шейдера Game Tactick/Hair: всё, кроме металлических колец на хвостах;
  * подложка: тонкий слой цвета волос по черепу на затылке и макушке. Без него в проборе, над резинками и под
    отлетевшей прядью видна голая кожа;
  * кости прядей: ниже PIVOT волосы разбиты на пряди по кругу, у хвостов — цепочка от резинки, у локонов перед ушами
    своя. Качает их в игре HairSway; всё, что выше, и чёлка — на неподвижной кости HairRoot;
  * направление прядей (hair_flow.py) — в цвете вершин, по нему шейдер Game Tactick/Hair кладёт блик;
  * Hair0N.json — кожа головы под волосами, которую не видно снаружи (как у снаряжения): её прячет WornGear, иначе
    на лицах с широким лбом она вышла бы сквозь волосы. Только под неподвижной частью: под прядью, отлетевшей вбок,
    была бы дыра. Там же пряди: их кости, концы и соседи.
"""
import argparse
import json
import math
import os
import sys

import bmesh
import bpy
import numpy as np
from mathutils import Matrix, Vector
from mathutils.bvhtree import BVHTree

sys.dont_write_bytecode = True
sys.path.append(os.path.dirname(os.path.abspath(__file__)))
import gear_texture  # noqa: E402
import hair_flow  # noqa: E402
from gear_fit import (add_covered, average, covered_triangles, neighbours, seen_from_outside,  # noqa: E402
                      sphere_dirs, world_bm)

BODY_PATH = 'Assets/Models/20261121003938_8b8745d5.fbx'
FACE_DATA = 'Assets/Characters/Survivor/Face/FaceData.json'
OUT = 'Assets/Characters/Survivor/Hair/'
OFFSET = {1: 0.058, 2: 0.058, 3: 0.058, 4: 0.048, 5: 0.050}
SIZE = 1024
REACH = 0.05
RING_FACES = 6
PIVOT = 1.034        # выше волосы лежат на голове, ниже висят свободно
LEVELS = (PIVOT, 0.999, 0.967)  # суставы пряди, конец — низ волос
AXIS_Y = 0.015       # ось головы
# Пряди по кругу: угол от лица, градусы. У хвостатых причёсок висят только локоны перед ушами и хвосты
ANGLES = {1: (-180, -150, -120, -90, -62, 62, 90, 120, 150), 2: (-180, -150, -120, -90, -62, 45, 68, 90, 120, 150),
          3: (-180, -150, -120, -90, -62, 62, 90, 120, 150), 4: (-75, 75), 5: (-65, 65)}
TIE = {4: (0.049, 0.065, 0.994), 5: (0.058, 0.043, 1.062)}  # резинка левого хвоста
TAIL_JOINTS = 4
# Формы редактора (FaceShape), остальные в FaceData.json — мимика
SLIDERS = {'FaceWidth', 'Cheekbones', 'Cheeks', 'Forehead', 'BrowRidge', 'EyeSize', 'EyeSpacing', 'EyeHeight', 'EyeDepth', 'EyeTilt', 'EyeOpen', 'NoseLength', 'NoseTip', 'NoseTipUp', 'NoseWidth', 'NoseBridgeWidth', 'NoseBridge', 'JawWidth', 'JawHeight', 'ChinLength', 'ChinWidth', 'ChinForward', 'MouthWidth', 'MouthHeight', 'MouthForward', 'UpperLip', 'LowerLip', 'MouthCorners', 'MouthSize', 'LipBow', 'LipSides', 'LipLine'}
MAX_PUSH = 0.003  # дальше прядь заметно отстала бы от лица, а форма — пользователя
CONTRAST = 0.8
HAIR_BROWN = (0.29, 0.19, 0.14)

parser = argparse.ArgumentParser()
parser.add_argument('--hair', type=int, required=True, choices=sorted(OFFSET))
parser.add_argument('--png', default='')
args = parser.parse_args(sys.argv[sys.argv.index('--') + 1:])
name = f'Hair{args.hair:02d}'

bpy.ops.wm.read_factory_settings(use_empty=True)


def import_mesh(path):
    before = set(bpy.data.objects)
    bpy.ops.import_scene.fbx(filepath=os.path.abspath(path))
    return next(o for o in bpy.data.objects if o not in before and o.type == 'MESH')


body = import_mesh(BODY_PATH)
bbm = world_bm(body)
body_rest = np.array([tuple(v.co) for v in bbm.verts])
body_normal = np.array([tuple(v.normal) for v in bbm.verts])
skin_bvh = BVHTree.FromBMesh(bbm)
bbm.free()

hair = import_mesh(f'SourceGround/Hair {args.hair:02d}/Hair_{args.hair:02d}_Fitted.FBX')
hair.parent = None
hair.name = name
me = hair.data
me.name = name
if min(v.co.z for v in me.vertices) < 0.5:
    me.transform(Matrix.Rotation(math.radians(90), 4, 'X'))
me.transform(Matrix.Translation((0, -OFFSET[args.hair], 0)))
hair.matrix_world = Matrix.Identity(4)
co = np.array([tuple(v.co) for v in me.vertices])
print(f'[Hair] {name}: {len(co)} verts, lo {co.min(0).round(4)} hi {co.max(0).round(4)}')


# ----------------------------------------------------------------------------------------------
# Текстуры
# ----------------------------------------------------------------------------------------------
def pixels(img):
    a = np.empty(img.size[0] * img.size[1] * 4, np.float32)
    img.pixels.foreach_get(a)
    return a.reshape(img.size[1], img.size[0], 4)


nodes = [n for n in me.materials[0].node_tree.nodes if n.type == 'TEX_IMAGE' and n.image]
sources = [pixels(next(n.image for n in nodes if k in n.image.name)) for k in ('base_color', 'normal', 'roughness')]
(base, normal, rough), _ = gear_texture.own_uv(hair, sources, SIZE, margin=0.0015, tag='[Hair]', normal=1, angle=82)
del sources
lt_of, _, _, lt_poly = gear_texture.texel_map(me, SIZE)
inside = lt_of >= 0
face_of = lt_poly[np.maximum(lt_of, 0)]
_, _, _, lum, sat = gear_texture.features(base[..., :3])
# Кольца на хвостах — гранями целиком: светлые и почти без цвета. Одиночная светлая грань в стороне — промах генератора
face_lum, face_sat = np.zeros(len(me.polygons)), np.ones(len(me.polygons))
order = np.argsort(face_of[inside])
faces, first = np.unique(face_of[inside][order], return_index=True)
for f, l_, s_ in zip(faces, np.split(lum[inside][order], first[1:]), np.split(sat[inside][order], first[1:])):
    face_lum[f], face_sat[f] = np.median(l_), np.median(s_)
center = np.array([tuple(p.center) for p in me.polygons])
light = np.flatnonzero((face_lum > 0.36) & (face_sat < 0.2))
light = [f for f in light if (np.linalg.norm(center[light] - center[f], axis=1) < 0.012).sum() >= RING_FACES]
if light:
    # Тёмные грани самого кольца (блики и тень генератора) добираются по соседству
    middle = [center[[f for f in light if center[f][0] * side > 0]].mean(0) for side in (1, -1)]
    print(f'[Hair] ring faces {len(light)}, rings at {np.round(middle, 3).tolist()}')
ring = inside & np.isin(face_of, light)
strand = inside & ~ring
mid = np.median(lum[strand])
top = np.percentile(lum[strand], 85)
print(f'[Hair] texture {inside.mean() * 100:.0f} % filled, ring {int(ring.sum())} px, lum 5/50/85/99 % '
      f'{np.percentile(lum[strand], [5, 50, 85, 99]).round(3)}')
source_view = base.copy()
# Цвет волос задаёт игра (шейдер берёт с текстуры только яркость). Пятна кожи и блики генератора светлее волос:
# яркость выше top прижимается, а самые тёмные щели чуть поднимаются, чтобы светлые волосы не были в чёрную полоску
flat = np.where(lum > top, top + (lum - top) * 0.25, lum)
flat = mid * (np.maximum(flat, 1e-3) / mid) ** CONTRAST
base[strand, :3] = np.clip(np.array(HAIR_BROWN) * (flat[strand] / mid)[:, None], 0, 1)
base[..., :3] = gear_texture.bleed(base[..., :3].copy(), inside, 12)
# Свободный уголок развёртки — под цвет подложки: темнее прядей, как корни волос
free = np.argwhere(~inside)
PATCH = 10
for y, x in free[::7]:
    if y + PATCH < SIZE and x + PATCH < SIZE and not inside[y:y + PATCH, x:x + PATCH].any():
        break
else:
    raise RuntimeError(f'{name}: в развёртке нет места под цвет подложки')
base[y:y + PATCH, x:x + PATCH, :3] = np.array(HAIR_BROWN) * 0.6
normal[y:y + PATCH, x:x + PATCH, :3] = (0.5, 0.5, 1.0)
rough[y:y + PATCH, x:x + PATCH, :3] = 0.8
patch_uv = ((x + PATCH / 2) / SIZE, (y + PATCH / 2) / SIZE)
quality = np.where(ring, 0.0, 1.0).astype(np.float32)
quality = gear_texture.bleed(np.repeat(quality[..., None], 3, 2), inside, 12)[..., 0]
# Блестит волос слабее, чем считает генератор: иначе на солнце он смотрится пластиком
smooth = np.clip(1.0 - rough[..., 0], 0.0, 1.0) * 0.8
smooth[ring] = 0.7
metal = np.where(ring, 0.85, 0.0).astype(np.float32)

# ----------------------------------------------------------------------------------------------
# Чёлка и пряди у лица: место под ползунки редактора
# ----------------------------------------------------------------------------------------------
with open(FACE_DATA, encoding='utf-8') as f:
    face = json.load(f)
points = np.array(face['points']).reshape(-1, 3)
head = [i for i, p in enumerate(body_rest) if p[2] > 0.93 and abs(p[0]) < 0.09]
to_point = np.array([int(np.argmin(((points - body_rest[i]) ** 2).sum(1))) for i in head])
row_of = np.full(len(points), -1)
row_of[to_point] = np.arange(len(head))
head_normal = body_normal[head]
rise = np.zeros(len(head))  # насколько кожу здесь выдвигает самая сильная из форм, м
for shape in face['shapes']:
    delta = np.array(shape['delta']).reshape(-1, 3)
    rows = row_of[np.array(shape['index'], int)]
    ok = rows >= 0
    out = (delta[ok] * head_normal[rows[ok]]).sum(1)
    # ползунки ходят в обе стороны, мимика — только вперёд
    slider = shape['name'] in SLIDERS
    np.maximum.at(rise, rows[ok], np.abs(out) if slider else out)
head_at = body_rest[head]
edges = np.array([tuple(e.vertices) for e in me.edges])
nb = neighbours(edges, list(range(len(co))))
co0 = co.copy()
strand_lum, strand_inside, strand_lt = lum, inside, lt_of
for _ in range(4):
    need = np.zeros(len(co))
    push = np.zeros_like(co)
    for i, p in enumerate(co):
        q, n, _, d = skin_bvh.find_nearest(Vector(p), 0.02)
        if q is None:
            continue
        d = (Vector(p) - q).dot(n)
        # Корни прядей нарочно утоплены в коже
        if d < -0.0025:
            continue
        near = np.argsort(((head_at - np.array(q)) ** 2).sum(1))[:6]
        need[i] = max(0.0, rise[near].max() + 0.0008 - d) if rise[near].max() > 0.0005 else 0.0
        push[i] = n
    if need.max() < 1e-4:
        break
    need = np.array([max([need[k]] + [0.7 * need[j] for j in n_]) for k, n_ in enumerate(nb)])
    need = 0.6 * need + 0.4 * average(need, nb)
    for i in np.flatnonzero((need > 0) & (np.abs(push).sum(1) == 0)):
        n = skin_bvh.find_nearest(Vector(co[i]))[1]
        push[i] = n
    step = co + push * need[:, None] - co0
    length = np.linalg.norm(step, axis=1)
    co = co0 + step * np.minimum(1.0, MAX_PUSH / np.maximum(length, 1e-9))[:, None]
moved = np.linalg.norm(co - co0, axis=1)
print(f'[Hair] pushed off the face: {int((moved > 5e-4).sum())} verts, up to {moved.max() * 1000:.1f} mm')
me.vertices.foreach_set('co', co.ravel())
me.update()

# ----------------------------------------------------------------------------------------------
# Кожа под волосами
# ----------------------------------------------------------------------------------------------
me.calc_loop_triangles()
hair_bvh = BVHTree.FromPolygons([Vector(p) for p in co], [tuple(t.vertices) for t in me.loop_triangles])
dirs = sphere_dirs()


def covered_at(p, n):
    p, n = Vector(p), Vector(n)
    return hair_bvh.ray_cast(p + n * 0.0003, n, REACH)[0] is not None and \
        not seen_from_outside(p, n, dirs, (hair_bvh, skin_bvh), max_slope=0.5, up_slope=1.01)


cand = [i for i, p in enumerate(body_rest) if p[2] > PIVOT and abs(p[0]) < 0.09]
under = {i for i in cand if covered_at(body_rest[i], body_normal[i])}
hid, _, _ = add_covered(body, set(), covered_triangles(body, body_rest, body_normal, lambda i: i in under, covered_at))
print(f'[Hair] scalp hidden {len(hid)} of {len(cand)} head verts')

# Что из видимой кожи вышло бы сквозь волосы, если ползунок лица довести до края
visible = [i for i in cand if i not in hid]
nearest = {i: int(np.argmin(((points - body_rest[i]) ** 2).sum(1))) for i in visible}
for shape in face['shapes']:
    at = {k: n for n, k in enumerate(shape['index'])}
    delta = np.array(shape['delta']).reshape(-1, 3)
    worst, count = 0.0, 0
    for i in visible:
        k = at.get(nearest[i])
        if k is None:
            continue
        for sign in (1, -1) if shape['name'] in SLIDERS else (1,):
            d = Vector(delta[k]) * sign
            if d.length < 1e-4:
                continue
            hit = hair_bvh.ray_cast(Vector(body_rest[i]), d.normalized(), d.length)
            if hit[0] is not None and Vector(body_normal[i]).dot(d) > 0:
                count += 1
                worst = max(worst, d.length - hit[3])
    if count:
        print(f'[Hair]   face shape {shape["name"]}: {count} verts through the hair, up to {worst * 1000:.1f} mm')

# ----------------------------------------------------------------------------------------------
# Кости прядей и веса
# ----------------------------------------------------------------------------------------------
def pieces():
    """Номер связного куска у каждой вершины (совпадающие точки швов — один кусок)."""
    parent = list(range(len(co)))

    def root(i):
        while parent[i] != i:
            parent[i] = parent[parent[i]]
            i = parent[i]
        return i
    for a_, b_ in edges:
        parent[root(int(a_))] = root(int(b_))
    first_at = {}
    for i, p in enumerate(co0):
        parent[root(i)] = root(first_at.setdefault(tuple(p.round(5)), i))
    return np.array([root(i) for i in range(len(co))])


def along(t, stops):
    """Доли костей цепочки для точки на расстоянии t: у сустава соседние кости смешиваются. stops — места суставов."""
    k = max(0, int(np.searchsorted(stops, t)) - 1)
    out = {k: 1.0}
    size = stops[k + 1] - stops[k] if k + 1 < len(stops) else stops[k] - stops[k - 1]
    x = (t - stops[k]) / size
    if x < 0.4 and k > 0:
        w = 0.5 * (1 - x / 0.4)
        out = {k: 1 - w, k - 1: w}
    elif x > 0.6 and k + 1 < len(stops):
        w = 0.5 * (x - 0.6) / 0.4
        out = {k: 1 - w, k + 1: w}
    return out


strands = []  # имя, суставы, конец, вид, соседи
weights = [dict() for _ in co]  # вершина -> {(прядь, кость): вес}
tail = np.zeros(len(co), bool)
if args.hair in TIE:
    piece = pieces()
    for side in (1, -1):
        tie = np.array(TIE[args.hair]) * (side, 1, 1)
        far = co - tie
        if args.hair == 5:
            wide = [k for k in np.unique(piece) if (co[piece == k][:, 0] * side).max() > 0.08]
            mine = np.isin(piece, wide)
        else:
            mine = (co[:, 0] * side > 0.047) & (co[:, 1] > 0.045) & (co[:, 2] < 1.004)
            out = far[mine].mean(0)
            mine &= far @ out > 0
        tail |= mine
        t = np.linalg.norm(far, axis=1)
        end = np.percentile(t[mine], 98)
        stops = np.linspace(0, end, TAIL_JOINTS + 1)
        joints = [tie] + [co[mine & (np.abs(t - s_) < end / TAIL_JOINTS / 2)].mean(0) for s_ in stops[1:]]
        for i in np.flatnonzero(mine):
            grip = min(1.0, max(0.0, (t[i] - 0.004) / 0.012))  # у самой резинки волосы не шевелятся
            for k, w in along(t[i], stops[:-1]).items():
                weights[i][(len(strands), k)] = w * grip
        strands.append(dict(name=f'{name}_Tail{"L" if side > 0 else "R"}', joints=joints[:-1], tip=joints[-1], kind='tail', near=[]))

angle = np.degrees(np.arctan2(co[:, 0], -(co[:, 1] - AXIS_Y)))
loose = ~tail & (co[:, 2] < PIVOT)
round_ = ANGLES[args.hair]
first = len(strands)
for n, a in enumerate(round_):
    turn = np.abs((angle - a + 180) % 360 - 180)
    mine = loose & (turn < 22) & (np.hypot(co[:, 0], co[:, 1] - AXIS_Y) > 0.045)
    low = np.percentile(co[mine, 2], 3)
    joints = []
    # У коротких локонов нижние суставы не нужны
    for z in (*[z for z in LEVELS if z > low + 0.012], low):
        near = mine & (np.abs(co[:, 2] - z) < 0.012)
        at = co[near].mean(0) if near.sum() > 2 else (joints[-1] if joints else co[mine].mean(0)).copy()
        at[2] = z
        joints.append(at)
    links = [first + (n + k) % len(round_) for k in (-1, 1)
             if abs((round_[(n + k) % len(round_)] - a + 180) % 360 - 180) < 40]
    strands.append(dict(name=f'{name}_Lock{n}', joints=joints[:-1], tip=joints[-1], kind='lock' if args.hair in TIE else 'bob', near=links))
for i in np.flatnonzero(loose):
    if args.hair in TIE and (co[i][1] > 0.03 or abs(co[i][0]) < 0.034):
        continue  # пучок на затылке и чёлка лежат на голове
    turn = np.array([(angle[i] - a + 180) % 360 - 180 for a in round_])
    left = [k for k in range(len(round_)) if turn[k] >= 0]
    right = [k for k in range(len(round_)) if turn[k] < 0]
    k0 = min(left, key=lambda k: turn[k], default=None)
    k1 = min(right, key=lambda k: -turn[k], default=None)
    share = {}
    d0, d1 = turn[k0] if k0 is not None else 999, -turn[k1] if k1 is not None else 999
    if d0 + d1 <= 40:
        share = {k0: d1 / (d0 + d1), k1: d0 / (d0 + d1)}
    else:  # край прядей: к лицу движение сходит на нет
        k, d = (k0, d0) if d0 < d1 else (k1, d1)
        share = {k: max(0.0, 1 - max(0.0, d - 8) / 22)}
    for k, w in share.items():
        for j, u in along(PIVOT - co[i][2], [PIVOT - z[2] for z in strands[first + k]['joints']]).items():
            if w * u > 0:
                weights[i][(first + k, j)] = w * u

# ----------------------------------------------------------------------------------------------
# Направление прядей
# ----------------------------------------------------------------------------------------------
guide = np.tile((0.0, 0.0, -1.0), (len(co), 1))
if args.hair in TIE:  # волосы стянуты к резинкам, хвосты идут от них; чёлка и локоны у лица свисают
    side = np.where(co[:, 0] > 0, 1.0, -1.0)
    ties = np.array(TIE[args.hair]) * np.stack([side, np.ones(len(co)), np.ones(len(co))], 1)
    back = ~tail & (co[:, 1] > 0)
    guide[back] = (ties - co)[back]
    guide[tail] = (co - ties)[tail]
flow = hair_flow.strand_flow(me, strand_lum, strand_inside, strand_lt, guide, nb)
loose_share = np.array([sum(own.values()) for own in weights]) * np.where(tail, 1.0, 0.7)

arm = bpy.data.objects.new(name + '_Rig', bpy.data.armatures.new(name + '_Rig'))
bpy.context.scene.collection.objects.link(arm)
bpy.ops.object.select_all(action='DESELECT')
bpy.context.view_layer.objects.active = arm
arm.select_set(True)
bpy.ops.object.mode_set(mode='EDIT')
root_bone = arm.data.edit_bones.new('HairRoot')
root_bone.head, root_bone.tail = (0, AXIS_Y, 1.03), (0, AXIS_Y, 1.08)
for s in strands:
    parent = root_bone
    s['bones'] = []
    chain = [*s['joints'], s['tip']]
    for k in range(len(s['joints'])):
        bone = arm.data.edit_bones.new(f'{s["name"]}_{k}')
        bone.head, bone.tail = chain[k], chain[k + 1]
        bone.parent = parent
        parent = bone
        s['bones'].append(bone.name)
bpy.ops.object.mode_set(mode='OBJECT')
for vg in list(hair.vertex_groups):
    hair.vertex_groups.remove(vg)
for b_ in arm.data.bones:
    hair.vertex_groups.new(name=b_.name)
moving = 0
for i, own in enumerate(weights):
    total = sum(own.values())
    moving += total > 0.02
    if total < 0.999:
        hair.vertex_groups['HairRoot'].add([i], 1 - total, 'REPLACE')
    for (k, j), w in own.items():
        hair.vertex_groups[strands[k]['bones'][j]].add([i], w, 'REPLACE')
hair.parent = arm
hair.modifiers.new('Armature', 'ARMATURE').object = arm
print(f'[Hair] strands {len(strands)}, bones {len(arm.data.bones)}, moving verts {moving} of {len(co)}, '
      f'max bones on a vertex {max(len(v.groups) for v in me.vertices)}')
for s in strands:
    print(f'[Hair]   {s["name"]} {np.round([*s["joints"], s["tip"]], 3).tolist()} near {s["near"]}')

# ----------------------------------------------------------------------------------------------
# Подложка по черепу
# ----------------------------------------------------------------------------------------------
def under_hair(i):
    p, n = body_rest[i], Vector(body_normal[i])
    if p[1] > 0.04 and p[2] > 0.966:
        return True
    return p[2] > 1.045 and hair_bvh.ray_cast(Vector(p) + n * 0.0003, n, 0.03)[0] is not None


body.data.calc_loop_triangles()
shell = [t for t in body.data.loop_triangles if all(under_hair(i) for i in t.vertices)]
bm = bmesh.new()
bm.from_mesh(me)
uv_layer, deform = bm.loops.layers.uv.active, bm.verts.layers.deform.active
root_group = hair.vertex_groups['HairRoot'].index
made = {}
for t in shell:
    corner = []
    for i in t.vertices:
        if i not in made:
            made[i] = bm.verts.new(body_rest[i] + body_normal[i] * 0.0005)
            made[i][deform][root_group] = 1.0
        corner.append(made[i])
    for loop in bm.faces.new(corner).loops:
        loop[uv_layer].uv = patch_uv
bm.to_mesh(me)
bm.free()
print(f'[Hair] shell under the hair: {len(shell)} triangles')
# Генератор отдаёт гранёные нормали: на солнце волосы смотрелись вырезанными из дерева
bpy.ops.object.select_all(action='DESELECT')
hair.select_set(True)
bpy.context.view_layer.objects.active = hair
if me.has_custom_normals:
    bpy.ops.mesh.customdata_custom_splitnormals_clear()
bpy.ops.object.shade_smooth_by_angle(angle=math.radians(80))
co = np.array([tuple(v.co) for v in me.vertices])
hair_flow.write_flow(me, flow, loose_share)

if args.png:  # грубая проба весов: пряди отклонены на 25° от головы
    scene = bpy.context.scene
    scene.render.engine = 'BLENDER_WORKBENCH'
    scene.display.shading.light = 'STUDIO'
    scene.display.shading.color_type = 'TEXTURE'
    scene.render.resolution_x = scene.render.resolution_y = 420
    img = bpy.data.images.new('view', SIZE, SIZE)
    img.pixels.foreach_set(base.ravel())
    nodes[0].image = img
    me.materials[0].node_tree.nodes.active = nodes[0]
    body.data.materials.clear()
    cam = bpy.data.objects.new('Cam', bpy.data.cameras.new('Cam'))
    scene.collection.objects.link(cam)
    scene.camera = cam
    cam.data.type, cam.data.ortho_scale = 'ORTHO', 0.32
    for bend in (0, 1):
        for s in strands:
            for k, bone in enumerate(s['bones']):
                pb = arm.pose.bones[bone]
                pb.rotation_mode = 'QUATERNION'
                head_ = Vector(s['joints'][k])
                away = Vector((head_.x, head_.y - AXIS_Y, 0)).normalized()
                axis = pb.bone.matrix_local.to_3x3().inverted() @ away.cross(Vector((0, 0, -1)))
                pb.rotation_quaternion = Matrix.Rotation(-math.radians(12 * bend), 3, axis).to_quaternion()
        for tag, d in (('a', (0, -1, 0)), ('b', (1, 0, 0)), ('c', (0.6, 0.8, 0.2))):
            d = Vector(d).normalized()
            cam.location = Vector((0, 0.01, 1.0)) + d * 2
            cam.rotation_euler = (-d).to_track_quat('-Z', 'Y').to_euler()
            scene.render.filepath = os.path.abspath(f'{args.png}/{name}_{bend}{tag}.png')
            bpy.ops.render.render(write_still=True)
    for pb in arm.pose.bones:
        pb.rotation_quaternion = (1, 0, 0, 0)

# ----------------------------------------------------------------------------------------------
# Файлы
# ----------------------------------------------------------------------------------------------
os.makedirs(OUT, exist_ok=True)


def save(rgb, alpha, file_name, colorspace, folder=OUT):
    a = np.ones((SIZE, SIZE, 4), np.float32)
    a[..., :3] = rgb if rgb.ndim == 3 else rgb[..., None]
    a[..., 3] = alpha
    img = bpy.data.images.new(file_name, SIZE, SIZE, alpha=True)
    img.colorspace_settings.name = colorspace
    img.pixels.foreach_set(a.ravel())
    img.filepath_raw = os.path.abspath(os.path.join(folder, file_name))
    img.file_format = 'PNG'
    img.save()


save(base[..., :3], 1.0, f'{name}.png', 'sRGB')
save(normal[..., :3], 1.0, f'{name}_normal.png', 'Non-Color')
save(metal, smooth, f'{name}_metallic_smoothness.png', 'Non-Color')
save(quality, 1.0, f'{name}_quality.png', 'Non-Color')
if args.png:
    source_view[ring, :3] = (0, 0.4, 1)
    save(source_view[..., :3], 1.0, f'{name}_classes.png', 'sRGB', args.png)
with open(OUT + name + '.json', 'w', encoding='utf-8') as f:
    json.dump({'hidden': [round(float(c), 6) for i in sorted(hid) for c in body_rest[i]],
               # Unity сверяет по ним место сетки: x, y, z Blender
               'min': co.min(0).round(5).tolist(), 'max': co.max(0).round(5).tolist(),
               # Пряди подряд, плоскими списками: вложенные классы JsonUtility в скриптах Tools/Unity не читает
               'strandBones': [b_ for s in strands for b_ in s['bones']], 'boneCount': [len(s['bones']) for s in strands],
               'tips': [round(float(c), 6) for s in strands for c in s['tip']], 'kinds': [s['kind'] for s in strands],
               'near': [([*s['near'], -1, -1])[k] for s in strands for k in (0, 1)]}, f)

for o in [o for o in bpy.data.objects if o not in (hair, arm)]:
    bpy.data.objects.remove(o)
me.materials[0].name = 'Material'
me.materials[0].use_nodes = False
bpy.ops.object.select_all(action='DESELECT')
hair.select_set(True)
arm.select_set(True)
bpy.context.view_layer.objects.active = arm
bpy.ops.export_scene.fbx(filepath=os.path.abspath(OUT + name + '.fbx'), use_selection=True, object_types={'ARMATURE', 'MESH'},
                         use_mesh_modifiers=False, add_leaf_bones=False, use_armature_deform_only=False, bake_anim=False, apply_unit_scale=True,
                         apply_scale_options='FBX_SCALE_ALL', bake_space_transform=True, axis_forward='-Z', axis_up='Y',
                         path_mode='STRIP', embed_textures=False, colors_type='LINEAR')
print(f'[Hair] exported {name}')
