using System.Collections;
using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

/// <summary>
/// Вылазка: сцена Raid. Каждая вылазка — новая карта (случайный сид арены).
///
/// Припасы из профиля попадают в рюкзак. Первый магазин и перезарядка расходуют его патроны.
/// Надетое снаряжение (Profile.TakeRaidLoadout)
/// видно на игроке, надетый ствол — в руках; эвакуировался — возвращается на базу надетым, уничтожен — потеряно,
/// кроме базового набора.
/// После генерации карты: игрок встаёт на базу один, рейдеры — по карте не ближе minRaiderDistance от него.
/// Остров (IslandLayout): база один — причал высадки, лучи эвакуации — на трёх дальних причалах, ящики — в руинах
/// и остовах, за краем карты океан, глубже мелководья игрока не пускает. Арена RTS: лучи — база два и две
/// дальние точки захвата, ящики — у остальных точек.
///
/// Во время вылазки: выпавший рюкзак становится мешком (Pickup) на месте; уничтоженный или эвакуированный
/// рейдер через raiderRespawnDelay выходит на карту новым, с аптечкой, двумя гранатами и стволом: ScrapRifle
/// или, с долей raiderCarbineShare, карабин кочевника. H — аптечка, G — граната (GrenadeThrower берёт гранаты
/// из рюкзака). Бег игрока шумит (Noise).
/// При эвакуации припасы возвращаются в рюкзак базы, материалы уходят на склад, выданный ствол сохраняется (Profile.Extract).
/// При уничтожении рюкзак потерян, кроме защищённого кармана (ProtectedPocket, Profile.Lose).
/// Итог на экране, затем сцена Base.
///
/// HUD рисует RaidHud, места добычи рейдеров — RaidGatherSpots.
/// Компонент и ссылки ставит Tools/Unity/SetupRaid.cs.
/// </summary>
[RequireComponent(typeof(VoxelArena), typeof(ArenaNavMesh))]
public partial class RaidDirector : MonoBehaviour
{
    /// <summary>Вылазка в этой сцене; null — сцена без вылазки (бой на арене)</summary>
    public static RaidDirector Current { get; private set; }
    static (ArenaShape shape, GearKind? issuedWeapon)? departure;

    [SerializeField] CharacterHealth player;
    [Header("Материалы")]
    [SerializeField] Material beamMaterial;
    [SerializeField] Material ringMaterial;
    [SerializeField] ExtractionVfxConfig extractionVfx;
    [SerializeField] Material bagMaterial;
    [SerializeField] Material crateMaterial;
    [Header("Правила")]
    [Tooltip("Доля рейдеров, которые выходят на карту с карабином кочевника, остальные — с ScrapRifle")]
    [Range(0f, 1f)] [SerializeField] float raiderCarbineShare = 0.3f;
    [SerializeField] float raiderRespawnDelay = 60f;
    [Tooltip("Ближе этого к игроку рейдеры на карту не выходят, м")]
    [SerializeField] float minRaiderDistance = 50f;
    [Tooltip("Общее число ящиков со снаряжением, включая ценный ящик")]
    [Min(0)] [SerializeField] int gearCrates = 2;
    [Tooltip("Остров: сколько ящиков лежит просто на песке, кроме ящиков в руинах и остовах")]
    [SerializeField] int sandCrates = 6;
    [Tooltip("Ящики на песке не ближе этого друг к другу, к другим ящикам и к высадке, м")]
    [SerializeField] float sandCrateSpacing = 25f;
    [Tooltip("Защищённый карман: сколько штук самого дорогого материала остаётся, если игрока уничтожат")]
    [SerializeField] int pocketMaterials = 5;
    [Tooltip("Насколько выше поверхности ставить персонажа, м")]
    [SerializeField] float lift = 0.1f;

    enum State { Playing, Extracted, Lost }

