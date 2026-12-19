using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

/// <summary>
/// Использование аптечки с полноценной 3D-анимацией, реквизитом в обеих руках, процедурными VFX
/// и объёмным звуком. Запускается у игрока по H / D-Pad Down (действие Medkit в StarterAssets.inputactions,
/// PlayerInput присылает OnMedkit) или у бота-рейдера через Backpack.UseMedkit().
/// Во время канала оружие плавно убирается на спину, левая рука раскрывает кейс, а правая прижимает
/// инъектор к груди; списание аптечки и лечение происходят на кульминации дозы (~1.75 с).
/// Любое боевое действие (огонь, прицел, перезарядка, граната, кувырок) или нокдаун до дозы
/// мгновенно отменяют лечение без потери аптечки. Компонент и ассеты ставит Tools/Unity/SetupMedkit.cs.
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(50)]
[RequireComponent(typeof(Animator), typeof(CharacterHealth), typeof(SurvivorShooter))]
public class SurvivorMedkit : MonoBehaviour
{
    const float DefaultHingeOpenAngle = 105f;
    static readonly int MedkitTriggerId = Animator.StringToHash("Medkit");
    static readonly int MedkitUsingId = Animator.StringToHash("MedkitUsing");
    static readonly int MedkitSpeedId = Animator.StringToHash("MedkitSpeed");
    static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

    [Header("Тайминги и баланс")]
    [Tooltip("Полная длительность анимации аптечки при нормальной скорости, с")]
    [SerializeField] float useDuration = 2.20f;
    [Tooltip("Доля анимации, в которой срабатывает доза (лечение и списание аптечки)")]
    [Range(0.4f, 0.92f)] [SerializeField] float healFraction = 0.795f;
    [Tooltip("Сколько здоровья лечит в песочнице/на арене без компонента Backpack")]
    [SerializeField] float sandboxHealAmount = 60f;
    [Tooltip("Задержка до следующей аптечки на арене без Backpack, с")]
    [SerializeField] float sandboxCooldown = 2f;
    [Tooltip("Множитель скорости ходьбы во время использования аптечки (спринт блокируется)")]
    [Range(0.3f, 1f)] [SerializeField] float moveSpeedScale = 0.66f;

    [Header("Реквизит в кистях")]
    [SerializeField] GameObject casePrefab;
    [SerializeField] GameObject injectorPrefab;

    [Header("Процедурные VFX (шейдер Game Tactick/Medkit VFX)")]
    [SerializeField] Material mistMaterial;
    [SerializeField] Material sparkMaterial;
    [SerializeField] Material ringMaterial;
    [SerializeField] Material ribbonMaterial;
    [Tooltip("Цвет динамического света био-сыворотки на груди")]
    [SerializeField] Color vfxLightColor = new(0.24f, 1f, 0.80f, 1f);

    [Header("Звук")]
    [SerializeField] GameAudioSettings audioSettings;
    [SerializeField] AudioClip[] openClips;
    [SerializeField] AudioClip[] applyClips;
    [SerializeField] AudioClip[] completeClips;
    [SerializeField] AudioClip[] cancelClips;

    Animator animator;
    CharacterHealth health;
    SurvivorShooter shooter;
    SurvivorAcrobatics acrobatics;
    GrenadeThrower grenadeThrower;

    Transform chestBone;
    Transform caseRoot;
    Transform caseHinge;
    Transform injectorRoot;
    Transform nozzleTip;
    Transform plungerTransform;
    Transform serumTransform;
    Vector3 plungerRestLocalPos;
    Vector3 serumRestLocalScale;
    Renderer[] propRenderers;
    MaterialPropertyBlock propBlock;

    ParticleSystem mistParticles;
    ParticleSystem sparkParticles;
    ParticleSystem ringWaveParticles;
    ParticleSystem chestHaloParticles;
    ParticleSystem ribbonParticles;
    Light chestLight;
    AudioSource voiceSource;
    AudioSource uiAccentSource;

    bool active;
    bool doseApplied;
    bool openPlayed;
    bool applyPlayed;
    bool sprayPlaying;
    float elapsed;
    float holsterBlend;
    float armBlend;
    float sandboxNextTime;
    float healFlashStart = float.NegativeInfinity;
    float lastHealedAmount;
    int lastClipIndex = -1;

    GUIStyle barLabelStyle;
    GUIStyle toastStyle;

