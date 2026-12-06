using Unity.Mathematics;
using static VoxelBlocks;

public static partial class ArenaDecorator
{
    internal const int FreighterHalfLength = 63, FreighterHalfWidth = 19;
    internal const int PlatformHalfLength = 28, PlatformHalfWidth = 12;
    internal const int ShipyardHalfLength = 34, ShipyardHalfWidth = 23;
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
    }

    static void Shipyard(ref Writer w, int3 root, int3 facing, ref DotNetRandom rnd)
    {
        var across = new int3(-facing.z, 0, facing.x);
        FillBox(ref w, root, facing, across, new int3(-ShipyardHalfLength, -1, -ShipyardHalfWidth),
            new int3(ShipyardHalfLength, -1, ShipyardHalfWidth), Wall);

        // Продольный проезд между распоротыми корпусами. Через проломы можно уйти в боковые доки.
        int side = rnd.Next(2) == 0 ? -1 : 1;
        for (int t = -ShipyardHalfLength; t <= ShipyardHalfLength; t++)
            if ((t + ShipyardHalfLength) % 10 < 5)
                for (int edge = -1; edge <= 1; edge += 2)
                    w.Set(root + facing * t + across * (edge * 5) + new int3(0, -1, 0), Marker);

        HullSection(ref w, root - facing * 5 + across * (side * 13), facing, across, 22, 7, 18, -side);
        HullSection(ref w, root + facing * 5 - across * (side * 13), facing, across, 18, 6, 13, side);

        // Портальный кран обозначает выход из верфи в лагуну. Опоры вне проезда.
        var crane = root + facing * 25;
        int craneTop = 34 + rnd.Next(10);
        for (int leg = -1; leg <= 1; leg += 2)
        {
            var foot = crane + across * (leg * 20);
            FillBox(ref w, foot, facing, across, new int3(-3, 0, -3), new int3(3, 3, 3), Wall);
            FillBox(ref w, foot, facing, across, new int3(-2, 4, -2), new int3(2, craneTop, 2), Rust);
            for (int y = 20; y <= 29; y++)
                FillBox(ref w, foot - across * (leg * (y - 20)), facing, across,
                    new int3(-1, y, -1), new int3(1, y, 1), Metal);
        }
        FillBox(ref w, crane, facing, across, new int3(-2, craneTop - 3, -23), new int3(2, craneTop, 23), Rust);
        for (int a = -22; a <= 22; a += 4)
            FillBox(ref w, crane + across * a, facing, across,
                new int3(-3, craneTop - 3, 0), new int3(3, craneTop - 2, 1), Marker);
        FillBox(ref w, crane + across * (side * 8), facing, across,
            new int3(-2, craneTop - 10, -2), new int3(2, craneTop - 4, 2), Metal);
        FillBox(ref w, root + facing * YardConsole + across * 13, facing, across,
            new int3(-2, 0, -1), new int3(2, 3, 1), Tech);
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

    static void SalvagePlatform(ref Writer w, int3 root, int3 facing, ref DotNetRandom rnd)
    {
        var across = new int3(-facing.z, 0, facing.x);
        var deckMin = new int3(-PlatformHalfLength, -1, -PlatformHalfWidth);
        var deckMax = new int3(PlatformHalfLength, -1, PlatformHalfWidth);
        FillBox(ref w, root, facing, across, deckMin, deckMax, Metal);
        for (int t = -PlatformHalfLength + 2; t <= PlatformHalfLength - 2; t += 6)
            for (int sideIndex = -1; sideIndex <= 1; sideIndex += 2)
                FillBox(ref w, root + facing * t + across * (sideIndex * PlatformHalfWidth), facing, across,
                    new int3(-1, -3, -1), new int3(1, 2, 1), Rust);

        // Настил открывается на мелководье с обеих сторон. Сварочный навес и штабель
        // закрывают обзор по диагонали, оставляя сквозной проход вдоль середины.
        int side = rnd.Next(2) == 0 ? -1 : 1;
        Cargo(ref w, root - facing * 9 + across * (8 * side), facing, across, 5 + rnd.Next(4));
        var shed = root + facing * SalvageConsole - across * (7 * side);
        for (int t = -5; t <= 5; t++)
            for (int a = -4; a <= 4; a++)
            {
                var p = shed + facing * t + across * a;
                w.Set(p + new int3(0, 10, 0), ((t + a) & 1) == 0 ? Metal : Rust);
                if (t == 5 || math.abs(t) == 5 && math.abs(a) == 4)
                    for (int y = 0; y < 10; y++)
                        w.Set(p + new int3(0, y, 0), Rust);
            }
        FillBox(ref w, shed, facing, across, new int3(1, 0, -2), new int3(3, 2, 2), Tech);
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
