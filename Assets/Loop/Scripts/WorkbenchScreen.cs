using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using static BaseScreenUI;

/// <summary>Верстак на базе. Рецепт выбирает только подтверждение, а результат хранит собственную ссылку для повтора.</summary>
public partial class WorkbenchScreen : MonoBehaviour, ITransactionScreen
{
    [SerializeField] Canvas canvas;
    [SerializeField] CanvasGroup group;
    [SerializeField] GameObject player;
    [SerializeField] Sprite rounded, outline, glow;
    [SerializeField] Sprite[] gearIcons;
    [SerializeField] Sprite[] supplyIcons;

    sealed class Category
    {
        public GearSet? set;
        public string Name => set.HasValue ? Gear.SetName(set.Value) : "Припасы";
        public readonly List<Entry> recipes = new();
        public Entry last;
        public Button button;
        public Text info;
        public Image frame;
    }

    sealed class Entry
    {
        public Category category;
        public GearRecipe gear;
        public Recipe supply;
        public string Name => gear != null ? Gear.Name(gear.result) : Items.Name(supply.result);
        public int Amount => supply?.amount ?? 1;
        public (ItemId item, int count)[] Cost => gear != null ? gear.cost : supply.cost;
    }

    readonly List<Category> categories = new();
    readonly List<Entry> entries = new();
    const int PageSize = 6;
    int firstRecipe;
    readonly int[] owned = new int[Gear.All.Length];
    Entry selected, crafted;
    internal uint ViewRevision { get; private set; }
    uint ITransactionScreen.ViewRevision => ViewRevision;
    bool ITransactionScreen.CancelRequested => CancelRequested;
    internal WorkbenchAudio Sound { get; set; }
    internal Sprite Glow => glow;
    internal Sprite Rounded => rounded;
    int openedFrame;
    bool isOpen;
    float fade;

    public Sprite SupplyIcon(ItemId id)
    {
        if (supplyIcons == null || (int)id >= supplyIcons.Length || !supplyIcons[(int)id])
            throw new System.InvalidOperationException($"На верстаке отсутствует иконка {id}.");
        return supplyIcons[(int)id];
    }

    Sprite Icon(GearKind kind, GearQuality quality) => gearIcons[(int)kind * Gear.QualityCount + (int)quality];
    Sprite Preview(Entry e) => e.gear == null ? SupplyIcon(e.supply.result)
        : Icon(e.gear.result, Crafting.Usual(Crafting.Level(e.category.set.Value)));

    void Awake()
    {
        canvas.enabled = false;
        group.interactable = group.blocksRaycasts = false;
        for (int i = 0; i < Gear.SetCount; i++)
        {
            var category = new Category { set = (GearSet)i };
            foreach (var gear in GearRecipe.All)
                if (Gear.Set(gear.result) == category.set)
                    category.recipes.Add(new Entry { gear = gear, category = category });
            if (category.recipes.Count > 0)
                categories.Add(category);
        }
        var supplies = new Category();
        foreach (var supply in Recipe.All)
            supplies.recipes.Add(new Entry { supply = supply, category = supplies });
        if (supplies.recipes.Count > 0)
            categories.Add(supplies);
        foreach (var category in categories)
            entries.AddRange(category.recipes);
        if (entries.Count == 0)
            throw new System.InvalidOperationException("У верстака нет рецептов.");
    }

    public void Open()
    {
        if (canvas.enabled)
            return;
        if (!page)
            BuildLayout();
        selected ??= entries.Find(CanMake) ?? entries[0];
        page.gameObject.SetActive(true);
        isOpen = true;
        openedFrame = Time.frameCount;
        canvas.enabled = true;
        group.alpha = 0;
        group.interactable = group.blocksRaycasts = true;
        LoopGui.SetModal(true, player);
        Refresh();
        StartPreview();
        FocusRecipe();
    }

    void OnDestroy()
    {
        if (canvas.enabled && player)
            LoopGui.SetModal(false, player);
    }

    void Close()
    {
        ViewRevision++;
        isOpen = false;
        group.interactable = false;
        AnimateSpent(1);
        EventSystem.current.SetSelectedGameObject(null);
    }

    // EventSystem и экран могут обработать ввод в разном порядке. Отмена приоритетнее подтверждения.
    internal bool CancelRequested
    {
        get
        {
            var keyboard = Keyboard.current;
            return keyboard != null && (keyboard.escapeKey.wasPressedThisFrame || keyboard.eKey.wasPressedThisFrame ||
                crafted != null && keyboard.spaceKey.wasPressedThisFrame) ||
                Gamepad.current != null && Gamepad.current.buttonEast.wasPressedThisFrame;
        }
    }

