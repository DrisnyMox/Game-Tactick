using System;
using System.Collections.Generic;
using UnityEngine;

// Подготовленная запись живёт, пока её использует хотя бы один ствол.
internal sealed class ReloadSound
{
    static readonly Dictionary<(AudioClip, int), ReloadSound> clips = new();
    readonly AudioClip source;
    int users;

    internal AudioClip Clip { get; }

    ReloadSound(AudioClip source, AudioClip clip)
    {
        this.source = source;
        Clip = clip;
    }

    internal static ReloadSound Acquire(AudioClip source, int frames)
    {
        var key = (source, frames);
        if (!clips.TryGetValue(key, out var sound))
        {
            sound = new ReloadSound(source, PrepareClip(source, frames));
            clips.Add(key, sound);
        }
        sound.users++;
        return sound;
    }

    internal void Release()
    {
        if (--users != 0)
            return;

        clips.Remove((source, Clip.samples));
        UnityEngine.Object.Destroy(Clip);
    }

    static AudioClip PrepareClip(AudioClip source, int frames)
    {
        var input = new float[source.samples * source.channels];
        if (!source.GetData(input, 0))
            throw new InvalidOperationException($"{source.name}: не удалось прочитать PCM звука перезарядки");

        var output = frames == source.samples ? input : Stretch(input, source.channels, source.frequency, frames);
        // На границе записи амплитуда может быть ненулевой. Сводим края к тишине, сохраняя длину клипа.
        int fadeIn = Math.Min(frames / 2, Mathf.RoundToInt(source.frequency * 0.003f));
        int fadeOut = Math.Min(frames / 2, Mathf.RoundToInt(source.frequency * 0.012f));
        FadeEdge(output, source.channels, 0, fadeIn, 1);
        FadeEdge(output, source.channels, frames - 1, fadeOut, -1);
        var clip = AudioClip.Create($"{source.name} ({frames} samples)", frames, source.channels, source.frequency, false);
        if (!clip.SetData(output, 0))
        {
            UnityEngine.Object.Destroy(clip);
            throw new InvalidOperationException($"{source.name}: не удалось подготовить звук перезарядки");
        }
        return clip;
    }

    static void FadeEdge(float[] samples, int channels, int firstFrame, int frames, int step)
    {
        float span = Math.Max(1, frames - 1);
        for (int i = 0; i < frames; i++)
        {
            float gain = Mathf.SmoothStep(0f, 1f, i / span);
            int start = (firstFrame + i * step) * channels;
            for (int channel = 0; channel < channels; channel++)
                samples[start + channel] *= gain;
        }
    }

    // WSOLA: меняем расстояние между участками записи, сохраняя частоту отсчётов внутри каждого участка.
    static float[] Stretch(float[] input, int channels, int frequency, int frames)
    {
        int inputFrames = input.Length / channels;
        int window = Math.Min(Math.Min(inputFrames, frames), Mathf.RoundToInt(frequency * 0.04f));
        int overlap = window / 2;
        int hop = window - overlap;
        int search = Mathf.RoundToInt(frequency * 0.012f);
        var output = new float[frames * channels];
        Array.Copy(input, output, window * channels);
        if (window == frames)
            return output;

        var mono = new float[inputFrames];
        for (int i = 0; i < inputFrames; i++)
            for (int channel = 0; channel < channels; channel++)
                mono[i] += input[i * channels + channel];

        int previous = 0;
        double inputStep = (double)(inputFrames - window) / (frames - window);
        for (int start = hop; start + overlap < frames; start += hop)
        {
            int size = Math.Min(window, frames - start);
            int last = inputFrames - size;
            int expected = Mathf.Clamp((int)Math.Round(start * inputStep), previous, last);
            int next = start + size == frames ? last : Align(mono, previous + hop, expected, previous, last, search, overlap);
            int src = next * channels;
            int dst = start * channels;
            for (int i = 0; i < overlap; i++)
            {
                float weight = (i + 1f) / (overlap + 1f);
                for (int channel = 0; channel < channels; channel++)
                {
                    int offset = i * channels + channel;
                    output[dst + offset] = Mathf.LerpUnclamped(output[dst + offset], input[src + offset], weight);
                }
            }
            int blended = overlap * channels;
            Array.Copy(input, src + blended, output, dst + blended, size * channels - blended);
            previous = next;
        }
        return output;
    }

    static int Align(float[] mono, int reference, int expected, int previous, int last, int search, int overlap)
    {
        int first = Math.Max(previous, expected - search);
        int end = Math.Min(last, expected + search);
        float distanceWeight = 0.08f / Math.Max(1, search);
        // Полный поиск нужен только рядом с лучшим совпадением, где важна точность до отсчёта.
        int best = FindMatch(mono, reference, expected, expected, first, end, overlap, 24, 24, distanceWeight);
        best = FindMatch(mono, reference, expected, best, Math.Max(first, best - 23), Math.Min(end, best + 23),
                         overlap, 4, 12, distanceWeight);
        return FindMatch(mono, reference, expected, best, Math.Max(first, best - 3), Math.Min(end, best + 3),
                         overlap, 1, 4, distanceWeight);
    }

    static int FindMatch(float[] mono, int reference, int expected, int best, int first, int end,
                         int overlap, int candidateStep, int sampleStep, float distanceWeight)
    {
        float bestScore = Similarity(mono, reference, best, overlap, sampleStep) -
                          Math.Abs(best - expected) * distanceWeight;
        for (int candidate = first; candidate <= end; candidate += candidateStep)
        {
            float score = Similarity(mono, reference, candidate, overlap, sampleStep) -
                          Math.Abs(candidate - expected) * distanceWeight;
            if (score > bestScore)
            {
                best = candidate;
                bestScore = score;
            }
        }
        return best;
    }

    static float Similarity(float[] mono, int reference, int candidate, int overlap, int step)
    {
        float sum = 0f, energy = 0f;
        for (int i = 0; i < overlap; i += step)
        {
            float a = mono[reference + i], b = mono[candidate + i];
            sum += a * b;
            energy += a * a + b * b;
        }
        return 2f * sum / (energy + 1e-8f);
    }
}
