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
    float nextImpactSound;
    // У листвы своя пауза: крона бьётся много раз подряд, и общая пауза обломка глушила эти удары.
    float nextLeafSound;
    // Удар сильнее прошлого звука листвы проходит и во время паузы: крона ложится сначала краем, потом всей массой.
    float lastLeafEnergy;
    // Контакты с соседними вокселями при перекате принадлежат одному падению.
    bool timberLanded;
    float unsupportedDrop;
    bool hasLeaves;
    bool hasHeavyTimber;
    Vector3 timberAxis;
    // Точки тела у воды: длинный ствол ложится на неё по очереди всей длиной, а не одним всплеском посередине
    const int MaxWaterPoints = 8;
    const float WaterPointStep = 0.7f;
    struct WaterPoint { public Vector3 local; public float radius; public WaterContact contact; }
    readonly WaterPoint[] waterPoints = new WaterPoint[MaxWaterPoints];
    int waterPointCount;
    // Размер всего обломка для звука всплеска: иначе конец ствола звучал бы как камешек
    float waterSize;

    // Обломок лежит, если столько секунд почти не двигался. Сдвинулся или повернулся сильнее — уже не лежит
    const float RestDelay = 0.5f, RestSpeed = 0.2f;
    const float RestShift = 0.15f, RestTurn = 4f;
    float stillTime;
    Pose restPose;
    /// <summary>Обломок улёгся и с тех пор не сдвинулся</summary>
    internal bool Resting { get; private set; }
    /// <summary>Коробки, которые вместе точно покрывают блоки обломка, и их общие границы: в осях обломка, м</summary>
    internal NativeArray<Bounds> Boxes => shapes.AsArray();
    internal Bounds LocalBounds => meshBounds.Value;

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
        nextImpactSound = 0f;
        nextLeafSound = 0f;
        lastLeafEnergy = 0f;
        timberLanded = false;
        unsupportedDrop = 0f;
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
        // Форма другая, а тело сейчас проснётся: уляжется — сообщит заново
        StopResting();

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
        UpdateImpactMaterials();
        UpdateWaterPoints();
        // Скорость до удара: новая часть раскола летит со скоростью, которую ей дал FinishSplit
        lastVelocity = body.linearVelocity;
        lastSpin = body.angularVelocity;
    }

    // Тело делится на куски вдоль самой длинной стороны, точка куска — середина его коробок
    void UpdateWaterPoints()
    {
        var bounds = mesh.bounds;
        var size = bounds.size;
        int axis = size.x >= size.y && size.x >= size.z ? 0 : size.y >= size.z ? 1 : 2;
        waterPointCount = Mathf.Clamp(Mathf.CeilToInt(size[axis] / WaterPointStep), 1, MaxWaterPoints);
        System.Span<float> volumes = stackalloc float[MaxWaterPoints];
        volumes.Clear();
        for (int i = 0; i < waterPointCount; i++)
            waterPoints[i] = default;
        foreach (var box in shapes)
        {
            // Ровный ствол — один длинный ящик: делим его по отрезкам, иначе за водой следила бы только середина
            float cell = size[axis] / waterPointCount;
            float from = box.center[axis] - box.size[axis] * 0.5f, to = from + box.size[axis];
            for (int slot = 0; slot < waterPointCount; slot++)
            {
                float start = Mathf.Max(from, bounds.min[axis] + cell * slot);
                float end = Mathf.Min(to, bounds.min[axis] + cell * (slot + 1));
                if (end - start < 1e-4f) continue;
                float volume = box.size.x * box.size.y * box.size.z * (end - start) / box.size[axis];
                var center = box.center;
                center[axis] = (start + end) * 0.5f;
                volumes[slot] += volume;
                waterPoints[slot].local += center * volume;
            }
        }
        float whole = 0f;
        for (int i = 0; i < waterPointCount; i++)
            whole += volumes[i];
        waterSize = Mathf.Pow(whole * 0.239f, 1f / 3f);
        int used = 0;
        for (int i = 0; i < waterPointCount; i++)
        {
            if (volumes[i] <= 0f) continue;
            // Радиус шара того же объёма: у пустотелой кроны он меньше её размаха, и всплеск по весу
            waterPoints[used++] = new WaterPoint
            {
                local = waterPoints[i].local / volumes[i], radius = Mathf.Pow(volumes[i] * 0.239f, 1f / 3f)
            };
        }
        waterPointCount = used;
    }

    void TrackWater()
    {
        if (WaterFx.Current is not { } fx || body.IsSleeping()) return;
        var pose = GridPose;
        for (int i = 0; i < waterPointCount; i++)
        {
            ref var point = ref waterPoints[i];
            point.contact.Track(fx, pose.position + pose.rotation * point.local, point.radius, Time.fixedDeltaTime, whole: waterSize);
        }
    }

    void UpdateImpactMaterials()
    {
        hasLeaves = false;
        int woodCells = 0;
        int3 min = int.MaxValue, max = int.MinValue;
        foreach (var voxel in cells)
        {
            hasLeaves |= IsLeaves(voxel.block);
            if (voxel.block != VoxelBlocks.Wood) continue;
            woodCells++;
            min = math.min(min, voxel.cell);
            max = math.max(max, voxel.cell);
        }
        float size = arena.VoxelSize;
        hasHeavyTimber = woodCells * arena.BlockDensities[VoxelBlocks.Wood] * size * size * size >= 100f;
        timberAxis = Vector3.zero;
        if (!hasHeavyTimber) return;
        // Для длинного ствола различаем касание торцом и падение всей длиной (включая наклонённые пальмы).
        int3 span = max - min + 1;
        if (span.y >= 1.5f * math.max(span.x, span.z)) timberAxis = Vector3.up;
        else if (span.x >= 1.5f * math.max(span.y, span.z)) timberAxis = Vector3.right;
        else if (span.z >= 1.5f * math.max(span.x, span.y)) timberAxis = Vector3.forward;
    }

    // Скорость тела до шага физики: в OnCollisionEnter она уже погашена ударом
    void FixedUpdate()
    {
        lastVelocity = body.linearVelocity;
        lastSpin = body.angularVelocity;
        TrackWater();
        TrackRest();
        if (timberLanded)
        {
            unsupportedDrop = lastVelocity.y < 0f ? unsupportedDrop - lastVelocity.y * Time.fixedDeltaTime : 0f;
            if (unsupportedDrop >= 0.75f) timberLanded = false;
        }
    }

    void TrackRest()
    {
        if (Resting)
        {
            if (body.IsSleeping()) return;
            if ((body.position - restPose.position).sqrMagnitude > RestShift * RestShift ||
                Quaternion.Angle(body.rotation, restPose.rotation) > RestTurn)
                StopResting();
            return;
        }
        bool still = lastVelocity.sqrMagnitude < RestSpeed * RestSpeed && lastSpin.sqrMagnitude < RestSpeed * RestSpeed;
        stillTime = still ? stillTime + Time.fixedDeltaTime : 0f;
        if (stillTime < RestDelay) return;
        Resting = true;
        restPose = GridPose;
        arena.ReportRest(this, true);
    }

    internal void StopResting()
    {
        stillTime = 0f;
        if (!Resting) return;
        Resting = false;
        arena.ReportRest(this, false);
    }

    void OnCollisionEnter(Collision collision)
    {
        // Смятие может тут же убрать касавшиеся блоки и вернуть тело в пул.
        PlayImpact(collision);
        CrushLeaves(collision);
    }

    void PlayImpact(Collision collision, bool staying = false)
    {
        if (timberLanded && unsupportedDrop > 0f)
        {
            for (int i = 0; i < collision.contactCount; i++)
            {
                if (collision.GetContact(i).normal.y <= 0.5f) continue;
                unsupportedDrop = 0f;
                break;
            }
        }
        var other = collision.rigidbody;
        VoxelFragment otherPiece = null;
        if (other != null) other.TryGetComponent(out otherPiece);
        bool ordinary = !staying && Time.time >= nextImpactSound;
        // Ствол стучит и о землю, и о другой обломок (упавший раньше ствол, груду камней), но не о персонажа.
        bool timber = hasHeavyTimber && !timberLanded && (other == null || otherPiece != null);
        // Для пробы разбираются и удары ствола, которые звук уже не дадут.
        bool watch = hasHeavyTimber && arena.TimberAudioLog != null;
        bool watchLeaves = arena.TimberAudioLog != null;
        bool leaves = hasLeaves && Time.time >= nextLeafSound;
        if ((!ordinary && !timber && !watch && !watchLeaves && !hasLeaves) || !arena.FragmentAudioEnabled) return;
        if (staying && lastVelocity.sqrMagnitude < 0.09f && lastSpin.sqrMagnitude < 0.0025f) return;

        float strongest = VoxelArena.MinImpactSpeed;
        ContactPoint hit = default;
        // Даже сравнительно медленный контакт тонного ствола несёт заметную энергию.
        float minTimberSpeed = Mathf.Max(0.45f, Mathf.Sqrt(140f / body.mass));
        float minCrownSpeed = Mathf.Max(0.85f, minTimberSpeed * 1.85f);
        float trunkSpeed = minTimberSpeed;
        float crownSpeed = minCrownSpeed;
        ContactPoint trunk = default, crown = default;
        var axis = body.rotation * timberAxis;
        // Только что срезанный ствол ещё стоит и оседает комлем на пенёк или склон: это не удар дерева о землю.
        bool upright = timberAxis != Vector3.zero && Mathf.Abs(axis.y) > 0.87f;
        float watchClosing = 0f, watchBroadside = 0f;
        float leafSpeed = 0f, leafSlow = 0f;
        ContactPoint leaf = default;
        HitSurface watchSurface = HitSurface.Default;
        for (int i = 0; i < collision.contactCount; i++)
        {
            var contact = collision.GetContact(i);
            // Конец опрокидывающейся балки может удариться быстрее её центра масс.
            var relative = PreviousPointVelocity(contact.point);
            if (otherPiece != null) relative -= otherPiece.PreviousPointVelocity(contact.point);
            else if (other != null) relative -= other.GetPointVelocity(contact.point);
            float closing = -Vector3.Dot(relative, contact.normal);
            if (hasLeaves && closing > leafSpeed && closing >= 1.25f && SurfaceAt(contact.point, -contact.normal, contact.thisCollider) == HitSurface.Foliage)
            {
                leafSpeed = closing;
                leaf = contact;
            }
            else if (watchLeaves && closing > leafSlow && closing >= 0.5f && SurfaceAt(contact.point, -contact.normal, contact.thisCollider) == HitSurface.Foliage)
                leafSlow = closing;
            if (watch && closing > watchClosing && contact.normal.y > 0.35f)
            {
                watchClosing = closing;
                watchBroadside = Mathf.InverseLerp(0.72f, 0.22f, Mathf.Abs(Vector3.Dot(axis, contact.normal)));
                watchSurface = SurfaceAt(contact.point, -contact.normal, contact.thisCollider);
            }
            if ((timber || watch) && closing > 0f && contact.normal.y > 0.35f)
            {
                // У опрокидывающегося дерева торец уже может стоять на песке. Импульс опоры учитывает
                // нагрузку на него, даже если сама точка почти остановилась, а ствол ещё падает.
                float woodSpeed = closing;
                bool droppingEndFirst = lastSpin.sqrMagnitude < 0.25f && -Vector3.Dot(lastVelocity, contact.normal) > 5f;
                float broadside = 1f;
                if (!droppingEndFirst)
                {
                    // Не жжём падение ствола на пеньке (< ~44°), но даём сработать и на умеренном наклоне о склон/куст.
                    broadside = upright ? 0f : Mathf.InverseLerp(0.72f, 0.22f, Mathf.Abs(Vector3.Dot(axis, contact.normal)));
                    float supportSpeed = Mathf.Abs(Vector3.Dot(collision.impulse, contact.normal)) / body.mass;
                    woodSpeed = Mathf.Max(closing, supportSpeed * broadside) * broadside;
                }
                bool broadsideCrown = timberAxis != Vector3.zero && !droppingEndFirst && broadside >= 0.22f;
                if (woodSpeed > trunkSpeed || (broadsideCrown && woodSpeed > crownSpeed))
                {
                    var contactSurface = SurfaceAt(contact.point, -contact.normal, contact.thisCollider);
                    if (contactSurface == HitSurface.Wood && woodSpeed > trunkSpeed)
                    {
                        trunkSpeed = woodSpeed;
                        trunk = contact;
                    }
                    else if (broadsideCrown && contactSurface == HitSurface.Foliage && woodSpeed > crownSpeed)
                    {
                        crownSpeed = woodSpeed;
                        crown = contact;
                    }
                }
            }
            float speed = Mathf.Max(Mathf.Abs(Vector3.Dot(relative, contact.normal)),
                Mathf.Abs(Vector3.Dot(collision.relativeVelocity, contact.normal)));
            if (speed <= strongest) continue;
            strongest = speed;
            hit = contact;
        }
        if (watch && (trunkSpeed > minTimberSpeed || crownSpeed > minCrownSpeed || watchClosing > (staying ? 1f : 0.3f)))
        {
            string tilt = timberAxis == Vector3.zero ? "без оси" : $"наклон {Mathf.Asin(Mathf.Abs(axis.y)) * Mathf.Rad2Deg:F0}°";
            arena.TimberAudioLog($"{Time.time:F2} ствол {GetEntityId()} {(staying ? "Stay" : "Enter")}" +
                $"{(timberLanded ? " (звук уже был)" : "")}{(other != null ? " о тело" : "")}: {tilt}, {body.mass:F0} кг, " +
                $"сильнейшее касание {watchClosing:F1} м/с по {watchSurface} (broadside {watchBroadside:F2}); " +
                $"ствол {trunkSpeed:F1} из {minTimberSpeed:F1}, крона {crownSpeed:F1} из {minCrownSpeed:F1}");
        }
        if (timber && trunkSpeed > minTimberSpeed) arena.TimberAudioLog?.Invoke("  касание стволом");
        else if (timber && crownSpeed > minCrownSpeed) arena.TimberAudioLog?.Invoke("  касание кроной");
        // Дерево, упавшее вне слышимости, своё отзвучало: иначе лежащий ствол стукнет потом, когда подойдёт игрок.
        if (timber && (trunkSpeed > minTimberSpeed || crownSpeed > minCrownSpeed)
            && !arena.InImpactRange(trunkSpeed > minTimberSpeed ? trunk.point : crown.point))
        {
            arena.TimberAudioLog?.Invoke($"  вне слышимости: падение засчитано без звука, до камеры {Vector3.Distance(Camera.main.transform.position, trunkSpeed > minTimberSpeed ? trunk.point : crown.point):F1} м");
            timberLanded = true;
            unsupportedDrop = 0f;
            return;
        }
        // Лёгкие динамические тела (граната, снаряд, кость рэгдолла) определяют энергию столкновения своей массой.
        float mass = other == null || other.isKinematic ? body.mass : Mathf.Min(body.mass, other.mass);
        // Каждый удар листвой звучит листвой, со своей короткой паузой: крона бьётся много раз подряд и оседает
        // на смятую листву без нового Enter.
        if (watchLeaves && leafSpeed == 0f && leafSlow > 0f)
            arena.TimberAudioLog($"{Time.time:F2}   листва молчит (слабее 1,25 м/с{(staying ? ", Stay" : "")}): касание листвой {leafSlow:F1} м/с, {body.mass:F0} кг, до камеры {Vector3.Distance(Camera.main.transform.position, body.worldCenterOfMass):F1} м");
        // Сила звука листвы перестаёт расти к 8 м/с. Выше бывают ложные скорости у только что отколотого куска,
        // они не должны перебивать настоящий удар кроны.
        float leafHit = Mathf.Min(leafSpeed, 8f);
        float leafEnergy = mass * leafHit * leafHit;
        if (leafSpeed > 0f)
        {
            if (!leaves && leafEnergy <= lastLeafEnergy * 2f) MissLeaves($"пауза листвы ещё {nextLeafSound - Time.time:F2} с");
            else if (staying && leafSpeed < 2f) MissLeaves("Stay слабее 2 м/с");
            else if (arena.TryPlayFragmentImpact(leaf.point, leaf.normal, leaf.otherCollider, HitSurface.Foliage, leafHit, mass))
            {
                nextLeafSound = Time.time + 0.12f;
                lastLeafEnergy = leafEnergy;
                // PhysX пришлёт то же столкновение и второму обломку.
                if (otherPiece != null) { otherPiece.nextLeafSound = nextLeafSound; otherPiece.lastLeafEnergy = lastLeafEnergy; }
            }
            else MissLeaves("отказ TryPlayFragmentImpact");
        }
        bool playedTimber = timber && trunkSpeed > minTimberSpeed
            && arena.TryPlayFragmentImpact(trunk.point, trunk.normal, trunk.otherCollider, HitSurface.Wood, trunkSpeed, body.mass, true);
        // Широкая крона пальмы часто смягчает удар раньше касания бревна: при падении плашмя на грунт озвучиваем посадку дерева.
        // О камень, дерево или другой обломок крона бьёт листвой: там звучит её обычный звук, а не удар ствола.
        bool playedByCrown = false;
        if (timber && !playedTimber && crownSpeed > minCrownSpeed
            && other == null && arena.IsSoftGround(crown.otherCollider, crown.point, crown.normal))
            playedTimber = playedByCrown = arena.TryPlayFragmentImpact(crown.point, crown.normal, crown.otherCollider, HitSurface.Wood, crownSpeed, body.mass, true, byCrown: true);
        if (playedTimber)
        {
            timberLanded = true;
            unsupportedDrop = 0f;
            // Удар стволом о грунт заменяет обычный звук этого касания, как было всегда.
            if (!playedByCrown && other == null && arena.IsSoftGround(trunk.otherCollider, trunk.point, trunk.normal))
            {
                nextImpactSound = Time.time + 0.45f;
                return;
            }
        }
        if (!ordinary || strongest <= VoxelArena.MinImpactSpeed) return;

        var material = SurfaceAt(hit.point, -hit.normal, hit.thisCollider);
        // Листва звучит выше, своим звуком.
        if (material == HitSurface.Foliage) return;
        if (arena.TryPlayFragmentImpact(hit.point, hit.normal, hit.otherCollider, material, strongest, mass))
        {
            nextImpactSound = Time.time + UnityEngine.Random.Range(0.22f, 0.34f);
            // PhysX пришлёт то же столкновение и второму обломку.
            if (otherPiece != null) otherPiece.nextImpactSound = nextImpactSound;
        }

        void MissLeaves(string why)
        {
            if (watchLeaves)
                arena.TimberAudioLog($"{Time.time:F2}   листва молчит ({why}): касание листвой {leafSpeed:F1} м/с, {body.mass:F0} кг, до камеры {Vector3.Distance(Camera.main.transform.position, leaf.point):F1} м");
        }
    }

    Vector3 PreviousPointVelocity(Vector3 point) => lastVelocity + Vector3.Cross(lastSpin, point - body.worldCenterOfMass);

    // Смятые листья опускают тело на оставшиеся: новый удар часто идёт по тем же коллайдерам без нового Enter
    void OnCollisionStay(Collision collision)
    {
        // Крона часто касается чанка первой. Когда на тот же чанк ложится ствол или крона оседает на смятую листву, нового Enter может не быть.
        if (hasHeavyTimber || hasLeaves) PlayImpact(collision, true);
        CrushLeaves(collision);
    }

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
    internal Pose GridPose => new(body.position, body.rotation.normalized);

    static Vector3 LocalPoint(Pose pose, Vector3 world) => Quaternion.Inverse(pose.rotation) * (world - pose.position);

    int HitIndex(Vector3 point, Vector3 normal, Collider collider, Pose pose)
    {
        var local = LocalPoint(pose, point - normal * (0.01f * arena.VoxelSize));
        float size = arena.VoxelSize;
        int3 cell = (int3)math.floor((float3)local / size);
        // На верхней границе по касательной Floor может выбрать соседнюю пустую клетку.
        // Каждая физическая коробка целиком заполнена вокселями и точно указывает, по какую сторону был удар.
        if (collider is BoxCollider box)
        {
            float3 center = box.center, half = (float3)box.size * 0.5f;
            var min = (int3)math.round((center - half) / size);
            var max = (int3)math.round((center + half) / size) - 1;
            cell = math.clamp(cell, min, max);
        }
        var key = new VoxelArena.RemovedVoxel { cell = cell };
        return cells.AsArray().BinarySearch(key, new VoxelFragmentGeometry.Order());
    }

    public HitSurface SurfaceAt(RaycastHit hit) => SurfaceAt(hit.point, hit.normal, hit.collider);

    internal HitSurface SurfaceAt(Vector3 point, Vector3 normal, Collider collider)
    {
        int index = HitIndex(point, normal, collider, GridPose);
        return VoxelArenaShootable.BlockSurface(index < 0 ? VoxelBlocks.Air : cells[index].block);
    }

    public bool OnShot(RaycastHit hit, Vector3 direction, float damage, CharacterHealth attacker, float shotRadius = 0f, float hitImpulse = 0f)
    {
        var pose = GridPose;
        int index = HitIndex(hit.point, hit.normal, hit.collider, pose);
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
                // Смятие листвы кроны не начинает нового падения, иначе севшее дерево стукнет о землю ещё раз.
                source.FinishSplit(oldCenter, velocity, spin, !job.leavesOnly && source.splitPieces.Count > 1);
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

    void FinishSplit(Vector3 oldCenter, Vector3 velocity, Vector3 spin, bool newFall)
    {
        foreach (var piece in splitPieces)
        {
            piece.FinishRebuild();
            var target = piece.body;
            target.angularVelocity = spin;
            target.linearVelocity = velocity + Vector3.Cross(spin, target.worldCenterOfMass - oldCenter);
            piece.lastVelocity = target.linearVelocity;
            piece.lastSpin = target.angularVelocity;
            // Половинка простреленного ствола падает заново: удар о землю прошлого падения был у целого дерева.
            if (newFall)
            {
                piece.timberLanded = false;
                piece.unsupportedDrop = 0f;
            }
        }
        splitPieces.Clear();
    }
}
