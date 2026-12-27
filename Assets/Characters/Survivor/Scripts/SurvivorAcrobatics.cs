using StarterAssets;
using UnityEngine;

/// <summary>
/// Акробатика выжившего (в стиле Jedi Academy): боковое сальто по A / D + Space для резкого ухода с линии огня.
/// Во время переворота персонаж сохраняет разворот к камере и может продолжать целиться и стрелять.
/// Работает поверх ThirdPersonController: отключает обычный разгон/поворот на время полёта, оставляя проверку земли и камеру.
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(-10)]
[RequireComponent(typeof(Animator), typeof(CharacterController), typeof(ThirdPersonController))]
[RequireComponent(typeof(StarterAssetsInputs), typeof(CharacterHealth), typeof(SurvivorShooter))]
public sealed class SurvivorAcrobatics : MonoBehaviour
{
    internal static readonly int SideFlipLeftId = Animator.StringToHash("SideFlipLeft");
    internal static readonly int SideFlipRightId = Animator.StringToHash("SideFlipRight");
    internal static readonly int AerialFlipLeftId = Animator.StringToHash("AerialFlipLeft");
    internal static readonly int AerialFlipRightId = Animator.StringToHash("AerialFlipRight");
    internal static readonly int BackFlipId = Animator.StringToHash("BackFlip");
    internal static readonly int FrontFlipLayoutId = Animator.StringToHash("FrontFlipLayout");
    internal static readonly int FrontFlipScissorId = Animator.StringToHash("FrontFlipScissor");
    internal static readonly int FrontFlipTwistId = Animator.StringToHash("FrontFlipTwist");
    static readonly int SideFlippingId = Animator.StringToHash("SideFlipping");
    static readonly int SideFlipSpeedId = Animator.StringToHash("SideFlipSpeed");
    static readonly int FlipMirrorId = Animator.StringToHash("FlipMirror");

    [Header("Скорость сальто (ползунок)")]
    [Tooltip("Общая скорость анимации и полёта: 1 = базовая (0,64/0,72 с), 0,67 = в 1,5 раза медленнее, 0,5 = в 2 раза медленнее")]
    [Range(0.25f, 1.5f)]
    [SerializeField] float playbackSpeed = 0.67f;

    [Header("Компактное сальто в бою (ПКМ/ЛКМ + A/D + Space, при 1x)")]
    [Tooltip("Базовая длительность компактного сальто, с")]
    [SerializeField] float flipDuration = 0.64f;
    [Tooltip("Высота дуги компактного сальто, м")]
    [SerializeField] float flipHeight = 1.12f;
    [Tooltip("Базовое ускорение падения в компактном сальто, м/с²")]
    [SerializeField] float flipGravity = -23.5f;
    [Tooltip("Базовая скорость бокового рывка в компактном сальто, м/с")]
    [SerializeField] float flipSpeed = 7.6f;

    [Header("Аэриал «солнышко» без прицела (A/D + Space, при 1x)")]
    [Tooltip("Базовая длительность прямого сальто «солнышко», с")]
    [SerializeField] float aerialDuration = 0.72f;
    [Tooltip("Высота дуги прямого бокового сальто, м")]
    [SerializeField] float aerialHeight = 1.24f;
    [Tooltip("Базовое ускорение падения в прямом сальто, м/с²")]
    [SerializeField] float aerialGravity = -21.5f;
    [Tooltip("Базовая скорость бокового рывка в прямом сальто, м/с")]
    [SerializeField] float aerialSpeed = 8.0f;
    [Tooltip("Сколько секунд после отрыва не проверять касание земли (при 1x), с")]
    [SerializeField] float minAirTime = 0.14f;

    [Header("Заднее сальто без группировки (S + Space, при 1x)")]
    [Tooltip("Базовая длительность заднего сальто, с")]
    [SerializeField] float backDuration = 0.72f;
    [Tooltip("Высота дуги заднего сальто, м")]
    [SerializeField] float backHeight = 1.28f;
    [Tooltip("Базовое ускорение падения в заднем сальто, м/с²")]
    [SerializeField] float backGravity = -21.0f;
    [Tooltip("Базовая скорость отхода назад в заднем сальто, м/с")]
    [SerializeField] float backSpeed = 6.6f;

    [Header("Переднее сальто (W + Space, случайное чередование, при 1x)")]
    [Tooltip("Базовая длительность переднего сальто, с")]
    [SerializeField] float frontDuration = 0.72f;
    [Tooltip("Высота дуги переднего сальто, м")]
    [SerializeField] float frontHeight = 1.28f;
    [Tooltip("Базовое ускорение падения в переднем сальто, м/с²")]
    [SerializeField] float frontGravity = -21.0f;
    [Tooltip("Базовая скорость рывка вперёд в переднем сальто, м/с")]
    [SerializeField] float frontSpeed = 7.4f;

    [Tooltip("Длительность приседа и толчка ногами на земле до отрыва (при 1x), с")]
    [Range(0f, 0.20f)]
    [SerializeField] float takeoffDuration = 0.10f;
    [Tooltip("Пауза после завершения сальто до следующего, с")]
    [SerializeField] float cooldown = 0.12f;
    [Tooltip("Буфер нажатия Space незадолго до приземления или окончания паузы, с")]
    [SerializeField] float jumpBufferTime = 0.20f;
    [Tooltip("Скорость разворота корпуса лицом к камере на старте сальто, 1/с")]
    [SerializeField] float turnSpeed = 28f;
    [Tooltip("Радиус шума отталкивания, м")]
    [SerializeField] float noiseRadius = 10f;

    [Header("Шум и вариативность анимации")]
    [Tooltip("Сила органического шума корпуса, коленей и стоп во время сальто (0 = строго базовый клип)")]
    [Range(0f, 1.5f)]
    [SerializeField] float animNoiseAmount = 1.0f;
    [Tooltip("Вероятность смены ведущей ноги и амплитудных ножниц/перехлёста между прыжками")]
    [Range(0f, 1f)]
    [SerializeField] float legSwapChance = 0.65f;

    [Header("Звук сальто (ветер и движение)")]
    [Tooltip("Глобальные настройки звука (Assets/Settings/GameAudioSettings.asset)")]
    [SerializeField] GameAudioSettings audioSettings;
    [Tooltip("Варианты звука ветра для компактного сальто в бою")]
    [SerializeField] AudioClip[] sideFlipClips;
    [Tooltip("Варианты звука ветра для прямого сальто «солнышко»")]
    [SerializeField] AudioClip[] aerialFlipClips;
    [Tooltip("Варианты звука ветра для заднего сальто без группировки")]
    [SerializeField] AudioClip[] backFlipClips;
    [Tooltip("Варианты звука ветра для передних сальто (Layout / Scissor / Twist)")]
    [SerializeField] AudioClip[] frontFlipClips;

    enum FlipKind { CompactSide, AerialSide, Back, FrontLayout, FrontScissor, FrontTwist }

    static bool IsFrontKind(FlipKind kind) =>
        kind is FlipKind.FrontLayout or FlipKind.FrontScissor or FlipKind.FrontTwist;

    const int AudioVoiceCount = 2;
    const float EarlyLandingMinProgress = 0.88f;
    const float CatchupSpeedBoost = 2.6f;
    const float MaxLedgeVaultClearance = 0.70f;
    const float MaxLedgeVaultBudget = 0.76f;
    const float LedgeLiftSpeed = 7.4f;
    readonly AudioSource[] whooshVoices = new AudioSource[AudioVoiceCount];
    int nextWhooshVoice;
    int lastSideFlipClipPlusOne;
    int lastAerialFlipClipPlusOne;
    int lastBackFlipClipPlusOne;
    int lastFrontFlipClipPlusOne;

    Animator animator;
    CharacterController controller;
    ThirdPersonController thirdPerson;
    StarterAssetsInputs input;
    CharacterHealth health;
    SurvivorShooter shooter;
    struct FlipVariation
    {
        public FlipKind kind;
        public float seedL, seedR, seedTorso;
        public float noiseFreq;
        public float scissorStaticDeg;
        public float scissorCrossDeg;
        public float crossPhaseRad;
        public float kneeBiasL, kneeBiasR;
        public float spreadBiasL, spreadBiasR;
        public float torsoRollBias, torsoYawBias;
        public float lastProgress;
        public float blend;
    }

