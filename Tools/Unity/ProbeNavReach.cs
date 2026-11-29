using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Text;
using UnityEngine;
using UnityEngine.AI;

// Дойдёт ли бот из одного края карты до другого: пути NavMesh пехоты (как у ShooterBot.Repath) между крайними
// точками суши - запад-восток, юг-север и по диагоналям, в обе стороны. Потом от точки у центра до сетки точек
// по всей суше: сколько путей полные. Для неполного пути - короткий путь к соседней достижимой точке сетки:
// полный - значит дальний путь оборвал поиск, а не разрыв NavMesh. Плюс связки швов, не легшие на NavMesh.
// Запуск в Play (сцена Raid или SampleScene, после сборки NavMesh):
// unity command run_script --file Tools/Unity/ProbeNavReach.cs --project-path "<путь к проекту>"
public static class ProbeNavReach
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    // Шаг сетки в вокселях: на острове 800 вокселей - 50 × 50 точек
    const int Step = 16;

    class Point
    {
        public int x, z;
        public Vector3 position;
        public bool reached;
    }

    public static string Main()
    {
        Application.runInBackground = true;
        var arena = Object.FindAnyObjectByType<VoxelArena>();
        var nav = Object.FindAnyObjectByType<ArenaNavMesh>();
        var log = new StringBuilder();
        log.AppendLine($"сид {arena.Seed}, вокселей {arena.Dims.x}×{arena.Dims.z}, воксель {arena.VoxelSize:0.000} м, " +
                       $"NavMesh {(nav.HasNavMesh ? "собран" : "НЕ собран")}, связок {nav.LinkCount}, " +
                       $"мелководье проходимо {arena.Layout.wadeableWater}");
        if (!nav.HasNavMesh)
            return log.ToString();

        var filter = new NavMeshQueryFilter { agentTypeID = nav.AgentTypeID, areaMask = NavMesh.AllAreas };

        // Сетка точек на земле: суша (и мелководье, если по нему ходят), где рядом есть NavMesh
        var points = new List<Point>();
        int landColumns = 0;
        for (int z = Step / 2; z < arena.Dims.z; z += Step)
            for (int x = Step / 2; x < arena.Dims.x; x += Step)
            {
                if (arena.IsWaterAt(x, z) && !arena.Layout.wadeableWater)
                    continue;
                landColumns++;
                var ground = arena.VoxelToWorld(new Unity.Mathematics.float3(x + 0.5f, arena.GroundY(x, z) + 1, z + 0.5f));
                if (!NavMesh.SamplePosition(ground, out var hit, 1f, filter))
                    continue;
                points.Add(new Point { x = x, z = z, position = hit.position });
            }
        log.AppendLine($"точек сетки (шаг {Step} вокселей): суша {landColumns}, на NavMesh {points.Count}");
        if (points.Count < 2)
            return log.ToString();

        var path = new NavMeshPath();

        // Края: крайние точки суши по сторонам и углам
        var west = Extreme(points, p => -p.x);
        var east = Extreme(points, p => p.x);
        var south = Extreme(points, p => -p.z);
        var north = Extreme(points, p => p.z);
        var sw = Extreme(points, p => -p.x - p.z);
        var ne = Extreme(points, p => p.x + p.z);
        var nw = Extreme(points, p => -p.x + p.z);
        var se = Extreme(points, p => p.x - p.z);
        log.AppendLine("Края:");
        foreach (var (name, a, b) in new[] { ("запад-восток", west, east), ("юг-север", south, north),
                                             ("юго-запад - северо-восток", sw, ne), ("северо-запад - юго-восток", nw, se) })
        {
            log.AppendLine($"  {name}: {Describe(a, b, filter, path)}");
            log.AppendLine($"  обратно: {Describe(b, a, filter, path)}");
        }

        // Охват: от точки у центра до всех точек сетки
        var center = arena.WorldBounds.center;
        Point start = points[0];
        foreach (var p in points)
            if (Flat(p.position - center).sqrMagnitude < Flat(start.position - center).sqrMagnitude)
                start = p;

        var timer = Stopwatch.StartNew();
        var unreached = new List<(Point point, float gap)>();
        foreach (var p in points)
        {
            NavMesh.CalculatePath(start.position, p.position, filter, path);
            p.reached = path.status == NavMeshPathStatus.PathComplete;
            if (!p.reached)
                unreached.Add((p, EndGap(path, p.position)));
        }
        log.AppendLine($"От центра {start.position}: полных путей {points.Count - unreached.Count} из {points.Count}, " +
                       $"{timer.Elapsed.TotalMilliseconds:0} мс");

        // Неполные: есть ли короткий полный путь к соседней достижимой точке сетки
        var byCell = new Dictionary<(int, int), Point>();
        foreach (var p in points)
            byCell[(p.x, p.z)] = p;
        int searchLimited = 0;
        var cut = new List<(Point point, float gap)>();
        foreach (var (p, gap) in unreached)
        {
            bool viaNeighbour = false;
            for (int dz = -1; dz <= 1 && !viaNeighbour; dz++)
                for (int dx = -1; dx <= 1 && !viaNeighbour; dx++)
                {
                    if ((dx == 0 && dz == 0) || !byCell.TryGetValue((p.x + dx * Step, p.z + dz * Step), out var n) || !n.reached)
                        continue;
                    NavMesh.CalculatePath(n.position, p.position, filter, path);
                    viaNeighbour = path.status == NavMeshPathStatus.PathComplete;
                }
            if (viaNeighbour)
                searchLimited++;
            else
                cut.Add((p, gap));
        }
        // Отрезанные по глубине воды над дном: глубокая вода у края карты - не суша, бот туда и не должен идти
        int cutDry = 0, cutShallow = 0, cutDeep = 0;
        foreach (var (p, _) in cut)
        {
            int depth = WaterDepth(arena, p.x, p.z);
            if (depth == 0) cutDry++;
            else if (depth <= 3) cutShallow++;
            else cutDeep++;
        }
        log.AppendLine($"  из неполных: короткий путь от соседа полный (поиск оборвался на длинном пути) {searchLimited}, " +
                       $"отрезаны {cut.Count}: суша {cutDry}, вода до 3 вокселей {cutShallow}, глубже {cutDeep}");
        // Сначала отрезанные на суше и мелководье: они важнее глубокой воды
        cut.Sort((a, b) => WaterDepth(arena, a.point.x, a.point.z).CompareTo(WaterDepth(arena, b.point.x, b.point.z)));
        for (int i = 0; i < cut.Count && i < 25; i++)
        {
            var (p, gap) = cut[i];
            log.AppendLine($"    воксель ({p.x}, {p.z}) {p.position}, вода {WaterDepth(arena, p.x, p.z)} вокс., " +
                           $"путь кончился в {gap:0.0} м от точки");
        }

        // Связки швов, у которых конец не лёг на NavMesh
        var layers = (System.Array)typeof(ArenaNavMesh).GetField("seamLinks", Private).GetValue(nav);
        var dict = (IDictionary)layers.GetValue(0);
        int links = 0, invalid = 0;
        foreach (IList seamList in dict.Values)
            foreach (var link in seamList)
            {
                links++;
                var instance = (NavMeshLinkInstance)link.GetType().GetField("instance").GetValue(link);
                if (!NavMesh.IsLinkValid(instance))
                    invalid++;
            }
        log.AppendLine($"Связки швов пехоты: {links}, не на NavMesh {invalid}");
        return log.ToString();
    }

    static Point Extreme(List<Point> points, System.Func<Point, int> score)
    {
        var best = points[0];
        foreach (var p in points)
            if (score(p) > score(best))
                best = p;
        return best;
    }

    static string Describe(Point a, Point b, NavMeshQueryFilter filter, NavMeshPath path)
    {
        var timer = Stopwatch.StartNew();
        NavMesh.CalculatePath(a.position, b.position, filter, path);
        double ms = timer.Elapsed.TotalMilliseconds;
        var corners = path.corners;
        float length = 0f;
        for (int i = 1; i < corners.Length; i++)
            length += Vector3.Distance(corners[i - 1], corners[i]);
        return $"({a.x}, {a.z}) -> ({b.x}, {b.z}), по прямой {Flat(b.position - a.position).magnitude:0} м: {path.status}, " +
               $"путь {length:0} м, точек {corners.Length}, конец в {EndGap(path, b.position):0.0} м от цели, {ms:0.0} мс";
    }

    static float EndGap(NavMeshPath path, Vector3 target)
    {
        var corners = path.corners;
        return corners.Length == 0 ? float.PositiveInfinity : Vector3.Distance(corners[^1], target);
    }

    // Сколько вокселей воды над поверхностью столбца
    static int WaterDepth(VoxelArena arena, int x, int z)
    {
        int y = arena.SurfaceY(x, z), depth = 0;
        while (y + depth < arena.Dims.y && arena.GetBlock(new Unity.Mathematics.int3(x, y + depth, z)) == VoxelBlocks.Water)
            depth++;
        return depth;
    }

    static Vector3 Flat(Vector3 v) => new(v.x, 0f, v.z);
}
