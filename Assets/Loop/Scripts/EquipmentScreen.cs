using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

/// <summary>
/// Окно базы и подготовки к вылазке. Одна и та же модель остаётся в мире во время облёта камеры.
/// Наведение меняет только сравнение. Клик сразу сохраняет комплект и обновляет персонажа.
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
    [UnityEngine.Serialization.FormerlySerializedAs("wearButton")]
    [SerializeField] UnityEngine.UI.Button undoButton;
    [SerializeField] UnityEngine.UI.Button takeOffButton;
    [SerializeField] UnityEngine.UI.Button closeButton;
    [SerializeField] UnityEngine.UI.Button fullBodyButton;
    [SerializeField] UnityEngine.UI.Text riskSummary;
    [SerializeField] Texture2D emptySlotAtlas;
    [Tooltip("Иконки частей: часть GearKind в цвете GearQuality — номер kind * Gear.QualityCount + quality; " +
             "цвета, которых у части не бывает, пустые")]
    [SerializeField] Sprite[] icons;

    [SerializeField, Range(0f, 1f), Tooltip("Затемнение острова за игроком при полностью открытом окне")]
    float sceneDim = 0.89f;

    readonly GearPiece[] equipped = new GearPiece[Gear.SlotCount];
    readonly int[] owned = new int[Gear.SlotCount];
    // Для каждого слота запоминаем последнюю снятую или заменённую вещь.
    readonly (GearPiece piece, int ammo)?[] undoBySlot = new (GearPiece, int)?[Gear.SlotCount];
    bool isOpen;
    int openedFrame;
    Action afterClose;
    GearSlot slot = GearSlot.Chest;
    GearPiece selected;
    bool ShowUndo => undoBySlot[(int)slot].HasValue;
    bool CanChangeGear => isOpen && OwnGearPage && !DialogOpen;
    Vector2 windowPosition;

    void Awake()
    {
        if (!emptySlotAtlas)
            throw new InvalidOperationException("В EquipmentScreen не назначен атлас пустых слотов EmptyGearSlots.");
        for (int i = 0; i < slots.Length; i++)
        {
            var s = (GearSlot)i;
            slots[i].SetupEmptyIcon(s, emptySlotAtlas);
            slots[i].Button.onClick.AddListener(() =>
            {
                if (IsPreparing && raidPage == RaidPage.Backpack)
                    SelectRaidPage(RaidPage.Own);
                SelectSlot(s);
            });
        }
        undoButton.onClick.AddListener(UndoWear);
        takeOffButton.gameObject.SetActive(false);
        closeButton.onClick.AddListener(Close);
        fullBodyButton.onClick.AddListener(() => preview.Focus(preview.IsFullBody ? slot : null));
        cardTemplate.gameObject.SetActive(false);
        SetupCardLayout();
        BuildLayout();
        windowPosition = window.anchoredPosition;
        canvas.enabled = backdrop.enabled = false;
    }

    void Start() => Gear.Dress(worn, Profile.Worn());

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
            if (Time.frameCount != openedFrame && (toggle || cancel))
            {
                if (DialogOpen)
                    HideDialog();
                else
                    Close();
            }
        }
        else if (toggle && !LoopGui.ModalOpen && !SettingsMenu.IsOpen && LoopGui.ClosedFrame != Time.frameCount)
            Open();

        if (!canvas.enabled)
            return;
        if (isOpen)
        {
            if (layoutSize != window.rect.size)
            {
                LayoutWindow();
                LayoutVariants();
                if (FaceOpen)
                    LayoutFacePage();
            }
            RefreshZoom();
        }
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
        Array.Clear(undoBySlot, 0, undoBySlot.Length);
        openedFrame = Time.frameCount;
        isOpen = true;
        group.alpha = backdropGroup.alpha = 0f;
        group.interactable = true;
        canvas.enabled = backdrop.enabled = true;
        if (!LoopGui.ModalOpen)
            LoopGui.SetModal(true, player);
        LayoutWindow();
        preview.Begin(backdrop);
        RefreshSlot();
        EventSystem.current.SetSelectedGameObject(slots[(int)slot].Button.gameObject);
    }

    // Из редактора лица Esc и кнопка сверху возвращают к снаряжению, а не закрывают окно
    void Close()
    {
        if (FaceOpen)
            CloseFace();
        else
            BeginClose(returnToMap);
    }

    void BeginClose(Action continuation)
    {
        if (!isOpen)
            return;
        if (DialogOpen)
            HideDialog();
        hoveredCard = null;
        if (IsPreparing && raidPage == RaidPage.Free)
            RestoreOwnKit();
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
        canvas.enabled = backdrop.enabled = false;
        preview.End();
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
        slot = value;
        preview.Focus(slot);
        RefreshSlot();
    }

    void RefreshSlot()
    {
        hoveredCard = null;
        selected = Profile.WornIn(slot);
        Refresh();
    }

    // Наведение управляет только сводкой под сеткой.
    void InspectCard(GearPiece piece)
    {
        if (!CanChangeGear || selected == piece || Gear.Slot(piece.kind) != slot)
            return;
        selected = piece;
        foreach (var card in cards)
            card.SetSelected(card.Piece == piece);
        RefreshSelection();
    }

    void SelectCard(GearPiece piece)
    {
        if (!CanChangeGear || Gear.Slot(piece.kind) != slot)
            return;
        if (piece.worn && !Profile.CanTakeOff(slot))
        {
            InspectCard(piece);
            return;
        }
        ChangeEquipment(piece.worn ? null : piece);
    }

    void UndoWear()
    {
        if (!CanChangeGear || undoBySlot[(int)slot] is not { } change)
            return;
        ChangeEquipment(change.piece, undo: true);
    }

    void ChangeEquipment(GearPiece next, bool undo = false)
    {
        int index = (int)slot;
        var old = equipped[index];
        var focused = EventSystem.current.currentSelectedGameObject;
        bool fromAction = focused == undoButton.gameObject;
        bool weapon = slot == GearSlot.Weapon;
        var shooter = weapon ? player.GetComponent<SurvivorShooter>() : null;
        int rounds = weapon ? shooter.Ammo : 0;
        // «Надеть» на карточке прежней вещи возвращает тот же экземпляр и его магазин.
        var requested = next;
        if (next != null && undoBySlot[index] is { } previous && CompareVariants(next, previous.piece) == 0)
            next = previous.piece;
        // Обе операции Profile уже сохраняют изменение. Отдельного подтверждения нет.
        if (next != null)
            Profile.Wear(next);
        else if (!Profile.TakeOff(slot))
            return;
        Gear.Dress(worn, Profile.Worn(), changeWeapon: weapon);
        if (next != null)
            preview.FocusOnEquip(slot);
        if (weapon && undoBySlot[index] is { } saved && next == saved.piece)
            shooter.SetLoaded(saved.ammo);
        undoBySlot[index] = undo || old == null ? null : (old, rounds);

        selected = next ?? old;
        hoveredCard = null;
        // После смены слота отменяемая копия может уже не представлять свою группу дубликатов.
        RefreshLoadout(reuseVariants: !undo && next == requested);
        if (fromAction)
            EventSystem.current.SetSelectedGameObject(listEntry.gameObject);
    }

    Sprite Icon(GearKind kind, GearQuality quality) => icons[(int)kind * Gear.QualityCount + (int)quality];

    void Refresh() => RefreshLoadout(reuseVariants: false);

    void RefreshLoadout(bool reuseVariants)
    {
        Array.Clear(owned, 0, owned.Length);
        Array.Clear(equipped, 0, equipped.Length);
        int total = 0, risk = 0;
        foreach (var piece in Profile.Current.gear)
        {
            int i = (int)Gear.Slot(piece.kind);
            owned[i]++;
            if (!piece.worn)
                continue;
            equipped[i] = piece;
            total++;
            if (!Gear.IsFree(piece))
                risk++;
        }
        for (int i = 0; i < slots.Length; i++)
        {
            var s = (GearSlot)i;
            var piece = equipped[i];
            slots[i].Show(s, piece, piece != null ? Icon(piece.kind, piece.quality) : null, available: owned[i]);
            slots[i].SetSelected(s == slot);
        }

        SetRisk(total, risk);
        SetPageVisibility();
        if (IsPreparing)
            RefreshRaidPreparation();
        if (OwnGearPage)
        {
            if (reuseVariants)
                RefreshEquippedCards();
            else
                RebuildVariants();
            RefreshSelection();
        }
    }
}
