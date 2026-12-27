using System;
using StarterAssets;
using Unity.Mathematics;
using UnityEngine;

/// <summary>
/// Озвучивает шаги и приземления персонажа по материалам воксельной арены, воды и объектов сцены.
/// Поддерживает как события анимаций Idle/Walk/Run, так и прицельный шаг Aim Strafe без событий в клипах.
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(150)]
[RequireComponent(typeof(Animator))]
[RequireComponent(typeof(CharacterController))]
[RequireComponent(typeof(ThirdPersonController))]
[RequireComponent(typeof(CharacterHealth))]
[RequireComponent(typeof(SurvivorShooter))]
public class CharacterFootsteps : MonoBehaviour
{
    const int SurfaceCount = 13;
    const float MinStepSpeed = 0.32f;
    const float TeleportThresholdSqr = 6.25f;
    const float StepSnapThreshold = 0.08f;
    // Мельче этого, м, прыжок — шлепок по луже (Land_Water), глубже — тело уходит в воду
    const float PlungeDepth = 0.35f;
    // Скорость входа в воду, м/с: медленнее первой ноги просто ступают, на второй звук в полную силу
    const float SoftPlunge = 2f, HardPlunge = 9f;
    static readonly int AimStrafeStateHash = Animator.StringToHash("Aim Strafe");

    [Tooltip("Глобальные настройки звука (Assets/Settings/GameAudioSettings.asset)")]
    [SerializeField] GameAudioSettings audioSettings;

    [Header("Тайминг шагов и приземления")]
    [Tooltip("Минимальная пауза между двумя шагами: не даёт смешиванию Walk/Run срабатывать дважды")]
    [Min(0.1f)] [SerializeField] float minStepInterval = 0.21f;
    [Tooltip("Минимальный подъём кости стопы в метрах, чтобы прицельный шаг засчитался как замах")]
    [Range(0.01f, 0.12f)] [SerializeField] float strafeStepHeight = 0.032f;
    [Tooltip("Минимальное время в воздухе, чтобы приземление в режиме прицеливания дало отдельный звук")]
    [Range(0.1f, 0.6f)] [SerializeField] float minLandAirTime = 0.24f;

