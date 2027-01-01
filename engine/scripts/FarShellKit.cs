using Godot;
using System;
using System.Collections.Generic;
using System.Diagnostics;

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
/// 完整扫描高模组成的远景闭环层：树木、灌木型旱生树和岩台全部来自 Poly Haven 扫描网格，
/// 运行期从同一高精度源网格生成不少于 1 万面的几何 LOD，并按 240–1000 米空间格、
/// 分距离带使用 MultiMesh 渲染。不存在程序化锥树、低模岩台或纸片替身。
/// </summary>
public static class FarShellKit
{
    private enum FarAssetId
    {
        Fir,
        Pine,
        IslandTree,
        QuiverTree,
        CliffMesa,
        RockFace,
        ScatterRocks,
    }

    private enum FarShellKind
    {
        Tree,
        Rock,
    }

    private sealed class FarPart
    {
        public readonly Mesh?[] Lods = new Mesh?[5];
        public readonly int[] LodTriangles = new int[5];
        public Transform3D Local;
        public Material? MaterialOverride;
    }

    private sealed class FarVariant
    {
        public readonly List<FarPart> Parts = new();
        public Aabb Bounds;
        public bool HasBounds;
        public int FullTriangles;
    }

    private sealed class FarAsset
    {
        public FarAssetId Id;
        public string Path = "";
        public FarShellKind Kind;
        public readonly List<FarVariant> Variants = new();
    }

    private sealed class Placement
    {
        public FarAsset Asset = null!;
        public int VariantIndex;
        public Vector3 Position;
        public float Yaw;
        public float Height;
        public float Aspect = 1f;
        public FarShellKind Kind;
        public TrackTheme Theme;
    }

    private readonly record struct FarTier(
        int Level, float CellSize, float Begin, float End, float BeginMargin, float EndMargin);

    private static readonly FarTier[] TreeTiers =
    {
        new(3, 360f, 0f, 780f, 0f, 0f),
        new(4, 360f, 780f, 1550f, 0f, 0f),
    };

    private static readonly FarTier[] RockTiers =
    {
        new(3, 400f, 0f, 950f, 0f, 0f),
        new(4, 400f, 950f, 1850f, 0f, 0f),
    };

    private static readonly Dictionary<FarAssetId, FarAsset?> AssetCache = new();
    private static int _openRockLodsRejected;
    private const string NatureRoot = "res://assets/nature/";

    public static FarShellStats Build(
        Node3D parent,
        TrackRoute route,
        TrackDef def,
        Func<float, ThemeStyle> styleAt,
        Func<Vector3, float> minRouteDist)
    {
        _ = styleAt;
        var stats = new FarShellStats();
        foreach (string _ in BuildStages(parent, route, def, styleAt, minRouteDist, stats)) { }
        return stats;
    }

    public static IEnumerable<string> BuildStages(
        Node3D parent,
        TrackRoute route,
        TrackDef def,
        Func<float, ThemeStyle> styleAt,
        Func<Vector3, float> minRouteDist,
        FarShellStats stats)
    {
        _ = styleAt;
        var placements = new List<Placement>();
        int zoneCount = route.ZoneThemes.Length;
        for (int zone = 0; zone < zoneCount; zone++)
        {
            TrackTheme theme = route.ZoneThemes[zone];
            float s0 = route.ZoneStart(zone) + 8f;
            float s1 = route.ZoneEnd(zone) - 8f;
            int salt = def.Seed + zone * 977 + (int)theme * 71;
            if (theme == TrackTheme.City && !def.IsEndless)
            {
                // 云湾都会外圈用真实高模岛树/冷杉形成远山林带，遮住天际线塔楼之间的远向缺口。
                PlaceHorizonTreeWall(route, theme, s0, s1, salt ^ 0x3D19, minRouteDist, placements);
                PlaceHorizonGrid(route, TrackTheme.Redwood, salt ^ 0x2F53, minRouteDist, placements, s0, s1);
            }
            else if (theme == TrackTheme.Alpine || theme == TrackTheme.Redwood)
            {
                PlaceTreeBelt(route, theme, s0, s1, salt, minRouteDist, placements);
                PlaceHorizonTreeWall(route, theme, s0, s1, salt ^ 0x4F3A, minRouteDist, placements);
                if (theme == TrackTheme.Alpine)
                    PlaceAlpineRockOutcrops(route, s0, s1, salt ^ 0x2C71, minRouteDist, placements);
                PlaceHorizonGrid(route, theme, salt ^ 0x6D2B, minRouteDist, placements, s0, s1);
            }
            else if (theme == TrackTheme.Dune)
            {
                PlaceMesaBelt(route, theme, s0, s1, salt, minRouteDist, placements);
                PlaceDuneTreeBelt(route, s0, s1, salt, minRouteDist, placements);
            }
            stats.Themes++;
            yield return $"远景分区 {zone + 1}";
        }
        if (!def.IsEndless && def.Theme == TrackTheme.Dune)
            PlaceBasinMesas(route, def.Seed ^ 0x5D17, minRouteDist, placements);
        foreach (string step in CommitStages(parent, placements, stats)) yield return step;
        GD.Print($"[FarShellKit] high-poly far shell {stats.Summary}");
    }

