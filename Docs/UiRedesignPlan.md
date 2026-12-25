# План работ: завершение редизайна UI и проверки

> **Выполнен 26.12.2026 на Unity 6000.6.11f1**, итоги — в [девлоге](Devlog.md). Пункты про 6000.7.1f1 и `com.unity.pipeline` 1.0.1 к этой ветке не относятся.

Документ фиксирует состояние после коммита `551f3fb` и обрыва предыдущей сессии Codex (`01a2a922-e9e6-72e2-a491-bc638767b69b`) на задаче «Переделай все оставшееся» (остановка `2026-12-25 00:00:09` UTC+3 из-за `402 Payment Required / deactivated_workspace`).

Цель: довести до конца начатый редизайн оставшихся экранов и HUD, выполнить отложенную проверку в Play Mode после второго раунда правок и апгрейда на Unity `6000.7.1f1`, привести в соответствие пробы и документацию.

---

## 1. Текущее состояние репозитория и инструментов

- **Ветка `master`:** синхронизирована с `origin/master`, последний коммит — `551f3fb` (`Окна торговца, склада и итога вылазки, обновление HUD и Unity 6000.7.1f1`).
- **Версия Unity:** проект переведён с `6000.6.9f1` на `6000.7.1f1` (`URP 17.7.0`, `com.unity.pipeline 1.0.1`, материалы обновлены до `version: 11`).
- **Компиляция:**
  - `Tools/Unity/CheckCompile.ps1` после последнего коммита проходит с результатом `Компиляция без ошибок`.
  - В `com.unity.pipeline 1.0.1` команда `run_script --dry_run` устарела — сухую компиляцию скриптов `Tools/Unity` сейчас нужно вызывать через `unity command "script run" --file <путь> --dry-run --result-only`. По этой проверке 10 основных скриптов (`ProbeLoop.cs`, `ProbeLoopStep.cs`, `ProbeExtraction.cs`, `ProbeRaidRules.cs`, `ProbeTrader.cs`, `ProbeDefeat.cs`, `SetupBase.cs`, `SetupLoop.cs`, `SetupLoadingScreen.cs`, `SetupSettingsMenu.cs`) компилируются без ошибок (в `ProbeLoopStep.cs` есть предупреждение об устаревшем `FindObjectsSortMode`).

---

## 2. Что уже сделано

### Завершено и проверялось ранее в сессии `01a2a922` (требует контрольного ретеста на `6000.7.1f1`)
- **Окно торговца и звуки торговли:**
  - `Assets/Loop/Scripts/Trader.cs`, `TraderWindow.cs`, `TraderWindow.Layout.cs`, `TraderAudio.cs`, `TradeMaterialIcon.cs`.
  - Вкладки покупки и продажи, выбор количества, автовыбор патронов под оружие в руках, предпросмотр остатков/баланса, отмена последней сделки (`Trader.Deal`), изометрические иконки материалов, защита кнопки `WorkbenchButton` через `ITransactionScreen`.
  - 5 звуковых клипов `Assets/Audio/Generated/Trader*.wav`, привязаны на `Base Hub` в `Assets/Scenes/Base.unity` и `Assets/Loop/Editor/BaseSceneBuilder.cs`.
  - Добавлена автоматическая проба `Tools/Unity/ProbeTrader.cs` и раздел в `README.md`.

### Реализовано в рамках задачи «Переделай все оставшееся», прошёл 1-й прогон Play Mode (`23:56`–`23:58`)
- **Единый экран итогов вылазки (`RaidResultWindow`):**
  - Переименовано и расширено из `RaidDefeatWindow` в `Assets/Loop/Scripts/RaidResultWindow.cs` — теперь обслуживает и поражение, и эвакуацию (страницы находок/потерь, карман, возврат вещей, показ опыта и роста уровня комплектов `Ур. X → Y`).
  - В `Assets/Loop/Scripts/Profile.cs` в `RaidResult` добавлены `learned`, `finds`, `issued`, а `lostGear`/`savedGear` переведены на `GearPiece[]`.
  - Повторный экран итогов на базе в `Assets/Loop/Scripts/BaseHub.cs` и старый `RaidHud.DrawSummary()` удалены; `RaidDirector.cs` открывает `RaidResultWindow` прямо в рейде.
