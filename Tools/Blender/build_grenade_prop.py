"""
Создаёт двухчастный FBX реквизита гранаты в руке (Assets/Weapons/GrenadeProp.fbx):
  - GrenadeBody: корпус гранаты, кольца, запал и предохранительная скоба (держит правая рука);
  - GrenadePinRing: чека и вытяжное кольцо (выдёргивается левой рукой при взведении).

Геометрия и UV-палитра (GrenadePalette.png) полностью совпадают с Tools/Blender/supply_icons.py
и Assets/Weapons/GrenadeModel.fbx.

Запуск из корня проекта:
    "E:\Software\Blender\blender.exe" --background --factory-startup --python Tools/Blender/build_grenade_prop.py
"""
from pathlib import Path
import sys

import bpy
from mathutils import Matrix

ROOT_DIR = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(Path(__file__).resolve().parent))
import supply_icons  # noqa: E402

OUT_FBX = ROOT_DIR / 'Assets' / 'Weapons' / 'GrenadeProp.fbx'


def bake_palette_uv(objs, colors):
    for part in objs:
        bpy.context.view_layer.objects.active = part
        for mod in list(part.modifiers):
            bpy.ops.object.modifier_apply(modifier=mod.name)
        color = tuple(part.active_material.node_tree.nodes['Principled BSDF'].inputs['Base Color'].default_value)
        if color not in colors:
            colors.append(color)
        uv = part.data.uv_layers.active or part.data.uv_layers.new()
        idx = colors.index(color)
        for loop in uv.data:
            loop.uv = ((idx + 0.5) / 4.0, 0.5)
        part.data.materials.clear()


def join_parts(parts, name, transform):
    bpy.ops.object.select_all(action='DESELECT')
    for p in parts:
        p.select_set(True)
    bpy.context.view_layer.objects.active = parts[0]
    bpy.ops.object.join()
    obj = bpy.context.object
    obj.name = name
    obj.data.name = name
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    obj.data.transform(transform)
    return obj


def main():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    supply_icons.grenade(game=True)

    all_objs = list(bpy.context.scene.objects)
    # В supply_icons.grenade(game=True) последние два объекта — ось-цилиндр чеки и тор вытяжного кольца.
    if len(all_objs) < 4:
        raise RuntimeError(f'Неожиданное число частей гранаты: {len(all_objs)}')

    colors = []
    bake_palette_uv(all_objs, colors)
    if len(colors) != 4:
        raise RuntimeError(f'Ожидались 4 цвета палитры, получено {len(colors)}')

    pin_parts = all_objs[-2:]
    body_parts = all_objs[:-2]
    scale_xform = Matrix.Translation((0.0, 0.0, -0.007)) @ Matrix.Scale(0.032, 4)

    body_obj = join_parts(body_parts, 'GrenadeBody', scale_xform)
    pin_obj = join_parts(pin_parts, 'GrenadePinRing', scale_xform)
    pin_obj.parent = body_obj

    bpy.ops.object.select_all(action='DESELECT')
    body_obj.select_set(True)
    pin_obj.select_set(True)
    bpy.context.view_layer.objects.active = body_obj

    OUT_FBX.parent.mkdir(parents=True, exist_ok=True)
    bpy.ops.export_scene.fbx(
        filepath=str(OUT_FBX),
        use_selection=True,
        object_types={'MESH'},
        bake_anim=False,
        apply_unit_scale=True,
        apply_scale_options='FBX_SCALE_ALL',
        bake_space_transform=True,
        axis_forward='-Z',
        axis_up='Y',
        path_mode='STRIP',
        embed_textures=False,
    )
    print(f'[GrenadeProp] exported {OUT_FBX}')


if __name__ == '__main__':
    main()
