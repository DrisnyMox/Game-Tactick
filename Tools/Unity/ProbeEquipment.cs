using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;

// Окно снаряжения в Play (сцена Base): каждый запуск снимает экран (что сделал прошлый шаг) в
// Temp/EquipmentShots/<номер>_<шаг>.png и через кадр делает следующий шаг. Шаги: открыть окно (в профиль
// добавляются зелёная туника, синие и оранжевые кеды, оранжевые колпак и перчатки Культа Солнца, надеваются зелёные штаны и фиолетовые перчатки
// базового набора), сравнить и надеть тунику, кеды, колпак, перчатки, карабин.
// Последний запуск снимает игрока в мире и возвращает профиль, каким он был
// до первого шага (ключ Profile.v1 копируется в PlayerPrefs и обратно).
// Перед запуском: editor.playmode start, editor focus, editor set_auto_tick --enabled true (AGENTS.md, «Проверка после правки кода»).
// Запускать с паузой в секунду-две между шагами: окно проявляется, камера персонажа доезжает.
// Запуск: unity command script run --file Tools/Unity/ProbeEquipment.cs
public static class ProbeEquipment
{
    const string Folder = "Temp/EquipmentShots";
    const string StepKey = "ProbeEquipment.step";
    const string Backup = "ProbeEquipment.backup";
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    static readonly string[] Steps = { "start", "open", "chest", "wear_tunic", "feet", "wear_boots", "head", "wear_head", "hands", "wear_hands", "weapon", "wear_weapon", "closed" };

    public static string Main()
    {
        Application.runInBackground = true;
        if (!Application.isPlaying)
            return "нужен Play mode (Base)";
        var screen = Object.FindAnyObjectByType<EquipmentScreen>();
        int step = SessionState.GetInt(StepKey, 0);
        Directory.CreateDirectory(Folder);
        ScreenCapture.CaptureScreenshot($"{Folder}/{step}_{Steps[step]}.png", 2);

        var worn = Object.FindAnyObjectByType<WornGear>();
        var shown = worn.GetComponentsInChildren<SkinnedMeshRenderer>().Skip(1).Select(r => r.name + (r.gameObject.layer == 7 ? "(Preview)" : ""));
        var weapon = worn.GetComponent<SurvivorShooter>().Weapon;
        var weaponShown = weapon.name + (weapon.GetComponentInChildren<MeshRenderer>().gameObject.layer == 7 ? "(Preview)" : "");
        string state = $"{step} {Steps[step]}: окно {LoopGui.ModalOpen}, надето в профиле [{string.Join(", ", Profile.Worn().Select(Gear.FullName))}], " +
                       $"на игроке [{string.Join(", ", shown)}], в руках {weaponShown}, частей в профиле {Profile.Current.gear.Count}";

        bool last = step == Steps.Length - 1;
        if (last)
            SessionState.EraseInt(StepKey);
        else
            SessionState.SetInt(StepKey, step + 1);
        // Снимок делается в конце кадра: шаг — после него, иначе в кадр попал бы уже следующий
        screen.StartCoroutine(Next(screen, worn, step + 1));
        return state + (last ? "; профиль возвращён" : "");
    }