    /// <summary>Рюкзак с аптечками. null — свободный режим на арене/в песочнице</summary>
    public Backpack Supply { get; set; }
    /// <summary>Сейчас идёт анимация применения аптечки</summary>
    public bool IsUsing => active;
    /// <summary>Доля убирания оружия на спину (0 — в руках, 1 — за спиной)</summary>
    public float HolsterBlend => holsterBlend;
    /// <summary>Доля отпускания оружейного IK рук (0 — оружейный хват, 1 — анимация аптечки)</summary>
    public float ArmBlend => armBlend;
    /// <summary>Текущий множитель скорости шага для SurvivorShooter</summary>
    public float MoveSpeedScale => active ? moveSpeedScale : 1f;
    /// <summary>Завершена ли доза в текущем применении</summary>
    public bool DoseApplied => doseApplied;

    public bool CanUse
    {
        get
        {
            if (active || !enabled || health == null || health.IsDead || health.KnockedDown)
                return false;
            if (health.Health >= health.MaxHealth)
                return false;
            if (SceneManager.GetActiveScene().name == SceneNames.Base)
                return false;
            if (Supply != null)
                return Supply.CanUseMedkit;
            return Time.time >= sandboxNextTime;
        }
    }

    void Awake()
    {
        useGUILayout = false;
        animator = GetComponent<Animator>();
        health = GetComponent<CharacterHealth>();
        shooter = GetComponent<SurvivorShooter>();
        acrobatics = GetComponent<SurvivorAcrobatics>();
        grenadeThrower = GetComponent<GrenadeThrower>();
        chestBone = animator.GetBoneTransform(HumanBodyBones.Chest);

        BuildProps();
        BuildVfx();
        BuildAudio();
    }

    void OnDestroy()
    {
        if (caseRoot != null)
            Destroy(caseRoot.gameObject);
        if (injectorRoot != null)
            Destroy(injectorRoot.gameObject);
    }

    void OnDisable()
    {
        ResetState();
    }

    void OnMedkit(InputValue value)
    {
        if (!value.isPressed || !enabled || shooter.BotControlled)
            return;
        if (LoopGui.ModalOpen || SettingsMenu.IsOpen || ArenaLoadingScreen.IsShown || Time.timeScale == 0f)
            return;
        if (RaidDirector.Current != null && (!RaidDirector.Current.IsPlaying || RaidDirector.Current.InventoryOpen))
            return;
        TryUse();
    }

    /// <summary>Запускает применение аптечки, если персонаж ранен, жив и кулдаун прошёл</summary>
    public bool TryUse()
    {
        if (!CanUse)
            return false;
        if (acrobatics != null && acrobatics.IsFlipping)
            return false;

        active = true;
        doseApplied = false;
        openPlayed = false;
        applyPlayed = false;
        sprayPlaying = false;
        elapsed = 0f;

        if (Supply == null && shooter.TryGetComponent<Backpack>(out var bp) && RaidDirector.Current != null)
            Supply = bp;

        float speed = useDuration > 0.01f ? 2.20f / useDuration : 1f;
        animator.SetFloat(MedkitSpeedId, speed);
        animator.SetBool(MedkitUsingId, true);
        animator.SetTrigger(MedkitTriggerId);

        SetPropsVisible(true);
        UpdatePropVisuals(0f);
        return true;
    }

    /// <summary>Немедленно прерывает использование аптечки и возвращает оружие в руки</summary>
    public void Cancel(bool playSound = true)
    {
        if (!active)
            return;

        active = false;
        sprayPlaying = false;
        if (animator != null)
            animator.SetBool(MedkitUsingId, false);
        StopEmitters();
        SetPropsVisible(false);
        if (chestLight != null)
        {
            chestLight.intensity = 0f;
            chestLight.enabled = false;
        }
        if (playSound && !doseApplied)
            PlayStageClip(cancelClips, 0.72f);
    }

    /// <summary>Полный сброс состояния (возрождение персонажа, отключение компонента)</summary>
    public void ResetState()
    {
        active = false;
        doseApplied = false;
        holsterBlend = 0f;
        armBlend = 0f;
        elapsed = 0f;
        sprayPlaying = false;
        healFlashStart = float.NegativeInfinity;
        if (animator != null)
            animator.SetBool(MedkitUsingId, false);
        StopEmitters();
        SetPropsVisible(false);
        if (chestLight != null)
        {
            chestLight.intensity = 0f;
            chestLight.enabled = false;
        }
        if (voiceSource != null && voiceSource.isPlaying)
            voiceSource.Stop();
    }

