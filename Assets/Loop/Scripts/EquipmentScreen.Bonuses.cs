using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.EventSystems;
using UI = UnityEngine.UI;

public partial class EquipmentScreen
{
    static readonly CultureInfo BonusNumberCulture = CultureInfo.GetCultureInfo("ru-RU");
    bool OwnGearPage => !IsPreparing || raidPage == RaidPage.Own;
    const string CurrentLoadout = "Мой комплект";
    string ComparisonAction => slot == GearSlot.Weapon ? "Если взять" : "Если надеть";

    sealed class StatRow
    {
        public RectTransform Rect;
        public UI.Text Label, Current, Arrow, Value;
    }

    sealed class StatTable
    {
        public StatRow Header;
        public UI.ScrollRect Scroll;
        public readonly List<StatRow> Rows = new();
        public int Used;
        public float Height;
    }

    StatTable comparison, dialogTable;
    UI.Scrollbar ComparisonBar => comparison.Scroll.verticalScrollbar;
    CharacterHealth playerHealth;
    SurvivorShooter playerShooter;

    void BuildComparison(RectTransform parent)
    {
        playerHealth = player.GetComponent<CharacterHealth>();
        playerShooter = player.GetComponent<SurvivorShooter>();
        comparison = BuildStatTable(parent);
    }

    void RefreshComparison()
    {
        if (!OwnGearPage || selected == null)
            return;

        if (selected.worn)
        {
            BeginTable(comparison, "Свойства вещи", "", "Бонус");
            ListProperties(comparison, selected);
        }
        else
        {
            BeginTable(comparison, "Изменения комплекта", CurrentLoadout, ComparisonAction);
            ListBonuses(comparison, selected, all: false);
        }
        EndTable(comparison);
    }

    void ListProperties(StatTable table, GearPiece piece)
    {
        if (Gear.IsWeapon(piece.kind))
        {
            AddStat(table, "Боеприпасы", Items.ShortName(Items.AmmoFor(piece.kind)), wideValues: true);
            AddStat(table, "Патронов в магазине", Capacity(piece).ToString());
        }
        if (piece.buffs is { Length: > 0 })
        {
            foreach (var kind in GearStatDisplay.Order)
                foreach (var buff in piece.buffs)
                    if (buff.kind == kind)
                    {
                        var (name, sign) = GearBuffs.Caption(kind);
                        AddStat(table, name, $"{sign}{buff.percent}%");
                    }
        }
        if (table.Used == 0)
            AddStat(table, "Нет дополнительных бонусов", "");
    }

    int Capacity(GearPiece weapon)
    {
        int baseSize = playerShooter.WeaponFor(Gear.Model(weapon.kind)).MagazineSize;
        return GearBonuses.MagazineOnly(weapon).MagazineSize(baseSize);
    }

    GearBonuses LoadoutBonuses(GearPiece replacement = null)
    {
        // При выборе карточки читаем шесть слотов из Refresh, а не весь инвентарь.
        var bonuses = new GearBonuses();
        for (int i = 0; i < equipped.Length; i++)
        {
            var candidate = replacement != null && i == (int)slot ? replacement : equipped[i];
            if (candidate != null)
                bonuses.Include(candidate);
        }
        return bonuses;
    }

    int SavePercent(GearPiece replacement = null) => LoadoutBonuses(replacement).GetPercent(GearBuffKind.SaveGear).Applied;

    void SetLossNotice(UI.Text notice, GearPiece piece)
    {
        bool safe = Gear.IsFree(piece);
        notice.color = safe ? Good : Amber;
        if (safe)
        {
            notice.text = GearStatDisplay.CannotLose;
            return;
        }
        int chance = SavePercent(piece);
        string separator = notice == detailRisk ? "\n" : " ";
        notice.text = chance == 0 ? "Потеряешь без эвакуации"
            : $"Без эвакуации{separator}шанс потери — {100 - chance}%";
    }

