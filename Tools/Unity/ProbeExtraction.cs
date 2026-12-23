using System;
using System.IO;
using System.Linq;
using System.Text;
using StarterAssets;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

// Визуальная и функциональная проверка точек эвакуации в Play mode сцены Raid:
//  1. WaitReady: ждёт окончания генерации и заземления игрока;
//  2. Standby: снимает вид при подходе издалека (18 м) и обзорный вид сбоку-сверху;
//  3. ActiveHold (early / mid / late): ставит игрока в круг (со сдвигом от центра), проверяет дугу прогресса,
//     спиральный вихрь, персональное кольцо, гирокольца, маркеры и HUD-шкалу (ScreenCapture + обзорная камера);
//  4. Cancel: выводит игрока за радиус на 5.5 м, проверяет сброс отсчёта;
//  5. BotExtract: отправляет рейдера с добычей в Extraction 2, проверяет эвакуацию рейдера и вспышку ухода;
//  6. FullExtract: игрок выстаивает 10 с в зоне, проверяет Extracted, кульминацию и экран итога.
// Запуск в Play (после editor_play, editor_focus, set_autotick --enable true):
//     unity command run_script --file Tools/Unity/ProbeExtraction.cs --project-path "E:\LAB\W10\Game Tactick"
public static class ProbeExtraction
{
    const string ResultPath = "Temp/ProbeExtraction.txt";
    const string ShotDir = "Temp/ExtractionShots";
    const string RunningKey = "ProbeExtraction.running";
    const string ProgressKey = "ProbeExtraction.progress";
    const string ProfileBackupKey = "ProbeExtraction.profileBackup";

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
            return "проба эвакуации запущена";
        }
        return $"идёт: {SessionState.GetString(ProgressKey, "")}";
    }

    sealed class Runner
    {
        enum Phase { WaitReady, Standby, ActiveHold, CancelTest, BotExtract, FullExtract, ClimaxWait, Done }

        readonly CharacterHealth player;
        readonly SurvivorShooter shooter;
        readonly ThirdPersonController controller;
        readonly StarterAssetsInputs input;
        readonly StringBuilder log = new();

        Phase phase = Phase.WaitReady;
        float phaseStart;
        bool hasProfileBackup;
        Camera shotCam;

        ExtractionZone primaryZone;
        ExtractionZone botZone;
        bool tookStandby;
        bool standbyTeleportQueued;
        bool tookEarly;
        bool tookMid;
        bool tookLate;
        bool lateExitQueued;
        bool sawBotExtracted;
        bool sawPlayerExtracted;
        float climaxStart;
        bool tookClimax;
        bool tookSummary;

        ShooterBot testBot;
        bool botSubHooked;

        public Runner()
        {
            shooter = UnityEngine.Object.FindObjectsByType<SurvivorShooter>().Single(s => !s.BotControlled);
            player = shooter.GetComponent<CharacterHealth>();
            controller = shooter.GetComponent<ThirdPersonController>();
            input = shooter.GetComponent<StarterAssetsInputs>();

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
                        TickWaitReady(dt);
                        break;
                    case Phase.Standby:
                        TickStandby(dt);
                        break;
                    case Phase.ActiveHold:
                        TickActiveHold(dt);
                        break;
                    case Phase.CancelTest:
                        TickCancelTest(dt);
                        break;
                    case Phase.BotExtract:
                        TickBotExtract(dt);
                        break;
                    case Phase.FullExtract:
                        TickFullExtract(dt);
                        break;
                    case Phase.ClimaxWait:
                        TickClimaxWait(dt);
                        break;
                    case Phase.Done:
                        Finish();
                        break;
                }
            }
            catch (Exception ex)
            {
                Fail(ex.ToString());
            }
        }

        void TickWaitReady(float dt)
        {
            input.move = Vector2.zero;
            shooter.AimInput = false;
            shooter.FireInput = false;
            if (ArenaLoadingScreen.IsShown || RaidDirector.Current == null || ExtractionZone.All.Count == 0 || !controller.Grounded || dt < 0.8f)
                return;

            primaryZone = ExtractionZone.All[0];
            botZone = ExtractionZone.All.Count > 1 ? ExtractionZone.All[1] : primaryZone;
            log.AppendLine($"scene={SceneManager.GetActiveScene().name}, zones={ExtractionZone.All.Count}, primary={primaryZone.name} @ {primaryZone.transform.position:F2}");

            IsolatePlayerAndBots();

            // Ставим игрока на расстоянии ~16 м от маяка (или на земле со стороны суши) лицом к маяку
            var approach = FindSafeOffsetAround(primaryZone.transform.position, 15f, 1.5f);
            MovePlayer(approach, primaryZone.transform.position);

            // Если на карте есть ценный ящик с янтарным лучом — снимем его для проверки совместимости SpawnBeam
            var cache = UnityEngine.Object.FindAnyObjectByType<RaidCache>();
            if (cache != null)
            {
                ShootOverview("00_valuable_cache_beam.png", cache.transform.position + Vector3.up * 3f,
                    new Vector3(10f, 5.5f, -12f), 1280, 720, 48f);
                log.AppendLine($"cache beam captured @ {cache.transform.position:F2}");
            }

            phase = Phase.Standby;
            phaseStart = Time.time;
            SessionState.SetString(ProgressKey, "Standby");
        }

        void TickStandby(float dt)
        {
            if (!tookStandby && dt >= 0.55f)
            {
                tookStandby = true;
                CaptureGameScreen("01_standby_game.png");
                CaptureOverview("01_standby_approach.png", primaryZone.transform.position, new Vector3(0f, 3.8f, 0f), new Vector3(13f, 5.2f, -13f), 46f);
                CaptureOverview("02_standby_aerial.png", primaryZone.transform.position, new Vector3(0f, 1.6f, 0f), new Vector3(7.8f, 6.2f, -7.8f), 50f);
                log.AppendLine($"standby audio: {DescribeZoneAudio(primaryZone)}");
                standbyTeleportQueued = true;
                return;
            }
            if (standbyTeleportQueued)
            {
                standbyTeleportQueued = false;
                // Вход в круг (со сдвигом от центра, чтобы видеть и центральный маяк, и персональное кольцо)
                var insideSpot = primaryZone.transform.position + new Vector3(1.6f, 0.35f, -1.2f);
                MovePlayer(insideSpot, primaryZone.transform.position);

                phase = Phase.ActiveHold;
                phaseStart = Time.time;
                SessionState.SetString(ProgressKey, "ActiveHold");
            }
        }

        void TickActiveHold(float dt)
        {
            if (lateExitQueued)
            {
                lateExitQueued = false;
                var outside = primaryZone.transform.position + new Vector3(6.2f, 0.35f, 0f);
                MovePlayer(outside, primaryZone.transform.position);
                phase = Phase.CancelTest;
                phaseStart = Time.time;
                SessionState.SetString(ProgressKey, "CancelTest");
                return;
            }
            float held = primaryZone.HeldBy(player);
            if (!tookEarly && held >= 1.6f)
            {
                tookEarly = true;
                CaptureGameScreen("03_active_early_game.png");
                CaptureOverview("03_active_early_side.png", primaryZone.transform.position, new Vector3(0f, 1.5f, 0f), new Vector3(7.2f, 4.4f, -7.6f), 48f);
                log.AppendLine($"active early: held={held:F2}s audio={DescribeZoneAudio(primaryZone)}");
            }
            if (!tookMid && held >= 5.2f)
            {
                tookMid = true;
                CaptureGameScreen("04_active_mid_game.png");
                CaptureOverview("04_active_mid_overview.png", primaryZone.transform.position, new Vector3(0f, 1.6f, 0f), new Vector3(-7.4f, 4.8f, -6.8f), 48f);
                log.AppendLine($"active mid: held={held:F2}s audio={DescribeZoneAudio(primaryZone)}");
            }
            if (!tookLate && held >= 8.6f)
            {
                tookLate = true;
                CaptureGameScreen("05_active_late_game.png");
                CaptureOverview("05_active_late_overview.png", primaryZone.transform.position, new Vector3(0f, 1.7f, 0f), new Vector3(6.8f, 3.8f, 7.2f), 48f);
                log.AppendLine($"active late: held={held:F2}s audio={DescribeZoneAudio(primaryZone)}");
                lateExitQueued = true;
            }
        }

        void TickCancelTest(float dt)
        {
            if (dt < 0.45f)
                return;

            float held = primaryZone.HeldBy(player);
            if (held >= 0f)
                throw new InvalidOperationException($"Ожидался сброс удержания после выхода, но HeldBy={held}");
            CaptureOverview("06_interrupted_discharge.png", primaryZone.transform.position, new Vector3(0f, 1.6f, 0f), new Vector3(7.4f, 4.5f, -7.4f), 48f);
            log.AppendLine($"cancel ok: held reset to -1 after leaving radius; audio={DescribeZoneAudio(primaryZone)}");

            // Проверка эвакуации рейдера и его вспышки ухода
            StartBotExtractTest();
        }

        void StartBotExtractTest()
        {
            testBot = UnityEngine.Object.FindObjectsByType<ShooterBot>().FirstOrDefault(b => b.Raider && !b.GetComponent<CharacterHealth>().IsDead);
            if (testBot == null)
            {
                log.AppendLine("bot extract skipped: no active raider");
                StartPlayerFullExtract();
                return;
            }

            testBot.enabled = true;
            typeof(ShooterBot).GetProperty("GuardPosition",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.SetValue(testBot, null);
            var botBag = testBot.GetComponent<Backpack>();
            botBag.Add(ItemId.Scrap, 50);
            // Ставим игрока в 12 м смотреть на botZone, а бота — прямо внутрь botZone
            MovePlayer(FindSafeOffsetAround(botZone.transform.position, 11f, 0.5f), botZone.transform.position);
            var botCtrl = testBot.GetComponent<CharacterController>();
            botCtrl.enabled = false;
            testBot.transform.position = botZone.transform.position + Vector3.up * 0.35f;
            botCtrl.enabled = true;

            if (!botSubHooked)
            {
                ExtractionZone.Extracted += OnAnyExtracted;
                botSubHooked = true;
            }

            phase = Phase.BotExtract;
            phaseStart = Time.time;
            SessionState.SetString(ProgressKey, "BotExtract");
        }

        void OnAnyExtracted(ExtractionZone zone, CharacterHealth character)
        {
            if (character == player)
            {
                sawPlayerExtracted = true;
                return;
            }
            if (testBot != null && character.gameObject == testBot.gameObject)
            {
                sawBotExtracted = true;
                CaptureOverview("07_bot_extract_burst.png", botZone.transform.position, new Vector3(0f, 1.8f, 0f), new Vector3(7.2f, 4.0f, -7.2f), 50f);
                log.AppendLine($"bot extracted ok @ {zone.name}");
            }
        }

        void TickBotExtract(float dt)
        {
            // Удерживаем бота в центре зоны, чтобы не убежал
            if (testBot != null && !sawBotExtracted && testBot.gameObject.activeInHierarchy)
            {
                var p = testBot.transform.position;
                if (Flat(p - botZone.transform.position).sqrMagnitude > 4f)
                {
                    var botCtrl = testBot.GetComponent<CharacterController>();
                    botCtrl.enabled = false;
                    testBot.transform.position = botZone.transform.position + Vector3.up * 0.35f;
                    botCtrl.enabled = true;
                }
            }

            if (sawBotExtracted && dt >= 11.0f || dt >= 13.0f)
            {
                if (!sawBotExtracted)
                    log.AppendLine("bot extract warning: did not complete within 13s");
                StartPlayerFullExtract();
            }
        }

        void StartPlayerFullExtract()
        {
            if (!botSubHooked)
            {
                ExtractionZone.Extracted += OnAnyExtracted;
                botSubHooked = true;
            }
            MovePlayer(primaryZone.transform.position + new Vector3(1.1f, 0.35f, -0.9f), primaryZone.transform.position);
            phase = Phase.FullExtract;
            phaseStart = Time.time;
            SessionState.SetString(ProgressKey, "FullExtract");
        }

        void TickFullExtract(float dt)
        {
            if (sawPlayerExtracted || LoopGui.ModalOpen)
            {
                climaxStart = Time.time;
                phase = Phase.ClimaxWait;
                SessionState.SetString(ProgressKey, "ClimaxWait");
                return;
            }
            if (dt > 13.5f)
                throw new InvalidOperationException("Игрок не эвакуировался за 13.5 с");
        }

        void TickClimaxWait(float dt)
        {
            float since = Time.time - climaxStart;
            if (!tookClimax && since >= 0.14f)
            {
                tookClimax = true;
                CaptureOverview("08_climax_burst.png", primaryZone.transform.position, new Vector3(0f, 2.2f, 0f), new Vector3(8.5f, 4.2f, -8.5f), 52f);
                log.AppendLine($"player extracted ok: modal={LoopGui.ModalOpen}, extracted={Profile.LastRaid?.extracted}");
            }
            if (!tookSummary && since >= 0.45f)
            {
                tookSummary = true;
                CaptureGameScreen("09_summary_modal_game.png");
                phase = Phase.Done;
                SessionState.SetString(ProgressKey, "Done");
            }
        }

        void IsolatePlayerAndBots()
        {
            foreach (var c in CharacterHealth.All)
            {
                if (c == player)
                    continue;
                if (c.TryGetComponent<ShooterBot>(out var bot))
                {
                    bot.enabled = false;
                    c.GetComponent<Backpack>().Clear();
                }
            }
            // Поднимаем здоровье игрока, чтобы тест шёл спокойно
            player.SetMaxHealth(5000f);
        }

        Vector3 FindSafeOffsetAround(Vector3 center, float dist, float upLift)
        {
            for (int i = 0; i < 8; i++)
            {
                float a = i * Mathf.PI * 0.25f;
                var p = center + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * dist;
                if (Physics.Raycast(p + Vector3.up * 12f, Vector3.down, out var hit, 25f, 1, QueryTriggerInteraction.Ignore))
                    return hit.point + Vector3.up * upLift;
            }
            return center + new Vector3(0f, upLift, -dist);
        }

        void MovePlayer(Vector3 position, Vector3 lookAtTarget)
        {
            var look = Flat(lookAtTarget - position);
            if (look.sqrMagnitude < 1e-4f)
                look = Vector3.forward;
            float yaw = Quaternion.LookRotation(look).eulerAngles.y;

            controller.enabled = false;
            player.transform.SetPositionAndRotation(position, Quaternion.Euler(0f, yaw, 0f));
            controller.enabled = true;
            controller.SetCameraYaw(yaw);
        }

        static string DescribeZoneAudio(ExtractionZone zone)
        {
            var sources = zone.GetComponentsInChildren<AudioSource>(true);
            var sb = new StringBuilder();
            for (int i = 0; i < sources.Length; i++)
            {
                var s = sources[i];
                if (i > 0) sb.Append(" | ");
                string clipName = s.clip != null ? s.clip.name : "null";
                sb.Append($"{s.gameObject.name}[clip={clipName},play={s.isPlaying},vol={s.volume:F2},pitch={s.pitch:F2},loop={s.loop}]");
            }
            return sb.ToString();
        }

        static Vector3 Flat(Vector3 v) => new(v.x, 0f, v.z);

        void CaptureGameScreen(string filename)
        {
            string fullPath = Path.GetFullPath(Path.Combine(ShotDir, filename));
            ScreenCapture.CaptureScreenshot(fullPath);
        }

        void CaptureOverview(string filename, Vector3 anchor, Vector3 targetOffset, Vector3 camOffset, float fov) =>
            ShootOverview(filename, anchor + targetOffset, camOffset, 1280, 720, fov);

        void ShootOverview(string filename, Vector3 target, Vector3 offsetFromTarget, int width, int height, float fov)
        {
            if (shotCam == null)
            {
                var go = new GameObject("ProbeExtractionCamera");
                shotCam = go.AddComponent<Camera>();
                shotCam.enabled = false;
                shotCam.nearClipPlane = 0.05f;
                shotCam.farClipPlane = 500f;
            }
            shotCam.fieldOfView = fov;
            shotCam.transform.position = target + offsetFromTarget;
            shotCam.transform.LookAt(target);

            var rt = RenderTexture.GetTemporary(width, height, 24);
            var prevTarget = shotCam.targetTexture;
            shotCam.targetTexture = rt;
            shotCam.Render();
            var prevActive = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(width, height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            tex.Apply();
            File.WriteAllBytes(Path.Combine(ShotDir, filename), tex.EncodeToPNG());
            RenderTexture.active = prevActive;
            shotCam.targetTexture = prevTarget;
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
            if (botSubHooked)
            {
                ExtractionZone.Extracted -= OnAnyExtracted;
                botSubHooked = false;
            }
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
