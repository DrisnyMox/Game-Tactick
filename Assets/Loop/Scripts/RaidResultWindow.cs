using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using static BaseScreenUI;
using static WorkbenchScreen;
using Kind = EquipmentGlyph.Kind;

/// <summary>Единственный отчёт вылазки. Обращается только к уже рассчитанному итогу и комплекту на базе.</summary>
internal sealed class RaidResultWindow
{
    const int PageSize = 5;
    const TextAnchor Right = TextAnchor.MiddleRight;
    const TextAnchor Center = TextAnchor.MiddleCenter;
    static readonly Color Coral = new Color32(255, 133, 112, 255);
    static readonly Color Slate = new Color32(17, 33, 42, 252);
    static readonly Color RowColor = new Color32(27, 46, 56, 255);

    sealed class ItemRow
    {
        public RectTransform root;
        public Image icon;
        public TradeMaterialIcon material;
        public Text name, source, value;
    }

    readonly Profile.RaidResult result;
    readonly IReadOnlyList<GearPiece> finds;
    readonly Sprite[] gearIcons, supplyIcons;
    readonly List<ItemId> items = new();
    readonly ItemRow[] rows = new ItemRow[PageSize];
    readonly bool free;
    readonly Action leave;
    readonly CanvasGroup group;
    readonly RectTransform page;
    readonly float opened;
    RectTransform emblem;
    RawImage halo;
    WorkbenchBurst impact;
    Image rule;
    Button previous, next;
    Text pageLabel;
    int first;
    bool animating = true;
    Color Tone => result.extracted ? Aqua : Coral;
    RectTransform reward;
    WorkbenchBurst sparks;
    Color rarity;
    Text experience;
    int Total => result.lostGear.Length + items.Count + finds.Count;

    public RaidResultWindow(Transform parent, Profile.RaidResult result, IReadOnlyList<GearPiece> finds,
        bool free, ArenaShape shape, int raid, int pocketSize, Sprite[] gearIcons, Sprite[] supplyIcons,
        Texture2D glow, Action leave)
    {
        this.result = result;
        this.finds = finds;
        this.free = free;
        this.gearIcons = gearIcons;
        this.supplyIcons = supplyIcons;
        this.leave = leave;
        foreach (var item in Items.All)
            if (result.items[item] > 0)
                items.Add(item);

        page = BuildPage(result.extracted ? "Extraction Canvas" : "Defeat Canvas", parent, out var screen);
        screen.GetComponent<Canvas>().pixelPerfect = true;
        page.parent.GetComponent<Image>().color = new Color32(4, 13, 21, 241);
        group = screen.AddComponent<CanvasGroup>();
        Header(shape, raid, glow);
        BuildItems();
        if (result.extracted)
            BuildRewards(glow);
        else
            BuildSaved(pocketSize);
        Footer();
        opened = Time.unscaledTime;
        screen.SetActive(true);
        Animate(0);
    }

    static Text Fit(Text text)
    {
        text.horizontalOverflow = HorizontalWrapMode.Wrap;
        text.resizeTextMaxSize = text.fontSize;
        text.resizeTextMinSize = 18;
        text.resizeTextForBestFit = true;
        return text;
    }

    Sprite Icon(GearPiece piece) => gearIcons[(int)piece.kind * Gear.QualityCount + (int)piece.quality];

    void Header(ArenaShape shape, int raid, Texture2D glow)
    {
        halo = Picture("Impact glow", page, new Rect(-16, -53, 344, 344), glow);
        Emblem(page, Kind.Radar, new Rect(63, 26, 186, 186), Tone * new Color(1, 1, 1, 0.64f));
        emblem = Emblem(page, result.extracted ? Kind.Check : Kind.BrokenShield, new Rect(103, 66, 106, 106), Tone).rectTransform;
        CenterPivot(emblem);
        impact = Burst(page, new Rect(56, 19, 200, 200));
        Label("Title", page, new Rect(267, 48, 697, 82), result.extracted ? "ЭВАКУАЦИЯ" : "ПОРАЖЕНИЕ", 65, Ink, bold: true);
        Label("Outcome", page, new Rect(273, 133, 695, 45), result.extracted ? "Добыча сохранена" : "Не удалось эвакуироваться", 29, Tone);
        Label("Raid", page, new Rect(970, 62, 560, 38),
            $"ВЫЛАЗКА №{raid}     /     {(free ? "БЕСПЛАТНЫЙ НАБОР" : "СВОЙ КОМПЛЕКТ")}", 21, Muted, Right, true);
        Label("Region", page, new Rect(945, 102, 585, 60), RaidMapScreen.RegionName(shape), 36, Ink, Right, true);
    }

