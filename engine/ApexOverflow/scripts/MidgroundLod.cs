using Godot;
using System;
using System.Collections.Generic;
using System.IO;

namespace ApexOverflowNative;

/// <summary>
/// 中景扫描树木的运行期几何 LOD：由原始高面数网格的 Godot 原生 LOD 索引压实而来，
/// 不引入外部低模替身或纸片；仅选择仍不低于 10,000 三角的档位以控制中景渲染预算。
/// </summary>
public static class MidgroundLod
{
    private readonly record struct ReducedKey(ulong MeshId, int MinTriangles, bool RequireClosed);
    private static readonly Dictionary<ReducedKey, (Mesh Mesh, int Triangles)> ReducedCache = new();

    public static Mesh? BuildReduced(Mesh source, int minTriangles, out int triangles, bool requireClosed = false)
    {
        var cacheKey = new ReducedKey(source.GetInstanceId(), minTriangles, requireClosed);
        if (ReducedCache.TryGetValue(cacheKey, out (Mesh Mesh, int Triangles) cached))
        {
            triangles = cached.Triangles;
            return cached.Mesh;
        }
        triangles = CountTriangles(source);
        if (minTriangles <= 0 || triangles <= minTriangles || source.GetSurfaceCount() <= 0) return source;
        if (requireClosed && !RockMeshAudit.Analyze(source).Closed)
        {
            GD.PushError($"[MidgroundLod] source rock is not closed: {source.ResourceName}");
            ReducedCache[cacheKey] = (source, triangles);
            return source;
        }
        try
        {
            ImporterMesh importer = ImporterMesh.FromMesh(source);
            importer.GenerateLods(24f, 60f, new Godot.Collections.Array());
            int surfaceCount = source.GetSurfaceCount();
            if (importer.GetSurfaceCount() != surfaceCount) return source;

            int maxLods = 0;
            for (int s = 0; s < surfaceCount; s++)
                maxLods = Math.Max(maxLods, importer.GetSurfaceLodCount(s));
            int chosenLevel = 0;
            int chosenTriangles = triangles;
            for (int li = 0; li < maxLods; li++)
            {
                int levelTris = 0;
                for (int s = 0; s < surfaceCount; s++)
                {
                    int lodCount = importer.GetSurfaceLodCount(s);
                    if (lodCount <= 0) continue;
                    int lodIndex = Math.Min(li, lodCount - 1);
                    levelTris += importer.GetSurfaceLodIndices(s, lodIndex).Length / 3;
                }
                if (levelTris >= minTriangles && levelTris < chosenTriangles)
                {
                    chosenTriangles = levelTris;
                    chosenLevel = li + 1;
                }
            }
            if (chosenLevel <= 0) return source;
            ArrayMesh? reduced = BuildExplicitLodMesh(source, importer, chosenLevel, out int builtTriangles);
            if (reduced != null && builtTriangles >= minTriangles)
            {
                if (requireClosed)
                {
                    RockMeshClosure closure = RockMeshAudit.Analyze(reduced);
                    if (!closure.Closed)
                    {
                        GD.Print($"[MidgroundLod] rejected non-solid LOD {reduced.ResourceName} tris={builtTriangles:N0} " +
                                 $"boundary={closure.BoundaryEdges} nonManifold={closure.NonManifoldEdges} " +
                                 $"inconsistent={closure.InconsistentEdges}; keeping closed full mesh {triangles:N0}");
                        reduced = null;
                    }
                    else
                    {
                        GD.Print($"[MidgroundLod] solid LOD {reduced.ResourceName} tris={builtTriangles:N0} boundary=0 nonManifold=0");
                    }
                }
                if (reduced != null)
                {
                    triangles = builtTriangles;
                    ReducedCache[cacheKey] = (reduced, builtTriangles);
                    return reduced;
                }
            }
        }
        catch (Exception ex)
        {
            GD.PushWarning($"[MidgroundLod] runtime LOD failed for {source.ResourceName}: {ex.Message}");
        }
        ReducedCache[cacheKey] = (source, triangles);
        return source;
    }

    private static int CountTriangles(Mesh mesh)
    {
        int total = 0;
        for (int s = 0; s < mesh.GetSurfaceCount(); s++)
        {
            Godot.Collections.Array arrays = mesh.SurfaceGetArrays(s);
            Variant idx = arrays[(int)Mesh.ArrayType.Index];
            if (idx.VariantType != Variant.Type.Nil) total += idx.AsInt32Array().Length / 3;
            else
            {
                Variant verts = arrays[(int)Mesh.ArrayType.Vertex];
                if (verts.VariantType != Variant.Type.Nil) total += verts.AsVector3Array().Length / 3;
            }
        }
        return total;
    }

