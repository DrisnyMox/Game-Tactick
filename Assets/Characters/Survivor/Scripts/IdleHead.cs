using System;
using UnityEngine;
using Random = UnityEngine.Random;

/// <summary>
/// Шея и голова игрока в покое: раз в несколько секунд он поворачивает или наклоняет голову, а между поворотами
/// она чуть покачивается и поднимается на вдохе. Поворот делят шея и голова. Накладывается поверх клипа тела,
/// в ходьбе, прицеливании и других действиях плавно уходит. Ведёт его FaceIdle: глаза трогаются раньше головы.
/// </summary>
[Serializable]
public sealed class IdleHead
{
    [Tooltip("Сколько голова держится в одном положении, с")]
    [SerializeField] Vector2 pause = new(2.4f, 5.5f);
    [Tooltip("Самый большой поворот: наклон вперёд, вбок, к плечу, градусы")]
    [SerializeField] Vector3 range = new(7f, 17f, 6f);
    [Range(0f, 1f)] [SerializeField] float lookBackChance = 0.4f;
    [Tooltip("Покачивание между поворотами: наклон, поворот, к плечу, градусы")]
    [SerializeField] Vector3 sway = new(1.6f, 2.4f, 1.6f);
    [Tooltip("Насколько голова поднимается на вдохе, градусы")]
    [SerializeField] float breath = 0.9f;
    [Tooltip("Доля поворота, которую берёт шея")]
    [Range(0f, 1f)] [SerializeField] float neckShare = 0.45f;

    // Раньше этого, с, новый поворот не перебивает прежний: голова дёргалась бы туда-сюда
    const float MinHold = 1.6f;

    static readonly int SpeedId = Animator.StringToHash("Speed");

    Transform root, neck, head;
    Animator animator;
    SurvivorShooter shooter;
    SurvivorMedkit medkit;
    GrenadeThrower grenades;
    SurvivorAcrobatics acrobatics;
    CharacterHealth health;
    Vector3 pose, speed, target;
    float turnTime = 0.3f, lastTurn = float.NegativeInfinity, nextTurn, weight, phase;

    /// <summary>Куда голова повёрнута сейчас и куда едет: x — вниз, y — вправо, градусы</summary>
    public Vector2 Turn { get; private set; }
    public Vector2 Target => target * weight;

    public void Init(GameObject body)
    {
        root = body.transform;
        animator = body.GetComponent<Animator>();
        neck = animator.GetBoneTransform(HumanBodyBones.Neck);
        head = animator.GetBoneTransform(HumanBodyBones.Head);
        shooter = body.GetComponent<SurvivorShooter>();
        medkit = body.GetComponent<SurvivorMedkit>();
        grenades = body.GetComponent<GrenadeThrower>();
        acrobatics = body.GetComponent<SurvivorAcrobatics>();
        health = body.GetComponent<CharacterHealth>();
        phase = Random.value * 50f;
        nextTurn = Time.time + Random.Range(0.5f, pause.x);
    }

    /// <summary>
    /// Пора ли сменить положение головы. calm — внешность правят в редакторе: голова возвращается прямо и только дышит
    /// </summary>
    public bool TryTurn(float now, bool calm)
    {
        if (calm)
        {
            target = Vector3.zero;
            turnTime = 0.35f;
            nextTurn = now + Random.Range(0.3f, 1f);
            return false;
        }
        if (now < nextTurn || weight < 0.5f)
            return false;
        // Из поворота голова чаще возвращается вперёд, иначе персонаж всё время отвёрнут
        bool back = Mathf.Abs(target.y) > 5f && Random.value < lookBackChance;
        float side = Random.value < 0.5f ? -1f : 1f;
        TurnTo(back
            ? new Vector3(Random.Range(-1.5f, 1.5f), Random.Range(-2.5f, 2.5f), Random.Range(-1.5f, 1.5f))
            : new Vector3(Random.Range(-0.8f, 1f) * range.x, side * Random.Range(0.3f, 1f) * range.y, Random.Range(-1f, 1f) * range.z), now);
        return true;
    }

    /// <summary>Повернуть голову: наклон вниз, поворот вправо, наклон к плечу, градусы</summary>
    void TurnTo(Vector3 to, float now)
    {
        // Большой поворот дольше малого, но ненамного
        turnTime = Random.Range(0.17f, 0.24f) + (to - target).magnitude * 0.005f;
        target = to;
        lastTurn = now;
        nextTurn = now + Random.Range(pause.x, pause.y);
    }

    /// <summary>Задумался: голова уходит за взглядом и клонится к плечу</summary>
    public void Think(float side, float now)
    {
        if (now - lastTurn < MinHold)
            return;
        TurnTo(new Vector3(Random.Range(-0.9f, 0.6f) * range.x, side * Random.Range(0.35f, 0.8f) * range.y,
            -side * Random.Range(0.4f, 1f) * range.z), now);
    }

    /// <summary>Каждый кадр после аниматора. inhale — дыхание, от −1 до 1</summary>
    public void Apply(float now, float dt, float inhale)
    {
        bool busy = shooter.AimWeight > 0f || shooter.Reloading || medkit.IsUsing || grenades.IsActive || acrobatics.IsFlipping
            || health.IsJumpingOrFlipping || animator.GetFloat(SpeedId) > 0.4f;
        weight = Mathf.MoveTowards(weight, busy ? 0f : 1f, dt * (busy ? 5f : 1.6f));
        pose = Vector3.SmoothDamp(pose, target, ref speed, turnTime, float.PositiveInfinity, dt);
        if (weight <= 0f)
        {
            Turn = Vector2.zero;
            return;
        }
        // Шум Перлина не повторяется по кругу, поэтому покачивание не похоже на маятник
        float t = (now + phase) * 0.32f;
        var offset = pose + new Vector3(Noise(t, 0.4f) * sway.x - inhale * breath, Noise(t * 0.8f, 3.6f) * sway.y, Noise(t * 0.9f, 7.2f) * sway.z);
        offset *= Mathf.SmoothStep(0f, 1f, weight);
        Turn = offset;
        // Оси — тела: клип держит голову под своим углом, поворот от него не зависит
        var facing = root.rotation;
        var back = Quaternion.Inverse(facing);
        neck.rotation = facing * Quaternion.Euler(offset * neckShare) * back * neck.rotation;
        head.rotation = facing * Quaternion.Euler(offset * (1f - neckShare)) * back * head.rotation;
    }

    static float Noise(float x, float y) => (Mathf.PerlinNoise(x, y) - 0.5f) * 2f;
}
