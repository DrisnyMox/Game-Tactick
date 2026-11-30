using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

/// <summary>Удаляет один блок, сферу или листья у точек удара в сетке тела. Выход каждого обхода — непрерывный интервал блоков.</summary>
[BurstCompile]
internal struct VoxelFragmentDamageJob : IJob
{
    [ReadOnly] public NativeArray<VoxelArena.RemovedVoxel> cells;
    public bool single;
    public int3 hit;
    public float3 center;
    public float radiusSq;
    // Только листья у мест удара обломка (VoxelFragment): в шаре вокруг точки касания или в ударившейся коробке
    // не глубже радиуса от плоскости касания. Радиус у каждого места свой: он растёт со скоростью удара
    public bool leavesOnly;
    public FixedList512Bytes<CrushPlane> planes;
    public NativeList<VoxelArena.RemovedVoxel> removed;
    public NativeList<VoxelArena.RemovedVoxel> survivors;
    public NativeList<int> ends;

    /// <summary>Место удара в сетке тела: точка и плоскость касания, границы ударившейся коробки, квадрат радиуса смятия</summary>
    internal struct CrushPlane
    {
        public float3 point, normal, min, max;
        public float radiusSq;
    }

    public void Execute()
    {
        // Сфера может пройти через пустоту внутри границ меша.
        if (!single)
        {
            bool touches = false;
            foreach (var voxel in cells)
                if (Inside(voxel)) { touches = true; break; }
            if (!touches) return;
        }
        var pending = new NativeHashMap<int3, byte>(cells.Length, Allocator.Temp);
        foreach (var voxel in cells)
        {
            if (Inside(voxel)) removed.Add(voxel);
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

    bool Inside(VoxelArena.RemovedVoxel voxel)
    {
        var middle = (float3)voxel.cell + 0.5f;
        if (single) return voxel.cell.Equals(hit);
        if (!leavesOnly) return math.distancesq(middle, center) <= radiusSq;
        if (voxel.block != VoxelBlocks.Leaves && voxel.block != VoxelBlocks.LeavesAlt) return false;
        foreach (var plane in planes)
        {
            if (math.distancesq(middle, plane.point) <= plane.radiusSq) return true;
            if (math.any(middle < plane.min | middle > plane.max)) continue;
            float depth = math.dot(middle - plane.point, plane.normal);
            if (depth * depth <= plane.radiusSq) return true;
        }
        return false;
    }
}
