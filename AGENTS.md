# AGENTS.md

Устройство игры, сцены, управление и направление — в [README.md](README.md). Здесь только то, чего не видно сразу из кода.

## Карта

Стартовая сцена — `Base` (первая в Build Settings), дальше `Raid`. `SampleScene` — бой 5 на 5 на арене: в сборку не входит, из игры не открывается, нужна пробам и сборке сцен.

- **Цикл «база → вылазка → база»** — `Assets/Loop/Scripts`.
  - `BaseHub` + `BaseStation` открывают окна базы по E. Склад — `StashWindow`, торговец — `TraderWindow`, выбор района — `RaidMapScreen`. Все строят Canvas кодом через `BaseScreenUI`.
  - Верстак — `WorkbenchScreen`. `Tools/Unity/SetupWorkbench.cs` после `SetupEquipment.cs` настраивает Canvas, иконки и связи в Base. Разметку при первом открытии строит `WorkbenchScreen.Layout.cs`. Правила крафта и опыта — `Crafting`, рецепты — `GearRecipe.All` и `Recipe.All`. [Карта кода и проверки](Docs/Devlog.md#окно-верстака).
  - Звуки верстака — `WorkbenchAudio` на `BaseHub`, клипы собирает `Tools/Audio/build_workbench_sounds.py`, ставит `Tools/Unity/SetupWorkbenchAudio.cs` ([состав и источники](Docs/WorkbenchFoley.md)). Только живые записи: синтезированных «пищалок» в игре не хотим.
  - `RaidDirector`: правила вылазки (старт, рейдеры, эвакуация, глубокая вода). HUD рисует `RaidHud` (IMGUI, подложки — `LoopGui.Strip`), итог эвакуации и поражения — `RaidResultWindow`, места добычи рейдеров — `RaidGatherSpots`, карман — `ProtectedPocket`.
  - `Profile`: сохранение в PlayerPrefs (JSON), итог вылазки `Profile.LastRaid`. Предметы — `ItemId`, `Items`, `ItemCounts`, `Recipe`, `Trader`. Имена сцен — `SceneNames`.
  - `Backpack`, `Pickup`, `ExtractionZone`, `Noise`, `LoopGui`.
  - Снаряжение: части — `GearPiece` в `Profile.gear`, свойства — `Gear`, модели — `GearKind` (номера в сохранениях), слоты — `GearSlot`, цвет качества — `GearQuality` (номера в сохранениях), комплекты — `GearSet` (номера в сохранениях, опыт — `Profile.setXp`), бесплатный серый базовый набор, который не теряется, — `Gear.IsFree`, рецепты верстака — `GearRecipe`. Ствол — тоже часть снаряжения, слот `Weapon` (`Gear.IsWeapon`): `Gear.Dress` даёт его в руки, бесплатный — `ScrapRifle`; рейдерам ствол выдаёт `RaidDirector`. Цвет качества на игроке красит шейдер `Game Tactick/Gear` (`Assets/Models/Gear/Shaders`) по маске из `Tools/Blender/quality_mask.py`, иконки — по одной на часть и цвет. Окно на базе (I) — `EquipmentScreen` с `GearSlotView`, `GearCardView` и игроком `OutfitPreview`: CinemachineCamera «Outfit Camera» (облёт от камеры игры к лицу и обратно делает сам `OutfitPreview`, у Cinemachine переход мгновенный), игрок на время окна на слое `Preview` (7), его рисует Overlay-камера из стека Main Camera поверх фона «Equipment Backdrop Canvas» (Screen Space - Camera). Собирает `Tools/Unity/SetupEquipment.cs`, проверка — `ProbeEquipment.cs` и `ProbeEquipmentBlend.cs` (облёт).
- **Персонаж** — `Assets/Characters/Survivor/Scripts`, поверх `ThirdPersonController` из Starter Assets.
  - `SurvivorShooter`: стрельба, прицел, отдача. HUD игрока — `ShooterHud`, кисти на рукояти и цевье — `TwoBoneIK` (точки `rightHandIK` и `leftHandIK` на винтовке считает `SetupScrapRifle.cs`). Камера у стены за спиной — `TightCamera`: уводит камеру за плечо (`ThirdPersonController.CameraRotated`, сразу после поворота камеры), а если и там тесно, скрывает модель, оставляя тень. Проверка — `ProbeCameraWall.cs`.
  - `CharacterHealth`: здоровье, команда, рэгдолл, события `Died` и `Killed`, сбит с ног взрывом (`KnockedDown`) и подъём (`RagdollGetUp`); удары костей о блоки — `RagdollImpact` (вешается в `Awake`). `ShooterBot`: бот и рейдер. `ShooterWeapon`: свойства ствола (магазин, темп, урон и спад с дальностью, отдача, ход, дистанции бота), точки и эффекты выстрела, цвет качества (`Paint`). Все стволы — `SurvivorShooter.arsenal` (висят в кисти, включён один, `SetWeapon` по имени префаба), префабы — `Assets/Weapons/ScrapRifle.prefab`, `NomadCarbine.prefab` (`SetupNomadCarbine.cs`) и гранатомёт `SunLauncher.prefab` (`SetupSunLauncher.cs`), снимки — `ProbeWeaponShots.cs`. Гранатомёт стреляет снарядом (`ShooterWeapon.projectile` — `SunLauncherShell.prefab`, `Grenade` со взрывом от удара), дугу к точке прицела считает `Ballistics`.
  - `GrenadeThrower`: бросок (игрок и `ShooterBot.TryGrenade`), запас — `Backpack` или без счёта. `Grenade`: полёт и взрыв (`VoxelArena.Explode`, `CharacterHealth.OnBlast`), у снаряда гранатомёта — от удара (`explodeOnImpact`). Префаб — `SetupGrenade.cs`.
- **Арена** — `Assets/VoxelArena/Scripts`.
  - `VoxelArena` (partial): `VoxelArena.cs` — состояние и API вокселей, `.Generation.cs` — генерация, `.Meshing.cs` — меши и коллайдеры чанков.
  - Раскладка: `ArenaLayoutGenerator` (partial, шаги Burst-джобы `BuildLayoutJob` по файлам) для арены и `IslandLayout` для острова. Обе выдают `ArenaLayout`.
  - `ArenaDecorator`: постройки и деревья в вокселях. Листья должны касаться ствола или земли гранью, иначе не падают вместе с деревом: пальма соединяет клетки листа ступенькой (`Step`), висящие листья тропических деревьев убирает `PruneLeaves`. Листья разных деревьев не касаются друг друга и чужого ствола, иначе срезанное дерево висит на соседнем: `Writer.BeginTree` и `Writer.SeparateTree`. Проверка — `ProbeTreeConnectivity.cs` (и густая роща).
  - Вода — шейдер `VoxelWater`. Глубину сцены и кадр он не читает (в качестве Mobile, то есть в WebGL, их нет): глубину и берег берёт из `WaterMap`, её строит генерация. У каждого региона вылазки свой материал-вариант `VoxelWater.mat` (`VoxelArena.biomeWaters`), шейдер один. Ассеты и материалы — `SetupWater.cs`, проверка — `ProbeWaterShots.cs` и `ProbeWaterShader.cs` (компиляция под GLES 3.0). Уровень воды качать только целиком: у склеенных граней от волны вершин появятся щели.
  - Всплески — `WaterFx` (partial, `Scripts/Water`), один на сцену, `WaterFx.Current` пуст, если воды нет. Коллайдера у воды нет, поверхность он берёт из `WaterMap`. Рецепты: `Bullet`, `Impact`, `Wake`, `Step`, `Blast`, `Rain`. Тело следит за водой через `WaterContact` (граната, `VoxelFragment`, кости рэгдолла), ноги ведёт `WaterWader`, его вешает `CharacterHealth`. Новому телу в воде нужен свой `WaterContact`, а не новая система частиц: все всплески рисуют пять общих. Что гаснет при взрыве под водой, перечислено в `Grenade.dryParticles`. Префаб и материалы — `SetupWaterFx.cs`, готовые материалы он не перезаписывает. Как должно выглядеть: шаг — брызги цвета воды вместе с белой пеной (гребни струй, часть капель, пятно у ноги) и круги, ни то ни другое не убирать; важны правдоподобие и красота, а не точный реализм; пуля и взрыв — белый столб. Цвет задаёт параметр `foam` у `Crown`, `Sheet`, `Drops`: 1 — белое, 0 — цвет воды. Раскадровки и цена — `ProbeWaterFx.cs` в Play `Raid`; шаги принимать по кадрам с камеры игрока (`play`, `stroll`), а не сбоку.
  - `VoxelFragment`: сильный удар обломка сминает листья у места удара, у себя и у листвы карты (`VoxelArena.CrushLeaves`), радиус растёт со скоростью удара (настройки листвы у `VoxelArena`). Проверка — `ProbeLeafCrush.cs`. Звук удара ствола о землю и листвы при падении дерева (`VoxelFragment.PlayImpact`, `VoxelArena.TryPlayFragmentImpact`, осыпь — `VoxelDebris`) проверяет `ProbeTreeFallAudio.cs` в Play `Raid`: пишет каждый удар ствола и звук листвы (`VoxelArena.TimberAudioLog`). `ArenaNavMesh`: NavMesh по чанкам. Джобы мешей — в `Jobs/`.
- **Бюджет кадра** — `Assets/Scripts/FrameBudget.cs`, `FrameWork.cs`: тяжёлые вычисления идут пачками по кадрам, список работ и правила пачки — в README. Новую тяжёлую работу ставить туда, а не в `Update` или `LateUpdate`. Замер — `ProbeFrameBudget.cs` (ищет вставку `RenderEndHook` по имени).
- **UI** — `Assets/Scripts/UI`: `ArenaLoadingScreen`, `SettingsMenu` (Esc), `FpsCounter`. Первые два в `Awake` перестраивают вид методом `Build()` поверх объектов, которые создали `SetupLoadingScreen.cs` и `SetupSettingsMenu.cs`: он ищет их по именам, имена менять в обоих местах.

## Связи из инспектора и настроек

- Игрок в сценах — вариант `PlayerSurvivor8b8745d5` (другая модель), боты и рейдеры — `PlayerSurvivor`. Компоненты правятся в `PlayerSurvivor`, вариант их наследует; кости, меш, аватар, рэгдолл и `weaponLocalPosition`/`weaponLocalEuler` у варианта свои (`SetupPlayerModel.cs`), одни на все стволы: рукояти стволов в префабах на одной линии. Пробы ищут игрока по имени `PlayerSurvivor`, это имя объекта в сцене.
- Снаряжение на игроке: каждая часть (`Assets/Models/Gear`) — дочерний `SkinnedMeshRenderer` варианта, последним среди детей: `SetupPlayerModel.cs` берёт тело как первый `SkinnedMeshRenderer`. `WornGear` прячет треугольник тела, если все его вершины под надетыми частями вместе (маски частей — вершины тела). Ставит части `Tools/Unity/SetupGear.cs`.
- Кожу в игре считают 2 кости на вершину: качество Mobile (Editor и WebGL) — `skinWeights` 2. Подгонка и замер снаряжения в Blender повторяют это (`gear_poses.SKIN_BONES`).
- `PlayerInput` на `PlayerSurvivor` работает в режиме Send Messages. Он вызывает по имени `OnAim`, `OnFire`, `OnReload` у `SurvivorShooter`, `OnGrenade` у `GrenadeThrower` и `OnMove`, `OnLook` и другие у `StarterAssetsInputs`. Эти методы не переименовывать. Записи `InputMove`/`InputLook` в Action Events префаба — старые, в режиме Send Messages не работают.
- События анимаций `OnFootstep` и `OnLand` в клипах Starter Assets обрабатывает `CharacterFootsteps` (клипы `ThirdPersonController` очищены; при `Aim Strafe` шаг отслеживается по костям стоп).
- `followCamera` у `SurvivorShooter` игрока обязателен и задаётся в каждой сцене (в префабе пусто), иначе `NullReferenceException` в `Awake`.
- Порядок выполнения задан атрибутами, в Project Settings ничего нет: `ShooterBot` −50 (ввод бота раньше), `SurvivorShooter` 100 (после `ThirdPersonController`).
- Слои: `Hitbox` (6) — кости рэгдолла, чтобы проверка земли не находила свои ступни. Матрица столкновений — всё со всем. `RaidDirector.Ground` бьёт лучом по маске `1` (Default — арена).
- Теги: `CinemachineTarget` и `Weapon` — из Starter Assets.
- Enter Play Mode без перезагрузки домена: статические поля и события сбрасывает `ResetStatics` с `[RuntimeInitializeOnLoadMethod]`. Новой статике нужен такой же сброс.

## Скрипты Tools/Unity

Лежат вне `Assets`. Собирают сцены (`Setup*`) и проверяют игру (`Probe*`). Компилируются отдельно при запуске через `unity command run_script`, поэтому ошибки в них сборка проекта не показывает.

- Многие пробы читают закрытые поля и методы через рефлексию по имени: `ShooterHud.markerStart`, `KillFeed.lines`, `ArenaNavMesh.seamLinks`, `RaidDirector.ReturnToBase`, `Profile.data` и другие. Перед переименованием ищи имя и в `Tools/Unity`.
- `Setup*` пишут сериализуемые поля через `SerializedObject.FindProperty("имя")`.
- Генератор карты сверяется `ProbeLayoutHash.cs`: хэши для сидов 1, 2, 3, 42 не должны меняться от правок без изменения карты.

## Проверка после правки кода

Нужен открытый Unity Editor с этим проектом. Запуск из корня проекта:

- Файл открытой сцены (`.unity`) на диске не править: редактор покажет окно «modified externally», и Unity CLI зависнет до ответа. Менять сцену через редактор или сначала открыть другую.
- Качество Mobile (WebGL) в редакторе исключено для Standalone: `SetQualityLevel(0)` даёт PC. Чтобы увидеть картинку WebGL, в Play поставить `QualitySettings.renderPipeline` = `Mobile_RPAsset`. Это значение пишется в уровень качества в `QualitySettings.asset` и переживает Play: после снимков вернуть тот конвейер, что был, и проверить `git diff ProjectSettings`.
- Перезагружать код только вне Play Mode и ждать конца перезагрузки (`unity status` — `ready`) до следующей команды. `Assets/Scripts/Editor/PlayModeReloadLock.cs` откладывает её до выхода из игры.
- Связь CLI после перекомпиляции держат `Assets/Scripts/Editor/PipelineReloadGuard.cs` и порт 0 в `Assets/Settings/Pipeline/EditorPipelineManager.asset`: с постоянным портом сервер после перезагрузки не запускается. Если `unity status` всё же `unreachable`, поможет ещё одна перезагрузка кода или перезапуск редактора.
- Windows может запрещать `.ps1`: тогда те же команды (`recompile`, `recompile_status`, `run_script --dry_run true`) вызывать через Unity CLI напрямую. Сухую компиляцию `Tools/Unity` можно вести в 3 потока, это меньше минуты.
- Окна и HUD: `ProbeUiWindows.cs` (`--args "[\"base\"]"` или `raid`), снимки в `Temp/UiShots`. Перед запуском удалять старый отчёт `Temp/UiWindows.txt`, иначе можно принять прошлый PASS за новый.
- `powershell -NoProfile -File Tools\Unity\CheckCompile.ps1` — обновляет ассеты (у новых `.cs` появляются `.meta`), перекомпилирует проект и печатает ошибки компиляции. Код выхода 1 — есть ошибки. Запускать только после `unity command editor_stop`: перекомпиляция в Play перезагружает домен, у компонентов пропадают ссылки, и консоль сыплет `NullReferenceException` (`BulletFlight`, `RaidDirector`), хотя код исправен.
- `powershell -NoProfile -File Tools\Unity\CheckTools.ps1 [Tools/Unity/X.cs ...]` — сухая компиляция скриптов `Tools/Unity` (`run_script --dry_run`, ничего не запускается). Без аргументов проверяет все, это около 5 минут. Нужен после переименований в коде игры. Ссылки через рефлексию так не проверить.
- В Play: `ProbeLoop.cs`, `ProbeLoopStep.cs`, `ProbeRaidRules.cs` (вылазка), `ProbeGrenade.cs` (граната). После `editor_play` нужен `editor_focus`, а на время проб — `unity command set_autotick --enable true` и `Application.runInBackground = true` (пробы ставят его сами), иначе Editor в фоне почти не идёт: без `runInBackground` Play стоит на втором кадре.
- Верстак в Play Mode сцены `Base` — [порядок запуска](Docs/Devlog.md#как-проверить-верстак). Для `ProbeWorkbenchRegression.cs` нужен открытый список рецептов, для пошагового `ProbeWorkbench.cs` — закрытые окна базы. Обе проверки используют `Profile.BeginProbe` и `Profile.EndProbe` с изолированным профилем в памяти. В регрессионном тесте ожидаются три предупреждения «Тестовый отказ записи». Признак успеха — последняя строка `PASS` в `Temp/WorkbenchRegression.txt`.
- Снаряжение: перед работой с надеваемыми частями читать `Docs/Gear.md` (что вышло с каждой частью, на чём уже ошиблись, какой скрипт посадки брать и порядок проверки) и скилл `.agents/skills/gear-fit`. Системного Python нет (`python` — заглушка Windows), скрипты — через Blender: `E:\Software\Blender\blender.exe --background --factory-startup --python`.
- Вылазка в Play забирает рюкзак профиля (`Profile.TakeCarriedForRaid`) и сохраняет. Перед пробами в `Raid` копировать ключ `Profile.v1` в PlayerPrefs и возвращать после.

## Правила кода

- Один тип — один файл. Большой компонент делится на обычные C# классы (`RaidHud`, `ShooterHud`), Burst-джобы и `VoxelArena` — на partial-файлы по шагам.
- `[SerializeField]` поля без модификатора (private), доступ снаружи — через свойства. При переименовании сериализуемого поля нужен `[FormerlySerializedAs]`.
- Файлы в UTF-8 с LF в рабочей копии (git переводит в CRLF), комментарии и строки на русском.
- Комментарии объясняют «почему». У каждого класса — `<summary>` о его роли в игре.
- Fail Fast: обязательные ссылки на null не проверяются.
- WebGL: не вешать клавиши на F1–F12, их забирает браузер.
