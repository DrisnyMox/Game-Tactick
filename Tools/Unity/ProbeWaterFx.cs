using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using StarterAssets;
using Unity.Collections;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using Object = UnityEngine.Object;

// Эффекты касания воды в Play Mode сцены Raid после генерации: раскадровка 3×2 по времени в Temp/WaterShots/fx_*.png.
// Сценарии идут через игровой код, а не прямым вызовом частиц:
//  shot — игрок стреляет из своего ствола под ноги в воду, bullet — попадание крупно, pellets — залп дробовика, grenade — бросок гранаты и взрыв под водой, shore — взрыв на берегу,
//  cost — цена эффектов в разгар подводного взрыва: видеокарта в 1920×1080 и вызовы на процессоре;
//  stone — падает каменный обломок, log — падает ствол, body — взрывом бросает рейдера, walk и run — игрок идёт и бежит по мели,
//  wade — бежит с суши по кромке, play и stroll — бег и шаг с камеры игрока, legsrun и legs — то же крупно у ног.
// Время на время съёмки идёт ровно по 1/60 с на кадр, поэтому раскадровка не зависит от скорости редактора.
// Профиль перед Raid сохранить (AGENTS.md).
// Запуск: unity command run_script --file Tools/Unity/ProbeWaterFx.cs --args "[\"bullet\"]" --timeout_ms 60000 --project-path "<путь к проекту>"
public static class ProbeWaterFx
{
    const string Folder = "Temp/WaterShots";
    const int Columns = 2, Rows = 3, Width = 960, Height = 540;
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;

    static VoxelArena arena;
    static WaterFx fx;
    static Vector3 spot, toSea;

