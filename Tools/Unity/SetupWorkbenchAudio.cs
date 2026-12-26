using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Звуки верстака: импорт клипов из Tools/Audio/build_workbench_sounds.py и ссылки на BaseHub в сцене Base.
// Запуск вне Play Mode: unity command run_script --file Tools/Unity/SetupWorkbenchAudio.cs
public static class SetupWorkbenchAudio
{
    public static string Main()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
            throw new InvalidOperationException("Выйди из Play Mode.");
        foreach (string path in Directory.GetFiles("Assets/Audio/Generated", "Workbench*.wav"))
        {
            var importer = (AudioImporter)AssetImporter.GetAtPath(path.Replace('\\', '/'));
            var settings = importer.defaultSampleSettings;
            settings.loadType = AudioClipLoadType.DecompressOnLoad;
            settings.compressionFormat = AudioCompressionFormat.PCM;
            settings.preloadAudioData = true;
            importer.defaultSampleSettings = settings;
            importer.SaveAndReimport();
        }

        var scene = EditorSceneManager.GetActiveScene();
        if (scene.path != "Assets/Scenes/Base.unity")
        {
            if (scene.isDirty)
                throw new InvalidOperationException($"В сцене {scene.path} есть несохранённые правки.");
            scene = EditorSceneManager.OpenScene("Assets/Scenes/Base.unity");
        }
        var hub = new SerializedObject(UnityEngine.Object.FindAnyObjectByType<BaseHub>());
        BaseSceneBuilder.BindWorkbenchAudio(hub);
        hub.ApplyModifiedPropertiesWithoutUndo();
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        return "Звуки верстака подключены к BaseHub";
    }
}