    void Update()
    {
        float dt = Time.deltaTime;

        if (health.IsDead || health.KnockedDown)
        {
            if (active)
                Cancel(playSound: false);
            holsterBlend = Mathf.MoveTowards(holsterBlend, 0f, 12f * dt);
            armBlend = Mathf.MoveTowards(armBlend, 0f, 12f * dt);
            return;
        }

        if (!active)
        {
            holsterBlend = Mathf.MoveTowards(holsterBlend, 0f, 8.5f * dt);
            armBlend = Mathf.MoveTowards(armBlend, 0f, 9.5f * dt);
            return;
        }

        if (ShouldInterruptForCombat())
        {
            Cancel(playSound: !doseApplied);
            holsterBlend = Mathf.MoveTowards(holsterBlend, 0f, 11f * dt);
            armBlend = Mathf.MoveTowards(armBlend, 0f, 12f * dt);
            return;
        }

        elapsed += dt;
        float progress = Mathf.Clamp01(elapsed / Mathf.Max(0.25f, useDuration));

        // Плавный профиль IK-рук и убирания оружия за спину синхронно с ключевыми кадрами клипа:
        // 0..0.11 — тянется за кейсом и перебрасывает ствол на спину; 0.87..1.00 — возврат ствола в руки.
        float targetArm = progress < 0.08f
            ? Mathf.SmoothStep(0f, 1f, progress / 0.08f)
            : (progress > 0.88f ? Mathf.SmoothStep(1f, 0f, (progress - 0.88f) / 0.12f) : 1f);
        float targetHolster = progress < 0.11f
            ? Mathf.SmoothStep(0f, 1f, progress / 0.11f)
            : (progress > 0.85f ? Mathf.SmoothStep(1f, 0f, (progress - 0.85f) / 0.15f) : 1f);

        armBlend = Mathf.MoveTowards(armBlend, targetArm, 14f * dt);
        holsterBlend = Mathf.MoveTowards(holsterBlend, targetHolster, 11f * dt);

        if (!openPlayed && progress >= 0.06f)
        {
            openPlayed = true;
            PlayStageClip(openClips, 0.85f);
        }

        if (!applyPlayed && progress >= 0.42f)
        {
            applyPlayed = true;
            PlayStageClip(applyClips, 0.96f);
        }

        bool wantSpray = progress >= 0.44f && progress < healFraction;
        if (wantSpray && !sprayPlaying)
        {
            sprayPlaying = true;
            mistParticles.Play();
            sparkParticles.Play();
        }
        else if (!wantSpray && sprayPlaying)
        {
            sprayPlaying = false;
            mistParticles.Stop(false, ParticleSystemStopBehavior.StopEmitting);
        }

        if (!doseApplied && progress >= healFraction)
            ApplyDose();

        UpdatePropVisuals(progress);
        UpdateLight(progress);

        if (progress >= 1f)
            FinishChannel();
    }

    bool ShouldInterruptForCombat()
    {
        if (acrobatics != null && acrobatics.IsFlipping)
            return true;
        if (!shooter.BotControlled)
        {
            bool combatPressed = shooter.FireInput || shooter.AimInput || shooter.ReloadInput ||
                                 (grenadeThrower != null && grenadeThrower.ThrowInput);
            if (combatPressed && (elapsed > 0.05f || doseApplied))
                return true;
        }
        return false;
    }

    void ApplyDose()
    {
        doseApplied = true;
        float before = health.Health;
        bool healed = false;

        if (Supply != null)
            healed = Supply.ConsumeAndHealMedkit();
        else if (!health.IsDead && health.Health < health.MaxHealth && Time.time >= sandboxNextTime)
        {
            sandboxNextTime = Time.time + sandboxCooldown;
            health.Heal(sandboxHealAmount * health.Bonuses.HealingScale);
            healed = true;
        }

        if (!healed)
            return;

        lastHealedAmount = Mathf.Max(0f, health.Health - before);
        if (!shooter.BotControlled)
            healFlashStart = Time.time;

        PlayStageClip(completeClips, 1f, allowUiAccent: true);
        ringWaveParticles.Emit(1);
        chestHaloParticles.Emit(1);
        ribbonParticles.Emit(14);
        sparkParticles.Emit(16);
    }

    void FinishChannel()
    {
        active = false;
        sprayPlaying = false;
        if (animator != null)
            animator.SetBool(MedkitUsingId, false);
        mistParticles.Stop(false, ParticleSystemStopBehavior.StopEmitting);
        sparkParticles.Stop(false, ParticleSystemStopBehavior.StopEmitting);
        SetPropsVisible(false);
        if (chestLight != null)
        {
            chestLight.intensity = 0f;
            chestLight.enabled = false;
        }
    }

