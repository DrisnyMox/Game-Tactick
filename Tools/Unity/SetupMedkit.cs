using System;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

// Полная настройка системы использования аптечки:
//  1. Импортирует текстуры PBR и собирает URP Lit материал Assets/Models/Medkit/Medkit.mat с HDR-эмиссией;
//  2. Импортирует MedkitCase.fbx / MedkitInjector.fbx и создаёт чистые префабы MedkitCase.prefab / MedkitInjector.prefab;
//  3. Создаёт 4 процедурных VFX-материала (Game Tactick/Medkit VFX) для аэрозоля, искр, волны импульса и вихревых лент;
//  4. Импортирует UseMedkit.fbx как Humanoid (по скелету модели игрока) и подключает состояние UseMedkit
//     одновременно на слои Rifle (руки + пальцы) и Rifle Torso (позвоночник + грудь + голова);
//  5. Синтезирует набор тактильных mono WAV-звуков в Assets/Audio/Generated/ (замок кейса, аэрозоль, доза, отмена);
//  6. Настраивает компонент SurvivorMedkit на PlayerSurvivor.prefab и проверяет наследование у PlayerSurvivor8b8745d5.prefab.
// Запуск: unity command run_script --file Tools/Unity/SetupMedkit.cs --project-path "E:\LAB\W10\Game Tactick"
public static class SetupMedkit
{
    const string BodyModelPath = "Assets/Models/20261121003938_8b8745d5.fbx";
    const string MedkitFolder = "Assets/Models/Medkit/";
    const string TexturesFolder = MedkitFolder + "Textures/";
    const string MaterialsFolder = MedkitFolder + "Materials/";
    const string CaseFbxPath = MedkitFolder + "MedkitCase.fbx";
    const string InjectorFbxPath = MedkitFolder + "MedkitInjector.fbx";
    const string CasePrefabPath = MedkitFolder + "MedkitCase.prefab";
    const string InjectorPrefabPath = MedkitFolder + "MedkitInjector.prefab";
    const string PropMaterialPath = MedkitFolder + "Medkit.mat";
    const string VfxShaderName = "Game Tactick/Medkit VFX";

    const string AnimFolder = "Assets/Characters/Survivor/Animations/";
    const string MedkitAnimFbxPath = AnimFolder + "UseMedkit.fbx";
    const string ControllerPath = AnimFolder + "SurvivorShooter.controller";
    const string PlayerPrefabPath = "Assets/Characters/Survivor/PlayerSurvivor.prefab";
    const string VariantPrefabPath = "Assets/Characters/Survivor/PlayerSurvivor8b8745d5.prefab";
    const string AudioSettingsPath = "Assets/Settings/GameAudioSettings.asset";
    const string SoundFolder = "Assets/Audio/Generated";
    const int SoundRate = 44100;

    public static string Main()
    {
        var log = new StringBuilder();
        AssetDatabase.Refresh();

        var propMat = BuildPropMaterial(log);
        var casePrefab = BuildPropPrefab(CaseFbxPath, CasePrefabPath, "MedkitCase", propMat, log);
        var injectorPrefab = BuildPropPrefab(InjectorFbxPath, InjectorPrefabPath, "MedkitInjector", propMat, log);

        var (mistMat, sparkMat, ringMat, ribbonMat) = BuildVfxMaterials(log);
        var clip = ImportMedkitClip(log);

        var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath)
            ?? throw new InvalidOperationException($"Не найден контроллер {ControllerPath}");
        UpdateController(controller, clip, log);

        var (openClips, applyClips, completeClips, cancelClips) = BuildAudioClips(log);
        SetupPrefabs(casePrefab, injectorPrefab, mistMat, sparkMat, ringMat, ribbonMat,
            openClips, applyClips, completeClips, cancelClips, log);

