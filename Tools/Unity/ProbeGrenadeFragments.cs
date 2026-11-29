using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

// Play Mode. Проверяет игровую гранату и настоящие тела в отдельной физической сцене.
public static class ProbeGrenadeFragments
{
    public static string Main(float referenceMassKg = 12f)
    {
        if (!Application.isPlaying) throw new InvalidOperationException("Нужен Play Mode");
        var scene = SceneManager.CreateScene("Grenade fragments", new CreateSceneParameters(LocalPhysicsMode.Physics3D));
        var physics = scene.GetPhysicsScene();
        var oldPalette = Shader.GetGlobalTexture("_VoxelPaletteTex");
        float oldSize = Shader.GetGlobalFloat("_VoxelSize");
        try
        {
            var root = new GameObject("Grenade fixture");
            root.SetActive(false);
            SceneManager.MoveGameObjectToScene(root, scene);
            var arena = root.AddComponent<VoxelArena>();
            var settings = new SerializedObject(arena);
            foreach (string axis in new[] { "sizeX", "sizeY", "sizeZ" }) settings.FindProperty(axis).intValue = 48;
            settings.FindProperty("voxelSize").floatValue = 0.5f;
            settings.FindProperty("material").objectReferenceValue = AssetDatabase.LoadAssetAtPath<Material>("Assets/VoxelArena/VoxelArena.mat");
            settings.FindProperty("waterMaterial").objectReferenceValue = AssetDatabase.LoadAssetAtPath<Material>("Assets/VoxelArena/VoxelWater.mat");
            settings.ApplyModifiedPropertiesWithoutUndo();
            root.SetActive(true);
            arena.enabled = false;
            var grid = arena.Voxels;
            void Put(int x, int y, int z, byte block) => grid[(y * 48 + z) * 48 + x] = block;
            void Column(int x, int top, int z)
            {
                for (int y = 0; y <= top; y++) Put(x, y, z, VoxelBlocks.Stone);
            }

            // Опора в центре взрыва и балка ровно на пороге. Три свободных блока на расстояниях 2, 3 и 5 м.
            Column(24, 12, 24);
            for (int x = 24; x <= 28; x++) Put(x, 13, 24, VoxelBlocks.Wood);
            Put(28, 14, 24, VoxelBlocks.Wood); // второй BoxCollider на том же Rigidbody
            int[] rows = { 28, 30, 34 };
            foreach (int z in rows) Column(24, 12, z);
            arena.ClearVoxels(rows.Select(z => new int3(24, 11, z)).ToArray());
            var old = root.GetComponentsInChildren<VoxelFragment>().Select(f => f.GetComponent<Rigidbody>())
                .OrderBy(b => b.worldCenterOfMass.z).ToArray();
            Require(old.Length == 3, "Отделены три контрольных блока");
            foreach (var b in old) { b.useGravity = false; b.Sleep(); }

            var prefab = AssetDatabase.LoadAssetAtPath<Grenade>("Assets/Weapons/Grenade.prefab");
            var grenade = UnityEngine.Object.Instantiate(prefab, root.transform);
            grenade.gameObject.SetActive(false); // Проверяем только действие взрыва на арену.
            var config = new SerializedObject(grenade);
            config.FindProperty("blastRadius").floatValue = 4;
            config.FindProperty("fragmentBlastSpeed").floatValue = 8;
            config.FindProperty("fragmentReferenceMassKg").floatValue = referenceMassKg;
            config.FindProperty("blockBreakThreshold").floatValue = 7;
            config.FindProperty("knockLift").floatValue = 0;
            config.ApplyModifiedPropertiesWithoutUndo();
            var blast = (Action<Vector3>)typeof(Grenade).GetMethod("ApplyVoxelBlast", BindingFlags.Instance | BindingFlags.NonPublic)
                .CreateDelegate(typeof(Action<Vector3>), grenade);
            var center = arena.VoxelToWorld(new float3(24.5f, 12.5f, 24.5f));
            int removed = 0;
            arena.VoxelsRemoved += (_, blocks) => removed += blocks.Count;
            Physics.SyncTransforms();
            blast(center);
            var bridge = root.GetComponentsInChildren<VoxelFragment>().Select(f => f.GetComponent<Rigidbody>()).Single(b => !old.Contains(b));
            Require(removed == 1 && bridge.mass == 6 * 0.125f * VoxelBlocks.Density(VoxelBlocks.Wood) && bridge.GetComponents<BoxCollider>().Length >= 2, "Выбита лишь опора, балка на границе уцелела целиком");
            bridge.useGravity = false;
            physics.Simulate(Time.fixedDeltaTime);
            if (referenceMassKg == 0f)
            {
                Require(bridge.linearVelocity == Vector3.zero && old.All(b => b.linearVelocity == Vector3.zero), "При нулевой базовой массе обломки остались на месте");
                return $"OK: базовая масса 0 кг, выбито блоков {removed}, толчка нет";
            }
            float expectedSpeed = 8f * (1f - 1.75f / 4f) * referenceMassKg * Mathf.Pow(old[0].mass / referenceMassKg, 2f / 3f) / old[0].mass;
            Require(Mathf.Abs(old[0].linearVelocity.z - expectedSpeed) < 0.001f, $"Базовая масса {referenceMassKg} кг: ожидается {expectedSpeed}, получено {old[0].linearVelocity.z} м/с");
            Require(old[0].linearVelocity.z > old[1].linearVelocity.z && old[1].linearVelocity.z > 0 && old[2].linearVelocity == Vector3.zero,
                $"Затухание и граница волны: {old[0].linearVelocity}, {old[1].linearVelocity}, {old[2].linearVelocity}");
            float bridgeMomentum = bridge.mass * bridge.linearVelocity.magnitude;
            Require(bridge.linearVelocity.y > 0 && bridgeMomentum <= 8f * referenceMassKg * Mathf.Pow(bridge.mass / referenceMassKg, 2f / 3f) + 0.001f, $"Один толчок новой составной балке: {bridgeMomentum} кг·м/с");

            // Раскол уже подвижной балки: обе стороны должны получить собственный толчок в тот же физический шаг.
            bridge.position = new Vector3(12, 30, 12);
            bridge.rotation = Quaternion.identity;
            bridge.linearVelocity = bridge.angularVelocity = Vector3.zero;
            Physics.SyncTransforms();
            var middle = bridge.position + bridge.rotation * new Vector3(1.25f, 0.25f, 0.25f);
            blast(middle);
            var halves = root.GetComponentsInChildren<VoxelFragment>().Select(f => f.GetComponent<Rigidbody>())
                .Where(b => !old.Contains(b)).OrderBy(b => b.worldCenterOfMass.x).ToArray();
            Require(removed == 2 && halves.Length == 2, $"После раскола: выбито {removed}, частей {halves.Length}, центр {middle}, локальный центр масс {bridge.centerOfMass}");
            physics.Simulate(Time.fixedDeltaTime);
            Require(halves[0].linearVelocity.x < 0 && halves[1].linearVelocity.x > 0, $"Обе части разлетелись в разные стороны: {halves[0].linearVelocity} {halves[0].mass} кг, {halves[1].linearVelocity} {halves[1].mass} кг, центр {middle}, центры масс {halves[0].worldCenterOfMass} {halves[1].worldCenterOfMass}");
            string flight = CheckMassResponse(physics, blast, old[0], halves[0]);

            // Та же плотность, что в ProbeVoxelFragments: буфер запроса растёт за исходные 32 коллайдера.
            var cuts = new List<int3>();
            for (int x = 2; x <= 32; x += 2)
                for (int z = 0; z <= 22; z += 2)
                {
                    Column(x, 4, z);
                    cuts.Add(new int3(x, 3, z));
                }
            arena.ClearVoxels(cuts);
            int removedBeforeWave = removed;
            var crowd = root.GetComponentsInChildren<VoxelFragment>().Select(f => f.GetComponent<Rigidbody>())
                .Where(b => b.worldCenterOfMass.y < 3).ToArray();
            Require(crowd.Length == 192, "Подготовлены 192 тела");
            var starts = crowd.Select(b => b.position + Vector3.up * 50).ToArray();
            foreach (var b in crowd) b.useGravity = false;
            var origin = starts[0] + crowd[0].centerOfMass - Vector3.up;
            config.Update();
            config.FindProperty("blastRadius").floatValue = 32;
            config.FindProperty("blockBreakThreshold").floatValue = 8;
            config.ApplyModifiedPropertiesWithoutUndo();
            var times = new double[9];
            var watch = new Stopwatch();
            for (int i = -1; i < times.Length; i++)
            {
                for (int j = 0; j < crowd.Length; j++)
                {
                    var b = crowd[j];
                    b.position = starts[j];
                    b.rotation = Quaternion.identity;
                    b.linearVelocity = b.angularVelocity = Vector3.zero;
                }
                Physics.SyncTransforms();
                watch.Restart();
                blast(origin);
                watch.Stop();
                if (i >= 0) times[i] = watch.Elapsed.TotalMilliseconds;
                physics.Simulate(Time.fixedDeltaTime);
                foreach (var b in crowd)
                    if (Vector3.Dot(b.linearVelocity, b.worldCenterOfMass - origin) <= 0)
                        throw new InvalidOperationException($"Замер {i}: тело {b.worldCenterOfMass} массой {b.mass} кг, скорость {b.linearVelocity}, центр {origin}");
            }
            Require(removed == removedBeforeWave, "При пороге, равном пиковой силе, выемки нет");
            Array.Sort(times);
            return $"OK: порог, затухание, отделение и раскол. {flight}. 192 тела, медиана 9 взрывов {times[4]:F3} мс.";
        }
        finally
        {
            SceneManager.UnloadSceneAsync(scene);
            Shader.SetGlobalTexture("_VoxelPaletteTex", oldPalette);
            Shader.SetGlobalFloat("_VoxelSize", oldSize);
        }
    }

