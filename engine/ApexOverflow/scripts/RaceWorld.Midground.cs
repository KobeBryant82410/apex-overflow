using Godot;
using System;
using System.Collections.Generic;

namespace ApexOverflowNative;

public sealed partial class RaceWorld
{
    public int MidgroundInstances { get; private set; }
    public long MidgroundTriangles { get; private set; }
    public int MidgroundChunks { get; private set; }
    public string MidgroundSummary { get; private set; } = "none";

    private sealed class MidMeshPart
    {
        public Mesh Mesh = null!;
        public Material? Override;
        public Transform3D Local;
        public int Triangles;
    }

    private sealed class MidVariant
    {
        public readonly List<MidMeshPart> Parts = new();
        public Aabb Bounds;
        public bool HasBounds;
        public int Triangles;
    }

    private sealed class MidAsset
    {
        public string Path = "";
        public Vector3 TargetSize;
        public bool FixedHeight;
        public bool CastShadow;
        public float Visibility;
        public readonly List<MidVariant> Variants = new();
        public int TemplateTriangles;
    }

    private sealed class MidPlacement
    {
        public Vector3 Position;
        public float Yaw;
        public float Scale;
        public int CellX;
        public int CellZ;
    }

    private readonly Dictionary<string, MidAsset?> _midAssetCache = new();
    private readonly Dictionary<string, List<MidPlacement>> _midPlacements = new();
    private readonly Dictionary<string, MidAsset> _midPlacementAssets = new();
    private readonly Dictionary<string, int> _midThemeCounts = new();
    private int _midBuildSerial;

    private void BuildMidground()
    {
        _midAssetCache.Clear();
        _midPlacements.Clear();
        _midPlacementAssets.Clear();
        _midThemeCounts.Clear();
        _midBuildSerial = 0;

        var root = new Node3D { Name = "MidgroundHighPoly" };
        AddChild(root);
        if (System.Environment.GetEnvironmentVariable("APEX_NO_MIDGROUND") == "1")
        {
            MidgroundSummary = "disabled-by-qa";
            return;
        }
        MidgroundBuildStats stats = MidgroundKit.BuildAll(
            root, Route, Def, StyleAt, MinRouteDistXZ, TerrainRiseAt, _terrainMat, true);
        MidgroundInstances = stats.Instances;
        MidgroundTriangles = stats.Triangles;
        MidgroundChunks = stats.Chunks;
        foreach (var kv in stats.ThemeInstances) _midThemeCounts[kv.Key.ToString()] = kv.Value;
        MidgroundSummary = stats.Summary;
        GD.Print($"[RaceWorld] midground high-poly {MidgroundSummary}");
    }

    private void BuildFarShell()
    {
        if (Def.Theme != TrackTheme.City || Def.IsEndless)
        {
            FarShellStats stats = FarShellKit.Build(this, Route, Def, StyleAt, MinRouteDistXZ);
            GD.Print($"[RaceWorld] far shell closed {stats.Summary}");
        }
        if (Def.IsEndless && Array.Exists(Route.ZoneThemes, theme => theme == TrackTheme.City))
        {
            CityShellStats city = CityShellKit.Build(this, Route, Def, MinRouteDistXZ);
            GD.Print($"[RaceWorld] cloud bay shell closed {city.Summary}");
        }
    }

    private void BuildMidgroundTheme(Node3D root, TrackTheme theme, float s0, float s1, int zone)
    {
        if (s1 - s0 < 80f) return;
        int before = MidgroundInstances;
        switch (theme)
        {
            case TrackTheme.Alpine:
                BuildAlpineMidground(s0, s1, zone);
                break;
            case TrackTheme.Redwood:
                BuildRedwoodMidground(s0, s1, zone);
                break;
            case TrackTheme.Dune:
                BuildDuneMidground(s0, s1, zone);
                break;
            case TrackTheme.City:
                // 都会中景由高模塔楼体量填充，这里只补街道尺度的高模花箱/灯柱中带。
                break;
        }
        CommitMidgroundTheme(root, theme, s0, s1, zone, MidgroundInstances - before);
    }

