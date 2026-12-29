using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

// Причёски игрока (вариант PlayerSurvivor8b8745d5) из Assets/Characters/Survivor/Hair: материалы на шейдере
// Game Tactick/Hair (маска окраски — всё, кроме колец), сетки, кости прядей под костью головы, HairSway и зона кожи
// под волосами в WornGear. Файлы готовит Tools/Blender/place_hair.py. Порядок файлов — порядок FaceLook.HairNames.
// Запускать после SetupGear.cs (он отмечает, что закрывает волосы) и SetupFace.cs, если менялись FBX тела или FaceData.json. Можно повторно.
//     unity command script run --file Tools/Unity/SetupHair.cs
public static class SetupHair
{
    const string Folder = "Assets/Characters/Survivor/Hair/";
    const string BodyModelPath = "Assets/Models/20261121003938_8b8745d5.fbx";
    const string VariantPath = "Assets/Characters/Survivor/PlayerSurvivor8b8745d5.prefab";
    const string BodyName = "Survivor_Body";
    const string RootBone = "HairRoot";

    // Заполняет JsonUtility. Координаты — Blender
#pragma warning disable CS0649
    [System.Serializable]
    class Data
    {
        public float[] hidden, min, max;
        // Пряди подряд: у пряди s boneCount[s] костей, один конец, два соседа (−1 — нет)
        public string[] strandBones, kinds;
        public int[] boneCount, near;
        public float[] tips;
    }
#pragma warning restore CS0649

    // "materials" — только сетки, текстуры и материалы: префаб не трогается, если кости прядей прежние
    public static string Main(string mode = "")
    {
        var log = new StringBuilder();
        AssetDatabase.Refresh();
        var names = Directory.GetFiles(Folder, "Hair*.fbx").Select(Path.GetFileNameWithoutExtension).OrderBy(n => n).ToArray();
        if (names.Length != FaceLook.HairNames.Length - 1)
            throw new System.InvalidOperationException($"Причёсок {names.Length}, а названий в FaceLook.HairNames {FaceLook.HairNames.Length - 1}.");
        var bodyImporter = (ModelImporter)AssetImporter.GetAtPath(BodyModelPath);
        float scale = bodyImporter.globalScale;
        foreach (var name in names)
            Import(name, bodyImporter);
        if (mode == "materials")
        {
            foreach (var name in names)
                Material(name);
            AssetDatabase.SaveAssets();
            return "материалы: " + string.Join(", ", names);
        }

        var root = PrefabUtility.LoadPrefabContents(VariantPath);
        var body = root.transform.Find(BodyName).GetComponent<SkinnedMeshRenderer>();
        var animator = root.GetComponent<Animator>();
        var head = animator.GetBoneTransform(HumanBodyBones.Head);
        var headBind = body.sharedMesh.bindposes[System.Array.IndexOf(body.bones, head)];
        var vertices = body.sharedMesh.vertices;

        var worn = new SerializedObject(root.GetComponent<WornGear>());
        var hairs = worn.FindProperty("hairs");
        hairs.arraySize = names.Length;
        for (int n = 0; n < names.Length; n++)
        {
            string name = names[n];
            var data = JsonUtility.FromJson<Data>(File.ReadAllText(Folder + name + ".json"));
            var source = AssetDatabase.LoadAssetAtPath<GameObject>(Folder + name + ".fbx").GetComponentInChildren<SkinnedMeshRenderer>();
            var mesh = source.sharedMesh;
            CheckPlace(name, mesh, data, scale);

            // Кости заново: у новой версии причёски их может быть другое число
            var old = head.Find(name + " Bones");
            if (old != null)
                Object.DestroyImmediate(old.gameObject);
            var holder = new GameObject(name + " Bones").transform;
            holder.SetParent(head, false);
            var bones = new Transform[source.bones.Length];
            var byName = new Dictionary<string, Transform>();
            for (int i = 0; i < bones.Length; i++)
            {
                bones[i] = new GameObject(source.bones[i].name).transform;
                byName[bones[i].name] = bones[i];
                bones[i].SetParent(holder, false);
                // Место кости в позе покоя сетки, переведённое в оси головы: позу префаба не спрашиваем
                var place = headBind * mesh.bindposes[i].inverse;
                bones[i].localPosition = place.GetColumn(3);
                bones[i].localRotation = place.rotation;
                bones[i].localScale = place.lossyScale;
            }

            var item = root.transform.Find(name);
            if (item == null)
            {
                item = new GameObject(name).transform;
                item.SetParent(root.transform, false);
            }
            // Тело SetupPlayerModel.cs берёт как первый SkinnedMeshRenderer: причёски — после всех
            item.SetAsLastSibling();
            item.gameObject.layer = body.gameObject.layer;
            var smr = item.GetComponent<SkinnedMeshRenderer>();
            if (smr == null)
                smr = item.gameObject.AddComponent<SkinnedMeshRenderer>();
            smr.sharedMesh = mesh;
            smr.sharedMaterials = new[] { Material(name) };
            smr.bones = bones;
            smr.rootBone = head;
            smr.localBounds = Bounds(mesh, headBind);

            Sway(item, smr, body, head, animator, data, byName, scale);
            item.gameObject.SetActive(false);

            var hidden = Hidden(name, data.hidden, vertices, scale);
            var entry = hairs.GetArrayElementAtIndex(n);
            entry.FindPropertyRelative("renderer").objectReferenceValue = smr;
            var list = entry.FindPropertyRelative("hiddenVertices");
            list.arraySize = hidden.Length;
            for (int i = 0; i < hidden.Length; i++)
                list.GetArrayElementAtIndex(i).intValue = hidden[i];
            log.AppendLine($"{name}: verts {mesh.vertexCount}, bones {bones.Length}, strands {data.kinds.Length}, hidden {hidden.Length}");
        }

        worn.ApplyModifiedPropertiesWithoutUndo();
        PrefabUtility.SaveAsPrefabAsset(root, VariantPath);
        PrefabUtility.UnloadPrefabContents(root);
        AssetDatabase.SaveAssets();
        return log.ToString();
    }

