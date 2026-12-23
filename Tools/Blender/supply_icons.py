"""Съёмка припасов для рюкзака, бесплатного набора и верстака.
Из корня проекта: blender -b --factory-startup -P Tools/Blender/supply_icons.py
Сначала проверь PNG в .utmp/SupplyIcons, затем перенеси в Assets/Loop/UI/Icons с сохранением .meta.
GrenadeModel.fbx и GrenadePalette.png перенеси в Assets/Weapons, сохрани параметры импорта.
После -- можно передать только нужные ItemId, например -- Medkit RifleAmmo.
"""
import math
import sys
from pathlib import Path

import bpy
from mathutils import Matrix, Vector

ASSETS = Path(__file__).resolve().parents[2] / 'Assets'
OUTPUT = ASSETS.parent / '.utmp/SupplyIcons'
MEDKIT = ASSETS / 'Models/Medkit'


def material(name, color, metallic, roughness):
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    shader = mat.node_tree.nodes['Principled BSDF']
    shader.inputs['Base Color'].default_value = (*color, 1)
    shader.inputs['Metallic'].default_value = metallic
    shader.inputs['Roughness'].default_value = roughness
    return mat


def texture(mat, path, channel, data=False):
    nodes = mat.node_tree
    tex = nodes.nodes.new('ShaderNodeTexImage')
    tex.image = bpy.data.images.load(str(path))
    if data:
        tex.image.colorspace_settings.name = 'Non-Color'
    nodes.links.new(tex.outputs['Color'], nodes.nodes['Principled BSDF'].inputs[channel])
    return tex


def mesh_from_fbx(path):
    bpy.ops.import_scene.fbx(filepath=str(path))
    return [o for o in bpy.context.selected_objects if o.type == 'MESH']


def coat(obj, mat):
    obj.data.materials.clear()
    obj.data.materials.append(mat)
    return obj


def medkit():
    mat = material('Medkit', (1, 1, 1), 0, 0.45)
    folder = MEDKIT / 'Textures'
    texture(mat, folder / 'Medkit.png', 'Base Color')
    texture(mat, folder / 'Medkit_emission.png', 'Emission Color')
    metal = texture(mat, folder / 'Medkit_metallic_smoothness.png', 'Metallic', True)
    shader = mat.node_tree.nodes['Principled BSDF']
    shader.inputs['Emission Strength'].default_value = 2.2
    rough = mat.node_tree.nodes.new('ShaderNodeMath')
    rough.operation = 'SUBTRACT'
    rough.inputs[0].default_value = 1
    mat.node_tree.links.new(metal.outputs['Alpha'], rough.inputs[1])
    mat.node_tree.links.new(rough.outputs[0], shader.inputs['Roughness'])
    for part in ('MedkitCase', 'MedkitInjector'):
        for obj in mesh_from_fbx(MEDKIT / (part + '.fbx')):
            coat(obj, mat)
    # В FBX лицевые грани двух перекладин лежат в одной плоскости.
    # Для трассировки лучей приподнимаем вертикальную перекладину на 0,15 мм.
    for v in bpy.data.objects['CaseLid'].data.vertices:
        if abs(v.co.x) < 0.008 and 0.034 < v.co.z < 0.094:
            v.co.y += 0.00015
    # Кейс закрыт, инъектор опирается на край крышки, не перекрывая крест.
    injector = bpy.data.objects['InjectorBody']
    injector.location = (-0.073, 0.052, 0.002)
    injector.rotation_euler.y = -0.27


def bevel(obj, width):
    mod = obj.modifiers.new('Кромка', 'BEVEL')
    mod.width = width
    mod.segments = 3
    mod.harden_normals = True
    return obj


