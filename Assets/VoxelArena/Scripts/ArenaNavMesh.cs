using System.Collections.Generic;
using System.Diagnostics;
using Unity.Collections;
using Unity.Jobs;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// NavMesh арены по областям, как в Blocks World (NPCNavigationSystem): у каждой области в regionChunks × regionChunks
/// столбцов чанков своя NavMeshData. Изменённый чанк пересобирает только свою область и соседние, чьи края он задевает.
/// Одна NavMeshData на всю арену так не может: UpdateNavMeshDataAsync перед сборкой сверяет контрольные суммы всех
/// источников в своей коробке (на арене 800×800 вокселей ~300 мс рабочих потоков, физика кадра ждёт их), а с коробкой
/// меньше арены выкидывает плитки за коробкой.
/// Соседние NavMeshData Unity не соединяет. Поэтому на каждом шве между областями стоят связки (NavMesh.AddLink):
/// пол столбца по одну сторону шва и пол столбца по другую на той же высоте или на уступ агента выше/ниже
/// (agentClimb, тот же, что у Recast внутри области). Связки соседних столбцов с одинаковыми высотами склеены в одну широкую.
/// Источники области - меши формы своих чанков и чанков на один вокруг: по ним Recast видит геометрию за краем
/// области, и NavMesh доходит до шва без отступа на радиус агента.
/// Работу ведёт FrameBudget (Pack): одна пачка — запуск сборки одной области или связки одного шва.
/// После генерации запускаются сборки всех областей, потом ставятся связки всех швов.
/// Дальше изменённые области встают в очередь и собираются по одной: сборка области стоит единицы миллисекунд.
/// С включённым vehicles — два NavMesh из одних источников: пехота (тип агента из настроек) и техника (свой тип с большим радиусом,
/// создаётся в коде). У каждого свои связки.
/// Упавшие деревья и куски построек в источники не входят: улёгшийся обломок вырезает себя из готового NavMesh
/// (FragmentCuts), по одному за кадр.
/// У каждого чанка два источника: суша (ходить можно) и вода (Not Walkable) -
/// непроходимая поверхность воды закрывает и дно под ней.
/// </summary>
[RequireComponent(typeof(VoxelArena))]
public class ArenaNavMesh : MonoBehaviour
{
    [SerializeField] int agentTypeID = 0;
    [Tooltip("Сколько клеток навмеша приходится на один воксель по ширине")]
    [SerializeField] int navCellsPerVoxel = 3;
    [Tooltip("Высота уступа, на который персонаж заходит шагом, в вокселях. NavMesh берёт и выше, до Step Height типа агента: там бот прыгает")]
    [SerializeField] float stepHeightInVoxels = 1.05f;
    [Tooltip("Во сколько раз дороже обычной связка шва с уступом выше шага: прыжок медленный и ненадёжный, короткий обход лучше")]
    [SerializeField, Min(1f)] float jumpLinkCost = 6f;
    [Tooltip("Сторона области NavMesh в чанках. Область меньше - пересборка дешевле, но больше швов и связок")]
    [SerializeField, Min(1)] int regionChunks = 2;

    [Tooltip("Обломок не выше этого над землёй бот перепрыгивает, м. Под остальными в NavMesh вырезается дыра, и бот обходит")]
    [SerializeField] float jumpOverHeight = 1f;

    [Tooltip("Строить второй NavMesh для техники. Каждая область собирается тогда дважды, а в шутере техники нет")]
    [SerializeField] bool vehicles;
    [Tooltip("Радиус агента техники, м (танк ~2 м шириной): технике — свой NavMesh, без узких мест")]
    [SerializeField] float vehicleRadius = 1.1f;
    [Tooltip("Высота агента техники, м")]
    [SerializeField] float vehicleHeight = 1.8f;

    VoxelArena arena;

