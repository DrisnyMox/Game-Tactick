using System;

/// <summary>
/// Одна часть снаряжения со своим цветом и свойствами. Этот экземпляр уходит в вылазку и возвращается с ней.
/// </summary>
[Serializable]
public sealed class GearPiece
{
    public GearKind kind;
    public bool worn;
    public GearQuality quality;
    public GearBuff[] buffs;

    public static GearPiece Create(GearKind kind, GearQuality quality) => new()
    {
        kind = kind,
        quality = quality,
        buffs = GearBuffs.Roll(kind, quality),
    };
}
