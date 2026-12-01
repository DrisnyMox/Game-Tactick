using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Визуальный след выстрела (трассер и остаточный пороховой/ионный шлейф) в мировых координатах.
/// Живёт отдельно от оружия, чтобы след долетал и таял даже после смены ствола, и берётся из пула
/// в ShooterWeapon без аллокаций во время боя.
/// </summary>
public sealed class BulletFlight : MonoBehaviour
{
    readonly struct StyleConfig
    {
        public readonly float Speed;
        public readonly float InitialLeadTime;
        public readonly float CoreLength;
        public readonly float MinCoreTime;
        public readonly float WakeDuration;
        public readonly float SmokeStartRadius;
        public readonly float SmokeEndRadius;
        public readonly float SmokeOpacity;
        public readonly Color CoreColor;
        public readonly Color SmokeColor;

        public StyleConfig(
            float speed, float initialLeadTime, float coreLength, float minCoreTime,
            float wakeDuration, float smokeStartRadius, float smokeEndRadius,
            float smokeOpacity, Color coreColor, Color smokeColor)
        {
            Speed = speed;
            InitialLeadTime = initialLeadTime;
            CoreLength = coreLength;
            MinCoreTime = minCoreTime;
            WakeDuration = wakeDuration;
            SmokeStartRadius = smokeStartRadius;
            SmokeEndRadius = smokeEndRadius;
            SmokeOpacity = smokeOpacity;
            CoreColor = coreColor;
            SmokeColor = smokeColor;
        }
    }

    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    static readonly int SmokeColorId = Shader.PropertyToID("_SmokeColor");
    static readonly int MuzzleStyleId = Shader.PropertyToID("_MuzzleStyle");
    static readonly int PathLengthId = Shader.PropertyToID("_PathLength");
    static readonly int TailDistId = Shader.PropertyToID("_TailDist");
    static readonly int HeadDistId = Shader.PropertyToID("_HeadDist");
    static readonly int CoreHeadDistId = Shader.PropertyToID("_CoreHeadDist");
    static readonly int CoreLengthId = Shader.PropertyToID("_CoreLength");
    static readonly int CoreBoostId = Shader.PropertyToID("_CoreBoost");
    static readonly int AgeId = Shader.PropertyToID("_Age");
    static readonly int WakeDurationId = Shader.PropertyToID("_WakeDuration");
    static readonly int WakeAlphaId = Shader.PropertyToID("_WakeAlpha");
    static readonly int SmokeOpacityId = Shader.PropertyToID("_SmokeOpacity");
    static readonly int StartBandWidthId = Shader.PropertyToID("_StartBandWidth");
    static readonly int EndBandWidthId = Shader.PropertyToID("_EndBandWidth");
    static readonly int ShotSeedId = Shader.PropertyToID("_ShotSeed");

    LineRenderer wake;
    MaterialPropertyBlock properties;
    StyleConfig config;
    Vector3 origin;
    Vector3 direction;
    float distance;
    float effectiveCoreLength;
    float tailTravel;
    float headTravel;
    float coreHeadTravel;
    float startTime;
    float impactTime;
    float coreBoost;
    float shotSeed;

    static StyleConfig ConfigFor(ShooterWeapon.MuzzleStyle style) => style switch
    {
        ShooterWeapon.MuzzleStyle.Carbine => new StyleConfig(
            speed: 780f,
            initialLeadTime: 0.0055f,
            coreLength: 7.5f,
            minCoreTime: 0.095f,
            wakeDuration: 0.45f,
            smokeStartRadius: 0.019f,
            smokeEndRadius: 0.082f,
            smokeOpacity: 0.50f,
            coreColor: new Color(3.6f, 2.10f, 0.55f, 1f),
            smokeColor: new Color(0.54f, 0.51f, 0.49f, 1f)),

        ShooterWeapon.MuzzleStyle.SiegeGun => new StyleConfig(
            speed: 520f,
            initialLeadTime: 0.0075f,
            coreLength: 7.2f,
            minCoreTime: 0.155f,
            wakeDuration: 0.72f,
            smokeStartRadius: 0.026f,
            smokeEndRadius: 0.115f,
            smokeOpacity: 0.58f,
            coreColor: new Color(2.35f, 0.70f, 3.55f, 1f),
            smokeColor: new Color(0.44f, 0.33f, 0.56f, 1f)),

        _ => new StyleConfig(
            speed: 680f,
            initialLeadTime: 0.0060f,
            coreLength: 8.5f,
            minCoreTime: 0.115f,
            wakeDuration: 0.55f,
            smokeStartRadius: 0.022f,
            smokeEndRadius: 0.095f,
            smokeOpacity: 0.56f,
            coreColor: new Color(3.4f, 1.50f, 0.36f, 1f),
            smokeColor: new Color(0.52f, 0.49f, 0.47f, 1f)),
    };