    static void Sway(Transform item, SkinnedMeshRenderer smr, SkinnedMeshRenderer body, Transform head, Animator animator, Data data,
        Dictionary<string, Transform> bones, float scale)
    {
        var sway = item.GetComponent<HairSway>();
        if (sway == null)
            sway = item.gameObject.AddComponent<HairSway>();
        var so = new SerializedObject(sway);
        so.FindProperty("hair").objectReferenceValue = smr;
        so.FindProperty("head").objectReferenceValue = head;
        var left = animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
        var right = animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
        so.FindProperty("leftShoulder").objectReferenceValue = left;
        so.FindProperty("rightShoulder").objectReferenceValue = right;
        // Поза покоя модели в осях головы
        Matrix4x4 Bind(Transform bone) => body.sharedMesh.bindposes[System.Array.IndexOf(body.bones, bone)];
        Vector3 Rest(Transform bone) => Bind(head).MultiplyPoint3x4(Bind(bone).inverse.GetColumn(3));
        so.FindProperty("restUp").vector3Value = Bind(head).MultiplyVector(Vector3.up).normalized;
        so.FindProperty("restLeftShoulder").vector3Value = Rest(left);
        so.FindProperty("restRightShoulder").vector3Value = Rest(right);
        // Общие числа пишутся тоже: старые из префаба иначе перекрыли бы новые из кода
        foreach (var (field, value) in new[] { ("weight", 0.65f), ("drag", 1.1f), ("together", 0.4f), ("steady", 0.3f), ("steadyUp", 0.7f), ("arc", 0.75f) })
            so.FindProperty(field).floatValue = value;
        var list = so.FindProperty("strands");
        list.arraySize = data.kinds.Length;
        var meshBones = smr.bones;
        for (int s = 0, taken = 0; s < data.kinds.Length; taken += data.boneCount[s], s++)
        {
            var own = data.strandBones.Skip(taken).Take(data.boneCount[s]).Select(n => bones[n]).ToArray();
            var entry = list.GetArrayElementAtIndex(s);
            var chain = entry.FindPropertyRelative("bones");
            chain.arraySize = own.Length;
            for (int i = 0; i < own.Length; i++)
                chain.GetArrayElementAtIndex(i).objectReferenceValue = own[i];
            int last = System.Array.IndexOf(meshBones, own[^1]);
            entry.FindPropertyRelative("tip").vector3Value =
                smr.sharedMesh.bindposes[last].MultiplyPoint3x4(FaceModelPostprocessor.Point(data.tips, s) * scale);
            entry.FindPropertyRelative("left").intValue = data.near[s * 2];
            entry.FindPropertyRelative("right").intValue = data.near[s * 2 + 1];
            // Хвост тяжёлый и свободный, каре плотное, локон у лица короткий. Затухание 0,2–0,28 — волосы дрожат, как желе,
            // 0,65–0,9 при меньшей частоте — тянутся, как патока
            var (frequency, damping, angle, inward) = data.kinds[s] switch
            {
                "tail" => (1.7f, 0.45f, 50f, 0.035f),
                "lock" => (2.4f, 0.55f, 24f, 0.004f),
                _ => (2.2f, 0.55f, 27f, 0.006f),
            };
            entry.FindPropertyRelative("frequency").floatValue = frequency;
            entry.FindPropertyRelative("damping").floatValue = damping;
            entry.FindPropertyRelative("maxAngle").floatValue = angle;
            entry.FindPropertyRelative("inward").floatValue = inward;
        }
        so.ApplyModifiedPropertiesWithoutUndo();
    }

