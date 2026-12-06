using Unity.Mathematics;
using static VoxelBlocks;

public static partial class ArenaDecorator
{
    internal const int FreighterHalfLength = 63, FreighterHalfWidth = 19;
    internal const int PlatformHalfLength = 28, PlatformHalfWidth = 12;
    internal const int ShipyardHalfLength = 34, ShipyardHalfWidth = 23;
    internal const int DebrisHalfLength = 15, DebrisHalfWidth = 8;
    internal const int BridgeConsole = -36, SalvageConsole = 11, YardConsole = 25;

    static void AtollLanding(ref Writer w, int3 root, int3 facing)
    {
        var across = new int3(-facing.z, 0, facing.x);
        for (int t = -5; t <= 31; t++)
        {
            for (int a = -6; a <= 6; a++)
            {
                var p = root + facing * t + across * a;
                w.Set(p, math.abs(a) == 6 && (t + 5) % 8 < 4 ? Marker : Wall);
                if (t >= 1)
                    w.Set(p + new int3(0, -1, 0), Wall);
            }
            if (t > 0 && t % 10 == 0)
                for (int side = -1; side <= 1; side += 2)
                    FillBox(ref w, root + facing * t + across * (5 * side), facing, across,
                        new int3(-1, -5, -1), new int3(1, 2, 1), Rust);
        }
        var pier = new AtollParts(w, root, facing);
        pier.Barrel(5, -4, 4);
        pier.Box(15, 18, 4, 5, 1, 2, Marker);
        pier.Box(26, 28, -5, -4, 1, 2, Marker);
    }

    static void HullSection(ref Writer w, int3 root, int3 facing, int3 across, int length, int width, int height, int passageSide)
    {
        for (int t = -length; t <= length; t++)
        {
            int railTop = height - math.max(0, math.abs(t) - length + 6) / 2;
            for (int a = -width; a <= width; a++)
            {
                var p = root + facing * t + across * a;
                w.Set(p + new int3(0, -1, 0), Metal);
                if (math.abs(a) < width - 1)
                    continue;
                if (a * passageSide > 0 && (t >= -9 && t <= -4 || t >= 8 && t <= 13))
                    continue;
                for (int y = 0; y < railTop; y++)
                    w.Set(p + new int3(0, y, 0), y == 8 || y == railTop - 1 ? Metal : Rust);
            }
        }
        for (int t = -length + 3; t <= length - 3; t += 8)
            for (int y = 0; y <= height - 2; y++)
            {
                int rib = width - (y < 4 ? 2 : 1);
                w.Set(root + facing * t - across * (passageSide * rib) + new int3(0, y, 0), Rust);
            }
    }

    static void Freighter(ref Writer w, int3 root, int3 facing, ref DotNetRandom rnd)
    {
        var across = new int3(-facing.z, 0, facing.x);
        int breachSide = rnd.Next(2) == 0 ? -1 : 1;
        for (int t = -FreighterHalfLength; t <= FreighterHalfLength; t++)
        {
            if (t >= 17 && t <= 22)
                continue;
            const int bowStart = 37;
            int narrow = math.max(0, t - bowStart) * (FreighterHalfWidth - 1) / (FreighterHalfLength - bowStart);
            int half = FreighterHalfWidth - narrow;
            for (int a = -half; a <= half; a++)
            {
                var p = root + facing * t + across * a;
                w.Set(p + new int3(0, -1, 0), a % 7 == 0 ? Rust : Metal);
                if (math.abs(a) < half - 1 && t > -FreighterHalfLength)
                    continue;

                // Два пролома в разных бортах и грузовой проём у кормы дают три входа с уровня дна.
                bool breach = a * breachSide > 0 && t >= -9 && t <= -3
                           || a * breachSide < 0 && t >= 15 && t <= 21
                           || t == -FreighterHalfLength && math.abs(a) <= 3;
                if (breach)
                    continue;
                int top = 14 + (t + FreighterHalfLength) / 8 % 4;
                for (int y = 0; y < top; y++)
                    w.Set(p + new int3(0, y, 0), y == 7 || y == top - 1 ? Metal : Rust);
            }
        }

        // Рубка у кормы, с проходом к палубе и окнами с трёх сторон.
        for (int t = -43; t <= -25; t++)
            for (int a = -9; a <= 9; a++)
                for (int y = 0; y <= 23; y++)
                {
                    bool wall = t == -43 || t == -25 || math.abs(a) == 9;
                    bool door = (t == -25 || t == -43) && math.abs(a) <= 3 && y < 10;
                    bool window = y >= 6 && y <= 9 && (t == -43 && math.abs(a) <= 6
                        || math.abs(a) == 9 && t >= -40 && t <= -28 && (t + 43) % 6 < 4);
                    if (y == 23 || wall && !door && !window)
                        w.Set(root + facing * t + across * a + new int3(0, y, 0), y >= 18 ? Metal : Rust);
                }
        FillBox(ref w, root + facing * -39, facing, across, new int3(-3, 24, -3), new int3(3, 31, 3), Rust);
        FillBox(ref w, root + facing * -29, facing, across, new int3(-1, 24, -1), new int3(1, 40, 1), Metal);
        FillBox(ref w, root + facing * -29, facing, across, new int3(0, 37, -8), new int3(1, 38, 8), Metal);

        var bridge = root + facing * BridgeConsole;
        FillBox(ref w, bridge + across * 5, facing, across, new int3(-2, 0, -1), new int3(2, 3, 1), Tech);
        FillBox(ref w, bridge - across * 5, facing, across, new int3(-2, 0, -1), new int3(2, 2, 1), Rust);

        // Грузовые секции смещены к разным бортам. Средний проход и центр под ящик свободны.
        Cargo(ref w, root + facing * -15 + across * (7 * breachSide), facing, across, 6 + rnd.Next(3));
        Cargo(ref w, root + facing * 8 - across * (8 * breachSide), facing, across, 5 + rnd.Next(3));
        Cargo(ref w, root + facing * 27 + across * (5 * breachSide), facing, across, 4 + rnd.Next(3));
    }

