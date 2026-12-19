using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.EventSystems;

public partial class EquipmentScreen
{
    static readonly GearBuffKind[] BonusSummaryOrder =
    {
        GearBuffKind.MaxHealth, GearBuffKind.MoveSpeed, GearBuffKind.JumpHeight, GearBuffKind.Dodge,
        GearBuffKind.Armor, GearBuffKind.BulletResistance, GearBuffKind.BlastResistance,
        GearBuffKind.KnockbackResistance, GearBuffKind.Healing, GearBuffKind.KnockTime, GearBuffKind.GrenadePower,
        GearBuffKind.KnockbackPower, GearBuffKind.CriticalChance, GearBuffKind.Reload, GearBuffKind.AimTime, GearBuffKind.Recoil,
        GearBuffKind.RecoilRecovery, GearBuffKind.ShotInterval, GearBuffKind.ShotNoise, GearBuffKind.SprintNoise,
        GearBuffKind.PackCapacity, GearBuffKind.Luck, GearBuffKind.DoubleMaterials, GearBuffKind.SaveGear,
    };

    static readonly CultureInfo BonusNumberCulture = CultureInfo.GetCultureInfo("ru-RU");

    readonly List<(UnityEngine.UI.Text label, UnityEngine.UI.Text value)> bonusRows = new();
    UnityEngine.UI.Button bonusButton;
    UnityEngine.UI.Text bonusButtonCaption, bonusEmpty;
    UnityEngine.UI.ScrollRect bonusScroll;
    RectTransform bonusPanel;
    bool showBonusSummary;
    bool OwnGearPage => !IsPreparing || raidPage == RaidPage.Own;