    /// <summary>Тип агента: пехота (и строители) или техника</summary>
    class Layer
    {
        public NavMeshBuildSettings settings;
        /// <summary>Тип агента создан этим компонентом (NavMesh.CreateSettings) — удалить при выходе</summary>
        public bool created;
        /// <summary>Сколько вокселей воздуха нужно над полом, чтобы агент прошёл: по ним ставятся связки</summary>
        public int clearance;
        /// <summary>Уступ агента (agentClimb) в целых вокселях: шов проходим там же, где и середина области</summary>
        public int climb;
        /// <summary>Через сколько столбцов от шва стоят концы связки: Recast срезает NavMesh области на радиус
        /// агента от края её коробки, конец связки должен лечь за этот срез</summary>
        public int reach;
    }

    // [0] — пехота, [1] — техника, если включена (vehicles)
    Layer[] layers;
    int vehicleAgentTypeID;

    /// <summary>Область: по NavMeshData на тип агента. queued - стоит в очереди пересборки</summary>
    class Region
    {
        public NavMeshData[] data;
        public NavMeshDataInstance[] instances;
        public bool queued;
    }

    Region[] regions;
    int regionsX, regionsZ;
    int chunksX, chunksY, chunksZ;
    const int NotWalkableArea = 1;

    // Меши формы суши и воды каждого чанка (null - пусто) и матрица чанка: из них собираются источники областей
    Mesh[] landMeshes;
    Mesh[] waterMeshes;
    Matrix4x4[] chunkMatrices;

    // Изменённые области: собираются по одной, следующая - когда закончилась предыдущая
    readonly Queue<int> regionQueue = new();
    /// <summary>Сборка одной области: источники у типов агентов общие</summary>
    sealed class RegionBuild
    {
        public int region;
        public Bounds bounds;
        public readonly List<NavMeshBuildSource> sources = new();
        // Сколько типов агентов ещё не собрано
        public int left;
    }

    // Идущие сборки: после генерации их много сразу, потом одна область
    readonly List<(AsyncOperation operation, RegionBuild build)> running = new();
    // Законченные сборки: их списки источников берут следующие
    readonly Stack<RegionBuild> freeBuilds = new();
    // Швы, которым нужны новые связки: шов * число типов агентов + тип. Набор — чтобы шов не вставал в очередь дважды
    readonly Queue<int> seamQueue = new();
    readonly HashSet<int> seamQueued = new();
    // Обломки, которые улеглись, сдвинулись или исчезли: их дыры ждут очереди. Набор — чтобы обломок не вставал дважды.
    // Кадр последней дыры: Unity вырежет её к следующему
    readonly Queue<VoxelFragment> cutQueue = new();
    readonly HashSet<VoxelFragment> cutQueued = new();
    FragmentCuts cuts;
    int cutFrame = -1;
    FrameWork work;

    // Сборка после генерации: все области, потом связки всех швов
    bool fullBuild;
    // Следующая область полной сборки, сборок в ней (области × типы агентов) и швов: по ним считается FullBuildProgress
    int fullNextRegion, fullStarted, fullBuildTotal, fullSeams;
    double fullSeamsMs;

    /// <summary>Связка на шве: где стоит, повёрнута ли вдоль X, перепад высот и ширина. По ним сверяются старые
    /// связки шва с новыми: одинаковые остаются на месте, вызовов навигации у них нет</summary>
    struct SeamLink
    {
        public Vector3 position;
        public bool crossX;
        public float rise;
        public float width;
        /// <summary>На пути через шов есть уступ выше шага персонажа: бот берёт его прыжком</summary>
        public bool jump;
        public NavMeshLinkInstance instance;

        public bool SameAs(SeamLink other) =>
            position == other.position && crossX == other.crossX && rise == other.rise && width == other.width &&
            jump == other.jump;
    }

