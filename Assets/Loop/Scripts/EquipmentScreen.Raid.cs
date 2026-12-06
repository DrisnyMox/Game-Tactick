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

    sealed class SupplyRow
    {
        public ItemId Item;
        public Text Carried, Stored;
        public Button Take, PutBack;
    }

    static readonly Color PrepPanel = new Color32(15, 23, 28, 255);
    static readonly Color PrepSurface = new Color32(29, 46, 53, 255);
    static readonly Color PrepSelected = new Color32(50, 88, 92, 255);
    static readonly Color PrepAccent = new Color32(126, 224, 202, 255);
    static readonly Color PrepInk = new Color32(236, 245, 242, 255);
    static readonly Color PrepMuted = new Color32(175, 196, 196, 255);
    static readonly Vector2 TopRight = Vector2.one;
    static readonly Vector2 TopLeft = new(0f, 1f);

    readonly List<SupplyRow> supplyRows = new();
    GameObject raidControls, backpackPage, freePage;
    Text subtitle, footer, closeCaption, ammoStatus, issuedWeaponName;
    string originalSubtitle, originalFooter, originalClose;
    Button ownTab, backpackTab, freeTab;
    Action returnToMap;
    Action<GearKind?> onDepart;
    GearKind? offeredWeapon;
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
        originalSubtitle = subtitle.text;
        originalFooter = footer.text;
        originalClose = closeCaption.text;
        subtitle.text = $"Перед вылазкой · {region}";
        footer.text = "Esc — к карте";
        closeCaption.text = "НАЗАД К КАРТЕ";
        raidPage = RaidPage.Own;
        raidControls.SetActive(true);
        Open();
        EventSystem.current.SetSelectedGameObject(ownTab.gameObject);
    }

    void FinishRaidPreparation()
    {
        if (raidPage == RaidPage.Free)
            Gear.Dress(worn, Profile.Worn());
        EventSystem.current.SetSelectedGameObject(null);
        raidControls.SetActive(false);
        subtitle.text = originalSubtitle;
        footer.text = originalFooter;
        closeCaption.text = originalClose;
        foreach (var view in slots)
            view.Button.interactable = true;
        returnToMap = null;
        onDepart = null;
    }

    void SelectRaidPage(RaidPage page)
    {
        if (!isOpen || page == raidPage)
            return;

        bool changedKit = raidPage == RaidPage.Free || page == RaidPage.Free;
        raidPage = page;
        if (page == RaidPage.Free)
            offeredWeapon ??= Profile.RollFreeRaidWeapon();
        if (changedKit)
        {
            Gear.Dress(worn, page == RaidPage.Free ? Profile.FreeRaidGear(offeredWeapon.Value) : Profile.Worn());
            preview.Focus(null);
        }
        Refresh();
    }

    void LaunchRaid()
    {
        if (!isOpen)
            return;

        GearKind? issuedWeapon = raidPage == RaidPage.Free ? offeredWeapon : null;
        var launch = onDepart;
        Close(() => launch(issuedWeapon));
    }

    void RefreshRaidPreparation()
    {
        bool showGear = raidPage == RaidPage.Own;
        bool free = raidPage == RaidPage.Free;
        backpackPage.SetActive(raidPage == RaidPage.Backpack);
        freePage.SetActive(free);
        SetTab(ownTab, showGear);
        SetTab(backpackTab, raidPage == RaidPage.Backpack);
        SetTab(freeTab, free);

        foreach (var view in slots)
            view.Button.interactable = !free;
        if (free)
        {
            var issuedGear = Profile.FreeRaidGear(offeredWeapon.Value);
            issuedWeaponName.text = Gear.Name(offeredWeapon.Value);
            for (int i = 0; i < slots.Length; i++)
            {
                var gearSlot = (GearSlot)i;
                var piece = issuedGear.Find(candidate => Gear.Slot(candidate.kind) == gearSlot);
                slots[i].Show(gearSlot, piece, piece == null ? null : Icon(piece.kind, piece.quality),
                    Placeholder(gearSlot), markRisk: false);
                slots[i].SetSelected(false);
            }
            riskSummary.text = "Личный комплект и содержимое рюкзака останутся на базе.";
            riskSummary.color = SafeColor;
        }

        int rounds = (free ? Profile.FreeKit : Profile.Current.carried)[ItemId.Ammo];
        ammoStatus.text = rounds == 0 ? "В рюкзаке нет патронов" : $"Патроны в рюкзаке: {rounds}";
        ammoStatus.color = rounds == 0 ? RiskColor : PrepInk;
        if (raidPage == RaidPage.Backpack)
            RefreshSupplyRows();
    }

    void RefreshSupplyRows()
    {
        foreach (var row in supplyRows)
        {
            row.Carried.text = Profile.Current.carried[row.Item].ToString();
            row.Stored.text = Profile.Current.stash[row.Item].ToString();
            row.Take.interactable = Profile.SupplyTransferCount(row.Item, true) > 0;
            row.PutBack.interactable = Profile.SupplyTransferCount(row.Item, false) > 0;
        }
    }

    void BuildRaidPreparation()
    {
        footer = window.Find("Footer").GetComponent<Text>();
        closeCaption = closeButton.GetComponentInChildren<Text>();

        var root = new GameObject("Raid preparation", typeof(RectTransform)).GetComponent<RectTransform>();
        root.SetParent(window, false);
        root.anchorMin = Vector2.zero;
        root.anchorMax = Vector2.one;
        root.offsetMin = root.offsetMax = Vector2.zero;
        raidControls = root.gameObject;

        PrepButton("Depart", root, TopRight, new Vector2(-342f, -80f), new Vector2(230f, 60f),
            "Отправиться", LaunchRaid, true);
        var tabs = PrepRect("Loadout tabs", root, TopRight, new Vector2(-96f, -171f), new Vector2(540f, 47f));
        ownTab = PrepButton("Own loadout", tabs, TopLeft, Vector2.zero, new Vector2(174f, 47f),
            "Свой комплект", () => SelectRaidPage(RaidPage.Own));
        backpackTab = PrepButton("Backpack tab", tabs, TopLeft, new Vector2(183f, 0f), new Vector2(174f, 47f),
            "Рюкзак", () => SelectRaidPage(RaidPage.Backpack));
        freeTab = PrepButton("Free loadout", tabs, TopLeft, new Vector2(366f, 0f), new Vector2(174f, 47f),
            "Бесплатный набор", () => SelectRaidPage(RaidPage.Free));

        ammoStatus = PrepText("Ammunition", root, new Vector2(1f, 0f), new Vector2(-96f, 76f),
            new Vector2(540f, 30f), "", 22, PrepInk, TextAnchor.MiddleRight);
        BuildBackpackPage(root);
        BuildFreePage(root);
        raidControls.SetActive(false);
    }

    void BuildBackpackPage(RectTransform root)
    {
        var panel = PrepPage("Raid backpack", root);
        backpackPage = panel.gameObject;
        PrepText("Heading", panel, TopLeft, new Vector2(20f, -15f), new Vector2(500f, 48f),
            "Припасы на вылазку", 32, PrepInk);
        PrepText("Carried heading", panel, TopLeft, new Vector2(252f, -75f), new Vector2(105f, 32f),
            "Рюкзак", 21, PrepMuted, TextAnchor.MiddleCenter);
        PrepText("Stored heading", panel, TopLeft, new Vector2(358f, -75f), new Vector2(105f, 32f),
            "Склад", 21, PrepMuted, TextAnchor.MiddleCenter);
        float y = -110f;
        for (int i = 0; i < Items.Count; i++)
        {
            var id = (ItemId)i;
            if (!Items.IsGear(id))
                continue;

            var row = PrepRect(id.ToString(), panel, TopLeft, new Vector2(20f, y), new Vector2(500f, 58f));
            var background = row.gameObject.AddComponent<Image>();
            background.color = PrepSurface;
            background.raycastTarget = false;
            PrepText("Item", row, TopLeft, new Vector2(14f, 0f), new Vector2(174f, 58f), Items.Name(id), 20, PrepInk);
            string amount = id == ItemId.Ammo ? "30" : "1";
            supplyRows.Add(new SupplyRow
            {
                Item = id,
                PutBack = PrepButton("Put back " + id, row, TopLeft, new Vector2(196f, -8f), new Vector2(58f, 42f),
                    "−" + amount, () => MoveRaidSupply(id, false)),
                Carried = PrepText("In backpack", row, TopLeft, new Vector2(254f, 0f), new Vector2(64f, 58f),
                    "", 24, PrepInk, TextAnchor.MiddleCenter),
                Stored = PrepText("In stash", row, TopLeft, new Vector2(364f, 0f), new Vector2(64f, 58f),
                    "", 24, PrepMuted, TextAnchor.MiddleCenter),
                Take = PrepButton("Take " + id, row, TopLeft, new Vector2(432f, -8f), new Vector2(58f, 42f),
                    "+" + amount, () => MoveRaidSupply(id, true))
            });
            y -= 63f;
        }
    }

    void MoveRaidSupply(ItemId id, bool toBackpack)
    {
        if (!isOpen || raidPage != RaidPage.Backpack)
            return;
        Profile.MoveSupply(id, toBackpack);
        RefreshRaidPreparation();
    }

    void BuildFreePage(RectTransform root)
    {
        var panel = PrepPage("Issued loadout", root);
        freePage = panel.gameObject;
        PrepText("Heading", panel, TopLeft, new Vector2(20f, -16f), new Vector2(500f, 48f),
            "Бесплатный комплект", 32, PrepInk);
        issuedWeaponName = PrepText("Issued weapon", panel, TopLeft, new Vector2(20f, -83f), new Vector2(500f, 43f),
            "", 26, PrepAccent);
        var kit = Profile.FreeKit;
        float y = -136f;
        for (int i = 0; i < Items.Count; i++)
        {
            var id = (ItemId)i;
            if (kit[id] == 0)
                continue;
            PrepText(id.ToString(), panel, TopLeft, new Vector2(20f, y), new Vector2(500f, 42f),
                $"{Items.Name(id)} × {kit[id]}", 24, PrepInk);
            y -= 46f;
        }
        PrepText("Weapon return", panel, TopLeft, new Vector2(20f, y - 10f), new Vector2(500f, 30f),
            "При эвакуации ствол сохранится в снаряжении.", 20, PrepMuted);
    }

    static RectTransform PrepPage(string name, RectTransform root)
    {
        var rect = PrepRect(name, root, TopRight, new Vector2(-96f, -240f), new Vector2(540f, 449f));
        rect.gameObject.AddComponent<Image>().color = PrepPanel;
        return rect;
    }

    Button PrepButton(string name, RectTransform parent, Vector2 anchor, Vector2 position, Vector2 size,
        string caption, UnityEngine.Events.UnityAction onClick, bool primary = false)
    {
        var rect = PrepRect(name, parent, anchor, position, size);
        var image = rect.gameObject.AddComponent<Image>();
        var button = rect.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        var colors = button.colors;
        colors.normalColor = primary ? PrepAccent : PrepSurface;
        colors.highlightedColor = primary ? Color.Lerp(PrepAccent, Color.white, 0.2f) : PrepSelected;
        colors.selectedColor = colors.highlightedColor;
        colors.pressedColor = Color.Lerp(colors.normalColor, Color.black, 0.18f);
        colors.disabledColor = Color.Lerp(PrepSurface, PrepPanel, 0.5f);
        colors.fadeDuration = 0.08f;
        button.colors = colors;
        button.onClick.AddListener(onClick);
        PrepText("Caption", rect, TopLeft, new Vector2(4f, 0f), size - new Vector2(8f, 0f), caption, primary ? 27 : 19,
            primary ? PrepPanel : PrepInk, TextAnchor.MiddleCenter);
        return button;
    }

    static void SetTab(Button tab, bool active)
    {
        var colors = tab.colors;
        colors.normalColor = active ? PrepSelected : PrepSurface;
        colors.highlightedColor = Color.Lerp(colors.normalColor, Color.white, 0.10f);
        colors.selectedColor = Color.Lerp(colors.normalColor, Color.white, 0.20f);
        tab.colors = colors;
        var caption = tab.GetComponentInChildren<Text>();
        caption.color = active ? PrepAccent : PrepInk;
        caption.fontStyle = active ? FontStyle.Bold : FontStyle.Normal;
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
