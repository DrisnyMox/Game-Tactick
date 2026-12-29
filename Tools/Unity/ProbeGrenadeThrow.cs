using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using StarterAssets;
using Unity.Cinemachine;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

// Комплексная проверка гранат в Play Mode (SampleScene):
//  1. Компиляция шейдера Game Tactick/Grenade VFX без ошибок;
//  2. Игрок (удержание G -> выход в GrenadeHold с дугой прицела и кольцом -> силовой бросок и откат к винтовке):
//     проверяет чеку в левой руке, убирание винтовки за спину, позы рук/реквизита, выпуск гранаты из кисти,
//     полётный шлейф/искры/маячок, все слои взрыва, тряску камеры Cinemachine и возврат хватов винтовки IK;
//  3. Игрок (короткий tap G глядя высоко вверх): переход Prepare -> сразу GrenadeThrowLob без Holding и без паузы;
//  4. Бот PlayerSurvivor (ShooterBot / ThrowAt): корректная Humanoid-анимация и выпуск гранаты из кисти на базовой модели;
//  5. Гранатомёт SunLauncherShell: полёт без ошибок при отключённых узлах ручной гранаты и компактный взрыв при ударе.
// Запуск в Play Mode (после editor.playmode start, editor focus, editor set_auto_tick --enabled true):
//     unity command script run --file Tools/Unity/ProbeGrenadeThrow.cs
public static class ProbeGrenadeThrow
{
    const string ResultPath = "Temp/ProbeGrenadeThrow.txt";
    const string ShotDir = "Temp/GrenadeShots";
    const string RunningKey = "ProbeGrenadeThrow.running";
    const string ProgressKey = "ProbeGrenadeThrow.progress";
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    public static string Main()
    {
        Application.runInBackground = true;
        if (!Application.isPlaying)
            return "нужен Play mode";

        if (!SessionState.GetBool(RunningKey, false))
        {
            if (File.Exists(ResultPath))
            {
                var result = File.ReadAllText(ResultPath, Encoding.UTF8);
                File.Delete(ResultPath);
                return result;
            }
            var runner = new Runner();
            SessionState.SetBool(RunningKey, true);
            EditorApplication.update += runner.Tick;
            return "проба броска и FX гранаты запущена";
        }
        return $"идёт: {SessionState.GetString(ProgressKey, "")}";
    }

    sealed class Runner
    {
        enum Phase
        {
            Settle,
            PlayerHoldPrepare,
            PlayerHoldAim,
            PlayerHoldRelease,
            PlayerHoldFollow,
            PlayerBlastTrack,
            PlayerReturnWait,
            PlayerTapLobPrepare,
            PlayerTapLobRelease,
            PlayerTapLobReturn,
            BotThrowPrepare,
            BotThrowRelease,
            BotReturnWait,
            SunLauncherFire,
            SunLauncherBlast,
            Done
        }

        static readonly FieldInfo HoldInputField = typeof(GrenadeThrower).GetField("holdInput", Private);
        static readonly FieldInfo PropRootField = typeof(GrenadeThrower).GetField("propRoot", Private);
        static readonly FieldInfo PinRingField = typeof(GrenadeThrower).GetField("pinRing", Private);
        static readonly FieldInfo AimArcField = typeof(GrenadeThrower).GetField("aimArcLine", Private);
        static readonly FieldInfo AimRingRendererField = typeof(GrenadeThrower).GetField("aimRingRenderer", Private);
        static readonly FieldInfo UseLobField = typeof(GrenadeThrower).GetField("useLob", Private);
        static readonly FieldInfo ReleasedField = typeof(GrenadeThrower).GetField("released", Private);
        static readonly FieldInfo PinPulledField = typeof(GrenadeThrower).GetField("pinPulled", Private);
        static readonly FieldInfo ExplodedAtField = typeof(Grenade).GetField("explodedAt", Private);

        readonly SurvivorShooter shooter;
        readonly GrenadeThrower thrower;
        readonly CharacterHealth health;
        readonly ThirdPersonController controller;
        readonly StarterAssetsInputs input;
        readonly Animator animator;
        readonly Transform root;
        readonly CinemachineBasicMultiChannelPerlin perlin;
        readonly CinemachineThirdPersonFollow followCam;
        readonly float baseCamDist;
        readonly Vector3 baseShoulderOffset;
        readonly float baseCamSide;
        readonly float baselinePerlinAmp;
        readonly int rifleLayer;
        readonly int rifleTorsoLayer;
        readonly StringBuilder log = new();

