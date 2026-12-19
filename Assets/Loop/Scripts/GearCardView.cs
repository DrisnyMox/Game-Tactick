using System;
using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>
/// Карточка части в списке окна снаряжения (EquipmentScreen): иконка, имя, комплект, цвет качества, сколько штук,
/// отметка «надето». Нажатие выбирает часть. Шаблон собирает Tools/Unity/SetupEquipment.cs, копии делает окно.
/// </summary>
public class GearCardView : MonoBehaviour, IMoveHandler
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

    void Awake()
    {
        setLabel.horizontalOverflow = HorizontalWrapMode.Wrap;
        setLabel.verticalOverflow = VerticalWrapMode.Truncate;
        setLabel.resizeTextForBestFit = true;
        setLabel.resizeTextMinSize = 15;
        setLabel.resizeTextMaxSize = setLabel.fontSize;
    }

    public void OnMove(AxisEventData eventData)
    {
        if (eventData.moveDir is MoveDirection.Up or MoveDirection.Down)
            MoveRequested?.Invoke(this, eventData);
    }

    public void Show(GearPiece piece, int count, Sprite pieceIcon)
    {
        Piece = piece;
        var quality = piece.quality;
        icon.sprite = pieceIcon;
        nameLabel.text = Gear.Name(piece.kind);
        setLabel.text = piece.buffs is { Length: > 0 }
            ? GearBuffs.Format(piece.buffs[0])
            : $"{Gear.QualityName(quality)}  ·  {Gear.SetName(Gear.Set(piece.kind))}";
        setLabel.color = Color.Lerp(Gear.QualityColor(quality), new Color(0.55f, 0.6f, 0.63f), 0.45f);
        countLabel.text = count > 1 ? "×" + count : "";
        qualityBar.color = Gear.QualityColor(quality);
        wornBadge.SetActive(piece.worn);
    }

    public void SetSelected(bool value) => selection.enabled = value;
}
