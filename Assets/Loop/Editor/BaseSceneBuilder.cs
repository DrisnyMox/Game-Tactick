using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;

/// <summary>
/// Собирает сцену базы: воксельный остров с лагуной и руинами (VoxelArena, ArenaShape.Base)
/// и детализированные 3D-ассеты из Assets/Models/Base с PBR-материалами, коллайдерами и освещением.
/// Скрипт можно запускать повторно; также вызывается из SetupLoop.
/// Запуск: unity command run_script --file Tools/Unity/SetupBase.cs --project-path "&lt;путь&gt;"
/// </summary>
public static class BaseSceneBuilder
{
    const string BaseScenePath = "Assets/Scenes/Base.unity";
    const string SampleScenePath = "Assets/Scenes/SampleScene.unity";
    const string ModelDir = "Assets/Models/Base";
    const string TextureDir = "Assets/Models/Base/Textures";
    const string LoopMaterialDir = "Assets/Loop/Materials";
    const string BaseMaterialDir = "Assets/Loop/Materials/Base";
    const string ArenaMaterialPath = "Assets/VoxelArena/VoxelArena.mat";
    // Вода базы отражает небо базы, поэтому материал свой: его и текстуры делает Tools/Unity/SetupWater.cs
    const string WaterMaterialPath = "Assets/VoxelArena/Water/BaseWater.mat";
    const string AudioSettingsPath = "Assets/Settings/GameAudioSettings.asset";
    const string ChartPath = "Assets/Loop/UI/RaidMap/Chart.png";
    const string IslandPreviewPath = "Assets/Loop/UI/RaidMap/Island.jpg";
    const string TerracesPreviewPath = "Assets/Loop/UI/RaidMap/Terraces.jpg";
    const string JunglePreviewPath = "Assets/Loop/UI/RaidMap/Jungle.jpg";
    const string AtollPreviewPath = "Assets/Loop/UI/RaidMap/RustAtoll.jpg";

    const int ArenaSizeX = 320;
    const int ArenaSizeY = 64;
    const int ArenaSizeZ = 320;
    const float VoxelSize = 0.2260206f;
    const int CellVoxels = 2;

    static readonly string[] PbrSets =
    {
        "BaseWood",
        "BaseDarkWood",
        "BaseRustMetal",
        "BaseContainerRust",
        "BaseCrimsonCloth",
        "BaseCopperBrass",
        "BaseSolarTech",
        "BaseBlueprintBoard",
        "BasePropsAtlas",
    };

    static readonly string[] CutoutPbrSets =
    {
        "BaseBougainvillea",
        "BaseFoliage",
        "BaseThatch",
    };

    static readonly string[] ModelFiles =
    {
        "BasePier",
        "BaseChartTable",
        "BaseBeacon",
        "BaseBoat",
        "BaseStash",
        "BaseWorkbench",
        "BaseTrader",
        "BaseFloraAndHorizon",
    };

    static readonly string[] Leftovers = { "Survivor", "20261110020344_88090e64", "SurvivorRigged" };

    public static string Main()
    {
        var active = EditorSceneManager.GetActiveScene();
        if (active.isDirty)
            throw new InvalidOperationException($"В сцене {active.path} есть несохранённые правки: сохраните их и запустите снова");

        var log = new StringBuilder();
        var loopMaterials = EnsureLoopMaterials();
        Build(loopMaterials, log);
        return log.ToString();
    }

    public static void Build(Dictionary<string, Material> loopMaterials, StringBuilder log)
    {
        AssetDatabase.Refresh();
        var materials = BuildPbrMaterials(loopMaterials, log);
        ImportModels(materials, log);

        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(BaseScenePath) == null)
        {
            AssetDatabase.CopyAsset(SampleScenePath, BaseScenePath);
            log.AppendLine($"{BaseScenePath} скопирована из {SampleScenePath}");
        }

        var scene = EditorSceneManager.OpenScene(BaseScenePath, OpenSceneMode.Single);
        DeleteSceneRoots(r => r.name.StartsWith("Ally") || r.name.StartsWith("Enemy") || Leftovers.Contains(r.name) ||
                              r.name is "Voxel Arena" or "Loading Canvas" or "Combat HUD" or "Island");

        var player = FindPlayer();
        player.transform.SetPositionAndRotation(new Vector3(-0.4f, 0.1f, -1.4f), Quaternion.Euler(0f, 4f, 0f));
        EditorUtility.SetDirty(player.transform);

        var voxelArena = CreateVoxelArena(materials);
        var island = new GameObject("Island").transform;
        BuildOceanAndHorizon(island, materials);

        var exitPos = BuildPierZone(island, out var boat, out var beaconLight);
        var stashPos = BuildStashZone(island);
        var benchPos = BuildWorkbenchZone(island, out var rotor, out var benchLight);
        var traderPos = BuildTraderZone(island, out var traderLanterns);
        PlaceRuinsFlora(island);

        var stations = new List<BaseStation>
        {
            CreateStation(island, "Stash Station", BaseStation.StationKind.Stash, stashPos, -36f, 2.8f),
            CreateStation(island, "Trader Station", BaseStation.StationKind.Trader, traderPos, -72f, 3.4f),
            CreateStation(island, "Workbench Station", BaseStation.StationKind.Workbench, benchPos, 64f, 3.1f),
            CreateStation(island, "Exit Station", BaseStation.StationKind.Exit, exitPos, 0f, 4.2f),
        };

