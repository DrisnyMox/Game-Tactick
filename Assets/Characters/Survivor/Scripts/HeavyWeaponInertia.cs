using UnityEngine;

/// <summary>Инерция орудия относительно хвата: ускорение таза смещает короб, поворот корпуса запаздывает на дуле.</summary>
internal sealed class HeavyWeaponInertia
{
    Vector3 previousWrist, previousVelocity, previousAim;
    Vector3 offset, offsetSpeed, angles, angleSpeed;
    bool initialized;

    public void Reset() => initialized = false;

    public void Apply(Transform body, float aimWeight, float dt, ref Vector3 wrist, ref Quaternion facing)
    {
        Vector3 forward = facing * Vector3.forward;
        Vector3 travel = wrist - previousWrist;
        if (!initialized || dt > 0.15f || travel.sqrMagnitude > 1f)
        {
            previousWrist = wrist;
            previousAim = forward;
            previousVelocity = offset = offsetSpeed = angles = angleSpeed = Vector3.zero;
            initialized = true;
            return;
        }
        if (dt <= 0f)
            return;

        Vector3 velocity = travel / dt;
        Vector3 change = body.InverseTransformDirection(velocity - previousVelocity);
        previousVelocity = velocity;
        previousWrist = wrist;

        // Резкое торможение и касание земли сообщают пружине импульс.
        offsetSpeed -= Vector3.Scale(change, new Vector3(0.20f, 0.24f, 0.15f));
        offsetSpeed = Vector3.ClampMagnitude(offsetSpeed, 1.1f);
        Vector3 up = body.up;
        float yaw = Vector3.SignedAngle(Vector3.ProjectOnPlane(previousAim, up), Vector3.ProjectOnPlane(forward, up), up);
        float pitch = Vector3.Angle(forward, up) - Vector3.Angle(previousAim, up);
        previousAim = forward;
        angles.x -= Mathf.Clamp(pitch, -25f, 25f) * 0.65f;
        angles.y -= Mathf.Clamp(yaw, -25f, 25f) * 0.72f;
        angleSpeed += new Vector3(change.y * 32f - change.z * 9f, 0f, change.x * 20f);
        angleSpeed = Vector3.ClampMagnitude(angleSpeed, 140f);

        Advance(ref offset, ref offsetSpeed, dt);
        Advance(ref angles, ref angleSpeed, dt);
        offset = Vector3.ClampMagnitude(offset, 0.055f);
        angles = Vector3.ClampMagnitude(angles, 9f);

        // При прицеливании хват жёстче, но приземление и перенос веса по-прежнему видны.
        float response = Mathf.Lerp(1f, 0.32f, aimWeight);
        wrist += body.TransformDirection(offset * response);
        facing *= Quaternion.Euler(angles * response);
    }

    static void Advance(ref Vector3 displacement, ref Vector3 speed, float dt)
    {
        // Точное решение затухающей пружины за кадр, в том числе при переменном FPS.
        const float damping = 8f, frequency = 11f;
        float decay = Mathf.Exp(-damping * dt);
        float cosine = Mathf.Cos(frequency * dt);
        float sine = Mathf.Sin(frequency * dt);
        Vector3 quadrature = (speed + damping * displacement) / frequency;
        speed = decay * (speed * cosine - (frequency * displacement + damping * quadrature) * sine);
        displacement = decay * (displacement * cosine + quadrature * sine);
    }
}
