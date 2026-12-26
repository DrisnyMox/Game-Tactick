using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Брошенная граната: летит с дымным шлейфом, пульсирующим маячком и искрами запала, отскакивает с пылью,
/// через fuseTime взрывается (вспышка ядра, ударная волна, объёмный огненный шар, дым, рикошетящие искры и тряска камеры).
/// Взрыв выбивает воксели выше порога разрушения, отбрасывает обломки, а персонажей в blastRadius ранит и отбрасывает
/// (CharacterHealth.OnBlast): уничтоженный падает рэгдоллом, уцелевший тоже, а потом встаёт.
/// Взрыв шумит (Noise), рейдеры идут проверить. Свои гранаты союзников не задевают, бросившего — задевают.
/// Бросает GrenadeThrower, префаб и ассеты собирает Tools/Unity/SetupGrenade.cs.
/// Снаряд гранатомёта (SunLauncherShell, Tools/Unity/SetupSunLauncher.cs) — тот же компонент со взрывом от удара
/// (explodeOnImpact): его пускает SurvivorShooter из дула ствола с ShooterWeapon.Projectile.
/// </summary>
[RequireComponent(typeof(Rigidbody))]
public class Grenade : MonoBehaviour
{
    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

    [Tooltip("Через сколько секунд после броска взрыв (у снаряда со взрывом от удара — если он ни во что не попал)")]
    [SerializeField] float fuseTime = 3f;
    [Tooltip("Снаряд гранатомёта: взрыв от первого удара обо что угодно, без отскока и стука")]
    [SerializeField] bool explodeOnImpact;
    [Tooltip("Прибавка скорости для обломка базовой массы в центре взрыва, м/с. Импульс линейно спадает до нуля на blastRadius")]
    [Min(0f)] [SerializeField] float fragmentBlastSpeed = 13f;
    [Tooltip("Базовая масса обломка, кг. Удвоение значения удваивает импульс. Импульс тела другой массы — как масса в степени 2/3 (площадь). Ноль отключает отбрасывание обломков. Порог разрушения задаётся отдельно.")]
    [Min(0f)] [SerializeField] float fragmentReferenceMassKg = 12f;
    [Tooltip("Блок разрушается, если сила волны в его центре выше этого порога, в единицах fragmentBlastSpeed (м/с)")]
    [Min(0f)] [SerializeField] float blockBreakThreshold = 10f;
    [Tooltip("Во сколько раз быстрее пули разлетаются осколки выбитых вокселей (VoxelArena.DebrisPower)")]
    [SerializeField] float debrisPower = 3.5f;
    [Tooltip("Радиус действия взрыва на персонажей и обломки, м")]
    [Min(0f)] [SerializeField] float blastRadius = 7f;
    [Tooltip("Урон в центре взрыва, к краю blastRadius спадает до нуля")]
    [SerializeField] float damage = 120f;
    [Tooltip("Скорость, которую взрыв даёт телу с грудью в центре взрыва, м/с (к краю blastRadius спадает до нуля)")]
    [SerializeField] float knockSpeed = 39f;
    [Tooltip("Насколько взрыв подбрасывает вверх: тело летит от точки ниже центра на столько метров")]
    [SerializeField] float knockLift = 1.5f;

    [Header("Удар о землю")]
    [Tooltip("Какую долю скорости граната сохраняет после первого удара: падает почти туда, куда брошена")]
    [Range(0f, 1f)] [SerializeField] float firstImpactKeep = 0.45f;
    [Tooltip("Торможение после первого удара (linearDamping): граната не катится дальше пары метров")]
    [SerializeField] float groundDamping = 1.5f;
    [Tooltip("Торможение вращения после первого удара (angularDamping): шар без него катится почти без потерь")]
    [SerializeField] float groundAngularDamping = 3f;

    [Header("Эффект полёта и запала")]
    [Tooltip("Модель гранаты: прячется при взрыве")]
    [SerializeField] Renderer body;
    [Tooltip("Искры и тонкий дымок горящего запала во время таймера")]
    [SerializeField] ParticleSystem fuseSparks;
    [Tooltip("Пульсирующий огонёк запала на гранате")]
    [SerializeField] Renderer fuseBeacon;
    [Tooltip("Подсветка огонёчка запала")]
    [SerializeField] Light fuseLight;
    [Tooltip("Тонкий аэродинамический шлейф за летящей ручной гранатой")]
    [SerializeField] TrailRenderer throwTrail;
    [Tooltip("Всплеск пыли при первом жёстком ударе о поверхность")]
    [SerializeField] ParticleSystem bounceDust;

