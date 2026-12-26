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
        MidgroundMinVariantTriangles = stats.MinVariantTriangles == int.MaxValue ? 0 : stats.MinVariantTriangles;
        MidgroundLowVariantsRejected = stats.LowPolyVariantsRejected;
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
        if (Def.IsEndless && System.Array.Exists(Route.ZoneThemes, theme => theme == TrackTheme.City))
        {
            CityShellStats city = CityShellKit.Build(this, Route, Def, MinRouteDistXZ);
            GD.Print($"[RaceWorld] cloud bay shell closed {city.Summary}");
        }
    }

    public string MidgroundQualitySummary()
    {
        return $"minVariantTris={MidgroundMinVariantTriangles} rejected={MidgroundLowVariantsRejected} " +
               $"instances={MidgroundInstances:N0} tris={MidgroundTriangles:N0} chunks={MidgroundChunks}";
    }
}
