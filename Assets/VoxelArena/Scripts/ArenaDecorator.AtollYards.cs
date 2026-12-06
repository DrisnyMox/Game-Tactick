using Unity.Mathematics;
using static VoxelBlocks;

public static partial class ArenaDecorator
{
    static void Shipyard(ref Writer w, int3 root, int3 facing, AtollYard type, ref DotNetRandom rnd)
    {
        var yard = new AtollParts(w, root, facing);
        yard.Box(-ShipyardHalfLength, ShipyardHalfLength, -ShipyardHalfWidth, ShipyardHalfWidth, -1, -1, Wall);
        yard.Box(-34, 34, -23, -22, -1, -1, Rust);
        yard.Box(-34, 34, 22, 23, -1, -1, Rust);
        for (int t = -32; t <= 30; t += 8)
        {
            yard.Box(t, t + 3, -5, -5, -1, -1, Marker);
            yard.Box(t, t + 3, 5, 5, -1, -1, Marker);
        }

        int side = rnd.Next(2) == 0 ? -1 : 1;
        switch (type)
        {
            case AtollYard.DryDock:
                yard.Hull(-5, 12 * side, 24, 9, 19, -side);
                yard.Gantry(20, 19, 36 + rnd.Next(7));
                yard.Reel(-17, -13 * side);
                yard.Scrap(5, -16 * side);
                yard.Bench(16, -14 * side);
                break;
            case AtollYard.Warehouse:
                yard.Shed(-9, -13 * side, 21, 9, 20, false);
                yard.Shed(12, 15 * side, 13, 7, 15, false);
                yard.Container(-14, 13 * side, 8, 5, 0, 9, Metal);
                yard.Container(10, -9 * side, 6, 5, 0, 8, Rust);
                yard.Container(25, -10 * side, 5, 3, 0, 6, Metal);
                yard.Barrel(-23, 17 * side, 4);
                break;
            case AtollYard.RepairCourt:
                yard.Shed(-16, -14 * side, 14, 8, 14, true);
                yard.Shed(9, 14 * side, 16, 8, 14, true);
                yard.Engine(-17, -14 * side, 7, 4);
                yard.Boat(10, 14 * side, 11, 5, 6);
                yard.Bench(-12, 10 * side);
                yard.Bench(9, -13 * side);
                yard.Reel(18, -19 * side);
                break;
            case AtollYard.Breakers:
                yard.Hull(-18, -13 * side, 13, 8, 16, side);
                yard.Hull(9, 12 * side, 14, 8, 14, -side);
                yard.Gantry(-1, 19, 29 + rnd.Next(5));
                yard.Scrap(-18, 13 * side);
                yard.Scrap(16, -14 * side);
                yard.Reel(27, -17 * side);
                break;
            case AtollYard.EngineYard:
                yard.Shed(-17, -13 * side, 15, 8, 15, true);
                yard.Engine(-18, -13 * side, 10, 5);
                yard.Engine(-11, 12 * side, 11, 6);
                yard.Engine(11, -13 * side, 8, 6);
                yard.PipeStock(14, 14 * side);
                yard.Bench(22, -13 * side);
                break;
            case AtollYard.Boathouse:
                yard.Shed(-5, 10 * side, 22, 11, 18, true);
                yard.Boat(-12, 13 * side, 12, 6, 8);
                yard.Boat(17, -12 * side, 14, 6, 6);
                yard.Shed(-15, -14 * side, 10, 7, 12, false);
                yard.Reel(4, -14 * side);
                yard.Barrel(20, 13 * side, 5);
                break;
            case AtollYard.Scrapyard:
                yard.Scrap(-22, 12 * side);
                yard.Scrap(-9, -14 * side);
                yard.Scrap(10, 13 * side);
                yard.Scrap(24, -15 * side);
                yard.PipeStock(-23, -15 * side);
                yard.Container(11, -10 * side, 6, 4, 0, 6, Metal);
                yard.Shed(25, 15 * side, 5, 6, 12, true);
                break;
            case AtollYard.CargoTerminal:
                yard.Gantry(-12, 20, 38 + rnd.Next(6));
                yard.Container(-22, 13 * side, 9, 5, 0, 9, Rust);
                yard.Container(-22, 13 * side, 8, 5, 10, 8, Metal);
                yard.Container(-10, -13 * side, 8, 5, 0, 8, Metal);
                yard.Container(13, 12 * side, 10, 5, 0, 8, Metal);
                yard.Container(19, -14 * side, 8, 6, 0, 7, Rust);
                yard.Container(18, -14 * side, 6, 5, 8, 7, Rust);
                break;
            case AtollYard.Workshops:
                yard.Shed(-21, -14 * side, 8, 7, 14, false);
                yard.Shed(1, -13 * side, 8, 8, 13, false);
                yard.Shed(23, -14 * side, 7, 7, 14, true);
                yard.Shed(-8, 14 * side, 11, 7, 16, true);
                yard.Bench(-10, 12 * side);
                yard.Scrap(15, 14 * side);
                yard.Barrel(-10, -13 * side, 4);
                yard.Reel(14, -18 * side);
                break;
        }
        // Ящик остаётся в центре, разборная аппаратура — у выхода на мелководье.
        yard.Box(YardConsole - 2, YardConsole + 2, 12, 14, 0, 3, Tech);
    }

