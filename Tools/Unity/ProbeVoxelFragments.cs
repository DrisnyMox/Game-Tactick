using System;
using System.Linq;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>Play Mode: мост на двух опорах через шов чанков, падение, выстрел и повторный раскол взрывом.</summary>
public static class ProbeVoxelFragments
{
    public static string Main()
    {
        if (!Application.isPlaying)
            throw new InvalidOperationException("Проверка требует Play Mode");
        var scene = SceneManager.CreateScene("ProbeVoxelFragments", new CreateSceneParameters(LocalPhysicsMode.Physics3D));
        var physics = scene.GetPhysicsScene();
        // TRS сообщает об ошибке через лог Unity, не бросая исключения: один лишь успешный раскол её не выявит.
        string rotationError = null;
        void CaptureRotationError(string message, string trace, LogType type)
        {
            if (message.Contains("Quaternion To Matrix conversion failed")) rotationError = message;
        }
        var previousPalette = Shader.GetGlobalTexture("_VoxelPaletteTex");
        var previousSize = Shader.GetGlobalFloat("_VoxelSize");
        Application.logMessageReceived += CaptureRotationError;
        try
        {
            var root = new GameObject("Probe arena");
            root.SetActive(false);
            SceneManager.MoveGameObjectToScene(root, scene);
            var arena = root.AddComponent<VoxelArena>();
            var settings = new SerializedObject(arena);
            settings.FindProperty("sizeX").intValue = 48;
            settings.FindProperty("sizeY").intValue = 48;
            settings.FindProperty("sizeZ").intValue = 48;
            settings.FindProperty("voxelSize").floatValue = 0.5f;
            settings.FindProperty("material").objectReferenceValue = AssetDatabase.LoadAssetAtPath<Material>("Assets/VoxelArena/VoxelArena.mat");
            settings.FindProperty("waterMaterial").objectReferenceValue = AssetDatabase.LoadAssetAtPath<Material>("Assets/VoxelArena/VoxelWater.mat");
            settings.ApplyModifiedPropertiesWithoutUndo();
            root.SetActive(true);
            arena.enabled = false; // Геометрию теста задаём сами, без процедурной генерации.
            var data = arena.Voxels;
            void Put(int x, int y, int z, byte block) => data[(y * arena.Dims.z + z) * arena.Dims.x + x] = block;
            for (int x = 8; x <= 24; x++)
                for (int z = 4; z <= 12; z++)
                    Put(x, 0, z, VoxelBlocks.Bedrock);
            for (int y = 1; y <= 8; y++)
            {
                Put(10, y, 8, VoxelBlocks.Stone);
                Put(21, y, 8, VoxelBlocks.Stone);
                if (y < 8) Put(16, y, 8, VoxelBlocks.Water);
            }
            for (int x = 11; x <= 20; x++)
                Put(x, 8, 8, VoxelBlocks.Wood);

            int mined = 0;
            arena.VoxelsRemoved += (_, list) => mined += list.Count;
            arena.ClearVoxels(new[] { new int3(11, 8, 8) });
            Require(root.GetComponentsInChildren<VoxelFragment>().Length == 0, "Мост держится на второй опоре");
            var wall = root.AddComponent<VoxelArenaShootable>();
            var top = new RaycastHit { point = arena.VoxelToWorld(new float3(20.5f, 9, 8.5f)), normal = Vector3.up };
            wall.OnShot(top, Vector3.down, 1, null, 0.8f, 3f);
            var bridge = root.GetComponentsInChildren<VoxelFragment>().Single();
            for (int x = 12; x <= 19; x++)
                Require(arena.GetBlock(new int3(x, 8, 8)) == VoxelBlocks.Air, "Отделённые блоки удалены из обоих чанков");
            Require(mined == 2 && bridge.GetComponents<BoxCollider>().Length == 1, "Восемь целых блоков, один коллайдер, добыча только за опоры");
            var body = bridge.GetComponent<Rigidbody>();
            var pendingForce = body.GetAccumulatedForce();
            Require(pendingForce.y < -body.mass, "Отделённый от стены мост получил импульс пули");
            // Далее проверяем свободное падение из исходной позы.
            body.AddForce(-pendingForce);
            body.AddTorque(-body.GetAccumulatedTorque());
            float initialY = body.worldCenterOfMass.y;
            Physics.SyncTransforms();
            for (int i = 0; i < 180; i++) physics.Simulate(1f / 60);
            float landedY = body.worldCenterOfMass.y;
            Require(Mathf.Abs(landedY - 0.75f) < 0.06f && initialY - landedY > 3, $"Мост должен лечь на дно, высота {landedY}");

            var edge = arena.VoxelToWorld(new float3(12.5f, 5, 8.5f));
            Require(physics.Raycast(edge, Vector3.down, out var edgeHit, 3) && edgeHit.rigidbody == body, "Луч нашёл край упавшего моста");
            bridge.OnShot(edgeHit, Vector3.down, 1, null);
            Require(root.GetComponentsInChildren<VoxelFragment>().Single() == bridge && mined == 3, "Край отбит на земле, оставшиеся семь блоков связаны");

            // Поднимаем уже упавший мост и поворачиваем сетку для проверки попадания и скоростей при расколе.
            body.position += Vector3.up * 3;
            body.rotation = Quaternion.Euler(17, 36, 9);
            body.angularVelocity = new Vector3(0, 1, 0.5f);
            body.linearVelocity = new Vector3(1, -1, 0);
            Physics.SyncTransforms();
            var oldCenter = body.worldCenterOfMass;
            var speed = body.linearVelocity;
            var spin = body.angularVelocity;
            var up = body.rotation * Vector3.up;
            var right = body.rotation * Vector3.right;
            Require(physics.Raycast(oldCenter + right * (arena.VoxelSize * 0.3f) + up * 2, -up, out var hit, 3), "Луч нашёл мост");
            var shootable = hit.collider.GetComponentInParent<IShootable>();
            Require(shootable == (IShootable)bridge && shootable.SurfaceAt(hit) == HitSurface.Wood, $"Цель {hit.collider.name}, поверхность {shootable?.SurfaceAt(hit)}, точка {hit.point}, локально {bridge.transform.InverseTransformPoint(hit.point)}, COM {body.worldCenterOfMass}, поза {body.position}/{bridge.transform.position}, вращение {body.rotation}/{bridge.transform.rotation}");
            shootable.OnShot(hit, -up, 1, null, 0f, 9f);
            var pieces = root.GetComponentsInChildren<VoxelFragment>();
            Require(pieces.Length == 2 && mined == 4, "Выстрел разделил мост на два куска по три блока");
            Require(Vector3.Dot(body.worldCenterOfMass - oldCenter, right) > 0, "Импульс пули должен получить ближайший к удару кусок");
            foreach (var piece in pieces)
            {
                var rb = piece.GetComponent<Rigidbody>();
                var expected = speed + Vector3.Cross(spin, rb.worldCenterOfMass - oldCenter);
                Require((rb.linearVelocity - expected).magnitude < 0.001f && (rb.angularVelocity - spin).magnitude < 0.001f,
                    "Части наследуют движение и вращение");
            }
            var pushed = pieces.Select(p => p.GetComponent<Rigidbody>()).Single(rb => rb.GetAccumulatedForce().sqrMagnitude > 1f);
            var beforeShotStep = pushed.linearVelocity;
            physics.Simulate(1f / 60);
            Require(Vector3.Dot(pushed.linearVelocity - beforeShotStep, -up) > 0.5f, "Физический шаг сдвинул кусок по направлению пули");
            Require(arena.Explode(pieces[1].GetComponent<Rigidbody>().worldCenterOfMass, 0.26f) == 1, "Взрыв в центре дочерней части");
            pieces = root.GetComponentsInChildren<VoxelFragment>();
            Require(pieces.Length == 3 && mined == 5, "Второй раскол создал ещё одно тело");
            var single = pieces.OrderBy(p => p.GetComponent<Rigidbody>().mass).First();
            Require(arena.Explode(single.GetComponent<Rigidbody>().worldCenterOfMass, 0.26f) == 1, "Удаление последнего вокселя");
            Require(root.GetComponentsInChildren<VoxelFragment>().Length == 2 && mined == 6, "Пустое тело исчезло");
            string times = MeasureCollapse(arena);
            times += "; " + CheckCrowdedBlast(arena);
            CheckHollowFragment(arena, physics);
            Require(rotationError == null, rotationError);
            return $"{times}. OK: две опоры, шов чанков, вода, падение {initialY - landedY:F2} м, повёрнутый луч, два раскола, скорости, последний блок.";
        }
        finally
        {
            Application.logMessageReceived -= CaptureRotationError;
            SceneManager.UnloadSceneAsync(scene);
            Shader.SetGlobalTexture("_VoxelPaletteTex", previousPalette);
            Shader.SetGlobalFloat("_VoxelSize", previousSize);
        }
    }