        readonly List<ShooterBot> disabledBots = new();
        readonly HashSet<Grenade> seenGrenades = new();
        float openYaw;

        Phase phase = Phase.Settle;
        float phaseStart;
        bool pinShotTaken;
        bool holdShotsTaken;
        bool aimRingGroundShotTaken;
        bool releaseShotTaken;
        bool followShotTaken;
        bool sawHoldDuringTap;

        Grenade trackedGrenade;
        bool flightShotTaken;
        bool blastFound;
        float blastFoundTime;
        Vector3 blastPos;
        bool blastFlashTaken;
        bool blastFireTaken;
        bool blastSmokeTaken;
        float peakPerlinDuringBlast;

        float maxTapAimCamBlend;
        float maxTapCamDistDelta;
        float maxTapShoulderDelta;
        float maxTapCamSideDelta;
        bool lobShotTaken;

        ShooterBot bot;
        GrenadeThrower botThrower;
        Animator botAnimator;
        bool botPinShotTaken;
        Grenade botGrenade;
        bool botExploded;

        Grenade shellGrenade;
        bool shellBlastFound;
        float shellBlastTime;
        Vector3 shellBlastPos;
        bool shellShotTaken;

        Camera shotCam;

        public Runner()
        {
            if (Directory.Exists(ShotDir))
            {
                foreach (var old in Directory.GetFiles(ShotDir, "*.png"))
                    File.Delete(old);
            }
            else
            {
                Directory.CreateDirectory(ShotDir);
            }

            shooter = UnityEngine.Object.FindObjectsByType<SurvivorShooter>()
                .Single(s => !s.BotControlled);
            thrower = shooter.GetComponent<GrenadeThrower>();
            health = shooter.GetComponent<CharacterHealth>();
            controller = shooter.GetComponent<ThirdPersonController>();
            input = shooter.GetComponent<StarterAssetsInputs>();
            animator = shooter.GetComponent<Animator>();
            root = shooter.transform;
            rifleLayer = animator.GetLayerIndex("Rifle");
            rifleTorsoLayer = animator.GetLayerIndex("Rifle Torso");

            perlin = UnityEngine.Object.FindAnyObjectByType<CinemachineBasicMultiChannelPerlin>();
            followCam = UnityEngine.Object.FindAnyObjectByType<CinemachineThirdPersonFollow>();
            baselinePerlinAmp = perlin != null ? perlin.AmplitudeGain : 0f;
            baseCamDist = followCam != null ? followCam.CameraDistance : 0f;
            baseShoulderOffset = followCam != null ? followCam.ShoulderOffset : Vector3.zero;
            baseCamSide = followCam != null ? followCam.CameraSide : 0f;

            // Отключаем ботов и чистим возможные старые гранаты
            foreach (var b in UnityEngine.Object.FindObjectsByType<ShooterBot>())
            {
                if (b.enabled)
                {
                    b.enabled = false;
                    disabledBots.Add(b);
                }
            }
            foreach (var g in UnityEngine.Object.FindObjectsByType<Grenade>())
                UnityEngine.Object.Destroy(g.gameObject);

            // Проверка шейдера
            var vfxShader = Shader.Find("Game Tactick/Grenade VFX");
            bool shaderOk = vfxShader != null && !ShaderUtil.ShaderHasError(vfxShader);
            log.AppendLine($"Scene={SceneManager.GetActiveScene().name}, VfxShader={(vfxShader != null ? "FOUND" : "MISSING")}, HasError={(vfxShader != null && ShaderUtil.ShaderHasError(vfxShader))}");
            if (!shaderOk)
                log.AppendLine("FAIL: GrenadeVfx shader missing or has compile error");

            phaseStart = Time.time;
            SessionState.SetString(ProgressKey, "Settle");
        }

