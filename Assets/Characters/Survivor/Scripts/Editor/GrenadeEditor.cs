using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine.UIElements;

[CustomEditor(typeof(Grenade)), CanEditMultipleObjects]
public sealed class GrenadeEditor : Editor
{
    public override VisualElement CreateInspectorGUI()
    {
        var root = new VisualElement();
        InspectorElement.FillDefaultInspector(root, serializedObject, this);
        root.Query<PropertyField>().ForEach(field =>
        {
            string description = serializedObject.FindProperty(field.bindingPath).tooltip;
            if (string.IsNullOrEmpty(description)) return;

            // Сокращённая подпись Unity подменяет подсказку полным именем поля.
            // Возвращаем описание до того, как запрос дойдёт до подписи или редактора значения.
            field.RegisterCallback<TooltipEvent>(evt =>
            {
                evt.tooltip = description;
                evt.rect = field.worldBound;
                evt.StopPropagation();
            }, TrickleDown.TrickleDown);
        });
        return root;
    }
}
