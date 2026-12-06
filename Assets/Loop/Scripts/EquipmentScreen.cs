using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

/// <summary>
/// Окно снаряжения на базе (Canvas): I открывает и закрывает, Esc закрывает. Слева слоты с надетым, в середине
/// игрок перед камерой окна (OutfitPreview), справа части для выбранного слота и описание выбранной части с кнопками
/// «Надеть» и «Снять». Надетое сразу видно на игроке (Gear.Dress) и сохраняется в профиле; в вылазку уходит надетое.
/// Пока окно открыто, ввод игрока выключен (LoopGui.SetModal), места базы по E не открываются.
/// Canvas, иконки и связи собирает Tools/Unity/SetupEquipment.cs.
/// </summary>
public partial class EquipmentScreen : MonoBehaviour
{
    [SerializeField] Canvas canvas;
    [SerializeField] CanvasGroup group;
    [Tooltip("Тёмный фон окна на Canvas Screen Space - Camera: его рисует Main Camera, игрок рисуется поверх")]
    [SerializeField] Canvas backdrop;
    [SerializeField] CanvasGroup backdropGroup;
    [SerializeField] RectTransform window;
    [SerializeField] GameObject player;
    [SerializeField] WornGear worn;
    [SerializeField] OutfitPreview preview;
    [Tooltip("По порядку GearSlot")]
    [SerializeField] GearSlotView[] slots;
    [SerializeField] GearCardView cardTemplate;
    [SerializeField] UnityEngine.UI.Text listTitle;
    [SerializeField] UnityEngine.UI.Text listCount;
    [SerializeField] GameObject emptyNote;
    [SerializeField] GameObject details;
    [SerializeField] UnityEngine.UI.Image detailIcon;
    [SerializeField] UnityEngine.UI.Text detailName;
    [SerializeField] UnityEngine.UI.Text detailSet;
    [SerializeField] UnityEngine.UI.Text detailAbout;
    [SerializeField] UnityEngine.UI.Text detailRisk;
    [SerializeField] UnityEngine.UI.Button wearButton;
    [SerializeField] UnityEngine.UI.Text wearLabel;
    [SerializeField] UnityEngine.UI.Button takeOffButton;
    [SerializeField] UnityEngine.UI.Button closeButton;
    [SerializeField] UnityEngine.UI.Button fullBodyButton;
    [SerializeField] UnityEngine.UI.Text riskSummary;
    [Tooltip("Иконки частей: часть GearKind в цвете GearQuality — номер kind * Gear.QualityCount + quality; " +
             "цвета, которых у части не бывает, пустые")]
    [SerializeField] Sprite[] icons;

    static readonly Color SafeColor = new(0.55f, 0.85f, 0.8f);
    static readonly Color RiskColor = new(1f, 0.55f, 0.45f);

    readonly List<GearCardView> cards = new();
    readonly List<GearPiece> slotPieces = new();
    readonly List<(GearPiece piece, int count)> variants = new();
    UnityEngine.UI.ScrollRect cardScroll;
    RectOffset cardPadding;
    UnityEngine.UI.Navigation[] originalSlotNavigation;
    float cardHeight, cardSpacing;
    int renderedFirst = -1, renderedCount;
    bool isOpen;
    int openedFrame;
    Action afterClose;
    GearSlot slot = GearSlot.Chest;
    GearPiece selected;
    Vector2 windowPosition;

    void Awake()
    {
        originalSlotNavigation = new UnityEngine.UI.Navigation[slots.Length];
        for (int i = 0; i < slots.Length; i++)
        {
            var s = (GearSlot)i;
            var button = slots[i].Button;
            originalSlotNavigation[i] = button.navigation;
            button.onClick.AddListener(() =>
            {
                if (IsPreparing && raidPage == RaidPage.Backpack)
                    SelectRaidPage(RaidPage.Own);
                SelectSlot(s);
            });
        }
        wearButton.onClick.AddListener(WearSelected);
        takeOffButton.onClick.AddListener(TakeOff);
        closeButton.onClick.AddListener(Close);
        fullBodyButton.onClick.AddListener(() => preview.Focus(null));
        cardTemplate.gameObject.SetActive(false);
        SetupCardLayout();
        subtitle = window.Find("Subtitle").GetComponent<UnityEngine.UI.Text>();
        BuildBonusSummary();
        windowPosition = window.anchoredPosition;
        canvas.enabled = false;
        backdrop.enabled = false;
    }

