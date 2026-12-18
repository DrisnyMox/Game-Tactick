using System;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

// Настраивает два боковых сальто (обратная пара к Jedi Academy):
//  1. импортирует SideFlipLeft/Right.fbx (компактная группировка) и AerialFlipLeft/Right.fbx (прямое «солнышко»)
//     как Humanoid с аватаром модели игрока (20261121003938_8b8745d5.fbx) и запечённой позой;
//  2. добавляет все 4 состояния и параметры в Assets/Characters/Survivor/Animations/SurvivorShooter.controller,
//     деля слои Rifle (руки+IK) и Rifle Torso (корпус+голова);
//  3. обновляет SurvivorAcrobatics на PlayerSurvivor.prefab и проверяет наследование у PlayerSurvivor8b8745d5.prefab.
// Повторный запуск безопасен.
// Запуск: unity command run_script --file Tools/Unity/SetupSideFlip.cs --project-path "E:\LAB\W10\Game Tactick"
public static class SetupSideFlip
{
    const string BodyModelPath = "Assets/Models/20261121003938_8b8745d5.fbx";
    const string AnimFolder = "Assets/Characters/Survivor/Animations/";
    const string ArmsMaskPath = AnimFolder + "SurvivorRifleArms.mask";
    const string TorsoMaskPath = AnimFolder + "SurvivorRifleTorso.mask";
    const string ControllerPath = AnimFolder + "SurvivorShooter.controller";
    const string PlayerPrefabPath = "Assets/Characters/Survivor/PlayerSurvivor.prefab";
    const string VariantPrefabPath = "Assets/Characters/Survivor/PlayerSurvivor8b8745d5.prefab";
    const string AudioSettingsPath = "Assets/Settings/GameAudioSettings.asset";
    const string SoundFolder = "Assets/Audio/Generated";
    const int SoundRate = 44100;
    const int WhooshVariants = 3;
    const float DefaultFlipSpeed = 0.90f;

    static readonly (string name, Vector3 offset)[] FlipSpecs =
    {
        ("SideFlipLeft", new Vector3(-280f, 120f)),
        ("SideFlipRight", new Vector3(280f, 120f)),
        ("AerialFlipLeft", new Vector3(-280f, 220f)),
        ("AerialFlipRight", new Vector3(280f, 220f)),
        ("BackFlip", new Vector3(0f, 260f)),
        ("FrontFlipLayout", new Vector3(-240f, 340f)),
        ("FrontFlipScissor", new Vector3(0f, 340f)),
        ("FrontFlipTwist", new Vector3(240f, 340f)),
    };

    public static string Main()
    {
        var log = new StringBuilder();
        AssetDatabase.Refresh();

        var bodyImporter = (ModelImporter)AssetImporter.GetAtPath(BodyModelPath)
            ?? throw new InvalidOperationException($"Нет ModelImporter для {BodyModelPath}");

        var bodyGo = AssetDatabase.LoadAssetAtPath<GameObject>(BodyModelPath)
            ?? throw new InvalidOperationException($"Нет модели тела {BodyModelPath}");
        var bodyHips = bodyGo.GetComponentsInChildren<Transform>(true).Single(t => t.name == "Hips");
        var bodyBones = bodyHips.GetComponentsInChildren<Transform>(true)
            .ToDictionary(t => t.name, t => t);

        var clips = FlipSpecs.ToDictionary(
            s => s.name,
            s => ImportFlipClip(AnimFolder + s.name + ".fbx", s.name, bodyImporter.globalScale, bodyBones, log));

        var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath)
            ?? throw new InvalidOperationException($"Не найден контроллер {ControllerPath}");
        UpdateController(controller, clips, log);

