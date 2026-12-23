using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.InputSystem;

public partial class RaidDirector
{
    [Header("Вскрытие ценного ящика")]
    [SerializeField] Material cacheSparkMaterial;
    [SerializeField] Material cacheFlashMaterial;
    [SerializeField] Texture2D lootCardGlow;
    [SerializeField] AudioClip cacheOpenSound;
    [SerializeField] AudioClip cacheRewardSound;
    [SerializeField] AudioClip cacheRareRewardSound;
    [SerializeField] Sprite[] lootGearIcons;
    [SerializeField] Sprite[] lootSupplyIcons;

    const float CacheFromLanding = 42f;
    const float CacheFromExit = 20f;
    const float GuardDistance = 22f;
    const float GuardRouteLimit = 38f;

    ArenaNavMesh navMesh;
    RaidCache cache;
    ShooterBot cacheGuard;

    // Расстановка добычи и рейдеров — пачками FrameBudget: ящик или рейдер за пачку
    IEnumerator populateRoutine;
    FrameWork populateWork;

    /// <summary>Добыча и рейдеры расставлены: экран загрузки можно закрыть</summary>
    public bool Populated => state != State.Playing || (populateWork != null && populateRoutine == null);

    IEnumerator PopulateAfterNavigation(List<Vector3> crates, List<Vector3> exits, int landmarkCount)
    {
        // Экран загрузки уже ждёт навигацию. Проверяем путь к добыче до начала движения игрока и рейдеров.
        while (!navMesh.HasNavMesh)
            yield return FrameBudget.Waiting;
        if (state != State.Playing)
            yield break;

        CharacterHealth guard = null;
        int ordinaryGearCrates = gearCrates;
        if (gearCrates > 0 && crates.Count > 0 && raiders.Count > 0)
        {
            if (TryFindCacheSite(crates, exits, landmarkCount, out int index, out var guardPosition))
            {
                var position = crates[index];
                var reward = RollCrateGear(valuable: true);
                cache = RaidCache.Spawn(position, crateMaterial, beamMaterial, RollCrateSupplies(reward), reward);
                crates.RemoveAt(index);
                ordinaryGearCrates--;
                guard = raiders[0];
                cacheGuard = guard.GetComponent<ShooterBot>();
                SendRaider(guard, guardPosition);
                cacheGuard.GuardPosition = guardPosition;
            }
            else
                Debug.LogWarning("[Raid] Не нашлось проходного места для охраняемого ящика.", this);
        }

        var supplies = SpawnSupplyCrates(crates, ordinaryGearCrates);
        while (supplies.MoveNext())
            yield return supplies.Current;
        foreach (var raider in raiders)
        {
            if (raider == guard)
                continue;
            yield return null;
            SendRaider(raider);
        }
    }

    bool TryFindCacheSite(List<Vector3> crates, List<Vector3> exits, int landmarkCount, out int index, out Vector3 guard)
    {
        index = -1;
        guard = default;
        var filter = new NavMeshQueryFilter { agentTypeID = navMesh.AgentTypeID, areaMask = NavMesh.AllAreas };
        if (!NavMesh.SamplePosition(player.transform.position, out var landing, 4f, filter))
            return false;

        var path = new NavMeshPath();
        float best = float.NegativeInfinity;
        for (int i = 0; i < crates.Count; i++)
        {
            var position = crates[i];
            float fromLanding = Flat(position - player.transform.position).magnitude;
            float fromExit = float.PositiveInfinity;
            foreach (var exit in exits)
                fromExit = Mathf.Min(fromExit, Flat(position - exit).magnitude);
            float score = Mathf.Min(fromLanding - CacheFromLanding, fromExit - CacheFromExit)
                          + (i < landmarkCount ? 12f : 0f);
            if (fromLanding < CacheFromLanding || fromExit < CacheFromExit || score <= best)
                continue;
            if (!NavMesh.SamplePosition(position, out var approach, 1.8f, filter) ||
                !RaidCache.CanReach(approach.position, approach.position + Vector3.up * 1.25f, position) ||
                !HasCompletePath(landing.position, approach.position, filter, path) ||
                !TryFindCacheGuard(position, approach.position, filter, path, out var guardPosition))
                continue;

            index = i;
            guard = guardPosition;
            best = score;
        }
        return index >= 0;
    }

