using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

/// <summary>
/// Расстояние от столбца воды до ближайшего сухого в вокселях: проход вперёд и назад, шаг по диагонали √2.
/// Каждый столбец опирается на соседей, поэтому джоба одна на всю карту.
/// </summary>
[BurstCompile]
struct WaterShoreJob : IJob
{
    public int2 size;
    public NativeArray<float> shore;

    public void Execute()
    {
        const float Diagonal = 1.4142135f;
        int sx = size.x, sz = size.y;
        for (int z = 0; z < sz; z++)
            for (int x = 0; x < sx; x++)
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
        for (int z = sz - 1; z >= 0; z--)
            for (int x = sx - 1; x >= 0; x--)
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
