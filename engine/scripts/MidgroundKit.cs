using Godot;
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace ApexOverflowNative;

public sealed class MidgroundLayerSpec
{
    public string Id = "";
    public string AssetPath = "";
    public Vector3 TargetSize;
    public bool FixedHeight;
    public float LatMin;
    public float LatMax;
    public float Spacing;
    public float Density;
    public float Visibility;
    public bool Shadow;
    public float ScaleMin = 0.82f;
    public float ScaleMax = 1.32f;
    public float LateralPower = 1.45f;
    public bool AlignYaw;
    public float YawJitter = 0.35f;
}

public sealed class MidgroundClusterSpec
{
    public string Id = "";
    public string AssetPath = "";
    public Vector3 TargetSize;
    public bool FixedHeight;
    public float LatMin;
    public float LatMax;
    public float ClusterSpacing = 190f;
    public float ClusterDensity = 0.78f;
    public float Radius = 15f;
    public int ItemsMin = 3;
    public int ItemsMax = 6;
    public float Visibility = 1200f;
    public bool Shadow;
    public float ScaleMin = 0.88f;
    public float ScaleMax = 1.38f;
    public float LateralPower = 1.3f;
    public bool AlignYaw;
    public float YawJitter = 0.35f;
}

public sealed class MidgroundBuildStats
{
    public int Instances { get; internal set; }
    public int ClusterInstances { get; internal set; }
    public long Triangles { get; internal set; }
    public int Chunks { get; internal set; }
    public int TerrainMeshes { get; internal set; }
    public long TerrainTriangles { get; internal set; }
    public int LoadedAssets { get; internal set; }
    public int MinVariantTriangles { get; internal set; } = int.MaxValue;
    public int LowPolyVariantsRejected { get; internal set; }
    public int RouteRejected { get; internal set; }
    public int RouteFiltered { get; internal set; }
    public Dictionary<TrackTheme, int> ThemeInstances { get; } = new();

    public string Summary
    {
        get
        {
            string counts = "";
            foreach (var kv in ThemeInstances)
                counts += (counts.Length > 0 ? " " : "") + $"{kv.Key}={kv.Value}";
            int minTris = MinVariantTriangles == int.MaxValue ? 0 : MinVariantTriangles;
            return $"instances={Instances:N0} clusters={ClusterInstances:N0} tris={Triangles:N0} " +
                   $"chunks={Chunks:N0} terrainMeshes={TerrainMeshes:N0} terrainTris={TerrainTriangles:N0} " +
                   $"assets={LoadedAssets} minVariantTris={minTris} lowVariantsRejected={LowPolyVariantsRejected} " +
                   $"routeRejected={RouteRejected} routeFiltered={RouteFiltered} {counts}";
        }
    }
}

/// <summary>
/// 高模中景资产与分层参数。扫描自 Poly Haven CC0 扫描模型，全部沿用完整网格，
/// 按“近层灌草—巨石/枯木—中远层巨树/台地崖壁”组织，避免路侧至远山之间出现空带。
/// </summary>
public static class MidgroundKit
{
    private const string Roots = "res://assets/nature/";
    private static readonly ConditionalWeakTable<TrackRoute, RouteProximity> ProximityCache = new();
    private static readonly Dictionary<string, KitAsset?> SharedAssets = new(StringComparer.Ordinal);

    private static RouteProximity ProximityFor(TrackRoute route)
    {
        if (ProximityCache.TryGetValue(route, out RouteProximity? cached)) return cached;
        var created = new RouteProximity(route);
        ProximityCache.Add(route, created);
        return created;
    }

    public static float RouteDistance(TrackRoute route, Vector3 pos)
    {
        return route == null ? 999f : ProximityFor(route).Distance(pos);
    }

    /// <summary>
    /// 旧路侧地形/近景资产共用的附加沙丘高度：与 Dune 中景覆盖网格使用同一函数，
    /// 避免原有植被被新沙丘吞没或悬空。传入的 rawS 为未回绕弧长，pos 已含世界 XZ。
    /// </summary>
    public static float DuneOverlayRise(TrackRoute route, float rawS, int side, float lat, Vector3 pos)
    {
        if (route == null) return 0f;
        if (!route.Def.IsEndless && route.Def.Theme != TrackTheme.Dune) return 0f;
        float zoneS0;
        float zoneS1;
        if (route.Def.IsEndless)
        {
            int zone = route.ZoneAt(rawS);
            if (route.ZoneThemes[zone] != TrackTheme.Dune) return 0f;
            zoneS0 = route.ZoneStart(zone);
            zoneS1 = route.ZoneEnd(zone);
        }
        else
        {
            zoneS0 = 4f;
            zoneS1 = route.Length - 4f;
        }
        return DuneInnerBandHeight(route, rawS, side, lat, pos, route.Def.IsEndless,
            zoneS0, zoneS1, route.HalfWidth, ProximityFor(route));
    }

    public static readonly MidgroundLayerSpec[] DuneLayers =
    {
        new()
        {
            Id = "dune_succulent_near",
            AssetPath = Roots + "plants/cheiridopsis_succulent/cheiridopsis_succulent_2k.gltf",
            TargetSize = new Vector3(2.6f, 1.9f, 2.6f),
            LatMin = 11f, LatMax = 54f, Spacing = 10.5f, Density = 0.78f, Visibility = 340f,
            ScaleMin = 0.80f, ScaleMax = 1.42f, LateralPower = 1.55f,
        },
        new()
        {
            Id = "dune_rooibos_near",
            AssetPath = Roots + "plants/wild_rooibos_bush/wild_rooibos_bush_2k.gltf",
            TargetSize = new Vector3(3.4f, 2.0f, 3.4f),
            LatMin = 11.5f, LatMax = 60f, Spacing = 8.4f, Density = 0.84f, Visibility = 480f,
            ScaleMin = 0.82f, ScaleMax = 1.38f, LateralPower = 1.52f,
        },
        new()
        {
            Id = "dune_shrub_near",
            AssetPath = Roots + "plants/cheiridopsis_succulent/cheiridopsis_succulent_2k.gltf",
            TargetSize = new Vector3(2.8f, 1.55f, 2.8f),
            LatMin = 10.5f, LatMax = 55f, Spacing = 6.8f, Density = 0.84f, Visibility = 460f,
            ScaleMin = 0.82f, ScaleMax = 1.42f, LateralPower = 1.55f,
        },
        new()
        {
            Id = "dune_sand_rocks_near",
            AssetPath = Roots + "rocks/namaqualand_rocks_01/namaqualand_rocks_01_2k.gltf",
            TargetSize = new Vector3(5.8f, 1.8f, 5.2f),
            FixedHeight = false,
            LatMin = 17f, LatMax = 70f, Spacing = 110f, Density = 0.62f, Visibility = 310f,
            ScaleMin = 0.62f, ScaleMax = 1.12f, LateralPower = 1.35f,
        },
        new()
        {
            Id = "dune_namaqualand_rocks",
            AssetPath = Roots + "rocks/namaqualand_rocks_01/namaqualand_rocks_01_2k.gltf",
            TargetSize = new Vector3(9.0f, 2.15f, 4.2f),
            FixedHeight = true,
            LatMin = 22f, LatMax = 108f, Spacing = 66f, Density = 0.78f, Visibility = 560f,
            ScaleMin = 0.72f, ScaleMax = 1.30f, LateralPower = 1.22f,
        },
        new()
        {
            Id = "dune_dead_trunks",
            AssetPath = Roots + "plants/dead_tree_trunk_02/dead_tree_trunk_02_2k.gltf",
            TargetSize = new Vector3(7.4f, 1.7f, 1.8f),
            FixedHeight = true,
            LatMin = 18f, LatMax = 78f, Spacing = 72f, Density = 0.72f, Visibility = 500f,
            ScaleMin = 0.66f, ScaleMax = 1.12f, LateralPower = 1.35f,
            AlignYaw = true, YawJitter = 0.45f,
        },
        new()
        {
            Id = "dune_quiver_near_02",
            AssetPath = Roots + "plants/quiver_tree_02/quiver_tree_02_2k.gltf",
            TargetSize = new Vector3(8.2f, 11.5f, 8.2f),
            FixedHeight = true,
            LatMin = 13f, LatMax = 58f, Spacing = 24f, Density = 0.86f, Visibility = 560f,
            ScaleMin = 0.86f, ScaleMax = 1.36f, LateralPower = 1.45f,
        },
        new()
        {
            Id = "dune_quiver_near_01",
            AssetPath = Roots + "plants/quiver_tree_01/quiver_tree_01_2k.gltf",
            TargetSize = new Vector3(7.4f, 9.6f, 7.4f),
            FixedHeight = true,
            LatMin = 14f, LatMax = 58f, Spacing = 30f, Density = 0.84f, Visibility = 540f,
            ScaleMin = 0.86f, ScaleMax = 1.32f, LateralPower = 1.40f,
        },
        new()
        {
            Id = "dune_rock_face_mid",
            AssetPath = Roots + "scans/rock_boulder_dry/rock_boulder_dry_1k.gltf",
            TargetSize = new Vector3(8.8f, 6.4f, 8.8f),
            FixedHeight = false,
            LatMin = 24f, LatMax = 120f, Spacing = 62f, Density = 0.66f, Visibility = 720f,
            ScaleMin = 0.85f, ScaleMax = 1.55f, LateralPower = 1.30f,
            AlignYaw = true, YawJitter = 0.55f,
        },
        new()
        {
            Id = "dune_cliff_01_mid",
            AssetPath = Roots + "scans/rock_boulder_dry/rock_boulder_dry_1k.gltf",
            TargetSize = new Vector3(19f, 11.5f, 15f),
            FixedHeight = false,
            LatMin = 34f, LatMax = 150f, Spacing = 95f, Density = 0.76f, Visibility = 800f,
            ScaleMin = 0.86f, ScaleMax = 1.60f, LateralPower = 1.18f,
            AlignYaw = true, YawJitter = 0.35f,
        },
        new()
        {
            Id = "dune_cliff_02_mesa",
            AssetPath = Roots + "scans/boulder_01/boulder_01_1k.gltf",
            TargetSize = new Vector3(28f, 17f, 20f),
            FixedHeight = false,
            LatMin = 42f, LatMax = 172f, Spacing = 200f, Density = 0.72f, Visibility = 950f,
            ScaleMin = 0.78f, ScaleMax = 1.32f, LateralPower = 1.10f,
            AlignYaw = true, YawJitter = 0.26f,
        },
        new()
        {
            Id = "dune_quiver_mid_02",
            AssetPath = Roots + "plants/quiver_tree_02/quiver_tree_02_2k.gltf",
            TargetSize = new Vector3(9.8f, 14.5f, 9.8f),
            FixedHeight = true,
            LatMin = 56f, LatMax = 210f, Spacing = 48f, Density = 0.76f, Visibility = 760f,
            ScaleMin = 0.82f, ScaleMax = 1.28f, LateralPower = 1.20f,
        },
        new()
        {
            Id = "dune_quiver_mid_01",
            AssetPath = Roots + "plants/quiver_tree_01/quiver_tree_01_2k.gltf",
            TargetSize = new Vector3(9.0f, 12.8f, 9.0f),
            FixedHeight = true,
            LatMin = 60f, LatMax = 215f, Spacing = 58f, Density = 0.74f, Visibility = 720f,
            ScaleMin = 0.82f, ScaleMax = 1.25f, LateralPower = 1.20f,
        },
        new()
        {
            Id = "dune_rock_boulder_dry", AssetPath = Roots + "scans/rock_boulder_dry/rock_boulder_dry_1k.gltf",
            TargetSize = new(8f, 5f, 7f), FixedHeight = false,
            LatMin = 13f, LatMax = 99f, Spacing = 50f, Density = .82f, Visibility = 430f,
            ScaleMin = .74f, ScaleMax = 1.3f, LateralPower = 1.35f,
        },
        new()
        {
            Id = "dune_dead_quiver_trunk", AssetPath = Roots + "scans/dead_quiver_trunk/dead_quiver_trunk_1k.gltf",
            TargetSize = new(3f, 3.5f, 3f), FixedHeight = false,
            LatMin = 10f, LatMax = 42f, Spacing = 67f, Density = .82f, Visibility = 430f,
            ScaleMin = .74f, ScaleMax = 1.3f, LateralPower = 1.35f,
        },
    };

