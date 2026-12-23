using System;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

/// <summary>
/// Заполняет воксели по готовой раскладке (ArenaLayout). Одно выполнение — срез карты с одним Z, строками вдоль X:
/// строка лежит в памяти подряд. Ниже самого низкого столбца среза — сплошной камень, выше самого высокого —
/// сплошной воздух: такие строки пишутся целиком, и по вокселю считаются только слои у поверхности
/// </summary>
[BurstCompile]
public struct ArenaGenerateJob : IJobParallelFor
{
    public int3 dims;
    // С этой высоты верх гор покрыт снегом
    public int snowLine;
    // Первый срез: без рабочих потоков карта заливается частями по кадрам
    public int startZ;

    [ReadOnly] public NativeArray<int> height;
    [ReadOnly] public NativeArray<int> waterTop;
    [ReadOnly] public NativeArray<byte> flags;

    // Каждый срез пишет только свои воксели, пересечений между потоками нет
    [NativeDisableParallelForRestriction] public NativeArray<byte> voxels;

    public void Execute(int index)
    {
        int z = startZ + index, first = z * dims.x, layer = dims.x * dims.z;
        int low = dims.y, high = 0;
        for (int column = first; column < first + dims.x; column++)
        {
            int h = math.clamp(height[column], 1, dims.y - 1);
            low = math.min(low, h);
            high = math.max(high, math.max(h, math.min(waterTop[column], dims.y)));
        }
        // Земля и песок лежат не глубже четырёх верхних блоков столбца
        int solid = low - 4;

        var all = voxels.AsSpan();
        for (int y = 0; y < dims.y; y++)
        {
            var row = all.Slice(y * layer + first, dims.x);
            if (y == 0)
                Fill(row, VoxelBlocks.Bedrock);
            else if (y < solid)
                Fill(row, VoxelBlocks.Stone);
            else if (y >= high)
                Fill(row, VoxelBlocks.Air);
            else
                for (int x = 0; x < row.Length; x++)
                    row[x] = Block(y, first + x);
        }
    }

    static void Fill(Span<byte> row, byte block)
    {
        for (int x = 0; x < row.Length; x++)
            row[x] = block;
    }

    byte Block(int y, int column)
    {
        int h = math.clamp(height[column], 1, dims.y - 1);
        if (y >= h)
            return y < waterTop[column] ? VoxelBlocks.Water : VoxelBlocks.Air;

        byte flag = flags[column];
        int top = h - 1;
        if ((flag & ArenaLayout.FlagRock) != 0)
        {
            if (y != top)
                return VoxelBlocks.Stone;
            if (top >= snowLine)
                return VoxelBlocks.Snow;
            return (flag & ArenaLayout.FlagSoftTop) != 0 ? VoxelBlocks.Grass : VoxelBlocks.Stone;
        }

        bool sand = (flag & ArenaLayout.FlagSand) != 0;
        if (y == top)
            return sand ? VoxelBlocks.Sand : VoxelBlocks.Grass;
        // На краю обрыва стенка каменная, под травой один слой земли
        if ((flag & ArenaLayout.FlagCliff) != 0)
            return y == top - 1 && !sand ? VoxelBlocks.Dirt : VoxelBlocks.Stone;
        if (y >= top - 3)
            return sand ? VoxelBlocks.Sand : VoxelBlocks.Dirt;
        return VoxelBlocks.Stone;
    }
}
