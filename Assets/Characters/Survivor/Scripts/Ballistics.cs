using UnityEngine;

/// <summary>
/// Полёт тела без сопротивления воздуха: под каким углом пустить тело с этой скоростью, чтобы оно упало в точку.
/// Им бот бросает гранату (GrenadeThrower.ThrowAt), а гранатомёт пускает снаряд в точку под прицелом (SurvivorShooter)
/// </summary>
public static class Ballistics
{
    /// <summary>
    /// Скорость вылета (модуль speed) к точке на delta от места вылета. high — навесом (через укрытие), иначе низкой
    /// дугой. Точка дальше, чем долетает тело, — вылет под 45°, тело падает с недолётом
    /// </summary>
    public static Vector3 LaunchVelocity(Vector3 delta, float speed, bool high)
    {
        var flat = new Vector3(delta.x, 0f, delta.z);
        float x = Mathf.Max(flat.magnitude, 0.1f);
        float g = -Physics.gravity.y;
        float v2 = speed * speed;
        // Угол по дальности x и высоте delta.y: из уравнения полёта тела
        float discriminant = v2 * v2 - g * (g * x * x + 2f * delta.y * v2);
        float angle = discriminant < 0f
            ? 45f * Mathf.Deg2Rad
            : Mathf.Atan((v2 + (high ? 1f : -1f) * Mathf.Sqrt(discriminant)) / (g * x));
        var direction = flat / x;
        return direction * (Mathf.Cos(angle) * speed) + Vector3.up * (Mathf.Sin(angle) * speed);
    }
}
