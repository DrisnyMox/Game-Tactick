using UnityEngine.EventSystems;
using UnityEngine.UI;

internal interface ITransactionScreen
{
    uint ViewRevision { get; }
    bool CancelRequested { get; }
}

/// <summary>На переиспользуемой кнопке клик действителен только в том состоянии, где он начался.</summary>
public sealed class WorkbenchButton : Button
{
    internal ITransactionScreen Screen { get; set; }
    uint pressedRevision;
    int? pressedPointer;

    public override void OnPointerDown(PointerEventData e)
    {
        if (e.button == PointerEventData.InputButton.Left)
        {
            pressedPointer = IsInteractable() ? e.pointerId : null;
            pressedRevision = Screen.ViewRevision;
        }
        base.OnPointerDown(e);
    }

    // Input System вычисляет isClick до OnPointerUp, поэтому отменять нажатие нужно здесь.
    public override void OnPointerClick(PointerEventData e)
    {
        if (e.button != PointerEventData.InputButton.Left || pressedPointer != e.pointerId)
            return;
        pressedPointer = null;
        if (pressedRevision == Screen.ViewRevision && !Screen.CancelRequested)
            base.OnPointerClick(e);
    }

    public override void OnSubmit(BaseEventData e)
    {
        if (!Screen.CancelRequested)
            base.OnSubmit(e);
    }

    protected override void OnDisable()
    {
        pressedPointer = null;
        base.OnDisable();
    }
}
