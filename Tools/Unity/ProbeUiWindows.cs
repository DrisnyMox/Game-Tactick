using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UI;
using Object = UnityEngine.Object;
using Random = UnityEngine.Random;

// Сквозной прогон окон и HUD: склад, пауза, карта вылазок, загрузка, боевой HUD, аптечка, рюкзак, ценный ящик,
// итог эвакуации. Каждый экран снимается в двух размерах в Temp/UiShots, отчёт — Temp/UiWindows.txt:
// проверки, обрезанные надписи («ТЕСНО») и ошибки консоли. Последняя строка — PASS или FAIL.
// Запуск в Play Mode сцены Base с закрытыми окнами. Профиль и ввод временные, как в ProbeDefeat.
// Части: base (окна базы), raid (загрузка, вылазка, итог), без аргумента — все.
// Запуск: unity command run_script --file Tools/Unity/ProbeUiWindows.cs --args "[\"raid\"]"
public static class ProbeUiWindows
{
    const string Report = "Temp/UiWindows.txt";
    const string Folder = "Temp/UiShots";
    const string Owner = nameof(ProbeUiWindows);
    const string ShadowsKey = "Settings.DynamicShadows";
    static readonly Vector2Int[] Sizes = { new(960, 540), new(1920, 1080) };

    static UnityEngine.EventSystems.EventTrigger runner;
    static Random.State rng;
    static InputSettings originalInput;
    static InputSettings.EditorInputBehaviorInPlayMode editorInput;
    static InputSettings.BackgroundBehavior background;
    static Keyboard keyboard;
    static Mouse mouse;
    static int gameViewSize;
    static bool hadShadows;
    static int shadows;
    static bool failSave;
    static int errors;
    static string part;
    static readonly HashSet<string> tight = new();

    static void Log(string line) => File.AppendAllText(Report, line + "\n");

    static void Check(bool passed, string description)
    {
        if (!passed)
            throw new InvalidOperationException(description);
        Log("OK " + description);
    }

    public static string Main(string part = "all")
    {
        if (part is not ("all" or "base" or "raid"))
            throw new ArgumentException("Часть: all, base или raid.");
        ProbeUiWindows.part = part;
        if (!Application.isPlaying || !Object.FindAnyObjectByType<BaseHub>() || LoopGui.ModalOpen)
            throw new InvalidOperationException("Нужен Play Mode сцены Base с закрытыми окнами.");
        if (Profile.ActiveProbe != null || Profile.LastRaid != null)
            throw new InvalidOperationException($"Уже идёт проверка {Profile.ActiveProbe}.");

        Application.runInBackground = true;
        Directory.CreateDirectory(Folder);
        File.WriteAllText(Report, "START\n");
        rng = Random.state;
        errors = 0;
        failSave = false;
        tight.Clear();
        hadShadows = PlayerPrefs.HasKey(ShadowsKey);
        shadows = PlayerPrefs.GetInt(ShadowsKey, 1);
        gameViewSize = (int)SizeIndex().GetValue(GameView());
        var data = JsonUtility.FromJson<Profile.Data>(JsonUtility.ToJson(Profile.Current));
        Profile.BeginProbe(Owner, data, _ =>
        {
            if (failSave)
                throw new PlayerPrefsException("Тестовый отказ записи");
        });
        Application.logMessageReceived += OnLog;
        EditorApplication.playModeStateChanged += OnPlayState;
        runner = new GameObject(Owner).AddComponent<UnityEngine.EventSystems.EventTrigger>();
        Object.DontDestroyOnLoad(runner.gameObject);
        runner.StartCoroutine(Run());
        return Report;
    }

    static EditorWindow GameView() => EditorWindow.GetWindow(typeof(Editor).Assembly.GetType("UnityEditor.GameView"), false, null, false);

