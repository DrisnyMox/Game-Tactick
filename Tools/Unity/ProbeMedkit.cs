using System;
using System.IO;
using System.Linq;
using System.Text;
using StarterAssets;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

// Комплексная проверка использования аптечки, реквизита, VFX, звука, UI и отмены в Play mode:
//  1. WaitReady: дожидается окончания генерации (Raid) и заземления игрока;
//  2. FullHeal: наносит урон, запускает TryUse(), снимает кадры на t=0.55с (открытие кейса + перевод ствола на спину),
//     t=1.28с (струя аэрозоля, свечение на груди, полоса канала на HUD, крупные планы обеих кистей и спины),
//     t=1.78с (кульминационный импульс: кольцо-волна, ленты, вспышка света, экранная вспышка +HP, списание 1 аптечки);
//     t=2.45с (оружие вернулось точно в кисти IK);
//  3. HeavyWeapon: ставит тяжёлую CoralSiegeGun и проверяет убирание на спину;
//  4. CombatCancel: запускает аптечку и на t=0.55с нажимает FireInput — лечение отменяется без траты аптечки, ствол стреляет;
//  5. BotHeal (в сценах с рейдерами): ранит рейдера ниже 50%, ждёт реакции, проверяет IsUsing + 3D VFX + восстановление HP.
// Запуск в Play (после editor_play, editor_focus, set_autotick --enable true):
//     unity command run_script --file Tools/Unity/ProbeMedkit.cs --project-path "E:\LAB\W10\Game Tactick"
public static class ProbeMedkit
{
    const string ResultPath = "Temp/ProbeMedkit.txt";
    const string ShotDir = "Temp/MedkitShots";
    const string RunningKey = "ProbeMedkit.running";
    const string ProgressKey = "ProbeMedkit.progress";
    const string ProfileBackupKey = "ProbeMedkit.profileBackup";

    public static string Main()
    {
        Application.runInBackground = true;
        if (!Application.isPlaying)
            return "нужен Play mode";
        if (!SessionState.GetBool(RunningKey, false))
        {
            if (File.Exists(ResultPath))
            {
                var result = File.ReadAllText(ResultPath);
                File.Delete(ResultPath);
                return result;
            }
            var runner = new Runner();
            SessionState.SetBool(RunningKey, true);
            EditorApplication.update += runner.Tick;
            return "проба аптечки запущена";
        }
        return $"идёт: {SessionState.GetString(ProgressKey, "")}";
    }

    sealed class Runner
    {
        enum Phase { WaitReady, FullHeal, WaitHeavyCooldown, HeavyHeal, HeavyWaitReset, CombatCancel, WaitBotHeal, Done }

        readonly string sceneTag;
        readonly CharacterHealth player;
        readonly SurvivorShooter shooter;
        readonly SurvivorMedkit medkit;
        readonly ThirdPersonController controller;
        readonly StarterAssetsInputs input;
        readonly Animator animator;
        readonly Backpack playerBackpack;
        readonly StringBuilder log = new();

        Phase phase = Phase.WaitReady;
        float phaseStart;
        bool hasProfileBackup;

        Camera shotCam;
        float hpBeforeHeal;
        int bagBeforeHeal;
        bool took055, took128, took178, took245;
        bool sawUseMedkitState, sawPropsActive, sawSprintWhileHealing;
        float rightReturnErr = -1f;
        float healSprintSpeed;
        float normalSprintSpeed;

        bool heavyShotTaken;
        bool cancelShotTriggered;
        int cancelBagBefore;
        int cancelAmmoBefore;

        CharacterHealth testBot;
        SurvivorMedkit botMedkit;
        bool botInjured;
        bool botSawUsing;
        float botUseStart;
        bool botShotTaken;
        float botHpBeforeHeal;

        public Runner()
        {
            sceneTag = SceneManager.GetActiveScene().name;
            shooter = UnityEngine.Object.FindObjectsByType<SurvivorShooter>().Single(s => !s.BotControlled);
            player = shooter.GetComponent<CharacterHealth>();
            medkit = shooter.GetComponent<SurvivorMedkit>();
            controller = shooter.GetComponent<ThirdPersonController>();
            input = shooter.GetComponent<StarterAssetsInputs>();
            animator = shooter.GetComponent<Animator>();
            playerBackpack = shooter.GetComponent<Backpack>();

            if (RaidDirector.Current != null)
            {
                PlayerPrefs.SetString(ProfileBackupKey, PlayerPrefs.GetString("Profile.v1", ""));
                hasProfileBackup = true;
            }

            Directory.CreateDirectory(ShotDir);
            phaseStart = Time.time;
            SessionState.SetString(ProgressKey, "WaitReady");
        }