    // Связки швов по типу агента: ключ - шов (область * 2 + 0 левый шов / 1 задний)
    Dictionary<int, List<SeamLink>>[] seamLinks;
    readonly List<SeamLink> desiredLinks = new();
    // Полосы одного шва от SeamLinksJob
    NativeList<SeamLinksJob.Run> seamRuns;
    // Кадр, в котором уже проверено, какие сборки закончились: до следующего кадра новых не будет
    int collectedFrame = -1;
    // Правка ближе стольких вокселей к краю области меняет NavMesh и соседней
    int regionBorder;
    // Обломок ближе стольких вокселей к шву мешает его связкам: до конца связки и ещё радиус агента
    float seamReach;

    static readonly Unity.Profiling.ProfilerMarker StartMarker = new("ArenaNavMesh.StartUpdate");
    static readonly Unity.Profiling.ProfilerMarker LinksMarker = new("ArenaNavMesh.UpdateSeams");

    readonly Stopwatch timer = new();
    readonly Stopwatch fullTimer = new();
    readonly Stopwatch seamTimer = new();
    int startFrame;
    // Доля полной сборки на связки швов
    const float SeamsShare = 0.1f;

    /// <summary>NavMesh собран для всех типов агентов</summary>
    public bool HasNavMesh { get; private set; }
    /// <summary>Растёт, когда NavMesh где-то изменился: пути, посчитанные раньше, могли устареть</summary>
    public int Version { get; private set; }
    public bool IsBusy => running.Count > 0 || regionQueue.Count > 0 || seamQueue.Count > 0 ||
                          cutQueue.Count > 0 || cutFrame >= 0;

    /// <summary>
    /// Готовность сборки всей арены после генерации, от 0 до 1: собранные области с долей идущих, потом связки швов
    /// </summary>
    public float FullBuildProgress
    {
        get
        {
            if (HasNavMesh)
                return 1f;
            if (!fullBuild || !fullTimer.IsRunning)
                return 0f;
            float done = fullStarted - running.Count;
            foreach (var (operation, _) in running)
                done += operation.progress;
            float seams = fullSeams > 0 ? 1f - (float)seamQueue.Count / fullSeams : 0f;
            return done / fullBuildTotal * (1f - SeamsShare) + seams * SeamsShare;
        }
    }
    /// <summary>Последняя сборка одной области (оба типа агента)</summary>
    public double LastBuildMs { get; private set; }
    public int LastBuildFrames { get; private set; }
    /// <summary>Сборка всей арены после генерации, со связками</summary>
    public double FullBuildMs { get; private set; }
    public int QueuedRegions => regionQueue.Count;
    public int LinkCount { get; private set; }
    /// <summary>Сколько коробок обломков вырезано из NavMesh</summary>
    public int CutCount => cuts?.Count ?? 0;
    public double LastSeamsMs { get; private set; }
    public int TileSize => layers != null ? layers[0].settings.tileSize : 0;
    public int AgentTypeID => agentTypeID;
    /// <summary>Тип агента техники (создаётся при первой сборке; HasNavMesh — собран и его NavMesh). Идентификаторы
    /// типов агентов в Unity бывают и отрицательными, «нет типа» по знаку не определить</summary>
    public int VehicleAgentTypeID => vehicleAgentTypeID;

    void Awake()
    {
        arena = GetComponent<VoxelArena>();
        work = new FrameWork("ArenaNavMesh.Pack", Pack);
        seamRuns = new NativeList<SeamLinksJob.Run>(64, Allocator.Persistent);
        arena.ChunkMeshChanged += Chunk_MeshChanged;
        arena.GenerationStarted += Arena_GenerationStarted;
        arena.Generated += Arena_Generated;
        arena.FragmentRestChanged += Fragment_RestChanged;
    }

    void OnEnable() => FrameBudget.Add(work, false);

    void OnDisable() => FrameBudget.Remove(work);