    // Два куба 16³ на одной опоре и один соединительный блок. Замер включает применение мешей и PhysX.
    static string MeasureCollapse(VoxelArena arena)
    {
        var data = arena.Voxels;
        var support = new int3(4, 19, 4);
        void Put(int x, int y, int z, byte block) => data[(y * arena.Dims.z + z) * arena.Dims.x + x] = block;
        var detachMs = new double[5];
        var splitMs = new double[5];
        var watch = new System.Diagnostics.Stopwatch();
        for (int trial = -1; trial < detachMs.Length; trial++)
        {
            for (int y = 0; y <= support.y; y++)
                Put(4, y, 4, y == 0 ? VoxelBlocks.Bedrock : VoxelBlocks.Stone);
            for (int y = 20; y < 36; y++)
                for (int z = 4; z < 20; z++)
                    for (int x = 4; x < 37; x++)
                        if (x != 20) Put(x, y, z, VoxelBlocks.Wood);
            Put(20, 27, 11, VoxelBlocks.Wood);
            var before = arena.GetComponentsInChildren<VoxelFragment>().Length;
            var cut = new[] { support };
            watch.Restart();
            arena.ClearVoxels(cut);
            watch.Stop();
            if (trial >= 0) detachMs[trial] = watch.Elapsed.TotalMilliseconds;
            var pieces = arena.GetComponentsInChildren<VoxelFragment>();
            Require(pieces.Length == before + 1, "Обрушение 8193 блоков");
            var body = pieces.Last().GetComponent<Rigidbody>();
            var offset = Vector3.right * (100 * (trial + 2));
            body.position += offset;
            var joint = arena.VoxelToWorld(new float3(20.5f, 27.5f, 11.5f)) + offset;
            watch.Restart();
            int removed = arena.Explode(joint, 0.26f);
            watch.Stop();
            if (trial >= 0) splitMs[trial] = watch.Elapsed.TotalMilliseconds;
            Require(removed == 1 && arena.GetComponentsInChildren<VoxelFragment>().Length == before + 2, "Два тела по 4096 блоков");
        }
        Array.Sort(detachMs);
        Array.Sort(splitMs);
        return $"8193 блока, медиана 5 замеров: отделение {detachMs[2]:F2} мс, раскол {splitMs[2]:F2} мс";
    }