    Transform cam;
    Transform hips, spine, chest, head;
    Transform leftThigh, leftShin, leftFoot, rightThigh, rightShin, rightFoot;
    FlipVariation variation;
    bool lastMirrorVertical;
    int mirrorVerticalStreak;
    readonly FlipKind[] frontDeck = { FlipKind.FrontLayout, FlipKind.FrontScissor, FlipKind.FrontTwist };
    int frontDeckCursor = 3;
    int lastFrontVariant = -1;

    bool wasJumpHeld;
    float elapsed;
    float airElapsed;
    float nextFlipAllowed;
    float jumpBufferUntil = float.NegativeInfinity;
    float normalJumpSuppressionUntil = float.NegativeInfinity;
    float currentSpeed;
    float takeoffStartSpeed;
    float verticalVelocity;
    float facingYaw;
    float activeTakeoff = 0.111f;
    float activeDuration = 1.07f;
    float activeTotalDuration = 1.18f;
    float activeGravity = -9.65f;
    float activeSpeed = 5.36f;
    float activeSpeedScale = 1f;
    float activeBaseHeight = 1.24f;
    float activeMinAirTime = 0.21f;
    bool hasLaunched;
    bool earlyLanded;
    float remainingVaultLift;
    Vector3 flightDir;

#if UNITY_EDITOR
    static readonly string[] PrefabAssetPaths =
    {
        "Assets/Characters/Survivor/PlayerSurvivor.prefab",
        "Assets/Characters/Survivor/PlayerSurvivor8b8745d5.prefab",
    };

    struct CachedTuning
    {
        public float playbackSpeed, takeoffDuration, flipDuration, flipHeight, flipGravity, flipSpeed;
        public float aerialDuration, aerialHeight, aerialGravity, aerialSpeed;
        public float backDuration, backHeight, backGravity, backSpeed;
        public float frontDuration, frontHeight, frontGravity, frontSpeed;
        public float minAirTime, cooldown, jumpBufferTime;
        public float animNoiseAmount, legSwapChance;

        public static CachedTuning From(SurvivorAcrobatics a) => new()
        {
            playbackSpeed = a.playbackSpeed,
            takeoffDuration = a.takeoffDuration,
            flipDuration = a.flipDuration,
            flipHeight = a.flipHeight,
            flipGravity = a.flipGravity,
            flipSpeed = a.flipSpeed,
            aerialDuration = a.aerialDuration,
            aerialHeight = a.aerialHeight,
            aerialGravity = a.aerialGravity,
            aerialSpeed = a.aerialSpeed,
            backDuration = a.backDuration,
            backHeight = a.backHeight,
            backGravity = a.backGravity,
            backSpeed = a.backSpeed,
            frontDuration = a.frontDuration,
            frontHeight = a.frontHeight,
            frontGravity = a.frontGravity,
            frontSpeed = a.frontSpeed,
            minAirTime = a.minAirTime,
            cooldown = a.cooldown,
            jumpBufferTime = a.jumpBufferTime,
            animNoiseAmount = a.animNoiseAmount,
            legSwapChance = a.legSwapChance,
        };

        public bool SameAs(CachedTuning other) =>
            Mathf.Approximately(playbackSpeed, other.playbackSpeed)
            && Mathf.Approximately(takeoffDuration, other.takeoffDuration)
            && Mathf.Approximately(flipDuration, other.flipDuration)
            && Mathf.Approximately(flipHeight, other.flipHeight)
            && Mathf.Approximately(flipGravity, other.flipGravity)
            && Mathf.Approximately(flipSpeed, other.flipSpeed)
            && Mathf.Approximately(aerialDuration, other.aerialDuration)
            && Mathf.Approximately(aerialHeight, other.aerialHeight)
            && Mathf.Approximately(aerialGravity, other.aerialGravity)
            && Mathf.Approximately(aerialSpeed, other.aerialSpeed)
            && Mathf.Approximately(backDuration, other.backDuration)
            && Mathf.Approximately(backHeight, other.backHeight)
            && Mathf.Approximately(backGravity, other.backGravity)
            && Mathf.Approximately(backSpeed, other.backSpeed)
            && Mathf.Approximately(frontDuration, other.frontDuration)
            && Mathf.Approximately(frontHeight, other.frontHeight)
            && Mathf.Approximately(frontGravity, other.frontGravity)
            && Mathf.Approximately(frontSpeed, other.frontSpeed)
            && Mathf.Approximately(minAirTime, other.minAirTime)
            && Mathf.Approximately(cooldown, other.cooldown)
            && Mathf.Approximately(jumpBufferTime, other.jumpBufferTime)
            && Mathf.Approximately(animNoiseAmount, other.animNoiseAmount)
            && Mathf.Approximately(legSwapChance, other.legSwapChance);
    }

    CachedTuning[] cachedAssetTunings;
#endif

    float CurrentSpeedScale => Mathf.Clamp(playbackSpeed, 0.25f, 1.5f);

    /// <summary>Выполняется ли сейчас боковое, переднее или заднее сальто</summary>
    public bool IsFlipping { get; private set; }
    /// <summary>Выполняется ли прямое сальто «солнышко» без прицела (false = компактная группировка, переднее или заднее сальто)</summary>
    public bool IsAerialFlip { get; private set; }
    /// <summary>Выполняется ли заднее сальто без группировки (S + Space)</summary>
    public bool IsBackFlip { get; private set; }
    /// <summary>Выполняется ли переднее сальто (W + Space: Layout, Scissor или Twist 360°)</summary>
    public bool IsFrontFlip { get; private set; }
    /// <summary>Выполняется ли переднее сальто со скруткой 360° (FrontFlipTwist)</summary>
    public bool IsTwistingFlip { get; private set; }
    /// <summary>Индекс текущего варианта переднего сальто: 0=Layout, 1=Scissor, 2=Twist, -1=нет</summary>
    public int FrontFlipVariantIndex { get; private set; } = -1;
    /// <summary>Сторона бокового сальто: -1 влево, +1 вправо, 0 нет / переднее / заднее сальто</summary>
    public int FlipSide { get; private set; }
    /// <summary>Прогресс текущего сальто от 0 до 1</summary>
    public float FlipProgress => IsFlipping ? Mathf.Clamp01(elapsed / activeTotalDuration) : 0f;
    /// <summary>Находится ли персонаж в воздушной фазе сальто (после отрыва с носков и до ранней посадки)</summary>
    public bool IsAirborneFlip => IsFlipping && hasLaunched && !earlyLanded;
    /// <summary>Текущий вектор скорости персонажа в сальто, м/с</summary>
    public Vector3 CurrentVelocity => IsFlipping
        ? flightDir * currentSpeed + (!hasLaunched || earlyLanded ? Vector3.zero : Vector3.up * verticalVelocity)
        : Vector3.zero;

    /// <summary>Принадлежит ли состояние контроллера одному из состояний переднего сальто</summary>
    internal static bool IsFrontFlipAnimatorState(int shortNameHash) =>
        shortNameHash == FrontFlipLayoutId || shortNameHash == FrontFlipScissorId || shortNameHash == FrontFlipTwistId;

    /// <summary>Принадлежит ли состояние контроллера одному из состояний акробатических сальто</summary>
    internal static bool IsFlipAnimatorState(int shortNameHash) =>
        shortNameHash == SideFlipLeftId || shortNameHash == SideFlipRightId
        || shortNameHash == AerialFlipLeftId || shortNameHash == AerialFlipRightId
        || shortNameHash == BackFlipId || IsFrontFlipAnimatorState(shortNameHash);

