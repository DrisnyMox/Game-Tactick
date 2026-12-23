using System;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>Canvas рейда: карточка подбора и текущее содержимое рюкзака.</summary>
public sealed partial class RaidLootView : MonoBehaviour
{
    Backpack backpack;
    int pocketMaterials;
    Sprite[] icons;
    Sprite[] supplyIcons;
    GearPiece pendingPiece;
    bool pendingCache;
    int pendingCount;
    float revealStart;
    float revealDuration;
    bool revealPlaying;
    int shownGearCount = -1;
    readonly int[] shownItems = new int[Items.All.Length];

    public bool InventoryOpen => inventory.activeSelf;

    public Rect? OpenInventoryBounds
    {
        get
        {
            if (!InventoryOpen)
                return null;
            var rect = (RectTransform)inventory.transform;
            var min = RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(rect.rect.min));
            var max = RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(rect.rect.max));
            return new Rect(min.x, Screen.height - max.y, max.x - min.x, max.y - min.y);
        }
    }

    public static RaidLootView Create(Scene scene, Backpack backpack, int pocketMaterials,
        Sprite[] icons, Sprite[] supplyIcons, Texture2D glow)
    {
        if (!glow || icons == null || icons.Length != Gear.All.Length * Gear.QualityCount ||
            Array.Exists(icons, icon => !icon))
            throw new InvalidOperationException("В RaidDirector нужно назначить свечение и все иконки снаряжения.");

        foreach (var id in Items.All)
            if (Items.IsGear(id) && (supplyIcons == null || supplyIcons.Length <= (int)id || !supplyIcons[(int)id]))
                throw new InvalidOperationException($"В RaidDirector отсутствует иконка {id}.");
        var root = new GameObject("Raid Loot Canvas", typeof(RectTransform), typeof(Canvas),
            typeof(UnityEngine.UI.CanvasScaler));
        SceneManager.MoveGameObjectToScene(root, scene);
        var view = root.AddComponent<RaidLootView>();
        view.backpack = backpack;
        view.pocketMaterials = pocketMaterials;
        view.icons = icons;
        view.supplyIcons = supplyIcons;
        Array.Fill(view.shownItems, -1);
        view.Build(glow);
        return view;
    }

    public void QueueFind(GearPiece piece, bool fromCache)
    {
        pendingCount++;
        if (pendingPiece == null || fromCache || !pendingCache && piece.quality >= pendingPiece.quality)
        {
            pendingPiece = piece;
            pendingCache = fromCache;
        }
    }

    public void SetInventoryOpen(bool open)
    {
        inventory.SetActive(open);
        if (!open)
            return;

        gearScroll.StopMovement();
        gearScroll.content.anchoredPosition = Vector2.zero;
        RefreshInventory();
    }

    public void ScrollInventory(int rows)
    {
        float range = ScrollRange;
        if (range > 0f)
            gearScroll.verticalNormalizedPosition = Mathf.Clamp01(
                gearScroll.verticalNormalizedPosition - rows * GearRowHeight / range);
    }

    void LateUpdate()
    {
        if (SettingsMenu.IsOpen || ArenaLoadingScreen.IsShown)
        {
            reveal.gameObject.SetActive(false);
            return;
        }
        if (InventoryOpen)
            RefreshInventory();

        float age = Time.time - revealStart;
        if (revealPlaying && age >= revealDuration)
            revealPlaying = false;
        if (pendingPiece != null && (!revealPlaying || pendingCache))
        {
            ShowFind();
            age = 0f;
        }
        reveal.gameObject.SetActive(revealPlaying);
        if (!revealPlaying)
            return;

        float entrance = 1f - Mathf.Pow(1f - Mathf.Clamp01(age / 0.23f), 3f);
        reveal.alpha = Mathf.Min(entrance, Mathf.Clamp01((revealDuration - age) / 0.36f));
        reveal.transform.localScale = Vector3.one * Mathf.Lerp(0.94f, 1f, entrance);
    }

    void ShowFind()
    {
        var piece = pendingPiece;
        var quality = piece.quality;
        string source = pendingCache ? "НАЙДЕНО В ЦЕННОМ ЯЩИКЕ" : "НАЙДЕНО СНАРЯЖЕНИЕ";
        revealSource.text = pendingCount > 1 ? $"{source}  ·  +{pendingCount - 1} в рюкзаке" : source;
        revealName.text = Gear.Name(piece.kind);
        revealQuality.text = Gear.QualityName(quality);
        revealIcon.sprite = Icon(piece);
        var tint = Gear.QualityColor(quality);
        revealQuality.color = revealTrim.color = tint;
        tint.a = quality switch
        {
            GearQuality.Orange => 0.87f,
            GearQuality.Purple => 0.61f,
            _ => 0.32f,
        };
        revealGlow.color = tint;
        revealStart = Time.time;
        revealDuration = quality switch
        {
            GearQuality.Orange => 3f,
            GearQuality.Purple => 2.7f,
            _ => 2.2f,
        };
        revealPlaying = true;
        pendingPiece = null;
        pendingCache = false;
        pendingCount = 0;
    }

    Sprite Icon(GearPiece piece) => icons[(int)piece.kind * Gear.QualityCount + (int)piece.quality];

    float ScrollRange => Mathf.Max(0f, gearScroll.content.rect.height - gearScroll.viewport.rect.height);

    void RefreshInventory()
    {
        var gear = backpack.GearLoot;
        if (shownGearCount != gear.Count)
        {
            shownGearCount = gear.Count;
            inventoryGearHeading.text = $"Снаряжение  ·  {gear.Count}";
            noGear.SetActive(gear.Count == 0);
            gearScroll.content.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, gear.Count * GearRowHeight);
            var content = gearScroll.content;
            content.anchoredPosition = new Vector2(0f, Mathf.Clamp(content.anchoredPosition.y, 0f, ScrollRange));
            gearScroll.verticalScrollbar.gameObject.SetActive(ScrollRange > 0f);
            scrollHint.SetActive(ScrollRange > 0f);
        }
        int first = Mathf.Max(0, Mathf.FloorToInt(gearScroll.content.anchoredPosition.y / GearRowHeight));
        for (int i = 0; i < gearRows.Length; i++)
        {
            var row = gearRows[i];
            int index = first + i;
            bool visible = index < gear.Count;
            row.Rect.gameObject.SetActive(visible);
            if (!visible)
                continue;
            var piece = gear[gear.Count - 1 - index];
            row.Rect.anchoredPosition = new Vector2(0f, -index * GearRowHeight);
            if (row.Piece == piece)
                continue;
            row.Piece = piece;
            row.Icon.sprite = Icon(piece);
            row.Title.text = Gear.Name(piece.kind);
            row.Detail.text = GearBuffs.Describe(piece);
            row.Quality.text = Gear.QualityName(piece.quality);
            row.Quality.color = row.Trim.color = Gear.QualityColor(piece.quality);
        }

        bool itemsChanged = false;
        var items = backpack.Contents;
        for (int i = 0; i < shownItems.Length; i++)
        {
            int count = items[Items.All[i]];
            if (shownItems[i] == count)
                continue;
            shownItems[i] = count;
            itemsChanged = true;
        }
        if (!itemsChanged)
            return;

        int shown = 0;
        for (int i = 0; i < shownItems.Length; i++)
        {
            int count = shownItems[i];
            if (count == 0)
                continue;
            var item = Items.All[i];
            var row = itemRows[shown++];
            row.Rect.gameObject.SetActive(true);
            bool supply = Items.IsGear(item);
            row.Icon.enabled = supply;
            row.Icon.sprite = supply ? supplyIcons[(int)item] : null;
            row.Title.rectTransform.offsetMin = new Vector2(supply ? 45 : 10, row.Title.rectTransform.offsetMin.y);
            row.Title.text = Items.ShortName(item);
            row.Title.color = item == backpack.AmmoType ? Accent : Ink;
            row.Count.text = count.ToString();
            row.Trim.color = Items.Tint(item);
        }
        for (int i = shown; i < itemRows.Length; i++)
            itemRows[i].Rect.gameObject.SetActive(false);
        noItems.SetActive(shown == 0);
        var pocket = ProtectedPocket.Of(items, pocketMaterials);
        pocketLabel.text = pocket.IsEmpty ? "Пусто" : pocket.Describe();
        weightLabel.text = $"Вес  {backpack.Weight} / {backpack.Capacity}";
        weightLabel.color = backpack.IsFull ? RaidCache.SignalColor : Muted;
    }
}