    void UpdatePropVisuals(float progress)
    {
        // Крышка открывается 0.18..0.30, держится открытой, затем закрывается 0.84..0.93
        float openFrac = progress < 0.18f ? 0f
            : progress < 0.30f ? Mathf.SmoothStep(0f, 1f, (progress - 0.18f) / 0.12f)
            : progress < 0.84f ? 1f
            : progress < 0.93f ? 1f - Mathf.SmoothStep(0f, 1f, (progress - 0.84f) / 0.09f)
            : 0f;

        if (caseHinge != null)
            caseHinge.localRotation = Quaternion.Euler(DefaultHingeOpenAngle * openFrac, 0f, 0f);

        float doseT = Mathf.Clamp01((progress - 0.44f) / Mathf.Max(0.05f, healFraction - 0.44f));
        if (plungerTransform != null)
            plungerTransform.localPosition = plungerRestLocalPos + Vector3.forward * (0.022f * doseT);
        if (serumTransform != null)
        {
            var s = serumRestLocalScale;
            s.z = serumRestLocalScale.z * Mathf.Max(0.08f, 1f - 0.88f * doseT);
            serumTransform.localScale = s;
        }

        if (propRenderers != null && propRenderers.Length > 0)
        {
            float climaxGlow = doseApplied
                ? Mathf.Exp(-(progress - healFraction) * 10f) * 1.4f
                : (wantSprayGlow(progress) ? 0.45f + 0.25f * Mathf.Sin(elapsed * 18f) : 0f);
            float emScale = 1f + climaxGlow;
            propBlock ??= new MaterialPropertyBlock();
            propBlock.SetColor(EmissionColorId, new Color(2.1f * emScale, 2.3f * emScale, 2.2f * emScale, 1f));
            for (int i = 0; i < propRenderers.Length; i++)
                propRenderers[i].SetPropertyBlock(propBlock);
        }
    }

    bool wantSprayGlow(float progress) => progress >= 0.44f && progress < healFraction;

    void UpdateLight(float progress)
    {
        if (chestLight == null)
            return;
        float openGlow = progress < 0.18f ? 0f
            : progress < 0.30f ? Mathf.SmoothStep(0f, 0.5f, (progress - 0.18f) / 0.12f)
            : progress < 0.86f ? 0.5f : 0.5f * Mathf.Clamp01((1f - progress) / 0.14f);
        float injectGlow = progress >= 0.44f && progress < healFraction
            ? 1.1f * Mathf.SmoothStep(0f, 1f, Mathf.Min((progress - 0.44f) / 0.08f, 1f))
            : 0f;
        float climaxPulse = doseApplied
            ? 2.8f * Mathf.Exp(-Mathf.Max(0f, progress - healFraction) * 11f)
            : 0f;
        float intensity = openGlow + injectGlow + climaxPulse;
        chestLight.enabled = intensity > 0.01f;
        chestLight.intensity = intensity;
    }

    void BuildProps()
    {
        var leftHand = animator.GetBoneTransform(HumanBodyBones.LeftHand);
        var leftMid = animator.GetBoneTransform(HumanBodyBones.LeftMiddleProximal);
        var leftIdx = animator.GetBoneTransform(HumanBodyBones.LeftIndexProximal);
        var leftLit = animator.GetBoneTransform(HumanBodyBones.LeftLittleProximal);

        var rightHand = animator.GetBoneTransform(HumanBodyBones.RightHand);
        var rightMid = animator.GetBoneTransform(HumanBodyBones.RightMiddleProximal);
        var rightIdx = animator.GetBoneTransform(HumanBodyBones.RightIndexProximal);
        var rightLit = animator.GetBoneTransform(HumanBodyBones.RightLittleProximal);

        if (casePrefab != null && leftHand != null && leftMid != null)
        {
            ComputeHandBasis(leftHand, leftMid, leftIdx, leftLit, out var lMidPos, out var lThumb, out var lFingers, out var lPalm);
            var cObj = Instantiate(casePrefab, leftHand);
            cObj.name = "MedkitCase";
            // Задняя стенка кейса (+Z в локалях префаба) к ладони (-palm), ручка (+Y) к большому пальцу (+thumb)
            var worldRot = Quaternion.LookRotation(-lPalm, lThumb);
            var worldPos = lMidPos + lPalm * 0.062f - lFingers * 0.016f - lThumb * 0.010f;
            cObj.transform.SetPositionAndRotation(worldPos, worldRot);
            cObj.transform.localScale = Vector3.one;
            caseRoot = cObj.transform;
            caseHinge = FindChildRecursive(caseRoot, "CaseHinge");
            StripColliders(cObj);
            cObj.SetActive(false);
        }

        if (injectorPrefab != null && rightHand != null && rightMid != null)
        {
            ComputeHandBasis(rightHand, rightMid, rightIdx, rightLit, out var rMidPos, out var rThumb, out var rFingers, out var rPalm);
            var iObj = Instantiate(injectorPrefab, rightHand);
            iObj.name = "MedkitInjector";
            // Сопло (+Y в локалях FBX) в сторону мизинца (-thumb, к груди), красная спинка рукояти (+Z) к ладони
            var nozzleDir = -rThumb;
            var gripFwd = Vector3.ProjectOnPlane(rPalm, nozzleDir).normalized;
            if (gripFwd.sqrMagnitude < 1e-4f)
                gripFwd = rFingers;
            var worldRot = Quaternion.LookRotation(gripFwd, nozzleDir);
            var worldPos = rMidPos + rPalm * 0.017f + rFingers * 0.004f - rThumb * 0.008f;
            iObj.transform.SetPositionAndRotation(worldPos, worldRot);
            iObj.transform.localScale = Vector3.one;
            injectorRoot = iObj.transform;
            nozzleTip = FindChildRecursive(injectorRoot, "NozzleTip") ?? injectorRoot;
            plungerTransform = FindChildRecursive(injectorRoot, "Plunger");
            serumTransform = FindChildRecursive(injectorRoot, "SerumLiquid");
            if (plungerTransform != null)
                plungerRestLocalPos = plungerTransform.localPosition;
            if (serumTransform != null)
                serumRestLocalScale = serumTransform.localScale;
            StripColliders(iObj);
            iObj.SetActive(false);
        }

        var list = new System.Collections.Generic.List<Renderer>(8);
        if (caseRoot != null)
            list.AddRange(caseRoot.GetComponentsInChildren<Renderer>(true));
        if (injectorRoot != null)
            list.AddRange(injectorRoot.GetComponentsInChildren<Renderer>(true));
        propRenderers = list.ToArray();
    }

