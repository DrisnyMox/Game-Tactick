using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEngine;

// Причёски в Play (Base): окно снаряжения, страница лица. Профиль изолирован (Profile.BeginProbe).
// Снимки и отчёт — Temp/HairShots, последняя строка report.txt — PASS или ошибка.
// Перед запуском: editor.playmode start, editor focus, editor set_auto_tick --enabled true.
//     unity command script run --file Tools/Unity/ProbeHair.cs [--args "[\"sides\"]"]
// Режимы (каждый — секунд 10–30): "" — раздел «Волосы», сохранение и чтение старого сохранения без причёски,
// "sides" — каждая причёска с четырёх сторон, "colors" — все цвета, "faces" — волосы на крайних лицах,
// "helmet" — шлемы, "sway" — рывок головы и бег: кадры и отклонение концов прядей в sway.csv, "bones" — четыре кости
// на вершину при качестве Mobile (skinWeights 2): пряди согнуты рукой, с двумя костями каре
// угловатее, но рваться не должно.
// "raid" — уйти в вылазку с хвостами, профиль остаётся изолированным до выхода из Play; когда карта готова, "run" —
// бег, прыжок и остановка с камеры игрока (хвосты, затем каре), "feel" — то же без снимков при ровных 60 кадрах:
// насколько плавно ходят концы прядей (feel.csv, итог в report.txt).
public static class ProbeHair
{
    const string Folder = "Temp/HairShots/";
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    public static string Main(string mode = "")
    {
        Application.runInBackground = true;
        if (!Application.isPlaying)
            return "нужен Play Mode (Base)";
        Directory.CreateDirectory(Folder);
        File.Delete(Folder + "report.txt");
        if (mode == "raid")
        {
            var trip = JsonUtility.FromJson<Profile.Data>(JsonUtility.ToJson(Profile.Current));
            trip.face = new FaceLook { hair = 5 };
            Profile.BeginProbe("ProbeHairRaid", trip, _ => { });
            // Одна и та же карта: замеры до и после правки сравнимы
            UnityEngine.Random.InitState(7);
            RaidDirector.Depart(ArenaShape.Island);
            return "вылазка";
        }
        if (mode is "run" or "feel")
        {
            if (!RaidDirector.Current || !RaidDirector.Current.IsPlaying)
                return "вылазка ещё не началась";
            RaidDirector.Current.StartCoroutine(Guard(mode == "run" ? RunRaid() : Feel()));
            return "проба бега запущена";
        }
        var screen = UnityEngine.Object.FindAnyObjectByType<EquipmentScreen>();
        var data = JsonUtility.FromJson<Profile.Data>(JsonUtility.ToJson(Profile.Current));
        data.face = new FaceLook();
        string saved = "";
        Profile.BeginProbe("ProbeHair", data, json => saved = json);
        screen.StartCoroutine(Guard(Run(screen, mode, () => saved)));
        return "проба причёсок запущена";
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
        Time.captureFramerate = 0;
        if (Profile.ActiveProbe == "ProbeHair")
        {
            UnityEngine.Object.FindAnyObjectByType<FaceIdle>().enabled = true;
            Profile.EndProbe("ProbeHair");
        }
        File.AppendAllText(Folder + "report.txt", result + "\n");
    }

