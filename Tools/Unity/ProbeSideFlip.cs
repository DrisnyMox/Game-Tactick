using System;
using System.IO;
using System.Linq;
using System.Text;
using StarterAssets;
using UnityEditor;
using UnityEngine;

// Проверка обоих боковых сальто (обратная пара к Jedi Academy) в Play mode (SurvivorPlayground или SampleScene):
//  1. LeftFlip (A + Space без прицела): прямое «солнышко» влево, проверяет AerialFlipLeft, IsAerialFlip=True, высоту/дальность и снимок left_mid.png;
//  2. RightAimFlip (ПКМ+ЛКМ+D+Space): компактное сальто вправо, проверяет SideFlipRight, IsAerialFlip=False, стрельбу и дотяжку кистей IK;
//  3. AerialRightFire (старт D+Space без прицела -> огонь с середины прыжка): проверяет плавный подхват оружия и стрельбы посреди «солнышка»;
//  4. CoralFlip (CoralSiegeGun, ПКМ+ЛКМ+A+Space): компактное сальто с тяжёлым стволом и дотяжку обеих кистей IK;
//  5. DiagonalJump (W+A+Space): обычный прыжок не перехватывается сальто.
// Запуск в Play (после editor_play, editor_focus, set_autotick --enable true):
//     unity command run_script --file Tools/Unity/ProbeSideFlip.cs --project-path "E:\LAB\W10\Game Tactick"
public static class ProbeSideFlip
{
    const string ResultPath = "Temp/ProbeSideFlip.txt";
    const string ShotDir = "Temp/SideFlipShots";
    const string RunningKey = "ProbeSideFlip.running";
    const string ProgressKey = "ProbeSideFlip.progress";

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
            return "проба бокового сальто запущена";
        }
        return $"идёт: {SessionState.GetString(ProgressKey, "")}";
    }

    sealed class Runner
    {
        enum Phase { Settle, LeftFlip, Cooldown0, LeftLateFlip, Cooldown1, RightAimFlip, Cooldown2, AerialRightFire, Cooldown3, CoralFlip, Cooldown4, DiagonalJump, Done }

        readonly SurvivorShooter shooter;
        readonly SurvivorAcrobatics acrobatics;
        readonly ThirdPersonController controller;
        readonly StarterAssetsInputs input;
        readonly Animator animator;
        readonly Transform root;
        readonly StringBuilder log = new();

        Phase phase = Phase.Settle;
        float phaseStart;
        Vector3 startPos;
        float maxHeight;
        float maxLateral;
        bool sawLeftState;
        bool sawRightState;
        bool sawAerialRightState;
        bool sawCoralState;
        bool modeMatch;
        bool s010, s018, s027, s038, s048, s058;
        bool leftShotTaken;
        bool leftLateShotTaken;
        bool rightShotTaken;
        bool aerialFireShotTaken;
        bool coralShotTaken;
        string leftSpreadTrace = "";
        bool diagonalTriggeredFlip;
        int ammoBeforeFlip;
        float maxRightGripError;
        float maxLeftGripError;
        string maxGripDebug = "";
        string midDebug = "";
        readonly StringBuilder coralTrace = new();
        int coralFrames;

        string StateName(AnimatorStateInfo s)
        {
            foreach (var n in new[] { "Idle Walk Run Blend", "Aim Strafe", "InAir", "JumpStart", "JumpLand", "SideFlipLeft", "SideFlipRight", "AerialFlipLeft", "AerialFlipRight" })
                if (s.IsName(n)) return n;
            return s.shortNameHash.ToString();
        }
        Vector3 midViewport;
        Vector3 midRootPos;
        Vector3 midHipsPos;
        Vector3 midCamPos;
        Vector3 midCamFwd;
        Camera shotCam;

        public Runner()
        {
            shooter = UnityEngine.Object.FindObjectsByType<SurvivorShooter>().Single(s => !s.BotControlled);
            acrobatics = shooter.GetComponent<SurvivorAcrobatics>();
            controller = shooter.GetComponent<ThirdPersonController>();
            input = shooter.GetComponent<StarterAssetsInputs>();
            animator = shooter.GetComponent<Animator>();
            root = shooter.transform;
            Directory.CreateDirectory(ShotDir);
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
                        input.jump = false;
                        shooter.AimInput = false;
                        shooter.FireInput = false;
                        if (dt >= 0.4f && controller.Grounded)
                        {
                            StartFlipPhase(Phase.LeftFlip, Vector2.left, aimAndFire: false);
                        }
                        break;

                    case Phase.LeftFlip:
                        input.move = Vector2.left;
                        if (dt > 0.05f)
                            input.jump = false;
                        RecordSpreadSample(ref s010, 0.15f);
                        RecordSpreadSample(ref s018, 0.27f);
                        TrackFlipMetrics("AerialFlipLeft", expectAerial: true, ref sawLeftState, ref leftShotTaken, "left_mid.png", 0.40f);
                        if (dt > 0.35f && !acrobatics.IsFlipping && controller.Grounded)
                        {
                            log.AppendLine($"LeftFlip: lat={maxLateral:0.00}m, height={maxHeight:0.00}m, dur={dt:0.00}s, animState={sawLeftState}, aerialOk={modeMatch}, legs=({leftSpreadTrace.Trim()}), vp={midViewport:F2}, root={midRootPos:F2}, hips={midHipsPos:F2}, cam={midCamPos:F2}, fwd={midCamFwd:F2}");
                            StartPhase(Phase.Cooldown0);
                        }
                        else if (dt > 2.5f)
                            Fail("LeftFlip timeout");
                        break;

                    case Phase.Cooldown0:
                        input.move = Vector2.zero;
                        input.jump = false;
                        if (dt >= 0.45f && controller.Grounded)
                            StartFlipPhase(Phase.LeftLateFlip, Vector2.right, aimAndFire: false);
                        break;

                    case Phase.LeftLateFlip:
                        input.move = Vector2.right;
                        if (dt > 0.05f)
                            input.jump = false;
                        // Сначала собираем чистые углы без ReadPixels, чтобы не сдвигать Time.deltaTime; затем снимаем фазу догона на 0.72с.
                        RecordSpreadSample(ref s010, 0.15f);
                        RecordSpreadSample(ref s018, 0.27f);
                        RecordSpreadSample(ref s027, 0.40f);
                        RecordSpreadSample(ref s038, 0.57f);
                        TrackFlipMetrics("AerialFlipRight", expectAerial: true, ref sawLeftState, ref leftLateShotTaken, "aerial_late.png", 0.72f);
                        if (dt > 0.35f && !acrobatics.IsFlipping && controller.Grounded)
                        {
                            log.AppendLine($"AerialClockTrace: dur={dt:0.00}s, ({leftSpreadTrace.Trim()}), late={midDebug}");
                            StartPhase(Phase.Cooldown1);
                        }
                        else if (dt > 2.5f)
                            Fail("LeftLateFlip timeout");
                        break;

                    case Phase.Cooldown1:
                        input.move = Vector2.zero;
                        input.jump = false;
                        if (dt >= 0.45f && controller.Grounded)
                            StartFlipPhase(Phase.RightAimFlip, Vector2.right, aimAndFire: true);
                        break;

                    case Phase.RightAimFlip:
                        input.move = Vector2.right;
                        shooter.AimInput = true;
                        shooter.FireInput = true;
                        if (dt > 0.05f)
                            input.jump = false;
                        TrackFlipMetrics("SideFlipRight", expectAerial: false, ref sawRightState, ref rightShotTaken, "right_aim_mid.png", 0.35f);
                        TrackWeaponGrip();
                        if (dt > 0.35f && !acrobatics.IsFlipping && controller.Grounded)
                        {
                            int fired = ammoBeforeFlip - shooter.Ammo;
                            log.AppendLine($"RightAimFlip: lat={maxLateral:0.00}m, height={maxHeight:0.00}m, dur={dt:0.00}s, animState={sawRightState}, compactOk={modeMatch}, fired={fired}, R={maxRightGripError:0.000}m L={maxLeftGripError:0.000}m, {midDebug}, vp={midViewport:F2}, root={midRootPos:F2}, hips={midHipsPos:F2}, cam={midCamPos:F2}");
                            shooter.AimInput = false;
                            shooter.FireInput = false;
                            StartPhase(Phase.Cooldown2);
                        }
                        else if (dt > 2.5f)
                            Fail("RightAimFlip timeout");
                        break;

                    case Phase.Cooldown2:
                        input.move = Vector2.zero;
                        input.jump = false;
                        if (dt >= 0.45f && controller.Grounded)
                            StartFlipPhase(Phase.AerialRightFire, Vector2.right, aimAndFire: false);
                        break;

                    case Phase.AerialRightFire:
                        input.move = Vector2.right;
                        if (dt > 0.05f)
                            input.jump = false;
                        // Старт в открытом «солнышке», а в воздухе игрок начинает стрельбу как в Jedi Academy.
                        bool engageMidAir = dt >= 0.24f;
                        shooter.AimInput = engageMidAir;
                        shooter.FireInput = engageMidAir;
                        TrackFlipMetrics("AerialFlipRight", expectAerial: true, ref sawAerialRightState, ref aerialFireShotTaken, "aerial_fire_mid.png", 0.51f);
                        TrackWeaponGrip();
                        if (dt > 0.35f && !acrobatics.IsFlipping && controller.Grounded)
                        {
                            int fired = ammoBeforeFlip - shooter.Ammo;
                            log.AppendLine($"AerialRightFire: lat={maxLateral:0.00}m, height={maxHeight:0.00}m, dur={dt:0.00}s, animState={sawAerialRightState}, aerialOk={modeMatch}, fired={fired}, R={maxRightGripError:0.000}m L={maxLeftGripError:0.000}m, {midDebug}");
                            shooter.AimInput = false;
                            shooter.FireInput = false;
                            shooter.SetWeapon("CoralSiegeGun", Color.cyan);
                            StartPhase(Phase.Cooldown3);
                        }
                        else if (dt > 2.5f)
                            Fail("AerialRightFire timeout");
                        break;

                    case Phase.Cooldown3:
                        input.move = Vector2.zero;
                        input.jump = false;
                        if (dt >= 0.45f && controller.Grounded)
                        {
                            maxRightGripError = 0f;
                            maxLeftGripError = 0f;
                            maxGripDebug = "";
                            TrackWeaponGrip();
                            log.AppendLine($"CoralStandErr: R={maxRightGripError:0.000}m L={maxLeftGripError:0.000}m");
                            coralTrace.Clear();
                            coralFrames = 0;
                            sawCoralState = false;
                            coralShotTaken = false;
                            var st0 = animator.GetCurrentAnimatorStateInfo(0);
                            coralTrace.Append($"[pre:{StateName(st0)}@{st0.normalizedTime:0.00} tr={animator.IsInTransition(0)} nx={StateName(animator.GetNextAnimatorStateInfo(0))} aim={animator.GetBool("Aiming")} grd={animator.GetBool("Grounded")} jmp={animator.GetBool("Jump")} ff={animator.GetBool("FreeFall")} sf={animator.GetBool("SideFlipping")}]");
                            StartFlipPhase(Phase.CoralFlip, Vector2.left, aimAndFire: true);
                        }
                        break;

                    case Phase.CoralFlip:
                        if (coralFrames < 10)
                        {
                            var sc = animator.GetCurrentAnimatorStateInfo(0);
                            var sn = animator.GetNextAnimatorStateInfo(0);
                            coralTrace.Append($" f{coralFrames}(dt={dt:0.00}:{StateName(sc)}@{sc.normalizedTime:0.00}{(animator.IsInTransition(0) ? "->" + StateName(sn) : "")},trL={animator.GetBool("SideFlipLeft")},sf={animator.GetBool("SideFlipping")},flip={acrobatics.IsFlipping},Aim={animator.GetBool("Aiming")},J={animator.GetBool("Jump")},FF={animator.GetBool("FreeFall")},G={animator.GetBool("Grounded")})");
                            coralFrames++;
                        }
                        input.move = Vector2.left;
                        shooter.AimInput = true;
                        shooter.FireInput = true;
                        if (dt > 0.05f)
                            input.jump = false;
                        TrackFlipMetrics("SideFlipLeft", expectAerial: false, ref sawCoralState, ref coralShotTaken, "coral_flip_mid.png", 0.35f);
                        TrackWeaponGrip();
                        if (dt > 0.35f && !acrobatics.IsFlipping && controller.Grounded)
                        {
                            int fired = ammoBeforeFlip - shooter.Ammo;
                            log.AppendLine($"CoralFlip: lat={maxLateral:0.00}m, height={maxHeight:0.00}m, dur={dt:0.00}s, animState={sawCoralState}, compactOk={modeMatch}, fired={fired}, R={maxRightGripError:0.000}m L={maxLeftGripError:0.000}m ({maxGripDebug}), {midDebug}, vp={midViewport:F2}, root={midRootPos:F2}, hips={midHipsPos:F2}, cam={midCamPos:F2}");
                            log.AppendLine($"CoralTrace: {coralTrace}");
                            shooter.AimInput = false;
                            shooter.FireInput = false;
                            shooter.SetWeapon("ScrapRifle", Color.gray);
                            StartPhase(Phase.Cooldown4);
                        }
                        else if (dt > 2.5f)
                            Fail("CoralFlip timeout");
                        break;

                    case Phase.Cooldown4:
                        input.move = Vector2.zero;
                        input.jump = false;
                        if (dt >= 0.45f && controller.Grounded)
                        {
                            StartPhase(Phase.DiagonalJump);
                            diagonalTriggeredFlip = false;
                            input.move = new Vector2(-0.71f, 0.71f);
                            input.jump = true;
                        }
                        break;

                    case Phase.DiagonalJump:
                        input.move = new Vector2(-0.71f, 0.71f);
                        if (dt > 0.05f)
                            input.jump = false;
                        if (acrobatics.IsFlipping)
                            diagonalTriggeredFlip = true;
                        if (dt > 0.25f && controller.Grounded)
                        {
                            log.AppendLine($"DiagonalJump: flipTriggered={diagonalTriggeredFlip}");
                            Finish();
                        }
                        else if (dt > 2.0f)
                            Finish();
                        break;
                }
            }
            catch (Exception ex)
            {
                Fail(ex.ToString());
            }
        }

        void StartFlipPhase(Phase next, Vector2 move, bool aimAndFire)
        {
            StartPhase(next);
            startPos = root.position;
            maxHeight = 0f;
            maxLateral = 0f;
            maxRightGripError = 0f;
            maxLeftGripError = 0f;
            maxGripDebug = "";
            leftSpreadTrace = "";
            sawLeftState = false;
            s010 = s018 = s027 = s038 = s048 = s058 = false;
            leftShotTaken = false;
            leftLateShotTaken = false;
            modeMatch = true;
            ammoBeforeFlip = shooter.Ammo;
            shooter.AimInput = aimAndFire;
            shooter.FireInput = aimAndFire;
            input.move = move;
            input.jump = true;
        }

        void StartPhase(Phase next)
        {
            phase = next;
            phaseStart = Time.time;
            SessionState.SetString(ProgressKey, next.ToString());
        }

        void TrackFlipMetrics(string expectedState, bool expectAerial, ref bool sawState, ref bool shotTaken, string shotFile, float shotTime)
        {
            var delta = root.position - startPos;
            maxHeight = Mathf.Max(maxHeight, delta.y);
            delta.y = 0f;
            maxLateral = Mathf.Max(maxLateral, delta.magnitude);

            if (acrobatics.IsFlipping && acrobatics.IsAerialFlip != expectAerial)
                modeMatch = false;

            var st = animator.GetCurrentAnimatorStateInfo(0);
            if (st.IsName(expectedState))
                sawState = true;

            if (!shotTaken && Time.time - phaseStart >= shotTime)
            {
                shotTaken = true;
                var hips = animator.GetBoneTransform(HumanBodyBones.Hips).position;
                midRootPos = root.position;
                midHipsPos = hips;
                midCamPos = Camera.main.transform.position;
                midCamFwd = Camera.main.transform.forward;
                midViewport = Camera.main.WorldToViewportPoint(hips);
                midDebug = $"st={StateName(st)}@{st.normalizedTime:0.00} tr={animator.IsInTransition(0)} flip={acrobatics.IsFlipping}(aerial={acrobatics.IsAerialFlip},{acrobatics.FlipProgress:0.00},{acrobatics.FlipRollDegrees:0.0}d) grd={controller.Grounded} rel={shooter.Reloading}";
                if (expectedState == "AerialFlipLeft" || expectedState == "AerialFlipRight")
                    leftSpreadTrace += $"{shotTime:0.00}s:{MeasureLegSpreadDeg():0.0}d ";
                CaptureCloseShot(Path.Combine(ShotDir, shotFile));
                CaptureCameraShot(Camera.main, Path.Combine(ShotDir, "game_" + shotFile), 1280, 720);
            }
        }

        void RecordSpreadSample(ref bool taken, float sampleTime)
        {
            if (taken || Time.time - phaseStart < sampleTime)
                return;
            taken = true;
            var st = animator.GetCurrentAnimatorStateInfo(0);
            leftSpreadTrace += $"{sampleTime:0.00}s:{MeasureLegSpreadDeg():0.0}d@{st.normalizedTime:0.00} ";
        }

        float MeasureLegSpreadDeg()
        {
            var lHip = animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg).position;
            var rHip = animator.GetBoneTransform(HumanBodyBones.RightUpperLeg).position;
            var lFoot = animator.GetBoneTransform(HumanBodyBones.LeftFoot).position;
            var rFoot = animator.GetBoneTransform(HumanBodyBones.RightFoot).position;
            return Vector3.Angle((lFoot - lHip).normalized, (rFoot - rHip).normalized);
        }

        void TrackWeaponGrip()
        {
            var weapon = shooter.GetComponentInChildren<ShooterWeapon>();
            if (weapon == null)
                return;
            var rightPalm = animator.GetBoneTransform(HumanBodyBones.RightHand).position;
            var leftPalm = animator.GetBoneTransform(HumanBodyBones.LeftHand).position;
            float rErr = Vector3.Distance(rightPalm, weapon.RightHandGrip.position);
            float lErr = Vector3.Distance(leftPalm, weapon.LeftHandGrip.position);
            if (rErr > maxRightGripError || lErr > maxLeftGripError)
            {
                var st = animator.GetCurrentAnimatorStateInfo(0);
                maxGripDebug = $"dt={Time.time - phaseStart:0.00} st={StateName(st)}@{st.normalizedTime:0.00} flip={acrobatics.IsFlipping}({acrobatics.FlipRollDegrees:0.0}d) rel={shooter.Reloading}";
            }
            maxRightGripError = Mathf.Max(maxRightGripError, rErr);
            maxLeftGripError = Mathf.Max(maxLeftGripError, lErr);
        }

        void CaptureCloseShot(string path)
        {
            if (shotCam == null)
            {
                var go = new GameObject("ProbeSideFlipCamera");
                shotCam = go.AddComponent<Camera>();
                shotCam.fieldOfView = 45f;
                shotCam.enabled = false;
            }
            var hips = animator.GetBoneTransform(HumanBodyBones.Hips).position;
            var camFwd = Camera.main.transform.forward;
            camFwd.y = 0f;
            camFwd.Normalize();
            var camRight = Vector3.Cross(Vector3.up, camFwd).normalized;
            shotCam.transform.position = hips + camFwd * 2.5f + camRight * 0.6f + Vector3.up * 0.2f;
            shotCam.transform.LookAt(hips);
            CaptureCameraShot(shotCam, path, 900, 900);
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
            input.jump = false;
            shooter.AimInput = false;
            shooter.FireInput = false;
            if (shotCam != null)
                UnityEngine.Object.Destroy(shotCam.gameObject);
        }
    }
}
