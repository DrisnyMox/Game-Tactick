using Unity.Mathematics;
using static VoxelBlocks;

/// <summary>
/// Воксельные руины старого мира и затопленные конструкции вокруг острова базы:
/// двухэтажный бетонный угол за верстаком, бункер за складом, стена за торговцем,
/// треснувшие каменные плиты порога во дворе, затопленные балки в лагуне и затопленная арочная колоннада.
/// </summary>
public static partial class ArenaDecorator
{
    const float BaseVoxelMeters = 0.2260206f;
    const int BaseGroundY = 16;

    static void DecorateBase(ref Writer w, int3 dims, ref DotNetRandom rnd)
    {
        BuildCourtyardSlabs(ref w, dims, ref rnd);
        BuildBackRuins(ref w, dims, ref rnd);
        BuildLeftStashRuins(ref w, dims, ref rnd);
        BuildRightTraderWall(ref w, dims, ref rnd);
        BuildSubmergedLagoonRuins(ref w, dims);
        BuildLagoonColonnade(ref w, dims, ref rnd);
        BuildIsletArch(ref w, dims);
    }

    static int3 BaseWorldVoxel(int3 dims, float wx, float wy, float wz)
    {
        int vx = dims.x / 2 + (int)math.round(wx / BaseVoxelMeters);
        int vy = BaseGroundY + (int)math.round(wy / BaseVoxelMeters);
        int vz = dims.z / 2 + (int)math.round(wz / BaseVoxelMeters);
        return new int3(vx, vy, vz);
    }

    static void BuildCourtyardSlabs(ref Writer w, int3 dims, ref DotNetRandom rnd)
    {
        // Органичные потрескавшиеся каменные плиты порога двора (без диагональных полос!)
        var min = BaseWorldVoxel(dims, -4.4f, 0f, -4.6f);
        var max = BaseWorldVoxel(dims, 2.8f, 0f, 0.2f);
        for (int z = min.z; z <= max.z; z++)
        {
            float tz = (float)(z - min.z) / math.max(1, max.z - min.z);
            for (int x = min.x; x <= max.x; x++)
            {
                float tx = (float)(x - min.x) / math.max(1, max.x - min.x);
                int blockHash = ((x / 4) * 73856093 ^ (z / 4) * 19349663) & 7;
                float edge = math.abs(tx - 0.48f) * 0.78f + tz * 0.92f + (blockHash - 3.5f) * 0.05f;
                if (edge > 0.95f)
                    continue;
                bool crack = (x % 5 == 0 && (z & 3) == 1) || (z % 5 == 0 && (x & 3) == 2);
                if (crack && (tz > 0.55f || rnd.Next(3) == 0))
                    continue;
                w.Set(new int3(x, BaseGroundY - 1, z), Stone);
            }
        }
    }