- **Окно склада (`StashWindow`):**
  - Реализовано на Canvas в `Assets/Loop/Scripts/StashWindow.cs` (разделы припасов и материалов, перенос между складом и рюкзаком с откатом при ошибке сохранения, диалог подтверждения сброса прогресса). Старый IMGUI-склад из `BaseHub.cs` убран.
- **Окно паузы и экран загрузки:**
  - `Assets/Scripts/UI/SettingsMenu.cs` и `Assets/Scripts/UI/ArenaLoadingScreen.cs` перестраивают разметку в `Awake()` (`Build()`), используют `BaseScreenUI.ScaleCanvas`, добавлены анимированный переключатель теней, статус сохранения, радар/сетка/этапы/подсказки на загрузке.
- **Карта вылазок, рюкзак и HUD:**
  - `Assets/Loop/Scripts/RaidMapScreen.cs` и `.Layout.cs`: шаги `01/02`, маркеры районов с пульсом/отметкой, обновлённая карточка правил.
  - `Assets/Loop/Scripts/RaidLootView.cs` и `.Layout.cs`: шкала веса, изометрические иконки материалов, автоскрытие скроллбара, прокрутка стрелками, оптимизация `RefreshGear`.
  - `Assets/Loop/Scripts/RaidHud.cs`, `Assets/Characters/Survivor/Scripts/ShooterHud.cs`, `KillFeed.cs`, `Assets/Scripts/UI/FpsCounter.cs`, `Assets/Loop/Scripts/BaseHub.cs`, `LoopGui.cs`, `BaseScreenUI.cs`, `EquipmentGlyph.cs`, `WorkbenchButton.cs`, `WorkbenchScreen*.cs`: единый стиль панелей-полос (`LoopGui.Strip`), фильтрация `EventType.Repaint`, скрытие HUD/счётчика FPS под модалками.

### Внесено во 2-м раунде правок (`23:58:59` и `23:59:31`) — **НЕ проверено в рантайме**
После просмотра скриншотов 1-го прогона агент заметил недочёты с контрастом и выравниванием и успел внести правки в `Profile.cs`, `RaidResultWindow.cs`, `RaidMapScreen.Layout.cs`, `RaidMapScreen.cs`, `RaidLootView.Layout.cs`, `RaidLootView.cs`, `RaidDirector.cs`, `SettingsMenu.cs`, `FpsCounter.cs`, `StashWindow.cs`. После этого сессия оборвалась.

---

## 3. Что осталось доделать

### Этап A. Завершить прерванный аудит оставшегося HUD и мелких элементов
В последние минуты (`23:58:37`–`23:59:41`) предыдущая сессия искала все оставшиеся вызовы `OnGUI()` и просматривала следующие места — нужно допроверить их и решить, какие дорабатывать:
1. **`Assets/Characters/Survivor/Scripts/SurvivorMedkit.cs` (`OnGUI` / `DrawChannelHud`):**
   - Использует старый `LoopGui.Panel(panel, 0.78f)` и не фильтрует `Event.current.type != EventType.Repaint`. Привести шкалу применения аптечки к стилю `LoopGui.Strip` и общему визуальному языку обновлённого боевого HUD.
2. **`Assets/VoxelArena/Scripts/ArenaPlayerSpawn.cs` (`OnGUI` в сцене `SampleScene.unity`, бой 5×5):**
   - Использует базовый `GUI.Label` без `Repaint`-фильтра для счёта команд (`синие X : Y красные`), меток союзников `▼` и отсчёта возрождения. Проверить, нужно ли привести панель счёта/возрождения в `SampleScene.unity` к стилю обновлённого HUD (не ломая `ArenaTestController`, который отключён в сцене).
3. **Завершить проверку мест, на которых оборвался поиск в `23:59:41`:**
   - `Pickup.DisplayLabel` и `RaidHud.DrawWorldLabel` / `DrawPointMarker` (контраст и читаемость мировых подписей на фоне арены).
   - `RaidDirector.Cache.cs` / подсказки вскрытия ящика.
   - `RaidLootView.RefreshGear` и пустое/заполненное состояние рюкзака.
   - `RaidMapScreen.Layout.cs` и `RaidResultWindow.cs` (проверить контраст подписей редкости, рост уровня комплектов `Ур. X → Y`, выравнивание и переносы строк).