        public void Tick()
        {
            try
            {
                float dt = Time.time - phaseStart;
                switch (phase)
                {
                    case Phase.Settle:
                        input.move = Vector2.zero;
                        shooter.AimInput = false;
                        shooter.FireInput = false;
                        if (dt >= 0.45f && controller.Grounded)
                        {
                            // Ищем направление с длинным открытым прострелом (>= 16м) уже после спавна игрока на арене
                            openYaw = FindOpenYaw(root.position);
                            log.AppendLine($"OpenYaw={openYaw:0.0}deg, PlayerPos={root.position:F2}, BaselinePerlinAmp={baselinePerlinAmp:0.000}");
                            AimPlayerCamera(openYaw, 4f);
                            StartHoldTest();
                        }
                        break;

                    case Phase.PlayerHoldPrepare:
                        AimPlayerCamera(openYaw, 4f);
                        if (!pinShotTaken && dt >= 0.145f)
                        {
                            pinShotTaken = true;
                            var pinRing = (Transform)PinRingField.GetValue(thrower);
                            var propRoot = (Transform)PropRootField.GetValue(thrower);
                            var lHand = animator.GetBoneTransform(HumanBodyBones.LeftHand);
                            var rHand = animator.GetBoneTransform(HumanBodyBones.RightHand);
                            float pinToLeft = pinRing != null ? Vector3.Distance(pinRing.position, lHand.position) : -1f;
                            float propToRight = propRoot != null ? Vector3.Distance(propRoot.position, rHand.position) : -1f;
                            bool pinPulled = (bool)PinPulledField.GetValue(thrower);
                            string st = LayerStateName(animator, rifleLayer);
                            log.AppendLine($"PinPull@{dt:0.000}s: st={st}, pinPulled={pinPulled}, pinParent={(pinRing != null && pinRing.parent != null ? pinRing.parent.name : "null")}, pinToLeft={pinToLeft:0.000}m, propToRight={propToRight:0.000}m, holster={thrower.HolsterBlend:0.00}, arm={thrower.ArmBlend:0.00}");
                            CaptureCharacterShot(root, animator, 1.45f, 0.35f, 0.14f, HumanBodyBones.Chest, "01_player_pin_pull.png", 900, 900);
                        }
                        if (thrower.IsHolding)
                        {
                            StartPhase(Phase.PlayerHoldAim);
                        }
                        else if (dt > 1.2f)
                            Fail("PlayerHoldPrepare did not reach Holding");
                        break;

                    case Phase.PlayerHoldAim:
                        if (!holdShotsTaken && dt < 0.35f)
                            AimPlayerCamera(openYaw, 4f);
                        if (!holdShotsTaken && dt >= 0.32f)
                        {
                            AimPlayerCamera(openYaw, 4f);
                            holdShotsTaken = true;
                            var arc = (LineRenderer)AimArcField.GetValue(thrower);
                            var ring = (Renderer)AimRingRendererField.GetValue(thrower);
                            var propRoot = (Transform)PropRootField.GetValue(thrower);
                            var rHand = animator.GetBoneTransform(HumanBodyBones.RightHand);
                            var weapon = shooter.GetComponentInChildren<ShooterWeapon>();
                            var spine = animator.GetBoneTransform(HumanBodyBones.Spine);
                            float weaponToSpine = weapon != null ? Vector3.Distance(weapon.transform.position, spine.position) : -1f;
                            float propToRight = propRoot != null ? Vector3.Distance(propRoot.position, rHand.position) : -1f;
                            string st = LayerStateName(animator, rifleLayer);
                            string stTorso = LayerStateName(animator, rifleTorsoLayer);
                            log.AppendLine($"HoldAim@{dt:0.000}s: rifle={st}, torso={stTorso}, arm={thrower.ArmBlend:0.00}, holster={thrower.HolsterBlend:0.00}, camBlend={thrower.AimCameraBlend:0.00}, arcOn={(arc != null && arc.enabled)}, arcPts={(arc != null ? arc.positionCount : 0)}, ringOn={(ring != null && ring.enabled)}, propToRight={propToRight:0.000}m, weaponToSpine={weaponToSpine:0.000}m");

                            CaptureCharacterShot(root, animator, 2.35f, 0.48f, 0.15f, HumanBodyBones.Chest, "02_player_hold_front.png", 900, 900);
                            CaptureCharacterShot(root, animator, -2.25f, -0.42f, 0.25f, HumanBodyBones.Chest, "02_player_hold_back.png", 900, 900);
                            CaptureCameraShot(Camera.main, Path.Combine(ShotDir, "02_game_hold_arc.png"), 1280, 720);
                            ScreenCapture.CaptureScreenshot(Path.Combine(ShotDir, "02_hud_hold.png"));
                            // На следующие пару кадров опускаем прицел на открытый пол в 10м впереди, чтобы сфотографировать кольцо радиуса поражения
                            AimPlayerCamera(openYaw, 20f);
                        }
                        else if (holdShotsTaken && !aimRingGroundShotTaken && dt >= 0.44f)
                        {
                            aimRingGroundShotTaken = true;
                            AimPlayerCamera(openYaw, 20f);
                            CaptureCameraShot(Camera.main, Path.Combine(ShotDir, "02_game_aim_ring_ground.png"), 1280, 720);
                            AimPlayerCamera(openYaw, 4f);
                        }
                        if (dt >= 0.56f)
                        {
                            AimPlayerCamera(openYaw, 4f);
                            HoldInputField.SetValue(thrower, false);
                            StartPhase(Phase.PlayerHoldRelease);
                        }
                        break;

                    case Phase.PlayerHoldRelease:
                        bool released = (bool)ReleasedField.GetValue(thrower);
                        if (released && !releaseShotTaken)
                        {
                            releaseShotTaken = true;
                            trackedGrenade = FindNewestGrenade();
                            var rHand = animator.GetBoneTransform(HumanBodyBones.RightHand);
                            float spawnErr = trackedGrenade != null ? Vector3.Distance(trackedGrenade.transform.position, rHand.position) : -1f;
                            string st = LayerStateName(animator, rifleLayer);
                            log.AppendLine($"HoldRelease@{dt:0.000}s: rifle={st}, grenade={(trackedGrenade != null ? trackedGrenade.name : "NONE")}, handToSpawn={spawnErr:0.000}m, pos={(trackedGrenade != null ? trackedGrenade.transform.position.ToString("F2") : "-")}");
                            CaptureCharacterShot(root, animator, 2.1f, 0.85f, 0.22f, HumanBodyBones.Chest, "03_player_throw_release.png", 900, 900);
                            StartPhase(Phase.PlayerHoldFollow);
                        }
                        else if (dt > 1.2f)
                            Fail("PlayerHoldRelease did not release grenade");
                        break;

                    case Phase.PlayerHoldFollow:
                        if (!followShotTaken && dt >= 0.24f)
                        {
                            followShotTaken = true;
                            string st = LayerStateName(animator, rifleLayer);
                            log.AppendLine($"HoldFollow@{dt:0.000}s: rifle={st}, arm={thrower.ArmBlend:0.00}, holster={thrower.HolsterBlend:0.00}");
                            CaptureCharacterShot(root, animator, 2.2f, 0.55f, 0.18f, HumanBodyBones.Chest, "03_player_throw_followthrough.png", 900, 900);
                            StartPhase(Phase.PlayerBlastTrack);
                        }
                        break;

                    case Phase.PlayerBlastTrack:
                        if (trackedGrenade == null)
                            Fail("Tracked grenade destroyed before blast track finished");

                        float explodedAt = (float)ExplodedAtField.GetValue(trackedGrenade);
                        if (!flightShotTaken && explodedAt < 0f && dt >= 0.35f)
                        {
                            flightShotTaken = true;
                            CaptureTargetShot(trackedGrenade.transform.position, 5.2f, 1.4f, 0.4f, "04_grenade_flight.png", 1024, 768);
                        }

                        if (!blastFound && explodedAt >= 0f)
                        {
                            blastFound = true;
                            blastFoundTime = Time.time;
                            blastPos = trackedGrenade.transform.position;
                            peakPerlinDuringBlast = perlin != null ? perlin.AmplitudeGain : 0f;
                            log.AppendLine($"BlastTriggered: pos={blastPos:F2}, distFromPlayer={Vector3.Distance(root.position, blastPos):0.00}m, perlinAmp={peakPerlinDuringBlast:0.000}");
                        }

                        if (blastFound)
                        {
                            if (perlin != null)
                                peakPerlinDuringBlast = Mathf.Max(peakPerlinDuringBlast, perlin.AmplitudeGain);
                            float bt = Time.time - blastFoundTime;
                            if (!blastFlashTaken && bt >= 0.03f)
                            {
                                blastFlashTaken = true;
                                CaptureBlastShot(blastPos, 9.2f, 2.6f, "05_blast_flash_shockwave.png");
                            }
                            if (!blastFireTaken && bt >= 0.22f)
                            {
                                blastFireTaken = true;
                                CaptureBlastShot(blastPos, 10.5f, 3.0f, "06_blast_fireball_sparks.png");
                                ScreenCapture.CaptureScreenshot(Path.Combine(ShotDir, "06_hud_blast.png"));
                            }
                            if (!blastSmokeTaken && bt >= 0.85f)
                            {
                                blastSmokeTaken = true;
                                CaptureBlastShot(blastPos, 11.2f, 3.4f, "07_blast_smoke_plume.png");
                                float afterAmp = perlin != null ? perlin.AmplitudeGain : 0f;
                                log.AppendLine($"BlastFXDone: peakPerlinAmp={peakPerlinDuringBlast:0.000}, settledPerlinAmp={afterAmp:0.000}, playerHp={health.Health:0.0}");
                                StartPhase(Phase.PlayerReturnWait);
                            }
                        }
                        else if (dt > 5.0f)
                            Fail("Tracked grenade never exploded");
                        break;

                    case Phase.PlayerReturnWait:
                        if (!thrower.IsActive && thrower.ArmBlend <= 0.001f && thrower.HolsterBlend <= 0.001f)
                        {
                            var (rErr, lErr) = MeasureWeaponGripError(shooter, animator);
                            log.AppendLine($"PlayerReturnedToWeapon: R_gripErr={rErr:0.0000}m, L_gripErr={lErr:0.0000}m, rifle={LayerStateName(animator, rifleLayer)}");
                            CaptureCharacterShot(root, animator, 2.0f, 0.45f, 0.12f, HumanBodyBones.Chest, "08_player_returned_rifle.png", 900, 900);

                            // Test 2: реальный короткий 120мс tap (holdInput=true на 0.12с, затем false) глядя вверх -> Lob без Holding и БЕЗ сдвига камеры
                            AimPlayerCamera(openYaw, -38f);
                            sawHoldDuringTap = false;
                            lobShotTaken = false;
                            maxTapAimCamBlend = 0f;
                            maxTapCamDistDelta = 0f;
                            maxTapShoulderDelta = 0f;
                            maxTapCamSideDelta = 0f;
                            HoldInputField.SetValue(thrower, true);
                            thrower.ThrowInput = true;
                            StartPhase(Phase.PlayerTapLobPrepare);
                        }
                        else if (dt > 2.5f)
                            Fail("PlayerReturnWait timeout");
                        break;

                    case Phase.PlayerTapLobPrepare:
                        AimPlayerCamera(openYaw, -38f);
                        if (dt >= 0.12f)
                            HoldInputField.SetValue(thrower, false);
                        SampleTapCamera();
                        if (thrower.IsHolding)
                            sawHoldDuringTap = true;
                        bool releasedLob = (bool)ReleasedField.GetValue(thrower);
                        if (!lobShotTaken && releasedLob)
                        {
                            lobShotTaken = true;
                            bool useLob = (bool)UseLobField.GetValue(thrower);
                            string st = LayerStateName(animator, rifleLayer);
                            log.AppendLine($"TapLobRelease@{dt:0.000}s: rifle={st}, useLob={useLob}, lobParam={animator.GetBool("GrenadeLob")}, sawHolding={sawHoldDuringTap}");
                            CaptureCharacterShot(root, animator, 2.25f, 0.95f, 0.25f, HumanBodyBones.Chest, "09_player_lob_release.png", 900, 900);
                            StartPhase(Phase.PlayerTapLobReturn);
                        }
                        else if (dt > 1.8f)
                            Fail("PlayerTapLobPrepare timeout before release");
                        break;

                    case Phase.PlayerTapLobReturn:
                        SampleTapCamera();
                        if (!thrower.IsActive && thrower.ArmBlend <= 0.001f && thrower.HolsterBlend <= 0.001f && dt >= 0.85f)
                        {
                            AimPlayerCamera(openYaw, 4f);
                            var (rErr, lErr) = MeasureWeaponGripError(shooter, animator);
                            log.AppendLine($"PlayerReturnedAfterLob: R_gripErr={rErr:0.0000}m, L_gripErr={lErr:0.0000}m, tapCamBlendPeak={maxTapAimCamBlend:0.0000}, tapCamDistDelta={maxTapCamDistDelta:0.0000}m, tapShoulderDelta={maxTapShoulderDelta:0.0000}m, tapSideDelta={maxTapCamSideDelta:0.0000}");
                            if (maxTapAimCamBlend > 0.0001f || maxTapCamDistDelta > 0.001f || maxTapShoulderDelta > 0.001f || maxTapCamSideDelta > 0.001f)
                                Fail($"Quick tap shifted camera (blend={maxTapAimCamBlend:0.000}, dist={maxTapCamDistDelta:0.000}, sh={maxTapShoulderDelta:0.000}, side={maxTapCamSideDelta:0.000})");
                            // Чистим гранату от теста лоба, чтобы не помешала кадрам бота
                            foreach (var g in UnityEngine.Object.FindObjectsByType<Grenade>())
                                UnityEngine.Object.Destroy(g.gameObject);
                            StartBotTest();
                        }
                        else if (dt > 2.5f)
                            Fail("PlayerTapLobReturn timeout");
                        break;

                    case Phase.BotThrowPrepare:
                        if (!botPinShotTaken && dt >= 0.145f)
                        {
                            botPinShotTaken = true;
                            var pinRing = (Transform)PinRingField.GetValue(botThrower);
                            var lHand = botAnimator.GetBoneTransform(HumanBodyBones.LeftHand);
                            float pinToLeft = pinRing != null ? Vector3.Distance(pinRing.position, lHand.position) : -1f;
                            log.AppendLine($"BotPinPull@{dt:0.000}s: bot={bot.name}, pinToLeft={pinToLeft:0.000}m, rifle={LayerStateName(botAnimator, rifleLayer)}");
                            CaptureCharacterShot(bot.transform, botAnimator, 1.85f, 0.48f, 0.16f, HumanBodyBones.Chest, "11_bot_pin_pull.png", 900, 900);
                        }
                        if ((bool)ReleasedField.GetValue(botThrower))
                        {
                            botGrenade = FindNewestGrenade();
                            var rHand = botAnimator.GetBoneTransform(HumanBodyBones.RightHand);
                            float err = botGrenade != null ? Vector3.Distance(botGrenade.transform.position, rHand.position) : -1f;
                            log.AppendLine($"BotThrowRelease@{dt:0.000}s: rifle={LayerStateName(botAnimator, rifleLayer)}, handToSpawn={err:0.000}m");
                            CaptureCharacterShot(bot.transform, botAnimator, 2.2f, 0.85f, 0.20f, HumanBodyBones.Chest, "11_bot_throw_release.png", 900, 900);
                            StartPhase(Phase.BotThrowRelease);
                        }
                        else if (dt > 1.8f)
                            Fail("BotThrowPrepare did not release");
                        break;

                    case Phase.BotThrowRelease:
                        if (botGrenade != null && (float)ExplodedAtField.GetValue(botGrenade) >= 0f && !botExploded)
                        {
                            botExploded = true;
                            log.AppendLine($"BotGrenadeExploded@{dt:0.00}s: pos={botGrenade.transform.position:F2}");
                            StartPhase(Phase.BotReturnWait);
                        }
                        else if (dt > 4.5f)
                            Fail("Bot grenade never exploded");
                        break;

                    case Phase.BotReturnWait:
                        if (!botThrower.IsActive && botThrower.ArmBlend <= 0.001f && botThrower.HolsterBlend <= 0.001f && dt >= 0.7f)
                        {
                            var botShooter = bot.GetComponent<SurvivorShooter>();
                            var (rErr, lErr) = MeasureWeaponGripError(botShooter, botAnimator);
                            log.AppendLine($"BotReturnedToWeapon: R_gripErr={rErr:0.0000}m, L_gripErr={lErr:0.0000}m");
                            StartSunLauncherTest();
                        }
                        else if (dt > 2.5f)
                            Fail("BotReturnWait timeout");
                        break;

                    case Phase.SunLauncherFire:
                        if (shellGrenade == null)
                            shellGrenade = FindNewestGrenade();
                        if (shellGrenade != null && !shellBlastFound && (float)ExplodedAtField.GetValue(shellGrenade) >= 0f)
                        {
                            shellBlastFound = true;
                            shellBlastTime = Time.time;
                            shellBlastPos = shellGrenade.transform.position;
                            log.AppendLine($"SunLauncherShellBlast: pos={shellBlastPos:F2}");
                            StartPhase(Phase.SunLauncherBlast);
                        }
                        else if (dt > 4.5f)
                            Fail("SunLauncherShell never exploded");
                        break;

                    case Phase.SunLauncherBlast:
                        if (!shellShotTaken && Time.time - shellBlastTime >= 0.14f)
                        {
                            shellShotTaken = true;
                            CaptureBlastShot(shellBlastPos, 8.2f, 2.2f, "12_sunlauncher_blast.png");
                            shooter.SetWeapon("ScrapRifle", Color.gray);
                            Finish();
                        }
                        break;
                }
            }
            catch (Exception ex)
            {
                Fail(ex.ToString());
            }
        }

