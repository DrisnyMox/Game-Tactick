using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// Собирает префаб дробовика из модели и точек хвата NomadCarbine, сохраняет материал и добавляет ствол в арсенал.
/// Маску качества строит Tools/Blender/quality_mask.py --part PirateShotgun, звук и вспышку — BuildPirateShotgunEffects.
/// Иконки для базы обновляет SetupEquipment.UpdateWeaponIcons.
/// </summary>
public static class SetupPirateShotgun
{
    const string Folder = "Assets/Weapons/";
    const string Name = "PirateShotgun";
    const string ModelPath = Folder + Name + ".fbx";
    const string PrefabPath = Folder + Name + ".prefab";
    const string ReferencePath = Folder + "NomadCarbine.prefab";
    const string PlayerPath = "Assets/Characters/Survivor/PlayerSurvivor.prefab";
    const string Textures = Folder + Name + "_Textures";
    const string Sound = "Assets/Audio/Generated/" + Name;
    const string TextureBase = Textures + "/texture_pbr_20260108";
    const string MaskPath = Textures + "/" + Name + "_quality.png";
    const int TextureSize = 1024;

    // Габариты и точки FBX в Unity: ствол по -X, верх по +Y. В кисти у всех стволов один посадочный узел.
    const float ModelScale = 0.70f;
    static readonly Quaternion ModelRotation = Quaternion.Euler(0f, 90f, 0f);
    static readonly Vector3 Grip = new(0.320f, 0.112f, 0f);
    static readonly Vector3 GripInModel = new(-0.005f, -0.053f, -0.225f);
    static readonly Vector3 Pump = new(-0.170f, 0.202f, 0f);
    static readonly Vector3 Muzzle = new(-0.612f, 0.274f, 0f);

