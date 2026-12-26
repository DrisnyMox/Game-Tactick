using static BaseScreenUI;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// База между вылазками: сцена Base. Персонаж ходит по острову; у места (BaseStation) по E открывается окно,
/// E или Esc закрывает. Пока окно открыто, ввод игрока выключен и курсор свободен (LoopGui.SetModal).
///  * Склад — что лежит на складе и что в рюкзаке; снаряжение перекладывается между ними. В вылазку идёт рюкзак.
///  * Торговец — продажа со склада за кредиты, покупка патронов и аптечек на склад.
///  * Верстак — своё окно на Canvas (WorkbenchScreen): крафт снаряжения и припасов.
///  * Причал — карта районов (RaidMapScreen) и выход в вылазку.
/// Сцену и места собирает Tools/Unity/SetupBase.cs (вызывается из SetupLoop.cs).
/// </summary>
public class BaseHub : MonoBehaviour
{
    const int MaxWadeVoxels = 4;

    [SerializeField] GameObject player;
    [SerializeField] VoxelArena arena;
    [SerializeField] BaseStation[] stations;
    [Tooltip("Окно верстака: у верстака E открывает его вместо окна базы")]
    [SerializeField] WorkbenchScreen workbench;
    [SerializeField] RaidMapScreen raidMap;
    [SerializeField] TraderAudio traderAudio = new();
    [SerializeField] WorkbenchAudio workbenchAudio = new();

    TraderWindow trader;
    BaseStation near;
    BaseStation open;
    StashWindow stash;
    float deepNoticeUntil = float.NegativeInfinity;
    Vector3 lastDry;
    CharacterController characterController;
    int credits = -1, raids = -1, extractions = -1;
    string balance, stats;

    void Start()
    {
        useGUILayout = false;
        traderAudio.Initialize(gameObject);
        raidMap.Sound = traderAudio;
        workbenchAudio.Initialize(gameObject, traderAudio);
        workbench.Sound = workbenchAudio;
        Cursor.lockState = CursorLockMode.Locked;
        characterController = player.GetComponent<CharacterController>();
        lastDry = player.transform.position;
    }

    void OnDestroy()
    {
        // Сцена выгружается с открытым окном (переход в вылазку закрывает его сам): статический флаг не должен остаться
        if (LoopGui.ModalOpen && player != null)
            LoopGui.SetModal(false, player);
    }

    void Update()
    {
        if (!LoopGui.ModalOpen)
            KeepOutOfDeepWater();
        near = null;
        float best = float.MaxValue;
        foreach (var station in stations)
        {
            float d = Vector3.Distance(Flat(station.transform.position), Flat(player.transform.position));
            if (d <= station.Reach && d < best)
            {
                best = d;
                near = station;
            }
        }

        var keyboard = Keyboard.current;
        if (open != null)
        {
            if (open.Kind == BaseStation.StationKind.Trader ? trader.Update() : stash.Update())
                Close();
            return;
        }
        // Открыто окно снаряжения или верстака: места базы не открываются. Окно верстака закрывается тем же E:
        // в кадре закрытия оно не должно открыться снова
        if (near != null && keyboard.eKey.wasPressedThisFrame && !SettingsMenu.IsOpen && !LoopGui.ModalOpen &&
            LoopGui.ClosedFrame != Time.frameCount)
        {
            if (near.Kind == BaseStation.StationKind.Workbench)
            {
                workbench.Open();
                return;
            }
            if (near.Kind == BaseStation.StationKind.Exit)
            {
                raidMap.Open();
                return;
            }
            open = near;
            if (open.Kind == BaseStation.StationKind.Trader)
            {
                trader ??= new TraderWindow(transform, workbench, traderAudio);
                trader.Open();
            }
            else
            {
                stash ??= new StashWindow(transform, workbench, traderAudio, player.GetComponent<WornGear>());
                stash.Open();
            }
            LoopGui.SetModal(true, player);
        }
    }

    void Close()
    {
        if (open.Kind == BaseStation.StationKind.Trader)
            trader.Close();
        open = null;
        LoopGui.SetModal(false, player);
    }

    static Vector3 Flat(Vector3 v) => new(v.x, 0f, v.z);

