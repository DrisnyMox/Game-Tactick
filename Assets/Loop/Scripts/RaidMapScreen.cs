using static BaseScreenUI;
using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using Button = UnityEngine.UI.Button;
using Image = UnityEngine.UI.Image;
using Text = UnityEngine.UI.Text;
using RawImage = UnityEngine.UI.RawImage;

/// <summary>Карта у причала. Выбранный район передаётся в окно подготовки снаряжения.</summary>
[DisallowMultipleComponent]
public sealed partial class RaidMapScreen : MonoBehaviour
{
    [SerializeField] GameObject player;
    [SerializeField] EventSystem events;
    [SerializeField] Texture2D chart;
    [SerializeField] Texture2D islandPreview;
    [SerializeField] Texture2D atollPreview;
    [SerializeField] Texture2D terracesPreview;
    [SerializeField] Texture2D junglePreview;

    sealed class Region
    {
        public Region(ArenaShape shape, string name, string terrain, string sites, Texture2D preview, Vector2 position)
        {
            Shape = shape;
            Name = name;
            Terrain = terrain;
            Sites = sites;
            Preview = preview;
            Position = position;
        }

        public ArenaShape Shape { get; }
        public string Name { get; }
        public string Terrain { get; }
        public string Sites { get; }
        public Texture2D Preview { get; }
        public Vector2 Position { get; }
        public Button Marker { get; set; }
        public Image MarkerBorder { get; set; }
        public Image MarkerDot { get; set; }
    }

    static ArenaShape lastDeparture = ArenaShape.Island;
    EquipmentScreen equipment;
    Region[] regions;
    Region selected;
    GameObject screen, rules;
    RawImage preview;
    Text regionName, regionTerrain, regionSites, ammo;
    Button prepare, showRules, closeRules, back;
    Button[] tabOrder;
    int openedFrame;
    bool wasSendingNavigation;
    bool isOpen;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetSelection() => lastDeparture = ArenaShape.Island;

    void Awake()
    {
        // SetupEquipment пересоздаёт Canvas, поэтому берём единственное окно снаряжения открытой базы.
        equipment = FindAnyObjectByType<EquipmentScreen>();
        if (!player || !events || !chart || !islandPreview || !atollPreview || !terracesPreview || !junglePreview || !equipment)
            throw new InvalidOperationException("RaidMapScreen: нужны игрок, EventSystem, карта, превью всех районов и окно снаряжения.");

        regions = new[]
        {
            new Region(ArenaShape.Terraces, "Цветущие террасы",
                "Парусники в мелком проливе. Лестницы ведут с пляжа на террасы дворца.",
                "Дворец и садовые павильоны", terracesPreview, new Vector2(0.14f, 0.55f)),
            new Region(ArenaShape.Jungle, "Храм лиан",
                "По обе стороны протоки в джунглях скрыты храмы с крытыми галереями.",
                "Залы, сокровищницы и святилища", junglePreview, new Vector2(0.27f, 0.17f)),
            new Region(ArenaShape.Island, "Бирюзовые Пределы",
                "Пальмовые острова, песчаные берега и мелководные лагуны.",
                "Руины и остовы судов", islandPreview, new Vector2(0.32f, 0.35f)),
            new Region(ArenaShape.RustAtoll, "Ржавый Атолл",
                "Верфи окружают тёмную лагуну. В центре лежит переломленный сухогруз.",
                "Верфи, грузовые площадки и сухогруз", atollPreview, new Vector2(0.66f, 0.66f))
        };
    }

    public void Open() => Open(Array.Find(regions, region => region.Shape == lastDeparture));

    void Open(Region region)
    {
        if (isOpen)
            return;

        if (!screen)
            BuildScreen();

        openedFrame = Time.frameCount;
        isOpen = true;
        wasSendingNavigation = events.sendNavigationEvents;
        // У карты свой порядок обхода. Клики по-прежнему обрабатывает InputSystemUIInputModule.
        events.sendNavigationEvents = false;
        if (!LoopGui.ModalOpen)
            LoopGui.SetModal(true, player);
        screen.SetActive(true);
        Select(region);
        RefreshAmmunition();
        Focus(selected.Marker);
    }

