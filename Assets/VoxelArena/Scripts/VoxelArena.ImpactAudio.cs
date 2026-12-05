using Unity.Mathematics;
using UnityEngine;

/// <summary>Пространственные звуки столкновений: источники живут на арене, даже если сам обломок уже вернулся в пул.</summary>
public partial class VoxelArena
{
    internal const float MinImpactSpeed = 0.8f;
    const float ImpactRange = 45f;
    const int DebrisImpactVoices = 2;
    const int FragmentImpactVoices = 6;
    const int TimberImpactVoices = 2;
    const int MaxImpactVoices = DebrisImpactVoices + FragmentImpactVoices + TimberImpactVoices;
    // У дерева и его кроны одна звуковая перспектива; для главного удара ствола затухание начинается дальше (камера за спиной игрока).
    static readonly AnimationCurve TreeDistanceGain = new(
        new Keyframe(0f, 1f), new Keyframe(3f / ImpactRange, 1f),
        new Keyframe(7f / ImpactRange, 0.66f), new Keyframe(14f / ImpactRange, 0.36f),
        new Keyframe(26f / ImpactRange, 0.16f), new Keyframe(36f / ImpactRange, 0.07f),
        new Keyframe(1f, 0f));
    static readonly AnimationCurve TimberDistanceGain = new(
        new Keyframe(0f, 1f), new Keyframe(10f / ImpactRange, 1f),
        new Keyframe(16f / ImpactRange, 0.78f), new Keyframe(25f / ImpactRange, 0.46f),
        new Keyframe(36f / ImpactRange, 0.16f), new Keyframe(1f, 0f));
    readonly AudioSource[] impactVoices = new AudioSource[MaxImpactVoices];
    readonly float[] impactStarts = new float[MaxImpactVoices];
    readonly float[] impactEnergies = new float[MaxImpactVoices];
    readonly bool[] groundThuds = new bool[MaxImpactVoices];

    /// <summary>Запись решений по звуку удара ствола о землю. Задаёт проба ProbeTreeFallAudio, в игре не задана.</summary>
    internal System.Action<string> TimberAudioLog;

    internal bool FragmentAudioEnabled => audioSettings != null && audioSettings.FragmentImpactVolume > 0f && !IsGenerating;

    internal bool InImpactRange(Vector3 point)
    {
        var camera = Camera.main;
        return camera == null || (camera.transform.position - point).sqrMagnitude < ImpactRange * ImpactRange;
    }

    internal bool IsSoftGround(Collider struck, Vector3 point, Vector3 normal) =>
        StruckSurface(struck, point, normal) is HitSurface.Soft or HitSurface.Sand or HitSurface.Grass or HitSurface.Snow;