    private static void PlaceTreeBelt(
        TrackRoute route, TrackTheme theme, float s0, float s1, int seed,
        Func<Vector3, float> minRouteDist, List<Placement> output)
    {
        var rng = new System.Random(seed);
        float step = theme == TrackTheme.Redwood ? 22f : 18f;
        for (float baseS = s0; baseS < s1; baseS += step)
        for (int side = -1; side <= 1; side += 2)
        {
            if (rng.NextDouble() > 0.80) continue;
            float lat = 122f + Mathf.Pow((float)rng.NextDouble(), 0.78f) * 250f;
            lat = Mathf.Min(lat, 360f);
            float rawS = Mathf.Clamp(baseS + ((float)rng.NextDouble() - 0.5f) * step * 1.15f, s0, s1);
            Vector3 pos = SceneLayerPolicy.GroundPointForFarShell(route, rawS, side, lat);
            if (minRouteDist(pos) < route.HalfWidth + 102f) continue;
            float roll = (float)rng.NextDouble();
            FarAssetId assetId;
            float height;
            float aspect;
            if (theme == TrackTheme.Redwood)
            {
                if (roll < 0.74f)
                {
                    assetId = FarAssetId.Fir;
                    height = 34f + (float)rng.NextDouble() * 25f;
                    aspect = 1.02f + (float)rng.NextDouble() * 0.30f;
                }
                else if (roll < 0.90f)
                {
                    assetId = FarAssetId.IslandTree;
                    height = 21f + (float)rng.NextDouble() * 15f;
                    aspect = 1.02f + (float)rng.NextDouble() * 0.30f;
                }
                else
                {
                    assetId = FarAssetId.Pine;
                    height = 24f + (float)rng.NextDouble() * 20f;
                    aspect = 0.96f + (float)rng.NextDouble() * 0.28f;
                }
            }
            else
            {
                if (roll < 0.72f)
                {
                    assetId = FarAssetId.Fir;
                    height = 17f + (float)rng.NextDouble() * 18f;
                    aspect = 0.86f + (float)rng.NextDouble() * 0.28f;
                }
                else
                {
                    assetId = FarAssetId.Pine;
                    height = 13f + (float)rng.NextDouble() * 15f;
                    aspect = 0.90f + (float)rng.NextDouble() * 0.28f;
                }
            }
            AddPlacement(output, assetId, FarShellKind.Tree, theme, pos + Vector3.Up * 0.05f,
                (float)rng.NextDouble() * Mathf.Tau, height, aspect, rng);
        }
    }

    private static void PlaceHorizonTreeWall(
        TrackRoute route, TrackTheme theme, float s0, float s1, int seed,
        Func<Vector3, float> minRouteDist, List<Placement> output)
    {
        var rng = new System.Random(seed);
        float step = theme == TrackTheme.Redwood ? 32f : 26f;
        float safetyLat = route.HalfWidth + 70f;
        for (float baseS = s0; baseS < s1; baseS += step)
        for (int side = -1; side <= 1; side += 2)
        {
            if (rng.NextDouble() > 0.88) continue;
            float lat = 368f + Mathf.Pow((float)rng.NextDouble(), 0.88f) * 520f;
            float rawS = Mathf.Clamp(baseS + ((float)rng.NextDouble() - 0.5f) * step * 1.18f, s0, s1);
            Vector3 pos = SceneLayerPolicy.GroundPointForFarShell(route, rawS, side, lat);
            if (minRouteDist(pos) < safetyLat) continue;
            float roll = (float)rng.NextDouble();
            FarAssetId assetId;
            float height;
            float aspect;
            if (theme == TrackTheme.Redwood)
            {
                if (roll < 0.62f)
                {
                    assetId = FarAssetId.Fir;
                    height = 42f + (float)rng.NextDouble() * 28f;
                    aspect = 1.04f + (float)rng.NextDouble() * 0.30f;
                }
                else if (roll < 0.84f)
                {
                    assetId = FarAssetId.IslandTree;
                    height = 27f + (float)rng.NextDouble() * 18f;
                    aspect = 1.02f + (float)rng.NextDouble() * 0.32f;
                }
                else
                {
                    assetId = FarAssetId.Pine;
                    height = 33f + (float)rng.NextDouble() * 22f;
                    aspect = 0.98f + (float)rng.NextDouble() * 0.28f;
                }
            }
            else
            {
                if (roll < 0.68f)
                {
                    assetId = FarAssetId.Fir;
                    height = 30f + (float)rng.NextDouble() * 24f;
                    aspect = 0.92f + (float)rng.NextDouble() * 0.30f;
                }
                else
                {
                    assetId = FarAssetId.Pine;
                    height = 24f + (float)rng.NextDouble() * 20f;
                    aspect = 0.94f + (float)rng.NextDouble() * 0.32f;
                }
            }
            AddPlacement(output, assetId, FarShellKind.Tree, theme, pos + Vector3.Up * 0.02f,
                (float)rng.NextDouble() * Mathf.Tau, height, aspect, rng);
        }
    }

    private static void PlaceAlpineRockOutcrops(
        TrackRoute route, float s0, float s1, int seed,
        Func<Vector3, float> minRouteDist, List<Placement> output)
    {
        var rng = new System.Random(seed);
        const float step = 92f;
        float safetyLat = route.HalfWidth + 150f;
        for (float baseS = s0; baseS < s1; baseS += step)
        for (int side = -1; side <= 1; side += 2)
        {
            if (rng.NextDouble() > 0.82) continue;
            float lat = 430f + Mathf.Pow((float)rng.NextDouble(), 0.86f) * 500f;
            float rawS = Mathf.Clamp(baseS + ((float)rng.NextDouble() - 0.5f) * step * 1.25f, s0, s1);
            Vector3 pos = SceneLayerPolicy.GroundPointForFarShell(route, rawS, side, lat);
            if (minRouteDist(pos) < safetyLat) continue;
            float roll = (float)rng.NextDouble();
            FarAssetId assetId;
            float height;
            float aspect;
            if (roll < 0.62f)
            {
                assetId = FarAssetId.CliffMesa;
                height = 32f + (float)rng.NextDouble() * 44f;
                aspect = 0.98f + (float)rng.NextDouble() * 0.38f;
            }
            else if (roll < 0.86f)
            {
                assetId = FarAssetId.RockFace;
                height = 20f + (float)rng.NextDouble() * 30f;
                aspect = 1.02f + (float)rng.NextDouble() * 0.42f;
            }
            else
            {
                assetId = FarAssetId.ScatterRocks;
                height = 14f + (float)rng.NextDouble() * 18f;
                aspect = 1.08f + (float)rng.NextDouble() * 0.52f;
            }
            AddPlacement(output, assetId, FarShellKind.Rock, TrackTheme.Alpine, pos - Vector3.Up * 0.18f,
                (float)rng.NextDouble() * Mathf.Tau, height, aspect, rng);
        }
    }

