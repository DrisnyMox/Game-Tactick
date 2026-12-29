# Лицо игрока

Скрипты готовят данные и картинки лица для модели `Assets/Models/20261121003938_8b8745d5.fbx`. Сам FBX не меняется.
Запуск из корня проекта, Blender 5.2 (путь к `blender.exe` на каждом ПК — в [AGENTS.md](../../../AGENTS.md#пути-на-разных-пк)):

```
blender.exe --background --factory-startup --python Tools/Blender/face/layout.py
blender.exe --background --factory-startup --python Tools/Blender/face/paint.py
blender.exe --background --factory-startup --python Tools/Blender/face/brows_eyes_lashes.py
blender.exe --background --factory-startup --python Tools/Blender/face/export.py
```

| Скрипт | Что делает |
|---|---|
| `face_mesh.py` | общая часть: голова без старых глаз, новые глаза и ресницы, формы лица и мимики (словарь `S`) |
| `layout.py` | развёртка лица, карта положений точек в `Temp/Face` |
| `paint.py` | `Face.png`, `Face_normal.png`, `Face_mask.png` |
| `brows_eyes_lashes.py` | `Brows.png`, `Eye.png`, `Lashes.png` |
| `export.py` | `FaceData.json` |
| `preview.py` | раскадровка форм без Unity |

После правки форм хватает `export.py`, после правки кожи — `paint.py`. Потом в Unity: `Tools/Unity/SetupGear.cs`
(номера вершин в масках снаряжения), затем `Tools/Unity/SetupFace.cs` и `Tools/Unity/SetupHair.cs`.

Новая форма: добавить её в `S`, а имя — в конец `FaceShape` или `FaceExpression`.