    static IEnumerator Next(EquipmentScreen screen, WornGear worn, int step)
    {
        yield return null;
        yield return null;
        if (step == Steps.Length)
        {
            PlayerPrefs.SetString("Profile.v1", PlayerPrefs.GetString(Backup));
            PlayerPrefs.DeleteKey(Backup);
            PlayerPrefs.Save();
            typeof(Profile).GetField("data", BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, null);
            Gear.Dress(worn, Profile.Worn());
            yield break;
        }
        switch (Steps[step])
        {
            case "open":
                PlayerPrefs.SetString(Backup, PlayerPrefs.GetString("Profile.v1", ""));
                var gear = Profile.Current.gear;
                gear.Add(GearPiece.Create(GearKind.NomadChest, GearQuality.Green));
                gear.Add(GearPiece.Create(GearKind.SunShoes, GearQuality.Blue));
                gear.Add(GearPiece.Create(GearKind.SunShoes, GearQuality.Orange));
                gear.Add(GearPiece.Create(GearKind.SunHead, GearQuality.Orange));
                gear.Add(GearPiece.Create(GearKind.SunGloves, GearQuality.Orange));
                gear.Add(GearPiece.Create(GearKind.NomadCarbine, GearQuality.Blue));
                // Скрафченный базовый набор в цвете: ремни штанов и манжета перчаток красятся по маске
                var pants = GearPiece.Create(GearKind.ClothPantsRope, GearQuality.Green);
                var gloves = GearPiece.Create(GearKind.ClothGloves, GearQuality.Purple);
                gear.Add(pants);
                gear.Add(gloves);
                Profile.Wear(pants);
                Profile.Wear(gloves);
                Gear.Dress(worn, Profile.Worn());
                Call(screen, "Open");
                AssertFocus(screen, null);
                break;
            case "chest":
                Call(screen, "SelectSlot", GearSlot.Chest);
                Compare(screen, GearKind.NomadChest, GearQuality.Green);
                break;
            case "wear_tunic":
                Equip(screen, GearKind.NomadChest, GearQuality.Green, useButton: true);
                break;
            case "feet":
                Call(screen, "SelectSlot", GearSlot.Feet);
                Compare(screen, GearKind.SunShoes, GearQuality.Orange);
                break;
            case "wear_boots":
                Equip(screen, GearKind.SunShoes, GearQuality.Orange);
                break;
            case "head":
                Call(screen, "SelectSlot", GearSlot.Head);
                Compare(screen, GearKind.SunHead, GearQuality.Orange);
                break;
            case "hands":
                Call(screen, "SelectSlot", GearSlot.Hands);
                Compare(screen, GearKind.SunGloves, GearQuality.Orange);
                break;
            case "wear_hands":
                Equip(screen, GearKind.SunGloves, GearQuality.Orange);
                break;
            case "wear_head":
                Equip(screen, GearKind.SunHead, GearQuality.Orange);
                break;
            case "weapon":
                Call(screen, "SelectSlot", GearSlot.Weapon);
                Compare(screen, GearKind.NomadCarbine, GearQuality.Blue);
                break;
            case "wear_weapon":
                Equip(screen, GearKind.NomadCarbine, GearQuality.Blue);
                break;
            case "closed":
                Call(screen, "Close");
                break;
        }
    }

    static GearPiece Find(GearKind kind, GearQuality quality) =>
        // Тестовые вещи добавлены в конец. В профиле уже может быть надета такая же вещь.
        Profile.Current.gear.Last(piece => piece.kind == kind && piece.quality == quality);

    static void AssertFocus(EquipmentScreen screen, GearSlot? expected)
    {
        var preview = (OutfitPreview)typeof(EquipmentScreen).GetField("preview", Private).GetValue(screen);
        var actual = (GearSlot?)typeof(OutfitPreview).GetField("focus", Private).GetValue(preview);
        Debug.Assert(actual == expected && preview.IsFullBody == !expected.HasValue,
            $"Неверный план камеры. Ожидался {expected?.ToString() ?? "общий"}, получен {actual?.ToString() ?? "общий"}");
    }

    static void Compare(EquipmentScreen screen, GearKind kind, GearQuality quality)
    {
        AssertFocus(screen, Gear.Slot(kind));
        var before = Profile.WornIn(Gear.Slot(kind));
        var saved = PlayerPrefs.GetString("Profile.v1");
        Call(screen, "InspectCard", Find(kind, quality));
        T Field<T>(string name) => (T)typeof(EquipmentScreen).GetField(name, Private).GetValue(screen);
        var compare = Field<UnityEngine.UI.Button>("compareButton");
        Debug.Assert(compare.isActiveAndEnabled && compare.IsInteractable(), "Для выбранной вещи нет кнопки сравнения");
        Field<UnityEngine.UI.Button>("bonusButton").onClick.Invoke();
        Debug.Assert(!Field<RectTransform>("dialogPair").gameObject.activeInHierarchy,
            "Наведение изменило сводку надетого комплекта");
        Call(screen, "HideDialog");
        compare.onClick.Invoke();
        Debug.Assert(Field<RectTransform>("dialogPair").gameObject.activeInHierarchy,
            "Сравнение не показывает выбранную вещь и текущий слот");
        var choices = Field<GearCardView[]>("choiceCards").Where(v => v && v.gameObject.activeInHierarchy).ToArray();
        var first = choices[0];
        Debug.Assert(choices.All(v => !v.DetailsButton), "В меню сравнения не нужны вложенные кнопки карточек");
        first.Button.onClick.Invoke();
        var pointer = new UnityEngine.EventSystems.PointerEventData(UnityEngine.EventSystems.EventSystem.current);
        foreach (var card in choices)
            card.OnPointerEnter(pointer);
        Debug.Assert(Field<GearPiece>("comparisonChoice") == first.Piece, "Наведение подменило выбор в меню сравнения");
        if (choices.Length > 1)
        {
            choices[1].Button.onClick.Invoke();
            Debug.Assert(Field<GearPiece>("comparisonChoice") == choices[1].Piece, "В меню не выбрана вторая вещь");
        }
        Call(screen, "HideDialog");
        Debug.Assert(before == Profile.WornIn(Gear.Slot(kind)) && saved == PlayerPrefs.GetString("Profile.v1"),
            "Сравнение изменило комплект");
    }