    void OnDestroy()
    {
        arena.ChunkMeshChanged -= Chunk_MeshChanged;
        arena.GenerationStarted -= Arena_GenerationStarted;
        arena.Generated -= Arena_Generated;
        arena.FragmentRestChanged -= Fragment_RestChanged;
        seamRuns.Dispose();
        cuts?.Dispose();

        if (layers == null)
            return;
        foreach (var region in regions)
            foreach (var instance in region.instances)
                instance.Remove();
        foreach (var layerLinks in seamLinks)
            foreach (var links in layerLinks.Values)
                foreach (var link in links)
                    NavMesh.RemoveLink(link.instance);
        foreach (var layer in layers)
            if (layer.created)
                NavMesh.RemoveSettings(layer.settings.agentTypeID);
    }

    // Ленивая инициализация: первые события приходят из VoxelArena.Start,
    // к этому моменту размеры арены уже известны
    void Init()
    {
        var infantry = NavMesh.GetSettingsByID(agentTypeID);
        Configure(ref infantry);

        if (vehicles)
        {
            // Тип агента техники создаётся в коде — в настройках проекта его заводить не нужно
            var vehicle = NavMesh.CreateSettings();
            vehicle.agentRadius = vehicleRadius;
            vehicle.agentHeight = vehicleHeight;
            vehicle.agentSlope = infantry.agentSlope;
            Configure(ref vehicle);
            vehicleAgentTypeID = vehicle.agentTypeID;
            layers = new[] { CreateLayer(infantry, false), CreateLayer(vehicle, true) };
        }
        else
        {
            layers = new[] { CreateLayer(infantry, false) };
        }

        cuts = new FragmentCuts(arena, infantry.agentHeight, jumpOverHeight);

        // Плитка читает кайму вокруг себя: радиус агента и ещё 3 клетки NavMesh. Воксель сверху — запас
        float radius = 0f;
        foreach (var layer in layers)
        {
            radius = Mathf.Max(radius, layer.settings.agentRadius);
            seamReach = Mathf.Max(seamReach, layer.reach + 1 + layer.settings.agentRadius / arena.VoxelSize);
        }
        regionBorder = Mathf.CeilToInt(radius / arena.VoxelSize) + Mathf.CeilToInt(3f / navCellsPerVoxel) + 1;

        var dims = arena.Dims;
        chunksX = dims.x / VoxelArena.ChunkSize;
        chunksY = dims.y / VoxelArena.ChunkSize;
        chunksZ = dims.z / VoxelArena.ChunkSize;
        landMeshes = new Mesh[arena.ChunkTotal];
        waterMeshes = new Mesh[arena.ChunkTotal];
        chunkMatrices = new Matrix4x4[arena.ChunkTotal];

        regionsX = (chunksX + regionChunks - 1) / regionChunks;
        regionsZ = (chunksZ + regionChunks - 1) / regionChunks;
        regions = new Region[regionsX * regionsZ];
        for (int i = 0; i < regions.Length; i++)
        {
            var region = new Region
            {
                data = new NavMeshData[layers.Length],
                instances = new NavMeshDataInstance[layers.Length],
            };
            for (int l = 0; l < layers.Length; l++)
            {
                // Начало у всех областей одно - угол арены: сетка плиток у них общая и совпадает с сеткой чанков
                region.data[l] = new NavMeshData(layers[l].settings.agentTypeID) { position = transform.position };
                region.instances[l] = NavMesh.AddNavMeshData(region.data[l]);
            }
            regions[i] = region;
        }

        seamLinks = new Dictionary<int, List<SeamLink>>[layers.Length];
        for (int l = 0; l < layers.Length; l++)
            seamLinks[l] = new Dictionary<int, List<SeamLink>>();
    }

    void Configure(ref NavMeshBuildSettings settings)
    {
        settings.overrideVoxelSize = true;
        settings.voxelSize = arena.VoxelSize / navCellsPerVoxel;

        // Плитка размером с чанк: края областей совпадают с краями плиток
        settings.overrideTileSize = true;
        settings.tileSize = VoxelArena.ChunkSize * navCellsPerVoxel;

        settings.agentClimb = Mathf.Max(settings.agentClimb, arena.VoxelSize * stepHeightInVoxels);
    }