        WireHubAndAmbient(player, voxelArena, stations, boat, rotor, beaconLight, benchLight, traderLanterns);
        ConfigureLightingAndFog(materials["Sky"]);

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        AssetDatabase.SaveAssets();
        log.AppendLine($"base: VoxelArena ({ArenaSizeX}x{ArenaSizeY}x{ArenaSizeZ}) + {stations.Count} stations, FBX & PBR ready");
    }

    static Dictionary<string, Material> EnsureLoopMaterials()
    {
        EnsureFolder("Assets/Loop", "Materials");
        return new Dictionary<string, Material>
        {
            ["Signal"] = EnsureSimpleLit(LoopMaterialDir + "/BaseSignal.mat", new Color(0.35f, 1f, 0.45f), 0.3f, new Color(0.3f, 1f, 0.4f) * 2f),
        };
    }

    static Material EnsureSimpleLit(string path, Color color, float smoothness, Color? emission)
    {
        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat == null)
        {
            mat = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            AssetDatabase.CreateAsset(mat, path);
        }
        mat.SetColor("_BaseColor", color);
        mat.SetFloat("_Smoothness", smoothness);
        if (emission != null)
        {
            mat.EnableKeyword("_EMISSION");
            mat.SetColor("_EmissionColor", emission.Value);
            mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
        }
        EditorUtility.SetDirty(mat);
        return mat;
    }

    static Dictionary<string, Material> BuildPbrMaterials(Dictionary<string, Material> loopMaterials, StringBuilder log)
    {
        EnsureFolder("Assets/Loop/Materials", "Base");
        var lit = Shader.Find("Universal Render Pipeline/Lit");
        if (lit == null)
            throw new InvalidOperationException("Не найден шейдер Universal Render Pipeline/Lit");

        var dict = new Dictionary<string, Material>
        {
            ["BaseSignal"] = loopMaterials["Signal"],
        };

        foreach (var setName in PbrSets)
        {
            int maxSize = setName == "BasePropsAtlas" ? 1024 : 512;
            dict[setName] = CreatePbrMaterial(setName, lit, maxSize, cutout: false);
        }

        foreach (var setName in CutoutPbrSets)
        {
            dict[setName] = CreatePbrMaterial(setName, lit, 512, cutout: true);
        }

        // Карта на столе причала (реальная текстура карты архипелага)
        var chartTex = RequiredAsset<Texture2D>(ChartPath);
        var mapMat = LoadOrCreateMaterial($"{BaseMaterialDir}/BaseMapChart.mat", lit);
        mapMat.SetTexture("_BaseMap", chartTex);
        mapMat.SetColor("_BaseColor", Color.white);
        mapMat.SetFloat("_Smoothness", 0.2f);
        mapMat.SetFloat("_Metallic", 0f);
        EditorUtility.SetDirty(mapMat);
        dict["BaseMapChart"] = mapMat;

        // Тёплый свет ламп в мастерской и у торговца
        var lampMat = LoadOrCreateMaterial($"{BaseMaterialDir}/BaseLamp.mat", lit);
        lampMat.SetColor("_BaseColor", new Color(1f, 0.88f, 0.62f));
        lampMat.SetFloat("_Smoothness", 0.25f);
        lampMat.EnableKeyword("_EMISSION");
        lampMat.SetColor("_EmissionColor", new Color(1f, 0.72f, 0.32f) * 2.6f);
        lampMat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
        EditorUtility.SetDirty(lampMat);
        dict["BaseLamp"] = lampMat;

        dict["DeepSea"] = RequiredAsset<Material>(ArenaMaterialPath);
        dict["Water"] = RequiredAsset<Material>(WaterMaterialPath);

        // Солнечное процедурное тропическое небо с кучевыми облаками на шейдере (резкость без размытой панорамы!)
        var skyShader = Shader.Find("AquaWastes/TropicSkybox");
        if (skyShader == null)
            throw new InvalidOperationException("Не найден шейдер AquaWastes/TropicSkybox");

        var skyMat = LoadOrCreateMaterial($"{BaseMaterialDir}/BaseTropicSky.mat", skyShader);
        skyMat.SetColor("_ZenithColor", new Color(0.16f, 0.48f, 0.90f, 1f));
        skyMat.SetColor("_MidSkyColor", new Color(0.36f, 0.72f, 0.96f, 1f));
        skyMat.SetColor("_HorizonColor", new Color(0.76f, 0.93f, 0.98f, 1f));
        skyMat.SetColor("_SunColor", new Color(1.55f, 1.38f, 1.05f, 1f));
        skyMat.SetColor("_CloudLitColor", new Color(1.48f, 1.46f, 1.38f, 1f));
        skyMat.SetColor("_CloudShadowColor", new Color(0.56f, 0.74f, 0.92f, 1f));
        skyMat.SetFloat("_Exposure", 1.14f);
        skyMat.SetFloat("_CloudCoverage", 0.06f);
        EditorUtility.SetDirty(skyMat);
        dict["Sky"] = skyMat;

        AssetDatabase.SaveAssets();
        log.AppendLine($"materials: {dict.Count} PBR & environment materials ready");
        return dict;
    }

    static Material CreatePbrMaterial(string setName, Shader lit, int maxSize, bool cutout)
    {
        string basePath = $"{TextureDir}/{setName}.png";
        string normalPath = $"{TextureDir}/{setName}_normal.png";
        string metalPath = $"{TextureDir}/{setName}_metallic_smoothness.png";

        var wrap = cutout ? TextureWrapMode.Clamp : TextureWrapMode.Repeat;
        var baseTex = ImportTexture(basePath, true, TextureImporterType.Default, maxSize, wrap, wrap);
        var normTex = ImportTexture(normalPath, false, TextureImporterType.NormalMap, maxSize, wrap, wrap);
        var metalTex = ImportTexture(metalPath, false, TextureImporterType.Default, maxSize, wrap, wrap);

        var mat = LoadOrCreateMaterial($"{BaseMaterialDir}/{setName}.mat", lit);
        mat.SetTexture("_BaseMap", baseTex);
        mat.SetColor("_BaseColor", Color.white);
        mat.SetTexture("_BumpMap", normTex);
        mat.SetFloat("_BumpScale", 1f);
        mat.EnableKeyword("_NORMALMAP");
        mat.SetTexture("_MetallicGlossMap", metalTex);
        mat.EnableKeyword("_METALLICSPECGLOSSMAP");
        mat.SetFloat("_Smoothness", 1f);
        mat.SetFloat("_Metallic", 1f);
        mat.SetFloat("_EnvironmentReflections", 1f);
        mat.SetFloat("_Surface", 0f);

        if (cutout)
        {
            mat.SetFloat("_AlphaClip", 1f);
            mat.SetFloat("_Cutoff", 0.44f);
            mat.EnableKeyword("_ALPHATEST_ON");
            mat.SetOverrideTag("RenderType", "TransparentCutout");
            mat.renderQueue = (int)RenderQueue.AlphaTest;
            mat.SetFloat("_Cull", (float)CullMode.Off);
            mat.doubleSidedGI = true;
        }
        else
        {
            mat.SetFloat("_AlphaClip", 0f);
            mat.DisableKeyword("_ALPHATEST_ON");
            mat.SetOverrideTag("RenderType", "");
            mat.renderQueue = -1;
            bool twoSided = setName is "BaseCrimsonCloth" or "BasePropsAtlas";
            mat.SetFloat("_Cull", (float)(twoSided ? CullMode.Off : CullMode.Back));
            mat.doubleSidedGI = twoSided;
        }

        EditorUtility.SetDirty(mat);
        return mat;
    }

    static void ImportModels(Dictionary<string, Material> materials, StringBuilder log)
    {
        foreach (var modelName in ModelFiles)
        {
            string path = $"{ModelDir}/{modelName}.fbx";
            var importer = AssetImporter.GetAtPath(path) as ModelImporter;
            if (importer == null)
                throw new InvalidOperationException($"Не найден импортёр FBX: {path}");

            importer.globalScale = 1f;
            importer.useFileScale = true;
            importer.animationType = ModelImporterAnimationType.None;
            importer.importAnimation = false;
            importer.importBlendShapes = false;
            importer.importCameras = false;
            importer.importLights = false;
            importer.materialImportMode = ModelImporterMaterialImportMode.ImportViaMaterialDescription;

            foreach (var kv in materials)
            {
                if (kv.Value != null && kv.Key.StartsWith("Base"))
                    importer.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), kv.Key), kv.Value);
            }
            // Контейнер и крыша рубки - бирюзовый металл без повторов (Tools/Unity/SetupWornSurface.cs).
            string teal = modelName switch { "BaseStash" => "BaseContainerTeal", "BaseBoat" => "BaseBoatTeal", _ => null };
            if (teal != null)
                importer.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), "BaseContainerRust"),
                    RequiredAsset<Material>($"Assets/Surfaces/Materials/{teal}.mat"));
            importer.SaveAndReimport();
        }
        log.AppendLine($"fbx: {ModelFiles.Length} models imported and remapped");
    }

    static VoxelArena CreateVoxelArena(Dictionary<string, Material> materials)
    {
        var arenaGo = new GameObject("Voxel Arena");
        float halfWorldX = ArenaSizeX * 0.5f * VoxelSize;
        float halfWorldZ = ArenaSizeZ * 0.5f * VoxelSize;
        // Двор лежит на y = 16 вокселей => сдвиг вниз на 16 * VoxelSize выводит пол двора на world y = 0
        float originY = -(BaseLayout.SeaLevel * CellVoxels) * VoxelSize;
        arenaGo.transform.position = new Vector3(-halfWorldX, originY, -halfWorldZ);

        var arena = arenaGo.AddComponent<VoxelArena>();
        var so = new SerializedObject(arena);
        so.FindProperty("material").objectReferenceValue = RequiredAsset<Material>(ArenaMaterialPath);
        so.FindProperty("waterMaterial").objectReferenceValue = RequiredAsset<Material>(WaterMaterialPath);
        so.FindProperty("audioSettings").objectReferenceValue = RequiredAsset<GameAudioSettings>(AudioSettingsPath);
        so.FindProperty("sizeX").intValue = ArenaSizeX;
        so.FindProperty("sizeY").intValue = ArenaSizeY;
        so.FindProperty("sizeZ").intValue = ArenaSizeZ;
        so.FindProperty("voxelSize").floatValue = VoxelSize;
        so.FindProperty("cellVoxels").intValue = CellVoxels;
        so.FindProperty("generateOnAwake").boolValue = true;
        so.FindProperty("generation.version").intValue = ArenaGenSettings.CurrentVersion;
        so.FindProperty("generation.seed").intValue = 1;
        so.FindProperty("generation.biome").enumValueIndex = (int)ArenaBiomeChoice.Tropic;
        so.FindProperty("generation.shape").enumValueIndex = (int)ArenaShape.Base;
        so.ApplyModifiedPropertiesWithoutUndo();
        return arena;
    }

    static void BuildOceanAndHorizon(Transform island, Dictionary<string, Material> materials)
    {
        float arenaSpan = ArenaSizeX * VoxelSize;
        float half = arenaSpan * 0.5f;
        float far = 1600f;
        // Точно на отметке верхнего вокселя воды (15 из 16 = -VoxelSize), чтобы внешнее море совпадало без шва
        float waterY = -VoxelSize;
        // Песчаное дно на уровне краёв воксельной карты (8 вокселей = -8 * VoxelSize) тем же шейдером VoxelArena
        float bedY = -8f * VoxelSize;

        var oceanRoot = new GameObject("Ocean").transform;
        oceanRoot.SetParent(island, false);

        var waterQuad = EnsureOceanQuadMesh($"{BaseMaterialDir}/BaseWaterQuad.asset", new Color32(VoxelBlocks.SlotWater, 255, 0, 255));
        var bedQuad = EnsureOceanQuadMesh($"{BaseMaterialDir}/BaseBedQuad.asset", new Color32(VoxelBlocks.SlotSand, 255, 0, 255));
        var waterMat = materials["Water"];
        var bedMat = materials["DeepSea"];

        OceanStrip(oceanRoot, "Seabed North", bedQuad, bedMat, new Vector3(0f, bedY, half + far * 0.5f), new Vector2(arenaSpan + far * 2f, far));
        OceanStrip(oceanRoot, "Seabed South", bedQuad, bedMat, new Vector3(0f, bedY, -half - far * 0.5f), new Vector2(arenaSpan + far * 2f, far));
        OceanStrip(oceanRoot, "Seabed West", bedQuad, bedMat, new Vector3(-half - far * 0.5f, bedY, 0f), new Vector2(far, arenaSpan));
        OceanStrip(oceanRoot, "Seabed East", bedQuad, bedMat, new Vector3(half + far * 0.5f, bedY, 0f), new Vector2(far, arenaSpan));

        OceanStrip(oceanRoot, "Ocean North", waterQuad, waterMat, new Vector3(0f, waterY, half + far * 0.5f), new Vector2(arenaSpan + far * 2f, far));
        OceanStrip(oceanRoot, "Ocean South", waterQuad, waterMat, new Vector3(0f, waterY, -half - far * 0.5f), new Vector2(arenaSpan + far * 2f, far));
        OceanStrip(oceanRoot, "Ocean West", waterQuad, waterMat, new Vector3(-half - far * 0.5f, waterY, 0f), new Vector2(far, arenaSpan));
        OceanStrip(oceanRoot, "Ocean East", waterQuad, waterMat, new Vector3(half + far * 0.5f, waterY, 0f), new Vector2(far, arenaSpan));

        // Дальний силуэт затонувшего небоскрёба слева и полузатонувшего сухогруза справа у горизонта
        var horizonPrefab = RequiredAsset<GameObject>($"{ModelDir}/BaseFloraAndHorizon.fbx");
        var skyMesh = FindChildMesh(horizonPrefab, "BaseHorizonSkyscraper");
        var shipMesh = FindChildMesh(horizonPrefab, "BaseHorizonShipwreck");
        SpawnStaticMeshChild(oceanRoot, "HorizonSkyscraper", skyMesh, new Vector3(-132f, -2.5f, 205f), Quaternion.Euler(0f, -22f, 0f), Vector3.one * 0.95f, false);
        SpawnStaticMeshChild(oceanRoot, "HorizonShipwreck", shipMesh, new Vector3(146f, -2.2f, 188f), Quaternion.Euler(0f, 38f, 0f), Vector3.one * 0.90f, false);
    }

    static Mesh EnsureOceanQuadMesh(string assetPath, Color32 vertexColor)
    {
        var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(assetPath);
        if (mesh == null)
        {
            mesh = new Mesh { name = System.IO.Path.GetFileNameWithoutExtension(assetPath) };
            AssetDatabase.CreateAsset(mesh, assetPath);
        }
        mesh.vertices = new[]
        {
            new Vector3(-0.5f, 0f, -0.5f),
            new Vector3(0.5f, 0f, -0.5f),
            new Vector3(0.5f, 0f, 0.5f),
            new Vector3(-0.5f, 0f, 0.5f),
        };
        mesh.normals = new[] { Vector3.up, Vector3.up, Vector3.up, Vector3.up };
        mesh.uv = new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f) };
        mesh.colors32 = new[] { vertexColor, vertexColor, vertexColor, vertexColor };
        mesh.triangles = new[] { 0, 2, 1, 0, 3, 2 };
        mesh.RecalculateBounds();
        EditorUtility.SetDirty(mesh);
        return mesh;
    }

    static void OceanStrip(Transform parent, string name, Mesh quadMesh, Material material, Vector3 center, Vector2 size)
    {
        var quad = new GameObject(name);
        quad.transform.SetParent(parent, false);
        quad.transform.SetLocalPositionAndRotation(center, Quaternion.identity);
        quad.transform.localScale = new Vector3(size.x, 1f, size.y);
        quad.AddComponent<MeshFilter>().sharedMesh = quadMesh;
        var mr = quad.AddComponent<MeshRenderer>();
        mr.sharedMaterial = material;
        mr.shadowCastingMode = ShadowCastingMode.Off;
        quad.isStatic = true;
    }

    static Vector3 BuildPierZone(Transform island, out Transform boatTransform, out Light beaconLight)
    {
        var pier = SpawnModel(island, "WoodPier", $"{ModelDir}/BasePier.fbx", new Vector3(0f, 0f, 5.5f), Quaternion.identity);
        // Плоские деревянные коллайдеры настила, трапа и выступа под карту (длина 9.8 м -> z = 5.5..15.3)
        AddBoxCollider(pier, "WoodPierRamp", new Vector3(0f, 0.08f, -0.45f), new Vector3(2.65f, 0.08f, 1.15f), Quaternion.Euler(-12f, 0f, 0f));
        AddBoxCollider(pier, "WoodPierDeck", new Vector3(0f, 0.12f, 4.9f), new Vector3(3.1f, 0.24f, 9.8f), Quaternion.identity);
        AddBoxCollider(pier, "WoodPierBay", new Vector3(-1.9f, 0.12f, 4.2f), new Vector3(1.55f, 0.24f, 2.6f), Quaternion.identity);

        var chartTable = SpawnModel(island, "ChartTable", $"{ModelDir}/BaseChartTable.fbx", new Vector3(-2.05f, 0.24f, 9.7f), Quaternion.Euler(0f, 90f, 0f));
        AddBoxCollider(chartTable, "WoodChartTable", new Vector3(0f, 0.55f, 0f), new Vector3(1.45f, 1.1f, 0.95f), Quaternion.identity);

        var beacon = SpawnModel(island, "SignalBeacon", $"{ModelDir}/BaseBeacon.fbx", new Vector3(-1.26f, 0.24f, 14.8f), Quaternion.identity);
        AddBoxCollider(beacon, "WoodBeaconMast", new Vector3(0f, 1.4f, 0f), new Vector3(0.34f, 2.8f, 0.34f), Quaternion.identity);

        var lightGo = new GameObject("Beacon Light");
        lightGo.transform.SetParent(beacon.transform, false);
        lightGo.transform.localPosition = new Vector3(0.82f, 3.12f, 0f);
        beaconLight = lightGo.AddComponent<Light>();
        beaconLight.type = LightType.Point;
        beaconLight.color = new Color(0.35f, 1f, 0.48f);
        beaconLight.intensity = 6.5f;
        beaconLight.range = 10.5f;

        var boatGo = SpawnModel(island, "RaidBoat", $"{ModelDir}/BaseBoat.fbx", new Vector3(2.65f, -0.22f, 11.4f), Quaternion.Euler(0f, 8f, 0f));
        AddMeshCollider(boatGo, "RustBoatHull");
        boatTransform = boatGo.transform;

        return new Vector3(0f, 0.24f, 13.6f);
    }

    static Vector3 BuildStashZone(Transform island)
    {
        var stash = SpawnModel(island, "RustStash", $"{ModelDir}/BaseStash.fbx", new Vector3(4.2f, 0f, -6.2f), Quaternion.Euler(0f, -36f, 0f));
        AddMeshCollider(stash, "RustStash");
        return new Vector3(3.1f, 0f, -4.4f);
    }

    static Vector3 BuildWorkbenchZone(Transform island, out Transform rotorTransform, out Light workLight)
    {
        var bench = SpawnModel(island, "WoodWorkbench", $"{ModelDir}/BaseWorkbench.fbx", new Vector3(-5.2f, 0f, -0.4f), Quaternion.Euler(0f, 64f, 0f));
        AddMeshCollider(bench, "WoodWorkbench", "WindTurbineRotor");
        rotorTransform = FindChildRecursive(bench.transform, "WindTurbineRotor");

        var lightGo = new GameObject("Workbench Lamp Light");
        lightGo.transform.SetParent(bench.transform, false);
        lightGo.transform.localPosition = new Vector3(0.60f, 2.30f, -0.25f);
        workLight = lightGo.AddComponent<Light>();
        workLight.type = LightType.Point;
        workLight.color = new Color(1f, 0.78f, 0.45f);
        workLight.intensity = 4.6f;
        workLight.range = 7.5f;

        return new Vector3(-3.3f, 0f, 0.2f);
    }

    static Vector3 BuildTraderZone(Transform island, out Light[] lanternLights)
    {
        var trader = SpawnModel(island, "WoodTrader", $"{ModelDir}/BaseTrader.fbx", new Vector3(5.6f, 0f, 0.6f), Quaternion.Euler(0f, -72f, 0f));
        AddMeshCollider(trader, "WoodTrader");

        lanternLights = new Light[2];
        for (int i = 0; i < 2; i++)
        {
            float sx = i == 0 ? 1.35f : -1.35f;
            var lGo = new GameObject($"Trader Lantern Light {i + 1}");
            lGo.transform.SetParent(trader.transform, false);
            lGo.transform.localPosition = new Vector3(sx, 2.08f, 0.95f);
            var l = lGo.AddComponent<Light>();
            l.type = LightType.Point;
            l.color = new Color(1f, 0.74f, 0.38f);
            l.intensity = 3.2f;
            l.range = 6.5f;
            lanternLights[i] = l;
        }
        return new Vector3(3.8f, 0f, 0.8f);
    }

    static void PlaceRuinsFlora(Transform island)
    {
        var horizonPrefab = RequiredAsset<GameObject>($"{ModelDir}/BaseFloraAndHorizon.fbx");
        var flowerChild = horizonPrefab.transform.Find("BaseFlowerCluster");
        var fernChild = horizonPrefab.transform.Find("BaseFoliageClump");

        var floraRoot = new GameObject("Ruins Flora").transform;
        floraRoot.SetParent(island, false);

        if (flowerChild != null)
        {
            (Vector3 pos, float yaw, float scale)[] flowerSpots =
            {
                (new Vector3(-5.8f, 5.25f, -9.45f), 182f, 1.05f),
                (new Vector3(-3.0f, 5.05f, -9.45f), 174f, 0.98f),
                (new Vector3(-4.5f, 2.75f, -9.45f), 188f, 0.92f),
                (new Vector3(0.4f, 2.85f, -9.45f), 170f, 0.92f),
                (new Vector3(3.6f, 2.60f, -9.45f), 184f, 0.92f),
                (new Vector3(-9.15f, 2.85f, -3.4f), 268f, 1.02f),
                (new Vector3(-9.15f, 2.65f, -0.5f), 274f, 0.96f),
                (new Vector3(-9.25f, 2.15f, 2.1f), 228f, 0.90f),
                (new Vector3(8.55f, 2.45f, -1.5f), 88f, 0.96f),
                (new Vector3(8.55f, 2.35f, 1.1f), 94f, 0.94f),
                (new Vector3(8.65f, 1.55f, 2.6f), 42f, 0.85f),
                (new Vector3(-12.3f, 3.65f, 18.8f), 110f, 1.05f),
                (new Vector3(17.4f, 2.55f, 21.2f), 192f, 0.95f),
            };

            for (int i = 0; i < flowerSpots.Length; i++)
            {
                var s = flowerSpots[i];
                SpawnStaticMeshChild(floraRoot, $"Bougainvillea {i + 1}", flowerChild.gameObject, s.pos, Quaternion.Euler(0f, s.yaw, 0f), Vector3.one * s.scale, true);
            }
        }

        if (fernChild != null)
        {
            (Vector3 pos, float yaw, float scale)[] fernSpots =
            {
                (new Vector3(-3.6f, 0f, -5.6f), 12f, 1.32f),
                (new Vector3(-6.9f, 0f, -5.4f), 48f, 1.40f),
                (new Vector3(-7.6f, 0f, 3.4f), 25f, 1.38f),
                (new Vector3(-4.4f, 0f, 4.4f), -18f, 1.25f),
                (new Vector3(-1.4f, 0f, -7.6f), 64f, 1.30f),
                (new Vector3(6.4f, 0f, -3.6f), -32f, 1.28f),
                (new Vector3(7.6f, 0f, -2.5f), 85f, 1.42f),
                (new Vector3(7.6f, 0f, 2.7f), 40f, 1.32f),
                (new Vector3(4.8f, 0f, 4.2f), -52f, 1.22f),
                (new Vector3(8.8f, 0f, 0.8f), 19f, 1.20f),
                (new Vector3(-2.6f, 0f, 3.2f), -70f, 1.22f),
                (new Vector3(-14.6f, 0.25f, 18.6f), 30f, 1.45f),
            };

            for (int i = 0; i < fernSpots.Length; i++)
            {
                var s = fernSpots[i];
                SpawnStaticMeshChild(floraRoot, $"TropicFern {i + 1}", fernChild.gameObject, s.pos, Quaternion.Euler(0f, s.yaw, 0f), Vector3.one * s.scale, true);
            }
        }
    }

    static GameObject SpawnModel(Transform parent, string name, string path, Vector3 position, Quaternion rotation)
    {
        var prefab = RequiredAsset<GameObject>(path);
        var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
        instance.name = name;
        instance.transform.SetLocalPositionAndRotation(position, rotation);
        return instance;
    }

    static GameObject FindChildMesh(GameObject prefab, string childName)
    {
        var child = prefab.transform.Find(childName);
        if (child == null)
            throw new InvalidOperationException($"В {prefab.name} не найден дочерний объект {childName}");
        return child.gameObject;
    }

    static void SpawnStaticMeshChild(Transform parent, string name, GameObject source, Vector3 pos, Quaternion rot, Vector3 scale, bool castShadows)
    {
        var mfSrc = source.GetComponent<MeshFilter>();
        var mrSrc = source.GetComponent<MeshRenderer>();
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.SetLocalPositionAndRotation(pos, rot);
        go.transform.localScale = scale;
        var mf = go.AddComponent<MeshFilter>();
        mf.sharedMesh = mfSrc.sharedMesh;
        var mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterials = mrSrc.sharedMaterials;
        mr.shadowCastingMode = castShadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
        go.isStatic = true;
    }

    static void AddBoxCollider(GameObject root, string colliderName, Vector3 localCenter, Vector3 size, Quaternion localRot)
    {
        var go = new GameObject(colliderName);
        go.transform.SetParent(root.transform, false);
        go.transform.SetLocalPositionAndRotation(localCenter, localRot);
        var box = go.AddComponent<BoxCollider>();
        box.size = size;
    }

    static void AddMeshCollider(GameObject root, string colliderName, string excludeChildName = null)
    {
        MeshFilter target = null;
        foreach (var mf in root.GetComponentsInChildren<MeshFilter>(true))
        {
            if (!string.IsNullOrEmpty(excludeChildName) && mf.name == excludeChildName)
                continue;
            target = mf;
            break;
        }
        if (target == null)
            return;
        if (target.gameObject != root)
            target.gameObject.name = colliderName;
        if (target.GetComponent<MeshCollider>() == null)
            target.gameObject.AddComponent<MeshCollider>().sharedMesh = target.sharedMesh;
    }

    static Transform FindChildRecursive(Transform root, string name)
    {
        if (root.name == name)
            return root;
        for (int i = 0; i < root.childCount; i++)
        {
            var found = FindChildRecursive(root.GetChild(i), name);
            if (found != null)
                return found;
        }
        return null;
    }

    static BaseStation CreateStation(Transform root, string name, BaseStation.StationKind kind, Vector3 position, float yaw, float reach)
    {
        var station = new GameObject(name);
        var comp = station.AddComponent<BaseStation>();
        var so = new SerializedObject(comp);
        so.FindProperty("kind").enumValueIndex = (int)kind;
        so.FindProperty("reach").floatValue = reach;
        so.ApplyModifiedPropertiesWithoutUndo();
        station.transform.SetParent(root, false);
        station.transform.SetLocalPositionAndRotation(position, Quaternion.Euler(0f, yaw, 0f));
        return comp;
    }

    static void WireHubAndAmbient(
        GameObject player,
        VoxelArena arena,
        List<BaseStation> stations,
        Transform boat,
        Transform rotor,
        Light beaconLight,
        Light benchLight,
        Light[] traderLanterns)
    {
        var existingHub = UnityEngine.Object.FindAnyObjectByType<BaseHub>(FindObjectsInactive.Include);
        GameObject hubGo = existingHub != null ? existingHub.gameObject : new GameObject("Base Hub");
        var hub = existingHub != null ? existingHub : hubGo.AddComponent<BaseHub>();

        var workbench = UnityEngine.Object.FindAnyObjectByType<WorkbenchScreen>(FindObjectsInactive.Include);
        var raidMap = hubGo.GetComponent<RaidMapScreen>() ?? UnityEngine.Object.FindAnyObjectByType<RaidMapScreen>(FindObjectsInactive.Include);
        if (raidMap == null)
            raidMap = hubGo.AddComponent<RaidMapScreen>();

        var mapSo = new SerializedObject(raidMap);
        mapSo.FindProperty("player").objectReferenceValue = player;
        var events = UnityEngine.Object.FindAnyObjectByType<EventSystem>(FindObjectsInactive.Include);
        if (events != null)
            mapSo.FindProperty("events").objectReferenceValue = events;
        mapSo.FindProperty("chart").objectReferenceValue = RequiredAsset<Texture2D>(ChartPath);
        mapSo.FindProperty("islandPreview").objectReferenceValue = RequiredAsset<Texture2D>(IslandPreviewPath);
        mapSo.FindProperty("terracesPreview").objectReferenceValue = RequiredAsset<Texture2D>(TerracesPreviewPath);
        mapSo.FindProperty("junglePreview").objectReferenceValue = RequiredAsset<Texture2D>(JunglePreviewPath);
        mapSo.FindProperty("atollPreview").objectReferenceValue = RequiredAsset<Texture2D>(AtollPreviewPath);
        mapSo.ApplyModifiedPropertiesWithoutUndo();

        var so = new SerializedObject(hub);
        so.FindProperty("player").objectReferenceValue = player;
        so.FindProperty("arena").objectReferenceValue = arena;
        so.FindProperty("workbench").objectReferenceValue = workbench;
        BindTraderAudio(so);
        BindWorkbenchAudio(so);
        so.FindProperty("raidMap").objectReferenceValue = raidMap;
        var list = so.FindProperty("stations");
        list.arraySize = stations.Count;
        for (int i = 0; i < stations.Count; i++)
            list.GetArrayElementAtIndex(i).objectReferenceValue = stations[i];
        so.ApplyModifiedPropertiesWithoutUndo();

        var ambient = hubGo.GetComponent<BaseAmbientEffects>() ?? hubGo.AddComponent<BaseAmbientEffects>();
        var ambSo = new SerializedObject(ambient);
        ambSo.FindProperty("boat").objectReferenceValue = boat;
        ambSo.FindProperty("windTurbineRotor").objectReferenceValue = rotor;
        ambSo.FindProperty("beaconLight").objectReferenceValue = beaconLight;
        var warmList = ambSo.FindProperty("warmLanterns");
        warmList.arraySize = 1 + traderLanterns.Length;
        warmList.GetArrayElementAtIndex(0).objectReferenceValue = benchLight;
        for (int i = 0; i < traderLanterns.Length; i++)
            warmList.GetArrayElementAtIndex(1 + i).objectReferenceValue = traderLanterns[i];
        ambSo.ApplyModifiedPropertiesWithoutUndo();
    }

    static void ConfigureLightingAndFog(Material skybox)
    {
        var dirLight = UnityEngine.Object.FindObjectsByType<Light>(FindObjectsInactive.Exclude)
            .FirstOrDefault(l => l.type == LightType.Directional);
        if (dirLight != null)
        {
            dirLight.transform.rotation = Quaternion.Euler(40f, -34f, 0f);
            dirLight.color = new Color(1f, 0.95f, 0.86f);
            dirLight.intensity = 1.56f;
            EditorUtility.SetDirty(dirLight);
        }

        if (skybox != null)
            RenderSettings.skybox = skybox;

        RenderSettings.defaultReflectionMode = DefaultReflectionMode.Skybox;
        RenderSettings.reflectionIntensity = 1.0f;
        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.Linear;
        RenderSettings.fogColor = new Color(0.75f, 0.92f, 0.97f);
        RenderSettings.fogStartDistance = 68f;
        RenderSettings.fogEndDistance = 320f;
        RenderSettings.ambientMode = AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = new Color(0.55f, 0.78f, 0.92f);
        RenderSettings.ambientEquatorColor = new Color(0.54f, 0.64f, 0.62f);
        RenderSettings.ambientGroundColor = new Color(0.46f, 0.41f, 0.29f);
        DynamicGI.UpdateEnvironment();
    }

    static Texture2D ImportTexture(string path, bool srgb, TextureImporterType type, int maxSize, TextureWrapMode wrapU = TextureWrapMode.Repeat, TextureWrapMode wrapV = TextureWrapMode.Repeat)
    {
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
        var importer = (TextureImporter)AssetImporter.GetAtPath(path);
        importer.textureType = type;
        importer.sRGBTexture = srgb;
        importer.maxTextureSize = maxSize;
        importer.wrapModeU = wrapU;
        importer.wrapModeV = wrapV;
        importer.SaveAndReimport();
        return RequiredAsset<Texture2D>(path);
    }

    static Material LoadOrCreateMaterial(string path, Shader shader)
    {
        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat == null)
        {
            mat = new Material(shader);
            AssetDatabase.CreateAsset(mat, path);
        }
        else if (mat.shader != shader)
        {
            mat.shader = shader;
        }
        return mat;
    }

    static void EnsureFolder(string parent, string name)
    {
        string combined = $"{parent}/{name}";
        if (!AssetDatabase.IsValidFolder(combined))
            AssetDatabase.CreateFolder(parent, name);
    }

    static GameObject FindPlayer() =>
        UnityEngine.Object.FindObjectsByType<SurvivorShooter>().Single(s => !s.BotControlled).gameObject;

    static void DeleteSceneRoots(Func<GameObject, bool> match)
    {
        foreach (var root in EditorSceneManager.GetActiveScene().GetRootGameObjects())
            if (match(root))
                UnityEngine.Object.DestroyImmediate(root);
    }

    public static void BindTraderAudio(SerializedObject hub)
    {
        var sounds = hub.FindProperty("traderAudio");
        foreach (string cue in new[] { "Buy", "Sell", "Undo", "Error", "Select" })
            sounds.FindPropertyRelative(cue.ToLowerInvariant()).objectReferenceValue =
                RequiredAsset<AudioClip>($"Assets/Audio/Generated/Trader{cue}.wav");
    }

    public static void BindWorkbenchAudio(SerializedObject hub)
    {
        var sounds = hub.FindProperty("workbenchAudio");
        foreach (var (field, name) in new[] { ("ready", "Ready"), ("rare", "Rare"), ("levelUp", "LevelUp") })
            sounds.FindPropertyRelative(field).objectReferenceValue = WorkbenchClip(name);
        foreach (var (field, name, count) in new[] { ("craft", "Craft", 3), ("supply", "Supply", 2) })
        {
            var takes = sounds.FindPropertyRelative(field);
            takes.arraySize = count;
            for (int i = 0; i < count; i++)
                takes.GetArrayElementAtIndex(i).objectReferenceValue = WorkbenchClip($"{name}_{i + 1}");
        }
    }

    static AudioClip WorkbenchClip(string name) => RequiredAsset<AudioClip>($"Assets/Audio/Generated/Workbench{name}.wav");

    static T RequiredAsset<T>(string path) where T : UnityEngine.Object =>
        AssetDatabase.LoadAssetAtPath<T>(path) is { } asset && asset
            ? asset
            : throw new InvalidOperationException($"Не найден обязательный ассет: {path}");
}
