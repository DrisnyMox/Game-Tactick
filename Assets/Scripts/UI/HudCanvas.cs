using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Слой боевого HUD на Canvas: полосы, заливки и надписи в пикселях экрана от левого верхнего угла, как в IMGUI.
/// Владелец каждый кадр заново перечисляет, что нарисовать, а сетка перестраивается, только если список изменился.
/// IMGUI для этого не годится: движок создаёт строку на каждую надпись в каждом кадре, и от сборки мусора игра дёргается.
/// Всё рисуется одной сеткой из атласа шрифта (заливка — середина глифа «█»): порядок слоёв равен порядку вызовов,
/// и весь слой — один вызов отрисовки.
/// </summary>
[RequireComponent(typeof(CanvasRenderer))]
public sealed class HudCanvas : Graphic
{
    /// <summary>
    /// Порядок слоёв: над карточкой находки и рюкзаком (75), под окнами, загрузкой и счётчиком кадров
    /// </summary>
    public const int FlashOrder = 76, RaidOrder = 77, FeedOrder = 78, ShooterOrder = 79, MedkitOrder = 79;

    const string SolidGlyph = "█";
    const int SolidSize = 32;
    // Счётчики и расстояния всё время дают новые тексты: полный кэш собирается заново
    const int MaxRuns = 256;
    // Поле, в котором генератор раскладывает текст: заведомо больше любой надписи, переносов нет
    const float TextField = 4096f;
    // Сколько раз собрать сетку заново, если атлас шрифта перестроился прямо во время сборки
    const int AtlasRetries = 3;

    // Одна фигура слоя: text == null — заливка прямоугольника, иначе надпись в нём
    struct Command
    {
        public Rect rect;
        public string text;
        public int size;
        public TextAnchor anchor;
        public bool bold;
        public Color32 color;
        public float angle;
        public Vector2 pivot;

        public bool Same(in Command other) => rect == other.rect && text == other.text && size == other.size &&
            anchor == other.anchor && bold == other.bold && color.Equals(other.color) &&
            angle == other.angle && pivot == other.pivot;
    }

    // Глиф относительно точки привязки надписи, y вниз
    struct Glyph
    {
        public Rect rect;
        public Vector2 topLeft, topRight, bottomRight, bottomLeft;
    }

    // Разложенная на глифы надпись. atlas — номер атласа, для которого верны координаты текстуры
    sealed class Run
    {
        public readonly List<Glyph> glyphs = new(32);
        public float width;
        public int atlas = -1;
    }

    readonly struct RunKey : IEquatable<RunKey>
    {
        readonly string text;
        readonly int size;
        readonly TextAnchor anchor;
        readonly bool bold;

        public RunKey(string text, int size, TextAnchor anchor, bool bold)
        {
            this.text = text;
            this.size = size;
            this.anchor = anchor;
            this.bold = bold;
        }

        public bool Equals(RunKey other) =>
            size == other.size && anchor == other.anchor && bold == other.bold && text == other.text;
        public override bool Equals(object other) => other is RunKey key && Equals(key);
        public override int GetHashCode() => (text.GetHashCode() * 31 + size) * 31 + (int)anchor * 2 + (bold ? 1 : 0);
    }

    static readonly Dictionary<RunKey, Run> runs = new();
    // Списки глифов из сброшенного кэша идут в дело снова
    static readonly Stack<Run> spareRuns = new();
    static readonly List<UIVertex> vertices = new();
    static TextGenerator generator;
    static Font hudFont;
    static Material hudMaterial;
    // Растёт, когда шрифт перестраивает атлас: координаты текстуры всех надписей устарели
    static int atlas;
    // Вспышка урона: цвет, в альфе — сила, и кадр, в котором её задали
    static Color flash;
    static int flashFrame = -1;
    // Атлас перестроился из-за надписи, которую слой раскладывает сам: сетку он соберёт заново без подсказки
    static bool generating;

    readonly List<Command> commands = new(64);
    int cursor;
    bool changed;
    float angle;
    Vector2 pivot;
    // Левый верхний угол экрана на Canvas
    Vector2 corner;
    MonoBehaviour owner;
    Action<HudCanvas> draw;

