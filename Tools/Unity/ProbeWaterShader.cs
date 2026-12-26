using System.Text;
using UnityEditor;
using UnityEditor.Rendering;
using UnityEngine;
using UnityEngine.Rendering;

// Шейдер воды для WebGL без сборки игры: собирает проход под GLES 3.0 (WebGL 2) со всеми сочетаниями теней и тумана
// и печатает ошибки, предупреждения, размер кода и число чтений текстур. Сцена не нужна.
// Запуск: unity command run_script --file Tools/Unity/ProbeWaterShader.cs --project-path "<путь к проекту>"
public static class ProbeWaterShader
{
    static readonly string[] Shadows = { null, "_MAIN_LIGHT_SHADOWS", "_MAIN_LIGHT_SHADOWS_CASCADE" };
    static readonly string[] Fogs = { null, "FOG_LINEAR", "FOG_EXP2" };

    public static string Main()
    {
        var shader = Shader.Find("NoobGenerals/VoxelWater");
        var pass = ShaderUtil.GetShaderData(shader).GetSubshader(0).GetPass(0);
        var report = new StringBuilder();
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
        report.Append(failed == 0 ? "PASS" : $"FAIL: не собралось {failed}");
        return report.ToString();
    }
}