    void BuildBonusSummary()
    {
        var buttonRect = (RectTransform)fullBodyButton.transform;
        bonusButton = PrepButton("Loadout bonuses", (RectTransform)buttonRect.parent, buttonRect.anchorMin,
            buttonRect.anchoredPosition + Vector2.up * (buttonRect.rect.height + 10f), new Vector2(238f, 46f),
            "Баффы комплекта", ToggleBonusSummary);
        bonusButtonCaption = bonusButton.GetComponentInChildren<UnityEngine.UI.Text>();

        bonusPanel = StretchBonusRect("Bonus summary", window, new Vector2(1f, 0f), Vector2.one,
            new Vector2(-636f, 110f), new Vector2(-96f, -240f));
        var panelImage = bonusPanel.gameObject.AddComponent<UnityEngine.UI.Image>();
        panelImage.color = PrepPanel;
        panelImage.raycastTarget = false;
        PrepText("Heading", bonusPanel, TopLeft, new Vector2(22f, -12f), new Vector2(496f, 47f),
            "Баффы комплекта", 30, PrepInk);
        bonusEmpty = PrepText("No active bonuses", bonusPanel, TopLeft, new Vector2(22f, -72f), new Vector2(496f, 42f),
            "У надетого снаряжения нет баффов", 21, PrepMuted);

        var scrollRect = StretchBonusRect("List", bonusPanel, Vector2.zero, Vector2.one,
            new Vector2(16f, 16f), new Vector2(-16f, -64f));
        bonusScroll = scrollRect.gameObject.AddComponent<UnityEngine.UI.ScrollRect>();
        bonusScroll.horizontal = false;
        bonusScroll.movementType = UnityEngine.UI.ScrollRect.MovementType.Clamped;
        bonusScroll.scrollSensitivity = 34f;

        var viewport = StretchBonusRect("Viewport", scrollRect, Vector2.zero, Vector2.one,
            Vector2.zero, new Vector2(-19f, 0f));
        viewport.gameObject.AddComponent<UnityEngine.UI.Image>().color = Color.clear;
        viewport.gameObject.AddComponent<UnityEngine.UI.RectMask2D>();
        bonusScroll.viewport = viewport;
        var content = StretchBonusRect("Content", viewport, TopLeft, Vector2.one, Vector2.zero, Vector2.zero);
        content.pivot = new Vector2(0.5f, 1f);
        var layout = content.gameObject.AddComponent<UnityEngine.UI.VerticalLayoutGroup>();
        layout.spacing = 3f;
        layout.childControlWidth = true;
        layout.childControlHeight = false;
        layout.childForceExpandHeight = false;
        content.gameObject.AddComponent<UnityEngine.UI.ContentSizeFitter>().verticalFit =
            UnityEngine.UI.ContentSizeFitter.FitMode.PreferredSize;
        bonusScroll.content = content;

        var track = StretchBonusRect("Scrollbar", scrollRect, new Vector2(1f, 0f), Vector2.one,
            new Vector2(-12f, 0f), Vector2.zero);
        track.gameObject.AddComponent<UnityEngine.UI.Image>().color = PrepSurface;
        var scrollbar = track.gameObject.AddComponent<UnityEngine.UI.Scrollbar>();
        scrollbar.direction = UnityEngine.UI.Scrollbar.Direction.BottomToTop;
        scrollbar.navigation = new UnityEngine.UI.Navigation
        {
            mode = UnityEngine.UI.Navigation.Mode.Explicit,
            selectOnLeft = bonusButton,
        };
        var slidingArea = StretchBonusRect("Sliding area", track, Vector2.zero, Vector2.one,
            new Vector2(2f, 2f), new Vector2(-2f, -2f));
        var handle = StretchBonusRect("Handle", slidingArea, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        var handleImage = handle.gameObject.AddComponent<UnityEngine.UI.Image>();
        handleImage.color = PrepMuted;
        scrollbar.targetGraphic = handleImage;
        scrollbar.handleRect = handle;
        bonusScroll.verticalScrollbar = scrollbar;
        bonusScroll.verticalScrollbarVisibility = UnityEngine.UI.ScrollRect.ScrollbarVisibility.AutoHide;
        bonusPanel.gameObject.SetActive(false);
    }

    void ToggleBonusSummary()
    {
        showBonusSummary = !showBonusSummary;
        RefreshGearPanels();
        if (showBonusSummary)
        {
            UnityEngine.UI.LayoutRebuilder.ForceRebuildLayoutImmediate(bonusScroll.content);
            bonusScroll.verticalNormalizedPosition = 1f;
        }
        else
        {
            renderedFirst = -1;
            RenderCards();
        }
        EventSystem.current.SetSelectedGameObject(bonusButton.gameObject);
    }

    void RefreshGearPanels()
    {
        bool ownGear = OwnGearPage;
        if (!ownGear)
            showBonusSummary = false;
        bool showPieces = ownGear && !showBonusSummary;
        cardScroll.gameObject.SetActive(showPieces);
        listTitle.gameObject.SetActive(showPieces);
        listCount.gameObject.SetActive(showPieces);
        details.SetActive(showPieces && selected != null);
        bonusButton.gameObject.SetActive(ownGear);
        bonusPanel.gameObject.SetActive(showBonusSummary);
        bonusButtonCaption.text = showBonusSummary ? "К списку вещей" : "Баффы комплекта";
        bonusButton.navigation = new UnityEngine.UI.Navigation
        {
            mode = UnityEngine.UI.Navigation.Mode.Explicit,
            selectOnUp = slots[slots.Length - 1].Button,
            selectOnLeft = slots[(int)slot].Button,
            selectOnDown = fullBodyButton,
            selectOnRight = showBonusSummary ? bonusScroll.verticalScrollbar : wearButton,
        };
        if (showBonusSummary)
        {
            UpdateSlotNavigation(bonusButton);
            RefreshBonusSummary(GearBonuses.FromLoadout(Profile.Worn()));
        }
    }

    void RefreshBonusSummary(GearBonuses bonuses)
    {
        int row = 0;
        foreach (var kind in BonusSummaryOrder)
        {
            var (raw, applied) = bonuses.GetPercent(kind);
            if (applied == 0)
                continue;

            var (label, sign) = GearBuffs.Caption(kind);
            string value = $"{sign}{applied}%";
            if (applied != raw)
                value += $"  <size=16><color=#AFC4C4>(из {sign}{raw}%)</color></size>";
            SetBonusRow(row++, label, value);

            if (bonuses.ArmorScale < 1f)
            {
                if (kind == GearBuffKind.BulletResistance)
                    SetBonusRow(row++, "Итого урон от пуль", CombinedDamage(bonuses.ArmorScale, bonuses.BulletDamageScale));
                if (kind == GearBuffKind.BlastResistance)
                    SetBonusRow(row++, "Итого урон от взрывов", CombinedDamage(bonuses.ArmorScale, bonuses.BlastDamageScale));
            }
        }
        for (int i = row; i < bonusRows.Count; i++)
            bonusRows[i].label.transform.parent.gameObject.SetActive(false);
        bonusEmpty.gameObject.SetActive(row == 0);
    }

    static string CombinedDamage(float armorScale, float resistanceScale) =>
        "−" + ((1f - armorScale * resistanceScale) * 100f).ToString("0.##", BonusNumberCulture) + "%";

    void SetBonusRow(int index, string label, string value)
    {
        if (index == bonusRows.Count)
        {
            var row = PrepRect("Bonus", bonusScroll.content, TopLeft, Vector2.zero, new Vector2(0f, 32f));
            var bg = row.gameObject.AddComponent<UnityEngine.UI.Image>();
            bg.color = index % 2 == 0 ? PrepSurface : PrepPanel;
            bg.raycastTarget = false;
            bonusRows.Add((
                PrepText("Stat", row, TopLeft, new Vector2(10f, 0f), new Vector2(330f, 32f), "", 20, PrepInk),
                PrepText("Value", row, TopRight, new Vector2(-10f, 0f), new Vector2(146f, 32f), "", 21, PrepAccent,
                    TextAnchor.MiddleRight)));
        }
        var labels = bonusRows[index];
        labels.label.text = label;
        labels.value.text = value;
        labels.label.transform.parent.gameObject.SetActive(true);
    }

    static RectTransform StretchBonusRect(string name, RectTransform parent, Vector2 minAnchor, Vector2 maxAnchor,
        Vector2 minOffset, Vector2 maxOffset)
    {
        var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        rect.anchorMin = minAnchor;
        rect.anchorMax = maxAnchor;
        rect.offsetMin = minOffset;
        rect.offsetMax = maxOffset;
        return rect;
    }
}
