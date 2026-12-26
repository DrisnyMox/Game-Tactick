using System;
using System.Collections;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UI;
using Object = UnityEngine.Object;
using Random = UnityEngine.Random;

/// <summary>
/// Проверка списаний, смешанного ввода и повторного крафта. Запуск в Play Mode с открытым верстаком.
/// unity command run_script --file Tools/Unity/ProbeWorkbenchRegression.cs
/// Результат в Temp/WorkbenchRegression.txt. До завершения не вмешиваться во ввод игры.
/// </summary>
public static class ProbeWorkbenchRegression
{
    const string Report = "Temp/WorkbenchRegression.txt";
    const string KeyName = "Profile.v1";
    const BindingFlags Fields = BindingFlags.NonPublic | BindingFlags.Instance;
    const string Owner = nameof(ProbeWorkbenchRegression);
    static WorkbenchScreen screen;
    static Profile.Data original;
    static string saved;
    static string recorded;
    static bool failSave;
    static bool hadSave;
    static Random.State rng;
    static InputSettings originalInput;
    static InputSettings.EditorInputBehaviorInPlayMode editorInput;
    static InputSettings.BackgroundBehavior background;
    static Keyboard keyboard;
    static Mouse mouse;

    static T Field<T>(string name) => (T)typeof(WorkbenchScreen).GetField(name, Fields).GetValue(screen);
    static void Refresh() => typeof(WorkbenchScreen).GetMethod("Refresh", Fields).Invoke(screen, null);
    static void Check(bool passed, string description)
    {
        if (!passed)
            throw new InvalidOperationException(description);
        File.AppendAllText(Report, $"OK {description}\n");
    }