    Layer CreateLayer(NavMeshBuildSettings settings, bool created) => new()
    {
        settings = settings,
        created = created,
        clearance = Mathf.CeilToInt(settings.agentHeight / arena.VoxelSize - 0.01f),
        climb = Mathf.FloorToInt(settings.agentClimb / arena.VoxelSize + 0.01f),
        reach = Mathf.CeilToInt((settings.agentRadius + 0.1f) / arena.VoxelSize),
    };

    void Chunk_MeshChanged(int chunk, Mesh land, Mesh water, Matrix4x4 localToWorld)
    {
        if (layers == null)
            Init();

        landMeshes[chunk] = land;
        waterMeshes[chunk] = water;
        chunkMatrices[chunk] = localToWorld;

        // Пока идёт сборка после генерации, её всё равно соберут целиком
        if (fullBuild || !HasNavMesh)
            return;

        // Области, до которых достаёт правка: своя, а соседняя — только если правка у самого её края
        var (min, max) = arena.ChangedVoxels(chunk);
        int side = regionChunks * VoxelArena.ChunkSize;
        for (int rz = Mathf.Max(0, min.z - regionBorder) / side; rz <= Mathf.Min(regionsZ - 1, (max.z + regionBorder) / side); rz++)
            for (int rx = Mathf.Max(0, min.x - regionBorder) / side; rx <= Mathf.Min(regionsX - 1, (max.x + regionBorder) / side); rx++)
                Enqueue(rz * regionsX + rx);
    }

    void Fragment_RestChanged(VoxelFragment fragment, bool _)
    {
        // Взрыв сдвигает сразу много обломков: и старые дыры снимаются по одной за кадр, а не все здесь
        if (cutQueued.Add(fragment))
            cutQueue.Enqueue(fragment);
    }

    // changed — в вокселях от угла арены
    void CutsChanged(Bounds changed)
    {
        cutFrame = Time.frameCount;
        // Во время полной сборки все швы и так встанут в очередь
        if (fullBuild || !HasNavMesh)
            return;
        // Швы, до связок которых достаёт обломок
        float side = regionChunks * VoxelArena.ChunkSize;
        changed.Expand(2f * seamReach);
        var min = changed.min / side;
        var max = changed.max / side;
        for (int rz = Mathf.Max(0, Mathf.FloorToInt(min.z)); rz <= Mathf.Min(regionsZ - 1, Mathf.FloorToInt(max.z)); rz++)
            for (int rx = Mathf.Max(0, Mathf.FloorToInt(min.x)); rx <= Mathf.Min(regionsX - 1, Mathf.FloorToInt(max.x)); rx++)
            {
                if (rx >= min.x)
                    QueueSeam((rz * regionsX + rx) * 2);
                if (rz >= min.z)
                    QueueSeam((rz * regionsX + rx) * 2 + 1);
            }
    }

    void Enqueue(int region)
    {
        if (regions[region].queued)
            return;
        regions[region].queued = true;
        regionQueue.Enqueue(region);
    }

    // Генерация пошла: NavMesh старой карты больше не годится, очередь её областей не нужна. Пока генерация идёт,
    // Pack ничего не собирает: связки швов читают воксели, которые сейчас пишут джобы генерации
    void Arena_GenerationStarted()
    {
        HasNavMesh = false;
        ClearQueues();
        if (regions == null)
            return;
        foreach (var region in regions)
            region.queued = false;
    }

    // Новая карта: все области разом, а очередь с прошлой карты не нужна
    void Arena_Generated()
    {
        if (layers == null)
            Init();

        HasNavMesh = false;
        fullBuild = true;
        // Полная сборка прошлой карты могла не закончиться: её сборки доходят, а эта начнётся заново
        fullTimer.Reset();
        ClearQueues();
        foreach (var region in regions)
            region.queued = false;
    }

