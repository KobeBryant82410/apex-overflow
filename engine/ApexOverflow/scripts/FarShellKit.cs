using Godot;
using System;
using System.Collections.Generic;

namespace ApexOverflowNative;

public sealed class FarShellStats
{
    public int Instances { get; internal set; }
    public int Chunks { get; internal set; }
    public long Triangles { get; internal set; }
    public int Themes { get; internal set; }
    public string Summary => $"instances={Instances} chunks={Chunks} tris={Triangles} themes={Themes}";
}

/// <summary>
/// 近/中景高模之外的连续远景骨架。每棵树/岩台只有几十个三角面，按 520 米世界格
/// 合成 MultiMesh；它不替代扫描资产，而是封住中景高模到 DEM 山系之间的空白带。
/// </summary>
public static class FarShellKit
{
    private sealed class Placement
    {
        public Vector3 Position;
        public float Yaw;
        public Vector3 Scale;
        public int Variant;
        public int CellX;
        public int CellZ;
        public TrackTheme Theme;
        public float Visibility;
    }

    public static FarShellStats Build(
        Node3D parent,
        TrackRoute route,
        TrackDef def,
        Func<float, ThemeStyle> styleAt,
        Func<Vector3, float> minRouteDist)
    {
        var stats = new FarShellStats();
        Mesh[] treeMeshes = BuildConiferMeshes();
        Mesh[] rockMeshes = BuildMesaMeshes();
        var placements = new List<Placement>();
        int zoneCount = route.ZoneThemes.Length;
        float block = def.IsEndless ? route.BlockLength : route.Length;
        for (int zone = 0; zone < zoneCount; zone++)
        {
            TrackTheme theme = route.ZoneThemes[zone];
            if (theme == TrackTheme.City) continue;
            float s0 = zone * block + 8f;
            float s1 = zone * block + block - 8f;
            int salt = def.Seed + zone * 977 + (int)theme * 71;
            if (theme == TrackTheme.Alpine || theme == TrackTheme.Redwood)
                PlaceTreeBelt(route, theme, s0, s1, salt, true, minRouteDist, placements);
            else
                PlaceMesaBelt(route, theme, s0, s1, salt, true, minRouteDist, placements);
            stats.Themes++;
        }
        if (!def.IsEndless && def.Theme == TrackTheme.Dune)
            PlaceBasinMesas(route, def.Seed ^ 0x5D17, minRouteDist, placements);
        Commit(parent, route, def, styleAt, placements, theme => theme == TrackTheme.Dune ? rockMeshes : treeMeshes, stats);
        GD.Print($"[FarShellKit] continuous far shell {stats.Summary}");
        return stats;
    }

    private static void PlaceTreeBelt(
        TrackRoute route, TrackTheme theme, float s0, float s1, int seed,
        bool clampToCorridor, Func<Vector3, float> minRouteDist, List<Placement> output)
    {
        var rng = new System.Random(seed);
        float span = Mathf.Max(1f, s1 - s0);
        float block = route.Def.IsEndless ? Mathf.Max(1f, route.BlockLength) : route.Length;
        float step = theme == TrackTheme.Redwood ? 15.5f : 12.5f;
        for (float baseS = s0; baseS < s1; baseS += step)
        for (int side = -1; side <= 1; side += 2)
        {
            if (rng.NextDouble() > 0.88) continue;
            float lat = 122f + Mathf.Pow((float)rng.NextDouble(), 0.78f) * 250f;
            if (clampToCorridor) lat = Mathf.Min(lat, 360f);
            float rawS = Mathf.Clamp(baseS + ((float)rng.NextDouble() - 0.5f) * step * 1.15f, s0, s1);
            Vector3 pos = SceneLayerPolicy.GroundPointForFarShell(route, rawS, side, lat);
            if (minRouteDist(pos) < route.HalfWidth + 102f) continue;
            // 红杉远景必须形成高于冷杉林的巨型树墙；只放大纵向会像细杆，
            // 因此同时扩大胸径，并在更宽的侧向带内错位排布。
            float scaleXZ = theme == TrackTheme.Redwood
                ? 1.70f + (float)rng.NextDouble() * 0.95f
                : 1.45f + (float)rng.NextDouble() * 1.20f;
            float heightScale = theme == TrackTheme.Redwood
                ? 1.55f + (float)rng.NextDouble() * 0.90f
                : 1.0f + (float)rng.NextDouble() * 1.05f;
            output.Add(new Placement
            {
                Position = pos + Vector3.Up * 0.35f,
                Yaw = (float)rng.NextDouble() * Mathf.Tau,
                Scale = new Vector3(scaleXZ, heightScale, scaleXZ),
                Variant = rng.Next(3),
                CellX = Mathf.FloorToInt(pos.X / SceneLayerPolicy.FarChunkCell),
                CellZ = Mathf.FloorToInt(pos.Z / SceneLayerPolicy.FarChunkCell),
                Theme = theme,
                Visibility = theme == TrackTheme.Redwood ? 1550f : 1850f,
            });
        }
    }