    [Header("Эффект взрыва")]
    [Tooltip("Все системы частиц взрыва (вспышка ядра, волна, огненный шар, пыль, дым, искры)")]
    [SerializeField] ParticleSystem[] explosionParticles;
    [Tooltip("Из них под водой не играют: огонь, дым, пыль и искры. Вместо них столб воды (WaterFx)")]
    [SerializeField] ParticleSystem[] dryParticles;
    [Tooltip("Вспышка: включается при взрыве и гаснет за flashTime")]
    [SerializeField] Light flash;
    [Tooltip("Время в секундах, за которое вспышка гаснет после взрыва")]
    [SerializeField] float flashTime = 0.38f;
    [Tooltip("Множитель силы тряски камеры при взрыве")]
    [Range(0f, 2f)] [SerializeField] float blastShakeScale = 1f;
    [Tooltip("Глобальные настройки звука боя")]
    [SerializeField] GameAudioSettings audioSettings;
    [Tooltip("Источник основного звука взрыва (Play)")]
    [SerializeField] AudioSource explosionAudio;
    [Tooltip("Варианты звука взрыва (случайный без повтора)")]
    [SerializeField] AudioClip[] explosionClips;
    [Tooltip("Отдельный источник для стука при отскоках (не прерывает взрыв)")]
    [SerializeField] AudioSource impactAudio;
    [Tooltip("Сколько секунд объект живёт после взрыва: пока горят частицы и звучит звук")]
    [SerializeField] float afterlife = 3.5f;

    [Header("Звук удара")]
    [Tooltip("Удар о песок, землю, траву")]
    [SerializeField] AudioClip[] softImpactClips;
    [Tooltip("Удар о дерево и листья")]
    [SerializeField] AudioClip[] woodImpactClips;
    [Tooltip("Удар о камень, металл и всё остальное")]
    [SerializeField] AudioClip[] hardImpactClips;
    [Tooltip("Медленнее этого, м/с, удар не слышно: граната катится")]
    [SerializeField] float quietImpactSpeed = 1.5f;
    [Tooltip("С этой скорости, м/с, удар звучит в полную громкость")]
    [SerializeField] float loudImpactSpeed = 12f;
    [Tooltip("Громкость удара гранаты при скорости Loud Impact Speed и выше. 0 — без звука, 1 — полная громкость")]
    [Range(0f, 1f)] [SerializeField] float impactVolume = 0.8f;

    // Катящаяся граната касается стыков граней вокселей часто: звуки не чаще этого, с
    const float ImpactSoundInterval = 0.1f;

    Rigidbody body3d;
    WaterContact water;
    TrailRenderer flightTrail;
    MaterialPropertyBlock beaconBlock;
    float nextImpactSound;
    CharacterHealth thrower;
    float blastScale = 1f;
    float damageScale = 1f;
    float knockScale = 1f;
    float explodeTime;
    float explodedAt = -1f;
    float flashIntensity;
    float fuseLightBaseIntensity;
    bool landed;
    bool launched;
    static int lastExplosionClip = -1;

    public float BlastRadius => blastRadius * blastScale;

    internal float RadiusFor(GearBonuses bonuses) => blastRadius * ScaleFor(bonuses);

    float ScaleFor(GearBonuses bonuses) => explodeOnImpact ? 1f : bonuses.GrenadeScale;