    public void Configure(ShooterWeapon.MuzzleStyle muzzleStyle, Material material)
    {
        config = ConfigFor(muzzleStyle);
        wake = gameObject.AddComponent<LineRenderer>();
        wake.sharedMaterial = material;
        wake.useWorldSpace = true;
        wake.positionCount = 2;
        float initialBand = config.SmokeStartRadius * 2.9f;
        wake.startWidth = initialBand;
        wake.endWidth = initialBand;
        wake.textureMode = LineTextureMode.Stretch;
        wake.alignment = LineAlignment.View;
        wake.shadowCastingMode = ShadowCastingMode.Off;
        wake.receiveShadows = false;
        wake.generateLightingData = false;

        properties = new MaterialPropertyBlock();
        properties.SetColor(BaseColorId, config.CoreColor);
        properties.SetColor(SmokeColorId, config.SmokeColor);
        properties.SetFloat(MuzzleStyleId, (float)muzzleStyle);
        properties.SetFloat(CoreLengthId, config.CoreLength);
        properties.SetFloat(WakeDurationId, config.WakeDuration);
        properties.SetFloat(SmokeOpacityId, config.SmokeOpacity);
        wake.SetPropertyBlock(properties);
    }

    public void Launch(Vector3 start, Vector3 end, float boost)
    {
        Vector3 path = end - start;
        distance = path.magnitude;
        if (distance < 0.25f)
            return;

        origin = start;
        direction = path / distance;
        coreBoost = boost;
        shotSeed = Random.Range(0f, 100f);
        startTime = Time.time;

        // На коротких дистанциях укорачиваем сердечник, чтобы пуля отрывалась от ствола, а не зависала лучом.
        effectiveCoreLength = Mathf.Min(config.CoreLength, Mathf.Max(1.8f, distance * 0.82f));
        // Хвост дымного следа начинается чуть впереди дула, чтобы полоса вырывалась из вспышки, а не из металла.
        tailTravel = Mathf.Min(0.10f, distance * 0.05f);
        // Первый кадр уже протягивает пулю вперёд, синхронизируя близкие выстрелы с мгновенным попаданием.
        headTravel = Mathf.Min(distance, config.Speed * config.InitialLeadTime);
        coreHeadTravel = headTravel;
        impactTime = headTravel >= distance ? 0f : -1f;

        transform.SetPositionAndRotation(start, Quaternion.LookRotation(direction));
        gameObject.SetActive(true);
        UpdateVisual(0f);
    }

    void Update()
    {
        float age = Time.time - startTime;
        headTravel = Mathf.Min(distance, config.Speed * (age + config.InitialLeadTime));
        if (headTravel >= distance)
        {
            if (impactTime < 0f)
                impactTime = Mathf.Max(0f, distance / config.Speed - config.InitialLeadTime);

            // После попадания в цель сердечник плавно заходит внутрь точки удара с постоянной скоростью догорания.
            float drainSpeed = effectiveCoreLength / config.MinCoreTime;
            coreHeadTravel = distance + (age - impactTime) * drainSpeed;
        }
        else
        {
            coreHeadTravel = headTravel;
        }

        if (age >= config.WakeDuration && coreHeadTravel >= distance + effectiveCoreLength)
        {
            gameObject.SetActive(false);
            return;
        }

        UpdateVisual(age);
    }

    void UpdateVisual(float age)
    {
        float expand = Mathf.Clamp01(age / config.WakeDuration);
        float wakeAlpha = (1f - expand) * (1f - expand);
        float physSmokeR = Mathf.Lerp(config.SmokeStartRadius, config.SmokeEndRadius, Mathf.Sqrt(expand));
        // Запас ×2.9 (диаметр 2R × 1.45) вмещает турбулентные вихри дыма и мягкий сход к границе ленты.
        float physicalBand = physSmokeR * 2.9f;

        Vector3 tailPoint = origin + direction * tailTravel;
        Vector3 headPoint = origin + direction * headTravel;

        float startBand = physicalBand;
        float endBand = physicalBand;
        var cam = Camera.main;
        if (cam != null && !cam.orthographic)
        {
            // Независимая перспективная коррекция концов держит дальний край читаемым (≥10.5 px) и не раздувает ленту у ствола.
            float startMinBand = Mathf.Min(physicalBand * 8f, 10.5f * PixelWorldSize(cam, tailPoint));
            float endMinBand = Mathf.Min(physicalBand * 8f, 10.5f * PixelWorldSize(cam, headPoint));
            startBand = Mathf.Max(physicalBand, startMinBand);
            endBand = Mathf.Max(physicalBand, endMinBand);
        }

        wake.startWidth = startBand;
        wake.endWidth = endBand;
        wake.SetPosition(0, tailPoint);
        wake.SetPosition(1, headPoint);

        properties.SetFloat(PathLengthId, distance);
        properties.SetFloat(TailDistId, tailTravel);
        properties.SetFloat(HeadDistId, headTravel);
        properties.SetFloat(CoreHeadDistId, coreHeadTravel);
        properties.SetFloat(CoreLengthId, effectiveCoreLength);
        properties.SetFloat(CoreBoostId, coreBoost);
        properties.SetFloat(AgeId, age);
        properties.SetFloat(WakeAlphaId, wakeAlpha);
        properties.SetFloat(StartBandWidthId, startBand);
        properties.SetFloat(EndBandWidthId, endBand);
        properties.SetFloat(ShotSeedId, shotSeed);
        wake.SetPropertyBlock(properties);
    }

    static float PixelWorldSize(Camera cam, Vector3 point)
    {
        float depth = Mathf.Max(0.5f, Vector3.Dot(point - cam.transform.position, cam.transform.forward));
        return 2f * depth * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) / Mathf.Max(1, cam.pixelHeight);
    }
}