    private static void PlaceMesaBelt(
        TrackRoute route, TrackTheme theme, float s0, float s1, int seed,
        bool clampToCorridor, Func<Vector3, float> minRouteDist, List<Placement> output)
    {
        var rng = new System.Random(seed);
        float step = 40f;
        for (float baseS = s0; baseS < s1; baseS += step)
        for (int side = -1; side <= 1; side += 2)
        {
            if (rng.NextDouble() > 0.90) continue;
            // 赤漠远层由两排台地交错组成：内排从 340m 起就有足够宽度跨入 Far 带，
            // 外排延伸到 680m，避免地平线只在少数正向轴上出现孤立石柱。
            float baseLat = route.Def.IsEndless ? 176f : 340f;
            float lat = baseLat + (float)rng.NextDouble() * (route.Def.IsEndless ? 244f : 340f);
            if (clampToCorridor) lat = Mathf.Min(lat, route.Def.IsEndless ? 420f : 680f);
            float rawS = Mathf.Clamp(baseS + ((float)rng.NextDouble() - 0.5f) * step * 1.3f, s0, s1);
            Vector3 pos = SceneLayerPolicy.GroundPointForFarShell(route, rawS, side, lat);
            if (minRouteDist(pos) < route.HalfWidth + 112f) continue;
            float width = 52f + (float)rng.NextDouble() * 86f;
            float height = 13f + (float)rng.NextDouble() * 34f;
            output.Add(new Placement
            {
                Position = pos + Vector3.Up * height * 0.5f,
                Yaw = (float)rng.NextDouble() * Mathf.Tau,
                Scale = new Vector3(width, height, width * (0.72f + (float)rng.NextDouble() * 0.34f)),
                Variant = rng.Next(4),
                CellX = Mathf.FloorToInt(pos.X / SceneLayerPolicy.FarChunkCell),
                CellZ = Mathf.FloorToInt(pos.Z / SceneLayerPolicy.FarChunkCell),
                Theme = theme,
                Visibility = 2100f,
            });
        }
    }

    /// <summary>
    /// 单条峡谷路线会在回头弯附近屏蔽掉同一条走廊的远景台地。再铺一层从路线包围盒
    /// 推导的宽间距台地盆地，让任何出弯方向都有连续的红岩地平线，而非只在正前方几轴补洞。
    /// </summary>
    private static void PlaceBasinMesas(
        TrackRoute route, int seed, Func<Vector3, float> minRouteDist, List<Placement> output)
    {
        if (route.Samples.Length == 0) return;
        float minX = float.MaxValue, maxX = float.MinValue;
        float minZ = float.MaxValue, maxZ = float.MinValue;
        foreach (RouteSample sample in route.Samples)
        {
            minX = Mathf.Min(minX, sample.Pos.X);
            maxX = Mathf.Max(maxX, sample.Pos.X);
            minZ = Mathf.Min(minZ, sample.Pos.Z);
            maxZ = Mathf.Max(maxZ, sample.Pos.Z);
        }
        var rng = new System.Random(seed);
        const float spacing = 390f;
        const float margin = 420f;
        float cell = SceneLayerPolicy.FarChunkCell;
        int serial = 0;
        for (float x = minX - margin; x <= maxX + margin; x += spacing)
        for (float z = minZ - margin; z <= maxZ + margin; z += spacing)
        {
            serial++;
            float px = x + ((float)rng.NextDouble() - 0.5f) * spacing * 0.62f;
            float pz = z + ((float)rng.NextDouble() - 0.5f) * spacing * 0.62f;
            Vector3 pos = new(px, -7.5f, pz);
            if (minRouteDist(pos) < route.HalfWidth + 128f) continue;
            if (rng.NextDouble() > 0.88) continue;
            float width = 54f + (float)rng.NextDouble() * 86f;
            float depth = width * (0.72f + (float)rng.NextDouble() * 0.38f);
            float height = 15f + (float)rng.NextDouble() * 38f;
            output.Add(new Placement
            {
                Position = pos + Vector3.Up * height * 0.5f,
                Yaw = (float)rng.NextDouble() * Mathf.Tau,
                Scale = new Vector3(width, height, depth),
                Variant = (serial + Mathf.Abs(seed)) % 4,
                CellX = Mathf.FloorToInt(px / cell),
                CellZ = Mathf.FloorToInt(pz / cell),
                Theme = TrackTheme.Dune,
                Visibility = 2200f,
            });
        }
    }