    static IEnumerator Run(EquipmentScreen screen, string mode, Func<string> saved)
    {
        UnityEngine.Object.FindAnyObjectByType<FaceIdle>().enabled = false;
        object Call(string name, params object[] args) => typeof(EquipmentScreen).GetMethod(name, Private).Invoke(screen, args);
        void Change(Action<FaceLook> edit) => Call("Change", edit);
        var section = typeof(EquipmentScreen).GetNestedType("FaceSection", BindingFlags.NonPublic);
        var face = UnityEngine.Object.FindAnyObjectByType<CharacterFace>();
        var worn = face.GetComponent<WornGear>();
        var animator = face.GetComponent<Animator>();
        var preview = (OutfitPreview)typeof(EquipmentScreen).GetField("preview", Private).GetValue(screen);
        var yaw = typeof(OutfitPreview).GetField("yaw", Private);
        face.Show(Profile.Current.face);
        Call("Open");
        yield return new WaitForSecondsRealtime(1.2f);

        if (mode == "helmet")
        {
            foreach (var kind in new[] { GearKind.AtlantisHead, GearKind.SunHead })
                for (int hair = 1; hair < FaceLook.HairNames.Length; hair += 2)
                {
                    face.Show(new FaceLook { hair = hair });
                    worn.Show(new Dictionary<string, Color> { [Gear.Model(kind)] = Color.white, ["NomadChest"] = Color.white });
                    preview.Focus(GearSlot.Head);
                    yield return new WaitForSecondsRealtime(0.6f);
                    if (face.GetComponentsInChildren<HairSway>().Length != 0)
                        throw new InvalidOperationException($"волосы {hair} видны под {kind}");
                    yield return Shot($"helmet_{kind}_{hair}");
                }
            worn.Show(new Dictionary<string, Color> { ["NomadChest"] = Color.white });
            yield return new WaitForSecondsRealtime(0.3f);
            if (face.GetComponentsInChildren<HairSway>().Length != 1)
                throw new InvalidOperationException("шлем снят, а волос нет");
            yield return Shot("helmet_off");
            Gear.Dress(worn, Profile.Worn(), changeWeapon: false);
            Call("Close");
            yield return new WaitForSecondsRealtime(1f);
            yield break;
        }

        Call("OpenFace");
        Call("SelectSection", Enum.ToObject(section, 6));
        yield return new WaitForSecondsRealtime(0.8f);
        float front = (float)yaw.GetValue(preview);
        switch (mode)
        {
            case "":
                yield return Shot("0_section");
                Change(look => (look.hair, look.hairColor) = (5, 4));
                yield return new WaitForSecondsRealtime(0.4f);
                yield return Shot("0_picked");
                Call("CloseFace");
                yield return new WaitForSecondsRealtime(0.8f);
                yield return Shot("0_closed");
                var back = JsonUtility.FromJson<Profile.Data>(saved()).face;
                if (back.hair != 5 || back.hairColor != 4)
                    throw new InvalidOperationException($"в профиле причёска {back.hair}, цвет {back.hairColor}");
                // Сохранение, сделанное до причёсок
                var before = JsonUtility.FromJson<Profile.Data>("{\"face\":{\"shapes\":[0.5],\"eyeColor\":3,\"lipColor\":2}}").face;
                before.Fit();
                if (before.hair != 1 || before.hairColor != 0 || before.eyeColor != 3 || before.shapes[0] != 0.5f)
                    throw new InvalidOperationException($"старое сохранение: причёска {before.hair}, глаза {before.eyeColor}");
                break;
            case "sides":
                for (int hair = 1; hair < FaceLook.HairNames.Length; hair++)
                {
                    int index = hair;
                    Change(look => look.hair = index);
                    foreach (float turn in new[] { 0f, 60f, 130f, 180f, -90f })
                    {
                        yaw.SetValue(preview, front + turn);
                        yield return new WaitForSecondsRealtime(0.25f);
                        yield return Shot($"side_{hair}_{(turn + 360f) % 360f:000}");
                    }
                }
                break;
            case "colors":
                for (int color = 0; color < FaceLook.HairColors.Length; color++)
                {
                    int index = color;
                    Change(look => (look.hair, look.hairColor) = (1 + index % 5, index));
                    yield return new WaitForSecondsRealtime(0.2f);
                    yield return Shot($"color_{color}");
                }
                break;
            case "faces":
                foreach (int hair in new[] { 2, 4, 5 })
                    foreach (float edge in new[] { 1f, -1f })
                    {
                        var look = new FaceLook { hair = hair };
                        for (int i = 0; i < FaceLook.ShapeCount; i++)
                            look.shapes[i] = edge;
                        face.Show(look);
                        foreach (float turn in new[] { 0f, 55f })
                        {
                            yaw.SetValue(preview, front + turn);
                            yield return new WaitForSecondsRealtime(0.2f);
                            yield return Shot($"face_{hair}_{(edge > 0f ? "max" : "min")}_{turn:00}");
                        }
                    }
                break;
            case "bones":
                // Динамика выключена, первые кости прядей отклонены: иначе кадры отличались бы сами по себе
                var still = face.GetComponentInChildren<HairSway>();
                still.enabled = false;
                yaw.SetValue(preview, front + 130f);
                yield return new WaitForSecondsRealtime(0.6f);
                var skin = still.GetComponent<SkinnedMeshRenderer>();
                int number = 0;
                foreach (var bone in skin.bones.Where(b => b.name.EndsWith("_0")))
                    bone.localRotation *= Quaternion.Euler(0f, 0f, number++ % 2 == 0 ? 25f : -10f);
                var weights = QualitySettings.skinWeights;
                foreach (var count in new[] { SkinWeights.FourBones, SkinWeights.TwoBones })
                {
                    QualitySettings.skinWeights = count;
                    yield return new WaitForSecondsRealtime(0.2f);
                    var baked = new Mesh();
                    skin.BakeMesh(baked);
                    File.AppendAllText(Folder + "report.txt", $"{count}: сумма {baked.vertices.Sum(v => v.x + v.y * 3f + v.z * 7f):F4}\n");
                    UnityEngine.Object.Destroy(baked);
                    yield return Shot($"bones_{(int)count}");
                }
                QualitySettings.skinWeights = weights;
                still.enabled = true;
                break;
            case "sway":
                // Игрока ведём сами: поворот рывком, потом бег и остановка. Концы прядей — относительно головы
                var player = face.transform;
                var (place, facing) = (player.position, player.rotation);
                var log = new StringBuilder("hair;t;move;swayMax;swayMean\n");
                // Снимки не сбивают шаг времени
                Time.captureFramerate = 60;
                foreach (int hair in new[] { 1, 3, 5 })
                {
                    int index = hair;
                    player.SetPositionAndRotation(place, facing);
                    Change(look => look.hair = index);
                    yaw.SetValue(preview, front + 130f);
                    yield return new WaitForSecondsRealtime(0.8f);
                    var sway = face.GetComponentInChildren<HairSway>();
                    var head = animator.GetBoneTransform(HumanBodyBones.Head);
                    var to = (Vector3[])typeof(HairSway).GetField("to", Private).GetValue(sway);
                    var at = (Vector3[])typeof(HairSway).GetField("position", Private).GetValue(sway);
                    float start = Time.time, shot = 0f;
                    while (Time.time - start < 3.2f)
                    {
                        float t = Time.time - start;
                        // 0,3 с — поворот на 70°, 1–2 с — покачивание вперёд-назад, как на бегу, дальше покой
                        float turn = 70f * Mathf.SmoothStep(0f, 1f, t / 0.3f);
                        float move = t is > 1f and < 2f ? Mathf.Sin((t - 1f) * Mathf.PI * 4f) * 0.12f : 0f;
                        player.SetPositionAndRotation(place + facing * Vector3.forward * move, facing * Quaternion.Euler(0f, turn, 0f));
                        yield return new WaitForEndOfFrame();
                        float worst = to.Select((p, i) => Vector3.Distance(p, at[i])).Max();
                        if (float.IsNaN(worst) || worst > 0.4f)
                            throw new InvalidOperationException($"прядь улетела: {worst} м");
                        log.AppendLine(FormattableString.Invariant($"{hair};{t:F3};{move:F3};{worst:F4};{to.Select((p, i) => Vector3.Distance(p, at[i])).Average():F4}"));
                        if (t >= shot)
                        {
                            yield return Shot($"sway_{hair}_{Mathf.RoundToInt(t * 100f):000}");
                            shot = t + (t < 0.6f ? 0.1f : 0.28f);
                        }
                    }
                }
                Time.captureFramerate = 0;
                player.SetPositionAndRotation(place, facing);
                File.WriteAllText(Folder + "sway.csv", log.ToString());
                break;
        }
        if (mode != "")
            Call("CloseFace");
        Call("Close");
        yield return new WaitForSecondsRealtime(1.2f);
        face.Show(Profile.Current.face);
    }

