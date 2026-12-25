using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using static BaseScreenUI;
using static WorkbenchScreen;

internal sealed partial class TraderWindow
{
    static readonly Color Gold = new Color32(255, 211, 125, 255);
    const TextAnchor Center = TextAnchor.MiddleCenter;
    const TextAnchor Right = TextAnchor.MiddleRight;
    GameObject buyList, sellList;
    Button buy, sell, close, minus, plus, maximum, confirm, undo;
    EquipmentGlyph receiptMark;
    Text delta;
    Text buyTitle, sellTitle, balance, equipped, receipt, priceHeading;
    Text title, description, unitPrice, quantityTitle, quantityLabel, maximumLabel;
    Text stockNow, stockAfter, moneyNow, moneyAfter, reason, guide, confirmLabel;
    Image buyFrame, sellFrame, glow;
    ItemView preview;
    WorkbenchBurst burst, paid;
    float started, paymentTime;
    bool animating, transaction, showingPayment;

    sealed class ItemView
    {
        public readonly RectTransform root;
        readonly Image icon;
        readonly TradeMaterialIcon material;

        public ItemView(RectTransform parent, Rect bounds)
        {
            icon = ItemIcon(parent, bounds);
            root = icon.rectTransform;
            CenterPivot(root);
            material = Place("Material", root, new Rect(Vector2.zero, bounds.size)).gameObject.AddComponent<TradeMaterialIcon>();
            material.raycastTarget = false;
        }

        public void Show(WorkbenchScreen art, ItemId item)
        {
            icon.enabled = !Items.IsMaterial(item);
            material.enabled = !icon.enabled;
            if (icon.enabled)
                icon.sprite = art.SupplyIcon(item);
            else
                material.Show(item);
        }
    }

    static Text Fit(Text label)
    {
        label.horizontalOverflow = HorizontalWrapMode.Wrap;
        label.resizeTextMinSize = 16;
        label.resizeTextMaxSize = label.fontSize;
        label.resizeTextForBestFit = true;
        return label;
    }

    Button ButtonAt(string name, RectTransform parent, Rect bounds, string caption,
        UnityEngine.Events.UnityAction command, int size = 24, bool raised = false)
    {
        var button = Control<WorkbenchButton>(name, parent, bounds, caption, command, false, size);
        button.Screen = this;
        var image = (Image)button.targetGraphic;
        image.sprite = art.Rounded;
        image.type = Image.Type.Sliced;
        var colors = button.colors;
        colors.normalColor = new Color32(22, 41, 52, 255);
        colors.highlightedColor = new Color32(34, 60, 72, 255);
        colors.selectedColor = new Color32(43, 78, 93, 255);
        colors.disabledColor = new Color32(15, 30, 37, 255);
        if (raised)
        {
            colors.normalColor = new Color32(35, 65, 77, 255);
            colors.highlightedColor = new Color32(50, 92, 103, 255);
            colors.selectedColor = new Color32(59, 112, 126, 255);
        }
        colors.fadeDuration = 0.08f;
        button.colors = colors;
        if (caption.Length > 0)
            BindPress(button, button.GetComponentInChildren<Text>());
        return button;
    }

    static EquipmentGlyph Symbol(RectTransform parent, EquipmentGlyph.Kind kind, Rect bounds, Color color)
    {
        var glyph = Place(kind.ToString(), parent, bounds).gameObject.AddComponent<EquipmentGlyph>();
        glyph.raycastTarget = false;
        glyph.Symbol = kind;
        glyph.color = color;
        return glyph;
    }

