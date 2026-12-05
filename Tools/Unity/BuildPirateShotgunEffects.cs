using System;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>Собирает атласы вспышки и звуки выстрела и барабана для PirateShotgun.</summary>
public static class BuildPirateShotgunEffects
{
    const string FlashFolder = "Assets/Weapons/MuzzleFlashes/";
    const string SoundFolder = "Assets/Audio/Generated/";
    const string Source = "Assets/ThirdParty/Invector/Shooter/Audio/Weapons/Rifle@";
    const int Rate = 44100;
    const int Tile = 128;
    const int Columns = 5;
    const int Rows = 4;

    public static string Main()
    {
        var crack = ReadPcm(Source + "Fire.wav");
        var action = ReadPcm(Source + "Reload.wav");
        for (int i = 0; i < 3; i++)
            WriteWave($"{SoundFolder}PirateShotgunFire_{i + 1}.wav", Shot(crack, i), 0.89f);
        WriteWave(SoundFolder + "PirateShotgunReload.wav", Reload(action), 0.66f);
        UpdateFlashAssets();
        return "PirateShotgun: 3 выстрела, перезарядка и 2 анимации вспышки";
    }

    public static string UpdateFlashAssets()
    {
        var variants = new[]
        {
            Flash("PirateShotgunFan", 13f, 0.83f, new Vector2(-21f, 62f), new Vector2(153f, 70f), new Vector2(257f, 44f)),
            Flash("PirateShotgunBurst", 31f, 0.92f, new Vector2(28f, 69f), new Vector2(168f, 49f), new Vector2(268f, 64f)),
        };
        var path = FlashFolder + "PirateShotgun.asset";
        var set = AssetDatabase.LoadAssetAtPath<MuzzleFlashSet>(path);
        if (set == null)
        {
            set = ScriptableObject.CreateInstance<MuzzleFlashSet>();
            AssetDatabase.CreateAsset(set, path);
        }
        set.variants = variants;
        EditorUtility.SetDirty(set);
        AssetDatabase.SaveAssets();
        return "PirateShotgun: 2 анимации вспышки";
    }

