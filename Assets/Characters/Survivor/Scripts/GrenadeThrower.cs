using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Random = UnityEngine.Random;

/// <summary>
/// Бросок гранаты с полноценными Humanoid-анимациями (доставание, выдёргивание чеки, прицельное удержание,
/// силовой бросок и высокий бросок навесом), реквизитом гранаты и отделяемой чекой в руках, живой
/// траекторией прицела при удержании G и пространственным звуком.
/// Игрок: короткое нажатие G / правого бампера — быстрый бросок по камере; удержание — прицел с дугой
/// падения и бросок при отпускании. Бот (ShooterBot) зовёт ThrowAt(target, high): скорость считается по
/// баллистике из реальной точки выпуска в кисти на кульминации замаха.
/// Запас — гранаты в рюкзаке Supply (на вылазке ставит RaidDirector); нет рюкзака — гранаты без счёта.
/// Компонент, анимации, реквизит и звуки настраивает Tools/Unity/SetupGrenade.cs.
/// </summary>
[DefaultExecutionOrder(95)]
[RequireComponent(typeof(Animator), typeof(CharacterHealth), typeof(SurvivorShooter))]
public class GrenadeThrower : MonoBehaviour
{
    static readonly int PrepareTriggerId = Animator.StringToHash("GrenadePrepare");
    static readonly int ThrowTriggerId = Animator.StringToHash("GrenadeThrow");
    static readonly int HoldingBoolId = Animator.StringToHash("GrenadeHolding");
    static readonly int ActiveBoolId = Animator.StringToHash("GrenadeActive");
    static readonly int LobBoolId = Animator.StringToHash("GrenadeLob");
    static readonly int SpeedFloatId = Animator.StringToHash("GrenadeSpeed");

    const float PrepareDuration = 0.30f;
    const float OverhandDuration = 0.567f;
    const float LobDuration = 0.600f;
    const float OverhandReleaseFraction = 0.206f; // кадр 7 / 34
    const float LobReleaseFraction = 0.250f;      // кадр 9 / 36
    const float PinPullFraction = 0.42f;          // кадр ~8 / 18
    const float PinDropFraction = 0.85f;
    const float LobPitchThreshold = 0.36f;        // > ~21° вверх -> высокий бросок навесом
    const int ArcMaxPoints = 40;
    const float ArcStepTime = 0.055f;

    [SerializeField] Grenade grenadePrefab;
    [Tooltip("Скорость гранаты при броске, м/с")]
    [SerializeField] float throwSpeed = 16f;
    [Tooltip("Игрок: к броску по камере добавляется столько м/с вверх, чтобы граната летела дугой")]
    [SerializeField] float throwLift = 4f;
    [Tooltip("Сколько секунд после броска нельзя бросить следующую")]
    [SerializeField] float cooldown = 1f;
    [Tooltip("Резервное смещение точки броска впереди груди, м")]
    [SerializeField] float forwardOffset = 0.5f;
    [Tooltip("Скорость переворота и шага во время удержания/замаха гранаты")]
    [Range(0.4f, 1f)] [SerializeField] float moveSpeedScale = 0.90f;
    [Tooltip("Скорость воспроизведения анимации броска")]
    [Range(0.5f, 1.5f)] [SerializeField] float playbackSpeed = 1f;

    [Header("Реквизит и VFX прицела")]
    [Tooltip("Префаб двухчастной гранаты в руке (GrenadeBody + GrenadePinRing)")]
    [SerializeField] GameObject propPrefab;
    [Tooltip("Материал искр при выдёргивании чеки (Game Tactick/Grenade VFX)")]
    [SerializeField] Material sparkMaterial;
    [Tooltip("Материал пунктирной дуги при удержании G (Game Tactick/Grenade VFX)")]
    [SerializeField] Material aimArcMaterial;
    [Tooltip("Материал кольца радиуса поражения на точке падения (Game Tactick/Grenade VFX)")]
    [SerializeField] Material aimRingMaterial;

