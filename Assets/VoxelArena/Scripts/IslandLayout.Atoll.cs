using Unity.Collections;
using Unity.Mathematics;

public static partial class IslandLayout
{
    partial struct IslandJob
    {
        float atollAngle;
        float2 MapCenter => new((sx - 1) * 0.5f, (sz - 1) * 0.5f);
        float AtollRadius => math.min(sx, sz) * 0.5f - DeepRing;

        // Внешние отмели образуют кольцо. Проливы проходят между лучами причалов,
        // поэтому при повороте и деформации кольца каждый луч всё равно находит берег.
        float AtollDensity(float2 p, float2 axis)
        {
            var offset = (p - MapCenter) / AtollRadius;
            float radius = math.length(offset);
            if (radius < 0.49f || radius > 0.99f)
                return -1f;

            float coast = noise.snoise(p * 0.018f + islandOffset);
            float along = math.dot(offset, axis);
            float across = math.dot(offset, new float2(-axis.y, axis.x));
            float basin = math.length(new float2(along * 1.08f, across * 0.94f));
            float center = 0.76f + coast * 0.07f;
            float band = 0.123f - math.abs(basin - center);
            float cosine = along / radius;
            float cosTriple = cosine * (4f * cosine * cosine - 3f);
            return math.min(band, cosTriple * cosTriple - (0.10f + coast * 0.06f));
        }

        const int AtollYardCount = 6;
        const int AtollPlatformCount = 4;
        const float AtollSector = math.PI / 3f;

        void PlaceAtollSites(NativeList<int2> landings, NativeArray<bool> occupied)
        {
            uint yardTypes = (1u << (int)AtollYard.Count) - 1u;
            for (int i = 0; i < AtollYardCount; i++)
            {
                // У каждого участка берега свой сдвиг. Осевой луч остаётся запасным для узкой косы.
                float angle = atollAngle + i * AtollSector;
                float offset = rnd.NextFloat(-0.20f, 0.20f);
                if (!Shore(angle + offset, out var landing, out var sea) &&
                    !Shore(angle, out landing, out sea))
                    throw new System.InvalidOperationException("Rust Atoll sector has no shore for a landing.");

                int inland = rnd.NextInt(22, 30);
                int approachHeight = seaTop + 2;
                landings.Add(landing);
                outResources.Add(new ResourcePoint { cell = landing, kind = ResourceKind.Landing, team = -1, facing = sea });
                var yard = landing - sea * inland;
                PlaceAtollSite(yard, -sea, ResourceKind.Shipyard, DrawType(ref yardTypes),
                    ArenaDecorator.ShipyardHalfLength, ArenaDecorator.ShipyardHalfWidth, approachHeight, occupied);
                GradeAtollApproach(landing, -sea, inland - ArenaDecorator.ShipyardHalfLength / k, approachHeight, occupied);
            }

            var ship = (int2)math.round(MapCenter + rnd.NextFloat2(-8f, 8f));
            var shipFacing = Cardinal(rnd.NextFloat(0f, 2f * math.PI));
            PlaceAtollSite(ship, shipFacing, ResourceKind.Freighter, 0,
                ArenaDecorator.FreighterHalfLength, ArenaDecorator.FreighterHalfWidth, seaTop, occupied);

            uint platformTypes = (1u << (int)AtollPlatform.Count) - 1u;
            for (int i = 0; i < AtollPlatformCount; i++)
                PlaceLagoonPlatform(math.PI * (0.25f + 0.5f * i), DrawType(ref platformTypes), occupied);

            for (int i = 0; i < AtollYardCount; i++)
                for (int side = -1; side <= 1; side += 2)
                    PlaceShoreDetails(atollAngle + i * AtollSector, side, occupied);
        }

        byte DrawType(ref uint available)
        {
            int skip = rnd.NextInt(math.countbits(available));
            uint choices = available;
            for (int i = 0; i < skip; i++)
                choices &= choices - 1u;
            byte type = (byte)math.tzcnt(choices);
            available &= ~(1u << type);
            return type;
        }

        void GradeAtollApproach(int2 landing, int2 inland, int length, int height, NativeArray<bool> occupied)
        {
            var across = new int2(-inland.y, inland.x);
            for (int t = 0; t <= length; t++)
                for (int a = -7; a <= 7; a++)
                {
                    var p = landing + inland * t + across * a;
                    if (!Inside(p))
                        continue;
                    int i = Idx(p.x, p.y);
                    float blend = math.saturate((math.abs(a) - 3) / 5f);
                    SetSurface(i, math.lerp(height, outSurface[i], blend));
                    occupied[i] = true;
                }
            Occupy(occupied, landing, 7);
        }