    /// <summary>
    /// Угол продольного переворота тела вокруг своей оси вперёд в градусах (Unity, левосторонняя система:
    /// +Z вперёд, поэтому сальто влево = положительный поворот, вправо = отрицательный).
    /// </summary>
    public float FlipRollDegrees
    {
        get
        {
            if (!IsFlipping || IsBackFlip || IsFrontFlip || !hasLaunched)
                return 0f;
            float t = activeDuration > 0.001f ? Mathf.Clamp01(airElapsed / activeDuration) : FlipProgress;
            float curve = t * t * (3f - 2f * t);
            return -FlipSide * 360f * curve;
        }
    }

    /// <summary>Угол вращения вокруг оси right в градусах для переднего (+360°) и заднего (-360°) сальто.</summary>
    public float FlipPitchDegrees
    {
        get
        {
            if (!IsFlipping || (!IsBackFlip && !IsFrontFlip) || !hasLaunched)
                return 0f;
            float t = activeDuration > 0.001f ? Mathf.Clamp01(airElapsed / activeDuration) : FlipProgress;
            float curve = t * t * (3f - 2f * t);
            return (IsFrontFlip ? 360f : -360f) * curve;
        }
    }

    void Awake()
    {
        animator = GetComponent<Animator>();
        controller = GetComponent<CharacterController>();
        thirdPerson = GetComponent<ThirdPersonController>();
        input = GetComponent<StarterAssetsInputs>();
        health = GetComponent<CharacterHealth>();
        shooter = GetComponent<SurvivorShooter>();
        hips = animator.GetBoneTransform(HumanBodyBones.Hips);
        spine = animator.GetBoneTransform(HumanBodyBones.Spine);
        chest = animator.GetBoneTransform(HumanBodyBones.Chest);
        head = animator.GetBoneTransform(HumanBodyBones.Head);
        leftThigh = animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
        leftShin = animator.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
        leftFoot = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
        rightThigh = animator.GetBoneTransform(HumanBodyBones.RightUpperLeg);
        rightShin = animator.GetBoneTransform(HumanBodyBones.RightLowerLeg);
        rightFoot = animator.GetBoneTransform(HumanBodyBones.RightFoot);
        CreateAudioVoices();
#if UNITY_EDITOR
        if (Application.isPlaying && !IsEditingPrefab(gameObject))
            CachePrefabSpeeds();
#endif
    }

    void Start()
    {
        if (!shooter.BotControlled)
            cam = Camera.main.transform;
        animator.SetFloat(SideFlipSpeedId, CurrentSpeedScale);
    }

    void OnEnable()
    {
        thirdPerson.ExternalJumpBlocker = ShouldBlockNormalJump;
        thirdPerson.NormalJumpTriggered += HandleNormalJumpTriggered;
    }

    void OnDisable()
    {
        if (thirdPerson.ExternalJumpBlocker == ShouldBlockNormalJump)
            thirdPerson.ExternalJumpBlocker = null;
        thirdPerson.NormalJumpTriggered -= HandleNormalJumpTriggered;
        if (IsFlipping)
            CancelFlip();
        wasJumpHeld = false;
        jumpBufferUntil = float.NegativeInfinity;
        normalJumpSuppressionUntil = float.NegativeInfinity;
    }

    bool ShouldBlockNormalJump() =>
        !shooter.BotControlled && !health.IsDead && !health.KnockedDown
        && TryGetFlipCommand(input.move, out _, out _)
        && (IsFlipping || Time.time <= jumpBufferUntil || Time.time < nextFlipAllowed);

    void HandleNormalJumpTriggered()
    {
        jumpBufferUntil = float.NegativeInfinity;
        normalJumpSuppressionUntil = Time.time + 0.12f;
    }

    void Update()
    {
        bool jumpPressed = input.jump && !wasJumpHeld;
        wasJumpHeld = input.jump;
        if (jumpPressed)
            jumpBufferUntil = Time.time + jumpBufferTime;

        if (IsFlipping)
        {
            StepFlip(Time.deltaTime);
            return;
        }

        if (shooter.BotControlled || health.IsDead || health.KnockedDown)
        {
            jumpBufferUntil = float.NegativeInfinity;
            return;
        }
#if UNITY_EDITOR
        if ((Time.frameCount & 15) == 0)
            SyncFromChangedPrefabAsset();
#endif
        if (ArenaLoadingScreen.IsShown || SettingsMenu.IsOpen || LoopGui.ModalOpen || Time.timeScale == 0f)
        {
            jumpBufferUntil = float.NegativeInfinity;
            return;
        }

        if (Time.time <= jumpBufferUntil
            && Time.time >= nextFlipAllowed
            && Time.time >= normalJumpSuppressionUntil
            && thirdPerson.Grounded
            && TryGetFlipCommand(input.move, out int forwardBack, out int side))
        {
            jumpBufferUntil = float.NegativeInfinity;
            if (forwardBack > 0)
                StartFrontFlip();
            else if (forwardBack < 0)
                StartBackFlip();
            else
                StartFlip(side);
        }
    }

    // Самое дальнее сальто (переднее) пролетает 5,3 м: столько места впереди нужно боту
    const float BotFlipReach = 5.5f;

    /// <summary>
    /// Сальто бота примерно в сторону direction: вперёд, назад или вбок от его корпуса. Игрок видит, куда прыгает, а бот
    /// сначала проверяет место и землю. false — сейчас нельзя, не по оси корпуса или негде приземлиться
    /// </summary>
    public bool TryBotFlip(Vector3 direction)
    {
        if (!isActiveAndEnabled || IsFlipping || health.IsDead || health.KnockedDown || Time.time < nextFlipAllowed
            || !thirdPerson.Grounded || ArenaLoadingScreen.IsShown || Time.timeScale == 0f)
            return false;
        var local = transform.InverseTransformDirection(direction);
        local.y = 0f;
        local.Normalize();
        bool along = Mathf.Abs(local.z) > Mathf.Abs(local.x);
        // Летит ровно по оси корпуса: наискосок бот улетел бы не туда, куда шёл
        if (Mathf.Abs(along ? local.z : local.x) < 0.9f)
            return false;
        int side = (along ? local.z : local.x) < 0f ? -1 : 1;
        if (!HasRoomToFlip((along ? transform.forward : transform.right) * side))
            return false;
        if (!along)
            StartFlip(side);
        else if (side > 0)
            StartFrontFlip();
        else
            StartBackFlip();
        return true;
    }

    bool HasRoomToFlip(Vector3 axis)
    {
        var feet = transform.position;
        var layers = thirdPerson.GroundLayers;
        const float radius = 0.25f;
        if (Physics.Raycast(feet + Vector3.up * 1.5f, Vector3.up, 1.6f, layers, QueryTriggerInteraction.Ignore)
            || Physics.CapsuleCast(feet + Vector3.up * 0.55f, feet + Vector3.up * 1.6f, radius, axis, BotFlipReach, layers, QueryTriggerInteraction.Ignore))
            return false;
        // Земля на середине и в конце примерно на той же высоте: не в яму и не с обрыва
        for (int i = 1; i <= 2; i++)
            if (!Physics.Raycast(feet + axis * (BotFlipReach * 0.5f * i) + Vector3.up, Vector3.down, 1.7f, layers, QueryTriggerInteraction.Ignore))
                return false;
        return true;
    }

    /// <summary>
    /// Запускает боковое сальто: -1 влево (A), +1 вправо (D).
    /// Как обратная пара к Jedi Academy: без прицела — прямое «солнышко», при прицеле/стрельбе — компактная группировка.
    /// </summary>
    public void StartFlip(int side)
    {
        FlipKind kind = shooter.WantsCompactFlip ? FlipKind.CompactSide : FlipKind.AerialSide;
        LaunchFlip(kind, side < 0 ? -1 : 1);
    }

    /// <summary>Запускает прямое заднее сальто без группировки (S + Space) с отходом назад от линии прицела.</summary>
    public void StartBackFlip() => LaunchFlip(FlipKind.Back, 0);

    /// <summary>Запускает переднее сальто (W + Space) со случайным чередованием Layout / Scissor / Twist (или выбранный вариант 0..2).</summary>
    public void StartFrontFlip(int variant = -1)
    {
        FlipKind kind = variant switch
        {
            0 => FlipKind.FrontLayout,
            1 => FlipKind.FrontScissor,
            2 => FlipKind.FrontTwist,
            _ => NextFrontFlipKind(),
        };
        LaunchFlip(kind, 0);
    }