    VoxelArena arena;
    Backpack playerBackpack;
    SurvivorShooter playerShooter;
    SurvivorMedkit playerMedkit;
    StarterAssets.StarterAssetsInputs playerInput;
    StarterAssets.ThirdPersonController playerThirdPerson;
    CharacterController playerController;
    RaidHud hud;
    RaidLootView lootView;
    Mesh oceanMesh;
    float nextStepNoise;
    float sprintNoiseScale = 1f;
    readonly List<CharacterHealth> raiders = new();
    readonly Dictionary<CharacterHealth, float> respawnTimes = new();
    readonly List<CharacterHealth> due = new();
    // Сколько патронов и гранат кладёт отладочная клавиша P
    const int DebugAmmo = 100;
    const int DebugGrenades = 10;
    // Сколько гранат у нового рейдера
    const int RaiderGrenades = 2;
    // Игрок уничтожен: итог через столько секунд, когда тело уже упало
    const float LostSummaryDelay = 2.5f;

    // Клетки раскладки, где можно выйти на карту: суша без воды, деревьев и камней, вне баз
    readonly List<int2> spawnCells = new();
    ItemCounts playerDrop;
    ItemCounts playerKept;
    IReadOnlyList<GearPiece> playerDroppedGear = System.Array.Empty<GearPiece>();
    RaidResultWindow report;
    bool returning;
    // Надетое не из базового набора: в профиле его на время вылазки нет
    List<GearPiece> raidGear;
    int raidNumber;
    GearKind? issuedWeapon;
    State state;
    float endTime;
    Vector3 lastDry;
    float lastDeepNotice = float.NegativeInfinity;
    // По мелководью архипелага (1–3 вокселя воды) ходить можно, глубже — нет
    const int maxWadeVoxels = 4;

