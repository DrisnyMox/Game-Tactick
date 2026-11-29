using System.Collections.Generic;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>Собственная сетка подвижного тела. Джобы возвращают геометрию, здесь она передаётся Unity и PhysX.</summary>
[RequireComponent(typeof(Rigidbody), typeof(MeshFilter), typeof(MeshRenderer))]
public sealed class VoxelFragment : MonoBehaviour, IShootable
{
    VoxelArena arena;
    internal VoxelArena Owner => arena;
    Rigidbody body;
    Mesh mesh;
    NativeList<VoxelArena.RemovedVoxel> cells;
    NativeList<Bounds> shapes;
    NativeReference<float> massKg;
    NativeReference<float3> centerOfMass;
    NativeReference<Bounds> meshBounds;
    JobHandle build;
    Mesh.MeshDataArray meshData;
    bool building;
    readonly List<BoxCollider> boxes = new();
    readonly List<VoxelFragment> splitPieces = new();

    internal void Initialize(VoxelArena owner, NativeArray<VoxelArena.RemovedVoxel> blocks)
    {
        arena = owner;
        body = GetComponent<Rigidbody>();
        body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
        mesh = new Mesh { name = "Voxel Fragment" };
        GetComponent<MeshFilter>().sharedMesh = mesh;
        GetComponent<MeshRenderer>().sharedMaterial = owner.Material;
        cells = new NativeList<VoxelArena.RemovedVoxel>(blocks.Length, Allocator.Persistent);
        shapes = new NativeList<Bounds>(Allocator.Persistent);
        massKg = new NativeReference<float>(Allocator.Persistent);
        centerOfMass = new NativeReference<float3>(Allocator.Persistent);
        meshBounds = new NativeReference<Bounds>(Allocator.Persistent);
        ScheduleRebuild(blocks);
    }

    void ScheduleRebuild(NativeArray<VoxelArena.RemovedVoxel> blocks)
    {
        cells.Clear();
        cells.AddRange(blocks);
        shapes.Clear();
        meshData = Mesh.AllocateWritableMeshData(1);
        building = true;
        build = new VoxelFragmentGeometry
        {
            cells = cells.AsArray(), faceSlots = arena.FaceSlots, densities = arena.BlockDensities, layout = arena.FragmentLayout,
            mesh = meshData[0], boxes = shapes, mass = massKg, center = centerOfMass, bounds = meshBounds, size = arena.VoxelSize
        }.Schedule();
    }

    internal void FinishRebuild()
    {
        build.Complete();
        Mesh.ApplyAndDisposeWritableMeshData(meshData, mesh, MeshUpdateFlags.DontRecalculateBounds);
        building = false;
        mesh.bounds = meshBounds.Value;
        for (int i = 0; i < shapes.Length; i++)
        {
            if (i == boxes.Count) boxes.Add(gameObject.AddComponent<BoxCollider>());
            boxes[i].center = shapes[i].center;
            boxes[i].size = shapes[i].size;
        }
        for (int i = boxes.Count - 1; i >= shapes.Length; i--)
        {
            boxes[i].enabled = false;
            Destroy(boxes[i]);
            boxes.RemoveAt(i);
        }
        body.mass = massKg.Value;
        body.centerOfMass = centerOfMass.Value;
        body.ResetInertiaTensor();
        body.WakeUp();
    }

    void OnDestroy()
    {
        if (building)
        {
            build.Complete();
            meshData.Dispose();
        }
        if (cells.IsCreated) cells.Dispose();
        if (shapes.IsCreated) shapes.Dispose();
        if (meshBounds.IsCreated) meshBounds.Dispose();
        if (massKg.IsCreated) massKg.Dispose();
        if (centerOfMass.IsCreated) centerOfMass.Dispose();
        if (mesh != null) Destroy(mesh);
    }

    // Берём физическую позу: Transform может отставать на шаг. У поворота PhysX бывает
    // погрешность длины, которую Matrix4x4.TRS уже считает недопустимой.
    Pose GridPose => new(body.position, body.rotation.normalized);

    static Vector3 LocalPoint(Pose pose, Vector3 world) => Quaternion.Inverse(pose.rotation) * (world - pose.position);

    int HitIndex(RaycastHit hit, Pose pose)
    {
        var local = LocalPoint(pose, hit.point - hit.normal * (0.01f * arena.VoxelSize));
        float size = arena.VoxelSize;
        int3 cell = (int3)math.floor((float3)local / size);
        // На верхней границе по касательной Floor может выбрать соседнюю пустую клетку.
        // Каждая физическая коробка целиком заполнена вокселями и точно указывает, по какую сторону был удар.
        if (hit.collider is BoxCollider box)
        {
            float3 center = box.center, half = (float3)box.size * 0.5f;
            var min = (int3)math.round((center - half) / size);
            var max = (int3)math.round((center + half) / size) - 1;
            cell = math.clamp(cell, min, max);
        }
        var key = new VoxelArena.RemovedVoxel { cell = cell };
        return cells.AsArray().BinarySearch(key, new VoxelFragmentGeometry.Order());
    }

