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
}