    void ListBonuses(StatTable table, GearPiece replacement, bool all)
    {
        bool compare = replacement != null;
        var current = LoadoutBonuses();
        var fitted = compare ? LoadoutBonuses(replacement) : current;
        // Модели могут отличаться по базовой вместимости даже при одинаковом баффе.
        if (compare && Gear.IsWeapon(replacement.kind))
        {
            var held = equipped[(int)GearSlot.Weapon];
            var oldAmmo = Items.AmmoFor(held.kind);
            var newAmmo = Items.AmmoFor(replacement.kind);
            if (all || oldAmmo != newAmmo)
                AddStat(table, "Боеприпасы", Items.ShortName(newAmmo), Items.ShortName(oldAmmo), wideValues: true);
            int oldSize = Capacity(held);
            int newSize = Capacity(replacement);
            if (all || oldSize != newSize)
                AddStat(table, "Патронов в магазине", newSize.ToString(), oldSize.ToString(), newSize - oldSize);
        }
        foreach (var kind in GearStatDisplay.Order)
        {
            var before = current.GetPercent(kind);
            var after = fitted.GetPercent(kind);
            if (all ? before.Applied == 0 && after.Applied == 0 : before.Applied == after.Applied)
                continue;

            var (name, sign) = GearBuffs.Caption(kind);
            bool health = kind == GearBuffKind.MaxHealth;
            string Format((int Raw, int Applied) percent, GearBonuses stats)
            {
                string result = health
                    ? (playerHealth.BaseMaxHealth * stats.MaxHealthScale).ToString("0.#", BonusNumberCulture)
                    : percent.Applied == 0 ? "0%" : $"{sign}{percent.Applied}%";
                if (all && percent.Raw != percent.Applied)
                    result += health ? "  <size=17>(лимит)</size>" : $"  <size=17>(из {sign}{percent.Raw}%)</size>";
                return result;
            }

            AddStat(table, health ? "Здоровье" : name, Format(after, fitted),
                compare ? Format(before, current) : "", after.Applied - before.Applied, sign == "−");
        }
        if (table.Used == 0)
            AddStat(table, compare ? "Бонусы не изменятся" : "У комплекта нет бонусов", "");

        if (!all)
            return;

        // Универсальная защита и сопротивление применяются последовательно, как в CharacterHealth.
        AddReduction("Общее снижение урона от пуль", current.BulletDamageScale, fitted.BulletDamageScale);
        AddReduction("Общее снижение урона от взрывов", current.BlastDamageScale, fitted.BlastDamageScale);

        void AddReduction(string label, float oldScale, float newScale)
        {
            int before = Mathf.RoundToInt((1f - current.ArmorScale * oldScale) * 10000f);
            int after = Mathf.RoundToInt((1f - fitted.ArmorScale * newScale) * 10000f);
            if (before == 0 && after == 0)
                return;
            string Rate(int points) => (points * 0.01f).ToString("0.##", BonusNumberCulture) + "%";
            AddStat(table, label, Rate(after), compare ? Rate(before) : "", after - before);
        }
    }

    // Высоты и отступы задаёт таблица, строки переиспользуются. Максимум — число свойств
    // GearBuffKind и два итоговых снижения, независимо от размера инвентаря.
    const float HeadingHeight = 46f;

    StatTable BuildStatTable(RectTransform parent)
    {
        var header = NewStatRow(parent, true);
        return new StatTable { Header = header, Scroll = BuildScroll(parent) };
    }