    public HitSurface SurfaceAt(RaycastHit hit)
    {
        int index = HitIndex(hit, GridPose);
        return VoxelArenaShootable.BlockSurface(index < 0 ? VoxelBlocks.Air : cells[index].block);
    }

    public bool OnShot(RaycastHit hit, Vector3 direction, float damage, CharacterHealth attacker)
    {
        var pose = GridPose;
        int index = HitIndex(hit, pose);
        if (index < 0) return false;
        var voxel = cells[index];
        if (attacker != null && attacker.TryGetComponent<Backpack>(out var pack)) pack.Mine(voxel.block);
        var damageJob = new VoxelFragmentDamageJob
        {
            single = true, hit = voxel.cell, center = (float3)LocalPoint(pose, hit.point) / arena.VoxelSize
        };
        using var work = new PendingDamage(this, damageJob, pose);
        work.PrepareGeometry();
        work.ApplyGeometry();
        work.Report(hit.point, 1f);
        return false;
    }

    internal bool TryScheduleDamage(Vector3 center, float radius, out PendingDamage work)
    {
        var pose = GridPose;
        var local = LocalPoint(pose, center);
        if (mesh.bounds.SqrDistance(local) > radius * radius)
        {
            work = default;
            return false;
        }
        float r = radius / arena.VoxelSize;
        work = new PendingDamage(this, new VoxelFragmentDamageJob
        {
            center = (float3)local / arena.VoxelSize, radiusSq = r * r
        }, pose);
        return true;
    }

    // У каждого затронутого тела свои выходные буферы. Они живут до применения геометрии и уведомления о добыче.
    internal struct PendingDamage : System.IDisposable
    {
        readonly VoxelFragment source;
        readonly Pose pose;
        readonly Vector3 oldCenter, velocity, spin;
        VoxelFragmentDamageJob job;
        JobHandle handle;

        internal PendingDamage(VoxelFragment source, VoxelFragmentDamageJob damage, Pose pose)
        {
            this.source = source;
            this.pose = pose;
            oldCenter = source.body.worldCenterOfMass;
            velocity = source.body.linearVelocity;
            spin = source.body.angularVelocity;
            handle = default;
            job = damage;
            try
            {
                job.cells = source.cells.AsArray();
                job.removed = new NativeList<VoxelArena.RemovedVoxel>(Allocator.TempJob);
                job.survivors = new NativeList<VoxelArena.RemovedVoxel>(job.cells.Length, Allocator.TempJob);
                job.ends = new NativeList<int>(Allocator.TempJob);
                handle = job.Schedule();
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        internal void PrepareGeometry()
        {
            handle.Complete();
            if (!job.removed.IsEmpty && !job.ends.IsEmpty)
                source.ScheduleSplit(job.survivors.AsArray(), job.ends, pose);
        }

        internal void ApplyGeometry()
        {
            if (job.removed.IsEmpty) return;
            if (job.ends.IsEmpty) source.arena.RetireFragment(source);
            else source.FinishSplit(oldCenter, velocity, spin);
        }

        internal int Report(Vector3 center, float power)
        {
            if (!job.removed.IsEmpty)
                source.arena.ReportDamage(center, job.removed.AsArray(), Matrix4x4.TRS(pose.position, pose.rotation, Vector3.one), power);
            return job.removed.Length;
        }

        public void Dispose()
        {
            handle.Complete();
            if (job.removed.IsCreated) job.removed.Dispose();
            if (job.survivors.IsCreated) job.survivors.Dispose();
            if (job.ends.IsCreated) job.ends.Dispose();
        }
    }

    void ScheduleSplit(NativeArray<VoxelArena.RemovedVoxel> blocks, NativeList<int> ends, Pose pose)
    {
        splitPieces.Clear();
        ScheduleRebuild(blocks.GetSubArray(0, ends[0]));
        splitPieces.Add(this);
        for (int i = 1; i < ends.Length; i++)
        {
            var part = blocks.GetSubArray(ends[i - 1], ends[i] - ends[i - 1]);
            splitPieces.Add(arena.SpawnFragment(part, pose.position, pose.rotation));
        }
    }

    void FinishSplit(Vector3 oldCenter, Vector3 velocity, Vector3 spin)
    {
        foreach (var piece in splitPieces)
        {
            piece.FinishRebuild();
            var target = piece.body;
            target.angularVelocity = spin;
            target.linearVelocity = velocity + Vector3.Cross(spin, target.worldCenterOfMass - oldCenter);
        }
        splitPieces.Clear();
    }
}