        var (sideWhooshes, aerialWhooshes, backWhooshes, frontWhooshes) = BuildFlipWhooshClips(log);
        SetupPrefab(sideWhooshes, aerialWhooshes, backWhooshes, frontWhooshes, log);
        AssetDatabase.SaveAssets();
        return log.ToString();
    }

    static AnimationClip ImportFlipClip(string fbxPath, string clipName, float globalScale,
        System.Collections.Generic.Dictionary<string, Transform> bodyBones, StringBuilder log)
    {
        if (!File.Exists(fbxPath))
            throw new FileNotFoundException($"Не найден FBX анимации: {fbxPath}. Запусти Tools/Blender/create_side_flip.py");

        var importer = (ModelImporter)AssetImporter.GetAtPath(fbxPath)
            ?? throw new InvalidOperationException($"Нет ModelImporter для {fbxPath}");

        bool alreadyConfigured = importer.animationType == ModelImporterAnimationType.Human
            && Mathf.Approximately(importer.globalScale, globalScale)
            && importer.useFileScale
            && importer.clipAnimations.Length > 0
            && importer.clipAnimations[0].name == clipName
            && importer.clipAnimations[0].lockRootRotation
            && importer.clipAnimations[0].lockRootHeightY
            && importer.clipAnimations[0].lockRootPositionXZ
            && importer.defaultClipAnimations.Length > 0
            && Mathf.Approximately(importer.clipAnimations[0].lastFrame, importer.defaultClipAnimations[0].lastFrame);

        if (!alreadyConfigured)
        {
            importer.globalScale = globalScale;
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
            // Берём локальные углы и позиции костей от Hips и ниже из эталонной T-позы BodyModelPath,
            // чтобы стартовый присед кадра 0 в FBX не занижал сгибы колен и позвоночника при ретаргете Humanoid.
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
                throw new InvalidOperationException($"{fbxPath}: в FBX не найдено анимационных клипов");

            for (int i = 0; i < clipInfos.Length; i++)
            {
                var info = clipInfos[i];
                info.name = clipName;
                info.loopTime = false;
                info.loopPose = false;
                // Движение корня в мире ведёт CharacterController (SurvivorAcrobatics), а наклон/высота позы остаются на Hips.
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

        log.AppendLine($"clip {clip.name}: length={clip.length:0.00}s, human={clip.humanMotion}, fps={clip.frameRate:0}, globalScale={importer.globalScale}, fileScale={importer.fileScale}, useFileScale={importer.useFileScale}");
        foreach (var b in AnimationUtility.GetCurveBindings(clip))
        {
            if (b.propertyName.StartsWith("RootT.") || b.propertyName.StartsWith("RootQ."))
            {
                var c = AnimationUtility.GetEditorCurve(clip, b);
                log.AppendLine($"  {b.propertyName}: t0={c.Evaluate(0f):F3} mid={c.Evaluate(clip.length * 0.5f):F3} end={c.Evaluate(clip.length):F3}");
            }
        }
        return clip;
    }

    public static void UpdateController(AnimatorController controller,
        System.Collections.Generic.IReadOnlyDictionary<string, AnimationClip> clips, StringBuilder log)
    {
        EnsureParameter(controller, "SideFlipping", AnimatorControllerParameterType.Bool);
        EnsureParameter(controller, "FlipMirror", AnimatorControllerParameterType.Bool);
        EnsureFloatParameter(controller, "SideFlipSpeed", DefaultFlipSpeed);

        var baseSm = controller.layers[0].stateMachine;
        var locomotion = baseSm.states.Single(s => s.state.name == "Idle Walk Run Blend").state;
        var aimStrafe = baseSm.states.Single(s => s.state.name == "Aim Strafe").state;
        var inAir = baseSm.states.Single(s => s.state.name == "InAir").state;
        var jumpLand = baseSm.states.FirstOrDefault(s => s.state.name == "JumpLand").state;
        var locomotionPos = baseSm.states.Single(s => s.state.name == "Idle Walk Run Blend").position;

        // Разрешаем триггеру AnyState прерывать активные переходы ходьбы/посадки для плавного бленда без скачка позы.
        foreach (var st in new[] { locomotion, aimStrafe, jumpLand })
        {
            if (st == null)
                continue;
            foreach (var tr in st.transitions)
                tr.interruptionSource = TransitionInterruptionSource.SourceThenDestination;
        }

        foreach (var spec in FlipSpecs)
        {
            EnsureParameter(controller, spec.name, AnimatorControllerParameterType.Trigger);
            RemoveStateAndTransitions(baseSm, spec.name);
            AddFlipState(baseSm, spec.name, clips[spec.name], spec.name, locomotionPos + spec.offset, locomotion, aimStrafe, inAir);
        }

        EnsureRifleTorsoSplit(controller, log);

        EditorUtility.SetDirty(controller);
        log.AppendLine($"controller {AssetDatabase.GetAssetPath(controller)}: updated {string.Join(", ", FlipSpecs.Select(s => s.name))} (param SideFlipSpeed={DefaultFlipSpeed:0.00})");
    }

    static AvatarMask BuildHumanoidMask(string assetPath, bool torsoAndHead, bool armsAndHands)
    {
        var mask = new AvatarMask();
        for (int i = 0; i < (int)AvatarMaskBodyPart.LastBodyPart; i++)
        {
            var part = (AvatarMaskBodyPart)i;
            bool torso = part is AvatarMaskBodyPart.Body or AvatarMaskBodyPart.Head;
            bool arms = part is AvatarMaskBodyPart.LeftArm or AvatarMaskBodyPart.RightArm
                or AvatarMaskBodyPart.LeftFingers or AvatarMaskBodyPart.RightFingers
                or AvatarMaskBodyPart.LeftHandIK or AvatarMaskBodyPart.RightHandIK;
            mask.SetHumanoidBodyPartActive(part, (torsoAndHead && torso) || (armsAndHands && arms));
        }
        AssetDatabase.DeleteAsset(assetPath);
        AssetDatabase.CreateAsset(mask, assetPath);
        return mask;
    }

    static void EnsureRifleTorsoSplit(AnimatorController controller, StringBuilder log)
    {
        var armsMask = BuildHumanoidMask(ArmsMaskPath, torsoAndHead: false, armsAndHands: true);
        var torsoMask = BuildHumanoidMask(TorsoMaskPath, torsoAndHead: true, armsAndHands: false);

        int existingTorso = Array.FindIndex(controller.layers, l => l.name == "Rifle Torso");
        if (existingTorso >= 0)
            controller.RemoveLayer(existingTorso);

        var rifleIdx = Array.FindIndex(controller.layers, l => l.name == "Rifle");
        if (rifleIdx < 0)
            throw new InvalidOperationException("В контроллере отсутствует слой Rifle");

        var layers = controller.layers;
        layers[rifleIdx].avatarMask = armsMask;
        controller.layers = layers;

        var srcSm = controller.layers[rifleIdx].stateMachine;
        controller.AddLayer("Rifle Torso");
        layers = controller.layers;
        var torsoLayer = layers[^1];
        torsoLayer.defaultWeight = 1f;
        torsoLayer.avatarMask = torsoMask;
        torsoLayer.blendingMode = AnimatorLayerBlendingMode.Override;
        controller.layers = layers;

        var dstSm = torsoLayer.stateMachine;
        var stateMap = new System.Collections.Generic.Dictionary<AnimatorState, AnimatorState>();
        foreach (var child in srcSm.states)
        {
            var src = child.state;
            var dst = dstSm.AddState(src.name, child.position);
            dst.motion = src.motion;
            dst.speed = src.speed;
            dst.speedParameter = src.speedParameter;
            dst.speedParameterActive = src.speedParameterActive;
            stateMap[src] = dst;
        }
        if (srcSm.defaultState != null && stateMap.TryGetValue(srcSm.defaultState, out var defState))
            dstSm.defaultState = defState;

        foreach (var child in srcSm.states)
        {
            var src = child.state;
            var dst = stateMap[src];
            foreach (var st in src.transitions)
            {
                if (st.destinationState == null || !stateMap.TryGetValue(st.destinationState, out var dstTarget))
                    continue;
                CopyTransition(st, dst.AddTransition(dstTarget));
            }
        }
        foreach (var any in srcSm.anyStateTransitions)
        {
            if (any.destinationState == null || !stateMap.TryGetValue(any.destinationState, out var dstTarget))
                continue;
            CopyTransition(any, dstSm.AddAnyStateTransition(dstTarget));
        }

        log.AppendLine($"controller: split Rifle (arms) + Rifle Torso (body+head), layers={controller.layers.Length}");
    }

    static void CopyTransition(AnimatorStateTransition src, AnimatorStateTransition dst)
    {
        dst.hasExitTime = src.hasExitTime;
        dst.exitTime = src.exitTime;
        dst.duration = src.duration;
        dst.canTransitionToSelf = src.canTransitionToSelf;
        foreach (var c in src.conditions)
            dst.AddCondition(c.mode, c.threshold, c.parameter);
    }

    static AnimatorState AddFlipState(AnimatorStateMachine sm, string stateName, AnimationClip clip, string triggerParam,
        Vector3 position, AnimatorState locomotion, AnimatorState aimStrafe, AnimatorState inAir)
    {
        var state = sm.AddState(stateName, position);
        state.motion = clip;
        state.speed = 1f;
        state.speedParameter = "SideFlipSpeed";
        state.speedParameterActive = true;
        bool mirrorSupported = stateName == "BackFlip" || stateName.StartsWith("FrontFlip", StringComparison.Ordinal);
        state.mirrorParameterActive = mirrorSupported;
        state.mirrorParameter = mirrorSupported ? "FlipMirror" : string.Empty;

        var enter = sm.AddAnyStateTransition(state);
        enter.hasExitTime = false;
        enter.hasFixedDuration = true;
        enter.duration = 0.045f;
        // Разрешаем прерывать переход выхода (например BackFlip -> Idle) при быстрой цепочке того же сальто.
        enter.canTransitionToSelf = true;
        enter.AddCondition(AnimatorConditionMode.If, 0f, triggerParam);

        var toLocomotion = state.AddTransition(locomotion);
        toLocomotion.hasExitTime = false;
        toLocomotion.duration = 0.16f;
        toLocomotion.interruptionSource = TransitionInterruptionSource.SourceThenDestination;
        toLocomotion.AddCondition(AnimatorConditionMode.IfNot, 0f, "SideFlipping");
        toLocomotion.AddCondition(AnimatorConditionMode.If, 0f, "Grounded");
        toLocomotion.AddCondition(AnimatorConditionMode.IfNot, 0f, "Aiming");

        var toAimStrafe = state.AddTransition(aimStrafe);
        toAimStrafe.hasExitTime = false;
        toAimStrafe.duration = 0.16f;
        toAimStrafe.interruptionSource = TransitionInterruptionSource.SourceThenDestination;
        toAimStrafe.AddCondition(AnimatorConditionMode.IfNot, 0f, "SideFlipping");
        toAimStrafe.AddCondition(AnimatorConditionMode.If, 0f, "Grounded");
        toAimStrafe.AddCondition(AnimatorConditionMode.If, 0f, "Aiming");

        var toInAir = state.AddTransition(inAir);
        toInAir.hasExitTime = false;
        toInAir.duration = 0.14f;
        toInAir.interruptionSource = TransitionInterruptionSource.SourceThenDestination;
        toInAir.AddCondition(AnimatorConditionMode.IfNot, 0f, "SideFlipping");
        toInAir.AddCondition(AnimatorConditionMode.IfNot, 0f, "Grounded");

        return state;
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
        sm.RemoveState(existing);
    }

    static void SetupPrefab(AudioClip[] sideWhooshes, AudioClip[] aerialWhooshes, AudioClip[] backWhooshes,
        AudioClip[] frontWhooshes, StringBuilder log)
    {
        var audioSettings = AssetDatabase.LoadAssetAtPath<GameAudioSettings>(AudioSettingsPath)
            ?? throw new FileNotFoundException($"Не найден {AudioSettingsPath}");
        EditorUtility.SetDirty(audioSettings);

        var root = PrefabUtility.LoadPrefabContents(PlayerPrefabPath);
        var acrobatics = root.GetComponent<SurvivorAcrobatics>() ?? root.AddComponent<SurvivorAcrobatics>();
        acrobatics.enabled = true;
        var so = new SerializedObject(acrobatics);
        so.FindProperty("playbackSpeed").floatValue = DefaultFlipSpeed;
        so.FindProperty("takeoffDuration").floatValue = 0.10f;
        so.FindProperty("flipDuration").floatValue = 0.64f;
        so.FindProperty("flipHeight").floatValue = 1.12f;
        so.FindProperty("flipGravity").floatValue = -23.5f;
        so.FindProperty("flipSpeed").floatValue = 7.6f;
        so.FindProperty("aerialDuration").floatValue = 0.72f;
        so.FindProperty("aerialHeight").floatValue = 1.24f;
        so.FindProperty("aerialGravity").floatValue = -21.5f;
        so.FindProperty("aerialSpeed").floatValue = 8.0f;
        so.FindProperty("backDuration").floatValue = 0.72f;
        so.FindProperty("backHeight").floatValue = 1.28f;
        so.FindProperty("backGravity").floatValue = -21.0f;
        so.FindProperty("backSpeed").floatValue = 6.6f;
        so.FindProperty("frontDuration").floatValue = 0.72f;
        so.FindProperty("frontHeight").floatValue = 1.28f;
        so.FindProperty("frontGravity").floatValue = -21.0f;
        so.FindProperty("frontSpeed").floatValue = 7.4f;
        so.FindProperty("minAirTime").floatValue = 0.14f;
        so.FindProperty("cooldown").floatValue = 0.12f;
        so.FindProperty("jumpBufferTime").floatValue = 0.20f;
        so.FindProperty("animNoiseAmount").floatValue = 1.0f;
        so.FindProperty("legSwapChance").floatValue = 0.65f;
        so.FindProperty("audioSettings").objectReferenceValue = audioSettings;
        SetClipArray(so.FindProperty("sideFlipClips"), sideWhooshes);
        SetClipArray(so.FindProperty("aerialFlipClips"), aerialWhooshes);
        SetClipArray(so.FindProperty("backFlipClips"), backWhooshes);
        SetClipArray(so.FindProperty("frontFlipClips"), frontWhooshes);
        so.ApplyModifiedPropertiesWithoutUndo();
        PrefabUtility.SaveAsPrefabAsset(root, PlayerPrefabPath);
        PrefabUtility.UnloadPrefabContents(root);
        log.AppendLine($"prefab {PlayerPrefabPath}: SurvivorAcrobatics updated (1x base + playbackSpeed={DefaultFlipSpeed:0.00}, whoosh={sideWhooshes.Length}+{aerialWhooshes.Length}+{backWhooshes.Length}+{frontWhooshes.Length})");

        var variant = AssetDatabase.LoadAssetAtPath<GameObject>(VariantPrefabPath);
        if (variant != null && variant.GetComponent<SurvivorAcrobatics>() == null)
            throw new InvalidOperationException($"Вариант {VariantPrefabPath} не унаследовал SurvivorAcrobatics");
        log.AppendLine($"variant {VariantPrefabPath}: SurvivorAcrobatics inherited");
    }

    static void SetClipArray(SerializedProperty prop, AudioClip[] clips)
    {
        prop.arraySize = clips.Length;
        for (int i = 0; i < clips.Length; i++)
            prop.GetArrayElementAtIndex(i).objectReferenceValue = clips[i];
    }

    enum WhooshProfile { Compact, Aerial, Back, Front }

    static (AudioClip[] side, AudioClip[] aerial, AudioClip[] back, AudioClip[] front) BuildFlipWhooshClips(StringBuilder log)
    {
        Directory.CreateDirectory(SoundFolder);
        var side = new AudioClip[WhooshVariants];
        var aerial = new AudioClip[WhooshVariants];
        var back = new AudioClip[WhooshVariants];
        var front = new AudioClip[WhooshVariants];
        int[] sideSeeds = { 101, 113, 127 };
        int[] aerialSeeds = { 11, 23, 37 };
        int[] backSeeds = { 211, 223, 239 };
        int[] frontSeeds = { 307, 317, 331 };

        for (int i = 0; i < WhooshVariants; i++)
        {
            string sidePath = $"{SoundFolder}/SideFlipWhoosh_{i + 1}.wav";
            side[i] = EnsureWhooshClip(sidePath, WhooshProfile.Compact, sideSeeds[i], i, 0.78f, log);

            string aerialPath = $"{SoundFolder}/AerialFlipWhoosh_{i + 1}.wav";
            aerial[i] = EnsureWhooshClip(aerialPath, WhooshProfile.Aerial, aerialSeeds[i], i, 0.82f, log);

            string backPath = $"{SoundFolder}/BackFlipWhoosh_{i + 1}.wav";
            back[i] = EnsureWhooshClip(backPath, WhooshProfile.Back, backSeeds[i], i, 0.80f, log);

            string frontPath = $"{SoundFolder}/FrontFlipWhoosh_{i + 1}.wav";
            front[i] = EnsureWhooshClip(frontPath, WhooshProfile.Front, frontSeeds[i], i, 0.81f, log);
        }
        return (side, aerial, back, front);
    }

    static AudioClip EnsureWhooshClip(string path, WhooshProfile profile, int seed, int variant, float targetPeak, StringBuilder log)
    {
        var existing = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
        if (existing != null)
            return existing;
        WriteMonoWav(path, SynthesizeFlipWhoosh(profile, seed, variant), targetPeak, log);
        return ImportWhooshClip(path);
    }

    static AudioClip ImportWhooshClip(string path)
    {
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
        var importer = (AudioImporter)AssetImporter.GetAtPath(path);
        importer.forceToMono = true;
        var settings = importer.defaultSampleSettings;
        settings.loadType = AudioClipLoadType.DecompressOnLoad;
        settings.compressionFormat = AudioCompressionFormat.Vorbis;
        settings.quality = 0.7f;
        settings.sampleRateSetting = AudioSampleRateSetting.PreserveSampleRate;
        importer.defaultSampleSettings = settings;
        importer.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<AudioClip>(path)
            ?? throw new FileNotFoundException($"Не удалось импортировать клип {path}");
    }

    readonly struct WhooshTimbre
    {
        public readonly float baseDur, attackEnd, releaseStart;
        public readonly float bodyHzBase, bodyHzSpan, bodyGain;
        public readonly float coreHzBase, coreHzSpan, coreQ, coreGain;
        public readonly float clothHzBase, clothHzSpan, clothQ, clothGain;
        public readonly float lowpassHz, thumpStartHz, thumpEndHz, thumpDecay, thumpGain;

        public WhooshTimbre(
            float baseDur, float attackEnd, float releaseStart,
            float bodyHzBase, float bodyHzSpan, float bodyGain,
            float coreHzBase, float coreHzSpan, float coreQ, float coreGain,
            float clothHzBase, float clothHzSpan, float clothQ, float clothGain,
            float lowpassHz, float thumpStartHz, float thumpEndHz, float thumpDecay, float thumpGain)
        {
            this.baseDur = baseDur; this.attackEnd = attackEnd; this.releaseStart = releaseStart;
            this.bodyHzBase = bodyHzBase; this.bodyHzSpan = bodyHzSpan; this.bodyGain = bodyGain;
            this.coreHzBase = coreHzBase; this.coreHzSpan = coreHzSpan; this.coreQ = coreQ; this.coreGain = coreGain;
            this.clothHzBase = clothHzBase; this.clothHzSpan = clothHzSpan; this.clothQ = clothQ; this.clothGain = clothGain;
            this.lowpassHz = lowpassHz;
            this.thumpStartHz = thumpStartHz; this.thumpEndHz = thumpEndHz;
            this.thumpDecay = thumpDecay; this.thumpGain = thumpGain;
        }
    }

    static WhooshTimbre TimbreFor(WhooshProfile profile) => profile switch
    {
        WhooshProfile.Compact => new WhooshTimbre(
            0.59f, 0.07f, 0.48f,
            155f, 155f, 0.62f,
            215f, 375f, 1.00f, 1.05f,
            740f, 1080f, 1.05f, 0.42f,
            3800f, 82f, 44f, 0.036f, 0.14f),
        // Переднее сальто: чуть быстрее атака, острее «режущая» середина и чуть светлее шелест ткани.
        WhooshProfile.Front => new WhooshTimbre(
            0.74f, 0.065f, 0.52f,
            145f, 145f, 0.50f,
            225f, 395f, 1.08f, 1.04f,
            820f, 1130f, 1.12f, 0.52f,
            3950f, 94f, 50f, 0.030f, 0.14f),
        // Заднее сальто: отдельный глубокий характер — плотное низкое давление воздуха, приглушённая ткань и мощный толчок.
        WhooshProfile.Back => new WhooshTimbre(
            0.78f, 0.11f, 0.55f,
            95f, 105f, 0.96f,
            125f, 185f, 0.78f, 1.02f,
            410f, 550f, 0.85f, 0.28f,
            2500f, 74f, 35f, 0.052f, 0.24f),
        _ => new WhooshTimbre(
            0.76f, 0.10f, 0.54f,
            135f, 130f, 0.62f,
            180f, 310f, 0.90f, 1.05f,
            620f, 900f, 1.05f, 0.42f,
            3400f, 82f, 44f, 0.036f, 0.14f),
    };

    // Синтез живого аэродинамического свиста (ветра + ткани/снаряжения) без синтетического металлического призвука:
    // - три независимых источника розового/коричневого шума (Пол Келлет);
    // - TPT State-Variable фильтры с параметрическим тембром (WhooshTimbre) под каждый вид сальто;
    // - мягкая огибающая отрыва в начале, турбулентное колыхание ткани и плавный хвост до касания земли.
    static float[] SynthesizeFlipWhoosh(WhooshProfile profile, int seed, int variantIdx)
    {
        WhooshTimbre p = TimbreFor(profile);
        float dur = p.baseDur + (variantIdx - 1) * 0.02f;
        int count = Mathf.RoundToInt(dur * SoundRate);
        var outSamples = new float[count];
        float variantPitch = 1f + (variantIdx - 1) * 0.055f;

        var rngCore = new System.Random(seed);
        var rngCloth = new System.Random(seed * 17 + 5);
        var rngMod = new System.Random(seed * 31 + 9);

        var pinkCore = new PinkNoiseState();
        var pinkCloth = new PinkNoiseState();
        float brownAir = 0f;
        float modSmooth1 = 0f, modSmooth2 = 0f;

        float svfBodyIc1 = 0f, svfBodyIc2 = 0f;
        float svfCoreIc1 = 0f, svfCoreIc2 = 0f;
        float svfClothIc1 = 0f, svfClothIc2 = 0f;
        float svfWarmIc1 = 0f, svfWarmIc2 = 0f;

        for (int i = 0; i < count; i++)
        {
            float t = (float)i / SoundRate;
            float u = t / dur;

            // Органическая асимметричная турбулентность для модуляции потока ветра и ткани.
            float m1 = (float)rngMod.NextDouble() * 2f - 1f;
            float m2 = (float)rngMod.NextDouble() * 2f - 1f;
            modSmooth1 += 0.0022f * (m1 - modSmooth1); // ~15 Гц непериодические порывы
            modSmooth2 += 0.0055f * (m2 - modSmooth2); // ~38 Гц колыхание ткани
            float gustMod = Mathf.Clamp(1f + modSmooth1 * 1.45f, 0.72f, 1.28f);
            float flutterMod = Mathf.Clamp(0.84f + modSmooth2 * 2.1f, 0.56f, 1.15f);

            // Огибающая потока под форму прыжка.
            float attack = SmoothStep(0f, p.attackEnd, u);
            float release = 1f - SmoothStep(p.releaseStart, 0.98f, u);
            float sweepShape = profile switch
            {
                WhooshProfile.Aerial => 0.70f + 0.38f * Mathf.Exp(-((u - 0.30f) * (u - 0.30f)) / 0.017f)
                                              + 0.24f * Mathf.Exp(-((u - 0.58f) * (u - 0.58f)) / 0.021f),
                WhooshProfile.Back => 0.68f + 0.44f * Mathf.Exp(-((u - 0.38f) * (u - 0.38f)) / 0.032f)
                                            + 0.20f * Mathf.Exp(-((u - 0.69f) * (u - 0.69f)) / 0.016f),
                WhooshProfile.Front => 0.72f + 0.46f * Mathf.Exp(-((u - 0.24f) * (u - 0.24f)) / 0.015f)
                                             + 0.25f * Mathf.Exp(-((u - 0.55f) * (u - 0.55f)) / 0.014f),
                _ => 0.74f + 0.44f * Mathf.Exp(-((u - 0.26f) * (u - 0.26f)) / 0.015f),
            };
            float flow = attack * release * sweepShape * gustMod;

            float nCore = pinkCore.Next(rngCore);
            float nCloth = pinkCloth.Next(rngCloth);
            brownAir += 0.028f * (nCore - brownAir);

            // 1. Низкое давление воздуха тела.
            float bodyHz = p.bodyHzBase * variantPitch + p.bodyHzSpan * sweepShape * 0.55f;
            float bodyAir = SvfBandpass(brownAir * 3.2f, bodyHz, 0.75f, ref svfBodyIc1, ref svfBodyIc2);

            // 2. Основной аэродинамический свист ветра (широкая форманта, без свистящего пика).
            float coreHz = p.coreHzBase * variantPitch + p.coreHzSpan * Mathf.Clamp01((sweepShape - 0.55f) * 1.25f);
            float coreRush = SvfBandpass(nCore, coreHz, p.coreQ, ref svfCoreIc1, ref svfCoreIc2);

            // 3. Шуршание одежды/экипировки в потоке воздуха.
            float clothHz = p.clothHzBase * variantPitch + p.clothHzSpan * Mathf.Clamp01((sweepShape - 0.5f) * 1.15f);
            float clothSwish = SvfBandpass(nCloth, clothHz, p.clothQ, ref svfClothIc1, ref svfClothIc2) * flutterMod;

            // 4. Толчок отрыва от опоры.
            float thumpFreq = Mathf.Lerp(p.thumpStartHz, p.thumpEndHz, Mathf.Clamp01(t / 0.09f));
            float pushOff = Mathf.Sin(2f * Mathf.PI * thumpFreq * t) * Mathf.Clamp01(t / 0.008f) * Mathf.Exp(-t / p.thumpDecay);

            float mix = flow * (p.bodyGain * bodyAir + p.coreGain * coreRush + p.clothGain * clothSwish) + p.thumpGain * pushOff;

            // Тёплый общий спад верхов (настраиваемый под стиль), убирает цифровой «песок».
            outSamples[i] = SvfLowpass(mix, p.lowpassHz, 0.707f, ref svfWarmIc1, ref svfWarmIc2);
        }

        return outSamples;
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
        int fadeIn = Mathf.RoundToInt(SoundRate * 0.008f);
        int fadeOut = Mathf.RoundToInt(SoundRate * 0.045f);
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
