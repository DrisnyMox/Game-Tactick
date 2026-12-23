using System;
using System.Collections.Generic;
using System.Text;
using Random = UnityEngine.Random;

// Номера записываются в профиль. Новые свойства добавляются в конец.
public enum GearBuffKind
{
    SprintNoise,
    KnockTime,
    PackCapacity,
    Reload,
    Recoil,
    AimTime,
    ShotNoise,
    ShotInterval,
    RecoilRecovery,
    MaxHealth,
    JumpHeight,
    Armor,
    MoveSpeed,
    CriticalChance,
    Dodge,
    Healing,
    GrenadePower,
    BulletResistance,
    BlastResistance,
    Luck,
    DoubleMaterials,
    SaveGear,
    KnockbackPower,
    KnockbackResistance,
    MagazineCapacity,
}

[Serializable]
public struct GearBuff
{
    public GearBuffKind kind;
    public int percent;
}

/// <summary>Розыгрыш свойств экземпляра и их отображение в окнах снаряжения и верстака.</summary>
public static class GearBuffs
{
    static readonly GearBuffKind[] Clothing =
    {
        GearBuffKind.SprintNoise, GearBuffKind.KnockTime, GearBuffKind.PackCapacity,
        GearBuffKind.Reload, GearBuffKind.Recoil, GearBuffKind.AimTime,
    };

    static readonly GearBuffKind[] Weapons =
    {
        GearBuffKind.Reload, GearBuffKind.Recoil, GearBuffKind.AimTime,
        GearBuffKind.ShotNoise, GearBuffKind.ShotInterval, GearBuffKind.RecoilRecovery, GearBuffKind.CriticalChance,
        GearBuffKind.KnockbackPower, GearBuffKind.MagazineCapacity,
    };

    static readonly GearBuffKind[][] ClothingBySlot =
    {
        new[] { GearBuffKind.MaxHealth, GearBuffKind.Armor, GearBuffKind.BulletResistance, GearBuffKind.Luck },
        new[] { GearBuffKind.MaxHealth, GearBuffKind.Armor, GearBuffKind.BulletResistance, GearBuffKind.BlastResistance, GearBuffKind.SaveGear, GearBuffKind.KnockbackResistance },
        new[] { GearBuffKind.Healing, GearBuffKind.GrenadePower, GearBuffKind.DoubleMaterials, GearBuffKind.Luck, GearBuffKind.KnockbackPower },
        new[] { GearBuffKind.MoveSpeed, GearBuffKind.JumpHeight, GearBuffKind.Dodge, GearBuffKind.BlastResistance, GearBuffKind.KnockbackResistance },
        new[] { GearBuffKind.MoveSpeed, GearBuffKind.JumpHeight, GearBuffKind.Dodge, GearBuffKind.SaveGear, GearBuffKind.DoubleMaterials, GearBuffKind.KnockbackResistance },
    };

    public static GearBuff[] Roll(GearKind kind, GearQuality quality)
    {
        int count = (int)quality;
        if (count == 0)
            return Array.Empty<GearBuff>();

        bool weapon = Gear.IsWeapon(kind);
        var remaining = weapon ? (GearBuffKind[])Weapons.Clone() : ClothingPool(Gear.Slot(kind));
        var result = new GearBuff[count];
        for (int i = 0; i < result.Length; i++)
        {
            int picked = Random.Range(i, remaining.Length);
            (remaining[i], remaining[picked]) = (remaining[picked], remaining[i]);
            var buff = remaining[i];
            result[i] = new GearBuff { kind = buff, percent = RollStrength(buff, count, weapon) };
        }
        Array.Sort(result, (a, b) => ((int)a.kind).CompareTo((int)b.kind));
        return result;
    }

    static GearBuffKind[] ClothingPool(GearSlot slot)
    {
        var extras = ClothingBySlot[(int)slot];
        var pool = new GearBuffKind[Clothing.Length + extras.Length];
        Clothing.CopyTo(pool, 0);
        extras.CopyTo(pool, Clothing.Length);
        return pool;
    }

