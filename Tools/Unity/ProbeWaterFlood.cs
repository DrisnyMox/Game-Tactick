using System;
using System.Collections;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

// Вода заливает вырытое рядом с ней: выстрел и взрыв на берегу, сухая яма в глубине суши, канал от моря к ней,
// взрыв под ногами игрока (он должен остаться в воронке, а не застрять на месте). После каждого шага ищет пустые
// воксели, которых касается вода, и сверяет карту воды с полным пересчётом. Сид задан, профиль временный.
// Снимки и отчёт report.txt в Temp/WaterFlood, последняя строка — PASS или FAIL. Около минуты.
// Запуск в Play Mode сцены Base с закрытыми окнами, после пробы — editor.playmode stop:
//     unity command script run --file Tools/Unity/ProbeWaterFlood.cs --args "[7]"
public static class ProbeWaterFlood
{
    const string Folder = "Temp/WaterFlood";
    const string Owner = nameof(ProbeWaterFlood);
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    static int seed, seaTop;
    static VoxelArena arena;
    static UnityEngine.EventSystems.EventTrigger runner;

    static void Log(string line) => File.AppendAllText($"{Folder}/report.txt", line + "\n");

    public static string Main(int seed = 7)
    {
        if (!Application.isPlaying || !Object.FindAnyObjectByType<BaseHub>() || LoopGui.ModalOpen)
            throw new InvalidOperationException("Нужен Play Mode сцены Base с закрытыми окнами.");
        ProbeWaterFlood.seed = seed;
        Application.runInBackground = true;
        Directory.CreateDirectory(Folder);
        File.WriteAllText($"{Folder}/report.txt", $"START сид {seed}\n");
        Profile.BeginProbe(Owner, JsonUtility.FromJson<Profile.Data>(JsonUtility.ToJson(Profile.Current)), _ => { });
        EditorApplication.playModeStateChanged += OnPlayState;
        runner = new GameObject(Owner).AddComponent<UnityEngine.EventSystems.EventTrigger>();
        Object.DontDestroyOnLoad(runner.gameObject);
        runner.StartCoroutine(Guard(Run()));
        return $"{Folder}/report.txt";
    }

    static void OnPlayState(PlayModeStateChange state)
    {
        if (state != PlayModeStateChange.ExitingPlayMode)
            return;
        SceneManager.sceneLoaded -= SetSeed;
        EditorApplication.playModeStateChanged -= OnPlayState;
        if (Profile.ActiveProbe != Owner)
            return;
        Profile.LastRaid = null;
        Profile.EndProbe(Owner);
    }

    // После Awake у RaidDirector (он ставит случайный сид) и до Start у арены (там начинается генерация)
    static void SetSeed(Scene scene, LoadSceneMode mode) => Object.FindAnyObjectByType<VoxelArena>().Seed = seed;

    static IEnumerator Guard(IEnumerator steps)
    {
        while (true)
        {
            try
            {
                if (!steps.MoveNext())
                    break;
            }
            catch (Exception e)
            {
                Log(e.ToString());
                Log("FAIL");
                yield break;
            }
            yield return steps.Current;
        }
        Log("PASS");
    }