    private void BuildAlpineMidground(float s0, float s1, int zone)
    {
        // 完整扫描网格，不抽稀顶点：每棵冷杉/松树保持 13–51 万三角面，仅共享 Mesh 做分批实例化。
        // 分布向路侧 15–65m 偏置，让中景真正形成连续林墙；远层不投影以守住帧率。
        MidLayer(s0, s1, zone + 11, "res://assets/nature/plants/grass_medium_01/grass_medium_01_1k.gltf",
            new Vector3(1.8f, 0.85f, 1.8f), false, 10.5f, 42f, 10.5f, 0.82f, 360f, false, 1.0f, 1.45f, 1.55f);
        MidLayer(s0, s1, zone + 12, "res://assets/nature/plants/shrub_04/shrub_04_2k.gltf",
            new Vector3(3.3f, 2.1f, 3.3f), false, 12f, 48f, 12f, 0.82f, 460f, false, 0.84f, 1.36f, 1.58f);
        MidLayer(s0, s1, zone + 13, "res://assets/nature/plants/shrub_02/shrub_02_2k.gltf",
            new Vector3(2.8f, 1.8f, 2.8f), false, 12f, 52f, 15f, 0.80f, 480f, false, 0.84f, 1.34f, 1.55f);
        MidLayer(s0, s1, zone + 14, "res://assets/nature/plants/pine_sapling_small/pine_sapling_small_1k.gltf",
            new Vector3(9f, 18f, 9f), true, 14f, 62f, 9.5f, 0.90f, 760f, false, 0.84f, 1.26f, 1.55f);
        MidLayer(s0, s1, zone + 15, "res://assets/nature/plants/fir_sapling/fir_sapling_1k.gltf",
            new Vector3(10f, 23f, 10f), true, 15f, 70f, 11f, 0.88f, 780f, false, 0.84f, 1.24f, 1.50f);
        MidLayer(s0, s1, zone + 16, "res://assets/nature/plants/fir_sapling_medium/fir_sapling_medium_1k.gltf",
            new Vector3(15f, 31f, 15f), true, 18f, 80f, 23f, 0.84f, 820f, false, 0.86f, 1.20f, 1.45f);
        MidLayer(s0, s1, zone + 17, "res://assets/nature/rocks/rock_face_02/rock_face_02_2k.gltf",
            new Vector3(7f, 4.6f, 7f), true, 22f, 84f, 38f, 0.62f, 620f, false, 0.82f, 1.35f, 1.5f);
        MidLayerOnPlane(s0, s1, zone + 18, "res://assets/nature/plants/pine_sapling_small/pine_sapling_small_1k.gltf",
            new Vector3(10f, 22f, 10f), true, 94f, 188f, 18f, 0.86f, 900f, false, 0.84f, 1.3f, 1.15f);
        MidLayerOnPlane(s0, s1, zone + 19, "res://assets/nature/plants/fir_sapling_medium/fir_sapling_medium_1k.gltf",
            new Vector3(16f, 34f, 16f), true, 95f, 190f, 25f, 0.82f, 920f, false, 0.86f, 1.24f, 1.15f);
    }

