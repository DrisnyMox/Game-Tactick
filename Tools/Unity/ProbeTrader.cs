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

// Запуск в Play Mode на базе с закрытыми окнами. Ввод и профиль временные, отчёт в Temp/TraderRegression.txt.
public static class ProbeTrader
{
    const string Report = "Temp/TraderRegression.txt";
    const string KeyName = "Profile.v1";
    const BindingFlags Fields = BindingFlags.NonPublic | BindingFlags.Instance;
    const string Owner = nameof(ProbeTrader);
    static BaseHub screen;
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

    static T Field<T>(string name) => (T)typeof(BaseHub).GetField(name, Fields).GetValue(screen);
    static AudioSource Voice(string field = "current")
    {
        var sounds = Field<object>("traderAudio");
        return (AudioSource)sounds.GetType().GetField(field, Fields).GetValue(sounds);
    }

    static void CheckSound(string cue, string field = "current")
    {
        var source = Voice(field);
        Check(source.clip && source.clip.name == "Trader" + cue && source.clip.loadState == AudioDataLoadState.Loaded &&
            source.spatialBlend == 0 && !source.playOnAwake && source.isActiveAndEnabled, "Сигнал " + cue);
    }

    static void Check(bool passed, string description)
    {
        if (!passed)
            throw new InvalidOperationException(description);
        File.AppendAllText(Report, $"OK {description}\n");
    }