    FlipKind NextFrontFlipKind()
    {
        if (frontDeckCursor >= frontDeck.Length)
        {
            for (int i = frontDeck.Length - 1; i > 0; i--)
            {
                int j = Random.Range(0, i + 1);
                (frontDeck[i], frontDeck[j]) = (frontDeck[j], frontDeck[i]);
            }
            if ((int)frontDeck[0] == lastFrontVariant)
            {
                int swapIdx = Random.Range(1, frontDeck.Length);
                (frontDeck[0], frontDeck[swapIdx]) = (frontDeck[swapIdx], frontDeck[0]);
            }
            frontDeckCursor = 0;
        }
        FlipKind chosen = frontDeck[frontDeckCursor++];
        lastFrontVariant = (int)chosen;
        return chosen;
    }

    void LaunchFlip(FlipKind kind, int side)
    {
#if UNITY_EDITOR
        SyncFromChangedPrefabAsset();
#endif
        if (TryGetComponent<SurvivorMedkit>(out var medkit) && medkit.IsUsing)
            medkit.Cancel(playSound: !medkit.DoseApplied);
        float speedMult = CurrentSpeedScale;
        IsFlipping = true;
        IsAerialFlip = kind == FlipKind.AerialSide;
        IsBackFlip = kind == FlipKind.Back;
        IsFrontFlip = IsFrontKind(kind);
        IsTwistingFlip = kind == FlipKind.FrontTwist;
        FrontFlipVariantIndex = kind switch
        {
            FlipKind.FrontLayout => 0,
            FlipKind.FrontScissor => 1,
            FlipKind.FrontTwist => 2,
            _ => -1,
        };
        FlipSide = (kind == FlipKind.Back || IsFrontFlip) ? 0 : side;
        elapsed = 0f;
        jumpBufferUntil = float.NegativeInfinity;

        // Масштабируем длительность (1/s), горизонтальную скорость (s) и гравитацию (s²) от одного ползунка,
        // чтобы дуга прыжка сохраняла точную высоту, дальность и синхронизацию с клипом при любом значении.
        (float baseDuration, float baseHeight, float baseGravity, float baseSpeed, int flipId) = kind switch
        {
            FlipKind.Back => (backDuration, backHeight, backGravity, backSpeed, BackFlipId),
            FlipKind.FrontLayout => (frontDuration, frontHeight, frontGravity, frontSpeed, FrontFlipLayoutId),
            FlipKind.FrontScissor => (frontDuration, frontHeight, frontGravity, frontSpeed, FrontFlipScissorId),
            FlipKind.FrontTwist => (frontDuration, frontHeight, frontGravity, frontSpeed, FrontFlipTwistId),
            FlipKind.CompactSide => (flipDuration, flipHeight, flipGravity, flipSpeed, side < 0 ? SideFlipLeftId : SideFlipRightId),
            _ => (aerialDuration, aerialHeight, aerialGravity, aerialSpeed, side < 0 ? AerialFlipLeftId : AerialFlipRightId),
        };

        Vector3 preVel = controller.velocity;
        preVel.y = 0f;

        activeDuration = baseDuration / speedMult;
        activeTakeoff = Mathf.Clamp(takeoffDuration, 0f, baseDuration * 0.25f) / speedMult;
        activeTotalDuration = activeTakeoff + activeDuration;
        activeGravity = baseGravity * (speedMult * speedMult);
        activeSpeed = baseSpeed * speedMult;
        activeBaseHeight = baseHeight;
        activeMinAirTime = minAirTime / speedMult;
        airElapsed = 0f;
        earlyLanded = false;
        remainingVaultLift = MaxLedgeVaultBudget;

        thirdPerson.BeginExternalMotion();

        facingYaw = cam != null ? cam.eulerAngles.y : transform.eulerAngles.y;
        Quaternion camHeading = Quaternion.Euler(0f, facingYaw, 0f);
        flightDir = kind == FlipKind.Back
            ? -(camHeading * Vector3.forward)
            : IsFrontFlip
            ? (camHeading * Vector3.forward)
            : (camHeading * Vector3.right * FlipSide).normalized;

        activeSpeedScale = Mathf.Clamp(shooter.MoveSpeedScaleForAcrobatics, 0.85f, 1.25f);
        float peakSpeed = activeSpeed * activeSpeedScale * 1.12f;
        hasLaunched = activeTakeoff <= 0.001f;
        if (hasLaunched)
        {
            currentSpeed = peakSpeed;
            float jumpGear = Mathf.Clamp(health.Bonuses.JumpHeightScale, 1f, 2f);
            verticalVelocity = Mathf.Sqrt(activeBaseHeight * jumpGear * -2f * activeGravity);
            Noise.Make(transform.position, noiseRadius, health);
        }
        else
        {
            // Стартуем на земле с естественного разбега и подседания; вертикальный импульс пойдёт точно при toe-off.
            takeoffStartSpeed = Mathf.Clamp(Vector3.Dot(preVel, flightDir), 0f, peakSpeed);
            currentSpeed = takeoffStartSpeed;
            verticalVelocity = -2f;
        }

        bool mirrorLegs = false;
        if ((kind == FlipKind.Back || IsFrontFlip) && legSwapChance > 0f)
        {
            mirrorLegs = Random.value < 0.5f * Mathf.Clamp01(legSwapChance / 0.65f);
            if (mirrorLegs == lastMirrorVertical && mirrorVerticalStreak >= 2)
                mirrorLegs = !lastMirrorVertical;
            mirrorVerticalStreak = mirrorLegs == lastMirrorVertical ? mirrorVerticalStreak + 1 : 1;
            lastMirrorVertical = mirrorLegs;
        }
        PrepareFlipVariation(kind);
        animator.SetFloat(SideFlipSpeedId, speedMult);
        animator.SetBool(FlipMirrorId, mirrorLegs);
        animator.SetBool(SideFlippingId, true);
        animator.ResetTrigger(SideFlipLeftId);
        animator.ResetTrigger(SideFlipRightId);
        animator.ResetTrigger(AerialFlipLeftId);
        animator.ResetTrigger(AerialFlipRightId);
        animator.ResetTrigger(BackFlipId);
        animator.ResetTrigger(FrontFlipLayoutId);
        animator.ResetTrigger(FrontFlipScissorId);
        animator.ResetTrigger(FrontFlipTwistId);
        // Мягкий ~45 мс кроссфейд прямо в наземный присед; при активном переходе запускаем триггер через AnyState,
        // чтобы не допускать жёсткого однокадрового скачка позы.
        float crossFadeTime = hasLaunched
            ? 0.045f / speedMult
            : Mathf.Clamp(activeTakeoff * 0.48f, 0.03f, 0.055f);
        if (animator.IsInTransition(0))
            animator.SetTrigger(flipId);
        else
            animator.CrossFadeInFixedTime(flipId, crossFadeTime, 0, 0f);

        PlayFlipWhoosh(kind, speedMult);
        StepFlip(Time.deltaTime);
    }

    void CreateAudioVoices()
    {
        var emitter = new GameObject("FlipAudio");
        emitter.transform.SetParent(transform, false);
        emitter.transform.localPosition = new Vector3(0f, 1.05f, 0f);
        for (int i = 0; i < whooshVoices.Length; i++)
        {
            var voiceRoot = new GameObject($"Voice {i + 1}");
            voiceRoot.transform.SetParent(emitter.transform, false);
            var source = voiceRoot.AddComponent<AudioSource>();
            source.playOnAwake = false;
            whooshVoices[i] = source;
        }
    }