    void Build(RectTransform page)
    {
        Symbol(page, EquipmentGlyph.Kind.Next, new Rect(57, 39, 32, 32), Aqua);
        Block("Buy arrow", page, new Rect(38, 54, 41, 3), Aqua);
        var arrow = Symbol(page, EquipmentGlyph.Kind.Next, new Rect(23, 60, 32, 32), Gold);
        CenterPivot(arrow.rectTransform);
        arrow.rectTransform.localRotation = Quaternion.Euler(0, 0, 180);
        Block("Sell arrow", page, new Rect(34, 75, 41, 3), Gold);
        Label("Title", page, new Rect(102, 37, 280, 56), "ТОРГОВЕЦ", 39, Ink, bold: true);
        equipped = Fit(Label("Weapon", page, new Rect(359, 39, 452, 52), "", 24, Muted));
        delta = Fit(Label("Change", page, new Rect(820, 39, 184, 52), "", 27, Gold, Right, true));
        var wallet = art.Plate("Wallet", page, new Rect(1024, 37, 352, 56), Panel).rectTransform;
        Label("Credits", wallet, new Rect(18, 0, 120, 56), "Баланс", 24, Muted);
        balance = Fit(Label("Balance", wallet, new Rect(122, 0, 211, 56), "", 29, Gold, Right, true));
        paid = Burst(wallet, new Rect(236, -21, 98, 98));
        close = ButtonAt("Close", page, new Rect(1392, 37, 176, 56), "Закрыть  [E]", Dismiss, 22);
        Block("Rule", page, new Rect(32, 108, 1536, 2), Border);

        (buy, buyTitle, buyFrame) = Tab(page, false, 32);
        (sell, sellTitle, sellFrame) = Tab(page, true, 469);
        Label("Goods", page, new Rect(48, 197, 466, 43), "Выбери товар", 22, Muted);
        Label("Stock", page, new Rect(542, 197, 164, 43), "На складе", 22, Muted, Center);
        priceHeading = Label("Price", page, new Rect(710, 197, 160, 43), "", 22, Muted, Right);
        buyList = Place("Offers", page, new Rect(32, 242, 862, 542)).gameObject;
        sellList = Place("Sales", page, new Rect(32, 242, 862, 542)).gameObject;
        foreach (var (item, pack, price) in Trader.Offers)
            offers.Add(new Row { item = item, pack = pack, price = price });
        foreach (var item in Items.All)
            if (Items.SellPrice(item) > 0)
                sales.Add(new Row { item = item, pack = 1, price = Items.SellPrice(item) });
        foreach (bool sale in new[] { false, true })
        {
            var rows = sale ? sales : offers;
            float step = 542f / rows.Count;
            for (int i = 0; i < rows.Count; i++)
                BuildRow(rows[i], sale, i * step, step - 10);
        }

        BuildDetails(art.Plate("Deal", page, new Rect(918, 128, 650, 646), Panel).rectTransform);
        var footer = art.Plate("History", page, new Rect(32, 794, 1536, 80), Panel).rectTransform;
        receiptMark = Symbol(footer, EquipmentGlyph.Kind.Info, new Rect(22, 24, 32, 32), Aqua);
        receipt = Fit(Label("Receipt", footer, new Rect(75, 0, 1050, 80), "", 24, Muted));
        undo = ButtonAt("Undo", footer, new Rect(1142, 12, 380, 56), "Отменить сделку", () =>
        {
            if (last.HasValue)
                Commit(last.Value.Reverse(), true);
        }, raised: true);
    }

    (Button, Text, Image) Tab(RectTransform parent, bool sale, float x)
    {
        var button = ButtonAt(sale ? "Sell" : "Buy", parent, new Rect(x, 128, 425, 64),
            sale ? "Продать со склада" : "Купить припасы", () =>
            {
                if (selling != sale)
                    Show(sale);
            }, 27);
        var frame = art.Plate("Selected", (RectTransform)button.transform, new Rect(0, 0, 425, 64), Border, true);
        return (button, button.GetComponentInChildren<Text>(), frame);
    }

