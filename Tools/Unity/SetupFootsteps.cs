using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

// Настраивает звуки шагов и приземления персонажа по типам блоков и материалов через Unity Editor API:
//  1. обновляет импорт клипов и заполняет в Assets/Settings/GameAudioSettings.asset 13 банков шагов (по 6 вариантов) и 3 банка приземлений;
//  2. на префаб PlayerSurvivor вешает CharacterFootsteps со ссылкой на GameAudioSettings.asset
//     и очищает стандартные однообразные шаги у ThirdPersonController;
//  3. снимает устаревшие переопределения шагов на варианте PlayerSurvivor8b8745d5 и в сценах (Base, Raid, SampleScene, SurvivorPlayground).
// Повторный запуск безопасен.
// Запуск: unity command run_script --file Tools/Unity/SetupFootsteps.cs --project-path "D:\Game Tactick"
public static class SetupFootsteps
{
    const string AudioFolder = "Assets/Audio/Footsteps";
    const string AudioSettingsPath = "Assets/Settings/GameAudioSettings.asset";
    const string PrefabPath = "Assets/Characters/Survivor/PlayerSurvivor.prefab";
    const string VariantPath = "Assets/Characters/Survivor/PlayerSurvivor8b8745d5.prefab";
    static readonly string[] ScenePaths =
    {
        "Assets/Scenes/Base.unity", "Assets/Scenes/Raid.unity", "Assets/Scenes/SampleScene.unity",
        "Assets/Scenes/SurvivorPlayground.unity",
    };

    public static string Main()
    {
        var log = new StringBuilder();
        AssetDatabase.Refresh();

        var settings = AssetDatabase.LoadAssetAtPath<GameAudioSettings>(AudioSettingsPath);
        bool created = settings == null;
        if (created)
        {
            settings = ScriptableObject.CreateInstance<GameAudioSettings>();
            AssetDatabase.CreateAsset(settings, AudioSettingsPath);
        }

        var settingsSo = new SerializedObject(settings);
        // Значения громкости и 3D-затухания задаём только при создании ассета, чтобы не затирать ручной баланс из инспектора.
        if (created)
        {
            settingsSo.FindProperty("footstepVolume").floatValue = 0.18f;
            settingsSo.FindProperty("walkVolumeScale").floatValue = 0.82f;
            settingsSo.FindProperty("sprintVolumeScale").floatValue = 1.08f;
            settingsSo.FindProperty("landingVolumeScale").floatValue = 1.22f;
            settingsSo.FindProperty("botFootstepVolume").floatValue = 0.58f;
            settingsSo.FindProperty("footstepPitchVariation").floatValue = 0.055f;
            settingsSo.FindProperty("footstepVolumeVariation").floatValue = 0.08f;
            settingsSo.FindProperty("playerFootstepSpatialBlend").floatValue = 1f;
            settingsSo.FindProperty("playerFootstepMinDistance").floatValue = 2.4f;
            settingsSo.FindProperty("botFootstepMinDistance").floatValue = 3.2f;
            settingsSo.FindProperty("footstepMaxDistance").floatValue = 32f;
        }

        SetBank(settingsSo, "footstepEarth", "Earth", "Land_Soft", 1.00f, log);
        SetBank(settingsSo, "footstepStone", "Stone", "Land_Hard", 0.98f, log);
        SetBank(settingsSo, "footstepWood", "Wood", null, 1.00f, log);
        SetBank(settingsSo, "footstepGrass", "Grass", null, 0.95f, log);
        SetBank(settingsSo, "footstepSand", "Sand", "Land_Soft", 0.96f, log);
        SetBank(settingsSo, "footstepSnow", "Snow", null, 0.92f, log);
        SetBank(settingsSo, "footstepFoliage", "Foliage", null, 0.85f, log);
        SetBank(settingsSo, "footstepMasonry", "Masonry", "Land_Hard", 0.98f, log);
        SetBank(settingsSo, "footstepOre", "Ore", "Land_Hard", 0.98f, log);
        SetBank(settingsSo, "footstepMetal", "Metal", null, 0.96f, log);
        SetBank(settingsSo, "footstepRust", "Rust", null, 0.95f, log);
        SetBank(settingsSo, "footstepTech", "Tech", null, 0.90f, log);
        SetBank(settingsSo, "footstepWater", "Water", "Land_Water", 1.00f, log);

        settingsSo.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(settings);

        var root = PrefabUtility.LoadPrefabContents(PrefabPath);
        var tpc = root.GetComponent<StarterAssets.ThirdPersonController>();
        var tpcSo = new SerializedObject(tpc);
        tpcSo.FindProperty("LandingAudioClip").objectReferenceValue = null;
        tpcSo.FindProperty("FootstepAudioClips").arraySize = 0;
        tpcSo.ApplyModifiedPropertiesWithoutUndo();

        var footsteps = root.GetComponent<CharacterFootsteps>() ?? root.AddComponent<CharacterFootsteps>();
        var fsSo = new SerializedObject(footsteps);
        fsSo.FindProperty("audioSettings").objectReferenceValue = settings;
        fsSo.ApplyModifiedPropertiesWithoutUndo();
        footsteps.enabled = true;

        PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
        PrefabUtility.UnloadPrefabContents(root);
        AssetDatabase.SaveAssets();

        if (AssetDatabase.LoadAssetAtPath<GameObject>(VariantPath) != null)
        {
            var variantRoot = PrefabUtility.LoadPrefabContents(VariantPath);
            bool variantChanged = RevertFootstepOverrides(variantRoot);
            if (variantChanged)
                PrefabUtility.SaveAsPrefabAsset(variantRoot, VariantPath);
            PrefabUtility.UnloadPrefabContents(variantRoot);

            var variant = AssetDatabase.LoadAssetAtPath<GameObject>(VariantPath);
            if (variant.GetComponent<CharacterFootsteps>() == null)
                throw new System.InvalidOperationException("Вариант игрока не унаследовал CharacterFootsteps");
        }

        CleanSceneOverrides(log);

        log.AppendLine($"wired {PrefabPath} -> {AudioSettingsPath}");
        return log.ToString();
    }

