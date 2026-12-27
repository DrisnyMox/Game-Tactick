using System.Collections.Generic;
using UnityEngine;
using static BaseScreenUI;

/// <summary>
/// HUD вылазки: метки эвакуации с расстоянием, отсчёт в круге, подписи добычи, рюкзак и защищённый карман,
/// «шум», всплывающие «+1 Дерево», сообщения. Рисует на HudCanvas, который заводит RaidDirector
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

    // Подпись метки «название + расстояние»: собирается заново, только когда меняется целое число метров
    sealed class MarkerText
    {
        int shown = -1;
        string text;

        public string At(string title, int meters)
        {
            if (meters != shown)
            {
                shown = meters;
                text = $"{title}\n{meters} м";
            }
            return text;
        }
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
    static readonly string OpenHint = $"Удерживай E / Y (△)  ·  {RaidCache.OpeningTime:0} с";

    readonly CharacterHealth player;
    readonly Backpack backpack;
    readonly int pocketMaterials;
    readonly List<Toast> toasts = new();
    readonly List<(string text, float time)> notices = new();
    readonly List<Rect> pointMarkers = new(4);
    // По одной на точку эвакуации, в порядке ExtractionZone.All
    readonly List<MarkerText> zoneTexts = new(4);
    readonly MarkerText cacheText = new();
    HudCanvas canvas;
    Rect? inventoryBounds;
    // Игрок шумел (выстрел или бег): HUD показывает «шум» до этого времени
    float noisyUntil;
    int lastWeight = -1, lastCapacity = -1, lastMeds = -1, lastGrenades = -1;
    readonly int[] materials = new int[Items.Count];
    string weightText, pocketText, suppliesText, countdown, openingText;
    int remaining = -1, openingLeft = -1;
    float noticesY;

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
    public void Draw(HudCanvas canvas, RaidCache cache, Rect? openInventoryBounds)
    {
        this.canvas = canvas;
        inventoryBounds = openInventoryBounds;
        noticesY = LoopGui.FontSize * 1.5f;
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
        var zones = ExtractionZone.All;
        for (int i = 0; i < zones.Count; i++)
        {
            var zone = zones[i];
            if (zoneTexts.Count <= i)
                zoneTexts.Add(new MarkerText());
            float held = zone.HeldBy(player);
            if (held < 0f)
            {
                DrawPointMarker(cam, font, zone.transform.position, "ЭВАКУАЦИЯ", zoneTexts[i], ExtractColor);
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

            noticesY = panel.yMax + font * 0.3f;
            pointMarkers.Add(panel);
            canvas.Strip(panel, tint);
            canvas.Fill(new Rect(panel.x, panel.y, panel.width, 2f), new Color(tint.r, tint.g, tint.b, 0.72f));

            if (left != remaining)
            {
                remaining = left;
                countdown = $"ЭВАКУАЦИЯ ЧЕРЕЗ {left} С";
            }
            canvas.Shadowed(new Rect(panel.x, panel.y + font * 0.25f, panel.width, font * 1.50f),
                countdown, font * 1.15f, tint);

            canvas.Shadowed(new Rect(panel.x, panel.y + font * 1.72f, panel.width, font * 1.10f),
                "Оставайся в зелёном круге", font * 0.76f, new Color(0.84f, 0.96f, 0.92f));

            float barMargin = 12f;
            float barWidth = Mathf.Max(0f, panel.width - barMargin * 2f);
            var barBg = new Rect(panel.x + barMargin, panel.yMax - font * 0.55f, barWidth, 4f);
            canvas.Fill(barBg, new Color(0.16f, 0.28f, 0.26f, 0.9f));
            canvas.Fill(new Rect(barBg.x, barBg.y, barBg.width * progress, barBg.height), tint);
            if (progress > 0.01f)
                canvas.Fill(new Rect(barBg.x + barBg.width * progress - 2f, barBg.y - 1f, 3f, barBg.height + 2f),
                    new Color(1f, 1f, 1f, 0.9f));
        }
    }

    void DrawPointMarker(Camera cam, int font, Vector3 position, string title, MarkerText marker, Color color)
    {
        var screen = cam.WorldToScreenPoint(position + Vector3.up * 3f);
        if (screen.z <= 0f || screen.x < 0f || screen.x > Screen.width ||
            screen.y < 0f || screen.y > Screen.height)
            return;

        float distance = RaidDirector.Flat(position - player.transform.position).magnitude;
        string text = marker.At(title, Mathf.RoundToInt(distance));
        // С высадки дальний выход и ящик в храме могут лежать на одном луче.
        // Сохраняем направление на цель, смещая только пересекающиеся подписи.
        float width = canvas.Width(text, font) + font;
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
            foreach (var taken in pointMarkers)
                overlaps |= taken.Overlaps(bounds);
            if (!overlaps) break;
        }
        pointMarkers.Add(bounds);
        DrawWorldLabel(bounds, text, font, color);
    }

    void DrawPickupLabels(Camera cam, int font)
    {
        float size = font * 0.8f;
        foreach (var pickup in Pickup.All)
        {
            var position = pickup.transform.position;
            if (Vector3.Distance(position, player.transform.position) > PickupLabelDistance)
                continue;
            var screen = cam.WorldToScreenPoint(position + Vector3.up * 1.4f);
            if (screen.z <= 0f)
                continue;
            var color = pickup.GearLoot.Count > 0 ? Gear.QualityColor(pickup.GearLoot[0].quality) : PickupColor;
            float width = canvas.Width(pickup.DisplayLabel, size) + font;
            DrawWorldLabel(new Rect(screen.x - width * 0.5f, Screen.height - screen.y - font * 1.5f, width, font * 1.5f),
                pickup.DisplayLabel, size, color);
        }
    }

    void DrawWorldLabel(Rect bounds, string text, float size, Color color)
    {
        if (inventoryBounds is { } inventory && inventory.Overlaps(bounds))
            return;
        canvas.Strip(bounds, color, 0.79f);
        canvas.Shadowed(bounds, text, size, Color.Lerp(color, Color.white, 0.25f));
    }

    void DrawCache(RaidCache cache, Camera cam, int font)
    {
        var color = RaidCache.SignalColor;
        DrawPointMarker(cam, font, cache.transform.position, "ЦЕННЫЙ ЯЩИК", cacheText, color);
        if (!cache.InReach)
            return;

        float panelWidth = Mathf.Min(Screen.width - 24f, font * 22f);
        var panel = new Rect((Screen.width - panelWidth) * 0.5f, Screen.height * 0.61f, panelWidth, font * 3.1f);
        if (inventoryBounds is { } inventory && inventory.Overlaps(panel))
        {
            panel.width = Mathf.Min(panelWidth, inventory.xMin - 24f);
            panel.x = inventory.xMin - 12f - panel.width;
        }
        canvas.Strip(panel, color);
        float progress = cache.OpeningProgress;
        string action = OpenHint;
        if (progress >= 0f)
        {
            int left = Mathf.CeilToInt((1f - progress) * RaidCache.OpeningTime);
            if (left != openingLeft)
            {
                openingLeft = left;
                openingText = $"Вскрытие  ·  {left} с";
            }
            action = openingText;
        }
        canvas.Shadowed(new Rect(panel.x, panel.y, panel.width, font * 1.45f), action, font, color);
        canvas.Shadowed(new Rect(panel.x, panel.y + font * 1.4f, panel.width, font * 1.3f),
            "Шум привлекает рейдеров", font * 0.8f, Color.white);
        if (progress >= 0f)
            canvas.Fill(new Rect(panel.x, panel.yMax - 3f, panel.width * progress, 3f), color);
    }

    void DrawBackpack(int font)
    {
        var items = backpack.Contents;
        bool changed = false;
        for (var id = ItemId.Wood; id <= ItemId.Tech; id++)
        {
            if (materials[(int)id] == items[id]) continue;
            materials[(int)id] = items[id];
            changed = true;
        }
        if (changed)
        {
            var pocket = ProtectedPocket.Of(items, pocketMaterials);
            pocketText = pocket.IsEmpty ? null : "Карман   " + pocket.Describe();
        }
        int weight = backpack.Weight, capacity = backpack.Capacity;
        if (lastWeight != weight || lastCapacity != capacity)
        {
            lastWeight = weight;
            lastCapacity = capacity;
            weightText = $"{weight} / {capacity}";
        }
        if (lastMeds != items[ItemId.Medkit] || lastGrenades != items[ItemId.Grenade])
        {
            lastMeds = items[ItemId.Medkit];
            lastGrenades = items[ItemId.Grenade];
            suppliesText = $"[H] Аптечка  {lastMeds}      [G] Граната  {lastGrenades}";
        }

        float f = font, x = 0.85f * f;
        float h = (pocketText == null ? 3.52f : 4.84f) * f;
        float y = Screen.height - f * 3.7f - h;
        var color = weight >= capacity ? Warning : Accent;
        canvas.Strip(new Rect(x, y, 15 * f, h), color);
        x += 0.55f * f;
        canvas.Caption(new Rect(x, y, 9 * f, 1.6f * f), weight >= capacity ? "[Tab]  Рюкзак полон" : "[Tab]  Рюкзак", 0.84f * f, color);
        canvas.Caption(new Rect(x + 9 * f, y, 4.8f * f, 1.6f * f), weightText, 0.88f * f, Ink, TextAnchor.MiddleRight);
        var gauge = new Rect(x + 0.12f * f, y + 1.58f * f, f * 13.6f, f * 0.15f);
        canvas.Fill(gauge, Surface);
        gauge.width *= Mathf.Clamp01((float)weight / capacity);
        canvas.Fill(gauge, color);
        canvas.Caption(new Rect(x, y + 1.88f * f, 14 * f, 1.4f * f), suppliesText, 0.79f * f, Ink);
        if (pocketText != null)
            canvas.Caption(new Rect(x, y + 3.2f * f, 14 * f, 1.4f * f), pocketText, 0.78f * f, PocketColor);
    }

    // Игрок только что шумел (выстрел, бег): рейдеры рядом могли услышать
    void DrawNoise(int font)
    {
        if (Time.time >= noisyUntil)
            return;
        var color = new Color(1f, 0.8f, 0.4f, Mathf.Clamp01((noisyUntil - Time.time) / 0.5f));
        canvas.Shadowed(new Rect(0, Screen.height * 0.7f, Screen.width, font * 1.5f), "Шум слышен рядом", font * 0.9f, color);
    }

    void DrawToasts(int font)
    {
        float size = font * 0.84f;
        float line = font * 1.6f;
        float y = Screen.height - font * 4f;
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
            bounds.xMin = bounds.xMax - canvas.Width(toasts[i].text, size) - font;
            bounds.y += font * (1 - WorkbenchScreen.EaseOut(age / 0.16f));
            bounds.height -= 2;
            canvas.Strip(bounds, color, color.a * 0.82f);
            canvas.Shadowed(bounds, toasts[i].text, size, Color.Lerp(color, new Color(1, 1, 1, color.a), 0.45f));
            y -= line;
        }
    }

    void DrawNotices(int font)
    {
        float size = font * 0.8f;
        float y = noticesY;
        for (int i = notices.Count - 1; i >= 0; i--)
        {
            if (Time.time - notices[i].time > NoticeLifetime)
            {
                notices.RemoveAt(i);
                continue;
            }
            float width = canvas.Width(notices[i].text, size) + font;
            float center = inventoryBounds?.xMin * 0.5f ?? Screen.width * 0.5f;
            var box = new Rect(center - width / 2, y, width, font * 1.5f);
            canvas.Strip(box, Warning, 0.78f);
            canvas.Caption(box, notices[i].text, font * 0.8f, Ink, TextAnchor.MiddleCenter);
            y += font * 1.65f;
        }
    }

}
