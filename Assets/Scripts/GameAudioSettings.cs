using UnityEngine;

/// <summary>
/// Глобальные настройки звука боя. Экземпляр хранится в Assets/Settings/GameAudioSettings.asset
/// и меняется в инспекторе без редактирования сцен и префабов (изменения действуют сразу в Play Mode).
/// </summary>
[CreateAssetMenu(fileName = "GameAudioSettings", menuName = "Game/Audio Settings")]
public class GameAudioSettings : ScriptableObject
{
    const float SpeedOfSound = 343f;

    [Header("Громкость попаданий")]
    [Tooltip("Общий множитель громкости попадания пуль по блокам (умножается на громкость материала из таблицы impacts, итог ограничен Unity до 1.0)")]
    [Range(0f, 1.3f)] [SerializeField] float blockImpactVolume = 0.72f;
    [Tooltip("Общий множитель громкости попадания пуль в тело (HitSurface.Body)")]
    [Range(0f, 1.3f)] [SerializeField] float bodyImpactVolume = 1f;
    [Tooltip("Множитель громкости попаданий для выстрелов ботов")]
    [Range(0f, 1.3f)] [SerializeField] float botImpactVolume = 1f;

    [Header("Удары отколотых фрагментов")]
    [Tooltip("Громкость самого сильного удара. Мелкие куски и слабые отскоки звучат тише.")]
    [Range(0f, 1f)] [SerializeField] float fragmentImpactVolume = 0.85f;
    [SerializeField] FragmentImpactClips fragmentStone = new();
    [SerializeField] FragmentImpactClips fragmentWood = new();
    [SerializeField] FragmentImpactClips fragmentMetal = new();
    [SerializeField] FragmentImpactClips fragmentSoft = new();
    [SerializeField] FragmentImpactClips fragmentFoliage = new();
    [Tooltip("Падение тяжёлого ствола на песок, грунт или траву: массивный удар и короткая осадка земли.")]
    [SerializeField] AudioClip[] timberOnGround;
    [Tooltip("Короткое движение ствола по песку при касании торцом или перекате.")]
    [SerializeField] AudioClip[] timberSettling;
    [System.NonSerialized] int lastTimber;
    [System.NonSerialized] int lastTimberSettle;

    [Header("3D-звук и задержка (выстрелы игрока)")]
    [Tooltip("0 — звук звучит ровно по центру, 1 — полное 3D-позиционирование и затухание")]
    [Range(0f, 1f)] [SerializeField] float playerBlockSpatialBlend = 1f;
    [Tooltip("Дистанция от камеры (AudioListener), до которой удар по блоку не затухает")]
    [Min(1f)] [SerializeField] float playerBlockMinDistance = 12f;
    [Range(0f, 1f)] [SerializeField] float playerBodySpatialBlend = 1f;
    [Min(1f)] [SerializeField] float playerBodyMinDistance = 9f;
    [Tooltip("Минимальная задержка звука удара (разводит удар со вспышкой выстрела) и потолок задержки с учётом расстояния")]
    [Range(0f, 0.1f)] [SerializeField] float minImpactDelay = 0.028f;
    [Range(0.02f, 0.25f)] [SerializeField] float maxImpactDelay = 0.115f;
    [Tooltip("Случайное отклонение высоты тона (±) от выстрела к выстрелу")]
    [Range(0f, 0.25f)] [SerializeField] float impactPitchVariation = 0.05f;

    [Header("3D-звук (выстрелы ботов)")]
    [Min(1f)] [SerializeField] float botBlockMinDistance = 5f;
    [Min(0.5f)] [SerializeField] float botBodyMinDistance = 2.5f;

