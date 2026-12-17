using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

// Вертикальный срез: база → вылазка → эвакуация → база.
//  1. на префаб PlayerSurvivor вешает Backpack (рюкзак есть у всех персонажей);
//  2. материалы в Assets/Loop/Materials: луч и кольцо эвакуации, мешок, ящик, чертёж, остров базы;
//  3. сцена Raid — копия SampleScene (если её ещё нет): без союзников, ArenaPlayerSpawn заменён на RaidDirector,
//     враги стали рейдерами (ShooterBot.raider) с именами Raider 1..5, карта — остров (ArenaShape.Island, биом Tropic);
//  4. сцена Base — копия SampleScene без арены, ботов, экрана загрузки и ленты убийств: игрок с камерой, свет,
//     меню настроек, счётчик FPS. Остров, склад, торговец, верстак и причал собираются заново на каждом запуске
//     (корень Island), BaseHub получает игрока и места;
//  5. в Build Settings первыми идут Base и Raid.
// Скрипт можно запускать повторно. Открытая сцена с несохранёнными правками — ошибка.
// Запуск: unity command run_script --file Tools/Unity/SetupLoop.cs --project-path "<путь к проекту>"
public static class SetupLoop
{
    const string SamplePath = "Assets/Scenes/SampleScene.unity";
    const string RaidPath = "Assets/Scenes/Raid.unity";
    const string BasePath = "Assets/Scenes/Base.unity";
    const string PrefabPath = "Assets/Characters/Survivor/PlayerSurvivor.prefab";
    const string MaterialDir = "Assets/Loop/Materials";
    // Корни SampleScene, которые в срезе не нужны: модели из ранних опытов
    static readonly string[] Leftovers = { "Survivor", "20261110020344_88090e64", "SurvivorRigged" };

    static readonly StringBuilder log = new();

    public static string Main()
    {
        log.Clear();
        var active = EditorSceneManager.GetActiveScene();
        if (active.isDirty)
            throw new System.InvalidOperationException($"В сцене {active.path} есть несохранённые правки: сохраните их и запустите снова");

        SetupPrefab();
        var materials = SetupMaterials();
        SetupRaid(materials);
        SetupBase(materials);
        SetupBuildSettings();
        return log.ToString();
    }

    // ---------- 1. Префаб ----------

    static void SetupPrefab()
    {
        var root = PrefabUtility.LoadPrefabContents(PrefabPath);
        if (root.GetComponent<Backpack>() == null)
        {
            root.AddComponent<Backpack>();
            PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            log.AppendLine("prefab: Backpack added");
        }
        PrefabUtility.UnloadPrefabContents(root);
    }

    // ---------- 2. Материалы ----------

    static Dictionary<string, Material> SetupMaterials()
    {
        if (!AssetDatabase.IsValidFolder(MaterialDir))
        {
            AssetDatabase.CreateFolder("Assets/Loop", "Materials");
        }
        var m = new Dictionary<string, Material>
        {
            ["Beam"] = Transparent("ExtractionBeam", new Color(0.35f, 1f, 0.45f, 0.35f)),
            ["Ring"] = Transparent("ExtractionRing", new Color(0.45f, 1f, 0.55f, 0.55f)),
            ["Bag"] = Lit("LootBag", new Color(0.32f, 0.36f, 0.22f), 0.2f, null),
            ["Crate"] = Lit("LootCrate", new Color(0.55f, 0.36f, 0.18f), 0.15f, null),
            ["Blueprint"] = Lit("LootBlueprint", new Color(0.25f, 0.55f, 1f), 0.5f, new Color(0.15f, 0.4f, 1f) * 1.5f),
            ["Sand"] = Lit("BaseSand", new Color(0.86f, 0.78f, 0.56f), 0.05f, null),
            ["Sea"] = Lit("BaseSea", new Color(0.12f, 0.45f, 0.55f), 0.9f, null),
            ["Ocean"] = Lit("RaidOcean", new Color(0.2f, 0.7f, 0.76f), 0.9f, null),
            ["Wood"] = Lit("BaseWood", new Color(0.5f, 0.34f, 0.2f), 0.15f, null),
            ["DarkWood"] = Lit("BaseDarkWood", new Color(0.32f, 0.21f, 0.13f), 0.15f, null),
            ["Metal"] = Lit("BaseMetal", new Color(0.45f, 0.48f, 0.5f), 0.6f, null),
            ["Cloth"] = Lit("BaseCloth", new Color(0.75f, 0.25f, 0.2f), 0.1f, null),
            ["Leaves"] = Lit("BaseLeaves", new Color(0.25f, 0.55f, 0.22f), 0.1f, null),
            ["Signal"] = Lit("BaseSignal", new Color(0.35f, 1f, 0.45f), 0.3f, new Color(0.3f, 1f, 0.4f) * 2f),
        };
        AssetDatabase.SaveAssets();
        return m;
    }

