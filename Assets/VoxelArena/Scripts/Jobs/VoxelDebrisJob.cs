using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using Random = Unity.Mathematics.Random;

/// <summary>Каждая пачка независимо выбирает места без повторений и записывает свой диапазон частиц.</summary>
[BurstCompile]
internal struct VoxelDebrisJob : IJobParallelFor
{
    internal const int VoxelsPerBatch = 16;
    [ReadOnly] public NativeArray<VoxelArena.RemovedVoxel> removed;
    [ReadOnly] public NativeArray<Color32> palette;
    [ReadOnly] public NativeArray<byte> faceSlots;
    [WriteOnly, NativeDisableParallelForRestriction] public NativeArray<ParticleSystem.Particle> particles;
    public float4x4 frame;
    public float3 center;
    public float voxelSize, pieceSize, scatter, spin, power, lifeScale;
    public float2 speed, upSpeed, lifetime;
    public int subdivisions, perVoxel;
    public uint seed;

    public void Execute(int batch)
    {
        int total = subdivisions * subdivisions * subdivisions;
        var places = new NativeArray<int>(total, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
        for (int i = 0; i < total; i++) places[i] = i;
        // Отдельное состояние на пачку, не зависит от того, на каком потоке она запустилась.
        var random = Random.CreateFromIndex((seed + (uint)batch) % uint.MaxValue);
        int first = batch * VoxelsPerBatch;
        int end = math.min(first + VoxelsPerBatch, (particles.Length - 1) / perVoxel + 1);
        for (int v = first; v < end; v++)
        {
            var voxel = removed[v];
            bool known = voxel.block < VoxelBlocks.Count;
            var top = palette[known ? faceSlots[voxel.block * 3 + VoxelBlocks.FaceTop] : 0];
            var side = palette[known ? faceSlots[voxel.block * 3 + VoxelBlocks.FaceSide] : 0];
            int count = math.min(perVoxel, particles.Length - v * perVoxel);
            for (int i = 0; i < count; i++)
            {
                int pick = random.NextInt(i, total);
                int place = places[pick];
                places[pick] = places[i];
                places[i] = place;
                var local = new int3(place % subdivisions, place / subdivisions % subdivisions, place / (subdivisions * subdivisions));
                var position = math.transform(frame, ((float3)voxel.cell + ((float3)local + 0.5f) / subdivisions) * voxelSize);
                var away = position - center;
                if (power > 1f) away.y = math.abs(away.y);
                away = math.lengthsq(away) > 1e-6f ? math.normalize(away) : random.NextFloat3Direction();
                var velocity = away * random.NextFloat(speed.x, speed.y);
                velocity.y += random.NextFloat(upSpeed.x, upSpeed.y);
                float life = random.NextFloat(lifetime.x, lifetime.y) * lifeScale;
                particles[v * perVoxel + i] = new ParticleSystem.Particle
                {
                    position = position, velocity = velocity * power + InSphere(ref random) * scatter,
                    rotation3D = Vector3.zero, angularVelocity3D = InSphere(ref random) * spin,
                    startLifetime = life, remainingLifetime = life,
                    startSize3D = Vector3.one * (voxelSize * pieceSize),
                    startColor = local.y == subdivisions - 1 ? top : side,
                    randomSeed = random.NextUInt(1, uint.MaxValue)
                };
            }
        }
        places.Dispose();
    }

    static float3 InSphere(ref Random random) =>
        random.NextFloat3Direction() * math.pow(random.NextFloat(), 1f / 3f);
}
