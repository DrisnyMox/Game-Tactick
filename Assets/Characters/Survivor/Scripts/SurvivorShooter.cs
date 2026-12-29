using System.Collections.Generic;
using StarterAssets;
using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Стрельба выжившего поверх ThirdPersonController из Starter Assets.
/// Мышь: ПКМ - прицел, ЛКМ - огонь (тоже поднимает винтовку к плечу), колесо - камера ближе и дальше (CameraZoom).
/// Клавиша R - перезарядка.
/// Геймпад: левый бампер - прицел, правый курок - огонь, X (west) - перезарядка.
///
/// Как устроено:
///  * винтовка висит на правой кисти из анимации, после этого своя IK на две кости (TwoBoneIK) переносит
///    правую кисть на пистолетную рукоять, а левую на цевьё, с поворотом кисти из точек rightHandIK и leftHandIK;
///  * верх тела играет позы Invector на слое аниматора "Rifle", параметр Aiming переключает "держит" и "целится";
///  * при прицеливании персонаж поворачивается туда же, куда камера, а грудь наклоняется за камерой вверх и вниз;
///  * пуля - луч из центра экрана; если между дулом и целью что-то есть, попадает в это. Гранатомёт
///    (ShooterWeapon.Projectile) вместо пули пускает из дула снаряд дугой в ту же точку;
///  * камера при прицеливании подъезжает к плечу через CinemachineThirdPersonFollow, у стены за спиной тоже (TightCamera);
///  * стволов несколько (arsenal), в руках один: магазин, темп, урон, отдача и ход берутся у него (ShooterWeapon).
///    Какой ствол в руках, решает снаряжение (Gear.Dress, слот Weapon) или RaidDirector у рейдера (SetWeapon).
/// Ввод как у StarterAssetsInputs: действия Aim, Fire, Reload в StarterAssets.inputactions,
/// PlayerInput присылает их сообщениями OnAim, OnFire, OnReload и они ложатся в свойства AimInput, FireInput, ReloadInput.
/// Колесо мыши - действие Zoom, сообщение OnZoom.
/// У бота (botControlled) свойства ввода и AimTarget ставит ShooterBot, а пуля летит из глаз в AimTarget.
/// Компонент и все ссылки ставит Tools/Unity/SetupSurvivorShooter.cs, бота - Tools/Unity/SetupArenaBot.cs.
/// </summary>
// Update идёт после Update у ThirdPersonController: поворот к камере перекрывает его поворот по ходу движения.
// Поворот персонажа обязан быть в Update, а не в LateUpdate: ThirdPersonController в LateUpdate ставит поворот
// PlayerCameraRoot, и поворот персонажа после этого сбивает точку камеры (камера дёргается при ходьбе с прицелом)
[DefaultExecutionOrder(100)]
[RequireComponent(typeof(Animator), typeof(ThirdPersonController), typeof(StarterAssetsInputs))]
public class SurvivorShooter : MonoBehaviour
{
    static readonly int AimingId = Animator.StringToHash("Aiming");
    static readonly int ShootId = Animator.StringToHash("Shoot");
    static readonly int ReloadId = Animator.StringToHash("Reload");
    static readonly int ReloadSpeedId = Animator.StringToHash("ReloadSpeed");
    public const string ReloadClipName = "Reload_Rifle";
    public const float ReloadExitFraction = 0.92f;
    public const float ReloadExitBlend = 0.2f;
    static readonly int AimXId = Animator.StringToHash("AimX");
    static readonly int AimYId = Animator.StringToHash("AimY");
    // Ближе этого (по направлению прицела от ствола) точку прицела грудь не доворачивает: у стены доворот к ней
    // разворачивает корпус
    const float MinAimFixDistance = 1f;
    // Столько секунд после выстрела ствол сопровождает фактическую траекторию пули (включая небольшой разброс).
    const float ShotBarrelTrackTime = 0.09f;
    const float ShotTrackMaxAngle = 10f;
    const float FirePressBuffer = 0.18f;
    const float GoldenAngle = 2.399963f;
    bool fireInput;
    float firePressUntil = float.NegativeInfinity;

    /// <summary>Прицел зажат (ставит PlayerInput или ShooterBot)</summary>
    public bool AimInput { get; set; }
    /// <summary>Огонь зажат (ставит PlayerInput или ShooterBot)</summary>
    public bool FireInput
    {
        get => fireInput;
        set
        {
            if (value && !fireInput && !botControlled)
                firePressUntil = Time.time + FirePressBuffer;
            if (!value)
                continuingBurst = false;
            fireInput = value;
        }
    }
    /// <summary>Нажата перезарядка; Update сбрасывает, когда начнёт её</summary>
    public bool ReloadInput { get; set; }
    /// <summary>Куда целится бот (ставит ShooterBot)</summary>
    public Vector3 AimTarget { get; set; }

    [Header("Бот")]
    [Tooltip("Стрелком управляет ShooterBot: целится из глаз (PlayerCameraRoot) в AimTarget, а не из камеры " +
             "в центр экрана, камеру к плечу не двигает и ничего не рисует на экране")]
    [SerializeField] bool botControlled;

    [Header("Ствол")]
    [Tooltip("Ствол в руках с начала (бесплатный ScrapRifle). Магазин, темп, урон, отдача и ход — свойства ствола (ShooterWeapon)")]
    [SerializeField] ShooterWeapon weaponPrefab;
    [Tooltip("Все стволы, которые можно взять в руки (SetWeapon выбирает по имени префаба). " +
             "Каждый висит в правой кисти выключенным, в руках включён один")]
    [SerializeField] ShooterWeapon[] arsenal;
    [Tooltip("Положение ствола относительно кости правой кисти. Пистолетная рукоять и линия ствола у всех стволов " +
             "в префабе на одном месте, поэтому положение одно на всех")]
    [SerializeField] Vector3 weaponLocalPosition;
    [SerializeField] Vector3 weaponLocalEuler;
    [SerializeField] LayerMask hitLayers = ~0;

    [Header("Попадание")]
    [Tooltip("Глобальные настройки громкости и 3D-затухания попаданий (Assets/Settings/GameAudioSettings.asset)")]
    [SerializeField] GameAudioSettings audioSettings;
    [Tooltip("Эффект и звук попадания по материалу. Если строки нет, берётся группа материала, затем Default")]
    [SerializeField] SurfaceImpact[] impacts;
    [SerializeField] GameObject decalPrefab;
    [SerializeField] float impactLifetime = 2f;
    [SerializeField] float decalLifetime = 20f;

    [Header("Прицел (только игрок), в пикселях при высоте экрана 1080")]
    [Tooltip("От центра до начала штриха")]
    [SerializeField] float crosshairGap = 6f;
    [Tooltip("Длина штриха")]
    [SerializeField] float crosshairSize = 14f;
    [SerializeField] float crosshairThickness = 3f;

    [Header("Отметка попадания (только игрок)")]
    [Tooltip("Щелчок, когда пуля попала во врага")]
    [SerializeField] AudioClip hitMarkerClip;
    [Tooltip("Звук меткого выстрела")]
    [SerializeField] AudioClip headshotMarkerClip;
    [Tooltip("Звук при уничтожении цели")]
    [SerializeField] AudioClip killMarkerClip;
    [Range(0f, 1f)] [SerializeField] float markerVolume = 0.7f;
    [Tooltip("Сколько секунд видна отметка попадания")]
    [SerializeField] float markerTime = 0.25f;

    [Header("Отдача (на сколько за выстрел — свойство ствола)")]
    [Tooltip("Как быстро камера доходит до толчка отдачи (1/с): больше - резче")]
    [SerializeField] float recoilRise = 30f;
    [Tooltip("Как быстро камера возвращается назад после выстрелов (1/с)")]
    [SerializeField] float recoilReturn = 6f;
    [Tooltip("Как быстро корпус возвращается после выстрела (1/с)")]
    [SerializeField] float kickRecovery = 18f;
    [Tooltip("Разброс отдачи корпуса и амплитуда движений головы и рук при выстреле")]
    [Range(0f, 1f)] [SerializeField] float shotPoseVariation = 0.35f;

    [Header("Прицеливание")]
    [Tooltip("Насколько быстро поднимается винтовка и подъезжает камера (1/с)")]
    [SerializeField] float aimBlendSpeed = 8f;
    [Tooltip("Доля наклона к камере на кости Spine, остаток идёт на Chest")]
    [Range(0, 1)] [SerializeField] float spinePitchShare = 0.4f;
    [SerializeField] CinemachineThirdPersonFollow followCamera;
    [SerializeField] float aimCameraDistance = 1.8f;
    [Tooltip("Ближе этого колесо мыши обычную камеру не подводит, м. Держать больше расстояния при прицеливании")]
    [SerializeField] float minCameraDistance = 2f;
    [Tooltip("Дальше этого колесо мыши обычную камеру не отводит, м")]
    [SerializeField] float maxCameraDistance = 6f;
    [SerializeField] Vector3 aimShoulderOffset = new(0.6f, 0.05f, 0f);
    [Tooltip("CameraSide при прицеливании: 1 - камера целиком за правым плечом. " +
             "В PlayerFollowCamera стоит 0.6, и из ShoulderOffset.x работает только пятая часть")]
    [Range(0, 1)] [SerializeField] float aimCameraSide = 1f;

    Animator animator;
    int shotLayer;
    int rifleTorsoLayer;
    Transform hips;
    Transform leftThigh, leftShin, leftFoot, rightThigh, rightShin, rightFoot;
    float groundLoad;
    float heavyRunWeight;
    float flipCameraBlend;
    float flipTorsoBlend;
    readonly HeavyWeaponInertia carryInertia = new();
    ThirdPersonController controller;
    StarterAssetsInputs input;
    CharacterHealth health;
    WornGear wornGear;
    SurvivorAcrobatics acrobatics;
    SurvivorMedkit medkit;
    GrenadeThrower grenadeThrower;
    Quaternion chestLocalSpace = Quaternion.identity;
    Transform cam;
    Transform eye;
    ShooterWeapon weapon;
    ShooterWeapon[] weapons;
    Transform spine, chest, head, leftShoulder, leftUpperArm, leftLowerArm, leftHand, rightUpperArm, rightLowerArm, rightHand;
    Quaternion weaponLocalRotation;
    Collider[] ownColliders;

