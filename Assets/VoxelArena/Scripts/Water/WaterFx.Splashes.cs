using Unity.Mathematics;
using UnityEngine;
using Random = UnityEngine.Random;

/// <summary>Рецепты всплесков: сколько чего и с какой скоростью вылетает от пули, тела, шага и взрыва</summary>
public sealed partial class WaterFx
{
    /// <summary>Пуля вошла в воду: узкий высокий фонтанчик. scale меньше 1 — дробина</summary>
    public void Bullet(Vector3 at, Vector3 direction, float scale = 1f, bool sound = true)
    {
        if (!InRange(at, splashRange))
            return;
        var lean = new Vector3(direction.x, 0f, direction.z) * 0.9f;
        // Фонтанчик и низкий венец у его основания
        Crown(at, 0.075f * scale, Random.Range(0.75f, 1.15f) * scale, 0.12f, 0.62f);
        Crown(at, 0.17f * scale, 0.26f * scale, 0.7f, 0.42f);
        for (int i = 0; i < 3; i++)
            Sheet(at + Flat(0.03f), Vector3.up * (Random.Range(2.8f, 4.6f) * scale) + lean * scale + Flat(0.5f), Random.Range(0.07f, 0.12f) * scale, 0.9f);
        Drops(at, Mathf.RoundToInt(14 * scale), 0.05f, 1.1f, 4.6f * scale, 0.03f, lean);
        Ring(at, 2f * scale + 0.3f, 1.1f, 1.3f);
        Later(0.15f, at, 1.4f * scale + 0.2f, 1f);
        Foam(at, 1.1f * scale, 1.3f);
        if (sound)
            PlaySplash(at, 0.12f, 0.7f);
    }

    /// <summary>Тело вошло в воду в точке at со скоростью velocity. radius — его размер, м, foam — доля пены, меньше 1 — и брызги цвета воды с белыми гребнями</summary>
    public void Impact(Vector3 at, Vector3 velocity, float radius, bool sound = true, float foam = 1f, float whole = 0f)
    {
        if (!InRange(at, splashRange))
            return;
        if (impactFrame != Time.frameCount)
        {
            impactFrame = Time.frameCount;
            impactCount = 0;
        }
        if (++impactCount > MaxImpactsPerFrame)
            return;

        radius = Mathf.Clamp(radius, 0.04f, 1.1f);
        float speed = velocity.magnitude;
        float power = Mathf.Clamp01(speed / 10f);
        float force = Mathf.Sqrt(power * Mathf.Clamp01(radius * 1.6f + 0.15f));
        var along = new Vector3(velocity.x, 0f, velocity.z) * 0.22f;

        float white = foam < 1f ? 0.5f : 1f;
        // Корона вокруг тела, с её края срываются клочья
        Crown(at, radius * 1.15f + 0.03f, Mathf.Lerp(0.16f, 1.6f, force), 0.42f, 0.38f + 0.62f * force, white);
        int crown = Mathf.RoundToInt(Mathf.Lerp(2f, 14f, force));
        float turn = Random.value;
        for (int i = 0; i < crown; i++)
        {
            var side = Side(turn + i / (float)crown + Random.Range(-0.03f, 0.03f));
            float up = Mathf.Lerp(1.1f, 5.2f, force) * Random.Range(0.65f, 1.1f);
            var start = at + side * (radius * 0.75f);
            Sheet(start, side * (0.5f + 1.9f * force) + Vector3.up * up + along, Mathf.Lerp(0.07f, 0.24f, force) * Random.Range(0.7f, 1.4f), 1f, white);
        }

        Drops(at, Mathf.RoundToInt(Mathf.Lerp(5f, 44f, force)), radius * 0.8f, 1f, Mathf.Lerp(2f, 6.4f, force), foam < 1f ? 0.02f : Mathf.Lerp(0.025f, 0.055f, force), along, white);
        if (force > 0.6f)
            for (int i = 0; i < 3; i++)
                Mist(at + Flat(radius) + Vector3.up * 0.3f, Side(Random.value) * 0.6f + Vector3.up * 0.9f, radius * 1.6f, 0.16f);

        float size = radius * 5f + 0.5f + force * 3.2f;
        Ring(at, size, 0.8f + size * 0.22f, 0.6f + 0.5f * force);
        Later(0.16f, at, size * 0.7f, 0.5f + 0.4f * force);
        if (force > 0.15f)
            Foam(at, (radius * 4.2f + force * 2f) * foam, (1.2f + force * 2.2f) * foam);
        // Капли падают вокруг и дают свои круги
        for (int i = Mathf.RoundToInt(force * 8f); i > 0; i--)
            Later(Random.Range(0.4f, 0.55f + force * 0.6f), at + Side(Random.value) * Random.Range(radius, radius + 0.4f + force * 1.8f), Random.Range(0.25f, 0.5f), 0.5f);
        if (sound)
            PlaySplash(at, Mathf.Max(radius, whole), speed);
    }

