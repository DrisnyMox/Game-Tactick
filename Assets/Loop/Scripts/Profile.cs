using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Сохранённый прогресс игрока: склад, рюкзак на базе, кредиты, снаряжение, счёт вылазок.
/// Хранится в PlayerPrefs одной строкой JSON (в WebGL PlayerPrefs лежат в IndexedDB браузера).
///
/// Цикл: на базе припасы лежат в carried (рюкзак). В начале вылазки со своим комплектом RaidDirector забирает их в рюкзак
/// персонажа и сразу сохраняет пустой Carried: закрыл игру посреди вылазки — снаряжение потеряно.
/// После эвакуации припасы возвращаются в рюкзак базы, материалы идут на склад.
///
/// Снаряжение — записи в gear (GearPiece). Надетое, кроме бесплатного серого базового набора, в начале вылазки так же уходит из профиля
/// и возвращается надетым после эвакуации. Освободившиеся слоты базы сразу занимает базовый набор.
/// При выборе бесплатного комплекта личное снаряжение и рюкзак остаются на базе.
/// </summary>
public static class Profile
{
    const string Key = "Profile.v1";
    static readonly GearKind[] FreeRaidWeapons = { GearKind.ScrapRifle, GearKind.NomadCarbine, GearKind.PirateShotgun };

    [Serializable]
    public sealed class Data
    {
        public int credits;
        public ItemCounts stash = new();
        public ItemCounts carried = new();
        public int raids;
        public int settledRaid;
        public int extractions;
        public System.Collections.Generic.List<GearPiece> gear = new();
        // Крафт (Crafting): опыт каждого комплекта, по номеру GearSet
        public int[] setXp = new int[Gear.SetCount];
        // Внешность из редактора лица. В сохранениях до него поля нет: остаётся исходное лицо
        public FaceLook face = new();
    }

    /// <summary>Итог вылазки. После поражения остаётся в памяти до выхода из отчёта.</summary>
    public sealed class RaidResult
    {
        public bool extracted;
        public ItemCounts items = new();
        public GearKind? recoveredWeapon;
        public int gearLootCount;
        public int gearXpGained;
        public int[] learned;
        public GearPiece[] finds = Array.Empty<GearPiece>();
        public GearPiece issued;
        // Уничтожен: что сохранил защищённый карман
        public ItemCounts kept = new();
        // Уничтожен: надетые части, которые остались на вылазке
        public GearPiece[] lostGear = Array.Empty<GearPiece>();
        public GearPiece[] savedGear = Array.Empty<GearPiece>();

        public string DescribeExtracted()
        {
            var contents = DescribeContents(recoveredWeapon is GearKind weapon ? Gear.Name(weapon) : null);
            return gearXpGained > 0 ? $"{contents}\nОпыт комплектов +{gearXpGained}" : contents;
        }

        public string DescribeLost() => DescribeContents(null);

        string DescribeContents(string issuedWeaponName)
        {
            var details = new List<string>();
            if (issuedWeaponName != null)
                details.Add(issuedWeaponName);
            if (!items.IsEmpty)
                details.Add(items.Describe());
            if (gearLootCount > 0)
                details.Add($"снаряжение ×{gearLootCount}");
            return details.Count > 0 ? string.Join(", ", details) : "ничего";
        }
    }

    static Data data;

    public static Data Current => data ??= Load();

#if UNITY_EDITOR
    // Интерактивные проверки могут оборваться между кадрами. Тестовые данные никогда не пишем в PlayerPrefs.
    static Data beforeProbe;
    static Action<string> probeWriter;
    public static string ActiveProbe { get; private set; }

    public static void BeginProbe(string owner, Data isolated, Action<string> write)
    {
        if (!Application.isPlaying || ActiveProbe != null)
            throw new InvalidOperationException("Проверку профиля можно начать только в свободном Play Mode.");
        if (string.IsNullOrEmpty(owner) || isolated == null || isolated == data || write == null)
            throw new ArgumentException("Для проверки нужен отдельный профиль и обработчик записи.");
        beforeProbe = data;
        probeWriter = write;
        ActiveProbe = owner;
        data = isolated;
    }