    float defaultMoveSpeed;
    float defaultJumpHeight;
    float defaultSprintSpeed;
    Vector3 defaultShoulderOffset;
    float defaultCameraSide;

    bool aiming;
    bool wasAiming;
    float aimYaw;
    float aimWeight;
    float cameraAimWeight;
    // Насколько камера за плечом по прицелу и броску гранаты; теснота за спиной добавляется в PlaceCameraShoulder
    float cameraShoulder;
    Vector2 aimMove;
    int ammo;
    double nextShotTime;
    bool continuingBurst;
    float reloadEndTime = -1f;
    bool reloadSoundNeedsPreparation;
    GearBonuses bonuses;
    float reloadClipUntilExit;
    // Накопленный вздрог в локальных осях персонажа (градусы).
    Vector3 kickEuler;
    DampedSpring headKick;
    // X и Y — довороты правого и левого локтя в градусах, Z — откат обеих кистей в сантиметрах.
    DampedSpring armKick;
    // Отдача камеры, градусы (x - вверх-вниз, y - вбок): куда она тянет и сколько уже приложено к камере.
    // Цель растёт с каждым выстрелом и гаснет к нулю, приложенное догоняет цель - камера плавно уходит и возвращается
    Vector2 recoilTarget;
    Vector2 recoilApplied;
    // Текущее нарастание разброса при непрерывной стрельбе, градусы.
    float spreadBloom;
    Vector3 lastShotEnd;
    float lastShotTime = float.NegativeInfinity;
    // Живой персонаж под прицелом игрока (null - никого): по нему красится прицел
    CharacterHealth aimedCharacter;
    ShooterHud hud;
    TightCamera tightCamera;
    CameraZoom cameraZoom;
    // Щелчки колеса за этот кадр: между кадрами действие Zoom само возвращается к нулю
    float zoomInput;
    AudioSource hitMarkerSource;

    public int Ammo => ammo;
    /// <summary>
    /// Запас патронов для перезарядки (рюкзак игрока на вылазке). null — запас бесконечный, как у ботов
    /// и в бою на арене
    /// </summary>
    public IAmmoReserve Reserve { get; set; }
    /// <summary>Вместимость магазина ствола в руках с учётом его бонуса.</summary>
    public int MagazineSize => bonuses.MagazineSize(weapon.MagazineSize);
    /// <summary>Ствол в руках</summary>
    public ShooterWeapon Weapon => weapon;
    public GearBonuses Bonuses
    {
        get => bonuses;
        set
        {
            reloadSoundNeedsPreparation |= bonuses.ReloadScale != value.ReloadScale;
            bonuses = value;
            // Изменение вместимости само по себе не должно добавлять патроны.
            ammo = Mathf.Min(ammo, MagazineSize);
            controller.JumpHeight = defaultJumpHeight * bonuses.JumpHeightScale;
        }
    }
    public bool Reloading => reloadEndTime >= 0f;
    public bool BotControlled => botControlled;
    internal bool Aiming => aiming;
    // SurvivorAcrobatics выполняется раньше SurvivorShooter (DefaultExecutionOrder -10 < 100),
    // поэтому в кадр нажатия ПКМ/ЛКМ смотрим ещё и на сырой ввод, не дожидаясь следующего Update.
    internal bool WantsCompactFlip => !Reloading && (aiming || AimInput || FireInput);
    internal float MoveSpeedScaleForAcrobatics => weapon.MoveSpeedScale * Bonuses.MoveSpeedScale;
    /// <summary>Точка у глаз персонажа: из неё целится бот</summary>
    public Vector3 EyePosition => eye.position;

    // Для ShooterHud
    internal float AimWeight => aimWeight;
    internal float CrosshairGapPixels(float heightScale)
    {
        float gap = crosshairGap * heightScale;
        if (weapon.PelletsPerShot == 1)
            return gap + spreadBloom * 12f * heightScale;
        float cone = Mathf.Min(Mathf.Max(weapon.SpreadAngle, weapon.MaxSpreadAngle),
            weapon.SpreadAngle + spreadBloom) * Mathf.Deg2Rad;
        float projection = Screen.height * 0.5f / Mathf.Tan(Camera.main.fieldOfView * 0.5f * Mathf.Deg2Rad);
        return Mathf.Max(gap, projection * Mathf.Tan(cone));
    }
    internal CharacterHealth AimedCharacter => aimedCharacter;
    internal float CrosshairSize => crosshairSize;
    internal float CrosshairThickness => crosshairThickness;
    internal float MarkerTime => markerTime;

    void Awake()
    {
        animator = GetComponent<Animator>();
        var reloadMotion = System.Array.Find(animator.runtimeAnimatorController.animationClips, clip => clip.name == ReloadClipName)
            ?? throw new System.InvalidOperationException($"{name}: в контроллере нет анимации {ReloadClipName}");
        reloadClipUntilExit = reloadMotion.length * ReloadExitFraction;
        shotLayer = animator.GetLayerIndex("Rifle Shot");
        rifleTorsoLayer = animator.GetLayerIndex("Rifle Torso");
        if (rifleTorsoLayer < 0)
            throw new System.InvalidOperationException($"{name}: в контроллере нет слоя Rifle Torso (Tools/Unity/SetupSideFlip.cs)");
        controller = GetComponent<ThirdPersonController>();
        input = GetComponent<StarterAssetsInputs>();
        health = GetComponent<CharacterHealth>();
        wornGear = GetComponent<WornGear>();
        acrobatics = GetComponent<SurvivorAcrobatics>();
        medkit = GetComponent<SurvivorMedkit>();
        grenadeThrower = GetComponent<GrenadeThrower>();
        hud = new ShooterHud(this, health);
        ownColliders = GetComponentsInChildren<Collider>(true);
        eye = controller.CinemachineCameraTarget.transform;

        head = animator.GetBoneTransform(HumanBodyBones.Head);
        hips = animator.GetBoneTransform(HumanBodyBones.Hips);
        leftThigh = animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
        leftShin = animator.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
        leftFoot = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
        rightThigh = animator.GetBoneTransform(HumanBodyBones.RightUpperLeg);
        rightShin = animator.GetBoneTransform(HumanBodyBones.RightLowerLeg);
        rightFoot = animator.GetBoneTransform(HumanBodyBones.RightFoot);
        spine = animator.GetBoneTransform(HumanBodyBones.Spine);
        chest = animator.GetBoneTransform(HumanBodyBones.Chest);
        chestLocalSpace = Quaternion.Inverse(chest.rotation) * transform.rotation;
        leftShoulder = animator.GetBoneTransform(HumanBodyBones.LeftShoulder);
        leftUpperArm = animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
        leftLowerArm = animator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
        leftHand = animator.GetBoneTransform(HumanBodyBones.LeftHand);

        rightUpperArm = animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
        rightLowerArm = animator.GetBoneTransform(HumanBodyBones.RightLowerArm);
        rightHand = animator.GetBoneTransform(HumanBodyBones.RightHand);
        weaponLocalRotation = Quaternion.Euler(weaponLocalEuler);
        // Все стволы сразу в кисти, выключенные: смена ствола только переключает их. Окно снаряжения
        // (OutfitPreview) переводит отрисовщики игрока на свой слой, пока открыто, и включает и выключает их же
        weapons = new ShooterWeapon[arsenal.Length];
        for (int i = 0; i < arsenal.Length; i++)
        {
            var w = Instantiate(arsenal[i], rightHand);
            w.name = arsenal[i].name;
            w.transform.SetLocalPositionAndRotation(weaponLocalPosition, weaponLocalRotation);
            w.gameObject.SetActive(false);
            if (botControlled)
                w.ConfigureBotAudio();
            weapons[i] = w;
        }

        defaultMoveSpeed = controller.MoveSpeed;
        defaultSprintSpeed = controller.SprintSpeed;
        defaultJumpHeight = controller.JumpHeight;
        SetWeapon(weaponPrefab.name, Color.white);

        if (botControlled)
            return;

        HudCanvas.Create("Damage Flash Canvas", HudCanvas.FlashOrder, this, DrawFlash);
        HudCanvas.Create("Shooter HUD Canvas", HudCanvas.ShooterOrder, this, DrawHud);

        // Хитмаркер — экранный 2D-сигнал игрока; отдельный источник изолирует его от 3D-спада и pitch ствола.
        var markerAudio = new GameObject("HitMarkerAudio");
        markerAudio.transform.SetParent(transform, false);
        hitMarkerSource = markerAudio.AddComponent<AudioSource>();
        hitMarkerSource.playOnAwake = false;
        hitMarkerSource.spatialBlend = 0f;
        hitMarkerSource.priority = 48;

        // У игрока камера обязательна: её ставит Tools/Unity/SetupSurvivorShooter.cs
        defaultShoulderOffset = followCamera.ShoulderOffset;
        defaultCameraSide = followCamera.CameraSide;
        tightCamera = new TightCamera(gameObject, followCamera, eye, hips, head);
        cameraZoom = new CameraZoom(followCamera.CameraDistance, minCameraDistance, maxCameraDistance);
    }

    void Start()
    {
        cam = Camera.main.transform;
    }

    void OnAim(InputValue value) => AimInput = value.isPressed;
    void OnFire(InputValue value) => FireInput = value.isPressed;
    void OnZoom(InputValue value) => zoomInput = value.Get<float>();

    void OnReload(InputValue value)
    {
        if (value.isPressed)
            ReloadInput = true;
    }

