using Unity.Mathematics;
using static VoxelBlocks;

public static partial class ArenaDecorator
{
    // Песчаная кромка, нижний ярус папоротников и два этажа лесного полога.
    // На всю посадку одна проверка соседей, в том числе для свисающих лиан.
    static void Rainforest(ref Writer w, int3 root, bool sand, ref DotNetRandom rnd)
    {
        w.BeginTree();
        int kind = sand ? 0 : rnd.Next(10);
        if (kind < 2)
            FanPalm(ref w, root, ref rnd);
        else if (kind < 8)
            SilkCottonTree(ref w, root, kind >= 5, ref rnd);

        if (!sand && (kind >= 8 || rnd.Next(3) != 0))
        {
            Fronds(ref w, root, false, ref rnd);
            // Две кисти у основания папоротника. Оба цвета имеют свою опору
            // на земле, даже если при разделении деревьев придётся убрать листья.
            if (rnd.Next(5) == 0)
            {
                int3 side = rnd.Next(2) == 0 ? East : North;
                int3 p = root + side * (rnd.Next(2) == 0 ? -2 : 3);
                for (int i = 0; i < 2; i++, p += new int3(-side.z, 0, side.x))
                {
                    byte ground = w.Get(p - Up);
                    if (ground != Grass && ground != Dirt && ground != Sand) continue;
                    int height = 3 + rnd.Next(3);
                    for (int y = 0; y <= height; y++)
                    {
                        int3 bud = p + Up * y;
                        if (w.Get(bud) != Air && !IsLeaves(w.Get(bud))) break;
                        w.Set(bud, y == height ? TeamOne : y == height - 1 ? TeamTwo : LeavesAlt);
                    }
                }
            }
        }
        w.SeparateTree();
    }

    // Наклон ограничен тремя блоками, чтобы даже длинные листья
    // пальмы на берегу оставались в пределах отведённого под неё места.
    static void FanPalm(ref Writer w, int3 root, ref DotNetRandom rnd)
    {
        int h = 25 + rnd.Next(15);
        int3 lean = (rnd.Next(2) == 0 ? North : East) * (rnd.Next(2) == 0 ? 1 : -1);
        int3 top = root;
        for (int y = 0; y <= h; y++)
        {
            top = root + Up * y + lean * (3 * y * y / (h * h));
            Masonry(ref w, top, 0, 0, 0, 1, 0, 1, Wood);
        }
        Fronds(ref w, top, true, ref rnd);
    }

    // Веер из дуг с широкой серединой и узкими концами. Step соединяет
    // соседние точки по граням, чтобы лист не распадался на висящие куски.
    static void Fronds(ref Writer w, int3 basePoint, bool palm, ref DotNetRandom rnd)
    {
        int count = (palm ? 9 : 6) + rnd.Next(3);
        float angle = (float)rnd.NextDouble() * 2f * math.PI;
        for (int i = 0; i < count; i++)
        {
            float a = angle + (i + 0.35f * (float)rnd.NextDouble()) * (2f * math.PI / count);
            float2 axis = new(math.cos(a), math.sin(a));
            int3 side = math.abs(axis.x) > math.abs(axis.y) ? North : East;
            int length = (palm ? 9 : 4) + rnd.Next(3);
            int lift = 2 + rnd.Next(3);
            int drop = palm ? 2 + rnd.Next(5) : -1 - rnd.Next(3);
            byte leaf = rnd.Next(3) == 0 ? LeavesAlt : Leaves;
            int3 previous = basePoint;
            for (int s = 0; s <= length; s++)
            {
                float t = s / (float)length;
                int y = (int)math.round(4f * lift * t * (1f - t) - drop * t);
                int2 offset = (int2)math.round(axis * s);
                int3 p = basePoint + new int3(offset.x, y, offset.y);
                Step(ref w, previous, p, leaf);
                if (s >= 2 && s < length - 1)
                {
                    w.SetIfAir(p + side, leaf);
                    w.SetIfAir(p - side, leaf);
                }
                previous = p;
            }
        }
    }

    // Сейба с досковидными корнями. Короткие ветви не дотягиваются до
    // древесины соседей даже при расстоянии между стволами в 12 вокселей.
    static void SilkCottonTree(ref Writer w, int3 root, bool tall, ref DotNetRandom rnd)
    {
        int h = tall ? 39 + rnd.Next(12) : 22 + rnd.Next(11);
        Masonry(ref w, root, 0, 0, 0, 1, h, 1, Wood);
        for (int i = 0; i < 4; i++)
        {
            int3 dir = (i < 2 ? East : North) * ((i & 1) == 0 ? 1 : -1);
            int3 across = new(-dir.z, 0, dir.x);
            int3 foot = root + math.max(dir, 0) + math.max(across, 0);
            int reach = (tall ? 3 : 2) + rnd.Next(2);
            for (int d = 1; d <= reach; d++)
                for (int y = 0; y <= (reach - d) * 2; y++)
                    w.Set(foot + dir * d + Up * y, Wood);

            int3 branch = foot + Up * (h - 7 - rnd.Next(4));
            for (int d = 0; d < 4; d++)
            {
                w.Set(branch + dir, Wood);
                branch += dir + Up;
                w.Set(branch, Wood);
            }
            int3 crown = branch + dir * 2 + across * (rnd.Next(5) - 2);
            int radius = (tall ? 5 : 4) + rnd.Next(2);
            Canopy(ref w, crown, radius, ref rnd);
            int3 vine = crown + dir * (radius - 1);
            int drop = 5 + rnd.Next(tall ? 21 : 10);
            for (int d = 1; d <= drop; d++)
            {
                int3 p = vine - Up * d;
                w.SetIfAir(p, Leaves);
                if (rnd.Next(4) == 0)
                    w.SetIfAir(p + across, LeavesAlt);
            }
        }
        Canopy(ref w, root + Up * h, tall ? 7 : 5, ref rnd);
    }

    // Перекрывающиеся плоские кроны с более светлой верхушкой.
    // Круглые слои без случайных дыр сохраняют опору и дают крупные грани меша.
    static void Canopy(ref Writer w, int3 center, int radius, ref DotNetRandom rnd)
    {
        int sun = rnd.Next(3);
        for (int y = -2; y <= 3; y++)
        {
            int r = radius - (y * y + 1) / 2;
            if (r < 0) continue;
            for (int z = -r; z <= r; z++)
                for (int x = -r; x <= r; x++)
                    if (x * x + z * z <= r * r)
                        w.SetIfAir(center + new int3(x, y, z), y > sun ? LeavesAlt : Leaves);
        }
    }
}
