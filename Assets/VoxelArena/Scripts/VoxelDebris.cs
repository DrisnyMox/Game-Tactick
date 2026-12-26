using Unity.Collections;
using System.Collections.Generic;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using Random = UnityEngine.Random;

/// <summary>
/// Осколки выбитых вокселей. Размер кубика-частицы задаёт pieceSize (доля ребра вокселя), число кубиков на
/// воксель - piecesPerVoxel. Воксель делится на места по размеру кубика, вплотную друг к другу: все вместе они
/// заняли бы ровно объём вокселя. Кубики ставятся в piecesPerVoxel случайных мест из них. Потом кубики
/// разлетаются от точки, откуда воксели
/// выбило, крутятся, отскакивают от земли и в конце жизни сжимаются.
/// Цвет кубика - цвет грани блока из палитры биома: верхний слой берёт цвет верха (у травы - зелёный),
/// остальные - цвет боковины.
/// Частицы рисует одна система частиц на всю арену (кубы, мировые оси). Её, материал и этот компонент
/// собирает Tools/Unity/SetupVoxelDebris.cs.
/// </summary>
[RequireComponent(typeof(ParticleSystem))]
public class VoxelDebris : MonoBehaviour
{
    [SerializeField] VoxelArena arena;

    [Header("Кубики (можно менять прямо в Play)")]
    [Tooltip("Ребро кубика в долях ребра вокселя: 0.25 - четверть вокселя (5,6 см при вокселе 0,226 м). " +
             "Воксель делится на места по этому размеру: на ребро round(1 / pieceSize) мест")]
    [Range(0.05f, 1f)] [SerializeField] float pieceSize = 0.25f;
    [Tooltip("Сколько кубиков выпускать на один выбитый воксель. Кубики встают в случайные места; " +
             "больше, чем мест (при 0.25 это 4³ = 64), не выйдет. Пуля выбивает около 10 вокселей")]
    [Range(1, 512)] [SerializeField] int piecesPerVoxel = 16;

    [Header("Разлёт")]
    [Tooltip("Скорость разлёта от точки попадания, м/с (случайно от x до y)")]
    [SerializeField] Vector2 speed = new(1.5f, 4f);
    [Tooltip("Добавка скорости вверх, м/с (случайно от x до y)")]
    [SerializeField] Vector2 upSpeed = new(0.5f, 2.5f);
    [Tooltip("Случайная добавка скорости в любую сторону, м/с")]
    [SerializeField] float scatter = 0.8f;
    [Tooltip("Скорость вращения кубика, градусы в секунду")]
    [SerializeField] float spin = 540f;
    [Tooltip("Время жизни кубика, с (случайно от x до y)")]
    [SerializeField] Vector2 lifetime = new(0.8f, 1.6f);
    [Tooltip("Взрыв (VoxelArena.DebrisPower больше 1): время жизни растёт на эту долю за каждую единицу силы сверх 1, " +
             "чтобы кубики успели долететь")]
    [SerializeField] float lifetimePerPower = 0.2f;
    [Tooltip("Взрыв: во сколько раз меньше кубиков на воксель, чем piecesPerVoxel. Граната выбивает сотни вокселей, " +
             "полное число кубиков сплошь засыпает экран")]
    [SerializeField] float blastPiecesDivisor = 3f;

    new ParticleSystem particleSystem;
    NativeArray<Color32> palette;
    NativeList<ParticleSystem.Particle> particles;
    readonly List<ParticleCollisionEvent> contacts = new();
    float nextImpactSound;
    float debrisAudioUntil;
    int debrisHitsLeft;
    byte debrisBlock = VoxelBlocks.Stone;
    readonly System.Diagnostics.Stopwatch timer = new();

    /// <summary>Сколько частиц выпущено последним выбиванием и за сколько мс (замер)</summary>
    public int LastEmitted { get; private set; }
    public double LastEmitMs { get; private set; }

    void Awake()
    {
        particleSystem = GetComponent<ParticleSystem>();
        var collision = particleSystem.collision;
        collision.sendCollisionMessages = true;
        particles = new NativeList<ParticleSystem.Particle>(Allocator.Persistent);
        arena.NativeVoxelsRemoved += Arena_VoxelsRemoved;
        arena.Generated += Arena_Generated;
    }

    void OnDestroy()
    {
        arena.NativeVoxelsRemoved -= Arena_VoxelsRemoved;
        arena.Generated -= Arena_Generated;
        if (palette.IsCreated) palette.Dispose();
        particles.Dispose();
    }