    void BuildRow(Row row, bool sale, float top, float h)
    {
        var parent = (RectTransform)(sale ? sellList : buyList).transform;
        row.button = ButtonAt(row.item.ToString(), parent, new Rect(0, top, 862, h), "", () =>
        {
            if (selected != row)
                Select(row);
        });
        var root = (RectTransform)row.button.transform;
        row.frame = art.Plate("Frame", root, new Rect(0, 0, 862, h), Border, true);
        row.check = Symbol(root, EquipmentGlyph.Kind.Check, new Rect(10, h / 2 - 14, 28, 28), sale ? Gold : Aqua);
        float size = h - 10;
        var view = new ItemView(root, new Rect(83 - size / 2, 5, size, size));
        view.Show(art, row.item);
        row.button.gameObject.AddComponent<WorkbenchFeedback>().Bind(row.button, view.root, true);
        string caption = Items.Name(row.item) + (row.pack > 1 ? $"  ×{row.pack}" : "");
        Fit(Label("Name", root, new Rect(144, h / 2 - 35, 365, 36), caption, 25, Ink, bold: true));
        row.hint = Label("Use", root, new Rect(144, h / 2 + 1, 365, 33), "", 21, Muted);
        row.stock = Fit(Label("Stock", root, new Rect(510, 0, 164, h), "", 26, Ink, Center, true));
        row.cost = Label("Cost", root, new Rect(678, 0, 160, h), $"{row.price} кр.", 26, Gold, Right, true);
    }

    void BuildDetails(RectTransform panel)
    {
        glow = Block("Glow", panel, new Rect(0, 0, 208, 208), Aqua);
        glow.sprite = art.Glow;
        Symbol(panel, EquipmentGlyph.Kind.Radar, new Rect(0, 0, 208, 208), new Color(0.55f, 0.82f, 0.87f, 0.55f));
        preview = new ItemView(panel, new Rect(30, 30, 148, 148));
        burst = Burst(panel, new Rect(0, 0, 208, 208));
        title = Fit(Label("Item", panel, new Rect(217, 32, 414, 46), "", 30, Ink, bold: true));
        description = Label("Use", panel, new Rect(217, 80, 412, 40), "", 23, Muted);
        unitPrice = Label("Pack", panel, new Rect(217, 123, 412, 42), "", 25, Gold, bold: true);
        Block("Rule", panel, new Rect(24, 202, 602, 2), Border);
        quantityTitle = Label("Quantity", panel, new Rect(26, 224, 150, 62), "", 25, Ink, bold: true);
        minus = ButtonAt("Less", panel, new Rect(182, 224, 76, 62), "−", () => ChangeQuantity(quantity - 1), 34, true);
        quantityLabel = Fit(Label("Count", panel, new Rect(260, 224, 145, 62), "", 31, Ink, Center, true));
        plus = ButtonAt("More", panel, new Rect(407, 224, 76, 62), "+", () => ChangeQuantity(quantity + 1), 34, true);
        maximum = ButtonAt("Maximum", panel, new Rect(496, 224, 130, 62), "Макс.", () => ChangeQuantity(Limit(selected)), raised: true);
        maximumLabel = maximum.GetComponentInChildren<Text>();
        var table = art.Plate("Preview", panel, new Rect(24, 308, 602, 154), Background).rectTransform;
        Label("Now", table, new Rect(208, 6, 165, 38), "Сейчас", 21, Muted, Center);
        Label("After", table, new Rect(414, 6, 175, 38), "После сделки", 21, Muted, Center);
        (stockNow, stockAfter) = ChangeRow(table, "На складе, шт.", 45);
        (moneyNow, moneyAfter) = ChangeRow(table, "Баланс, кр.", 96);
        reason = Fit(Label("Reason", panel, new Rect(18, 470, 614, 42), "", 24, Ink, Center, true));
        guide = Fit(Label("Hint", panel, new Rect(16, 511, 618, 36), "", 22, Muted, Center));
        confirm = ButtonAt("Confirm", panel, new Rect(24, 558, 602, 66), "Купить", Confirm, 27);
        confirmLabel = Fit(confirm.GetComponentInChildren<Text>());
    }

