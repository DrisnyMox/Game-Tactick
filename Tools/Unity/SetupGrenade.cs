using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

// Полная настройка гранаты, её VFX, анимаций броска, реквизита и звуков:
//  1. генерирует mono WAV-звуки в Assets/Audio/Generated/:
//     GrenadePin_1..2 (выдёргивание чеки), GrenadeThrow_1..2 (взмах броска),
//     GrenadeExplosion_1..3 (+ GrenadeExplosion для совместимости: многослойный взрыв с ударной волной и осколками);
//  2. создаёт 8 процедурных материалов (Game Tactick/Grenade VFX) в Assets/Weapons/Materials/;
//  3. собирает префаб ручного реквизита Assets/Weapons/GrenadeProp.prefab (GrenadeBody + отделяемая GrenadePinRing);
//  4. собирает префаб гранаты Assets/Weapons/Grenade.prefab: модель, физика на слое Ignore Raycast,
//     полётный шлейф, искры и мигающий маячок запала, пыль отскока и 8-слойный взрыв;
//  5. импортирует Humanoid-клипы GrenadePrepare, GrenadeHold, GrenadeThrowOverhand, GrenadeThrowLob
//     и добавляет состояния на слои Rifle и Rifle Torso контроллера SurvivorShooter.controller;
//  6. настраивает GrenadeThrower на PlayerSurvivor.prefab и проверяет наследование у PlayerSurvivor8b8745d5.prefab.
// Запуск: unity command run_script --file Tools/Unity/SetupGrenade.cs --project-path "E:\LAB\W10\Game Tactick"
public static class SetupGrenade
{
    const string BodyModelPath = "Assets/Models/20261121003938_8b8745d5.fbx";
    const string AnimFolder = "Assets/Characters/Survivor/Animations/";
    const string ControllerPath = AnimFolder + "SurvivorShooter.controller";
    const string SoundFolder = "Assets/Audio/Generated";
    const string Folder = "Assets/Weapons/";
    const string MaterialsFolder = Folder + "Materials/";
    const string PrefabPath = Folder + "Grenade.prefab";
    const string PropFbxPath = Folder + "GrenadeProp.fbx";
    const string PropPrefabPath = Folder + "GrenadeProp.prefab";
    const string MaterialPath = Folder + "Grenade.mat";
    const string PhysicsPath = Folder + "GrenadePhysics.asset";
    const string PlayerPath = "Assets/Characters/Survivor/PlayerSurvivor.prefab";
    const string VariantPath = "Assets/Characters/Survivor/PlayerSurvivor8b8745d5.prefab";
    const string AudioSettingsPath = "Assets/Settings/GameAudioSettings.asset";
    const string VfxShaderName = "Game Tactick/Grenade VFX";
    const int Rate = 44100;
    const int IgnoreRaycastLayer = 2;

    static readonly (string name, bool loop, Vector3 offset)[] AnimSpecs =
    {
        ("GrenadePrepare", false, new Vector3(260f, -220f)),
        ("GrenadeHold", true, new Vector3(520f, -220f)),
        ("GrenadeThrowOverhand", false, new Vector3(520f, -310f)),
        ("GrenadeThrowLob", false, new Vector3(260f, -310f)),
    };

    static readonly StringBuilder log = new();

    public static string Main()
    {
        log.Clear();
        AssetDatabase.Refresh();

        // 1. Звуки
        Directory.CreateDirectory(SoundFolder);
        var pinClips = new[]
        {
            WriteAndImportClip(SoundFolder + "/GrenadePin_1.wav", SynthesizePinPull(8101, 0), 0.80f),
            WriteAndImportClip(SoundFolder + "/GrenadePin_2.wav", SynthesizePinPull(8102, 1), 0.80f),
        };
        var throwClips = new[]
        {
            WriteAndImportClip(SoundFolder + "/GrenadeThrow_1.wav", SynthesizeThrowWhoosh(8201, 0), 0.78f),
            WriteAndImportClip(SoundFolder + "/GrenadeThrow_2.wav", SynthesizeThrowWhoosh(8202, 1), 0.78f),
        };
        var blastClips = new[]
        {
            WriteAndImportClip(SoundFolder + "/GrenadeExplosion.wav", SynthesizeExplosion(8301, 0), 0.96f),
            WriteAndImportClip(SoundFolder + "/GrenadeExplosion_2.wav", SynthesizeExplosion(8302, 1), 0.96f),
            WriteAndImportClip(SoundFolder + "/GrenadeExplosion_3.wav", SynthesizeExplosion(8303, 2), 0.96f),
        };

        // 2. VFX материалы
        var vfx = BuildVfxMaterials();

        // 3. Реквизит гранаты в руке
        var bodyMat = BodyMaterial();
        var propPrefab = BuildPropPrefab(bodyMat);

        // 4. Префаб бросаемой гранаты
        bool exists = File.Exists(PrefabPath);
        var root = exists ? PrefabUtility.LoadPrefabContents(PrefabPath) : new GameObject("Grenade");
        BuildGrenade(root, bodyMat, vfx, blastClips);
        PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
        if (exists)
            PrefabUtility.UnloadPrefabContents(root);
        else
            Object.DestroyImmediate(root);
        log.AppendLine($"prefab {PrefabPath} ({(exists ? "updated" : "created")})");

        // 5. Анимации и контроллер
        var clips = ImportThrowClips();
        var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath)
            ?? throw new InvalidOperationException($"Не найден контроллер {ControllerPath}");
        UpdateController(controller, clips);

        // 6. GrenadeThrower на префабе игрока
        SetupPlayerThrower(propPrefab, vfx, pinClips, throwClips);

