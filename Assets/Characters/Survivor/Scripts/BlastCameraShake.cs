using Unity.Cinemachine;
using UnityEngine;

/// <summary>
/// Импульсная тряска камеры игрока при близких взрывах (гранаты, гранатомёт) поверх штатного
/// CinemachineBasicMultiChannelPerlin, с полным восстановлением исходного профиля после затухания.
/// </summary>
public static class BlastCameraShake
{
    const float MaxShakeDistance = 26f;
    const float ShakeDuration = 0.48f;

    static CinemachineBasicMultiChannelPerlin activePerlin;
    static float baseAmplitude;
    static float baseFrequency;
    static bool hasBaseline;
    static float shakeStrength;
    static float shakeEndTime;
    static ShakeDriver driver;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        RestoreBaseline();
        activePerlin = null;
        hasBaseline = false;
        shakeStrength = 0f;
        shakeEndTime = 0f;
        driver = null;
    }

    /// <summary>Запускает затухающий толчок камеры пропорционально близости взрыва.</summary>
    public static void Trigger(Vector3 blastCenter, float maxDistance = MaxShakeDistance, float power = 1f)
    {
        var mainCam = Camera.main;
        if (mainCam == null)
            return;

        float distance = Vector3.Distance(mainCam.transform.position, blastCenter);
        if (distance >= maxDistance)
            return;

        var perlin = ResolvePerlin(mainCam);
        if (perlin == null)
            return;

        float falloff = 1f - distance / maxDistance;
        float impulse = falloff * falloff * power;
        if (impulse <= 0.02f)
            return;

        EnsureDriver();
        if (activePerlin != perlin)
        {
            RestoreBaseline();
            activePerlin = perlin;
            baseAmplitude = perlin.AmplitudeGain;
            baseFrequency = perlin.FrequencyGain;
            hasBaseline = true;
        }

        float remaining = Mathf.Max(0f, (shakeEndTime - Time.time) / ShakeDuration);
        shakeStrength = Mathf.Max(shakeStrength * remaining, impulse);
        shakeEndTime = Time.time + ShakeDuration;
    }

    static CinemachineBasicMultiChannelPerlin ResolvePerlin(Camera mainCam)
    {
        var brain = mainCam.GetComponent<CinemachineBrain>();
        if (brain != null && brain.ActiveVirtualCamera is Component camComp)
        {
            var p = camComp.GetComponent<CinemachineBasicMultiChannelPerlin>();
            if (p != null)
                return p;
        }
        var follow = Object.FindAnyObjectByType<CinemachineThirdPersonFollow>();
        return follow != null ? follow.GetComponent<CinemachineBasicMultiChannelPerlin>() : null;
    }

    static void EnsureDriver()
    {
        if (driver != null)
            return;
        var go = new GameObject("BlastCameraShakeDriver");
        Object.DontDestroyOnLoad(go);
        driver = go.AddComponent<ShakeDriver>();
    }

    static void Step()
    {
        if (!hasBaseline || activePerlin == null)
            return;

        float left = shakeEndTime - Time.time;
        if (left <= 0f)
        {
            RestoreBaseline();
            shakeStrength = 0f;
            return;
        }

        float u = left / ShakeDuration;
        float envelope = u * u;
        activePerlin.AmplitudeGain = baseAmplitude + 4.2f * shakeStrength * envelope;
        activePerlin.FrequencyGain = baseFrequency + 5.8f * shakeStrength * u;
    }

    static void RestoreBaseline()
    {
        if (hasBaseline && activePerlin != null)
        {
            activePerlin.AmplitudeGain = baseAmplitude;
            activePerlin.FrequencyGain = baseFrequency;
        }
    }

    sealed class ShakeDriver : MonoBehaviour
    {
        void LateUpdate() => Step();
        void OnDestroy() => RestoreBaseline();
    }
}
