using UnityEngine;

/// <summary>
/// Живое лицо в покое: моргает, переводит взгляд, чуть двигает бровями и ртом, дышит ноздрями, а время от времени
/// задумывается: водит губами из стороны в сторону, вытягивает и поджимает их. Шеей и головой заведует IdleHead,
/// взгляд и голова поворачиваются вместе. Ничего из этого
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

    [Header("Раздумье")]
    [Tooltip("Пауза между раздумьями, с")]
    [SerializeField] Vector2 thinkPause = new(2f, 4.5f);
    [Tooltip("Сколько положений рта сменяется за одно раздумье, от и до")]
    [SerializeField] Vector2Int thinkSteps = new(2, 4);
    [Tooltip("Сколько держится одно положение рта, с")]
    [SerializeField] Vector2 thinkHold = new(0.6f, 1.5f);
    [Range(0f, 1f)] [SerializeField] float thinkStrength = 1f;

    [Header("Шея и голова")]
    [SerializeField] IdleHead head = new();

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

    // Положение рта в раздумье. side — в какую сторону уехали губы: знак выбирается случаем
    struct Mouth
    {
        public float side, pucker, shrug, press;
    }

    static readonly Mouth[] Mouths =
    {
        new() { side = 0.95f, pucker = 0.45f },
        new() { side = 0.80f, press = 0.55f },
        new() { pucker = 0.85f },
        new() { shrug = 0.85f, press = 0.45f },
        new() { side = 0.50f, shrug = 0.65f, press = 0.30f },
        new() { side = -0.45f, press = 0.95f }
    };

    // Пока внешность правят в редакторе, рот и голова стоят: иначе ползунки не с чем сравнить
    const float EditCalm = 2.5f;
    // Дальше этого глаза в глазницах не уходят, градусы: остальное доворачивает голова
    static readonly Vector2 EyeLimit = new(15f, 9f);

    CharacterFace face;
    CharacterHealth health;
    float blinkTime = float.PositiveInfinity;
    float nextBlink, nextGaze, nextMood;
    // look — точка взгляда относительно тела, gaze — поворот глаз в глазницах
    Vector2 look, gaze, gazeFrom, gazeTo;
    float gazeStart, gazeDuration;
    Mood mood, target;
    float moodSpeed;
    int lastMood;
    float phase;
    Mouth mouth, mouthTarget, mouthSpeed;
    float nextThought, mouthTime = 0.2f;
    int stepsLeft, lastMouth;
    float lastSide = 1f;
    bool thinking;

    void Awake()
    {
        face = GetComponent<CharacterFace>();
        health = GetComponent<CharacterHealth>();
        head.Init(gameObject);
        phase = Random.value * 10f;
    }

    void OnEnable()
    {
        float now = Time.time;
        nextBlink = now + Random.Range(0.6f, blinkPause.x);
        nextGaze = now + Random.Range(gazePause.x, gazePause.y);
        nextMood = now + Random.Range(moodPause.x, moodPause.y) * 0.5f;
        nextThought = now + Random.Range(1f, thinkPause.x);
    }

    void LateUpdate()
    {
        // Вне кадра аниматор не пишет кости: повороты головы копились бы кадр за кадром
        if (!face.OnScreen)
            return;
        float now = Time.time, dt = Time.deltaTime;
        bool down = health.IsDead || health.KnockedDown;
        // Голова видна и со спины, поэтому движется, даже когда лица не видно
        if (!down)
        {
            if (head.TryTurn(now, now - face.ShownAt < EditCalm))
                LookTo(new Vector2(head.Target.y, gazeRest + head.Target.x), now, Random.Range(gazePause.x, gazePause.y));
            head.Apply(now, dt, Breath(now));
        }
        if (!face.Visible)
            return;
        if (down)
        {
            Rest(dt, health.IsDead ? 0.92f : 0.75f);
            return;
        }
        Think(now);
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
        StopThinking(Time.time);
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
            // Чаще взгляд возвращается туда, куда повёрнута голова, иначе персонаж всё время смотрит мимо
            var ahead = new Vector2(head.Target.y, gazeRest + head.Target.x);
            LookTo(ahead + (Random.value < lookBackChance
                ? new Vector2(Random.Range(-1.5f, 1.5f), Random.Range(-1f, 1f))
                : new Vector2(Random.Range(-gazeRange.x, gazeRange.x), Random.Range(-gazeRange.y, gazeRange.y))),
                now, Random.Range(gazePause.x, gazePause.y));
        }
        float t = Mathf.Clamp01((now - gazeStart) / Mathf.Max(gazeDuration, 0.001f));
        look = Vector2.Lerp(gazeFrom, gazeTo, Mathf.SmoothStep(0f, 1f, t));
        // Взгляд задан относительно тела: глаза прыгают к точке сразу, а пока голова доезжает, возвращаются к середине
        gaze.x = Mathf.Clamp(look.x - head.Turn.y, -EyeLimit.x, EyeLimit.x);
        gaze.y = gazeRest + Mathf.Clamp(look.y - gazeRest - head.Turn.x, -EyeLimit.y, EyeLimit.y);
        // Глаз не бывает неподвижен: мелкая дрожь фиксации
        float shake = (now + phase) * 1.7f;
        face.Gaze(gaze.x + (Mathf.PerlinNoise(shake, 0.3f) - 0.5f) * 0.9f, gaze.y + (Mathf.PerlinNoise(0.7f, shake) - 0.5f) * 0.6f);
    }

    void LookTo(Vector2 to, float now, float hold)
    {
        gazeFrom = look;
        gazeTo = to;
        float turn = (gazeTo - gazeFrom).magnitude;
        gazeStart = now;
        gazeDuration = 0.035f + turn * 0.004f;
        nextGaze = now + hold;
        // Большой перевод взгляда обычно идёт вместе с морганием
        if (turn > 9f && Random.value < 0.6f && float.IsInfinity(blinkTime))
            nextBlink = now;
    }

    // Раздумье: несколько положений рта подряд, затем рот возвращается в покой
    void Think(float now)
    {
        if (now - face.ShownAt < EditCalm)
        {
            StopThinking(now);
            return;
        }
        if (now < nextThought)
            return;
        if (!thinking)
            StartThinking(now);
        if (stepsLeft-- <= 0)
        {
            StopThinking(now);
            return;
        }
        // Сдвиг по кругу: два одинаковых положения подряд не выпадают
        lastMouth = (lastMouth + Random.Range(1, Mouths.Length)) % Mouths.Length;
        mouthTarget = Mouths[lastMouth];
        // Губы чаще перекатываются на другую сторону, чем остаются на прежней
        if (Random.value < 0.7f)
            lastSide = -lastSide;
        float power = thinkStrength * Random.Range(0.8f, 1f);
        mouthTarget.side *= power * lastSide;
        mouthTarget.pucker *= power;
        mouthTarget.shrug *= power;
        mouthTarget.press *= power;
        mouthTime = Random.Range(0.13f, 0.24f);
        nextThought = now + Random.Range(thinkHold.x, thinkHold.y);
    }

    void StartThinking(float now)
    {
        thinking = true;
        stepsLeft = Random.Range(thinkSteps.x, thinkSteps.y + 1);
        // Задумался: взгляд уходит в сторону, брови чуть сдвинуты или подняты. Улыбка с поджатым ртом спорит, её нет
        if (Random.value < 0.75f)
        {
            float side = Random.value < 0.5f ? -1f : 1f;
            head.Think(side, now);
            LookTo(new Vector2(head.Target.y + side * Random.Range(0.4f, 0.8f) * gazeRange.x,
                gazeRest + head.Target.x + Random.Range(-1f, 0.4f) * gazeRange.y), now, Random.Range(1.2f, 2.6f));
        }
        target = Random.value < 0.6f ? new Mood { frown = 0.35f * strength, squint = 0.12f * strength }
            : new Mood { browUp = 0.35f * strength };
        moodSpeed = 3f;
        lastMood = 1;
        nextMood = float.PositiveInfinity;
    }

    void StopThinking(float now)
    {
        mouthTarget = default;
        mouthTime = 0.28f;
        if (thinking)
            nextMood = now + 0.3f;
        thinking = false;
        nextThought = now + Random.Range(thinkPause.x, thinkPause.y);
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
        face.Express(FaceExpression.Nostrils, Mathf.Max(0f, Breath(now)) * 0.6f * strength);
    }

    float Breath(float now) => Mathf.Sin((now + phase) * 2f * Mathf.PI / breathTime);

    void Approach(float dt)
    {
        float k = 1f - Mathf.Exp(-moodSpeed * dt);
        mood.browUp = Mathf.Lerp(mood.browUp, target.browUp, k);
        mood.frown = Mathf.Lerp(mood.frown, target.frown, k);
        mood.squint = Mathf.Lerp(mood.squint, target.squint, k);
        mood.smile = Mathf.Lerp(mood.smile, target.smile, k);
        mood.press = Mathf.Lerp(mood.press, target.press, k);
        mood.jaw = Mathf.Lerp(mood.jaw, target.jaw, k);
        // Губы трогаются и останавливаются плавно, а пока держатся на месте, чуть жуют
        mouth.side = Mathf.SmoothDamp(mouth.side, mouthTarget.side, ref mouthSpeed.side, mouthTime, float.PositiveInfinity, dt);
        mouth.pucker = Mathf.SmoothDamp(mouth.pucker, mouthTarget.pucker, ref mouthSpeed.pucker, mouthTime, float.PositiveInfinity, dt);
        mouth.shrug = Mathf.SmoothDamp(mouth.shrug, mouthTarget.shrug, ref mouthSpeed.shrug, mouthTime, float.PositiveInfinity, dt);
        mouth.press = Mathf.SmoothDamp(mouth.press, mouthTarget.press, ref mouthSpeed.press, mouthTime, float.PositiveInfinity, dt);
        float chew = 1f + (Mathf.PerlinNoise((Time.time + phase) * 1.6f, 8.3f) - 0.5f) * 0.5f;
        face.Express(FaceExpression.MouthSide, Mathf.Clamp(mouth.side * chew, -1f, 1f));
        face.Express(FaceExpression.Pucker, Mathf.Clamp01(mouth.pucker * chew));
        face.Express(FaceExpression.LipShrug, Mathf.Clamp01(mouth.shrug * chew));
        // Лицо чуть «дышит» и между движениями: медленный шум на бровях и углах рта
        float slow = (Time.time + phase) * 0.35f;
        face.Express(FaceExpression.BrowUp, mood.browUp + Mathf.PerlinNoise(slow, 1.1f) * 0.12f * strength);
        face.Express(FaceExpression.BrowFrown, mood.frown);
        face.Express(FaceExpression.Squint, mood.squint + Mathf.PerlinNoise(2.3f, slow) * 0.06f * strength);
        face.Express(FaceExpression.Smile, mood.smile + Mathf.PerlinNoise(slow, 4.7f) * 0.10f * strength);
        face.Express(FaceExpression.LipPress, Mathf.Clamp01(mood.press + mouth.press));
        face.Express(FaceExpression.JawOpen, mood.jaw);
    }
}
