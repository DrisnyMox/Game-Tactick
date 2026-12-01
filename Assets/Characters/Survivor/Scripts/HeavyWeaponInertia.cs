using UnityEngine;

/// <summary>Инерция орудия относительно хвата: ускорение таза смещает короб, поворот корпуса запаздывает на дуле.</summary>
internal sealed class HeavyWeaponInertia
{
    Vector3 previousWrist, previousVelocity, previousAim;
    DampedSpring wristSpring, rotationSpring;
    bool initialized;

    public void Reset() => initialized = false;

    public void Apply(Transform body, float aimWeight, float dt, ref Vector3 wrist, ref Quaternion facing, float rotationScale = 1f)
    {
        Vector3 forward = facing * Vector3.forward;
        Vector3 travel = wrist - previousWrist;
        if (!initialized || dt > 0.15f || travel.sqrMagnitude > 1f)
        {
            previousWrist = wrist;
            previousAim = forward;
            previousVelocity = Vector3.zero;
            wristSpring = rotationSpring = default;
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
        wristSpring.Velocity -= Vector3.Scale(change, new Vector3(0.20f, 0.24f, 0.15f));
        wristSpring.Velocity = Vector3.ClampMagnitude(wristSpring.Velocity, 1.1f);
        Vector3 up = body.up;
        float yaw = Vector3.SignedAngle(Vector3.ProjectOnPlane(previousAim, up), Vector3.ProjectOnPlane(forward, up), up);
        float pitch = Vector3.Angle(forward, up) - Vector3.Angle(previousAim, up);
        previousAim = forward;
        rotationSpring.Offset.x -= Mathf.Clamp(pitch, -25f, 25f) * 0.65f;
        rotationSpring.Offset.y -= Mathf.Clamp(yaw, -25f, 25f) * 0.72f;
        rotationSpring.Velocity += new Vector3(change.y * 32f - change.z * 9f, 0f, change.x * 20f);
        rotationSpring.Velocity = Vector3.ClampMagnitude(rotationSpring.Velocity, 140f);

        wristSpring.Advance(dt, 8f, 11f);
        rotationSpring.Advance(dt, 8f, 11f);
        wristSpring.Offset = Vector3.ClampMagnitude(wristSpring.Offset, 0.055f);
        rotationSpring.Offset = Vector3.ClampMagnitude(rotationSpring.Offset, 9f);

        // При прицеливании хват жёстче, но приземление и перенос веса по-прежнему видны.
        float response = Mathf.Lerp(1f, 0.32f, aimWeight);
        wrist += body.TransformDirection(wristSpring.Offset * response);
        facing *= Quaternion.Euler(rotationSpring.Offset * (response * rotationScale));
    }
}
