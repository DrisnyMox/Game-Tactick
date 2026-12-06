using UnityEngine;
using Button = UnityEngine.UI.Button;
using CanvasScaler = UnityEngine.UI.CanvasScaler;
using GraphicRaycaster = UnityEngine.UI.GraphicRaycaster;
using Image = UnityEngine.UI.Image;
using Navigation = UnityEngine.UI.Navigation;
using RawImage = UnityEngine.UI.RawImage;
using Text = UnityEngine.UI.Text;

public sealed partial class RaidMapScreen
{
    static readonly Vector2 ReferenceSize = new(1600, 900);
    static readonly Color Background = new Color32(10, 22, 28, 255);
    static readonly Color Panel = new Color32(16, 32, 39, 255);
    static readonly Color Surface = new Color32(24, 46, 54, 255);
    static readonly Color Border = new Color32(60, 91, 98, 255);
    static readonly Color Ink = new Color32(237, 248, 242, 255);
    static readonly Color Muted = new Color32(166, 194, 192, 255);
    static readonly Color Accent = new Color32(126, 224, 202, 255);
    static readonly Color Warning = new Color32(255, 185, 124, 255);

    void BuildScreen()
    {
        screen = new GameObject("Raid Map Canvas", typeof(RectTransform), typeof(Canvas),
            typeof(CanvasScaler), typeof(GraphicRaycaster));
        screen.SetActive(false);
        screen.transform.SetParent(transform, false);
        var canvas = screen.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 110;
        var scaler = screen.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
        scaler.referenceResolution = ReferenceSize;

        var background = Fullscreen("Backdrop", (RectTransform)screen.transform, Background);
        var page = new GameObject("Page", typeof(RectTransform)).GetComponent<RectTransform>();
        page.SetParent(background.rectTransform, false);
        page.anchorMin = page.anchorMax = new Vector2(0.5f, 0.5f);
        page.sizeDelta = ReferenceSize;
        Layout(page);
        tabOrder = new[] { regions[0].Marker, regions[1].Marker, prepare, showRules, back };
    }

    void Layout(RectTransform page)
    {
        Label("Title", page, new Rect(56, 49, 940, 60), "Карта вылазок", 49, Ink, bold: true);
        back = Control("Back", page, new Rect(1344, 56, 200, 48), "Назад  [E]", Close);
        Block("Header line", page, new Rect(56, 121, 1488, 2), Border);

        Block("Map frame", page, new Rect(55, 149, 938, 626), Border);
        var map = Picture("Chart", page, new Rect(56, 150, 936, 624), chart);
        var mapBounds = map.rectTransform.sizeDelta;
        foreach (var region in regions)
            BuildMarker(map.rectTransform, region, Vector2.Scale(mapBounds, region.Position));

        var panel = Block("Briefing", page, new Rect(1016, 150, 528, 624), Panel).rectTransform;
        Block("Preview frame", panel, new Rect(23, 19, 482, 208), Border);
        preview = Picture("Preview", panel, new Rect(24, 20, 480, 206), null);
        // Превью сняты в 2:1. Кадр вписан по ширине с симметричной обрезкой сверху и снизу.
        const float previewHeight = 206f * 2f / 480f;
        preview.uvRect = new Rect(0f, (1f - previewHeight) * 0.5f, 1f, previewHeight);

        regionName = Label("Region name", panel, new Rect(24, 239, 480, 50), "", 37, Ink, bold: true);
        regionTerrain = Label("Terrain", panel, new Rect(24, 294, 480, 62), "", 24, Ink,
            TextAnchor.UpperLeft, wrap: true);
        Label("Loot heading", panel, new Rect(24, 365, 480, 25), "Где искать добычу", 19, Muted);
        regionSites = Label("Loot locations", panel, new Rect(24, 391, 480, 35), "", 24, Accent, bold: true);

        Block("Briefing line", panel, new Rect(24, 443, 480, 1), Border);
        ammo = Label("Ammunition", panel, new Rect(24, 454, 480, 31), "", 22, Ink, bold: true);
        Label("Preparation", panel, new Rect(24, 486, 480, 25), "Доступен бесплатный комплект.", 18, Muted);
        Label("Valuable cache", panel, new Rect(24, 518, 480, 28),
            "Янтарный сигнал отмечает ящик под охраной.", 18, RaidCache.SignalColor);
        prepare = Control("Prepare gear", panel, new Rect(24, 560, 480, 48), "К снаряжению", OpenPreparation,
            primary: true, fontSize: 24);

        Block("Footer line", page, new Rect(56, 798, 1488, 1), Border);
        Label("Region shortcuts", page, new Rect(56, 815, 302, 36), "← / →   Выбрать район", 21, Muted);
        Label("Focus shortcut", page, new Rect(365, 815, 256, 36), "Tab   Перейти к кнопке", 21, Muted);
        Label("Submit shortcut", page, new Rect(655, 815, 300, 36), "Enter   Нажать кнопку", 21, Muted);
        showRules = Control("Rules", page, new Rect(1281, 814, 263, 42), "Правила вылазки", ShowRules);
        BuildRules();
    }

