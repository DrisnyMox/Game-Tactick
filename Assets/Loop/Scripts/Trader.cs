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

    // Знак изменения склада противоположен знаку изменения баланса. Отмена проводит обратную сделку.
    internal readonly struct Deal
    {
        public readonly ItemId item;
        public readonly int units, credits;

        public Deal(ItemId item, int units, int credits)
        {
            this.item = item;
            this.units = units;
            this.credits = credits;
        }

        public Deal Reverse() => new(item, -units, -credits);

        public bool TrySave()
        {
            var p = Profile.Current;
            int stock = p.stash[item], balance = p.credits;
            long after = (long)stock + units, funds = (long)balance + credits;
            if (units == 0 || after < 0 || after > int.MaxValue || funds < 0 || funds > int.MaxValue)
                return false;
            p.stash[item] = (int)after;
            p.credits = (int)funds;
            try
            {
                Profile.Save();
                return true;
            }
            catch
            {
                p.stash[item] = stock;
                p.credits = balance;
                throw;
            }
        }
    }
}