    void Update()
    {
        // Сбит с ног: компонент включён только ради HUD, кости ведёт рэгдолл, а потом подъём
        if (health.KnockedDown)
        {
            firePressUntil = float.NegativeInfinity;
            continuingBurst = false;
            if (Reloading)
                EndReload();
            else
                weapon.StopReloadSound();
            flipTorsoBlend = 0f;
            flipCameraBlend = 0f;
            animator.SetLayerWeight(rifleTorsoLayer, 1f);
            return;
        }
        bool fireBlocked = LoopGui.ModalOpen || Time.timeScale == 0f;
        if (fireBlocked)
            firePressUntil = float.NegativeInfinity;
        bool fireHeld = FireInput;
        spreadBloom = Mathf.Max(0f, spreadBloom - weapon.SpreadRecovery * Time.deltaTime);

        bool medkitActive = medkit != null && medkit.IsUsing;
        bool grenadeActive = grenadeThrower != null && grenadeThrower.IsActive;
        if ((medkitActive || grenadeActive) && Reloading)
            EndReload();

        if (Reloading && Time.time >= reloadEndTime)
        {
            EndReload();
            int need = MagazineSize - ammo;
            ammo += Reserve == null ? need : Reserve.TakeAmmo(need);
        }
        if (ReloadInput)
        {
            ReloadInput = false;
            if (!medkitActive && !grenadeActive && !Reloading && ammo < MagazineSize && HasReserve)
                StartReload();
        }

        bool flipping = acrobatics != null && acrobatics.IsFlipping;
        // В перевёрнутой фазе переднего/заднего сальто (~36..280°) временно убираем наводку ствола и стрельбу,
        // чтобы персонаж не стрелял сквозь собственные ноги; на наземном толчке и посадке огонь работает сразу.
        bool verticalFlipInverted = flipping && (acrobatics.IsBackFlip || acrobatics.IsFrontFlip)
            && acrobatics.IsAirborneFlip && acrobatics.FlipProgress > 0.16f && acrobatics.FlipProgress < 0.80f;
        bool medkitHolstered = medkit != null && medkit.HolsterBlend > 0.20f;
        bool grenadeHolstered = grenadeThrower != null && grenadeThrower.HolsterBlend > 0.20f;
        bool wantsShot = !medkitActive && !medkitHolstered && !grenadeActive && !grenadeHolstered &&
                         (weapon.SemiAutomatic && !botControlled ? Time.time <= firePressUntil : fireHeld);
        aiming = !medkitActive && !medkitHolstered && !grenadeActive && !grenadeHolstered &&
                 (AimInput || fireHeld || wantsShot) && !Reloading;
        float aimTarget = aiming && !verticalFlipInverted ? 1f : 0f;
        float aimSpeed = verticalFlipInverted ? aimBlendSpeed * 2.5f : (fireHeld || wantsShot ? aimBlendSpeed * 2f : aimBlendSpeed);
        if (aiming && !verticalFlipInverted)
            aimSpeed *= Bonuses.AimSpeedScale;
        aimWeight = Mathf.MoveTowards(aimWeight, aimTarget, aimSpeed * Time.deltaTime);

        float moveScale = Bonuses.MoveSpeedScale * (medkit != null ? medkit.MoveSpeedScale : 1f) *
                          (grenadeThrower != null ? grenadeThrower.MoveSpeedScale : 1f);
        controller.MoveSpeed = (aiming ? weapon.AimMoveSpeed : defaultMoveSpeed * weapon.MoveSpeedScale) * moveScale;
        controller.SprintSpeed = defaultSprintSpeed * weapon.MoveSpeedScale * moveScale;

        // Персонаж смотрит туда же, куда целится (игрок - куда камера). ThirdPersonController выше в этом кадре
        // повернул его по ходу движения, поэтому угол хранится здесь, догоняет прицел и ставится целиком,
        // перекрывая тот поворот
        if (aiming)
        {
            if (!wasAiming)
                aimYaw = transform.eulerAngles.y;
            var flat = AimDirection();
            flat.y = 0f;
            float lookYaw = flat.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(flat).eulerAngles.y : aimYaw;
            aimYaw = Mathf.LerpAngle(aimYaw, lookYaw, 1f - Mathf.Exp(-25f * Time.deltaTime));
            transform.rotation = Quaternion.Euler(0f, aimYaw, 0f);
        }
        wasAiming = aiming;

        bool strafePose = aiming || grenadeActive;
        aimMove = Vector2.MoveTowards(aimMove, strafePose ? MoveInFacing() : Vector2.zero, 6f * Time.deltaTime);
        animator.SetBool(AimingId, strafePose && !verticalFlipInverted);
        animator.SetFloat(AimXId, aimMove.x);
        animator.SetFloat(AimYId, aimMove.y);

        FireWhenReady(wantsShot && !fireBlocked && !verticalFlipInverted);

        if (!botControlled)
        {
            ApplyCameraRecoil();
            aimedCharacter = null;
            if (aiming && !verticalFlipInverted && Raycast(cam.position, cam.forward, weapon.Range, out var aimed, true))
            {
                var character = aimed.collider.GetComponentInParent<CharacterHealth>();
                if (character != null && !character.IsDead)
                    aimedCharacter = character;
            }
        }

        flipCameraBlend = Mathf.MoveTowards(flipCameraBlend, flipping ? 1f : 0f, 10f * Time.deltaTime);
        flipTorsoBlend = Mathf.MoveTowards(flipTorsoBlend, flipping ? 1f : 0f, (flipping ? 35f : 9f) * Time.deltaTime);
        // На старте сальто быстро отпускаем слой Rifle Torso (Body+Head), чтобы позвоночник, грудь и голова
        // сразу сжимались в присед отталкивания, а затем отрабатывали скрутку; руки и хват остаются на слое Rifle.
        animator.SetLayerWeight(rifleTorsoLayer, Reloading ? 1f : Mathf.Lerp(1f, Mathf.Lerp(0f, 0.35f, aimWeight), flipTorsoBlend));
        if (!botControlled)
        {
            float camGoal = (aiming || (!medkitActive && grenadeActive && AimInput)) && !verticalFlipInverted ? 1f : 0f;
            cameraAimWeight = Mathf.MoveTowards(cameraAimWeight, camGoal, aimSpeed * Time.deltaTime);
            float cameraAim = Mathf.Max(cameraAimWeight, grenadeThrower != null ? grenadeThrower.AimCameraBlend : 0f);
            // В прицеле расстояние своё: колесо сдвинуло бы обычную камеру незаметно, и она вернулась бы не туда, откуда ушла.
            // При открытом рюкзаке колесо листает его страницы (RaidDirector)
            if (zoomInput != 0f && cameraAim == 0f && !(RaidDirector.Current && RaidDirector.Current.InventoryOpen))
                cameraZoom.Scroll(zoomInput);
            cameraZoom.Update();
            float targetDistance = Mathf.Lerp(cameraZoom.Distance, aimCameraDistance, cameraAim);
            if (flipCameraBlend > 0f)
            {
                float flipDistance = Mathf.Max(targetDistance, Mathf.Lerp(aimCameraDistance, cameraZoom.Distance, 0.78f));
                targetDistance = Mathf.Lerp(targetDistance, flipDistance, flipCameraBlend);
            }
            followCamera.CameraDistance = targetDistance;
            cameraShoulder = cameraAim;
        }
    }

    // Камера сдвигается на разницу между тем, куда тянет отдача, и тем, что уже приложено.
    // Мышь игрока при этом работает как обычно: отдача только добавляется к ней
    void ApplyCameraRecoil()
    {
        float dt = Time.deltaTime;
        recoilTarget *= Mathf.Exp(-recoilReturn * Bonuses.RecoilRecoveryScale * dt);
        var next = Vector2.Lerp(recoilApplied, recoilTarget, 1f - Mathf.Exp(-recoilRise * dt));
        var delta = next - recoilApplied;
        controller.AddCameraRotation(delta.x, delta.y);
        recoilApplied = next;
    }

    // Ввод движения относительно того, куда смотрит персонаж: x - вбок, y - вперёд (для смеси Aim Strafe).
    // ThirdPersonController понимает input.move относительно камеры. У игрока с прицелом персонаж смотрит
    // туда же, куда камера, и это одно и то же; у бота - нет
    Vector2 MoveInFacing()
    {
        var world = Quaternion.Euler(0f, cam.eulerAngles.y, 0f) * new Vector3(input.move.x, 0f, input.move.y);
        var local = Quaternion.Inverse(transform.rotation) * world;
        return new Vector2(local.x, local.z);
    }

    // Откуда целится: игрок - из камеры в центр экрана, бот - из глаз в AimTarget
    Vector3 AimOrigin() => botControlled ? eye.position : cam.position;

    Vector3 AimDirection() => botControlled ? (AimTarget - eye.position).normalized : cam.forward;

    Quaternion ResolveFlipRoll(bool flipping)
    {
        if (acrobatics == null)
            return Quaternion.identity;
        var current = animator.GetCurrentAnimatorStateInfo(0);
        int activeHash = current.shortNameHash;
        bool inFlipState = SurvivorAcrobatics.IsFlipAnimatorState(activeHash);
        if (!inFlipState && animator.IsInTransition(0))
        {
            var next = animator.GetNextAnimatorStateInfo(0);
            activeHash = next.shortNameHash;
            inFlipState = SurvivorAcrobatics.IsFlipAnimatorState(activeHash);
        }
        if (!flipping && !inFlipState)
            return Quaternion.identity;

        // Для бокового сальто считываем крен вокруг forward, для переднего/заднего — тангаж вокруг right,
        // а для скрутки 360° (FrontFlipTwist) отслеживаем полную 3D-ориентацию таза, чтобы ствол и кисти следовали за винтом.
        bool isBack = acrobatics.IsBackFlip || activeHash == SurvivorAcrobatics.BackFlipId;
        bool isFront = acrobatics.IsFrontFlip || SurvivorAcrobatics.IsFrontFlipAnimatorState(activeHash);
        bool isTwist = acrobatics.IsTwistingFlip || activeHash == SurvivorAcrobatics.FrontFlipTwistId;
        if (isTwist)
        {
            Vector3 up = chest.position - hips.position;
            Vector3 right = rightThigh.position - leftThigh.position;
            Vector3 forward = Vector3.Cross(right, up);
            if (up.sqrMagnitude > 1e-4f && forward.sqrMagnitude > 1e-4f)
            {
                Quaternion torsoWorld = Quaternion.LookRotation(forward.normalized, up.normalized);
                return torsoWorld * Quaternion.Inverse(transform.rotation);
            }
            if (!flipping)
                return Quaternion.identity;
            return Quaternion.AngleAxis(acrobatics.FlipPitchDegrees, transform.right);
        }

        Vector3 axis = (isBack || isFront) ? transform.right : transform.forward;
        Vector3 torsoUp = Vector3.ProjectOnPlane(chest.position - hips.position, axis);
        if (torsoUp.sqrMagnitude < 1e-4f)
        {
            if (!flipping)
                return Quaternion.identity;
            float fallback = (isBack || isFront) ? acrobatics.FlipPitchDegrees : acrobatics.FlipRollDegrees;
            return Quaternion.AngleAxis(fallback, axis);
        }
        float angle = Vector3.SignedAngle(transform.up, torsoUp, axis);
        return Quaternion.AngleAxis(angle, axis);
    }

