using UnityEngine;

/// <summary>
/// Слот в окне снаряжения (EquipmentScreen): надетая вещь или число доступных вещей.
/// Нажатие выбирает слот. Собирает Tools/Unity/SetupEquipment.cs.
/// </summary>
public class GearSlotView : MonoBehaviour
{
    [SerializeField] UnityEngine.UI.Button button;
    [SerializeField] UnityEngine.UI.Image icon;
    [SerializeField] UnityEngine.UI.Text slotLabel;
    [SerializeField] UnityEngine.UI.Text itemLabel;
    [SerializeField] UnityEngine.UI.Image qualityBar;
    [SerializeField] UnityEngine.UI.Image selection;
    [SerializeField] GameObject riskMark;

    public UnityEngine.UI.Button Button => button;

    GearTileLayout layout;
    UnityEngine.UI.RawImage emptyIcon;

    void OnRectTransformDimensionsChange() => layout?.Resize();

    static string ShortName(GearKind kind) => kind switch
    {
        GearKind.ScrapRifle => "Винтовка",
        GearKind.NomadCarbine => "Карабин",
        GearKind.SunLauncher => "Гранатомёт",
        GearKind.CoralSiegeGun => "Осадное орудие",
        GearKind.PirateShotgun => "Дробовик",
        _ => ShortSetName(kind),
    };

    internal static string ShortSetName(GearKind kind) => Gear.Set(kind) switch
    {
        GearSet.Nomads => "Кочевники",
        GearSet.Atlantis => "Атлантис",
        var set => Gear.SetName(set),
    };

    internal void SetupEmptyIcon(GearSlot slot, Texture2D atlas)
    {
        emptyIcon = CreateEmptyIcon(icon.transform.parent, atlas);
        emptyIcon.uvRect = EmptySlotRect(slot);
    }

    internal static Rect EmptySlotRect(GearSlot slot)
    {
        // Атлас 3 × 2 идёт в порядке GearSlot от верхнего левого угла, UV — от нижнего.
        const int columns = 3, rows = 2;
        int index = (int)slot;
        if (index < 0 || index >= columns * rows)
            throw new System.ArgumentOutOfRangeException(nameof(slot));
        return new Rect((index % columns) / (float)columns, (rows - 1 - index / columns) / (float)rows,
            1f / columns, 1f / rows);
    }

    internal static UnityEngine.UI.RawImage CreateEmptyIcon(Transform parent, Texture2D atlas)
    {
        var image = new GameObject("Empty slot", typeof(RectTransform), typeof(UnityEngine.UI.RawImage))
            .GetComponent<UnityEngine.UI.RawImage>();
        image.texture = atlas;
        image.color = new Color32(215, 243, 255, 255);
        image.raycastTarget = false;
        var rect = image.rectTransform;
        rect.SetParent(parent, false);
        rect.anchorMin = Vector2.one * 0.06f;
        rect.anchorMax = Vector2.one * 0.94f;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        return image;
    }

    /// <summary>Пустой слот показывает силуэт категории, занятый — вещь и рамку качества.</summary>
    public void Show(GearSlot slot, GearPiece piece, Sprite pieceIcon, int available = 0)
    {
        if (layout == null)
        {
            layout = new GearTileLayout(button, icon, qualityBar, selection, slotLabel, itemLabel, slot: true);
            // Вместо повторения предупреждения на каждом слоте окно показывает одну сводку.
            riskMark.SetActive(false);
        }
        slotLabel.text = Gear.SlotName(slot).ToUpperInvariant();
        emptyIcon.enabled = piece == null;
        icon.sprite = piece != null ? pieceIcon : null;
        icon.enabled = icon.sprite != null;
        qualityBar.enabled = piece != null;
        if (piece != null)
        {
            itemLabel.text = ShortName(piece.kind);
            itemLabel.color = Color.white;
            qualityBar.color = Gear.QualityColor(piece.quality);
        }
        else
        {
            itemLabel.text = available > 0 ? $"Пусто · В запасе {available}" : "Пусто";
            itemLabel.color = GearTileLayout.Muted;
        }
    }

    public void SetSelected(bool value)
    {
        layout.SetSelected(value);
        slotLabel.color = value ? GearTileLayout.Accent : GearTileLayout.Muted;
    }
}
