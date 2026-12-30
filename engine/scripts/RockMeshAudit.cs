using Godot;
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace ApexOverflowNative;

public sealed record RockMeshClosure(
    int Surfaces,
    int Triangles,
    int WeldedVertices,
    int BoundaryEdges,
    int NonManifoldEdges,
    int InconsistentEdges,
    int DegenerateTriangles,
    float ThinRatio)
{
    public bool Closed =>
        BoundaryEdges == 0 &&
        NonManifoldEdges == 0 &&
        InconsistentEdges == 0 &&
        ThinRatio >= 0.01f &&
        Triangles > 0 &&
        DegenerateTriangles <= Math.Max(8, Triangles / 200);

    public string Summary =>
        $"surfaces={Surfaces} tris={Triangles} welded={WeldedVertices} " +
        $"boundary={BoundaryEdges} nonManifold={NonManifoldEdges} " +
        $"inconsistent={InconsistentEdges} degenerate={DegenerateTriangles} thin={ThinRatio:0.000}";
}

/// <summary>
/// 对实际渲染网格做拓扑封闭检查：按空间位置焊接 UV 接缝后统计边界边、非流形边、
/// 同向共享边、退化面和厚度比。结果按网格实例缓存，同一资产及其 LOD 只审计一次。
/// </summary>
public static class RockMeshAudit
{
    private readonly record struct PositionKey(long X, long Y, long Z);

    private struct EdgeInfo
    {
        public int Count;
        public int Forward;
        public int Backward;
    }

    private static readonly ConditionalWeakTable<Mesh, RockMeshClosure> Cache = new();
    private static readonly string[] RequiredAssets =
    {
        "res://assets/nature/scans/boulder_01/boulder_01_1k.gltf",
        "res://assets/nature/scans/rock_boulder_dry/rock_boulder_dry_1k.gltf",
        "res://assets/nature/rocks/mountainside/mountainside_solid_2k.gltf",
        "res://assets/nature/rocks/namaqualand_cliff_01/namaqualand_cliff_01_solid_2k.gltf",
        "res://assets/nature/rocks/namaqualand_cliff_02/namaqualand_cliff_02_solid_2k.gltf",
        "res://assets/nature/rocks/namaqualand_rocks_01/namaqualand_rocks_01_2k.gltf",
        "res://assets/nature/rocks/sand_rocks_small_01/sand_rocks_small_01_solid_2k.gltf",
    };

    public static RockMeshClosure Analyze(Mesh mesh)
    {
        if (Cache.TryGetValue(mesh, out RockMeshClosure? cached)) return cached;
        RockMeshClosure result = Compute(mesh);
        Cache.Add(mesh, result);
        return result;
    }

    public static string RunProbe()
    {
        int assets = 0;
        int meshes = 0;
        int failures = 0;
        int minTriangles = int.MaxValue;
        long totalTriangles = 0;
        var details = new List<string>();
        foreach (string path in RequiredAssets)
        {
            Node3D? instance = RuntimeAssets.Instantiate(path);
            if (instance == null)
            {
                failures++;
                details.Add($"{System.IO.Path.GetFileName(path)}:missing");
                continue;
            }
            assets++;
            Walk(instance);
            instance.Free();
        }

        void Walk(Node node)
        {
            if (node is MeshInstance3D { Mesh: not null } meshInstance)
            {
                RockMeshClosure closure = Analyze(meshInstance.Mesh);
                meshes++;
                totalTriangles += closure.Triangles;
                minTriangles = Math.Min(minTriangles, closure.Triangles);
                if (!closure.Closed || closure.Triangles < 10_000)
                {
                    failures++;
                    details.Add($"{meshInstance.Name}:{closure.Summary}");
                }
            }
            foreach (Node child in node.GetChildren()) Walk(child);
        }

        int safeMin = minTriangles == int.MaxValue ? 0 : minTriangles;
        return $"ROCK_MESH_PROBE assets={assets}/{RequiredAssets.Length} meshes={meshes} " +
               $"tris={totalTriangles:N0} minTris={safeMin:N0} unclosed={failures} " +
               $"{(failures == 0 ? "PASS" : "FAIL " + string.Join(",", details))}";
    }