    static void ShoreDetails(ref Writer w, int3 root, int3 facing, AtollDebris type, ref DotNetRandom rnd)
    {
        var site = new AtollParts(w, root, facing);
        int side = rnd.Next(2) == 0 ? -1 : 1;
        switch (type)
        {
            case AtollDebris.GroundedBarge:
                site.Boat(0, 0, 14, 7, 7);
                site.Container(-5, 0, 5, 4, 1, 6, Rust);
                site.Barrel(5, 3 * side, 4);
                break;
            case AtollDebris.BrokenHull:
                site.Hull(-2, -1, 12, 6, 10 + rnd.Next(4), side);
                site.Scrap(9, 3 * side);
                break;
            case AtollDebris.DockStores:
                site.Scrap(-5, -2 * side);
                site.Reel(3, 3 * side);
                site.Barrel(10, -2 * side, 4);
                break;
            case AtollDebris.PipeStock:
                site.PipeStock(-5, 1);
                site.Container(8, 0, 6, 5, 0, 5, Metal);
                break;
        }
    }

    // Координаты деталей относительно палубы: t вдоль, a поперёк, y над настилом.
    struct AtollParts
    {
        Writer writer;
        readonly int3 root, forward, across;

        public AtollParts(Writer writer, int3 root, int3 facing)
        {
            this.writer = writer;
            this.root = root;
            forward = facing;
            across = new int3(-facing.z, 0, facing.x);
        }

        public void Box(int t0, int t1, int a0, int a1, int y0, int y1, byte block) =>
            FillBox(ref writer, root, forward, across, new int3(t0, y0, a0), new int3(t1, y1, a1), block);

        public void Hull(int t, int a, int length, int width, int height, int passage) =>
            HullSection(ref writer, root + forward * t + across * a, forward, across, length, width, height, passage);

        public void Gantry(int t, int halfSpan, int height)
        {
            for (int side = -1; side <= 1; side += 2)
            {
                int a = side * halfSpan;
                Box(t - 3, t + 3, a - 2, a + 2, 0, 3, Wall);
                Box(t - 2, t + 2, a - 1, a + 1, 4, height, Rust);
                for (int d = 1; d <= 6; d++)
                {
                    int brace = a - side * d;
                    Box(t - 1, t + 1, brace, brace, height - 9 + d, height - 8 + d, Metal);
                }
            }
            Box(t - 2, t + 2, -halfSpan - 1, halfSpan + 1, height - 3, height, Rust);
            for (int a = -halfSpan; a <= halfSpan; a += 4)
                Box(t - 3, t + 3, a, a + 1, height - 3, height - 2, Marker);
            int carriage = halfSpan / 3;
            Box(t - 2, t + 2, carriage - 2, carriage + 2, height - 6, height - 4, Metal);
            Box(t, t, carriage, carriage, height - 12, height - 7, Rust);
            Box(t - 1, t + 1, carriage, carriage + 1, height - 13, height - 12, Metal);
        }

        public void Container(int t, int a, int length, int width, int floor, int height, byte shell)
        {
            int top = floor + height;
            for (int edge = -1; edge <= 1; edge += 2)
            {
                int rail = a + edge * width;
                Box(t - length, t + length, rail, rail, floor, top, shell);
                for (int rib = t - length; rib <= t + length; rib += 3)
                    Box(rib, rib, rail, rail, floor + 1, top - 1, shell == Rust ? Metal : Rust);
            }
            Box(t - length, t + length, a - width, a + width, floor, floor, Metal);
            Box(t - length, t + length, a - width, a + width, top, top, shell);
            Box(t + length, t + length, a - width + 1, a + width - 1, floor + 1, top - 1, shell);
            Box(t + length, t + length, a - 1, a + 1, floor + 2, floor + 2, Marker);
        }

        public void Shed(int t, int a, int length, int width, int height, bool open)
        {
            int start = t - length, end = t + length;
            for (int edge = -1; edge <= 1; edge += 2)
            {
                int wall = a + edge * width;
                for (int x = start; x <= end; x += length)
                    Box(x, x, wall, wall, 0, height - 1, Rust);
                for (int x = start; x <= end; x++)
                {
                    bool opening = (x - start) % 7 >= 2 && (x - start) % 7 <= 5;
                    if (!open || edge > 0 && x >= t)
                    {
                        Box(x, x, wall, wall, 0, opening ? 4 : height - 1, Rust);
                        if (opening)
                            Box(x, x, wall, wall, 8, height - 1, Metal);
                    }
                }
            }
            if (!open)
            {
                Box(end, end, a - width, a + width, 0, height - 1, Rust);
                Box(start, start, a - width, a + width, 10, height - 1, Metal);
                Box(start, start, a - width, a - 5, 0, 9, Rust);
                Box(start, start, a + 5, a + width, 0, 9, Rust);
                Box(start - 2, start, a - 3, a + 3, 10, 10, Marker);
            }
            // Кровля с коньком и чередованием ржавых и стальных листов.
            for (int strip = -width; strip <= width; strip++)
            {
                int roof = height + (width - math.abs(strip)) / 3;
                for (int x = start; x <= end; x++)
                    Box(x, x, a + strip, a + strip, roof - 1, roof,
                        ((x - start) / 4 + (strip + width) / 3) % 4 == 0 ? Rust : Metal);
            }
        }