    void PlayFlipWhoosh(FlipKind kind, float speedMult)
    {
        AudioClip clip = kind switch
        {
            FlipKind.Back => SurfaceImpact.NextSound(backFlipClips, ref lastBackFlipClipPlusOne),
            FlipKind.FrontLayout or FlipKind.FrontScissor or FlipKind.FrontTwist
                => SurfaceImpact.NextSound(frontFlipClips, ref lastFrontFlipClipPlusOne),
            FlipKind.CompactSide => SurfaceImpact.NextSound(sideFlipClips, ref lastSideFlipClipPlusOne),
            _ => SurfaceImpact.NextSound(aerialFlipClips, ref lastAerialFlipClipPlusOne),
        };
        if (clip == null)
            return;

        var source = whooshVoices[nextWhooshVoice];
        nextWhooshVoice = (nextWhooshVoice + 1) % whooshVoices.Length;
        GameAudioSettings.FlipSoundRole role = kind switch
        {
            FlipKind.Back => GameAudioSettings.FlipSoundRole.Back,
            FlipKind.AerialSide => GameAudioSettings.FlipSoundRole.Aerial,
            FlipKind.FrontLayout or FlipKind.FrontScissor or FlipKind.FrontTwist => GameAudioSettings.FlipSoundRole.Front,
            _ => GameAudioSettings.FlipSoundRole.Compact,
        };
        audioSettings.ConfigureFlipWhooshSource(source, role, speedMult);
        if (source.volume <= 0.001f)
            return;

        source.clip = clip;
        source.Play();
    }

    void StepFlip(float dt)
    {
        if (dt <= 0f)
            return;

        // Ограничиваем шаг на редких фризах (например, при спавне арены) и интегрируем по Верле,
        // чтобы высота прыжка не проседала на низком FPS и отрыв не срывался на нулевом кадре.
        float step = Mathf.Min(dt, 0.08f);

        // При стрельбе корпус держит направление камеры через SurvivorShooter; без прицела мягко выравниваемся вперёд по камере,
        // чтобы ось бокового сальто всегда оставалась перпендикулярна взгляду игрока.
        if (cam != null)
            facingYaw = Mathf.LerpAngle(facingYaw, cam.eulerAngles.y, 1f - Mathf.Exp(-turnSpeed * step));
        if (!shooter.Aiming)
        {
            float yaw = Mathf.LerpAngle(transform.eulerAngles.y, facingYaw, 1f - Mathf.Exp(-turnSpeed * step));
            transform.rotation = Quaternion.Euler(0f, yaw, 0f);
        }

        if (earlyLanded)
        {
            StepEarlyLandingCatchup(step);
            return;
        }

        if (!hasLaunched)
        {
            StepTakeoff(step);
            return;
        }

        StepAirborne(step, advanceElapsed: true);
    }

    void StepTakeoff(float step)
    {
        elapsed += step;
        float takeoffT = activeTakeoff > 0.001f ? Mathf.Clamp01(elapsed / activeTakeoff) : 1f;
        float ease = takeoffT * takeoffT;
        float targetSpeed = activeSpeed * activeSpeedScale * Mathf.Lerp(0.68f, 1.08f, ease);
        currentSpeed = Mathf.Max(
            Mathf.Lerp(currentSpeed, targetSpeed, 1f - Mathf.Exp(-18f * step)),
            takeoffStartSpeed * (1f - 0.2f * takeoffT));
        controller.Move(flightDir * (currentSpeed * step) + Vector3.up * (-3.5f * step));
        variation.lastProgress = FlipProgress;

        // Если игрок шагнул за край уступа ещё во время отталкивания, сразу запускаем полёт.
        bool steppedOffEdge = !controller.isGrounded
            && !Physics.Raycast(transform.position + Vector3.up * 0.1f, Vector3.down, 0.34f, thirdPerson.GroundLayers, QueryTriggerInteraction.Ignore);
        if (elapsed < activeTakeoff && !steppedOffEdge)
            return;

        float overshoot = steppedOffEdge ? 0f : Mathf.Min(elapsed - activeTakeoff, step);
        TriggerTakeoffLaunch(overshoot);
    }

    void TriggerTakeoffLaunch(float overshoot)
    {
        hasLaunched = true;
        airElapsed = 0f;
        float jumpGear = Mathf.Clamp(health.Bonuses.JumpHeightScale, 1f, 2f);
        currentSpeed = activeSpeed * activeSpeedScale * 1.12f;
        verticalVelocity = Mathf.Sqrt(activeBaseHeight * jumpGear * -2f * activeGravity);
        Noise.Make(transform.position, noiseRadius, health);
        if (overshoot > 0.0001f)
            StepAirborne(overshoot, advanceElapsed: false);
    }

    void StepAirborne(float step, bool advanceElapsed)
    {
        if (advanceElapsed)
            elapsed += step;
        airElapsed += step;

        float t = Mathf.Clamp01(airElapsed / activeDuration);

        float speedScale = Mathf.Clamp(shooter.MoveSpeedScaleForAcrobatics, 0.85f, 1.25f);
        float targetSpeed = activeSpeed * speedScale * Mathf.Lerp(1.12f, 0.72f, t);
        currentSpeed = Mathf.Lerp(currentSpeed, targetSpeed, 1f - Mathf.Exp(-14f * step));

        float nextVert = verticalVelocity + activeGravity * step;
        float dy = 0.5f * (verticalVelocity + nextVert) * step;
        verticalVelocity = nextVert;
        Vector3 beforeMove = transform.position;
        Vector3 delta = flightDir * (currentSpeed * step) + Vector3.up * dy;
        CollisionFlags flags = controller.Move(delta);

        // В группировке/перевороте корпус и ноги проходят выше низа капсулы: если упёрлись в стену/уступ
        // (в том числе под косым углом и на тонкой воксельной стене), мягко переносим капсулу через край.
        if ((flags & CollisionFlags.Sides) != 0 && airElapsed >= activeMinAirTime * 0.25f && t < EarlyLandingMinProgress)
        {
            float movedSq = (new Vector3(transform.position.x - beforeMove.x, 0f, transform.position.z - beforeMove.z)).sqrMagnitude;
            float minExpected = currentSpeed * step * 0.94f;
            if (movedSq < minExpected * minExpected)
                TryStepOntoLedge(step);
        }

        t = Mathf.Clamp01(airElapsed / activeDuration);
        variation.lastProgress = FlipProgress;
        bool landed = airElapsed >= activeMinAirTime && verticalVelocity <= 0f && controller.isGrounded;
        if (landed)
        {
            // При ранней посадке на широкую возвышенность докручиваем в присед; на узкой кромке/тонком парапете
            // продолжаем перенос, чтобы не застревать на краю стены вместо перепрыгивания.
            if (t < EarlyLandingMinProgress)
            {
                if (HasLandingSurfaceSupport())
                {
                    earlyLanded = true;
                    verticalVelocity = -2f;
                    animator.SetFloat(SideFlipSpeedId, CurrentSpeedScale * CatchupSpeedBoost);
                }
                else
                {
                    verticalVelocity = Mathf.Max(verticalVelocity, -0.5f);
                }
                return;
            }
            FinishFlip(-2f, Mathf.Min(currentSpeed, CanResumeSprint() ? thirdPerson.SprintSpeed : thirdPerson.MoveSpeed));
        }
        else if (airElapsed >= activeDuration)
        {
            FinishFlip(verticalVelocity, currentSpeed * 0.6f);
        }
    }

    bool CanResumeSprint() => input.move.sqrMagnitude > 0.04f && input.sprint
        && (thirdPerson.ExternalSprintBlocker == null || !thirdPerson.ExternalSprintBlocker());

    bool HasLandingSurfaceSupport()
    {
        Vector3 rayStart = transform.position + Vector3.up * 0.18f;
        bool underCenter = Physics.Raycast(rayStart, Vector3.down, out RaycastHit underHit, 0.30f, thirdPerson.GroundLayers, QueryTriggerInteraction.Ignore)
                        && underHit.normal.y >= 0.70f;
        if (!underCenter)
            return false;

        Vector3 aheadStart = rayStart + flightDir * (controller.radius + 0.30f);
        return Physics.Raycast(aheadStart, Vector3.down, out RaycastHit aheadHit, 0.35f, thirdPerson.GroundLayers, QueryTriggerInteraction.Ignore)
            && aheadHit.normal.y >= 0.70f;
    }

