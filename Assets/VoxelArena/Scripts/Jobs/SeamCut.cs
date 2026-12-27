using Unity.Mathematics;

/// <summary>
/// Кусок обломка у шва для SeamLinksJob: связка сквозь него не ставится. Дыру в NavMesh рвёт NavMeshObstacle, а связка
/// перекинута через шов, и обломок посередине её не рвёт. Всё — в вокселях от угла арены
/// </summary>
public struct SeamCut
{
    /// <summary>Номер обломка в FragmentCuts</summary>
    public int fragment;
    public float3 center, extents;
    /// <summary>Поворот из осей арены в оси коробки</summary>
    public quaternion inverse;
    /// <summary>Коробка вдоль осей арены, куда кусок помещается целиком</summary>
    public float3 min, max;

    /// <summary>Ближе ли точка к куску, чем radius</summary>
    public bool Near(float3 point, float radius)
    {
        if (math.any(point < min - radius) || math.any(point > max + radius))
            return false;
        var outside = math.max(math.abs(math.rotate(inverse, point - center)) - extents, 0f);
        return math.lengthsq(outside) < radius * radius;
    }
}
