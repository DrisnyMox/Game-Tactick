using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

/// <summary>
/// Пиксели карты воды: r — глубина, g — расстояние до берега, в долях WaterMap.DepthRange и ShoreRange.
/// Ступеньки дна и берега сглажены по соседям. К краю карты вода уходит в глубину: дальше начинается океан без дна,
/// и на стыке она уже должна быть непрозрачной. Глубокое кольцо раскладки начинается обрывом ровно вдоль края,
/// поэтому темнеть вода начинает раньше него и по извилистой линии, как у настоящего рифа.
/// </summary>
[BurstCompile]
struct WaterEncodeJob : IJobParallelFor
{
    const int Blur = 2;
    // За сколько вокселей до края карты начинается уход в глубину
    const float EdgeFade = 40f;
    // Риф: на каком расстоянии от края карты вода начинает темнеть и где темна совсем, и сколько это вокселей глубины
    const float ReefFrom = 96f, ReefTo = 44f, ReefDepth = 7f;
    // Ближе этого к суше риф не темнеет: у островов и причалов остаётся мель
    const float ReefShore = 22f;

    public int2 size;
    public int startRow;
    [ReadOnly] public NativeArray<byte> depth;
    [ReadOnly] public NativeArray<float> shore;
    // Каждая строка пишет только в свои пиксели, пересечений между потоками нет
    [WriteOnly, NativeDisableParallelForRestriction] public NativeArray<ushort> pixels;

    public void Execute(int index)
    {
        int z = startRow + index;
        for (int x = 0; x < size.x; x++)
        {
            int i = z * size.x + x;
            if (depth[i] == 0)
            {
                pixels[i] = 0;
                continue;
            }

            float deep = 0f, far = 0f;
            int wet = 0, count = 0;
            for (int nz = math.max(z - Blur, 0); nz <= math.min(z + Blur, size.y - 1); nz++)
                for (int nx = math.max(x - Blur, 0); nx <= math.min(x + Blur, size.x - 1); nx++)
                {
                    int n = nz * size.x + nx;
                    count++;
                    far += math.max(shore[n] - 0.5f, 0f);
                    if (depth[n] == 0)
                        continue;
                    deep += depth[n];
                    wet++;
                }
            deep /= wet;
            far /= count;

            // У островов возле края карты обрыв кольца подходит к самому пляжу: вода темнеет не быстрее, чем уходит от берега
            deep = math.min(deep, 2f + shore[i] * 0.3f);

            float edge = math.min(math.min(x, size.x - 1 - x), math.min(z, size.y - 1 - z));
            if (edge < ReefFrom + 20f)
            {
                var p = new float2(x, z);
                float line = edge + noise.snoise(p * 0.017f) * 14f + noise.snoise(p * 0.05f) * 6f;
                float reef = math.smoothstep(ReefFrom, ReefTo, line) * math.saturate(shore[i] / ReefShore);
                deep = math.max(deep, math.lerp(deep, ReefDepth + 2f, reef));
            }
            float fade = math.saturate(1f - edge / EdgeFade);
            deep += fade * fade * WaterMap.DepthRange;
            pixels[i] = (ushort)(Pack(deep / WaterMap.DepthRange) | Pack(far / WaterMap.ShoreRange) << 8);
        }
    }

    static int Pack(float value) => (int)(math.saturate(value) * 255f + 0.5f);
}
