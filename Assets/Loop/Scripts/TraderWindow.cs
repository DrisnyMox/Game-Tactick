using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using static BaseScreenUI;
using static WorkbenchScreen;

/// <summary>Список лишь выбирает товар. Списание и возврат привязаны к разным, явно показанным сделкам.</summary>
internal sealed partial class TraderWindow : ITransactionScreen
{
    sealed class Row
    {
        public ItemId item;
        public int pack, price;
        public Button button;
        public Image frame;
        public Text stock, cost, hint;
        public EquipmentGlyph check;
    }

    readonly List<Row> offers = new(), sales = new();
    readonly GameObject screen;
    readonly WorkbenchScreen art;
    readonly TraderAudio sounds;
    readonly CanvasGroup group;
    Row selected;
    ItemId ammo;
    bool selling, closing;
    int quantity;
    Trader.Deal? last;
    List<Row> Rows => selling ? sales : offers;
    Color Tone => selling ? Gold : Aqua;

    public uint ViewRevision { get; private set; }
    public bool CancelRequested => closing || Keyboard.current is { } k &&
        (k.eKey.wasPressedThisFrame || k.escapeKey.wasPressedThisFrame) ||
        Gamepad.current != null && Gamepad.current.buttonEast.wasPressedThisFrame;

    public TraderWindow(Transform parent, WorkbenchScreen workbench, TraderAudio sounds)
    {
        this.sounds = sounds;
        art = workbench;
        var page = BuildPage("Trader Canvas", parent, out screen);
        screen.GetComponent<Canvas>().pixelPerfect = true;
        page.parent.GetComponent<Image>().color = new Color32(5, 15, 22, 245);
        group = screen.AddComponent<CanvasGroup>();
        Build(page);
    }

    public void Open()
    {
        closing = false;
        last = null;
        group.alpha = 0;
        group.interactable = true;
        screen.SetActive(true);
        var weapon = Profile.WornIn(GearSlot.Weapon).kind;
        ammo = Items.AmmoFor(weapon);
        equipped.text = "В руках   ·   " + Gear.Name(weapon);
        receipt.text = "Сделка сохраняется сразу. Последнюю сделку можно отменить до выхода.";
        receiptMark.Symbol = EquipmentGlyph.Kind.Info;
        delta.enabled = false;
        showingPayment = false;
        paid.enabled = false;
        balance.color = Gold;
        receipt.rectTransform.anchoredPosition = new Vector2(75, 0);
        receipt.color = Muted;
        undo.gameObject.SetActive(false);
        Show(false);
        FocusRow();
    }

    void Dismiss()
    {
        closing = true;
        group.interactable = false;
        ViewRevision++;
        EventSystem.current.SetSelectedGameObject(null);
    }

    // BaseHub сохраняет блокировку игрового ввода до конца затухания.
    public bool Update()
    {
        if (!closing && CancelRequested)
            Dismiss();
        group.alpha = Mathf.MoveTowards(group.alpha, closing ? 0 : 1, Time.unscaledDeltaTime / 0.16f);
        if (!closing && EventSystem.current.currentSelectedGameObject == null)
            FocusRow();
        Animate();
        return closing && group.alpha == 0;
    }

    public void Close()
    {
        last = null;
        screen.SetActive(false);
    }

    void FocusRow() => EventSystem.current.SetSelectedGameObject(selected.button.gameObject);

    void Show(bool sale)
    {
        selling = sale;
        buyList.SetActive(!sale);
        sellList.SetActive(sale);
        buyFrame.color = sale ? Border : Aqua;
        sellFrame.color = sale ? Gold : Border;
        buyTitle.color = sale ? Muted : Aqua;
        sellTitle.color = sale ? Gold : Muted;
        priceHeading.text = sale ? "За 1 шт." : "Цена";
        var p = Profile.Current;
        var first = sale ? sales.Find(r => p.stash[r.item] > 0) : offers.Find(r => r.item == ammo);
        Select(first ?? Rows[0]);
    }

    void Select(Row row)
    {
        selected = row;
        sounds.Select();
        var item = row.item;
        title.text = Items.Name(item);
        description.text = Info(item);
        description.color = item == ammo ? Aqua : Muted;
        unitPrice.text = row.pack > 1 ? $"Пачка из {row.pack} шт.  ·  {row.price} кр." : $"{row.price} кр. за штуку";
        quantityTitle.text = row.pack > 1 ? "Пачки" : "Штуки";
        preview.Show(art, item);
        StartPreview(false);
        Refresh();
    }

    string Info(ItemId item)
    {
        if (item == ammo)
            return "Для оружия в руках";
        if (Items.IsMaterial(item))
            return "Материал для верстака";
        return Items.Compatible(item) ?? (item == ItemId.Medkit ? "Лечение  [H]" : "Бросок  [G]");
    }

    int Limit(Row row)
    {
        var p = Profile.Current;
        int stock = p.stash[row.item];
        return selling ? Mathf.Min(stock, (int.MaxValue - p.credits) / row.price)
            : Mathf.Min(p.credits / row.price, (int.MaxValue - stock) / row.pack);
    }

