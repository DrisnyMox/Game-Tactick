/// <summary>Единый порядок важных свойств для строки вещи, сравнения и сводки.</summary>
internal static class GearStatDisplay
{
    public const string CannotLose = "Нельзя потерять";
    public static string EquippedLabel(GearKind kind) => Gear.IsWeapon(kind) ? "В руках" : "Надето";

    public static readonly GearBuffKind[] Order =
    {
        GearBuffKind.MaxHealth, GearBuffKind.Armor, GearBuffKind.BulletResistance, GearBuffKind.BlastResistance,
        GearBuffKind.MoveSpeed, GearBuffKind.Dodge, GearBuffKind.JumpHeight, GearBuffKind.Healing, GearBuffKind.GrenadePower,
        GearBuffKind.MagazineCapacity, GearBuffKind.Reload, GearBuffKind.AimTime, GearBuffKind.Recoil, GearBuffKind.PackCapacity, GearBuffKind.SprintNoise,
        GearBuffKind.Luck, GearBuffKind.SaveGear, GearBuffKind.DoubleMaterials, GearBuffKind.CriticalChance,
        GearBuffKind.RecoilRecovery, GearBuffKind.ShotInterval, GearBuffKind.ShotNoise, GearBuffKind.KnockTime,
        GearBuffKind.KnockbackPower, GearBuffKind.KnockbackResistance,
    };

    public static string Label(GearBuffKind kind) => kind switch
    {
        GearBuffKind.MaxHealth => "Здоровье",
        GearBuffKind.MoveSpeed => "Скорость",
        GearBuffKind.Dodge => "Уклонение",
        GearBuffKind.JumpHeight => "Прыжок",
        GearBuffKind.Healing => "Лечение",
        GearBuffKind.AimTime => "Прицеливание",
        GearBuffKind.MagazineCapacity => "Магазин",
        GearBuffKind.PackCapacity => "Рюкзак",
        GearBuffKind.Luck => "Удача",
        GearBuffKind.SaveGear => "Сохранение вещи",
        GearBuffKind.DoubleMaterials => "Материалы ×2",
        GearBuffKind.KnockbackResistance => "Устойчивость",
        _ => GearBuffs.Caption(kind).Label,
    };
}
