using System;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Собирает материалы (Game Tactick/Extraction VFX) и процедурные mono WAV-звуки для точек эвакуации,
/// а также заполняет ссылки на RaidDirector в сцене Raid. Вызывается из SetupLoop.
/// </summary>
public static class ExtractionSetup
{
    const string MaterialDir = "Assets/Loop/Materials";
    const string SoundDir = "Assets/Audio/Generated";
    const string ShaderName = "Game Tactick/Extraction VFX";
    const string AudioSettingsPath = "Assets/Settings/GameAudioSettings.asset";
    const int SampleRate = 44100;

    static readonly Color StandbyCore = new(0.48f, 1.95f, 1.22f, 1f);
    static readonly Color ActiveOuter = new(0.08f, 0.85f, 0.50f, 1f);

    public readonly struct Assets
    {
        public readonly Material Beam;
        public readonly Material Ring;
        public readonly Material Curtain;
        public readonly Material Holo;
        public readonly Material Mote;
        public readonly Material Streak;
        public readonly Material Wave;
        public readonly GameAudioSettings AudioSettings;
        public readonly AudioClip BeaconLoop;
        public readonly AudioClip Enter;
        public readonly AudioClip ChargeLoop;
        public readonly AudioClip Cancel;
        public readonly AudioClip Complete;

        public Assets(
            Material beam, Material ring, Material curtain, Material holo, Material mote, Material streak, Material wave,
            GameAudioSettings audioSettings, AudioClip beaconLoop, AudioClip enter, AudioClip chargeLoop, AudioClip cancel, AudioClip complete)
        {
            Beam = beam;
            Ring = ring;
            Curtain = curtain;
            Holo = holo;
            Mote = mote;
            Streak = streak;
            Wave = wave;
            AudioSettings = audioSettings;
            BeaconLoop = beaconLoop;
            Enter = enter;
            ChargeLoop = chargeLoop;
            Cancel = cancel;
            Complete = complete;
        }
    }

    public static Assets EnsureAssets(StringBuilder log)
    {
        if (!AssetDatabase.IsValidFolder(MaterialDir))
            AssetDatabase.CreateFolder("Assets/Loop", "Materials");
        Directory.CreateDirectory(SoundDir);

        var shader = Shader.Find(ShaderName)
            ?? throw new InvalidOperationException($"Не найден шейдер {ShaderName}");

        var beam = EnsureMat("ExtractionBeam", shader, 2f, StandbyCore, ActiveOuter, 2.8f, 1.5f, 0.93023f, log);
        var ring = EnsureMat("ExtractionRing", shader, 0f, StandbyCore, ActiveOuter, 2.6f, 1.2f, 1f / 1.075f, log);
        var curtain = EnsureMat("ExtractionCurtain", shader, 1f, StandbyCore, ActiveOuter, 2.4f, 1.4f, 0.93023f, log);
        var holo = EnsureMat("ExtractionHolo", shader, 3f, StandbyCore, ActiveOuter, 2.2f, 1.6f, 0.93023f, log);
        var mote = EnsureMat("ExtractionMote", shader, 4f, new Color(0.58f, 2.15f, 1.45f, 1f), new Color(0.10f, 0.92f, 0.62f, 1f), 2.0f, 1.2f, 0.93023f, log);
        var streak = EnsureMat("ExtractionStreak", shader, 6f, new Color(0.62f, 2.20f, 1.55f, 1f), new Color(0.10f, 0.95f, 0.66f, 1f), 2.0f, 1.2f, 0.93023f, log);
        var wave = EnsureMat("ExtractionWave", shader, 5f, new Color(0.52f, 2.05f, 1.35f, 1f), new Color(0.10f, 0.88f, 0.58f, 1f), 2.6f, 1.4f, 0.93023f, log);

        string obsoletePulse = $"{SoundDir}/ExtractionPulse.wav";
        if (File.Exists(obsoletePulse))
            AssetDatabase.DeleteAsset(obsoletePulse);

        var beaconLoop = WriteAndImportClip("ExtractionBeaconLoop", SynthesizeBeaconLoop(), 0.72f, loopable: true, log);
        var enter = WriteAndImportClip("ExtractionEnter", SynthesizeEnter(), 0.90f, loopable: false, log);
        var chargeLoop = WriteAndImportClip("ExtractionChargeLoop", SynthesizeChargeLoop(), 0.88f, loopable: true, log);
        var cancel = WriteAndImportClip("ExtractionCancel", SynthesizeCancel(), 0.82f, loopable: false, log);
        var complete = WriteAndImportClip("ExtractionComplete", SynthesizeComplete(), 0.94f, loopable: false, log);

        var audioSettings = AssetDatabase.LoadAssetAtPath<GameAudioSettings>(AudioSettingsPath)
            ?? throw new FileNotFoundException($"Не найден {AudioSettingsPath}");
        EnsureAudioSettingsPersisted(audioSettings);

        AssetDatabase.SaveAssets();
        return new Assets(beam, ring, curtain, holo, mote, streak, wave, audioSettings, beaconLoop, enter, chargeLoop, cancel, complete);
    }