    void ClearQueues()
    {
        regionQueue.Clear();
        seamQueue.Clear();
        seamQueued.Clear();
    }

    // Одна пачка FrameBudget. false — делать нечего или сборки ещё идут
    bool Pack()
    {
        if (layers == null || arena.IsGenerating)
            return false;

        if (collectedFrame != Time.frameCount)
        {
            collectedFrame = Time.frameCount;
            CollectFinished();
        }
        // Дыра прошлого кадра уже вырезана: пути через неё устарели
        if (cutFrame >= 0 && cutFrame < Time.frameCount)
        {
            cutFrame = -1;
            Version++;
        }
        // Режет сам Unity, вне пачки, поэтому не больше одного обломка за кадр и не вместе с вставкой собранной области.
        // Пока NavMesh новой карты не готов, ждать незачем: дыры прошлой снимаются до связок швов
        if (cutQueue.Count > 0 && running.Count == 0 && (cutFrame < 0 || !HasNavMesh))
        {
            var fragment = cutQueue.Dequeue();
            cutQueued.Remove(fragment);
            if (cuts.Refresh(fragment, out var changed))
                CutsChanged(changed);
            return true;
        }
        if (seamQueue.Count > 0)
        {
            int item = seamQueue.Dequeue();
            seamQueued.Remove(item);
            seamTimer.Restart();
            using (LinksMarker.Auto())
                UpdateSeam(item % layers.Length, item / layers.Length);
            double ms = seamTimer.Elapsed.TotalMilliseconds;
            LastSeamsMs += ms;
            fullSeamsMs += ms;
            // Пути, посчитанные до новых связок, могли идти в обход
            if (seamQueue.Count == 0)
                Version++;
            return true;
        }
        if (fullBuild)
            return FullBuildPack();
        // Воронка строится по чанкам несколько кадров: область, начатая раньше, собралась бы дважды
        if (running.Count > 0 || regionQueue.Count == 0 || arena.MeshRebuildActive)
            return false;

        int next = regionQueue.Dequeue();
        regions[next].queued = false;
        timer.Restart();
        startFrame = Time.frameCount;
        StartRegion(next);
        return true;
    }

    void CollectFinished()
    {
        for (int i = running.Count - 1; i >= 0; i--)
        {
            var (operation, build) = running[i];
            if (!operation.isDone)
                continue;
            running.RemoveAt(i);
            if (--build.left > 0)
                continue;
            freeBuilds.Push(build);
            // Область пересобрана целиком (все типы агентов) - её швы заново. Полная сборка ставит все швы сама
            if (fullBuild)
                continue;
            Version++;
            LastBuildMs = timer.Elapsed.TotalMilliseconds;
            LastBuildFrames = Time.frameCount - startFrame;
            LastSeamsMs = 0;
            QueueRegionSeams(build.region);
        }
    }

    // Пачка полной сборки: запуск следующей области, потом очередь всех швов, потом NavMesh готов
    bool FullBuildPack()
    {
        if (!fullTimer.IsRunning)
        {
            // Сборки прошлой карты доходят
            if (running.Count > 0)
                return false;
            fullTimer.Restart();
            fullBuildTotal = regions.Length * layers.Length;
            fullNextRegion = fullStarted = fullSeams = 0;
        }
        if (fullNextRegion < regions.Length)
        {
            StartRegion(fullNextRegion++);
            return true;
        }
        if (running.Count > 0)
            return false;
        if (fullSeams == 0)
        {
            for (int seam = 0; seam < regions.Length * 2; seam++)
                QueueSeam(seam);
            fullSeams = seamQueue.Count;
            fullSeamsMs = 0;
            return true;
        }

        fullBuild = false;
        HasNavMesh = true;
        Version++;
        fullTimer.Stop();
        FullBuildMs = fullTimer.Elapsed.TotalMilliseconds;
        UnityEngine.Debug.Log($"[Arena] NavMesh: областей {regions.Length} по {regionChunks}×{regionChunks} чанка, " +
                              $"сборка всех {FullBuildMs:0} мс, из них связки швов {fullSeamsMs:0} мс, связок {LinkCount}");
        return true;
    }

