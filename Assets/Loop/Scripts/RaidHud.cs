using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// HUD вылазки: метки эвакуации с расстоянием, отсчёт в круге, подписи добычи, рюкзак и защищённый карман,
/// «шум», всплывающие «+1 Дерево», сообщения и итог вылазки. Рисует из RaidDirector.OnGUI
/// </summary>
public sealed class RaidHud
{
    struct Toast
    {
        public ItemId? item;
        public Color color;
        public int count;
        public float time;
        public string text;
    }

    const int MaxToasts = 5;
    const int MaxNotices = 4;
    // Подряд идущие «+1 Дерево» не дальше этого времени друг от друга складываются в одну строку, с
    const float ToastMergeTime = 1.5f;
    const float ToastLifetime = 2.5f;
    const float NoticeLifetime = 5f;
    // Сколько «шум» виден после последнего шума игрока, с
    const float NoiseShowTime = 1f;
    // Подписи добычи видны не дальше этого от игрока, м
    const float PickupLabelDistance = 30f;

    static readonly Color ExtractColor = new(0.45f, 1f, 0.55f);
    static readonly Color ExtractActiveColor = new(0.42f, 1f, 0.92f);
    static readonly Color PickupColor = new(1f, 0.85f, 0.4f);
    static readonly Color PocketColor = new(0.55f, 0.85f, 1f);

    readonly CharacterHealth player;
    readonly Backpack backpack;
    readonly int pocketMaterials;
    readonly List<Toast> toasts = new();
    readonly List<(string text, float time)> notices = new();
    readonly List<Rect> pointMarkers = new(4);
    readonly GUIContent pointText = new();
    Rect? inventoryBounds;
    GUIStyle summaryBody, summaryButton;
    GUIContent summaryText;
    // Игрок шумел (выстрел или бег): HUD показывает «шум» до этого времени
    float noisyUntil;
    float extractionFlashStart = float.NegativeInfinity;

    public RaidHud(CharacterHealth player, Backpack backpack, int pocketMaterials)
    {
        this.player = player;
        this.backpack = backpack;
        this.pocketMaterials = pocketMaterials;
    }

    public void AddToast(ItemId item, int count)
    {
        if (toasts.Count > 0 && toasts[^1].item == item && Time.time - toasts[^1].time < ToastMergeTime)
        {
            var last = toasts[^1];
            last.count += count;
            last.time = Time.time;
            last.text = $"+{last.count} {Items.Name(item)}";
            toasts[^1] = last;
            return;
        }
        PushToast(new Toast { item = item, count = count, time = Time.time, text = $"+{count} {Items.Name(item)}", color = Items.Tint(item) });
    }

    void PushToast(Toast toast)
    {
        toasts.Add(toast);
        if (toasts.Count > MaxToasts)
            toasts.RemoveAt(0);
    }

    public void Notify(string text)
    {
        notices.Add((text, Time.time));
        if (notices.Count > MaxNotices)
            notices.RemoveAt(0);
    }

    public void ShowNoise() => noisyUntil = Time.time + NoiseShowTime;

    public void NotifyExtractionCompleted() => extractionFlashStart = Time.time;

    /// <summary>HUD во время вылазки</summary>
    public void Draw(RaidCache cache, Rect? openInventoryBounds)
    {
        inventoryBounds = openInventoryBounds;
        int font = LoopGui.FontSize;
        var cam = Camera.main;
        pointMarkers.Clear();
        DrawExtractionMarks(cam, font);
        DrawPickupLabels(cam, font);
        if (cache)
            DrawCache(cache, cam, font);
        DrawBackpack(font);
        DrawNoise(font);
        DrawToasts(font);
        DrawNotices(font);
    }

