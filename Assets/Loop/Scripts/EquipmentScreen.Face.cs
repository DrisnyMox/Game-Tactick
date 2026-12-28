using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Редактор лица — страница окна снаряжения: слева готовые лица и разделы, справа ползунки, цвета и формы бровей,
/// посередине лицо игрока крупным планом. Всё видно на персонаже сразу. Выход любым путём сохраняет лицо в профиль,
/// «Вернуть как было» отменяет всё, что сделано с открытия страницы. Шлем на это время снимается с модели.
/// </summary>
public partial class EquipmentScreen
{
    enum FaceSection { Face, Eyes, Brows, Nose, Jaw, Mouth, Hair }

    readonly struct Trait
    {
        public readonly string name;
        public readonly Func<FaceLook, float> get;
        public readonly Action<FaceLook, float> set;

        public Trait(string name, FaceShape shape)
        {
            this.name = name;
            get = look => look[shape];
            set = (look, value) => look[shape] = value;
        }

        public Trait(string name, Func<FaceLook, float> get, Action<FaceLook, float> set)
        {
            this.name = name;
            this.get = get;
            this.set = set;
        }
    }

    static readonly string[] SectionNames = { "Лицо", "Глаза", "Брови", "Нос", "Челюсть", "Рот", "Волосы" };

    static readonly Trait[][] Traits =
    {
        new Trait[]
        {
            new("Ширина лица", FaceShape.FaceWidth), new("Скулы", FaceShape.Cheekbones), new("Щёки", FaceShape.Cheeks),
            new("Лоб", FaceShape.Forehead)
        },
        new Trait[]
        {
            new("Размер", FaceShape.EyeSize), new("Разрез", FaceShape.EyeOpen), new("Наклон", FaceShape.EyeTilt),
            new("Расстояние", FaceShape.EyeSpacing), new("Высота", FaceShape.EyeHeight), new("Глубина", FaceShape.EyeDepth)
        },
        new Trait[]
        {
            new("Высота", l => l.browHeight, (l, v) => l.browHeight = v), new("Расстояние", l => l.browSpacing, (l, v) => l.browSpacing = v),
            new("Наклон", l => l.browTilt, (l, v) => l.browTilt = v), new("Толщина", l => l.browThickness, (l, v) => l.browThickness = v),
            new("Надбровье", FaceShape.BrowRidge)
        },
        new Trait[]
        {
            new("Длина", FaceShape.NoseLength), new("Ширина ноздрей", FaceShape.NoseWidth), new("Ширина спинки", FaceShape.NoseBridgeWidth),
            new("Горбинка", FaceShape.NoseBridge), new("Выступ кончика", FaceShape.NoseTip), new("Вздёрнутость", FaceShape.NoseTipUp)
        },
        new Trait[]
        {
            new("Ширина челюсти", FaceShape.JawWidth), new("Угол челюсти", FaceShape.JawHeight), new("Длина подбородка", FaceShape.ChinLength),
            new("Ширина подбородка", FaceShape.ChinWidth), new("Выступ подбородка", FaceShape.ChinForward)
        },
        new Trait[]
        {
            new("Ширина", FaceShape.MouthWidth), new("Высота", FaceShape.MouthSize), new("Положение", FaceShape.MouthHeight),
            new("Выступ", FaceShape.MouthForward), new("Верхняя губа", FaceShape.UpperLip), new("Нижняя губа", FaceShape.LowerLip),
            new("Изгиб верхней губы", FaceShape.LipBow), new("Полнота к краям", FaceShape.LipSides), new("Линия рта", FaceShape.LipLine),
            new("Уголки", FaceShape.MouthCorners)
        },
        new Trait[] { }
    };

    // Высота кадра и сдвиг точки взгляда вверх от середины лица, м
    static readonly (float height, float lift)[] FaceViews =
        { (0.44f, 0.0f), (0.25f, 0.022f), (0.25f, 0.034f), (0.27f, -0.018f), (0.33f, -0.045f), (0.25f, -0.054f), (0.52f, 0.01f) };

