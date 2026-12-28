using System;
using UnityEngine;

/// <summary>
/// Внешность игрока из редактора лица: лежит в профиле (Profile.Data.face), показывает её CharacterFace.
/// Ползунки — от −1 до 1, ноль — исходное лицо модели. Цвета, формы бровей и причёски — номера в списках ниже:
/// номера в сохранениях, новые добавлять только в конец.
/// </summary>
[Serializable]
public sealed class FaceLook
{
    public const int BrowStyles = 8;
    public static readonly int ShapeCount = Enum.GetValues(typeof(FaceShape)).Length;

    public static readonly Color[] EyeColors =
    {
        new Color32(104, 138, 158, 255), new Color32(72, 122, 178, 255), new Color32(96, 134, 88, 255), new Color32(66, 146, 128, 255),
        new Color32(150, 112, 58, 255), new Color32(118, 74, 42, 255), new Color32(74, 46, 32, 255), new Color32(136, 142, 146, 255),
        new Color32(134, 100, 164, 255), new Color32(196, 144, 44, 255)
    };

    public static readonly Color[] BrowColors =
    {
        new Color32(44, 32, 27, 255), new Color32(20, 17, 17, 255), new Color32(74, 48, 34, 255), new Color32(110, 72, 44, 255),
        new Color32(150, 110, 66, 255), new Color32(182, 146, 96, 255), new Color32(122, 52, 30, 255), new Color32(136, 132, 130, 255)
    };

    // Альфа — сила краски: первый цвет — свои губы
    public static readonly Color[] LipColors =
    {
        new(0.74f, 0.40f, 0.37f, 0f), new(0.80f, 0.50f, 0.45f, 0.75f), new(0.82f, 0.42f, 0.46f, 0.75f), new(0.70f, 0.30f, 0.32f, 0.8f),
        new(0.66f, 0.14f, 0.16f, 0.85f), new(0.48f, 0.12f, 0.18f, 0.85f), new(0.52f, 0.30f, 0.25f, 0.8f), new(0.40f, 0.20f, 0.34f, 0.8f)
    };

    // Порядок причёсок — порядок WornGear.hairs, первой нет в списке: это голова без волос
    public static readonly string[] HairNames = { "Без волос", "Каре", "Каре с чёлкой", "Кудри", "Низкие хвостики", "Высокие хвосты" };

    // Среднее место волос, пряди светлее и темнее него. Первые — естественные, дальше крашеные
    public static readonly Color[] HairColors =
    {
        new Color32(88, 56, 40, 255), new Color32(34, 29, 29, 255), new Color32(58, 39, 30, 255), new Color32(128, 84, 54, 255),
        new Color32(190, 150, 98, 255), new Color32(146, 62, 34, 255), new Color32(168, 166, 166, 255), new Color32(40, 122, 132, 255),
        new Color32(112, 70, 142, 255), new Color32(176, 78, 110, 255)
    };

    public float[] shapes = new float[ShapeCount];
    public int eyeColor, browStyle, browColor, lipColor;
    // Сохранения без причёсок получают каре: JsonUtility оставляет полям, которых нет в записи, эти значения
    public int hair = 1, hairColor;
    public float browHeight, browSpacing, browTilt, browThickness;

    public float this[FaceShape shape]
    {
        get => shapes[(int)shape];
        set => shapes[(int)shape] = value;
    }

    public FaceLook Clone()
    {
        var copy = (FaceLook)MemberwiseClone();
        copy.shapes = (float[])shapes.Clone();
        return copy;
    }

    /// <summary>Прочитанное сохранение могло быть сделано, когда ползунков, цветов или бровей было другое число</summary>
    public void Fit()
    {
        shapes ??= new float[ShapeCount];
        if (shapes.Length != ShapeCount)
            Array.Resize(ref shapes, ShapeCount);
        eyeColor = Mathf.Clamp(eyeColor, 0, EyeColors.Length - 1);
        browStyle = Mathf.Clamp(browStyle, 0, BrowStyles - 1);
        browColor = Mathf.Clamp(browColor, 0, BrowColors.Length - 1);
        lipColor = Mathf.Clamp(lipColor, 0, LipColors.Length - 1);
        hair = Mathf.Clamp(hair, 0, HairNames.Length - 1);
        hairColor = Mathf.Clamp(hairColor, 0, HairColors.Length - 1);
    }

    /// <summary>
    /// Случайное лицо. Черты берутся ближе к середине: если все ползунки разом уходят к краям, лица выходят уродливыми
    /// </summary>
    public static FaceLook Random()
    {
        static float Soft(float range) => (UnityEngine.Random.Range(-range, range) + UnityEngine.Random.Range(-range, range)) * 0.5f;
        var look = new FaceLook
        {
            eyeColor = UnityEngine.Random.Range(0, EyeColors.Length),
            browStyle = UnityEngine.Random.Range(0, BrowStyles),
            browColor = UnityEngine.Random.Range(0, BrowColors.Length),
            lipColor = UnityEngine.Random.value < 0.5f ? 0 : UnityEngine.Random.Range(1, LipColors.Length),
            browHeight = Soft(0.7f),
            browSpacing = Soft(0.6f),
            browTilt = Soft(0.8f),
            browThickness = Soft(0.8f)
        };
        for (int i = 0; i < ShapeCount; i++)
            look.shapes[i] = Soft(0.95f);
        return look;
    }
}
