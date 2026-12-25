using StarterAssets;
using UnityEngine.UI;
using static BaseScreenUI;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering.Universal;

/// <summary>
/// Меню настроек на Canvas. Открывается и закрывается по Esc (и кнопкой «Продолжить»).
/// Пока меню открыто, игра стоит (Time.timeScale = 0), ввод игрока выключен, курсор свободен.
/// Под экраном загрузки (ArenaLoadingScreen) меню не открывается: тот сам держит паузу.
///
/// Динамические тени: камера перестаёт рисовать карты теней (UniversalAdditionalCameraData.renderShadows),
/// свет и материалы не меняются. Выбор хранится в PlayerPrefs и ставится при запуске.
/// Canvas, переключатель и EventSystem собирает Tools/Unity/SetupSettingsMenu.cs.
/// </summary>
public class SettingsMenu : MonoBehaviour
{
    const string ShadowsKey = "Settings.DynamicShadows";

    /// <summary>
    /// Меню открыто. Надписи OnGUI рисуются поверх любого Canvas, поэтому их скрипты сами не рисуют,
    /// пока оно открыто; ArenaTestController не берёт клики и клавиши
    /// </summary>
    public static bool IsOpen { get; private set; }

    [SerializeField] Canvas canvas;
    [SerializeField] UnityEngine.UI.Toggle shadowsToggle;
    [SerializeField] UnityEngine.UI.Button resumeButton;
    [Header("Игрок")]
    [SerializeField] PlayerInput playerInput;
    [SerializeField] StarterAssetsInputs playerInputs;
    [SerializeField] SurvivorShooter playerShooter;

    UniversalAdditionalCameraData cameraData;
    Text state;
    Image knob;
    float targetX;
    RectTransform panel;
    CanvasGroup fade;
    float opened;
    float pausedTimeScale = 1f;

    // Play Mode входит без перезагрузки домена (Enter Play Mode Settings): флаг прошлого запуска сам не обнуляется
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => IsOpen = false;

    void Awake()
    {
        Build();
        cameraData = Camera.main.GetUniversalAdditionalCameraData();

        bool shadows = PlayerPrefs.GetInt(ShadowsKey, 1) == 1;
        shadowsToggle.SetIsOnWithoutNotify(shadows);
        ApplyShadows(shadows);
        shadowsToggle.onValueChanged.AddListener(ShadowsToggle_Changed);
        resumeButton.onClick.AddListener(Close);

        canvas.enabled = false;
    }

    void OnDestroy()
    {
        // Выход из Play Mode при открытом меню: флаг и пауза не должны остаться следующему запуску
        if (!IsOpen)
            return;
        IsOpen = false;
        Time.timeScale = pausedTimeScale;
    }

    void Update()
    {
        if (IsOpen && knob.rectTransform.anchoredPosition.x != targetX)
        {
            var rect = knob.rectTransform;
            rect.anchoredPosition = new Vector2(Mathf.MoveTowards(rect.anchoredPosition.x, targetX,
                320 * Time.unscaledDeltaTime), -6);
        }
        if (IsOpen && fade.alpha < 1)
        {
            fade.alpha = WorkbenchScreen.EaseOut((Time.unscaledTime - opened) / 0.2f);
            panel.anchoredPosition = Vector2.down * (1 - fade.alpha) * 30;
        }
        if (Keyboard.current?.escapeKey.wasPressedThisFrame != true)
            return;
        if (IsOpen)
        {
            Close();
            return;
        }
        if (RaidDirector.Current && RaidDirector.Current.TryCloseBackpack())
            return;
        // Под окном базы или итогом вылазки меню не открывается: они сами держат ввод игрока
        if (!ArenaLoadingScreen.IsShown && !LoopGui.ModalOpen && LoopGui.ClosedFrame != Time.frameCount)
            Open();
    }

    void Open()
    {
        IsOpen = true;
        opened = Time.unscaledTime;
        fade.alpha = 0;
        canvas.enabled = true;
        pausedTimeScale = Time.timeScale;
        Time.timeScale = 0f;

        // Ввод игрока выключен: клик по меню не стреляет, мышь не крутит камеру.
        // Зажатые кнопки сбрасываются, иначе после меню персонаж шёл бы и стрелял сам
        playerInput.DeactivateInput();
        playerInputs.MoveInput(Vector2.zero);
        playerInputs.LookInput(Vector2.zero);
        playerInputs.JumpInput(false);
        playerInputs.SprintInput(false);
        playerShooter.AimInput = false;
        playerShooter.FireInput = false;

        // StarterAssetsInputs снова захватывает курсор, когда окно получает фокус: пока меню открыто, не даём
        playerInputs.cursorLocked = false;
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
    }

