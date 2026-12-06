using UnityEngine;

/// <summary>Помеченный ящик. Содержимое выдаётся один раз после непрерывного вскрытия.</summary>
public sealed class RaidCache : MonoBehaviour
{
    public const float OpeningTime = 6f;
    const float Reach = 2.2f;
    const float VerticalReach = 1.2f;
    const int TerrainLayer = 0;
    static readonly Vector3 LatchHeight = Vector3.up * 0.65f;
    static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
    public static readonly Color SignalColor = new(1f, 0.61f, 0.19f);

    ItemCounts supplies;
    GearPiece reward;
    float started = -1f;
    float hitAtStart;
    float nextAlarm;

    public bool InReach { get; private set; }
    public float OpeningProgress => started < 0f ? -1f : Mathf.Clamp01((Time.time - started) / OpeningTime);

    public static RaidCache Spawn(Vector3 position, Material crateMaterial, Material beamMaterial, ItemCounts supplies, GearPiece reward)
    {
        var root = new GameObject("Valuable cache");
        root.transform.position = position;
        var cache = root.AddComponent<RaidCache>();
        cache.supplies = supplies;
        cache.reward = reward;

        cache.AddPart("Case", crateMaterial, new Vector3(1.15f, 0.62f, 0.82f), 0.31f,
            new Color(0.4f, 0.22f, 0.09f));
        cache.AddPart("Latch", crateMaterial, new Vector3(1.17f, 0.11f, 0.84f), 0.56f, SignalColor);
        ExtractionZone.SpawnBeam(root.transform, beamMaterial, SignalColor);
        return cache;
    }

    void AddPart(string partName, Material material, Vector3 scale, float y, Color color)
    {
        var part = GameObject.CreatePrimitive(PrimitiveType.Cube);
        part.name = partName;
        var collider = part.GetComponent<Collider>();
        collider.enabled = false;
        Destroy(collider);
        part.transform.SetParent(transform, false);
        part.transform.localPosition = Vector3.up * y;
        part.transform.localScale = scale;
        var renderer = part.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        var properties = new MaterialPropertyBlock();
        properties.SetColor(BaseColor, color);
        renderer.SetPropertyBlock(properties);
    }

    public static bool CanReach(Vector3 feet, Vector3 chest, Vector3 position)
    {
        var offset = feet - position;
        return Mathf.Abs(offset.y) <= VerticalReach && RaidDirector.Flat(offset).sqrMagnitude <= Reach * Reach &&
               !Physics.Linecast(chest, position + LatchHeight, 1 << TerrainLayer, QueryTriggerInteraction.Ignore);
    }

    /// <summary>Возвращает предмет в кадре, когда ящик выдал добычу.</summary>
    public GearPiece Tick(Backpack backpack, bool canInteract, bool holding)
    {
        var player = backpack.Owner;
        InReach = canInteract && !player.IsDead && !player.KnockedDown &&
                  CanReach(player.transform.position, player.Chest.position, transform.position);
        if (!holding || !InReach || (started >= 0f && player.LastHitTime != hitAtStart))
        {
            started = -1f;
            return null;
        }
        if (reward == null)
            return null;
        if (started < 0f)
        {
            started = Time.time;
            hitAtStart = player.LastHitTime;
            if (Time.time >= nextAlarm)
            {
                nextAlarm = Time.time + OpeningTime;
                Noise.Make(transform.position, Noise.BlastRadius, player);
            }
        }
        if (Time.time - started < OpeningTime)
            return null;

        var piece = reward;
        reward = null;
        Destroy(gameObject);
        backpack.Add(ItemId.Ammo, supplies[ItemId.Ammo]);
        backpack.Add(ItemId.Medkit, supplies[ItemId.Medkit]);
        backpack.AddGear(piece, fromValuableCache: true);
        return piece;
    }
}