    /// <summary>Тело движется, пересекая поверхность: круг от него и пена, если оно крупное и быстрое</summary>
    public void Wake(Vector3 at, float radius, float speed)
    {
        if (!InRange(at, wakeRange))
            return;
        float strength = Mathf.Clamp01(speed / 4.5f);
        Ring(at, radius * 2f + 0.8f + strength * 1.7f, 0.9f + strength * 0.7f, 0.6f + 1.2f * strength);
        // Нога и рука воду не взбивают: пятна пены от каждого шага сливались в белую дорогу
        if (strength > 0.2f && radius > 0.15f)
            Foam(at, radius * 2f + 0.4f + 0.7f * strength, 0.7f + strength * 0.9f);
    }

    /// <summary>
    /// Шаг по воде: нога в точке at, персонаж идёт со скоростью velocity. Вода и пена вместе: струи цвета воды
    /// с белыми гребнями, мелкие капли, пятно пены и круги. scale меньше 1 — стопа только опустилась в воду
    /// </summary>
    public void Step(Vector3 at, Vector3 velocity, float scale = 1f)
    {
        if (!InRange(at, wakeRange))
            return;
        var flat = new Vector3(velocity.x, 0f, velocity.z);
        // Обычный шаг тоже должен быть виден с камеры за спиной, поэтому не с нуля
        float strength = Mathf.Lerp(0.35f, 1f, Mathf.InverseLerp(1.5f, 5.3f, flat.magnitude));
        var ahead = flat.normalized;
        // Летят почти вровень с бегущим, иначе он сразу их обгонит
        var along = flat * 0.7f;
        float rise = Mathf.Lerp(2f, 3.7f, strength) * Mathf.Sqrt(scale);

        // Невысокий венец у ноги, из него вылетают тонкие струйки
        Crown(at + ahead * 0.06f, 0.13f * scale + 0.02f, Mathf.Lerp(0.16f, 0.34f, strength) * scale, 0.7f, 0.34f + 0.04f * strength, foam: 0.6f);
        int jets = Mathf.RoundToInt(Mathf.Lerp(8f, 18f, strength) * scale);
        for (int i = 0; i < jets; i++)
        {
            // Поровну влево и вправо: камера за спиной, и брызги прямо вперёд закрыло бы тело
            var way = Quaternion.AngleAxis((i % 2 == 0 ? 1f : -1f) * Random.Range(20f, 100f), Vector3.up) * ahead;
            Sheet(at + way * 0.12f, way * (Mathf.Lerp(0.8f, 2f, strength) * Random.Range(0.5f, 1.2f)) + Vector3.up * (rise * Random.Range(0.5f, 1f)) + along,
                Mathf.Lerp(0.05f, 0.085f, strength) * Random.Range(0.7f, 1.3f), 1f, foam: Random.Range(0.2f, 0.9f));
        }
        int drops = Mathf.RoundToInt(Mathf.Lerp(20f, 64f, strength) * scale);
        Drops(at + ahead * 0.05f, drops, 0.12f, rise * 0.4f, rise * 1.15f, 0.016f, along, foam: 0f);
        Drops(at + ahead * 0.05f, drops / 2, 0.12f, rise * 0.4f, rise * 1.15f, 0.013f, along, foam: 0.95f);
        Ring(at, (1.3f + 0.7f * strength) * scale + 0.2f, 1f + 0.2f * strength, 2f);
        // Одно пятно на шаг: меньше шага, поэтому на бегу пятна не сливаются в белую дорогу
        Foam(at, (0.65f + 0.5f * strength) * scale, 0.8f + 0.4f * strength, 1f);
        // Капли падают рядом и дают свои круги
        for (int i = Mathf.RoundToInt(Mathf.Lerp(1f, 4f, strength) * scale); i > 0; i--)
            Later(Random.Range(0.3f, 0.6f), at + along * 0.5f + Side(Random.value) * Random.Range(0.25f, 0.8f), Random.Range(0.25f, 0.45f), 0.6f);
    }

