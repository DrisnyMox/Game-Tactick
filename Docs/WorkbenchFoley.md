# Звуки верстака

Клипы `Assets/Audio/Generated/Workbench*.wav` собраны из живых записей, синтеза тонов в них нет. Собирает их
`Tools/Audio/build_workbench_sounds.py` (Python из Blender), в сцену `Base` ставит `Tools/Unity/SetupWorkbenchAudio.cs`,
играет `WorkbenchAudio` на `BaseHub`.

## Что слышно

| Действие | Клип | Из чего |
|---|---|---|
| Изготовление вещи | `WorkbenchCraft_1..3` | инструмент из ящика, щелчки гаечного ключа, удар молота по наковальне, отдача доски |
| Изготовление припасов | `WorkbenchSupply_1..2` | ключ и детали, которые ложатся в ящик, без молота |
| Вещь готова | `WorkbenchReady` | тибетский колокольчик |
| Фиолетовая и оранжевая вещь | `WorkbenchRare` | два звона, второй выше |
| Новый уровень комплекта | `WorkbenchLevelUp` | три восходящих звона, звучит вместо звона вещи |
| Кнопки и отказ | `TraderSelect`, `TraderError` | общие для окон базы |

## Исходные записи

Лежат в `Tools/Audio/Workbench` (OGG с Freesound, [CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/)).

| Запись | Автор |
|---|---|
| [Anvil Strikes_5](https://freesound.org/people/alan3809/sounds/103071/) | alan3809 |
| [Fumbling around in toolbox](https://freesound.org/people/GreekIrish/sounds/265311/) | GreekIrish |
| [wrench 02](https://freesound.org/people/Anthousai/sounds/399011/) | Anthousai |
| [Bright Tibetan Bell Ding B Note](https://freesound.org/people/steaq/sounds/346328/) | steaq |
| [Small Bell #2](https://freesound.org/people/steffcaffrey/sounds/452379/) | steffcaffrey |

Отдача доски — `Assets/Audio/Footsteps/Wood_01.wav`. `Small Bell #2` почти чистый тон и в одиночку похож
на электронный сигнал, поэтому он только тихий призвук. Наковальня понижена, чтобы её обертон совпал с обертоном колокольчика.
