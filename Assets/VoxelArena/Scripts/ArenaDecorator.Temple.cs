using Unity.Mathematics;
using static VoxelBlocks;

public static partial class ArenaDecorator
{
    // Сетка в вокселях. Три продольные галереи пересекаются с тремя поперечными.
    // От середины пролёта до каждой опоры 20 блоков, от пола до свода 20.
    static bool TempleBay(int x, int z) =>
        math.abs(x) <= 2 && math.abs(z) <= 3 && (x % 2 == 0 || z % 3 == 0);

    static void Temple(ref Writer w, int3 root, int3 river, byte plan, int firstRow, int lastRow, ref DotNetRandom rnd)
    {
        int stairSide = plan < 2 ? -1 : 1;
        for (int z = firstRow; z <= lastRow; z++)
            for (int x = -2; x <= 2; x++)
            {
                if (!TempleBay(x, z)) continue;
                var p = root + East * (40 * x) + North * (40 * z);
                bool crossing = x % 2 == 0 && z % 3 == 0;
                bool waterSide = x == river.x * 2;
                bool landing = x == river.x && z == 0;
                bool gardenEntrance = math.abs(x) == 1 && math.abs(z) == 3;
                bool broken = !crossing && rnd.Next(4) == 0 && !landing;
                Paving(ref w, p, crossing);
                Vault(ref w, p, broken, ref rnd);
                for (int side = -1; side <= 1; side += 2)
                {
                    bool nextX = TempleBay(x + side, z);
                    bool nextZ = TempleBay(x, z + side);
                    // У общей границы строим только один поперечный свод.
                    if (side > 0 || !nextX)
                    {
                        bool entry = crossing || (waterSide && side == river.x) ||
                            (z + plan + side) % 3 == 0;
                        BaySide(ref w, p, East * side, nextX, entry, ref rnd);
                    }
                    if (side > 0 || !nextZ)
                    {
                        // На оси каждого двора всегда есть вход из торцевой галереи.
                        // Боковые окна и завалы не должны отрезать подножие лестницы.
                        bool stair = landing && side == stairSide;
                        bool entry = crossing || (gardenEntrance && z * side < 0) ||
                            (!stair && (x + plan + side) % 2 == 0);
                        BaySide(ref w, p, North * side, nextZ, entry, ref rnd);
                    }
                }
                if (crossing)
                {
                    var roof = p + Up * 22;
                    if (x == 0 && z == 0)
                        SanctuaryTower(ref w, roof, river, 4, ref rnd);
                    else if (waterSide && (z == 0 || z == 3 * river.x))
                        SanctuaryTower(ref w, roof, z == 0 ? river : North * math.sign(z), z == 0 ? 3 : 2, ref rnd);
                    else if (waterSide || x == 0 && z == -3)
                        RoofGarden(ref w, roof, river, true, ref rnd);
                    else if (x == 0 || rnd.Next(2) == 0)
                        RuinedCrown(ref w, roof, ref rnd);
                }
                else
                {
                    var dir = (x % 2 == 0 ? East : North) * (rnd.Next(2) == 0 ? 1 : -1);
                    if (!broken && !landing)
                        RoofGarden(ref w, p + Up * 22, waterSide ? river : dir, rnd.Next(3) == 0, ref rnd);
                    // Смещённые завалы дают укрытие между перекрёстками.
                    if (!gardenEntrance && (broken || rnd.Next(2) == 0))
                        Rubble(ref w, p + dir * (5 + rnd.Next(7)), dir, ref rnd);
                }
            }
        if (lastRow != 3) return;
        TempleStairs(ref w, root + river * 40 + North * (stairSide * 20), North * stairSide);
        Relics(ref w, root, river);
    }

    // По парным медным полосам можно найти перекрёсток даже внутри тёмного крыла.
    static void Paving(ref Writer w, int3 p, bool seal)
    {
        for (int z = -20; z < 20; z++)
            for (int x = -20; x < 20; x++)
            {
                int a = math.abs(x), b = math.abs(z);
                int radius = a + b;
                byte slab = (x + 20) % 6 == 0 || (z + 20) % 6 == 0 ? Stone : Wall;
                if (math.min(a, b) == 7 || math.max(a, b) == 18) slab = Rust;
                if (seal && radius <= 12)
                    slab = radius == 12 || radius == 5 ? Metal : radius == 11 ? Marker : Rust;
                w.Set(p + new int3(x, -1, z), slab);
            }
    }