    static string CheckMassResponse(PhysicsScene physics, Action<Vector3> blast, Rigidbody light, Rigidbody heavy)
    {
        // Импульс растёт как масса в степени 2/3, значит скорость и пролёт — как масса в степени -1/3
        Require(heavy.mass != light.mass, "Для сравнения нужны куски разной массы");
        float expectedRatio = Mathf.Pow(heavy.mass / light.mass, 1f / 3f);
        var center = new Vector3(50, 50, 50);
        void Place(Rigidbody body, Vector3 offset)
        {
            body.rotation = Quaternion.identity;
            body.position = center + offset - body.centerOfMass;
            body.linearVelocity = body.angularVelocity = Vector3.zero;
            body.useGravity = true;
        }
        // Длинная ось двухблочного куска направлена поперёк толчка. До обеих ближних граней 1,75 м.
        Place(light, Vector3.forward * 2);
        Place(heavy, Vector3.back * 2);
        Physics.SyncTransforms();
        float lightZ = light.worldCenterOfMass.z, heavyZ = heavy.worldCenterOfMass.z;
        blast(center);
        // Оба тела свободно падают с одной высоты под действием гравитации.
        for (int step = 0; step < 32; step++) physics.Simulate(0.02f);
        float lightRange = light.worldCenterOfMass.z - lightZ;
        float heavyRange = heavyZ - heavy.worldCenterOfMass.z;
        Require(heavyRange > 0 && Mathf.Abs(lightRange / heavyRange / expectedRatio - 1f) < 0.01f,
            $"Пролёт за 0,64 с: {light.mass} кг — {lightRange:F3} м, {heavy.mass} кг — {heavyRange:F3} м");
        return $"За 0,64 с: {light.mass} кг — {lightRange:F3} м, {heavy.mass} кг — {heavyRange:F3} м";
    }

    static void Require(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }
}