    [Header("Звук броска")]
    [SerializeField] GameAudioSettings audioSettings;
    [SerializeField] AudioClip[] pinClips;
    [SerializeField] AudioClip[] throwClips;

    enum Phase { Idle, Preparing, Holding, Throwing }

    Animator animator;
    CharacterHealth health;
    SurvivorShooter shooter;
    SurvivorMedkit medkit;
    SurvivorAcrobatics acrobatics;
    Collider[] ownColliders;
    Transform cam;
    Transform spine, chest, leftHand, rightHand;

    Transform propRoot;
    Transform pinRing;
    Vector3 pinRestLocalPos;
    Quaternion pinRestLocalRot;
    Vector3 leftPinLocalPos;
    Quaternion leftPinLocalRot;
    ParticleSystem pinGlint;
    AudioSource actionAudio;
    LineRenderer aimArcLine;
    Transform aimRing;
    Renderer aimRingRenderer;
    readonly Vector3[] arcPoints = new Vector3[ArcMaxPoints];
    static RaycastHit[] ArcHits = new RaycastHit[16];

    Phase phase;
    float elapsed;
    float nextThrow;
    float armBlend;
    float holsterBlend;
    float aimCameraBlend;
    bool holdInput;
    bool isBotThrow;
    bool botHighArc;
    Vector3 botTarget;
    bool useLob;
    bool pinPulled;
    bool pinDropped;
    bool whooshPlayed;
    bool released;
    float throwYaw;
    int lastClipIdx = -1;

    /// <summary>Нажат бросок (игрок); Update сбрасывает</summary>
    public bool ThrowInput { get; set; }
    /// <summary>Откуда берутся гранаты. null — без счёта</summary>
    public Backpack Supply { get; set; }
    /// <summary>Радиус, в котором граната задевает персонажей: бот не бросает её под ноги союзникам</summary>
    public float BlastRadius => grenadePrefab.RadiusFor(shooter.Bonuses);
    public float ThrowSpeed => throwSpeed;
    /// <summary>Идёт ли сейчас анимация подготовки, прицеливания или броска гранаты</summary>
    public bool IsActive => phase != Phase.Idle;
    /// <summary>Удерживает ли игрок гранату с прицелом траектории</summary>
    public bool IsHolding => phase == Phase.Holding;
    /// <summary>Доля отпускания оружейного IK рук для SurvivorShooter</summary>
    public float ArmBlend => armBlend;
    /// <summary>Доля убирания оружия на спину для SurvivorShooter</summary>
    public float HolsterBlend => holsterBlend;
    /// <summary>Лёгкий подъезд камеры к плечу при прицельном удержании гранаты</summary>
    public float AimCameraBlend => aimCameraBlend;
    /// <summary>Множитель скорости шага во время броска</summary>
    public float MoveSpeedScale => IsActive ? moveSpeedScale : 1f;

    public bool CanThrow => phase == Phase.Idle && enabled && !health.IsDead && !health.KnockedDown &&
                            Time.time >= nextThrow &&
                            (Supply == null || Supply.Contents[ItemId.Grenade] > 0) &&
                            (acrobatics == null || !acrobatics.IsFlipping);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => Array.Clear(ArcHits, 0, ArcHits.Length);

    void Awake()
    {
        animator = GetComponent<Animator>();
        health = GetComponent<CharacterHealth>();
        shooter = GetComponent<SurvivorShooter>();
        medkit = GetComponent<SurvivorMedkit>();
        acrobatics = GetComponent<SurvivorAcrobatics>();
        ownColliders = GetComponentsInChildren<Collider>(true);

        spine = animator.GetBoneTransform(HumanBodyBones.Spine);
        chest = animator.GetBoneTransform(HumanBodyBones.Chest);
        leftHand = animator.GetBoneTransform(HumanBodyBones.LeftHand);
        rightHand = animator.GetBoneTransform(HumanBodyBones.RightHand);

        BuildProp();
        BuildAudio();
        if (!shooter.BotControlled)
            BuildAimPreview();
    }

    void Start()
    {
        cam = Camera.main.transform;
    }

