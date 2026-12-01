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
    struct MuzzleLayer
    {
        public float baseSize;
        public Quaternion localRotation;
        public int sideIndex;
        public bool forwardJet;
    }

    MuzzleLayer[] muzzleLayers;
    int previousSideCount = -1;
    float baseFlashIntensity;

    public enum MuzzleStyle { Rifle, Carbine, SiegeGun, Launcher }
    [SerializeField] MuzzleStyle muzzleStyle;

    [Tooltip("Гильза: одна частица на выстрел. Пусто — гильз нет (у гранатомёта они остаются в барабане)")]
    [SerializeField] ParticleSystem shellParticles;

    [SerializeField] Light flashLight;
    [SerializeField] float flashTime = 0.04f;
    [SerializeField] AudioSource audioSource;
    [SerializeField] AudioSource distantShotSource;
    AudioSource shotSource;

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
    [SerializeField] float reloadTime = 2.6f;
    [SerializeField] float range = 200f;
    [Tooltip("Урон одной пули вблизи (CharacterHealth умножает его при попадании в голову)")]
    [SerializeField] float damage = 20f;
    [Tooltip("С этой дальности урон пули начинает падать, м")]
    [SerializeField] float falloffStart = 200f;
    [Tooltip("К этой дальности урон падает до доли farDamageShare и дальше не меняется, м")]
    [SerializeField] float falloffEnd = 200f;
    [Range(0f, 1f)] [SerializeField] float farDamageShare = 1f;
    [Tooltip("Толчок телам с Rigidbody от попадания")]
    [SerializeField] float hitImpulse = 4f;
    [Tooltip("Радиус пробоины от пули в вокселях")]
    [Min(0.75f)] [SerializeField] float craterRadiusInVoxels = 1.3f;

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
    public float ReloadTime => reloadTime;
    public float Range => range;
    public float CraterRadiusInVoxels => craterRadiusInVoxels;
    public float HitImpulse => hitImpulse;
    /// <summary>Снаряд гранатомёта; null — ствол стреляет пулей</summary>
    public Grenade Projectile => projectile;
    public float ProjectileSpeed => projectileSpeed;
    public float RecoilPitch => recoilPitch;
    public float RecoilYaw => recoilYaw;
    public float KickAngle => kickAngle;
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

    void Awake()
    {
        flashLight.enabled = false;
        ConfigureMuzzle();
        muzzleLayers = new MuzzleLayer[muzzleParticles.Length];
        for (int i = 0; i < muzzleParticles.Length; i++)
        {
            var particles = muzzleParticles[i];
            muzzleLayers[i] = new MuzzleLayer
            {
                baseSize = particles.main.startSizeMultiplier,
                localRotation = particles.transform.localRotation,
                sideIndex = particles.name switch { "Fire_3" => 0, "Fire_4" => 1, "Fire_5" => 2, _ => -1 },
                forwardJet = particles.name == "Fire_2"
            };
        }
        baseFlashIntensity = flashLight.intensity;
        // Только модель: частицы выстрела не красятся
        renderers = GetComponentsInChildren<MeshRenderer>(true);
        block = new MaterialPropertyBlock();
        if (shotSource == null)
            shotSource = audioSource;
        basePitch = audioSource.pitch;
        audioSource.clip = fireTailClip;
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

    void PlayMuzzleFlash(float strength)
    {
        // Компактная осевая вспышка, одиночный выброс, вилка или трёхлучевая корона.
        int sideCount = previousSideCount < 0 ? Random.Range(0, 4) : (previousSideCount + Random.Range(1, 4)) % 4;
        previousSideCount = sideCount;
        int firstSide = Random.Range(0, 3);
        bool showForwardJet = sideCount == 0 || Random.value < 0.5f;
        float roll = Random.Range(0f, 360f);

        for (int i = 0; i < muzzleParticles.Length; i++)
        {
            var particles = muzzleParticles[i];
            var layer = muzzleLayers[i];
            particles.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
            if (layer.sideIndex >= 0)
            {
                if ((layer.sideIndex - firstSide + 3) % 3 >= sideCount)
                    continue;
                Transform emitter = particles.transform;
                Vector3 barrelAxis = emitter.parent.InverseTransformDirection(muzzle.forward);
                emitter.localRotation = Quaternion.AngleAxis(roll, barrelAxis) * layer.localRotation;
            }
            if (layer.forwardJet && !showForwardJet)
                continue;

            var main = particles.main;
            main.startSizeMultiplier = layer.baseSize * strength * Random.Range(0.85f, 1.15f);
            particles.Play(false);
        }
    }

    public void PlayShot()
    {
        float flashStrength = Random.Range(0.8f, 1.2f);
        PlayMuzzleFlash(flashStrength);
        if (shellParticles != null)
            shellParticles.Emit(1);
        flashLight.intensity = baseFlashIntensity * flashStrength;
        flashLight.enabled = true;
        flashUntil = Time.time + flashTime * flashStrength;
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

    public void PlayReload()
    {
        audioSource.pitch = basePitch;
        audioSource.PlayOneShot(reloadClip);
    }

    public void PlayEmpty()
    {
        audioSource.pitch = basePitch;
        audioSource.PlayOneShot(emptyClip);
    }
}