    static RaycastHit[] rayHits = new RaycastHit[16];

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        rayHits = new RaycastHit[16];
    }

    struct FootSwingState
    {
        public Transform bone;
        public float minLocalY;
        public float prevLocalY;
        public float lastStepTime;
        public bool initialized;
        public bool armed;

        public void Reset()
        {
            minLocalY = 0f;
            prevLocalY = 0f;
            initialized = false;
            armed = false;
        }
    }

    Animator animator;
    ThirdPersonController thirdPerson;
    CharacterHealth health;
    SurvivorShooter shooter;
    Transform listenerTransform;

    const int VoiceCount = 2;
    readonly AudioSource[] voices = new AudioSource[VoiceCount];
    readonly Vector3[] voiceWorldPositions = new Vector3[VoiceCount];
    readonly bool[] voiceAnchored = new bool[VoiceCount];
    int nextVoice;

    readonly int[] lastStepClipPlusOne = new int[SurfaceCount];
    readonly int[] prevStepClipPlusOne = new int[SurfaceCount];
    readonly int[] lastLandClipPlusOne = new int[SurfaceCount];

    FootSwingState leftFoot;
    FootSwingState rightFoot;

    FootstepSurface lastSurface = FootstepSurface.Earth;
    int surfaceLayerMask;
    Vector3 prevPosition;
    bool hasPrevPosition;
    float smoothedHorizSpeed;
    bool wasGrounded = true;
    bool landingHandledForAirborne = true;
    float airTime;
    float movingWithoutEventsTime;
    float lastStepTime = float.NegativeInfinity;
    float nextFallbackStepTime = float.PositiveInfinity;
    float lastLandTime = float.NegativeInfinity;
    bool wasTrackingBones;
    bool nextFallbackRight;

    void Awake()
    {
        animator = GetComponent<Animator>();
        thirdPerson = GetComponent<ThirdPersonController>();
        health = GetComponent<CharacterHealth>();
        shooter = GetComponent<SurvivorShooter>();

        leftFoot.bone = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
        rightFoot.bone = animator.GetBoneTransform(HumanBodyBones.RightFoot);

        surfaceLayerMask = ~0;
        int hitboxLayer = LayerMask.NameToLayer("Hitbox");
        if (hitboxLayer >= 0)
            surfaceLayerMask &= ~(1 << hitboxLayer);
        int previewLayer = LayerMask.NameToLayer("Preview");
        if (previewLayer >= 0)
            surfaceLayerMask &= ~(1 << previewLayer);

        CreateAudioVoices();
    }

    void Start()
    {
        listenerTransform = Camera.main.transform;
    }

    void OnEnable()
    {
        hasPrevPosition = false;
        smoothedHorizSpeed = 0f;
        wasGrounded = thirdPerson.Grounded;
        landingHandledForAirborne = wasGrounded;
        airTime = 0f;
        movingWithoutEventsTime = 0f;
        wasTrackingBones = false;
        nextFallbackStepTime = float.PositiveInfinity;
        for (int i = 0; i < voiceAnchored.Length; i++)
            voiceAnchored[i] = false;
        leftFoot.Reset();
        rightFoot.Reset();
    }

    void CreateAudioVoices()
    {
        // Два раздельных дочерних источника позволяют каждому шагу звучать и затухать в мировой 3D-точке своей стопы.
        var emitter = new GameObject("FootstepAudio");
        emitter.transform.SetParent(transform, false);
        emitter.transform.localPosition = new Vector3(0f, 0.08f, 0f);
        for (int i = 0; i < voices.Length; i++)
        {
            var voiceRoot = new GameObject($"Voice {i + 1}");
            voiceRoot.transform.SetParent(emitter.transform, false);
            var source = voiceRoot.AddComponent<AudioSource>();
            source.playOnAwake = false;
            voices[i] = source;
        }
    }

    // Вызывается событиями анимаций Starter Assets (Walk_N, Run_N).
    void OnFootstep(AnimationEvent animationEvent)
    {
        if (!enabled || health.IsDead || health.KnockedDown || !thirdPerson.Grounded)
            return;
        if (animationEvent.animatorClipInfo.weight <= 0.25f)
            return;

        movingWithoutEventsTime = 0f;
        if (smoothedHorizSpeed < MinStepSpeed)
            return;
        if (Time.time - lastLandTime < 0.16f || Time.time - lastStepTime < minStepInterval)
            return;

        PlayFootstep(LowerFootPosition(), smoothedHorizSpeed);
    }

    // Вызывается событиями анимаций приземления JumpLand.
    void OnLand(AnimationEvent animationEvent)
    {
        if (!enabled || health.IsDead || health.KnockedDown)
            return;
        if (animationEvent.animatorClipInfo.weight <= 0.25f)
            return;
        // Приземление уже обработано в этом цикле (включая намеренный пропуск шага с уступа) или полёт короче minLandAirTime.
        if (landingHandledForAirborne || wasGrounded || airTime + Time.deltaTime < minLandAirTime)
            return;
        if (Time.time - lastLandTime < 0.22f)
            return;

        landingHandledForAirborne = true;
        PlayLanding(transform.position);
    }

    void LateUpdate()
    {
        UpdateAnchoredVoices();
        if (health.IsDead || health.KnockedDown)
            return;

        float dt = Time.deltaTime;
        if (dt <= 0f)
            return;

        UpdateHorizontalSpeed(dt);

        bool grounded = thirdPerson.Grounded;
        if (!grounded)
        {
            if (wasGrounded)
            {
                wasGrounded = false;
                landingHandledForAirborne = false;
            }
            airTime += dt;
            movingWithoutEventsTime = 0f;
            wasTrackingBones = false;
            leftFoot.Reset();
            rightFoot.Reset();
            return;
        }

        if (!wasGrounded)
        {
            wasGrounded = true;
            if (!landingHandledForAirborne && airTime >= minLandAirTime && Time.time - lastLandTime >= 0.22f)
                PlayLanding(transform.position);
            landingHandledForAirborne = true;
            airTime = 0f;
            movingWithoutEventsTime = 0f;
            wasTrackingBones = false;
            leftFoot.Reset();
            rightFoot.Reset();
        }

        if (smoothedHorizSpeed < MinStepSpeed)
        {
            movingWithoutEventsTime = 0f;
            wasTrackingBones = false;
            leftFoot.armed = false;
            rightFoot.armed = false;
            return;
        }

        // В Aim Strafe (или при клипах без событий) опираемся на реальное опускание костей стоп.
        movingWithoutEventsTime += dt;
        bool inAimStrafe = animator.GetCurrentAnimatorStateInfo(0).shortNameHash == AimStrafeStateHash
            && !animator.IsInTransition(0);
        bool missingEvents = movingWithoutEventsTime > 0.85f;
        if (!inAimStrafe && !missingEvents)
        {
            wasTrackingBones = false;
            return;
        }

        float speedT = SpeedBlend(smoothedHorizSpeed);
        float fallbackInterval = Mathf.Lerp(0.56f, 0.36f, speedT);
        if (!wasTrackingBones)
        {
            wasTrackingBones = true;
            // Не даём страховочному таймеру сработать мгновенно на старте движения до первого взмаха стопы.
            nextFallbackStepTime = Time.time + fallbackInterval;
        }

        bool leftPlanted = TrackFootPlant(ref leftFoot, dt);
        bool rightPlanted = TrackFootPlant(ref rightFoot, dt);

        if (Time.time - lastLandTime < 0.16f || Time.time - lastStepTime < minStepInterval)
            return;

        if (leftPlanted)
        {
            PlayFootstep(leftFoot.bone.position, smoothedHorizSpeed);
            nextFallbackStepTime = Time.time + fallbackInterval;
            return;
        }
        if (rightPlanted)
        {
            PlayFootstep(rightFoot.bone.position, smoothedHorizSpeed);
            nextFallbackStepTime = Time.time + fallbackInterval;
            return;
        }

        // Страховочный ритм на случай плоско-скользящих анимаций стрейфа в прицеле.
        if (inAimStrafe && Time.time >= nextFallbackStepTime && Time.time - lastStepTime >= fallbackInterval)
        {
            var foot = nextFallbackRight ? rightFoot.bone : leftFoot.bone;
            nextFallbackRight = !nextFallbackRight;
            PlayFootstep(foot.position, smoothedHorizSpeed);
            nextFallbackStepTime = Time.time + fallbackInterval;
        }
    }

    void UpdateHorizontalSpeed(float dt)
    {
        Vector3 pos = transform.position;
        if (!hasPrevPosition)
        {
            prevPosition = pos;
            hasPrevPosition = true;
            smoothedHorizSpeed = 0f;
            return;
        }

        Vector3 delta = pos - prevPosition;
        prevPosition = pos;
        float deltaY = delta.y;
        delta.y = 0f;

        if (delta.sqrMagnitude > TeleportThresholdSqr)
        {
            smoothedHorizSpeed = 0f;
            leftFoot.Reset();
            rightFoot.Reset();
            return;
        }

        // Перешагивание через воксель резко меняет transform.position.y и ложно искажает localY стопы.
        if (Mathf.Abs(deltaY) > StepSnapThreshold)
        {
            leftFoot.Reset();
            rightFoot.Reset();
        }

        float instantSpeed = delta.magnitude / dt;
        float lerpRate = 1f - Mathf.Exp(-dt / 0.06f);
        smoothedHorizSpeed = Mathf.Lerp(smoothedHorizSpeed, instantSpeed, lerpRate);
    }

    bool TrackFootPlant(ref FootSwingState foot, float dt)
    {
        float localY = foot.bone.position.y - transform.position.y;
        if (!foot.initialized)
        {
            foot.minLocalY = localY;
            foot.prevLocalY = localY;
            foot.initialized = true;
            foot.armed = false;
            return false;
        }

        foot.minLocalY = Mathf.Min(foot.minLocalY, localY);
        foot.minLocalY = Mathf.MoveTowards(foot.minLocalY, localY, dt * 0.14f);

        float lift = localY - foot.minLocalY;
        float velY = (localY - foot.prevLocalY) / dt;
        foot.prevLocalY = localY;

        if (lift >= strafeStepHeight)
            foot.armed = true;

        if (foot.armed && lift <= 0.018f && velY < -0.04f && Time.time - foot.lastStepTime >= 0.34f)
        {
            foot.armed = false;
            foot.lastStepTime = Time.time;
            return true;
        }
        return false;
    }

    Vector3 LowerFootPosition() =>
        leftFoot.bone.position.y <= rightFoot.bone.position.y ? leftFoot.bone.position : rightFoot.bone.position;

    float SpeedBlend(float speed) =>
        Mathf.InverseLerp(thirdPerson.MoveSpeed * 0.4f, thirdPerson.SprintSpeed, speed);

    void PlayFootstep(Vector3 footWorldPos, float speed)
    {
        lastStepTime = Time.time;
        bool isPlayer = !shooter.BotControlled;
        if (!audioSettings.ShouldHearFootstep(footWorldPos, isPlayer, listenerTransform))
            return;

        FootstepSurface surface = ResolveSurfaceAndPoint(footWorldPos, out Vector3 contactPoint);
        FootstepBank bank = audioSettings.BankFor(surface);
        int slot = (int)surface;
        AudioClip clip = bank.NextStep(ref lastStepClipPlusOne[slot], ref prevStepClipPlusOne[slot]);

        float speedT = SpeedBlend(speed);
        float movementScale = Mathf.Lerp(audioSettings.WalkVolumeScale, audioSettings.SprintVolumeScale, speedT);
        float basePitch = 0.99f + speedT * 0.04f;
        PlayClip(clip, contactPoint, bank.VolumeMultiplier, movementScale, basePitch, isPlayer);
    }

    /// <summary>Ноги вошли в воду. С прыжка в глубокую воду звучит тело, и удара о дно потом не слышно</summary>
    internal void EnterWater(Vector3 at, float fallSpeed)
    {
        if (!enabled || landingHandledForAirborne || fallSpeed < SoftPlunge || WaterFx.Current.DepthAt(at) < PlungeDepth)
            return;
        landingHandledForAirborne = true;
        lastLandTime = Time.time;
        lastStepTime = Time.time;
        WaterFx.Current.PlayPlunge(at, Mathf.InverseLerp(SoftPlunge, HardPlunge, fallSpeed));
    }

    void PlayLanding(Vector3 worldPos)
    {
        lastLandTime = Time.time;
        lastStepTime = Time.time;
        // Прыгал, не вынимая ног из воды: сухой шлепок по луже здесь не к месту, вода колыхнулась тише, чем при входе
        var water = WaterFx.Current;
        if (water != null && water.TrySurface(worldPos, out float waterline) && waterline - worldPos.y > PlungeDepth)
        {
            water.PlayPlunge(new Vector3(worldPos.x, waterline, worldPos.z), 0f);
            return;
        }
        bool isPlayer = !shooter.BotControlled;
        if (!audioSettings.ShouldHearFootstep(worldPos, isPlayer, listenerTransform))
            return;

        FootstepSurface surface = ResolveSurfaceAndPoint(worldPos, out Vector3 contactPoint);
        FootstepBank bank = audioSettings.BankFor(surface);
        int slot = (int)surface;
        AudioClip clip = bank.NextLanding(
            ref lastLandClipPlusOne[slot],
            ref lastStepClipPlusOne[slot],
            ref prevStepClipPlusOne[slot],
            out bool dedicatedLanding);

        // Для поверхностей без отдельного файла прыжка чуть понижаем тон шага, усиливая вес удара.
        float basePitch = dedicatedLanding ? 1f : 0.93f;
        PlayClip(clip, contactPoint, bank.VolumeMultiplier, audioSettings.LandingVolumeScale, basePitch, isPlayer);
    }

    void PlayClip(AudioClip clip, Vector3 worldPos, float bankVolume, float movementScale, float basePitch, bool isPlayer)
    {
        int slot = nextVoice;
        nextVoice = (nextVoice + 1) % voices.Length;
        var source = voices[slot];

        audioSettings.ConfigureFootstepSource(source, bankVolume, movementScale, basePitch, isPlayer);
        if (source.volume <= 0.001f)
            return;

        voiceWorldPositions[slot] = worldPos;
        voiceAnchored[slot] = true;
        source.transform.position = worldPos;
        source.clip = clip;
        source.Play();
    }

    void UpdateAnchoredVoices()
    {
        for (int i = 0; i < voices.Length; i++)
        {
            if (!voiceAnchored[i])
                continue;
            var voice = voices[i];
            if (!voice.isPlaying)
            {
                voiceAnchored[i] = false;
                continue;
            }
            // Оставляем звук затухающего шага в точке касания стопы на земле, пока персонаж движется дальше.
            if ((voice.transform.position - voiceWorldPositions[i]).sqrMagnitude <= TeleportThresholdSqr)
                voice.transform.position = voiceWorldPositions[i];
            else
                voiceAnchored[i] = false;
        }
    }

    FootstepSurface ResolveSurface(Vector3 samplePos) => ResolveSurfaceAndPoint(samplePos, out _);

    FootstepSurface ResolveSurfaceAndPoint(Vector3 samplePos, out Vector3 contactPoint)
    {
        Vector3 origin = new Vector3(samplePos.x, transform.position.y + 0.55f, samplePos.z);
        int count = PhysicsHits.Raycast(gameObject.scene.GetPhysicsScene(), origin, Vector3.down, 1.15f, surfaceLayerMask, ref rayHits);

        RaycastHit nearest = default;
        bool found = false;
        for (int i = 0; i < count; i++)
        {
            var h = rayHits[i];
            if (h.collider is CharacterController || h.collider.transform.IsChildOf(transform))
                continue;
            if (!found || h.distance < nearest.distance)
            {
                nearest = h;
                found = true;
            }
        }

        if (!found)
        {
            contactPoint = new Vector3(samplePos.x, transform.position.y, samplePos.z);
            return lastSurface;
        }

        contactPoint = nearest.point;
        FootstepSurface resolved = ResolveHitSurface(nearest);
        lastSurface = resolved;
        return resolved;
    }

    static FootstepSurface ResolveHitSurface(RaycastHit hit)
    {
        var collider = hit.collider;

        // 1. Воксельная арена: сначала проверяем воду прямо в точке контакта стопы, затем тип вокселя под ногой.
        var arena = collider.GetComponentInParent<VoxelArena>();
        if (arena != null)
        {
            float halfVoxel = arena.VoxelSize * 0.45f;
            var aboveCell = (int3)math.floor(arena.WorldToVoxel(hit.point + Vector3.up * halfVoxel));
            if (arena.GetBlock(aboveCell) == VoxelBlocks.Water)
                return FootstepSurface.Water;

            HitSurface arenaSurface = arena.BlockSurfaceAt(hit.point, hit.normal);
            if (arenaSurface == HitSurface.Default)
            {
                // На скосах рамп или ступеньках нормаль может сместить выборку: пробуем ровно под точкой опоры.
                var underCell = (int3)math.floor(arena.WorldToVoxel(hit.point + Vector3.down * halfVoxel));
                arenaSurface = VoxelArenaShootable.BlockSurface(arena.GetBlock(underCell));
            }
            return GameAudioSettings.ToFootstepSurface(arenaSurface);
        }

        // 2. Обломки арены и прочие IShootable (поваленные стволы, обрушенные блоки, тела).
        var shootable = collider.GetComponentInParent<IShootable>();
        if (shootable is VoxelFragment fragment)
            return GameAudioSettings.ToFootstepSurface(fragment.SurfaceAt(hit.point, hit.normal, collider));
        if (shootable != null)
        {
            HitSurface shootableSurface = shootable.SurfaceAt(hit);
            if (shootableSurface != HitSurface.Default)
                return GameAudioSettings.ToFootstepSurface(shootableSurface);
        }

        // 3. Обычные меши и объекты сцен (Base, Playground): определяем по материалу или имени объекта.
        return TryResolveStaticSurface(collider, out var surface) ? surface : FootstepSurface.Masonry;
    }

    internal static bool TryResolveStaticSurface(Collider collider, out FootstepSurface surface)
    {
        var renderer = collider.GetComponent<Renderer>() ?? collider.GetComponentInParent<Renderer>();
        if (renderer != null && renderer.sharedMaterial != null && TryMatchSurfaceName(renderer.sharedMaterial.name, out surface))
            return true;

        return TryMatchSurfaceName(collider.name, out surface);
    }

    static bool TryMatchSurfaceName(string rawName, out FootstepSurface surface)
    {
        if (string.IsNullOrEmpty(rawName))
        {
            surface = FootstepSurface.Earth;
            return false;
        }

        if (ContainsIgnoreCase(rawName, "Water") || ContainsIgnoreCase(rawName, "Sea") || ContainsIgnoreCase(rawName, "Ocean") || ContainsIgnoreCase(rawName, "Puddle"))
        {
            surface = FootstepSurface.Water;
            return true;
        }
        if (ContainsIgnoreCase(rawName, "Sand") || ContainsIgnoreCase(rawName, "Beach") || ContainsIgnoreCase(rawName, "Shallow"))
        {
            surface = FootstepSurface.Sand;
            return true;
        }
        if (ContainsIgnoreCase(rawName, "Leaves") || ContainsIgnoreCase(rawName, "Leaf") || ContainsIgnoreCase(rawName, "Foliage") || ContainsIgnoreCase(rawName, "Bush"))
        {
            surface = FootstepSurface.Foliage;
            return true;
        }
        if (ContainsIgnoreCase(rawName, "Grass") || ContainsIgnoreCase(rawName, "Turf"))
        {
            surface = FootstepSurface.Grass;
            return true;
        }
        if (ContainsIgnoreCase(rawName, "Snow") || ContainsIgnoreCase(rawName, "Ice") || ContainsIgnoreCase(rawName, "Frost"))
        {
            surface = FootstepSurface.Snow;
            return true;
        }
        if (ContainsIgnoreCase(rawName, "Wood") || ContainsIgnoreCase(rawName, "Crate") || ContainsIgnoreCase(rawName, "Plank")
            || ContainsIgnoreCase(rawName, "Timber") || ContainsIgnoreCase(rawName, "Pier") || ContainsIgnoreCase(rawName, "Dock"))
        {
            surface = FootstepSurface.Wood;
            return true;
        }
        if (ContainsIgnoreCase(rawName, "Rust"))
        {
            surface = FootstepSurface.Rust;
            return true;
        }
        if (ContainsIgnoreCase(rawName, "Metal") || ContainsIgnoreCase(rawName, "Steel") || ContainsIgnoreCase(rawName, "Iron")
            || ContainsIgnoreCase(rawName, "Anvil") || ContainsIgnoreCase(rawName, "Vise") || ContainsIgnoreCase(rawName, "Chest"))
        {
            surface = FootstepSurface.Metal;
            return true;
        }
        if (ContainsIgnoreCase(rawName, "Tech") || ContainsIgnoreCase(rawName, "Plastic"))
        {
            surface = FootstepSurface.Tech;
            return true;
        }
        if (ContainsIgnoreCase(rawName, "Ore") || ContainsIgnoreCase(rawName, "Gravel"))
        {
            surface = FootstepSurface.Ore;
            return true;
        }
        if (ContainsIgnoreCase(rawName, "Stone") || ContainsIgnoreCase(rawName, "Rock") || ContainsIgnoreCase(rawName, "Boulder"))
        {
            surface = FootstepSurface.Stone;
            return true;
        }
        if (ContainsIgnoreCase(rawName, "Earth") || ContainsIgnoreCase(rawName, "Dirt") || ContainsIgnoreCase(rawName, "Soil") || ContainsIgnoreCase(rawName, "Mud"))
        {
            surface = FootstepSurface.Earth;
            return true;
        }
        if (ContainsIgnoreCase(rawName, "Masonry") || ContainsIgnoreCase(rawName, "Concrete") || ContainsIgnoreCase(rawName, "Brick")
            || ContainsIgnoreCase(rawName, "Tile") || ContainsIgnoreCase(rawName, "Grid") || ContainsIgnoreCase(rawName, "Asphalt"))
        {
            surface = FootstepSurface.Masonry;
            return true;
        }

        surface = FootstepSurface.Earth;
        return false;
    }

    static bool ContainsIgnoreCase(string haystack, string needle) =>
        haystack.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0;
}
