using Unity.Collections;
using Unity.Jobs;
using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

/// <summary>Связность твёрдых вокселей после выемки и переход от статической карты к отдельным телам.</summary>
public partial class VoxelArena
{
    const int MaxPooledFragments = 256;
    const int LargeFragmentCellThreshold = 12;

    readonly List<VoxelFragment> fragments = new();
    readonly List<VoxelFragment> fragmentPool = new();
    readonly HashSet<VoxelFragment> nearbyFragments = new();
    Collider[] nearbyColliders = new Collider[32];
    VoxelSupportJob support;
    NativeList<int3> requestedCells;
    NativeReference<int3x2> excavationBounds;
    // Воксели, которые после выемки залила вода
    NativeList<int3> flooded;

    internal NativeArray<byte> FaceSlots => faceColors;
    internal NativeArray<float> BlockDensities => blockDensities;
    internal NativeArray<UnityEngine.Rendering.VertexAttributeDescriptor> FragmentLayout => colorLayout;

    void CreateSupportBuffers()
    {
        requestedCells = new NativeList<int3>(Allocator.Persistent);
        excavationBounds = new NativeReference<int3x2>(Allocator.Persistent);
        flooded = new NativeList<int3>(Allocator.Persistent);
        support = new VoxelSupportJob
        {
            voxels = voxels, dims = dims,
            removed = new(Allocator.Persistent), detached = new(Allocator.Persistent),
            origins = new(Allocator.Persistent), ends = new(Allocator.Persistent), dirty = new(Allocator.Persistent)
        };
    }

    void DisposeSupportBuffers()
    {
        foreach (var fragment in fragments)
            if (fragment != null) fragment.DisposeResources();
        foreach (var fragment in fragmentPool)
            if (fragment != null) fragment.DisposeResources();
        fragments.Clear();
        fragmentPool.Clear();
        excavationBounds.Dispose();
        flooded.Dispose();
        requestedCells.Dispose();
        support.removed.Dispose();
        support.detached.Dispose();
        support.origins.Dispose();
        support.ends.Dispose();
        support.dirty.Dispose();
    }

    /// <summary>Обломок улёгся (true) или снова сдвинулся, раскололся, исчез (false). По нему ArenaNavMesh вырезает завалы</summary>
    internal event System.Action<VoxelFragment, bool> FragmentRestChanged;

    internal void ReportRest(VoxelFragment fragment, bool resting) => FragmentRestChanged?.Invoke(fragment, resting);

    // Во время VoxelsRemoved координаты ячеек заданы в сетке того тела, которое получило урон.
    internal Matrix4x4 DamageFrame { get; private set; }

    internal void ReportDamage(Vector3 center, NativeArray<RemovedVoxel> removed, Matrix4x4 frame, float power)
    {
        DamageFrame = frame;
        DebrisPower = power;
        NativeVoxelsRemoved?.Invoke(center, removed);
        // Открытый API проб использует List. В игре обработчики читают исходный буфер джобы.
        if (VoxelsRemoved == null) return;
        removedVoxels.Clear();
        foreach (var voxel in removed) removedVoxels.Add(voxel);
        VoxelsRemoved.Invoke(center, removedVoxels);
    }

    /// <summary>Выбивает только листья карты в шаре: о них ударился обломок (VoxelFragment). Осколки — как от пули</summary>
    internal int CrushLeaves(Vector3 worldCenter, float worldRadius)
    {
        if (IsGenerating) return 0;
        float3 center = WorldToVoxel(worldCenter);
        float radius = worldRadius / voxelSize;
        int3 min = math.max((int3)math.floor(center - radius), new int3(0, 1, 0));
        int3 max = math.min((int3)math.ceil(center + radius), dims - 1);
        if (math.any(min > max)) return 0;
        var cut = new VoxelExcavationJob
        {
            center = center, radiusSq = radius * radius, min = min, max = max, maxDepth = int.MaxValue, leavesOnly = true
        };
        return Excavate(cut, worldCenter, 1f);
    }

