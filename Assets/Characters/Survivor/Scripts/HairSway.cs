using System;
using UnityEngine;

/// <summary>
/// Живые волосы: пряди и хвосты причёски плавно отстают от головы, ложатся обратно, свисают при наклоне и относятся
/// назад на бегу. Каждая прядь — цепочка костей под головой (Tools/Blender/place_hair.py), сустав возвращается к своему
/// месту на причёске быстро и почти без раскачки: пружинящие волосы смотрятся как желе, а перегашенные — как патока. Изгиб идёт от корня к концу одной дугой,
/// толчки от шагов большей частью гасит steadyUp. Прядь не заходит внутрь головы и шеи глубже, чем лежала, не гнётся дальше maxAngle
/// и ложится на плечи. Считается после анимации, IdleHead и прицела. Кости и числа ставит Tools/Unity/SetupHair.cs.
/// </summary>
[DefaultExecutionOrder(170)]
public class HairSway : MonoBehaviour
{
    [Serializable]
    struct Strand
    {
        public Transform[] bones;
        [Tooltip("Конец пряди в осях её последней кости")]
        public Vector3 tip;
        [Tooltip("Соседние пряди, −1 — нет: каре качается вместе, а не вразнобой")]
        public int left, right;
        [Tooltip("Частота качания, Гц: меньше — тяжелее и длиннее")]
        public float frequency;
        [Tooltip("Затухание: 0 — качается долго, 1 — не качается")]
        public float damping;
        public float maxAngle;
        [Tooltip("Насколько прядь может качнуться к голове и шее, м")]
        public float inward;
    }

    [SerializeField] Renderer hair;
    [SerializeField] Transform head;
    [SerializeField] Transform leftShoulder;
    [SerializeField] Transform rightShoulder;
    [SerializeField] Strand[] strands;
    [Tooltip("Верх и плечи в осях головы, когда она стоит прямо. Причёску включают посреди игры, снимать их с позы поздно")]
    [SerializeField] Vector3 restUp, restLeftShoulder, restRightShoulder;
    [Tooltip("Доля силы тяжести: насколько прядь свисает, когда голова наклонена")]
    [SerializeField] float weight = 0.65f;
    [Tooltip("Сопротивление воздуха: насколько волосы относит назад на бегу")]
    [SerializeField] float drag = 1.1f;
    [Tooltip("Насколько соседние пряди тянут друг друга")]
    [Range(0f, 1f)] [SerializeField] float together = 0.4f;
    [Tooltip("Доля движения головы, которую волосы проходят вместе с ней, не отставая: по земле и вверх-вниз (шаги, ступеньки)")]
    [Range(0f, 1f)] [SerializeField] float steady = 0.3f, steadyUp = 0.7f;
    [Tooltip("Насколько следующий сустав продолжает изгиб предыдущего: 1 — прядь гнётся одной дугой")]
    [Range(0f, 1f)] [SerializeField] float arc = 0.75f;
    [Tooltip("Радиус плеч, м")]
    [SerializeField] float shoulderRadius = 0.075f;

    const float Step = 1f / 90f;
    const int MaxSteps = 6;
    // Предел угла в расчёте — запас: на вид прядь мягко упирается в maxAngle в Pose
    const float HardLimit = 2f;
    // Дальше этого голова за кадр сама не сдвигается: игрока переставили
    const float Teleport = 1.5f;

    // Точки всех прядей подряд: суставы и конец. Место — в осях головы
    Vector3[] rest, outward, from, to, position, velocity;
    float[] length, clearance;
    Quaternion[] turn;
    int[] start;
    Vector3 lastHead;
    bool awake;

    void Awake()
    {
        start = new int[strands.Length + 1];
        for (int s = 0; s < strands.Length; s++)
            start[s + 1] = start[s] + strands[s].bones.Length + 1;
        int count = start[^1];
        rest = new Vector3[count];
        outward = new Vector3[count];
        from = new Vector3[count];
        to = new Vector3[count];
        position = new Vector3[count];
        velocity = new Vector3[count];
        length = new float[count];
        clearance = new float[count];
        turn = new Quaternion[count];

        // Кости прядей до первого Pose стоят на своих местах относительно головы, как бы она ни была повёрнута
        float scale = head.lossyScale.x;
        for (int s = 0; s < strands.Length; s++)
        {
            var bones = strands[s].bones;
            for (int i = start[s]; i < start[s + 1]; i++)
            {
                int k = i - start[s];
                bool tip = k == bones.Length;
                var world = tip ? bones[k - 1].TransformPoint(strands[s].tip) : bones[k].position;
                rest[i] = head.InverseTransformPoint(world);
                if (!tip)
                    turn[i] = Quaternion.Inverse(head.rotation) * bones[k].rotation;
                if (k > 0)
                    length[i] = Vector3.Distance(world, head.TransformPoint(rest[i - 1]));
                // Наружу — от оси шеи, поперёк неё
                outward[i] = Vector3.ProjectOnPlane(rest[i], restUp).normalized;
                // Плечо не выталкивает прядь оттуда, где она лежит в покое
                clearance[i] = Mathf.Min(shoulderRadius,
                    Distance(rest[i], restLeftShoulder, restRightShoulder, out _) * scale - 0.004f);
            }
        }
    }

    void OnEnable() => awake = false;

