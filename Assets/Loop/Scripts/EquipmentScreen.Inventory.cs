using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public partial class EquipmentScreen
{
    enum SortMode { Quality, Worn, Name }

    static readonly string[] SlotTitles = { "ШЛЕМЫ", "НАГРУДНИКИ", "ПЕРЧАТКИ", "ШТАНЫ", "БОТИНКИ", "ОРУЖИЕ" };
    static readonly string[] SortNames = { "По качеству", "Сначала надетое", "По названию" };
    const int CardColumns = 2;
    const int VisibleRows = 2;
    SortMode sort;
    readonly List<GearCardView> cards = new();
    readonly List<GearPiece> slotPieces = new();
    readonly List<(GearPiece piece, int count)> variants = new();
    ScrollRect cardScroll;
    GearCardView hoveredCard;
    PointerEventData hoverPointer;
    Navigation[] originalSlotNavigation;
    float cardHeight, cardSpacing;
    int renderedFirst = -1, renderedCount;

    void SetupCardLayout()
    {
        cardScroll = cardTemplate.GetComponentInParent<ScrollRect>(true);
        cardScroll.content.GetComponent<VerticalLayoutGroup>().enabled = false;
        cardScroll.content.GetComponent<ContentSizeFitter>().enabled = false;
        cardScroll.onValueChanged.AddListener(_ => RenderCards());
        originalSlotNavigation = new Navigation[slots.Length];
        for (int i = 0; i < slots.Length; i++)
            originalSlotNavigation[i] = slots[i].Button.navigation;

        var track = PrepRect("Scroll track", (RectTransform)cardScroll.transform, TopRight, Vector2.zero, Vector2.zero);
        track.anchorMin = Vector2.right;
        track.offsetMin = new Vector2(-11f, 0f);
        track.offsetMax = Vector2.zero;
        track.gameObject.AddComponent<Image>().color = Panel;
        var bar = track.gameObject.AddComponent<Scrollbar>();
        bar.direction = Scrollbar.Direction.BottomToTop;
        bar.navigation = new Navigation { mode = Navigation.Mode.None };
        var handle = PrepRect("Handle", track, TopLeft, Vector2.zero, Vector2.zero);
        handle.pivot = Vector2.one * 0.5f;
        bar.targetGraphic = handle.gameObject.AddComponent<Image>();
        bar.targetGraphic.color = Muted;
        bar.handleRect = handle;
        cardScroll.verticalScrollbar = bar;
        cardScroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
    }

    void CycleSort()
    {
        hoveredCard = null;
        sort = (SortMode)(((int)sort + 1) % SortNames.Length);
        sortCaption.text = SortNames[(int)sort];
        SortAndPosition();
    }

    void InspectView(GearCardView view, PointerEventData pointer)
    {
        if (!CanChangeGear || !view.isActiveAndEnabled)
            return;
        hoveredCard = pointer != null ? view : null;
        hoverPointer = pointer;
        InspectCard(view.Piece);
    }

    void LeaveView(GearCardView view)
    {
        if (hoveredCard == view)
            hoveredCard = null;
    }

    // При надевании меняется только признак worn. Карточки и группы остаются теми же.
    void RefreshEquippedCards()
    {
        UpdateCompareButton();
        if (sort == SortMode.Worn)
            SortAndPosition();
        else
        {
            cardScroll.StopMovement();
            foreach (var card in cards)
                if (card.gameObject.activeSelf)
                {
                    card.RefreshWorn();
                    card.SetSelected(card.Piece == selected);
                }
        }
    }

    // Для объединения карточек должны совпасть модель, цвет и все значения баффов.
    static int CompareVariants(GearPiece a, GearPiece b)
    {
        int comparison = ((int)a.kind).CompareTo((int)b.kind);
        if (comparison != 0)
            return comparison;
        comparison = ((int)b.quality).CompareTo((int)a.quality);
        if (comparison != 0)
            return comparison;

        int count = a.buffs?.Length ?? 0;
        comparison = count.CompareTo(b.buffs?.Length ?? 0);
        if (comparison != 0)
            return comparison;
        for (int i = 0; i < count; i++)
        {
            comparison = ((int)a.buffs[i].kind).CompareTo((int)b.buffs[i].kind);
            if (comparison != 0)
                return comparison;
            comparison = a.buffs[i].percent.CompareTo(b.buffs[i].percent);
            if (comparison != 0)
                return comparison;
        }
        return 0;
    }

    void RebuildVariants()
    {
        slotPieces.Clear();
        foreach (var piece in Profile.Current.gear)
            if (Gear.Slot(piece.kind) == slot)
                slotPieces.Add(piece);
        slotPieces.Sort(CompareVariants);

        variants.Clear();
        for (int i = 0; i < slotPieces.Count;)
        {
            int first = i;
            var piece = slotPieces[i++];
            while (i < slotPieces.Count && CompareVariants(piece, slotPieces[i]) == 0)
            {
                if (slotPieces[i].worn)
                    piece = slotPieces[i];
                i++;
            }
            if (selected == null || CompareVariants(selected, piece) == 0)
                selected = piece;
            variants.Add((piece, i - first));
        }

        listTitle.text = SlotTitles[(int)slot];
        listCount.text = variants.Count.ToString();
        float offset = Mathf.Ceil(listTitle.preferredWidth) + 33f;
        StretchIn(listCount.rectTransform, 0, 0, 1, 1, offset, 0, -280, 0);
        UpdateCompareButton();
        sortButton.interactable = variants.Count > 1;
        emptyNote.SetActive(variants.Count == 0);
        SortAndPosition();
    }

    void UpdateCompareButton()
    {
        bool available = variants.Count > (equipped[(int)slot] == null ? 0 : 1);
        compareButton.interactable = available;
        compareButton.gameObject.SetActive(available);
    }

    int CompareRows((GearPiece piece, int count) a, (GearPiece piece, int count) b)
    {
        int order = sort switch
        {
            SortMode.Worn => b.piece.worn.CompareTo(a.piece.worn),
            SortMode.Name => string.Compare(Gear.Name(a.piece.kind), Gear.Name(b.piece.kind), System.StringComparison.CurrentCultureIgnoreCase),
            _ => ((int)b.piece.quality).CompareTo((int)a.piece.quality)
        };
        return order != 0 ? order : CompareVariants(a.piece, b.piece);
    }

    void SortAndPosition()
    {
        variants.Sort(CompareRows);
        LayoutVariants();
    }

    void LayoutVariants()
    {
        if (!OwnGearPage)
            return;
        var viewport = cardScroll.viewport;
        int rows = (variants.Count + CardColumns - 1) / CardColumns;
        viewport.offsetMax = new Vector2(rows > VisibleRows ? -20f : 0f, 0f);
        float stride = cardHeight + cardSpacing;
        var content = cardScroll.content;
        float height = Mathf.Max(0f, rows * stride - cardSpacing);
        content.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, height);
        cardScroll.StopMovement();
        int index = variants.FindIndex(v => v.piece == selected);
        int selectedRow = Mathf.Max(0, index) / CardColumns;
        float y = (selectedRow / VisibleRows) * stride * VisibleRows;
        content.anchoredPosition = Vector2.up * Mathf.Clamp(y, 0f, Mathf.Max(0f, height - viewport.rect.height));
        renderedFirst = -1;
        RenderCards();
    }

    // В ScrollRect остаётся высота всего списка, а GameObject нужны только для видимых строк.
    void RenderCards()
    {
        float stride = cardHeight + cardSpacing;
        // Пул всегда начинается с левой колонки. По строке запаса с каждой стороны
        // позволяют прокручивать сетку и переводить фокус за границу видимой области.
        int firstRow = Mathf.Max(0, Mathf.FloorToInt(cardScroll.content.anchoredPosition.y / stride) - 1);
        int first = Mathf.Min(firstRow * CardColumns, variants.Count);
        int shown = Mathf.Min((VisibleRows + 3) * CardColumns, variants.Count - first);
        if (renderedFirst == first && renderedCount == shown)
            return;
        var events = EventSystem.current;
        var focused = events != null ? events.currentSelectedGameObject : null;
        var focusedCard = focused != null ? focused.GetComponentInParent<GearCardView>() : null;
        bool onDetails = focusedCard != null && focused != focusedCard.gameObject;
        var focusedPiece = focusedCard != null ? focusedCard.Piece : null;
        GameObject reboundFocus = null;
        renderedFirst = first;
        renderedCount = shown;

        for (int i = 0; i < shown; i++)
        {
            if (i == cards.Count)
            {
                var card = Instantiate(cardTemplate, cardScroll.content);
                card.Button.onClick.AddListener(() => SelectCard(card.Piece));
                card.DetailsButton = MakeButton("Card details", (RectTransform)card.transform,
                    "Подробнее", () => ShowDetails(card.Piece), 22);
                card.InspectRequested += InspectView;
                card.PointerLeft += LeaveView;
                card.MoveRequested += MoveCardFocus;
                cards.Add(card);
            }

            int index = first + i;
            int row = index / CardColumns;
            int column = index % CardColumns;
            var (piece, count) = variants[index];
            var view = cards[i];
            var viewRect = (RectTransform)view.transform;
            float top = row * stride;
            viewRect.anchorMin = new Vector2((float)column / CardColumns, 1f);
            viewRect.anchorMax = new Vector2((float)(column + 1) / CardColumns, 1f);
            viewRect.offsetMin = new Vector2(column == 0 ? 0f : cardSpacing * 0.5f, -top - cardHeight);
            viewRect.offsetMax = new Vector2(column == 0 ? -cardSpacing * 0.5f : 0f, -top);
            var up = column == 0 && compareButton.interactable ? compareButton : sortButton;
            Link(view.Button, column == 0 ? slots[(int)slot].Button : cards[i - 1].Button,
                view.DetailsButton, row == 0 && up.interactable ? up : null,
                (row + 1) * CardColumns >= variants.Count ? view.DetailsButton : null);
            Link(view.DetailsButton, view.Button, null, view.Button, undoButton);
            if (column > 0)
            {
                var left = cards[i - 1].DetailsButton;
                var navigation = left.navigation;
                navigation.selectOnRight = view.Button;
                left.navigation = navigation;
            }
            view.Show(piece, count, Icon(piece.kind, piece.quality));
            if (piece == focusedPiece && top + cardHeight > cardScroll.content.anchoredPosition.y &&
                top < cardScroll.content.anchoredPosition.y + cardScroll.viewport.rect.height)
                reboundFocus = (onDetails ? view.DetailsButton : view.Button).gameObject;
            view.SetSelected(selected == piece);
            view.gameObject.SetActive(true);
        }
        for (int i = shown; i < cards.Count; i++)
            cards[i].gameObject.SetActive(false);

        int firstVisible = Mathf.CeilToInt(cardScroll.content.anchoredPosition.y / stride);
        var entry = shown > 0 ? cards[Mathf.Clamp(firstVisible * CardColumns - first, 0, shown - 1)].Button : fullBodyButton;
        UpdateSlotNavigation(entry);
        UpdateActionNavigation(entry);
        if (focusedCard != null && cards.Contains(focusedCard))
            events.SetSelectedGameObject(reboundFocus != null ? reboundFocus : slots[(int)slot].Button.gameObject);

        // ScrollRect может подставить другую вещь под неподвижный курсор в тот же GameObject.
        // В этом случае EventSystem не пришлёт повторный PointerEnter.
        if (hoveredCard != null && hoveredCard.isActiveAndEnabled &&
            RectTransformUtility.RectangleContainsScreenPoint((RectTransform)hoveredCard.transform,
                hoverPointer.position, hoverPointer.enterEventCamera))
            InspectCard(hoveredCard.Piece);
    }

    void UpdateSlotNavigation(Selectable entry)
    {
        for (int i = 0; i < slots.Length; i++)
        {
            slots[i].Button.navigation = OwnGearPage ? new Navigation
            {
                mode = Navigation.Mode.Explicit,
                selectOnUp = i == 0 ? closeButton : slots[i - 1].Button,
                selectOnDown = i == slots.Length - 1 ? riskButton : slots[i + 1].Button,
                selectOnRight = entry,
            } : originalSlotNavigation[i];
        }
    }

    void MoveCardFocus(GearCardView view, AxisEventData eventData)
    {
        int index = renderedFirst + cards.IndexOf(view);
        int row = index / CardColumns + (eventData.moveDir == MoveDirection.Down ? 1 : -1);
        if (row < 0 || row * CardColumns >= variants.Count)
            return;
        // В последней строке может быть только левая карточка.
        int next = Mathf.Min(row * CardColumns + index % CardColumns, variants.Count - 1);

        var content = cardScroll.content;
        var position = content.anchoredPosition;
        float top = row * (cardHeight + cardSpacing);
        float viewHeight = cardScroll.viewport.rect.height;
        position.y = Mathf.Min(position.y, top);
        position.y = Mathf.Max(position.y, top + cardHeight - viewHeight);
        position.y = Mathf.Clamp(position.y, 0f, Mathf.Max(0f, content.rect.height - viewHeight));
        cardScroll.StopMovement();
        content.anchoredPosition = position;
        RenderCards();
        eventData.selectedObject = cards[next - renderedFirst].Button.gameObject;
        eventData.Use();
    }

}
