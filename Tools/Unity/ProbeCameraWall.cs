using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

// Камера игрока вплотную к стенам: спиной к стене руин, в углу, в дверном проёме, обычный вид и прицел.
// Для каждого места считает, какую долю экрана закрывает модель игрока (кадр с моделью против кадра без неё),
// и снимает экран в Temp/CameraWall/<метка>. Отчёт — Temp/CameraWall/<метка>.txt, последняя строка — DONE или FAIL.
// С третьим аргументом true ещё отводит игрока от стены и из угла по шагу: по этим замерам выбраны пороги TightCamera.
// Сид карты задан, поэтому снимки до и после правки сделаны в одних и тех же местах.
// Запуск в Play Mode сцены Base с закрытыми окнами, профиль временный, около минуты. После пробы — editor.playmode stop:
//     unity command script run --file Tools/Unity/ProbeCameraWall.cs --args "[\"after\", 7]"
public static class ProbeCameraWall
{
    const string Folder = "Temp/CameraWall";
    const string Owner = nameof(ProbeCameraWall);
    const int Land = 1;
    const float Radius = 0.28f;

    static UnityEngine.EventSystems.EventTrigger runner;
    static string tag;
    static int seed;
    static bool steps;
    static int gameViewSize;
    static CharacterHealth player;
    static SurvivorShooter shooter;
    static StarterAssets.ThirdPersonController controller;
    static Animator animator;

    static void Log(string line) => File.AppendAllText($"{Folder}/{tag}.txt", line + "\n");

    public static string Main(string tag = "after", int seed = 7, bool steps = false)
    {
        if (!Application.isPlaying || !Object.FindAnyObjectByType<BaseHub>() || LoopGui.ModalOpen)
            throw new InvalidOperationException("Нужен Play Mode сцены Base с закрытыми окнами.");
        if (Profile.ActiveProbe != null)
            throw new InvalidOperationException($"Уже идёт проверка {Profile.ActiveProbe}.");
        ProbeCameraWall.tag = tag;
        ProbeCameraWall.seed = seed;
        ProbeCameraWall.steps = steps;
        Application.runInBackground = true;
        Directory.CreateDirectory($"{Folder}/{tag}");
        File.WriteAllText($"{Folder}/{tag}.txt", $"START сид {seed}\n");
        gameViewSize = (int)SizeIndex().GetValue(GameView());
        Profile.BeginProbe(Owner, JsonUtility.FromJson<Profile.Data>(JsonUtility.ToJson(Profile.Current)), _ => { });
        EditorApplication.playModeStateChanged += OnPlayState;
        runner = new GameObject(Owner).AddComponent<UnityEngine.EventSystems.EventTrigger>();
        Object.DontDestroyOnLoad(runner.gameObject);
        runner.StartCoroutine(Run());
        return $"{Folder}/{tag}.txt";
    }

    static EditorWindow GameView() => EditorWindow.GetWindow(typeof(Editor).Assembly.GetType("UnityEditor.GameView"), false, null, false);

    static System.Reflection.PropertyInfo SizeIndex() => typeof(Editor).Assembly.GetType("UnityEditor.GameView")
        .GetProperty("selectedSizeIndex", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);

    static void OnPlayState(PlayModeStateChange state)
    {
        if (state == PlayModeStateChange.ExitingPlayMode)
            Restore();
    }

    static void Restore()
    {
        SceneManager.sceneLoaded -= SetSeed;
        EditorApplication.playModeStateChanged -= OnPlayState;
        if (Profile.ActiveProbe != Owner)
            return;
        Profile.LastRaid = null;
        Profile.EndProbe(Owner);
        SizeIndex().SetValue(GameView(), gameViewSize);
    }

    // После Awake у RaidDirector (он ставит случайный сид) и до Start у арены (там начинается генерация)
    static void SetSeed(Scene scene, LoadSceneMode mode) => Object.FindAnyObjectByType<VoxelArena>().Seed = seed;

    static IEnumerator Run()
    {
        var steps = new Stack<IEnumerator>();
        steps.Push(Test());
        while (steps.Count > 0)
        {
            var step = steps.Peek();
            bool more;
            try { more = step.MoveNext(); }
            catch (Exception error)
            {
                Restore();
                Log("FAIL " + error);
                throw;
            }
            if (!more)
                steps.Pop();
            else if (step.Current is IEnumerator nested)
                steps.Push(nested);
            else
                yield return step.Current;
        }
        // Профиль возвращает выход из Play Mode: вылазка ещё идёт и может записать свой итог
        Log("DONE");
    }

    struct Place
    {
        public string name;
        public Vector3 feet;
        public Vector3 look;
    }

