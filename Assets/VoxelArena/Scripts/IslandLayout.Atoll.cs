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

        void PlaceAtollSites(NativeArray<bool> occupied)
        {
            // Уже расставлены только причалы. За каждым — рейдовый вход в верфь по сухому проходу.
            int landings = outResources.Length;
            for (int i = 0; i < landings; i++)
            {
                var landing = outResources[i];
                var facing = -landing.facing;
                var cell = landing.cell + facing * rnd.NextInt(22, 28);
                PlaceAtollSite(cell, facing, ResourceKind.Shipyard,
                    ArenaDecorator.ShipyardHalfLength, ArenaDecorator.ShipyardHalfWidth, seaTop + 2, occupied);
            }

            var ship = (int2)math.round(MapCenter + rnd.NextFloat2(-8f, 8f));
            var shipFacing = Cardinal(rnd.NextFloat(0f, 2f * math.PI));
            PlaceAtollSite(ship, shipFacing, ResourceKind.Freighter,
                ArenaDecorator.FreighterHalfLength, ArenaDecorator.FreighterHalfWidth, seaTop, occupied);

            // Площадки лежат в четырёх диагональных бухтах: они обходят оконечности сухогруза
            // и оставляют воду между собой и береговыми верфями.
            float start = math.PI * 0.25f + rnd.NextInt(4) * math.PI * 0.5f;
            for (int i = 0; i < 4; i++)
            {
                float angle = start + i * math.PI * 0.5f + rnd.NextFloat(-0.10f, 0.10f);
                var direction = new float2(math.cos(angle), math.sin(angle));
                float distance = AtollRadius * rnd.NextFloat(0.35f, 0.38f);
                var cell = (int2)math.round(MapCenter + direction * distance);
                PlaceAtollSite(cell, Cardinal(angle), ResourceKind.SalvagePlatform,
                    ArenaDecorator.PlatformHalfLength, ArenaDecorator.PlatformHalfWidth, seaTop, occupied);
            }
        }

        void PlaceAtollSite(int2 cell, int2 facing, ResourceKind kind, int halfLength, int halfWidth, int deckHeight,
            NativeArray<bool> occupied)
        {
            // Тонкий выровненный слой под палубой задаёт её высоту. По краям песчаная отмель
            // спускается к дну, чтобы игрок и рейдеры могли подходить с разных сторон.
            const float slope = 12f;
            int radius = (int)math.ceil((halfLength + slope) / k);
            var across = new int2(-facing.y, facing.x);
            for (int z = -radius; z <= radius; z++)
                for (int x = -radius; x <= radius; x++)
                {
                    var delta = new int2(x, z);
                    var p = cell + delta;
                    if (!Inside(p))
                        continue;
                    int along = math.abs(delta.x * facing.x + delta.y * facing.y) * k;
                    int side = math.abs(delta.x * across.x + delta.y * across.y) * k;
                    int distance = math.max(along - halfLength, side - halfWidth);
                    if (distance >= slope)
                        continue;
                    int i = Idx(p.x, p.y);
                    SetSurface(i, math.lerp(deckHeight, outSurface[i], math.saturate(distance / slope)));
                    occupied[i] = true;
                }
            outResources.Add(new ResourcePoint { cell = cell, kind = kind, team = -1, facing = facing });
        }

        static int2 Cardinal(float angle)
        {
            float x = math.cos(angle), z = math.sin(angle);
            return math.abs(x) > math.abs(z) ? new int2((int)math.sign(x), 0) : new int2(0, (int)math.sign(z));
        }
    }
}
