using UnityEditor;

/// <summary>
/// Не даёт перезагрузить код, пока идёт Play Mode: после такой перезагрузки у компонентов пропадают ссылки, и консоль
/// сыплет NullReferenceException, хотя игра исправна. Правки кода, сделанные во время игры, вступают в силу
/// после выхода из неё.
/// </summary>
[InitializeOnLoad]
static class PlayModeReloadLock
{
    static PlayModeReloadLock() => EditorApplication.playModeStateChanged += PlayMode_Changed;

    static void PlayMode_Changed(PlayModeStateChange state)
    {
        if (state == PlayModeStateChange.EnteredPlayMode)
            EditorApplication.LockReloadAssemblies();
        else if (state == PlayModeStateChange.EnteredEditMode)
            EditorApplication.UnlockReloadAssemblies();
    }
}