    // Сборка области для всех типов агентов в одной пачке: между пачками выстрел мог бы опустошить меш из источников.
    // Коробка - столбцы чанков области по всей высоте, чуть внутрь от краёв:
    // коробка, коснувшаяся соседней плитки, собрала бы и её
    void StartRegion(int index)
    {
        using var marker = StartMarker.Auto();

        var build = freeBuilds.Count > 0 ? freeBuilds.Pop() : new RegionBuild();
        build.region = index;
        build.left = layers.Length;
        int rx = index % regionsX, rz = index / regionsX;
        int x0 = rx * regionChunks, z0 = rz * regionChunks;
        int x1 = Mathf.Min(chunksX, x0 + regionChunks), z1 = Mathf.Min(chunksZ, z0 + regionChunks);
        float chunkWorld = VoxelArena.ChunkSize * arena.VoxelSize;
        const float gap = 0.01f;
        build.bounds.SetMinMax(new Vector3(x0 * chunkWorld + gap, -4f, z0 * chunkWorld + gap),
                         new Vector3(x1 * chunkWorld - gap, chunksY * chunkWorld + 4f, z1 * chunkWorld - gap));

        // Источники: чанки области и на один вокруг, в одном порядке от сборки к сборке (UpdateNavMeshDataAsync
        // сверяет источники по порядку)
        var sources = build.sources;
        sources.Clear();
        for (int cy = 0; cy < chunksY; cy++)
            for (int cz = Mathf.Max(0, z0 - 1); cz < Mathf.Min(chunksZ, z1 + 1); cz++)
                for (int cx = Mathf.Max(0, x0 - 1); cx < Mathf.Min(chunksX, x1 + 1); cx++)
                {
                    int chunk = (cy * chunksZ + cz) * chunksX + cx;
                    if (landMeshes[chunk] != null)
                        sources.Add(Source(landMeshes[chunk], chunkMatrices[chunk], 0));
                    // Мелководье архипелага проходимо: по дну ходят и боты
                    if (waterMeshes[chunk] != null && !arena.Layout.wadeableWater)
                        sources.Add(Source(waterMeshes[chunk], chunkMatrices[chunk], NotWalkableArea));
                }

        for (int l = 0; l < layers.Length; l++)
            running.Add((NavMeshBuilder.UpdateNavMeshDataAsync(regions[index].data[l], layers[l].settings, sources, build.bounds), build));
        if (fullBuild)
            fullStarted += layers.Length;
    }

    static NavMeshBuildSource Source(Mesh mesh, Matrix4x4 localToWorld, int area) => new()
    {
        shape = NavMeshBuildSourceShape.Mesh,
        sourceObject = mesh,
        transform = localToWorld,
        area = area,
    };

    // Четыре шва области: свои левый и задний, правый и передний - это левый и задний соседей
    void QueueRegionSeams(int region)
    {
        int rx = region % regionsX, rz = region / regionsX;
        QueueSeam(region * 2);
        QueueSeam(region * 2 + 1);
        if (rx + 1 < regionsX)
            QueueSeam((region + 1) * 2);
        if (rz + 1 < regionsZ)
            QueueSeam((region + regionsX) * 2 + 1);
    }

    // Связки шва для каждого типа агента — своя пачка
    void QueueSeam(int seam)
    {
        for (int l = 0; l < layers.Length; l++)
        {
            int item = seam * layers.Length + l;
            if (seamQueued.Add(item))
                seamQueue.Enqueue(item);
        }
    }

