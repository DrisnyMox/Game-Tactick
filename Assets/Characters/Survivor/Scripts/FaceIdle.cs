using UnityEngine;

/// <summary>
/// Живое лицо в покое: моргает, переводит взгляд, чуть двигает бровями и ртом, дышит ноздрями. Ничего из этого
/// не идёт по кругу: каждая черта ждёт своё случайное время, поэтому повтора не видно. Работает поверх любой
/// внешности (CharacterFace) и любой анимации тела: клипы лицо не трогают.
/// </summary>
[RequireComponent(typeof(CharacterFace))]
public class FaceIdle : MonoBehaviour
{
    [Header("Моргание")]
    [Tooltip("Пауза между морганиями, с")]
    [SerializeField] Vector2 blinkPause = new(2.2f, 5.5f);
    [SerializeField] float blinkClose = 0.07f;
    [SerializeField] float blinkHold = 0.035f;
    [SerializeField] float blinkOpen = 0.15f;
    [Range(0f, 1f)] [SerializeField] float doubleBlinkChance = 0.16f;

    [Header("Взгляд")]
    [Tooltip("Сколько глаза держатся на одной точке, с")]
    [SerializeField] Vector2 gazePause = new(0.7f, 2.8f);
    [Tooltip("Отклонение взгляда вбок и по высоте, градусы")]
    [SerializeField] Vector2 gazeRange = new(11f, 5f);
    [Tooltip("Взгляд в покое, градусы вниз: зрачок стоит посередине глазной щели")]
    [SerializeField] float gazeRest = 3f;
    [Range(0f, 1f)] [SerializeField] float lookBackChance = 0.55f;

    [Header("Мимика")]
    [Tooltip("Пауза между лёгкими движениями лица, с")]
    [SerializeField] Vector2 moodPause = new(2.5f, 6f);
    [Tooltip("Общая сила мимики")]
    [Range(0f, 2f)] [SerializeField] float strength = 1.7f;
    [Tooltip("Вдох и выдох, с")]
    [SerializeField] float breathTime = 3.6f;

    // Лёгкое движение лица: до какой силы доходят черты
    struct Mood
    {
        public float browUp, frown, squint, smile, press, jaw;
    }

    static readonly Mood[] Moods =
    {
        default,
        new() { browUp = 0.45f, jaw = 0.02f },
        new() { frown = 0.45f, squint = 0.22f },
        new() { smile = 0.30f, squint = 0.10f },
        new() { press = 0.55f, frown = 0.12f },
        new() { squint = 0.30f, browUp = 0.10f },
        new() { jaw = 0.09f, browUp = 0.15f },
        new() { smile = 0.16f, press = 0.20f }
    };

    CharacterFace face;
    CharacterHealth health;
    float blinkTime = float.PositiveInfinity;
    float nextBlink, nextGaze, nextMood;
    Vector2 gaze, gazeFrom, gazeTo;
    float gazeStart, gazeDuration;
    Mood mood, target;
    float moodSpeed;
    int lastMood;
    float phase;

    void Awake()
    {
        face = GetComponent<CharacterFace>();
        health = GetComponent<CharacterHealth>();
        phase = Random.value * 10f;
    }

    void OnEnable()
    {
        float now = Time.time;
        nextBlink = now + Random.Range(0.6f, blinkPause.x);
        nextGaze = now + Random.Range(gazePause.x, gazePause.y);
        nextMood = now + Random.Range(moodPause.x, moodPause.y) * 0.5f;
    }

    void LateUpdate()
    {
        if (!face.Visible)
            return;
        float now = Time.time, dt = Time.deltaTime;
        if (health.IsDead || health.KnockedDown)
        {
            Rest(dt, health.IsDead ? 0.92f : 0.75f);
            return;
        }
        Gaze(now);
        Express(now, dt);
        Blink(now, dt);
    }

    // Без сознания: веки опускаются, лицо расслаблено, глаза не бегают
    void Rest(float dt, float lids)
    {
        blinkTime = Mathf.MoveTowards(float.IsInfinity(blinkTime) ? 0f : Mathf.Clamp01(blinkTime), 1f, dt * 4f);
        face.Express(FaceExpression.BlinkL, lids * blinkTime);
        face.Express(FaceExpression.BlinkR, lids * blinkTime);
        target = new Mood { jaw = 0.12f };
        moodSpeed = 3f;
        Approach(dt);
        nextBlink = Time.time + 0.4f;
        if (blinkTime >= 1f)
            return;
        face.Gaze(0f, gazeRest);
    }

