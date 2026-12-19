using UnityEngine;
using UnityEngine.Serialization;

/// <summary>
/// Ствол выжившего: свойства ствола (магазин, темп, урон и его спад с дальностью, отдача, ход), точки на модели
/// и эффекты выстрела. Стрельбу ведёт SurvivorShooter по свойствам надетого ствола, а этот компонент показывает
/// выстрел: вспышку у дула, свет, гильзу и звук. Цвет качества ствола красит места под него (шейдер
/// Game Tactick/Gear, маска — Tools/Blender/quality_mask.py), как у частей снаряжения.
/// Префаб ScrapRifle собирает Tools/Unity/SetupSurvivorShooter.cs из винтовки Invector (точки, частицы, звук),
/// модель ставит Tools/Unity/SetupScrapRifle.cs; NomadCarbine — Tools/Unity/SetupNomadCarbine.cs из ScrapRifle,
/// гранатомёт SunLauncher — Tools/Unity/SetupSunLauncher.cs. Ствол со снарядом (projectile) стреляет не пулей-лучом,
/// а снарядом со взрывом (Grenade), урон и спад урона ему не нужны.
/// Имя префаба — имя ствола в снаряжении (Gear.Model).
/// </summary>
public class ShooterWeapon : MonoBehaviour
{
    static readonly int QualityColorId = Shader.PropertyToID("_QualityColor");

    [Tooltip("Точка дула: от неё летит пуля")]
    [FormerlySerializedAs("Muzzle")]
    [SerializeField] Transform muzzle;

    [Tooltip("Положение и поворот кости левой кисти на цевье: туда SurvivorShooter ставит левую ладонь")]
    [FormerlySerializedAs("LeftHandGrip")]
    [SerializeField] Transform leftHandGrip;

    [Tooltip("Допустимый доворот левой ключицы, если рука не достаёт до цевья")]
    [SerializeField, Range(0f, 45f)] float maxSupportShoulderAngle;

    [Tooltip("Сдвиг оружия при упоре в открытое плечо, в локальных осях ствола")]
    [SerializeField] Vector3 bareShoulderOffset;
    [Tooltip("Поворот локтя вокруг оси от правого плеча до запястья при упоре без наплечника")]
    [SerializeField, Range(-90f, 90f)] float bareShoulderElbowAngle;

    [Tooltip("Положение и поворот кости правой кисти на пистолетной рукояти: туда SurvivorShooter переносит кисть")]
    [SerializeField] Transform rightHandGrip;

    [Tooltip("Вспышка и дым у дула: перезапускаются на каждый выстрел")]
    [SerializeField] ParticleSystem[] muzzleParticles;
    [SerializeField] MuzzleFlashSet muzzleFlashSet;
    const float TracerBurstResetTime = 0.28f;
    [SerializeField] Material tracerMaterial;
    readonly System.Collections.Generic.List<BulletFlight> flights = new();
    int tracerBurstIndex;
    float lastTracerTime = float.NegativeInfinity;
    int pendingTracers;
    float pendingFlashStrength;
    Vector3[] tracerEnds;
    float tracerBoost;
    const int ShotgunWakePuffsPerPellet = 3;
    int shotgunMuzzlePuffCount;

    struct FlashEmitter
    {
        public ParticleSystem particles;
        public ParticleSystemRenderer flame;
        public int side;
        public Quaternion originalRotation;
        public ParticleSystemRenderMode originalMode;
    }

    FlashEmitter[] flashEmitters;
    MaterialPropertyBlock flameProperties;
    static readonly int FlameMapId = Shader.PropertyToID("_BaseMap");
    int lastFlashSheet = -1;
    float baseFlashIntensity;

    public enum MuzzleStyle { Rifle, Carbine, SiegeGun, Launcher, Shotgun }
    [SerializeField] MuzzleStyle muzzleStyle;

    [Tooltip("Гильза: одна частица на выстрел. Пусто — гильз нет (у гранатомёта они остаются в барабане)")]
    [SerializeField] ParticleSystem shellParticles;

    [SerializeField] Light flashLight;
    [SerializeField] float flashTime = 0.04f;
    [SerializeField] AudioSource audioSource;
    [SerializeField] AudioSource distantShotSource;
    AudioSource shotSource;
    AudioSource reloadSource;
    ReloadSound preparedReloadSound;
    float reloadSoundDuration;
    float reloadSoundStartedAt;
    bool reloadSoundPending;
    bool reloadSoundPaused;

