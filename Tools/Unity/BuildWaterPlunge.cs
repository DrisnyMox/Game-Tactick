using System;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

// Приземление в воду после прыжка: режет живые записи CC0 из Assets/_FoleyRawTemp в Assets/Audio/Footsteps/Plunge_Water_01..04.wav
// и ставит их в префаб WaterFx. Источники — в Docs/FootstepFoley.md. Синтеза нет: только нарезка, срез гула и громкость.
// Запуск вне Play: unity command run_script --file Tools/Unity/BuildWaterPlunge.cs
public static class BuildWaterPlunge
{
    const int Rate = 48000;
    const string PrefabPath = "Assets/VoxelArena/Water/WaterFx.prefab";

    // Кусок записи: откуда, сколько секунд, громкость
    readonly struct Cut
    {
        public readonly float start, length, gain;
        public Cut(float start, float length, float gain = 1f) { this.start = start; this.length = length; this.gain = gain; }
    }

    public static string Main()
    {
        if (EditorApplication.isPlaying)
            return "Сначала выйти из Play Mode";
        var log = new StringBuilder();
        Build("water_jump_felix_434978", 1, 11000f, log, new Cut(0.1f, 1.55f));
        Build("water_fall_genel_482952", 2, 7500f, log, new Cut(0.09f, 1.5f));
        Build("water_jump_yurkobb_280220", 3, 10000f, log, new Cut(0.42f, 1.45f));
        // Прыгали с нескольких метров, и брызги падают через секунду. Прыжок в игре ниже: паузу вырезаем
        Build("water_jump_yurkobb_280219", 4, 9000f, log, new Cut(0.04f, 0.6f), new Cut(1.08f, 0.8f, 1.5f));
        AssetDatabase.Refresh();
        for (int i = 1; i <= 4; i++)
            Import(Target(i));

        var root = PrefabUtility.LoadPrefabContents(PrefabPath);
        try
        {
            var fx = new SerializedObject(root.GetComponent<WaterFx>());
            var list = fx.FindProperty("plunges");
            list.arraySize = 4;
            for (int i = 0; i < 4; i++)
            {
                list.GetArrayElementAtIndex(i).objectReferenceValue = AssetDatabase.LoadAssetAtPath<AudioClip>(Target(i + 1))
                    ?? throw new InvalidOperationException($"Нет {Target(i + 1)}");
            }
            fx.ApplyModifiedPropertiesWithoutUndo();
            PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
        return log.ToString();
    }

    // Как у остальных шагов. С выключенной предзагрузкой первый прыжок ждал бы распаковки
    static void Import(string path)
    {
        var importer = (AudioImporter)AssetImporter.GetAtPath(path);
        var sample = importer.defaultSampleSettings;
        sample.loadType = AudioClipLoadType.DecompressOnLoad;
        sample.compressionFormat = AudioCompressionFormat.PCM;
        sample.preloadAudioData = true;
        importer.defaultSampleSettings = sample;
        var data = new SerializedObject(importer);
        data.FindProperty("m_Normalize").boolValue = false;
        data.ApplyModifiedPropertiesWithoutUndo();
        importer.SaveAndReimport();
    }

    static string Target(int number) => $"Assets/Audio/Footsteps/Plunge_Water_0{number}.wav";

    static void Build(string source, int number, float top, StringBuilder log, params Cut[] cuts)
    {
        string path = $"Assets/_FoleyRawTemp/{source}.mp3";
        var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(path) ?? throw new InvalidOperationException($"Нет {path}");
        clip.LoadAudioData();
        var raw = new float[clip.samples * clip.channels];
        if (!clip.GetData(raw, 0))
            throw new InvalidOperationException($"Не читается {path}");

        const float Overlap = 0.15f;
        float total = 0f;
        foreach (var cut in cuts)
            total += cut.length;
        var x = new float[(int)((total - Overlap * (cuts.Length - 1)) * Rate)];
        float at = 0f;
        for (int c = 0; c < cuts.Length; c++)
        {
            int count = (int)(cuts[c].length * Rate), offset = (int)(at * Rate);
            for (int i = 0; i < count && offset + i < x.Length; i++)
            {
                float t = i / (float)Rate, gain = cuts[c].gain;
                if (c > 0)
                    gain *= Mathf.Sin(Mathf.Clamp01(t / Overlap) * Mathf.PI * 0.5f);
                if (c < cuts.Length - 1)
                    gain *= Mathf.Sin(Mathf.Clamp01((cuts[c].length - t) / Overlap) * Mathf.PI * 0.5f);
                x[offset + i] += Sample(raw, clip, cuts[c].start + t) * gain;
            }
            at += cuts[c].length - Overlap;
        }

        // Гул ветра и рукоятки ниже 60 Гц, шипение записи сверху
        LowCut(x, 60f);
        LowCut(x, 60f);
        HighCut(x, top);
        // Главное — удар и уход под воду, падающие брызги тише: к концу секунды на 7 дБ
        for (int i = 0; i < x.Length; i++)
            x[i] *= Mathf.Pow(10f, -7f / 20f * i / Rate);

        // Громкость — по самым громким 0,3 с, как у остальных тяжёлых приземлений
        int window = (int)(0.3f * Rate);
        double sum = 0, loudest = 0;
        for (int i = 0; i < x.Length; i++)
        {
            sum += x[i] * x[i];
            if (i >= window)
                sum -= x[i - window] * x[i - window];
            loudest = Math.Max(loudest, sum);
        }
        float level = Mathf.Pow(10f, -14.5f / 20f) / (float)Math.Sqrt(loudest / window);
        float peak = 0f;
        for (int i = 0; i < x.Length; i++)
        {
            float t = i / (float)x.Length;
            float fade = Mathf.Min(1f, i / (0.003f * Rate));
            if (t > 0.5f)
                fade *= Mathf.Pow(Mathf.Cos((t - 0.5f) * Mathf.PI), 1.5f);
            float v = x[i] * level * fade, a = Mathf.Abs(v);
            // Острые пики удара мягко прижимаются, а не срезаются
            if (a > 0.65f)
                v = Mathf.Sign(v) * (0.65f + 0.28f * (float)Math.Tanh((a - 0.65f) / 0.28f));
            x[i] = v;
            peak = Mathf.Max(peak, Mathf.Abs(v));
        }

        Write(Target(number), x);
        log.AppendLine($"{Target(number)}: {x.Length / (float)Rate:F2} с, пик {peak:F2}, усиление {20f * Mathf.Log10(level):F1} дБ, из {source}");
    }

    static float Sample(float[] raw, AudioClip clip, float time)
    {
        double p = time * (double)clip.frequency;
        int i = (int)p;
        float t = (float)(p - i);
        float a = Mono(raw, clip, i - 1), b = Mono(raw, clip, i), c = Mono(raw, clip, i + 1), d = Mono(raw, clip, i + 2);
        return b + 0.5f * t * (c - a + t * (2f * a - 5f * b + 4f * c - d + t * (3f * (b - c) + d - a)));
    }

    static float Mono(float[] raw, AudioClip clip, int frame)
    {
        if (frame < 0 || frame >= clip.samples)
            return 0f;
        float sum = 0f;
        for (int c = 0; c < clip.channels; c++)
            sum += raw[frame * clip.channels + c];
        return sum / clip.channels;
    }

    static void LowCut(float[] x, float hz)
    {
        float k = 1f / (1f + 2f * Mathf.PI * hz / Rate), last = x[0], y = 0f;
        for (int i = 0; i < x.Length; i++)
        {
            y = k * (y + x[i] - last);
            last = x[i];
            x[i] = y;
        }
    }

    static void HighCut(float[] x, float hz)
    {
        float k = 1f - Mathf.Exp(-2f * Mathf.PI * hz / Rate), y = 0f;
        for (int i = 0; i < x.Length; i++)
            x[i] = y += k * (x[i] - y);
    }

    static void Write(string path, float[] x)
    {
        using var file = new BinaryWriter(File.Create(path));
        file.Write(Encoding.ASCII.GetBytes("RIFF"));
        file.Write(36 + x.Length * 2);
        file.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
        file.Write(16);
        file.Write((short)1);
        file.Write((short)1);
        file.Write(Rate);
        file.Write(Rate * 2);
        file.Write((short)2);
        file.Write((short)16);
        file.Write(Encoding.ASCII.GetBytes("data"));
        file.Write(x.Length * 2);
        foreach (float v in x)
            file.Write((short)Mathf.RoundToInt(Mathf.Clamp(v, -1f, 1f) * 32767f));
    }
}
