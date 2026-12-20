using Godot;
using System;
using System.Collections.Generic;

namespace ApexOverflowNative;

/// <summary>
/// 精品城市行道树运行时：使用 Poly Haven 实拍扫描高模树，
/// 从同一全精度网格预烘焙显式 LOD，并按距离带分块渲染。
/// 近景保留高面数扫描细节，中远景逐级减少不可见叶片与枝干，不替换为独立低模资产。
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
    }

    public readonly record struct TreeSpec(
        Vector3 BasePosition, float Height, float Spread, float Yaw, TreeSpecies Species, int Variant);

    private const string ScanRoot = "res://assets/models/city_trees_scan";
    private const string PlantRoot = "res://assets/nature/plants";
    private const string BakedRoot = "res://assets/models/city_trees_scan/baked";

    private sealed record TreeAsset(
        Mesh FullMesh, Mesh[] LodMeshes, int[] LodTriangles, Aabb Box,
        int Triangles, int Surfaces, string Source, float RadialMax, bool ImpostorReady);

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
            TreeSpecies.Aspen => ScanAsset("tree_small_02"),
            TreeSpecies.SnowPine => $"{PlantRoot}/fir_sapling_medium/fir_sapling_medium_1k.gltf",
            _ => $"{PlantRoot}/fir_sapling_medium/fir_sapling_medium_1k.gltf",
        };
    }

    public static void EnsureLoaded()
    {
        if (_loaded) return;
        _totalTriangles = 0;
        _totalGeneratedLods = 0;
        var loadedBySource = new Dictionary<string, TreeAsset>();
        string bakeFlag = OS.GetEnvironment("APEX_BAKE_TREE_LODS");
        bool bakeRequested = bakeFlag == "1" || bakeFlag.Equals("true", StringComparison.OrdinalIgnoreCase);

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
                if (!bakeRequested && TryLoadBaked(resPath, out TreeAsset? baked))
                {
                    loadedBySource[resPath] = baked!;
                    Assets[(species, variant)] = baked!;
                    _totalTriangles += baked!.Triangles;
                    continue;
                }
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
                lodTriangles[0] = mesh.GetFaces().Length / 3;
                if (mesh.GetSurfaceCount() > 0)
                {
                    try
                    {
                        ImporterMesh importer = ImporterMesh.FromMesh(mesh);
                        importer.GenerateLods(24f, 60f, new Godot.Collections.Array());
                        long lodLevels = 0;
                        string lodSummary = "";
                        for (int surface = 0; surface < importer.GetSurfaceCount(); surface++)
                        {
                            int lodCount = importer.GetSurfaceLodCount(surface);
                            lodLevels += lodCount;
                            lodSummary += $" s{surface}:{lodCount}[";
                            for (int li = 0; li < lodCount; li++)
                            {
                                int lodTris = importer.GetSurfaceLodIndices(surface, li).Length / 3;
                                lodSummary += $"{(li == 0 ? "" : ",")}{importer.GetSurfaceLodSize(surface, li):0.00}/{lodTris}";
                            }
                            lodSummary += "]";
                        }
                        if (lodLevels > 0)
                        {
                            _totalGeneratedLods += lodLevels;
                            string explicitSummary = "";
                            for (int level = 1; level < lodMeshes.Length; level++)
                            {
                                ArrayMesh? explicitMesh = BuildExplicitLodMesh(mesh, importer, level, out int explicitTris);
                                if (explicitMesh == null) continue;
                                lodMeshes[level] = explicitMesh;
                                lodTriangles[level] = explicitTris;
                                explicitSummary += $"{(level == 1 ? "" : ",")}{explicitTris}";
                            }
                            GD.Print($"[CityTreeKit] explicitLods {System.IO.Path.GetFileName(resPath)} levels=[{explicitSummary}] " +
                                     $"raw={lodTriangles[0]:N0} generated={lodSummary}");
                        }
                    }
                    catch (Exception ex)
                    {
                        GD.PushWarning($"[CityTreeKit] runtime LOD generation failed for {resPath}: {ex.Message}");
                    }
                }

                Aabb box = foundTransform * found.GetAabb();
                Vector3[] faces = mesh.GetFaces();
                int tris = faces.Length / 3;
                Vector3 boxCenter = box.Position + box.Size * 0.5f;
                float radialSq = 0f;
                for (int f = 0; f < faces.Length; f++)
                {
                    Vector3 p = foundTransform * faces[f];
                    float dx = p.X - boxCenter.X;
                    float dz = p.Z - boxCenter.Z;
                    float d = dx * dx + dz * dz;
                    if (d > radialSq) radialSq = d;
                }
                DistributeTunedMaterials(mesh, lodMeshes);
                ApplySpeciesLodPolicy(resPath, lodMeshes, lodTriangles);
                bool impostorReady = ApplyDisplayLods(resPath, box, lodMeshes, lodTriangles);
                if (bakeRequested)
                    PersistBakedLods(resPath, mesh, lodMeshes, lodTriangles, box, MathF.Sqrt(radialSq), tris, surfaces);
                var loaded = new TreeAsset(mesh, lodMeshes, lodTriangles, box, tris, surfaces, resPath, MathF.Sqrt(radialSq), impostorReady);
                loadedBySource[resPath] = loaded;
                Assets[(species, variant)] = loaded;
                _totalTriangles += tris;
                inst.Free();
            }
        }

        _loaded = true;
        GD.Print($"[CityTreeKit] ready FULL-SCAN trees assets={Assets.Count} species=4 " +
                 $"fullDetail=yes runtimeLods={_totalGeneratedLods} totalPrototypeTris={_totalTriangles:N0}");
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

    private static string MetaPath(string resPath) => $"{BakedRoot}/{AssetKey(resPath)}/meta.json";
    private static string LodPath(string resPath, int level) => $"{BakedRoot}/{AssetKey(resPath)}/L{level}.res";

    private static void PersistBakedLods(string resPath, Mesh fullMesh, Mesh?[] lodMeshes, int[] lodTriangles,
        Aabb box, float radialMax, int tris, int surfaces)
    {
        try
        {
            string key = AssetKey(resPath);
            string dir = $"{BakedRoot}/{key}";
            DirAccess.MakeDirRecursiveAbsolute(ProjectSettings.GlobalizePath(dir));
            var savedMaterials = new Dictionary<ulong, string>();
            foreach (Mesh? mesh in lodMeshes)
            {
                if (mesh == null) continue;
                for (int surface = 0; surface < mesh.GetSurfaceCount(); surface++)
                {
                    if (mesh.SurfaceGetMaterial(surface) is not Resource material) continue;
                    ulong id = material.GetInstanceId();
                    if (savedMaterials.ContainsKey(id)) continue;
                    string rawName = string.IsNullOrEmpty(material.ResourceName)
                        ? $"surface_{surface}"
                        : material.ResourceName;
                    var safe = new System.Text.StringBuilder(rawName.Length);
                    foreach (char ch in rawName)
                        safe.Append(char.IsLetterOrDigit(ch) ? ch : '_');
                    string matPath = $"{dir}/mat_{safe}.res";
                    Error matErr = ResourceSaver.Save(material, matPath,
                        ResourceSaver.SaverFlags.Compress | ResourceSaver.SaverFlags.ChangePath);
                    if (matErr == Error.Ok)
                    {
                        material.TakeOverPath(matPath);
                        savedMaterials[id] = matPath;
                    }
                }
            }
            var summary = new Godot.Collections.Array();
            for (int level = 2; level <= 5; level++)
            {
                if (lodMeshes[level] is not ArrayMesh lod) continue;
                string target = LodPath(resPath, level);
                Error err = ResourceSaver.Save(lod, target, ResourceSaver.SaverFlags.Compress);
                if (err != Error.Ok)
                {
                    GD.PushWarning($"[CityTreeKit] bake save failed {target}: {err}");
                    continue;
                }
                summary.Add($"{System.IO.Path.GetFileName(target)}={lodTriangles[level]}");
            }
            var meta = new Godot.Collections.Dictionary
            {
                ["source"] = resPath,
                ["full_triangles"] = tris,
                ["surfaces"] = surfaces,
                ["radial_max"] = radialMax,
                ["box_x"] = box.Position.X,
                ["box_y"] = box.Position.Y,
                ["box_z"] = box.Position.Z,
                ["box_sx"] = box.Size.X,
                ["box_sy"] = box.Size.Y,
                ["box_sz"] = box.Size.Z,
                ["lod2"] = lodTriangles[2],
                ["lod3"] = lodTriangles[3],
                ["lod4"] = lodTriangles[4],
                ["lod5"] = lodTriangles[5],
            };
            using (FileAccess? file = FileAccess.Open(MetaPath(resPath), FileAccess.ModeFlags.Write))
                file?.StoreString(Json.Stringify(meta));
            GD.Print($"[CityTreeKit] baked {key} [{string.Join(",", summary)}]");
        }
        catch (Exception ex)
        {
            GD.PushWarning($"[CityTreeKit] bake failed for {resPath}: {ex.Message}");
        }
    }

    private static bool TryLoadBaked(string resPath, out TreeAsset? asset)
    {
        asset = null;
        string metaFile = MetaPath(resPath);
        if (!FileAccess.FileExists(metaFile)) return false;
        Mesh?[] lodMeshes = new Mesh?[6];
        int[] lodTriangles = new int[6];
        try
        {
            using FileAccess? file = FileAccess.Open(metaFile, FileAccess.ModeFlags.Read);
            if (file == null) return false;
            Variant parsed = Json.ParseString(file.GetAsText());
            if (parsed.VariantType != Variant.Type.Dictionary) return false;
            Godot.Collections.Dictionary meta = parsed.AsGodotDictionary();
            for (int level = 2; level <= 5; level++)
            {
                string path = LodPath(resPath, level);
                if (!ResourceLoader.Exists(path)) return false;
                ArrayMesh? mesh = ResourceLoader.Load<ArrayMesh>(path, "", ResourceLoader.CacheMode.Reuse);
                if (mesh == null || mesh.GetSurfaceCount() <= 0) return false;
                lodMeshes[level] = mesh;
                lodTriangles[level] = (int)meta[$"lod{level}"];
            }
            lodMeshes[0] = lodMeshes[2];
            lodMeshes[1] = lodMeshes[2];
            lodTriangles[0] = (int)meta["full_triangles"];
            lodTriangles[1] = lodTriangles[2];
            var box = new Aabb(
                new Vector3((float)meta["box_x"], (float)meta["box_y"], (float)meta["box_z"]),
                new Vector3((float)meta["box_sx"], (float)meta["box_sy"], (float)meta["box_sz"]));
            int fullTris = (int)meta["full_triangles"];
            int surfaceCount = (int)meta["surfaces"];
            float radialMax = (float)meta["radial_max"];
            ApplySpeciesLodPolicy(resPath, lodMeshes!, lodTriangles);
            bool impostorReady = ApplyDisplayLods(resPath, box, lodMeshes!, lodTriangles);
            asset = new TreeAsset(lodMeshes[2]!, lodMeshes!, lodTriangles, box, fullTris, surfaceCount, resPath, radialMax, impostorReady);
            GD.Print($"[CityTreeKit] loaded baked {AssetKey(resPath)} " +
                     $"L2={lodTriangles[2]:N0} L3={lodTriangles[3]:N0} L4={lodTriangles[4]:N0} L5={lodTriangles[5]:N0} " +
                     $"impostor={(impostorReady ? "yes" : "fallback-L3")}");
            return true;
        }
        catch (Exception ex)
        {
            GD.PushWarning($"[CityTreeKit] baked load failed for {resPath}: {ex.Message}");
            return false;
        }
    }

    private static bool IsConifer(string resPath)
        => AssetKey(resPath).Contains("fir", StringComparison.OrdinalIgnoreCase);

    private static void ApplySpeciesLodPolicy(string resPath, Mesh?[] lodMeshes, int[] lodTriangles)
    {
        // 冷杉由 7.1 万个细碎针叶簇组成，原生 L3 仅剩下 5,438 面会显著稀疏；
        // 中景直接沿用仍保有 8.1 万面针叶的 L2，再在远档切到扫描替身。
        if (IsConifer(resPath) && lodMeshes[2] != null)
        {
            lodMeshes[3] = lodMeshes[2];
            lodTriangles[3] = lodTriangles[2];
        }
    }

    private static bool ApplyDisplayLods(string resPath, Aabb box, Mesh?[] lodMeshes, int[] lodTriangles)
    {
        if (TryBuildImpostor(resPath, box, out ArrayMesh? foliageCards) && foliageCards != null)
        {
            // 中远景保留原生扫描枝干/树皮，只把原生 LOD 压塌的叶片层替换为
            // 同一棵高模树渲染出的正/侧双面树冠，避免只剩枝干或整棵树变成纸片。
            ArrayMesh? hybrid4 = BuildHybridLod(lodMeshes[4], foliageCards, $"{AssetKey(resPath)}_L4_Hybrid", out int tris4);
            ArrayMesh? hybrid5 = BuildHybridLod(lodMeshes[5], foliageCards, $"{AssetKey(resPath)}_L5_Hybrid", out int tris5);
            if (hybrid4 != null && hybrid5 != null)
            {
                lodMeshes[4] = hybrid4;
                lodMeshes[5] = hybrid5;
                lodTriangles[4] = tris4;
                lodTriangles[5] = tris5;
                return true;
            }
        }

        // 树冠替身资源缺失时也绝不回退到只剩枝干的 L4/L5，退到仍有完整叶片的 L3。
        if (lodMeshes[3] != null)
        {
            lodMeshes[4] = lodMeshes[3];
            lodMeshes[5] = lodMeshes[3];
            lodTriangles[4] = lodTriangles[3];
            lodTriangles[5] = lodTriangles[3];
        }
        return false;
    }

    private static ArrayMesh? BuildHybridLod(Mesh? native, ArrayMesh foliageCards, string resourceName, out int triangles)
    {
        triangles = 0;
        var result = new ArrayMesh { ResourceName = resourceName };
        if (native != null)
        {
            for (int surface = 0; surface < native.GetSurfaceCount(); surface++)
            {
                if (IsFoliageSurface(native, surface)) continue;
                Godot.Collections.Array arrays = native.SurfaceGetArrays(surface);
                int target = result.GetSurfaceCount();
                Mesh.PrimitiveType primitive = native is ArrayMesh nativeArray
                    ? nativeArray.SurfaceGetPrimitiveType(surface)
                    : Mesh.PrimitiveType.Triangles;
                result.AddSurfaceFromArrays(primitive, arrays);
                result.SurfaceSetMaterial(target, native.SurfaceGetMaterial(surface));
                string surfaceName = native is ArrayMesh namedArray ? namedArray.SurfaceGetName(surface) : "";
                if (!string.IsNullOrEmpty(surfaceName)) result.SurfaceSetName(target, surfaceName);
                triangles += SurfaceTriangles(arrays);
            }
        }
        for (int surface = 0; surface < foliageCards.GetSurfaceCount(); surface++)
        {
            Godot.Collections.Array arrays = foliageCards.SurfaceGetArrays(surface);
            int target = result.GetSurfaceCount();
            result.AddSurfaceFromArrays(foliageCards.SurfaceGetPrimitiveType(surface), arrays);
            result.SurfaceSetMaterial(target, foliageCards.SurfaceGetMaterial(surface));
            result.SurfaceSetName(target, "foliage_impostor");
            triangles += SurfaceTriangles(arrays);
        }
        return triangles > 0 ? result : null;
    }

    private static bool IsFoliageSurface(Mesh mesh, int surface)
    {
        string name = mesh.SurfaceGetMaterial(surface)?.ResourceName ?? string.Empty;
        return name.Contains("leaf", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("twigs", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("needle", StringComparison.OrdinalIgnoreCase);
    }

    private static int SurfaceTriangles(Godot.Collections.Array arrays)
    {
        Variant indexVar = arrays[(int)Mesh.ArrayType.Index];
        if (indexVar.VariantType != Variant.Type.Nil) return indexVar.AsInt32Array().Length / 3;
        Variant vertexVar = arrays[(int)Mesh.ArrayType.Vertex];
        return vertexVar.VariantType == Variant.Type.PackedVector3Array ? vertexVar.AsVector3Array().Length / 3 : 0;
    }

    private static bool TryBuildImpostor(string resPath, Aabb box, out ArrayMesh? mesh)
    {
        mesh = null;
        string key = AssetKey(resPath);
        string pngPath = $"{BakedRoot}/{key}/impostor.png";
        if (!RuntimeAssets.Exists(pngPath)) return false;
        try
        {
            byte[] png = RuntimeAssets.GetBytes(pngPath);
            var image = new Image();
            if (image.LoadPngFromBuffer(png) != Error.Ok || image.IsEmpty()) return false;

            Vector3 center = box.Position + box.Size * 0.5f;
            float span = MathF.Max(box.Size.X, MathF.Max(box.Size.Y, box.Size.Z)) * 1.06f;
            string metaPath = $"{BakedRoot}/{key}/impostor.json";
            if (RuntimeAssets.Exists(metaPath))
            {
                Variant parsed = Json.ParseString(System.Text.Encoding.UTF8.GetString(RuntimeAssets.GetBytes(metaPath)));
                if (parsed.VariantType == Variant.Type.Dictionary)
                {
                    Godot.Collections.Dictionary meta = parsed.AsGodotDictionary();
                    span = (float)meta["span"];
                    center = new Vector3((float)meta["cx"], (float)meta["cy"], (float)meta["cz"]);
                }
            }

            image.GenerateMipmaps();
            ImageTexture texture = ImageTexture.CreateFromImage(image);
            var material = new StandardMaterial3D
            {
                ResourceName = $"{key}_tree_impostor",
                AlbedoTexture = texture,
                AlbedoColor = Colors.White,
                Transparency = BaseMaterial3D.TransparencyEnum.AlphaScissor,
                AlphaScissorThreshold = 0.34f,
                AlphaAntialiasingMode = BaseMaterial3D.AlphaAntiAliasing.AlphaToCoverage,
                AlphaAntialiasingEdge = 0.35f,
                CullMode = BaseMaterial3D.CullModeEnum.Disabled,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic,
            };

            float half = span * 0.5f;
            float x0 = center.X - half;
            float x1 = center.X + half;
            float y0 = center.Y - half;
            float y1 = center.Y + half;
            float z0 = center.Z - half;
            float z1 = center.Z + half;

            // 正/侧两片交叉树冠替身：由同一棵全精度扫描树的叶片层渲染，远景仅 4 面。
            Vector3[] vertices =
            {
                new(x0, y0, center.Z), new(x1, y0, center.Z), new(x1, y1, center.Z), new(x0, y1, center.Z),
                new(center.X, y0, z1), new(center.X, y0, z0), new(center.X, y1, z0), new(center.X, y1, z1),
            };
            Vector3[] normals = new Vector3[8];
            System.Array.Fill(normals, Vector3.Up);
            Vector2[] uvs =
            {
                new(0.0f, 1.0f), new(0.5f, 1.0f), new(0.5f, 0.0f), new(0.0f, 0.0f),
                new(0.5f, 1.0f), new(1.0f, 1.0f), new(1.0f, 0.0f), new(0.5f, 0.0f),
            };
            int[] indices = { 0, 1, 2, 0, 2, 3, 4, 5, 6, 4, 6, 7 };
            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = vertices;
            arrays[(int)Mesh.ArrayType.Normal] = normals;
            arrays[(int)Mesh.ArrayType.TexUV] = uvs;
            arrays[(int)Mesh.ArrayType.Index] = indices;

            var card = new ArrayMesh { ResourceName = $"{key}_TreeImpostor" };
            card.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            card.SurfaceSetMaterial(0, material);
            card.SurfaceSetName(0, "foliage_impostor");
            mesh = card;
            return true;
        }
        catch (Exception ex)
        {
            GD.PushWarning($"[CityTreeKit] impostor load failed for {resPath}: {ex.Message}");
            return false;
        }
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

    private static ArrayMesh? BuildExplicitLodMesh(Mesh source, ImporterMesh importer, int level, out int triangles)
    {
        triangles = 0;
        int surfaceCount = source.GetSurfaceCount();
        if (surfaceCount <= 0 || importer.GetSurfaceCount() != surfaceCount) return null;
        var result = new ArrayMesh { ResourceName = $"{source.ResourceName}_ExplicitLod{level}" };
        for (int s = 0; s < surfaceCount; s++)
        {
            Godot.Collections.Array src = source.SurfaceGetArrays(s);
            Variant vertexVar = src[(int)Mesh.ArrayType.Vertex];
            if (vertexVar.VariantType == Variant.Type.Nil) return null;
            Vector3[] sourceVertices = vertexVar.AsVector3Array();
            int oldCount = sourceVertices.Length;
            if (oldCount <= 0) return null;

            int[] indices;
            int lodCount = importer.GetSurfaceLodCount(s);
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

    private readonly record struct LodTier(int Level, float CellSize, float Begin, float End, bool CastShadow);

    // 范围是MultiMesh节点中心到相机的距离：地块越小近景切换越精确，远档用大格降低节点数。
    private static readonly LodTier[] HeroTiers =
    {
        new(2, 48f, 0f, 75f, true),
        new(3, 96f, 75f, 200f, true),
        new(4, 192f, 200f, 460f, false),
        new(5, 384f, 460f, 786f, false),
    };

    private static readonly LodTier[] StreetTiers =
    {
        new(3, 56f, 0f, 56f, true),
        new(4, 56f, 56f, 132f, false),
        new(4, 176f, 132f, 380f, false),
        new(5, 512f, 380f, 900f, false),
    };

    private static readonly LodTier[] FarTiers =
    {
        new(4, 192f, 0f, 300f, false),
        new(5, 320f, 300f, 1606f, false),
    };

    private static int BuildTier(TreeLod group, LodTier tier, IReadOnlyList<TreeSpec> specs, Node parent)
    {
        var chunks = new Dictionary<(string Source, int X, int Z), List<TreeSpec>>();
        foreach (TreeSpec spec in specs)
        {
            TreeAsset specAsset = Resolve(spec.Species, spec.Variant);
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
            TreeAsset asset = Resolve(list[0].Species, list[0].Variant);
            Mesh lodMesh = tier.Level >= 0 && tier.Level < asset.LodMeshes.Length && asset.LodMeshes[tier.Level] != null
                ? asset.LodMeshes[tier.Level] : asset.FullMesh;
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
                VisibilityRangeBeginMargin = 0f,
                VisibilityRangeEnd = tier.End,
                VisibilityRangeEndMargin = 0f,
                VisibilityRangeFadeMode = GeometryInstance3D.VisibilityRangeFadeModeEnum.Disabled,
                ExtraCullMargin = 32f,
            };
            if (hasBounds) node.CustomAabb = localBounds.Grow(4f);
            parent.AddChild(node);
            nodes++;
        }
        return nodes;
    }

    public static int BuildLayered(TreeLod lod, IReadOnlyList<TreeSpec> specs, Node parent)
    {
        if (specs.Count == 0) return 0;
        EnsureLoaded();
        LodTier[] tiers = lod switch
        {
            TreeLod.Hero => HeroTiers,
            TreeLod.Street => StreetTiers,
            _ => FarTiers,
        };
        int nodes = 0;
        string log = "";
        foreach (LodTier tier in tiers)
        {
            int n = BuildTier(lod, tier, specs, parent);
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
        int impostors = 0;
        foreach (KeyValuePair<(TreeSpecies Species, int Variant), TreeAsset> kv in Assets)
        {
            TreeAsset a = kv.Value;
            if (a.Surfaces < 3) failures.Add($"{kv.Key}:surfaces={a.Surfaces}");
            if (a.Box.Size.Y < 0.8f || a.Triangles < 500_000) failures.Add($"{kv.Key}:notFullScanTris={a.Triangles}");
            if (a.LodMeshes.Length < 6 || a.LodMeshes[3] == null || a.LodMeshes[5] == null || a.LodTriangles[5] <= 0)
                failures.Add($"{kv.Key}:missingExplicitLods");
            int nearLeafTris = Math.Max(FoliageTriangles(a.LodMeshes[2]), FoliageTriangles(a.LodMeshes[3]));
            if (nearLeafTris < 50_000) failures.Add($"{kv.Key}:sparseNearFoliage={nearLeafTris}");
            if (!a.ImpostorReady || !HasImpostorSurface(a.LodMeshes[4]) || !HasImpostorSurface(a.LodMeshes[5]))
                failures.Add($"{kv.Key}:missingScanImpostor");
            else
                impostors++;
            tris += a.Triangles;
        }
        return $"CITY_TREE_PROBE assets={Assets.Count} fullScanTris={tris:N0} impostors={impostors} " +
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

    private static bool HasImpostorSurface(Mesh? mesh)
    {
        if (mesh == null) return false;
        for (int surface = 0; surface < mesh.GetSurfaceCount(); surface++)
        {
            string name = mesh.SurfaceGetMaterial(surface)?.ResourceName ?? string.Empty;
            if (name.Contains("impostor", StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }
}