    [SerializeField] AudioClip fireClip;
    [Tooltip("Ещё варианты звука выстрела: каждый выстрел берёт случайный из fireClip и этих, иначе очередь звучит " +
             "одной записью по кругу")]
    [SerializeField] AudioClip[] fireVariants = System.Array.Empty<AudioClip>();
    [Tooltip("Исключать предыдущий вариант при выборе звука следующего выстрела")]
    [SerializeField] bool avoidRepeatFireClip;
    [Tooltip("Каждый выстрел звучит выше или ниже на случайную долю до этой: у очереди нет двух одинаковых выстрелов")]
    [Range(0f, 0.1f)] [SerializeField] float firePitchJitter = 0.04f;
    [Tooltip("Отзвук выстрела на открытом месте (раскат), длиннее самого выстрела. Играет одним голосом, после " +
             "последнего выстрела звучит до конца. Без него — только fireClip (ScrapRifle: запись Invector короткая)")]
    [SerializeField] AudioClip fireTailClip;
    [Tooltip("Отрезок отзвука, где раскат громче всего, с: в очереди каждый выстрел переводит отзвук в случайное место " +
             "этого отрезка, и раскат держится ровно")]
    [SerializeField] float fireTailHoldFrom = 0.12f;
    [SerializeField] float fireTailHoldTo = 0.3f;
    [SerializeField] AudioClip reloadClip;
    [SerializeField] AudioClip emptyClip;

    [Header("Стрельба")]
    [SerializeField] int magazineSize = 30;
    [SerializeField] float fireInterval = 0.1f;
    [Tooltip("У игрока один выстрел на нажатие спуска")]
    [SerializeField] bool semiAutomatic;
    [SerializeField] float reloadTime = 2.6f;
    [SerializeField] float range = 200f;
    [Tooltip("Урон одной пули вблизи (CharacterHealth умножает его при попадании в голову)")]
    [SerializeField] float damage = 20f;
    [Tooltip("Число дробин в одном выстреле. Одна — обычная пуля")]
    [Range(1, 12)] [SerializeField] int pelletsPerShot = 1;
    [Tooltip("С этой дальности урон пули начинает падать, м")]
    [SerializeField] float falloffStart = 200f;
    [Tooltip("К этой дальности урон падает до доли farDamageShare и дальше не меняется, м")]
    [SerializeField] float falloffEnd = 200f;
    [Range(0f, 1f)] [SerializeField] float farDamageShare = 1f;
    [Tooltip("Толчок телам с Rigidbody от попадания")]
    [SerializeField] float hitImpulse = 4f;
    [Tooltip("Вероятность сбить с ног при попадании в прыжке или сальто (1 = всегда)")]
    [Range(0f, 1f)] [SerializeField] float jumpKnockdownChance;
    [Tooltip("Скорость отбрасывания всего тела при сбивании в прыжке, м/с")]
    [Min(0f)] [SerializeField] float jumpKnockbackSpeed;
    [Tooltip("Точечный импульс в поражённую кость (закручивает рэгдолл с учётом точки попадания), Н·с")]
    [Min(0f)] [SerializeField] float jumpHitPointImpulse;
    [Tooltip("Доля шанса и силы сбивания в прыжке на дальней дистанции (falloffEnd)")]
    [Range(0f, 1f)] [SerializeField] float farKnockbackShare = 1f;
    [Tooltip("Дальность усиленного толчка дробью, м. Ноль отключает эффект")]
    [Min(0f)] [SerializeField] float pelletKnockbackRange;
    [Tooltip("Прибавка скорости рэгдолла от всех дробин в упор, м/с")]
    [Min(0f)] [SerializeField] float pelletKnockbackSpeed;
    [Tooltip("Дополнительная прибавка скорости лёгкому обломку от всех дробин в упор, м/с")]
    [Min(0f)] [SerializeField] float pelletFragmentImpulse;
    [Tooltip("Радиус пробоины от пули в вокселях")]
    [Min(0.75f)] [SerializeField] float craterRadiusInVoxels = 1.3f;
    [Tooltip("Прибавка к радиусу пробоины дроби в упор, в вокселях")]
    [Min(0f)] [SerializeField] float pelletCraterRadiusBonus;
    [Tooltip("Дальность увеличенной пробоины дроби, м. Ноль отключает эффект")]
    [Min(0f)] [SerializeField] float pelletCraterBoostRange;

