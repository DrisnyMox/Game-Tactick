using System;
using System.Collections;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UI;
using Object = UnityEngine.Object;
using Random = UnityEngine.Random;

// Запуск в Play Mode на базе с закрытыми окнами. Ввод и профиль временные, отчёт в Temp/DefeatRegression.txt.
public static class ProbeDefeat
{
    const string Report = "Temp/DefeatRegression.txt";
    const string KeyName = "Profile.v1";
    const string Owner = nameof(ProbeDefeat);
    static UnityEngine.EventSystems.EventTrigger runner;
    static Profile.Data original;
    static string saved;
    static string recorded;
    static bool hadSave;
    static Random.State rng;
    static InputSettings originalInput;
    static InputSettings.EditorInputBehaviorInPlayMode editorInput;
    static InputSettings.BackgroundBehavior background;
    static Keyboard keyboard;
    static Mouse mouse;

    static void Check(bool passed, string description)
    {
        if (!passed)
            throw new InvalidOperationException(description);
        File.AppendAllText(Report, $"OK {description}\n");
    }

    public static string Main()
    {
        var screen = Object.FindAnyObjectByType<BaseHub>();
        if (!Application.isPlaying || !screen || LoopGui.ModalOpen)
            throw new InvalidOperationException(nameof(BaseHub));
        if (Profile.ActiveProbe != null || Profile.LastRaid != null)
            throw new InvalidOperationException($"Уже идёт проверка {Profile.ActiveProbe}.");

        original = Profile.Current;
        hadSave = PlayerPrefs.HasKey(KeyName);
        saved = PlayerPrefs.GetString(KeyName, "");
        rng = Random.state;
        File.WriteAllText(Report, "START\n");
        recorded = null;
        Profile.BeginProbe(Owner, JsonUtility.FromJson<Profile.Data>(JsonUtility.ToJson(original)), json => recorded = json);
        EditorApplication.playModeStateChanged += OnPlayState;
        runner = new GameObject(Owner).AddComponent<UnityEngine.EventSystems.EventTrigger>();
        Object.DontDestroyOnLoad(runner.gameObject);
        runner.StartCoroutine(Run());
        return Report;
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
        Profile.LastRaid = null;
        Profile.EndProbe(Owner);
        Random.state = rng;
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
        Check(Profile.Current == original && PlayerPrefs.HasKey(KeyName) == hadSave &&
            PlayerPrefs.GetString(KeyName, "") == saved, "Исходный профиль и сохранение не изменились");
        Check(InputSystem.settings == originalInput && originalInput.editorInputBehaviorInPlayMode == editorInput &&
            originalInput.backgroundBehavior == background, "Настройки ввода восстановлены");
    }