    CharacterFace face;
    RectTransform facePage, faceControls;
    ScrollRect faceScroll;
    Button faceButton, faceUndo;
    Text faceSectionTitle;
    readonly List<Button> sectionButtons = new();
    readonly List<Button> presetButtons = new();
    readonly List<(Slider slider, Text value, Trait trait)> faceSliders = new();
    readonly List<(Image frame, Func<FaceLook, bool> chosen)> faceChoices = new();
    readonly List<GameObject> hiddenByFace = new();
    FaceSection faceSection;
    FaceLook faceBefore;
    string faceTitleBefore;
    bool faceRefreshing;

    bool FaceOpen => faceBefore != null;

    void BuildFaceButton()
    {
        face = player.GetComponent<CharacterFace>();
        faceButton = MakeButton("Face editor", window, "Изменить лицо", OpenFace);
        AddLeadingGlyph(faceButton, EquipmentGlyph.Kind.ZoomIn, Aqua);
    }

    void OpenFace()
    {
        if (!isOpen || FaceOpen || DialogOpen)
            return;
        if (!facePage)
            BuildFacePage();
        faceBefore = Profile.Current.face.Clone();
        faceTitleBefore = title.text;
        hiddenByFace.Clear();
        foreach (Transform child in window)
            if (child.gameObject.activeSelf && child != facePage && child != title.transform && child != closeButton.transform &&
                child != preview.transform && child.name is not ("Header" or "Divider"))
            {
                child.gameObject.SetActive(false);
                hiddenByFace.Add(child.gameObject);
            }
        fullBodyButton.gameObject.SetActive(false);
        title.text = "ВНЕШНОСТЬ";
        facePage.gameObject.SetActive(true);
        // Шлем закрывает лицо: на модели его нет, в профиле он остаётся надетым
        DressWithoutHelmet();
        LayoutFacePage();
        SelectSection(FaceSection.Face);
    }

    void CloseFace()
    {
        Profile.Current.face = face.Look.Clone();
        Profile.Save();
        faceBefore = null;
        facePage.gameObject.SetActive(false);
        foreach (var item in hiddenByFace)
            item.SetActive(true);
        fullBodyButton.gameObject.SetActive(true);
        title.text = faceTitleBefore;
        LayoutWindow();
        Gear.Dress(worn, Profile.Worn(), changeWeapon: false);
        preview.Focus(null);
        Refresh();
        EventSystem.current.SetSelectedGameObject(faceButton.gameObject);
    }

    void DressWithoutHelmet()
    {
        var pieces = new List<GearPiece>();
        foreach (var piece in Profile.Worn())
            if (Gear.Slot(piece.kind) != GearSlot.Head)
                pieces.Add(piece);
        Gear.Dress(worn, pieces, changeWeapon: false);
    }