    // По мелководью у берега игрок ходит, а глубже или за краем карты его возвращает на сушу или пирс.
    // Проверка высоты выше зеркала воды не мешает ходить по деревянному настилу пирса над глубиной.
    void KeepOutOfDeepWater()
    {
        var layout = arena.Layout;
        if (layout == null || layout.seaLevel <= 0)
            return;

        var position = player.transform.position;
        var bounds = arena.WorldBounds;
        bool insideWorld = position.x >= bounds.min.x + 1f && position.x <= bounds.max.x - 1f &&
                           position.z >= bounds.min.z + 1f && position.z <= bounds.max.z - 1f;
        int seaTop = layout.seaLevel * arena.CellVoxels - layout.waterDropVoxels;
        float waterSurfaceY = arena.VoxelToWorld(new float3(0f, seaTop, 0f)).y;

        if (insideWorld && position.y > waterSurfaceY + 0.08f)
        {
            lastDry = position;
            return;
        }

        int depth = int.MaxValue;
        if (insideWorld)
        {
            var voxel = (int3)math.floor(arena.WorldToVoxel(position));
            var dims = arena.Dims;
            if (voxel.x >= 0 && voxel.z >= 0 && voxel.x < dims.x && voxel.z < dims.z)
            {
                depth = 0;
                for (int y = arena.SurfaceY(voxel.x, voxel.z); arena.GetBlock(new int3(voxel.x, y, voxel.z)) == VoxelBlocks.Water; y++)
                    depth++;
            }
        }

        if (depth == 0)
        {
            lastDry = position;
            return;
        }
        if (depth < MaxWadeVoxels)
            return;

        characterController.enabled = false;
        player.transform.position = lastDry;
        characterController.enabled = true;
        deepNoticeUntil = Time.time + 2.5f;
    }

    void OnGUI()
    {
        if (Event.current.type != EventType.Repaint || SettingsMenu.IsOpen || LoopGui.ModalOpen || ArenaLoadingScreen.IsShown)
            return;
        var p = Profile.Current;
        if (credits != p.credits || raids != p.raids || extractions != p.extractions)
        {
            credits = p.credits;
            raids = p.raids;
            extractions = p.extractions;
            balance = $"{credits:N0} кр.";
            stats = $"Вылазки  {raids}    /    Эвакуации  {extractions}";
        }

        float f = LoopGui.FontSize, x = f * 0.85f, y = 12 + f * 1.55f;
        LoopGui.Strip(new Rect(x, y, 15 * f, 4.65f * f), Accent);
        LoopGui.Caption(new Rect(x + f * 0.55f, y, 4.2f * f, 1.6f * f), "БАЗА", f, Accent);
        LoopGui.Caption(new Rect(x + f * 4, y, 10.4f * f, 1.6f * f), balance, f * 1.1f, Warning, TextAnchor.MiddleRight);
        LoopGui.Caption(new Rect(x + f * 0.55f, y + f * 1.5f, f * 14.25f, 1.35f * f), stats, 0.8f * f, Ink);
        LoopGui.Caption(new Rect(x + f * 0.55f, y + f * 2.91f, f * 14.25f, 1.4f * f), "[I]  Снаряжение     [Esc]  Пауза", 0.8f * f, Muted);
        if (near != null)
        {
            var prompt = new Rect(Screen.width * 0.5f - f * 7, Screen.height * 0.62f, f * 14, f * 2.4f);
            LoopGui.Strip(prompt, Accent);
            var key = new Rect(prompt.x + f * 0.55f, prompt.y + f * 0.4f, f * 1.7f, f * 1.6f);
            LoopGui.Fill(key, Accent);
            LoopGui.Caption(key, "E", f, Background, TextAnchor.MiddleCenter);
            LoopGui.Caption(new Rect(prompt.x + f * 2.7f, prompt.y, f * 11, prompt.height), near.Title, f, Ink);
        }
        if (Time.time < deepNoticeUntil)
        {
            var box = new Rect(Screen.width * 0.5f - f * 11, Screen.height * 0.72f, 22 * f, 2 * f);
            LoopGui.Strip(box, Warning);
            LoopGui.Caption(box, "Глубоко. Дальше нужна лодка.", f, Warning, TextAnchor.MiddleCenter);
        }
    }
}