        void PlaceLagoonPlatform(float sector, byte type, NativeArray<bool> occupied)
        {
            const int length = ArenaDecorator.PlatformHalfLength;
            const int width = ArenaDecorator.PlatformHalfWidth;
            for (int attempt = 0; attempt <= 16; attempt++)
            {
                // В конце — место в центре сектора, вдали от носа сухогруза и выходов верфей.
                float angle = sector + (attempt == 16 ? 0f : rnd.NextFloat(-0.28f, 0.28f));
                float distance = AtollRadius * (attempt == 16 ? 0.37f : rnd.NextFloat(0.33f, 0.47f));
                var cell = (int2)math.round(MapCenter + AtollDirection(angle) * distance);
                var facing = Cardinal(angle);
                if (!AtollSpaceAvailable(cell, facing, length, width, occupied))
                    continue;
                PlaceAtollSite(cell, facing, ResourceKind.SalvagePlatform, type, length, width, seaTop, occupied);
                return;
            }
            throw new System.InvalidOperationException("Rust Atoll lagoon has no room for a salvage platform.");
        }

        void PlaceShoreDetails(float sector, int side, NativeArray<bool> occupied)
        {
            // Две группы на внутренней кромке и одна на внешнем берегу, сбоку от подхода к причалу.
            for (int group = 0; group < 3; group++)
            {
                bool outer = group == 2;
                for (int attempt = 0; attempt < 12; attempt++)
                {
                    float angle = sector + side * rnd.NextFloat(0.15f, 0.34f);
                    float radius = outer ? rnd.NextFloat(0.81f, 0.93f)
                                         : rnd.NextFloat(group == 0 ? 0.49f : 0.57f, group == 0 ? 0.58f : 0.68f);
                    var cell = (int2)math.round(MapCenter + AtollDirection(angle) * (AtollRadius * radius));
                    var facing = Cardinal(angle + (outer ? 0f : math.PI * 0.5f));
                    int ground = (int)math.floor(outSurface[Idx(cell.x, cell.y)] + 0.5f);
                    bool wet = ground < seaTop;
                    var type = (AtollDebris)((wet ? 0 : 2) + rnd.NextInt(2));
                    const int length = ArenaDecorator.DebrisHalfLength, width = ArenaDecorator.DebrisHalfWidth;
                    if (!AtollSpaceAvailable(cell, facing, length, width, occupied))
                        continue;
                    PlaceAtollSite(cell, facing, ResourceKind.AtollDebris, (byte)type, length, width,
                        math.max(seaTop - 1, ground), occupied, 7f);
                    break;
                }
            }
        }

        bool AtollSpaceAvailable(int2 cell, int2 facing, int halfLength, int halfWidth, NativeArray<bool> occupied)
        {
            var extents = (math.abs(facing) * halfLength + math.abs(new int2(-facing.y, facing.x)) * halfWidth) / k + 2;
            if (!Inside(cell - extents) || !Inside(cell + extents))
                return false;
            for (int z = cell.y - extents.y; z <= cell.y + extents.y; z++)
                for (int x = cell.x - extents.x; x <= cell.x + extents.x; x++)
                    if (occupied[Idx(x, z)])
                        return false;
            return true;
        }

        void PlaceAtollSite(int2 cell, int2 facing, ResourceKind kind, byte variant, int halfLength, int halfWidth,
            int deckHeight, NativeArray<bool> occupied, float slope = 12f)
        {
            // Тонкий выровненный слой под палубой задаёт её высоту. По краям песчаная отмель
            // спускается к дну, чтобы игрок и рейдеры могли подходить с разных сторон.
            var across = new int2(-facing.y, facing.x);
            var extentVoxels = math.abs(facing) * halfLength + math.abs(across) * halfWidth;
            var extents = (int2)math.ceil(((float2)extentVoxels + slope) / k);
            for (int z = -extents.y; z <= extents.y; z++)
                for (int x = -extents.x; x <= extents.x; x++)
                {
                    var delta = new int2(x, z);
                    var p = cell + delta;
                    if (!Inside(p))
                        continue;
                    int along = math.abs(delta.x * facing.x + delta.y * facing.y) * k;
                    int side = math.abs(delta.x * across.x + delta.y * across.y) * k;
                    int distance = math.max(along - halfLength, side - halfWidth);
                    if (distance >= slope || (distance > 0 && occupied[Idx(p.x, p.y)]))
                        continue;
                    int i = Idx(p.x, p.y);
                    SetSurface(i, math.lerp(deckHeight, outSurface[i], math.saturate(distance / slope)));
                    occupied[i] = true;
                }
            outResources.Add(new ResourcePoint { cell = cell, kind = kind, team = -1, facing = facing, variant = variant });
        }

        static float2 AtollDirection(float angle) => new(math.cos(angle), math.sin(angle));

        static int2 Cardinal(float angle)
        {
            float x = math.cos(angle), z = math.sin(angle);
            return math.abs(x) > math.abs(z) ? new int2((int)math.sign(x), 0) : new int2(0, (int)math.sign(z));
        }
    }
}
