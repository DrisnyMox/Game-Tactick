using System;
using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>
/// Карточка варианта в окне снаряжения: иконка, имя, ключевые свойства, качество и число экземпляров.
/// Шаблон собирает Tools/Unity/SetupEquipment.cs. Окно переиспользует копии при прокрутке.
/// </summary>
public class GearCardView : MonoBehaviour, IMoveHandler, IPointerEnterHandler, IPointerExitHandler, ISelectHandler
{
    [SerializeField] UnityEngine.UI.Button button;
    [SerializeField] UnityEngine.UI.Image icon;
    [SerializeField] UnityEngine.UI.Text nameLabel;
    [SerializeField] UnityEngine.UI.Text setLabel;
    [SerializeField] UnityEngine.UI.Text countLabel;
    [SerializeField] UnityEngine.UI.Image qualityBar;
    [SerializeField] UnityEngine.UI.Image selection;
    [SerializeField] GameObject wornBadge;

    public UnityEngine.UI.Button Button => button;
    public GearPiece Piece { get; private set; }
    public event Action<GearCardView, AxisEventData> MoveRequested;
    public event Action<GearCardView, PointerEventData> InspectRequested;
    public event Action<GearCardView> PointerLeft;

    public void OnPointerEnter(PointerEventData eventData) => InspectRequested?.Invoke(this, eventData);
    public void OnPointerExit(PointerEventData eventData) => PointerLeft?.Invoke(this);

    public void OnSelect(BaseEventData eventData)
    {
        // Фокус, восстановленный программно после прокрутки, не подменяет выбор мышью.
        if (eventData is AxisEventData)
            InspectRequested?.Invoke(this, null);
    }

    GearTileLayout layout;
    RectTransform badge;

    void OnRectTransformDimensionsChange()
    {
        if (layout == null)
            return;
        layout.Resize();
        LayoutFooter();
    }

    void LayoutFooter()
    {
        float left = nameLabel.rectTransform.offsetMin.x;
        float space = ((RectTransform)transform).rect.width - left - 14f;
        float badgeWidth = Mathf.Clamp(space * 0.5f, 88f, 116f);
        badge.anchoredPosition = new Vector2(-14f, -62f);
        badge.sizeDelta = new Vector2(badgeWidth, 32f);
        countLabel.rectTransform.offsetMin = new Vector2(left, -78f);
        countLabel.rectTransform.offsetMax = new Vector2(-badgeWidth - 18f, -46f);
    }

    // Копию неактивного шаблона окно заполняет до первого Awake.
    void Prepare()
    {
        layout = new GearTileLayout(button, icon, qualityBar, selection, nameLabel, setLabel, slot: false);
        setLabel.color = new Color32(0xC0, 0xD4, 0xDF, 255);
        badge = (RectTransform)wornBadge.transform;
        badge.anchorMin = badge.anchorMax = badge.pivot = new Vector2(1f, 0.5f);
        wornBadge.GetComponent<UnityEngine.UI.Image>().color = new Color32(17, 78, 76, 255);
        var badgeLabel = wornBadge.GetComponentInChildren<UnityEngine.UI.Text>(true);
        badgeLabel.text = "Надето";
        badgeLabel.color = GearTileLayout.Accent;
        badgeLabel.font = countLabel.font = nameLabel.font;
        GearTileLayout.Fit(badgeLabel, 21, 14, true);
        countLabel.color = GearTileLayout.Muted;
        countLabel.alignment = TextAnchor.MiddleLeft;
        countLabel.rectTransform.anchorMin = new Vector2(0f, 0.5f);
        countLabel.rectTransform.anchorMax = new Vector2(1f, 0.5f);
        GearTileLayout.Fit(countLabel, 20, 14, false);
        LayoutFooter();
    }

    static string Property(GearBuff buff)
    {
        string sign = GearBuffs.Caption(buff.kind).Sign;
        return $"{GearStatDisplay.Label(buff.kind)} {sign}{buff.percent}%";
    }

    // У профиля порядок свойств служит группировке дубликатов. Для UI берём порядок сравнения,
    // чтобы, например, две туники с одинаковым шумом бега сразу отличались здоровьем и бронёй.
    static string Summary(GearPiece piece)
    {
        if (piece.buffs is not { Length: > 0 } buffs)
            return Gear.IsFree(piece) ? GearStatDisplay.CannotLose : "Без дополнительных свойств";

        string first = null;
        foreach (var kind in GearStatDisplay.Order)
        {
            foreach (var buff in buffs)
            {
                if (buff.kind != kind)
                    continue;
                if (first == null)
                {
                    first = Property(buff);
                    continue;
                }
                return $"{first}\n{Property(buff)}";
            }
        }
        return first ?? throw new InvalidOperationException($"Нет подписи свойства для {piece.kind}.");
    }

    public void OnMove(AxisEventData eventData)
    {
        if (eventData.moveDir is MoveDirection.Up or MoveDirection.Down)
            MoveRequested?.Invoke(this, eventData);
    }

    public void Show(GearPiece piece, int count, Sprite pieceIcon)
    {
        if (layout == null)
            Prepare();
        Piece = piece;
        icon.sprite = pieceIcon;
        string name = Gear.Name(piece.kind);
        nameLabel.text = count > 1 ? $"{name} ×{count}" : name;
        setLabel.text = Summary(piece);
        int extra = (piece.buffs?.Length ?? 0) - 2;
        countLabel.text = extra switch
        {
            <= 0 => "",
            1 => "+1 бонус",
            <= 4 => $"+{extra} бонуса",
            _ => $"+{extra} бонусов"
        };
        qualityBar.color = Gear.QualityColor(piece.quality);
        RefreshWorn();
    }

    public void RefreshWorn() => wornBadge.SetActive(Piece.worn);

    public void SetSelected(bool value) => layout.SetSelected(value);
}