    [Header("Шаги по поверхностям")]
    [Tooltip("Громкость шагов и приземлений игрока")]
    [Range(0f, 1.3f)] [SerializeField] float footstepVolume = 0.1f;
    [Tooltip("Множитель громкости при спокойной ходьбе")]
    [Range(0.2f, 1.2f)] [SerializeField] float walkVolumeScale = 0.82f;
    [Tooltip("Множитель громкости при беге (спринте)")]
    [Range(0.5f, 1.5f)] [SerializeField] float sprintVolumeScale = 1.08f;
    [Tooltip("Множитель громкости при приземлении после прыжка или падения")]
    [Range(0.5f, 1.8f)] [SerializeField] float landingVolumeScale = 1.15f;
    [Tooltip("Громкость шагов и приземлений ботов (не зависит от громкости шагов игрока)")]
    [Range(0f, 1.3f)] [SerializeField] float botFootstepVolume = 0.58f;
    [Tooltip("Случайное отклонение высоты тона (±) от шага к шагу")]
    [Range(0f, 0.2f)] [SerializeField] float footstepPitchVariation = 0.055f;
    [Tooltip("Случайная микро-вариация громкости (±) для естественной походки")]
    [Range(0f, 0.25f)] [SerializeField] float footstepVolumeVariation = 0.08f;
    [Range(0f, 1f)] [SerializeField] float playerFootstepSpatialBlend = 1f;
    [Min(1f)] [SerializeField] float playerFootstepMinDistance = 2f;
    [Min(0.5f)] [SerializeField] float botFootstepMinDistance = 3.2f;
    [Min(5f)] [SerializeField] float footstepMaxDistance = 32f;

    [Header("Банки шагов по материалам")]
    [SerializeField] FootstepBank footstepEarth = new();
    [SerializeField] FootstepBank footstepStone = new();
    [SerializeField] FootstepBank footstepWood = new();
    [SerializeField] FootstepBank footstepGrass = new();
    [SerializeField] FootstepBank footstepSand = new();
    [SerializeField] FootstepBank footstepSnow = new();
    [SerializeField] FootstepBank footstepFoliage = new();
    [SerializeField] FootstepBank footstepMasonry = new();
    [SerializeField] FootstepBank footstepOre = new();
    [SerializeField] FootstepBank footstepMetal = new();
    [SerializeField] FootstepBank footstepRust = new();
    [SerializeField] FootstepBank footstepTech = new();
    [SerializeField] FootstepBank footstepWater = new();

    internal enum FlipSoundRole { Compact, Aerial, Back, Front }

    [Header("Акробатика (свист сальто)")]
    [Tooltip("Общая громкость звука ветра/движения при сальто")]
    [Range(0f, 1.3f)] [SerializeField] float flipWhooshVolume = 0.38f;
    [Tooltip("Множитель громкости для размашистого сальто «солнышко»")]
    [Range(0.4f, 1.5f)] [SerializeField] float aerialWhooshVolumeScale = 1.05f;
    [Tooltip("Множитель громкости для компактного сальто в бою")]
    [Range(0.4f, 1.5f)] [SerializeField] float compactWhooshVolumeScale = 0.90f;
    [Tooltip("Множитель громкости для заднего сальто без группировки")]
    [Range(0.4f, 1.5f)] [SerializeField] float backWhooshVolumeScale = 1.08f;
    [Tooltip("Множитель громкости для передних сальто (Layout / Scissor / Twist)")]
    [Range(0.4f, 1.5f)] [SerializeField] float frontWhooshVolumeScale = 1.02f;
    [Tooltip("Случайное отклонение высоты тона (±) между прыжками")]
    [Range(0f, 0.2f)] [SerializeField] float flipWhooshPitchVariation = 0.045f;
    [Tooltip("0 — звук строго по центру, 1 — полное 3D-позиционирование по сторонам")]
    [Range(0f, 1f)] [SerializeField] float flipWhooshSpatialBlend = 0.85f;
    [Min(1f)] [SerializeField] float flipWhooshMinDistance = 4f;
    [Min(5f)] [SerializeField] float flipWhooshMaxDistance = 28f;