def rounds(kind):
    """Одинаковое освещение, разные силуэты и цветовые метки даже у маленьких иконок."""
    gold = material('Латунь', (0.83, 0.47, 0.12), 0.76, 0.26)
    copper = material('Медь', (0.72, 0.21, 0.075), 0.68, 0.29)
    steel = material('Воронёная сталь', (0.12, 0.19, 0.27), 0.72, 0.3)
    nickel = material('Никель', (0.59, 0.69, 0.76), 0.78, 0.25)
    dark = material('Графит', (0.025, 0.038, 0.055), 0.42, 0.35)
    red = material('Красный пластик', (0.62, 0.017, 0.02), 0.08, 0.38)
    blue = material('Кобальт', (0.035, 0.31, 0.72), 0.32, 0.32)
    yellow = material('Сигнальная полоса', (1.0, 0.55, 0.026), 0.26, 0.34)
    olive = material('Олива', (0.19, 0.26, 0.075), 0.29, 0.38)
    # Профили декоративных мешей в условных единицах.
    def shape(mat, profile, ribs=0):
        n = 96
        points = []
        faces = []
        for j, (z, radius) in enumerate(profile):
            for i in range(n):
                a = math.tau * i / n
                r = radius * (1 + ribs * math.cos(24 * a))
                points.append((r * math.cos(a), r * math.sin(a), z))
                if j:
                    b = n * (j - 1)
                    k, m = b + i, b + (i + 1) % n
                    faces.append((k, m, m+n, k+n))
        last = len(points) - n
        faces += [tuple(reversed(range(n))), tuple(range(last, last+n))]
        mesh = bpy.data.meshes.new(mat.name)
        mesh.from_pydata(points, [], faces)
        for poly in mesh.polygons:
            poly.use_smooth = poly.loop_total == 4
        obj = bpy.data.objects.new(mat.name, mesh)
        bpy.context.collection.objects.link(obj)
        coat(obj, mat)

    def band(mat, z, h, r):
        d = min(0.022, h/4)
        shape(mat, [(z, r-d), (z+d, r), (z+h-d, r), (z+h, r-d)])

    if kind in ('rifle', 'heavy'):
        heavy = kind == 'heavy'
        case = steel if heavy else gold
        band(nickel if heavy else gold, 0, .15, .51)
        band(dark, .14, .09, .45)
        shape(case, [(.22,.46),(.27,.51),(.33,.51),(2.29,.48),(2.34,.47),
                     (2.66,.34),(2.72,.33),(2.98,.33)])
        band(nickel if heavy else gold, 2.94, .075, .345)
        shape(copper, [(3,.295),(3.34,.29),(3.61,.24),(3.86,.16),(4.14,.035)])
        if heavy:
            band(blue, .35, .38, .515)
            band(nickel, .77, .08, .51)
            band(blue, 2, .15, .496)
            shape(nickel, [(3.51,.27),(3.81,.21),(4.13,.1),(4.27,.035)])
        poses = [(-.55,0,0,-.085),(.55,.16,.25,.1)] if heavy else [(-1,.15,0,-.16),(0,-.15,.17,0),(1,.13,0,.16)]
    elif kind == 'shot':
        band(gold, 0, .13, .68)
        band(gold, .12, .62, .62)
        band(dark, .69, .08, .62)
        shape(red, [(.74,.59),(2.34,.59),(2.4,.56)], .012)
        band(gold, 1.97, .095, .605)
        band(red, 2.36, .09, .59)
        shape(dark, [(2.44,.49),(2.45,.46)])
        shape(red, [(2.45,.44),(2.46,.39),(2.5,.08)], .08)
        poses = [(-.67,.35,.44,-.13),(.67,.35,.44,.13),(0,-.83,0,0)]
    else:
        band(gold, 0, .16, .93)
        band(dark, .15, .12, .81)
        band(gold, .24, 1.26, .86)
        band(dark, 1.46, .16, .89)
        band(nickel, 1.54, .075, .9)
        shape(olive, [(1.6,.8),(2.36,.8),(2.6,.76),(2.86,.65),(3.03,.52),(3.17,.34),(3.22,.14)])
        band(yellow, 1.83, .28, .82)
        band(yellow, 2.18, .085, .815)
        band(dark, 3.12, .14, .42)
        band(nickel, 3.25, .1, .31)
        poses = [(0,0,0,0)]
    for obj in list(bpy.context.scene.objects):
        for j, (x,y,z,angle) in enumerate(poses):
            part = obj if j == 0 else obj.copy()
            if j:
                bpy.context.collection.objects.link(part)
            part.location = (x,y,z)
            part.rotation_euler.y = angle


