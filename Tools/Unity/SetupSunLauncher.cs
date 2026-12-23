using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

// Штурмовой гранатомёт Культа Солнца SunLauncher — третий ствол (Docs/Lore.md, «Оружие»). Стреляет не пулей,
// а снарядом со взрывом от удара (ShooterWeapon.projectile, префаб SunLauncherShell).
// Запускать после SetupScrapRifle.cs и SetupGrenade.cs: префаб гранатомёта — копия ScrapRifle.prefab с его точками,
// частицами, светом и звуком, снаряд — копия Grenade.prefab.
//  1. текстуры из FBX — в SunLauncher_Textures, как у NomadCarbine; металл и шероховатость сводятся в одну картинку,
//     импорт 1024 для WebGL. Материал на шейдере Game Tactick/Gear: серые места (вставки пистолетной рукояти,
//     полоса на передней рукояти, затыльник приклада) красятся в цвет качества по маске SunLauncher_quality.png.
//     Маску пишет Tools/Blender/quality_mask.py --part SunLauncher из извлечённой текстуры: при первом запуске её
//     ещё нет, тогда скрипт останавливается после текстур — запусти маску и этот скрипт ещё раз;
//  2. снаряд SunLauncherShell.prefab: граната со взрывом от удара, меньше радиус и урон, янтарный светящийся шар
//     со следом, чтобы дугу было видно;
//  3. SunLauncher.prefab: у Model модель ScrapRifle заменена гранатомётом. Размер и положение меша,
//     обе кисти и точка выстрела настраиваются вместе (для готового префаба — --entry FitModel);
//  4. дуло, вспышка, дым, свет и звук переезжают к дульному венцу; гильзы нет — она остаётся в барабане;
//  5. хват кистей считается, как в SetupScrapRifle.cs: правая — на пистолетной рукояти, левая — на вертикальной
//     передней рукояти (кулак вдоль рукояти, запястье сзади слева);
//  6. свойства ствола (ShooterWeapon): шесть снарядов, медленный темп, долгая перезарядка, сильная отдача, тяжёлый
//     ход. Звук выстрела — один из четырёх клипов launcher_field, без повтора подряд и с исходной высотой;
//  7. SurvivorShooter.arsenal у PlayerSurvivor — все стволы из Assets/Weapons, ScrapRifle первым.
// Запуск через Unity CLI (из корня проекта):
//     unity command run_script --file Tools/Unity/SetupSunLauncher.cs
public static class SetupSunLauncher
{
    const string Folder = "Assets/Weapons/";
    const string ModelPath = Folder + "SunLauncher.fbx";
    const string TexturesFolder = Folder + "SunLauncher_Textures";
    const string BaseName = "texture_pbr_20260108";
    const string MaskPath = TexturesFolder + "/SunLauncher_quality.png";
    const string MaterialPath = Folder + "SunLauncher.mat";
    const string RiflePath = Folder + "ScrapRifle.prefab";
    const string LauncherPath = Folder + "SunLauncher.prefab";
    const string GrenadePath = Folder + "Grenade.prefab";
    const string ShellPath = Folder + "SunLauncherShell.prefab";
    const string ShellMaterialPath = Folder + "SunLauncherShell.mat";
    const string TrailMaterialPath = Folder + "SunLauncherTrail.mat";
    const string ShaderName = "Game Tactick/Gear";
    const int MaxTextureSize = 1024;
    const string PlayerPath = "Assets/Characters/Survivor/PlayerSurvivor.prefab";
    const string PosesPath = "Assets/ThirdParty/Invector/Shooter/3DModels/Animations/Shooter_UpperBodyPoses.fbx";

    // Точки гранатомёта в осях его меша в Unity (ствол по +X, верх +Y, правый бок -Z; метры файла, длина 1,17),
    // замерены по вершинам и снимкам сбоку с сеткой. У карабина ствол по -X: модели из генератора лежат по-разному
    // Пистолетная рукоять: середина серой вставки, ось вниз и назад
    static readonly Vector3 MeshGrip = new(-0.338f, 0.12f, 0f);
    static readonly Vector3 MeshGripDown = new(-0.40f, -0.92f, 0f);
    // Вертикальная передняя рукоять (сечение 8 × 8 см, от 0,0 до 0,25 по высоте): центр кулака — ось, вокруг
    // которой согнуты пальцы, а ладонь и костяшки выше неё. При 0,13 кисть обхватывала рукоять у самого кожуха,
    // при 0,10 — середину, над серой полосой
    static readonly Vector3 MeshForegrip = new(0.289f, 0.10f, 0f);
    // Конец дульного венца на оси ствола
    static readonly Vector3 MeshMuzzle = new(0.523f, 0.323f, 0f);

