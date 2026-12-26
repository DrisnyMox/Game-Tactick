using System;
using System.IO;
using System.Linq;
using System.Text;
using Unity.Mathematics;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;
using Random = Unity.Mathematics.Random;

// Вода: всё, что нужно шейдеру NoobGenerals/VoxelWater, в Assets/VoxelArena/Water:
//  1. WaterWaves.png — рябь (карта нормалей), WaterDetail.png — пена (r), каустика (g), шум (b). Обе повторяются без шва;
//  2. SkyRaid и SkyBase — маленькие кубмапы неба сцен. В обеих сценах отражения по умолчанию — от стандартного неба
//     Unity, и на базе вода отражала бы серое небо вместо тропического;
//  3. материалы VoxelWater.mat (вылазка и арены) и BaseWater.mat (база): небо и текстуры. Остальные настройки
//     существующего материала не трогает, их правят в инспекторе;
//  4. в сцене Base ставит BaseWater.mat арене и полосам океана;
//  5. вода регионов вылазки: TropicWater, JungleWater, TerracesWater и AtollWater — варианты VoxelWater.mat, у каждого
//     заданы только отличия, остальное наследуется. Числа Look пишет только в новый материал, потом их правят
//     в инспекторе. В сцене Raid кладёт их арене в biomeWaters. Отдельно от остального — --entry SetupWater.Regions.
// После смены неба сцены запустить снова. Открытая сцена с несохранёнными правками — ошибка: скрипт открывает другие.
// Запуск: unity command run_script --file Tools/Unity/SetupWater.cs --project-path "<путь к проекту>"
public static class SetupWater
{
    const string Folder = "Assets/VoxelArena/Water";
    const string WavesPath = Folder + "/WaterWaves.png";
    const string DetailPath = Folder + "/WaterDetail.png";
    const string RaidMaterialPath = "Assets/VoxelArena/VoxelWater.mat";
    const string BaseMaterialPath = Folder + "/BaseWater.mat";
    const string RaidScene = "Assets/Scenes/Raid.unity";
    const string BaseScene = "Assets/Scenes/Base.unity";
    const int Size = 512;
    const int SkySize = 64;

    // Чем вода региона отличается от общей
    static readonly (ArenaBiome biome, string name, Color foam, (string property, float value)[] look)[] Looks =
    {
        // Открытая лагуна: дно видно дальше всего, яркие блики на песке, широкий прибой
        (ArenaBiome.Tropic, "TropicWater", Color.white, new[]
        {
            ("_Absorption", 1.25f), ("_Caustics", 0.75f), ("_Foam", 1f), ("_SwellStrength", 0.26f),
        }),
        // Стоячая вода в джунглях: почти зеркало, прибоя нет
        (ArenaBiome.Jungle, "JungleWater", Color.white, new[]
        {
            ("_Absorption", 2.2f), ("_WaveScale", 5f), ("_WaveStrength", 0.09f), ("_SwellStrength", 0.06f), ("_WaveSpeed", 0.45f),
            ("_Tide", 0.006f), ("_Reflection", 1f), ("_Foam", 0f), ("_Caustics", 0.4f),
        }),
        // Проливы у дворца: чистая вода, мелкая частая рябь, узкая кромка пены
        (ArenaBiome.Terraces, "TerracesWater", Color.white, new[]
        {
            ("_Absorption", 1.5f), ("_WaveScale", 1.9f), ("_WaveStrength", 0.3f), ("_SwellStrength", 0.08f),
            ("_Foam", 0.75f), ("_FoamWidth", 1.2f), ("_Caustics", 0.9f),
        }),
        // Верфи: мутная вода, тяжёлая зыбь, грязная пена, дно почти без бликов
        (ArenaBiome.RustAtoll, "AtollWater", new Color(0.72f, 0.68f, 0.59f), new[]
        {
            ("_Absorption", 3.2f), ("_WaveStrength", 0.42f), ("_SwellStrength", 0.4f), ("_WaveSpeed", 1.2f), ("_Caustics", 0.12f),
        }),
    };

    static string CheckScene()
    {
        if (EditorApplication.isPlaying)
            throw new InvalidOperationException("Остановите Play Mode");
        var active = SceneManager.GetActiveScene();
        if (active.isDirty)
            throw new InvalidOperationException($"В сцене {active.path} есть несохранённые правки: сохраните их и запустите снова");
        return active.path;
    }