    void StepEarlyLandingCatchup(float step)
    {
        elapsed += step * CatchupSpeedBoost;
        airElapsed += step * CatchupSpeedBoost;
        float t = Mathf.Clamp01(airElapsed / activeDuration);
        variation.lastProgress = FlipProgress;

        float brakeTarget = input.move.sqrMagnitude > 0.04f
            ? (CanResumeSprint() ? thirdPerson.SprintSpeed * 0.85f : thirdPerson.MoveSpeed * 0.65f)
            : 0f;
        currentSpeed = Mathf.Lerp(currentSpeed, brakeTarget, 1f - Mathf.Exp(-20f * step));
        verticalVelocity = controller.isGrounded ? -2f : verticalVelocity + activeGravity * step;
        controller.Move(flightDir * (currentSpeed * step) + Vector3.up * (verticalVelocity * step));

        if (t >= EarlyLandingMinProgress || airElapsed >= activeDuration)
        {
            bool grounded = controller.isGrounded;
            float maxExitSpeed = CanResumeSprint() ? thirdPerson.SprintSpeed : thirdPerson.MoveSpeed;
            float exitSpeed = grounded ? Mathf.Min(currentSpeed, maxExitSpeed) : currentSpeed * 0.6f;
            float exitVert = grounded ? -2f : verticalVelocity;
            FinishFlip(exitVert, exitSpeed);
        }
    }

    void TryStepOntoLedge(float step)
    {
        float checkSpan = Mathf.Min(MaxLedgeVaultClearance, remainingVaultLift);
        if (checkSpan <= 0.02f)
            return;

        // Пока естественный подъём прыжка ещё высокий, не накладываем подъём раньше времени — ждём кромки или вершины дуги.
        if (verticalVelocity > 2.2f)
            checkSpan = Mathf.Min(checkSpan, 0.20f);

        float probeDist = controller.radius + 0.18f;
        float wallClearTopY = transform.position.y + checkSpan + 0.04f;
        Vector3 selfClear = new(transform.position.x, wallClearTopY, transform.position.z);
        Vector3 farClear = selfClear + flightDir * (probeDist + 0.08f);

        // Строгая горизонтальная линия выше проверяемого порога (без нижней полусферы, чтобы не цеплять край самой стены).
        if (Physics.Linecast(selfClear, farClear, thirdPerson.GroundLayers, QueryTriggerInteraction.Ignore))
            return;

        // SphereCast вниз с запасом по высоте уверенно находит даже тонкие 1-воксельные (0,226 м) парапеты и косые углы.
        const float sphereR = 0.18f;
        const float dropBuffer = 0.22f;
        Vector3 downOrigin = new Vector3(transform.position.x + flightDir.x * (controller.radius + 0.08f), wallClearTopY + dropBuffer, transform.position.z + flightDir.z * (controller.radius + 0.08f));
        if (!Physics.SphereCast(downOrigin, sphereR, Vector3.down, out RaycastHit hit, dropBuffer + checkSpan + 0.04f, thirdPerson.GroundLayers, QueryTriggerInteraction.Ignore))
            return;
        if (hit.normal.y < 0.45f)
            return;

        float neededLift = hit.point.y - transform.position.y;
        if (neededLift <= 0.01f || neededLift > checkSpan)
            return;

        Vector3 destCapBottom = new(hit.point.x, hit.point.y + controller.radius + 0.04f, hit.point.z);
        Vector3 destCapTop = new(hit.point.x, hit.point.y + controller.height - controller.radius, hit.point.z);
        if (Physics.CheckCapsule(destCapBottom, destCapTop, controller.radius * 0.88f, thirdPerson.GroundLayers, QueryTriggerInteraction.Ignore))
            return;

        float dyLift = Mathf.Min(neededLift + 0.04f, LedgeLiftSpeed * step);
        remainingVaultLift = Mathf.Max(0f, remainingVaultLift - dyLift);
        verticalVelocity = Mathf.Clamp(verticalVelocity, 0f, 1.5f);
        controller.Move(Vector3.up * dyLift + flightDir * (Mathf.Max(currentSpeed, 3.6f) * step));
    }

    void LateUpdate()
    {
        if (health.IsDead || health.KnockedDown)
        {
            variation.blend = 0f;
            return;
        }

        if (IsFlipping)
        {
            variation.blend = 1f;
            variation.lastProgress = FlipProgress;
        }
        else if (variation.blend > 0f)
        {
            variation.blend = Mathf.MoveTowards(variation.blend, 0f, Time.deltaTime * 10f);
            if (activeTotalDuration > 0f)
                variation.lastProgress = Mathf.Clamp01(variation.lastProgress + Time.deltaTime / activeTotalDuration);
        }

        float amount = animNoiseAmount * variation.blend;
        if (amount <= 0.001f)
            return;

        ApplyFlipAnimationNoise(variation.lastProgress, amount);
    }

    void PrepareFlipVariation(FlipKind kind)
    {
        bool triggerSwap = Random.value < legSwapChance;
        float swapDir = Random.value < 0.5f ? 1f : -1f;
        float scissorAmp = kind switch
        {
            FlipKind.AerialSide or FlipKind.FrontLayout => 11f,
            FlipKind.FrontTwist => 7f,
            _ => 13.5f,
        };
        float crossAmp = kind switch
        {
            FlipKind.AerialSide or FlipKind.FrontLayout => 9f,
            FlipKind.FrontTwist => 5f,
            _ => 11f,
        };
        float torsoScale = kind == FlipKind.FrontTwist ? 0.55f : 1f;
        bool leftLooser = Random.value < 0.5f;

        variation = new FlipVariation
        {
            kind = kind,
            seedL = Random.Range(10f, 900f) + 0.37f,
            seedR = Random.Range(10f, 900f) + 0.73f,
            seedTorso = Random.Range(10f, 900f) + 0.19f,
            noiseFreq = Random.Range(2.4f, 3.8f),
            scissorStaticDeg = triggerSwap ? swapDir * Random.Range(scissorAmp * 0.55f, scissorAmp) : Random.Range(-6f, 6f),
            scissorCrossDeg = triggerSwap ? (Random.value < 0.7f ? swapDir : -swapDir) * Random.Range(crossAmp * 0.55f, crossAmp) : Random.Range(-5f, 5f),
            crossPhaseRad = Random.Range(-0.7f, 0.7f),
            kneeBiasL = ResolveLegKneeBias(kind, triggerSwap, leftLooser),
            kneeBiasR = ResolveLegKneeBias(kind, triggerSwap, !leftLooser),
            spreadBiasL = Random.Range(-3f, 8f) * torsoScale,
            spreadBiasR = Random.Range(-3f, 8f) * torsoScale,
            torsoRollBias = Random.Range(-5f, 5f) * torsoScale,
            torsoYawBias = Random.Range(-5f, 5f) * torsoScale,
            lastProgress = 0f,
            blend = 1f,
        };
    }

    static float ResolveLegKneeBias(FlipKind kind, bool swap, bool primaryLoose)
    {
        if (kind == FlipKind.CompactSide)
            return primaryLoose ? Random.Range(-10f, 12f) : Random.Range(-10f, 8f);
        if (kind == FlipKind.FrontScissor)
            return primaryLoose ? Random.Range(-4f, 10f) : Random.Range(-6f, 6f);
        if (!swap)
            return Random.Range(-4f, 6f);
        return primaryLoose ? Random.Range(6f, 13f) : Random.Range(-4f, 3f);
    }