    static IEnumerator Test()
    {
        SceneManager.sceneLoaded += SetSeed;
        RaidDirector.Depart(ArenaShape.Island);
        float limit = Time.realtimeSinceStartup + 150f;
        yield return null;
        while (!(RaidDirector.Current && RaidDirector.Current.Populated && !ArenaLoadingScreen.IsShown))
        {
            if (Time.realtimeSinceStartup > limit)
                throw new TimeoutException("Загрузка вылазки");
            yield return null;
        }
        foreach (var bot in Object.FindObjectsByType<ShooterBot>())
            bot.gameObject.SetActive(false);
        shooter = Array.Find(Object.FindObjectsByType<SurvivorShooter>(), s => !s.BotControlled);
        player = shooter.GetComponent<CharacterHealth>();
        controller = shooter.GetComponent<StarterAssets.ThirdPersonController>();
        animator = shooter.GetComponent<Animator>();
        // Мышь пользователя не должна крутить камеру во время снимков
        shooter.GetComponent<PlayerInput>().enabled = false;
        shooter.GetComponent<StarterAssets.StarterAssetsInputs>().look = Vector2.zero;
        PlayModeWindow.SetCustomRenderingResolution(960, 540, "Probe 960x540");
        yield return new WaitForSecondsRealtime(1f);

        var places = FindPlaces();
        foreach (var place in places)
        {
            foreach (bool aim in new[] { false, true })
                foreach (float pitch in new[] { 0f, -20f, 35f })
                {
                    if (pitch != 0f && place.name == "open")
                        continue;
                    yield return Stand(place.feet, place.look, pitch, aim);
                    yield return Measure($"{place.name}_{(aim ? "aim" : "view")}_{pitch:0}", true);
                }
        }

        shooter.AimInput = false;
        if (!steps)
            yield break;

        // Отход от стены: порог по расстоянию камеры до тела
        var wall = places.Find(p => p.name == "wall");
        foreach (bool aim in new[] { false, true })
            for (float step = 0f; step < 1.7f; step += 0.2f)
            {
                yield return Stand(wall.feet + wall.look * step, wall.look, 0f, aim);
                yield return Measure($"step {step:0.0} {(aim ? "aim" : "view")}", false);
            }
        // Отход вбок от угла: сколько места справа нужно камере, чтобы модель не закрывала экран
        var corner = places.Find(p => p.name == "corner");
        if (corner.name != null)
            foreach (bool aim in new[] { false, true })
                for (float step = 0f; step < 0.65f; step += 0.1f)
                {
                    yield return Stand(corner.feet - Vector3.Cross(Vector3.up, corner.look) * step, corner.look, 0f, aim);
                    yield return Measure($"side {step:0.00} {(aim ? "aim" : "view")}", false);
                }
        shooter.AimInput = false;
    }

    static IEnumerator Stand(Vector3 feet, Vector3 look, float pitch, bool aim)
    {
        var body = player.GetComponent<CharacterController>();
        body.enabled = false;
        player.transform.SetPositionAndRotation(feet + Vector3.up * 0.03f, Quaternion.LookRotation(look));
        body.enabled = true;
        controller.SetCameraYaw(Quaternion.LookRotation(look).eulerAngles.y);
        controller.AddCameraRotation(pitch, 0f);
        shooter.AimInput = aim;
        // Затухание камеры за игроком 0,3 с, подъём ствола 0,13 с
        yield return new WaitForSeconds(0.6f);
    }

    static float ToBody(Vector3 from)
    {
        var a = animator.GetBoneTransform(HumanBodyBones.Hips).position;
        var b = animator.GetBoneTransform(HumanBodyBones.Head).position;
        float t = Mathf.Clamp01(Vector3.Dot(from - a, b - a) / (b - a).sqrMagnitude);
        return Vector3.Distance(from, Vector3.Lerp(a, b, t));
    }

    static IEnumerator Measure(string name, bool shot)
    {
        yield return new WaitForEndOfFrame();
        var camera = Camera.main;
        float share = PlayerShare(camera);
        bool hidden = player.GetComponentInChildren<SkinnedMeshRenderer>().shadowCastingMode == ShadowCastingMode.ShadowsOnly;
        Log($"{name}: модель {share * 100f:0.0}% экрана{(hidden ? " (скрыта)" : "")}, камера до оси тела {ToBody(camera.transform.position):0.00} м, " +
            $"в осях игрока {player.transform.InverseTransformPoint(camera.transform.position):F2}");
        if (!shot)
            yield break;
        var frame = ScreenCapture.CaptureScreenshotAsTexture();
        File.WriteAllBytes($"{Folder}/{tag}/{name.Replace(' ', '_')}.png", frame.EncodeToPNG());
        Object.Destroy(frame);
    }

    // Два кадра той же камеры: как есть и с моделью, от которой осталась только тень
    static float PlayerShare(Camera camera)
    {
        var target = RenderTexture.GetTemporary(480, 270, 24);
        var with = Render(camera, target);
        var renderers = player.GetComponentsInChildren<Renderer>();
        var modes = new ShadowCastingMode[renderers.Length];
        for (int i = 0; i < renderers.Length; i++)
        {
            modes[i] = renderers[i].shadowCastingMode;
            renderers[i].shadowCastingMode = ShadowCastingMode.ShadowsOnly;
        }
        var without = Render(camera, target);
        for (int i = 0; i < renderers.Length; i++)
            renderers[i].shadowCastingMode = modes[i];
        RenderTexture.ReleaseTemporary(target);
        int changed = 0;
        for (int i = 0; i < with.Length; i++)
            if (Math.Abs(with[i].r - without[i].r) > 8 || Math.Abs(with[i].g - without[i].g) > 8 || Math.Abs(with[i].b - without[i].b) > 8)
                changed++;
        return (float)changed / with.Length;
    }

