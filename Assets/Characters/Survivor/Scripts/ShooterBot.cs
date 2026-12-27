using System.Collections.Generic;
using StarterAssets;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// Бот-стрелок: ведёт того же персонажа, что и игрок, вместо мыши и клавиатуры.
/// Ввод кладёт туда же, куда его кладёт PlayerInput: движение и прыжок - в StarterAssetsInputs
/// (их читает ThirdPersonController), прицел, огонь и точку прицела - в SurvivorShooter.
///
/// Поведение:
///  * цель - ближайший видимый враг (CharacterHealth другой команды), а если никого не видно - прежняя цель
///    или ближайший враг; выбор обновляется раз в targetCheckInterval;
///  * не видит цель - идёт по NavMesh арены к тому месту, где видел её последний раз, бегом;
///    не видит дольше chaseMemory - идёт прямо к ней;
///  * видит и цель дальше BotKeepDistance ствола - идёт к ней с поднятым стволом и стреляет с BotFireDistance;
///  * видит и цель ближе - стоит и шагает вбок, меняя сторону; совсем близко - отходит;
///  * стреляет очередями после задержки реакции, прицел плавно гуляет вокруг груди цели на spreadDegrees;
///  * упёрся в уступ (хочет идти, а стоит на месте) - прыгает;
///  * застрял (BotEscape) - идёт прямо к цели, спрыгивая и расстреливая преграду, а если не вышло - бросает эту цель;
///  * расходится с союзниками ближе separation, чтобы команда не бежала одной толпой;
///  * рейдер слышит шум врага (Noise: выстрел, бег, взрыв) и идёт проверить место, осматриваясь investigateTime;
///  * делает сальто (TryFlip): в бою вбок и назад, чаще под огнём, на бегу изредка вперёд;
///  * раз в grenadeInterval бросает гранату (GrenadeThrower) в цель на средней дистанции, а в спрятавшуюся —
///    навесом туда, где видел её последний раз.
/// Компонент и ссылки ставит Tools/Unity/SetupArenaBot.cs.
/// </summary>
// Раньше ThirdPersonController: ввод этого кадра должен быть готов к его Update
[DefaultExecutionOrder(-50)]
[RequireComponent(typeof(SurvivorShooter), typeof(StarterAssetsInputs), typeof(CharacterHealth))]
public class ShooterBot : MonoBehaviour
{
    [Tooltip("NavMesh арены: по нему бот ищет путь")]
    [SerializeField] ArenaNavMesh navMesh;

    [Header("Бой")]
    [SerializeField] float targetCheckInterval = 0.3f;
    [Tooltip("Сколько секунд бот идёт туда, где видел цель последний раз, прежде чем идти прямо к ней")]
    [SerializeField] float chaseMemory = 4f;
    [SerializeField] float viewDistance = 70f;
    [Tooltip("Сколько секунд бот видит цель, прежде чем начать стрелять")]
    [SerializeField] float reactionTime = 0.6f;
    [Tooltip("Насколько гуляет прицел вокруг груди цели, градусы")]
    [SerializeField] float spreadDegrees = 2.5f;
    [SerializeField] Vector2 burstTime = new(0.3f, 0.8f);
    [SerializeField] Vector2 burstPause = new(0.4f, 1.2f);
    [Tooltip("Сколько секунд бот держит винтовку у плеча после того, как потерял цель из виду")]
    [SerializeField] float aimMemory = 1.5f;

    [Header("Движение")]
    [SerializeField] float repathInterval = 0.5f;
    [Tooltip("Вбок бот шагает столько секунд, потом меняет сторону")]
    [SerializeField] Vector2 strafeTime = new(1.2f, 2.5f);
    [Tooltip("От союзников ближе этого, м, бот отходит")]
    [SerializeField] float separation = 2.5f;

