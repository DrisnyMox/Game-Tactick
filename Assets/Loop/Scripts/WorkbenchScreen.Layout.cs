using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using static BaseScreenUI;

/// <summary>Раскладка верстака в координатах экранов базы. Собирается один раз при первом открытии.</summary>
public partial class WorkbenchScreen
{
    internal static readonly Color Aqua = new Color32(84, 234, 214, 255);
    internal static readonly Color Risk = new Color32(255, 157, 133, 255);
    readonly List<(ItemId item, Text count, Text delta)> stocks = new();
    readonly List<WorkbenchCardView> cards = new();
    readonly List<WorkbenchCostView> costs = new();
    readonly (Image icon, Image stripe, Text label, Text odds, Text bonuses)[] chances =
        new (Image, Image, Text, Text, Text)[2];
    readonly Text[] buffRows = new Text[Gear.QualityCount - 1];
    RectTransform page, qualitySection, supplySection, resultCard, resultFooter;
    CanvasGroup pageGroup, resultGroup;
    Text listTitle, detailName, detailInfo, detailAbout, levelLabel, levelXp, supplyYield, reason, makeLabel;
    Text levelForecast, guideTitle, guideBody, guideNote;
    Text resultHeading, resultName, resultQuality, resultNote, resultLevel, resultPaid, repeatInfo, againLabel;
    Image detailIcon, levelBar, resultGlow, resultIcon;
    Button closeButton, makeButton, resultOk, resultAgain;
    Button previousPage, nextPage;
    EquipmentGlyph previousArrow, nextArrow;
    Text pageNumber;

    internal Image Plate(string name, RectTransform parent, Rect bounds, Color color, bool frame = false)
    {
        var image = Block(name, parent, bounds, color);
        image.sprite = frame ? outline : rounded;
        image.type = Image.Type.Sliced;
        return image;
    }

    internal Button ActionButton(string name, RectTransform parent, Rect bounds, string caption,
        UnityEngine.Events.UnityAction action, bool primary = false, int size = 22)
    {
        var button = Control<WorkbenchButton>(name, parent, bounds, caption, action, primary, size);
        button.Screen = this;
        var image = (Image)button.targetGraphic;
        image.sprite = rounded;
        image.type = Image.Type.Sliced;
        var colors = button.colors;
        colors.normalColor = primary ? Aqua : new Color32(24, 44, 56, 255);
        colors.selectedColor = primary ? new Color32(160, 250, 235, 255) : new Color32(44, 76, 90, 255);
        colors.highlightedColor = Color.Lerp(colors.normalColor, Color.white, 0.1f);
        colors.disabledColor = new Color32(39, 57, 67, 255);
        button.colors = colors;
        if (!primary && caption.Length != 0)
            Plate("Frame", image.rectTransform, new Rect(Vector2.zero, bounds.size), Border, true);
        return button;
    }

    static EquipmentGlyph Glyph(RectTransform parent, EquipmentGlyph.Kind kind, Rect rect, Color color)
    {
        var glyph = Place(kind.ToString(), parent, rect).gameObject.AddComponent<EquipmentGlyph>();
        glyph.Symbol = kind;
        glyph.color = color;
        glyph.raycastTarget = false;
        return glyph;
    }

    internal static Image ItemIcon(RectTransform parent, Rect rect)
    {
        var icon = Block("Icon", parent, rect, Color.white);
        icon.preserveAspect = true;
        return icon;
    }

    static RectTransform Centered(string name, RectTransform parent, Vector2 size)
    {
        var rect = Place(name, parent, new Rect(Vector2.zero, size));
        rect.pivot = rect.anchorMin = rect.anchorMax = Vector2.one * 0.5f;
        rect.anchoredPosition = Vector2.zero;
        return rect;
    }

