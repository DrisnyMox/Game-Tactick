/// <summary>Что торговец продаёт за кредиты</summary>
public static class Trader
{
    public static readonly (ItemId item, int amount, int price)[] Offers =
    {
        (ItemId.RifleAmmo, Items.PackSize(ItemId.RifleAmmo), 12),
        (ItemId.HeavyAmmo, Items.PackSize(ItemId.HeavyAmmo), 18),
        (ItemId.ShotgunAmmo, Items.PackSize(ItemId.ShotgunAmmo), 10),
        (ItemId.LauncherAmmo, Items.PackSize(ItemId.LauncherAmmo), 24),
        (ItemId.Medkit, 1, 15),
    };
}
