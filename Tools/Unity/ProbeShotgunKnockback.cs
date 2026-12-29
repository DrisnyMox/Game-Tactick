using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using StarterAssets;
using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

// Отброс дробью в вылазке: игрок стреляет настоящим выстрелом в стоящего рейдера с разных дистанций, проба пишет,
// сколько дробин попало, сбит ли он и на сколько метров отлетел. Два захода: рейдер переживает залп и рейдер с обычным
// здоровьем. В конце — лицо игрока в вылазке: стоит, сбит с ног, мёртв (мимика FaceIdle).
// Запуск из Play Mode сцены Base с закрытыми окнами, профиль изолирован. Отчёт и снимки — Temp/ShotgunKnockback.
//     unity command script run --file Tools/Unity/ProbeShotgunKnockback.cs
public static class ProbeShotgunKnockback
{
    const string Owner = "ProbeShotgunKnockback", Folder = "Temp/ShotgunKnockback/", Weapon = "PirateShotgun";
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    static readonly float[] Distances = { 0.7f, 1f, 1.4f, 2f, 4f, 5.5f, 7f, 8.5f, 10f };

    public static string Main()
    {
        if (!Application.isPlaying || !Object.FindAnyObjectByType<BaseHub>() || LoopGui.ModalOpen)
            throw new InvalidOperationException("Нужен Play Mode сцены Base с закрытыми окнами.");
        Application.runInBackground = true;
        Directory.CreateDirectory(Folder);
        File.Delete(Folder + "report.txt");
        File.WriteAllText(Folder + "log.txt", "");
        Profile.BeginProbe(Owner, JsonUtility.FromJson<Profile.Data>(JsonUtility.ToJson(Profile.Current)), _ => { });
        var runner = new GameObject(Owner).AddComponent<UnityEngine.EventSystems.EventTrigger>();
        Object.DontDestroyOnLoad(runner.gameObject);
        runner.StartCoroutine(Guard(Run()));
        return "проба отброса запущена";
    }

    static void Log(string line) => File.AppendAllText(Folder + "log.txt", line + "\n");

    static IEnumerator Guard(IEnumerator steps)
    {
        while (true)
        {
            try
            {
                if (!steps.MoveNext())
                    break;
            }
            catch (Exception e)
            {
                Log("FAIL " + e);
                break;
            }
            yield return steps.Current;
        }
        // Профиль остаётся изолированным до выхода из Play Mode: вылазка ещё может записать свой итог
        File.Copy(Folder + "log.txt", Folder + "report.txt");
    }