    void BuildLayout()
    {
        var root = (RectTransform)canvas.transform;
        Fullscreen("Backdrop", root, new Color32(5, 15, 22, 226));
        page = Centered("Workbench", root, ReferenceSize);
        pageGroup = page.gameObject.AddComponent<CanvasGroup>();
        Glyph(page, EquipmentGlyph.Kind.Hammer, new Rect(32, 41, 46, 46), Aqua);
        Label("Title", page, new Rect(92, 37, 270, 54), "ВЕРСТАК", 39, Ink, bold: true);
        Label("Stock", page, new Rect(354, 40, 135, 48), "На складе", 22, Muted, bold: true);
        float x = 485;
        for (var id = ItemId.Wood; id <= ItemId.Tech; id++)
        {
            float width = id < ItemId.Scrap ? 191 : 243;
            var stock = Plate(id.ToString(), page, new Rect(x, 40, width, 48), Panel).rectTransform;
            Block("Material", stock, new Rect(14, 17, 14, 14), Items.Tint(id));
            Label("Name", stock, new Rect(38, 0, width - 112, 48), Items.Name(id), 20, Muted);
            var count = Label("Count", stock, new Rect(width - 82, 0, 68, 48), "", 22, Ink, TextAnchor.MiddleRight, true);
            count.resizeTextForBestFit = true;
            count.resizeTextMinSize = 14;
            count.resizeTextMaxSize = 22;
            var delta = Label("Spent", stock, new Rect(width - 106, -32, 92, 28), "", 20, Warning, TextAnchor.MiddleRight, true);
            delta.enabled = false;
            stocks.Add((id, count, delta));
            x += width + 9;
        }
        closeButton = ActionButton("Close", page, new Rect(1404, 40, 164, 48), "Закрыть  [E]", Close, size: 21);
        Block("Rule", page, new Rect(32, 107, 1536, 2), Border);
        Label("Sections", page, new Rect(32, 117, 292, 44), "КАТЕГОРИИ", 22, Muted, bold: true);
        listTitle = Label("Recipes", page, new Rect(340, 117, 580, 44), "", 25, Ink, bold: true);
        float step = 498f / categories.Count;
        int maxCount = 0, maxCost = 0;
        foreach (var entry in entries)
            maxCost = Mathf.Max(maxCost, entry.Cost.Length);
        for (int i = 0; i < categories.Count; i++)
        {
            var category = categories[i];
            maxCount = Mathf.Max(maxCount, category.recipes.Count);
            float height = step - 10;
            category.button = ActionButton(category.Name, page, new Rect(32, 164 + i * step, 292, height), "",
                () => Select(category.last ?? category.recipes.Find(CanMake) ?? category.recipes[0]));
            var rect = (RectTransform)category.button.transform;
            category.frame = Plate("Selection", rect, new Rect(0, 0, 292, height), Border, true);
            Label("Set", rect, new Rect(15, 5, 266, height - 38), category.Name, 21, Ink, bold: true);
            category.info = Label("Available", rect, new Rect(15, height - 35, 265, 29), "", 19, Muted);
        }
        var guide = Plate("Guide", page, new Rect(32, 665, 292, 209), Panel).rectTransform;
        Glyph(guide, EquipmentGlyph.Kind.Info, new Rect(15, 14, 25, 25), Aqua);
        guideTitle = Label("Title", guide, new Rect(48, 7, 235, 38), "", 21, Aqua, bold: true);
        guideBody = Label("Rule", guide, new Rect(15, 49, 262, 75), "", 19, Ink, TextAnchor.UpperLeft, wrap: true);
        guideNote = Label("Tip", guide, new Rect(15, 127, 262, 77), "", 19, Muted, TextAnchor.UpperLeft, wrap: true);
        if (maxCount > PageSize)
            BuildPageControls();
        for (int i = 0; i < Mathf.Min(maxCount, PageSize); i++)
        {
            int index = i;
            var button = ActionButton("Recipe " + i, page, new Rect(0, 0, 286, 230), "",
                () => Select(selected.category.recipes[firstRecipe + index]));
            var card = button.gameObject.AddComponent<WorkbenchCardView>();
            card.Build(this, button);
            cards.Add(card);
        }
        BuildDetails(maxCost);
        BuildResult(root);
    }

