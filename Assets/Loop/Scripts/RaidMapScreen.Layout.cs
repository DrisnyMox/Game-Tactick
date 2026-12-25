using UnityEngine;
using static BaseScreenUI;
using Button = UnityEngine.UI.Button;

public sealed partial class RaidMapScreen
{
    void BuildScreen()
    {
        var page = BuildPage("Raid Map Canvas", transform, out screen);
        Layout(page);
        tabOrder = new Button[regions.Length + 3];
        for (int i = 0; i < regions.Length; i++)
            tabOrder[i] = regions[i].Marker;
        tabOrder[^3] = prepare;
        tabOrder[^2] = showRules;
        tabOrder[^1] = back;
    }

    void Layout(RectTransform page)
    {
        screen.GetComponent<Canvas>().pixelPerfect = true;
        Emblem(page, EquipmentGlyph.Kind.Crest, new Rect(50, 30, 59, 60), Accent);
        Label("Title", page, new Rect(137, 20, 617, 80), "КАРТА ВЫЛАЗОК", 43, Ink, bold: true);
        Label("Step", page, new Rect(746, 31, 546, 58), "01   Район      /      02   Снаряжение", 24, Accent, TextAnchor.MiddleRight, true);
        back = Press("Back", page, new Rect(1354, 30, 198, 61), "Назад   [E]", Close);
        Block("Map frame", page, new Rect(47, 127, 962, 642), Border);
        var map = Picture("Chart", page, new Rect(48, 128, 960, 640), chart);
        foreach (var region in regions)
            BuildMarker(map.rectTransform, region, Vector2.Scale(map.rectTransform.sizeDelta, region.Position));
        var legend = Block("Legend", map.rectTransform, new Rect(16, 564, 928, 60), new Color32(7, 19, 28, 237)).rectTransform;
        Emblem(legend, EquipmentGlyph.Kind.Check, new Rect(16, 12, 36, 36), Accent);
        Label("Selection", legend, new Rect(66, 0, 400, 60), "Выбранный район", 22, Ink, bold: true);
        Label("Region shortcuts", legend, new Rect(400, 0, 500, 60), "Нажми на район или выбери стрелками  ←  →", 21, Muted, TextAnchor.MiddleRight);

        var panel = Block("Briefing", page, new Rect(1032, 128, 520, 640), Panel).rectTransform;
        preview = Picture("Preview", panel, new Rect(0, 0, 520, 216), null);
        Block("Line", panel, new Rect(0, 213, 520, 3), Accent);
        regionName = Label("Region name", panel, new Rect(22, 227, 476, 55), "", 36, Ink, bold: true);
        regionTerrain = Label("Terrain", panel, new Rect(22, 284, 476, 80), "", 23, Muted, TextAnchor.UpperLeft, wrap: true);
        Label("Loot heading", panel, new Rect(22, 365, 476, 32), "ГДЕ ИСКАТЬ ДОБЫЧУ", 19, Warning, bold: true);
        regionSites = Label("Loot locations", panel, new Rect(22, 397, 476, 57), "", 23, Ink, TextAnchor.UpperLeft, true, true);
        Block("Briefing line", panel, new Rect(22, 462, 476, 2), Border);
        ammo = Label("Ammunition", panel, new Rect(22, 470, 476, 40), "", 21, Ink, bold: true);
        Label("Preparation", panel, new Rect(22, 508, 476, 32), "На следующем шаге есть бесплатный набор.", 20, Muted);
        prepare = Press("Prepare gear", panel, new Rect(20, 555, 480, 66), "К снаряжению", OpenPreparation, true, 26);
        Label("Valuable cache", page, new Rect(48, 782, 930, 41),
            "Янтарный луч отмечает ценный ящик под охраной.", 23, Warning, bold: true);
        Label("Shortcuts", page, new Rect(48, 824, 930, 42), "Tab    Сменить фокус          Enter    Нажать выбранную кнопку", 21, Muted);
        showRules = Press("Rules", page, new Rect(1032, 790, 520, 70), "Как выжить и сохранить добычу?", ShowRules);
        BuildRules();
    }

    void BuildMarker(RectTransform map, Region region, Vector2 position)
    {
        const float width = 308;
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
        WorkbenchScreen.CenterPivot(region.MarkerDot.rectTransform);
        region.MarkerDot.rectTransform.localRotation = Quaternion.Euler(0, 0, 45);
        region.Pulse = Block("Ping", markerRect, new Rect(3, 5, 42, 42), Accent);
        WorkbenchScreen.CenterPivot(region.Pulse.rectTransform);
        region.Pulse.rectTransform.localRotation = Quaternion.Euler(0, 0, 45);
        region.Check = Emblem(markerRect, EquipmentGlyph.Kind.Check, new Rect(8, 10, 32, 32), Accent);
        Label("Region label", markerRect, new Rect(42, 0, width - 50, 52), region.Name, 22, Ink, bold: true);
    }

    void BuildRules()
    {
        var shade = Fullscreen("Rules overlay", (RectTransform)screen.transform, new Color(0.02f, 0.04f, 0.06f, 0.85f));
        rules = shade.gameObject;
        var card = new GameObject("Rules card", typeof(RectTransform)).GetComponent<RectTransform>();
        card.SetParent(shade.transform, false);
        card.anchorMin = card.anchorMax = new Vector2(0.5f, 0.5f);
        rulesGroup = card.gameObject.AddComponent<CanvasGroup>();
        card.sizeDelta = new Vector2(1060, 738);
        Block("Background", card, new Rect(0, 0, 1060, 738), Panel);
        Block("Line", card, new Rect(0, 0, 1060, 4), Accent);
        Label("Title", card, new Rect(42, 23, 965, 72), "Как сохранить добычу", 42, Ink, bold: true);
        Step(0, "Выбери комплект", "Бесплатный набор оставит твои вещи на базе. Из своего комплекта при гибели точно сохранятся только серые вещи базового набора.", Accent);
        Step(1, "Собери добычу", "Ищи материалы и снаряжение. У ценного ящика удерживай E. Шум привлечёт рейдеров. Проверяй рюкзак по Tab — игра продолжится.", Warning);
        Step(2, "Найди зелёный луч", "Продержись в круге 10 секунд. Материалы попадут на склад, припасы — в рюкзак, найденное снаряжение — в запас.", Accent);
        Step(3, "Если погибнешь", "Содержимое рюкзака пропадёт. Защищённый карман автоматически спасёт часть самого ценного материала.", WorkbenchScreen.Risk);
        closeRules = Press("Close rules", card, new Rect(622, 642, 404, 66), "Вернуться к карте    [Esc]", HideRules, true);
        rules.SetActive(false);

        void Step(int i, string title, string body, Color color)
        {
            var row = Block("Step " + i, card, new Rect(33, 108 + 131 * i, 994, 120), Surface).rectTransform;
            Label("Number", row, new Rect(15, 0, 77, 120), $"0{i + 1}", 39, color, TextAnchor.MiddleCenter, true);
            Label("Heading", row, new Rect(108, 6, 856, 40), title, 26, color, bold: true);
            Label("Description", row, new Rect(108, 47, 860, 68), body, 22, Ink, TextAnchor.UpperLeft, wrap: true);
        }
    }
}
