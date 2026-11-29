using Unity.Collections;
using Unity.Jobs;
using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

/// <summary>Связность твёрдых вокселей после выемки и переход от статической карты к отдельным телам.</summary>
public partial class VoxelArena
{
    readonly List<VoxelFragment> fragments = new();
    readonly HashSet<VoxelFragment> nearbyFragments = new();
    Collider[] nearbyColliders = new Collider[32];
    VoxelSupportJob support;

    internal NativeArray<byte> FaceSlots => faceColors;
    internal NativeArray<UnityEngine.Rendering.VertexAttributeDescriptor> FragmentLayout => colorLayout;

    void CreateSupportBuffers()
    {
        support = new VoxelSupportJob
        {
            voxels = voxels, dims = dims,
            removed = new(Allocator.Persistent), detached = new(Allocator.Persistent),
            origins = new(Allocator.Persistent), ends = new(Allocator.Persistent), dirty = new(Allocator.Persistent)
        };
    }

    void DisposeSupportBuffers()
    {
        support.removed.Dispose();
        support.detached.Dispose();
        support.origins.Dispose();
        support.ends.Dispose();
        support.dirty.Dispose();
    }

    // Во время VoxelsRemoved координаты ячеек заданы в сетке того тела, которое получило урон.
    internal Matrix4x4 DamageFrame { get; private set; }

    internal void ReportDamage(Vector3 center, List<RemovedVoxel> removed, Matrix4x4 frame, float power)
    {
        DamageFrame = frame;
        DebrisPower = power;
        VoxelsRemoved?.Invoke(center, removed);
    }

    void DetachUnsupported()
    {
        support.removed.Clear();
        foreach (var voxel in removedVoxels) support.removed.Add(voxel);
        support.detached.Clear();
        support.origins.Clear();
        support.ends.Clear();
        support.dirty.Clear();
        // Следующий выстрел в этом же кадре должен видеть уже изменённую сетку.
        support.Schedule().Complete();
        if (support.ends.IsEmpty) return;
        foreach (int index in support.dirty) MarkChunkDirty(index);
        int firstFragment = fragments.Count;
        int start = 0;
        for (int i = 0; i < support.ends.Length; i++)
        {
            int end = support.ends[i];
            SpawnFragment(support.detached.AsArray().GetSubArray(start, end - start), VoxelToWorld(support.origins[i]), Quaternion.identity);
            start = end;
        }
        // Пока джобы строят подвижные тела, убираем их объём из статических коллайдеров.
        JobHandle.ScheduleBatchedJobs();
        RebuildDirtyChunks();
        for (int i = firstFragment; i < fragments.Count; i++)
            fragments[i].FinishRebuild();
    }

    internal VoxelFragment SpawnFragment(NativeArray<RemovedVoxel> cells, Vector3 origin, Quaternion rotation)
    {
        var root = new GameObject("Voxel Fragment");
        root.layer = gameObject.layer;
        root.transform.SetParent(transform, true);
        root.transform.SetPositionAndRotation(origin, rotation);
        var fragment = root.AddComponent<VoxelFragment>();
        fragment.Initialize(this, cells);
        fragments.Add(fragment);
        return fragment;
    }

    internal void RetireFragment(VoxelFragment fragment)
    {
        fragments.Remove(fragment);
        fragment.gameObject.SetActive(false);
        Destroy(fragment.gameObject);
    }

    void ClearFragments()
    {
        for (int i = fragments.Count - 1; i >= 0; i--)
            RetireFragment(fragments[i]);
    }

    int DamageFragments(Vector3 center, float radius, float power)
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
        int removed = 0;
        try
        {
            foreach (var fragment in nearbyFragments)
                removed += fragment.Carve(center, radius, power);
        }
        finally
        {
            nearbyFragments.Clear();
        }
        return removed;
    }
}