    public static void EndProbe(string owner)
    {
        if (ActiveProbe == null || owner != ActiveProbe)
            throw new InvalidOperationException("Эта проверка профиля не запущена.");
        data = beforeProbe;
        beforeProbe = null;
        probeWriter = null;
        ActiveProbe = null;
    }
#endif

    /// <summary>Снимок для отчёта в рейде. Сбрасывается перед возвратом на базу.</summary>
    public static RaidResult LastRaid;

    // Play Mode входит без перезагрузки домена: прочитанный в прошлом запуске профиль сбрасывается
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
#if UNITY_EDITOR
        beforeProbe = null;
        probeWriter = null;
        ActiveProbe = null;
#endif
        data = null;
        LastRaid = null;
    }

    static Data Load()
    {
        var json = PlayerPrefs.GetString(Key, "");
        if (string.IsNullOrEmpty(json))
            return NewProfile();
        var loaded = JsonUtility.FromJson<Data>(json);
        loaded.stash.Fit();
        loaded.carried.Fit();
        bool migrated = RefundRetiredSupplies(loaded);
        // JsonUtility пропускает удалённое поле. Перезаписываем и профили, где были только открытые рецепты.
        migrated |= json.IndexOf("\"blueprints\"", StringComparison.Ordinal) >= 0;
        // Сохранение до снаряжения: списка нет вовсе
        loaded.gear ??= new();
        // Сохранение до уровня комплектов или новый комплект в GearSet
        loaded.setXp ??= new int[0];
        if (loaded.setXp.Length != Gear.SetCount)
            Array.Resize(ref loaded.setXp, Gear.SetCount);
        loaded.face ??= new();
        loaded.face.Fit();
        migrated |= NormalizeWornSlots(loaded);
        migrated |= GiveBasicSet(loaded);
        foreach (var piece in loaded.gear)
        {
            if (piece.quality == GearQuality.Gray || piece.buffs is { Length: > 0 })
                continue;
            piece.buffs = GearBuffs.Roll(piece.kind, piece.quality);
            migrated = true;
        }
        if (migrated)
            Save(loaded);
        return loaded;
    }

    // Номера предметов в Profile.v1 неизменны. Возвращаем материалы по прежним рецептам на склад
    // и в том же сохранении обнуляем старые счётчики, чтобы не выплатить повторно.
    static bool RefundRetiredSupplies(Data profile)
    {
        const int vest = 6, magazine = 7, lastBlueprint = 9;
        var stash = profile.stash;
        var carried = profile.carried;
        bool changed = false;
        for (int i = vest; i <= lastBlueprint; i++)
        {
            if (stash.counts[i] == 0 && carried.counts[i] == 0)
                continue;
            checked
            {
                int count = stash.counts[i] + carried.counts[i];
                if (i == vest)
                {
                    stash[ItemId.Scrap] += count * 10;
                    stash[ItemId.Wood] += count * 6;
                }
                else if (i == magazine)
                {
                    stash[ItemId.Scrap] += count * 5;
                    stash[ItemId.Tech] += count * 2;
                }
            }
            stash.counts[i] = carried.counts[i] = 0;
            changed = true;
        }
        return changed;
    }

    // Первая вылазка: патроны на три магазина и аптечка, немного кредитов на патроны у торговца, надет базовый набор
    static Data NewProfile()
    {
        var fresh = new Data { credits = 30 };
        fresh.carried[ItemId.RifleAmmo] = 90;
        fresh.carried[ItemId.Medkit] = 1;
        GiveBasicSet(fresh);
        return fresh;
    }

    /// <summary>
    /// Каждая серая часть базового набора есть в профиле одна, бесплатно; в пустой слот она сразу надевается.
    /// Базовый набор на верстаке уже прокачан до Crafting.BasicStartLevel: его крафт сразу даёт белое
    /// </summary>
    static bool GiveBasicSet(Data profile)
    {
        bool changed = false;
        ref int basicXp = ref profile.setXp[(int)GearSet.Basic];
        basicXp = Math.Max(basicXp, Crafting.XpForLevel(Crafting.BasicStartLevel));
        foreach (var kind in Gear.All)
        {
            if (!Gear.IsBasic(kind))
                continue;
            var slot = Gear.Slot(kind);
            var basic = profile.gear.Find(p => p.kind == kind && Gear.IsFree(p));
            if (basic == null)
            {
                basic = new GearPiece { kind = kind, quality = GearQuality.Gray };
                profile.gear.Add(basic);
                changed = true;
            }
            else if (CanTakeOff(slot) || basic.worn)
                continue;
            // В старом профиле винтовка могла остаться в запасе при пустом слоте.
            if (WornIn(profile, slot) == null)
            {
                basic.worn = true;
                changed = true;
            }
        }
        return changed;
    }

    static bool NormalizeWornSlots(Data profile)
    {
        var occupied = new bool[Gear.SlotCount];
        bool changed = false;
        foreach (var piece in profile.gear)
        {
            if (!piece.worn)
                continue;
            int slot = (int)Gear.Slot(piece.kind);
            if (occupied[slot])
            {
                piece.worn = false;
                changed = true;
            }
            occupied[slot] = true;
        }
        return changed;
    }

    static GearPiece WornIn(Data profile, GearSlot slot) => profile.gear.Find(p => p.worn && Gear.Slot(p.kind) == slot);

    /// <summary>Что надето в слоте; null — слот пуст</summary>
    public static GearPiece WornIn(GearSlot slot) => WornIn(Current, slot);

    /// <summary>Надеть часть: то, что было в её слоте, снимается</summary>
    public static void Wear(GearPiece piece)
    {
        var old = WornIn(Gear.Slot(piece.kind));
        if (old != null)
            old.worn = false;
        piece.worn = true;
        Save();
    }

    public static bool CanTakeOff(GearSlot slot) => slot != GearSlot.Weapon;

    public static bool TakeOff(GearSlot slot)
    {
        if (!CanTakeOff(slot))
            return false;
        var old = WornIn(slot);
        if (old == null)
            return false;
        old.worn = false;
        Save();
        return true;
    }

    /// <summary>Что надето сейчас</summary>
    public static System.Collections.Generic.IEnumerable<GearPiece> Worn()
    {
        foreach (var piece in Current.gear)
            if (piece.worn)
                yield return piece;
    }

    public static GearKind RollFreeRaidWeapon() => FreeRaidWeapons[UnityEngine.Random.Range(0, FreeRaidWeapons.Length)];
    public static bool IsFreeRaidWeapon(GearKind kind) => Array.IndexOf(FreeRaidWeapons, kind) >= 0;

    static GearPiece CreateFreeRaidWeapon(GearKind kind)
    {
        if (!IsFreeRaidWeapon(kind))
            throw new ArgumentOutOfRangeException(nameof(kind), kind, "Ствол не входит в бесплатный комплект.");
        return new GearPiece { kind = kind, quality = GearQuality.Gray };
    }

    public static List<GearPiece> FreeRaidGear(GearKind weapon)
    {
        var issued = CreateFreeRaidWeapon(weapon);
        var gear = new List<GearPiece>(Gear.SlotCount);
        var filledSlots = new bool[Gear.SlotCount];
        filledSlots[(int)GearSlot.Weapon] = true;
        foreach (var piece in Current.gear)
        {
            int slot = (int)Gear.Slot(piece.kind);
            if (!filledSlots[slot] && Gear.IsFree(piece))
            {
                gear.Add(piece);
                filledSlots[slot] = true;
            }
        }
        gear.Add(issued);
        return gear;
    }

    static List<GearPiece> TransferWornForRaid(Data profile)
    {
        var taken = profile.gear.FindAll(p => p.worn && !Gear.IsFree(p));
        profile.gear.RemoveAll(taken.Contains);
        FillBasicGearSlots(profile, taken);
        return taken;
    }

    static void FillBasicGearSlots(Data profile, List<GearPiece> taken)
    {
        foreach (var piece in taken)
        {
            var slot = Gear.Slot(piece.kind);
            if (WornIn(profile, slot) != null)
                continue;
            var basic = profile.gear.Find(p => Gear.IsFree(p) && Gear.Slot(p.kind) == slot);
            if (basic != null)
                basic.worn = true;
        }
    }

    public static void Save() => Save(Current);

    static void Save(Data profile)
    {
        var json = JsonUtility.ToJson(profile);
#if UNITY_EDITOR
        if (probeWriter != null)
        {
            probeWriter(json);
            return;
        }
#endif
        PlayerPrefs.SetString(Key, json);
        PlayerPrefs.Save();
    }

    /// <summary>Стереть прогресс и начать заново</summary>
    public static void Reset()
    {
        var fresh = NewProfile();
        Save(fresh);
        data = fresh;
    }

    /// <summary>Припасы бесплатного набора выдаются отдельно от личного рюкзака.</summary>
    public static ItemCounts FreeKit(GearKind weapon)
    {
        if (!IsFreeRaidWeapon(weapon))
            throw new ArgumentOutOfRangeException(nameof(weapon), weapon, "Ствол не входит в бесплатный комплект.");
        var ammo = Items.AmmoFor(weapon);
        return new ItemCounts { [ammo] = 2 * Items.PackSize(ammo), [ItemId.Medkit] = 1, [ItemId.Grenade] = 2 };
    }

    public static int SupplyTransferCount(ItemId item, bool toBackpack)
    {
        if (!Items.IsGear(item))
            return 0;
        var source = toBackpack ? Current.stash : Current.carried;
        return Mathf.Min(source[item], Items.PackSize(item));
    }

    public static void MoveSupply(ItemId item, bool toBackpack)
    {
        int count = SupplyTransferCount(item, toBackpack);
        if (count == 0)
            return;
        var source = toBackpack ? Current.stash : Current.carried;
        var destination = toBackpack ? Current.carried : Current.stash;
        source[item] -= count;
        destination[item] += count;
        try { Save(); }
        catch
        {
            destination[item] -= count;
            source[item] += count;
            throw;
        }
    }

    /// <summary>Комплект, предметы под риском и припасы на вылазку. Выдача и счётчик сохраняются вместе.</summary>
    public static (List<GearPiece> dressed, List<GearPiece> atRisk, ItemCounts backpack) TakeRaidLoadout(GearKind? issuedWeapon)
    {
        var profile = Current;
        bool free = issuedWeapon.HasValue;
        var dressed = issuedWeapon is GearKind weapon ? FreeRaidGear(weapon) : new List<GearPiece>(Worn());
        var atRisk = free ? new List<GearPiece>() : TransferWornForRaid(profile);
        var backpack = free ? FreeKit(issuedWeapon.Value) : new ItemCounts();
        if (!free)
        {
            backpack.CopyFrom(profile.carried);
            profile.carried.Clear();
        }
        profile.raids++;
        Save();
        return (dressed, atRisk, backpack);
    }

    /// <summary>
    /// Эвакуация: припасы возвращаются в рюкзак базы, материалы идут на склад.
    /// Надетые части под риском возвращаются надетыми и заменяют серые вещи в своих слотах.
    /// Выданный ствол становится личным снаряжением. Серый базовый ствол уже доступен в профиле.
    /// Найденные части попадают в запас снаряжения и обучают верстак по своему цвету.
    /// </summary>
    public static void Extract(int raidNumber, ItemCounts brought, List<GearPiece> wornGear, GearKind? issuedWeapon = null,
        IReadOnlyList<GearPiece> foundGear = null)
    {
        var profile = UnsettledRaid(raidNumber);
        if (profile == null)
            return;

        var recovered = issuedWeapon is GearKind kind ? CreateFreeRaidWeapon(kind) : null;
        foreach (var piece in wornGear)
        {
            var basic = WornIn(Gear.Slot(piece.kind));
            if (basic != null)
                basic.worn = false;
            piece.worn = true;
            Current.gear.Add(piece);
        }
        if (recovered != null && !Gear.IsFree(recovered))
            Current.gear.Add(recovered);

        int gearXpGained = 0;
        var learned = new int[Gear.SetCount];
        var finds = new List<GearPiece>();
        if (foundGear != null)
        {
            // Изучаем от низкого качества к высокому. Для отчёта разворачиваем уже отсортированный снимок.
            finds.AddRange(foundGear);
            finds.Sort((a, b) => ((int)a.quality).CompareTo((int)b.quality));
            foreach (var piece in finds)
            {
                var set = Gear.Set(piece.kind);
                int previousXp = Crafting.Xp(set);
                Crafting.Learn(piece);
                int gained = Crafting.Xp(set) - previousXp;
                learned[(int)set] += gained;
                gearXpGained += gained;
            }
            finds.Reverse();
            foreach (var piece in foundGear)
            {
                piece.worn = false;
                Current.gear.Add(piece);
            }
        }

        foreach (var id in Items.All)
        {
            int count = brought[id];
            if (count <= 0)
                continue;
            if (Items.IsGear(id))
                profile.carried[id] += count;
            else
                profile.stash[id] += count;
        }
        profile.extractions++;
        profile.settledRaid = raidNumber;
        Save(profile);

        LastRaid = new RaidResult
        {
            extracted = true,
            recoveredWeapon = issuedWeapon,
            gearLootCount = foundGear?.Count ?? 0,
            gearXpGained = gearXpGained,
            learned = learned,
            finds = finds.ToArray(),
            issued = recovered,
        };
        LastRaid.items.CopyFrom(brought);
    }

    /// <summary>
    /// Персонаж уничтожен: материалы из защищённого кармана kept ложатся на склад, остальной рюкзак потерян.
    /// Сохранённые вещи возвращаются в запас, освободившиеся слоты занимает базовый набор.
    /// </summary>
    public static void Lose(int raidNumber, ItemCounts lost, ItemCounts kept, List<GearPiece> wornGear,
        int droppedGearCount = 0, float saveGearChance = 0f)
    {
        var profile = UnsettledRaid(raidNumber);
        if (profile == null)
            return;

        FillBasicGearSlots(profile, wornGear);
        var lostGear = new List<GearPiece>();
        var savedGear = new List<GearPiece>();
        foreach (var piece in wornGear)
        {
            if (GearBonuses.RollChance(saveGearChance))
            {
                piece.worn = false;
                profile.gear.Add(piece);
                savedGear.Add(piece);
            }
            else
                lostGear.Add(piece);
        }
        foreach (var id in Items.All)
            if (kept[id] > 0)
                profile.stash[id] += kept[id];
        profile.settledRaid = raidNumber;
        Save(profile);
        LastRaid = new RaidResult
        {
            extracted = false,
            gearLootCount = droppedGearCount,
            lostGear = lostGear.ToArray(),
            savedGear = savedGear.ToArray(),
        };
        LastRaid.items.CopyFrom(lost);
        LastRaid.kept.CopyFrom(kept);
    }

    // Результат и награды сохраняются вместе. Старое или повторное завершение не проводит выплаты.
    static Data UnsettledRaid(int raidNumber)
    {
        var profile = Current;
        return raidNumber > 0 && profile.raids == raidNumber && profile.settledRaid != raidNumber ? profile : null;
    }
}