        void StartHoldTest()
        {
            CaptureSeenGrenades();
            health.Revive(root.position, Quaternion.Euler(0f, openYaw, 0f));
            shooter.Refill();
            pinShotTaken = false;
            holdShotsTaken = false;
            aimRingGroundShotTaken = false;
            releaseShotTaken = false;
            followShotTaken = false;
            flightShotTaken = false;
            blastFound = false;
            blastFlashTaken = false;
            blastFireTaken = false;
            blastSmokeTaken = false;
            HoldInputField.SetValue(thrower, true);
            thrower.ThrowInput = true;
            StartPhase(Phase.PlayerHoldPrepare);
        }

        void StartBotTest()
        {
            bot = UnityEngine.Object.FindObjectsByType<ShooterBot>()
                .FirstOrDefault(b => !b.GetComponent<CharacterHealth>().IsDead)
                ?? UnityEngine.Object.FindObjectsByType<ShooterBot>().First();

            var botHealth = bot.GetComponent<CharacterHealth>();
            botThrower = bot.GetComponent<GrenadeThrower>();
            botAnimator = bot.GetComponent<Animator>();

            Vector3 fwd = Quaternion.Euler(0f, openYaw, 0f) * Vector3.forward;
            Vector3 right = Vector3.Cross(Vector3.up, fwd).normalized;
            Vector3 spawnGuess = root.position + right * 4.5f;
            if (Physics.Raycast(spawnGuess + Vector3.up * 8f, Vector3.down, out var groundHit, 25f))
                spawnGuess = groundHit.point + Vector3.up * 0.05f;

            botHealth.Revive(spawnGuess, Quaternion.LookRotation(fwd));
            botThrower.Supply = null;
            CaptureSeenGrenades();
            Vector3 botTarget = spawnGuess + fwd * 14f;
            if (!botThrower.ThrowAt(botTarget, high: false))
                Fail("Bot ThrowAt returned false");
            StartPhase(Phase.BotThrowPrepare);
        }

