using UnityEngine;

/// <summary>
/// Свойства предметов: имя на экране, цена у торговца, вес в рюкзаке, какой блок арены даёт материал.
/// Вес есть только у материалов: рюкзак ограничивает их число, припасы места не занимают.
/// </summary>
public static class Items
{
    /// <summary>Длина массивов с индексами ItemId, включая пропуски старых сохранений. Для перебора — All.</summary>
    public const int Count = (int)ItemId.LauncherAmmo + 1;
    public static readonly ItemId[] All = (ItemId[])System.Enum.GetValues(typeof(ItemId));

    struct Info
    {
        public string name;
        public string shortName, compatible;
        public int pack;
        // Сколько торговец платит за штуку; 0 — не покупает
        public int sellPrice;
        public int weight;
        // Сколько выбитых вокселей дают одну штуку материала
        public int voxelsPerUnit;
        public Color color;
    }

    static readonly Info[] info = new Info[Count];

    static Items()
    {
        info[(int)ItemId.Wood] = new() { name = "Дерево", sellPrice = 1, weight = 1, voxelsPerUnit = 6, color = new Color(0.62f, 0.42f, 0.24f) };
        info[(int)ItemId.Stone] = new() { name = "Камень", sellPrice = 1, weight = 1, voxelsPerUnit = 8, color = new Color(0.62f, 0.62f, 0.62f) };
        info[(int)ItemId.Scrap] = new() { name = "Металлолом", sellPrice = 3, weight = 1, voxelsPerUnit = 4, color = new Color(0.82f, 0.48f, 0.3f) };
        info[(int)ItemId.Tech] = new() { name = "Электроника", sellPrice = 10, weight = 1, voxelsPerUnit = 3, color = new Color(0.35f, 0.85f, 0.95f) };
        info[(int)ItemId.RifleAmmo] = new() { name = "Винтовочные патроны", shortName = "Винтовочные",
            compatible = "Винтовка и карабин", pack = 30, color = new Color(1f, 0.81f, 0.44f) };
        info[(int)ItemId.HeavyAmmo] = new() { name = "Тяжёлые патроны", shortName = "Тяжёлые",
            compatible = "Осадное орудие", pack = 15, color = new Color(0.4f, 0.76f, 1f) };
        info[(int)ItemId.ShotgunAmmo] = new() { name = "Дробь", compatible = "Дробовик",
            pack = 8, color = new Color(1f, 0.43f, 0.33f) };
        info[(int)ItemId.LauncherAmmo] = new() { name = "Гранатомётные выстрелы", shortName = "Гранатомётные",
            compatible = "Гранатомёт", pack = 3, color = new Color(0.91f, 0.9f, 0.34f) };
        info[(int)ItemId.Medkit] = new() { name = "Аптечка", sellPrice = 5, color = new Color(0.95f, 0.4f, 0.4f) };
        info[(int)ItemId.Grenade] = new() { name = "Граната", sellPrice = 6, color = new Color(0.55f, 0.75f, 0.35f) };
    }

    internal static int Index(ItemId id)
    {
        if ((uint)id >= Count || info[(int)id].name == null)
            throw new System.ArgumentOutOfRangeException(nameof(id), id, "Такого предмета нет в каталоге.");
        return (int)id;
    }

    public static string Name(ItemId id) => info[Index(id)].name;
    public static string ShortName(ItemId id) => info[Index(id)].shortName ?? Name(id);
    public static string Compatible(ItemId id) => info[Index(id)].compatible;
    public static bool IsAmmo(ItemId id) => info[Index(id)].pack > 0;
    public static int PackSize(ItemId id) => IsAmmo(id) ? info[(int)id].pack : 1;

    public static ItemId AmmoFor(GearKind weapon) => weapon switch
    {
        GearKind.ScrapRifle or GearKind.NomadCarbine => ItemId.RifleAmmo,
        GearKind.CoralSiegeGun => ItemId.HeavyAmmo,
        GearKind.PirateShotgun => ItemId.ShotgunAmmo,
        GearKind.SunLauncher => ItemId.LauncherAmmo,
        _ => throw new System.ArgumentOutOfRangeException(nameof(weapon), weapon, "Не задан тип боеприпасов.")
    };
    public static int SellPrice(ItemId id) => info[Index(id)].sellPrice;
    public static int Weight(ItemId id) => info[Index(id)].weight;
    public static Color Tint(ItemId id) => info[Index(id)].color;
    public static int VoxelsPerUnit(ItemId id) => info[Index(id)].voxelsPerUnit;

    public static bool IsMaterial(ItemId id) => id >= ItemId.Wood && id <= ItemId.Tech;
    /// <summary>Снаряжение: его берут со склада в вылазку</summary>
    public static bool IsGear(ItemId id) => IsAmmo(id) || id is ItemId.Medkit or ItemId.Grenade;

    /// <summary>
    /// Какой материал даёт выбитый блок. Камень и бетон — камень, ржавчина и железо — металлолом, электроника —
    /// электроника (руда на арене RTS — тоже). Трава, песок, земля и листья не дают ничего
    /// </summary>
    public static bool FromBlock(byte block, out ItemId item)
    {
        switch (block)
        {
            case VoxelBlocks.Wood:
                item = ItemId.Wood;
                return true;
            case VoxelBlocks.Stone:
            case VoxelBlocks.Wall:
                item = ItemId.Stone;
                return true;
            case VoxelBlocks.Rust:
            case VoxelBlocks.Metal:
            case VoxelBlocks.IronOre:
                item = ItemId.Scrap;
                return true;
            case VoxelBlocks.Tech:
            case VoxelBlocks.GoldOre:
                item = ItemId.Tech;
                return true;
            default:
                item = default;
                return false;
        }
    }
}