    void BuildMarker(RectTransform map, Region region, Vector2 position)
    {
        const float width = 286;
        var bounds = new Rect(position.x - 25f, position.y - 27f, width, 56);
        region.MarkerBorder = Block("Region marker border", map, bounds, Border);
        var marker = Control(region.Shape.ToString(), region.MarkerBorder.rectTransform,
            new Rect(2, 2, width - 4, 52), "", () =>
            {
                Select(region);
                Focus(region.Marker);
            });
        region.Marker = marker;
        var markerRect = (RectTransform)marker.transform;
        region.MarkerDot = Block("Marker dot", markerRect, new Rect(16, 18, 15, 15), Muted);
        region.MarkerDot.rectTransform.localRotation = Quaternion.Euler(0, 0, 45);
        Label("Region label", markerRect, new Rect(42, 0, width - 50, 52), region.Name, 22, Ink, bold: true);
    }

    void BuildRules()
    {
        var shade = Fullscreen("Rules overlay", (RectTransform)screen.transform, new Color(0.02f, 0.04f, 0.06f, 0.85f));
        rules = shade.gameObject;
        var card = new GameObject("Rules card", typeof(RectTransform)).GetComponent<RectTransform>();
        card.SetParent(shade.transform, false);
        card.anchorMin = card.anchorMax = new Vector2(0.5f, 0.5f);
        card.sizeDelta = new Vector2(684, 396);
        Block("Rules card background", card, new Rect(0, 0, 684, 396), Panel);
        Block("Rules card line", card, new Rect(0, 0, 684, 3), Accent);
        Label("Rules title", card, new Rect(38, 24, 608, 58), "Правила вылазки", 37, Ink, bold: true);
        Label("Extraction heading", card, new Rect(38, 97, 608, 30), "Эвакуация", 25, Accent, bold: true);
        Label("Extraction rules", card, new Rect(38, 132, 608, 52),
            "Найдите зелёный луч и оставайтесь в зоне эвакуации 10 секунд.", 22, Ink, TextAnchor.UpperLeft, wrap: true);
        Label("Loss heading", card, new Rect(38, 198, 608, 30), "Потеря добычи", 25, Accent, bold: true);
        Label("Loss rules", card, new Rect(38, 235, 608, 86),
            "При гибели рюкзак теряется. В защищённом кармане остаётся один чертёж или несколько единиц самого ценного материала.",
            22, Ink, TextAnchor.UpperLeft, wrap: true);
        closeRules = Control("Close rules", card, new Rect(438, 329, 208, 46), "Закрыть", HideRules);
        rules.SetActive(false);
    }

    Button Control(string name, RectTransform parent, Rect bounds, string caption, UnityEngine.Events.UnityAction action,
        bool primary = false, int fontSize = 20)
    {
        Color normal = primary ? Accent : Surface;
        var surface = Block(name, parent, bounds, Color.white);
        surface.raycastTarget = true;
        var button = surface.gameObject.AddComponent<Button>();
        button.targetGraphic = surface;
        button.navigation = new Navigation { mode = Navigation.Mode.None };
        var colors = button.colors;
        colors.normalColor = normal;
        colors.highlightedColor = Color.Lerp(normal, Color.white, 0.16f);
        colors.pressedColor = Color.Lerp(normal, Color.black, 0.18f);
        colors.selectedColor = primary ? new Color32(183, 252, 233, 255) : new Color32(59, 100, 110, 255);
        colors.fadeDuration = 0.10f;
        button.colors = colors;
        button.onClick.AddListener(action);
        if (caption.Length > 0)
            Label("Caption", surface.rectTransform, new Rect(4, 0, bounds.width - 8, bounds.height),
                caption, fontSize, primary ? Background : Ink, TextAnchor.MiddleCenter, bold: true);
        return button;
    }

    Text Label(string name, RectTransform parent, Rect bounds, string value, int size, Color color,
        TextAnchor alignment = TextAnchor.MiddleLeft, bool bold = false, bool wrap = false)
    {
        var label = Place(name, parent, bounds).gameObject.AddComponent<Text>();
        label.font = font;
        label.fontSize = size;
        label.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
        label.text = value;
        label.color = color;
        label.alignment = alignment;
        label.horizontalOverflow = wrap ? HorizontalWrapMode.Wrap : HorizontalWrapMode.Overflow;
        label.raycastTarget = false;
        return label;
    }

    static RawImage Picture(string name, RectTransform parent, Rect bounds, Texture texture)
    {
        var picture = Place(name, parent, bounds).gameObject.AddComponent<RawImage>();
        picture.texture = texture;
        picture.raycastTarget = false;
        return picture;
    }

    static Image Block(string name, RectTransform parent, Rect bounds, Color color)
    {
        var image = Place(name, parent, bounds).gameObject.AddComponent<Image>();
        image.color = color;
        image.raycastTarget = false;
        return image;
    }

    static Image Fullscreen(string name, RectTransform parent, Color color)
    {
        var image = Block(name, parent, default, color);
        var rect = image.rectTransform;
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        image.raycastTarget = true;
        return image;
    }

    static RectTransform Place(string name, RectTransform parent, Rect bounds)
    {
        var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
        rect.anchoredPosition = new Vector2(bounds.x, -bounds.y);
        rect.sizeDelta = bounds.size;
        return rect;
    }
}
