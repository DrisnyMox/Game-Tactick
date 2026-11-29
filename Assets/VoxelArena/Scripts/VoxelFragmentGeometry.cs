using System.Collections.Generic;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>Строит меш наружных граней и точное покрытие блоков коробками. Один независимый job на тело.</summary>
[BurstCompile]
internal struct VoxelFragmentGeometry : IJob
{
    public NativeArray<VoxelArena.RemovedVoxel> cells;
    [ReadOnly] public NativeArray<byte> faceSlots;
    [ReadOnly] public NativeArray<VertexAttributeDescriptor> layout;
    public Mesh.MeshData mesh;
    public float size;
    [ReadOnly] public NativeArray<float> densities;
    public NativeList<Bounds> boxes;
    // Масса в кг, центр массы в локальных метрах и границы меша.
    public NativeReference<float> mass;
    public NativeReference<float3> center;
    public NativeReference<Bounds> bounds;

    internal struct Order : IComparer<VoxelArena.RemovedVoxel>
    {
        public int Compare(VoxelArena.RemovedVoxel a, VoxelArena.RemovedVoxel b)
        {
            int y = a.cell.y.CompareTo(b.cell.y);
            if (y != 0) return y;
            int z = a.cell.z.CompareTo(b.cell.z);
            return z != 0 ? z : a.cell.x.CompareTo(b.cell.x);
        }
    }

    struct Quad
    {
        public int3 corner, u, v, normal;
        public byte color;
    }

    public void Execute()
    {
        cells.Sort(new Order());
        var index = new NativeHashMap<int3, int>(cells.Length, Allocator.Temp);
        var min = cells[0].cell;
        var max = min;
        // Центр масс взвешен плотностью: у дерева он ближе к стволу, чем к кроне
        double3 sum = 0;
        double weight = 0;
        for (int i = 0; i < cells.Length; i++)
        {
            var p = cells[i].cell;
            index.Add(p, i);
            min = math.min(min, p);
            max = math.max(max, p);
            double density = densities[cells[i].block];
            sum += (double3)p * density;
            weight += density;
        }
        mass.Value = (float)(weight * size * size * size);
        center.Value = ((float3)(sum / weight) + 0.5f) * size;
        bounds.Value = new Bounds((Vector3)((float3)(max + min + 1) * (0.5f * size)), (Vector3)((float3)(max - min + 1) * size));

        var mask = new NativeArray<byte>(cells.Length, Allocator.Temp);
        var quads = new NativeList<Quad>(Allocator.Temp);
        for (int d = 0; d < 6; d++)
            CollectFaces(d, index, mask, quads);
        WriteMesh(quads);
        BuildBoxes(index, mask);
        quads.Dispose();
        mask.Dispose();
        index.Dispose();
    }

    void CollectFaces(int d, NativeHashMap<int3, int> index, NativeArray<byte> mask, NativeList<Quad> quads)
    {
        int3 n = VoxelSupportJob.Neighbor(d);
        int axis = d >> 1;
        int3 u = VoxelSupportJob.Neighbor(2 * ((axis + 1) % 3) + 1);
        int3 v = VoxelSupportJob.Neighbor(2 * ((axis + 2) % 3) + 1);
        bool positive = (d & 1) != 0;
        int face = axis != 1 ? VoxelBlocks.FaceSide : positive ? VoxelBlocks.FaceTop : VoxelBlocks.FaceBottom;
        for (int i = 0; i < cells.Length; i++)
        {
            var voxel = cells[i];
            mask[i] = index.ContainsKey(voxel.cell + n) ? (byte)0 : faceSlots[voxel.block * 3 + face];
        }
        for (int i = 0; i < cells.Length; i++)
        {
            byte slot = mask[i];
            if (slot == 0) continue;
            int3 p = cells[i].cell;
            int width = 1;
            while (Matches(p + u * width, slot, index, mask)) width++;
            int height = 1;
            while (Row(p + v * height, u, width, slot, index, mask)) height++;
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                    mask[index[p + x * u + y * v]] = 0;
            quads.Add(new Quad
            {
                corner = positive ? p + n : p, normal = n, color = slot,
                u = positive ? u * width : v * height, v = positive ? v * height : u * width
            });
        }
    }

    static bool Matches(int3 p, byte slot, NativeHashMap<int3, int> index, NativeArray<byte> mask)
        => index.TryGetValue(p, out int i) && mask[i] == slot;

    static bool Row(int3 start, int3 axis, int length, byte slot, NativeHashMap<int3, int> index, NativeArray<byte> mask)
    {
        for (int x = 0; x < length; x++)
            if (!Matches(start + x * axis, slot, index, mask)) return false;
        return true;
    }

    void BuildBoxes(NativeHashMap<int3, int> index, NativeArray<byte> mask)
    {
        var right = new int3(1, 0, 0);
        for (int i = 0; i < mask.Length; i++) mask[i] = 1;
        for (int i = 0; i < cells.Length; i++)
        {
            if (mask[i] == 0) continue;
            var p = cells[i].cell;
            int width = 1;
            while (Matches(p + width * right, 1, index, mask)) width++;
            int depth = 1;
            while (Row(p + new int3(0, 0, depth), right, width, 1, index, mask)) depth++;
            int height = 1;
            while (Layer(p + new int3(0, height, 0), width, depth, index, mask)) height++;
            for (int y = 0; y < height; y++)
                for (int z = 0; z < depth; z++)
                    for (int x = 0; x < width; x++)
                        mask[index[p + new int3(x, y, z)]] = 0;
            var extent = new float3(width, height, depth);
            boxes.Add(new Bounds((Vector3)(((float3)p + extent * 0.5f) * size), (Vector3)(extent * size)));
        }
    }

    static bool Layer(int3 p, int width, int depth, NativeHashMap<int3, int> index, NativeArray<byte> mask)
    {
        for (int z = 0; z < depth; z++)
            if (!Row(p + new int3(0, 0, z), new int3(1, 0, 0), width, 1, index, mask)) return false;
        return true;
    }

    void WriteMesh(NativeList<Quad> quads)
    {
        mesh.SetVertexBufferParams(quads.Length * 4, layout);
        mesh.SetIndexBufferParams(quads.Length * 6, IndexFormat.UInt32);
        var positions = mesh.GetVertexData<float3>(0);
        var normals = mesh.GetVertexData<float3>(1);
        var colors = mesh.GetVertexData<Color32>(2);
        var indices = mesh.GetIndexData<uint>();
        for (int i = 0; i < quads.Length; i++)
        {
            var q = quads[i];
            int start = i * 4;
            positions[start] = (float3)q.corner * size;
            positions[start + 1] = (float3)(q.corner + q.u) * size;
            positions[start + 2] = (float3)(q.corner + q.u + q.v) * size;
            positions[start + 3] = (float3)(q.corner + q.v) * size;
            for (int j = 0; j < 4; j++)
            {
                normals[start + j] = q.normal;
                colors[start + j] = new Color32(q.color, 255, 255, 255);
            }
            int t = i * 6;
            indices[t] = (uint)start;
            indices[t + 1] = (uint)(start + 1);
            indices[t + 2] = (uint)(start + 2);
            indices[t + 3] = (uint)start;
            indices[t + 4] = (uint)(start + 2);
            indices[t + 5] = (uint)(start + 3);
        }
        mesh.subMeshCount = 1;
        mesh.SetSubMesh(0, new SubMeshDescriptor(0, indices.Length)
        {
            bounds = bounds.Value, vertexCount = positions.Length
        }, MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices);
    }
}