    private void BuildRedwoodMidground(float s0, float s1, int zone)
    {
        MidLayer(s0, s1, zone + 31, "res://assets/nature/plants/fern_02/fern_02_2k.gltf",
            new Vector3(2.6f, 1.3f, 2.6f), false, 10.5f, 48f, 6.2f, 0.82f, 360f, false, 0.85f, 1.38f, 1.55f);
        MidLayer(s0, s1, zone + 32, "res://assets/nature/plants/grass_medium_01/grass_medium_01_1k.gltf",
            new Vector3(1.9f, 0.88f, 1.9f), false, 11f, 52f, 10f, 0.82f, 380f, false, 0.88f, 1.42f, 1.5f);
        MidLayer(s0, s1, zone + 33, "res://assets/nature/plants/shrub_02/shrub_02_2k.gltf",
            new Vector3(3.2f, 2.0f, 3.2f), false, 12f, 58f, 13f, 0.82f, 480f, false, 0.84f, 1.34f, 1.5f);
        MidLayer(s0, s1, zone + 34, "res://assets/nature/plants/nettle_plant/nettle_plant_2k.gltf",
            new Vector3(2.1f, 1.4f, 2.1f), false, 12f, 58f, 18f, 0.74f, 440f, false, 0.84f, 1.3f, 1.5f);
        MidLayer(s0, s1, zone + 35, "res://assets/nature/plants/flower_ursinia/flower_ursinia_2k.gltf",
            new Vector3(0.95f, 0.66f, 0.95f), false, 11f, 48f, 17f, 0.72f, 340f, false, 0.82f, 1.36f, 1.55f);
        MidLayer(s0, s1, zone + 36, "res://assets/nature/plants/fir_sapling/fir_sapling_1k.gltf",
            new Vector3(10f, 19f, 10f), true, 14f, 72f, 9.5f, 0.90f, 780f, false, 0.84f, 1.30f, 1.55f);
        MidLayer(s0, s1, zone + 37, "res://assets/nature/plants/island_tree_02/island_tree_02_1k.gltf",
            new Vector3(18f, 21f, 18f), true, 16f, 80f, 14f, 0.88f, 820f, false, 0.86f, 1.22f, 1.5f);
        MidLayer(s0, s1, zone + 38, "res://assets/nature/plants/fir_sapling_medium/fir_sapling_medium_1k.gltf",
            new Vector3(18f, 32f, 18f), true, 20f, 86f, 19f, 0.86f, 850f, false, 0.86f, 1.22f, 1.45f);
        MidLayer(s0, s1, zone + 39, "res://assets/nature/rocks/rock_face_02/rock_face_02_2k.gltf",
            new Vector3(7.5f, 5.2f, 7.5f), true, 16f, 68f, 34f, 0.66f, 620f, false, 0.8f, 1.35f, 1.5f);
        MidLayerOnPlane(s0, s1, zone + 41, "res://assets/nature/plants/fir_sapling_medium/fir_sapling_medium_1k.gltf",
            new Vector3(18f, 36f, 18f), true, 94f, 190f, 22f, 0.82f, 920f, false, 0.84f, 1.28f, 1.15f);
        MidLayerOnPlane(s0, s1, zone + 42, "res://assets/nature/plants/pine_sapling_small/pine_sapling_small_1k.gltf",
            new Vector3(11f, 24f, 11f), true, 94f, 190f, 18f, 0.84f, 900f, false, 0.84f, 1.30f, 1.15f);
    }

    private void BuildDuneMidground(float s0, float s1, int zone)
    {
        MidLayer(s0, s1, zone + 61, "res://assets/nature/plants/shrub_03/shrub_03_1k.gltf",
            new Vector3(2.5f, 1.35f, 2.5f), false, 10.5f, 50f, 6.8f, 0.82f, 360f, false, 0.82f, 1.36f, 1.55f);
        MidLayer(s0, s1, zone + 62, "res://assets/nature/plants/wild_rooibos_bush/wild_rooibos_bush_2k.gltf",
            new Vector3(3f, 1.75f, 3f), false, 11.5f, 54f, 10.5f, 0.82f, 460f, false, 0.82f, 1.34f, 1.55f);
        MidLayer(s0, s1, zone + 63, "res://assets/nature/plants/cheiridopsis_succulent/cheiridopsis_succulent_2k.gltf",
            new Vector3(2.3f, 1.7f, 2.3f), false, 12f, 46f, 12f, 0.78f, 440f, false, 0.8f, 1.34f, 1.55f);
        MidLayer(s0, s1, zone + 64, "res://assets/nature/plants/quiver_tree_02/quiver_tree_02_2k.gltf",
            new Vector3(7.5f, 10f, 7.5f), true, 14f, 72f, 12.5f, 0.86f, 760f, false, 0.82f, 1.3f, 1.5f);
        MidLayer(s0, s1, zone + 65, "res://assets/nature/plants/quiver_tree_01/quiver_tree_01_2k.gltf",
            new Vector3(7.5f, 10.5f, 7.5f), true, 15f, 78f, 14.5f, 0.86f, 780f, false, 0.84f, 1.26f, 1.5f);
        MidLayer(s0, s1, zone + 66, "res://assets/nature/rocks/rock_face_02/rock_face_02_2k.gltf",
            new Vector3(8.5f, 6.2f, 8.5f), true, 12f, 82f, 17f, 0.82f, 760f, false, 0.82f, 1.42f, 1.5f);
        MidLayer(s0, s1, zone + 67, "res://assets/nature/rocks/namaqualand_cliff_01/namaqualand_cliff_01_2k.gltf",
            new Vector3(16f, 10.5f, 16f), true, 18f, 90f, 24f, 0.80f, 840f, false, 0.82f, 1.36f, 1.45f);
    }