        public void Tick()
        {
            try
            {
                float dt = Time.time - phaseStart;
                switch (phase)
                {
                    case Phase.WaitReady:
                        input.move = Vector2.zero;
                        shooter.AimInput = false;
                        shooter.FireInput = false;
                        if (ArenaLoadingScreen.IsShown || !controller.Grounded || dt < 0.6f)
                            return;

                        if (RaidDirector.Current != null)
                        {
                            playerBackpack.Add(ItemId.Medkit, 4);
                            medkit.Supply = playerBackpack;
                            IsolatePlayerFromBots();
                        }

                        StartFullHeal();
                        break;

                    case Phase.FullHeal:
                        TickFullHeal(dt);
                        break;

                    case Phase.WaitHeavyCooldown:
                        if (dt >= 2.0f && medkit.CanUse)
                            StartHeavyHeal();
                        break;

                    case Phase.HeavyHeal:
                        TickHeavyHeal(dt);
                        break;

                    case Phase.HeavyWaitReset:
                        if (dt > 0.25f)
                        {
                            shooter.SetWeapon("NomadCarbine", Color.white);
                            StartCombatCancel();
                        }
                        break;

                    case Phase.CombatCancel:
                        TickCombatCancel(dt);
                        break;

                    case Phase.WaitBotHeal:
                        TickBotHeal(dt);
                        break;
                }
            }
            catch (Exception ex)
            {
                Fail(ex.ToString());
            }
        }

        void IsolatePlayerFromBots()
        {
            // Отодвигаем вражеских рейдеров подальше на время портретной съёмки игрока, чтобы не сбивали кадр
            int moved = 0;
            foreach (var c in CharacterHealth.All)
            {
                if (c == player || c.IsDead)
                    continue;
                var d = Vector3.Distance(c.transform.position, player.transform.position);
                if (d < 65f)
                {
                    var cc = c.GetComponent<CharacterController>();
                    if (cc != null) cc.enabled = false;
                    c.transform.position += (c.transform.position - player.transform.position).normalized * 70f + Vector3.up * 0.5f;
                    if (cc != null) cc.enabled = true;
                    moved++;
                }
            }
            log.AppendLine($"Isolated {moved} nearby bots for clean player showcase");
        }

        void StartFullHeal()
        {
            phase = Phase.FullHeal;
            phaseStart = Time.time;
            SessionState.SetString(ProgressKey, "FullHeal");

            DamageCharacter(player, 55f);
            hpBeforeHeal = player.Health;
            bagBeforeHeal = medkit.Supply != null ? medkit.Supply.Contents[ItemId.Medkit] : -1;
            normalSprintSpeed = controller.SprintSpeed;

            // Лёгкий спринт в процессе лечения проверяет бег с аптечкой (слегка замедленный) и независимость ног
            input.move = new Vector2(0f, 1f);
            input.sprint = true;
            bool started = medkit.TryUse();
            if (!started)
                Fail($"TryUse вернул false при HP={player.Health:F1}/{player.MaxHealth:F1} Supply={(medkit.Supply == null ? "null" : medkit.Supply.Contents[ItemId.Medkit].ToString())}");
            log.AppendLine($"FullHeal start: hp={hpBeforeHeal:F1}/{player.MaxHealth:F1}, medkits={bagBeforeHeal}, started={started}");
        }