        void StartSunLauncherTest()
        {
            CaptureSeenGrenades();
            AimPlayerCamera(openYaw, 10f);
            shooter.SetWeapon("SunLauncher", Color.gray);
            shooter.Refill();
            shellGrenade = null;
            shellBlastFound = false;
            shellShotTaken = false;
            typeof(SurvivorShooter).GetMethod("Shoot", Private).Invoke(shooter, null);
            StartPhase(Phase.SunLauncherFire);
        }

        void AimPlayerCamera(float yaw, float pitchDown)
        {
            controller.SetCameraYaw(yaw);
            if (Mathf.Abs(pitchDown) > 0.01f)
                controller.AddCameraRotation(pitchDown, 0f);
        }

        float FindOpenYaw(Vector3 origin)
        {
            float bestYaw = root.eulerAngles.y;
            float bestScore = float.NegativeInfinity;
            for (int i = 0; i < 24; i++)
            {
                float yaw = i * 15f;
                Vector3 dir = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
                float lowDist = Physics.Raycast(origin + Vector3.up * 1.4f, dir, out var lowHit, 32f) ? lowHit.distance : 32f;
                float highDist = Physics.Raycast(origin + Vector3.up * 3.0f, dir, out var highHit, 32f) ? highHit.distance : 32f;
                bool hasGround = Physics.Raycast(origin + dir * 16f + Vector3.up * 8f, Vector3.down, out var ground, 24f);
                float groundDelta = hasGround ? Mathf.Abs(ground.point.y - origin.y) : 18f;
                float score = Mathf.Min(lowDist, highDist) * 1.5f + (hasGround ? 14f : -10f) - groundDelta;
                if (score > bestScore)
                {
                    bestScore = score;
                    bestYaw = yaw;
                }
            }
            return bestYaw;
        }

