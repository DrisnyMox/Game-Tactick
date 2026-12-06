using UnityEngine;

public sealed partial class RaidLootView
{
    static readonly Color Panel = new Color32(17, 32, 39, 250);
    static readonly Color Surface = new Color32(26, 45, 54, 255);
    static readonly Color Line = new Color32(65, 94, 101, 255);
    static readonly Color Ink = new Color32(237, 248, 242, 255);
    static readonly Color Muted = new Color32(181, 206, 204, 255);
    static readonly Color Accent = new Color32(126, 224, 202, 255);
    const float GearRowHeight = 85f;

    sealed class GearRow
    {
        public RectTransform Rect;
        public UnityEngine.UI.Image Icon, Trim;
        public UnityEngine.UI.Text Title, Quality, Detail;
        public GearPiece Piece;
    }

    sealed class ItemRow
    {
        public RectTransform Rect;
        public UnityEngine.UI.Image Trim;
        public UnityEngine.UI.Text Title, Count;
    }

    Font font;
    CanvasGroup reveal;
    UnityEngine.UI.RawImage revealGlow;
    UnityEngine.UI.Image revealIcon, revealTrim;
    UnityEngine.UI.Text revealSource, revealName, revealQuality;
    GameObject inventory, noGear, noItems, scrollHint;
    UnityEngine.UI.Text inventoryGearHeading, pocketLabel, weightLabel;
    UnityEngine.UI.ScrollRect gearScroll;
    GearRow[] gearRows;
    ItemRow[] itemRows;

    void Build(Texture2D glow)
    {
        font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        var root = (RectTransform)transform;
        var canvas = GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 75;
        var scaler = GetComponent<UnityEngine.UI.CanvasScaler>();
        scaler.uiScaleMode = UnityEngine.UI.CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.screenMatchMode = UnityEngine.UI.CanvasScaler.ScreenMatchMode.Expand;
        scaler.referenceResolution = new Vector2(1600f, 900f);

        BuildReveal(root, glow);
        BuildInventory(root);
        inventory.SetActive(false);
        reveal.gameObject.SetActive(false);
    }

    void BuildReveal(RectTransform root, Texture2D glow)
    {
        var frame = Center("Find card", root, new Vector2(500f, 126f), new Vector2(0.5f, 0.71f));
        reveal = frame.gameObject.AddComponent<CanvasGroup>();
        reveal.blocksRaycasts = reveal.interactable = false;
        revealGlow = Place("Glow", frame, new Rect(-108f, -103f, 716f, 332f)).gameObject.AddComponent<UnityEngine.UI.RawImage>();
        revealGlow.texture = glow;
        revealGlow.raycastTarget = false;
        Block("Plate", frame, new Rect(0, 0, 500, 126), Panel);
        Block("Icon plate", frame, new Rect(12, 12, 102, 102), Surface);
        revealTrim = Block("Quality edge", frame, new Rect(0, 0, 4, 126), Accent);
        revealIcon = Block("Item icon", frame, new Rect(15, 15, 96, 96), Color.white);
        revealIcon.preserveAspect = true;
        revealSource = Label("Source", frame, new Rect(129, 11, 358, 26), "", 15, Muted, bold: true);
        revealName = Label("Name", frame, new Rect(129, 35, 358, 53), "", 26, Ink, bold: true);
        revealQuality = Label("Quality", frame, new Rect(129, 91, 358, 25), "", 18, Accent);
    }

    void BuildInventory(RectTransform root)
    {
        var page = Block("Backpack", root, new Rect(0, 0, 548, 726), Panel).rectTransform;
        page.anchorMin = page.anchorMax = page.pivot = Vector2.one;
        page.anchoredPosition = new Vector2(-20f, -24f);
        inventory = page.gameObject;
        Block("Top edge", page, new Rect(0, 0, 548, 3), Accent);
        Label("Title", page, new Rect(18, 12, 248, 48), "Рюкзак", 36, Ink, bold: true);
        Label("Close shortcut", page, new Rect(306, 12, 224, 23), "Tab / Esc   Закрыть", 17, Muted, TextAnchor.MiddleRight);
        weightLabel = Label("Weight", page, new Rect(306, 36, 224, 25), "", 19, Ink, TextAnchor.MiddleRight);
        Block("Header line", page, new Rect(18, 71, 512, 1), Line);

        inventoryGearHeading = Label("Gear heading", page, new Rect(18, 80, 280, 31), "", 24, Ink, bold: true);
        scrollHint = Label("Scroll shortcut", page, new Rect(296, 80, 234, 31), "Колесо / ↑↓", 17, Muted, TextAnchor.MiddleRight).gameObject;
        BuildGearScroll(page);
        noGear = Label("Empty gear", page, new Rect(18, 116, 512, 45), "Пока ничего не найдено", 20, Muted).gameObject;
        Block("Supplies line", page, new Rect(18, 468, 512, 1), Line);

        Label("Items heading", page, new Rect(18, 478, 512, 33), "Припасы и материалы", 24, Ink, bold: true);
        noItems = Label("Empty items", page, new Rect(18, 515, 512, 32), "Пусто", 19, Muted).gameObject;
        itemRows = new ItemRow[Items.Count];
        for (int i = 0; i < itemRows.Length; i++)
        {
            float x = 18 + i % 2 * 260;
            float y = 515 + i / 2 * 26;
            var row = Block($"Supplies {i + 1}", page, new Rect(x, y, 252, 23), Surface).rectTransform;
            var title = Label("Item", row, new Rect(8, 0, 195, 23), "", 17, Ink);
            title.resizeTextForBestFit = true;
            title.resizeTextMinSize = 14;
            title.resizeTextMaxSize = 17;
            itemRows[i] = new ItemRow
            {
                Rect = row,
                Trim = Block("Item color", row, new Rect(0, 0, 3, 23), Accent),
                Title = title,
                Count = Label("Count", row, new Rect(202, 0, 43, 23), "", 17, Ink, TextAnchor.MiddleRight, bold: true),
            };
        }
        Block("Pocket line", page, new Rect(18, 678, 512, 1), Line);
        Label("Pocket heading", page, new Rect(18, 686, 216, 29), "Защищённый карман", 19, Ink, bold: true);
        pocketLabel = Label("Pocket contents", page, new Rect(234, 686, 296, 29), "", 19, Accent, TextAnchor.MiddleRight);
    }