        public void Boat(int t, int a, int length, int width, int height)
        {
            for (int offset = -length; offset <= length; offset++)
            {
                int half = math.max(1, width - math.max(0, offset - length / 2) * width / (length - length / 2));
                int x = t + offset;
                Box(x, x, a - half, a + half, 0, 0, Metal);
                int gunwale = offset < -length + 4 ? height - 2 : height;
                for (int side = -1; side <= 1; side += 2)
                {
                    int rail = a + side * half;
                    Box(x, x, rail, rail, 1, gunwale - 1, Rust);
                    Box(x, x, rail, rail, gunwale, gunwale, Metal);
                }
            }
            Box(t + length / 2, t + length / 2 + 3, a - 2, a + 2, 1, height + 1, Rust);
            Box(t - length + 4, t - length + 7, a - 2, a + 2, 1, 2, Wood);
        }

        public void Engine(int t, int a, int length, int radius)
        {
            Box(t - length, t + length, a - 3, a + 3, 0, 1, Rust);
            Tube(t, a, radius + 1, length, radius, Metal);
            Tube(t - length + 1, a, radius + 1, 1, radius + 1, Rust);
            Tube(t + length - 1, a, radius + 1, 1, radius + 1, Rust);
            Box(t - 2, t + 2, a - 2, a + 2, radius * 2, radius * 2 + 3, Rust);
            Box(t - 2, t, a - 1, a + 1, radius * 2 + 4, radius * 2 + 4, Marker);
        }

        public void FuelTank(int t, int a)
        {
            Box(t - 6, t + 6, a - 3, a + 3, 0, 1, Rust);
            Tube(t, a, 6, 8, 5, Rust);
            for (int offset = -6; offset <= 6; offset += 6)
                Tube(t + offset, a, 6, 0, 5, Metal);
            Tube(t - 9, a, 6, 0, 4, Rust);
            Tube(t + 9, a, 6, 0, 4, Rust);
            Box(t - 1, t + 1, a - 1, a + 1, 11, 12, Marker);
        }

        void Tube(int t, int a, int y, int length, int radius, byte material)
        {
            for (int h = -radius; h <= radius; h++)
            {
                int half = (int)math.sqrt(radius * radius - h * h);
                Box(t - length, t + length, a - half, a + half, y + h, y + h, material);
            }
        }

        public void PipeStock(int t, int a)
        {
            Box(t - 8, t + 8, a - 5, a + 5, 0, 1, Wood);
            for (int row = -1; row <= 1; row++)
            {
                Tube(t, a + row * 4, 3, 8, 2, row == 0 ? Rust : Metal);
                if (row != 0)
                    Tube(t - 1, a + row * 2, 7, 7, 2, Rust);
            }
        }

        public void Reel(int t, int a)
        {
            Tube(t, a, 4, 2, 3, Rust);
            Tube(t - 3, a, 4, 0, 4, Metal);
            Tube(t + 3, a, 4, 0, 4, Metal);
        }

        public void Barrel(int t, int a, int height)
        {
            Box(t - 1, t + 1, a - 2, a + 2, 0, height, Rust);
            Box(t - 2, t + 2, a - 1, a + 1, 0, height, Rust);
            for (int y = 1; y < height; y += 3)
            {
                Box(t - 1, t + 1, a - 2, a + 2, y, y, Metal);
                Box(t - 2, t + 2, a - 1, a + 1, y, y, Metal);
            }
        }

        public void Scrap(int t, int a)
        {
            Box(t - 6, t + 6, a - 4, a + 4, 0, 1, Rust);
            Box(t - 4, t + 6, a - 3, a + 3, 2, 2, Metal);
            Box(t - 4, t + 2, a - 2, a + 3, 3, 4, Rust);
            for (int step = 0; step < 7; step++)
                Box(t - 3, t + 3, a - 4 + step / 2, a - 3 + step / 2, step, step, step == 6 ? Metal : Rust);
        }

        public void Bench(int t, int a)
        {
            Box(t - 4, t - 3, a - 2, a + 2, 0, 3, Rust);
            Box(t + 3, t + 4, a - 2, a + 2, 0, 3, Rust);
            Box(t - 4, t + 4, a - 2, a + 2, 4, 4, Metal);
            Box(t - 3, t - 1, a, a + 1, 5, 6, Tech);
            Box(t + 1, t + 3, a - 1, a, 5, 5, Rust);
        }
    }
}
