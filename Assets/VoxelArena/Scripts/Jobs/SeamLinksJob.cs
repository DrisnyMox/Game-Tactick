using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Mathematics;

/// <summary>
/// Нужные связки одного шва между областями ArenaNavMesh по вокселям. Шов слева области (left) лежит между столбцами
/// x = boundary - 1 и boundary, задний - между такими же z. Пол столбца - твёрдый воксель (не воздух и не вода),
/// над которым clearance вокселей воздуха (на проходимом мелководье - воздуха или воды).
/// От пары полов у самого шва (по ту сторону на той же высоте или на шаг агента выше/ниже) путь идёт по полам
/// столбцов поперёк шва, на каждом столбце не выше шага, до столбцов в reach от шва с обеих сторон: там концы связки.
/// Соседние вдоль шва места с одинаковыми высотами концов - одна полоса, одна связка. Места, где на пути есть уступ
/// выше шага персонажа (walkStep), - отдельные полосы: через них бот прыгает
/// </summary>
[BurstCompile]
public struct SeamLinksJob : IJob
{
    /// <summary>Полоса мест [from, to) вдоль шва: пол конца до шва на высоте y, конца после шва - на y + rise</summary>
    public struct Run
    {
        public int y, rise, from, to;
        public bool jump;
    }

    [ReadOnly] public NativeArray<byte> voxels;
    public int3 dims;
    public bool left;
    public bool wadeable;
    public int boundary, start, end;
    public int clearance, reach, climb, walkStep;
    /// <summary>Куски всех обломков арены. Ближе cutRadius вокселей к ним пола нет</summary>
    [ReadOnly] public NativeArray<SeamCut> cuts;
    public float cutRadius;
    public NativeList<Run> runs;
    // Те из них, что достают до этого шва
    UnsafeList<SeamCut> near;

    public void Execute()
    {
        runs.Clear();
        CollectNear();
        // Открытые полосы и пары высот концов на текущем месте шва
        var open = new NativeList<Run>(16, Allocator.Temp);
        // Высота первого конца, подъём до второго и 1, если на пути нужен прыжок
        var pairs = new NativeList<int3>(16, Allocator.Temp);
        for (int along = start; along <= end; along++)
        {
            pairs.Clear();
            if (along < end)
            {
                for (int y = 0; y < dims.y - 1; y++)
                {
                    if (!IsFloor(along, -1, y))
                        continue;
                    int after = Step(along, -1, 0, y);
                    if (after < 0)
                        continue;
                    bool jump = math.abs(after - y) > walkStep;
                    int from = Follow(along, -1, -1, y, ref jump);
                    int to = Follow(along, 0, 1, after, ref jump);
                    var pair = new int3(from, to - from, jump ? 1 : 0);
                    if (from >= 0 && to >= 0 && !pairs.Contains(pair))
                        pairs.Add(pair);
                }
            }

            // Полосы, которые здесь не продолжаются, закрываются; новые пары открывают полосы
            for (int i = open.Length - 1; i >= 0; i--)
            {
                var run = open[i];
                int same = pairs.IndexOf(new int3(run.y, run.rise, run.jump ? 1 : 0));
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
                open.Add(new Run { y = pair.x, rise = pair.y, jump = pair.z != 0, from = along });
        }
        open.Dispose();
        pairs.Dispose();
        near.Dispose();
    }

    // Обломки у шва: полоса вдоль него по всей высоте арены, до концов связок и ещё на радиус агента
    void CollectNear()
    {
        near = new UnsafeList<SeamCut>(16, Allocator.Temp);
        float margin = reach + 1 + cutRadius;
        var min = (left ? new float3(boundary, 0f, start) : new float3(start, 0f, boundary)) - margin;
        var max = (left ? new float3(boundary, dims.y, end) : new float3(end, dims.y, boundary)) + margin;
        foreach (var cut in cuts)
            if (math.all(cut.min < max) && math.all(cut.max > min))
                near.Add(cut);
    }

    // Пол столбца to, на который агент переходит с пола y столбца from: та же высота, потом ступенька вверх и вниз
    // до climb. Просвет в рост агента нужен от верхнего из двух полов: под низкий свод со ступеньки не пройти. -1 - нет
    int Step(int along, int from, int to, int y)
    {
        for (int step = 0; step <= climb * 2; step++)
        {
            int rise = step == 0 ? 0 : (step % 2 == 1 ? (step + 1) / 2 : -step / 2);
            if (IsFloor(along, to, y + rise, math.max(0, -rise)) && (rise <= 0 || IsFloor(along, from, y, rise)))
                return y + rise;
        }
        return -1;
    }

    // От пола y на столбце offset шагами по direction до столбца в reach от шва: высота пола там или -1
    int Follow(int along, int offset, int direction, int y, ref bool jump)
    {
        for (int i = 1; i <= reach && y >= 0; i++)
        {
            int next = Step(along, offset + direction * (i - 1), offset + direction * i, y);
            jump |= math.abs(next - y) > walkStep;
            y = next;
        }
        return y;
    }

    // offset - столбец поперёк шва: -1 - первый до шва, 0 - первый после.
    // extra - сколько вокселей просвета нужно сверх clearance
    bool IsFloor(int along, int offset, int y, int extra = 0)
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
        for (int k = 1; k <= clearance + extra && y + k < dims.y; k++)
        {
            byte above = voxels[index + k * layer];
            if (above != VoxelBlocks.Air && !(wadeable && above == VoxelBlocks.Water))
                return false;
        }
        return near.Length == 0 || !IsCut(new float3(x + 0.5f, y + 1, z + 0.5f));
    }

    // Задевает ли обломок агента, стоящего на полу в точке floor
    bool IsCut(float3 floor)
    {
        foreach (var cut in near)
            for (int k = 1; k <= clearance; k += 2)
                if (cut.Near(floor + new float3(0f, k, 0f), cutRadius))
                    return true;
        return false;
    }
}