    void OnDisable() => Close();

    void Close()
    {
        if (!isOpen)
            return;
        Hide();
        if (LoopGui.ModalOpen && player)
            LoopGui.SetModal(false, player);
    }

    void Hide()
    {
        isOpen = false;
        if (rules)
            rules.SetActive(false);
        if (screen)
            screen.SetActive(false);
        if (events)
        {
            events.SetSelectedGameObject(null);
            events.sendNavigationEvents = wasSendingNavigation;
        }
    }

    void Update()
    {
        if (!isOpen || Time.frameCount == openedFrame || Keyboard.current is not Keyboard keyboard)
            return;

        if (keyboard.eKey.wasPressedThisFrame || keyboard.escapeKey.wasPressedThisFrame)
        {
            if (rules.activeSelf)
                HideRules();
            else
                Close();
            return;
        }

        if (!rules.activeSelf && (keyboard.leftArrowKey.wasPressedThisFrame || keyboard.rightArrowKey.wasPressedThisFrame))
        {
            int step = keyboard.leftArrowKey.wasPressedThisFrame ? -1 : 1;
            int index = (Array.IndexOf(regions, selected) + step + regions.Length) % regions.Length;
            Select(regions[index]);
            Focus(selected.Marker);
            return;
        }

        if (keyboard.tabKey.wasPressedThisFrame)
        {
            if (rules.activeSelf)
                Focus(closeRules);
            else
                CycleFocus(keyboard.shiftKey.isPressed ? -1 : 1);
            return;
        }

        if (keyboard.enterKey.wasPressedThisFrame || keyboard.numpadEnterKey.wasPressedThisFrame ||
            keyboard.spaceKey.wasPressedThisFrame)
        {
            var focused = events.currentSelectedGameObject;
            if (focused && focused.TryGetComponent(out Button button) && button.IsActive() && button.IsInteractable() &&
                (rules.activeSelf ? button == closeRules : Array.IndexOf(tabOrder, button) >= 0))
                button.onClick.Invoke();
        }
    }

    void Focus(Button button) => events.SetSelectedGameObject(button.gameObject);

    void CycleFocus(int step)
    {
        var focused = events.currentSelectedGameObject;
        int index = Array.FindIndex(tabOrder, button => button.gameObject == focused);
        if (index < 0 && step < 0)
            index = 0;
        index = (index + step + tabOrder.Length) % tabOrder.Length;
        Focus(tabOrder[index]);
    }

    void Select(Region region)
    {
        selected = region;
        foreach (var entry in regions)
        {
            bool active = entry == selected;
            entry.MarkerBorder.color = active ? Accent : Border;
            entry.MarkerDot.color = active ? Accent : Muted;
        }
        preview.texture = region.Preview;
        regionName.text = region.Name;
        regionTerrain.text = region.Terrain;
        regionSites.text = region.Sites;
    }

    void RefreshAmmunition()
    {
        var ammoType = Items.AmmoFor(Profile.WornIn(GearSlot.Weapon).kind);
        int rounds = Profile.Current.carried[ammoType];
        ammo.text = $"{Items.ShortName(ammoType)} в рюкзаке: {rounds}";
        ammo.color = rounds == 0 ? Warning : Ink;
    }

    void ShowRules()
    {
        rules.SetActive(true);
        Focus(closeRules);
    }

    void HideRules()
    {
        rules.SetActive(false);
        Focus(showRules);
    }

    void OpenPreparation()
    {
        if (!isOpen || rules.activeSelf)
            return;

        var region = selected;
        Hide();
        equipment.OpenForRaid(region.Name, () => Open(region), issuedWeapon =>
        {
            lastDeparture = region.Shape;
            LoopGui.SetModal(false, player);
            RaidDirector.Depart(region.Shape, issuedWeapon);
        });
    }
}
