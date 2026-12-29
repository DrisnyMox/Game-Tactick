using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

/// <summary>
/// Заливает водой пустоты после выемки. Вода идёт из соседнего с ямой столбца по всем связанным пустым вокселям ниже
/// своего уровня, поэтому поднимается и по подкопу, как в сообщающихся сосудах. Яма, которая воды не касается, сухая.
/// </summary>
[BurstCompile]
internal struct WaterFloodJob : IJob
{
    public NativeArray<byte> voxels;
    [ReadOnly] public NativeArray<int> columnHeight;
    public int3 dims;
    // Верх моря в вокселях: оно везде одного уровня. 0 — моря нет, у каждого озера свой уровень
    public int seaTop;
    [ReadOnly] public NativeList<VoxelArena.RemovedVoxel> removed;
    // Отделившиеся обломки: их место в карте тоже освободилось (VoxelSupportJob)
    [ReadOnly] public NativeList<VoxelArena.RemovedVoxel> detached;
    [ReadOnly] public NativeList<int3> origins;
    [ReadOnly] public NativeList<int> ends;
    public NativeList<int3> flooded;
    // Глубина и верх воды по столбцам (WaterMap): эффектам они нужны сразу, рисунок воды догоняет пачками
    public NativeArray<byte> depth;
    public NativeArray<byte> top;

    public void Execute()
    {
        foreach (var cut in removed)
            Flood(cut.cell);
        int from = 0;
        for (int i = 0; i < ends.Length; i++)
        {
            for (int k = from; k < ends[i]; k++)
                Flood(origins[i] + detached[k].cell);
            from = ends[i];
        }
    }

    void Flood(int3 start)
    {
        if (voxels[Index(start)] != VoxelBlocks.Air)
            return;
        int level = SourceLevel(start);
        if (!CanFill(start, level))
            return;

        int first = flooded.Length;
        Fill(start);
        for (int i = first; i < flooded.Length; i++)
            for (int d = 0; d < 6; d++)
            {
                int3 next = flooded[i] + VoxelSupportJob.Neighbor(d);
                if (Inside(next) && voxels[Index(next)] == VoxelBlocks.Air && CanFill(next, level))
                    Fill(next);
            }
        for (int i = first; i < flooded.Length; i++)
            MeasureColumn(flooded[i].xz, level);
    }

    void Fill(int3 cell)
    {
        voxels[Index(cell)] = VoxelBlocks.Water;
        flooded.Add(cell);
    }

    // Озеро заливает только вырытое: иначе через пробитый берег оно затопило бы всю низину до своего уровня
    bool CanFill(int3 cell, int level) =>
        cell.y < level && (seaTop > 0 || cell.y < columnHeight[cell.z * dims.x + cell.x]);

    // Уровень самой высокой воды рядом; 0 — воды рядом нет
    int SourceLevel(int3 cell)
    {
        int level = 0;
        for (int d = 0; d < 6; d++)
        {
            int3 next = cell + VoxelSupportJob.Neighbor(d);
            if (!Inside(next) || voxels[Index(next)] != VoxelBlocks.Water)
                continue;
            if (seaTop > 0)
                return seaTop;
            while (next.y < dims.y && voxels[Index(next)] == VoxelBlocks.Water)
                next.y++;
            level = math.max(level, next.y);
        }
        return level;
    }

    // Тот же счёт, что при генерации (WaterDepthJob): вода под сводом сверху не видна, глубины у столбца нет
    void MeasureColumn(int2 column, int level)
    {
        int deep = 0;
        for (int y = level - 1; y >= 0 && voxels[Index(new int3(column.x, y, column.y))] == VoxelBlocks.Water; y--)
            deep++;
        if (deep == 0)
            return;
        int index = column.y * dims.x + column.x;
        depth[index] = (byte)math.min(deep, 255);
        top[index] = (byte)math.min(level, 255);
    }

    bool Inside(int3 p) => math.all(p >= 0) && math.all(p < dims);
    int Index(int3 p) => (p.y * dims.z + p.z) * dims.x + p.x;
}