    void PlaceAtHip(Vector3 look, Vector3 aimGoal, float kickRoll, float inertiaRotationScale, Quaternion flipRoll)
    {
        // Запястье следует за тазом при шаге. Обе кисти догоняют рукояти после постановки ствола.
        Vector3 wristOffset = new Vector3(0.225f, 0.155f, 0.10f);
        wristOffset.z += 0.055f * heavyRunWeight;
        Vector3 flipUp = flipRoll * transform.up;
        Vector3 wrist = hips.position + flipRoll * transform.TransformVector(wristOffset);
        Vector3 carry = flipRoll * transform.TransformDirection(new Vector3(-0.22f, -0.1f, 1f)).normalized;
        var root = weapon.transform;
        var muzzle = weapon.Muzzle;
        var localBarrel = Quaternion.Inverse(root.rotation) * muzzle.rotation;
        Vector3 wristToMuzzle = Quaternion.Inverse(muzzle.rotation) * (muzzle.position - weapon.RightHandGrip.position);
        Vector3 direction = Vector3.Slerp(carry, look, aimWeight);
        var facing = Quaternion.LookRotation(direction, flipUp);
        if (aimWeight > 0f)
        {
            for (int pass = 0; pass < 2; pass++)
            {
                var toTarget = aimGoal - (wrist + facing * wristToMuzzle);
                Vector3 aimedDir = Vector3.Dot(toTarget, look) > 0.25f ? toTarget.normalized : look;
                facing = Quaternion.LookRotation(Vector3.Slerp(carry, aimedDir, aimWeight), flipUp);
            }
        }
        carryInertia.Apply(transform, aimWeight, Time.deltaTime, ref wrist, ref facing, inertiaRotationScale);
        // По оси ствола допустимо только продольное скручивание (roll), чтобы отдача не задирала ствол над линией пули.
        root.rotation = facing * Quaternion.AngleAxis(kickRoll, Vector3.forward) * Quaternion.Inverse(localBarrel);
        root.position += wrist - weapon.RightHandGrip.position;
    }

    void ApplyLoadedStep()
    {
        // Стопы сохраняют траектории клипа. Проседает только таз, а колени принимают вес.
        leftFoot.GetPositionAndRotation(out var leftPosition, out var leftRotation);
        rightFoot.GetPositionAndRotation(out var rightPosition, out var rightRotation);
        float moving = Mathf.Clamp01(input.move.magnitude);
        float support = Mathf.Clamp(Vector3.Dot(leftPosition - rightPosition, transform.up) / 0.09f, -1f, 1f);
        // Когда переносимая стопа опускается рядом с опорной, вес переходит на обе ноги.
        float compression = 0.018f + 0.021f * moving * (1f - Mathf.Abs(support));
        hips.position += groundLoad * (transform.right * (0.019f * moving * support) - transform.up * compression);
        TwoBoneIK.Solve(leftThigh, leftShin, leftFoot, leftPosition, 1f);
        TwoBoneIK.Solve(rightThigh, rightShin, rightFoot, rightPosition, 1f);
        leftFoot.rotation = leftRotation;
        rightFoot.rotation = rightRotation;
    }

    void OnEnable()
    {
        reloadSoundNeedsPreparation = true;
        controller.ExternalSprintBlocker = ShouldBlockSprint;
        if (botControlled)
            return;
        controller.CameraRotated += PlaceCameraShoulder;
        CinemachineCore.CameraUpdatedEvent.AddListener(OnCameraUpdated);
    }

    void OnDisable()
    {
        if (controller.ExternalSprintBlocker == ShouldBlockSprint)
            controller.ExternalSprintBlocker = null;
        continuingBurst = false;
        flipTorsoBlend = 0f;
        animator.SetLayerWeight(rifleTorsoLayer, 1f);
        weapon.StopReloadSound();
        ResetWeaponMotion();
        if (botControlled)
            return;
        controller.CameraRotated -= PlaceCameraShoulder;
        CinemachineCore.CameraUpdatedEvent.RemoveListener(OnCameraUpdated);
        tightCamera.ShowBody();
    }

    // У стены за спиной камера встаёт за то же плечо, что и при прицеливании, но расстояние решает стена.
    // Считается после поворота камеры в этом кадре: в Update поворот ещё прошлый, и при развороте у стены
    // камера на кадр вставала бы не туда
    void PlaceCameraShoulder()
    {
        float shoulder = Mathf.Max(cameraShoulder, tightCamera.ShoulderBlend());
        followCamera.ShoulderOffset = Vector3.Lerp(defaultShoulderOffset, aimShoulderOffset, shoulder);
        followCamera.CameraSide = Mathf.Lerp(defaultCameraSide, aimCameraSide, shoulder);
    }

    void OnCameraUpdated(CinemachineBrain brain) => tightCamera.UpdateBody(brain.transform.position);

    bool ShouldBlockSprint() => aiming || ((AimInput || FireInput) && !Reloading) || (grenadeThrower != null && grenadeThrower.IsHolding);

    void ResetWeaponMotion()
    {
        carryInertia.Reset();
        kickEuler = Vector3.zero;
        headKick = armKick = default;
        spreadBloom = 0f;
        firePressUntil = float.NegativeInfinity;
        lastShotTime = float.NegativeInfinity;
    }

    Vector3 ResolveAimGoal(Vector3 look, out float shotTrack)
    {
        Vector3 basePoint = AimPoint();
        shotTrack = Mathf.Clamp01(1f - (Time.time - lastShotTime) / ShotBarrelTrackTime);
        if (shotTrack <= 0f)
            return basePoint;

        Vector3 fromMuzzle = lastShotEnd - weapon.Muzzle.position;
        if (Vector3.Dot(fromMuzzle, look) <= 0.25f || Vector3.Angle(fromMuzzle, look) > ShotTrackMaxAngle)
        {
            shotTrack = 0f;
            return basePoint;
        }
        return Vector3.Lerp(basePoint, lastShotEnd, shotTrack * shotTrack);
    }

    void AlignBarrelAroundGrip(Vector3 aimGoal, Vector3 look, float rollDeg, float weight)
    {
        var root = weapon.transform;
        var muzzle = weapon.Muzzle;
        Vector3 grip = weapon.RightHandGrip.position;
        for (int pass = 0; pass < 2; pass++)
        {
            Vector3 toGoal = aimGoal - muzzle.position;
            if (Vector3.Dot(toGoal, look) <= 0.25f)
                toGoal = look;
            Quaternion fix = Quaternion.FromToRotation(muzzle.forward, toGoal);
            root.rotation = Quaternion.Slerp(Quaternion.identity, fix, weight) * root.rotation;
            root.position += grip - weapon.RightHandGrip.position;
        }
        if (rollDeg != 0f)
        {
            root.rotation = Quaternion.AngleAxis(rollDeg, muzzle.forward) * root.rotation;
            root.position += grip - weapon.RightHandGrip.position;
        }
    }

