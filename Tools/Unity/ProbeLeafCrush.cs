using System;
using System.Linq;
using System.Reflection;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

// Play Mode. Листья обломка и карты рассыпаются при сильном ударе (VoxelFragment, VoxelArena.CrushLeaves):
// балка со слоем листьев снизу, упавшая с высоты, ложится деревом на землю; такая же балка, опустившаяся на землю
// с 0,5 м, листья сохраняет; деревянный блок, упавший на листву карты, сминает её.
// Запуск: unity command run_script --file Tools/Unity/ProbeLeafCrush.cs
public static class ProbeLeafCrush
{
    const int Size = 48;

    public static string Main()
    {
        if (!Application.isPlaying) throw new InvalidOperationException("Нужен Play Mode");
        var scene = SceneManager.CreateScene("Leaf crush", new CreateSceneParameters(LocalPhysicsMode.Physics3D));
        var physics = scene.GetPhysicsScene();
        var oldPalette = Shader.GetGlobalTexture("_VoxelPaletteTex");
        float oldSize = Shader.GetGlobalFloat("_VoxelSize");
        try
        {
            var root = new GameObject("Leaf crush fixture");
            root.SetActive(false);
            SceneManager.MoveGameObjectToScene(root, scene);
            var arena = root.AddComponent<VoxelArena>();
            var settings = new SerializedObject(arena);
            foreach (string axis in new[] { "sizeX", "sizeY", "sizeZ" }) settings.FindProperty(axis).intValue = Size;
            settings.FindProperty("voxelSize").floatValue = 0.5f;
            settings.FindProperty("leafCrushSpeed").floatValue = 4f;
            settings.FindProperty("material").objectReferenceValue = AssetDatabase.LoadAssetAtPath<Material>("Assets/VoxelArena/VoxelArena.mat");
            settings.FindProperty("waterMaterial").objectReferenceValue = AssetDatabase.LoadAssetAtPath<Material>("Assets/VoxelArena/VoxelWater.mat");
            settings.ApplyModifiedPropertiesWithoutUndo();
            root.SetActive(true);
            arena.enabled = false;
            var grid = arena.Voxels;
            void Put(int x, int y, int z, byte block) => grid[(y * Size + z) * Size + x] = block;
            for (int z = 0; z < Size; z++)
                for (int x = 0; x < Size; x++)
                    Put(x, 0, z, VoxelBlocks.Bedrock);

            // Балка: дерево сверху, листья снизу, лишний камень сбоку — его выемка отделяет балку от сетки
            void Beam(int y, int z)
            {
                for (int x = 10; x <= 16; x++)
                {
                    Put(x, y, z, VoxelBlocks.Leaves);
                    Put(x, y + 1, z, VoxelBlocks.Wood);
                }
                Put(17, y + 1, z, VoxelBlocks.Stone);
            }
            Beam(9, 10);  // упадёт с высоты 4 м
            // Почти стоит: листья на 0,5 м над землёй (вплотную к земле столбец держался бы на дне), удар 3,1 м/с ниже порога 4
            Beam(2, 30);
            // Листва карты на земле и деревянный блок над ней
            for (int y = 1; y <= 2; y++)
                for (int z = 19; z <= 23; z++)
                    for (int x = 29; x <= 33; x++)
                        Put(x, y, z, VoxelBlocks.Leaves);
            Put(31, 10, 21, VoxelBlocks.Wood);
            Put(32, 10, 21, VoxelBlocks.Stone);

            var type = typeof(VoxelArena);
            const BindingFlags F = BindingFlags.Instance | BindingFlags.NonPublic;
            type.GetMethod("MarkVoxelRangeDirty", F).Invoke(arena, new object[] { int3.zero, arena.Dims - 1 });
            type.GetMethod("RebuildDirtyChunks", F).Invoke(arena, null);
            arena.ClearVoxels(new[] { new int3(17, 10, 10), new int3(17, 3, 30), new int3(32, 10, 21) });
            var bodies = root.GetComponentsInChildren<VoxelFragment>().Select(f => f.GetComponent<Rigidbody>()).ToArray();
            Require(bodies.Length == 3, $"Отделены три тела, а не {bodies.Length}");
            // Мировая z: балки на 5,25 и 15,25 м, блок на 10,75 м
            var falling = bodies.Single(b => b.worldCenterOfMass.z < 7);
            var resting = bodies.Single(b => b.worldCenterOfMass.z > 13);
            var block = bodies.Single(b => b.worldCenterOfMass.z > 8 && b.worldCenterOfMass.z < 12);
            float beamMass = falling.mass, woodMass = 7 * 0.125f * VoxelBlocks.Density(VoxelBlocks.Wood);

            // Шаг игры: FixedUpdate обломков (скорость до удара), шаг физики и пересборка изменённых чанков,
            // как в VoxelArena.LateUpdate (арена пробы выключена)
            var fixedUpdate = typeof(VoxelFragment).GetMethod("FixedUpdate", F);
            var rebuild = type.GetMethod("RebuildDirtyChunks", F);
            Physics.SyncTransforms();
            for (int step = 0; step < 150; step++)
            {
                foreach (var fragment in root.GetComponentsInChildren<VoxelFragment>())
                    fixedUpdate.Invoke(fragment, null);
                physics.Simulate(Time.fixedDeltaTime);
                rebuild.Invoke(arena, null);
            }

            var fallen = root.GetComponentsInChildren<VoxelFragment>().Select(f => f.GetComponent<Rigidbody>())
                .Where(b => b.worldCenterOfMass.z < 7).ToArray();
            float fallenMass = fallen.Sum(b => b.mass);
            float lowest = fallen.Min(b => b.worldCenterOfMass.y);
            Require(Mathf.Abs(fallenMass - woodMass) < 0.01f, $"У упавшей балки листья рассыпались: масса {fallenMass} кг, дерево {woodMass} кг, было {beamMass} кг");
            Require(Mathf.Abs(lowest - 0.75f) < 0.1f, $"Балка лежит деревом на земле: центр масс на {lowest} м, ждём 0,75");
            Require(Mathf.Abs(resting.mass - beamMass) < 0.01f, $"Стоящая балка сохранила листья: {resting.mass} кг из {beamMass}");
            int mapLeaves = 0;
            for (int y = 1; y <= 2; y++)
                for (int z = 19; z <= 23; z++)
                    for (int x = 29; x <= 33; x++)
                        if (arena.GetBlock(new int3(x, y, z)) == VoxelBlocks.Leaves) mapLeaves++;
            Require(mapLeaves < 50, $"Блок смял листву карты: осталось {mapLeaves} из 50");
            Require(block.worldCenterOfMass.y < 1.4f, $"Блок провалился в смятую листву: центр на {block.worldCenterOfMass.y} м, поверх листвы был бы 1,75");
            return $"OK: упавшая балка {beamMass} → {fallenMass} кг, центр масс {lowest:F2} м; стоящая {resting.mass} кг; " +
                   $"листва карты {mapLeaves} из 50, блок на высоте {block.worldCenterOfMass.y:F2} м";
        }
        finally
        {
            SceneManager.UnloadSceneAsync(scene);
            Shader.SetGlobalTexture("_VoxelPaletteTex", oldPalette);
            Shader.SetGlobalFloat("_VoxelSize", oldSize);
        }
    }

    static void Require(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }
}