    static IEnumerator Run()
    {
        SceneManager.sceneLoaded += SetSeed;
        SceneManager.LoadScene(SceneNames.Raid);
        yield return null;
        yield return null;
        SceneManager.sceneLoaded -= SetSeed;
        arena = Object.FindAnyObjectByType<VoxelArena>();
        while (arena.IsGenerating || arena.Layout == null || arena.MeshesPending)
            yield return null;
        seaTop = arena.Layout.seaLevel * arena.CellVoxels - arena.Layout.waterDropVoxels;
        FindShore(out int3 shore, out int3 inland, 32);
        Log($"берег {shore}, вглубь {inland}, верх моря {seaTop}");
        Compare("после генерации");

        Shot("0_before", shore, inland);
        yield return Blast("выстрел", shore, 2.5f);
        Shot("1_bullet", shore, inland);
        yield return Blast("взрыв", shore + inland * 5, 9f);
        Shot("2_blast", shore, inland);
        Require(arena.GetBlock(shore + inland * 5 - new int3(0, 2, 0)) == VoxelBlocks.Water, "Воронка взрыва залита");

        // Яма не касается воды: перемычка между ней и воронкой цела
        var pit = shore + inland * 26;
        yield return Blast("яма в глубине суши", pit, 5f);
        var bottom = new int3(pit.x, seaTop - 2, pit.z);
        Require(arena.GetBlock(bottom) == VoxelBlocks.Air, "Яма без выхода к воде сухая");
        Shot("3_dry_pit", pit, inland);
        for (int i = 10; i < 26; i += 3)
            arena.Explode(Center(shore + inland * i), 3f * arena.VoxelSize);
        yield return Settle("канал к яме");
        Require(arena.GetBlock(bottom) == VoxelBlocks.Water, "По каналу вода дошла до ямы");
        Shot("4_canal", pit, inland);

        // Взрыв прямо под игроком на берегу
        var player = Object.FindObjectsByType<SurvivorShooter>().First(s => !s.BotControlled);
        var controller = player.GetComponent<CharacterController>();
        // Рейдеры стреляют и тут: игрок должен дожить до конца проверки
        var health = player.GetComponent<CharacterHealth>();
        health.SetMaxHealth(100000f);
        FindShore(out shore, out inland, 12, shore);
        controller.enabled = false;
        player.transform.position = arena.ColumnTop(shore.x, shore.z) + Vector3.up * 0.05f;
        controller.enabled = true;
        yield return new WaitForSeconds(0.5f);
        yield return Blast("взрыв под игроком", shore, 9f);
        yield return new WaitForSeconds(1.5f);
        for (float wait = 0f; health.KnockedDown && wait < 10f; wait += Time.deltaTime)
            yield return null;
        Require(!health.IsDead && !health.KnockedDown && controller.enabled, "Игрок жив и стоит на ногах");
        float feet = arena.WorldToVoxel(player.transform.position).y;
        Log($"игрок в воронке: ноги на {feet:F1}, вода до {seaTop}");
        Require(feet < seaTop - 3, "Игрок стоит на дне воронки, его не возвращает наверх");
        var from = player.transform.position;
        var input = player.GetComponent<StarterAssets.StarterAssetsInputs>();
        float moved = 0f;
        for (float time = 0f; time < 1f; time += Time.deltaTime)
        {
            input.move = Vector2.up;
            yield return null;
            moved = Mathf.Max(moved, (player.transform.position - from).magnitude);
        }
        input.move = Vector2.zero;
        Log($"игрок прошёл по воронке {moved:F2} м");
        Require(moved > 0.4f, "Игрок в воронке может ходить");

        var work = (FrameWork)typeof(VoxelArena).GetField("waterWork", Any).GetValue(arena);
        Log($"самая долгая пачка карты воды {work.LongestPackMs:F2} мс");
    }

    static Vector3 Center(int3 cell) => arena.VoxelToWorld((float3)cell + 0.5f);

    static IEnumerator Blast(string name, int3 cell, float radius)
    {
        var watch = Stopwatch.StartNew();
        int removed = arena.Explode(Center(cell), radius * arena.VoxelSize);
        Log($"{name}: выбито {removed}, {watch.Elapsed.TotalMilliseconds:F2} мс");
        Require(removed > 0, name + " что-то выбил");
        yield return Settle(name);
    }

    static IEnumerator Settle(string name)
    {
        int frames = 0;
        // Две лишние проверки: пачка карты воды идёт после отрисовки
        for (int calm = 0; calm < 3; frames++)
        {
            Require(frames < 600, name + ": карта воды не досчиталась");
            calm = arena.MeshesPending || WaterPending() ? 0 : calm + 1;
            yield return null;
        }
        Compare(name);
    }

    static object Map => typeof(VoxelArena).GetProperty("Water", Any).GetValue(arena);
    static T Field<T>(object map, string name) => (T)map.GetType().GetField(name, Any).GetValue(map);

    static bool WaterPending()
    {
        object map = Map;
        return Field<bool>(map, "updating") || math.all(Field<int2>(map, "changedMin") < Field<int2>(map, "changedMax"));
    }