    void BuildPageControls()
    {
        var pager = Place("Recipe pages", page, new Rect(722, 113, 202, 44));
        previousPage = ActionButton("Previous recipes", pager, new Rect(0, 0, 54, 44), "", () => ChangePage(-1));
        nextPage = ActionButton("Next recipes", pager, new Rect(148, 0, 54, 44), "", () => ChangePage(1));
        var bounds = new Rect(14, 9, 26, 26);
        previousArrow = Glyph((RectTransform)previousPage.transform, EquipmentGlyph.Kind.Next, bounds, Ink);
        nextArrow = Glyph((RectTransform)nextPage.transform, EquipmentGlyph.Kind.Next, bounds, Ink);
        CenterPivot(previousArrow.rectTransform);
        previousArrow.rectTransform.localRotation = Quaternion.Euler(0, 0, 180);
        pageNumber = Label("Page", pager, new Rect(54, 0, 94, 44), "", 20, Ink, TextAnchor.MiddleCenter, true);
    }

    void ChangePage(int step)
    {
        if (!isOpen || crafted != null)
            return;
        Sound.Select(step: true);
        ShowPage(firstRecipe / PageSize + step);
        FocusRecipe();
    }

    void BuildDetails(int maxCost)
    {
        var panel = Plate("Recipe details", page, new Rect(944, 126, 624, 748), Panel).rectTransform;
        Plate("Border", panel, new Rect(0, 0, 624, 748), Border, true);
        Plate("Preview", panel, new Rect(20, 20, 140, 140), Background);
        previewBurst = Burst(panel, new Rect(12, 12, 156, 156));
        detailIcon = ItemIcon(panel, new Rect(24, 24, 132, 132));
        CenterPivot(detailIcon.rectTransform);
        detailInfo = Label("Slot", panel, new Rect(178, 6, 426, 30), "", 19, Aqua, bold: true);
        detailName = Label("Item", panel, new Rect(178, 30, 430, 40), "", 27, Ink, bold: true);
        detailAbout = Label("Description", panel, new Rect(178, 70, 426, 130), "", 19, Muted, TextAnchor.UpperLeft, wrap: true);
        Block("Rule", panel, new Rect(20, 200, 584, 2), Border);
        Label("Material", panel, new Rect(30, 207, 195, 38), "Материалы", 21, Ink, bold: true);
        Label("Have", panel, new Rect(220, 207, 108, 38), "На складе", 20, Muted, TextAnchor.MiddleRight);
        Label("Cost", panel, new Rect(335, 207, 110, 38), "Спишется", 20, Muted, TextAnchor.MiddleRight);
        Label("Left", panel, new Rect(449, 207, 145, 38), "Останется", 20, Muted, TextAnchor.MiddleRight);
        float stride = 126f / Mathf.Max(3, maxCost);
        for (int i = 0; i < maxCost; i++)
        {
            var row = Block("Material " + i, panel, new Rect(20, 250 + i * stride, 584, stride - 1), i % 2 == 0 ? Surface : Panel);
            var cost = row.gameObject.AddComponent<WorkbenchCostView>();
            cost.Build(row.rectTransform);
            costs.Add(cost);
        }

        qualitySection = Place("Quality", panel, new Rect(20, 389, 584, 221));
        Label("Chance", qualitySection, new Rect(0, 0, 290, 34), "Шансы этой попытки", 22, Ink, bold: true);
        Label("Random", qualitySection, new Rect(286, 0, 298, 34), "Бонусы выпадают случайно", 19, Muted, TextAnchor.MiddleRight);
        for (int i = 0; i < chances.Length; i++)
        {
            var box = Plate("Outcome", qualitySection, new Rect(298 * i, 39, 286, 76), Background).rectTransform;
            chances[i] = (ItemIcon(box, new Rect(9, 5, 66, 66)), Block("Quality", box, new Rect(0, 7, 4, 62), Ink),
                Label("Name", box, new Rect(80, 4, 195, 32), "", 21, Ink, bold: true),
                Label("Probability", box, new Rect(208, 34, 68, 36), "", 24, Ink, TextAnchor.MiddleRight, true),
                Label("Bonuses", box, new Rect(80, 35, 126, 34), "", 19, Muted));
        }
        levelLabel = Label("Level", qualitySection, new Rect(0, 124, 302, 36), "", 20, Ink, bold: true);
        levelXp = Label("XP", qualitySection, new Rect(302, 124, 282, 36), "", 20, Aqua, TextAnchor.MiddleRight);
        var track = Block("Experience", qualitySection, new Rect(0, 166, 584, 7), Border);
        levelForecast = Label("Next level", qualitySection, new Rect(0, 181, 584, 39), "", 20, Ink);
        levelBar = Fullscreen("Progress", track.rectTransform, Aqua);
        levelBar.raycastTarget = false;

        supplySection = Plate("Supplies", panel, new Rect(20, 389, 584, 205), Background).rectTransform;
        Label("Destination", supplySection, new Rect(20, 14, 544, 38), "На складе после изготовления", 22, Ink, bold: true);
        supplyYield = Label("Yield", supplySection, new Rect(20, 54, 544, 58), "", 35, Aqua, bold: true);
        Label("Note", supplySection, new Rect(20, 116, 544, 76),
            "Перед вылазкой переложи припасы со склада в рюкзак.", 20, Muted, wrap: true);
        reason = Label("Action hint", panel, new Rect(14, 610, 596, 50), "", 19, Muted, TextAnchor.MiddleCenter, wrap: true);
        makeButton = ActionButton("Craft", panel, new Rect(20, 665, 584, 63), "", Make, true);
        makeLabel = Label("Action", (RectTransform)makeButton.transform, new Rect(0, 0, 584, 63), "", 23, Background, TextAnchor.MiddleCenter, true);
    }