    static IEnumerator RunRaid()
    {
        var face = UnityEngine.Object.FindAnyObjectByType<CharacterFace>();
        var input = face.GetComponent<StarterAssets.StarterAssetsInputs>();
        // Шлем из комплекта прячет волосы
        face.GetComponent<WornGear>().Show(new Dictionary<string, Color> { ["NomadChest"] = Color.white, ["NomadPants"] = Color.white, ["NomadBoots"] = Color.white });
        foreach (int hair in new[] { 5, 1 })
        {
            face.Show(new FaceLook { hair = hair });
            yield return new WaitForSeconds(0.6f);
            yield return Shot($"raid_{hair}_0stand");
            input.sprint = true;
            float start = Time.time, next = 0.25f;
            bool jumped = false;
            for (int i = 1; Time.time - start < 2.4f;)
            {
                float t = Time.time - start;
                // Вперёд, потом вбок: хвосты должны отлететь в другую сторону
                input.move = t < 1.2f ? Vector2.up : t < 1.9f ? new Vector2(hair == 5 ? 1f : -1f, 0f) : Vector2.zero;
                if (t > 0.7f && !jumped)
                    input.jump = jumped = true;
                if (t >= next)
                {
                    yield return Shot($"raid_{hair}_{i++}");
                    next = t + 0.25f;
                }
                yield return null;
            }
            (input.move, input.sprint) = (Vector2.zero, false);
        }
    }

