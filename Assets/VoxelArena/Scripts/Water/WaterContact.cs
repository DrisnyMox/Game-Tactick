using UnityEngine;

/// <summary>
/// Слежение за одной точкой тела у воды: вошла — всплеск, движется на поверхности — круги, вышла — капает.
/// Тело (обломок, граната, кость рэгдолла) зовёт Track каждый шаг физики. Скорость считается по пути точки,
/// поэтому учтено и вращение: у падающего ствола верхушка бьёт по воде быстрее комля.
/// </summary>
public struct WaterContact
{
    // Медленнее этого, м/с, вход в воду без всплеска: только круг
    const float SplashSpeed = 0.9f;
    // Быстрее не бывает: это перенос в другое место, а не полёт
    const float TeleportSpeed = 90f;

    Vector3 last;
    bool tracked, wet;
    float path;

    /// <summary>Точка в воде</summary>
    public bool Wet => wet;

    /// <summary>Тело собрано заново или перенесено: первый замер запомнит, в воде ли точка, без всплеска</summary>
    public void Reset() => tracked = false;

    /// <param name="whole">Размер всего тела, м, если точек у него несколько: по нему звук</param>
    public void Track(WaterFx fx, Vector3 point, float radius, float dt, bool sound = true, float whole = 0f)
    {
        var velocity = (point - last) / dt;
        bool known = tracked && velocity.sqrMagnitude < TeleportSpeed * TeleportSpeed;
        last = point;
        tracked = true;

        bool overWater = fx.TrySurface(point, out float surface);
        // Запас, чтобы качание воды не давало всплесков лежащему на границе
        bool now = overWater && point.y - radius < surface + (wet ? 0.05f : 0f);
        bool before = wet;
        wet = now;
        if (!known)
        {
            path = 0f;
            return;
        }

        var at = new Vector3(point.x, surface, point.z);
        if (now && !before)
        {
            // Вошёл сбоку, с берега: брызг меньше, чем при падении
            float speed = Mathf.Max(-velocity.y, velocity.magnitude * 0.5f);
            if (speed >= SplashSpeed)
                fx.Impact(at, velocity.normalized * speed, radius, sound, whole: whole);
            else
                fx.Wake(at, radius, speed);
            path = 0f;
            return;
        }
        if (before && !now)
        {
            if (overWater)
                fx.Drip(at, radius);
            return;
        }
        // Утонул целиком: поверхность не трогает
        if (!now || point.y + radius < surface)
            return;
        velocity.y = 0f;
        float drift = velocity.magnitude;
        path += drift * dt;
        if (path < 0.3f + radius)
            return;
        path = 0f;
        fx.Wake(at, radius, drift);
    }
}