    // Один пакет разрушений освобождает 192 тела. После переноса проверяем промах и попадание по всей группе.
    static string CheckCrowdedBlast(VoxelArena arena)
    {
        var data = arena.Voxels;
        var dims = arena.Dims;
        var cuts = new System.Collections.Generic.List<int3>();
        var existing = arena.GetComponentsInChildren<VoxelFragment>().ToHashSet();
        for (int z = 24; z < 48; z += 2)
            for (int x = 2; x <= 32; x += 2)
            {
                for (int y = 0; y <= 3; y++)
                    data[(y * dims.z + z) * dims.x + x] = y == 3 ? VoxelBlocks.Wood : VoxelBlocks.Stone;
                cuts.Add(new int3(x, 2, z));
            }
        arena.ClearVoxels(cuts);
        var pieces = arena.GetComponentsInChildren<VoxelFragment>().Where(f => !existing.Contains(f)).ToArray();
        Require(pieces.Length == cuts.Count, "Каждый отсечённый столб даёт свой фрагмент");
        var origin = Vector3.left * 200;
        for (int i = 0; i < pieces.Length; i++)
        {
            var rb = pieces[i].GetComponent<Rigidbody>();
            rb.position += origin + Vector3.right * (i * 0.75f) - rb.worldCenterOfMass;
        }
        // Проверяем тот же выбор ближайшего попадания, которым пользуется винтовка.
        var shooterObject = new GameObject("Probe raycast");
        shooterObject.SetActive(false);
        SceneManager.MoveGameObjectToScene(shooterObject, arena.gameObject.scene);
        var shooter = shooterObject.AddComponent<SurvivorShooter>();
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        typeof(SurvivorShooter).GetField("ownColliders", flags).SetValue(shooter, Array.Empty<Collider>());
        var raycast = typeof(SurvivorShooter).GetMethod("Raycast", flags);
        foreach (int sign in new[] { 1, -1 })
        {
            int first = sign > 0 ? 0 : pieces.Length - 1;
            var rayOrigin = origin + Vector3.right * (first * 0.75f - sign);
            object[] args = { rayOrigin, Vector3.right * sign, 200f, default(RaycastHit), false };
            Require((bool)raycast.Invoke(shooter, args) && ((RaycastHit)args[3]).rigidbody == pieces[first].GetComponent<Rigidbody>(),
                "Винтовка должна выбрать ближайший из 192 коллайдеров в обоих направлениях");
        }
        var miss = origin + Vector3.up * 5;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < 500; i++)
            Require(arena.Explode(miss, 0.3f) == 0, "Промах не выбивает блоки");
        watch.Stop();
        float halfLength = (pieces.Length - 1) * 0.375f;
        int removed = arena.Explode(origin + Vector3.right * halfLength, halfLength + 0.3f);
        Require(removed == pieces.Length && arena.GetComponentsInChildren<VoxelFragment>().Length == existing.Count,
            $"Взрыв выбил {removed} из {pieces.Length} одиночных блоков");
        return $"192 тела, 500 промахов за {watch.Elapsed.TotalMilliseconds:F2} мс";
    }

    // Кольцо и одиночный блок держатся на одном соединении. Соседний выступ касается кольца только ребром.
    static void CheckHollowFragment(VoxelArena arena, PhysicsScene physics)
    {
        var before = arena.GetComponentsInChildren<VoxelFragment>().ToHashSet();
        var data = arena.Voxels;
        void Put(int x, int y, int z, byte block) => data[(y * arena.Dims.z + z) * arena.Dims.x + x] = block;
        for (int y = 0; y <= 7; y++)
        {
            Put(34, y, 30, VoxelBlocks.Stone);
            Put(33, y, 30, VoxelBlocks.Stone);
        }
        for (int x = 34; x <= 36; x++)
            for (int z = 30; z <= 32; z++)
                if (x != 35 || z != 31) Put(x, 8, z, VoxelBlocks.Wood);
        Put(34, 7, 29, VoxelBlocks.Wood);
        arena.ClearVoxels(new[] { new int3(34, 7, 30) });
        var pieces = arena.GetComponentsInChildren<VoxelFragment>().Where(f => !before.Contains(f)).ToArray();
        Require(pieces.Length == 2, $"Число независимых компонент {pieces.Length}, ожидалось 2");
        var ring = pieces.OrderByDescending(f => f.GetComponent<Rigidbody>().mass).First();
        float size = arena.VoxelSize;
        var boxes = ring.GetComponents<BoxCollider>();
        Require(Mathf.Abs(boxes.Sum(b => b.size.x * b.size.y * b.size.z) - 8 * size * size * size) < 1e-5f,
            "Объём составного коллайдера совпадает с восемью блоками");
        for (int x = 34; x <= 36; x++)
            for (int z = 30; z <= 32; z++)
            {
                var p = arena.VoxelToWorld(new float3(x + 0.5f, 10, z + 0.5f));
                bool found = physics.Raycast(p, Vector3.down, out var hit, 1) && hit.rigidbody == ring.GetComponent<Rigidbody>();
                Require(found == (x != 35 || z != 31), "Коллайдер не совпадает с формой кольца");
            }
        var mesh = ring.GetComponent<MeshFilter>().sharedMesh;
        var vertices = mesh.vertices;
        var normals = mesh.normals;
        var indices = mesh.triangles;
        float area = 0;
        for (int i = 0; i < indices.Length; i += 3)
        {
            int a = indices[i], b = indices[i + 1], c = indices[i + 2];
            var cross = Vector3.Cross(vertices[b] - vertices[a], vertices[c] - vertices[a]);
            Require(Vector3.Dot(cross, normals[a]) > 0, "Неверный порядок вершин грани");
            area += cross.magnitude * 0.5f;
        }
        Require(Mathf.Abs(area - 32 * size * size) < 1e-4f, "Площадь меша включает внешние и внутренние грани");
        var edge = arena.VoxelToWorld(new float3(37, 10, 31.5f));
        Require(physics.Raycast(edge, Vector3.down, out var edgeHit, 1) && edgeHit.rigidbody == ring.GetComponent<Rigidbody>(), "PhysX видит наружное ребро кольца");
        Require(ring.SurfaceAt(edgeHit) == HitSurface.Wood, "Луч задел ребро дерева, но воксель не найден");
        ring.OnShot(edgeHit, Vector3.down, 1, null);
        Require(Mathf.Abs(ring.GetComponent<Rigidbody>().mass - 7 * size * size * size * VoxelBlocks.Density(VoxelBlocks.Wood)) < 0.01f, "Выстрел в ребро должен выбить ровно один блок");
    }

    static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