    static void BuildBackRuins(ref Writer w, int3 dims, ref DotNetRandom rnd)
    {
        // Задняя бетонная руина позади Склада (z = -12.8..-9.7) + двухэтажный руинированный корпус слева
        var min = BaseWorldVoxel(dims, -7.8f, 0f, -12.8f);
        var max = BaseWorldVoxel(dims, 6.8f, 0f, -9.7f);
        int towerSplitX = BaseWorldVoxel(dims, -1.6f, 0f, 0f).x;
        int wallThickness = 2;

        for (int z = min.z; z <= max.z; z++)
            for (int x = min.x; x <= max.x; x++)
                w.Set(new int3(x, BaseGroundY - 1, z), Stone);

        for (int x = min.x; x <= max.x; x++)
        {
            bool tower = x <= towerSplitX;
            int stepNoise = ((x * 5 + 3) % 5) - 2;
            int top = tower
                ? 24 - math.max(0, (x - (min.x + 8)) / 3) + (stepNoise > 0 ? 1 : 0)
                : 13 - (int)(math.max(0, x - towerSplitX) * 0.12f) + ((x % 7 == 0) ? -1 : 0);
            top = math.max(9, top);

            for (int z = max.z - wallThickness + 1; z <= max.z; z++)
            {
                for (int y = 0; y < top; y++)
                {
                    bool win1 = tower && y >= 5 && y <= 9 && x >= min.x + 4 && x <= towerSplitX - 5;
                    bool win2 = tower && y >= 15 && y <= 20 && ((x >= min.x + 4 && x <= min.x + 11) || (x >= min.x + 13 && x <= towerSplitX - 4));
                    if (win1 || win2)
                    {
                        if (y == 17 && (x == min.x + 7 || x == min.x + 16))
                            w.Set(new int3(x, BaseGroundY + y, z), Metal);
                        continue;
                    }
                    bool brickPatch = ((x / 2 + y / 2) * 7 + (z - min.z)) % 13 == 0 && (y <= 3 || y >= top - 3);
                    w.Set(new int3(x, BaseGroundY + y, z), brickPatch ? Rust : Wall);
                }
            }
            if (x == min.x + 2 || x == towerSplitX - 1 || x == max.x - 3)
                for (int r = 0; r < 2; r++)
                    w.Set(new int3(x, BaseGroundY + top + r, max.z), Rust);
        }

        for (int z = min.z; z <= max.z; z++)
        {
            int top = 22 + ((z * 3) % 3) - (z - min.z) / 5;
            for (int x = min.x; x < min.x + wallThickness; x++)
                for (int y = 0; y < top; y++)
                    if (!(y >= 5 && y <= 10 && z >= min.z + 3 && z <= max.z - 3))
                        w.Set(new int3(x, BaseGroundY + y, z), y >= top - 2 && ((z / 2) % 4 == 0) ? Rust : Wall);

            for (int x = towerSplitX - wallThickness + 1; x <= towerSplitX; x++)
                for (int y = 0; y < 19; y++)
                    if (!(y < 11 && z >= min.z + 3 && z <= max.z - 3))
                        w.Set(new int3(x, BaseGroundY + y, z), Wall);
        }

        for (int z = min.z; z <= max.z; z++)
        {
            for (int x = min.x; x <= towerSplitX; x++)
            {
                w.Set(new int3(x, BaseGroundY + 12, z), Wall);
                if (z >= max.z - 7 && x <= min.x + 16 && rnd.Next(5) != 0)
                    w.Set(new int3(x, BaseGroundY + 23, z), Wall);
            }
        }

        for (int x = min.x + 2; x <= towerSplitX - 3; x++)
            if (rnd.Next(4) != 0)
                w.SetIfAir(new int3(x, BaseGroundY + 24, max.z), rnd.Next(3) == 0 ? LeavesAlt : Leaves);
        AddVinePatch(ref w, new int3(min.x + 3, BaseGroundY + 14, max.z + 1), 7, 9, true, ref rnd);
        AddVinePatch(ref w, new int3(towerSplitX + 7, BaseGroundY + 10, max.z + 1), 8, 6, true, ref rnd);
    }

    static void BuildLeftStashRuins(ref Writer w, int3 dims, ref DotNetRandom rnd)
    {
        // Левая руинированная бетонная стенка за Мастерской (x = -11.6..-9.4, z = -5.2..+2.8)
        var min = BaseWorldVoxel(dims, -11.6f, 0f, -5.2f);
        var max = BaseWorldVoxel(dims, -9.4f, 0f, 2.8f);
        for (int z = min.z; z <= max.z; z++)
            for (int x = min.x; x <= max.x; x++)
                w.Set(new int3(x, BaseGroundY - 1, z), Stone);

        for (int z = min.z; z <= max.z; z++)
        {
            int distFromBack = z - min.z;
            int h = 13 - math.max(0, (distFromBack - 16) / 4) + ((z / 2) % 3 == 0 ? 1 : 0);
            for (int x = max.x - 1; x <= max.x; x++)
                for (int y = 0; y < h; y++)
                {
                    bool breachedWin = y >= 5 && y <= 8 && z >= min.z + 12 && z <= max.z - 6;
                    if (breachedWin)
                        continue;
                    bool brick = y <= 3 && (((z / 2 + y / 2) % 6) == 0);
                    w.Set(new int3(x, BaseGroundY + y, z), brick ? Rust : Wall);
                }
        }

        for (int x = min.x; x <= max.x + 1; x++)
        {
            int h = 10 - (x - min.x) / 2;
            for (int y = 0; y < h; y++)
                w.Set(new int3(x, BaseGroundY + y, max.z), Wall);
        }

        AddVinePatch(ref w, new int3(max.x + 1, BaseGroundY + 12, min.z + 4), 6, 8, false, ref rnd);
        AddVinePatch(ref w, new int3(max.x + 1, BaseGroundY + 11, max.z - 8), 5, 7, false, ref rnd);
    }