    public static void ApplyToDirector(SerializedObject director, in Assets assets)
    {
        director.FindProperty("beamMaterial").objectReferenceValue = assets.Beam;
        director.FindProperty("ringMaterial").objectReferenceValue = assets.Ring;

        var vfx = director.FindProperty("extractionVfx");
        vfx.FindPropertyRelative("curtainMaterial").objectReferenceValue = assets.Curtain;
        vfx.FindPropertyRelative("holoMaterial").objectReferenceValue = assets.Holo;
        vfx.FindPropertyRelative("moteMaterial").objectReferenceValue = assets.Mote;
        vfx.FindPropertyRelative("streakMaterial").objectReferenceValue = assets.Streak;
        vfx.FindPropertyRelative("waveMaterial").objectReferenceValue = assets.Wave;
        vfx.FindPropertyRelative("audioSettings").objectReferenceValue = assets.AudioSettings;
        vfx.FindPropertyRelative("beaconLoopClip").objectReferenceValue = assets.BeaconLoop;
        vfx.FindPropertyRelative("enterClip").objectReferenceValue = assets.Enter;
        vfx.FindPropertyRelative("chargeLoopClip").objectReferenceValue = assets.ChargeLoop;
        vfx.FindPropertyRelative("cancelClip").objectReferenceValue = assets.Cancel;
        vfx.FindPropertyRelative("completeClip").objectReferenceValue = assets.Complete;
    }

    static void EnsureAudioSettingsPersisted(GameAudioSettings audioSettings)
    {
        // Если поля эвакуации ещё не сериализованы в .asset, Unity в памяти мог держать прежние значения до сохранения.
        if (File.ReadAllText(AudioSettingsPath).Contains("extractionBeaconVolume:"))
            return;

        var so = new SerializedObject(audioSettings);
        so.FindProperty("extractionBeaconVolume").floatValue = 0.45f;
        so.FindProperty("extractionEventVolume").floatValue = 0.90f;
        so.FindProperty("extractionCompleteVolume").floatValue = 1.00f;
        so.FindProperty("botExtractionVolume").floatValue = 0.68f;
        so.FindProperty("extractionBeaconMinDistance").floatValue = 4f;
        so.FindProperty("extractionBeaconMaxDistance").floatValue = 30f;
        so.FindProperty("extractionEventMaxDistance").floatValue = 45f;
        so.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(audioSettings);
    }

    static Material EnsureMat(string name, Shader shader, float mode, Color core, Color outer,
        float noiseScale, float scrollSpeed, float ringRatio, StringBuilder log)
    {
        string path = $"{MaterialDir}/{name}.mat";
        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat == null)
        {
            mat = new Material(shader) { name = name };
            AssetDatabase.CreateAsset(mat, path);
            log.AppendLine($"material {path}");
        }
        else if (mat.shader != shader)
            mat.shader = shader;