    // Несколько дробин в статическую карту: выемка и проверка опоры проходят за одну пару джоб.
    internal void ExcavatePelletHits(IReadOnlyList<(RaycastHit hit, float radius)> hits, List<VoxelFragment> struckPieces)
    {
        if (IsGenerating)
            return;

        requestedCells.Clear();
        foreach (var (hit, radius) in hits)
        {
            float radiusSq = radius * radius;
            float3 center = WorldToVoxel(hit.point - hit.normal * (voxelSize * 0.5f));
            int3 min = math.max((int3)math.floor(center - radius), new int3(0, 1, 0));
            int3 max = math.min((int3)math.floor(center + radius), dims - 1);
            for (int y = min.y; y <= max.y; y++)
                for (int z = min.z; z <= max.z; z++)
                    for (int x = min.x; x <= max.x; x++)
                    {
                        var cell = new int3(x, y, z);
                        if (math.distancesq((float3)cell + 0.5f, center) > radiusSq)
                            continue;
                        byte block = GetBlock(cell);
                        if (block != VoxelBlocks.Air && !VoxelBlocks.IsIndestructible(block))
                            requestedCells.Add(cell);
                    }
        }
        if (!requestedCells.IsEmpty)
            Excavate(new VoxelExcavationJob { byList = true }, hits[0].hit.point, 1f, struckPieces, scattered: true);
    }

    int Excavate(VoxelExcavationJob cut, Vector3 worldCenter, float power, List<VoxelFragment> struckPieces = null,
        bool scattered = false)
    {
        support.removed.Clear();
        cut.voxels = voxels;
        cut.dims = dims;
        cut.columnHeight = columnHeight;
        cut.requested = requestedCells;
        cut.removed = support.removed;
        cut.bounds = excavationBounds;
        support.detached.Clear();
        support.origins.Clear();
        support.ends.Clear();
        support.dirty.Clear();
        // Следующий выстрел в этом же кадре должен видеть уже изменённую сетку.
        // Вода — после опоры: место отделившегося обломка она тоже заливает.
        ScheduleFlood(support.Schedule(cut.Schedule())).Complete();
        int count = support.removed.Length;
        var range = excavationBounds.Value;
        if (scattered)
        {
            // Дробины могут попасть в разные укрытия. Между ними нечего перестраивать.
            foreach (var voxel in support.removed)
                MarkVoxelRangeDirty(voxel.cell, voxel.cell);
        }
        else if (count != 0 || (cut.byList && math.all(range.c0 <= range.c1)))
            MarkVoxelRangeDirty(range.c0, range.c1);
        if (count == 0) return 0;
        if (!flooded.IsEmpty) MarkFlooded(scattered);
        if (!support.ends.IsEmpty) DetachUnsupported(struckPieces);
        if (cut.byList && !scattered) worldCenter = VoxelToWorld((float3)(range.c0 + range.c1 + 1) * 0.5f);
        ReportDamage(worldCenter, support.removed.AsArray(), Matrix4x4.Translate(transform.position), power);
        return count;
    }

    JobHandle ScheduleFlood(JobHandle after)
    {
        flooded.Clear();
        return new WaterFloodJob
        {
            voxels = voxels,
            columnHeight = columnHeight,
            dims = dims,
            // Раскладки нет, пока карту ни разу не генерировали (пробы заполняют воксели сами)
            seaTop = Layout != null && Layout.seaLevel > 0 ? Layout.seaLevel * cellVoxels - Layout.waterDropVoxels : 0,
            removed = support.removed,
            detached = support.detached,
            origins = support.origins,
            ends = support.ends,
            flooded = flooded,
            depth = waterMap.Depth,
            top = waterMap.Top,
        }.Schedule(after);
    }

    void MarkFlooded(bool scattered)
    {
        int3 min = int.MaxValue, max = int.MinValue;
        foreach (var cell in flooded)
        {
            min = math.min(min, cell);
            max = math.max(max, cell);
            if (scattered) MarkVoxelRangeDirty(cell, cell);
        }
        if (!scattered) MarkVoxelRangeDirty(min, max);
        waterMap.MarkFlooded(min.xz, max.xz);
    }

    void DetachUnsupported(List<VoxelFragment> struckPieces)
    {
        int firstFragment = fragments.Count;
        int start = 0;
        for (int i = 0; i < support.ends.Length; i++)
        {
            int end = support.ends[i];
            SpawnFragment(support.detached.AsArray().GetSubArray(start, end - start), VoxelToWorld(support.origins[i]), Quaternion.identity);
            start = end;
        }
        // Пока джобы строят подвижные тела, убираем их объём из статических коллайдеров: иначе PhysX вытолкнет тело
        // из земли. Сразу строятся только эти чанки, остальная воронка и склейка узлов — пачками (MeshPack).
        JobHandle.ScheduleBatchedJobs();
        rebuilding.Clear();
        foreach (int index in support.dirty)
        {
            // Где именно в чанке стояло отделившееся тело, поиск опоры не сообщает: изменённым считается весь
            MarkChunkDirty(index);
            TakeForRebuild(index);
        }
        RebuildNow();
        for (int i = firstFragment; i < fragments.Count; i++)
        {
            fragments[i].FinishRebuild();
            struckPieces?.Add(fragments[i]);
        }
    }

