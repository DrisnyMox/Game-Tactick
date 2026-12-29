using System.Text;
using UnityEditor;
using UnityEditor.Rendering;
using UnityEngine;
using UnityEngine.Rendering;

// Шейдер волос для WebGL без сборки игры: собирает проход освещения Game Tactick/Hair под GLES 3.0 (WebGL 2) с тенями,
// лампами и туманом, печатает ошибки, предупреждения и размер кода рядом с Game Tactick/Gear. Сцена не нужна.
// Запуск: unity command script run --file Tools/Unity/ProbeHairShader.cs
public static class ProbeHairShader
{
    static readonly string[][] Variants =
    {
        new string[0],
        new[] { "_MAIN_LIGHT_SHADOWS" },
        new[] { "_MAIN_LIGHT_SHADOWS_CASCADE", "_SHADOWS_SOFT", "_ADDITIONAL_LIGHTS", "FOG_LINEAR" },
        new[] { "_MAIN_LIGHT_SHADOWS_CASCADE", "_ADDITIONAL_LIGHTS", "_CLUSTER_LIGHT_LOOP", "_ADDITIONAL_LIGHT_SHADOWS", "_REFLECTION_PROBE_BLENDING", "FOG_EXP2" },
        new[] { "_MAIN_LIGHT_SHADOWS", "_ADDITIONAL_LIGHTS_VERTEX", "EVALUATE_SH_VERTEX" }
    };

    public static string Main()
    {
        var report = new StringBuilder();
        int failed = 0;
        foreach (var variant in Variants)
        {
            report.AppendLine($"[{string.Join(" ", variant)}]");
            foreach (string name in new[] { "Game Tactick/Gear", "Game Tactick/Hair" })
            {
                var pass = ShaderUtil.GetShaderData(Shader.Find(name)).GetSubshader(0).GetPass(0);
                var keywords = new string[variant.Length + 2];
                variant.CopyTo(keywords, 0);
                (keywords[^2], keywords[^1]) = ("_NORMALMAP", "_METALLICSPECGLOSSMAP");
                foreach (var stage in new[] { ShaderType.Vertex, ShaderType.Fragment })
                {
                    var result = pass.CompileVariant(stage, keywords, ShaderCompilerPlatform.GLES3x, BuildTarget.WebGL, true);
                    if (!result.Success)
                        failed++;
                    foreach (var message in result.Messages)
                        report.AppendLine($"  {name} {stage} {message.severity}: {message.message} ({message.file}:{message.line})");
                    if (stage == ShaderType.Fragment && result.Success)
                        report.AppendLine($"  {name}: {Encoding.UTF8.GetString(result.ShaderData).Length} знаков");
                }
            }
        }
        report.Append(failed == 0 ? "PASS" : $"FAIL: не собралось {failed}");
        return report.ToString();
    }
}