    [Header("Рейдер (вылазка)")]
    [Tooltip("Рейдер: добывает ресурсы, подбирает мешки и ящики, уходит через точку эвакуации. " +
             "В бой вступает, только когда видит врага или в него попали. Нужен RaidDirector в сцене")]
    [SerializeField] bool raider;
    [Tooltip("С какого расстояния рейдер стреляет по дереву, камню или руде, м")]
    [SerializeField] float gatherDistance = 6f;
    [Tooltip("Сколько секунд рейдер добывает в одном месте, прежде чем искать другое")]
    [SerializeField] float gatherSpotTime = 25f;
    [Tooltip("Набрал столько материалов — идёт на эвакуацию")]
    [SerializeField] int extractAtMaterials = 40;
    [Tooltip("Через столько секунд на карте идёт на эвакуацию, даже если набрал мало")]
    [SerializeField] float extractAfter = 300f;
    [Tooltip("С какого расстояния рейдер замечает мешок или ящик, м")]
    [SerializeField] float pickupNoticeDistance = 30f;
    [Tooltip("Сколько секунд рейдер отвечает огнём тому, кто в него попал, даже не видя его")]
    [SerializeField] float grudgeTime = 8f;
    [Tooltip("Сколько секунд рейдер проверяет место, где услышал врага (Noise): идёт туда и осматривается")]
    [SerializeField] float investigateTime = 12f;

    [Header("Сальто")]
    [Tooltip("Пауза между сальто, с")]
    [SerializeField] Vector2 flipInterval = new(7f, 16f);
    [Tooltip("Если в бота попали, он уходит в сальто раньше, но не чаще этого, с")]
    [SerializeField] float dodgeFlipInterval = 3f;

    [Header("Гранаты")]
    [Tooltip("Ближе этого к цели граната не летит: взрыв задел бы самого бота, м")]
    [SerializeField] float grenadeMinDistance = 10f;
    [Tooltip("Дальше этого граната не долетает (GrenadeThrower.throwSpeed 16 м/с — до 26 м по ровному), м")]
    [SerializeField] float grenadeMaxDistance = 24f;
    [Tooltip("Пауза между бросками, с. Первый бросок после выхода на карту — не раньше половины паузы")]
    [SerializeField] Vector2 grenadeInterval = new(12f, 25f);
    [Tooltip("Бросает в цель, которую видел не позже стольких секунд назад: туда, где видел")]
    [SerializeField] float grenadeMemory = 3f;
    [Tooltip("Насколько граната ложится мимо точки, м")]
    [SerializeField] float grenadeScatter = 1.5f;

    SurvivorShooter shooter;
    GrenadeThrower thrower;
    SurvivorMedkit medkit;
    SurvivorAcrobatics acrobatics;
    StarterAssetsInputs input;
    CharacterController controller;
    CharacterHealth self;
    Collider[] ownColliders;
    Transform cam;

    // Текущая цель: null, если живых врагов нет
    CharacterHealth target;
    float nextTargetCheck;

    // Unity не даёт создавать NavMeshPath в инициализаторе поля, только в Awake
    NavMeshPath path;
    bool hasPath;
    int corner;
    float nextRepath;

    float seenSince = -1f;
    float lastSeenTime = float.NegativeInfinity;
    Vector3 lastSeenPosition;
    float burstEnd;
    float nextBurst;
    float strafeSign = 1f;
    float nextStrafeFlip;
    float stuckTime;
    float noiseSeed;
    float nextGrenade;
    // Место для сальто проверяют лучи: не нашлось — следующая проверка не раньше nextFlipCheck
    const float FlipCheckInterval = 0.25f;
    float nextFlip, lastFlip, nextFlipCheck;

    // Рейдер
    Backpack backpack;
    float raidStart;
    int gatherSpot = -1;
    float gatherSpotUntil;
    Vector3 gatherPoint;
    float nextGatherCheck;
    float gatherBurstEnd, gatherPause;
    // Где рейдер последний раз услышал врага и до какого времени проверяет это место
    Vector3 heardPosition;
    float heardUntil = float.NegativeInfinity;

    public bool Raider => raider;
    internal Vector3? GuardPosition { get; set; }

    /// <summary>Рейдер набрал добычи или пробыл на карте долго: идёт на эвакуацию, и точка эвакуации его выпустит</summary>
    public bool WantsExtract => raider && !GuardPosition.HasValue &&
        (backpack.MaterialCount >= extractAtMaterials || backpack.IsFull || Time.time - raidStart > extractAfter);