    [Header("Разброс")]
    [Tooltip("Базовый радиус конуса разброса пуль при одиночном выстреле, градусы")]
    [Min(0f)] [SerializeField] float spreadAngle = 0.25f;
    [Tooltip("Добавка к разбросу за каждый выстрел в очереди, градусы")]
    [Min(0f)] [SerializeField] float spreadBloomPerShot = 0.18f;
    [Tooltip("Предельный радиус разброса при непрерывной очереди, градусы")]
    [Min(0f)] [SerializeField] float maxSpreadAngle = 0.65f;
    [Tooltip("Скорость сужения разброса после выстрела, градусы/с")]
    [Min(0.1f)] [SerializeField] float spreadRecovery = 1.2f;

    [Header("Снаряд (гранатомёт)")]
    [Tooltip("Снаряд вместо пули: летит дугой из дула в точку под прицелом и взрывается от удара. " +
             "Пусто — пуля-луч с уроном damage")]
    [SerializeField] Grenade projectile;
    [Tooltip("Скорость снаряда при вылете, м/с: от неё дуга и дальность (дальше v²/g снаряд не долетает)")]
    [SerializeField] float projectileSpeed = 40f;

    [Header("Отдача")]
    [Tooltip("Камера игрока уходит вверх на столько градусов за выстрел")]
    [SerializeField] float recoilPitch = 0.3f;
    [Tooltip("И вбок на случайный угол до стольких градусов")]
    [SerializeField] float recoilYaw = 0.08f;
    [Tooltip("Корпус со стволом вздрагивает вверх на столько градусов за выстрел (виден и у ботов)")]
    [SerializeField] float kickAngle = 2.5f;
    [Tooltip("Подъём ствола в градусах на единицу пружинного отката рук")]
    [SerializeField] float barrelKickPitch;
    [Tooltip("Смещение ствола назад в метрах на единицу пружинного отката рук")]
    [SerializeField] float barrelKickTravel = 0.015f;

    [Header("Ход")]
    [Tooltip("Скорость шага с прицелом, м/с")]
    [SerializeField] float aimMoveSpeed = 1.8f;
    [Tooltip("Множитель скорости шага и бега без прицела: лёгкий ствол — быстрее")]
    [SerializeField] float moveSpeedScale = 1f;

    [Header("Бот с этим стволом")]
    [Tooltip("Дальше этого бот не стреляет, м")]
    [SerializeField] float botFireDistance = 55f;
    [Tooltip("Ближе этого бот не подходит, а ходит боком, м")]
    [SerializeField] float botKeepDistance = 14f;

    float flashUntil;
    float lastShotTime = float.NegativeInfinity;
    int lastFireClipIndex = -1;
    MeshRenderer[] renderers;
    float basePitch;
    MaterialPropertyBlock block;

    [Tooltip("Держать у бедра за верхнюю ручку, в том числе при прицеливании")]
    [SerializeField] bool hipCarry;
    public bool HipCarry => hipCarry;

    public Transform Muzzle => muzzle;
    public Transform LeftHandGrip => leftHandGrip;
    public float MaxSupportShoulderAngle => maxSupportShoulderAngle;
    public Vector3 BareShoulderOffset => bareShoulderOffset;
    public float BareShoulderElbowAngle => bareShoulderElbowAngle;
    public Transform RightHandGrip => rightHandGrip;
    public AudioSource Audio => audioSource;

