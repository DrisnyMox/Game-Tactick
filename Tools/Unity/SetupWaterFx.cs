using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

// Эффекты касания воды (WaterFx):
//  1. материалы кругов, короны, струй, капель и пыли в Assets/VoxelArena/Water (существующие не перезаписывает, их правят в инспекторе);
//  2. префаб Assets/VoxelArena/Water/WaterFx.prefab: пять систем частиц и звук. Собирается заново;
//  3. ставит префаб в сцены Base и Raid и даёт ему арену;
//  4. в префабах гранаты и снаряда гранатомёта отмечает частицы, которых под водой нет: огонь, дым, пыль, искры.
// Запускать после SetupWater.cs (нужна WaterDetail.png), SetupGrenade.cs, SetupSunLauncher.cs и после пересборки сцены базы.
// Открытая сцена с несохранёнными правками — ошибка: скрипт открывает другие.
// Запуск: unity command run_script --file Tools/Unity/SetupWaterFx.cs --project-path "<путь к проекту>"
public static class SetupWaterFx
{
    const string Folder = "Assets/VoxelArena/Water";
    const string PrefabPath = Folder + "/WaterFx.prefab";
    static readonly string[] Scenes = { "Assets/Scenes/Base.unity", "Assets/Scenes/Raid.unity" };

