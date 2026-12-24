using System;
using System.Collections.Generic;
using System.Diagnostics;
using Unity.Mathematics;
using UnityEngine.AI;
using Object = UnityEngine.Object;

/// <summary>Main проверяет раскладку в размере Raid. Play запускается сразу после расстановки добычи.</summary>
public static class ProbeJungle
{
    const int CellVoxels = 2;
    const float CellSize = 0.2260206f * CellVoxels;
    // Расстояние между соседними пересечениями галерей в вокселях.
    const int BayX = 80, BayZ = 120;

    public static string Main()
    {
        const int count = 64;
        var hashes = new HashSet<ulong>();
        var timer = new Stopwatch();
        ulong baseline = CheckLayout(1, timer);
        timer.Reset();
        for (int seed = 1; seed <= count; seed++)
            Check(hashes.Add(CheckLayout(seed, timer)), $"Сид {seed} повторяет другую раскладку");
        double average = timer.Elapsed.TotalMilliseconds / count;
        Check(CheckLayout(1, timer) == baseline, "Повторный сид изменил карту");
        return $"{count} разных раскладок 400×400, повторный сид совпал. Генерация в среднем {average:F1} мс без проверок.";
    }

    static ulong CheckLayout(int seed, Stopwatch timer)
    {
        var settings = ArenaGenSettings.Default;
        settings.shape = ArenaShape.Jungle;
        settings.seed = seed;
        timer.Start();
        using var map = ArenaLayoutGenerator.Generate(settings, ArenaBiome.Jungle, 400, 48, 400, CellVoxels);
        timer.Stop();

        var landings = new List<int2>();
        var temples = new List<int2>();
        var reliquaries = new HashSet<int2>();
        var crates = new HashSet<int2>();
        ulong hash = 14695981039346656037UL;
        void Mix(int n) => hash = unchecked((hash ^ (uint)n) * 1099511628211UL);
        foreach (var site in map.resources)
        {
            var cell = site.cell;
            Check((uint)cell.x < map.sizeX && (uint)cell.y < map.sizeZ, $"Сид {seed}, {site.kind} за картой в {cell}");
            int i = cell.y * map.sizeX + cell.x;
            Mix(i);
            Mix((int)site.kind);
            Mix(site.variant);
            Mix(site.facing.x);
            Mix(site.facing.y);
            if (site.kind == ResourceKind.Landing)
            {
                foreach (var other in landings)
                    Check(math.distance((float2)other, (float2)cell) * CellSize > 40f,
                        $"Сид {seed}, слишком близкие причалы в {other} и {cell}");
                landings.Add(cell);
            }
            else if (HasCrate(site.kind))
            {
                Check(crates.Add(cell), $"Сид {seed}, ящики совпадают в {cell}");
                if (site.kind == ResourceKind.Temple) temples.Add(cell);
                if (site.kind == ResourceKind.Reliquary) reliquaries.Add(cell);
            }
            else continue;
            Check(map.waterTop[i] == 0, $"Сид {seed}, затоплен {site.kind} в {cell}");
        }
        Check(landings.Count == 6 && landings[0].Equals(map.baseOne) && landings.Contains(map.baseTwo),
            $"Сид {seed}, проверьте причалы и высадку");
        Check(temples.Count == 2 && reliquaries.Count == 4 && crates.Count == 10,
            $"Сид {seed}, храмов {temples.Count}, реликвариев {reliquaries.Count}, всего ящиков {crates.Count}");
        foreach (var temple in temples)
        {
            bool Opposite(int side)
            {
                var corner = new int2(BayX, side * BayZ) / CellVoxels;
                return reliquaries.Contains(temple + corner) && reliquaries.Contains(temple - corner);
            }
            Check(Opposite(1) || Opposite(-1), $"Сид {seed}, нужны реликварии в противоположных углах храма {temple}");
        }

        for (int i = 0; i < map.surface.Length; i++)
        {
            Mix(math.asint(map.surface[i]));
            Mix(map.flags[i]);
        }
        Mix(map.trees.Length);
        foreach (var tree in map.trees) Mix(tree.y * map.sizeX + tree.x);
        foreach (var rock in map.rocks) Mix(rock.y * map.sizeX + rock.x);
        return hash;
    }

