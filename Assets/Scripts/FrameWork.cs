using System;
using System.Diagnostics;
using Unity.Profiling;
using UnityEngine;

/// <summary>
/// Работа из таблицы FrameBudget. pack делает одну маленькую пачку и отвечает, была ли она: после false работу
/// до следующего кадра не зовут. Отвечать true без дела нельзя: такая работа займёт весь остаток кадра.
/// В профайлере работа видна меткой FrameWork.имя
/// </summary>
public sealed class FrameWork
{
    // Самая долгая пачка забывается понемногу с каждой новой: один случайный выброс не держит работу вечно
    const double LongestPackFade = 0.95;

    public readonly string name;
    readonly Func<bool> pack;
    readonly ProfilerMarker marker;
    double longestPackMs;
    int idleFrame = -1;
    // Первый вызов — первый запуск кода работы, он бывает долгим: его длина не запоминается
    bool called;

    public FrameWork(string name, Func<bool> pack)
    {
        this.name = name;
        this.pack = pack;
        marker = new ProfilerMarker("FrameWork." + name);
    }

    /// <summary>Самая долгая из последних пачек, мс</summary>
    public double LongestPackMs => longestPackMs;

    /// <summary>В кадре осталось время на самую долгую из последних пачек: длину следующей заранее не угадать</summary>
    public bool FitsInFrame => FrameBudget.LeftMs >= longestPackMs;

    public bool Run()
    {
        if (idleFrame == Time.frameCount)
            return false;

        long start = Stopwatch.GetTimestamp();
        bool done;
        using (marker.Auto())
            done = pack();
        double ms = (Stopwatch.GetTimestamp() - start) * FrameBudget.MsPerTick;
        FrameBudget.AddWorkMs(ms);

        if (!done)
            idleFrame = Time.frameCount;
        else if (called)
            longestPackMs = Math.Max(ms, longestPackMs * LongestPackFade);
        called = true;
        return done;
    }
}
