using UnityEngine;

/// <summary>
/// Замечает, что идущий ShooterBot застрял, и ведёт попытки выбраться: путь кончился на выступе или в кармане между
/// обломками, или дорогу перекрыло то, чего нет в NavMesh. Попытка — идти мимо пути, прямо к цели, каждая следующая
/// чуть в сторону; преграду впереди бот расстреливает (Shooting). Не помогло — цель бросают (Tick вернёт true).
/// </summary>
sealed class BotEscape
{
    // Столько секунд топчется на месте — застрял. Прыжок через уступ (0,4 с стоя и сам прыжок) сюда укладывается
    const float NoticeTime = 2f;
    // Ушёл от места дальше — сдвинулся, м
    const float FreeDistance = 1.5f;
    // Застрял снова ближе этого к прежнему месту — это то же застревание, и попытки считаются дальше, м
    const float SamePlace = 5f;
    const float AttemptTime = 4f;
    // Цель выше: прокопать ступеньки наверх дольше, чем пробиться сквозь стену
    const float DigTime = 10f;
    // Прошлая попытка кончилась раньше — это уже новое застревание, хоть и на том же месте
    const float SameTime = 30f;
    // Начало попытки — просто идти и прыгать: спрыгнуть с выступа выстрелы не помогут
    const float ShootAfter = 1f;
    static readonly float[] Turns = { 0f, 50f, -50f };

    Vector3 place, firstPlace;
    float placeTime, attemptEnd, shootFrom;
    int attempt;

    /// <summary>Бот выбирается: путь ищется заново, пока не станет полным</summary>
    public bool Active { get; private set; }
    /// <summary>Пора стрелять в преграду на пути</summary>
    public bool Shooting => Active && Time.time > shootFrom;
    /// <summary>Куда повернуть от прямого направления в этой попытке</summary>
    public Quaternion Turn => Quaternion.Euler(0f, Turns[attempt], 0f);

    /// <summary>Бот стоит нарочно: добывает, осматривается, ведёт бой</summary>
    public void Rest(Vector3 position)
    {
        Active = false;
        place = position;
        placeTime = Time.time;
    }

    /// <summary>Кадр ходьбы к цели. pathComplete — путь с этого места доходит до цели,
    /// upward — цель выше бота. true — выбраться не вышло</summary>
    public bool Tick(Vector3 position, bool pathComplete, bool upward)
    {
        bool moved = (position - place).sqrMagnitude > FreeDistance * FreeDistance;
        if (!Active)
        {
            if (moved)
                Rest(position);
            else if (Time.time - placeTime > NoticeTime)
                return Begin(position, upward);
            return false;
        }
        if (moved && pathComplete)
        {
            // Попытка помогла, но если бот вернётся сюда же, начинать надо со следующей
            attempt++;
            Rest(position);
            return false;
        }
        if (Time.time < attemptEnd)
            return false;
        attempt++;
        StartAttempt(upward);
        return GaveUp(position);
    }

    void StartAttempt(bool upward)
    {
        shootFrom = Time.time + ShootAfter;
        attemptEnd = Time.time + (upward ? DigTime : AttemptTime);
    }

    // true — здесь уже испробованы все попытки: бот каждый раз сдвигался, но застревал рядом снова
    bool Begin(Vector3 position, bool upward)
    {
        if ((position - firstPlace).sqrMagnitude > SamePlace * SamePlace || Time.time - attemptEnd > SameTime)
        {
            attempt = 0;
            firstPlace = position;
        }
        if (GaveUp(position))
            return true;
        Active = true;
        place = position;
        StartAttempt(upward);
        return false;
    }

    bool GaveUp(Vector3 position)
    {
        if (attempt < Turns.Length)
            return false;
        attempt = 0;
        Rest(position);
        return true;
    }
}