    void ComputeHandBasis(Transform hand, Transform mid, Transform idx, Transform lit,
        out Vector3 palmMid, out Vector3 thumb, out Vector3 fingers, out Vector3 palm)
    {
        fingers = (mid.position - hand.position).normalized;
        Vector3 thumbRaw = idx != null && lit != null ? (idx.position - lit.position) : transform.forward;
        thumb = Vector3.ProjectOnPlane(thumbRaw, fingers).normalized;
        if (thumb.sqrMagnitude < 1e-4f)
            thumb = Vector3.ProjectOnPlane(transform.forward, fingers).normalized;
        // На T-позе модели игрока ладони смотрят вниз (-transform.up)
        Vector3 palmRaw = -transform.up;
        palm = Vector3.ProjectOnPlane(palmRaw, fingers);
        palm = Vector3.ProjectOnPlane(palm, thumb).normalized;
        if (palm.sqrMagnitude < 1e-4f)
            palm = Vector3.Cross(fingers, thumb).normalized;
        palmMid = Vector3.Lerp(hand.position, mid.position, 0.56f);
    }

    void BuildVfx()
    {
        Transform anchor = chestBone != null ? chestBone : transform;

        // 1. Струйный био-аэрозоль из сопла инъектора на верхнюю часть груди
        Transform mistHost = nozzleTip != null ? nozzleTip : anchor;
        mistParticles = CreateParticleNode("MedkitMistVfx", mistHost, mistMaterial, ParticleSystemRenderMode.Billboard);
        var mMain = mistParticles.main;
        mMain.duration = 1f;
        mMain.loop = true;
        mMain.startLifetime = new ParticleSystem.MinMaxCurve(0.28f, 0.44f);
        mMain.startSpeed = new ParticleSystem.MinMaxCurve(0.45f, 0.85f);
        mMain.startSize = new ParticleSystem.MinMaxCurve(0.055f, 0.115f);
        mMain.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        mMain.gravityModifier = -0.18f;
        mMain.simulationSpace = ParticleSystemSimulationSpace.World;
        mMain.maxParticles = 40;
        var mEm = mistParticles.emission;
        mEm.rateOverTime = 36f;
        var mShape = mistParticles.shape;
        mShape.shapeType = ParticleSystemShapeType.Cone;
        mShape.angle = 20f;
        mShape.radius = 0.006f;
        // NozzleTip наследует поворот (-90° X) от InjectorBody, поэтому его ось +Z уже смотрит вдоль сопла наружу
        mShape.rotation = Vector3.zero;
        ApplyFadeGradient(mistParticles, new Color(0.32f, 1f, 0.82f, 0.9f), new Color(0.08f, 0.72f, 0.65f, 0f));

        // 2. Восходящие клеточные био-искры и частицы регенерации вокруг груди
        sparkParticles = CreateParticleNode("MedkitBioSparksVfx", anchor, sparkMaterial, ParticleSystemRenderMode.Billboard);
        var sMain = sparkParticles.main;
        sMain.duration = 1.2f;
        sMain.loop = true;
        sMain.startLifetime = new ParticleSystem.MinMaxCurve(0.55f, 0.95f);
        sMain.startSpeed = new ParticleSystem.MinMaxCurve(0.16f, 0.38f);
        sMain.startSize = new ParticleSystem.MinMaxCurve(0.024f, 0.056f);
        sMain.gravityModifier = -0.25f;
        sMain.simulationSpace = ParticleSystemSimulationSpace.World;
        sMain.maxParticles = 54;
        var sEm = sparkParticles.emission;
        sEm.rateOverTime = 26f;
        var sShape = sparkParticles.shape;
        sShape.shapeType = ParticleSystemShapeType.Sphere;
        sShape.radius = 0.20f;
        var sVel = sparkParticles.velocityOverLifetime;
        sVel.enabled = true;
        sVel.space = ParticleSystemSimulationSpace.Local;
        sVel.x = 0f;
        sVel.y = 0.38f;
        sVel.z = 0f;
        ApplyFadeGradient(sparkParticles, new Color(0.52f, 1f, 0.86f, 1f), new Color(0.14f, 0.95f, 0.72f, 0f));

        // 3. Кульминационная волна-кольцо в горизонтальной плоскости вокруг корпуса
        ringWaveParticles = CreateParticleNode("MedkitPulseRingVfx", anchor, ringMaterial, ParticleSystemRenderMode.HorizontalBillboard);
        var rMain = ringWaveParticles.main;
        rMain.duration = 0.65f;
        rMain.loop = false;
        rMain.startLifetime = 0.56f;
        rMain.startSpeed = 0f;
        rMain.startSize = 1f;
        rMain.simulationSpace = ParticleSystemSimulationSpace.World;
        rMain.maxParticles = 4;
        var rEm = ringWaveParticles.emission;
        rEm.rateOverTime = 0f;
        var rShape = ringWaveParticles.shape;
        rShape.enabled = false;
        var rSize = ringWaveParticles.sizeOverLifetime;
        rSize.enabled = true;
        rSize.size = new ParticleSystem.MinMaxCurve(1.85f, AnimationCurve.EaseInOut(0f, 0.18f, 1f, 1f));
        ApplyFadeGradient(ringWaveParticles, new Color(0.45f, 1f, 0.84f, 1f), new Color(0.10f, 0.90f, 0.76f, 0f));

        // 4. Второе фронтальное ореол-кольцо вокруг точки укола
        chestHaloParticles = CreateParticleNode("MedkitChestHaloVfx", anchor, ringMaterial, ParticleSystemRenderMode.Billboard);
        var hMain = chestHaloParticles.main;
        hMain.duration = 0.5f;
        hMain.loop = false;
        hMain.startLifetime = 0.42f;
        hMain.startSpeed = 0f;
        hMain.startSize = 1f;
        hMain.simulationSpace = ParticleSystemSimulationSpace.World;
        hMain.maxParticles = 4;
        var hEm = chestHaloParticles.emission;
        hEm.rateOverTime = 0f;
        var hShape = chestHaloParticles.shape;
        hShape.enabled = false;
        var hSize = chestHaloParticles.sizeOverLifetime;
        hSize.enabled = true;
        hSize.size = new ParticleSystem.MinMaxCurve(0.82f, AnimationCurve.EaseInOut(0f, 0.18f, 1f, 1f));
        ApplyFadeGradient(chestHaloParticles, new Color(0.55f, 1f, 0.88f, 1f), new Color(0.12f, 0.85f, 0.72f, 0f));

        // 5. Плавные орбитальные ленты-нити восстановления вокруг тела на кульминации
        ribbonParticles = CreateParticleNode("MedkitRibbonVfx", anchor, ribbonMaterial, ParticleSystemRenderMode.Stretch);
        var rbRenderer = ribbonParticles.GetComponent<ParticleSystemRenderer>();
        rbRenderer.lengthScale = 1.65f;
        rbRenderer.velocityScale = 0.10f;
        var rbMain = ribbonParticles.main;
        rbMain.duration = 0.7f;
        rbMain.loop = false;
        rbMain.startLifetime = new ParticleSystem.MinMaxCurve(0.44f, 0.64f);
        rbMain.startSpeed = 0.08f;
        rbMain.startSize = new ParticleSystem.MinMaxCurve(0.045f, 0.080f);
        rbMain.simulationSpace = ParticleSystemSimulationSpace.Local;
        rbMain.maxParticles = 24;
        var rbEm = ribbonParticles.emission;
        rbEm.rateOverTime = 0f;
        var rbShape = ribbonParticles.shape;
        rbShape.shapeType = ParticleSystemShapeType.Circle;
        rbShape.radius = 0.24f;
        rbShape.rotation = new Vector3(90f, 0f, 0f);
        var rbVel = ribbonParticles.velocityOverLifetime;
        rbVel.enabled = true;
        rbVel.space = ParticleSystemSimulationSpace.Local;
        rbVel.x = 0f;
        rbVel.y = 0.75f;
        rbVel.z = 0f;
        rbVel.orbitalX = 0f;
        rbVel.orbitalY = 2.8f;
        rbVel.orbitalZ = 0f;
        rbVel.radial = -0.15f;
        ApplyFadeGradient(ribbonParticles, new Color(0.38f, 1f, 0.86f, 0.90f), new Color(0.08f, 0.82f, 0.72f, 0f));

        // 6. Динамический точечный свет сыворотки на груди
        var lightGo = new GameObject("MedkitBioLight");
        lightGo.transform.SetParent(anchor, false);
        lightGo.transform.localPosition = new Vector3(0f, 0.08f, 0.18f);
        chestLight = lightGo.AddComponent<Light>();
        chestLight.type = LightType.Point;
        chestLight.color = vfxLightColor;
        chestLight.range = 2.6f;
        chestLight.shadows = LightShadows.None;
        chestLight.intensity = 0f;
        chestLight.enabled = false;
    }

