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

    public static string Main()
    {
        var layouts = new HashSet<ulong>();
        ulong baseline = LayoutHash(1);
        var timer = Stopwatch.StartNew();
        for (int seed = 1; seed <= 32; seed++)
            Require(layouts.Add(LayoutHash(seed)), $"сид {seed} повторяет другую раскладку");
        double meanMs = timer.Elapsed.TotalMilliseconds / layouts.Count;
        Require(LayoutHash(1) == baseline, "повторный сид 1 изменил раскладку");

        bool burst = BurstCompiler.Options.EnableBurstCompilation;
        double managedMs;
        try
        {
            BurstCompiler.Options.EnableBurstCompilation = false;
            timer.Restart();
            Require(LayoutHash(1) == baseline, "выход раскладки меняется без Burst");
            managedMs = timer.Elapsed.TotalMilliseconds;
        }
        finally
        {
            BurstCompiler.Options.EnableBurstCompilation = burst;
        }

        return $"{layouts.Count} разных раскладок {LayoutSize}×{LayoutSize}: среднее {meanMs:F1} мс (Burst: {burst}); " +
               $"повторный сид совпал; без Burst {managedMs:F1} мс, раскладка совпала";
    }

    static ulong LayoutHash(int seed)
    {
        var settings = ArenaGenSettings.Default;
        settings.shape = ArenaShape.RustAtoll;
        settings.seed = seed;
        var layout = ArenaLayoutGenerator.Generate(settings, ArenaBiome.RustAtoll, LayoutSize, 48, LayoutSize);
        try
        {
            var exits = new List<int2>();
            int landings = 0, platforms = 0, freighters = 0, yards = 0;
            ulong hash = 14695981039346656037UL;
            void Mix(int value) => hash = unchecked((hash ^ (uint)value) * 1099511628211UL);

            foreach (var resource in layout.resources)
            {
                Mix(resource.cell.x);
                Mix(resource.cell.y);
                Mix(resource.facing.x);
                Mix(resource.facing.y);
                Mix((int)resource.kind);
                if (resource.kind == ResourceKind.Landing)
                {
                    Require(layout.waterTop[resource.cell.y * LayoutSize + resource.cell.x] == 0, $"сид {seed}: причал в воде");
                    landings++;
                    if (!resource.cell.Equals(layout.baseOne))
                        exits.Add(resource.cell);
                }
                platforms += resource.kind == ResourceKind.SalvagePlatform ? 1 : 0;
                freighters += resource.kind == ResourceKind.Freighter ? 1 : 0;
                yards += resource.kind == ResourceKind.Shipyard ? 1 : 0;
                Require(resource.kind is not (ResourceKind.Ruin or ResourceKind.Wreck), $"сид {seed}: в раскладку попала постройка Предела");
            }
            Require(landings == 6 && yards == 6 && platforms == 4 && freighters == 1,
                $"сид {seed}: причалы {landings}, верфи {yards}, площадки {platforms}, сухогрузы {freighters}");
            Require(layout.trees.Length == 0 && layout.rocks.Length == 0, $"сид {seed}: обычная пляжная растительность или камни");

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
            return hash;
        }
        finally
        {
            layout.Dispose();
        }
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
        foreach (var site in arena.Layout.resources)
            if (site.kind is ResourceKind.Freighter or ResourceKind.SalvagePlatform or ResourceKind.Shipyard)
            {
                CheckPath(start.position, arena.CellTop(site.cell), filter, path, site.kind.ToString());
                sites++;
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
