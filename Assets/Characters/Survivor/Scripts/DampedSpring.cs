using UnityEngine;

/// <summary>Смещение и скорость вдоль трёх осей с плавным возвратом к исходной позе.</summary>
internal struct DampedSpring
{
    public Vector3 Offset;
    public Vector3 Velocity;

    public void Advance(float dt, float damping, float frequency)
    {
        if (Offset == Vector3.zero && Velocity == Vector3.zero)
        {
            this = default;
            return;
        }

        // Точное решение затухающей пружины за кадр, в том числе при переменном FPS.
        float decay = Mathf.Exp(-damping * dt);
        float cosine = Mathf.Cos(frequency * dt);
        float sine = Mathf.Sin(frequency * dt);
        Vector3 quadrature = (Velocity + damping * Offset) / frequency;
        Velocity = decay * (Velocity * cosine - (frequency * Offset + damping * quadrature) * sine);
        Offset = decay * (Offset * cosine + quadrature * sine);
    }
}