    void DrawExtractionMarks(Camera cam, int font)
    {
        foreach (var zone in ExtractionZone.All)
        {
            float held = zone.HeldBy(player);
            if (held < 0f)
            {
                DrawPointMarker(cam, font, zone.transform.position, "ЭВАКУАЦИЯ", ExtractColor);
                continue;
            }

            float progress = Mathf.Clamp01(held / zone.HoldTime);
            int left = Mathf.CeilToInt(zone.HoldTime - held);
            var tint = Color.Lerp(ExtractColor, ExtractActiveColor, progress);
            float pulse = left <= 3 ? 0.5f + 0.5f * Mathf.Sin(Time.time * 12f) : 0f;
            tint = Color.Lerp(tint, Color.white, pulse * 0.28f);

            float panelWidth = Mathf.Min(Screen.width - 24f, font * 22f);
            float panelHeight = font * 3.75f;
            var panel = new Rect((Screen.width - panelWidth) * 0.5f, Screen.height * 0.055f, panelWidth, panelHeight);
            if (inventoryBounds is { } inventory && inventory.Overlaps(panel))
            {
                panel.width = Mathf.Min(panelWidth, inventory.xMin - 24f);
                panel.x = inventory.xMin - 12f - panel.width;
            }

            LoopGui.Panel(panel, 0.86f);
            var oldColor = GUI.color;
            GUI.color = new Color(tint.r, tint.g, tint.b, 0.72f);
            GUI.DrawTexture(new Rect(panel.x, panel.y, panel.width, 2f), Texture2D.whiteTexture);
            GUI.color = oldColor;

            var titleStyle = LoopGui.Label(Mathf.RoundToInt(font * 1.15f), TextAnchor.MiddleCenter);
            LoopGui.Shadowed(new Rect(panel.x, panel.y + font * 0.25f, panel.width, font * 1.50f),
                $"ЭВАКУАЦИЯ ЧЕРЕЗ {left} С", titleStyle, tint);

            var subStyle = LoopGui.Label(Mathf.RoundToInt(font * 0.76f), TextAnchor.MiddleCenter);
            LoopGui.Shadowed(new Rect(panel.x, panel.y + font * 1.72f, panel.width, font * 1.10f),
                "Оставайтесь внутри периметра", subStyle, new Color(0.84f, 0.96f, 0.92f));

            float barMargin = 12f;
            float barWidth = Mathf.Max(0f, panel.width - barMargin * 2f);
            var barBg = new Rect(panel.x + barMargin, panel.yMax - font * 0.55f, barWidth, 4f);
            GUI.color = new Color(0.16f, 0.28f, 0.26f, 0.9f);
            GUI.DrawTexture(barBg, Texture2D.whiteTexture);
            GUI.color = tint;
            GUI.DrawTexture(new Rect(barBg.x, barBg.y, barBg.width * progress, barBg.height), Texture2D.whiteTexture);
            if (progress > 0.01f)
            {
                GUI.color = new Color(1f, 1f, 1f, 0.9f);
                GUI.DrawTexture(new Rect(barBg.x + barBg.width * progress - 2f, barBg.y - 1f, 3f, barBg.height + 2f),
                    Texture2D.whiteTexture);
            }
            GUI.color = oldColor;
        }
    }

    void DrawPointMarker(Camera cam, int font, Vector3 position, string title, Color color)
    {
        var screen = cam.WorldToScreenPoint(position + Vector3.up * 3f);
        if (screen.z <= 0f || screen.x < 0f || screen.x > Screen.width ||
            screen.y < 0f || screen.y > Screen.height)
            return;

        float distance = RaidDirector.Flat(position - player.transform.position).magnitude;
        var style = LoopGui.Label(font, TextAnchor.LowerCenter);
        pointText.text = $"{title}\n{Mathf.RoundToInt(distance)} м";
        // С высадки дальний выход и ящик в храме могут лежать на одном луче.
        // Сохраняем направление на цель, смещая только пересекающиеся подписи.
        float width = style.CalcSize(pointText).x + 6f;
        float height = font * 2.5f;
        float x = Mathf.Clamp(screen.x - width * 0.5f, 2f, Screen.width - width - 2f);
        float y = Mathf.Clamp(Screen.height - screen.y - height, 2f, Screen.height - height - 2f);
        var bounds = new Rect(x, y, width, height);
        float step = height + 3f;
        int rowsAbove = Mathf.FloorToInt((y - 2f) / step);
        for (int row = 0; row <= pointMarkers.Count; row++)
        {
            bounds.y = y + (row <= rowsAbove ? -row : row - rowsAbove) * step;
            bool overlaps = false;
            foreach (var marker in pointMarkers)
                overlaps |= marker.Overlaps(bounds);
            if (!overlaps) break;
        }
        pointMarkers.Add(bounds);
        DrawWorldLabel(bounds, pointText.text, style, color);
    }

    void DrawPickupLabels(Camera cam, int font)
    {
        var style = LoopGui.Label(Mathf.RoundToInt(font * 0.8f), TextAnchor.LowerCenter);
        foreach (var pickup in Pickup.All)
        {
            var position = pickup.transform.position;
            if (Vector3.Distance(position, player.transform.position) > PickupLabelDistance)
                continue;
            var screen = cam.WorldToScreenPoint(position + Vector3.up * 1.4f);
            if (screen.z <= 0f)
                continue;
            var color = pickup.GearLoot.Count > 0 ? Gear.QualityColor(pickup.GearLoot[0].quality) : PickupColor;
            float width = font * 24;
            DrawWorldLabel(new Rect(screen.x - width * 0.5f, Screen.height - screen.y - font * 1.5f, width, font * 1.5f),
                pickup.DisplayLabel, style, color);
        }
    }