    static PropertyInfo SizeIndex() => typeof(Editor).Assembly.GetType("UnityEditor.GameView")
        .GetProperty("selectedSizeIndex", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

    static void OnLog(string text, string stack, LogType type)
    {
        if (type != LogType.Error && type != LogType.Exception && type != LogType.Assert)
            return;
        errors++;
        Log($"ОШИБКА {text}\n{stack}");
    }

    static void OnPlayState(PlayModeStateChange state)
    {
        if (state == PlayModeStateChange.ExitingPlayMode)
            Restore();
    }

    static void Restore()
    {
        if (Profile.ActiveProbe != Owner)
            return;
        EditorApplication.playModeStateChanged -= OnPlayState;
        Application.logMessageReceived -= OnLog;
        Profile.LastRaid = null;
        Profile.EndProbe(Owner);
        Random.state = rng;
        if (hadShadows)
            PlayerPrefs.SetInt(ShadowsKey, shadows);
        else
            PlayerPrefs.DeleteKey(ShadowsKey);
        PlayerPrefs.Save();
        if (mouse != null && mouse.added)
            InputSystem.RemoveDevice(mouse);
        if (keyboard != null && keyboard.added)
            InputSystem.RemoveDevice(keyboard);
        if (InputSystem.settings == originalInput)
        {
            originalInput.editorInputBehaviorInPlayMode = editorInput;
            originalInput.backgroundBehavior = background;
        }
        else
            InputSystem.settings = originalInput;
        SizeIndex().SetValue(GameView(), gameViewSize);
    }

    static IEnumerator Run()
    {
        bool passed = false;
        originalInput = InputSystem.settings;
        editorInput = originalInput.editorInputBehaviorInPlayMode;
        background = originalInput.backgroundBehavior;
        try
        {
            // Как в ProbeDefeat: события тестовых устройств не должны уходить редактору при потере фокуса
            if (EditorUtility.IsPersistent(originalInput))
            {
                var copy = Object.Instantiate(originalInput);
                copy.hideFlags = HideFlags.HideAndDontSave;
                InputSystem.settings = copy;
            }
            InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            mouse = InputSystem.AddDevice<Mouse>();
            keyboard = InputSystem.AddDevice<Keyboard>();
            var steps = new Stack<IEnumerator>();
            steps.Push(Test());
            while (steps.Count > 0)
            {
                var test = steps.Peek();
                bool more;
                try { more = test.MoveNext(); }
                catch (Exception error)
                {
                    Log("FAIL " + error);
                    throw;
                }
                if (!more)
                    steps.Pop();
                else if (test.Current is IEnumerator nested)
                    steps.Push(nested);
                else
                    yield return test.Current;
            }
            passed = true;
        }
        finally
        {
            Restore();
            Object.Destroy(runner.gameObject);
            if (passed)
                Log(errors == 0 ? "PASS" : $"FAIL ошибок в консоли: {errors}");
        }
    }

    static IEnumerator Press(Key key)
    {
        InputSystem.QueueStateEvent(keyboard, new KeyboardState(key));
        yield return null;
        yield return null;
        InputSystem.QueueStateEvent(keyboard, new KeyboardState());
        yield return null;
        yield return null;
    }

    // Снимок в обоих размерах. Время игры на смену размера не останавливается
    static IEnumerator Shoot(string name)
    {
        foreach (var size in Sizes)
        {
            PlayModeWindow.SetCustomRenderingResolution((uint)size.x, (uint)size.y, $"Probe {size.x}x{size.y}");
            float limit = Time.realtimeSinceStartup + 5f;
            while (Screen.width != size.x && Time.realtimeSinceStartup < limit)
                yield return null;
            // Canvas перестраивается на следующий кадр после смены размера
            yield return null;
            yield return null;
            yield return new WaitForEndOfFrame();
            var frame = ScreenCapture.CaptureScreenshotAsTexture();
            try { File.WriteAllBytes($"{Folder}/{name}_{size.y}.png", frame.EncodeToPNG()); }
            finally { Object.Destroy(frame); }
            FindTightText($"{name} {size.y}");
        }
    }

    // Надписи, которым не хватило места: часть букв не нарисована или строка шире своей рамки
    static void FindTightText(string shot)
    {
        foreach (var text in Object.FindObjectsByType<Text>())
        {
            if (!text.isActiveAndEnabled || string.IsNullOrWhiteSpace(text.text) || !text.canvas || !text.canvas.enabled)
                continue;
            var box = text.rectTransform.rect.size;
            bool cut = text.cachedTextGenerator.characterCountVisible < text.text.TrimEnd().Length;
            bool wide = text.horizontalOverflow == HorizontalWrapMode.Overflow && text.preferredWidth > box.x + 1f;
            if ((cut || wide) && tight.Add(shot + text.name + text.text))
                Log($"ТЕСНО {shot}: {text.transform.parent.name}/{text.name} «{text.text.Replace('\n', ' ')}» {text.preferredWidth:0} из {box.x:0}");
        }
    }

    static CharacterHealth Player() => Array.Find(Object.FindObjectsByType<SurvivorShooter>(), s => !s.BotControlled).GetComponent<CharacterHealth>();

    static void Teleport(CharacterHealth player, Vector3 position)
    {
        var controller = player.GetComponent<CharacterController>();
        controller.enabled = false;
        player.transform.position = position;
        controller.enabled = true;
    }

    static void Hurt(CharacterHealth target, float damage, CharacterHealth attacker)
    {
        var from = target.Chest.position + target.transform.forward * 1.5f;
        var hit = Array.Find(Physics.RaycastAll(from, -target.transform.forward, 3f, ~0, QueryTriggerInteraction.Ignore),
            h => h.collider.GetComponentInParent<CharacterHealth>() == target);
        Check(hit.collider, "Коллайдер найден: " + target.name);
        target.OnShot(hit, -target.transform.forward, damage, attacker);
    }

    static Button Find(string path) => GameObject.Find(path).GetComponent<Button>();

    static IEnumerator WaitFor(Func<bool> ready, float seconds, string what)
    {
        float limit = Time.realtimeSinceStartup + seconds;
        while (!ready())
        {
            if (Time.realtimeSinceStartup > limit)
                throw new TimeoutException(what);
            yield return null;
        }
    }

    static IEnumerator GoTo(BaseStation.StationKind kind)
    {
        var station = Array.Find(Object.FindObjectsByType<BaseStation>(), s => s.Kind == kind);
        Teleport(Player(), station.transform.position + Vector3.up * 0.3f);
        yield return new WaitForSecondsRealtime(0.5f);
    }

    static IEnumerator Test()
    {
        if (part is "all" or "base")
            yield return Base();
        if (part is "all" or "raid")
            yield return Raid();
    }

    static IEnumerator Base()
    {
        var p = Profile.Current;
        p.stash.Clear();
        p.carried.Clear();
        p.stash[ItemId.Medkit] = 1;
        p.carried[ItemId.RifleAmmo] = 60;
        yield return GoTo(BaseStation.StationKind.Stash);
        yield return Shoot("01_base_hud");

        yield return Press(Key.E);
        Check(LoopGui.ModalOpen, "E открывает склад");
        yield return new WaitForSecondsRealtime(0.4f);
        yield return Shoot("02_stash");
        const string Page = "Stash Canvas/Backdrop/Page/";
        string row = Page + "Supplies/" + ItemId.Medkit + "/";
        failSave = true;
        Find(row + "Take").onClick.Invoke();
        yield return null;
        Check(p.stash[ItemId.Medkit] == 1 && p.carried[ItemId.Medkit] == 0, "Отказ записи: аптечка осталась на складе");
        yield return Shoot("03_stash_failure");
        failSave = false;
        Find(row + "Take").onClick.Invoke();
        yield return null;
        Check(p.stash[ItemId.Medkit] == 0 && p.carried[ItemId.Medkit] == 1 && !Find(row + "Take").interactable,
            "Последняя аптечка перенесена, кнопка погасла");
        Find(Page + "Reset").onClick.Invoke();
        yield return null;
        yield return Shoot("04_stash_reset");
        yield return Press(Key.Escape);
        Check(LoopGui.ModalOpen && p.carried[ItemId.Medkit] == 1, "Esc отменяет сброс, склад открыт, прогресс цел");
        yield return Press(Key.Escape);
        Check(!LoopGui.ModalOpen && !SettingsMenu.IsOpen, "Esc закрывает склад и не открывает паузу");

        yield return Press(Key.Escape);
        Check(SettingsMenu.IsOpen && Time.timeScale == 0f, "Esc открывает паузу");
        yield return new WaitForSecondsRealtime(0.4f);
        yield return Shoot("05_pause");
        var toggle = Object.FindAnyObjectByType<Toggle>();
        bool before = toggle.isOn;
        toggle.isOn = !before;
        yield return new WaitForSecondsRealtime(0.4f);
        Check(PlayerPrefs.GetInt(ShadowsKey, 1) == (before ? 0 : 1), "Переключатель теней сохраняется");
        yield return Shoot("06_pause_toggled");
        toggle.isOn = before;
        yield return Press(Key.Escape);
        Check(!SettingsMenu.IsOpen && Time.timeScale == 1f, "Esc закрывает паузу");

        yield return GoTo(BaseStation.StationKind.Exit);
        yield return Press(Key.E);
        yield return new WaitForSecondsRealtime(0.8f);
        string Region() => GameObject.Find("Raid Map Canvas/Backdrop/Page/Briefing/Region name").GetComponent<Text>().text;
        string first = Region();
        yield return Shoot("07_map");
        yield return Press(Key.RightArrow);
        Check(Region() != first, "Стрелка вправо меняет район");
        yield return new WaitForSecondsRealtime(0.7f);
        yield return Shoot("08_map_next");
        yield return Press(Key.LeftArrow);
        Check(Region() == first, "Стрелка влево возвращает район");
        Find("Raid Map Canvas/Backdrop/Page/Rules").onClick.Invoke();
        yield return new WaitForSecondsRealtime(0.4f);
        yield return Shoot("09_map_rules");
        yield return Press(Key.Escape);
        Check(LoopGui.ModalOpen, "Esc закрывает правила, карта открыта");
        Find("Raid Map Canvas/Backdrop/Page/Briefing/Prepare gear").onClick.Invoke();
        yield return new WaitForSecondsRealtime(1.2f);
        yield return Shoot("10_preparation");
        yield return Press(Key.Escape);
        // Окно снаряжения закрывается с облётом камеры, карта появляется после него
        yield return WaitFor(() => GameObject.Find("Raid Map Canvas"), 5f, "Возврат на карту");
        Check(LoopGui.ModalOpen && Region() == first, "Из подготовки возврат на карту с тем же районом");
        yield return Press(Key.Escape);
        Check(!LoopGui.ModalOpen, "Карта закрыта");
    }

    static IEnumerator Raid()
    {
        var p = Profile.Current;
        p.carried[ItemId.Grenade] = 2;
        RaidDirector.Depart(ArenaShape.Island);
        yield return null;
        yield return new WaitForSecondsRealtime(1f);
        Check(ArenaLoadingScreen.IsShown, "Экран загрузки открыт");
        yield return Shoot("11_loading");
        yield return WaitFor(() => RaidDirector.Current && RaidDirector.Current.Populated && !ArenaLoadingScreen.IsShown, 120f, "Загрузка вылазки");

        // Рейдеры не должны убить игрока посреди снимков: их мозг выключен, тела остаются
        foreach (var bot in Object.FindObjectsByType<ShooterBot>())
            bot.enabled = false;
        var player = Player();
        var enemy = Array.Find(Object.FindObjectsByType<ShooterBot>(), b => !b.GetComponent<CharacterHealth>().IsDead).GetComponent<CharacterHealth>();
        var backpack = player.GetComponent<Backpack>();
        var medkit = player.GetComponent<SurvivorMedkit>();
        yield return new WaitForSecondsRealtime(0.5f);

        yield return Press(Key.Tab);
        Check(RaidDirector.Current.InventoryOpen, "Tab открывает рюкзак");
        yield return new WaitForSecondsRealtime(0.4f);
        yield return Shoot("12_backpack_no_finds");
        yield return Press(Key.Escape);
        Check(!RaidDirector.Current.InventoryOpen && !SettingsMenu.IsOpen, "Esc закрывает рюкзак и не открывает паузу");

        Hurt(player, 45f, enemy);
        Hurt(enemy, 10000f, player);
        yield return null;
        backpack.Add(ItemId.Tech, 6);
        backpack.Add(ItemId.Scrap, 4);
        yield return Shoot("13_combat_hud");

        yield return new WaitForSecondsRealtime(1f);
        foreach (var size in Sizes)
        {
            backpack.Add(ItemId.Medkit, 1);
            if (player.Health >= player.MaxHealth)
                Hurt(player, 45f, enemy);
            // Между аптечками есть пауза (Backpack.MedkitCooldown)
            yield return WaitFor(() => medkit.CanUse, 5f, "Пауза между аптечками");
            float health = player.Health;
            Check(medkit.TryUse(), $"Аптечка применяется, {size.y}");
            yield return new WaitForSeconds(0.5f);
            yield return Shoot($"14_medkit_{size.y}_start");
            yield return WaitFor(() => medkit.DoseApplied || !medkit.IsUsing, 5f, "Доза");
            yield return Shoot($"15_medkit_{size.y}_dose");
            yield return WaitFor(() => !medkit.IsUsing, 5f, "Конец лечения");
            Check(player.Health > health, "Здоровье выросло");
        }

        var cache = Object.FindAnyObjectByType<RaidCache>();
        if (cache)
        {
            bool reached = false;
            for (int i = 0; i < 16 && !reached; i++)
            {
                var side = cache.transform.position + Quaternion.Euler(0f, i * 22.5f, 0f) * Vector3.forward * 1.7f;
                if (!Physics.Raycast(side + Vector3.up * 1.5f, Vector3.down, out var ground, 3f, 1, QueryTriggerInteraction.Ignore) ||
                    !RaidCache.CanReach(ground.point, ground.point + Vector3.up * 1.25f, cache.transform.position))
                    continue;
                Teleport(player, ground.point + Vector3.up * 0.1f);
                yield return new WaitForSecondsRealtime(0.4f);
                reached = cache.InReach;
            }
            Check(reached, "Игрок стоит у ценного ящика");
            yield return Shoot("16_cache_prompt");
            int gear = backpack.GearLoot.Count;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.E));
            yield return new WaitForSeconds(2f);
            Check(cache.OpeningProgress > 0f, "Удержание E вскрывает ящик");
            yield return Shoot("17_cache_opening");
            yield return WaitFor(() => !cache, 10f, "Вскрытие");
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            Check(backpack.GearLoot.Count == gear + 1, "Вещь из ящика в рюкзаке");
            yield return new WaitForSeconds(0.6f);
            yield return Shoot("18_cache_reward");
        }
        else
            Log("ПРОПУСК ценный ящик на этой карте не поставлен");

