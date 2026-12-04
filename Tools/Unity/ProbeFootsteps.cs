using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;

// Проверка озвучки шагов:
//  1. проверяет, что в GameAudioSettings.asset заполнены все 13 банков (по 6 клипов без null);
//  2. прогоняет 60 шагов по каждому банку и проверяет отсутствие повторов подряд и по предпоследнему клипу;
//  3. проверяет префаб PlayerSurvivor (и живых персонажей в Play Mode): есть CharacterFootsteps,
//     стандартные клипы ThirdPersonController очищены; в Play Mode также печатает текущую поверхность под игроком.
// Запуск: unity command run_script --file Tools/Unity/ProbeFootsteps.cs --project-path "D:\Game Tactick"
public static class ProbeFootsteps
{
    const string AudioSettingsPath = "Assets/Settings/GameAudioSettings.asset";
    const string PrefabPath = "Assets/Characters/Survivor/PlayerSurvivor.prefab";
    const string VariantPath = "Assets/Characters/Survivor/PlayerSurvivor8b8745d5.prefab";

    public static string Main()
    {
        var log = new StringBuilder();
        var settings = AssetDatabase.LoadAssetAtPath<GameAudioSettings>(AudioSettingsPath)
            ?? throw new InvalidOperationException($"Не найден {AudioSettingsPath}");

        if (settings.FootstepVolume <= 0.01f)
            throw new InvalidOperationException($"FootstepVolume равен {settings.FootstepVolume:0.###}: настройки не прогрузились, запусти Tools/Unity/SetupFootsteps.cs");
        if (settings.BotFootstepVolume <= 0.01f)
            throw new InvalidOperationException($"BotFootstepVolume равен {settings.BotFootstepVolume:0.###}: настройки не прогрузились");

        var bankMethod = typeof(GameAudioSettings).GetMethod("BankFor", BindingFlags.Instance | BindingFlags.NonPublic);
        var nextStepMethod = typeof(FootstepBank).GetMethod("NextStep", BindingFlags.Instance | BindingFlags.NonPublic);
        int surfaceCount = Enum.GetValues(typeof(FootstepSurface)).Length;

        foreach (FootstepSurface surface in Enum.GetValues(typeof(FootstepSurface)))
        {
            var bank = (FootstepBank)bankMethod.Invoke(settings, new object[] { surface });
            if (bank.StepClips == null || bank.StepClips.Length < 2)
                throw new InvalidOperationException($"У поверхности {surface} недостаточно вариантов шагов: {bank.StepClips?.Length ?? 0}");
            for (int i = 0; i < bank.StepClips.Length; i++)
                if (bank.StepClips[i] == null)
                    throw new InvalidOperationException($"У поверхности {surface} пустой клип в слоте {i}");

            int lastPlusOne = 0;
            int prevPlusOne = 0;
            AudioClip prevClip = null;
            AudioClip twoBack = null;
            var seen = new HashSet<AudioClip>();
            object[] stepArgs = { lastPlusOne, prevPlusOne };

            for (int step = 0; step < 60; step++)
            {
                var clip = (AudioClip)nextStepMethod.Invoke(bank, stepArgs);
                if (clip == prevClip)
                    throw new InvalidOperationException($"{surface}: повтор клипа подряд на шаге {step}: {clip.name}");
                if (bank.StepClips.Length >= 4 && clip == twoBack)
                    throw new InvalidOperationException($"{surface}: повтор клипа через один шаг на шаге {step}: {clip.name}");
                twoBack = prevClip;
                prevClip = clip;
                seen.Add(clip);
            }

            if (seen.Count != bank.StepClips.Length)
                throw new InvalidOperationException($"{surface}: использованы только {seen.Count} из {bank.StepClips.Length} вариантов");

            log.AppendLine($"{surface}: {bank.StepClips.Length} steps ok, {bank.LandingClips?.Length ?? 0} lands, volume x{bank.VolumeMultiplier:0.00}");
        }

        CheckPrefab(PrefabPath, settings, log);
        if (AssetDatabase.LoadAssetAtPath<GameObject>(VariantPath) != null)
            CheckPrefab(VariantPath, settings, log);

        log.AppendLine($"audio settings ok ({surfaceCount} surfaces, footstepVolume={settings.FootstepVolume:0.00}, bot={settings.BotFootstepVolume:0.00}, walk={settings.WalkVolumeScale:0.00}, sprint={settings.SprintVolumeScale:0.00})");

        if (Application.isPlaying)
        {
            var player = GameObject.Find("PlayerSurvivor") ?? UnityEngine.Object.FindAnyObjectByType<CharacterFootsteps>()?.gameObject;
            if (player != null && player.TryGetComponent<CharacterFootsteps>(out var playerFs))
            {
                var fsSo = new SerializedObject(playerFs);
                var wired = fsSo.FindProperty("audioSettings").objectReferenceValue as GameAudioSettings;
                var listener = UnityEngine.Object.FindAnyObjectByType<AudioListener>();
                var tpc = player.GetComponent<StarterAssets.ThirdPersonController>();
                var resolve = typeof(CharacterFootsteps).GetMethod("ResolveSurface", BindingFlags.Instance | BindingFlags.NonPublic);
                var current = (FootstepSurface)resolve.Invoke(playerFs, new object[] { player.transform.position });
                var emitter = player.transform.Find("FootstepAudio");
                int sources = emitter != null ? emitter.GetComponentsInChildren<AudioSource>().Length : 0;
                log.AppendLine($"play {player.name}: enabled={playerFs.enabled}, grounded={tpc.Grounded}, wired={wired == settings}, " +
                               $"sources={sources}, listener={(listener != null && listener.enabled)}, listenerVol={AudioListener.volume:0.00}, surface={current}");
            }
        }

        return log.ToString();
    }

    static void CheckPrefab(string path, GameAudioSettings settings, StringBuilder log)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path)
            ?? throw new InvalidOperationException($"Не найден префаб {path}");
        var tpc = prefab.GetComponent<StarterAssets.ThirdPersonController>();
        var fs = prefab.GetComponent<CharacterFootsteps>()
            ?? throw new InvalidOperationException($"На {path} отсутствует CharacterFootsteps");
        var fsSo = new SerializedObject(fs);
        if (fsSo.FindProperty("audioSettings").objectReferenceValue != settings)
            throw new InvalidOperationException($"У {path} на CharacterFootsteps не привязан {AudioSettingsPath}");
        if (!fs.enabled)
            throw new InvalidOperationException($"На {path} выключен CharacterFootsteps");
        var animator = prefab.GetComponent<Animator>();
        if (animator.GetBoneTransform(HumanBodyBones.LeftFoot) == null || animator.GetBoneTransform(HumanBodyBones.RightFoot) == null)
            throw new InvalidOperationException($"У {path} аватар не содержит кости LeftFoot/RightFoot");
        if ((tpc.FootstepAudioClips?.Length ?? 0) != 0 || tpc.LandingAudioClip != null)
            throw new InvalidOperationException($"На {path} не очищены стандартные звуки шагов ThirdPersonController");
        log.AppendLine($"prefab {path}: ok");
    }
}
