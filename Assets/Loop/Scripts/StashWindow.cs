using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using static BaseScreenUI;
using static WorkbenchScreen;
using Kind = EquipmentGlyph.Kind;

internal sealed class StashWindow
{
    const TextAnchor Center = TextAnchor.MiddleCenter;
    sealed class Supply
    {
        public ItemId id;
        public Text stored, packed, takeText, putText, note;
        public Image stripe;
        public Button take, put;
    }

    readonly List<Supply> supplies = new();
    readonly List<(ItemId id, Text value)> materials = new();
    readonly GameObject screen, confirmation;
    readonly RectTransform page;
    readonly CanvasGroup group, content;
    readonly TraderAudio sound;
    readonly Text status, resetPrompt;
    readonly WornGear worn;
    readonly WorkbenchScreen art;
    bool close;
    float opened, moved;
    Text updated;

    public StashWindow(Transform parent, WorkbenchScreen art, TraderAudio sound, WornGear worn)
    {
        this.sound = sound;
        this.art = art;
        this.worn = worn;
        page = BuildPage("Stash Canvas", parent, out screen);
        screen.GetComponent<Canvas>().pixelPerfect = true;
        page.parent.GetComponent<Image>().color = new Color32(5, 15, 22, 241);
        group = screen.AddComponent<CanvasGroup>();
        content = page.gameObject.AddComponent<CanvasGroup>();
        Emblem(page, Kind.Stats, new Rect(47, 38, 52, 52), Aqua);
        Label("Title", page, new Rect(117, 24, 236, 76), "СКЛАД", 44, Ink, bold: true);
        Label("Guide", page, new Rect(355, 29, 988, 70), "В вылазку со своим комплектом ты берёшь все припасы из рюкзака.", 24, Muted);
        var leave = Press("Close", page, new Rect(1340, 32, 214, 62), "Закрыть   [E]", () => close = true);
        var list = art.Plate("Supplies", page, new Rect(44, 126, 1050, 642), Panel).rectTransform;
        Label("Supply", list, new Rect(27, 8, 340, 59), "Припасы", 28, Ink, bold: true);
        Label("Stored", list, new Rect(360, 8, 118, 59), "Склад", 22, Muted, Center, true);
        Label("Packed", list, new Rect(480, 8, 124, 59), "Рюкзак", 22, Aqua, Center, true);
        Label("Move", list, new Rect(620, 8, 410, 59), "Переложить", 22, Muted, Center, true);
        var stock = art.Plate("Materials", page, new Rect(1116, 126, 438, 642), Panel).rectTransform;
        Label("Title", stock, new Rect(25, 8, 383, 59), "Материалы", 28, Ink, bold: true);
        foreach (var id in Items.All)
        {
            if (Items.IsGear(id))
                BuildRow(list, id);
            else if (Items.IsMaterial(id))
            {
                var tile = art.Plate(id.ToString(), stock, new Rect(16, 72 + materials.Count * 94, 406, 86), Surface).rectTransform;
                var icon = Place("Material", tile, new Rect(6, 5, 76, 76)).gameObject.AddComponent<TradeMaterialIcon>();
                icon.raycastTarget = false;
                icon.Show(id);
                Label("Name", tile, new Rect(96, 0, 195, 86), Items.Name(id), 23, Ink);
                materials.Add((id, Label("Quantity", tile, new Rect(270, 0, 114, 86), "", 25, Ink, TextAnchor.MiddleRight, true)));
            }
        }
        Emblem(stock, Kind.Lock, new Rect(27, 465, 34, 34), Warning);
        Label("Keep", stock, new Rect(74, 458, 338, 48), "Остаются на базе", 24, Warning, bold: true);
        Label("Usage", stock, new Rect(28, 508, 378, 113),
            "Используй их на верстаке или продай торговцу. В рюкзак их положить нельзя.", 23, Muted, wrap: true);

        status = Label("Receipt", page, new Rect(47, 788, 1090, 76), "", 24, Aqua, bold: true);
        var reset = Press("Reset", page, new Rect(1212, 802, 342, 56), "Сбросить прогресс…", () => Confirm(true), size: 20);
        reset.GetComponentInChildren<Text>().color = Risk;
        // Под вопросом о сбросе весь экран выключен: без своего цвета кнопки светились бы серым сквозь затемнение
        leave.colors = WithDisabled(leave.colors, Surface);
        reset.colors = WithDisabled(reset.colors, Surface);
        var veil = Fullscreen("Confirmation", (RectTransform)screen.transform, new Color32(3, 11, 17, 229));
        confirmation = veil.gameObject;
        var dialog = art.Plate("Dialog", veil.rectTransform, new Rect(0, 0, 820, 390), Panel).rectTransform;
        dialog.anchorMin = dialog.anchorMax = dialog.pivot = Vector2.one * 0.5f;
        dialog.anchoredPosition = Vector2.zero;
        Emblem(dialog, Kind.Warning, new Rect(36, 39, 54, 54), Risk);
        Label("Title", dialog, new Rect(113, 26, 675, 78), "Стереть весь прогресс?", 39, Ink, bold: true);
        resetPrompt = Label("Warning", dialog, new Rect(44, 104, 728, 145), "", 27, Muted, wrap: true);
        var erase = Press("Erase", dialog, new Rect(44, 275, 345, 74), "Стереть навсегда", Reset);
        erase.GetComponentInChildren<Text>().color = Risk;
        Press("Cancel", dialog, new Rect(411, 275, 365, 74), "Отмена    [Esc]", () => Confirm(false), true);
        confirmation.SetActive(false);
    }

