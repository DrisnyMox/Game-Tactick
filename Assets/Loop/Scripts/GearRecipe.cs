/// <summary>Рецепт верстака для части снаряжения: материалы со склада, часть — в профиль (Profile.gear)</summary>
public sealed class GearRecipe
{
    public GearKind result;
    public (ItemId item, int count)[] cost;

    // Ткани в игре пока нет: части шьются из того, что есть. Базовый набор дешевле кочевников: серый у каждого и так
    // есть бесплатно, крафт даёт его в цвете выше серого
    public static readonly GearRecipe[] All =
    {
        new() { result = GearKind.ClothChest, cost = new[] { (ItemId.Wood, 3), (ItemId.Scrap, 2) } },
        new() { result = GearKind.ClothBoots, cost = new[] { (ItemId.Wood, 2), (ItemId.Scrap, 2) } },
        new() { result = GearKind.ClothPantsRope, cost = new[] { (ItemId.Wood, 3), (ItemId.Scrap, 1) } },
        new() { result = GearKind.ClothGloves, cost = new[] { (ItemId.Wood, 2), (ItemId.Scrap, 1) } },
        new() { result = GearKind.NomadChest, cost = new[] { (ItemId.Wood, 6), (ItemId.Scrap, 4), (ItemId.Tech, 1) } },
        new() { result = GearKind.NomadBoots, cost = new[] { (ItemId.Wood, 4), (ItemId.Scrap, 3) } },
        new() { result = GearKind.NomadPants, cost = new[] { (ItemId.Wood, 5), (ItemId.Scrap, 3) } },
        new() { result = GearKind.NomadGloves, cost = new[] { (ItemId.Wood, 3), (ItemId.Scrap, 2) } },
        // ствол старого мира: металл и электроника прицела и светящихся линий, дороже любой части кочевников
        new() { result = GearKind.NomadCarbine, cost = new[] { (ItemId.Scrap, 10), (ItemId.Tech, 3) } },
        // Культ Солнца: латунь и солнечные панели старого мира - металлолом и электроника
        new() { result = GearKind.SunPants, cost = new[] { (ItemId.Wood, 4), (ItemId.Scrap, 4), (ItemId.Tech, 2) } },
        // латуни и панелей больше, чем у штанов: два диска, ворот и наплечник
        new() { result = GearKind.SunChest, cost = new[] { (ItemId.Wood, 4), (ItemId.Scrap, 6), (ItemId.Tech, 3) } },
        // латуни меньше, чем у штанов: накладки на носке и одно солнце с панелью
        new() { result = GearKind.SunShoes, cost = new[] { (ItemId.Wood, 3), (ItemId.Scrap, 3), (ItemId.Tech, 1) } },
        // ткани мало, латунь - обруч с диском и лучи
        new() { result = GearKind.SunHead, cost = new[] { (ItemId.Wood, 2), (ItemId.Scrap, 4), (ItemId.Tech, 1) } },
        // ткани больше, чем у кочевника, латунь - панель на тыльной стороне, бляха и кант
        new() { result = GearKind.SunGloves, cost = new[] { (ItemId.Wood, 3), (ItemId.Scrap, 3), (ItemId.Tech, 1) } },
        // гранатомёт: латунный корпус и барабан - металлолом, солнечные панели, прицел и светящиеся снаряды -
        // электроника; дороже карабина кочевника
        new() { result = GearKind.SunLauncher, cost = new[] { (ItemId.Scrap, 12), (ItemId.Tech, 4) } },
        // Корпорация «Атлантис» - самый дорогой комплект: серебряные пластины - металлолом, бирюзовый свет - электроника
        new() { result = GearKind.AtlantisPants, cost = new[] { (ItemId.Wood, 3), (ItemId.Scrap, 6), (ItemId.Tech, 4) } },
        // серебра больше, чем у штанов: две пластины и два наплечника; свет - линии по всему жилету и круг на груди
        new() { result = GearKind.AtlantisChest, cost = new[] { (ItemId.Wood, 3), (ItemId.Scrap, 8), (ItemId.Tech, 5) } },
        // ткани нет: корпус и окантовка - металлолом, светящийся визор и линии - электроника
        new() { result = GearKind.AtlantisHead, cost = new[] { (ItemId.Wood, 1), (ItemId.Scrap, 6), (ItemId.Tech, 4) } },
        // серебра меньше, чем у штанов: пластины на подъёме, носке и пятке; свет - одна полоса по подошве
        new() { result = GearKind.AtlantisBoots, cost = new[] { (ItemId.Wood, 2), (ItemId.Scrap, 5), (ItemId.Tech, 2) } },
        // серебряный наруч до локтя и пластины на пальцах - металлолом; свет - полоса на наруче и шестигранник
        new() { result = GearKind.AtlantisGloves, cost = new[] { (ItemId.Wood, 2), (ItemId.Scrap, 5), (ItemId.Tech, 3) } },
        new() { result = GearKind.CoralSiegeGun, cost = new[] { (ItemId.Scrap, 18), (ItemId.Tech, 8) } },
        new() { result = GearKind.PirateShotgun, cost = new[] { (ItemId.Scrap, 11), (ItemId.Tech, 3) } },
    };
}
