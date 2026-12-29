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
    public const int Blur = 2;
    // За сколько вокселей до края карты начинается уход в глубину
    const float EdgeFade = 40f;
    // Дальше этого от края карты вода не темнеет ни на какой карте (с запасом на извилистость линии)
    const float ReefReach = 124f;

    /// <summary>Как вода темнеет к краю карты, в вокселях</summary>
    public struct Reef
    {
        // На каком расстоянии от края вода начинает темнеть и где темна совсем, и на сколько глубже дна выглядит
        public float from, to, depth;
        // Ближе этого к суше риф не темнеет: у островов и причалов остаётся мель
        public float shore;
        // Насколько быстро вода вправе темнеть с удалением от берега
        public float slope;
    }

    // Вылазка: обрыв глубокого кольца (IslandLayout.DeepRing) — в 44 вокселях от края. С запасом на извилистость линии
    // он весь под тёмной водой, иначе в прозрачной воде видна прямая полоса
    public static readonly Reef DeepRing = new() { from = 104f, to = 62f, depth = 16f, shore = 16f, slope = 0.45f };
    // База: дно уходит вниз полого, обрыва нет, и светлая мель у пляжа шире
    public static readonly Reef Slope = new() { from = 96f, to = 44f, depth = 7f, shore = 22f, slope = 0.3f };

    public Reef reefShape;

    public int2 size;
    public int startRow;
    // Столбцы [fromColumn, toColumn): после затопления пересчитывается только участок карты
    public int fromColumn, toColumn;
    [ReadOnly] public NativeArray<byte> depth;
    [ReadOnly] public NativeArray<float> shore;
    // Каждая строка пишет только в свои пиксели, пересечений между потоками нет
    [WriteOnly, NativeDisableParallelForRestriction] public NativeArray<ushort> pixels;

    public void Execute(int index)
    {
        int z = startRow + index;
        for (int x = fromColumn; x < toColumn; x++)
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
            deep = math.min(deep, 2f + shore[i] * reefShape.slope);

            float edge = math.min(math.min(x, size.x - 1 - x), math.min(z, size.y - 1 - z));
            if (edge < ReefReach)
            {
                var p = new float2(x, z);
                float line = edge + noise.snoise(p * 0.017f) * 14f + noise.snoise(p * 0.05f) * 6f;
                float reef = math.smoothstep(reefShape.from, reefShape.to, line) * math.saturate(shore[i] / reefShape.shore);
                deep = math.max(deep, math.lerp(deep, reefShape.depth + 2f, reef));
            }
            float fade = math.saturate(1f - edge / EdgeFade);
            deep += fade * fade * WaterMap.DepthRange;
            pixels[i] = (ushort)(Pack(deep / WaterMap.DepthRange) | Pack(far / WaterMap.ShoreRange) << 8);
        }
    }

    static int Pack(float value) => (int)(math.saturate(value) * 255f + 0.5f);
}