    public static string Main()
    {
        screen = Object.FindAnyObjectByType<BaseHub>();
        if (!Application.isPlaying || !screen || LoopGui.ModalOpen)
            throw new InvalidOperationException(nameof(BaseHub));
        if (Profile.ActiveProbe != null)
            throw new InvalidOperationException($"Уже идёт проверка {Profile.ActiveProbe}.");

        original = Profile.Current;
        hadSave = PlayerPrefs.HasKey(KeyName);
        saved = PlayerPrefs.GetString(KeyName, "");
        rng = Random.state;
        File.WriteAllText(Report, "START\n");
        recorded = null;
        failSave = false;
        Profile.BeginProbe(Owner, JsonUtility.FromJson<Profile.Data>(JsonUtility.ToJson(original)), json =>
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
        if (screen && Field<BaseStation>("open") is { Kind: BaseStation.StationKind.Trader })
            typeof(BaseHub).GetMethod("Close", Fields).Invoke(screen, null);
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
            if (screen && player)
                MovePlayer(start);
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
        try { File.WriteAllBytes($"Temp/Trader{name}.png", frame.EncodeToPNG()); }
        finally { Object.Destroy(frame); }
    }

    static GameObject player;
    static Vector3 start;
    static void MovePlayer(Vector3 target)
    {
        var controller = player.GetComponent<CharacterController>();
        controller.enabled = false;
        player.transform.position = target;
        controller.enabled = true;
    }

    static IEnumerator Test()
    {
        player = Field<GameObject>("player");
        start = player.transform.position;
        var trader = Array.Find(Field<BaseStation[]>("stations"), s => s.Kind == BaseStation.StationKind.Trader);
        MovePlayer(trader.transform.position + Vector3.left * 1.4f);
        var p = Profile.Current;
        p.credits = 30;
        p.stash.Clear();
        p.stash[ItemId.Wood] = 14;
        p.stash[ItemId.Tech] = 4;
        yield return null;
        yield return Press(Key.E);
        yield return new WaitForSecondsRealtime(0.45f);
        var root = screen.transform.Find("Trader Canvas/Backdrop/Page");
        Check(root && root.gameObject.activeInHierarchy && LoopGui.ModalOpen, "E открывает торговца");
        CheckSound("Select", "controls");
        var initialVoice = Voice();
        Button Btn(string path) => root.Find(path).GetComponent<Button>();
        string Caption(string path) => root.Find(path).GetComponent<Text>().text;
        var ok = Btn("Deal/Confirm");
        var undo = Btn("History/Undo");
        var ammo = Items.AmmoFor(Profile.WornIn(GearSlot.Weapon).kind);
        Check(Caption("Deal/Item") == Items.Name(ammo), "Выбраны патроны для оружия в руках");
        File.AppendAllText(Report, $"Game View {Screen.width} × {Screen.height}, кадр {Time.frameCount}\n");
        yield return Capture("Buy");
        yield return Click(Btn("Offers/LauncherAmmo"));
        yield return new WaitForSecondsRealtime(0.4f);
        yield return Capture("Long");
        yield return Click(Btn("Offers/RifleAmmo"));
        var target = Center(ok);
        yield return Pointer(target, false);
        yield return Pointer(target, true);
        yield return Press(Key.LeftArrow);
        yield return Press(Key.DownArrow);
        Check(Caption("Deal/Item") == Items.Name(ItemId.RifleAmmo), "Фокус не меняет выбор");
        yield return Press(Key.Enter);
        yield return Pointer(target, false);
        Check(Caption("Deal/Item") == Items.Name(ItemId.HeavyAmmo) && recorded == null,
            "Смена товара при зажатой кнопке мыши отменила нажатие");
        yield return Click(Btn("Offers/RifleAmmo"));
        yield return Click(Btn("Deal/More"));
        Check(Caption("Deal/Count") == "2" && p.credits == 30 && recorded == null, "Две пачки без списания");
        Check(Voice() == initialVoice && Voice("controls").pitch > 1f, "Изменение количества без звука сделки");
        string before = JsonUtility.ToJson(p);
        failSave = true;
        yield return Click(ok);
        Check(recorded == null && JsonUtility.ToJson(p) == before && Caption("Deal/Reason").Contains("Не удалось"),
            "Отказ записи не изменил склад и баланс");
        CheckSound("Error");
        failSave = false;
        yield return Pointer(Center(Btn("Offers/HeavyAmmo")), false);
        yield return Pointer(Center(Btn("Offers/ShotgunAmmo")), false);
        yield return Pointer(Center(Btn("Offers/Medkit")), false);
        yield return Click(ok);
        Check(p.credits == 6 && p.stash[ItemId.RifleAmmo] == 60 && recorded == JsonUtility.ToJson(p) &&
            !ok.interactable && Caption("Deal/Reason").Contains("6 кр."), "Наведение не сменило покупку, видна нехватка кредитов");
        CheckSound("Buy");
        var purchase = Voice();
        yield return new WaitForSecondsRealtime(0.1f);
        yield return Capture("FX");
        yield return Click(ok);
        Check(p.credits == 6, "Повторная покупка без денег невозможна");
        Check(Voice() == purchase, "Недоступная кнопка не запустила новый звук");
        var sell = Btn("Sell");
        yield return Click(sell);
        yield return Click(Btn("Sales/Tech"));
        yield return Click(undo);
        Check(before == JsonUtility.ToJson(p) && !undo.gameObject.activeSelf, "Возврат покупки с другой вкладки");
        CheckSound("Undo");
        yield return Click(Btn("Deal/Maximum"));
        Check(p.stash[ItemId.Tech] == 4 && Caption("Deal/Count") == "4", "Все лишь выбирает количество");
        yield return new WaitForSecondsRealtime(0.45f);
        yield return Capture("Sell");
        yield return Pointer(Center(Btn("Sales/Medkit")), false);
        yield return Click(ok);
        Check(p.stash[ItemId.Tech] == 0 && p.credits == 70 && recorded == JsonUtility.ToJson(p) && !ok.interactable,
            "Продажа всего запаса электроники и блокировка пустого склада");
        CheckSound("Sell");
        failSave = true;
        yield return Click(undo);
        Check(p.credits == 70 && p.stash[ItemId.Tech] == 0 && undo.gameObject.activeSelf, "Отказ записи при отмене сохраняет сделку");
        CheckSound("Error");
        failSave = false;
        yield return Click(undo);
        Check(before == JsonUtility.ToJson(p), "Отмена продажи");
        CheckSound("Undo");
        yield return Click(ok);
        Check(p.credits == 40 && p.stash[ItemId.Tech] == 3, "Продажа одной штуки");
        CheckSound("Sell");
        var sold = Voice();
        yield return Pointer(target, true);
        InputSystem.QueueStateEvent(mouse, new MouseState { position = target });
        yield return Press(Key.Escape);
        yield return new WaitForSecondsRealtime(0.3f);
        Check(!LoopGui.ModalOpen && !root.gameObject.activeInHierarchy && p.credits == 40 &&
            p.stash[ItemId.Tech] == 3, "Одновременный Esc закрывает окно без списания");
        Check(Voice() == sold && sold.isActiveAndEnabled, "Закрытие не перезапускает и не отключает источник сделки");
        p.stash.Clear();
        p.credits = 0;
        yield return Press(Key.E);
        yield return new WaitForSecondsRealtime(0.35f);
        Check(LoopGui.ModalOpen && !undo.gameObject.activeSelf && !ok.interactable, "Повторный вход без истории и кредитов");
        yield return Click(sell);
        Check(!ok.interactable, "Пустой склад");
        yield return new WaitForSecondsRealtime(0.4f);
        yield return Capture("Empty");
        yield return Press(Key.E);
        yield return new WaitForSecondsRealtime(0.3f);
        Check(!LoopGui.ModalOpen, "Закрытие по E");
        p.stash[ItemId.Wood] = 123456;
        p.credits = 987654;
        yield return Press(Key.E);
        yield return new WaitForSecondsRealtime(0.3f);
        yield return Click(sell);
        yield return Click(Btn("Deal/Maximum"));
        yield return Click(Btn("Deal/Less"));
        yield return new WaitForSecondsRealtime(0.35f);
        yield return Capture("Bulk");
        yield return Click(ok);
        Check(p.stash[ItemId.Wood] == 1 && p.credits == 1111109, "Частичная продажа большого запаса");
        yield return Click(Btn("Close"));
        yield return new WaitForSecondsRealtime(0.3f);
        Check(!LoopGui.ModalOpen, "Закрытие мышью");
    }
}
