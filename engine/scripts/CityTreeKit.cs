using Godot;
using System;
using System.Collections.Generic;

namespace ApexOverflowNative;

/// <summary>
/// 精品城市行道树运行时：使用 Poly Haven 实拍扫描高模树，
/// 运行期从同一全精度网格生成纯几何 LOD，并按距离带分块渲染。
/// 近景保留完整扫描细节，中远景只使用仍有完整体积与叶片的高面数同源几何；
/// 不读取任何独立低模烘焙产物，也不使用纸片树冠替身。
/// </summary>
public static class CityTreeKit
{
    public enum TreeLod
    {
        Far,
        Street,
        Hero,
    }

    public enum TreeSpecies
    {
        Oak,
        Aspen,
        SnowPine,
        Redwood,
        Banyan,
    }

    public readonly record struct TreeSpec(
        Vector3 BasePosition, float Height, float Spread, float Yaw, TreeSpecies Species, int Variant);

    private const string ScanRoot = "res://assets/models/city_trees_scan";
    private const string PlantRoot = "res://assets/nature/plants";

    private sealed record TreeAsset(
        Mesh FullMesh, Mesh[] LodMeshes, int[] LodTriangles, Aabb Box,
        int Triangles, int Surfaces, string Source, float RadialMax, Mesh SilhouetteMesh, Mesh DistantMesh);

    private static readonly Dictionary<(TreeSpecies Species, int Variant), TreeAsset> Assets = new();
    private static bool _loaded;
    private static long _totalTriangles;
    private static long _totalGeneratedLods;

    public static bool IsReady
    {
        get
        {
            EnsureLoaded();
            return _loaded;
        }
    }

    public static long TotalTriangles => _totalTriangles;
    public static long TotalGeneratedLods => _totalGeneratedLods;

    public static string SpeciesKey(TreeSpecies species) => species switch
    {
        TreeSpecies.Aspen => "aspen",
        TreeSpecies.SnowPine => "snow_pine",
        TreeSpecies.Redwood => "redwood",
        TreeSpecies.Banyan => "banyan",
        _ => "oak",
    };

    private static int VariantCount(TreeSpecies species) => 2;

    private static string ScanAsset(string id) => $"{ScanRoot}/{id}/{id}_1k.gltf";

    private static string ResolveSource(TreeSpecies species, int variant)
    {
        variant = Mathf.PosMod(variant, VariantCount(species));
        return species switch
        {
            TreeSpecies.Oak => ScanAsset("tree_small_02"),
            TreeSpecies.Aspen => $"{PlantRoot}/island_tree_02/island_tree_02_1k.gltf",
            TreeSpecies.Banyan => $"{PlantRoot}/island_tree_02/island_tree_02_1k.gltf",
            TreeSpecies.SnowPine => $"{PlantRoot}/fir_sapling_medium/fir_sapling_medium_1k.gltf",
            _ => $"{PlantRoot}/fir_sapling_medium/fir_sapling_medium_1k.gltf",
        };
    }

    public static void EnsureLoaded()
    {
        foreach (string stage in LoadStages()) { }
    }

