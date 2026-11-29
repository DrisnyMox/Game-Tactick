using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>Play Mode: медианы синхронных игровых вызовов, одинаковая геометрия и независимый подсчёт результата.</summary>
public static class ProbeVoxelDamageCost
{
    const int Size = 48;
    const int Runs = 9;
    const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;

    public static string Main(bool checkLimits = true)
    {
        if (!Application.isPlaying) throw new InvalidOperationException("Нужен Play Mode");
        var scene = SceneManager.CreateScene("Damage cost", new CreateSceneParameters(LocalPhysicsMode.Physics3D));
        var oldTex = Shader.GetGlobalTexture("_VoxelPaletteTex");
        float oldSize = Shader.GetGlobalFloat("_VoxelSize");
        var randomState = UnityEngine.Random.state;
        var excavation = new double[Runs];
        var group = new double[Runs];
        var emission = new double[Runs];
        var watch = new Stopwatch();
        int crater = 0, groupHits = 0, particles = 0;
        try
        {
            for (int trial = -2; trial < Runs; trial++)
            {
                var root = new GameObject("Damage fixture");
                root.SetActive(false);
                SceneManager.MoveGameObjectToScene(root, scene);
                var arena = root.AddComponent<VoxelArena>();
                var settings = new SerializedObject(arena);
                foreach (var dim in new[] { "sizeX", "sizeY", "sizeZ" }) settings.FindProperty(dim).intValue = Size;
                settings.FindProperty("voxelSize").floatValue = 1;
                settings.FindProperty("material").objectReferenceValue = AssetDatabase.LoadAssetAtPath<Material>("Assets/VoxelArena/VoxelArena.mat");
                settings.FindProperty("waterMaterial").objectReferenceValue = AssetDatabase.LoadAssetAtPath<Material>("Assets/VoxelArena/VoxelWater.mat");
                settings.ApplyModifiedPropertiesWithoutUndo();
                root.SetActive(true);
                arena.enabled = false;
                var grid = arena.Voxels;
                void Put(int x, int y, int z, byte block) => grid[(y * Size + z) * Size + x] = block;

                var center = new Vector3(24.5f, 16.5f, 24.5f);
                int FillTerrain(int radius)
                {
                    int expected = 0;
                    for (int y = 0; y <= 16; y++)
                        for (int z = 4; z < 44; z++)
                            for (int x = 4; x < 44; x++)
                            {
                                byte block = y == 0 ? VoxelBlocks.Bedrock : VoxelBlocks.Grass;
                                Put(x, y, z, block);
                                if (y > 0 && (new Vector3(x+0.5f,y+0.5f,z+0.5f)-center).sqrMagnitude <= radius*radius) expected++;
                            }
                    return expected;
                }

                int expected = FillTerrain(14);
                watch.Restart();
                crater = arena.Explode(center, 14);
                watch.Stop();
                Require(crater == expected, "Выемка грунта");
                if (trial >= 0) excavation[trial] = watch.Elapsed.TotalMilliseconds;
                for (int i = 0; i < grid.Length; i++) grid[i] = VoxelBlocks.Air;

                var cuts = new List<int3>();
                var blast = new Vector3(23.5f, 13, 19.5f);
                const float radius = 12.5f;
                expected = 0;
                for (int row = 0; row < 12; row++)
                {
                    int z = 8 + 2*row;
                    for (int y = 0; y < 9; y++) Put(2, y, z, VoxelBlocks.Stone);
                    cuts.Add(new int3(2, 8, z));
                    for (int x = 2; x < 45; x++)
                        for (int y = 9; y < 17; y++)
                        {
                            Put(x,y,z,VoxelBlocks.Wood);
                            if ((new Vector3(x+0.5f,y+0.5f,z+0.5f)-blast).sqrMagnitude <= radius*radius) expected++;
                        }
                }
                arena.ClearVoxels(cuts);
                Require(root.GetComponentsInChildren<VoxelFragment>().Length == 12, "До взрыва 12 тел");
                watch.Restart();
                groupHits = arena.Explode(blast, radius);
                watch.Stop();
                if (trial >= 0) group[trial] = watch.Elapsed.TotalMilliseconds;
                var pieces = root.GetComponentsInChildren<VoxelFragment>();
                Require(groupHits == expected && pieces.Length == 24, "После взрыва 24 тела");
                Require(Math.Abs(pieces.Sum(f => (double)f.GetComponent<Rigidbody>().mass) - (12*43*8 - expected)*(double)VoxelBlocks.Density(VoxelBlocks.Wood)) < 1, "Масса оставшихся блоков");
                foreach (var piece in pieces) piece.GetComponent<Rigidbody>().position += Vector3.right * 150;

                var go = new GameObject("Particles");
                go.SetActive(false);
                go.transform.SetParent(root.transform, false);
                var ps = go.AddComponent<ParticleSystem>();
                var main = ps.main;
                main.playOnAwake = false;
                main.maxParticles = 50000;
                main.simulationSpace = ParticleSystemSimulationSpace.World;
                main.startSize3D = true;
                main.startRotation3D = true;
                var emissionModule = ps.emission; emissionModule.enabled = false;
                var shape = ps.shape; shape.enabled = false;
                var debris = go.AddComponent<VoxelDebris>();
                var setup = new SerializedObject(debris);
                setup.FindProperty("arena").objectReferenceValue = arena;
                setup.FindProperty("piecesPerVoxel").intValue = 10;
                setup.ApplyModifiedPropertiesWithoutUndo();
                go.SetActive(true);
                typeof(VoxelDebris).GetMethod("Arena_Generated", Private).Invoke(debris,null);
                expected = FillTerrain(7);
                ps.Emit(new ParticleSystem.EmitParams {position = Vector3.one * -50, startLifetime = 10}, 1);
                Require(arena.Explode(center, 7, int.MaxValue, 3.5f) == expected, "Число блоков для осколков");
                if (trial >= 0) emission[trial] = debris.LastEmitMs;
                particles = expected * 3;
                var live = new ParticleSystem.Particle[ps.particleCount];
                int count = ps.GetParticles(live);
                Require(debris.LastEmitted == particles && count == particles+1, "Новые и уже живые частицы");
                Require(live.Count(p => p.position.x < 0) == 1, "Существующая частица сохранилась");
                var palette = ArenaBiomes.Palette(arena.Biome);
                var unique = new HashSet<int3>();
                foreach (var p in live.Where(p => p.position.x >= 0))
                {
                    var slot = (int3)math.floor((float3)p.position * 4);
                    int face = slot.y % 4 == 3 ? VoxelBlocks.FaceTop : VoxelBlocks.FaceSide;
                    Require(unique.Add(slot) && p.startColor.Equals(palette[VoxelBlocks.FaceSlot(VoxelBlocks.Grass,face)]), "Место и цвет частицы");
                    Require(p.startLifetime >= 1.2f-1e-4f && p.startLifetime <= 2.4f+1e-4f && p.velocity.y > 0, "Скорость и время жизни");
                }
                if (checkLimits && trial == Runs - 1) CheckLimits(arena, debris, ps);
                root.SetActive(false);
                UnityEngine.Object.Destroy(root);
            }
            double Median(double[] times) { Array.Sort(times); return times[Runs/2]; }
            return $"медиана {Runs}: грунт {crater} блоков {Median(excavation):F3} мс; осколки {particles} частиц {Median(emission):F3} мс; 12 тел → 24, {groupHits} блоков {Median(group):F3} мс";
        }
        finally
        {
            SceneManager.UnloadSceneAsync(scene);
            Shader.SetGlobalTexture("_VoxelPaletteTex",oldTex);
            Shader.SetGlobalFloat("_VoxelSize",oldSize);
            UnityEngine.Random.state = randomState;
        }
    }