    static int RollStrength(GearBuffKind buff, int rank, bool weapon)
    {
        // Уже белое оружие получает хотя бы один патрон даже при магазине на шесть.
        if (buff == GearBuffKind.MagazineCapacity)
            return 10 * rank;

        int step = buff switch
        {
            GearBuffKind.Healing or GearBuffKind.KnockbackPower => 4,
            GearBuffKind.MaxHealth or GearBuffKind.JumpHeight or GearBuffKind.CriticalChance or GearBuffKind.GrenadePower or
                GearBuffKind.Luck or GearBuffKind.DoubleMaterials or GearBuffKind.KnockbackResistance => 3,
            GearBuffKind.Armor or GearBuffKind.MoveSpeed or GearBuffKind.Dodge or GearBuffKind.BulletResistance or
                GearBuffKind.BlastResistance or GearBuffKind.SaveGear => 2,
            _ => weapon ? 3 : 1,
        };
        int min = rank * step;
        return Random.Range(min, min + (step == 1 ? 2 : step));
    }

    public static string Describe(GearPiece piece)
    {
        var buffs = piece.buffs;
        if (buffs == null || buffs.Length == 0)
            return "";

        var text = new StringBuilder();
        for (int i = 0; i < buffs.Length; i++)
        {
            if (i > 0)
                text.Append(i % 2 == 0 ? "\n" : "   ·   ");
            text.Append(Format(buffs[i]));
        }
        return text.ToString();
    }

    public static string Format(GearBuff buff)
    {
        var (label, sign) = Caption(buff.kind);
        return $"{label} {sign}{buff.percent}%";
    }

    internal static (string Label, string Sign) Caption(GearBuffKind kind) => kind switch
    {
        GearBuffKind.SprintNoise => ("Шум бега", "−"),
        GearBuffKind.KnockTime => ("Время на земле", "−"),
        GearBuffKind.PackCapacity => ("Ёмкость рюкзака", "+"),
        GearBuffKind.Reload => ("Перезарядка", "−"),
        GearBuffKind.Recoil => ("Отдача", "−"),
        GearBuffKind.AimTime => ("Время прицеливания", "−"),
        GearBuffKind.ShotNoise => ("Шум выстрела", "−"),
        GearBuffKind.ShotInterval => ("Интервал выстрелов", "−"),
        GearBuffKind.RecoilRecovery => ("Возврат прицела", "+"),
        GearBuffKind.MaxHealth => ("Запас здоровья", "+"),
        GearBuffKind.JumpHeight => ("Высота прыжка", "+"),
        GearBuffKind.Armor => ("Входящий урон", "−"),
        GearBuffKind.MoveSpeed => ("Скорость движения", "+"),
        GearBuffKind.CriticalChance => ("Шанс крита", ""),
        GearBuffKind.Dodge => ("Шанс уклониться от пули", ""),
        GearBuffKind.Healing => ("Лечение аптечкой", "+"),
        GearBuffKind.GrenadePower => ("Сила гранат", "+"),
        GearBuffKind.BulletResistance => ("Урон от пуль", "−"),
        GearBuffKind.BlastResistance => ("Урон от взрывов", "−"),
        GearBuffKind.Luck => ("Шанс улучшить цвет в ящике", ""),
        GearBuffKind.DoubleMaterials => ("Шанс добыть материалы ×2", ""),
        GearBuffKind.SaveGear => ("Шанс сохранить вещь", ""),
        GearBuffKind.KnockbackPower => ("Отбрасывание", "+"),
        GearBuffKind.KnockbackResistance => ("Сопротивление отбрасыванию", "+"),
        GearBuffKind.MagazineCapacity => ("Вместимость магазина", "+"),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Неизвестный бафф снаряжения"),
    };
}

/// <summary>Сумма свойств надетых вещей. Считается при выдаче комплекта на вылазку.</summary>
public struct GearBonuses
{
    internal const float CriticalDamageMultiplier = 1.5f;

    int sprintNoise, knockTime, packCapacity, reload, recoil, aimTime, shotNoise, shotInterval, recoilRecovery;
    int maxHealth, jumpHeight, armor, moveSpeed, criticalChance, dodge, healing, grenadePower;
    int bulletResistance, blastResistance, luck, doubleMaterials, saveGear;
    int knockbackPower, knockbackResistance, magazineCapacity;

