using System;
using UnityEngine;

/// <summary>
/// Лицо игрока: переносит внешность (FaceLook) на модель и даёт мимике свои ручки.
/// Черты лица — формы (blend shapes) меша тела, их вместе с веками и ресницами добавляет к модели
/// FaceModelPostprocessor. Глаза — отдельные шары под костью головы: они поворачиваются (Gaze) и сдвигаются
/// вслед за веками. Брови и цвет губ рисует шейдер Game Tactick/Face, причёску показывает WornGear: она прячется
/// под шлемом. Собирает Tools/Unity/SetupFace.cs.
/// </summary>
public class CharacterFace : MonoBehaviour
{
    [SerializeField] SkinnedMeshRenderer body;
    [SerializeField] Transform leftEye;
    [SerializeField] Transform rightEye;
    [Tooltip("Номер материала лица у тела")]
    [SerializeField] int faceMaterial = 1;
    [Tooltip("Доля роста глаза, сдвиг в стороны, вверх и вглубь при ползунке 1, в единицах модели Blender. Числа из FaceData.json")]
    [SerializeField] float eyeSize, eyeSpacing, eyeHeight, eyeDepth;

    static readonly int BrowAlongId = Shader.PropertyToID("_BrowAlong");
    static readonly int BrowUpId = Shader.PropertyToID("_BrowUp");
    static readonly int BrowCellId = Shader.PropertyToID("_BrowCell");
    static readonly int BrowColorId = Shader.PropertyToID("_BrowColor");
    static readonly int LipColorId = Shader.PropertyToID("_LipColor");
    static readonly int IrisColorId = Shader.PropertyToID("_IrisColor");

    MaterialPropertyBlock block;
    WornGear worn;
    int[] shapeIndex, expressionIndex;
    float[] expression;
    Vector3 leftRest, rightRest;
    Quaternion leftTurn, rightTurn;
    Vector3 eyeScale;
    // Крупному глазу веко опускается дальше
    float blinkScale = 1f;

    /// <summary>Что показано сейчас</summary>
    public FaceLook Look { get; private set; }

    /// <summary>Когда внешность меняли последний раз (Time.time): пока её правят в редакторе, рот не двигается сам</summary>
    public float ShownAt { get; private set; }

    /// <summary>Атлас бровей: по нему же рисуются плитки выбора в редакторе</summary>
    public Texture BrowAtlas => body.sharedMaterials[faceMaterial].GetTexture("_BrowAtlas");

    /// <summary>Есть ли персонаж в кадре, хотя бы со спины</summary>
    public bool OnScreen => body.isVisible;

    /// <summary>Видно ли лицо игроку: в вылазке камера обычно за спиной, мимику тогда считать незачем</summary>
    public bool Visible => OnScreen
        && Vector3.Dot(Camera.main.transform.position - leftEye.position, leftEye.forward) > 0f;

    void Awake()
    {
        block = new MaterialPropertyBlock();
        worn = GetComponent<WornGear>();
        var mesh = body.sharedMesh;
        shapeIndex = Indices<FaceShape>(mesh);
        expressionIndex = Indices<FaceExpression>(mesh);
        expression = new float[expressionIndex.Length];
        leftRest = leftEye.localPosition;
        rightRest = rightEye.localPosition;
        leftTurn = leftEye.localRotation;
        rightTurn = rightEye.localRotation;
        eyeScale = leftEye.localScale;
        Show(Profile.Current.face);
    }

    static int[] Indices<T>(Mesh mesh) where T : Enum
    {
        var names = Enum.GetNames(typeof(T));
        var found = new int[names.Length];
        for (int i = 0; i < names.Length; i++)
        {
            found[i] = mesh.GetBlendShapeIndex(names[i]);
            if (found[i] < 0)
                throw new InvalidOperationException($"В меше {mesh.name} нет формы лица {names[i]}: переимпортируй модель и запусти SetupFace.cs.");
        }
        return found;
    }

    /// <summary>Показать внешность. В профиль она не пишется</summary>
    public void Show(FaceLook look)
    {
        Look = look;
        ShownAt = Time.time;
        for (int i = 0; i < shapeIndex.Length; i++)
            body.SetBlendShapeWeight(shapeIndex[i], look.shapes[i] * 100f);

        float size = 1f + eyeSize * look[FaceShape.EyeSize];
        PlaceEye(leftEye, leftRest, leftTurn, -1f, size);
        PlaceEye(rightEye, rightRest, rightTurn, 1f, size);
        blinkScale = size;
        for (int i = 0; i < 2; i++)
            body.SetBlendShapeWeight(expressionIndex[i], expression[i] * blinkScale * 100f);
        ShowEyelids();

        body.GetPropertyBlock(block, faceMaterial);
        SetBrows(look);
        block.SetColor(LipColorId, FaceLook.LipColors[look.lipColor]);
        body.SetPropertyBlock(block, faceMaterial);

        block.Clear();
        block.SetColor(IrisColorId, FaceLook.EyeColors[look.eyeColor]);
        leftEye.GetComponent<Renderer>().SetPropertyBlock(block);
        rightEye.GetComponent<Renderer>().SetPropertyBlock(block);
        block.Clear();
        worn.ShowHair(look.hair - 1, FaceLook.HairColors[look.hairColor]);
    }

