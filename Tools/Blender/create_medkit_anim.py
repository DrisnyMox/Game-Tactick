"""
Создаёт реалистичную Humanoid-анимацию использования аптечки (UseMedkit.fbx, 60 fps, 132 кадра = 2.20 с)
на скелете модели игрока Assets/Models/20261121003938_8b8745d5.fbx и экспортирует её
в Assets/Characters/Survivor/Animations/UseMedkit.fbx.

Сюжет анимации:
  - 0..14  (0.00..0.23 с): плавный вход, тянется к подсумку на поясе;
  - 14..32 (0.23..0.53 с): левая рука поднимает кейс к груди/левому плечу, правая отщёлкивает крышку и достаёт инъектор;
  - 32..58 (0.53..0.97 с): правая рука выводит инъектор и прижимает сопло к правой ключице/верхней части груди;
  - 58..105(0.97..1.75 с): большой палец жмёт поршень (впрыск/распыление био-сыворотки), грудь слегка выдыхает;
  - 105..132(1.75..2.20 с): убирает инъектор и кейс к поясу, плавный возврат к боевой стойке.

Запуск из корня проекта:
    "E:\Software\Blender\blender.exe" --background --factory-startup --python Tools/Blender/create_medkit_anim.py [-- --preview]
"""
import argparse
import math
import os
import sys

import bpy
from mathutils import Euler, Matrix, Quaternion, Vector

argv = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
parser = argparse.ArgumentParser()
parser.add_argument('--preview', action='store_true')
args = parser.parse_args(argv)

ROOT_DIR = os.path.abspath(os.path.join(os.path.dirname(__file__), '..', '..'))
SRC_FBX = os.path.join(ROOT_DIR, 'Assets', 'Models', '20261121003938_8b8745d5.fbx')
CASE_FBX = os.path.join(ROOT_DIR, 'Assets', 'Models', 'Medkit', 'MedkitCase.fbx')
INJ_FBX = os.path.join(ROOT_DIR, 'Assets', 'Models', 'Medkit', 'MedkitInjector.fbx')
TEX_DIR = os.path.join(ROOT_DIR, 'Assets', 'Models', 'Medkit', 'Textures')
OUT_PATH = os.path.join(ROOT_DIR, 'Assets', 'Characters', 'Survivor', 'Animations', 'UseMedkit.fbx')
PREVIEW_DIR = os.path.join(ROOT_DIR, 'Temp', 'MedkitAnimPreview')

FPS = 60
TOTAL_FRAMES = 132  # 2.20 с при 60 fps


def medkit_finger_poses(thumb_press: float = 0.0, left_hold: float = 1.0, right_hold: float = 1.0):
    """
    Пальцы левой руки (держат кейс за нижнюю кромку) и правой (хват цилиндра инъектора + нажатие поршня большим пальцем).
    thumb_press: 0.0 (поднят над поршнем) -> 1.0 (глубоко вдавлен в поршень).
    """
    poses = {}
    # Левая рука (+X, пальцы гнутся вокруг +Y): мягкая плоская опора ладонью снизу, чтобы кончики не пробивали корпус
    lh = left_hold
    for finger, p_deg, i_deg, d_deg in (
        ('Index', 18, 22, 14),
        ('Middle', 20, 24, 16),
        ('Ring', 22, 26, 18),
        ('Little', 24, 28, 20),
    ):
        poses[f'Left{finger}Proximal'] = (0, p_deg * lh, 0)
        poses[f'Left{finger}Intermediate'] = (0, i_deg * lh, 0)
        poses[f'Left{finger}Distal'] = (0, d_deg * lh, 0)
    poses['LeftThumbProximal'] = (-10 * lh, 6 * lh, -14 * lh)
    poses['LeftThumbIntermediate'] = (0, 8 * lh, -6)
    poses['LeftThumbDistal'] = (0, 6 * lh, 0)

    # Правая рука (-X, пальцы гнутся вокруг -Y) — плотный обхват цилиндра инъектора без зазора
    rh = right_hold
    for finger, p_deg, i_deg, d_deg in (
        ('Index', 74, 86, 58),
        ('Middle', 78, 90, 62),
        ('Ring', 80, 92, 64),
        ('Little', 82, 94, 66),
    ):
        poses[f'Right{finger}Proximal'] = (0, -p_deg * rh, 0)
        poses[f'Right{finger}Intermediate'] = (0, -i_deg * rh, 0)
        poses[f'Right{finger}Distal'] = (0, -d_deg * rh, 0)

    # Большой палец правой руки: прижат ближе к поршню/торцу инъектора
    tp = thumb_press
    poses['RightThumbProximal'] = (10 + 5 * tp, 8 + 10 * tp, -(12 + 8 * tp))
    poses['RightThumbIntermediate'] = (6 + 4 * tp, 14 + 12 * tp, -4)
    poses['RightThumbDistal'] = (0, 12 + 12 * tp, 0)
    return poses


