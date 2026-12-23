using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

/// <summary>
/// Сколько суши в клетке острова или атолла: меньше 0 — вода, 0 — берег, внутри острова растёт. По этой карте
/// IslandLayout строит раскладку. Шум — самая долгая её часть и клетки считаются отдельно, поэтому он своей джобой:
/// в рабочих потоках разом, без них (WebGL) — частями по кадрам.
/// Strict: архипелаг по сиду один и тот же в редакторе (Burst) и в WebGL (без Burst)
/// </summary>
[BurstCompile(FloatMode = FloatMode.Strict)]
struct IslandShapeJob : IJobParallelFor
{
    // До скольких клеток от края карты острова редеют
    const int FadeTo = 60;

    public int sx, sz;
    // Первая клетка части
    public int start;
    public bool rustAtoll;
    public float atollAngle;
    public float2 islandOffset, densityOffset;
    // Каждая клетка пишет только в своё место, пересечений между потоками нет
    [WriteOnly, NativeDisableParallelForRestriction] public NativeArray<float> shape;

    public void Execute(int index)
    {
        int i = start + index;
        int x = i % sx, z = i / sx;
        var p = new float2(x, z);
        if (rustAtoll)
        {
            shape[i] = AtollDensity(p, new float2(math.cos(atollAngle), math.sin(atollAngle)));
            return;
        }

        int edge = IslandLayout.EdgeDistance(x, z, sx, sz);
        float density = IslandLayout.Fbm(p, 0.004f, 2, densityOffset) * 0.12f;
        float s = IslandLayout.Fbm(p, 0.011f, 4, islandOffset) - 0.1f + density;
        s -= math.saturate((FadeTo - edge) / (float)(FadeTo - IslandLayout.DeepRing)) * 0.7f;
        shape[i] = s;
    }

    // Внешние отмели образуют кольцо. Проливы проходят между лучами причалов,
    // поэтому при повороте и деформации кольца каждый луч всё равно находит берег.
    float AtollDensity(float2 p, float2 axis)
    {
        var offset = (p - IslandLayout.MapCenter(sx, sz)) / IslandLayout.AtollRadius(sx, sz);
        float radius = math.length(offset);
        if (radius < 0.49f || radius > 0.99f)
            return -1f;

        float coast = noise.snoise(p * 0.018f + islandOffset);
        float along = math.dot(offset, axis);
        float across = math.dot(offset, new float2(-axis.y, axis.x));
        float basin = math.length(new float2(along * 1.08f, across * 0.94f));
        float center = 0.76f + coast * 0.07f;
        float band = 0.123f - math.abs(basin - center);
        float cosine = along / radius;
        float cosTriple = cosine * (4f * cosine * cosine - 3f);
        return math.min(band, cosTriple * cosTriple - (0.10f + coast * 0.06f));
    }
}
