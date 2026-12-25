using UnityEngine;
using UnityEngine.UI;
using static BaseScreenUI;

/// <summary>
/// Экран загрузки на Canvas: закрывает игру, пока генерируется карта (VoxelArena.StartGeneration) и собирается
/// её NavMesh, и показывает шаг и общий процент. Полоса: первая доля generationShare — генерация карты
/// (VoxelArena.GenerationProgress), остальное — NavMesh (ArenaNavMesh.FullBuildProgress).
/// Пока экран открыт, игра стоит (Time.timeScale = 0): персонажи не падают сквозь недостроенную землю,
/// а боты не ищут путь без NavMesh. Открывается и на новую карту (G и кнопка «Новая карта»).
/// Canvas и надписи собирает Tools/Unity/SetupLoadingScreen.cs.
/// </summary>
public class ArenaLoadingScreen : MonoBehaviour
{
    /// <summary>
    /// Экран загрузки открыт. Надписи OnGUI (счёт, лента убийств, патроны) рисуются поверх любого Canvas,
    /// поэтому их скрипты сами не рисуют, пока он открыт
    /// </summary>
    public static bool IsShown { get; private set; }

    [SerializeField] VoxelArena arena;
    [SerializeField] ArenaNavMesh navMesh;
    [SerializeField] Canvas canvas;
    [Tooltip("Заполненная часть полосы: её правый край ставится по прогрессу")]
    [SerializeField] RectTransform barFill;
    [SerializeField] UnityEngine.UI.Text stageLabel;
    [Tooltip("Доля полосы на генерацию карты, остальное — на сборку NavMesh")]
    [SerializeField, Range(0f, 1f)] float generationShare = 0.3f;

    RectTransform sweep;
    Text area, percentLabel, hint;
    ArenaShape? shape;
    int tip = -1;
    float started;
    static readonly string[] Tips =
    {
        "Ищи зелёный луч. Для эвакуации оставайся в круге 10 секунд.",
        "Удерживай E у ценного ящика. Шум привлечёт рейдеров.",
        "Tab открывает рюкзак. Пока ты смотришь добычу, бой продолжается."
    };
    bool shown;
    float pausedTimeScale = 1f;
    string shownStage;
    int shownPercent = -1;

    // Play Mode входит без перезагрузки домена (Enter Play Mode Settings): флаг прошлого запуска сам не обнуляется
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => IsShown = false;

    void Awake()
    {
        // До первой генерации земли нет: экран с самого первого кадра, до первого шага физики
        Build();
        Show(true);
    }

    void Update()
    {
        bool generating = arena.Layout == null || arena.IsGenerating;
        // Рейдеры и ящики расставляются несколько кадров: до этого рейдеры стоят в углу карты. В SampleScene вылазки нет
        var raid = RaidDirector.Current;
        bool loading = generating || !navMesh.HasNavMesh || (raid != null && !raid.Populated);
        if (loading != shown)
            Show(loading);
        if (!loading)
            return;

        if (shape != arena.Shape)
        {
            shape = arena.Shape;
            area.text = RaidMapScreen.RegionName(arena.Shape);
        }
        float elapsed = Time.unscaledTime - started;
        sweep.localRotation = Quaternion.Euler(0, 0, -elapsed * 86);
        int index = Mathf.FloorToInt(elapsed / 4f) % Tips.Length;
        if (tip != index)
        {
            tip = index;
            hint.text = raid ? Tips[index] : "Открой настройки по Esc, чтобы изменить качество теней.";
        }

        string stage;
        float progress;
        if (generating)
        {
            // До Start арены генерация ещё не началась
            stage = "Создаём ландшафт";
            progress = arena.GenerationProgress * generationShare;
        }
        else
        {
            stage = navMesh.HasNavMesh ? "Размещаем рейдеров и добычу" : "Прокладываем маршруты";
            float end = raid ? 0.95f : 1f;
            progress = navMesh.HasNavMesh ? end : Mathf.Lerp(generationShare, end, navMesh.FullBuildProgress);
        }

        progress = Mathf.Clamp(progress, 0f, 0.99f);
        barFill.anchorMax = new Vector2(progress, 1f);

        // Текст пересобирается, только когда меняется: новая строка в каждом кадре выделяла бы память
        int percent = Mathf.FloorToInt(progress * 100f);
        if (percent == shownPercent && stage == shownStage)
            return;
        shownPercent = percent;
        shownStage = stage;
        stageLabel.text = stage;
        percentLabel.text = $"{percent}%";
    }

    void Build()
    {
        ScaleCanvas(canvas);
        var root = (RectTransform)canvas.transform;
        root.Find("Background").GetComponent<Image>().color = Background;
        var page = Place("Route", root, new Rect(0, 0, 1080, 660));
        page.anchorMin = page.anchorMax = page.pivot = Vector2.one * 0.5f;
        page.anchoredPosition = Vector2.zero;
        for (int i = 0; i <= 18; i++)
        {
            Block("Meridian", page, new Rect(i * 60, 0, 1, 360), Panel);
            if (i <= 6) Block("Parallel", page, new Rect(0, i * 60, 1080, 1), Panel);
        }
        sweep = Emblem(page, EquipmentGlyph.Kind.Radar, new Rect(372, 12, 336, 336), Accent).rectTransform;
        WorkbenchScreen.CenterPivot(sweep);
        Emblem(page, EquipmentGlyph.Kind.Crest, new Rect(470, 110, 140, 140), Ink);
        area = root.Find("Title").GetComponent<Text>();
        area.transform.SetParent(page, false);
        Position(area.rectTransform, new Rect(0, 378, 1080, 86));
        area.fontSize = 55;
        area.fontStyle = FontStyle.Bold;
        area.color = Ink;
        var bar = (RectTransform)barFill.parent;
        bar.SetParent(page, false);
        Position(bar, new Rect(0, 544, 1080, 12));
        bar.GetComponent<Image>().color = Surface;
        barFill.GetComponent<Image>().color = Accent;
        stageLabel.transform.SetParent(page, false);
        Position(stageLabel.rectTransform, new Rect(0, 476, 900, 55));
        stageLabel.color = Accent;
        stageLabel.fontSize = 27;
        stageLabel.alignment = TextAnchor.MiddleLeft;
        percentLabel = Label("Progress", page, new Rect(910, 476, 170, 55), "", 29, Ink, TextAnchor.MiddleRight, true);
        hint = Label("Tip", page, new Rect(0, 593, 1080, 62), "", 25, Muted, TextAnchor.MiddleCenter);
    }

    void OnDestroy()
    {
        // Выход из Play Mode посреди загрузки: статический флаг и пауза не должны остаться следующему запуску
        // Canvas при выгрузке сцены уже может быть уничтожен: его не трогаем
        if (!shown)
            return;
        IsShown = false;
        FrameBudget.Loading = false;
        Time.timeScale = pausedTimeScale;
    }

    void Show(bool value)
    {
        shown = value;
        IsShown = value;
        FrameBudget.Loading = value;
        canvas.enabled = value;
        if (value)
        {
            started = Time.unscaledTime;
            shownPercent = tip = -1;
            barFill.anchorMax = Vector2.up;
            pausedTimeScale = Time.timeScale;
            Time.timeScale = 0f;
        }
        else
        {
            Time.timeScale = pausedTimeScale;
        }
    }
}
