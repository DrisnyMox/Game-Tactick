using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using Button = UnityEngine.UI.Button;
using Image = UnityEngine.UI.Image;
using Text = UnityEngine.UI.Text;

public partial class EquipmentScreen
{
    enum RaidPage { Own, Backpack, Free }

    [SerializeField, Tooltip("Иконки припасов в порядке ItemId")] Sprite[] supplyIcons;

    static readonly Vector2 TopRight = Vector2.one;
    static readonly Vector2 TopLeft = new(0f, 1f);
    const float PageHeading = 51f;
    const float PageGap = 10f;

    GameObject raidControls;
    RectTransform backpackPage, freePage;
    Text subtitle, closeCaption, ammoStatus;
    Text issuedWeaponName, fireMode, damage, fireRate, reload, magazine, recovery;
    Image issuedWeaponIcon;
    readonly List<(RectTransform tile, Image icon, Text label, Text amount)> issuedSupplies = new();
    GearKind? displayedKit;
    Button ownTab, backpackTab, freeTab, departButton;
    RectTransform raidTabs;
    Action returnToMap;
    Action<GearKind?> onDepart;
    GearKind? offeredWeapon;
    List<GearPiece> issuedGear;
    int ammoBeforeFreeKit;
    RaidPage raidPage;
    bool IsPreparing => onDepart != null;

    /// <summary>Открывает существующее окно в контексте выбранной вылазки.</summary>
    public void OpenForRaid(string region, Action back, Action<GearKind?> depart)
    {
        if (canvas.enabled)
            throw new InvalidOperationException("Окно снаряжения уже открыто или закрывается.");

        if (!raidControls)
            BuildRaidPreparation();

        returnToMap = back ?? throw new ArgumentNullException(nameof(back));
        onDepart = depart ?? throw new ArgumentNullException(nameof(depart));
        subtitle.text = $"Перед вылазкой · {region}";
        closeCaption.text = "Назад к карте";
        raidPage = RaidPage.Own;
        raidControls.SetActive(true);
        Open();
        EventSystem.current.SetSelectedGameObject(ownTab.gameObject);
    }

    void FinishRaidPreparation()
    {
        EventSystem.current.SetSelectedGameObject(null);
        raidControls.SetActive(false);
        closeCaption.text = "Esc";
        foreach (var view in slots)
            view.Button.interactable = true;
        returnToMap = null;
        onDepart = null;
    }

    void SelectRaidPage(RaidPage page)
    {
        if (!isOpen || page == raidPage)
            return;

        hoveredCard = null;
        selected = equipped[(int)slot];
        bool wasFree = raidPage == RaidPage.Free;
        raidPage = page;
        if (page == RaidPage.Free)
        {
            offeredWeapon ??= Profile.RollFreeRaidWeapon();
            ammoBeforeFreeKit = player.GetComponent<SurvivorShooter>().Ammo;
            issuedGear = Profile.FreeRaidGear(offeredWeapon.Value);
            Gear.Dress(worn, issuedGear);
            preview.Focus(null);
        }
        else if (wasFree)
        {
            RestoreOwnKit();
            preview.Focus(null);
        }
        Refresh();
    }

    void RestoreOwnKit()
    {
        Gear.Dress(worn, Profile.Worn());
        player.GetComponent<SurvivorShooter>().SetLoaded(ammoBeforeFreeKit);
    }

    void LaunchRaid()
    {
        if (!isOpen)
            return;

        GearKind? issuedWeapon = raidPage == RaidPage.Free ? offeredWeapon : null;
        var launch = onDepart;
        BeginClose(() => launch(issuedWeapon));
    }

