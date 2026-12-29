using UnityEngine;

/// <summary>
/// Расстояние обычной камеры за спиной игрока, которое он выбирает колесом мыши. Прицел и бросок гранаты
/// подъезжают к плечу от него, но сами от колеса не зависят.
/// Обычный класс, как TightCamera: создаёт и вызывает его SurvivorShooter, у ботов его нет.
/// </summary>
public class CameraZoom
{
    // Метров на щелчок колеса
    const float Step = 0.5f;
    // Как быстро камера доезжает до выбранного расстояния (1/с): без этого щелчки видны рывками
    const float Speed = 12f;

    // Выбор общий для базы и вылазки: камера у каждой сцены своя, и иначе он сбрасывался бы при каждом переходе.
    // null — игрок колесо не трогал, расстояние берётся из сцены
    static float? chosen;

    readonly float min, max;
    float goal;

    /// <summary>Расстояние камеры в этом кадре, м</summary>
    public float Distance { get; private set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => chosen = null;

    public CameraZoom(float sceneDistance, float min, float max)
    {
        this.min = min;
        this.max = max;
        goal = Distance = chosen ?? sceneDistance;
    }

    /// <summary>Сдвинуть на столько щелчков колеса: от себя (больше нуля) — ближе</summary>
    public void Scroll(float notches)
    {
        goal = Mathf.Clamp(goal - notches * Step, min, max);
        chosen = goal;
    }

    /// <summary>Подвести камеру к выбранному расстоянию. Звать каждый кадр</summary>
    public void Update() => Distance = Mathf.Lerp(Distance, goal, 1f - Mathf.Exp(-Speed * Time.deltaTime));
}