def grenade(game=False):
    # Общий силуэт для инвентаря и летящей гранаты. В игре меньше сегментов.
    olive = material('Эмаль', (0.16, 0.205, 0.065), 0.28, 0.51)
    steel = material('Сталь', (0.28, 0.32, 0.34), 0.77, 0.32)
    dark = material('Чернёный металл', (0.055, 0.07, 0.085), 0.63, 0.39)
    yellow = material('Краска', (0.98, 0.57, 0.055), 0.22, 0.45)
    segments = 16 if game else 48
    bpy.ops.mesh.primitive_uv_sphere_add(segments=segments, ring_count=12 if game else 32)
    body = coat(bpy.context.object, olive)
    body.scale.z = 1 / 0.75
    bpy.ops.object.shade_smooth()
    for z, r, h, mat in ((-0.12, 1.014, 0.076, dark), (0.82, 0.829, 0.107, yellow),
                         (1.18, 0.585, 0.17, dark), (1.38, 0.43, 0.32, steel)):
        bpy.ops.mesh.primitive_cylinder_add(vertices=segments, radius=r, depth=h, location=(0, 0, z))
        bevel(coat(bpy.context.object, mat), 0.028).modifiers[0].segments = 1 if game else 3
    for x, z, length, rot in ((0.18, 1.62, 1.38, 0), (1.023, 1.24, 0.94, 1.02),
                              (1.277, 0.3, 1.23, 1.525)):
        bpy.ops.mesh.primitive_cube_add(size=1, location=(x, 0, z), rotation=(0, rot, 0))
        handle = coat(bpy.context.object, steel)
        handle.dimensions = (length, 0.38, 0.156)
        bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
        bevel(handle, 0.037).modifiers[0].segments = 1 if game else 3
    bpy.ops.mesh.primitive_cylinder_add(vertices=segments, radius=0.105, depth=0.28,
                                       location=(-0.2, -0.4, 1.47), rotation=(1.57, 0, 0))
    coat(bpy.context.object, steel)
    bpy.ops.mesh.primitive_torus_add(major_segments=segments, minor_segments=6 if game else 12,
                                    major_radius=0.49, minor_radius=0.064,
                                    location=(-0.68, -0.47, 1.61), rotation=(1.47, 0, -0.22))
    coat(bpy.context.object, steel)
    bpy.ops.object.shade_smooth()


def export_grenade():
    """Один меш, одна палитра и один материал на весь Model в Grenade.prefab."""
    bpy.ops.wm.read_factory_settings(use_empty=True)
    grenade(game=True)
    colors = []
    for part in list(bpy.context.scene.objects):
        bpy.context.view_layer.objects.active = part
        for mod in list(part.modifiers):
            bpy.ops.object.modifier_apply(modifier=mod.name)
        color = tuple(part.active_material.node_tree.nodes['Principled BSDF'].inputs['Base Color'].default_value)
        if color not in colors:
            colors.append(color)
        uv = part.data.uv_layers.active or part.data.uv_layers.new()
        for loop in uv.data:
            loop.uv = ((colors.index(color) + 0.5) / 4, 0.5)
        part.data.materials.clear()
    assert len(colors) == 4
    palette = bpy.data.images.new('GrenadePalette', width=32, height=8)
    palette.pixels[:] = [v for color in colors for _ in range(8) for v in color] * 8
    palette.filepath_raw = str(OUTPUT / 'GrenadePalette.png')
    palette.file_format = 'PNG'
    palette.save()
    bpy.ops.object.select_all(action='SELECT')
    bpy.context.view_layer.objects.active = bpy.context.scene.objects[0]
    bpy.ops.object.join()
    obj = bpy.context.object
    obj.name = obj.data.name = 'GrenadeModel'
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    obj.data.transform(Matrix.Translation((0, 0, -0.007)) @ Matrix.Scale(0.032, 4))
    bpy.ops.export_scene.fbx(filepath=str(OUTPUT / 'GrenadeModel.fbx'), object_types={'MESH'},
                             bake_anim=False, apply_unit_scale=True, apply_scale_options='FBX_SCALE_ALL',
                             bake_space_transform=True, axis_forward='-Z', axis_up='Y')


