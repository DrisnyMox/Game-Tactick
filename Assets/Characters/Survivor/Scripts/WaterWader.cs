using UnityEngine;

/// <summary>
/// Персонаж в воде. На ногах: там, где нога пересекает поверхность, идут круги, каждый взмах даёт брызги, прыжок
/// с берега — всплеск. Рэгдоллом: каждая часть тела входит в воду сама (WaterContact). Звук шагов по воде — CharacterFootsteps.
/// CharacterHealth вешает компонент в Awake.
/// </summary>
[DefaultExecutionOrder(160)]
public class WaterWader : MonoBehaviour
{
    // Медленнее этого, м/с, персонаж ступает осторожно и не брызгает
    const float StepSpeed = 0.8f;
    // Стопа быстрее тела во столько раз — нога на взмахе, медленнее — стоит на дне
    const float SwingRatio = 1.25f, PlantRatio = 0.5f;
    // Падение быстрее этого, м/с, — всплеск всем телом, а не шаг
    const float DiveSpeed = 3.2f;
    const float TeleportSpeed = 40f;

    struct Leg
    {
        public Transform hip, knee, foot;
        public Vector3 last;
        public bool wet;
        public float path;
        public Vector3 lastFoot;
        // Стопа постояла на дне, потом пошла вперёд: на взмахе всплеск ровно один
        public bool planted, swinging;
    }

    struct Part
    {
        public Transform bone;
        public Rigidbody body;
        // Точка в осях кости: у голени это ступня, у плеча локоть, а не сустав, от которого кость начинается
        public Vector3 local;
        public float radius;
        public WaterContact contact;
    }

    readonly Leg[] legs = new Leg[2];
    Part[] parts;
    Vector3 lastRoot;
    float nextIdle;
    CharacterFootsteps footsteps;
    bool wasRagdoll;

    public void Init(Animator animator, Rigidbody[] bones, Transform hips, Transform chest, Transform head)
    {
        legs[0] = NewLeg(animator, HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot);
        legs[1] = NewLeg(animator, HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot);
        parts = new Part[bones.Length];
        for (int i = 0; i < bones.Length; i++)
        {
            var bone = bones[i].transform;
            float radius = bone == hips || bone == chest ? 0.24f : bone == head ? 0.13f : 0.09f;
            var local = radius < 0.1f && bones[i].TryGetComponent<CapsuleCollider>(out var capsule) ? capsule.center * 1.9f : Vector3.zero;
            parts[i] = new Part { bone = bone, body = bones[i], radius = radius, local = local };
        }
        lastRoot = transform.position;
        footsteps = GetComponent<CharacterFootsteps>();
    }

    static Leg NewLeg(Animator animator, HumanBodyBones hip, HumanBodyBones knee, HumanBodyBones foot) => new()
    {
        hip = animator.GetBoneTransform(hip), knee = animator.GetBoneTransform(knee), foot = animator.GetBoneTransform(foot),
    };

    void OnEnable() => lastRoot = transform.position;

    // Кости уже в позе кадра: после анимации, IK и прицеливания
    void LateUpdate()
    {
        var fx = WaterFx.Current;
        float dt = Time.deltaTime;
        if (fx == null || dt <= 0f)
            return;

        bool ragdoll = !parts[0].body.isKinematic;
        if (ragdoll)
        {
            for (int i = 0; i < parts.Length; i++)
            {
                ref var part = ref parts[i];
                if (!wasRagdoll)
                    part.contact.Reset();
                part.contact.Track(fx, part.bone.TransformPoint(part.local), part.radius, dt, part.radius > 0.2f);
            }
            lastRoot = parts[0].bone.position;
        }
        else
            Walk(fx, dt);
        wasRagdoll = ragdoll;
    }

