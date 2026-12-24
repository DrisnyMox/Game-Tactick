public enum ResourceKind
{
    /// <summary>Точка захвата с ценным ресурсом в поле (внутри стен источников нет)</summary>
    CapturePoint,
    /// <summary>Остров: причал с лодкой на берегу (высадка и эвакуация)</summary>
    Landing,
    /// <summary>Остров: руины дома старого мира — бетон, железо, электроника</summary>
    Ruin,
    /// <summary>Остров: ржавый остов корабля на пляже</summary>
    Wreck,
    /// <summary>Ржавый Атолл: сухогруз на мели в центре лагуны</summary>
    Freighter,
    /// <summary>Ржавый Атолл: площадка разбора металлолома</summary>
    SalvagePlatform,
    /// <summary>Ржавый Атолл: береговая верфь</summary>
    Shipyard,
    /// <summary>Ржавый Атолл: баржи и береговые укрытия без ящика с добычей</summary>
    AtollDebris,
    /// <summary>Цветущие террасы. Дворец и садовые павильоны с ящиками на нижнем ярусе.</summary>
    Palace,
    Pavilion,
    /// <summary>Ориентиры пролива без ящиков.</summary>
    Aqueduct,
    Sailboat,
    /// <summary>Храм лиан. Ящики в центральном зале, боковых сокровищницах и малых святилищах.</summary>
    Temple,
    Reliquary,
    Shrine,
    /// <summary>Ворота над протокой, без ящика.</summary>
    RiverGate,
}
