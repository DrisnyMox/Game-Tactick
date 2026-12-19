using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

// Карабин Островных Кочевников NomadCarbine — второй ствол после ScrapRifle (Docs/Lore.md, «Оружие»).
// Запускать после SetupScrapRifle.cs: префаб карабина — копия ScrapRifle.prefab с его точками, частицами, светом и звуком.
//  1. текстуры из FBX — в NomadCarbine_Textures, как у ScrapRifle; металл и шероховатость сводятся в одну картинку,
//     импорт 1024 для WebGL. Материал на шейдере Game Tactick/Gear: серые места (вставки рукояти, полоса и низ цевья,
//     затыльник приклада) красятся в цвет качества по маске NomadCarbine_quality.png. Маску пишет
//     Tools/Blender/quality_mask.py --part NomadCarbine из извлечённой текстуры: при первом запуске её ещё нет,
//     тогда скрипт останавливается после текстур — запусти маску и этот скрипт ещё раз;
//  2. NomadCarbine.prefab: у Model модель ScrapRifle заменена карабином. Масштаб ставит рукоять под кисть
//     (линия ствола над рукоятью на той же высоте, что у ScrapRifle), сдвиг ставит пистолетную рукоять на линию
//     рукояти ScrapRifle, на 4 см ближе к плечу: положение ствола в кисти (SurvivorShooter.weaponLocalPosition) одно
//     на все стволы, правую кисть на рукоять переносит IK;
//  3. дуло, вспышка, дым, свет и звук переезжают к дульному тормозу карабина, гильза — к окну затвора справа;
//  4. хват кистей считается, как в SetupScrapRifle.cs: правая — на пистолетной рукояти, левая — на цевье у серой полосы;
//  5. свойства ствола (ShooterWeapon): высокий темп, лёгкий ход, урон слабеет на дальности; свой звук выстрела
//     Assets/Audio/Generated/NomadCarbineFire_1..4.wav собирается здесь же из записи Invector Rifle@Fire.wav (выше,
//     короче, ярче), раскат NomadCarbineFireTail.wav — синтезом: очередь карабина должны узнавать на слух;
//  6. SurvivorShooter.arsenal у PlayerSurvivor — все стволы из Assets/Weapons, ScrapRifle первым.
// Запуск через Unity CLI (из корня проекта):
//     unity command run_script --file Tools/Unity/SetupNomadCarbine.cs
public static class SetupNomadCarbine
{
    const string Folder = "Assets/Weapons/";
    const string ModelPath = Folder + "NomadCarbine.fbx";
    const string TexturesFolder = Folder + "NomadCarbine_Textures";
    const string BaseName = "texture_pbr_20260108";
    const string MaskPath = TexturesFolder + "/NomadCarbine_quality.png";
    const string MaterialPath = Folder + "NomadCarbine.mat";
    const string RiflePath = Folder + "ScrapRifle.prefab";
    const string CarbinePath = Folder + "NomadCarbine.prefab";
    const string ShaderName = "Game Tactick/Gear";
    const int MaxTextureSize = 1024;
    const string PlayerPath = "Assets/Characters/Survivor/PlayerSurvivor.prefab";
    const string PosesPath = "Assets/ThirdParty/Invector/Shooter/3DModels/Animations/Shooter_UpperBodyPoses.fbx";
    const string FireSoundFolder = "Assets/Audio/Generated";
    // Первый звук карабина, один на все выстрелы: очередь звучала одной записью по кругу
    const string OldFireSoundPath = FireSoundFolder + "/NomadCarbineFire.wav";
    const int FireVariants = 4;
    const string RifleFirePath = "Assets/ThirdParty/Invector/Shooter/Audio/Weapons/Rifle@Fire.wav";
    const string FireTailPath = FireSoundFolder + "/NomadCarbineFireTail.wav";
    const int Rate = 44100;

