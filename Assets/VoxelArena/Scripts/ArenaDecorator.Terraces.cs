using Unity.Mathematics;
using static VoxelBlocks;

public static partial class ArenaDecorator
{
    static readonly int3 East = new(1, 0, 0);
    static readonly int3 North = new(0, 0, 1);
    static readonly int3 Up = new(0, 1, 0);

    static void Masonry(ref Writer w, int3 p, int x0, int y0, int z0, int x1, int y1, int z1, byte block)
    {
        FillBox(ref w, p, East, North, new int3(x0, y0, z0), new int3(x1, y1, z1), block);
    }

    // Лента из арок. Через каждый пролёт можно пройти. Пята, архивольт и замковый камень
    // немного выступают за плоскость стены, чтобы рисунок читался в тени галереи.
    static void Arcade(ref Writer w, int3 center, int3 along, int bays, int radius, int spring, int height)
    {
        var across = new int3(-along.z, 0, along.x);
        int span = 2 * radius + 4;
        int3 start = center - along * (bays * span / 2);
        for (int i = 0; i <= bays; i++)
        {
            var p = start + along * (span * i);
            Masonry(ref w, p, -1, 0, -1, 1, height - 1, 1, Wall);
            Masonry(ref w, p, -2, 0, -2, 2, 1, 2, Stone);
            Masonry(ref w, p, -2, 2, -2, 2, 2, 2, Marker);
            Masonry(ref w, p, -2, spring - 2, -2, 2, spring - 1, 2, Marker);
            for (int side = -1; side <= 1; side += 2)
                for (int y = 3; y < spring - 2; y++)
                    w.Set(p + across * side + Up * y, Marker);
            if (i == bays) break;
            var arch = p + along * (span / 2);
            for (int a = -radius; a <= radius; a++)
            {
                int bottom = spring + (int)math.round(math.sqrt(radius * radius - a * a) * 0.82f);
                for (int y = bottom; y < height; y++)
                {
                    int width = y < bottom + 2 ? 2 : 1;
                    byte block = y < bottom + 2 ? Marker : Wall;
                    if (a == 0 && y <= bottom + 2) block = Metal;
                    for (int d = -width; d <= width; d++)
                        w.Set(arch + along * a + Up * y + across * d, block);
                }
            }
        }
    }

    static void Balustrade(ref Writer w, int3 start, int3 axis, int length)
    {
        for (int i = 0; i <= length; i++)
        {
            var p = start + axis * i;
            bool post = i % 10 == 0 || i == length;
            w.Set(p, Wall);
            if (i % 2 == 0 || post)
                for (int y = 1; y < 4; y++)
                    w.Set(p + Up * y, post ? Wall : Marker);
            w.Set(p + Up * 4, Marker);
            if (post) w.Set(p + Up * 5, Metal);
        }
    }

    // Куст лежит на карнизе. Каждый свес начинается на общей ветке и соединён с ней гранью.
    static void Creeper(ref Writer w, int3 ledge, int3 axis, int width, int drop, bool flowers, ref DotNetRandom rnd)
    {
        for (int a = -width; a <= width; a++)
        {
            var p = ledge + axis * a;
            int length = rnd.Next(drop) + 1;
            int crown = 1 + rnd.Next(3);
            for (int y = -length; y <= crown; y++)
            {
                bool bloom = flowers && y > -4 && rnd.Next(3) != 0;
                byte leaf = rnd.Next(3) == 0 ? LeavesAlt : Leaves;
                w.Set(p + Up * y, bloom ? (rnd.Next(3) == 0 ? TeamOne : TeamTwo) : leaf);
            }
        }
    }

