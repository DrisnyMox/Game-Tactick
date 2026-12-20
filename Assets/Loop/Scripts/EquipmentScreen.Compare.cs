using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public partial class EquipmentScreen
{
    // Список использует уже отсортированные группы инвентаря. Надетая вещь закреплена справа.
    const float MenuWidth = 1360f, DividerX = 494f, ChoiceStride = 182f;
    const int ChoicePoolSize = 7; // Четыре видимые строки, частичная и запас для навигации.
    readonly GearCardView[] choiceCards = new GearCardView[ChoicePoolSize];
    RectTransform comparisonMenu;
    ScrollRect choiceScroll;
    Button applyChoice, cancelChoice;
    Text choiceTitle, applyCaption;
    GearPiece comparisonChoice;
    int wornVariant, firstChoice;
    int ChoiceCount => variants.Count - (wornVariant >= 0 ? 1 : 0);

    void BuildComparisonMenu()
    {
        comparisonMenu = StatRect("Comparison menu", dialogPanel, Vector2.zero, Vector2.one,
            Vector2.zero, Vector2.zero);
        var divider = Plate("Divider", comparisonMenu, Border);
        StretchIn(divider, 0, 0, 0, 1, DividerX, 24, DividerX + 2, -BodyTop);
        choiceTitle = LabelUI("Choose item", comparisonMenu, "", 24, Ink, true);
        PlaceUI(choiceTitle.rectTransform, 24, BodyTop, DividerX - 48, 40);
        var list = StatRect("Choices", comparisonMenu, Vector2.zero, Vector2.up,
            new Vector2(22, 24), new Vector2(DividerX - 12, -168));
        choiceScroll = BuildScroll(list);
        choiceScroll.scrollSensitivity = ChoiceStride;
        choiceScroll.onValueChanged.AddListener(_ => RenderChoices());
        cancelChoice = MakeButton("Back", comparisonMenu, "Назад", HideDialog);
        applyChoice = MakeButton("Apply choice", comparisonMenu, "", EquipComparisonChoice, 26, true);
        applyCaption = applyChoice.GetComponentInChildren<Text>(true);
        StretchIn((RectTransform)cancelChoice.transform, 0, 0, 0, 0, DividerX + 22, 24, DividerX + 270, 92);
        StretchIn((RectTransform)applyChoice.transform, 0, 0, 1, 0, DividerX + 286, 24, -22, 92);
    }

    void ShowComparison()
    {
        if (!CanChangeGear || !compareButton.interactable)
            return;
        wornVariant = variants.FindIndex(v => v.piece.worn);
        if (ChoiceCount == 0)
            return;
        cardScroll.StopMovement();
        BeginDialog("Сравнение · " + Gear.SlotName(slot));
        if (!comparisonMenu)
            BuildComparisonMenu();
        comparisonMenu.gameObject.SetActive(true);
        int visible = ChoiceCount > 3 ? 4 : 3;
        dialogPanel.sizeDelta = new Vector2(MenuWidth, 180f + visible * ChoiceStride);
        StretchIn(dialogPair, 0, 1, 1, 1, DividerX + 22, -BodyTop - PairHeight, -22, -BodyTop);
        dialogPair.gameObject.SetActive(true);
        dialogBody.offsetMin = new Vector2(DividerX + 22, 108);
        dialogBody.offsetMax = new Vector2(-14, -BodyTop - PairHeight);
        emptyComparisonIcon.uvRect = GearSlotView.EmptySlotRect(slot);
        emptyComparisonIcon.enabled = equipped[(int)slot] == null;
        choiceTitle.text = $"Выбери для сравнения  ·  {ChoiceCount}";
        applyCaption.text = slot == GearSlot.Weapon ? "Взять в руки" : "Надеть";
        choiceScroll.StopMovement();
        choiceScroll.content.sizeDelta = new Vector2(0, ChoiceCount * ChoiceStride - 12);
        choiceScroll.content.anchoredPosition = Vector2.zero;
        firstChoice = -1;
        RenderChoices();
        ChooseForComparison(choiceCards[0].Piece);
        EventSystem.current.SetSelectedGameObject(choiceCards[0].Button.gameObject);
    }

    void RenderChoices()
    {
        if (!DialogOpen || !comparisonMenu.gameObject.activeSelf)
            return;
        int first = Mathf.Clamp(Mathf.FloorToInt(choiceScroll.content.anchoredPosition.y / ChoiceStride) - 1,
            0, Mathf.Max(0, ChoiceCount - ChoicePoolSize));
        if (first == firstChoice)
            return;
        firstChoice = first;
        int count = Mathf.Min(ChoiceCount, ChoicePoolSize);
        for (int i = 0; i < count; i++)
        {
            int index = first + i;
            int cell = index % ChoicePoolSize;
            if (choiceCards[cell] == null)
            {
                var card = Instantiate(cardTemplate, choiceScroll.content);
                choiceCards[cell] = card;
                // Только подтверждение меняет выбор. Наведение и фокус не меняют сравнение.
                card.Button.onClick.AddListener(() => ChooseForComparison(card.Piece));
                card.InspectRequested += RevealFocusedChoice;
            }
            var view = choiceCards[cell];
            var (piece, copies) = variants[wornVariant >= 0 && index >= wornVariant ? index + 1 : index];
            float top = index * ChoiceStride;
            StretchIn((RectTransform)view.transform, 0, 1, 1, 1, 0, -top - ChoiceStride + 12, 0, -top);
            view.Show(piece, copies, Icon(piece.kind, piece.quality));
            view.SetSelected(piece == comparisonChoice);
            view.gameObject.SetActive(true);
        }
        for (int i = count; i < choiceCards.Length; i++)
            if (choiceCards[i] != null)
                choiceCards[i].gameObject.SetActive(false);
        LinkChoices();
    }

    void RevealFocusedChoice(GearCardView card, PointerEventData pointer)
    {
        if (pointer != null)
            return;
        float top = -((RectTransform)card.transform).offsetMax.y;
        float min = Mathf.Max(0, top + ChoiceStride - 12 - choiceScroll.viewport.rect.height);
        choiceScroll.StopMovement();
        choiceScroll.content.anchoredPosition = Vector2.up * Mathf.Clamp(choiceScroll.content.anchoredPosition.y, min, top);
        RenderChoices();
    }

    void ChooseForComparison(GearPiece piece)
    {
        if (!DialogOpen || !comparisonMenu.gameObject.activeSelf || piece == comparisonChoice)
            return;
        comparisonChoice = piece;
        foreach (var card in choiceCards)
            if (card != null)
                card.SetSelected(card.Piece == piece);
        var current = equipped[(int)slot];
        ShowComparisonItem(currentItem, current, piece,
            current == null ? Gear.SlotName(slot) : GearStatDisplay.EquippedLabel(current.kind));
        ShowComparisonItem(candidateItem, piece, current, "Выбрано для сравнения");
        BeginTable(dialogTable, "Показатель", CurrentLoadout, ComparisonAction);
        ListBonuses(dialogTable, piece, all: true);
        EndTable(dialogTable);
        LinkChoices();
    }

    void LinkChoices()
    {
        Button At(int index) => choiceCards[index % ChoicePoolSize].Button;
        int end = Mathf.Min(firstChoice + ChoicePoolSize, ChoiceCount);
        var bar = dialogTable.Scroll.verticalScrollbar;
        bool overflow = dialogTable.Height + HeadingHeight > dialogBody.rect.height;
        Selectable right = overflow ? bar : applyChoice;
        var entry = At(firstChoice);
        for (int i = firstChoice; i < end; i++)
        {
            var card = choiceCards[i % ChoicePoolSize];
            if (card.Piece == comparisonChoice)
                entry = card.Button;
            Link(card.Button, null, right, i == firstChoice ? dialogClose : At(i - 1),
                i == end - 1 ? cancelChoice : At(i + 1));
        }
        Link(dialogClose, entry, null, null, right);
        Link(bar, entry, null, dialogClose, applyChoice);
        Link(cancelChoice, entry, applyChoice, entry, null);
        Link(applyChoice, cancelChoice, null, overflow ? bar : dialogClose, null);
    }

    void EquipComparisonChoice()
    {
        var piece = comparisonChoice;
        if (!DialogOpen || piece == null || piece.worn)
            return;
        HideDialog();
        SelectCard(piece);
        LayoutVariants();
        EventSystem.current.SetSelectedGameObject(slots[(int)slot].Button.gameObject);
    }
}
