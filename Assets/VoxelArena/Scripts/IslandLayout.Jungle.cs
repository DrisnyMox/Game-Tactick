using Unity.Collections;
using Unity.Mathematics;

public static partial class IslandLayout
{
    partial struct IslandJob
    {
        void PlaceJungle(NativeList<int2> landings, NativeArray<bool> occupied)
        {
            var center = new int2(sx / 2, sz / 2);
            var east = new int2(1, 0);
            var north = new int2(0, 1);
            // С южного мыса видны первый вход и ворота в воде. Не даём кронам
            // закрыть игрока и камеру, но оставляем лес по краям поля зрения.
            JungleLanding(center - north * 136, -north, landings, occupied);
            for (int z = -144; z < -101; z++)
                for (int x = -9; x <= 9; x++)
                    occupied[Idx(center.x + x, center.y + z)] = true;

            for (int bank = -1; bank <= 1; bank += 2)
                for (int side = -1; side <= 1; side += 2)
                    JungleLanding(center + new int2(bank * 139, side * rnd.NextInt(76, 91)), east * bank, landings, occupied);
            JungleLanding(center + new int2(rnd.NextInt(-24, 25), 150), north, landings, occupied);

            var gate = center + north * rnd.NextInt(-30, -12);
            PlaceGradedSite(gate, east, ResourceKind.RiverGate, 0, 32, 10, seaTop - 3, occupied, 6f);
            for (int bank = -1; bank <= 1; bank += 2)
            {
                int2 facing = -east * bank;
                var temple = center + new int2(bank * rnd.NextInt(67, 71), -bank * rnd.NextInt(9, 17));
                byte plan = (byte)rnd.NextInt(4);
                PlaceGradedSite(temple, facing, ResourceKind.Temple, plan, 102, 142, seaTop + 2, occupied, 14f);
                // Один пол под всем комплексом. Открытые дворы возвращаем лесу,
                // а диагональ с сокровищницами и расположение проёмов меняются по сиду.
                for (int side = -1; side <= 1; side += 2)
                {
                    var chamber = temple + new int2(40 * side, (plan % 2 == 0 ? 60 : -60) * side);
                    outResources.Add(new ResourcePoint { cell = chamber, facing = north, kind = ResourceKind.Reliquary, team = -1 });
                    var shrine = center + new int2(bank * rnd.NextInt(47, 83), side * rnd.NextInt(114, 123));
                    PlaceGradedSite(shrine, -north * side, ResourceKind.Shrine, (byte)rnd.NextInt(3),
                        42, 42, seaTop + 3, occupied, 14f);
                    for (int end = -1; end <= 1; end += 2)
                    {
                        // На месте одного сада — лестница на крышу центрального нефа.
                        if (side == facing.x && end == (plan < 2 ? -1 : 1)) continue;
                        var garden = temple + new int2(side * 20, end * 30);
                        for (int z = -13; z <= 13; z++)
                            for (int x = -3; x <= 3; x++)
                                occupied[Idx(garden.x + x, garden.y + z)] = false;
                    }
                }
            }
            // Рощи у самой воды разбивают прямую линию фасадов. Дальний берег
            // остаётся виден из середины брода, а вдоль стен есть укрытия.
            for (int bank = -1; bank <= 1; bank += 2)
                for (int i = 0; i < 4; i++)
                {
                    int z = i switch { 0 => -87, 1 => -51, 2 => 17, _ => 61 };
                    var grove = center + new int2(bank * rnd.NextInt(9, 12), z + rnd.NextInt(-6, 7));
                    for (int dz = -9; dz <= 9; dz++)
                        for (int dx = -6; dx <= 6; dx++)
                        {
                            int index = Idx(grove.x + dx, grove.y + dz);
                            float r = math.length(new float2(dx * 1.45f, dz));
                            if (r > 9f) continue;
                            SetSurface(index, math.max(outSurface[index], seaTop + 2f - r * 0.55f));
                            if (r < 3.5f) outFlags[index] = 0;
                            occupied[index] = true;
                        }
                    outTrees.Add(grove);
                }
            PlaceVegetation(shape, occupied);
        }

        void JungleLanding(int2 cell, int2 facing, NativeList<int2> landings, NativeArray<bool> occupied)
        {
            landings.Add(cell);
            PlaceGradedSite(cell, facing, ResourceKind.Landing, 0, 16, 14, seaTop, occupied, 18f);
        }
    }
}