    void BuildItems()
    {
        var panel = Block(result.extracted ? "Cargo" : "Losses", page, new Rect(70, 218, 760, 512), Slate).rectTransform;
        Block("Loss rule", panel, new Rect(0, 0, 760, 4), Tone);
        Emblem(panel, result.extracted ? Kind.Check : Kind.Close, new Rect(22, 23, 36, 36), Tone);
        Label("Lost", panel, new Rect(69, 15, 400, 52), result.extracted ? "Вынесено" : "Потеряно", 32, Tone, bold: true);
        if (Total == 0)
        {
            Emblem(panel, Kind.Check, new Rect(350, 202, 60, 60), Accent);
            Label("No loss", panel, new Rect(20, 266, 720, 54), result.extracted ? "Рюкзак пуст" : "Потерь нет", 32, Ink, Center, true);
            Label("Empty", panel, new Rect(20, 326, 720, 44), result.extracted ? "Ты вернулся на базу без добычи." : "Рюкзак пуст. Личные вещи в безопасности.", 23, Muted, Center);
            return;
        }

        if (Total > PageSize)
        {
            previous = Arrow(panel, 531, -1);
            next = Arrow(panel, 681, 1);
            pageLabel = Fit(Label("Page", panel, new Rect(591, 17, 88, 46), "", 22, Ink, Center, true));
        }

        // Даже при большом числе находок строим только одну страницу. Строки привязаны к индексам снимка.
        int count = Mathf.Min(Total, PageSize);
        float stride = Mathf.Min(136, 422f / count);
        float h = stride - 7;
        float size = Mathf.Min(100, h - 8);
        float start = 79 + (422 - stride * count) * 0.5f;
        for (int i = 0; i < count; i++)
        {
            var root = Block((result.extracted ? "Cargo " : "Loss ") + i, panel, new Rect(20, start + i * stride, 720, h), RowColor).rectTransform;
            var iconBounds = new Rect(61 - size / 2, (h - size) / 2, size, size);
            var material = Place("Material", root, iconBounds).gameObject.AddComponent<TradeMaterialIcon>();
            material.raycastTarget = false;
            rows[i] = new ItemRow
            {
                root = root,
                icon = ItemIcon(root, iconBounds),
                material = material,
                name = Fit(Label("Name", root, new Rect(124, h / 2 - 35, 438, 38), "", 26, Ink, bold: true)),
                source = Label("Source", root, new Rect(124, h / 2 + 2, 434, 32), "", 21, Muted),
                value = Fit(Label("Value", root, new Rect(555, 0, 144, h), "", 24, Ink, Right, true))
            };
        }
        ShowPage(0);
    }

    Button Arrow(RectTransform panel, float x, int direction)
    {
        var button = Control(direction < 0 ? "Previous" : "Next", panel, new Rect(x, 16, 58, 50),
            "", () => ShowPage(first + direction * PageSize));
        var arrow = Emblem((RectTransform)button.transform, Kind.Next, new Rect(13, 9, 32, 32), Ink);
        CenterPivot(arrow.rectTransform);
        arrow.rectTransform.localScale = new Vector3(direction, 1, 1);
        return button;
    }