    void Walk(WaterFx fx, float dt)
    {
        var root = transform.position;
        var velocity = (root - lastRoot) / dt;
        lastRoot = root;
        // Встал после рэгдолла, появился в новом месте: ноги «перепрыгнули», а не пробежали
        bool jumped = wasRagdoll || velocity.sqrMagnitude > TeleportSpeed * TeleportSpeed;

        bool dived = false;
        bool anyWet = false;
        for (int i = 0; i < legs.Length; i++)
        {
            ref var leg = ref legs[i];
            bool wet = TryWaterline(fx, leg, out var at);
            anyWet |= wet;
            var foot = leg.foot.position;
            var swing = (foot - leg.lastFoot) / dt;
            swing.y = 0f;
            leg.lastFoot = foot;
            var walk = new Vector3(velocity.x, 0f, velocity.z);
            float pace = walk.magnitude;
            if (jumped)
            {
                leg.wet = wet;
                leg.last = at;
                leg.planted = leg.swinging = false;
                continue;
            }
            if (leg.planted && pace > StepSpeed && swing.magnitude > pace * SwingRatio)
            {
                leg.planted = false;
                leg.swinging = true;
            }
            if (wet && !leg.wet)
            {
                leg.path = 0f;
                leg.swinging = false;
                // Звук — когда ноги коснулись воды, а не дна: иначе всплеск видно раньше, чем слышно
                footsteps.EnterWater(at, -velocity.y);
                if (velocity.y < -DiveSpeed)
                {
                    if (!dived)
                        fx.Impact(new Vector3(root.x, at.y, root.z), velocity, 0.3f, sound: false, foam: 0.45f);
                    dived = true;
                }
                else if (pace > StepSpeed)
                    fx.Step(at, walk, 0.85f);
                else
                    fx.Wake(at, 0.09f, 1.2f);
            }
            // Всплеск там, где нога уже обогнала тело: при отрыве от дна он оставался бы у бегущего за спиной
            else if (wet && leg.swinging && Vector3.Dot(at - root, walk) > 0f)
            {
                leg.swinging = false;
                leg.path = 0f;
                fx.Step(at, walk);
            }
            else if (!wet && leg.wet)
            {
                // Мелко: стопа вышла из воды раньше, чем обогнала тело, и стряхнула воду
                if (leg.swinging && pace > StepSpeed)
                    fx.Step(leg.last, walk, 0.5f);
                else
                    fx.Drip(leg.last, 0.1f);
                leg.swinging = false;
            }
            else if (wet)
                Stride(fx, ref leg, at, dt);
            if (swing.magnitude < pace * PlantRatio)
                leg.planted = true;
            leg.wet = wet;
            leg.last = at;
        }

        // Стоит в воде: редкие слабые круги от ног
        if (anyWet && !jumped && velocity.sqrMagnitude < 0.05f && Time.time >= nextIdle)
        {
            nextIdle = Time.time + Random.Range(0.9f, 1.7f);
            var leg = legs[Random.Range(0, legs.Length)];
            if (leg.wet)
                fx.Wake(leg.last, 0.1f, 0.35f);
        }
    }

    static void Stride(WaterFx fx, ref Leg leg, Vector3 at, float dt)
    {
        var speed = (at - leg.last) / dt;
        speed.y = 0f;
        float fast = speed.magnitude;
        leg.path += fast * dt;
        // На бегу круги реже: вплотную друг к другу они сливались бы в пружину
        if (leg.path > 0.3f + 0.24f * fast)
        {
            leg.path = 0f;
            // Чуть впереди ноги: круг расходится от того места, куда она пришла
            fx.Wake(at + speed * 0.04f, 0.1f, fast);
        }
    }

    // Точка, где нога пересекает поверхность. Нога сухая, если стопа над водой; ушла под воду целиком — точка у бедра
    static bool TryWaterline(WaterFx fx, in Leg leg, out Vector3 at)
    {
        Vector3 foot = leg.foot.position;
        bool water = fx.TrySurface(foot, out float surface);
        at = new Vector3(foot.x, surface, foot.z);
        // Кость стопы — лодыжка, подошва ниже
        if (!water || foot.y - 0.07f > surface)
            return false;
        if (foot.y >= surface)
            return true;
        Vector3 knee = leg.knee.position, hip = leg.hip.position;
        Vector3 low = knee.y >= surface ? foot : knee;
        Vector3 high = knee.y >= surface ? knee : hip;
        at = Vector3.Lerp(low, high, Mathf.InverseLerp(low.y, high.y, surface));
        at.y = surface;
        return true;
    }
}