    internal bool TryPlayFragmentImpact(Vector3 point, Vector3 normal, Collider struck, HitSurface piece, float speed, float mass, bool timberLanding = false, bool debris = false, bool byCrown = false)
    {
        if (!InImpactRange(point))
        {
            if (piece == HitSurface.Foliage) TimberAudioLog?.Invoke($"{Time.time:F2}   отказ листвы: дальше ImpactRange, {Vector3.Distance(Camera.main.transform.position, point):F1} м");
            return false;
        }

        var surface = StruckSurface(struck, point, normal);
        bool softGround = surface is HitSurface.Soft or HitSurface.Sand or HitSurface.Grass or HitSurface.Snow;
        // Листва под деревом сминается, и оно падает дальше: удар ствола будет ниже, о то, что под листвой.
        if (timberLanding && surface == HitSurface.Foliage)
        {
            TimberAudioLog?.Invoke($"  отказ: под стволом {surface}");
            return false;
        }
        bool timberOnGround = timberLanding || (softGround && piece == HitSurface.Wood && mass >= 100f);

        // Только что рухнувший ствол звучит чисто: не забиваем первые полсекунды стуком веток рядом.
        // Хруст листвы кроны, которая сминается вместе с ударом, остаётся.
        if (!timberLanding && piece == HitSurface.Wood)
        {
            for (int i = DebrisImpactVoices + FragmentImpactVoices; i < MaxImpactVoices; i++)
            {
                var tv = impactVoices[i];
                if (tv != null && groundThuds[i] && tv.isPlaying && Time.time - impactStarts[i] < 0.55f && (point - tv.transform.position).sqrMagnitude < 100f)
                    return false;
            }
        }

        // Разделяем голоса на осыпь, обычные обломки и тяжёлые стволы, чтобы мелкая крошка не глушила крупные тела.
        int first = timberLanding ? DebrisImpactVoices + FragmentImpactVoices : debris ? 0 : DebrisImpactVoices;
        int end = timberLanding ? MaxImpactVoices : debris ? DebrisImpactVoices : DebrisImpactVoices + FragmentImpactVoices;
        // Касания листвы не сводятся в один звук на 0,3 с: так хруст кроны почти пропадал.
        float minGap = debris ? 0.14f : timberOnGround ? 0.30f : piece == HitSurface.Foliage ? 0.065f : 0.14f;
        float radiusSq = debris ? 1.5f * 1.5f : timberOnGround ? 5f * 5f : piece == HitSurface.Foliage ? 0.8f * 0.8f : 2.2f * 2.2f;
        float energy = 0.5f * mass * speed * speed;
        int slot = -1, faded = -1;
        for (int i = first; i < end; i++)
        {
            var voice = impactVoices[i];
            if (voice == null || !voice.isPlaying)
            {
                if (slot < 0) slot = i;
                continue;
            }
            // Удар листвы, когда голоса заняты, забирает голос самого слабого звука: у затухающего хвоста (дольше 0,3 с)
            // при любом перевесе, у свежего - только если новый удар намного сильнее. Иначе крона, упавшая прямо
            // перед камерой, молчит, пока звучат мелкие куски соседнего дерева.
            if (piece == HitSurface.Foliage && !debris
                && energy > impactEnergies[i] * (Time.time - impactStarts[i] >= 0.3f ? 1f : 4f)
                && (faded < 0 || impactEnergies[i] < impactEnergies[faded]))
                faded = i;
            // Схлопываем множественные касания кроны/ветвей и осыпи в радиусе окна, чтобы звуки не сыпались очередью.
            // Более сильный удар листвы не глушится: отколотый кусок листвы не должен забирать звук удара всей кроны.
            if (Time.time - impactStarts[i] < minGap && (point - voice.transform.position).sqrMagnitude < radiusSq
                && (piece != HitSurface.Foliage || energy <= impactEnergies[i] * 2f))
            {
                if (timberLanding || piece == HitSurface.Foliage) TimberAudioLog?.Invoke($"{Time.time:F2}   отказ {(timberLanding ? "удара" : "листвы")}: рядом только что играл такой же звук");
                return false;
            }
        }
        if (slot < 0 && faded >= 0)
        {
            slot = faded;
            TimberAudioLog?.Invoke($"{Time.time:F2}   листва занимает голос звука в {impactEnergies[slot] / energy:P0} силы удара");
        }
        if (slot < 0)
        {
            if (timberLanding || piece == HitSurface.Foliage) TimberAudioLog?.Invoke($"{Time.time:F2}   отказ {(timberLanding ? "удара" : "листвы")}: все голоса заняты");
            return false;
        }
        // Одна крупная глыба при слабом отскоке даёт уже короткий, лёгкий дубль.
        bool hardLanding = mass >= 1f && energy >= 55f;
        // Тяжёлый ствол при касании пенька, куста или края вокселя не должен греметь громким треском.
        bool softTreeObstacle = !timberLanding && !debris && piece == HitSurface.Wood && mass >= 100f
            && struck != null && struck.attachedRigidbody == null && surface is (HitSurface.Wood or HitSurface.Foliage or HitSurface.Default);
        if (softTreeObstacle) hardLanding = false;
        AudioClip bedding = null;
        AudioClip clip;
        // Записи удара ствола сделаны на грунте; о камень, кладку или другое дерево ствол бьёт тяжёлым ударом дерева.
        if (timberLanding && softGround) clip = audioSettings.NextTimberLanding();
        else if (timberLanding) clip = audioSettings.FragmentImpactClip(HitSurface.Wood, surface, true, out _);
        else if (timberOnGround) clip = audioSettings.NextTimberSettle();
        else clip = audioSettings.FragmentImpactClip(piece, surface, hardLanding, out bedding);
        if (clip == null)
        {
            if (piece == HitSurface.Foliage) TimberAudioLog?.Invoke($"{Time.time:F2}   отказ листвы: нет клипа для {surface}");
            return false;
        }
        if (debris) bedding = null;

        var source = impactVoices[slot];
        if (source == null)
        {
            var emitter = new GameObject("Fragment impact");
            emitter.transform.SetParent(transform, false);
            source = impactVoices[slot] = emitter.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.spatialBlend = 1f;
            source.dopplerLevel = 0f;
            source.maxDistance = ImpactRange;
            source.SetCustomCurve(AudioSourceCurveType.CustomRolloff, timberLanding ? TimberDistanceGain : TreeDistanceGain);
            source.priority = timberLanding ? 95 : debris ? 180 : 170;
        }

        bool treeContact = timberLanding || (mass >= 100f && piece is (HitSurface.Wood or HitSurface.Foliage));
        // Общий источник после касания кроны может понадобиться камню или другому обломку.
        source.maxDistance = debris ? 20f : ImpactRange;
        source.minDistance = debris ? 2f : treeContact ? 1f : 4f;
        source.rolloffMode = treeContact ? AudioRolloffMode.Custom : AudioRolloffMode.Linear;
        float weight = Mathf.Sqrt(mass / (mass + 30f));
        float strength = Mathf.Sqrt(Mathf.InverseLerp(MinImpactSpeed, 8f, speed));
        source.transform.position = point;
        float gain = timberLanding ? Mathf.Lerp(0.70f, 1f, Mathf.Sqrt(Mathf.InverseLerp(70f, 2600f, energy)))
            : Mathf.Lerp(0.28f, 1f, weight) * strength;
        // Торец на песке даёт короткий тихий тычок до того, как на грунт ляжет вся тяжесть ствола.
        if (timberOnGround && !timberLanding) gain *= 0.35f;
        if (softTreeObstacle) gain *= 0.35f;
        if (debris) gain *= 0.3f;
        if (treeContact && piece == HitSurface.Foliage) gain *= 0.48f;
        source.volume = timberLanding ? Mathf.Clamp01(audioSettings.FragmentImpactVolume * gain * 1.15f)
            : audioSettings.FragmentImpactVolume * gain;
        source.pitch = (timberOnGround ? 1f : Mathf.Lerp(1.27f, 0.83f, weight)) * UnityEngine.Random.Range(0.94f, 1.06f);
        if (bedding != null) source.volume *= 0.74f;
        source.clip = clip;
        source.Play();
        if (bedding != null) source.PlayOneShot(bedding, 0.45f);
        impactStarts[slot] = Time.time;
        impactEnergies[slot] = energy;
        groundThuds[slot] = timberLanding && !byCrown && softGround && (struck == null || struck.attachedRigidbody == null);
        if (piece == HitSurface.Foliage && !timberLanding)
            TimberAudioLog?.Invoke($"{Time.time:F2}   ЛИСТВА {clip.name}{(debris ? " (осыпь)" : "")}: громкость {source.volume:F2}, {mass:F0} кг, до камеры {Vector3.Distance(Camera.main.transform.position, point):F1} м");
        if (timberLanding)
            TimberAudioLog?.Invoke($"  ЗВУК {clip.name}: грунт {surface}, громкость {source.volume:F2}, " +
                $"до камеры {Vector3.Distance(Camera.main.transform.position, point):F1} м");
        return true;
    }