### Этап B. Проверить второй раунд правок и все сценарии в Play Mode (`Unity 6000.7.1f1`)
1. **Прогнать полный цикл изменённых окон** (включая правки из `23:58:59`–`23:59:31`) минимум в двух разрешениях: на **малом экране** (например, `960×540` или `965×478`) и на **`1920×1080`**, с визуальной проверкой скриншотов на отсутствие клиппинга, наложений и слабого контраста:
   - База HUD → Склад (`StashWindow`: пустой склад, перенос последней пачки, откат при ошибке записи, отмена сброса прогресса).
   - Пауза (`SettingsMenu`: анимация переключателя теней, сохранение, закрытие по `Esc`).
   - Карта вылазок и правила (`RaidMapScreen`: пульс выбранного маркера, стрелки `←`/`→`, окно правил, возврат из подготовки).
   - Загрузка (`ArenaLoadingScreen`: название района, вращение радара, этапы).
   - Вылазка: боевой HUD (`ShooterHud`, `RaidHud`, `KillFeed`, аптечка), рюкзак (`RaidLootView`: пустой список, прокрутка длинного списка, `Esc`/`Tab`, шкала веса и карман), вскрытие ценного ящика.
   - Итоги эвакуации (`RaidResultWindow`: 19+ находок, пагинация мышью/клавиатурой/колесом, анимация XP и роста уровня `Ур. X → Y`, возврат на базу без второго отчёта).
2. **Прогнать существующие пробы проекта** (убедиться, что ничего не сломалось после редизайна и переезда на `6000.7.1f1`):
   - `Tools/Unity/ProbeTrader.cs`
   - `Tools/Unity/ProbeDefeat.cs` (критично проверить после переименования `RaidDefeatWindow` → `RaidResultWindow` и изменений `Profile`/`RaidDirector`)
   - `Tools/Unity/ProbeExtraction.cs`, `Tools/Unity/ProbeRaidRules.cs`, `Tools/Unity/ProbeLoopStep.cs`
   - `Tools/Unity/ProbeWorkbenchRegression.cs`, `Tools/Unity/ProbeEquipment.cs`
   - Быстрая проверка сцен `Base.unity`, `Raid.unity` и `SampleScene.unity` в Play Mode (материалы/URP `17.7.0`, звук, ввод).

### Этап C. Инструменты сборки/проверки и документация
1. **Скрипты `Tools/Unity`:**
   - Обновить `Tools/Unity/CheckTools.ps1` под `com.unity.pipeline 1.0.1`: заменить устаревший `run_script --dry_run true` на `"script run" --dry-run` (и при необходимости убрать предупреждение `FindObjectsSortMode` в `ProbeLoopStep.cs`). После этого прогнать весь `Tools/Unity/CheckTools.ps1`.
   - Решить, нужно ли синхронизировать `Tools/Unity/SetupLoadingScreen.cs` и `SetupSettingsMenu.cs` с новой логикой `Build()` в `ArenaLoadingScreen.cs` / `SettingsMenu.cs`, чтобы пересборка сцен не расходилась с рантаймом.
2. **Документация:**
   - Обновить `README.md`: указать актуальную версию Unity **`6000.7.1f1`** вместо `6000.6.9f1`, описать обновлённый склад, единый экран эвакуации/поражения, обновлённые карту/рюкзак/паузу/загрузку и уточнить запуск проб в `Tools/Unity` (актуальные команды `unity command "script run"`).
   - Добавить запись в `Docs/Devlog.md` с таблицей/списком проверенных разрешений, пробами и итогами проверки.

---

## 4. Критерий готовности
1. Доработки оставшегося HUD (`SurvivorMedkit.cs` и, при необходимости, `ArenaPlayerSpawn.cs`) и правки из визуальной проверки завершены.
2. Все пробы (`ProbeTrader.cs`, `ProbeDefeat.cs`, `ProbeExtraction.cs`, `ProbeRaidRules.cs`, `ProbeWorkbenchRegression.cs`, `ProbeEquipment.cs`, `ProbeLoopStep.cs`) и сквозной визуальный прогон на малом и полном разрешениях пройдены без ошибок в консоли и без дефектов вёрстки/контраста.
3. `Tools/Unity/CheckCompile.ps1` и обновлённый `Tools/Unity/CheckTools.ps1` проходят без ошибок.
4. `README.md` и `Docs/Devlog.md` актуализированы.