    // Палитра меняется с биомом при каждой генерации
    void Arena_Generated()
    {
        var colors = ArenaBiomes.Palette(arena.Biome);
        if (!palette.IsCreated) palette = new NativeArray<Color32>(colors.Length, Allocator.Persistent);
        palette.CopyFrom(colors);
        particleSystem.Clear();
        nextImpactSound = 0f;
        debrisAudioUntil = 0f;
        debrisHitsLeft = 0;
    }

    void OnParticleCollision(GameObject other)
    {
        if (!arena.FragmentAudioEnabled || debrisHitsLeft <= 0 || Time.time >= debrisAudioUntil || Time.time < nextImpactSound)
            return;
        int count = particleSystem.GetCollisionEvents(other, contacts);
        // Озвучиваем только редкие быстрые отскоки свежей осыпи, чтобы катящаяся крошка не трещала как часовой механизм.
        int best = -1;
        float strongest = Mathf.Max(VoxelArena.MinImpactSpeed * 2.5f, 2.2f);
        for (int i = 0; i < count; i++)
        {
            var contact = contacts[i];
            float speed = Mathf.Abs(Vector3.Dot(contact.velocity, contact.normal));
            if (speed <= strongest) continue;
            strongest = speed;
            best = i;
        }
        if (best < 0) return;
        var hit = contacts[best];
        float edge = arena.VoxelSize * pieceSize;
        float mass = edge * edge * edge * VoxelBlocks.Density(debrisBlock);
        var piece = VoxelArenaShootable.BlockSurface(debrisBlock);
        if (arena.TryPlayFragmentImpact(hit.intersection, hit.normal, hit.colliderComponent as Collider,
            piece, strongest, mass, debris: true))
        {
            debrisHitsLeft--;
            nextImpactSound = Time.time + UnityEngine.Random.Range(0.20f, 0.35f);
        }
    }

    void Arena_VoxelsRemoved(Vector3 center, NativeArray<VoxelArena.RemovedVoxel> removed)
    {
        timer.Restart();
        int n = math.max(1, (int)math.round(1f / pieceSize));
        float power = arena.DebrisPower;
        int perVoxel = power > 1f ? math.max(1, (int)math.round(piecesPerVoxel / blastPiecesDivisor)) : piecesPerVoxel;
        perVoxel = math.min(perVoxel, n * n * n);
        int alive = particleSystem.particleCount;
        int available = math.max(0, particleSystem.main.maxParticles - alive);
        int count = (int)System.Math.Min((long)removed.Length * perVoxel, available);
        if (count > 0)
        {
            // Листья от падения кроны осыпаются шорохом листвы, без твёрдых щелчков, чтобы после посадки дерева не шла дробь по земле/камню.
            byte sampleSolid = 0;
            int step = removed.Length > 32 ? removed.Length / 32 : 1;
            for (int i = 0; i < removed.Length; i += step)
            {
                byte b = removed[i].block;
                if (b == VoxelBlocks.Air || b == VoxelBlocks.Leaves || b == VoxelBlocks.LeavesAlt) continue;
                sampleSolid = b;
                break;
            }
            debrisBlock = sampleSolid != 0 ? sampleSolid : VoxelBlocks.Leaves;
            debrisAudioUntil = Time.time + 0.50f;
            debrisHitsLeft = power > 1f ? 3 : 2;
            particles.ResizeUninitialized(count);
            var job = new VoxelDebrisJob
            {
                removed = removed, palette = palette, faceSlots = arena.FaceSlots, particles = particles.AsArray(),
                frame = arena.DamageFrame, center = center, voxelSize = arena.VoxelSize, pieceSize = pieceSize,
                speed = speed, upSpeed = upSpeed, scatter = scatter, spin = spin, lifetime = lifetime,
                power = power, lifeScale = 1f + lifetimePerPower * (power - 1f),
                subdivisions = n, perVoxel = perVoxel, seed = (uint)Random.Range(0, int.MaxValue)
            };
            int voxels = (count - 1) / perVoxel + 1;
            int batches = (voxels - 1) / VoxelDebrisJob.VoxelsPerBatch + 1;
            if (batches == 1) job.Run(1);
            else job.Schedule(batches, 1).Complete();

            // Emit запускает симуляцию остановленной системы. Заполняем только новые места за живыми частицами.
            particleSystem.Emit(count);
            particleSystem.SetParticles(particles.AsArray(), count, alive);
            if (WaterFx.Current is { } fx)
                fx.Rain(particles.AsArray(), count, 9.81f * particleSystem.main.gravityModifierMultiplier);
        }
        LastEmitted = count;
        LastEmitMs = timer.Elapsed.TotalMilliseconds;
    }
}
