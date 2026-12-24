using UnityEngine;
using UnityEngine.UI;
using static BaseScreenUI;

/// <summary>Место в сетке рецептов. Рамка обозначает выбор, цвет самой кнопки — наведение и фокус.</summary>
public class WorkbenchCardView : MonoBehaviour
{
    public Button Button { get; private set; }
    Image icon, frame, marker;
    Text title, count, status, selection;

    internal void Build(WorkbenchScreen screen, Button button)
    {
        Button = button;
        var rect = (RectTransform)transform;
        frame = screen.Plate("Selection", rect, new Rect(0, 0, 286, 230), Border, true);
        marker = Block("Selected", rect, new Rect(0, 14, 5, 202), WorkbenchScreen.Aqua);
        selection = Label("Selected recipe", rect, new Rect(13, 7, 105, 28), "Выбрано", 18, WorkbenchScreen.Aqua, bold: true);
        icon = WorkbenchScreen.ItemIcon(rect, default);
        icon.rectTransform.pivot = Vector2.one * 0.5f;
        gameObject.AddComponent<WorkbenchFeedback>().Bind(button, icon.rectTransform, true);
        title = Label("Name", rect, default, "", 21, Ink, TextAnchor.MiddleCenter, true, true);
        count = Label("Count", rect, new Rect(12, 7, 262, 28), "", 18, Muted, TextAnchor.MiddleRight);
        status = Label("Availability", rect, default, "", 19, Ink, TextAnchor.MiddleCenter);
    }

    internal void Show(int index, bool single, float height, Sprite sprite, string itemName, int amount, string stock, bool can, bool selected)
    {
        var rect = (RectTransform)transform;
        float width = single ? 584 : 286;
        rect.sizeDelta = new Vector2(width, height);
        selection.enabled = selected;
        count.rectTransform.sizeDelta = new Vector2(width - 24, 28);
        rect.anchoredPosition = new Vector2(340 + 298 * (index % 2), -164 - (index / 2) * (height + 10));
        frame.rectTransform.sizeDelta = rect.sizeDelta;
        frame.color = selected ? WorkbenchScreen.Aqua : Border;
        marker.enabled = selected;
        marker.rectTransform.sizeDelta = new Vector2(5, height - 28);
        float side = single ? 372 : height - 124;
        icon.rectTransform.sizeDelta = Vector2.one * side;
        icon.rectTransform.anchoredPosition = new Vector2(width * 0.5f, -32 - side * 0.5f);
        icon.sprite = sprite;
        title.rectTransform.anchoredPosition = new Vector2(10, 88 - height);
        title.rectTransform.sizeDelta = new Vector2(width - 20, 52);
        title.text = amount > 1 ? $"{itemName} ×{amount}" : itemName;
        count.text = stock;
        status.rectTransform.anchoredPosition = new Vector2(6, 36 - height);
        status.rectTransform.sizeDelta = new Vector2(width - 12, 28);
        status.text = can ? "Можно сделать" : "Не хватает материалов";
        status.color = can ? WorkbenchScreen.Aqua : WorkbenchScreen.Risk;
    }
}
