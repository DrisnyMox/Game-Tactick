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
        Label("Loss heading", card, new Rect(38, 198, 608, 30), "Без эвакуации", 25, Accent, bold: true);
        Label("Loss rules", card, new Rect(38, 235, 608, 86),
            "Содержимое рюкзака теряется. Защищённый карман сохранит несколько единиц самого ценного материала.",
            22, Ink, TextAnchor.UpperLeft, wrap: true);
        closeRules = Control("Close rules", card, new Rect(438, 329, 208, 46), "Закрыть", HideRules);
        rules.SetActive(false);
    }
}
