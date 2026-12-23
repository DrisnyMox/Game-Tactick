using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Точка эвакуации: круг радиуса radius. Кто простоял в нём holdTime секунд подряд, тот эвакуирован
/// (событие Extracted); вышел из круга — отсчёт заново. Игрока точка выпускает всегда, бота-рейдера —
/// только когда он сам хочет уйти (ShooterBot.WantsExtract), чтобы рейдер, пробегая мимо, не исчез.
/// Визуальный маяк, анимации состояний, частицы и звук ведёт ExtractionZoneVisuals.
/// </summary>
public class ExtractionZone : MonoBehaviour
{
    static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
    static readonly int OuterColor = Shader.PropertyToID("_OuterColor");
    static readonly int ActivationProp = Shader.PropertyToID("_Activation");
    static readonly List<ExtractionZone> all = new();
    public static ListView<ExtractionZone> All => new(all);

    [SerializeField] float radius = 4f;
    [SerializeField] float holdTime = 10f;

    // Кто стоит в круге и с какого времени
    readonly Dictionary<CharacterHealth, float> inside = new();
    readonly List<CharacterHealth> left = new();
    readonly Dictionary<CharacterHealth, ShooterBot> bots = new();
    ExtractionZoneVisuals visuals;

    /// <summary>Кто-то эвакуирован через эту точку</summary>
    public static event Action<ExtractionZone, CharacterHealth> Extracted;

    public float Radius => radius;
    public float HoldTime => holdTime;
    public bool HasActiveHolder => inside.Count > 0;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        all.Clear();
        Extracted = null;
    }

    /// <summary>Точка эвакуации на земле в ground: объёмный луч, периметр, анимированный маяк и звук</summary>
    public static ExtractionZone Spawn(Vector3 ground, string name, Material beam, Material ring,
        ExtractionVfxConfig vfx = null)
    {
        var root = new GameObject(name);
        root.transform.position = ground;
        var zone = root.AddComponent<ExtractionZone>();
        zone.visuals = root.AddComponent<ExtractionZoneVisuals>();
        zone.visuals.Initialize(zone, beam, ring, vfx);
        return zone;
    }

    /// <summary>Сигнальный луч в небо (используется и для охраняемого ценного ящика с янтарным оттенком)</summary>
    internal static MeshRenderer SpawnBeam(Transform parent, Material material, Color? tint = null)
    {
        var beam = new GameObject("SignalBeam");
        beam.transform.SetParent(parent, false);
        beam.transform.localScale = new Vector3(0.46f, 38f, 0.46f);
        beam.AddComponent<MeshFilter>().sharedMesh = ExtractionMeshFactory.BeamCylinder;
        var renderer = beam.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        if (tint is Color color)
        {
            var properties = new MaterialPropertyBlock();
            properties.SetColor(BaseColor, new Color(color.r * 2.35f, color.g * 2.35f, color.b * 2.35f, 1f));
            properties.SetColor(OuterColor, new Color(color.r * 0.95f, color.g * 0.95f, color.b * 0.95f, 1f));
            properties.SetFloat(ActivationProp, 0.35f);
            renderer.SetPropertyBlock(properties);
        }
        return renderer;
    }

    void OnEnable() => all.Add(this);

    void OnDisable() => all.Remove(this);

    /// <summary>Сколько секунд character уже стоит в круге; -1 — не стоит</summary>
    public float HeldBy(CharacterHealth character) =>
        inside.TryGetValue(character, out float since) ? Time.time - since : -1f;

    /// <summary>
    /// Данные для визуализации: приоритет у зрителя (игрока), если он внутри;
    /// иначе — у персонажа с наибольшим прогрессом удержания.
    /// </summary>
    internal bool TryGetDisplayState(CharacterHealth viewer, out CharacterHealth holder, out float progress)
    {
        if (viewer != null && inside.TryGetValue(viewer, out float viewerSince))
        {
            holder = viewer;
            progress = Mathf.Clamp01((Time.time - viewerSince) / holdTime);
            return true;
        }

        holder = null;
        float earliest = float.PositiveInfinity;
        foreach (var pair in inside)
        {
            if (pair.Value < earliest)
            {
                earliest = pair.Value;
                holder = pair.Key;
            }
        }
        progress = holder != null ? Mathf.Clamp01((Time.time - earliest) / holdTime) : 0f;
        return holder != null;
    }

    void Update()
    {
        var center = transform.position;
        left.Clear();
        foreach (var character in CharacterHealth.All)
        {
            var offset = character.transform.position - center;
            // Сбитый взрывом лежит не там, где его корень: отсчёт заново, когда встанет
            bool there = !character.IsDead && !character.KnockedDown && Mathf.Abs(offset.y) < 4f &&
                         offset.x * offset.x + offset.z * offset.z <= radius * radius && Wants(character);
            if (!there)
            {
                inside.Remove(character);
                continue;
            }
            if (!inside.TryGetValue(character, out float since))
                inside[character] = Time.time;
            else if (Time.time - since >= holdTime)
                left.Add(character);
        }

        foreach (var character in left)
        {
            inside.Remove(character);
            // Снимаем позицию до того, как обработчик Extracted скроет рейдера через Withdraw().
            if (visuals != null)
                visuals.PlayExtracted(character);
            Extracted?.Invoke(this, character);
        }
    }

    bool Wants(CharacterHealth character)
    {
        if (!bots.TryGetValue(character, out var bot))
        {
            bot = character.GetComponent<ShooterBot>();
            bots[character] = bot;
        }
        // У игрока бота нет или он выключен
        return bot == null || !bot.enabled || bot.WantsExtract;
    }
}