    [Header("Аптечка")]
    [Tooltip("Громкость звуков аптечки игрока (открытие, впрыск, завершение)")]
    [Range(0f, 1.3f)] [SerializeField] float medkitVolume = 0.72f;
    [Tooltip("Громкость звуков аптечки у ботов/рейдеров")]
    [Range(0f, 1.3f)] [SerializeField] float botMedkitVolume = 0.62f;
    [Tooltip("Случайное отклонение высоты тона (±) для естественности")]
    [Range(0f, 0.15f)] [SerializeField] float medkitPitchVariation = 0.035f;
    [Range(0f, 1f)] [SerializeField] float playerMedkitSpatialBlend = 0.65f;
    [Min(1f)] [SerializeField] float medkitMinDistance = 3f;
    [Min(5f)] [SerializeField] float medkitMaxDistance = 24f;

    [Header("Граната")]
    [Tooltip("Громкость выдёргивания чеки и взмаха броска у игрока")]
    [Range(0f, 1.3f)] [SerializeField] float grenadeActionVolume = 0.78f;
    [Tooltip("Громкость выдёргивания чеки и взмаха броска у ботов")]
    [Range(0f, 1.3f)] [SerializeField] float botGrenadeActionVolume = 0.55f;
    [Range(0f, 1f)] [SerializeField] float playerGrenadeActionSpatialBlend = 0.65f;
    [Min(1f)] [SerializeField] float grenadeActionMinDistance = 3f;
    [Min(5f)] [SerializeField] float grenadeActionMaxDistance = 26f;
    [Tooltip("Громкость взрыва гранаты")]
    [Range(0f, 1.3f)] [SerializeField] float grenadeExplosionVolume = 1f;
    [Tooltip("Случайное отклонение высоты тона (±) между взрывами")]
    [Range(0f, 0.15f)] [SerializeField] float grenadeExplosionPitchVariation = 0.06f;
    [Min(1f)] [SerializeField] float grenadeExplosionMinDistance = 12f;
    [Min(20f)] [SerializeField] float grenadeExplosionMaxDistance = 260f;

    [Header("Точка эвакуации")]
    [Tooltip("Громкость фонового потока маяка в 3D")]
    [Range(0f, 1.3f)] [SerializeField] float extractionBeaconVolume = 0.45f;
    [Tooltip("Громкость звуков входа, разгона вихря и отмены у игрока")]
    [Range(0f, 1.3f)] [SerializeField] float extractionEventVolume = 0.90f;
    [Tooltip("Громкость финального выброса успешной эвакуации игрока")]
    [Range(0f, 1.3f)] [SerializeField] float extractionCompleteVolume = 1.00f;
    [Tooltip("Громкость звуков эвакуации рейдеров рядом в 3D")]
    [Range(0f, 1.3f)] [SerializeField] float botExtractionVolume = 0.68f;
    [Min(1f)] [SerializeField] float extractionBeaconMinDistance = 4f;
    [Min(5f)] [SerializeField] float extractionBeaconMaxDistance = 30f;
    [Min(8f)] [SerializeField] float extractionEventMaxDistance = 45f;

    public float BlockImpactVolume => blockImpactVolume;
    public float BodyImpactVolume => bodyImpactVolume;
    public float BotImpactVolume => botImpactVolume;
    public float ImpactPitchVariation => impactPitchVariation;
    public float FragmentImpactVolume => fragmentImpactVolume;
    public float FootstepVolume => footstepVolume;
    public float WalkVolumeScale => walkVolumeScale;
    public float SprintVolumeScale => sprintVolumeScale;
    public float LandingVolumeScale => landingVolumeScale;
    public float BotFootstepVolume => botFootstepVolume;
    public float ExtractionBeaconVolume => extractionBeaconVolume;
    public float ExtractionEventVolume => extractionEventVolume;
    public float BotExtractionVolume => botExtractionVolume;

    internal FootstepBank BankFor(FootstepSurface surface) => surface switch
    {
        FootstepSurface.Stone => footstepStone,
        FootstepSurface.Wood => footstepWood,
        FootstepSurface.Grass => footstepGrass,
        FootstepSurface.Sand => footstepSand,
        FootstepSurface.Snow => footstepSnow,
        FootstepSurface.Foliage => footstepFoliage,
        FootstepSurface.Masonry => footstepMasonry,
        FootstepSurface.Ore => footstepOre,
        FootstepSurface.Metal => footstepMetal,
        FootstepSurface.Rust => footstepRust,
        FootstepSurface.Tech => footstepTech,
        FootstepSurface.Water => footstepWater,
        _ => footstepEarth,
    };