    /// <summary>Рейдер вышел на карту: отсчёт до эвакуации заново, место добычи не выбрано</summary>
    public void BeginRaid()
    {
        raidStart = Time.time;
        gatherSpot = -1;
        heardUntil = float.NegativeInfinity;
        abandonedPickups.Clear();
        abandonedExit = null;
        escape.Rest(transform.position);
        DelayFirstGrenade();
    }

    // Только что вышедший на карту бот не бросает гранату сразу
    void DelayFirstGrenade() => nextGrenade = Time.time + Random.Range(grenadeInterval.x, grenadeInterval.y) * 0.5f;

    /// <summary>Рейдер проверяет место, где слышал врага</summary>
    public bool Investigating => raider && Time.time < heardUntil;

    // Поиск пути — одна работа FrameBudget на всех ботов: за пачку один путь, просьбы ждут по порядку. Раньше пути
    // нескольких ботов могли попасть в один кадр
    static readonly Queue<ShooterBot> pathRequests = new();
    static readonly FrameWork PathWork = new("ShooterBot.PathPack", PathPack);
    static int activeBots;
    bool pathRequested;
    Vector3 pathGoal;
    // ArenaNavMesh.Version, при которой посчитан путь
    int pathVersion = -1;
    // Путь доходит до цели, а не до ближайшей к ней точки
    bool pathComplete;