    // Несколько вещей могут сокращать одно и то же время. Остаток базового значения — не менее 65 %.
    static float Rate(int percent, int cap) => Math.Min(percent, cap) * 0.01f;
    static float Reduction(int percent, int cap = 35) => 1f - Rate(percent, cap);
    static float Increase(int percent, int cap) => 1f + Rate(percent, cap);

    public float SprintNoiseScale => Reduction(sprintNoise);
    public float KnockTimeScale => Reduction(knockTime);
    public float PackCapacityScale => 1f + packCapacity * 0.01f;
    public float ReloadScale => Reduction(reload);
    public float RecoilScale => Reduction(recoil);
    float AimTimeScale => Reduction(aimTime);
    public float AimSpeedScale => 1f / AimTimeScale;
    public float ShotNoiseScale => Reduction(shotNoise);
    public float ShotIntervalScale => Reduction(shotInterval);
    public float RecoilRecoveryScale => 1f + recoilRecovery * 0.01f;
    public float MaxHealthScale => Increase(maxHealth, 35);
    public float JumpHeightScale => Increase(jumpHeight, 30);
    public float ArmorScale => Reduction(armor, 25);
    public float MoveSpeedScale => Increase(moveSpeed, 25);
    public float CriticalChance => Rate(criticalChance, 30);
    public float DodgeChance => Rate(dodge, 20);
    public float HealingScale => Increase(healing, 50);
    public float GrenadeScale => Increase(grenadePower, 25);
    public float BulletDamageScale => Reduction(bulletResistance, 25);
    public float BlastDamageScale => Reduction(blastResistance, 25);
    public float LuckChance => Rate(luck, 35);
    public float DoubleMaterialsChance => Rate(doubleMaterials, 35);
    public float SaveGearChance => Rate(saveGear, 25);
    public float KnockbackPowerScale => Increase(knockbackPower, 45);
    public float KnockbackRangeScale => Increase(knockbackPower, 45);
    public float KnockbackResistanceScale => Reduction(knockbackResistance, 45);
    int AppliedMagazineCapacity => Math.Min(magazineCapacity, 50);
    public float MagazineCapacityScale => 1f + AppliedMagazineCapacity * 0.01f;

    /// <summary>Одинаковая вместимость в сравнении и в бою. Половину патрона округляем вверх.</summary>
    public int MagazineSize(int baseSize) => baseSize + (baseSize * AppliedMagazineCapacity + 50) / 100;

    // На базе магазин должен вмещать те же патроны, что и в рейде, даже при возврате
    // прежнего оружия. Остальные бонусы комплекта вступают в силу только на вылазке.
    internal static GearBonuses MagazineOnly(GearPiece weapon)
    {
        var bonuses = new GearBonuses();
        if (weapon != null)
            bonuses.Include(weapon);
        return new GearBonuses { magazineCapacity = bonuses.magazineCapacity };
    }

    public static GearBonuses FromLoadout(IEnumerable<GearPiece> pieces)
    {
        var bonuses = new GearBonuses();
        foreach (var piece in pieces)
            bonuses.Include(piece);
        return bonuses;
    }