    // Связки шва заново по вокселям: одинаковые со старыми остаются, лишние снимаются, новые ставятся
    void UpdateSeam(int layer, int seam)
    {
        int region = seam / 2;
        bool left = seam % 2 == 0;
        int rx = region % regionsX, rz = region / regionsX;
        // У крайних областей арены нет шва с той стороны
        if ((left && rx == 0) || (!left && rz == 0))
            return;

        desiredLinks.Clear();
        ComputeSeam(layers[layer], left, rx, rz);

        if (!seamLinks[layer].TryGetValue(seam, out var current))
        {
            current = new List<SeamLink>();
            seamLinks[layer][seam] = current;
        }

        // Старые: есть такая же среди нужных - остаётся (нужная вычёркивается), нет - снимается
        for (int i = current.Count - 1; i >= 0; i--)
        {
            // Циклом, а не FindIndex с лямбдой: лямбда с захватом выделяет память
            int same = -1;
            for (int d = 0; d < desiredLinks.Count && same < 0; d++)
                if (desiredLinks[d].SameAs(current[i]))
                    same = d;
            if (same >= 0)
            {
                desiredLinks.RemoveAt(same);
                continue;
            }
            NavMesh.RemoveLink(current[i].instance);
            current.RemoveAt(i);
            LinkCount--;
        }

        var agent = layers[layer].settings.agentTypeID;
        // Концы связки - на середине столбцов в reach от шва, за полосой, где NavMesh области срезан
        float half = (layers[layer].reach + 0.5f) * arena.VoxelSize;
        foreach (var link in desiredLinks)
        {
            var added = link;
            var data = new NavMeshLinkData
            {
                startPosition = new Vector3(0f, 0f, -half),
                endPosition = new Vector3(0f, link.rise, half),
                width = link.width,
                costModifier = link.jump ? jumpLinkCost : -1f,
                bidirectional = true,
                area = 0,
                agentTypeID = agent,
            };
            // Ось связки - её локальная z: поперёк шва. Шов слева области переходят вдоль X
            var rotation = link.crossX ? Quaternion.Euler(0f, 90f, 0f) : Quaternion.identity;
            added.instance = NavMesh.AddLink(data, link.position, rotation);
            current.Add(added);
            LinkCount++;
        }
    }

    // Нужные связки шва в desiredLinks: полосы по вокселям считает SeamLinksJob
    void ComputeSeam(Layer layer, bool left, int rx, int rz)
    {
        var dims = arena.Dims;
        int boundary = (left ? rx : rz) * regionChunks * VoxelArena.ChunkSize;
        int start = (left ? rz : rx) * regionChunks * VoxelArena.ChunkSize;
        // Концы связки за краем арены не встанут
        if (boundary - 1 - layer.reach < 0 || boundary + layer.reach >= (left ? dims.x : dims.z))
            return;

        new SeamLinksJob
        {
            cuts = cuts.All,
            cutRadius = layer.settings.agentRadius / arena.VoxelSize,
            voxels = arena.Voxels,
            dims = dims,
            left = left,
            // Мелководье архипелага проходимо, NavMesh лежит на дне под водой: над полом вода не мешает, как воздух
            wadeable = arena.Layout.wadeableWater,
            boundary = boundary,
            start = start,
            end = Mathf.Min(start + regionChunks * VoxelArena.ChunkSize, left ? dims.z : dims.x),
            clearance = layer.clearance,
            reach = layer.reach,
            climb = layer.climb,
            walkStep = Mathf.Max(1, Mathf.FloorToInt(stepHeightInVoxels)),
            runs = seamRuns,
        }.Run();

        // Связка посередине полосы, на шве, на высоте верхней грани пола первого конца
        float size = arena.VoxelSize;
        foreach (var run in seamRuns)
        {
            float middle = (run.from + run.to) * 0.5f * size;
            var local = left
                ? new Vector3(boundary * size, (run.y + 1) * size, middle)
                : new Vector3(middle, (run.y + 1) * size, boundary * size);
            desiredLinks.Add(new SeamLink
            {
                position = transform.position + local,
                crossX = left,
                rise = run.rise * size,
                width = (run.to - run.from) * size,
                jump = run.jump,
            });
        }
    }
}
