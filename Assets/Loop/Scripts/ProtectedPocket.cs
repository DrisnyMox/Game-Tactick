using UnityEngine;

/// <summary>Защищённый карман игрока: что из рюкзака не выпадает, если персонажа уничтожат</summary>
public static class ProtectedPocket
{
    /// <summary>До materials штук самого дорогого материала</summary>
    public static ItemCounts Of(ItemCounts items, int materials)
    {
        var pocket = new ItemCounts();
        ItemId best = default;
        int bestPrice = 0;
        foreach (var id in Items.All)
        {
            if (Items.IsMaterial(id) && items[id] > 0 && Items.SellPrice(id) > bestPrice)
            {
                best = id;
                bestPrice = Items.SellPrice(id);
            }
        }
        if (bestPrice > 0)
            pocket[best] = Mathf.Min(materials, items[best]);
        return pocket;
    }
}