    void BuildFacePage()
    {
        facePage = PrepRect("Face page", window, TopLeft, Vector2.zero, Vector2.zero);
        StretchIn(facePage, 0, 0, 1, 1, 0, 0, 0, 0);

        var left = Plate("Face sections", facePage, Panel, true);
        for (int i = 0; i < SectionNames.Length; i++)
        {
            var section = (FaceSection)i;
            var button = MakeButton(SectionNames[i], left, SectionNames[i], () => SelectSection(section), 25);
            PlaceUI((RectTransform)button.transform, 16, 16 + i * 70, 268, 60);
            sectionButtons.Add(button);
        }
        float top = 16 + SectionNames.Length * 70 + 18;
        var heading = LabelUI("Presets title", left, "Готовые лица", 23, Muted, true);
        PlaceUI(heading.rectTransform, 20, top, 260, 30);
        for (int i = 0; i < FacePresets.Count; i++)
        {
            int index = i;
            var button = MakeButton($"Preset {i + 1}", left, FacePresets.Name(i), () => Change(look => FacePresets.Apply(index, look)), 20);
            PlaceUI((RectTransform)button.transform, 16 + i % 2 * 137, top + 38 + i / 2 * 57, 131, 49);
            presetButtons.Add(button);
        }

        var right = Plate("Face controls", facePage, Panel, true);
        faceSectionTitle = LabelUI("Face section", right, "", 28, Ink, true);
        PlaceUI(faceSectionTitle.rectTransform, 24, 16, 400, 40);
        faceScroll = BuildScroll(right);
        faceControls = faceScroll.content;

        var random = MakeButton("Random face", right, "Случайное лицо", () => Change(look =>
        {
            var roll = FaceLook.Random();
            look.shapes = roll.shapes;
            (look.eyeColor, look.browStyle, look.browColor, look.lipColor) = (roll.eyeColor, roll.browStyle, roll.browColor, roll.lipColor);
            (look.browHeight, look.browSpacing, look.browTilt, look.browThickness) =
                (roll.browHeight, roll.browSpacing, roll.browTilt, roll.browThickness);
        }), 22);
        var reset = MakeButton("Reset section", right, "Сбросить раздел", ResetSection, 22);
        faceUndo = MakeButton("Undo face", right, "Вернуть как было", () => ShowFace(faceBefore.Clone()), 22);
        var done = MakeButton("Face done", right, "Готово", CloseFace, 26, primary: true);
        StretchIn((RectTransform)random.transform, 0, 0, 0.5f, 0, 20, 164, -6, 224);
        StretchIn((RectTransform)reset.transform, 0.5f, 0, 1, 0, 6, 164, -20, 224);
        StretchIn((RectTransform)faceUndo.transform, 0, 0, 1, 0, 20, 92, -20, 152);
        StretchIn((RectTransform)done.transform, 0, 0, 1, 0, 20, 18, -20, 82);
    }

    void LayoutFacePage()
    {
        float width = layoutSize.x, height = layoutSize.y;
        const float leftWidth = 300f, rightWidth = 470f, top = 146f;
        float contentWidth = Mathf.Min(width - Margin * 2f, 1900f);
        float left = (width - contentWidth) * 0.5f;
        float right = width - left - rightWidth;
        PlaceUI((RectTransform)facePage.Find("Face sections"), left, top, leftWidth, 16 + SectionNames.Length * 70 + 18 + 38 + (FacePresets.Count + 1) / 2 * 57 + 10);
        PlaceUI((RectTransform)facePage.Find("Face controls"), right, top, rightWidth, height - top - Bottom);
        PlaceUI((RectTransform)faceScroll.transform, 0, 66, rightWidth - 2f, height - top - Bottom - 66 - 236);
        float centerLeft = left + leftWidth, centerWidth = right - centerLeft;
        preview.SetFraming((centerLeft + centerWidth * 0.5f) / width, (height - HeaderHeight) * 0.5f / height,
            (centerWidth - 20f) / width, (height - HeaderHeight - 20f) / height);
        PlaceUI((RectTransform)preview.transform, centerLeft, HeaderHeight, centerWidth, height - HeaderHeight);
        glow.anchorMin = glow.anchorMax = new Vector2((centerLeft + centerWidth * 0.5f) / width, 0.5f);
        radar.anchorMin = radar.anchorMax = new Vector2(glow.anchorMin.x, (height - HeaderHeight) * 0.5f / height);
    }

    void SelectSection(FaceSection value)
    {
        faceSection = value;
        for (int i = 0; i < sectionButtons.Count; i++)
        {
            var colors = sectionButtons[i].colors;
            colors.normalColor = i == (int)value ? new Color32(39, 94, 98, 255) : Surface;
            sectionButtons[i].colors = colors;
        }
        EventSystem.current.SetSelectedGameObject(sectionButtons[(int)value].gameObject);
        faceSectionTitle.text = SectionNames[(int)value];
        var (height, lift) = FaceViews[(int)value];
        preview.FocusFace(height, lift);
        BuildControls();
    }

