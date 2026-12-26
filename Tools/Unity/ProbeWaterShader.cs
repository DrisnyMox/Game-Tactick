using System.Text;
using UnityEditor;
using UnityEditor.Rendering;
using UnityEngine;
using UnityEngine.Rendering;

// Шейдеры воды, кругов и брызг для WebGL без сборки игры: собирает проход под GLES 3.0 (WebGL 2) со всеми сочетаниями теней и тумана
// и печатает ошибки, предупреждения, размер кода и число чтений текстур. Сцена не нужна.
// Запуск: unity command run_script --file Tools/Unity/ProbeWaterShader.cs --project-path "<путь к проекту>"
public static class ProbeWaterShader
{
    static readonly string[] Names = { "NoobGenerals/VoxelWater", "Game Tactick/Water Ripple", "Game Tactick/Water Crown", "Game Tactick/Water Spray" };
    static readonly string[] Shadows = { null, "_MAIN_LIGHT_SHADOWS", "_MAIN_LIGHT_SHADOWS_CASCADE" };
    static readonly string[] Fogs = { null, "FOG_LINEAR", "FOG_EXP2" };

    public static string Main()
    {
        var report = new StringBuilder();
        int failed = 0;
        foreach (string name in Names)
            failed += Check(name, report);
        report.Append(failed == 0 ? "PASS" : $"FAIL: не собралось {failed}");
        return report.ToString();
    }

    static int Check(string name, StringBuilder report)
    {
        var pass = ShaderUtil.GetShaderData(Shader.Find(name)).GetSubshader(0).GetPass(0);
        report.AppendLine(name);
        int failed = 0;
        foreach (var shadow in Shadows)
            foreach (var fog in Fogs)
            {
                var keywords = System.Array.FindAll(new[] { shadow, fog }, k => k != null);
                foreach (var stage in new[] { ShaderType.Vertex, ShaderType.Fragment })
                {
                    var result = pass.CompileVariant(stage, keywords, ShaderCompilerPlatform.GLES3x, BuildTarget.WebGL, true);
                    if (!result.Success)
                        failed++;
                    foreach (var message in result.Messages)
                        report.AppendLine($"{stage} [{string.Join(" ", keywords)}] {message.severity}: {message.message} ({message.line})");
                    if (stage != ShaderType.Fragment || !result.Success)
                        continue;
                    string code = Encoding.UTF8.GetString(result.ShaderData);
                    int reads = code.Split(new[] { "texture(", "textureLod(", "textureGrad(" }, System.StringSplitOptions.None).Length - 1;
                    report.AppendLine($"[{string.Join(" ", keywords)}] фрагментный: {code.Length} знаков, чтений текстур не больше {reads}");
                }
            }
        return failed;
    }
}