    static void CheckLimits(VoxelArena arena, VoxelDebris debris, ParticleSystem ps)
    {
        ps.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.maxParticles = 5;
        ps.Emit(new ParticleSystem.EmitParams { position = Vector3.left * 50, startLifetime = 10 }, 1);
        var grid = arena.Voxels;
        var heights = (Unity.Collections.NativeArray<int>)typeof(VoxelArena).GetField("columnHeight", Private).GetValue(arena);
        heights[42 * Size + 42] = 16;
        var bedrock = new int3(41, 16, 42);
        var water = new int3(43, 16, 42);
        int Index(int3 p) => (p.y * Size + p.z) * Size + p.x;
        grid[Index(bedrock)] = VoxelBlocks.Bedrock;
        grid[Index(water)] = VoxelBlocks.Water;
        int hits = arena.Explode(new Vector3(42.5f, 16.5f, 42.5f), 1.05f, 0);
        Require(hits == 3 && arena.GetBlock(new int3(42, 15, 42)) == VoxelBlocks.Grass, "Предел глубины выемки");
        Require(arena.GetBlock(bedrock) == VoxelBlocks.Bedrock && arena.GetBlock(water) == VoxelBlocks.Water, "Взрыв сохраняет воду и породу");
        var live = new ParticleSystem.Particle[5];
        Require(debris.LastEmitted == 4 && ps.GetParticles(live) == 5 && live.Count(p => p.position.x < 0) == 1, "Свободно четыре места для осколков");
        var seeds = live.Select(p => p.randomSeed).ToArray();
        var reported = new List<VoxelArena.RemovedVoxel>();
        arena.VoxelsRemoved += (_, blocks) => reported.AddRange(blocks);
        arena.ClearVoxels(new[] { water, water, new int3(-1), new int3(Size) });
        Require(reported.Count == 1 && reported[0].cell.Equals(water) && reported[0].block == VoxelBlocks.Water, "Явный список с повтором и координатами за картой");
        Require(debris.LastEmitted == 0 && ps.GetParticles(live) == 5 && seeds.SequenceEqual(live.Select(p => p.randomSeed)), "Полная система сохраняет живые частицы");
    }

    static void Require(bool valid, string label)
    {
        if (!valid) throw new InvalidOperationException(label);
    }
}