    // Глаз в позе покоя смотрит вдоль взгляда модели, поэтому сдвиг задан в осях модели и поворачивается вместе с ним.
    // Сдвиги, как и сетка глаза, — в единицах модели Blender, в единицы кости головы их переводит масштаб глаза
    void PlaceEye(Transform eye, Vector3 rest, Quaternion turn, float side, float size)
    {
        var shift = new Vector3(side * eyeSpacing * Look[FaceShape.EyeSpacing], eyeHeight * Look[FaceShape.EyeHeight],
            -eyeDepth * Look[FaceShape.EyeDepth]);
        eye.localPosition = rest + turn * Vector3.Scale(shift, eyeScale);
        eye.localScale = eyeScale * size;
    }

    // Развёртка лица лежит боком: u — вверх по лбу, v — поперёк. Бровь рисуется в своих осях: вдоль — от переносицы
    // к виску, вверх — по лбу, обе от 0 до 1 на клетке атласа. Здесь собирается перевод из развёртки в эти оси
    void SetBrows(FaceLook look)
    {
        // Замерено по развёртке (Tools/Blender/face/export.py, BROWMAP): середина лица и метры модели Blender на единицу uv
        const float middle = 0.5641f, acrossPerMeter = 2.445f, acrossStart = -0.0089f, upStart = 0.543f, upPerMeter = 3.9f;
        const float length = 0.0305f, height = 0.0152f;
        float inner = 0.0076f + 0.0024f * look.browSpacing;
        float bottom = 1.0218f - 1.0295f + 0.0030f * look.browHeight;
        float thick = 1f + 0.42f * look.browThickness;
        float angle = 11f * look.browTilt * Mathf.Deg2Rad;
        float cos = Mathf.Cos(angle), sin = Mathf.Sin(angle);
        // точка лица в метрах: x = (|v − middle| − acrossStart) / acrossPerMeter, z = (u − upStart) / upPerMeter
        // поворот вокруг середины брови, затем в доли клетки; толщина — растяжение вокруг линии брови (0,42 клетки)
        float cx = inner + length * 0.5f, cz = bottom + height * 0.42f;
        var along = new Vector3(cos / length, sin / length, 0.5f - (cx * cos + cz * sin) / length);
        var up = new Vector3(-sin / (height * thick), cos / (height * thick), 0.42f - (-cx * sin + cz * cos) / (height * thick));
        Vector4 ToUv(Vector3 row) => new(row.x / acrossPerMeter, row.y / upPerMeter,
            row.z - row.x * acrossStart / acrossPerMeter - row.y * upStart / upPerMeter, middle);
        block.SetVector(BrowAlongId, ToUv(along));
        block.SetVector(BrowUpId, ToUv(up));
        // Атлас 2 × 4, первая бровь слева вверху
        block.SetVector(BrowCellId, new Vector4(0.5f, 0.25f, look.browStyle % 2 * 0.5f, (3 - look.browStyle / 2) * 0.25f));
        block.SetColor(BrowColorId, FaceLook.BrowColors[look.browColor]);
    }

    /// <summary>Мимика, 0…1 (MouthSide — от −1 до 1). Моргание само учитывает раскрытие глаз этого лица</summary>
    public void Express(FaceExpression kind, float weight)
    {
        int i = (int)kind;
        if (Mathf.Abs(expression[i] - weight) < 0.002f && weight is not (0f or 1f) || expression[i] == weight)
            return;
        expression[i] = weight;
        bool blink = kind <= FaceExpression.BlinkR;
        body.SetBlendShapeWeight(expressionIndex[i], weight * 100f * (blink ? blinkScale : 1f));
        if (blink)
            ShowEyelids();
    }

    // Моргание рассчитано на исходный разрез глаз: закрываясь, веко сходит к нему, иначе остаётся щель или веко уходит ниже нижнего
    void ShowEyelids()
    {
        float closed = 0.5f * (expression[(int)FaceExpression.BlinkL] + expression[(int)FaceExpression.BlinkR]);
        body.SetBlendShapeWeight(shapeIndex[(int)FaceShape.EyeOpen], Look[FaceShape.EyeOpen] * (1f - closed) * 100f);
    }

    /// <summary>Куда смотрят глаза относительно головы, градусы: вправо и вниз — плюс</summary>
    public void Gaze(float yaw, float pitch)
    {
        var turn = Quaternion.Euler(pitch, yaw, 0f);
        leftEye.localRotation = leftTurn * turn;
        rightEye.localRotation = rightTurn * turn;
    }
}