def build_keyframes():
    """
    Координаты Blender: лицо -Y, верх +Z, левый бок +X, правый бок -X.
    На верхних слоях Unity (Rifle + Rifle Torso) работают Spine, Chest, Neck, Head, плечи, руки и пальцы;
    ноги держим в спокойной стойке для визуального контроля силуэта.
    """
    neutral_legs = dict(
        RightUpperLeg=(-8, -2, -2), RightLowerLeg=(16, 0, 0), RightFoot=(-8, 0, 0), RightToes=(2, 0, 0),
        LeftUpperLeg=(-6, 2, 2), LeftLowerLeg=(12, 0, 0), LeftFoot=(-6, 0, 0), LeftToes=(2, 0, 0),
    )

    def pose(thumb_press=0.0, left_hold=1.0, right_hold=1.0, **kw):
        merged = dict(neutral_legs)
        merged.update(medkit_finger_poses(thumb_press=thumb_press, left_hold=left_hold, right_hold=right_hold))
        merged.update(kw)
        return merged

    return [
        # 0 (0.00 с): вход из спокойной стойки с оружием
        (0, pose(
            thumb_press=0.0, left_hold=0.5, right_hold=0.5,
            Spine=(6, 0, 0), Chest=(4, 0, 0), Neck=(-3, 0, 0), Head=(-4, 0, 0),
            RightShoulder=(0, -6, 6), RightUpperArm=(10, -54, 22), RightLowerArm=(0, 0, 56), RightHand=(0, 0, 0),
            LeftShoulder=(0, 6, -6), LeftUpperArm=(10, 52, -24), LeftLowerArm=(0, 0, -60), LeftHand=(0, 0, 0),
        )),
        # 14 (0.23 с): тянется руками вниз к поясу за кейсом и инъектором
        (14, pose(
            thumb_press=0.0, left_hold=0.9, right_hold=0.8,
            Spine=(11, 3, 5), Chest=(7, 3, 6), Neck=(4, 3, 6), Head=(7, 4, 8),
            RightShoulder=(0, -10, 4), RightUpperArm=(10, -66, 12), RightLowerArm=(-6, 8, 48), RightHand=(-25, -4, 6),
            LeftShoulder=(0, 10, -4), LeftUpperArm=(10, 58, -16), LeftLowerArm=(6, -6, -54), LeftHand=(-35, -4, 4),
        )),
        # 28 (0.47 с): левая рука выводит кейс чуть левее корпуса, ладонь раскрывается вверх (видно и сзади)
        (28, pose(
            thumb_press=0.0, left_hold=1.0, right_hold=0.95,
            Spine=(9, 2, 4), Chest=(5, 2, 4), Neck=(5, 2, 4), Head=(8, 2, 5),
            RightShoulder=(0, -2, 8), RightUpperArm=(-6, -38, 36), RightLowerArm=(-10, 8, 84), RightLowerArmRoll=-35, RightHand=(-42, -6, 20),
            LeftShoulder=(0, 6, -12), LeftUpperArm=(-18, 40, 8), LeftLowerArm=(0, -8, -70), LeftHand=(-72, -6, 8),
        )),
        # 44 (0.73 с): кейс открыт слева на виду (чистый локтевой шарнир без залома), правая рука подводит инъектор к груди
        (44, pose(
            thumb_press=0.0, left_hold=1.0, right_hold=1.0,
            Spine=(7, -1, -2), Chest=(4, -2, -3), Neck=(3, -3, -5), Head=(5, -4, -6),
            RightShoulder=(0, 4, 8), RightUpperArm=(-10, -30, 34), RightLowerArm=(-14, 10, 104), RightLowerArmRoll=-45, RightHand=(-48, -8, 24),
            LeftShoulder=(0, 4, -12), LeftUpperArm=(-24, 38, 12), LeftLowerArm=(0, -8, -72), LeftHand=(-84, -5, 10),
        )),
        # 58 (0.97 с): плотный упор сопла инъектора в верхнюю часть правой груди / под ключицу
        (58, pose(
            thumb_press=0.18, left_hold=1.0, right_hold=1.0,
            Spine=(8, -3, -4), Chest=(5, -3, -5), Neck=(5, -5, -8), Head=(8, -6, -10),
            RightShoulder=(0, 6, 8), RightUpperArm=(-12, -28, 32), RightLowerArm=(-14, 10, 114), RightLowerArmRoll=-48, RightHand=(-55, -8, 28),
            LeftShoulder=(0, 4, -12), LeftUpperArm=(-24, 38, 14), LeftLowerArm=(0, -8, -72), LeftHand=(-88, -5, 10),
        )),
        # 76 (1.27 с): активный впрыск / распыление био-сыворотки, большой палец жмёт поршень, лёгкий вдох облегчения
        (76, pose(
            thumb_press=0.82, left_hold=1.0, right_hold=1.0,
            Spine=(6, -2, -3), Chest=(3, -2, -4), Neck=(2, -4, -6), Head=(4, -5, -8),
            RightShoulder=(0, 5, 7), RightUpperArm=(-13, -27, 33), RightLowerArm=(-15, 10, 116), RightLowerArmRoll=-48, RightHand=(-55, -8, 28),
            LeftShoulder=(0, 4, -12), LeftUpperArm=(-24, 38, 14), LeftLowerArm=(0, -8, -72), LeftHand=(-88, -5, 10),
        )),
        # 96 (1.60 с): пик подачи дозы, плотное прижатие перед финальным выбросом импульса
        (96, pose(
            thumb_press=1.0, left_hold=1.0, right_hold=1.0,
            Spine=(5, -1, -2), Chest=(2, -1, -3), Neck=(0, -3, -4), Head=(2, -4, -5),
            RightShoulder=(0, 4, 6), RightUpperArm=(-12, -28, 32), RightLowerArm=(-14, 10, 114), RightLowerArmRoll=-48, RightHand=(-55, -8, 28),
            LeftShoulder=(0, 4, -12), LeftUpperArm=(-22, 39, 12), LeftLowerArm=(0, -8, -72), LeftHand=(-84, -5, 10),
        )),
        # 106 (1.77 с): сразу после кульминации лечения (1.75 с) — выдох облегчения, отводит руку с инъектором
        (106, pose(
            thumb_press=0.50, left_hold=1.0, right_hold=1.0,
            Spine=(4, 0, 0), Chest=(2, 0, 0), Neck=(-4, -2, -2), Head=(-5, -2, -2),
            RightShoulder=(0, 0, 8), RightUpperArm=(-8, -32, 34), RightLowerArm=(-10, 8, 86), RightLowerArmRoll=-35, RightHand=(-45, -6, 20),
            LeftShoulder=(0, 6, -10), LeftUpperArm=(-14, 44, -2), LeftLowerArm=(0, -8, -68), LeftHand=(-64, -6, 8),
        )),
        # 120 (2.00 с): убирает кейс и инъектор к поясу, крышка закрывается
        (120, pose(
            thumb_press=0.0, left_hold=0.75, right_hold=0.75,
            Spine=(8, 1, 2), Chest=(5, 1, 2), Neck=(1, 1, 2), Head=(2, 1, 2),
            RightShoulder=(0, -8, 6), RightUpperArm=(10, -60, 18), RightLowerArm=(-4, 6, 52), RightHand=(-25, -4, 6),
            LeftShoulder=(0, 8, -6), LeftUpperArm=(10, 56, -14), LeftLowerArm=(6, -4, -56), LeftHand=(-30, -4, 4),
        )),
        # 132 (2.20 с): возврат в боевую стойку перед возвратом оружия из-за спины
        (132, pose(
            thumb_press=0.0, left_hold=0.4, right_hold=0.4,
            Spine=(6, 0, 0), Chest=(4, 0, 0), Neck=(-3, 0, 0), Head=(-4, 0, 0),
            RightShoulder=(0, -6, 6), RightUpperArm=(10, -54, 22), RightLowerArm=(0, 0, 56), RightHand=(0, 0, 0),
            LeftShoulder=(0, 6, -6), LeftUpperArm=(10, 52, -24), LeftLowerArm=(0, 0, -60), LeftHand=(0, 0, 0),
        )),
    ]