    void ShowPage(int index)
    {
        if (index < 0 || index >= Total)
            return;
        first = index;
        if (pageLabel)
        {
            pageLabel.text = $"{1 + first / PageSize} / {1 + (Total - 1) / PageSize}";
            previous.gameObject.SetActive(first > 0);
            next.gameObject.SetActive(first + PageSize < Total);
        }
        for (int i = 0; i < rows.Length && rows[i] != null; i++)
        {
            var row = rows[i];
            int n = first + i;
            row.root.gameObject.SetActive(n < Total);
            if (n >= Total)
                continue;
            if (result.extracted)
            {
                if (n < finds.Count)
                    ShowGear(row, finds[n], "В запасе");
                else
                    ShowItem(row, items[n - finds.Count]);
            }
            else if (n < result.lostGear.Length)
                ShowGear(row, result.lostGear[n], "Свой комплект");
            else if (n < result.lostGear.Length + items.Count)
                ShowItem(row, items[n - result.lostGear.Length]);
            else
                ShowGear(row, finds[n - result.lostGear.Length - items.Count], "Находка");
        }
    }

    void ShowGear(ItemRow row, GearPiece piece, string origin)
    {
        row.material.enabled = false;
        row.icon.enabled = true;
        row.icon.sprite = Icon(piece);
        row.name.text = Gear.Name(piece.kind);
        row.source.text = origin + "   ·   " + Gear.SlotName(Gear.Slot(piece.kind));
        row.value.color = Color.Lerp(Gear.QualityColor(piece.quality), Ink, 0.28f);
        row.value.text = Gear.QualityName(piece.quality);
    }

    void ShowItem(ItemRow row, ItemId id)
    {
        bool material = Items.IsMaterial(id);
        row.icon.enabled = !material;
        row.material.enabled = material;
        if (material)
            row.material.Show(id);
        else
            row.icon.sprite = supplyIcons[(int)id];
        row.name.text = Items.Name(id);
        row.source.text = result.extracted ? (material ? "На складе" : "В рюкзаке") :
            material ? "Материал" : Items.IsAmmo(id) ? "Боеприпасы" : "Припасы";
        row.value.text = $"×{result.items[id]}";
        row.value.color = Ink;
    }

    void BuildRewards(Texture2D glow)
    {
        var panel = Block("Rewards", page, new Rect(854, 218, 676, 512), Slate).rectTransform;
        var featured = finds.Count > 0 ? finds[0] : result.issued ?? Profile.WornIn(GearSlot.Weapon);
        rarity = Color.Lerp(Gear.QualityColor(featured.quality), Ink, 0.25f);
        Block("Rule", panel, new Rect(0, 0, 676, 4), rarity);
        Picture("Halo", panel, new Rect(-18, 0, 234, 234), glow).color = rarity * new Color(1, 1, 1, 0.42f);
        reward = ItemIcon(panel, new Rect(9, 26, 184, 184)).rectTransform;
        reward.GetComponent<Image>().sprite = Icon(featured);
        CenterPivot(reward);
        sparks = Burst(panel, new Rect(0, 17, 202, 202));
        string heading = finds.Count > 0 ? "САМАЯ РЕДКАЯ НАХОДКА" : free ? "ВЫДАННОЕ ОРУЖИЕ" : "ТВОЁ ОРУЖИЕ";
        Label("Heading", panel, new Rect(205, 27, 445, 37), heading, 21, Muted, bold: true);
        Fit(Label("Gear", panel, new Rect(205, 68, 450, 54), Gear.Name(featured.kind), 31, Ink, bold: true));
        Label("Quality", panel, new Rect(205, 121, 440, 41), Gear.QualityName(featured.quality), 25, rarity, bold: true);
        string location = result.issued != null && !Gear.IsFree(result.issued)
            ? $"Выдано в запас   /   {Gear.Name(result.issued.kind)}"
            : free ? "Базовая винтовка уже была у тебя" : "Твой комплект снова надет";
        if (finds.Count == 0 && free && !Gear.IsFree(result.issued))
            location = "Теперь в запасе снаряжения";
        Fit(Label("Loadout", panel, new Rect(24, 202, 628, 42), location, 22, Ink, Center));
        Block("Divider", panel, new Rect(24, 256, 628, 2), Border);
        Label("Workshop", panel, new Rect(25, 269, 450, 44), "Опыт комплектов", 28, Ink, bold: true);
        experience = Label("XP", panel, new Rect(461, 269, 190, 44), "+0", 30, Aqua, Right, true);
        int row = 0;
        for (int i = 0; i < result.learned.Length; i++)
        {
            int delta = result.learned[i];
            if (delta == 0)
                continue;
            var set = (GearSet)i;
            int level = Crafting.Level(set);
            int fromLevel = level;
            while (fromLevel > 0 && Crafting.Xp(set) - delta < Crafting.XpForLevel(fromLevel))
                fromLevel--;
            int y = 310 + row++ * 38;
            Fit(Label("Set", panel, new Rect(26, y, 345, 40), Gear.SetName(set), 23, Ink));
            string levelText = level > fromLevel ? $"Ур. {fromLevel} → {level}" : $"Ур. {level}";
            Label("Level", panel, new Rect(348, y, 168, 40), levelText, 22, level > fromLevel ? Warning : Muted, Right);
            Label("Gain", panel, new Rect(516, y, 134, 40), $"+{delta}", 24, Aqua, Right, true);
        }
        if (row == 0)
            Label("Guide", panel, new Rect(26, 331, 620, 135), finds.Count > 0
                ? "Эти находки не повысили опыт комплектов. Все найденные вещи доступны на базе."
                : "Выноси найденное снаряжение, чтобы развивать комплекты на верстаке.", 25, Muted, wrap: true);
    }