    void RefreshRaidPreparation()
    {
        bool showGear = raidPage == RaidPage.Own;
        bool free = raidPage == RaidPage.Free;
        backpackPage.gameObject.SetActive(raidPage == RaidPage.Backpack);
        freePage.gameObject.SetActive(free);
        SetTab(ownTab, showGear);
        SetTab(backpackTab, raidPage == RaidPage.Backpack);
        SetTab(freeTab, free);
        // На остальных вкладках нельзя оставлять переход вниз к скрытым кнопкам припасов.
        if (raidPage != RaidPage.Backpack)
            backpackTab.navigation = new UnityEngine.UI.Navigation { mode = UnityEngine.UI.Navigation.Mode.Automatic };
        ammoStatus.gameObject.SetActive(showGear);
        foreach (var view in slots)
            view.Button.interactable = !free;
        if (free)
        {
            ShowIssuedWeapon(offeredWeapon.Value, player.GetComponent<SurvivorShooter>().Weapon);
            for (int i = 0; i < slots.Length; i++)
            {
                var gearSlot = (GearSlot)i;
                var piece = issuedGear.Find(candidate => Gear.Slot(candidate.kind) == gearSlot);
                slots[i].Show(gearSlot, piece, piece == null ? null : Icon(piece.kind, piece.quality));
                slots[i].SetSelected(false);
            }
            SetRisk(issuedGear.Count, 0);
            Link(fullBodyButton, null, ownTab, ownTab, null);
        }
        else if (showGear)
        {
            var ammo = Items.AmmoFor(equipped[(int)GearSlot.Weapon].kind);
            int rounds = Profile.Current.carried[ammo];
            ammoStatus.text = $"{Items.ShortName(ammo)} в рюкзаке: {rounds}";
            ammoStatus.color = rounds == 0 ? Bad : Ink;
        }
        else
            RefreshSupplyRows();
    }

    void BuildRaidPreparation()
    {
        var root = PrepRect("Raid preparation", window, TopLeft, Vector2.zero, Vector2.zero);
        StretchIn(root, 0, 0, 1, 1, 0, 0, 0, 0);
        raidControls = root.gameObject;
        departButton = MakeButton("Depart", root, "Отправиться", LaunchRaid, 25, true);
        raidTabs = PrepRect("Loadout tabs", root, TopRight, Vector2.zero, Vector2.zero);
        ownTab = MakeButton("Own loadout", raidTabs, "Свой комплект", () => SelectRaidPage(RaidPage.Own), 22);
        backpackTab = MakeButton("Backpack tab", raidTabs, "Рюкзак", () => SelectRaidPage(RaidPage.Backpack), 22);
        freeTab = MakeButton("Free loadout", raidTabs, "Бесплатный набор", () => SelectRaidPage(RaidPage.Free), 22);
        ammoStatus = LabelUI("Ammunition", root, "", 20, Ink);
        ammoStatus.alignment = TextAnchor.MiddleRight;
        BuildBackpackPage(root);
        BuildFreePage(root);
        raidControls.SetActive(false);
    }

    void LayoutRaid(float width, float right, float rightWidth)
    {
        var automatic = new UnityEngine.UI.Navigation { mode = UnityEngine.UI.Navigation.Mode.Automatic };
        closeButton.navigation = bonusButton.navigation = automatic;
        PlaceUI((RectTransform)departButton.transform, width - Margin - 487, 7, 222, 60);
        PlaceUI(raidTabs, right, 76, rightWidth, 48);
        float tab = (rightWidth - 18f) / 3f;
        int i = 0;
        foreach (var button in new[] { ownTab, backpackTab, freeTab })
            PlaceUI((RectTransform)button.transform, (tab + 9) * i++, 0, tab, 48);
        PlaceUI(ammoStatus.rectTransform, right - 285, 82, 270, 35);
        float top = ListTop - PageHeading - PageGap;
        float height = Mathf.Min(layoutSize.y - top - Bottom, 1040f);
        PlaceUI(backpackPage, right, top, rightWidth, height);
        PlaceUI(freePage, right, top, rightWidth, height);
        LayoutSupplies(rightWidth, height);
        LayoutIssuedSupplies(rightWidth);
    }

    static void SetTab(Button tab, bool active)
    {
        var colors = tab.colors;
        colors.normalColor = active ? new Color32(19, 59, 67, 255) : Surface;
        colors.selectedColor = new Color32(42, 78, 94, 255);
        tab.colors = colors;
        tab.transform.Find("Frame").GetComponent<Image>().color = active ? Aqua : Border;
        var caption = tab.GetComponentInChildren<Text>();
        caption.color = active ? Aqua : Ink;
        caption.fontStyle = active ? FontStyle.Bold : FontStyle.Normal;
    }

    RectTransform RaidCard(string name, RectTransform page)
    {
        var rect = Plate(name, page, Surface, true);
        var edge = Plate("Frame", rect, Border, true);
        edge.GetComponent<Image>().sprite = Outline;
        StretchIn(edge, 0, 0, 1, 1, 0, 0, 0, 0);
        return rect;
    }