    void LateUpdate()
    {
        if (health.KnockedDown)
        {
            ResetWeaponMotion();
            return;
        }
        if (reloadSoundNeedsPreparation && !Reloading)
            reloadSoundNeedsPreparation = !weapon.PrepareReloadSound(ReloadDuration);

        // Винтовку держит кисть из анимации: её положение задаёт, куда смотрит ствол. Прошлый кадр сдвинул
        // кисть на рукоять (ниже), поэтому винтовку снова ставим по кисти из анимации этого кадра
        float bareAim = wornGear != null && wornGear.RightShoulderCovered ? 0f : aimWeight;
        var mountPosition = weaponLocalPosition + weaponLocalRotation * (weapon.BareShoulderOffset * bareAim);
        weapon.transform.SetLocalPositionAndRotation(mountPosition, weaponLocalRotation);
        var look = AimDirection();

        bool flipping = acrobatics != null && acrobatics.IsFlipping;
        Quaternion flipRoll = ResolveFlipRoll(flipping);

        float medkitArmBlend = medkit != null ? medkit.ArmBlend : 0f;
        float medkitHolsterBlend = medkit != null ? medkit.HolsterBlend : 0f;
        float grenadeArmBlend = grenadeThrower != null ? grenadeThrower.ArmBlend : 0f;
        float grenadeHolsterBlend = grenadeThrower != null ? grenadeThrower.HolsterBlend : 0f;
        float actionArmBlend = Mathf.Max(medkitArmBlend, grenadeArmBlend);
        float actionHolsterBlend = Mathf.Max(medkitHolsterBlend, grenadeHolsterBlend);
        var rightClipRot = rightHand.rotation;
        var leftClipRot = leftHand.rotation;

        bool heavyRun = !flipping && weapon.HipCarry && controller.IsSprinting && input.move.sqrMagnitude > 0.01f;
        heavyRunWeight = Mathf.MoveTowards(heavyRunWeight, heavyRun ? 1f : 0f, 6f * Time.deltaTime);
        groundLoad = Mathf.MoveTowards(groundLoad, !flipping && weapon.HipCarry && controller.Grounded && actionHolsterBlend < 0.5f ? 1f : 0f, 9f * Time.deltaTime);
        if (groundLoad > 0f)
            ApplyLoadedStep();

        float hipCounterWeight = weapon.HipCarry ? (1f - flipTorsoBlend) * (1f - actionArmBlend) : 0f;
        if (hipCounterWeight > 0.001f)
        {
            // Корпус служит противовесом стволу (во время сальто плавно отпускается, не сковывая присед и прогиб).
            var axis = flipRoll * transform.right;
            spine.rotation = Quaternion.AngleAxis((-9f - 4f * aimWeight) * hipCounterWeight, axis) * spine.rotation;
            chest.rotation = Quaternion.AngleAxis(-4f * hipCounterWeight, axis) * chest.rotation;
            head.rotation = Quaternion.AngleAxis(10f * hipCounterWeight, axis) * head.rotation;
        }

        float shotTrack = 0f;
        Vector3 aimGoal = aimWeight > 0f ? ResolveAimGoal(look, out shotTrack) : AimPoint();

        if (aimWeight > 0f)
        {
            // При переднем/заднем сальто корпус уходит вниз головой: ослабляем доворот груди вперёд,
            // пока торс перевёрнут, чтобы поясница не выворачивалась на 180° (ствол доводит AlignBarrelAroundGrip).
            float chestFixWeight = aimWeight;
            if (flipping && (acrobatics.IsBackFlip || acrobatics.IsFrontFlip))
            {
                float upright = Mathf.Clamp01(Vector3.Dot((chest.position - hips.position).normalized, transform.up));
                chestFixWeight *= upright;
            }
            // Наклон корпуса вверх и вниз за камерой. Позы Invector держат ствол горизонтально
            float pitch = -Mathf.Asin(Mathf.Clamp(look.y, -1f, 1f)) * Mathf.Rad2Deg * chestFixWeight;
            var axis = transform.right;
            spine.rotation = Quaternion.AngleAxis(pitch * spinePitchShare, axis) * spine.rotation;
            chest.rotation = Quaternion.AngleAxis(pitch * (1f - spinePitchShare), axis) * chest.rotation;

            // Довернуть грудь в два прохода (учёт смещения дула на длинном стволе).
            if (!weapon.HipCarry && chestFixWeight > 0f)
            {
                var muzzle = weapon.Muzzle;
                for (int pass = 0; pass < 2; pass++)
                {
                    var toTarget = aimGoal - muzzle.position;
                    if (Vector3.Dot(toTarget, look) < MinAimFixDistance)
                        toTarget = look;
                    var fix = Quaternion.FromToRotation(muzzle.forward, toTarget);
                    chest.rotation = Quaternion.Slerp(Quaternion.identity, fix, chestFixWeight) * chest.rotation;
                }
            }
        }

        // Отдача груди и головы остаётся живой, а ствол перед IK доворачивается на цель: линия ствола и следа совпадают.
        kickEuler *= Mathf.Exp(-kickRecovery * Bonuses.RecoilRecoveryScale * Time.deltaTime);
        if (kickEuler.sqrMagnitude > 0.0001f)
        {
            var chestKick = Quaternion.Euler(kickEuler.x * 0.6f, kickEuler.y * 0.6f, 0f);
            var facing = transform.rotation;
            chest.rotation = facing * chestKick * Quaternion.Inverse(facing) * chest.rotation;
        }

        // Голова чуть запаздывает за руками. Поворот накладывается поверх уже выставленной позы корпуса.
        headKick.Advance(Time.deltaTime, 10f, 15f);
        armKick.Advance(Time.deltaTime, 14f, 23f);
        if (headKick.Offset != Vector3.zero)
        {
            var facing = transform.rotation;
            head.rotation = facing * Quaternion.Euler(headKick.Offset) * Quaternion.Inverse(facing) * head.rotation;
        }

        // Позы Invector сделаны под другую винтовку и другие руки: кисть из анимации не обхватывает рукоять.
        // Винтовка уже стоит где надо, кисть переносится на рукоять (точка rightHandIK), а винтовка остаётся на месте
        if (weapon.HipCarry)
            PlaceAtHip(look, aimGoal, kickEuler.z, 1f - shotTrack, flipRoll);
        else if (aimWeight > 0f)
            AlignBarrelAroundGrip(aimGoal, look, kickEuler.z, aimWeight);
        // Пружина рук управляет подъёмом и продольным откатом модели перед постановкой кистей через IK.
        float kick = armKick.Offset.z;
        if (kick != 0f)
        {
            if (weapon.BarrelKickPitch != 0f)
                weapon.transform.RotateAround(weapon.RightHandGrip.position, flipRoll * transform.right, -weapon.BarrelKickPitch * kick);
            weapon.transform.position -= weapon.Muzzle.forward * (weapon.BarrelKickTravel * kick);
        }
        weapon.transform.GetPositionAndRotation(out var handWeaponPos, out var handWeaponRot);
        if (actionHolsterBlend > 0.001f)
            SlingWeaponOnBack(handWeaponPos, handWeaponRot, actionHolsterBlend);

        weapon.transform.GetPositionAndRotation(out var weaponPosition, out var weaponRotation);
        float ikBlend = 1f - actionArmBlend;
        if (ikBlend > 0.001f)
        {
            TwoBoneIK.Solve(rightUpperArm, rightLowerArm, rightHand, weapon.RightHandGrip.position, ikBlend);
            var rightGripRotation = weapon.RightHandGrip.rotation;
            SwivelElbow(rightUpperArm, rightHand, (weapon.BareShoulderElbowAngle * bareAim + armKick.Offset.x) * ikBlend);
            rightHand.rotation = Quaternion.Slerp(rightClipRot, rightGripRotation, ikBlend);
        }
        weapon.transform.SetPositionAndRotation(weaponPosition, weaponRotation);

        // Во время перезарядки, аптечки или броска гранаты левая рука работает по анимации клипа
        float gripWeight = (Reloading ? 0f : 1f) * ikBlend;
        if (gripWeight > 0.001f)
        {
            if (weapon.MaxSupportShoulderAngle > 0f)
                ReachWithShoulder(weapon.LeftHandGrip.position, weapon.MaxSupportShoulderAngle * gripWeight);
            TwoBoneIK.Solve(leftUpperArm, leftLowerArm, leftHand, weapon.LeftHandGrip.position, gripWeight);
            if (weapon.HipCarry)
                GuideCarryElbow(flipRoll);
            SwivelElbow(leftUpperArm, leftHand, armKick.Offset.y * gripWeight);
            // Поворот кисти из анимации подходит под цевьё Invector, а не под эту винтовку.
            // Точка leftHandIK хранит и поворот кисти: ладонь снизу, пальцы обхватывают цевьё
            leftHand.rotation = Quaternion.Slerp(leftClipRot, weapon.LeftHandGrip.rotation, gripWeight);
        }
        weapon.PlayPendingShotVisuals();
    }

    // Плавно убирает активное оружие за спину по диагонали при использовании аптечки
    void SlingWeaponOnBack(Vector3 handPos, Quaternion handRot, float blend)
    {
        Quaternion torsoRot = chest.rotation * chestLocalSpace;
        Vector3 torsoFwd = torsoRot * Vector3.forward;
        Vector3 torsoUp = torsoRot * Vector3.up;
        Vector3 torsoRight = torsoRot * Vector3.right;

        Vector3 slingBarrel = (-torsoRight * 0.62f + torsoUp * 0.76f - torsoFwd * 0.14f).normalized;
        Quaternion localBarrel = Quaternion.Inverse(handRot) * weapon.Muzzle.rotation;
        Quaternion slingRot = Quaternion.LookRotation(slingBarrel, -torsoFwd) * Quaternion.Inverse(localBarrel);

        Vector3 worldMid = Vector3.Lerp(weapon.RightHandGrip.position, weapon.Muzzle.position, 0.28f);
        Vector3 localMidOffset = Quaternion.Inverse(handRot) * (worldMid - handPos);
        Vector3 backAnchor = chest.position - torsoFwd * 0.165f + torsoUp * 0.05f + torsoRight * 0.01f;
        Vector3 slingPos = backAnchor - slingRot * localMidOffset;

        // Обводим оружие сбоку вокруг правого плеча по дуге, чтобы ствол не прорезал грудь и шею на полпути
        Vector3 sideSwing = (torsoRight * 0.28f - torsoFwd * 0.04f) * Mathf.Sin(blend * Mathf.PI);
        weapon.transform.SetPositionAndRotation(
            Vector3.Lerp(handPos, slingPos, blend) + sideSwing,
            Quaternion.Slerp(handRot, slingRot, blend));
    }

    // Доворот вокруг линии плечо–запястье меняет плоскость сгиба, сохраняя кисть на рукояти.
    static void SwivelElbow(Transform upperArm, Transform hand, float angle)
    {
        if (angle != 0f)
            upperArm.rotation = Quaternion.AngleAxis(angle, hand.position - upperArm.position) * upperArm.rotation;
    }

    void GuideCarryElbow(Quaternion flipRoll)
    {
        // В стойке и на ходу удерживаем локоть снаружи корпуса,
        // поворачивая плечо вокруг линии до уже поставленной на рукоять кисти.
        Vector3 axis = (leftHand.position - leftUpperArm.position).normalized;
        Vector3 elbow = Vector3.ProjectOnPlane(leftLowerArm.position - leftUpperArm.position, axis);
        float drop = Mathf.Lerp(1f, 0.55f, heavyRunWeight);
        Vector3 outward = Vector3.ProjectOnPlane(flipRoll * (-transform.right + 0.45f * transform.forward - drop * transform.up), axis);
        float angle = Vector3.SignedAngle(elbow, outward, axis);
        leftUpperArm.rotation = Quaternion.AngleAxis(angle * Mathf.Max(1f - aimWeight, heavyRunWeight), axis) * leftUpperArm.rotation;
    }

