using System;
using System.Collections;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;

// Редактор лица в Play (сцена Base): открывает окно снаряжения и страницу лица, проходит разделы, готовые лица,
// крайние и случайное, закрывает страницу и проверяет, что лицо записано. Профиль изолирован (Profile.BeginProbe).
// Снимки и отчёт — Temp/FaceShots, последняя строка report.txt — PASS или ошибка.
// Перед запуском: editor.playmode start, editor focus, editor set_auto_tick --enabled true.
//     unity command script run --file Tools/Unity/ProbeFace.cs [--args "[\"presets\"]"]
// Режимы: "" — разделы и сохранение, "presets" — готовые лица, "extremes" — все ползунки раздела на краю,
// "helmet" — шлемы и глаза, "blink" — моргание по долям, "idle" — 40 кадров живого лица за 20 с,
// "mouth" — высота рта и форма губ на краях, прокрутка панели и положения рта из раздумья на разных лицах, "lashes" — ресницы вблизи с трёх сторон, глаза открыты
// и закрыты, приоткрытый рот и окно снаряжения издали, "head" — движения шеи и головы в покое: снимки и углы
// по кадрам в head.csv.
// Мимика покоя (FaceIdle) в остальных режимах выключена, чтобы снимки не зависели от случая.
public static class ProbeFace
{
    const string Folder = "Temp/FaceShots/";
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    public static string Main(string mode = "")
    {
        Application.runInBackground = true;
        if (!Application.isPlaying)
            return "нужен Play Mode (Base)";
        Directory.CreateDirectory(Folder);
        File.Delete(Folder + "report.txt");
        var screen = UnityEngine.Object.FindAnyObjectByType<EquipmentScreen>();
        var data = JsonUtility.FromJson<Profile.Data>(JsonUtility.ToJson(Profile.Current));
        data.face = new FaceLook();
        string saved = "";
        Profile.BeginProbe("ProbeFace", data, json => saved = json);
        screen.StartCoroutine(Guard(Run(screen, mode, () => saved)));
        return "проба лица запущена";
    }

    static IEnumerator Guard(IEnumerator steps)
    {
        string result = "PASS";
        while (true)
        {
            try
            {
                if (!steps.MoveNext())
                    break;
            }
            catch (Exception e)
            {
                result = "FAIL " + e;
                break;
            }
            yield return steps.Current;
        }
        UnityEngine.Object.FindAnyObjectByType<FaceIdle>().enabled = true;
        Profile.EndProbe("ProbeFace");
        File.AppendAllText(Folder + "report.txt", result + "\n");
    }

