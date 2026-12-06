using UnityEngine;

/// <summary>Вспышка над ящиком, звук защёлки в мире и акцент находки для игрока.</summary>
public static class RaidCacheFeedback
{
    public static void Play(Vector3 position, GearQuality quality, Material sparks, Material flash, AudioClip opening, AudioClip accent)
    {
        var root = new GameObject("Valuable cache feedback");
        root.transform.position = position + Vector3.up * 0.72f;
        var tint = Gear.QualityColor(quality);
        var (count, radius, power) = quality switch
        {
            GearQuality.Orange => (52, 2.6f, 1f),
            GearQuality.Purple => (36, 2.1f, 0.82f),
            GearQuality.Blue => (23, 1.65f, 0.65f),
            _ => (17, 1.4f, 0.55f),
        };

        EmitFlash(root.transform, flash, tint, radius, power);
        EmitSparks(root.transform, sparks, tint, count, power);
        PlaySound(root, opening, 1f, 0.8f);
        PlaySound(root, accent, 0f, quality == GearQuality.Orange ? 0.75f : 0.63f);
        Object.Destroy(root, Mathf.Max(1.25f, opening.length, accent.length) + 0.1f);
    }

    static ParticleSystem Emitter(Transform parent, string name, Material material)
    {
        var child = new GameObject(name);
        child.SetActive(false);
        child.transform.SetParent(parent, false);
        var particles = child.AddComponent<ParticleSystem>();
        var main = particles.main;
        main.playOnAwake = false;
        main.loop = false;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        var emission = particles.emission;
        emission.enabled = false;
        var renderer = particles.GetComponent<ParticleSystemRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        return particles;
    }

    static void EmitFlash(Transform parent, Material material, Color tint, float diameter, float power)
    {
        var particles = Emitter(parent, "Flash", material);
        var shape = particles.shape;
        shape.enabled = false;
        var main = particles.main;
        main.maxParticles = 1;
        main.startSpeed = 0f;
        main.startLifetime = Mathf.Lerp(0.22f, 0.46f, power);
        main.startSize = diameter;
        main.startColor = Color.Lerp(tint, Color.white, 0.36f);
        var size = particles.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 0.32f, 1f, 1f));
        Fade(particles, Mathf.Lerp(0.5f, 1f, power), 0.07f);
        particles.gameObject.SetActive(true);
        particles.Play();
        particles.Emit(1);
    }

    static void EmitSparks(Transform parent, Material material, Color tint, int count, float power)
    {
        var particles = Emitter(parent, "Sparks", material);
        particles.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);
        var shape = particles.shape;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 58f;
        shape.radius = 0.22f;
        var main = particles.main;
        main.maxParticles = count;
        main.startSpeed = new ParticleSystem.MinMaxCurve(1.5f, Mathf.Lerp(3f, 5.4f, power));
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.28f, Mathf.Lerp(0.6f, 1.15f, power));
        main.startSize = new ParticleSystem.MinMaxCurve(0.07f, Mathf.Lerp(0.12f, 0.24f, power));
        main.startColor = new ParticleSystem.MinMaxGradient(tint, Color.Lerp(tint, Color.white, 0.78f));
        main.gravityModifier = 0.45f;
        var renderer = particles.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.Stretch;
        renderer.lengthScale = 1.35f;
        renderer.velocityScale = 0.09f;
        Fade(particles, 1f, 0.3f);
        particles.gameObject.SetActive(true);
        particles.Play();
        particles.Emit(count);
    }

    static void Fade(ParticleSystem particles, float opacity, float hold)
    {
        var color = particles.colorOverLifetime;
        color.enabled = true;
        color.color = new Gradient
        {
            colorKeys = new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            alphaKeys = new[] { new GradientAlphaKey(opacity, 0f), new GradientAlphaKey(opacity, hold), new GradientAlphaKey(0f, 1f) },
        };
    }

    static void PlaySound(GameObject root, AudioClip clip, float spatialBlend, float volume)
    {
        var source = root.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.spatialBlend = spatialBlend;
        source.dopplerLevel = 0f;
        source.minDistance = 2.2f;
        source.maxDistance = 18f;
        source.clip = clip;
        source.volume = volume;
        source.Play();
    }
}
