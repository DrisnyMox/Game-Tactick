using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using Unity.Collections;
using Unity.Mathematics;

// Связность деревьев ArenaDecorator: блоки дерева, которые не касаются гранью ни ствола, ни земли.
// Опору ищет VoxelSupportJob по соседям через грань, поэтому такие блоки не падают вместе со стволом и висят в воздухе.
// Каждое дерево строится на своей площадке поверх земли, затем заливкой от земли считаются недостижимые блоки.
// Вторая часть — густая роща одним Writer: листья разных деревьев не касаются друг друга и чужого ствола.
// Запуск в Edit Mode: unity command run_script --file Tools/Unity/ProbeTreeConnectivity.cs
public static class ProbeTreeConnectivity
{
    const int Size = 80, Height = 56, Ground = 4, Trees = 50;

    public static string Main()
    {
        var decorator = typeof(ArenaDecorator);
        var writerType = decorator.GetNestedType("Writer", BindingFlags.NonPublic);
        var sb = new StringBuilder();
        int failed = 0;
        foreach (var name in new[] { "Palm", "JungleTree", "Bush", "RoundTree", "Pine", "Cactus" })
        {
            var method = decorator.GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static);
            int broken = 0, floating = 0, total = 0;
            for (int seed = 0; seed < Trees; seed++)
            {
                var dims = new int3(Size, Height, Size);
                using var voxels = new NativeArray<byte>(Size * Height * Size, Allocator.Temp);
                var grid = voxels;
                for (int y = 0; y < Ground; y++)
                    for (int z = 0; z < Size; z++)
                        for (int x = 0; x < Size; x++)
                            grid[(y * Size + z) * Size + x] = VoxelBlocks.Dirt;
                var writer = Activator.CreateInstance(writerType, voxels, dims, 1);
                var rnd = new DotNetRandom(seed * 7919 + 13);
                var root = new int3(Size / 2, Ground, Size / 2);
                var args = name == "RoundTree" ? new object[] { writer, root, rnd, false } : new object[] { writer, root, rnd };
                method.Invoke(null, args);

                int count = Unreached(grid, out int tree);
                total += tree;
                floating += count;
                if (count > 0) broken++;
            }
            if (broken > 0) failed++;
            sb.AppendLine($"{name}: висят блоки у {broken} из {Trees} деревьев, {floating} из {total} блоков");
        }
        failed += Cluster(decorator, writerType, sb);
        return (failed == 0 ? "OK: все деревья связаны и не держатся друг за друга\n" : "ЕСТЬ ОШИБКИ\n") + sb;
    }

    // Густая роща тропических деревьев одним Writer, как в DecorateJob: листья разных деревьев не касаются гранью
    // ни друг друга, ни чужого ствола (иначе срезанное дерево висит на соседнем), и висящих блоков нет
    static int Cluster(Type decorator, Type writerType, StringBuilder sb)
    {
        var kinds = new[] { "Palm", "Palm", "JungleTree", "Bush" }
            .Select(n => decorator.GetMethod(n, BindingFlags.NonPublic | BindingFlags.Static)).ToArray();
        const int Groves = 20, PerGrove = 10;
        int contacts = 0, floating = 0, total = 0;
        var kinds2 = new Dictionary<string, int>();
        for (int seed = 0; seed < Groves; seed++)
        {
            var dims = new int3(Size, Height, Size);
            using var voxels = new NativeArray<byte>(Size * Height * Size, Allocator.Temp);
            var grid = voxels;
            for (int y = 0; y < Ground; y++)
                for (int z = 0; z < Size; z++)
                    for (int x = 0; x < Size; x++)
                        grid[(y * Size + z) * Size + x] = VoxelBlocks.Dirt;
            var owner = new int[grid.Length];
            var ownField = writerType.GetField("own", BindingFlags.Instance | BindingFlags.NonPublic);
            object writer = Activator.CreateInstance(writerType, voxels, dims, 1);
            var rnd = new DotNetRandom(seed * 104729 + 7);
            var place = new System.Random(seed);
            for (int t = 1; t <= PerGrove; t++)
            {
                var before = grid.ToArray();
                var root = new int3(Size / 2 - 10 + place.Next(21), Ground, Size / 2 - 10 + place.Next(21));
                var args = new object[] { writer, root, rnd };
                kinds[place.Next(kinds.Length)].Invoke(null, args);
                writer = args[0];
                rnd = (DotNetRandom)args[2];
                for (int i = 0; i < grid.Length; i++)
                    if (grid[i] != before[i]) owner[i] = Tree(grid[i]) ? t : 0;
                // Клетки, которые дерево записало тем же блоком (ствол поверх ствола), сетка не выдаёт: берём их у Writer
                foreach (var p in (NativeHashSet<int3>)ownField.GetValue(writer))
                    if (Tree(grid[Index(p)])) owner[Index(p)] = t;
            }
            for (int i = Size * Size * Ground; i < grid.Length; i++)
            {
                if (!Tree(grid[i])) continue;
                int x = i % Size, z = i / Size % Size, y = i / (Size * Size);
                for (int d = 0; d < 6; d += 2)
                {
                    var n = new int3(x, y, z);
                    n[d >> 1] += 1;
                    if (math.any(n >= new int3(Size, Height, Size))) continue;
                    int j = Index(n);
                    if (!Tree(grid[j]) || owner[j] == owner[i]) continue;
                    if (grid[i] == VoxelBlocks.Wood && grid[j] == VoxelBlocks.Wood) continue;
                    contacts++;
                    string pair = $"{grid[i]}-{grid[j]}";
                    kinds2[pair] = kinds2.TryGetValue(pair, out int c) ? c + 1 : 1;
                }
            }
            floating += Unreached(grid, out int blocks);
            total += blocks;
        }
        sb.AppendLine($"Роща ({Groves} по {PerGrove}): касаний листьями между деревьями {contacts} ({string.Join(", ", kinds2.Select(k => k.Key + ": " + k.Value))}), висят {floating} из {total} блоков");
        return contacts + floating > 0 ? 1 : 0;
    }

    static bool Tree(byte block) => block == VoxelBlocks.Wood || block == VoxelBlocks.Leaves || block == VoxelBlocks.LeavesAlt;

    // Заливка по граням от земли, как опора в VoxelSupportJob
    static int Unreached(NativeArray<byte> grid, out int tree)
    {
        var seen = new bool[grid.Length];
        var queue = new Queue<int3>();
        for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++)
            {
                var p = new int3(x, 0, z);
                seen[Index(p)] = true;
                queue.Enqueue(p);
            }
        while (queue.Count > 0)
        {
            var p = queue.Dequeue();
            for (int d = 0; d < 6; d++)
            {
                var n = p;
                n[d >> 1] += (d & 1) * 2 - 1;
                if (math.any(n < 0) || math.any(n >= new int3(Size, Height, Size))) continue;
                int i = Index(n);
                if (seen[i] || !Solid(grid[i])) continue;
                seen[i] = true;
                queue.Enqueue(n);
            }
        }
        int count = 0;
        tree = 0;
        for (int i = Size * Size * Ground; i < grid.Length; i++)
        {
            if (!Solid(grid[i])) continue;
            tree++;
            if (!seen[i]) count++;
        }
        return count;
    }

    static bool Solid(byte block) => block != VoxelBlocks.Air && block != VoxelBlocks.Water;
    static int Index(int3 p) => (p.y * Size + p.z) * Size + p.x;
}