    /// <summary>С вынутой из воды ноги или вещи капает</summary>
    public void Drip(Vector3 at, float radius)
    {
        if (!InRange(at, wakeRange))
            return;
        Ring(at, radius * 2f + 0.5f, 0.8f, 0.4f);
        Drops(at + Vector3.up * 0.12f, 3, radius, 0.1f, 0.5f, 0.018f, Vector3.zero, foam: 0f);
    }

    /// <summary>
    /// Взрыв в center с радиусом radius. В воде и у самой поверхности — столб воды, венец, ударный круг и пена,
    /// на берегу рядом с водой — брызги только с той стороны, где вода
    /// </summary>
    public void Blast(Vector3 center, float radius)
    {
        if (!ready)
            return;
        TryRestLevel(center, out float rest);
        float top = rest + Sway;
        float height = center.y - top;
        float reach = radius * 0.4f;
        // Высоко над водой волна её почти не поднимает
        float force = 1f - Mathf.Clamp01(height / reach);
        if (force <= 0.05f)
            return;
        var at = new Vector3(center.x, top, center.z);
        float scale = radius / 7f;
        bool inWater = TryRestLevel(center, out _);

        if (inWater)
        {
            // Столб в широкой чаше, верх столба срывается клочьями
            float tall = Mathf.Sqrt(scale) * force;
            Crown(at, 0.55f * scale, 5.2f * tall, 0.13f, 1.7f);
            Crown(at, 1f * scale, 3.3f * tall, 0.3f, 1.4f);
            Crown(at, 1.9f * scale, 1.7f * tall, 0.85f, 1.15f);
            int column = Mathf.RoundToInt(20 * force);
            for (int i = 0; i < column; i++)
            {
                float core = i / (float)column;
                Sheet(at + Flat(0.7f * scale * core), Vector3.up * (Mathf.Lerp(10.5f, 6f, core) * Random.Range(0.75f, 1.05f) * tall) + Flat(1.7f * core + 0.4f),
                    Random.Range(0.3f, 0.6f) * scale, 1f);
            }
            Ring(at, radius * 2.5f, 1.7f, 1.6f * force);
            Later(0.22f, at, radius * 1.9f, 1.2f * force);
            Later(0.5f, at, radius * 1.4f, 0.9f * force);
            Foam(at, radius * 1.9f * force, 4.5f);
            PlayBlast(at, force);
        }

        // Венец и капли — отовсюду, где вокруг центра вода
        const int Around = 30;
        int wet = 0;
        for (int i = 0; i < Around; i++)
        {
            var side = Side((i + Random.value * 0.7f) / Around);
            float away = radius * (inWater ? Random.Range(0.1f, 0.2f) : Random.Range(0.2f, 0.62f));
            var start = at + side * away;
            if (!TryRestLevel(start, out _))
                continue;
            wet++;
            Sheet(start, side * (Random.Range(3f, 5.8f) * force) + Vector3.up * (Random.Range(3.4f, 6.8f) * force * Mathf.Sqrt(scale)), Random.Range(0.22f, 0.45f) * scale * (inWater ? 1f : 1.5f), 1f);
            // Берег: у воды нет общего столба, каждый кусок поднимается сам
            if (!inWater && i % 2 == 0)
                Crown(start, 0.45f * scale, Random.Range(1f, 2.1f) * force, 0.35f, Random.Range(0.7f, 1f));
            Drops(start, 5, 0.3f, 3f, 9f * force, 0.06f, side * (3.5f * force));
            if (i % 3 == 0)
                Mist(start + Vector3.up * Random.Range(0.3f, 1.6f), side * 1.6f + Vector3.up * Random.Range(1f, 2.6f), Random.Range(1.6f, 2.8f) * scale, 0.26f);
            // Поднятая вода ещё секунду сыплется обратно
            Later(Random.Range(0.8f, 1.9f), at + side * Random.Range(radius * 0.15f, radius * 0.75f), Random.Range(0.4f, 0.9f), 0.7f, 2);
        }
        if (!inWater && wet > 0)
            PlayBlast(at, force * 0.6f * wet / Around);
    }