    void BuildRow(RectTransform list, ItemId id)
    {
        var row = art.Plate(id.ToString(), list, new Rect(16, 72 + supplies.Count * 94, 1018, 86),
            new Color32(21, 40, 49, 255)).rectTransform;
        ItemIcon(row, new Rect(11, 5, 76, 76)).sprite = art.SupplyIcon(id);
        Label("Name", row, new Rect(96, 6, 254, 40), Items.ShortName(id), 25, Ink, bold: true);
        var item = new Supply
        {
            id = id,
            stripe = Block("Match", row, new Rect(0, 9, 4, 68), Aqua),
            note = Label("Usage", row, new Rect(96, 44, 258, 34), "", 20, Muted),
            stored = Label("Stock", row, new Rect(346, 0, 114, 86), "", 29, Ink, Center, true),
            packed = Label("Bag", row, new Rect(466, 0, 120, 86), "", 29, Aqua, Center, true),
        };
        item.take = Press("Take", row, new Rect(604, 12, 198, 62), " ", () => Move(item, true), true, 21);
        item.put = Press("Put", row, new Rect(812, 12, 194, 62), " ", () => Move(item, false), size: 21);
        item.takeText = item.take.GetComponentInChildren<Text>();
        item.putText = item.put.GetComponentInChildren<Text>();
        CenterPivot(item.stored.rectTransform);
        CenterPivot(item.packed.rectTransform);
        supplies.Add(item);
    }

    void Refresh()
    {
        var ammo = Items.AmmoFor(Profile.WornIn(GearSlot.Weapon).kind);
        foreach (var row in supplies)
        {
            bool match = row.id == ammo;
            row.stripe.enabled = match;
            row.note.color = match ? Aqua : Muted;
            row.note.text = match ? "Для твоего оружия" : Items.Compatible(row.id) ??
                (row.id == ItemId.Grenade ? "Бросок    [G]" : "Лечение    [H]");
            UpdateRow(row);
        }
        foreach (var (id, value) in materials)
            value.text = Profile.Current.stash[id].ToString();
    }

    static void UpdateRow(Supply row)
    {
        var id = row.id;
        row.stored.text = Profile.Current.stash[id].ToString();
        row.packed.text = Profile.Current.carried[id].ToString();
        int take = Profile.SupplyTransferCount(id, true), put = Profile.SupplyTransferCount(id, false);
        row.take.interactable = take > 0;
        row.put.interactable = put > 0;
        row.takeText.text = take > 0 ? $"В рюкзак  +{take}" : "Нет на складе";
        row.putText.text = put > 0 ? $"На склад  +{put}" : "В рюкзаке нет";
        row.takeText.color = take > 0 ? Background : Muted;
        row.putText.color = put > 0 ? Ink : Muted;
        row.take.colors = WithDisabled(row.take.colors, Background);
        row.put.colors = WithDisabled(row.put.colors, Background);
    }

    static ColorBlock WithDisabled(ColorBlock colors, Color color)
    {
        colors.disabledColor = color;
        return colors;
    }

    void Move(Supply row, bool take)
    {
        int amount = Profile.SupplyTransferCount(row.id, take);
        if (amount == 0)
            return;
        try { Profile.MoveSupply(row.id, take); }
        catch (PlayerPrefsException error)
        {
            Failure(status, error);
            return;
        }
        UpdateRow(row);
        sound.Select(!take);
        status.color = Aqua;
        status.text = $"{Items.Name(row.id)}  ×{amount}    /    {(take ? "В рюкзаке" : "На складе")}    ·    Сохранено";
        if (updated) updated.rectTransform.localScale = Vector3.one;
        updated = take ? row.packed : row.stored;
        moved = Time.unscaledTime;
    }

    void Confirm(bool value)
    {
        content.interactable = !value;
        content.blocksRaycasts = !value;
        confirmation.SetActive(value);
        resetPrompt.text = "Все вещи, кредиты, уровни комплектов и статистика будут сброшены. Отменить это действие нельзя.";
        resetPrompt.color = Muted;
    }

    void Reset()
    {
        try { Profile.Reset(); }
        catch (PlayerPrefsException error)
        {
            Failure(resetPrompt, error);
            return;
        }
        Gear.Dress(worn, Profile.Worn());
        Confirm(false);
        Refresh();
        status.color = Aqua;
        status.text = "Создан новый профиль. Начальные припасы готовы.";
    }

    void Failure(Text message, PlayerPrefsException error)
    {
        sound.Failed();
        Debug.LogWarning(error.Message);
        message.color = Risk;
        message.text = "Не удалось сохранить. Ничего не изменилось. Попробуй ещё раз.";
    }

    public void Open()
    {
        Refresh();
        close = false;
        status.color = Muted;
        status.text = "Изменения сохраняются сразу. Чтобы вернуть припасы, переложи их обратно.";
        opened = Time.unscaledTime;
        group.alpha = 0;
        screen.SetActive(true);
    }

    public bool Update()
    {
        float age = Time.unscaledTime - opened;
        if (group.alpha < 1)
        {
            group.alpha = EaseOut(age / 0.18f);
            page.anchoredPosition = Vector2.down * (1 - group.alpha) * 22;
        }
        if (updated)
        {
            float t = Mathf.Clamp01((Time.unscaledTime - moved) / 0.32f);
            updated.rectTransform.localScale = Vector3.one * (1 + 0.24f * Mathf.Sin(t * Mathf.PI));
            if (t >= 1) updated = null;
        }
        var keys = Keyboard.current;
        if (keys?.escapeKey.wasPressedThisFrame == true || keys?.eKey.wasPressedThisFrame == true)
        {
            if (confirmation.activeSelf) Confirm(false);
            else close = true;
        }
        if (close)
        {
            if (updated) updated.rectTransform.localScale = Vector3.one;
            updated = null;
            screen.SetActive(false);
        }
        return close;
    }
}
