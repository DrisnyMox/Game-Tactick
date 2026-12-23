using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Визуальный комплекс, анимации и звук точки эвакуации:
///  * наземное тактическое кольцо с 360° дугой прогресса и сонарными волнами;
///  * вертикальный голографический барьер периметра, читаемый поверх причалов, воды и склонов;
///  * двухслойный объёмный луч-маяк в небо (внешний ореол + горячий стержень);
///  * парящий над головами 3D-маяк с контр-вращающимися гирокольцами и 4 угловыми маркерами на рельефе;
///  * спиральный вихрь частиц и персональное кольцо привязки под ногами эвакуирующегося;
///  * реактивные переходы (ожидание → захват → ускорение отсчёта → срыв/кульминация) и 3D-звук.
/// </summary>
public sealed class ExtractionZoneVisuals : MonoBehaviour
{
    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    static readonly int OuterColorId = Shader.PropertyToID("_OuterColor");
    static readonly int ModeId = Shader.PropertyToID("_Mode");
    static readonly int ProgressId = Shader.PropertyToID("_Progress");
    static readonly int ActivationId = Shader.PropertyToID("_Activation");
    static readonly int PulseId = Shader.PropertyToID("_Pulse");
    static readonly int FlashId = Shader.PropertyToID("_Flash");
    static readonly int NoiseScaleId = Shader.PropertyToID("_NoiseScale");
    static readonly int ScrollSpeedId = Shader.PropertyToID("_ScrollSpeed");
    static readonly int RingRadiusRatioId = Shader.PropertyToID("_RingRadiusRatio");

    static readonly Color StandbyCore = new(0.48f, 1.95f, 1.22f, 1f);
    static readonly Color ActiveCore = new(0.72f, 2.35f, 2.15f, 1f);
    static readonly Color StandbyOuter = new(0.08f, 0.85f, 0.50f, 1f);
    static readonly Color ActiveOuter = new(0.12f, 1.02f, 0.96f, 1f);
    static readonly Color StandbyLight = new(0.32f, 1.00f, 0.58f, 1f);
    static readonly Color ActiveLight = new(0.40f, 1.00f, 0.95f, 1f);

    const float GroundPadFactor = 1.075f;
    const float BeaconHoverY = 2.85f;
    const float CurtainBaseY = -0.45f;
    const float IdlePingInterval = 3.20f;
    const float PulseWaveDuration = 1.10f;

    ExtractionZone zone;
    ExtractionVfxConfig config;
    CharacterHealth localPlayer;

    Material beamMaterial;
    Material ringMaterial;
    Material curtainMaterial;
    Material holoMaterial;
    Material moteMaterial;
    Material streakMaterial;
    Material waveMaterial;
    readonly List<Material> transientMaterials = new();

    MaterialPropertyBlock ringBlock;
    MaterialPropertyBlock curtainBlock;
    MaterialPropertyBlock beamOuterBlock;
    MaterialPropertyBlock beamCoreBlock;
    MaterialPropertyBlock holoBlock;
    MaterialPropertyBlock tetherRingBlock;

    MeshRenderer ringRenderer;
    MeshRenderer curtainRenderer;
    MeshRenderer beamOuterRenderer;
    MeshRenderer beamCoreRenderer;
    MeshRenderer coreRenderer;
    MeshRenderer outerGyroRenderer;
    MeshRenderer innerGyroRenderer;
    MeshRenderer[] markerRenderers;
    MeshRenderer tetherRingRenderer;

    Transform beaconRig;
    Transform coreTransform;
    Transform outerGyroTransform;
    Transform innerGyroTransform;
    Transform[] markerTransforms;
    float[] markerBaseY;
    Transform tetherRoot;
    Light beaconLight;

    ParticleSystem ambientMotes;
    ParticleSystem beamStreaks;
    ParticleSystem helixVortex;
    ParticleSystem pulseWave;
    ParticleSystem tetherSparks;

    AudioSource beaconAudio;
    AudioSource chargeAudio;
    AudioSource eventAudio;
    float baseBeaconVolume;

    bool wasActive;
    float activeBlend;
    float displayedProgress;
    float enterKick;
    float climaxFlash;
    float sonarTimer = 0.8f;
    float sonarPhase = 1f;
    float countdownBeatTimer;
    float spinAngle;
    float outerGyroSpin;
    float innerGyroSpin;
    float coreBobPhase;

    internal void Initialize(ExtractionZone owner, Material beam, Material ring, ExtractionVfxConfig vfxConfig)
    {
        zone = owner;
        config = vfxConfig;
        ringBlock = new MaterialPropertyBlock();
        curtainBlock = new MaterialPropertyBlock();
        beamOuterBlock = new MaterialPropertyBlock();
        beamCoreBlock = new MaterialPropertyBlock();
        holoBlock = new MaterialPropertyBlock();
        tetherRingBlock = new MaterialPropertyBlock();

        ResolveMaterials(beam, ring);
        BuildGeometry();
        BuildParticles();
        BuildLight();
        BuildAudio();
        ApplyVisualState(0f, 0f, 1f, 0f);
    }

