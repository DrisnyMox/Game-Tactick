using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

/// <summary>
/// Режет улёгшийся обломок на куски для FragmentCuts: сетка по его коробке, у каждой занятой клетки — граница блоков,
/// попавших в неё. Остаются только куски, которые бот не перепрыгнет и под которыми не пройдёт
/// </summary>
[BurstCompile]
struct FragmentCutJob : IJob
{
    // Мельче — точнее дыра, но больше препятствий на плитку NavMesh
    const float CellSize = 1.2f;
    // Большой обломок режется крупнее: столько кусков хватает и дому
    const int MaxCells = 32;

    [ReadOnly] public NativeArray<byte> voxels;
    public int3 dims;
    public float voxelSize;

    /// <summary>Номер обломка в cuts</summary>
    public int fragment;
    /// <summary>Коробки блоков обломка и их общая граница, в его осях, м</summary>
    [ReadOnly] public NativeArray<Bounds> boxes;
    public Bounds whole;
    /// <summary>Где лежит обломок: от угла арены, м</summary>
    public float3 position;
    public quaternion rotation;

    public float agentHeight;
    /// <summary>Преграду не выше этого над землёй бот перепрыгнет</summary>
    public float jumpHeight;

    /// <summary>Куски всех обломков: новые дописываются в конец</summary>
    public NativeList<SeamCut> cuts;
    /// <summary>Те же новые куски в осях обломка, м: по ним ставятся препятствия</summary>
    public NativeList<Bounds> pieces;

    public void Execute()
    {
        pieces.Clear();
        var parts = new NativeList<float3x2>(64, Allocator.Temp);
        float cell = CellSize;
        do
        {
            Split(cell, parts);
            cell *= 1.4f;
        }
        while (parts.Length > MaxCells);

        foreach (var part in parts)
            AddIfBlocks((part.c0 + part.c1) * 0.5f, (part.c1 - part.c0) * 0.5f);
        parts.Dispose();
    }

    // parts — границы кусков: c0 — низ, c1 — верх
    void Split(float cellSize, NativeList<float3x2> parts)
    {
        float3 origin = whole.min, size = whole.size;
        var count = math.max((int3)math.ceil(size / cellSize), 1);
        var cell = size / (float3)count;
        var grid = new NativeArray<float3x2>(count.x * count.y * count.z, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
        for (int i = 0; i < grid.Length; i++)
            grid[i] = new float3x2(float.PositiveInfinity, float.NegativeInfinity);

        // Граница коробки на границе клетки не должна захватывать соседнюю
        const float edge = 0.01f;
        foreach (var box in boxes)
        {
            float3 min = box.min, max = box.max;
            var from = math.clamp((int3)math.floor((min - origin + edge) / cell), 0, count - 1);
            var to = math.clamp((int3)math.floor((max - origin - edge) / cell), 0, count - 1);
            for (int y = from.y; y <= to.y; y++)
                for (int z = from.z; z <= to.z; z++)
                    for (int x = from.x; x <= to.x; x++)
                    {
                        int index = (y * count.z + z) * count.x + x;
                        var corner = origin + new float3(x, y, z) * cell;
                        var known = grid[index];
                        known.c0 = math.min(known.c0, math.max(min, corner));
                        known.c1 = math.max(known.c1, math.min(max, corner + cell));
                        grid[index] = known;
                    }
        }

        parts.Clear();
        foreach (var part in grid)
            if (part.c0.x <= part.c1.x)
                parts.Add(part);
        grid.Dispose();
    }

    // Мешает ли кусок пройти: он выше прыжка над землёй под ним, но не настолько высоко, чтобы пройти снизу
    void AddIfBlocks(float3 localCenter, float3 localExtents)
    {
        var center = position + math.rotate(rotation, localCenter);
        var axes = new float3x3(rotation);
        // Половина коробки вдоль осей арены, куда повёрнутый кусок помещается целиком
        var half = math.abs(axes.c0) * localExtents.x + math.abs(axes.c1) * localExtents.y + math.abs(axes.c2) * localExtents.z;
        float ground = GroundUnder((int3)math.floor(center / voxelSize)) * voxelSize;
        if (center.y + half.y - ground <= jumpHeight || center.y - half.y - ground >= agentHeight)
            return;

        pieces.Add(new Bounds(localCenter, localExtents * 2f));
        cuts.Add(new SeamCut
        {
            fragment = fragment,
            center = center / voxelSize,
            extents = localExtents / voxelSize,
            inverse = math.inverse(rotation),
            min = (center - half) / voxelSize,
            max = (center + half) / voxelSize,
        });
    }

    // Верх первого твёрдого вокселя вниз от voxel, вне арены — её дно
    int GroundUnder(int3 voxel)
    {
        if (math.any(voxel.xz < 0) || math.any(voxel.xz >= dims.xz))
            return 0;
        for (int y = math.min(voxel.y, dims.y - 1); y >= 0; y--)
            if (voxels[(y * dims.z + voxel.z) * dims.x + voxel.x] is not (VoxelBlocks.Air or VoxelBlocks.Water))
                return y + 1;
        return 0;
    }
}
