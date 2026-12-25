using UnityEngine;
using UnityEngine.UI;
using static BaseScreenUI;

/// <summary>Короткие эффекты верстака. Все слои создаются один раз, не перехватывают ввод и не меняют профиль.</summary>
public partial class WorkbenchScreen
{
    static readonly Color Gold = new Color32(255, 207, 111, 255);
    WorkbenchBurst previewBurst, rewardBurst;
    Image progressFlash;
    float previewStart, receiptStart, spendStart;
    bool previewPlaying, receiptPlaying, spendPlaying, upgrade, repeat;
    readonly int[] spent = new int[Items.Count];

    internal static void BindPress(Button button, Text label)
    {
        CenterPivot(label.rectTransform);
        button.gameObject.AddComponent<WorkbenchFeedback>().Bind(button, label.rectTransform);
    }

    internal static WorkbenchBurst Burst(RectTransform parent, Rect bounds)
    {
        var burst = Place("Sparks", parent, bounds).gameObject.AddComponent<WorkbenchBurst>();
        burst.raycastTarget = false;
        burst.enabled = false;
        return burst;
    }

    // Все изображения размещены от верхнего левого угла. Масштабируем вокруг центра без смещения.
    internal static void CenterPivot(RectTransform rect)
    {
        rect.anchoredPosition += Vector2.Scale(Vector2.one * 0.5f - rect.pivot, rect.sizeDelta);
        rect.pivot = Vector2.one * 0.5f;
    }

    internal static float EaseOut(float t)
    {
        float r = 1 - Mathf.Clamp01(t);
        return 1 - r * r * r;
    }

    internal static float Pop(float t)
    {
        float r = Mathf.Clamp01(t) - 1;
        return 1 + r * r * (3 * r + 2);
    }

    void StartPreview()
    {
        previewPlaying = true;
        previewStart = Time.unscaledTime;
        AnimatePreview(0);
    }

    void AnimatePreview(float age)
    {
        previewPlaying = age < 0.33f;
        detailIcon.rectTransform.localScale = Vector3.one * Mathf.LerpUnclamped(0.78f, 1, Pop(age / 0.26f));
        previewBurst.Show(age / 0.33f, Aqua, false, false);
    }

    void StartReceipt(bool leveledUp, bool again)
    {
        if (spendPlaying)
            AnimateSpent(1);
        upgrade = leveledUp;
        repeat = again;
        receiptStart = Time.unscaledTime;
        receiptPlaying = true;
        foreach (var (item, count) in crafted.Cost)
            spent[(int)item] += count;
        resultGroup.gameObject.SetActive(true);
        resultGroup.interactable = false;
        AnimateReceipt(0);
    }

    void AnimateReceipt(float age)
    {
        receiptPlaying = age < 0.85f;
        resultGroup.alpha = repeat ? 1 : EaseOut(age / 0.14f);
        resultGroup.interactable = age >= 0.14f;
        resultCard.localScale = Vector3.one * (repeat ? 1 : Mathf.LerpUnclamped(0.94f, 1, Pop(age / 0.24f)));
        var icon = resultIcon.rectTransform;
        icon.localScale = Vector3.one * Mathf.LerpUnclamped(0.48f, 1, Pop(age / 0.34f));
        icon.localRotation = Quaternion.Euler(0, 0, (1 - EaseOut(age / 0.27f)) * -11);
        float flash = Mathf.Sin(Mathf.PI * Mathf.Clamp01(age / 0.44f));
        var tint = resultQuality.color;
        resultGlow.color = new Color(tint.r, tint.g, tint.b, 0.28f + 0.5f * flash);
        rewardBurst.Show(age / 0.8f, tint, true, upgrade);

        for (int i = 0; i < buffRows.Length && buffRows[i].gameObject.activeInHierarchy; i++)
        {
            float t = EaseOut((age - 0.075f - i * 0.038f) / 0.19f);
            var row = buffRows[i];
            row.rectTransform.anchoredPosition = new Vector2(13 + 17 * (1 - t), 0);
            row.color = Color.Lerp(new Color(tint.r, tint.g, tint.b, 0.25f), Ink, t);
        }

        resultPaid.color = Color.Lerp(Ink, Warning, flash);
        resultLevel.color = upgrade ? Gold : Aqua;
        float sweep = Mathf.Clamp01((age - 0.12f) / 0.65f);
        progressFlash.enabled = upgrade && sweep < 1;
        if (progressFlash.enabled)
        {
            progressFlash.rectTransform.sizeDelta = new Vector2(694 * EaseOut(sweep * 1.6f), 58);
            progressFlash.color = new Color(Gold.r, Gold.g, Gold.b, 0.07f * Mathf.Sin(Mathf.PI * sweep));
        }
    }

    void ShowSpent()
    {
        receiptPlaying = false;
        spendStart = Time.unscaledTime;
        spendPlaying = true;
        foreach (var (item, _, delta) in stocks)
        {
            int amount = spent[(int)item];
            delta.enabled = amount != 0;
            if (amount != 0)
                delta.text = $"−{amount}";
        }
        System.Array.Clear(spent, 0, spent.Length);
        AnimateSpent(0);
    }

    void AnimateSpent(float age)
    {
        spendPlaying = age < 1;
        foreach (var (_, count, delta) in stocks)
        {
            if (!delta.enabled)
                continue;
            count.color = Color.Lerp(Warning, Ink, Mathf.SmoothStep(0, 1, age / 0.7f));
            var rect = delta.rectTransform;
            rect.anchoredPosition = new Vector2(rect.anchoredPosition.x, 22 + 12 * EaseOut(age));
            delta.color = new Color(Warning.r, Warning.g, Warning.b, 1 - Mathf.SmoothStep(0, 1, (age - 0.55f) / 0.45f));
            delta.enabled = spendPlaying;
        }
    }

    void UpdateEffects()
    {
        float now = Time.unscaledTime;
        if (previewPlaying)
            AnimatePreview(now - previewStart);
        if (receiptPlaying)
            AnimateReceipt(now - receiptStart);
        if (spendPlaying)
            AnimateSpent(now - spendStart);
    }
}
