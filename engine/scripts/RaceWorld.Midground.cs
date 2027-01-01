using Godot;

namespace ApexOverflowNative;

public sealed partial class RaceWorld
{
    public int MidgroundInstances { get; private set; }
    public long MidgroundTriangles { get; private set; }
    public int MidgroundChunks { get; private set; }
    public int MidgroundMinVariantTriangles { get; private set; }
    public int MidgroundLowVariantsRejected { get; private set; }
    public string MidgroundSummary { get; private set; } = "none";

    private void BuildMidground()
    {
        foreach (string _ in BuildMidgroundStages()) { }
    }

    private System.Collections.Generic.IEnumerable<string> BuildMidgroundStages()
    {
        var root = new Node3D { Name = "MidgroundHighPoly" };
        AddChild(root);
        if (System.Environment.GetEnvironmentVariable("APEX_NO_MIDGROUND") == "1")
        {
            MidgroundSummary = "disabled-by-qa";
            yield break;
        }
        var stats = new MidgroundBuildStats();
        foreach (string step in MidgroundKit.BuildAllStages(
            root, Route, Def, StyleAt, TerrainRiseAt, _terrainMat, true, stats))
            yield return step;
        MidgroundInstances = stats.Instances;
        MidgroundTriangles = stats.Triangles;
        MidgroundChunks = stats.Chunks;
        MidgroundMinVariantTriangles = stats.MinVariantTriangles == int.MaxValue ? 0 : stats.MinVariantTriangles;
        MidgroundLowVariantsRejected = stats.LowPolyVariantsRejected;
        MidgroundSummary = stats.Summary;
        GD.Print($"[RaceWorld] midground high-poly {MidgroundSummary}");
    }

    private System.Collections.Generic.IEnumerable<string> BuildFarShellStages()
    {
        if (Def.Theme != TrackTheme.City || Def.IsEndless)
        {
            var stats = new FarShellStats();
            foreach (string step in FarShellKit.BuildStages(this, Route, Def, StyleAt, MinRouteDistXZ, stats))
                yield return step;
            GD.Print($"[RaceWorld] far shell closed {stats.Summary}");
        }
    }

    public string MidgroundQualitySummary()
    {
        return $"minVariantTris={MidgroundMinVariantTriangles} rejected={MidgroundLowVariantsRejected} " +
               $"instances={MidgroundInstances:N0} tris={MidgroundTriangles:N0} chunks={MidgroundChunks}";
    }
}