def ordered_bones(arm_obj):
    return sorted(arm_obj.pose.bones, key=lambda pb: len(pb.bone.parent_recursive))


def apply_pose_frame(arm_obj, pose_dict: dict, prev_quats: dict):
    for pb in arm_obj.pose.bones:
        pb.rotation_mode = 'QUATERNION'
        pb.rotation_quaternion = Quaternion((1, 0, 0, 0))
        pb.location = Vector((0, 0, 0))
        pb.scale = Vector((1, 1, 1))
    bpy.context.view_layer.update()

    hips = arm_obj.pose.bones['Hips']
    hips_head = hips.bone.head_local.copy()
    hips_frame = Matrix.Identity(3)
    hips.matrix = (Matrix.Translation(hips_head)
                   @ hips_frame.to_4x4()
                   @ Matrix.Translation(-hips_head)
                   @ hips.bone.matrix_local)
    hips.scale = Vector((1, 1, 1))
    bpy.context.view_layer.update()

    anim_frames = {'Hips': hips_frame}
    for pb in ordered_bones(arm_obj):
        name = pb.bone.name
        if name == 'Hips':
            continue
        parent_name = pb.parent.name if pb.parent else 'Hips'
        parent_frame = anim_frames.get(parent_name, anim_frames['Hips'])
        if name not in pose_dict:
            anim_frames[name] = parent_frame
            continue
        rx, ry, rz = (math.radians(a) for a in pose_dict[name])
        local_turn = Euler((rx, ry, rz), 'YXZ').to_matrix()
        roll_key = f'{name}Roll'
        if roll_key in pose_dict:
            local_turn = local_turn @ Matrix.Rotation(math.radians(pose_dict[roll_key]), 3, 'X')
        world_turn = (parent_frame @ local_turn @ parent_frame.inverted()).to_4x4()
        head = pb.matrix.translation.copy()
        pb.matrix = Matrix.Translation(head) @ world_turn @ Matrix.Translation(-head) @ pb.matrix
        pb.scale = Vector((1, 1, 1))
        anim_frames[name] = parent_frame @ local_turn
        bpy.context.view_layer.update()

    for pb in arm_obj.pose.bones:
        pb.scale = Vector((1, 1, 1))
        q = pb.rotation_quaternion.copy()
        if pb.name in prev_quats and q.dot(prev_quats[pb.name]) < 0.0:
            q = -q
            pb.rotation_quaternion = q
        prev_quats[pb.name] = q.copy()


