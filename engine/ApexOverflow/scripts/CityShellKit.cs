using Godot;
using System;
using System.Collections.Generic;

namespace ApexOverflowNative;

public sealed class CityShellStats
{
    public int Instances { get; internal set; }
    public int Chunks { get; internal set; }
    public long Triangles { get; internal set; }
    public string Summary => $"instances={Instances} chunks={Chunks} tris={Triangles}";
}

/// <summary>
/// 写实云湾的轻量天际线壳体。近层街屋、中层社区塔楼、远层天际线按 340 米空间格合成
/// MultiMesh，封住高模城市组件之间的空洞；只使用低面数闭合楼体，不替代近景扫描资材。
/// </summary>
public static class CityShellKit
{
    private sealed class Placement
    {
        public Vector3 Position;
        public float Yaw;
        public Vector3 Scale;
        public int Variant;
        public int Tier;
        public int CellX;
        public int CellZ;
        public float Visibility;
    }

    private readonly record struct TierSpec(int Id, float Spacing, float LatMin, float LatMax, float MinHeight,
        float MaxHeight, float MinWidth, float MaxWidth, float Visibility);

    private static readonly TierSpec[] Tiers =
    {
        new(0, 34f, 22f, 58f, 10f, 34f, 10f, 21f, 430f),
        new(1, 48f, 66f, 184f, 22f, 86f, 15f, 31f, 980f),
        new(2, 78f, 214f, 510f, 46f, 148f, 23f, 45f, 2350f),
    };

    private static readonly Color[] Bodies =
    {
        new("#c9c4b8"), new("#aeb5bb"), new("#d7cdbd"), new("#8f9aa4"), new("#b8aa98"), new("#d2c6b3"),
    };

    public static CityShellStats Build(
        Node3D parent,
        TrackRoute route,
        TrackDef def,
        Func<Vector3, float> minRouteDist)
    {
        var stats = new CityShellStats();
        var placements = new List<Placement>();
        float zoneLength = route.BlockLength;
        for (int zone = 0; zone < route.ZoneThemes.Length; zone++)
        {
            if (route.ZoneThemes[zone] != TrackTheme.City) continue;
            for (int tier = 0; tier < Tiers.Length; tier++)
            {
                TierSpec spec = Tiers[tier];
                var rng = new Random(def.Seed + 7127 + zone * 733 + tier * 97);
                for (float s = zone * zoneLength + 20f; s < (zone + 1) * zoneLength - 20f; s += spec.Spacing)
                {
                    for (int side = -1; side <= 1; side += 2)
                    {
                        float jitter = ((float)rng.NextDouble() - 0.5f) * spec.Spacing * 0.64f;
                        float rawS = Mathf.Clamp(s + jitter, zone * zoneLength + 8f, (zone + 1) * zoneLength - 8f);
                        float lateral = Mathf.Lerp(spec.LatMin, spec.LatMax, (float)rng.NextDouble());
                        Vector3 pos = GroundPoint(route, rawS, side, lateral);
                        if (minRouteDist(pos) < route.HalfWidth + (tier == 0 ? 15f : 22f)) continue;
                        float width = Mathf.Lerp(spec.MinWidth, spec.MaxWidth, (float)rng.NextDouble());
                        float depth = width * (0.76f + (float)rng.NextDouble() * 0.52f);
                        float height = Mathf.Lerp(spec.MinHeight, spec.MaxHeight,
                            Mathf.Pow((float)rng.NextDouble(), tier == 2 ? 0.72f : 1.15f));
                        placements.Add(new Placement
                        {
                            Position = pos,
                            Yaw = (float)rng.NextDouble() * Mathf.Tau,
                            Scale = new Vector3(width, height, depth),
                            Variant = rng.Next(4),
                            Tier = tier,
                            CellX = Mathf.FloorToInt(pos.X / 340f),
                            CellZ = Mathf.FloorToInt(pos.Z / 340f),
                            Visibility = spec.Visibility,
                        });
                    }
                }
            }
        }

        var cells = new Dictionary<(int X, int Z), List<Placement>>();
        foreach (Placement p in placements)
        {
            var key = (p.CellX, p.CellZ);
            if (!cells.TryGetValue(key, out var list)) cells[key] = list = new List<Placement>();
            list.Add(p);
        }
        Mesh[] meshes = BuildMeshes();
        int serial = 0;
        foreach (var kv in cells)
        {
            List<Placement> list = kv.Value;
            Vector3 center = Vector3.Zero;
            float preload = 0f;
            float spatial = 0f;
            foreach (Placement p in list)
            {
                center += p.Position;
                preload = Mathf.Max(preload, p.Visibility + SceneLayerPolicy.PrewarmMargin);
                spatial = Mathf.Max(spatial, p.Visibility + 160f);
            }
            center /= list.Count;
            var chunk = new Node3D
            {
                Name = $"CloudBayShell_{serial++}",
                Position = center,
            };
            var buckets = new Dictionary<(int Tier, int Variant), List<Placement>>();
            foreach (Placement p in list)
            {
                var key = (p.Tier, p.Variant);
                if (!buckets.TryGetValue(key, out var bucket)) buckets[key] = bucket = new List<Placement>();
                bucket.Add(p);
            }
            foreach (var bucket in buckets)
            {
                List<Placement> items = bucket.Value;
                Mesh mesh = meshes[Mathf.Abs(bucket.Key.Variant) % meshes.Length];
                var mm = new MultiMesh
                {
                    TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                    UseColors = false,
                    Mesh = mesh,
                    InstanceCount = items.Count,
                };
                Aabb worldBounds = default;
                for (int i = 0; i < items.Count; i++)
                {
                    Placement p = items[i];
                    Basis basis = new Basis(Vector3.Up, p.Yaw).Scaled(p.Scale);
                    mm.SetInstanceTransform(i, new Transform3D(basis, p.Position - center));
                    Aabb instanceBounds = new Transform3D(basis, p.Position) * mesh.GetAabb();
                    worldBounds = i == 0 ? instanceBounds : worldBounds.Merge(instanceBounds);
                }
                var instance = new MultiMeshInstance3D
                {
                    Name = $"T{bucket.Key.Tier}_V{bucket.Key.Variant}",
                    Multimesh = mm,
                    MaterialOverride = MeshBatch.VertexColorMaterial(0.72f, 0.04f, true),
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                    VisibilityRangeEnd = items[0].Visibility,
                    VisibilityRangeEndMargin = Mathf.Clamp(items[0].Visibility * 0.18f, 42f, 240f),
                    VisibilityRangeFadeMode = GeometryInstance3D.VisibilityRangeFadeModeEnum.Self,
                    ExtraCullMargin = 80f,
                };
                instance.SetMeta("apex_world_aabb", worldBounds);
                chunk.AddChild(instance);
                stats.Instances += items.Count;
            }
            chunk.SetMeta("apex_stream_chunk", true);
            chunk.SetMeta("apex_stream_center", center);
            chunk.SetMeta("apex_layer", "city_shell");
            chunk.SetMeta("apex_preload_ahead", Mathf.Max(SceneLayerPolicy.PreloadAhead, preload));
            chunk.SetMeta("apex_retain_behind", SceneLayerPolicy.RetainBehind);
            chunk.SetMeta("apex_preload_radius", Mathf.Max(SceneLayerPolicy.SpatialKeepRadius, spatial));
            parent.AddChild(chunk);
            stats.Chunks++;
        }
        foreach (Mesh mesh in meshes) stats.Triangles += CountTriangles(mesh);
        stats.Triangles *= Math.Max(1, stats.Instances / Math.Max(1, meshes.Length));
        GD.Print($"[CityShellKit] cloud bay structural shell {stats.Summary}");
        return stats;
    }

