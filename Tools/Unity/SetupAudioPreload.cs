using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

// Включает предзагрузку звуков из Assets/Audio (Preload Audio Data): без неё Unity распаковывает клип при первом
// проигрывании, и кадр с первым взрывом гранаты длиннее на ~15 мс. С предзагрузкой клипы сцены готовы к её началу.
// Запускать вне Play после добавления звуков, повторный запуск меняет только новые.
// Запуск: unity command run_script --file Tools/Unity/SetupAudioPreload.cs
public static class SetupAudioPreload
{
    public static string Main()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
            return "Сначала останови Play";
        var changed = new List<string>();
        AssetDatabase.StartAssetEditing();
        try
        {
            foreach (var path in AssetDatabase.FindAssets("t:AudioClip", new[] { "Assets/Audio" }).Select(AssetDatabase.GUIDToAssetPath))
            {
                var importer = (AudioImporter)AssetImporter.GetAtPath(path);
                var settings = importer.defaultSampleSettings;
                if (settings.preloadAudioData)
                    continue;
                settings.preloadAudioData = true;
                importer.defaultSampleSettings = settings;
                importer.SaveAndReimport();
                changed.Add(System.IO.Path.GetFileNameWithoutExtension(path));
            }
        }
        finally
        {
            AssetDatabase.StopAssetEditing();
        }
        return $"предзагрузка включена у {changed.Count}: {string.Join(", ", changed)}";
    }
}