    static ParticleSystem CreateParticleNode(string nodeName, Transform parent, Material mat, ParticleSystemRenderMode renderMode)
    {
        var go = new GameObject(nodeName);
        go.transform.SetParent(parent, false);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.playOnAwake = false;
        var renderer = go.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = renderMode;
        renderer.sharedMaterial = mat;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        return ps;
    }

    static void ApplyFadeGradient(ParticleSystem ps, Color startColor, Color endColor)
    {
        var col = ps.colorOverLifetime;
        col.enabled = true;
        var grad = new Gradient();
        grad.SetKeys(
            new[] { new GradientColorKey(startColor, 0f), new GradientColorKey(endColor, 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(startColor.a, 0.18f), new GradientAlphaKey(startColor.a * 0.75f, 0.65f), new GradientAlphaKey(0f, 1f) }
        );
        col.color = grad;
    }

    void BuildAudio()
    {
        var go = new GameObject("MedkitAudio");
        go.transform.SetParent(transform, false);
        go.transform.localPosition = Vector3.up * 1.3f;
        voiceSource = go.AddComponent<AudioSource>();
        voiceSource.playOnAwake = false;

        if (!shooter.BotControlled)
        {
            var uiGo = new GameObject("MedkitUiAccentAudio");
            uiGo.transform.SetParent(transform, false);
            uiAccentSource = uiGo.AddComponent<AudioSource>();
            uiAccentSource.playOnAwake = false;
        }
    }

    void PlayStageClip(AudioClip[] clips, float stageScale, bool allowUiAccent = false)
    {
        if (clips == null || clips.Length == 0 || voiceSource == null)
            return;
        int idx = clips.Length == 1 ? 0 : Random.Range(0, clips.Length);
        if (clips.Length > 1 && idx == lastClipIndex)
            idx = (idx + 1) % clips.Length;
        lastClipIndex = idx;
        var clip = clips[idx];
        if (clip == null)
            return;

        if (audioSettings != null)
            audioSettings.ConfigureMedkitSource(voiceSource, !shooter.BotControlled, stageScale, false);
        else
        {
            voiceSource.spatialBlend = shooter.BotControlled ? 1f : 0.45f;
            voiceSource.volume = 0.75f * stageScale;
        }
        voiceSource.PlayOneShot(clip);

        if (allowUiAccent && uiAccentSource != null && !shooter.BotControlled)
        {
            if (audioSettings != null)
                audioSettings.ConfigureMedkitSource(uiAccentSource, true, 0.35f, true);
            else
            {
                uiAccentSource.spatialBlend = 0f;
                uiAccentSource.volume = 0.25f;
            }
            uiAccentSource.PlayOneShot(clip);
        }
    }

    void StopEmitters()
    {
        if (mistParticles != null)
            mistParticles.Stop(false, ParticleSystemStopBehavior.StopEmitting);
        if (sparkParticles != null)
            sparkParticles.Stop(false, ParticleSystemStopBehavior.StopEmitting);
    }

    void SetPropsVisible(bool visible)
    {
        if (caseRoot != null && caseRoot.gameObject.activeSelf != visible)
            caseRoot.gameObject.SetActive(visible);
        if (injectorRoot != null && injectorRoot.gameObject.activeSelf != visible)
            injectorRoot.gameObject.SetActive(visible);
    }

    static Transform FindChildRecursive(Transform root, string targetName)
    {
        for (int i = 0; i < root.childCount; i++)
        {
            var child = root.GetChild(i);
            if (child.name == targetName)
                return child;
            var nested = FindChildRecursive(child, targetName);
            if (nested != null)
                return nested;
        }
        return null;
    }

    static void StripColliders(GameObject root)
    {
        foreach (var col in root.GetComponentsInChildren<Collider>(true))
            Destroy(col);
    }

    void OnGUI()
    {
        if (shooter == null || shooter.BotControlled)
            return;
        if (LoopGui.ModalOpen || SettingsMenu.IsOpen || ArenaLoadingScreen.IsShown || Time.timeScale == 0f)
            return;

        DrawHealScreenFlash();
        if (active)
            DrawChannelHud();
    }

    void DrawHealScreenFlash()
    {
        float age = Time.time - healFlashStart;
        if (age < 0f || age > 0.72f)
            return;

        float t = age / 0.72f;
        float alpha = (1f - t) * (1f - t) * 0.22f;
        var prev = GUI.color;
        GUI.color = new Color(0.18f, 0.96f, 0.74f, alpha);
        float border = Mathf.Max(8f, Screen.height * 0.022f);
        GUI.DrawTexture(new Rect(0f, 0f, Screen.width, border), Texture2D.whiteTexture);
        GUI.DrawTexture(new Rect(0f, Screen.height - border, Screen.width, border), Texture2D.whiteTexture);
        GUI.DrawTexture(new Rect(0f, border, border, Screen.height - border * 2f), Texture2D.whiteTexture);
        GUI.DrawTexture(new Rect(Screen.width - border, border, border, Screen.height - border * 2f), Texture2D.whiteTexture);
        GUI.color = new Color(0.18f, 0.96f, 0.74f, alpha * 0.45f);
        float inner = border * 0.7f;
        GUI.DrawTexture(new Rect(border, border, Screen.width - border * 2f, inner), Texture2D.whiteTexture);
        GUI.DrawTexture(new Rect(border, Screen.height - border - inner, Screen.width - border * 2f, inner), Texture2D.whiteTexture);
        GUI.color = prev;

        if (lastHealedAmount >= 1f)
        {
            int font = Mathf.Clamp(Screen.height / 28, 14, 34);
            toastStyle ??= new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold, richText = false, wordWrap = false };
            toastStyle.fontSize = font;
            float rise = t * Screen.height * 0.055f;
            var rect = new Rect(Screen.width * 0.5f - 120f, Screen.height * 0.38f - rise, 240f, font * 1.5f);
            LoopGui.Shadowed(rect, $"+{Mathf.RoundToInt(lastHealedAmount)} HP", toastStyle, new Color(0.45f, 1f, 0.80f, 1f - t * t));
        }
    }