    void ApplyFlipAnimationNoise(float t, float amount)
    {
        // Огибающая плавно поднимается сразу после отрыва носков от пола (toe-off) и затухает к 0 перед касанием земли,
        // чтобы наземная опора на толчке и приземлении оставалась точной, без провала стоп в пол.
        float takeoffNorm = activeTotalDuration > 0f ? activeTakeoff / activeTotalDuration : 0f;
        float env = SmoothStep01(takeoffNorm + 0.015f, takeoffNorm + 0.14f, t) * (1f - SmoothStep01(0.70f, 0.88f, t)) * amount;
        if (env <= 0.001f)
            return;

        float airEnv = env * (1f - SmoothStep01(0.58f, 0.82f, t));
        float aimDamp = shooter.Aiming ? 0.25f : 1f;

        Vector3 pelvisRight = (rightThigh.position - leftThigh.position).normalized;
        Vector3 torsoUp = (chest.position - hips.position).normalized;
        Vector3 pelvisFwd = Vector3.Cross(pelvisRight, torsoUp).normalized;

        float nHipsRoll = SignedPerlin(variation.seedTorso, t, variation.noiseFreq, 1.3f);
        float nHipsYaw = SignedPerlin(variation.seedTorso, t, variation.noiseFreq, 4.7f);
        float hipsRoll = (variation.torsoRollBias * 0.45f + nHipsRoll * 4.5f) * env * aimDamp;
        float hipsYaw = (variation.torsoYawBias * 0.45f + nHipsYaw * 4.5f) * env * aimDamp;
        hips.rotation = Quaternion.AngleAxis(hipsRoll, pelvisFwd)
                      * Quaternion.AngleAxis(hipsYaw, torsoUp)
                      * hips.rotation;

        pelvisRight = (rightThigh.position - leftThigh.position).normalized;
        torsoUp = (chest.position - hips.position).normalized;
        pelvisFwd = Vector3.Cross(pelvisRight, torsoUp).normalized;

        float sPitch = SignedPerlin(variation.seedTorso, t, variation.noiseFreq, 9.1f) * 5.0f * env * aimDamp;
        float sYaw = (variation.torsoYawBias * 0.55f + SignedPerlin(variation.seedTorso, t, variation.noiseFreq, 13.7f) * 4.5f) * env * aimDamp;
        float sRoll = (variation.torsoRollBias * 0.55f + SignedPerlin(variation.seedTorso, t, variation.noiseFreq, 17.3f) * 4.0f) * env * aimDamp;
        spine.rotation = Quaternion.AngleAxis(sRoll, pelvisFwd)
                       * Quaternion.AngleAxis(sYaw, torsoUp)
                       * Quaternion.AngleAxis(sPitch, pelvisRight)
                       * spine.rotation;

        float cPitch = SignedPerlin(variation.seedTorso, t, variation.noiseFreq, 21.9f) * 4.0f * env * aimDamp;
        float cYaw = SignedPerlin(variation.seedTorso, t, variation.noiseFreq, 25.4f) * 4.0f * env * aimDamp;
        chest.rotation = Quaternion.AngleAxis(cYaw, torsoUp)
                       * Quaternion.AngleAxis(cPitch, pelvisRight)
                       * chest.rotation;

        float hPitch = SignedPerlin(variation.seedTorso, t, variation.noiseFreq, 31.1f) * 5.5f * env * aimDamp;
        float hYaw = SignedPerlin(variation.seedTorso, t, variation.noiseFreq, 35.8f) * 6.0f * env * aimDamp;
        head.rotation = Quaternion.AngleAxis(hYaw, torsoUp)
                      * Quaternion.AngleAxis(hPitch, pelvisRight)
                      * head.rotation;

        // Динамические «ножницы» (перехлёст + устойчивый сдвиг) меняют взаимное положение ног как между прыжками, так и в полёте.
        float crossWave = Mathf.Sin(((t - 0.10f) / 0.72f) * (2f * Mathf.PI) + variation.crossPhaseRad);
        float noiseSwingL = SignedPerlin(variation.seedL, t, variation.noiseFreq, 2.5f) * 6.5f;
        float noiseSwingR = SignedPerlin(variation.seedR, t, variation.noiseFreq, 2.5f) * 6.5f;
        float scissor = variation.scissorStaticDeg + variation.scissorCrossDeg * crossWave;
        float swingLeft = (-scissor + noiseSwingL) * env;
        float swingRight = (scissor + noiseSwingR) * env;

        // Ограничиваем сведение бёдер внутрь (-2,5°), чтобы ноги никогда не пересекали друг друга при махах.
        float spreadL = Mathf.Max(-2.5f, variation.spreadBiasL + SignedPerlin(variation.seedL, t, variation.noiseFreq, 8.2f) * 5.5f) * env;
        float spreadR = Mathf.Max(-2.5f, variation.spreadBiasR + SignedPerlin(variation.seedR, t, variation.noiseFreq, 8.2f) * 5.5f) * env;
        // Положительный угол вокруг +pelvisFwd отводит правую ногу наружу (+X) и левую — при минусовом (-X).
        leftThigh.rotation = Quaternion.AngleAxis(-spreadL, pelvisFwd)
                           * Quaternion.AngleAxis(swingLeft, pelvisRight)
                           * leftThigh.rotation;
        rightThigh.rotation = Quaternion.AngleAxis(spreadR, pelvisFwd)
                            * Quaternion.AngleAxis(swingRight, pelvisRight)
                            * rightThigh.rotation;

        float kneeDeltaL = (variation.kneeBiasL + SignedPerlin(variation.seedL, t, variation.noiseFreq, 15.1f) * 7f) * env;
        float kneeDeltaR = (variation.kneeBiasR + SignedPerlin(variation.seedR, t, variation.noiseFreq, 15.1f) * 7f) * env;
        float maxKnee = variation.kind switch
        {
            FlipKind.CompactSide => 142f,
            FlipKind.FrontScissor => 56f,
            FlipKind.Back => 36f,
            FlipKind.FrontTwist => 32f,
            _ => 30f,
        };
        ApplySafeKneeDelta(leftThigh, leftShin, leftFoot, pelvisRight, kneeDeltaL, maxKnee);
        ApplySafeKneeDelta(rightThigh, rightShin, rightFoot, pelvisRight, kneeDeltaR, maxKnee);

        if (airEnv > 0.001f)
        {
            float footL = SignedPerlin(variation.seedL, t, variation.noiseFreq, 23.4f) * 11f * airEnv;
            float footR = SignedPerlin(variation.seedR, t, variation.noiseFreq, 23.4f) * 11f * airEnv;
            leftFoot.rotation = Quaternion.AngleAxis(footL, pelvisRight) * leftFoot.rotation;
            rightFoot.rotation = Quaternion.AngleAxis(footR, pelvisRight) * rightFoot.rotation;
        }
    }

    static void ApplySafeKneeDelta(Transform thigh, Transform shin, Transform foot, Vector3 pelvisRight, float deltaDeg, float maxKneeDeg)
    {
        Vector3 upper = (shin.position - thigh.position).normalized;
        Vector3 lower = (foot.position - shin.position).normalized;
        float current = Vector3.Angle(upper, lower);
        float target = Mathf.Clamp(current + deltaDeg, 6f, maxKneeDeg);
        float step = target - current;
        if (Mathf.Abs(step) < 0.01f)
            return;

        Vector3 bendAxis = Vector3.Cross(upper, lower);
        bendAxis = bendAxis.sqrMagnitude < 1e-4f ? pelvisRight : bendAxis.normalized;
        if (Vector3.Dot(bendAxis, pelvisRight) < 0f)
            bendAxis = -bendAxis;
        shin.rotation = Quaternion.AngleAxis(step, bendAxis) * shin.rotation;
    }

    static float SmoothStep01(float edge0, float edge1, float x)
    {
        float t = Mathf.Clamp01((x - edge0) / (edge1 - edge0));
        return t * t * (3f - 2f * t);
    }

    static float SignedPerlin(float seed, float t, float freq, float offset)
    {
        float raw = Mathf.PerlinNoise(seed + offset, t * freq + offset * 0.13f);
        return Mathf.Clamp((raw * 2f - 1f) * 1.35f, -1f, 1f);
    }

    void FinishFlip(float exitVerticalVelocity, float exitHorizontalSpeed)
    {
        IsFlipping = false;
        IsAerialFlip = false;
        IsBackFlip = false;
        IsFrontFlip = false;
        IsTwistingFlip = false;
        FrontFlipVariantIndex = -1;
        hasLaunched = false;
        earlyLanded = false;
        FlipSide = 0;
        nextFlipAllowed = Time.time + cooldown;
        animator.SetFloat(SideFlipSpeedId, CurrentSpeedScale);
        animator.SetBool(SideFlippingId, false);
        thirdPerson.EndExternalMotion(exitVerticalVelocity, exitHorizontalSpeed);
    }

