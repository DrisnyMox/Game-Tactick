using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>Наведение, фокус и нажатие двигают только иконку или подпись. Кнопка остаётся на месте.</summary>
public sealed class WorkbenchFeedback : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler,
    IPointerDownHandler, IPointerUpHandler, ISelectHandler, IDeselectHandler
{
    Button button;
    RectTransform visual;
    bool icon, hover, focus, held;
    float scale = 1;

    internal void Bind(Button owner, RectTransform target, bool item = false)
    {
        button = owner;
        visual = target;
        icon = item;
    }

    public void OnPointerEnter(PointerEventData e) => hover = true;
    public void OnPointerExit(PointerEventData e) => hover = false;
    public void OnPointerDown(PointerEventData e) => held = e.button == PointerEventData.InputButton.Left;
    public void OnPointerUp(PointerEventData e) => held = false;
    public void OnSelect(BaseEventData e) => focus = e is not PointerEventData;
    public void OnDeselect(BaseEventData e) => focus = false;

    void OnDisable()
    {
        hover = focus = held = false;
        scale = 1;
        visual.localScale = Vector3.one;
    }

    void LateUpdate()
    {
        bool active = (hover || focus) && button.IsInteractable();
        float target = !active ? 1 : held ? 0.94f : icon ? 1.065f : 1;
        if (scale == target)
            return;
        scale = Mathf.MoveTowards(scale, target, Time.unscaledDeltaTime * (held ? 3.5f : 0.92f));
        visual.localScale = Vector3.one * scale;
    }
}