    private static RockMeshClosure Compute(Mesh mesh)
    {
        int surfaceCount = mesh.GetSurfaceCount();
        var weld = new Dictionary<PositionKey, int>();
        var edges = new Dictionary<(int Low, int High), EdgeInfo>();
        int triangles = 0;
        int degenerate = 0;
        Vector3 min = new(float.MaxValue, float.MaxValue, float.MaxValue);
        Vector3 max = new(float.MinValue, float.MinValue, float.MinValue);
        bool hasPosition = false;

        int lastId = 0;
        for (int surface = 0; surface < surfaceCount; surface++)
        {
            if (mesh is ArrayMesh arrayMesh
                && arrayMesh.SurfaceGetPrimitiveType(surface) != Mesh.PrimitiveType.Triangles)
                continue;
            using Godot.Collections.Array arrays = mesh.SurfaceGetArrays(surface);
            Variant verticesVar = arrays[(int)Mesh.ArrayType.Vertex];
            if (verticesVar.VariantType == Variant.Type.Nil) continue;
            Vector3[] vertices = verticesVar.AsVector3Array();
            if (vertices.Length == 0) continue;
            int[] indices;
            Variant indexVar = arrays[(int)Mesh.ArrayType.Index];
            if (indexVar.VariantType != Variant.Type.Nil)
            {
                indices = indexVar.AsInt32Array();
            }
            else
            {
                indices = new int[vertices.Length];
                for (int i = 0; i < vertices.Length; i++) indices[i] = i;
            }
            var welded = new int[vertices.Length];
            for (int i = 0; i < vertices.Length; i++)
            {
                Vector3 p = vertices[i];
                if (p.X < min.X) min.X = p.X;
                if (p.Y < min.Y) min.Y = p.Y;
                if (p.Z < min.Z) min.Z = p.Z;
                if (p.X > max.X) max.X = p.X;
                if (p.Y > max.Y) max.Y = p.Y;
                if (p.Z > max.Z) max.Z = p.Z;
                hasPosition = true;
                var key = new PositionKey(
                    (long)MathF.Round(p.X * 10_000f),
                    (long)MathF.Round(p.Y * 10_000f),
                    (long)MathF.Round(p.Z * 10_000f));
                if (!weld.TryGetValue(key, out int id))
                {
                    id = lastId++;
                    weld.Add(key, id);
                }
                welded[i] = id;
            }
            for (int i = 0; i + 2 < indices.Length; i += 3)
            {
                int i0 = indices[i], i1 = indices[i + 1], i2 = indices[i + 2];
                if ((uint)i0 >= (uint)vertices.Length ||
                    (uint)i1 >= (uint)vertices.Length ||
                    (uint)i2 >= (uint)vertices.Length)
                {
                    degenerate++;
                    continue;
                }
                Vector3 a = vertices[i0], b = vertices[i1], c = vertices[i2];
                float area2 = (b - a).Cross(c - a).LengthSquared();
                int w0 = welded[i0], w1 = welded[i1], w2 = welded[i2];
                if (w0 == w1 || w1 == w2 || w2 == w0 || area2 <= 1e-18f)
                {
                    degenerate++;
                    continue;
                }
                triangles++;
                AddEdge(edges, w0, w1);
                AddEdge(edges, w1, w2);
                AddEdge(edges, w2, w0);
            }
        }

        int boundary = 0;
        int nonManifold = 0;
        int inconsistent = 0;
        foreach (EdgeInfo info in edges.Values)
        {
            if (info.Count == 1) boundary++;
            else if (info.Count > 2) nonManifold++;
            else if (info.Count == 2 && (info.Forward == 2 || info.Backward == 2)) inconsistent++;
        }
        float thinRatio = 0f;
        if (hasPosition)
        {
            Vector3 size = max - min;
            float longest = MathF.Max(size.X, MathF.Max(size.Y, size.Z));
            float shortest = MathF.Min(size.X, MathF.Min(size.Y, size.Z));
            thinRatio = longest > 1e-7f ? shortest / longest : 0f;
        }
        return new RockMeshClosure(
            surfaceCount, triangles, lastId, boundary, nonManifold, inconsistent,
            degenerate, thinRatio);
    }

    private static void AddEdge(Dictionary<(int Low, int High), EdgeInfo> edges, int first, int second)
    {
        int low = Math.Min(first, second);
        int high = Math.Max(first, second);
        ref EdgeInfo info = ref System.Runtime.InteropServices.CollectionsMarshal.GetValueRefOrAddDefault(
            edges, (low, high), out _);
        info.Count++;
        if (first == low) info.Forward++;
        else info.Backward++;
    }
}