    void OnDestroy()
    {
        if (propRoot != null)
            Destroy(propRoot.gameObject);
        if (pinRing != null)
            Destroy(pinRing.gameObject);
        if (aimArcLine != null)
            Destroy(aimArcLine.gameObject);
        if (aimRing != null)
            Destroy(aimRing.gameObject);
    }

    void OnDisable()
    {
        holdInput = false;
        ThrowInput = false;
        ResetState();
    }

    // PlayerInput шлёт сообщение и выключенному компоненту: нажатие, пока персонаж лежит, не копится до подъёма
    void OnGrenade(InputValue value)
    {
        if (!enabled || shooter.BotControlled)
            return;
        if (value.isPressed)
        {
            if (LoopGui.ModalOpen || SettingsMenu.IsOpen || ArenaLoadingScreen.IsShown || Time.timeScale == 0f)
                return;
            if (RaidDirector.Current != null && (!RaidDirector.Current.IsPlaying || RaidDirector.Current.InventoryOpen))
                return;
            holdInput = true;
            ThrowInput = true;
        }
        else
        {
            holdInput = false;
        }
    }

    /// <summary>
    /// Бросить в точку target. high — навесом (через укрытие), иначе низкой дугой. Точка дальше, чем долетает
    /// граната, — бросок под 45°, граната падает с недолётом. Возвращает, начат ли бросок.
    /// </summary>
    public bool ThrowAt(Vector3 target, bool high)
    {
        if (!CanThrow)
            return false;
        BeginThrow(bot: true, target: target, high: high);
        return true;
    }

    /// <summary>Мгновенный сброс состояния броска (возрождение, смерть, отключение).</summary>
    public void ResetState()
    {
        phase = Phase.Idle;
        elapsed = 0f;
        armBlend = 0f;
        holsterBlend = 0f;
        aimCameraBlend = 0f;
        released = false;
        pinPulled = false;
        pinDropped = false;
        whooshPlayed = false;
        if (animator.enabled)
        {
            animator.SetBool(ActiveBoolId, false);
            animator.SetBool(HoldingBoolId, false);
            animator.SetBool(LobBoolId, false);
        }
        HideProp();
        HideAimPreview();
    }

    void Update()
    {
        if (health.IsDead || health.KnockedDown)
        {
            ThrowInput = false;
            holdInput = false;
            if (IsActive)
                ResetState();
            return;
        }

        if (ThrowInput)
        {
            ThrowInput = false;
            if (!shooter.BotControlled && CanThrow &&
                !LoopGui.ModalOpen && !SettingsMenu.IsOpen && !ArenaLoadingScreen.IsShown && Time.timeScale > 0f &&
                (RaidDirector.Current == null || (RaidDirector.Current.IsPlaying && !RaidDirector.Current.InventoryOpen)))
            {
                BeginThrow(bot: false, target: default, high: false);
            }
        }

        float dt = Time.deltaTime;
        if (!IsActive)
        {
            armBlend = Mathf.MoveTowards(armBlend, 0f, 11f * dt);
            holsterBlend = Mathf.MoveTowards(holsterBlend, 0f, 10f * dt);
            aimCameraBlend = Mathf.MoveTowards(aimCameraBlend, 0f, 9f * dt);
            return;
        }

        if (acrobatics != null && acrobatics.IsFlipping)
        {
            ResetState();
            return;
        }

        // При открытии инвентаря/меню во время прицеливания отменяем подготовку до вылета гранаты
        if (!isBotThrow && !released && (LoopGui.ModalOpen || SettingsMenu.IsOpen || ArenaLoadingScreen.IsShown || Time.timeScale == 0f))
        {
            holdInput = false;
            ResetState();
            return;
        }

        StepThrow(dt);
        FaceThrowDirection(dt);
    }

