using Godot;
using System.Collections.Generic;

namespace ApexOverflowNative;

internal static class GenevaCircuit
{
    internal const string LausanneRoot = "res://assets/models/lausanne/";
    internal static bool LausanneInstalled => RuntimeAssets.Exists(LausanneRoot + "circuit.path") &&
        RuntimeAssets.Exists(LausanneRoot + "district.bin") && RuntimeAssets.Exists(LausanneRoot + "grass.bin");
    public const float Shoulder = 1.1f;
    private const string Root = "res://assets/models/geneva/";

    public static List<Vector2> BuildPath(string root = Root)
    {
        using var file = FileAccess.Open(RuntimeAssets.Resolve(root + "circuit.path"), FileAccess.ModeFlags.Read);
        var points = new List<Vector2>();
        while (file.GetPosition() < file.GetLength())
        {
            string[] fields = file.GetCsvLine();
            points.Add(new(fields[0].ToFloat(), fields[1].ToFloat()));
        }
        return points;
    }

    private static Vector3 At(Vector2 p, float y) => new(p.X, y, p.Y);

    private static void Fill(MeshBatch batch, Vector2[] ring, float y, Color color)
    {
        int[] indices = Geometry2D.TriangulatePolygon(ring);
        for (int i = 0; i < indices.Length; i += 3)
            batch.Tri(At(ring[indices[i]], y), At(ring[indices[i + 1]], y),
                At(ring[indices[i + 2]], y), color, Vector3.Up);
    }

    private static Vector2[] ReadPoints(System.IO.BinaryReader reader)
    {
        var points = new Vector2[reader.ReadInt32()];
        for (int i = 0; i < points.Length; i++) points[i] = new(reader.ReadSingle(), reader.ReadSingle());
        return points;
    }

    private static void BuildBlocks(RaceWorld world, System.IO.BinaryReader reader, string root)
    {
        bool zurich = world.Def.Id == "zurich";
        bool lausanne = world.Def.Id == "lausanne";
        var survey = new GenevaRoofs(world, root + "roofs.bin");
        var frontage = new GenevaFrontage(world);
        var blocks = new Dictionary<Vector2I, (FacadeBatch Walls, MeshBatch Roofs)>();
        Color[] palette = { new("#decdb9"), new("#c4bab0"), new("#f2e6ca"), new("#c2c9ce"), new("#d1af93") };
        int count = reader.ReadInt32();
        for (int i = 0; i < count; i++)
        {
            float height = reader.ReadSingle();
            var ring = ReadPoints(reader);
            var cell = (Vector2I)(ring[0] / 260f).Floor();
            if (!blocks.TryGetValue(cell, out var batch))
                blocks[cell] = batch = (new FacadeBatch(), new MeshBatch());
            var (tint, style, storey) = lausanne ? GenevaFrontage.LausanneAppearance(ring[0], height, i)
                : zurich ? ZurichCircuit.Appearance(ring[0], height, i)
                : GenevaFrontage.Appearance(ring, i, palette[i % palette.Length], height);
            int wallMaterial = ExteriorWallMaterial.SelectSwiss(world.Def.Id, ring[0], height, style, i);
            tint = ExteriorWallMaterial.MatchTint(wallMaterial, tint, i);
            frontage.Add(ring, height, i, tint, style, storey);
            // Unroll the footprint in metres independently of the window grid.
            float perimeter = 0f;
            for (int k = 0; k < ring.Length; k++) perimeter += ring[k].DistanceTo(ring[(k + 1) % ring.Length]);
            float offset = 0f;
            for (int k = 0; k < ring.Length; k++)
            {
                Vector2 a = ring[k], b = ring[(k + 1) % ring.Length];
                float length = a.DistanceTo(b);
                if (length == 0f) continue;
                batch.Walls.StreetWall(At(a, GenevaFrontage.BaseY), At(b, GenevaFrontage.BaseY),
                    height, tint, style, storey, wallMaterial, offset, perimeter);
                offset += length;
            }
            // A survey can cover only part of the footprint. Keep a sealed cap underneath.
            bool pitched = survey.Add(ring, height, i);
            GenevaRoofMaterial.SelectRoof(world.Def.Id, ring[0], height, i, out var tile, out int layer, !pitched);
            Fill(batch.Roofs, ring, height + GenevaFrontage.BaseY, GenevaRoofMaterial.EncodeTile(tile, layer));
        }
        frontage.Commit();
        var facadeMat = GenevaFrontage.CreateMaterial(world.Def.Id);
        var roofMat = GenevaRoofMaterial.Create();
        survey.Commit(roofMat);
        foreach (var block in blocks.Values)
        {
            block.Walls.Commit(world, facadeMat);
            block.Roofs.Commit(world, "GenevaRoofs", roofMat);
        }
    }