    /// <summary>Места добычи рейдеров на этой карте</summary>
    public RaidGatherSpots GatherSpots { get; private set; }
    /// <summary>Идёт активная фаза вылазки</summary>
    public bool IsPlaying => state == State.Playing;
    /// <summary>Открыто окно рюкзака и лута</summary>
    public bool InventoryOpen => lootView && lootView.InventoryOpen;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        Current = null;
        departure = null;
    }

    /// <summary>Передаёт район и выбранный комплект в сцену вылазки.</summary>
    public static void Depart(ArenaShape destination, GearKind? issuedWeapon = null)
    {
        departure = (destination, issuedWeapon);
        SceneManager.LoadScene(SceneNames.Raid);
    }

    void Awake()
    {
        Current = this;
        arena = GetComponent<VoxelArena>();
        navMesh = GetComponent<ArenaNavMesh>();
        if (departure is { } plan)
        {
            arena.Shape = plan.shape;
            issuedWeapon = plan.issuedWeapon;
            departure = null;
        }
        GatherSpots = new RaidGatherSpots(arena);
        // Каждая вылазка — новая карта. Сид ставится до VoxelArena.Start, где начинается генерация
        arena.Seed = UnityEngine.Random.Range(1, int.MaxValue);
        arena.Generated += Arena_Generated;
        Backpack.Dropped += Backpack_Dropped;
        ExtractionZone.Extracted += Zone_Extracted;
    }

    void Start()
    {
        playerBackpack = player.GetComponent<Backpack>();
        playerShooter = player.GetComponent<SurvivorShooter>();
        playerMedkit = player.GetComponent<SurvivorMedkit>();
        playerInput = player.GetComponent<StarterAssets.StarterAssetsInputs>();
        playerThirdPerson = player.GetComponent<StarterAssets.ThirdPersonController>();
        playerController = player.GetComponent<CharacterController>();
        hud = new RaidHud(player, playerBackpack, pocketMaterials);
        HudCanvas.Create("Raid HUD Canvas", HudCanvas.RaidOrder, this, DrawHud);
        lootView = RaidLootView.Create(gameObject.scene, playerBackpack, pocketMaterials, lootGearIcons, lootSupplyIcons, lootCardGlow);
        playerBackpack.Gained += PlayerBackpack_Gained;
        playerBackpack.GearGained += PlayerBackpack_GearGained;
        Noise.Made += Noise_Made;
        player.Died += Player_Died;

        var (dressed, atRisk, carried) = Profile.TakeRaidLoadout(issuedWeapon);
        raidGear = atRisk;
        raidNumber = Profile.Current.raids;
        Gear.Dress(player.GetComponent<WornGear>(), dressed);
        var bonuses = GearBonuses.FromLoadout(dressed);
        ApplyLoadoutBonuses(player, playerShooter, playerBackpack, bonuses);
        sprintNoiseScale = bonuses.SprintNoiseScale;
        playerBackpack.Load(carried, dressed.Find(piece => Gear.IsWeapon(piece.kind)).kind);
        playerShooter.Reserve = playerBackpack;
        player.GetComponent<GrenadeThrower>().Supply = playerBackpack;
        if (playerMedkit != null)
            playerMedkit.Supply = playerBackpack;

        foreach (var character in CharacterHealth.All)
        {
            if (character == player)
                continue;
            var raiderBackpack = character.GetComponent<Backpack>();
            character.GetComponent<GrenadeThrower>().Supply = raiderBackpack;
            if (character.TryGetComponent<SurvivorMedkit>(out var raiderMedkit))
                raiderMedkit.Supply = raiderBackpack;
            if (!character.GetComponent<ShooterBot>().Raider)
                Debug.LogError($"[Raid] {character.name}: ShooterBot не в режиме рейдера. Запусти Tools/Unity/SetupRaid.cs.", character);
            // Каждый рейдер сам за себя: своя команда, стреляет и в игрока, и в других рейдеров, слышит их шум
            character.SetTeam(player.Team + 1 + raiders.Count);
            raiders.Add(character);
            character.Died += Raider_Died;
        }
    }

    static void ApplyLoadoutBonuses(CharacterHealth character, SurvivorShooter shooter, Backpack backpack,
        GearBonuses bonuses)
    {
        shooter.Bonuses = bonuses;
        character.KnockTimeScale = bonuses.KnockTimeScale;
        character.SetMaxHealth(character.BaseMaxHealth * bonuses.MaxHealthScale);
        backpack.CapacityScale = bonuses.PackCapacityScale;
    }

    void OnDestroy()
    {
        if (Current == this)
            Current = null;
        arena.Generated -= Arena_Generated;
        FrameBudget.Remove(populateWork);
        // null — арена RTS или выход до конца генерации: океана не было
        if (oceanMesh)
            Destroy(oceanMesh);
        Backpack.Dropped -= Backpack_Dropped;
        if (playerBackpack)
        {
            playerBackpack.Gained -= PlayerBackpack_Gained;
            playerBackpack.GearGained -= PlayerBackpack_GearGained;
        }
        if (lootView)
            Destroy(lootView.gameObject);
        Noise.Made -= Noise_Made;
        ExtractionZone.Extracted -= Zone_Extracted;
    }

    // ---------- Карта ----------

    void Arena_Generated()
    {
        // Точки, ящики и их качество определяются при первом готовом раскладе рейда.
        arena.Generated -= Arena_Generated;
        if (state != State.Playing)
            return;

        if (arena.Biome == ArenaBiome.Jungle)
        {
            // Влажная дымка только в сцене этой вылазки. Вблизи проёмы остаются контрастными.
            RenderSettings.fogColor = ArenaBiomes.FogColor(arena.Biome);
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogDensity = 0.011f;
            RenderSettings.fog = true;
        }
        var layout = arena.Layout;
        GatherSpots.Collect(layout);
        CollectSpawnCells(layout);

        // Игрок — на базе один лицом к воротам
        var look = arena.GateOne - arena.BaseOne;
        look.y = 0f;
        player.Revive(Ground(arena.BaseOne) + Vector3.up * lift, Quaternion.LookRotation(look));
        lastDry = player.transform.position;
        // Revive зарядил полный магазин даром, а первый магазин тоже берётся из рюкзака
        playerShooter.SetLoaded(playerBackpack.TakeAmmo(playerShooter.MagazineSize));

        // Остров: эвакуация — 3 причала, дальние от высадки и не рядом друг с другом; ящики — в руинах, остовах и на песке.
        // Арена RTS: эвакуация — база два и две дальние точки захвата, ящики — у остальных точек
        var exitCandidates = new List<Vector3>();
        var crates = new List<Vector3>();
        var exits = new List<Vector3>();
        bool island = layout.seaLevel > 0;
        foreach (var resource in layout.resources)
        {
            if (resource.kind == ResourceKind.Landing)
            {
                if (!resource.cell.Equals(layout.baseOne))
                    exitCandidates.Add(arena.CellTop(resource.cell));
            }
            else if (resource.kind == ResourceKind.CapturePoint)
                exitCandidates.Add(arena.CellTop(resource.cell));
            else if (resource.kind is not (ResourceKind.AtollDebris or ResourceKind.Aqueduct or ResourceKind.Sailboat or ResourceKind.RiverGate))
                crates.Add(SiteFloor(resource));
        }
        int landmarkCount = crates.Count;
        if (arena.Shape == ArenaShape.Island)
            AddSandCrates(layout, crates);
        if (!island)
            exits.Add(Ground(arena.BaseTwo));
        exitCandidates.Sort((a, b) => Flat(b - arena.BaseOne).sqrMagnitude.CompareTo(Flat(a - arena.BaseOne).sqrMagnitude));
        foreach (var point in exitCandidates)
        {
            if (exits.Count >= 3)
                break;
            bool apart = true;
            foreach (var exit in exits)
                apart &= Flat(point - exit).magnitude > 40f;
            if (apart)
                exits.Add(point);
        }
        for (int i = 0; i < exits.Count; i++)
            ExtractionZone.Spawn(exits[i], $"Extraction {i + 1}", beamMaterial, ringMaterial, extractionVfx);
        // Ящик сбоку от рудного бугра, а не на нём
        if (!island)
            foreach (var point in exitCandidates)
                if (!exits.Contains(point))
                    crates.Add(Ground(point + new Vector3(3f, 0f, 0f)));

        if (island)
            SpawnOcean(layout);
        populateRoutine = PopulateAfterNavigation(crates, exits, landmarkCount);
        populateWork = new FrameWork("RaidDirector.PopulatePack", () => FrameBudget.RoutinePack(ref populateRoutine));
        FrameBudget.Add(populateWork, false);
    }

    IEnumerator SpawnSupplyCrates(List<Vector3> crates, int gearCratesLeft)
    {
        Shuffle(crates);
        for (int i = 0; i < crates.Count; i++)
        {
            yield return null;
            var gear = i < gearCratesLeft ? new[] { RollCrateGear() } : null;
            var items = RollCrateSupplies(gear?[0]);
            Pickup.Spawn(crates[i], items, "ящик", crateMaterial, 0.8f, gear);
        }
    }

    // Ящики просто на песке: голые клетки суши (без дерева, камня и травы) не ближе sandCrateSpacing
    // друг к другу, к ящикам построек и к высадке игрока
    void AddSandCrates(ArenaLayout layout, List<Vector3> crates)
    {
        for (int attempt = 0, added = 0; attempt < 300 && added < sandCrates; attempt++)
        {
            var cell = spawnCells[UnityEngine.Random.Range(0, spawnCells.Count)];
            if ((layout.flags[cell.y * layout.sizeX + cell.x] & ArenaLayout.FlagSand) == 0)
                continue;
            var point = arena.CellTop(cell);
            bool apart = Flat(point - arena.BaseOne).magnitude > sandCrateSpacing;
            foreach (var crate in crates)
                apart &= Flat(point - crate).magnitude > sandCrateSpacing;
            if (!apart)
                continue;
            crates.Add(point);
            added++;
        }
    }

    // Пол посередине руин или палуба остова: обе постройки стоят центром на точке
    Vector3 SiteFloor(ResourcePoint site)
    {
        return arena.VoxelToWorld(RaidGatherSpots.SiteRoot(arena, site.cell) + new float3(0.5f, 0f, 0.5f));
    }

    // Океан за краем карты: рамка вокруг арены тем же материалом и на том же уровне, что вода карты, поэтому стыка нет.
    // Внутри карты её нет: сквозь воду мелководья видно песчаное дно
    void SpawnOcean(ArenaLayout layout)
    {
        float y = arena.VoxelToWorld(new float3(0f, layout.seaLevel * arena.CellVoxels - layout.waterDropVoxels, 0f)).y;
        var b = arena.WorldBounds;
        const float far = 2000f;
        // Четыре внутренних угла рамки, затем четыре наружных, по часовой стрелке сверху
        var vertices = new Vector3[]
        {
            new(b.min.x, y, b.min.z), new(b.min.x, y, b.max.z), new(b.max.x, y, b.max.z), new(b.max.x, y, b.min.z),
            new(b.min.x - far, y, b.min.z - far), new(b.min.x - far, y, b.max.z + far),
            new(b.max.x + far, y, b.max.z + far), new(b.max.x + far, y, b.min.z - far),
        };
        var triangles = new int[24];
        for (int side = 0, t = 0; side < 4; side++)
        {
            int next = (side + 1) % 4;
            foreach (int corner in new[] { side, side + 4, next + 4, side, next + 4, next })
                triangles[t++] = corner;
        }
        var normals = new Vector3[8];
        var colors = new Color32[8];
        System.Array.Fill(normals, Vector3.up);
        System.Array.Fill(colors, new Color32(VoxelBlocks.SlotWater, 255, 0, 255));
        oceanMesh = new Mesh { name = "Ocean", vertices = vertices, normals = normals, colors32 = colors, triangles = triangles };

        var ocean = new GameObject("Ocean");
        ocean.AddComponent<MeshFilter>().sharedMesh = oceanMesh;
        var renderer = ocean.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = arena.WaterMaterial;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
    }

    // Клетки, где голая земля: поверхность столбца на высоте раскладки (нет дерева или камня сверху), не вода,
    // не база. Каждая четвёртая по обеим осям — хватает и быстро
    void CollectSpawnCells(ArenaLayout layout)
    {
        spawnCells.Clear();
        int k = arena.CellVoxels;
        for (int z = 4; z < layout.sizeZ - 4; z += 4)
        {
            for (int x = 4; x < layout.sizeX - 4; x += 4)
            {
                int i = z * layout.sizeX + x;
                if (layout.baseArea[i] != 0 || layout.waterTop[i] != 0 || (layout.flags[i] & ArenaLayout.FlagRock) != 0)
                    continue;
                int vx = x * k + k / 2, vz = z * k + k / 2;
                if (arena.IsWaterAt(vx, vz) || arena.SurfaceY(vx, vz) != arena.GroundY(vx, vz))
                    continue;
                spawnCells.Add(new int2(x, z));
            }
        }
    }

    // Рейдер выходит на карту: случайная голая клетка не ближе minRaiderDistance к игроку, пустой рюкзак с аптечкой
    static GearQuality RollLootQuality() => UnityEngine.Random.Range(0, 100) switch
    {
        < 55 => GearQuality.White,
        < 83 => GearQuality.Green,
        < 95 => GearQuality.Blue,
        < 99 => GearQuality.Purple,
        _ => GearQuality.Orange,
    };

    void SendRaider(CharacterHealth raider, Vector3? assignedPosition = null)
    {
        var position = assignedPosition ?? FindRaiderSpawn(raider);
        var kit = new ItemCounts();
        kit[ItemId.Medkit] = 1;
        kit[ItemId.Grenade] = RaiderGrenades;
        var backpack = raider.GetComponent<Backpack>();
        // Карабин выпадает с тем же цветом, который виден у рейдера в руках.
        bool hasCarbine = UnityEngine.Random.value < raiderCarbineShare;
        var weapon = hasCarbine ? GearKind.NomadCarbine : GearKind.ScrapRifle;
        var ammo = Items.AmmoFor(weapon);
        kit[ammo] = Items.PackSize(ammo) / 2;
        backpack.Load(kit, weapon);
        var quality = hasCarbine ? RollLootQuality() : GearQuality.Gray;
        var bonuses = new GearBonuses();
        if (hasCarbine)
        {
            var piece = GearPiece.Create(weapon, quality);
            backpack.AddGear(piece);
            bonuses.Include(piece);
        }
        var shooter = raider.GetComponent<SurvivorShooter>();
        shooter.SetWeapon(Gear.Model(weapon), Gear.QualityColor(quality));
        ApplyLoadoutBonuses(raider, shooter, backpack, bonuses);
        raider.Revive(position + Vector3.up * lift, Quaternion.Euler(0f, UnityEngine.Random.Range(0f, 360f), 0f));
        raider.GetComponent<ShooterBot>().BeginRaid();
    }

    Vector3 FindRaiderSpawn(CharacterHealth raider)
    {
        for (int attempt = 0; attempt < 50; attempt++)
        {
            var candidate = arena.CellTop(spawnCells[UnityEngine.Random.Range(0, spawnCells.Count)]);
            bool apart = Flat(candidate - player.transform.position).magnitude >= minRaiderDistance;
            // Рейдеры воюют друг с другом: новый не выходит на карту в упор к другому
            foreach (var other in raiders)
                apart &= other == raider || other.IsDead || !other.gameObject.activeInHierarchy
                         || Flat(candidate - other.transform.position).magnitude >= minRaiderDistance * 0.6f;
            if (apart)
                return candidate;
        }
        return arena.BaseTwo;
    }

    /// <summary>Ближайшая к from точка эвакуации, кроме except: туда рейдер не смог дойти</summary>
    public Vector3 NearestExtraction(Vector3 from, Vector3? except = null)
    {
        // Другой зоны нет — остаётся та, от которой отказались
        var best = except ?? arena.BaseTwo;
        float bestDistance = float.MaxValue;
        foreach (var zone in ExtractionZone.All)
        {
            float d = Flat(zone.transform.position - from).sqrMagnitude;
            if (d < bestDistance && zone.transform.position != except)
            {
                bestDistance = d;
                best = zone.transform.position;
            }
        }
        return best;
    }

    // Верх земли под точкой: луч сверху по слою Default (арена)
    Vector3 Ground(Vector3 point, float above = 15f)
    {
        if (Physics.Raycast(point + Vector3.up * above, Vector3.down, out var hit, 40f, 1, QueryTriggerInteraction.Ignore))
            return hit.point;
        return point;
    }

    internal static Vector3 Flat(Vector3 v) => new(v.x, 0f, v.z);

    static void Shuffle<T>(List<T> list)
    {
        for (int i = list.Count - 1; i > 0; i--)
        {
            int j = UnityEngine.Random.Range(0, i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
    }

    // ---------- События ----------

    void Backpack_Dropped(Backpack backpack, Vector3 chest, ItemCounts items, IReadOnlyList<GearPiece> gear)
    {
        // Защищённый карман игрока остаётся с ним, на землю падает остальное
        if (backpack.Owner == player)
        {
            playerKept = ProtectedPocket.Of(items, pocketMaterials);
            foreach (var id in Items.All)
                items[id] -= playerKept[id];
            playerDrop = items;
            playerDroppedGear = gear;
        }
        // Начинаем от груди, чтобы под сводом или кроной рюкзак оставался на полу.
        if (!items.IsEmpty || gear.Count > 0)
            Pickup.Spawn(Ground(chest, above: 0f), items, "рюкзак " + backpack.Owner.name, bagMaterial, 0.55f, gear);
    }

    void Player_Died(CharacterHealth character)
    {
        if (state != State.Playing)
            return;
        state = State.Lost;
        endTime = Time.time;
        TryCloseBackpack();
        lootView.gameObject.SetActive(false);
        // Обработчик рюкзака подписан раньше (Awake) и уже выложил его содержимое в playerDrop и карман в playerKept
        // Магазин тоже потерян, но в мешок для подбора попадает только содержимое рюкзака.
        var lost = playerDrop ?? new ItemCounts();
        lost[playerBackpack.AmmoType] += playerShooter.Ammo;
        Profile.Lose(raidNumber, lost, playerKept ?? new ItemCounts(), raidGear,
            playerDroppedGear.Count, player.Bonuses.SaveGearChance);
    }

    void Raider_Died(CharacterHealth raider)
    {
        if (cacheGuard && cacheGuard.gameObject == raider.gameObject)
            ReleaseCacheGuard();
        respawnTimes[raider] = Time.time + raiderRespawnDelay;
    }

    void Noise_Made(Vector3 position, float radius, CharacterHealth source)
    {
        if (source == player)
            hud.ShowNoise();
    }

    // Бег игрока шумит: пока он бежит по земле, шаг слышно на Noise.SprintRadius. Шагом — тихо
    void MakeStepNoise()
    {
        var velocity = playerController.velocity;
        velocity.y = 0f;
        if (!playerThirdPerson.IsSprinting || !playerController.isGrounded || velocity.magnitude < 3f || Time.time < nextStepNoise)
            return;
        nextStepNoise = Time.time + 0.4f;
        Noise.Make(player.transform.position, Noise.SprintRadius * sprintNoiseScale, player);
    }

    void Zone_Extracted(ExtractionZone zone, CharacterHealth character)
    {
        if (character == player)
        {
            if (state != State.Playing)
                return;
            state = State.Extracted;
            TryCloseBackpack();
            lootView.gameObject.SetActive(false);
            // Патроны из магазина тоже уходят с вылазки
            playerBackpack.Add(playerBackpack.AmmoType, playerShooter.Ammo);
            playerShooter.SetLoaded(0);
            Profile.Extract(raidNumber, playerBackpack.Contents, raidGear, issuedWeapon, playerBackpack.GearLoot);
            playerBackpack.Clear();
            var result = Profile.LastRaid;
            report = new RaidResultWindow(transform, result, result.finds, issuedWeapon.HasValue,
                arena.Shape, raidNumber, pocketMaterials, lootGearIcons, lootSupplyIcons, lootCardGlow, ReturnToBase);
            if (result.finds.Length > 0)
            {
                var cue = gameObject.AddComponent<AudioSource>();
                cue.clip = result.finds[0].quality >= GearQuality.Purple ? cacheRareRewardSound : cacheRewardSound;
                cue.volume = 0.38f;
                cue.PlayDelayed(0.42f);
            }
            LoopGui.SetModal(true, player.gameObject);
            return;
        }
        hud.Notify($"{character.name} эвакуировался с добычей");
        character.Withdraw();
        respawnTimes[character] = Time.time + raiderRespawnDelay;
    }

    void PlayerBackpack_Gained(ItemId item, int count) => hud.AddToast(item, count);
    void PlayerBackpack_GearGained(GearPiece piece, bool fromCache) => lootView.QueueFind(piece, fromCache);

    // ---------- Кадр ----------

    void Update()
    {
        if (returning)
            return;
        due.Clear();
        foreach (var pair in respawnTimes)
            if (Time.time >= pair.Value)
                due.Add(pair.Key);
        foreach (var raider in due)
        {
            respawnTimes.Remove(raider);
            SendRaider(raider);
            hud.Notify("на карту вышел новый рейдер");
        }

        var keyboard = Keyboard.current;
        UpdateBackpackInput(keyboard, Gamepad.current);
        // Отладка: P кладёт патроны и гранаты в рюкзак. Только в редакторе и в development-сборке
        if (Debug.isDebugBuild && state == State.Playing && !LoopGui.ModalOpen && !SettingsMenu.IsOpen && keyboard?.pKey.wasPressedThisFrame == true)
        {
            playerBackpack.Add(playerBackpack.AmmoType, DebugAmmo);
            playerBackpack.Add(ItemId.Grenade, DebugGrenades);
            hud.Notify($"отладка: +{DebugAmmo} патронов, +{DebugGrenades} гранат");
        }
        // Сбитый взрывом лежит рэгдоллом, его корень стоит на месте: возврат из глубины подождёт подъёма
        if (state == State.Playing && !arena.IsGenerating && arena.Layout.seaLevel > 0 && !player.KnockedDown)
            KeepOutOfDeepWater();
        if (state == State.Playing && !arena.IsGenerating)
            MakeStepNoise();
        UpdateCache();

        // Уничтожен: итог через пару секунд, когда тело уже упало
        if (report != null)
        {
            report.Update();
            return;
        }
        if (state == State.Lost && !LoopGui.ModalOpen && !SettingsMenu.IsOpen && !ArenaLoadingScreen.IsShown &&
            Time.time - endTime > LostSummaryDelay)
        {
            report = new RaidResultWindow(transform, Profile.LastRaid, playerDroppedGear, issuedWeapon.HasValue,
                arena.Shape, raidNumber, pocketMaterials, lootGearIcons, lootSupplyIcons, lootCardGlow, ReturnToBase);
            LoopGui.SetModal(true, player.gameObject);
        }
    }

    void UpdateBackpackInput(Keyboard keyboard, Gamepad gamepad)
    {
        if (state != State.Playing || LoopGui.ModalOpen || SettingsMenu.IsOpen || ArenaLoadingScreen.IsShown ||
            keyboard?.escapeKey.wasPressedThisFrame == true)
            return;

        bool toggle = keyboard?.tabKey.wasPressedThisFrame == true || gamepad?.selectButton.wasPressedThisFrame == true ||
                      gamepad is UnityEngine.InputSystem.DualShock.DualShockGamepad dualShock && dualShock.touchpadButton.wasPressedThisFrame;
        if (toggle)
        {
            lootView.SetInventoryOpen(!lootView.InventoryOpen);
            return;
        }
        if (!lootView.InventoryOpen)
            return;

        float wheel = Mouse.current?.scroll.y.ReadValue() ?? 0f;
        if (wheel != 0f)
            lootView.ScrollInventory(wheel > 0f ? -1 : 1);
        else if (keyboard?.upArrowKey.wasPressedThisFrame == true || gamepad?.dpad.up.wasPressedThisFrame == true)
            lootView.ScrollInventory(-1);
        else if (keyboard?.downArrowKey.wasPressedThisFrame == true || gamepad?.dpad.down.wasPressedThisFrame == true)
            lootView.ScrollInventory(1);
    }

    internal bool TryCloseBackpack()
    {
        if (!lootView.InventoryOpen)
            return false;
        lootView.SetInventoryOpen(false);
        return true;
    }

    // Плавать нельзя: по мелководью игрок ходит, а глубже maxWadeVoxels его возвращает на последнее место,
    // где воды не было
    void KeepOutOfDeepWater()
    {
        var position = player.transform.position;
        var voxel = (int3)math.floor(arena.WorldToVoxel(position));
        var dims = arena.Dims;
        int depth = 0;
        if (voxel.x >= 0 && voxel.z >= 0 && voxel.x < dims.x && voxel.z < dims.z)
            for (int y = arena.SurfaceY(voxel.x, voxel.z); arena.GetBlock(new int3(voxel.x, y, voxel.z)) == VoxelBlocks.Water; y++)
                depth++;
        else
            depth = int.MaxValue;

        if (depth == 0)
        {
            lastDry = position;
            return;
        }
        if (depth < maxWadeVoxels)
            return;
        var controller = player.GetComponent<CharacterController>();
        controller.enabled = false;
        player.transform.position = lastDry;
        controller.enabled = true;
        if (Time.time - lastDeepNotice > 3f)
        {
            lastDeepNotice = Time.time;
            hud.Notify("дальше глубоко: без лодки не уплыть");
        }
    }

    void ReturnToBase()
    {
        if (returning)
            return;
        returning = true;
        Profile.LastRaid = null;
        LoopGui.SetModal(false, player.gameObject);
        SceneManager.LoadScene(SceneNames.Base);
    }

    // ---------- HUD ----------

    void DrawHud(HudCanvas canvas)
    {
        if (ArenaLoadingScreen.IsShown || SettingsMenu.IsOpen)
            return;
        if (state == State.Playing)
            hud.Draw(canvas, cache, lootView.OpenInventoryBounds);
    }
}