    void ReachWithShoulder(Vector3 grip, float maxAngle)
    {
        // Оставляем небольшой сгиб локтя. Длины берём из текущей позы Humanoid.
        float reach = Vector3.Distance(leftUpperArm.position, leftLowerArm.position)
                    + Vector3.Distance(leftLowerArm.position, leftHand.position) - 0.006f;
        if ((grip - leftUpperArm.position).sqrMagnitude <= reach * reach)
            return;

        var clavicle = leftUpperArm.position - leftShoulder.position;
        var toGrip = grip - leftShoulder.position;
        // Угол между ключицей и направлением на рукоять, при котором рука уже достаёт.
        float cosine = (clavicle.sqrMagnitude + toGrip.sqrMagnitude - reach * reach)
                     / (2f * clavicle.magnitude * toGrip.magnitude);
        float targetAngle = Mathf.Acos(Mathf.Clamp(cosine, -1f, 1f)) * Mathf.Rad2Deg;
        float turn = Mathf.Clamp(Vector3.Angle(clavicle, toGrip) - targetAngle, 0f, maxAngle);
        var rotation = Quaternion.FromToRotation(clavicle, toGrip);
        leftShoulder.rotation = Quaternion.RotateTowards(Quaternion.identity, rotation, turn) * leftShoulder.rotation;
    }

    /// <summary>Параметры оружия из арсенала без переключения ствола или перезарядки.</summary>
    public ShooterWeapon WeaponFor(string model)
    {
        foreach (var candidate in weapons)
            if (candidate.name == model)
                return candidate;
        throw new System.ArgumentException($"{name}: нет ствола {model} в arsenal (Tools/Unity/SetupNomadCarbine.cs)");
    }

    /// <summary>
    /// Взять в руки ствол с этим именем префаба из arsenal (имя ствола в снаряжении — Gear.Model) в цвете качества.
    /// Магазин нового ствола полный, перезарядка прервана
    /// </summary>
    public void SetWeapon(string model, Color qualityColor)
    {
        var next = WeaponFor(model);
        if (weapon != null && weapon != next)
            weapon.gameObject.SetActive(false);
        if (weapon != next)
            ResetWeaponMotion();
        weapon = next;
        weapon.gameObject.SetActive(true);
        weapon.Paint(qualityColor);
        Refill();
        reloadSoundNeedsPreparation = true;
    }

    /// <summary>Полный магазин, перезарядка прервана (возрождение)</summary>
    public void Refill()
    {
        ammo = MagazineSize;
        EndReload();
    }

    /// <summary>Сколько патронов в магазине сейчас (первый магазин вылазки берётся из рюкзака)</summary>
    public void SetLoaded(int count)
    {
        ammo = Mathf.Clamp(count, 0, MagazineSize);
        EndReload();
    }

    void EndReload()
    {
        continuingBurst = false;
        reloadEndTime = -1f;
        weapon.StopReloadSound();
    }

    bool HasReserve => Reserve == null || Reserve.Reserve > 0;
    float ReloadDuration => weapon.ReloadTime * bonuses.ReloadScale;

    void FireWhenReady(bool wantsShot)
    {
        // Первый выстрел ждёт, пока ствол полностью дойдёт до плеча.
        if (!wantsShot || aimWeight < 0.99f || Reloading)
        {
            continuingBurst = false;
            return;
        }

        double now = Time.timeAsDouble;
        if (now < nextShotTime)
            return;

        firePressUntil = float.NegativeInfinity;
        double interval = weapon.FireInterval * Bonuses.ShotIntervalScale;
        bool automaticShot = ammo > 0 && !weapon.SemiAutomatic;
        double scheduled = nextShotTime + interval;
        // Сохраняем долю кадра только внутри непрерывной очереди. После длинного кадра очередь не догоняем.
        nextShotTime = continuingBurst && automaticShot && scheduled > now ? scheduled : now + interval;
        continuingBurst = automaticShot;

        if (ammo > 0)
            Shoot();
        else
        {
            weapon.PlayEmpty();
            if (HasReserve)
                StartReload();
        }
    }

    void StartReload()
    {
        continuingBurst = false;
        firePressUntil = float.NegativeInfinity;
        float duration = ReloadDuration;
        reloadEndTime = Time.time + duration;
        // Переход к хвату занимает фиксированное время в Animator Controller.
        animator.SetFloat(ReloadSpeedId, reloadClipUntilExit / Mathf.Max(0.01f, duration - ReloadExitBlend));
        animator.SetTrigger(ReloadId);
        weapon.PlayReload(duration);
    }

    // Точка под прицелом: куда попадает луч прицела, а если никуда - точка на дальности ствола
    Vector3 AimPoint()
    {
        var origin = AimOrigin();
        var direction = AimDirection();
        return Raycast(origin, direction, weapon.Range, out var hit) ? hit.point : origin + direction * weapon.Range;
    }

    void Shoot()
    {
        ammo--;
        Noise.Make(transform.position, Noise.ShotRadius * Bonuses.ShotNoiseScale, health);
        animator.SetTrigger(ShootId);
        weapon.PlayShot();
        float impulse = Random.value;
        animator.SetLayerWeight(shotLayer, Mathf.Lerp(1f - shotPoseVariation, 1f, impulse));
        float strength = Mathf.Lerp(1f - shotPoseVariation, 1f + shotPoseVariation, impulse);
        Vector2 tilt = Random.insideUnitCircle * shotPoseVariation;
        float recoilScale = Bonuses.RecoilScale;
        kickEuler += weapon.KickAngle * recoilScale * new Vector3(-strength, tilt.x, tilt.y);
        recoilTarget += recoilScale * new Vector2(-weapon.RecoilPitch, Random.Range(-weapon.RecoilYaw, weapon.RecoilYaw));

        // Новый выстрел меняет скорость, сохраняя текущее положение головы и рук посреди очереди.
        float poseImpulse = shotPoseVariation * Mathf.Min(weapon.KickAngle, 4f) * recoilScale;
        if (poseImpulse > 0f)
        {
            headKick.Velocity = poseImpulse * new Vector3(
                Random.Range(35f, 80f), Random.Range(-55f, 55f), Random.Range(-65f, 65f));
            armKick.Velocity = poseImpulse * new Vector3(
                Random.Range(-230f, 230f), Random.Range(-230f, 230f), Random.Range(38f, 58f));
        }

        var origin = AimOrigin();
        float maxTotal = Mathf.Max(weapon.SpreadAngle, weapon.MaxSpreadAngle);
        float spread = Mathf.Min(maxTotal, weapon.SpreadAngle + spreadBloom);
        var direction = AimDirection();
        spreadBloom = Mathf.Min(Mathf.Max(0f, maxTotal - weapon.SpreadAngle), spreadBloom + weapon.SpreadBloomPerShot);
        lastShotTime = Time.time;
        if (weapon.PelletsPerShot > 1 && weapon.Projectile == null)
        {
            ShootPellets(origin, direction, spread);
            return;
        }

        direction = ApplySpread(direction, spread);
        bool hasHit = Raycast(origin, direction, weapon.Range, out var hit);
        Vector3 target = hasHit ? hit.point : origin + direction * weapon.Range;
        if (weapon.Projectile != null)
        {
            lastShotEnd = target;
            LaunchProjectile(target);
            return;
        }

        // Цель видна из камеры, но от дула её может закрывать стена или угол
        var muzzle = weapon.Muzzle.position;
        var toTarget = target - muzzle;
        if (Raycast(muzzle, toTarget.normalized, toTarget.magnitude, out var blocked))
        {
            hit = blocked;
            hasHit = true;
        }
        Vector3 shotEnd = hasHit ? hit.point : target;
        lastShotEnd = shotEnd;
        weapon.RecordBullet(shotEnd);
        SplashBullet(muzzle, shotEnd);
        if (!hasHit)
            return;

        var shootable = hit.collider.GetComponentInParent<IShootable>();
        if (shootable is CharacterHealth victim && victim.DodgesShot(health))
            return;

        float distance = Vector3.Distance(muzzle, hit.point);
        PlayImpact(shootable?.SurfaceAt(hit) ?? HitSurface.Default, hit, distance);
        ShowShotFeedback(ApplyBulletHit(hit, shootable, toTarget.normalized, distance, true,
            weapon.HitImpulse * Bonuses.KnockbackPowerScale, weapon.CraterRadiusInVoxels, allowJumpKnockdown: true));
    }

    struct PelletKnockbackTarget
    {
        public int HitCount;
        public float DistFactorSum;
        public float CloseSpeedSum;
        public float JumpSpeedSum;
        public float PointImpulseSum;
        public bool WasJumping;
        public bool WasDeadBefore;
    }

    struct PelletTargetSnapshot
    {
        public bool WasDead;
        public bool WasJumping;
    }

    // Слабее этого, м/с, дробь стоящего не сбивает: он осел бы на месте, а не отлетел
    const float MinPelletThrow = 2.5f;
    // Ближе этого к дулу, м, дробь летит от рукояти
    const float PointBlank = 0.4f;

