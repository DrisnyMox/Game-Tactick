using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;
using UnityEngine.LowLevel;
using UnityEngine.PlayerLoop;

/// <summary>
/// Общий бюджет кадра, как в Voxer. Тяжёлые вычисления игры разбиты на маленькие пачки (FrameWork) и стоят в двух
/// списках, порядок в списке — приоритет. Кадр идёт так:
/// 1. После всех LateUpdate — по одной пачке каждой приоритетной работы: то, что игрок должен увидеть сразу
///    (меши чанков после выстрела).
/// 2. Отрисовка.
/// 3. После отрисовки её длина уже известна. Сначала одна пачка остальных работ по кругу: так работа не застрянет,
///    даже когда свободного времени нет совсем. Потом, пока кадр короче TargetMs, по пачке остальных работ,
///    затем приоритетных, и снова по кругу.
/// Работу ставит её владелец (Add в OnEnable, Remove в OnDisable). Начало кадра и конец отрисовки ловят вставки
/// в цикл Unity (PlayerLoop): событий скриптов в этих местах нет.
/// </summary>
public static class FrameBudget
{
    // Сколько главный поток может занять в кадре, мс: 60 кадров в секунду, на слабом устройстве 30.
    // Меньше 16,7 и 33,3: остаток кадра нужен браузеру на показ кадра. Запас выбран без замера в WebGL
    const float FastTargetMs = 14f, SlowTargetMs = 30f;
    // На экране загрузки игра стоит, и важнее закончить быстрее: кадр длиннее, полоса обновляется ~20 раз в секунду
    const float LoadingTargetMs = 50f;
    // Кадр без работ длиннее первого — переход на 30 кадров, главный поток без работ короче второго — назад на 60.
    // Между ними остаётся прежнее решение, чтобы длина кадра не прыгала туда и обратно
    const float SlowFrameMs = 18f, FastFrameMs = 12f;
    const float DecisionPeriod = 1f;

    /// <summary>Шаг корутины ждёт чужого результата (джобу), а не работает: пачки в нём нет</summary>
    public static readonly object Waiting = new();

    public static readonly double MsPerTick = 1000.0 / Stopwatch.Frequency;

    /// <summary>До какой длины работы заполняют кадр, мс</summary>
    public static float TargetMs { get; private set; } = FastTargetMs;
    /// <summary>Открыт экран загрузки (ArenaLoadingScreen): кадры длиннее, работы идут быстрее</summary>
    public static bool Loading { get; set; }

    /// <summary>Прошлый кадр: главный поток от начала кадра до конца работ, и сколько из него заняли работы, мс</summary>
    public static double LastMainThreadMs { get; private set; }
    public static double LastWorkMs { get; private set; }

    /// <summary>Сколько времени осталось в этом кадре, мс</summary>
    public static double LeftMs => TargetMs - (Stopwatch.GetTimestamp() - frameStartTicks) * MsPerTick;

    static readonly List<FrameWork> priorityList = new();
    static readonly List<FrameWork> otherList = new();
    // Пачка может снять работу или поставить новую: обход идёт по массиву, с которого начался
    static FrameWork[] priorityWorks = Array.Empty<FrameWork>();
    static FrameWork[] otherWorks = Array.Empty<FrameWork>();
    // Работа, которая последней получила обязательную пачку после отрисовки
    static int otherWorksTurn = -1;

    static long frameStartTicks;
    static double workMs;
    static float gameTargetMs = FastTargetMs;
    static double decisionSum;
    static int decisionFrames;
    static float decisionTimer;

    struct FrameStartHook { }
    struct PriorityWorksHook { }
    struct RenderEndHook { }

    // Play Mode входит без перезагрузки домена: списки и вставки прошлого запуска сами не пропадают
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void Install()
    {
        priorityList.Clear();
        otherList.Clear();
        priorityWorks = otherWorks = Array.Empty<FrameWork>();
        otherWorksTurn = -1;
        Loading = false;
        TargetMs = gameTargetMs = FastTargetMs;
        LastMainThreadMs = LastWorkMs = workMs = 0;
        decisionSum = 0;
        decisionFrames = 0;
        decisionTimer = 0f;
        frameStartTicks = Stopwatch.GetTimestamp();

        var loop = PlayerLoop.GetCurrentPlayerLoop();
        RemoveHooks(loop);
        AddHook(loop, typeof(Initialization), null, typeof(FrameStartHook), FrameStart);
        AddHook(loop, typeof(PreLateUpdate), typeof(PreLateUpdate.ScriptRunBehaviourLateUpdate), typeof(PriorityWorksHook), RunPriorityWorks);
        AddHook(loop, typeof(PostLateUpdate), typeof(PostLateUpdate.FinishFrameRendering), typeof(RenderEndHook), RenderEnd);
        PlayerLoop.SetPlayerLoop(loop);

        Application.quitting -= Uninstall;
        Application.quitting += Uninstall;
    }