    // Отступы от верхнего края в той же системе координат, что и PlaceUI.
    static void Band(RectTransform rect, float top, float height, float left = 0, float right = 0) =>
        StretchIn(rect, 0, 1, 1, 1, left, -top - height, -right, -top);

    Sprite SupplySprite(ItemId id)
    {
        if (supplyIcons.Length <= (int)id || !supplyIcons[(int)id])
            throw new InvalidOperationException($"В EquipmentScreen не назначена иконка {id}.");
        return supplyIcons[(int)id];
    }

    Image SupplyIcon(RectTransform parent)
    {
        var box = Plate("Icon frame", parent, Panel, true);
        var icon = Plate("Icon", box, Color.white).GetComponent<Image>();
        icon.preserveAspect = true;
        StretchIn(icon.rectTransform, 0, 0, 1, 1, 2, 2, -2, -2);
        return icon;
    }

    static void SizeSupplyIcon(Image icon, float side)
    {
        var box = (RectTransform)icon.transform.parent;
        StretchIn(box, 0, 0.5f, 0, 0.5f, 15, -side / 2, 15 + side, side / 2);
    }

    (Text title, Text body) RaidNote(RectTransform panel, float top, EquipmentGlyph.Kind symbol, Color color,
        string heading, string body)
    {
        var note = PrepRect(heading, panel, TopLeft, Vector2.zero, Vector2.zero);
        Band(note, top, 92);
        Glyph(note, symbol, color, new Vector2(40, 0), 36, 0f);
        var titleText = LabelUI("Heading", note, heading, 25, color, true);
        Band(titleText.rectTransform, 10, 32, 76, 18);
        var text = LabelUI("Description", note, body, 23, Ink);
        Band(text.rectTransform, 42, 44, 76, 18);
        return (titleText, text);
    }

    void BuildFreePage(RectTransform root)
    {
        freePage = PrepRect("Issued loadout", root, TopLeft, Vector2.zero, Vector2.zero);
        var heading = Plate("Weapon heading", freePage, Panel, true);
        Band(heading, 0, PageHeading);
        LabelUI("Weapon", heading, "ОРУЖИЕ", 26, Ink, true);
        fireMode = LabelUI("Fire mode", heading, "", 22, Muted);
        fireMode.alignment = TextAnchor.MiddleRight;

        var card = RaidCard("Issued weapon", freePage);
        StretchIn(card, 0, 0, 1, 1, 0, 438, 0, -PageHeading - PageGap);
        issuedWeaponName = LabelUI("Name", card, "", 34, Ink, true);
        Band(issuedWeaponName.rectTransform, 14, 49, 16, 16);
        issuedWeaponName.alignment = TextAnchor.MiddleCenter;

        var art = PrepRect("Weapon preview", card, TopLeft, Vector2.zero, Vector2.zero);
        StretchIn(art, 0, 0, 1, 1, 12, 111, -12, -63);
        var halo = Plate("Glow", art, new Color32(57, 211, 193, 56)).GetComponent<Image>();
        halo.sprite = glow.GetComponent<Image>().sprite;
        StretchIn(halo.rectTransform, 0, 0, 1, 1, 0, -20, 0, 20);
        issuedWeaponIcon = Plate("Icon", art, Color.white).GetComponent<Image>();
        // Ствол занимает центральную полосу квадратной иконки, до 44% её высоты.
        const float half = 220;
        StretchIn(issuedWeaponIcon.rectTransform, 0.5f, 0.5f, 0.5f, 0.5f, -half, -half, half, half);
        var stats = Plate("Weapon stats", card, Panel, true);
        StretchIn(stats, 0, 0, 1, 0, 3, 3, -3, 105);
        damage = WeaponStat(stats, 0, "Урон вблизи");
        fireRate = WeaponStat(stats, 1, "Выстр./мин");
        magazine = WeaponStat(stats, 2, "Магазин");
        reload = WeaponStat(stats, 3, "Перезарядка");

        var supplies = Plate("Supplies heading", freePage, Panel, true);
        StretchIn(supplies, 0, 0, 1, 0, 0, 371, 0, 422);
        LabelUI("Title", supplies, "ПРИПАСЫ", 26, Ink, true);
        foreach (string name in new[] { "Ammunition", "Medkit", "Grenade" })
        {
            var tile = RaidCard(name, freePage);
            var icon = SupplyIcon(tile);
            var label = LabelUI("Item", tile, "", 25, Ink, true);
            var amount = LabelUI("Amount", tile, "", 32, Aqua, true);
            issuedSupplies.Add((tile, icon, label, amount));
        }

        var rules = Plate("Extraction rules", freePage, Panel, true);
        StretchIn(rules, 0, 0, 1, 0, 0, 0, 0, 199);
        recovery = RaidNote(rules, 6, EquipmentGlyph.Kind.Check, Good, "При эвакуации", "").body;
        Band(Plate("Divider", rules, Border), 99, 1, 20, 20);
        RaidNote(rules, 103, EquipmentGlyph.Kind.Warning, Amber, "Без эвакуации",
            "Сохранишь только добычу из защищённого кармана.");
    }