    internal (int Raw, int Applied) GetPercent(GearBuffKind kind)
    {
        var (raw, fraction) = kind switch
        {
            GearBuffKind.SprintNoise => (sprintNoise, 1f - SprintNoiseScale),
            GearBuffKind.KnockTime => (knockTime, 1f - KnockTimeScale),
            GearBuffKind.PackCapacity => (packCapacity, PackCapacityScale - 1f),
            GearBuffKind.Reload => (reload, 1f - ReloadScale),
            GearBuffKind.Recoil => (recoil, 1f - RecoilScale),
            GearBuffKind.AimTime => (aimTime, 1f - AimTimeScale),
            GearBuffKind.ShotNoise => (shotNoise, 1f - ShotNoiseScale),
            GearBuffKind.ShotInterval => (shotInterval, 1f - ShotIntervalScale),
            GearBuffKind.RecoilRecovery => (recoilRecovery, RecoilRecoveryScale - 1f),
            GearBuffKind.MaxHealth => (maxHealth, MaxHealthScale - 1f),
            GearBuffKind.JumpHeight => (jumpHeight, JumpHeightScale - 1f),
            GearBuffKind.Armor => (armor, 1f - ArmorScale),
            GearBuffKind.MoveSpeed => (moveSpeed, MoveSpeedScale - 1f),
            GearBuffKind.CriticalChance => (criticalChance, CriticalChance),
            GearBuffKind.Dodge => (dodge, DodgeChance),
            GearBuffKind.Healing => (healing, HealingScale - 1f),
            GearBuffKind.GrenadePower => (grenadePower, GrenadeScale - 1f),
            GearBuffKind.BulletResistance => (bulletResistance, 1f - BulletDamageScale),
            GearBuffKind.BlastResistance => (blastResistance, 1f - BlastDamageScale),
            GearBuffKind.Luck => (luck, LuckChance),
            GearBuffKind.DoubleMaterials => (doubleMaterials, DoubleMaterialsChance),
            GearBuffKind.SaveGear => (saveGear, SaveGearChance),
            GearBuffKind.KnockbackPower => (knockbackPower, KnockbackPowerScale - 1f),
            GearBuffKind.KnockbackResistance => (knockbackResistance, 1f - KnockbackResistanceScale),
            GearBuffKind.MagazineCapacity => (magazineCapacity, MagazineCapacityScale - 1f),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Неизвестный бафф снаряжения"),
        };
        return (raw, (int)Math.Round(fraction * 100f));
    }

    internal static bool RollChance(float chance) => chance > 0f && Random.value < chance;

    internal GearQuality ImproveCrateQuality(GearQuality quality) =>
        quality < GearQuality.Orange && RollChance(LuckChance) ? quality + 1 : quality;

    public void Include(GearPiece piece)
    {
        if (piece.buffs == null)
            return;

        foreach (var buff in piece.buffs)
        {
            switch (buff.kind)
            {
                case GearBuffKind.SprintNoise: sprintNoise += buff.percent; break;
                case GearBuffKind.KnockTime: knockTime += buff.percent; break;
                case GearBuffKind.PackCapacity: packCapacity += buff.percent; break;
                case GearBuffKind.Reload: reload += buff.percent; break;
                case GearBuffKind.Recoil: recoil += buff.percent; break;
                case GearBuffKind.AimTime: aimTime += buff.percent; break;
                case GearBuffKind.ShotNoise: shotNoise += buff.percent; break;
                case GearBuffKind.ShotInterval: shotInterval += buff.percent; break;
                case GearBuffKind.RecoilRecovery: recoilRecovery += buff.percent; break;
                case GearBuffKind.MaxHealth: maxHealth += buff.percent; break;
                case GearBuffKind.JumpHeight: jumpHeight += buff.percent; break;
                case GearBuffKind.Armor: armor += buff.percent; break;
                case GearBuffKind.MoveSpeed: moveSpeed += buff.percent; break;
                case GearBuffKind.CriticalChance: criticalChance += buff.percent; break;
                case GearBuffKind.Dodge: dodge += buff.percent; break;
                case GearBuffKind.Healing: healing += buff.percent; break;
                case GearBuffKind.GrenadePower: grenadePower += buff.percent; break;
                case GearBuffKind.BulletResistance: bulletResistance += buff.percent; break;
                case GearBuffKind.BlastResistance: blastResistance += buff.percent; break;
                case GearBuffKind.Luck: luck += buff.percent; break;
                case GearBuffKind.DoubleMaterials: doubleMaterials += buff.percent; break;
                case GearBuffKind.SaveGear: saveGear += buff.percent; break;
                case GearBuffKind.KnockbackPower: knockbackPower += buff.percent; break;
                case GearBuffKind.KnockbackResistance: knockbackResistance += buff.percent; break;
                case GearBuffKind.MagazineCapacity:
                    if (Gear.IsWeapon(piece.kind))
                        magazineCapacity += buff.percent;
                    break;
                default: throw new ArgumentOutOfRangeException(nameof(piece), buff.kind, "Неизвестный бафф снаряжения");
            }
        }
    }
}