    void ShootPellets(Vector3 origin, Vector3 aim, float spread)
    {
        var muzzle = weapon.Muzzle.position;
        var grip = weapon.RightHandGrip.position;
        var barrel = muzzle - grip;
        // Если модель упёрлась в укрытие, лучи начинаются до него, а видимый след из-за стены не появляется.
        bool barrelBlocked = Raycast(grip, barrel.normalized, barrel.magnitude, out _);
        var target = Raycast(origin, aim, weapon.Range, out var aimed) ? aimed.point : origin + aim * weapon.Range;
        // Враг вплотную: дуло уже сбоку от него или за ним, и дробь от дула прошла бы мимо
        barrelBlocked |= Vector3.Dot(target - muzzle, aim) < PointBlank;
        var start = barrelBlocked ? grip : muzzle;
        if (Vector3.Dot(target - start, aim) < 0.1f)
            start = origin;
        var axis = (target - start).normalized;
        if (Vector3.Dot(axis, aim) <= 0f)
            axis = aim;

        var right = Vector3.Cross(Mathf.Abs(axis.y) < 0.99f ? Vector3.up : Vector3.right, axis).normalized;
        var up = Vector3.Cross(axis, right);
        float radius = Mathf.Tan(spread * Mathf.Deg2Rad);
        float rotation = Random.Range(0f, 2f * Mathf.PI);
        int count = weapon.PelletsPerShot;
        float pelletShare = 1f / count;
        var feedback = HitFeedback.None;
        int impactIndex = -1;
        int staticSand = 0;
        bool pickedEnemy = false;
        float rangeScale = Bonuses.KnockbackRangeScale;
        float powerScale = Bonuses.KnockbackPowerScale;

        using var hitLease = UnityEngine.Pool.ListPool<(RaycastHit hit, Vector3 direction, IShootable shootable)>.Get(out var hits);
        using var terrainLease = UnityEngine.Pool.ListPool<(VoxelArenaShootable arena, RaycastHit hit)>.Get(out var terrain);
        using var snapshotLease = UnityEngine.Pool.DictionaryPool<CharacterHealth, PelletTargetSnapshot>.Get(out var snapshots);
        using var knockbackLease = UnityEngine.Pool.DictionaryPool<CharacterHealth, PelletKnockbackTarget>.Get(out var knockback);
        // Центр и равномерно заполненный диск со случайным поворотом. Все лучи идут до разрушения укрытия.
        for (int i = 0; i < count; i++)
        {
            float angle = rotation + i * GoldenAngle;
            float r = radius * Mathf.Sqrt(i / (count - 1f));
            var direction = (axis + r * (right * Mathf.Cos(angle) + up * Mathf.Sin(angle))).normalized;
            bool hasHit = Raycast(start, direction, weapon.Range, out var hit);
            Vector3 end = hasHit ? hit.point : start + direction * weapon.Range;
            if (i == 0)
                lastShotEnd = end;
            if (!barrelBlocked)
                weapon.RecordBullet(end, i);
            SplashBullet(start, end, 0.62f, i % 3 == 0);
            if (!hasHit)
                continue;

            var shootable = hit.collider.GetComponentInParent<IShootable>();
            var victim = shootable as CharacterHealth;
            if (victim != null && victim.DodgesShot(health))
                continue;
            if (victim != null && victim.Team != health.Team && !snapshots.ContainsKey(victim))
                snapshots[victim] = new PelletTargetSnapshot { WasDead = victim.IsDead, WasJumping = victim.IsJumpingOrFlipping };

            bool enemy = victim != null && victim.Team != health.Team && !victim.IsDead;
            if (impactIndex < 0 || (enemy && !pickedEnemy))
            {
                impactIndex = hits.Count;
                pickedEnemy = enemy;
            }
            if (shootable == null && CharacterFootsteps.TryResolveStaticSurface(hit.collider, out var surface) &&
                surface == FootstepSurface.Sand)
                staticSand |= 1 << hits.Count;
            hits.Add((hit, direction, shootable));
        }

        int visibleHits = 0;
        if (impactIndex >= 0)
        {
            var (hit, _, shootable) = hits[impactIndex];
            bool sand = (staticSand & (1 << impactIndex)) != 0;
            PlayImpact(shootable?.SurfaceAt(hit) ?? HitSurface.Default, hit, Vector3.Distance(start, hit.point),
                visualScale: sand ? 1.16f : 1f, sandVisual: sand);
            visibleHits = PickPelletImpactDetails(hits, impactIndex, start, staticSand);
        }

        for (int i = 0; i < hits.Count; i++)
        {
            var (hit, direction, shootable) = hits[i];
            var collider = hit.collider;
            if (collider == null || !collider.enabled || !collider.gameObject.activeInHierarchy)
                continue;
            var victim = shootable as CharacterHealth;
            if (shootable is VoxelArenaShootable arena)
                terrain.Add((arena, hit));
            else if (victim == null || (snapshots.TryGetValue(victim, out var snapCheck) && !snapCheck.WasDead && !victim.IsDead))
            {
                float hitImpulse = weapon.HitImpulse * powerScale;
                if (shootable is VoxelFragment)
                    hitImpulse += weapon.PelletFragmentBonusAt(hit.distance) * pelletShare;
                feedback |= ApplyBulletHit(hit, shootable, direction, hit.distance,
                    (visibleHits & ~staticSand & (1 << i)) != 0, hitImpulse, weapon.PelletCraterRadiusAt(hit.distance),
                    allowJumpKnockdown: false);
            }

            if (victim != null && victim.Team != health.Team && snapshots.TryGetValue(victim, out var snap))
            {
                float dist = Vector3.Distance(start, hit.point);
                float distFactor = weapon.KnockbackFactorAt(dist, rangeScale);
                float closeSpeed = weapon.PelletKnockbackAt(dist, rangeScale) * powerScale;
                float jumpSpeed = snap.WasJumping ? weapon.JumpKnockbackAt(dist, rangeScale) * powerScale : 0f;
                float pointImpulse = (snap.WasJumping || closeSpeed > 0f)
                    ? (weapon.JumpHitPointImpulse > 0f ? weapon.JumpHitPointImpulse * distFactor : weapon.HitImpulse) * powerScale
                    : weapon.HitImpulse * powerScale;

                knockback.TryGetValue(victim, out var entry);
                entry.HitCount++;
                entry.DistFactorSum += distFactor;
                entry.CloseSpeedSum += closeSpeed;
                entry.JumpSpeedSum += jumpSpeed;
                entry.PointImpulseSum += pointImpulse;
                entry.WasJumping = snap.WasJumping;
                entry.WasDeadBefore = snap.WasDead;
                knockback[victim] = entry;
            }
        }

        // Сначала весь урон залпа, затем один толчок на цель с учётом доли попавших дробин и точечные импульсы по костям.
        if (knockback.Count != 0)
        {
            var horizontal = Vector3.ProjectOnPlane(axis, Vector3.up);
            Vector3 bodyDir = horizontal.sqrMagnitude > 1e-6f ? horizontal.normalized : axis;
            foreach (var (victim, entry) in knockback)
            {
                if (victim == null || !victim.gameObject.activeInHierarchy || entry.HitCount == 0)
                    continue;

                float resist = victim.Bonuses.KnockbackResistanceScale;
                float closeBody = (entry.CloseSpeedSum / count) * resist;
                bool closeTrigger = closeBody >= MinPelletThrow;
                float avgDistFactor = entry.DistFactorSum / entry.HitCount;
                bool jumpTrigger = false;
                if (!closeTrigger && entry.WasJumping && !victim.IsDead && !victim.KnockedDown)
                {
                    float baseChance = weapon.JumpKnockdownChance;
                    float chance = baseChance >= 1f
                        ? 1f
                        : Mathf.Clamp01(baseChance * avgDistFactor * powerScale * resist);
                    jumpTrigger = GearBonuses.RollChance(chance);
                }

                float avgJump = entry.WasJumping ? (entry.JumpSpeedSum / entry.HitCount) * resist : 0f;
                float jumpHitShare = 0.5f + 0.5f * entry.HitCount / count;
                float jumpBody = avgJump * jumpHitShare;
                float bodySpeed = Mathf.Max(closeBody, jumpBody);
                float avgPoint = (entry.PointImpulseSum / entry.HitCount) * resist;
                float pointTotal = entry.WasJumping ? avgPoint * jumpHitShare : avgPoint * ((float)entry.HitCount / count);

                if (!victim.IsDead)
                {
                    if (!closeTrigger && !jumpTrigger)
                        continue;
                    victim.ApplyShotKnockback(bodyDir, bodySpeed);
                    ApplyPelletPointImpulses(hits, victim, pointTotal);
                }
                else if (!entry.WasDeadBefore)
                {
                    if (closeTrigger || entry.WasJumping)
                    {
                        if (bodySpeed > 0f)
                            victim.ApplyShotKnockback(bodyDir, bodySpeed);
                        ApplyPelletPointImpulses(hits, victim, Mathf.Max(pointTotal, victim.DeathImpulse * powerScale));
                    }
                    else
                    {
                        ApplyPelletPointImpulses(hits, victim, victim.DeathImpulse * powerScale);
                    }
                }
                else if (closeTrigger)
                {
                    victim.ApplyShotKnockback(bodyDir, closeBody);
                    ApplyPelletPointImpulses(hits, victim, Mathf.Min(pointTotal, victim.DeathImpulse * powerScale));
                }
                else
                {
                    ApplyPelletPointImpulses(hits, victim, victim.DeathImpulse * 0.3f * powerScale);
                }
            }
        }

        if (terrain.Count != 0)
        {
            using var volleyLease = UnityEngine.Pool.ListPool<(RaycastHit hit, float radius)>.Get(out var volley);
            for (int i = 0; i < terrain.Count; i++)
            {
                var (arena, hit) = terrain[i];
                if (arena == null)
                    continue;
                volley.Clear();
                volley.Add((hit, weapon.PelletCraterRadiusAt(hit.distance)));
                // Базовый толчок по стене один за залп. Бонус складывается по попавшим дробинам.
                float hitImpulse = weapon.HitImpulse + weapon.PelletFragmentBonusAt(hit.distance) * pelletShare;
                for (int j = i + 1; j < terrain.Count; j++)
                {
                    if (terrain[j].arena != arena)
                        continue;
                    var pelletHit = terrain[j].hit;
                    volley.Add((pelletHit, weapon.PelletCraterRadiusAt(pelletHit.distance)));
                    hitImpulse += weapon.PelletFragmentBonusAt(pelletHit.distance) * pelletShare;
                    terrain[j] = default;
                }
                arena.OnPelletHits(volley, axis, health, hitImpulse);
            }
        }
        ShowShotFeedback(feedback);
    }

    static void ApplyPelletPointImpulses(List<(RaycastHit hit, Vector3 direction, IShootable shootable)> hits,
        CharacterHealth victim, float totalImpulse)
    {
        if (totalImpulse <= 0f)
            return;
        int hitCount = 0;
        for (int i = 0; i < hits.Count; i++)
            if (hits[i].shootable == victim && hits[i].hit.rigidbody != null)
                hitCount++;
        if (hitCount <= 0)
            return;
        float perHit = totalImpulse / hitCount;
        for (int i = 0; i < hits.Count; i++)
        {
            var (pelletHit, pelletDir, pelletShootable) = hits[i];
            if (pelletShootable == victim && pelletHit.rigidbody != null)
                CharacterHealth.ApplyHitPointImpulse(pelletHit.rigidbody, pelletHit.point, pelletDir, perHit);
        }
    }