    static void Uninstall()
    {
        var loop = PlayerLoop.GetCurrentPlayerLoop();
        RemoveHooks(loop);
        PlayerLoop.SetPlayerLoop(loop);
    }

    /// <summary>
    /// Поставить работу в конец своего списка. priority — пачка до отрисовки в каждом кадре, есть время или нет;
    /// иначе — после отрисовки, на оставшееся время
    /// </summary>
    public static void Add(FrameWork work, bool priority)
    {
        (priority ? priorityList : otherList).Add(work);
        UpdateArrays();
    }

    public static void Remove(FrameWork work)
    {
        priorityList.Remove(work);
        otherList.Remove(work);
        UpdateArrays();
    }

    static void UpdateArrays()
    {
        priorityWorks = priorityList.ToArray();
        otherWorks = otherList.ToArray();
        if (otherWorksTurn >= otherWorks.Length)
            otherWorksTurn = -1;
    }

    /// <summary>
    /// Один шаг корутины, которую ведёт таблица работ, а не Unity: от yield до yield. false — пачки не было:
    /// корутины нет, или она ждёт (yield return Waiting)
    /// </summary>
    public static bool RoutinePack(ref IEnumerator routine)
    {
        if (routine == null)
            return false;
        // Корутина может сама обнулить своё поле, поэтому шагаем по копии
        var running = routine;
        if (!running.MoveNext())
        {
            if (routine == running)
                routine = null;
            return true;
        }
        return running.Current != Waiting;
    }

    internal static void AddWorkMs(double ms) => workMs += ms;

    static void FrameStart()
    {
        frameStartTicks = Stopwatch.GetTimestamp();
        UpdateTarget();
        LastWorkMs = workMs;
        workMs = 0;
    }

    // Длину кадра выбирает сам кадр без работ из таблицы: работы подстроятся под любой кадр, а остальное нет
    static void UpdateTarget()
    {
        if (Loading)
        {
            // Кадры загрузки не похожи на игру: решение по ним не принимается
            decisionSum = 0;
            decisionFrames = 0;
            decisionTimer = 0f;
            TargetMs = LoadingTargetMs;
            return;
        }

        decisionSum += LastMainThreadMs - workMs;
        decisionFrames++;
        decisionTimer += Time.unscaledDeltaTime;
        if (decisionTimer >= DecisionPeriod)
        {
            double frameMs = decisionSum / decisionFrames;
            if (frameMs > SlowFrameMs)
                gameTargetMs = SlowTargetMs;
            else if (frameMs < FastFrameMs)
                gameTargetMs = FastTargetMs;
            decisionSum = 0;
            decisionFrames = 0;
            decisionTimer = 0f;
        }
        TargetMs = gameTargetMs;
    }

    static void RunPriorityWorks()
    {
        foreach (var work in priorityWorks)
            work.Run();
    }

    static void RenderEnd()
    {
        RunWorksAfterRender();
        LastMainThreadMs = (Stopwatch.GetTimestamp() - frameStartTicks) * MsPerTick;
    }

    static void RunWorksAfterRender()
    {
        var others = otherWorks;
        for (int step = 1; step <= others.Length; step++)
        {
            int index = (otherWorksTurn + step) % others.Length;
            if (!others[index].Run())
                continue;
            otherWorksTurn = index;
            break;
        }

        bool anyPack;
        do
        {
            anyPack = RunFittingWorks(otherWorks);
            anyPack |= RunFittingWorks(priorityWorks);
        }
        while (anyPack);
    }

    static bool RunFittingWorks(FrameWork[] works)
    {
        bool anyPack = false;
        foreach (var work in works)
            if (work.FitsInFrame && work.Run())
                anyPack = true;
        return anyPack;
    }

    // Вставка в фазу phase: сразу за подсистемой after, а без неё — первой
    static void AddHook(PlayerLoopSystem loop, Type phase, Type after, Type hook, PlayerLoopSystem.UpdateFunction call)
    {
        var phases = loop.subSystemList;
        int p = Array.FindIndex(phases, system => system.type == phase);
        var systems = new List<PlayerLoopSystem>(phases[p].subSystemList);
        int place = 0;
        if (after != null)
        {
            place = systems.FindIndex(system => system.type == after) + 1;
            if (place == 0)
                throw new InvalidOperationException($"В цикле Unity нет {after.Name}: бюджет кадра некуда вставить");
        }
        systems.Insert(place, new PlayerLoopSystem { type = hook, updateDelegate = call });
        phases[p].subSystemList = systems.ToArray();
    }

    static void RemoveHooks(PlayerLoopSystem loop)
    {
        var phases = loop.subSystemList;
        for (int i = 0; i < phases.Length; i++)
            if (phases[i].subSystemList != null)
                phases[i].subSystemList = Array.FindAll(phases[i].subSystemList, system =>
                    system.type != typeof(FrameStartHook) && system.type != typeof(PriorityWorksHook) && system.type != typeof(RenderEndHook));
    }
}