    static void Import(string name, ModelImporter bodyImporter)
    {
        var importer = (ModelImporter)AssetImporter.GetAtPath(Folder + name + ".fbx");
        importer.globalScale = bodyImporter.globalScale;
        importer.useFileScale = bodyImporter.useFileScale;
        importer.animationType = ModelImporterAnimationType.Generic;
        importer.avatarSetup = ModelImporterAvatarSetup.NoAvatar;
        importer.optimizeBones = false;
        importer.importAnimation = false;
        importer.importBlendShapes = false;
        importer.materialImportMode = ModelImporterMaterialImportMode.None;
        importer.SaveAndReimport();
    }

    // Сетка должна стоять там же, куда её поставил Blender: иначе волосы окажутся мимо головы
    static void CheckPlace(string name, Mesh mesh, Data data, float scale)
    {
        var bounds = new Bounds(FaceModelPostprocessor.Point(data.min, 0) * scale, Vector3.zero);
        bounds.Encapsulate(FaceModelPostprocessor.Point(data.max, 0) * scale);
        float miss = Mathf.Max((bounds.min - mesh.bounds.min).magnitude, (bounds.max - mesh.bounds.max).magnitude);
        if (miss > 0.002f)
            throw new System.InvalidOperationException($"{name}: сетка {mesh.bounds}, а должна быть {bounds}");
    }

    static Bounds Bounds(Mesh mesh, Matrix4x4 headBind)
    {
        var vertices = mesh.vertices;
        var bounds = new Bounds(headBind.MultiplyPoint3x4(vertices[0]), Vector3.zero);
        foreach (var v in vertices)
            bounds.Encapsulate(headBind.MultiplyPoint3x4(v));
        // Запас на качание прядей
        bounds.Expand(0.2f * headBind.lossyScale.x);
        return bounds;
    }

    // Номера вершин тела по местам из Blender, как в SetupGear.cs
    static int[] Hidden(string name, float[] places, Vector3[] vertices, float scale)
    {
        var found = new HashSet<int>();
        for (int i = 0; i < places.Length / 3; i++)
        {
            var p = FaceModelPostprocessor.Point(places, i) * scale;
            int before = found.Count;
            for (int v = 0; v < vertices.Length; v++)
                if ((vertices[v] - p).sqrMagnitude < 1e-8f)
                    found.Add(v);
            if (found.Count == before)
                throw new System.InvalidOperationException($"{name}: вершины {p} нет на теле. Запусти place_hair.py заново.");
        }
        return found.OrderBy(v => v).ToArray();
    }

