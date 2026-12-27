using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Дополняет модель игрока лицом при импорте FBX. Данные (Assets/Characters/Survivor/Face/FaceData.json) считает
/// Tools/Blender/face/export.py. Что меняется в меше:
///  * старые глаза и сплошные ресницы убираются (вершины остаются: по ним маски снаряжения ищут места на теле);
///  * грани лица уходят во второй подмеш со своей текстурой, веки заделаны, третий подмеш — новые ресницы;
///  * внутренний край нижней губы заходит за верхнюю, чтобы между сомкнутыми губами не было щели;
///  * добавляются формы (blend shapes) редактора лица и мимики.
/// FBX не меняется, ссылки префабов на меш остаются. После переимпорта, если поменялись данные, запускать
/// SetupGear.cs и SetupFace.cs: номера вершин в масках снаряжения записаны в префабе.
/// </summary>
public sealed class FaceModelPostprocessor : AssetPostprocessor
{
    const string ModelPath = "Assets/Models/20261121003938_8b8745d5.fbx";
    public const string DataPath = "Assets/Characters/Survivor/Face/FaceData.json";

    // Заполняет JsonUtility. Координаты — Blender: лицом в −Y
#pragma warning disable CS0649
    [Serializable]
    public sealed class Shape
    {
        public string name;
        public float weight;
        public int[] index;
        public float[] delta, normal, lash;
    }

    [Serializable]
    public sealed class Data
    {
        public float[] points;
        public int[] sealIndex;
        public float[] sealDelta;
        public int[] faceTris;
        public float[] faceUv;
        public int[] dropTris;
        public int[] addTris;
        public float[] addUv, addNormals;
        public float[] lashPoints, lashNormals, lashUv;
        public int[] lashTris;
        public float[] eyePoints;
        public int[] eyeTris;
        public float eyeRadius;
        public float[] eyeLeft, eyeRight;
        public float eyeSize, eyeSpacing, eyeHeight, eyeDepth;
        public Shape[] shapes;
    }
#pragma warning restore CS0649

    public static Data Load() => JsonUtility.FromJson<Data>(File.ReadAllText(DataPath));

    public static Vector3 Point(float[] values, int i) => new(-values[i * 3], values[i * 3 + 2], -values[i * 3 + 1]);

    public override uint GetVersion() => 2;

    void OnPostprocessModel(GameObject root)
    {
        if (assetPath != ModelPath)
            return;
        context.DependsOnSourceAsset(DataPath);
        if (!File.Exists(DataPath))
            return;
        var renderer = root.GetComponentInChildren<SkinnedMeshRenderer>();
        int head = Array.FindIndex(renderer.bones, b => b.name == "Head");
        Build(renderer.sharedMesh, Load(), ((ModelImporter)assetImporter).globalScale, head);
    }

