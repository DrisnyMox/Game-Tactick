using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

// Снимки ствола в руках игрока в Play (сцена SurvivorPlayground): хват кистей, масштаб, дуло и эффекты выстрела
// проверяются глазами. Ствол — Weapon ниже, в синем цвете качества (видно, что красится). Три запуска подряд,
// с паузой в секунду-две между ними:
//  1. берёт ствол в руки и включает прицел (SurvivorShooter.AimInput);
//  2. в прицеле: кадр камеры игры, кисти вблизи (спереди, сзади, слева, справа, сверху, снизу), ствол с обоих боков;
//     включает огонь (FireInput);
//  3. очередь: кадр камеры игры и ствол справа (вспышка, гильза); выключает огонь и прицел.
// Снимки — в Temp/WeaponShots/<Weapon>_<шаг>_*.png. Перед запуском: editor.playmode start, editor focus,
// editor set_auto_tick --enabled true (AGENTS.md, «Проверка после правки кода»).
// Запуск: unity command script run --file Tools/Unity/ProbeWeaponShots.cs
public static class ProbeWeaponShots
{
    const GearKind Weapon = GearKind.SunLauncher;
    const string Folder = "Temp/WeaponShots";
    const string StepKey = "ProbeWeaponShots.step";
    const int Size = 640;

    public static string Main()
    {
        Application.runInBackground = true;
        if (!Application.isPlaying)
            return "нужен Play mode (SurvivorPlayground)";
        var shooter = Object.FindObjectsByType<SurvivorShooter>().Single(s => !s.BotControlled);
        var root = shooter.transform;
        int step = SessionState.GetInt(StepKey, 0);
        Directory.CreateDirectory(Folder);
        int count = 0;
        string prefix = $"{Weapon}_{step}";
        switch (step)
        {
            case 0:
                shooter.SetWeapon(Gear.Model(Weapon), Gear.QualityColor(GearQuality.Blue));
                shooter.AimInput = true;
                SessionState.SetInt(StepKey, 1);
                return $"{Weapon} в руках, магазин {shooter.MagazineSize}; прицел включён, запусти ещё раз через пару секунд";
            case 1:
                var bones = root.GetComponentsInChildren<Transform>(true).GroupBy(t => t.name).ToDictionary(g => g.Key, g => g.First());
                Shoot(Camera.main, prefix + "_game", ref count);
                foreach (var side in new[] { "Left", "Right" })
                {
                    var target = Vector3.Lerp(bones[side + "Hand"].position, bones[side + "MiddleProximal"].position, 0.5f);
                    foreach (var (name, dir) in Directions(root))
                        Shoot($"{prefix}_{side}_{name}", target, dir, 0.8f, 30f, ref count);
                }
                var middle = Vector3.Lerp(shooter.Weapon.Muzzle.position, bones["RightHand"].position, 0.5f);
                Shoot(prefix + "_weapon_right", middle, root.right, 1.6f, 30f, ref count);
                Shoot(prefix + "_weapon_left", middle, -root.right, 1.6f, 30f, ref count);
                shooter.FireInput = true;
                SessionState.SetInt(StepKey, 2);
                return $"{count} снимков в {Folder}; огонь включён, запусти ещё раз через секунду";
            default:
                var muzzle = shooter.Weapon.Muzzle.position;
                Shoot(Camera.main, prefix + "_game", ref count);
                Shoot(prefix + "_weapon_right", muzzle, root.right, 1.6f, 30f, ref count);
                shooter.FireInput = false;
                shooter.AimInput = false;
                SessionState.SetInt(StepKey, 0);
                return $"{count} снимков в {Folder}; патронов в магазине {shooter.Ammo}; огонь и прицел выключены";
        }
    }

    static (string, Vector3)[] Directions(Transform root) => new[]
    {
        ("front", root.forward), ("back", -root.forward), ("left", -root.right), ("right", root.right),
        ("top", Vector3.up + root.forward * 0.15f), ("bottom", -Vector3.up + root.forward * 0.15f),
    };

    static void Shoot(string name, Vector3 target, Vector3 from, float distance, float fov, ref int count)
    {
        var go = new GameObject("ProbeWeaponShotsCamera");
        var cam = go.AddComponent<Camera>();
        cam.transform.SetPositionAndRotation(target + from.normalized * distance,
            Quaternion.LookRotation(-from.normalized, Mathf.Abs(from.normalized.y) > 0.9f ? Vector3.forward : Vector3.up));
        cam.fieldOfView = fov;
        cam.nearClipPlane = 0.02f;
        Shoot(cam, name, ref count);
        Object.DestroyImmediate(go);
    }

    static void Shoot(Camera cam, string name, ref int count)
    {
        var rt = new RenderTexture(Size, Size, 24);
        var old = cam.targetTexture;
        cam.targetTexture = rt;
        cam.Render();
        RenderTexture.active = rt;
        var tex = new Texture2D(Size, Size, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, Size, Size), 0, 0);
        tex.Apply();
        File.WriteAllBytes(Path.Combine(Folder, name + ".png"), tex.EncodeToPNG());
        RenderTexture.active = null;
        cam.targetTexture = old;
        Object.DestroyImmediate(rt);
        Object.DestroyImmediate(tex);
        count++;
    }
}