    public int MagazineSize => magazineSize;
    public float FireInterval => fireInterval;
    public bool SemiAutomatic => semiAutomatic;
    public float ReloadTime => reloadTime;
    public float Range => range;
    public int PelletsPerShot => Mathf.Clamp(pelletsPerShot, 1, 12);
    public float CraterRadiusInVoxels => craterRadiusInVoxels;
    public float SpreadAngle => spreadAngle;
    public float SpreadBloomPerShot => spreadBloomPerShot;
    public float MaxSpreadAngle => maxSpreadAngle;
    public float SpreadRecovery => spreadRecovery;
    public float HitImpulse => hitImpulse;
    public float JumpKnockdownChance => jumpKnockdownChance;
    public float JumpKnockbackSpeed => jumpKnockbackSpeed;
    public float JumpHitPointImpulse => jumpHitPointImpulse;
    public float PelletKnockbackRange => pelletKnockbackRange;
    public float PelletKnockbackSpeed => pelletKnockbackSpeed;
    /// <summary>Снаряд гранатомёта; null — ствол стреляет пулей</summary>
    public Grenade Projectile => projectile;
    public float ProjectileSpeed => projectileSpeed;
    public float RecoilPitch => recoilPitch;
    public float RecoilYaw => recoilYaw;
    public float KickAngle => kickAngle;
    public float BarrelKickPitch => barrelKickPitch;
    public float BarrelKickTravel => barrelKickTravel;
    public float AimMoveSpeed => aimMoveSpeed;
    public float MoveSpeedScale => moveSpeedScale;
    public float BotFireDistance => botFireDistance;
    public float BotKeepDistance => botKeepDistance;

    /// <summary>Урон пули на этой дальности: полный до falloffStart, к falloffEnd падает до доли farDamageShare</summary>
    public float DamageAt(float distance)
    {
        float t = falloffEnd > falloffStart ? Mathf.Clamp01((distance - falloffStart) / (falloffEnd - falloffStart)) : 0f;
        return damage * Mathf.Lerp(1f, farDamageShare, t);
    }

    internal float KnockbackFactorAt(float distance, float rangeScale = 1f)
    {
        if (distance > range)
            return 0f;
        float start = falloffStart * rangeScale;
        float end = falloffEnd * rangeScale;
        float t = end > start ? Mathf.Clamp01((distance - start) / (end - start)) : 0f;
        return Mathf.Lerp(1f, farKnockbackShare, t);
    }

    internal float PelletKnockbackAt(float distance, float rangeScale = 1f) =>
        pelletKnockbackSpeed * ClosePelletFactor(distance, pelletKnockbackRange * rangeScale);

    internal float JumpKnockbackAt(float distance, float rangeScale = 1f) =>
        jumpKnockbackSpeed * KnockbackFactorAt(distance, rangeScale);

    internal float PelletFragmentBonusAt(float distance) => pelletFragmentImpulse * ClosePelletFactor(distance, pelletKnockbackRange);

    internal float PelletCraterRadiusAt(float distance) =>
        craterRadiusInVoxels + pelletCraterRadiusBonus * ClosePelletFactor(distance, pelletCraterBoostRange);

    static float ClosePelletFactor(float distance, float range) => distance < range ? 1f - distance / range : 0f;

    void Awake()
    {
        flashLight.enabled = false;
        ConfigureMuzzle();
        PrepareFlashEmitters();
        baseFlashIntensity = flashLight.intensity;
        if (tracerMaterial != null)
            tracerEnds = new Vector3[PelletsPerShot];
        // Только модель: частицы выстрела не красятся
        renderers = GetComponentsInChildren<MeshRenderer>(true);
        block = new MaterialPropertyBlock();
        if (shotSource == null)
            shotSource = audioSource;
        basePitch = audioSource.pitch;
        audioSource.playOnAwake = false;
        audioSource.clip = fireTailClip;
    }

    void PrepareFlashEmitters()
    {
        flameProperties = new MaterialPropertyBlock();
        var emitters = new System.Collections.Generic.List<FlashEmitter>();
        ParticleSystem sideTemplate = null;
        foreach (var particles in muzzleParticles)
        {
            if (muzzleStyle == MuzzleStyle.Shotgun && particles.name == "Smoke_1")
            {
                var main = particles.main;
                shotgunMuzzlePuffCount = main.maxParticles;
                main.maxParticles = shotgunMuzzlePuffCount + ShotgunWakePuffsPerPellet * PelletsPerShot;
            }
            int side = particles.name switch { "Fire_3" => 0, "Fire_4" => 1, "Fire_5" => 2, _ => -1 };
            if (side == 0)
                sideTemplate = particles;
            var flame = particles.name.StartsWith("Fire_", System.StringComparison.Ordinal)
                ? particles.GetComponent<ParticleSystemRenderer>() : null;
            emitters.Add(new FlashEmitter
            {
                particles = particles, flame = flame, side = side,
                originalRotation = particles.transform.localRotation,
                originalMode = flame != null ? flame.renderMode : ParticleSystemRenderMode.Billboard
            });
        }

        if (sideTemplate != null && muzzleFlashSet != null)
        {
            int capacity = 3;
            foreach (var variant in muzzleFlashSet.variants)
                capacity = Mathf.Max(capacity, variant.directions?.Length ?? 0);
            for (int side = 3; side < capacity; side++)
            {
                var extra = Instantiate(sideTemplate, sideTemplate.transform.parent, false);
                var flame = extra.GetComponent<ParticleSystemRenderer>();
                emitters.Add(new FlashEmitter { particles = extra, flame = flame, side = side,
                    originalRotation = extra.transform.localRotation, originalMode = flame.renderMode });
            }
        }
        flashEmitters = emitters.ToArray();
    }