    private static void PlaceHorizonGrid(
        TrackRoute route, TrackTheme theme, int seed,
        Func<Vector3, float> minRouteDist, List<Placement> output, float s0 = 0f, float s1 = -1f)
    {
        if (route.Samples.Length == 0) return;
        int first = 0;
        int last = route.Samples.Length - 1;
        if (s1 > s0)
        {
            first = Mathf.Clamp(Mathf.FloorToInt(s0 / route.Ds), 0, route.Samples.Length - 1);
            last = Mathf.Clamp(Mathf.CeilToInt(s1 / route.Ds), 0, route.Samples.Length - 1);
        }
        float minX = float.MaxValue, maxX = float.MinValue;
        float minZ = float.MaxValue, maxZ = float.MinValue;
        for (int i = first; i <= last; i++)
        {
            RouteSample sample = route.Samples[i];
            minX = Mathf.Min(minX, sample.Pos.X);
            maxX = Mathf.Max(maxX, sample.Pos.X);
            minZ = Mathf.Min(minZ, sample.Pos.Z);
            maxZ = Mathf.Max(maxZ, sample.Pos.Z);
        }
        var rng = new System.Random(seed);
        const float margin = 480f;
        float treeSpacing = theme == TrackTheme.Redwood ? 250f : 230f;
        float treeSafety = route.HalfWidth + 68f;
        for (float x = minX - margin; x <= maxX + margin; x += treeSpacing)
        for (float z = minZ - margin; z <= maxZ + margin; z += treeSpacing)
        {
            if (rng.NextDouble() > 0.70) continue;
            var pos = new Vector3(
                x + ((float)rng.NextDouble() - 0.5f) * treeSpacing * 0.72f,
                0f,
                z + ((float)rng.NextDouble() - 0.5f) * treeSpacing * 0.72f);
            if (minRouteDist(pos) < treeSafety) continue;
            if (route.Def.IsEndless && !NearRouteDomain(route, pos, s0, s1)) continue;
            pos.Y = GridGroundY(route, pos);
            float roll = (float)rng.NextDouble();
            FarAssetId assetId;
            float height;
            float aspect;
            if (theme == TrackTheme.Redwood)
            {
                if (roll < 0.64f)
                {
                    assetId = FarAssetId.Fir;
                    height = 38f + (float)rng.NextDouble() * 28f;
                    aspect = 1.0f + (float)rng.NextDouble() * 0.32f;
                }
                else if (roll < 0.86f)
                {
                    assetId = FarAssetId.IslandTree;
                    height = 26f + (float)rng.NextDouble() * 16f;
                    aspect = 1.0f + (float)rng.NextDouble() * 0.34f;
                }
                else
                {
                    assetId = FarAssetId.Pine;
                    height = 30f + (float)rng.NextDouble() * 22f;
                    aspect = 0.96f + (float)rng.NextDouble() * 0.30f;
                }
            }
            else
            {
                if (roll < 0.70f)
                {
                    assetId = FarAssetId.Fir;
                    height = 28f + (float)rng.NextDouble() * 24f;
                    aspect = 0.92f + (float)rng.NextDouble() * 0.32f;
                }
                else
                {
                    assetId = FarAssetId.Pine;
                    height = 23f + (float)rng.NextDouble() * 20f;
                    aspect = 0.94f + (float)rng.NextDouble() * 0.34f;
                }
            }
            AddPlacement(output, assetId, FarShellKind.Tree, theme, pos,
                (float)rng.NextDouble() * Mathf.Tau, height, aspect, rng);
        }

        if (theme != TrackTheme.Alpine) return;
        const float rockSpacing = 300f;
        float rockSafety = route.HalfWidth + 165f;
        for (float x = minX - margin; x <= maxX + margin; x += rockSpacing)
        for (float z = minZ - margin; z <= maxZ + margin; z += rockSpacing)
        {
            if (rng.NextDouble() > 0.34) continue;
            var pos = new Vector3(
                x + ((float)rng.NextDouble() - 0.5f) * rockSpacing * 0.65f,
                0f,
                z + ((float)rng.NextDouble() - 0.5f) * rockSpacing * 0.65f);
            if (minRouteDist(pos) < rockSafety) continue;
            if (route.Def.IsEndless && !NearRouteDomain(route, pos, s0, s1)) continue;
            pos.Y = GridGroundY(route, pos);
            FarAssetId assetId = rng.NextDouble() < 0.68 ? FarAssetId.CliffMesa : FarAssetId.RockFace;
            float height = 34f + (float)rng.NextDouble() * 36f;
            float aspect = 0.98f + (float)rng.NextDouble() * 0.36f;
            AddPlacement(output, assetId, FarShellKind.Rock, TrackTheme.Alpine, pos,
                (float)rng.NextDouble() * Mathf.Tau, height, aspect, rng);
        }
    }

    private static bool NearRouteDomain(TrackRoute route, Vector3 pos, float s0, float s1)
    {
        int step = Mathf.Max(1, route.Samples.Length / 900);
        int best = 0;
        float bestD = float.MaxValue;
        for (int i = 0; i < route.Samples.Length; i += step)
        {
            float dx = route.Samples[i].Pos.X - pos.X;
            float dz = route.Samples[i].Pos.Z - pos.Z;
            float d = dx * dx + dz * dz;
            if (d < bestD)
            {
                bestD = d;
                best = i;
            }
        }
        float s = route.Samples[best].S;
        return s >= s0 - 32f && s <= s1 + 32f;
    }

    private static float GridGroundY(TrackRoute route, Vector3 pos)
    {
        int step = Mathf.Max(1, route.Samples.Length / 900);
        int best = 0;
        float bestD = float.MaxValue;
        for (int i = 0; i < route.Samples.Length; i += step)
        {
            float dx = route.Samples[i].Pos.X - pos.X;
            float dz = route.Samples[i].Pos.Z - pos.Z;
            float d = dx * dx + dz * dz;
            if (d < bestD)
            {
                bestD = d;
                best = i;
            }
        }
        RouteSample sample = route.Samples[best];
        float beyond = Mathf.Sqrt(bestD) - route.HalfWidth;
        float f = Mathf.Clamp((beyond - 3.2f) / 92.8f, 0f, 1f);
        float ease = f * f * (3f - 2f * f);
        return sample.Pos.Y - 0.06f + (-7.5f + 0.06f - sample.Pos.Y) * ease;
    }

