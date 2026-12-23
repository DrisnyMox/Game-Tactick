using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Unity.Jobs.LowLevel.Unsafe;
using Unity.Mathematics;
using UnityEditor;
using UnityEditor.Profiling;
using UnityEditorInternal;
using UnityEngine;
using UnityEngine.LowLevel;
using UnityEngine.PlayerLoop;
using Object = UnityEngine.Object;

// Длина каждого кадра в сцене Raid при тяжёлой работе: загрузка, бой рейдеров, очереди пуль, дробь, осадное орудие,
// гранаты, залп гранатомёта, падение деревьев. Кадр меряется по часам от начала цикла Unity до конца отрисовки: время
// окон редактора и ожидание развёртки сюда не входят.
// workers = 0 выключает рабочие потоки: джобы идут в главном потоке, как в WebGL. deep = 1 печатает из профайлера,
// чем был занят самый долгий кадр каждой части (сам профайлер удлиняет кадры, числа брать из запуска без него).
// Проба сама входит в Play, останавливается на первом исключении, выходит из Play и возвращает профиль игрока.
// Открыта должна быть сцена Raid. Итог: Logs/ProbeFrameBudget_<label>.txt, последняя строка — «готово».
// Запуск: unity command run_script --file Tools/Unity/ProbeFrameBudget.cs -- --args "[\"0\",\"0\",\"before\"]"
public static class ProbeFrameBudget
{
    const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
    const string ProfileKey = "Profile.v1";
    const float LoadLimit = 240f;

    struct FrameStart { }
    struct Step { }
    struct FrameEnd { }

    sealed class Phase
    {
        public string name;
        public readonly List<double> frames = new();
        // Номер каждого кадра в профайлере
        public readonly List<int> profilerFrames = new();
        public int pendingFrames;
        // Из чего состоит каждый кадр
        public readonly List<string> notes = new();
    }

    static readonly FieldInfo WorkMs = typeof(FrameBudget).GetField("workMs", BindingFlags.Static | BindingFlags.NonPublic);
    static double beforeUpdateMs, afterUpdateMs, beforeRenderMs;
    static int lastCollections;

    struct UpdateEnd { }
    struct RenderStart { }

    static double Since(long ticks) => (Stopwatch.GetTimestamp() - ticks) * 1000.0 / Stopwatch.Frequency;

    static string label, savedProfile;
    static bool deep, finished, seeded;
    static int workers, savedWorkers, savedHistory, exceptions;
    static readonly List<Phase> phases = new();
    static readonly StringBuilder log = new();
    static IEnumerator<float> scenario;
    static float resumeAt;
    static long startTicks;
    static VoxelArena arena;
    static ArenaNavMesh navMesh;
    static CharacterHealth player;
    static Func<bool> meshesPending;

    // Сколько кадров хранит профайлер (настройка редактора, возвращается после пробы): обычных 300 не хватает на прогон
    static PropertyInfo History => typeof(ProfilerDriver).Assembly.GetTypes().First(t => t.Name == "ProfilerUserSettings")
        .GetProperty("frameCount", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);

    static string ResultPath => $"Logs/ProbeFrameBudget_{label}.txt";