        void SampleTapCamera()
        {
            maxTapAimCamBlend = Mathf.Max(maxTapAimCamBlend, thrower.AimCameraBlend);
            if (followCam == null)
                return;
            maxTapCamDistDelta = Mathf.Max(maxTapCamDistDelta, Mathf.Abs(followCam.CameraDistance - baseCamDist));
            maxTapShoulderDelta = Mathf.Max(maxTapShoulderDelta, Vector3.Distance(followCam.ShoulderOffset, baseShoulderOffset));
            maxTapCamSideDelta = Mathf.Max(maxTapCamSideDelta, Mathf.Abs(followCam.CameraSide - baseCamSide));
        }

        void CaptureSeenGrenades()
        {
            foreach (var g in UnityEngine.Object.FindObjectsByType<Grenade>())
                seenGrenades.Add(g);
        }

        Grenade FindNewestGrenade()
        {
            foreach (var g in UnityEngine.Object.FindObjectsByType<Grenade>())
            {
                if (seenGrenades.Add(g))
                    return g;
            }
            return null;
        }

        static string LayerStateName(Animator anim, int layer)
        {
            if (layer < 0)
                return "no-layer";
            var st = anim.GetCurrentAnimatorStateInfo(layer);
            foreach (var n in new[] { "GrenadePrepare", "GrenadeHold", "GrenadeThrowOverhand", "GrenadeThrowLob", "Idle", "RifleAim", "RifleHip", "Empty" })
                if (st.IsName(n))
                    return $"{n}@{st.normalizedTime:0.00}";
            return $"{st.shortNameHash}@{st.normalizedTime:0.00}";
        }