    /// <summary>Преобразует материал попадания в поверхность шага.</summary>
    internal static FootstepSurface ToFootstepSurface(HitSurface surface) => surface switch
    {
        HitSurface.Hard => FootstepSurface.Stone,
        HitSurface.Wood => FootstepSurface.Wood,
        HitSurface.Grass => FootstepSurface.Grass,
        HitSurface.Sand => FootstepSurface.Sand,
        HitSurface.Snow => FootstepSurface.Snow,
        HitSurface.Foliage => FootstepSurface.Foliage,
        HitSurface.Masonry => FootstepSurface.Masonry,
        HitSurface.Ore => FootstepSurface.Ore,
        HitSurface.Metal => FootstepSurface.Metal,
        HitSurface.Rust => FootstepSurface.Rust,
        HitSurface.Tech => FootstepSurface.Tech,
        _ => FootstepSurface.Earth,
    };

    /// <summary>Проверяет, находится ли источник шага в пределах слышимости камеры.</summary>
    internal bool ShouldHearFootstep(Vector3 position, bool playerCharacter, Transform listenerTransform) =>
        playerCharacter || (listenerTransform.position - position).sqrMagnitude < footstepMaxDistance * footstepMaxDistance;

    /// <summary>Настраивает параметры 3D-звука, высоты и громкости для шага или приземления.</summary>
    internal void ConfigureFootstepSource(AudioSource source, float bankVolume, float movementScale, float basePitch, bool playerCharacter)
    {
        source.spatialBlend = playerCharacter ? playerFootstepSpatialBlend : 1f;
        source.spread = 0f;
        source.dopplerLevel = 0f;
        source.rolloffMode = AudioRolloffMode.Logarithmic;
        source.maxDistance = footstepMaxDistance;
        source.minDistance = playerCharacter ? playerFootstepMinDistance : botFootstepMinDistance;
        source.priority = playerCharacter ? 72 : 164;

        float pitchJitter = Random.Range(-footstepPitchVariation, footstepPitchVariation);
        float volumeJitter = 1f + Random.Range(-footstepVolumeVariation, footstepVolumeVariation);
        float roleVolume = playerCharacter ? footstepVolume : botFootstepVolume;

        source.pitch = Mathf.Clamp(basePitch + pitchJitter, 0.7f, 1.4f);
        source.volume = Mathf.Clamp01(roleVolume * bankVolume * movementScale * volumeJitter);
    }

    /// <summary>Настраивает 3D-параметры, высоту и громкость для звука движения и ветра при сальто.</summary>
    internal void ConfigureFlipWhooshSource(AudioSource source, FlipSoundRole role, float playbackSpeedScale)
    {
        // maxDistance задаём до minDistance, чтобы Unity не зажимал minDistance значением по умолчанию.
        source.spatialBlend = flipWhooshSpatialBlend;
        source.spread = 20f;
        source.dopplerLevel = 0f;
        source.rolloffMode = AudioRolloffMode.Logarithmic;
        source.maxDistance = flipWhooshMaxDistance;
        source.minDistance = flipWhooshMinDistance;
        source.priority = 76;

        float rolePitch = role switch
        {
            FlipSoundRole.Back => 0.94f,
            FlipSoundRole.Front => 1.04f,
            _ => 1f,
        };
        float speedPitch = Mathf.Lerp(1f, playbackSpeedScale, 0.40f);
        float pitchJitter = Random.Range(-flipWhooshPitchVariation, flipWhooshPitchVariation);
        source.pitch = Mathf.Clamp(rolePitch * speedPitch + pitchJitter, 0.78f, 1.24f);

        float roleScale = role switch
        {
            FlipSoundRole.Aerial => aerialWhooshVolumeScale,
            FlipSoundRole.Back => backWhooshVolumeScale,
            FlipSoundRole.Front => frontWhooshVolumeScale,
            _ => compactWhooshVolumeScale,
        };
        source.volume = Mathf.Clamp01(flipWhooshVolume * roleScale);
    }
    internal AudioClip NextTimberLanding() => SurfaceImpact.NextSound(timberOnGround, ref lastTimber);
    internal AudioClip NextTimberSettle() => SurfaceImpact.NextSound(timberSettling, ref lastTimberSettle);

