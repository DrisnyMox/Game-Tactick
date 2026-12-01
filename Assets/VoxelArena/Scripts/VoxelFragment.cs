using System.Collections.Generic;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Собственная сетка подвижного тела. Джобы возвращают геометрию, здесь она передаётся Unity и PhysX.
/// При сильном ударе листья у точек касания рассыпаются: упавшее дерево ложится стволом, а не стоит на кроне.
/// </summary>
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
    int activeBoxCount;
    readonly List<VoxelFragment> splitPieces = new();
    internal int BoxCapacity => boxes.Count;
    // Одно падение даёт много касаний подряд: листья сминаются не чаще этого, с
    const float CrushInterval = 0.1f;
    const int MapCrushesPerHit = 4;
    Vector3 lastVelocity, lastSpin;
    float nextCrush;
    bool hasLeaves;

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

    internal void Reuse(NativeArray<VoxelArena.RemovedVoxel> blocks)
    {
        // Сбрасываем состояние прошлого тела из пула до запуска сборки новой геометрии.
        nextCrush = 0f;
        hasLeaves = false;
        lastVelocity = Vector3.zero;
        lastSpin = Vector3.zero;
        splitPieces.Clear();
        body.useGravity = true;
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
            BoxCollider box;
            if (i == boxes.Count)
            {
                box = gameObject.AddComponent<BoxCollider>();
                boxes.Add(box);
            }
            else
            {
                box = boxes[i];
            }
            box.center = shapes[i].center;
            box.size = shapes[i].size;
            if (!box.enabled)
                box.enabled = true;
        }
        // Лишние BoxCollider остаются выключенными для повторного использования без AddComponent/Destroy.
        for (int i = shapes.Length; i < boxes.Count; i++)
        {
            if (boxes[i].enabled)
                boxes[i].enabled = false;
        }
        activeBoxCount = shapes.Length;

        bool wasActive = gameObject.activeSelf;
        if (!wasActive)
        {
            gameObject.SetActive(true);
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
        }
        body.mass = massKg.Value;
        body.centerOfMass = centerOfMass.Value;
        body.ResetInertiaTensor();
        body.WakeUp();
        hasLeaves = false;
        foreach (var voxel in cells)
            if (IsLeaves(voxel.block)) { hasLeaves = true; break; }
        // Скорость до удара: новая часть раскола летит со скоростью, которую ей дал FinishSplit
        lastVelocity = body.linearVelocity;
        lastSpin = body.angularVelocity;
    }

    // Скорость тела до шага физики: в OnCollisionEnter она уже погашена ударом
    void FixedUpdate()
    {
        lastVelocity = body.linearVelocity;
        lastSpin = body.angularVelocity;
    }

    void OnCollisionEnter(Collision collision) => CrushLeaves(collision);

    // Смятые листья опускают тело на оставшиеся: новый удар часто идёт по тем же коллайдерам без нового Enter
    void OnCollisionStay(Collision collision) => CrushLeaves(collision);

    // Листва не держит упавшее дерево: при касании быстрее LeafCrushSpeed листья рассыпаются осколками,
    // у самого обломка и у листвы карты, о которую он ударился. Ствол и другие блоки не трогаются
    void CrushLeaves(Collision collision)
    {
        if (Time.time < nextCrush) return;
        float threshold = arena.LeafCrushSpeed;
        // Ни одна точка тела не движется быстрее порога: покоящиеся обломки выходят сразу
        if (lastVelocity.magnitude + lastSpin.magnitude * mesh.bounds.size.magnitude < threshold) return;
        var pose = GridPose;
        var com = body.worldCenterOfMass;
        var other = collision.rigidbody;
        float size = arena.VoxelSize;
        // Радиус смятия растёт как скорость удара: крона, ударившаяся с размаху, осыпается вокруг места удара,
        // лёгкое касание сминает слой у грани. PhysX касается коробки углами, а коробка склеена из многих вокселей,
        // поэтому кроме шара у точки сминается и вся ударившаяся грань коробки на ту же глубину
        var planes = new FixedList512Bytes<VoxelFragmentDamageJob.CrushPlane>();
        var inverse = Quaternion.Inverse(pose.rotation);
        Vector3 first = default;
        bool fast = false;
        int crushed = 0, mapCrushes = 0;
        for (int i = 0; i < collision.contactCount; i++)
        {
            var contact = collision.GetContact(i);
            var velocity = lastVelocity + Vector3.Cross(lastSpin, contact.point - com);
            if (other != null) velocity -= other.GetPointVelocity(contact.point);
            float speed = Mathf.Abs(Vector3.Dot(velocity, contact.normal));
            if (speed < threshold) continue;
            if (!fast) first = contact.point;
            fast = true;
            float radius = Mathf.Min(arena.LeafCrushMaxRadius, arena.LeafCrushRadius * speed / threshold);
            if (hasLeaves)
            {
                var box = (BoxCollider)contact.thisCollider;
                float r = radius / size;
                var place = new VoxelFragmentDamageJob.CrushPlane
                {
                    point = (float3)LocalPoint(pose, contact.point) / size, normal = inverse * contact.normal,
                    min = (float3)(box.center - box.size * 0.5f) / size, max = (float3)(box.center + box.size * 0.5f) / size,
                    radiusSq = r * r
                };
                // Одна коробка — одно место удара, с самым сильным касанием
                int known = -1;
                for (int j = 0; j < planes.Length; j++)
                    if (planes[j].min.Equals(place.min)) known = j;
                if (known < 0 && planes.Length < planes.Capacity) planes.Add(place);
                else if (known >= 0 && planes[known].radiusSq < place.radiusSq) planes[known] = place;
            }
            // Листва карты: у неё нет своего тела и своего удара. Обломки сминают свою листву сами
            // Касаний бывает десятки, на каждое — выемка с пересборкой чанков: хватает нескольких
            if (other == null && mapCrushes < MapCrushesPerHit && contact.otherCollider.GetComponentInParent<VoxelArena>() == arena)
            {
                mapCrushes++;
                crushed += arena.CrushLeaves(contact.point, radius);
            }
        }
        if (planes.Length > 0)
        {
            using var work = new PendingDamage(this, new VoxelFragmentDamageJob
            {
                leavesOnly = true, planes = planes
            }, pose);
            work.PrepareGeometry();
            work.ApplyGeometry();
            crushed += work.Report(first, 1f);
        }
        if (crushed > 0) nextCrush = Time.time + CrushInterval;
    }

    static bool IsLeaves(byte block) => block == VoxelBlocks.Leaves || block == VoxelBlocks.LeavesAlt;

    internal void CancelPendingBuild()
    {
        if (!building) return;
        build.Complete();
        meshData.Dispose();
        building = false;
    }

    internal void DisposeResources()
    {
        CancelPendingBuild();
        if (cells.IsCreated) cells.Dispose();
        if (shapes.IsCreated) shapes.Dispose();
        if (meshBounds.IsCreated) meshBounds.Dispose();
        if (massKg.IsCreated) massKg.Dispose();
        if (centerOfMass.IsCreated) centerOfMass.Dispose();
        cells = default;
        shapes = default;
        meshBounds = default;
        massKg = default;
        centerOfMass = default;
        if (mesh != null)
        {
            Destroy(mesh);
            mesh = null;
        }
    }

    void OnDestroy() => DisposeResources();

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

    public bool OnShot(RaycastHit hit, Vector3 direction, float damage, CharacterHealth attacker, float shotRadius = 0f, float hitImpulse = 0f)
    {
        var pose = GridPose;
        int index = HitIndex(hit, pose);
        if (index < 0) return false;
        var voxel = cells[index];
        var pack = attacker != null ? attacker.GetComponent<Backpack>() : null;
        var damageJob = new VoxelFragmentDamageJob
        {
            single = shotRadius <= 0f, hit = voxel.cell,
            center = shotRadius > 0f ? (float3)voxel.cell + 0.5f : (float3)LocalPoint(pose, hit.point) / arena.VoxelSize, radiusSq = shotRadius * shotRadius
        };
        using var work = new PendingDamage(this, damageJob, pose);
        work.PrepareGeometry();
        using var lease = UnityEngine.Pool.ListPool<VoxelFragment>.Get(out var struckPieces);
        work.ApplyGeometry(struckPieces);
        PushNearest(struckPieces, hit.point, direction * hitImpulse);
        work.Report(hit.point, 1f, pack);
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

        internal void ApplyGeometry(List<VoxelFragment> struckPieces = null)
        {
            if (job.removed.IsEmpty) return;
            if (job.ends.IsEmpty) source.arena.RetireFragment(source);
            else
            {
                struckPieces?.AddRange(source.splitPieces);
                source.FinishSplit(oldCenter, velocity, spin);
            }
        }

        internal int Report(Vector3 center, float power, Backpack miner = null)
        {
            if (miner != null)
                foreach (var voxel in job.removed) miner.Mine(voxel.block);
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

    // Один выстрел толкает ближайший уцелевший кусок в точке на его поверхности.
    internal static void PushNearest(List<VoxelFragment> pieces, Vector3 hit, Vector3 impulse)
    {
        if (impulse == Vector3.zero) return;
        Rigidbody target = null;
        Vector3 contact = default;
        float nearest = float.PositiveInfinity;
        foreach (var piece in pieces)
        {
            for (int i = 0; i < piece.activeBoxCount; i++)
            {
                var point = ClosestPoint(piece.body, piece.boxes[i], hit);
                float distance = (point - hit).sqrMagnitude;
                if (distance >= nearest) continue;
                nearest = distance;
                contact = point;
                target = piece.body;
            }
        }
        if (target == null) return;
        // hitImpulse задаёт прибавку скорости куску массой 12 кг. Тяжёлые куски сдвигаются слабее.
        const float referenceMass = 12f;
        float speedScale = Mathf.Min(1f, Mathf.Pow(referenceMass / target.mass, 1f / 3f));
        target.AddForceAtPosition(impulse * (target.mass * speedScale), contact, ForceMode.Impulse);
    }

    internal static Vector3 ClosestPoint(Rigidbody body, BoxCollider box, Vector3 world)
    {
        var rotation = body.rotation.normalized;
        var local = Quaternion.Inverse(rotation) * (world - body.position);
        var half = box.size * 0.5f;
        local = Vector3.Max(box.center - half, Vector3.Min(box.center + half, local));
        return body.position + rotation * local;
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
            piece.lastVelocity = target.linearVelocity;
            piece.lastSpin = target.angularVelocity;
        }
        splitPieces.Clear();
    }
}
