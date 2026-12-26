using System.IO;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.Universal;

// Снимки воды в Play Mode (Base или Raid после генерации): берег с высоты глаз, отмель под ногами, вид с высоты,
// край карты со стыком океана и вся карта сверху. PNG в Temp/WaterShots. Камера игрока не трогается.
// Точка берега выбирается одна и та же для одной карты, поэтому снимки до и после правки шейдера сравнимы.
// Запуск: unity command run_script --file Tools/Unity/ProbeWaterShots.cs --args "[\"имя\"]" --project-path "<путь к проекту>"
public static class ProbeWaterShots
{
    const string Folder = "Temp/WaterShots";

    public static string Main(string prefix)
    {
        Application.runInBackground = true;
        EditorApplication.QueuePlayerLoopUpdate();
        var arena = Object.FindAnyObjectByType<VoxelArena>();
        if (arena.IsGenerating)
            return "Карта ещё генерируется";
        Directory.CreateDirectory(Folder);

        FindShore(arena, out var shore, out var toSea);
        var side = Vector3.Cross(Vector3.up, toSea);
        Shot(prefix + "_eye", shore - toSea * 2f + Vector3.up * 1.8f, toSea * 10f - Vector3.up * 1.6f);
        Shot(prefix + "_feet", shore - toSea * 1.5f + Vector3.up * 2.6f, toSea * 3f - Vector3.up * 2.4f);
        Shot(prefix + "_along", shore + toSea * 2f + Vector3.up * 1.6f, side * 10f - toSea * 3f - Vector3.up * 1.4f);
        Shot(prefix + "_high", shore - toSea * 14f + Vector3.up * 14f, toSea * 10f - Vector3.up * 6f);

        var bounds = arena.WorldBounds;
        var edge = new Vector3(bounds.center.x, shore.y, bounds.max.z);
        Shot(prefix + "_edge", edge + new Vector3(0f, 6f, -22f), new Vector3(2f, -2f, 10f));
        Shot(prefix + "_top", bounds.center + Vector3.up * (bounds.size.x * 1.15f), Vector3.down);
        return $"{Folder}/{prefix}_*.png, биом {arena.Biome}, берег {shore}, море {toSea}, графика {SystemInfo.graphicsDeviceType}, качество {QualitySettings.names[QualitySettings.GetQualityLevel()]}";
    }

    // Столбец воды у суши, перед которым больше всего открытой воды по одной из осей.
    // Столбцы читаются один раз на редкой сетке: SurfaceY на каждом шаге поиска занимал десятки секунд
    static void FindShore(VoxelArena arena, out Vector3 shore, out Vector3 toSea)
    {
        const int Stride = 4;
        var dims = arena.Dims;
        int nx = dims.x / Stride, nz = dims.z / Stride;
        // 0 — занято деревом или постройкой, 1 — голая суша, 2 — вода
        var kind = new byte[nx * nz];
        for (int z = 0; z < nz; z++)
            for (int x = 0; x < nx; x++)
            {
                int vx = x * Stride, vz = z * Stride, y = arena.SurfaceY(vx, vz);
                bool water = y < dims.y && arena.GetBlock(new int3(vx, y, vz)) == VoxelBlocks.Water;
                kind[z * nx + x] = (byte)(water ? 2 : y == arena.GroundY(vx, vz) ? 1 : 0);
            }

        var steps = new[] { new int2(1, 0), new int2(-1, 0), new int2(0, 1), new int2(0, -1) };
        int best = -1;
        shore = toSea = default;
        for (int z = 10; z < nz - 10; z++)
            for (int x = 10; x < nx - 10; x++)
            {
                if (kind[z * nx + x] != 2)
                    continue;
                foreach (var step in steps)
                {
                    // Сзади должна быть голая суша: из-за дерева или стены снимок ничего не покажет
                    bool dry = true;
                    for (int back = 1; back <= 3 && dry; back++)
                        dry = kind[(z - step.y * back) * nx + x - step.x * back] == 1;
                    if (!dry)
                        continue;
                    int run = 0;
                    for (int cx = x, cz = z; run < 40 && cx > 0 && cz > 0 && cx < nx && cz < nz && kind[cz * nx + cx] == 2; cx += step.x, cz += step.y)
                        run++;
                    if (run <= best)
                        continue;
                    best = run;
                    int vx = x * Stride, vz = z * Stride, y = arena.SurfaceY(vx, vz);
                    while (arena.GetBlock(new int3(vx, y, vz)) == VoxelBlocks.Water)
                        y++;
                    shore = arena.VoxelToWorld(new float3(vx + 0.5f, y, vz + 0.5f));
                    toSea = new Vector3(step.x, 0f, step.y);
                }
            }
    }

    static void Shot(string name, Vector3 position, Vector3 forward)
    {
        var go = new GameObject("Probe Camera");
        var cam = go.AddComponent<Camera>();
        cam.CopyFrom(Camera.main);
        cam.GetUniversalAdditionalCameraData().renderPostProcessing = true;
        cam.transform.SetPositionAndRotation(position, Quaternion.LookRotation(forward, Mathf.Abs(forward.normalized.y) > 0.99f ? Vector3.forward : Vector3.up));
        cam.fieldOfView = 50f;
        cam.farClipPlane = 2000f;
        var rt = new RenderTexture(1280, 720, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        cam.targetTexture = rt;
        cam.Render();
        RenderTexture.active = rt;
        var tex = new Texture2D(1280, 720, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0);
        tex.Apply();
        File.WriteAllBytes($"{Folder}/{name}.png", tex.EncodeToPNG());
        RenderTexture.active = null;
        cam.targetTexture = null;
        Object.DestroyImmediate(rt);
        Object.DestroyImmediate(tex);
        Object.DestroyImmediate(go);
    }
}
