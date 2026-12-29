using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Jobs.LowLevel.Unsafe;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;
using Debug = UnityEngine.Debug;

// Генерация карты: раскладка, перенос её в воксели, меши всех чанков
public partial class VoxelArena
{
    /// <summary>
    /// Генерирует карту за несколько кадров: пока джобы считают, кадры идут, и экран загрузки показывает
    /// GenerationStage и GenerationProgress. По готовности — событие Generated
    /// </summary>
    public void StartGeneration()
    {
        if (IsGenerating)
            throw new InvalidOperationException("Карта уже генерируется");
        // Первый шаг сразу: к выходу из метода IsGenerating уже стоит, и экран загрузки открыт. Дальше — пачками FrameBudget
        generationRoutine = GenerateSteps(true);
        generationRoutine.MoveNext();
    }

    // Джобы генерации читают и пишут воксели: сначала они должны закончиться
    void AbortGeneration()
    {
        pendingLayout?.Finish().Dispose();
        generationJobs.Complete();
        // Память частей освобождает сама корутина, а оборванная до этого не дошла
        ((IDisposable)decorateParts)?.Dispose();
        foreach (var batch in meshBatches)
        {
            if (!batch.scheduled)
                continue;
            batch.handle.Complete();
            batch.tasks.Dispose();
            batch.data.Dispose();
        }
        if (genWaterTop.IsCreated) genWaterTop.Dispose();
        if (genFlags.IsCreated) genFlags.Dispose();
        if (rebuildOrigins.IsCreated) rebuildOrigins.Dispose();
        if (rebuildFaces.IsCreated) rebuildFaces.Dispose();
    }

    /// <summary>Генерирует карту сразу, в этом же вызове</summary>
    public void Generate()
    {
        if (IsGenerating)
            throw new InvalidOperationException("Карта уже генерируется");
        var steps = GenerateSteps(false);
        while (steps.MoveNext()) { }
    }

    // Без рабочих потоков: столбцов переноса раскладки и срезов вокселей (один Z) в одной пачке
    const int ColumnsPerPart = 32768, SlicesPerPart = 32;

    // Доли шагов в GenerationProgress: раскладка, воксели, меши чанков, склейка узлов
    const float VoxelsFrom = 0.15f, MeshesFrom = 0.25f, CombineFrom = 0.9f;

