using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

// Play Mode, сцена с деревьями (Raid). Звук удара ствола о землю (VoxelFragment.PlayImpact, VoxelArena.TryPlayFragmentImpact).
// Срезает по очереди ближайшие к камере деревья над пеньком, толкает ствол вбок и пишет в Temp/TreeFallAudio.txt
// решения игры по каждому касанию ствола (VoxelArena.TimberAudioLog) и позу ствола каждые 0,25 с.
// Первый запуск начинает, следующие печатают запись; после строки «КОНЕЦ» запуск печатает итог и стирает запись.
// Запуск: unity command run_script --file Tools/Unity/ProbeTreeFallAudio.cs
public static class ProbeTreeFallAudio
{
    const string LogPath = "Temp/TreeFallAudio.txt";
    const int Trees = 12;
    const float MinDistance = 6f, MaxDistance = 15f, TreeTime = 7f;
    const BindingFlags F = BindingFlags.Instance | BindingFlags.NonPublic;

    public static string Main()
    {
        if (!Application.isPlaying) throw new InvalidOperationException("Нужен Play Mode");
        Application.runInBackground = true;
        if (File.Exists(LogPath))
        {
            string text = File.ReadAllText(LogPath);
            if (text.Contains("КОНЕЦ")) File.Delete(LogPath);
            return Summary(text) + text;
        }
        return Start();
    }

    static string Start()
    {
        var arena = UnityEngine.Object.FindAnyObjectByType<VoxelArena>();
        var camera = Camera.main.transform.position;
        var trees = FindTrees(arena, camera);
        File.WriteAllText(LogPath, $"сцена {UnityEngine.SceneManagement.SceneManager.GetActiveScene().name}, деревьев рядом {trees.Count}\n");
        void Log(string line) => File.AppendAllText(LogPath, line + "\n");
        var field = typeof(VoxelArena).GetField("TimberAudioLog", F);
        field.SetValue(arena, (Action<string>)Log);

        var loudness = new Loudness(arena);
        int index = -1;
        float next = 0f;
        Rigidbody trunk = null;
        float3 treeVoxel = default;
        Vector3 push = default;
        float pushAt = 0f, nextPose = 0f;
        void Tick()
        {
            if (!Application.isPlaying)
            {
                EditorApplication.update -= Tick;
                return;
            }
            float now = Time.time;
            loudness.Measure(now);
            if (trunk == null && index >= 0 && now < next)
            {
                // Ствол появляется после джобы опоры: ищем тело, в котором лежит срезанное дерево
                var top = arena.VoxelToWorld(treeVoxel + new float3(0.5f, 6f, 0.5f));
                foreach (var piece in UnityEngine.Object.FindObjectsByType<VoxelFragment>())
                {
                    var body = piece.GetComponent<Rigidbody>();
                    if (!(bool)typeof(VoxelFragment).GetField("hasHeavyTimber", F).GetValue(piece)) continue;
                    var flat = body.worldCenterOfMass - top;
                    flat.y = 0f;
                    if (flat.magnitude > 2.5f) continue;
                    // Срезанный ствол ещё стоит: рядом может лежать ствол, упавший раньше
                    var standing = body.rotation * (Vector3)typeof(VoxelFragment).GetField("timberAxis", F).GetValue(piece);
                    if (Mathf.Abs(standing.y) < 0.9f) continue;
                    trunk = body;
                    pushAt = now;
                    // Толчок как от выстрела: верх ствола получает около 1 м/с
                    body.AddForceAtPosition(push * body.mass * 0.5f, body.worldCenterOfMass + Vector3.up * 2f, ForceMode.Impulse);
                    Log($"{now:F2} ствол найден: {body.mass:F0} кг, центр масс на {body.worldCenterOfMass.y - top.y:F1} м от отметки 6 вокселей");
                    break;
                }
            }
            if (trunk != null && now >= nextPose && now - pushAt < 4f)
            {
                nextPose = now + 0.25f;
                var piece = trunk.GetComponent<VoxelFragment>();
                var axis = trunk.rotation * (Vector3)typeof(VoxelFragment).GetField("timberAxis", F).GetValue(piece);
                // Ствол встал на пенёк и не падает: толкаем ещё раз, сильнее
                if (now - pushAt > 1.5f && now - pushAt < 1.8f && Mathf.Abs(axis.y) > 0.99f && trunk.angularVelocity.magnitude < 0.05f)
                {
                    trunk.AddForceAtPosition(push * trunk.mass * 1.5f, trunk.worldCenterOfMass + Vector3.up * 2f, ForceMode.Impulse);
                    Log($"{now:F2} ствол стоит, толчок сильнее");
                }
                Log($"{now:F2}   поза: наклон {Mathf.Asin(Mathf.Clamp01(Mathf.Abs(axis.y))) * Mathf.Rad2Deg:F0}°, " +
                    $"центр масс {trunk.worldCenterOfMass.y:F2} м, скорость {trunk.linearVelocity.magnitude:F1} м/с, вращение {trunk.angularVelocity.magnitude:F1} рад/с" +
                    $"{(trunk.gameObject.activeInHierarchy ? "" : ", тело в пуле")}");
            }
            if (now < next) return;
            index++;
            trunk = null;
            if (index >= trees.Count)
            {
                field.SetValue(arena, null);
                Log(loudness.Report());
                Log("КОНЕЦ");
                EditorApplication.update -= Tick;
                return;
            }
            var tree = trees[index];
            treeVoxel = tree.center;
            var cam = Camera.main.transform.position;
            var world = arena.VoxelToWorld(tree.center);
            var toTree = world - cam;
            toTree.y = 0f;
            // Дерево падает кроной к камере: так видно, звучит ли листва прямо перед игроком
            push = -toTree.normalized;
            Log($"\nДЕРЕВО {index + 1}: ({world.x:F1}, {world.y:F1}, {world.z:F1}), до камеры {Vector3.Distance(cam, world):F1} м, " +
                $"под комлем {tree.ground}, срезано {tree.cut.Count} вокс.");
            arena.ClearVoxels(tree.cut);
            next = now + TreeTime;
        }
        EditorApplication.update += Tick;
        return $"начато: деревьев {trees.Count}, запись в {LogPath}";
    }