    // Пистолетная рукоять ScrapRifle в осях Model (SetupScrapRifle.PistolGripCenter)
    static readonly Vector3 RifleGrip = new(-0.005f, -0.055f, -0.165f);
    // Низкая посадка в Aiming@Rifle: ствол на уровне груди, приклад у верхней части правой руки.
    static readonly Vector3 GripShift = new(0.0481f, -0.0176f, -0.0680f);
    const float AimYaw = 7.8f;
    const float Scale = 0.70f;
    static readonly Quaternion MeshToModel = Quaternion.Euler(0f, -90f, 0f);
    static Vector3 Offset => RifleGrip - MeshToModel * (MeshGrip * Scale);
    static Vector3 ToModel(Vector3 mesh) => Offset + MeshToModel * (mesh * Scale);

    // Левая кисть на вертикальной рукояти: кулак вдоль неё (указательный сверху), запястье сзади и слева
    static readonly Vector3 ForegripDown = new(0f, -1f, 0f);
    static readonly Vector3 LeftWristSide = new(-0.45f, 0f, -0.9f);

    public static string Main()
    {
        var log = new StringBuilder();
        var fireClips = LoadFireClips();
        var material = BuildMaterial(log);
        if (material == null)
            return log.ToString();
        var importer = (ModelImporter)AssetImporter.GetAtPath(ModelPath);
        importer.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), "Material"), material);
        importer.SaveAndReimport();
        var shell = BuildShell(log);
        BuildPrefab(shell, fireClips, log);
        log.AppendLine(FitModel());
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
            log.AppendLine($"нет маски {MaskPath}: запусти Tools/Blender/quality_mask.py --part SunLauncher и этот скрипт ещё раз");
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

    // ---------- 2. Снаряд ----------

    // Копия гранаты: тот же взрыв (огонь, пыль, вспышка, звук GrenadeExplosion.wav), но от удара и слабее ручной
    // гранаты — у гранатомёта шесть снарядов подряд. Радиус 4 м против 7, урон 80 против 120: прямое попадание
    // не уничтожает здорового с одного снаряда, но сбивает с ног всех в радиусе. Выбивает воксели в шаре ~0,9 м
    // (у гранаты ~1,6 м): укрытие ломается за пару снарядов
    static Grenade BuildShell(StringBuilder log)
    {
        AssetDatabase.DeleteAsset(ShellPath);
        AssetDatabase.CopyAsset(GrenadePath, ShellPath);
        var root = PrefabUtility.LoadPrefabContents(ShellPath);
        root.name = "SunLauncherShell";

        var body = root.GetComponent<Rigidbody>();
        body.mass = 0.25f;
        // Без сопротивления воздуха: SurvivorShooter считает дугу без него (Ballistics), и снаряд падает в точку прицела
        body.linearDamping = 0f;
        body.angularDamping = 0f;
        root.GetComponent<SphereCollider>().radius = 0.04f;

        // Янтарный светящийся шар 7 см, как снаряды в барабане
        var model = root.transform.Find("Model");
        model.localScale = Vector3.one * 0.07f;
        model.GetComponent<MeshRenderer>().sharedMaterial = ShellMaterial();
        model.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        // След: дугу снаряда видно даже на светлом небе, и видно, откуда стреляли
        var trail = model.gameObject.AddComponent<TrailRenderer>();
        trail.time = 0.65f;
        trail.minVertexDistance = 0.12f;
        trail.widthMultiplier = 0.24f;
        trail.widthCurve = new AnimationCurve(
            new Keyframe(0f, 0.55f),
            new Keyframe(0.32f, 1f),
            new Keyframe(1f, 0.18f));
        var gradient = new Gradient();
        gradient.SetKeys(
            new[] { new GradientColorKey(new Color(1f, 0.8f, 0.35f), 0f), new GradientColorKey(new Color(1f, 0.48f, 0.12f), 1f) },
            new[] { new GradientAlphaKey(0.95f, 0f), new GradientAlphaKey(0f, 1f) });
        trail.colorGradient = gradient;
        trail.sharedMaterial = TrailMaterial();
        trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        trail.receiveShadows = false;

        // Удаляем полётные VFX ручной гранаты (фитиль, шлейф, отскок, звук удара) — у снаряда свой шлейф и мгновенный взрыв при ударе
        foreach (var childName in new[] { "FuseHead", "ThrowTrail", "BounceDust", "ImpactAudio" })
            Object.DestroyImmediate(root.transform.Find(childName).gameObject);

        // Взрыв меньше гранаты: все слои частиц компактнее, вспышка и тряска слабее
        var grenade = new SerializedObject(root.GetComponent<Grenade>());
        var explosionProp = grenade.FindProperty("explosionParticles");
        for (int i = 0; i < explosionProp.arraySize; i++)
        {
            var ps = (ParticleSystem)explosionProp.GetArrayElementAtIndex(i).objectReferenceValue;
            var main = ps.main;
            main.startSizeMultiplier *= 0.6f;
            main.startSpeedMultiplier *= 0.72f;
            var shape = ps.shape;
            if (shape.enabled)
                shape.radius *= 0.6f;
        }

        var flashLight = root.transform.Find("Flash").GetComponent<Light>();
        flashLight.range = 11f;
        flashLight.intensity = 12f;

        foreach (var nullProp in new[] { "fuseSparks", "fuseBeacon", "fuseLight", "throwTrail", "bounceDust", "impactAudio" })
            grenade.FindProperty(nullProp).objectReferenceValue = null;

        grenade.FindProperty("blastShakeScale").floatValue = 0.6f;
        grenade.FindProperty("explodeOnImpact").boolValue = true;
        // Ни во что не попал за 4 с (улетел за край карты) — взрыв в воздухе
        grenade.FindProperty("fuseTime").floatValue = 4f;
        grenade.FindProperty("blastRadius").floatValue = 4f;
        grenade.FindProperty("damage").floatValue = 80f;
        grenade.FindProperty("knockSpeed").floatValue = 22f;
        grenade.FindProperty("knockLift").floatValue = 1f;
        grenade.FindProperty("fragmentBlastSpeed").floatValue = 13f;
        grenade.FindProperty("blockBreakThreshold").floatValue = 10f;
        grenade.FindProperty("debrisPower").floatValue = 3f;
        grenade.ApplyModifiedPropertiesWithoutUndo();

        PrefabUtility.SaveAsPrefabAsset(root, ShellPath);
        PrefabUtility.UnloadPrefabContents(root);
        log.AppendLine($"shell {ShellPath}: радиус взрыва 4 м, урон 80, воксели в шаре {4f * (1f - 10f / 13f):F2} м");
        return AssetDatabase.LoadAssetAtPath<Grenade>(ShellPath);
    }

    static Material ShellMaterial()
    {
        var material = AssetDatabase.LoadAssetAtPath<Material>(ShellMaterialPath);
        if (material == null)
        {
            material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            AssetDatabase.CreateAsset(material, ShellMaterialPath);
        }
        material.SetColor("_BaseColor", new Color(1f, 0.62f, 0.2f));
        material.SetFloat("_Metallic", 0f);
        material.SetFloat("_Smoothness", 0.6f);
        material.EnableKeyword("_EMISSION");
        material.SetColor("_EmissionColor", new Color(1f, 0.55f, 0.15f) * 3f);
        material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
        EditorUtility.SetDirty(material);
        return material;
    }

    // Градиент TrailRenderer хранит цвет и угасание янтарного послесвечения.
    static Material TrailMaterial()
    {
        var material = AssetDatabase.LoadAssetAtPath<Material>(TrailMaterialPath);
        if (material == null)
        {
            material = new Material(Shader.Find("Game Tactick/Bullet Tracer"));
            AssetDatabase.CreateAsset(material, TrailMaterialPath);
        }
        material.shader = Shader.Find("Game Tactick/Bullet Tracer");
        material.SetFloat("_MuzzleStyle", (float)ShooterWeapon.MuzzleStyle.Launcher);
        EditorUtility.SetDirty(material);
        return material;
    }

    // ---------- 3–4, 6. Префаб ----------

    static AudioClip[] LoadFireClips()
    {
        var clips = new AudioClip[4];
        for (int i = 0; i < clips.Length; i++)
        {
            string path = $"Assets/Audio/launcher_field_{i + 1:00}.wav";
            clips[i] = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
            if (clips[i] == null)
                throw new FileNotFoundException("Не удалось загрузить звук выстрела", path);
        }
        return clips;
    }

    static void SetFireSounds(SerializedObject weapon, AudioClip[] clips)
    {
        weapon.FindProperty("fireClip").objectReferenceValue = clips[0];
        var variants = weapon.FindProperty("fireVariants");
        variants.arraySize = clips.Length - 1;
        for (int i = 1; i < clips.Length; i++)
            variants.GetArrayElementAtIndex(i - 1).objectReferenceValue = clips[i];
        weapon.FindProperty("avoidRepeatFireClip").boolValue = true;
        weapon.FindProperty("firePitchJitter").floatValue = 0f;
        weapon.FindProperty("fireTailClip").objectReferenceValue = null;
    }

    static void BuildPrefab(Grenade shell, AudioClip[] fireClips, StringBuilder log)
    {
        AssetDatabase.DeleteAsset(LauncherPath);
        AssetDatabase.CopyAsset(RiflePath, LauncherPath);
        var root = PrefabUtility.LoadPrefabContents(LauncherPath);
        root.name = "SunLauncher";
        var model = root.transform.Find("Model");
        Object.DestroyImmediate(model.Find("ScrapRifle").gameObject);

        var launcher = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath), model);
        launcher.name = "SunLauncher";
        foreach (var r in launcher.GetComponentsInChildren<Renderer>())
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;

        var particles = model.Find("Particles");
        // Гильзы нет: она остаётся в барабане
        Object.DestroyImmediate(particles.Find("Capsule_rif").gameObject);

        var weapon = new SerializedObject(root.GetComponent<ShooterWeapon>());
        // Шесть снарядов в барабане, темп ~2 выстрела в секунду и долгая перезарядка: барабан заряжают по снаряду.
        // Снаряд со взрывом ломает укрытия и сбивает с ног всех рядом, но летит дугой и задевает и стрелка вблизи.
        // Тяжёлый: шаг с прицелом медленнее, чем со ScrapRifle, бег на 8% медленнее
        weapon.FindProperty("muzzleFlashSet").objectReferenceValue =
            AssetDatabase.LoadAssetAtPath<MuzzleFlashSet>("Assets/Weapons/MuzzleFlashes/SunLauncher.asset");
        weapon.FindProperty("magazineSize").intValue = 6;
        weapon.FindProperty("muzzleStyle").enumValueIndex = (int)ShooterWeapon.MuzzleStyle.Launcher;
        weapon.FindProperty("fireInterval").floatValue = 0.55f;
        weapon.FindProperty("reloadTime").floatValue = 3.6f;
        weapon.FindProperty("range").floatValue = 150f;
        weapon.FindProperty("projectile").objectReferenceValue = shell;
        // Дальше v²/g = 163 м снаряд не долетает; до 40 м дуга почти плоская
        weapon.FindProperty("projectileSpeed").floatValue = 40f;
        weapon.FindProperty("hitImpulse").floatValue = 0f;
        weapon.FindProperty("jumpKnockdownChance").floatValue = 0f;
        weapon.FindProperty("jumpKnockbackSpeed").floatValue = 0f;
        weapon.FindProperty("jumpHitPointImpulse").floatValue = 0f;
        weapon.FindProperty("farKnockbackShare").floatValue = 1f;
        weapon.FindProperty("spreadAngle").floatValue = 0f;
        weapon.FindProperty("spreadBloomPerShot").floatValue = 0f;
        weapon.FindProperty("maxSpreadAngle").floatValue = 0f;
        weapon.FindProperty("spreadRecovery").floatValue = 1f;
        weapon.FindProperty("shellParticles").objectReferenceValue = null;
        weapon.FindProperty("recoilPitch").floatValue = 2.2f;
        weapon.FindProperty("recoilYaw").floatValue = 0.5f;
        weapon.FindProperty("kickAngle").floatValue = 7f;
        weapon.FindProperty("aimMoveSpeed").floatValue = 1.5f;
        weapon.FindProperty("moveSpeedScale").floatValue = 0.92f;
        // Бот с гранатомётом не подходит ближе радиуса взрыва
        weapon.FindProperty("botFireDistance").floatValue = 45f;
        weapon.FindProperty("botKeepDistance").floatValue = 14f;
        SetFireSounds(weapon, fireClips);
        weapon.ApplyModifiedPropertiesWithoutUndo();
        var source = model.Find("AudioSource").GetComponent<AudioSource>();
        source.playOnAwake = false;
        source.minDistance = 3f;

        PrefabUtility.SaveAsPrefabAsset(root, LauncherPath);
        PrefabUtility.UnloadPrefabContents(root);
    }

    // ---------- 5. Хват кистей (как в SetupScrapRifle.cs) ----------

    public static string FitModel()
    {
        var log = new StringBuilder();
        var player = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPath);
        var shooter = new SerializedObject(player.GetComponent<SurvivorShooter>());
        var weaponPosition = shooter.FindProperty("weaponLocalPosition").vector3Value;
        var weaponRotation = Quaternion.Euler(shooter.FindProperty("weaponLocalEuler").vector3Value);

        var body = Object.Instantiate(player);
        var animator = body.GetComponent<Animator>();
        AssetDatabase.LoadAllAssetsAtPath(PosesPath).OfType<AnimationClip>().Single(c => c.name == "Aiming@Rifle").SampleAnimation(body, 0f);

        var root = PrefabUtility.LoadPrefabContents(LauncherPath);
        var model = root.transform.Find("Model");
        var rifleModel = AssetDatabase.LoadAssetAtPath<GameObject>(RiflePath).transform.Find("Model");
        var weapon = new SerializedObject(root.GetComponent<ShooterWeapon>());
        weapon.FindProperty("maxSupportShoulderAngle").floatValue = 45f;
        // Поворачиваем весь Model вокруг пистолетной рукояти вместе с дулом, эффектами и целями IK.
        var yaw = Quaternion.Euler(0f, AimYaw, 0f);
        model.SetLocalPositionAndRotation(
            rifleModel.localPosition + rifleModel.localRotation * (RifleGrip + GripShift - yaw * RifleGrip),
            rifleModel.localRotation * yaw);
        weapon.FindProperty("bareShoulderOffset").vector3Value = model.localRotation * (Vector3.left * 0.015f);
        weapon.FindProperty("bareShoulderElbowAngle").floatValue = 45f;
        weapon.ApplyModifiedPropertiesWithoutUndo();
        var launcher = model.Find("SunLauncher");
        // Берём масштаб из исходного FBX, чтобы повторная подгонка давала тот же размер.
        float fileScale = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath).transform.localScale.x;
        launcher.SetLocalPositionAndRotation(Offset, MeshToModel);
        launcher.localScale = Vector3.one * fileScale * Scale;

        var muzzle = model.Find("muzzle");
        var muzzlePosition = ToModel(MeshMuzzle) + Vector3.forward * 0.01f;
        var worldShift = model.TransformVector(muzzlePosition - muzzle.localPosition);
        if (worldShift != Vector3.zero)
        {
            foreach (var t in new[] { model.Find("Point light"), model.Find("AudioSource") }.Concat(
                         model.Find("Particles").Cast<Transform>().Where(p => !p.name.StartsWith("Capsule"))))
                t.position += worldShift;
        }
        muzzle.localPosition = muzzlePosition;
        log.AppendLine($"launcher scale {Scale:F2}, muzzle {muzzle.localPosition:F3}");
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
        var leftRotation = Align(leftFist, ForegripDown, LeftWristSide);
        var foregrip = ToModel(MeshForegrip);
        SetPoint(model, "leftHandIK", foregrip - leftRotation * leftFist.center, leftRotation);
        // Дотянется ли левая рука: от плеча до кисти на передней рукояти против длины плеча и предплечья
        var leftUpper = animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
        var leftLower = animator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
        float armLength = Vector3.Distance(leftUpper.position, leftLower.position) + Vector3.Distance(leftLower.position, leftHand.position);
        var leftTarget = modelOrigin + modelRotation * (foregrip - leftRotation * leftFist.center);
        var rifleLeft = rifleOrigin + rifleRotation * (rifleModel.localPosition +
                        rifleModel.localRotation * rifleModel.Find("leftHandIK").localPosition);
        log.AppendLine($"left hand: shoulder to grip {Vector3.Distance(leftUpper.position, leftTarget):F3} m " +
                       $"(ScrapRifle {Vector3.Distance(leftUpper.position, rifleLeft):F3} m), arm {armLength:F3} m");

        PrefabUtility.SaveAsPrefabAsset(root, LauncherPath);
        PrefabUtility.UnloadPrefabContents(root);
        Object.DestroyImmediate(body);
        return log.ToString();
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

    // ---------- 7. Стволы игрока, ботов и рейдеров ----------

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