    private static void Commit(
        Node3D parent, TrackRoute route, TrackDef def, Func<float, ThemeStyle> styleAt,
        List<Placement> placements, Func<TrackTheme, Mesh[]> meshesFor, FarShellStats stats)
    {
        var buckets = new Dictionary<(TrackTheme, int), List<Placement>>();
        foreach (Placement p in placements)
        {
            var key = (p.Theme, p.Variant);
            if (!buckets.TryGetValue(key, out List<Placement>? list))
                buckets[key] = list = new List<Placement>();
            list.Add(p);
        }
        int serial = 0;
        foreach (var kv in buckets)
        {
            Mesh[] meshes = meshesFor(kv.Key.Item1);
            Mesh mesh = meshes[Mathf.Abs(kv.Key.Item2) % meshes.Length];
            var chunks = new Dictionary<(int, int), List<Placement>>();
            foreach (Placement p in kv.Value)
            {
                var cell = (p.CellX, p.CellZ);
                if (!chunks.TryGetValue(cell, out List<Placement>? list))
                    chunks[cell] = list = new List<Placement>();
                list.Add(p);
            }
            foreach (var chunk in chunks)
            {
                List<Placement> list = chunk.Value;
                Vector3 center = Vector3.Zero;
                foreach (Placement p in list) center += p.Position;
                center /= list.Count;
                var mm = new MultiMesh
                {
                    TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                    UseColors = false,
                    Mesh = mesh,
                    InstanceCount = list.Count,
                };
                Aabb worldBounds = default;
                for (int i = 0; i < list.Count; i++)
                {
                    Placement p = list[i];
                    Basis basis = new Basis(Vector3.Up, p.Yaw).Scaled(p.Scale);
                    mm.SetInstanceTransform(i, new Transform3D(basis, p.Position - center));
                    Aabb instanceBounds = new Transform3D(basis, p.Position) * mesh.GetAabb();
                    worldBounds = i == 0 ? instanceBounds : worldBounds.Merge(instanceBounds);
                }
                var node = new Node3D
                {
                    Name = $"FarShell_{kv.Key.Item1}_{serial++}",
                    Position = center,
                };
                var inst = new MultiMeshInstance3D
                {
                    Name = "Instances",
                    Multimesh = mm,
                    MaterialOverride = MeshBatch.VertexColorMaterial(
                        kv.Key.Item1 == TrackTheme.Dune ? 0.94f : 0.88f, 0f, true),
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                    VisibilityRangeEnd = list[0].Visibility,
                    VisibilityRangeEndMargin = 160f,
                    VisibilityRangeFadeMode = GeometryInstance3D.VisibilityRangeFadeModeEnum.Self,
                    ExtraCullMargin = 90f,
                };
                inst.SetMeta("apex_world_aabb", worldBounds);
                node.AddChild(inst);
                node.SetMeta("apex_stream_chunk", true);
                node.SetMeta("apex_stream_center", center);
                node.SetMeta("apex_layer", "far");
                node.SetMeta("apex_preload_ahead", list[0].Visibility + SceneLayerPolicy.PrewarmMargin);
                node.SetMeta("apex_retain_behind", 460f);
                node.SetMeta("apex_preload_radius", Mathf.Max(820f, list[0].Visibility + 160f));
                if (kv.Key.Item1 == TrackTheme.Dune) node.SetMeta("apex_rock_shell", true);
                parent.AddChild(node);
                stats.Instances += list.Count;
                stats.Chunks++;
                stats.Triangles += (long)CountTriangles(mesh) * list.Count;
            }
        }
    }

    private static Mesh[] BuildConiferMeshes()
    {
        Mesh[] meshes = new Mesh[3];
        Color[] needles =
        {
            new("#233f38"), new("#2e4d38"), new("#344637"),
        };
        for (int v = 0; v < meshes.Length; v++)
        {
            var batch = new MeshBatch();
            batch.Cylinder(Vector3.Zero, 0.32f, 0.20f, 8.5f, 6, new Color("#4d392d"), v * 0.7f, false);
            batch.Cone(Vector3.Up * 5.5f, 4.3f + v * 0.25f, 11.5f, 8, needles[v], v * 0.45f);
            batch.Cone(Vector3.Up * 10.8f, 3.65f + v * 0.22f, 10.5f, 8, needles[v].Lightened(0.06f), v * 0.61f);
            batch.Cone(Vector3.Up * 16.3f, 2.75f + v * 0.15f, 9.2f, 8, needles[v].Lightened(0.10f), v * 0.83f);
            meshes[v] = batch.BuildMesh($"FarConifer_{v}");
        }
        return meshes;
    }

    private static Mesh[] BuildMesaMeshes()
    {
        Mesh[] meshes = new Mesh[4];
        for (int v = 0; v < meshes.Length; v++)
        {
            var batch = new MeshBatch();
            batch.Rock(Vector3.Zero, Vector3.One, 1931 + v * 137, new Color("#a55f42"), 9 + v % 2, 4 + v % 2);
            meshes[v] = batch.BuildMesh($"FarMesa_{v}");
        }
        return meshes;
    }

    private static int CountTriangles(Mesh mesh)
    {
        int total = 0;
        for (int surface = 0; surface < mesh.GetSurfaceCount(); surface++)
        {
            var arrays = mesh.SurfaceGetArrays(surface);
            Variant idx = arrays[(int)Mesh.ArrayType.Index];
            Variant verts = arrays[(int)Mesh.ArrayType.Vertex];
            total += idx.VariantType != Variant.Type.Nil
                ? idx.AsInt32Array().Length / 3
                : verts.AsVector3Array().Length / 3;
        }
        return total;
    }
}