    // Громкость у слушателя: уровень клипа в текущей точке проигрывания × громкость источника × затухание
    // с расстоянием до AudioListener, и общий уровень того, что слышит AudioListener. Для каждого звука листвы —
    // насколько он тише удара ствола, который звучит в это же время, и поднимает ли он общий уровень.
    sealed class Loudness
    {
        const float Window = 0.15f;
        readonly VoxelArena arena;
        readonly FieldInfo voicesField = typeof(VoxelArena).GetField("impactVoices", F);
        readonly AudioListener listener = UnityEngine.Object.FindAnyObjectByType<AudioListener>();
        readonly float[] mix = new float[1024];
        readonly Dictionary<int, (AudioClip clip, float time)> last = new();
        readonly List<Sound> sounds = new();
        float lastMix = -120f;

        sealed class Sound
        {
            public int voice;
            public string clip;
            public bool leaves;
            public float start, peak = -120f, thud = -120f, thudStart, mixBefore, mixPeak = -120f;
        }

        public Loudness(VoxelArena arena) => this.arena = arena;

        public void Measure(float now)
        {
            AudioListener.GetOutputData(mix, 0);
            float sum = 0f;
            foreach (float s in mix) sum += s * s;
            float mixDb = Db(Mathf.Sqrt(sum / mix.Length));
            var voices = (AudioSource[])voicesField.GetValue(arena);
            float thudNow = -120f, thudStart = 0f;
            var levels = new Dictionary<int, float>();
            for (int i = 0; i < voices.Length; i++)
            {
                var v = voices[i];
                if (v == null || !v.isPlaying || v.clip == null)
                {
                    last.Remove(i);
                    continue;
                }
                bool fresh = !last.TryGetValue(i, out var was) || was.clip != v.clip || v.time < was.time - 0.01f;
                last[i] = (v.clip, v.time);
                float db = Level(v);
                levels[i] = db;
                string name = v.clip.name;
                bool leaves = name.StartsWith("Foliage");
                bool thud = !leaves && i >= voices.Length - 2;
                if (fresh && (leaves || thud))
                    sounds.Add(new Sound { voice = i, clip = name, leaves = leaves, start = now - v.time, mixBefore = lastMix });
                if (thud && db > thudNow)
                {
                    thudNow = db;
                    thudStart = now - v.time;
                }
            }
            foreach (var s in sounds)
            {
                if (now - s.start > Window) continue;
                if (levels.TryGetValue(s.voice, out float own)) s.peak = Mathf.Max(s.peak, own);
                s.mixPeak = Mathf.Max(s.mixPeak, mixDb);
                if (s.leaves && thudNow > s.thud)
                {
                    s.thud = thudNow;
                    s.thudStart = thudStart;
                }
            }
            lastMix = mixDb;
        }

        float Level(AudioSource v)
        {
            int channels = v.clip.channels;
            int start = Mathf.Clamp(v.timeSamples, 0, v.clip.samples - 1);
            int frames = Mathf.Min(1024, v.clip.samples - start);
            var data = new float[frames * channels];
            v.clip.GetData(data, start);
            float sum = 0f;
            foreach (float s in data) sum += s * s;
            float rms = Mathf.Sqrt(sum / data.Length);
            float distance = Vector3.Distance(listener.transform.position, v.transform.position);
            float gain = v.rolloffMode == AudioRolloffMode.Custom
                ? v.GetCustomCurve(AudioSourceCurveType.CustomRolloff).Evaluate(distance / v.maxDistance)
                : distance <= v.minDistance ? 1f : Mathf.Clamp01((v.maxDistance - distance) / (v.maxDistance - v.minDistance));
            return Db(rms * v.volume * gain);
        }

        static float Db(float value) => 20f * Mathf.Log10(Mathf.Max(value, 1e-6f));