    static void BuildRightTraderWall(ref Writer w, int3 dims, ref DotNetRandom rnd)
    {
        // Тонкая полуразрушенная бетонная стенка за лавкой Торговца (толщина 2 вокселя — никаких широких ступенек!)
        var min = BaseWorldVoxel(dims, 8.8f, 0f, -3.4f);
        var max = BaseWorldVoxel(dims, 10.2f, 0f, 3.0f);
        int span = math.max(1, max.z - min.z);
        for (int z = min.z; z <= max.z; z++)
        {
            float tz = (float)(z - min.z) / span;
            int h = tz < 0.52f ? 11 + ((z / 4) % 2) : (tz < 0.80f ? 8 : 5);
            for (int x = min.x; x <= min.x + 1; x++)
            {
                w.Set(new int3(x, BaseGroundY - 1, z), Stone);
                for (int y = 0; y < h; y++)
                {
                    bool breached = y >= 4 && y <= 7 && tz > 0.36f && tz < 0.56f;
                    if (breached)
                        continue;
                    bool brick = y <= 2 && (((z / 2 + y / 2) % 7) == 0);
                    w.Set(new int3(x, BaseGroundY + y, z), brick ? Rust : Wall);
                }
            }
            if (z == min.z + span / 2 || z == min.z + (span * 3) / 4)
                w.Set(new int3(min.x, BaseGroundY + h, z), Rust);
        }
        AddVinePatch(ref w, new int3(min.x - 1, BaseGroundY + 10, min.z + 3), 8, 7, false, ref rnd);
    }

    static void BuildSubmergedLagoonRuins(ref Writer w, int3 dims)
    {
        // Затопленные бетонные балки в прозрачной лагуне (вид спереди слева и справа на концепте #1)
        SubmergedBeam(ref w, BaseWorldVoxel(dims, -6.4f, 0f, 9.2f), BaseWorldVoxel(dims, -3.2f, 0f, 11.8f), 2, 16);
        SubmergedBeam(ref w, BaseWorldVoxel(dims, -5.8f, 0f, 12.2f), BaseWorldVoxel(dims, -3.8f, 0f, 9.0f), 1, 15);
        SubmergedPillar(ref w, BaseWorldVoxel(dims, -6.8f, 0f, 11.4f), 16);

        SubmergedBeam(ref w, BaseWorldVoxel(dims, 5.8f, 0f, 9.8f), BaseWorldVoxel(dims, 8.8f, 0f, 12.2f), 2, 16);
        SubmergedPillar(ref w, BaseWorldVoxel(dims, 7.6f, 0f, 13.8f), 16);
    }

    static void SubmergedBeam(ref Writer w, int3 a, int3 b, int halfWidth, int topY)
    {
        int steps = math.max(math.abs(b.x - a.x), math.abs(b.z - a.z));
        for (int s = 0; s <= steps; s++)
        {
            float t = steps == 0 ? 0f : s / (float)steps;
            int cx = (int)math.round(math.lerp(a.x, b.x, t));
            int cz = (int)math.round(math.lerp(a.z, b.z, t));
            int beamTop = topY - (s % 5 == 0 ? 1 : 0);
            for (int dz = -halfWidth; dz <= halfWidth; dz++)
                for (int dx = -halfWidth; dx <= halfWidth; dx++)
                    for (int y = 10; y <= beamTop; y++)
                        w.Set(new int3(cx + dx, y, cz + dz), Wall);
            if (s == 1 || s == steps - 1)
                w.Set(new int3(cx, beamTop + 1, cz), Rust);
        }
    }

    static void SubmergedPillar(ref Writer w, int3 at, int topY)
    {
        for (int dz = -1; dz <= 1; dz++)
            for (int dx = -1; dx <= 1; dx++)
                for (int y = 10; y <= topY; y++)
                    w.Set(new int3(at.x + dx, y, at.z + dz), Wall);
        w.Set(new int3(at.x, topY + 1, at.z), Rust);
    }