    static IEnumerator Feel()
    {
        var face = UnityEngine.Object.FindAnyObjectByType<CharacterFace>();
        var input = face.GetComponent<StarterAssets.StarterAssetsInputs>();
        var head = face.GetComponent<Animator>().GetBoneTransform(HumanBodyBones.Head);
        face.GetComponent<WornGear>().Show(new Dictionary<string, Color> { ["NomadPants"] = Color.white, ["NomadBoots"] = Color.white });
        var place = face.transform.position;
        var log = new StringBuilder("hair;t;move;x;y;z\n");
        Time.captureFramerate = 60;
        foreach (int hair in new[] { 5, 1 })
        {
            var body = face.GetComponent<CharacterController>();
            body.enabled = false;
            face.transform.position = place;
            body.enabled = true;
            face.Show(new FaceLook { hair = hair });
            for (int i = 0; i < 60; i++)
                yield return null;
            var sway = face.GetComponentInChildren<HairSway>();
            var bones = sway.GetComponent<SkinnedMeshRenderer>().bones;
            // Конец одного хвоста или задней пряди каре
            var end = bones.Last(b => b.name.StartsWith(hair == 5 ? "Hair05_TailL" : "Hair01_Lock1"));
            var path = new List<Vector3>();
            for (int i = 0; i < 270; i++)
            {
                float t = i / 60f;
                // Стоит, бежит вперёд, резко вбок, встал
                input.sprint = t is > 0.3f and < 2.4f;
                input.move = t is > 0.3f and < 1.6f ? Vector2.up : t is >= 1.6f and < 2.4f ? Vector2.right : Vector2.zero;
                yield return new WaitForEndOfFrame();
                var at = head.InverseTransformPoint(end.position + end.rotation * Vector3.up * 0.04f) * head.lossyScale.x;
                path.Add(at);
                log.AppendLine(FormattableString.Invariant($"{hair};{t:F3};{input.move.x + input.move.y:F0};{at.x:F4};{at.y:F4};{at.z:F4}"));
            }
            string Part(string name, int from, int to)
            {
                float speed = 0f, jerk = 0f, reach = 0f;
                int turns = 0;
                for (int i = from + 2; i < to; i++)
                {
                    Vector3 a = path[i - 1] - path[i - 2], b = path[i] - path[i - 1];
                    speed += b.magnitude * 60f;
                    jerk += (b - a).magnitude * 3600f;
                    if (Vector3.Dot(a, b) < 0f && b.magnitude > 2e-4f)
                        turns++;
                    reach = Mathf.Max(reach, Vector3.Distance(path[i], path[0]));
                }
                int n = to - from - 2;
                return FormattableString.Invariant($"{name}: размах {reach * 100f:F1} см, скорость {speed / n:F2} м/с, рывок {jerk / n:F1} м/с², разворотов в секунду {turns * 60f / n:F1}; ");
            }
            File.AppendAllText(Folder + "report.txt", $"причёска {hair} — " + Part("бег", 18, 144) + Part("встал", 150, 270) + "\n");
        }
        Time.captureFramerate = 0;
        File.WriteAllText(Folder + "feel.csv", log.ToString());
    }

    static IEnumerator Shot(string name)
    {
        yield return new WaitForEndOfFrame();
        var texture = ScreenCapture.CaptureScreenshotAsTexture();
        File.WriteAllBytes(Folder + name + ".png", texture.EncodeToPNG());
        UnityEngine.Object.Destroy(texture);
    }
}
