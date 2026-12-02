using System;
using UnityEngine;

/// <summary>
/// Набор вариантов шагов и опциональных тяжёлых приземлений для одной поверхности.
/// </summary>
[Serializable]
public class FootstepBank
{
    [SerializeField] AudioClip[] stepClips = Array.Empty<AudioClip>();
    [SerializeField] AudioClip[] landingClips = Array.Empty<AudioClip>();
    [Range(0f, 1.5f)] [SerializeField] float volumeMultiplier = 1f;

    public AudioClip[] StepClips => stepClips;
    public AudioClip[] LandingClips => landingClips;
    public float VolumeMultiplier => volumeMultiplier;

    /// <summary>Выбирает вариант шага без повторов подряд и по недавней истории.</summary>
    internal AudioClip NextStep(ref int lastPlusOne, ref int prevPlusOne) =>
        PickNonRepeating(stepClips, ref lastPlusOne, ref prevPlusOne);

    /// <summary>Выбирает звук приземления: выделенный (если задан) или более тяжёлый вариант шага.</summary>
    internal AudioClip NextLanding(ref int lastLandPlusOne, ref int lastStepPlusOne, ref int prevStepPlusOne, out bool dedicatedLanding)
    {
        if (landingClips != null && landingClips.Length > 0)
        {
            dedicatedLanding = true;
            int unusedPrev = 0;
            return PickNonRepeating(landingClips, ref lastLandPlusOne, ref unusedPrev);
        }

        dedicatedLanding = false;
        return PickNonRepeating(stepClips, ref lastStepPlusOne, ref prevStepPlusOne);
    }

    static AudioClip PickNonRepeating(AudioClip[] clips, ref int lastPlusOne, ref int prevPlusOne)
    {
        int count = clips?.Length ?? 0;
        if (count == 0)
            return null;
        if (count == 1)
        {
            lastPlusOne = 1;
            return clips[0];
        }

        int lastIdx = lastPlusOne > 0 && lastPlusOne <= count ? lastPlusOne - 1 : -1;
        // При 4+ клипах исключаем ещё и предпоследний, чтобы не возникал пинг-понг A-B-A-B.
        int prevIdx = count >= 4 && prevPlusOne > 0 && prevPlusOne <= count && prevPlusOne - 1 != lastIdx
            ? prevPlusOne - 1
            : -1;

        int eligible = count - (lastIdx >= 0 ? 1 : 0) - (prevIdx >= 0 ? 1 : 0);
        int pick = UnityEngine.Random.Range(0, eligible);
        int chosen = 0;
        for (int i = 0; i < count; i++)
        {
            if (i == lastIdx || i == prevIdx)
                continue;
            if (pick == 0)
            {
                chosen = i;
                break;
            }
            pick--;
        }

        prevPlusOne = lastPlusOne;
        lastPlusOne = chosen + 1;
        return clips[chosen];
    }
}
