# AtlantisPants — передача (29.11.2026)

Проект: `E:\LAB\W10\Game Tactick`, ветка `refactor/code-structure`. Перед работой прочитать `CLAUDE.md` и `Docs/Gear.md`
(«Что вышло с `AtlantisPants`», «Что вышло с `ClothBoots`», «Ошибки, на которые уже наступили»).

## Состояние

- Штаны подогнал пользователь в 3ds Max: `AtlantisPants_on_body.fbx` в корне проекта (не в git). Ставит их
  `Tools/Blender/place_pants_fitted.py --src AtlantisPants_on_body.fbx --out Assets/Models/Gear/AtlantisPants.fbx`.
  `place_pants.py --part atlantis` больше не запускать: затрёт правку.
- Поставлено в Unity (`SetupGear.cs`). Пользователь оставил 22 вершины кромок лент в коже (до 2,6 мм, снаружи не видно).
- `ClothBoots`: голенище отходит над `AtlantisPants` (`place_gear.py`, `over_pants`), поставлено.

## Не закоммичено

`place_pants.py`, `place_pants_fitted.py`, `place_gear.py`, `AtlantisPants.fbx`, `ClothBoots.fbx`, `Docs/Gear.md`, `CLAUDE.md`.
Коммитить только по просьбе пользователя.