    internal VoxelFragment SpawnFragment(NativeArray<RemovedVoxel> cells, Vector3 origin, Quaternion rotation)
    {
        if (TryTakePooledFragment(cells.Length, out var fragment))
        {
            fragment.gameObject.layer = gameObject.layer;
            // Ставим в конец детей арены, как только что созданный объект.
            fragment.transform.SetAsLastSibling();
            fragment.transform.SetPositionAndRotation(origin, rotation);
            fragment.Reuse(cells);
        }
        else
        {
            var root = new GameObject("Voxel Fragment");
            // Выключенным добавляем Rigidbody, Mesh и все BoxCollider до первого включения в сцену,
            // чтобы PhysX не перестраивал тело и broadphase на каждом коллайдере поштучно.
            root.SetActive(false);
            root.layer = gameObject.layer;
            root.transform.SetParent(transform, false);
            root.transform.SetPositionAndRotation(origin, rotation);
            fragment = root.AddComponent<VoxelFragment>();
            fragment.Initialize(this, cells);
        }
        fragments.Add(fragment);
        return fragment;
    }

    bool TryTakePooledFragment(int cellCount, out VoxelFragment fragment)
    {
        if (fragmentPool.Count == 0)
        {
            fragment = null;
            return false;
        }
        // Мелким кускам отдаём контейнер с минимумом коробок, чтобы крупные заготовки деревьев не тратились на одиночные блоки.
        int best = FindPoolIndexByCapacity(cellCount > LargeFragmentCellThreshold);
        int last = fragmentPool.Count - 1;
        fragment = fragmentPool[best];
        fragmentPool[best] = fragmentPool[last];
        fragmentPool.RemoveAt(last);
        return true;
    }

    int FindPoolIndexByCapacity(bool preferMax)
    {
        int best = 0;
        int bestBoxes = fragmentPool[0].BoxCapacity;
        for (int i = 1; i < fragmentPool.Count; i++)
        {
            int capacity = fragmentPool[i].BoxCapacity;
            if (preferMax ? capacity > bestBoxes : capacity < bestBoxes)
            {
                best = i;
                bestBoxes = capacity;
            }
        }
        return best;
    }

    internal void RetireFragment(VoxelFragment fragment)
    {
        if (!fragments.Remove(fragment))
            return;
        fragment.StopResting();
        fragment.CancelPendingBuild();
        fragment.gameObject.SetActive(false);
        if (fragmentPool.Count < MaxPooledFragments)
        {
            fragmentPool.Add(fragment);
            return;
        }
        // При заполнении пула вытесняем контейнер с наименьшим числом коллайдеров, сохраняя крупные.
        int smallest = FindPoolIndexByCapacity(false);
        if (fragment.BoxCapacity > fragmentPool[smallest].BoxCapacity)
        {
            var evicted = fragmentPool[smallest];
            fragmentPool[smallest] = fragment;
            Destroy(evicted.gameObject);
            return;
        }
        Destroy(fragment.gameObject);
    }

    void ClearFragments()
    {
        for (int i = fragments.Count - 1; i >= 0; i--)
            RetireFragment(fragments[i]);
    }

    int DamageFragments(Vector3 center, float radius, float power, List<VoxelFragment> struckPieces)
    {
        if (fragments.Count == 0) return 0;
        // Снимок до повреждения: составное тело обрабатывается один раз, его новые части — со следующего удара.
        int count = PhysicsHits.OverlapSphere(gameObject.scene.GetPhysicsScene(), center, radius, 1 << gameObject.layer, ref nearbyColliders);
        for (int i = 0; i < count; i++)
        {
            var body = nearbyColliders[i].attachedRigidbody;
            nearbyColliders[i] = null;
            if (body != null && body.TryGetComponent<VoxelFragment>(out var fragment) && fragment.Owner == this)
                nearbyFragments.Add(fragment);
        }
        using var lease = UnityEngine.Pool.ListPool<VoxelFragment.PendingDamage>.Get(out var hits);
        try
        {
            foreach (var fragment in nearbyFragments)
                if (fragment.TryScheduleDamage(center, radius, out var work)) hits.Add(work);
            nearbyFragments.Clear();
            if (hits.Count == 0) return 0;
            JobHandle.ScheduleBatchedJobs();
            foreach (var hit in hits) hit.PrepareGeometry();
            JobHandle.ScheduleBatchedJobs();
            foreach (var hit in hits) hit.ApplyGeometry(struckPieces);
            int removed = 0;
            foreach (var hit in hits) removed += hit.Report(center, power);
            return removed;
        }
        finally
        {
            nearbyFragments.Clear();
            foreach (var hit in hits) hit.Dispose();
        }
    }
}
