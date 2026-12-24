using System;
using System.Collections.Generic;
using System.Diagnostics;
using Unity.Mathematics;
using UnityEngine.AI;
using Object = UnityEngine.Object;

/// <summary>Проверка Цветущих террас в размере Raid. Main в редакторе, Play после расстановки добычи.</summary>
public static class ProbeTerraces
{
    public static string Main()
    {
        const int count = 64;
        var hashes = new HashSet<ulong>();
        var original = CheckLayout(1);
        var timer = Stopwatch.StartNew();
        for (int seed = 1; seed <= count; seed++)
            Check(hashes.Add(CheckLayout(seed)), $"Сид {seed} повторяет другую раскладку");
        timer.Stop();
        Check(original == CheckLayout(1), "Повторный сид изменил карту");
        return $"{count} раскладок 400×400, в среднем {timer.Elapsed.TotalMilliseconds / count:F1} мс с проверками";
    }

    static ulong CheckLayout(int seed)
    {
        var settings = ArenaGenSettings.Default;
        settings.shape = ArenaShape.Terraces;
        settings.seed = seed;
        using var map = ArenaLayoutGenerator.Generate(settings, ArenaBiome.Terraces, 400, 48, 400);
        var piers = new List<int2>();
        int boats = 0, arches = 0, palaces = 0, gardens = 0;
        int variants = 0;
        ulong hash = 14695981039346656037UL;
        void Mix(int n) => hash = unchecked((hash ^ (uint)n) * 1099511628211UL);
        foreach (var site in map.resources)
        {
            int i = site.cell.y * map.sizeX + site.cell.x;
            Mix(i);
            Mix(site.variant);
            switch (site.kind)
            {
                case ResourceKind.Landing:
                    foreach (var p in piers)
                        Check(math.distance((float2)site.cell, p) * 0.4520412f > 40f, $"Причалы слишком близко, сид {seed}");
                    piers.Add(site.cell);
                    Check(map.waterTop[i] == 0, $"Затопленный причал, сид {seed}");
                    break;
                case ResourceKind.Palace:
                    palaces++;
                    break;
                case ResourceKind.Pavilion:
                    gardens++;
                    variants |= 1 << site.variant;
                    break;
                case ResourceKind.Aqueduct:
                    arches++;
                    break;
                case ResourceKind.Sailboat:
                    boats++;
                    Check(map.surface[i] == 12, $"Лодка не на мелководье, сид {seed}");
                    break;
            }
        }
        Check(piers.Count == 6 && piers[0].Equals(map.baseOne) && boats == 3 && arches == 1 &&
            palaces == 1 && gardens == 9 && variants == 7, $"Неполная карта, сид {seed}");
        for (int i = 0; i < map.surface.Length; i++)
            Mix((int)math.round(map.surface[i]));
        foreach (var tree in map.trees) Mix(tree.y * map.sizeX + tree.x);
        return hash;
    }

    public static string Play()
    {
        var arena = Object.FindAnyObjectByType<VoxelArena>();
        var nav = Object.FindAnyObjectByType<ArenaNavMesh>();
        Check(arena.Shape == ArenaShape.Terraces && arena.Biome == ArenaBiome.Terraces &&
            nav.HasNavMesh && !nav.IsBusy && RaidDirector.Current.Populated, "Дождитесь вылазки на террасы");
        var filter = new NavMeshQueryFilter { agentTypeID = nav.AgentTypeID, areaMask = NavMesh.AllAreas };
        Check(NavMesh.SamplePosition(arena.BaseOne, out var start, 2f, filter), "Нет навигации на старте");
        var path = new NavMeshPath();
        void Route(UnityEngine.Vector3 target, string name)
        {
            Check(NavMesh.SamplePosition(target, out var hit, 1.2f, filter) &&
                NavMesh.CalculatePath(start.position, hit.position, filter, path) &&
                path.status == NavMeshPathStatus.PathComplete, $"Нет пути к {name}, {target}");
        }
        Check(ExtractionZone.All.Count == 3, "Нет трёх эвакуаций");
        foreach (var exit in ExtractionZone.All) Route(exit.transform.position, exit.name);
        int sites = 0;
        foreach (var site in arena.Layout.resources)
        {
            if (site.kind is not (ResourceKind.Palace or ResourceKind.Pavilion)) continue;
            var root = RaidGatherSpots.SiteRoot(arena, site.cell);
            for (int y = 0; y < 8; y++)
                Check(arena.GetBlock(root + new int3(0, y, 0)) == VoxelBlocks.Air, $"Ящик перекрыт в {site.cell}");
            var floor = (float3)root + new float3(0.5f, 0, 0.5f);
            Route(arena.VoxelToWorld(floor), site.kind.ToString());
            if (site.kind == ResourceKind.Palace)
                Route(arena.VoxelToWorld(floor + new float3(-24, 13, 0)), "верхней террасе");
            sites++;
        }
        Check(sites == 10 && Object.FindAnyObjectByType<RaidCache>(), "Проверьте места добычи и охраняемый ящик");
        return $"Сид {arena.Seed}, полные пути к 3 выходам, 10 ящикам и верхней террасе. " +
               $"Деревьев {arena.Layout.trees.Length}, генерация {arena.LastGenerateMs:F0} мс";
    }

    static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}