        AssetDatabase.SaveAssets();
        return log.ToString();
    }

    static Material BuildPropMaterial(StringBuilder log)
    {
        var albedo = ConfigureTexture(TexturesFolder + "Medkit.png", isNormal: false, isSrgb: true);
        var normal = ConfigureTexture(TexturesFolder + "Medkit_normal.png", isNormal: true, isSrgb: false);
        var metallicSmooth = ConfigureTexture(TexturesFolder + "Medkit_metallic_smoothness.png", isNormal: false, isSrgb: false);
        var emission = ConfigureTexture(TexturesFolder + "Medkit_emission.png", isNormal: false, isSrgb: true);

        var shader = Shader.Find("Universal Render Pipeline/Lit")
            ?? throw new InvalidOperationException("Не найден шейдер Universal Render Pipeline/Lit");
        var mat = AssetDatabase.LoadAssetAtPath<Material>(PropMaterialPath);
        if (mat == null)
        {
            mat = new Material(shader);
            AssetDatabase.CreateAsset(mat, PropMaterialPath);
        }
        else
            mat.shader = shader;

        mat.SetTexture("_BaseMap", albedo);
        mat.SetColor("_BaseColor", Color.white);
        mat.SetTexture("_BumpMap", normal);
        mat.SetFloat("_BumpScale", 1f);
        mat.SetTexture("_MetallicGlossMap", metallicSmooth);
        mat.SetFloat("_Metallic", 1f);
        mat.SetFloat("_Smoothness", 1f);
        mat.SetTexture("_EmissionMap", emission);
        mat.SetColor("_EmissionColor", new Color(2.1f, 2.3f, 2.2f, 1f));
        mat.EnableKeyword("_NORMALMAP");
        mat.EnableKeyword("_METALLICSPECGLOSSMAP");
        mat.EnableKeyword("_EMISSION");
        mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
        EditorUtility.SetDirty(mat);
        log.AppendLine($"material {PropMaterialPath} configured");
        return mat;
    }

    static Texture2D ConfigureTexture(string path, bool isNormal, bool isSrgb)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException($"Не найдена текстура {path}. Запусти Tools/Blender/build_medkit.py");
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
        var imp = (TextureImporter)AssetImporter.GetAtPath(path);
        bool dirty = false;
        var targetType = isNormal ? TextureImporterType.NormalMap : TextureImporterType.Default;
        if (imp.textureType != targetType) { imp.textureType = targetType; dirty = true; }
        if (imp.sRGBTexture != isSrgb) { imp.sRGBTexture = isSrgb; dirty = true; }
        if (imp.maxTextureSize != 1024) { imp.maxTextureSize = 1024; dirty = true; }
        if (imp.filterMode != FilterMode.Bilinear) { imp.filterMode = FilterMode.Bilinear; dirty = true; }
        if (!isNormal && imp.alphaIsTransparency) { imp.alphaIsTransparency = false; dirty = true; }
        if (dirty)
            imp.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path)
            ?? throw new InvalidOperationException($"Не удалось загрузить текстуру {path}");
    }

    static GameObject BuildPropPrefab(string fbxPath, string prefabPath, string rootName, Material propMat, StringBuilder log)
    {
        if (!File.Exists(fbxPath))
            throw new FileNotFoundException($"Не найден FBX реквизита {fbxPath}. Запусти Tools/Blender/build_medkit.py");
        var imp = (ModelImporter)AssetImporter.GetAtPath(fbxPath)
            ?? throw new InvalidOperationException($"Нет ModelImporter для {fbxPath}");

        bool dirty = false;
        if (!imp.useFileScale) { imp.useFileScale = true; dirty = true; }
        if (!Mathf.Approximately(imp.globalScale, 1f)) { imp.globalScale = 1f; dirty = true; }
        if (imp.importAnimation) { imp.importAnimation = false; dirty = true; }
        if (imp.animationType != ModelImporterAnimationType.None) { imp.animationType = ModelImporterAnimationType.None; dirty = true; }
        if (imp.materialImportMode != ModelImporterMaterialImportMode.None) { imp.materialImportMode = ModelImporterMaterialImportMode.None; dirty = true; }
        if (dirty)
            imp.SaveAndReimport();

        var fbxModel = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath)
            ?? throw new InvalidOperationException($"Не удалось загрузить {fbxPath}");

        // Оборачиваем корень FBX в чистый контейнер с единичным поворотом, чтобы корню не затирался (-90° X)
        // при постановке в руку (SetPositionAndRotation на SurvivorMedkit).
        var root = new GameObject(rootName);
        var visual = (GameObject)PrefabUtility.InstantiatePrefab(fbxModel);
        visual.name = "Mesh";
        visual.transform.SetParent(root.transform, true);

        foreach (var renderer in root.GetComponentsInChildren<MeshRenderer>(true))
        {
            var mats = new Material[renderer.sharedMaterials.Length];
            for (int i = 0; i < mats.Length; i++)
                mats[i] = propMat;
            renderer.sharedMaterials = mats;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            renderer.receiveShadows = true;
        }
        foreach (var col in root.GetComponentsInChildren<Collider>(true))
            UnityEngine.Object.DestroyImmediate(col);

        var prefab = PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
        UnityEngine.Object.DestroyImmediate(root);
        log.AppendLine($"prefab {prefabPath} built cleanly");
        return prefab;
    }

    static (Material mist, Material spark, Material ring, Material ribbon) BuildVfxMaterials(StringBuilder log)
    {
        Directory.CreateDirectory(MaterialsFolder);
        var shader = Shader.Find(VfxShaderName)
            ?? throw new InvalidOperationException($"Не найден шейдер {VfxShaderName}");

        var mist = EnsureVfxMat(MaterialsFolder + "MedkitVfxMist.mat", shader, 0f,
            new Color(0.35f, 1.95f, 1.55f, 1f), new Color(0.06f, 0.72f, 0.62f, 1f), 0.50f, 3.6f, 2.0f);
        var spark = EnsureVfxMat(MaterialsFolder + "MedkitVfxSpark.mat", shader, 1f,
            new Color(0.55f, 2.50f, 2.00f, 1f), new Color(0.10f, 0.90f, 0.72f, 1f), 0.35f, 2.2f, 1.4f);
        var ring = EnsureVfxMat(MaterialsFolder + "MedkitVfxRing.mat", shader, 2f,
            new Color(0.45f, 2.60f, 2.15f, 1f), new Color(0.08f, 0.85f, 0.74f, 1f), 0.38f, 5.0f, 2.4f);
        var ribbon = EnsureVfxMat(MaterialsFolder + "MedkitVfxRibbon.mat", shader, 3f,
            new Color(0.42f, 2.40f, 1.95f, 1f), new Color(0.08f, 0.78f, 0.68f, 1f), 0.42f, 4.2f, 2.8f);

        log.AppendLine($"VFX materials ready in {MaterialsFolder}");
        return (mist, spark, ring, ribbon);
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

    static AnimationClip ImportMedkitClip(StringBuilder log)
    {
        if (!File.Exists(MedkitAnimFbxPath))
            throw new FileNotFoundException($"Не найден FBX анимации {MedkitAnimFbxPath}. Запусти Tools/Blender/create_medkit_anim.py");

        var bodyImporter = (ModelImporter)AssetImporter.GetAtPath(BodyModelPath)
            ?? throw new InvalidOperationException($"Нет ModelImporter для {BodyModelPath}");
        var bodyGo = AssetDatabase.LoadAssetAtPath<GameObject>(BodyModelPath)
            ?? throw new InvalidOperationException($"Нет модели тела {BodyModelPath}");
        var bodyHips = bodyGo.GetComponentsInChildren<Transform>(true).Single(t => t.name == "Hips");
        var bodyBones = bodyHips.GetComponentsInChildren<Transform>(true).ToDictionary(t => t.name, t => t);

        var importer = (ModelImporter)AssetImporter.GetAtPath(MedkitAnimFbxPath)
            ?? throw new InvalidOperationException($"Нет ModelImporter для {MedkitAnimFbxPath}");

        bool alreadyConfigured = importer.animationType == ModelImporterAnimationType.Human
            && Mathf.Approximately(importer.globalScale, bodyImporter.globalScale)
            && importer.useFileScale
            && importer.clipAnimations.Length > 0
            && importer.clipAnimations[0].name == "UseMedkit"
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

            var model = AssetDatabase.LoadAssetAtPath<GameObject>(MedkitAnimFbxPath);
            var transforms = model.GetComponentsInChildren<Transform>(true);
            var names = new System.Collections.Generic.HashSet<string>(transforms.Select(t => t.name));
            var human = new System.Collections.Generic.List<HumanBone>();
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
                throw new InvalidOperationException($"{MedkitAnimFbxPath}: в FBX не найдено анимационных клипов");

            for (int i = 0; i < clipInfos.Length; i++)
            {
                var info = clipInfos[i];
                info.name = "UseMedkit";
                info.loopTime = false;
                info.loopPose = false;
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

        var clip = AssetDatabase.LoadAllAssetsAtPath(MedkitAnimFbxPath).OfType<AnimationClip>()
            .FirstOrDefault(c => !c.name.StartsWith("__preview__", StringComparison.Ordinal))
            ?? throw new InvalidOperationException($"{MedkitAnimFbxPath}: AnimationClip не импортировался");

        if (!clip.humanMotion)
            throw new InvalidOperationException($"{MedkitAnimFbxPath}: клип {clip.name} не распознан как Humanoid");

        log.AppendLine($"clip {clip.name}: length={clip.length:0.00}s, human={clip.humanMotion}, fps={clip.frameRate:0}");
        return clip;
    }

    static void UpdateController(AnimatorController controller, AnimationClip medkitClip, StringBuilder log)
    {
        EnsureParameter(controller, "Medkit", AnimatorControllerParameterType.Trigger);
        EnsureParameter(controller, "MedkitUsing", AnimatorControllerParameterType.Bool);
        EnsureFloatParameter(controller, "MedkitSpeed", 1f);

        foreach (var layerName in new[] { "Rifle", "Rifle Torso" })
        {
            var layer = controller.layers.FirstOrDefault(l => l.name == layerName)
                ?? throw new InvalidOperationException($"В контроллере отсутствует слой {layerName}");
            var sm = layer.stateMachine;
            var defaultState = sm.defaultState
                ?? throw new InvalidOperationException($"Слой {layerName} не имеет defaultState");

            RemoveStateAndTransitions(sm, "UseMedkit");
            var statePos = defaultState.name != null
                ? sm.states.First(s => s.state == defaultState).position + new Vector3(260f, -110f, 0f)
                : new Vector3(320f, -100f, 0f);

            var state = sm.AddState("UseMedkit", statePos);
            state.motion = medkitClip;
            state.speed = 1f;
            state.speedParameter = "MedkitSpeed";
            state.speedParameterActive = true;

            var enter = sm.AddAnyStateTransition(state);
            enter.hasExitTime = false;
            enter.hasFixedDuration = true;
            enter.duration = 0.08f;
            enter.canTransitionToSelf = true;
            enter.interruptionSource = TransitionInterruptionSource.SourceThenDestination;
            enter.AddCondition(AnimatorConditionMode.If, 0f, "Medkit");
            enter.AddCondition(AnimatorConditionMode.If, 0f, "MedkitUsing");

            var exit = state.AddTransition(defaultState);
            exit.hasExitTime = false;
            exit.hasFixedDuration = true;
            exit.duration = 0.14f;
            exit.interruptionSource = TransitionInterruptionSource.SourceThenDestination;
            exit.AddCondition(AnimatorConditionMode.IfNot, 0f, "MedkitUsing");
        }

        EditorUtility.SetDirty(controller);
        log.AppendLine($"controller {ControllerPath}: UseMedkit added to Rifle and Rifle Torso layers");
    }

    static void EnsureParameter(AnimatorController controller, string name, AnimatorControllerParameterType type)
    {
        if (controller.parameters.Any(p => p.name == name))
            return;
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

    static (AudioClip[] open, AudioClip[] apply, AudioClip[] complete, AudioClip[] cancel) BuildAudioClips(StringBuilder log)
    {
        Directory.CreateDirectory(SoundFolder);

        var open = new[]
        {
            WriteAndImportClip(SoundFolder + "/MedkitOpen_1.wav", SynthesizeOpen(3101, 0), 0.78f, log),
            WriteAndImportClip(SoundFolder + "/MedkitOpen_2.wav", SynthesizeOpen(3102, 1), 0.78f, log),
        };
        var apply = new[]
        {
            WriteAndImportClip(SoundFolder + "/MedkitApply_1.wav", SynthesizeApply(4201, 0), 0.85f, log),
            WriteAndImportClip(SoundFolder + "/MedkitApply_2.wav", SynthesizeApply(4202, 1), 0.85f, log),
        };
        var complete = new[]
        {
            WriteAndImportClip(SoundFolder + "/MedkitComplete.wav", SynthesizeComplete(5301), 0.86f, log),
        };
        var cancel = new[]
        {
            WriteAndImportClip(SoundFolder + "/MedkitCancel.wav", SynthesizeCancel(6401), 0.74f, log),
        };

        return (open, apply, complete, cancel);
    }

    static AudioClip WriteAndImportClip(string path, float[] samples, float targetPeak, StringBuilder log)
    {
        WriteMonoWav(path, samples, targetPeak, log);
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
        var importer = (AudioImporter)AssetImporter.GetAtPath(path);
        importer.forceToMono = true;
        var settings = importer.defaultSampleSettings;
        settings.loadType = AudioClipLoadType.DecompressOnLoad;
        settings.compressionFormat = AudioCompressionFormat.Vorbis;
        settings.quality = 0.72f;
        settings.sampleRateSetting = AudioSampleRateSetting.PreserveSampleRate;
        importer.defaultSampleSettings = settings;
        importer.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<AudioClip>(path)
            ?? throw new FileNotFoundException($"Не удалось импортировать звук {path}");
    }

    // Защёлка замка кейса + мягкое откидывание крышки + лёгкий стеклянный звон био-ампул
    static float[] SynthesizeOpen(int seed, int variant)
    {
        float dur = 0.44f;
        int n = Mathf.RoundToInt(dur * SoundRate);
        var outSamples = new float[n];
        var rng = new System.Random(seed);
        var pink = new PinkNoiseState();
        float bpIc1 = 0f, bpIc2 = 0f, swIc1 = 0f, swIc2 = 0f;
        float pitchMult = 1f + (variant == 1 ? 0.045f : -0.025f);

        for (int i = 0; i < n; i++)
        {
            float t = (float)i / SoundRate;
            float noise = pink.Next(rng);

            // Двойной металлический щелчок защёлки на t=0.018 и t=0.055 с
            float c1 = Mathf.Exp(-Mathf.Abs(t - 0.018f) * 320f);
            float c2 = Mathf.Exp(-Mathf.Abs(t - 0.055f) * 280f);
            float clickTone = (Mathf.Sin(2f * Mathf.PI * 1950f * pitchMult * t) * 0.5f +
                               Mathf.Sin(2f * Mathf.PI * 3380f * pitchMult * t) * 0.35f + noise * 0.6f) * (c1 * 0.9f + c2 * 0.65f);
            float latch = SvfBandpass(clickTone, 2300f * pitchMult, 1.3f, ref bpIc1, ref bpIc2);

            // Плавный шорох раскрывающейся крышки на 0.09..0.34 с
            float swEnv = SmoothStep(0.08f, 0.14f, t) * (1f - SmoothStep(0.24f, 0.40f, t));
            float swFreq = Mathf.Lerp(420f, 1250f, Mathf.Clamp01((t - 0.08f) / 0.28f)) * pitchMult;
            float swish = SvfBandpass(noise, swFreq, 0.95f, ref swIc1, ref swIc2) * swEnv * 0.72f;

            // Лёгкий стеклянный отклик ампул внутри кейса на t=0.23 с
            float clinkEnv = t > 0.21f ? Mathf.Exp(-(t - 0.21f) * 32f) * SmoothStep(0.21f, 0.218f, t) : 0f;
            float clink = (Mathf.Sin(2f * Mathf.PI * 2850f * pitchMult * t) + 0.45f * Mathf.Sin(2f * Mathf.PI * 4420f * pitchMult * t)) * clinkEnv * 0.14f;

            outSamples[i] = latch + swish + clink;
        }
        return outSamples;
    }

    // Щелчок фиксатора инъектора + шипение распыления пневмо-аэрозоля + микро-импульс капсулы
    static float[] SynthesizeApply(int seed, int variant)
    {
        float dur = 0.78f;
        int n = Mathf.RoundToInt(dur * SoundRate);
        var outSamples = new float[n];
        var rng = new System.Random(seed);
        var pink1 = new PinkNoiseState();
        var pink2 = new PinkNoiseState();
        float bpIc1 = 0f, bpIc2 = 0f, hiIc1 = 0f, hiIc2 = 0f, lpIc1 = 0f, lpIc2 = 0f;
        float pitchMult = 1f + (variant == 1 ? 0.04f : -0.02f);

        for (int i = 0; i < n; i++)
        {
            float t = (float)i / SoundRate;
            float u = t / dur;
            float n1 = pink1.Next(rng);
            float n2 = pink2.Next(rng);

            // Упор сопла в кожу (короткий приглушённый толчок на 0.02 с)
            float lockClick = Mathf.Sin(2f * Mathf.PI * 260f * t) * Mathf.Exp(-t * 90f) * 0.35f;

            // Основное мелкодисперсное распыление сыворотки
            float sprayEnv = SmoothStep(0.03f, 0.10f, t) * (1f - SmoothStep(0.56f, 0.76f, t));
            float flutter = 0.88f + 0.12f * Mathf.Sin(2f * Mathf.PI * 22f * t);
            float jetFreq = Mathf.Lerp(2600f, 4100f, Mathf.Sin(u * Mathf.PI)) * pitchMult;
            float jetCore = SvfBandpass(n1, jetFreq, 1.05f, ref bpIc1, ref bpIc2);
            float jetMist = SvfBandpass(n2, 5600f * pitchMult, 1.4f, ref hiIc1, ref hiIc2);

            float raw = lockClick + sprayEnv * flutter * (jetCore * 0.95f + jetMist * 0.55f);
            outSamples[i] = SvfLowpass(raw, 6200f, 0.707f, ref lpIc1, ref lpIc2);
        }
        return outSamples;
    }

    // Финальная фиксация дозы + тёплый тактический био-аккорд восстановления
    static float[] SynthesizeComplete(int seed)
    {
        float dur = 0.64f;
        int n = Mathf.RoundToInt(dur * SoundRate);
        var outSamples = new float[n];
        var rng = new System.Random(seed);
        var pink = new PinkNoiseState();
        float airIc1 = 0f, airIc2 = 0f, lpIc1 = 0f, lpIc2 = 0f;

        for (int i = 0; i < n; i++)
        {
            float t = (float)i / SoundRate;
            float env = SmoothStep(0f, 0.015f, t) * Mathf.Exp(-t * 4.4f);

            // Щелчок спуска пустой капсулы в начале
            float capSnap = SvfBandpass(pink.Next(rng), 2100f, 1.6f, ref airIc1, ref airIc2) * Mathf.Exp(-t * 95f) * 0.55f;

            // Мягкий бирюзовый гармонический перелив (квинта D5-A5-E6 без резких пиков)
            float f1 = 587.33f * (1f + 0.008f * Mathf.Exp(-t * 14f));
            float f2 = 880.00f;
            float f3 = 1318.51f;
            float tone = (Mathf.Sin(2f * Mathf.PI * f1 * t) * 0.50f +
                          Mathf.Sin(2f * Mathf.PI * f2 * t) * 0.36f +
                          Mathf.Sin(2f * Mathf.PI * f3 * t) * 0.18f) * env;

            // Воздушный выдох облегчения позади
            float breeze = pink.Next(rng) * Mathf.Exp(-t * 6.5f) * SmoothStep(0.02f, 0.10f, t) * 0.25f;
            outSamples[i] = SvfLowpass(capSnap + tone * 0.72f + breeze, 4800f, 0.707f, ref lpIc1, ref lpIc2);
        }
        return outSamples;
    }

    // Быстрое захлопывание кейса при боевом прерывании
    static float[] SynthesizeCancel(int seed)
    {
        float dur = 0.24f;
        int n = Mathf.RoundToInt(dur * SoundRate);
        var outSamples = new float[n];
        var rng = new System.Random(seed);
        var pink = new PinkNoiseState();
        float bpIc1 = 0f, bpIc2 = 0f;

        for (int i = 0; i < n; i++)
        {
            float t = (float)i / SoundRate;
            float thud = Mathf.Sin(2f * Mathf.PI * Mathf.Lerp(220f, 95f, Mathf.Clamp01(t / 0.07f)) * t) * Mathf.Exp(-t * 36f) * 0.55f;
            float latch = SvfBandpass(pink.Next(rng), 1650f, 1.3f, ref bpIc1, ref bpIc2) * Mathf.Exp(-t * 48f) * 0.65f;
            outSamples[i] = thud + latch;
        }
        return outSamples;
    }

    static void SetupPrefabs(
        GameObject casePrefab, GameObject injectorPrefab,
        Material mistMat, Material sparkMat, Material ringMat, Material ribbonMat,
        AudioClip[] openClips, AudioClip[] applyClips, AudioClip[] completeClips, AudioClip[] cancelClips,
        StringBuilder log)
    {
        var audioSettings = AssetDatabase.LoadAssetAtPath<GameAudioSettings>(AudioSettingsPath)
            ?? throw new FileNotFoundException($"Не найден {AudioSettingsPath}");

        var root = PrefabUtility.LoadPrefabContents(PlayerPrefabPath);
        var medkit = root.GetComponent<SurvivorMedkit>() ?? root.AddComponent<SurvivorMedkit>();
        medkit.enabled = true;
        var so = new SerializedObject(medkit);
        so.FindProperty("useDuration").floatValue = 2.20f;
        so.FindProperty("healFraction").floatValue = 0.795f;
        so.FindProperty("sandboxHealAmount").floatValue = 60f;
        so.FindProperty("sandboxCooldown").floatValue = 2f;
        so.FindProperty("moveSpeedScale").floatValue = 0.85f;
        so.FindProperty("casePrefab").objectReferenceValue = casePrefab;
        so.FindProperty("injectorPrefab").objectReferenceValue = injectorPrefab;
        so.FindProperty("mistMaterial").objectReferenceValue = mistMat;
        so.FindProperty("sparkMaterial").objectReferenceValue = sparkMat;
        so.FindProperty("ringMaterial").objectReferenceValue = ringMat;
        so.FindProperty("ribbonMaterial").objectReferenceValue = ribbonMat;
        so.FindProperty("vfxLightColor").colorValue = new Color(0.24f, 1f, 0.80f, 1f);
        so.FindProperty("audioSettings").objectReferenceValue = audioSettings;
        SetClipArray(so.FindProperty("openClips"), openClips);
        SetClipArray(so.FindProperty("applyClips"), applyClips);
        SetClipArray(so.FindProperty("completeClips"), completeClips);
        SetClipArray(so.FindProperty("cancelClips"), cancelClips);
        so.ApplyModifiedPropertiesWithoutUndo();

        PrefabUtility.SaveAsPrefabAsset(root, PlayerPrefabPath);
        PrefabUtility.UnloadPrefabContents(root);
        log.AppendLine($"{PlayerPrefabPath}: SurvivorMedkit configured");

        var variant = AssetDatabase.LoadAssetAtPath<GameObject>(VariantPrefabPath)
            ?? throw new InvalidOperationException($"Не найден вариант префаба {VariantPrefabPath}");
        var variantMedkit = variant.GetComponent<SurvivorMedkit>()
            ?? throw new InvalidOperationException($"{VariantPrefabPath}: не унаследовал SurvivorMedkit от базового префаба!");
        var vSo = new SerializedObject(variantMedkit);
        if (vSo.FindProperty("casePrefab").objectReferenceValue == null || vSo.FindProperty("mistMaterial").objectReferenceValue == null)
            throw new InvalidOperationException($"{VariantPrefabPath}: оборваны ссылки SurvivorMedkit!");
        log.AppendLine($"{VariantPrefabPath}: inherited SurvivorMedkit intact");
    }

    static void SetClipArray(SerializedProperty prop, AudioClip[] clips)
    {
        prop.arraySize = clips.Length;
        for (int i = 0; i < clips.Length; i++)
            prop.GetArrayElementAtIndex(i).objectReferenceValue = clips[i];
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
        float g = Mathf.Tan(Mathf.PI * Mathf.Clamp(fc, 40f, 16000f) / SoundRate);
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
        float g = Mathf.Tan(Mathf.PI * Mathf.Clamp(fc, 40f, 16000f) / SoundRate);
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

    static void WriteMonoWav(string path, float[] samples, float targetPeak, StringBuilder log)
    {
        int fadeIn = Mathf.RoundToInt(SoundRate * 0.006f);
        int fadeOut = Mathf.RoundToInt(SoundRate * 0.032f);
        float Edge(int idx) => Mathf.Clamp01(idx / (float)Math.Max(1, fadeIn))
                               * Mathf.Clamp01((samples.Length - 1 - idx) / (float)Math.Max(1, fadeOut));

        float peak = 0f;
        for (int i = 0; i < samples.Length; i++)
            peak = Mathf.Max(peak, Mathf.Abs(samples[i]) * Edge(i));
        float gain = peak > 0f ? targetPeak / peak : 1f;

        using var writer = new BinaryWriter(File.Create(path), Encoding.ASCII);
        int bytes = samples.Length * 2;
        writer.Write(Encoding.ASCII.GetBytes("RIFF"));
        writer.Write(36 + bytes);
        writer.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)1);
        writer.Write(SoundRate);
        writer.Write(2 * SoundRate);
        writer.Write((short)2);
        writer.Write((short)16);
        writer.Write(Encoding.ASCII.GetBytes("data"));
        writer.Write(bytes);
        for (int i = 0; i < samples.Length; i++)
            writer.Write((short)Mathf.RoundToInt(Mathf.Clamp(samples[i] * Edge(i) * gain, -1f, 1f) * short.MaxValue));
        log.AppendLine($"sound {path}: {samples.Length * 1000 / SoundRate} ms");
    }
}