    void LayoutIssuedSupplies(float width)
    {
        const float gap = 12;
        float stride = (width + gap) / issuedSupplies.Count;
        float tileWidth = stride - gap;
        // На узком экране оставляем место для названия припаса в одну строку.
        float side = Mathf.Min(108, Mathf.Round(tileWidth * 0.35f));
        float textLeft = 15 + side + 14;
        for (int i = 0; i < issuedSupplies.Count; i++)
        {
            var (tile, icon, label, amount) = issuedSupplies[i];
            float x = i * stride;
            StretchIn(tile, 0, 0, 0, 0, x, 215, x + tileWidth, 361);
            SizeSupplyIcon(icon, side);
            Band(label.rectTransform, 28, 40, textLeft, 10);
            Band(amount.rectTransform, 70, 46, textLeft, 10);
        }
    }

    Text WeaponStat(RectTransform parent, int index, string label)
    {
        float left = index * 0.25f;
        if (index != 0)
            StretchIn(Plate("Divider", parent, Border), left, 0, left, 1, -1, 18, 1, -18);
        var caption = LabelUI("Label", parent, label, 22, Muted);
        caption.alignment = TextAnchor.MiddleCenter;
        StretchIn(caption.rectTransform, left, 0, left + 0.25f, 0, 4, 12, -4, 45);
        var value = LabelUI(label, parent, "", 31, Aqua, true);
        value.alignment = TextAnchor.MiddleCenter;
        StretchIn(value.rectTransform, left, 0, left + 0.25f, 0, 4, 45, -4, 90);
        return value;
    }

    void ShowIssuedWeapon(GearKind kind, ShooterWeapon weapon)
    {
        if (displayedKit != kind)
        {
            var kit = Profile.FreeKit(kind);
            int index = 0;
            foreach (var id in new[] { Items.AmmoFor(kind), ItemId.Medkit, ItemId.Grenade })
            {
                var tile = issuedSupplies[index++];
                tile.icon.sprite = SupplySprite(id);
                tile.label.text = Items.ShortName(id);
                tile.amount.text = $"× {kit[id]}";
            }
            displayedKit = kind;
        }
        issuedWeaponName.text = Gear.Name(kind);
        issuedWeaponIcon.sprite = Icon(kind, GearQuality.Gray);
        fireMode.text = weapon.SemiAutomatic ? "Одиночный огонь" : "Автоматический огонь";
        string hit = weapon.DamageAt(0).ToString("0.#", BonusNumberCulture);
        damage.text = weapon.PelletsPerShot == 1 ? hit : $"{weapon.PelletsPerShot} × {hit}";
        fireRate.text = Mathf.RoundToInt(60f / weapon.FireInterval).ToString();
        magazine.text = weapon.MagazineSize.ToString();
        reload.text = weapon.ReloadTime.ToString("0.#", BonusNumberCulture) + " с";
        recovery.text = Gear.IsFree(kind, GearQuality.Gray)
            ? "Заберёшь добычу и припасы. Винтовка уже есть на базе."
            : "Заберёшь добычу и припасы. Оружие попадёт в запас.";
    }

    Text PrepText(string name, RectTransform parent, Vector2 anchor, Vector2 position, Vector2 size,
        string value, int fontSize, Color color, TextAnchor alignment = TextAnchor.MiddleLeft)
    {
        var text = PrepRect(name, parent, anchor, position, size).gameObject.AddComponent<Text>();
        text.font = subtitle.font;
        text.fontSize = fontSize;
        text.alignment = alignment;
        text.color = color;
        text.text = value;
        text.raycastTarget = false;
        return text;
    }

    static RectTransform PrepRect(string name, RectTransform parent, Vector2 anchor, Vector2 position, Vector2 size)
    {
        var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = rect.pivot = anchor;
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
        return rect;
    }
}