        AssetDatabase.SaveAssets();
        return log.ToString();
    }

    // ---------- Материалы VFX ----------

    struct VfxSet
    {
        public Material CoreFlash, Fireball, Wave, Spark, Trail, Smoke, AimArc, AimRing, Beacon;
    }

    static VfxSet BuildVfxMaterials()
    {
        Directory.CreateDirectory(MaterialsFolder);
        var shader = Shader.Find(VfxShaderName)
            ?? throw new InvalidOperationException($"Не найден шейдер {VfxShaderName}");

        return new VfxSet
        {
            CoreFlash = EnsureVfxMat(MaterialsFolder + "GrenadeVfxCoreFlash.mat", shader, 0f,
                new Color(5.4f, 3.6f, 1.5f, 1f), new Color(2.8f, 0.78f, 0.14f, 1f), 0.50f, 3.0f, 2.0f),
            Fireball = EnsureVfxMat(MaterialsFolder + "GrenadeVfxFireball.mat", shader, 1f,
                new Color(4.8f, 2.8f, 0.90f, 1f), new Color(0.14f, 0.12f, 0.11f, 1f), 0.30f, 3.8f, 1.9f),
            Wave = EnsureVfxMat(MaterialsFolder + "GrenadeVfxWave.mat", shader, 2f,
                new Color(1.25f, 1.15f, 1.02f, 1f), new Color(0.72f, 0.68f, 0.64f, 1f), 0.45f, 4.5f, 2.5f),
            Spark = EnsureVfxMat(MaterialsFolder + "GrenadeVfxSpark.mat", shader, 3f,
                new Color(5.2f, 2.9f, 0.90f, 1f), new Color(2.1f, 0.55f, 0.08f, 1f), 0.35f, 2.0f, 1.4f),
            Trail = EnsureVfxMat(MaterialsFolder + "GrenadeVfxTrail.mat", shader, 4f,
                new Color(1.4f, 1.0f, 0.65f, 1f), new Color(0.58f, 0.55f, 0.52f, 1f), 0.55f, 3.0f, 2.0f),
            Smoke = EnsureVfxMat(MaterialsFolder + "GrenadeVfxSmoke.mat", shader, 5f,
                new Color(0.52f, 0.48f, 0.43f, 1f), new Color(0.15f, 0.14f, 0.13f, 1f), 0.34f, 3.4f, 1.1f),
            AimArc = EnsureVfxMat(MaterialsFolder + "GrenadeVfxAimArc.mat", shader, 6f,
                new Color(2.2f, 1.25f, 0.36f, 1f), new Color(1.25f, 0.50f, 0.12f, 1f), 0.50f, 14.0f, 3.2f),
            AimRing = EnsureVfxMat(MaterialsFolder + "GrenadeVfxAimRing.mat", shader, 7f,
                new Color(1.25f, 0.48f, 0.15f, 1f), new Color(0.95f, 0.25f, 0.08f, 1f), 0.45f, 3.0f, 1.6f),
            Beacon = EnsureVfxMat(MaterialsFolder + "GrenadeVfxBeacon.mat", shader, 8f,
                new Color(4.0f, 2.2f, 0.65f, 1f), new Color(2.2f, 0.55f, 0.12f, 1f), 0.50f, 2.0f, 1.0f),
        };
    }

    static Material EnsureVfxMat(string path, Shader shader, float mode, Color core, Color outer, float softness, float noiseScale, float scrollSpeed)
    {
        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat == null)
        {
            mat = new Material(shader);
            AssetDatabase.CreateAsset(mat, path);
        }
        else
            mat.shader = shader;

        mat.SetFloat("_Mode", mode);
        mat.SetColor("_BaseColor", core);
        mat.SetColor("_OuterColor", outer);
        mat.SetFloat("_Softness", softness);
        mat.SetFloat("_NoiseScale", noiseScale);
        mat.SetFloat("_ScrollSpeed", scrollSpeed);
        mat.enableInstancing = true;
        EditorUtility.SetDirty(mat);
        return mat;
    }

    // ---------- Реквизит в руке ----------

    static GameObject BuildPropPrefab(Material bodyMat)
    {
        if (!File.Exists(PropFbxPath))
            throw new FileNotFoundException($"Не найден {PropFbxPath}. Запусти Tools/Blender/build_grenade_prop.py");

        var imp = (ModelImporter)AssetImporter.GetAtPath(PropFbxPath)
            ?? throw new InvalidOperationException($"Нет ModelImporter для {PropFbxPath}");
        bool dirty = false;
        if (!imp.useFileScale) { imp.useFileScale = true; dirty = true; }
        if (!Mathf.Approximately(imp.globalScale, 1f)) { imp.globalScale = 1f; dirty = true; }
        if (imp.importAnimation) { imp.importAnimation = false; dirty = true; }
        if (imp.animationType != ModelImporterAnimationType.None) { imp.animationType = ModelImporterAnimationType.None; dirty = true; }
        if (imp.materialImportMode != ModelImporterMaterialImportMode.None) { imp.materialImportMode = ModelImporterMaterialImportMode.None; dirty = true; }
        if (dirty)
            imp.SaveAndReimport();

        var fbxModel = AssetDatabase.LoadAssetAtPath<GameObject>(PropFbxPath)
            ?? throw new InvalidOperationException($"Не удалось загрузить {PropFbxPath}");

        var root = new GameObject("GrenadeProp");
        var visual = (GameObject)PrefabUtility.InstantiatePrefab(fbxModel);
        visual.transform.SetParent(root.transform, true);
        foreach (var renderer in root.GetComponentsInChildren<MeshRenderer>(true))
        {
            renderer.sharedMaterial = bodyMat;
            renderer.shadowCastingMode = ShadowCastingMode.On;
            renderer.receiveShadows = true;
        }
        foreach (var col in root.GetComponentsInChildren<Collider>(true))
            Object.DestroyImmediate(col);

        var prefab = PrefabUtility.SaveAsPrefabAsset(root, PropPrefabPath);
        Object.DestroyImmediate(root);
        log.AppendLine($"prefab {PropPrefabPath} built cleanly");
        return prefab;
    }

    // ---------- Префаб гранаты ----------

    static void BuildGrenade(GameObject root, Material bodyMat, VfxSet vfx, AudioClip[] blastClips)
    {
        var audioSettings = AssetDatabase.LoadAssetAtPath<GameAudioSettings>(AudioSettingsPath)
            ?? throw new FileNotFoundException($"Не найден {AudioSettingsPath}");

        root.layer = IgnoreRaycastLayer;

        var body = GetOrAdd<Rigidbody>(root);
        body.mass = 0.4f;
        body.linearDamping = 0.05f;
        body.angularDamping = 0.8f;
        body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        body.interpolation = RigidbodyInterpolation.Interpolate;

        var sphere = GetOrAdd<SphereCollider>(root);
        sphere.radius = 0.05f;
        sphere.sharedMaterial = PhysicsMaterialAsset();

        var audio = GetOrAdd<AudioSource>(root);
        audio.clip = blastClips[0];
        audio.playOnAwake = false;
        audio.spatialBlend = 1f;
        audio.rolloffMode = AudioRolloffMode.Logarithmic;
        audio.minDistance = 12f;
        audio.maxDistance = 260f;
        audio.volume = 1f;

        var impactNode = Child(root, "ImpactAudio");
        var impactAudio = GetOrAdd<AudioSource>(impactNode);
        impactAudio.playOnAwake = false;
        impactAudio.spatialBlend = 1f;
        impactAudio.rolloffMode = AudioRolloffMode.Logarithmic;
        impactAudio.minDistance = 3f;
        impactAudio.maxDistance = 45f;
        impactAudio.volume = 1f;

        var renderer = SetupModel(root, bodyMat);

        // Удаляем старые примитивные частицы Fire от предыдущей сборки, чтобы не было лишних узлов
        DestroyChildIfExists(root, "Fire");

        // Полётные эффекты ручной гранаты
        var fuseHead = Child(root, "FuseHead");
        fuseHead.transform.localPosition = new Vector3(0f, 0.054f, 0f);

        var fuseSparks = Particles(fuseHead, "FuseSparks");
        SetupFuseSparks(fuseSparks, vfx.Spark);

        DestroyChildIfExists(fuseHead, "FuseBeacon");
        var fuseBeaconObj = EnsureSphereChild(fuseHead, "FuseBeacon", vfx.Beacon);
        fuseBeaconObj.transform.localScale = Vector3.one * 0.07f;
        var fuseBeacon = fuseBeaconObj.GetComponent<MeshRenderer>();

        var fuseLightObj = Child(fuseHead, "FuseLight");
        var fuseLight = GetOrAdd<Light>(fuseLightObj);
        fuseLight.type = LightType.Point;
        fuseLight.range = 1.6f;
        fuseLight.intensity = 1.2f;
        fuseLight.color = new Color(1f, 0.62f, 0.18f);
        fuseLight.shadows = LightShadows.None;
        fuseLight.enabled = false;

        var throwTrailObj = Child(root, "ThrowTrail");
        var throwTrail = SetupThrowTrail(throwTrailObj, vfx.Trail);

        var bounceDust = Particles(root, "BounceDust");
        SetupBounceDust(bounceDust, vfx.Smoke);

        // 8-слойный взрыв
        var coreFlash = Particles(root, "CoreFlash");
        SetupCoreFlash(coreFlash, vfx.CoreFlash);

        var shockwave = Particles(root, "Shockwave");
        SetupShockwave(shockwave, vfx.Wave, horizontal: true);

        var shockwaveOrb = Particles(root, "ShockwaveOrb");
        SetupShockwave(shockwaveOrb, vfx.Wave, horizontal: false);

        var fireball = Particles(root, "Fireball");
        SetupFireball(fireball, vfx.Fireball);

        var dust = Particles(root, "Dust");
        SetupDustSkirt(dust, vfx.Smoke);

        var smokePlume = Particles(root, "SmokePlume");
        SetupSmokePlume(smokePlume, vfx.Smoke);

        var sparks = Particles(root, "Sparks");
        SetupBlastSparks(sparks, vfx.Spark);

        var embers = Particles(root, "Embers");
        SetupEmbers(embers, vfx.Spark);

        var flashObject = Child(root, "Flash");
        var flash = GetOrAdd<Light>(flashObject);
        flash.type = LightType.Point;
        flash.range = 18f;
        flash.intensity = 18f;
        flash.color = new Color(1f, 0.74f, 0.42f);
        flash.shadows = LightShadows.None;
        flash.enabled = false;

        var grenade = GetOrAdd<Grenade>(root);
        var so = new SerializedObject(grenade);
        so.FindProperty("body").objectReferenceValue = renderer;
        so.FindProperty("fuseSparks").objectReferenceValue = fuseSparks;
        so.FindProperty("fuseBeacon").objectReferenceValue = fuseBeacon;
        so.FindProperty("fuseLight").objectReferenceValue = fuseLight;
        so.FindProperty("throwTrail").objectReferenceValue = throwTrail;
        so.FindProperty("bounceDust").objectReferenceValue = bounceDust;
        so.FindProperty("flash").objectReferenceValue = flash;
        so.FindProperty("flashTime").floatValue = 0.38f;
        so.FindProperty("blastShakeScale").floatValue = 1f;
        so.FindProperty("afterlife").floatValue = 3.5f;
        so.FindProperty("audioSettings").objectReferenceValue = audioSettings;
        so.FindProperty("explosionAudio").objectReferenceValue = audio;
        so.FindProperty("impactAudio").objectReferenceValue = impactAudio;
        SetClipArray(so.FindProperty("explosionClips"), blastClips);

        var particles = so.FindProperty("explosionParticles");
        var list = new[] { coreFlash, shockwave, shockwaveOrb, fireball, dust, smokePlume, sparks, embers };
        particles.arraySize = list.Length;
        for (int i = 0; i < list.Length; i++)
            particles.GetArrayElementAtIndex(i).objectReferenceValue = list[i];

        SetClips(so.FindProperty("softImpactClips"), "ImpactSoft_1", "ImpactSoft_2", "ImpactSoft_3");
        SetClips(so.FindProperty("woodImpactClips"), "ImpactWood_1", "ImpactWood_2");
        SetClips(so.FindProperty("hardImpactClips"), "ImpactHard");
        so.ApplyModifiedPropertiesWithoutUndo();
    }

    static void ConfigureProceduralStreams(ParticleSystemRenderer r)
    {
        r.SetActiveVertexStreams(new List<ParticleSystemVertexStream>
        {
            ParticleSystemVertexStream.Position,
            ParticleSystemVertexStream.Normal,
            ParticleSystemVertexStream.Color,
            ParticleSystemVertexStream.UV,
            ParticleSystemVertexStream.AgePercent,
            ParticleSystemVertexStream.StableRandomX,
        });
        r.shadowCastingMode = ShadowCastingMode.Off;
        r.receiveShadows = false;
    }

    static void SetupFuseSparks(ParticleSystem ps, Material mat)
    {
        var main = ps.main;
        main.duration = 1f;
        main.loop = true;
        main.playOnAwake = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.14f, 0.28f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.8f, 2.2f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.028f, 0.062f);
        main.gravityModifier = 0.25f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 32;

        var em = ps.emission;
        em.rateOverTime = 28f;
        em.SetBursts(Array.Empty<ParticleSystem.Burst>());

        var shape = ps.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = 0.015f;

        var col = ps.colorOverLifetime;
        col.enabled = true;
        col.color = FadeGradient(new Color(1f, 0.92f, 0.55f, 1f), new Color(1f, 0.35f, 0.05f, 0f));

        var r = ps.GetComponent<ParticleSystemRenderer>();
        r.sharedMaterial = mat;
        r.renderMode = ParticleSystemRenderMode.Stretch;
        r.lengthScale = 1.4f;
        r.velocityScale = 0.07f;
        ConfigureProceduralStreams(r);
    }

    static TrailRenderer SetupThrowTrail(GameObject go, Material mat)
    {
        var trail = GetOrAdd<TrailRenderer>(go);
        trail.time = 0.30f;
        trail.minVertexDistance = 0.08f;
        trail.widthMultiplier = 0.085f;
        trail.widthCurve = new AnimationCurve(
            new Keyframe(0f, 0.35f),
            new Keyframe(0.25f, 1f),
            new Keyframe(1f, 0.1f));
        var g = new Gradient();
        g.SetKeys(
            new[] { new GradientColorKey(new Color(1f, 0.85f, 0.65f), 0f), new GradientColorKey(new Color(0.75f, 0.72f, 0.68f), 1f) },
            new[] { new GradientAlphaKey(0.55f, 0f), new GradientAlphaKey(0f, 1f) });
        trail.colorGradient = g;
        trail.sharedMaterial = mat;
        trail.shadowCastingMode = ShadowCastingMode.Off;
        trail.receiveShadows = false;
        trail.emitting = false;
        return trail;
    }

    static void SetupBounceDust(ParticleSystem ps, Material mat)
    {
        var main = ps.main;
        main.duration = 0.4f;
        main.loop = false;
        main.playOnAwake = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.35f, 0.65f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.7f, 2.1f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.22f, 0.45f);
        main.startColor = new Color(0.76f, 0.70f, 0.58f, 0.65f);
        main.gravityModifier = -0.05f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 16;

        var em = ps.emission;
        em.rateOverTime = 0f;
        em.SetBursts(Array.Empty<ParticleSystem.Burst>());

        var shape = ps.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 65f;
        shape.radius = 0.04f;
        shape.rotation = Vector3.zero;

        var col = ps.colorOverLifetime;
        col.enabled = true;
        col.color = FadeGradient(new Color(1f, 1f, 1f, 0.8f), new Color(1f, 1f, 1f, 0f));

        var sz = ps.sizeOverLifetime;
        sz.enabled = true;
        sz.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 0.45f, 1f, 1.45f));

        var r = ps.GetComponent<ParticleSystemRenderer>();
        r.sharedMaterial = mat;
        r.renderMode = ParticleSystemRenderMode.Billboard;
        ConfigureProceduralStreams(r);
    }

    static void SetupCoreFlash(ParticleSystem ps, Material mat)
    {
        var main = ps.main;
        main.duration = 0.3f;
        main.loop = false;
        main.playOnAwake = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.14f, 0.22f);
        main.startSpeed = 0f;
        main.startSize = new ParticleSystem.MinMaxCurve(3.6f, 4.8f);
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 4;

        var em = ps.emission;
        em.rateOverTime = 0f;
        em.SetBursts(new[] { new ParticleSystem.Burst(0f, 3) });

        var shape = ps.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = 0.15f;

        var sz = ps.sizeOverLifetime;
        sz.enabled = true;
        sz.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
            new Keyframe(0f, 0.25f), new Keyframe(0.16f, 1.0f), new Keyframe(1f, 0.45f)));

        var col = ps.colorOverLifetime;
        col.enabled = true;
        col.color = FadeGradient(Color.white, new Color(1f, 0.5f, 0.15f, 0f), fadeInAt: 0.04f);

        var r = ps.GetComponent<ParticleSystemRenderer>();
        r.sharedMaterial = mat;
        r.renderMode = ParticleSystemRenderMode.Billboard;
        r.sortingFudge = -2.0f;
        ConfigureProceduralStreams(r);
    }

    static void SetupShockwave(ParticleSystem ps, Material mat, bool horizontal)
    {
        ps.transform.localPosition = horizontal ? new Vector3(0f, 0.08f, 0f) : Vector3.zero;
        var main = ps.main;
        main.duration = 0.30f;
        main.loop = false;
        main.playOnAwake = false;
        main.startLifetime = horizontal ? 0.24f : 0.16f;
        main.startSpeed = 0f;
        main.startSize = horizontal ? 11.5f : 6.4f;
        main.startColor = horizontal ? new Color(1f, 0.94f, 0.85f, 0.52f) : new Color(0.95f, 0.94f, 0.92f, 0.28f);
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 2;

        var em = ps.emission;
        em.rateOverTime = 0f;
        em.SetBursts(new[] { new ParticleSystem.Burst(0f, 1) });

        var shape = ps.shape;
        shape.enabled = false;

        var sz = ps.sizeOverLifetime;
        sz.enabled = true;
        sz.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
            new Keyframe(0f, 0.08f), new Keyframe(0.35f, 0.68f), new Keyframe(1f, 1f)));

        var col = ps.colorOverLifetime;
        col.enabled = true;
        col.color = FadeGradient(Color.white, new Color(1f, 0.92f, 0.85f, 0f), fadeInAt: 0.06f);

        var r = ps.GetComponent<ParticleSystemRenderer>();
        r.sharedMaterial = mat;
        r.renderMode = horizontal ? ParticleSystemRenderMode.HorizontalBillboard : ParticleSystemRenderMode.Billboard;
        r.sortingFudge = horizontal ? 0.25f : 0.8f;
        ConfigureProceduralStreams(r);
    }

    static void SetupFireball(ParticleSystem ps, Material mat)
    {
        var main = ps.main;
        main.duration = 1f;
        main.loop = false;
        main.playOnAwake = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.45f, 0.82f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(1.4f, 5.2f);
        main.startSize = new ParticleSystem.MinMaxCurve(2.2f, 3.8f);
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.gravityModifier = -0.26f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 24;

        var em = ps.emission;
        em.rateOverTime = 0f;
        em.SetBursts(new[] { new ParticleSystem.Burst(0f, 20) });

        var shape = ps.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Hemisphere;
        shape.radius = 0.42f;
        shape.rotation = new Vector3(-90f, 0f, 0f);

        var vel = ps.limitVelocityOverLifetime;
        vel.enabled = true;
        vel.limit = 0.8f;
        vel.dampen = 0.22f;

        var sz = ps.sizeOverLifetime;
        sz.enabled = true;
        sz.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
            new Keyframe(0f, 0.42f), new Keyframe(0.28f, 1.0f), new Keyframe(1f, 1.48f)));

        var col = ps.colorOverLifetime;
        col.enabled = true;
        col.color = FadeGradient(Color.white, new Color(0.75f, 0.72f, 0.70f, 0f), fadeInAt: 0.04f);

        var r = ps.GetComponent<ParticleSystemRenderer>();
        r.sharedMaterial = mat;
        r.renderMode = ParticleSystemRenderMode.Billboard;
        r.sortingFudge = -0.8f;
        ConfigureProceduralStreams(r);
    }

    static void SetupDustSkirt(ParticleSystem ps, Material mat)
    {
        ps.transform.localPosition = new Vector3(0f, 0.12f, 0f);
        var main = ps.main;
        main.duration = 1f;
        main.loop = false;
        main.playOnAwake = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(1.1f, 2.0f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(5.2f, 11.0f);
        main.startSize = new ParticleSystem.MinMaxCurve(1.5f, 2.8f);
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.startColor = new Color(0.76f, 0.70f, 0.58f, 0.52f);
        main.gravityModifier = -0.04f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 24;

        var em = ps.emission;
        em.rateOverTime = 0f;
        em.SetBursts(new[] { new ParticleSystem.Burst(0.05f, 16) });

        var shape = ps.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 85f;
        shape.radius = 0.65f;
        shape.rotation = new Vector3(-90f, 0f, 0f);

        var vel = ps.limitVelocityOverLifetime;
        vel.enabled = true;
        vel.limit = 0.8f;
        vel.dampen = 0.25f;

        var sz = ps.sizeOverLifetime;
        sz.enabled = true;
        sz.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 0.55f, 1f, 1.85f));

        var col = ps.colorOverLifetime;
        col.enabled = true;
        col.color = FadeGradient(Color.white, new Color(0.85f, 0.82f, 0.78f, 0f), fadeInAt: 0.10f);

        var r = ps.GetComponent<ParticleSystemRenderer>();
        r.sharedMaterial = mat;
        r.renderMode = ParticleSystemRenderMode.Billboard;
        r.sortingFudge = 1.4f;
        ConfigureProceduralStreams(r);
    }

    static void SetupSmokePlume(ParticleSystem ps, Material mat)
    {
        var main = ps.main;
        main.duration = 1f;
        main.loop = false;
        main.playOnAwake = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(2.0f, 3.2f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(1.6f, 4.2f);
        main.startSize = new ParticleSystem.MinMaxCurve(2.6f, 4.5f);
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.startColor = new Color(0.55f, 0.52f, 0.49f, 0.88f);
        main.gravityModifier = -0.32f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 20;

        var em = ps.emission;
        em.rateOverTime = 0f;
        em.SetBursts(new[] { new ParticleSystem.Burst(0.16f, 15) });

        var shape = ps.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Hemisphere;
        shape.radius = 0.65f;
        shape.rotation = new Vector3(-90f, 0f, 0f);

        var vel = ps.limitVelocityOverLifetime;
        vel.enabled = true;
        vel.limit = 0.9f;
        vel.dampen = 0.14f;

        var sz = ps.sizeOverLifetime;
        sz.enabled = true;
        sz.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 0.55f, 1f, 1.90f));

        var col = ps.colorOverLifetime;
        col.enabled = true;
        col.color = FadeGradient(Color.white, new Color(0.45f, 0.45f, 0.45f, 0f), fadeInAt: 0.16f);

        var r = ps.GetComponent<ParticleSystemRenderer>();
        r.sharedMaterial = mat;
        r.renderMode = ParticleSystemRenderMode.Billboard;
        r.sortingFudge = 0.9f;
        ConfigureProceduralStreams(r);
    }

    static void SetupBlastSparks(ParticleSystem ps, Material mat)
    {
        var main = ps.main;
        main.duration = 0.5f;
        main.loop = false;
        main.playOnAwake = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.45f, 1.05f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(10f, 22f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.042f, 0.095f);
        main.gravityModifier = 1.25f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 40;

        var em = ps.emission;
        em.rateOverTime = 0f;
        em.SetBursts(new[] { new ParticleSystem.Burst(0f, 32) });

        var shape = ps.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Hemisphere;
        shape.radius = 0.25f;
        shape.rotation = new Vector3(-90f, 0f, 0f);

        var coll = ps.collision;
        coll.enabled = true;
        coll.type = ParticleSystemCollisionType.World;
        coll.mode = ParticleSystemCollisionMode.Collision3D;
        coll.bounce = 0.45f;
        coll.dampen = 0.28f;
        coll.lifetimeLoss = 0.15f;
        coll.radiusScale = 0.4f;
        coll.collidesWith = 1; // Default — воксельная арена

        var col = ps.colorOverLifetime;
        col.enabled = true;
        col.color = FadeGradient(new Color(1f, 0.94f, 0.70f, 1f), new Color(1f, 0.30f, 0.05f, 0f), fadeInAt: 0.02f);

        var r = ps.GetComponent<ParticleSystemRenderer>();
        r.sharedMaterial = mat;
        r.renderMode = ParticleSystemRenderMode.Stretch;
        r.lengthScale = 1.45f;
        r.velocityScale = 0.08f;
        r.sortingFudge = -1.2f;
        ConfigureProceduralStreams(r);
    }

    static void SetupEmbers(ParticleSystem ps, Material mat)
    {
        var main = ps.main;
        main.duration = 1.2f;
        main.loop = false;
        main.playOnAwake = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(1.1f, 2.2f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(1.4f, 4.2f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.045f, 0.095f);
        main.gravityModifier = -0.35f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 24;

        var em = ps.emission;
        em.rateOverTime = 0f;
        em.SetBursts(new[] { new ParticleSystem.Burst(0.05f, 18) });

        var shape = ps.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = 0.9f;

        var noise = ps.noise;
        noise.enabled = true;
        noise.strength = 1.6f;
        noise.frequency = 1.4f;

        var col = ps.colorOverLifetime;
        col.enabled = true;
        col.color = FadeGradient(new Color(1f, 0.72f, 0.25f, 1f), new Color(0.8f, 0.20f, 0.04f, 0f), fadeInAt: 0.08f);

        var r = ps.GetComponent<ParticleSystemRenderer>();
        r.sharedMaterial = mat;
        r.renderMode = ParticleSystemRenderMode.Billboard;
        ConfigureProceduralStreams(r);
    }

    static Gradient FadeGradient(Color startColor, Color endColor, float fadeInAt = 0.12f)
    {
        var g = new Gradient();
        g.SetKeys(
            new[] { new GradientColorKey(startColor, 0f), new GradientColorKey(endColor, 1f) },
            new[]
            {
                new GradientAlphaKey(0f, 0f),
                new GradientAlphaKey(startColor.a, fadeInAt),
                new GradientAlphaKey(startColor.a * 0.75f, 0.65f),
                new GradientAlphaKey(0f, 1f),
            });
        return g;
    }

    // ---------- Анимации и контроллер ----------

    static Dictionary<string, AnimationClip> ImportThrowClips()
    {
        var bodyImporter = (ModelImporter)AssetImporter.GetAtPath(BodyModelPath)
            ?? throw new InvalidOperationException($"Нет ModelImporter для {BodyModelPath}");
        var bodyGo = AssetDatabase.LoadAssetAtPath<GameObject>(BodyModelPath)
            ?? throw new InvalidOperationException($"Нет модели тела {BodyModelPath}");
        var bodyHips = bodyGo.GetComponentsInChildren<Transform>(true).Single(t => t.name == "Hips");
        var bodyBones = bodyHips.GetComponentsInChildren<Transform>(true).ToDictionary(t => t.name, t => t);

        var dict = new Dictionary<string, AnimationClip>();
        foreach (var spec in AnimSpecs)
        {
            string fbxPath = $"{AnimFolder}{spec.name}.fbx";
            if (!File.Exists(fbxPath))
                throw new FileNotFoundException($"Не найден FBX анимации {fbxPath}. Запусти Tools/Blender/create_grenade_anim.py");

            var importer = (ModelImporter)AssetImporter.GetAtPath(fbxPath)
                ?? throw new InvalidOperationException($"Нет ModelImporter для {fbxPath}");

            bool alreadyConfigured = importer.animationType == ModelImporterAnimationType.Human
                && Mathf.Approximately(importer.globalScale, bodyImporter.globalScale)
                && importer.useFileScale
                && importer.clipAnimations.Length > 0
                && importer.clipAnimations[0].name == spec.name
                && importer.clipAnimations[0].loopTime == spec.loop
                && importer.clipAnimations[0].lockRootRotation
                && importer.clipAnimations[0].lockRootHeightY
                && importer.clipAnimations[0].lockRootPositionXZ
                && importer.defaultClipAnimations.Length > 0
                && Mathf.Approximately(importer.clipAnimations[0].lastFrame, importer.defaultClipAnimations[0].lastFrame);

            if (!alreadyConfigured)
            {
                importer.globalScale = bodyImporter.globalScale;
                importer.useFileScale = true;
                importer.importAnimation = true;
                importer.importBlendShapes = false;
                importer.materialImportMode = ModelImporterMaterialImportMode.None;
                importer.animationCompression = ModelImporterAnimationCompression.Optimal;
                importer.animationType = ModelImporterAnimationType.Human;
                importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
                importer.SaveAndReimport();

                var model = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
                var transforms = model.GetComponentsInChildren<Transform>(true);
                var names = new HashSet<string>(transforms.Select(t => t.name));
                var human = new List<HumanBone>();
                foreach (var humanName in HumanTrait.BoneName)
                {
                    var boneName = humanName.Replace(" ", "");
                    if (!names.Contains(boneName))
                        continue;
                    var bone = new HumanBone { boneName = boneName, humanName = humanName };
                    bone.limit.useDefaultValues = true;
                    human.Add(bone);
                }

                var skeleton = transforms.Select(t =>
                {
                    var src = bodyBones.TryGetValue(t.name, out var bt) ? bt : t;
                    return new SkeletonBone
                    {
                        name = t.name,
                        position = src.localPosition,
                        rotation = src.localRotation,
                        scale = src.localScale,
                    };
                }).ToArray();

                var description = importer.humanDescription;
                description.human = human.ToArray();
                description.skeleton = skeleton;
                importer.humanDescription = description;

                var clipInfos = importer.defaultClipAnimations;
                if (clipInfos.Length == 0)
                    throw new InvalidOperationException($"{fbxPath}: в FBX не найдено клипов");
                for (int i = 0; i < clipInfos.Length; i++)
                {
                    var info = clipInfos[i];
                    info.name = spec.name;
                    info.loopTime = spec.loop;
                    info.loopPose = spec.loop;
                    info.lockRootRotation = true;
                    info.keepOriginalOrientation = true;
                    info.lockRootHeightY = true;
                    info.keepOriginalPositionY = true;
                    info.lockRootPositionXZ = true;
                    info.keepOriginalPositionXZ = true;
                    clipInfos[i] = info;
                }
                importer.clipAnimations = clipInfos;
                importer.SaveAndReimport();
            }

            var clip = AssetDatabase.LoadAllAssetsAtPath(fbxPath).OfType<AnimationClip>()
                .FirstOrDefault(c => !c.name.StartsWith("__preview__", StringComparison.Ordinal))
                ?? throw new InvalidOperationException($"{fbxPath}: AnimationClip не импортировался");
            if (!clip.humanMotion)
                throw new InvalidOperationException($"{fbxPath}: клип {clip.name} не распознан как Humanoid");

            dict[spec.name] = clip;
            log.AppendLine($"clip {clip.name}: length={clip.length:0.000}s, loop={spec.loop}, human={clip.humanMotion}");
        }
        return dict;
    }

    static void UpdateController(AnimatorController controller, IReadOnlyDictionary<string, AnimationClip> clips)
    {
        EnsureParameter(controller, "GrenadePrepare", AnimatorControllerParameterType.Trigger);
        EnsureParameter(controller, "GrenadeThrow", AnimatorControllerParameterType.Trigger);
        EnsureParameter(controller, "GrenadeHolding", AnimatorControllerParameterType.Bool);
        EnsureParameter(controller, "GrenadeActive", AnimatorControllerParameterType.Bool);
        EnsureParameter(controller, "GrenadeLob", AnimatorControllerParameterType.Bool);
        EnsureFloatParameter(controller, "GrenadeSpeed", 1f);

        foreach (var layerName in new[] { "Rifle", "Rifle Torso" })
        {
            var layer = controller.layers.FirstOrDefault(l => l.name == layerName)
                ?? throw new InvalidOperationException($"В контроллере отсутствует слой {layerName}");
            var sm = layer.stateMachine;
            var defaultState = sm.defaultState
                ?? throw new InvalidOperationException($"Слой {layerName} не имеет defaultState");
            var defPos = sm.states.First(s => s.state == defaultState).position;

            foreach (var spec in AnimSpecs)
                RemoveStateAndTransitions(sm, spec.name);

            var prepare = AddSpeedState(sm, "GrenadePrepare", clips["GrenadePrepare"], defPos + AnimSpecs[0].offset);
            var hold = AddSpeedState(sm, "GrenadeHold", clips["GrenadeHold"], defPos + AnimSpecs[1].offset);
            var throwOver = AddSpeedState(sm, "GrenadeThrowOverhand", clips["GrenadeThrowOverhand"], defPos + AnimSpecs[2].offset);
            var throwLob = AddSpeedState(sm, "GrenadeThrowLob", clips["GrenadeThrowLob"], defPos + AnimSpecs[3].offset);

            var enter = sm.AddAnyStateTransition(prepare);
            enter.hasExitTime = false;
            enter.hasFixedDuration = true;
            enter.duration = 0.045f;
            enter.canTransitionToSelf = true;
            enter.interruptionSource = TransitionInterruptionSource.SourceThenDestination;
            enter.AddCondition(AnimatorConditionMode.If, 0f, "GrenadePrepare");
            enter.AddCondition(AnimatorConditionMode.If, 0f, "GrenadeActive");

            // Подготовка -> удержание (когда зажата G) или сразу бросок по триггеру GrenadeThrow
            var prepToHold = AddTransition(prepare, hold, 0.05f);
            prepToHold.AddCondition(AnimatorConditionMode.If, 0f, "GrenadeHolding");
            prepToHold.AddCondition(AnimatorConditionMode.If, 0f, "GrenadeActive");

            var prepToOver = AddTransition(prepare, throwOver, 0.04f);
            prepToOver.AddCondition(AnimatorConditionMode.If, 0f, "GrenadeThrow");
            prepToOver.AddCondition(AnimatorConditionMode.IfNot, 0f, "GrenadeLob");

            var prepToLob = AddTransition(prepare, throwLob, 0.04f);
            prepToLob.AddCondition(AnimatorConditionMode.If, 0f, "GrenadeThrow");
            prepToLob.AddCondition(AnimatorConditionMode.If, 0f, "GrenadeLob");

            var holdToOver = AddTransition(hold, throwOver, 0.045f);
            holdToOver.AddCondition(AnimatorConditionMode.If, 0f, "GrenadeThrow");
            holdToOver.AddCondition(AnimatorConditionMode.IfNot, 0f, "GrenadeLob");

            var holdToLob = AddTransition(hold, throwLob, 0.045f);
            holdToLob.AddCondition(AnimatorConditionMode.If, 0f, "GrenadeThrow");
            holdToLob.AddCondition(AnimatorConditionMode.If, 0f, "GrenadeLob");

            foreach (var st in new[] { prepare, hold, throwOver, throwLob })
            {
                var exit = AddTransition(st, defaultState, 0.14f);
                exit.AddCondition(AnimatorConditionMode.IfNot, 0f, "GrenadeActive");
            }
        }

        EditorUtility.SetDirty(controller);
        log.AppendLine($"controller {ControllerPath}: Grenade states added to Rifle and Rifle Torso");
    }

    static AnimatorState AddSpeedState(AnimatorStateMachine sm, string name, AnimationClip clip, Vector3 pos)
    {
        var state = sm.AddState(name, pos);
        state.motion = clip;
        state.speed = 1f;
        state.speedParameter = "GrenadeSpeed";
        state.speedParameterActive = true;
        return state;
    }

    static AnimatorStateTransition AddTransition(AnimatorState from, AnimatorState to, float duration)
    {
        var t = from.AddTransition(to);
        t.hasExitTime = false;
        t.hasFixedDuration = true;
        t.duration = duration;
        t.interruptionSource = TransitionInterruptionSource.SourceThenDestination;
        return t;
    }

    static void EnsureParameter(AnimatorController controller, string name, AnimatorControllerParameterType type)
    {
        if (!controller.parameters.Any(p => p.name == name))
            controller.AddParameter(name, type);
    }

    static void EnsureFloatParameter(AnimatorController controller, string name, float defaultValue)
    {
        var parameters = controller.parameters;
        int idx = Array.FindIndex(parameters, p => p.name == name);
        if (idx < 0)
        {
            controller.AddParameter(new AnimatorControllerParameter
            {
                name = name,
                type = AnimatorControllerParameterType.Float,
                defaultFloat = defaultValue,
            });
            return;
        }
        parameters[idx].type = AnimatorControllerParameterType.Float;
        parameters[idx].defaultFloat = defaultValue;
        controller.parameters = parameters;
    }

    static void RemoveStateAndTransitions(AnimatorStateMachine sm, string stateName)
    {
        var existing = sm.states.FirstOrDefault(s => s.state.name == stateName).state;
        if (existing == null)
            return;
        foreach (var t in sm.anyStateTransitions.Where(t => t.destinationState == existing).ToArray())
            sm.RemoveAnyStateTransition(t);
        foreach (var s in sm.states)
        {
            foreach (var t in s.state.transitions.Where(t => t.destinationState == existing).ToArray())
                s.state.RemoveTransition(t);
        }
        sm.RemoveState(existing);
    }

    // ---------- Префаб игрока ----------

    static void SetupPlayerThrower(GameObject propPrefab, VfxSet vfx, AudioClip[] pinClips, AudioClip[] throwClips)
    {
        var grenade = AssetDatabase.LoadAssetAtPath<Grenade>(PrefabPath)
            ?? throw new InvalidOperationException($"Не найден {PrefabPath}");
        var audioSettings = AssetDatabase.LoadAssetAtPath<GameAudioSettings>(AudioSettingsPath)
            ?? throw new FileNotFoundException($"Не найден {AudioSettingsPath}");

        var player = PrefabUtility.LoadPrefabContents(PlayerPath);
        var thrower = GetOrAdd<GrenadeThrower>(player);
        var so = new SerializedObject(thrower);
        so.FindProperty("grenadePrefab").objectReferenceValue = grenade;
        so.FindProperty("propPrefab").objectReferenceValue = propPrefab;
        so.FindProperty("sparkMaterial").objectReferenceValue = vfx.Spark;
        so.FindProperty("aimArcMaterial").objectReferenceValue = vfx.AimArc;
        so.FindProperty("aimRingMaterial").objectReferenceValue = vfx.AimRing;
        so.FindProperty("audioSettings").objectReferenceValue = audioSettings;
        SetClipArray(so.FindProperty("pinClips"), pinClips);
        SetClipArray(so.FindProperty("throwClips"), throwClips);
        so.ApplyModifiedPropertiesWithoutUndo();

        PrefabUtility.SaveAsPrefabAsset(player, PlayerPath);
        PrefabUtility.UnloadPrefabContents(player);
        log.AppendLine($"{PlayerPath}: GrenadeThrower configured");

        var variant = AssetDatabase.LoadAssetAtPath<GameObject>(VariantPath)
            ?? throw new InvalidOperationException($"Не найден {VariantPath}");
        var vThrower = variant.GetComponent<GrenadeThrower>()
            ?? throw new InvalidOperationException($"{VariantPath}: не унаследовал GrenadeThrower!");
        var vSo = new SerializedObject(vThrower);
        if (vSo.FindProperty("propPrefab").objectReferenceValue == null || vSo.FindProperty("aimArcMaterial").objectReferenceValue == null)
            throw new InvalidOperationException($"{VariantPath}: оборваны ссылки GrenadeThrower!");
        log.AppendLine($"{VariantPath}: inherited GrenadeThrower intact");
    }

    // ---------- Модель и вспомогательные ----------

    static MeshRenderer SetupModel(GameObject root, Material bodyMat)
    {
        var mesh = AssetDatabase.LoadAllAssetsAtPath(Folder + "GrenadeModel.fbx").OfType<Mesh>().Single();
        var model = Child(root, "Model");
        model.transform.localScale = Vector3.one;
        GetOrAdd<MeshFilter>(model).sharedMesh = mesh;
        var renderer = GetOrAdd<MeshRenderer>(model);
        renderer.sharedMaterial = bodyMat;
        return renderer;
    }

    static Material BodyMaterial()
    {
        var material = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
        if (material == null)
        {
            material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            AssetDatabase.CreateAsset(material, MaterialPath);
        }
        var palette = AssetDatabase.LoadAssetAtPath<Texture2D>(Folder + "GrenadePalette.png")
            ?? throw new FileNotFoundException("Не найдена палитра гранаты");
        material.SetTexture("_BaseMap", palette);
        material.SetColor("_BaseColor", Color.white);
        material.SetFloat("_Metallic", 0.45f);
        material.SetFloat("_Smoothness", 0.35f);
        EditorUtility.SetDirty(material);
        return material;
    }

    static PhysicsMaterial PhysicsMaterialAsset()
    {
        var material = AssetDatabase.LoadAssetAtPath<PhysicsMaterial>(PhysicsPath);
        if (material == null)
        {
            material = new PhysicsMaterial("Grenade");
            AssetDatabase.CreateAsset(material, PhysicsPath);
        }
        material.bounciness = 0.15f;
        material.dynamicFriction = 0.6f;
        material.staticFriction = 0.7f;
        material.bounceCombine = PhysicsMaterialCombine.Minimum;
        material.frictionCombine = PhysicsMaterialCombine.Maximum;
        EditorUtility.SetDirty(material);
        return material;
    }

    static void SetClips(SerializedProperty array, params string[] names)
    {
        array.arraySize = names.Length;
        for (int i = 0; i < names.Length; i++)
        {
            var clip = AssetDatabase.LoadAssetAtPath<AudioClip>($"{SoundFolder}/{names[i]}.wav");
            if (clip == null)
                throw new Exception($"нет звука {SoundFolder}/{names[i]}.wav: сначала Tools/Unity/SetupHitFeedback.cs");
            array.GetArrayElementAtIndex(i).objectReferenceValue = clip;
        }
    }

    static void SetClipArray(SerializedProperty prop, AudioClip[] clips)
    {
        prop.arraySize = clips.Length;
        for (int i = 0; i < clips.Length; i++)
            prop.GetArrayElementAtIndex(i).objectReferenceValue = clips[i];
    }

    static ParticleSystem Particles(GameObject root, string name)
    {
        var child = Child(root, name);
        return GetOrAdd<ParticleSystem>(child);
    }

    static GameObject EnsureSphereChild(GameObject root, string name, Material mat)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        go.name = name;
        go.transform.SetParent(root.transform, false);
        var col = go.GetComponent<Collider>();
        if (col != null)
            Object.DestroyImmediate(col);
        go.layer = IgnoreRaycastLayer;
        var mr = go.GetComponent<MeshRenderer>();
        mr.sharedMaterial = mat;
        mr.shadowCastingMode = ShadowCastingMode.Off;
        mr.receiveShadows = false;
        return go;
    }

    static GameObject EnsureQuadChild(GameObject root, string name, Material mat)
    {
        var existing = root.transform.Find(name);
        GameObject go;
        if (existing != null)
        {
            go = existing.gameObject;
        }
        else
        {
            go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            go.name = name;
            go.transform.SetParent(root.transform, false);
            var col = go.GetComponent<Collider>();
            if (col != null)
                Object.DestroyImmediate(col);
        }
        go.layer = IgnoreRaycastLayer;
        var mr = go.GetComponent<MeshRenderer>();
        mr.sharedMaterial = mat;
        mr.shadowCastingMode = ShadowCastingMode.Off;
        mr.receiveShadows = false;
        return go;
    }

    static GameObject Child(GameObject root, string name)
    {
        var found = root.transform.Find(name);
        if (found != null)
            return found.gameObject;
        var child = new GameObject(name);
        child.transform.SetParent(root.transform, false);
        child.layer = IgnoreRaycastLayer;
        return child;
    }

    static void DestroyChildIfExists(GameObject root, string name)
    {
        var t = root.transform.Find(name);
        if (t != null)
            Object.DestroyImmediate(t.gameObject);
    }

    static T GetOrAdd<T>(GameObject target) where T : Component
    {
        var component = target.GetComponent<T>();
        return component != null ? component : target.AddComponent<T>();
    }

    // ---------- DSP-синтез звуков ----------

    static AudioClip WriteAndImportClip(string path, float[] samples, float targetPeak)
    {
        WriteMonoWav(path, samples, targetPeak);
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
        var importer = (AudioImporter)AssetImporter.GetAtPath(path);
        importer.forceToMono = true;
        var settings = importer.defaultSampleSettings;
        settings.loadType = AudioClipLoadType.DecompressOnLoad;
        settings.compressionFormat = AudioCompressionFormat.Vorbis;
        settings.quality = 0.78f;
        settings.sampleRateSetting = AudioSampleRateSetting.PreserveSampleRate;
        importer.defaultSampleSettings = settings;
        importer.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<AudioClip>(path)
            ?? throw new FileNotFoundException($"Не удалось импортировать звук {path}");
    }

    // Металлический звон кольца + срыв усиков чеки + короткий щелчок пружины скобы
    static float[] SynthesizePinPull(int seed, int variant)
    {
        float dur = 0.24f;
        int n = Mathf.RoundToInt(dur * Rate);
        var s = new float[n];
        var rng = new System.Random(seed);
        var pink = new PinkNoiseState();
        float bp1 = 0f, bp2 = 0f, ring1 = 0f, ring2 = 0f;
        float pitch = variant == 1 ? 1.05f : 0.96f;

        for (int i = 0; i < n; i++)
        {
            float t = (float)i / Rate;
            float noise = pink.Next(rng);

            // Скольжение штифта сквозь проушины запала (0.01..0.09 с)
            float slideEnv = SmoothStep(0.006f, 0.025f, t) * (1f - SmoothStep(0.06f, 0.11f, t));
            float slide = SvfBandpass(noise, 3400f * pitch, 1.4f, ref bp1, ref bp2) * slideEnv * 0.75f;

            // Металлический звон кольца при срыве (t = 0.055 с)
            float clinkEnv = t > 0.048f ? Mathf.Exp(-(t - 0.048f) * 38f) * SmoothStep(0.048f, 0.053f, t) : 0f;
            float clink = (Mathf.Sin(2f * Mathf.PI * 3650f * pitch * t) * 0.55f +
                           Mathf.Sin(2f * Mathf.PI * 5240f * pitch * t) * 0.45f) * clinkEnv * 0.42f;

            // Короткий щелчок пружины предохранительной скобы (t = 0.125 с)
            float clickEnv = Mathf.Exp(-Mathf.Abs(t - 0.125f) * 360f);
            float click = SvfBandpass(noise, 2400f * pitch, 1.2f, ref ring1, ref ring2) * clickEnv * 0.95f;

            s[i] = slide + clink + click;
        }
        return s;
    }

    // Хлёсткий воздушный взмах руки и шелест ткани при броске
    static float[] SynthesizeThrowWhoosh(int seed, int variant)
    {
        float dur = 0.30f;
        int n = Mathf.RoundToInt(dur * Rate);
        var s = new float[n];
        var rng = new System.Random(seed);
        var pink = new PinkNoiseState();
        float bp1 = 0f, bp2 = 0f, lp1 = 0f, lp2 = 0f;
        float pitch = variant == 1 ? 1.06f : 0.95f;

        for (int i = 0; i < n; i++)
        {
            float t = (float)i / Rate;
            float u = t / dur;
            float env = SmoothStep(0f, 0.16f, u) * Mathf.Exp(-Mathf.Max(0f, u - 0.16f) * 4.2f);
            float sweepHz = Mathf.Lerp(320f, 1650f, Mathf.Sin(Mathf.Min(u * 1.4f, 1f) * Mathf.PI * 0.5f)) * pitch;
            float rush = SvfBandpass(pink.Next(rng), sweepHz, 0.95f, ref bp1, ref bp2) * env;
            float cloth = SvfLowpass(pink.Next(rng), 2800f, 0.7f, ref lp1, ref lp2) * env * 0.35f;
            s[i] = rush + cloth;
        }
        return s;
    }

    // Многослойный взрыв ~2.5 с: сверхзвуковой щелчок, ударная волна грудью, перекатывающийся гул и россыпь осколков
    static float[] SynthesizeExplosion(int seed, int variant)
    {
        float dur = 2.50f;
        int n = Mathf.RoundToInt(dur * Rate);
        var s = new float[n];
        var rng = new System.Random(seed);
        var pinkCore = new PinkNoiseState();
        var pinkDebris = new PinkNoiseState();
        float brown = 0f;
        float mod = 0f;
        float lp1 = 0f, lp2 = 0f, bp1 = 0f, bp2 = 0f, deb1 = 0f, deb2 = 0f;
        float pitchScale = 1f + (variant - 1) * 0.055f;

        for (int i = 0; i < n; i++)
        {
            float t = (float)i / Rate;
            float nCore = pinkCore.Next(rng);
            float nDeb = pinkDebris.Next(rng);
            brown += 0.032f * (nCore - brown);

            float m = (float)rng.NextDouble() * 2f - 1f;
            mod += 0.0025f * (m - mod);
            float gust = Mathf.Clamp(1f + mod * 1.3f, 0.7f, 1.35f);

            float attack = Mathf.Clamp01(t / 0.0025f);
            // 1. Хлёсткий начальный треск детонации (первые 35 мс)
            float crack = SvfBandpass(nCore, 1650f * pitchScale, 0.75f, ref bp1, ref bp2) * Mathf.Exp(-t / 0.032f) * 1.25f;

            // 2. Мощный низкочастотный удар волны (135 Гц -> 29 Гц)
            float thumpHz = (29f + 106f * Mathf.Exp(-t * 16f)) * pitchScale;
            float thump = Mathf.Sin(2f * Mathf.PI * thumpHz * t) * Mathf.Exp(-t / 0.28f) * 0.95f;

            // 3. Глубокий перекат взрыва с затуханием верхних частот по времени (поглощение воздухом)
            float airCutoff = Mathf.Lerp(4200f, 320f, Mathf.Clamp01(t / 1.45f));
            float roarRaw = (brown * 3.8f + nCore * 0.45f) * gust * Mathf.Exp(-t / 0.62f);
            float roar = SvfLowpass(roarRaw, airCutoff, 0.707f, ref lp1, ref lp2);

            // 4. Вторичный треск земли и шрапнели (0.08..0.95 с)
            float debEnv = SmoothStep(0.06f, 0.16f, t) * Mathf.Exp(-Mathf.Max(0f, t - 0.16f) / 0.34f);
            float grit = Mathf.Pow(Mathf.Abs(nDeb), 1.6f) * Mathf.Sign(nDeb);
            float debris = SvfBandpass(grit, 2600f * pitchScale, 1.1f, ref deb1, ref deb2) * debEnv * 0.34f;

            s[i] = attack * (crack + thump + roar + debris);
        }
        return s;
    }

    static float SmoothStep(float edge0, float edge1, float x)
    {
        float t = Mathf.Clamp01((x - edge0) / (edge1 - edge0));
        return t * t * (3f - 2f * t);
    }

    struct PinkNoiseState
    {
        float b0, b1, b2, b3, b4, b5, b6;

        public float Next(System.Random rng)
        {
            float w = (float)rng.NextDouble() * 2f - 1f;
            b0 = 0.99886f * b0 + w * 0.0555179f;
            b1 = 0.99332f * b1 + w * 0.0750759f;
            b2 = 0.96900f * b2 + w * 0.1538520f;
            b3 = 0.86650f * b3 + w * 0.3104856f;
            b4 = 0.55000f * b4 + w * 0.5329522f;
            b5 = -0.7616f * b5 - w * 0.0168980f;
            float pink = (b0 + b1 + b2 + b3 + b4 + b5 + b6 + w * 0.5362f) * 0.11f;
            b6 = w * 0.115926f;
            return pink;
        }
    }

    static float SvfBandpass(float input, float fc, float q, ref float ic1eq, ref float ic2eq)
    {
        float g = Mathf.Tan(Mathf.PI * Mathf.Clamp(fc, 40f, 16000f) / Rate);
        float k = 1f / Mathf.Max(0.4f, q);
        float a1 = 1f / (1f + g * (g + k));
        float a2 = g * a1;
        float a3 = g * a2;
        float v3 = input - ic2eq;
        float v1 = a1 * ic1eq + a2 * v3;
        float v2 = ic2eq + a2 * ic1eq + a3 * v3;
        ic1eq = 2f * v1 - ic1eq;
        ic2eq = 2f * v2 - ic2eq;
        return v1 * k;
    }

    static float SvfLowpass(float input, float fc, float q, ref float ic1eq, ref float ic2eq)
    {
        float g = Mathf.Tan(Mathf.PI * Mathf.Clamp(fc, 40f, 16000f) / Rate);
        float k = 1f / Mathf.Max(0.4f, q);
        float a1 = 1f / (1f + g * (g + k));
        float a2 = g * a1;
        float a3 = g * a2;
        float v3 = input - ic2eq;
        float v1 = a1 * ic1eq + a2 * v3;
        float v2 = ic2eq + a2 * ic1eq + a3 * v3;
        ic1eq = 2f * v1 - ic1eq;
        ic2eq = 2f * v2 - ic2eq;
        return v2;
    }

    static void WriteMonoWav(string path, float[] samples, float targetPeak)
    {
        int fadeIn = Mathf.RoundToInt(Rate * 0.002f);
        int fadeOut = Mathf.RoundToInt(Rate * 0.025f);
        float Edge(int idx) => Mathf.Clamp01(idx / (float)Math.Max(1, fadeIn))
                               * Mathf.Clamp01((samples.Length - 1 - idx) / (float)Math.Max(1, fadeOut));

        float peak = 0f;
        for (int i = 0; i < samples.Length; i++)
            peak = Mathf.Max(peak, Mathf.Abs(samples[i]) * Edge(i));
        float gain = peak > 0f ? targetPeak / peak : 1f;

        using (var writer = new BinaryWriter(File.Create(path), Encoding.ASCII))
        {
            writer.Write(Encoding.ASCII.GetBytes("RIFF"));
            writer.Write(36 + samples.Length * 2);
            writer.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
            writer.Write(16);
            writer.Write((short)1);
            writer.Write((short)1);
            writer.Write(Rate);
            writer.Write(Rate * 2);
            writer.Write((short)2);
            writer.Write((short)16);
            writer.Write(Encoding.ASCII.GetBytes("data"));
            writer.Write(samples.Length * 2);
            for (int i = 0; i < samples.Length; i++)
                writer.Write((short)Mathf.RoundToInt(Mathf.Clamp(samples[i] * Edge(i) * gain, -1f, 1f) * short.MaxValue));
        }
        log.AppendLine($"sound {path}: {samples.Length * 1000 / Rate} ms");
    }
}
