using System;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// Карта воды арены для шейдера VoxelWater: у каждого столбца вокселей глубина и расстояние до берега.
/// Заменяет текстуру глубины сцены: в WebGL она стоит лишнего прохода или копии. Целиком карта считается один раз,
/// при генерации; когда вода заливает вырытую яму (WaterFloodJob), пересчитывается только участок вокруг неё (UpdatePack).
/// По карте вода темнеет с глубиной и пенится у берега.
/// </summary>
sealed class WaterMap : IDisposable
{
    static readonly int MapId = Shader.PropertyToID("_WaterMap");
    static readonly int RectId = Shader.PropertyToID("_WaterMapRect");
    static readonly int ScaleId = Shader.PropertyToID("_WaterMapScale");

    // Сколько вокселей в единице каждого канала. Глубже DepthRange и дальше ShoreRange вода одинаковая
    public const float DepthRange = 24f, ShoreRange = 24f;
    // Дальше этого до берега не считается: новая вода меняет расстояния не дальше FarShore от себя
    public const float FarShore = ShoreRange * 2f;
    // Строк участка в одной пачке пересчёта пикселей
    const int RowsPerPack = 48;

    readonly int2 size;
    readonly Texture2D texture;
    NativeArray<byte> depth;
    NativeArray<float> shore;
    // Верх воды по столбцам, в вокселях: по нему эффекты (WaterFx) знают, где поверхность
    NativeArray<byte> top;
    WaterEncodeJob.Reef reef;

    // Новая вода с прошлого пересчёта: столбцы [changedMin, changedMax)
    int2 changedMin = int.MaxValue, changedMax = int.MinValue;
    // Идущий пересчёт: участок пикселей и его следующая строка. Строк не осталось — текстура ждёт отправки
    int2 encodeMin, encodeMax;
    int encodeRow;
    bool updating;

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

    /// <summary>Верх и глубина воды по столбцам: их меняет WaterFloodJob, после неё — MarkFlooded</summary>
    public NativeArray<byte> Top => top;
    public NativeArray<byte> Depth => depth;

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

    public JobHandle ScheduleShore(JobHandle after) =>
        new WaterShoreJob { size = size, max = size, depth = depth, shore = shore }.Schedule(after);

    /// <summary>
    /// Пиксели карты в rows строках, начиная с fromRow. Нужны глубина и берег всей карты.
    /// deepRing — у края карты дно обрывается (вылазка), а не уходит вниз полого (база)
    /// </summary>
    public JobHandle ScheduleEncode(int fromRow, int rows, bool deepRing, JobHandle after)
    {
        reef = deepRing ? WaterEncodeJob.DeepRing : WaterEncodeJob.Slope;
        return EncodeJob(fromRow, 0, size.x).Schedule(rows, 16, after);
    }

    WaterEncodeJob EncodeJob(int fromRow, int fromColumn, int toColumn) => new()
    {
        size = size,
        startRow = fromRow,
        fromColumn = fromColumn,
        toColumn = toColumn,
        depth = depth,
        shore = shore,
        pixels = texture.GetPixelData<ushort>(0),
        reefShape = reef,
    };

    /// <summary>Отдаёт готовую карту видеокарте и всем материалам воды. Джобы должны закончиться</summary>
    public void Apply(Vector3 origin, float voxelSize)
    {
        texture.Apply(true, false);
        Shader.SetGlobalTexture(MapId, texture);
        Shader.SetGlobalVector(RectId, new Vector4(origin.x, origin.z, 1f / (size.x * voxelSize), 1f / (size.y * voxelSize)));
        Shader.SetGlobalVector(ScaleId, new Vector4(DepthRange * voxelSize, ShoreRange * voxelSize, 0f, 0f));
    }

    /// <summary>В столбцах от min до max включительно появилась вода: участок пересчитает UpdatePack</summary>
    public void MarkFlooded(int2 min, int2 max)
    {
        changedMin = math.min(changedMin, min);
        changedMax = math.max(changedMax, max + 1);
    }

    /// <summary>Карта генерируется заново: недосчитанные участки прошлой не нужны</summary>
    public void DropUpdates()
    {
        changedMin = int.MaxValue;
        changedMax = int.MinValue;
        updating = false;
    }

    /// <summary>
    /// Пачка пересчёта после затопления (FrameBudget): расстояния до берега, потом пиксели по RowsPerPack строк, потом
    /// отправка текстуры. Затопленное по ходу ждёт следующего пересчёта. false — пересчитывать нечего
    /// </summary>
    public bool UpdatePack()
    {
        if (!updating)
        {
            if (math.any(changedMin >= changedMax))
                return false;
            int2 min = math.max(changedMin - (int)FarShore, 0), max = math.min(changedMax + (int)FarShore, size);
            changedMin = int.MaxValue;
            changedMax = int.MinValue;
            new WaterShoreJob { size = size, min = min, max = max, restart = true, depth = depth, shore = shore }.Run();
            // Пиксель сглажен по соседям: меняется и кайма вокруг участка
            encodeMin = math.max(min - WaterEncodeJob.Blur, 0);
            encodeMax = math.min(max + WaterEncodeJob.Blur, size);
            encodeRow = encodeMin.y;
            updating = true;
            return true;
        }
        if (encodeRow < encodeMax.y)
        {
            int rows = math.min(RowsPerPack, encodeMax.y - encodeRow);
            EncodeJob(encodeRow, encodeMin.x, encodeMax.x).Run(rows);
            encodeRow += rows;
            return true;
        }
        texture.Apply(true, false);
        updating = false;
        return true;
    }

    public void Dispose()
    {
        depth.Dispose();
        shore.Dispose();
        top.Dispose();
        Object.Destroy(texture);
    }
}
