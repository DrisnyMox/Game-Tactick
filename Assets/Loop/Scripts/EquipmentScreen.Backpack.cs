using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>Перенос припасов между складом и личным рюкзаком перед вылазкой.</summary>
public partial class EquipmentScreen
{
    sealed class SupplyRow
    {
        public ItemId Item;
        public RectTransform Rect;
        public Text Carried, Stored, TakeLabel, ReturnLabel, Hint;
        public Image Frame;
        public Button Take, PutBack;
    }

    readonly List<SupplyRow> supplyRows = new();
    Text packWarning, packWarningTitle, packWeaponName, packLoaded, packReserve, packCapacityBonus;
    Image packWeaponIcon, packFill;
    const float PackBottom = 129f;
    const float LoadHeight = 176f;

    void BuildBackpackPage(RectTransform root)
    {
        backpackPage = PrepRect("Raid backpack", root, TopLeft, Vector2.zero, Vector2.zero);
        var header = Plate("Supply heading", backpackPage, Panel, true);
        Band(header, 0, PageHeading);
        LabelUI("Supplies", header, "ПРИПАСЫ", 26, Ink, true);
        var stored = LabelUI("Stored", header, "На складе", 23, Muted, true);
        var carried = LabelUI("Carried", header, "В рюкзаке", 23, Aqua, true);
        stored.alignment = carried.alignment = TextAnchor.MiddleCenter;
        StretchIn(stored.rectTransform, 0.44f, 0, 0.61f, 1, 0, 0, 0, 0);
        StretchIn(carried.rectTransform, 0.61f, 0, 1, 1, 0, 0, 0, 0);

        foreach (var recipe in Recipe.All)
        {
            var id = recipe.result;
            var rect = RaidCard(id.ToString(), backpackPage);
            var icon = SupplyIcon(rect);
            icon.sprite = SupplySprite(id);
            SizeSupplyIcon(icon, 68);
            var name = LabelUI("Item", rect, Items.Name(id), 24, Ink, true);
            StretchIn(name.rectTransform, 0, 0.5f, 0.44f, 0.5f, 96, 0, 0, 36);
            var hint = Items.IsAmmo(id) ? Items.Compatible(id) : id switch
            {
                ItemId.Medkit => "Лечение · H",
                ItemId.Grenade => "Бросок · G",
                _ => throw new System.ArgumentOutOfRangeException(nameof(id), id, "Нет подсказки для припаса")
            };
            var about = LabelUI("Hint", rect, hint, 20, Muted);
            StretchIn(about.rectTransform, 0, 0.5f, 0.44f, 0.5f, 96, -33, 0, 0);

            var row = new SupplyRow { Item = id, Rect = rect, Hint = about, Frame = rect.Find("Frame").GetComponent<Image>() };
            row.Stored = LabelUI("Stored", rect, "", 28, Ink);
            row.Carried = LabelUI("Carried", rect, "", 32, Aqua, true);
            row.Stored.alignment = row.Carried.alignment = TextAnchor.MiddleCenter;
            StretchIn(row.Stored.rectTransform, 0.44f, 0, 0.61f, 1, 2, 0, -2, 0);
            StretchIn(row.Carried.rectTransform, 0.735f, 0, 0.875f, 1, 2, 0, -2, 0);
            row.PutBack = MakeButton("Put back " + id, rect, "", () => MoveRaidSupply(id, false), 27);
            row.Take = MakeButton("Take " + id, rect, "", () => MoveRaidSupply(id, true), 27);
            row.ReturnLabel = row.PutBack.GetComponentInChildren<Text>();
            row.TakeLabel = row.Take.GetComponentInChildren<Text>();
            StretchIn((RectTransform)row.PutBack.transform, 0.61f, 0.5f, 0.735f, 0.5f, 12, -30, 0, 30);
            StretchIn((RectTransform)row.Take.transform, 0.875f, 0.5f, 1, 0.5f, 0, -30, -12, 30);
            supplyRows.Add(row);
        }

        BuildStartingAmmo();
        var info = Plate("Backpack rules", backpackPage, Panel, true);
        StretchIn(info, 0, 0, 1, 0, 0, 0, 0, PackBottom - 14);
        (packWarningTitle, packWarning) = RaidNote(info, 11, EquipmentGlyph.Kind.Info, Aqua, "", "");
    }

    void BuildStartingAmmo()
    {
        var panel = RaidCard("Starting ammunition", backpackPage);
        StretchIn(panel, 0, 0, 1, 0, 0, PackBottom, 0, PackBottom + LoadHeight);
        var title = LabelUI("Title", panel, "НА СТАРТЕ ВЫЛАЗКИ", 24, Ink, true);
        Band(title.rectTransform, 5, 43, 18, 330);
        packCapacityBonus = LabelUI("Capacity bonus", panel, "", 22, Good, true);
        packCapacityBonus.alignment = TextAnchor.MiddleRight;
        StretchIn(packCapacityBonus.rectTransform, 1, 1, 1, 1, -330, -48, -18, -5);
        Band(Plate("Divider", panel, Border), 51, 2, 16, 16);
        packWeaponIcon = Plate("Weapon", panel, Color.white).GetComponent<Image>();
        StretchIn(packWeaponIcon.rectTransform, 0, 0, 0, 0, 15, -22, 187, 150);
        packWeaponName = LabelUI("Name", panel, "", 25, Ink, true);
        Band(packWeaponName.rectTransform, 60, 36, 206, 20);
        packLoaded = LabelUI("Loaded", panel, "", 23, Aqua, true);
        packReserve = LabelUI("Reserve", panel, "", 23, Muted);
        packReserve.alignment = TextAnchor.MiddleRight;
        Band(packLoaded.rectTransform, 98, 36, 206, 210);
        StretchIn(packReserve.rectTransform, 1, 1, 1, 1, -210, -134, -20, -98);
        var track = Plate("Magazine", panel, Border, true);
        Band(track, 144, 10, 206, 20);
        packFill = Plate("Rounds", track, Aqua, true).GetComponent<Image>();
    }