    static void Equip(EquipmentScreen screen, GearKind kind, GearQuality quality, bool useButton = false)
    {
        var piece = Find(kind, quality);
        var button = (UnityEngine.UI.Button)typeof(EquipmentScreen).GetField("equipButton", Private).GetValue(screen);
        void Details()
        {
            var saved = PlayerPrefs.GetString("Profile.v1");
            var cards = screen.GetComponentsInChildren<GearCardView>().Where(v => v.DetailsButton).ToArray();
            var target = cards.FirstOrDefault(v => v.Piece == piece);
            if (target)
                target.DetailsButton.onClick.Invoke();
            else
                Call(screen, "ShowDetails", piece);
            foreach (var card in cards)
                Call(screen, "InspectCard", card.Piece);
            Debug.Assert(typeof(EquipmentScreen).GetField("detailChoice", Private).GetValue(screen) == piece,
                "Наведение подменило предмет в подробностях");
            Debug.Assert(saved == PlayerPrefs.GetString("Profile.v1"), "Просмотр изменил комплект");
        }
        if (useButton)
        {
            Details();
            Debug.Assert(button.isActiveAndEnabled && button.IsInteractable(), "Кнопка «Надеть» недоступна");
            button.onClick.Invoke();
            Debug.Assert(!button.gameObject.activeInHierarchy, "После надевания кнопка «Надеть» осталась видна");
        }
        else
            Call(screen, "SelectCard", piece);
        Debug.Assert(Profile.WornIn(Gear.Slot(kind)) == piece, "Вещь не надета после одного клика");
        AssertFocus(screen, Gear.Slot(kind));
        var slots = (GearSlotView[])typeof(EquipmentScreen).GetField("slots", Private).GetValue(screen);
        var view = slots[(int)Gear.Slot(kind)];
        var icon = (UnityEngine.UI.Image)typeof(GearSlotView).GetField("icon", Private).GetValue(view);
        var frame = (UnityEngine.UI.Image)typeof(GearSlotView).GetField("qualityBar", Private).GetValue(view);
        var emptyIcon = view.GetComponentsInChildren<UnityEngine.UI.RawImage>(true).Single();
        var sprite = icon.sprite;
        Debug.Assert(sprite != null && icon.enabled && frame.enabled && !emptyIcon.enabled,
            "Занятый слот должен показывать только вещь с рамкой качества");
        AssertSaved(piece, true);
        Call(screen, "SelectCard", piece);
        if (Gear.IsWeapon(kind))
        {
            Details();
            var remove = (UnityEngine.UI.Button)typeof(EquipmentScreen).GetField("takeOffButton", Private).GetValue(screen);
            Debug.Assert(!remove.gameObject.activeInHierarchy && !button.gameObject.activeInHierarchy,
                "Для оружия в руках не должно быть кнопок снятия или повторного выбора");
            Call(screen, "HideDialog");
            Debug.Assert(Profile.WornIn(GearSlot.Weapon) == piece && icon.enabled && !emptyIcon.enabled,
                "Повторный клик снял оружие");
            AssertSaved(piece, true);
            return;
        }
        Debug.Assert(Profile.WornIn(Gear.Slot(kind)) == null, "Повторный клик не освободил слот");
        Debug.Assert(icon.sprite == null && !icon.enabled && !frame.enabled && emptyIcon.isActiveAndEnabled
            && emptyIcon.texture != null && !emptyIcon.raycastTarget && view.Button.IsInteractable(),
            "Пустой слот должен показывать силуэт категории и принимать нажатия");
        AssertSaved(piece, false);
        Details();
        Debug.Assert(button.isActiveAndEnabled && button.IsInteractable(), "В подробностях нет кнопки надевания");
        Debug.Assert(button.navigation.selectOnRight == null, "Фокус ведёт к скрытой кнопке");
        button.onClick.Invoke();
        Debug.Assert(Profile.WornIn(Gear.Slot(kind)) == piece, "Кнопка «Надеть» не вернула снятую вещь");
        Debug.Assert(icon.enabled && icon.sprite == sprite && frame.enabled && !emptyIcon.enabled,
            "Иконка и рамка не вернулись после надевания");
        AssertSaved(piece, true);
    }

    static void AssertSaved(GearPiece piece, bool worn)
    {
        var saved = JsonUtility.FromJson<Profile.Data>(PlayerPrefs.GetString("Profile.v1"));
        Debug.Assert(saved.gear[Profile.Current.gear.IndexOf(piece)].worn == worn, "Изменение не записано в профиль");
    }

    static void Call(EquipmentScreen screen, string method, params object[] args) =>
        typeof(EquipmentScreen).GetMethod(method, Private).Invoke(screen, args);
}
