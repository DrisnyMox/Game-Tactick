using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

/// <summary>Удаляет один блок или сферу в сетке тела. Выход каждого обхода — непрерывный интервал блоков.</summary>
[BurstCompile]
internal struct VoxelFragmentDamageJob : IJob
{
    [ReadOnly] public NativeArray<VoxelArena.RemovedVoxel> cells;
    public bool single;
    public int3 hit;
    public float3 center;
    public float radiusSq;
    public NativeList<VoxelArena.RemovedVoxel> removed;
    public NativeList<VoxelArena.RemovedVoxel> survivors;
    public NativeList<int> ends;

    public void Execute()
    {
        // Сфера может пройти через пустоту внутри границ меша.
        if (!single)
        {
            bool touches = false;
            foreach (var voxel in cells)
                if (Inside(voxel.cell)) { touches = true; break; }
            if (!touches) return;
        }
        var pending = new NativeHashMap<int3, byte>(cells.Length, Allocator.Temp);
        foreach (var voxel in cells)
        {
            if (Inside(voxel.cell)) removed.Add(voxel);
            else pending.Add(voxel.cell, voxel.block);
        }
        // Стрелок отдаст импульс прежнему Rigidbody. Сохраняем его на той стороне скола,
        // которая примыкала к выбитому вокселю ближе всего к точке попадания.
        if (single)
        {
            float nearest = float.PositiveInfinity;
            var neighbor = default(VoxelArena.RemovedVoxel);
            for (int d = 0; d < 6; d++)
            {
                int3 cell = hit + VoxelSupportJob.Neighbor(d);
                if (!pending.TryGetValue(cell, out byte block)) continue;
                float distance = math.distancesq((float3)cell + 0.5f, center);
                if (distance >= nearest) continue;
                nearest = distance;
                neighbor = new VoxelArena.RemovedVoxel { cell = cell, block = block };
            }
            if (nearest < float.PositiveInfinity) CollectComponent(neighbor, pending);
        }
        foreach (var voxel in cells)
            CollectComponent(voxel, pending);
        pending.Dispose();
    }

    void CollectComponent(VoxelArena.RemovedVoxel voxel, NativeHashMap<int3, byte> pending)
    {
        if (!pending.Remove(voxel.cell)) return;
        int first = survivors.Length;
        survivors.Add(voxel);
        for (int i = first; i < survivors.Length; i++)
        {
            var cell = survivors[i].cell;
            for (int d = 0; d < 6; d++)
            {
                int3 next = cell + VoxelSupportJob.Neighbor(d);
                if (!pending.TryGetValue(next, out byte block)) continue;
                pending.Remove(next);
                survivors.Add(new VoxelArena.RemovedVoxel { cell = next, block = block });
            }
        }
        ends.Add(survivors.Length);
    }

    bool Inside(int3 cell) => single ? cell.Equals(hit) : math.distancesq((float3)cell + 0.5f, center) <= radiusSq;
}
