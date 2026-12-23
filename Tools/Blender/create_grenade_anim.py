"""
Создаёт набор Humanoid-анимаций броска гранаты (60 fps) на скелете модели игрока
Assets/Models/20261121003938_8b8745d5.fbx и экспортирует в Assets/Characters/Survivor/Animations/:
  - GrenadePrepare.fbx       (0.30 с, 18 кадров): достаёт гранату, выдёргивает чеку левой рукой, замах в боевую готовность;
  - GrenadeHold.fbx          (0.80 с, 48 кадров): зацикленное удержание в замахе при прицеливании броска;
  - GrenadeThrowOverhand.fbx (0.57 с, 34 кадра): резкий силовой бросок из-за плеча (выпуск на кадре 7 / 0.117 с), инерция и возврат;
  - GrenadeThrowLob.fbx      (0.60 с, 36 кадров): высокий бросок навесом по дуге (выпуск на кадре 9 / 0.150 с), подъём корпуса и возврат.

Руки решаются аналитическим Two-Bone IK в пространстве персонажа (без искажений Эйлера и перекрута плеч).

Запуск из корня проекта:
    "E:\Software\Blender\blender.exe" --background --factory-startup --python Tools/Blender/create_grenade_anim.py [-- --preview]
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
PROP_FBX = os.path.join(ROOT_DIR, 'Assets', 'Weapons', 'GrenadeProp.fbx')
PALETTE_PNG = os.path.join(ROOT_DIR, 'Assets', 'Weapons', 'GrenadePalette.png')
OUT_DIR = os.path.join(ROOT_DIR, 'Assets', 'Characters', 'Survivor', 'Animations')
PREVIEW_DIR = os.path.join(ROOT_DIR, 'Temp', 'GrenadeAnimPreview')

FPS = 60


def finger_poses(right_grip: float = 0.0, left_pinch: float = 0.0, left_relax: float = 0.35):
    poses = {}
    rg = right_grip
    for finger, p_deg, i_deg, d_deg in (
        ('Index', 68, 82, 54),
        ('Middle', 74, 88, 58),
        ('Ring', 76, 90, 60),
        ('Little', 78, 92, 62),
    ):
        base = 12.0 * (1.0 - rg)
        poses[f'Right{finger}Proximal'] = (0, -(base + p_deg * rg), 0)
        poses[f'Right{finger}Intermediate'] = (0, -(base * 1.1 + i_deg * rg), 0)
        poses[f'Right{finger}Distal'] = (0, -(base * 0.8 + d_deg * rg), 0)
    poses['RightThumbProximal'] = (10 + 12 * rg, 6 + 16 * rg, -(10 + 14 * rg))
    poses['RightThumbIntermediate'] = (6 + 8 * rg, 10 + 18 * rg, -4)
    poses['RightThumbDistal'] = (0, 10 + 16 * rg, 0)

    lp = left_pinch
    lr = left_relax * (1.0 - lp)
    poses['LeftIndexProximal'] = (0, 56 * lp + 18 * lr, 0)
    poses['LeftIndexIntermediate'] = (0, 68 * lp + 22 * lr, 0)
    poses['LeftIndexDistal'] = (0, 48 * lp + 14 * lr, 0)
    for finger, mult in (('Middle', 1.0), ('Ring', 1.12), ('Little', 1.24)):
        curl = (42 * lp + 22 * lr) * mult
        poses[f'Left{finger}Proximal'] = (0, curl * 0.85, 0)
        poses[f'Left{finger}Intermediate'] = (0, curl * 0.95, 0)
        poses[f'Left{finger}Distal'] = (0, curl * 0.65, 0)
    poses['LeftThumbProximal'] = (-(14 * lp + 8 * lr), 18 * lp + 8 * lr, -(16 * lp + 10 * lr))
    poses['LeftThumbIntermediate'] = (-6 * lp, 22 * lp + 8 * lr, -6)
    poses['LeftThumbDistal'] = (0, 20 * lp + 6 * lr, 0)
    return poses


NEUTRAL_LEGS = dict(
    RightUpperLeg=(-6, -2, -2), RightLowerLeg=(12, 0, 0), RightFoot=(-6, 0, 0), RightToes=(2, 0, 0),
    LeftUpperLeg=(-5, 2, 2), LeftLowerLeg=(10, 0, 0), LeftFoot=(-5, 0, 0), LeftToes=(2, 0, 0),
)


def make_pose(
    right_grip=0.0,
    left_pinch=0.0,
    left_relax=0.35,
    right_ik=None,
    left_ik=None,
    **kw,
):
    """
    right_ik / left_ik: (hand_target_xyz, elbow_pole_dir_xyz, hand_palm_normal_xyz, hand_fingers_dir_xyz)
    в координатах персонажа Blender (лицо -Y, лево +X, право -X, верх +Z, центр таза ~ z=0.55, плечи ~ z=0.875).
    """
    merged = dict(NEUTRAL_LEGS)
    merged.update(finger_poses(right_grip=right_grip, left_pinch=left_pinch, left_relax=left_relax))
    if right_ik is not None:
        merged['_RightIK'] = right_ik
    if left_ik is not None:
        merged['_LeftIK'] = left_ik
    merged.update(kw)
    return merged


# Нейтральная стойка с оружием/боевая готовность (начало и конец)
NEUTRAL_RIGHT_IK = ((-0.14, -0.22, 0.72), (-0.45, 0.45, -0.60), (-0.5, -0.2, -0.8), (0.3, -0.9, -0.2))
NEUTRAL_LEFT_IK = ((0.06, -0.26, 0.74), (0.45, 0.45, -0.60), (0.4, -0.2, -0.8), (-0.3, -0.9, 0.1))

# Единая поза взведённого замаха:
# Правая кисть отведена вправо и чуть назад от виска/уха (открытый выразительный силуэт с гранатой), локоть широко вбок,
# корпус развёрнут направо (-rz), левая рука выведена вперёд-влево в сторону цели как ориентир прицела.
COCKED_RIGHT_IK = ((-0.31, 0.14, 0.96), (-0.75, 0.48, -0.32), (-0.42, -0.84, -0.30), (-0.22, -0.32, 0.92))
COCKED_LEFT_IK = ((0.06, -0.36, 0.85), (0.62, 0.22, -0.72), (-0.30, -0.15, -0.94), (-0.06, -0.97, 0.22))

COCKED_TORSO = dict(
    Spine=(5, -2, -14), Chest=(3, -3, -18), Neck=(-1, 2, 12), Head=(-3, 3, 20),
    RightShoulder=(0, 4, -12), LeftShoulder=(0, 4, -8),
)

COCKED_POSE = make_pose(
    right_grip=1.0, left_pinch=0.0, left_relax=0.50,
    right_ik=COCKED_RIGHT_IK, left_ik=COCKED_LEFT_IK,
    **COCKED_TORSO,
)

NEUTRAL_POSE = make_pose(
    right_grip=0.25, left_pinch=0.0, left_relax=0.40,
    right_ik=NEUTRAL_RIGHT_IK, left_ik=NEUTRAL_LEFT_IK,
    Spine=(6, 0, 0), Chest=(4, 0, 0), Neck=(-3, 0, 0), Head=(-4, 0, 0),
    RightShoulder=(0, -6, 6), LeftShoulder=(0, 6, -6),
)


def build_prepare_keyframes():
    """0..18 (0.30 с): выход из стойки -> захват гранаты и кольца -> рывок чеки -> замах."""
    return [
        (0, NEUTRAL_POSE),
        # 4 (0.07 с): правая рука подхватывает гранату к груди, левая тянется к кольцу
        (4, make_pose(
            right_grip=0.75, left_pinch=0.45, left_relax=0.30,
            right_ik=((-0.07, -0.23, 0.78), (-0.60, 0.35, -0.60), (-0.4, 0.2, -0.8), (0.6, -0.6, 0.5)),
            left_ik=((0.06, -0.25, 0.79), (0.55, 0.35, -0.65), (0.4, 0.2, -0.8), (-0.7, -0.5, 0.4)),
            Spine=(7, 1, 2), Chest=(5, 1, 3), Neck=(-2, 0, -2), Head=(-2, 0, -3),
            RightShoulder=(0, -2, 6), LeftShoulder=(0, 4, -8),
        )),
        # 8 (0.13 с): две руки перед грудью — правая держит корпус гранаты, левая зажимает кольцо чуть левее запала
        (8, make_pose(
            right_grip=1.0, left_pinch=1.0, left_relax=0.0,
            right_ik=((-0.03, -0.24, 0.82), (-0.65, 0.30, -0.60), (-0.15, 0.75, -0.65), (0.85, 0.10, 0.50)),
            left_ik=((0.06, -0.25, 0.83), (0.65, 0.30, -0.60), (0.20, 0.75, -0.62), (-0.85, -0.20, 0.45)),
            Spine=(8, 2, 4), Chest=(5, 2, 5), Neck=(0, -1, -4), Head=(2, -1, -5),
            RightShoulder=(0, 0, 10), LeftShoulder=(0, 2, -12),
        )),
        # 12 (0.20 с): резкий рывок кольца влево, правая рука уходит в замах назад-вверх
        (12, make_pose(
            right_grip=1.0, left_pinch=0.80, left_relax=0.20,
            right_ik=((-0.18, -0.02, 0.94), (-0.75, 0.40, -0.25), (-0.25, -0.45, -0.85), (0.35, -0.45, 0.82)),
            left_ik=((0.22, -0.20, 0.78), (0.65, 0.35, -0.50), (0.25, 0.30, -0.90), (-0.50, -0.80, 0.25)),
            Spine=(7, -1, -6), Chest=(4, -2, -8), Neck=(-1, 1, 6), Head=(-2, 2, 10),
            RightShoulder=(0, 4, -4), LeftShoulder=(0, 4, -10),
        )),
        # 18 (0.30 с): чёткий атлетический замах
        (18, COCKED_POSE),
    ]


def build_hold_keyframes():
    """0..48 (0.80 с): живое цикличное удержание прицела с зажатой G."""
    breathe_in = make_pose(
        right_grip=1.0, left_pinch=0.0, left_relax=0.50,
        right_ik=((-0.315, 0.15, 0.975), (-0.75, 0.48, -0.30), (-0.42, -0.84, -0.30), (-0.22, -0.30, 0.93)),
        left_ik=((0.06, -0.37, 0.86), (0.62, 0.22, -0.72), (-0.30, -0.15, -0.94), (-0.06, -0.97, 0.24)),
        Spine=(4.3, -2.3, -15.0), Chest=(2.2, -3.4, -19.2), Neck=(-0.8, 2.2, 12.8), Head=(-2.6, 3.2, 21.0),
        RightShoulder=(0, 5.2, -13.0), LeftShoulder=(0, 4.5, -8.5),
    )
    return [
        (0, COCKED_POSE),
        (24, breathe_in),
        (48, COCKED_POSE),
    ]


def build_overhand_keyframes():
    """0..34 (0.57 с): силовой бросок из-за плеча. Выпуск гранаты на кадре 7 (0.117 с)."""
    return [
        (0, COCKED_POSE),
        # 3 (0.05 с): короткое натяжение перед рывком
        (3, make_pose(
            right_grip=1.0, left_pinch=0.0, left_relax=0.50,
            right_ik=((-0.31, 0.20, 0.98), (-0.75, 0.50, -0.26), (-0.40, -0.86, -0.28), (-0.18, -0.28, 0.94)),
            left_ik=((0.07, -0.35, 0.84), (0.62, 0.22, -0.72), (-0.30, -0.15, -0.94), (-0.06, -0.97, 0.20)),
            Spine=(4, -3, -17), Chest=(2, -4, -22), Neck=(-1, 2, 14), Head=(-2, 4, 24),
            RightShoulder=(0, 6, -15), LeftShoulder=(0, 4, -8),
        )),
        # 7 (0.117 с): ТОЧКА ВЫПУСКА — высокая прямая дуга руки над правым плечом вперёд, левая рука прижата к рёбрам
        (7, make_pose(
            right_grip=0.18, left_pinch=0.0, left_relax=0.45,
            right_ik=((-0.14, -0.34, 1.02), (-0.65, 0.25, -0.45), (-0.20, -0.88, -0.42), (0.12, -0.45, 0.88)),
            left_ik=((0.14, -0.14, 0.72), (0.65, 0.55, -0.35), (-0.75, -0.10, -0.65), (-0.20, -0.88, -0.40)),
            Spine=(12, 3, 6), Chest=(8, 4, 10), Neck=(-5, -2, -6), Head=(-8, -4, -12),
            RightShoulder=(0, 4, 14), LeftShoulder=(0, 6, -4),
        )),
        # 14 (0.233 с): энергичный пронос руки вниз-влево по инерции
        (14, make_pose(
            right_grip=0.0, left_pinch=0.0, left_relax=0.40,
            right_ik=((0.10, -0.27, 0.63), (-0.60, 0.30, -0.65), (0.65, 0.45, -0.60), (0.35, -0.65, -0.68)),
            left_ik=((0.19, -0.05, 0.68), (0.55, 0.65, -0.30), (-0.75, -0.10, -0.65), (-0.15, -0.75, -0.65)),
            Spine=(14, 4, 12), Chest=(10, 4, 14), Neck=(-6, -3, -10), Head=(-9, -4, -20),
            RightShoulder=(0, -4, 16), LeftShoulder=(0, 6, -2),
        )),
        # 24 (0.40 с): замедление и возврат руки
        (24, make_pose(
            right_grip=0.15, left_pinch=0.0, left_relax=0.40,
            right_ik=((-0.10, -0.24, 0.69), (-0.50, 0.40, -0.65), (-0.20, -0.20, -0.95), (0.30, -0.90, -0.20)),
            left_ik=((0.10, -0.20, 0.72), (0.50, 0.45, -0.60), (-0.40, -0.20, -0.88), (-0.30, -0.90, 0.05)),
            Spine=(9, 1, 4), Chest=(6, 1, 5), Neck=(-4, -1, -3), Head=(-5, -1, -6),
            RightShoulder=(0, -5, 8), LeftShoulder=(0, 5, -5),
        )),
        (34, NEUTRAL_POSE),
    ]


def build_lob_keyframes():
    """0..36 (0.60 с): высокий бросок навесом по дуге. Выпуск гранаты на кадре 9 (0.150 с)."""
    return [
        (0, COCKED_POSE),
        # 4 (0.067 с): опускание правой руки вниз-назад мимо правого бедра для маха снизу
        (4, make_pose(
            right_grip=1.0, left_pinch=0.0, left_relax=0.45,
            right_ik=((-0.24, 0.14, 0.60), (-0.65, 0.55, -0.25), (-0.65, 0.30, -0.70), (0.10, -0.75, -0.65)),
            left_ik=((0.06, -0.28, 0.80), (0.55, 0.35, -0.65), (-0.35, -0.15, -0.92), (-0.15, -0.92, 0.25)),
            Spine=(10, -3, -12), Chest=(4, -4, -14), Neck=(-4, 2, 10), Head=(-6, 3, 18),
            RightShoulder=(0, -8, -6), LeftShoulder=(0, 4, -8),
        )),
        # 9 (0.150 с): ТОЧКА ВЫПУСКА — правая рука вылетает вперёд-вверх под ~45° перед правым плечом
        (9, make_pose(
            right_grip=0.18, left_pinch=0.0, left_relax=0.45,
            right_ik=((-0.14, -0.35, 0.90), (-0.45, 0.30, -0.75), (-0.15, -0.40, 0.90), (0.05, -0.82, 0.57)),
            left_ik=((0.16, -0.18, 0.72), (0.60, 0.50, -0.40), (-0.65, -0.20, -0.73), (-0.12, -0.88, -0.45)),
            Spine=(0, 2, 4), Chest=(-5, 3, 6), Neck=(-2, -2, -4), Head=(-3, -3, -8),
            RightShoulder=(0, 0, 10), LeftShoulder=(0, 6, -4),
        )),
        # 16 (0.267 с): высокий провожающий финиш в направлении дуги броска
        (16, make_pose(
            right_grip=0.0, left_pinch=0.0, left_relax=0.40,
            right_ik=((-0.13, -0.34, 1.03), (-0.45, 0.20, -0.75), (-0.15, -0.40, -0.90), (0.05, -0.65, 0.76)),
            left_ik=((0.17, -0.14, 0.70), (0.55, 0.55, -0.40), (-0.65, -0.15, -0.74), (-0.10, -0.84, -0.53)),
            Spine=(-2, 3, 6), Chest=(-4, 4, 8), Neck=(0, -2, -6), Head=(2, -3, -10),
            RightShoulder=(0, 4, 12), LeftShoulder=(0, 6, -4),
        )),
        # 26 (0.433 с): опускание руки к боевой стойке
        (26, make_pose(
            right_grip=0.15, left_pinch=0.0, left_relax=0.40,
            right_ik=((-0.14, -0.23, 0.77), (-0.48, 0.42, -0.62), (-0.40, -0.20, -0.88), (0.25, -0.92, -0.15)),
            left_ik=((0.08, -0.22, 0.73), (0.48, 0.45, -0.60), (0.45, -0.20, -0.86), (-0.28, -0.92, 0.05)),
            Spine=(5, 1, 2), Chest=(3, 1, 3), Neck=(-2, -1, -2), Head=(-3, -1, -4),
            RightShoulder=(0, -5, 7), LeftShoulder=(0, 5, -5),
        )),
        (36, NEUTRAL_POSE),
    ]


def ordered_bones(arm_obj):
    return sorted(arm_obj.pose.bones, key=lambda pb: len(pb.bone.parent_recursive))


def world_matrix_from_axes(origin, x_dir, y_dir, z_dir):
    return Matrix((
        (x_dir.x, y_dir.x, z_dir.x, origin.x),
        (x_dir.y, y_dir.y, z_dir.y, origin.y),
        (x_dir.z, y_dir.z, z_dir.z, origin.z),
        (0.0, 0.0, 0.0, 1.0),
    ))


def solve_arm_ik(arm_obj, side: str, target_pos: Vector, pole_dir: Vector, palm_norm: Vector, finger_dir: Vector):
    """
    Аналитический Two-Bone IK для руки без перекрута локтевого сустава (parallel transport от плеча к предплечью).
    """
    pb_upper = arm_obj.pose.bones[f'{side}UpperArm']
    pb_lower = arm_obj.pose.bones[f'{side}LowerArm']
    pb_hand = arm_obj.pose.bones[f'{side}Hand']

    a = pb_upper.matrix.translation.copy()
    l1 = pb_upper.bone.length
    l2 = pb_lower.bone.length

    to_target = target_pos - a
    dist = max(0.02, min(to_target.length, (l1 + l2) * 0.996))
    u = to_target.normalized()

    # Плоскость сгиба локтя через направление полюса (pole_dir)
    pole_perp = pole_dir - u * pole_dir.dot(u)
    if pole_perp.length_squared < 1e-6:
        pole_perp = Vector((-1 if side == 'Right' else 1, 1, -1))
        pole_perp = pole_perp - u * pole_perp.dot(u)
    pole_perp.normalize()

    cos_a = max(-1.0, min(1.0, (l1 * l1 + dist * dist - l2 * l2) / (2.0 * l1 * dist)))
    sin_a = math.sqrt(max(0.0, 1.0 - cos_a * cos_a))
    elbow_pos = a + u * (l1 * cos_a) + pole_perp * (l1 * sin_a)

    upper_y = (elbow_pos - a).normalized()
    # Вектор разгиба в плоскости сгиба (от линии плечо-кисть наружу к локтю = pole_perp):
    # для правого локтя +Z в T-позе перпендикулярен сгибу вперёд; для плавного поворота плеча
    # берём кратчайший поворот из T-позы и мягко ориентируем сгиб предплечья на u x pole_perp.
    rest_upper_mat = pb_upper.bone.matrix_local.to_3x3()
    rest_upper_y = (pb_upper.bone.tail_local - pb_upper.bone.head_local).normalized()
    upper_swing = rest_upper_y.rotation_difference(upper_y).to_matrix()
    upper_rot = upper_swing @ rest_upper_mat

    # Целевое направление -Z локтевого шарнира = внутрь сгиба (в сторону pole_perp — сгиб всегда идёт к -pole_perp!):
    # В T-позе предплечье сгибается к груди (-Y), то есть ось +X правой (назад +Y) или -X левой (вперёд -Y)
    # отвечает за сгиб к груди, а ось +Z — за подъём вверх. Поэтому выравниваем сторону сгиба (+X / -X) к -pole_perp!
    bend_inward = (u.cross(pole_perp)).normalized()
    desired_hinge_x = -pole_perp if side == 'Left' else pole_perp
    # Для обеих рук проверяем направление к плоскости сгиба: у Right локальный -X (передняя сторона локтя!)
    # должен смотреть в сторону сгиба (противоположно pole_perp), а у Left локальный +X — в сторону сгиба.
    # Проверим в T-позе: RightUpperArm x=(0,+1,0) BACK, LeftUpperArm x=(0,-1,0) FRONT.
    # Значит у Right в сторону сгиба (-Y) смотрит -X, а у Left — +X!
    target_elbow_axis = pole_perp if side == 'Right' else -pole_perp
    proj_target = target_elbow_axis - upper_y * target_elbow_axis.dot(upper_y)
    if proj_target.length_squared > 1e-6:
        proj_target.normalize()
        cur_x = upper_rot @ Vector((1, 0, 0))
        cur_x = (cur_x - upper_y * cur_x.dot(upper_y)).normalized()
        roll_q = cur_x.rotation_difference(proj_target).to_matrix()
        upper_rot = roll_q @ upper_rot

    pb_upper.matrix = world_matrix_from_axes(a, upper_rot.col[0], upper_y, upper_rot.col[2])
    pb_upper.scale = Vector((1, 1, 1))
    bpy.context.view_layer.update()

    # Предплечье наследует осевой разворот плеча (parallel transport без скручивания в локте!)
    elbow_now = pb_lower.matrix.translation.copy()
    lower_y = (target_pos - elbow_now).normalized()
    lower_swing = upper_y.rotation_difference(lower_y).to_matrix()
    lower_rot = lower_swing @ upper_rot
    pb_lower.matrix = world_matrix_from_axes(elbow_now, lower_rot.col[0], lower_y, lower_rot.col[2])
    pb_lower.scale = Vector((1, 1, 1))
    bpy.context.view_layer.update()

    # Поворот кисти: +Y вдоль пальцев (finger_dir), -Z в сторону ладони (palm_norm)
    hand_pos = pb_hand.matrix.translation.copy()
    f_dir = finger_dir.normalized()
    p_ortho = palm_norm - f_dir * palm_norm.dot(f_dir)
    if p_ortho.length_squared < 1e-6:
        p_ortho = lower_rot.col[2] * -1.0
        p_ortho = p_ortho - f_dir * p_ortho.dot(f_dir)
    p_ortho.normalize()
    z_hand = -p_ortho
    x_hand = f_dir.cross(z_hand).normalized()
    z_hand = x_hand.cross(f_dir).normalized()
    pb_hand.matrix = world_matrix_from_axes(hand_pos, x_hand, f_dir, z_hand)
    pb_hand.scale = Vector((1, 1, 1))
    bpy.context.view_layer.update()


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

    # 1. Сначала ставим корпус, голову, плечи (Shoulders) и ноги
    anim_frames = {'Hips': hips_frame}
    skip_ik = set()
    if '_RightIK' in pose_dict:
        skip_ik.update(('RightUpperArm', 'RightLowerArm', 'RightHand'))
    if '_LeftIK' in pose_dict:
        skip_ik.update(('LeftUpperArm', 'LeftLowerArm', 'LeftHand'))

    for pb in ordered_bones(arm_obj):
        name = pb.bone.name
        if name == 'Hips' or name in skip_ik:
            continue
        if any(name.startswith(s) for s in ('LeftThumb', 'LeftIndex', 'LeftMiddle', 'LeftRing', 'LeftLittle',
                                            'RightThumb', 'RightIndex', 'RightMiddle', 'RightRing', 'RightLittle')):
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

    # 2. Решаем IK обеих рук (после того как Chest и Shoulder встали на место!)
    for side, key in (('Right', '_RightIK'), ('Left', '_LeftIK')):
        if key in pose_dict:
            t_pos, pole, palm, fdir = pose_dict[key]
            solve_arm_ik(arm_obj, side, Vector(t_pos), Vector(pole), Vector(palm), Vector(fdir))

    # 3. Теперь ставим пальцы в уже выставленных локальных кадрах кистей!
    hand_frames = {
        'RightHand': arm_obj.pose.bones['RightHand'].matrix.to_3x3(),
        'LeftHand': arm_obj.pose.bones['LeftHand'].matrix.to_3x3(),
    }
    # В локальном кадре кисти от rest T-pose: отсчитываем поворот пальцев через локальный базис Hand
    for pb in ordered_bones(arm_obj):
        name = pb.bone.name
        if not any(name.startswith(p) for p in ('LeftThumb', 'LeftIndex', 'LeftMiddle', 'LeftRing', 'LeftLittle',
                                                'RightThumb', 'RightIndex', 'RightMiddle', 'RightRing', 'RightLittle')):
            continue
        if name not in pose_dict:
            continue
        parent_name = pb.parent.name
        parent_frame = hand_frames.get(parent_name)
        if parent_frame is None:
            continue
        rx, ry, rz = (math.radians(a) for a in pose_dict[name])
        # Пальцы в T-позе выровнены с телом: переводим их локальный сгиб из базиса родительской кисти
        side_hand = 'RightHand' if name.startswith('Right') else 'LeftHand'
        hand_pb = arm_obj.pose.bones[side_hand]
        hand_delta = hand_pb.matrix.to_3x3() @ hand_pb.bone.matrix_local.to_3x3().inverted()
        local_turn = Euler((rx, ry, rz), 'YXZ').to_matrix()
        if parent_name == side_hand:
            parent_frame = hand_delta
        world_turn = (parent_frame @ local_turn @ parent_frame.inverted()).to_4x4()
        head = pb.matrix.translation.copy()
        pb.matrix = Matrix.Translation(head) @ world_turn @ Matrix.Translation(-head) @ pb.matrix
        pb.scale = Vector((1, 1, 1))
        hand_frames[name] = parent_frame @ local_turn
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
        animated_names.update(k for k in p.keys() if not k.startswith('_'))
    animated_names.update(('RightUpperArm', 'RightLowerArm', 'RightHand',
                           'LeftUpperArm', 'LeftLowerArm', 'LeftHand'))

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
    print(f'[GrenadeAnim] exported {out_path} ({end_frame} frames @ {FPS}fps = {end_frame / FPS:.3f}s)')


def attach_preview_grenade(arm_obj):
    prop_scale = 1.0 / 1.662
    bpy.context.scene.frame_set(0)
    bpy.context.view_layer.update()

    existing = set(bpy.data.objects)
    bpy.ops.import_scene.fbx(filepath=PROP_FBX)
    prop_objs = [o for o in bpy.data.objects if o not in existing]
    body_obj = next(o for o in prop_objs if o.name.startswith('GrenadeBody'))
    pin_obj = next(o for o in prop_objs if o.name.startswith('GrenadePinRing'))

    if os.path.exists(PALETTE_PNG):
        img = bpy.data.images.load(PALETTE_PNG)
        for obj in (body_obj, pin_obj):
            m = obj.data.materials[0] if obj.data.materials else bpy.data.materials.new('GrenadePreview')
            if not obj.data.materials:
                obj.data.materials.append(m)
            m.use_nodes = True
            bsdf = m.node_tree.nodes.get('Principled BSDF')
            tex = m.node_tree.nodes.new('ShaderNodeTexImage')
            tex.image = img
            tex.interpolation = 'Closest'
            m.node_tree.links.new(tex.outputs['Color'], bsdf.inputs['Base Color'])

    b_hand = arm_obj.data.bones['RightHand']
    b_mid = arm_obj.data.bones['RightMiddleProximal']
    b_idx = arm_obj.data.bones['RightIndexProximal']
    b_lit = arm_obj.data.bones['RightLittleProximal']
    fingers = (b_mid.head_local - b_hand.head_local).normalized()
    thumb_raw = (b_idx.head_local - b_lit.head_local).normalized()
    thumb = (thumb_raw - fingers * thumb_raw.dot(fingers)).normalized()
    palm_raw = Vector((0, 0, -1))
    palm = (palm_raw - fingers * palm_raw.dot(fingers) - thumb * palm_raw.dot(thumb)).normalized()
    palm_mid = b_hand.head_local.lerp(b_mid.head_local, 0.56)

    rh_tail_mat = arm_obj.matrix_world @ b_hand.matrix_local @ Matrix.Translation((0.0, b_hand.length, 0.0))
    target_rot = Matrix((
        -palm,      # +X скоба к ладони
        -fingers,   # +Y бок к пальцам
        thumb,      # +Z запал вверх к большому пальцу
    )).transposed().to_4x4()
    target_pos = palm_mid + palm * (0.028 * prop_scale) + fingers * (0.004 * prop_scale)
    rest_mat = Matrix.Translation(target_pos) @ target_rot @ Matrix.Diagonal((prop_scale, prop_scale, prop_scale, 1.0))

    body_obj.parent = arm_obj
    body_obj.parent_type = 'BONE'
    body_obj.parent_bone = b_hand.name
    body_obj.matrix_parent_inverse = Matrix.Identity(4)
    body_obj.matrix_basis = rh_tail_mat.inverted() @ rest_mat
    return body_obj, pin_obj


def render_previews(arm_obj, actions):
    os.makedirs(PREVIEW_DIR, exist_ok=True)
    body_obj, pin_obj = attach_preview_grenade(arm_obj)

    scene = bpy.context.scene
    scene.render.engine = 'BLENDER_WORKBENCH'
    scene.display.shading.light = 'STUDIO'
    scene.display.shading.color_type = 'TEXTURE'
    scene.render.resolution_x = 640
    scene.render.resolution_y = 640
    scene.render.image_settings.file_format = 'PNG'

    world = bpy.data.worlds.new('GrenadeAnimPreviewWorld')
    world.color = (0.18, 0.22, 0.26)
    scene.world = world

    cam_data = bpy.data.cameras.new('PreviewCam')
    cam = bpy.data.objects.new('PreviewCam', cam_data)
    scene.collection.objects.link(cam)
    scene.camera = cam
    cam_data.type = 'PERSP'
    cam_data.lens = 42

    center = Vector((0.0, -0.05, 0.80))
    samples = [
        ('GrenadePrepare', [(8, True, True), (12, True, False), (18, True, False)]),
        ('GrenadeThrowOverhand', [(3, True, False), (7, True, False), (14, False, False)]),
        ('GrenadeThrowLob', [(4, True, False), (9, True, False), (16, False, False)]),
    ]
    for act_name, frames in samples:
        arm_obj.animation_data.action = actions[act_name]
        for frame, show_body, show_pin in frames:
            scene.frame_set(frame)
            body_obj.hide_render = not show_body
            pin_obj.hide_render = not (show_body and show_pin)
            bpy.context.view_layer.update()

            cam.location = center + Vector((-0.52, 1.35, 0.32))
            cam.rotation_euler = (center - cam.location).to_track_quat('-Z', 'Y').to_euler()
            scene.render.filepath = os.path.join(PREVIEW_DIR, f'{act_name}_f{frame:02d}_game.png')
            bpy.ops.render.render(write_still=True)

            cam.location = center + Vector((-0.42, -1.30, 0.20))
            cam.rotation_euler = (center - cam.location).to_track_quat('-Z', 'Y').to_euler()
            scene.render.filepath = os.path.join(PREVIEW_DIR, f'{act_name}_f{frame:02d}_front.png')
            bpy.ops.render.render(write_still=True)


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

    specs = [
        ('GrenadePrepare', 18, build_prepare_keyframes()),
        ('GrenadeHold', 48, build_hold_keyframes()),
        ('GrenadeThrowOverhand', 34, build_overhand_keyframes()),
        ('GrenadeThrowLob', 36, build_lob_keyframes()),
    ]
    actions = {}
    for name, end_frame, kfs in specs:
        act = create_action(arm_obj, name, kfs)
        actions[name] = act
        export_clip(arm_obj, act, end_frame, os.path.join(OUT_DIR, f'{name}.fbx'))

    if args.preview:
        render_previews(arm_obj, actions)


if __name__ == '__main__':
    main()