    readonly BotEscape escape = new();
    // Бот в этом кадре идёт к цели, а не стоит нарочно
    bool travelling;
    // Сюда рейдер не смог дойти: пока не забудет (AbandonMemory), выбирает другое
    const float AbandonMemory = 60f;
    readonly HashSet<Pickup> abandonedPickups = new();
    Vector3? abandonedExit;
    float forgetAbandoned;
    Pickup goalPickup;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        pathRequests.Clear();
        activeBots = 0;
    }

    static bool PathPack()
    {
        while (pathRequests.Count > 0)
        {
            var bot = pathRequests.Dequeue();
            // Пока просьба ждала, путь мог стать не нужен (DropPath), а бота могли убрать с карты
            if (!bot.pathRequested || bot == null || !bot.isActiveAndEnabled)
                continue;
            bot.pathRequested = false;
            bot.Repath(bot.pathGoal);
            return true;
        }
        return false;
    }

    void OnEnable()
    {
        Noise.Made += Noise_Made;
        if (activeBots++ == 0)
            FrameBudget.Add(PathWork, false);
    }

    // Шум врага в пределах слышимости: рейдер запоминает место и идёт проверить. Своих не слушает
    void Noise_Made(Vector3 position, float radius, CharacterHealth source)
    {
        if (!raider || source == self || source.Team == self.Team || source.IsDead)
            return;
        if (Vector3.Distance(transform.position, position) > radius)
            return;
        heardPosition = position;
        heardUntil = Time.time + investigateTime;
    }

    void Awake()
    {
        shooter = GetComponent<SurvivorShooter>();
        thrower = GetComponent<GrenadeThrower>();
        medkit = GetComponent<SurvivorMedkit>();
        acrobatics = GetComponent<SurvivorAcrobatics>();
        input = GetComponent<StarterAssetsInputs>();
        controller = GetComponent<CharacterController>();
        self = GetComponent<CharacterHealth>();
        backpack = GetComponent<Backpack>();
        ownColliders = GetComponentsInChildren<Collider>(true);
        noiseSeed = Random.value * 100f;
        path = new NavMeshPath();
        DelayFirstGrenade();
        nextFlip = Time.time + Random.Range(flipInterval.x, flipInterval.y);
    }

    void Start()
    {
        cam = Camera.main.transform;
    }

    void OnDisable()
    {
        Noise.Made -= Noise_Made;
        DropPath();
        if (--activeBots == 0)
            FrameBudget.Remove(PathWork);
        heardUntil = float.NegativeInfinity;
        // Мёртвый или выключенный бот не должен продолжать бежать и стрелять
        input.move = Vector2.zero;
        input.sprint = false;
        input.jump = false;
        shooter.AimInput = false;
        shooter.FireInput = false;
        DropPath();
        seenSince = -1f;
        target = null;
    }

    void Update()
    {
        travelling = false;
        Think();
        // Сбитый с ног лежит, а не застрял
        if (!travelling || self.KnockedDown)
            escape.Rest(transform.position);
    }

    void Think()
    {
        if (Time.time >= nextTargetCheck || target == null || target.IsDead)
            ChooseTarget();
        // Ранен и давно не попадали — аптечка
        if (raider && self.Health < self.MaxHealth * 0.5f && Time.time - self.LastHitTime > 2f)
            backpack.UseMedkit();
        if (target == null)
        {
            if (raider)
                Roam();
            else
                Stop();
            return;
        }

        var eye = shooter.EyePosition;
        var chest = target.Chest.position;
        float distance = Vector3.Distance(eye, chest);
        bool sees = distance <= viewDistance && CanSee(eye, target);

        if (sees)
        {
            if (seenSince < 0f)
            {
                seenSince = Time.time;
                nextBurst = Time.time + reactionTime;
            }
            lastSeenTime = Time.time;
            lastSeenPosition = target.transform.position;
        }
        else
            seenSince = -1f;

        // Прицел: грудь цели, плавно гуляет на spreadDegrees
        float wobble = Mathf.Tan(spreadDegrees * Mathf.Deg2Rad) * distance;
        float t = Time.time * 1.3f + noiseSeed;
        var offset = new Vector3(Mathf.PerlinNoise(t, 0f) - 0.5f, Mathf.PerlinNoise(0f, t) - 0.5f, Mathf.PerlinNoise(t, t) - 0.5f) * (2f * wobble);
        shooter.AimTarget = (sees ? chest : lastSeenPosition + Vector3.up * 1.3f) + offset;

        bool healing = medkit != null && medkit.IsUsing;
        if (healing && sees && Time.time - self.LastHitTime < 0.35f)
        {
            medkit.Cancel(true);
            healing = false;
        }

        if (healing)
        {
            shooter.AimInput = false;
            shooter.FireInput = false;
            burstEnd = 0f;
        }
        else
        {
            shooter.AimInput = Time.time - lastSeenTime <= aimMemory;

            // Огонь очередями
            bool canFire = sees && distance <= shooter.Weapon.BotFireDistance && Time.time >= nextBurst;
            if (canFire && Time.time >= burstEnd && burstEnd < nextBurst)
                burstEnd = Time.time + Random.Range(burstTime.x, burstTime.y);
            bool firing = canFire && Time.time < burstEnd;
            if (!firing && burstEnd >= nextBurst && Time.time >= burstEnd)
                nextBurst = Time.time + Random.Range(burstPause.x, burstPause.y);
            shooter.FireInput = firing;
            TryGrenade(sees);
        }

        // Движение
        Vector3 move;
        float keepDistance = shooter.Weapon.BotKeepDistance;
        if (sees && distance < keepDistance)
        {
            if (Time.time >= nextStrafeFlip)
            {
                strafeSign = Random.value < 0.5f ? -1f : 1f;
                nextStrafeFlip = Time.time + Random.Range(strafeTime.x, strafeTime.y);
            }
            var toTarget = Flat(target.transform.position - transform.position).normalized;
            move = Vector3.Cross(Vector3.up, toTarget) * strafeSign;
            if (distance < keepDistance * 0.5f)
                move -= toTarget;
            DropPath();
        }
        else
        {
            bool remembers = Time.time - lastSeenTime <= chaseMemory;
            // Видит цель, а дойти не может — стреляет с места, выбираться незачем
            move = sees ? FollowPath(target.transform.position) : TravelTo(remembers ? lastSeenPosition : target.transform.position);
        }
        move = move.normalized + Separation();

        input.sprint = !sees && !escape.Active && Time.time - lastSeenTime > aimMemory;
        SetMove(move);
        UpdateStuck(move);
        TryFlip(move, sees);
    }

    // Сальто по ходу движения. Не прыгает навстречу врагу, которого видит, и там, где застрял: из застревания выводит
    // обычный прыжок, он короче и точнее
    void TryFlip(Vector3 move, bool fighting)
    {
        bool hit = Time.time - self.LastHitTime < 1f && Time.time - lastFlip > dodgeFlipInterval;
        if ((Time.time < nextFlip && !hit) || Time.time < nextFlipCheck || escape.Active || stuckTime > 0f || move.sqrMagnitude < 0.25f ||
            thrower.IsActive || (medkit != null && medkit.IsUsing))
            return;
        if (fighting)
        {
            if (Vector3.Dot(move.normalized, Flat(target.transform.position - transform.position).normalized) > 0.5f)
                return;
        }
        // Впереди должен быть прямой отрезок пути, иначе бот пролетит поворот
        else if (!input.sprint || !hasPath || corner >= cornerCount || Flat(corners[corner] - transform.position).magnitude < 6f)
            return;
        nextFlipCheck = Time.time + FlipCheckInterval;
        if (!acrobatics.TryBotFlip(move))
            return;
        lastFlip = Time.time;
        nextFlip = Time.time + Random.Range(flipInterval.x, flipInterval.y);
    }

    // Ближайший видимый враг; если никого не видно - прежняя живая цель или ближайший враг
    void ChooseTarget()
    {
        nextTargetCheck = Time.time + targetCheckInterval;
        var eye = shooter.EyePosition;
        CharacterHealth seen = null, nearest = null;
        float seenDistance = float.MaxValue, nearestDistance = float.MaxValue;
        foreach (var other in CharacterHealth.All)
        {
            if (other.Team == self.Team || other.IsDead)
                continue;
            float d = Vector3.Distance(eye, other.Chest.position);
            if (d < nearestDistance)
            {
                nearestDistance = d;
                nearest = other;
            }
            if (d < seenDistance && d <= viewDistance && CanSee(eye, other))
            {
                seenDistance = d;
                seen = other;
            }
        }

        CharacterHealth next;
        if (!raider)
            next = seen != null ? seen : target != null && !target.IsDead ? target : nearest;
        else if (seen != null)
            next = seen;
        // Рейдер не ищет врагов по всей карте: держит цель, пока помнит, где видел, или отвечает тому, кто попал
        else if (target != null && !target.IsDead && Time.time - lastSeenTime <= chaseMemory)
            next = target;
        else
            next = Grudge();
        if (next == target)
            return;
        target = next;
        seenSince = -1f;
        lastSeenTime = float.NegativeInfinity;
        nextRepath = 0f;
    }

    // Граната в цель: туда, где она сейчас (видна — низкой дугой) или где её видели последний раз (за укрытием —
    // навесом). Не ближе grenadeMinDistance и не дальше grenadeMaxDistance, не под ноги союзникам
    void TryGrenade(bool sees)
    {
        if (Time.time < nextGrenade || Time.time - lastSeenTime > grenadeMemory || !thrower.CanThrow)
            return;
        var point = sees ? target.transform.position : lastSeenPosition;
        float distance = Flat(point - transform.position).magnitude;
        if (distance < grenadeMinDistance || distance > grenadeMaxDistance)
            return;
        foreach (var other in CharacterHealth.All)
            if (other != self && other.Team == self.Team && !other.IsDead &&
                Vector3.Distance(other.transform.position, point) < thrower.BlastRadius)
                return;

        var scatter = Random.insideUnitCircle * grenadeScatter;
        if (thrower.ThrowAt(point + new Vector3(scatter.x, 0f, scatter.y), !sees))
            nextGrenade = Time.time + Random.Range(grenadeInterval.x, grenadeInterval.y);
    }

    // Шаг в сторону от союзников, которые ближе separation
    Vector3 Separation()
    {
        var push = Vector3.zero;
        foreach (var other in CharacterHealth.All)
        {
            if (other == self || other.Team != self.Team || other.IsDead)
                continue;
            var away = Flat(transform.position - other.transform.position);
            float d = away.magnitude;
            if (d < separation && d > 1e-3f)
                push += away / d * (1f - d / separation);
        }
        return push;
    }

    // Враг, который недавно попал в рейдера; null — никто
    CharacterHealth Grudge()
    {
        var attacker = self.LastAttacker;
        if (attacker == null || attacker.IsDead || attacker.Team == self.Team || Time.time - self.LastHitTime > grudgeTime)
            return null;
        return attacker;
    }

    // Рейдер без цели: набрал добычи — идёт на ближайшую эвакуацию, услышал врага — идёт проверить и осматривается,
    // видит мешок или ящик — идёт к нему, иначе добывает: подходит к дереву, камню или руде на gatherDistance
    // и стреляет в них
    void Roam()
    {
        shooter.FireInput = false;
        shooter.AimInput = false;
        var director = RaidDirector.Current;
        Vector3 goal;
        float holdRadius = 0f;

        if (Time.time >= forgetAbandoned)
        {
            abandonedPickups.Clear();
            abandonedExit = null;
        }
        if (WantsExtract)
        {
            goal = director.NearestExtraction(transform.position, abandonedExit);
            // Уже в зоне: стоит и ждёт отсчёта
            holdRadius = ExtractionHoldRadius;
        }
        else if (Investigating)
        {
            // Дошёл — стоит с поднятой винтовкой и смотрит в сторону шума, пока не выйдет время
            if (Flat(heardPosition - transform.position).magnitude <= 4f)
            {
                Watch(heardPosition);
                return;
            }
            goal = heardPosition;
        }
        else if (GuardPosition is Vector3 guard)
        {
            if (Flat(guard - transform.position).sqrMagnitude <= 9f)
            {
                Watch(guard);
                return;
            }
            goal = guard;
        }
        else if (NearestPickup(out var pickup))
            goal = pickup;
        else
        {
            if (gatherSpot < 0 || Time.time >= gatherSpotUntil)
                ChooseGatherSpot(director);
            if (gatherSpot >= 0 && Time.time >= nextGatherCheck)
            {
                // Добыл всё в этом месте — к другому
                nextGatherCheck = Time.time + 0.5f;
                if (!director.GatherSpots.Target(gatherSpot, out gatherPoint))
                {
                    director.GatherSpots.Remove(gatherSpot);
                    gatherSpot = -1;
                }
            }
            if (gatherSpot < 0)
            {
                Stop();
                return;
            }

            if (Flat(gatherPoint - transform.position).magnitude <= gatherDistance)
            {
                input.move = Vector2.zero;
                input.sprint = false;
                DropPath();
                shooter.AimTarget = gatherPoint;
                shooter.AimInput = true;
                // Очередями, как в бою: сплошной огонь выбивал материалы слишком быстро
                if (Time.time >= gatherBurstEnd + gatherPause)
                {
                    gatherBurstEnd = Time.time + Random.Range(burstTime.x, burstTime.y);
                    gatherPause = Random.Range(burstPause.x, burstPause.y) * 2f;
                }
                shooter.FireInput = Time.time < gatherBurstEnd;
                return;
            }
            goal = gatherPoint;
        }

        var move = TravelTo(goal, holdRadius).normalized + Separation();
        input.sprint = !escape.Active && Flat(goal - transform.position).magnitude > 12f;
        SetMove(move);
        UpdateStuck(move);
        TryFlip(move, false);
    }

    void Watch(Vector3 center)
    {
        input.move = Vector2.zero;
        input.sprint = false;
        DropPath();
        float t = Time.time * 0.6f + noiseSeed;
        shooter.AimTarget = center + Vector3.up * 1.3f +
                            Quaternion.Euler(0f, Mathf.Sin(t) * 120f, 0f) * Vector3.forward * 6f;
        shooter.AimInput = true;
    }

    // Место добычи: случайное из нескольких ближайших
    void ChooseGatherSpot(RaidDirector director)
    {
        gatherSpot = director.GatherSpots.RandomNear(transform.position);
        gatherSpotUntil = Time.time + gatherSpotTime;
        nextGatherCheck = 0f;
    }

    bool NearestPickup(out Vector3 position)
    {
        position = default;
        float best = pickupNoticeDistance;
        bool found = false;
        if (backpack.IsFull)
            return false;
        foreach (var pickup in Pickup.All)
        {
            if (abandonedPickups.Contains(pickup))
                continue;
            float d = Vector3.Distance(transform.position, pickup.transform.position);
            if (d < best)
            {
                best = d;
                position = pickup.transform.position;
                goalPickup = pickup;
                found = true;
            }
        }
        return found;
    }

    void Stop()
    {
        input.move = Vector2.zero;
        input.sprint = false;
        shooter.AimInput = false;
        shooter.FireInput = false;
    }

    // Цель видна, если луч от глаз до её груди первым попадает в неё, а не в стену или в союзника
    bool CanSee(Vector3 eye, CharacterHealth other)
    {
        var direction = other.Chest.position - eye;
        float nearest = float.MaxValue;
        Collider first = null;
        int count = PhysicsHits.Raycast(gameObject.scene.GetPhysicsScene(), eye, direction.normalized, direction.magnitude + 0.5f, ~0, ref SightHits);
        for (int i = 0; i < count; i++)
        {
            var hit = SightHits[i];
            if (hit.collider is CharacterController || System.Array.IndexOf(ownColliders, hit.collider) >= 0)
                continue;
            if (hit.distance < nearest)
            {
                nearest = hit.distance;
                first = hit.collider;
            }
        }
        return first != null && first.GetComponentInParent<CharacterHealth>() == other;
    }

    // Попадания луча взгляда: один массив на всех ботов, Physics.RaycastAll выделял бы новый на каждый луч
    static RaycastHit[] SightHits = new RaycastHit[64];

    // Чуть меньше радиуса зоны (ExtractionZone): на самой границе рейдер то входил бы, то выходил
    const float ExtractionHoldRadius = 3f;

    // Направление к goal: по пути, а застряв — прямо, прыжками и стрельбой. Ближе holdRadius бот на месте и просто стоит
    Vector3 TravelTo(Vector3 goal, float holdRadius = 0f)
    {
        var offset = goal - transform.position;
        float distance = Flat(offset).magnitude;
        var move = FollowPath(goal);
        if (distance < holdRadius && Mathf.Abs(offset.y) < 2f)
            return move;

        travelling = true;
        bool upward = offset.y > 1f;
        if (escape.Tick(transform.position, hasPath && pathComplete, upward))
            AbandonGoal(goal);
        if (!escape.Active)
            return move;
        // Стоит вплотную, а цель всё та же: добычу не взять (полный рюкзак) — выбираться некуда
        if (distance < 1.2f && Mathf.Abs(offset.y) < 2f)
        {
            escape.Rest(transform.position);
            AbandonGoal(goal);
            return move;
        }

        // К цели выше бот прокапывает ступеньки: повернув, он каждый раз начинал бы новую яму
        var direction = (upward ? Quaternion.identity : escape.Turn) * (hasPath && pathComplete && move != Vector3.zero ? move : Flat(offset)).normalized;
        if (escape.Shooting && (medkit == null || !medkit.IsUsing) && ObstacleAhead(direction, upward, out var point))
        {
            shooter.AimTarget = point;
            shooter.AimInput = true;
            shooter.FireInput = true;
        }
        return direction;
    }

    // Преграда вплотную впереди: по очереди у колен, груди и головы, чтобы пробить проход в рост.
    // upward — цель выше: бьёт поверх ступеньки, на которую запрыгнет, иначе копал бы туннель вбок и не поднимался
    bool ObstacleAhead(Vector3 direction, bool upward, out Vector3 point)
    {
        const float reach = 1.8f;
        float height = (upward ? 1.3f : 0.4f) + (int)(Time.time * 4f) % 3 * 0.6f;
        point = default;
        float nearest = float.MaxValue;
        bool character = false;
        int count = PhysicsHits.Raycast(gameObject.scene.GetPhysicsScene(), transform.position + Vector3.up * height, direction, reach, ~0, ref SightHits);
        for (int i = 0; i < count; i++)
        {
            var hit = SightHits[i];
            if (hit.distance >= nearest || System.Array.IndexOf(ownColliders, hit.collider) >= 0)
                continue;
            nearest = hit.distance;
            point = hit.point;
            character = hit.collider.GetComponentInParent<CharacterHealth>() != null;
        }
        return nearest < float.MaxValue && !character;
    }

    // До цели не добраться: рейдер на время забывает о ней. Порядок тот же, что в Think и Roam
    void AbandonGoal(Vector3 goal)
    {
        DropPath();
        forgetAbandoned = Time.time + AbandonMemory;
        if (target != null)
        {
            target = null;
            lastSeenTime = float.NegativeInfinity;
        }
        else if (WantsExtract)
            abandonedExit = goal;
        else if (Investigating)
            heardUntil = float.NegativeInfinity;
        else if (goalPickup != null && goalPickup.transform.position == goal)
            abandonedPickups.Add(goalPickup);
        else
            gatherSpot = -1;
    }

    // Направление по пути к goal. Пока NavMesh не собран или пути нет - прямо на goal
    Vector3 FollowPath(Vector3 goal)
    {
        if (Time.time >= nextRepath)
        {
            nextRepath = Time.time + repathInterval;
            if (escape.Active || !PathStillGood(goal))
            {
                // До ответа бот идёт по прежнему пути
                pathGoal = goal;
                if (!pathRequested)
                {
                    pathRequested = true;
                    pathRequests.Enqueue(this);
                }
            }
        }

        if (!hasPath)
            return Flat(goal - transform.position);

        while (corner < cornerCount && Flat(corners[corner] - transform.position).sqrMagnitude < 0.36f)
            corner++;
        if (corner >= cornerCount)
            return Vector3.zero;
        return Flat(corners[corner] - transform.position);
    }

    // Цель на месте, NavMesh не менялся, бот идёт вдоль своего пути: новый поиск дал бы тот же путь
    bool PathStillGood(Vector3 goal)
    {
        if (!hasPath || corner >= cornerCount || pathVersion != navMesh.Version || (goal - pathGoal).sqrMagnitude > 0.25f)
            return false;
        var from = Flat(corners[corner - 1]);
        var along = Flat(corners[corner]) - from;
        var offset = Flat(transform.position) - from;
        offset -= along * Mathf.Clamp01(Vector3.Dot(offset, along) / Mathf.Max(along.sqrMagnitude, 1e-4f));
        return offset.sqrMagnitude < 1f;
    }

    void DropPath()
    {
        hasPath = false;
        pathRequested = false;
    }

    // Точки пути: path.corners отдаёт новую копию массива при каждом чтении, поэтому точки один раз после
    // CalculatePath копируются сюда. Путь через арену с её связками на швах бывает и в сотню точек: массив растёт
    Vector3[] corners = new Vector3[64];
    int cornerCount;

    void Repath(Vector3 goal)
    {
        hasPath = false;
        if (!navMesh.HasNavMesh)
            return;

        var filter = new NavMeshQueryFilter { agentTypeID = navMesh.AgentTypeID, areaMask = NavMesh.AllAreas };
        if (!NavMesh.SamplePosition(transform.position, out var from, 2f, filter) ||
            !NavMesh.SamplePosition(goal, out var to, 4f, filter))
            return;

        // Частичный путь тоже годится: бот дойдёт до ближайшей точки и оттуда увидит цель или прыгнет
        if (!NavMesh.CalculatePath(from.position, to.position, filter, path))
            return;
        cornerCount = path.GetCornersNonAlloc(corners);
        while (cornerCount == corners.Length)
        {
            corners = new Vector3[corners.Length * 2];
            cornerCount = path.GetCornersNonAlloc(corners);
        }
        hasPath = cornerCount > 1;
        pathComplete = path.status == NavMeshPathStatus.PathComplete;
        corner = 1;
        pathVersion = navMesh.Version;
    }

    // ThirdPersonController понимает input.move относительно камеры игрока
    void SetMove(Vector3 world)
    {
        if (world.sqrMagnitude < 1e-4f)
        {
            input.move = Vector2.zero;
            return;
        }
        var local = Quaternion.Euler(0f, -cam.eulerAngles.y, 0f) * world.normalized;
        input.move = new Vector2(local.x, local.z);
    }

    // Хочет идти, а почти стоит - впереди уступ выше шага CharacterController: прыгнуть
    void UpdateStuck(Vector3 move)
    {
        bool wantsMove = move.sqrMagnitude > 1e-4f;
        bool standing = Flat(controller.velocity).sqrMagnitude < 0.09f;
        stuckTime = wantsMove && standing ? stuckTime + Time.deltaTime : 0f;
        if (stuckTime > 0.4f)
        {
            input.jump = true;
            stuckTime = 0f;
            // Прежний путь привёл к уступу: следующий поиск — заново, с этого места
            pathVersion = -1;
        }
    }

    static Vector3 Flat(Vector3 v) => new(v.x, 0f, v.z);
}