def create_action(arm_obj, name: str, keyframes: list):
    action = bpy.data.actions.new(name=name)
    arm_obj.animation_data.action = action
    prev_quats = {}
    animated_names = {'Hips'}
    for _, p in keyframes:
        animated_names.update(p.keys())

    for frame, p in keyframes:
        bpy.context.scene.frame_set(frame)
        apply_pose_frame(arm_obj, p, prev_quats)
        hips = arm_obj.pose.bones['Hips']
        hips.keyframe_insert(data_path='location', frame=frame)
        hips.keyframe_insert(data_path='rotation_quaternion', frame=frame)
        for bone_name in animated_names:
            if bone_name == 'Hips' or bone_name not in arm_obj.pose.bones:
                continue
            arm_obj.pose.bones[bone_name].keyframe_insert(data_path='rotation_quaternion', frame=frame)

    if action.fcurves:
        for fc in action.fcurves:
            for kp in fc.keyframe_points:
                kp.interpolation = 'BEZIER'
                kp.handle_left_type = 'AUTO_CLAMPED'
                kp.handle_right_type = 'AUTO_CLAMPED'
    return action


def attach_preview_props(arm_obj):
    """Для визуального контроля в Blender вешаем MedkitCase на LeftHand и MedkitInjector на RightHand."""
    # Снимаем пропорцию модели 20261121003938_8b8745d5 (рост ~1.09 м в файле -> в Unity 1.81 м, масштаб ~1/1.662)
    prop_scale = 1.0 / 1.662

    bpy.context.scene.frame_set(0)
    bpy.context.view_layer.update()

    # Импортируем Case и Injector
    existing = set(bpy.data.objects)
    bpy.ops.import_scene.fbx(filepath=CASE_FBX)
    case_objs = [o for o in bpy.data.objects if o not in existing]
    case_root = next(o for o in case_objs if o.parent is None)
    case_hinge = next(o for o in case_objs if o.name.startswith('CaseHinge'))

    existing2 = set(bpy.data.objects)
    bpy.ops.import_scene.fbx(filepath=INJ_FBX)
    inj_objs = [o for o in bpy.data.objects if o not in existing2]
    inj_root = next(o for o in inj_objs if o.parent is None)

    # Текстура на материалы пропов для предпросмотра
    alb_path = os.path.join(TEX_DIR, 'Medkit.png')
    if os.path.exists(alb_path):
        img = bpy.data.images.load(alb_path)
        for obj in case_objs + inj_objs:
            if obj.type != 'MESH' or not obj.data.materials:
                continue
            m = obj.data.materials[0]
            m.use_nodes = True
            bsdf = m.node_tree.nodes.get('Principled BSDF')
            tex = m.node_tree.nodes.new('ShaderNodeTexImage')
            tex.image = img
            m.node_tree.links.new(tex.outputs['Color'], bsdf.inputs['Base Color'])

    # Анатомическая привязка на T-позе через матрицу кости (Y=пальцы, ладонь смотрит в -Z в мире)
    # Вычисляем локальные матрицы в истинной rest T-pose (`bone.head_local` и `bone.matrix_local`),
    # не зависящей от позы 0-го кадра!
    def hand_rest_frame(side):
        b_hand = arm_obj.data.bones[f'{side}Hand']
        b_mid = arm_obj.data.bones[f'{side}MiddleProximal']
        b_idx = arm_obj.data.bones[f'{side}IndexProximal']
        b_lit = arm_obj.data.bones[f'{side}LittleProximal']
        fingers = (b_mid.head_local - b_hand.head_local).normalized()
        thumb_raw = (b_idx.head_local - b_lit.head_local).normalized()
        thumb = (thumb_raw - fingers * thumb_raw.dot(fingers)).normalized()
        palm_raw = Vector((0, 0, -1))
        palm = (palm_raw - fingers * palm_raw.dot(fingers) - thumb * palm_raw.dot(thumb)).normalized()
        palm_mid = b_hand.head_local.lerp(b_mid.head_local, 0.56)
        return b_hand, palm_mid, thumb, fingers, palm

    lh_bone, lh_palm_mid, lh_thumb, lh_fingers, lh_palm = hand_rest_frame('Left')
    rh_bone, rh_palm_mid, rh_thumb, rh_fingers, rh_palm = hand_rest_frame('Right')

    # В Blender `parent_type='BONE'` привязывает ребёнка к TAIL кости (`bone.matrix_local @ Translation(0, length, 0)`),
    # а не к HEAD! Учитываем `Matrix.Translation((0, bone.length, 0))` для точного 1:1 совпадения с Unity.
    lh_tail_mat = arm_obj.matrix_world @ lh_bone.matrix_local @ Matrix.Translation((0.0, lh_bone.length, 0.0))
    rh_tail_mat = arm_obj.matrix_world @ rh_bone.matrix_local @ Matrix.Translation((0.0, rh_bone.length, 0.0))

    # MedkitCase в левой ладони (локальные оси при bake_space_transform=False):
    case_target_rot = Matrix((
        -lh_fingers,
        lh_palm,
        lh_thumb,
    )).transposed().to_4x4()
    case_target_pos = lh_palm_mid + lh_palm * (0.052 * prop_scale) - lh_fingers * (0.006 * prop_scale)
    case_rest_mat = Matrix.Translation(case_target_pos) @ case_target_rot @ Matrix.Diagonal((prop_scale, prop_scale, prop_scale, 1.0))

    case_root.parent = arm_obj
    case_root.parent_type = 'BONE'
    case_root.parent_bone = lh_bone.name
    case_root.matrix_parent_inverse = Matrix.Identity(4)
    case_root.matrix_basis = lh_tail_mat.inverted() @ case_rest_mat

    # MedkitInjector плотно внутри кольца согнутых пальцев правой руки:
    inj_target_rot = Matrix((
        -rh_fingers,
        rh_palm,
        -rh_thumb,
    )).transposed().to_4x4()
    inj_target_pos = rh_palm_mid + rh_palm * (0.017 * prop_scale) + rh_fingers * (0.004 * prop_scale) - rh_thumb * (0.008 * prop_scale)
    inj_rest_mat = Matrix.Translation(inj_target_pos) @ inj_target_rot @ Matrix.Diagonal((prop_scale, prop_scale, prop_scale, 1.0))

    inj_root.parent = arm_obj
    inj_root.parent_type = 'BONE'
    inj_root.parent_bone = rh_bone.name
    inj_root.matrix_parent_inverse = Matrix.Identity(4)
    inj_root.matrix_basis = rh_tail_mat.inverted() @ inj_rest_mat

    nozzle_empty = next(o for o in inj_objs if o.name.startswith('NozzleTip'))
    plunger_obj = next(o for o in inj_objs if o.name.startswith('Plunger'))
    serum_obj = next(o for o in inj_objs if o.name.startswith('SerumLiquid'))
    return case_root, case_hinge, inj_root, nozzle_empty, plunger_obj, serum_obj


