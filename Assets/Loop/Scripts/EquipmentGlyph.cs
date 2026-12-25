using UnityEngine;
using UnityEngine.UI;

/// <summary>Графика окна снаряжения. Координаты от верхнего левого угла, в единицах макета.</summary>
[RequireComponent(typeof(CanvasRenderer))]
public sealed class EquipmentGlyph : MaskableGraphic
{
    public enum Kind { Crest, Stats, Close, ZoomIn, ZoomOut, Sort, Warning, Info, Check, Next, Radar, Hammer, BrokenShield, Lock }

    [SerializeField] Kind symbol;
    public Kind Symbol
    {
        get => symbol;
        set
        {
            if (symbol == value)
                return;
            symbol = value;
            SetVerticesDirty();
        }
    }

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        var rect = GetPixelAdjustedRect();
        var size = symbol switch
        {
            Kind.Crest => new Vector2(34f, 38f),
            Kind.Radar => new Vector2(300f, 300f),
            _ => new Vector2(24f, 24f)
        };
        float scale = Mathf.Min(rect.width / size.x, rect.height / size.y);
        if (scale <= 0f)
            return;

        var center = rect.center;
        var half = size * 0.5f;
        Color32 ink = color;
        var clear = ink;
        clear.a = 0;
        // На Canvas фона lossyScale меняется при облёте камеры. Сглаживание задаём в пикселях.
        // При отключении окна uGUI может завершать пересчёт уже без активного Canvas.
        float pixelScale = canvas != null ? canvas.scaleFactor : 1f;
        float feather = Mathf.Min(0.8f, 0.5f / (scale * pixelScale));
        float radius = symbol == Kind.Check ? 1.15f : 0.95f;

        void Stroke(float width)
        {
            // У линии тоньше пикселя уменьшаем непрозрачность, не перекрещивая края полосы.
            radius = Mathf.Max(width * 0.5f, feather);
            ink.a = (byte)Mathf.RoundToInt(color.a * 255f * width / (2f * radius));
        }

        void Vertex(Vector2 p, Color32 tint)
        {
            var pos = new Vector3(center.x + (p.x - half.x) * scale, center.y + (half.y - p.y) * scale);
            vh.AddVert(pos, tint, Vector4.zero);
        }

        void Quad(int a, int b, int c, int d)
        {
            vh.AddTriangle(a, b, c);
            vh.AddTriangle(c, d, a);
        }

