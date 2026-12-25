using System;
using System.Reflection;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Держит связь Unity CLI с редактором после перекомпиляции. Пакет com.unity.pipeline 0.7.0 не останавливает свой
/// сервер перед перезагрузкой домена, поэтому он останавливается здесь, а после неё пакет сам запускает новый.
/// Прежний порт при этом может ещё оставаться занятым, поэтому в Assets/Settings/Pipeline/EditorPipelineManager.asset
/// порт должен быть 0 (первый свободный из 7800–7849). С постоянным номером новый сервер не запускается,
/// и CLI молчит до перезапуска редактора. Действующий порт CLI находит сам.
/// </summary>
[InitializeOnLoad]
static class PipelineReloadGuard
{
    // Класс сервера внутренний, поэтому только через рефлексию
    const string ServerType = "Unity.Pipeline.Editor.PipelineServerStartup, Unity.Pipeline.Editor";

    static PipelineReloadGuard()
    {
        var stop = Type.GetType(ServerType)
            ?.GetMethod("StopServer", BindingFlags.Static | BindingFlags.Public);
        if (stop == null)
        {
            Debug.LogWarning("PipelineReloadGuard: в com.unity.pipeline нет PipelineServerStartup.StopServer. " +
                             "Проверь, нужен ли ещё этот обход.");
            return;
        }
        AssemblyReloadEvents.beforeAssemblyReload += () => stop.Invoke(null, null);
    }
}
