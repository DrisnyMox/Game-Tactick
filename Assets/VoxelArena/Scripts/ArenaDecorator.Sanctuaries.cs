using Unity.Mathematics;
using static VoxelBlocks;

public static partial class ArenaDecorator
{
    // Башни с ликами хранителей. Внутри пустота, наружу выступают ступени
    // карниза и рельефы. Вся кладка опирается на крышу соседними гранями.
    static void SanctuaryTower(ref Writer w, int3 p, int3 front, int tiers, ref DotNetRandom rnd)
    {
        int r = tiers == 4 ? 16 : 13;
        for (int y = 0; y < 17; y++)
        {
            int width = r + (y < 2 || y > 14 ? 1 : 0);
            byte block = y == 1 || y == 15 ? Marker : y <= 3 || y >= 14 ? Stone : Wall;
            for (int side = -1; side <= 1; side += 2)
                for (int i = -width; i <= width; i++)
                {
                    int extra = math.abs(i) >= r - 3 && math.abs(i) <= r - 1 ? 1 : 0;
                    for (int d = r - 1; d <= width + extra; d++)
                    {
                        var material = extra == 1 && d > r ? Rust : block;
                        w.Set(p + new int3(d * side, y, i), material);
                        w.Set(p + new int3(i, y, d * side), material);
                    }
                }
        }
        var across = new int3(-front.z, 0, front.x);
        for (int side = -1; side <= 1; side += 2)
        {
            Guardian(ref w, p + front * (r * side), front * side);
            Guardian(ref w, p + across * (r * side), across * side);
            var vine = p + front * (r + 3) + across * (side * (r - 2)) + Up * 16;
            Creeper(ref w, vine, across, 3, 13, rnd.Next(3) == 0, ref rnd);
            var corner = p + across * (r + 3) + front * (side * (r - 2)) + Up * 16;
            Creeper(ref w, corner, front, 4, 14, rnd.Next(4) == 0, ref rnd);
        }
        Masonry(ref w, p, -r, 17, -r, r, 17, r, Stone);
        for (int tier = 0; tier < tiers; tier++)
        {
            var basePoint = p + Up * (18 + tier * 6);
            int width = r - tier * 3;
            for (int y = 0; y < 6; y++)
            {
                int half = width + (y == 0 ? 2 : y == 1 ? 1 : y == 5 ? -2 : -1);
                byte block = y == 0 ? Marker : y == 1 ? Rust : y == 5 ? Wall : Stone;
                Masonry(ref w, basePoint, -half, y, -half, half, y, half, block);
            }
            for (int x = -1; x <= 1; x += 2)
                for (int z = -1; z <= 1; z += 2)
                {
                    var bud = basePoint + new int3(x * (width + 1), 2, z * (width + 1));
                    Masonry(ref w, bud, -1, -1, -1, 1, 1, 1, Rust);
                    w.Set(bud + Up * 2, Metal);
                }
            int bank = rnd.Next(2) == 0 ? 1 : -1;
            Creeper(ref w, basePoint + across * (bank * (width + 3)), front, width / 2, 7, false, ref rnd);
        }
        var peak = p + Up * (18 + tiers * 6);
        for (int y = 0; y <= 8; y++)
        {
            int half = (8 - y) / 2;
            Masonry(ref w, peak, -half, y, -half, half, y, half, y == 2 || y > 5 ? Metal : Rust);
        }
    }

    // Лоб, брови, глаза, скулы, серьги и выступающий нос сделаны слоями,
    // чтобы профиль читался и с боковой тропы, и с противоположного берега.
    static void Guardian(ref Writer w, int3 p, int3 normal)
    {
        var axis = new int3(-normal.z, 0, normal.x);
        for (int y = 1; y <= 15; y++)
        {
            int half = math.min(8, y + 3);
            FillBox(ref w, p, axis, normal, new int3(-half, y, 1), new int3(half, y, 2), y >= 12 ? Rust : Stone);
        }
        for (int side = -1; side <= 1; side += 2)
        {
            var eye = p + axis * (4 * side);
            FillBox(ref w, eye, axis, normal, new int3(-2, 8, 3), new int3(2, 9, 3), Rust);
            FillBox(ref w, eye, axis, normal, new int3(-1, 8, 3), new int3(1, 8, 3), Tech);
            FillBox(ref w, eye, axis, normal, new int3(-3, 10, 3), new int3(3, 11, 4), Marker);
            FillBox(ref w, eye, axis, normal, new int3(-2, 5, 3), new int3(2, 6, 3), Wall);
            var ear = p + axis * (9 * side);
            FillBox(ref w, ear, axis, normal, new int3(-1, 5, 1), new int3(1, 10, 3), Wall);
            FillBox(ref w, ear, axis, normal, new int3(0, 2, 3), new int3(0, 6, 3), Metal);
            SunGlyph(ref w, ear + Up * 3 + normal * 4, axis, 1);
        }
        FillBox(ref w, p, axis, normal, new int3(-1, 6, 3), new int3(1, 10, 4), Marker);
        FillBox(ref w, p, axis, normal, new int3(-2, 5, 3), new int3(2, 6, 5), Wall);
        FillBox(ref w, p, axis, normal, new int3(-3, 3, 3), new int3(3, 3, 3), Marker);
        SunGlyph(ref w, p + Up * 13 + normal * 3, axis, 2);
    }