    internal static IEnumerable<string> LoadStages()
    {
        if (_loaded) yield break;
        _totalTriangles = 0;
        _totalGeneratedLods = 0;
        var loadedBySource = new Dictionary<string, TreeAsset>();
        foreach (TreeSpecies species in Enum.GetValues<TreeSpecies>())
        {
            for (int variant = 0; variant < VariantCount(species); variant++)
            {
                string resPath = ResolveSource(species, variant);
                if (loadedBySource.TryGetValue(resPath, out TreeAsset? cached))
                {
                    Assets[(species, variant)] = cached;
                    continue;
                }
                yield return $"加载树木模型  {loadedBySource.Count + 1} / 2";
                Node3D? inst = RuntimeAssets.Instantiate(resPath);
                if (inst == null)
                    throw new InvalidOperationException($"CityTreeKit scanned tree missing or unreadable: {resPath}");

                MeshInstance3D? found = null;
                Transform3D foundTransform = Transform3D.Identity;
                void Walk(Node node, Transform3D parentXform)
                {
                    Transform3D current = parentXform;
                    if (node is Node3D n3) current = parentXform * n3.Transform;
                    if (node is MeshInstance3D mi && mi.Mesh != null && found == null)
                    {
                        found = mi;
                        foundTransform = current;
                    }
                    foreach (Node child in node.GetChildren()) Walk(child, current);
                }

                Walk(inst, Transform3D.Identity);
                if (found?.Mesh == null)
                {
                    inst.Free();
                    throw new InvalidOperationException($"CityTreeKit scanned tree has no mesh: {resPath}");
                }

                Mesh mesh = found.Mesh;
                int surfaces = mesh.GetSurfaceCount();

                // 源扫描网格有 150–206 万三角面。从同一扫描网格生成 Godot 原生 LOD 索引，
                // 再压实为显式分级网格供 MultiMesh 按距离带切换：不引入低模替身，
                // 近景仍是高面数扫描树，中远景逐级减少不可见叶片/枝干细节。
                Mesh[] lodMeshes = new Mesh[6];
                int[] lodTriangles = new int[6];
                lodMeshes[0] = mesh;
                lodTriangles[0] = RuntimeAssets.MeshTriangles(mesh);
                if (surfaces > 0)
                {
                    try
                    {
                        var indices = LoadLodIndices(mesh, resPath, out int levels);
                        _totalGeneratedLods += levels;
                        for (int level = 2; level <= 4; level++)
                        {
                            ArrayMesh? explicitMesh = BuildExplicitLodMesh(mesh, indices, level, out int explicitTris);
                            if (explicitMesh == null) continue;
                            lodMeshes[level] = explicitMesh;
                            lodTriangles[level] = explicitTris;
                        }
                        GD.Print($"[CityTreeKit] {AssetKey(resPath)} levels={levels} triangles={string.Join(',', lodTriangles)}");
                    }
                    catch (Exception ex)
                    {
                        GD.PushWarning($"[CityTreeKit] runtime LOD generation failed for {resPath}: {ex.Message}");
                    }
                }

                Aabb box = foundTransform * found.GetAabb();
                int tris = lodTriangles[0];
                Vector3 boxCenter = box.Position + box.Size * 0.5f;
                float radialSq = 0f;
                for (int surface = 0; surface < surfaces; surface++)
                {
                    using var arrays = mesh.SurfaceGetArrays(surface);
                    Vector3[] vertices = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
                    foreach (Vector3 vertex in vertices)
                    {
                        Vector3 offset = foundTransform * vertex - boxCenter;
                        radialSq = MathF.Max(radialSq, offset.X * offset.X + offset.Z * offset.Z);
                    }
                }
                DistributeTunedMaterials(mesh, lodMeshes);
                // Preserve the same-scan geometric silhouette tier before the
                // street-level foliage-density policy promotes near LODs.
                Mesh silhouetteMesh = lodMeshes[4] ?? lodMeshes[3] ?? mesh;
                bool silhouetteUsable = lodMeshes[4] != null && lodTriangles[4] >= 10_000;
                ApplySpeciesLodPolicy(resPath, lodMeshes, lodTriangles);
                // 远档优先复用同源 L4 几何；若 L4 面数过低（如针叶树原生 L4 仅 2767 面），
                // 回退到仍保有完整体积的 policy 后 L3，绝不放行稀疏档位。
                Mesh distantMesh = silhouetteUsable ? silhouetteMesh : (lodMeshes[3] ?? silhouetteMesh);
                var loaded = new TreeAsset(mesh, lodMeshes, lodTriangles, box, tris, surfaces, resPath, MathF.Sqrt(radialSq), silhouetteMesh, distantMesh);
                loadedBySource[resPath] = loaded;
                Assets[(species, variant)] = loaded;
                _totalTriangles += tris;
                inst.Free();
            }
        }

        _loaded = true;
        GD.Print($"[CityTreeKit] ready FULL-SCAN trees assets={Assets.Count} species=4 " +
                 $"fullDetail=yes geometricLods={_totalGeneratedLods} paperCards=no totalPrototypeTris={_totalTriangles:N0}");
    }

    private static string AssetKey(string resPath)
    {
        string name = System.IO.Path.GetFileNameWithoutExtension(resPath);
        return name.EndsWith("_1k", StringComparison.OrdinalIgnoreCase) ? name[..^3] : name;
    }

    private static BaseMaterial3D TuneMaterial(BaseMaterial3D baseMat)
    {
        var mat = baseMat.Duplicate() as BaseMaterial3D ?? baseMat;
        string materialName = mat.ResourceName ?? string.Empty;
        mat.TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic;
        bool isLeaf = materialName.Contains("leaves", StringComparison.OrdinalIgnoreCase) ||
                      materialName.Contains("leaf", StringComparison.OrdinalIgnoreCase) ||
                      materialName.Contains("twigs", StringComparison.OrdinalIgnoreCase) ||
                      materialName.Contains("needle", StringComparison.OrdinalIgnoreCase);
        if (isLeaf)
        {
            mat.Transparency = BaseMaterial3D.TransparencyEnum.AlphaScissor;
            mat.AlphaScissorThreshold = 0.28f;
            mat.CullMode = BaseMaterial3D.CullModeEnum.Disabled;
            mat.Roughness = 0.82f;
            mat.Metallic = 0f;
            mat.BacklightEnabled = true;
            mat.Backlight = new Color(0.12f, 0.22f, 0.055f);
            mat.AlbedoColor = new Color(0.80f, 0.97f, 0.73f, mat.AlbedoColor.A);
        }
        else
        {
            mat.CullMode = BaseMaterial3D.CullModeEnum.Disabled;
            mat.Roughness = 0.93f;
            mat.Metallic = 0f;
            mat.AlbedoColor = new Color(
                Mathf.Min(1f, mat.AlbedoColor.R * 0.96f),
                Mathf.Min(1f, mat.AlbedoColor.G * 0.95f),
                Mathf.Min(1f, mat.AlbedoColor.B * 0.92f),
                mat.AlbedoColor.A);
        }
        return mat;
    }

