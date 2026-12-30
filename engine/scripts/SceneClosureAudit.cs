using Godot;
using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace ApexOverflowNative;

public sealed class SceneClosureReport
{
    public int Samples { get; internal set; }
    public int NearMisses { get; internal set; }
    public int MidMisses { get; internal set; }
    public int FarMisses { get; internal set; }
    public int GeometryNodes { get; internal set; }
    public int RockSurfaces { get; internal set; }
    public int OneSidedRockSurfaces { get; internal set; }
    public int RockMeshCount { get; internal set; }
    public int OpenRockMeshes { get; internal set; }
    public int RockBoundaryEdges { get; internal set; }
    public int RockNonManifoldEdges { get; internal set; }
    public int RockInconsistentEdges { get; internal set; }
    public int RockDegenerateTriangles { get; internal set; }
    public int StreamChunks { get; internal set; }
    public int RangeCulledGeometry { get; internal set; }
    public int UnmanagedRangeGeometry { get; internal set; }
    public int StreamingWindowViolations { get; internal set; }
    public int RouteAuditedInstances { get; internal set; }
    public int RouteIntrusions { get; internal set; }
    public int RouteCandidates { get; internal set; }
    public int RouteVertexScans { get; internal set; }
    public long RouteVerticesTested { get; internal set; }
    public long RouteAuditMs { get; internal set; }
    public int CityCorridorViolations { get; internal set; }
    public int StreetTrees { get; internal set; }
    public int StreetTreeSamplesCovered { get; internal set; }
    public int StreetTreeSamples { get; internal set; } = 36;
    public float StreetTreeMaxGap { get; internal set; }
    public float MinNearForward { get; internal set; }
    public float MinMidForward { get; internal set; }
    public float MinFarForward { get; internal set; }
    public bool Closed =>
        NearMisses == 0 && MidMisses == 0 && FarMisses == 0 &&
        OpenRockMeshes == 0 && RockBoundaryEdges == 0 &&
        RockNonManifoldEdges == 0 && RockInconsistentEdges == 0 &&
        OneSidedRockSurfaces == 0 && UnmanagedRangeGeometry == 0 &&
        StreamingWindowViolations == 0 && RouteIntrusions == 0 &&
        CityCorridorViolations == 0 &&
        StreetTrees > 0 && StreetTreeSamplesCovered == StreetTreeSamples;
    public string Summary =>
        $"samples={Samples} nearMiss={NearMisses} midMiss={MidMisses} farMiss={FarMisses} " +
        $"minForward={MinNearForward:P0}/{MinMidForward:P0}/{MinFarForward:P0} " +
        $"geometry={GeometryNodes} rockSurfaces={RockSurfaces} rockMeshes={RockMeshCount} " +
        $"openRockShells={OpenRockMeshes} rockBoundary={RockBoundaryEdges} " +
        $"rockNonManifold={RockNonManifoldEdges} rockInconsistent={RockInconsistentEdges} " +
        $"rockDegenerate={RockDegenerateTriangles} oneSidedRock={OneSidedRockSurfaces} " +
        $"streamChunks={StreamChunks} rangeGeometry={RangeCulledGeometry} " +
        $"unmanagedRange={UnmanagedRangeGeometry} windowViolations={StreamingWindowViolations} " +
        $"routeAudited={RouteAuditedInstances} routeIntrusions={RouteIntrusions} " +
        $"routeCandidates={RouteCandidates} routeVertexScans={RouteVertexScans} routeAuditMs={RouteAuditMs} " +
        $"cityCorridor={CityCorridorViolations} " +
        $"streetTrees={StreetTrees} streetTreeCoverage={StreetTreeSamplesCovered}/{StreetTreeSamples} " +
        $"streetTreeMaxGap={StreetTreeMaxGap:0}m";
}

internal sealed class RouteAuditStats
{
    public int Candidates;
    public int VertexScans;
    public long Vertices;
    public readonly Stopwatch VertexClock = new();
}

internal sealed class MeshAuditCache
{
    public readonly List<Vector3[]> Surfaces = new();
    public readonly List<Aabb> SurfaceBounds = new();
    public readonly List<MeshAuditCell[]> SurfaceCells = new();
}

internal sealed class MeshAuditCell
{
    public Aabb Bounds;
    public int[] Indices = Array.Empty<int>();
}

