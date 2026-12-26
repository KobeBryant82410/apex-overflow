using Godot;
using System;
using System.Collections.Generic;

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
    public int StreamChunks { get; internal set; }
    public int RangeCulledGeometry { get; internal set; }
    public int UnmanagedRangeGeometry { get; internal set; }
    public int StreamingWindowViolations { get; internal set; }
    public float MinNearForward { get; internal set; }
    public float MinMidForward { get; internal set; }
    public float MinFarForward { get; internal set; }
    public bool Closed =>
        NearMisses == 0 && MidMisses == 0 && FarMisses == 0 &&
        OneSidedRockSurfaces == 0 && UnmanagedRangeGeometry == 0 &&
        StreamingWindowViolations == 0;
    public string Summary =>
        $"samples={Samples} nearMiss={NearMisses} midMiss={MidMisses} farMiss={FarMisses} " +
        $"minForward={MinNearForward:P0}/{MinMidForward:P0}/{MinFarForward:P0} " +
        $"geometry={GeometryNodes} rockSurfaces={RockSurfaces} oneSidedRock={OneSidedRockSurfaces} " +
        $"streamChunks={StreamChunks} rangeGeometry={RangeCulledGeometry} " +
        $"unmanagedRange={UnmanagedRangeGeometry} windowViolations={StreamingWindowViolations}";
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

    private static readonly string[] GlobalBaseNames =
    {
        "RoadSurface", "RoadMarkings", "RoadHistory", "RoadShoulders", "RoadCurbs", "GuardRails",
        "RoadEdgeWarm", "RoadEdgeCool", "DuneHills", "DuneSand", "DistantGround", "GroundPlane",
        "Terrain", "RoadsideTerrain",
    };

    public static SceneClosureReport Run(Node3D world, TrackRoute route)
    {
        var report = new SceneClosureReport();
        var boxes = new List<Aabb>(32768);
        WalkGeometry(world, boxes, report, false);
        report.GeometryNodes = boxes.Count;
        AuditStreaming(world, report, false);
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
                GD.Print($"[SceneClosureAudit] FAR_MISS s={s:0} coverage={farCoverage:P0}");
            }
        }

        GD.Print($"[SceneClosureAudit] closed={report.Closed} {report.Summary}");
        return report;
    }

    private static void WalkGeometry(Node node, List<Aabb> boxes, SceneClosureReport report, bool rockAncestor)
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
            if (mesh != null && rock) AuditRockMaterials(gi, mesh, report);
            if (!globalBase && mesh != null && gi.IsInsideTree())
            {
                Aabb worldBox = WorldGeometryAabb(gi, mesh);
                float longest = Mathf.Max(worldBox.Size.X, Mathf.Max(worldBox.Size.Y, worldBox.Size.Z));
                if (worldBox.Size.LengthSquared() > 1e-4f && longest < 1150f) boxes.Add(worldBox);
            }
        }
        foreach (Node child in node.GetChildren()) WalkGeometry(child, boxes, report, rockAncestor);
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
                Aabb result = nodeGlobal * mm.GetInstanceTransform(0) * localMesh;
                for (int i = 1; i < count; i++)
                    result = result.Merge(nodeGlobal * mm.GetInstanceTransform(i) * localMesh);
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
        return name.Contains("Rock", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("Cliff", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("Mesa", StringComparison.OrdinalIgnoreCase);
    }

    private static void AuditRockMaterials(GeometryInstance3D gi, Mesh mesh, SceneClosureReport report)
    {
        for (int surface = 0; surface < mesh.GetSurfaceCount(); surface++)
        {
            report.RockSurfaces++;
            Material? material = gi switch
            {
                MeshInstance3D mi => mi.GetActiveMaterial(surface),
                MultiMeshInstance3D mmi => mmi.MaterialOverride ?? mesh.SurfaceGetMaterial(surface),
                _ => null,
            };
            if (material is BaseMaterial3D basic && basic.CullMode == BaseMaterial3D.CullModeEnum.Back)
            {
                report.OneSidedRockSurfaces++;
            }
            else if (material is ShaderMaterial shader && shader.Shader != null)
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