    void BuildResult(RectTransform root)
    {
        var blocker = Fullscreen("Result", root, new Color32(1, 9, 14, 204));
        resultGroup = blocker.gameObject.AddComponent<CanvasGroup>();
        resultCard = Centered("Receipt", blocker.rectTransform, new Vector2(750, 480));
        var background = Fullscreen("Panel", resultCard, Panel);
        background.sprite = rounded;
        background.type = Image.Type.Sliced;
        var frame = Fullscreen("Frame", resultCard, Border);
        frame.sprite = outline;
        frame.type = Image.Type.Sliced;
        frame.raycastTarget = false;
        resultGlow = Block("Glow", resultCard, new Rect(0, 18, 210, 210), Color.white);
        resultGlow.sprite = glow;
        rewardBurst = Burst(resultCard, new Rect(12, 32, 186, 186));
        resultIcon = ItemIcon(resultCard, new Rect(31, 51, 148, 148));
        CenterPivot(resultIcon.rectTransform);
        Glyph(resultCard, EquipmentGlyph.Kind.Check, new Rect(198, 27, 28, 28), Aqua);
        resultHeading = Label("Saved", resultCard, new Rect(234, 20, 490, 42), "", 20, Aqua, bold: true);
        resultName = Label("Item", resultCard, new Rect(198, 63, 535, 48), "", 32, Ink, bold: true);
        resultQuality = Label("Quality", resultCard, new Rect(198, 113, 530, 36), "", 24, Ink, bold: true);
        resultNote = Label("Destination", resultCard, new Rect(198, 156, 530, 32), "", 22, Muted);
        for (int i = 0; i < buffRows.Length; i++)
        {
            var row = Block("Bonus", resultCard, new Rect(28, 210 + 39 * i, 694, 39), i % 2 == 0 ? Surface : Panel);
            buffRows[i] = Label("Value", row.rectTransform, new Rect(13, 0, 668, 39), "", 21, Ink);
        }
        resultFooter = Place("Totals", resultCard, new Rect(28, 210, 694, 246));
        progressFlash = Block("Level up", resultFooter, new Rect(0, 5, 694, 58), Gold);
        resultLevel = Label("Progress", resultFooter, new Rect(0, 5, 694, 56), "", 21, Aqua, bold: true, wrap: true);
        resultPaid = Label("Spent", resultFooter, new Rect(0, 63, 694, 34), "", 21, Ink);
        Block("Rule", resultFooter, new Rect(0, 102, 694, 2), Border);
        repeatInfo = Label("Next", resultFooter, new Rect(0, 113, 694, 48), "", 20, Muted, TextAnchor.MiddleCenter, wrap: true);
        resultOk = ActionButton("Return", resultFooter, new Rect(0, 171, 298, 64), "К рецептам", HideResult, size: 23);
        resultAgain = ActionButton("Repeat", resultFooter, new Rect(312, 171, 382, 64), "Ещё раз", () =>
        {
            if (crafted != null)
                Craft(crafted);
        }, true, 23);
        againLabel = resultAgain.GetComponentInChildren<Text>();
        BindPress(makeButton, makeLabel);
        BindPress(resultAgain, againLabel);
        BindPress(resultOk, resultOk.GetComponentInChildren<Text>());
        Link(resultAgain, resultOk, null, null, null);
        resultGroup.gameObject.SetActive(false);
    }