    void BuildSaved(int pocketSize)
    {
        var panel = Block("Saved", page, new Rect(854, 218, 676, 512), Slate).rectTransform;
        Block("Saved rule", panel, new Rect(0, 0, 676, 4), Aqua);
        Emblem(panel, Kind.Check, new Rect(24, 22, 38, 38), Aqua);
        Label("Saved heading", panel, new Rect(73, 15, 568, 52), "Сохранено", 32, Aqua, bold: true);

        var pocket = Block("Pocket", panel, new Rect(20, 79, 636, 116), new Color32(22, 59, 62, 255)).rectTransform;
        Emblem(pocket, Kind.Lock, new Rect(18, 15, 29, 29), Aqua);
        Label("Heading", pocket, new Rect(58, 10, 546, 39), "Защищённый карман", 23, Aqua, bold: true);
        if (result.kept.IsEmpty)
        {
            Label("Empty", pocket, new Rect(24, 54, 590, 46), "В кармане не было материалов.", 24, Ink);
        }
        else
        {
            // ProtectedPocket оставляет только один вид материала.
            foreach (var id in Items.All)
            {
                if (result.kept[id] == 0)
                    continue;
                var icon = Place("Material", pocket, new Rect(14, 47, 62, 62)).gameObject.AddComponent<TradeMaterialIcon>();
                icon.raycastTarget = false;
                icon.Show(id);
                Label("Material name", pocket, new Rect(90, 49, 366, 54), $"{Items.Name(id)}  ×{result.kept[id]}", 27, Ink, bold: true);
                Label("Destination", pocket, new Rect(449, 49, 165, 54), "На складе", 23, Aqua, Right);
            }
        }

        int count = result.savedGear.Length;
        if (count > 0)
        {
            Label("Reserve", panel, new Rect(26, 202, 624, 43), "В запасе снаряжения", 24, Ink, bold: true);
            float step = Mathf.Min(80, 252f / count);
            for (int i = 0; i < count; i++)
            {
                var piece = result.savedGear[i];
                var row = Place("Returned " + i, panel, new Rect(23, 246 + i * step, 630, step));
                ItemIcon(row, new Rect(0, 0, step, step)).sprite = Icon(piece);
                Fit(Label("Name", row, new Rect(85, 0, 395, step), Gear.Name(piece.kind), 23, Ink));
                Fit(Label("Quality", row, new Rect(482, 0, 146, step), Gear.QualityName(piece.quality), 21,
                    Color.Lerp(Gear.QualityColor(piece.quality), Ink, 0.28f), Right, true));
            }
            return;
        }

        Label("Outfit", panel, new Rect(24, 223, 625, 42), "Твой комплект на базе", 25, Ink, bold: true);
        int slot = 0;
        foreach (var piece in Profile.Worn())
        {
            var tile = Block("Worn " + piece.kind, panel, new Rect(21 + 108 * slot++, 279, 94, 94), RowColor).rectTransform;
            ItemIcon(tile, new Rect(2, 2, 90, 90)).sprite = Icon(piece);
        }
        string note;
        if (free)
            note = "Личное снаряжение и рюкзак остались на базе.";
        else if (Array.Exists(result.lostGear, piece => Gear.IsWeapon(piece.kind)))
        {
            var weapon = Profile.WornIn(GearSlot.Weapon).kind;
            note = $"В руках теперь «{Gear.Name(weapon)}». Боеприпасы — {Items.Name(Items.AmmoFor(weapon)).ToLowerInvariant()}.";
        }
        else if (result.lostGear.Length > 0)
            note = Array.Exists(result.lostGear, piece => Gear.Slot(piece.kind) == GearSlot.Head)
                ? "Слот шлема пуст. В базовом наборе нет шлема."
                : "Вместо потерянных вещей на тебе одежда из базового набора.";
        else
            note = pocketSize > 0 ? $"Карман отправляет на склад до {pocketSize} шт. самого ценного материала."
                : "Базовые вещи остаются у тебя после поражения.";
        Label("Rule", panel, new Rect(24, 394, 618, 92), note, 24, Muted, wrap: true);
    }