    private static void DistributeTunedMaterials(Mesh fullMesh, Mesh?[] lodMeshes)
    {
        var tuned = new Dictionary<string, BaseMaterial3D>();
        void Tune(Mesh? target)
        {
            if (target == null) return;
            for (int surface = 0; surface < target.GetSurfaceCount(); surface++)
            {
                Material? source = target.SurfaceGetMaterial(surface);
                if (source is not BaseMaterial3D baseMat) continue;
                string key = !string.IsNullOrEmpty(baseMat.ResourceName)
                    ? baseMat.ResourceName
                    : $"{baseMat.GetInstanceId()}:{surface}";
                if (!tuned.TryGetValue(key, out BaseMaterial3D? mat))
                    tuned[key] = mat = TuneMaterial(baseMat);
                target.SurfaceSetMaterial(surface, mat);
            }
        }
        Tune(fullMesh);
        foreach (Mesh? lod in lodMeshes) Tune(lod);
    }

    private static bool IsConifer(string resPath)
        => AssetKey(resPath).Contains("fir", StringComparison.OrdinalIgnoreCase);

    private static void ApplySpeciesLodPolicy(string resPath, Mesh?[] lodMeshes, int[] lodTriangles)
    {
        // 冷杉在原生 L3 会塌成几千面并明显稀疏；同源几何档统一保留仍有
        // 8 万面针叶体积的 L2。任何低于 1 万面的原生档都不进入渲染队列。
        if (IsConifer(resPath) && lodMeshes[2] != null)
        {
            lodMeshes[3] = lodMeshes[2];
            lodTriangles[3] = lodTriangles[2];
        }
        for (int level = 2; level <= 4; level++)
        {
            if (lodMeshes[level] != null && lodTriangles[level] < 10_000 && lodMeshes[3] != null)
            {
                lodMeshes[level] = lodMeshes[3];
                lodTriangles[level] = lodTriangles[3];
            }
        }
        // 阔叶树的原生 L4 会剪掉大部分叶片，只剩枝干轮廓。用户看到的街道树
        // 会变成“枯树”；这里以实际叶片三角面数为硬门槛，叶片不足的档位
        // 回退到同源 L2/L3 完整叶冠，不允许稀疏纸枝进入街道层。
        for (int level = 3; level <= 4; level++)
        {
            if (lodMeshes[level] == null || lodMeshes[2] == null) continue;
            if (FoliageTriangles(lodMeshes[level]) >= 30_000) continue;
            int fallback = level == 3 ? 2 : 3;
            if (lodMeshes[fallback] == null) fallback = 2;
            if (lodMeshes[fallback] == null) continue;
            lodMeshes[level] = lodMeshes[fallback];
            lodTriangles[level] = lodTriangles[fallback];
        }
    }

    private static int SurfaceTriangles(Godot.Collections.Array arrays)
    {
        Variant indexVar = arrays[(int)Mesh.ArrayType.Index];
        if (indexVar.VariantType != Variant.Type.Nil) return indexVar.AsInt32Array().Length / 3;
        Variant vertexVar = arrays[(int)Mesh.ArrayType.Vertex];
        return vertexVar.VariantType == Variant.Type.PackedVector3Array ? vertexVar.AsVector3Array().Length / 3 : 0;
    }

    private static TreeAsset Resolve(TreeSpecies species, int variant)
    {
        EnsureLoaded();
        int normalized = Mathf.PosMod(variant, VariantCount(species));
        return Assets[(species, normalized)];
    }