    static void RuinedCrown(ref Writer w, int3 p, ref DotNetRandom rnd)
    {
        for (int x = -1; x <= 1; x += 2)
            for (int z = -1; z <= 1; z += 2)
            {
                int height = 3 + rnd.Next(11);
                var pier = p + new int3(x * 13, 0, z * 13);
                TemplePier(ref w, pier, height);
                Creeper(ref w, pier + Up * (height - 1) + North * (z * 5), East, 4, height, false, ref rnd);
            }
    }

    static void Shrine(ref Writer w, int3 p, int3 facing, byte variant, ref DotNetRandom rnd)
    {
        var axis = new int3(-facing.z, 0, facing.x);
        Paving(ref w, p, true);
        Vault(ref w, p, variant == 2, ref rnd);
        for (int side = -1; side <= 1; side += 2)
        {
            BaySide(ref w, p, facing * side, false, true, ref rnd);
            BaySide(ref w, p, axis * side, false, variant != 0, ref rnd);
            for (int end = -1; end <= 1; end += 2)
            {
                var pier = p + axis * (side * 15) + facing * (end * 34);
                TemplePier(ref w, pier, 6 + rnd.Next(10));
                Rubble(ref w, pier, axis * side, ref rnd);
            }
        }
        if (variant == 0) SanctuaryTower(ref w, p + Up * 22, facing, 2, ref rnd);
        else RuinedCrown(ref w, p + Up * 22, ref rnd);
        Relics(ref w, p, facing);
    }

    // Ворота над бродом. Между опорами остаётся один широкий проход,
    // а боковые дорожки идут между ними и стенами храмов.
    static void RiverGate(ref Writer w, int3 p, ref DotNetRandom rnd)
    {
        for (int x = -31; x <= 31; x++)
        {
            int a = math.abs(x);
            int bottom = a > 18 ? 0 : 17 + (int)math.round(math.sqrt(324 - a * a) * 0.85f);
            for (int y = bottom; y <= 37; y++)
            {
                bool trim = bottom > 0 && y - bottom <= 2 || y == 35 || y == 6;
                int width = trim || y < 5 ? 8 : 6;
                byte block = trim ? Marker : y == 36 ? Rust : a >= 21 && a <= 29 ? Wall : Stone;
                for (int z = -width; z <= width; z++)
                    w.Set(p + new int3(x, y, z), block);
            }
        }
        for (int side = -1; side <= 1; side += 2)
        {
            var basePoint = p + East * (side * 24);
            TemplePier(ref w, basePoint + Up * 38, 9);
            for (int face = -1; face <= 1; face += 2)
            {
                var wall = basePoint + North * (face * 7);
                TemplePier(ref w, wall, 35);
                var edge = p + North * (face * 9) + Up * 35;
                Creeper(ref w, edge + East * (side * 20), East, 7, 19, side > 0, ref rnd);
                Creeper(ref w, edge + East * (side * 6), East, 6, 7, false, ref rnd);
            }
        }
        Masonry(ref w, p, -15, 37, -14, 15, 38, 14, Stone);
        SanctuaryTower(ref w, p + Up * 39, -North, 2, ref rnd);
    }

    static void StoneLanding(ref Writer w, int3 p, int3 facing)
    {
        var across = new int3(-facing.z, 0, facing.x);
        FillBox(ref w, p, across, facing, new int3(-10, -1, -12), new int3(10, -1, 15), Wall);
        for (int side = -1; side <= 1; side += 2)
        {
            var edge = p + across * (side * 9);
            for (int i = -10; i <= 14; i += 8)
            {
                var pillar = edge + facing * i;
                Masonry(ref w, pillar, -1, 0, -1, 1, 3, 1, Stone);
                Masonry(ref w, pillar, -1, 4, -1, 1, 4, 1, Marker);
                w.Set(pillar + Up * 5, Rust);
            }
        }
    }
}
