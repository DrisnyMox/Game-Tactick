using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>Адаптивная раскладка поверх Canvas базы. Шаблоны, спрайты и камеры остаются из SetupEquipment.</summary>
public partial class EquipmentScreen
{
    static readonly Color Aqua = new Color32(84, 234, 214, 255);
    static readonly Color Ink = new Color32(241, 248, 250, 255);
    static readonly Color Muted = new Color32(172, 195, 206, 255);
    static readonly Color Panel = new Color32(10, 23, 31, 246);
    static readonly Color Surface = new Color32(24, 44, 56, 248);
    static readonly Color Good = new Color32(126, 229, 173, 255);
    static readonly Color Bad = new Color32(255, 153, 129, 255);
    static readonly Color Amber = new Color32(255, 191, 112, 255);
    static readonly Color Border = new Color32(60, 85, 98, 255);
    Sprite Rounded => details.GetComponent<Image>().sprite;
    Sprite Outline => details.transform.Find("Frame").GetComponent<Image>().sprite;

    const float Margin = 36f;
    const float HeaderHeight = 130f;
    const float ListTop = 200f;
    const float Bottom = 28f;
    const float ActionHeight = 68f;
    const float ActionInset = 16f;
    Vector2 layoutSize;
    Text title, slotCount, slotTitle, sortCaption, riskHint, hint, equipHint;
    RectTransform column, listBar, loadoutBar, itemSummary, comparisonRect, glow, radar;
    Button bonusButton, sortButton, detailsButton, riskButton;
    EquipmentGlyph zoomGlyph, riskGlyph;
    Image detailQualityFrame;
    Selectable listEntry;

