using UnityEngine;

/// <summary>
/// Живые мелочи на базе: катер качается на волнах лагуны, ветряк мастерской крутится на ветру,
/// сигнальный маяк и фонари мягко дышат светом.
/// </summary>
public class BaseAmbientEffects : MonoBehaviour
{
    [SerializeField] Transform boat;
    [SerializeField] Transform windTurbineRotor;
    [SerializeField] float turbineRpm = 14f;
    [SerializeField] float boatHeave = 0.045f;
    [SerializeField] float boatRollDegrees = 2.2f;
    [SerializeField] float boatPitchDegrees = 1.4f;
    [SerializeField] Light beaconLight;
    [SerializeField] Light[] warmLanterns;

    Vector3 boatOrigin;
    Quaternion boatBaseRotation;
    Vector3 turbineSpinAxis = Vector3.forward;
    float beaconBaseIntensity;
    float[] lanternBaseIntensities;

    void Start()
    {
        boatOrigin = boat.localPosition;
        boatBaseRotation = boat.localRotation;
        var s = windTurbineRotor.GetComponent<MeshFilter>().sharedMesh.bounds.size;
        turbineSpinAxis = s.x <= s.y && s.x <= s.z ? Vector3.right : s.y <= s.z ? Vector3.up : Vector3.forward;
        beaconBaseIntensity = beaconLight.intensity;
        lanternBaseIntensities = new float[warmLanterns.Length];
        for (int i = 0; i < warmLanterns.Length; i++)
            lanternBaseIntensities[i] = warmLanterns[i].intensity;
    }

    void Update()
    {
        float t = Time.time;
        float heave = Mathf.Sin(t * 1.35f) * boatHeave;
        float roll = Mathf.Sin(t * 1.15f + 0.6f) * boatRollDegrees;
        float pitch = Mathf.Cos(t * 0.95f) * boatPitchDegrees;
        boat.localPosition = boatOrigin + Vector3.up * heave;
        boat.localRotation = boatBaseRotation * Quaternion.Euler(pitch, 0f, roll);

        windTurbineRotor.Rotate(turbineSpinAxis, turbineRpm * 6f * Time.deltaTime, Space.Self);

        beaconLight.intensity = beaconBaseIntensity * (0.9f + 0.14f * Mathf.Sin(t * 2.4f));

        for (int i = 0; i < warmLanterns.Length; i++)
        {
            float flicker = 0.93f + 0.07f * Mathf.Sin(t * (3.2f + i * 1.1f) + i * 2.1f);
            warmLanterns[i].intensity = lanternBaseIntensities[i] * flicker;
        }
    }
}
