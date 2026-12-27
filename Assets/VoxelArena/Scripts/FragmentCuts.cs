using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Jobs;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// Дыры в NavMesh под улёгшимися обломками (упавшее дерево, кусок постройки): боты обходят завал, а не бьются в него.
/// NavMeshObstacle вырезает дыру в готовом NavMesh, область из-за обломка не пересобирается.
/// Обломок делится на куски (FragmentCutJob), у куска своя коробка по его блокам: ствол не вырезает место у кроны,
/// а в рухнувшем доме остаются дверь и пол. Кусок, который бот перепрыгнет или под которым пройдёт, дыры не даёт.
/// </summary>
sealed class FragmentCuts : IDisposable
{
    // Меньше трёх вокселей в любую сторону — мелочь, её бот перешагнёт или перепрыгнет
    const float MinSize = 0.7f;

    /// <summary>Дыра одного обломка: его номер в all, препятствия и место, которое они занимают вместе</summary>
    struct Cut
    {
        public int id;
        public List<NavMeshObstacle> obstacles;
        public Bounds bounds;
    }

    readonly VoxelArena arena;
    readonly float agentHeight, jumpHeight;
    readonly Dictionary<VoxelFragment, Cut> cuts = new();
    // NavMeshObstacle — компонент Unity, в нативную коллекцию его не положить: списки и сами препятствия берутся повторно
    readonly Stack<List<NavMeshObstacle>> freeLists = new();
    readonly Stack<NavMeshObstacle> freeObstacles = new();
    // Куски всех обломков для связок швов и куски последнего обломка для препятствий
    NativeList<SeamCut> all = new(256, Allocator.Persistent);
    NativeList<Bounds> pieces = new(32, Allocator.Persistent);
    int lastId;

    /// <summary>Сколько коробок сейчас вырезано из NavMesh</summary>
    public int Count => all.Length;
    /// <summary>Куски всех обломков. Массив годен до следующего Refresh</summary>
    public NativeArray<SeamCut> All => all.AsArray();

    /// <param name="jumpHeight">Преграду не выше этого над землёй бот перепрыгнет</param>
    public FragmentCuts(VoxelArena arena, float agentHeight, float jumpHeight)
    {
        this.arena = arena;
        this.agentHeight = agentHeight;
        this.jumpHeight = jumpHeight;
    }

    public void Dispose()
    {
        all.Dispose();
        pieces.Dispose();
    }

    /// <summary>
    /// Приводит дыру к тому, как обломок лежит сейчас: старая снимается, а если он улёгся, вырезается новая.
    /// changed — где изменилось, в вокселях от угла арены. false — ничего не изменилось
    /// </summary>
    public bool Refresh(VoxelFragment fragment, out Bounds changed)
    {
        bool removed = Remove(fragment, out changed);
        if (!fragment.Resting || !Add(fragment, out var added))
            return removed;
        if (removed)
            changed.Encapsulate(added);
        else
            changed = added;
        return true;
    }

    bool Add(VoxelFragment fragment, out Bounds bounds)
    {
        bounds = default;
        var whole = fragment.LocalBounds;
        if (Mathf.Max(whole.size.x, whole.size.y, whole.size.z) < MinSize)
            return false;

        var pose = fragment.GridPose;
        int first = all.Length;
        new FragmentCutJob
        {
            voxels = arena.Voxels,
            dims = arena.Dims,
            voxelSize = arena.VoxelSize,
            fragment = ++lastId,
            boxes = fragment.Boxes,
            whole = whole,
            position = pose.position - arena.transform.position,
            rotation = pose.rotation,
            agentHeight = agentHeight,
            jumpHeight = jumpHeight,
            cuts = all,
            pieces = pieces,
        }.Run();
        if (pieces.IsEmpty)
            return false;

        var obstacles = freeLists.Count > 0 ? freeLists.Pop() : new List<NavMeshObstacle>();
        bounds.SetMinMax(all[first].min, all[first].max);
        for (int i = 0; i < pieces.Length; i++)
        {
            var obstacle = freeObstacles.Count > 0 ? freeObstacles.Pop() : CreateObstacle();
            obstacle.transform.SetPositionAndRotation(pose.position, pose.rotation);
            obstacle.center = pieces[i].center;
            obstacle.size = pieces[i].size;
            obstacle.enabled = true;
            obstacles.Add(obstacle);
            bounds.Encapsulate(all[first + i].min);
            bounds.Encapsulate(all[first + i].max);
        }
        cuts.Add(fragment, new Cut { id = lastId, obstacles = obstacles, bounds = bounds });
        return true;
    }

    bool Remove(VoxelFragment fragment, out Bounds bounds)
    {
        bool known = cuts.Remove(fragment, out var cut);
        bounds = cut.bounds;
        if (!known)
            return false;
        new RemoveCutsJob { fragment = cut.id, cuts = all }.Run();
        foreach (var obstacle in cut.obstacles)
        {
            obstacle.enabled = false;
            freeObstacles.Push(obstacle);
        }
        cut.obstacles.Clear();
        freeLists.Push(cut.obstacles);
        return true;
    }

    // Стоит отдельным объектом: сдвинувшийся обломок дыру не тащит за собой, она снимается и вырезается заново
    NavMeshObstacle CreateObstacle()
    {
        var root = new GameObject("Fragment Cut");
        root.transform.SetParent(arena.transform, false);
        var obstacle = root.AddComponent<NavMeshObstacle>();
        obstacle.enabled = false;
        obstacle.shape = NavMeshObstacleShape.Box;
        // Обломок уже лежит: ждать, пока он успокоится, второй раз незачем
        obstacle.carveOnlyStationary = false;
        obstacle.carving = true;
        return obstacle;
    }
}