    // Буферы для двух последовательных запросов: разрушение, затем толчок уцелевших тел.
    static Collider[] Nearby = new Collider[32];
    static readonly HashSet<VoxelArena> Arenas = new();
    // Тело обломка и его ближайшая к взрыву точка
    static readonly Dictionary<Rigidbody, Vector3> FragmentBodies = new();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        System.Array.Clear(Nearby, 0, Nearby.Length);
        Arenas.Clear();
        FragmentBodies.Clear();
        lastExplosionClip = -1;
    }

    void Awake()
    {
        body3d = GetComponent<Rigidbody>();
        if (explodeOnImpact)
            flightTrail = GetComponentInChildren<TrailRenderer>();
        flashIntensity = flash.intensity;
        flash.enabled = false;
        if (fuseLight != null)
        {
            fuseLightBaseIntensity = fuseLight.intensity;
            fuseLight.enabled = false;
        }
        if (fuseBeacon != null)
            fuseBeacon.enabled = false;
        if (throwTrail != null)
            throwTrail.emitting = false;
    }

    /// <summary>Граната вылетает со скоростью velocity. Коллайдеры бросившего она пролетает насквозь</summary>
    public void Launch(CharacterHealth owner, Vector3 velocity, Collider[] ownerColliders)
    {
        launched = true;
        thrower = owner;
        var bonuses = owner.Bonuses;
        blastScale = ScaleFor(bonuses);
        knockScale = bonuses.KnockbackPowerScale;
        // Критический урон снаряда определяется в момент выстрела.
        bool critical = explodeOnImpact && GearBonuses.RollChance(bonuses.CriticalChance);
        damageScale = blastScale * (critical ? GearBonuses.CriticalDamageMultiplier : 1f);
        var own = GetComponent<Collider>();
        foreach (var collider in ownerColliders)
            Physics.IgnoreCollision(own, collider);
        body3d.linearVelocity = velocity;
        if (flightTrail != null)
        {
            flightTrail.Clear();
            flightTrail.emitting = true;
            flightTrail.AddPosition(flightTrail.transform.position);
        }
        if (!explodeOnImpact)
        {
            body3d.angularVelocity = Random.insideUnitSphere * 11f;
            if (throwTrail != null)
            {
                throwTrail.Clear();
                throwTrail.emitting = true;
                throwTrail.AddPosition(throwTrail.transform.position);
            }
            if (fuseSparks != null)
                fuseSparks.Play();
            if (fuseBeacon != null)
                fuseBeacon.enabled = true;
            if (fuseLight != null)
                fuseLight.enabled = true;
        }
        explodeTime = Time.time + fuseTime;
    }

    // У воды нет коллайдера: всплеск ловится по пути гранаты
    void FixedUpdate()
    {
        if (launched && explodedAt < 0f && WaterFx.Current is { } fx)
            water.Track(fx, body3d.position, 0.07f, Time.fixedDeltaTime);
    }

    // Первый удар гасит почти всю скорость и включает сильное торможение: граната остаётся там, куда упала,
    // а не отскакивает и не катится по уклону. Шар в PhysX катится без трения качения, торможение его останавливает
    void OnCollisionEnter(Collision collision)
    {
        if (explodeOnImpact)
        {
            if (explodedAt < 0f)
                Explode();
            return;
        }
        PlayImpact(collision);
        // Удар о другую гранату или кость рэгдолла — не земля
        if (landed || collision.rigidbody != null)
            return;
        landed = true;
        float impactSpeed = collision.relativeVelocity.magnitude;
        if (bounceDust != null && impactSpeed > 2.2f && collision.contactCount > 0 && !water.Wet)
        {
            var contact = collision.GetContact(0);
            bounceDust.transform.SetPositionAndRotation(contact.point + contact.normal * 0.03f, Quaternion.LookRotation(contact.normal));
            bounceDust.Emit(Mathf.Clamp(Mathf.RoundToInt(impactSpeed * 0.9f), 5, 10));
        }
        body3d.linearVelocity *= firstImpactKeep;
        body3d.angularVelocity *= firstImpactKeep;
        body3d.linearDamping = groundDamping;
        body3d.angularDamping = groundAngularDamping;
    }

    // Стук об поверхность: звук по виду поверхности (как у пули, IShootable.SurfaceAt), громкость по скорости удара.
    // Не арена (тело, ящик) — звук твёрдой поверхности
    void PlayImpact(Collision collision)
    {
        float speed = collision.relativeVelocity.magnitude;
        if (speed < quietImpactSpeed || Time.time < nextImpactSound)
            return;
        nextImpactSound = Time.time + ImpactSoundInterval;

        var contact = collision.GetContact(0).point;
        var surface = HitSurface.Default;
        var shootable = collision.collider.GetComponentInParent<IShootable>();
        if (shootable != null)
        {
            // Нормаль — от точки касания к середине гранаты: наружу из поверхности, как у луча пули
            var hit = new RaycastHit { point = contact, normal = (transform.position - contact).normalized };
            surface = SurfaceImpact.FamilyOf(shootable.SurfaceAt(hit));
        }
        var clips = surface == HitSurface.Soft ? softImpactClips : surface == HitSurface.Wood ? woodImpactClips : hardImpactClips;
        float volume = impactVolume * Mathf.InverseLerp(quietImpactSpeed, loudImpactSpeed, speed);
        var source = impactAudio != null ? impactAudio : explosionAudio;
        source.PlayOneShot(clips[Random.Range(0, clips.Length)], volume);
    }

    void Update()
    {
        if (explodedAt < 0f)
        {
            if (launched && !explodeOnImpact)
                UpdateFuseVisuals();
            if (Time.time >= explodeTime)
                Explode();
            return;
        }
        float u = Mathf.Clamp01((Time.time - explodedAt) / Mathf.Max(0.02f, flashTime));
        float curve = (1f - u) * (1f - u) * (1f - 0.35f * u);
        flash.intensity = flashIntensity * curve;
        flash.enabled = u < 1f;
        if (Time.time - explodedAt >= afterlife)
            Destroy(gameObject);
    }

    void UpdateFuseVisuals()
    {
        if (throwTrail != null && throwTrail.emitting && landed && body3d.linearVelocity.sqrMagnitude < 4f)
            throwTrail.emitting = false;

        if (fuseBeacon == null && fuseLight == null)
            return;

        float remaining = Mathf.Max(0f, explodeTime - Time.time);
        float urgency = 1f - Mathf.Clamp01(remaining / Mathf.Max(0.1f, fuseTime));
        // В последнюю секунду мигание ускоряется, предупреждая игроков о неминуемом взрыве
        float freq = Mathf.Lerp(2.4f, 11.5f, urgency * urgency);
        float pulse = 0.5f + 0.5f * Mathf.Sin(Time.time * freq * Mathf.PI * 2f);
        float intensity = Mathf.Lerp(0.35f, 1.35f, pulse) * Mathf.Lerp(1f, 1.75f, urgency);

        if (fuseBeacon != null)
        {
            beaconBlock ??= new MaterialPropertyBlock();
            Color core = Color.Lerp(new Color(2.4f, 0.95f, 0.18f, 1f), new Color(4.2f, 0.72f, 0.14f, 1f), urgency) * intensity;
            beaconBlock.SetColor(BaseColorId, core);
            fuseBeacon.SetPropertyBlock(beaconBlock);
            float scale = Mathf.Lerp(0.055f, 0.088f, pulse) * Mathf.Lerp(1f, 1.20f, urgency);
            fuseBeacon.transform.localScale = Vector3.one * scale;
        }
        if (fuseLight != null)
            fuseLight.intensity = fuseLightBaseIntensity * intensity;
    }

    void Explode()
    {
        explodedAt = Time.time;
        var center = transform.position;

        // Граната больше не тело: стоит на месте, пока догорают частицы
        body3d.isKinematic = true;
        GetComponent<Collider>().enabled = false;
        body.enabled = false;
        if (flightTrail != null)
        {
            flightTrail.AddPosition(flightTrail.transform.position);
            flightTrail.emitting = false;
        }
        if (throwTrail != null)
        {
            throwTrail.AddPosition(throwTrail.transform.position);
            throwTrail.emitting = false;
        }
        if (fuseSparks != null)
            fuseSparks.Stop(false, ParticleSystemStopBehavior.StopEmitting);
        if (fuseBeacon != null)
            fuseBeacon.enabled = false;
        if (fuseLight != null)
            fuseLight.enabled = false;

        // При баффах экипировки на радиус взрыва визуальный масштаб волны и пламени растёт соразмерно
        float fxScale = Mathf.Lerp(1f, blastScale, 0.7f);
        bool drowned = WaterFx.Current is { } sea && sea.IsUnderwater(center);
        foreach (var particles in explosionParticles)
        {
            if (particles == null || (drowned && System.Array.IndexOf(dryParticles, particles) >= 0))
                continue;
            if (!Mathf.Approximately(fxScale, 1f))
            {
                var main = particles.main;
                main.scalingMode = ParticleSystemScalingMode.Hierarchy;
                particles.transform.localScale *= fxScale;
            }
            particles.Play();
        }
        flash.enabled = true;
        flash.intensity = flashIntensity;
        PlayExplosionSound();
        BlastCameraShake.Trigger(center, 26f * Mathf.Max(1f, blastScale), blastShakeScale * Mathf.Clamp(blastScale, 0.85f, 1.5f));

        WaterFx.Current?.Blast(center, BlastRadius);
        ApplyVoxelBlast(center);

        // Ушедший с карты рейдер (Withdraw) выключен: его взрыв не задевает.
        foreach (var character in CharacterHealth.All)
            if (character.gameObject.activeInHierarchy)
                character.OnBlast(center, BlastRadius, damage * damageScale, knockSpeed * blastScale * knockScale, knockLift, thrower);

        Noise.Make(center, Noise.BlastRadius, thrower);
    }

    void PlayExplosionSound()
    {
        if (explosionClips != null && explosionClips.Length > 0)
        {
            int count = explosionClips.Length;
            int idx = count == 1 ? 0 : Random.Range(0, lastExplosionClip >= 0 ? count - 1 : count);
            if (count > 1 && lastExplosionClip >= 0 && idx >= lastExplosionClip)
                idx++;
            lastExplosionClip = idx;
            explosionAudio.clip = explosionClips[idx];
        }
        if (audioSettings != null)
            audioSettings.ConfigureGrenadeExplosionSource(explosionAudio, explodeOnImpact ? 0.82f : 1f);
        explosionAudio.Play();
    }

    void ApplyVoxelBlast(Vector3 center)
    {
        if (blastRadius <= 0f || fragmentBlastSpeed <= 0f) return;
        var physics = gameObject.scene.GetPhysicsScene();
        if (fragmentBlastSpeed > blockBreakThreshold)
        {
            // Решаем speed * (1 - distance / radius) > threshold один раз для всех вокселей.
            // Explode включает границу шара, а при равенстве порогу блок должен уцелеть.
            float boundary = (float)(blastRadius * (1.0 - (double)blockBreakThreshold / fragmentBlastSpeed));
            float radius = Unity.Mathematics.math.asfloat(Unity.Mathematics.math.asint(boundary) - 1);
            DestroyBlocks(physics, center, radius);
        }

        // После выемки уже построены коллайдеры всех новых кусков, включая части расколотых тел.
        if (fragmentReferenceMassKg <= 0f) return;
        float impulse = fragmentReferenceMassKg * fragmentBlastSpeed;
        int count = PhysicsHits.OverlapSphere(physics, center, blastRadius, ~0, ref Nearby);
        for (int i = 0; i < count; i++)
        {
            var collider = Nearby[i];
            Nearby[i] = null;
            var target = collider.attachedRigidbody;
            if (target == null || !target.TryGetComponent<VoxelFragment>(out _)) continue;
            var point = VoxelFragment.ClosestPoint(target, (BoxCollider)collider, center);
            if (!FragmentBodies.TryGetValue(target, out var nearest) || (point - center).sqrMagnitude < (nearest - center).sqrMagnitude)
                FragmentBodies[target] = point;
        }
        foreach (var (target, point) in FragmentBodies)
            PushFragment(target, point, center, impulse);
        FragmentBodies.Clear();
    }

    // Волна давит на поверхность тела, а не на массу: импульс растёт как площадь, то есть масса в степени 2/3.
    // Иначе упавшее дерево в тонны получает тот же импульс, что камень, и стоит, а лист листвы улетает со скоростью пули.
    // Импульс приложен к ближней к взрыву точке: длинное тело поворачивается, а не сдвигается целиком.
    void PushFragment(Rigidbody target, Vector3 point, Vector3 center, float impulse)
    {
        float falloff = 1f - Vector3.Distance(point, center) / blastRadius;
        if (falloff <= 0f) return;
        float scale = Mathf.Pow(target.mass / fragmentReferenceMassKg, 2f / 3f);
        // Как у AddExplosionForce: направление от точки на knockLift ниже центра, тело подбрасывает
        var origin = center - Vector3.up * knockLift;
        var direction = point - origin;
        if (direction.sqrMagnitude < 1e-6f) direction = target.worldCenterOfMass - origin;
        target.AddForceAtPosition(direction.normalized * (impulse * scale * falloff), point, ForceMode.Impulse);
    }

    void DestroyBlocks(PhysicsScene physics, Vector3 center, float radius)
    {
        Arenas.Clear();
        int count = PhysicsHits.OverlapSphere(physics, center, radius, ~0, ref Nearby);
        for (int i = 0; i < count; i++)
        {
            var arena = Nearby[i].GetComponentInParent<VoxelArena>();
            Nearby[i] = null;
            if (arena != null) Arenas.Add(arena);
        }
        foreach (var arena in Arenas)
            arena.Explode(center, radius, int.MaxValue, debrisPower);
        Arenas.Clear();
    }
}