    // Пустых вокселей у воды ниже её уровня нет, а карта воды та же, что при полном пересчёте
    static void Compare(string name)
    {
        var dims = arena.Dims;
        var voxels = arena.Voxels.AsReadOnlySpan();
        int layer = dims.x * dims.z, holes = 0;
        for (int y = 1; y < seaTop; y++)
            for (int z = 1; z < dims.z - 1; z++)
                for (int x = 1; x < dims.x - 1; x++)
                {
                    int i = y * layer + z * dims.x + x;
                    if (voxels[i] == VoxelBlocks.Air && (voxels[i - 1] == VoxelBlocks.Water || voxels[i + 1] == VoxelBlocks.Water ||
                        voxels[i - dims.x] == VoxelBlocks.Water || voxels[i + dims.x] == VoxelBlocks.Water ||
                        voxels[i - layer] == VoxelBlocks.Water || voxels[i + layer] == VoxelBlocks.Water))
                        holes++;
                }

        object map = Map;
        var type = map.GetType();
        object full = Activator.CreateInstance(type, dims.xz);
        var tops = new NativeArray<int>(layer, Allocator.TempJob);
        for (int i = 0; i < layer; i++)
            tops[i] = seaTop;
        var handle = (JobHandle)type.GetMethod("ScheduleDepth").Invoke(full, new object[] { arena.Voxels, dims, tops, 0, dims.z, default(JobHandle) });
        handle = (JobHandle)type.GetMethod("ScheduleShore").Invoke(full, new object[] { handle });
        handle = (JobHandle)type.GetMethod("ScheduleEncode").Invoke(full, new object[] { 0, dims.z, arena.Shape != ArenaShape.Base, handle });
        handle.Complete();
        tops.Dispose();
        int Differ<T>(NativeArray<T> a, NativeArray<T> b) where T : struct => a.Zip(b, (p, q) => p.Equals(q) ? 0 : 1).Sum();
        int depth = Differ(Field<NativeArray<byte>>(map, "depth"), Field<NativeArray<byte>>(full, "depth"));
        int top = Differ(Field<NativeArray<byte>>(map, "top"), Field<NativeArray<byte>>(full, "top"));
        int shore = Field<NativeArray<float>>(map, "shore").Zip(Field<NativeArray<float>>(full, "shore"), (p, q) => math.abs(p - q) < 0.01f ? 0 : 1).Sum();
        int pixels = Differ(Field<Texture2D>(map, "texture").GetPixelData<ushort>(0), Field<Texture2D>(full, "texture").GetPixelData<ushort>(0));
        ((IDisposable)full).Dispose();
        Log($"  {name}: пустот у воды {holes}, отличия от полного пересчёта — глубина {depth}, верх {top}, берег {shore}, пиксели {pixels}");
        Require(depth + top + shore + pixels == 0, name + ": карта воды верна");
        // Карман воздуха под листвой или настилом мог остаться от генерации: его вода не трогает, пока рядом не копают
        if (name == "после генерации")
            holesAtStart = holes;
        Require(holes <= holesAtStart, name + ": вода заполнила всё, чего касается");
    }

    static int holesAtStart;

    // Голый берег вровень с водой: за спиной length столбцов суши без построек. skip — место, которое уже перекопали
    static void FindShore(out int3 shore, out int3 inland, int length, int3? skip = null)
    {
        var dims = arena.Dims;
        foreach (var step in new[] { new int2(1, 0), new int2(-1, 0), new int2(0, 1), new int2(0, -1) })
            for (int z = 140; z < dims.z - 140; z += 4)
                for (int x = 140; x < dims.x - 140; x++)
                {
                    var at = new int2(x, z);
                    if (skip is { } used && math.distance(used.xz, at) < 90f || !arena.IsWaterAt(x - step.x, z - step.y) || !Bare(at))
                        continue;
                    bool dry = true;
                    for (int i = 1; i <= length && dry; i++)
                        dry = Bare(at + step * i) && Bare(at + step * i + step.yx * 3) && Bare(at + step * i - step.yx * 3);
                    if (!dry)
                        continue;
                    shore = new int3(x, seaTop - 1, z);
                    inland = new int3(step.x, 0, step.y);
                    return;
                }
        throw new InvalidOperationException("Голого берега нет, нужен другой сид");
    }

    static bool Bare(int2 c)
    {
        int y = arena.GroundY(c.x, c.y);
        return y >= seaTop && y <= seaTop + 6 && arena.SurfaceY(c.x, c.y) == y;
    }

    static void Shot(string name, int3 at, int3 inland)
    {
        var target = Center(at) + (Vector3)(float3)inland * 1.5f;
        var position = target - (Vector3)(float3)inland * 5f + new Vector3(inland.z, 0f, inland.x) * 3f + Vector3.up * 5f;
        var go = new GameObject("Probe Camera");
        var cam = go.AddComponent<Camera>();
        cam.CopyFrom(Camera.main);
        cam.GetUniversalAdditionalCameraData().renderPostProcessing = true;
        cam.transform.SetPositionAndRotation(position, Quaternion.LookRotation(target - position));
        cam.fieldOfView = 55f;
        var rt = new RenderTexture(1280, 720, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        cam.targetTexture = rt;
        cam.Render();
        RenderTexture.active = rt;
        var image = new Texture2D(1280, 720, TextureFormat.RGB24, false);
        image.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0);
        image.Apply();
        File.WriteAllBytes($"{Folder}/{name}.png", image.EncodeToPNG());
        RenderTexture.active = null;
        cam.targetTexture = null;
        Object.DestroyImmediate(rt);
        Object.DestroyImmediate(image);
        Object.DestroyImmediate(go);
    }

    static void Require(bool valid, string label)
    {
        if (!valid)
            throw new InvalidOperationException(label);
    }
}
