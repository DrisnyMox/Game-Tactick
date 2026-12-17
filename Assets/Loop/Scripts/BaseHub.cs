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
/// После вылазки сначала показывается её итог (Profile.LastRaid).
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

    BaseStation near;
    BaseStation open;
    Vector2 scroll;
    float resetArmedUntil = -1f;
    float deepNoticeUntil = float.NegativeInfinity;
    Vector3 lastDry;
    CharacterController characterController;
    GUIStyle title, text, button, small;

    void Start()
    {
        Cursor.lockState = CursorLockMode.Locked;
        characterController = player.GetComponent<CharacterController>();
        lastDry = player.transform.position;
        if (Profile.LastRaid != null)
            LoopGui.SetModal(true, player);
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
        if (Profile.LastRaid != null)
        {
            if (keyboard.enterKey.wasPressedThisFrame || keyboard.eKey.wasPressedThisFrame || keyboard.escapeKey.wasPressedThisFrame)
                CloseResult();
            return;
        }
        if (open != null)
        {
            if (keyboard.eKey.wasPressedThisFrame || keyboard.escapeKey.wasPressedThisFrame)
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
            scroll = Vector2.zero;
            LoopGui.SetModal(true, player);
        }
    }

    void Close()
    {
        open = null;
        LoopGui.SetModal(false, player);
    }

    void CloseResult()
    {
        Profile.LastRaid = null;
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

    // ---------- Окна ----------

    void OnGUI()
    {
        // OnGUI рисуется поверх Canvas. Под другими модальными окнами подсказки базы скрыты.
        var result = Profile.LastRaid;
        if (SettingsMenu.IsOpen || LoopGui.ModalOpen && open == null && result == null)
            return;
        int font = LoopGui.FontSize;
        MakeStyles(font);

        var profile = Profile.Current;
        // Ниже строки FpsCounter в левом верхнем углу
        LoopGui.Shadowed(new Rect(20, 20 + font * 1.6f, 600, font * 1.5f), $"Кредиты: {profile.credits}     Вылазок: {profile.raids}, эвакуаций: {profile.extractions}",
            LoopGui.Label(font, TextAnchor.UpperLeft), new Color(1f, 0.9f, 0.5f));

        if (result != null)
        {
            DrawResult(font, result);
            return;
        }
        if (open == null)
        {
            if (near != null)
                LoopGui.Shadowed(new Rect(0, Screen.height * 0.62f, Screen.width, font * 2), $"[E]  {near.Title}",
                    LoopGui.Label(Mathf.RoundToInt(font * 1.2f), TextAnchor.MiddleCenter), Color.white);
            if (Time.time < deepNoticeUntil)
                LoopGui.Shadowed(new Rect(0, Screen.height * 0.72f, Screen.width, font * 2),
                    "Глубоко: без лодки дальше не пройти",
                    LoopGui.Label(font, TextAnchor.MiddleCenter), new Color(0.75f, 0.94f, 0.95f));
            LoopGui.Shadowed(new Rect(20, 20 + font * 3.1f, 600, font * 1.5f), "[I]  Снаряжение",
                LoopGui.Label(font, TextAnchor.UpperLeft), new Color(0.6f, 0.92f, 0.9f));
            return;
        }

        float w = Mathf.Min(Screen.width - 40, font * 34), h = Mathf.Min(Screen.height - 80, font * 26);
        var rect = new Rect((Screen.width - w) * 0.5f, (Screen.height - h) * 0.5f, w, h);
        LoopGui.Panel(rect, 0.9f);
        GUILayout.BeginArea(new Rect(rect.x + font, rect.y + font * 0.6f, w - font * 2, h - font * 1.2f));
        GUILayout.Label(open.Title, title);
        scroll = GUILayout.BeginScrollView(scroll);
        switch (open.Kind)
        {
            case BaseStation.StationKind.Stash:
                DrawStash();
                break;
            case BaseStation.StationKind.Trader:
                DrawTrader();
                break;
        }
        GUILayout.EndScrollView();
        if (GUILayout.Button("Закрыть  [E]", button))
            Close();
        GUILayout.EndArea();
    }

    void MakeStyles(int font)
    {
        title ??= new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold };
        text ??= new GUIStyle(GUI.skin.label) { richText = true, wordWrap = true };
        button ??= new GUIStyle(GUI.skin.button);
        small ??= new GUIStyle(GUI.skin.button);
        title.fontSize = Mathf.RoundToInt(font * 1.4f);
        text.fontSize = font;
        button.fontSize = font;
        small.fontSize = Mathf.RoundToInt(font * 0.85f);
    }

    void DrawResult(int font, Profile.RaidResult result)
    {
        float w = Mathf.Min(Screen.width - 40, font * 26);
        string body = result.extracted
            ? $"Вынесено: {result.DescribeExtracted()}.\nПрипасы — в рюкзаке, материалы — на складе."
            : $"Персонаж уничтожен. Потеряно: {result.DescribeLost()}.";
        if (!result.extracted && !result.kept.IsEmpty)
            body += $"\nЗащищённый карман сохранил: {result.kept.Describe()}.";
        if (result.lostGear.Length > 0)
            body += $"\nСнаряжение потеряно: {string.Join(", ", result.lostGear)}. В пустые слоты надет базовый набор.";
        if (result.savedGear.Length > 0)
            body += $"\nСнаряжение сохранено: {string.Join(", ", result.savedGear)}.";
        if (result.unlocked.Length > 0)
            body += $"\n\n<color=#66b3ff>Открыты рецепты: {string.Join(", ", result.unlocked)}</color>";
        float h = Mathf.Max(font * 12, font * 6 + text.CalcHeight(new GUIContent(body), w - font * 2));
        var rect = new Rect((Screen.width - w) * 0.5f, (Screen.height - h) * 0.5f, w, h);
        LoopGui.Panel(rect, 0.9f);
        GUILayout.BeginArea(new Rect(rect.x + font, rect.y + font * 0.6f, w - font * 2, h - font * 1.2f));
        GUILayout.Label(result.extracted ? "Вы вернулись с вылазки" : "Вылазка провалена", title);
        GUILayout.Label(body, text);
        GUILayout.FlexibleSpace();
        if (GUILayout.Button("Дальше  [Enter]", button))
            CloseResult();
        GUILayout.EndArea();
    }

    void DrawStash()
    {
        var profile = Profile.Current;
        GUILayout.Label("В вылазку уходит всё, что в рюкзаке. Материалы в рюкзак не берутся: их добывают на вылазке.", text);
        GUILayout.Space(8);
        for (int i = 0; i < Items.Count; i++)
        {
            var id = (ItemId)i;
            int stored = profile.stash[id], carried = profile.carried[id];
            if (stored == 0 && carried == 0 || Items.IsBlueprint(id))
                continue;
            GUILayout.BeginHorizontal();
            GUILayout.Label($"{Items.Name(id)}:  склад {stored}" + (Items.IsGear(id) ? $",  рюкзак {carried}" : ""), text, GUILayout.ExpandWidth(true));
            if (Items.IsGear(id))
            {
                GUI.enabled = Profile.SupplyTransferCount(id, true) > 0;
                if (GUILayout.Button("В рюкзак", small, GUILayout.Width(text.fontSize * 7)))
                    Profile.MoveSupply(id, true);
                GUI.enabled = Profile.SupplyTransferCount(id, false) > 0;
                if (GUILayout.Button("На склад", small, GUILayout.Width(text.fontSize * 7)))
                    Profile.MoveSupply(id, false);
                GUI.enabled = true;
            }
            GUILayout.EndHorizontal();
        }

        GUILayout.Space(12);
        var opened = new System.Text.StringBuilder();
        foreach (var recipe in Recipe.All)
            if (recipe.blueprint != null && Profile.HasBlueprint(recipe.blueprint.Value))
                opened.Append(opened.Length > 0 ? ", " : "").Append(Items.Name(recipe.result));
        GUILayout.Label("Открытые чертежи: " + (opened.Length > 0 ? opened.ToString() : "нет"), text);

        GUILayout.Space(12);
        bool armed = Time.unscaledTime < resetArmedUntil;
        if (GUILayout.Button(armed ? "Точно стереть весь прогресс? Нажми ещё раз" : "Начать заново (стереть прогресс)", small))
        {
            if (armed)
            {
                Profile.Reset();
                resetArmedUntil = -1f;
            }
            else
                resetArmedUntil = Time.unscaledTime + 3f;
        }
    }

    void DrawTrader()
    {
        var profile = Profile.Current;
        GUILayout.Label("<b>Продать со склада</b>", text);
        bool any = false;
        for (int i = 0; i < Items.Count; i++)
        {
            var id = (ItemId)i;
            int stored = profile.stash[id], price = Items.SellPrice(id);
            if (stored == 0 || price == 0)
                continue;
            any = true;
            GUILayout.BeginHorizontal();
            GUILayout.Label($"{Items.Name(id)} {stored}  —  {price} кр. за штуку", text, GUILayout.ExpandWidth(true));
            if (GUILayout.Button("Продать 1", small, GUILayout.Width(text.fontSize * 7)))
                Sell(id, 1);
            if (GUILayout.Button($"Все за {stored * price}", small, GUILayout.Width(text.fontSize * 7)))
                Sell(id, stored);
            GUILayout.EndHorizontal();
        }
        if (!any)
            GUILayout.Label("На складе нечего продать.", text);

        GUILayout.Space(12);
        GUILayout.Label("<b>Купить на склад</b>", text);
        foreach (var (item, amount, price) in Trader.Offers)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label($"{Items.Name(item)} ×{amount}", text, GUILayout.ExpandWidth(true));
            GUI.enabled = profile.credits >= price;
            if (GUILayout.Button($"{price} кр.", small, GUILayout.Width(text.fontSize * 7)))
            {
                profile.credits -= price;
                profile.stash[item] += amount;
                Profile.Save();
            }
            GUI.enabled = true;
            GUILayout.EndHorizontal();
        }
    }

    static void Sell(ItemId id, int count)
    {
        var profile = Profile.Current;
        count = Mathf.Min(count, profile.stash[id]);
        profile.stash[id] -= count;
        profile.credits += count * Items.SellPrice(id);
        Profile.Save();
    }

}
