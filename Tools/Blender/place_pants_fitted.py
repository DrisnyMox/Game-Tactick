"""
Ставит штаны, которые пользователь подогнал сам в 3ds Max поверх результата place_pants.py, на скелет тела
Assets/Models/20261121003938_8b8745d5.fbx. Первые - AtlantisPants Корпорации «Атлантис».

Запуск (из корня проекта):
    "E:\\Software\\Blender\\blender.exe" --background --factory-startup --python Tools/Blender/place_pants_fitted.py -- ^
        --src AtlantisPants_on_body.fbx --out Assets/Models/Gear/AtlantisPants.fbx

Источник - файл, который дал пользователю merge штанов place_pants.py с телом (штаны и Body одним FBX, 3ds Max 2018
не ставит два FBX в одну сцену). Пользователь правит форму в Max и сохраняет в тот же файл. Форма - пользователя,
скриптом заново не сажается: после его правки штаны из исходника генератора не пересобирать (place_pants.py
затёр бы правку). Что делается:
  * берётся меш штанов (имя --mesh), тело и скелеты из файла отбрасываются. Вершины - в покое скелета, в единицах
    тела (merge писал так же, как place_pants.py); вершины в одной точке, разрезанные экспортом из Max, свариваются;
  * нормали гладкие заново, как в place_pants.py: свои нормали из Max после правки формы дали бы гранёный вид;
  * веса - заново с ближайшей кожи тела (как place_pants.py), не больше SKIN_BONES костей; у кусков одной ноги
    (по связности, все вершины по одну сторону от середины с запасом OWN_LEG_X) вес другой ноги отдаётся своей
    ноге (own_leg: у верха чулка ближайшая кожа - другое бедро);
  * развёртка - из файла (пользователь её не менял), поэтому текстуры <out>_Textures и маска цвета качества
    остаются от place_pants.py. Маска тела <out>_BodyMask.json тоже остаётся: её проверяет measure_gear.py.
Координаты как в rig_model_8b8745d5.py: лицом в -Y, левая сторона персонажа на +X, рост тела 1,088.
"""
import argparse
import os
import sys

import bmesh
import bpy
import numpy as np
from mathutils import Matrix

sys.dont_write_bytecode = True  # без __pycache__ в Tools/Blender
sys.path.append(os.path.dirname(os.path.abspath(__file__)))
from gear_poses import SKIN_BONES, limit_bones, set_pose  # noqa: E402

BODY_PATH = 'Assets/Models/20261121003938_8b8745d5.fbx'
OWN_LEG_X = 0.015  # как в place_pants.py: кусок одной ноги может заходить за середину тела на столько
WELD = 1e-5        # вершины ближе этого - одна вершина, разрезанная экспортом из Max

argv = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
parser = argparse.ArgumentParser()
parser.add_argument('--src', required=True)
parser.add_argument('--out', required=True)
parser.add_argument('--mesh', default='AtlantisPants')
args = parser.parse_args(argv)
src, out = os.path.abspath(args.src), os.path.abspath(args.out)

bpy.ops.wm.read_factory_settings(use_empty=True)


def import_new(path):
    before = set(bpy.data.objects)
    bpy.ops.import_scene.fbx(filepath=path)
    return [o for o in bpy.data.objects if o not in before]


import_new(os.path.abspath(BODY_PATH))
arm_obj = bpy.data.objects['Armature']
body = bpy.data.objects['Body']
limit_bones(body)
set_pose(arm_obj, 'tpose')

new = import_new(src)
pants = next(o for o in new if o.type == 'MESH' and o.name.startswith(args.mesh))
mw = pants.matrix_world.copy()
pants.parent = None
pants.modifiers.clear()
me = pants.data
me.transform(mw)
pants.matrix_world = Matrix.Identity(4)
for o in new:
    if o is not pants:
        bpy.data.objects.remove(o)
pants.name = args.mesh
# Max пишет FBX с разрезанными вершинами: у AtlantisPants 79 пар в одной точке, 114 кусков вместо 73. На разрезе
# гладкие нормали ломаются (видна грань), поэтому вершины в одной точке свариваются - куски как у place_pants.py
bm = bmesh.new()
bm.from_mesh(me)
n0 = len(bm.verts)
bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=WELD)
bm.to_mesh(me)
bm.free()
print(f'[Fitted] welded verts at one point: {n0 - len(me.vertices)}')
co = np.array([tuple(v.co) for v in me.vertices])
print(f'[Fitted] {args.mesh}: verts {len(me.vertices)}, faces {len(me.polygons)}, '
      f'min {co.min(0).round(3)}, max {co.max(0).round(3)}')