        void TickFullHeal(float dt)
        {
            int rifleLayer = animator.GetLayerIndex("Rifle");
            int torsoLayer = animator.GetLayerIndex("Rifle Torso");
            if (animator.GetCurrentAnimatorStateInfo(rifleLayer).IsName("UseMedkit") ||
                animator.GetCurrentAnimatorStateInfo(torsoLayer).IsName("UseMedkit"))
                sawUseMedkitState = true;

            var caseObj = FindChildRecursive(player.transform, "MedkitCase");
            var injObj = FindChildRecursive(player.transform, "MedkitInjector");
            if (caseObj != null && injObj != null && caseObj.gameObject.activeInHierarchy && injObj.gameObject.activeInHierarchy)
                sawPropsActive = true;

            if (!took055 && dt >= 0.55f)
            {
                took055 = true;
                sawSprintWhileHealing = controller.IsSprinting;
                healSprintSpeed = controller.SprintSpeed;
                CaptureCharacterAngles("f055");
            }
            if (!took128 && dt >= 1.28f)
            {
                took128 = true;
                input.move = Vector2.zero;
                input.sprint = false;
                CaptureCharacterAngles("f128", includeCloseups: true);
                ScreenCapture.CaptureScreenshot(Path.GetFullPath(Path.Combine(ShotDir, $"{sceneTag}_screen_f128_hud.png")));
            }
            if (!took178 && dt >= 1.79f)
            {
                took178 = true;
                float hpNow = player.Health;
                int bagNow = medkit.Supply != null ? medkit.Supply.Contents[ItemId.Medkit] : -1;
                log.AppendLine($"FullHeal climax@{dt:F2}s: doseApplied={medkit.DoseApplied}, hp={hpBeforeHeal:F1}->{hpNow:F1}, medkits={bagBeforeHeal}->{bagNow}, animOk={sawUseMedkitState}, propsActive={sawPropsActive}, sprintWhileHealing={sawSprintWhileHealing} ({healSprintSpeed:F2}/{normalSprintSpeed:F2} m/s)");
                CaptureCharacterAngles("f178");
                ScreenCapture.CaptureScreenshot(Path.GetFullPath(Path.Combine(ShotDir, $"{sceneTag}_screen_f178_climax.png")));
            }
            if (!took245 && dt >= 2.45f)
            {
                took245 = true;
                var rightHand = animator.GetBoneTransform(HumanBodyBones.RightHand);
                rightReturnErr = Vector3.Distance(rightHand.position, shooter.Weapon.RightHandGrip.position);
                log.AppendLine($"FullHeal end@{dt:F2}s: isUsing={medkit.IsUsing}, holster={medkit.HolsterBlend:F3}, arm={medkit.ArmBlend:F3}, rightGripErr={rightReturnErr:F3}m");
                CaptureCameraShot(Camera.main, $"{sceneTag}_f245_returned.png", 1280, 720);
                shooter.SetWeapon("CoralSiegeGun", Color.white);
                DamageCharacter(player, 40f);
                phase = Phase.WaitHeavyCooldown;
                phaseStart = Time.time;
                SessionState.SetString(ProgressKey, "WaitHeavyCooldown");
            }
        }

        void StartHeavyHeal()
        {
            phase = Phase.HeavyHeal;
            phaseStart = Time.time;
            SessionState.SetString(ProgressKey, "HeavyHeal");
            heavyShotTaken = false;
            bool started = medkit.TryUse();
            log.AppendLine($"HeavyHeal (CoralSiegeGun): started={started}");
        }

        void TickHeavyHeal(float dt)
        {
            if (!heavyShotTaken && dt >= 1.05f)
            {
                heavyShotTaken = true;
                var chest = animator.GetBoneTransform(HumanBodyBones.Chest).position;
                ShootOffset($"{sceneTag}_heavy_back.png", chest, -player.transform.forward * 1.45f + player.transform.right * 0.45f + Vector3.up * 0.35f, 1024, 38f);
                ShootOffset($"{sceneTag}_heavy_front.png", chest, player.transform.forward * 1.35f - player.transform.right * 0.3f + Vector3.up * 0.25f, 1024, 38f);
                medkit.Cancel(playSound: false);
                phase = Phase.HeavyWaitReset;
                phaseStart = Time.time;
            }
        }

        void StartCombatCancel()
        {
            phase = Phase.CombatCancel;
            phaseStart = Time.time;
            SessionState.SetString(ProgressKey, "CombatCancel");
            cancelShotTriggered = false;
            DamageCharacter(player, 45f);
            cancelBagBefore = medkit.Supply != null ? medkit.Supply.Contents[ItemId.Medkit] : -1;
            cancelAmmoBefore = shooter.Ammo;
            bool ok = medkit.TryUse();
            if (!ok)
                Fail("CombatCancel TryUse вернул false");
        }