    private static ArrayMesh? BuildExplicitLodMesh(Mesh source, ImporterMesh importer, int level, out int triangles)
    {
        triangles = 0;
        int surfaceCount = source.GetSurfaceCount();
        if (surfaceCount <= 0 || importer.GetSurfaceCount() != surfaceCount) return null;
        var result = new ArrayMesh { ResourceName = $"{source.ResourceName}_MgLod{level}" };
        for (int s = 0; s < surfaceCount; s++)
        {
            Godot.Collections.Array src = source.SurfaceGetArrays(s);
            Variant vertexVar = src[(int)Mesh.ArrayType.Vertex];
            if (vertexVar.VariantType == Variant.Type.Nil) return null;
            int oldCount = vertexVar.AsVector3Array().Length;
            if (oldCount <= 0) return null;

            int lodCount = importer.GetSurfaceLodCount(s);
            int[] indices;
            if (lodCount > 0)
            {
                int lodIndex = Math.Min(level - 1, lodCount - 1);
                indices = importer.GetSurfaceLodIndices(s, lodIndex);
            }
            else
            {
                Variant indexVar = src[(int)Mesh.ArrayType.Index];
                if (indexVar.VariantType == Variant.Type.Nil)
                {
                    indices = new int[oldCount];
                    for (int i = 0; i < oldCount; i++) indices[i] = i;
                }
                else indices = indexVar.AsInt32Array();
            }
            if (indices.Length == 0 || indices.Length % 3 != 0)
            {
                Variant indexVar = src[(int)Mesh.ArrayType.Index];
                if (indexVar.VariantType == Variant.Type.Nil) return null;
                indices = indexVar.AsInt32Array();
            }
            if (indices.Length == 0 || indices.Length % 3 != 0) return null;

            int[] remap = new int[oldCount];
            Array.Fill(remap, -1);
            int[] compactIndices = new int[indices.Length];
            int nextVertex = 0;
            for (int i = 0; i < indices.Length; i++)
            {
                int oldIndex = indices[i];
                if (oldIndex < 0 || oldIndex >= oldCount)
                    throw new InvalidDataException($"{source.ResourceName} L{level} s{s}: index {oldIndex} outside {oldCount}");
                int mapped = remap[oldIndex];
                if (mapped < 0)
                {
                    mapped = nextVertex++;
                    remap[oldIndex] = mapped;
                }
                compactIndices[i] = mapped;
            }

            var dst = new Godot.Collections.Array();
            dst.Resize((int)Mesh.ArrayType.Max);
            for (int ch = 0; ch < (int)Mesh.ArrayType.Max; ch++)
            {
                if (ch == (int)Mesh.ArrayType.Index) continue;
                CopyChannel(src, dst, (Mesh.ArrayType)ch, remap, nextVertex, oldCount);
            }
            dst[(int)Mesh.ArrayType.Index] = compactIndices;
            result.AddSurfaceFromArrays(importer.GetSurfacePrimitiveType(s), dst);
            result.SurfaceSetMaterial(s, source.SurfaceGetMaterial(s));
            string surfaceName = importer.GetSurfaceName(s);
            if (!string.IsNullOrEmpty(surfaceName)) result.SurfaceSetName(s, surfaceName);
            triangles += compactIndices.Length / 3;
        }
        return triangles > 0 ? result : null;
    }

    private static void CopyChannel(Godot.Collections.Array src, Godot.Collections.Array dst,
        Mesh.ArrayType channel, int[] remap, int newCount, int oldCount)
    {
        Variant v = src[(int)channel];
        switch (v.VariantType)
        {
            case Variant.Type.Nil:
                return;
            case Variant.Type.PackedVector3Array:
            {
                Vector3[] a = v.AsVector3Array();
                if (a.Length != oldCount) break;
                var b = new Vector3[newCount];
                for (int i = 0; i < oldCount; i++) { int ni = remap[i]; if (ni >= 0) b[ni] = a[i]; }
                dst[(int)channel] = b;
                return;
            }
            case Variant.Type.PackedVector2Array:
            {
                Vector2[] a = v.AsVector2Array();
                if (a.Length != oldCount) break;
                var b = new Vector2[newCount];
                for (int i = 0; i < oldCount; i++) { int ni = remap[i]; if (ni >= 0) b[ni] = a[i]; }
                dst[(int)channel] = b;
                return;
            }
            case Variant.Type.PackedColorArray:
            {
                Color[] a = v.AsColorArray();
                if (a.Length != oldCount) break;
                var b = new Color[newCount];
                for (int i = 0; i < oldCount; i++) { int ni = remap[i]; if (ni >= 0) b[ni] = a[i]; }
                dst[(int)channel] = b;
                return;
            }
            case Variant.Type.PackedFloat32Array:
            {
                float[] a = v.AsFloat32Array();
                int stride = oldCount > 0 ? a.Length / oldCount : 0;
                if (stride <= 0 || a.Length != oldCount * stride) break;
                var b = new float[newCount * stride];
                for (int i = 0; i < oldCount; i++)
                {
                    int ni = remap[i];
                    if (ni >= 0) Array.Copy(a, i * stride, b, ni * stride, stride);
                }
                dst[(int)channel] = b;
                return;
            }
            case Variant.Type.PackedInt32Array:
            {
                int[] a = v.AsInt32Array();
                int stride = oldCount > 0 ? a.Length / oldCount : 0;
                if (stride <= 0 || a.Length != oldCount * stride) break;
                var b = new int[newCount * stride];
                for (int i = 0; i < oldCount; i++)
                {
                    int ni = remap[i];
                    if (ni >= 0) Array.Copy(a, i * stride, b, ni * stride, stride);
                }
                dst[(int)channel] = b;
                return;
            }
            case Variant.Type.PackedByteArray:
            {
                byte[] a = v.AsByteArray();
                int stride = oldCount > 0 ? a.Length / oldCount : 0;
                if (stride <= 0 || a.Length != oldCount * stride) break;
                var b = new byte[newCount * stride];
                for (int i = 0; i < oldCount; i++)
                {
                    int ni = remap[i];
                    if (ni >= 0) Array.Copy(a, i * stride, b, ni * stride, stride);
                }
                dst[(int)channel] = b;
                return;
            }
        }
    }
}