    public static readonly MidgroundClusterSpec[] DuneClusters =
    {
        new()
        {
            Id = "dune_oasis_quiver_02",
            AssetPath = Roots + "plants/quiver_tree_02/quiver_tree_02_2k.gltf",
            TargetSize = new Vector3(8.8f, 12.5f, 8.8f),
            FixedHeight = true,
            LatMin = 44f, LatMax = 118f, ClusterSpacing = 340f, ClusterDensity = 0.68f,
            Radius = 15f, ItemsMin = 2, ItemsMax = 4, Visibility = 760f,
            ScaleMin = 0.90f, ScaleMax = 1.40f, LateralPower = 1.30f,
        },
        new()
        {
            Id = "dune_oasis_quiver_01",
            AssetPath = Roots + "plants/quiver_tree_01/quiver_tree_01_2k.gltf",
            TargetSize = new Vector3(8.0f, 10.8f, 8.0f),
            FixedHeight = true,
            LatMin = 42f, LatMax = 125f, ClusterSpacing = 380f, ClusterDensity = 0.68f,
            Radius = 17f, ItemsMin = 2, ItemsMax = 4, Visibility = 720f,
            ScaleMin = 0.88f, ScaleMax = 1.35f, LateralPower = 1.30f,
        },
        new()
        {
            Id = "dune_mesa_cluster",
            AssetPath = Roots + "scans/boulder_01/boulder_01_1k.gltf",
            TargetSize = new Vector3(26f, 15f, 19f),
            FixedHeight = false,
            LatMin = 56f, LatMax = 168f, ClusterSpacing = 500f, ClusterDensity = 0.72f,
            Radius = 16f, ItemsMin = 2, ItemsMax = 3, Visibility = 950f,
            ScaleMin = 0.80f, ScaleMax = 1.25f, LateralPower = 1.12f,
            AlignYaw = true, YawJitter = 0.32f,
        },
    };

    public static readonly MidgroundLayerSpec[] AlpineLayers =
    {
        new()
        {
            Id = "alpine_grass_near",
            AssetPath = Roots + "plants/grass_medium_01/grass_medium_01_1k.gltf",
            TargetSize = new Vector3(1.7f, 0.78f, 1.7f),
            FixedHeight = false,
            LatMin = 10.5f, LatMax = 46f, Spacing = 6.5f, Density = 0.86f, Visibility = 360f,
            ScaleMin = 0.86f, ScaleMax = 1.42f, LateralPower = 1.55f,
        },
        new()
        {
            Id = "alpine_shrub_near",
            AssetPath = Roots + "plants/shrub_04/shrub_04_2k.gltf",
            TargetSize = new Vector3(3.1f, 2.0f, 3.1f),
            FixedHeight = false,
            LatMin = 11.5f, LatMax = 52f, Spacing = 8.5f, Density = 0.82f, Visibility = 400f,
            ScaleMin = 0.84f, ScaleMax = 1.34f, LateralPower = 1.52f,
        },
        new()
        {
            Id = "alpine_fir_near_mid",
            AssetPath = Roots + "plants/fir_sapling/fir_sapling_1k.gltf",
            TargetSize = new Vector3(12f, 25f, 12f),
            FixedHeight = true,
            LatMin = 14f, LatMax = 88f, Spacing = 21f, Density = 0.84f, Visibility = 620f,
            ScaleMin = 0.84f, ScaleMax = 1.28f, LateralPower = 1.35f,
        },
        new()
        {
            Id = "alpine_pine_mid_wall",
            AssetPath = Roots + "plants/pine_sapling_small/pine_sapling_small_1k.gltf",
            TargetSize = new Vector3(11.5f, 25f, 11.5f),
            FixedHeight = true,
            LatMin = 18f, LatMax = 102f, Spacing = 26f, Density = 0.82f, Visibility = 620f,
            ScaleMin = 0.86f, ScaleMax = 1.30f, LateralPower = 1.30f,
        },
        new()
        {
            Id = "alpine_fir_hero",
            AssetPath = Roots + "plants/fir_sapling_medium/fir_sapling_medium_1k.gltf",
            TargetSize = new Vector3(17f, 36f, 17f),
            FixedHeight = true,
            LatMin = 20f, LatMax = 86f, Spacing = 80f, Density = 0.62f, Visibility = 600f,
            ScaleMin = 0.86f, ScaleMax = 1.20f, LateralPower = 1.26f,
        },
        new()
        {
            Id = "alpine_ridge_spruce_belt",
            AssetPath = Roots + "plants/pine_sapling_small/pine_sapling_small_1k.gltf",
            TargetSize = new Vector3(16f, 34f, 16f),
            FixedHeight = true,
            LatMin = 84f, LatMax = 300f, Spacing = 23f, Density = 0.88f, Visibility = 905f,
            ScaleMin = 0.86f, ScaleMax = 1.38f, LateralPower = 1.08f,
        },
        new()
        {
            Id = "alpine_ridge_fir_belt",
            AssetPath = Roots + "plants/fir_sapling/fir_sapling_1k.gltf",
            TargetSize = new Vector3(18f, 36f, 18f),
            FixedHeight = true,
            LatMin = 120f, LatMax = 330f, Spacing = 30f, Density = 0.84f, Visibility = 950f,
            ScaleMin = 0.88f, ScaleMax = 1.42f, LateralPower = 1.06f,
        },
        new()
        {
            Id = "alpine_rock_mid",
            AssetPath = Roots + "scans/rock_boulder_dry/rock_boulder_dry_1k.gltf",
            TargetSize = new Vector3(9.5f, 6.6f, 9.5f),
            FixedHeight = false,
            LatMin = 24f, LatMax = 122f, Spacing = 56f, Density = 0.66f, Visibility = 700f,
            ScaleMin = 0.85f, ScaleMax = 1.55f, LateralPower = 1.25f,
            AlignYaw = true, YawJitter = 0.55f,
        },
        new()
        {
            Id = "alpine_boulder_01", AssetPath = Roots + "scans/boulder_01/boulder_01_1k.gltf",
            TargetSize = new(6f, 4f, 5f), FixedHeight = false,
            LatMin = 14f, LatMax = 85f, Spacing = 47f, Density = .82f, Visibility = 430f,
            ScaleMin = .74f, ScaleMax = 1.3f, LateralPower = 1.35f,
        },
    };

    public static readonly MidgroundLayerSpec[] RedwoodLayers =
    {
        new()
        {
            Id = "redwood_fern_near",
            AssetPath = Roots + "plants/shrub_04/shrub_04_2k.gltf",
            TargetSize = new Vector3(2.6f, 1.3f, 2.6f),
            FixedHeight = false,
            LatMin = 10.5f, LatMax = 48f, Spacing = 6.5f, Density = 0.86f, Visibility = 370f,
            ScaleMin = 0.86f, ScaleMax = 1.40f, LateralPower = 1.55f,
        },
        new()
        {
            Id = "redwood_shrub_near",
            AssetPath = Roots + "plants/wild_rooibos_bush/wild_rooibos_bush_2k.gltf",
            TargetSize = new Vector3(3.1f, 1.9f, 3.1f),
            FixedHeight = false,
            LatMin = 12f, LatMax = 54f, Spacing = 9f, Density = 0.80f, Visibility = 400f,
            ScaleMin = 0.84f, ScaleMax = 1.34f, LateralPower = 1.50f,
        },
        new()
        {
            Id = "redwood_fir_near_mid",
            AssetPath = Roots + "plants/fir_sapling/fir_sapling_1k.gltf",
            TargetSize = new Vector3(14f, 27f, 14f),
            FixedHeight = true,
            LatMin = 15f, LatMax = 96f, Spacing = 23f, Density = 0.84f, Visibility = 620f,
            ScaleMin = 0.86f, ScaleMax = 1.32f, LateralPower = 1.35f,
        },
        new()
        {
            Id = "redwood_pine_mid",
            AssetPath = Roots + "plants/pine_sapling_small/pine_sapling_small_1k.gltf",
            TargetSize = new Vector3(12f, 26f, 12f),
            FixedHeight = true,
            LatMin = 20f, LatMax = 106f, Spacing = 29f, Density = 0.82f, Visibility = 620f,
            ScaleMin = 0.86f, ScaleMax = 1.30f, LateralPower = 1.30f,
        },
        new()
        {
            Id = "redwood_giant_mid_02",
            AssetPath = Roots + "plants/island_tree_02/island_tree_02_1k.gltf",
            TargetSize = new Vector3(25f, 22f, 25f),
            FixedHeight = true,
            LatMin = 16f, LatMax = 78f, Spacing = 85f, Density = 0.60f, Visibility = 640f,
            ScaleMin = 0.90f, ScaleMax = 1.26f, LateralPower = 1.28f,
        },
        new()
        {
            Id = "redwood_fir_hero",
            AssetPath = Roots + "plants/fir_sapling_medium/fir_sapling_medium_1k.gltf",
            TargetSize = new Vector3(21f, 40f, 21f),
            FixedHeight = true,
            LatMin = 22f, LatMax = 92f, Spacing = 120f, Density = 0.56f, Visibility = 620f,
            ScaleMin = 0.88f, ScaleMax = 1.20f, LateralPower = 1.26f,
        },
        new()
        {
            Id = "redwood_ridge_fir_belt",
            AssetPath = Roots + "plants/fir_sapling_medium/fir_sapling_medium_1k.gltf",
            TargetSize = new Vector3(25f, 50f, 25f),
            FixedHeight = true,
            LatMin = 82f, LatMax = 300f, Spacing = 24f, Density = 0.88f, Visibility = 1100f,
            ScaleMin = 0.86f, ScaleMax = 1.34f, LateralPower = 1.07f,
        },
        new()
        {
            Id = "redwood_ridge_pine_belt",
            AssetPath = Roots + "plants/pine_sapling_small/pine_sapling_small_1k.gltf",
            TargetSize = new Vector3(19f, 40f, 19f),
            FixedHeight = true,
            LatMin = 112f, LatMax = 320f, Spacing = 30f, Density = 0.84f, Visibility = 1160f,
            ScaleMin = 0.86f, ScaleMax = 1.32f, LateralPower = 1.06f,
        },
        new()
        {
            Id = "redwood_rock_mid",
            AssetPath = Roots + "scans/rock_boulder_dry/rock_boulder_dry_1k.gltf",
            TargetSize = new Vector3(10f, 7f, 10f),
            FixedHeight = false,
            LatMin = 22f, LatMax = 122f, Spacing = 58f, Density = 0.66f, Visibility = 680f,
            ScaleMin = 0.85f, ScaleMax = 1.60f, LateralPower = 1.25f,
            AlignYaw = true, YawJitter = 0.55f,
        },
        new()
        {
            Id = "redwood_tree_stump_01", AssetPath = Roots + "scans/tree_stump_01/tree_stump_01_1k.gltf",
            TargetSize = new(2.1f, 1.45f, 2.1f), FixedHeight = false,
            LatMin = 7f, LatMax = 32f, Spacing = 31f, Density = .82f, Visibility = 430f,
            ScaleMin = .74f, ScaleMax = 1.3f, LateralPower = 1.35f,
        },
        new()
        {
            Id = "redwood_dead_tree_trunk", AssetPath = Roots + "scans/dead_tree_trunk/dead_tree_trunk_1k.gltf",
            TargetSize = new(6f, 1.5f, 3f), FixedHeight = false,
            LatMin = 13f, LatMax = 58f, Spacing = 70f, Density = .82f, Visibility = 430f,
            ScaleMin = .74f, ScaleMax = 1.3f, LateralPower = 1.35f,
        },
    };