    public static string Main(string workerCount = "0", string profile = "0", string name = "run")
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
            return "Сначала останови Play";
        if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().name != "Raid")
            return "Открой сцену Raid";
        workers = int.Parse(workerCount);
        deep = profile == "1";
        label = name;
        savedProfile = PlayerPrefs.GetString(ProfileKey, "");
        // Копия на случай, если редактор закроют посреди пробы
        File.WriteAllText("Logs/ProbeFrameBudget_profile.json", savedProfile);
        File.Delete(ResultPath);
        savedWorkers = JobsUtility.JobWorkerCount;
        // До Play: генерация начинается в Start и сразу решает, есть ли рабочие потоки
        JobsUtility.JobWorkerCount = workers;
        EditorApplication.playModeStateChanged += PlayModeChanged;
        // Вставки стоят ещё до Play: сид надо поставить до VoxelArena.Start
        AddHooks();
        EditorApplication.EnterPlaymode();
        return "вхожу в Play";
    }

    static void PlayModeChanged(PlayModeStateChange change)
    {
        if (change == PlayModeStateChange.EnteredPlayMode)
        {
            Application.runInBackground = true;
            Application.logMessageReceived += LogReceived;
            JobsUtility.JobWorkerCount = workers;
            AddHooks();
            // У первого кадра Play начала кадра не было: без этого в него попал бы вход в Play
            startTicks = Stopwatch.GetTimestamp();
            if (deep)
            {
                savedHistory = (int)History.GetValue(null);
                History.SetValue(null, 2000);
                ProfilerDriver.ClearAllFrames();
                ProfilerDriver.profileEditor = false;
                ProfilerDriver.enabled = true;
            }
            scenario = Scenario();
        }
        else if (change == PlayModeStateChange.EnteredEditMode)
        {
            EditorApplication.playModeStateChanged -= PlayModeChanged;
            Application.logMessageReceived -= LogReceived;
            JobsUtility.JobWorkerCount = savedWorkers;
            PlayerPrefs.SetString(ProfileKey, savedProfile);
            PlayerPrefs.Save();
            RemoveHooks();
            if (deep)
            {
                ProfilerDriver.enabled = false;
                History.SetValue(null, savedHistory);
            }
            log.AppendLine($"исключений в консоли: {exceptions}{(finished ? "" : ", проба не дошла до конца")}");
            log.AppendLine("готово");
            File.WriteAllText(ResultPath, log.ToString());
        }
    }

    static void LogReceived(string text, string stack, LogType type)
    {
        if (type != LogType.Exception && type != LogType.Assert && type != LogType.Error)
            return;
        exceptions++;
        log.AppendLine($"{type}: {text}\n{stack}");
        if (type == LogType.Exception)
            Stop();
    }

    static void Stop()
    {
        scenario = null;
        EditorApplication.ExitPlaymode();
    }

    // ---------- Сценарий ----------

    static Phase Begin(string name)
    {
        var phase = new Phase { name = name };
        phases.Add(phase);
        return phase;
    }

    static IEnumerator<float> Scenario()
    {
        var loadTimer = Stopwatch.StartNew();
        var load = Begin("загрузка");
        arena = Object.FindAnyObjectByType<VoxelArena>();
        navMesh = Object.FindAnyObjectByType<ArenaNavMesh>();
        meshesPending = () => arena.MeshesPending;
        while (arena.IsGenerating || arena.Layout == null)
            yield return 0f;
        log.AppendLine($"сид {arena.Seed}, генерация {loadTimer.Elapsed.TotalSeconds:0.0} с, кадров {load.frames.Count}, рабочих потоков {JobsUtility.JobWorkerCount}");
        while (!navMesh.HasNavMesh)
        {
            if (loadTimer.Elapsed.TotalSeconds > LoadLimit)
                throw new InvalidOperationException("Загрузка не закончилась");
            yield return 0f;
        }
        log.AppendLine($"загрузка {loadTimer.Elapsed.TotalSeconds:0.0} с, связок NavMesh {navMesh.LinkCount}");

        player = CharacterHealth.All.First(c => !c.TryGetComponent<ShooterBot>(out var bot) || !bot.enabled);
        yield return 1f;
        Begin("рейдеры ходят и стреляют");
        yield return 5f;

        // Дальше только разрушения: рейдеры не должны менять карту и мешать сравнению
        foreach (var character in CharacterHealth.All.ToArray())
            if (character != player)
                character.gameObject.SetActive(false);
        Begin("покой");
        yield return 2f;

        Begin("очередь ScrapRifle");
        for (int i = 0; i < 30; i++)
        {
            arena.Explode(GroundPoint(i, 6f), 1.3f * arena.VoxelSize);
            yield return 0.1f;
        }
        yield return 1.5f;

        Begin("очередь CoralSiegeGun");
        for (int i = 0; i < 16; i++)
        {
            arena.Explode(GroundPoint(i + 40, 8f), 2.5f * arena.VoxelSize);
            yield return 0.19f;
        }
        yield return 1.5f;

        Begin("дробь PirateShotgun");
        for (int i = 0; i < 8; i++)
        {
            ShootPellets(i);
            yield return 0.3f;
        }
        yield return 1.5f;

        Begin("залп SunLauncher");
        for (int i = 0; i < 6; i++)
        {
            arena.Explode(GroundPoint(i + 80, 12f), 0.9f, debrisPower: 2f);
            yield return 0.55f;
        }
        yield return 1.5f;

        Begin("гранаты");
        var prefab = (Grenade)typeof(GrenadeThrower).GetField("grenadePrefab", Private).GetValue(player.GetComponent<GrenadeThrower>());
        for (int i = 0; i < 4; i++)
        {
            var grenade = Object.Instantiate(prefab, GroundPoint(i * 3 + 100, 14f) + Vector3.up * 0.1f, Quaternion.identity);
            grenade.Launch(player, Vector3.zero, Array.Empty<Collider>());
            typeof(Grenade).GetMethod("Explode", Private).Invoke(grenade, null);
            yield return 1.2f;
        }
        yield return 1f;

        Begin("падение деревьев");
        foreach (var trunk in Trunks(3))
        {
            arena.Explode(trunk, 3.2f * arena.VoxelSize);
            yield return 3.5f;
        }
        yield return 1f;
        // Дождаться хвоста очередей: сколько он держится, видно по времени
        var tail = Stopwatch.StartNew();
        while ((arena.MeshesPending || navMesh.IsBusy) && tail.Elapsed.TotalSeconds < 20)
            yield return 0f;
        log.AppendLine($"в конце: очереди пусты через {tail.Elapsed.TotalSeconds:0.0} с, меши ждут {arena.MeshesPending}, NavMesh занят {navMesh.IsBusy}, " +
                       $"треугольников {arena.TotalTriangles}, связок {navMesh.LinkCount}");
        // Сверка сама занимает секунды: в замер последней части она не идёт
        Begin("сверка");
        CheckMeshes();
        PrintWorks();
        // NavMesh, который пересобирался по областям после правок, тот же, что собранный заново целиком
        string patched = NavMeshHash();
        typeof(ArenaNavMesh).GetMethod("Arena_Generated", Private).Invoke(navMesh, null);
        while (!navMesh.HasNavMesh)
            yield return 0f;
        yield return 0.2f;
        string whole = NavMeshHash();
        log.AppendLine(patched == whole ? $"NavMesh сходится с полной сборкой: {whole}" : $"NAVMESH РАЗОШЁЛСЯ: {patched} и {whole}");
        finished = true;
    }

    // Порядок треугольников зависит от порядка сборки областей: хэш складывается из хэшей треугольников
    static string NavMeshHash()
    {
        var mesh = UnityEngine.AI.NavMesh.CalculateTriangulation();
        ulong sum = 0;
        double area = 0;
        for (int i = 0; i < mesh.indices.Length; i += 3)
        {
            Vector3 a = mesh.vertices[mesh.indices[i]], b = mesh.vertices[mesh.indices[i + 1]], c = mesh.vertices[mesh.indices[i + 2]];
            area += Vector3.Cross(b - a, c - a).magnitude * 0.5;
            ulong hash = 0;
            foreach (var v in new[] { a, b, c })
                hash += ((ulong)(uint)Mathf.RoundToInt(v.x * 100) * 73856093UL) ^ ((ulong)(uint)Mathf.RoundToInt(v.y * 100) * 19349663UL) ^ ((ulong)(uint)Mathf.RoundToInt(v.z * 100) * 83492791UL);
            sum += hash * hash;
        }
        return $"треугольников {mesh.indices.Length / 3}, площадь {area:0.0} м², связок {navMesh.LinkCount}, хэш {sum:X16}";
    }

    // Меши и коллайдеры после всех пачек те же, что при полной перестройке карты заново: ни одна правка не потеряна
    static void CheckMeshes()
    {
        var before = MeshHash();
        var mark = typeof(VoxelArena).GetMethod("MarkChunkDirty", Private, null, new[] { typeof(int) }, null);
        for (int i = 0; i < arena.ChunkTotal; i++)
            mark.Invoke(arena, new object[] { i });
        typeof(VoxelArena).GetMethod("RebuildDirtyChunks", Private).Invoke(arena, null);
        var after = MeshHash();
        log.AppendLine(before == after ? $"меши сходятся с полной перестройкой: {before}" : $"МЕШИ РАЗОШЛИСЬ: {before} и {after}");
    }

    static string MeshHash()
    {
        ulong hash = 1469598103934665603UL;
        int nodes = 0, colliders = 0;
        void Mix(Mesh mesh)
        {
            hash = (hash ^ (ulong)mesh.vertexCount) * 1099511628211UL;
            foreach (var v in mesh.vertices)
                hash = (hash ^ (ulong)(uint)((int)(v.x * 4) + (int)(v.y * 4) * 1024 + (int)(v.z * 4) * 1048576)) * 1099511628211UL;
        }
        foreach (Transform child in arena.transform)
        {
            if (child.TryGetComponent<VoxelFragment>(out _))
                continue;
            if (child.TryGetComponent<MeshRenderer>(out var renderer) && renderer.enabled)
            {
                nodes++;
                Mix(child.GetComponent<MeshFilter>().sharedMesh);
            }
            if (child.TryGetComponent<MeshCollider>(out var collider) && collider.enabled)
            {
                colliders++;
                Mix(collider.sharedMesh);
            }
        }
        return $"узлов {nodes}, коллайдеров {colliders}, хэш {hash:X16}";
    }

    static void PrintWorks()
    {
        foreach (var field in new[] { "priorityWorks", "otherWorks" })
            foreach (var work in (FrameWork[])typeof(FrameBudget).GetField(field, BindingFlags.Static | BindingFlags.NonPublic).GetValue(null))
                log.AppendLine($"работа {work.name} ({field}): самая долгая из последних пачек {work.LongestPackMs:0.0} мс");
    }

    // Точка земли вокруг игрока: у каждого номера своё место
    static Vector3 GroundPoint(int index, float distance)
    {
        float angle = index * 2.399963f;
        var at = player.transform.position + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * (distance + index % 5);
        var voxel = (int3)math.floor(arena.WorldToVoxel(at));
        return arena.ColumnTop(math.clamp(voxel.x, 1, arena.Dims.x - 2), math.clamp(voxel.z, 1, arena.Dims.z - 2));
    }

    static void ShootPellets(int index)
    {
        var hits = new List<(RaycastHit hit, float radius)>();
        for (int p = 0; p < 6; p++)
        {
            var target = GroundPoint(index + 60, 5f) + new Vector3((p % 3 - 1) * 0.3f, 0f, (p / 3) * 0.3f);
            if (Physics.Raycast(target + Vector3.up * 6f, Vector3.down, out var hit, 30f, 1, QueryTriggerInteraction.Ignore) &&
                hit.collider.GetComponentInParent<VoxelArenaShootable>() != null && hit.rigidbody == null)
                hits.Add((hit, 2.2f));
        }
        if (hits.Count > 0)
            typeof(VoxelArenaShootable).GetMethod("OnPelletHits", Private).Invoke(arena.GetComponent<VoxelArenaShootable>(),
                new object[] { hits, Vector3.down, player, 0f });
    }

    // Ближние к игроку деревья, но не вплотную: точка ствола чуть выше земли
    static List<Vector3> Trunks(int count)
    {
        var found = new List<Vector3>();
        int k = arena.CellVoxels;
        foreach (var cell in arena.Layout.trees.AsArray().ToArray())
        {
            for (int dx = -k; dx <= 2 * k; dx++)
                for (int dz = -k; dz <= 2 * k; dz++)
                {
                    int x = cell.x * k + dx, z = cell.y * k + dz, y = arena.GroundY(math.clamp(x, 0, arena.Dims.x - 1), math.clamp(z, 0, arena.Dims.z - 1)) + 3;
                    if (arena.GetBlock(new int3(x, y, z)) != VoxelBlocks.Wood)
                        continue;
                    found.Add(arena.VoxelToWorld(new float3(x + 0.5f, y + 0.5f, z + 0.5f)));
                    dx = dz = 100;
                }
        }
        var origin = player.transform.position;
        return found.Where(p => Vector3.Distance(p, origin) > 9f).OrderBy(p => Vector3.Distance(p, origin)).Take(count).ToList();
    }

    // ---------- Кадр ----------

    static void OnFrameStart()
    {
        startTicks = Stopwatch.GetTimestamp();
        if (seeded || !Application.isPlaying)
            return;
        var fresh = Object.FindAnyObjectByType<VoxelArena>();
        if (fresh == null || fresh.Layout != null || fresh.IsGenerating)
            return;
        fresh.Seed = 1;
        seeded = true;
    }

    static void OnStep()
    {
        beforeUpdateMs = Since(startTicks);
        if (scenario == null || Time.realtimeSinceStartup < resumeAt)
            return;
        try
        {
            if (scenario.MoveNext())
            {
                resumeAt = Time.realtimeSinceStartup + scenario.Current;
                return;
            }
        }
        catch (Exception error)
        {
            exceptions++;
            log.AppendLine(error.ToString());
        }
        Report();
        Stop();
    }

    static void OnFrameEnd()
    {
        if (scenario == null || phases.Count == 0)
            return;
        var phase = phases[^1];
        double ms = Since(startTicks);
        phase.frames.Add(ms);
        // Чей кадр: Update, физика и анимация, отрисовка вместе с работами, сами работы бюджета, сборка мусора
        int collections = GC.CollectionCount(0);
        phase.notes.Add($"{ms:0.0} мс (Update с {beforeUpdateMs:0.0} по {afterUpdateMs:0.0}, отрисовка с {beforeRenderMs:0.0}, работы {(double)WorkMs.GetValue(null):0.0}, сборок мусора {collections - lastCollections})");
        lastCollections = collections;
        if (meshesPending != null && meshesPending())
            phase.pendingFrames++;
        if (deep)
            phase.profilerFrames.Add(ProfilerDriver.lastFrameIndex + 1);
    }

    static void Report()
    {
        foreach (var phase in phases)
        {
            // Первый кадр части ещё принадлежит прошлой, а у загрузки прошлой нет: в нём начинается генерация
            var sorted = phase.frames.Skip(phase == phases[0] ? 0 : 1).OrderBy(x => x).ToList();
            if (sorted.Count == 0)
                continue;
            log.AppendLine($"{phase.name}: кадров {sorted.Count}, медиана {sorted[sorted.Count / 2]:0.0} мс, 95% {sorted[(int)(sorted.Count * 0.95)]:0.0}, " +
                           $"99% {sorted[(int)(sorted.Count * 0.99)]:0.0}, худшие {string.Join(" ", sorted.AsEnumerable().Reverse().Take(6).Select(x => x.ToString("0.0")))}; " +
                           $"дольше 20 мс: {sorted.Count(x => x > 20)}, дольше 33: {sorted.Count(x => x > 33.4)}, дольше 50: {sorted.Count(x => x > 50)}; " +
                           $"кадров с чанками в очереди {phase.pendingFrames}");
        }
        foreach (var phase in phases)
            foreach (int i in Enumerable.Range(0, phase.frames.Count).Where(i => phase.frames[i] > 30 && phase.name != "сверка" && (i > 0 || phase == phases[0]))
                         .OrderByDescending(i => phase.frames[i]).Take(4))
                log.AppendLine($"долгий кадр, {phase.name} №{i}: {phase.notes[i]}");
        if (deep)
            foreach (var phase in phases)
                PrintPhase(phase);
    }

    // ---------- Профайлер ----------

    // Разбор одного кадра профайлером идёт десятки мс: читаются только самые долгие кадры части и ровная выборка
    static void PrintPhase(Phase phase)
    {
        var kept = Enumerable.Range(1, Math.Max(0, phase.frames.Count - 1))
            .Where(i => phase.profilerFrames[i] >= ProfilerDriver.firstFrameIndex && phase.profilerFrames[i] <= ProfilerDriver.lastFrameIndex).ToList();
        PrintScripts(phase, kept);
        log.AppendLine($"--- {phase.name}: самые долгие кадры профайлера");
        foreach (int i in kept.OrderByDescending(i => phase.frames[i]).Take(phase.name == "загрузка" ? 8 : 2))
        {
            using var view = View(phase.profilerFrames[i]);
            if (!view.valid)
                continue;
            log.AppendLine($"кадр {phase.profilerFrames[i]}: {phase.frames[i]:0.0} мс");
            int loop = Find(view, view.GetRootItemID(), "PlayerLoop", 3);
            if (loop >= 0)
                Print(view, loop, 1);
        }
    }

    // Методы скриптов и метки движка по выборке кадров: среднее за кадр, худшее и память на кадр
    static void PrintScripts(Phase phase, List<int> kept)
    {
        var total = new Dictionary<string, (double sum, double max, double gc)>();
        int frames = 0;
        foreach (int i in kept.Where((_, at) => at % Math.Max(1, kept.Count / 24) == 0))
        {
            int frame = phase.profilerFrames[i];
            using var view = View(frame);
            if (!view.valid)
                continue;
            frames++;
            Collect(view, view.GetRootItemID(), 0);
        }
        log.AppendLine($"=== {phase.name}: {frames} кадров, методы по среднему времени кадра");
        foreach (var (name, v) in total.Where(p => p.Value.sum / Math.Max(1, frames) > 0.08 || p.Value.max > 3).OrderByDescending(p => p.Value.sum).Take(28))
            log.AppendLine($"  {name}: среднее {v.sum / frames:0.00} мс, худшее {v.max:0.0} мс, память {v.gc / frames / 1024:0.0} КБ");

        void Collect(HierarchyFrameDataView view, int id, int depth)
        {
            var children = new List<int>();
            view.GetItemChildren(id, children);
            foreach (var child in children)
            {
                string name = view.GetItemName(child);
                bool script = name.Contains("Assembly-CSharp") || name.Contains("StarterAssets") || name.StartsWith("FrameWork.");
                if (script || name.StartsWith("NavMesh") || name is "Physics.Simulate" or "ParticleSystem.Update" or "GC.Collect" or "SoundManager.LoadFMODSound" or "Animators.Update")
                {
                    double ms = view.GetItemColumnDataAsFloat(child, HierarchyFrameDataView.columnTotalTime);
                    total.TryGetValue(name, out var v);
                    total[name] = (v.sum + ms, Math.Max(v.max, ms), v.gc + view.GetItemColumnDataAsFloat(child, HierarchyFrameDataView.columnGcMemory));
                }
                if (depth < 7)
                    Collect(view, child, depth + 1);
            }
        }
    }

    static HierarchyFrameDataView View(int frame) => ProfilerDriver.GetHierarchyFrameDataView(frame, 0,
        HierarchyFrameDataView.ViewModes.MergeSamplesWithTheSameName, HierarchyFrameDataView.columnTotalTime, false);

    static int Find(HierarchyFrameDataView view, int id, string name, int depth)
    {
        if (view.GetItemName(id) == name)
            return id;
        if (depth == 0)
            return -1;
        var children = new List<int>();
        view.GetItemChildren(id, children);
        foreach (var child in children)
        {
            int found = Find(view, child, name, depth - 1);
            if (found >= 0)
                return found;
        }
        return -1;
    }

    static void Print(HierarchyFrameDataView view, int id, int depth)
    {
        log.AppendLine($"{new string(' ', depth * 2)}{view.GetItemName(id)} {view.GetItemColumnDataAsFloat(id, HierarchyFrameDataView.columnTotalTime):0.0} мс");
        if (depth > 9)
            return;
        var children = new List<int>();
        view.GetItemChildren(id, children);
        foreach (var child in children)
            if (view.GetItemColumnDataAsFloat(child, HierarchyFrameDataView.columnTotalTime) >= 1.5f)
                Print(view, child, depth + 1);
    }

    // ---------- Вставки в цикл Unity ----------

    static void AddHooks()
    {
        RemoveHooks();
        var loop = PlayerLoop.GetCurrentPlayerLoop();
        Insert(loop, typeof(Initialization), null, typeof(FrameStart), OnFrameStart);
        Insert(loop, typeof(Update), null, typeof(Step), OnStep);
        Insert(loop, typeof(Update), typeof(Update.ScriptRunBehaviourUpdate), typeof(UpdateEnd), () => afterUpdateMs = Since(startTicks));
        Insert(loop, typeof(PostLateUpdate), null, typeof(RenderStart), () => beforeRenderMs = Since(startTicks));
        // Работы FrameBudget идут сразу после отрисовки: конец кадра — после них, перед показом кадра на экране
        Insert(loop, typeof(PostLateUpdate), LastRenderSystem(loop), typeof(FrameEnd), OnFrameEnd);
        PlayerLoop.SetPlayerLoop(loop);
    }

    static Type LastRenderSystem(PlayerLoopSystem loop)
    {
        var systems = loop.subSystemList.First(s => s.type == typeof(PostLateUpdate)).subSystemList;
        int at = Array.FindIndex(systems, s => s.type == typeof(PostLateUpdate.FinishFrameRendering));
        return at + 1 < systems.Length && systems[at + 1].type.Name == "RenderEndHook" ? systems[at + 1].type : systems[at].type;
    }

    static void Insert(PlayerLoopSystem loop, Type phase, Type after, Type hook, PlayerLoopSystem.UpdateFunction call)
    {
        int p = Array.FindIndex(loop.subSystemList, s => s.type == phase);
        var systems = loop.subSystemList[p].subSystemList.ToList();
        systems.Insert(after == null ? 0 : systems.FindIndex(s => s.type == after) + 1, new PlayerLoopSystem { type = hook, updateDelegate = call });
        loop.subSystemList[p].subSystemList = systems.ToArray();
    }

    static void RemoveHooks()
    {
        var loop = PlayerLoop.GetCurrentPlayerLoop();
        for (int i = 0; i < loop.subSystemList.Length; i++)
            if (loop.subSystemList[i].subSystemList != null)
                loop.subSystemList[i].subSystemList = loop.subSystemList[i].subSystemList
                    .Where(s => s.type == null || s.type.DeclaringType?.Name != nameof(ProbeFrameBudget)).ToArray();
        PlayerLoop.SetPlayerLoop(loop);
    }
}