    void OnDestroy()
    {
        for (int i = 0; i < transientMaterials.Count; i++)
        {
            if (transientMaterials[i] != null)
                Destroy(transientMaterials[i]);
        }
        transientMaterials.Clear();
    }

    void ResolveMaterials(Material beam, Material ring)
    {
        Shader shader = null;
        if (beam != null && beam.shader != null && beam.shader.name == "Game Tactick/Extraction VFX")
            shader = beam.shader;
        shader ??= Shader.Find("Game Tactick/Extraction VFX");

        beamMaterial = EnsureModeMaterial(beam, shader, 2f, 2.8f, 1.5f);
        ringMaterial = EnsureModeMaterial(ring, shader, 0f, 2.6f, 1.2f);
        curtainMaterial = EnsureModeMaterial(config?.CurtainMaterial, shader, 1f, 2.4f, 1.4f);
        holoMaterial = EnsureModeMaterial(config?.HoloMaterial, shader, 3f, 2.2f, 1.6f);
        moteMaterial = EnsureModeMaterial(config?.MoteMaterial, shader, 4f, 2.0f, 1.2f);
        streakMaterial = EnsureModeMaterial(config?.StreakMaterial, shader, 6f, 2.0f, 1.2f);
        waveMaterial = EnsureModeMaterial(config?.WaveMaterial, shader, 5f, 2.6f, 1.4f);
    }

    Material EnsureModeMaterial(Material candidate, Shader shader, float mode, float noiseScale, float scrollSpeed)
    {
        if (candidate != null)
            return candidate;
        var mat = new Material(shader)
        {
            hideFlags = HideFlags.HideAndDontSave,
        };
        mat.SetFloat(ModeId, mode);
        mat.SetColor(BaseColorId, StandbyCore);
        mat.SetColor(OuterColorId, StandbyOuter);
        mat.SetFloat(NoiseScaleId, noiseScale);
        mat.SetFloat(ScrollSpeedId, scrollSpeed);
        mat.SetFloat(RingRadiusRatioId, 1f / GroundPadFactor);
        mat.enableInstancing = true;
        transientMaterials.Add(mat);
        return mat;
    }

    void BuildGeometry()
    {
        float diameter = zone.Radius * 2f;

        // 1. Тактическое кольцо периметра на земле (чуть шире радиуса для мягкого внешнего ореола)
        var ringGo = CreateMeshNode("GroundRing", transform, ExtractionMeshFactory.GroundQuad, ringMaterial, out ringRenderer);
        ringGo.transform.localPosition = Vector3.up * 0.045f;
        ringGo.transform.localScale = new Vector3(diameter * GroundPadFactor, 1f, diameter * GroundPadFactor);

        // 2. Вертикальный барьер периметра: уходит чуть ниже нуля, чтобы красиво садиться в воду и неровный берег
        var curtainGo = CreateMeshNode("PerimeterCurtain", transform, ExtractionMeshFactory.CurtainCylinder, curtainMaterial, out curtainRenderer);
        curtainGo.transform.localPosition = Vector3.up * CurtainBaseY;
        curtainGo.transform.localScale = new Vector3(zone.Radius, 1.406f, zone.Radius);

        // 3. Двухслойный объёмный луч-маяк в небо
        var beamOuterGo = CreateMeshNode("BeamOuter", transform, ExtractionMeshFactory.BeamCylinder, beamMaterial, out beamOuterRenderer);
        beamOuterGo.transform.localScale = new Vector3(0.76f, 52f, 0.76f);

        var beamCoreGo = CreateMeshNode("BeamCore", transform, ExtractionMeshFactory.BeamCylinder, beamMaterial, out beamCoreRenderer);
        beamCoreGo.transform.localScale = new Vector3(0.22f, 46f, 0.22f);

        // 4. Парящий над головами 3D-маяк с гироскопом
        beaconRig = new GameObject("BeaconRig").transform;
        beaconRig.SetParent(transform, false);
        beaconRig.localPosition = Vector3.up * BeaconHoverY;

        var coreGo = CreateMeshNode("BeaconCore", beaconRig, ExtractionMeshFactory.BeaconCore, holoMaterial, out coreRenderer);
        coreTransform = coreGo.transform;

        var outerGyroGo = CreateMeshNode("GyroRingOuter", beaconRig, ExtractionMeshFactory.GyroRing, holoMaterial, out outerGyroRenderer);
        outerGyroTransform = outerGyroGo.transform;
        outerGyroTransform.localScale = Vector3.one * 0.90f;

        var innerGyroGo = CreateMeshNode("GyroRingInner", beaconRig, ExtractionMeshFactory.GyroRing, holoMaterial, out innerGyroRenderer);
        innerGyroTransform = innerGyroGo.transform;
        innerGyroTransform.localScale = Vector3.one * 0.62f;

        // 5. Четыре маркера периметра с привязкой к высоте берега/причала
        markerTransforms = new Transform[4];
        markerRenderers = new MeshRenderer[4];
        markerBaseY = new float[4];
        var worldCenter = transform.position;
        for (int i = 0; i < 4; i++)
        {
            float angle = i * Mathf.PI * 0.5f;
            var dir = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
            var markerGo = CreateMeshNode($"PerimeterMarker_{i}", transform, ExtractionMeshFactory.PerimeterChevron, holoMaterial, out markerRenderers[i]);
            float localY = SamplePerimeterElevation(worldCenter + dir * zone.Radius, worldCenter.y) + 0.58f;
            markerBaseY[i] = localY;
            markerTransforms[i] = markerGo.transform;
            markerTransforms[i].localPosition = dir * zone.Radius + Vector3.up * localY;
            markerTransforms[i].localRotation = Quaternion.LookRotation(-dir, Vector3.up);
        }

        // 6. Персональное кольцо под ногами эвакуирующегося
        var tetherGo = CreateMeshNode("TetherRing", transform, ExtractionMeshFactory.GroundQuad, ringMaterial, out tetherRingRenderer);
        tetherRoot = tetherGo.transform;
        tetherRoot.localScale = new Vector3(1.55f, 1f, 1.55f);
        tetherRingRenderer.enabled = false;
    }

