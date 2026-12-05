/// <summary>
/// Часть снаряжения — одна модель из Assets/Models/Gear или ствол из Assets/Weapons. Номера лежат в сохранениях (Profile.gear): новые — в конец
/// </summary>
public enum GearKind
{
    ClothChest = 0,
    ClothGloves = 1,
    ClothPantsRope = 2,
    ClothBoots = 3,
    NomadChest = 4,
    NomadBoots = 5,
    NomadPants = 6,
    NomadGloves = 7,
    SunPants = 8,
    SunChest = 9,
    SunShoes = 10,
    SunHead = 11,
    SunGloves = 12,
    AtlantisPants = 13,
    AtlantisChest = 14,
    AtlantisHead = 15,
    AtlantisBoots = 16,
    AtlantisGloves = 17,
    // Стволы (слот Weapon): модель — префаб в Assets/Weapons, а не часть на игроке
    ScrapRifle = 18,
    NomadCarbine = 19,
    SunLauncher = 20,
    CoralSiegeGun = 21,
    PirateShotgun = 22,
}