        public string Report()
        {
            var s = new StringBuilder("\nГРОМКОСТЬ у слушателя (дБ, пик за первые 0,15 с звука листвы):\n");
            int during = 0, together = 0, alone = 0, buried = 0;
            foreach (var x in sounds)
            {
                if (!x.leaves || x.peak <= -119f) continue;
                string kind;
                if (x.thud <= -119f) { kind = "без удара"; alone++; }
                else if (Mathf.Abs(x.start - x.thudStart) < 0.05f) { kind = "вместе с ударом"; together++; }
                else { kind = $"через {x.start - x.thudStart:F2} с после удара"; during++; }
                float diff = x.peak - x.thud;
                if (x.thud > -119f && diff < -10f) buried++;
                s.Append($"{x.start:F2} {x.clip} {kind}: листва {x.peak:F1}" +
                         (x.thud > -119f ? $", удар ствола {x.thud:F1}, листва тише на {-diff:F1}" : "") +
                         $"; общий уровень {x.mixBefore:F1} → {x.mixPeak:F1}\n");
            }
            s.Append($"листва вместе с ударом: {together}, после начала удара: {during}, без удара: {alone}; " +
                     $"тише удара больше чем на 10 дБ: {buried}\n");
            return s.ToString();
        }
    }

    struct Tree
    {
        public float3 center;
        public string ground;
        public List<int3> cut;
    }

    // Комель — дерево на твёрдом блоке, над ним ствол не меньше 5 вокселей. Срезаются 2 слоя над нижним вокселем ствола
    static List<Tree> FindTrees(VoxelArena arena, Vector3 camera)
    {
        var dims = arena.Dims;
        var c = (int3)math.floor(arena.WorldToVoxel(camera));
        int r = (int)(MaxDistance / arena.VoxelSize);
        var bases = new List<int3>();
        for (int z = math.max(0, c.z - r); z < math.min(dims.z, c.z + r); z++)
            for (int x = math.max(0, c.x - r); x < math.min(dims.x, c.x + r); x++)
                for (int y = 1; y < dims.y - 6; y++)
                {
                    byte below = arena.GetBlock(new int3(x, y - 1, z));
                    if (arena.GetBlock(new int3(x, y, z)) != VoxelBlocks.Wood || below == VoxelBlocks.Wood || below == VoxelBlocks.Air
                        || below == VoxelBlocks.Water || below == VoxelBlocks.Leaves || below == VoxelBlocks.LeavesAlt) continue;
                    bool tall = true;
                    for (int k = 1; k <= 5 && tall; k++) tall = arena.GetBlock(new int3(x, y + k, z)) == VoxelBlocks.Wood;
                    if (tall) bases.Add(new int3(x, y, z));
                }

        var trees = new List<Tree>();
        var used = new bool[bases.Count];
        for (int i = 0; i < bases.Count; i++)
        {
            if (used[i]) continue;
            var group = new List<int3>();
            for (int j = i; j < bases.Count; j++)
                if (!used[j] && math.abs(bases[j].x - bases[i].x) <= 4 && math.abs(bases[j].z - bases[i].z) <= 4)
                {
                    used[j] = true;
                    group.Add(bases[j]);
                }
            int y0 = group.Min(b => b.y);
            float3 center = new float3((float)group.Average(b => b.x), y0, (float)group.Average(b => b.z));
            var world = arena.VoxelToWorld(center);
            float distance = Vector3.Distance(world, camera);
            if (distance < MinDistance || distance > MaxDistance) continue;
            var cut = new List<int3>();
            for (int y = y0 + 1; y <= y0 + 2; y++)
                for (int z = (int)center.z - 4; z <= (int)center.z + 4; z++)
                    for (int x = (int)center.x - 4; x <= (int)center.x + 4; x++)
                        if (arena.GetBlock(new int3(x, y, z)) == VoxelBlocks.Wood) cut.Add(new int3(x, y, z));
            var ground = group[0] - new int3(0, 1, 0);
            trees.Add(new Tree { center = center, cut = cut, ground = Block(arena.GetBlock(ground)) });
        }
        var camVoxel = arena.WorldToVoxel(camera);
        return trees.OrderBy(t => math.distance(t.center.xz, camVoxel.xz)).Take(Trees).ToList();
    }

    static string Block(byte block) => typeof(VoxelBlocks).GetFields().FirstOrDefault(f => f.IsLiteral && f.FieldType == typeof(byte) && !f.Name.StartsWith("Slot") && (byte)f.GetValue(null) == block)?.Name ?? block.ToString();

    static string Summary(string text)
    {
        int trees = 0, sounds = 0;
        var s = new StringBuilder();
        foreach (var block in text.Split(new[] { "\nДЕРЕВО " }, StringSplitOptions.None).Skip(1))
        {
            trees++;
            int played = block.Split(new[] { "ЗВУК" }, StringSplitOptions.None).Length - 1;
            if (played > 0) sounds++;
            s.Append($"дерево {block.Substring(0, block.IndexOf(':'))}: звуков ствола {played}\n");
        }
        return $"ИТОГ: деревьев {trees}, со звуком ствола {sounds}\n{s}\n";
    }
}