    static IEnumerator Run()
    {
        SceneManager.sceneLoaded += SetSeed;
        RaidDirector.Depart(ArenaShape.Island);
        yield return null;
        while (!(RaidDirector.Current && RaidDirector.Current.Populated && !ArenaLoadingScreen.IsShown))
            yield return null;
        SceneManager.sceneLoaded -= SetSeed;

        var bots = Object.FindObjectsByType<ShooterBot>();
        foreach (var bot in bots)
            bot.gameObject.SetActive(false);
        var shooter = Object.FindObjectsByType<SurvivorShooter>().First(s => !s.BotControlled);
        var player = shooter.GetComponent<CharacterHealth>();
        var controller = shooter.GetComponent<ThirdPersonController>();
        shooter.GetComponent<PlayerInput>().enabled = false;
        shooter.GetComponent<StarterAssetsInputs>().look = Vector2.zero;
        player.SetMaxHealth(1e6f);
        var (feet, forward) = OpenLine();
        player.Revive(feet, Quaternion.LookRotation(forward));
        shooter.SetWeapon(Weapon, Color.white);
        shooter.AimInput = true;
        yield return new WaitForSeconds(1f);

        var enemy = bots[0].GetComponent<CharacterHealth>();
        var hips = enemy.GetComponent<Animator>().GetBoneTransform(HumanBodyBones.Hips);
        foreach (float health in new[] { 5000f, 100f })
            foreach (float distance in Distances)
            {
                Ground(feet + forward * distance, out float level);
                enemy.Revive(new Vector3(feet.x, level + 0.05f, feet.z) + forward * distance, Quaternion.LookRotation(-forward));
                bots[0].enabled = false;
                enemy.SetMaxHealth(health);
                shooter.Refill();
                for (float until = Time.time + 0.5f; Time.time < until;)
                {
                    Aim(controller, enemy.Chest.position);
                    yield return null;
                }
                var before = hips.position;
                bool air = enemy.IsJumpingOrFlipping;
                typeof(SurvivorShooter).GetMethod("Shoot", Private).Invoke(shooter, null);
                float lost = health - enemy.Health;
                bool knocked = enemy.KnockedDown, dead = enemy.IsDead;
                yield return new WaitForSeconds(0.1f);
                float speed = hips.GetComponent<Rigidbody>().linearVelocity.magnitude;
                yield return new WaitForSeconds(1.5f);
                var flight = Vector3.ProjectOnPlane(hips.position - before, Vector3.up).magnitude;
                Log($"hp {health,4:0} | {distance,4:0.0} м | урон {lost,5:0.0} | {(dead ? "убит" : knocked ? "сбит" : "СТОИТ"),5} | {speed,4:0.0} м/с | отлетел {flight:0.0} м{(air ? " | был в воздухе" : "")}");
            }
        enemy.gameObject.SetActive(false);

        // Лицо в вылазке: главная камера встаёт перед ним
        shooter.AimInput = false;
        shooter.SetWeapon("ScrapRifle", Color.white);
        yield return new WaitForSeconds(1f);
        var camera = Camera.main;
        camera.GetComponent<CinemachineBrain>().enabled = false;
        var head = shooter.GetComponent<Animator>().GetBoneTransform(HumanBodyBones.Head);
        var eye = head.Find("Left Eye");
        for (int i = 0; i < 3; i++)
        {
            if (i == 1)
                typeof(CharacterHealth).GetMethod("KnockDown", Private).Invoke(player, null);
            if (i == 2)
            {
                player.SetMaxHealth(1f);
                typeof(CharacterHealth).GetMethod("TakeDamage", Private).Invoke(player, new object[] { 1e3f, feet, enemy, false });
            }
            for (float until = Time.time + 1.2f; Time.time < until;)
            {
                camera.transform.position = eye.position + head.forward * 0.55f;
                camera.transform.rotation = Quaternion.LookRotation(eye.position - camera.transform.position, head.up);
                yield return null;
            }
            yield return new WaitForEndOfFrame();
            var texture = ScreenCapture.CaptureScreenshotAsTexture();
            File.WriteAllBytes($"{Folder}face_{i}.png", texture.EncodeToPNG());
            Object.Destroy(texture);
        }
        Log("PASS");
    }

    static void SetSeed(Scene scene, LoadSceneMode mode) => Object.FindAnyObjectByType<VoxelArena>().Seed = 7;

    static void Aim(ThirdPersonController controller, Vector3 point)
    {
        var look = Quaternion.LookRotation(point - Camera.main.transform.position).eulerAngles;
        controller.SetCameraYaw(look.y);
        controller.AddCameraRotation(Mathf.DeltaAngle(0f, look.x), 0f);
    }

    // Ровная полоса 20 м без препятствий: дальность полёта не должна зависеть от рельефа
    static (Vector3 feet, Vector3 forward) OpenLine()
    {
        var center = GameObject.Find("PlayerSurvivor").transform.position;
        floor = center.y - 0.5f;
        var random = new System.Random(3);
        float bestRise = float.MaxValue;
        (Vector3, Vector3) best = default;
        for (int i = 0; i < 40000; i++)
        {
            var at = center + new Vector3((float)random.NextDouble() * 240f - 120f, 0f, (float)random.NextDouble() * 240f - 120f);
            var forward = Quaternion.Euler(0f, (float)random.NextDouble() * 360f, 0f) * Vector3.forward;
            if (!Ground(at, out float level) || Physics.CheckSphere(new Vector3(at.x, level + 1f, at.z), 0.6f, 1))
                continue;
            float rise = 0f;
            for (float d = -1f; d <= 19f && rise < bestRise; d += 1f)
                rise = Ground(at + forward * d, out float y) ? Mathf.Max(rise, Mathf.Abs(y - level)) : float.MaxValue;
            if (rise >= bestRise)
                continue;
            bestRise = rise;
            best = (new Vector3(at.x, level + 0.05f, at.z), forward);
        }
        Log($"полоса с перепадом {bestRise:0.00} м у {best.Item1}");
        return best;
    }

    static float floor;

    static bool Ground(Vector3 at, out float y)
    {
        // Не ниже места высадки: дно под водой тоже ровное, но в воде тело вязнет
        return Physics.Raycast(new Vector3(at.x, 120f, at.z), Vector3.down, out var hit, 240f, 1, QueryTriggerInteraction.Ignore)
            & (y = hit.point.y) > floor;
    }
}