    void Close()
    {
        IsOpen = false;
        canvas.enabled = false;
        Time.timeScale = pausedTimeScale;

        playerInput.ActivateInput();
        playerInputs.cursorLocked = true;
        Cursor.lockState = CursorLockMode.Locked;
    }

    void ShadowsToggle_Changed(bool value)
    {
        ApplyShadows(value);
        PlayerPrefs.SetInt(ShadowsKey, value ? 1 : 0);
        PlayerPrefs.Save();
    }

    void ApplyShadows(bool value)
    {
        cameraData.renderShadows = value;
        state.text = value ? "Вкл." : "Выкл.";
        state.color = knob.color = value ? Accent : Muted;
        targetX = value ? 48 : 6;
        if (!IsOpen)
            knob.rectTransform.anchoredPosition = new Vector2(targetX, -6);
    }

    void Build()
    {
        ScaleCanvas(canvas);
        canvas.sortingOrder = 108;
        canvas.transform.Find("Dim").GetComponent<Image>().color = new Color32(3, 12, 20, 195);
        panel = (RectTransform)resumeButton.transform.parent;
        panel.sizeDelta = new Vector2(782, 544);
        panel.pivot = panel.anchorMin = panel.anchorMax = Vector2.one * 0.5f;
        fade = panel.gameObject.AddComponent<CanvasGroup>();
        var plate = panel.GetComponent<Image>();
        plate.sprite = null;
        plate.color = Panel;
        Block("Rule", panel, new Rect(0, 0, 782, 4), Accent);
        Block("Pause left", panel, new Rect(43, 49, 13, 50), Accent);
        Block("Pause right", panel, new Rect(67, 49, 13, 50), Accent);
        var title = panel.Find("Title").GetComponent<Text>();
        Position(title.rectTransform, new Rect(106, 31, 620, 82));
        title.text = "ПАУЗА";
        title.fontSize = 45;
        title.fontStyle = FontStyle.Bold;
        title.color = Ink;
        title.alignment = TextAnchor.MiddleLeft;
        Label("Group", panel, new Rect(42, 133, 690, 42), "ГРАФИКА", 21, Muted, bold: true);

        var toggle = (RectTransform)shadowsToggle.transform;
        Position(toggle, new Rect(42, 188, 698, 128));
        var box = (Image)shadowsToggle.targetGraphic;
        box.color = Background;
        Position(box.rectTransform, new Rect(586, 41, 88, 46));
        shadowsToggle.graphic.enabled = false;
        shadowsToggle.graphic = null;
        knob = Block("Switch", box.rectTransform, new Rect(6, 6, 34, 34), Accent);
        knob.sprite = box.sprite;
        knob.type = Image.Type.Sliced;
        var target = toggle.gameObject.AddComponent<Image>();
        shadowsToggle.targetGraphic = target;
        target.color = Color.white;
        var colors = shadowsToggle.colors;
        colors.normalColor = Surface;
        colors.highlightedColor = colors.selectedColor = new Color32(39, 72, 81, 255);
        colors.pressedColor = Border;
        shadowsToggle.colors = colors;
        var label = toggle.Find("Label").GetComponent<Text>();
        Position(label.rectTransform, new Rect(22, 16, 455, 49));
        label.fontSize = 28;
        label.fontStyle = FontStyle.Bold;
        label.color = Ink;
        label.text = "Динамические тени";
        Label("Cost", toggle, new Rect(22, 64, 575, 46), "Отключи, если игра подтормаживает.", 23, Muted);
        state = Label("State", toggle, new Rect(444, 0, 122, 128), "", 26, Accent, TextAnchor.MiddleRight, true);
        Emblem(panel, EquipmentGlyph.Kind.Check, new Rect(44, 344, 33, 33), Accent);
        Label("Save", panel, new Rect(90, 331, 625, 58), "Настройка сохраняется автоматически.", 22, Muted);

        Position((RectTransform)resumeButton.transform, new Rect(42, 422, 698, 80));
        resumeButton.image.sprite = null;
        resumeButton.image.color = Accent;
        var resume = resumeButton.GetComponentInChildren<Text>();
        resume.text = "Продолжить    [Esc]";
        resume.fontSize = 28;
        resume.fontStyle = FontStyle.Bold;
        resume.color = Background;
        WorkbenchScreen.BindPress(resumeButton, resume);
    }
}