def render(item, build, view, tilt):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    build()
    bpy.context.view_layer.update()
    scene = bpy.context.scene
    scene.render.engine = 'CYCLES'
    scene.cycles.samples = 24
    scene.cycles.max_bounces = 4
    scene.cycles.use_denoising = True
    scene.render.film_transparent = True
    scene.render.resolution_x = scene.render.resolution_y = 256
    scene.render.resolution_percentage = 100
    scene.render.image_settings.color_mode = 'RGBA'
    scene.view_settings.look = 'AgX - Medium High Contrast'
    scene.world = bpy.data.worlds.new('Studio')
    scene.world.color = (0.32, 0.37, 0.44)

    rotation = Vector(view).to_track_quat('Z', 'Y').to_matrix() @ Matrix.Rotation(math.radians(tilt), 3, 'Z')
    points = [rotation.transposed() @ (obj.matrix_world @ v.co)
              for obj in scene.objects if obj.type == 'MESH' for v in obj.data.vertices]
    lo, hi = (Vector(fn(coords) for coords in zip(*points)) for fn in (min, max))
    center = rotation @ ((lo + hi) / 2)
    side = max((hi - lo)[:2]) * 1.09
    bpy.ops.object.camera_add(location=center + rotation @ Vector((0, 0, 3*side)))
    camera = scene.camera = bpy.context.object
    camera.rotation_euler = rotation.to_euler()
    camera.data.type = 'ORTHO'
    camera.data.ortho_scale = side
    camera.data.clip_end = side * 8
    for xyz, power, size, color in (
        ((-1.15, 1.6, 1.4), 90, 1.6, (1, 0.88, 0.74)),
        ((1.25, 0.2, 1.6), 48, 1.1, (0.65, 0.8, 1)),
        ((0.2, 1.1, -1.3), 135, 1.5, (0.73, 0.92, 1)),
    ):
        offset = rotation @ Vector(xyz) * side
        bpy.ops.object.light_add(type='AREA', location=center + offset)
        lamp = bpy.context.object
        lamp.rotation_euler = offset.to_track_quat('Z', 'Y').to_euler()
        lamp.data.energy = power * side**2
        lamp.data.size = size * side
        lamp.data.color = color
    scene.render.filepath = str(OUTPUT / f'Supply_{item}.png')
    bpy.ops.render.render(write_still=True)


if __name__ == '__main__':
    icons = {
        'Medkit': (medkit, (-0.45, 1, 0.43), -5),
        'RifleAmmo': (lambda: rounds('rifle'), (0.28, -1, 0.36), 18),
        'HeavyAmmo': (lambda: rounds('heavy'), (0.24, -1, 0.42), 24),
        'ShotgunAmmo': (lambda: rounds('shot'), (0.21, -1, 0.58), 15),
        'LauncherAmmo': (lambda: rounds('launcher'), (0.35, -1, 0.4), 29),
        'Grenade': (grenade, (0.32, -1, 0.44), 24),
    }
    items = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else icons
    OUTPUT.mkdir(parents=True, exist_ok=True)
    for name in items:
        render(name, *icons[name])
        if name == 'Grenade':
            export_grenade()