    static UI.ScrollRect BuildScroll(RectTransform parent)
    {
        var scrollRect = StatRect("Rows", parent, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        var scroll = scrollRect.gameObject.AddComponent<UI.ScrollRect>();
        scroll.horizontal = false;
        scroll.movementType = UI.ScrollRect.MovementType.Clamped;
        scroll.scrollSensitivity = 40f;
        var viewport = StatRect("Viewport", scrollRect, Vector2.zero, Vector2.one, Vector2.zero, new Vector2(-18f, 0f));
        viewport.gameObject.AddComponent<UI.Image>().color = Color.clear;
        viewport.gameObject.AddComponent<UI.RectMask2D>();
        scroll.viewport = viewport;
        scroll.content = StatRect("Content", viewport, TopLeft, TopRight, Vector2.zero, Vector2.zero);
        scroll.content.pivot = TopLeft;

        var track = StatRect("Scrollbar", scrollRect, Vector2.right, TopRight, new Vector2(-16f, 0f), Vector2.zero);
        track.gameObject.AddComponent<UI.Image>().color = Surface;
        var bar = track.gameObject.AddComponent<UI.Scrollbar>();
        bar.direction = UI.Scrollbar.Direction.BottomToTop;
        bar.navigation = new UI.Navigation { mode = UI.Navigation.Mode.Explicit };
        var area = StatRect("Sliding area", track, Vector2.zero, Vector2.one, Vector2.one * 2f, -Vector2.one * 2f);
        var handle = StatRect("Handle", area, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        var image = handle.gameObject.AddComponent<UI.Image>();
        var colors = bar.colors;
        colors.normalColor = Muted;
        colors.selectedColor = colors.highlightedColor = Aqua;
        bar.colors = colors;
        bar.targetGraphic = image;
        bar.handleRect = handle;
        scroll.verticalScrollbar = bar;
        scroll.verticalScrollbarVisibility = UI.ScrollRect.ScrollbarVisibility.AutoHide;
        return scroll;
    }

    static void BeginTable(StatTable table, string name = "", string current = "", string value = "")
    {
        var header = table.Header;
        bool visible = name.Length > 0;
        header.Rect.gameObject.SetActive(visible);
        header.Label.text = name;
        header.Current.text = current;
        header.Value.text = value;
        header.Value.color = Aqua;
        ((RectTransform)table.Scroll.transform).offsetMax = Vector2.down * (visible ? HeadingHeight : 0f);
        table.Height = 0f;
        table.Used = 0;
    }

    void EndTable(StatTable table)
    {
        for (int i = table.Used; i < table.Rows.Count; i++)
            table.Rows[i].Rect.gameObject.SetActive(false);
        table.Scroll.StopMovement();
        var content = table.Scroll.content;
        if (table == comparison)
        {
            // Размер окна может поменяться, пока панель скрыта. Шесть строк точно
            // заполняют видимую часть даже до первого пересчёта Canvas.
            const int visible = 6;
            float count = Mathf.Max(visible, table.Used);
            content.anchorMin = new Vector2(0f, 1f - count / visible);
            content.sizeDelta = Vector2.zero;
            for (int i = 0; i < table.Used; i++)
            {
                var row = table.Rows[i].Rect;
                row.anchorMin = new Vector2(0f, 1f - (i + 1) / count);
                row.anchorMax = new Vector2(1f, 1f - i / count);
                row.offsetMin = row.offsetMax = Vector2.zero;
            }
            ComparisonBar.gameObject.SetActive(table.Used > visible);
        }
        else
            content.sizeDelta = Vector2.up * table.Height;
        content.anchoredPosition = Vector2.zero;
    }

    void AddStat(StatTable table, string name, string value, string current = "", int delta = 0, bool reduction = false,
        bool wideValues = false)
    {
        int index = table.Used++;
        if (index == table.Rows.Count)
            table.Rows.Add(NewStatRow(table.Scroll.content, false));
        var row = table.Rows[index];
        row.Rect.gameObject.SetActive(true);
        if (table != comparison)
        {
            row.Rect.anchoredPosition = Vector2.down * table.Height;
            row.Rect.sizeDelta = Vector2.up * 43f;
            table.Height += 43f;
        }
        row.Label.text = name;
        row.Current.text = current;
        row.Arrow.text = current.Length > 0 && delta != 0 ? "→" : "";
        row.Value.text = delta == 0 ? value : ((delta > 0) != reduction ? "↑  " : "↓  ") + value;
        row.Value.color = delta == 0 ? Ink : delta > 0 ? Good : Bad;
        // В списке риска справа — полные названия вещей, в подсказке слева — весь текст.
        float split = table == comparison ? 0.75f : 0.48f;
        if (value.Length == 0)
            split = 1f;
        else if (current.Length != 0)
            split = 0.5f;
        if (wideValues)
            split = current.Length == 0 ? 0.5f : 0.33f;
        row.Label.rectTransform.anchorMax = new Vector2(split, 1f);
        row.Current.rectTransform.anchorMin = new Vector2(wideValues ? 0.33f : 0.5f, 0f);
        row.Current.rectTransform.anchorMax = new Vector2(wideValues ? 0.66f : 0.69f, 1f);
        row.Value.rectTransform.anchorMin = new Vector2(current.Length == 0 ? split : wideValues ? 0.67f : 0.75f, 0f);
    }

    StatRow NewStatRow(RectTransform parent, bool heading)
    {
        var row = StatRect(heading ? "Columns" : "Stat", parent, TopLeft, TopRight,
            Vector2.down * HeadingHeight, Vector2.left * (heading ? 18f : 0f));
        row.pivot = TopLeft;
        var background = row.gameObject.AddComponent<UI.Image>();
        background.raycastTarget = false;
        background.color = heading ? Surface : row.GetSiblingIndex() % 2 == 0 ? Color.clear : new Color(0.6f, 0.8f, 1f, 0.035f);
        UI.Text Cell(string name, float left, float right, Color color, TextAnchor align, int padding = 0)
        {
            var t = PrepText(name, row, TopLeft, Vector2.zero, Vector2.zero, "", heading ? 22 : 24, color, align);
            t.rectTransform.anchorMin = new Vector2(left, 0f);
            t.rectTransform.anchorMax = new Vector2(right, 1f);
            t.rectTransform.offsetMin = Vector2.right * (align == TextAnchor.MiddleLeft ? padding : 0);
            t.rectTransform.offsetMax = Vector2.left * (align == TextAnchor.MiddleRight ? padding : 0);
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            if (name == "Label")
                t.lineSpacing = 0.9f;
            t.resizeTextForBestFit = true;
            t.resizeTextMinSize = 16;
            t.resizeTextMaxSize = t.fontSize;
            if (heading || name == "Value")
                t.fontStyle = FontStyle.Bold;
            return t;
        }
        return new StatRow
        {
            Rect = row,
            Label = Cell("Label", 0f, 0.5f, Ink, TextAnchor.MiddleLeft, 16),
            Current = Cell("Current", 0.5f, 0.69f, Muted, TextAnchor.MiddleRight),
            Arrow = Cell("Arrow", 0.69f, 0.75f, Muted, TextAnchor.MiddleCenter),
            Value = Cell("Value", 0.75f, 1f, Ink, TextAnchor.MiddleRight, 8)
        };
    }

    static RectTransform StatRect(string name, RectTransform parent, Vector2 min, Vector2 max, Vector2 minOffset, Vector2 maxOffset)
    {
        var rect = PrepRect(name, parent, min, Vector2.zero, Vector2.zero);
        rect.anchorMax = max;
        rect.offsetMin = minOffset;
        rect.offsetMax = maxOffset;
        return rect;
    }

    RectTransform dialogLayer, dialogPanel, dialogBody, dialogPair;
    const float PairHeight = 162f;
    const float BodyTop = 116f;
    const float BodyBottom = 24f;
    ComparisonItem currentItem, candidateItem;
    UI.RawImage emptyComparisonIcon;
    UI.Text dialogTitle, dialogNote, dialogQuality, dialogNotice;
    UI.Image dialogIcon, dialogQualityFrame;
    UI.Button dialogClose, detailBack, equipButton;
    UI.Text equipCaption;
    GearPiece detailChoice;
    GameObject dialogOrigin;
    bool DialogOpen => dialogLayer && dialogLayer.gameObject.activeSelf;

    void ShowDetails(GearPiece piece)
    {
        if (!CanChangeGear || Gear.Slot(piece.kind) != slot)
            return;
        cardScroll.StopMovement();
        InspectCard(piece);
        BeginDialog(Gear.Name(piece.kind));
        detailChoice = piece;
        dialogIcon.gameObject.SetActive(true);
        dialogIcon.sprite = Icon(piece.kind, piece.quality);
        dialogQuality.text = $"{Gear.QualityName(piece.quality)}  ·  {Gear.SetName(Gear.Set(piece.kind))}";
        dialogQualityFrame.color = dialogQuality.color = Gear.QualityColor(piece.quality);
        SetLossNotice(dialogNotice, piece);
        dialogTable.Height = 138f;
        Paragraph(Gear.About(piece.kind));
        ListProperties(dialogTable, piece);
        var action = !piece.worn ? equipButton : Profile.CanTakeOff(slot) ? takeOffButton : null;
        equipCaption.text = slot == GearSlot.Weapon ? "Взять в руки" : "Надеть";
        detailBack.gameObject.SetActive(true);
        StretchIn((RectTransform)detailBack.transform, 0, 0, action ? 0 : 1, 0,
            22, BodyBottom, action ? 270 : -22, BodyBottom + ActionHeight);
        if (action)
            action.gameObject.SetActive(true);
        dialogBody.offsetMin = new Vector2(22, BodyBottom + ActionHeight + ActionInset);
        PresentDialog(action);
    }

    void ApplyDetail(bool remove)
    {
        var piece = detailChoice;
        if (!DialogOpen || piece == null || piece.worn != remove || Gear.Slot(piece.kind) != slot)
            return;
        HideDialog();
        SelectCard(piece);
    }

    void ShowBonuses()
    {
        if (!OwnGearPage || DialogOpen)
            return;
        BeginDialog("Бонусы комплекта", "Показатель", "", "Значение");
        ListBonuses(dialogTable, null, all: true);
        PresentDialog();
    }

    sealed class ComparisonItem
    {
        public UI.Image Icon, Frame;
        public UI.Text Status, Name, Stats;
    }

    ComparisonItem BuildComparisonItem(float anchor, Color color)
    {
        var root = Plate("Comparison item", dialogPair, Surface, true);
        StretchIn(root, anchor, 0, anchor + 0.5f, 1, anchor == 0 ? 0 : 24, 16, anchor == 0 ? -24 : 0, 0);
        var tile = Plate("Icon", root, Panel, true);
        StretchIn(tile, 0, 0.5f, 0, 0.5f, 14, -49, 112, 49);
        var icon = Plate("Item", tile, Color.white).GetComponent<UI.Image>();
        StretchIn(icon.rectTransform, 0, 0, 1, 1, 5, 5, -5, -5);
        icon.preserveAspect = true;
        UI.Text Line(string name, int size, Color ink, float top, float bottom, bool bold)
        {
            var text = LabelUI(name, root, "", size, ink, bold);
            StretchIn(text.rectTransform, 0, 1, 1, 1, 126, -bottom, -10, -top);
            return text;
        }
        return new ComparisonItem
        {
            Icon = icon,
            Frame = GearTileLayout.QualityFrame(tile, Outline),
            Status = Line("Status", 20, color, 7, 33, true),
            Name = Line("Name", 23, Ink, 34, 87, true),
            Stats = Line("Stats", 20, Muted, 88, 138, false)
        };
    }

    void ShowComparisonItem(ComparisonItem view, GearPiece piece, GearPiece other, string status)
    {
        view.Status.text = status;
        view.Icon.enabled = view.Frame.enabled = piece != null;
        view.Name.text = piece == null ? "Слот пуст" : Gear.Name(piece.kind);
        view.Stats.text = piece == null ? "" : GearCardView.ComparisonSummary(piece, other);
        if (piece == null)
            return;
        view.Icon.sprite = Icon(piece.kind, piece.quality);
        view.Frame.color = Gear.QualityColor(piece.quality);
    }

    void ShowRisk()
    {
        if (DialogOpen || IsPreparing && raidPage == RaidPage.Free)
            return;
        BeginDialog("Если не эвакуироваться");
        if (!System.Array.Exists(equipped, p => p != null && !Gear.IsFree(p)))
        {
            Paragraph("Ты не потеряешь ничего из надетого снаряжения.");
            PresentDialog();
            return;
        }
        int chance = SavePercent();
        string text = chance == 0 ? "Ты потеряешь вещи из списка."
            : $"Шанс потери — {100 - chance}% для каждой вещи из списка. Потеря одной вещи не влияет на остальные.";
        Paragraph(text + "\nСерые вещи базового набора нельзя потерять.");
        foreach (var piece in equipped)
            if (piece != null && !Gear.IsFree(piece))
                AddStat(dialogTable, Gear.SlotName(Gear.Slot(piece.kind)), Gear.Name(piece.kind));
        PresentDialog();
    }

    void BeginDialog(string title, string name = "", string current = "", string value = "")
    {
        hoveredCard = null;
        if (!dialogLayer)
            BuildDialog();

        dialogOrigin = EventSystem.current.currentSelectedGameObject;
        group.interactable = false;
        dialogLayer.gameObject.SetActive(true);
        dialogLayer.SetAsLastSibling();
        dialogTitle.text = title;
        dialogPair.gameObject.SetActive(false);
        if (comparisonMenu != null)
            comparisonMenu.gameObject.SetActive(false);
        dialogBody.offsetMin = new Vector2(22f, BodyBottom);
        dialogBody.offsetMax = new Vector2(-14f, -BodyTop);
        dialogIcon.gameObject.SetActive(false);
        dialogNote.text = "";
        dialogPanel.sizeDelta = new Vector2(Mathf.Min(840f, window.rect.width - 72f), window.rect.height - 72f);
        BeginTable(dialogTable, name, current, value);
    }

    void Paragraph(string text)
    {
        var rect = dialogNote.rectTransform;
        rect.anchoredPosition = new Vector2(12f, -dialogTable.Height);
        dialogNote.text = text;
        rect.sizeDelta = new Vector2(-24f, Mathf.Ceil(dialogNote.preferredHeight));
        dialogTable.Height += rect.sizeDelta.y + 24f;
    }

    void PresentDialog(UI.Button action = null)
    {
        EndTable(dialogTable);
        float height = dialogTable.Height + (dialogTable.Header.Rect.gameObject.activeSelf ? HeadingHeight : 0f);
        float totalHeight = height + BodyTop + dialogBody.offsetMin.y;
        dialogPanel.sizeDelta = new Vector2(dialogPanel.sizeDelta.x, Mathf.Min(totalHeight, window.rect.height - 72f));
        var bar = dialogTable.Scroll.verticalScrollbar;
        bool overflow = totalHeight > window.rect.height - 72f;
        var back = detailChoice != null ? detailBack : null;
        Link(dialogClose, null, null, null, overflow ? bar : back);
        Link(bar, dialogClose, dialogClose, dialogClose, back);
        if (back)
        {
            UI.Selectable up = overflow ? bar : dialogClose;
            Link(back, null, action, up, null);
            if (action)
                Link(action, back, null, up, null);
        }
        EventSystem.current.SetSelectedGameObject(dialogClose.gameObject);
    }

    void HideDialog()
    {
        if (!DialogOpen)
            return;
        comparisonChoice = null;
        detailChoice = null;
        dialogLayer.gameObject.SetActive(false);
        detailBack.gameObject.SetActive(false);
        equipButton.gameObject.SetActive(false);
        takeOffButton.gameObject.SetActive(false);
        group.interactable = isOpen;
        if (isOpen)
        {
            var origin = dialogOrigin && dialogOrigin.activeInHierarchy ? dialogOrigin : slots[(int)slot].Button.gameObject;
            EventSystem.current.SetSelectedGameObject(origin);
        }
        else
            EventSystem.current.SetSelectedGameObject(null);
        dialogOrigin = null;
    }

    void BuildDialog()
    {
        dialogLayer = StatRect("Equipment dialog", window, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        // Отключаем навигацию основного окна, но оставляем доступными сам диалог и его скролл.
        dialogLayer.gameObject.AddComponent<CanvasGroup>().ignoreParentGroups = true;
        var shade = StatRect("Dismiss", dialogLayer, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        shade.gameObject.AddComponent<UI.Image>().color = new Color32(3, 16, 22, 199);
        var dismiss = shade.gameObject.AddComponent<UI.Button>();
        dismiss.transition = UI.Selectable.Transition.None;
        dismiss.navigation = new UI.Navigation { mode = UI.Navigation.Mode.None };
        dismiss.onClick.AddListener(HideDialog);

        // В диалоге за строками сводки не должны просвечивать другие цифры.
        dialogPanel = Plate("Dialog", dialogLayer, new Color32(13, 29, 38, 255), true);
        dialogPanel.anchorMin = dialogPanel.anchorMax = dialogPanel.pivot = Vector2.one * 0.5f;
        dialogPanel.GetComponent<UI.Image>().raycastTarget = true;
        var frame = Plate("Frame", dialogPanel, Border, true);
        frame.GetComponent<UI.Image>().sprite = Outline;
        StretchIn(frame, 0, 0, 1, 1, 0, 0, 0, 0);
        dialogTitle = PrepText("Title", dialogPanel, TopLeft, new Vector2(32f, -12f), new Vector2(-132f, 68f),
            "", 33, Ink);
        dialogTitle.rectTransform.anchorMax = TopRight;
        dialogTitle.resizeTextForBestFit = true;
        dialogTitle.resizeTextMinSize = 21;
        dialogTitle.resizeTextMaxSize = 33;
        dialogTitle.fontStyle = FontStyle.Bold;
        dialogClose = MakeButton("Close dialog", dialogPanel, "", HideDialog);
        StretchIn((RectTransform)dialogClose.transform, 1, 1, 1, 1, -78f, -75f, -20f, -17f);
        Glyph((RectTransform)dialogClose.transform, EquipmentGlyph.Kind.Close, Ink, Vector2.zero, 31f);
        var divider = StatRect("Divider", dialogPanel, TopLeft, TopRight, Vector2.down * 94f, Vector2.down * 92f);
        divider.gameObject.AddComponent<UI.Image>().color = Surface;
        dialogPair = StatRect("Compared items", dialogPanel, TopLeft, TopRight,
            new Vector2(22f, -BodyTop - PairHeight), new Vector2(-22f, -BodyTop));
        currentItem = BuildComparisonItem(0f, Muted);
        emptyComparisonIcon = GearSlotView.CreateEmptyIcon(currentItem.Icon.transform.parent, emptySlotAtlas);
        candidateItem = BuildComparisonItem(0.5f, Aqua);
        var arrow = LabelUI("Swap", dialogPair, "→", 32, Muted, true);
        arrow.alignment = TextAnchor.MiddleCenter;
        StretchIn(arrow.rectTransform, 0.5f, 0, 0.5f, 1, -24, 16, 24, 0);
        dialogBody = StatRect("Body", dialogPanel, Vector2.zero, Vector2.one,
            new Vector2(22f, BodyBottom), new Vector2(-14f, -BodyTop));
        dialogTable = BuildStatTable(dialogBody);
        var content = dialogTable.Scroll.content;
        dialogIcon = PrepRect("Item", content, TopLeft, new Vector2(12f, 0f),
            new Vector2(116f, 116f)).gameObject.AddComponent<UI.Image>();
        dialogIcon.preserveAspect = true;
        dialogIcon.raycastTarget = false;
        dialogQualityFrame = GearTileLayout.QualityFrame(dialogIcon.rectTransform, Outline);
        dialogQuality = PrepText("Quality", dialogIcon.rectTransform, TopLeft, new Vector2(140f, -6f),
            new Vector2(568f, 54f), "", 26, Ink);
        dialogQuality.fontStyle = FontStyle.Bold;
        dialogNotice = PrepText("Risk", dialogIcon.rectTransform, TopLeft, new Vector2(140f, -60f),
            new Vector2(568f, 40f), "", 24, Ink);
        dialogNote = PrepText("Description", content, TopLeft, Vector2.zero, new Vector2(-24f, 0f), "", 25, Ink);
        dialogNote.rectTransform.anchorMax = TopRight;
        detailBack = MakeButton("Back to gear", dialogPanel, "Назад", HideDialog);
        detailBack.gameObject.SetActive(false);
        equipButton = MakeButton("Equip button", dialogPanel, "", () => ApplyDetail(false), 26, true);
        equipCaption = equipButton.GetComponentInChildren<UI.Text>(true);
        equipButton.gameObject.SetActive(false);
        takeOffButton.transform.SetParent(dialogPanel, false);
        StyleButton(takeOffButton, "Снять", 26);
        takeOffButton.onClick.AddListener(() => ApplyDetail(true));
        StretchIn((RectTransform)equipButton.transform, 0, 0, 1, 0, 286, BodyBottom, -22, BodyBottom + ActionHeight);
        StretchIn((RectTransform)takeOffButton.transform, 0, 0, 1, 0, 286, BodyBottom, -22, BodyBottom + ActionHeight);
    }
}
