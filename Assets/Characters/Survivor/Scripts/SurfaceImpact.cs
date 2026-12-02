using System;
using UnityEngine;

/// <summary>Эффект и звуки попадания в поверхность одного вида (настройка SurvivorShooter)</summary>
[Serializable]
public struct SurfaceImpact
{
    [SerializeField] HitSurface surface;
    [Tooltip("Префаб эффекта в точке попадания: живёт impactLifetime секунд")]
    [SerializeField] GameObject effect;
    [Tooltip("Масштаб эффекта: 1 - как в префабе")]
    [SerializeField] float scale;
    [Tooltip("Звук попадания: каждый раз случайный из списка, звучит в точке попадания")]
    [SerializeField] AudioClip[] sounds;
    [Range(0f, 1f)] [SerializeField] float volume;
    [NonSerialized] int lastSoundPlusOne;

    public HitSurface Surface => surface;
    public GameObject Effect => effect;
    public float Scale => scale;
    public AudioClip[] Sounds => sounds;
    public float Volume => volume;

    // Ноль до первого выстрела. Все дубли имеют одинаковый шанс, кроме только что прозвучавшего.
    public AudioClip NextSound() => NextSound(sounds, ref lastSoundPlusOne);

    internal static AudioClip NextSound(AudioClip[] sounds, ref int lastSoundPlusOne)
    {
        int count = sounds?.Length ?? 0;
        if (count == 0)
            return null;
        bool skipLast = count > 1 && lastSoundPlusOne > 0 && lastSoundPlusOne <= count;
        int index = UnityEngine.Random.Range(0, skipLast ? count - 1 : count);
        if (skipLast && index >= lastSoundPlusOne - 1)
            index++;
        lastSoundPlusOne = index + 1;
        return sounds[index];
    }

    // Эти же три группы используют отскоки гранат и префабы со старой таблицей попаданий.
    public static HitSurface FamilyOf(HitSurface surface) => surface switch
    {
        HitSurface.Sand or HitSurface.Grass or HitSurface.Snow => HitSurface.Soft,
        HitSurface.Foliage => HitSurface.Wood,
        HitSurface.Masonry or HitSurface.Ore or HitSurface.Metal or HitSurface.Rust or HitSurface.Tech => HitSurface.Hard,
        _ => surface,
    };
}