        mat.SetFloat("_Mode", mode);
        mat.SetColor("_BaseColor", core);
        mat.SetColor("_OuterColor", outer);
        mat.SetFloat("_Progress", 0f);
        mat.SetFloat("_Activation", 0f);
        mat.SetFloat("_Pulse", 0f);
        mat.SetFloat("_Flash", 0f);
        mat.SetFloat("_NoiseScale", noiseScale);
        mat.SetFloat("_ScrollSpeed", scrollSpeed);
        mat.SetFloat("_RingRadiusRatio", ringRatio);
        mat.renderQueue = -1;
        mat.enableInstancing = true;
        EditorUtility.SetDirty(mat);
        return mat;
    }

    static AudioClip WriteAndImportClip(string name, float[] samples, float targetPeak, bool loopable, StringBuilder log)
    {
        string path = $"{SoundDir}/{name}.wav";
        WriteMonoWav(path, samples, targetPeak, loopable, log);
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
        var importer = (AudioImporter)AssetImporter.GetAtPath(path);
        var settings = importer.defaultSampleSettings;
        settings.loadType = AudioClipLoadType.DecompressOnLoad;
        settings.compressionFormat = AudioCompressionFormat.PCM;
        importer.defaultSampleSettings = settings;
        importer.forceToMono = true;
        importer.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<AudioClip>(path)
            ?? throw new InvalidOperationException($"Не удалось загрузить звук {path}");
    }

    // Бесшовный фон маяка 2.80 с: уверенный восходящий поток воздуха и ровная тяга генератора маяка
    static float[] SynthesizeBeaconLoop()
    {
        const float duration = 2.80f;
        int n = Mathf.RoundToInt(duration * SampleRate);
        var samples = new float[n];
        var rng = new System.Random(9101);
        var pink = new PinkNoiseState();
        float brown = 0f, lp1 = 0f, lp2 = 0f, bp1 = 0f, bp2 = 0f, air1 = 0f, air2 = 0f;

        var bodyBuf = new float[n * 2];
        var airBuf = new float[n * 2];
        for (int i = 0; i < bodyBuf.Length; i++)
        {
            float p = pink.Next(rng);
            brown += 0.025f * (p - brown);
            bodyBuf[i] = SvfBandpass(brown * 3.0f, 220f, 0.72f, ref bp1, ref bp2);
            airBuf[i] = SvfBandpass(p, 1180f, 0.80f, ref air1, ref air2);
        }

        for (int i = 0; i < n; i++)
        {
            float phase = (float)i / n;
            float swell = 0.78f + 0.22f * Mathf.Sin(2f * Mathf.PI * phase);
            float body = Mathf.Lerp(bodyBuf[i + n], bodyBuf[i], phase);
            float air = Mathf.Lerp(airBuf[i + n], airBuf[i], phase) * 0.42f;
            samples[i] = SvfLowpass(body * 0.82f + air * swell, 2400f, 0.707f, ref lp1, ref lp2);
        }
        return samples;
    }

    // Вход в зону (0.62 с): чёткий щелчок включения и сочный восходящий поток разгона поля (без тревожного барабана)
    static float[] SynthesizeEnter()
    {
        const float duration = 0.62f;
        int n = Mathf.RoundToInt(duration * SampleRate);
        var samples = new float[n];
        var rng = new System.Random(9102);
        var pink = new PinkNoiseState();
        float brown = 0f, click1 = 0f, click2 = 0f, rush1 = 0f, rush2 = 0f, body1 = 0f, body2 = 0f, lp1 = 0f, lp2 = 0f;

        for (int i = 0; i < n; i++)
        {
            float t = (float)i / SampleRate;
            float u = Mathf.Clamp01(t / duration);
            float p = pink.Next(rng);
            brown += 0.030f * (p - brown);

            // Лёгкий механический щелчок фиксатора без тяжёлого ударного стука
            float latch = SvfBandpass(p, 1850f, 1.25f, ref click1, ref click2) * Mathf.Exp(-t * 65f) * 0.55f;

            // Широкий восходящий вихрь запуска поля
            float rushEnv = SmoothStep(0.01f, 0.16f, t) * (1f - SmoothStep(0.32f, 0.60f, t));
            float sweepHz = Mathf.Lerp(260f, 1650f, SmoothStep(0f, 0.85f, u));
            float rush = SvfBandpass(p, sweepHz, 0.90f, ref rush1, ref rush2) * rushEnv * 0.95f;
            float lowBody = SvfBandpass(brown * 3.2f, Mathf.Lerp(170f, 420f, u), 0.72f, ref body1, ref body2) * rushEnv * 0.72f;

            samples[i] = SvfLowpass(latch + rush + lowBody, 4200f, 0.707f, ref lp1, ref lp2);
        }
        return samples;
    }

    // Непрерывный вихрь зарядки во время удержания 0..10 с (2.80 с бесшовный луп: заменяет тревожный стук)
    static float[] SynthesizeChargeLoop()
    {
        const float duration = 2.80f;
        int n = Mathf.RoundToInt(duration * SampleRate);
        var samples = new float[n];
        var rng = new System.Random(9103);
        var pink = new PinkNoiseState();
        float brown = 0f, mod = 0f;
        float low1 = 0f, low2 = 0f, mid1 = 0f, mid2 = 0f, hi1 = 0f, hi2 = 0f, lp1 = 0f, lp2 = 0f;

        var lowBuf = new float[n * 2];
        var swirlBuf = new float[n * 2];
        for (int i = 0; i < lowBuf.Length; i++)
        {
            float p = pink.Next(rng);
            brown += 0.028f * (p - brown);
            mod += 0.0025f * (((float)rng.NextDouble() * 2f - 1f) - mod);
            float swirlMod = Mathf.Clamp(1f + mod * 1.4f, 0.72f, 1.28f);

            float low = SvfBandpass(brown * 3.2f, 250f, 0.74f, ref low1, ref low2);
            float mid = SvfBandpass(p, 620f, 0.85f, ref mid1, ref mid2) * swirlMod;
            float air = SvfBandpass(p, 1480f, 0.90f, ref hi1, ref hi2) * swirlMod;
            lowBuf[i] = low * 0.75f + mid * 0.68f;
            swirlBuf[i] = air * 0.45f;
        }

        for (int i = 0; i < n; i++)
        {
            float phase = (float)i / n;
            // Плавное круговое дыхание вращающегося потока синхронно с гирокольцами
            float gyroSwirl = 0.82f + 0.18f * Mathf.Sin(2f * Mathf.PI * phase * 2f);
            float baseFlow = Mathf.Lerp(lowBuf[i + n], lowBuf[i], phase);
            float airFlow = Mathf.Lerp(swirlBuf[i + n], swirlBuf[i], phase);
            samples[i] = SvfLowpass((baseFlow + airFlow) * gyroSwirl, 3400f, 0.707f, ref lp1, ref lp2);
        }
        return samples;
    }

    // Выход из зоны (0.48 с): плавный спад вихря и сброс воздушного потока вниз
    static float[] SynthesizeCancel()
    {
        const float duration = 0.48f;
        int n = Mathf.RoundToInt(duration * SampleRate);
        var samples = new float[n];
        var rng = new System.Random(9104);
        var pink = new PinkNoiseState();
        float brown = 0f, click1 = 0f, click2 = 0f, vent1 = 0f, vent2 = 0f, lp1 = 0f, lp2 = 0f;

        for (int i = 0; i < n; i++)
        {
            float t = (float)i / SampleRate;
            float u = Mathf.Clamp01(t / duration);
            float p = pink.Next(rng);
            brown += 0.03f * (p - brown);

            float clack = SvfBandpass(p, 1380f, 1.15f, ref click1, ref click2) * Mathf.Exp(-t * 54f) * 0.40f;
            float ventHz = Mathf.Lerp(1180f, 180f, SmoothStep(0f, 0.92f, u));
            float ventEnv = SmoothStep(0f, 0.025f, t) * (1f - SmoothStep(0.18f, 0.46f, t));
            float vent = SvfBandpass(p + brown * 1.9f, ventHz, 0.80f, ref vent1, ref vent2) * ventEnv * 0.95f;

            samples[i] = SvfLowpass(clack + vent, 3000f, 0.707f, ref lp1, ref lp2);
        }
        return samples;
    }

    // Кульминация эвакуации (1.35 с): плотный глубокий выпуск волны и мощный восходящий поток воздуха в небо
    static float[] SynthesizeComplete()
    {
        const float duration = 1.35f;
        int n = Mathf.RoundToInt(duration * SampleRate);
        var samples = new float[n];
        var rng = new System.Random(9105);
        var pink = new PinkNoiseState();
        float brown = 0f, mod = 0f;
        float body1 = 0f, body2 = 0f, rush1 = 0f, rush2 = 0f, crisp1 = 0f, crisp2 = 0f, lp1 = 0f, lp2 = 0f;

        for (int i = 0; i < n; i++)
        {
            float t = (float)i / SampleRate;
            float u = Mathf.Clamp01(t / duration);
            float p = pink.Next(rng);
            brown += 0.028f * (p - brown);
            mod += 0.004f * (((float)rng.NextDouble() * 2f - 1f) - mod);
            float swirl = Mathf.Clamp(1f + mod * 1.5f, 0.70f, 1.30f);

            float boomHz = Mathf.Lerp(112f, 36f, Mathf.Clamp01(t / 0.16f));
            float boom = Mathf.Sin(2f * Mathf.PI * boomHz * t) * SmoothStep(0f, 0.008f, t) * Mathf.Exp(-t * 8.5f) * 0.78f;
            float snap = SvfBandpass(p, 2100f, 1.15f, ref crisp1, ref crisp2) * Mathf.Exp(-t * 45f) * 0.42f;

            float rushEnv = SmoothStep(0.01f, 0.10f, t) * Mathf.Exp(-Mathf.Max(0f, t - 0.12f) * 2.20f) * swirl;
            float rushHz = Mathf.Lerp(280f, 2200f, Mathf.Sqrt(u));
            float rush = SvfBandpass(p, rushHz, 0.78f, ref rush1, ref rush2) * rushEnv * 0.98f;
            float windBody = SvfBandpass(brown * 3.5f, Mathf.Lerp(140f, 420f, u), 0.70f, ref body1, ref body2) * rushEnv * 0.90f;

            samples[i] = SvfLowpass(boom + snap + rush + windBody, 4400f, 0.707f, ref lp1, ref lp2);
        }
        return samples;
    }

    static float SmoothStep(float edge0, float edge1, float x)
    {
        float t = Mathf.Clamp01((x - edge0) / (edge1 - edge0));
        return t * t * (3f - 2f * t);
    }

    struct PinkNoiseState
    {
        float b0, b1, b2, b3, b4, b5, b6;

        public float Next(System.Random rng)
        {
            float w = (float)rng.NextDouble() * 2f - 1f;
            b0 = 0.99886f * b0 + w * 0.0555179f;
            b1 = 0.99332f * b1 + w * 0.0750759f;
            b2 = 0.96900f * b2 + w * 0.1538520f;
            b3 = 0.86650f * b3 + w * 0.3104856f;
            b4 = 0.55000f * b4 + w * 0.5329522f;
            b5 = -0.7616f * b5 - w * 0.0168980f;
            float pink = (b0 + b1 + b2 + b3 + b4 + b5 + b6 + w * 0.5362f) * 0.11f;
            b6 = w * 0.115926f;
            return pink;
        }
    }

    static float SvfBandpass(float input, float fc, float q, ref float ic1eq, ref float ic2eq)
    {
        float g = Mathf.Tan(Mathf.PI * Mathf.Clamp(fc, 40f, 16000f) / SampleRate);
        float k = 1f / Mathf.Max(0.4f, q);
        float a1 = 1f / (1f + g * (g + k));
        float a2 = g * a1;
        float a3 = g * a2;
        float v3 = input - ic2eq;
        float v1 = a1 * ic1eq + a2 * v3;
        float v2 = ic2eq + a2 * ic1eq + a3 * v3;
        ic1eq = 2f * v1 - ic1eq;
        ic2eq = 2f * v2 - ic2eq;
        return v1 * k;
    }

    static float SvfLowpass(float input, float fc, float q, ref float ic1eq, ref float ic2eq)
    {
        float g = Mathf.Tan(Mathf.PI * Mathf.Clamp(fc, 40f, 16000f) / SampleRate);
        float k = 1f / Mathf.Max(0.4f, q);
        float a1 = 1f / (1f + g * (g + k));
        float a2 = g * a1;
        float a3 = g * a2;
        float v3 = input - ic2eq;
        float v1 = a1 * ic1eq + a2 * v3;
        float v2 = ic2eq + a2 * ic1eq + a3 * v3;
        ic1eq = 2f * v1 - ic1eq;
        ic2eq = 2f * v2 - ic2eq;
        return v2;
    }

    static void WriteMonoWav(string path, float[] samples, float targetPeak, bool loopable, StringBuilder log)
    {
        int fadeIn = loopable ? 0 : Mathf.RoundToInt(SampleRate * 0.006f);
        int fadeOut = loopable ? 0 : Mathf.RoundToInt(SampleRate * 0.032f);
        float Edge(int idx)
        {
            if (loopable)
                return 1f;
            return Mathf.Clamp01(idx / (float)Mathf.Max(1, fadeIn))
                 * Mathf.Clamp01((samples.Length - 1 - idx) / (float)Mathf.Max(1, fadeOut));
        }

        float peak = 0f;
        for (int i = 0; i < samples.Length; i++)
            peak = Mathf.Max(peak, Mathf.Abs(samples[i]) * Edge(i));
        float gain = peak > 0f ? targetPeak / peak : 1f;

        using var writer = new BinaryWriter(File.Create(path), Encoding.ASCII);
        int bytes = samples.Length * 2;
        writer.Write(Encoding.ASCII.GetBytes("RIFF"));
        writer.Write(36 + bytes);
        writer.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)1);
        writer.Write(SampleRate);
        writer.Write(2 * SampleRate);
        writer.Write((short)2);
        writer.Write((short)16);
        writer.Write(Encoding.ASCII.GetBytes("data"));
        writer.Write(bytes);
        for (int i = 0; i < samples.Length; i++)
            writer.Write((short)Mathf.RoundToInt(Mathf.Clamp(samples[i] * Edge(i) * gain, -1f, 1f) * short.MaxValue));
        log.AppendLine($"sound {path}: {samples.Length * 1000 / SampleRate} ms");
    }
}
