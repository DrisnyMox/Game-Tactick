using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

// Связи верстака в Base. Содержимое строит WorkbenchScreen при первом открытии.
// Запуск после SetupEquipment: unity command run_script --file Tools/Unity/SetupWorkbench.cs
public static class SetupWorkbench
{
    const string ScenePath = "Assets/Scenes/Base.unity";
    const string SpriteFolder = "Assets/Loop/UI/Sprites/";
    const string IconFolder = "Assets/Loop/UI/Icons/";
    const string CanvasName = "Workbench Canvas";

    public static string Main()
    {
        var active = EditorSceneManager.GetActiveScene();
        if (Application.isPlaying || active.isDirty)
            throw new System.InvalidOperationException("Для настройки верстака нужна сохранённая сцена вне Play Mode.");
        var gearIcons = LoadGearIcons();
        var supplyIcons = LoadSupplyIcons();
        var rounded = LoadSprite("Rounded");
        var outline = LoadSprite("Outline");
        var glow = LoadSprite("Glow");
        var scene = active.path == ScenePath ? active : EditorSceneManager.OpenScene(ScenePath);
        var hub = new SerializedObject(Object.FindAnyObjectByType<BaseHub>());
        var root = GameObject.Find(CanvasName);
        if (!root)
            root = new GameObject(CanvasName, typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster),
                typeof(CanvasGroup), typeof(WorkbenchScreen));

        // У старой версии в сцене хранилась вся статическая раскладка. Сохраняем Canvas и ссылки на него.
        foreach (Transform child in root.transform)
            if (child.name is not ("Backdrop" or "Glow" or "Window" or "Result"))
                throw new System.InvalidOperationException($"У верстака есть дополнительный объект {child.name}");
        while (root.transform.childCount > 0)
            Object.DestroyImmediate(root.transform.GetChild(0).gameObject);
        var canvas = root.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 70;
        canvas.pixelPerfect = true;
        var scaler = root.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
        scaler.referenceResolution = new Vector2(1600, 900);
        var screen = root.GetComponent<WorkbenchScreen>();
        var so = new SerializedObject(screen);
        so.FindProperty("canvas").objectReferenceValue = canvas;
        so.FindProperty("group").objectReferenceValue = root.GetComponent<CanvasGroup>();
        so.FindProperty("player").objectReferenceValue = hub.FindProperty("player").objectReferenceValue;
        so.FindProperty("rounded").objectReferenceValue = rounded;
        so.FindProperty("outline").objectReferenceValue = outline;
        so.FindProperty("glow").objectReferenceValue = glow;
        SetArray(so.FindProperty("gearIcons"), gearIcons);
        SetArray(so.FindProperty("supplyIcons"), supplyIcons);
        so.ApplyModifiedPropertiesWithoutUndo();
        hub.FindProperty("workbench").objectReferenceValue = screen;
        hub.ApplyModifiedPropertiesWithoutUndo();
        EditorSceneManager.MarkSceneDirty(scene);
        if (!EditorSceneManager.SaveScene(scene))
            throw new System.InvalidOperationException($"Не удалось сохранить {ScenePath}");
        return $"{CanvasName} в {ScenePath}, связан с BaseHub";
    }

    static Sprite LoadSprite(string name) => AssetDatabase.LoadAssetAtPath<Sprite>(SpriteFolder + name + ".png")
        ?? throw new System.InvalidOperationException($"Нет спрайта {name}. Сначала запусти SetupEquipment.");

    static Sprite[] LoadGearIcons()
    {
        var icons = new Sprite[Gear.All.Length * Gear.QualityCount];
        foreach (var kind in Gear.All)
            for (int q = 0; q < Gear.QualityCount; q++)
            {
                var path = $"{IconFolder}{Gear.Model(kind)}_{(GearQuality)q}.png";
                icons[(int)kind * Gear.QualityCount + q] = AssetDatabase.LoadAssetAtPath<Sprite>(path)
                    ?? throw new System.InvalidOperationException($"нет иконки {path}: сначала SetupEquipment.cs");
            }
        return icons;
    }

    static Sprite[] LoadSupplyIcons()
    {
        var icons = new Sprite[Items.Count];
        foreach (var recipe in Recipe.All)
        {
            var path = $"{IconFolder}Supply_{recipe.result}.png";
            icons[(int)recipe.result] = AssetDatabase.LoadAssetAtPath<Sprite>(path)
                ?? throw new System.InvalidOperationException($"Не найдена иконка припасов {path}");
        }
        return icons;
    }

    static void SetArray<T>(SerializedProperty list, T[] items) where T : Object
    {
        list.arraySize = items.Length;
        for (int i = 0; i < items.Length; i++)
            list.GetArrayElementAtIndex(i).objectReferenceValue = items[i];
    }
}