/// <summary>
/// 全图渲染闭环审计。除了检查单面岩石与流式预热覆盖，还在每条路线的 36 个相机采样点
/// 上，把前向 ±60° 分成 24 个 5° 扇区，分别验证近/中/远三层的实际几何覆盖。
/// 道路和整张地面属于连续基底，不能拿来冒充景观覆盖。
/// </summary>
public static class SceneClosureAudit
{
    private const int SampleCount = 36;
    private const int SectorCount = 24;
    private const float ConeHalfDegrees = 60f;
    private const float SectorDegrees = ConeHalfDegrees * 2f / SectorCount;
    private const float VehicleClearanceHeight = 4.2f;

    private static readonly string[] GlobalBaseNames =
    {
        "RoadSurface", "RoadMarkings", "HarbourPaint_", "RoadHistory", "RoadShoulders", "RoadCurbs", "GuardRails",
        "RoadEdgeWarm", "RoadEdgeCool", "DuneHills", "DuneSand", "DistantGround", "GroundPlane",
        "Terrain", "RoadsideTerrain",
    };

    private static readonly string[] RouteAuditSkipPrefixes =
    {
        "JumpRamps", "SpeedPads", "Tunnel_", "DistantSkyline", "DistantWindows", "DistantArchitectural",
        "AlpineDemRange", "RedwoodDemRange", "DuneDemRange", "StartGridChecker",
    };

    public static SceneClosureReport Run(Node3D world, TrackRoute route)
    {
        var report = new SceneClosureReport();
        var stage = Stopwatch.StartNew();
        var boxes = new List<Aabb>(32768);
        var auditedRockMeshes = new HashSet<ulong>();
        WalkGeometry(world, boxes, report, false, auditedRockMeshes);
        GD.Print($"[SceneClosureAudit] stage=bounds ms={stage.ElapsedMilliseconds} nodes={boxes.Count}");
        stage.Restart();
        report.GeometryNodes = boxes.Count;
        AuditStreaming(world, report, false);
        GD.Print($"[SceneClosureAudit] stage=streaming ms={stage.ElapsedMilliseconds} chunks={report.StreamChunks}");
        stage.Restart();
        AuditRouteClearance(world, route, report);
        GD.Print($"[SceneClosureAudit] stage=clearance ms={stage.ElapsedMilliseconds} routeAudited={report.RouteAuditedInstances}");
        report.Samples = SampleCount;
        report.MinNearForward = 1f;
        report.MinMidForward = 1f;
        report.MinFarForward = 1f;

        for (int i = 0; i < SampleCount; i++)
        {
            float s = (i + 0.5f) / SampleCount * route.Length;
            int idx = Mathf.Clamp(Mathf.RoundToInt(s / route.Ds), 0, route.Samples.Length - 1);
            RouteSample sample = route.Samples[idx];
            Vector3 forward = new(sample.Tan.X, 0f, sample.Tan.Z);
            forward = forward.LengthSquared() > 1e-7f ? forward.Normalized() : Vector3.Back;
            Vector3 right = new(forward.Z, 0f, -forward.X);
            Vector3 eye = sample.Pos + Vector3.Up * 2.25f;
            bool[] near = new bool[SectorCount];
            bool[] mid = new bool[SectorCount];
            bool[] far = new bool[SectorCount];

            foreach (Aabb box in boxes)
            {
                float minDist = DistancePointAabb(eye, box);
                if (minDist > SceneLayerPolicy.FarEnd) continue;
                float maxDist = FarthestPointAabb(eye, box);
                bool inNear = minDist <= SceneLayerPolicy.NearEnd;
                bool inMid = minDist <= SceneLayerPolicy.MidEnd && maxDist >= SceneLayerPolicy.MidBegin;
                bool inFar = minDist <= SceneLayerPolicy.FarEnd && maxDist >= SceneLayerPolicy.FarBegin;
                if (!inNear && !inMid && !inFar) continue;
                MarkSectors(eye, forward, right, box, inNear ? near : null, inMid ? mid : null, inFar ? far : null);
            }

            float nearCoverage = Coverage(near);
            float midCoverage = Coverage(mid);
            float farCoverage = Coverage(far);
            report.MinNearForward = Mathf.Min(report.MinNearForward, nearCoverage);
            report.MinMidForward = Mathf.Min(report.MinMidForward, midCoverage);
            report.MinFarForward = Mathf.Min(report.MinFarForward, farCoverage);
            if (nearCoverage < SceneLayerPolicy.NearForwardCoverage)
            {
                report.NearMisses++;
                GD.Print($"[SceneClosureAudit] NEAR_MISS s={s:0} coverage={nearCoverage:P0}");
            }
            if (midCoverage < SceneLayerPolicy.MidForwardCoverage)
            {
                report.MidMisses++;
                GD.Print($"[SceneClosureAudit] MID_MISS s={s:0} coverage={midCoverage:P0}");
            }
            if (farCoverage < SceneLayerPolicy.FarForwardCoverage)
            {
                report.FarMisses++;
                GD.Print($"[SceneClosureAudit] FAR_MISS s={s:0} coverage={farCoverage:P0} miss={MissingSectors(far)}");
            }
        }

        GD.Print($"[SceneClosureAudit] closed={report.Closed} {report.Summary}");
        return report;
    }