    void SetResultHeight(int count)
    {
        // В серии попыток число бонусов меняется. Растём вверх, чтобы кнопки оставались под курсором.
        float height = 480 + 39 * count;
        resultCard.anchoredPosition = crafted == null ? Vector2.zero
            : resultCard.anchoredPosition + Vector2.up * ((height - resultCard.sizeDelta.y) * 0.5f);
        resultCard.sizeDelta = new Vector2(750, height);
        resultFooter.anchoredPosition = new Vector2(28, -210 - 39 * count);
        for (int i = 0; i < buffRows.Length; i++)
            buffRows[i].transform.parent.gameObject.SetActive(i < count);
    }

    internal static void Link(Button button, Button left, Button right, Button up, Button down)
    {
        button.navigation = new Navigation
        {
            mode = Navigation.Mode.Explicit,
            selectOnLeft = left, selectOnRight = right, selectOnUp = up, selectOnDown = down
        };
    }

    void LinkControls()
    {
        var category = selected.category;
        int count = Mathf.Min(category.recipes.Count - firstRecipe, PageSize);
        var current = CurrentCard();
        var above = closeButton;
        if (category.recipes.Count > PageSize)
        {
            above = nextPage.interactable ? nextPage : previousPage;
            Link(previousPage, category.button, nextPage.interactable ? nextPage : null, closeButton, current);
            Link(nextPage, previousPage.interactable ? previousPage : category.button, closeButton, closeButton, current);
        }
        for (int i = 0; i < categories.Count; i++)
            Link(categories[i].button, null, current, i > 0 ? categories[i - 1].button : closeButton,
                i + 1 < categories.Count ? categories[i + 1].button : null);
        for (int i = 0; i < count; i++)
        {
            var button = cards[i].Button;
            var action = makeButton.interactable ? makeButton : null;
            Link(button, i % 2 == 0 ? category.button : cards[i - 1].Button,
                i % 2 == 0 && i + 1 < count ? cards[i + 1].Button : action,
                i < 2 ? above : cards[i - 2].Button,
                i + 2 < count ? cards[i + 2].Button : action);
        }
        Link(closeButton, category.button, null, null, current);
        Link(makeButton, current, null, current, null);
    }
}
