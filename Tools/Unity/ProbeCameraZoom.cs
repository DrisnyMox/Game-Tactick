using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Unity.Cinemachine;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using Object = UnityEngine.Object;

// Колесо мыши и расстояние камеры игрока (CameraZoom): щелчок, пределы, прицел, открытое окно, переход в вылазку
// и открытый рюкзак. Щелчки идут настоящими событиями мыши через PlayerInput. Снимки — Temp/CameraZoom,
// отчёт — Temp/CameraZoom.txt, последняя строка — PASS или FAIL.
// Запуск в Play Mode сцены Base с закрытыми окнами, колесо не трогать. Фокус редактору не нужен. Профиль временный,
// около минуты. После пробы — editor.playmode stop:
//     unity command script run --file Tools/Unity/ProbeCameraZoom.cs
public static class ProbeCameraZoom
{
    const string Folder = "Temp/CameraZoom";
    const string Report = "Temp/CameraZoom.txt";
    const string Owner = nameof(ProbeCameraZoom);

    static UnityEngine.EventSystems.EventTrigger runner;
    static SurvivorShooter shooter;
    static CinemachineThirdPersonFollow follow;
    static int failed;
    static InputSettings.BackgroundBehavior background;
    static InputSettings.EditorInputBehaviorInPlayMode editorInput;

    static void Log(string line) => File.AppendAllText(Report, line + "\n");

    public static string Main()
    {
        if (!Application.isPlaying || !Object.FindAnyObjectByType<BaseHub>() || LoopGui.ModalOpen)
            throw new InvalidOperationException("Нужен Play Mode сцены Base с закрытыми окнами.");
        if (Profile.ActiveProbe != null)
            throw new InvalidOperationException($"Уже идёт проверка {Profile.ActiveProbe}.");
        Application.runInBackground = true;
        Directory.CreateDirectory(Folder);
        File.WriteAllText(Report, "START\n");
        failed = 0;
        // Без фокуса у Game View Input System отбрасывает события мыши, а вывести окно вперёд Windows даёт не всегда
        var input = InputSystem.settings;
        background = input.backgroundBehavior;
        editorInput = input.editorInputBehaviorInPlayMode;
        input.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
        input.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
        Profile.BeginProbe(Owner, JsonUtility.FromJson<Profile.Data>(JsonUtility.ToJson(Profile.Current)), _ => { });
        EditorApplication.playModeStateChanged += OnPlayState;
        runner = new GameObject(Owner).AddComponent<UnityEngine.EventSystems.EventTrigger>();
        Object.DontDestroyOnLoad(runner.gameObject);
        runner.StartCoroutine(Run());
        return Report;
    }

    static void OnPlayState(PlayModeStateChange state)
    {
        if (state == PlayModeStateChange.ExitingPlayMode)
            Restore();
    }

    static void Restore()
    {
        EditorApplication.playModeStateChanged -= OnPlayState;
        InputSystem.settings.backgroundBehavior = background;
        InputSystem.settings.editorInputBehaviorInPlayMode = editorInput;
        if (Profile.ActiveProbe != Owner)
            return;
        Profile.LastRaid = null;
        Profile.EndProbe(Owner);
    }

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
        Log(failed == 0 ? "PASS" : $"FAIL: {failed}");
    }

    static void FindPlayer()
    {
        shooter = Array.Find(Object.FindObjectsByType<SurvivorShooter>(), s => !s.BotControlled);
        follow = Object.FindAnyObjectByType<CinemachineThirdPersonFollow>();
    }

    static IEnumerator Test()
    {
        FindPlayer();
        float start = follow.CameraDistance;
        yield return Check("base_default", start, true);
        yield return Scroll(1, 1);
        yield return Check("щелчок от себя", start - 0.5f, false);
        yield return Scroll(-1, 1);
        yield return Check("щелчок к себе", start, false);
        yield return Scroll(1, 20);
        yield return Check("base_near", 2f, true);
        yield return Scroll(-1, 20);
        yield return Check("base_far", 6f, true);

        shooter.AimInput = true;
        yield return new WaitForSeconds(0.6f);
        yield return Scroll(1, 4);
        yield return Check("прицел, колесо не действует", 1.8f, false);
        shooter.AimInput = false;
        yield return new WaitForSeconds(0.6f);
        yield return Check("после прицела", 6f, false);

        LoopGui.SetModal(true, shooter.gameObject);
        yield return Scroll(1, 4);
        LoopGui.SetModal(false, shooter.gameObject);
        yield return Check("окно открыто, колесо не действует", 6f, false);

        yield return Scroll(1, 2);
        yield return Check("перед вылазкой", 5f, false);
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
        FindPlayer();
        yield return Check("raid_kept", 5f, true);

        var view = Object.FindAnyObjectByType<RaidLootView>();
        view.SetInventoryOpen(true);
        yield return Scroll(1, 4);
        yield return Check("рюкзак открыт, колесо не действует", 5f, false);
        view.SetInventoryOpen(false);
        yield return Scroll(1, 20);
        yield return Check("raid_near", 2f, true);
        yield return Scroll(-1, 20);
        yield return Check("raid_far", 6f, true);
    }

    static IEnumerator Scroll(int direction, int notches)
    {
        for (int i = 0; i < notches; i++)
        {
            InputSystem.QueueDeltaStateEvent(Mouse.current.scroll, new Vector2(0f, direction));
            yield return null;
            yield return null;
        }
    }

    static IEnumerator Check(string name, float expected, bool shot)
    {
        // За это время сглаживание CameraZoom доезжает до цели
        yield return new WaitForSeconds(0.6f);
        yield return new WaitForEndOfFrame();
        bool ok = Mathf.Abs(follow.CameraDistance - expected) < 0.02f;
        if (!ok)
            failed++;
        Log($"{(ok ? "ok  " : "BAD ")} {name}: {follow.CameraDistance:0.00} м, ждали {expected:0.00}");
        if (!shot)
            yield break;
        var frame = ScreenCapture.CaptureScreenshotAsTexture();
        File.WriteAllBytes($"{Folder}/{name}.png", frame.EncodeToPNG());
        Object.Destroy(frame);
    }
}