    static void SalvagePlatform(ref Writer w, int3 root, int3 facing, AtollPlatform type, ref DotNetRandom rnd)
    {
        var site = new AtollParts(w, root, facing);
        int side = rnd.Next(2) == 0 ? -1 : 1;
        site.Box(-PlatformHalfLength, PlatformHalfLength, -PlatformHalfWidth, PlatformHalfWidth, -1, -1, Metal);
        for (int a = -11; a <= 11; a += 22)
            for (int t = -24; t <= 24; t += 8)
                site.Box(t - 1, t + 1, a - 1, a + 1, -3, 2, Rust);

        switch (type)
        {
            case AtollPlatform.CargoBarge:
                site.Boat(-5, 6 * side, 19, 5, 5);
                site.Container(-10, 6 * side, 6, 4, 1, 7, Rust);
                site.Container(9, -7 * side, 7, 4, 0, 8, Metal);
                break;
            case AtollPlatform.PontoonWorkshop:
                site.Shed(-13, 6 * side, 11, 6, 13, true);
                site.Engine(-10, 6 * side, 6, 4);
                site.Bench(17, -7 * side);
                break;
            case AtollPlatform.SortingDeck:
                site.Scrap(-15, 6 * side);
                site.Scrap(15, -7 * side);
                site.Reel(-1, 8 * side);
                site.Container(-18, -8 * side, 5, 3, 0, 5, Rust);
                break;
            case AtollPlatform.PumpStation:
                site.Engine(-11, 6 * side, 8, 5);
                site.Box(-21, -13, -2, 2, 4, 6, Metal);
                site.Box(-22, -20, -2, 2, 0, 6, Metal);
                site.Shed(19, -6 * side, 7, 5, 12, false);
                break;
            case AtollPlatform.CraneFloat:
                site.Gantry(-13, 9, 26);
                site.Container(-18, 5 * side, 5, 4, 0, 6, Rust);
                site.Scrap(18, -7 * side);
                break;
            case AtollPlatform.FuelPontoon:
                site.FuelTank(-13, 6 * side);
                site.Barrel(-7, -7 * side, 5);
                site.Barrel(-13, -7 * side, 5);
                site.Barrel(18, -7 * side, 5);
                site.Box(-22, -20, -10, 10, 0, 1, Marker);
                break;
        }
        site.Box(SalvageConsole + 1, SalvageConsole + 3, -7 * side - 2, -7 * side + 2, 0, 2, Tech);
    }

    static void Cargo(ref Writer w, int3 root, int3 facing, int3 across, int height)
    {
        for (int t = -5; t <= 5; t++)
            for (int a = -3; a <= 3; a++)
                for (int y = 0; y < height; y++)
                    if (math.abs(t) == 5 || math.abs(a) == 3 || y == height - 1)
                        w.Set(root + facing * t + across * a + new int3(0, y, 0), t % 3 == 0 ? Metal : Rust);
    }

    static void FillBox(ref Writer w, int3 root, int3 facing, int3 across, int3 min, int3 max, byte block)
    {
        for (int t = min.x; t <= max.x; t++)
            for (int y = min.y; y <= max.y; y++)
                for (int a = min.z; a <= max.z; a++)
                    w.Set(root + facing * t + across * a + new int3(0, y, 0), block);
    }
}