    private void MidLayer(float s0, float s1, int seedSalt, string resPath, Vector3 targetSize, bool fixedHeight,
        float latMin, float latMax, float spacing, float density, float visibility, bool shadow,
        float scaleMin, float scaleMax, float lateralPower = 1.55f)
    {
        float flat = Def.Theme == TrackTheme.City || Def.IsEndless ? 1f : 0f;
        PlaceMidLayer(s0, s1, seedSalt, resPath, targetSize, fixedHeight, latMin, latMax, spacing, density,
            visibility, shadow, scaleMin, scaleMax, lateralPower, useGroundPlane: false, flat > 0f);
    }

    private void MidLayerOnPlane(float s0, float s1, int seedSalt, string resPath, Vector3 targetSize, bool fixedHeight,
        float latMin, float latMax, float spacing, float density, float visibility, bool shadow,
        float scaleMin, float scaleMax, float lateralPower = 1.15f)
    {
        PlaceMidLayer(s0, s1, seedSalt, resPath, targetSize, fixedHeight, latMin, latMax, spacing, density,
            visibility, shadow, scaleMin, scaleMax, lateralPower, useGroundPlane: true, flat: true);
    }

    private void PlaceMidLayer(float s0, float s1, int seedSalt, string resPath, Vector3 targetSize, bool fixedHeight,
        float latMin, float latMax, float spacing, float density, float visibility, bool shadow,
        float scaleMin, float scaleMax, float lateralPower, bool useGroundPlane, bool flat)
    {
        if (spacing <= 0.1f || s1 - s0 < 10f) return;
        if (Def.IsEndless && useGroundPlane) return;
        // 无尽模式行距仅约 90m：把中景限制在本路段走廊内，避免树/岩体压在相邻回头路上。
        if (Def.IsEndless) latMax = Mathf.Min(latMax, 44f);
        if (latMax < latMin) return;
        var asset = EnsureMidAsset(resPath, targetSize, fixedHeight, shadow, visibility);
        if (asset == null || asset.Variants.Count == 0) return;

        var rng = new System.Random(Def.Seed + seedSalt * 131 + resPath.Length * 17);
        string keyBase = $"{_midBuildSerial++:x4}:{asset.Path}";
        _midPlacementAssets[keyBase] = asset;
        var list = new List<MidPlacement>();
        _midPlacements[keyBase] = list;

        float sidePhase = (float)rng.NextDouble() * Tau;
        for (int side = -1; side <= 1; side += 2)
        {
            float s = s0 + spacing * (0.2f + 0.6f * (float)rng.NextDouble());
            while (s < s1)
            {
                // 低频林带聚散，避免等高栅栏式排布；整体仍保持连续覆盖。
                float grove = 0.5f + 0.5f * Mathf.Sin(s * 0.0105f + sidePhase + side * 1.7f);
                float patch = 0.5f + 0.5f * Mathf.Sin(s * 0.027f + side * 0.8f + 2.1f);
                float accept = Mathf.Clamp(density * (0.72f + 0.42f * grove + 0.16f * patch), 0.28f, 1f);
                if (rng.NextDouble() <= accept)
                {
                    float lateralBand = Mathf.Pow((float)rng.NextDouble(), lateralPower);
                    float latDist = Mathf.Lerp(latMin, latMax, lateralBand);
                    float jitterS = s + ((float)rng.NextDouble() - 0.5f) * spacing * 0.72f;
                    jitterS = Mathf.Clamp(jitterS, s0, s1);
                    if (TryMidPlacement(jitterS, side, latDist, useGroundPlane, flat, rng, asset,
                            scaleMin, scaleMax, out var placement))
                        list.Add(placement);
                }
                s += spacing * (0.78f + 0.44f * (float)rng.NextDouble());
            }
        }
    }