    static void Palace(ref Writer w, int3 root, ref DotNetRandom rnd)
    {
        // Снизу сквозная галерея с ящиком. Наверх можно подняться со стороны воды и со двора.
        Masonry(ref w, root, -30, -1, -61, 30, -1, 61, Wall);
        for (int side = -1; side <= 1; side += 2)
        {
            Arcade(ref w, root + East * (28 * side), North, 10, 4, 8, 13);
            Arcade(ref w, root + North * (58 * side), East, 4, 5, 8, 13);
            for (int step = 0; step < 13; step++)
                for (int a = -10; a <= 10; a++)
                {
                    int x = side * (55 - step * 2);
                    int top = step + (math.abs(a) >= 9 ? 3 : 0);
                    for (int y = 0; y <= top; y++)
                        for (int d = 0; d < 2; d++)
                            w.Set(root + East * (x - side * d) + Up * y + North * a, y == top ? Marker : Wall);
                }
            for (int z = -40; z <= 40; z += 20)
            {
                if (z == 0) continue;
                Masonry(ref w, root, side * 14 - 2, 0, z - 2, side * 14 + 2, 12, z + 2, Wall);
            }
        }
        Masonry(ref w, root, -31, 12, -62, 31, 12, 62, Marker);
        var terrace = root + Up * 13;
        for (int side = -1; side <= 1; side += 2)
        {
            for (int bank = -1; bank <= 1; bank += 2)
            {
                var edge = terrace + East * (30 * bank);
                Balustrade(ref w, edge + North * (11 * side), North * side, 49);
                Creeper(ref w, edge + East * (2 * bank) + North * (side * 22) - Up, North, 7, 11, true, ref rnd);
                Creeper(ref w, edge + East * (2 * bank) + North * (side * 49) - Up, North, 5, 9, false, ref rnd);
            }
            Balustrade(ref w, terrace - East * 30 + North * (61 * side), East, 60);
        }

        // Верхний двор открыт к воде. Две лоджии и отступающий центральный зал.
        Arcade(ref w, terrace + East * 19, North, 6, 7, 14, 23);
        Arcade(ref w, terrace + East * 2, North, 2, 7, 14, 23);
        Masonry(ref w, terrace, -1, 22, -54, 22, 22, 54, Wall);
        for (int side = -1; side <= 1; side += 2)
        {
            var wing = terrace + North * (36 * side);
            Arcade(ref w, wing - East * 17, North, 2, 7, 14, 23);
            for (int edge = -1; edge <= 1; edge += 2)
                Arcade(ref w, wing + East + North * (18 * edge), East, 2, 7, 14, 23);
            Masonry(ref w, wing, -20, 22, -20, 22, 22, 20, Wall);
            Masonry(ref w, wing, -21, 23, -21, 23, 23, 21, Marker);
            var roof = wing + Up * 24;
            Balustrade(ref w, roof - East * 20 - North * 20, North, 40);
            Balustrade(ref w, roof - East * 20 + North * (20 * side), East, 42);
            Creeper(ref w, roof - East * 22 - Up + North * (10 * side), North, 6, 13, true, ref rnd);
            Creeper(ref w, roof - East * 22 - Up - North * (14 * side), North, 5, 18, false, ref rnd);
            var tower = roof + East * 7;
            Arcade(ref w, tower - East * 10, North, 2, 4, 10, 16);
            Arcade(ref w, tower + East * 10, North, 2, 4, 10, 16);
            Masonry(ref w, tower, -13, 15, -14, 13, 15, 14, Marker);
            Cupola(ref w, tower + Up * 16, 11);
        }
        var hall = terrace + Up * 23 + East * 10;
        Arcade(ref w, hall - East * 9, North, 3, 4, 12, 19);
        Arcade(ref w, hall + East * 9, North, 3, 4, 12, 19);
        Masonry(ref w, hall, -12, 18, -21, 12, 19, 21, Marker);
        Cupola(ref w, hall + Up * 20, 12);
        // Полосатая маркиза над входом.
        for (int x = 0; x <= 10; x++)
            for (int z = -10; z <= 10; z++)
            {
                var p = terrace + new int3(2 - x, 19 - x / 3, z);
                byte cloth = (z + 10) % 5 == 0 ? Marker : TeamTwoDark;
                w.Set(p, cloth);
                w.Set(p - Up, cloth);
            }
        Relics(ref w, root, East);
    }