        static (float rightErr, float leftErr) MeasureWeaponGripError(SurvivorShooter s, Animator anim)
        {
            var weapon = s.GetComponentInChildren<ShooterWeapon>();
            if (weapon == null)
                return (-1f, -1f);
            float rErr = Vector3.Distance(anim.GetBoneTransform(HumanBodyBones.RightHand).position, weapon.RightHandGrip.position);
            float lErr = Vector3.Distance(anim.GetBoneTransform(HumanBodyBones.LeftHand).position, weapon.LeftHandGrip.position);
            return (rErr, lErr);
        }

        void EnsureShotCam()
        {
            if (shotCam != null)
                return;
            var go = new GameObject("ProbeGrenadeThrowCamera");
            shotCam = go.AddComponent<Camera>();
            shotCam.fieldOfView = 45f;
            shotCam.enabled = false;
        }

        void CaptureCharacterShot(Transform charRoot, Animator anim, float fwdOffset, float sideOffset, float upOffset, HumanBodyBones bone, string fileName, int w, int h)
        {
            EnsureShotCam();
            Vector3 anchor = anim.GetBoneTransform(bone).position;
            Vector3 fwd = charRoot.forward;
            Vector3 right = charRoot.right;
            Vector3 desired = anchor + fwd * fwdOffset + right * sideOffset + Vector3.up * upOffset;
            Vector3 delta = desired - anchor;
            float dist = delta.magnitude;
            if (dist > 0.1f)
            {
                float nearest = dist;
                foreach (var hit in Physics.RaycastAll(anchor, delta / dist, dist))
                {
                    if (hit.collider.transform.root == charRoot || hit.collider is CharacterController)
                        continue;
                    if (hit.distance < nearest)
                        nearest = hit.distance;
                }
                if (nearest < dist)
                    desired = anchor + (delta / dist) * Mathf.Max(0.9f, nearest - 0.15f);
            }
            shotCam.transform.position = desired;
            shotCam.transform.LookAt(anchor);
            CaptureCameraShot(shotCam, Path.Combine(ShotDir, fileName), w, h);
        }