    void Refresh()
    {
        var p = Profile.Current;
        balance.text = $"{p.credits} кр.";
        foreach (var row in Rows)
        {
            bool active = row == selected;
            row.frame.color = active ? Tone : Border;
            row.check.enabled = active;
            row.hint.text = Info(row.item);
            row.hint.color = row.item == ammo ? Aqua : Muted;
            row.stock.text = p.stash[row.item].ToString();
            row.cost.color = Limit(row) > 0 ? Gold : Muted;
        }
        Quote(1);
    }

    void ChangeQuantity(int count)
    {
        int before = quantity;
        Quote(count);
        if (quantity != before)
            sounds.Select(step: true);
    }

    void Quote(int count)
    {
        ViewRevision++;
        var p = Profile.Current;
        int limit = Limit(selected);
        quantity = Mathf.Clamp(count, 1, Mathf.Max(1, limit));
        int units = selected.pack * quantity;
        int cost = selected.price * quantity;
        int stock = p.stash[selected.item];
        maximumLabel.text = selling && limit == stock ? "Все" : "Макс.";
        quantityLabel.text = quantity.ToString();
        SetEnabled(minus, quantity > 1);
        SetEnabled(plus, quantity < limit);
        SetEnabled(maximum, quantity < limit && limit > 2);
        maximum.gameObject.SetActive(limit > 2);
        stockNow.text = stock.ToString();
        moneyNow.text = p.credits.ToString();
        stockAfter.text = limit == 0 ? "—" : (selling ? stock - units : stock + units).ToString();
        moneyAfter.text = limit == 0 ? "—" : (selling ? p.credits + cost : p.credits - cost).ToString();
        stockAfter.color = selling ? Warning : Aqua;
        moneyAfter.color = selling ? Gold : Warning;
        confirm.interactable = limit > 0;
        var colors = confirm.colors;
        colors.normalColor = Tone;
        colors.disabledColor = new Color32(37, 53, 62, 255);
        colors.highlightedColor = Color.Lerp(Tone, Color.white, 0.25f);
        colors.selectedColor = Color.Lerp(Tone, Color.white, 0.38f);
        colors.pressedColor = Color.Lerp(Tone, Background, 0.2f);
        confirm.colors = colors;
        confirmLabel.text = $"{(selling ? "Продать" : "Купить")} {units} шт. за {cost} кр.";
        confirmLabel.color = limit > 0 ? Background : Muted;
        Explain(stock, units, cost, limit);
        LinkControls();
    }

    void Explain(int stock, int units, int cost, int limit)
    {
        var p = Profile.Current;
        reason.color = limit == 0 ? Risk : Ink;
        if (limit == 0)
            reason.text = selling && stock == 0 ? "На складе нет этого товара" :
                !selling && cost > p.credits ? $"Не хватает {cost - p.credits} кр." : "Достигнут предел склада или кредитов";
        else
            reason.text = selling ? stock == units ? "Продаёшь весь запас этого товара" : "Продажа со склада" : "Покупка на склад";
        if (selling && limit > 0 && stock == units)
            reason.color = Warning;
        if (!selling)
            guide.text = cost > p.credits ? "Заработай кредиты во вкладке «Продать со склада»."
                : "Переложи покупку в рюкзак через «Снаряжение» [I].";
        else if (Items.IsMaterial(selected.item))
            guide.text = stock == 0 ? "Принеси материалы из вылазки." : "Этот материал нужен и для крафта на верстаке.";
        else
            guide.text = $"В рюкзаке останется {p.carried[selected.item]} шт.";
    }

    static void SetEnabled(Button button, bool enabled)
    {
        button.interactable = enabled;
        button.GetComponentInChildren<Text>(true).color = enabled ? Ink : new Color32(117, 142, 149, 255);
    }

    void Confirm()
    {
        if (quantity > Limit(selected))
        {
            sounds.Failed();
            Refresh();
            return;
        }
        int lots = selling ? -quantity : quantity;
        Commit(new Trader.Deal(selected.item, lots * selected.pack, -lots * selected.price), false);
    }

    void Commit(Trader.Deal deal, bool reverse)
    {
        if (CancelRequested)
            return;
        try
        {
            if (!deal.TrySave())
            {
                sounds.Failed();
                Refresh();
                reason.text = "Запасы изменились. Проверь количество.";
                reason.color = Risk;
                return;
            }
        }
        catch (PlayerPrefsException error)
        {
            sounds.Failed();
            Debug.LogWarning($"Не удалось сохранить сделку. {error.Message}");
            reason.color = Risk;
            reason.text = "Не удалось сохранить. Ничего не списано.";
            return;
        }

        last = reverse ? null : deal;
        sounds.Saved(deal.credits > 0, reverse);
        undo.gameObject.SetActive(!reverse);
        if (reverse)
            FocusRow();
        string action = reverse ? "Сделка отменена" : selling ? "Продано" : "На склад";
        receipt.text = $"{action}   ·   {Items.Name(deal.item)}  {deal.units:+0;−0} шт.     {deal.credits:+0;−0} кр.";
        receiptMark.Symbol = EquipmentGlyph.Kind.Check;
        if (!reverse)
            undo.GetComponentInChildren<Text>().text = selling ? "Отменить продажу" : "Отменить покупку";
        receipt.color = Ink;
        Refresh();
        if (deal.item == selected.item)
            StartPreview(true);
        StartPayment(deal.credits);
    }
}
