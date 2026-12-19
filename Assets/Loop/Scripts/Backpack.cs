using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Рюкзак персонажа на вылазке: материалы, снаряжение, чертежи.
/// Материалы весят по Items.Weight, их общий вес не больше capacity; снаряжение и чертежи места не занимают.
/// Выбитый пулей воксель (VoxelArenaShootable) даёт материал по своему блоку: каждые Items.VoxelsPerUnit
/// вокселей — одна штука.
/// Персонаж уничтожен — рюкзак выпадает: событие Dropped с содержимым (на вылазке RaidDirector кладёт
/// на это место мешок), сам рюкзак пустеет.
/// </summary>
[RequireComponent(typeof(CharacterHealth))]
public class Backpack : MonoBehaviour, IAmmoReserve
{
    [Tooltip("Сколько материалов влезает (по весу)")]
    [SerializeField] int capacity = 120;
    [SerializeField] float medkitHeal = 60f;
    [Tooltip("Сколько секунд после аптечки нельзя взять следующую")]
    [SerializeField] float medkitCooldown = 2f;

    readonly ItemCounts contents = new();
    readonly List<GearPiece> gearLoot = new();
    // Выбитые воксели, которые ещё не набрали на штуку материала
    readonly int[] mined = new int[Items.Count];
    CharacterHealth health;
    float nextMedkit;

    /// <summary>В рюкзак легло count предметов id (для всплывающих надписей у игрока)</summary>
    public event Action<ItemId, int> Gained;
    /// <summary>В рюкзак легло снаряжение. Второй аргумент отмечает находку из ценного ящика.</summary>
    public event Action<GearPiece, bool> GearGained;

    /// <summary>Рюкзак выпал: чей, где, что в нём было. Содержимое — копия, рюкзак после события пуст</summary>
    public static event Action<Backpack, Vector3, ItemCounts, IReadOnlyList<GearPiece>> Dropped;

    public ItemCounts Contents => contents;
    public IReadOnlyList<GearPiece> GearLoot => gearLoot;
    public float CapacityScale { get; set; } = 1f;
    public int Capacity => Mathf.RoundToInt(capacity * CapacityScale);
    public bool IsFull => Weight >= Capacity;
    public CharacterHealth Owner => health;

    public int Weight
    {
        get
        {
            int weight = 0;
            for (int i = 0; i < Items.Count; i++)
                weight += contents.counts[i] * Items.Weight((ItemId)i);
            return weight;
        }
    }

    /// <summary>Сколько материалов в рюкзаке: бот-рейдер по этому решает, что пора на эвакуацию</summary>
    public int MaterialCount
    {
        get
        {
            int count = 0;
            for (int i = 0; i <= (int)ItemId.Tech; i++)
                count += contents.counts[i];
            return count;
        }
    }

    public int Reserve => contents[ItemId.Ammo];
    public float MedkitHealAmount => medkitHeal * health.Bonuses.HealingScale;
    public float MedkitCooldown => medkitCooldown;
    public float NextMedkitTime => nextMedkit;
    public bool CanUseMedkit =>
        !health.IsDead && !health.KnockedDown && health.Health < health.MaxHealth &&
        Time.time >= nextMedkit && contents[ItemId.Medkit] > 0;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => Dropped = null;

    void Awake()
    {
        health = GetComponent<CharacterHealth>();
        health.Died += Health_Died;
    }

    void OnDestroy()
    {
        health.Died -= Health_Died;
    }

    public int TakeAmmo(int count) => Remove(ItemId.Ammo, count);

    /// <summary>Положить до count штук; материалы — сколько влезет. Возвращает, сколько легло</summary>
    public int Add(ItemId id, int count) => AddFitting(id, FittingCount(id, count));

    int FittingCount(ItemId id, int count)
    {
        int weight = Items.Weight(id);
        return weight > 0 ? Mathf.Min(count, (Capacity - Weight) / weight) : count;
    }

    int AddFitting(ItemId id, int count)
    {
        if (count <= 0)
            return 0;
        contents[id] += count;
        Gained?.Invoke(id, count);
        return count;
    }

    public void AddGear(GearPiece piece, bool fromValuableCache = false)
    {
        gearLoot.Add(piece);
        GearGained?.Invoke(piece, fromValuableCache);
    }

    public int Remove(ItemId id, int count)
    {
        count = Mathf.Min(count, contents[id]);
        contents[id] -= count;
        return count;
    }

    /// <summary>Заменить содержимое (снаряжение с базы в начале вылазки, пустой рюкзак нового рейдера)</summary>
    public void Load(ItemCounts items)
    {
        contents.CopyFrom(items);
        gearLoot.Clear();
        Array.Clear(mined, 0, mined.Length);
    }

    /// <summary>Выбит воксель блока block: копится на штуку материала</summary>
    public void Mine(byte block)
    {
        if (health.IsDead || !Items.FromBlock(block, out var id))
            return;
        int i = (int)id;
        if (++mined[i] < Items.VoxelsPerUnit(id))
            return;
        // Рюкзак полон: воксели не копятся, материал пропал
        mined[i] = 0;
        int count = FittingCount(id, 2);
        if (count == 2 && !GearBonuses.RollChance(health.Bonuses.DoubleMaterialsChance))
            count = 1;
        AddFitting(id, count);
    }

    /// <summary>Запустить использование аптечки (через анимацию/FX на SurvivorMedkit, если он есть). Возвращает, запущена или использована ли</summary>
    public bool UseMedkit()
    {
        if (TryGetComponent<SurvivorMedkit>(out var medkit))
            return medkit.TryUse();
        return ConsumeAndHealMedkit();
    }

    /// <summary>Списывает одну аптечку и восстанавливает здоровье (вызывается на кульминации применения)</summary>
    internal bool ConsumeAndHealMedkit()
    {
        if (!CanUseMedkit)
            return false;
        contents[ItemId.Medkit]--;
        nextMedkit = Time.time + medkitCooldown;
        health.Heal(MedkitHealAmount);
        return true;
    }

    void Health_Died(CharacterHealth character)
    {
        Array.Clear(mined, 0, mined.Length);
        if (contents.IsEmpty && gearLoot.Count == 0)
            return;
        var dropped = new ItemCounts();
        dropped.CopyFrom(contents);
        var droppedGear = gearLoot.ToArray();
        contents.Clear();
        gearLoot.Clear();
        Dropped?.Invoke(this, character.Chest.position, dropped, droppedGear);
    }
}