    private static void PlaceDuneTreeBelt(
        TrackRoute route, float s0, float s1, int seed,
        Func<Vector3, float> minRouteDist, List<Placement> output)
    {
        var rng = new System.Random(seed ^ 0x71C3);
        float step = route.Def.IsEndless ? 54f : 92f;
        for (float baseS = s0; baseS < s1; baseS += step)
        for (int side = -1; side <= 1; side += 2)
        {
            if (rng.NextDouble() > 0.40) continue;
            float maxLat = route.Def.IsEndless ? 310f : 430f;
            float lat = 116f + Mathf.Pow((float)rng.NextDouble(), 0.84f) * (maxLat - 116f);
            float rawS = Mathf.Clamp(baseS + ((float)rng.NextDouble() - 0.5f) * step * 1.25f, s0, s1);
            Vector3 pos = SceneLayerPolicy.GroundPointForFarShell(route, rawS, side, lat);
            if (minRouteDist(pos) < route.HalfWidth + 96f) continue;
            float height = 8.5f + (float)rng.NextDouble() * 7.5f;
            float aspect = 0.88f + (float)rng.NextDouble() * 0.34f;
            AddPlacement(output, FarAssetId.QuiverTree, FarShellKind.Tree, TrackTheme.Dune,
                pos + Vector3.Up * 0.02f, (float)rng.NextDouble() * Mathf.Tau, height, aspect, rng);
        }
    }