    public static readonly MidgroundLayerSpec[] CityLayers =
    {
        new()
        {
            Id = "city_succulent_near",
            AssetPath = Roots + "plants/cheiridopsis_succulent/cheiridopsis_succulent_2k.gltf",
            TargetSize = new Vector3(1.75f, 1.0f, 1.75f),
            FixedHeight = false,
            LatMin = 8.4f, LatMax = 15.6f, Spacing = 13f, Density = 0.76f, Visibility = 360f,
            ScaleMin = 0.82f, ScaleMax = 1.24f, LateralPower = 1.25f,
        },
        new()
        {
            Id = "city_shrub_near",
            AssetPath = Roots + "plants/shrub_04/shrub_04_2k.gltf",
            TargetSize = new Vector3(2.35f, 1.38f, 2.35f),
            FixedHeight = false,
            LatMin = 8.8f, LatMax = 16.0f, Spacing = 18f, Density = 0.68f, Visibility = 420f,
            ScaleMin = 0.82f, ScaleMax = 1.24f, LateralPower = 1.22f,
        },
        new()
        {
            Id = "city_boulder_01", AssetPath = Roots + "scans/boulder_01/boulder_01_1k.gltf",
            TargetSize = new(1.8f, 1.15f, 1.8f), FixedHeight = false,
            LatMin = 9f, LatMax = 14f, Spacing = 79f, Density = .82f, Visibility = 430f,
            ScaleMin = .74f, ScaleMax = 1.3f, LateralPower = 1.35f,
        },
    };

    public static IReadOnlyList<MidgroundLayerSpec> LayersFor(TrackTheme theme)
    {
        return theme switch
        {
            TrackTheme.Dune => DuneLayers,
            TrackTheme.Alpine => AlpineLayers,
            TrackTheme.Redwood => RedwoodLayers,
            TrackTheme.City => CityLayers,
            _ => Array.Empty<MidgroundLayerSpec>(),
        };
    }

    public static IReadOnlyList<MidgroundClusterSpec> ClustersFor(TrackTheme theme)
    {
        return theme == TrackTheme.Dune ? DuneClusters : Array.Empty<MidgroundClusterSpec>();
    }

    /// <summary>
    /// 完整构建入口：在 parent 下按主题/无尽分区生成高模沙丘中景网格、分层植被岩体与绿洲/台地群落。
    /// terrainRise 应传 RaceWorld.TerrainRiseAt，terrainMaterial 应传 _terrainMat，确保新层与现有地形无缝贴合。
    /// </summary>
    public static MidgroundBuildStats BuildAll(
        Node3D parent,
        TrackRoute route,
        TrackDef def,
        Func<float, ThemeStyle> styleAt,
        Func<Vector3, float>? minRouteDist,
        Func<int, Vector3, float, bool, ThemeStyle, float>? terrainRise,
        Material? terrainMaterial,
        bool terrainRiseIncludesDuneBand = false)
    {
        // 保留 minRouteDist 参数以方便调用方直接传现有方法组；实例净空使用本模块的快速路线网格，
        // 避免对十余万顶点逐个执行全量最近点匹配造成构建卡顿。
        _ = minRouteDist;
        return BuildAll(parent, route, def, styleAt, terrainRise, terrainMaterial, terrainRiseIncludesDuneBand);
    }

    public static MidgroundBuildStats BuildAll(
        Node3D parent,
        TrackRoute route,
        TrackDef def,
        Func<float, ThemeStyle> styleAt,
        Func<int, Vector3, float, bool, ThemeStyle, float>? terrainRise = null,
        Material? terrainMaterial = null,
        bool terrainRiseIncludesDuneBand = false)
    {
        var stats = new MidgroundBuildStats();
        foreach (string _ in BuildAllStages(parent, route, def, styleAt, terrainRise, terrainMaterial, terrainRiseIncludesDuneBand, stats)) { }
        return stats;
    }

    public static IEnumerable<string> BuildAllStages(
        Node3D parent,
        TrackRoute route,
        TrackDef def,
        Func<float, ThemeStyle> styleAt,
        Func<int, Vector3, float, bool, ThemeStyle, float>? terrainRise,
        Material? terrainMaterial,
        bool terrainRiseIncludesDuneBand,
        MidgroundBuildStats stats)
    {
        var builder = new Builder(parent, route, def, styleAt, terrainRise, terrainMaterial, stats, terrainRiseIncludesDuneBand);
        foreach (string step in builder.BuildStages()) yield return step;
        GD.Print($"[MidgroundKit] high-poly midground {stats.Summary}");
    }

    /// <summary>
    /// 仅增强赤漠分区：经典落日峡谷构建完整沙丘带/群落；无尽模式仅处理 Dune 分区。
    /// 适合保留现有 Alpine/Redwood 中景层、只替换旧 Dune 中景的增量接线方式。
    /// </summary>
    public static MidgroundBuildStats BuildDuneOnly(
        Node3D parent,
        TrackRoute route,
        TrackDef def,
        Func<float, ThemeStyle> styleAt,
        Func<int, Vector3, float, bool, ThemeStyle, float>? terrainRise = null,
        Material? terrainMaterial = null,
        bool terrainRiseIncludesDuneBand = false)
    {
        var stats = new MidgroundBuildStats();
        var builder = new Builder(parent, route, def, styleAt, terrainRise, terrainMaterial, stats, terrainRiseIncludesDuneBand);
        builder.BuildDuneOnly();
        GD.Print($"[MidgroundKit] high-poly dune midground {stats.Summary}");
        return stats;
    }

    /// <summary>
    /// 与现有 RaceWorld.BuildDuneMidground 兼容的增量入口：保留旧近层，只补新沙丘带、
    /// 新增大岩群/枯木/台地以及在 62–215m 延展的中景树带和绿洲/台地群落，避免近层重复叠加。
    /// </summary>
    public static MidgroundBuildStats BuildDuneEnhancement(
        Node3D parent,
        TrackRoute route,
        TrackDef def,
        Func<float, ThemeStyle> styleAt,
        Func<int, Vector3, float, bool, ThemeStyle, float>? terrainRise = null,
        Material? terrainMaterial = null,
        bool terrainRiseIncludesDuneBand = false)
    {
        var stats = new MidgroundBuildStats();
        var builder = new Builder(parent, route, def, styleAt, terrainRise, terrainMaterial, stats, terrainRiseIncludesDuneBand);
        builder.BuildDuneOnly(additive: true);
        GD.Print($"[MidgroundKit] high-poly dune enhancement {stats.Summary}");
        return stats;
    }

    private static readonly HashSet<string> DuneAdditiveSkipIds = new(StringComparer.Ordinal)
    {
        "dune_succulent_near",
        "dune_rooibos_near",
        "dune_shrub_near",
        "dune_quiver_near_02",
        "dune_quiver_near_01",
        "dune_rock_face_mid",
        "dune_cliff_01_mid",
    };

