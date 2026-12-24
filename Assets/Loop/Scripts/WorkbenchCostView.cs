using UnityEngine;
using UnityEngine.UI;
using static BaseScreenUI;

/// <summary>Материал на складе, расход за одну попытку и остаток либо недостающее количество.</summary>
public class WorkbenchCostView : MonoBehaviour
{
    Image dot;
    Text material, stock, expense, remaining;

    internal void Build(RectTransform row)
    {
        float h = row.rect.height;
        dot = Block("Tint", row, new Rect(10, (h - 14) * 0.5f, 14, 14), Ink);
        material = Label("Name", row, new Rect(34, 0, 164, h), "", 21, Ink);
        stock = Label("Stock", row, new Rect(200, 0, 108, h), "", 21, Ink, TextAnchor.MiddleRight);
        expense = Label("Expense", row, new Rect(315, 0, 110, h), "", 21, Ink, TextAnchor.MiddleRight);
        remaining = Label("Remaining", row, new Rect(429, 0, 145, h), "", 21, Ink, TextAnchor.MiddleRight, true);
    }

    public void Show(ItemId item, int have, int need)
    {
        dot.color = Items.Tint(item);
        material.text = Items.Name(item);
        stock.text = have.ToString();
        expense.text = $"−{need}";
        remaining.text = have >= need ? (have - need).ToString() : $"Нужно ещё {need - have}";
        remaining.color = have >= need ? WorkbenchScreen.Aqua : WorkbenchScreen.Risk;
    }
}