    static IEnumerator Run(EquipmentScreen screen, string mode, Func<string> saved)
    {
        UnityEngine.Object.FindAnyObjectByType<FaceIdle>().enabled = mode is "idle" or "head";
        object Call(string name, params object[] args) => typeof(EquipmentScreen).GetMethod(name, Private).Invoke(screen, args);
        var section = typeof(EquipmentScreen).GetNestedType("FaceSection", BindingFlags.NonPublic);
        var face = UnityEngine.Object.FindAnyObjectByType<CharacterFace>();
        var worn = face.GetComponent<WornGear>();
        face.Show(Profile.Current.face);
        Call("Open");
        yield return new WaitForSecondsRealtime(1.4f);
        if (mode == "")
        {
            yield return Shot("0_window");
        }
        if (mode == "head")
        {
            // Поворот шеи и головы относительно тела каждый кадр 24 с, снимки раз в 1,2 с: сначала окно, потом крупный план
            var animator = face.GetComponent<Animator>();
            var neck = animator.GetBoneTransform(HumanBodyBones.Neck);
            var skull = animator.GetBoneTransform(HumanBodyBones.Head);
            var log = new System.Text.StringBuilder("t;neckYaw;neckPitch;neckRoll;headYaw;headPitch;headRoll;eyeYaw;eyePitch\n");
            Quaternion neckRest = default, headRest = default;
            var eye = (Transform)typeof(CharacterFace).GetField("leftEye", Private).GetValue(face);
            var turn = (Quaternion)typeof(CharacterFace).GetField("leftTurn", Private).GetValue(face);
            float start = Time.time, nextShot = start;
            for (int i = 0; Time.time - start < 24f; i++)
            {
                if (Time.time - start > 12f && !(bool)typeof(EquipmentScreen).GetProperty("FaceOpen", Private).GetValue(screen))
                    Call("OpenFace");
                yield return new WaitForEndOfFrame();
                var back = Quaternion.Inverse(face.transform.rotation);
                Quaternion n = back * neck.rotation, h = back * skull.rotation;
                if (i == 0)
                    (neckRest, headRest) = (n, h);
                static Vector3 Angles(Quaternion q)
                {
                    var e = q.eulerAngles;
                    return new Vector3(Mathf.DeltaAngle(0f, e.x), Mathf.DeltaAngle(0f, e.y), Mathf.DeltaAngle(0f, e.z));
                }
                Vector3 a = Angles(n * Quaternion.Inverse(neckRest)), b = Angles(h * Quaternion.Inverse(headRest)), c = Angles(Quaternion.Inverse(turn) * eye.localRotation);
                log.AppendLine(FormattableString.Invariant($"{Time.time - start:F3};{a.y:F2};{a.x:F2};{a.z:F2};{b.y:F2};{b.x:F2};{b.z:F2};{c.y:F2};{c.x:F2}"));
                if (Time.time >= nextShot)
                {
                    nextShot += 1.2f;
                    yield return Shot($"head_{Mathf.RoundToInt((Time.time - start) * 10f):000}");
                }
            }
            File.WriteAllText(Folder + "head.csv", log.ToString());
            Call("CloseFace");
            Call("Close");
            yield return new WaitForSecondsRealtime(1f);
            yield break;
        }
        if (mode == "helmet")
        {
            foreach (var kind in new[] { GearKind.AtlantisHead, GearKind.SunHead })
            {
                worn.Show(new System.Collections.Generic.Dictionary<string, Color> { [Gear.Model(kind)] = Color.white });
                ((OutfitPreview)typeof(EquipmentScreen).GetField("preview", Private).GetValue(screen)).Focus(GearSlot.Head);
                yield return new WaitForSecondsRealtime(0.9f);
                yield return Shot("helmet_" + kind);
            }
            Gear.Dress(worn, Profile.Worn(), changeWeapon: false);
            Call("Close");
            yield return new WaitForSecondsRealtime(1f);
            yield break;
        }
        Call("OpenFace");
        yield return new WaitForSecondsRealtime(1f);
        switch (mode)
        {
            case "":
                foreach (var value in Enum.GetValues(section))
                {
                    Call("SelectSection", value);
                    yield return new WaitForSecondsRealtime(0.8f);
                    yield return Shot("1_" + value);
                }
                Call("Change", new Action<FaceLook>(look => FacePresets.Apply(6, look)));
                Call("CloseFace");
                yield return new WaitForSecondsRealtime(0.9f);
                yield return Shot("2_closed");
                var back = JsonUtility.FromJson<Profile.Data>(saved());
                if (back.face.eyeColor != 9 || Mathf.Abs(back.face[FaceShape.LowerLip] - 0.75f) > 1e-4f)
                    throw new InvalidOperationException("лицо не записано в профиль");
                break;
            case "presets":
                for (int i = 0; i < FacePresets.Count; i++)
                {
                    int index = i;
                    Call("Change", new Action<FaceLook>(look => FacePresets.Apply(index, look)));
                    yield return new WaitForSecondsRealtime(0.15f);
                    yield return Shot("preset_" + i);
                }
                for (int i = 0; i < 4; i++)
                {
                    face.Show(FaceLook.Random());
                    yield return new WaitForSecondsRealtime(0.15f);
                    yield return Shot("random_" + i);
                }
                break;
            case "extremes":
                foreach (float edge in new[] { -1f, 1f })
                {
                    var look = new FaceLook();
                    for (int i = 0; i < FaceLook.ShapeCount; i++)
                        look.shapes[i] = edge;
                    look.browHeight = look.browSpacing = look.browTilt = look.browThickness = edge;
                    face.Show(look);
                    yield return new WaitForSecondsRealtime(0.15f);
                    yield return Shot("all_" + (edge > 0 ? "max" : "min"));
                }
                break;
            case "idle":
                for (int i = 0; i < 40; i++)
                {
                    yield return new WaitForSecondsRealtime(0.45f);
                    yield return Shot($"idle_{i:00}");
                }
                break;
            case "lashes":
                var preview = typeof(EquipmentScreen).GetField("preview", Private).GetValue(screen);
                var yaw = typeof(OutfitPreview).GetField("yaw", Private);
                Call("SelectSection", Enum.ToObject(section, 1));
                yield return new WaitForSecondsRealtime(0.8f);
                float front = (float)yaw.GetValue(preview);
                foreach (float turn in new[] { 0f, 45f, 85f })
                {
                    yaw.SetValue(preview, front + turn);
                    foreach (float closed in new[] { 0f, 1f })
                    {
                        face.Express(FaceExpression.BlinkL, closed);
                        face.Express(FaceExpression.BlinkR, closed);
                        yield return new WaitForSecondsRealtime(0.5f);
                        yield return Shot($"lashes_{turn:00}_{closed}");
                    }
                }
                yaw.SetValue(preview, front);
                face.Express(FaceExpression.BlinkL, 0f);
                face.Express(FaceExpression.BlinkR, 0f);
                Call("SelectSection", Enum.ToObject(section, 5));
                foreach (float open in new[] { 0.08f, 0.16f, 0.5f })
                {
                    face.Express(FaceExpression.JawOpen, open);
                    yield return new WaitForSecondsRealtime(0.8f);
                    yield return Shot($"lashes_jaw_{open}");
                }
                face.Express(FaceExpression.JawOpen, 0f);
                Call("CloseFace");
                yield return new WaitForSecondsRealtime(1f);
                yield return Shot("lashes_window");
                Call("OpenFace");
                break;
            case "mouth":
                Call("SelectSection", Enum.ToObject(section, 5));
                yield return new WaitForSecondsRealtime(0.8f);
                foreach (var shape in new[] { FaceShape.MouthSize, FaceShape.LipBow, FaceShape.LipSides, FaceShape.LipLine })
                    foreach (float size in new[] { -1f, 1f, 0f })
                    {
                        Call("Change", new Action<FaceLook>(look => look[shape] = size));
                        yield return new WaitForSecondsRealtime(0.1f);
                        if (size != 0f)
                            yield return Shot($"mouth_{shape}_{size}");
                    }
                var scroll = (UnityEngine.UI.ScrollRect)typeof(EquipmentScreen).GetField("faceScroll", Private).GetValue(screen);
                scroll.verticalNormalizedPosition = 0f;
                yield return null;
                yield return Shot("mouth_scrolled");
                foreach (float edge in new[] { 0f, -1f, 1f })
                {
                    var look = new FaceLook();
                    for (int i = 0; i < FaceLook.ShapeCount; i++)
                        look.shapes[i] = edge;
                    face.Show(look);
                    foreach (var (name, side, pucker, shrug, press) in new[]
                    {
                        ("0rest", 0f, 0f, 0f, 0f), ("1left", -0.95f, 0.45f, 0f, 0f), ("2right", 0.8f, 0f, 0f, 0.55f),
                        ("3pucker", 0f, 0.85f, 0f, 0f), ("4shrug", 0f, 0f, 0.85f, 0.45f), ("5press", 0f, 0f, 0f, 0.95f)
                    })
                    {
                        face.Express(FaceExpression.MouthSide, side);
                        face.Express(FaceExpression.Pucker, pucker);
                        face.Express(FaceExpression.LipShrug, shrug);
                        face.Express(FaceExpression.LipPress, press);
                        yield return null;
                        yield return Shot($"mouth_{edge}_{name}");
                    }
                }
                foreach (var kind in new[] { FaceExpression.MouthSide, FaceExpression.Pucker, FaceExpression.LipShrug, FaceExpression.LipPress })
                    face.Express(kind, 0f);
                break;
            case "blink":
                Call("SelectSection", Enum.ToObject(section, 1));
                yield return new WaitForSecondsRealtime(0.8f);
                foreach (float open in new[] { 0f, 1f, -1f })
                {
                    var look = new FaceLook { [FaceShape.EyeOpen] = open, [FaceShape.EyeSize] = open };
                    face.Show(look);
                    foreach (float closed in new[] { 0f, 0.5f, 1f })
                    {
                        face.Express(FaceExpression.BlinkL, closed);
                        face.Express(FaceExpression.BlinkR, closed);
                        yield return null;
                        yield return Shot($"blink_{open}_{closed}");
                    }
                }
                face.Express(FaceExpression.BlinkL, 0f);
                face.Express(FaceExpression.BlinkR, 0f);
                break;
        }
        if (mode != "")
            Call("CloseFace");
        Call("Close");
        yield return new WaitForSecondsRealtime(1.2f);
        if (LoopGui.ModalOpen)
            throw new InvalidOperationException("окно не закрылось");
        face.Show(Profile.Current.face);
    }

    static IEnumerator Shot(string name)
    {
        yield return new WaitForEndOfFrame();
        var texture = ScreenCapture.CaptureScreenshotAsTexture();
        File.WriteAllBytes(Folder + name + ".png", texture.EncodeToPNG());
        UnityEngine.Object.Destroy(texture);
    }
}
