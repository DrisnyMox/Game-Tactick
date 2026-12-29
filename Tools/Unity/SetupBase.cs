/// <summary>
/// Точка входа для пересборки сцены базы из CLI (Tools/Unity).
/// Логика сборки вынесена в Assets/Loop/Editor/BaseSceneBuilder.cs, чтобы её могли вызывать и SetupBase, и SetupLoop.
/// Запуск: unity command script run --file Tools/Unity/SetupBase.cs
/// </summary>
public static class SetupBase
{
    public static string Main() => BaseSceneBuilder.Main();
}
