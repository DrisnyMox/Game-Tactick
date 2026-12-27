using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;
using Random = UnityEngine.Random;

/// <summary>
/// Эффекты касания воды: круги, пена, струи, капли и водяная пыль, их звук. У воды нет коллайдера, поэтому пули, гранаты,
/// обломки и тела спрашивают здесь, где поверхность (TrySurface, TryCross), и сообщают о касании (Bullet, Impact, Wake, Blast).
/// Рисуют пять общих систем частиц на всю сцену: сколько бы всплесков ни было, отрисовок не больше пяти.
/// Рецепты всплесков — в WaterFx.Splashes.cs, звук — в WaterFx.Audio.cs.
/// Префаб и материалы собирает Tools/Unity/SetupWaterFx.cs, проверка — ProbeWaterFx.cs.
/// </summary>
public sealed partial class WaterFx : MonoBehaviour
{
    static readonly int BodyId = Shader.PropertyToID("_WaterFxBody");
    static readonly int ClearId = Shader.PropertyToID("_WaterFxClear");
    static readonly int FoamId = Shader.PropertyToID("_WaterFxFoam");
    // x — уровень ниже верха вокселя, y — качание, z — высота моря в мире (ниже неё брызги не видны)
    static readonly int LevelId = Shader.PropertyToID("_WaterFxLevel");
    static readonly int SkyId = Shader.PropertyToID("_WaterFxSky");

    /// <summary>Эффекты воды этой сцены; null — воды в сцене нет</summary>
    public static WaterFx Current { get; private set; }

    [SerializeField] VoxelArena arena;
    [Header("Частицы")]
    [Tooltip("Круги и пена, лежат на воде")]
    [SerializeField] ParticleSystem ripples;
    [Tooltip("Стенка воды вокруг места удара, столб взрыва")]
    [SerializeField] ParticleSystem crowns;
    [Tooltip("Клочья и струи, вытянуты по скорости")]
    [SerializeField] ParticleSystem sheets;
    [SerializeField] ParticleSystem drops;
    [Tooltip("Водяная пыль взрыва")]
    [SerializeField] ParticleSystem mist;
    [Header("Дальность, м")]
    [Tooltip("Дальше этого от камеры всплески пуль и тел не рисуются. Взрывы видны всегда")]
    [Min(10f)] [SerializeField] float splashRange = 90f;
    [Tooltip("Дальше этого не рисуются круги от ходьбы и падающих капель")]
    [Min(5f)] [SerializeField] float wakeRange = 45f;

    // Обвал сыплет в воду сотни кусков сразу: в кадре хватает самых первых
    const int MaxImpactsPerFrame = 14;
    const int MaxPending = 96;

    struct Pending
    {
        public float time;
        public Vector3 at;
        public float size;
        public float wave;
        public int drops;
    }

    // Круги, которые появятся позже: капля ещё летит, вторая волна идёт следом за первой
    readonly List<Pending> pending = new(MaxPending);
    WaterMap map;
    Transform eye;
    bool ready;
    bool ocean;
    float seaY;
    float level, tide;
    int impactFrame, impactCount;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => Current = null;

    void Awake()
    {
        Current = this;
        arena.Generated += Arena_Generated;
        arena.GenerationStarted += Arena_GenerationStarted;
    }

    void Start()
    {
        eye = Camera.main.transform;
        // База строит карту в своём Awake: событие могло пройти раньше подписки
        if (!ready && !arena.IsGenerating && arena.Layout != null)
            Arena_Generated();
    }

    void OnDestroy()
    {
        arena.Generated -= Arena_Generated;
        arena.GenerationStarted -= Arena_GenerationStarted;
        if (Current == this)
            Current = null;
    }

    void Arena_GenerationStarted() => ready = false;

    void Arena_Generated()
    {
        map = arena.Water;
        var layout = arena.Layout;
        // У острова и базы вокруг карты океан на уровне моря, у арены боя с озёрами за краем ничего нет
        ocean = arena.Shape != ArenaShape.Arena;
        seaY = arena.VoxelToWorld(new float3(0f, layout.seaLevel * arena.CellVoxels - layout.waterDropVoxels, 0f)).y;

        // Уровень, пена и небо — от воды этой карты: на Атолле и брызги грязноватые
        var water = arena.WaterMaterial;
        level = water.GetFloat("_Level");
        tide = water.GetFloat("_Tide");
        Shader.SetGlobalVector(LevelId, new Vector4(level, tide, ocean ? seaY : -1000f, 0f));
        // Брызги светлее пены у берега: в воздухе вода ловит свет, а цветом мутной пены столб выглядел бы песчаным
        Shader.SetGlobalVector(FoamId, Color.Lerp(water.GetColor("_FoamColor"), Color.white, 0.6f).linear);
        Color body = ArenaBiomes.Palette(arena.Biome)[VoxelBlocks.SlotWater];
        Shader.SetGlobalVector(BodyId, body.linear);
        Shader.SetGlobalVector(ClearId, Color.Lerp(body, new Color(0.68f, 0.9f, 0.98f), 0.5f).linear);
        Shader.SetGlobalTexture(SkyId, water.GetTexture("_SkyCube"));

        pending.Clear();
        foreach (var system in new[] { ripples, crowns, sheets, drops, mist })
        {
            system.Clear();
            system.Play();
        }
        ready = true;
    }