    static IEnumerator Run()
    {
        bool passed = false;
        originalInput = InputSystem.settings;
        editorInput = originalInput.editorInputBehaviorInPlayMode;
        background = originalInput.backgroundBehavior;
        try
        {
            // Иначе при потере фокуса Game View редактор перехватывает события тестовых устройств.
            // При замене HideAndDontSave InputManager уничтожает старый объект. Копируем только ассет.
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
            var steps = new System.Collections.Generic.Stack<IEnumerator>();
            steps.Push(Test());
            while (steps.Count > 0)
            {
                var test = steps.Peek();
                bool more;
                try { more = test.MoveNext(); }
                catch (Exception error)
                {
                    File.AppendAllText(Report, "FAIL " + error + "\n");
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
                File.AppendAllText(Report, "PASS\n");
        }
    }

    static Vector2 Center(Button button)
    {
        var rect = (RectTransform)button.transform;
        return RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(rect.rect.center));
    }

    static IEnumerator Pointer(Vector2 point, bool held)
    {
        InputSystem.QueueStateEvent(mouse, new MouseState
        {
            position = point, buttons = (ushort)(held ? 1 : 0)
        });
        yield return null;
        yield return null;
    }

    static IEnumerator Click(Button button)
    {
        var point = Center(button);
        yield return Pointer(point, false);
        yield return Pointer(point, true);
        yield return Pointer(point, false);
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

    static IEnumerator Capture(string name)
    {
        // В фоне следующая заявка CaptureScreenshot может опередить завершение записи предыдущего кадра.
        yield return new WaitForEndOfFrame();
        var frame = ScreenCapture.CaptureScreenshotAsTexture();
        if (!frame)
            throw new InvalidOperationException("Не получен кадр " + name);
        try { File.WriteAllBytes($"Temp/Defeat{name}.png", frame.EncodeToPNG()); }
        finally { Object.Destroy(frame); }
    }

    static IEnumerator Test()
    {
        var p = Profile.Current;
        p.carried.Clear();
        int stored = p.stash[ItemId.Tech];
        foreach (var part in Profile.FreeRaidGear(GearKind.ScrapRifle))
            if (Gear.Slot(part.kind) != GearSlot.Weapon)
                Profile.Wear(part);
        Profile.TakeOff(GearSlot.Head);
        var weapon = GearPiece.Create(GearKind.CoralSiegeGun, GearQuality.Blue);
        p.gear.Add(weapon);
        Profile.Wear(weapon);
        p.carried[ItemId.HeavyAmmo] = 90;
        p.carried[ItemId.Medkit] = 2;
        p.carried[ItemId.Grenade] = 3;
        RaidDirector.Depart(ArenaShape.Island);
        yield return null;
        float timeout = Time.realtimeSinceStartup + 120f;
        while (!RaidDirector.Current || !RaidDirector.Current.Populated || ArenaLoadingScreen.IsShown)
        {
            if (Time.realtimeSinceStartup > timeout)
                throw new TimeoutException("Загрузка вылазки");
            yield return null;
        }
        yield return new WaitForSecondsRealtime(0.5f);
        var player = Array.Find(Object.FindObjectsByType<SurvivorShooter>(),
            s => !s.BotControlled).GetComponent<CharacterHealth>();
        var backpack = player.GetComponent<Backpack>();
        backpack.Add(ItemId.Tech, 8);
        backpack.Add(ItemId.Scrap, 5);
        backpack.Add(ItemId.Stone, 6);
        backpack.AddGear(GearPiece.Create(GearKind.AtlantisChest, GearQuality.Purple));
        int rounds = backpack.Contents[ItemId.HeavyAmmo] + player.GetComponent<SurvivorShooter>().Ammo;
        var from = player.Chest.position + player.transform.forward * 1.5f;
        var hit = Array.Find(Physics.RaycastAll(from, -player.transform.forward, 3f, ~0, QueryTriggerInteraction.Ignore),
            h => h.collider.GetComponentInParent<CharacterHealth>() == player);
        Check(hit.collider && !player.IsDead, "Коллайдер игрока найден");
        CharacterHealth killer = null;
        foreach (var other in CharacterHealth.All)
            if (other.Team != player.Team)
                killer = other;
        for (int attempt = 0; attempt < 5 && !player.IsDead; attempt++)
            player.OnShot(hit, -player.transform.forward, 10000f, killer);
        Check(player.IsDead && !LoopGui.ModalOpen, "Перед отчётом виден момент поражения");
        yield return new WaitForSecondsRealtime(3.6f);
        Check(LoopGui.ModalOpen && Profile.LastRaid is { extracted: false }, "Отчёт открыт");
        var result = Profile.LastRaid;
        Check(result.items[ItemId.HeavyAmmo] == rounds && result.kept[ItemId.Tech] == 5 &&
            result.items[ItemId.Tech] == 3 && p.stash[ItemId.Tech] == stored + 5, "Учтены магазин, рюкзак и карман");
        var page = RaidDirector.Current.transform.Find("Defeat Canvas/Backdrop/Page");
        var losses = page.Find("Losses");
        var next = losses.Find("Next").GetComponent<Button>();
        var back = page.Find("Return to base").GetComponent<Button>();
        var first = Center(back);
        string Page() => losses.Find("Page").GetComponent<Text>().text;
        Check(Page() == "1 / 2", "Первая страница");
        yield return Capture("First");
        yield return Click(next);
        Check(Page() == "2 / 2", "Стрелка мышью");
        yield return Capture("Second");
        Check(Array.Exists(losses.GetComponentsInChildren<Text>(), t => t.text == Gear.Name(GearKind.AtlantisChest)),
            "Находка на второй странице");
        yield return Press(Key.LeftArrow);
        Check(Page() == "1 / 2", "Возврат с клавиатуры");
        var point = Center(next);
        InputSystem.QueueStateEvent(mouse, new MouseState { position = point, scroll = new Vector2(0, -120) });
        yield return null;
        yield return null;
        Check(Page() == "2 / 2" && Center(back) == first, "Колесо листает без смещения кнопки");
        yield return Pointer(Center(losses.Find("Previous").GetComponent<Button>()), false);
        yield return Pointer(Vector2.Lerp(point, first, 0.35f), false);
        yield return Click(back);
        float deadline = Time.realtimeSinceStartup + 45;
        while (RaidDirector.Current || ArenaLoadingScreen.IsShown || !Object.FindAnyObjectByType<BaseHub>())
        {
            if (Time.realtimeSinceStartup > deadline)
                throw new TimeoutException("Возврат на базу");
            yield return null;
        }
        yield return new WaitForSecondsRealtime(0.5f);
        Check(!LoopGui.ModalOpen && Profile.LastRaid == null && recorded == JsonUtility.ToJson(p),
            "Один клик вернул на базу, повторного отчёта и изменений профиля нет");
        yield return Capture("Base");
    }
}