    HitSurface StruckSurface(Collider collider, Vector3 point, Vector3 normal)
    {
        if (collider == null) return HitSurface.Default;
        if (collider.attachedRigidbody == null && collider.transform.IsChildOf(transform))
            return BlockSurfaceAt(point, normal);

        var target = collider.GetComponentInParent<IShootable>();
        if (target is VoxelFragment fragment) return fragment.SurfaceAt(point, normal, collider);
        return target?.SurfaceAt(new RaycastHit { point = point, normal = normal }) ?? HitSurface.Default;
    }

    internal HitSurface BlockSurfaceAt(Vector3 point, Vector3 normal)
    {
        var block = GetBlock((int3)math.floor(WorldToVoxel(point - normal * (VoxelSize * 0.5f))));
        // На ступеньках дюн и на кромке берега смещение вдоль нормали может попасть в воздух или воду над твёрдым блоком.
        if (block == VoxelBlocks.Air || block == VoxelBlocks.Water)
            block = GetBlock((int3)math.floor(WorldToVoxel(point - Vector3.up * (VoxelSize * 0.5f))));
        if (block == VoxelBlocks.Air || block == VoxelBlocks.Water)
            block = GetBlock((int3)math.floor(WorldToVoxel(point - normal * (VoxelSize * 0.15f) - Vector3.up * (VoxelSize * 0.85f))));
        return VoxelArenaShootable.BlockSurface(block);
    }
}