    void BuildControls()
    {
        foreach (Transform child in faceControls)
            Destroy(child.gameObject);
        faceSliders.Clear();
        faceChoices.Clear();
        float y = 6f;
        foreach (var trait in Traits[(int)faceSection])
        {
            AddSlider(trait, y);
            y += 64f;
        }
        y += 8f;
        switch (faceSection)
        {
            case FaceSection.Eyes:
                y = AddColors("Цвет глаз", FaceLook.EyeColors, y, look => look.eyeColor, (look, i) => look.eyeColor = i);
                break;
            case FaceSection.Brows:
                y = AddBrows(y);
                y = AddColors("Цвет бровей", FaceLook.BrowColors, y, look => look.browColor, (look, i) => look.browColor = i);
                break;
            case FaceSection.Hair:
                y = AddHair(y - 8f);
                y = AddColors("Цвет волос", FaceLook.HairColors, y, look => look.hairColor, (look, i) => look.hairColor = i);
                break;
            case FaceSection.Mouth:
                y = AddColors("Помада", FaceLook.LipColors, y, look => look.lipColor, (look, i) => look.lipColor = i);
                break;
        }
        // Раздел выше панели прокручивается, новый раздел всегда открывается сверху
        faceControls.sizeDelta = new Vector2(0f, y);
        faceControls.anchoredPosition = Vector2.zero;
        faceScroll.StopMovement();
        RefreshFaceControls();
    }

    void AddSlider(Trait trait, float y)
    {
        const float width = 422f;
        var name = LabelUI(trait.name, faceControls, trait.name, 22, Ink);
        PlaceUI(name.rectTransform, 24, y, 300, 28);
        var value = LabelUI("Value", faceControls, "0", 20, Muted);
        value.alignment = TextAnchor.MiddleRight;
        PlaceUI(value.rectTransform, 24 + width - 90, y, 90, 28);

        var rect = PrepRect("Slider " + trait.name, faceControls, TopLeft, Vector2.zero, Vector2.zero);
        PlaceUI(rect, 24, y + 28, width, 30);
        // Невидимая подложка ловит нажатие по всей высоте строки, а не только по тонкой дорожке
        rect.gameObject.AddComponent<Image>().color = Color.clear;
        var track = Plate("Track", rect, Border, true);
        StretchIn(track, 0, 0.5f, 1, 0.5f, 0, -4, 0, 4);
        var zero = Plate("Zero", rect, Muted);
        StretchIn(zero, 0.5f, 0.5f, 0.5f, 0.5f, -1, -9, 1, 9);
        var area = PrepRect("Handle area", rect, TopLeft, Vector2.zero, Vector2.zero);
        StretchIn(area, 0, 0, 1, 1, 11, 0, -11, 0);
        var handle = Plate("Handle", area, Color.white, true);
        handle.pivot = new Vector2(0.5f, 0.5f);
        handle.sizeDelta = new Vector2(22, 0);
        var image = handle.GetComponent<Image>();
        image.raycastTarget = true;
        var slider = rect.gameObject.AddComponent<Slider>();
        slider.targetGraphic = image;
        slider.handleRect = handle;
        slider.minValue = -1f;
        slider.maxValue = 1f;
        var colors = ColorBlock.defaultColorBlock;
        colors.normalColor = Aqua;
        colors.highlightedColor = colors.selectedColor = Color.Lerp(Aqua, Color.white, 0.45f);
        colors.pressedColor = Color.white;
        slider.colors = colors;
        slider.onValueChanged.AddListener(v =>
        {
            if (faceRefreshing)
                return;
            // Возле середины ползунок прилипает к нулю: исходную черту легко вернуть рукой
            if (Mathf.Abs(v) < 0.03f)
                v = 0f;
            Change(look => trait.set(look, v));
        });
        faceSliders.Add((slider, value, trait));
    }

    float AddColors(string caption, Color[] palette, float y, Func<FaceLook, int> get, Action<FaceLook, int> set)
    {
        var name = LabelUI(caption, faceControls, caption, 22, Ink);
        PlaceUI(name.rectTransform, 24, y, 300, 28);
        const float side = 38f, step = 42.6f;
        for (int i = 0; i < palette.Length; i++)
        {
            int index = i;
            var color = palette[i];
            color.a = 1f;
            AddChoice($"{caption} {i + 1}", new Rect(24 + i * step, y + 34, side, side), color, look => get(look) == index,
                () => Change(look => set(look, index)));
        }
        return y + 34f + side + 8f;
    }