    static void BuildLagoonColonnade(ref Writer w, int3 dims, ref DotNetRandom rnd)
    {
        // Затопленная арочная бетонная колоннада строго вдоль сетки Z — чистые плавные полуциркульные арки (как на концепте #2!)
        var origin = BaseWorldVoxel(dims, -12.8f, 0f, 17.5f);
        int bays = 3;
        int baySpan = 8;
        int totalLen = bays * baySpan + 2;
        int waterFloorY = 11;

        for (int u = 0; u <= totalLen; u++)
        {
            int local = u % baySpan;
            bool inPillar = local <= 1;
            int cz = origin.z + u;
            int entablatureTop = BaseGroundY + 9 - (u > totalLen - 5 ? (u - (totalLen - 5)) : 0);

            for (int off = -1; off <= 1; off++)
            {
                int px = origin.x + off;
                if (inPillar)
                {
                    for (int y = waterFloorY; y <= entablatureTop; y++)
                        w.Set(new int3(px, y, cz), Wall);
                }
                else
                {
                    int distMid = math.abs(local * 2 - 9);
                    int archBottom = BaseGroundY + 5 - (distMid * distMid) / 6;
                    for (int y = archBottom; y <= entablatureTop; y++)
                        w.Set(new int3(px, y, cz), Wall);
                }
            }

            if (u <= baySpan + 2)
            {
                int upperTop = BaseGroundY + 16 - (u / 4);
                for (int off = -1; off <= 1; off++)
                    for (int y = entablatureTop + 1; y <= upperTop; y++)
                    {
                        bool win = y >= BaseGroundY + 11 && y <= BaseGroundY + 14 && local >= 3 && local <= 6;
                        if (!win)
                            w.Set(new int3(origin.x + off, y, cz), Wall);
                    }
            }
        }
        for (int dz = 1; dz <= 10; dz++)
            if (rnd.Next(4) != 0)
                w.SetIfAir(new int3(origin.x + 1, BaseGroundY + 16, origin.z + dz), rnd.Next(3) == 0 ? LeavesAlt : Leaves);
        AddVinePatch(ref w, new int3(origin.x + 2, BaseGroundY + 12, origin.z + 2), 6, 8, false, ref rnd);
    }

    static void BuildIsletArch(ref Writer w, int3 dims)
    {
        // Полуразрушенная бетонная морская арка на дальнем правом островке (x = +17.5, z = +21.5)
        var center = BaseWorldVoxel(dims, 17.5f, 0f, 21.5f);
        int baseY = BaseGroundY;
        for (int dx = -5; dx <= 5; dx++)
        {
            bool pillar = math.abs(dx) >= 3;
            int top = pillar ? 11 - math.max(0, dx - 2) : 10;
            for (int dz = -1; dz <= 1; dz++)
            {
                if (pillar)
                    for (int y = -3; y <= top; y++)
                        w.Set(new int3(center.x + dx, baseY + y, center.z + dz), Wall);
                else
                {
                    int archBot = 6 - (dx * dx) / 2;
                    for (int y = archBot; y <= top; y++)
                        w.Set(new int3(center.x + dx, baseY + y, center.z + dz), Wall);
                }
            }
        }
        w.Set(new int3(center.x - 4, baseY + 12, center.z), Rust);
        for (int dx = -2; dx <= 1; dx++)
            w.SetIfAir(new int3(center.x + dx, baseY + 11, center.z + 1), dx % 2 == 0 ? Leaves : LeavesAlt);
    }

    // Лиана спускается сверху вниз вдоль стены — всегда опирается гранью на бетон
    static void AddVinePatch(ref Writer w, int3 start, int width, int drop, bool alongX, ref DotNetRandom rnd)
    {
        for (int u = 0; u < width; u++)
        {
            int len = 2 + rnd.Next(math.max(2, drop - 1));
            for (int v = 0; v < len; v++)
            {
                var p = start + (alongX ? new int3(u, -v, 0) : new int3(0, -v, u));
                bool touchesWall = false;
                for (int d = 0; d < 6; d++)
                {
                    var n = p;
                    n[d >> 1] += (d & 1) * 2 - 1;
                    byte b = w.Get(n);
                    if (b == Wall || b == Stone || b == Grass)
                    {
                        touchesWall = true;
                        break;
                    }
                }
                if (!touchesWall)
                    break;
                w.SetIfAir(p, rnd.Next(3) == 0 ? LeavesAlt : Leaves);
            }
        }
    }
}
