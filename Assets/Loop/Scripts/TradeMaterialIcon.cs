using UnityEngine;
using UnityEngine.UI;

/// <summary>Материалы базы в изометрии. Один меш на значок, без текстур и камер предпросмотра.</summary>
[RequireComponent(typeof(CanvasRenderer))]
public sealed class TradeMaterialIcon : MaskableGraphic
{
    ItemId item;

    internal void Show(ItemId id)
    {
        item = id;
        SetVerticesDirty();
    }

    protected override void OnPopulateMesh(VertexHelper mesh)
    {
        mesh.Clear();
        var rect = GetPixelAdjustedRect();
        float scale = Mathf.Min(rect.width, rect.height) / 100;
        Vector2 Point(float x, float y, float z) =>
            rect.center + scale * new Vector2((x - y) * 0.84f, 41 - (x + y) * 0.43f - z);

        void Face(Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color tint)
        {
            int n = mesh.currentVertCount;
            mesh.AddVert(a, tint, Vector2.zero);
            mesh.AddVert(b, tint, Vector2.zero);
            mesh.AddVert(c, tint, Vector2.zero);
            mesh.AddVert(d, tint, Vector2.zero);
            mesh.AddTriangle(n, n + 1, n + 2);
            mesh.AddTriangle(n, n + 2, n + 3);
        }

        void Box(float x, float y, float z, float w, float d, float h, Color top)
        {
            var a = Point(x, y, z);
            var b = Point(x + w, y, z);
            var c = Point(x + w, y + d, z);
            var f = Point(x, y + d, z);
            var drop = Vector2.down * (h * scale);
            Face(a, b, c, f, top);
            Face(f, c, c + drop, f + drop, Color.Lerp(top, Color.black, 0.24f));
            Face(c, b, b + drop, c + drop, Color.Lerp(top, Color.black, 0.51f));
        }

        var tint = Items.Tint(item);
        var light = Color.Lerp(tint, Color.white, 0.37f);
        switch (item)
        {
            case ItemId.Wood:
                for (int i = 0; i < 3; i++)
                {
                    float y = 9 + i * 13;
                    Box(1, y, 21, 53, 12, 11, tint);
                    Box(4, y, 9, 53, 12, 11, new Color(0.96f, 0.68f, 0.37f));
                    Box(7 + i * 5, y + 3, 8.8f, 22, 1.8f, 0.2f, tint);
                    Box(35, y + 8, 8.8f, 18, 1, 0.2f, light);
                }
                break;
            case ItemId.Stone:
                Box(4, 8, 12, 24, 24, 25, light);
                Box(9, 10, 5, 17, 19, 7, Color.white);
                Box(29, 6, 20, 22, 22, 17, tint);
                Box(12, 33, 16, 25, 20, 21, new Color(0.72f, 0.78f, 0.84f));
                Box(38, 30, 28, 14, 15, 10, light);
                break;
            case ItemId.Scrap:
                for (int i = 0; i < 3; i++)
                {
                    float z = 31 - i * 11;
                    float x = i == 1 ? -2 : 3;
                    Box(x, 11, z, 51, 34, 7, i == 1 ? tint : new Color(0.66f, 0.75f, 0.82f));
                    Box(x, 11, z, 51, 3, 2, light);
                    Box(x + 21, 11, z, 7, 34, 0.5f, tint);
                    Box(x + 6, 18, z - 1, 5, 5, 1, BorderColor);
                    Box(x + 40, 33, z - 1, 5, 5, 1, BorderColor);
                }
                break;
            case ItemId.Tech:
                Box(1, 1, 19, 54, 54, 9, tint);
                for (int i = 0; i < 5; i++)
                {
                    float p = 12 + i * 7;
                    Box(p, 6, 18, 3, 46, 1, light);
                    Box(5, p, 18, 46, 3, 1, light);
                    Box(p, 49, 17, 4, 6, 2, new Color(1, 0.77f, 0.3f));
                }
                Box(11, 11, 10, 34, 34, 9, BorderColor);
                Box(17, 17, 7, 22, 22, 3, light);
                Box(20, 20, 6, 16, 16, 1, tint);
                break;
            default:
                throw new System.ArgumentOutOfRangeException(nameof(item), item, "Нет значка материала.");
        }
    }

    static readonly Color BorderColor = new Color32(49, 68, 84, 255);
}