    static float SamplePerimeterElevation(Vector3 worldPoint, float centerY)
    {
        if (Physics.Raycast(new Vector3(worldPoint.x, centerY + 3.5f, worldPoint.z), Vector3.down, out var hit, 8f, 1, QueryTriggerInteraction.Ignore))
            return Mathf.Clamp(hit.point.y - centerY, -0.65f, 1.15f);
        return 0f;
    }

    static GameObject CreateMeshNode(string name, Transform parent, Mesh mesh, Material material, out MeshRenderer renderer)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        renderer = go.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        return go;
    }

    void BuildParticles()
    {
        // 1. Фоновые восходящие искры по всей зоне
        ambientMotes = CreateParticles("AmbientMotes", transform, moteMaterial, ParticleSystemRenderMode.Billboard, 90);
        var aMain = ambientMotes.main;
        aMain.loop = true;
        aMain.playOnAwake = false;
        aMain.startLifetime = new ParticleSystem.MinMaxCurve(1.8f, 3.2f);
        aMain.startSpeed = new ParticleSystem.MinMaxCurve(0.55f, 1.25f);
        aMain.startSize = new ParticleSystem.MinMaxCurve(0.08f, 0.20f);
        aMain.simulationSpace = ParticleSystemSimulationSpace.World;
        var aEm = ambientMotes.emission;
        aEm.rateOverTime = 12f;
        var aShape = ambientMotes.shape;
        aShape.shapeType = ParticleSystemShapeType.Circle;
        aShape.radius = zone.Radius * 0.90f;
        aShape.rotation = new Vector3(-90f, 0f, 0f);
        var aVel = ambientMotes.velocityOverLifetime;
        aVel.enabled = true;
        aVel.space = ParticleSystemSimulationSpace.Local;
        aVel.y = 0.85f;
        aVel.orbitalY = 0.35f;
        ApplyFadeGradient(ambientMotes, new Color(0.55f, 1f, 0.72f, 0.85f), new Color(0.20f, 0.95f, 0.65f, 0f));
        ambientMotes.Play();

        // 2. Быстрый поток энергии вверх по стержню луча
        beamStreaks = CreateParticles("BeamStreaks", transform, streakMaterial, ParticleSystemRenderMode.Stretch, 120);
        var bRenderer = beamStreaks.GetComponent<ParticleSystemRenderer>();
        bRenderer.lengthScale = 2.3f;
        bRenderer.velocityScale = 0.14f;
        var bMain = beamStreaks.main;
        bMain.loop = true;
        bMain.playOnAwake = false;
        bMain.startLifetime = new ParticleSystem.MinMaxCurve(1.4f, 2.4f);
        bMain.startSpeed = new ParticleSystem.MinMaxCurve(7.5f, 13.5f);
        bMain.startSize = new ParticleSystem.MinMaxCurve(0.08f, 0.16f);
        bMain.simulationSpace = ParticleSystemSimulationSpace.World;
        var bEm = beamStreaks.emission;
        bEm.rateOverTime = 14f;
        var bShape = beamStreaks.shape;
        bShape.shapeType = ParticleSystemShapeType.Circle;
        bShape.radius = 0.36f;
        bShape.rotation = new Vector3(-90f, 0f, 0f);
        ApplyFadeGradient(beamStreaks, new Color(0.75f, 1f, 0.82f, 0.95f), new Color(0.25f, 1f, 0.85f, 0f));
        beamStreaks.Play();

        // 3. Спиральный вихрь при активном отсчёте эвакуации
        helixVortex = CreateParticles("HelixVortex", transform, streakMaterial, ParticleSystemRenderMode.Stretch, 110);
        var hRenderer = helixVortex.GetComponent<ParticleSystemRenderer>();
        hRenderer.lengthScale = 2.4f;
        hRenderer.velocityScale = 0.11f;
        var hMain = helixVortex.main;
        hMain.loop = true;
        hMain.playOnAwake = false;
        hMain.startLifetime = new ParticleSystem.MinMaxCurve(0.95f, 1.45f);
        hMain.startSpeed = new ParticleSystem.MinMaxCurve(0.4f, 0.8f);
        hMain.startSize = new ParticleSystem.MinMaxCurve(0.07f, 0.15f);
        hMain.simulationSpace = ParticleSystemSimulationSpace.Local;
        var hEm = helixVortex.emission;
        hEm.rateOverTime = 0f;
        var hShape = helixVortex.shape;
        hShape.shapeType = ParticleSystemShapeType.Circle;
        hShape.radius = 1.85f;
        hShape.radiusThickness = 0.15f;
        hShape.rotation = new Vector3(-90f, 0f, 0f);
        var hVel = helixVortex.velocityOverLifetime;
        hVel.enabled = true;
        hVel.space = ParticleSystemSimulationSpace.Local;
        hVel.y = 2.2f;
        hVel.orbitalY = 3.6f;
        hVel.radial = -0.55f;
        ApplyFadeGradient(helixVortex, new Color(0.65f, 1f, 0.92f, 0.95f), new Color(0.20f, 0.92f, 0.88f, 0f));

        // 4. Горизонтальная волна импульса сонара/кульминации
        pulseWave = CreateParticles("PulseWave", transform, waveMaterial, ParticleSystemRenderMode.HorizontalBillboard, 8);
        pulseWave.transform.localPosition = Vector3.up * 0.08f;
        var pMain = pulseWave.main;
        pMain.loop = false;
        pMain.playOnAwake = false;
        pMain.startLifetime = 0.85f;
        pMain.startSpeed = 0f;
        pMain.startSize = zone.Radius * 2.15f;
        pMain.simulationSpace = ParticleSystemSimulationSpace.World;
        var pEm = pulseWave.emission;
        pEm.rateOverTime = 0f;
        var pShape = pulseWave.shape;
        pShape.enabled = false;
        var pSize = pulseWave.sizeOverLifetime;
        pSize.enabled = true;
        pSize.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 0.10f, 1f, 1f));
        ApplyFadeGradient(pulseWave, new Color(0.55f, 1f, 0.85f, 0.88f), new Color(0.18f, 0.95f, 0.78f, 0f), fadeInAt: 0.05f);

        // 5. Персональные восходящие искры вокруг эвакуирующегося персонажа
        tetherSparks = CreateParticles("TetherSparks", tetherRoot, streakMaterial, ParticleSystemRenderMode.Stretch, 48);
        var tRenderer = tetherSparks.GetComponent<ParticleSystemRenderer>();
        tRenderer.lengthScale = 1.9f;
        tRenderer.velocityScale = 0.10f;
        var tMain = tetherSparks.main;
        tMain.loop = true;
        tMain.playOnAwake = false;
        tMain.startLifetime = new ParticleSystem.MinMaxCurve(0.55f, 0.90f);
        tMain.startSpeed = new ParticleSystem.MinMaxCurve(0.8f, 1.5f);
        tMain.startSize = new ParticleSystem.MinMaxCurve(0.05f, 0.10f);
        tMain.simulationSpace = ParticleSystemSimulationSpace.World;
        var tEm = tetherSparks.emission;
        tEm.rateOverTime = 0f;
        var tShape = tetherSparks.shape;
        tShape.shapeType = ParticleSystemShapeType.Circle;
        tShape.radius = 0.58f;
        tShape.rotation = new Vector3(-90f, 0f, 0f);
        var tVel = tetherSparks.velocityOverLifetime;
        tVel.enabled = true;
        tVel.space = ParticleSystemSimulationSpace.Local;
        tVel.y = 1.25f;
        tVel.orbitalY = 2.6f;
        ApplyFadeGradient(tetherSparks, new Color(0.75f, 1f, 0.94f, 0.95f), new Color(0.25f, 0.96f, 0.84f, 0f));
    }

    static ParticleSystem CreateParticles(string name, Transform parent, Material material,
        ParticleSystemRenderMode renderMode, int maxParticles)
    {
        var go = new GameObject(name);
        go.SetActive(false);
        go.transform.SetParent(parent, false);
        var ps = go.AddComponent<ParticleSystem>();
        var main = ps.main;
        main.maxParticles = maxParticles;
        main.playOnAwake = false;
        var r = ps.GetComponent<ParticleSystemRenderer>();
        r.sharedMaterial = material;
        r.renderMode = renderMode;
        r.shadowCastingMode = ShadowCastingMode.Off;
        r.receiveShadows = false;
        go.SetActive(true);
        return ps;
    }

    static void ApplyFadeGradient(ParticleSystem ps, Color startColor, Color endColor, float fadeInAt = 0.12f)
    {
        var col = ps.colorOverLifetime;
        col.enabled = true;
        var g = new Gradient();
        g.SetKeys(
            new[] { new GradientColorKey(startColor, 0f), new GradientColorKey(endColor, 1f) },
            new[]
            {
                new GradientAlphaKey(0f, 0f),
                new GradientAlphaKey(startColor.a, fadeInAt),
                new GradientAlphaKey(startColor.a * 0.7f, 0.68f),
                new GradientAlphaKey(0f, 1f),
            });
        col.color = g;
    }

    void BuildLight()
    {
        var lightGo = new GameObject("BeaconLight");
        lightGo.transform.SetParent(transform, false);
        lightGo.transform.localPosition = Vector3.up * 2.15f;
        beaconLight = lightGo.AddComponent<Light>();
        beaconLight.type = LightType.Point;
        beaconLight.range = 12f;
        beaconLight.intensity = 2.1f;
        beaconLight.color = StandbyLight;
        beaconLight.shadows = LightShadows.None;
    }

    void BuildAudio()
    {
        if (config == null || config.AudioSettings == null)
            return;

        if (config.BeaconLoopClip != null)
        {
            beaconAudio = gameObject.AddComponent<AudioSource>();
            beaconAudio.playOnAwake = false;
            beaconAudio.clip = config.BeaconLoopClip;
            config.AudioSettings.ConfigureExtractionBeaconSource(beaconAudio);
            baseBeaconVolume = beaconAudio.volume;
            // Случайная фаза запуска, чтобы три маяка на карте не гудели в унисон
            beaconAudio.time = Random.Range(0f, config.BeaconLoopClip.length * 0.9f);
            beaconAudio.Play();
        }

        if (config.ChargeLoopClip != null)
        {
            chargeAudio = gameObject.AddComponent<AudioSource>();
            chargeAudio.playOnAwake = false;
            chargeAudio.loop = true;
            chargeAudio.clip = config.ChargeLoopClip;
            config.AudioSettings.ConfigureExtractionEventSource(chargeAudio, isPlayer: false, stageScale: 0f);
        }

        eventAudio = gameObject.AddComponent<AudioSource>();
        eventAudio.playOnAwake = false;
    }

    void Update()
    {
        if (zone == null)
            return;

        float dt = Time.deltaTime;
        ResolveLocalPlayer();

        bool isActive = zone.TryGetDisplayState(localPlayer, out var holder, out float rawProgress);
        if (isActive && !wasActive)
            OnEnterZone(holder);
        else if (!isActive && wasActive)
            OnExitZone();
        wasActive = isActive;

        activeBlend = Mathf.MoveTowards(activeBlend, isActive ? 1f : 0f, (isActive ? 4.2f : 2.8f) * dt);
        displayedProgress = isActive
            ? Mathf.MoveTowards(displayedProgress, rawProgress, 4f * dt)
            : Mathf.MoveTowards(displayedProgress, 0f, 3.2f * dt);

        enterKick = Mathf.MoveTowards(enterKick, 0f, 2.4f * dt);
        climaxFlash = Mathf.MoveTowards(climaxFlash, 0f, 1.45f * dt);

        UpdatePulseAndBeats(dt, isActive, rawProgress);
        UpdateRigAnimations(dt, isActive, displayedProgress);
        UpdateParticlesAndTether(isActive, holder, displayedProgress);
        UpdateLightAndAudio(isActive, holder, displayedProgress);
        ApplyVisualState(displayedProgress, activeBlend, sonarPhase, climaxFlash);
    }

    void ResolveLocalPlayer()
    {
        if (localPlayer != null)
            return;
        foreach (var shooter in FindObjectsByType<SurvivorShooter>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
        {
            if (!shooter.BotControlled)
            {
                localPlayer = shooter.GetComponent<CharacterHealth>();
                return;
            }
        }
    }

    void OnEnterZone(CharacterHealth holder)
    {
        enterKick = 1f;
        countdownBeatTimer = 0.92f;
        TriggerSonarWave(0.85f);
        PlayStageClip(config?.EnterClip, holder == localPlayer, 1f, 1f, climax: false);
    }

    void OnExitZone()
    {
        // Если выход произошёл прямо в кадре успешной эвакуации, отмену не играем
        if (climaxFlash > 0.7f)
            return;
        PlayStageClip(config?.CancelClip, true, 0.85f, 1f, climax: false);
    }

    /// <summary>Кульминация успешной эвакуации: вспышка маяка, волна и восходящий залп в точке персонажа.</summary>
    internal void PlayExtracted(CharacterHealth character)
    {
        bool isPlayer = localPlayer != null && character == localPlayer;
        Vector3 charPos = character.transform.position;

        climaxFlash = 1.85f;
        enterKick = 1.25f;
        displayedProgress = 1f;
        if (chargeAudio != null && chargeAudio.isPlaying)
            chargeAudio.Stop();
        TriggerSonarWave(1.35f);

        beamStreaks.Emit(isPlayer ? 42 : 24);
        helixVortex.Emit(isPlayer ? 32 : 18);
        SpawnCharacterAscensionBurst(charPos, isPlayer);
        PlayStageClip(config?.CompleteClip, isPlayer, 1f, 1f, climax: isPlayer);

        if (isPlayer)
            BlastCameraShake.Trigger(transform.position, maxDistance: 30f, power: 0.30f);
    }

    void SpawnCharacterAscensionBurst(Vector3 worldGroundPos, bool isPlayer)
    {
        var burstGo = new GameObject("ExtractionAscensionBurst");
        burstGo.transform.position = worldGroundPos + Vector3.up * 0.15f;

        var sparks = CreateParticles("AscentSparks", burstGo.transform, streakMaterial, ParticleSystemRenderMode.Stretch, 48);
        var sr = sparks.GetComponent<ParticleSystemRenderer>();
        sr.lengthScale = 2.6f;
        sr.velocityScale = 0.14f;
        var sm = sparks.main;
        sm.loop = false;
        sm.startLifetime = new ParticleSystem.MinMaxCurve(0.55f, 1.05f);
        sm.startSpeed = new ParticleSystem.MinMaxCurve(3.5f, 8.5f);
        sm.startSize = new ParticleSystem.MinMaxCurve(0.08f, 0.18f);
        sm.simulationSpace = ParticleSystemSimulationSpace.World;
        var se = sparks.emission;
        se.rateOverTime = 0f;
        var ss = sparks.shape;
        ss.shapeType = ParticleSystemShapeType.Circle;
        ss.radius = 0.45f;
        ss.rotation = new Vector3(-90f, 0f, 0f);
        var sv = sparks.velocityOverLifetime;
        sv.enabled = true;
        sv.space = ParticleSystemSimulationSpace.Local;
        sv.y = 4.2f;
        sv.orbitalY = 5.5f;
        sv.radial = -0.35f;
        ApplyFadeGradient(sparks, new Color(0.88f, 1f, 0.96f, 1f), new Color(0.28f, 1f, 0.88f, 0f), fadeInAt: 0.04f);
        sparks.Emit(isPlayer ? 36 : 24);

        var ring = CreateParticles("AscentWave", burstGo.transform, waveMaterial, ParticleSystemRenderMode.HorizontalBillboard, 2);
        var rm = ring.main;
        rm.loop = false;
        rm.startLifetime = 0.65f;
        rm.startSpeed = 0f;
        rm.startSize = isPlayer ? 4.2f : 2.8f;
        rm.simulationSpace = ParticleSystemSimulationSpace.World;
        var re = ring.emission;
        re.rateOverTime = 0f;
        var rs = ring.shape;
        rs.enabled = false;
        var rSize = ring.sizeOverLifetime;
        rSize.enabled = true;
        rSize.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 0.16f, 1f, 1f));
        ApplyFadeGradient(ring, new Color(0.75f, 1f, 0.94f, 0.92f), new Color(0.22f, 0.96f, 0.82f, 0f), fadeInAt: 0.04f);
        ring.Emit(1);

        Destroy(burstGo, 1.35f);
    }

    void UpdatePulseAndBeats(float dt, bool isActive, float progress)
    {
        if (sonarPhase < 1f)
            sonarPhase = Mathf.Min(1f, sonarPhase + dt / PulseWaveDuration);

        if (!isActive)
        {
            sonarTimer -= dt;
            if (sonarTimer <= 0f)
            {
                sonarTimer = IdlePingInterval;
                TriggerSonarWave(0.55f);
            }
            return;
        }

        // Визуальная волна по земле без навязчивого стука: плавно учащается ближе к завершению
        float interval = progress > 0.70f ? 0.55f : 1.00f;
        countdownBeatTimer -= dt;
        if (countdownBeatTimer <= 0f)
        {
            countdownBeatTimer = interval;
            enterKick = Mathf.Max(enterKick, 0.30f + 0.25f * progress);
            TriggerSonarWave(0.65f + 0.38f * progress);
        }
    }

    void TriggerSonarWave(float sizeScale)
    {
        sonarPhase = 0f;
        if (pulseWave == null)
            return;
        var main = pulseWave.main;
        main.startSize = zone.Radius * 2.15f * sizeScale;
        pulseWave.Emit(1);
    }

    void UpdateRigAnimations(float dt, bool isActive, float progress)
    {
        coreBobPhase += dt * Mathf.Lerp(1.45f, 3.8f, activeBlend);
        float speedMult = Mathf.Lerp(1f, 5.2f, activeBlend * (0.45f + 0.55f * progress)) + climaxFlash * 2.4f;

        spinAngle = (spinAngle + dt * 38f * speedMult) % 360f;
        outerGyroSpin = (outerGyroSpin + dt * 28f * speedMult) % 360f;
        innerGyroSpin = (innerGyroSpin - dt * 46f * speedMult) % 360f;

        float hover = Mathf.Sin(coreBobPhase) * Mathf.Lerp(0.10f, 0.05f, activeBlend);
        float lift = Mathf.Lerp(0f, 0.32f, activeBlend * (0.35f + 0.65f * progress)) + enterKick * 0.14f + climaxFlash * 0.22f;
        beaconRig.localPosition = Vector3.up * (BeaconHoverY + hover + lift);

        float corePulse = 1f + 0.06f * Mathf.Sin(coreBobPhase * 2f) + enterKick * 0.22f + climaxFlash * 0.35f;
        coreTransform.localRotation = Quaternion.Euler(0f, spinAngle, 0f);
        coreTransform.localScale = Vector3.one * corePulse;

        float tilt = Mathf.Lerp(26f, 10f, activeBlend * progress);
        float ringTighten = Mathf.Lerp(1f, 0.86f, activeBlend * progress) + climaxFlash * 0.18f;
        outerGyroTransform.localRotation = Quaternion.Euler(tilt, outerGyroSpin, 14f * (1f - progress * activeBlend));
        outerGyroTransform.localScale = Vector3.one * (0.90f * ringTighten);

        innerGyroTransform.localRotation = Quaternion.Euler(-tilt * 1.15f, innerGyroSpin, -18f * (1f - progress * activeBlend));
        innerGyroTransform.localScale = Vector3.one * (0.62f * ringTighten);

        // 4 маркера периметра плавно парят и при активном отсчёте наклоняются к центру маяка
        for (int i = 0; i < markerTransforms.Length; i++)
        {
            float angle = i * Mathf.PI * 0.5f;
            var dir = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
            float bob = Mathf.Sin(coreBobPhase * 0.9f + i * Mathf.PI * 0.5f) * 0.08f;
            float rise = Mathf.Lerp(0f, 0.26f, activeBlend) + enterKick * 0.10f;
            markerTransforms[i].localPosition = dir * zone.Radius + Vector3.up * (markerBaseY[i] + bob + rise);

            var lookInward = Quaternion.LookRotation(-dir, Vector3.up);
            var pitch = Quaternion.Euler(Mathf.Lerp(0f, 22f, activeBlend * (0.4f + 0.6f * progress)), 0f, 0f);
            markerTransforms[i].localRotation = lookInward * pitch;
            float markerScale = 1.25f + enterKick * 0.25f + climaxFlash * 0.25f;
            markerTransforms[i].localScale = Vector3.one * markerScale;
        }

        // Барьер периметра слегка поднимается по мере зарядки эвакуации
        float curtainHeight = Mathf.Lerp(1.36f, 1.88f, activeBlend * (0.35f + 0.65f * progress)) + climaxFlash * 0.28f;
        curtainRenderer.transform.localScale = new Vector3(zone.Radius, curtainHeight, zone.Radius);

        // Ширина луча пульсирует при захвате и вспыхивает на кульминации
        float beamFlare = 1f + enterKick * 0.14f + climaxFlash * 0.42f;
        beamOuterRenderer.transform.localScale = new Vector3(0.76f * beamFlare, 52f, 0.76f * beamFlare);
        beamCoreRenderer.transform.localScale = new Vector3(Mathf.Lerp(0.22f, 0.30f, activeBlend * progress) * beamFlare, 46f,
            Mathf.Lerp(0.22f, 0.30f, activeBlend * progress) * beamFlare);
    }

    void UpdateParticlesAndTether(bool isActive, CharacterHealth holder, float progress)
    {
        var aEm = ambientMotes.emission;
        aEm.rateOverTime = Mathf.Lerp(11f, 36f, activeBlend * (0.4f + 0.6f * progress));
        var aVel = ambientMotes.velocityOverLifetime;
        aVel.y = Mathf.Lerp(0.85f, 2.35f, activeBlend);
        aVel.radial = Mathf.Lerp(0f, -0.45f, activeBlend);

        var bEm = beamStreaks.emission;
        bEm.rateOverTime = Mathf.Lerp(14f, 38f, activeBlend * (0.35f + 0.65f * progress));

        var hEm = helixVortex.emission;
        hEm.rateOverTime = isActive ? Mathf.Lerp(18f, 44f, progress) : 0f;
        if (isActive && !helixVortex.isPlaying)
            helixVortex.Play();
        else if (!isActive && helixVortex.isPlaying)
            helixVortex.Stop(false, ParticleSystemStopBehavior.StopEmitting);

        bool showTether = isActive && holder != null && holder.gameObject.activeInHierarchy;
        tetherRingRenderer.enabled = showTether;
        var tEm = tetherSparks.emission;
        tEm.rateOverTime = showTether ? Mathf.Lerp(12f, 26f, progress) : 0f;
        if (showTether)
        {
            var p = holder.transform.position;
            float groundY = p.y;
            if (Physics.Raycast(p + Vector3.up * 0.8f, Vector3.down, out var hit, 3.2f, 1, QueryTriggerInteraction.Ignore))
                groundY = hit.point.y;
            tetherRoot.position = new Vector3(p.x, groundY + 0.055f, p.z);
            if (!tetherSparks.isPlaying)
                tetherSparks.Play();
        }
        else if (tetherSparks.isPlaying)
            tetherSparks.Stop(false, ParticleSystemStopBehavior.StopEmitting);
    }

    void UpdateLightAndAudio(bool isActive, CharacterHealth holder, float progress)
    {
        float breath = 0.90f + 0.10f * Mathf.Sin(coreBobPhase * 1.4f);
        beaconLight.color = Color.Lerp(StandbyLight, ActiveLight, activeBlend * (0.35f + 0.65f * progress));
        beaconLight.intensity = Mathf.Lerp(2.1f, 4.6f, activeBlend * (0.35f + 0.65f * progress)) * breath
                              + enterKick * 2.2f + climaxFlash * 4.8f;
        beaconLight.range = Mathf.Lerp(12f, 16f, activeBlend) + climaxFlash * 4f;

        if (beaconAudio != null)
        {
            beaconAudio.pitch = Mathf.Lerp(1f, 1.12f, activeBlend * (0.3f + 0.7f * progress));
            beaconAudio.volume = Mathf.Clamp01(baseBeaconVolume * Mathf.Lerp(1f, 0.78f, activeBlend));
        }

        if (chargeAudio != null && config?.AudioSettings != null)
        {
            bool playCharge = activeBlend > 0.01f && climaxFlash < 0.7f;
            if (playCharge)
            {
                bool isPlayer = localPlayer != null && holder == localPlayer;
                float stageScale = activeBlend * Mathf.Lerp(0.72f, 1.0f, progress);
                float pitch = Mathf.Lerp(0.84f, 1.38f, progress);
                config.AudioSettings.ConfigureExtractionEventSource(chargeAudio, isPlayer, stageScale, pitch, climax: false);
                if (!chargeAudio.isPlaying)
                    chargeAudio.Play();
            }
            else if (chargeAudio.isPlaying)
                chargeAudio.Stop();
        }
    }

    void ApplyVisualState(float progress, float activation, float pulse, float flash)
    {
        var coreColor = Color.Lerp(StandbyCore, ActiveCore, activation * (0.35f + 0.65f * progress));
        var outerColor = Color.Lerp(StandbyOuter, ActiveOuter, activation * (0.35f + 0.65f * progress));

        SetBlock(ringRenderer, ringBlock, coreColor, outerColor, progress, activation, pulse, flash);
        SetBlock(curtainRenderer, curtainBlock, coreColor, outerColor, progress, activation, pulse, flash);
        SetBlock(beamOuterRenderer, beamOuterBlock, coreColor * 0.75f, outerColor, progress, activation, pulse, flash);
        SetBlock(beamCoreRenderer, beamCoreBlock, coreColor * 1.25f, outerColor, progress, activation, pulse, flash * 1.3f);
        SetBlock(holoBlock, coreColor, outerColor, progress, activation, pulse, flash);
        for (int i = 0; i < markerRenderers.Length; i++)
            markerRenderers[i].SetPropertyBlock(holoBlock);
        coreRenderer.SetPropertyBlock(holoBlock);
        outerGyroRenderer.SetPropertyBlock(holoBlock);
        innerGyroRenderer.SetPropertyBlock(holoBlock);

        if (tetherRingRenderer.enabled)
        {
            SetBlock(tetherRingRenderer, tetherRingBlock, coreColor * 0.9f, outerColor, progress, 1f, pulse, flash);
            tetherRingBlock.SetFloat(RingRadiusRatioId, 0.88f);
            tetherRingRenderer.SetPropertyBlock(tetherRingBlock);
        }
    }

    static void SetBlock(MeshRenderer renderer, MaterialPropertyBlock block,
        Color core, Color outer, float progress, float activation, float pulse, float flash)
    {
        SetBlock(block, core, outer, progress, activation, pulse, flash);
        renderer.SetPropertyBlock(block);
    }

    static void SetBlock(MaterialPropertyBlock block,
        Color core, Color outer, float progress, float activation, float pulse, float flash)
    {
        block.SetColor(BaseColorId, core);
        block.SetColor(OuterColorId, outer);
        block.SetFloat(ProgressId, progress);
        block.SetFloat(ActivationId, activation);
        block.SetFloat(PulseId, pulse);
        block.SetFloat(FlashId, flash);
    }

    void PlayStageClip(AudioClip clip, bool isPlayer, float volumeScale, float pitch, bool climax)
    {
        if (clip == null || eventAudio == null || config?.AudioSettings == null)
            return;
        config.AudioSettings.ConfigureExtractionEventSource(eventAudio, isPlayer, volumeScale, pitch, climax);
        eventAudio.PlayOneShot(clip, 1f);
    }
}