    static MuzzleFlashSet.FlashVariant Flash(string name, float seed, float width, params Vector2[] directions)
    {
        var pixels = new Color32[Tile * Columns * Tile * Rows];
        int frames = Columns * Rows;
        for (int frame = 0; frame < frames; frame++)
        {
            float t = frame / (frames - 1f);
            float size = Mathf.Lerp(0.78f, 1f, 1f - Mathf.Exp(-7f * t));
            float heat = Mathf.Pow(1f - t, 1.5f);
            int frameX = (frame % Columns) * Tile;
            int frameY = (Rows - 1 - frame / Columns) * Tile;
            for (int y = 0; y < Tile; y++)
                for (int x = 0; x < Tile; x++)
                {
                    float u = ((x + 0.5f) / Tile * 2f - 1f) / (size * width);
                    float v = ((y + 0.5f) / Tile * 2f - 1f) / size - 0.04f;
                    float radius = Mathf.Sqrt(u * u + v * v);
                    float angle = Mathf.Atan2(v, u);
                    float swirl = Mathf.PerlinNoise(u * 3.1f + seed, v * 3.1f - 1.45f * t);
                    float fray = Mathf.PerlinNoise(u * 12f - t * 1.8f, v * 12f + seed + t * 2.1f);
                    float fan = Mathf.Cos(2f * angle + 0.22f + seed * 0.21f);
                    float tongues = Mathf.Sin(3f * angle + seed * 0.26f + swirl * 2.4f + t);
                    float edge = 0.68f + 0.17f * fan + 0.11f * tongues + 0.27f * (swirl - 0.5f) - 0.14f * t;
                    float flame = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((edge - radius) / 0.46f));
                    float filaments = Mathf.Clamp01(0.42f + 0.62f * swirl + 0.36f * fray);
                    float alpha = Mathf.Clamp01(heat * flame * filaments * 1.48f);
                    float hot = Mathf.Clamp01(1.82f * flame * heat + fray * 0.30f - 0.23f);
                    var tint = Color.Lerp(new Color(1f, 0.25f, 0.055f), new Color(1f, 1f, 0.77f), hot);
                    tint.a = alpha;
                    pixels[(frameY + y) * Columns * Tile + frameX + x] = tint;
                }
        }
        var path = FlashFolder + name + ".png";
        var atlas = new Texture2D(Columns * Tile, Rows * Tile, TextureFormat.RGBA32, false);
        try
        {
            atlas.SetPixels32(pixels);
            File.WriteAllBytes(path, atlas.EncodeToPNG());
        }
        finally
        {
            Object.DestroyImmediate(atlas);
        }
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
        var importer = (TextureImporter)AssetImporter.GetAtPath(path);
        importer.npotScale = TextureImporterNPOTScale.None;
        importer.wrapMode = TextureWrapMode.Clamp;
        importer.maxTextureSize = 1024;
        importer.alphaIsTransparency = true;
        importer.mipmapEnabled = true;
        importer.SaveAndReimport();
        return new MuzzleFlashSet.FlashVariant
        {
            sheet = AssetDatabase.LoadAssetAtPath<Texture2D>(path),
            rounded = true,
            directions = directions,
        };
    }

    static float[] Shot(float[] crack, int variant)
    {
        var signal = new float[Samples(0.43f)];
        var random = new System.Random(917 + variant * 37);
        float low = 0f, body = 0f, filteredNoise = 0f, haze = 0f;
        float pitch = 0.80f + 0.045f * variant;
        float bodyHz = 85f + variant * 6f;
        for (int i = 0; i < signal.Length; i++)
        {
            float t = i / (float)Rate;
            float white = (float)random.NextDouble() * 2f - 1f;
            float take = At(crack, i * pitch);
            low += 0.17f * (take - low);
            body += 0.053f * (take - body);
            filteredNoise += 0.16f * (white - filteredNoise);
            haze += 0.031f * (filteredNoise - haze);
            float snap = (0.38f * take + 0.54f * low + 0.38f * body) * Mathf.Exp(-t / 0.071f);
            float thump = Mathf.Sin(2f * Mathf.PI * (bodyHz * t - 32f * t * t))
                        * (1f - Mathf.Exp(-t / 0.0022f)) * Mathf.Exp(-t / 0.032f);
            float grit = (filteredNoise - haze) * (1f - Mathf.Exp(-t / 0.006f)) * Mathf.Exp(-t / 0.059f);
            float tail = haze * Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((t - 0.04f) * 19f)) * Mathf.Exp(-t / 0.087f);
            signal[i] = snap + 0.37f * thump + 0.23f * grit + 0.22f * tail;
        }
        return signal;
    }

    static float[] Reload(float[] action)
    {
        // Три группы фоли: защёлка, снятие и посадка барабана, возврат затвора.
        var signal = new float[Samples(2.67f)];
        AddFoley(signal, action, 0.12f, 0.33f, 0.10f, 0.82f, 0.88f);
        AddFoley(signal, action, 0.37f, 0.63f, 0.44f, 0.78f, 0.48f);
        AddFoley(signal, action, 0.91f, 1.11f, 1.10f, 0.91f, 0.61f);
        AddFoley(signal, action, 1.11f, 1.49f, 1.62f, 0.76f, 0.94f);
        AddFoley(signal, action, 1.94f, 2.36f, 2.18f, 0.98f, 0.69f);
        return signal;
    }

    static void AddFoley(float[] signal, float[] source, float from, float to, float start, float pitch, float gain)
    {
        int length = Samples((to - from) / pitch);
        int offset = Samples(start);
        for (int i = 0; i < length; i++)
        {
            float fade = Mathf.Clamp01(Mathf.Min(i, length - 1 - i) / (float)Samples(0.018f));
            signal[offset + i] += gain * fade * At(source, Samples(from) + i * pitch);
        }
    }

    static float At(float[] source, float sample)
    {
        int i = Mathf.FloorToInt(sample);
        return i + 1 < source.Length ? Mathf.Lerp(source[i], source[i + 1], sample - i) : 0f;
    }

    static int Samples(float seconds) => Mathf.RoundToInt(seconds * Rate);

    static float[] ReadPcm(string path)
    {
        using var reader = new BinaryReader(File.OpenRead(path), Encoding.ASCII);
        if (new string(reader.ReadChars(4)) != "RIFF")
            throw new InvalidDataException(path);
        reader.ReadUInt32();
        if (new string(reader.ReadChars(4)) != "WAVE")
            throw new InvalidDataException(path);

        int channels = 0;
        while (reader.BaseStream.Position + 8 <= reader.BaseStream.Length)
        {
            string chunk = new string(reader.ReadChars(4));
            int size = reader.ReadInt32();
            long end = reader.BaseStream.Position + size + (size & 1);
            if (chunk == "fmt ")
            {
                int format = reader.ReadUInt16();
                channels = reader.ReadUInt16();
                int rate = reader.ReadInt32();
                reader.ReadInt32();
                reader.ReadUInt16();
                int bits = reader.ReadUInt16();
                if (format != 1 || channels < 1 || rate != Rate || bits != 16)
                    throw new InvalidDataException($"Нужен PCM 16-bit {Rate} Гц: {path}");
            }
            else if (chunk == "data" && channels > 0)
            {
                var mono = new float[size / (2 * channels)];
                for (int i = 0; i < mono.Length; i++)
                {
                    float sum = 0f;
                    for (int ch = 0; ch < channels; ch++)
                        sum += reader.ReadInt16();
                    mono[i] = sum / (channels * 32768f);
                }
                return mono;
            }
            reader.BaseStream.Position = end;
        }
        throw new InvalidDataException($"Нет отсчётов в {path}");
    }

    static void WriteWave(string path, float[] samples, float level)
    {
        float peak = 0f;
        foreach (float sample in samples)
            peak = Mathf.Max(peak, Mathf.Abs(sample));
        if (peak <= 0f)
            throw new InvalidDataException($"Пустой звук: {path}");
        using (var writer = new BinaryWriter(File.Create(path), Encoding.ASCII))
        {
            int bytes = samples.Length * 2;
            writer.Write(Encoding.ASCII.GetBytes("RIFF"));
            writer.Write(36 + bytes);
            writer.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
            writer.Write(16);
            writer.Write((short)1);
            writer.Write((short)1);
            writer.Write(Rate);
            writer.Write(2 * Rate);
            writer.Write((short)2);
            writer.Write((short)16);
            writer.Write(Encoding.ASCII.GetBytes("data"));
            writer.Write(bytes);
            for (int i = 0; i < samples.Length; i++)
            {
                float ramp = Mathf.Clamp01(i / (float)Samples(0.0004f));
                float fade = Mathf.Clamp01((samples.Length - 1 - i) / (float)Samples(0.014f));
                writer.Write((short)Mathf.RoundToInt(short.MaxValue * level * samples[i] * ramp * fade / peak));
            }
        }
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
    }
}
