using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Камера игрока в тесноте. Обычная камера стоит почти за спиной (0,2 м вправо от оси тела), и стена позади
/// прижимает её по этой линии внутрь модели: экран закрывают куски тела и рюкзака изнутри. Поэтому, когда сзади
/// мало места, SurvivorShooter уводит её за плечо, в ту же точку, что при прицеливании: оттуда модель сбоку.
/// Если и вбок некуда (угол, узкий проход), модель на это время не рисуется, остаётся её тень.
/// Обычный класс, как ShooterHud: создаёт и вызывает его SurvivorShooter, у ботов его нет.
/// </summary>
public class TightCamera
{
    // Место позади в метрах: с этого камера начинает уходить за плечо и при этом она там уже целиком
    const float ShoulderFrom = 1.6f;
    const float ShoulderFull = 0.8f;
    // Расстояние от камеры до оси тела (таз — голова), ближе которого модель скрыта. У прицела спиной к стене
    // оно 0,6 м, и там ствол в кадре нужен. Два порога, чтобы на границе модель не мигала
    const float HideDistance = 0.45f;
    const float ShowDistance = 0.5f;

    readonly GameObject body;
    readonly CinemachineThirdPersonFollow follow;
    readonly Transform eye, hips, head;
    readonly float side;
    readonly float distance;
    Renderer[] renderers;
    ShadowCastingMode[] shadowModes;

    /// <summary>Модель сейчас скрыта</summary>
    public bool BodyHidden { get; private set; }

    /// <summary>Звать, пока у камеры настройки обычного вида: от них считается место позади</summary>
    public TightCamera(GameObject body, CinemachineThirdPersonFollow follow, Transform eye, Transform hips, Transform head)
    {
        this.body = body;
        this.follow = follow;
        this.eye = eye;
        this.hips = hips;
        this.head = head;
        side = Mathf.Lerp(-follow.ShoulderOffset.x, follow.ShoulderOffset.x, follow.CameraSide);
        distance = follow.CameraDistance;
    }

    /// <summary>
    /// Насколько увести камеру за плечо, 0..1. Место меряется за обычной камерой, а не за текущей: иначе у края
    /// стены сдвиг открывал бы место, место убирало бы сдвиг, и камера дрожала бы
    /// </summary>
    public float ShoulderBlend()
    {
        var obstacles = follow.AvoidObstacles;
        var ray = new Ray(eye.position + eye.right * side, -eye.forward);
        float room = RuntimeUtility.SphereCastIgnoreTag(ray, obstacles.CameraRadius, out var hit, distance,
            obstacles.CollisionFilter, obstacles.IgnoreTag) ? hit.distance : distance;
        return Mathf.InverseLerp(ShoulderFrom, ShoulderFull, room);
    }

    /// <summary>Скрыть или вернуть модель. Звать, когда Cinemachine уже поставил камеру в этом кадре</summary>
    public void UpdateBody(Vector3 camera)
    {
        var spine = head.position - hips.position;
        float t = Mathf.Clamp01(Vector3.Dot(camera - hips.position, spine) / spine.sqrMagnitude);
        float gap = Vector3.Distance(camera, hips.position + spine * t);
        if (gap < (BodyHidden ? ShowDistance : HideDistance))
            HideBody();
        else
            ShowBody();
    }

    void HideBody()
    {
        if (BodyHidden)
            return;
        BodyHidden = true;
        // Список один на всю игру: стволы, снаряжение, аптечка и граната висят на игроке с начала, выключенные.
        // Частицы не трогаем: вспышка выстрела и лечение должны быть видны
        if (renderers == null)
        {
            renderers = System.Array.FindAll(body.GetComponentsInChildren<Renderer>(true), r => r is SkinnedMeshRenderer or MeshRenderer);
            shadowModes = new ShadowCastingMode[renderers.Length];
        }
        for (int i = 0; i < renderers.Length; i++)
        {
            shadowModes[i] = renderers[i].shadowCastingMode;
            // Без тени игрока на земле было бы заметно, что модель пропала
            if (shadowModes[i] == ShadowCastingMode.Off)
                renderers[i].forceRenderingOff = true;
            else
                renderers[i].shadowCastingMode = ShadowCastingMode.ShadowsOnly;
        }
    }

    /// <summary>Вернуть модель</summary>
    public void ShowBody()
    {
        if (!BodyHidden)
            return;
        BodyHidden = false;
        for (int i = 0; i < renderers.Length; i++)
        {
            renderers[i].forceRenderingOff = false;
            renderers[i].shadowCastingMode = shadowModes[i];
        }
    }
}