    static Color32[] Render(Camera camera, RenderTexture target)
    {
        var request = new RenderPipeline.StandardRequest { destination = target };
        RenderPipeline.SubmitRenderRequest(camera, request);
        var old = RenderTexture.active;
        RenderTexture.active = target;
        var texture = new Texture2D(target.width, target.height, TextureFormat.RGBA32, false);
        texture.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
        RenderTexture.active = old;
        var pixels = texture.GetPixels32();
        Object.Destroy(texture);
        return pixels;
    }

    static float Free(Vector3 feet, float height, Vector3 direction, float max) =>
        Physics.Raycast(feet + Vector3.up * height, direction, out var hit, max, Land, QueryTriggerInteraction.Ignore) ? hit.distance : max;

    // Сплошная стена вплотную: луч на всех высотах тела
    static bool Touches(Vector3 feet, Vector3 direction)
    {
        foreach (float height in new[] { 0.5f, 1f, 1.4f, 1.6f })
            if (Free(feet, height, direction, 1f) > Radius + 0.12f)
                return false;
        return true;
    }

    static Vector3 Push(Vector3 feet, Vector3 direction)
    {
        var bottom = feet + Vector3.up * (Radius + 0.3f);
        var top = feet + Vector3.up * (1.8f - Radius);
        return Physics.CapsuleCast(bottom, top, Radius, direction, out var hit, 1.2f, Land, QueryTriggerInteraction.Ignore)
            ? feet + direction * Mathf.Max(0f, hit.distance - 0.03f)
            : feet;
    }

    // Ближайшие к центру руин места каждого вида: точки NavMesh по сетке, прижатые к стене
    static List<Place> FindPlaces()
    {
        var cache = Object.FindAnyObjectByType<RaidCache>();
        var center = cache ? cache.transform.position : player.transform.position;
        Log($"центр поиска: {(cache ? "ценный ящик" : "игрок")} {center:F1}");
        var points = new List<Vector3>();
        for (float x = -30f; x <= 30f; x += 0.5f)
            for (float z = -30f; z <= 30f; z += 0.5f)
                if (NavMesh.SamplePosition(center + new Vector3(x, 0f, z), out var hit, 1.5f, NavMesh.AllAreas))
                    points.Add(hit.position);
        points.Sort((a, b) => (a - center).sqrMagnitude.CompareTo((b - center).sqrMagnitude));

        var found = new List<Place>();
        void Add(string name, Vector3 feet, Vector3 look)
        {
            if (found.Exists(p => p.name == name))
                return;
            found.Add(new Place { name = name, feet = feet, look = look });
            Log($"место {name}: {feet:F2}, взгляд {look:F0}");
        }

        foreach (var point in points)
            for (int i = 0; i < 4; i++)
            {
                var look = Quaternion.Euler(0f, i * 90f, 0f) * Vector3.forward;
                var right = Vector3.Cross(Vector3.up, look);
                var back = Push(point, -look);
                if (Free(back, 1.2f, look, 5f) >= 2.5f && Touches(back, -look))
                {
                    if (Free(back, 1.2f, right, 2f) > 1.2f && Free(back, 1.2f, -right, 2f) > 1.2f)
                        Add("wall", back, look);
                    var corner = Push(back, right);
                    if (Touches(corner, right) && Touches(corner, -look))
                        Add("corner", corner, look);
                    corner = Push(back, -right);
                    if (Touches(corner, -right) && Touches(corner, -look))
                        Add("corner_left", corner, look);
                }
                // Проём: косяки с двух сторон, перемычка сверху, вперёд и назад свободно
                float width = Free(point, 1.2f, right, 2f) + Free(point, 1.2f, -right, 2f);
                if (width < 2.2f && Free(point, 0.5f, right, 2f) + Free(point, 0.5f, -right, 2f) < 2.2f &&
                    Free(point, 1.2f, Vector3.up, 3f) < 2.5f && Free(point, 1.2f, look, 3f) > 2f && Free(point, 1.2f, -look, 3f) > 2f)
                {
                    Add("door_through", point, look);
                    Add("door_side", Push(point, right), -right);
                }
                if (Free(point, 1.2f, -look, 8f) >= 8f && Free(point, 1.2f, look, 8f) >= 8f && Free(point, 1.2f, right, 3f) >= 3f)
                    Add("open", point, look);
            }
        foreach (var name in new[] { "wall", "corner", "door_through", "door_side", "open" })
            if (!found.Exists(p => p.name == name))
                Log($"ПРОПУСК {name}: место не найдено, нужен другой сид");
        return found;
    }
}