    // Точки карабина в осях его меша в Unity (как в FBX: ствол по -X, верх +Y, правый бок +Z; метры файла, длина 1,17),
    // замерены по вершинам и серым граням текстуры
    // Пистолетная рукоять: середина вставок, ось вниз и назад
    static readonly Vector3 MeshGrip = new(0.206f, 0.159f, 0f);
    static readonly Vector3 MeshGripDown = new(0.43f, -0.9f, 0f);
    // Цевьё у задней части серой полосы (полоса от -0,25 до -0,33): сечение от 0,235 до 0,406 по высоте, кулак
    // обхватывает его нижнюю часть. Дальше вперёд левая рука в позе прицела не дотягивается
    static readonly Vector3 MeshHandguard = new(-0.26f, 0.29f, 0f);
    // Конец дульного тормоза на оси ствола
    static readonly Vector3 MeshMuzzle = new(-0.595f, 0.345f, 0f);
    // Окно затвора на правом боку
    static readonly Vector3 MeshEjection = new(-0.02f, 0.37f, 0.05f);

    // Пистолетная рукоять ScrapRifle в осях Model (SetupScrapRifle.PistolGripCenter)
    static readonly Vector3 RifleGrip = new(-0.005f, -0.055f, -0.165f);
    // Рукоять карабина на 4 см ближе к плечу: у цевья ScrapRifle левая рука уже у предела, а цевьё карабина дальше
    // от рукояти. Приклад при этом встаёт туда же, где приклад ScrapRifle
    static readonly Vector3 CarbineGrip = RifleGrip + new Vector3(0f, 0f, -0.04f);
    // При 0,6 линия ствола над серединой рукояти на 0,11 м, как у ScrapRifle; длина 0,7 м против 0,87 у винтовки
    const float Scale = 0.6f;
    static readonly Quaternion MeshToModel = Quaternion.Euler(0f, 90f, 0f);
    static Vector3 Offset => CarbineGrip - MeshToModel * (MeshGrip * Scale);
    static Vector3 ToModel(Vector3 mesh) => Offset + MeshToModel * (mesh * Scale);

    // Левая кисть — как у ScrapRifle: ладонь под цевьём, большой палец вперёд по левому боку, запястье снизу слева
    static readonly Vector3 HandguardBack = new(0f, 0f, -1f);
    static readonly Vector3 LeftWristSide = new(-0.5f, -0.85f, 0f);