    public static async Task<string> Main(string scenario)
    {
        arena = Object.FindAnyObjectByType<VoxelArena>();
        fx = WaterFx.Current;
        if (arena == null || arena.IsGenerating || fx == null)
            return "Карта ещё генерируется или в сцене нет WaterFx";
        Application.runInBackground = true;
        Directory.CreateDirectory(Folder);
        FindShallow();
        var player = Object.FindObjectsByType<SurvivorShooter>().First(s => !s.BotControlled);
        var side = Vector3.Cross(Vector3.up, toSea);
        var health = player.GetComponent<CharacterHealth>();
        if (health.IsDead)
            return "Игрок уничтожен: начните вылазку заново";
        // Дальность эффектов считается от камеры игрока: он стоит на берегу за местом съёмки и переживает взрывы
        health.SetMaxHealth(1e6f);
        Place(player, Shore() - toSea * 1.5f);
        Time.captureDeltaTime = 1f / 60f;
        try
        {
            for (int i = 0; i < 20; i++)
                await Awaitable.NextFrameAsync();
            switch (scenario)
            {
                case "shot":
                {
                    Place(player, spot - toSea * 4f);
                    var cam = Camera.main.transform;
                    player.GetComponent<ThirdPersonController>().SetCameraYaw(Quaternion.LookRotation(toSea).eulerAngles.y);
                    typeof(ThirdPersonController).GetField("_cinemachineTargetPitch", Any).SetValue(player.GetComponent<ThirdPersonController>(), 14f);
                    typeof(SurvivorShooter).GetField("ammo", Any).SetValue(player, player.MagazineSize);
                    player.AimInput = true;
                    for (int i = 0; i < 40; i++)
                        await Awaitable.NextFrameAsync();
                    player.FireInput = true;
                    try
                    {
                        await Film(scenario, () => cam.position, () => cam.position + cam.forward, 0.05f, 0.15f, 0.3f, 0.45f, 0.6f, 0.9f);
                    }
                    finally
                    {
                        player.FireInput = false;
                        player.AimInput = false;
                    }
                    break;
                }
                case "bullet":
                case "pellets":
                {
                    var from = spot - toSea * 9f + Vector3.up * 1.6f;
                    var splash = typeof(SurvivorShooter).GetMethod("SplashBullet", Any);
                    int count = scenario == "bullet" ? 1 : 12;
                    for (int i = 0; i < count; i++)
                    {
                        var spread = count == 1 ? Vector2.zero : UnityEngine.Random.insideUnitCircle * 0.6f;
                        var to = spot + side * spread.x + toSea * (spread.y * 3f);
                        to += (to - from).normalized * 0.5f;
                        splash.Invoke(null, new object[] { from, to, count == 1 ? 1f : 0.62f, true });
                    }
                    await Film(scenario, () => spot - toSea * 2.9f + side * 0.9f + Vector3.up * 1.4f, () => spot + Vector3.up * 0.35f, 0.05f, 0.15f, 0.3f, 0.5f, 0.75f, 1.05f);
                    break;
                }
                case "grenade":
                case "shore":
                {
                    var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Weapons/Grenade.prefab").GetComponent<Grenade>();
                    var target = scenario == "grenade" ? spot : Shore() + Vector3.up * 0.3f - toSea * 0.4f;
                    var grenade = Object.Instantiate(prefab, scenario == "grenade" ? target + Vector3.up * 3f - toSea * 1.5f : target, Quaternion.identity);
                    grenade.Launch(health, scenario == "grenade" ? toSea * 1.9f + Vector3.down * 2f : Vector3.zero, new Collider[0]);
                    if (scenario == "grenade")
                        await Film("plop", () => target - toSea * 2.6f + side + Vector3.up * 1.3f, () => target, 0.5f, 0.58f, 0.7f, 0.85f, 1.1f, 1.4f);
                    typeof(Grenade).GetField("explodeTime", Any).SetValue(grenade, Time.time);
                    var view = scenario == "grenade" ? side * 4f - toSea * 13f : side * 11f + toSea * 7f;
                    await Film(scenario, () => target + view + Vector3.up * 4.5f, () => target + Vector3.up * 1.6f, 0.06f, 0.2f, 0.45f, 0.8f, 1.3f, 2.2f);
                    break;
                }
                case "cost":
                    return await Cost(side);
                case "stone":
                    Drop(new int3(4, 3, 4), VoxelBlocks.Stone, spot + Vector3.up * 3f, Quaternion.Euler(20f, 30f, 10f), Vector3.down * 2f, Vector3.zero);
                    await Film(scenario, () => spot - toSea * 4f + side * 1.5f + Vector3.up * 1.8f, () => spot + Vector3.up * 0.4f, 0.5f, 0.6f, 0.75f, 0.95f, 1.25f, 1.7f);
                    break;
                case "log":
                    // Стоит торцом и заваливается, как срубленная пальма
                    Drop(new int3(2, 26, 2), VoxelBlocks.Wood, spot - side * 2.5f + Vector3.up * 0.2f, Quaternion.Euler(0f, Quaternion.LookRotation(side).eulerAngles.y, 0f) * Quaternion.Euler(38f, 0f, 0f), Vector3.zero, Vector3.Cross(Vector3.up, side) * 0.9f);
                    await Film(scenario, () => spot - toSea * 8f + Vector3.up * 3f, () => spot + Vector3.up * 0.5f, 0.6f, 0.8f, 1f, 1.2f, 1.5f, 2f);
                    break;
                case "body":
                {
                    var raider = CharacterHealth.All.First(c => c != health);
                    raider.Revive(spot - side * 2f + Vector3.up * 1.2f, Quaternion.LookRotation(side));
                    await Awaitable.NextFrameAsync();
                    raider.OnBlast(raider.transform.position - side * 1.5f + Vector3.up * 0.2f, 6f, 1000f, 9f, 1.2f, health);
                    await Film(scenario, () => spot - toSea * 6.5f + Vector3.up * 2.4f, () => spot + Vector3.up * 0.4f, 0.45f, 0.65f, 0.85f, 1.05f, 1.3f, 1.8f);
                    break;
                }
                case "walk":
                case "run":
                case "play":
                case "stroll":
                case "legs":
                case "legsrun":
                case "wade":
                {
                    // wade — бегом с суши по кромке воды, play — бег глазами игрока, с камеры за спиной
                    var way = scenario == "wade" ? toSea : side;
                    Place(player, scenario == "wade" ? Shore() - toSea * 1.5f : spot - side * 4f + Vector3.up * 0.1f);
                    var eye = Camera.main.transform;
                    // Камень на пути остановил бы игрока, и шагов в кадре не было бы
                    if (scenario != "wade" && Physics.SphereCast(spot - side * 4f + Vector3.up * 0.4f, 0.35f, side, out _, 10f, 1))
                    {
                        way = -side;
                        if (Physics.SphereCast(spot + side * 4f + Vector3.up * 0.4f, 0.35f, way, out _, 10f, 1))
                            return "Путь в обе стороны закрыт камнями: начните вылазку заново";
                        Place(player, spot + side * 4f + Vector3.up * 0.1f);
                    }
                    var input = player.GetComponent<StarterAssetsInputs>();
                    player.GetComponent<ThirdPersonController>().SetCameraYaw(Quaternion.LookRotation(way).eulerAngles.y);
                    input.move = Vector2.up;
                    input.sprint = scenario is not ("walk" or "stroll" or "legs");
                    try
                    {
                        if (scenario is "play" or "stroll")
                            await Film(scenario, () => eye.position, () => eye.position + eye.forward, 0.9f, 1f, 1.1f, 1.2f, 1.35f, 1.5f);
                        else if (scenario is "legs" or "legsrun")
                        {
                            // Та же камера игрока, но крупно у воды: издали брызги от пены не отличить
                            fieldOfView = 17f;
                            await Film(scenario, () => eye.position, () => player.transform.position + Vector3.up * 0.75f, 0.8f, 0.9f, 1f, 1.1f, 1.2f, 1.3f);
                        }
                        else if (scenario == "wade")
                            await Film(scenario, () => player.transform.position + side * 1.9f + toSea * 1.4f + Vector3.up * 1.7f, () => player.transform.position + Vector3.up * 0.4f, 0.55f, 0.62f, 0.69f, 0.76f, 0.83f, 0.9f);
                        else
                            await Film(scenario, () => player.transform.position - toSea * 2.7f + side * 2f + Vector3.up * 1.9f, () => player.transform.position + Vector3.up * 0.55f, 0.9f, 1f, 1.1f, 1.2f, 1.35f, 1.5f);
                    }
                    finally
                    {
                        input.move = Vector2.zero;
                        input.sprint = false;
                    }
                    break;
                }
                default:
                    return "Нет такого сценария: " + scenario;
            }
        }
        finally
        {
            Time.captureDeltaTime = 0f;
            fieldOfView = 50f;
        }
        var alive = fx.GetComponentsInChildren<ParticleSystem>().Select(s => $"{s.name} {s.particleCount}");
        return $"{Folder}/fx_{scenario}.png, место {spot}, живых частиц в конце: {string.Join(", ", alive)}";
    }