    public static string Main()
    {
        if (EditorApplication.isPlaying)
            throw new InvalidOperationException("Останови Play Mode перед сборкой дробовика");

        var importer = (ModelImporter)AssetImporter.GetAtPath(ModelPath)
            ?? throw new FileNotFoundException(ModelPath);
        if (!File.Exists(TextureBase + ".jpeg"))
        {
            Directory.CreateDirectory(Textures);
            AssetDatabase.Refresh();
            if (!importer.ExtractTextures(Textures))
                throw new InvalidOperationException($"Не удалось извлечь текстуры {ModelPath}");
            AssetDatabase.Refresh();
        }
        if (!File.Exists(MaskPath))
            throw new FileNotFoundException("Построй маску через Tools/Blender/quality_mask.py --part PirateShotgun", MaskPath);

        var material = BuildMaterial();
        importer = (ModelImporter)AssetImporter.GetAtPath(ModelPath);
        importer.importAnimation = false;
        importer.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), "Material"), material);
        importer.SaveAndReimport();

        BuildPrefab();
        UpdateArsenal();
        AssetDatabase.SaveAssets();
        return $"{Name}: префаб, материал и арсенал обновлены";
    }

    public static string UpdateEffects() => UpdatePrefabEffects(visualsOnly: false);

    public static string UpdateMuzzleVisuals() => UpdatePrefabEffects(visualsOnly: true);

    static string UpdatePrefabEffects(bool visualsOnly)
    {
        if (EditorApplication.isPlaying)
            throw new InvalidOperationException("Для сохранения префаба выключи Play Mode");
        var root = PrefabUtility.LoadPrefabContents(PrefabPath);
        try
        {
            var model = root.transform.Find("Model");
            var weapon = root.GetComponent<ShooterWeapon>();
            if (visualsOnly)
            {
                var settings = new SerializedObject(weapon);
                ConfigureShotFeedback(settings);
                settings.ApplyModifiedPropertiesWithoutUndo();
                ConfigureMuzzleParticles(model, weapon.Muzzle);
            }
            else
                ConfigureEffects(weapon, model);
            if (PrefabUtility.SaveAsPrefabAsset(root, PrefabPath) == null)
                throw new InvalidOperationException($"Префаб не сохранён: {PrefabPath}");
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
        AssetDatabase.SaveAssets();
        return visualsOnly ? $"{Name}: вспышка, дым и свет сохранены в префабе"
            : $"{Name}: звук, вспышка, трассы дроби и спуск подключены к префабу";
    }

    static T Load<T>(string path) where T : Object =>
        AssetDatabase.LoadAssetAtPath<T>(path) ?? throw new FileNotFoundException(path);

    static Material BuildMaterial()
    {
        var packedPath = TextureBase + "_metallic_smoothness.png";
        var color = ReadTexture(TextureBase + ".jpeg", false);
        var mask = ReadTexture(MaskPath);
        var metallic = ReadTexture(TextureBase + "_metallic.jpeg");
        var roughness = ReadTexture(TextureBase + "_roughness.jpeg");
        var packed = new Texture2D(TextureSize, TextureSize, TextureFormat.RGBA32, false, true);
        float luma;
        try
        {
            if (color.width != mask.width || color.height != mask.height)
                throw new InvalidOperationException("Размеры маски качества и базовой текстуры различаются");
            var pixels = new Color32[TextureSize * TextureSize];
            float sum = 0f;
            float weight = 0f;
            for (int y = 0; y < TextureSize; y++)
                for (int x = 0; x < TextureSize; x++)
                {
                    float u = (x + 0.5f) / TextureSize;
                    float v = (y + 0.5f) / TextureSize;
                    var metal = (byte)Mathf.RoundToInt(255f * metallic.GetPixelBilinear(u, v).r);
                    var smooth = (byte)Mathf.RoundToInt(255f * (1f - roughness.GetPixelBilinear(u, v).r));
                    pixels[y * TextureSize + x] = new Color32(metal, metal, metal, smooth);
                    float tint = mask.GetPixelBilinear(u, v).r;
                    if (tint < 0.5f)
                        continue;
                    var c = color.GetPixelBilinear(u, v).linear;
                    sum += tint * (c.r * 0.2126f + c.g * 0.7152f + c.b * 0.0722f);
                    weight += tint;
                }
            if (weight == 0f)
                throw new InvalidOperationException($"Маска качества пуста: {MaskPath}");
            luma = sum / weight;
            packed.SetPixels32(pixels);
            File.WriteAllBytes(packedPath, packed.EncodeToPNG());
        }
        finally
        {
            foreach (var texture in new[] { color, mask, metallic, roughness, packed })
                Object.DestroyImmediate(texture);
        }

        var materialPath = Folder + Name + ".mat";
        var material = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
        if (material == null)
        {
            material = new Material(Load<Material>(Folder + "NomadCarbine.mat"));
            AssetDatabase.CreateAsset(material, materialPath);
        }
        material.SetTexture("_BaseMap", ImportTexture(TextureBase + ".jpeg", true));
        material.SetTexture("_BumpMap", ImportTexture(TextureBase + "_normal.jpeg", false, TextureImporterType.NormalMap));
        material.SetTexture("_MetallicGlossMap", ImportTexture(packedPath, false));
        material.SetTexture("_QualityMask", ImportTexture(MaskPath, false));
        material.SetFloat("_QualityLuma", luma);
        EditorUtility.SetDirty(material);
        return material;
    }

    static Texture2D ReadTexture(string path, bool linear = true)
    {
        var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false, linear);
        if (texture.LoadImage(File.ReadAllBytes(path)))
            return texture;
        Object.DestroyImmediate(texture);
        throw new InvalidOperationException($"Неверный формат текстуры: {path}");
    }

    static Texture2D ImportTexture(string path, bool srgb, TextureImporterType type = TextureImporterType.Default)
    {
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
        var texture = (TextureImporter)AssetImporter.GetAtPath(path);
        texture.textureType = type;
        texture.sRGBTexture = srgb;
        texture.maxTextureSize = TextureSize;
        texture.SaveAndReimport();
        return Load<Texture2D>(path);
    }

    static Vector3 Place(Vector3 point) => GripInModel + ModelRotation * ((point - Grip) * ModelScale);

    static void BuildPrefab()
    {
        var reference = Load<GameObject>(ReferencePath).GetComponent<ShooterWeapon>();
        if (!File.Exists(PrefabPath) && !AssetDatabase.CopyAsset(ReferencePath, PrefabPath))
            throw new InvalidOperationException($"Копия префаба не создана: {PrefabPath}");
        var root = PrefabUtility.LoadPrefabContents(PrefabPath);
        try
        {
            root.name = Name;
            var model = root.transform.Find("Model");
            var oldMesh = model.Find(Name) ?? model.Find("NomadCarbine");
            Object.DestroyImmediate(oldMesh.gameObject);
            var imported = (GameObject)PrefabUtility.InstantiatePrefab(Load<GameObject>(ModelPath), model);
            imported.name = Name;
            imported.transform.SetLocalPositionAndRotation(Place(Vector3.zero), ModelRotation);
            imported.transform.localScale *= ModelScale;

            var weapon = root.GetComponent<ShooterWeapon>();
            // У пистолетных рукоятей один наклон. Опорная кисть переносится с цевья NomadCarbine на помпу.
            var leftContact = new Vector3(-0.005f, 0.0236f, 0.0746f);
            var rightContact = new Vector3(-0.005f, -0.055f, -0.205f);
            weapon.LeftHandGrip.localPosition = reference.LeftHandGrip.localPosition - leftContact + Place(Pump);
            weapon.RightHandGrip.localPosition = reference.RightHandGrip.localPosition - rightContact + GripInModel;

            var shift = Place(Muzzle) - weapon.Muzzle.localPosition;
            var particles = model.Find("Particles");
            var shell = particles.Find("Capsule_rif");
            foreach (var part in new[] { weapon.Muzzle, model.Find("Point light"), model.Find("AudioSource") }
                         .Concat(particles.Cast<Transform>().Where(p => p != shell)))
                part.position += model.TransformVector(shift);
            var aim = model.Find("AimReference");
            aim.localPosition = new Vector3(weapon.Muzzle.localPosition.x, weapon.Muzzle.localPosition.y, aim.localPosition.z);

            ConfigureEffects(weapon, model);
            if (shell != null)
                Object.DestroyImmediate(shell.gameObject);
            var settings = new SerializedObject(weapon);
            settings.FindProperty("magazineSize").intValue = 8;
            settings.FindProperty("pelletsPerShot").intValue = 6;
            foreach (var (field, value) in new (string, float)[]
            {
                ("fireInterval", 0.30f), ("reloadTime", 2.8f), ("range", 40f),
                ("damage", 16.666668f), // Шесть попаданий снимают 100 HP с учётом округления float.
                ("falloffStart", 7f), ("falloffEnd", 26f), ("farDamageShare", 0.25f),
                ("hitImpulse", 1.1f), ("pelletKnockbackRange", 11f), ("pelletKnockbackSpeed", 13.5f),
                ("jumpKnockdownChance", 1f), ("jumpKnockbackSpeed", 9f), ("jumpHitPointImpulse", 30f),
                ("farKnockbackShare", 0.35f),
                ("pelletFragmentImpulse", 14f), ("craterRadiusInVoxels", 0.85f),
                ("pelletCraterRadiusBonus", 1.5f), ("pelletCraterBoostRange", 7f),
                ("spreadAngle", 3.6f), ("spreadBloomPerShot", 0f), ("maxSpreadAngle", 3.6f),
                ("recoilPitch", 1.35f), ("recoilYaw", 0.32f), ("kickAngle", 4.6f),
                ("aimMoveSpeed", 2.0f), ("moveSpeedScale", 0.97f),
                ("botFireDistance", 18f), ("botKeepDistance", 6f), ("maxSupportShoulderAngle", 16f),
            })
                settings.FindProperty(field).floatValue = value;

            settings.ApplyModifiedPropertiesWithoutUndo();
            if (PrefabUtility.SaveAsPrefabAsset(root, PrefabPath) == null)
                throw new InvalidOperationException($"Префаб не сохранён: {PrefabPath}");
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    static void ConfigureEffects(ShooterWeapon weapon, Transform model)
    {
        var settings = new SerializedObject(weapon);
        settings.FindProperty("fireClip").objectReferenceValue = Load<AudioClip>(Sound + "Fire_1.wav");
        var variants = settings.FindProperty("fireVariants");
        variants.arraySize = 2;
        for (int i = 0; i < variants.arraySize; i++)
            variants.GetArrayElementAtIndex(i).objectReferenceValue = Load<AudioClip>($"{Sound}Fire_{i + 2}.wav");
        settings.FindProperty("reloadClip").objectReferenceValue = Load<AudioClip>(Sound + "Reload.wav");
        settings.FindProperty("avoidRepeatFireClip").boolValue = true;
        settings.FindProperty("firePitchJitter").floatValue = 0.025f;
        settings.FindProperty("fireTailClip").objectReferenceValue = null;
        settings.FindProperty("shellParticles").objectReferenceValue = null;
        settings.FindProperty("semiAutomatic").boolValue = false;
        settings.FindProperty("muzzleStyle").enumValueIndex = (int)ShooterWeapon.MuzzleStyle.Shotgun;
        settings.FindProperty("muzzleFlashSet").objectReferenceValue = Load<MuzzleFlashSet>(Folder + "MuzzleFlashes/" + Name + ".asset");
        settings.FindProperty("tracerMaterial").objectReferenceValue = Load<Material>(Folder + "BulletTracer.mat");
        ConfigureShotFeedback(settings);
        settings.ApplyModifiedPropertiesWithoutUndo();

        ConfigureMuzzleParticles(model, weapon.Muzzle);
        model.Find("AudioSource").position = weapon.Muzzle.position;
    }

    static void ConfigureShotFeedback(SerializedObject settings)
    {
        settings.FindProperty("barrelKickPitch").floatValue = 2.32f;
        settings.FindProperty("barrelKickTravel").floatValue = 0.064f;
        settings.FindProperty("flashTime").floatValue = 0.057f;
    }

    static void ConfigureMuzzleParticles(Transform model, Transform muzzle)
    {
        var particles = model.Find("Particles");
        var contour = FlashMaterial("PirateShotgunFlash", "smoke_fire", Color.white);
        var core = FlashMaterial("PirateShotgunCore", "fire", new Color(3.4f, 2.12f, 1.02f, 1f));
        // Светлое ядро остаётся аддитивным, дымчатый контур читается и на светлом песке.
        // Два слоя вспышки у самого дула и три боковых выброса по направлениям из атласа.
        foreach (var (name, offset, size, speed, lifetime) in new (string, float, float, float, float)[]
        {
            ("Fire_1", 0.035f, 0.92f, 2.9f, 0.108f),
            ("Fire_2", 0.075f, 0.67f, 3.1f, 0.098f),
            ("Fire_3", 0.025f, 0.61f, 5.9f, 0.100f),
            ("Fire_4", 0.025f, 0.54f, 6.6f, 0.093f),
            ("Fire_5", 0.025f, 0.49f, 6.9f, 0.085f),
        })
        {
            var emitter = particles.Find(name).GetComponent<ParticleSystem>();
            emitter.transform.SetPositionAndRotation(muzzle.position + muzzle.forward * offset, muzzle.rotation);
            bool isCore = name == "Fire_2";
            ConfigureBurst(emitter, Vector2.one * lifetime, Vector2.one * size, Vector2.one * speed,
                new Color(1f, 0.94f, 0.79f, isCore ? 1f : 0.87f), 1);
            var renderer = emitter.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = isCore ? core : contour;
            renderer.sortingFudge = isCore ? -0.35f : 0f;
            var shape = emitter.shape;
            shape.enabled = false;
            var main = emitter.main;
            main.startRotation3D = false;
            main.startRotation = new ParticleSystem.MinMaxCurve(-0.32f, 0.32f);
            var sizeOverLife = emitter.sizeOverLifetime;
            sizeOverLife.enabled = false;
            var tintOverLife = emitter.colorOverLifetime;
            tintOverLife.enabled = false;
        }

        var smoke = particles.Find("Smoke_1").GetComponent<ParticleSystem>();
        smoke.transform.SetPositionAndRotation(muzzle.position + muzzle.forward * 0.052f, muzzle.rotation);
        ConfigureBurst(smoke, new Vector2(0.36f, 0.56f), new Vector2(0.24f, 0.38f), new Vector2(2.1f, 3.6f),
            new Color(0.55f, 0.51f, 0.46f, 0.7f), 9);
        var smokeShape = smoke.shape;
        smokeShape.enabled = true;
        smokeShape.shapeType = ParticleSystemShapeType.Cone;
        smokeShape.angle = 31f;
        smokeShape.radius = 0.034f;
        var smokeMain = smoke.main;
        smokeMain.startRotation3D = false;
        smokeMain.startRotation = new ParticleSystem.MinMaxCurve(-Mathf.PI, Mathf.PI);
        smokeMain.gravityModifier = -0.13f;
        var expand = smoke.sizeOverLifetime;
        expand.enabled = true;
        expand.separateAxes = false;
        expand.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 0.65f, 1f, 1.96f));
        var fade = smoke.colorOverLifetime;
        fade.enabled = true;
        fade.color = new Gradient
        {
            colorKeys = new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            alphaKeys = new[] { new GradientAlphaKey(0.08f, 0f), new GradientAlphaKey(0.88f, 0.15f),
                new GradientAlphaKey(0.34f, 0.62f), new GradientAlphaKey(0f, 1f) },
        };

        var light = model.Find("Point light").GetComponent<Light>();
        light.transform.position = muzzle.position + muzzle.forward * 0.055f;
        light.color = new Color(1f, 0.73f, 0.45f);
        light.intensity = 5.1f;
        light.range = 4.9f;
    }

    static Material FlashMaterial(string name, string template, Color color)
    {
        var path = Folder + "MuzzleFlashes/" + name + ".mat";
        var material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            var templatePath = "Assets/ThirdParty/Invector/Shooter/3DModels/Particles/Materials/" + template + ".mat";
            material = new Material(Load<Material>(templatePath)) { name = name };
            AssetDatabase.CreateAsset(material, path);
        }
        material.SetTexture("_BaseMap", Load<Texture2D>(Folder + "MuzzleFlashes/PirateShotgunFan.png"));
        material.SetColor("_BaseColor", color);
        EditorUtility.SetDirty(material);
        return material;
    }

    static void ConfigureBurst(ParticleSystem emitter, Vector2 lifetime, Vector2 size, Vector2 speed, Color tint, short count)
    {
        var main = emitter.main;
        main.loop = false;
        main.playOnAwake = false;
        main.duration = 0.07f;
        main.startDelay = 0f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(lifetime.x, lifetime.y);
        main.startSize3D = false;
        main.startSize = new ParticleSystem.MinMaxCurve(size.x, size.y);
        main.startSpeed = new ParticleSystem.MinMaxCurve(speed.x, speed.y);
        main.startColor = tint;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = count;

        var emission = emitter.emission;
        emission.enabled = false;
        emission.rateOverTime = 0f;
        emission.rateOverDistance = 0f;
        emission.SetBursts(Array.Empty<ParticleSystem.Burst>());
        var inherit = emitter.inheritVelocity;
        inherit.enabled = false;
        var velocity = emitter.velocityOverLifetime;
        velocity.enabled = false;
        var renderer = emitter.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.Billboard;
        renderer.alignment = ParticleSystemRenderSpace.View;
    }

    static void UpdateArsenal()
    {
        var root = PrefabUtility.LoadPrefabContents(PlayerPath);
        try
        {
            var settings = new SerializedObject(root.GetComponent<SurvivorShooter>());
            var arsenal = settings.FindProperty("arsenal");
            var weapon = Load<GameObject>(PrefabPath).GetComponent<ShooterWeapon>();
            for (int i = 0; i < arsenal.arraySize; i++)
                if (arsenal.GetArrayElementAtIndex(i).objectReferenceValue == weapon)
                    return;
            int next = arsenal.arraySize;
            arsenal.arraySize++;
            arsenal.GetArrayElementAtIndex(next).objectReferenceValue = weapon;
            settings.ApplyModifiedPropertiesWithoutUndo();
            if (PrefabUtility.SaveAsPrefabAsset(root, PlayerPath) == null)
                throw new InvalidOperationException($"Префаб не сохранён: {PlayerPath}");
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }
}
