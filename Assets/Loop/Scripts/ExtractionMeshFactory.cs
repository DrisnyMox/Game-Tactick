using UnityEngine;

/// <summary>
/// Строит процедурные гладкие меши для точки эвакуации и маяка: открытые цилиндры без крышек,
/// орбитальные торы-гироскопы, парящий голографический кристалл и маркеры периметра.
/// </summary>
internal static class ExtractionMeshFactory
{
    static Mesh groundQuad;
    static Mesh beamCylinder;
    static Mesh curtainCylinder;
    static Mesh gyroRing;
    static Mesh beaconCore;
    static Mesh perimeterChevron;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        DestroyCached(ref groundQuad);
        DestroyCached(ref beamCylinder);
        DestroyCached(ref curtainCylinder);
        DestroyCached(ref gyroRing);
        DestroyCached(ref beaconCore);
        DestroyCached(ref perimeterChevron);
    }

    static void DestroyCached(ref Mesh mesh)
    {
        if (mesh != null)
            Object.DestroyImmediate(mesh);
        mesh = null;
    }

    internal static Mesh GroundQuad => groundQuad ??= BuildGroundQuad();
    internal static Mesh BeamCylinder => beamCylinder ??= BuildOpenCylinder("ExtractionBeamMesh", 32, 10, 1.0f, 1.42f);
    internal static Mesh CurtainCylinder => curtainCylinder ??= BuildOpenCylinder("ExtractionCurtainMesh", 64, 4, 1.0f, 1.02f);
    internal static Mesh GyroRing => gyroRing ??= BuildTorus("ExtractionGyroRingMesh", 48, 8, 1.0f, 0.044f);
    internal static Mesh BeaconCore => beaconCore ??= BuildBeaconCrystal("ExtractionBeaconCoreMesh");
    internal static Mesh PerimeterChevron => perimeterChevron ??= BuildChevronMarker("ExtractionChevronMesh");

    static Mesh CreateTransientMesh(string name) =>
        new() { name = name, hideFlags = HideFlags.HideAndDontSave };

    static Mesh BuildGroundQuad()
    {
        var mesh = CreateTransientMesh("ExtractionGroundQuadMesh");
        mesh.vertices = new[]
        {
            new Vector3(-0.5f, 0f, -0.5f),
            new Vector3(0.5f, 0f, -0.5f),
            new Vector3(0.5f, 0f, 0.5f),
            new Vector3(-0.5f, 0f, 0.5f),
        };
        mesh.normals = new[] { Vector3.up, Vector3.up, Vector3.up, Vector3.up };
        mesh.uv = new[]
        {
            new Vector2(0f, 0f),
            new Vector2(1f, 0f),
            new Vector2(1f, 1f),
            new Vector2(0f, 1f),
        };
        mesh.triangles = new[] { 0, 2, 1, 0, 3, 2 };
        mesh.RecalculateBounds();
        return mesh;
    }

    static Mesh BuildOpenCylinder(string name, int radialSegments, int heightRings, float bottomRadius, float topRadius)
    {
        var mesh = CreateTransientMesh(name);
        int cols = radialSegments + 1;
        int rows = heightRings + 1;
        var vertices = new Vector3[cols * rows];
        var normals = new Vector3[cols * rows];
        var uvs = new Vector2[cols * rows];
        var triangles = new int[radialSegments * heightRings * 6];

        float slopeY = (bottomRadius - topRadius);
        for (int y = 0; y < rows; y++)
        {
            float v = y / (float)heightRings;
            float r = Mathf.Lerp(bottomRadius, topRadius, v);
            for (int x = 0; x < cols; x++)
            {
                float u = x / (float)radialSegments;
                float angle = u * Mathf.PI * 2f;
                float cos = Mathf.Cos(angle);
                float sin = Mathf.Sin(angle);
                int idx = y * cols + x;
                vertices[idx] = new Vector3(cos * r, v, sin * r);
                normals[idx] = new Vector3(cos, slopeY, sin).normalized;
                uvs[idx] = new Vector2(u, v);
            }
        }

        int ti = 0;
        for (int y = 0; y < heightRings; y++)
        {
            for (int x = 0; x < radialSegments; x++)
            {
                int a = y * cols + x;
                int b = a + 1;
                int c = a + cols;
                int d = c + 1;
                triangles[ti++] = a;
                triangles[ti++] = c;
                triangles[ti++] = b;
                triangles[ti++] = b;
                triangles[ti++] = c;
                triangles[ti++] = d;
            }
        }

        mesh.vertices = vertices;
        mesh.normals = normals;
        mesh.uv = uvs;
        mesh.triangles = triangles;
        mesh.RecalculateBounds();
        return mesh;
    }

    static Mesh BuildTorus(string name, int majorSegments, int minorSegments, float majorRadius, float minorRadius)
    {
        var mesh = CreateTransientMesh(name);
        int cols = majorSegments + 1;
        int rows = minorSegments + 1;
        var vertices = new Vector3[cols * rows];
        var normals = new Vector3[cols * rows];
        var uvs = new Vector2[cols * rows];
        var triangles = new int[majorSegments * minorSegments * 6];

        for (int i = 0; i < cols; i++)
        {
            float u = i / (float)majorSegments;
            float theta = u * Mathf.PI * 2f;
            float cosT = Mathf.Cos(theta);
            float sinT = Mathf.Sin(theta);
            var ringCenter = new Vector3(cosT * majorRadius, 0f, sinT * majorRadius);

            for (int j = 0; j < rows; j++)
            {
                float v = j / (float)minorSegments;
                float phi = v * Mathf.PI * 2f;
                float cosP = Mathf.Cos(phi);
                float sinP = Mathf.Sin(phi);
                var n = new Vector3(cosT * cosP, sinP, sinT * cosP);
                int idx = i * rows + j;
                vertices[idx] = ringCenter + n * minorRadius;
                normals[idx] = n;
                uvs[idx] = new Vector2(u, v);
            }
        }

        int ti = 0;
        for (int i = 0; i < majorSegments; i++)
        {
            for (int j = 0; j < minorSegments; j++)
            {
                int a = i * rows + j;
                int b = (i + 1) * rows + j;
                int c = a + 1;
                int d = b + 1;
                triangles[ti++] = a;
                triangles[ti++] = b;
                triangles[ti++] = c;
                triangles[ti++] = c;
                triangles[ti++] = b;
                triangles[ti++] = d;
            }
        }

        mesh.vertices = vertices;
        mesh.normals = normals;
        mesh.uv = uvs;
        mesh.triangles = triangles;
        mesh.RecalculateBounds();
        return mesh;
    }

    // Двухконусный кристалл маяка с гранями для чёткой игры френеля и бликов
    static Mesh BuildBeaconCrystal(string name)
    {
        var mesh = CreateTransientMesh(name);
        const int sides = 6;
        const float radius = 0.22f;
        const float halfHeight = 0.42f;
        const float waist = 0.08f;

        var verts = new System.Collections.Generic.List<Vector3>();
        var norms = new System.Collections.Generic.List<Vector3>();
        var uvs = new System.Collections.Generic.List<Vector2>();
        var tris = new System.Collections.Generic.List<int>();

        var top = new Vector3(0f, halfHeight, 0f);
        var bot = new Vector3(0f, -halfHeight, 0f);

        for (int i = 0; i < sides; i++)
        {
            float a0 = i / (float)sides * Mathf.PI * 2f;
            float a1 = (i + 1) / (float)sides * Mathf.PI * 2f;
            var u0 = new Vector3(Mathf.Cos(a0) * radius, waist, Mathf.Sin(a0) * radius);
            var u1 = new Vector3(Mathf.Cos(a1) * radius, waist, Mathf.Sin(a1) * radius);
            var d0 = new Vector3(Mathf.Cos(a0) * radius, -waist, Mathf.Sin(a0) * radius);
            var d1 = new Vector3(Mathf.Cos(a1) * radius, -waist, Mathf.Sin(a1) * radius);

            AddFacet(verts, norms, uvs, tris, top, u1, u0, i / (float)sides, (i + 1) / (float)sides, 1f, 0.6f);
            AddQuadFacet(verts, norms, uvs, tris, u0, u1, d1, d0, i / (float)sides, (i + 1) / (float)sides, 0.6f, 0.4f);
            AddFacet(verts, norms, uvs, tris, d0, d1, bot, i / (float)sides, (i + 1) / (float)sides, 0.4f, 0f);
        }

        mesh.SetVertices(verts);
        mesh.SetNormals(norms);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateBounds();
        return mesh;
    }

    // Изящный вертикальный ромб-шеврон на периметре зоны
    static Mesh BuildChevronMarker(string name)
    {
        var mesh = CreateTransientMesh(name);
        var verts = new System.Collections.Generic.List<Vector3>();
        var norms = new System.Collections.Generic.List<Vector3>();
        var uvs = new System.Collections.Generic.List<Vector2>();
        var tris = new System.Collections.Generic.List<int>();

        var top = new Vector3(0f, 0.34f, 0f);
        var bot = new Vector3(0f, -0.22f, 0f);
        var ring = new[]
        {
            new Vector3(0f, 0.04f, 0.14f),
            new Vector3(0.10f, 0.04f, 0f),
            new Vector3(0f, 0.04f, -0.14f),
            new Vector3(-0.10f, 0.04f, 0f),
        };

        for (int i = 0; i < 4; i++)
        {
            var a = ring[i];
            var b = ring[(i + 1) % 4];
            float u0 = i * 0.25f;
            float u1 = (i + 1) * 0.25f;
            AddFacet(verts, norms, uvs, tris, top, b, a, u0, u1, 1f, 0.45f);
            AddFacet(verts, norms, uvs, tris, a, b, bot, u0, u1, 0.45f, 0f);
        }

        mesh.SetVertices(verts);
        mesh.SetNormals(norms);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateBounds();
        return mesh;
    }

    static void AddFacet(
        System.Collections.Generic.List<Vector3> verts,
        System.Collections.Generic.List<Vector3> norms,
        System.Collections.Generic.List<Vector2> uvs,
        System.Collections.Generic.List<int> tris,
        Vector3 a, Vector3 b, Vector3 c,
        float u0, float u1, float v0, float v1)
    {
        int start = verts.Count;
        var normal = Vector3.Cross(b - a, c - a).normalized;
        verts.Add(a); verts.Add(b); verts.Add(c);
        norms.Add(normal); norms.Add(normal); norms.Add(normal);
        uvs.Add(new Vector2((u0 + u1) * 0.5f, v0));
        uvs.Add(new Vector2(u1, v1));
        uvs.Add(new Vector2(u0, v1));
        tris.Add(start); tris.Add(start + 1); tris.Add(start + 2);
    }

    static void AddQuadFacet(
        System.Collections.Generic.List<Vector3> verts,
        System.Collections.Generic.List<Vector3> norms,
        System.Collections.Generic.List<Vector2> uvs,
        System.Collections.Generic.List<int> tris,
        Vector3 a, Vector3 b, Vector3 c, Vector3 d,
        float u0, float u1, float vTop, float vBot)
    {
        int start = verts.Count;
        var normal = Vector3.Cross(b - a, d - a).normalized;
        verts.Add(a); verts.Add(b); verts.Add(c); verts.Add(d);
        norms.Add(normal); norms.Add(normal); norms.Add(normal); norms.Add(normal);
        uvs.Add(new Vector2(u0, vTop));
        uvs.Add(new Vector2(u1, vTop));
        uvs.Add(new Vector2(u1, vBot));
        uvs.Add(new Vector2(u0, vBot));
        tris.Add(start); tris.Add(start + 1); tris.Add(start + 2);
        tris.Add(start); tris.Add(start + 2); tris.Add(start + 3);
    }
}
