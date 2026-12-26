using static FaceShape;

/// <summary>Готовые лица редактора: с них удобно начинать. Первое — исходное лицо модели.</summary>
public static class FacePresets
{
    readonly struct Preset
    {
        public readonly string name;
        public readonly int eyes, brows, browColor, lips;
        public readonly float browHeight, browTilt, browThickness;
        public readonly (FaceShape shape, float value)[] shapes;

        public Preset(string name, int eyes, int brows, int browColor, int lips, float browHeight, float browTilt, float browThickness,
            params (FaceShape, float)[] shapes)
        {
            this.name = name;
            this.eyes = eyes;
            this.brows = brows;
            this.browColor = browColor;
            this.lips = lips;
            this.browHeight = browHeight;
            this.browTilt = browTilt;
            this.browThickness = browThickness;
            this.shapes = shapes;
        }
    }

    static readonly Preset[] All =
    {
        new("Исходное", 0, 0, 0, 0, 0f, 0f, 0f),
        new("Мягкое", 2, 5, 3, 1, 0.25f, -0.2f, -0.1f, (FaceWidth, 0.35f), (Cheeks, 0.7f), (Cheekbones, -0.1f), (EyeSize, 0.55f), (EyeOpen, 0.3f),
            (NoseLength, -0.45f), (NoseTipUp, 0.45f), (NoseBridge, -0.3f), (JawWidth, -0.1f), (ChinLength, -0.4f), (UpperLip, 0.5f), (LowerLip, 0.5f), (MouthCorners, 0.35f)),
        new("Острое", 7, 2, 1, 3, 0.2f, 0.5f, -0.1f, (FaceWidth, -0.35f), (Cheekbones, 0.5f), (Cheeks, -0.4f), (EyeTilt, 0.75f), (EyeOpen, -0.25f),
            (NoseBridgeWidth, -0.5f), (NoseWidth, -0.5f), (NoseTip, 0.25f), (ChinWidth, -0.5f), (ChinLength, 0.25f), (ChinForward, 0.3f), (JawWidth, -0.2f)),
        new("Суровое", 5, 4, 0, 0, -0.45f, 0.45f, 0.4f, (FaceWidth, 0.3f), (BrowRidge, 0.8f), (EyeDepth, 0.6f), (EyeOpen, -0.55f), (NoseWidth, 0.45f),
            (NoseBridge, 0.55f), (NoseBridgeWidth, 0.5f), (JawWidth, 0.75f), (JawHeight, 0.4f), (ChinWidth, 0.7f), (ChinForward, 0.4f), (UpperLip, -0.45f), (MouthCorners, -0.35f)),
        new("Юное", 1, 1, 4, 2, 0.35f, -0.3f, -0.2f, (FaceWidth, 0.15f), (Cheeks, 0.45f), (Forehead, 0.35f), (EyeSize, 0.8f), (EyeSpacing, 0.25f), (EyeHeight, -0.25f),
            (NoseLength, -0.6f), (NoseTip, -0.35f), (NoseWidth, -0.3f), (NoseTipUp, 0.3f), (ChinLength, -0.6f), (JawWidth, -0.35f), (MouthWidth, -0.35f), (LowerLip, 0.35f)),
        new("Знатное", 3, 3, 2, 6, 0.4f, 0.1f, -0.1f, (FaceWidth, -0.25f), (Cheekbones, 0.5f), (EyeHeight, 0.15f), (EyeOpen, -0.15f), (NoseLength, 0.4f), (NoseBridge, 0.6f),
            (NoseBridgeWidth, -0.35f), (NoseWidth, -0.3f), (ChinLength, 0.4f), (MouthWidth, -0.15f), (UpperLip, 0.2f)),
        new("Дерзкое", 9, 5, 6, 4, 0.1f, 0.65f, 0.15f, (Cheekbones, 0.6f), (Cheeks, 0.1f), (EyeTilt, 0.55f), (EyeSize, 0.25f), (NoseTipUp, 0.55f), (NoseLength, -0.2f),
            (JawWidth, 0.25f), (ChinWidth, 0.2f), (MouthWidth, 0.5f), (UpperLip, 0.6f), (LowerLip, 0.75f), (MouthForward, 0.35f), (MouthCorners, 0.3f)),
        new("Северное", 0, 7, 5, 1, -0.1f, -0.1f, 0.1f, (FaceWidth, 0.5f), (Cheekbones, 0.45f), (Cheeks, 0.15f), (Forehead, 0.2f), (EyeSpacing, 0.4f), (EyeOpen, -0.2f), (EyeTilt, 0.2f),
            (NoseWidth, 0.2f), (NoseBridge, -0.35f), (JawWidth, 0.4f), (JawHeight, 0.3f), (ChinWidth, 0.35f), (MouthWidth, 0.2f), (UpperLip, -0.2f))
    };

    public static int Count => All.Length;

    public static string Name(int index) => All[index].name;

    /// <summary>Записать готовое лицо в look целиком: все прежние черты и цвета заменяются</summary>
    public static void Apply(int index, FaceLook look)
    {
        var preset = All[index];
        System.Array.Clear(look.shapes, 0, look.shapes.Length);
        foreach (var (shape, value) in preset.shapes)
            look[shape] = value;
        look.eyeColor = preset.eyes;
        look.browStyle = preset.brows;
        look.browColor = preset.browColor;
        look.lipColor = preset.lips;
        look.browHeight = preset.browHeight;
        look.browTilt = preset.browTilt;
        look.browThickness = preset.browThickness;
        look.browSpacing = 0f;
    }
}
