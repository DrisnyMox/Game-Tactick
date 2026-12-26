using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using StarterAssets;
using UnityEditor;
using UnityEngine;

// Проверка сбивания в прыжке и сальто, отбрасывания с учётом точки попадания, 100% отбрасывания дробовика
// и баффов KnockbackPower / KnockbackResistance в Play Mode (SampleScene).
// Запуск в Play (после editor_play, editor_focus, set_autotick --enable true):
//     unity command run_script --file Tools/Unity/ProbeJumpKnockback.cs --project-path "E:\LAB\W10\Game Tactick"
public static class ProbeJumpKnockback
{
    const string ResultPath = "Temp/ProbeJumpKnockback.txt";
    const string ShotDir = "Temp/JumpKnockbackShots";
    const string RunningKey = "ProbeJumpKnockback.running";
    const string ProgressKey = "ProbeJumpKnockback.progress";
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
                var result = File.ReadAllText(ResultPath);
                File.Delete(ResultPath);
                return result;
            }
            var runner = new Runner();
            SessionState.SetBool(RunningKey, true);
            EditorApplication.update += runner.Tick;
            return "проба сбивания в прыжке запущена";
        }
        return $"идёт: {SessionState.GetString(ProgressKey, "")}";
    }

    sealed class Runner
    {
        enum Phase
        {
            Settle,
            GroundRunCheck,
            PlayerFlipKnockdown,
            PlayerWaitRecover,
            PlayerNormalJumpKnockdown,
            PlayerWaitRecover2,
            BotFlipKnockdown,
            ShotgunStandingClose,
            ShotgunStandingMid,
            ShotgunJumpMid,
            ShotgunJumpFar,
            ShotgunKillMidAir,
            ShotgunBuffedRange,
            ShotgunResistanceSpeedRaw,
            ShotgunResistanceSpeedRes,
            CheckBuffsAndMath,
            Done
        }

        readonly SurvivorShooter playerShooter;
        readonly CharacterHealth playerHealth;
        readonly SurvivorAcrobatics playerAcrobatics;
        readonly ThirdPersonController playerController;
        readonly StarterAssetsInputs playerInput;
        readonly CharacterHealth enemyHealth;
        readonly SurvivorShooter enemyShooter;
        readonly ShooterBot enemyBot;
        readonly SurvivorAcrobatics enemyAcrobatics;
        readonly ThirdPersonController enemyController;
        readonly StarterAssetsInputs enemyInput;
        readonly VoxelArena arena;
        readonly StringBuilder log = new();

        Phase phase = Phase.Settle;
        float phaseStart;
        float shotAt;
        bool shotFired;
        bool checkedPhysics;
        bool capturedMid;
        float rawShotgunSpeed;
        Vector3 savedPos;
        Camera shotCam;

        public Runner()
        {
            playerShooter = UnityEngine.Object.FindObjectsByType<SurvivorShooter>().Single(s => !s.BotControlled);
            playerHealth = playerShooter.GetComponent<CharacterHealth>();
            playerAcrobatics = playerShooter.GetComponent<SurvivorAcrobatics>();
            playerController = playerShooter.GetComponent<ThirdPersonController>();
            playerInput = playerShooter.GetComponent<StarterAssetsInputs>();

            enemyHealth = CharacterHealth.All.First(c => c.Team != playerHealth.Team && !c.IsDead && c.GetComponent<ShooterBot>() != null);
            enemyShooter = enemyHealth.GetComponent<SurvivorShooter>();
            enemyBot = enemyHealth.GetComponent<ShooterBot>();
            enemyAcrobatics = enemyHealth.GetComponent<SurvivorAcrobatics>();
            enemyController = enemyHealth.GetComponent<ThirdPersonController>();
            enemyInput = enemyHealth.GetComponent<StarterAssetsInputs>();
            arena = UnityEngine.Object.FindAnyObjectByType<VoxelArena>();

            foreach (var c in CharacterHealth.All)
            {
                var bot = c.GetComponent<ShooterBot>();
                if (bot != null)
                    bot.enabled = false;
            }

            Directory.CreateDirectory(ShotDir);
            StartPhase(Phase.Settle);
        }

        public void Tick()
        {
            try
            {
                float dt = Time.time - phaseStart;
                switch (phase)
                {
                    case Phase.Settle:
                        playerInput.move = Vector2.zero;
                        playerInput.jump = false;
                        playerShooter.AimInput = false;
                        playerShooter.FireInput = false;
                        if (dt >= 0.4f && playerController.Grounded)
                        {
                            MovePlayerToOpenCourtyard();
                            playerHealth.SetMaxHealth(5000f);
                            enemyHealth.SetMaxHealth(5000f);
                            // Гарантированное сбивание на тесте с CoralSiegeGun (+45% бафф даёт 100% шанс: 0.75 * 1.45 > 1)
                            enemyShooter.SetWeapon("CoralSiegeGun", Color.cyan);
                            enemyShooter.Bonuses = MakePowerBonuses(45);
                            playerShooter.Bonuses = default;

                            playerInput.move = Vector2.up;
                            playerInput.jump = false;
                            StartPhase(Phase.GroundRunCheck);
                        }
                        break;

                    case Phase.GroundRunCheck:
                        playerInput.move = Vector2.up;
                        playerInput.jump = false;
                        if (playerHealth.IsJumpingOrFlipping)
                            Fail("GroundRunCheck saw unexpected IsJumpingOrFlipping during normal run");
                        if (dt >= 0.35f)
                        {
                            log.AppendLine($"GroundRunCheck: airborne={playerHealth.IsJumpingOrFlipping} (expected False)");
                            playerInput.move = Vector2.left;
                            playerInput.jump = true;
                            StartPhase(Phase.PlayerFlipKnockdown);
                        }
                        break;

                    case Phase.PlayerFlipKnockdown:
                        playerInput.move = Vector2.left;
                        if (dt > 0.05f)
                            playerInput.jump = false;
                        if (!shotFired && playerAcrobatics.IsAirborneFlip && playerAcrobatics.FlipProgress >= 0.30f)
                        {
                            shotFired = true;
                            shotAt = Time.time;
                            PlaceShooterBeside(enemyHealth, playerHealth, 6f);
                            var leg = playerHealth.GetComponent<Animator>().GetBoneTransform(HumanBodyBones.LeftLowerLeg);
                            bool hit = ShootBone(enemyShooter, leg.position);
                            log.AppendLine($"PlayerFlipKnockdown: hit={hit}, knocked={playerHealth.KnockedDown}, flipping={playerAcrobatics.IsFlipping}");
                            if (!hit || !playerHealth.KnockedDown || playerAcrobatics.IsFlipping)
                                Fail("PlayerFlipKnockdown failed to knock down or cancel flip");
                            savedPos = playerHealth.GetComponent<Animator>().GetBoneTransform(HumanBodyBones.Hips).position;
                        }
                        if (shotFired && !checkedPhysics && Time.time - shotAt >= 0.05f)
                        {
                            checkedPhysics = true;
                            var legRb = playerHealth.GetComponent<Animator>().GetBoneTransform(HumanBodyBones.LeftLowerLeg).GetComponent<Rigidbody>();
                            var hipsRb = playerHealth.GetComponent<Animator>().GetBoneTransform(HumanBodyBones.Hips).GetComponent<Rigidbody>();
                            float legSpeed = legRb.linearVelocity.magnitude;
                            float hipsSpeed = hipsRb.linearVelocity.magnitude;
                            float legAng = legRb.angularVelocity.magnitude;
                            log.AppendLine($"PlayerFlipPhysics(50ms): legSpeed={legSpeed:0.00}, hipsSpeed={hipsSpeed:0.00}, legAngVel={legAng:0.00}");
                            if (legSpeed <= 0.1f || hipsSpeed <= 0.1f || Mathf.Abs(legSpeed - hipsSpeed) < 0.25f)
                                Fail($"Expected distinct hit-point leg velocity ({legSpeed:0.00}) vs hips ({hipsSpeed:0.00})");
                        }
                        if (shotFired && checkedPhysics && !capturedMid && dt >= 0.65f)
                        {
                            capturedMid = true;
                            var hips = playerHealth.GetComponent<Animator>().GetBoneTransform(HumanBodyBones.Hips);
                            float vel = hips.GetComponent<Rigidbody>().linearVelocity.magnitude;
                            float disp = Vector3.Distance(savedPos, hips.position);
                            log.AppendLine($"PlayerFlipMidAir: hipsDisp={disp:0.00}m, hipsSpeed={vel:0.00}m/s");
                            CaptureShot(playerHealth, Path.Combine(ShotDir, "player_flip_knockdown.png"));
                            StartPhase(Phase.PlayerWaitRecover);
                        }
                        else if (dt > 3f)
                            Fail("PlayerFlipKnockdown timeout");
                        break;

                    case Phase.PlayerWaitRecover:
                        playerInput.move = Vector2.zero;
                        if (!playerHealth.KnockedDown && playerController.Grounded)
                        {
                            log.AppendLine($"PlayerRecovered1: grounded={playerController.Grounded}, acrobaticsEnabled={playerAcrobatics.enabled}");
                            playerInput.move = Vector2.zero;
                            playerInput.jump = true;
                            StartPhase(Phase.PlayerNormalJumpKnockdown);
                        }
                        else if (dt > 8f)
                            Fail("PlayerWaitRecover timeout");
                        break;

                    case Phase.PlayerNormalJumpKnockdown:
                        if (!playerHealth.IsJumpingOrFlipping)
                            playerInput.jump = true;
                        else
                            playerInput.jump = false;
                        if (!shotFired && playerHealth.IsJumpingOrFlipping && !playerAcrobatics.IsFlipping)
                        {
                            shotFired = true;
                            PlaceShooterBeside(enemyHealth, playerHealth, 6f);
                            var head = playerHealth.GetComponent<Animator>().GetBoneTransform(HumanBodyBones.Head);
                            bool hit = ShootBone(enemyShooter, head.position + Vector3.up * 0.05f);
                            log.AppendLine($"PlayerNormalJumpKnockdown: hit={hit}, knocked={playerHealth.KnockedDown}, wasNormalJump=true");
                            if (!playerHealth.KnockedDown)
                                Fail("PlayerNormalJumpKnockdown failed");
                            StartPhase(Phase.PlayerWaitRecover2);
                        }
                        else if (dt > 2.5f)
                            Fail("PlayerNormalJumpKnockdown never jumped");
                        break;

                    case Phase.PlayerWaitRecover2:
                        if (!playerHealth.KnockedDown && playerController.Grounded)
                        {
                            log.AppendLine($"PlayerRecovered2: grounded={playerController.Grounded}");
                            MovePlayerToOpenCourtyard();
                            playerShooter.SetWeapon("CoralSiegeGun", Color.cyan);
                            playerShooter.Bonuses = MakePowerBonuses(45);
                            playerShooter.AimInput = true;
                            PlaceEnemyInFront(playerHealth, enemyHealth, 7f);
                            enemyHealth.SetMaxHealth(5000f);
                            enemyShooter.Bonuses = default;
                            enemyAcrobatics.StartFlip(-1);
                            StartPhase(Phase.BotFlipKnockdown);
                        }
                        else if (dt > 8f)
                            Fail("PlayerWaitRecover2 timeout");
                        break;

                    case Phase.BotFlipKnockdown:
                        AimAt(playerShooter, enemyHealth.Chest.position);
                        if (!shotFired && enemyAcrobatics.IsAirborneFlip && enemyAcrobatics.FlipProgress >= 0.28f)
                        {
                            shotFired = true;
                            var chest = enemyHealth.Chest;
                            bool hit = ShootBone(playerShooter, chest.position);
                            log.AppendLine($"BotFlipKnockdown: hit={hit}, botKnocked={enemyHealth.KnockedDown}, botFlipping={enemyAcrobatics.IsFlipping}");
                            if (!hit || !enemyHealth.KnockedDown || enemyAcrobatics.IsFlipping)
                                Fail("BotFlipKnockdown failed");
                            MovePlayerToOpenCourtyard();
                            playerShooter.SetWeapon("PirateShotgun", Color.white);
                            playerShooter.Bonuses = default;
                            playerShooter.AimInput = true;
                            PlaceEnemyInFront(playerHealth, enemyHealth, 4.5f);
                            enemyHealth.SetMaxHealth(5000f);
                            StartPhase(Phase.ShotgunStandingClose);
                        }
                        else if (dt > 2.5f)
                            Fail("BotFlipKnockdown timeout");
                        break;

                    case Phase.ShotgunStandingClose:
                        AimAt(playerShooter, enemyHealth.Chest.position);
                        if (dt >= 0.25f && !shotFired)
                        {
                            shotFired = true;
                            shotAt = Time.time;
                            InvokeShoot(playerShooter);
                            log.AppendLine($"ShotgunStandingClose(4.5m): knocked={enemyHealth.KnockedDown}");
                            if (!enemyHealth.KnockedDown)
                                Fail("ShotgunStandingClose failed");
                        }
                        if (shotFired && Time.time - shotAt >= 0.18f)
                        {
                            CaptureShot(enemyHealth, Path.Combine(ShotDir, "shotgun_close_knockdown.png"));
                            PlaceEnemyInFront(playerHealth, enemyHealth, 12f);
                            enemyHealth.SetMaxHealth(5000f);
                            StartPhase(Phase.ShotgunStandingMid);
                        }
                        break;

                    case Phase.ShotgunStandingMid:
                        AimAt(playerShooter, enemyHealth.Chest.position);
                        if (dt >= 0.25f && !shotFired)
                        {
                            shotFired = true;
                            InvokeShoot(playerShooter);
                            log.AppendLine($"ShotgunStandingMid(12m): knocked={enemyHealth.KnockedDown} (expected False)");
                            if (enemyHealth.KnockedDown)
                                Fail("ShotgunStandingMid knocked down beyond 7m without jump");
                            PlaceEnemyInFront(playerHealth, enemyHealth, 12f);
                            enemyHealth.SetMaxHealth(5000f);
                            enemyAcrobatics.StartBackFlip();
                            StartPhase(Phase.ShotgunJumpMid);
                        }
                        break;

                    case Phase.ShotgunJumpMid:
                        AimAt(playerShooter, enemyHealth.Chest.position);
                        if (!shotFired && enemyAcrobatics.IsAirborneFlip && enemyAcrobatics.FlipProgress >= 0.25f)
                        {
                            shotFired = true;
                            InvokeShoot(playerShooter);
                            log.AppendLine($"ShotgunJumpMid(12m): knocked={enemyHealth.KnockedDown} (expected True 100%)");
                            if (!enemyHealth.KnockedDown)
                                Fail("ShotgunJumpMid failed 100% knockdown");
                            PlaceEnemyInFront(playerHealth, enemyHealth, 15f);
                            enemyHealth.SetMaxHealth(5000f);
                            enemyAcrobatics.StartBackFlip();
                            StartPhase(Phase.ShotgunJumpFar);
                        }
                        else if (dt > 2.5f)
                            Fail("ShotgunJumpMid timeout");
                        break;

                    case Phase.ShotgunJumpFar:
                        AimAt(playerShooter, enemyHealth.Chest.position);
                        if (!shotFired && enemyAcrobatics.IsAirborneFlip && enemyAcrobatics.FlipProgress >= 0.25f)
                        {
                            shotFired = true;
                            shotAt = Time.time;
                            InvokeShoot(playerShooter);
                            if (!enemyHealth.KnockedDown)
                                Fail("ShotgunJumpFar(15m) failed 100% knockdown");
                        }
                        if (shotFired && Time.time - shotAt >= 0.05f)
                        {
                            float farSpeed = enemyHealth.GetComponent<Animator>().GetBoneTransform(HumanBodyBones.Hips).GetComponent<Rigidbody>().linearVelocity.magnitude;
                            log.AppendLine($"ShotgunJumpFar(15m): knocked={enemyHealth.KnockedDown}, hipsSpeed={farSpeed:0.00}m/s");
                            if (farSpeed < 2.2f)
                                Fail($"ShotgunJumpFar too weak ({farSpeed:0.00}m/s)");
                            PlaceEnemyInFront(playerHealth, enemyHealth, 10f);
                            enemyHealth.SetMaxHealth(10f); // одна дробина с 10 м снимает около 15
                            enemyAcrobatics.StartBackFlip();
                            StartPhase(Phase.ShotgunKillMidAir);
                        }
                        else if (dt > 2.5f)
                            Fail("ShotgunJumpFar timeout");
                        break;

                    case Phase.ShotgunKillMidAir:
                        AimAt(playerShooter, enemyHealth.Chest.position);
                        if (!shotFired && enemyAcrobatics.IsAirborneFlip && enemyAcrobatics.FlipProgress >= 0.25f)
                        {
                            shotFired = true;
                            shotAt = Time.time;
                            InvokeShoot(playerShooter);
                        }
                        if (shotFired && Time.time - shotAt >= 0.05f)
                        {
                            float killSpeed = enemyHealth.GetComponent<Animator>().GetBoneTransform(HumanBodyBones.Hips).GetComponent<Rigidbody>().linearVelocity.magnitude;
                            log.AppendLine($"ShotgunKillMidAir(10m): dead={enemyHealth.IsDead}, hp={enemyHealth.Health:0.0}, hipsSpeed={killSpeed:0.00}m/s");
                            if (!enemyHealth.IsDead)
                                Fail("ShotgunKillMidAir did not kill low-HP jumping target");
                            if (float.IsNaN(killSpeed) || killSpeed < 1.5f || killSpeed > 25f)
                                Fail($"ShotgunKillMidAir velocity out of range ({killSpeed:0.00}m/s)");
                            // 7m * 1.45 = 10.15m -> 8.5m стоя должен сбить с ног!
                            playerShooter.Bonuses = MakePowerBonuses(45);
                            PlaceEnemyInFront(playerHealth, enemyHealth, 8.5f);
                            enemyHealth.SetMaxHealth(5000f);
                            StartPhase(Phase.ShotgunBuffedRange);
                        }
                        else if (dt > 2.5f)
                            Fail("ShotgunKillMidAir timeout");
                        break;

                    case Phase.ShotgunBuffedRange:
                        AimAt(playerShooter, enemyHealth.Chest.position);
                        if (dt >= 0.25f && !shotFired)
                        {
                            shotFired = true;
                            InvokeShoot(playerShooter);
                            log.AppendLine($"ShotgunBuffedRange(8.5m,+45%): knocked={enemyHealth.KnockedDown} (expected True)");
                            if (!enemyHealth.KnockedDown)
                                Fail("ShotgunBuffedRange failed extended range knockdown");
                            playerShooter.SetWeapon("PirateShotgun", Color.white);
                            playerShooter.Bonuses = default;
                            PlaceEnemyInFront(playerHealth, enemyHealth, 4f);
                            enemyHealth.SetMaxHealth(5000f);
                            enemyShooter.Bonuses = default;
                            StartPhase(Phase.ShotgunResistanceSpeedRaw);
                        }
                        break;

                    case Phase.ShotgunResistanceSpeedRaw:
                        AimAt(playerShooter, enemyHealth.Chest.position);
                        if (dt >= 0.25f && !shotFired)
                        {
                            shotFired = true;
                            shotAt = Time.time;
                            InvokeShoot(playerShooter);
                        }
                        if (shotFired && Time.time - shotAt >= 0.05f)
                        {
                            rawShotgunSpeed = enemyHealth.GetComponent<Animator>().GetBoneTransform(HumanBodyBones.Hips).GetComponent<Rigidbody>().linearVelocity.magnitude;
                            PlaceEnemyInFront(playerHealth, enemyHealth, 4f);
                            enemyHealth.SetMaxHealth(5000f);
                            enemyShooter.Bonuses = MakeResistBonuses(45);
                            StartPhase(Phase.ShotgunResistanceSpeedRes);
                        }
                        break;

                    case Phase.ShotgunResistanceSpeedRes:
                        AimAt(playerShooter, enemyHealth.Chest.position);
                        if (dt >= 0.25f && !shotFired)
                        {
                            shotFired = true;
                            shotAt = Time.time;
                            InvokeShoot(playerShooter);
                        }
                        if (shotFired && Time.time - shotAt >= 0.05f)
                        {
                            float resSpeed = enemyHealth.GetComponent<Animator>().GetBoneTransform(HumanBodyBones.Hips).GetComponent<Rigidbody>().linearVelocity.magnitude;
                            log.AppendLine($"ShotgunResistance(4m): rawSpeed={rawShotgunSpeed:0.00}m/s, res45Speed={resSpeed:0.00}m/s, knocked={enemyHealth.KnockedDown}");
                            if (!enemyHealth.KnockedDown)
                                Fail("Shotgun with resistance should still knock down (100%)");
                            if (rawShotgunSpeed <= 0.5f || resSpeed >= rawShotgunSpeed * 0.75f)
                                Fail($"Expected KnockbackResistance to cut velocity (raw={rawShotgunSpeed:0.00}, res={resSpeed:0.00})");
                            StartPhase(Phase.CheckBuffsAndMath);
                        }
                        break;

                    case Phase.CheckBuffsAndMath:
                        VerifyBuffSystem();
                        Finish();
                        break;
                }
            }
            catch (Exception ex)
            {
                Fail(ex.ToString());
            }
        }

        void StartPhase(Phase next)
        {
            phase = next;
            phaseStart = Time.time;
            shotFired = false;
            checkedPhysics = false;
            capturedMid = false;
            SessionState.SetString(ProgressKey, next.ToString());
        }

        static GearBonuses MakePowerBonuses(int percent)
        {
            var b = new GearBonuses();
            b.Include(new GearPiece
            {
                kind = GearKind.ScrapRifle,
                quality = GearQuality.Orange,
                buffs = new[] { new GearBuff { kind = GearBuffKind.KnockbackPower, percent = percent } }
            });
            return b;
        }

        static GearBonuses MakeResistBonuses(int percent)
        {
            var b = new GearBonuses();
            b.Include(new GearPiece
            {
                kind = GearKind.AtlantisChest,
                quality = GearQuality.Orange,
                buffs = new[] { new GearBuff { kind = GearBuffKind.KnockbackResistance, percent = percent } }
            });
            return b;
        }

        void MovePlayerToOpenCourtyard()
        {
            if (arena == null)
                return;
            // Выводим игрока на открытую площадку у ворот к центру арены, чтобы 12 м перед игроком были свободны.
            Vector3 toCenter = (arena.BaseTwo - arena.BaseOne);
            toCenter.y = 0f;
            Vector3 forward = toCenter.sqrMagnitude > 1e-4f ? toCenter.normalized : Vector3.forward;
            Vector3 origin = arena.GateOne + forward * 3f;
            // Проверяем, не перекрыт ли коридор блоком: если да, ищем 16 м свободного пути.
            for (int i = 0; i < 8; i++)
            {
                Vector3 testFwd = Quaternion.Euler(0f, i * 45f, 0f) * forward;
                if (Physics.Raycast(origin + Vector3.up * 1.2f, testFwd, out var hit, 16f, ~0, QueryTriggerInteraction.Ignore))
                    continue;
                forward = testFwd;
                break;
            }
            if (Physics.Raycast(origin + Vector3.up * 10f, Vector3.down, out var ground, 25f, 1, QueryTriggerInteraction.Ignore))
                origin = ground.point;
            Quaternion look = Quaternion.LookRotation(forward);
            playerHealth.Revive(origin + Vector3.up * 0.1f, look);
            playerController.SetCameraYaw(look.eulerAngles.y);
            Physics.SyncTransforms();
        }

        void PlaceShooterBeside(CharacterHealth attacker, CharacterHealth target, float dist)
        {
            Vector3 fwd = target.transform.forward;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
            fwd.Normalize();
            Vector3 pos = target.transform.position + fwd * dist;
            attacker.Revive(pos, Quaternion.LookRotation(target.Chest.position - pos));
            attacker.GetComponent<ShooterBot>().enabled = false;
            attacker.SetMaxHealth(5000f);
            Physics.SyncTransforms();
        }

        void PlaceEnemyInFront(CharacterHealth attacker, CharacterHealth target, float dist)
        {
            Vector3 fwd = attacker.transform.forward;
            fwd.y = 0f;
            fwd.Normalize();
            Vector3 pos = attacker.transform.position + fwd * dist;
            target.Revive(pos, Quaternion.LookRotation(-fwd));
            target.GetComponent<ShooterBot>().enabled = false;
            Physics.SyncTransforms();
        }

        void AimAt(SurvivorShooter shooter, Vector3 worldPoint)
        {
            if (shooter.BotControlled)
            {
                shooter.AimTarget = worldPoint;
                return;
            }
            var cam = Camera.main.transform;
            var look = Quaternion.LookRotation(worldPoint - cam.position).eulerAngles;
            playerController.SetCameraYaw(look.y);
            playerController.AddCameraRotation(Mathf.DeltaAngle(0f, look.x), 0f);
        }

        bool ShootBone(SurvivorShooter shooter, Vector3 targetWorld)
        {
            Physics.SyncTransforms();
            float hpBefore = playerHealth.Health + enemyHealth.Health;
            if (shooter.BotControlled)
                shooter.AimTarget = targetWorld;
            else
                AimAt(shooter, targetWorld);
            InvokeShoot(shooter);
            return (playerHealth.Health + enemyHealth.Health) < hpBefore;
        }

        static void InvokeShoot(SurvivorShooter shooter)
        {
            Physics.SyncTransforms();
            typeof(SurvivorShooter).GetMethod("Shoot", Private).Invoke(shooter, null);
        }

        void VerifyBuffSystem()
        {
            var pieces = new List<GearPiece>
            {
                new()
                {
                    kind = GearKind.CoralSiegeGun,
                    quality = GearQuality.Orange,
                    buffs = new[] { new GearBuff { kind = GearBuffKind.KnockbackPower, percent = 22 } }
                },
                new()
                {
                    kind = GearKind.AtlantisGloves,
                    quality = GearQuality.Orange,
                    buffs = new[] { new GearBuff { kind = GearBuffKind.KnockbackPower, percent = 20 } }
                },
                new()
                {
                    kind = GearKind.AtlantisChest,
                    quality = GearQuality.Orange,
                    buffs = new[] { new GearBuff { kind = GearBuffKind.KnockbackResistance, percent = 17 } }
                },
                new()
                {
                    kind = GearKind.AtlantisBoots,
                    quality = GearQuality.Orange,
                    buffs = new[] { new GearBuff { kind = GearBuffKind.KnockbackResistance, percent = 17 } }
                },
            };
            var bonuses = GearBonuses.FromLoadout(pieces);
            var getPercent = typeof(GearBonuses).GetMethod("GetPercent", Private);
            var (pRaw, pApp) = ((int Raw, int Applied))getPercent.Invoke(bonuses, new object[] { GearBuffKind.KnockbackPower });
            var (rRaw, rApp) = ((int Raw, int Applied))getPercent.Invoke(bonuses, new object[] { GearBuffKind.KnockbackResistance });
            log.AppendLine($"Buffs: power={pRaw}%->+{pApp}% (scale={bonuses.KnockbackPowerScale:0.00}), resist={rRaw}%->-{rApp}% (scale={bonuses.KnockbackResistanceScale:0.00})");
            log.AppendLine($"Formats: '{GearBuffs.Format(pieces[0].buffs[0])}', '{GearBuffs.Format(pieces[2].buffs[0])}'");

            // Проверяем, что оба баффа реально выпадают при генерации вещей
            bool sawPower = false, sawResist = false;
            for (int i = 0; i < 80; i++)
            {
                foreach (var b in GearBuffs.Roll(GearKind.ScrapRifle, GearQuality.Orange))
                    if (b.kind == GearBuffKind.KnockbackPower) sawPower = true;
                foreach (var b in GearBuffs.Roll(GearKind.AtlantisBoots, GearQuality.Orange))
                    if (b.kind == GearBuffKind.KnockbackResistance) sawResist = true;
            }
            log.AppendLine($"RollCheck: sawPower={sawPower}, sawResist={sawResist}");
            if (!sawPower || !sawResist)
                Fail("New buffs did not appear in GearBuffs.Roll");
        }

        void CaptureShot(CharacterHealth target, string path)
        {
            if (shotCam == null)
            {
                var go = new GameObject("ProbeJumpKnockbackCam");
                shotCam = go.AddComponent<Camera>();
                shotCam.fieldOfView = 45f;
                shotCam.enabled = false;
            }
            var hips = target.GetComponent<Animator>().GetBoneTransform(HumanBodyBones.Hips).position;
            var camFwd = Camera.main.transform.forward;
            camFwd.y = 0f;
            if (camFwd.sqrMagnitude < 1e-4f) camFwd = Vector3.forward;
            camFwd.Normalize();
            var camRight = Vector3.Cross(Vector3.up, camFwd).normalized;
            shotCam.transform.position = hips - camFwd * 3.0f + camRight * 1.1f + Vector3.up * 0.5f;
            shotCam.transform.LookAt(hips);

            var rt = RenderTexture.GetTemporary(1000, 750, 24);
            shotCam.targetTexture = rt;
            shotCam.Render();
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(1000, 750, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, 1000, 750), 0, 0);
            tex.Apply();
            File.WriteAllBytes(path, tex.EncodeToPNG());
            RenderTexture.active = prev;
            shotCam.targetTexture = null;
            RenderTexture.ReleaseTemporary(rt);
            UnityEngine.Object.Destroy(tex);
        }

        void Finish()
        {
            Cleanup();
            log.AppendLine("PASS");
            File.WriteAllText(ResultPath, log.ToString());
            SessionState.SetBool(RunningKey, false);
            EditorApplication.update -= Tick;
        }

        void Fail(string reason)
        {
            log.AppendLine("FAIL: " + reason);
            Cleanup();
            File.WriteAllText(ResultPath, log.ToString());
            SessionState.SetBool(RunningKey, false);
            EditorApplication.update -= Tick;
        }

        void Cleanup()
        {
            playerInput.move = Vector2.zero;
            playerInput.jump = false;
            playerShooter.AimInput = false;
            playerShooter.FireInput = false;
            playerShooter.SetWeapon("ScrapRifle", Color.gray);
            playerShooter.Bonuses = default;
            enemyShooter.Bonuses = default;
            if (shotCam != null)
                UnityEngine.Object.Destroy(shotCam.gameObject);
        }
    }
}