    // spread — ждать джобы, отпуская кадры (yield), а не останавливая главный поток
    IEnumerator GenerateSteps(bool spread)
    {
        IsGenerating = true;
        GenerationProgress = 0f;
        GenerationStage = "Раскладка карты";
        ClearFragments();
        GenerationStarted?.Invoke();
        generateTimer.Restart();
        // Перестроятся все чанки: очередь правок прошлой карты не нужна
        dirtyChunks.Clear();
        meshQueue.Clear();
        MeshRebuildActive = false;
        waterMap.DropUpdates();

        if (ChunkSize % cellVoxels != 0)
            throw new InvalidOperationException($"cellVoxels = {cellVoxels}: размер чанка {ChunkSize} должен делиться на него");

        Biome = generation.shape switch
        {
            ArenaShape.RustAtoll => ArenaBiome.RustAtoll,
            ArenaShape.Terraces => ArenaBiome.Terraces,
            ArenaShape.Jungle => ArenaBiome.Jungle,
            _ => ArenaBiomes.Resolve(generation.biome, generation.seed),
        };
        int k = cellVoxels;
        // Без рабочих потоков (WebGL) джобы считает главный поток: они делятся на пачки, чтобы кадр не вставал
        bool parts = spread && JobsUtility.JobWorkerCount == 0;
        pendingLayout = ArenaLayoutGenerator.Schedule(generation, Biome, dims.x / k, dims.y / k, dims.z / k, k, parts);
        while (parts && pendingLayout.NextPart())
            yield return null;
        if (spread)
            while (!pendingLayout.IsCompleted)
                yield return FrameBudget.Waiting;
        // Раскладка прошлой карты (null — карта первая) нужна до готовности новой
        var layout = pendingLayout.Finish();
        pendingLayout = null;
        Layout?.Dispose();
        Layout = layout;
        double layoutMs = generateTimer.Elapsed.TotalMilliseconds;

        GenerationStage = "Воксели";
        GenerationProgress = VoxelsFrom;
        int columns = dims.x * dims.z;
        // Persistent: джобы могут идти дольше четырёх кадров, которые живёт TempJob
        genWaterTop = new NativeArray<int>(columns, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
        genFlags = new NativeArray<byte>(columns, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);

        var expand = new ExpandLayoutJob
        {
            dims = dims,
            cellVoxels = k,
            layoutSizeX = Layout.sizeX,
            layoutSizeZ = Layout.sizeZ,
            cellHeight = Layout.height,
            cellWaterTop = Layout.waterTop,
            cellFlags = Layout.flags,
            waterDrop = Layout.waterDropVoxels,
            grassRaise = Layout.grassRaiseVoxels,
            fineSurface = Layout.fineSurface,
            cellSurface = Layout.surface,
            seaTop = Layout.seaLevel * k - Layout.waterDropVoxels,
            height = columnHeight,
            waterTop = genWaterTop,
            flags = genFlags,
        };
        int partColumns = parts ? ColumnsPerPart : columns;
        for (int from = 0; from < columns; from += partColumns)
        {
            expand.startColumn = from;
            generationJobs = expand.Schedule(math.min(partColumns, columns - from), dims.x);
            if (parts)
            {
                generationJobs.Complete();
                yield return null;
            }
        }

        var fill = new ArenaGenerateJob
        {
            dims = dims,
            snowLine = ArenaBiomes.SnowLine(Biome, generation.highHeight) * k,
            height = columnHeight,
            waterTop = genWaterTop,
            flags = genFlags,
            voxels = voxels,
        };
        int partSlices = parts ? SlicesPerPart : dims.z;
        for (int from = 0; from < dims.z; from += partSlices)
        {
            fill.startZ = from;
            generationJobs = fill.Schedule(math.min(partSlices, dims.z - from), 8, generationJobs);
            if (parts)
            {
                generationJobs.Complete();
                yield return null;
            }
        }

        if (parts)
        {
            decorateParts = ArenaDecorator.Parts(voxels, dims, cellVoxels, Layout, columnHeight, Biome, generation.seed, generation.wallHeight);
            while (decorateParts.MoveNext())
                yield return null;
            decorateParts = null;
        }
        else
        {
            generationJobs = ArenaDecorator.Schedule(voxels, dims, cellVoxels, Layout, columnHeight, Biome, generation.seed, generation.wallHeight, generationJobs);
        }
        // Карта воды — по готовым вокселям: постройки и камни уже стоят в воде
        int partRows = parts ? SlicesPerPart : waterMap.Rows;
        for (int from = 0; from < waterMap.Rows; from += partRows)
        {
            generationJobs = waterMap.ScheduleDepth(voxels, dims, genWaterTop, from, math.min(partRows, waterMap.Rows - from), generationJobs);
            if (parts)
            {
                generationJobs.Complete();
                yield return null;
            }
        }
        generationJobs = waterMap.ScheduleShore(generationJobs);
        if (parts)
        {
            generationJobs.Complete();
            yield return null;
        }
        for (int from = 0; from < waterMap.Rows; from += partRows)
        {
            generationJobs = waterMap.ScheduleEncode(from, math.min(partRows, waterMap.Rows - from), generation.shape != ArenaShape.Base, generationJobs);
            if (parts)
            {
                generationJobs.Complete();
                yield return null;
            }
        }
        JobHandle.ScheduleBatchedJobs();
        if (spread)
            while (!generationJobs.IsCompleted)
                yield return FrameBudget.Waiting;
        generationJobs.Complete();
        waterMap.Apply(transform.position, voxelSize);

        genWaterTop.Dispose();
        genFlags.Dispose();
        yield return null;

        VoxelBlocks.WritePalette(paletteTexture, ArenaBiomes.Palette(Biome));
        ApplyBiomeWater();

        BaseOne = CellTop(Layout.baseOne);
        BaseTwo = CellTop(Layout.baseTwo);
        GateOne = CellTop(Layout.gates[0]);
        GateTwo = CellTop(Layout.gates[1]);

        double fillMs = generateTimer.Elapsed.TotalMilliseconds - layoutMs;

        GenerationStage = "Меши чанков";
        GenerationProgress = MeshesFrom;
        rebuilding.Clear();
        for (int c = 0; c < chunks.Length; c++)
            rebuilding.Add(c);

        yield return null;
        var rebuild = RebuildSteps(spread);
        while (rebuild.MoveNext())
            yield return rebuild.Current;
        GenerationStage = "Склейка узлов";
        var combine = CombineSteps(spread);
        while (combine.MoveNext())
            yield return combine.Current;
        // Обработчики Generated ставят добычу, точки эвакуации и рейдеров: им своя пачка
        yield return null;
        LastGenerateMs = generateTimer.Elapsed.TotalMilliseconds;

        Debug.Log($"[Arena] Сид {generation.seed}, биом {ArenaBiomes.DisplayName(Biome)}: " +
                  $"участков {Layout.regionCount}, рамп {Layout.rampCount}, выровнено {Layout.flattenedRegions}, " +
                  $"по сетке: базы связаны {Layout.basesConnected}, точки захвата достижимы {Layout.capturePointsReachable}, " +
                  $"деревьев {Layout.trees.Length}, камней {Layout.rocks.Length}, " +
                  $"раскладка {layoutMs:0} мс, воксели {fillMs:0} мс, меши {LastMeshMs:0} мс, " +
                  $"меши в Unity и коллайдеры {LastApplyMs:0} мс, склейка узлов {LastCombineMs:0} мс, " +
                  $"всего {LastGenerateMs:0} мс" + (spread ? " (по кадрам, с ожиданием кадров)" : ""));

        IsGenerating = false;
        GenerationProgress = 1f;
        GenerationStage = null;
        Generated?.Invoke();
    }
}