    internal AudioClip FragmentImpactClip(HitSurface piece, HitSurface surface, bool hardLanding, out AudioClip bedding)
    {
        piece = FragmentMaterial(piece);
        surface = FragmentMaterial(surface);
        var material = piece;
        if (piece == HitSurface.Default || (piece == HitSurface.Hard && surface is HitSurface.Wood or HitSurface.Metal))
            material = surface;

        // Упавший ствол слышен даже на мягкой земле: под основным ударом тихо осыпается грунт или шуршат листья.
        bedding = material != surface && surface is HitSurface.Soft or HitSurface.Foliage
            ? FragmentClips(surface).Next(false) : null;
        return FragmentClips(material).Next(hardLanding);
    }

    FragmentImpactClips FragmentClips(HitSurface surface) => surface switch
    {
        HitSurface.Metal => fragmentMetal,
        HitSurface.Wood => fragmentWood,
        HitSurface.Soft => fragmentSoft,
        HitSurface.Foliage => fragmentFoliage,
        _ => fragmentStone
    };

    static HitSurface FragmentMaterial(HitSurface surface) => surface switch
    {
        HitSurface.Body => HitSurface.Soft,
        HitSurface.Foliage => HitSurface.Foliage,
        HitSurface.Metal or HitSurface.Rust or HitSurface.Tech => HitSurface.Metal,
        _ => SurfaceImpact.FamilyOf(surface)
    };

    /// <summary>Настраивает параметры 3D-звука и возвращает задержку до срабатывания удара</summary>
    public float ConfigureImpactSource(AudioSource source, HitSurface surface, float materialVolume, bool playerShot, float distance)
    {
        bool bodyHit = surface == HitSurface.Body;
        float roleVolume = playerShot ? (bodyHit ? bodyImpactVolume : blockImpactVolume) : botImpactVolume;

        // maxDistance задаём до minDistance, чтобы Unity не зажимал minDistance префабным maxDistance = 10 м.
        source.spatialBlend = playerShot ? (bodyHit ? playerBodySpatialBlend : playerBlockSpatialBlend) : 1f;
        source.spread = 0f;
        source.dopplerLevel = 0f;
        source.rolloffMode = AudioRolloffMode.Logarithmic;
        source.maxDistance = 500f;
        source.minDistance = playerShot
            ? (bodyHit ? playerBodyMinDistance : playerBlockMinDistance)
            : (bodyHit ? botBodyMinDistance : botBlockMinDistance);
        source.priority = playerShot ? 64 : 160;
        source.pitch = 1f + Random.Range(-impactPitchVariation, impactPitchVariation);
        source.volume = Mathf.Clamp01(materialVolume * roleVolume);

        float upperDelay = Mathf.Max(minImpactDelay, maxImpactDelay);
        return Mathf.Clamp(minImpactDelay * 0.8f + distance / SpeedOfSound, minImpactDelay, upperDelay);
    }

    /// <summary>Настраивает 3D-параметры, высоту и громкость для звуков использования аптечки.</summary>
    internal void ConfigureMedkitSource(AudioSource source, bool playerCharacter, float stageScale = 1f, bool forceUiAccent = false)
    {
        source.spatialBlend = forceUiAccent ? 0f : (playerCharacter ? playerMedkitSpatialBlend : 1f);
        source.spread = playerCharacter ? 28f : 0f;
        source.dopplerLevel = 0f;
        source.rolloffMode = AudioRolloffMode.Logarithmic;
        source.maxDistance = medkitMaxDistance;
        source.minDistance = medkitMinDistance;
        source.priority = playerCharacter ? 56 : 144;
        source.pitch = 1f + Random.Range(-medkitPitchVariation, medkitPitchVariation);
        float baseVol = playerCharacter ? medkitVolume : botMedkitVolume;
        source.volume = Mathf.Clamp01(baseVol * stageScale);
    }