    void LateUpdate()
    {
        if (!hair.isVisible)
        {
            awake = false;
            return;
        }
        float dt = Time.deltaTime;
        if (dt <= 0f)
            return;
        var headPosition = head.position;
        for (int i = 0; i < rest.Length; i++)
            to[i] = head.TransformPoint(rest[i]);
        bool moved = awake;
        if (!awake || (headPosition - lastHead).sqrMagnitude > Teleport * Teleport || dt > 0.25f)
        {
            Array.Copy(to, position, to.Length);
            Array.Copy(to, from, to.Length);
            Array.Clear(velocity, 0, velocity.Length);
            awake = true;
            moved = false;
        }
        // Часть пути волосы проходят вместе с головой. Иначе каждый шаг бега и каждая ступенька вокселя — удар по прядям
        var carry = headPosition - lastHead;
        carry = new Vector3(carry.x * steady, carry.y * steadyUp, carry.z * steady);
        for (int i = 0; i < position.Length && moved; i++)
        {
            position[i] += carry;
            from[i] += carry;
        }
        lastHead = headPosition;

        int steps = Mathf.Clamp(Mathf.CeilToInt(dt / Step), 1, MaxSteps);
        float h = dt / steps;
        var headTurn = head.rotation;
        // Причёска уже уложена с учётом тяжести: тянет только разница, когда голова наклонена
        var sag = (Vector3.down + headTurn * restUp) * (9.8f * weight);
        for (int step = 1; step <= steps; step++)
            Simulate(h, (float)step / steps, dt, sag, headTurn);
        Pose(headTurn);
        Array.Copy(to, from, to.Length);
    }

    void Simulate(float h, float part, float dt, Vector3 sag, Quaternion headTurn)
    {
        for (int s = 0; s < strands.Length; s++)
        {
            ref var strand = ref strands[s];
            int first = start[s];
            position[first] = Vector3.Lerp(from[first], to[first], part);
            float pull = strand.frequency * 2f * Mathf.PI;
            var bend = Quaternion.identity;
            for (int i = first + 1; i < start[s + 1]; i++)
            {
                var home = Vector3.Lerp(from[i], to[i], part);
                var homeVelocity = (to[i] - from[i]) / dt;
                var parentHome = Vector3.Lerp(from[i - 1], to[i - 1], part);
                // Место сустава ведёт предыдущий: прядь гнётся дугой, а не ломается волной
                var goal = position[i - 1] + Quaternion.Slerp(Quaternion.identity, bend, arc) * (home - parentHome);
                var before = position[i];
                var v = velocity[i];
                var beside = Pull(strand.left, i - first, part, before - home) + Pull(strand.right, i - first, part, before - home);
                v += (pull * pull * (goal - before + beside) + 2f * strand.damping * pull * (homeVelocity - v) - drag * v + sag) * h;
                var p = before + v * h;

                // Внутрь головы и шеи — не глубже, чем разрешено, наружу свободно
                var side = headTurn * outward[i];
                float depth = -Vector3.Dot(p - home, side) - strand.inward;
                if (depth > 0f)
                    p += side * depth;
                if (clearance[i] > 0f)
                {
                    float gap = Distance(p, leftShoulder.position, rightShoulder.position, out var nearest);
                    if (gap < clearance[i] && gap > 1e-4f)
                        p = nearest + (p - nearest) * (clearance[i] / gap);
                }
                var direction = Vector3.RotateTowards(home - parentHome, p - position[i - 1], strand.maxAngle * HardLimit * Mathf.Deg2Rad, 0f);
                p = position[i - 1] + direction.normalized * length[i];
                bend = Quaternion.FromToRotation(home - parentHome, direction);
                position[i] = p;
                velocity[i] = (p - before) / h;
            }
        }
    }

    // Сосед тянет к своему отклонению
    Vector3 Pull(int neighbour, int joint, float part, Vector3 shift)
    {
        if (neighbour < 0)
            return default;
        int i = Mathf.Min(start[neighbour] + joint, start[neighbour + 1] - 1);
        return (position[i] - Vector3.Lerp(from[i], to[i], part) - shift) * (together * 0.5f);
    }

    // До отрезка между плечами
    static float Distance(Vector3 p, Vector3 a, Vector3 b, out Vector3 nearest)
    {
        var line = b - a;
        nearest = a + line * Mathf.Clamp01(Vector3.Dot(p - a, line) / line.sqrMagnitude);
        return Vector3.Distance(p, nearest);
    }

    void Pose(Quaternion headTurn)
    {
        for (int s = 0; s < strands.Length; s++)
        {
            var bones = strands[s].bones;
            var at = position[start[s]];
            for (int k = 0; k < bones.Length; k++)
            {
                int i = start[s] + k;
                Vector3 home = to[i + 1] - to[i], now = position[i + 1] - position[i];
                // Чем ближе к пределу, тем труднее гнуть: об жёсткий предел прядь стукалась бы
                float angle = Vector3.Angle(home, now), limit = strands[s].maxAngle;
                float shown = limit * (float)Math.Tanh(angle / limit);
                var bend = Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation(home, now), angle > 0.01f ? shown / angle : 1f);
                bones[k].SetPositionAndRotation(at, bend * headTurn * turn[i]);
                at += bend * home;
            }
        }
    }
}
