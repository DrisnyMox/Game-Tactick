using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Свойства частей снаряжения: имя на экране, слот, модель на игроке (дочерний объект с этим именем, его ставит
/// Tools/Unity/SetupGear.cs), комплект, описание. Серый базовый набор есть у каждого бесплатно и при уничтожении
/// не теряется (IsFree). Цвет качества (GearQuality) — у каждой части свой, на верстаке он зависит от уровня
/// комплекта (Crafting); скрафченное, в том числе базовый набор, теряется. Цвет красит светлую полосу части на игроке (Dress).
/// Ствол — тоже часть снаряжения, в слоте Weapon: его модель — префаб в Assets/Weapons (SurvivorShooter.arsenal),
/// цвет качества красит серые места ствола. Бесплатный серый ствол — ScrapRifle.
/// </summary>
public static class Gear
{
    public const int SlotCount = 6;
    public const int QualityCount = 6;
    public const int SetCount = (int)GearSet.BayPirates + 1;

    struct Info
    {
        public string name;
        public GearSlot slot;
        public bool basic;
        public GearSet set;
        public string about;
    }

    static readonly Info[] info =
    {
        new() { name = "Тканевый нагрудник", slot = GearSlot.Chest, basic = true, set = GearSet.Basic,
            about = "Плотная ткань со шнуровкой по бокам и ремнями на плечах." },
        new() { name = "Тканевые перчатки", slot = GearSlot.Hands, basic = true, set = GearSet.Basic,
            about = "Обмотки на кисти и предплечья с серой манжетой. Пальцы открыты: спуск чувствуется." },
        new() { name = "Штаны с верёвочным поясом", slot = GearSlot.Legs, basic = true, set = GearSet.Basic,
            about = "Серые ремни на бёдрах и заплатка на колене." },
        new() { name = "Тканевые ботинки", slot = GearSlot.Feet, basic = true, set = GearSet.Basic,
            about = "Шнуровка и два серых ремня." },
        new() { name = "Туника кочевника", slot = GearSlot.Chest, set = GearSet.Nomads,
            about = "Выгоревший лён без рукавов, бирюзовая накидка на плечах, шарф и пояс-обмотка с тремя сумками." },
        new() { name = "Ботинки кочевника", slot = GearSlot.Feet, set = GearSet.Nomads,
            about = "Высокое холщовое голенище, плетёная верёвочная подошва и бирюзовая обмотка." },
        new() { name = "Штаны кочевника", slot = GearSlot.Legs, set = GearSet.Nomads,
            about = "Льняные шорты до колена с подвёрнутой манжетой, пояс-кушак и бирюзовые обмотки крест-накрест на голенях." },
        new() { name = "Перчатки кочевника", slot = GearSlot.Hands, set = GearSet.Nomads,
            about = "Кожаные перчатки без пальцев, серые обмотки крест-накрест на запястье и светлая манжета на предплечье." },
        new() { name = "Штаны Культа Солнца", slot = GearSlot.Legs, set = GearSet.SunCult,
            about = "Индиго-чёрная ткань с тканым узором солнц, латунные наколенники и панель на бедре с медными проводами, серый пояс-повязка и обмотки." },
        new() { name = "Нагрудник Культа Солнца", slot = GearSlot.Chest, set = GearSet.SunCult,
            about = "Короткий жилет из индиго-чёрной ткани с узором солнц, латунный ворот, диски-панели на груди и спине, серые ремни крест-накрест и кушак, наплечник с солнечной панелью на левом плече." },
        new() { name = "Кеды Культа Солнца", slot = GearSlot.Feet, set = GearSet.SunCult,
            about = "Высокие кеды из тёмно-синей ткани с солнцами и раздвоенным носком, латунные накладки на носке, серая обмотка у щиколотки и латунное солнце с солнечной панелью сбоку." },
        new() { name = "Колпак Культа Солнца", slot = GearSlot.Head, set = GearSet.SunCult,
            about = "Колпак из индиго-чёрной ткани со стёжкой медной нитью и клапаном на затылке, серая полоса через макушку, латунный обруч с диском надо лбом и семь латунных лучей." },
        new() { name = "Перчатки Культа Солнца", slot = GearSlot.Hands, set = GearSet.SunCult,
            about = "Тёмно-синяя ткань с тиснёным узором до середины предплечья, серая обмотка на манжете, кожа и бляха на ладони, латунная панель на тыльной стороне." },
        new() { name = "Штаны «Атлантиса»", slot = GearSlot.Legs, set = GearSet.Atlantis,
            about = "Тёмно-зелёная ткань в шестигранник с бирюзовым светом. Справа бронечулок с серебряными пластинами и наколенником, слева поножь и ремень на бедре." },
        new() { name = "Нагрудник «Атлантиса»", slot = GearSlot.Chest, set = GearSet.Atlantis,
            about = "Жилет из тёмно-зелёной ткани в шестигранник с бирюзовыми светящимися линиями и воротом-стойкой, серебряные пластины на груди и спине, наплечники с ремнями на плечах, серые ремни крест-накрест и пояс." },
        new() { name = "Шлем «Атлантиса»", slot = GearSlot.Head, set = GearSet.Atlantis,
            about = "Шлем цвета морской волны в шестигранник с бирюзовыми светящимися линиями, серый гребень через макушку, серебряная окантовка, бирюзовый визор на глаза, наушники и щиток на подбородке." },
        new() { name = "Ботинки «Атлантиса»", slot = GearSlot.Feet, set = GearSet.Atlantis,
            about = "Высокое голенище из тёмно-зелёной ткани в шестигранник, серые ремни с пряжкой, серебряные пластины на подъёме, носке и пятке, бирюзовая полоса по подошве и серебряный знак-волна сбоку." },
        new() { name = "Перчатки «Атлантиса»", slot = GearSlot.Hands, set = GearSet.Atlantis,
            about = "Тёмно-зелёная ткань, серебряный наруч до локтя со светящейся полосой, шестигранник со светом на тыльной стороне, серебряные пластины на пальцах." },
        new() { name = "Винтовка из металлолома", slot = GearSlot.Weapon, basic = true, set = GearSet.Basic,
            about = "Островная самоделка из труб и листового железа. Бьёт ровно на любой дальности, базовый магазин на 30 патронов." },
        new() { name = "Карабин кочевника", slot = GearSlot.Weapon, set = GearSet.Nomads,
            about = "Ствол старого мира в малиновых накладках с гравировкой волн. Быстрый темп и лёгкий ход, " +
                    "но дальше 20 метров пуля слабеет." },
        new() { name = "Гранатомёт Культа Солнца", slot = GearSlot.Weapon, set = GearSet.SunCult,
            about = "Латунь с гравировкой солнц и барабан на шесть янтарных снарядов. " +
                    "Снаряд летит дугой и взрывается от удара, вблизи задевает и стрелка." },
        new() { name = "Коралловое осадное орудие", slot = GearSlot.Weapon, set = GearSet.Atlantis,
            about = "Находка с Кораллового Кладбища. Короб на 45 выстрелов, тяжёлая отдача. Стрелок удерживает орудие за верхнюю ручку у бедра." },
        new() { name = "Дробовик Пиратов Залива", slot = GearSlot.Weapon, set = GearSet.BayPirates,
            about = "Дробовик Пиратов Залива с базовым барабаном на восемь выстрелов. " +
                    "При удержании спуска стреляет очередью. Шесть дробин в залпе, урон быстро падает с расстоянием." },
    };

    public static readonly GearKind[] All = (GearKind[])System.Enum.GetValues(typeof(GearKind));

    public static string Name(GearKind kind) => info[(int)kind].name;
    public static GearSlot Slot(GearKind kind) => info[(int)kind].slot;
    /// <summary>Часть базового набора: серая выдаётся бесплатно (IsFree), остальные цвета крафтятся</summary>
    public static bool IsBasic(GearKind kind) => info[(int)kind].basic;
    public static GearSet Set(GearKind kind) => info[(int)kind].set;
    public static string About(GearKind kind) => info[(int)kind].about;

    public static string SetName(GearSet set) => set switch
    {
        GearSet.Basic => "Базовый набор",
        GearSet.Nomads => "Островные Кочевники",
        GearSet.SunCult => "Культ Солнца",
        GearSet.BayPirates => "Пираты Залива",
        _ => "Корпорация «Атлантис»",
    };
    /// <summary>Ствол: надевается в слот Weapon, в руки, а не на тело</summary>
    public static bool IsWeapon(GearKind kind) => Slot(kind) == GearSlot.Weapon;
    /// <summary>
    /// Имя дочернего объекта игрока с моделью части — оно же имя FBX в Assets/Models/Gear. У ствола — имя префаба
    /// в Assets/Weapons
    /// </summary>
    public static string Model(GearKind kind) => kind.ToString();

    public static string QualityName(GearQuality quality) => quality switch
    {
        GearQuality.Gray => "Серое",
        GearQuality.White => "Белое",
        GearQuality.Green => "Зелёное",
        GearQuality.Blue => "Синее",
        GearQuality.Purple => "Фиолетовое",
        _ => "Оранжевое",
    };

    /// <summary>Цвет качества в окне и на части (sRGB)</summary>
    public static Color QualityColor(GearQuality quality) => quality switch
    {
        GearQuality.Gray => new Color(0.58f, 0.6f, 0.62f),
        GearQuality.White => new Color(0.93f, 0.94f, 0.95f),
        GearQuality.Green => new Color(0.36f, 0.8f, 0.36f),
        GearQuality.Blue => new Color(0.27f, 0.56f, 0.98f),
        GearQuality.Purple => new Color(0.67f, 0.4f, 0.95f),
        _ => new Color(1f, 0.58f, 0.16f),
    };

    /// <summary>Бесплатная серая часть базового набора: есть всегда, в вылазке не теряется (Profile.GiveBasicSet)</summary>
    public static bool IsFree(GearKind kind, GearQuality quality) => IsBasic(kind) && quality == GearQuality.Gray;

    public static bool IsFree(GearPiece piece) => IsFree(piece.kind, piece.quality);

    /// <summary>Имя части с цветом качества — для итога вылазки и строки риска</summary>
    public static string FullName(GearPiece piece) => $"{Name(piece.kind)} ({QualityName(piece.quality).ToLower()})";

    public static string SlotName(GearSlot slot) => slot switch
    {
        GearSlot.Head => "Шлем",
        GearSlot.Chest => "Нагрудник",
        GearSlot.Hands => "Перчатки",
        GearSlot.Legs => "Штаны",
        GearSlot.Feet => "Ботинки",
        _ => "Оружие",
    };

    /// <summary>
    /// Показать на игроке эти части в их цвете качества, остальные снять, и дать в руки ствол из них
    /// (SurvivorShooter на том же объекте). Без ствола в руках — бесплатный серый ScrapRifle
    /// </summary>
    public static void Dress(WornGear worn, IEnumerable<GearPiece> pieces, bool changeWeapon = true)
    {
        var colors = new Dictionary<string, Color>();
        GearPiece weapon = null;
        foreach (var piece in pieces)
        {
            if (IsWeapon(piece.kind))
                weapon = piece;
            else
                colors.Add(Model(piece.kind), QualityColor(piece.quality));
        }
        worn.Show(colors);
        // Смена одежды не должна перезаправлять магазин или сбрасывать анимацию оружия.
        if (changeWeapon)
        {
            var shooter = worn.GetComponent<SurvivorShooter>();
            shooter.Bonuses = GearBonuses.MagazineOnly(weapon);
            shooter.SetWeapon(Model(weapon?.kind ?? GearKind.ScrapRifle), QualityColor(weapon?.quality ?? GearQuality.Gray));
        }
    }
}
