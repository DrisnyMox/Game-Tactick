# Звуки шагов и приземления по материалам блоков

Мастер-клипы в [Assets/Audio/Footsteps/](../Assets/Audio/Footsteps) нарезаны из записей CC0 (Freesound), приведены к формату моно 48 кГц 16-bit PCM, выровнены по воспринимаемой громкости (около `-16.5..-17.2 dBFS` для шагов и `-13.5..-14.0 dBFS` для тяжёлых приземлений), очищены фильтром верхних частот от инфразвукового гула и шума комнаты (для студийных/уличных записей), обрезаны к точному началу удара стопы (`~2 мс`) и сглажены плавным затуханием в ноль на хвосте.

В каждом из 13 наборов поверхностей по 6 разных дублей (`_01.._06`). `FootstepBank` исключает повтор последнего и (при наличии 4+ вариантов) предпоследнего дубля, а `CharacterFootsteps` дополнительно варьирует высоту тона и громкость от шага к шагу.

## Поверхности и источники (CC0)

| Набор клипов | Поверхность | Исходные записи (`Assets/_FoleyRawTemp/`) |
|---|---|---|
| `Earth_01..06` | Земля, грязь (`Dirt`, `HitSurface.Soft`) | `dirt_gritty_nox_530384` (Nox_Sound) |
| `Foliage_01..06` | Листва и кусты (`Leaves`, `LeavesAlt`) | `foliage_leaves_splice_218305` |
| `Grass_01..06` | Трава и дёрн (`Grass`) | `grass_nox_556042` (Nox_Sound) |
| `Masonry_01..06` | Кирпич, бетон, плитка, пол (`Wall`, `Marker`) | `masonry_concrete_kinoton_546827` (Kinoton) |
| `Metal_01..06` | Сталь и металл (`Metal`, `TeamOne*`, `TeamTwo*`) | `metal_ienba_834029` (ienba) |
| `Ore_01..06` | Руда и щебень (`GoldOre`, `IronOre`) | `ore_gravel_nox_556002` (Nox_Sound) |
| `Rust_01..06` | Ржавые конструкции (`Rust`) | `rust_stairs_kyles_451864`, `rust_grate_oilcan_786977` |
| `Sand_01..06` | Песок и берег (`Sand`, `BaseSand`) | `sand_wet_nox_564893` (Nox_Sound) |
| `Snow_01..06` | Снег и наст (`Snow`) | `snow_nox_613849` (Nox_Sound) |
| `Stone_01..06` | Камень и скала (`Stone`, `Bedrock`) | `stone_walk_nox_558472` (Nox_Sound) |
| `Tech_01..06` | Композитные / техно-блоки (`Tech`) | `tech_plastic_pappa_529343` |
| `Water_01..06` | Мелководье и лужи (`Water`) | `water_stomps_chris_861370`, `water_puddle_patchy_531566` |
| `Wood_01..06` | Дерево, доски, причал (`Wood`, `BaseWood`, `BaseDarkWood`) | `wood_planks_alec_463670`, `wood_walk_nox_543685` |
| `Land_Hard_01..03` | Приземление на твёрдые блоки (`Stone`, `Masonry`, `Ore`) | `stone_jump_nox_558477` (Nox_Sound) |
| `Land_Soft_01..03` | Приземление на мягкий грунт (`Earth`, `Sand`) | `sand_heavy_543699` |
| `Land_Water_01..03` | Прыжок в лужу и на мелководье до 0,35 м (`Water`) | `water_stomps_chris_861370` |
| `Plunge_Water_01..04` | Прыжок в воду глубже 0,35 м, падение тел и стволов | [434978](https://freesound.org/people/felix.blume/sounds/434978/) (felix.blume), [482952](https://freesound.org/people/genel/sounds/482952/) (genel), [280220](https://freesound.org/people/yurkobb/sounds/280220/) и [280219](https://freesound.org/people/yurkobb/sounds/280219/) (yurkobb) |

## Прыжок в воду

`Plunge_Water` — удар, уход под воду и опадающие брызги, 1,3–1,5 с. Режет [BuildWaterPlunge.cs](../Tools/Unity/BuildWaterPlunge.cs), клипы лежат в префабе `WaterFx`. Звук запускает `WaterWader`, когда ноги коснулись воды, а не дна; чем быстрее падение, тем громче и ниже. Играет источник `WaterFx`, а не шагов: у шагов два голоса, и второй шаг оборвал бы всплеск.

## Подключение

Банки и 3D-настройки хранятся в [Assets/Settings/GameAudioSettings.asset](../Assets/Settings/GameAudioSettings.asset). Компонент [CharacterFootsteps.cs](../Assets/Characters/Survivor/Scripts/CharacterFootsteps.cs) подключён к префабу [PlayerSurvivor.prefab](../Assets/Characters/Survivor/PlayerSurvivor.prefab) и наследуется вариантом игрока и ботами; при необходимости всё пересобирается скриптом [SetupFootsteps.cs](../Tools/Unity/SetupFootsteps.cs).