    void ConfigureMuzzle()
    {
        switch (muzzleStyle)
        {
            case MuzzleStyle.Carbine:
                ShapeMuzzle(new Color(1f, 0.95f, 0.74f), core: 0.72f, petals: 0.28f, smoke: 0.46f, duration: 0.56f, lightScale: 0.65f);
                break;
            case MuzzleStyle.SiegeGun:
                ShapeMuzzle(new Color(1f, 0.38f, 0.26f), core: 1.25f, petals: 2.7f, smoke: 1.18f, duration: 1.15f, lightScale: 1.45f);
                break;
            case MuzzleStyle.Launcher:
                ShapeMuzzle(new Color(1f, 0.72f, 0.26f), core: 1.65f, petals: 0.58f, smoke: 2f, duration: 1.35f, lightScale: 1.25f);
                break;

        }
    }

    void ShapeMuzzle(Color tint, float core, float petals, float smoke, float duration, float lightScale)
    {
        // У общего эффекта две передние вспышки, три боковых лепестка и отдельный полупрозрачный дым.
        foreach (var particles in muzzleParticles)
        {
            var main = particles.main;
            if (particles.name == "Smoke_1")
            {
                if (muzzleStyle == MuzzleStyle.Carbine)
                {
                    particles.transform.SetPositionAndRotation(muzzle.position, muzzle.rotation);
                    main.simulationSpace = ParticleSystemSimulationSpace.Local;
                    var inheritVelocity = particles.inheritVelocity;
                    inheritVelocity.enabled = false;
                }
                main.startSizeMultiplier *= smoke;
                main.startLifetimeMultiplier *= Mathf.Sqrt(smoke);
                continue;
            }
            bool front = particles.name == "Fire_1" || particles.name == "Fire_2";
            main.startSizeMultiplier *= front ? core : petals;
            main.startColor = tint;
            main.startLifetimeMultiplier *= duration;
        }
        flashLight.color = tint;
        flashLight.range *= lightScale;
        flashLight.intensity *= lightScale;
        flashTime *= duration;
    }

    public void ConfigureBotAudio()
    {
        audioSource.spatialBlend = 1f;
        audioSource.minDistance = 4f;
        shotSource = distantShotSource != null ? distantShotSource : audioSource;
    }

    void Update()
    {
        if (flashLight.enabled && Time.time >= flashUntil)
            flashLight.enabled = false;
        if (reloadSoundDuration > 0f)
            UpdateReloadSound();
    }

    public void RecordBullet(Vector3 end, int pelletIndex = 0)
    {
        if (tracerEnds == null)
            return;
        if (pelletIndex == 0)
        {
            if (Time.time - lastTracerTime > TracerBurstResetTime)
                tracerBurstIndex = 0;
            lastTracerTime = Time.time;
            // У залпа одна яркость. У винтовок первый и каждый третий выстрел в серии ярче.
            tracerBoost = muzzleStyle switch
            {
                MuzzleStyle.Shotgun => Random.Range(0.88f, 1.06f),
                MuzzleStyle.SiegeGun => Random.Range(1.05f, 1.25f),
                _ => tracerBurstIndex % 3 == 0 ? Random.Range(1.30f, 1.48f) : Random.Range(0.95f, 1.10f),
            };
            tracerBurstIndex++;
        }
        tracerEnds[pelletIndex] = end;
        pendingTracers = pelletIndex + 1;
    }

