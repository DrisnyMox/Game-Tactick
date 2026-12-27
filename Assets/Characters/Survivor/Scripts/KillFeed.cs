using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Лента событий в правом верхнем углу. Цвет имени указывает команду, точные попадания отмечены отдельно.
/// Строка видна lineTime секунд, строк не больше maxLines. Игрок подписан «вы».
/// Слушает CharacterHealth.Killed. Объект с этим компонентом ставит Tools/Unity/SetupHitFeedback.cs.
/// </summary>
public class KillFeed : MonoBehaviour
{
    [Tooltip("Персонаж игрока: в ленте он подписан «вы»")]
    [SerializeField] CharacterHealth player;
    [SerializeField] float lineTime = 5f;
    [SerializeField] int maxLines = 5;

    static readonly Color BlueTeam = new(0.435f, 0.659f, 1f);
    static readonly Color RedTeam = new(1f, 0.435f, 0.435f);
    static readonly Color Headshot = new(1f, 0.627f, 0.125f);

    struct Line
    {
        public ColoredLine text;
        public float time;
    }

    readonly List<Line> lines = new();
    // Отступ букв от верхнего края строки, пиксели
    const float TextTop = 3f;

    void Awake() => HudCanvas.Create("Kill Feed Canvas", HudCanvas.FeedOrder, this, Draw);

    void OnEnable() => CharacterHealth.Killed += Character_Killed;

    void OnDisable() => CharacterHealth.Killed -= Character_Killed;

    // Строка собирается один раз при получении события: куски с цветом команды вместо тегов <color>
    void Character_Killed(CharacterHealth victim, CharacterHealth killer, bool headshot)
    {
        var text = new ColoredLine(headshot ? 4 : 3);
        text.Set(0, Name(killer), TeamColor(killer));
        text.Set(1, "  →  ", Color.white);
        text.Set(2, Name(victim), TeamColor(victim));
        if (headshot)
            text.Set(3, "  меткий выстрел", Headshot);
        lines.Add(new Line { text = text, time = Time.time });
        if (lines.Count > maxLines)
            lines.RemoveAt(0);
    }

    string Name(CharacterHealth character) => character == player ? "вы" : character.name;

    static Color TeamColor(CharacterHealth character) => character.Team == 0 ? BlueTeam : RedTeam;

    void Draw(HudCanvas canvas)
    {
        if (ArenaLoadingScreen.IsShown || SettingsMenu.IsOpen || LoopGui.ModalOpen ||
            RaidDirector.Current && RaidDirector.Current.InventoryOpen)
            return;
        // Циклом, а не RemoveAll с лямбдой: лямбда, которая читает поле, выделяет память при каждом вызове
        for (int i = lines.Count - 1; i >= 0; i--)
            if (Time.time - lines[i].time > lineTime)
                lines.RemoveAt(i);
        if (lines.Count == 0)
            return;

        int fontSize = Mathf.Clamp(Screen.height / 44, 11, 28);
        float y = 10f + fontSize * 2f;
        foreach (var line in lines)
        {
            float age = Time.time - line.time;
            float alpha = Mathf.Clamp01((lineTime - age) * 2.5f);
            float width = line.text.Width(canvas, fontSize) + fontSize;
            float x = Screen.width - 20 - width + fontSize * (1 - WorkbenchScreen.EaseOut(age / 0.22f));
            canvas.Alpha = alpha;
            canvas.Strip(new Rect(x, y, width, fontSize * 1.65f), BaseScreenUI.Border, 0.8f);
            line.text.Draw(canvas, x + fontSize * 0.55f, y + TextTop, fontSize * 1.6f, fontSize);
            y += fontSize * 1.84f;
        }
    }
}