    /// <summary>Настраивает 3D-параметры для чеки и взмаха при броске гранаты.</summary>
    internal void ConfigureGrenadeActionSource(AudioSource source, bool playerCharacter, float stageScale = 1f)
    {
        source.spatialBlend = playerCharacter ? playerGrenadeActionSpatialBlend : 1f;
        source.spread = playerCharacter ? 20f : 0f;
        source.dopplerLevel = 0f;
        source.rolloffMode = AudioRolloffMode.Logarithmic;
        source.maxDistance = grenadeActionMaxDistance;
        source.minDistance = grenadeActionMinDistance;
        source.priority = playerCharacter ? 60 : 148;
        source.pitch = 1f + Random.Range(-0.045f, 0.045f);
        float baseVol = playerCharacter ? grenadeActionVolume : botGrenadeActionVolume;
        source.volume = Mathf.Clamp01(baseVol * stageScale);
    }

    /// <summary>Настраивает параметры 3D-звука взрыва гранаты или снаряда гранатомёта.</summary>
    internal void ConfigureGrenadeExplosionSource(AudioSource source, float powerScale = 1f)
    {
        source.spatialBlend = 1f;
        source.spread = 15f;
        source.dopplerLevel = 0f;
        source.rolloffMode = AudioRolloffMode.Logarithmic;
        source.maxDistance = grenadeExplosionMaxDistance;
        source.minDistance = grenadeExplosionMinDistance * Mathf.Lerp(0.75f, 1f, powerScale);
        source.priority = 32;
        source.pitch = (1f + Random.Range(-grenadeExplosionPitchVariation, grenadeExplosionPitchVariation))
                     * Mathf.Lerp(1.12f, 1f, powerScale);
        source.volume = Mathf.Clamp01(grenadeExplosionVolume * Mathf.Lerp(0.84f, 1f, powerScale));
    }

    /// <summary>Настраивает 3D-параметры фонового радиомаяка точки эвакуации.</summary>
    internal void ConfigureExtractionBeaconSource(AudioSource source)
    {
        source.loop = true;
        source.spatialBlend = 1f;
        source.spread = 24f;
        source.dopplerLevel = 0f;
        source.rolloffMode = AudioRolloffMode.Logarithmic;
        source.maxDistance = extractionBeaconMaxDistance;
        source.minDistance = extractionBeaconMinDistance;
        source.priority = 112;
        source.pitch = 1f;
        source.volume = Mathf.Clamp01(extractionBeaconVolume);
    }

    /// <summary>Настраивает звук событий точки эвакуации (вход, импульс отсчёта, отмена, завершение).</summary>
    internal void ConfigureExtractionEventSource(AudioSource source, bool isPlayer, float stageScale = 1f, float pitch = 1f, bool climax = false)
    {
        // Для игрока сигналы эвакуации звучат с лёгким UI-фокусом (или чисто в 2D на кульминации), чтобы читаться среди боя.
        source.spatialBlend = isPlayer ? (climax ? 0f : 0.25f) : 1f;
        source.spread = isPlayer ? 36f : 0f;
        source.dopplerLevel = 0f;
        source.rolloffMode = AudioRolloffMode.Logarithmic;
        source.maxDistance = extractionEventMaxDistance;
        source.minDistance = extractionBeaconMinDistance + 2f;
        source.priority = isPlayer ? (climax ? 24 : 44) : 136;
        source.pitch = Mathf.Clamp(pitch, 0.7f, 1.5f);
        float baseVol = isPlayer
            ? (climax ? extractionCompleteVolume : extractionEventVolume)
            : botExtractionVolume;
        source.volume = Mathf.Clamp01(baseVol * stageScale);
    }
}