    void LateUpdate()
    {
        if (!IsActive || health.IsDead || health.KnockedDown)
            return;

        // Поворачиваем позвоночник и грудь за вертикальным углом броска (чтобы бросок вверх на крышу или вниз со скалы совпадал с дугой)
        float pitch = ThrowPitchDegrees();
        float pitchWeight = armBlend;
        if (Mathf.Abs(pitch) > 0.25f && pitchWeight > 0.001f)
        {
            var axis = transform.right;
            spine.rotation = Quaternion.AngleAxis(pitch * 0.40f * pitchWeight, axis) * spine.rotation;
            chest.rotation = Quaternion.AngleAxis(pitch * 0.60f * pitchWeight, axis) * chest.rotation;
        }

        if (phase == Phase.Holding && !isBotThrow)
            UpdateAimPreview();
        else
            HideAimPreview();
    }

    void BeginThrow(bool bot, Vector3 target, bool high)
    {
        if (medkit != null && medkit.IsUsing)
            medkit.Cancel(playSound: !medkit.DoseApplied);

        isBotThrow = bot;
        botTarget = target;
        botHighArc = high;
        phase = Phase.Preparing;
        elapsed = 0f;
        pinPulled = false;
        pinDropped = false;
        whooshPlayed = false;
        released = false;
        useLob = bot ? high : (cam.forward.y > LobPitchThreshold);

        float speed = Mathf.Clamp(playbackSpeed, 0.5f, 1.5f);
        float maxWindup = (PrepareDuration + LobDuration * LobReleaseFraction) / speed;
        nextThrow = Time.time + Mathf.Max(cooldown, maxWindup + 0.1f);

        Vector3 flat = bot ? Flat(target - transform.position) : Flat(cam.forward);
        throwYaw = flat.sqrMagnitude > 1e-4f ? Quaternion.LookRotation(flat).eulerAngles.y : transform.eulerAngles.y;

        animator.SetFloat(SpeedFloatId, speed);
        animator.SetBool(ActiveBoolId, true);
        animator.SetBool(HoldingBoolId, false);
        animator.SetBool(LobBoolId, useLob);
        animator.ResetTrigger(ThrowTriggerId);
        animator.SetTrigger(PrepareTriggerId);

        ShowPropWithPin();
    }