    private static Vector3 GroundPoint(TrackRoute route, float rawS, int side, float lateral)
    {
        float s = route.WrapS(rawS);
        int index = Mathf.Clamp(Mathf.RoundToInt(s / route.Ds), 0, route.Samples.Length - 1);
        RouteSample sample = route.Samples[index];
        Vector3 point = sample.Pos + sample.Right * side * (route.HalfWidth + lateral);
        float f = Mathf.Clamp((lateral - 3.2f) / 92.8f, 0f, 1f);
        float ease = f * f * (3f - 2f * f);
        point.Y = sample.Pos.Y - 0.06f + (-7.5f + 0.06f - sample.Pos.Y) * ease;
        return point;
    }

    private static Mesh[] BuildMeshes()
    {
        Mesh[] meshes = new Mesh[4];
        for (int variant = 0; variant < meshes.Length; variant++)
        {
            var batch = new MeshBatch();
            Color body = Bodies[variant % Bodies.Length];
            Color trim = body.Lightened(0.22f);
            Color glassA = new("#e6bd82");
            Color glassB = new("#bfd8e1");
            void UnitBox(Vector3 center, Vector3 size, Color color)
                => batch.Box(center, size, color, 0f);
            switch (variant)
            {
                case 0:
                    UnitBox(new Vector3(0f, 0.5f, 0f), new Vector3(1f, 1f, 0.72f), body);
                    UnitBox(new Vector3(0f, 1.01f, 0f), new Vector3(1.04f, 0.025f, 0.76f), trim);
                    break;
                case 1:
                    UnitBox(new Vector3(0f, 0.5f, 0f), new Vector3(0.76f, 1f, 0.76f), body);
                    UnitBox(new Vector3(0f, 1.015f, 0f), new Vector3(0.62f, 0.035f, 0.62f), trim);
                    UnitBox(new Vector3(0f, 1.075f, 0f), new Vector3(0.12f, 0.08f, 0.12f), trim.Darkened(0.26f));
                    break;
                case 2:
                    UnitBox(new Vector3(0f, 0.33f, 0f), new Vector3(1f, 0.66f, 1f), body);
                    UnitBox(new Vector3(0.04f, 0.82f, -0.03f), new Vector3(0.72f, 0.36f, 0.72f), body.Lightened(0.08f));
                    break;
                default:
                    UnitBox(new Vector3(-0.26f, 0.5f, 0f), new Vector3(0.45f, 1f, 0.86f), body);
                    UnitBox(new Vector3(0.26f, 0.39f, 0.04f), new Vector3(0.45f, 0.78f, 0.86f), body.Darkened(0.07f));
                    break;
            }
            for (int floor = 1; floor <= 7; floor++)
            {
                float y = floor / 8.2f;
                Color window = (floor + variant) % 3 == 0 ? glassA : glassB;
                float thickness = 0.018f + 0.004f * (variant % 3);
                UnitBox(new Vector3(0f, y, 0f), new Vector3(1.012f, thickness, 1.012f), window);
            }
            meshes[variant] = batch.BuildMesh($"CloudBayShell_{variant}");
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
