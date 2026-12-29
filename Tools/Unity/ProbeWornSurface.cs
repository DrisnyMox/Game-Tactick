using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.Rendering;
using UnityEngine;
using UnityEngine.Rendering;

// Шейдер Worn Surface: сборка под GLES 3.0 (WebGL 2) без сборки игры и снимки стены 24 x 8 м, куба и шара при солнце
// открытой сцены. По снимкам смотреть, не повторяются ли пятна и нет ли полосы на рёбрах. Сцену не меняет:
// предметы временные и не сохраняются. Снимки - Temp/WornSurface.
// Запуск: unity command script run --file Tools/Unity/ProbeWornSurface.cs
public static class ProbeWornSurface
{
    const string Folder = "Temp/WornSurface";
    const float Tile = 2f;
    static readonly Vector3 Place = new Vector3(0f, 500f, 0f);

    public static string Main()
    {
        var report = new StringBuilder();
        int failed = Compile(report);
        Directory.CreateDirectory(Folder);
        var material = AssetDatabase.LoadAssetAtPath<Material>("Assets/Surfaces/Materials/TealMetal.mat");
        var root = new GameObject("ProbeWornSurface") { hideFlags = HideFlags.HideAndDontSave };
        Material local = null;
        try
        {
            root.transform.position = Place;
            // Стена стоит лицом к солнцу сбоку: рельеф виден при косом свете.
            var sun = RenderSettings.sun.transform.forward;
            root.transform.rotation = Quaternion.LookRotation(Quaternion.Euler(0f, 50f, 0f) * new Vector3(sun.x, 0f, sun.z));
            Part(root, PrimitiveType.Quad, new Vector3(0f, 4f, 0f), new Vector3(24f, 8f, 1f), material, new Vector2(24f, 8f) / Tile);
            Part(root, PrimitiveType.Cube, new Vector3(-3f, 1f, -5f), Vector3.one * 2f, material, Vector2.one);
            Part(root, PrimitiveType.Sphere, new Vector3(1f, 1f, -5f), Vector3.one * 2f, material, new Vector2(3f, 2f));
            // Маска по предмету: рисунок на втором кубе обязан повернуться вместе с ним и остаться тем же.
            local = new Material(material) { hideFlags = HideFlags.HideAndDontSave };
            local.EnableKeyword("_WEAR_LOCAL");
            local.SetFloat("_WearAmount", 0.4f);
            Part(root, PrimitiveType.Cube, new Vector3(7f, 1f, -5f), Vector3.one * 2f, local, Vector2.one);
            var turned = Part(root, PrimitiveType.Cube, new Vector3(10.5f, 1.4f, -5f), Vector3.one * 2f, local, Vector2.one);
            turned.transform.localRotation = Quaternion.Euler(0f, 0f, 20f);
            Shoot(root, "wall", new Vector3(0f, 4f, -15f), new Vector3(0f, 4f, 0f), 50f);
            Shoot(root, "side", new Vector3(-11f, 1.7f, -4f), new Vector3(2f, 2.5f, 0f), 60f);
            Shoot(root, "near", new Vector3(5f, 2f, -2.2f), new Vector3(5.4f, 2f, 0f), 50f);
            Shoot(root, "moving", new Vector3(8.75f, 1.2f, -13f), new Vector3(8.75f, 1.2f, -5f), 45f);
            Shoot(root, "props", new Vector3(-4.5f, 3f, -10f), new Vector3(-1f, 1f, -5f), 45f);
        }
        finally
        {
            Object.DestroyImmediate(root);
            Object.DestroyImmediate(local);
        }
        report.AppendLine($"снимки: {Folder}");
        report.Append(failed == 0 ? "PASS" : $"FAIL: не собралось {failed}");
        return report.ToString();
    }

    static int Compile(StringBuilder report)
    {
        var shader = Shader.Find("Game Tactick/Worn Surface");
        foreach (var message in ShaderUtil.GetShaderMessages(shader))
            report.AppendLine($"{message.severity}: {message.message} ({message.file}:{message.line})");
        int failed = 0;
        var data = ShaderUtil.GetShaderData(shader).GetSubshader(0);
        for (int i = 0; i < data.PassCount; i++)
        {
            var pass = data.GetPass(i);
            var sets = i == 0
                ? new[] { new string[0], new[] { "_MAIN_LIGHT_SHADOWS", "FOG_EXP2" }, new[] { "_MAIN_LIGHT_SHADOWS_CASCADE", "_ADDITIONAL_LIGHTS", "_WEAR_LOCAL" } }
                : new[] { new string[0] };
            foreach (var keywords in sets)
                foreach (var stage in new[] { ShaderType.Vertex, ShaderType.Fragment })
                {
                    var result = pass.CompileVariant(stage, keywords, ShaderCompilerPlatform.GLES3x, BuildTarget.WebGL, true);
                    if (!result.Success)
                        failed++;
                    foreach (var message in result.Messages)
                        report.AppendLine($"{pass.Name} {stage} [{string.Join(" ", keywords)}] {message.severity}: {message.message} ({message.line})");
                    if (i != 0 || stage != ShaderType.Fragment || !result.Success)
                        continue;
                    string code = Encoding.UTF8.GetString(result.ShaderData);
                    int reads = code.Split(new[] { "texture(", "textureLod(", "textureGrad(" }, System.StringSplitOptions.None).Length - 1;
                    report.AppendLine($"[{string.Join(" ", keywords)}] чтений текстур в коде: {reads}");
                }
        }
        return failed;
    }

    static GameObject Part(GameObject root, PrimitiveType type, Vector3 position, Vector3 size, Material material, Vector2 tiling)
    {
        var part = GameObject.CreatePrimitive(type);
        part.hideFlags = HideFlags.HideAndDontSave;
        part.transform.SetParent(root.transform, false);
        part.transform.localPosition = position;
        part.transform.localScale = size;
        var renderer = part.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        var block = new MaterialPropertyBlock();
        block.SetVector("_BaseMap_ST", new Vector4(tiling.x, tiling.y, 0f, 0f));
        renderer.SetPropertyBlock(block);
        return part;
    }

    static void Shoot(GameObject root, string name, Vector3 from, Vector3 to, float fov)
    {
        var holder = new GameObject("Camera") { hideFlags = HideFlags.HideAndDontSave };
        holder.transform.SetParent(root.transform, false);
        holder.transform.localPosition = from;
        holder.transform.LookAt(root.transform.TransformPoint(to));
        var camera = holder.AddComponent<Camera>();
        camera.fieldOfView = fov;
        camera.nearClipPlane = 0.05f;
        camera.farClipPlane = 60f;
        var target = RenderTexture.GetTemporary(1200, 700, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB, 4);
        camera.targetTexture = target;
        camera.Render();
        var active = RenderTexture.active;
        RenderTexture.active = target;
        var image = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
        image.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
        RenderTexture.active = active;
        File.WriteAllBytes($"{Folder}/{name}.png", image.EncodeToPNG());
        camera.targetTexture = null;
        RenderTexture.ReleaseTemporary(target);
        Object.DestroyImmediate(image);
        Object.DestroyImmediate(holder);
    }
}
