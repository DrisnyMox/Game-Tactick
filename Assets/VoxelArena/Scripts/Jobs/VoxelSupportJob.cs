using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

/// <summary>Ищет опору от границы выемки. Отделённые блоки пишет группами в локальной сетке каждой группы.</summary>
[BurstCompile]
internal struct VoxelSupportJob : IJob
{
    public NativeArray<byte> voxels;
    public int3 dims;
    [ReadOnly] public NativeList<VoxelArena.RemovedVoxel> removed;
    public NativeList<VoxelArena.RemovedVoxel> detached;
    public NativeList<int3> origins;
    public NativeList<int> ends;
    public NativeList<int> dirty;

    public void Execute()
    {
        if (removed.IsEmpty) return;
        var known = new NativeHashSet<int3>(64, Allocator.Temp);
        var gaps = new NativeHashMap<int2, int>(64, Allocator.Temp);
        var seen = new NativeHashSet<int3>(64, Allocator.Temp);
        var queue = new NativeList<int3>(64, Allocator.Temp);
        var chunks = new NativeHashSet<int>(16, Allocator.Temp);
        foreach (var cut in removed)
        {
            if (!Solid(cut.block)) continue;
            for (int d = 0; d < 6; d++)
            {
                int3 start = cut.cell + Neighbor(d);
                if (!Solid(Block(start)) || known.Contains(start) || Grounded(start, gaps)) continue;
                queue.Clear();
                seen.Clear();
                queue.Add(start);
                seen.Add(start);
                if (HasPath(queue, seen, known, gaps))
                {
                    foreach (var cell in queue) known.Add(cell);
                    continue;
                }
                origins.Add(start);
                foreach (var cell in queue)
                {
                    int index = Index(cell);
                    detached.Add(new VoxelArena.RemovedVoxel { cell = cell - start, block = voxels[index] });
                    voxels[index] = VoxelBlocks.Air;
                    MarkDirty(cell, chunks);
                }
                ends.Add(detached.Length);
            }
        }
        foreach (int index in chunks) dirty.Add(index);
        chunks.Dispose();
        queue.Dispose();
        seen.Dispose();
        gaps.Dispose();
        known.Dispose();
    }

    // Доказанная связь с дном позволяет остановить обход, не посещая остальную карту.
    bool HasPath(NativeList<int3> queue, NativeHashSet<int3> seen, NativeHashSet<int3> known, NativeHashMap<int2, int> gaps)
    {
        for (int i = 0; i < queue.Length; i++)
            for (int d = 0; d < 6; d++)
            {
                int3 next = queue[i] + Neighbor(d);
                if (!Solid(Block(next)) || !seen.Add(next)) continue;
                if (known.Contains(next) || Grounded(next, gaps)) return true;
                queue.Add(next);
            }
        return false;
    }

    bool Grounded(int3 p, NativeHashMap<int2, int> gaps)
    {
        if (voxels[Index(p)] == VoxelBlocks.Bedrock) return true;
        if (!gaps.TryGetValue(p.xz, out int y))
        {
            y = 0;
            while (y < dims.y && Solid(voxels[Index(new int3(p.x, y, p.z))])) y++;
            gaps.Add(p.xz, y);
        }
        return p.y < y;
    }

    static bool Solid(byte block) => block != VoxelBlocks.Air && block != VoxelBlocks.Water;
    int Index(int3 p) => (p.y * dims.z + p.z) * dims.x + p.x;
    byte Block(int3 p) => math.any(p < 0) || math.any(p >= dims) ? VoxelBlocks.Air : voxels[Index(p)];

    internal static int3 Neighbor(int i)
    {
        int3 delta = default;
        delta[i >> 1] = (i & 1) * 2 - 1;
        return delta;
    }

    void MarkDirty(int3 cell, NativeHashSet<int> chunks)
    {
        const int size = VoxelArena.ChunkSize;
        var counts = dims / size;
        var from = math.max(cell - 1, 0) / size;
        var to = math.min(cell + 1, dims - 1) / size;
        for (int y = from.y; y <= to.y; y++)
            for (int z = from.z; z <= to.z; z++)
                for (int x = from.x; x <= to.x; x++)
                    chunks.Add((y * counts.z + z) * counts.x + x);
    }
}
