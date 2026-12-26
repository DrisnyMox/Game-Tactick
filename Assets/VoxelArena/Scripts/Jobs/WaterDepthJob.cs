using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

/// <summary>
/// Глубина и верх воды в вокселях по столбцам строки карты и заготовка расстояния до берега: 0 — сверху суша или постройка.
/// </summary>
[BurstCompile]
struct WaterDepthJob : IJobParallelFor
{
    public int3 dims;
    // Первая строка части: без рабочих потоков карта считается частями по кадрам
    public int startRow;
    [ReadOnly] public NativeArray<byte> voxels;
    // Верх воды по раскладке. Постройки могли занять столбец, поэтому глубина — по самим вокселям
    [ReadOnly] public NativeArray<int> waterTop;
    // Каждая строка пишет только в свои столбцы, пересечений между потоками нет
    [WriteOnly, NativeDisableParallelForRestriction] public NativeArray<byte> depth;
    [WriteOnly, NativeDisableParallelForRestriction] public NativeArray<float> shore;
    [WriteOnly, NativeDisableParallelForRestriction] public NativeArray<byte> top;

    public void Execute(int index)
    {
        int z = startRow + index;
        for (int x = 0; x < dims.x; x++)
        {
            int column = z * dims.x + x;
            int deep = 0;
            for (int y = math.min(waterTop[column], dims.y) - 1; y >= 0 && voxels[(y * dims.z + z) * dims.x + x] == VoxelBlocks.Water; y--)
                deep++;
            depth[column] = (byte)math.min(deep, 255);
            shore[column] = deep > 0 ? WaterMap.ShoreRange * 2f : 0f;
            top[column] = (byte)(deep > 0 ? math.min(waterTop[column], math.min(dims.y, 255)) : 0);
        }
    }
}