    static void Cupola(ref Writer w, int3 center, int r)
    {
        for (int z = -r; z <= r; z++)
            for (int x = -r; x <= r; x++)
            {
                int d = x * x + z * z;
                if (d > r * r) continue;
                int h = (int)math.round(math.sqrt(r * r - d) * 0.78f);
                for (int y = 0; y <= h; y++)
                    w.Set(center + new int3(x, y, z), x == 0 || z == 0 || y == 0 ? Metal : Rust);
            }
        Masonry(ref w, center, 0, 0, 0, 0, r + 2, 0, Metal);
    }

    static void Relics(ref Writer w, int3 root, int3 facing)
    {
        var across = new int3(-facing.z, 0, facing.x);
        for (int side = -1; side <= 1; side += 2)
        {
            var p = root + across * (9 * side);
            Masonry(ref w, p, -2, 0, -2, 2, 2, 2, Wall);
            Masonry(ref w, p, -2, 3, -2, 2, 3, 2, Metal);
            Masonry(ref w, p, -1, 4, -1, 1, 4, 1, Tech);
        }
    }

    static void Pavilion(ref Writer w, int3 root, int3 facing, byte variant, ref DotNetRandom rnd)
    {
        var across = new int3(-facing.z, 0, facing.x);
        Masonry(ref w, root, -20, -1, -20, 20, -1, 20, Wall);
        for (int side = -1; side <= 1; side += 2)
        {
            var edge = root + across * (side * 17);
            if (variant == 0)
            {
                // Ротонда с четырьмя входами.
                Arcade(ref w, edge, facing, 2, 6, 10, 18);
                Arcade(ref w, root + facing * (side * 16), across, 2, 6, 10, 18);
            }
            else if (variant == 1)
            {
                // Открытая садовая колоннада с цветами на карнизе.
                Arcade(ref w, edge, facing, 2, 7, 11, 19);
                FillBox(ref w, edge, facing, across, new int3(-21, 19, -3), new int3(21, 19, 3), Marker);
                Creeper(ref w, edge + across * (side * 4) + Up * 19, facing, 6, 11, true, ref rnd);
            }
            else
            {
                // Разрушенный дворик, две смещённые стены оставляют прострел по диагонали.
                FillBox(ref w, edge, facing, across, new int3(-18, 0, -1), new int3(4, 4, 1), Wall);
                Arcade(ref w, edge - facing * 7, facing, 1, 7, 10, 18);
                Masonry(ref w, edge + facing * 16, -2, 0, -2, 2, 6 + rnd.Next(9), 2, Wall);
                Creeper(ref w, edge - facing * 7 + Up * 18, facing, 8, 4, false, ref rnd);
            }
        }
        if (variant == 0)
        {
            Masonry(ref w, root, -20, 18, -20, 20, 18, 20, Marker);
            Cupola(ref w, root + Up * 19, 13);
            Creeper(ref w, root - facing * 21 + Up * 18, across, 7, 10, true, ref rnd);
        }
        Relics(ref w, root, facing);
    }