    // Стрелок вызывает после IK: к этому моменту дуло уже в позе видимого кадра.
    public void PlayPendingShotVisuals()
    {
        if (pendingFlashStrength > 0f)
        {
            PlayFlash(pendingFlashStrength);
            pendingFlashStrength = 0f;
        }

        for (int i = 0; i < pendingTracers; i++)
        {
            var end = tracerEnds[i];
            float boost = tracerBoost;
            if (muzzleStyle == MuzzleStyle.Shotgun)
                boost *= 0.83f + 0.05f * (i * 3 % 5);
            if ((end - muzzle.position).sqrMagnitude < 0.0625f)
                continue;

            var flight = flights.Find(item => !item.gameObject.activeSelf);
            if (flight == null)
            {
                var instance = new GameObject(name + " • tracer");
                instance.layer = gameObject.layer;
                flight = instance.AddComponent<BulletFlight>();
                flight.Configure(muzzleStyle, tracerMaterial);
                flights.Add(flight);
            }
            flight.Launch(muzzle.position, end, boost);
        }
        pendingTracers = 0;
    }

    void OnDisable()
    {
        StopReloadSound();
        preparedReloadSound?.Release();
        preparedReloadSound = null;
        pendingTracers = 0;
        pendingFlashStrength = 0f;
    }

    void OnDestroy()
    {
        foreach (var flight in flights)
            if (flight != null)
                Destroy(flight.gameObject);
    }

    /// <summary>
    /// Цвет качества ствола: им шейдер Game Tactick/Gear красит места под него по маске. У ствола без маски
    /// (материал URP Lit) цвет ни на что не влияет
    /// </summary>
    public void Paint(Color qualityColor)
    {
        foreach (var r in renderers)
        {
            r.GetPropertyBlock(block);
            block.SetColor(QualityColorId, qualityColor);
            r.SetPropertyBlock(block);
        }
    }

    void PlayMuzzleFlash()
    {
        int count = muzzleFlashSet != null ? muzzleFlashSet.variants.Length : 0;
        MuzzleFlashSet.FlashVariant variant = default;
        if (count > 0)
        {
            lastFlashSheet = lastFlashSheet >= 0 && count > 1
                ? (lastFlashSheet + Random.Range(1, count)) % count
                : Random.Range(0, count);
            variant = muzzleFlashSet.variants[lastFlashSheet];
        }

        int directions = variant.directions?.Length ?? 0;
        foreach (var emitter in flashEmitters)
        {
            var particles = emitter.particles;
            particles.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
            var flame = emitter.flame;
            if (emitter.side >= 0)
            {
                if (emitter.side >= (directions == 0 ? 3 : directions))
                    continue;
                Quaternion rotation = emitter.originalRotation;
                if (directions > 0)
                {
                    Vector2 angles = variant.directions[emitter.side];
                    // Fire_1 и Fire_2 смотрят вдоль локальной Z общего держателя эффекта.
                    rotation = Quaternion.AngleAxis(angles.x, Vector3.forward)
                        * Quaternion.AngleAxis(angles.y, Vector3.up);
                }
                particles.transform.localRotation = rotation;
                flame.renderMode = variant.rounded ? ParticleSystemRenderMode.Billboard : emitter.originalMode;
            }
            if (flame != null && variant.sheet != null)
            {
                flame.GetPropertyBlock(flameProperties);
                flameProperties.SetTexture(FlameMapId, variant.sheet);
                flame.SetPropertyBlock(flameProperties);
            }
            if (muzzleStyle == MuzzleStyle.Shotgun)
                EmitShotgunBurst(particles, flame == null);
            else
                particles.Play(false);
        }
    }

    void EmitShotgunBurst(ParticleSystem emitter, bool smoke)
    {
        // Автоматический выброс в World Space читает позицию до LateUpdate. Передаём позу дула после IK явно.
        var main = emitter.main;
        var t = emitter.transform;
        emitter.Play(false);
        int count = smoke ? shotgunMuzzlePuffCount : main.maxParticles;
        for (int i = 0; i < count; i++)
        {
            var scatter = smoke ? Random.insideUnitCircle : Vector2.zero;
            var offset = t.right * scatter.x + t.up * scatter.y;
            float speed = main.startSpeed.Evaluate(0f, Random.value);
            var particle = new ParticleSystem.EmitParams
            {
                position = t.position + offset * 0.032f,
                velocity = (t.forward + offset * 0.6f).normalized * speed,
                applyShapeToPosition = false,
            };
            emitter.Emit(particle, 1);
        }
        if (smoke)
            EmitShotgunWake(emitter);

        // Инициализируем первый кадр сразу, иначе вспышка становится видимой только после удара по цели.
        emitter.Simulate(1f / 120f, withChildren: false, restart: false, fixedTimeStep: false);
        emitter.Play(false);
    }