    float AddBrows(float y)
    {
        const float width = 100f, height = 46f;
        for (int i = 0; i < FaceLook.BrowStyles; i++)
        {
            int index = i;
            var tile = AddChoice($"Brows {i + 1}", new Rect(24 + i % 4 * 107.4f, y + i / 4 * 53f, width, height), Surface,
                look => look.browStyle == index, () => Change(look => look.browStyle = index));
            var picture = PrepRect("Brow", tile, TopLeft, Vector2.zero, Vector2.zero).gameObject.AddComponent<RawImage>();
            StretchIn(picture.rectTransform, 0, 0, 1, 1, 4, 0, -4, 0);
            picture.texture = face.BrowAtlas;
            picture.uvRect = new Rect(i % 2 * 0.5f, (3 - i / 2) * 0.25f, 0.5f, 0.25f);
            picture.color = Ink;
            picture.raycastTarget = false;
        }
        return y + 2 * 53f + 8f;
    }

    float AddHair(float y)
    {
        const float width = 206f, height = 60f;
        for (int i = 0; i < FaceLook.HairNames.Length; i++)
        {
            int index = i;
            var tile = AddChoice($"Hair {i + 1}", new Rect(24 + i % 2 * 215f, y + i / 2 * 69f, width, height), Surface,
                look => look.hair == index, () => Change(look => look.hair = index));
            var caption = LabelUI("Caption", tile, FaceLook.HairNames[i], 21, Ink);
            caption.alignment = TextAnchor.MiddleCenter;
            StretchIn(caption.rectTransform, 0, 0, 1, 1, 6, 0, -6, 0);
        }
        return y + (FaceLook.HairNames.Length + 1) / 2 * 69f + 8f;
    }

    RectTransform AddChoice(string name, Rect place, Color color, Func<FaceLook, bool> chosen, UnityEngine.Events.UnityAction pick)
    {
        var rect = Plate(name, faceControls, Color.white, true);
        PlaceUI(rect, place.x, place.y, place.width, place.height);
        var image = rect.GetComponent<Image>();
        image.raycastTarget = true;
        var button = rect.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        var colors = ColorBlock.defaultColorBlock;
        colors.normalColor = color;
        colors.highlightedColor = colors.selectedColor = Color.Lerp(color, Color.white, 0.22f);
        colors.pressedColor = Color.Lerp(color, Color.black, 0.2f);
        button.colors = colors;
        button.onClick.AddListener(pick);
        var frame = Plate("Frame", rect, Color.white, true);
        StretchIn(frame, 0, 0, 1, 1, -3, -3, 3, 3);
        var outline = frame.GetComponent<Image>();
        outline.sprite = Outline;
        faceChoices.Add((outline, chosen));
        return rect;
    }

    void ResetSection() => Change(look =>
    {
        foreach (var trait in Traits[(int)faceSection])
            trait.set(look, 0f);
        switch (faceSection)
        {
            case FaceSection.Eyes: look.eyeColor = 0; break;
            case FaceSection.Brows: look.browStyle = look.browColor = 0; break;
            case FaceSection.Mouth: look.lipColor = 0; break;
            case FaceSection.Hair: (look.hair, look.hairColor) = (new FaceLook().hair, 0); break;
        }
    });

    void Change(Action<FaceLook> edit)
    {
        var look = face.Look.Clone();
        edit(look);
        ShowFace(look);
    }

    void ShowFace(FaceLook look)
    {
        face.Show(look);
        RefreshFaceControls();
    }

    void RefreshFaceControls()
    {
        faceRefreshing = true;
        foreach (var (slider, value, trait) in faceSliders)
        {
            float v = trait.get(face.Look);
            slider.SetValueWithoutNotify(v);
            int shown = Mathf.RoundToInt(v * 100f);
            value.text = shown > 0 ? $"+{shown}" : shown.ToString();
        }
        foreach (var (frame, chosen) in faceChoices)
        {
            bool on = chosen(face.Look);
            frame.color = on ? Aqua : Border;
        }
        faceRefreshing = false;
    }
}
