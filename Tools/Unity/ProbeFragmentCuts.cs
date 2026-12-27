using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Text;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.AI;
using Object = UnityEngine.Object;

// Дыры в NavMesh под обломками (FragmentCuts): обходят ли пути завал. Запуск в Play сцены Raid после загрузки, по шагам:
//  "fell"  - выключает рейдеров, валит 12 ближних к центру деревьев и срезает под корень две постройки;
//  "check" - когда всё улеглось ("wait" - ещё нет): от точек вокруг каждого обломка строит пути на другую сторону и
//            считает те, что проходят сквозь обломок выше 1 м (по коллайдерам), отдельно - на связках швов;
//  "clear" - убирает все обломки: "check" после него должен показать 0 вырезанных коробок;
//  "off", "on" - убрать дыры и вернуть: "check" после "off" показывает, как было без них.
// unity command run_script --file Tools/Unity/ProbeFragmentCuts.cs -- --args "[\"fell\"]"
// Перед запуском - копия ключа Profile.v1 из PlayerPrefs (вылазка в Play забирает рюкзак профиля).
public static class ProbeFragmentCuts
{
    static readonly PropertyInfo Resting = typeof(VoxelFragment).GetProperty("Resting", BindingFlags.Instance | BindingFlags.NonPublic);

    public static string Main(string mode)
    {
        Application.runInBackground = true;
        var arena = Object.FindAnyObjectByType<VoxelArena>();
        var nav = Object.FindAnyObjectByType<ArenaNavMesh>();
        if (arena.IsGenerating || !nav.HasNavMesh || !RaidDirector.Current.Populated)
            return "wait";
        if (mode == "fell")
            return Fell(arena);
        if (mode is "on" or "off")
        {
            foreach (var cut in arena.GetComponentsInChildren<NavMeshObstacle>(true))
                if (cut.size != Vector3.one && (mode == "on" ? cut.gameObject.name == "Fragment Cut off" : cut.enabled))
                {
                    cut.enabled = mode == "on";
                    cut.gameObject.name = mode == "on" ? "Fragment Cut" : "Fragment Cut off";
                }
            return mode;
        }
        if (mode == "clear")
        {
            typeof(VoxelArena).GetMethod("ClearFragments", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(arena, null);
            return "clear";
        }
        return Check(arena, nav);
    }

    static string Fell(VoxelArena arena)
    {
        foreach (var bot in Object.FindObjectsByType<ShooterBot>())
            if (bot.enabled)
                bot.gameObject.SetActive(false);

        int k = arena.CellVoxels;
        var center = arena.WorldBounds.center;
        int trees = 0, sites = 0;
        foreach (var cell in arena.Layout.trees.AsArray().ToArray()
                     .OrderBy(c => math.distancesq((float2)c * k, new float2(arena.Dims.x, arena.Dims.z) * 0.5f)))
        {
            if (trees == 12)
                break;
            var root = RaidGatherSpots.SiteRoot(arena, cell);
            if (Slice(arena, root + new int3(-3, 3, -3), root + new int3(5, 4, 5)) > 0)
                trees++;
        }
        foreach (var site in arena.Layout.resources)
        {
            if (sites == 2 || site.kind is not (ResourceKind.Ruin or ResourceKind.Pavilion or ResourceKind.Shrine or ResourceKind.Reliquary))
                continue;
            var root = RaidGatherSpots.SiteRoot(arena, site.cell);
            if (Slice(arena, root + new int3(-16, 2, -16), root + new int3(17, 3, 17)) > 0)
                sites++;
        }
        return $"{arena.Shape}, сид {arena.Seed}: деревьев {trees}, построек {sites}";
    }

    // Выбивает слой блоков: всё, что держалось на нём, падает
    static int Slice(VoxelArena arena, int3 min, int3 max)
    {
        var cells = new List<int3>();
        for (int y = min.y; y < max.y; y++)
            for (int z = min.z; z < max.z; z++)
                for (int x = min.x; x < max.x; x++)
                    if (arena.GetBlock(new int3(x, y, z)) is not (VoxelBlocks.Air or VoxelBlocks.Water))
                        cells.Add(new int3(x, y, z));
        if (cells.Count > 0)
            arena.ClearVoxels(cells);
        return cells.Count;
    }

    static string Check(VoxelArena arena, ArenaNavMesh nav)
    {
        var fragments = Object.FindObjectsByType<VoxelFragment>();
        int moving = fragments.Count(f => !(bool)Resting.GetValue(f));
        if (nav.IsBusy || arena.MeshesPending || moving > 0)
            return $"wait: двигаются {moving} из {fragments.Length}";

        var filter = new NavMeshQueryFilter { agentTypeID = nav.AgentTypeID, areaMask = NavMesh.AllAreas };
        var path = new NavMeshPath();
        var log = new StringBuilder();
        int big = 0, pairs = 0, blocked = 0, onSeams = 0, partial = 0;
        float region = 2 * VoxelArena.ChunkSize * arena.VoxelSize;
        var origin = arena.transform.position;
        var timer = Stopwatch.StartNew();
        foreach (var fragment in fragments)
        {
            var colliders = fragment.GetComponents<BoxCollider>().Where(c => c.enabled).ToArray();
            var bounds = colliders[0].bounds;
            foreach (var c in colliders)
                bounds.Encapsulate(c.bounds);
            if (bounds.size.y < 1f)
                continue;
            big++;
            float radius = new Vector2(bounds.extents.x, bounds.extents.z).magnitude + 1f;
            for (int i = 0; i < 12; i++)
            {
                var side = Quaternion.Euler(0f, i * 15f, 0f) * Vector3.forward * radius;
                var middle = new Vector3(bounds.center.x, bounds.min.y + 0.3f, bounds.center.z);
                if (!NavMesh.SamplePosition(middle - side, out var a, 1.5f, filter) || !NavMesh.SamplePosition(middle + side, out var b, 1.5f, filter))
                    continue;
                pairs++;
                NavMesh.CalculatePath(a.position, b.position, filter, path);
                if (path.status != NavMeshPathStatus.PathComplete)
                {
                    partial++;
                    if (partial % 6 == 1)
                        log.Append($"\n  нет пути: обломок {bounds.center} размером {bounds.size}, от {a.position} до {b.position}, кончился в {(path.corners.Length > 0 ? path.corners[^1] : a.position)}");
                    continue;
                }
                if (!Blocked(path.corners, out var at))
                    continue;
                blocked++;
                // Ближе метра к границе областей: путь здесь идёт по связке шва, а не по NavMesh
                float sx = Mathf.Repeat(at.x - origin.x + 1f, region), sz = Mathf.Repeat(at.z - origin.z + 1f, region);
                bool seam = sx < 2f || sz < 2f;
                if (seam)
                    onSeams++;
                if (blocked <= 6)
                    log.Append($"\n  сквозь {fragment.name} в {at}{(seam ? ", у шва" : "")}");
            }
        }
        return $"обломков {fragments.Length}, крупных {big}, вырезано коробок {nav.CutCount}, связок {nav.LinkCount}; путей {pairs}: " +
               $"сквозь обломок {blocked} (у швов {onSeams}), неполных {partial}, {timer.Elapsed.TotalMilliseconds:0} мс{log}";
    }

    // Проходит ли путь сквозь обломок выше прыжка: капсула уже персонажа на высоте от 1,1 до 1,6 м
    static bool Blocked(Vector3[] corners, out Vector3 at)
    {
        for (int i = 1; i < corners.Length; i++)
        {
            float length = Vector3.Distance(corners[i - 1], corners[i]);
            for (float d = 0f; d <= length; d += 0.15f)
            {
                at = Vector3.Lerp(corners[i - 1], corners[i], d / Mathf.Max(length, 1e-3f));
                foreach (var hit in Physics.OverlapCapsule(at + Vector3.up * 1.25f, at + Vector3.up * 1.45f, 0.15f))
                    if (hit.attachedRigidbody != null && hit.attachedRigidbody.TryGetComponent<VoxelFragment>(out _))
                        return true;
            }
        }
        at = default;
        return false;
    }
}
