using System;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// Карта воды арены для шейдера VoxelWater: у каждого столбца вокселей глубина и расстояние до берега.
/// Заменяет текстуру глубины сцены: в WebGL она стоит лишнего прохода или копии, а вода в игре не течёт и не ломается,
/// поэтому карту достаточно посчитать один раз при генерации. По ней вода темнеет с глубиной и пенится у берега.
/// </summary>
sealed class WaterMap : IDisposable
{
    static readonly int MapId = Shader.PropertyToID("_WaterMap");
    static readonly int RectId = Shader.PropertyToID("_WaterMapRect");
    static readonly int ScaleId = Shader.PropertyToID("_WaterMapScale");

    // Сколько вокселей в единице каждого канала. Глубже DepthRange и дальше ShoreRange вода одинаковая
    public const float DepthRange = 24f, ShoreRange = 24f;

    readonly int2 size;
    readonly Texture2D texture;
    NativeArray<byte> depth;
    NativeArray<float> shore;
    // Верх воды по столбцам, в вокселях: по нему эффекты (WaterFx) знают, где поверхность
    NativeArray<byte> top;

    public WaterMap(int2 size)
    {
        this.size = size;
        texture = new Texture2D(size.x, size.y, TextureFormat.RG16, true, true)
        {
            name = "Water Map",
            // За краем карты — океан: он продолжает крайние тексели
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
        };
        depth = new NativeArray<byte>(size.x * size.y, Allocator.Persistent);
        shore = new NativeArray<float>(size.x * size.y, Allocator.Persistent);
        top = new NativeArray<byte>(size.x * size.y, Allocator.Persistent);
    }

    public int Rows => size.y;

    /// <summary>Верх воды в столбце, в вокселях; 0 — воды нет. Читать после готовности карты</summary>
    public int TopAt(int x, int z) => top[z * size.x + x];

    /// <summary>Глубина воды в столбце, в вокселях; 0 — воды нет. Читать после готовности карты</summary>
    public int DepthAt(int x, int z) => depth[z * size.x + x];

    /// <summary>Глубина воды в столбцах rows строк, начиная с fromRow</summary>
    public JobHandle ScheduleDepth(NativeArray<byte> voxels, int3 dims, NativeArray<int> waterTop, int fromRow, int rows, JobHandle after) =>
        new WaterDepthJob
        {
            dims = dims,
            startRow = fromRow,
            voxels = voxels,
            waterTop = waterTop,
            depth = depth,
            shore = shore,
            top = top,
        }.Schedule(rows, 16, after);

    public JobHandle ScheduleShore(JobHandle after) => new WaterShoreJob { size = size, shore = shore }.Schedule(after);

    /// <summary>
    /// Пиксели карты в rows строках, начиная с fromRow. Нужны глубина и берег всей карты.
    /// deepRing — у края карты дно обрывается (вылазка), а не уходит вниз полого (база)
    /// </summary>
    public JobHandle ScheduleEncode(int fromRow, int rows, bool deepRing, JobHandle after) =>
        new WaterEncodeJob
        {
            size = size,
            startRow = fromRow,
            depth = depth,
            shore = shore,
            pixels = texture.GetPixelData<ushort>(0),
            reefShape = deepRing ? WaterEncodeJob.DeepRing : WaterEncodeJob.Slope,
        }.Schedule(rows, 16, after);

    /// <summary>Отдаёт готовую карту видеокарте и всем материалам воды. Джобы должны закончиться</summary>
    public void Apply(Vector3 origin, float voxelSize)
    {
        texture.Apply(true, false);
        Shader.SetGlobalTexture(MapId, texture);
        Shader.SetGlobalVector(RectId, new Vector4(origin.x, origin.z, 1f / (size.x * voxelSize), 1f / (size.y * voxelSize)));
        Shader.SetGlobalVector(ScaleId, new Vector4(DepthRange * voxelSize, ShoreRange * voxelSize, 0f, 0f));
    }

    public void Dispose()
    {
        depth.Dispose();
        shore.Dispose();
        top.Dispose();
        Object.Destroy(texture);
    }
}