    void BuildLayout()
    {
        // При широком окне масштаб определяет высота. Для узкого оставляем место для двух колонок и игрока.
        foreach (var target in new[] { canvas, backdrop })
        {
            var scaler = target.GetComponent<CanvasScaler>();
            scaler.referenceResolution = new Vector2(1440f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
        }
        subtitle = window.Find("Subtitle").GetComponent<Text>();
        window.Find("Footer").gameObject.SetActive(false);
        title = window.Find("Title").GetComponent<Text>();
        var shade = backdrop.transform.Find("Backdrop").GetComponent<Image>();
        shade.color = new Color(0.026f, 0.074f, 0.098f, sceneDim);
        glow = (RectTransform)backdrop.transform.Find("Glow");
        glow.GetComponent<Image>().color = new Color(0.14f, 0.76f, 0.72f, 0.095f);
        // Кольцо рисуется вместе с островом под игроком, на него не влияет поворот камеры.
        radar = Glyph((RectTransform)backdrop.transform, EquipmentGlyph.Kind.Radar,
            new Color32(134, 243, 228, 28), Vector2.zero, 300f).rectTransform;

        var bar = Plate("Header", window, new Color32(9, 22, 30, 220));
        bar.SetAsFirstSibling();
        StretchIn(bar, 0, 1, 1, 1, 0, -HeaderHeight, 0, 0);
        var divider = (RectTransform)window.Find("Divider");
        StretchIn(divider, 0, 1, 1, 1, 0, -HeaderHeight, 0, -HeaderHeight + 2);
        divider.GetComponent<Image>().color = Border;
        window.Find("Accent").gameObject.SetActive(false);
        Glyph(bar, EquipmentGlyph.Kind.Crest, Aqua, new Vector2(64, -83), 57, 0f);
        Format(title, 48, Ink, TextAnchor.MiddleLeft, true);
        PlaceUI(title.rectTransform, 112, 48, 500, 68);
        Format(subtitle, 23, Muted, TextAnchor.MiddleLeft);
        PlaceUI(subtitle.rectTransform, 112, 89, 592, 35);

        closeCaption = StyleButton(closeButton, "Esc", 23);
        closeCaption.rectTransform.offsetMax = new Vector2(-35, 0);
        Glyph((RectTransform)closeButton.transform, EquipmentGlyph.Kind.Close, Ink, new Vector2(-30, 0), 31, 1f);
        bonusButton = MakeButton("Loadout bonuses", window, "Бонусы комплекта", ShowBonuses);
        AddLeadingGlyph(bonusButton, EquipmentGlyph.Kind.Stats, Aqua);

        column = (RectTransform)slots[0].transform.parent;
        column.GetComponent<VerticalLayoutGroup>().enabled = false;
        loadoutBar = Plate("Worn heading", window, Panel, true);
        slotTitle = LabelUI("Worn title", loadoutBar, "НАДЕТО", 26, Ink, true);
        slotCount = LabelUI("Worn total", loadoutBar, "", 23, Muted);
        slotCount.alignment = TextAnchor.MiddleRight;

        riskButton = MakeButton("Risk", window, "", ShowRisk);
        var riskRect = (RectTransform)riskButton.transform;
        riskGlyph = Glyph(riskRect, EquipmentGlyph.Kind.Warning, Amber, new Vector2(39, 0), 37, 0f);
        Glyph(riskRect, EquipmentGlyph.Kind.Next, Muted, new Vector2(-26, 0), 23, 1f);
        riskSummary.rectTransform.SetParent(riskRect, false);
        Format(riskSummary, 24, Amber, TextAnchor.MiddleLeft, true);
        riskHint = LabelUI("Risk hint", riskRect, "", 21, Muted);
        StretchIn(riskSummary.rectTransform, 0, 0.5f, 1, 1, 71, -3, -35, -9);
        StretchIn(riskHint.rectTransform, 0, 0, 1, 0.5f, 71, 9, -35, 3);

        var previewRect = (RectTransform)preview.transform;
        hint = previewRect.Find("Hint").GetComponent<Text>();
        Format(hint, 20, Ink, TextAnchor.MiddleCenter);
        hint.text = "Перетащи для поворота  ·  Колесо для зума";
        StyleButton(fullBodyButton, "", 20);
        zoomGlyph = Glyph((RectTransform)fullBodyButton.transform, EquipmentGlyph.Kind.ZoomIn, Ink, Vector2.zero, 34);

        listBar = Plate("Inventory heading", window, Panel, true);
        listTitle.rectTransform.SetParent(listBar, false);
        listCount.rectTransform.SetParent(listBar, false);
        Format(listTitle, 26, Ink, TextAnchor.MiddleLeft, true);
        Format(listCount, 23, Muted, TextAnchor.MiddleLeft);
        sortButton = MakeButton("Sort", listBar, SortNames[0], CycleSort);
        sortCaption = sortButton.GetComponentInChildren<Text>();
        AddLeadingGlyph(sortButton, EquipmentGlyph.Kind.Sort, Muted);
        StretchIn((RectTransform)sortButton.transform, 1, 0, 1, 1, -279, 3, -4, -3);
        emptyNote.GetComponent<Text>().text = "В запасе нет вещей для этого слота. Найди их на вылазке или сделай на верстаке.";
        var empty = Plate("No items", (RectTransform)cardScroll.transform, Panel, true);
        emptyNote.transform.SetParent(empty, false);
        StretchIn(empty, 0, 1, 1, 1, 0, -146, 0, 0);
        var emptyText = emptyNote.GetComponent<Text>();
        emptyNote = empty.gameObject;
        emptyText.color = Muted;
        emptyText.alignment = TextAnchor.MiddleCenter;
        StretchIn(emptyText.rectTransform, 0, 0, 1, 1, 24, 8, -24, -8);

        var info = (RectTransform)details.transform;
        details.GetComponent<Image>().color = Panel;
        // Иконка занимает отдельную колонку. Таблице остаётся вся высота над кнопками.
        itemSummary = PrepRect("Selected item", info, TopLeft, Vector2.zero, Vector2.zero);
        var stateBar = Plate("Item status", itemSummary, Surface);
        StretchIn(stateBar, 0, 1, 1, 1, 0, -HeadingHeight, 0, 0);
        detailAbout.rectTransform.SetParent(stateBar, false);
        Format(detailAbout, 22, Aqua, TextAnchor.MiddleCenter, true);
        StretchIn(detailAbout.rectTransform, 0, 0, 1, 1, 6, 0, -6, 0);

        const float iconSide = 164f;
        const float iconTop = HeadingHeight + 10f;
        var iconFrame = (RectTransform)detailIcon.transform.parent;
        iconFrame.SetParent(itemSummary, false);
        StretchIn(iconFrame, 0.5f, 1, 0.5f, 1, -iconSide / 2, -iconTop - iconSide, iconSide / 2, -iconTop);
        StretchIn(detailIcon.rectTransform, 0, 0, 1, 1, 4, 4, -4, -4);
        detailQualityFrame = GearTileLayout.QualityFrame(iconFrame, Outline);
        detailName.rectTransform.SetParent(itemSummary, false);
        detailSet.rectTransform.SetParent(itemSummary, false);
        detailRisk.rectTransform.SetParent(itemSummary, false);
        Format(detailName, 26, Ink, TextAnchor.MiddleCenter, true);
        Format(detailSet, 21, Muted, TextAnchor.MiddleCenter);
        Format(detailRisk, 21, Amber, TextAnchor.MiddleCenter);
        StretchIn(detailName.rectTransform, 0, 1, 1, 1, 8, -274, -8, -iconTop - iconSide - 6);
        StretchIn(detailSet.rectTransform, 0, 1, 1, 1, 6, -298, -6, -274);
        // Условие и процент должны помещаться на отдельных строках даже в самой узкой колонке.
        StretchIn(detailRisk.rectTransform, 0, 1, 1, 1, 6, -340, -6, -298);
        var separator = Plate("Item divider", itemSummary, Border);
        StretchIn(separator, 1, 0, 1, 1, -2, 0, 0, 0);
        comparisonRect = PrepRect("Comparison", info, TopLeft, Vector2.zero, Vector2.zero);
        BuildComparison(comparisonRect);
        detailsButton = MakeButton("Details button", info, "Подробнее", ShowDetails);
        AddLeadingGlyph(detailsButton, EquipmentGlyph.Kind.Info, Aqua);
        equipHint = LabelUI("Equip hint", info, "Нажми на карточку, чтобы надеть", 22, Aqua);
        equipHint.alignment = TextAnchor.MiddleCenter;
        StyleButton(takeOffButton, "Снять", 26);
        StyleButton(undoButton, "Вернуть прежнее", 24, true);
    }

    void LayoutWindow()
    {
        layoutSize = window.rect.size;
        float width = layoutSize.x, height = layoutSize.y;
        float contentWidth = Mathf.Min(width - Margin * 2f, 2290f);
        float left = (width - contentWidth) * 0.5f;
        float leftWidth = Mathf.Round(contentWidth * 0.205f);
        float rightWidth = Mathf.Round(contentWidth * 0.49f);
        float right = width - left - rightWidth;
        float centerLeft = left + leftWidth;
        float centerWidth = right - centerLeft;
        float frameBottom = 60f;
        float frameHeight = height - HeaderHeight - frameBottom - 8f;
        preview.SetFraming((centerLeft + centerWidth * 0.5f) / width,
            (frameBottom + frameHeight * 0.5f) / height, (centerWidth - 20f) / width, frameHeight / height);
        glow.anchorMin = glow.anchorMax = new Vector2((centerLeft + centerWidth * 0.5f) / width, 0.5f);
        glow.anchoredPosition = Vector2.zero;
        glow.sizeDelta = Vector2.one * 1050f;
        // Центр на уровне груди. В макете внешний диаметр с делениями занимает 263 из 300 единиц.
        radar.anchorMin = radar.anchorMax = new Vector2(glow.anchorMin.x, (frameBottom + frameHeight * 0.64f) / height);
        radar.sizeDelta = Vector2.one * (Mathf.Min(centerWidth - 20f, frameHeight * 0.49f) * (300f / 263f));
        PlaceUI((RectTransform)preview.transform, centerLeft, HeaderHeight, centerWidth, height - HeaderHeight);
        StretchIn((RectTransform)fullBodyButton.transform, 1, 1, 1, 1, -75, -68, -13, -8);
        StretchIn(hint.rectTransform, 0, 0, 1, 0, 4, 5, -4, 38);
        title.rectTransform.anchoredPosition = new Vector2(112, IsPreparing ? -35 : -48);
        subtitle.gameObject.SetActive(IsPreparing);
        float closeWidth = IsPreparing ? 249 : 128;
        float buttonY = IsPreparing ? 7 : 53;
        PlaceUI((RectTransform)closeButton.transform, width - Margin - closeWidth, buttonY, closeWidth, 60);
        PlaceUI((RectTransform)bonusButton.transform, width - Margin - closeWidth - (IsPreparing ? 551 : 319), buttonY, 300, 60);

        PlaceUI(loadoutBar, left, 139, leftWidth, 51);
        PlaceUI(listBar, right, 139, rightWidth, 51);
        StretchIn(listTitle.rectTransform, 0, 0, 1, 1, 16, 0, -340, 0);
        float slotArea = height - Bottom - ListTop - 110f;
        PlaceUI(column, left, ListTop, leftWidth, slotArea);
        float slotHeight = (slotArea - (slots.Length - 1) * 10) / slots.Length;
        for (int i = 0; i < slots.Length; i++)
            PlaceUI((RectTransform)slots[i].transform, 0, i * (slotHeight + 10), leftWidth, slotHeight);
        PlaceUI((RectTransform)riskButton.transform, left, height - Bottom - 95, leftWidth, 95);

        const float infoHeight = 442f;
        float listHeight = height - ListTop - Bottom - infoHeight - 16f;
        cardSpacing = 12f;
        cardHeight = (listHeight - (VisibleRows - 1) * cardSpacing) / VisibleRows;
        cardScroll.scrollSensitivity = cardHeight + cardSpacing;
        PlaceUI((RectTransform)cardScroll.transform, right, ListTop, rightWidth, listHeight);
        PlaceUI((RectTransform)details.transform, right, height - Bottom - infoHeight, rightWidth, infoHeight);
        float summaryWidth = Mathf.Clamp(Mathf.Round(rightWidth * 0.34f), 260f, 366f);
        const float actions = ActionHeight + ActionInset * 2;
        StretchIn(itemSummary, 0, 0, 0, 1, 3, actions, summaryWidth, -3);
        StretchIn(comparisonRect, 0, 0, 1, 1, summaryWidth, actions, -3, -3);
        if (IsPreparing)
            LayoutRaid(width, right, rightWidth);
        if (selected != null && OwnGearPage)
            LayoutActions();
    }

    void SetPageVisibility()
    {
        bool show = OwnGearPage;
        listBar.gameObject.SetActive(show);
        cardScroll.gameObject.SetActive(show);
        if (!show)
        {
            UpdateSlotNavigation(null);
            details.SetActive(false);
        }
        bonusButton.gameObject.SetActive(show);
    }

    void SetRisk(int total, int risk)
    {
        slotCount.text = $"{total} / {slots.Length}";
        bool free = IsPreparing && raidPage == RaidPage.Free;
        riskButton.interactable = !free;
        riskSummary.text = free ? "Бесплатный набор" : "Без эвакуации";
        riskGlyph.color = riskSummary.color = risk == 0 || free ? Good : Amber;
        riskGlyph.Symbol = risk == 0 || free ? EquipmentGlyph.Kind.Check : EquipmentGlyph.Kind.Warning;
        string noun = risk == 1 ? "вещь" : risk <= 4 ? "вещи" : "вещей";
        riskHint.text = free ? "Своё остаётся на базе" : risk == 0 ? "Все вещи сохранятся"
            : SavePercent(compare: false) == 0 ? $"Потеряешь {risk} {noun}" : $"Можешь потерять {risk} {noun}";
    }

    void RefreshSelection()
    {
        details.SetActive(selected != null);
        if (selected == null)
            return;

        detailIcon.sprite = Icon(selected.kind, selected.quality);
        detailQualityFrame.color = Gear.QualityColor(selected.quality);
        detailName.text = Gear.Name(selected.kind);
        detailAbout.text = selected.worn ? "Надето" : "Сравнение";
        detailSet.text = $"{Gear.QualityName(selected.quality)}  ·  {GearSlotView.ShortSetName(selected.kind)}";
        detailSet.color = Color.Lerp(detailQualityFrame.color, Color.white, 0.21f);
        SetLossNotice(detailRisk);
        LayoutActions();
        RefreshComparison();
        UpdateActionNavigation(listEntry);
    }

    void LayoutActions()
    {
        takeOffButton.gameObject.SetActive(selected.worn);
        equipHint.gameObject.SetActive(!selected.worn);
        undoButton.gameObject.SetActive(CanUndo);
        var info = (RectTransform)details.transform;
        float textWidth = itemSummary.offsetMax.x - ActionInset * 2;
        float y = info.rect.height - ActionHeight - ActionInset;
        PlaceUI((RectTransform)detailsButton.transform, ActionInset, y, textWidth, ActionHeight);
        float x = textWidth + ActionInset * 2;
        float space = info.rect.width - x - ActionInset;
        if (CanUndo)
        {
            float undoWidth = Mathf.Min(320f, space * 0.52f);
            PlaceUI((RectTransform)undoButton.transform, x + space - undoWidth, y, undoWidth, ActionHeight);
            space -= undoWidth + 12f;
        }
        if (!selected.worn)
            PlaceUI(equipHint.rectTransform, x, y, space, ActionHeight);
        else
            PlaceUI((RectTransform)takeOffButton.transform, x, y, space, ActionHeight);
    }

    void RefreshZoom()
    {
        zoomGlyph.Symbol = preview.IsFullBody ? EquipmentGlyph.Kind.ZoomIn : EquipmentGlyph.Kind.ZoomOut;
    }

    void UpdateActionNavigation(Selectable entry)
    {
        listEntry = entry;
        var activeSlot = slots[(int)slot].Button;
        bool removable = takeOffButton.gameObject.activeSelf;
        var undo = CanUndo ? undoButton : null;
        var top = ComparisonBar.gameObject.activeSelf ? ComparisonBar : entry;
        static void Link(Selectable from, Selectable left, Selectable right, Selectable up, Selectable down)
        {
            from.navigation = new Navigation
            {
                mode = Navigation.Mode.Explicit, selectOnLeft = left, selectOnRight = right,
                selectOnUp = up, selectOnDown = down
            };
        }
        Link(detailsButton, fullBodyButton, removable ? takeOffButton : undo, top, null);
        Link(takeOffButton, detailsButton, undo, top, null);
        Link(undoButton, removable ? takeOffButton : detailsButton, null, top, null);
        Link(ComparisonBar, entry, detailsButton, null, null);
        Link(sortButton, activeSlot, null, IsPreparing ? freeTab : bonusButton, entry);
        Link(riskButton, null, fullBodyButton, slots[^1].Button, null);
        Link(fullBodyButton, activeSlot, sortButton.interactable ? sortButton : entry, bonusButton, riskButton);
        if (!IsPreparing)
        {
            Link(bonusButton, fullBodyButton, closeButton, null, sortButton.interactable ? sortButton : entry);
            Link(closeButton, bonusButton, null, null, entry);
        }
    }

    static void PlaceUI(RectTransform rect, float left, float top, float width, float height)
    {
        rect.anchorMin = rect.anchorMax = rect.pivot = TopLeft;
        rect.anchoredPosition = new Vector2(left, -top);
        rect.sizeDelta = new Vector2(width, height);
    }

    static void StretchIn(RectTransform rect, float x1, float y1, float x2, float y2,
        float left, float bottom, float right, float top)
    {
        rect.anchorMin = new Vector2(x1, y1);
        rect.anchorMax = new Vector2(x2, y2);
        rect.offsetMin = new Vector2(left, bottom);
        rect.offsetMax = new Vector2(right, top);
    }

    RectTransform Plate(string name, RectTransform parent, Color color, bool rounded = false)
    {
        var rect = PrepRect(name, parent, TopLeft, Vector2.zero, Vector2.zero);
        var image = rect.gameObject.AddComponent<Image>();
        image.raycastTarget = false;
        image.color = color;
        if (rounded)
        {
            image.sprite = Rounded;
            image.type = Image.Type.Sliced;
        }
        return rect;
    }

    Text LabelUI(string name, RectTransform parent, string value, int size, Color color, bool bold = false)
    {
        var text = PrepText(name, parent, TopLeft, Vector2.zero, Vector2.zero, value, size, color);
        Format(text, size, color, TextAnchor.MiddleLeft, bold);
        StretchIn(text.rectTransform, 0, 0, 1, 1, 16, 0, -16, 0);
        return text;
    }

    void Format(Text text, int size, Color color, TextAnchor alignment, bool bold = false)
    {
        text.font = subtitle.font;
        text.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
        text.fontSize = size;
        text.color = color;
        text.alignment = alignment;
        text.horizontalOverflow = HorizontalWrapMode.Wrap;
        text.verticalOverflow = VerticalWrapMode.Truncate;
        text.resizeTextForBestFit = true;
        text.resizeTextMinSize = Mathf.Max(15, size - 6);
        text.resizeTextMaxSize = size;
    }

    Button MakeButton(string name, RectTransform parent, string caption, UnityEngine.Events.UnityAction action)
    {
        var button = PrepButton(name, parent, TopLeft, Vector2.zero, Vector2.zero, caption, action);
        StyleButton(button, caption, 23);
        return button;
    }

    Text StyleButton(Button button, string caption, int size, bool primary = false)
    {
        var image = button.GetComponent<Image>();
        image.color = Color.white;
        image.sprite = Rounded;
        image.type = Image.Type.Sliced;
        var colors = ColorBlock.defaultColorBlock;
        colors.normalColor = primary ? Aqua : Surface;
        colors.highlightedColor = primary ? Color.Lerp(Aqua, Color.white, 0.3f) : PrepSelected;
        colors.selectedColor = primary ? new Color32(161, 250, 234, 255) : new Color32(45, 82, 91, 255);
        colors.pressedColor = primary ? PrepAccent : Panel;
        colors.disabledColor = Panel;
        colors.fadeDuration = 0.075f;
        button.colors = colors;
        if (!primary && !button.transform.Find("Frame"))
        {
            var frame = Plate("Frame", (RectTransform)button.transform, Border, true);
            frame.GetComponent<Image>().sprite = Outline;
            StretchIn(frame, 0, 0, 1, 1, 0, 0, 0, 0);
        }
        var text = button.GetComponentInChildren<Text>(true);
        Format(text, size, primary ? Panel : Ink, TextAnchor.MiddleCenter, true);
        text.text = caption;
        StretchIn(text.rectTransform, 0, 0, 1, 1, 6, 0, -6, 0);
        return text;
    }

    static EquipmentGlyph Glyph(RectTransform parent, EquipmentGlyph.Kind symbol, Color color,
        Vector2 offset, float size, float anchorX = 0.5f)
    {
        var anchor = new Vector2(anchorX, symbol == EquipmentGlyph.Kind.Crest ? 1 : 0.5f);
        var rect = PrepRect(symbol.ToString(), parent, anchor, offset, Vector2.one * size);
        rect.pivot = Vector2.one * 0.5f;
        var glyph = rect.gameObject.AddComponent<EquipmentGlyph>();
        glyph.raycastTarget = false;
        glyph.color = color;
        glyph.Symbol = symbol;
        return glyph;
    }

    static void AddLeadingGlyph(Button button, EquipmentGlyph.Kind symbol, Color color, float anchor = 0f, float x = 27f)
    {
        var label = button.GetComponentInChildren<Text>(true);
        label.rectTransform.offsetMin = new Vector2(anchor == 0 ? 48 : 40, 0);
        Glyph((RectTransform)button.transform, symbol, color, new Vector2(x, 0), 29, anchor);
    }
}