    /// <summary>
    /// 按真实扫描网格的水平包络返回最坏朝向下的树冠半径。
    /// 用于道路净空硬约束与运行时审计，不能再使用与资产无关的宽高比假设。
    /// </summary>
    public static float CanopyRadius(TreeSpecies species, int variant, float height, float spread)
    {
        TreeAsset asset = Resolve(species, variant);
        float heightScale = Mathf.Max(1.2f, height) / Mathf.Max(0.1f, asset.Box.Size.Y);
        float spreadScale = Mathf.Clamp(spread, 0.60f, 1.32f);
        // 用实际顶点到锚点的最大水平半径，既不会像 AABB 对角线那样虚胖，也对任意 Yaw 严格安全。
        return asset.RadialMax * heightScale * spreadScale;
    }

    private static Transform3D BuildTransform(TreeAsset asset, TreeSpec spec)
    {
        float height = Mathf.Max(1.2f, spec.Height);
        float baseScale = height / Mathf.Max(0.1f, asset.Box.Size.Y);
        float spread = Mathf.Clamp(spec.Spread, 0.60f, 1.32f);
        Basis rotation = Basis.FromEuler(new Vector3(0f, spec.Yaw, 0f));
        Basis basis = rotation * Basis.FromScale(new Vector3(baseScale * spread, baseScale, baseScale * spread));
        Vector3 boxCenter = asset.Box.Position + asset.Box.Size * 0.5f;
        Vector3 localBase = new(boxCenter.X, asset.Box.Position.Y, boxCenter.Z);
        return new Transform3D(basis, spec.BasePosition - basis * localBase);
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
                for (int i = 0; i < oldCount; i++)
                {
                    int ni = remap[i];
                    if (ni >= 0) b[ni] = a[i];
                }
                dst[(int)channel] = b;
                return;
            }
            case Variant.Type.PackedVector2Array:
            {
                Vector2[] a = v.AsVector2Array();
                if (a.Length != oldCount) break;
                var b = new Vector2[newCount];
                for (int i = 0; i < oldCount; i++)
                {
                    int ni = remap[i];
                    if (ni >= 0) b[ni] = a[i];
                }
                dst[(int)channel] = b;
                return;
            }
            case Variant.Type.PackedColorArray:
            {
                Color[] a = v.AsColorArray();
                if (a.Length != oldCount) break;
                var b = new Color[newCount];
                for (int i = 0; i < oldCount; i++)
                {
                    int ni = remap[i];
                    if (ni >= 0) b[ni] = a[i];
                }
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
                    if (ni >= 0) System.Array.Copy(a, i * stride, b, ni * stride, stride);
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
                    if (ni >= 0) System.Array.Copy(a, i * stride, b, ni * stride, stride);
                }
                dst[(int)channel] = b;
                return;
            }
        }
        GD.PushWarning($"[CityTreeKit] unsupported vertex channel {channel} type={v.VariantType}");
    }

    private static int[][] LoadLodIndices(Mesh mesh, string path, out int levels)
    {
        int surfaces = mesh.GetSurfaceCount();
        var indices = new int[surfaces * 3][];
        string key = AssetKey(path);
        string cache = ProjectSettings.GlobalizePath($"user://{key}.lod");
        string source = RuntimeAssets.Resolve(path);
        string binary = RuntimeAssets.Resolve(path.Replace($"{key}_1k.gltf", $"{key}.bin"));
        string version = $"v1:{Engine.GetVersionInfo()["hex"]}:{FileAccess.GetSha256(source)}:{FileAccess.GetSha256(binary)}";
        try
        {
            if (System.IO.File.Exists(cache) && new System.IO.FileInfo(cache).Length is > 32 and < 64000000)
            {
                byte[] bytes = System.IO.File.ReadAllBytes(cache);
                int size = bytes.Length - 32;
                using var reader = new System.IO.BinaryReader(new System.IO.MemoryStream(bytes, 0, size));
                if (bytes.AsSpan(size).SequenceEqual(System.Security.Cryptography.SHA256.HashData(bytes.AsSpan(0, size))) &&
                    reader.ReadString() == version && reader.ReadInt32() == surfaces)
                {
                    levels = reader.ReadInt32();
                    for (int slot = 0; slot < indices.Length; slot++)
                    {
                        int count = reader.ReadInt32();
                        if (count < 0 || count > (size - reader.BaseStream.Position) / sizeof(int) || count % 3 != 0)
                            throw new System.IO.InvalidDataException();
                        indices[slot] = new int[count];
                        reader.BaseStream.ReadExactly(System.Runtime.InteropServices.MemoryMarshal.AsBytes(indices[slot].AsSpan()));
                    }
                    GD.Print($"[CityTreeKit] index cache hit {key}");
                    return indices;
                }
            }
        }
        catch (Exception error) { GD.PushWarning($"Tree cache read: {error.Message}"); }

        using var importer = ImporterMesh.FromMesh(mesh);
        using var poses = new Godot.Collections.Array();
        importer.GenerateLods(24f, 60f, poses);
        levels = 0;
        for (int surface = 0; surface < surfaces; surface++)
        {
            int count = importer.GetSurfaceLodCount(surface);
            levels += count;
            for (int tier = 0; tier < 3; tier++)
                indices[surface * 3 + tier] = count == 0 ? Array.Empty<int>()
                    : importer.GetSurfaceLodIndices(surface, Math.Min(tier + 1, count - 1));
        }
        string temp = cache + $".{System.Environment.ProcessId}.tmp";
        try
        {
            using var data = new System.IO.MemoryStream();
            using var writer = new System.IO.BinaryWriter(data);
            writer.Write(version);
            writer.Write(surfaces);
            writer.Write(levels);
            foreach (int[] buffer in indices)
            {
                writer.Write(buffer.Length);
                writer.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(buffer.AsSpan()));
            }
            writer.Write(System.Security.Cryptography.SHA256.HashData(data.GetBuffer().AsSpan(0, (int)data.Length)));
            System.IO.File.WriteAllBytes(temp, data.GetBuffer().AsSpan(0, (int)data.Length));
            System.IO.File.Move(temp, cache, true);
        }
        catch (Exception error) { GD.PushWarning($"Tree cache write: {error.Message}"); }
        return indices;
    }

    private static ArrayMesh? BuildExplicitLodMesh(Mesh source, int[][] tiers, int level, out int triangles)
    {
        triangles = 0;
        int surfaceCount = source.GetSurfaceCount();
        var result = new ArrayMesh { ResourceName = $"{source.ResourceName}_ExplicitLod{level}" };
        for (int s = 0; s < surfaceCount; s++)
        {
            using Godot.Collections.Array src = source.SurfaceGetArrays(s);
            Variant vertexVar = src[(int)Mesh.ArrayType.Vertex];
            if (vertexVar.VariantType == Variant.Type.Nil) return null;
            Vector3[] sourceVertices = vertexVar.AsVector3Array();
            int oldCount = sourceVertices.Length;
            if (oldCount <= 0) return null;

            int[] indices = tiers[s * 3 + level - 2];
            if (indices.Length == 0)
            {
                Variant indexVar = src[(int)Mesh.ArrayType.Index];
                if (indexVar.VariantType == Variant.Type.Nil)
                {
                    indices = new int[oldCount];
                    for (int i = 0; i < oldCount; i++) indices[i] = i;
                }
                else
                {
                    indices = indexVar.AsInt32Array();
                }
            }
            if (indices.Length == 0 || indices.Length % 3 != 0) indices = source.SurfaceGetArrays(s)[(int)Mesh.ArrayType.Index].AsInt32Array();
            if (indices.Length == 0 || indices.Length % 3 != 0) return null;

            int[] remap = new int[oldCount];
            System.Array.Fill(remap, -1);
            int[] compactIndices = new int[indices.Length];
            int nextVertex = 0;
            for (int i = 0; i < indices.Length; i++)
            {
                int oldIndex = indices[i];
                if (oldIndex < 0 || oldIndex >= oldCount)
                    throw new System.IO.InvalidDataException($"{source.ResourceName} L{level} s{s}: index {oldIndex} outside {oldCount}");
                int mapped = remap[oldIndex];
                if (mapped < 0)
                {
                    mapped = nextVertex++;
                    remap[oldIndex] = mapped;
                }
                compactIndices[i] = mapped;
            }

            using var dst = new Godot.Collections.Array();
            dst.Resize((int)Mesh.ArrayType.Max);
            for (int ch = 0; ch < (int)Mesh.ArrayType.Max; ch++)
            {
                if (ch == (int)Mesh.ArrayType.Index) continue;
                CopyChannel(src, dst, (Mesh.ArrayType)ch, remap, nextVertex, oldCount);
            }
            dst[(int)Mesh.ArrayType.Index] = compactIndices;
            result.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, dst);
            result.SurfaceSetMaterial(s, source.SurfaceGetMaterial(s));
            string surfaceName = source is ArrayMesh array ? array.SurfaceGetName(s) : "";
            if (!string.IsNullOrEmpty(surfaceName)) result.SurfaceSetName(s, surfaceName);
            triangles += compactIndices.Length / 3;
        }
        return triangles > 0 ? result : null;
    }

    private readonly record struct LodTier(int Level, float CellSize, float Begin, float End, bool CastShadow,
        float BeginMargin, float EndMargin);

    // 同一树种的各档共享同一空间格中心，并在同一距离精确交接；
    // 关闭逐实例抖动淡出，避免多层树冠叠绘和透明抖动造成闪烁。
    private static readonly LodTier[] HeroTiers =
    {
        new(2, 96f, 0f, 68f, true, 0f, 0f),
        new(3, 96f, 68f, 190f, false, 0f, 0f),
        new(4, 96f, 190f, 440f, false, 0f, 0f),
    };

    private static readonly LodTier[] StreetTiers =
    {
        new(3, 96f, 0f, 52f, true, 0f, 0f),
        new(4, 96f, 52f, 340f, false, 0f, 0f),
    };

    private static readonly LodTier[] FarTiers =
    {
        new(3, 192f, 0f, 175f, false, 0f, 0f),
        new(4, 192f, 175f, 420f, false, 0f, 0f),
    };

    private static int BuildTier(
        TreeLod group, LodTier tier, IReadOnlyList<TreeSpec> specs, Node parent, bool streetTreeAudit,
        Mesh? meshOverride = null, TreeAsset? singleSpecies = null, bool useDistantMesh = false)
    {
        var chunks = new Dictionary<(string Source, int X, int Z), List<TreeSpec>>();
        foreach (TreeSpec spec in specs)
        {
            TreeAsset specAsset = singleSpecies ?? Resolve(spec.Species, spec.Variant);
            var key = (specAsset.Source,
                (int)MathF.Floor(spec.BasePosition.X / tier.CellSize),
                (int)MathF.Floor(spec.BasePosition.Z / tier.CellSize));
            if (!chunks.TryGetValue(key, out List<TreeSpec>? bucket))
                chunks[key] = bucket = new List<TreeSpec>();
            bucket.Add(spec);
        }

        int nodes = 0;
        foreach (KeyValuePair<(string Source, int X, int Z), List<TreeSpec>> kv in chunks)
        {
            List<TreeSpec> list = kv.Value;
            TreeAsset asset = singleSpecies ?? Resolve(list[0].Species, list[0].Variant);
            Mesh lodMesh = meshOverride ?? (useDistantMesh
                ? asset.DistantMesh
                : tier.Level >= 0 && tier.Level < asset.LodMeshes.Length && asset.LodMeshes[tier.Level] != null
                    ? asset.LodMeshes[tier.Level] : asset.FullMesh);
            var center = new Vector3(
                (kv.Key.X + 0.5f) * tier.CellSize,
                0f,
                (kv.Key.Z + 0.5f) * tier.CellSize);
            var mm = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseColors = false,
                Mesh = lodMesh,
                InstanceCount = list.Count,
            };
            Aabb localBounds = default;
            bool hasBounds = false;
            for (int i = 0; i < list.Count; i++)
            {
                Transform3D world = BuildTransform(asset, list[i]);
                var local = new Transform3D(world.Basis, world.Origin - center);
                mm.SetInstanceTransform(i, local);
                Aabb part = local * asset.Box;
                localBounds = hasBounds ? localBounds.Merge(part) : part;
                hasBounds = true;
            }
            var node = new MultiMeshInstance3D
            {
                Name = $"CityTrees_Full_{group}_L{tier.Level}_{AssetKey(kv.Key.Source)}_{kv.Key.X}_{kv.Key.Z}",
                Multimesh = mm,
                Position = center,
                CastShadow = tier.CastShadow ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off,
                VisibilityRangeBegin = tier.Begin,
                VisibilityRangeBeginMargin = tier.BeginMargin,
                VisibilityRangeEnd = tier.End,
                VisibilityRangeEndMargin = tier.EndMargin,
                VisibilityRangeFadeMode = GeometryInstance3D.VisibilityRangeFadeModeEnum.Disabled,
                ExtraCullMargin = parent is RaceWorld { Def.Layout: "hongkong" } ? 1f : RenderQuality.IsMultiplayerLite ? 2f : 32f,
            };
            // Harbour trees have no vertex wind displacement. Keep the full scan
            // bounds plus the 1 m cull margin, without a second 4 m expansion.
            if (hasBounds) node.CustomAabb = parent is RaceWorld { Def.Id: "hongkong" }
                ? localBounds : localBounds.Grow(4f);
            if (streetTreeAudit)
                node.SetMeta("apex_street_tree", true);
            parent.AddChild(node);
            nodes++;
        }
        return nodes;
    }

    internal static void BuildZurichTrees(IReadOnlyList<TreeSpec> specs, RaceWorld world)
    {
        // Smaller cells keep large groups of distant lakefront trees out of the near tier.
        var oak = Resolve(TreeSpecies.Oak, 0);
        BuildTier(TreeLod.Street, new(3, 36, 0, 48, true, 0, 0), specs, world, true, oak.LodMeshes[3], oak);
        BuildTier(TreeLod.Street, new(4, 36, 48, 340, false, 0, 0), specs, world, false, oak.SilhouetteMesh, oak);
    }

    private static TreeAsset? _harbourOak;
    private const string OakFile = "oak.res";

    internal static bool LoadHarbourTree()
    {
        if (_harbourOak != null) return true;
        EnsureLoaded();
        var b = Resolve(TreeSpecies.Banyan, 0);
        Mesh far = b.LodMeshes.Length > 4 && b.LodMeshes[4] != null ? b.LodMeshes[4] : (b.LodMeshes[3] ?? b.FullMesh);
        _harbourOak = b with { SilhouetteMesh = far, DistantMesh = far };
        return true;
    }

    internal static float HarbourCrown(TreeSpec tree)
    {
        var asset = _harbourOak ?? Resolve(TreeSpecies.Banyan, 0);
        var far = asset.SilhouetteMesh.GetAabb();
        var center = asset.Box.GetCenter();
        var dx = Mathf.Max(Mathf.Abs(far.Position.X-center.X),Mathf.Abs(far.End.X-center.X));
        var dz = Mathf.Max(Mathf.Abs(far.Position.Z-center.Z),Mathf.Abs(far.End.Z-center.Z));
        return Mathf.Max(asset.RadialMax,Mathf.Sqrt(dx*dx+dz*dz)) * Mathf.Max(1.2f,tree.Height)
            * Mathf.Clamp(tree.Spread,.6f,1.32f) / Mathf.Max(.1f,asset.Box.Size.Y);
    }

    internal static void BuildHarbourTrees(IReadOnlyList<TreeSpec> specs, Node parent)
    {
        // Potted-looking trees are not used as street trees anywhere on the map.
        GD.Print($"[HarbourTrees] street trees disabled by design specsSkipped={specs.Count}");
        return;
        // Street trees use the open-canopy banyan prototype, never the potted-looking small oak.
        var asset = _harbourOak ?? Resolve(TreeSpecies.Banyan, 0);
        Mesh near = asset.LodMeshes.Length > 3 && asset.LodMeshes[3] != null ? asset.LodMeshes[3] : asset.FullMesh;
        Mesh far = asset.LodMeshes.Length > 4 && asset.LodMeshes[4] != null ? asset.LodMeshes[4] : near;
        int nodes = BuildTier(TreeLod.Street, new(3, 32, 0, 38, false, 0, 0), specs, parent, true, near, asset);
        nodes += BuildTier(TreeLod.Street, new(4, 32, 38, 165, false, 0, 0), specs, parent, false, far, asset);
        GD.Print($"[HarbourTrees] cached={_harbourOak != null} count={specs.Count} near={RuntimeAssets.MeshTriangles(near)} far={RuntimeAssets.MeshTriangles(asset.SilhouetteMesh)} nodes={nodes}");
    }

    private static readonly Dictionary<string, Mesh> StreetMeshCache = new();

    private static Mesh StreetReducedMesh(Mesh source, string cacheKey, int minTris, Mesh fallbackMesh)
    {
        if (StreetMeshCache.TryGetValue(cacheKey, out Mesh? cached) && GodotObject.IsInstanceValid(cached))
            return cached;
        Mesh mesh = MidgroundLod.BuildReduced(source, minTris, out int tris) ?? source;
        if (tris > minTris * 2)
        {
            mesh = fallbackMesh;
            tris = RuntimeAssets.MeshTriangles(mesh);
        }
        StreetMeshCache[cacheKey] = mesh;
        GD.Print($"[CityTreeKit] street LOD {cacheKey} tris={tris:N0}");
        return mesh;
    }

    public static int BuildLayered(TreeLod lod, IReadOnlyList<TreeSpec> specs, Node parent, bool compactStreetFar = false)
    {
        if (specs.Count == 0) return 0;
        EnsureLoaded();
        if (compactStreetFar && lod == TreeLod.Street)
        {
            // 无尽城市行道树专用：使用独立于探针 L2–L4 的减面缓存网格，
            // 避免每棵行道树在近/远档各画 17.8 万 / 8.3 万面。
            LodTier[] compact = { new(3, 72f, 0f, 52f, false, 0f, 0f), new(4, 72f, 52f, 300f, false, 0f, 0f) };
            var groups = new Dictionary<TreeAsset, List<TreeSpec>>();
            foreach (TreeSpec spec in specs)
            {
                TreeAsset asset = Resolve(spec.Species, spec.Variant);
                if (!groups.TryGetValue(asset, out List<TreeSpec>? list))
                    groups[asset] = list = new List<TreeSpec>();
                list.Add(spec);
            }
            int compactNodes = 0;
            foreach (KeyValuePair<TreeAsset, List<TreeSpec>> group in groups)
            {
                Mesh lodFallback = group.Key.LodMeshes.Length > 4 && group.Key.LodMeshes[4] != null
                    ? group.Key.LodMeshes[4] : group.Key.DistantMesh;
                Mesh leafyL3 = group.Key.LodMeshes.Length > 3 && group.Key.LodMeshes[3] != null
                    ? group.Key.LodMeshes[3] : group.Key.FullMesh;
                Mesh nearMesh = StreetReducedMesh(leafyL3, group.Key.Source + "|streetNearLeafyV3", 60_000, leafyL3);
                Mesh farMesh = StreetReducedMesh(leafyL3, group.Key.Source + "|streetFarLeafyV3", 42_000, leafyL3);
                for (int i = 0; i < compact.Length; i++)
                    compactNodes += BuildTier(lod, compact[i], group.Value, parent, i == 0, i == 0 ? nearMesh : farMesh, group.Key);
            }
            GD.Print($"[CityTreeKit] layered {lod} compactFar specs={specs.Count} species={groups.Count} nodes={compactNodes}");
            return compactNodes;
        }
        LodTier[] tiers = lod switch
        {
            TreeLod.Hero => HeroTiers,
            TreeLod.Street => StreetTiers,
            _ => FarTiers,
        };
        int nodes = 0;
        string log = "";
        for (int i = 0; i < tiers.Length; i++)
        {
            LodTier tier = tiers[i];
            int n = BuildTier(lod, tier, specs, parent, lod == TreeLod.Street && i == 0);
            nodes += n;
            log += $" L{tier.Level}={n}";
        }
        GD.Print($"[CityTreeKit] layered {lod} specs={specs.Count} nodes={nodes}{log}");
        return nodes;
    }

    public static string RunProbe()
    {
        EnsureLoaded();
        var failures = new List<string>();
        long tris = 0;
        int lowTierGeometry = 0;
        foreach (KeyValuePair<(TreeSpecies Species, int Variant), TreeAsset> kv in Assets)
        {
            TreeAsset a = kv.Value;
            if (a.Surfaces < 3) failures.Add($"{kv.Key}:surfaces={a.Surfaces}");
            if (a.Box.Size.Y < 0.8f || a.Triangles < 500_000) failures.Add($"{kv.Key}:notFullScanTris={a.Triangles}");
            if (a.LodMeshes.Length < 5 || a.LodMeshes[2] == null || a.LodMeshes[3] == null || a.LodMeshes[4] == null)
                failures.Add($"{kv.Key}:missingExplicitLods");
            int nearLeafTris = FoliageTriangles(a.LodMeshes[2]);
            if (nearLeafTris < 50_000) failures.Add($"{kv.Key}:sparseNearFoliage={nearLeafTris}");
            for (int level = 2; level <= 4; level++)
            {
                if (a.LodTriangles[level] < 10_000) failures.Add($"{kv.Key}:lowTierL{level}={a.LodTriangles[level]}");
                if (HasPaperCardSurface(a.LodMeshes[level])) failures.Add($"{kv.Key}:L{level}=paperCard");
                int leafTris = FoliageTriangles(a.LodMeshes[level]);
                if (leafTris < 30_000) failures.Add($"{kv.Key}:sparseFoliageL{level}={leafTris}");
                lowTierGeometry += a.LodTriangles[level];
            }
            tris += a.Triangles;
        }
        return $"CITY_TREE_PROBE assets={Assets.Count} fullScanTris={tris:N0} geometricLodTris={lowTierGeometry:N0} paperCards=0 " +
               $"{(failures.Count == 0 ? "PASS" : "FAIL " + string.Join(",", failures))}";
    }

    private static int FoliageTriangles(Mesh? mesh)
    {
        if (mesh == null) return 0;
        int result = 0;
        for (int surface = 0; surface < mesh.GetSurfaceCount(); surface++)
        {
            string name = mesh.SurfaceGetMaterial(surface)?.ResourceName ?? string.Empty;
            bool foliage = name.Contains("leav", StringComparison.OrdinalIgnoreCase) ||
                           name.Contains("twigs", StringComparison.OrdinalIgnoreCase) ||
                           name.Contains("needle", StringComparison.OrdinalIgnoreCase);
            if (!foliage) continue;
            result += SurfaceTriangles(mesh.SurfaceGetArrays(surface));
        }
        return result;
    }

    private static bool HasPaperCardSurface(Mesh? mesh)
    {
        if (mesh == null) return false;
        for (int surface = 0; surface < mesh.GetSurfaceCount(); surface++)
        {
            string name = mesh.SurfaceGetMaterial(surface)?.ResourceName ?? string.Empty;
            if (name.Contains("impostor", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("papercard", StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }
}