    private static Transform3D InstanceTransform(MultiMesh mm, int index) => mm.HasMeta("audit_transforms")
        ? mm.GetMeta("audit_transforms").AsGodotArray<Transform3D>()[index] : mm.GetInstanceTransform(index);

    private static void AuditRouteClearance(Node root, TrackRoute route, SceneClosureReport report)
    {
        var auditClock = Stopwatch.StartNew();
        var clearance = new RoutePolylineClearance(route);
        bool[] streetTreeBins = new bool[SampleCount];
        var streetTreeS = new List<float>(1024);
        float threshold = route.HalfWidth - 0.05f;
        int warnings = 0;
        var offenderCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        var meshCache = new Dictionary<ulong, MeshAuditCache>();
        var stats = new RouteAuditStats();

        void MarkStreetTree(Vector3 position)
        {
            clearance.Query(position, out _, out float s);
            s = route.WrapS(s);
            streetTreeS.Add(s);
            int bin = Mathf.Clamp(Mathf.FloorToInt(s / route.Length * SampleCount), 0, SampleCount - 1);
            streetTreeBins[bin] = true;
            report.StreetTrees++;
        }

        void Walk(Node node, Transform3D parentWorld, bool skipGeometry)
        {
            string name = node.Name.ToString();
            Transform3D nodeWorld = node is Node3D node3D ? parentWorld * node3D.Transform : parentWorld;
            // 云湾都会子树由 CityVisionPreview 自己的街具/树冠/地坪/门架审计覆盖，
            // 这里只汇总它的违规计数，避免对整批百万面合批网格做重复顶点扫描。
            bool cityVision = name.StartsWith("CloudBayCity_", StringComparison.Ordinal);
            // VictoriaHarbour is a water plane above the two submerged road bores.
            bool skipHere = skipGeometry || cityVision || (route.Def.Id == "hongkong" && name == "VictoriaHarbour");
            if (!skipHere)
            {
                foreach (string prefix in GlobalBaseNames)
                {
                    if (!name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                    skipHere = true;
                    break;
                }
            }
            if (!skipHere)
            {
                foreach (string prefix in RouteAuditSkipPrefixes)
                {
                    if (!name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                    skipHere = true;
                    break;
                }
            }

            bool streetTree = node.HasMeta("apex_street_tree") && node.GetMeta("apex_street_tree").AsBool();
            if (streetTree && node is Node3D)
            {
                if (node is MultiMeshInstance3D treeMmi && treeMmi.Multimesh != null)
                {
                    MultiMesh mm = treeMmi.Multimesh;
                    for (int i = 0; i < mm.InstanceCount; i++)
                        MarkStreetTree(nodeWorld * InstanceTransform(mm, i).Origin);
                }
                else
                {
                    MarkStreetTree(nodeWorld.Origin);
                }
            }

            if (!skipHere && node is GeometryInstance3D geometry)
                AuditRouteGeometry(
                    geometry, nodeWorld, clearance, route, threshold, report, ref warnings, offenderCounts,
                    meshCache, stats);

            foreach (Node child in node.GetChildren())
                Walk(child, nodeWorld, skipHere);
        }

        Walk(root, Transform3D.Identity, false);
        GD.Print($"[ROUTE_CLEARANCE_STAGE] track={route.Def.Id} walkMs={auditClock.ElapsedMilliseconds} " +
                 $"audited={report.RouteAuditedInstances} candidates={stats.Candidates} " +
                 $"vertexScans={stats.VertexScans} vertices={stats.Vertices}");
        report.RouteCandidates = stats.Candidates;
        report.RouteVertexScans = stats.VertexScans;
        report.RouteVerticesTested = stats.Vertices;
        report.StreetTreeSamplesCovered = 0;
        for (int i = 0; i < streetTreeBins.Length; i++)
            if (streetTreeBins[i]) report.StreetTreeSamplesCovered++;
        report.StreetTreeSamples = SampleCount;
        if (route.Def.Id == "hongkong")
        {
            // No roadside trees inside underwater tunnels.
            for (int i = 0; i < SampleCount; i++)
                if (HongKongCircuit.DeckHeight((i+.5f)*route.Length/SampleCount) < 0f)
                {
                    report.StreetTreeSamples--;
                    if (streetTreeBins[i]) report.StreetTreeSamplesCovered--;
                }
        }
        report.StreetTreeMaxGap = MaxStreetTreeGap(streetTreeS, route);
        report.CityCorridorViolations = SumCityCorridorViolations(root);
        report.RouteAuditMs = auditClock.ElapsedMilliseconds;
        string status = report.RouteIntrusions == 0 && report.StreetTreeSamplesCovered == report.StreetTreeSamples ? "PASS" : "FAIL";
        GD.Print($"[ROUTE_CLEARANCE_AUDIT] {status} track={route.Def.Id} laneHalf={route.HalfWidth:0.0}m " +
                 $"auditedInstances={report.RouteAuditedInstances} violations={report.RouteIntrusions} " +
                 $"streetTrees={report.StreetTrees} coverage={report.StreetTreeSamplesCovered}/{report.StreetTreeSamples} " +
                 $"maxGap={report.StreetTreeMaxGap:0}m candidateScans={stats.VertexScans} vertices={stats.Vertices}");
        GD.Print($"[ROUTE_CLEARANCE_PROFILE] track={route.Def.Id} totalMs={report.RouteAuditMs} " +
                 $"vertexMs={stats.VertexClock.ElapsedMilliseconds} candidates={stats.Candidates} " +
                 $"vertexScans={stats.VertexScans} vertices={stats.Vertices} meshCache={meshCache.Count} " +
                 $"cityCorridor={report.CityCorridorViolations}");
        if (offenderCounts.Count > 0)
        {
            var sorted = new List<KeyValuePair<string, int>>(offenderCounts);
            sorted.Sort((a, b) => b.Value.CompareTo(a.Value));
            for (int i = 0; i < Math.Min(8, sorted.Count); i++)
                GD.Print($"[ROUTE_CLEARANCE_OFFENDER] {sorted[i].Value} {sorted[i].Key}");
        }
    }

    private static void AuditRouteGeometry(
        GeometryInstance3D geometry, Transform3D geometryWorld, RoutePolylineClearance clearance, TrackRoute route,
        float threshold, SceneClosureReport report, ref int warnings, Dictionary<string, int> offenderCounts,
        Dictionary<ulong, MeshAuditCache> meshCache, RouteAuditStats stats)
    {
        Mesh? mesh = geometry switch
        {
            MeshInstance3D mi => mi.Mesh,
            MultiMeshInstance3D mmi => mmi.Multimesh?.Mesh,
            _ => null,
        };
        if (mesh == null || mesh.GetSurfaceCount() <= 0) return;
        Aabb box = mesh.GetAabb();
        if (box.Size.LengthSquared() < 1e-7f) return;
        Vector3 localCenter = box.Position + box.Size * 0.5f;
        string label = geometry.GetPath().ToString();

        if (geometry is MultiMeshInstance3D multi && multi.Multimesh != null)
        {
            MultiMesh mm = multi.Multimesh;
            Transform3D root = geometryWorld;
            for (int i = 0; i < mm.InstanceCount; i++)
            {
                Transform3D world = root * InstanceTransform(mm, i);
                report.RouteAuditedInstances++;
                if (MayReachRoad(box, localCenter, world, clearance, threshold))
                {
                    stats.Candidates++;
                    if (AuditMeshVertices(
                            mesh, world, clearance, threshold, route, report, ref warnings, label, meshCache, stats))
                        offenderCounts[label] = offenderCounts.TryGetValue(label, out int n) ? n + 1 : 1;
                }
            }
            return;
        }

        report.RouteAuditedInstances++;
        if (MayReachRoad(box, localCenter, geometryWorld, clearance, threshold))
        {
            stats.Candidates++;
            if (AuditMeshVertices(
                    mesh, geometryWorld, clearance, threshold, route, report, ref warnings, label, meshCache, stats))
                offenderCounts[label] = offenderCounts.TryGetValue(label, out int n) ? n + 1 : 1;
        }
    }

    /// <summary>
    /// 保守宽相位：用实例外接球和路线折线的最近距离排除不可能接触的实例。
    /// 不再用 OBB 的八个角判断“安全”，因为道路可能穿过盒子内部而四个角都在路外。
    /// </summary>
    private static bool MayReachRoad(
        Aabb box, Vector3 localCenter, Transform3D world,
        RoutePolylineClearance clearance, float threshold)
    {
        Vector3 center = world * localCenter;
        float lenX = world.Basis.X.Length();
        float lenZ = world.Basis.Z.Length();
        if (lenX < 1e-6f || lenZ < 1e-6f || box.Size.X + box.Size.Z < 1e-5f) return false;
        float radiusXZ = 0.5f * MathF.Sqrt(box.Size.X * box.Size.X + box.Size.Z * box.Size.Z)
                         * MathF.Max(lenX, lenZ);
        if (clearance.Distance(center) - radiusXZ > threshold) return false;
        Vector3 xAxis = world.Basis.X / lenX;
        Vector3 zAxis = world.Basis.Z / lenZ;
        return clearance.MayIntersectObbXZ(
            center.X, center.Z,
            new Vector2(xAxis.X, xAxis.Z), new Vector2(zAxis.X, zAxis.Z),
            0.5f * box.Size.X * lenX, 0.5f * box.Size.Z * lenZ, threshold);
    }

    private static bool AuditMeshVertices(
        Mesh mesh, Transform3D world, RoutePolylineClearance clearance, float threshold,
        TrackRoute route, SceneClosureReport report, ref int warnings, string label,
        Dictionary<ulong, MeshAuditCache> meshCache, RouteAuditStats stats)
    {
        MeshAuditCache cached = GetMeshAuditCache(mesh, meshCache);
        stats.VertexScans++;
        stats.VertexClock.Start();
        try
        {
            for (int surface = 0; surface < cached.Surfaces.Count; surface++)
            {
                Aabb surfaceBox = cached.SurfaceBounds[surface];
                if (surfaceBox.Size.LengthSquared() < 1e-7f) continue;
                Vector3 surfaceCenter = surfaceBox.Position + surfaceBox.Size * 0.5f;
                if (!MayReachRoad(surfaceBox, surfaceCenter, world, clearance, threshold)) continue;
                Vector3[] vertices = cached.Surfaces[surface];
                MeshAuditCell[] cells = cached.SurfaceCells[surface];
                for (int cellIndex = 0; cellIndex < cells.Length; cellIndex++)
                {
                    MeshAuditCell cell = cells[cellIndex];
                    Vector3 cellCenter = cell.Bounds.Position + cell.Bounds.Size * 0.5f;
                    if (!MayReachRoad(cell.Bounds, cellCenter, world, clearance, threshold)) continue;
                    int[] indices = cell.Indices;
                    for (int k = 0; k < indices.Length; k++)
                    {
                        stats.Vertices++;
                        Vector3 p = world * vertices[indices[k]];
                        float d = clearance.Query(p, out float roadY, out _);
                        if (d >= threshold) continue;
                        if (p.Y < roadY + 0.02f || p.Y > roadY + VehicleClearanceHeight) continue;
                        report.RouteIntrusions++;
                        if (warnings++ < 12)
                        {
                            float originDistance = clearance.Query(world.Origin, out _, out _);
                            float meshScale = MathF.Max(
                                world.Basis.X.Length(),
                                MathF.Max(world.Basis.Y.Length(), world.Basis.Z.Length()));
                            GD.PushWarning($"[ROUTE_CLEARANCE] {label} intrudes lane at " +
                                           $"({p.X:0.0},{p.Y:0.00},{p.Z:0.0}) dist={d:0.00}m " +
                                           $"origin=({world.Origin.X:0.0},{world.Origin.Y:0.00},{world.Origin.Z:0.0}) " +
                                           $"originDist={originDistance:0.00}m meshScale={meshScale:0.000} " +
                                           $"laneHalf={route.HalfWidth:0.00}m surface={surface}");
                        }
                        return true;
                    }
                }
            }
            return false;
        }
        finally
        {
            stats.VertexClock.Stop();
        }
    }

    private static MeshAuditCache GetMeshAuditCache(Mesh mesh, Dictionary<ulong, MeshAuditCache> cache)
    {
        ulong id = mesh.GetInstanceId();
        if (cache.TryGetValue(id, out MeshAuditCache? existing)) return existing;
        var created = new MeshAuditCache();
        for (int surface = 0; surface < mesh.GetSurfaceCount(); surface++)
        {
            Godot.Collections.Array arrays = mesh.SurfaceGetArrays(surface);
            if (arrays.Count <= (int)Mesh.ArrayType.Vertex) continue;
            Variant vertexVar = arrays[(int)Mesh.ArrayType.Vertex];
            if (vertexVar.VariantType == Variant.Type.Nil) continue;
            Vector3[] vertices = vertexVar.AsVector3Array();
            if (vertices.Length == 0) continue;
            Vector3 lo = vertices[0], hi = vertices[0];
            for (int i = 1; i < vertices.Length; i++)
            {
                Vector3 v = vertices[i];
                lo = new Vector3(MathF.Min(lo.X, v.X), MathF.Min(lo.Y, v.Y), MathF.Min(lo.Z, v.Z));
                hi = new Vector3(MathF.Max(hi.X, v.X), MathF.Max(hi.Y, v.Y), MathF.Max(hi.Z, v.Z));
            }
            created.Surfaces.Add(vertices);
            created.SurfaceBounds.Add(new Aabb(lo, hi - lo));
            created.SurfaceCells.Add(BuildSurfaceCells(vertices, lo, hi));
        }
        cache[id] = created;
        return created;
    }

    private static MeshAuditCell[] BuildSurfaceCells(Vector3[] vertices, Vector3 lo, Vector3 hi)
    {
        const int divisions = 8;
        Vector3 size = hi - lo;
        int nx = size.X > 1e-4f ? divisions : 1;
        int ny = size.Y > 1e-4f ? divisions : 1;
        int nz = size.Z > 1e-4f ? divisions : 1;
        var buckets = new List<int>?[nx * ny * nz];
        for (int i = 0; i < vertices.Length; i++)
        {
            Vector3 v = vertices[i];
            int ix = nx == 1 ? 0 : Mathf.Clamp((int)((v.X - lo.X) / size.X * nx), 0, nx - 1);
            int iy = ny == 1 ? 0 : Mathf.Clamp((int)((v.Y - lo.Y) / size.Y * ny), 0, ny - 1);
            int iz = nz == 1 ? 0 : Mathf.Clamp((int)((v.Z - lo.Z) / size.Z * nz), 0, nz - 1);
            int key = (iz * ny + iy) * nx + ix;
            List<int>? bucket = buckets[key];
            if (bucket == null) buckets[key] = bucket = new List<int>();
            bucket.Add(i);
        }
        var cells = new List<MeshAuditCell>();
        Vector3 cellSize = new(
            nx == 1 ? size.X : size.X / nx,
            ny == 1 ? size.Y : size.Y / ny,
            nz == 1 ? size.Z : size.Z / nz);
        for (int iz = 0; iz < nz; iz++)
        for (int iy = 0; iy < ny; iy++)
        for (int ix = 0; ix < nx; ix++)
        {
            List<int>? bucket = buckets[(iz * ny + iy) * nx + ix];
            if (bucket == null || bucket.Count == 0) continue;
            cells.Add(new MeshAuditCell
            {
                Bounds = new Aabb(
                    new Vector3(lo.X + ix * cellSize.X, lo.Y + iy * cellSize.Y, lo.Z + iz * cellSize.Z),
                    cellSize),
                Indices = bucket.ToArray(),
            });
        }
        return cells.ToArray();
    }

    private static float MaxStreetTreeGap(List<float> positions, TrackRoute route)
    {
        if (positions.Count == 0) return route.Length;
        positions.Sort();
        float maxGap = route.Closed
            ? positions[0] + route.Length - positions[^1]
            : positions[0];
        for (int i = 1; i < positions.Count; i++)
            maxGap = MathF.Max(maxGap, positions[i] - positions[i - 1]);
        if (!route.Closed) maxGap = MathF.Max(maxGap, route.Length - positions[^1]);
        return maxGap;
    }

    private static int SumCityCorridorViolations(Node root)
    {
        int total = 0;
        foreach (Node child in root.GetChildren())
        {
            if (child is CityVisionPreview city) total += city.CorridorViolationCount;
            else total += SumCityCorridorViolations(child);
        }
        return total;
    }

    private static void WalkGeometry(
        Node node, List<Aabb> boxes, SceneClosureReport report, bool rockAncestor,
        HashSet<ulong> auditedRockMeshes)
    {
        string name = node.Name.ToString();
        if (node.HasMeta("apex_rock_shell") && node.GetMeta("apex_rock_shell").AsBool())
            rockAncestor = true;
        bool globalBase = false;
        foreach (string prefix in GlobalBaseNames)
            if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) globalBase = true;
        if (node is GeometryInstance3D gi)
        {
            Mesh? mesh = gi switch
            {
                MeshInstance3D mi => mi.Mesh,
                MultiMeshInstance3D mmi => mmi.Multimesh?.Mesh,
                _ => null,
            };
            bool rock = rockAncestor || IsRockNode(name);
            if (mesh != null && rock) AuditRockGeometry(gi, mesh, report, auditedRockMeshes);
            if (!globalBase && mesh != null && gi.IsInsideTree())
            {
                Aabb worldBox = WorldGeometryAabb(gi, mesh);
                float longest = Mathf.Max(worldBox.Size.X, Mathf.Max(worldBox.Size.Y, worldBox.Size.Z));
                if (worldBox.Size.LengthSquared() > 1e-4f && longest < 1150f) boxes.Add(worldBox);
            }
        }
        foreach (Node child in node.GetChildren())
            WalkGeometry(child, boxes, report, rockAncestor, auditedRockMeshes);
    }

    private static Aabb WorldGeometryAabb(GeometryInstance3D gi, Mesh mesh)
    {
        if (gi.HasMeta("apex_world_aabb"))
            return gi.GetMeta("apex_world_aabb").AsAabb();
        Aabb custom = gi.CustomAabb;
        if (custom.Size.LengthSquared() > 1e-4f)
            return gi.GlobalTransform * custom;
        if (gi is MultiMeshInstance3D mmi && mmi.Multimesh != null)
        {
            MultiMesh mm = mmi.Multimesh;
            int count = mm.InstanceCount;
            if (count > 0)
            {
                Aabb localMesh = mesh.GetAabb();
                Transform3D nodeGlobal = mmi.GlobalTransform;
                Aabb result = nodeGlobal * InstanceTransform(mm, 0) * localMesh;
                for (int i = 1; i < count; i++)
                    result = result.Merge(nodeGlobal * InstanceTransform(mm, i) * localMesh);
                return result;
            }
        }
        return gi.GlobalTransform * gi.GetAabb();
    }

    private static void AuditStreaming(Node node, SceneClosureReport report, bool insideChunk)
    {
        bool chunkHere = false;
        if (node is Node3D && node.HasMeta("apex_stream_chunk") && node.GetMeta("apex_stream_chunk").AsBool())
        {
            chunkHere = true;
            report.StreamChunks++;
            float preload = node.HasMeta("apex_preload_ahead")
                ? node.GetMeta("apex_preload_ahead").AsSingle()
                : SceneLayerPolicy.PreloadAhead;
            float maxRange = MaxVisibilityRange(node);
            if (maxRange > preload + 1f) report.StreamingWindowViolations++;
        }
        if (node is GeometryInstance3D gi && gi.VisibilityRangeEnd > 0f)
        {
            report.RangeCulledGeometry++;
            bool implicitStream = gi.HasMeta("apex_stream_implicit") && gi.GetMeta("apex_stream_implicit").AsBool();
            if (implicitStream)
            {
                float preload = gi.HasMeta("apex_prewarm_ahead")
                    ? gi.GetMeta("apex_prewarm_ahead").AsSingle()
                    : gi.VisibilityRangeEnd;
                if (gi.VisibilityRangeEnd > preload + 1f) report.StreamingWindowViolations++;
            }
            else if (!insideChunk)
            {
                report.UnmanagedRangeGeometry++;
            }
        }
        foreach (Node child in node.GetChildren())
            AuditStreaming(child, report, insideChunk || chunkHere);
    }

    private static float MaxVisibilityRange(Node node)
    {
        float max = 0f;
        if (node is GeometryInstance3D gi) max = Mathf.Max(max, gi.VisibilityRangeEnd);
        foreach (Node child in node.GetChildren()) max = Mathf.Max(max, MaxVisibilityRange(child));
        return max;
    }

    private static bool IsRockNode(string name)
    {
        if (name.StartsWith("TunnelRockMass", StringComparison.OrdinalIgnoreCase)) return false;
        return name.Contains("Rock", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("Cliff", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("Mesa", StringComparison.OrdinalIgnoreCase);
    }

    private static void AuditRockGeometry(
        GeometryInstance3D gi, Mesh mesh, SceneClosureReport report,
        HashSet<ulong> auditedRockMeshes)
    {
        RockMeshClosure closure = RockMeshAudit.Analyze(mesh);
        if (auditedRockMeshes.Add(mesh.GetInstanceId()))
        {
            report.RockMeshCount++;
            report.RockBoundaryEdges += closure.BoundaryEdges;
            report.RockNonManifoldEdges += closure.NonManifoldEdges;
            report.RockInconsistentEdges += closure.InconsistentEdges;
            report.RockDegenerateTriangles += closure.DegenerateTriangles;
            if (!closure.Closed)
            {
                report.OpenRockMeshes++;
                GD.PushError($"[SceneClosureAudit] OPEN_ROCK_MESH {gi.Name}/{mesh.ResourceName}: {closure.Summary}");
            }
        }
        for (int surface = 0; surface < mesh.GetSurfaceCount(); surface++)
        {
            report.RockSurfaces++;
            Material? material = gi switch
            {
                MeshInstance3D mi => mi.GetActiveMaterial(surface),
                MultiMeshInstance3D mmi => mmi.MaterialOverride ?? mesh.SurfaceGetMaterial(surface),
                _ => null,
            };
            if (!closure.Closed &&
                material is BaseMaterial3D basic &&
                basic.CullMode == BaseMaterial3D.CullModeEnum.Back)
            {
                report.OneSidedRockSurfaces++;
            }
            else if (!closure.Closed &&
                     material is ShaderMaterial shader && shader.Shader != null)
            {
                string code = shader.Shader.Code;
                if (code.Contains("cull_back", StringComparison.Ordinal) ||
                    code.Contains("cull_front", StringComparison.Ordinal))
                    report.OneSidedRockSurfaces++;
            }
        }
    }

    private static void MarkSectors(
        Vector3 eye, Vector3 forward, Vector3 right, Aabb box,
        bool[]? near, bool[]? mid, bool[]? far)
    {
        Vector3 min = box.Position;
        Vector3 max = box.End;
        float minAngle = 999f, maxAngle = -999f;
        bool anyForward = false;
        bool coversCamera = false;
        for (int corner = 0; corner < 8; corner++)
        {
            Vector3 p = new(
                (corner & 1) == 0 ? min.X : max.X,
                (corner & 2) == 0 ? min.Y : max.Y,
                (corner & 4) == 0 ? min.Z : max.Z);
            Vector3 d = p - eye;
            float flatSq = d.X * d.X + d.Z * d.Z;
            if (flatSq < 1f) coversCamera = true;
            float angle = Mathf.Atan2(d.Dot(right), d.Dot(forward)) * 180f / Mathf.Pi;
            minAngle = Mathf.Min(minAngle, angle);
            maxAngle = Mathf.Max(maxAngle, angle);
            if (Mathf.Abs(angle) <= ConeHalfDegrees + 8f) anyForward = true;
        }
        bool wrapsBehind = minAngle < -100f && maxAngle > 100f;
        if (wrapsBehind && !anyForward && !coversCamera) return;
        bool fullCone = coversCamera || (wrapsBehind && anyForward);
        for (int sector = 0; sector < SectorCount; sector++)
        {
            float angle = -ConeHalfDegrees + (sector + 0.5f) * SectorDegrees;
            bool hit = fullCone || angle >= minAngle - 0.5f && angle <= maxAngle + 0.5f;
            if (!hit) continue;
            if (near != null) near[sector] = true;
            if (mid != null) mid[sector] = true;
            if (far != null) far[sector] = true;
        }
    }

    private static float Coverage(bool[] sectors)
    {
        int hit = 0;
        for (int i = 0; i < sectors.Length; i++) if (sectors[i]) hit++;
        return hit / (float)sectors.Length;
    }

    private static string MissingSectors(bool[] sectors)
    {
        var angles = new List<string>();
        for (int i = 0; i < sectors.Length; i++)
        {
            if (sectors[i]) continue;
            float angle = -ConeHalfDegrees + (i + 0.5f) * SectorDegrees;
            angles.Add($"{angle:+0;-0}°");
        }
        return string.Join(",", angles);
    }

    private static float DistancePointAabb(Vector3 p, Aabb box)
    {
        Vector3 min = box.Position;
        Vector3 max = box.End;
        float dx = p.X < min.X ? min.X - p.X : (p.X > max.X ? p.X - max.X : 0f);
        float dy = p.Y < min.Y ? min.Y - p.Y : (p.Y > max.Y ? p.Y - max.Y : 0f);
        float dz = p.Z < min.Z ? min.Z - p.Z : (p.Z > max.Z ? p.Z - max.Z : 0f);
        return MathF.Sqrt(dx * dx + dy * dy + dz * dz);
    }

    private static float FarthestPointAabb(Vector3 p, Aabb box)
    {
        Vector3 a = box.Position;
        Vector3 b = box.End;
        float dx = MathF.Max(Mathf.Abs(p.X - a.X), Mathf.Abs(p.X - b.X));
        float dy = MathF.Max(Mathf.Abs(p.Y - a.Y), Mathf.Abs(p.Y - b.Y));
        float dz = MathF.Max(Mathf.Abs(p.Z - a.Z), Mathf.Abs(p.Z - b.Z));
        return MathF.Sqrt(dx * dx + dy * dy + dz * dz);
    }
}
