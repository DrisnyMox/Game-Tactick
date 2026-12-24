using UnityEngine;
using UnityEngine.UI;

/// <summary>Кольцо и искры вокруг иконки верстака. Одна сетка, без объектов частиц и игрового Random.</summary>
[RequireComponent(typeof(CanvasRenderer))]
public sealed class WorkbenchBurst : MaskableGraphic
{
    float progress;
    bool forged, levelUp;

    public void Show(float t, Color tint, bool result, bool upgrade)
    {
        enabled = t < 1;
        if (!enabled)
            return;
        color = tint;
        forged = result;
        levelUp = upgrade;
        progress = t;
        SetVerticesDirty();
    }

    protected override void OnPopulateMesh(VertexHelper mesh)
    {
        mesh.Clear();
        var bounds = GetPixelAdjustedRect();
        var center = bounds.center;
        float t = progress;
        float size = bounds.width * 0.5f;
        var hot = Color.Lerp(color, Color.white, 0.68f);
        float ring = Mathf.Clamp01(t * 1.55f);
        float radius = size * Mathf.Lerp(0.32f, 0.95f, 1 - Mathf.Pow(1 - ring, 3));
        if (ring < 1)
        {
            Arc(mesh, center, radius, 5f * (1 - ring) + 1, 0, 2 * Mathf.PI, color, 0.55f * (1 - ring));
            for (int i = 0; i < 4; i++)
                Arc(mesh, center, radius * 0.86f, 2.5f, ring * 1.4f + i * Mathf.PI * 0.5f,
                    1.24f, hot, 1 - ring * ring);
        }
        if (!forged)
            return;

        // Дуги расходятся сразу. Золотое кольцо повышения уровня догоняет их вторым импульсом.
        var gold = new Color(1, 0.78f, 0.29f);
        if (levelUp && t > 0.25f)
        {
            float wave = (t - 0.25f) / 0.75f;
            Arc(mesh, center, size * (0.6f + wave * 0.38f), 3f, 0, Mathf.PI * 2, gold, 1 - wave);
        }
        int count = levelUp ? 30 : 20;
        for (int i = 0; i < count; i++)
        {
            float delay = 0.055f * (i % 4);
            float life = (t - delay) / (0.55f + 0.04f * (i % 8));
            if (life <= 0 || life >= 1)
                continue;
            float angle = i * 2.399963f;
            var direction = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
            float distance = size * (0.50f + (0.43f + (i % 5) * 0.04f) * (2 - life) * life);
            var p = center + direction * distance + Vector2.down * (23 * life * life);
            var tangent = (direction * (1.2f - life) + Vector2.down * (0.38f * life)).normalized;
            var ink = levelUp && i % 2 == 0 ? gold : i % 3 == 0 ? hot : color;
            float alpha = Mathf.Min(life * 12, 1 - life * life);
            Ray(mesh, p, tangent, 4 + 17 * (1 - life), 1.8f, ink, alpha);
            if (i % 4 == 0)
            {
                float length = 2 + 8 * Mathf.Sin(Mathf.PI * life);
                Ray(mesh, p, Vector2.up, length, 2, hot, alpha);
                Ray(mesh, p, Vector2.right, length, 2, hot, alpha);
            }
        }
    }

    static void Ray(VertexHelper mesh, Vector2 p, Vector2 dir, float length, float halfWidth, Color tint, float alpha)
    {
        int start = mesh.currentVertCount;
        var side = new Vector2(-dir.y, dir.x) * halfWidth;
        Color clear = new Color(tint.r, tint.g, tint.b, 0);
        tint.a = alpha;
        mesh.AddVert(p, tint, Vector2.zero);
        mesh.AddVert(p + dir * length * 0.6f, clear, Vector2.zero);
        mesh.AddVert(p + side, clear, Vector2.zero);
        mesh.AddVert(p - dir * length, clear, Vector2.zero);
        mesh.AddVert(p - side, clear, Vector2.zero);
        for (int i = 0; i < 4; i++)
            mesh.AddTriangle(start, start + i + 1, start + (i + 1) % 4 + 1);
    }

    static void Arc(VertexHelper mesh, Vector2 center, float radius, float width, float start, float sweep, Color tint, float alpha)
    {
        int steps = Mathf.CeilToInt(sweep * 13);
        Color clear = new Color(tint.r, tint.g, tint.b, 0);
        tint.a = alpha;
        float step = sweep / steps;
        float cos = Mathf.Cos(step), sin = Mathf.Sin(step);
        var dir = new Vector2(Mathf.Cos(start), Mathf.Sin(start));
        for (int i = 0; i <= steps; i++)
        {
            var edge = dir * width;
            var point = center + dir * radius;
            int n = mesh.currentVertCount;
            mesh.AddVert(point - edge, clear, Vector2.zero);
            mesh.AddVert(point, tint, Vector2.zero);
            mesh.AddVert(point + edge, clear, Vector2.zero);
            if (i > 0)
                for (int j = n; j <= n + 1; j++)
                {
                    mesh.AddTriangle(j - 3, j, j + 1);
                    mesh.AddTriangle(j - 3, j + 1, j - 2);
                }
            dir = new Vector2(dir.x * cos - dir.y * sin, dir.y * cos + dir.x * sin);
        }
    }
}
