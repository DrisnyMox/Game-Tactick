using Unity.Collections;
using Unity.Mathematics;

public static partial class IslandLayout
{
    partial struct IslandJob
    {
        void TerraceTerrain()
        {
            for (int z = 0; z < sz; z++)
                for (int x = 0; x < sx; x++)
                {
                    int i = Idx(x, z);
                    float h = EdgeDistance(x, z) < DeepRing ? -EdgeDepth : shape[i];
                    SetSurface(i, seaTop + h);
                    // Голые уступы исключены и из посадок, и из точек появления рейдеров.
                    if (h > 8f)
                        outFlags[i] = ArenaLayout.FlagRock | ArenaLayout.FlagSoftTop;
                    else if (h < 2.5f)
                        outFlags[i] = ArenaLayout.FlagSand;
                }
        }

        void PlaceTerraces(NativeList<int2> landings, NativeArray<bool> occupied)
        {
            var center = new int2(sx / 2, sz / 2);
            var east = new int2(1, 0);
            var north = new int2(0, 1);
            // Высадка смотрит вдоль воды. Ещё пять причалов стоят по внешнему периметру.
            TerracePier(center + new int2(-6, -65), -north, landings, occupied);
            for (int side = -1; side <= 1; side += 2)
            {
                for (int end = -1; end <= 1; end += 2)
                {
                    var pier = center + new int2(side * 128, end * rnd.NextInt(75, 95));
                    TerracePier(pier, east * side, landings, occupied);
                }
            }
            TerracePier(center + new int2(rnd.NextInt(32, 51), 146), north, landings, occupied);

            // Длинная сторона дворца идёт по восточному берегу, лестница спускается в пролив.
            int palaceZ = rnd.NextInt(-10, 0);
            PlaceGradedSite(center + new int2(51, palaceZ), east, ResourceKind.Palace, 0,
                57, 64, seaTop + 1, occupied, 14f);
            int archZ = rnd.NextInt(43, 54);
            PlaceGradedSite(center + north * archZ, east, ResourceKind.Aqueduct, 0,
                33, 10, seaTop - 3, occupied);
            // Боковые пролёты заканчиваются на скалах, рельеф под ними сохраняем.
            for (int x = -37; x <= 37; x++)
                Occupy(occupied, center + new int2(x, archZ), 6);

            PlaceGradedSite(center + new int2(rnd.NextInt(-13, -8), -24), north, ResourceKind.Sailboat,
                0, 19, 8, seaTop - 3, occupied, 6f);
            PlaceGradedSite(center + new int2(13, palaceZ + 17), -north, ResourceKind.Sailboat,
                1, 17, 8, seaTop - 3, occupied, 6f);
            PlaceGradedSite(center + new int2(12, -49), -north, ResourceKind.Sailboat,
                0, 19, 8, seaTop - 3, occupied, 6f);

            // На каждом берегу по четыре сада. Места под них отделены от пристаней и главного фасада.
            for (int side = -1; side <= 1; side += 2)
            {
                byte first = (byte)rnd.NextInt(3);
                for (int i = 0; i < 4; i++)
                {
                    int x = i switch { 0 => 54, 1 => 115, 2 => 90, _ => 47 };
                    int z = i switch { 0 => -109, 1 => -13, 2 => 54, _ => 101 };
                    var cell = center + new int2(side * x, z) + rnd.NextInt2(-7, 8);
                    var facing = i % 2 == 0 ? east * side : north * side;
                    PlaceGradedSite(cell, facing, ResourceKind.Pavilion, (byte)((first + i) % 3),
                        23, 24, seaTop + 3, occupied, 18f);
                }
            }
            PlaceGradedSite(center + new int2(-36, 7), -east, ResourceKind.Pavilion, 1,
                23, 24, seaTop + 2, occupied, 14f);
            // Не даём случайной роще заслонить воду от стартового причала.
            for (int z = -61; z <= -34; z++)
                for (int x = -15; x <= 3; x++)
                    occupied[Idx(center.x + x, center.y + z)] = true;
            PlaceVegetation(shape, occupied);
        }

        void TerracePier(int2 cell, int2 facing, NativeList<int2> landings, NativeArray<bool> occupied)
        {
            landings.Add(cell);
            PlaceGradedSite(cell, facing, ResourceKind.Landing, 0, 12, 15, seaTop, occupied);
            // Пологий спуск под настилом оставляет лодку на воде даже на широкой косе.
            var across = new int2(-facing.y, facing.x);
            for (int t = 2; t <= 25; t++)
                for (int a = -9; a <= 10; a++)
                {
                    var p = cell + facing * t + across * a;
                    int i = Idx(p.x, p.y);
                    SetSurface(i, seaTop - math.min(3f, (t - 1) * 0.4f));
                    outFlags[i] = ArenaLayout.FlagSand;
                    occupied[i] = true;
                }
        }
    }
}