    void DrawWorldLabel(Rect bounds, string text, GUIStyle style, Color color)
    {
        if (inventoryBounds is { } inventory && inventory.Overlaps(bounds))
        {
            // OnGUI рисуется выше Canvas. Проверяем границы текста с учётом тени.
            float width = style.CalcSize(new GUIContent(text)).x + 3f;
            var textBounds = new Rect(bounds.center.x - width * 0.5f, bounds.y, width, bounds.height + 3f);
            if (inventory.Overlaps(textBounds))
                return;
        }
        LoopGui.Shadowed(bounds, text, style, color);
    }

    void DrawCache(RaidCache cache, Camera cam, int font)
    {
        var color = RaidCache.SignalColor;
        DrawPointMarker(cam, font, cache.transform.position, "ЦЕННЫЙ ЯЩИК", color);
        if (!cache.InReach)
            return;

        var style = LoopGui.Label(font, TextAnchor.MiddleCenter);
        float panelWidth = Mathf.Min(Screen.width - 24f, font * 22f);
        var panel = new Rect((Screen.width - panelWidth) * 0.5f, Screen.height * 0.61f, panelWidth, font * 3.1f);
        if (inventoryBounds is { } inventory && inventory.Overlaps(panel))
        {
            panel.width = Mathf.Min(panelWidth, inventory.xMin - 24f);
            panel.x = inventory.xMin - 12f - panel.width;
        }
        LoopGui.Panel(panel);
        float progress = cache.OpeningProgress;
        string action = progress < 0f
            ? $"Удерживай E / Y (△)  ·  {RaidCache.OpeningTime:0} с"
            : $"Вскрытие  ·  {Mathf.CeilToInt((1f - progress) * RaidCache.OpeningTime)} с";
        LoopGui.Shadowed(new Rect(panel.x, panel.y, panel.width, font * 1.45f), action, style, color);
        style = LoopGui.Label(Mathf.RoundToInt(font * 0.8f), TextAnchor.MiddleCenter);
        LoopGui.Shadowed(new Rect(panel.x, panel.y + font * 1.4f, panel.width, font * 1.3f),
            "Шум привлекает рейдеров", style, Color.white);
        if (progress >= 0f)
        {
            var oldColor = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(new Rect(panel.x, panel.yMax - 3f, panel.width * progress, 3f), Texture2D.whiteTexture);
            GUI.color = oldColor;
        }
    }

    void DrawBackpack(int font)
    {
        var style = LoopGui.Label(Mathf.RoundToInt(font * 0.8f), TextAnchor.LowerLeft);
        var items = backpack.Contents;
        float line = font * 1.1f;
        // Над строкой здоровья (её рисует SurvivorShooter внизу слева)
        float y = Screen.height - 20 - font * 2.2f;
        for (int i = Items.All.Length - 1; i >= 0; i--)
        {
            var id = Items.All[i];
            if (items[id] <= 0 || id == backpack.AmmoType)
                continue;
            string text = id == ItemId.Medkit ? $"{Items.Name(id)} {items[id]}  [H]"
                : id == ItemId.Grenade ? $"{Items.Name(id)} {items[id]}  [G]"
                : $"{Items.Name(id)} {items[id]}";
            LoopGui.Shadowed(new Rect(20, y - line, 400, line), text, style, Items.Tint(id));
            y -= line;
        }
        var color = backpack.IsFull ? new Color(1f, 0.5f, 0.4f) : Color.white;
        string weight = backpack.IsFull ? $"рюкзак полон {backpack.Weight}/{backpack.Capacity}" : $"рюкзак {backpack.Weight}/{backpack.Capacity}";
        LoopGui.Shadowed(new Rect(20, y - line, 400, line), weight, style, color);
        y -= line;
        // Что останется, если уничтожат
        var pocket = ProtectedPocket.Of(items, pocketMaterials);
        if (!pocket.IsEmpty)
            LoopGui.Shadowed(new Rect(20, y - line, 500, line), "защищённый карман: " + pocket.Describe(), style, PocketColor);
    }