    static void Build(Mesh mesh, Data data, float scale, int head)
    {
        var vertices = new List<Vector3>(mesh.vertices);
        var normals = new List<Vector3>(mesh.normals);
        var uvs = new List<Vector2>(mesh.uv);
        var tangents = new List<Vector4>(mesh.tangents);
        var weights = new List<BoneWeight>(mesh.boneWeights);
        int sourceCount = vertices.Count;

        // Вершина Unity → точка Blender: у совпадающих точек (швы) берётся первая, для граней этого довольно
        var pointOf = new List<int>(sourceCount);
        var canonical = Match(vertices, data, scale, pointOf);

        // Какие грани убрать и какие отдать лицу
        var drop = new HashSet<(int, int, int)>();
        for (int i = 0; i < data.dropTris.Length; i += 3)
            drop.Add(Key(canonical[data.dropTris[i]], canonical[data.dropTris[i + 1]], canonical[data.dropTris[i + 2]]));
        var face = new Dictionary<(int, int, int), int>();
        for (int i = 0; i < data.faceTris.Length; i += 3)
            face[Key(canonical[data.faceTris[i]], canonical[data.faceTris[i + 1]], canonical[data.faceTris[i + 2]])] = i / 3;

        var source = mesh.triangles;
        var bodyTriangles = new List<int>(source.Length);
        var faceTriangles = new List<int>(data.faceTris.Length);
        var pending = new List<(int corner, int triangle)>();
        var usedByBody = new HashSet<int>();
        for (int t = 0; t < source.Length; t += 3)
        {
            var key = Key(pointOf[source[t]], pointOf[source[t + 1]], pointOf[source[t + 2]]);
            if (face.TryGetValue(key, out int triangle))
            {
                pending.Add((t, triangle));
                continue;
            }
            if (drop.Contains(key))
                continue;
            for (int k = 0; k < 3; k++)
            {
                bodyTriangles.Add(source[t + k]);
                usedByBody.Add(source[t + k]);
            }
        }
        if (pending.Count != data.faceTris.Length / 3)
            throw new InvalidOperationException($"{ModelPath}: найдено граней лица {pending.Count} из {data.faceTris.Length / 3}. Пересчитай FaceData.json.");

        // Вершина с двумя местами в текстуре лица или общая с телом раздваивается
        var placed = new Dictionary<int, Vector2>();
        var copies = new Dictionary<(int, Vector2), int>();
        int Place(int vertex, Vector2 uv, Vector3? normal)
        {
            bool same = normal == null;
            if (same && !usedByBody.Contains(vertex) && (!placed.TryGetValue(vertex, out var at) || (at - uv).sqrMagnitude < 1e-9f))
            {
                placed[vertex] = uv;
                uvs[vertex] = uv;
                return vertex;
            }
            if (copies.TryGetValue((vertex, uv), out int copy))
                return copy;
            copy = vertices.Count;
            vertices.Add(vertices[vertex]);
            normals.Add(normal ?? normals[vertex]);
            uvs.Add(uv);
            tangents.Add(tangents[vertex]);
            weights.Add(weights[vertex]);
            pointOf.Add(pointOf[vertex]);
            copies[(vertex, uv)] = copy;
            return copy;
        }

        foreach (var (corner, triangle) in pending)
            for (int k = 0; k < 3; k++)
            {
                int vertex = source[corner + k];
                int c = 0;
                while (c < 3 && canonical[data.faceTris[triangle * 3 + c]] != pointOf[vertex])
                    c++;
                int at = (triangle * 3 + c) * 2;
                faceTriangles.Add(Place(vertex, new Vector2(data.faceUv[at], data.faceUv[at + 1]), null));
            }

        // Заделка век: свои вершины на готовых местах. Порядок обхода у Blender обратный
        var firstVertex = new Dictionary<int, int>();
        for (int v = 0; v < sourceCount; v++)
            firstVertex.TryAdd(pointOf[v], v);
        for (int i = 0; i < data.addTris.Length; i += 3)
            foreach (int k in new[] { 0, 2, 1 })
            {
                int vertex = firstVertex[canonical[data.addTris[i + k]]];
                faceTriangles.Add(Place(vertex, new Vector2(data.addUv[(i + k) * 2], data.addUv[(i + k) * 2 + 1]), Point(data.addNormals, i + k).normalized));
            }

        int lashStart = vertices.Count;
        int lashCount = data.lashPoints.Length / 3;
        for (int i = 0; i < lashCount; i++)
        {
            vertices.Add(Point(data.lashPoints, i) * scale);
            normals.Add(Point(data.lashNormals, i).normalized);
            uvs.Add(new Vector2(data.lashUv[i * 2], data.lashUv[i * 2 + 1]));
            tangents.Add(new Vector4(1f, 0f, 0f, 1f));
            weights.Add(new BoneWeight { boneIndex0 = head, weight0 = 1f });
            pointOf.Add(-1);
        }
        var lashTriangles = new List<int>(data.lashTris.Length);
        for (int i = 0; i < data.lashTris.Length; i += 3)
            lashTriangles.AddRange(new[] { lashStart + data.lashTris[i], lashStart + data.lashTris[i + 2], lashStart + data.lashTris[i + 1] });

        var seal = new Dictionary<int, Vector3>();
        for (int i = 0; i < data.sealIndex.Length; i++)
            seal[canonical[data.sealIndex[i]]] = Point(data.sealDelta, i) * scale;
        for (int v = 0; v < vertices.Count; v++)
            if (seal.TryGetValue(pointOf[v], out var shift))
                vertices[v] += shift;

        Tangents(vertices, normals, uvs, tangents, faceTriangles);

        mesh.SetVertices(vertices);
        mesh.SetNormals(normals);
        mesh.SetUVs(0, uvs);
        mesh.SetTangents(tangents);
        mesh.boneWeights = weights.ToArray();
        mesh.subMeshCount = 3;
        mesh.SetTriangles(bodyTriangles, 0, false);
        mesh.SetTriangles(faceTriangles, 1, false);
        mesh.SetTriangles(lashTriangles, 2, false);
        AddShapes(mesh, data, scale, canonical, pointOf, lashStart, lashCount);
        mesh.RecalculateBounds();
    }