    private bool TryMidPlacement(float s, int side, float latDist, bool useGroundPlane, bool flat,
        System.Random rng, MidAsset asset, float scaleMin, float scaleMax, out MidPlacement placement)
    {
        placement = null!;
        s = Route.WrapS(s);
        int idx = Mathf.Clamp(Mathf.RoundToInt(s / Route.Ds), 0, Route.Samples.Length - 1);
        var smp = Route.Samples[idx];
        Vector3 pos = smp.Pos + smp.Right * side * (Route.HalfWidth + latDist);
        // 距离其他路段足够远，避免高模树/岩体侵入相邻回头弯或对向车道。
        float minRoadClearance = Route.HalfWidth + Mathf.Min(9f, Mathf.Max(5.5f, latDist * 0.36f));
        if (MinRouteDistXZ(pos) < minRoadClearance) return false;

        // 起跑看台/广告牌/门架走廊只允许在更外侧补景，防止遮挡或穿插。
        if (!Def.IsEndless && s > 18f && s < 126f && latDist < 18f) return false;

        ThemeStyle st = StyleAt(s);
        float y;
        if (useGroundPlane)
        {
            y = -7.5f;
        }
        else
        {
            float rise = TerrainRiseAt(idx, pos, latDist, flat, st);
            y = pos.Y - 0.06f + rise;
        }
        float sink = Mathf.Min(0.55f, asset.TargetSize.Y * 0.055f);
        placement = new MidPlacement
        {
            Position = new Vector3(pos.X, y - sink, pos.Z),
            Yaw = Mathf.Atan2(smp.Tan.X, smp.Tan.Z) + (float)rng.NextDouble() * Tau,
            Scale = Mathf.Lerp(scaleMin, scaleMax, (float)rng.NextDouble()),
            CellX = Mathf.FloorToInt(pos.X / 360f),
            CellZ = Mathf.FloorToInt(pos.Z / 360f),
        };
        return true;
    }

    private MidAsset? EnsureMidAsset(string resPath, Vector3 targetSize, bool fixedHeight, bool shadow, float visibility)
    {
        string cacheKey = $"{resPath}|{targetSize.X:0.##}x{targetSize.Y:0.##}x{targetSize.Z:0.##}|{(fixedHeight ? 1 : 0)}";
        if (_midAssetCache.TryGetValue(cacheKey, out var cached)) return cached;
        var instance = RuntimeAssets.Instantiate(resPath);
        if (instance == null)
        {
            _midAssetCache[cacheKey] = null;
            return null;
        }

        var variants = new List<Node3D>();
        foreach (Node child in instance.GetChildren())
        {
            if (child is Node3D n3 && ContainsMesh(n3)) variants.Add(n3);
        }
        if (variants.Count == 0 && ContainsMesh(instance)) variants.Add(instance);

        var asset = new MidAsset
        {
            Path = resPath,
            TargetSize = targetSize,
            FixedHeight = fixedHeight,
            CastShadow = shadow,
            Visibility = visibility,
            TemplateTriangles = RuntimeAssets.CountTriangles(instance),
        };
        foreach (var v in variants)
        {
            var variant = new MidVariant();
            CollectMidParts(v, new Transform3D(Basis.Identity, Vector3.Zero), variant.Parts);
            if (variant.Parts.Count == 0) continue;
            Aabb? acc = null;
            int tris = 0;
            foreach (var part in variant.Parts)
            {
                Aabb box = part.Local * part.Mesh.GetAabb();
                acc = acc.HasValue ? acc.Value.Merge(box) : box;
                tris += part.Triangles;
            }
            if (!acc.HasValue || acc.Value.Size.LengthSquared() < 1e-7f) continue;
            variant.Bounds = acc.Value;
            variant.HasBounds = true;
            variant.Triangles = tris;
            asset.Variants.Add(variant);
        }
        instance.Free();
        _midAssetCache[cacheKey] = asset;
        return asset;
    }

