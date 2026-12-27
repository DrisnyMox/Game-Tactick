using System.IO;
using UnityEditor;
using UnityEngine;

// Изношенные поверхности (шейдер Game Tactick/Worn Surface): импорт слоёв из Assets/Surfaces/Textures и материал
// бирюзового металла. Он же ставит его на базу вместо BaseContainerRust: контейнер склада и крыша рубки лодки,
// через замену материалов в импорте FBX (то же делает BaseSceneBuilder при полной сборке базы). Слои считает скилл game-texture. Готовый материал не перезаписывает: его настройки правят руками.
// Запуск вне Play: unity command run_script --file Tools/Unity/SetupWornSurface.cs
public static class SetupWornSurface
{
    const string Textures = "Assets/Surfaces/Textures/";
    const string MaterialPath = "Assets/Surfaces/Materials/TealMetal.mat";

    public static string Main()
    {
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        var baseMap = Import("TealMetal", 1024, true, false);
        var baseBump = Import("TealMetal_normal", 1024, false, true);
        var wear = Import("Rust", 512, true, false);
        var wearBump = Import("Rust_normal", 512, false, true);
        var mask = Import("WearMask", 512, false, false);

        var material = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
        bool created = material == null;
        if (created)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(MaterialPath));
            material = new Material(Shader.Find("Game Tactick/Worn Surface"));
            AssetDatabase.CreateAsset(material, MaterialPath);
        }
        material.SetTexture("_BaseMap", baseMap);
        material.SetTexture("_BumpMap", baseBump);
        material.SetTexture("_WearMap", wear);
        material.SetTexture("_WearBumpMap", wearBump);
        material.SetTexture("_WearMask", mask);
        EditorUtility.SetDirty(material);

        var container = Variant(material, "BaseContainerTeal", false);
        var boat = Variant(material, "BaseBoatTeal", true);
        AssetDatabase.SaveAssets();
        Remap("Assets/Models/Base/BaseStash.fbx", container);
        Remap("Assets/Models/Base/BaseBoat.fbx", boat);
        return $"{MaterialPath}: {(created ? "создан" : "обновлены только текстуры")}";
    }

    static Material Variant(Material parent, string name, bool moving)
    {
        string path = $"Assets/Surfaces/Materials/{name}.mat";
        var variant = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (variant != null)
            return variant;
        variant = new Material(parent) { parent = parent };
        // Развёртка базы - 0.65 плитки на метр. Плитка в 2.48 м даёт ровно два ряда листов на высоту контейнера.
        variant.SetTextureScale("_BaseMap", Vector2.one * (1f / (0.65f * 2.48f)));
        // Лодка качается на воде: маска по миру поплыла бы по крыше.
        variant.SetFloat("_WearLocal", moving ? 1f : 0f);
        if (moving)
            variant.EnableKeyword("_WEAR_LOCAL");
        AssetDatabase.CreateAsset(variant, path);
        return variant;
    }

    static void Remap(string model, Material material)
    {
        var importer = (ModelImporter)AssetImporter.GetAtPath(model);
        importer.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), "BaseContainerRust"), material);
        importer.SaveAndReimport();
    }

    static Texture2D Import(string name, int size, bool srgb, bool normal)
    {
        string path = Textures + name + ".png";
        var importer = (TextureImporter)AssetImporter.GetAtPath(path);
        importer.textureType = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
        importer.sRGBTexture = srgb;
        // Альфа здесь - данные, а не прозрачность: цвет под ней менять нельзя.
        importer.alphaIsTransparency = false;
        importer.maxTextureSize = size;
        importer.wrapMode = TextureWrapMode.Repeat;
        importer.anisoLevel = 4;
        // Порог режет плавную маску, и сжатие блоками 4x4 видно на краю пятна лесенкой.
        if (name == "WearMask")
            importer.textureCompression = TextureImporterCompression.Uncompressed;
        importer.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }
}