    // Игрок только что шумел (выстрел, бег): рейдеры рядом могли услышать
    void DrawNoise(int font)
    {
        if (Time.time >= noisyUntil)
            return;
        var style = LoopGui.Label(Mathf.RoundToInt(font * 0.9f), TextAnchor.MiddleCenter);
        var color = new Color(1f, 0.8f, 0.4f, Mathf.Clamp01((noisyUntil - Time.time) / 0.5f));
        LoopGui.Shadowed(new Rect(0, Screen.height * 0.7f, Screen.width, font * 1.5f), "шум", style, color);
    }

    void DrawToasts(int font)
    {
        var style = LoopGui.Label(Mathf.RoundToInt(font * 0.9f), TextAnchor.LowerRight);
        float line = font * 1.2f;
        float y = Screen.height - 20 - font * 2.2f;
        for (int i = toasts.Count - 1; i >= 0; i--)
        {
            float age = Time.time - toasts[i].time;
            if (age > ToastLifetime)
            {
                toasts.RemoveAt(i);
                continue;
            }
            var color = toasts[i].color;
            color.a = Mathf.Clamp01((ToastLifetime - age) / 0.5f);
            var bounds = new Rect(0, y - line, Screen.width - 20, line);
            if (inventoryBounds is { } inventory && inventory.Overlaps(bounds))
                bounds.xMax = inventory.xMin - 12f;
            LoopGui.Shadowed(bounds, toasts[i].text, style, color);
            y -= line;
        }
    }

    void DrawNotices(int font)
    {
        var style = LoopGui.Label(Mathf.RoundToInt(font * 0.8f), TextAnchor.UpperCenter);
        float y = font * 1.5f;
        for (int i = notices.Count - 1; i >= 0; i--)
        {
            if (Time.time - notices[i].time > NoticeLifetime)
            {
                notices.RemoveAt(i);
                continue;
            }
            LoopGui.Shadowed(new Rect(0, y, Screen.width, font * 1.3f), notices[i].text, style, new Color(1f, 0.75f, 0.6f));
            y += font * 1.2f;
        }
    }

    static string DescribeResult(Profile.RaidResult result)
    {
        string text = result.extracted ? "Вынесено: " + result.DescribeExtracted() : "Потеряно: " + result.DescribeLost();
        if (!result.kept.IsEmpty)
            text += "\nЗащищённый карман сохранил: " + result.kept.Describe();
        if (result.lostGear.Length > 0)
            text += "\nСнаряжение потеряно: " + string.Join(", ", result.lostGear);
        if (result.savedGear.Length > 0)
            text += "\nСнаряжение сохранено: " + string.Join(", ", result.savedGear);
        return text;
    }

    /// <summary>Итог вылазки из Profile.LastRaid; true — нажата кнопка «На базу»</summary>
    public bool DrawSummary()
    {
        float flashAge = Time.time - extractionFlashStart;
        if (flashAge >= 0f && flashAge < 0.85f)
        {
            float alpha = (1f - flashAge / 0.85f) * 0.34f;
            var old = GUI.color;
            GUI.color = new Color(0.32f, 1f, 0.82f, alpha);
            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture);
            GUI.color = old;
        }

        int font = LoopGui.FontSize;
        var result = Profile.LastRaid;
        // LoopGui.Label переиспользует один стиль. Заголовок не должен менять размер уже измеренного текста.
        summaryBody ??= new GUIStyle(GUI.skin.label) { richText = false, wordWrap = true, alignment = TextAnchor.MiddleCenter };
        summaryButton ??= new GUIStyle(GUI.skin.button);
        summaryText ??= new GUIContent(DescribeResult(result));
        summaryBody.fontSize = summaryButton.fontSize = font;
        float w = Mathf.Min(Screen.width - 40, font * 30);
        float h = Mathf.Max(font * 11, font * 7 + summaryBody.CalcHeight(summaryText, w - font * 2));
        var rect = new Rect((Screen.width - w) * 0.5f, (Screen.height - h) * 0.5f, w, h);
        LoopGui.Panel(rect, 0.9f);
        var title = LoopGui.Label(Mathf.RoundToInt(font * 1.5f), TextAnchor.MiddleCenter);
        LoopGui.Shadowed(new Rect(rect.x, rect.y + font * 0.5f, w, font * 2.5f), result.extracted ? "Эвакуация удалась" : "Эвакуация не удалась",
            title, result.extracted ? ExtractColor : new Color(1f, 0.45f, 0.4f));
        LoopGui.Shadowed(new Rect(rect.x + font, rect.y + font * 3.5f, w - font * 2, h - font * 7), summaryText.text, summaryBody, Color.white);

        return GUI.Button(new Rect(rect.x + (w - font * 10) * 0.5f, rect.yMax - font * 2.8f, font * 10, font * 2),
            "На базу  [Enter]", summaryButton);
    }
}