    private static bool ContainsMesh(Node node)
    {
        if (node is MeshInstance3D { Mesh: not null }) return true;
        foreach (Node child in node.GetChildren())
            if (ContainsMesh(child)) return true;
        return false;
    }

    private static void CollectMidParts(Node node, Transform3D parent, List<MidMeshPart> parts)
    {
        Transform3D local = node is Node3D n3 ? parent * n3.Transform : parent;
        if (node is MeshInstance3D { Mesh: not null } mi)
        {
            Material? mat = mi.MaterialOverride;
            if (mat == null && mi.Mesh.GetSurfaceCount() == 1)
            {
                mat = mi.GetActiveMaterial(0);
                if (mat == mi.Mesh.SurfaceGetMaterial(0)) mat = null;
            }
            parts.Add(new MidMeshPart
            {
                Mesh = mi.Mesh,
                Override = mat,
                Local = local,
                Triangles = CountMeshTriangles(mi.Mesh),
            });
        }
        foreach (Node child in node.GetChildren())
            CollectMidParts(child, local, parts);
    }

    private static int CountMeshTriangles(Mesh mesh)
    {
        int total = 0;
        for (int s = 0; s < mesh.GetSurfaceCount(); s++)
        {
            var arrays = mesh.SurfaceGetArrays(s);
            var idx = arrays[(int)Mesh.ArrayType.Index];
            var verts = arrays[(int)Mesh.ArrayType.Vertex];
            if (idx.VariantType != Variant.Type.Nil) total += idx.AsInt32Array().Length / 3;
            else if (verts.VariantType != Variant.Type.Nil) total += verts.AsVector3Array().Length / 3;
        }
        return total;
    }

