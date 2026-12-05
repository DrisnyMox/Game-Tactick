using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>Собирает атласы вспышки и звуки выстрела и барабана для PirateShotgun.</summary>
public static class BuildPirateShotgunEffects
{
    const string FlashFolder = "Assets/Weapons/MuzzleFlashes/";
    const string SoundFolder = "Assets/Audio/Generated/";
    const string CrackSource = "Assets/ThirdParty/Invector/Shooter/Audio/Weapons/Rifle@Fire.wav";
    const string ReloadSource = "Assets/ThirdParty/Invector/Shooter/Audio/Weapons/Rifle@Reload.wav";
    const int Rate = 44100;
    const int ShotSourceRate = 48000;
    const int Tile = 128;
    const int Columns = 5;
    const int Rows = 4;

    public static string Main()
    {
        var action = ReadPcm(File.OpenRead(ReloadSource), ReloadSource, Rate);
        WriteWave(SoundFolder + "PirateShotgunReload.wav", Reload(action), 0.66f);
        UpdateFlashAssets();
        return "PirateShotgun: перезарядка и 2 анимации вспышки";
    }

    // Отдельная сборка выстрелов из переданного ZIP: пять записей PCM 16-bit, 48 кГц.
    public static string UpdateShotSounds(string archivePath)
    {
        using var file = File.OpenRead(archivePath);
        using var archive = new ZipArchive(file, ZipArchiveMode.Read);
        var entries = archive.Entries
            .Where(entry => entry.Name.EndsWith(".wav", StringComparison.OrdinalIgnoreCase))
            .OrderBy(entry => entry.Name, StringComparer.Ordinal)
            .ToArray();
        if (entries.Length != 5)
            throw new InvalidDataException($"В архиве должно быть пять записей выстрелов: {archivePath}");

        var takes = entries.Select(ReadShotTake).ToArray();
        // Штатная запись добавляет только высокочастотный фронт. Напор и раскат остаются из дублей дробовика.
        var crack = BandPass(ReadPcm(File.OpenRead(CrackSource), CrackSource, Rate), 1550f, 15200f, Rate);
        var shots = new[]
        {
            Shot(crack, takes[1], takes[4], takes[3], 0.92f, 0.88f),
            Shot(crack, takes[2], takes[0], takes[4], 0.97f, 0.92f),
            Shot(crack, takes[3], takes[2], takes[0], 0.88f, 0.85f),
        };
        for (int i = 0; i < shots.Length; i++)
            WriteWave($"{SoundFolder}PirateShotgunFire_{i + 1}.wav", shots[i], 0.89f);
        return "PirateShotgun: 3 варианта выстрела из 5 записей";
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

    readonly struct ShotTake
    {
        public readonly int start;
        public readonly float[] blast;
        public readonly float[] pressure;
        public readonly float[] reflections;
        public readonly float[] roll;

        public ShotTake(int start, float[] blast, float[] pressure, float[] reflections, float[] roll)
        {
            this.start = start;
            this.blast = blast;
            this.pressure = pressure;
            this.reflections = reflections;
            this.roll = roll;
        }
    }

    static ShotTake ReadShotTake(ZipArchiveEntry entry)
    {
        using var stream = entry.Open();
        using var wave = new MemoryStream();
        stream.CopyTo(wave);
        wave.Position = 0;
        var mono = ReadPcm(wave, entry.FullName, ShotSourceRate);
        int start = FindShotStart(BandPass(mono, 520f, 9500f), entry.FullName);
        var blast = BandPass(mono, 110f, 4900f);
        var pressure = BandPass(mono, 48f, 270f);
        var reflections = BandPass(mono, 140f, 4300f);
        var roll = BandPass(mono, 82f, 1250f);
        return new ShotTake(start, blast, pressure, reflections, roll);
    }

    static int FindShotStart(float[] attack, string name)
    {
        // Два последовательных окна отсекают одиночные щелчки в фоне перед выстрелом.
        const int window = ShotSourceRate / 500;
        var energy = new float[attack.Length / window];
        for (int i = 0; i < energy.Length; i++)
        {
            for (int j = 0; j < window; j++)
            {
                float sample = attack[i * window + j];
                energy[i] += sample * sample;
            }
        }
        float peak = energy.Length == 0 ? 0f : energy.Max();
        float threshold = peak * 0.12f;
        if (peak > 0f)
            for (int i = 0; i < energy.Length - 1; i++)
                if (energy[i] >= threshold && energy[i + 1] >= threshold)
                    return Mathf.Max(0, i * window - ShotSourceRate / 1000);
        throw new InvalidDataException($"Не найдено начало выстрела: {name}");
    }

    static float[] BandPass(float[] source, float low, float high, int sampleRate = ShotSourceRate)
    {
        var band = (float[])source.Clone();
        ApplyButterworth(band, low, true, sampleRate);
        ApplyButterworth(band, high, false, sampleRate);
        return band;
    }

    static void ApplyButterworth(float[] signal, float cutoff, bool highPass, int sampleRate)
    {
        float w = 2f * Mathf.PI * cutoff / sampleRate;
        float cos = Mathf.Cos(w);
        float alpha = Mathf.Sin(w) * 0.70710678f;
        float scale = 1f / (1f + alpha);
        float b0 = (highPass ? 1f + cos : 1f - cos) * 0.5f * scale;
        float b1 = (highPass ? -2f : 2f) * b0;
        float a1 = -2f * cos * scale;
        float a2 = (1f - alpha) * scale;
        float s1 = 0f, s2 = 0f;
        for (int i = 0; i < signal.Length; i++)
        {
            float sample = signal[i];
            float output = b0 * sample + s1;
            s1 = b1 * sample - a1 * output + s2;
            s2 = b0 * sample - a2 * output;
            signal[i] = output;
        }
    }

    static float[] Shot(float[] crack, ShotTake blastTake, ShotTake pressureTake, ShotTake tailTake, float crackPitch, float blastPitch)
    {
        // При интервале 0,30 с и разбросе высоты 2,5% играют не более двух клипов на ствол.
        var signal = new float[Samples(0.570f)];
        for (int i = 0; i < signal.Length; i++)
        {
            float t = i / (float)Rate;
            float front = At(crack, i * crackPitch) * Mathf.Exp(-Mathf.Max(0f, t - 0.009f) / 0.022f);
            float blastPosition = blastTake.start + (0.006f + t * blastPitch) * ShotSourceRate;
            float blast = At(blastTake.blast, blastPosition) * (1f - Mathf.Exp(-t / 0.0015f))
                        * Mathf.Exp(-Mathf.Max(0f, t - 0.012f) / 0.047f);
            float pressurePosition = pressureTake.start + t * ShotSourceRate * (blastPitch * 0.93f);
            float pressure = At(pressureTake.pressure, pressurePosition) * Mathf.Exp(-t / 0.038f);
            float early = 0.39f * Reflection(tailTake.reflections, tailTake.start, t - 0.030f, 0.069f, 0.86f, 0.064f)
                        + 0.23f * Reflection(blastTake.reflections, blastTake.start, t - 0.061f, 0.119f, 0.93f, 0.083f);
            float roll = 0.46f * Reflection(tailTake.roll, tailTake.start, t - 0.101f, 0.098f, 0.74f, 0.135f)
                       + 0.32f * Reflection(pressureTake.roll, pressureTake.start, t - 0.169f, 0.077f, 0.83f, 0.121f);
            // Сглаживаем только пики прямого хлопка, чтобы один отсчёт не задавал громкость всего выстрела.
            float report = 1.26f * front + 1.04f * blast + 1.73f * pressure;
            signal[i] = 0.84f * (float)Math.Tanh(2.05f * report) + early + roll;
        }
        return signal;
    }

    static float Reflection(float[] band, int start, float t, float from, float pitch, float decay)
    {
        if (t < 0f)
            return 0f;
        float envelope = (1f - Mathf.Exp(-t / (0.2f * decay))) * Mathf.Exp(-t / decay);
        return envelope * At(band, start + (from + t * pitch) * ShotSourceRate);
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

    static float[] ReadPcm(Stream stream, string path, int expectedRate)
    {
        using var reader = new BinaryReader(stream, Encoding.ASCII);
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
            if (size < 0 || end > reader.BaseStream.Length)
                throw new InvalidDataException($"Повреждён блок {chunk}: {path}");
            if (chunk == "fmt ")
            {
                if (size < 16)
                    throw new InvalidDataException($"Повреждён формат WAV: {path}");
                int format = reader.ReadUInt16();
                channels = reader.ReadUInt16();
                int rate = reader.ReadInt32();
                reader.ReadInt32();
                reader.ReadUInt16();
                int bits = reader.ReadUInt16();
                if (format != 1 || channels < 1 || rate != expectedRate || bits != 16)
                    throw new InvalidDataException($"Нужен PCM 16-bit {expectedRate} Гц: {path}");
            }
            else if (chunk == "data" && channels > 0)
            {
                if (size == 0 || size % (2 * channels) != 0)
                    throw new InvalidDataException($"Повреждены отсчёты WAV: {path}");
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
        int attackRamp = Samples(0.0004f);
        int endFade = Samples(0.014f);
        float EdgeGain(int index) => Mathf.Clamp01(index / (float)attackRamp)
                                  * Mathf.Clamp01((samples.Length - 1 - index) / (float)endFade);

        float peak = 0f;
        for (int i = 0; i < samples.Length; i++)
            peak = Mathf.Max(peak, Mathf.Abs(samples[i]) * EdgeGain(i));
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
                writer.Write((short)Mathf.RoundToInt(short.MaxValue * level * samples[i] * EdgeGain(i) / peak));
        }
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
    }
}