    void Update()
    {
        if (!canvas.enabled)
            return;
        float target = isOpen ? 1f : 0f;
        if (fade != target)
        {
            fade = Mathf.MoveTowards(fade, target, Time.unscaledDeltaTime / 0.18f);
            group.alpha = Mathf.SmoothStep(0, 1, fade);
            page.anchoredPosition = Vector2.down * ((1f - group.alpha) * 24f);
        }
        if (!isOpen && fade == 0f)
        {
            canvas.enabled = group.blocksRaycasts = false;
            page.gameObject.SetActive(false);
            LoopGui.SetModal(false, player);
            return;
        }
        UpdateEffects();
        if (!isOpen || openedFrame == Time.frameCount)
            return;
        if (CancelRequested)
        {
            if (crafted != null)
                HideResult();
            else
                Close();
        }
        else if (EventSystem.current.currentSelectedGameObject == null)
        {
            if (crafted != null)
                EventSystem.current.SetSelectedGameObject(resultOk.gameObject);
            else
                FocusRecipe();
        }
    }

    static bool CanMake(Entry entry) => Crafting.HasCost(entry.Cost);

    void Select(Entry entry)
    {
        if (!isOpen || crafted != null)
            return;
        if (selected == entry)
        {
            int selectedPage = entry.category.recipes.IndexOf(entry) / PageSize;
            if (firstRecipe / PageSize != selectedPage)
            {
                Sound.Select(step: true);
                ShowPage(selectedPage);
                FocusRecipe();
            }
            return;
        }
        Sound.Select();
        selected = entry;
        ShowSelection();
        StartPreview();
    }

    void FocusRecipe() => EventSystem.current.SetSelectedGameObject(CurrentCard().gameObject);

    Button CurrentCard()
    {
        int index = selected.category.recipes.IndexOf(selected) - firstRecipe;
        return cards[index >= 0 && index < PageSize ? index : 0].Button;
    }

    void Refresh()
    {
        // Размер инвентаря влияет только на открытие и выдачу, а не на каждое перемещение по рецептам.
        System.Array.Clear(owned, 0, owned.Length);
        foreach (var piece in Profile.Current.gear)
            owned[(int)piece.kind]++;
        foreach (var (item, amount, _) in stocks)
            amount.text = Profile.Current.stash[item].ToString();
        foreach (var category in categories)
        {
            int available = 0;
            foreach (var recipe in category.recipes)
                if (CanMake(recipe))
                    available++;
            string level = category.set is GearSet set ? $"Ур. {Crafting.Level(set)}    " : "";
            category.info.text = $"{level}Доступно {available}/{category.recipes.Count}";
        }
        ShowSelection();
    }

    void ShowSelection()
    {
        var current = selected.category;
        current.last = selected;
        foreach (var category in categories)
            category.frame.color = category == current ? Aqua : Border;
        listTitle.text = current.Name;
        ShowDetails();
        ShowPage(current.recipes.IndexOf(selected) / PageSize);
    }

    // Смена страницы не выбирает рецепт. Правая панель и «Сделать» по-прежнему относятся к selected.
    void ShowPage(int number)
    {
        var recipes = selected.category.recipes;
        int pages = (recipes.Count + PageSize - 1) / PageSize;
        if (number < 0 || number >= pages)
            return;
        ViewRevision++;
        firstRecipe = number * PageSize;
        if (pageNumber)
        {
            pageNumber.transform.parent.gameObject.SetActive(pages > 1);
            pageNumber.text = $"{number + 1} / {pages}";
            previousPage.interactable = number > 0;
            nextPage.interactable = number + 1 < pages;
            previousArrow.color = previousPage.interactable ? Ink : Border;
            nextArrow.color = nextPage.interactable ? Ink : Border;
        }
        bool single = recipes.Count == 1;
        float height = single ? 496 : recipes.Count <= 4 ? 350 : 230;
        for (int i = 0; i < cards.Count; i++)
        {
            var card = cards[i];
            int index = firstRecipe + i;
            card.gameObject.SetActive(index < recipes.Count);
            if (index >= recipes.Count)
                continue;
            var entry = recipes[index];
            string info = entry.gear != null ? $"В наличии {owned[(int)entry.gear.result]}"
                : $"На складе {Profile.Current.stash[entry.supply.result]}";
            card.Show(i, single, height, Preview(entry), entry.Name, entry.Amount, info, CanMake(entry), entry == selected);
        }
        LinkControls();
    }

