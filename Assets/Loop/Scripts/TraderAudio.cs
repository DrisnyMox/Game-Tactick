using UnityEngine;

/// <summary>Короткие 2D-сигналы. Источники живут на базе, чтобы закрытие окна не обрывало звук сделки.</summary>
[System.Serializable]
internal sealed class TraderAudio
{
    [SerializeField] AudioClip buy, sell, undo, error, select;
    [Range(0, 1)] [SerializeField] float dealVolume = 0.78f;
    [Range(0, 1)] [SerializeField] float controlVolume = 0.31f;

    AudioSource controls, current, previous;

    public void Initialize(GameObject hub)
    {
        if (!buy || !sell || !undo || !error || !select || buy == sell)
            throw new System.InvalidOperationException("BaseHub: проверь звуки торговли. Нужны пять клипов и разные сигналы покупки и продажи.");

        controls = Source(hub, 96);
        current = Source(hub, 40);
        previous = Source(hub, 40);
    }

    internal static AudioSource Source(GameObject hub, int priority)
    {
        var source = hub.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.spatialBlend = 0;
        source.dopplerLevel = 0;
        source.priority = priority;
        return source;
    }

    public void Select(bool step = false)
    {
        controls.clip = select;
        controls.pitch = step ? 1.14f : 1f;
        controls.volume = controlVolume * (step ? 0.65f : 1f);
        controls.Play();
    }

    public void Saved(bool sale, bool reversed) =>
        Result(reversed ? undo : sale ? sell : buy);

    public void Failed() => Result(error);

    void Result(AudioClip clip)
    {
        // При быстрых повторах оставляем хвост предыдущего звука и ограничиваем число одновременных голосов.
        (current, previous) = (previous, current);
        current.clip = clip;
        current.volume = dealVolume;
        current.Play();
    }
}