    void BuildGearScroll(RectTransform page)
    {
        const float viewportHeight = 340f;
        const float rowWidth = 500f;
        var scrollRoot = Place("Gear scroll", page, new Rect(18, 116, 512, viewportHeight));
        gearScroll = scrollRoot.gameObject.AddComponent<UnityEngine.UI.ScrollRect>();
        gearScroll.horizontal = false;
        gearScroll.movementType = UnityEngine.UI.ScrollRect.MovementType.Clamped;

        var viewport = Block("Viewport", scrollRoot, new Rect(0, 0, rowWidth, viewportHeight), Color.white);
        var mask = viewport.gameObject.AddComponent<UnityEngine.UI.Mask>();
        mask.showMaskGraphic = false;
        gearScroll.viewport = viewport.rectTransform;
        gearScroll.content = Place("Content", gearScroll.viewport, new Rect(0, 0, rowWidth, 0));

        var track = Block("Track", scrollRoot, new Rect(505, 0, 7, viewportHeight), Surface);
        var handleArea = Place("Handle area", track.rectTransform, default);
        handleArea.anchorMin = Vector2.zero;
        handleArea.anchorMax = Vector2.one;
        handleArea.offsetMin = handleArea.offsetMax = Vector2.zero;
        var handle = Block("Handle", handleArea, default, Line);
        var bar = track.gameObject.AddComponent<UnityEngine.UI.Scrollbar>();
        bar.direction = UnityEngine.UI.Scrollbar.Direction.BottomToTop;
        bar.handleRect = handle.rectTransform;
        bar.targetGraphic = handle;
        gearScroll.verticalScrollbar = bar;

        // ScrollRect ведёт высоту всего списка. GameObject создаются только для видимых карточек.
        gearRows = new GearRow[Mathf.CeilToInt(viewportHeight / GearRowHeight) + 1];
        for (int i = 0; i < gearRows.Length; i++)
        {
            var row = Block($"Gear row {i + 1}", gearScroll.content, new Rect(0, 0, rowWidth, GearRowHeight - 5), Surface).rectTransform;
            var icon = Block("Gear icon", row, new Rect(8, 7, 65, 65), Color.white);
            icon.preserveAspect = true;
            gearRows[i] = new GearRow
            {
                Rect = row,
                Icon = icon,
                Trim = Block("Quality edge", row, new Rect(0, 0, 4, GearRowHeight - 5), Accent),
                Title = Label("Name", row, new Rect(77, 4, 308, 28), "", 21, Ink, bold: true),
                Quality = Label("Quality", row, new Rect(387, 4, 105, 28), "", 16, Muted, TextAnchor.MiddleRight),
                Detail = Label("Buffs", row, new Rect(77, 32, 415, 43), "", 14, Muted, TextAnchor.UpperLeft),
            };
        }
    }

    UnityEngine.UI.Text Label(string name, RectTransform parent, Rect bounds, string text, int size, Color color,
        TextAnchor anchor = TextAnchor.MiddleLeft, bool bold = false)
    {
        var label = Place(name, parent, bounds).gameObject.AddComponent<UnityEngine.UI.Text>();
        label.font = font;
        label.fontSize = size;
        label.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
        label.alignment = anchor;
        label.text = text;
        label.color = color;
        label.raycastTarget = false;
        label.supportRichText = false;
        label.horizontalOverflow = HorizontalWrapMode.Wrap;
        return label;
    }

    static UnityEngine.UI.Image Block(string name, RectTransform parent, Rect bounds, Color color)
    {
        var image = Place(name, parent, bounds).gameObject.AddComponent<UnityEngine.UI.Image>();
        image.color = color;
        image.raycastTarget = false;
        return image;
    }

    static RectTransform Center(string name, RectTransform parent, Vector2 size, Vector2 anchor)
    {
        var rect = Place(name, parent, default);
        rect.anchorMin = rect.anchorMax = anchor;
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = Vector2.zero;
        rect.sizeDelta = size;
        return rect;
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