    static void Vault(ref Writer w, int3 p, bool broken, ref DotNetRandom rnd)
    {
        // Разлом со ступенчатым краем. Лианы спускаются с уцелевшего ребра.
        for (int z = -20; z < 20; z++)
            for (int x = -20; x < 20; x++)
            {
                int rim = math.max(math.abs(x), math.abs(z));
                int crack = math.abs(x + z / 3) + math.abs(z - 2);
                if (broken && crack < 11 + ((z + 20) % 3)) continue;
                var tile = p + new int3(x, 20, z);
                w.Set(tile, rim == 14 ? Marker : Stone);
                w.Set(tile + Up, broken && crack <= 16 ? Leaves : Wall);
            }
        if (broken)
            Creeper(ref w, p + Up * 21 - North * 9, East, 5, 9, false, ref rnd);
    }

    static void BaySide(ref Writer w, int3 p, int3 outward, bool inside, bool door, ref DotNetRandom rnd)
    {
        var edge = p + outward * 20;
        var along = new int3(-outward.z, 0, outward.x);
        for (int sign = -1; sign <= 1; sign += 2)
            TemplePier(ref w, edge + along * (20 * sign), 20);
        if (inside)
        {
            // Высокие подпружные арки внутри. Между пилонами есть боковые укрытия.
            Portal(ref w, edge, along, 13, 11, 20);
            if (rnd.Next(4) != 0)
                Roots(ref w, edge, along * (rnd.Next(2) == 0 ? 1 : -1), outward, ref rnd);
            return;
        }

        if (door)
            Portal(ref w, edge, along, 9, 11, 20);
        else
        {
            // Глухой простенок с двумя решётчатыми окнами. Глубина ниши
            // читается с обеих сторон, а через решётку виден двор.
            for (int x = -17; x <= 17; x++)
            {
                int a = math.abs(x);
                bool window = a >= 5 && a <= 13;
                var basePoint = edge + along * x;
                for (int y = 0; y < 20; y++)
                {
                    if (window && y >= 5 && y <= 13)
                    {
                        if (a % 3 == 0) w.Set(basePoint + Up * y, Rust);
                        continue;
                    }
                    bool lip = y == 2 || y == 16 || (window && (y == 4 || y == 14));
                    byte stone = lip ? Marker : y < 3 || y > 16 ? Stone : Wall;
                    int deep = lip || a == 4 || a == 14 ? 2 : 1;
                    for (int d = -deep; d <= deep; d++)
                        w.Set(basePoint + Up * y + outward * d, stone);
                }
            }
            for (int sign = -1; sign <= 1; sign += 2)
                SunGlyph(ref w, edge + outward * (sign * 2) + Up * 9, along, 3);
        }
        FillBox(ref w, edge, along, outward, new int3(-20, 19, -2), new int3(20, 20, 2), Stone);
        FillBox(ref w, edge, along, outward, new int3(-20, 21, -3), new int3(20, 21, 3), Marker);
        if (rnd.Next(3) != 0)
            Roots(ref w, edge, along * (rnd.Next(2) == 0 ? 1 : -1), -outward, ref rnd);
        for (int x = -15; x <= 15; x += 5)
            w.Set(edge + along * x + outward * 3 + Up * 20, Metal);
        for (int sign = -1; sign <= 1; sign += 2)
        {
            var lip = edge + outward * 4 + along * (sign * (13 + rnd.Next(4))) + Up * 21;
            Creeper(ref w, lip, along, 3 + rnd.Next(4), 6 + rnd.Next(11), rnd.Next(4) == 0, ref rnd);
        }
    }

    // Корень уходит от свода вдоль одной пяты арки и разветвляется на полу.
    // На высоте головы все побеги остаются в стороне от проёма.
    static void Roots(ref Writer w, int3 edge, int3 along, int3 normal, ref DotNetRandom rnd)
    {
        var corner = edge + along * 15 + normal * 4;
        int length = 7 + rnd.Next(10);
        for (int i = 0; i <= length; i++)
        {
            var p = corner - along * i + Up * 19;
            w.Set(p, Wood);
            int fall = i < 4 ? 5 + rnd.Next(9) : 1 + rnd.Next(6);
            for (int d = 0; d < fall; d++)
                w.Set(p + normal - Up * d, d + 1 == fall ? LeavesAlt : Leaves);
        }
        var tip = corner + Up * 19;
        for (int y = 18; y >= 0; y--)
        {
            var p = corner + Up * y - along * ((y / 4) % 2);
            Step(ref w, tip, p, Wood);
            tip = p;
            w.Set(p + along, y % 5 == 0 ? LeavesAlt : Wood);
            if (rnd.Next(3) == 0) w.Set(p + normal, Leaves);
        }
        for (int a = 0; a <= 8; a++)
        {
            var p = corner - along * a + normal * (a / 3);
            w.Set(p, Wood);
            w.Set(p + normal, Wood);
            int spread = 4 + rnd.Next(4);
            for (int d = 1; d < spread; d++)
                w.Set(p + normal * d - Up, d < 3 ? Grass : Stone);
        }
        Fronds(ref w, corner + normal, false, ref rnd);
    }