    private static void PlaceMesaBelt(
        TrackRoute route, TrackTheme theme, float s0, float s1, int seed,
        Func<Vector3, float> minRouteDist, List<Placement> output)
    {
        var rng = new System.Random(seed);
        const float step = 80f;
        bool endless = route.Def.IsEndless;
        for (float baseS = s0; baseS < s1; baseS += step)
        for (int side = -1; side <= 1; side += 2)
        {
            if (rng.NextDouble() > 0.84) continue;
            float baseLat = endless ? 176f : 320f;
            float lat = baseLat + (float)rng.NextDouble() * (endless ? 244f : 350f);
            lat = Mathf.Min(lat, endless ? 420f : 670f);
            float rawS = Mathf.Clamp(baseS + ((float)rng.NextDouble() - 0.5f) * step * 1.3f, s0, s1);
            Vector3 pos = SceneLayerPolicy.GroundPointForFarShell(route, rawS, side, lat);
            if (minRouteDist(pos) < route.HalfWidth + 112f) continue;
            float roll = (float)rng.NextDouble();
            FarAssetId assetId;
            float height;
            float aspect;
            if (roll < 0.68f)
            {
                assetId = FarAssetId.CliffMesa;
                height = (endless ? 15f : 22f) + (float)rng.NextDouble() * (endless ? 24f : 34f);
                aspect = 0.94f + (float)rng.NextDouble() * 0.34f;
            }
            else if (roll < 0.86f)
            {
                assetId = FarAssetId.RockFace;
                height = (endless ? 10f : 13f) + (float)rng.NextDouble() * (endless ? 15f : 21f);
                aspect = 0.98f + (float)rng.NextDouble() * 0.40f;
            }
            else
            {
                assetId = FarAssetId.ScatterRocks;
                height = 8f + (float)rng.NextDouble() * 14f;
                aspect = 1.05f + (float)rng.NextDouble() * 0.55f;
            }
            AddPlacement(output, assetId, FarShellKind.Rock, theme, pos - Vector3.Up * 0.18f,
                (float)rng.NextDouble() * Mathf.Tau, height, aspect, rng);
        }
    }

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
        const float margin = 440f;
        for (float x = minX - margin; x <= maxX + margin; x += spacing)
        for (float z = minZ - margin; z <= maxZ + margin; z += spacing)
        {
            float px = x + ((float)rng.NextDouble() - 0.5f) * spacing * 0.62f;
            float pz = z + ((float)rng.NextDouble() - 0.5f) * spacing * 0.62f;
            Vector3 pos = new(px, -7.68f, pz);
            if (minRouteDist(pos) < route.HalfWidth + 128f) continue;
            if (rng.NextDouble() > 0.90) continue;
            float roll = (float)rng.NextDouble();
            FarAssetId assetId;
            float height;
            float aspect;
            if (roll < 0.58f)
            {
                assetId = FarAssetId.CliffMesa;
                height = 22f + (float)rng.NextDouble() * 34f;
                aspect = 0.96f + (float)rng.NextDouble() * 0.38f;
            }
            else if (roll < 0.80f)
            {
                assetId = FarAssetId.ScatterRocks;
                height = 13f + (float)rng.NextDouble() * 18f;
                aspect = 1.15f + (float)rng.NextDouble() * 0.70f;
            }
            else
            {
                assetId = FarAssetId.RockFace;
                height = 15f + (float)rng.NextDouble() * 22f;
                aspect = 1.05f + (float)rng.NextDouble() * 0.48f;
            }
            AddPlacement(output, assetId, FarShellKind.Rock, TrackTheme.Dune, pos,
                (float)rng.NextDouble() * Mathf.Tau, height, aspect, rng);
        }
    }

    private static void AddPlacement(
        List<Placement> output, FarAssetId assetId, FarShellKind kind, TrackTheme theme,
        Vector3 position, float yaw, float height, float aspect, System.Random rng)
    {
        if (!AssetCache.TryGetValue(assetId, out FarAsset? asset))
        {
            EnsureAssets(assetId);
            asset = AssetCache[assetId];
        }
        if (asset == null || asset.Variants.Count == 0) return;
        // 联机节能档只轻度抽稀远景带，仍保留完整 2.3km 轮廓闭环与所有主题。
        float density = RenderQuality.FarDensityScale;
        if (density < 0.999f && rng.NextDouble() > density) return;
        // Avoid exposing the closed underside of photogrammetry cliffs above ground.
        if (kind == FarShellKind.Rock)
        {
            height = Mathf.Min(height * .54f, theme == TrackTheme.Dune ? 16f : 9f);
            aspect = Mathf.Min(aspect, 1.10f);
            position.Y -= height * .29f;
        }
        output.Add(new Placement
        {
            Asset = asset,
            VariantIndex = rng.Next(asset.Variants.Count),
            Position = position,
            Yaw = yaw,
            Height = height,
            Aspect = aspect,
            Kind = kind,
            Theme = theme,
        });
    }

    private static IEnumerable<string> CommitStages(Node3D parent, List<Placement> placements, FarShellStats stats)
    {
        if (placements.Count == 0) yield break;
        var buckets = new Dictionary<(FarAssetId AssetId, int Variant, FarShellKind Kind), List<Placement>>();
        foreach (Placement placement in placements)
        {
            var key = (placement.Asset.Id, placement.VariantIndex, placement.Kind);
            if (!buckets.TryGetValue(key, out List<Placement>? list))
                buckets[key] = list = new List<Placement>();
            list.Add(placement);
            stats.Instances++;
        }

        int serial = 0;
        int commitYield = 0;
        foreach (KeyValuePair<(FarAssetId AssetId, int Variant, FarShellKind Kind), List<Placement>> group in buckets)
        {
            FarAsset asset = group.Value[0].Asset;
            if (group.Key.Variant < 0 || group.Key.Variant >= asset.Variants.Count) continue;
            FarVariant variant = asset.Variants[group.Key.Variant];
            FarTier[] tiers = group.Key.Kind == FarShellKind.Tree ? TreeTiers : RockTiers;
            foreach (FarTier authored in tiers)
            {
                FarTier tier = RenderQuality.IsMultiplayerLite ? authored with { CellSize = 280f } : authored;
                var cells = new Dictionary<(int X, int Z), List<Placement>>();
                foreach (Placement placement in group.Value)
                {
                    var cell = (
                        Mathf.FloorToInt(placement.Position.X / tier.CellSize),
                        Mathf.FloorToInt(placement.Position.Z / tier.CellSize));
                    if (!cells.TryGetValue(cell, out List<Placement>? list))
                        cells[cell] = list = new List<Placement>();
                    list.Add(placement);
                }

                foreach (KeyValuePair<(int X, int Z), List<Placement>> cellEntry in cells)
                {
                    if (++commitYield % 80 == 0) yield return "远景分块提交";
                    List<Placement> list = cellEntry.Value;
                    Vector3 center = new(
                        (cellEntry.Key.X + 0.5f) * tier.CellSize,
                        -6f,
                        (cellEntry.Key.Z + 0.5f) * tier.CellSize);
                    string nodeName = $"FarShell_{asset.Id}_{tier.Level}_{cellEntry.Key.X}_{cellEntry.Key.Z}_{serial++}";
                    var chunkRoot = new Node3D
                    {
                        Name = nodeName,
                        Position = center,
                    };
                    float rangeEnd = tier.End + tier.EndMargin;
                    chunkRoot.SetMeta("apex_stream_chunk", true);
                    chunkRoot.SetMeta("apex_stream_center", center);
                    chunkRoot.SetMeta("apex_layer", "far");
                    chunkRoot.SetMeta("apex_preload_ahead", rangeEnd + SceneLayerPolicy.PrewarmMargin);
                    chunkRoot.SetMeta("apex_retain_behind", 320f);
                    chunkRoot.SetMeta("apex_preload_radius", Mathf.Clamp(rangeEnd * 0.8f, 380f, 1250f));
                    parent.AddChild(chunkRoot);
                    stats.Chunks++;

                    int chunkTriangles = 0;
                    foreach (FarPart part in variant.Parts)
                    {
                        Mesh? mesh = part.Lods[tier.Level] ?? part.Lods[4] ?? part.Lods[0];
                        if (mesh == null) continue;
                        Mesh boundsMesh = part.Lods[0] ?? mesh;
                        int partTriangles = part.LodTriangles[tier.Level] > 0
                            ? part.LodTriangles[tier.Level]
                            : CountMeshTriangles(mesh);
                        chunkTriangles += partTriangles;
                        var mm = new MultiMesh
                        {
                            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                            UseColors = false,
                            Mesh = mesh,
                            InstanceCount = list.Count,
                        };
                        Aabb localBounds = default;
                        bool hasBounds = false;
                        for (int i = 0; i < list.Count; i++)
                        {
                            Placement placement = list[i];
                            Transform3D world = BuildFitTransform(variant, placement) * part.Local;
                            var local = new Transform3D(world.Basis, world.Origin - center);
                            mm.SetInstanceTransform(i, local);
                            // 同一空间格的两档 LOD 必须共用源网格包围盒，切换距离才会在同一帧精确交接。
                            Aabb instanceBounds = local * boundsMesh.GetAabb();
                            localBounds = hasBounds ? localBounds.Merge(instanceBounds) : instanceBounds;
                            hasBounds = true;
                        }
                        var instance = new MultiMeshInstance3D
                        {
                            Name = $"Part_{tier.Level}_{partTriangles}",
                            Multimesh = mm,
                            MaterialOverride = part.MaterialOverride,
                            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                            VisibilityRangeBegin = tier.Begin,
                            VisibilityRangeBeginMargin = tier.BeginMargin,
                            VisibilityRangeEnd = tier.End,
                            VisibilityRangeEndMargin = tier.EndMargin,
                            VisibilityRangeFadeMode = GeometryInstance3D.VisibilityRangeFadeModeEnum.Disabled,
                            ExtraCullMargin = RenderQuality.IsMultiplayerLite ? 8f : 80f,
                        };
                        if (hasBounds)
                        {
                            Aabb grown = localBounds.Grow(8f);
                            instance.CustomAabb = grown;
                            instance.SetMeta("apex_world_aabb",
                                new Aabb(grown.Position + center, grown.Size));
                        }
                        if (group.Key.Kind == FarShellKind.Rock)
                            instance.SetMeta("apex_rock_shell", true);
                        chunkRoot.AddChild(instance);
                    }
                    stats.Triangles += (long)chunkTriangles * list.Count;
                }
            }
        }
    }

    private static Transform3D BuildFitTransform(FarVariant variant, Placement placement)
    {
        Aabb bounds = variant.Bounds;
        float scaleY = placement.Height / Mathf.Max(0.001f, bounds.Size.Y);
        float scaleXZ = scaleY * placement.Aspect;
        Vector3 boundsCenter = bounds.Position + bounds.Size * 0.5f;
        var scale = new Vector3(scaleXZ, scaleY, scaleXZ);
        Basis rotation = new(Vector3.Up, placement.Yaw);
        Basis basis = rotation * Basis.FromScale(scale);
        var centerOffset = new Vector3(
            -boundsCenter.X * scale.X,
            -bounds.Position.Y * scale.Y,
            -boundsCenter.Z * scale.Z);
        Vector3 origin = placement.Position + rotation * centerOffset;
        return new Transform3D(basis, origin);
    }

    private static void EnsureAssets(FarAssetId? requested = null)
    {
        var sw = Stopwatch.StartNew();
        void LoadAsset(FarAssetId id, string path, FarShellKind kind)
        {
            if ((!requested.HasValue || requested == id) && !AssetCache.ContainsKey(id))
                FarShellKit.LoadAsset(id, path, kind);
        }
        LoadAsset(FarAssetId.Fir,
            NatureRoot + "plants/fir_sapling_medium/fir_sapling_medium_1k.gltf",
            FarShellKind.Tree);
        LoadAsset(FarAssetId.Pine,
            NatureRoot + "plants/pine_sapling_small/pine_sapling_small_1k.gltf",
            FarShellKind.Tree);
        LoadAsset(FarAssetId.IslandTree,
            NatureRoot + "plants/island_tree_02/island_tree_02_1k.gltf",
            FarShellKind.Tree);
        LoadAsset(FarAssetId.QuiverTree,
            NatureRoot + "plants/quiver_tree_02/quiver_tree_02_2k.gltf",
            FarShellKind.Tree);
        LoadAsset(FarAssetId.CliffMesa,
            NatureRoot + "scans/boulder_01/boulder_01_1k.gltf",
            FarShellKind.Rock);
        LoadAsset(FarAssetId.RockFace,
            NatureRoot + "scans/rock_boulder_dry/rock_boulder_dry_1k.gltf",
            FarShellKind.Rock);
        LoadAsset(FarAssetId.ScatterRocks,
            NatureRoot + "rocks/namaqualand_rocks_01/namaqualand_rocks_01_2k.gltf",
            FarShellKind.Rock);
        if (requested.HasValue) return;


        int variants = 0;
        int parts = 0;
        long fullTriangles = 0;
        long lodTriangles = 0;
        int minLod = int.MaxValue;
        foreach (FarAsset? asset in AssetCache.Values)
        {
            if (asset == null) continue;
            foreach (FarVariant variant in asset.Variants)
            {
                variants++;
                fullTriangles += variant.FullTriangles;
                foreach (FarPart part in variant.Parts)
                {
                    parts++;
                    for (int level = 2; level <= 4; level++)
                    {
                        int tris = part.LodTriangles[level];
                        if (tris <= 0) continue;
                        lodTriangles += tris;
                        minLod = Mathf.Min(minLod, tris);
                    }
                }
            }
        }
        GD.Print($"[FarShellKit] high-poly assets={AssetCache.Count} variants={variants} parts={parts} " +
                 $"fullTris={fullTriangles:N0} geometricLodTris={lodTriangles:N0} minLodTris={(minLod == int.MaxValue ? 0 : minLod):N0} " +
                 $"openRockLodsRejected={_openRockLodsRejected} impostors=0 load={sw.ElapsedMilliseconds}ms");
    }

    private static void LoadAsset(FarAssetId id, string resPath, FarShellKind kind)
    {
        Node3D? instance = RuntimeAssets.Instantiate(resPath);
        if (instance == null)
        {
            AssetCache[id] = null;
            throw new InvalidOperationException($"FarShellKit scanned asset missing: {resPath}");
        }

        var asset = new FarAsset { Id = id, Path = resPath, Kind = kind };
        var variantRoots = new List<Node3D>();
        foreach (Node child in instance.GetChildren())
        {
            if (child is Node3D n3 && ContainsMesh(n3)) variantRoots.Add(n3);
        }
        if (variantRoots.Count == 0 && ContainsMesh(instance)) variantRoots.Add(instance);

        int maxVariants = id == FarAssetId.ScatterRocks ? 2 : 1;
        foreach (Node3D variantRoot in variantRoots)
        {
            if (asset.Variants.Count >= maxVariants) break;
            var variant = new FarVariant();
            CollectParts(variantRoot, Transform3D.Identity, kind, variant.Parts);
            if (variant.Parts.Count == 0) continue;
            bool hasBounds = false;
            Aabb bounds = default;
            int tris = 0;
            foreach (FarPart part in variant.Parts)
            {
                Mesh source = part.Lods[0] ?? throw new InvalidOperationException($"{resPath}: missing source mesh");
                Aabb box = part.Local * source.GetAabb();
                bounds = hasBounds ? bounds.Merge(box) : box;
                hasBounds = true;
                tris += part.LodTriangles[0];
            }
            if (!hasBounds || bounds.Size.LengthSquared() < 1e-7f) continue;
            variant.Bounds = bounds;
            variant.HasBounds = true;
            variant.FullTriangles = tris;
            asset.Variants.Add(variant);
        }
        instance.Free();
        AssetCache[id] = asset.Variants.Count > 0 ? asset : null;
        if (asset.Variants.Count == 0)
            throw new InvalidOperationException($"FarShellKit scanned asset has no mesh: {resPath}");
    }

    private static bool ContainsMesh(Node node)
    {
        if (node is MeshInstance3D { Mesh: not null }) return true;
        foreach (Node child in node.GetChildren())
            if (ContainsMesh(child)) return true;
        return false;
    }

    private static void CollectParts(
        Node node, Transform3D parentTransform, FarShellKind kind, List<FarPart> output)
    {
        Transform3D local = node is Node3D n3 ? parentTransform * n3.Transform : parentTransform;
        if (node is MeshInstance3D { Mesh: not null } mi)
        {
            PrepareMaterials(mi, kind);
            Mesh source = mi.Mesh;
            int fullTris = CountMeshTriangles(source);
            var part = new FarPart
            {
                Local = local,
                MaterialOverride = mi.MaterialOverride is BaseMaterial3D overrideMaterial
                    ? TuneMaterial(overrideMaterial, kind)
                    : null,
            };
            part.Lods[0] = source;
            part.LodTriangles[0] = fullTris;
            BuildGeometricLods(source, part, kind == FarShellKind.Rock);
            if (part.LodTriangles[2] <= 0)
                throw new InvalidOperationException($"{mi.Name}: no high-poly geometry tier available");
            output.Add(part);
        }
        foreach (Node child in node.GetChildren())
            CollectParts(child, local, kind, output);
    }

    private static void PrepareMaterials(MeshInstance3D mi, FarShellKind kind)
    {
        Mesh mesh = mi.Mesh;
        for (int surface = 0; surface < mesh.GetSurfaceCount(); surface++)
        {
            Material? active = mi.GetActiveMaterial(surface);
            if (active is BaseMaterial3D baseMaterial)
                mesh.SurfaceSetMaterial(surface, TuneMaterial(baseMaterial, kind));
        }
    }

    private static BaseMaterial3D TuneMaterial(BaseMaterial3D baseMaterial, FarShellKind kind)
    {
        var material = baseMaterial.Duplicate() as BaseMaterial3D ?? baseMaterial;
        string name = material.ResourceName ?? string.Empty;
        material.TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic;
        if (kind == FarShellKind.Rock)
        {
            material.CullMode = BaseMaterial3D.CullModeEnum.Back;
            material.Roughness = Mathf.Max(0.86f, material.Roughness);
            material.Metallic = 0f;
            return material;
        }

        bool foliage = name.Contains("leav", StringComparison.OrdinalIgnoreCase)
                       || name.Contains("leaf", StringComparison.OrdinalIgnoreCase)
                       || name.Contains("twig", StringComparison.OrdinalIgnoreCase)
                       || name.Contains("needle", StringComparison.OrdinalIgnoreCase);
        material.CullMode = BaseMaterial3D.CullModeEnum.Disabled;
        if (foliage)
        {
            material.Transparency = BaseMaterial3D.TransparencyEnum.AlphaScissor;
            material.AlphaScissorThreshold = 0.28f;
            material.Roughness = 0.82f;
            material.Metallic = 0f;
            material.BacklightEnabled = true;
            material.Backlight = new Color(0.12f, 0.22f, 0.055f);
            material.AlbedoColor = new Color(0.80f, 0.97f, 0.73f, material.AlbedoColor.A);
        }
        else
        {
            material.Roughness = 0.93f;
            material.Metallic = 0f;
            material.AlbedoColor = new Color(
                Mathf.Min(1f, material.AlbedoColor.R * 0.96f),
                Mathf.Min(1f, material.AlbedoColor.G * 0.95f),
                Mathf.Min(1f, material.AlbedoColor.B * 0.92f),
                material.AlbedoColor.A);
        }
        return material;
    }

    private static void BuildGeometricLods(Mesh source, FarPart part, bool requireClosed)
    {
        int fullTriangles = part.LodTriangles[0];
        Mesh fallback = source;
        int fallbackTriangles = fullTriangles;
        if (fullTriangles < 10_000) return;
        ImporterMesh? importer = null;
        bool sourceClosed = !requireClosed || RockMeshAudit.Analyze(source).Closed;
        if (!sourceClosed)
            GD.PushError($"[FarShellKit] rock source mesh is not closed: {source.ResourceName}");
        if (sourceClosed)
        {
            try
            {
                importer = ImporterMesh.FromMesh(source);
                importer.GenerateLods(24f, 60f, new Godot.Collections.Array());
            }
            catch (Exception ex)
            {
                GD.PushWarning($"[FarShellKit] geometric LOD generation fallback for {source.ResourceName}: {ex.Message}");
                importer = null;
            }
        }

        var candidateCache = new Dictionary<int, (Mesh? Mesh, int Tris, bool Closed)>();
        int maxLods = 0;
        if (importer != null)
        {
            for (int s = 0; s < source.GetSurfaceCount(); s++)
                maxLods = Math.Max(maxLods, importer.GetSurfaceLodCount(s));
        }
        for (int li = 0; li < maxLods; li++)
        {
            Mesh? candidate = null;
            int tris = 0;
            bool closed = false;
            try
            {
                candidate = BuildExplicitLodMesh(source, importer!, li + 1, out tris);
                if (candidate != null && tris >= 10_000)
                    closed = !requireClosed || RockMeshAudit.Analyze(candidate).Closed;
            }
            catch (Exception ex)
            {
                GD.PushWarning($"[FarShellKit] LOD index {li} build failed for {source.ResourceName}: {ex.Message}");
                candidate = null;
            }
            candidateCache[li] = (candidate, tris, closed);
            if (candidate != null && !closed) _openRockLodsRejected++;
        }

        for (int level = 2; level <= 4; level++)
        {
            int bestTris = fallbackTriangles;
            Mesh? bestMesh = null;
            foreach (KeyValuePair<int, (Mesh? Mesh, int Tris, bool Closed)> kv in candidateCache)
            {
                if (!kv.Value.Closed || kv.Value.Mesh == null) continue;
                if (kv.Value.Tris < 10_000 || kv.Value.Tris >= bestTris) continue;
                bestTris = kv.Value.Tris;
                bestMesh = kv.Value.Mesh;
            }
            if (bestMesh != null)
            {
                fallback = bestMesh;
                fallbackTriangles = bestTris;
            }
            part.Lods[level] = fallback;
            part.LodTriangles[level] = fallbackTriangles;
        }
        if (requireClosed)
        {
            GD.Print($"[FarShellKit] solid rock {System.IO.Path.GetFileName(source.ResourceName)} " +
                     $"full={fullTriangles:N0} L2={part.LodTriangles[2]:N0} L3={part.LodTriangles[3]:N0} L4={part.LodTriangles[4]:N0}");
        }
    }

    private static ArrayMesh? BuildExplicitLodMesh(Mesh source, ImporterMesh importer, int level, out int triangles)
    {
        triangles = 0;
        int surfaceCount = source.GetSurfaceCount();
        if (surfaceCount <= 0 || importer.GetSurfaceCount() != surfaceCount) return null;
        var result = new ArrayMesh { ResourceName = $"{source.ResourceName}_FarLod{level}" };
        for (int s = 0; s < surfaceCount; s++)
        {
            Godot.Collections.Array src = source.SurfaceGetArrays(s);
            Variant vertexVar = src[(int)Mesh.ArrayType.Vertex];
            if (vertexVar.VariantType == Variant.Type.Nil) return null;
            Vector3[] sourceVertices = vertexVar.AsVector3Array();
            int oldCount = sourceVertices.Length;
            if (oldCount <= 0) return null;

            int lodCount = importer.GetSurfaceLodCount(s);
            if (lodCount <= 0) return null;
            int[] indices = importer.GetSurfaceLodIndices(s, Math.Min(level - 1, lodCount - 1));
            if (indices.Length == 0 || indices.Length % 3 != 0) return null;

            int[] remap = new int[oldCount];
            System.Array.Fill(remap, -1);
            int[] compactIndices = new int[indices.Length];
            int nextVertex = 0;
            for (int i = 0; i < indices.Length; i++)
            {
                int oldIndex = indices[i];
                if (oldIndex < 0 || oldIndex >= oldCount) return null;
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
            for (int channel = 0; channel < (int)Mesh.ArrayType.Max; channel++)
            {
                if (channel == (int)Mesh.ArrayType.Index) continue;
                CopyChannel(src, dst, (Mesh.ArrayType)channel, remap, nextVertex, oldCount);
            }
            dst[(int)Mesh.ArrayType.Index] = compactIndices;
            result.AddSurfaceFromArrays(importer.GetSurfacePrimitiveType(s), dst);
            result.SurfaceSetMaterial(s, source.SurfaceGetMaterial(s));
            string surfaceName = importer.GetSurfaceName(s);
            if (!string.IsNullOrEmpty(surfaceName)) result.SurfaceSetName(s, surfaceName);
            triangles += compactIndices.Length / 3;
        }
        return triangles >= 10_000 ? result : null;
    }

    private static void CopyChannel(
        Godot.Collections.Array src, Godot.Collections.Array dst,
        Mesh.ArrayType channel, int[] remap, int newCount, int oldCount)
    {
        Variant value = src[(int)channel];
        switch (value.VariantType)
        {
            case Variant.Type.Nil:
                return;
            case Variant.Type.PackedVector3Array:
            {
                Vector3[] source = value.AsVector3Array();
                if (source.Length != oldCount) return;
                var result = new Vector3[newCount];
                for (int i = 0; i < oldCount; i++)
                    if (remap[i] >= 0) result[remap[i]] = source[i];
                dst[(int)channel] = result;
                return;
            }
            case Variant.Type.PackedVector2Array:
            {
                Vector2[] source = value.AsVector2Array();
                if (source.Length != oldCount) return;
                var result = new Vector2[newCount];
                for (int i = 0; i < oldCount; i++)
                    if (remap[i] >= 0) result[remap[i]] = source[i];
                dst[(int)channel] = result;
                return;
            }
            case Variant.Type.PackedColorArray:
            {
                Color[] source = value.AsColorArray();
                if (source.Length != oldCount) return;
                var result = new Color[newCount];
                for (int i = 0; i < oldCount; i++)
                    if (remap[i] >= 0) result[remap[i]] = source[i];
                dst[(int)channel] = result;
                return;
            }
            case Variant.Type.PackedFloat32Array:
            {
                float[] source = value.AsFloat32Array();
                int stride = oldCount > 0 ? source.Length / oldCount : 0;
                if (stride <= 0 || source.Length != oldCount * stride) return;
                var result = new float[newCount * stride];
                for (int i = 0; i < oldCount; i++)
                    if (remap[i] >= 0) System.Array.Copy(source, i * stride, result, remap[i] * stride, stride);
                dst[(int)channel] = result;
                return;
            }
            case Variant.Type.PackedInt32Array:
            {
                int[] source = value.AsInt32Array();
                int stride = oldCount > 0 ? source.Length / oldCount : 0;
                if (stride <= 0 || source.Length != oldCount * stride) return;
                var result = new int[newCount * stride];
                for (int i = 0; i < oldCount; i++)
                    if (remap[i] >= 0) System.Array.Copy(source, i * stride, result, remap[i] * stride, stride);
                dst[(int)channel] = result;
                return;
            }
        }
    }

    private static int CountMeshTriangles(Mesh mesh)
    {
        int total = 0;
        for (int surface = 0; surface < mesh.GetSurfaceCount(); surface++)
        {
            Godot.Collections.Array arrays = mesh.SurfaceGetArrays(surface);
            Variant index = arrays[(int)Mesh.ArrayType.Index];
            Variant vertices = arrays[(int)Mesh.ArrayType.Vertex];
            total += index.VariantType != Variant.Type.Nil
                ? index.AsInt32Array().Length / 3
                : vertices.AsVector3Array().Length / 3;
        }
        return total;
    }

    public static string RunProbe()
    {
        EnsureAssets();
        int variants = 0;
        int belowThreshold = 0;
        int openRockLods = 0;
        long fullTriangles = 0;
        foreach (FarAsset? asset in AssetCache.Values)
        {
            if (asset == null) continue;
            foreach (FarVariant variant in asset.Variants)
            {
                variants++;
                fullTriangles += variant.FullTriangles;
                if (variant.FullTriangles < 10_000) belowThreshold++;
                foreach (FarPart part in variant.Parts)
                {
                    if (part.LodTriangles[4] < 10_000) belowThreshold++;
                    if (asset.Kind == FarShellKind.Rock)
                    {
                        for (int level = 2; level <= 4; level++)
                        {
                            if (part.Lods[level] is Mesh lod && !RockMeshAudit.Analyze(lod).Closed)
                                openRockLods++;
                        }
                    }
                }
            }
        }
        return $"FAR_SHELL_PROBE assets={AssetCache.Count} variants={variants} fullTris={fullTriangles:N0} " +
               $"proceduralGeometry=0 impostors=0 below10k={belowThreshold} " +
               $"openRockLods={openRockLods} rejectedRockLods={_openRockLodsRejected} " +
               $"{(belowThreshold == 0 && openRockLods == 0 ? "PASS" : "FAIL")}";
    }
}