    /// <summary>Прозрачность следующих фигур, 0–1. В начале кадра 1</summary>
    public float Alpha { get; set; }

    public override Texture mainTexture => HudFont.material.mainTexture;

    // Шейдер в Resources: слой собирается кодом, ссылок на шейдер в сценах нет
    public override Material defaultMaterial =>
        hudMaterial ? hudMaterial : hudMaterial = new Material(Resources.Load<Shader>("HudCanvas")) { name = "HUD Canvas" };

    static Font HudFont => hudFont ? hudFont : hudFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        runs.Clear();
        spareRuns.Clear();
        generator = null;
        atlas = 0;
        flashFrame = -1;
        generating = false;
    }

    /// <summary>
    /// Слой в сцене владельца. draw зовётся раз в кадр после всех LateUpdate, когда камера уже на месте;
    /// пока владелец выключен, слой пуст
    /// </summary>
    public static HudCanvas Create(string name, int order, MonoBehaviour owner, Action<HudCanvas> draw)
    {
        var root = new GameObject(name, typeof(RectTransform), typeof(Canvas));
        SceneManager.MoveGameObjectToScene(root, owner.gameObject.scene);
        var canvas = root.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = order;
        // Шейдер слоя сам переводит цвета из гаммы
        canvas.vertexColorAlwaysGammaSpace = true;
        var hud = root.AddComponent<HudCanvas>();
        hud.raycastTarget = false;
        hud.owner = owner;
        hud.draw = draw;
        return hud;
    }

    protected override void OnEnable()
    {
        base.OnEnable();
        Canvas.preWillRenderCanvases += Paint;
        Font.textureRebuilt += Font_TextureRebuilt;
    }

    protected override void OnDisable()
    {
        Canvas.preWillRenderCanvases -= Paint;
        Font.textureRebuilt -= Font_TextureRebuilt;
        base.OnDisable();
    }

    /// <summary>
    /// Вспышка на весь экран. Лежит под метками вылазки и лентой, а они сами на это время подмешивают её цвет:
    /// выходит то же, что вспышка поверх них, но тёмные подложки не наливаются красным
    /// </summary>
    public void Flash(Color color)
    {
        Fill(new Rect(0, 0, Screen.width, Screen.height), color);
        flash = color;
        flashFrame = Time.frameCount;
    }

    void Paint()
    {
        cursor = 0;
        changed = false;
        Alpha = 1f;
        Rotate(0f, default);
        // Владелец и слой выгружаются вместе со сценой в любом порядке
        if (owner && owner.isActiveAndEnabled)
            draw(this);
        if (cursor < commands.Count)
        {
            commands.RemoveRange(cursor, commands.Count - cursor);
            changed = true;
        }
        if (!changed)
            return;
        // Надписи раскладываются до сборки сеток: если атлас перестроится, остальные слои ещё успеют обновиться
        foreach (var command in commands)
            if (command.text != null)
                Lay(command.text, command.size, command.anchor, command.bold);
        SetVerticesDirty();
    }

    void Font_TextureRebuilt(Font rebuilt)
    {
        if (rebuilt != HudFont)
            return;
        atlas++;
        if (generating && CanvasUpdateRegistry.IsRebuildingGraphics())
            return;
        if (CanvasUpdateRegistry.IsRebuildingGraphics())
            UpdateGeometry();
        else
            SetVerticesDirty();
    }

    // ---------- Фигуры ----------

    /// <summary>Повернуть следующие фигуры вокруг точки экрана по часовой стрелке; 0 — без поворота</summary>
    public void Rotate(float degrees, Vector2 around)
    {
        angle = degrees;
        pivot = around;
    }

    public void Fill(Rect rect, Color color) => Add(new Command { rect = rect }, color);

    /// <summary>Тёмная подложка с цветной кромкой слева</summary>
    public void Strip(Rect rect, Color accent, float opacity = 0.9f)
    {
        Fill(rect, new Color(0.028f, 0.079f, 0.107f, opacity));
        Fill(new Rect(rect.x, rect.y, Mathf.Max(2, LoopGui.FontSize * 0.15f), rect.height), accent);
    }

    /// <summary>Надпись в одну или несколько строк. По ширине обрезается краями rect</summary>
    public void Caption(Rect rect, string text, float size, Color color, TextAnchor anchor = TextAnchor.MiddleLeft,
        bool bold = false) =>
        Add(new Command { rect = rect, text = text, size = Mathf.RoundToInt(size), anchor = anchor, bold = bold }, color);

    /// <summary>Надпись по центру с тёмной тенью: читается и на светлом песке, и на небе</summary>
    public void Shadowed(Rect rect, string text, float size, Color color, bool bold = false)
    {
        Caption(new Rect(rect.x + 1.5f, rect.y + 1.5f, rect.width, rect.height), text, size,
            new Color(0f, 0f, 0f, 0.75f * color.a), TextAnchor.MiddleCenter, bold);
        Caption(rect, text, size, color, TextAnchor.MiddleCenter, bold);
    }

    /// <summary>Ширина надписи в пикселях</summary>
    public float Width(string text, float size, TextAnchor anchor = TextAnchor.MiddleCenter) =>
        Lay(text, Mathf.RoundToInt(size), anchor, false).width;

    void Add(Command command, Color color)
    {
        // Слой вспышки рисуется раньше или позже этого: в худшем случае её цвет опоздает на кадр
        if (canvas.sortingOrder is RaidOrder or FeedOrder && Time.frameCount - flashFrame <= 1)
        {
            float alpha = color.a;
            color = Color.Lerp(color, flash, flash.a);
            color.a = alpha;
        }
        color.a *= Alpha;
        command.color = color;
        command.angle = angle;
        command.pivot = pivot;
        if (cursor == commands.Count)
        {
            commands.Add(command);
            changed = true;
        }
        else if (!commands[cursor].Same(command))
        {
            commands[cursor] = command;
            changed = true;
        }
        cursor++;
    }

    // ---------- Раскладка текста ----------

    static Run Lay(string text, int size, TextAnchor anchor, bool bold)
    {
        var key = new RunKey(text, size, anchor, bold);
        if (!runs.TryGetValue(key, out var run))
        {
            if (runs.Count >= MaxRuns)
            {
                foreach (var old in runs.Values)
                    spareRuns.Push(old);
                runs.Clear();
            }
            run = spareRuns.Count > 0 ? spareRuns.Pop() : new Run();
            run.atlas = -1;
            runs.Add(key, run);
        }
        if (run.atlas != atlas)
            Generate(run, text, size, anchor, bold);
        return run;
    }

    static void Generate(Run run, string text, int size, TextAnchor anchor, bool bold)
    {
        var settings = new TextGenerationSettings
        {
            font = HudFont,
            fontSize = size,
            fontStyle = bold ? FontStyle.Bold : FontStyle.Normal,
            color = Color.white,
            lineSpacing = 1f,
            scaleFactor = 1f,
            textAnchor = anchor,
            pivot = Text.GetTextAnchorPivot(anchor),
            generationExtents = new Vector2(TextField, TextField),
            horizontalOverflow = HorizontalWrapMode.Overflow,
            verticalOverflow = VerticalWrapMode.Overflow,
            generateOutOfBounds = true,
            updateBounds = true
        };
        generator ??= new TextGenerator();
        // Номер берётся до раскладки: если атлас перестроится во время неё, надпись разложится ещё раз
        run.atlas = atlas;
        generating = true;
        generator.Invalidate();
        generator.Populate(text, settings);
        generating = false;
        run.width = generator.rectExtents.width;
        generator.GetVertices(vertices);
        run.glyphs.Clear();
        for (int i = 0; i + 3 < vertices.Count; i += 4)
        {
            var topLeft = vertices[i];
            var bottomRight = vertices[i + 2];
            var rect = Rect.MinMaxRect(topLeft.position.x, -topLeft.position.y, bottomRight.position.x, -bottomRight.position.y);
            // Пробелы и конец строки
            if (rect.width <= 0f || rect.height <= 0f)
                continue;
            run.glyphs.Add(new Glyph
            {
                rect = rect,
                topLeft = topLeft.uv0,
                topRight = vertices[i + 1].uv0,
                bottomRight = bottomRight.uv0,
                bottomLeft = vertices[i + 3].uv0
            });
        }
    }

    // ---------- Сетка ----------

    protected override void OnPopulateMesh(VertexHelper mesh)
    {
        // Один раз на сетку: вершин сотни, а rect каждый раз спрашивает движок
        var area = rectTransform.rect;
        corner = new Vector2(area.xMin, area.yMax);
        int built, tries = 0;
        do
        {
            built = atlas;
            mesh.Clear();
            var solid = Lay(SolidGlyph, SolidSize, TextAnchor.MiddleCenter, false).glyphs[0];
            var solidPoint = (solid.topLeft + solid.bottomRight) * 0.5f;
            foreach (var command in commands)
                if (command.text == null)
                    AddQuad(mesh, command, command.rect, solidPoint, solidPoint, solidPoint, solidPoint);
                else
                    AddText(mesh, command);
        }
        while (built != atlas && ++tries < AtlasRetries);
    }

    void AddText(VertexHelper mesh, in Command command)
    {
        var align = Text.GetTextAnchorPivot(command.anchor);
        var bounds = command.rect;
        var origin = new Vector2(bounds.x + bounds.width * align.x, bounds.y + bounds.height * (1f - align.y));
        foreach (var glyph in Lay(command.text, command.size, command.anchor, command.bold).glyphs)
        {
            var rect = glyph.rect;
            rect.position += origin;
            if (command.angle != 0f)
            {
                AddQuad(mesh, command, rect, glyph.topLeft, glyph.topRight, glyph.bottomRight, glyph.bottomLeft);
                continue;
            }
            // Глиф стоит ровно на пикселях, иначе буквы мылятся
            rect.position = new Vector2(Mathf.Floor(rect.x + 0.5f), Mathf.Floor(rect.y + 0.5f));
            float left = Mathf.Max(rect.xMin, bounds.xMin), right = Mathf.Min(rect.xMax, bounds.xMax);
            if (left >= right)
                continue;
            float from = (left - rect.xMin) / rect.width, to = (right - rect.xMin) / rect.width;
            AddQuad(mesh, command, Rect.MinMaxRect(left, rect.yMin, right, rect.yMax),
                Vector2.Lerp(glyph.topLeft, glyph.topRight, from), Vector2.Lerp(glyph.topLeft, glyph.topRight, to),
                Vector2.Lerp(glyph.bottomLeft, glyph.bottomRight, to), Vector2.Lerp(glyph.bottomLeft, glyph.bottomRight, from));
        }
    }

    void AddQuad(VertexHelper mesh, in Command command, Rect rect, Vector2 topLeft, Vector2 topRight,
        Vector2 bottomRight, Vector2 bottomLeft)
    {
        int first = mesh.currentVertCount;
        mesh.AddVert(ToCanvas(command, rect.xMin, rect.yMin), command.color, topLeft);
        mesh.AddVert(ToCanvas(command, rect.xMax, rect.yMin), command.color, topRight);
        mesh.AddVert(ToCanvas(command, rect.xMax, rect.yMax), command.color, bottomRight);
        mesh.AddVert(ToCanvas(command, rect.xMin, rect.yMax), command.color, bottomLeft);
        mesh.AddTriangle(first, first + 1, first + 2);
        mesh.AddTriangle(first + 2, first + 3, first);
    }

    // Пиксели экрана от левого верхнего угла, y вниз → точка на Canvas
    Vector3 ToCanvas(in Command command, float x, float y)
    {
        if (command.angle != 0f)
        {
            float radians = command.angle * Mathf.Deg2Rad, sin = Mathf.Sin(radians), cos = Mathf.Cos(radians);
            float dx = x - command.pivot.x, dy = y - command.pivot.y;
            x = command.pivot.x + dx * cos - dy * sin;
            y = command.pivot.y + dx * sin + dy * cos;
        }
        return new Vector3(corner.x + x, corner.y - y);
    }
}
