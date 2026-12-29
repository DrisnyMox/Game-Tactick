using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

/// <summary>
/// Расстояние от столбца воды до ближайшего сухого в вокселях: проход вперёд и назад, шаг по диагонали √2.
/// Каждый столбец опирается на соседей, поэтому джоба одна на весь участок. За краем участка расстояния уже верные.
/// </summary>
[BurstCompile]
struct WaterShoreJob : IJob
{
    public int2 size;
    // Участок [min, max): при генерации — вся карта, после затопления — окрестность ямы
    public int2 min, max;
    // Начать участок заново по глубине. При генерации заготовку уже написал WaterDepthJob
    public bool restart;
    [ReadOnly] public NativeArray<byte> depth;
    public NativeArray<float> shore;

    public void Execute()
    {
        const float Diagonal = 1.4142135f;
        int sx = size.x, sz = size.y;
        if (restart)
            for (int z = min.y; z < max.y; z++)
                for (int x = min.x; x < max.x; x++)
                    shore[z * sx + x] = depth[z * sx + x] > 0 ? WaterMap.FarShore : 0f;

        for (int z = min.y; z < max.y; z++)
            for (int x = min.x; x < max.x; x++)
            {
                int i = z * sx + x;
                float d = shore[i];
                if (x > 0) d = math.min(d, shore[i - 1] + 1f);
                if (z > 0)
                {
                    d = math.min(d, shore[i - sx] + 1f);
                    if (x > 0) d = math.min(d, shore[i - sx - 1] + Diagonal);
                    if (x < sx - 1) d = math.min(d, shore[i - sx + 1] + Diagonal);
                }
                shore[i] = d;
            }
        for (int z = max.y - 1; z >= min.y; z--)
            for (int x = max.x - 1; x >= min.x; x--)
            {
                int i = z * sx + x;
                float d = shore[i];
                if (x < sx - 1) d = math.min(d, shore[i + 1] + 1f);
                if (z < sz - 1)
                {
                    d = math.min(d, shore[i + sx] + 1f);
                    if (x < sx - 1) d = math.min(d, shore[i + sx + 1] + Diagonal);
                    if (x > 0) d = math.min(d, shore[i + sx - 1] + Diagonal);
                }
                shore[i] = d;
            }
    }
}