    static Material Lit(string name, Color color, float smoothness, Color? emission)
    {
        var material = LoadOrCreate(name, "Universal Render Pipeline/Lit");
        material.SetColor("_BaseColor", color);
        material.SetFloat("_Smoothness", smoothness);
        if (emission != null)
        {
            material.EnableKeyword("_EMISSION");
            material.SetColor("_EmissionColor", emission.Value);
            material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
        }
        EditorUtility.SetDirty(material);
        return material;
    }

    // Полупрозрачный Unlit без теней и записи глубины: луч видно издалека сквозь деревья
    static Material Transparent(string name, Color color)
    {
        var material = LoadOrCreate(name, "Universal Render Pipeline/Unlit");
        material.SetColor("_BaseColor", color);
        material.SetFloat("_Surface", 1f);
        material.SetFloat("_Blend", 0f);
        material.SetFloat("_Cull", (float)CullMode.Off);
        material.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
        material.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
        material.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
        material.SetFloat("_DstBlendAlpha", (float)BlendMode.OneMinusSrcAlpha);
        material.SetFloat("_ZWrite", 0f);
        material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        material.SetOverrideTag("RenderType", "Transparent");
        material.renderQueue = (int)RenderQueue.Transparent;
        EditorUtility.SetDirty(material);
        return material;
    }