    /// <summary>Только вода регионов: материалы и список у арены в Raid. Текстуры и небо не пересобирает.</summary>
    public static string Regions()
    {
        string activePath = CheckScene();
        EditorSceneManager.OpenScene(RaidScene, OpenSceneMode.Single);
        SetRegions();
        AssetDatabase.SaveAssets();
        if (!string.IsNullOrEmpty(activePath))
            EditorSceneManager.OpenScene(activePath, OpenSceneMode.Single);
        return "Вода регионов готова: " + string.Join(", ", Looks.Select(look => look.name));
    }

    // Сцена Raid открыта
    static void SetRegions()
    {
        var common = AssetDatabase.LoadAssetAtPath<Material>(RaidMaterialPath);
        var arena = new SerializedObject(Object.FindObjectsByType<VoxelArena>().Single());
        var list = arena.FindProperty("biomeWaters");
        list.arraySize = Looks.Length;
        for (int i = 0; i < Looks.Length; i++)
        {
            var (biome, name, foam, look) = Looks[i];
            string path = $"{Folder}/{name}.mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                material = new Material(common) { parent = common };
                material.RevertAllPropertyOverrides();
                foreach (var (property, value) in look)
                    material.SetFloat(property, value);
                if (foam != Color.white)
                    material.SetColor("_FoamColor", foam);
                AssetDatabase.CreateAsset(material, path);
            }
            var entry = list.GetArrayElementAtIndex(i);
            entry.FindPropertyRelative("biome").intValue = (int)biome;
            entry.FindPropertyRelative("material").objectReferenceValue = material;
        }
        arena.ApplyModifiedPropertiesWithoutUndo();
        var scene = SceneManager.GetActiveScene();
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
    }

    public static string Main()
    {
        string activePath = CheckScene();

        if (!AssetDatabase.IsValidFolder(Folder))
            AssetDatabase.CreateFolder("Assets/VoxelArena", "Water");
        SaveTexture(WavesPath, Waves(), true);
        SaveTexture(DetailPath, Detail(), false);

        EditorSceneManager.OpenScene(RaidScene, OpenSceneMode.Single);
        SetMaterial(RaidMaterialPath, BakeSky("SkyRaid"));
        SetRegions();

        var scene = EditorSceneManager.OpenScene(BaseScene, OpenSceneMode.Single);
        var baseWater = SetMaterial(BaseMaterialPath, BakeSky("SkyBase"));
        var report = new StringBuilder("Вода готова; база: ");
        var arena = new SerializedObject(Object.FindObjectsByType<VoxelArena>().Single());
        arena.FindProperty("waterMaterial").objectReferenceValue = baseWater;
        arena.ApplyModifiedPropertiesWithoutUndo();
        var raidWater = AssetDatabase.LoadAssetAtPath<Material>(RaidMaterialPath);
        foreach (var renderer in Object.FindObjectsByType<MeshRenderer>())
        {
            if (renderer.sharedMaterial != raidWater)
                continue;
            renderer.sharedMaterial = baseWater;
            EditorUtility.SetDirty(renderer);
            report.Append(renderer.name).Append(' ');
        }
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        AssetDatabase.SaveAssets();

        if (!string.IsNullOrEmpty(activePath))
            EditorSceneManager.OpenScene(activePath, OpenSceneMode.Single);
        return report.ToString();
    }

    // Текстуры грузятся здесь, а не раньше: открытие сцены выгружает ассеты, на которые никто не ссылается
    static Material SetMaterial(string path, Texture sky)
    {
        var material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            material = new Material(Shader.Find("NoobGenerals/VoxelWater"));
            AssetDatabase.CreateAsset(material, path);
        }
        material.SetTexture("_WaveMap", LoadTexture(WavesPath));
        material.SetTexture("_DetailMap", LoadTexture(DetailPath));
        material.SetTexture("_SkyCube", sky);
        EditorUtility.SetDirty(material);
        return material;
    }

    static Texture2D LoadTexture(string path) => AssetDatabase.LoadAssetAtPath<Texture2D>(path);

    // Небо открытой сцены без самих объектов. LDR без сжатия: 130 КБ и одинаково на любой видеокарте,
    // солнце ярче единицы в отражении даёт блик шейдера
    static Cubemap BakeSky(string name)
    {
        string path = $"{Folder}/{name}.asset";
        var cube = AssetDatabase.LoadAssetAtPath<Cubemap>(path);
        if (cube == null)
        {
            cube = new Cubemap(SkySize, TextureFormat.RGBA32, true) { name = name };
            AssetDatabase.CreateAsset(cube, path);
        }
        var go = new GameObject("Sky Camera");
        var camera = go.AddComponent<Camera>();
        camera.cullingMask = 0;
        camera.clearFlags = CameraClearFlags.Skybox;
        camera.allowHDR = false;
        bool rendered = camera.RenderToCubemap(cube);
        Object.DestroyImmediate(go);
        if (!rendered)
            throw new InvalidOperationException($"Не удалось снять небо {name}");
        cube.Apply(true);
        EditorUtility.SetDirty(cube);
        return cube;
    }

    static void SaveTexture(string path, Color32[] pixels, bool normalMap)
    {
        var texture = new Texture2D(Size, Size, TextureFormat.RGB24, false, true);
        texture.SetPixels32(pixels);
        File.WriteAllBytes(path, texture.EncodeToPNG());
        Object.DestroyImmediate(texture);
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
        var importer = (TextureImporter)AssetImporter.GetAtPath(path);
        importer.textureType = normalMap ? TextureImporterType.NormalMap : TextureImporterType.Default;
        importer.sRGBTexture = false;
        importer.alphaSource = TextureImporterAlphaSource.None;
        importer.wrapMode = TextureWrapMode.Repeat;
        importer.filterMode = FilterMode.Trilinear;
        importer.anisoLevel = 4;
        importer.maxTextureSize = Size;
        importer.SaveAndReimport();
    }

    // ---------- Рябь ----------

    struct Wave
    {
        public float2 k;
        public float amplitude, phase;
    }

    // Волны с целым числом периодов на плитку: шва нет. spread 0 — все по ветру (ось x), 1 — во все стороны
    static Wave[] Spectrum(uint seed, int count, float from, float to, float falloff, float spread)
    {
        var rnd = new Random(seed);
        var waves = new Wave[count];
        for (int i = 0; i < count; i++)
        {
            float length = from * math.pow(to / from, (i + rnd.NextFloat()) / count);
            float angle = rnd.NextFloat(-math.PI, math.PI) * spread;
            var k = math.round(new float2(math.cos(angle), math.sin(angle)) * length);
            if (math.all(k == 0f))
                k.x = 1f;
            waves[i] = new Wave { k = k, amplitude = math.pow(math.length(k), -falloff), phase = rnd.NextFloat(0f, 2f * math.PI) };
        }
        return waves;
    }

    // Наклон поверхности. exp(sin) вместо sin: гребни острые, впадины пологие, как у настоящей ряби
    static float2 Slope(Wave[] waves, float2 uv)
    {
        float2 slope = 0f;
        foreach (var wave in waves)
        {
            math.sincos(2f * math.PI * math.dot(wave.k, uv) + wave.phase, out float s, out float c);
            slope += wave.k * (wave.amplitude * c * math.exp(s - 1f));
        }
        return slope;
    }

    // Наклоны всей плитки со среднеквадратичным значением rms
    static float2[] Slopes(Wave[] waves, int size, float rms)
    {
        var slopes = new float2[size * size];
        System.Threading.Tasks.Parallel.For(0, size, y =>
        {
            for (int x = 0; x < size; x++)
                slopes[y * size + x] = Slope(waves, new float2(x + 0.5f, y + 0.5f) / size);
        });
        double sum = 0;
        foreach (var slope in slopes)
            sum += math.lengthsq(slope);
        float scale = rms / (float)math.sqrt(sum / slopes.Length);
        for (int i = 0; i < slopes.Length; i++)
            slopes[i] *= scale;
        return slopes;
    }

    static Color32[] Waves()
    {
        var slopes = Slopes(Spectrum(7, 90, 3f, 44f, 1.75f, 0.62f), Size, 0.42f);
        var pixels = new Color32[Size * Size];
        for (int i = 0; i < pixels.Length; i++)
        {
            var n = math.normalize(new float3(-slopes[i], 1f)) * 0.5f + 0.5f;
            pixels[i] = new Color32(Byte(n.x), Byte(n.y), Byte(n.z), 255);
        }
        return pixels;
    }

    // ---------- Пена, каустика, шум ----------

    static Color32[] Detail()
    {
        var foam = new float[Size * Size];
        var noise = new float[Size * Size];
        System.Threading.Tasks.Parallel.For(0, Size, y =>
        {
            for (int x = 0; x < Size; x++)
            {
                var uv = new float2(x + 0.5f, y + 0.5f) / Size;
                int i = y * Size + x;
                noise[i] = Fbm(uv, 4, 3);
                // Кружево: стенки пузырей трёх размеров, местами гуще. Ячейки сдвинуты шумом, чтобы не были прямыми
                var bent = uv + (new float2(Fbm(uv, 8, 11), Fbm(uv, 8, 23)) - 0.5f) * 0.06f;
                float web = Web(bent, 9, 31) * 0.9f + Web(bent, 19, 47) * 0.65f + Web(bent, 41, 59) * 0.4f;
                foam[i] = web * (0.55f + 0.9f * Fbm(uv, 6, 71));
            }
        });
        Normalize(foam);
        Normalize(noise);
        var caustics = Caustics();

        var pixels = new Color32[Size * Size];
        for (int i = 0; i < pixels.Length; i++)
            pixels[i] = new Color32(Byte(foam[i]), Byte(caustics[i]), Byte(noise[i]), 255);
        return pixels;
    }

    // Каустика честная: лучи солнца падают на рябь ровной сеткой, преломляются и копятся на дне.
    // Где рябь собрала их вместе — яркая прожилка
    static float[] Caustics()
    {
        const int PerPixel = 3;
        int rays = Size * PerPixel;
        var slopes = Slopes(Spectrum(19, 26, 2f, 9f, 2.1f, 1f), rays, 0.030f);
        var light = new float[Size * Size];
        for (int y = 0; y < rays; y++)
            for (int x = 0; x < rays; x++)
            {
                var hit = (new float2(x + 0.5f, y + 0.5f) / rays - slopes[y * rays + x]) * Size - 0.5f;
                var cell = (int2)math.floor(hit);
                var t = hit - cell;
                Add(cell, (1f - t.x) * (1f - t.y));
                Add(cell + new int2(1, 0), t.x * (1f - t.y));
                Add(cell + new int2(0, 1), (1f - t.x) * t.y);
                Add(cell + 1, t.x * t.y);
            }
        // Среднее — 1. Прожилки в несколько раз ярче, их верх срезается
        for (int i = 0; i < light.Length; i++)
            light[i] = light[i] / (PerPixel * PerPixel) * 0.3f;
        return light;

        void Add(int2 cell, float value)
        {
            int x = (cell.x % Size + Size) % Size, y = (cell.y % Size + Size) % Size;
            light[y * Size + x] += value;
        }
    }

    // Стенка между ячейками: 1 на границе двух ближайших точек, 0 внутри. cells ячеек на плитку
    static float Web(float2 uv, int cells, uint seed)
    {
        var p = uv * cells;
        var cell = (int2)math.floor(p);
        float first = 9f, second = 9f;
        for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                var c = cell + new int2(dx, dy);
                var wrapped = (c % cells + cells) % cells;
                float d = math.distance(p, c + Hash(wrapped, seed));
                if (d < first)
                {
                    second = first;
                    first = d;
                }
                else
                    second = math.min(second, d);
            }
        return 1f - math.smoothstep(0f, 0.32f, second - first);
    }

    // Плавный шум из четырёх октав, повторяется через плитку
    static float Fbm(float2 uv, int cells, uint seed)
    {
        float sum = 0f, amplitude = 0.5f;
        for (int octave = 0; octave < 4; octave++, cells *= 2, amplitude *= 0.5f)
        {
            var p = uv * cells;
            var cell = (int2)math.floor(p);
            var t = p - cell;
            t = t * t * (3f - 2f * t);
            float V(int dx, int dy) => Hash(((cell + new int2(dx, dy)) % cells + cells) % cells, seed + (uint)octave).x;
            sum += amplitude * math.lerp(math.lerp(V(0, 0), V(1, 0), t.x), math.lerp(V(0, 1), V(1, 1), t.x), t.y);
        }
        return sum;
    }

    static float2 Hash(int2 cell, uint seed) => math.float2(math.hash(new int3(cell, (int)seed)) * (1f / uint.MaxValue),
        math.hash(new int3((int)seed * 31 + 7, cell)) * (1f / uint.MaxValue));

    // Растягивает на 0..1 без самых редких крайних значений
    static void Normalize(float[] values)
    {
        var sorted = (float[])values.Clone();
        Array.Sort(sorted);
        float low = sorted[sorted.Length / 100], high = sorted[sorted.Length - 1 - sorted.Length / 100];
        for (int i = 0; i < values.Length; i++)
            values[i] = math.saturate((values[i] - low) / (high - low));
    }

    static byte Byte(float value) => (byte)(math.saturate(value) * 255f + 0.5f);
}