    void EmitShotgunWake(ParticleSystem emitter)
    {
        var origin = muzzle.position;
        for (int pellet = 0; pellet < pendingTracers; pellet++)
        {
            var path = tracerEnds[pellet] - origin;
            float distance = path.magnitude;
            float smokeEnd = Mathf.Min(distance - 0.20f, 4.2f);
            if (smokeEnd <= 0.8f)
                continue;

            var direction = path / distance;
            for (int puff = 0; puff < ShotgunWakePuffsPerPellet; puff++)
            {
                float progress = (puff + Random.Range(0.15f, 0.95f)) / ShotgunWakePuffsPerPellet;
                var drift = Random.insideUnitSphere;
                var particle = new ParticleSystem.EmitParams
                {
                    position = origin + direction * Mathf.Lerp(0.55f, smokeEnd, progress)
                             + drift * Mathf.Lerp(0.07f, 0.23f, progress),
                    velocity = direction * Random.Range(0.48f, 1.4f) + drift * 1.35f + Vector3.up * 0.24f,
                    startSize = Random.Range(0.15f, 0.30f),
                    startLifetime = Random.Range(0.16f, 0.28f) * Mathf.Lerp(1f, 0.72f, progress),
                    startColor = new Color(0.61f, 0.56f, 0.50f, Mathf.Lerp(0.51f, 0.32f, progress)),
                    applyShapeToPosition = false,
                };
                emitter.Emit(particle, 1);
            }
        }
    }

    void PlayFlash(float strength)
    {
        PlayMuzzleFlash();
        flashLight.intensity = baseFlashIntensity * strength;
        flashLight.enabled = true;
        flashUntil = Time.time + flashTime * strength;
    }

    public void PlayShot()
    {
        float flashStrength = Random.Range(0.8f, 1.2f);
        if (muzzleStyle == MuzzleStyle.Shotgun)
            pendingFlashStrength = flashStrength;
        else
            PlayFlash(flashStrength);
        if (shellParticles != null)
            shellParticles.Emit(1);
        if (fireClip == null && fireVariants.Length == 0)
        {
            PlayTail();
            return;
        }
        int clipCount = fireVariants.Length + 1;
        bool skipLast = avoidRepeatFireClip && clipCount > 1 && lastFireClipIndex >= 0;
        int pick = Random.Range(0, skipLast ? clipCount - 1 : clipCount);
        if (skipLast && pick >= lastFireClipIndex)
            pick++;
        lastFireClipIndex = pick;
        // Высота звука — у всего AudioSource: хвост прошлого выстрела тоже чуть сдвигается, на слух это незаметно
        shotSource.pitch = basePitch * (1f + Random.Range(-firePitchJitter, firePitchJitter));
        shotSource.PlayOneShot(pick == 0 ? fireClip : fireVariants[pick - 1]);
        PlayTail();
    }

    // Отзвук — основной клип AudioSource, один голос на ствол: каждый PlayOneShot занимал бы свой, а у длинного
    // отзвука при темпе 0,07 с их набралось бы два десятка. Отдельный выстрел начинает отзвук с начала, с тишиной
    // до раската. В очереди отзвук не перезапускается: одни и те же первые доли секунды 14 раз в секунду звучат
    // металлическим дребезгом. Вместо этого он переходит в случайное место громкого отрезка
    void PlayTail()
    {
        if (fireTailClip == null)
            return;
        float since = Time.time - lastShotTime;
        lastShotTime = Time.time;
        if (!audioSource.isPlaying || since > fireTailHoldTo)
            audioSource.Play();
        else if (audioSource.time > fireTailHoldFrom)
            audioSource.time = Random.Range(fireTailHoldFrom, fireTailHoldTo);
    }