    static Material LoadOrCreate(string name, string shader)
    {
        string path = $"{MaterialDir}/{name}.mat";
        var material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material != null)
            return material;
        material = new Material(Shader.Find(shader)) { name = name };
        AssetDatabase.CreateAsset(material, path);
        log.AppendLine($"material {path}");
        return material;
    }

    // ---------- 3. Вылазка ----------

    static void SetupRaid(Dictionary<string, Material> materials)
    {
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(RaidPath) == null)
        {
            AssetDatabase.CopyAsset(SamplePath, RaidPath);
            log.AppendLine($"{RaidPath} copied from {SamplePath}");
        }
        var scene = EditorSceneManager.OpenScene(RaidPath, OpenSceneMode.Single);

        DeleteRoots(r => r.name.StartsWith("Ally") || Leftovers.Contains(r.name));

        var arena = Object.FindObjectsByType<VoxelArena>().Single();
        var spawn = arena.GetComponent<ArenaPlayerSpawn>();
        if (spawn != null)
            Object.DestroyImmediate(spawn);

        var player = FindPlayer();
        var director = arena.GetComponent<RaidDirector>();
        if (director == null)
            director = arena.gameObject.AddComponent<RaidDirector>();
        var so = new SerializedObject(director);
        so.FindProperty("player").objectReferenceValue = player.GetComponent<CharacterHealth>();
        so.FindProperty("beamMaterial").objectReferenceValue = materials["Beam"];
        so.FindProperty("ringMaterial").objectReferenceValue = materials["Ring"];
        so.FindProperty("bagMaterial").objectReferenceValue = materials["Bag"];
        so.FindProperty("crateMaterial").objectReferenceValue = materials["Crate"];
        so.FindProperty("blueprintMaterial").objectReferenceValue = materials["Blueprint"];
        so.FindProperty("oceanMaterial").objectReferenceValue = materials["Ocean"];
        SetCacheFeedback(so);
        so.ApplyModifiedPropertiesWithoutUndo();

        // Карта вылазки — остров в тропиках (Бирюзовые Пределы)
        var aso = new SerializedObject(arena);
        aso.FindProperty("generation.shape").enumValueIndex = (int)ArenaShape.Island;
        aso.FindProperty("generation.biome").enumValueIndex = (int)ArenaBiomeChoice.Tropic;
        aso.ApplyModifiedPropertiesWithoutUndo();
        so.ApplyModifiedPropertiesWithoutUndo();

        int n = 0;
        foreach (var bot in Object.FindObjectsByType<ShooterBot>().OrderBy(b => b.name))
        {
            bot.name = $"Raider {++n}";
            var bso = new SerializedObject(bot);
            bso.FindProperty("raider").boolValue = true;
            bso.ApplyModifiedPropertiesWithoutUndo();
        }

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        log.AppendLine($"raid: {n} raiders, director on {arena.name}");
    }

    static void SetCacheFeedback(SerializedObject director)
    {
        var sparks = RequiredAsset<Material>("Assets/ThirdParty/Invector/Shooter/Scripts/DecalManager/BulletEffect/Resources/materials/MetalSparkBunch.mat");
        var glow = RequiredAsset<Texture2D>("Assets/Loop/UI/Sprites/Glow.png");
        const string flashPath = MaterialDir + "/RaidCacheFlash.mat";
        var flash = AssetDatabase.LoadAssetAtPath<Material>(flashPath);
        if (!flash)
        {
            flash = new Material(sparks) { name = "RaidCacheFlash" };
            flash.SetTexture("_BaseMap", glow);
            AssetDatabase.CreateAsset(flash, flashPath);
        }

        director.FindProperty("cacheSparkMaterial").objectReferenceValue = sparks;
        director.FindProperty("cacheFlashMaterial").objectReferenceValue = flash;
        director.FindProperty("lootCardGlow").objectReferenceValue = glow;
        director.FindProperty("cacheOpenSound").objectReferenceValue = RequiredAsset<AudioClip>("Assets/Audio/Generated/RaidCacheOpen.wav");
        director.FindProperty("cacheRewardSound").objectReferenceValue = RequiredAsset<AudioClip>("Assets/Audio/Generated/RaidCacheReward.wav");
        director.FindProperty("cacheRareRewardSound").objectReferenceValue = RequiredAsset<AudioClip>("Assets/Audio/Generated/RaidCacheRareReward.wav");
        var icons = director.FindProperty("lootGearIcons");
        icons.arraySize = Gear.All.Length * Gear.QualityCount;
        foreach (var kind in Gear.All)
        {
            for (int q = 0; q < Gear.QualityCount; q++)
            {
                var icon = RequiredAsset<Sprite>($"Assets/Loop/UI/Icons/{Gear.Model(kind)}_{(GearQuality)q}.png");
                icons.GetArrayElementAtIndex((int)kind * Gear.QualityCount + q).objectReferenceValue = icon;
            }
        }
    }

    static T RequiredAsset<T>(string path) where T : UnityEngine.Object =>
        AssetDatabase.LoadAssetAtPath<T>(path) is { } asset && asset
            ? asset
            : throw new System.InvalidOperationException($"Не найден ассет для ценного ящика: {path}");

    // ---------- 4. База ----------

    static void SetupBase(Dictionary<string, Material> materials) => BaseSceneBuilder.Build(materials, log);

    // ---------- Общее ----------

    // Игрок — стрелок без бота
    static GameObject FindPlayer() =>
        Object.FindObjectsByType<SurvivorShooter>().Single(s => !s.BotControlled).gameObject;

    static void DeleteRoots(System.Func<GameObject, bool> match)
    {
        foreach (var root in EditorSceneManager.GetActiveScene().GetRootGameObjects())
            if (match(root))
                Object.DestroyImmediate(root);
    }

    static void SetupBuildSettings()
    {
        var scenes = EditorBuildSettings.scenes.Where(s => s.path != BasePath && s.path != RaidPath).ToList();
        scenes.Insert(0, new EditorBuildSettingsScene(RaidPath, true));
        scenes.Insert(0, new EditorBuildSettingsScene(BasePath, true));
        EditorBuildSettings.scenes = scenes.ToArray();
        log.AppendLine("build: " + string.Join(", ", scenes.Select(s => s.path)));
    }
}