    void ShowDetails()
    {
        var entry = selected;
        detailName.text = entry.Name;
        detailIcon.sprite = Preview(entry);
        detailAbout.text = entry.gear != null ? Gear.About(entry.gear.result) : entry.supply.about;
        for (int i = 0; i < costs.Count; i++)
        {
            costs[i].gameObject.SetActive(i < entry.Cost.Length);
            if (i < entry.Cost.Length)
            {
                var (item, need) = entry.Cost[i];
                costs[i].Show(item, Profile.Current.stash[item], need);
            }
        }
        qualitySection.gameObject.SetActive(entry.gear != null);
        supplySection.gameObject.SetActive(entry.supply != null);
        if (entry.gear != null)
        {
            var kind = entry.gear.result;
            var set = Gear.Set(kind);
            detailInfo.text = Gear.IsWeapon(kind) ? $"Оружие   /   {Items.Name(Items.AmmoFor(kind))}" : Gear.SlotName(Gear.Slot(kind));
            int level = Crafting.Level(set);
            for (int i = 0; i < chances.Length; i++)
            {
                var quality = (GearQuality)((int)Crafting.Usual(level) + i);
                var view = chances[i];
                view.icon.sprite = Icon(kind, quality);
                view.label.text = Gear.QualityName(quality);
                view.label.color = Color.Lerp(Gear.QualityColor(quality), Color.white, 0.22f);
                view.odds.text = $"{Mathf.RoundToInt(100f * Crafting.Chance(kind, quality))}%";
                view.bonuses.text = BonusCount((int)quality);
                view.stripe.color = Gear.QualityColor(quality);
            }
            ShowProgress(set, level);
        }
        else
        {
            detailInfo.text = $"Припасы   /   ×{entry.Amount} за раз";
            guideTitle.text = "Припасы";
            guideBody.text = "В каждой партии одно и то же количество припасов без бонусов.";
            guideNote.text = "Припасы не дают опыта. Для роста уровня делай вещи нужного комплекта.";
            int count = Profile.Current.stash[entry.supply.result];
            supplyYield.text = $"{count}   +   {entry.Amount}   =   {count + entry.Amount}";
        }
        bool can = CanMake(entry);
        makeButton.interactable = can;
        string amount = entry.Amount > 1 ? $" ×{entry.Amount}" : "";
        makeLabel.text = can ? $"Сделать   ·   {entry.Name}{amount}" : "Не хватает материалов";
        makeLabel.color = can ? Background : Muted;
        reason.text = can ? (entry.gear != null ? "В снаряжение  ·  Сохранится сразу" : "На склад  ·  Сохранится сразу") : Missing(entry);
        reason.color = can ? Muted : Risk;
    }

    // Качество разыгрывается до начисления опыта. Прогноз не меняет шансы текущей попытки.
    void ShowProgress(GearSet set, int level)
    {
        levelLabel.text = $"Уровень комплекта   {level} / {Crafting.MaxLevel}";
        if (level == Crafting.MaxLevel)
        {
            guideTitle.text = "Высший уровень";
            guideBody.text = "Все рецепты комплекта достигли лучших шансов качества.";
            guideNote.text = "Уровень сохранится, даже если потеряешь снаряжение в вылазке.";
            levelXp.text = "Максимум";
            levelBar.rectTransform.anchorMax = Vector2.one;
            levelForecast.text = "Следующие попытки сохранят эти шансы.";
            return;
        }

        guideTitle.text = "Рост комплекта";
        guideBody.text = "Новый уровень улучшает шансы качества у всех рецептов комплекта.";
        var threshold = Crafting.Usual(level) + 1;
        string higher = threshold == GearQuality.Orange ? "" : " и выше";
        guideNote.text = $"Для опыта вывези вещь комплекта с вылазки.\n{Gear.QualityName(threshold)}{higher}";
        int from = Crafting.XpForLevel(level);
        int needed = Crafting.XpForLevel(level + 1) - from;
        int xp = Crafting.Xp(set) - from;
        levelXp.text = $"Опыт  {xp} / {needed}  ·  +1 за вещь";
        levelBar.rectTransform.anchorMax = new Vector2(xp / (float)needed, 1);
        string when = xp + 1 == needed ? $"После крафта, ур. {level + 1}" : $"На уровне {level + 1}";
        levelForecast.text = $"{when} · {QualityOdds(level + 1)}";
    }

    static string QualityOdds(int level)
    {
        var usual = Crafting.Usual(level);
        int chance = Mathf.RoundToInt(100f * Crafting.NextChance(level));
        return $"{Gear.QualityName(usual)} {100 - chance}%  /  {Gear.QualityName(usual + 1)} {chance}%";
    }

    static string BonusCount(int count) => count switch
    {
        0 => "Без бонусов",
        1 => "1 бонус",
        < 5 => $"{count} бонуса",
        _ => $"{count} бонусов"
    };

    static string Missing(Entry entry)
    {
        var missing = new List<string>();
        foreach (var (item, count) in entry.Cost)
        {
            int deficit = count - Profile.Current.stash[item];
            if (deficit > 0)
                missing.Add($"{Items.Name(item)} ×{deficit}");
        }
        return "Нужно ещё   " + string.Join("  ·  ", missing);
    }