def render_preview(arm_obj, action):
    os.makedirs(PREVIEW_DIR, exist_ok=True)
    case_root, case_hinge, inj_root, nozzle_empty, plunger_obj, serum_obj = attach_preview_props(arm_obj)
    arm_obj.animation_data.action = action

    scene = bpy.context.scene
    scene.render.engine = 'BLENDER_WORKBENCH'
    scene.display.shading.light = 'STUDIO'
    scene.display.shading.color_type = 'TEXTURE'
    scene.render.resolution_x = 640
    scene.render.resolution_y = 640
    scene.render.image_settings.file_format = 'PNG'

    world = bpy.data.worlds.new('MedkitAnimPreviewWorld')
    world.color = (0.18, 0.22, 0.26)
    scene.world = world

    cam_data = bpy.data.cameras.new('PreviewCam')
    cam = bpy.data.objects.new('PreviewCam', cam_data)
    scene.collection.objects.link(cam)
    scene.camera = cam
    cam_data.type = 'PERSP'
    cam_data.lens = 42

    center = Vector((0.0, -0.05, 0.80))
    for frame in (0, 28, 44, 62, 86, 105, 120):
        scene.frame_set(frame)
        # Анимируем крышку кейса в предпросмотре (открыта 28..112)
        t = frame / FPS
        if t < 0.40:
            open_frac = 0.0
        elif t < 0.65:
            open_frac = (t - 0.40) / 0.25
        elif t < 1.85:
            open_frac = 1.0
        elif t < 2.05:
            open_frac = 1.0 - (t - 1.85) / 0.20
        else:
            open_frac = 0.0
        case_hinge.rotation_euler = (math.radians(-105.0 * open_frac), 0.0, 0.0)
        dose_t = max(0.0, min(1.0, (t - 0.97) / 0.78))
        plunger_obj.location = (0.0, 0.0, -0.050 + 0.022 * dose_t)
        serum_obj.scale = (1.0, 1.0, max(0.08, 1.0 - 0.88 * dose_t))
        bpy.context.view_layer.update()

        if frame in (62, 86):
            noz_w = nozzle_empty.matrix_world.translation
            plg_w = plunger_obj.matrix_world.translation
            rh_w = arm_obj.pose.bones['RightHand'].head
            rt_w = arm_obj.pose.bones['RightThumbDistal'].tail
            ch_w = arm_obj.pose.bones['Chest'].head
            print(f'[Preview F{frame}] Nozzle={tuple(round(x,4) for x in noz_w)} Plunger={tuple(round(x,4) for x in plg_w)} RThumbTip={tuple(round(x,4) for x in rt_w)} RHand={tuple(round(x,4) for x in rh_w)} Chest={tuple(round(x,4) for x in ch_w)}')

        # Камера игры (сзади и чуть справа над правым плечом)
        cam.location = center + Vector((-0.42, 1.35, 0.35))
        cam.rotation_euler = (center - cam.location).to_track_quat('-Z', 'Y').to_euler()
        scene.render.filepath = os.path.join(PREVIEW_DIR, f'medkit_f{frame:03d}_game.png')
        bpy.ops.render.render(write_still=True)

        if frame in (44, 62, 86, 105):
            # Вид спереди для контроля рук, инъектора и крышки
            cam.location = center + Vector((0.15, -1.35, 0.15))
            cam.rotation_euler = (center - cam.location).to_track_quat('-Z', 'Y').to_euler()
            scene.render.filepath = os.path.join(PREVIEW_DIR, f'medkit_f{frame:03d}_front.png')
            bpy.ops.render.render(write_still=True)

            # Крупный план правой руки и груди
            chest_center = Vector((-0.04, -0.10, 0.85))
            cam.location = chest_center + Vector((-0.48, -0.45, 0.16))
            cam.rotation_euler = (chest_center - cam.location).to_track_quat('-Z', 'Y').to_euler()
            scene.render.filepath = os.path.join(PREVIEW_DIR, f'medkit_f{frame:03d}_closeup.png')
            bpy.ops.render.render(write_still=True)


