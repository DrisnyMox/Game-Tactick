using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

// Лицо игрока (вариант PlayerSurvivor8b8745d5): текстуры и материалы из Assets/Characters/Survivor/Face, глаза
// под костью головы, компоненты CharacterFace и FaceIdle. Меш с формами лица, веками и ресницами собирает при
// импорте FaceModelPostprocessor. Данные и картинки считает Tools/Blender/face (порядок — в README рядом с ними).
// Запускать после SetupPlayerModel.cs (он ставит телу один материал) и SetupGear.cs. Можно повторно.
//     unity command run_script --file Tools/Unity/SetupFace.cs
public static class SetupFace
{
    const string Folder = "Assets/Characters/Survivor/Face/";
    const string BodyModelPath = "Assets/Models/20261121003938_8b8745d5.fbx";
    const string VariantPath = "Assets/Characters/Survivor/PlayerSurvivor8b8745d5.prefab";
    const string BodyName = "Survivor_Body";

    public static string Main()
    {
        var log = new StringBuilder();
        AssetDatabase.Refresh();
        Import("Face", 2048, _ => { });
        Import("Face_normal", 2048, t => t.textureType = TextureImporterType.NormalMap);
        Import("Face_mask", 1024, t => t.sRGBTexture = false);
        Import("Brows", 1024, t => t.wrapMode = TextureWrapMode.Clamp);
        Import("Eye", 1024, t => t.wrapMode = TextureWrapMode.Clamp);
        Import("Lashes", 1024, t =>
        {
            t.wrapMode = TextureWrapMode.Clamp;
            t.alphaIsTransparency = true;
            // Тонкие волоски на дальних уровнях иначе тают
            t.mipMapsPreserveCoverage = true;
            t.alphaTestReferenceValue = 0.4f;
        });

        var skin = Material("Face", "Game Tactick/Face");
        skin.SetTexture("_BaseMap", Texture("Face"));
        skin.SetTexture("_BumpMap", Texture("Face_normal"));
        skin.EnableKeyword("_NORMALMAP");
        skin.SetTexture("_FaceMask", Texture("Face_mask"));
        skin.SetTexture("_BrowAtlas", Texture("Brows"));

        var eye = Material("Eye", "Game Tactick/Eye");
        eye.SetTexture("_BaseMap", Texture("Eye"));
        eye.SetFloat("_Smoothness", 0.9f);

        var lashes = Material("Lashes", "Universal Render Pipeline/Unlit");
        lashes.SetTexture("_BaseMap", Texture("Lashes"));
        lashes.SetColor("_BaseColor", new Color(0.012f, 0.009f, 0.008f, 1f));
        lashes.SetFloat("_Surface", 1f);
        lashes.SetFloat("_Cull", 0f);
        lashes.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
        lashes.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        lashes.SetFloat("_ZWrite", 0f);
        lashes.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        lashes.SetOverrideTag("RenderType", "Transparent");
        lashes.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
        foreach (var m in new[] { skin, eye, lashes })
            EditorUtility.SetDirty(m);

        var data = FaceModelPostprocessor.Load();
        float scale = ((ModelImporter)AssetImporter.GetAtPath(BodyModelPath)).globalScale;
        var eyeMesh = EyeMesh(data);

        var root = PrefabUtility.LoadPrefabContents(VariantPath);
        var body = root.transform.Find(BodyName).GetComponent<SkinnedMeshRenderer>();
        if (body.sharedMesh.subMeshCount != 3)
            throw new System.InvalidOperationException($"У тела {body.sharedMesh.subMeshCount} подмеш(а), а не 3: переимпортируй {BodyModelPath}.");
        log.AppendLine($"mesh {body.sharedMesh.vertexCount} verts, shapes {body.sharedMesh.blendShapeCount}, scale {scale}");
        body.sharedMaterials = new[] { body.sharedMaterials[0], skin, lashes };

        var animator = root.GetComponent<Animator>();
        var head = animator.GetBoneTransform(HumanBodyBones.Head);
        var left = Eye("Left Eye", data.eyeLeft);
        var right = Eye("Right Eye", data.eyeRight);

        var face = root.GetComponent<CharacterFace>();
        if (face == null)
            face = root.AddComponent<CharacterFace>();
        if (root.GetComponent<FaceIdle>() == null)
            root.AddComponent<FaceIdle>();
        var so = new SerializedObject(face);
        so.FindProperty("body").objectReferenceValue = body;
        so.FindProperty("leftEye").objectReferenceValue = left;
        so.FindProperty("rightEye").objectReferenceValue = right;
        so.FindProperty("eyeSize").floatValue = data.eyeSize;
        so.FindProperty("eyeSpacing").floatValue = data.eyeSpacing;
        so.FindProperty("eyeHeight").floatValue = data.eyeHeight;
        so.FindProperty("eyeDepth").floatValue = data.eyeDepth;
        so.ApplyModifiedPropertiesWithoutUndo();

        var worn = new SerializedObject(root.GetComponent<WornGear>());
        var eyes = worn.FindProperty("eyes");
        eyes.arraySize = 2;
        eyes.GetArrayElementAtIndex(0).objectReferenceValue = left.GetComponent<Renderer>();
        eyes.GetArrayElementAtIndex(1).objectReferenceValue = right.GetComponent<Renderer>();
        worn.ApplyModifiedPropertiesWithoutUndo();

        PrefabUtility.SaveAsPrefabAsset(root, VariantPath);
        PrefabUtility.UnloadPrefabContents(root);
        AssetDatabase.SaveAssets();
        return log.ToString();

        // Место глаза дано в позе покоя модели, префаб стоит в ней же
        Transform Eye(string name, float[] center)
        {
            var t = head.Find(name);
            if (t == null)
            {
                t = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer)).transform;
                t.SetParent(head, false);
            }
            t.gameObject.layer = body.gameObject.layer;
            t.GetComponent<MeshFilter>().sharedMesh = eyeMesh;
            var renderer = t.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = eye;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            // Поза покоя костей меша, а не нынешняя поза префаба: веки нарисованы в ней
            int bone = System.Array.IndexOf(body.bones, head);
            var bind = body.sharedMesh.bindposes[bone];
            t.localPosition = bind.MultiplyPoint3x4(FaceModelPostprocessor.Point(center, 0) * scale);
            t.localRotation = bind.rotation;
            t.localScale = Vector3.one * (bind.lossyScale.x * scale);
            return t;
        }
    }

    static Mesh EyeMesh(FaceModelPostprocessor.Data data)
    {
        int count = data.eyePoints.Length / 3;
        var vertices = new Vector3[count];
        var uv = new Vector2[count];
        for (int i = 0; i < count; i++)
        {
            vertices[i] = FaceModelPostprocessor.Point(data.eyePoints, i);
            var flat = new Vector2(vertices[i].x, vertices[i].y) / (data.eyeRadius * 2f);
            // За краем видимой половины картинка тянется по последнему кольцу
            if (vertices[i].z < 0f)
                flat = flat.normalized * 0.5f;
            uv[i] = flat + Vector2.one * 0.5f;
        }
        var triangles = data.eyeTris.ToArray();
        for (int i = 0; i < triangles.Length; i += 3)
            (triangles[i + 1], triangles[i + 2]) = (triangles[i + 2], triangles[i + 1]);
        const string path = Folder + "Eye.asset";
        var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        if (mesh == null)
        {
            mesh = new Mesh();
            AssetDatabase.CreateAsset(mesh, path);
        }
        mesh.Clear();
        mesh.name = "Eye";
        mesh.vertices = vertices;
        mesh.uv = uv;
        mesh.triangles = triangles;
        mesh.normals = vertices.Select(v => v.normalized).ToArray();
        mesh.tangents = vertices.Select(v =>
        {
            var t = Vector3.ProjectOnPlane(Vector3.right, v.normalized).normalized;
            return new Vector4(t.x, t.y, t.z, -1f);
        }).ToArray();
        mesh.RecalculateBounds();
        EditorUtility.SetDirty(mesh);
        return mesh;
    }

    static Texture2D Texture(string name) => AssetDatabase.LoadAssetAtPath<Texture2D>(Folder + name + ".png");

    static Material Material(string name, string shaderName)
    {
        var shader = Shader.Find(shaderName);
        if (shader == null)
            throw new System.InvalidOperationException($"Нет шейдера {shaderName}");
        string path = Folder + name + ".mat";
        var material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            material = new Material(shader);
            AssetDatabase.CreateAsset(material, path);
        }
        material.shader = shader;
        return material;
    }

    static void Import(string name, int size, System.Action<TextureImporter> setup)
    {
        string path = Folder + name + ".png";
        if (!File.Exists(path))
            throw new FileNotFoundException(path);
        var importer = (TextureImporter)AssetImporter.GetAtPath(path);
        importer.maxTextureSize = size;
        importer.mipmapEnabled = true;
        importer.anisoLevel = 4;
        importer.textureCompression = TextureImporterCompression.CompressedHQ;
        setup(importer);
        importer.SaveAndReimport();
    }
}