    void SetupCardLayout()
    {
        var extra = Vector2.up * 92f;
        var detailsRect = (RectTransform)details.transform;
        detailsRect.sizeDelta += extra;
        detailAbout.rectTransform.sizeDelta += extra;

        cardScroll = cardTemplate.GetComponentInParent<UnityEngine.UI.ScrollRect>(true);
        var scrollRect = (RectTransform)cardScroll.transform;
        scrollRect.offsetMin += extra;
        var layout = cardScroll.content.GetComponent<UnityEngine.UI.VerticalLayoutGroup>();
        cardPadding = layout.padding;
        cardSpacing = layout.spacing;
        cardHeight = ((RectTransform)cardTemplate.transform).rect.height;
        layout.enabled = false;
        cardScroll.content.GetComponent<UnityEngine.UI.ContentSizeFitter>().enabled = false;
        cardScroll.onValueChanged.AddListener(_ => RenderCards());
    }

    void Start()
    {
        Gear.Dress(worn, Profile.Worn());
    }

    void OnDestroy()
    {
        if (canvas.enabled && player != null)
            LoopGui.SetModal(false, player);
    }

    void Update()
    {
        var keyboard = Keyboard.current;
        var gamepad = Gamepad.current;
        bool toggle = keyboard != null && keyboard.iKey.wasPressedThisFrame || gamepad != null && gamepad.selectButton.wasPressedThisFrame;
        bool cancel = keyboard != null && keyboard.escapeKey.wasPressedThisFrame || gamepad != null && gamepad.buttonEast.wasPressedThisFrame;
        if (isOpen)
        {
            if (Time.frameCount != openedFrame &&
                (toggle || cancel))
                Close();
        }
        // Пока камера возвращается за спину, окно ещё модальное: заново оно откроется после возврата
        else if (toggle && !LoopGui.ModalOpen && !SettingsMenu.IsOpen)
            Open();

        if (!canvas.enabled)
            return;
        // Фон темнеет вместе с облётом камеры, окно проявляется во второй половине и чуть поднимается
        float t = preview.Progress;
        backdropGroup.alpha = Mathf.SmoothStep(0f, 1f, t);
        float ui = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.4f, 1f, t));
        group.alpha = ui;
        window.anchoredPosition = windowPosition + Vector2.down * (1f - ui) * 24f;
        if (!isOpen && preview.Returned)
            Finish();
    }

    void Open()
    {
        openedFrame = Time.frameCount;
        isOpen = true;
        group.alpha = 0f;
        group.interactable = true;
        backdropGroup.alpha = 0f;
        canvas.enabled = true;
        backdrop.enabled = true;
        if (!LoopGui.ModalOpen)
            LoopGui.SetModal(true, player);
        preview.Begin();
        SelectSlot(slot);
        // Окно открывается с персонажем во весь рост, к части тела камера едет по нажатию на слот
        preview.Focus(null);
        EventSystem.current.SetSelectedGameObject(slots[(int)slot].Button.gameObject);
    }

    // Камера облетает игрока обратно за спину, окно гаснет; ввод игроку вернётся, когда она встанет на место
    void Close() => Close(returnToMap);

    void Close(Action continuation)
    {
        if (!isOpen)
            return;
        isOpen = false;
        afterClose = continuation;
        group.interactable = false;
        var focused = EventSystem.current.currentSelectedGameObject;
        if (focused != null && focused.transform.IsChildOf(window))
            EventSystem.current.SetSelectedGameObject(null);
        preview.Release();
    }

    void Finish()
    {
        canvas.enabled = false;
        backdrop.enabled = false;
        preview.End();
        showBonusSummary = false;
        if (IsPreparing)
            FinishRaidPreparation();
        var next = afterClose;
        afterClose = null;
        if (next == null)
            LoopGui.SetModal(false, player);
        else
            next();
    }

    void SelectSlot(GearSlot value)
    {
        if (slot != value)
        {
            cardScroll.StopMovement();
            cardScroll.content.anchoredPosition = Vector2.zero;
        }
        showBonusSummary = false;
        slot = value;
        selected = Profile.WornIn(slot);
        preview.Focus(slot);
        Refresh();
    }

    void SelectCard(GearPiece piece)
    {
        selected = piece;
        Refresh();
    }

    void WearSelected()
    {
        if (selected == null || selected.worn)
            return;
        Profile.Wear(selected);
        Gear.Dress(worn, Profile.Worn());
        Refresh();
    }

    void TakeOff()
    {
        Profile.TakeOff(slot);
        Gear.Dress(worn, Profile.Worn());
        Refresh();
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

        float rowsHeight = variants.Count * cardHeight + Mathf.Max(0, variants.Count - 1) * cardSpacing;
        float height = cardPadding.vertical + rowsHeight;
        var content = cardScroll.content;
        content.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, height);
        var position = content.anchoredPosition;
        position.y = Mathf.Clamp(position.y, 0f, Mathf.Max(0f, height - cardScroll.viewport.rect.height));
        content.anchoredPosition = position;
        renderedFirst = -1;
        RenderCards();
    }

    // В ScrollRect остаётся высота всего списка, а GameObject нужны только для видимых строк.
    void RenderCards()
    {
        float stride = cardHeight + cardSpacing;
        int first = Mathf.Clamp(Mathf.FloorToInt((cardScroll.content.anchoredPosition.y - cardPadding.top) / stride) - 1, 0, variants.Count);
        int visible = Mathf.CeilToInt(cardScroll.viewport.rect.height / stride) + 3;
        int shown = Mathf.Min(visible, variants.Count - first);
        if (renderedFirst == first && renderedCount == shown)
            return;
        var events = EventSystem.current;
        var focused = events != null ? events.currentSelectedGameObject : null;
        var focusedCard = focused != null ? focused.GetComponent<GearCardView>() : null;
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
                card.MoveRequested += MoveCardFocus;
                var rect = (RectTransform)card.transform;
                rect.anchorMin = Vector2.up;
                rect.anchorMax = Vector2.one;
                cards.Add(card);
            }

            int row = first + i;
            var (piece, count) = variants[row];
            var view = cards[i];
            var viewRect = (RectTransform)view.transform;
            float top = cardPadding.top + row * stride;
            viewRect.offsetMin = new Vector2(cardPadding.left, -top - cardHeight);
            viewRect.offsetMax = new Vector2(-cardPadding.right, -top);
            view.Button.navigation = new UnityEngine.UI.Navigation
            {
                mode = UnityEngine.UI.Navigation.Mode.Explicit,
                selectOnLeft = slots[(int)slot].Button,
                selectOnRight = wearButton,
            };
            view.Show(piece, count, Icon(piece.kind, piece.quality));
            if (piece == focusedPiece && top + cardHeight > cardScroll.content.anchoredPosition.y &&
                top < cardScroll.content.anchoredPosition.y + cardScroll.viewport.rect.height)
                reboundFocus = view.Button.gameObject;
            view.SetSelected(selected == piece);
            view.gameObject.SetActive(true);
        }
        for (int i = shown; i < cards.Count; i++)
            cards[i].gameObject.SetActive(false);

        int firstVisible = Mathf.CeilToInt((cardScroll.content.anchoredPosition.y - cardPadding.top) / stride);
        var entry = shown > 0 ? cards[Mathf.Clamp(firstVisible - first, 0, shown - 1)].Button : fullBodyButton;
        UpdateSlotNavigation(entry);
        if (focusedCard != null && cards.Contains(focusedCard))
            events.SetSelectedGameObject(reboundFocus != null ? reboundFocus : slots[(int)slot].Button.gameObject);
    }

    void UpdateSlotNavigation(UnityEngine.UI.Selectable entry)
    {
        for (int i = 0; i < slots.Length; i++)
        {
            slots[i].Button.navigation = OwnGearPage ? new UnityEngine.UI.Navigation
            {
                mode = UnityEngine.UI.Navigation.Mode.Explicit,
                selectOnUp = i == 0 ? closeButton : slots[i - 1].Button,
                selectOnDown = i == slots.Length - 1 ? bonusButton : slots[i + 1].Button,
                selectOnRight = entry,
            } : originalSlotNavigation[i];
        }
    }

    void MoveCardFocus(GearCardView view, AxisEventData eventData)
    {
        int index = renderedFirst + cards.IndexOf(view);
        int next = index + (eventData.moveDir == MoveDirection.Down ? 1 : -1);
        if (next < 0 || next >= variants.Count)
            return;

        var content = cardScroll.content;
        var position = content.anchoredPosition;
        float top = cardPadding.top + next * (cardHeight + cardSpacing);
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

    Sprite Icon(GearKind kind, GearQuality quality) => icons[(int)kind * Gear.QualityCount + (int)quality];

    // Бледная иконка пустого слота — базовая часть этого слота
    Sprite Placeholder(GearSlot s)
    {
        foreach (var kind in Gear.All)
            if (Gear.Slot(kind) == s && Gear.IsBasic(kind))
                return Icon(kind, GearQuality.Gray);
        return null;
    }

    void Refresh()
    {
        for (int i = 0; i < slots.Length; i++)
        {
            var s = (GearSlot)i;
            var piece = Profile.WornIn(s);
            slots[i].Show(s, piece, piece != null ? Icon(piece.kind, piece.quality) : null, Placeholder(s));
            slots[i].SetSelected(s == slot);
        }

        listTitle.text = Gear.SlotName(slot).ToUpper();
        var wornPiece = Profile.WornIn(slot);
        RebuildVariants();
        int shown = variants.Count;
        listCount.text = shown == 0 ? "" : shown == 1 ? "1 вариант" : shown < 5 ? $"{shown} варианта" : $"{shown} вариантов";
        emptyNote.SetActive(shown == 0);

        if (selected != null)
        {
            var kind = selected.kind;
            var quality = selected.quality;
            bool isWorn = selected.worn;
            detailIcon.sprite = Icon(kind, quality);
            detailName.text = Gear.Name(kind);
            detailSet.text = $"{Gear.QualityName(quality)}  ·  {Gear.SetName(Gear.Set(kind))}";
            detailSet.color = Gear.QualityColor(quality);
            var buffsText = GearBuffs.Describe(selected);
            detailAbout.text = buffsText.Length == 0 ? Gear.About(kind) : $"{Gear.About(kind)}\n<size=19>{buffsText}</size>";
            bool basic = Gear.IsFree(kind, quality);
            detailRisk.text = basic ? "Не теряется при уничтожении" : "Теряется при уничтожении на вылазке";
            detailRisk.color = basic ? SafeColor : RiskColor;
            wearButton.interactable = !isWorn;
            wearLabel.text = isWorn ? "НАДЕТО" : "НАДЕТЬ";
        }
        takeOffButton.interactable = wornPiece != null;

        var atRisk = new List<string>();
        foreach (var piece in Profile.Worn())
            if (!Gear.IsFree(piece))
                // Без цвета: с ним строка трёх частей не помещается над подсказкой, цвет и так на слотах
                atRisk.Add(Gear.Name(piece.kind));
        riskSummary.text = atRisk.Count == 0
            ? "Надет только серый базовый набор: при уничтожении он остаётся с тобой."
            : "При уничтожении на вылазке потеряешь: " + string.Join(", ", atRisk) + ".";
        riskSummary.color = atRisk.Count == 0 ? SafeColor : RiskColor;
        RefreshGearPanels();
        if (IsPreparing)
            RefreshRaidPreparation();
    }
}