    void StepThrow(float dt)
    {
        float speed = Mathf.Clamp(playbackSpeed, 0.5f, 1.5f);
        elapsed += dt * speed;

        if (phase == Phase.Preparing)
        {
            float t = Mathf.Clamp01(elapsed / PrepareDuration);
            armBlend = Mathf.MoveTowards(armBlend, Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / 0.24f)), 18f * dt);
            holsterBlend = Mathf.MoveTowards(holsterBlend, Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / 0.30f)), 16f * dt);
            // Во время быстрого броска камеру к плечу не сдвигаем — зум включается только после выхода в удержание
            aimCameraBlend = Mathf.MoveTowards(aimCameraBlend, 0f, 6f * dt);

            if (!pinPulled && t >= PinPullFraction)
                PullPin();
            if (!pinDropped && t >= PinDropFraction)
                DropPin();

            if (elapsed >= PrepareDuration)
            {
                if (!pinPulled)
                    PullPin();
                if (!pinDropped)
                    DropPin();

                if (!isBotThrow && holdInput)
                {
                    phase = Phase.Holding;
                    elapsed = 0f;
                    animator.SetBool(HoldingBoolId, true);
                }
                else
                {
                    EnterThrowingPhase();
                }
            }
            return;
        }

        if (phase == Phase.Holding)
        {
            armBlend = 1f;
            holsterBlend = 1f;
            aimCameraBlend = Mathf.MoveTowards(aimCameraBlend, 0.35f, 2.2f * dt);
            useLob = cam.forward.y > LobPitchThreshold;
            animator.SetBool(LobBoolId, useLob);

            if (!holdInput)
                EnterThrowingPhase();
            return;
        }

        // Phase.Throwing
        float duration = useLob ? LobDuration : OverhandDuration;
        float progress = Mathf.Clamp01(elapsed / duration);
        float releaseFraction = useLob ? LobReleaseFraction : OverhandReleaseFraction;

        if (!whooshPlayed && elapsed >= 0.025f)
        {
            whooshPlayed = true;
            PlayActionClip(throwClips, 0.92f);
        }

        if (!released && progress >= releaseFraction)
        {
            released = true;
            ReleaseGrenade();
        }

        float targetArm = progress > 0.68f ? Mathf.SmoothStep(1f, 0f, (progress - 0.68f) / 0.32f) : 1f;
        float targetHolster = progress > 0.60f ? Mathf.SmoothStep(1f, 0f, (progress - 0.60f) / 0.40f) : 1f;
        armBlend = Mathf.MoveTowards(armBlend, targetArm, 14f * dt);
        holsterBlend = Mathf.MoveTowards(holsterBlend, targetHolster, 12f * dt);
        aimCameraBlend = Mathf.MoveTowards(aimCameraBlend, 0f, 3.2f * dt);

        if (progress >= 1f)
            FinishThrow();
    }

    void EnterThrowingPhase()
    {
        phase = Phase.Throwing;
        elapsed = 0f;
        useLob = isBotThrow ? botHighArc : (cam.forward.y > LobPitchThreshold);
        animator.SetBool(HoldingBoolId, false);
        animator.SetBool(LobBoolId, useLob);
        animator.SetTrigger(ThrowTriggerId);
    }

    void FinishThrow()
    {
        phase = Phase.Idle;
        elapsed = 0f;
        animator.SetBool(ActiveBoolId, false);
        animator.SetBool(HoldingBoolId, false);
        HideProp();
        HideAimPreview();
    }

    void PullPin()
    {
        pinPulled = true;
        PlayActionClip(pinClips, 0.85f);
        if (pinRing != null)
        {
            if (pinGlint != null)
            {
                pinGlint.transform.position = pinRing.position;
                pinGlint.Emit(7);
            }
            pinRing.SetParent(leftHand, true);
            pinRing.SetLocalPositionAndRotation(leftPinLocalPos, leftPinLocalRot);
        }
    }

    void DropPin()
    {
        pinDropped = true;
        if (pinRing != null)
            pinRing.gameObject.SetActive(false);
    }

    void ReleaseGrenade()
    {
        if (Supply != null && Supply.Remove(ItemId.Grenade, 1) == 0)
        {
            HideProp();
            return;
        }

        Vector3 spawnPos = ResolveReleasePosition();
        Quaternion spawnRot = propRoot != null ? propRoot.rotation : Random.rotation;
        HideProp();

        Vector3 velocity = isBotThrow
            ? Ballistics.LaunchVelocity(botTarget - spawnPos, throwSpeed, botHighArc)
            : (cam.forward * throwSpeed + Vector3.up * throwLift);

        var grenade = Instantiate(grenadePrefab, spawnPos, spawnRot);
        grenade.Launch(health, velocity, ownColliders);
    }

    Vector3 ResolveReleasePosition()
    {
        Vector3 chestAnchor = health.Chest.position + Vector3.up * 0.16f;
        Vector3 desired = propRoot != null ? propRoot.position : ThrowOrigin();
        Vector3 delta = desired - chestAnchor;
        float dist = delta.magnitude;
        if (dist < 0.04f || dist > 1.35f)
            return ThrowOrigin();

        Vector3 dir = delta / dist;
        int count = PhysicsHits.Raycast(gameObject.scene.GetPhysicsScene(), chestAnchor, dir, dist + 0.07f, ~0, ref ArcHits);
        float nearest = float.MaxValue;
        for (int i = 0; i < count; i++)
        {
            var h = ArcHits[i];
            if (h.collider is CharacterController || Array.IndexOf(ownColliders, h.collider) >= 0)
                continue;
            if (h.distance < nearest)
                nearest = h.distance;
        }
        return nearest < dist + 0.06f ? chestAnchor + dir * Mathf.Max(0.05f, nearest - 0.06f) : desired;
    }

    Vector3 ThrowOrigin() => health.Chest.position + transform.forward * forwardOffset + Vector3.up * 0.2f;

    void FaceThrowDirection(float dt)
    {
        Vector3 flat = isBotThrow ? Flat(botTarget - transform.position) : Flat(cam.forward);
        if (flat.sqrMagnitude > 1e-4f)
            throwYaw = Mathf.LerpAngle(throwYaw, Quaternion.LookRotation(flat).eulerAngles.y, 1f - Mathf.Exp(-24f * dt));
        transform.rotation = Quaternion.Euler(0f, throwYaw, 0f);
    }

    float ThrowPitchDegrees()
    {
        if (isBotThrow)
        {
            Vector3 vel = Ballistics.LaunchVelocity(botTarget - ThrowOrigin(), throwSpeed, botHighArc);
            return -Mathf.Asin(Mathf.Clamp(vel.normalized.y, -0.8f, 0.85f)) * Mathf.Rad2Deg * 0.65f;
        }
        float raw = -Mathf.Asin(Mathf.Clamp(cam.forward.y, -0.8f, 0.85f)) * Mathf.Rad2Deg;
        return Mathf.Clamp(raw, -40f, 45f);
    }

    void UpdateAimPreview()
    {
        if (aimArcLine == null || aimRing == null)
            return;

        Vector3 start = propRoot != null ? propRoot.position : ThrowOrigin();
        Vector3 vel = cam.forward * throwSpeed + Vector3.up * throwLift;
        Vector3 g = Physics.gravity;
        var physics = gameObject.scene.GetPhysicsScene();

        int count = 1;
        arcPoints[0] = start;
        Vector3 pos = start;
        bool hasHit = false;
        RaycastHit impactHit = default;

        for (int step = 1; step < ArcMaxPoints; step++)
        {
            float t = step * ArcStepTime;
            Vector3 next = start + vel * t + 0.5f * g * (t * t);
            Vector3 seg = next - pos;
            float dist = seg.magnitude;
            if (dist > 0.001f)
            {
                int hits = PhysicsHits.Raycast(physics, pos, seg / dist, dist, ~0, ref ArcHits);
                float bestDist = float.MaxValue;
                for (int i = 0; i < hits; i++)
                {
                    var h = ArcHits[i];
                    if (h.collider is CharacterController || Array.IndexOf(ownColliders, h.collider) >= 0)
                        continue;
                    if (h.distance < bestDist)
                    {
                        bestDist = h.distance;
                        impactHit = h;
                        hasHit = true;
                    }
                }
                if (hasHit)
                {
                    arcPoints[count++] = impactHit.point;
                    break;
                }
            }
            arcPoints[count++] = next;
            pos = next;
        }

        aimArcLine.enabled = true;
        aimArcLine.positionCount = count;
        aimArcLine.SetPositions(arcPoints);

        if (hasHit)
        {
            aimRing.gameObject.SetActive(true);
            aimRing.SetPositionAndRotation(
                impactHit.point + impactHit.normal * 0.04f,
                Quaternion.LookRotation(-impactHit.normal));
            // На крутой стене рисуем компактный прицельный маркер отскока, чтобы не закрывать пол-экрана гигантским кругом
            bool flatLanding = impactHit.normal.y >= 0.50f;
            float diameter = flatLanding ? BlastRadius * 2f : Mathf.Min(BlastRadius * 2f, 1.6f);
            aimRing.localScale = new Vector3(diameter, diameter, 1f);
        }
        else
        {
            aimRing.gameObject.SetActive(false);
        }
    }

    void HideAimPreview()
    {
        if (aimArcLine != null && aimArcLine.enabled)
            aimArcLine.enabled = false;
        if (aimRing != null && aimRing.gameObject.activeSelf)
            aimRing.gameObject.SetActive(false);
    }

    void BuildProp()
    {
        if (propPrefab == null)
            return;

        var rMid = animator.GetBoneTransform(HumanBodyBones.RightMiddleProximal);
        var rIdx = animator.GetBoneTransform(HumanBodyBones.RightIndexProximal);
        var rLit = animator.GetBoneTransform(HumanBodyBones.RightLittleProximal);
        ComputeHandBasis(rightHand, rMid, rIdx, rLit, out var rMidPos, out var rThumb, out var rFingers, out var rPalm);

        var obj = Instantiate(propPrefab, rightHand);
        obj.name = "GrenadeHandProp";
        // +Y гранаты (запал) смотрит к большому пальцу, +X (скоба) прижата к ладони (-rPalm)
        var rot = Quaternion.LookRotation(Vector3.Cross(-rPalm, rThumb).normalized, rThumb);
        var pos = rMidPos + rPalm * 0.028f + rFingers * 0.004f;
        obj.transform.SetPositionAndRotation(pos, rot);
        obj.transform.localScale = Vector3.one;
        foreach (var col in obj.GetComponentsInChildren<Collider>(true))
            Destroy(col);
        propRoot = obj.transform;

        pinRing = FindChildRecursive(propRoot, "GrenadePinRing");
        if (pinRing != null)
        {
            pinRestLocalPos = pinRing.localPosition;
            pinRestLocalRot = pinRing.localRotation;
        }

        var lMid = animator.GetBoneTransform(HumanBodyBones.LeftMiddleProximal);
        var lIdx = animator.GetBoneTransform(HumanBodyBones.LeftIndexProximal);
        var lLit = animator.GetBoneTransform(HumanBodyBones.LeftLittleProximal);
        ComputeHandBasis(leftHand, lMid, lIdx, lLit, out var lMidPos, out var lThumb, out var lFingers, out var lPalm);
        Vector3 lWorldPin = lMidPos + lPalm * 0.018f + lFingers * 0.018f - lThumb * 0.004f;
        leftPinLocalPos = leftHand.InverseTransformPoint(lWorldPin);
        leftPinLocalRot = Quaternion.Inverse(leftHand.rotation) * Quaternion.LookRotation(lFingers, lPalm);

        if (sparkMaterial != null)
        {
            var glintGo = new GameObject("PinGlintVfx");
            glintGo.transform.SetParent(propRoot, false);
            pinGlint = glintGo.AddComponent<ParticleSystem>();
            pinGlint.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var gm = pinGlint.main;
            gm.playOnAwake = false;
            gm.duration = 0.2f;
            gm.loop = false;
            gm.startLifetime = new ParticleSystem.MinMaxCurve(0.10f, 0.20f);
            gm.startSpeed = new ParticleSystem.MinMaxCurve(0.4f, 1.3f);
            gm.startSize = new ParticleSystem.MinMaxCurve(0.015f, 0.032f);
            gm.startColor = new Color(1f, 0.85f, 0.45f, 1f);
            gm.simulationSpace = ParticleSystemSimulationSpace.World;
            gm.maxParticles = 12;
            var ge = pinGlint.emission;
            ge.rateOverTime = 0f;
            var gs = pinGlint.shape;
            gs.shapeType = ParticleSystemShapeType.Sphere;
            gs.radius = 0.015f;
            var gr = glintGo.GetComponent<ParticleSystemRenderer>();
            gr.sharedMaterial = sparkMaterial;
            gr.renderMode = ParticleSystemRenderMode.Billboard;
            gr.shadowCastingMode = ShadowCastingMode.Off;
            gr.receiveShadows = false;
        }

        HideProp();
    }

    void ComputeHandBasis(Transform hand, Transform mid, Transform idx, Transform lit,
        out Vector3 palmMid, out Vector3 thumb, out Vector3 fingers, out Vector3 palm)
    {
        fingers = (mid.position - hand.position).normalized;
        Vector3 thumbRaw = idx.position - lit.position;
        thumb = Vector3.ProjectOnPlane(thumbRaw, fingers).normalized;
        if (thumb.sqrMagnitude < 1e-4f)
            thumb = Vector3.ProjectOnPlane(transform.forward, fingers).normalized;
        Vector3 palmRaw = -transform.up;
        palm = Vector3.ProjectOnPlane(palmRaw, fingers);
        palm = Vector3.ProjectOnPlane(palm, thumb).normalized;
        if (palm.sqrMagnitude < 1e-4f)
            palm = Vector3.Cross(fingers, thumb).normalized;
        palmMid = Vector3.Lerp(hand.position, mid.position, 0.56f);
    }

    void ShowPropWithPin()
    {
        if (propRoot == null)
            return;
        propRoot.gameObject.SetActive(true);
        if (pinRing != null)
        {
            pinRing.SetParent(propRoot, false);
            pinRing.SetLocalPositionAndRotation(pinRestLocalPos, pinRestLocalRot);
            pinRing.gameObject.SetActive(true);
        }
    }

    void HideProp()
    {
        if (propRoot != null && propRoot.gameObject.activeSelf)
            propRoot.gameObject.SetActive(false);
        if (pinRing != null)
        {
            if (propRoot != null)
            {
                pinRing.SetParent(propRoot, false);
                pinRing.SetLocalPositionAndRotation(pinRestLocalPos, pinRestLocalRot);
            }
            if (pinRing.gameObject.activeSelf)
                pinRing.gameObject.SetActive(false);
        }
    }

    void BuildAudio()
    {
        var go = new GameObject("GrenadeActionAudio");
        go.transform.SetParent(transform, false);
        go.transform.localPosition = Vector3.up * 1.35f;
        actionAudio = go.AddComponent<AudioSource>();
        actionAudio.playOnAwake = false;
    }

    void PlayActionClip(AudioClip[] clips, float stageScale)
    {
        if (clips == null || clips.Length == 0)
            return;
        int idx = clips.Length == 1 ? 0 : Random.Range(0, clips.Length);
        if (clips.Length > 1 && idx == lastClipIdx)
            idx = (idx + 1) % clips.Length;
        lastClipIdx = idx;
        if (audioSettings != null)
            audioSettings.ConfigureGrenadeActionSource(actionAudio, !shooter.BotControlled, stageScale);
        actionAudio.PlayOneShot(clips[idx]);
    }

    void BuildAimPreview()
    {
        if (aimArcMaterial != null)
        {
            var arcGo = new GameObject("GrenadeAimArc");
            arcGo.layer = gameObject.layer;
            aimArcLine = arcGo.AddComponent<LineRenderer>();
            aimArcLine.useWorldSpace = true;
            aimArcLine.sharedMaterial = aimArcMaterial;
            aimArcLine.textureMode = LineTextureMode.Stretch;
            aimArcLine.alignment = LineAlignment.View;
            aimArcLine.widthMultiplier = 0.11f;
            aimArcLine.numCapVertices = 2;
            aimArcLine.numCornerVertices = 2;
            aimArcLine.shadowCastingMode = ShadowCastingMode.Off;
            aimArcLine.receiveShadows = false;
            var grad = new Gradient();
            grad.SetKeys(
                new[] { new GradientColorKey(new Color(1f, 0.78f, 0.30f), 0f), new GradientColorKey(new Color(1f, 0.56f, 0.18f), 1f) },
                new[] { new GradientAlphaKey(0.45f, 0f), new GradientAlphaKey(0.95f, 0.2f), new GradientAlphaKey(1f, 1f) });
            aimArcLine.colorGradient = grad;
            aimArcLine.enabled = false;
        }

        if (aimRingMaterial != null)
        {
            var ringGo = GameObject.CreatePrimitive(PrimitiveType.Quad);
            ringGo.name = "GrenadeAimRing";
            ringGo.layer = gameObject.layer;
            Destroy(ringGo.GetComponent<Collider>());
            aimRingRenderer = ringGo.GetComponent<Renderer>();
            aimRingRenderer.sharedMaterial = aimRingMaterial;
            aimRingRenderer.shadowCastingMode = ShadowCastingMode.Off;
            aimRingRenderer.receiveShadows = false;
            aimRing = ringGo.transform;
            aimRing.gameObject.SetActive(false);
        }
    }

    static Transform FindChildRecursive(Transform root, string targetName)
    {
        for (int i = 0; i < root.childCount; i++)
        {
            var c = root.GetChild(i);
            if (c.name == targetName)
                return c;
            var nested = FindChildRecursive(c, targetName);
            if (nested != null)
                return nested;
        }
        return null;
    }

    static Vector3 Flat(Vector3 v) => new(v.x, 0f, v.z);
}