    // Крыша служит вторым маршрутом. Рощи и мох сдвинуты к краю,
    // чтобы оставить середину свободной от стволов.
    static void RoofGarden(ref Writer w, int3 p, int3 dir, bool tree, ref DotNetRandom rnd)
    {
        var along = new int3(-dir.z, 0, dir.x);
        var root = p + dir * 12;
        for (int a = -16; a <= 16; a++)
            for (int d = -9; d <= 9; d++)
            {
                int depth = 18 - math.abs(a) - math.abs(d) + rnd.Next(4);
                if (depth <= 0) continue;
                var ground = root + along * a + dir * d - Up;
                w.Set(ground, Grass);
                for (int y = 1; y <= depth / 5; y++)
                    w.Set(ground + Up * y, y == depth / 5 ? LeavesAlt : Leaves);
            }
        if (tree)
        {
            w.BeginTree();
            SilkCottonTree(ref w, root, true, ref rnd);
            w.SeparateTree();
        }
        Fronds(ref w, root + along * 10 + Up, false, ref rnd);
        Fronds(ref w, root - along * 10 + Up, false, ref rnd);
    }

    static void TemplePier(ref Writer w, int3 p, int height)
    {
        Masonry(ref w, p, -2, 0, -2, 2, height - 1, 2, Wall);
        for (int y = 0; y < height; y++)
        {
            int end = math.min(y, height - 1 - y);
            if (end <= 3)
            {
                int r = end == 0 ? 4 : 3;
                Masonry(ref w, p, -r, y, -r, r, y, r, end == 2 ? Marker : Stone);
            }
            else
                for (int side = -1; side <= 1; side += 2)
                {
                    w.Set(p + new int3(0, y, side * 2), end == 4 ? Metal : Rust);
                    w.Set(p + new int3(side * 2, y, 0), end == 4 ? Metal : Rust);
                }
        }
    }

    // Ложный свод с двумя выступающими рядами камня и бронзовым замком.
    static void Portal(ref Writer w, int3 center, int3 axis, int radius, int spring, int top)
    {
        var normal = new int3(-axis.z, 0, axis.x);
        for (int a = -17; a <= 17; a++)
        {
            int offset = radius - math.abs(a);
            int bottom = offset < 0 ? 0 : spring + (offset * (top - spring - 2) + radius / 2) / radius;
            for (int y = bottom; y < top; y++)
            {
                bool lip = offset < 0 ? offset >= -2 && y < spring + 2 : y < bottom + 2;
                int width = lip ? 3 : 1;
                byte block = lip ? Marker : (y < 3 || y == spring - 1 ? Stone : Wall);
                if (math.abs(a) <= 1 && y < bottom + 2) block = Metal;
                for (int d = -width; d <= width; d++)
                    w.Set(center + axis * a + normal * d + Up * y, block);
            }
        }
    }

    static void SunGlyph(ref Writer w, int3 p, int3 axis, int radius)
    {
        for (int y = -radius; y <= radius; y++)
            for (int x = -radius; x <= radius; x++)
            {
                int d = math.abs(x) + math.abs(y);
                if (d <= radius)
                    w.Set(p + axis * x + Up * y, d == radius ? Metal : d <= 1 ? Tech : Rust);
            }
    }

    static void TempleStairs(ref Writer w, int3 edge, int3 down)
    {
        var across = new int3(-down.z, 0, down.x);
        for (int i = 0; i < 22; i++)
        {
            int y = 21 - i;
            var step = edge + down * (4 + 2 * i);
            FillBox(ref w, step, across, down, new int3(-10, 0, 0), new int3(10, y, 1), Stone);
            FillBox(ref w, step, across, down, new int3(-8, y, 0), new int3(8, y, 1), Wall);
            for (int side = -1; side <= 1; side += 2)
                FillBox(ref w, step + across * (side * 10), across, down, new int3(-1, y, 0), new int3(1, y + 3, 1), Marker);
        }
    }

    static void Rubble(ref Writer w, int3 p, int3 dir, ref DotNetRandom rnd)
    {
        var along = new int3(-dir.z, 0, dir.x);
        for (int i = -9; i <= 9; i += 3)
        {
            int h = 2 + rnd.Next(5);
            FillBox(ref w, p, along, dir, new int3(i, 0, -rnd.Next(4)), new int3(i + 2, h, 2), Stone);
            w.Set(p + along * i + Up * (h + 1), Leaves);
        }
    }
}