    void RefreshStartingAmmo()
    {
        var weapon = equipped[(int)GearSlot.Weapon];
        var bonus = GearBonuses.MagazineOnly(weapon);
        int percent = bonus.GetPercent(GearBuffKind.MagazineCapacity).Applied;
        int capacity = Capacity(weapon);
        var ammoType = Items.AmmoFor(weapon.kind);
        int ammo = Profile.Current.carried[ammoType];
        int loaded = Mathf.Min(ammo, capacity);
        packWeaponName.text = Gear.Name(weapon.kind);
        packWeaponIcon.sprite = Icon(weapon.kind, weapon.quality);
        packCapacityBonus.text = percent == 0 ? "" : $"Вместимость магазина +{percent}%";
        packLoaded.text = $"В магазине  {loaded} / {capacity}";
        packLoaded.color = loaded == 0 ? Bad : Aqua;
        packReserve.text = $"В запасе  {ammo - loaded}";
        StretchIn(packFill.rectTransform, 0, 0, (float)loaded / capacity, 1, 0, 0, 0, 0);
        packWarningTitle.color = ammo == 0 ? Amber : Aqua;
        packWarningTitle.text = ammo == 0 ? "Оружие разряжено" : "Изменения сохраняются сразу";
        packWarning.text = ammo == 0 ? $"Возьми в рюкзак «{Items.Name(ammoType)}» или выбери бесплатный набор."
            : "«+» взять, «−» вернуть. Без эвакуации припасы пропадут.";
    }

    void LayoutSupplies(float width, float height)
    {
        float top = PageHeading + PageGap;
        float stride = (height - top - PackBottom - LoadHeight - 14 + PageGap) / supplyRows.Count;
        for (int i = 0; i < supplyRows.Count; i++)
            PlaceUI(supplyRows[i].Rect, 0, top + i * stride, width, stride - PageGap);
    }

    void MoveRaidSupply(ItemId id, bool toBackpack)
    {
        if (!isOpen || raidPage != RaidPage.Backpack || DialogOpen)
            return;
        Profile.MoveSupply(id, toBackpack);
        RefreshSupplyRows();
    }

    void RefreshSupplyRows()
    {
        var events = EventSystem.current;
        var focused = events.currentSelectedGameObject;
        var ammoType = Items.AmmoFor(equipped[(int)GearSlot.Weapon].kind);
        foreach (var row in supplyRows)
        {
            int carried = Profile.Current.carried[row.Item];
            int stored = Profile.Current.stash[row.Item];
            row.Carried.text = carried.ToString();
            row.Stored.text = stored.ToString();
            bool compatible = row.Item == ammoType;
            row.Carried.color = carried > 0 ? Aqua : compatible ? Bad : Muted;
            if (Items.IsAmmo(row.Item))
            {
                row.Frame.color = compatible ? Aqua : Border;
                row.Hint.text = compatible ? "Для оружия в руках" : Items.Compatible(row.Item);
                row.Hint.color = compatible ? Aqua : Muted;
            }
            row.Stored.color = stored > 0 ? Ink : Muted;
            UpdateTransfer(row.Take, row.TakeLabel, "+", Profile.SupplyTransferCount(row.Item, true));
            UpdateTransfer(row.PutBack, row.ReturnLabel, "−", Profile.SupplyTransferCount(row.Item, false));
            if (focused == row.Take.gameObject && !row.Take.interactable)
                events.SetSelectedGameObject(row.PutBack.gameObject);
            if (focused == row.PutBack.gameObject && !row.PutBack.interactable)
                events.SetSelectedGameObject(row.Take.gameObject);
        }

        RefreshStartingAmmo();
        LinkSupplyRows();
    }

    static void UpdateTransfer(Button button, Text label, string sign, int count)
    {
        bool enabled = count > 0;
        button.interactable = enabled;
        label.text = enabled ? sign + count : sign;
        label.color = enabled ? Ink : new Color32(116, 140, 152, 255);
        var colors = button.colors;
        colors.normalColor = new Color32(29, 66, 77, 255);
        colors.selectedColor = new Color32(36, 104, 106, 255);
        button.colors = colors;
    }

    void LinkSupplyRows()
    {
        // Сохраняем направление переноса, если оно доступно в соседней строке.
        Button Next(int index, int step, bool take)
        {
            for (int i = index + step; i >= 0 && i < supplyRows.Count; i += step)
            {
                var row = supplyRows[i];
                if (take && row.Take.interactable)
                    return row.Take;
                if (row.PutBack.interactable)
                    return row.PutBack;
                if (row.Take.interactable)
                    return row.Take;
            }
            return step < 0 ? backpackTab : null;
        }

        var entry = Next(-1, 1, true);
        Link(backpackTab, ownTab, freeTab, departButton, entry);
        Link(fullBodyButton, slots[(int)slot].Button, entry, ownTab, riskButton);
        Link(riskButton, null, fullBodyButton, slots[^1].Button, null);
        for (int i = 0; i < supplyRows.Count; i++)
        {
            var row = supplyRows[i];
            Link(row.PutBack, fullBodyButton, row.Take.interactable ? row.Take : null,
                Next(i, -1, false), Next(i, 1, false));
            Link(row.Take, row.PutBack.interactable ? row.PutBack : fullBodyButton, null,
                Next(i, -1, true), Next(i, 1, true));
        }
    }
}
