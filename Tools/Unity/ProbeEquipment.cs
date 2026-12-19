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
// Перед запуском: editor_play, editor_focus, set_autotick --enable true (AGENTS.md, «Проверка после правки кода»).
// Запускать с паузой в секунду-две между шагами: окно проявляется, камера персонажа доезжает.
// Запуск: unity command run_script --file Tools/Unity/ProbeEquipment.cs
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

    static void Compare(EquipmentScreen screen, GearKind kind, GearQuality quality)
    {
        var before = Profile.WornIn(Gear.Slot(kind));
        var saved = PlayerPrefs.GetString("Profile.v1");
        Call(screen, "InspectCard", Find(kind, quality));
        Debug.Assert(before == Profile.WornIn(Gear.Slot(kind)) && saved == PlayerPrefs.GetString("Profile.v1"),
            "Сравнение изменило комплект");
    }

    static void Equip(EquipmentScreen screen, GearKind kind, GearQuality quality, bool useButton = false)
    {
        var piece = Find(kind, quality);
        var button = (UnityEngine.UI.Button)typeof(EquipmentScreen).GetField("equipButton", Private).GetValue(screen);
        var undo = (UnityEngine.UI.Button)typeof(EquipmentScreen).GetField("undoButton", Private).GetValue(screen);
        if (useButton)
        {
            Call(screen, "InspectCard", piece);
            Debug.Assert(button.isActiveAndEnabled && button.IsInteractable(), "Кнопка «Надеть» недоступна");
            button.onClick.Invoke();
            Debug.Assert(!button.gameObject.activeInHierarchy, "После надевания кнопка «Надеть» осталась видна");
        }
        else
            Call(screen, "SelectCard", piece);
        Debug.Assert(Profile.WornIn(Gear.Slot(kind)) == piece, "Вещь не надета после одного клика");
        AssertSaved(piece, true);
        Call(screen, "SelectCard", piece);
        Debug.Assert(Profile.WornIn(Gear.Slot(kind)) == null, "Повторный клик не освободил слот");
        AssertSaved(piece, false);
        Debug.Assert(button.isActiveAndEnabled && !undo.gameObject.activeInHierarchy,
            "Для снятой вещи должна остаться только одна команда надевания");
        Debug.Assert(button.navigation.selectOnRight == null, "Фокус ведёт к скрытой кнопке");
        button.onClick.Invoke();
        Debug.Assert(Profile.WornIn(Gear.Slot(kind)) == piece, "Кнопка «Надеть» не вернула снятую вещь");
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
