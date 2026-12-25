using UnityEngine;
using Button = UnityEngine.UI.Button;
using CanvasScaler = UnityEngine.UI.CanvasScaler;
using GraphicRaycaster = UnityEngine.UI.GraphicRaycaster;
using Image = UnityEngine.UI.Image;
using Navigation = UnityEngine.UI.Navigation;
using RawImage = UnityEngine.UI.RawImage;
using Text = UnityEngine.UI.Text;

internal static class BaseScreenUI
{
    static Font font;
    internal static readonly Vector2 ReferenceSize = new(1600, 900);
    internal static readonly Color Background = new Color32(10, 22, 28, 255);
    internal static readonly Color Panel = new Color32(16, 32, 39, 255);
    internal static readonly Color Surface = new Color32(24, 46, 54, 255);
    internal static readonly Color Border = new Color32(60, 91, 98, 255);
    internal static readonly Color Ink = new Color32(237, 248, 242, 255);
    internal static readonly Color Muted = new Color32(166, 194, 192, 255);
    internal static readonly Color Accent = new Color32(126, 224, 202, 255);
    internal static readonly Color Warning = new Color32(255, 185, 124, 255);

    internal static RectTransform BuildPage(string name, Transform parent, out GameObject screen)
    {
        screen = new GameObject(name, typeof(RectTransform), typeof(Canvas),
            typeof(CanvasScaler), typeof(GraphicRaycaster));
        screen.SetActive(false);
        screen.transform.SetParent(parent, false);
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
        return page;
    }

    internal static Button Control(string name, RectTransform parent, Rect bounds, string caption, UnityEngine.Events.UnityAction action,
        bool primary = false, int fontSize = 20) =>
        Control<Button>(name, parent, bounds, caption, action, primary, fontSize);

    internal static T Control<T>(string name, RectTransform parent, Rect bounds, string caption,
        UnityEngine.Events.UnityAction action, bool primary, int fontSize) where T : Button
    {
        Color normal = primary ? Accent : Surface;
        var surface = Block(name, parent, bounds, Color.white);
        surface.raycastTarget = true;
        var button = surface.gameObject.AddComponent<T>();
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

    internal static Text Label(string name, RectTransform parent, Rect bounds, string value, int size, Color color,
        TextAnchor alignment = TextAnchor.MiddleLeft, bool bold = false, bool wrap = false)
    {
        var label = Place(name, parent, bounds).gameObject.AddComponent<Text>();
        if (!font)
            font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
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

    internal static RawImage Picture(string name, RectTransform parent, Rect bounds, Texture texture)
    {
        var picture = Place(name, parent, bounds).gameObject.AddComponent<RawImage>();
        picture.texture = texture;
        picture.raycastTarget = false;
        return picture;
    }

    internal static Image Block(string name, RectTransform parent, Rect bounds, Color color)
    {
        var image = Place(name, parent, bounds).gameObject.AddComponent<Image>();
        image.color = color;
        image.raycastTarget = false;
        return image;
    }

    internal static Image Fullscreen(string name, RectTransform parent, Color color)
    {
        var image = Block(name, parent, default, color);
        var rect = image.rectTransform;
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        image.raycastTarget = true;
        return image;
    }

    internal static void ScaleCanvas(Canvas canvas)
    {
        var scaler = canvas.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
        scaler.referenceResolution = ReferenceSize;
        canvas.pixelPerfect = true;
    }

    internal static Button Press(string name, RectTransform parent, Rect bounds, string caption,
        UnityEngine.Events.UnityAction action, bool primary = false, int size = 22)
    {
        var button = Control(name, parent, bounds, caption, action, primary, size);
        WorkbenchScreen.BindPress(button, button.GetComponentInChildren<Text>());
        return button;
    }

    internal static EquipmentGlyph Emblem(RectTransform parent, EquipmentGlyph.Kind kind, Rect bounds, Color color)
    {
        var glyph = Place(kind.ToString(), parent, bounds).gameObject.AddComponent<EquipmentGlyph>();
        glyph.Symbol = kind;
        glyph.raycastTarget = false;
        glyph.color = color;
        return glyph;
    }

    internal static void Position(RectTransform rect, Rect bounds)
    {
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
        rect.anchoredPosition = new Vector2(bounds.x, -bounds.y);
        rect.sizeDelta = bounds.size;
    }

    internal static RectTransform Place(string name, RectTransform parent, Rect bounds)
    {
        var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        Position(rect, bounds);
        return rect;
    }
}
