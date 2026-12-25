using UnityEngine;

public sealed partial class RaidLootView
{
    static readonly Color Panel = new Color32(17, 32, 39, 250);
    static readonly Color Surface = new Color32(26, 45, 54, 255);
    static readonly Color Line = new Color32(65, 94, 101, 255);
    static readonly Color Ink = new Color32(237, 248, 242, 255);
    static readonly Color Muted = new Color32(181, 206, 204, 255);
    static readonly Color Accent = new Color32(126, 224, 202, 255);
    // Пять бонусов оранжевого оружия занимают три строки. В списке видны четыре карточки.
    const float GearRowHeight = 95f;
    const float GearViewportHeight = 4 * GearRowHeight;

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
        public UnityEngine.UI.Image Trim, Icon;
        public TradeMaterialIcon Material;
        public UnityEngine.UI.Text Title, Count;
    }

    Font font;
    CanvasGroup reveal, bag;
    WorkbenchBurst sparks;
    UnityEngine.UI.Image weight;
    float bagOpened;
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
        canvas.pixelPerfect = true;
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
        var frame = Center("Find card", root, new Vector2(500f, 126f), new Vector2(0.5f, 0.70f));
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
        WorkbenchScreen.CenterPivot(revealIcon.rectTransform);
        sparks = WorkbenchScreen.Burst(frame, new Rect(-16, -16, 158, 158));
        revealSource = Label("Source", frame, new Rect(129, 11, 358, 26), "", 18, Muted, bold: true, minSize: 14);
        revealName = Label("Name", frame, new Rect(129, 35, 358, 53), "", 26, Ink, bold: true, minSize: 19);
        revealQuality = Label("Quality", frame, new Rect(129, 91, 358, 25), "", 20, Accent, bold: true);
    }

    void BuildInventory(RectTransform root)
    {
        var page = Block("Backpack", root, new Rect(0, 0, 548, 802), Panel).rectTransform;
        page.anchorMin = page.anchorMax = page.pivot = Vector2.one;
        page.anchoredPosition = new Vector2(-20f, -24f);
        inventory = page.gameObject;
        bag = inventory.AddComponent<CanvasGroup>();
        Block("Top edge", page, new Rect(0, 0, 548, 3), Accent);
        Label("Title", page, new Rect(18, 5, 274, 43), "РЮКЗАК", 30, Ink, bold: true);
        Label("Live", page, new Rect(18, 42, 243, 27), "Бой продолжается", 19, BaseScreenUI.Warning, bold: true);
        Label("Close shortcut", page, new Rect(284, 8, 246, 29), "Tab / Esc    Закрыть", 20, Muted, TextAnchor.MiddleRight);
        weightLabel = Label("Weight", page, new Rect(257, 39, 273, 28), "", 20, Ink, TextAnchor.MiddleRight);
        Block("Track", page, new Rect(18, 73, 512, 5), Line);
        weight = Block("Load", page, new Rect(18, 73, 0, 5), Accent);

        inventoryGearHeading = Label("Gear heading", page, new Rect(18, 80, 280, 31), "", 24, Ink, bold: true);
        scrollHint = Label("Scroll shortcut", page, new Rect(296, 80, 234, 31), "Колесо / ↑↓", 19, Muted, TextAnchor.MiddleRight).gameObject;
        BuildGearScroll(page);
        noGear = Label("Empty gear", page, new Rect(39, 223, 470, 146), "Пока нет находок\n\nИщи снаряжение в ящиках и рюкзаках поверженных рейдеров.", 23, Muted, TextAnchor.MiddleCenter).gameObject;
        const float divider = 116f + GearViewportHeight + 12f;
        const float itemsTop = divider + 41f;
        const float pocketTop = 754f;
        Block("Supplies line", page, new Rect(18, divider, 512, 1), Line);
        Label("Items heading", page, new Rect(18, divider + 4, 512, 33), "Припасы и материалы", 24, Ink, bold: true);
        noItems = Label("Empty items", page, new Rect(18, itemsTop, 512, 32), "Пусто", 19, Muted).gameObject;
        itemRows = new ItemRow[Items.All.Length];
        float stride = (pocketTop - itemsTop - 5f) / ((itemRows.Length + 1) / 2);
        float rowHeight = stride - 4f;
        for (int i = 0; i < itemRows.Length; i++)
        {
            float x = 18 + i % 2 * 260;
            float y = itemsTop + i / 2 * stride;
            var row = Block($"Supplies {i + 1}", page, new Rect(x, y, 252, rowHeight), Surface).rectTransform;
            var material = Place("Material", row, new Rect(6, 0, 36, 36)).gameObject.AddComponent<TradeMaterialIcon>();
            material.raycastTarget = false;
            itemRows[i] = new ItemRow
            {
                Rect = row,
                Material = material,
                Trim = Block("Item color", row, new Rect(0, 0, 3, rowHeight), Accent),
                Icon = Block("Supply icon", row, new Rect(7, 1, 34, 34), Color.white),
                Title = Label("Item", row, new Rect(45, 0, 145, rowHeight), "", 19, Ink, minSize: 14),
                Count = Label("Count", row, new Rect(190, 0, 53, rowHeight), "", 20, Ink,
                    TextAnchor.MiddleRight, bold: true, minSize: 14),
            };
        }
        Block("Pocket", page, new Rect(0, pocketTop, 548, 48), new Color32(19, 63, 64, 255));
        BaseScreenUI.Emblem(page, EquipmentGlyph.Kind.Lock, new Rect(15, pocketTop + 10, 28, 28), Accent);
        Label("Pocket heading", page, new Rect(54, pocketTop + 7, 242, 33), "Защищённый карман", 20, Ink, bold: true);
        pocketLabel = Label("Pocket contents", page, new Rect(288, pocketTop + 7, 242, 33), "", 20, Accent, TextAnchor.MiddleRight, true, 16);
    }

    void BuildGearScroll(RectTransform page)
    {
        const float rowWidth = 500f;
        var scrollRoot = Place("Gear scroll", page, new Rect(18, 116, 512, GearViewportHeight));
        gearScroll = scrollRoot.gameObject.AddComponent<UnityEngine.UI.ScrollRect>();
        gearScroll.horizontal = false;
        gearScroll.movementType = UnityEngine.UI.ScrollRect.MovementType.Clamped;

        var viewport = Block("Viewport", scrollRoot, new Rect(0, 0, rowWidth, GearViewportHeight), Color.white);
        var mask = viewport.gameObject.AddComponent<UnityEngine.UI.Mask>();
        mask.showMaskGraphic = false;
        gearScroll.viewport = viewport.rectTransform;
        gearScroll.content = Place("Content", gearScroll.viewport, new Rect(0, 0, rowWidth, 0));

        var track = Block("Track", scrollRoot, new Rect(505, 0, 7, GearViewportHeight), Surface);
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
        gearScroll.verticalScrollbarVisibility = UnityEngine.UI.ScrollRect.ScrollbarVisibility.AutoHide;

        // ScrollRect ведёт высоту всего списка. GameObject создаются только для видимых карточек.
        gearRows = new GearRow[Mathf.CeilToInt(GearViewportHeight / GearRowHeight) + 1];
        for (int i = 0; i < gearRows.Length; i++)
        {
            var row = Block($"Gear row {i + 1}", gearScroll.content, new Rect(0, 0, rowWidth, GearRowHeight - 5), Surface).rectTransform;
            var icon = Block("Gear icon", row, new Rect(5, 9, 72, 72), Color.white);
            icon.preserveAspect = true;
            gearRows[i] = new GearRow
            {
                Rect = row,
                Icon = icon,
                Trim = Block("Quality edge", row, new Rect(0, 0, 4, GearRowHeight - 5), Accent),
                Title = Label("Name", row, new Rect(77, 2, 297, 25), "", 20, Ink, bold: true, minSize: 16),
                Quality = Label("Quality", row, new Rect(377, 2, 115, 25), "", 18, Muted, TextAnchor.MiddleRight, true, 14),
                Detail = Label("Buffs", row, new Rect(77, 27, 415, 61), "", 16, Muted, TextAnchor.UpperLeft, minSize: 13),
            };
        }
    }

    UnityEngine.UI.Text Label(string name, RectTransform parent, Rect bounds, string text, int size, Color color,
        TextAnchor anchor = TextAnchor.MiddleLeft, bool bold = false, int minSize = 0)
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
        if (minSize > 0)
        {
            label.resizeTextForBestFit = true;
            label.resizeTextMinSize = minSize;
            label.resizeTextMaxSize = size;
        }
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
