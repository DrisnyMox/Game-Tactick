"""
Создаёт реалистичные Humanoid-анимации бокового сальто (влево и вправо, в стиле Jedi Academy)
на скелете модели игрока Assets/Models/20261121003938_8b8745d5.fbx и экспортирует их
в Assets/Characters/Survivor/Animations/.

Запуск (из корня проекта):
    "E:\\Software\\Blender\\blender.exe" --background --factory-startup --python Tools/Blender/create_side_flip.py [-- --preview]

Флаг --preview сохраняет раскадровку (вид сзади под игровой камерой, спереди и сбоку) в Temp/SideFlipPreview/.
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
parser.add_argument('--preview-front', action='store_true')
args = parser.parse_args(argv)

ROOT_DIR = os.path.abspath(os.path.join(os.path.dirname(__file__), '..', '..'))
SRC_FBX = os.path.join(ROOT_DIR, 'Assets', 'Models', '20261121003938_8b8745d5.fbx')
OUT_DIR = os.path.join(ROOT_DIR, 'Assets', 'Characters', 'Survivor', 'Animations')
PREVIEW_DIR = os.path.join(ROOT_DIR, 'Temp', 'SideFlipPreview')

FPS = 60
TOTAL_FRAMES = 44  # 0.733 с при 60 fps: 6 кадров наземного приседа и толчка + 38 кадров полёта/посадки
TOTAL_AERIAL_FRAMES = 48  # 0.800 с при 60 fps: 6 кадров толчка + прямое боковое сальто «солнышко»
TOTAL_BACK_FRAMES = 48  # 0.800 с при 60 fps: 6 кадров толчка + прямое заднее сальто без группировки
TOTAL_FRONT_FRAMES = 48  # 0.800 с при 60 fps: 6 кадров толчка + передние сальто (Layout / Scissor / Twist 360)

# Постоянный базовый хват пальцев (кулак / хват цевья и рукояти), чтобы кисти не выглядели «дощечками».
def finger_grip_poses():
    poses = {}
    for side_name, s in (('Left', 1), ('Right', -1)):
        # Пальцы вытянуты вдоль ±X, сгибаются внутрь ладони (-Z у кисти -> поворот вокруг Y: Left +Y, Right -Y).
        curl = s
        for finger, p_deg, i_deg, d_deg in (
            ('Index', 52, 68, 45),
            ('Middle', 58, 74, 48),
            ('Ring', 62, 78, 50),
            ('Little', 66, 80, 52),
        ):
            poses[f'{side_name}{finger}Proximal'] = (0, p_deg * curl, 0)
            poses[f'{side_name}{finger}Intermediate'] = (0, i_deg * curl, 0)
            poses[f'{side_name}{finger}Distal'] = (0, d_deg * curl, 0)
        poses[f'{side_name}ThumbProximal'] = (-26, 22 * curl, -28 * curl)
        poses[f'{side_name}ThumbIntermediate'] = (0, 34 * curl, -14 * curl)
        poses[f'{side_name}ThumbDistal'] = (0, 30 * curl, 0)
    return poses


# Ориентация в Blender: лицом в -Y, вверх +Z, левая сторона +X, правая -X.
# В анатомической системе кости (накопленной от родителя):
#   X+ = сгиб вперёд (-Y) у туловища / назад у колена / вытяжение носка вниз; X- = подъём бедра вперёд,
#   Y+ = наклон в левый бок (+X),
#   Z+ = скручивание / разворот вправо (-X).
# Для таза: (frame, roll_deg, hips_pitch, hips_yaw, hips_dz, hips_dx, hips_dy, pose_dict).
def build_keyframes(side: int):
    s = side  # +1 = влево (+X), -1 = вправо (-X)
    lead = 'Left' if s > 0 else 'Right'
    trail = 'Right' if s > 0 else 'Left'
    fingers = finger_grip_poses()

    def pose(**kw):
        merged = dict(fingers)
        merged.update(kw)
        return merged

    keys = [
        # 0: естественная входная стойка для плавного бленда из бега/стойки без мгновенного завала
        (0, 0.0, 4.0, 0.0, -0.035, 0.0, 0.0, pose(
            Spine=(10, 0, 0), Chest=(6, 0, 0),
            Neck=(-5, 0, 0), Head=(-6, 0, 0),
            **{
                f'{lead}UpperLeg': (-20, -4 * s, 2 * s), f'{lead}LowerLeg': (36, 0, 0),
                f'{lead}Foot': (-14, 0, 0), f'{lead}Toes': (6, 0, 0),
                f'{trail}UpperLeg': (-18, 4 * s, -2 * s), f'{trail}LowerLeg': (34, 0, 0),
                f'{trail}Foot': (-14, 0, 0), f'{trail}Toes': (6, 0, 0),
            },
            RightShoulder=(0, -6, 10), RightUpperArm=(12, -46, 36), RightLowerArm=(0, 0, 74), RightHand=(0, 0, 0),
            LeftShoulder=(0, 6, -10), LeftUpperArm=(12, 44, -40), LeftLowerArm=(0, 0, -78), LeftHand=(0, 0, 0),
        )),
        # 3: глубокий наземный присед-зарядка — таз падает вниз, колени и голеностоп сжимаются, стопы на опоре
        (3, 3.0 * s, 10.0, -5.0 * s, -0.125, -0.03 * s, 0.01, pose(
            Spine=(22, 4 * s, 4 * s), Chest=(16, 3 * s, 3 * s),
            Neck=(-10, -4 * s, -4 * s), Head=(-14, -6 * s, -4 * s),
            **{
                f'{lead}UpperLeg': (-46, -6 * s, 4 * s), f'{lead}LowerLeg': (82, 0, 0),
                f'{lead}Foot': (-32, 0, 0), f'{lead}Toes': (10, 0, 0),
                f'{trail}UpperLeg': (-42, 5 * s, -4 * s), f'{trail}LowerLeg': (78, 0, 0),
                f'{trail}Foot': (-32, 0, 0), f'{trail}Toes': (10, 0, 0),
            },
            RightShoulder=(0, -6, 10), RightUpperArm=(12, -46, 36), RightLowerArm=(0, 0, 74),
            LeftShoulder=(0, 6, -10), LeftUpperArm=(12, 44, -40), LeftLowerArm=(0, 0, -78),
        )),
        # 6: взрывной отрыв с носка (toe-off): толчковая нога выстреливает в носок, таз летит вверх, ведущее колено — к груди
        (6, 24.0 * s, 14.0, -16.0 * s, -0.015, 0.03 * s, 0.02, pose(
            Spine=(14, 10 * s, 8 * s), Chest=(10, 8 * s, 6 * s),
            Neck=(-6, -6 * s, -4 * s), Head=(-8, -8 * s, -6 * s),
            **{
                f'{lead}UpperLeg': (-64, -10 * s, 8 * s), f'{lead}LowerLeg': (96, 0, 0),
                f'{lead}Foot': (16, 0, 0), f'{lead}Toes': (10, 0, 0),
                f'{trail}UpperLeg': (-2, -8 * s, -4 * s), f'{trail}LowerLeg': (10, 0, 0),
                f'{trail}Foot': (44, 0, 0), f'{trail}Toes': (-26, 0, 0),
            },
            RightShoulder=(0, -10, 14), RightUpperArm=(18, -38, 42), RightLowerArm=(0, 0, 86),
            LeftShoulder=(0, 10, -14), LeftUpperArm=(18, 36, -46), LeftLowerArm=(0, 0, -88),
        )),
        # 11: быстрая воздушная закрутка (98°) и «ножницы» — ведущее колено у груди, толчковая догоняет
        (11, 98.0 * s, 18.0, -22.0 * s, 0.08, 0.02 * s, 0.03, pose(
            Spine=(24, 10 * s, 6 * s), Chest=(18, 8 * s, 6 * s),
            Neck=(4, 4 * s, 6 * s), Head=(6, 6 * s, 10 * s),
            **{
                f'{lead}UpperLeg': (-114, -12 * s, 8 * s), f'{lead}LowerLeg': (138, 0, 0),
                f'{lead}Foot': (30, 0, 0), f'{lead}Toes': (22, 0, 0),
                f'{trail}UpperLeg': (-58, 6 * s, -6 * s), f'{trail}LowerLeg': (108, 0, 0),
                f'{trail}Foot': (32, 0, 0), f'{trail}Toes': (20, 0, 0),
            },
            RightShoulder=(0, -12, 16), RightUpperArm=(22, -32, 46), RightLowerArm=(0, 0, 94),
            LeftShoulder=(0, 12, -16), LeftUpperArm=(22, 32, -46), LeftLowerArm=(0, 0, -94),
        )),
        # 16: верхняя фаза (166°), компактная асимметричная группировка и разворот корпуса
        (16, 166.0 * s, 20.0, -24.0 * s, 0.13, 0.0, 0.02, pose(
            Spine=(26, 8 * s, 4 * s), Chest=(20, 6 * s, 4 * s),
            Neck=(2, 2 * s, -4 * s), Head=(2, 0, -6 * s),
            **{
                f'{lead}UpperLeg': (-124, -14 * s, 10 * s), f'{lead}LowerLeg': (146, 0, 0),
                f'{lead}Foot': (36, 0, 0), f'{lead}Toes': (22, 0, 0),
                f'{trail}UpperLeg': (-86, 6 * s, -6 * s), f'{trail}LowerLeg': (122, 0, 0),
                f'{trail}Foot': (32, 0, 0), f'{trail}Toes': (20, 0, 0),
            },
            RightShoulder=(0, -12, 18), RightUpperArm=(24, -30, 48), RightLowerArm=(0, 0, 98),
            LeftShoulder=(0, 12, -18), LeftUpperArm=(24, 30, -48), LeftLowerArm=(0, 0, -98),
        )),
        # 22: проход за пик (232°) — взгляд уже ищет землю
        (22, 232.0 * s, 16.0, -12.0 * s, 0.12, -0.01 * s, 0.01, pose(
            Spine=(24, -2 * s, -4 * s), Chest=(16, -2 * s, -4 * s),
            Neck=(-8, -4 * s, -10 * s), Head=(-12, -6 * s, -12 * s),
            **{
                f'{lead}UpperLeg': (-102, -12 * s, 8 * s), f'{lead}LowerLeg': (126, 0, 0),
                f'{lead}Foot': (30, 0, 0), f'{lead}Toes': (18, 0, 0),
                f'{trail}UpperLeg': (-76, 6 * s, -6 * s), f'{trail}LowerLeg': (112, 0, 0),
                f'{trail}Foot': (30, 0, 0), f'{trail}Toes': (18, 0, 0),
            },
            RightShoulder=(0, -10, 14), RightUpperArm=(18, -34, 44), RightLowerArm=(0, 0, 90),
            LeftShoulder=(0, 10, -14), LeftUpperArm=(18, 34, -44), LeftLowerArm=(0, 0, -90),
        )),
        # 28: раскрытие в полёте (296°) — ведущая нога резко выстреливает к земле
        (28, 296.0 * s, 6.0, 10.0 * s, 0.04, -0.02 * s, 0.0, pose(
            Spine=(18, -6 * s, -6 * s), Chest=(12, -4 * s, -4 * s),
            Neck=(-8, -4 * s, -6 * s), Head=(-10, 0, -6 * s),
            **{
                f'{lead}UpperLeg': (-38, -10 * s, 6 * s), f'{lead}LowerLeg': (54, 0, 0),
                f'{lead}Foot': (22, 0, 0), f'{lead}Toes': (10, 0, 0),
                f'{trail}UpperLeg': (-82, 6 * s, -6 * s), f'{trail}LowerLeg': (114, 0, 0),
                f'{trail}Foot': (28, 0, 0), f'{trail}Toes': (16, 0, 0),
            },
            RightShoulder=(0, -8, 12), RightUpperArm=(14, -40, 38), RightLowerArm=(0, 0, 82),
            LeftShoulder=(0, 8, -12), LeftUpperArm=(14, 40, -38), LeftLowerArm=(0, 0, -82),
        )),
        # 34: касание передней/ведущей стопой, вторая дотягивается с задержкой
        (34, 346.0 * s, 2.0, 6.0 * s, -0.02, -0.02 * s, -0.01, pose(
            Spine=(16, -4 * s, -4 * s), Chest=(10, -2 * s, -2 * s),
            Neck=(-6, 0, -2 * s), Head=(-8, 0, -2 * s),
            **{
                f'{lead}UpperLeg': (-26, -6 * s, -5 * s), f'{lead}LowerLeg': (38, 0, 0),
                f'{lead}Foot': (16, 0, 0), f'{lead}Toes': (4, 0, 0),
                f'{trail}UpperLeg': (-46, 6 * s, 5 * s), f'{trail}LowerLeg': (76, 0, 0),
                f'{trail}Foot': (20, 0, 0), f'{trail}Toes': (10, 0, 0),
            },
            RightShoulder=(0, -6, 8), RightUpperArm=(10, -45, 34), RightLowerArm=(0, 0, 74),
            LeftShoulder=(0, 6, -8), LeftUpperArm=(10, 44, -36), LeftLowerArm=(0, 0, -76),
        )),
        # 39: мягкое пружинящее приземление с глубокой амортизацией колен и таза
        (39, 360.0 * s, 0.0, 0.0, -0.10, -0.02 * s, -0.02, pose(
            Spine=(20, -4 * s, 0), Chest=(12, -2 * s, 0),
            Neck=(-10, 0, 0), Head=(-14, 0, 0),
            **{
                f'{lead}UpperLeg': (-40, -6 * s, -6 * s), f'{lead}LowerLeg': (72, 0, 0),
                f'{lead}Foot': (-32, 0, 0), f'{lead}Toes': (2, 0, 0),
                f'{trail}UpperLeg': (-32, 6 * s, 5 * s), f'{trail}LowerLeg': (58, 0, 0),
                f'{trail}Foot': (-24, 0, 0), f'{trail}Toes': (2, 0, 0),
            },
            RightShoulder=(0, -8, 8), RightUpperArm=(14, -46, 36), RightLowerArm=(0, 0, 78),
            LeftShoulder=(0, 8, -8), LeftUpperArm=(14, 46, -38), LeftLowerArm=(0, 0, -80),
        )),
        # 44: упругий выход из приседа обратно в сбалансированную боевую стойку
        (44, 360.0 * s, 0.0, 0.0, -0.03, 0.0, 0.0, pose(
            Spine=(10, 0, 0), Chest=(6, 0, 0),
            Neck=(-4, 0, 0), Head=(-6, 0, 0),
            **{
                f'{lead}UpperLeg': (-16, -4 * s, -4 * s), f'{lead}LowerLeg': (30, 0, 0),
                f'{lead}Foot': (-14, 0, 0), f'{lead}Toes': (0, 0, 0),
                f'{trail}UpperLeg': (-16, 4 * s, 4 * s), f'{trail}LowerLeg': (30, 0, 0),
                f'{trail}Foot': (-14, 0, 0), f'{trail}Toes': (0, 0, 0),
            },
            RightShoulder=(0, -6, 6), RightUpperArm=(10, -48, 30), RightLowerArm=(0, 0, 68),
            LeftShoulder=(0, 6, -6), LeftUpperArm=(10, 46, -34), LeftLowerArm=(0, 0, -72),
        )),
    ]
    return keys


def build_aerial_keyframes(side: int):
    """
    Ключевые позы для прямого воздушного колеса («солнышко» / BOTH_ARIAL_LEFT & RIGHT) в стиле Jedi Academy:
      - Корпус держит ориентацию лицом вперёд (минимальный естественный докрут ±6°, без отворота боком).
      - При сальто влево (side=+1) первой вверх через правую сторону выстреливает ПРАВАЯ (trail) нога,
        а ЛЕВАЯ (lead) задерживается у отрыва -> раскрываются в почти полный ~162-165° поперечный шпагат.
      - На переваливании и спуске правая тянется вниз к полу, а левая по верхней дуге догоняет её;
        переворот длится до самого касания земли (f38-f39 касание «раз-два», f41 упругое проседание, f43 стойка).
    """
    s = side  # +1 = влево (+X), -1 = вправо (-X)
    lead = 'Left' if s > 0 else 'Right'
    trail = 'Right' if s > 0 else 'Left'
    fingers = finger_grip_poses()

    def pose(**kw):
        merged = dict(fingers)
        merged.update(kw)
        return merged

    return [
        # 0: естественная входная поза для плавного бленда из бега/стойки без рывка завала
        (0, 0.0, 4.0, 0.0, -0.035, 0.0, 0.0, pose(
            Spine=(8, 0, 0), Chest=(5, 0, 0),
            Neck=(-4, 0, 0), Head=(-6, 0, 0),
            **{
                f'{lead}UpperLeg': (-20, -3 * s, -2 * s), f'{lead}LowerLeg': (36, 0, 0),
                f'{lead}Foot': (-14, 0, 0), f'{lead}Toes': (6, 0, 0),
                f'{trail}UpperLeg': (-10, 8 * s, 2 * s), f'{trail}LowerLeg': (28, 0, 0),
                f'{trail}Foot': (-10, 0, 0), f'{trail}Toes': (6, 0, 0),
            },
            RightShoulder=(0, -6, 10), RightUpperArm=(12, -46, 36), RightLowerArm=(0, 0, 74), RightHand=(0, 0, 0),
            LeftShoulder=(0, 6, -10), LeftUpperArm=(12, 44, -40), LeftLowerArm=(0, 0, -78), LeftHand=(0, 0, 0),
        )),
        # 3: глубокий наземный присед-загрузка на толчковую (lead), маховая заряжается сзади на носке
        (3, 3.0 * s, 10.0, -5.0 * s, -0.12, 0.03 * s, 0.01, pose(
            Spine=(20, 5 * s, 3 * s), Chest=(14, 4 * s, 2 * s),
            Neck=(-8, -4 * s, -2 * s), Head=(-12, -5 * s, -2 * s),
            **{
                f'{lead}UpperLeg': (-46, -6 * s, -2 * s), f'{lead}LowerLeg': (82, 0, 0),
                f'{lead}Foot': (-32, 0, 0), f'{lead}Toes': (10, 0, 0),
                f'{trail}UpperLeg': (-14, 16 * s, 2 * s), f'{trail}LowerLeg': (56, 0, 0),
                f'{trail}Foot': (0, 0, 0), f'{trail}Toes': (0, 0, 0),
            },
            RightShoulder=(0, -6, 10), RightUpperArm=(12, -46, 36), RightLowerArm=(0, 0, 74),
            LeftShoulder=(0, 6, -10), LeftUpperArm=(12, 44, -40), LeftLowerArm=(0, 0, -78),
        )),
        # 6: взрывной толчок lead-ногой с носка + резкий мах trail-ноги вверх-вбок (настоящий toe-off!)
        (6, 26.0 * s, 10.0, -8.0 * s, 0.02, 0.03 * s, 0.01, pose(
            Spine=(10, 8 * s, 4 * s), Chest=(6, 6 * s, 3 * s),
            Neck=(-4, -4 * s, -2 * s), Head=(-6, -6 * s, -2 * s),
            **{
                f'{lead}UpperLeg': (10, -22 * s, -2 * s), f'{lead}LowerLeg': (10, 0, 0),
                f'{lead}Foot': (44, 0, 0), f'{lead}Toes': (-26, 0, 0),
                f'{trail}UpperLeg': (-12, 52 * s, 4 * s), f'{trail}LowerLeg': (12, 0, 0),
                f'{trail}Foot': (34, 0, 0), f'{trail}Toes': (20, 0, 0),
            },
            RightShoulder=(0, -8, 12), RightUpperArm=(14, -42, 38), RightLowerArm=(0, 0, 78),
            LeftShoulder=(0, 8, -12), LeftUpperArm=(14, 40, -40), LeftLowerArm=(0, 0, -80),
        )),
        # 11: trail уже на ~11 часах, lead остаётся широко внизу — корпус лицом вперёд
        (11, 70.0 * s, 10.0, -6.0 * s, 0.08, 0.02 * s, 0.01, pose(
            Spine=(8, 6 * s, 3 * s), Chest=(6, 5 * s, 2 * s),
            Neck=(-4, -2 * s, -2 * s), Head=(-6, -2 * s, -2 * s),
            **{
                f'{lead}UpperLeg': (-4, -56 * s, -4 * s), f'{lead}LowerLeg': (10, 0, 0),
                f'{lead}Foot': (36, 0, 0), f'{lead}Toes': (20, 0, 0),
                f'{trail}UpperLeg': (-12, 76 * s, 6 * s), f'{trail}LowerLeg': (8, 0, 0),
                f'{trail}Foot': (38, 0, 0), f'{trail}Toes': (22, 0, 0),
            },
            RightShoulder=(0, -10, 14), RightUpperArm=(14, -38, 40), RightLowerArm=(0, 0, 82),
            LeftShoulder=(0, 10, -14), LeftUpperArm=(14, 38, -40), LeftLowerArm=(0, 0, -82),
        )),
        # 16: правая проходит 12 часов, левая оттягивается вниз -> раскрытие ~158°
        (16, 114.0 * s, 10.0, -4.0 * s, 0.12, 0.01 * s, 0.01, pose(
            Spine=(8, 4 * s, 2 * s), Chest=(6, 3 * s, 2 * s),
            Neck=(-4, 0, 0), Head=(-6, 0, 0),
            **{
                f'{lead}UpperLeg': (-8, -78 * s, -6 * s), f'{lead}LowerLeg': (10, 0, 0),
                f'{lead}Foot': (38, 0, 0), f'{lead}Toes': (22, 0, 0),
                f'{trail}UpperLeg': (-10, 83 * s, 6 * s), f'{trail}LowerLeg': (8, 0, 0),
                f'{trail}Foot': (38, 0, 0), f'{trail}Toes': (22, 0, 0),
            },
            RightShoulder=(0, -10, 14), RightUpperArm=(14, -36, 42), RightLowerArm=(0, 0, 84),
            LeftShoulder=(0, 10, -14), LeftUpperArm=(14, 36, -42), LeftLowerArm=(0, 0, -84),
        )),
        # 20: пик раскрытия — «почти шпагат» (~163-165°)
        (20, 146.0 * s, 10.0, -2.0 * s, 0.145, 0.0, 0.01, pose(
            Spine=(8, 2 * s, 0), Chest=(6, 2 * s, 0),
            Neck=(-6, 0, 0), Head=(-8, 0, 0),
            **{
                f'{lead}UpperLeg': (-8, -82 * s, -6 * s), f'{lead}LowerLeg': (10, 0, 0),
                f'{lead}Foot': (38, 0, 0), f'{lead}Toes': (22, 0, 0),
                f'{trail}UpperLeg': (-8, 83 * s, 6 * s), f'{trail}LowerLeg': (8, 0, 0),
                f'{trail}Foot': (38, 0, 0), f'{trail}Toes': (22, 0, 0),
            },
            RightShoulder=(0, -10, 14), RightUpperArm=(14, -36, 42), RightLowerArm=(0, 0, 84),
            LeftShoulder=(0, 10, -14), LeftUpperArm=(14, 36, -42), LeftLowerArm=(0, 0, -84),
        )),
        # 24: зенит физической параболы (180° вниз головой)
        (24, 180.0 * s, 10.0, 0.0, 0.15, 0.0, 0.01, pose(
            Spine=(8, 0, 0), Chest=(6, 0, 0),
            Neck=(-8, 0, 0), Head=(-10, 0, 0),
            **{
                f'{lead}UpperLeg': (-6, -78 * s, -6 * s), f'{lead}LowerLeg': (10, 0, 0),
                f'{lead}Foot': (38, 0, 0), f'{lead}Toes': (22, 0, 0),
                f'{trail}UpperLeg': (-8, 72 * s, 4 * s), f'{trail}LowerLeg': (10, 0, 0),
                f'{trail}Foot': (38, 0, 0), f'{trail}Toes': (22, 0, 0),
            },
            RightShoulder=(0, -10, 14), RightUpperArm=(14, -36, 42), RightLowerArm=(0, 0, 84),
            LeftShoulder=(0, 10, -14), LeftUpperArm=(14, 36, -42), LeftLowerArm=(0, 0, -84),
        )),
        # 29: спуск за зенит (228°)
        (29, 228.0 * s, 10.0, 4.0 * s, 0.11, -0.01 * s, 0.01, pose(
            Spine=(10, -4 * s, -2 * s), Chest=(8, -3 * s, -2 * s),
            Neck=(-8, -2 * s, 0), Head=(-10, -2 * s, 0),
            **{
                f'{lead}UpperLeg': (-8, -58 * s, -4 * s), f'{lead}LowerLeg': (12, 0, 0),
                f'{lead}Foot': (36, 0, 0), f'{lead}Toes': (20, 0, 0),
                f'{trail}UpperLeg': (-10, 56 * s, 4 * s), f'{trail}LowerLeg': (12, 0, 0),
                f'{trail}Foot': (36, 0, 0), f'{trail}Toes': (20, 0, 0),
            },
            RightShoulder=(0, -8, 12), RightUpperArm=(14, -38, 40), RightLowerArm=(0, 0, 80),
            LeftShoulder=(0, 8, -12), LeftUpperArm=(14, 38, -40), LeftLowerArm=(0, 0, -80),
        )),
        # 34: тело ещё в наклоне (278°): правая тянется вниз, левая быстро догоняет
        (34, 278.0 * s, 8.0, 4.0 * s, 0.06, -0.02 * s, 0.0, pose(
            Spine=(12, -6 * s, -2 * s), Chest=(8, -4 * s, -2 * s),
            Neck=(-8, -2 * s, 0), Head=(-10, 0, 0),
            **{
                f'{lead}UpperLeg': (-10, -34 * s, -4 * s), f'{lead}LowerLeg': (14, 0, 0),
                f'{lead}Foot': (32, 0, 0), f'{lead}Toes': (16, 0, 0),
                f'{trail}UpperLeg': (-12, 38 * s, 4 * s), f'{trail}LowerLeg': (16, 0, 0),
                f'{trail}Foot': (30, 0, 0), f'{trail}Toes': (14, 0, 0),
            },
            RightShoulder=(0, -8, 12), RightUpperArm=(12, -42, 38), RightLowerArm=(0, 0, 78),
            LeftShoulder=(0, 8, -12), LeftUpperArm=(12, 42, -38), LeftLowerArm=(0, 0, -78),
        )),
        # 39: завершение дуги перед землёй (326°): правая подходит к опоре
        (39, 326.0 * s, 4.0, 2.0 * s, 0.0, -0.02 * s, 0.0, pose(
            Spine=(14, -6 * s, 0), Chest=(10, -4 * s, 0),
            Neck=(-8, 0, 0), Head=(-10, 0, 0),
            **{
                f'{lead}UpperLeg': (-14, -18 * s, -4 * s), f'{lead}LowerLeg': (22, 0, 0),
                f'{lead}Foot': (24, 0, 0), f'{lead}Toes': (10, 0, 0),
                f'{trail}UpperLeg': (-18, 20 * s, 4 * s), f'{trail}LowerLeg': (26, 0, 0),
                f'{trail}Foot': (16, 0, 0), f'{trail}Toes': (8, 0, 0),
            },
            RightShoulder=(0, -6, 10), RightUpperArm=(12, -44, 36), RightLowerArm=(0, 0, 76),
            LeftShoulder=(0, 6, -10), LeftUpperArm=(12, 44, -36), LeftLowerArm=(0, 0, -76),
        )),
        # 43: касание 1-2 в конце полёта: правая приняла опору, левая догоняет
        (43, 354.0 * s, 2.0, 0.0, -0.05, -0.02 * s, -0.01, pose(
            Spine=(16, -4 * s, 0), Chest=(10, -2 * s, 0),
            Neck=(-8, 0, 0), Head=(-10, 0, 0),
            **{
                f'{lead}UpperLeg': (-22, -8 * s, -4 * s), f'{lead}LowerLeg': (40, 0, 0),
                f'{lead}Foot': (4, 0, 0), f'{lead}Toes': (4, 0, 0),
                f'{trail}UpperLeg': (-28, 10 * s, 4 * s), f'{trail}LowerLeg': (52, 0, 0),
                f'{trail}Foot': (-16, 0, 0), f'{trail}Toes': (4, 0, 0),
            },
            RightShoulder=(0, -6, 8), RightUpperArm=(12, -45, 34), RightLowerArm=(0, 0, 74),
            LeftShoulder=(0, 6, -8), LeftUpperArm=(12, 44, -36), LeftLowerArm=(0, 0, -76),
        )),
        # 46: мягкое упругое проседание на обеих ногах
        (46, 360.0 * s, 0.0, 0.0, -0.09, -0.01 * s, -0.01, pose(
            Spine=(18, -2 * s, 0), Chest=(12, -2 * s, 0),
            Neck=(-10, 0, 0), Head=(-12, 0, 0),
            **{
                f'{lead}UpperLeg': (-34, -5 * s, -5 * s), f'{lead}LowerLeg': (60, 0, 0),
                f'{lead}Foot': (-24, 0, 0), f'{lead}Toes': (2, 0, 0),
                f'{trail}UpperLeg': (-36, 5 * s, 4 * s), f'{trail}LowerLeg': (64, 0, 0),
                f'{trail}Foot': (-26, 0, 0), f'{trail}Toes': (2, 0, 0),
            },
            RightShoulder=(0, -8, 8), RightUpperArm=(14, -46, 36), RightLowerArm=(0, 0, 78),
            LeftShoulder=(0, 8, -8), LeftUpperArm=(14, 46, -38), LeftLowerArm=(0, 0, -80),
        )),
        # 48: плавный выход в боевую стойку
        (48, 360.0 * s, 0.0, 0.0, -0.03, 0.0, 0.0, pose(
            Spine=(10, 0, 0), Chest=(6, 0, 0),
            Neck=(-4, 0, 0), Head=(-6, 0, 0),
            **{
                f'{lead}UpperLeg': (-16, -4 * s, -4 * s), f'{lead}LowerLeg': (30, 0, 0),
                f'{lead}Foot': (-14, 0, 0), f'{lead}Toes': (0, 0, 0),
                f'{trail}UpperLeg': (-16, 4 * s, 4 * s), f'{trail}LowerLeg': (30, 0, 0),
                f'{trail}Foot': (-14, 0, 0), f'{trail}Toes': (0, 0, 0),
            },
            RightShoulder=(0, -6, 6), RightUpperArm=(10, -48, 30), RightLowerArm=(0, 0, 68),
            LeftShoulder=(0, 6, -6), LeftUpperArm=(10, 46, -34), LeftLowerArm=(0, 0, -72),
        )),
    ]


def build_backflip_keyframes():
    """
    Ключевые позы для заднего сальто без группировки (BackFlip / лэйаут, 43 кадра при 60 fps = 0.72 с):
      - Лицом остаётся вперёд (-Y), таз и корпус закручиваются назад через голову (pitch < 0 вокруг +X).
      - В полёте ноги прямые/слегка раскрепощённые (колено ~10-16°, БЕЗ поджима коленей к груди),
        лёгкий естественный разнос ног (~6-10°), выразительный прогиб в спине при отрыве -> хлест в зените ->
        мягкое касание «раз-два» и пружинящая амортизация.
    """
    fingers = finger_grip_poses()

    def pose(**kw):
        merged = dict(fingers)
        merged.update(kw)
        return merged

    return [
        # 0: естественная стойка на входе для мягкого кроссфейда без резкого закидывания
        (0, 0.0, 0.0, 0.0, -0.04, 0.0, 0.0, pose(
            Spine=(10, 0, 0), Chest=(6, 0, 0),
            Neck=(-5, 0, 0), Head=(-7, 0, 0),
            RightUpperLeg=(-22, -2, -2), RightLowerLeg=(36, 0, 0), RightFoot=(-14, 0, 0), RightToes=(6, 0, 0),
            LeftUpperLeg=(-18, 2, 2), LeftLowerLeg=(30, 0, 0), LeftFoot=(-12, 0, 0), LeftToes=(6, 0, 0),
            RightShoulder=(0, -6, 10), RightUpperArm=(10, -46, 36), RightLowerArm=(0, 0, 74), RightHand=(0, 0, 0),
            LeftShoulder=(0, 6, -10), LeftUpperArm=(10, 44, -40), LeftLowerArm=(0, 0, -78), LeftHand=(0, 0, 0),
        )),
        # 3: выразительный присед-зарядка — корпус чуть вперёд, бёдра сгибаются, стопы плотно на полу
        (3, 0.0, 4.0, 0.0, -0.125, 0.0, 0.02, pose(
            Spine=(20, 0, 0), Chest=(14, 0, 0),
            Neck=(-12, 0, 0), Head=(-16, 0, 0),
            RightUpperLeg=(-46, -3, -2), RightLowerLeg=(82, 0, 0), RightFoot=(-32, 0, 0), RightToes=(10, 0, 0),
            LeftUpperLeg=(-42, 3, 2), LeftLowerLeg=(76, 0, 0), LeftFoot=(-30, 0, 0), LeftToes=(10, 0, 0),
            RightShoulder=(0, -6, 10), RightUpperArm=(10, -46, 36), RightLowerArm=(0, 0, 74),
            LeftShoulder=(0, 6, -10), LeftUpperArm=(10, 44, -40), LeftLowerArm=(0, 0, -78),
        )),
        # 6: мощный выжим вверх через носки (toe-off): ноги выпрямляются на земле, грудь взлетает вверх до опрокидывания
        (6, 0.0, -18.0, 0.0, 0.025, 0.0, -0.01, pose(
            Spine=(-4, 0, 0), Chest=(-6, 0, 0),
            Neck=(-8, 0, 0), Head=(-10, 0, 0),
            RightUpperLeg=(14, -3, -2), RightLowerLeg=(10, 0, 0), RightFoot=(44, 0, 0), RightToes=(-26, 0, 0),
            LeftUpperLeg=(10, 3, 2), LeftLowerLeg=(10, 0, 0), LeftFoot=(42, 0, 0), LeftToes=(-24, 0, 0),
            RightShoulder=(0, -8, 12), RightUpperArm=(12, -40, 38), RightLowerArm=(0, 0, 76),
            LeftShoulder=(0, 8, -12), LeftUpperArm=(12, 38, -40), LeftLowerArm=(0, 0, -78),
        )),
        # 10: чистый открытый прогиб в подъёме (-64°), длинный силуэт без группировки, лёгкий разнос ног
        (10, 0.0, -64.0, 0.0, 0.08, 0.0, -0.02, pose(
            Spine=(-16, 0, 0), Chest=(-16, 0, 0),
            Neck=(-12, 0, 0), Head=(-14, 0, 0),
            RightUpperLeg=(16, -4, -2), RightLowerLeg=(10, 0, 0), RightFoot=(38, 0, 0), RightToes=(20, 0, 0),
            LeftUpperLeg=(6, 4, 2), LeftLowerLeg=(12, 0, 0), LeftFoot=(36, 0, 0), LeftToes=(18, 0, 0),
            RightShoulder=(0, -10, 14), RightUpperArm=(14, -36, 42), RightLowerArm=(0, 0, 80),
            LeftShoulder=(0, 10, -14), LeftUpperArm=(14, 36, -42), LeftLowerArm=(0, 0, -80),
        )),
        # 15: вход в верхнюю фазу (-118°), открытая дуга и прямые ноги
        (15, 0.0, -118.0, 0.0, 0.115, 0.0, -0.02, pose(
            Spine=(-16, 0, 0), Chest=(-14, 0, 0),
            Neck=(-12, 0, 0), Head=(-14, 0, 0),
            RightUpperLeg=(14, -4, -2), RightLowerLeg=(10, 0, 0), RightFoot=(40, 0, 0), RightToes=(22, 0, 0),
            LeftUpperLeg=(2, 4, 2), LeftLowerLeg=(12, 0, 0), LeftFoot=(38, 0, 0), LeftToes=(20, 0, 0),
            RightShoulder=(0, -10, 14), RightUpperArm=(14, -34, 42), RightLowerArm=(0, 0, 82),
            LeftShoulder=(0, 10, -14), LeftUpperArm=(14, 34, -42), LeftLowerArm=(0, 0, -82),
        )),
        # 21: зенит (-178°): переход от прогиба к ровной прямой линии (layout whip)
        (21, 0.0, -178.0, 0.0, 0.135, 0.0, 0.0, pose(
            Spine=(-6, 0, 0), Chest=(-4, 0, 0),
            Neck=(-12, 0, 0), Head=(-12, 0, 0),
            RightUpperLeg=(-4, -4, -2), RightLowerLeg=(10, 0, 0), RightFoot=(40, 0, 0), RightToes=(22, 0, 0),
            LeftUpperLeg=(6, 4, 2), LeftLowerLeg=(12, 0, 0), LeftFoot=(38, 0, 0), LeftToes=(20, 0, 0),
            RightShoulder=(0, -10, 14), RightUpperArm=(14, -34, 42), RightLowerArm=(0, 0, 82),
            LeftShoulder=(0, 10, -14), LeftUpperArm=(14, 34, -42), LeftLowerArm=(0, 0, -82),
        )),
        # 26: хлёст прямыми ногами вниз после зенита (-228°)
        (26, 0.0, -228.0, 0.0, 0.10, 0.0, 0.01, pose(
            Spine=(4, 0, 0), Chest=(4, 0, 0),
            Neck=(-10, 0, 0), Head=(-12, 0, 0),
            RightUpperLeg=(-14, -4, -2), RightLowerLeg=(14, 0, 0), RightFoot=(36, 0, 0), RightToes=(18, 0, 0),
            LeftUpperLeg=(-4, 4, 2), LeftLowerLeg=(12, 0, 0), LeftFoot=(36, 0, 0), LeftToes=(18, 0, 0),
            RightShoulder=(0, -10, 14), RightUpperArm=(14, -36, 40), RightLowerArm=(0, 0, 80),
            LeftShoulder=(0, 10, -14), LeftUpperArm=(14, 36, -40), LeftLowerArm=(0, 0, -80),
        )),
        # 31: раскрытый спуск (-276°), ведущая правая чуть впереди
        (31, 0.0, -276.0, 0.0, 0.05, 0.0, 0.01, pose(
            Spine=(10, 0, 0), Chest=(6, 0, 0),
            Neck=(-8, 0, 0), Head=(-10, 0, 0),
            RightUpperLeg=(-18, -4, -2), RightLowerLeg=(20, 0, 0), RightFoot=(30, 0, 0), RightToes=(14, 0, 0),
            LeftUpperLeg=(-10, 4, 2), LeftLowerLeg=(18, 0, 0), LeftFoot=(32, 0, 0), LeftToes=(14, 0, 0),
            RightShoulder=(0, -8, 12), RightUpperArm=(12, -40, 38), RightLowerArm=(0, 0, 78),
            LeftShoulder=(0, 8, -12), LeftUpperArm=(12, 40, -38), LeftLowerArm=(0, 0, -78),
        )),
        # 37: подход к земле (-326°), правая первой тянется к опоре
        (37, 0.0, -326.0, 0.0, -0.01, 0.0, 0.0, pose(
            Spine=(14, 0, 0), Chest=(8, 0, 0),
            Neck=(-8, 0, 0), Head=(-10, 0, 0),
            RightUpperLeg=(-22, -4, -3), RightLowerLeg=(28, 0, 0), RightFoot=(12, 0, 0), RightToes=(6, 0, 0),
            LeftUpperLeg=(-14, 4, 3), LeftLowerLeg=(24, 0, 0), LeftFoot=(18, 0, 0), LeftToes=(8, 0, 0),
            RightShoulder=(0, -6, 10), RightUpperArm=(12, -44, 36), RightLowerArm=(0, 0, 74),
            LeftShoulder=(0, 6, -10), LeftUpperArm=(12, 44, -36), LeftLowerArm=(0, 0, -74),
        )),
        # 43: касание 1-2 в конце полёта: носки принимают опору
        (43, 0.0, -354.0, 0.0, -0.05, 0.0, -0.01, pose(
            Spine=(16, 0, 0), Chest=(10, 0, 0),
            Neck=(-8, 0, 0), Head=(-10, 0, 0),
            RightUpperLeg=(-24, -4, -3), RightLowerLeg=(42, 0, 0), RightFoot=(2, 0, 0), RightToes=(2, 0, 0),
            LeftUpperLeg=(-18, 4, 3), LeftLowerLeg=(34, 0, 0), LeftFoot=(12, 0, 0), LeftToes=(4, 0, 0),
            RightShoulder=(0, -6, 8), RightUpperArm=(12, -45, 34), RightLowerArm=(0, 0, 74),
            LeftShoulder=(0, 6, -8), LeftUpperArm=(12, 44, -36), LeftLowerArm=(0, 0, -76),
        )),
        # 46: глубокое упругое проседание в коленях, гасящее инерцию назад
        (46, 0.0, -360.0, 0.0, -0.095, 0.0, -0.01, pose(
            Spine=(18, 0, 0), Chest=(12, 0, 0),
            Neck=(-10, 0, 0), Head=(-12, 0, 0),
            RightUpperLeg=(-36, -4, -4), RightLowerLeg=(62, 0, 0), RightFoot=(-26, 0, 0), RightToes=(2, 0, 0),
            LeftUpperLeg=(-34, 4, 4), LeftLowerLeg=(58, 0, 0), LeftFoot=(-24, 0, 0), LeftToes=(2, 0, 0),
            RightShoulder=(0, -8, 8), RightUpperArm=(14, -46, 36), RightLowerArm=(0, 0, 78),
            LeftShoulder=(0, 8, -8), LeftUpperArm=(14, 46, -38), LeftLowerArm=(0, 0, -80),
        )),
        # 48: упругий выход в боевую стойку
        (48, 0.0, -360.0, 0.0, -0.03, 0.0, 0.0, pose(
            Spine=(10, 0, 0), Chest=(6, 0, 0),
            Neck=(-4, 0, 0), Head=(-6, 0, 0),
            RightUpperLeg=(-16, -4, -4), RightLowerLeg=(30, 0, 0), RightFoot=(-14, 0, 0), RightToes=(0, 0, 0),
            LeftUpperLeg=(-16, 4, 4), LeftLowerLeg=(30, 0, 0), LeftFoot=(-14, 0, 0), LeftToes=(0, 0, 0),
            RightShoulder=(0, -6, 6), RightUpperArm=(10, -48, 30), RightLowerArm=(0, 0, 68),
            LeftShoulder=(0, 6, -6), LeftUpperArm=(10, 46, -34), LeftLowerArm=(0, 0, -72),
        )),
    ]


def _pose_with_fingers(fingers: dict, **kw):
    merged = dict(fingers)
    merged.update(kw)
    return merged


def front_landing_endframes(fingers: dict, first_leg: str = 'Right', second_leg: str = 'Left', twist_deg: float = 0.0):
    """Финальные кадры 43-46-48 для всех передних сальто: касание 1-2, пружинящий присед и боевая стойка."""
    f_sign = -1 if first_leg == 'Right' else 1
    s_sign = -f_sign
    return [
        # 43: касание передней/опорной стопой, вторая дотягивается
        (43, 0.0, 354.0, 0.0, -0.05, 0.0, -0.01, _pose_with_fingers(fingers,
            Spine=(16, 0, 0), Chest=(10, 0, 0),
            Neck=(-8, 0, 0), Head=(-10, 0, 0),
            **{
                f'{first_leg}UpperLeg': (-24, 4 * f_sign, 3 * f_sign), f'{first_leg}LowerLeg': (42, 0, 0),
                f'{first_leg}Foot': (2, 0, 0), f'{first_leg}Toes': (2, 0, 0),
                f'{second_leg}UpperLeg': (-18, 4 * s_sign, 3 * s_sign), f'{second_leg}LowerLeg': (34, 0, 0),
                f'{second_leg}Foot': (12, 0, 0), f'{second_leg}Toes': (4, 0, 0),
            },
            RightShoulder=(0, -6, 8), RightUpperArm=(12, -45, 34), RightLowerArm=(0, 0, 74),
            LeftShoulder=(0, 6, -8), LeftUpperArm=(12, 44, -36), LeftLowerArm=(0, 0, -76),
        ), twist_deg),
        # 46: глубокая упругая амортизация в коленях
        (46, 0.0, 360.0, 0.0, -0.095, 0.0, -0.01, _pose_with_fingers(fingers,
            Spine=(18, 0, 0), Chest=(12, 0, 0),
            Neck=(-10, 0, 0), Head=(-12, 0, 0),
            RightUpperLeg=(-36, -4, -4), RightLowerLeg=(62, 0, 0), RightFoot=(-26, 0, 0), RightToes=(2, 0, 0),
            LeftUpperLeg=(-34, 4, 4), LeftLowerLeg=(58, 0, 0), LeftFoot=(-24, 0, 0), LeftToes=(2, 0, 0),
            RightShoulder=(0, -8, 8), RightUpperArm=(14, -46, 36), RightLowerArm=(0, 0, 78),
            LeftShoulder=(0, 8, -8), LeftUpperArm=(14, 46, -38), LeftLowerArm=(0, 0, -80),
        ), twist_deg),
        # 48: плавный выход в боевую стойку (идентичную для всех сальто)
        (48, 0.0, 360.0, 0.0, -0.03, 0.0, 0.0, _pose_with_fingers(fingers,
            Spine=(10, 0, 0), Chest=(6, 0, 0),
            Neck=(-4, 0, 0), Head=(-6, 0, 0),
            RightUpperLeg=(-16, -4, -4), RightLowerLeg=(30, 0, 0), RightFoot=(-14, 0, 0), RightToes=(0, 0, 0),
            LeftUpperLeg=(-16, 4, 4), LeftLowerLeg=(30, 0, 0), LeftFoot=(-14, 0, 0), LeftToes=(0, 0, 0),
            RightShoulder=(0, -6, 6), RightUpperArm=(10, -48, 30), RightLowerArm=(0, 0, 68),
            LeftShoulder=(0, 6, -6), LeftUpperArm=(10, 46, -34), LeftLowerArm=(0, 0, -72),
        ), twist_deg),
    ]


def build_front_layout_keyframes():
    """
    Переднее сальто без группировки / прогнувшись (Front Layout, 43 кадра = 0.72 с):
      - Открытый прогиб в спине на взлёте (+pitch вокруг +X -> голова уходит вперёд-вниз через -Y),
        прямые/чуть раскрепощённые ноги (~10-20° в колене, БЕЗ группировки к груди), лёгкий «хлыст» на спуске.
    """
    fingers = finger_grip_poses()

    def p(**kw):
        return _pose_with_fingers(fingers, **kw)

    return [
        # 0: входная атлетичная стойка без преждевременного наклона
        (0, 0.0, 2.0, 0.0, -0.035, 0.0, 0.0, p(
            Spine=(10, 0, 0), Chest=(6, 0, 0),
            Neck=(-5, 0, 0), Head=(-7, 0, 0),
            RightUpperLeg=(-20, -3, -2), RightLowerLeg=(34, 0, 0), RightFoot=(-12, 0, 0), RightToes=(6, 0, 0),
            LeftUpperLeg=(-16, 3, 2), LeftLowerLeg=(30, 0, 0), LeftFoot=(-12, 0, 0), LeftToes=(6, 0, 0),
            RightShoulder=(0, -6, 10), RightUpperArm=(10, -46, 36), RightLowerArm=(0, 0, 74), RightHand=(0, 0, 0),
            LeftShoulder=(0, 6, -10), LeftUpperArm=(10, 44, -40), LeftLowerArm=(0, 0, -78), LeftHand=(0, 0, 0),
        )),
        # 3: глубокий наземный блок/присед — сгибание колен и голеностопа с опорой на полную стопу
        (3, 0.0, 5.0, 0.0, -0.125, 0.0, -0.02, p(
            Spine=(18, 0, 0), Chest=(12, 0, 0),
            Neck=(-10, 0, 0), Head=(-14, 0, 0),
            RightUpperLeg=(-44, -3, -2), RightLowerLeg=(80, 0, 0), RightFoot=(-32, 0, 0), RightToes=(10, 0, 0),
            LeftUpperLeg=(-40, 3, 2), LeftLowerLeg=(74, 0, 0), LeftFoot=(-30, 0, 0), LeftToes=(10, 0, 0),
            RightShoulder=(0, -6, 10), RightUpperArm=(10, -46, 36), RightLowerArm=(0, 0, 74),
            LeftShoulder=(0, 6, -10), LeftUpperArm=(10, 44, -40), LeftLowerArm=(0, 0, -78),
        )),
        # 6: взрывной выжим с носков вверх-вперёд — таз выстреливает вверх, грудь раскрывается в прогиб уже на отрыве
        (6, 0.0, 22.0, 0.0, -0.02, 0.0, 0.01, p(
            Spine=(-4, 0, 0), Chest=(-6, 0, 0),
            Neck=(0, 0, 0), Head=(2, 0, 0),
            RightUpperLeg=(-8, -3, -2), RightLowerLeg=(10, 0, 0), RightFoot=(44, 0, 0), RightToes=(-26, 0, 0),
            LeftUpperLeg=(-10, 3, 2), LeftLowerLeg=(10, 0, 0), LeftFoot=(42, 0, 0), LeftToes=(-24, 0, 0),
            RightShoulder=(0, -8, 12), RightUpperArm=(12, -40, 38), RightLowerArm=(0, 0, 76),
            LeftShoulder=(0, 8, -12), LeftUpperArm=(12, 38, -40), LeftLowerArm=(0, 0, -78),
        )),
        # 11: чистая открытая дуга Front Layout на подъёме (прогиб, прямые ноги)
        (11, 0.0, 78.0, 0.0, 0.08, 0.0, 0.02, p(
            Spine=(-12, 0, 0), Chest=(-12, 0, 0),
            Neck=(6, 0, 0), Head=(8, 0, 0),
            RightUpperLeg=(16, -4, -2), RightLowerLeg=(10, 0, 0), RightFoot=(38, 0, 0), RightToes=(20, 0, 0),
            LeftUpperLeg=(9, 4, 2), LeftLowerLeg=(12, 0, 0), LeftFoot=(36, 0, 0), LeftToes=(18, 0, 0),
            RightShoulder=(0, -10, 14), RightUpperArm=(14, -36, 42), RightLowerArm=(0, 0, 80),
            LeftShoulder=(0, 10, -14), LeftUpperArm=(14, 36, -42), LeftLowerArm=(0, 0, -80),
        )),
        # 16: верхняя фаза прогиба (132°)
        (16, 0.0, 132.0, 0.0, 0.115, 0.0, 0.02, p(
            Spine=(-10, 0, 0), Chest=(-10, 0, 0),
            Neck=(8, 0, 0), Head=(10, 0, 0),
            RightUpperLeg=(12, -4, -2), RightLowerLeg=(10, 0, 0), RightFoot=(40, 0, 0), RightToes=(22, 0, 0),
            LeftUpperLeg=(5, 4, 2), LeftLowerLeg=(12, 0, 0), LeftFoot=(38, 0, 0), LeftToes=(20, 0, 0),
            RightShoulder=(0, -10, 14), RightUpperArm=(14, -34, 42), RightLowerArm=(0, 0, 82),
            LeftShoulder=(0, 10, -14), LeftUpperArm=(14, 34, -42), LeftLowerArm=(0, 0, -82),
        )),
        # 22: зенит (186°) — мягкий переход из прогиба в ровную струну
        (22, 0.0, 186.0, 0.0, 0.135, 0.0, 0.0, p(
            Spine=(2, 0, 0), Chest=(2, 0, 0),
            Neck=(8, 0, 0), Head=(10, 0, 0),
            RightUpperLeg=(-4, -4, -2), RightLowerLeg=(12, 0, 0), RightFoot=(38, 0, 0), RightToes=(20, 0, 0),
            LeftUpperLeg=(-10, 4, 2), LeftLowerLeg=(12, 0, 0), LeftFoot=(36, 0, 0), LeftToes=(18, 0, 0),
            RightShoulder=(0, -10, 14), RightUpperArm=(14, -36, 42), RightLowerArm=(0, 0, 82),
            LeftShoulder=(0, 10, -14), LeftUpperArm=(14, 36, -42), LeftLowerArm=(0, 0, -82),
        )),
        # 27: спуск — лёгкий тазобедренный хлыст прямыми ногами
        (27, 0.0, 236.0, 0.0, 0.10, 0.0, -0.01, p(
            Spine=(10, 0, 0), Chest=(6, 0, 0),
            Neck=(6, 0, 0), Head=(8, 0, 0),
            RightUpperLeg=(-16, -4, -2), RightLowerLeg=(14, 0, 0), RightFoot=(34, 0, 0), RightToes=(16, 0, 0),
            LeftUpperLeg=(-10, 4, 2), LeftLowerLeg=(14, 0, 0), LeftFoot=(34, 0, 0), LeftToes=(16, 0, 0),
            RightShoulder=(0, -10, 14), RightUpperArm=(14, -38, 40), RightLowerArm=(0, 0, 80),
            LeftShoulder=(0, 10, -14), LeftUpperArm=(14, 38, -40), LeftLowerArm=(0, 0, -80),
        )),
        # 33: раскрытый выход (286°)
        (33, 0.0, 286.0, 0.0, 0.05, 0.0, -0.01, p(
            Spine=(12, 0, 0), Chest=(8, 0, 0),
            Neck=(0, 0, 0), Head=(2, 0, 0),
            RightUpperLeg=(-22, -4, -3), RightLowerLeg=(18, 0, 0), RightFoot=(28, 0, 0), RightToes=(12, 0, 0),
            LeftUpperLeg=(-14, 4, 3), LeftLowerLeg=(16, 0, 0), LeftFoot=(28, 0, 0), LeftToes=(12, 0, 0),
            RightShoulder=(0, -8, 12), RightUpperArm=(12, -42, 38), RightLowerArm=(0, 0, 78),
            LeftShoulder=(0, 8, -12), LeftUpperArm=(12, 42, -38), LeftLowerArm=(0, 0, -78),
        )),
        # 38: подход к земле 1-2 (328°)
        (38, 0.0, 328.0, 0.0, -0.01, 0.0, 0.0, p(
            Spine=(14, 0, 0), Chest=(8, 0, 0),
            Neck=(-6, 0, 0), Head=(-8, 0, 0),
            RightUpperLeg=(-24, -4, -3), RightLowerLeg=(26, 0, 0), RightFoot=(12, 0, 0), RightToes=(6, 0, 0),
            LeftUpperLeg=(-16, 4, 3), LeftLowerLeg=(22, 0, 0), LeftFoot=(16, 0, 0), LeftToes=(8, 0, 0),
            RightShoulder=(0, -6, 10), RightUpperArm=(12, -44, 36), RightLowerArm=(0, 0, 74),
            LeftShoulder=(0, 6, -10), LeftUpperArm=(12, 44, -36), LeftLowerArm=(0, 0, -74),
        )),
    ] + front_landing_endframes(fingers, first_leg='Right', second_leg='Left')


def build_front_scissor_keyframes():
    """
    Переднее сальто с разножкой / шаговое (Split / Scissor Front, 43 кадра = 0.72 с):
      - Мощный отрыв с шагом и махом одной ноги назад-вверх -> широкий шпагат/шаг в зените ->
        перехлёст ног в воздухе («ножницы») и посадка 1-2 (в Unity зеркалится через FlipMirror).
    """
    fingers = finger_grip_poses()

    def p(**kw):
        return _pose_with_fingers(fingers, **kw)

    return [
        # 0: входная шаговая стойка для плавного бленда
        (0, 0.0, 2.0, -2.0, -0.035, 0.0, 0.0, p(
            Spine=(10, -2, 2), Chest=(6, -1, 1),
            Neck=(-5, 1, -1), Head=(-7, 1, -2),
            RightUpperLeg=(-22, -3, -2), RightLowerLeg=(38, 0, 0), RightFoot=(-14, 0, 0), RightToes=(6, 0, 0),
            LeftUpperLeg=(6, 3, 2), LeftLowerLeg=(22, 0, 0), LeftFoot=(10, 0, 0), LeftToes=(6, 0, 0),
            RightShoulder=(0, -6, 10), RightUpperArm=(10, -46, 36), RightLowerArm=(0, 0, 74), RightHand=(0, 0, 0),
            LeftShoulder=(0, 6, -10), LeftUpperArm=(10, 44, -40), LeftLowerArm=(0, 0, -78), LeftHand=(0, 0, 0),
        )),
        # 3: глубокий наземный блок/присед на опорную правую, левая заряжается на носке сзади
        (3, 0.0, 5.0, -4.0, -0.125, 0.0, -0.02, p(
            Spine=(18, -3, 3), Chest=(12, -2, 2),
            Neck=(-10, 2, -2), Head=(-14, 2, -2),
            RightUpperLeg=(-46, -3, -2), RightLowerLeg=(84, 0, 0), RightFoot=(-34, 0, 0), RightToes=(10, 0, 0),
            LeftUpperLeg=(-12, 3, 2), LeftLowerLeg=(62, 0, 0), LeftFoot=(-10, 0, 0), LeftToes=(8, 0, 0),
            RightShoulder=(0, -6, 10), RightUpperArm=(10, -46, 36), RightLowerArm=(0, 0, 74),
            LeftShoulder=(0, 6, -10), LeftUpperArm=(10, 44, -40), LeftLowerArm=(0, 0, -78),
        )),
        # 6: взрывной толчок с носка + начало маха (левая толкает, правая идёт вверх)
        (6, 0.0, 24.0, -6.0, -0.015, 0.01, 0.01, p(
            Spine=(6, -4, 5), Chest=(4, -3, 4),
            Neck=(2, 2, -2), Head=(4, 2, -3),
            RightUpperLeg=(-28, -4, -3), RightLowerLeg=(28, 0, 0), RightFoot=(32, 0, 0), RightToes=(14, 0, 0),
            LeftUpperLeg=(2, 4, 3), LeftLowerLeg=(12, 0, 0), LeftFoot=(44, 0, 0), LeftToes=(-26, 0, 0),
            RightShoulder=(0, -8, 12), RightUpperArm=(12, -40, 38), RightLowerArm=(0, 0, 76),
            LeftShoulder=(0, 8, -12), LeftUpperArm=(12, 38, -40), LeftLowerArm=(0, 0, -78),
        )),
        # 11: выход в широкую воздушную разножку на подъёме (86°)
        (11, 0.0, 86.0, -6.0, 0.085, 0.01, 0.02, p(
            Spine=(6, -5, 6), Chest=(4, -4, 4),
            Neck=(6, 2, -2), Head=(8, 2, -2),
            RightUpperLeg=(-46, -5, -4), RightLowerLeg=(26, 0, 0), RightFoot=(34, 0, 0), RightToes=(18, 0, 0),
            LeftUpperLeg=(44, 5, 4), LeftLowerLeg=(14, 0, 0), LeftFoot=(38, 0, 0), LeftToes=(20, 0, 0),
            RightShoulder=(0, -10, 14), RightUpperArm=(14, -36, 42), RightLowerArm=(0, 0, 80),
            LeftShoulder=(0, 10, -14), LeftUpperArm=(14, 36, -42), LeftLowerArm=(0, 0, -80),
        )),
        # 16: пик раскрытия шага (140°, разлёт >100°)
        (16, 0.0, 140.0, -4.0, 0.125, 0.01, 0.02, p(
            Spine=(8, -4, 4), Chest=(6, -3, 3),
            Neck=(6, 2, -2), Head=(8, 2, -2),
            RightUpperLeg=(-54, -5, -4), RightLowerLeg=(24, 0, 0), RightFoot=(36, 0, 0), RightToes=(20, 0, 0),
            LeftUpperLeg=(48, 5, 4), LeftLowerLeg=(16, 0, 0), LeftFoot=(38, 0, 0), LeftToes=(20, 0, 0),
            RightShoulder=(0, -10, 14), RightUpperArm=(14, -34, 42), RightLowerArm=(0, 0, 82),
            LeftShoulder=(0, 10, -14), LeftUpperArm=(14, 34, -42), LeftLowerArm=(0, 0, -82),
        )),
        # 22: смена ног в воздухе в зените (192°)
        (22, 0.0, 192.0, 2.0, 0.135, 0.0, 0.0, p(
            Spine=(8, 3, -3), Chest=(6, 2, -2),
            Neck=(6, -2, 2), Head=(8, -2, 2),
            RightUpperLeg=(18, -4, -3), RightLowerLeg=(20, 0, 0), RightFoot=(36, 0, 0), RightToes=(18, 0, 0),
            LeftUpperLeg=(-24, 4, 3), LeftLowerLeg=(18, 0, 0), LeftFoot=(36, 0, 0), LeftToes=(18, 0, 0),
            RightShoulder=(0, -10, 14), RightUpperArm=(14, -36, 42), RightLowerArm=(0, 0, 82),
            LeftShoulder=(0, 10, -14), LeftUpperArm=(14, 36, -42), LeftLowerArm=(0, 0, -82),
        )),
        # 27: завершение «ножниц» на спуске (242°)
        (27, 0.0, 242.0, 6.0, 0.10, -0.01, -0.01, p(
            Spine=(10, 5, -5), Chest=(8, 4, -4),
            Neck=(6, -2, 2), Head=(8, -2, 2),
            RightUpperLeg=(28, -4, -3), RightLowerLeg=(22, 0, 0), RightFoot=(34, 0, 0), RightToes=(16, 0, 0),
            LeftUpperLeg=(-48, 5, 4), LeftLowerLeg=(20, 0, 0), LeftFoot=(34, 0, 0), LeftToes=(16, 0, 0),
            RightShoulder=(0, -10, 14), RightUpperArm=(14, -38, 40), RightLowerArm=(0, 0, 80),
            LeftShoulder=(0, 10, -14), LeftUpperArm=(14, 38, -40), LeftLowerArm=(0, 0, -80),
        )),
        # 33: вынос ведущей ноги к приземлению (290°)
        (33, 0.0, 290.0, 4.0, 0.05, -0.01, -0.01, p(
            Spine=(12, 3, -3), Chest=(8, 2, -2),
            Neck=(0, 0, 0), Head=(2, 0, 0),
            RightUpperLeg=(6, -4, -3), RightLowerLeg=(28, 0, 0), RightFoot=(28, 0, 0), RightToes=(12, 0, 0),
            LeftUpperLeg=(-34, 4, 3), LeftLowerLeg=(22, 0, 0), LeftFoot=(26, 0, 0), LeftToes=(12, 0, 0),
            RightShoulder=(0, -8, 12), RightUpperArm=(12, -42, 38), RightLowerArm=(0, 0, 78),
            LeftShoulder=(0, 8, -12), LeftUpperArm=(12, 42, -38), LeftLowerArm=(0, 0, -78),
        )),
        # 38: заход левой первой на землю, правая догоняет (330°)
        (38, 0.0, 330.0, 2.0, -0.01, 0.0, 0.0, p(
            Spine=(14, 2, -2), Chest=(8, 1, -1),
            Neck=(-6, 0, 0), Head=(-8, 0, 0),
            RightUpperLeg=(-10, -4, -3), RightLowerLeg=(34, 0, 0), RightFoot=(16, 0, 0), RightToes=(8, 0, 0),
            LeftUpperLeg=(-24, 4, 3), LeftLowerLeg=(26, 0, 0), LeftFoot=(10, 0, 0), LeftToes=(6, 0, 0),
            RightShoulder=(0, -6, 10), RightUpperArm=(12, -44, 36), RightLowerArm=(0, 0, 74),
            LeftShoulder=(0, 6, -10), LeftUpperArm=(12, 44, -36), LeftLowerArm=(0, 0, -74),
        )),
    ] + front_landing_endframes(fingers, first_leg='Left', second_leg='Right')


def build_front_twist_keyframes():
    """
    Переднее сальто со скруткой / винтом 360° (Front Full, 43 кадра = 0.72 с):
      - Чистый forward pitch 0 -> +360° сочетается с полным винтом +360° вокруг собственной оси корпуса (twist_deg),
        благодаря чему к посадке боец докручивает 360° лицом вперёд без разворота камеры/ствола (зеркалится через FlipMirror).
    """
    fingers = finger_grip_poses()

    def p(**kw):
        return _pose_with_fingers(fingers, **kw)

    return [
        # 0: входная стойка для плавного бленда без рывка плечами
        (0, 0.0, 2.0, 0.0, -0.035, 0.0, 0.0, p(
            Spine=(10, 0, 0), Chest=(6, 0, 0),
            Neck=(-5, 0, 0), Head=(-7, 0, 0),
            RightUpperLeg=(-20, -3, -2), RightLowerLeg=(36, 0, 0), RightFoot=(-14, 0, 0), RightToes=(6, 0, 0),
            LeftUpperLeg=(-18, 3, 2), LeftLowerLeg=(34, 0, 0), LeftFoot=(-12, 0, 0), LeftToes=(6, 0, 0),
            RightShoulder=(0, -6, 10), RightUpperArm=(10, -46, 36), RightLowerArm=(0, 0, 74), RightHand=(0, 0, 0),
            LeftShoulder=(0, 6, -10), LeftUpperArm=(10, 44, -40), LeftLowerArm=(0, 0, -78), LeftHand=(0, 0, 0),
        ), 0.0),
        # 3: плотный наземный присед и предзакрут плеч перед отталкиванием
        (3, 0.0, 6.0, -6.0, -0.125, 0.0, -0.02, p(
            Spine=(20, -2, 8), Chest=(14, -2, 8),
            Neck=(-8, 0, -6), Head=(-12, 0, -8),
            RightUpperLeg=(-44, -3, -2), RightLowerLeg=(82, 0, 0), RightFoot=(-32, 0, 0), RightToes=(10, 0, 0),
            LeftUpperLeg=(-42, 3, 2), LeftLowerLeg=(78, 0, 0), LeftFoot=(-30, 0, 0), LeftToes=(10, 0, 0),
            RightShoulder=(0, -8, 12), RightUpperArm=(12, -44, 38), RightLowerArm=(0, 0, 76),
            LeftShoulder=(0, 8, -12), LeftUpperArm=(12, 42, -40), LeftLowerArm=(0, 0, -78),
        ), 0.0),
        # 6: мощный выжим вверх с носков (toe-off) + начало скручивания (+10°)
        (6, 0.0, 24.0, 0.0, -0.02, 0.0, 0.01, p(
            Spine=(4, -2, 6), Chest=(2, -2, 6),
            Neck=(0, 0, -4), Head=(2, 0, -4),
            RightUpperLeg=(-10, -2, -2), RightLowerLeg=(12, 0, 0), RightFoot=(44, 0, 0), RightToes=(-26, 0, 0),
            LeftUpperLeg=(-10, 2, 2), LeftLowerLeg=(12, 0, 0), LeftFoot=(42, 0, 0), LeftToes=(-24, 0, 0),
            RightShoulder=(0, -10, 16), RightUpperArm=(18, -32, 46), RightLowerArm=(0, 0, 86),
            LeftShoulder=(0, 10, -16), LeftUpperArm=(18, 32, -46), LeftLowerArm=(0, 0, -86),
        ), 10.0),
        # 10: вход в винт (+62° скрутки) с собранным прямым корпусом
        (10, 0.0, 78.0, 0.0, 0.085, 0.0, 0.02, p(
            Spine=(4, 0, 4), Chest=(2, 0, 4),
            Neck=(4, 0, 0), Head=(6, 0, 0),
            RightUpperLeg=(4, -2, -2), RightLowerLeg=(14, 0, 0), RightFoot=(38, 0, 0), RightToes=(20, 0, 0),
            LeftUpperLeg=(-2, 2, 2), LeftLowerLeg=(14, 0, 0), LeftFoot=(38, 0, 0), LeftToes=(20, 0, 0),
            RightShoulder=(0, -12, 18), RightUpperArm=(22, -28, 48), RightLowerArm=(0, 0, 92),
            LeftShoulder=(0, 12, -18), LeftUpperArm=(22, 28, -48), LeftLowerArm=(0, 0, -92),
        ), 62.0),
        # 15: скоростная середина подъёма (132° сальто + 134° винт)
        (15, 0.0, 132.0, 0.0, 0.125, 0.0, 0.01, p(
            Spine=(6, 0, 4), Chest=(4, 0, 4),
            Neck=(6, 0, 0), Head=(8, 0, 0),
            RightUpperLeg=(0, -2, -2), RightLowerLeg=(16, 0, 0), RightFoot=(38, 0, 0), RightToes=(20, 0, 0),
            LeftUpperLeg=(-4, 2, 2), LeftLowerLeg=(16, 0, 0), LeftFoot=(38, 0, 0), LeftToes=(20, 0, 0),
            RightShoulder=(0, -12, 18), RightUpperArm=(22, -28, 48), RightLowerArm=(0, 0, 94),
            LeftShoulder=(0, 12, -18), LeftUpperArm=(22, 28, -48), LeftLowerArm=(0, 0, -94),
        ), 134.0),
        # 22: зенит переворота (192° вверх ногами + ~198° полувинт — фаза Barani в верхней точке)
        (22, 0.0, 192.0, 0.0, 0.135, 0.0, 0.0, p(
            Spine=(6, 0, 2), Chest=(4, 0, 2),
            Neck=(6, 0, 0), Head=(8, 0, 0),
            RightUpperLeg=(-4, -2, -2), RightLowerLeg=(18, 0, 0), RightFoot=(38, 0, 0), RightToes=(20, 0, 0),
            LeftUpperLeg=(-6, 2, 2), LeftLowerLeg=(16, 0, 0), LeftFoot=(38, 0, 0), LeftToes=(20, 0, 0),
            RightShoulder=(0, -12, 18), RightUpperArm=(22, -28, 48), RightLowerArm=(0, 0, 94),
            LeftShoulder=(0, 12, -18), LeftUpperArm=(22, 28, -48), LeftLowerArm=(0, 0, -94),
        ), 198.0),
        # 27: вторая половина винта на спуске (244° + 266°)
        (27, 0.0, 244.0, 0.0, 0.10, 0.0, -0.01, p(
            Spine=(8, 0, -2), Chest=(6, 0, -2),
            Neck=(4, 0, 0), Head=(6, 0, 0),
            RightUpperLeg=(-10, -2, -2), RightLowerLeg=(18, 0, 0), RightFoot=(34, 0, 0), RightToes=(16, 0, 0),
            LeftUpperLeg=(-8, 2, 2), LeftLowerLeg=(18, 0, 0), LeftFoot=(34, 0, 0), LeftToes=(16, 0, 0),
            RightShoulder=(0, -10, 16), RightUpperArm=(18, -32, 44), RightLowerArm=(0, 0, 88),
            LeftShoulder=(0, 10, -16), LeftUpperArm=(18, 32, -44), LeftLowerArm=(0, 0, -88),
        ), 266.0),
        # 33: докрутка в прицел (294° + 328°)
        (33, 0.0, 294.0, 0.0, 0.05, 0.0, -0.01, p(
            Spine=(12, 0, -2), Chest=(8, 0, -2),
            Neck=(0, 0, 0), Head=(2, 0, 0),
            RightUpperLeg=(-18, -3, -3), RightLowerLeg=(20, 0, 0), RightFoot=(28, 0, 0), RightToes=(12, 0, 0),
            LeftUpperLeg=(-14, 3, 3), LeftLowerLeg=(20, 0, 0), LeftFoot=(28, 0, 0), LeftToes=(12, 0, 0),
            RightShoulder=(0, -8, 12), RightUpperArm=(14, -40, 38), RightLowerArm=(0, 0, 80),
            LeftShoulder=(0, 8, -12), LeftUpperArm=(14, 40, -38), LeftLowerArm=(0, 0, -80),
        ), 328.0),
        # 38: завершение 360° винта на подходе к земле (336° + 356°)
        (38, 0.0, 336.0, 0.0, -0.01, 0.0, 0.0, p(
            Spine=(14, 0, 0), Chest=(8, 0, 0),
            Neck=(-6, 0, 0), Head=(-8, 0, 0),
            RightUpperLeg=(-22, -4, -3), RightLowerLeg=(26, 0, 0), RightFoot=(14, 0, 0), RightToes=(6, 0, 0),
            LeftUpperLeg=(-16, 4, 3), LeftLowerLeg=(24, 0, 0), LeftFoot=(18, 0, 0), LeftToes=(8, 0, 0),
            RightShoulder=(0, -6, 10), RightUpperArm=(12, -44, 36), RightLowerArm=(0, 0, 74),
            LeftShoulder=(0, 6, -10), LeftUpperArm=(12, 44, -36), LeftLowerArm=(0, 0, -74),
        ), 356.0),
    ] + front_landing_endframes(fingers, first_leg='Right', second_leg='Left', twist_deg=360.0)


def ordered_bones(arm_obj):
    return sorted(arm_obj.pose.bones, key=lambda pb: len(pb.bone.parent_recursive))


def apply_pose_frame(arm_obj, roll_deg: float, pitch_deg: float, yaw_deg: float,
                     hips_dz: float, hips_dx: float, hips_dy: float, pose_dict: dict, prev_quats: dict,
                     twist_deg: float = 0.0):
    for pb in arm_obj.pose.bones:
        pb.rotation_mode = 'QUATERNION'
        pb.rotation_quaternion = Quaternion((1, 0, 0, 0))
        pb.location = Vector((0, 0, 0))
        pb.scale = Vector((1, 1, 1))
    bpy.context.view_layer.update()

    # 1. Таз: сначала продольный винт вокруг собственной вертикали (twist_deg), затем наклон/переворот (tilt_rot) и крен (roll_rot),
    # чтобы сальто вперёд с винтом (Front Full) крутилось чисто вдоль продольной оси корпуса.
    hips = arm_obj.pose.bones['Hips']
    hips_head = hips.bone.head_local.copy()
    roll_rot = Matrix.Rotation(math.radians(roll_deg), 3, 'Y')
    tilt_rot = Euler((math.radians(pitch_deg), 0.0, math.radians(yaw_deg)), 'XYZ').to_matrix()
    twist_rot = Matrix.Rotation(math.radians(twist_deg), 3, 'Z')
    hips_frame = roll_rot @ tilt_rot @ twist_rot
    hips_world_rot = hips_frame.to_4x4()
    hips.matrix = (Matrix.Translation(hips_head + Vector((hips_dx, hips_dy, hips_dz)))
                   @ hips_world_rot
                   @ Matrix.Translation(-hips_head)
                   @ hips.bone.matrix_local)
    hips.scale = Vector((1, 1, 1))
    bpy.context.view_layer.update()

    # 2. Каждая кость вращается в анатомической системе своего родителя (накопленной от Hips),
    # чтобы колени, стопы, позвоночник и шея гнулись точно вдоль согнутых сегментов.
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
        world_turn = (parent_frame @ local_turn @ parent_frame.inverted()).to_4x4()
        head = pb.matrix.translation.copy()
        pb.matrix = Matrix.Translation(head) @ world_turn @ Matrix.Translation(-head) @ pb.matrix
        pb.scale = Vector((1, 1, 1))
        anim_frames[name] = parent_frame @ local_turn
        bpy.context.view_layer.update()

    # 3. Непрерывность знака кватернионов без перескока через антипод на 360° и защита от дрейфа scale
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
    for item in keyframes:
        animated_names.update(item[7].keys())

    for item in keyframes:
        frame, roll_deg, pitch_deg, yaw_deg, dz, dx, dy, pose = item[:8]
        twist_deg = item[8] if len(item) > 8 else 0.0
        bpy.context.scene.frame_set(frame)
        apply_pose_frame(arm_obj, roll_deg, pitch_deg, yaw_deg, dz, dx, dy, pose, prev_quats, twist_deg=twist_deg)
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


def log_clock_angles(arm_obj, action, side: int, end_frame: int):
    """Печатает реальную эволюцию углов ног «как стрелок часов» для проверки динамики раскрытия и догона."""
    arm_obj.animation_data.action = action
    scene = bpy.context.scene
    lead_name = 'Left' if side > 0 else 'Right'
    trail_name = 'Right' if side > 0 else 'Left'
    prev_t = None
    prev_l = None
    print(f'[ClockCheck] {action.name}:')
    for f in range(0, end_frame + 1, 2):
        scene.frame_set(f)
        bpy.context.view_layer.update()
        def leg_vec(prefix):
            h = arm_obj.pose.bones[f'{prefix}UpperLeg'].head
            ft = arm_obj.pose.bones[f'{prefix}Foot'].head
            return (ft - h)
        vt = leg_vec(trail_name)
        vl = leg_vec(lead_name)
        def clock_deg(v, prev):
            a = math.degrees(math.atan2(-side * v.x, -v.z))
            if a < -30.0:
                a += 360.0
            if prev is not None:
                while a - prev < -180.0:
                    a += 360.0
                while a - prev > 180.0:
                    a -= 360.0
            return a
        at = clock_deg(vt, prev_t)
        al = clock_deg(vl, prev_l)
        prev_t, prev_l = at, al
        thigh_angle = math.degrees(vt.normalized().angle(vl.normalized()))
        foot_dist = (arm_obj.pose.bones[f'{trail_name}Foot'].head - arm_obj.pose.bones[f'{lead_name}Foot'].head).length
        print(f'  f{f:02d}: trail={at:6.1f}d  lead={al:6.1f}d  clockGap={at - al:5.1f}d  angle3D={thigh_angle:5.1f}d  footDist={foot_dist:.3f}m')
    if end_frame % 2 != 0:
        scene.frame_set(end_frame)


def log_backflip_angles(arm_obj, action, end_frame: int):
    """Печатает реальную траекторию таза и угол в коленях для BackFlip (подтверждает отсутствие группировки)."""
    arm_obj.animation_data.action = action
    scene = bpy.context.scene
    print(f'[BackFlipCheck] {action.name}:')
    for f in range(0, end_frame + 1, 2):
        scene.frame_set(f)
        bpy.context.view_layer.update()
        hips_up = (arm_obj.pose.bones['Chest'].head - arm_obj.pose.bones['Hips'].head).normalized()
        pitch = math.degrees(math.atan2(hips_up.y, hips_up.z))
        r_thigh = (arm_obj.pose.bones['RightLowerLeg'].head - arm_obj.pose.bones['RightUpperLeg'].head).normalized()
        r_shin = (arm_obj.pose.bones['RightFoot'].head - arm_obj.pose.bones['RightLowerLeg'].head).normalized()
        l_thigh = (arm_obj.pose.bones['LeftLowerLeg'].head - arm_obj.pose.bones['LeftUpperLeg'].head).normalized()
        l_shin = (arm_obj.pose.bones['LeftFoot'].head - arm_obj.pose.bones['LeftLowerLeg'].head).normalized()
        r_knee = math.degrees(r_thigh.angle(r_shin))
        l_knee = math.degrees(l_thigh.angle(l_shin))
        print(f'  f{f:02d}: torsoBackPitch={pitch:6.1f}d  rKnee={r_knee:4.1f}d  lKnee={l_knee:4.1f}d')
    if end_frame % 2 != 0:
        scene.frame_set(end_frame)


def log_frontflip_angles(arm_obj, action, end_frame: int):
    """Печатает траекторию таза/груди, скрутку (twist), сгиб колен и разножку бёдер для контроля 3 передних сальто."""
    arm_obj.animation_data.action = action
    scene = bpy.context.scene
    print(f'[FrontFlipCheck] {action.name}:')
    for f in range(0, end_frame + 1, 2):
        scene.frame_set(f)
        bpy.context.view_layer.update()
        hips_up = (arm_obj.pose.bones['Chest'].head - arm_obj.pose.bones['Hips'].head).normalized()
        pitch = math.degrees(math.atan2(-hips_up.y, hips_up.z))
        chest_right = (arm_obj.pose.bones['RightUpperArm'].head - arm_obj.pose.bones['LeftUpperArm'].head).normalized()
        torso_fwd = hips_up.cross(chest_right).normalized()
        twist_yaw = math.degrees(math.atan2(-torso_fwd.x, -torso_fwd.y))
        r_thigh = (arm_obj.pose.bones['RightLowerLeg'].head - arm_obj.pose.bones['RightUpperLeg'].head).normalized()
        r_shin = (arm_obj.pose.bones['RightFoot'].head - arm_obj.pose.bones['RightLowerLeg'].head).normalized()
        l_thigh = (arm_obj.pose.bones['LeftLowerLeg'].head - arm_obj.pose.bones['LeftUpperLeg'].head).normalized()
        l_shin = (arm_obj.pose.bones['LeftFoot'].head - arm_obj.pose.bones['LeftLowerLeg'].head).normalized()
        r_knee = math.degrees(r_thigh.angle(r_shin))
        l_knee = math.degrees(l_thigh.angle(l_shin))
        split_deg = math.degrees(r_thigh.angle(l_thigh))
        print(f'  f{f:02d}: frontPitch={pitch:6.1f}d  twistYaw={twist_yaw:6.1f}d  rKnee={r_knee:4.1f}d  lKnee={l_knee:4.1f}d  split={split_deg:5.1f}d')
    if end_frame % 2 != 0:
        scene.frame_set(end_frame)


def log_takeoff_check(arm_obj, action, rest_floor_z: float):
    """Проверяет наземный присед (f03), высоту стоп от пола и выжим таза вверх к toe-off (f06)."""
    arm_obj.animation_data.action = action
    scene = bpy.context.scene
    print(f'[TakeoffCheck] {action.name}:')
    for f in range(0, 11):
        scene.frame_set(f)
        bpy.context.view_layer.update()
        hips_z = arm_obj.pose.bones['Hips'].head.z
        min_foot = min(arm_obj.pose.bones[b].head.z for b in ('LeftFoot', 'RightFoot', 'LeftToes', 'RightToes')) - rest_floor_z
        hips_up = (arm_obj.pose.bones['Chest'].head - arm_obj.pose.bones['Hips'].head).normalized()
        roll = math.degrees(math.atan2(-hips_up.x, hips_up.z))
        pitch = math.degrees(math.atan2(-hips_up.y, hips_up.z))
        print(f'  f{f:02d}: hipsZ={hips_z:.3f}m  minFootRel={min_foot:+.3f}m  roll={roll:+5.1f}d  pitch={pitch:+5.1f}d')


def render_preview(arm_obj, action, frames, ortho_scale=2.0):
    os.makedirs(PREVIEW_DIR, exist_ok=True)
    arm_obj.animation_data.action = action
    scene = bpy.context.scene
    scene.render.engine = 'BLENDER_WORKBENCH'
    scene.display.shading.light = 'STUDIO'
    scene.display.shading.color_type = 'MATERIAL'
    scene.render.resolution_x = 560
    scene.render.resolution_y = 560
    scene.render.image_settings.file_format = 'PNG'
    world = bpy.data.worlds.new('FlipPreviewWorld')
    world.color = (0.18, 0.21, 0.24)
    scene.world = world

    cam_data = bpy.data.cameras.new('FlipPreviewCam')
    cam = bpy.data.objects.new('FlipPreviewCam', cam_data)
    scene.collection.objects.link(cam)
    scene.camera = cam
    cam_data.type = 'ORTHO'
    cam_data.ortho_scale = ortho_scale

    center = Vector((0.0, 0.0, 0.58))
    detail_frames = set(frames[1::2]) | {frames[3], frames[4]}
    for frame in frames:
        scene.frame_set(frame)
        # Вид сзади и чуть сверху — именно так силуэт видит игровая камера
        cam.location = center + Vector((0.45, 4.0, 0.75))
        cam.rotation_euler = (center - cam.location).to_track_quat('-Z', 'Y').to_euler()
        scene.render.filepath = os.path.join(PREVIEW_DIR, f'{action.name}_f{frame:02d}_rear.png')
        bpy.ops.render.render(write_still=True)

        if frame in detail_frames:
            cam.location = center + Vector((0.0, -4.0, 0.25))
            cam.rotation_euler = (center - cam.location).to_track_quat('-Z', 'Y').to_euler()
            scene.render.filepath = os.path.join(PREVIEW_DIR, f'{action.name}_f{frame:02d}_front.png')
            bpy.ops.render.render(write_still=True)
            cam.location = center + Vector((4.0, 0.0, 0.15))
            cam.rotation_euler = (center - cam.location).to_track_quat('-Z', 'Y').to_euler()
            scene.render.filepath = os.path.join(PREVIEW_DIR, f'{action.name}_f{frame:02d}_side.png')
            bpy.ops.render.render(write_still=True)

    bpy.data.objects.remove(cam)
    bpy.data.cameras.remove(cam_data)
    bpy.data.worlds.remove(world)


def export_clip(arm_obj, action, end_frame: int, out_path: str):
    bpy.context.scene.frame_start = 0
    bpy.context.scene.frame_end = end_frame
    arm_obj.animation_data.action = action
    bpy.ops.object.select_all(action='DESELECT')
    arm_obj.select_set(True)
    # Включаем привязанный меш, чтобы Blender FBX-экспортер записал блок BindPose (чистая T-поза для Unity Humanoid)
    # и не принимал последний кадр клипа за исходное положение костей.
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
    print(f'[SideFlip] exported {out_path}')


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
    scene.frame_end = TOTAL_AERIAL_FRAMES

    left_action = create_action(arm_obj, 'SideFlipLeft', build_keyframes(+1))
    right_action = create_action(arm_obj, 'SideFlipRight', build_keyframes(-1))
    aerial_left_action = create_action(arm_obj, 'AerialFlipLeft', build_aerial_keyframes(+1))
    aerial_right_action = create_action(arm_obj, 'AerialFlipRight', build_aerial_keyframes(-1))
    back_action = create_action(arm_obj, 'BackFlip', build_backflip_keyframes())
    front_layout_action = create_action(arm_obj, 'FrontFlipLayout', build_front_layout_keyframes())
    front_scissor_action = create_action(arm_obj, 'FrontFlipScissor', build_front_scissor_keyframes())
    front_twist_action = create_action(arm_obj, 'FrontFlipTwist', build_front_twist_keyframes())

    if args.preview or args.preview_front:
        bpy.context.scene.frame_set(0)
        rest_floor_z = min(arm_obj.pose.bones[b].head.z for b in ('LeftToes', 'RightToes'))
        for act in (left_action, aerial_left_action, back_action, front_layout_action, front_scissor_action, front_twist_action):
            log_takeoff_check(arm_obj, act, rest_floor_z)
        log_frontflip_angles(arm_obj, front_layout_action, TOTAL_FRONT_FRAMES)
        log_frontflip_angles(arm_obj, front_scissor_action, TOTAL_FRONT_FRAMES)
        log_frontflip_angles(arm_obj, front_twist_action, TOTAL_FRONT_FRAMES)
        render_preview(arm_obj, front_layout_action, (0, 3, 6, 11, 16, 22, 27, 33, 38, 43, 46, 48), ortho_scale=2.3)
        render_preview(arm_obj, front_scissor_action, (0, 3, 6, 11, 16, 22, 27, 33, 38, 43, 46, 48), ortho_scale=2.3)
        render_preview(arm_obj, front_twist_action, (0, 3, 6, 10, 15, 22, 27, 33, 38, 43, 46, 48), ortho_scale=2.3)

    if args.preview:
        log_clock_angles(arm_obj, aerial_left_action, +1, TOTAL_AERIAL_FRAMES)
        log_backflip_angles(arm_obj, back_action, TOTAL_BACK_FRAMES)
        render_preview(arm_obj, left_action, (0, 3, 6, 11, 16, 22, 28, 34, 39, 44), ortho_scale=2.0)
        render_preview(arm_obj, aerial_left_action, (0, 3, 6, 11, 16, 20, 24, 29, 34, 39, 43, 48), ortho_scale=2.5)
        render_preview(arm_obj, back_action, (0, 3, 6, 10, 15, 21, 26, 31, 37, 43, 46, 48), ortho_scale=2.3)

    export_clip(arm_obj, left_action, TOTAL_FRAMES, os.path.join(OUT_DIR, 'SideFlipLeft.fbx'))
    export_clip(arm_obj, right_action, TOTAL_FRAMES, os.path.join(OUT_DIR, 'SideFlipRight.fbx'))
    export_clip(arm_obj, aerial_left_action, TOTAL_AERIAL_FRAMES, os.path.join(OUT_DIR, 'AerialFlipLeft.fbx'))
    export_clip(arm_obj, aerial_right_action, TOTAL_AERIAL_FRAMES, os.path.join(OUT_DIR, 'AerialFlipRight.fbx'))
    export_clip(arm_obj, back_action, TOTAL_BACK_FRAMES, os.path.join(OUT_DIR, 'BackFlip.fbx'))
    export_clip(arm_obj, front_layout_action, TOTAL_FRONT_FRAMES, os.path.join(OUT_DIR, 'FrontFlipLayout.fbx'))
    export_clip(arm_obj, front_scissor_action, TOTAL_FRONT_FRAMES, os.path.join(OUT_DIR, 'FrontFlipScissor.fbx'))
    export_clip(arm_obj, front_twist_action, TOTAL_FRONT_FRAMES, os.path.join(OUT_DIR, 'FrontFlipTwist.fbx'))


if __name__ == '__main__':
    main()
