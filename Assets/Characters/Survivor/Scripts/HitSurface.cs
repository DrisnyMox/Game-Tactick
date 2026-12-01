/// <summary>Во что попала пуля: от этого зависят эффект и звук попадания</summary>
public enum HitSurface
{
    /// <summary>Всё, что не сказало о себе (не IShootable)</summary>
    Default,
    /// <summary>Земля и базовая группа рыхлых поверхностей</summary>
    Soft,
    /// <summary>Камень и базовая группа твёрдых поверхностей</summary>
    Hard,
    /// <summary>Древесина</summary>
    Wood,
    /// <summary>Персонаж</summary>
    Body,

    // Первые пять значений уже используются в сценах и префабах.
    Sand,
    Grass,
    Snow,
    Foliage,
    Masonry,
    Ore,
    Metal,
    Rust,
    Tech,
}
