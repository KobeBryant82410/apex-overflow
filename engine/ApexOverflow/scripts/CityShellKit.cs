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
/// 写实云湾的高模天际线延展层。近层街屋、中层社区塔楼、远层天际线按 340 米空间格合成
/// MultiMesh，全部复用 HighPolyCityTowerKit 的十万面级完整塔楼网格，不含任何低模替身。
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
        new(0, 70f, 86f, 150f, 24f, 64f, 13f, 24f, 640f),
        new(1, 92f, 150f, 300f, 42f, 116f, 19f, 36f, 1420f),
        new(2, 104f, 290f, 560f, 64f, 188f, 32f, 64f, 2600f),
    };

    private const float NearDetailRange = 190f;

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
                        float lateral = Mathf.Lerp(spec.LatMin, spec.LatMax,
                            Mathf.Pow((float)rng.NextDouble(), 1.32f));
                        Vector3 pos = GroundPoint(route, rawS, side, lateral);
                        float width = Mathf.Lerp(spec.MinWidth, spec.MaxWidth, (float)rng.NextDouble());
                        float depth = width * (0.76f + (float)rng.NextDouble() * 0.52f);
                        // 塔楼原型归一化占地约 ±0.51，按旋转后的最远角半径 + 粗网格误差避让整条路线。
                        float footprintRadius = 0.54f * MathF.Sqrt(width * width + depth * depth) + 7f;
                        if (minRouteDist(pos) < route.HalfWidth + footprintRadius) continue;
                        float height = Mathf.Lerp(spec.MinHeight, spec.MaxHeight,
                            Mathf.Pow((float)rng.NextDouble(), tier == 2 ? 0.72f : 1.15f));
                        placements.Add(new Placement
                        {
                            Position = pos,
                            Yaw = (float)rng.NextDouble() * Mathf.Tau,
                            Scale = new Vector3(width, height, depth),
                            Variant = rng.Next(HighPolyCityTowerKit.ProfileCount),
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
        Mesh[] farMeshes = new Mesh[HighPolyCityTowerKit.ProfileCount];
        Mesh[] nearMeshes = new Mesh[HighPolyCityTowerKit.ProfileCount];
        int[] farTriangles = new int[farMeshes.Length];
        int[] nearTriangles = new int[nearMeshes.Length];
        HighPolyCityTowerKit.EnsureLoaded();
        for (int i = 0; i < farMeshes.Length; i++)
        {
            string profile = HighPolyCityTowerKit.Profiles[i];
            farMeshes[i] = HighPolyCityTowerKit.GetMesh(profile, false);
            nearMeshes[i] = HighPolyCityTowerKit.GetMesh(profile, true);
            farTriangles[i] = CountTriangles(farMeshes[i]);
            nearTriangles[i] = CountTriangles(nearMeshes[i]);
        }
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
                int variant = Mathf.Abs(bucket.Key.Variant) % farMeshes.Length;
                Mesh mesh = farMeshes[variant];
                stats.Triangles += (long)farTriangles[variant] * items.Count;
                var mm = new MultiMesh
                {
                    TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                    UseColors = false,
                    Mesh = mesh,
                    InstanceCount = items.Count,
                };
                Aabb worldBounds = default;
                Aabb localBounds = default;
                for (int i = 0; i < items.Count; i++)
                {
                    Placement p = items[i];
                    Basis basis = new Basis(Vector3.Up, p.Yaw).Scaled(p.Scale);
                    var local = new Transform3D(basis, p.Position - center);
                    mm.SetInstanceTransform(i, local);
                    Aabb instanceBounds = new Transform3D(basis, p.Position) * mesh.GetAabb();
                    worldBounds = i == 0 ? instanceBounds : worldBounds.Merge(instanceBounds);
                    Aabb localPart = local * mesh.GetAabb();
                    localBounds = i == 0 ? localPart : localBounds.Merge(localPart);
                }
                var instance = new MultiMeshInstance3D
                {
                    Name = $"T{bucket.Key.Tier}_V{variant}",
                    Multimesh = mm,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                    VisibilityRangeEnd = items[0].Visibility,
                    VisibilityRangeEndMargin = 0f,
                    VisibilityRangeFadeMode = GeometryInstance3D.VisibilityRangeFadeModeEnum.Disabled,
                    ExtraCullMargin = 80f,
                };
                // 远近两档共用同一包围盒，切换距离完全一致，避免重叠或空窗闪烁。
                if (items.Count > 0) instance.CustomAabb = localBounds.Grow(2f);
                instance.SetMeta("apex_world_aabb", worldBounds);
                chunk.AddChild(instance);

                // 近处切换到同一高模塔原型的高精度档（30–43 万面），远处的十万面级
                // 完整网格继续封住天际线；两档都是真实高模几何，不使用低模替身。
                var nearMm = new MultiMesh
                {
                    TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                    UseColors = false,
                    Mesh = nearMeshes[variant],
                    InstanceCount = items.Count,
                };
                for (int i = 0; i < items.Count; i++)
                {
                    Placement p = items[i];
                    Basis basis = new Basis(Vector3.Up, p.Yaw).Scaled(p.Scale);
                    nearMm.SetInstanceTransform(i, new Transform3D(basis, p.Position - center));
                }
                var nearInstance = new MultiMeshInstance3D
                {
                    Name = $"T{bucket.Key.Tier}_V{variant}_NearDetail",
                    Multimesh = nearMm,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                    VisibilityRangeEnd = NearDetailRange,
                    VisibilityRangeEndMargin = 0f,
                    VisibilityRangeFadeMode = GeometryInstance3D.VisibilityRangeFadeModeEnum.Disabled,
                    ExtraCullMargin = 80f,
                };
                if (items.Count > 0) nearInstance.CustomAabb = localBounds.Grow(2f);
                nearInstance.SetMeta("apex_world_aabb", worldBounds);
                chunk.AddChild(nearInstance);
                instance.VisibilityRangeBegin = NearDetailRange;
                instance.VisibilityRangeBeginMargin = 0f;
                stats.Triangles += (long)nearTriangles[variant] * Math.Min(items.Count, 6);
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
        GD.Print($"[CityShellKit] cloud bay high-poly skyline {stats.Summary}");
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
