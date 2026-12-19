using UnityEngine;
using Button = UnityEngine.UI.Button;
using Image = UnityEngine.UI.Image;
using Text = UnityEngine.UI.Text;

/// <summary>Общее оформление слота и варианта вещи. Внешние размеры задаёт EquipmentScreen.</summary>
internal sealed class GearTileLayout
{
    public static readonly Color Accent = new Color32(0x54, 0xEA, 0xD6, 255);
    public static readonly Color Muted = new Color32(0xA8, 0xC1, 0xCF, 255);
    static readonly Color Normal = new Color32(0x14, 0x28, 0x34, 238);
    static readonly Color Selected = new Color32(0x13, 0x3B, 0x43, 248);
    static readonly Color Border = new Color32(0x35, 0x50, 0x5E, 255);
    static readonly Vector2 Left = new(0f, 0.5f);
    static readonly Vector2 Right = new(1f, 0.5f);

    readonly Button button;
    readonly Image selection, stripe;
    readonly RectTransform iconFrame, upper, lower;
    readonly bool slot;

    public GearTileLayout(Button button, Image icon, Image quality, Image selection, Text first, Text second, bool slot)
    {
        this.button = button;
        this.selection = selection;
        this.slot = slot;
        iconFrame = (RectTransform)icon.transform.parent;
        iconFrame.anchorMin = iconFrame.anchorMax = iconFrame.pivot = Left;
        iconFrame.anchoredPosition = new Vector2(14f, 0f);
        iconFrame.GetComponent<Image>().color = new Color32(10, 21, 30, 255);
        icon.rectTransform.anchorMin = Vector2.zero;
        icon.rectTransform.anchorMax = Vector2.one;
        icon.rectTransform.offsetMin = Vector2.one * 4f;
        icon.rectTransform.offsetMax = Vector2.one * -4f;
        QualityFrame(iconFrame, selection.sprite, quality);

        selection.enabled = true;
        stripe = new GameObject("Selection stripe", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
        stripe.transform.SetParent(selection.transform, false);
        stripe.rectTransform.anchorMin = Vector2.zero;
        stripe.rectTransform.anchorMax = Vector2.up;
        stripe.rectTransform.offsetMin = new Vector2(1f, 7f);
        stripe.rectTransform.offsetMax = new Vector2(6f, -7f);
        stripe.color = Accent;
        stripe.raycastTarget = false;

        upper = first.rectTransform;
        lower = second.rectTransform;
        upper.anchorMin = lower.anchorMin = Left;
        upper.anchorMax = lower.anchorMax = Right;
        upper.pivot = Vector2.zero;
        lower.pivot = Vector2.up;
        first.font = second.font;
        if (!slot)
            first.alignment = second.alignment = TextAnchor.MiddleLeft;
        Fit(first, slot ? 20 : 26, slot ? 15 : 18, !slot);
        Fit(second, 24, 17, slot);
        Resize();
    }

    // Качество обрамляет иконку, выбор — всю карточку. В слотах и сетке используем
    // существующий Image из шаблона, в описании создаём рамку один раз при сборке UI.
    public static Image QualityFrame(RectTransform parent, Sprite outline, Image frame = null)
    {
        if (frame == null)
            frame = new GameObject("Quality", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
        var rect = frame.rectTransform;
        rect.SetParent(parent, false);
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        frame.sprite = outline;
        frame.type = Image.Type.Sliced;
        frame.fillCenter = false;
        frame.pixelsPerUnitMultiplier = 2f / 3f;
        frame.raycastTarget = false;
        return frame;
    }

    public static void Fit(Text text, int size, int minSize, bool bold)
    {
        text.fontSize = size;
        text.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
        text.horizontalOverflow = HorizontalWrapMode.Wrap;
        text.verticalOverflow = VerticalWrapMode.Truncate;
        text.resizeTextMinSize = minSize;
        text.resizeTextMaxSize = size;
        text.resizeTextForBestFit = true;
    }

    public void Resize()
    {
        var rect = ((RectTransform)button.transform).rect;
        float side = slot ? Mathf.Clamp(rect.height - 22f, 40f, 98f)
            : Mathf.Max(40f, Mathf.Min(rect.height - 28f, rect.width * 0.32f));
        iconFrame.sizeDelta = Vector2.one * side;
        float left = 14f + side + 14f;
        upper.offsetMin = new Vector2(left, slot ? 4f : 24f);
        upper.offsetMax = new Vector2(-12f, slot ? 31f : 86f);
        lower.offsetMin = new Vector2(left, slot ? -34f : -40f);
        lower.offsetMax = new Vector2(-12f, slot ? -2f : 23f);
    }

    public void SetSelected(bool value)
    {
        button.targetGraphic.color = value ? Selected : Normal;
        selection.color = value ? Accent : Border;
        stripe.enabled = value;
    }
}
