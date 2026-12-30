using Godot;
using System.Collections.Generic;

namespace ApexOverflowNative;

internal static class GenevaCircuit
{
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

    private static void BuildBlocks(RaceWorld world, System.IO.BinaryReader reader)
    {
        bool zurich = world.Def.Id == "zurich";
        var survey = zurich ? new GenevaRoofs(world, ZurichCircuit.Root + "roofs.bin") : null;
        var frontage = new GenevaFrontage(world);
        var blocks = new Dictionary<Vector2I, (FacadeBatch Walls, MeshBatch Roofs)>();
        Color[] palette = { new("#decdb9"), new("#c4bab0"), new("#f2e6ca"), new("#c2c9ce"), new("#d1af93") };
        Color[] roofs =
        {
            new("#8b5f50"), new("#966a58"), new("#67686b"), new("#a06b50"),
            new("#5f6066"), new("#775c51"), new("#846c5e"), new("#585d64"),
        };
        int count = reader.ReadInt32();
        for (int i = 0; i < count; i++)
        {
            float height = reader.ReadSingle();
            var ring = ReadPoints(reader);
            var cell = (Vector2I)(ring[0] / 260f).Floor();
            if (!blocks.TryGetValue(cell, out var batch))
                blocks[cell] = batch = (new FacadeBatch(), new MeshBatch());
            var (tint, style, storey) = zurich ? ZurichCircuit.Appearance(ring[0], height, i)
                : GenevaFrontage.Appearance(ring, i, palette[i % palette.Length]);
            survey?.Add(ring, height, i);
            frontage.Add(ring, height, i, tint);
            int wallMaterial = ExteriorWallMaterial.SelectSwiss(zurich, ring[0], height, style, i);
            for (int k = 0; k < ring.Length; k++)
                batch.Walls.StreetWall(At(ring[k], 4.7f), At(ring[(k + 1) % ring.Length], 4.7f), height, tint, style, storey, wallMaterial);
            Fill(batch.Roofs, ring, height + 4.7f, zurich ? ZurichCircuit.Tile(i) : roofs[(i * 5 + i / 3) % roofs.Length]);
        }
        survey?.Commit();
        frontage.Commit();
        var facadeMat = GenevaFrontage.CreateMaterial();
        var roofMat = GenevaRoofMaterial.Create();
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
        quays.Commit(world, "GenevaQuays", MeshBatch.VertexColorMaterial(0.84f));
        if (world.Def.Id == "zurich") { ZurichCircuit.Streets(world, reader); return; }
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
        if (!surveyed) streets.Commit(world, "GenevaStreets", MeshBatch.SolidMaterial(new Color("#54565a"), 0.85f, 0f), false);
    }

    public static IEnumerable<string> BuildDistrict(RaceWorld world, float startM)
    {
        foreach (string stage in CityTreeKit.LoadStages()) yield return stage;
        bool zurich = world.Def.Id == "zurich";
        string root = zurich ? ZurichCircuit.Root : Root;
        using var reader = new System.IO.BinaryReader(new System.IO.MemoryStream(RuntimeAssets.GetBytes(root + "district.bin")));
        string version = new(reader.ReadChars(4));
        if (version != (zurich ? "ZRH1" : "GVA2")) throw new System.IO.InvalidDataException(world.Def.Layout + " district version");
        BuildBlocks(world, reader);
        yield return "铺设湖岸与街道";
        BuildShore(world, reader);
        world.GrassMaterial = GenevaGrass.Build(world, out var grassCoverage, out var grassBounds, root + "grass.bin");
        if (zurich) GenevaBackdrop.Build(world, root + "surroundings.bin");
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
