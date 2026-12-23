/// <summary>Рецепт верстака: что тратится и что получается</summary>
public sealed class Recipe
{
    public ItemId result;
    public int amount = 1;
    public (ItemId item, int count)[] cost;
    /// <summary>Описание в окне верстака</summary>
    public string about;

    public static readonly Recipe[] All =
    {
        new() { result = ItemId.RifleAmmo, amount = Items.PackSize(ItemId.RifleAmmo), cost = new[] { (ItemId.Scrap, 3), (ItemId.Stone, 2) },
            about = "Для винтовки из металлолома и карабина кочевника. Оба оружия используют один запас." },
        new() { result = ItemId.HeavyAmmo, amount = Items.PackSize(ItemId.HeavyAmmo), cost = new[] { (ItemId.Scrap, 5), (ItemId.Stone, 2) },
            about = "Для кораллового осадного орудия. Три пачки заполняют базовый магазин." },
        new() { result = ItemId.ShotgunAmmo, amount = Items.PackSize(ItemId.ShotgunAmmo), cost = new[] { (ItemId.Scrap, 2), (ItemId.Stone, 3) },
            about = "Для дробовика Пиратов Залива. Один патрон даёт залп из шести дробин." },
        new() { result = ItemId.LauncherAmmo, amount = Items.PackSize(ItemId.LauncherAmmo), cost = new[] { (ItemId.Scrap, 4), (ItemId.Tech, 1) },
            about = "Для гранатомёта Культа Солнца. Ручные гранаты для броска клавишей G изготавливаются отдельно." },
        new() { result = ItemId.Medkit, cost = new[] { (ItemId.Wood, 6), (ItemId.Scrap, 1) },
            about = "Кейс с ампулами и инъектором. На вылазке нажми H, чтобы восстановить здоровье." },
        new() { result = ItemId.Grenade, amount = 2, cost = new[] { (ItemId.Scrap, 4), (ItemId.Stone, 2) },
            about = "Нажми G, чтобы бросить гранату. Через 3 секунды она взорвётся и выбьет воронку." },
    };
}