    private void CommitMidgroundTheme(Node3D root, TrackTheme theme, float s0, float s1, int zone, int layerCount)
    {
        int themeInstances = 0;
        long themeTriangles = 0;
        int themeChunks = 0;

        // 以世界空间 240m 网格分块，使每个 MultiMesh 的 AABB/可见距离围绕实际路段而不是全图。
        var buckets = new Dictionary<string, List<MidPlacement>>();
        var bucketAssets = new Dictionary<string, MidAsset>();
        foreach (var kv in _midPlacements)
        {
            var asset = _midPlacementAssets[kv.Key];
            string assetId = kv.Key;
            foreach (var p in kv.Value)
            {
                if (p.Position.X < -1e8f) continue;
                string bucketKey = $"{assetId}|{p.CellX}|{p.CellZ}|{theme}";
                if (!buckets.TryGetValue(bucketKey, out var bucket))
                {
                    bucket = new List<MidPlacement>();
                    buckets[bucketKey] = bucket;
                    bucketAssets[bucketKey] = asset;
                }
                bucket.Add(p);
            }
        }
        _midPlacements.Clear();
        _midPlacementAssets.Clear();

        var rng = new System.Random(Def.Seed + 8800 + zone * 47 + (int)theme * 13);
        foreach (var kv in buckets)
        {
            var placements = kv.Value;
            var asset = bucketAssets[kv.Key];
            if (placements.Count == 0) continue;
            Vector3 center = Vector3.Zero;
            foreach (var p in placements) center += p.Position;
            center /= placements.Count;
            var node = new Node3D
            {
                Name = $"Mid_{theme}_{asset.Path.GetHashCode():x8}_{kv.Key.GetHashCode():x8}",
                Position = center,
            };
            float appliedVisibility = SceneLayerPolicy.MidgroundVisibility(asset.Visibility);
            node.SetMeta("apex_stream_chunk", true);
            node.SetMeta("apex_stream_center", center);
            node.SetMeta("apex_layer", "mid");
            node.SetMeta("apex_preload_ahead", Mathf.Max(SceneLayerPolicy.PreloadAhead, appliedVisibility + SceneLayerPolicy.PrewarmMargin));
            node.SetMeta("apex_retain_behind", SceneLayerPolicy.RetainBehind);
            node.SetMeta("apex_preload_radius", Mathf.Max(SceneLayerPolicy.SpatialKeepRadius, appliedVisibility + 120f));
            root.AddChild(node);
            themeChunks++;

            // 按实例分组给不同植物变体，避免整片林带出现同一棵拷贝树。
            int variantCount = asset.Variants.Count;
            var variantBuckets = new List<MidPlacement>[variantCount];
            for (int i = 0; i < variantCount; i++) variantBuckets[i] = new List<MidPlacement>();
            for (int i = 0; i < placements.Count; i++)
                variantBuckets[(i + rng.Next(variantCount)) % variantCount].Add(placements[i]);

            for (int vi = 0; vi < variantCount; vi++)
            {
                var variant = asset.Variants[vi];
                var vp = variantBuckets[vi];
                if (vp.Count == 0) continue;
                var bounds = variant.Bounds;
                float uniform = asset.FixedHeight
                    ? asset.TargetSize.Y / Mathf.Max(0.001f, bounds.Size.Y)
                    : Mathf.Min(asset.TargetSize.X / Mathf.Max(0.001f, bounds.Size.X),
                        Mathf.Min(asset.TargetSize.Y / Mathf.Max(0.001f, bounds.Size.Y),
                            asset.TargetSize.Z / Mathf.Max(0.001f, bounds.Size.Z)));
                Vector3 bc = bounds.Position + bounds.Size * 0.5f;
                var fit = new Transform3D(
                    Basis.Identity.Scaled(Vector3.One * uniform),
                    new Vector3(-bc.X * uniform, -bounds.Position.Y * uniform, -bc.Z * uniform));

                foreach (var part in variant.Parts)
                {
                    var mm = new MultiMesh
                    {
                        TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                        UseColors = false,
                        Mesh = part.Mesh,
                        InstanceCount = vp.Count,
                    };
                    Aabb worldBounds = default;
                    for (int i = 0; i < vp.Count; i++)
                    {
                        var p = vp[i];
                        var worldBasis = new Basis(Vector3.Up, p.Yaw).Scaled(Vector3.One * p.Scale);
                        var world = new Transform3D(worldBasis, p.Position) * fit * part.Local;
                        // MultiMeshInstance 节点位于块中心，使用其局部坐标可使可见范围与视锥裁剪围绕本段生效。
                        mm.SetInstanceTransform(i, new Transform3D(world.Basis, world.Origin - center));
                        Aabb instanceBounds = world * part.Mesh.GetAabb();
                        worldBounds = i == 0 ? instanceBounds : worldBounds.Merge(instanceBounds);
                    }
                    var partNode = new MultiMeshInstance3D
                    {
                        Name = $"v{vi}_{part.Triangles}",
                        Multimesh = mm,
                        MaterialOverride = part.Override,
                        CastShadow = asset.CastShadow ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off,
                        VisibilityRangeEnd = appliedVisibility,
                        VisibilityRangeEndMargin = SceneLayerPolicy.MidgroundFade(appliedVisibility),
                        VisibilityRangeFadeMode = GeometryInstance3D.VisibilityRangeFadeModeEnum.Self,
                        ExtraCullMargin = 64f,
                    };
                    partNode.SetMeta("apex_world_aabb", worldBounds);
                    node.AddChild(partNode);
                    long tris = (long)part.Triangles * vp.Count;
                    themeTriangles += tris;
                    themeInstances += vp.Count;
                }
            }
        }

        MidgroundInstances += themeInstances;
        MidgroundTriangles += themeTriangles;
        MidgroundChunks += themeChunks;
        string key = theme.ToString();
        _midThemeCounts[key] = _midThemeCounts.TryGetValue(key, out var old) ? old + themeInstances : themeInstances;
    }

    // 供自检/验收读取中景层确实使用完整高模网格（每实例三角面不得低于 2 万）。
    public string MidgroundQualitySummary()
    {
        int minTris = int.MaxValue;
        foreach (var asset in _midAssetCache.Values)
        {
            if (asset == null) continue;
            foreach (var v in asset.Variants) minTris = Mathf.Min(minTris, v.Triangles);
        }
        return $"minVariantTris={(minTris == int.MaxValue ? 0 : minTris)} instances={MidgroundInstances:N0} " +
               $"tris={MidgroundTriangles:N0} chunks={MidgroundChunks}";
    }
}
