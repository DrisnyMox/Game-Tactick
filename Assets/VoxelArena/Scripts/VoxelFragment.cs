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
    NativeReference<float3> centerOfMass;
    NativeReference<Bounds> meshBounds;
    JobHandle build;
    Mesh.MeshDataArray meshData;
    bool building;
    readonly List<BoxCollider> boxes = new();
    readonly List<VoxelArena.RemovedVoxel> removed = new();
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
            cells = cells.AsArray(), faceSlots = arena.FaceSlots, layout = arena.FragmentLayout,
            mesh = meshData[0], boxes = shapes, center = centerOfMass, bounds = meshBounds, size = arena.VoxelSize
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
        float size = arena.VoxelSize;
        body.mass = cells.Length * size * size * size * 1000f;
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
        ApplyDamage(damageJob, hit.point, 1f, pose);
        return false;
    }

    internal int Carve(Vector3 center, float radius, float power)
    {
        var pose = GridPose;
        var local = LocalPoint(pose, center);
        if (mesh.bounds.SqrDistance(local) > radius * radius) return 0;
        float r = radius / arena.VoxelSize;
        return ApplyDamage(new VoxelFragmentDamageJob { center = (float3)local / arena.VoxelSize, radiusSq = r * r }, center, power, pose);
    }

    int ApplyDamage(VoxelFragmentDamageJob damage, Vector3 center, float power, Pose pose)
    {
        using var cut = new NativeList<VoxelArena.RemovedVoxel>(Allocator.TempJob);
        using var survivors = new NativeList<VoxelArena.RemovedVoxel>(cells.Length, Allocator.TempJob);
        using var ends = new NativeList<int>(Allocator.TempJob);
        damage.cells = cells.AsArray();
        damage.removed = cut;
        damage.survivors = survivors;
        damage.ends = ends;
        damage.Schedule().Complete();
        if (cut.IsEmpty) return 0;
        removed.Clear();
        foreach (var voxel in cut) removed.Add(voxel);
        arena.ReportDamage(center, removed, Matrix4x4.TRS(pose.position, pose.rotation, Vector3.one), power);
        if (ends.IsEmpty)
        {
            arena.RetireFragment(this);
            return cut.Length;
        }

        var oldCenter = body.worldCenterOfMass;
        var velocity = body.linearVelocity;
        var spin = body.angularVelocity;
        splitPieces.Clear();
        var blocks = survivors.AsArray();
        ScheduleRebuild(blocks.GetSubArray(0, ends[0]));
        splitPieces.Add(this);
        for (int i = 1; i < ends.Length; i++)
        {
            var part = blocks.GetSubArray(ends[i - 1], ends[i] - ends[i - 1]);
            splitPieces.Add(arena.SpawnFragment(part, pose.position, pose.rotation));
        }
        JobHandle.ScheduleBatchedJobs();
        foreach (var piece in splitPieces)
        {
            piece.FinishRebuild();
            var target = piece.body;
            target.angularVelocity = spin;
            target.linearVelocity = velocity + Vector3.Cross(spin, target.worldCenterOfMass - oldCenter);
        }
        splitPieces.Clear();
        return cut.Length;
    }
}