    static int[] Match(List<Vector3> vertices, Data data, float scale, List<int> pointOf)
    {
        const float cell = 1e-3f, eps = 2e-5f;
        static Vector3Int Cell(Vector3 p) => Vector3Int.FloorToInt(p / cell);
        int count = data.points.Length / 3;
        var points = new Vector3[count];
        var canonical = new int[count];
        var grid = new Dictionary<Vector3Int, List<int>>();
        int Find(Vector3 p, float radius)
        {
            var c = Cell(p);
            int best = -1;
            float nearest = radius * radius;
            for (int x = -1; x <= 1; x++)
                for (int y = -1; y <= 1; y++)
                    for (int z = -1; z <= 1; z++)
                        if (grid.TryGetValue(c + new Vector3Int(x, y, z), out var list))
                            foreach (int i in list)
                                if ((points[i] - p).sqrMagnitude < nearest)
                                {
                                    nearest = (points[i] - p).sqrMagnitude;
                                    best = i;
                                }
            return best;
        }
        for (int i = 0; i < count; i++)
        {
            points[i] = Point(data.points, i) * scale;
            int twin = Find(points[i], eps);
            canonical[i] = twin >= 0 ? twin : i;
            if (twin >= 0)
                continue;
            var c = Cell(points[i]);
            if (!grid.TryGetValue(c, out var list))
                grid[c] = list = new List<int>();
            list.Add(i);
        }
        foreach (var vertex in vertices)
        {
            int point = Find(vertex, 1e-4f);
            if (point < 0)
                throw new InvalidOperationException($"{ModelPath}: вершины {vertex} нет в {DataPath}. Пересчитай данные лица.");
            pointOf.Add(point);
        }
        return canonical;
    }

    static (int, int, int) Key(int a, int b, int c)
    {
        if (a > b) (a, b) = (b, a);
        if (b > c) (b, c) = (c, b);
        if (a > b) (a, b) = (b, a);
        return (a, b, c);
    }

    static void Tangents(List<Vector3> vertices, List<Vector3> normals, List<Vector2> uvs, List<Vector4> tangents, List<int> triangles)
    {
        var along = new Dictionary<int, (Vector3 u, Vector3 v)>();
        for (int i = 0; i < triangles.Count; i += 3)
        {
            int a = triangles[i], b = triangles[i + 1], c = triangles[i + 2];
            Vector3 e1 = vertices[b] - vertices[a], e2 = vertices[c] - vertices[a];
            Vector2 d1 = uvs[b] - uvs[a], d2 = uvs[c] - uvs[a];
            float det = d1.x * d2.y - d2.x * d1.y;
            if (Mathf.Abs(det) < 1e-14f)
                continue;
            float area = Vector3.Cross(e1, e2).magnitude;
            var u = ((e1 * d2.y - e2 * d1.y) / det).normalized * area;
            var v = ((e2 * d1.x - e1 * d2.x) / det).normalized * area;
            foreach (int k in new[] { a, b, c })
            {
                along.TryGetValue(k, out var sum);
                along[k] = (sum.u + u, sum.v + v);
            }
        }
        foreach (var (vertex, (u, v)) in along)
        {
            var normal = normals[vertex];
            var tangent = Vector3.ProjectOnPlane(u, normal).normalized;
            if (tangent == Vector3.zero)
                continue;
            float hand = Vector3.Dot(Vector3.Cross(normal, tangent), v) < 0f ? -1f : 1f;
            tangents[vertex] = new Vector4(tangent.x, tangent.y, tangent.z, hand);
        }
    }

    static void AddShapes(Mesh mesh, Data data, float scale, int[] canonical, List<int> pointOf, int lashStart, int lashCount)
    {
        var byPoint = new Dictionary<int, List<int>>();
        for (int v = 0; v < pointOf.Count; v++)
        {
            if (pointOf[v] < 0)
                continue;
            if (!byPoint.TryGetValue(pointOf[v], out var list))
                byPoint[pointOf[v]] = list = new List<int>();
            list.Add(v);
        }
        mesh.ClearBlendShapes();
        foreach (var shape in data.shapes)
        {
            var positions = new Vector3[pointOf.Count];
            var turns = new Vector3[pointOf.Count];
            for (int i = 0; i < shape.index.Length; i++)
            {
                if (canonical[shape.index[i]] != shape.index[i] || !byPoint.TryGetValue(shape.index[i], out var list))
                    continue;
                foreach (int v in list)
                {
                    positions[v] = Point(shape.delta, i) * scale;
                    turns[v] = Point(shape.normal, i);
                }
            }
            for (int i = 0; i < lashCount; i++)
                positions[lashStart + i] = Point(shape.lash, i) * scale;
            mesh.AddBlendShapeFrame(shape.name, shape.weight, positions, turns, null);
        }
    }
}
