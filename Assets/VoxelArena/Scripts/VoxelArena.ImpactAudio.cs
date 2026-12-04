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
    // У дерева и его кроны одна звуковая перспектива. Время ключа Unity измеряет в долях maxDistance.
    static readonly AnimationCurve TreeDistanceGain = new(
        new Keyframe(0f, 1f), new Keyframe(3f / ImpactRange, 1f),
        new Keyframe(7f / ImpactRange, 0.66f), new Keyframe(14f / ImpactRange, 0.36f),
        new Keyframe(26f / ImpactRange, 0.16f), new Keyframe(36f / ImpactRange, 0.07f),
        new Keyframe(1f, 0f));
    readonly AudioSource[] impactVoices = new AudioSource[MaxImpactVoices];
    readonly float[] impactStarts = new float[MaxImpactVoices];

    internal bool FragmentAudioEnabled => audioSettings != null && audioSettings.FragmentImpactVolume > 0f && !IsGenerating;

    internal bool TryPlayFragmentImpact(Vector3 point, Vector3 normal, Collider struck, HitSurface piece, float speed, float mass, bool timberLanding = false, bool debris = false)
    {
        var camera = Camera.main;
        if (camera != null && (camera.transform.position - point).sqrMagnitude >= ImpactRange * ImpactRange)
            return false;

        var surface = StruckSurface(struck, point, normal);
        // Листва под падающим стволом сминается дальше: фиксацию падения ствола ждём до твёрдой земли или грунта.
        if (timberLanding && surface == HitSurface.Foliage) return false;
        bool softGround = surface is HitSurface.Soft or HitSurface.Sand or HitSurface.Grass or HitSurface.Snow;
        bool timberOnGround = softGround && piece == HitSurface.Wood && mass >= 100f;

        // Разделяем голоса на осыпь, обычные обломки и тяжёлые стволы, чтобы мелкая крошка не глушила крупные тела.
        int first = timberLanding ? DebrisImpactVoices + FragmentImpactVoices : debris ? 0 : DebrisImpactVoices;
        int end = timberLanding ? MaxImpactVoices : debris ? DebrisImpactVoices : DebrisImpactVoices + FragmentImpactVoices;
        int slot = -1;
        for (int i = first; i < end; i++)
        {
            var voice = impactVoices[i];
            if (voice == null || !voice.isPlaying)
            {
                if (slot < 0) slot = i;
                continue;
            }
            // Несколько соседних кусков осыпи в одно мгновение дают один стук.
            if (Time.time - impactStarts[i] < 0.065f && (point - voice.transform.position).sqrMagnitude < 0.8f * 0.8f)
                return false;
        }
        if (slot < 0) return false;
        // Одна крупная глыба при слабом отскоке даёт уже короткий, лёгкий дубль.
        float energy = 0.5f * mass * speed * speed;
        bool hardLanding = mass >= 1f && energy >= 55f;
        AudioClip bedding = null;
        AudioClip clip;
        if (timberLanding && softGround) clip = audioSettings.NextTimberLanding();
        else if (!timberLanding && timberOnGround) clip = audioSettings.NextTimberSettle();
        else clip = audioSettings.FragmentImpactClip(piece, surface, hardLanding, out bedding);
        if (clip == null) return false;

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
            source.SetCustomCurve(AudioSourceCurveType.CustomRolloff, TreeDistanceGain);
            source.priority = timberLanding ? 95 : debris ? 180 : 170;
        }

        bool treeContact = timberLanding || (mass >= 100f && piece is (HitSurface.Wood or HitSurface.Foliage));
        // Общий источник после касания кроны может понадобиться камню или другому обломку.
        source.minDistance = treeContact ? 1f : 4f;
        source.rolloffMode = treeContact ? AudioRolloffMode.Custom : AudioRolloffMode.Linear;
        float weight = Mathf.Sqrt(mass / (mass + 30f));
        float strength = Mathf.Sqrt(Mathf.InverseLerp(timberLanding ? 0.35f : MinImpactSpeed, 8f, speed));
        source.transform.position = point;
        bool useTimberMix = timberLanding && softGround;
        float gain = useTimberMix ? Mathf.Lerp(0.48f, 1f, Mathf.Sqrt(Mathf.InverseLerp(70f, 2600f, energy)))
            : Mathf.Lerp(0.28f, 1f, weight) * strength;
        // Торец на песке даёт короткий тихий тычок до того, как на грунт ляжет вся тяжесть ствола.
        if (!timberLanding && timberOnGround) gain *= 0.35f;
        if (treeContact && piece == HitSurface.Foliage) gain *= 0.48f;
        source.volume = audioSettings.FragmentImpactVolume * gain;
        source.pitch = (timberOnGround ? 1f : Mathf.Lerp(1.27f, 0.83f, weight)) * UnityEngine.Random.Range(0.94f, 1.06f);
        if (bedding != null) source.volume *= 0.74f;
        source.clip = clip;
        source.Play();
        if (bedding != null) source.PlayOneShot(bedding, 0.45f);
        impactStarts[slot] = Time.time;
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
        var cell = (int3)math.floor(WorldToVoxel(point - normal * (VoxelSize * 0.5f)));
        return VoxelArenaShootable.BlockSurface(GetBlock(cell));
    }
}
