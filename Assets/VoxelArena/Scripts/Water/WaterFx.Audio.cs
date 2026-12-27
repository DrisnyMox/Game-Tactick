using UnityEngine;

/// <summary>Звук всплесков: живые записи шагов и прыжков в воду, у тяжёлого тела ниже тоном. Источники общие на сцену</summary>
public sealed partial class WaterFx
{
    [Header("Звук")]
    [Tooltip("Лёгкий всплеск: пуля, камешек, граната")]
    [SerializeField] AudioClip[] lightSplashes;
    [Tooltip("Столб воды от взрыва, сильно ниже тоном")]
    [SerializeField] AudioClip[] heavySplashes;
    [Tooltip("Прыжок, тело и ствол в воде: удар, уход под воду и опадающие брызги (BuildWaterPlunge.cs)")]
    [SerializeField] AudioClip[] plunges;
    [Range(0f, 1f)] [SerializeField] float splashVolume = 0.55f;
    [Tooltip("Дальше этого всплеск не слышно, м")]
    [Min(5f)] [SerializeField] float hearingRange = 55f;

    const int Voices = 8;
    // Дробь, осыпь и части одного тела падают почти разом: один звук на место
    const float MinGap = 0.09f;
    // У тяжёлого всплеска длинный хвост: таз и грудь одного тела или концы ствола звучат одним падением
    const float HeavyGap = 0.4f;
    const float HeavyPlace = 3f;
    const float SamePlace = 1.6f;

    readonly AudioSource[] voices = new AudioSource[Voices];
    readonly float[] voiceStarts = new float[Voices];
    int lastLight, lastHeavy, lastPlunge;

    /// <summary>Приземление в воду. force 0–1: чем быстрее падал, тем громче и ниже</summary>
    public void PlayPlunge(Vector3 at, float force) =>
        Play(SurfaceImpact.NextSound(plunges, ref lastPlunge), at, Mathf.Lerp(0.5f, 1f, force), Mathf.Lerp(1.1f, 0.88f, force), 0f, true);

    void PlaySplash(Vector3 at, float radius, float speed)
    {
        float weight = Mathf.Clamp01(radius / 0.6f);
        if (weight > 0.28f)
        {
            // Тело человека — вровень с прыжком в воду, ствол — в полную силу
            float loud = Mathf.Lerp(0.5f, 1f, Mathf.InverseLerp(0.25f, 0.45f, weight)) * Mathf.Lerp(0.55f, 1f, Mathf.InverseLerp(0.9f, 8f, speed));
            // Заглушённые соседние точки ствола не сдвигают очередь, иначе одна запись сыграет дважды подряд
            int played = lastPlunge;
            if (!Play(SurfaceImpact.NextSound(plunges, ref lastPlunge), at, loud, Mathf.Lerp(1.05f, 0.72f, weight), 0f, false, HeavyGap, HeavyPlace))
                lastPlunge = played;
            return;
        }
        float volume = Mathf.Lerp(0.45f, 1f, weight) * Mathf.Sqrt(Mathf.InverseLerp(0.3f, 7f, speed));
        Play(SurfaceImpact.NextSound(lightSplashes, ref lastLight), at, volume, Mathf.Lerp(1.25f, 1f, weight * 3f), 0f, false);
    }

    // Столб воды: низкий удар вместе со взрывом и обвал воды следом
    void PlayBlast(Vector3 at, float force)
    {
        Play(SurfaceImpact.NextSound(heavySplashes, ref lastHeavy), at, force, 0.55f, 0.05f, true);
        Play(SurfaceImpact.NextSound(heavySplashes, ref lastHeavy), at, force * 0.8f, 0.72f, 0.85f, true);
    }

    bool Play(AudioClip clip, Vector3 at, float volume, float pitch, float delay, bool important, float gap = MinGap, float place = SamePlace)
    {
        if (volume < 0.03f || !InRange(at, hearingRange))
            return false;
        int slot = -1, oldest = 0;
        for (int i = 0; i < Voices; i++)
        {
            var voice = voices[i];
            if (voice == null || !voice.isPlaying)
            {
                slot = slot < 0 ? i : slot;
                continue;
            }
            if (!important && Time.time - voiceStarts[i] < gap && (voice.transform.position - at).sqrMagnitude < place * place)
                return false;
            if (voiceStarts[i] < voiceStarts[oldest])
                oldest = i;
        }
        if (slot < 0)
        {
            if (!important)
                return false;
            slot = oldest;
        }

        var source = voices[slot];
        if (source == null)
        {
            var emitter = new GameObject("Splash voice");
            emitter.transform.SetParent(transform, false);
            source = voices[slot] = emitter.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.spatialBlend = 1f;
            source.dopplerLevel = 0f;
            source.rolloffMode = AudioRolloffMode.Linear;
            source.maxDistance = hearingRange;
            source.minDistance = 3f;
            source.priority = 150;
        }
        source.transform.position = at;
        source.clip = clip;
        source.volume = splashVolume * volume;
        source.pitch = pitch * Random.Range(0.95f, 1.05f);
        source.PlayDelayed(delay);
        voiceStarts[slot] = Time.time;
        return true;
    }
}