    public static string Play()
    {
        var arena = Object.FindAnyObjectByType<VoxelArena>();
        var nav = Object.FindAnyObjectByType<ArenaNavMesh>();
        Check(arena && nav && RaidDirector.Current && arena.Shape == ArenaShape.Jungle && arena.Biome == ArenaBiome.Jungle &&
            nav.HasNavMesh && !nav.IsBusy && RaidDirector.Current.Populated, "Дождитесь начала вылазки в джунгли");
        var filter = new NavMeshQueryFilter { agentTypeID = nav.AgentTypeID, areaMask = NavMesh.AllAreas };
        Check(NavMesh.SamplePosition(arena.BaseOne, out var start, 2f, filter), "Нет навигации на высадке");
        var path = new NavMeshPath();
        void Route(UnityEngine.Vector3 target, string name)
        {
            Check(NavMesh.SamplePosition(target, out var hit, 1.2f, filter) &&
                NavMesh.CalculatePath(start.position, hit.position, filter, path) &&
                path.status == NavMeshPathStatus.PathComplete, $"Сид {arena.Seed}, нет пути к {name} в {target}");
        }
        Check(ExtractionZone.All.Count == 3, "Ожидались три точки эвакуации");
        foreach (var exit in ExtractionZone.All) Route(exit.transform.position, exit.name);

        int crates = 0, crossings = 0;
        foreach (var site in arena.Layout.resources)
        {
            if (!HasCrate(site.kind)) continue;
            var root = RaidGatherSpots.SiteRoot(arena, site.cell);
            var center = new float3(0.5f, 0f, 0.5f);
            CheckClearance(arena, root, 8);
            Route(arena.VoxelToWorld((float3)root + center), site.kind.ToString());
            crates++;
            if (site.kind != ResourceKind.Temple) continue;
            // Лестница из одного из четырёх дворов поднимается на кровлю поперечной галереи.
            int stairSide = site.variant < 2 ? -1 : 1;
            var entrance = root + new int3(site.facing.x * 40, 0, stairSide * 100);
            CheckClearance(arena, entrance, 10);
            Route(arena.VoxelToWorld((float3)entrance + center), "входу во двор с лестницей");
            var roof = root + new int3(site.facing.x * 40, 22, stairSide * 16);
            Route(arena.VoxelToWorld((float3)roof + center), "крыше храма");
            for (int z = -BayZ; z <= BayZ; z += BayZ)
                for (int x = -BayX; x <= BayX; x += BayX)
                {
                    var node = root + new int3(x, 0, z);
                    CheckClearance(arena, node, 10);
                    bool covered = false;
                    for (int y = 12; y <= 26 && !covered; y++)
                        covered = arena.GetBlock(node + new int3(0, y, 0)) is VoxelBlocks.Stone or VoxelBlocks.Wall;
                    Check(covered, $"Сид {arena.Seed}, нет каменного перекрытия над {node}");
                    Route(arena.VoxelToWorld((float3)node + center), $"перекрёстку галерей {node}");
                    crossings++;
                }
        }
        Check(crates == 10 && crossings == 18 && Object.FindAnyObjectByType<RaidCache>(),
            $"Проверьте охраняемый ящик и храмы. Мест добычи {crates}, перекрёстков {crossings}");
        return $"Сид {arena.Seed}, полные пути к 3 выходам, 10 местам добычи, 18 крытым перекрёсткам и 2 крышам. " +
               $"Деревьев {arena.Layout.trees.Length}, генерация {arena.LastGenerateMs:F0} мс.";
    }

    static bool HasCrate(ResourceKind kind) => kind is ResourceKind.Temple or ResourceKind.Reliquary or ResourceKind.Shrine;

    static void CheckClearance(VoxelArena arena, int3 root, int height)
    {
        for (int y = 0; y < height; y++)
        {
            var p = root + new int3(0, y, 0);
            Check(arena.GetBlock(p) == VoxelBlocks.Air, $"Сид {arena.Seed}, проход перекрыт в {p}");
        }
    }

    static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}
