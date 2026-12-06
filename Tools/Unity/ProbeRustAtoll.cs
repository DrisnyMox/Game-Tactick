using System;
using System.Collections.Generic;
using System.Diagnostics;
using Unity.Burst;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.AI;

// Проверяет повторяемость и точки эвакуации на размере Raid. Main — в Edit Mode, Play — после сборки NavMesh.
public static class ProbeRustAtoll
{
    const int LayoutSize = 400;
    const float CellSize = 0.2260206f * 2f;

    struct LayoutSummary
    {
        public ulong hash;
        public int yards, platforms, debris, shoreline;
    }

    public static string Main()
    {
        const int seedCount = 96;
        var layouts = new HashSet<ulong>();
        var yardSets = new HashSet<int>();
        var platformSets = new HashSet<int>();
        var shorelines = new HashSet<int>();
        int allYards = 0, allPlatforms = 0;
        int minDebris = int.MaxValue, maxDebris = 0;
        ulong baseline = InspectLayout(1).hash;
        var timer = Stopwatch.StartNew();
        for (int seed = 1; seed <= seedCount; seed++)
        {
            var summary = InspectLayout(seed);
            Require(layouts.Add(summary.hash), $"сид {seed} повторяет другую раскладку");
            yardSets.Add(summary.yards);
            platformSets.Add(summary.platforms);
            shorelines.Add(summary.shoreline);
            allYards |= summary.yards;
            allPlatforms |= summary.platforms;
            minDebris = Math.Min(minDebris, summary.debris);
            maxDebris = Math.Max(maxDebris, summary.debris);
        }
        double meanMs = timer.Elapsed.TotalMilliseconds / layouts.Count;
        Require(InspectLayout(1).hash == baseline, "повторный сид 1 изменил раскладку");
        Require(allYards == (1 << (int)AtollYard.Count) - 1 && yardSets.Count > 1, "Неполный набор типов верфей");
        Require(allPlatforms == (1 << (int)AtollPlatform.Count) - 1 && platformSets.Count > 1, "Неполный набор площадок");
        Require(shorelines.Count > 1, "Расстояния между соседними причалами не меняются");

        bool burst = BurstCompiler.Options.EnableBurstCompilation;
        double managedMs;
        try
        {
            BurstCompiler.Options.EnableBurstCompilation = false;
            timer.Restart();
            Require(InspectLayout(1).hash == baseline, "выход раскладки меняется без Burst");
            managedMs = timer.Elapsed.TotalMilliseconds;
        }
        finally
        {
            BurstCompiler.Options.EnableBurstCompilation = burst;
        }

        return $"{layouts.Count} раскладок {LayoutSize}×{LayoutSize}, среднее {meanMs:F1} мс (Burst: {burst}). " +
               $"Наборы верфей {yardSets.Count}, площадок {platformSets.Count}, береговых конфигураций {shorelines.Count}. " +
               $"Укрытий на берегах {minDebris}–{maxDebris}. Повторный сид и раскладка без Burst совпали ({managedMs:F1} мс).";
    }

    static LayoutSummary InspectLayout(int seed)
    {
        var settings = ArenaGenSettings.Default;
        settings.shape = ArenaShape.RustAtoll;
        settings.seed = seed;
        var layout = ArenaLayoutGenerator.Generate(settings, ArenaBiome.RustAtoll, LayoutSize, 48, LayoutSize);
        try
        {
            var exits = new List<int2>();
            var landings = new List<ResourcePoint>();
            var yards = new List<ResourcePoint>();
            int platforms = 0, freighters = 0;
            var summary = new LayoutSummary();
            ulong hash = 14695981039346656037UL;
            void Mix(int value) => hash = unchecked((hash ^ (uint)value) * 1099511628211UL);

            foreach (var resource in layout.resources)
            {
                Mix(resource.cell.x);
                Mix(resource.cell.y);
                Mix(resource.facing.x);
                Mix(resource.facing.y);
                Mix((int)resource.kind);
                Mix(resource.variant);
                if (resource.kind == ResourceKind.Landing)
                {
                    Require(layout.waterTop[resource.cell.y * LayoutSize + resource.cell.x] == 0, $"сид {seed}: причал в воде");
                    landings.Add(resource);
                    if (!resource.cell.Equals(layout.baseOne))
                        exits.Add(resource.cell);
                }
                if (resource.kind == ResourceKind.SalvagePlatform)
                {
                    platforms++;
                    AddType(ref summary.platforms, resource.variant, (int)AtollPlatform.Count, seed, "площадка");
                }
                if (resource.kind == ResourceKind.Shipyard)
                {
                    yards.Add(resource);
                    AddType(ref summary.yards, resource.variant, (int)AtollYard.Count, seed, "верфь");
                }
                summary.debris += resource.kind == ResourceKind.AtollDebris ? 1 : 0;
                freighters += resource.kind == ResourceKind.Freighter ? 1 : 0;
                Require(resource.kind is not (ResourceKind.Ruin or ResourceKind.Wreck), $"сид {seed}: в раскладку попала постройка Предела");
            }
            Require(landings.Count == 6 && yards.Count == 6 && platforms == 4 && freighters == 1,
                $"сид {seed}: причалы {landings.Count}, верфи {yards.Count}, площадки {platforms}, сухогрузы {freighters}");
            Require(summary.debris >= 20, $"сид {seed}: слишком мало береговых укрытий ({summary.debris})");
            Require(layout.trees.Length == 0 && layout.rocks.Length == 0, $"сид {seed}: обычная пляжная растительность или камни");
            for (int i = 0; i < landings.Count; i++)
            {
                var landing = landings[i];
                var yard = yards[i];
                int distance = math.csum((yard.cell - landing.cell) * yard.facing);
                Require(distance >= 22 && distance < 30 && math.all(yard.facing == -landing.facing)
                    && math.all(yard.cell == landing.cell + yard.facing * distance), $"сид {seed}: верфь оторвана от причала");
                for (int j = 0; j <= distance; j++)
                {
                    int2 p = landing.cell + yard.facing * j;
                    Require(layout.waterTop[p.y * LayoutSize + p.x] == 0, $"сид {seed}: вода на подходе к верфи");
                }
                float gap = Distance(landing.cell, landings[(i + 1) % landings.Count].cell);
                summary.shoreline = unchecked(summary.shoreline * 31 + (int)(gap / 2f));
            }

            exits.Sort((a, b) => Distance(b, layout.baseOne).CompareTo(Distance(a, layout.baseOne)));
            var selected = new List<int2>();
            foreach (var exit in exits)
                if (selected.TrueForAll(another => Distance(exit, another) > 40f))
                    selected.Add(exit);
            Require(selected.Count >= 3, $"сид {seed}: меньше трёх разнесённых точек эвакуации");

            for (int i = 0; i < layout.surface.Length; i++)
            {
                Mix((int)math.floor(layout.surface[i] + 0.5f));
                Mix(layout.waterTop[i]);
            }
            summary.hash = hash;
            return summary;
        }
        finally
        {
            layout.Dispose();
        }
    }