        void TickCombatCancel(float dt)
        {
            if (!cancelShotTriggered && dt >= 0.55f)
            {
                cancelShotTriggered = true;
                shooter.AimInput = true;
                shooter.FireInput = true;
            }
            if (cancelShotTriggered && dt >= 1.15f)
            {
                shooter.FireInput = false;
                shooter.AimInput = false;
                int bagAfter = medkit.Supply != null ? medkit.Supply.Contents[ItemId.Medkit] : -1;
                int ammoAfter = shooter.Ammo;
                log.AppendLine($"CombatCancel: isUsing={medkit.IsUsing}, doseApplied={medkit.DoseApplied}, medkits={cancelBagBefore}->{bagAfter} (preserved={cancelBagBefore == bagAfter}), ammo={cancelAmmoBefore}->{ammoAfter}");
                StartBotHealPhase();
            }
        }

        void StartBotHealPhase()
        {
            // Ищем живого бота с рюкзаком и SurvivorMedkit (на вылазке — рейдеры; в SampleScene — ближайший враг/союзник)
            testBot = CharacterHealth.All.FirstOrDefault(c => c != player && !c.IsDead && c.GetComponent<ShooterBot>() != null && c.GetComponent<SurvivorMedkit>() != null);
            if (testBot == null)
            {
                log.AppendLine("BotHeal: skipped (no active bot with SurvivorMedkit in this scene)");
                Finish();
                return;
            }
            phase = Phase.WaitBotHeal;
            phaseStart = Time.time;
            SessionState.SetString(ProgressKey, "WaitBotHeal");
            botMedkit = testBot.GetComponent<SurvivorMedkit>();
            var botBag = testBot.GetComponent<Backpack>();
            if (botBag != null && botBag.Contents[ItemId.Medkit] <= 0)
                botBag.Add(ItemId.Medkit, 2);
            if (botBag != null)
                botMedkit.Supply = botBag;
            botInjured = false;
            botSawUsing = false;
            botShotTaken = false;
        }

        void TickBotHeal(float dt)
        {
            if (!botInjured && dt >= 0.1f)
            {
                botInjured = true;
                float damage = testBot.Health - testBot.MaxHealth * 0.35f;
                if (damage > 5f)
                    DamageCharacter(testBot, damage);
                botHpBeforeHeal = testBot.Health;
            }
            if (!botSawUsing && botMedkit.IsUsing)
            {
                botSawUsing = true;
                botUseStart = Time.time;
            }

            if (botSawUsing && !botShotTaken && Time.time - botUseStart >= 1.15f)
            {
                var chest = testBot.Chest.position;
                botShotTaken = true;
                ShootOffset($"{sceneTag}_bot_heal_front.png", chest, testBot.transform.forward * 1.45f + testBot.transform.right * 0.35f + Vector3.up * 0.25f, 1024, 38f);
                ShootOffset($"{sceneTag}_bot_heal_back.png", chest, -testBot.transform.forward * 1.45f - testBot.transform.right * 0.35f + Vector3.up * 0.28f, 1024, 38f);
            }

            if (botSawUsing && !botMedkit.IsUsing && testBot.Health > botHpBeforeHeal)
            {
                log.AppendLine($"BotHeal ({testBot.name}): botHp={botHpBeforeHeal:F1}->{testBot.Health:F1}, medkitActiveObserved={botSawUsing}");
                Finish();
                return;
            }

            if (dt > 8.0f)
            {
                log.AppendLine($"BotHeal timeout: isUsing={botMedkit.IsUsing}, sawUsing={botSawUsing}, hp={botHpBeforeHeal:F1}->{testBot.Health:F1}, lastHitAge={Time.time - testBot.LastHitTime:F2}s");
                Finish();
            }
        }