    public static string Main()
    {
        var log = new StringBuilder();
        var material = BuildMaterial(log);
        if (material == null)
            return log.ToString();
        var importer = (ModelImporter)AssetImporter.GetAtPath(ModelPath);
        importer.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), "Material"), material);
        importer.SaveAndReimport();
        var fireClips = BuildFireSounds(log);
        var fireTail = BuildFireTail(log);
        BuildPrefab(fireClips, fireTail, log);
        FitHands(log);
        SetArsenal(log);
        AssetDatabase.SaveAssets();
        return log.ToString();
    }

    // ---------- 1. Материал ----------

    static Material BuildMaterial(StringBuilder log)
    {
        var importer = (ModelImporter)AssetImporter.GetAtPath(ModelPath);
        if (!AssetDatabase.IsValidFolder(TexturesFolder))
        {
            AssetDatabase.CreateFolder(Folder.TrimEnd('/'), Path.GetFileName(TexturesFolder));
            log.AppendLine($"ExtractTextures: {importer.ExtractTextures(TexturesFolder)}");
            AssetDatabase.Refresh();
        }

        string Tex(string suffix) => $"{TexturesFolder}/{BaseName}{suffix}.jpeg";
        var metalSmoothPath = $"{TexturesFolder}/{BaseName}_metallic_smoothness.png";
        WriteMetallicSmoothness(Tex("_metallic"), Tex("_roughness"), metalSmoothPath);
        AssetDatabase.ImportAsset(metalSmoothPath);

        SetImport(Tex(""), t => { });
        SetImport(Tex("_normal"), t => t.textureType = TextureImporterType.NormalMap);
        SetImport(metalSmoothPath, t => t.sRGBTexture = false);
        // Исходные металл и шероховатость материал не использует, в сборку они не попадут
        SetImport(Tex("_metallic"), t => { });
        SetImport(Tex("_roughness"), t => { });

        if (!File.Exists(MaskPath))
        {
            log.AppendLine($"нет маски {MaskPath}: запусти Tools/Blender/quality_mask.py --part NomadCarbine и этот скрипт ещё раз");
            return null;
        }
        // Маску пишет Blender: Unity о новом файле ещё не знает
        AssetDatabase.ImportAsset(MaskPath);
        SetImport(MaskPath, t =>
        {
            t.sRGBTexture = false;
            t.textureCompression = TextureImporterCompression.CompressedHQ;
        });

        var mat = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
        if (mat == null)
        {
            mat = new Material(Shader.Find(ShaderName));
            AssetDatabase.CreateAsset(mat, MaterialPath);
        }
        mat.shader = Shader.Find(ShaderName);
        mat.SetTexture("_QualityMask", AssetDatabase.LoadAssetAtPath<Texture2D>(MaskPath));
        mat.SetColor("_QualityColor", Color.white);
        float luma = MaskedLuma(Tex(""), MaskPath);
        mat.SetFloat("_QualityLuma", luma);
        mat.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(Tex("")));
        mat.SetColor("_BaseColor", Color.white);
        mat.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>(Tex("_normal")));
        mat.EnableKeyword("_NORMALMAP");
        mat.SetTexture("_MetallicGlossMap", AssetDatabase.LoadAssetAtPath<Texture2D>(metalSmoothPath));
        mat.EnableKeyword("_METALLICSPECGLOSSMAP");
        mat.SetFloat("_Smoothness", 1f);
        EditorUtility.SetDirty(mat);
        log.AppendLine($"material {MaterialPath}: средняя яркость серых мест {luma:F3}");
        return mat;
    }

    static void SetImport(string path, System.Action<TextureImporter> change)
    {
        var t = (TextureImporter)AssetImporter.GetAtPath(path);
        t.maxTextureSize = MaxTextureSize;
        change(t);
        t.SaveAndReimport();
    }

    static void WriteMetallicSmoothness(string metallicPath, string roughnessPath, string outPath)
    {
        var metallic = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
        var roughness = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
        metallic.LoadImage(File.ReadAllBytes(metallicPath));
        roughness.LoadImage(File.ReadAllBytes(roughnessPath));
        var m = metallic.GetPixels32();
        var r = roughness.GetPixels32();
        var result = new Color32[m.Length];
        for (int i = 0; i < m.Length; i++)
            result[i] = new Color32(m[i].r, m[i].r, m[i].r, (byte)(255 - r[i].r));
        var output = new Texture2D(metallic.width, metallic.height, TextureFormat.RGBA32, false, true);
        output.SetPixels32(result);
        File.WriteAllBytes(outPath, output.EncodeToPNG());
        Object.DestroyImmediate(metallic);
        Object.DestroyImmediate(roughness);
        Object.DestroyImmediate(output);
    }

    // Средняя линейная яркость текстуры под маской, как в SetupGear.cs: шейдер делит на неё яркость пикселя,
    // и середина серого места становится ровно цветом качества
    static float MaskedLuma(string colorPath, string maskPath)
    {
        var color = new Texture2D(2, 2);
        var mask = new Texture2D(2, 2);
        color.LoadImage(File.ReadAllBytes(colorPath));
        mask.LoadImage(File.ReadAllBytes(maskPath));
        if (color.width != mask.width || color.height != mask.height)
            throw new System.InvalidOperationException($"{maskPath}: {mask.width}x{mask.height}, а у текстуры {color.width}x{color.height}");
        var c = color.GetPixels32();
        var m = mask.GetPixels32();
        double sum = 0, weight = 0;
        for (int i = 0; i < c.Length; i++)
        {
            float w = m[i].r / 255f;
            if (w < 0.5f)
                continue;
            var linear = ((Color)c[i]).linear;
            sum += w * (0.2126 * linear.r + 0.7152 * linear.g + 0.0722 * linear.b);
            weight += w;
        }
        Object.DestroyImmediate(color);
        Object.DestroyImmediate(mask);
        if (weight == 0)
            throw new System.InvalidOperationException($"{maskPath}: маска пустая");
        return (float)(sum / weight);
    }

    // ---------- 5. Звук выстрела ----------

    // Выстрел карабина — из настоящей записи Rifle@Fire.wav (её же играет ScrapRifle): синтез выстрела не удался,
    // шум с затуханием звучал как помещение, короткие ударные волны — как удар по железному листу. Запись
    // поднята на 3–5 полутонов (короче ствол и легче выстрел), верх ярче, самый низ слабее, комнатный хвост записи
    // гаснет после 60 мс: простор даёт отдельный раскат (BuildFireTail). Вариантов FireVariants с разной высотой
    // и окраской: ShooterWeapon берёт случайный на каждый выстрел и чуть сдвигает высоту, очередь не звучит одной
    // записью по кругу
    static AudioClip[] BuildFireSounds(StringBuilder log)
    {
        AssetDatabase.DeleteAsset(OldFireSoundPath);
        var rifle = ReadWav(RifleFirePath);
        var clips = new AudioClip[FireVariants];
        for (int v = 0; v < FireVariants; v++)
        {
            var rnd = new System.Random(101 + v * 37);
            float Vary(float value, float share) => value * (1f + share * ((float)rnd.NextDouble() * 2f - 1f));
            float pitch = Mathf.Pow(2f, (3f + 2f * v / (FireVariants - 1)) / 12f);
            int length = Mathf.Min((int)((rifle.Length - 1) / pitch), Mathf.RoundToInt(Rate * 0.3f));
            var s = new float[length];
            for (int i = 0; i < length; i++)
            {
                float x = i * pitch;
                int k = (int)x;
                s[i] = Mathf.Lerp(rifle[k], rifle[k + 1], x - k);
            }
            var low = LowPass(s, 1800f);
            var sub = LowPass(LowPass(s, 90f), 90f);
            float bright = Vary(0.35f, 0.3f), cut = Vary(0.5f, 0.2f), hold = Vary(0.06f, 0.15f);
            for (int i = 0; i < length; i++)
            {
                float t = (float)i / Rate;
                s[i] = (s[i] + bright * (s[i] - low[i]) - cut * sub[i]) * Mathf.Exp(-Mathf.Max(0f, t - hold) / 0.05f);
            }
            float peak = s.Max(Mathf.Abs);
            for (int i = 0; i < length; i++)
                s[i] *= 0.98f / peak;
            // Последние 10 мс гаснут в ноль: без этого конец обрывается щелчком
            int fade = Rate / 100;
            for (int i = 0; i < fade; i++)
                s[length - 1 - i] *= (float)i / fade;

            var path = $"{FireSoundFolder}/NomadCarbineFire_{v + 1}.wav";
            WriteWav(path, s);
            float rms = Mathf.Sqrt(s.Sum(x => x * x) / length);
            log.AppendLine($"sound {path}: {length * 1000 / Rate} ms, выше на {12f * Mathf.Log(pitch, 2f):F1} полутона, " +
                           $"средняя громкость {rms:F3}");
            clips[v] = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
        }
        return clips;
    }

    // Отсчёты WAV моно 16 бит с частотой Rate; другой формат — исключение, а не тихая порча звука
    static float[] ReadWav(string path)
    {
        using var reader = new BinaryReader(File.OpenRead(path));
        reader.ReadBytes(12);
        while (true)
        {
            string id = Encoding.ASCII.GetString(reader.ReadBytes(4));
            int size = reader.ReadInt32();
            if (id == "fmt ")
            {
                var format = reader.ReadBytes(size);
                short channels = System.BitConverter.ToInt16(format, 2), bits = System.BitConverter.ToInt16(format, 14);
                int rate = System.BitConverter.ToInt32(format, 4);
                if (channels != 1 || bits != 16 || rate != Rate)
                    throw new InvalidDataException($"{path}: {channels} канал(а), {bits} бит, {rate} Гц, нужен моно 16 бит {Rate} Гц");
            }
            else if (id == "data")
            {
                var samples = new float[size / 2];
                for (int i = 0; i < samples.Length; i++)
                    samples[i] = reader.ReadInt16() / 32768f;
                return samples;
            }
            else
                reader.ReadBytes(size + (size & 1));
        }
    }

    // Отзвук выстрела на открытом месте, 2,5 с: глухой раскат от дальних склонов и леса. Сразу после выстрела —
    // тишина: густой шум с верхами вплотную к выстрелу звучит как эхо помещения или коридора. Раскат нарастает
    // к 0,12 с, держится ровно до 0,35 с (в очереди ShooterWeapon держит отзвук на этом отрезке, fireTailHoldFrom
    // и fireTailHoldTo) и гаснет. Верхов почти нет: срез падает с 700 до 180 Гц, дальние отражения глохнут
    // в воздухе и листве. Отдельных эхо тоже нет: они слышны ступеньками
    static AudioClip BuildFireTail(StringBuilder log)
    {
        var rnd = new System.Random(7);
        int length = Rate * 5 / 2;
        var white = new float[length];
        for (int i = 0; i < length; i++)
            white[i] = (float)rnd.NextDouble() * 2f - 1f;
        var roll = new float[length];
        float r1 = 0f, r2 = 0f;
        for (int i = 0; i < length; i++)
        {
            float t = (float)i / Rate;
            float hz = 180f + 520f * Mathf.Exp(-t / 0.5f);
            float a = 1f - Mathf.Exp(-2f * Mathf.PI * hz / Rate);
            r1 += a * (white[i] - r1);
            r2 += a * (r1 - r2);
            roll[i] = r2 * TailEnvelope(t);
        }
        // Гул ниже 100 Гц — из другого куска шума, чтобы не повторять раскат
        var sub = LowPass(LowPass(white.Reverse().ToArray(), 100f), 100f);
        for (int i = 0; i < length; i++)
            sub[i] *= TailEnvelope((float)i / Rate);
        var s = new float[length];
        Add(s, roll, 1f);
        Add(s, sub, 0.7f);
        float peak = s.Max(Mathf.Abs);
        for (int i = 0; i < length; i++)
            s[i] *= FireTailPeak / peak;
        int fade = Rate * 3 / 10;
        for (int i = 0; i < fade; i++)
            s[length - 1 - i] *= (float)i / fade;
        WriteWav(FireTailPath, s);
        float rms = Mathf.Sqrt(s.Sum(x => x * x) / length);
        log.AppendLine($"sound {FireTailPath}: {length * 1000 / Rate} ms, средняя громкость {rms:F3}");
        return AssetDatabase.LoadAssetAtPath<AudioClip>(FireTailPath);
    }

    // Громкость раската: тишина до 0,02 с, рост к 0,12 с, ровно до 0,35 с, дальше гаснет за ~2 с
    static float TailEnvelope(float t) =>
        Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.02f, 0.12f, t)) * Mathf.Exp(-Mathf.Max(0f, t - 0.35f) / 0.5f);

    // Раскат тише выстрела: он издалека
    const float FireTailPeak = 0.25f;

    // Слагаемое с громкостью gain от своего пика: так доли слагаемых не зависят от фильтров
    static void Add(float[] sum, float[] part, float gain)
    {
        float peak = part.Max(Mathf.Abs);
        for (int i = 0; i < sum.Length; i++)
            sum[i] += part[i] * gain / peak;
    }

    // Однополюсный фильтр низких частот: срез hz, спад 6 дБ на октаву (два подряд — 12)
    static float[] LowPass(float[] x, float hz)
    {
        float a = 1f - Mathf.Exp(-2f * Mathf.PI * hz / Rate), l = 0f;
        var y = new float[x.Length];
        for (int i = 0; i < x.Length; i++)
            y[i] = l += a * (x[i] - l);
        return y;
    }

    static void WriteWav(string path, float[] s)
    {
        Directory.CreateDirectory(FireSoundFolder);
        using (var writer = new BinaryWriter(File.Create(path)))
        {
            writer.Write(Encoding.ASCII.GetBytes("RIFF"));
            writer.Write(36 + s.Length * 2);
            writer.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
            writer.Write(16);
            writer.Write((short)1);
            writer.Write((short)1);
            writer.Write(Rate);
            writer.Write(Rate * 2);
            writer.Write((short)2);
            writer.Write((short)16);
            writer.Write(Encoding.ASCII.GetBytes("data"));
            writer.Write(s.Length * 2);
            foreach (var sample in s)
                writer.Write((short)Mathf.RoundToInt(Mathf.Clamp(sample * 0.98f, -1f, 1f) * short.MaxValue));
        }
        AssetDatabase.ImportAsset(path);
    }

    // ---------- 2–3, 5. Префаб ----------

    static void BuildPrefab(AudioClip[] fireClips, AudioClip fireTail, StringBuilder log)
    {
        AssetDatabase.DeleteAsset(CarbinePath);
        AssetDatabase.CopyAsset(RiflePath, CarbinePath);
        var root = PrefabUtility.LoadPrefabContents(CarbinePath);
        root.name = "NomadCarbine";
        var model = root.transform.Find("Model");
        Object.DestroyImmediate(model.Find("ScrapRifle").gameObject);

        var carbine = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath), model);
        carbine.name = "NomadCarbine";
        // Корень FBX уже несёт масштаб 100 (единицы файла — сантиметры)
        float fileScale = carbine.transform.localScale.x;
        carbine.transform.SetLocalPositionAndRotation(Offset, MeshToModel);
        carbine.transform.localScale = Vector3.one * fileScale * Scale;
        foreach (var r in carbine.GetComponentsInChildren<Renderer>())
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;

        // Всё, что у дула, едет на столько же, на сколько дуло карабина от дула ScrapRifle
        var muzzle = model.Find("muzzle");
        muzzle.localRotation = Quaternion.identity;
        var muzzleShift = ToModel(MeshMuzzle) + Vector3.forward * 0.01f - muzzle.localPosition;
        var particles = model.Find("Particles");
        foreach (Transform t in new[] { muzzle, model.Find("Point light"), model.Find("AudioSource") }.Concat(
                     particles.Cast<Transform>().Where(p => !p.name.StartsWith("Capsule"))))
            t.position += model.TransformVector(muzzleShift);
        var shell = particles.Find("Capsule_rif");
        shell.position = model.TransformPoint(ToModel(MeshEjection));
        log.AppendLine($"muzzle {muzzle.localPosition:F3} (сдвиг {muzzleShift:F3}), shell {model.InverseTransformPoint(shell.position):F3}");

        var weapon = new SerializedObject(root.GetComponent<ShooterWeapon>());
        // Высокий темп и лёгкий ход, но пуля слабеет за 20 м: карабин для ближнего боя и манёвра, ScrapRifle —
        // для средней и дальней дистанции. Урон в упор за секунду чуть выше, чем у ScrapRifle (16 / 0,07 против
        // 20 / 0,1), на 50 м — вдвое ниже
        weapon.FindProperty("muzzleFlashSet").objectReferenceValue =
            AssetDatabase.LoadAssetAtPath<MuzzleFlashSet>("Assets/Weapons/MuzzleFlashes/NomadCarbine.asset");
        weapon.FindProperty("magazineSize").intValue = 30;
        weapon.FindProperty("tracerMaterial").objectReferenceValue =
            AssetDatabase.LoadAssetAtPath<Material>("Assets/Weapons/BulletTracer.mat");
        weapon.FindProperty("muzzleStyle").enumValueIndex = (int)ShooterWeapon.MuzzleStyle.Carbine;
        weapon.FindProperty("fireInterval").floatValue = 0.07f;
        weapon.FindProperty("reloadTime").floatValue = 2f;
        weapon.FindProperty("range").floatValue = 200f;
        weapon.FindProperty("damage").floatValue = 16f;
        weapon.FindProperty("falloffStart").floatValue = 20f;
        weapon.FindProperty("falloffEnd").floatValue = 50f;
        weapon.FindProperty("farDamageShare").floatValue = 0.5f;
        weapon.FindProperty("hitImpulse").floatValue = 3f;
        weapon.FindProperty("jumpKnockdownChance").floatValue = 0.12f;
        weapon.FindProperty("jumpKnockbackSpeed").floatValue = 3.2f;
        weapon.FindProperty("jumpHitPointImpulse").floatValue = 16f;
        weapon.FindProperty("farKnockbackShare").floatValue = 0.45f;
        weapon.FindProperty("craterRadiusInVoxels").floatValue = 0.8f;
        weapon.FindProperty("spreadAngle").floatValue = 0.35f;
        weapon.FindProperty("spreadBloomPerShot").floatValue = 0.15f;
        weapon.FindProperty("maxSpreadAngle").floatValue = 0.85f;
        weapon.FindProperty("spreadRecovery").floatValue = 1.2f;
        // Вверх уводит слабее, зато вбок гуляет сильнее: очередь кучная вблизи, вдаль расползается
        weapon.FindProperty("recoilPitch").floatValue = 0.22f;
        weapon.FindProperty("recoilYaw").floatValue = 0.15f;
        weapon.FindProperty("kickAngle").floatValue = 1.8f;
        weapon.FindProperty("aimMoveSpeed").floatValue = 2.6f;
        weapon.FindProperty("moveSpeedScale").floatValue = 1.08f;
        // Бот с карабином подходит ближе
        weapon.FindProperty("botFireDistance").floatValue = 30f;
        weapon.FindProperty("botKeepDistance").floatValue = 8f;
        // Свой выстрел: перезарядка и щелчок пустого магазина — как у ScrapRifle
        weapon.FindProperty("fireClip").objectReferenceValue = fireClips[0];
        var variants = weapon.FindProperty("fireVariants");
        variants.arraySize = fireClips.Length - 1;
        for (int i = 1; i < fireClips.Length; i++)
            variants.GetArrayElementAtIndex(i - 1).objectReferenceValue = fireClips[i];
        weapon.FindProperty("fireTailClip").objectReferenceValue = fireTail;
        weapon.ApplyModifiedPropertiesWithoutUndo();
        var source = model.Find("AudioSource").GetComponent<AudioSource>();
        source.pitch = 1f;
        // Основной клип источника — отзвук: иначе он звучал бы при каждом включении ствола в руке
        source.playOnAwake = false;
        source.loop = false;
        source.minDistance = 2.5f;

        PrefabUtility.SaveAsPrefabAsset(root, CarbinePath);
        PrefabUtility.UnloadPrefabContents(root);
        var renderer = AssetDatabase.LoadAssetAtPath<GameObject>(CarbinePath).GetComponentsInChildren<MeshRenderer>().Single();
        log.AppendLine($"carbine {CarbinePath}: scale {fileScale * Scale:F1}, bounds {renderer.bounds.size:F3}, " +
                       $"material {AssetDatabase.GetAssetPath(renderer.sharedMaterial)}");
    }

    // ---------- 4. Хват кистей (как в SetupScrapRifle.cs) ----------

    static void FitHands(StringBuilder log)
    {
        var player = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPath);
        var shooter = new SerializedObject(player.GetComponent<SurvivorShooter>());
        var weaponPosition = shooter.FindProperty("weaponLocalPosition").vector3Value;
        var weaponRotation = Quaternion.Euler(shooter.FindProperty("weaponLocalEuler").vector3Value);

        var body = Object.Instantiate(player);
        var animator = body.GetComponent<Animator>();
        AssetDatabase.LoadAllAssetsAtPath(PosesPath).OfType<AnimationClip>().Single(c => c.name == "Aiming@Rifle").SampleAnimation(body, 0f);

        var root = PrefabUtility.LoadPrefabContents(CarbinePath);
        var model = root.transform.Find("Model");
        // Ствол на кисти из анимации, как его ставит SurvivorShooter: отсюда оси Model в мире
        var rightHand = animator.GetBoneTransform(HumanBodyBones.RightHand);
        var rifleRotation = rightHand.rotation * weaponRotation;
        var rifleOrigin = rightHand.TransformPoint(weaponPosition);
        var modelRotation = rifleRotation * model.localRotation;
        var modelOrigin = rifleOrigin + rifleRotation * model.localPosition;
        Vector3 InModel(Vector3 world) => Quaternion.Inverse(modelRotation) * (world - modelOrigin);

        var gripCenter = ToModel(MeshGrip);
        var gripDown = MeshToModel * MeshGripDown;
        var handInModel = Quaternion.Inverse(modelRotation) * rightHand.rotation;
        var rightFist = Fist(animator, rightHand, true, log);
        var rightRotation = Align(rightFist, gripDown, handInModel * rightFist.wrist);
        SetPoint(model, "rightHandIK", gripCenter - rightRotation * rightFist.center, rightRotation);
        log.AppendLine($"right hand moves {(InModel(rightHand.position) - (gripCenter - rightRotation * rightFist.center)).magnitude:F3} m, " +
                       $"turns {Quaternion.Angle(handInModel, rightRotation):F0}°");

        var leftHand = animator.GetBoneTransform(HumanBodyBones.LeftHand);
        var leftFist = Fist(animator, leftHand, false, log);
        var leftRotation = Align(leftFist, HandguardBack, LeftWristSide);
        var handguard = ToModel(MeshHandguard);
        SetPoint(model, "leftHandIK", handguard - leftRotation * leftFist.center, leftRotation);
        // Дотянется ли левая рука: от плеча до кисти на цевье против длины плеча и предплечья
        var leftUpper = animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
        var leftLower = animator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
        float armLength = Vector3.Distance(leftUpper.position, leftLower.position) + Vector3.Distance(leftLower.position, leftHand.position);
        var leftTarget = modelOrigin + modelRotation * (handguard - leftRotation * leftFist.center);
        var rifleLeft = AssetDatabase.LoadAssetAtPath<GameObject>(RiflePath).transform.Find("Model/leftHandIK").localPosition;
        log.AppendLine($"left hand: shoulder to grip {Vector3.Distance(leftUpper.position, leftTarget):F3} m " +
                       $"(ScrapRifle {Vector3.Distance(leftUpper.position, modelOrigin + modelRotation * rifleLeft):F3} m), arm {armLength:F3} m");

        PrefabUtility.SaveAsPrefabAsset(root, CarbinePath);
        PrefabUtility.UnloadPrefabContents(root);
        Object.DestroyImmediate(body);
    }

    // Кулак в осях кости кисти: центр оси, вокруг которой согнуты пальцы, её направление от указательного
    // к мизинцу и направление от оси к запястью
    struct HandFist
    {
        public Vector3 center, axis, wrist;
    }

    static HandFist Fist(Animator animator, Transform hand, bool right, StringBuilder log)
    {
        Vector3 Local(Transform t) => Quaternion.Inverse(hand.rotation) * (t.position - hand.position);
        Transform Bone(int finger, int joint) => animator.GetBoneTransform((HumanBodyBones)((int)(right ? HumanBodyBones.RightThumbProximal : HumanBodyBones.LeftThumbProximal) + finger * 3 + joint));
        // Указательный правой лежит на спуске, рукоять обхватывают остальные
        var fingers = right ? new[] { 2, 3, 4 } : new[] { 1, 2, 3, 4 };
        var center = fingers.Select(f => Circle(Local(Bone(f, 0)), Local(Bone(f, 1)), Local(Bone(f, 2))))
            .Aggregate(Vector3.zero, (a, b) => a + b) / fingers.Length;
        var axis = (Local(Bone(4, 0)) - Local(Bone(1, 0))).normalized;
        log.AppendLine($"{hand.name}: fist center {center:F3}, {center.magnitude:F3} m from wrist");
        return new HandFist { center = center, axis = axis, wrist = Vector3.ProjectOnPlane(-center, axis).normalized };
    }

    // Поворот кисти в осях Model: ось кулака на ось детали, запястье от оси в сторону wristSide
    static Quaternion Align(HandFist fist, Vector3 axis, Vector3 wristSide)
    {
        axis = axis.normalized;
        return Quaternion.LookRotation(axis, Vector3.ProjectOnPlane(wristSide, axis)) * Quaternion.Inverse(Quaternion.LookRotation(fist.axis, fist.wrist));
    }

    // Центр окружности через три точки
    static Vector3 Circle(Vector3 p1, Vector3 p2, Vector3 p3)
    {
        var a = p1 - p3;
        var b = p2 - p3;
        var axb = Vector3.Cross(a, b);
        return p3 + Vector3.Cross(a.sqrMagnitude * b - b.sqrMagnitude * a, axb) / (2f * axb.sqrMagnitude);
    }

    static void SetPoint(Transform model, string name, Vector3 position, Quaternion rotation)
    {
        var point = model.Find(name);
        point.SetLocalPositionAndRotation(position, rotation);
        point.localScale = Vector3.one;
    }

    // ---------- 6. Стволы игрока, ботов и рейдеров ----------

    static void SetArsenal(StringBuilder log)
    {
        var weapons = AssetDatabase.FindAssets("t:Prefab", new[] { Folder.TrimEnd('/') })
            .Select(g => AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(g)).GetComponent<ShooterWeapon>())
            .Where(w => w != null)
            .OrderBy(w => w.name == "ScrapRifle" ? 0 : 1).ThenBy(w => w.name)
            .ToArray();
        var root = PrefabUtility.LoadPrefabContents(PlayerPath);
        var so = new SerializedObject(root.GetComponent<SurvivorShooter>());
        var list = so.FindProperty("arsenal");
        list.arraySize = weapons.Length;
        for (int i = 0; i < weapons.Length; i++)
            list.GetArrayElementAtIndex(i).objectReferenceValue = weapons[i];
        so.ApplyModifiedPropertiesWithoutUndo();
        PrefabUtility.SaveAsPrefabAsset(root, PlayerPath);
        PrefabUtility.UnloadPrefabContents(root);
        log.AppendLine($"arsenal: {string.Join(", ", weapons.Select(w => w.name))}");
    }
}