    private static float Smooth01(float t)
    {
        t = Mathf.Clamp(t, 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    private static float Square(float x) => x * x;

    /// <summary>
    /// 连续新月形沙丘脊：迎风坡缓、背风坡陡，并在横向上作相位偏移，避免直线条“搓衣板”观感。
    /// </summary>
    private static float DuneCrescent(
        float s, float lat, float center, float width, float wave, float phaseOffset, float height)
    {
        float warp = 2.6f * Mathf.Sin(s * 0.033f + phaseOffset * 1.7f + lat * 0.021f);
        float q = (lat + warp - center) / width;
        if (Mathf.Abs(q) > 2.7f) return 0f;
        float lateral = Mathf.Exp(-q * q);
        float u = s / wave + phaseOffset + q * 0.44f;
        u -= Mathf.Floor(u);
        float rise = Smooth01(Mathf.Clamp(u / 0.70f, 0f, 1f));
        float fall = Smooth01(Mathf.Clamp((1f - u) / 0.30f, 0f, 1f));
        float along = Mathf.Min(rise, fall);
        return height * lateral * Mathf.Pow(along, 0.86f);
    }

    /// <summary>
    /// 路外 14–95m（无尽沙丘区 14–44m）的附加沙丘高度。它叠加在现有路侧地形之上，
    /// 两端平滑归零；同时按最近路线距离衰减，避免在急弯/回头弯处压到其它路段。
    /// </summary>
    private static float DuneInnerBandHeight(
        TrackRoute route,
        float rawS,
        int side,
        float lat,
        Vector3 pos,
        bool endless,
        float zoneS0,
        float zoneS1,
        float halfWidth,
        RouteProximity proximity)
    {
        float latMax = endless ? 44f : 95f;
        const float latStart = 14f;
        if (lat <= latStart + 0.01f || lat >= latMax - 0.01f) return 0f;

        float zoneFade = Smooth01(Mathf.Clamp((rawS - zoneS0) / 18f, 0f, 1f))
                         * Smooth01(Mathf.Clamp((zoneS1 - rawS) / 18f, 0f, 1f));
        if (zoneFade <= 0.001f) return 0f;

        float latFade = Smooth01(Mathf.Clamp((lat - latStart) / 12f, 0f, 1f));
        float tailWidth = endless ? 8f : 18f;
        latFade *= Smooth01(Mathf.Clamp((latMax - lat) / tailWidth, 0f, 1f));
        if (latFade <= 0.001f) return 0f;

        float dist = proximity.Distance(pos);
        float maskStart = halfWidth + 12f;
        float maskEnd = halfWidth + 32f;
        float roadMask = Smooth01(Mathf.Clamp((dist - maskStart) / Mathf.Max(1f, maskEnd - maskStart), 0f, 1f));
        if (roadMask <= 0.001f) return 0f;

        float standMask = 1f;
        if (!endless)
        {
            float ws = route.WrapS(rawS);
            float standAlong = Smooth01(Mathf.Clamp((ws - 22f) / 10f, 0f, 1f))
                               * Smooth01(Mathf.Clamp((97f - ws) / 12f, 0f, 1f));
            if (standAlong > 0.001f)
            {
                float wide = Smooth01(Mathf.Clamp((lat - 13f) / 18f, 0f, 1f));
                standMask = Mathf.Lerp(1f, wide, standAlong);
            }
        }

        float h;
        if (endless)
        {
            h = DuneCrescent(rawS, lat, 24.5f, 6.4f, 58f, side * 0.80f + 0.35f, 3.8f)
                + DuneCrescent(rawS, lat, 36.0f, 8.0f, 79f, side * 1.35f + 2.15f, 5.0f)
                + 0.34f * Mathf.Pow(0.5f + 0.5f * Mathf.Sin(rawS * 0.165f + lat * 0.21f + side * 1.2f), 2f)
                  * 2.2f * Mathf.Exp(-Square((lat - 31f) / 13f));
        }
        else
        {
            h = DuneCrescent(rawS, lat, 29f, 12.0f, 74f, side * 0.85f + 0.20f, 5.8f)
                + DuneCrescent(rawS, lat, 47f, 17.0f, 108f, side * 1.45f + 1.75f, 10.0f)
                + DuneCrescent(rawS, lat, 68f, 18.5f, 138f, side * 0.45f + 3.15f, 8.8f)
                + DuneCrescent(rawS, lat, 86f, 12.5f, 114f, side * 2.10f + 4.40f, 4.8f)
                + 0.52f * Mathf.Pow(0.5f + 0.5f * Mathf.Sin(rawS * 0.155f + lat * 0.19f + side * 1.1f), 2f)
                  * 2.3f * Mathf.Exp(-Square((lat - 56f) / 29f));
        }

        float macro = 0.83f + 0.17f * Mathf.Sin(rawS * 0.0062f + side * 1.3f + 0.4f);
        return Mathf.Max(0f, h * latFade * roadMask * standMask * zoneFade * macro);
    }

    private sealed class KitMeshPart
    {
        public Mesh Mesh = null!;
        public Material? Override;
        public Transform3D Local;
        public int Triangles;
    }

    private sealed class KitVariant
    {
        public readonly List<KitMeshPart> Parts = new();
        public Aabb Bounds;
        public int Triangles;
    }

    private sealed class KitAsset
    {
        public string Path = "";
        public string CacheKey = "";
        public Vector3 TargetSize;
        public bool FixedHeight;
        public float MaxFootprintRadius;
        public int MinVariantTriangles = int.MaxValue;
        public readonly List<KitVariant> Variants = new();
    }

    private sealed class KitPlacement
    {
        public Vector3 Position;
        public float Yaw;
        public float Scale;
        public int CellX;
        public int CellZ;
        public int VariantIndex;
    }

    private sealed class PlacementBatch
    {
        public KitAsset Asset = null!;
        public float Visibility;
        public bool Shadow;
        public readonly List<KitPlacement> Placements = new();
    }

    private sealed class ChunkBucket
    {
        public KitAsset Asset = null!;
        public float Visibility;
        public bool Shadow;
        public readonly List<KitPlacement> Placements = new();
    }

    /// <summary>高速路侧净空查询：路线按约 5m 采样并放入 48m 网格；只关心 100m 内的相邻路段。</summary>
    private sealed class RouteProximity
    {
        private const float CellSize = 48f;
        private readonly Dictionary<(int X, int Z), List<Vector2>> _grid = new();

        public RouteProximity(TrackRoute route)
        {
            int count = route.Samples.Length;
            int step = Mathf.Max(1, count / 5000);
            for (int i = 0; i < count; i += step)
            {
                RouteSample smp = route.Samples[i];
                var p = new Vector2(smp.Pos.X, smp.Pos.Z);
                var key = ((int)MathF.Floor(p.X / CellSize), (int)MathF.Floor(p.Y / CellSize));
                if (!_grid.TryGetValue(key, out var bucket))
                    _grid[key] = bucket = new List<Vector2>();
                bucket.Add(p);
            }
        }

        public float Distance(Vector3 pos)
        {
            int cx = (int)MathF.Floor(pos.X / CellSize);
            int cz = (int)MathF.Floor(pos.Z / CellSize);
            float best = float.MaxValue;
            for (int dx = -2; dx <= 2; dx++)
            for (int dz = -2; dz <= 2; dz++)
            {
                if (!_grid.TryGetValue((cx + dx, cz + dz), out var bucket)) continue;
                for (int i = 0; i < bucket.Count; i++)
                {
                    float ddx = bucket[i].X - pos.X;
                    float ddz = bucket[i].Y - pos.Z;
                    float d = ddx * ddx + ddz * ddz;
                    if (d < best) best = d;
                }
            }
            return best == float.MaxValue ? 999f : MathF.Sqrt(best);
        }
    }

    private sealed class Builder
    {
        private const float Tau = MathF.PI * 2f;
        private const float InstanceCell = 360f;
        private readonly Node3D _parent;
        private readonly TrackRoute _route;
        private readonly TrackDef _def;
        private readonly Func<float, ThemeStyle> _styleAt;
        private readonly Func<int, Vector3, float, bool, ThemeStyle, float>? _terrainRise;
        private readonly Material? _terrainMaterial;
        private readonly bool _terrainRiseIncludesDuneBand;
        private readonly MidgroundBuildStats _stats;
        private readonly RouteProximity _proximity;
        private readonly RoutePolylineClearance _clearance;
        private readonly bool _debugRoute;
        private readonly Dictionary<string, KitAsset?> _assetCache = new();
        private ShaderMaterial? _ownedDuneMaterial;
        private int _serial;

        public Builder(
            Node3D parent,
            TrackRoute route,
            TrackDef def,
            Func<float, ThemeStyle>? styleAt,
            Func<int, Vector3, float, bool, ThemeStyle, float>? terrainRise,
            Material? terrainMaterial,
            MidgroundBuildStats stats,
            bool terrainRiseIncludesDuneBand = false)
        {
            _parent = parent;
            _route = route;
            _def = def;
            _styleAt = styleAt ?? (s => GameData.Style(route.ThemeAt(s)));
            _terrainRise = terrainRise;
            _terrainMaterial = terrainMaterial;
            _terrainRiseIncludesDuneBand = terrainRiseIncludesDuneBand;
            _stats = stats;
            _proximity = ProximityFor(route);
            _clearance = new RoutePolylineClearance(route);
            _debugRoute = System.Environment.GetEnvironmentVariable("APEX_MID_DEBUG") == "1";
        }

        public void Build()
        {
            foreach (string _ in BuildStages()) { }
        }

        public IEnumerable<string> BuildStages()
        {
            if (_def.IsEndless)
            {
                for (int z = 0; z < _route.ZoneThemes.Length; z++)
                {
                    float z0 = _route.ZoneStart(z);
                    float z1 = _route.ZoneEnd(z);
                    foreach (string step in BuildThemeStages(_route.ZoneThemes[z], z0 + 8f, z1 - 8f, z, z0, z1))
                        yield return $"中景 {_route.ZoneThemes[z]} Z{z + 1} {step}";
                }
            }
            else
            {
                foreach (string step in BuildThemeStages(_def.Theme, 4f, _route.Length - 4f, 0, 4f, _route.Length - 4f))
                    yield return $"中景 {_def.Theme} {step}";
            }
        }

        public void BuildDuneOnly(bool additive = false)
        {
            if (_def.IsEndless)
            {
                for (int z = 0; z < _route.ZoneThemes.Length; z++)
                {
                    if (_route.ZoneThemes[z] != TrackTheme.Dune) continue;
                    float z0 = _route.ZoneStart(z);
                    float z1 = _route.ZoneEnd(z);
                    BuildTheme(TrackTheme.Dune, z0 + 8f, z1 - 8f, z, z0, z1, additive);
                }
            }
            else if (_def.Theme == TrackTheme.Dune)
            {
                BuildTheme(TrackTheme.Dune, 4f, _route.Length - 4f, 0, 4f, _route.Length - 4f, additive);
            }
        }

        private void BuildTheme(
            TrackTheme theme, float s0, float s1, int zone, float terrainS0, float terrainS1,
            bool additiveDune = false)
        {
            foreach (string _ in BuildThemeStages(theme, s0, s1, zone, terrainS0, terrainS1, additiveDune)) { }
        }

        private IEnumerable<string> BuildThemeStages(
            TrackTheme theme, float s0, float s1, int zone, float terrainS0, float terrainS1,
            bool additiveDune = false)
        {
            if (s1 - s0 < 40f) yield break;
            var themeRoot = new Node3D
            {
                Name = $"MidKit_{theme}_{zone}",
            };
            _parent.AddChild(themeRoot);

            if (theme == TrackTheme.Dune)
            {
                BuildDuneSurface(themeRoot, terrainS0, terrainS1, zone);
                yield return "沙丘地表";
            }

            var batches = new Dictionary<string, PlacementBatch>(StringComparer.Ordinal);
            var layers = LayersFor(theme);
            for (int i = 0; i < layers.Count; i++)
            {
                if (additiveDune && theme == TrackTheme.Dune && DuneAdditiveSkipIds.Contains(layers[i].Id))
                    continue;
                PlaceLayer(theme, s0, s1, terrainS0, terrainS1, zone, layers[i], i, batches);
                yield return $"分层 {layers[i].Id}";
            }

            var clusters = ClustersFor(theme);
            for (int i = 0; i < clusters.Count; i++)
            {
                PlaceClusters(theme, s0, s1, terrainS0, terrainS1, zone, clusters[i], i, batches);
                if (i % 2 == 1 || i == clusters.Count - 1) yield return $"群落 {clusters[i].Id}";
            }

            foreach (string step in CommitThemeStages(themeRoot, theme, batches))
                yield return step;
        }

        private Material ResolveDuneMaterial()
        {
            if (_terrainMaterial != null) return _terrainMaterial;
            if (_ownedDuneMaterial == null)
            {
                ShaderMaterial material = SurfaceMaterials.CreateTerrainMaterial("red_sand", 0.88f, doubleSided: true);
                SurfaceMaterials.SetTerrainStyle(material, GameData.Style(TrackTheme.Dune));
                _ownedDuneMaterial = material;
            }
            return _ownedDuneMaterial;
        }

        private void BuildDuneSurface(Node3D root, float zoneS0, float zoneS1, int zone)
        {
            if (zoneS1 - zoneS0 < 40f) return;
            Material material = ResolveDuneMaterial();
            bool endless = _def.IsEndless;
            float latStart = 14f;
            float latEnd = 95f;
            int columns = 21;
            float alongStep = 4f;
            float chunkLength = 820f;
            int chunkCount = Mathf.Max(1, Mathf.CeilToInt((zoneS1 - zoneS0) / chunkLength));
            Color sandTint = new("#e8ad83");
            Color brightSand = new("#ffd4a8");

            for (int side = -1; side <= 1; side += 2)
            {
                for (int chunk = 0; chunk < chunkCount; chunk++)
                {
                    float chunkS0 = Mathf.Lerp(zoneS0, zoneS1, chunk / (float)chunkCount);
                    float chunkS1 = Mathf.Lerp(zoneS0, zoneS1, (chunk + 1) / (float)chunkCount);
                    int rings = Mathf.Max(2, Mathf.CeilToInt((chunkS1 - chunkS0) / alongStep) + 1);
                    int vertexCount = rings * columns;
                    var verts = new Vector3[vertexCount];
                    var normals = new Vector3[vertexCount];
                    var colors = new Color[vertexCount];
                    var uvs = new Vector2[vertexCount];

                    for (int ring = 0; ring < rings; ring++)
                    {
                        float s = Mathf.Lerp(chunkS0, chunkS1, ring / (float)(rings - 1));
                        float wrapped = _route.WrapS(s);
                        ThemeStyle st = _styleAt(wrapped);
                        for (int col = 0; col < columns; col++)
                        {
                            float lat = Mathf.Lerp(latStart, latEnd, col / (float)(columns - 1));
                            float y = SurfaceYCore(
                                TrackTheme.Dune, s, side, lat, zoneS0, zoneS1, st,
                                out Vector3 pos, out float bandH);
                            bool zoneEdge = (chunk == 0 && ring == 0) || (chunk == chunkCount - 1 && ring == rings - 1);
                            // 边缘压入旧地形 12cm 消除接缝；内部整体抬起 12cm，确保沙丘波谷处也绝不与底图 z-fighting。
                            y += (zoneEdge || col == 0 || col == columns - 1) ? -0.12f : 0.12f;
                            int vi = ring * columns + col;
                            verts[vi] = new Vector3(pos.X, y, pos.Z);
                            float crest = Mathf.Clamp(bandH / 11f, 0f, 1f);
                            colors[vi] = sandTint
                                .Lerp(st.RockColor, 0.20f + (1f - crest) * 0.26f)
                                .Lerp(brightSand, crest * 0.34f)
                                .Darkened(0.018f + (1f - crest) * 0.020f);
                            uvs[vi] = new Vector2(pos.X / 10f, pos.Z / 10f);
                        }
                    }

                    for (int ring = 0; ring < rings; ring++)
                    {
                        int rPrev = Mathf.Max(0, ring - 1);
                        int rNext = Mathf.Min(rings - 1, ring + 1);
                        for (int col = 0; col < columns; col++)
                        {
                            int cPrev = Mathf.Max(0, col - 1);
                            int cNext = Mathf.Min(columns - 1, col + 1);
                            Vector3 along = verts[rNext * columns + col] - verts[rPrev * columns + col];
                            Vector3 across = verts[ring * columns + cNext] - verts[ring * columns + cPrev];
                            Vector3 normal = along.Cross(across);
                            if (normal.Y < 0f) normal = -normal;
                            normals[ring * columns + col] =
                                normal.LengthSquared() > 1e-10f ? normal.Normalized() : Vector3.Up;
                        }
                    }

                    var indices = new int[(rings - 1) * (columns - 1) * 6];
                    int ptr = 0;
                    for (int ring = 0; ring < rings - 1; ring++)
                    {
                        for (int col = 0; col < columns - 1; col++)
                        {
                            int a = ring * columns + col;
                            int b = (ring + 1) * columns + col;
                            int d = a + 1;
                            int c = b + 1;
                            indices[ptr++] = a;
                            indices[ptr++] = b;
                            indices[ptr++] = d;
                            indices[ptr++] = b;
                            indices[ptr++] = c;
                            indices[ptr++] = d;
                        }
                    }

                    var arrays = new Godot.Collections.Array();
                    arrays.Resize((int)Mesh.ArrayType.Max);
                    arrays[(int)Mesh.ArrayType.Vertex] = verts;
                    arrays[(int)Mesh.ArrayType.Normal] = normals;
                    arrays[(int)Mesh.ArrayType.Color] = colors;
                    arrays[(int)Mesh.ArrayType.TexUV] = uvs;
                    arrays[(int)Mesh.ArrayType.Index] = indices;
                    var mesh = new ArrayMesh();
                    mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
                    var mi = new MeshInstance3D
                    {
                        Name = $"DuneSand_{(side < 0 ? "L" : "R")}_{zone}_{chunk}",
                        Mesh = mesh,
                        MaterialOverride = material,
                        CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                        ExtraCullMargin = 36f,
                    };
                    root.AddChild(mi);
                    int tris = (rings - 1) * (columns - 1) * 2;
                    _stats.TerrainMeshes++;
                    _stats.TerrainTriangles += tris;
                }
            }
        }

        private float SurfaceY(
            TrackTheme theme, float rawS, int side, float lat, float terrainS0, float terrainS1,
            out Vector3 pos, out ThemeStyle st, out float bandH)
        {
            float wrapped = _route.WrapS(rawS);
            st = _styleAt(wrapped);
            return SurfaceYCore(theme, rawS, side, lat, terrainS0, terrainS1, st, out pos, out bandH);
        }

        private float SurfaceYCore(
            TrackTheme theme, float rawS, int side, float lat, float terrainS0, float terrainS1,
            ThemeStyle st, out Vector3 pos, out float bandH)
        {
            float wrapped = _route.WrapS(rawS);
            int idx = Mathf.Clamp(Mathf.RoundToInt(wrapped / _route.Ds), 0, _route.Samples.Length - 1);
            RouteSample smp = _route.Samples[idx];
            pos = smp.Pos + smp.Right * side * (_route.HalfWidth + lat);
            pos.Y = smp.Pos.Y;
            bool flat = st.Theme == TrackTheme.City;

            float baseY;
            if (flat || lat <= 96f || (_def.Theme is TrackTheme.Alpine or TrackTheme.Redwood && lat < 460f))
            {
                float rise = _terrainRise != null
                    ? _terrainRise(idx, pos, lat, flat, st)
                    : FallbackTerrainRise(_route, idx, pos, lat, flat, st);
                baseY = pos.Y - 0.06f + rise;
            }
            else if (theme == TrackTheme.Dune && !_def.IsEndless)
            {
                baseY = -7.5f + DuneOuterHillHeight(rawS, side, lat, pos);
            }
            else
            {
                baseY = -7.5f;
            }

            bandH = theme == TrackTheme.Dune
                ? DuneInnerBandHeight(_route, rawS, side, lat, pos, flat, terrainS0, terrainS1, _route.HalfWidth, _proximity)
                : 0f;
            return baseY + (_terrainRiseIncludesDuneBand ? 0f : bandH);
        }

        private float SampleGroundY(
            TrackTheme theme, float rawS, int side, float lat, float terrainS0, float terrainS1, ThemeStyle st)
        {
            if (lat <= 3.8f) return SurfaceYCore(theme, rawS, side, 3.8f, terrainS0, terrainS1, st, out _, out _);
            return SurfaceYCore(theme, rawS, side, lat, terrainS0, terrainS1, st, out _, out _);
        }

        private static readonly float[] DuneOuterLats = NaturalTerrain.CanyonRows;

        /// <summary>
        /// 与 RaceWorld.BuildDuneHills 的周向环距、横向列距与首尾强制归零逐项一致，
        /// 并按现有网格的三角/四边形线性关系取样，保证外圈树、岩体不会悬在旧沙丘网格上方。
        /// </summary>
        private float DuneOuterHillHeight(float rawS, int side, float lat, Vector3 pos)
        {
            if (lat < DuneOuterLats[0] || lat > DuneOuterLats[^1]) return 0f;
            float s = _route.WrapS(rawS);
            float s0 = 20f;
            float s1 = _route.Length - 20f;
            if (s < s0 || s > s1 || s1 - s0 < 20f) return 0f;
            const int step = NaturalTerrain.CanyonStep;
            int rings = Mathf.Max(2, Mathf.CeilToInt((s1 - s0) / (_route.Ds * step)) + 1);
            float ringStep = (s1 - s0) / (rings - 1);
            float ringFloat = (s - s0) / ringStep;
            int r0 = Mathf.Clamp((int)MathF.Floor(ringFloat), 0, rings - 1);
            int r1 = Mathf.Min(rings - 1, r0 + 1);
            float ringT = Mathf.Clamp(ringFloat - r0, 0f, 1f);

            int j0 = 0;
            while (j0 < DuneOuterLats.Length - 2 && DuneOuterLats[j0 + 1] < lat) j0++;
            int j1 = j0 + 1;
            float latT = Mathf.Clamp(
                (lat - DuneOuterLats[j0]) / (DuneOuterLats[j1] - DuneOuterLats[j0]), 0f, 1f);

            float RingHeight(int ringIndex)
            {
                if (ringIndex <= 0 || ringIndex >= rings - 1) return 0f;
                float ringS = s0 + ringStep * ringIndex;
                float h0 = OuterColumnHeight(ringS, side, DuneOuterLats[j0]);
                float h1 = OuterColumnHeight(ringS, side, DuneOuterLats[j1]);
                return Mathf.Lerp(h0, h1, latT);
            }

            float rawH = r0 == r1 ? RingHeight(r0) : Mathf.Lerp(RingHeight(r0), RingHeight(r1), ringT);
            if (rawH <= 0.01f) return 0f;
            float roadDist = _proximity.Distance(pos);
            float maskStart = _route.HalfWidth + 14f;
            float maskEnd = _route.HalfWidth + 38f;
            return rawH * Mathf.Clamp((roadDist - maskStart) / Mathf.Max(1f, maskEnd - maskStart), 0f, 1f);
        }

        private float OuterColumnHeight(float rawS, int side, float latBeyond)
        {
            float alongS = _route.WrapS(rawS);
            int idx = Mathf.Clamp(Mathf.RoundToInt(alongS / _route.Ds), 0, _route.Samples.Length - 1);
            RouteSample smp = _route.Samples[idx];
            Vector3 p = smp.Pos + smp.Right * side * (_route.HalfWidth + latBeyond);
            return NaturalTerrain.CanyonHeight(p, latBeyond);
        }

        private static float FallbackTerrainRise(
            TrackRoute route, int idx, Vector3 p, float dist, bool flat, ThemeStyle st)
        {
            float detail = st.TerrainDetail;
            const float planeY = -7.5f;
            float s = route.WrapS(idx * route.Ds);
            float f = Mathf.Clamp((dist - 3.2f) / 92.8f, 0f, 1f);
            float ease = f * f * (3f - 2f * f);
            float drop = planeY + 0.06f - p.Y;
            float envelope = Mathf.Sin(f * Mathf.Pi);
            float envelope2 = envelope * envelope;
            float noise = Mathf.Sin(p.X * 0.013f + p.Z * 0.007f) * 0.52f
                          + Mathf.Sin(p.Z * 0.021f - p.X * 0.004f) * 0.31f
                          + Mathf.Sin((p.X + p.Z) * 0.043f) * 0.17f;
            float rollAmp = flat ? 0.32f : 1.85f * detail;
            float rise = drop * ease + envelope2 * noise * rollAmp;
            if (st.Theme == TrackTheme.Dune)
            {
                float dEnv = Smooth01(Mathf.Clamp((dist - 9f) / 22f, 0f, 1f))
                             * Smooth01(Mathf.Clamp((93f - dist) / 26f, 0f, 1f));
                float phase = s * 0.052f + p.X * 0.0038f + p.Z * 0.0031f;
                float ridgeA = 0.5f + 0.5f * Mathf.Sin(phase);
                float ridgeB = 0.5f + 0.5f * Mathf.Sin(phase * 2.17f + 1.4f + dist * 0.03f);
                rise += dEnv * (Mathf.Pow(ridgeA, 1.7f) * 5.4f + ridgeB * ridgeB * 1.5f)
                        * (0.88f + 0.24f * detail);
            }
            float standAlong = Smooth01(Mathf.Clamp((s - 22f) / 10f, 0f, 1f))
                               * Smooth01(Mathf.Clamp((97f - s) / 12f, 0f, 1f));
            if (standAlong > 0.001f)
            {
                float wide = Smooth01(Mathf.Clamp((dist - 13f) / 18f, 0f, 1f));
                rise *= Mathf.Lerp(1f, wide, standAlong);
            }
            return rise;
        }

        private void PlaceLayer(
            TrackTheme theme, float s0, float s1, float terrainS0, float terrainS1, int zone,
            MidgroundLayerSpec spec, int layerIndex, Dictionary<string, PlacementBatch> batches)
        {
            // Smaller solitary scans complement the grouped talus and mature conifer canopy.
            if (spec.Spacing <= 0.1f || s1 - s0 < 10f) return;
            float latMin = spec.LatMin;
            float latMax = spec.LatMax;
            if (_def.IsEndless && theme == TrackTheme.City) latMax = Mathf.Min(latMax, 11.6f);
            if (latMax <= latMin + 0.5f) return;

            int lodBudget = IsRock(spec.AssetPath) ? 14_000
                : spec.TargetSize.Y >= 12f ? 18_000
                : spec.TargetSize.Y >= 4f ? 10_000 : 6_000;
            if (theme == TrackTheme.Alpine || theme == TrackTheme.Redwood)
            {
                if (spec.Id.Contains("_ridge_", StringComparison.Ordinal)) lodBudget = 14_000;
                else if (spec.Id.Contains("fir", StringComparison.Ordinal) || spec.Id.Contains("_pine", StringComparison.Ordinal))
                    lodBudget = 20_000;
                else if (spec.Id.Contains("giant", StringComparison.Ordinal) || spec.Id.Contains("hero", StringComparison.Ordinal))
                    lodBudget = 28_000;
            }
            KitAsset? asset = EnsureAsset(spec.AssetPath, spec.TargetSize, spec.FixedHeight, lodBudget);
            if (asset == null || asset.Variants.Count == 0) return;
            string batchKey = $"{_serial++:x4}:{asset.CacheKey}";
            var batch = new PlacementBatch
            {
                Asset = asset,
                Visibility = spec.Visibility,
                Shadow = spec.Shadow,
            };
            batches[batchKey] = batch;

            var rng = new System.Random(
                _def.Seed + zone * 97 + (int)theme * 31 + layerIndex * 131 + spec.Id.Length * 17 + spec.AssetPath.Length * 7);
            float grovePhase = (float)rng.NextDouble() * Tau;
            float spacingScale = RenderQuality.MidgroundSpacingScale;
            float densityRelief = RenderQuality.MidgroundDensityRelief;
            if (theme == TrackTheme.Alpine || theme == TrackTheme.Redwood)
            {
                // 山林主题结构性补密：山脊林带用原始间距铺满轮廓，近中景杉/松与灌木适度加密，
                // 避免旧版全局 2.4 倍间距把第一张图与赤杉的中景抽空。
                if (spec.Id.Contains("_ridge_", StringComparison.Ordinal)) spacingScale = Mathf.Min(spacingScale, 0.87f * densityRelief);
                else if (spec.Id.Contains("fir", StringComparison.Ordinal) || spec.Id.Contains("_pine", StringComparison.Ordinal)
                         || spec.Id.Contains("giant", StringComparison.Ordinal) || spec.Id.Contains("hero", StringComparison.Ordinal))
                    spacingScale = Mathf.Min(spacingScale, 0.97f * densityRelief);
                else spacingScale = Mathf.Min(spacingScale, 1.85f * densityRelief);
            }
            if (theme is TrackTheme.Alpine or TrackTheme.Redwood && IsStreetTreeAsset(spec.AssetPath)) spacingScale *= 2.55f;
            if (theme == TrackTheme.Dune && spec.LatMin > 20f)
                spacingScale = Mathf.Min(spacingScale, 1.62f * densityRelief);
            for (int side = -1; side <= 1; side += 2)
            {
                float s = s0 + spec.Spacing * spacingScale * (0.12f + 0.68f * (float)rng.NextDouble());
                while (s < s1)
                {
                    float grove = 0.5f + 0.5f * Mathf.Sin(s * 0.0105f + grovePhase + side * 1.7f);
                    float patch = 0.5f + 0.5f * Mathf.Sin(s * 0.027f + side * 0.8f + 2.1f);
                    float accept = Mathf.Clamp(spec.Density * (0.76f + 0.40f * grove + 0.14f * patch), 0.35f, 1f) * 0.85f;
                    if (rng.NextDouble() <= accept)
                    {
                        float lateralBand = Mathf.Pow((float)rng.NextDouble(), spec.LateralPower);
                        float lat = Mathf.Lerp(latMin, latMax, lateralBand);
                        float js = s + ((float)rng.NextDouble() - 0.5f) * spec.Spacing * spacingScale * 0.72f;
                        js = Mathf.Clamp(js, s0, s1);
                        if (TryPlace(
                                theme, side, js, lat, terrainS0, terrainS1, asset,
                                spec.AlignYaw, spec.YawJitter, spec.ScaleMin, spec.ScaleMax, rng,
                                spec.Id.Contains("_ridge_", StringComparison.Ordinal),
                                out KitPlacement placement))
                            batch.Placements.Add(placement);
                    }
                    s += spec.Spacing * spacingScale * (0.78f + 0.44f * (float)rng.NextDouble());
                }
            }
            if ((theme == TrackTheme.Alpine || theme == TrackTheme.Redwood) && batch.Placements.Count > 0)
            {
                long layerTris = 0;
                foreach (KitPlacement placed in batch.Placements)
                {
                    int variant = Mathf.Clamp(placed.VariantIndex, 0, asset.Variants.Count - 1);
                    layerTris += asset.Variants[variant].Triangles;
                }
                GD.Print($"[MidgroundLayer] {spec.Id} instances={batch.Placements.Count} tris={layerTris:N0} avg={layerTris / batch.Placements.Count:N0}");
            }
        }

        private void PlaceClusters(
            TrackTheme theme, float s0, float s1, float terrainS0, float terrainS1, int zone,
            MidgroundClusterSpec spec, int clusterIndex, Dictionary<string, PlacementBatch> batches)
        {
            if (spec.ClusterSpacing <= 1f || s1 - s0 < 20f) return;
            float latMin = spec.LatMin;
            float latMax = spec.LatMax;
            if (latMax - latMin < Mathf.Max(3f, spec.Radius * 0.55f)) return;

            int clusterLodBudget = IsRock(spec.AssetPath) ? 16_000
                : spec.TargetSize.Y >= 12f ? 20_000 : spec.TargetSize.Y >= 4f ? 10_000 : 6_000;
            KitAsset? asset = EnsureAsset(spec.AssetPath, spec.TargetSize, spec.FixedHeight, clusterLodBudget);
            if (asset == null || asset.Variants.Count == 0) return;
            string batchKey = $"{_serial++:x4}:{asset.CacheKey}";
            var batch = new PlacementBatch
            {
                Asset = asset,
                Visibility = spec.Visibility,
                Shadow = spec.Shadow,
            };
            batches[batchKey] = batch;

            var rng = new System.Random(
                _def.Seed + zone * 113 + (int)theme * 37 + clusterIndex * 173 + spec.Id.Length * 19 + 907);
            float phase = (float)rng.NextDouble() * Tau;
            float usableHalfLat = Mathf.Max(0f, (latMax - latMin) * 0.34f);
            float clusterSpacing = spec.ClusterSpacing * RenderQuality.MidgroundSpacingScale *
                                   RenderQuality.MidgroundDensityRelief * 0.85f;
            for (int side = -1; side <= 1; side += 2)
            {
                float s = s0 + clusterSpacing * (0.12f + 0.68f * (float)rng.NextDouble());
                while (s < s1)
                {
                    float grove = 0.5f + 0.5f * Mathf.Sin(s * 0.0082f + phase + side * 1.5f);
                    float accept = Mathf.Clamp(spec.ClusterDensity * (0.76f + 0.36f * grove), 0.45f, 1f);
                    if (rng.NextDouble() <= accept)
                    {
                        float centerBand = Mathf.Pow((float)rng.NextDouble(), spec.LateralPower);
                        float centerLat = Mathf.Lerp(latMin + usableHalfLat, latMax - usableHalfLat, centerBand);
                        int items = rng.Next(spec.ItemsMin, Math.Max(spec.ItemsMin, spec.ItemsMax) + 1);
                        float clusterYaw = (float)rng.NextDouble() * Tau;
                        for (int item = 0; item < items; item++)
                        {
                            float angle = clusterYaw + item * 2.399963f + ((float)rng.NextDouble() - 0.5f) * 0.55f;
                            float radius = spec.Radius * Mathf.Sqrt((item + 0.30f + (float)rng.NextDouble() * 0.55f) / items);
                            float itemS = Mathf.Clamp(s + Mathf.Sin(angle) * radius, s0, s1);
                            float itemLat = Mathf.Clamp(centerLat + Mathf.Cos(angle) * radius * 0.86f, latMin, latMax);
                            if (TryPlace(
                                    theme, side, itemS, itemLat, terrainS0, terrainS1, asset,
                                    spec.AlignYaw, spec.YawJitter, spec.ScaleMin, spec.ScaleMax, rng, false,
                                    out KitPlacement placement))
                            {
                                batch.Placements.Add(placement);
                                _stats.ClusterInstances++;
                            }
                        }
                    }
                    s += clusterSpacing * (0.78f + 0.44f * (float)rng.NextDouble());
                }
            }
        }

        private bool TryPlace(
            TrackTheme theme, int side, float rawS, float lat, float terrainS0, float terrainS1,
            KitAsset asset, bool alignYaw, float yawJitter, float scaleMin, float scaleMax,
            System.Random rng, bool preferLowVariant, out KitPlacement placement)
        {
            placement = null!;
            float wrapped = _route.WrapS(rawS);
            int idx = Mathf.Clamp(Mathf.RoundToInt(wrapped / _route.Ds), 0, _route.Samples.Length - 1);
            RouteSample smp = _route.Samples[idx];
            Vector3 pos = smp.Pos + smp.Right * side * (_route.HalfWidth + lat);
            pos.Y = smp.Pos.Y;

            float clearance = ClearanceFor(asset, scaleMax);
            float required = _route.HalfWidth + clearance;
            // 净空必须同时通过两种查询：快速采样网格用于剔除明显过近的候选，
            // 精确折线距离（RoutePolylineClearance）消除采样点间距造成的漏判。
            float fastDistance = _proximity.Distance(pos);
            float exactDistance = _clearance.Query(pos, out _, out _);
            if (fastDistance < required || exactDistance < required)
            {
                if (_debugRoute && MathF.Abs(fastDistance - exactDistance) > 1.5f)
                    GD.Print($"[MidgroundKit] proximityMismatch asset={System.IO.Path.GetFileName(asset.Path)} " +
                             $"fast={fastDistance:0.00} exact={exactDistance:0.00} required={required:0.00} lat={lat:0.0}");
                _stats.RouteRejected++;
                return false;
            }
            if (_def.IsEndless && theme == TrackTheme.Dune && lat > 96f &&
                _proximity.Distance(pos) < _route.HalfWidth + 38f) return false;
            float distanceToStart = _route.Closed ? Mathf.Min(wrapped, _route.Length - wrapped) : wrapped;
            float distanceToEnd = _route.Length - wrapped;
            if (distanceToStart < 18f && lat < 24f) return false;
            if (_route.Closed && distanceToEnd < 18f && lat < 24f) return false;
            if (wrapped > 16f && wrapped < 132f && lat < 18f) return false;
            if (!_route.Closed && distanceToEnd < 18f && lat < 18f) return false;

            ThemeStyle st = _styleAt(wrapped);
            float centerY = SurfaceYCore(theme, rawS, side, lat, terrainS0, terrainS1, st, out _, out _);
            float scale = Mathf.Lerp(scaleMin, scaleMax, (float)rng.NextDouble());
            float scaledHeight = asset.TargetSize.Y * scale;
            float y = centerY;
            if (IsStreetTreeAsset(asset.Path))
            {
                // Anchor the trunk, not the downslope edge of the crown.
                y = centerY - Mathf.Clamp(scaledHeight * .012f, .045f, .18f);
            }
            else if (scaledHeight > 3.5f || Mathf.Min(asset.TargetSize.X, asset.TargetSize.Z) * scale > 5.5f)
            {
                float radius = Mathf.Clamp(
                    Mathf.Min(asset.TargetSize.X, asset.TargetSize.Z) * scale * 0.40f, 1.3f, 9.5f);
                float minY = centerY;
                float latA = lat - radius * 0.62f;
                float latB = lat + radius * 0.62f;
                if (latA > 4.2f)
                    minY = Mathf.Min(minY, SampleGroundY(theme, rawS, side, latA, terrainS0, terrainS1, st));
                minY = Mathf.Min(minY, SampleGroundY(theme, rawS, side, latB, terrainS0, terrainS1, st));
                float along = Mathf.Clamp(radius * 0.52f, 1f, 7.5f);
                float sA = Mathf.Clamp(rawS - along, terrainS0, terrainS1);
                float sB = Mathf.Clamp(rawS + along, terrainS0, terrainS1);
                minY = Mathf.Min(minY, SampleGroundY(theme, sA, side, lat, terrainS0, terrainS1, st));
                minY = Mathf.Min(minY, SampleGroundY(theme, sB, side, lat, terrainS0, terrainS1, st));
                float burial = Mathf.Clamp(centerY - minY, 0f, scaledHeight * 0.23f);
                y = centerY - burial - Mathf.Min(0.42f, scaledHeight * 0.028f);
            }
            else
            {
                y = centerY - Mathf.Clamp(scaledHeight * .045f, .012f, .22f);
            }

            if (IsRock(asset.Path)) y = Mathf.Min(y, centerY - scaledHeight * .32f);
            float roadYaw = Mathf.Atan2(smp.Tan.X, smp.Tan.Z);
            float yaw = alignYaw
                ? roadYaw + ((float)rng.NextDouble() * 2f - 1f) * yawJitter
                : ((float)rng.NextDouble() * Tau);
            int variantIndex = rng.Next(asset.Variants.Count);
            if (preferLowVariant)
            {
                int bestTriangles = int.MaxValue;
                for (int v = 0; v < asset.Variants.Count; v++)
                {
                    int triangles = asset.Variants[v].Triangles;
                    if (triangles >= 3_500 && triangles < bestTriangles)
                    {
                        bestTriangles = triangles;
                        variantIndex = v;
                    }
                }
            }
            placement = new KitPlacement
            {
                Position = new Vector3(pos.X, y, pos.Z),
                Yaw = yaw,
                Scale = scale,
                CellX = Mathf.FloorToInt(pos.X / InstanceCell),
                CellZ = Mathf.FloorToInt(pos.Z / InstanceCell),
                VariantIndex = variantIndex,
            };
            return true;
        }

        private static float ClearanceFor(KitAsset asset, float scaleMax)
        {
            float footprint = asset.MaxFootprintRadius * scaleMax;
            float clearance = footprint + 3.0f + (asset.TargetSize.Y > 5f ? 1.5f : 0f);
            return Mathf.Max(5.2f, clearance);
        }

        private KitAsset? EnsureAsset(string path, Vector3 targetSize, bool fixedHeight, int minLodTriangles = 0)
        {
            string cacheKey = $"{path}|{targetSize.X:0.##}x{targetSize.Y:0.##}x{targetSize.Z:0.##}|{(fixedHeight ? 1 : 0)}|lod{minLodTriangles}";
            if (_assetCache.TryGetValue(cacheKey, out KitAsset? cached)) return cached;
            if (SharedAssets.TryGetValue(cacheKey, out KitAsset? shared))
            {
                _assetCache[cacheKey] = shared;
                if (shared != null)
                {
                    _stats.LoadedAssets++;
                    _stats.MinVariantTriangles = Mathf.Min(_stats.MinVariantTriangles, shared.MinVariantTriangles);
                }
                return shared;
            }
            Node3D? instance = RuntimeAssets.Instantiate(path);
            if (instance == null)
            {
                _assetCache[cacheKey] = null;
                SharedAssets[cacheKey] = null;
                return null;
            }

            var rawVariants = new List<Node3D>();
            // The grass scan is one tuft split across many material submeshes.
            if (path.Contains("/grass_medium_01/")) rawVariants.Add(instance);
            else foreach (Node child in instance.GetChildren())
                if (child is Node3D n3 && ContainsMesh(n3)) rawVariants.Add(n3);
            if (rawVariants.Count == 0 && ContainsMesh(instance)) rawVariants.Add(instance);

            var asset = new KitAsset
            {
                Path = path,
                CacheKey = cacheKey,
                TargetSize = targetSize,
                FixedHeight = fixedHeight,
            };
            foreach (Node3D rawVariant in rawVariants)
            {
                var variant = new KitVariant();
                CollectParts(rawVariant, new Transform3D(Basis.Identity, Vector3.Zero), variant.Parts);
                if (variant.Parts.Count == 0) continue;
                if (minLodTriangles > 0)
                {
                    int rawVariantTris = 0;
                    foreach (KitMeshPart part in variant.Parts) rawVariantTris += part.Triangles;
                    if (rawVariantTris > minLodTriangles)
                    {
                        bool requireClosed = IsRock(path);
                        int reducedTotal = 0;
                        foreach (KitMeshPart part in variant.Parts)
                        {
                            Mesh? reduced = MidgroundLod.BuildReduced(part.Mesh, minLodTriangles, out int reducedTris, requireClosed);
                            if (reduced == null || reducedTris < minLodTriangles || reducedTris >= part.Triangles) continue;
                            part.Mesh = reduced;
                            part.Triangles = reducedTris;
                            reducedTotal += reducedTris;
                        }
                        if (reducedTotal > 0)
                        {
                            int after = 0;
                            foreach (KitMeshPart part in variant.Parts) after += part.Triangles;
                            if (after < rawVariantTris)
                                GD.Print($"[MidgroundKit] runtimeLod {System.IO.Path.GetFileName(path)} raw={rawVariantTris:N0} -> {after:N0} (budget>={minLodTriangles:N0})");
                        }
                    }
                }
                Aabb? acc = null;
                int tris = 0;
                foreach (KitMeshPart part in variant.Parts)
                {
                    Aabb box = part.Local * part.Mesh.GetAabb();
                    acc = acc.HasValue ? acc.Value.Merge(box) : box;
                    tris += part.Triangles;
                }
                if (!acc.HasValue || acc.Value.Size.LengthSquared() < 1e-7f) continue;
                if (tris < 3_500)
                {
                    _stats.LowPolyVariantsRejected++;
                    continue;
                }
                variant.Bounds = acc.Value;
                variant.Triangles = tris;
                asset.Variants.Add(variant);
                float uniform = FitUniform(asset, variant.Bounds);
                float halfX = variant.Bounds.Size.X * uniform * 0.5f;
                float halfZ = variant.Bounds.Size.Z * uniform * 0.5f;
                asset.MaxFootprintRadius = Mathf.Max(
                    asset.MaxFootprintRadius, MathF.Sqrt(halfX * halfX + halfZ * halfZ));
                if (tris > 0)
                    asset.MinVariantTriangles = Mathf.Min(asset.MinVariantTriangles, tris);
            }
            instance.Free();

            if (asset.Variants.Count == 0)
            {
                _assetCache[cacheKey] = null;
                SharedAssets[cacheKey] = null;
                return null;
            }
            _stats.LoadedAssets++;
            _stats.MinVariantTriangles = Mathf.Min(_stats.MinVariantTriangles, asset.MinVariantTriangles);
            _assetCache[cacheKey] = asset;
            SharedAssets[cacheKey] = asset;
            return asset;
        }

        private static bool ContainsMesh(Node node)
        {
            if (node is MeshInstance3D { Mesh: not null }) return true;
            foreach (Node child in node.GetChildren())
                if (ContainsMesh(child)) return true;
            return false;
        }

        private static void CollectParts(Node node, Transform3D parent, List<KitMeshPart> parts)
        {
            Transform3D local = node is Node3D n3 ? parent * n3.Transform : parent;
            if (node is MeshInstance3D { Mesh: not null } mi)
            {
                int tris = CountMeshTriangles(mi.Mesh);
                if (tris > 0)
                {
                    Material? mat = mi.MaterialOverride;
                    if (mat == null && mi.Mesh.GetSurfaceCount() == 1)
                    {
                        mat = mi.GetActiveMaterial(0);
                        if (mat == mi.Mesh.SurfaceGetMaterial(0)) mat = null;
                    }
                    parts.Add(new KitMeshPart
                    {
                        Mesh = mi.Mesh,
                        Override = mat,
                        Local = local,
                        Triangles = tris,
                    });
                }
            }
            foreach (Node child in node.GetChildren())
                CollectParts(child, local, parts);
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

        private void CommitTheme(
            Node3D themeRoot, TrackTheme theme, Dictionary<string, PlacementBatch> batches)
        {
            foreach (string _ in CommitThemeStages(themeRoot, theme, batches)) { }
        }

        private IEnumerable<string> CommitThemeStages(
            Node3D themeRoot, TrackTheme theme, Dictionary<string, PlacementBatch> batches)
        {
            // 合批前的最终净空硬过滤：用每个实例真实选中的变体包围盒（含缩放与居中偏移）
            // 计算水平包络半径，再与精确折线距离比较；任何可能伸入路面的实例在此被剔除。
            foreach (var kv in batches)
            {
                PlacementBatch batch = kv.Value;
                int kept = 0;
                for (int i = 0; i < batch.Placements.Count; i++)
                {
                    KitPlacement candidate = batch.Placements[i];
                    if (PlacementClearsRoute(batch.Asset, candidate))
                        batch.Placements[kept++] = candidate;
                }
                int dropped = batch.Placements.Count - kept;
                if (dropped > 0)
                {
                    _stats.RouteFiltered += dropped;
                    GD.Print($"[MidgroundKit] routeClearanceFilter asset={System.IO.Path.GetFileName(batch.Asset.Path)} " +
                             $"dropped={dropped} kept={kept}");
                    batch.Placements.RemoveRange(kept, dropped);
                }
            }

            var buckets = new Dictionary<string, ChunkBucket>(StringComparer.Ordinal);
            foreach (var kv in batches)
            {
                foreach (KitPlacement p in kv.Value.Placements)
                {
                    string key = $"{kv.Key}|{p.CellX}|{p.CellZ}";
                    if (!buckets.TryGetValue(key, out ChunkBucket? bucket))
                    {
                        bucket = new ChunkBucket
                        {
                            Asset = kv.Value.Asset,
                            Visibility = kv.Value.Visibility,
                            Shadow = kv.Value.Shadow,
                        };
                        buckets[key] = bucket;
                    }
                    bucket.Placements.Add(p);
                }
            }

            int themeInstances = 0;
            long themeTriangles = 0;
            int themeChunks = 0;
            int yieldCounter = 0;
            foreach (var kv in buckets)
            {
                if (++yieldCounter % 60 == 0) yield return "提交批次";
                ChunkBucket bucket = kv.Value;
                if (bucket.Placements.Count == 0) continue;
                Vector3 center = Vector3.Zero;
                for (int i = 0; i < bucket.Placements.Count; i++)
                    center += bucket.Placements[i].Position;
                center /= bucket.Placements.Count;

                var node = new Node3D
                {
                    Name = $"MidKit_{theme}_{bucket.Asset.Path.GetHashCode():x8}_{themeChunks}",
                    Position = center,
                };
                float appliedVisibility = SceneLayerPolicy.MidgroundVisibility(bucket.Visibility);
                if (!RenderQuality.IsShowcase && bucket.Asset.TargetSize.Y < 8f)
                    appliedVisibility = Mathf.Min(appliedVisibility, bucket.Asset.TargetSize.Y < 2f ? 134f : 270f);
                node.SetMeta("apex_stream_chunk", true);
                node.SetMeta("apex_stream_center", center);
                node.SetMeta("apex_layer", "mid");
                node.SetMeta("apex_preload_ahead", appliedVisibility + SceneLayerPolicy.PrewarmMargin);
                node.SetMeta("apex_retain_behind", 280f);
                node.SetMeta("apex_preload_radius", Mathf.Clamp(appliedVisibility * 0.85f, 160f, 620f));
                themeRoot.AddChild(node);
                themeChunks++;

                int variantCount = bucket.Asset.Variants.Count;
                var variantBuckets = new List<KitPlacement>[variantCount];
                for (int i = 0; i < variantCount; i++) variantBuckets[i] = new List<KitPlacement>();
                foreach (KitPlacement p in bucket.Placements)
                    variantBuckets[Mathf.Abs(p.VariantIndex) % variantCount].Add(p);

                themeInstances += bucket.Placements.Count;
                for (int vi = 0; vi < variantCount; vi++)
                {
                    var vp = variantBuckets[vi];
                    if (vp.Count == 0) continue;
                    KitVariant variant = bucket.Asset.Variants[vi];
                    Aabb bounds = variant.Bounds;
                    float uniform = FitUniform(bucket.Asset, bounds);
                    Vector3 bc = bounds.Position + bounds.Size * 0.5f;
                    var fit = new Transform3D(
                        Basis.Identity.Scaled(Vector3.One * uniform),
                        new Vector3(-bc.X * uniform, -bounds.Position.Y * uniform, -bc.Z * uniform));
                    bool roadsideTree = IsStreetTreeAsset(bucket.Asset.Path);
                    bool rockShell = IsRock(bucket.Asset.Path);
                    bool firstPart = true;

                    foreach (KitMeshPart part in variant.Parts)
                    {
                        var mm = new MultiMesh
                        {
                            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                            UseColors = false,
                            Mesh = part.Mesh,
                            InstanceCount = vp.Count,
                        };
                        // Dummy rendering server returns identity when reading MultiMesh transforms.
                        var auditTransforms = DisplayServer.GetName() == "headless" ? new Godot.Collections.Array<Transform3D>() : null;
                        Aabb worldBounds = default;
                        for (int i = 0; i < vp.Count; i++)
                        {
                            KitPlacement p = vp[i];
                            var worldBasis = new Basis(Vector3.Up, p.Yaw).Scaled(Vector3.One * p.Scale);
                            Transform3D world = new Transform3D(worldBasis, p.Position) * fit * part.Local;
                            var local = new Transform3D(world.Basis, world.Origin - center);
                            mm.SetInstanceTransform(i, local);
                            auditTransforms?.Add(local);
                            Aabb instanceBounds = world * part.Mesh.GetAabb();
                            worldBounds = i == 0 ? instanceBounds : worldBounds.Merge(instanceBounds);
                        }
                        var partNode = new MultiMeshInstance3D
                        {
                            Name = $"v{vi}_{part.Triangles}",
                            Multimesh = mm,
                            MaterialOverride = rockShell && !HasTexturedSurface(part.Mesh) ? RockSurface(theme) : part.Override,
                            CastShadow = bucket.Shadow
                                ? GeometryInstance3D.ShadowCastingSetting.On
                                : GeometryInstance3D.ShadowCastingSetting.Off,
                            VisibilityRangeEnd = appliedVisibility,
                            VisibilityRangeEndMargin = RenderQuality.IsShowcase ? SceneLayerPolicy.MidgroundFade(appliedVisibility) : 18f,
                            VisibilityRangeFadeMode = RenderQuality.IsShowcase ? GeometryInstance3D.VisibilityRangeFadeModeEnum.Self : GeometryInstance3D.VisibilityRangeFadeModeEnum.Disabled,
                            ExtraCullMargin = RenderQuality.IsMultiplayerLite ? 8f : 72f,
                        };
                        if (auditTransforms != null) mm.SetMeta("audit_transforms", auditTransforms);
                        partNode.SetMeta("apex_world_aabb", worldBounds);
                        if (roadsideTree && firstPart)
                            partNode.SetMeta("apex_street_tree", true);
                        if (rockShell)
                            partNode.SetMeta("apex_rock_shell", true);
                        firstPart = false;
                        node.AddChild(partNode);
                        themeTriangles += (long)part.Triangles * vp.Count;
                    }
                }
            }

            _stats.Instances += themeInstances;
            _stats.Triangles += themeTriangles;
            _stats.Chunks += themeChunks;
            _stats.ThemeInstances[theme] =
                _stats.ThemeInstances.TryGetValue(theme, out int existing) ? existing + themeInstances : themeInstances;
        }

        private static float FitUniform(KitAsset asset, Aabb bounds)
        {
            return asset.FixedHeight
                ? asset.TargetSize.Y / Mathf.Max(0.001f, bounds.Size.Y)
                : Mathf.Min(
                    asset.TargetSize.X / Mathf.Max(0.001f, bounds.Size.X),
                    Mathf.Min(
                        asset.TargetSize.Y / Mathf.Max(0.001f, bounds.Size.Y),
                        asset.TargetSize.Z / Mathf.Max(0.001f, bounds.Size.Z)));
        }

        private bool PlacementClearsRoute(KitAsset asset, KitPlacement p)
        {
            int variantCount = asset.Variants.Count;
            if (variantCount == 0) return false;
            KitVariant variant = asset.Variants[Mathf.Abs(p.VariantIndex) % variantCount];
            Aabb bounds = variant.Bounds;
            float uniform = FitUniform(asset, bounds);
            float halfX = bounds.Size.X * uniform * 0.5f * p.Scale;
            float halfZ = bounds.Size.Z * uniform * 0.5f * p.Scale;
            float radius = MathF.Sqrt(halfX * halfX + halfZ * halfZ);
            float centerDistance = _clearance.Query(p.Position, out _, out _);
            float required = _route.HalfWidth + 1.5f + radius;
            if (centerDistance >= required) return true;
            if (_debugRoute)
                GD.Print($"[MidgroundKit] routeReject asset={System.IO.Path.GetFileName(asset.Path)} " +
                         $"pos=({p.Position.X:0.0},{p.Position.Z:0.0}) centerDist={centerDistance:0.00} " +
                         $"radius={radius:0.00} required={required:0.00} scale={p.Scale:0.00} " +
                         $"fastDist={_proximity.Distance(p.Position):0.00}");
            return false;
        }

        private readonly Dictionary<TrackTheme,ShaderMaterial> _stone = new();
        private ShaderMaterial RockSurface(TrackTheme theme)
        {
            if (_stone.TryGetValue(theme,out var mat)) return mat;
            mat = SurfaceMaterials.CreateMountainMaterial(GameData.Style(theme));
            mat.SetShaderParameter("detail_scale",.27f);
            mat.SetShaderParameter("snow_amount",theme == TrackTheme.Alpine ? .22f : 0f);
            return _stone[theme] = mat;
        }

        private static bool HasTexturedSurface(Mesh mesh)
        {
            for (int surface = 0; surface < mesh.GetSurfaceCount(); surface++)
                if (mesh.SurfaceGetMaterial(surface) is BaseMaterial3D { AlbedoTexture: not null })
                    return true;
            return false;
        }

        private static bool IsRock(string path) => path.Contains("/rocks/", StringComparison.OrdinalIgnoreCase)
            || path.Contains("/scans/boulder_") || path.Contains("/scans/rock_boulder_");

        private static bool IsStreetTreeAsset(string path)
        {
            return path.Contains("/fir_sapling", StringComparison.OrdinalIgnoreCase)
                   || path.Contains("/pine_sapling", StringComparison.OrdinalIgnoreCase)
                   || path.Contains("/island_tree", StringComparison.OrdinalIgnoreCase)
                   || path.Contains("/quiver_tree", StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>资产与分层规格审计；返回缺文件数量与规格概要，供正式自检接入。</summary>
    public static string AuditSpecs()
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        int specs = 0;
        int missing = 0;
        foreach (MidgroundLayerSpec spec in DuneLayers)
        {
            specs++;
            seen.Add(spec.AssetPath);
        }
        foreach (MidgroundClusterSpec spec in DuneClusters)
        {
            specs++;
            seen.Add(spec.AssetPath);
        }
        foreach (MidgroundLayerSpec spec in AlpineLayers)
        {
            specs++;
            seen.Add(spec.AssetPath);
        }
        foreach (MidgroundLayerSpec spec in RedwoodLayers)
        {
            specs++;
            seen.Add(spec.AssetPath);
        }
        foreach (string path in seen)
        {
            if (!RuntimeAssets.Exists(path)) missing++;
        }
        return $"specs={specs} uniqueAssets={seen.Count} missing={missing}";
    }
}