    // Кадр стоит: разница двух снимков одного момента с частицами и без них
    static async Task<string> Cost(Vector3 side)
    {
        var timer = System.Diagnostics.Stopwatch.StartNew();
        fx.Blast(spot + Vector3.down * 0.3f, 7f);
        double blast = timer.Elapsed.TotalMilliseconds;
        timer.Restart();
        for (int i = 0; i < 10; i++)
            fx.Impact(spot + side * i, Vector3.down * 8f, 0.4f, false);
        double impacts = timer.Elapsed.TotalMilliseconds / 10;
        timer.Restart();
        for (int i = 0; i < 10; i++)
            fx.Bullet(spot + side * (i * 0.3f), toSea, 1f, false);
        double bullets = timer.Elapsed.TotalMilliseconds / 10;
        for (float start = Time.time; Time.time - start < 0.3f;)
            await Awaitable.NextFrameAsync();

        var renderers = fx.GetComponentsInChildren<ParticleSystemRenderer>();
        int alive = fx.GetComponentsInChildren<ParticleSystem>().Sum(s => s.particleCount);
        var go = new GameObject("Probe Camera");
        var cam = go.AddComponent<Camera>();
        cam.CopyFrom(Camera.main);
        cam.enabled = false;
        cam.fieldOfView = 50f;
        cam.transform.position = spot - toSea * 9f + Vector3.up * 3f;
        cam.transform.LookAt(spot + Vector3.up * 1.2f);
        var rt = new RenderTexture(1920, 1080, 24);
        cam.targetTexture = rt;
        var pixel = new Texture2D(1, 1, TextureFormat.RGB24, false);
        double Shots(bool on)
        {
            foreach (var renderer in renderers)
                renderer.enabled = on;
            var best = double.MaxValue;
            for (int pass = 0; pass < 5; pass++)
            {
                var clock = System.Diagnostics.Stopwatch.StartNew();
                for (int i = 0; i < 20; i++)
                    cam.Render();
                // Ждёт видеокарту
                RenderTexture.active = rt;
                pixel.ReadPixels(new Rect(0, 0, 1, 1), 0, 0);
                RenderTexture.active = null;
                best = Math.Min(best, clock.Elapsed.TotalMilliseconds / 20);
            }
            return best;
        }
        Shots(true);
        double without = Shots(false), with = Shots(true);
        cam.targetTexture = null;
        Object.Destroy(rt);
        Object.Destroy(pixel);
        Object.Destroy(go);
        return $"Выпуск на процессоре: взрыв {blast:F2} мс, тело {impacts:F2} мс, пуля {bullets:F2} мс. Кадр 1920×1080 с {alive} частицами: {with:F2} мс, без них {without:F2} мс, разница {with - without:F2} мс";
    }

    static void Place(SurvivorShooter player, Vector3 at)
    {
        var controller = player.GetComponent<CharacterController>();
        controller.enabled = false;
        player.transform.position = at + Vector3.up * 0.4f;
        controller.enabled = true;
    }

