using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

/// <summary>
/// Нужные связки одного шва между областями ArenaNavMesh по вокселям. Шов слева области (left) лежит между столбцами
/// x = boundary - 1 и boundary, задний - между такими же z. Пол столбца - твёрдый воксель (не воздух и не вода),
/// над которым clearance вокселей воздуха (на проходимом мелководье - воздуха или воды).
/// От пары полов у самого шва (по ту сторону на той же высоте или на шаг агента выше/ниже) путь идёт по полам
/// столбцов поперёк шва, на каждом столбце не выше шага, до столбцов в reach от шва с обеих сторон: там концы связки.
/// Соседние вдоль шва места с одинаковыми высотами концов - одна полоса, одна связка
/// </summary>
[BurstCompile]
public struct SeamLinksJob : IJob
{
    /// <summary>Полоса мест [from, to) вдоль шва: пол конца до шва на высоте y, конца после шва - на y + rise</summary>
    public struct Run
    {
        public int y, rise, from, to;
    }

    [ReadOnly] public NativeArray<byte> voxels;
    public int3 dims;
    public bool left;
    public bool wadeable;
    public int boundary, start, end;
    public int clearance, reach, climb;
    public NativeList<Run> runs;

    public void Execute()
    {
        runs.Clear();
        // Открытые полосы и пары высот концов на текущем месте шва
        var open = new NativeList<Run>(16, Allocator.Temp);
        var pairs = new NativeList<int2>(16, Allocator.Temp);
        for (int along = start; along <= end; along++)
        {
            pairs.Clear();
            if (along < end)
            {
                for (int y = 0; y < dims.y - 1; y++)
                {
                    if (!IsFloor(along, -1, y))
                        continue;
                    int after = Step(along, 0, y);
                    if (after < 0)
                        continue;
                    int from = Follow(along, -1, -1, y);
                    int to = Follow(along, 0, 1, after);
                    var pair = new int2(from, to - from);
                    if (from >= 0 && to >= 0 && !pairs.Contains(pair))
                        pairs.Add(pair);
                }
            }

            // Полосы, которые здесь не продолжаются, закрываются; новые пары открывают полосы
            for (int i = open.Length - 1; i >= 0; i--)
            {
                var run = open[i];
                int same = pairs.IndexOf(new int2(run.y, run.rise));
                if (same >= 0)
                {
                    pairs.RemoveAtSwapBack(same);
                    continue;
                }
                run.to = along;
                runs.Add(run);
                open.RemoveAtSwapBack(i);
            }
            foreach (var pair in pairs)
                open.Add(new Run { y = pair.x, rise = pair.y, from = along });
        }
        open.Dispose();
        pairs.Dispose();
    }

    // Пол на соседнем столбце (offset от шва) у высоты y: та же высота, потом ступенька вверх и вниз до climb. -1 - нет
    int Step(int along, int offset, int y)
    {
        for (int step = 0; step <= climb * 2; step++)
        {
            int rise = step == 0 ? 0 : (step % 2 == 1 ? (step + 1) / 2 : -step / 2);
            if (IsFloor(along, offset, y + rise))
                return y + rise;
        }
        return -1;
    }

    // От пола y на столбце offset шагами по direction до столбца в reach от шва: высота пола там или -1
    int Follow(int along, int offset, int direction, int y)
    {
        for (int i = 1; i <= reach && y >= 0; i++)
            y = Step(along, offset + direction * i, y);
        return y;
    }

    // offset - столбец поперёк шва: -1 - первый до шва, 0 - первый после
    bool IsFloor(int along, int offset, int y)
    {
        if (y < 0 || y >= dims.y)
            return false;
        int x = left ? boundary + offset : along;
        int z = left ? along : boundary + offset;
        int layer = dims.z * dims.x;
        int index = y * layer + z * dims.x + x;
        byte block = voxels[index];
        if (block == VoxelBlocks.Air || block == VoxelBlocks.Water)
            return false;
        for (int k = 1; k <= clearance && y + k < dims.y; k++)
        {
            byte above = voxels[index + k * layer];
            if (above != VoxelBlocks.Air && !(wadeable && above == VoxelBlocks.Water))
                return false;
        }
        return true;
    }
}