    bool TryFindCacheGuard(Vector3 cachePosition, Vector3 approach, NavMeshQueryFilter filter, NavMeshPath path, out Vector3 guard)
    {
        var awayFromPlayer = Flat(cachePosition - player.transform.position).normalized * GuardDistance;
        for (int i = 0; i < 8; i++)
        {
            var offset = Quaternion.Euler(0f, i * 45f, 0f) * awayFromPlayer;
            if (!NavMesh.SamplePosition(cachePosition + offset, out var near, 4f, filter) ||
                Flat(near.position - player.transform.position).sqrMagnitude < minRaiderDistance * minRaiderDistance ||
                !HasCompletePath(near.position, approach, filter, path))
                continue;

            float length = 0f;
            var corners = path.corners;
            for (int k = 1; k < corners.Length; k++)
                length += Vector3.Distance(corners[k - 1], corners[k]);
            if (length > GuardRouteLimit)
                continue;
            guard = near.position;
            return true;
        }
        guard = default;
        return false;
    }

    static bool HasCompletePath(Vector3 from, Vector3 to, NavMeshQueryFilter filter, NavMeshPath path) =>
        NavMesh.CalculatePath(from, to, filter, path) && path.status == NavMeshPathStatus.PathComplete;

    static ItemCounts RollCrateSupplies(GearPiece gear)
    {
        var items = new ItemCounts();
        // К найденному оружию всегда есть совместимая пачка.
        var ammo = gear != null && Gear.IsWeapon(gear.kind)
            ? Items.AmmoFor(gear.kind)
            : UnityEngine.Random.Range(0, 100) switch
            {
                < 50 => ItemId.RifleAmmo,
                < 75 => ItemId.ShotgunAmmo,
                < 90 => ItemId.HeavyAmmo,
                _ => ItemId.LauncherAmmo,
            };
        items[ammo] = Items.PackSize(ammo);
        items[ItemId.Medkit] = UnityEngine.Random.value < 0.5f ? 1 : 0;
        return items;
    }

    GearPiece RollCrateGear(bool valuable = false)
    {
        var recipes = GearRecipe.All;
        var kind = recipes[UnityEngine.Random.Range(0, recipes.Length)].result;
        var quality = valuable ? RollCacheQuality(UnityEngine.Random.Range(0, 100)) : RollLootQuality();
        return GearPiece.Create(kind, player.Bonuses.ImproveCrateQuality(quality));
    }

    internal static GearQuality RollCacheQuality(int roll) => roll switch
    {
        < 45 => GearQuality.Green,
        < 85 => GearQuality.Blue,
        < 97 => GearQuality.Purple,
        _ => GearQuality.Orange,
    };

    void UpdateCache()
    {
        if (!cache)
            return;

        bool available = state == State.Playing && !ArenaLoadingScreen.IsShown && !SettingsMenu.IsOpen &&
                         !LoopGui.ModalOpen && Time.timeScale > 0f;
        bool usingHands = playerShooter.FireInput || playerShooter.AimInput || playerShooter.Reloading ||
                          playerShooter.ReloadInput || (playerMedkit != null && playerMedkit.IsUsing) ||
                          playerInput.jump || playerInput.move.sqrMagnitude > 0.01f;
        bool held = Keyboard.current?.eKey.isPressed == true || Gamepad.current?.buttonNorth.isPressed == true;
        var position = cache.transform.position;
        var piece = cache.Tick(playerBackpack, available, held && !usingHands);
        if (piece == null)
            return;

        cache = null;
        ReleaseCacheGuard();
        var accent = piece.quality >= GearQuality.Purple ? cacheRareRewardSound : cacheRewardSound;
        RaidCacheFeedback.Play(position, piece.quality, cacheSparkMaterial, cacheFlashMaterial, cacheOpenSound, accent);
    }

    void ReleaseCacheGuard()
    {
        if (cacheGuard)
            cacheGuard.GuardPosition = null;
        cacheGuard = null;
    }
}