    static void CleanSceneOverrides(StringBuilder log)
    {
        foreach (var path in ScenePaths)
        {
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(path) == null)
                continue;
            var scene = SceneManager.GetSceneByPath(path);
            bool wasOpen = scene.isLoaded;
            if (wasOpen && scene.isDirty)
                throw new System.InvalidOperationException($"В сцене {path} есть несохранённые правки: сохраните их и запустите SetupFootsteps снова");
            if (!wasOpen)
                scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);

            int cleaned = 0;
            foreach (var fs in scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<CharacterFootsteps>(true)))
                if (RevertFootstepOverrides(fs.gameObject))
                    cleaned++;

            if (cleaned > 0)
            {
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene);
                log.AppendLine($"scene {path}: reverted overrides on {cleaned} character(s)");
            }
            if (!wasOpen)
                EditorSceneManager.CloseScene(scene, true);
        }
    }

    static bool RevertFootstepOverrides(GameObject target)
    {
        bool changed = false;
        if (target.TryGetComponent<StarterAssets.ThirdPersonController>(out var tpc))
            changed |= RevertOverrides(tpc, "LandingAudioClip", "FootstepAudioClips");
        if (target.TryGetComponent<CharacterFootsteps>(out var fs))
            changed |= RevertOverrides(fs, "audioSettings", "m_Enabled");
        return changed;
    }

    static bool RevertOverrides(Object component, params string[] properties)
    {
        bool changed = false;
        var so = new SerializedObject(component);
        foreach (var name in properties)
        {
            var property = so.FindProperty(name);
            if (property != null && property.prefabOverride)
            {
                PrefabUtility.RevertPropertyOverride(property, InteractionMode.AutomatedAction);
                changed = true;
            }
        }
        return changed;
    }

    static void SetBank(SerializedObject settingsSo, string propertyName, string stepPrefix, string landPrefix, float volume, StringBuilder log)
    {
        var bank = settingsSo.FindProperty(propertyName);
        var steps = bank.FindPropertyRelative("stepClips");
        FillClips(steps, stepPrefix, 6);

        var lands = bank.FindPropertyRelative("landingClips");
        if (string.IsNullOrEmpty(landPrefix))
            lands.arraySize = 0;
        else
            FillClips(lands, landPrefix, 3);

        bank.FindPropertyRelative("volumeMultiplier").floatValue = volume;
        log.AppendLine($"bank {propertyName}: {steps.arraySize} steps, {lands.arraySize} landings");
    }

    static void FillClips(SerializedProperty arrayProp, string prefix, int count)
    {
        arrayProp.arraySize = count;
        for (int i = 0; i < count; i++)
        {
            string path = $"{AudioFolder}/{prefix}_{i + 1:00}.wav";
            var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(path) ?? throw new FileNotFoundException(path);
            arrayProp.GetArrayElementAtIndex(i).objectReferenceValue = clip;
        }
    }
}