        // 21 находка: пять страниц итога и прокрутка рюкзака
        var kinds = GearRecipe.All;
        while (backpack.GearLoot.Count < 21)
        {
            int i = backpack.GearLoot.Count;
            backpack.AddGear(GearPiece.Create(kinds[i % kinds.Length].result, (GearQuality)(1 + i % (Gear.QualityCount - 1))));
        }
        yield return new WaitForSeconds(3.5f);
        yield return Press(Key.Tab);
        yield return new WaitForSecondsRealtime(0.4f);
        yield return Shoot("19_backpack_full");
        yield return Press(Key.DownArrow);
        yield return Press(Key.DownArrow);
        yield return Shoot("20_backpack_scrolled");
        yield return Press(Key.Tab);
        Check(!RaidDirector.Current.InventoryOpen, "Tab закрывает рюкзак");

        Teleport(player, RaidDirector.Current.NearestExtraction(player.transform.position) + Vector3.up * 0.3f);
        yield return new WaitForSeconds(3f);
        yield return Shoot("21_extraction_hold");
        yield return WaitFor(() => LoopGui.ModalOpen, 15f, "Итог эвакуации");
        var result = Profile.LastRaid;
        Check(result.extracted && result.finds.Length == 21 && result.gearXpGained > 0, "Эвакуация: 21 находка, опыт начислен");
        yield return new WaitForSecondsRealtime(1.1f);
        yield return Shoot("22_result");
        var page = RaidDirector.Current.transform.Find("Extraction Canvas/Backdrop/Page/Cargo/Page").GetComponent<Text>();
        string start = page.text;
        for (int i = 0; i < 12; i++)
            yield return Press(Key.RightArrow);
        var parts = page.text.Split('/');
        Check(page.text != start && parts[0].Trim() == parts[1].Trim(), $"Стрелки листают до последней страницы: {start} → {page.text}");
        yield return Shoot("23_result_last");
        yield return Press(Key.Enter);
        yield return WaitFor(() => !RaidDirector.Current && Object.FindAnyObjectByType<BaseHub>() && !ArenaLoadingScreen.IsShown, 45f, "Возврат на базу");
        yield return new WaitForSecondsRealtime(0.5f);
        Check(!LoopGui.ModalOpen && Profile.LastRaid == null, "На базе второго отчёта нет");
    }
}
