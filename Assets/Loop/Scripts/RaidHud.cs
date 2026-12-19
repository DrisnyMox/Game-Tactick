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
    static readonly Color PickupColor = new(1f, 0.85f, 0.4f);
    static readonly Color PocketColor = new(0.55f, 0.85f, 1f);

    readonly CharacterHealth player;
    readonly Backpack backpack;
    readonly int pocketMaterials;
    readonly List<Toast> toasts = new();
    readonly List<(string text, float time)> notices = new();
    Rect? inventoryBounds;
    // Игрок шумел (выстрел или бег): HUD показывает «шум» до этого времени
    float noisyUntil;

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

    /// <summary>HUD во время вылазки</summary>
    public void Draw(RaidCache cache, Rect? openInventoryBounds)
    {
        inventoryBounds = openInventoryBounds;
        int font = LoopGui.FontSize;
        var cam = Camera.main;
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
            DrawPointMarker(cam, font, zone.transform.position, "ЭВАКУАЦИЯ", ExtractColor);

            float held = zone.HeldBy(player);
            if (held >= 0f)
            {
                var center = LoopGui.Label(font * 2, TextAnchor.MiddleCenter);
                int left = Mathf.CeilToInt(zone.HoldTime - held);
                LoopGui.Shadowed(new Rect(0, Screen.height * 0.25f, Screen.width, font * 3), $"Эвакуация через {left}", center, ExtractColor);
            }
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
        DrawWorldLabel(new Rect(screen.x - 150, Screen.height - screen.y - font * 2.5f, 300, font * 2.5f),
            $"{title}\n{Mathf.RoundToInt(distance)} м", style, color);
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
        for (int i = Items.Count - 1; i >= 0; i--)
        {
            var id = (ItemId)i;
            if (items[id] <= 0 || id == ItemId.Ammo)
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

    /// <summary>Итог вылазки из Profile.LastRaid; true — нажата кнопка «На базу»</summary>
    public bool DrawSummary()
    {
        int font = LoopGui.FontSize;
        var result = Profile.LastRaid;
        float w = Mathf.Min(Screen.width - 40, font * 26);
        var body = LoopGui.Label(font, TextAnchor.UpperCenter);
        body.wordWrap = true;
        string text = result.extracted ? "Вынесено: " + result.DescribeExtracted() : "Потеряно: " + result.DescribeLost();
        if (!result.kept.IsEmpty)
            text += "\nЗащищённый карман сохранил: " + result.kept.Describe();
        if (result.lostGear.Length > 0)
            text += "\nСнаряжение потеряно: " + string.Join(", ", result.lostGear);
        if (result.savedGear.Length > 0)
            text += "\nСнаряжение сохранено: " + string.Join(", ", result.savedGear);
        if (result.unlocked.Length > 0)
            text += "\n\nОткрыты рецепты: " + string.Join(", ", result.unlocked);
        float h = Mathf.Max(font * 13, font * 7 + body.CalcHeight(new GUIContent(text), w - font * 2));
        var rect = new Rect((Screen.width - w) * 0.5f, (Screen.height - h) * 0.5f, w, h);
        LoopGui.Panel(rect, 0.85f);
        var title = LoopGui.Label(font * 2, TextAnchor.UpperCenter);
        LoopGui.Shadowed(new Rect(rect.x, rect.y + font, w, font * 3), result.extracted ? "Эвакуация удалась" : "Эвакуация не удалась",
            title, result.extracted ? ExtractColor : new Color(1f, 0.45f, 0.4f));
        LoopGui.Shadowed(new Rect(rect.x + font, rect.y + font * 4, w - font * 2, h - font * 7), text, body, Color.white);
        body.wordWrap = false;

        return GUI.Button(new Rect(rect.x + (w - font * 10) * 0.5f, rect.yMax - font * 2.8f, font * 10, font * 2), "На базу  [Enter]");
    }
}