        void Fill(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
        {
            int i = vh.currentVertCount;
            Vertex(a, ink);
            Vertex(b, ink);
            Vertex(c, ink);
            Vertex(d, ink);
            Quad(i, i + 1, i + 2, i + 3);
        }

        void Section(Vector2 p, Vector2 normal)
        {
            var edge = normal * (radius + feather);
            var solid = normal * (radius - feather);
            Vertex(p - edge, clear);
            Vertex(p - solid, ink);
            Vertex(p + solid, ink);
            Vertex(p + edge, clear);
        }

        void Join(int a, int b)
        {
            for (int i = 0; i < 3; i++)
                Quad(a + i, b + i, b + i + 1, a + i + 1);
        }

        void Line(float x, float y, float endX, float endY, float cap = 0.55f)
        {
            var from = new Vector2(x, y);
            var to = new Vector2(endX, endY);
            var dir = (to - from).normalized;
            var normal = new Vector2(-dir.y, dir.x);
            int i = vh.currentVertCount;
            Section(from - dir * cap, normal);
            Section(to + dir * cap, normal);
            Join(i, i + 4);
        }

        void Arc(Vector2 origin, float r, float start = 0f, float sweep = 2f * Mathf.PI)
        {
            // Не больше 15° на сегмент у значков и пяти единиц длины у больших дуг.
            int count = Mathf.CeilToInt(sweep * Mathf.Max(12f / Mathf.PI, r / 5f));
            float cos = Mathf.Cos(sweep / count), sin = Mathf.Sin(sweep / count);
            var radial = new Vector2(Mathf.Cos(start), Mathf.Sin(start));
            Section(origin + radial * r, -radial);
            for (int i = 0; i < count; i++)
            {
                radial = new Vector2(cos * radial.x - sin * radial.y, sin * radial.x + cos * radial.y);
                int next = vh.currentVertCount;
                Section(origin + radial * r, -radial);
                Join(next - 4, next);
            }
        }

        switch (symbol)
        {
            case Kind.BrokenShield:
                Stroke(1.7f);
                Line(10.5f, 2, 3, 5);
                Line(3, 5, 3, 13);
                Line(3, 13, 5, 17);
                Line(5, 17, 8, 19);
                Line(14.5f, 2.5f, 21, 5);
                Line(21, 5, 21, 13);
                Line(21, 13, 19, 17);
                Line(19, 17, 12, 22);
                Fill(new(14, 1), new(10, 11), new(7, 13), new(7, 12));
                Fill(new(7, 13), new(10, 10), new(17, 10), new(14, 13));
                Fill(new(17, 10), new(17, 11), new(9, 22), new(14, 12));
                break;
            case Kind.Lock:
                Stroke(1.8f);
                Arc(new(12, 9), 5, Mathf.PI, Mathf.PI);
                Line(7, 9, 7, 11);
                Line(17, 9, 17, 11);
                Line(4, 11, 20, 11);
                Line(4, 11, 4, 21);
                Line(20, 11, 20, 21);
                Line(4, 21, 20, 21);
                Line(12, 15, 12, 17);
                break;
            case Kind.Radar:
                Stroke(0.7f);
                Arc(half, 125f);
                Stroke(1f);
                const int ticks = 116;
                for (int i = 0; i < ticks; i++)
                {
                    float angle = i * (2f * Mathf.PI / ticks);
                    var dir = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                    var a = half + dir * 126.5f;
                    var b = half + dir * 131.5f;
                    Line(a.x, a.y, b.x, b.y, 0f);
                }
                Stroke(0.8f);
                const float inner = 108f;
                const float length = 2f * Mathf.PI * inner;
                // Внутренний контур макета: длинная дуга 70, зазор 8, короткая 12, зазор 70.
                for (float s = 0f; s < length; s += 160f)
                {
                    Arc(half, inner, s / inner, Mathf.Min(70f, length - s) / inner);
                    if (s + 78f < length)
                        Arc(half, inner, (s + 78f) / inner, 12f / inner);
                }
                Stroke(2f);
                Line(19, 150, 43, 150);
                Line(257, 150, 281, 150);
                Line(150, 19, 150, 43);
                Line(150, 257, 150, 281);
                Arc(half, 130.7f, -151f * Mathf.Deg2Rad, 23.5f * Mathf.Deg2Rad);
                Arc(half, 130.7f, -52.5f * Mathf.Deg2Rad, 23.5f * Mathf.Deg2Rad);
                break;
            case Kind.Hammer:
                Fill(new(1, 20), new(13, 8), new(16, 11), new(4, 23));
                Fill(new(9, 5), new(13, 1), new(23, 11), new(19, 15));
                Fill(new(9, 5), new(13, 1), new(7, 2), new(3, 6));
                break;
            case Kind.Crest:
                Fill(new(1, 6), new(17, 1), new(17, 6), new(6, 9));
                Fill(new(1, 6), new(6, 9), new(6, 16), new(1, 16));
                Fill(new(17, 1), new(33, 6), new(28, 9), new(17, 6));
                Fill(new(28, 9), new(33, 6), new(33, 16), new(28, 16));
                Fill(new(1, 19), new(6, 21), new(6, 24), new(1, 27));
                Fill(new(1, 27), new(6, 24), new(17, 32), new(17, 38));
                Fill(new(28, 21), new(33, 19), new(33, 27), new(28, 24));
                Fill(new(17, 32), new(28, 24), new(33, 27), new(17, 38));
                ink.a = (byte)(ink.a * 0.85f);
                Fill(new(9, 12), new(17, 10), new(17, 28), new(9, 18));
                Fill(new(17, 10), new(25, 12), new(25, 18), new(17, 28));
                break;
            case Kind.Stats:
                Fill(new(3, 13), new(7, 13), new(7, 21), new(3, 21));
                Fill(new(10, 3), new(14, 3), new(14, 21), new(10, 21));
                Fill(new(17, 8), new(21, 8), new(21, 21), new(17, 21));
                break;
            case Kind.Close:
                Line(5, 5, 19, 19);
                Line(19, 5, 5, 19);
                break;
            case Kind.ZoomIn:
            case Kind.ZoomOut:
                Arc(new(10, 10), 7);
                Line(15, 15, 21, 21);
                Line(7, 10, 13, 10);
                if (symbol == Kind.ZoomIn)
                    Line(10, 7, 10, 13);
                break;
            case Kind.Sort:
                Line(3, 6, 14, 6);
                Line(3, 11, 11, 11);
                Line(3, 16, 8, 16);
                Line(18, 4, 18, 20);
                Line(14, 16, 18, 20);
                Line(18, 20, 22, 16);
                break;
            case Kind.Warning:
                Line(12, 3, 2, 21);
                Line(2, 21, 22, 21);
                Line(22, 21, 12, 3);
                Line(12, 9, 12, 14);
                Line(12, 17, 12, 18);
                break;
            case Kind.Info:
                Arc(new(12, 12), 9.5f);
                Line(12, 11, 12, 17);
                Line(12, 7, 12, 8);
                break;
            case Kind.Check:
                Line(4, 12, 9, 17);
                Line(9, 17, 20, 6);
                break;
            case Kind.Next:
                Line(9, 5, 16, 12);
                Line(16, 12, 9, 19);
                break;
            default:
                throw new System.ArgumentOutOfRangeException(nameof(symbol));
        }
    }
}