    static void Aqueduct(ref Writer w, int3 bed, ref DotNetRandom rnd)
    {
        // Середина арки выше парусов. Два малых пролёта продолжают тропы под акведуком.
        for (int x = -73; x <= 73; x++)
        {
            int a = math.abs(x);
            int bottom = 0;
            if (a <= 33)
                bottom = 19 + (int)math.round(math.sqrt(33 * 33 - a * a) * 0.84f);
            else if (math.abs(a - 56) <= 10)
                bottom = 14 + (int)math.round(math.sqrt(100 - (a - 56) * (a - 56)));
            int cap = 54 + rnd.Next(3);
            for (int y = bottom; y <= cap; y++)
            {
                bool arch = bottom > 0 && y <= bottom + 3;
                bool cornice = y == 49 || y == 51;
                int depth = arch || cornice || y < 9 ? 8 : 6;
                byte block = y >= 52 ? (y == cap ? LeavesAlt : Leaves)
                    : arch ? Wall : cornice ? Marker : Stone;
                for (int z = -depth; z <= depth; z++)
                    w.Set(bed + new int3(x, y, z), block);
            }
        }
        // Заросшие участки разной высоты ломают прямой силуэт над пролётом.
        for (int x = -65; x <= 65; x += 11 + rnd.Next(6))
        {
            int h = 5 + rnd.Next(10);
            for (int a = -9; a <= 9; a++)
                for (int z = -5; z <= 5; z++)
                {
                    int top = h - (a * a + z * z) / 8 + rnd.Next(3);
                    for (int y = 0; y < top; y++)
                        w.Set(bed + new int3(x + a, 54 + y, z), y + 2 >= top ? LeavesAlt : Leaves);
                }
        }
        for (int side = -1; side <= 1; side += 2)
        {
            for (int x = -68; x <= 68; x += 17)
            {
                var p = bed + new int3(x + rnd.Next(6) - 3, 51, side * 9);
                Creeper(ref w, p, East, 5 + rnd.Next(4), 6 + rnd.Next(12), rnd.Next(4) == 0, ref rnd);
            }
            for (int pier = -1; pier <= 1; pier += 2)
            {
                var p = bed + new int3(39 * pier, 0, side * 7);
                Masonry(ref w, p, -3, 0, -2, 3, 47, 2, Wall);
                Masonry(ref w, p, -4, 16, -3, 4, 18, 3, Marker);
                Creeper(ref w, p + Up * 19 + North * (side * 3), East, 4, 12, true, ref rnd);
            }
        }
    }

    static void Sailboat(ref Writer w, int3 bed, int3 facing, bool small)
    {
        var across = new int3(-facing.z, 0, facing.x);
        var water = bed + Up * 3;
        int length = small ? 13 : 17;
        int height = small ? 24 : 32;
        for (int t = -length; t <= length; t++)
        {
            int half = math.min(small ? 4 : 5, 1 + (length - math.abs(t)) / 2);
            var keel = water + facing * t;
            for (int a = -half; a <= half; a++)
            {
                int rim = math.abs(a) == half || math.abs(t) == length ? 3 + 5 - half : 0;
                for (int y = -2; y <= rim; y++)
                    w.Set(keel + across * a + Up * y, y == 2 ? Metal : Wood);
            }
            w.Set(keel - Up * 3, Wood);
        }
        for (int y = 1; y <= height + 3; y++)
            w.Set(water + Up * y, Wood);
        for (int i = 1; i <= 6; i++)
            for (int y = 0; y < 3; y++)
                w.Set(water + Up * (height + y) - facing * i, TeamTwoDark);
        // Два неравных треугольных паруса. Ступеньки изгиба перекрываются по толщине полотна.
        for (int side = -1; side <= 1; side += 2)
        {
            int mast = side < 0 ? height - 1 : height - 7;
            for (int t = 1; t <= length - 1; t++)
            {
                int top = mast - (mast - 10) * t / length;
                int foot = 6 + t * 3 / length;
                // Рею разворачиваем поперёк корпуса, чтобы парус читался и со стороны носа.
                int bow = (int)math.round((t - 1) * side * 0.57f + 2f * math.sin((t - 1) * math.PI / length));
                for (int y = foot; y <= top; y++)
                {
                    var p = water + facing * (t * side) + Up * y + across * bow;
                    byte cloth = y == top ? Wood : y == foot ? Metal : Marker;
                    w.Set(p, cloth);
                    w.Set(p + across, cloth);
                }
            }
        }
    }
}