    // ---------- Частицы ----------

    static Vector3 Side(float turn) => new(Mathf.Cos(turn * Mathf.PI * 2f), 0f, Mathf.Sin(turn * Mathf.PI * 2f));

    static Vector3 Flat(float radius)
    {
        var p = Random.insideUnitCircle * radius;
        return new Vector3(p.x, 0f, p.y);
    }

    // Цвет частицы кругов — не цвет: r — сила волны, g — пена, b — насколько пена белее солнечного света. Высота — без качания: его добавляет шейдер, как у воды
    void Ring(Vector3 at, float size, float life, float wave) => Lay(at, size, life, new Color(Mathf.Clamp01(wave * 0.5f), 0f, 0f, 1f));

    void Foam(Vector3 at, float size, float life, float white = 0f) => Lay(at, size, life, new Color(0f, 1f, white, 1f));

    void Lay(Vector3 at, float size, float life, Color kind)
    {
        if (!TryRestLevel(at, out float y))
            return;
        at.y = y;
        ripples.Emit(new ParticleSystem.EmitParams
        {
            position = at, velocity = Vector3.zero, startSize = size, startLifetime = life, startColor = kind,
        }, 1);
    }

    // Красный канал цвета частицы — не цвет: доля пены: 1 — белая взбитая вода, 0 — цвета самой воды
    static Color Look(float foam, float opacity) => new(foam, 1f, 1f, opacity);

    // Стенка воды: radius у поверхности, height, развал наружу flare
    void Crown(Vector3 at, float radius, float height, float flare, float life, float foam = 1f)
    {
        if (!TryRestLevel(at, out float y))
            return;
        at.y = y;
        crowns.Emit(new ParticleSystem.EmitParams
        {
            position = at, velocity = Vector3.zero, startSize3D = new Vector3(radius, height, flare), startLifetime = life, startColor = Look(foam, 1f),
        }, 1);
    }

    // Живёт, пока не упадёт обратно
    static float Airtime(float up) => Mathf.Max(0.22f, 2f * up / 9.81f);

    void Sheet(Vector3 at, Vector3 velocity, float size, float opacity, float foam = 1f) =>
        sheets.Emit(new ParticleSystem.EmitParams
        {
            position = at, velocity = velocity, startSize = size, startColor = Look(foam, opacity),
            startLifetime = Airtime(velocity.y) * Random.Range(0.8f, 1f),
        }, 1);

    void Drops(Vector3 at, int count, float spread, float minUp, float maxUp, float size, Vector3 along, float foam = 1f)
    {
        for (int i = 0; i < count; i++)
        {
            var velocity = Flat(1f) * (0.35f * maxUp + 0.35f) + Vector3.up * Random.Range(minUp, maxUp) + along * Random.Range(0.5f, 1.3f);
            drops.Emit(new ParticleSystem.EmitParams
            {
                position = at + Flat(spread), velocity = velocity, startSize = size * Random.Range(0.6f, 1.5f),
                startColor = Look(foam, 1f), startLifetime = Airtime(velocity.y) * 1.03f,
            }, 1);
        }
    }

    void Mist(Vector3 at, Vector3 velocity, float size, float opacity) =>
        mist.Emit(new ParticleSystem.EmitParams
        {
            position = at, velocity = velocity, startSize = size, startLifetime = Random.Range(0.9f, 1.7f),
            startColor = new Color(1f, 1f, 1f, opacity), rotation = Random.Range(0f, 360f),
        }, 1);
}
