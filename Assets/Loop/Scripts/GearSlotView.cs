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

    /// <summary>Показать надетое; piece null — слот пуст, placeholder — бледная иконка базовой части слота</summary>
    public void Show(GearSlot slot, GearPiece piece, Sprite pieceIcon, Sprite placeholder, bool markRisk = true, int available = 0)
    {
        if (layout == null)
        {
            layout = new GearTileLayout(button, icon, qualityBar, selection, slotLabel, itemLabel, slot: true);
            // Вместо повторения предупреждения на каждом слоте окно показывает одну сводку.
            riskMark.SetActive(false);
        }
        slotLabel.text = Gear.SlotName(slot).ToUpperInvariant();
        qualityBar.enabled = piece != null;
        if (piece != null)
        {
            itemLabel.text = ShortName(piece.kind);
            itemLabel.color = Color.white;
            icon.sprite = pieceIcon;
            icon.color = Color.white;
            qualityBar.color = Gear.QualityColor(piece.quality);
        }
        else
        {
            itemLabel.text = markRisk && available > 0 ? $"В запасе {available}" : "Не надето";
            itemLabel.color = GearTileLayout.Muted;
            icon.sprite = placeholder;
            icon.color = new Color(1f, 1f, 1f, 0.18f);
        }
        icon.enabled = icon.sprite != null;
    }

    public void SetSelected(bool value)
    {
        layout.SetSelected(value);
        slotLabel.color = value ? GearTileLayout.Accent : GearTileLayout.Muted;
    }
}