        void CaptureCharacterAngles(string tag, bool includeCloseups = false)
        {
            var chest = animator.GetBoneTransform(HumanBodyBones.Chest).position;
            CaptureCameraShot(Camera.main, $"{sceneTag}_{tag}_game.png", 1280, 720);
            ShootOffset($"{sceneTag}_{tag}_front.png", chest + Vector3.up * 0.05f, player.transform.forward * 1.38f + Vector3.up * 0.16f - player.transform.right * 0.18f, 1024, 38f);
            ShootOffset($"{sceneTag}_{tag}_back.png", chest + Vector3.up * 0.05f, -player.transform.forward * 1.38f + Vector3.up * 0.28f + player.transform.right * 0.24f, 1024, 38f);

            if (!includeCloseups)
                return;

            var rh = animator.GetBoneTransform(HumanBodyBones.RightHand).position;
            var lh = animator.GetBoneTransform(HumanBodyBones.LeftHand).position;
            ShootOffset($"{sceneTag}_{tag}_closeup_right.png", Vector3.Lerp(rh, chest, 0.45f), player.transform.forward * 0.56f + player.transform.right * 0.34f + Vector3.up * 0.12f, 1024, 32f);
            ShootOffset($"{sceneTag}_{tag}_closeup_left.png", lh, player.transform.forward * 0.45f - player.transform.right * 0.42f + Vector3.up * 0.22f, 1024, 34f);
        }

        void DamageCharacter(CharacterHealth target, float amount)
        {
            var attacker = CharacterHealth.All.FirstOrDefault(c => c.Team != target.Team) ?? target;
            var rayFrom = target.Chest.position + target.transform.forward * 1.5f;
            if (attacker.Team == target.Team)
            {
                typeof(CharacterHealth).GetMethod("TakeDamage", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    ?.Invoke(target, new object[] { amount, rayFrom, target, false });
                return;
            }
            var bodyHit = FindBodyHit(target, rayFrom);
            target.OnShot(bodyHit, (target.Chest.position - rayFrom).normalized, amount, attacker);
        }

        static RaycastHit FindBodyHit(CharacterHealth target, Vector3 from)
        {
            foreach (var hit in Physics.RaycastAll(from, target.Chest.position - from, 3f, ~0, QueryTriggerInteraction.Ignore))
                if (hit.collider.GetComponentInParent<CharacterHealth>() == target)
                    return hit;
            return default;
        }

        static Transform FindChildRecursive(Transform root, string targetName)
        {
            for (int i = 0; i < root.childCount; i++)
            {
                var c = root.GetChild(i);
                if (c.name == targetName) return c;
                var nested = FindChildRecursive(c, targetName);
                if (nested != null) return nested;
            }
            return null;
        }

        void ShootOffset(string filename, Vector3 target, Vector3 offsetFromTarget, int size, float fov)
        {
            if (shotCam == null)
            {
                var go = new GameObject("ProbeMedkitCamera");
                shotCam = go.AddComponent<Camera>();
                shotCam.enabled = false;
                shotCam.nearClipPlane = 0.02f;
            }
            shotCam.fieldOfView = fov;
            shotCam.transform.position = target + offsetFromTarget;
            shotCam.transform.LookAt(target);
            CaptureCameraShot(shotCam, filename, size, size);
        }

        void CaptureCameraShot(Camera cam, string filename, int width, int height)
        {
            var rt = RenderTexture.GetTemporary(width, height, 24);
            var prevTarget = cam.targetTexture;
            cam.targetTexture = rt;
            cam.Render();
            var prevActive = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(width, height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            tex.Apply();
            File.WriteAllBytes(Path.Combine(ShotDir, filename), tex.EncodeToPNG());
            RenderTexture.active = prevActive;
            cam.targetTexture = prevTarget;
            RenderTexture.ReleaseTemporary(rt);
            UnityEngine.Object.Destroy(tex);
        }

        void Finish()
        {
            Cleanup();
            File.WriteAllText(ResultPath, log.ToString());
            SessionState.SetBool(RunningKey, false);
            EditorApplication.update -= Tick;
        }

        void Fail(string reason)
        {
            log.AppendLine("FAIL: " + reason);
            Finish();
        }

        void Cleanup()
        {
            input.move = Vector2.zero;
            input.sprint = false;
            shooter.AimInput = false;
            shooter.FireInput = false;
            if (shotCam != null)
                UnityEngine.Object.Destroy(shotCam.gameObject);
            if (hasProfileBackup)
            {
                PlayerPrefs.SetString("Profile.v1", PlayerPrefs.GetString(ProfileBackupKey));
                PlayerPrefs.DeleteKey(ProfileBackupKey);
                PlayerPrefs.Save();
                typeof(Profile).GetField("data", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)?.SetValue(null, null);
                hasProfileBackup = false;
            }
        }
    }
}