    void Blink(float now, float dt)
    {
        if (now >= nextBlink)
        {
            blinkTime = 0f;
            nextBlink = now + (Random.value < doubleBlinkChance ? blinkClose + blinkHold + blinkOpen + 0.06f
                : Random.Range(blinkPause.x, blinkPause.y));
        }
        float closed = 0f;
        if (!float.IsInfinity(blinkTime))
        {
            blinkTime += dt;
            // Веко падает быстро, а поднимается вдвое медленнее и мягко
            if (blinkTime < blinkClose)
                closed = blinkTime / blinkClose;
            else if (blinkTime < blinkClose + blinkHold)
                closed = 1f;
            else if (blinkTime < blinkClose + blinkHold + blinkOpen)
                closed = 1f - Mathf.SmoothStep(0f, 1f, (blinkTime - blinkClose - blinkHold) / blinkOpen);
            else
                blinkTime = float.PositiveInfinity;
        }
        // Верхнее веко едет за взглядом: смотрит вниз — прикрывается, вверх — приоткрывается
        float follow = Mathf.Clamp((gaze.y - gazeRest) * 0.018f, -0.10f, 0.16f);
        float lid = Mathf.Lerp(follow, 1f, closed);
        face.Express(FaceExpression.BlinkL, lid);
        face.Express(FaceExpression.BlinkR, lid);
    }

    void Gaze(float now)
    {
        if (now >= nextGaze)
        {
            gazeFrom = gaze;
            // Чаще взгляд возвращается вперёд, иначе персонаж всё время смотрит мимо
            gazeTo = Random.value < lookBackChance
                ? new Vector2(Random.Range(-1.5f, 1.5f), gazeRest + Random.Range(-1f, 1f))
                : new Vector2(Random.Range(-gazeRange.x, gazeRange.x), gazeRest + Random.Range(-gazeRange.y, gazeRange.y));
            float turn = (gazeTo - gazeFrom).magnitude;
            gazeStart = now;
            gazeDuration = 0.035f + turn * 0.004f;
            nextGaze = now + Random.Range(gazePause.x, gazePause.y);
            // Большой перевод взгляда обычно идёт вместе с морганием
            if (turn > 9f && Random.value < 0.6f && float.IsInfinity(blinkTime))
                nextBlink = now;
        }
        float t = Mathf.Clamp01((now - gazeStart) / Mathf.Max(gazeDuration, 0.001f));
        gaze = Vector2.Lerp(gazeFrom, gazeTo, Mathf.SmoothStep(0f, 1f, t));
        // Глаз не бывает неподвижен: мелкая дрожь фиксации
        float shake = (now + phase) * 1.7f;
        face.Gaze(gaze.x + (Mathf.PerlinNoise(shake, 0.3f) - 0.5f) * 0.9f, gaze.y + (Mathf.PerlinNoise(0.7f, shake) - 0.5f) * 0.6f);
    }

    void Express(float now, float dt)
    {
        if (now >= nextMood)
        {
            // После любого движения лицо возвращается в покой
            int next = lastMood != 0 && Random.value < 0.6f ? 0 : Random.Range(1, Moods.Length);
            lastMood = next;
            target = Moods[next];
            float power = strength * Random.Range(0.6f, 1f);
            target.browUp *= power;
            target.frown *= power;
            target.squint *= power;
            target.smile *= power;
            target.press *= power;
            target.jaw *= power;
            moodSpeed = Random.Range(2.2f, 5f);
            nextMood = now + Random.Range(moodPause.x, moodPause.y) * (next == 0 ? 1f : 0.6f);
        }
        Approach(dt);
        float breath = Mathf.Sin((now + phase) * 2f * Mathf.PI / breathTime);
        face.Express(FaceExpression.Nostrils, Mathf.Max(0f, breath) * 0.6f * strength);
    }

    void Approach(float dt)
    {
        float k = 1f - Mathf.Exp(-moodSpeed * dt);
        mood.browUp = Mathf.Lerp(mood.browUp, target.browUp, k);
        mood.frown = Mathf.Lerp(mood.frown, target.frown, k);
        mood.squint = Mathf.Lerp(mood.squint, target.squint, k);
        mood.smile = Mathf.Lerp(mood.smile, target.smile, k);
        mood.press = Mathf.Lerp(mood.press, target.press, k);
        mood.jaw = Mathf.Lerp(mood.jaw, target.jaw, k);
        // Лицо чуть «дышит» и между движениями: медленный шум на бровях и углах рта
        float slow = (Time.time + phase) * 0.35f;
        face.Express(FaceExpression.BrowUp, mood.browUp + Mathf.PerlinNoise(slow, 1.1f) * 0.12f * strength);
        face.Express(FaceExpression.BrowFrown, mood.frown);
        face.Express(FaceExpression.Squint, mood.squint + Mathf.PerlinNoise(2.3f, slow) * 0.06f * strength);
        face.Express(FaceExpression.Smile, mood.smile + Mathf.PerlinNoise(slow, 4.7f) * 0.10f * strength);
        face.Express(FaceExpression.LipPress, mood.press);
        face.Express(FaceExpression.JawOpen, mood.jaw);
    }
}