    internal bool PrepareReloadSound(float duration)
    {
        if (reloadClip == null || reloadClip.loadType != AudioClipLoadType.DecompressOnLoad)
            throw new System.InvalidOperationException($"{name}: для звука перезарядки нужен клип с Decompress On Load");

        var state = reloadClip.loadState;
        if (state == AudioDataLoadState.Unloaded)
        {
            if (!reloadClip.LoadAudioData())
                throw new System.InvalidOperationException($"{name}: не удалось загрузить звук перезарядки");
            state = reloadClip.loadState;
        }
        if (state == AudioDataLoadState.Failed)
            throw new System.InvalidOperationException($"{name}: не удалось загрузить звук перезарядки");
        if (state != AudioDataLoadState.Loaded)
            return false;

        int frames = Mathf.Max(1, Mathf.RoundToInt(duration * reloadClip.frequency));
        if (preparedReloadSound != null && preparedReloadSound.Clip.samples == frames)
            return true;

        var sound = ReloadSound.Acquire(reloadClip, frames);
        preparedReloadSound?.Release();
        preparedReloadSound = sound;
        return true;
    }

    public void PlayReload(float duration)
    {
        if (reloadSource == null)
        {
            reloadSource = audioSource.gameObject.AddComponent<AudioSource>();
            reloadSource.playOnAwake = false;
            reloadSource.outputAudioMixerGroup = audioSource.outputAudioMixerGroup;
            reloadSource.volume = audioSource.volume;
            reloadSource.mute = audioSource.mute;
            reloadSource.priority = audioSource.priority;
            reloadSource.panStereo = audioSource.panStereo;
            reloadSource.spatialBlend = audioSource.spatialBlend;
            reloadSource.spread = audioSource.spread;
            reloadSource.minDistance = audioSource.minDistance;
            reloadSource.maxDistance = audioSource.maxDistance;
            reloadSource.rolloffMode = audioSource.rolloffMode;
            if (audioSource.rolloffMode == AudioRolloffMode.Custom)
                reloadSource.SetCustomCurve(AudioSourceCurveType.CustomRolloff,
                                            audioSource.GetCustomCurve(AudioSourceCurveType.CustomRolloff));
            reloadSource.reverbZoneMix = audioSource.reverbZoneMix;
            // Движение стрелка не должно сдвигать скорость записи относительно анимации.
            reloadSource.dopplerLevel = 0f;
        }

        StopReloadSound();
        reloadSoundDuration = duration;
        reloadSoundStartedAt = Time.time;
        reloadSoundPending = true;
        UpdateReloadSound();
    }

    void UpdateReloadSound()
    {
        float timeScale = Time.timeScale;
        if (timeScale == 0f)
        {
            if (!reloadSoundPending && !reloadSoundPaused)
            {
                reloadSource.Pause();
                reloadSoundPaused = true;
            }
            return;
        }

        if (reloadSource.pitch != timeScale)
            reloadSource.pitch = timeScale;
        if (reloadSoundPending)
        {
            if (!PrepareReloadSound(reloadSoundDuration))
                return;

            float position = Time.time - reloadSoundStartedAt;
            if (position >= reloadSoundDuration)
                return;
            reloadSource.clip = preparedReloadSound.Clip;
            reloadSource.Play();
            if (position > 0f)
                reloadSource.time = position;
            reloadSoundPending = false;
        }
        else if (reloadSoundPaused)
        {
            reloadSource.UnPause();
            reloadSoundPaused = false;
        }
        else if (Time.unscaledDeltaTime * timeScale - Time.deltaTime > 0.001f)
        {
            // При длинном кадре Unity ограничивает шаг игрового времени, а звук идёт по времени аудиодвижка.
            float position = Time.time - reloadSoundStartedAt;
            if (position < reloadSource.clip.length)
            {
                if (!reloadSource.isPlaying)
                    reloadSource.Play();
                reloadSource.time = position;
            }
        }
    }

    public void StopReloadSound()
    {
        if (reloadSoundDuration == 0f)
            return;

        reloadSource.Stop();
        reloadSource.clip = null;
        reloadSoundDuration = 0f;
        reloadSoundPending = false;
        reloadSoundPaused = false;
    }

    public void PlayEmpty()
    {
        audioSource.pitch = basePitch;
        audioSource.PlayOneShot(emptyClip);
    }
}
