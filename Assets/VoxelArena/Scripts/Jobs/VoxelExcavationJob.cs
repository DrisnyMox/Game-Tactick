using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

/// <summary>Меняет статическую сетку и передаёт точный список выбитых блоков джобе опоры в порядке выемки.</summary>
[BurstCompile]
internal struct VoxelExcavationJob : IJob
{
    public NativeArray<byte> voxels;
    [ReadOnly] public NativeArray<int> columnHeight;
    [ReadOnly] public NativeList<int3> requested;
    public NativeList<VoxelArena.RemovedVoxel> removed;
    public NativeReference<int3x2> bounds;
    public int3 dims;
    public bool byList;
    public int3 min, max;
    public float3 center;
    public float radiusSq;
    public int maxDepth;
    // Только листья: их сминает упавший обломок (VoxelArena.CrushLeaves)
    public bool leavesOnly;

    public void Execute()
    {
        if (byList)
        {
            min = dims;
            max = int3.zero;
            foreach (var cell in requested)
            {
                if (math.any(cell < 0) || math.any(cell >= dims)) continue;
                min = math.min(min, cell);
                max = math.max(max, cell);
                Remove(cell, false);
            }
        }
        else
        {
            // В Explode нижний слой защищён, предел глубины отсчитывается от исходного рельефа.
            for (int y = min.y; y <= max.y; y++)
                for (int z = min.z; z <= max.z; z++)
                    for (int x = min.x; x <= max.x; x++)
                    {
                        var cell = new int3(x, y, z);
                        if (math.distancesq((float3)cell + 0.5f, center) > radiusSq) continue;
                        if (maxDepth != int.MaxValue && y < columnHeight[z * dims.x + x] - maxDepth) continue;
                        Remove(cell, true);
                    }
        }
        bounds.Value = new int3x2(min, max);
    }

    void Remove(int3 cell, bool protect)
    {
        int index = (cell.y * dims.z + cell.z) * dims.x + cell.x;
        byte block = voxels[index];
        if (block == VoxelBlocks.Air || (protect && VoxelBlocks.IsIndestructible(block))) return;
        if (leavesOnly && block != VoxelBlocks.Leaves && block != VoxelBlocks.LeavesAlt) return;
        removed.Add(new VoxelArena.RemovedVoxel { cell = cell, block = block });
        voxels[index] = VoxelBlocks.Air;
    }
}