    static Material Material(string name)
    {
        Texture(name, "", 1024, _ => { });
        Texture(name, "_normal", 1024, t => t.textureType = TextureImporterType.NormalMap);
        Texture(name, "_metallic_smoothness", 512, t => t.sRGBTexture = false);
        Texture(name, "_quality", 512, t => t.sRGBTexture = false);
        string path = Folder + name + ".mat";
        var shader = Shader.Find("Game Tactick/Hair");
        var material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            material = new Material(shader);
            AssetDatabase.CreateAsset(material, path);
        }
        Texture2D Load(string suffix) => AssetDatabase.LoadAssetAtPath<Texture2D>(Folder + name + suffix + ".png");
        material.shader = shader;
        material.SetTexture("_BaseMap", Load(""));
        material.SetTexture("_BumpMap", Load("_normal"));
        material.EnableKeyword("_NORMALMAP");
        material.SetTexture("_MetallicGlossMap", Load("_metallic_smoothness"));
        material.EnableKeyword("_METALLICSPECGLOSSMAP");
        material.SetFloat("_Smoothness", 1f);
        material.SetTexture("_QualityMask", Load("_quality"));
        material.SetColor("_QualityColor", FaceLook.HairColors[0]);
        material.SetFloat("_QualityLuma", Luma(name));
        // Пряди — открытые ленты: изнанка видна снизу и сбоку
        material.SetFloat("_Cull", (float)UnityEngine.Rendering.CullMode.Off);
        material.doubleSidedGI = true;
        Shine(material, name);
        EditorUtility.SetDirty(material);
        return material;
    }

    // Блик у всех причёсок — из шейдера. У кудрей пряди изогнуты, а сетка крупная: узкая полоса рвалась бы на её
    // гранях, поэтому блик шире и слабее. Числа пишутся всегда: иначе материал помнил бы старые
    static void Shine(Material material, string name)
    {
        var shader = material.shader;
        foreach (string property in new[] { "_Shine", "_ShineWidth", "_ShineShift", "_Glow", "_GlowWidth", "_GlowShift", "_Backlight", "_BacklightDepth", "_Wrap", "_Gloss" })
            material.SetFloat(property, shader.GetPropertyDefaultFloatValue(shader.FindPropertyIndex(property)));
        if (name != "Hair03")
            return;
        material.SetFloat("_Shine", 0.16f);
        material.SetFloat("_ShineWidth", 24f);
        material.SetFloat("_Glow", 0.14f);
        material.SetFloat("_GlowWidth", 10f);
    }

    static void Texture(string name, string suffix, int size, System.Action<TextureImporter> setup)
    {
        var importer = (TextureImporter)AssetImporter.GetAtPath(Folder + name + suffix + ".png");
        importer.maxTextureSize = size;
        importer.mipmapEnabled = true;
        importer.anisoLevel = 4;
        importer.textureCompression = TextureImporterCompression.CompressedHQ;
        setup(importer);
        importer.SaveAndReimport();
    }

    // Средняя линейная яркость волос: шейдер делит на неё, и средняя прядь выходит ровно выбранного цвета
    static float Luma(string name)
    {
        var color = new Texture2D(2, 2);
        var mask = new Texture2D(2, 2);
        color.LoadImage(File.ReadAllBytes(Folder + name + ".png"));
        mask.LoadImage(File.ReadAllBytes(Folder + name + "_quality.png"));
        var c = color.GetPixels32();
        var m = mask.GetPixels32();
        double sum = 0, count = 0;
        for (int i = 0; i < c.Length; i++)
        {
            // Чёрное — пустые места развёртки
            if (m[i].r < 128 || c[i].r + c[i].g + c[i].b < 12)
                continue;
            var linear = ((Color)c[i]).linear;
            sum += 0.2126 * linear.r + 0.7152 * linear.g + 0.0722 * linear.b;
            count++;
        }
        Object.DestroyImmediate(color);
        Object.DestroyImmediate(mask);
        return (float)(sum / count);
    }
}
