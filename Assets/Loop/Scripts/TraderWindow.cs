using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using Button = UnityEngine.UI.Button;
using Text = UnityEngine.UI.Text;
using Image = UnityEngine.UI.Image;
using Navigation = UnityEngine.UI.Navigation;
using static BaseScreenUI;

/// <summary>Торговец на базе. Строки сохраняют место после покупки и продажи последней вещи.</summary>
internal sealed class TraderWindow
{
    readonly GameObject screen;
    readonly Text balance, receipt;
    readonly Button close;
    readonly List<(ItemId item, int price, Image edge, Text name, Text detail, Button buy)> offers = new();
    readonly List<(ItemId item, Text count, Button one, Button all, Text total)> sales = new();

    public TraderWindow(Transform parent, WorkbenchScreen workbench, UnityEngine.Events.UnityAction onClose)
    {
        var page = BuildPage("Trader Canvas", parent, out screen);
        Label("Title", page, new Rect(56, 49, 640, 60), "Торговец", 49, Ink, bold: true);
        balance = Label("Credits", page, new Rect(814, 54, 490, 50), "", 30, Accent, TextAnchor.MiddleRight, bold: true);
        close = Control("Close trader", page, new Rect(1344, 56, 200, 48), "Закрыть  [E]", onClose);
        close.navigation = Navigation.defaultNavigation;
        Label("Buy heading", page, new Rect(56, 130, 770, 46), "Купить на склад", 30, Ink, bold: true);
        Label("Sell heading", page, new Rect(870, 130, 674, 46), "Продать со склада", 30, Ink, bold: true);
        const float top = 194;
        float step = 566f / Trader.Offers.Length;
        foreach (var (item, amount, price) in Trader.Offers)
        {
            float h = step - 10;
            var row = Block("Offer " + item, page, new Rect(56, top + step * offers.Count, 782, h), Panel).rectTransform;
            var edge = Block("Match", row, new Rect(0, 0, 5, h), Border);
            var icon = Block("Icon", row, new Rect(17, (h - 84) / 2, 84, 84), Color.white);
            icon.sprite = workbench.SupplyIcon(item);
            icon.preserveAspect = true;
            var name = Label("Name", row, new Rect(119, 11, 464, 39), $"{Items.Name(item)} ×{amount}", 25, Ink, bold: true);
            var detail = Label("Detail", row, new Rect(119, 52, 464, 35), "", 21, Muted);
            var buy = Control("Buy " + item, row, new Rect(591, (h - 58) / 2, 174, 58),
                $"Купить · {price} кр.", () => Buy(item, amount, price), primary: true);
            EnableNavigation(buy, true);
            offers.Add((item, price, edge, name, detail, buy));
        }

        foreach (var id in Items.All)
        {
            int price = Items.SellPrice(id);
            if (price == 0)
                continue;
            var row = Block("Sale " + id, page, new Rect(870, top + sales.Count * 94, 674, 84), Panel).rectTransform;
            Block("Color", row, new Rect(0, 0, 5, 84), Items.Tint(id));
            Label("Name", row, new Rect(23, 7, 292, 36), Items.Name(id), 24, Ink, bold: true);
            var count = Label("Stock", row, new Rect(23, 42, 292, 32), "", 20, Muted);
            var one = Control("Sell one " + id, row, new Rect(318, 16, 140, 52), "Продать 1", () => Sell(id, 1));
            var all = Control("Sell all " + id, row, new Rect(470, 16, 186, 52), "Продать всё",
                () => Sell(id, Profile.Current.stash[id]));
            EnableNavigation(one, false);
            EnableNavigation(all, false);
            sales.Add((id, count, one, all, all.GetComponentInChildren<Text>()));
        }
        Block("Rule", page, new Rect(56, 780, 1488, 2), Border);
        receipt = Label("Receipt", page, new Rect(56, 792, 1488, 42), "", 24, Accent);
        Label("Hint", page, new Rect(56, 838, 1488, 34),
            "Перед вылазкой переложи купленные припасы со склада в рюкзак.", 21, Muted);
    }

    static void EnableNavigation(Button button, bool primary)
    {
        button.navigation = Navigation.defaultNavigation;
        var colors = button.colors;
        colors.disabledColor = primary ? new Color32(91, 111, 117, 255) : new Color32(26, 38, 44, 255);
        button.colors = colors;
    }

    public void Open()
    {
        screen.SetActive(true);
        Refresh();
        receipt.text = "Бирюзовым отмечены боеприпасы для оружия в руках.";
        EventSystem.current.SetSelectedGameObject(close.gameObject);
    }

    public void Close()
    {
        EventSystem.current.SetSelectedGameObject(null);
        screen.SetActive(false);
    }

    void Buy(ItemId item, int amount, int price)
    {
        var profile = Profile.Current;
        if (profile.credits < price)
            return;
        profile.credits -= price;
        profile.stash[item] += amount;
        Profile.Save();
        receipt.text = $"На склад добавлено   {Items.Name(item)} ×{amount}     −{price} кр.";
        Refresh();
    }

    void Sell(ItemId item, int amount)
    {
        var profile = Profile.Current;
        if (amount <= 0 || profile.stash[item] < amount)
            return;
        int value = amount * Items.SellPrice(item);
        profile.stash[item] -= amount;
        profile.credits += value;
        Profile.Save();
        receipt.text = $"Продано   {Items.Name(item)} ×{amount}     +{value} кр.";
        Refresh();
    }

    void Refresh()
    {
        var profile = Profile.Current;
        balance.text = $"Кредиты   {profile.credits}";
        var ammo = Items.AmmoFor(Profile.WornIn(GearSlot.Weapon).kind);
        foreach (var row in offers)
        {
            bool match = row.item == ammo;
            row.edge.color = match ? Accent : Border;
            row.name.color = match ? Accent : Ink;
            string hint = match ? "Для оружия в руках" : Items.Compatible(row.item) ?? "Лечение";
            row.detail.text = $"{hint}   ·   На складе {profile.stash[row.item]}";
            row.buy.interactable = profile.credits >= row.price;
        }
        foreach (var row in sales)
        {
            int count = profile.stash[row.item], price = Items.SellPrice(row.item);
            row.count.text = $"На складе {count}   ·   {price} кр. за шт.";
            row.one.interactable = row.all.interactable = count > 0;
            row.total.text = count > 0 ? $"Все за {count * price} кр." : "Продать всё";
        }
    }
}