    public static string Main()
    {
        if (EditorApplication.isPlaying)
            throw new InvalidOperationException("Остановите Play Mode");
        var active = SceneManager.GetActiveScene();
        if (active.isDirty)
            throw new InvalidOperationException($"В сцене {active.path} есть несохранённые правки: сохраните их и запустите снова");
        string activePath = active.path;

        BuildPrefab();
        DrownBlasts();
        foreach (string path in Scenes)
        {
            var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
            foreach (var old in Object.FindObjectsByType<WaterFx>())
                Object.DestroyImmediate(old.gameObject);
            var fx = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath));
            var serialized = new SerializedObject(fx.GetComponent<WaterFx>());
            serialized.FindProperty("arena").objectReferenceValue = Object.FindObjectsByType<VoxelArena>().Single();
            serialized.ApplyModifiedPropertiesWithoutUndo();
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
        }
        if (!string.IsNullOrEmpty(activePath))
            EditorSceneManager.OpenScene(activePath, OpenSceneMode.Single);
        return "Эффекты воды в сценах Base и Raid";
    }

    static void DrownBlasts()
    {
        var dry = new[] { "Fireball", "SmokePlume", "Dust", "Embers", "Sparks", "Shockwave" };
        foreach (string path in new[] { "Assets/Weapons/Grenade.prefab", "Assets/Weapons/SunLauncherShell.prefab" })
        {
            var root = PrefabUtility.LoadPrefabContents(path);
            var found = root.GetComponentsInChildren<ParticleSystem>(true).Where(s => dry.Contains(s.name)).ToArray();
            if (found.Length != dry.Length)
                throw new InvalidOperationException($"{path}: частицы взрыва переименованы, нашлось {found.Length} из {dry.Length}");
            var grenade = new SerializedObject(root.GetComponent<Grenade>());
            var list = grenade.FindProperty("dryParticles");
            list.arraySize = found.Length;
            for (int i = 0; i < found.Length; i++)
                list.GetArrayElementAtIndex(i).objectReferenceValue = found[i];
            grenade.ApplyModifiedPropertiesWithoutUndo();
            PrefabUtility.SaveAsPrefabAsset(root, path);
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    // Стенка цилиндра: место вершин считает шейдер по uv, сама сетка нужна только для границ
    static Mesh Wall()
    {
        const int Turns = 28, Rings = 6;
        string path = Folder + "/WaterCrown.asset";
        var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        if (mesh != null)
            return mesh;
        var vertices = new Vector3[(Turns + 1) * (Rings + 1)];
        var uv = new Vector2[vertices.Length];
        var triangles = new int[Turns * Rings * 6];
        for (int ring = 0, v = 0; ring <= Rings; ring++)
            for (int turn = 0; turn <= Turns; turn++, v++)
            {
                float a = turn / (float)Turns, up = ring / (float)Rings;
                vertices[v] = new Vector3(Mathf.Cos(a * Mathf.PI * 2f), up, Mathf.Sin(a * Mathf.PI * 2f));
                uv[v] = new Vector2(a, up);
            }
        for (int ring = 0, t = 0; ring < Rings; ring++)
            for (int turn = 0; turn < Turns; turn++)
            {
                int a = ring * (Turns + 1) + turn, b = a + Turns + 1;
                foreach (int corner in new[] { a, b, a + 1, a + 1, b, b + 1 })
                    triangles[t++] = corner;
            }
        mesh = new Mesh { name = "WaterCrown", vertices = vertices, uv = uv, triangles = triangles };
        AssetDatabase.CreateAsset(mesh, path);
        return mesh;
    }

    static void BuildPrefab()
    {
        var root = new GameObject("Water Fx");
        try
        {
            var fx = new SerializedObject(root.AddComponent<WaterFx>());
            var ripples = System(root, "Ripples", 500, 0f, "WaterRipple", "Game Tactick/Water Ripple", -1f);
            var crowns = System(root, "Crowns", 90, 0f, "WaterCrown", "Game Tactick/Water Crown", -1f);
            var sheets = System(root, "Sheets", 900, 1f, "WaterSheet", "Game Tactick/Water Spray", 1f);
            var drops = System(root, "Drops", 1500, 1f, "WaterDrop", "Game Tactick/Water Spray", 0f);
            var mist = System(root, "Mist", 120, 0.06f, "WaterMist", "Game Tactick/Water Spray", 2f);

            // Круг расходится быстро, потом медленнее
            Grow(ripples, new AnimationCurve(new Keyframe(0f, 0.24f, 0f, 2.2f), new Keyframe(0.35f, 0.7f, 0.9f, 0.9f), new Keyframe(1f, 1f, 0.25f, 0f)));
            Grow(sheets, new AnimationCurve(new Keyframe(0f, 0.55f, 0f, 2f), new Keyframe(0.4f, 1f, 0.4f, 0.4f), new Keyframe(1f, 1.15f)));
            Grow(mist, new AnimationCurve(new Keyframe(0f, 0.5f, 0f, 1.5f), new Keyframe(1f, 1.4f)));

            var size = crowns.main;
            size.startSize3D = true;
            var wall = Look(crowns);
            wall.renderMode = ParticleSystemRenderMode.Mesh;
            wall.mesh = Wall();
            wall.alignment = ParticleSystemRenderSpace.World;
            // С инстансингом свои потоки вершин до шейдера не доходят
            wall.enableGPUInstancing = false;
            wall.SetActiveVertexStreams(new()
            {
                ParticleSystemVertexStream.Position, ParticleSystemVertexStream.Color, ParticleSystemVertexStream.UV,
                ParticleSystemVertexStream.AgePercent, ParticleSystemVertexStream.StableRandomX,
                ParticleSystemVertexStream.Center, ParticleSystemVertexStream.SizeXYZ,
            });

            Look(ripples).renderMode = ParticleSystemRenderMode.HorizontalBillboard;
            Stretch(sheets, 1.5f, 0.09f);
            Stretch(drops, 1f, 0.018f);

            fx.FindProperty("ripples").objectReferenceValue = ripples;
            fx.FindProperty("crowns").objectReferenceValue = crowns;
            fx.FindProperty("sheets").objectReferenceValue = sheets;
            fx.FindProperty("drops").objectReferenceValue = drops;
            fx.FindProperty("mist").objectReferenceValue = mist;
            Clips(fx.FindProperty("lightSplashes"), "Water_0", 6);
            Clips(fx.FindProperty("heavySplashes"), "Land_Water_0", 3);
            Clips(fx.FindProperty("plunges"), "Plunge_Water_0", 4);
            fx.ApplyModifiedPropertiesWithoutUndo();
            PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    static void Clips(SerializedProperty list, string name, int count)
    {
        list.arraySize = count;
        for (int i = 0; i < count; i++)
            list.GetArrayElementAtIndex(i).objectReferenceValue =
                AssetDatabase.LoadAssetAtPath<AudioClip>($"Assets/Audio/Footsteps/{name}{i + 1}.wav") ?? throw new InvalidOperationException($"Нет записи {name}{i + 1}");
    }

    static ParticleSystem System(GameObject root, string name, int limit, float gravity, string material, string shader, float kind)
    {
        var go = new GameObject(name);
        go.transform.SetParent(root.transform, false);
        var system = go.AddComponent<ParticleSystem>();
        system.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = system.main;
        main.loop = true;
        main.playOnAwake = true;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.gravityModifier = gravity;
        main.maxParticles = limit;
        main.startSpeed = 0f;
        // Выпускает только WaterFx
        var emission = system.emission;
        emission.enabled = false;
        var shape = system.shape;
        shape.enabled = false;

        var renderer = Look(system);
        renderer.sharedMaterial = Material(material, shader, kind);
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = true;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        // Пятно взрыва рядом с камерой больше половины экрана: по умолчанию Unity его бы сжал
        renderer.maxParticleSize = 20f;
        renderer.SetActiveVertexStreams(new()
        {
            ParticleSystemVertexStream.Position, ParticleSystemVertexStream.Color, ParticleSystemVertexStream.UV,
            ParticleSystemVertexStream.AgePercent, ParticleSystemVertexStream.StableRandomX,
        });
        return system;
    }

    static ParticleSystemRenderer Look(ParticleSystem system) => system.GetComponent<ParticleSystemRenderer>();

    static void Stretch(ParticleSystem system, float length, float perSpeed)
    {
        var renderer = Look(system);
        renderer.renderMode = ParticleSystemRenderMode.Stretch;
        renderer.lengthScale = length;
        renderer.velocityScale = perSpeed;
        renderer.cameraVelocityScale = 0f;
    }

    static void Grow(ParticleSystem system, AnimationCurve curve)
    {
        var size = system.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, curve);
    }

    static Material Material(string name, string shader, float kind)
    {
        string path = $"{Folder}/{name}.mat";
        var material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material != null)
            return material;
        material = new Material(Shader.Find(shader));
        material.SetTexture("_DetailMap", AssetDatabase.LoadAssetAtPath<Texture2D>(Folder + "/WaterDetail.png"));
        if (kind >= 0f)
            material.SetFloat("_Kind", kind);
        AssetDatabase.CreateAsset(material, path);
        return material;
    }
}