    static void AddType(ref int types, byte variant, int count, int seed, string kind)
    {
        Require(variant < count && (types & (1 << variant)) == 0, $"сид {seed}: повтор или неизвестный тип ({kind} {variant})");
        types |= 1 << variant;
    }

    public static string Play()
    {
        var arena = UnityEngine.Object.FindAnyObjectByType<VoxelArena>();
        var nav = UnityEngine.Object.FindAnyObjectByType<ArenaNavMesh>();
        Require(arena.Shape == ArenaShape.RustAtoll && arena.Biome == ArenaBiome.RustAtoll && nav.HasNavMesh && !nav.IsBusy,
            "Атолл и NavMesh должны быть готовы");
        Require(ExtractionZone.All.Count == 3, "Ожидались три точки эвакуации");

        var filter = new NavMeshQueryFilter { agentTypeID = nav.AgentTypeID, areaMask = NavMesh.AllAreas };
        Require(NavMesh.SamplePosition(arena.BaseOne, out var start, 2f, filter), "Нет NavMesh на высадке");
        var path = new NavMeshPath();
        foreach (var extraction in ExtractionZone.All)
            CheckPath(start.position, extraction.transform.position, filter, path, extraction.name);

        int sites = 0;
        ResourcePoint landing = default;
        foreach (var site in arena.Layout.resources)
        {
            if (site.kind == ResourceKind.Landing)
                landing = site;
            if (site.kind is ResourceKind.Freighter or ResourceKind.SalvagePlatform or ResourceKind.Shipyard)
            {
                var root = RaidGatherSpots.SiteRoot(arena, site.cell);
                var floor = arena.VoxelToWorld((float3)root + new float3(0.5f, 0f, 0.5f));
                var label = site.kind switch
                {
                    ResourceKind.Shipyard => ((AtollYard)site.variant).ToString(),
                    ResourceKind.SalvagePlatform => ((AtollPlatform)site.variant).ToString(),
                    _ => site.kind.ToString()
                };
                Require(arena.GetBlock(root) == VoxelBlocks.Air, $"Ящик внутри постройки {label}");
                CheckPath(start.position, floor, filter, path, label);
                if (site.kind == ResourceKind.Shipyard)
                    CheckPath(arena.CellTop(landing.cell), floor, filter, path, $"причал — {label}");
                sites++;
            }
        }
        Require(sites == 11, "Ожидались сухогруз, четыре площадки и шесть верфей");
        return $"Сид {arena.Seed}: полные пути к трём эвакуациям, сухогрузу, четырём площадкам и шести верфям";
    }

    static void CheckPath(Vector3 start, Vector3 goal, NavMeshQueryFilter filter, NavMeshPath path, string label)
    {
        Require(NavMesh.SamplePosition(goal, out var end, 2f, filter), $"Нет NavMesh у {label}");
        Require(NavMesh.CalculatePath(start, end.position, filter, path) && path.status == NavMeshPathStatus.PathComplete,
            $"Нет полного пути к {label}");
    }

    static float Distance(int2 a, int2 b) => math.distance((float2)a, (float2)b) * CellSize;

    static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