    // Мель глубиной в три вокселя, вокруг открытая вода, рядом берег
    static void FindShallow()
    {
        var dims = arena.Dims;
        var steps = new[] { new int2(1, 0), new int2(-1, 0), new int2(0, 1), new int2(0, -1) };
        int Depth(int x, int z)
        {
            if (x < 0 || z < 0 || x >= dims.x || z >= dims.z || !fx.TrySurface(arena.VoxelToWorld(new float3(x + 0.5f, 0f, z + 0.5f)), out float y))
                return 0;
            int top = (int)math.round(arena.WorldToVoxel(new Vector3(0f, y + 0.1f, 0f)).y);
            return top - arena.SurfaceY(x, z);
        }
        for (int z = 120; z < dims.z - 120; z += 5)
            for (int x = 120; x < dims.x - 120; x += 5)
            {
                if (Depth(x, z) != 3)
                    continue;
                foreach (var step in steps)
                {
                    bool open = true;
                    for (int far = -18; far <= 30 && open; far += 3)
                        for (int wide = -18; wide <= 18 && open; wide += 6)
                            open = Depth(x + step.x * far + step.y * wide, z + step.y * far + step.x * wide) > 0;
                    int behind = 24;
                    while (behind < 60 && Depth(x - step.x * behind, z - step.y * behind) > 0)
                        behind += 2;
                    if (!open || behind >= 60)
                        continue;
                    fx.TrySurface(arena.VoxelToWorld(new float3(x + 0.5f, 0f, z + 0.5f)), out float y);
                    spot = arena.VoxelToWorld(new float3(x + 0.5f, 0f, z + 0.5f));
                    spot.y = y;
                    toSea = new Vector3(step.x, 0f, step.y);
                    return;
                }
            }
        throw new InvalidOperationException("Не нашлось открытой мели у берега");
    }

    // Кромка: первая суша от места съёмки к берегу
    static Vector3 Shore()
    {
        var at = spot;
        while (fx.TrySurface(at, out _))
            at -= toSea * arena.VoxelSize;
        return at;
    }

    // Обломок из блоков через тот же код арены, что и настоящий обвал
    static void Drop(int3 size, byte block, Vector3 origin, Quaternion rotation, Vector3 velocity, Vector3 spin)
    {
        var cells = new NativeArray<VoxelArena.RemovedVoxel>(size.x * size.y * size.z, Allocator.Temp);
        int n = 0;
        for (int x = 0; x < size.x; x++)
            for (int y = 0; y < size.y; y++)
                for (int z = 0; z < size.z; z++)
                    cells[n++] = new VoxelArena.RemovedVoxel { cell = new int3(x, y, z), block = block };
        var sorted = typeof(VoxelArena).Assembly.GetType("VoxelFragmentGeometry").GetNestedType("Order", Any);
        if (sorted != null)
        {
            var array = cells.ToArray();
            Array.Sort(array, (System.Collections.Generic.IComparer<VoxelArena.RemovedVoxel>)Activator.CreateInstance(sorted));
            cells.CopyFrom(array);
        }
        var piece = (VoxelFragment)typeof(VoxelArena).GetMethod("SpawnFragment", Any).Invoke(arena, new object[] { cells, origin, rotation });
        typeof(VoxelFragment).GetMethod("FinishRebuild", Any).Invoke(piece, null);
        var body = piece.GetComponent<Rigidbody>();
        body.linearVelocity = velocity;
        body.angularVelocity = spin;
    }

    static float fieldOfView = 50f;

    static async Task Film(string name, Func<Vector3> eye, Func<Vector3> target, params float[] moments)
    {
        var strip = new Texture2D(Width * Columns, Height * Rows, TextureFormat.RGB24, false);
        var go = new GameObject("Probe Camera");
        var cam = go.AddComponent<Camera>();
        cam.CopyFrom(Camera.main);
        cam.GetUniversalAdditionalCameraData().renderPostProcessing = true;
        cam.fieldOfView = fieldOfView;
        cam.farClipPlane = 2000f;
        cam.enabled = false;
        var rt = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4 };
        cam.targetTexture = rt;
        float start = Time.time;
        try
        {
            for (int i = 0; i < moments.Length; i++)
            {
                while (Time.time - start < moments[i])
                    await Awaitable.EndOfFrameAsync();
                var from = eye();
                cam.transform.SetPositionAndRotation(from, Quaternion.LookRotation(target() - from));
                cam.Render();
                RenderTexture.active = rt;
                strip.ReadPixels(new Rect(0, 0, Width, Height), i % Columns * Width, (Rows - 1 - i / Columns) * Height);
                RenderTexture.active = null;
            }
            strip.Apply();
            File.WriteAllBytes($"{Folder}/fx_{name}.png", strip.EncodeToPNG());
        }
        finally
        {
            cam.targetTexture = null;
            Object.Destroy(rt);
            Object.Destroy(strip);
            Object.Destroy(go);
        }
    }
}