    void Make()
    {
        if (crafted == null)
            Craft(selected);
    }

    void Craft(Entry entry)
    {
        if (!isOpen || CancelRequested)
            return;
        if (!CanMake(entry))
        {
            Sound.Failed();
            Refresh();
            if (crafted != null)
                UpdateRepeat(entry, false);
            return;
        }
        try
        {
            CreateAndShow(entry);
        }
        catch (PlayerPrefsException error)
        {
            Sound.Failed();
            Debug.LogWarning($"Не удалось записать профиль при изготовлении «{entry.Name}». {error.Message}", this);
            if (crafted != null)
                resultHeading.text = "ПРЕДЫДУЩАЯ ВЫДАЧА";
            var message = crafted == null ? reason : repeatInfo;
            message.color = Risk;
            message.text = crafted == null ? "Не удалось сохранить. Материалы не потрачены."
                : "Повтор не сохранён. Дополнительных списаний нет.";
        }
    }

    void CreateAndShow(Entry entry)
    {
        bool leveledUp = false;
        if (entry.gear != null)
        {
            var set = Gear.Set(entry.gear.result);
            int before = Crafting.Level(set);
            var piece = Crafting.Craft(entry.gear);
            int level = Crafting.Level(set);
            resultIcon.sprite = Icon(piece.kind, piece.quality);
            resultQuality.text = Gear.QualityName(piece.quality) + "   ·   " + BonusCount(piece.buffs.Length);
            resultQuality.color = Color.Lerp(Gear.QualityColor(piece.quality), Color.white, 0.2f);
            resultNote.text = "В снаряжении [I]   ·   Не надето";
            string name = Gear.SetName(set);
            leveledUp = before != level;
            if (leveledUp)
                resultLevel.text = $"{name}   ·   Новый уровень {level}!\nТеперь для всех рецептов   ·   {QualityOdds(level)}";
            else if (level == Crafting.MaxLevel)
                resultLevel.text = $"{name}   ·   Максимальный уровень";
            else
            {
                int from = Crafting.XpForLevel(level);
                resultLevel.text = $"{name}   ·   +1 опыта   ·   {Crafting.Xp(set) - from} / {Crafting.XpForLevel(level + 1) - from}";
            }
            for (int i = 0; i < piece.buffs.Length; i++)
                buffRows[i].text = GearBuffs.Format(piece.buffs[i]);
            SetResultHeight(piece.buffs.Length);
            Sound.Crafted(piece.quality, leveledUp);
        }
        else
        {
            var recipe = entry.supply;
            Crafting.Craft(recipe);
            resultIcon.sprite = SupplyIcon(recipe.result);
            resultQuality.text = $"+{recipe.amount} на склад";
            resultQuality.color = Aqua;
            resultNote.text = $"На складе теперь   {Profile.Current.stash[recipe.result]}";
            resultLevel.text = "Перед вылазкой переложи припасы в рюкзак.";
            SetResultHeight(0);
            Sound.Supplied();
        }
        bool again = crafted != null;
        crafted = entry;
        Refresh();
        resultHeading.text = "СОЗДАНО И СОХРАНЕНО";
        resultName.text = entry.Name;
        var paid = new List<string>();
        foreach (var (item, count) in entry.Cost)
            paid.Add($"{Items.Name(item)} −{count}");
        resultPaid.text = "Списано    " + string.Join("   ·   ", paid);
        UpdateRepeat(entry, leveledUp);
        StartReceipt(leveledUp, again);
        pageGroup.interactable = pageGroup.blocksRaycasts = false;
        EventSystem.current.SetSelectedGameObject(resultOk.gameObject);
    }

    void UpdateRepeat(Entry entry, bool leveledUp)
    {
        bool canRepeat = CanMake(entry);
        resultAgain.interactable = canRepeat;
        againLabel.color = canRepeat ? Background : Muted;
        againLabel.text = $"Ещё раз   ×{entry.Amount}";
        repeatInfo.color = canRepeat ? Muted : Risk;
        repeatInfo.text = !canRepeat ? Missing(entry) : entry.gear == null ? "Ещё одна партия за те же материалы"
            : leveledUp ? "Повторить с новыми шансами за те же материалы"
            : $"Следующая вещь   ·   {QualityOdds(Crafting.Level(entry.category.set.Value))}";
        Link(resultOk, null, canRepeat ? resultAgain : null, null, null);
    }

    void HideResult()
    {
        Sound.Select();
        ViewRevision++;
        ShowSpent();
        crafted = null;
        resultGroup.gameObject.SetActive(false);
        pageGroup.interactable = pageGroup.blocksRaycasts = true;
        FocusRecipe();
    }
}
