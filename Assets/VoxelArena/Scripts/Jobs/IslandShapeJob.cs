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
    public ArenaShape region;
    public float atollAngle;
    public float2 islandOffset, densityOffset;
    // Каждая клетка пишет только в своё место, пересечений между потоками нет
    [WriteOnly, NativeDisableParallelForRestriction] public NativeArray<float> shape;

    public void Execute(int index)
    {
        int i = start + index;
        int x = i % sx, z = i / sx;
        var p = new float2(x, z);
        if (region == ArenaShape.Jungle)
        {
            shape[i] = JungleHeight(p - new float2(sx / 2, sz / 2));
            return;
        }
        if (region == ArenaShape.Terraces)
        {
            shape[i] = TerraceHeight(p - new float2(sx / 2, sz / 2));
            return;
        }
        if (region == ArenaShape.RustAtoll)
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

    // Два берега с изрезанной кромкой. На юге протока расширяется перед высадкой,
    // на севере за воротами уходит в ущелье. Скалы обрамляют обходы вдоль берега.
    float JungleHeight(float2 p)
    {
        float coast = IslandLayout.Fbm(p, 0.017f, 3, islandOffset);
        float rock = IslandLayout.Fbm(p, 0.034f, 3, densityOffset);
        float bend = 6f * math.sin(0.045f * p.y) + 3f * coast;
        float shore = 163f - math.length(p * new float2(0.97f, 0.94f)) + 20f * coast;
        float bank = math.abs(p.x - bend) - 15f - 13f * math.saturate((-p.y - 60f) / 48f) + 7f * rock;
        float spit = 22f - math.length((p + new float2(0, 137)) * new float2(0.78f, 1f)) + 6f * coast;
        float land = math.min(shore, math.max(bank, spit));
        float ridge = math.max(math.abs(p.x) - 112f, p.y - 112f);
        float karst = math.saturate((ridge - 8f) * 0.046f + 0.85f * rock - 0.22f);
        float cliffs = math.saturate((land - 9f) * 0.07f) * karst * (47f + 12f * coast);
        // Сквозные долины от причалов к храмам остаются пологими при любом шуме.
        cliffs *= math.saturate((math.abs(math.abs(p.y) - 83f) - 11f) / 18f);
        cliffs *= math.saturate((math.abs(p.x) - 31f) / 20f);
        // Из-под арки виден заросший утёс. Вода расходится по обеим его сторонам.
        float bluff = 23f - math.length((p - new float2(-3, 106)) * new float2(1.12f, 1.04f)) + coast * 6f;
        float headland = math.clamp(bluff * 0.41f, -3f, 4f) +
            math.saturate((bluff - 4f) / 13f) * (56f + 13f * rock);
        return math.max(headland, math.clamp(land * 0.37f, -3f, 4f + 2f * rock) + cliffs);
    }

    // Здесь храним сразу высоту относительно воды. Две гряды обрамляют пролив, за ними
    // более низкие берега для обхода. Шум меняет бухты и скалы, но не перекрывает русло.
    float TerraceHeight(float2 p)
    {
        float coast = IslandLayout.Fbm(p, 0.018f, 3, islandOffset);
        float rock = IslandLayout.Fbm(p, 0.031f, 3, densityOffset);
        float bend = math.sin(p.y * 0.042f) * 5f;
        float bank = math.abs(p.x - bend) - 23f + 11f * coast;
        float shore = math.min(bank, 150f - math.length(p * new float2(1.02f, 0.96f)) + 25f * coast);
        // Небольшой мыс у стартового причала.
        shore = math.max(shore, 14f - math.length((p + new float2(7f, 52f)) * new float2(0.8f, 1f)) + 4f * coast);
        float baseHeight = math.clamp(shore * 0.32f - 0.5f, -3f, 4f);
        float ridgeX = p.x < 0f ? 58f + 15f * math.sin(p.y * 0.051f) : 95f + 12f * math.cos(p.y * 0.038f);
        float ridge = 1f - math.abs(math.abs(p.x) - ridgeX) / 28f;
        float end = math.saturate((p.y - 74f) / 36f);
        ridge = math.max(ridge, end - math.abs(math.abs(p.x) - 36f) / 36f);
        float relief = math.saturate(ridge * 0.86f + rock * 0.84f - 0.31f);
        // За аркой пролив раздваивается вокруг утёса. Он закрывает горизонт,
        // но с обеих сторон между ним и берегами остаются броды.
        float islet = 24f - math.length((p - new float2(-4f, 106f)) * new float2(1.2f, 0.8f)) + 5f * coast;
        float bluff = math.clamp(islet * 0.6f, -3f, 4f) + math.saturate((islet - 4f) / 15f) * (51f + rock * 18f);
        return math.max(bluff, baseHeight + math.saturate((shore - 7f) / 15f) * relief * 59f);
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