    int PickPelletImpactDetails(List<(RaycastHit hit, Vector3 direction, IShootable shootable)> hits,
        int primary, Vector3 origin, int staticSand)
    {
        int picked = 1 << primary;
        // Разнесённые попадания читаются отдельными точками, близкие складываются в одно облачко.
        const float MinSpacingSquared = 0.115f * 0.115f;
        for (int detail = 0; detail < 4; detail++)
        {
            int best = -1;
            float bestSeparation = MinSpacingSquared;
            for (int i = 0; i < hits.Count; i++)
            {
                if ((picked & (1 << i)) != 0)
                    continue;
                float nearest = float.PositiveInfinity;
                for (int j = 0; j < hits.Count; j++)
                    if ((picked & (1 << j)) != 0)
                        nearest = Mathf.Min(nearest, (hits[i].hit.point - hits[j].hit.point).sqrMagnitude);
                if (nearest <= bestSeparation)
                    continue;
                best = i;
                bestSeparation = nearest;
            }
            if (best < 0)
                break;
            picked |= 1 << best;
            var (hit, _, shootable) = hits[best];
            bool sand = (staticSand & (1 << best)) != 0;
            PlayImpact(shootable?.SurfaceAt(hit) ?? HitSurface.Default, hit, Vector3.Distance(origin, hit.point),
                visualScale: sand ? 0.78f : 0.59f, playSound: false, sandVisual: sand);
        }
        return picked;
    }

    [System.Flags]
    enum HitFeedback { None = 0, Body = 1, Head = 2, Kill = 4 }

    HitFeedback ApplyBulletHit(RaycastHit hit, IShootable shootable, Vector3 direction, float distance, bool showDecal,
        float hitImpulse, float shotRadius, bool allowJumpKnockdown = true)
    {
        var victim = shootable as CharacterHealth;
        bool enemyHit = victim != null && victim.Team != health.Team && !victim.IsDead;
        float healthBefore = enemyHit ? victim.Health : 0f;
        var impactBody = hit.rigidbody;
        bool leaveDecal = false;
        float damage = weapon.DamageAt(distance);
        float deathPointImpulse = allowJumpKnockdown
            ? weapon.JumpHitPointImpulse * weapon.KnockbackFactorAt(distance, Bonuses.KnockbackRangeScale) * Bonuses.KnockbackPowerScale
            : 0f;
        if (victim != null)
            victim.ReceiveShot(hit, direction, damage, health, deathPointImpulse, applyDeathBoneImpulse: allowJumpKnockdown);
        else
            leaveDecal = shootable == null || shootable.OnShot(hit, direction, damage, health, shotRadius, hitImpulse);
        if (enemyHit && victim.Health >= healthBefore)
            return HitFeedback.None;
        if (leaveDecal && showDecal)
        {
            var decal = Instantiate(decalPrefab, hit.point + hit.normal * 0.01f, Quaternion.LookRotation(-hit.normal), hit.collider.transform);
            Destroy(decal, decalLifetime);
        }

        if (enemyHit && allowJumpKnockdown && !victim.IsDead)
            victim.TryApplyJumpKnockback(hit, direction, distance, weapon, health);
        else if (victim == null && shootable is not VoxelFragment && impactBody != null && impactBody.gameObject.activeInHierarchy)
            impactBody.AddForceAtPosition(direction * hitImpulse, hit.point, ForceMode.Impulse);

        if (!enemyHit)
            return HitFeedback.None;
        var feedback = victim.IsHead(hit.collider) ? HitFeedback.Head : HitFeedback.Body;
        return victim.IsDead ? feedback | HitFeedback.Kill : feedback;
    }

    void ShowShotFeedback(HitFeedback feedback)
    {
        if (!botControlled && feedback != HitFeedback.None)
            ShowHitMarker((feedback & HitFeedback.Head) != 0, (feedback & HitFeedback.Kill) != 0);
    }

    static Vector3 ApplySpread(Vector3 direction, float angleDegrees)
    {
        if (angleDegrees <= 0f)
            return direction;
        Vector2 offset = Random.insideUnitCircle * Mathf.Tan(angleDegrees * Mathf.Deg2Rad);
        Vector3 fallbackUp = Mathf.Abs(direction.y) < 0.99f ? Vector3.up : Vector3.right;
        Vector3 right = Vector3.Cross(fallbackUp, direction).normalized;
        Vector3 up = Vector3.Cross(direction, right);
        return (direction + right * offset.x + up * offset.y).normalized;
    }

    // Снаряд гранатомёта летит из дула низкой дугой и падает в точку под прицелом: прицел тот же, что у пули,
    // поправку на падение снаряда делает ствол. Точка дальше, чем долетает снаряд, — вылет под 45°, недолёт.
    // Стена между дулом и целью снаряд останавливает сама: он взрывается от удара
    void LaunchProjectile(Vector3 target)
    {
        var muzzle = weapon.Muzzle.position;
        var velocity = Ballistics.LaunchVelocity(target - muzzle, weapon.ProjectileSpeed, false);
        var projectile = Instantiate(weapon.Projectile, muzzle, Quaternion.LookRotation(velocity));
        projectile.Launch(health, velocity, ownColliders);
    }

    // Пуля вошла в воду по пути к цели
    static void SplashBullet(Vector3 from, Vector3 end, float scale = 1f, bool sound = true)
    {
        if (WaterFx.Current is { } fx && fx.TryCross(from, end, out var at))
            fx.Bullet(at, (end - from).normalized, scale, sound);
    }

    void PlayImpact(HitSurface surface, RaycastHit hit, float distance,
        float visualScale = 1f, bool playSound = true, bool sandVisual = false)
    {
        // Под водой пыли и стука нет: попадание показал всплеск. Кровь и удар по телу остаются
        if (surface != HitSurface.Body && WaterFx.Current is { } fx && fx.IsUnderwater(hit.point + hit.normal * 0.04f))
            return;
        int index = ImpactIndex(surface);
        if (index < 0)
            index = ImpactIndex(SurfaceImpact.FamilyOf(surface));
        if (index < 0)
            index = ImpactIndex(HitSurface.Default);
        ref var entry = ref impacts[index];

        // Обычный песок базы не является IShootable. Используем эффект земли, звук остаётся из исходной записи.
        int sandIndex = sandVisual ? ImpactIndex(HitSurface.Sand) : -1;
        ref var visual = ref impacts[sandIndex >= 0 ? sandIndex : index];
        var effect = Instantiate(visual.Effect, hit.point, Quaternion.LookRotation(hit.normal));
        float scale = visual.Scale * visualScale;
        if (!Mathf.Approximately(scale, 1f))
        {
            // У частиц Invector режим Shape: масштаб объекта меняет только область вылета, а не размер частиц
            effect.GetComponentsInChildren(EffectParticles);
            foreach (var particles in EffectParticles)
            {
                var main = particles.main;
                main.scalingMode = ParticleSystemScalingMode.Hierarchy;
            }
            effect.transform.localScale *= scale;
        }
        var clip = playSound ? entry.NextSound() : null;
        float lifetime = impactLifetime;
        if (clip != null)
        {
            // Источник уже стоит на префабе частиц в точке удара. У каждого удара свой хвост и позиция.
            var source = effect.GetComponent<AudioSource>();
            source.clip = clip;
            float delay = audioSettings.ConfigureImpactSource(source, surface, entry.Volume, !botControlled, distance);
            source.PlayDelayed(delay);
            lifetime = Mathf.Max(lifetime, delay + clip.length / source.pitch + 0.05f);
        }
        Destroy(effect, lifetime);
    }

    // Строка impacts для вида поверхности или -1. Циклом, а не Array.FindIndex с лямбдой: лямбда с захватом выделяет память
    int ImpactIndex(HitSurface surface)
    {
        for (int i = 0; i < impacts.Length; i++)
            if (impacts[i].Surface == surface)
                return i;
        return -1;
    }

    // Системы частиц эффекта попадания: один список на всех стрелков
    static readonly List<ParticleSystem> EffectParticles = new();

    void ShowHitMarker(bool head, bool kill)
    {
        hud.ShowHitMarker(head, kill);
        hitMarkerSource.PlayOneShot(kill ? killMarkerClip : head ? headshotMarkerClip : hitMarkerClip, markerVolume);
    }

    // Ближайшее попадание, кроме коллайдеров самого стрелка. CharacterController других персонажей пуля
    // проходит насквозь: попадают кости рэгдолла (CharacterHealth), а промах между рукой и телом остаётся промахом
    // withControllers - считать и CharacterController (для цвета прицела: капсула не мигает между рукой и телом)
    bool Raycast(Vector3 origin, Vector3 direction, float distance, out RaycastHit nearest, bool withControllers = false)
    {
        nearest = default;
        bool found = false;
        int count = PhysicsHits.Raycast(gameObject.scene.GetPhysicsScene(), origin, direction, distance, hitLayers, ref RayHits);
        for (int i = 0; i < count; i++)
        {
            var h = RayHits[i];
            if ((!withControllers && h.collider is CharacterController) || System.Array.IndexOf(ownColliders, h.collider) >= 0 ||
                (found && h.distance >= nearest.distance))
                continue;
            nearest = h;
            found = true;
        }
        return found;
    }

    // Попадания луча для Raycast: один массив на всех стрелков, Physics.RaycastAll выделял бы новый на каждый луч.
    static RaycastHit[] RayHits = new RaycastHit[64];

    // Под экраном загрузки, меню настроек и окнами базы и вылазки (окно снаряжения, итог вылазки) надписи не нужны
    static bool HudVisible => !ArenaLoadingScreen.IsShown && !SettingsMenu.IsOpen && !LoopGui.ModalOpen;

    void DrawFlash(HudCanvas canvas)
    {
        if (HudVisible)
            hud.DrawFlash(canvas);
    }

    void DrawHud(HudCanvas canvas)
    {
        if (HudVisible)
            hud.Draw(canvas, cam);
    }
}