        void CaptureTargetShot(Vector3 center, float dist, float up, float side, string fileName, int w, int h)
        {
            EnsureShotCam();
            Vector3 fwd = Quaternion.Euler(0f, openYaw, 0f) * Vector3.forward;
            Vector3 right = Vector3.Cross(Vector3.up, fwd).normalized;
            Vector3 desired = center + right * dist + Vector3.up * up - fwd * side;
            if (Physics.Linecast(center, desired, out var hit))
                desired = Vector3.Lerp(center, hit.point, 0.85f);
            shotCam.transform.position = desired;
            shotCam.transform.LookAt(center);
            CaptureCameraShot(shotCam, Path.Combine(ShotDir, fileName), w, h);
        }

        void CaptureBlastShot(Vector3 center, float dist, float up, string fileName)
        {
            CaptureTargetShot(center + Vector3.up * 0.8f, dist, up, dist * 0.45f, fileName, 1280, 720);
        }

        static void CaptureCameraShot(Camera cam, string path, int width, int height)
        {
            var rt = RenderTexture.GetTemporary(width, height, 24);
            cam.targetTexture = rt;
            cam.Render();
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(width, height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            tex.Apply();
            File.WriteAllBytes(path, tex.EncodeToPNG());
            RenderTexture.active = prev;
            cam.targetTexture = null;
            RenderTexture.ReleaseTemporary(rt);
            UnityEngine.Object.Destroy(tex);
        }

        void StartPhase(Phase next)
        {
            phase = next;
            phaseStart = Time.time;
            SessionState.SetString(ProgressKey, next.ToString());
        }

        void Finish()
        {
            Cleanup();
            File.WriteAllText(ResultPath, log.ToString(), new UTF8Encoding(false));
            SessionState.SetBool(RunningKey, false);
        }

        void Fail(string message)
        {
            log.AppendLine("FAIL: " + message);
            Cleanup();
            File.WriteAllText(ResultPath, log.ToString(), new UTF8Encoding(false));
            SessionState.SetBool(RunningKey, false);
        }

        void Cleanup()
        {
            EditorApplication.update -= Tick;
            HoldInputField.SetValue(thrower, false);
            thrower.ThrowInput = false;
            foreach (var b in disabledBots)
                if (b != null)
                    b.enabled = true;
            if (shotCam != null)
                UnityEngine.Object.Destroy(shotCam.gameObject);
        }
    }
}
