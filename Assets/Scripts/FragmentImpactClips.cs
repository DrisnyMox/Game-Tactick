using System;
using UnityEngine;

/// <summary>Отдельные записи лёгких касаний и тяжёлых падений одного материала.</summary>
[Serializable]
internal sealed class FragmentImpactClips
{
    [SerializeField] AudioClip[] light;
    [SerializeField] AudioClip[] heavy;
    [NonSerialized] int lastLight, lastHeavy;

    internal AudioClip Next(bool hardLanding) => hardLanding
        ? SurfaceImpact.NextSound(heavy, ref lastHeavy)
        : SurfaceImpact.NextSound(light, ref lastLight);
}