    void Footer()
    {
        rule = Block("Divider", page, new Rect(70, 757, 1460, 2), Border);
        Emblem(page, Kind.Info, new Rect(72, 798, 38, 38), Accent);
        Label("Next heading", page, new Rect(128, 779, 925, 41), "Перед следующей вылазкой", 26, Ink, bold: true);
        string hint = result.extracted ? "На базе открой снаряжение [I], чтобы проверить комплект и рюкзак."
            : free ? "На причале можно снова выбрать бесплатный набор."
            : "На базе открой снаряжение [I] и пополни рюкзак.";
        Label("Next step", page, new Rect(128, 819, 955, 38), hint, 23, Muted);
        var button = Control("Return to base", page, new Rect(1100, 782, 430, 78),
            "На базу    [Enter]", () => leave(), true, 29);
        BindPress(button, button.GetComponentInChildren<Text>());
    }

    public void Update()
    {
        if (animating)
            Animate(Time.unscaledTime - opened);
        var keyboard = Keyboard.current;
        var pad = Gamepad.current;
        if (keyboard?.enterKey.wasPressedThisFrame == true || keyboard?.numpadEnterKey.wasPressedThisFrame == true ||
            pad?.buttonSouth.wasPressedThisFrame == true)
        {
            leave();
            return;
        }
        if (!pageLabel)
            return;
        float wheel = Mouse.current?.scroll.y.ReadValue() ?? 0;
        if (wheel > 0 || keyboard?.leftArrowKey.wasPressedThisFrame == true || pad?.dpad.left.wasPressedThisFrame == true)
            ShowPage(first - PageSize);
        else if (wheel < 0 || keyboard?.rightArrowKey.wasPressedThisFrame == true || pad?.dpad.right.wasPressedThisFrame == true)
            ShowPage(first + PageSize);
    }

    void Animate(float age)
    {
        group.alpha = EaseOut(age / 0.24f);
        group.interactable = age >= 0.1f;
        float scale = Mathf.LerpUnclamped(1.52f, 1, Pop(age / 0.34f));
        emblem.localScale = Vector3.one * scale;
        float pulse = Mathf.Sin(Mathf.PI * Mathf.Clamp01(age / 0.55f));
        halo.color = new Color(Tone.r, Tone.g, Tone.b, 0.26f + pulse * 0.47f);
        impact.Show(Mathf.Clamp01(age / 0.58f), Tone, result.extracted, false);
        if (reward)
        {
            reward.localScale = Vector3.one * Pop((age - 0.12f) / 0.42f);
            sparks.Show(Mathf.Clamp01((age - 0.28f) / 0.56f), rarity, true, false);
            int xp = Mathf.RoundToInt(result.gearXpGained * EaseOut((age - 0.3f) / 0.54f));
            if (xp != displayedXp)
            {
                displayedXp = xp;
                experience.text = $"+{xp}";
            }
        }
        rule.rectTransform.sizeDelta = new Vector2(1460 * EaseOut(age / 0.48f), 2);
        animating = age < (reward ? 0.84f : 0.58f);
    }

    int displayedXp;
}