    void DrawChannelHud()
    {
        int font = Mathf.Clamp(Screen.height / 40, 11, 24);
        float width = Mathf.Clamp(Screen.width * 0.24f, 230f, 350f);
        float height = font * 3.55f;
        float x = (Screen.width - width) * 0.5f;
        float y = Mathf.Clamp(Screen.height * 0.77f, 12f, Screen.height - height - 28f);
        var panel = new Rect(x, y, width, height);

        LoopGui.Panel(panel, 0.78f);
        float progress = Mathf.Clamp01(elapsed / Mathf.Max(0.25f, useDuration));
        float healBarX = Mathf.Clamp01(progress / healFraction);
        string status = doseApplied ? "Эффект применён"
            : progress < 0.42f ? "Открытие аптечки..."
            : "Ввод био-сыворотки...";

        barLabelStyle ??= new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, richText = false, wordWrap = false };
        barLabelStyle.fontSize = font;
        float remaining = Mathf.Max(0f, useDuration * healFraction - elapsed);
        string text = doseApplied ? status : $"{status}  {remaining:0.0} с";
        var tint = doseApplied ? new Color(0.45f, 1f, 0.82f, 1f) : new Color(0.30f, 0.96f, 0.78f, 1f);
        LoopGui.Shadowed(new Rect(panel.x + 8f, panel.y + font * 0.22f, panel.width - 16f, font * 1.45f), text, barLabelStyle, tint);

        float pad = 12f;
        float barW = panel.width - pad * 2f;
        float barH = Mathf.Max(5f, font * 0.34f);
        float barY = panel.y + font * 1.75f;
        var prev = GUI.color;
        GUI.color = new Color(0.14f, 0.20f, 0.22f, 0.95f);
        GUI.DrawTexture(new Rect(panel.x + pad, barY, barW, barH), Texture2D.whiteTexture);
        GUI.color = tint;
        GUI.DrawTexture(new Rect(panel.x + pad, barY, barW * (doseApplied ? 1f : healBarX), barH), Texture2D.whiteTexture);
        GUI.color = prev;

        barLabelStyle.fontSize = Mathf.Max(9, Mathf.RoundToInt(font * 0.74f));
        LoopGui.Shadowed(
            new Rect(panel.x + 8f, barY + barH + font * 0.14f, panel.width - 16f, font * 1.15f),
            "ЛКМ / ПКМ / R — отмена",
            barLabelStyle,
            new Color(0.84f, 0.93f, 0.92f, 0.90f));
    }
}