    static (Text, Text) ChangeRow(RectTransform table, string caption, float y)
    {
        Label(caption, table, new Rect(16, y, 193, 48), caption, 23, Ink);
        var now = Fit(Label("Before", table, new Rect(208, y, 165, 48), "", 26, Ink, Center));
        Symbol(table, EquipmentGlyph.Kind.Next, new Rect(381, y + 11, 26, 26), Muted);
        var after = Fit(Label("After", table, new Rect(414, y, 175, 48), "", 27, Ink, Center, true));
        return (now, after);
    }

    void LinkControls()
    {
        var row = selected.button;
        var tab = selling ? sell : buy;
        var action = confirm.interactable ? confirm : null;
        var back = last.HasValue ? undo : null;
        var less = minus.interactable ? minus : null;
        var more = plus.interactable ? plus : null;
        var max = maximum.interactable ? maximum : null;
        var step = more ?? less;
        Link(buy, null, sell, close, row);
        Link(sell, buy, close, close, row);
        Link(close, sell, null, null, step ?? action ?? row);
        for (int i = 0; i < Rows.Count; i++)
        {
            var current = Rows[i];
            // Из соседней строки к подтверждению ведёт только явный выбор.
            Link(current.button, null, current == selected ? action ?? back ?? close : null,
                i == 0 ? tab : Rows[i - 1].button, i + 1 < Rows.Count ? Rows[i + 1].button : back);
        }
        Link(minus, row, more, close, action);
        Link(plus, less ?? row, max, close, action);
        Link(maximum, more, null, close, action);
        Link(confirm, row, null, step ?? close, back);
        Link(undo, row, null, action ?? row, null);
        var focus = EventSystem.current.currentSelectedGameObject;
        if (focus && focus.TryGetComponent<Button>(out var button) && !button.IsInteractable())
            FocusRow();
    }

    void StartPreview(bool success)
    {
        transaction = success;
        started = Time.unscaledTime;
        animating = true;
        Animate();
    }

    void StartPayment(int credits)
    {
        delta.text = $"{credits:+0;−0} кр.";
        delta.color = credits > 0 ? Gold : Warning;
        delta.enabled = showingPayment = true;
        paymentTime = Time.unscaledTime;
        Animate();
    }

    void Animate()
    {
        if (showingPayment)
        {
            float elapsed = Time.unscaledTime - paymentTime;
            showingPayment = delta.enabled = elapsed < 1.1f;
            paid.Show(elapsed / 0.72f, Gold, true, false);
            balance.color = Color.Lerp(Ink, Gold, EaseOut(elapsed / 0.55f));
            delta.rectTransform.anchoredPosition = new Vector2(820, -51 + 20 * EaseOut(elapsed / 0.7f));
            delta.canvasRenderer.SetAlpha(1 - Mathf.SmoothStep(0, 1, (elapsed - 0.65f) / 0.45f));
            receipt.rectTransform.anchoredPosition = new Vector2(75 + 24 * (1 - EaseOut(elapsed / 0.22f)), 0);
        }
        if (!animating)
            return;
        float age = Time.unscaledTime - started;
        float t = age / (transaction ? 0.72f : 0.34f);
        animating = t < 1;
        float enter = Pop(age / 0.28f);
        preview.root.localScale = Vector3.one * Mathf.LerpUnclamped(transaction ? 0.88f : 0.72f, 1, enter);
        preview.root.localRotation = Quaternion.Euler(0, 0, -8 * (1 - enter));
        glow.color = new Color(Tone.r, Tone.g, Tone.b, 0.23f + 0.4f * Mathf.Sin(Mathf.PI * Mathf.Clamp01(t * 1.8f)));
        burst.Show(t, Tone, transaction, false);
    }
}
