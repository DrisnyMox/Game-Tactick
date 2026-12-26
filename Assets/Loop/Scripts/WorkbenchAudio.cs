using UnityEngine;

/// <summary>
/// Звуки верстака: работа инструментом, затем звон готовой вещи. Кнопки и отказы звучат как у торговца (TraderAudio).
/// Источники живут на базе, чтобы закрытие окна не обрывало звук. Записи собирает Tools/Audio/build_workbench_sounds.py.
/// </summary>
[System.Serializable]
internal sealed class WorkbenchAudio
{
    // Звон вступает, когда удар молота уже отзвучал, а вещь в окне выросла до полного размера
    const double RewardDelay = 0.26;

    [Tooltip("Изготовление вещи, дубли чередуются")]
    [SerializeField] AudioClip[] craft;
    [Tooltip("Изготовление припасов, дубли чередуются")]
    [SerializeField] AudioClip[] supply;
    [SerializeField] AudioClip ready, rare, levelUp;
    [Range(0, 1)] [SerializeField] float workVolume = 0.8f;
    [Range(0, 1)] [SerializeField] float rewardVolume = 0.7f;

    TraderAudio controls;
    AudioSource work, previousWork, reward, previousReward;
    int take;

    public void Initialize(GameObject hub, TraderAudio trader)
    {
        if (craft.Length == 0 || supply.Length == 0 || !ready || !rare || !levelUp ||
            System.Array.Exists(craft, clip => !clip) || System.Array.Exists(supply, clip => !clip))
            throw new System.InvalidOperationException("BaseHub: проверь звуки верстака. Их ставит Tools/Unity/SetupWorkbenchAudio.cs.");
        controls = trader;
        work = TraderAudio.Source(hub, 40);
        previousWork = TraderAudio.Source(hub, 40);
        reward = TraderAudio.Source(hub, 40);
        previousReward = TraderAudio.Source(hub, 40);
    }

    public void Select(bool step = false) => controls.Select(step);
    public void Failed() => controls.Failed();

    /// <summary>Готова вещь: новый уровень комплекта важнее её качества</summary>
    public void Crafted(GearQuality quality, bool leveledUp)
    {
        Work(craft);
        // При повторе звон прошлой вещи дозвучивает сам: оборванный колокольчик режет слух
        (reward, previousReward) = (previousReward, reward);
        reward.clip = leveledUp ? levelUp : quality >= GearQuality.Purple ? rare : ready;
        reward.volume = rewardVolume;
        reward.PlayScheduled(AudioSettings.dspTime + RewardDelay);
    }

    /// <summary>Готовы припасы: рядовая работа, без звона</summary>
    public void Supplied() => Work(supply);

    void Work(AudioClip[] takes)
    {
        // Хвост прошлого удара доигрывает во втором источнике, а больше двух сразу не звучит
        (work, previousWork) = (previousWork, work);
        work.clip = takes[take++ % takes.Length];
        work.volume = workVolume;
        work.Play();
    }
}
