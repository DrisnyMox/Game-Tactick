using System;
using UnityEngine;

/// <summary>
/// Набор материалов, настроек и звуков точки эвакуации. Передаётся из RaidDirector при создании точек
/// и собирается в SetupLoop.
/// </summary>
[Serializable]
public sealed class ExtractionVfxConfig
{
    [SerializeField] Material curtainMaterial;
    [SerializeField] Material holoMaterial;
    [SerializeField] Material moteMaterial;
    [SerializeField] Material streakMaterial;
    [SerializeField] Material waveMaterial;
    [SerializeField] GameAudioSettings audioSettings;
    [SerializeField] AudioClip beaconLoopClip;
    [SerializeField] AudioClip enterClip;
    [SerializeField] AudioClip chargeLoopClip;
    [SerializeField] AudioClip cancelClip;
    [SerializeField] AudioClip completeClip;

    public Material CurtainMaterial => curtainMaterial;
    public Material HoloMaterial => holoMaterial;
    public Material MoteMaterial => moteMaterial;
    public Material StreakMaterial => streakMaterial;
    public Material WaveMaterial => waveMaterial;
    public GameAudioSettings AudioSettings => audioSettings;
    public AudioClip BeaconLoopClip => beaconLoopClip;
    public AudioClip EnterClip => enterClip;
    public AudioClip ChargeLoopClip => chargeLoopClip;
    public AudioClip CancelClip => cancelClip;
    public AudioClip CompleteClip => completeClip;
}