bpy.ops.object.select_all(action='DESELECT')
pants.select_set(True)
bpy.context.view_layer.objects.active = pants
if me.has_custom_normals:
    bpy.ops.mesh.customdata_custom_splitnormals_clear()
me.shade_smooth()

# ----------------------------------------------------------------------------------------------
# Веса с кожи, у кусков одной ноги - только своя нога
# ----------------------------------------------------------------------------------------------
for vg in list(pants.vertex_groups):
    pants.vertex_groups.remove(vg)
for g in body.vertex_groups:
    pants.vertex_groups.new(name=g.name)
transfer = pants.modifiers.new('WeightTransfer', 'DATA_TRANSFER')
transfer.object = body
transfer.use_vert_data = True
transfer.data_types_verts = {'VGROUP_WEIGHTS'}
transfer.vert_mapping = 'POLYINTERP_NEAREST'
transfer.layers_vgroup_select_src = 'ALL'
transfer.layers_vgroup_select_dst = 'NAME'
bpy.ops.object.modifier_apply(modifier=transfer.name)
limit_bones(pants)

bm = bmesh.new()
bm.from_mesh(me)
bm.verts.ensure_lookup_table()
piece = np.full(len(me.vertices), -1)
for v0 in bm.verts:
    if piece[v0.index] >= 0:
        continue
    piece[v0.index] = v0.index
    stack = [v0]
    while stack:
        v = stack.pop()
        for e in v.link_edges:
            w = e.other_vert(v)
            if piece[w.index] < 0:
                piece[w.index] = v0.index
                stack.append(w)
bm.free()
moved = 0
for k in np.unique(piece):
    idx = np.flatnonzero(piece == k)
    x = co[idx, 0]
    own = 'Left' if x.min() > -OWN_LEG_X else 'Right' if x.max() < OWN_LEG_X else None
    if own is None:
        continue
    other = 'Right' if own == 'Left' else 'Left'
    for i in idx:
        for g in list(me.vertices[int(i)].groups):
            gname = pants.vertex_groups[g.group].name
            if gname.startswith(other) and g.weight > 0:
                w = g.weight
                pants.vertex_groups[g.group].remove([int(i)])
                pants.vertex_groups[own + gname[len(other):]].add([int(i)], w, 'ADD')
                moved += 1
print(f'[Fitted] pieces {len(np.unique(piece))}, weights of the other leg moved to own leg: {moved}')
bad = [v.index for v in me.vertices if not v.groups]
if bad or max(len(v.groups) for v in me.vertices) > SKIN_BONES:
    raise RuntimeError(f'{args.mesh}: bad weights ({len(bad)} vertices without bones)')
used = {pants.vertex_groups[g.group].name for v in me.vertices for g in v.groups if g.weight > 0}
print(f'[Fitted] bones: {sorted(used)}')

# ----------------------------------------------------------------------------------------------
# Экспорт, как place_pants.py
# ----------------------------------------------------------------------------------------------
pants.parent = arm_obj
pants.modifiers.new('Armature', 'ARMATURE').object = arm_obj
bpy.data.objects.remove(body)
for k in reversed(range(1, len(me.materials))):
    me.materials.pop(index=k)
me.materials[0].name = 'Material'
for m in bpy.data.materials:
    m.use_nodes = False
bpy.ops.object.select_all(action='DESELECT')
arm_obj.select_set(True)
pants.select_set(True)
bpy.context.view_layer.objects.active = arm_obj
bpy.ops.export_scene.fbx(
    filepath=out,
    use_selection=True,
    object_types={'ARMATURE', 'MESH'},
    use_mesh_modifiers=False,
    add_leaf_bones=False,
    use_armature_deform_only=True,
    bake_anim=False,
    apply_unit_scale=True,
    apply_scale_options='FBX_SCALE_ALL',
    bake_space_transform=True,
    axis_forward='-Z',
    axis_up='Y',
    path_mode='STRIP',
    embed_textures=False,
)
print(f'[Fitted] exported {out}, verts {len(me.vertices)}')