    public static string Main()
    {
        screen = Object.FindAnyObjectByType<WorkbenchScreen>();
        if (!Application.isPlaying || !screen || !screen.GetComponent<Canvas>().enabled ||
            Field<CanvasGroup>("resultGroup").gameObject.activeSelf)
            throw new InvalidOperationException("Открой список рецептов верстака на базе.");
        if (Profile.ActiveProbe != null)
            throw new InvalidOperationException($"Уже идёт проверка {Profile.ActiveProbe}.");

        original = Profile.Current;
        hadSave = PlayerPrefs.HasKey(KeyName);
        saved = PlayerPrefs.GetString(KeyName, "");
        rng = Random.state;
        File.WriteAllText(Report, "START\n");
        recorded = null;
        failSave = false;
        Profile.BeginProbe(Owner, new Profile.Data(), json =>
        {
            if (failSave)
                throw new PlayerPrefsException("Тестовый отказ записи");
            recorded = json;
        });
        EditorApplication.playModeStateChanged += OnPlayState;
        screen.StartCoroutine(Run());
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
            var test = Test();
            while (true)
            {
                bool more;
                try { more = test.MoveNext(); }
                catch (Exception error)
                {
                    File.AppendAllText(Report, "FAIL " + error + "\n");
                    throw;
                }
                if (!more)
                    break;
                yield return test.Current;
            }
            passed = true;
        }
        finally
        {
            Restore();
            if (screen && screen.isActiveAndEnabled)
                Refresh();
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

    static bool Sounds(string clip) => Array.Exists(Object.FindAnyObjectByType<BaseHub>().GetComponents<AudioSource>(),
        source => source.isPlaying && source.clip.name.StartsWith(clip));

    static void Reject(Action craft)
    {
        try { craft(); }
        catch (InvalidOperationException) { return; }
        throw new InvalidOperationException("Успешный крафт на пустом складе.");
    }

    static IEnumerator Test()
    {
        var p = Profile.Current;
        Reject(() => Crafting.Craft(GearRecipe.All[0]));
        Reject(() => Crafting.Craft(Recipe.All[0]));
        Check(p.gear.Count == 0 && p.stash.IsEmpty && recorded == null && PlayerPrefs.GetString(KeyName, "") == saved,
            "На пустом складе нет ни выдачи, ни списания, ни записи");
        p.stash[ItemId.Wood] = 12;
        p.stash[ItemId.Scrap] = 8;
        p.stash[ItemId.Tech] = 2;
        p.setXp[(int)GearSet.Nomads] = Crafting.XpForLevel(3) - 1;
        Refresh();
        var page = Field<RectTransform>("page");
        var make = Field<Button>("makeButton");
        yield return Click(page.Find(Gear.SetName(GearSet.Nomads)).GetComponent<Button>());
        yield return Click(page.Find("Recipe 0").GetComponent<Button>());
        string before = JsonUtility.ToJson(p);
        failSave = true;
        yield return Click(make);
        Check(JsonUtility.ToJson(p) == before && recorded == null && !Field<CanvasGroup>("resultGroup").gameObject.activeSelf &&
            Field<Text>("reason").text.Contains("Не удалось сохранить"), "Отказ записи не списал материалы, не дал вещь и опыт");
        Check(Sounds("TraderError") && !Sounds("WorkbenchCraft"), "Отказ записи звучит как отказ, а не как изготовление");
        failSave = false;
        Check(Field<Text>("detailName").text == Gear.Name(GearKind.NomadChest), "Выбрана туника");
        var target = Center(make);
        yield return Pointer(target, false);
        yield return Pointer(target, true);
        Check(mouse.leftButton.isPressed && Vector2.Distance(mouse.position.ReadValue(), target) < 1,
            "Кнопка мыши зажата над командой изготовления");
        yield return Press(Key.LeftArrow);
        yield return Press(Key.RightArrow);
        yield return Press(Key.Enter);
        yield return Pointer(target, false);
        Check(Field<Text>("detailName").text == Gear.Name(GearKind.NomadBoots) && p.gear.Count == 0 &&
            p.stash[ItemId.Wood] == 12 && p.stash[ItemId.Scrap] == 8 && p.stash[ItemId.Tech] == 2,
            "При смене рецепта во время нажатия материалы не списаны");

        yield return Click(page.Find("Recipe 0").GetComponent<Button>());
        // На 2-м уровне проверяем серую вещь, после перехода на 3-й появится минимум один бонус.
        int seed = 1;
        for (; seed <= 100; seed++)
        {
            Random.InitState(seed);
            if (Random.value >= Crafting.NextChance(2))
                break;
        }
        Check(seed <= 100, "Подобран тестовый результат для перехода от серого к белому");
        Random.InitState(seed);
        yield return Click(make);
        yield return new WaitForSecondsRealtime(0.45f);
        Check(p.gear.Count == 1 && p.gear[0].quality == GearQuality.Gray &&
            Crafting.Level(GearSet.Nomads) == 3 && p.stash[ItemId.Tech] == 1, "Первая выдача и повышение уровня");
        Check(Sounds("WorkbenchCraft") && Sounds("WorkbenchLevelUp"), "Слышны работа молотом и новый уровень комплекта");
        var again = Field<Button>("resultAgain");
        var position = Center(again);
        string first = recorded;
        Check(first == JsonUtility.ToJson(p) && PlayerPrefs.GetString(KeyName, "") == saved,
            "Результат сериализован отдельно от сохранения игрока");
        failSave = true;
        yield return Click(again);
        Check(JsonUtility.ToJson(p) == first && recorded == first && Field<Text>("repeatInfo").text.Contains("не сохранён") &&
            Field<Text>("resultHeading").text.Contains("ПРЕДЫДУЩАЯ"), "Отказ повтора оставил только предыдущую выдачу");
        failSave = false;
        yield return Click(again);
        yield return new WaitForSecondsRealtime(0.45f);
        Check(p.gear.Count == 2 && p.gear[1].buffs.Length > 0 && p.stash.IsEmpty && !again.interactable,
            "Повтор по новым шансам, материалов больше нет");
        Check(Vector2.Distance(position, Center(again)) < 1, "Кнопка повтора осталась на месте");
        yield return Click(again);
        Check(p.gear.Count == 2 && p.stash.IsEmpty, "Недоступный повтор не выдал третью вещь");
        yield return Press(Key.Escape);
        Check(!Field<CanvasGroup>("resultGroup").gameObject.activeSelf, "Возврат к рецептам");

        p.stash[ItemId.Scrap] = 6;
        p.stash[ItemId.Stone] = 4;
        Refresh();
        yield return Click(page.Find("Припасы").GetComponent<Button>());
        yield return Click(page.Find("Recipe 0").GetComponent<Button>());
        before = JsonUtility.ToJson(p);
        failSave = true;
        yield return Click(make);
        Check(JsonUtility.ToJson(p) == before && Field<Text>("reason").text.Contains("Не удалось сохранить"),
            "Отказ записи отменил и расход, и выдачу припасов");
        failSave = false;
        yield return Click(make);
        yield return new WaitForSecondsRealtime(0.4f);
        Check(p.stash[ItemId.RifleAmmo] == Items.PackSize(ItemId.RifleAmmo) && p.stash[ItemId.Scrap] == 3 &&
            p.stash[ItemId.Stone] == 2 && again.interactable, "После ошибки выдана ровно одна партия");
        Check(Sounds("WorkbenchSupply") && !Sounds("WorkbenchCraft"), "Припасы звучат без молота");
        string afterOne = JsonUtility.ToJson(p);
        position = Center(again);
        yield return Pointer(position, false);
        yield return Pointer(position, true);
        // Отпустить кнопку повтора и отменить в одном обновлении Input System.
        InputSystem.QueueStateEvent(mouse, new MouseState { position = position });
        yield return Press(Key.Escape);
        Check(!Field<CanvasGroup>("resultGroup").gameObject.activeSelf && recorded == afterOne &&
            JsonUtility.ToJson(p) == afterOne, "Одновременный Esc отменил повтор без списания");
    }
}