    private static void BuildShore(RaceWorld world, System.IO.BinaryReader reader)
    {
        var lake = new MeshBatch();
        var quays = new MeshBatch();
        int waterCount = reader.ReadInt32();
        for (int i = 0; i < waterCount; i++)
        {
            bool bank = reader.ReadSingle() > 0;
            var points = ReadPoints(reader);
            if (bank) GenevaLake.AddQuay(quays, points);
            else if (world.Def.Id != "zurich") Fill(lake, points, 4.82f, Colors.White);
        }
        world.LakeMaterial = GenevaLake.CreateMaterial();
        if (world.Def.Id == "zurich") ZurichCircuit.BuildWater(world, world.LakeMaterial);
        else lake.Commit(world, "LacLeman", world.LakeMaterial, false);
        quays.Commit(world, "GenevaQuays", PbrMaterialLibrary.StreetFinish("smooth_pale_concrete"));
        if (world.Def.Id == "zurich") { ZurichCircuit.Streets(world, reader); return; }
        if (world.Def.Id == "lausanne") { ZurichCircuit.Streets(world, reader); return; }
        GenevaHarbor.Build(world);
        bool surveyed = GenevaRoadway.Build(world);
        var streets = new MeshBatch();
        int count = reader.ReadInt32();
        for (int i = 0; i < count; i++)
        {
            float width = reader.ReadSingle();
            var path = ReadPoints(reader);
            if (surveyed) continue;
            for (int k = 1; k < path.Length; k++)
            {
                var a = At(path[k - 1], 4.86f);
                var b = At(path[k], 4.86f);
                var offset = Vector3.Up.Cross(b - a).Normalized() * width * 0.5f;
                streets.Quad(a - offset, b - offset, b + offset, a + offset, Colors.White, Vector3.Up);
            }
        }
        if (!surveyed) streets.Commit(world, "GenevaStreets", world.SwissAsphalt, false);
    }

    public static IEnumerable<string> BuildDistrict(RaceWorld world, float startM)
    {
        foreach (string stage in CityTreeKit.LoadStages()) yield return stage;
        bool zurich = world.Def.Id == "zurich";
        string root = world.Def.Id == "lausanne" ? LausanneRoot : zurich ? ZurichCircuit.Root : Root;
        using var reader = new System.IO.BinaryReader(new System.IO.MemoryStream(RuntimeAssets.GetBytes(root + "district.bin")));
        string version = new(reader.ReadChars(4));
        if (version != (zurich ? "ZRH1" : "GVA2")) throw new System.IO.InvalidDataException(world.Def.Layout + " district version");
        BuildBlocks(world, reader, root);
        yield return "铺设湖岸与街道";
        BuildShore(world, reader);
        world.GrassMaterial = GenevaGrass.Build(world, out var grassCoverage, out var grassBounds, root + "grass.bin");
        if (RuntimeAssets.Exists(root + "surroundings.bin")) GenevaBackdrop.Build(world, root + "surroundings.bin");
        GenevaGround.Build(world, grassCoverage, grassBounds);
        var trees = new List<CityTreeKit.TreeSpec>();
        int count = reader.ReadInt32();
        for (int i = 0; i < count; i++)
        {
            var point = new Vector3(reader.ReadSingle(), 4.68f, reader.ReadSingle());
            float height = reader.ReadSingle();
            trees.Add(new(point, height, 0.82f, i * 2.4f, CityTreeKit.TreeSpecies.Oak, 0));
        }
        if (zurich) CityTreeKit.BuildZurichTrees(trees, world);
        else CityTreeKit.BuildLayered(CityTreeKit.TreeLod.Street, trees, world);
        GD.Print($"[{world.Def.Layout}] procedural blocks trees={trees.Count} length={world.Route.Length:F1}");
    }
}