def export_clip(arm_obj, action, end_frame: int, out_path: str):
    bpy.context.scene.frame_start = 0
    bpy.context.scene.frame_end = end_frame
    arm_obj.animation_data.action = action
    bpy.ops.object.select_all(action='DESELECT')
    arm_obj.select_set(True)
    for obj in bpy.data.objects:
        if obj.type == 'MESH' and obj.find_armature() == arm_obj:
            obj.select_set(True)
    bpy.context.view_layer.objects.active = arm_obj
    os.makedirs(os.path.dirname(out_path), exist_ok=True)
    bpy.ops.export_scene.fbx(
        filepath=out_path,
        use_selection=True,
        object_types={'ARMATURE', 'MESH'},
        use_mesh_modifiers=False,
        add_leaf_bones=False,
        use_armature_deform_only=True,
        bake_anim=True,
        bake_anim_use_all_bones=True,
        bake_anim_use_nla_strips=False,
        bake_anim_use_all_actions=False,
        bake_anim_force_startend_keying=True,
        bake_anim_step=1.0,
        bake_anim_simplify_factor=0.0,
        apply_unit_scale=True,
        apply_scale_options='FBX_SCALE_UNITS',
        bake_space_transform=False,
        axis_forward='-Z',
        axis_up='Y',
        path_mode='STRIP',
        embed_textures=False,
    )
    print(f'[MedkitAnim] exported {out_path}')


def main():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=SRC_FBX)

    arm_obj = next(o for o in bpy.data.objects if o.type == 'ARMATURE')
    for m in bpy.data.materials:
        m.use_nodes = False
    if arm_obj.animation_data is None:
        arm_obj.animation_data_create()

    scene = bpy.context.scene
    scene.render.fps = FPS
    scene.frame_start = 0
    scene.frame_end = TOTAL_FRAMES

    action = create_action(arm_obj, 'UseMedkit', build_keyframes())
    export_clip(arm_obj, action, TOTAL_FRAMES, OUT_PATH)

    if args.preview:
        render_preview(arm_obj, action)


if __name__ == '__main__':
    main()