    void CancelFlip()
    {
        IsFlipping = false;
        IsAerialFlip = false;
        IsBackFlip = false;
        IsFrontFlip = false;
        IsTwistingFlip = false;
        FrontFlipVariantIndex = -1;
        hasLaunched = false;
        earlyLanded = false;
        FlipSide = 0;
        variation.blend = 0f;
        if (animator.enabled)
        {
            animator.SetFloat(SideFlipSpeedId, CurrentSpeedScale);
            animator.SetBool(SideFlippingId, false);
        }
        for (int i = 0; i < whooshVoices.Length; i++)
            whooshVoices[i].Stop();
        thirdPerson.EndExternalMotion(0f, 0f);
    }

    static bool TryGetFlipCommand(Vector2 move, out int forwardBack, out int side)
    {
        // W + Space -> переднее сальто (Layout/Scissor/Twist), S + Space -> заднее сальто,
        // стрейф A/D + Space -> боковое сальто; диагональный бег остаётся обычным прыжком.
        if (Mathf.Abs(move.y) > 0.5f && Mathf.Abs(move.x) <= Mathf.Abs(move.y) * 0.45f)
        {
            forwardBack = move.y > 0f ? 1 : -1;
            side = 0;
            return true;
        }
        if (Mathf.Abs(move.x) > 0.5f && Mathf.Abs(move.y) <= Mathf.Abs(move.x) * 0.45f)
        {
            forwardBack = 0;
            side = move.x < 0f ? -1 : 1;
            return true;
        }
        forwardBack = 0;
        side = 0;
        return false;
    }

#if UNITY_EDITOR
    void OnValidate()
    {
        if (!Application.isPlaying)
            return;

        if (IsEditingPrefab(gameObject))
        {
            // При перестройке раскладки окон Editor (например, разворачивание вкладки Game двойным кликом)
            // Unity повторно вызывает OnValidate у загруженных в память префабов: применяем значения к сцене
            // только если поля на ассете префаба действительно изменились, не перетирая scene overrides (0,9 и т.д.).
            bool inStage = UnityEditor.SceneManagement.PrefabStageUtility.GetPrefabStage(gameObject) != null;
            foreach (var live in FindObjectsByType<SurvivorAcrobatics>(FindObjectsInactive.Include))
            {
                if (live == this || IsEditingPrefab(live.gameObject))
                    continue;
                if (inStage)
                {
                    live.CopyTuningFrom(this);
                    live.CachePrefabSpeeds();
                }
                else
                {
                    live.SyncFromChangedPrefabAsset();
                }
            }
            return;
        }

        if (animator != null)
            animator.SetFloat(SideFlipSpeedId, CurrentSpeedScale);
    }

    static bool IsEditingPrefab(GameObject go) =>
        UnityEditor.EditorUtility.IsPersistent(go)
        || UnityEditor.SceneManagement.PrefabStageUtility.GetPrefabStage(go) != null;

    void CopyTuningFrom(SurvivorAcrobatics src) =>
        ApplyChangedAssetTuning(src, new CachedTuning
        {
            playbackSpeed = float.NaN, takeoffDuration = float.NaN, flipDuration = float.NaN, flipHeight = float.NaN, flipGravity = float.NaN,
            flipSpeed = float.NaN, aerialDuration = float.NaN, aerialHeight = float.NaN, aerialGravity = float.NaN,
            aerialSpeed = float.NaN, backDuration = float.NaN, backHeight = float.NaN, backGravity = float.NaN,
            backSpeed = float.NaN, frontDuration = float.NaN, frontHeight = float.NaN, frontGravity = float.NaN,
            frontSpeed = float.NaN, minAirTime = float.NaN, cooldown = float.NaN, jumpBufferTime = float.NaN,
            animNoiseAmount = float.NaN, legSwapChance = float.NaN,
        });

    void ApplyChangedAssetTuning(SurvivorAcrobatics src, CachedTuning prev)
    {
        if (!Mathf.Approximately(src.playbackSpeed, prev.playbackSpeed)) playbackSpeed = src.playbackSpeed;
        if (!Mathf.Approximately(src.takeoffDuration, prev.takeoffDuration)) takeoffDuration = src.takeoffDuration;
        if (!Mathf.Approximately(src.flipDuration, prev.flipDuration)) flipDuration = src.flipDuration;
        if (!Mathf.Approximately(src.flipHeight, prev.flipHeight)) flipHeight = src.flipHeight;
        if (!Mathf.Approximately(src.flipGravity, prev.flipGravity)) flipGravity = src.flipGravity;
        if (!Mathf.Approximately(src.flipSpeed, prev.flipSpeed)) flipSpeed = src.flipSpeed;
        if (!Mathf.Approximately(src.aerialDuration, prev.aerialDuration)) aerialDuration = src.aerialDuration;
        if (!Mathf.Approximately(src.aerialHeight, prev.aerialHeight)) aerialHeight = src.aerialHeight;
        if (!Mathf.Approximately(src.aerialGravity, prev.aerialGravity)) aerialGravity = src.aerialGravity;
        if (!Mathf.Approximately(src.aerialSpeed, prev.aerialSpeed)) aerialSpeed = src.aerialSpeed;
        if (!Mathf.Approximately(src.backDuration, prev.backDuration)) backDuration = src.backDuration;
        if (!Mathf.Approximately(src.backHeight, prev.backHeight)) backHeight = src.backHeight;
        if (!Mathf.Approximately(src.backGravity, prev.backGravity)) backGravity = src.backGravity;
        if (!Mathf.Approximately(src.backSpeed, prev.backSpeed)) backSpeed = src.backSpeed;
        if (!Mathf.Approximately(src.frontDuration, prev.frontDuration)) frontDuration = src.frontDuration;
        if (!Mathf.Approximately(src.frontHeight, prev.frontHeight)) frontHeight = src.frontHeight;
        if (!Mathf.Approximately(src.frontGravity, prev.frontGravity)) frontGravity = src.frontGravity;
        if (!Mathf.Approximately(src.frontSpeed, prev.frontSpeed)) frontSpeed = src.frontSpeed;
        if (!Mathf.Approximately(src.minAirTime, prev.minAirTime)) minAirTime = src.minAirTime;
        if (!Mathf.Approximately(src.cooldown, prev.cooldown)) cooldown = src.cooldown;
        if (!Mathf.Approximately(src.jumpBufferTime, prev.jumpBufferTime)) jumpBufferTime = src.jumpBufferTime;
        if (!Mathf.Approximately(src.animNoiseAmount, prev.animNoiseAmount)) animNoiseAmount = src.animNoiseAmount;
        if (!Mathf.Approximately(src.legSwapChance, prev.legSwapChance)) legSwapChance = src.legSwapChance;
        if (animator != null)
            animator.SetFloat(SideFlipSpeedId, CurrentSpeedScale);
    }

    void CachePrefabSpeeds()
    {
        cachedAssetTunings = new CachedTuning[PrefabAssetPaths.Length];
        for (int i = 0; i < PrefabAssetPaths.Length; i++)
        {
            var go = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(PrefabAssetPaths[i]);
            var ac = go != null ? go.GetComponent<SurvivorAcrobatics>() : null;
            cachedAssetTunings[i] = CachedTuning.From(ac != null ? ac : this);
        }
    }

    void SyncFromChangedPrefabAsset()
    {
        if (IsEditingPrefab(gameObject))
            return;
        if (cachedAssetTunings == null)
        {
            CachePrefabSpeeds();
            return;
        }
        for (int i = 0; i < PrefabAssetPaths.Length; i++)
        {
            var go = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(PrefabAssetPaths[i]);
            var ac = go != null ? go.GetComponent<SurvivorAcrobatics>() : null;
            if (ac == null)
                continue;
            var current = CachedTuning.From(ac);
            if (current.SameAs(cachedAssetTunings[i]))
                continue;
            ApplyChangedAssetTuning(ac, cachedAssetTunings[i]);
            CachePrefabSpeeds();
            return;
        }
    }
#endif
}
