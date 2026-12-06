using UnityEngine;

/// <summary>
/// Пуля выбивает воксели арены шаром в месте попадания. Коллайдеры чанков лежат под объектом арены,
/// поэтому SurvivorShooter находит этот компонент от любого чанка (GetComponentInParent).
/// Воронка от пули пересобирает в ArenaNavMesh только область NavMesh вокруг неё.
/// </summary>
[RequireComponent(typeof(VoxelArena))]
public class VoxelArenaShootable : MonoBehaviour, IShootable
{
    [Tooltip("Радиус шара, который выбивает одна пуля, в вокселях")]
    [SerializeField] float craterRadiusInVoxels = 1.3f;

    VoxelArena arena;
    // Чей выстрел сейчас выбивает воксели: VoxelArena.Explode зовёт VoxelsRemoved внутри себя
    Backpack miner;

    void Awake()
    {
        arena = GetComponent<VoxelArena>();
        arena.NativeVoxelsRemoved += Arena_VoxelsRemoved;
    }

    void OnDestroy()
    {
        arena.NativeVoxelsRemoved -= Arena_VoxelsRemoved;
    }

    // Выбитые пулей воксели — материалы в рюкзак стрелка
    void Arena_VoxelsRemoved(Vector3 center, Unity.Collections.NativeArray<VoxelArena.RemovedVoxel> removed)
    {
        if (miner == null)
            return;
        foreach (var voxel in removed)
            miner.Mine(voxel.block);
    }

    public HitSurface SurfaceAt(RaycastHit hit) => arena.BlockSurfaceAt(hit.point, hit.normal);

    internal static HitSurface BlockSurface(byte block) => block switch
    {
        VoxelBlocks.Bedrock or VoxelBlocks.Stone => HitSurface.Hard,
        VoxelBlocks.Dirt => HitSurface.Soft,
        VoxelBlocks.Grass => HitSurface.Grass,
        VoxelBlocks.Sand => HitSurface.Sand,
        VoxelBlocks.Snow => HitSurface.Snow,
        VoxelBlocks.Wood => HitSurface.Wood,
        VoxelBlocks.Leaves or VoxelBlocks.LeavesAlt => HitSurface.Foliage,
        VoxelBlocks.GoldOre or VoxelBlocks.IronOre => HitSurface.Ore,
        VoxelBlocks.Wall or VoxelBlocks.Marker => HitSurface.Masonry,
        VoxelBlocks.Metal or VoxelBlocks.TeamOne or VoxelBlocks.TeamTwo
            or VoxelBlocks.TeamOneDark or VoxelBlocks.TeamTwoDark => HitSurface.Metal,
        VoxelBlocks.Rust => HitSurface.Rust,
        VoxelBlocks.Tech => HitSurface.Tech,
        _ => HitSurface.Default,
    };

    internal void OnPelletHits(System.Collections.Generic.IReadOnlyList<(RaycastHit hit, float radius)> hits,
        Vector3 direction, CharacterHealth attacker, float hitImpulse)
    {
        var (firstHit, firstRadius) = hits[0];
        if (hits.Count == 1)
        {
            OnShot(firstHit, direction, 0f, attacker, firstRadius, hitImpulse);
            return;
        }

        miner = attacker.GetComponent<Backpack>();
        using var lease = UnityEngine.Pool.ListPool<VoxelFragment>.Get(out var struckPieces);
        try
        {
            arena.ExcavatePelletHits(hits, struckPieces);
        }
        finally
        {
            miner = null;
        }
        VoxelFragment.PushNearest(struckPieces, firstHit.point, direction * hitImpulse);
    }

    public bool OnShot(RaycastHit hit, Vector3 direction, float damage, CharacterHealth attacker, float shotRadius = 0f, float hitImpulse = 0f)
    {
        // Центр чуть внутри поверхности, чтобы пуля выбивала грань, в которую попала, а не воздух перед ней
        var center = hit.point - hit.normal * (arena.VoxelSize * 0.5f);
        miner = attacker != null ? attacker.GetComponent<Backpack>() : null;
        float radius = shotRadius > 0f ? shotRadius : craterRadiusInVoxels;
        using var lease = UnityEngine.Pool.ListPool<VoxelFragment>.Get(out var struckPieces);
        try
        {
            arena.Explode(center, radius * arena.VoxelSize, struckPieces: struckPieces);
        }
        finally
        {
            miner = null;
        }
        VoxelFragment.PushNearest(struckPieces, hit.point, direction * hitImpulse);
        return false;
    }
}