    // ---------- Где поверхность ----------

    // Верх воды в столбце точки без качания; false — там суша или постройка
    bool TryRestLevel(Vector3 point, out float y)
    {
        y = seaY;
        if (!ready)
            return false;
        var cell = (int3)math.floor(arena.WorldToVoxel(point));
        if (math.any(cell.xz < 0) || math.any(cell.xz >= arena.Dims.xz))
            return ocean;
        int top = map.TopAt(cell.x, cell.z);
        if (top == 0)
            return false;
        y = arena.VoxelToWorld(new float3(0f, top, 0f)).y;
        return true;
    }

    // Тем же качанием, что у вершин воды в шейдере
    float Sway => tide * Mathf.Sin(Time.time * 0.9f) - level;

    /// <summary>Высота поверхности воды в столбце точки; false — воды там нет</summary>
    public bool TrySurface(Vector3 point, out float y)
    {
        bool wet = TryRestLevel(point, out y);
        y += Sway;
        return wet;
    }

    /// <summary>Глубина воды в столбце точки, м; 0 — воды там нет</summary>
    public float DepthAt(Vector3 point)
    {
        if (!TryRestLevel(point, out _))
            return 0f;
        var cell = (int3)math.floor(arena.WorldToVoxel(point));
        // За краем карты — открытый океан
        if (math.any(cell.xz < 0) || math.any(cell.xz >= arena.Dims.xz))
            return WaterMap.DepthRange * arena.VoxelSize;
        return map.DepthAt(cell.x, cell.z) * arena.VoxelSize;
    }

    /// <summary>Точка под водой</summary>
    public bool IsUnderwater(Vector3 point) => TrySurface(point, out float y) && point.y < y;

    /// <summary>Где отрезок сверху вниз входит в воду</summary>
    public bool TryCross(Vector3 from, Vector3 to, out Vector3 point)
    {
        point = to;
        if (!ready || to.y >= from.y)
            return false;
        // Уровень — у столбца, куда пришёл отрезок. Конец в суше под водой (дно, свая) — уровень моря
        if (!TrySurface(to, out float y))
        {
            if (!ocean)
                return false;
            y = seaY + Sway;
        }
        if (from.y <= y || to.y >= y)
            return false;
        point = Vector3.LerpUnclamped(from, to, (from.y - y) / (from.y - to.y));
        return TrySurface(point, out _);
    }

    bool InRange(Vector3 at, float range) => ready && (eye.position - at).sqrMagnitude < range * range;

    // ---------- Отложенные круги ----------

    void Later(float delay, Vector3 at, float size, float wave, int dropCount = 0)
    {
        if (pending.Count < MaxPending)
            pending.Add(new Pending { time = Time.time + delay, at = at, size = size, wave = wave, drops = dropCount });
    }

    void Update()
    {
        for (int i = pending.Count - 1; i >= 0; i--)
        {
            var next = pending[i];
            if (Time.time < next.time)
                continue;
            pending[i] = pending[^1];
            pending.RemoveAt(pending.Count - 1);
            if (!TryRestLevel(next.at, out _))
                continue;
            Ring(next.at, next.size, 0.55f + next.size * 0.45f, next.wave);
            if (next.drops > 0)
                Drops(next.at, next.drops, 0.02f, 0.4f, 1.3f, 0.035f, Vector3.zero);
        }
    }

    /// <summary>
    /// Осколки упадут в воду: по начальной скорости считается, где и когда, и там всплывут мелкие круги.
    /// Хватает нескольких из всей россыпи
    /// </summary>
    internal void Rain(Unity.Collections.NativeArray<ParticleSystem.Particle> pieces, int count, float gravity)
    {
        const int Watched = 16;
        if (count == 0 || !InRange(pieces[0].position, wakeRange))
            return;
        int step = math.max(1, count / Watched);
        for (int i = 0; i < count; i += step)
        {
            var piece = pieces[i];
            Vector3 from = piece.position, velocity = piece.velocity;
            float top = seaY + Sway;
            float root = velocity.y * velocity.y + 2f * gravity * (from.y - top);
            if (root <= 0f)
                continue;
            float time = (velocity.y + Mathf.Sqrt(root)) / gravity;
            if (time <= 0f || time > piece.startLifetime)
                continue;
            var at = from + new Vector3(velocity.x, 0f, velocity.z) * time;
            // Уровень у столбца может быть другим только на арене с озёрами: туда осколки падают без кругов
            if (TryRestLevel(at, out float y) && Mathf.Abs(y - seaY) < 0.01f)
                Later(time, new Vector3(at.x, top, at.z), Random.Range(0.35f, 0.7f), 0.6f, 2);
        }
    }
}
