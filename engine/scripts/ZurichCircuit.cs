using Godot;
using System.IO;
using System;

namespace ApexOverflowNative;

internal static class ZurichCircuit
{
    internal const string Root = "res://assets/models/zurich/";
    internal static bool Installed => RuntimeAssets.Exists(Root + "district.bin") && RuntimeAssets.Exists(Root + "circuit.path")
        && RuntimeAssets.Exists(Root + "water.bin") && RuntimeAssets.Exists(Root + "roofs.bin") && RuntimeAssets.Exists(Root + "grass.bin") && RuntimeAssets.Exists(Root + "surroundings.bin");

    // Art direction by neighbourhood, not surveyed individual paint colours.
    private static readonly Color[] Altstadt =
    {
        new("#eadcc3"), new("#f0e6d2"), new("#e2d1b5"), new("#e8dfcd"), new("#e7cf9f"), new("#e8cab8"), new("#b8c8d2"),
    };
    private static readonly Color[] West = { new("#b8b6b2"), new("#c5c6c3"), new("#cfcac2"), new("#d0cfca") };
    private static readonly Color[] Villas = { new("#efe8da"), new("#eae0cc"), new("#e8d7c8"), new("#e9e0d1"), new("#e5dac7") };
    private static readonly Color[] Tiles = { new("#984833"), new("#a5533b"), new("#8e4230"), new("#a25b40"), new("#5f4a3e"), new("#5c636b") };
    internal static Color Tile(int index) => Tiles[index % Tiles.Length];
    internal static Color Canvas(int index) => (index % 3) switch { 0 => new("#24566b"), 1 => new("#2f5646"), _ => new("#8d3b32") };

    internal static (Color Tint, GenevaFrontage.FacadeStyle Style, float Storey) Appearance(Vector2 p, float height, int index)
    {
        int key = (int)(ExteriorWallMaterial.Hash01(index, p, 0x4865B143u) * 65536f);
        float seed = ExteriorWallMaterial.Hash01(index, p, 0x8355A9F1u);
        bool office = height > 32f;
        if (SwissDistrict.Altstadt(p))
        {
            int tone = (key % 100) switch { < 4 => 6, < 20 => 5, _ => (key / 100) % 5 };
            return (Altstadt[tone], new(key % 2 == 0 ? 5 : 1, .225f, .16f, .82f, seed), 3.05f);
        }
        if (SwissDistrict.ZurichWest(p))
        {
            int loft = office ? 2 : key % 3 == 0 ? 4 : 3;
            return (West[key % West.Length], new(loft, office ? .68f : .42f, .23f, .32f, seed), 3.66f);
        }
        if (p.X is >= -120 and <= 450 && p.Y is >= -560 and < -40)
        {
            Color sandstone = (key % 3) switch { 0 => new("#e6dcc8"), 1 => new("#dfd4bf"), _ => new("#d8d0c0") };
            return (sandstone, new(office ? 4 : 0, .32f, .16f, .68f, seed), 3.5f);
        }
        if (!office && ((p.Y > 1050 && p.X is > -450 and < 1500) || (p.X > 1000 && p.Y > 800)))
            return (Villas[key % Villas.Length], new(1, .27f, .12f, .23f, seed), 3.38f);
        int style = office ? 2 : key % 3 == 0 ? 3 : 0;
        Color tint = key % 6 == 0 ? Altstadt[5] : Villas[key % Villas.Length];
        return (tint, new(style, office ? .72f : .29f, .14f, .32f, seed), office ? 3.68f : 3.24f);
    }

    internal static void BuildWater(RaceWorld world, ShaderMaterial material)
    {
        using var reader = new BinaryReader(new MemoryStream(RuntimeAssets.GetBytes(Root + "water.bin")));
        if (new string(reader.ReadChars(4)) != "ZHW1") throw new InvalidDataException("Zürich water version");
        int count = reader.ReadInt32(), triangles = 0;
        material.SetShaderParameter("wave_height", .024f);
        for (int tile = 0; tile < count; tile++)
        {
            var vertices = new Vector3[reader.ReadInt32()];
            var indices = new int[reader.ReadInt32()];
            var normals = new Vector3[vertices.Length];
            System.Array.Fill(normals, Vector3.Up);
            for (int i = 0; i < vertices.Length; i++)
                vertices[i] = new(reader.ReadSingle(), 4.825f, reader.ReadSingle());
            reader.BaseStream.ReadExactly(System.Runtime.InteropServices.MemoryMarshal.AsBytes(indices.AsSpan()));
            using var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = vertices;
            arrays[(int)Mesh.ArrayType.Normal] = normals;
            arrays[(int)Mesh.ArrayType.Index] = indices;
            var mesh = new ArrayMesh();
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            world.AddChild(new MeshInstance3D { Name = $"ZurichWater_{tile}", Mesh = mesh,
                MaterialOverride = material, ExtraCullMargin = .08f,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
            triangles += indices.Length / 3;
        }
        GD.Print($"[ZurichWater] tiles={count} triangles={triangles}");
    }

    internal static void Streets(RaceWorld world, BinaryReader input)
    {
        var roads = new MeshBatch();
        var rails = new MeshBatch();
        var markings = new ZurichMarkings(world.Route);
        int count = input.ReadInt32();
        for (int i = 0; i < count; i++)
        {
            float width = input.ReadSingle();
            int n = input.ReadInt32();
            Vector3 last = default;
            for (int j = 0; j < n; j++)
            {
                var point = new Vector3(input.ReadSingle(), width < 0 ? 4.91f : 4.86f, input.ReadSingle());
                if (j > 0 && last.DistanceSquaredTo(point) > .001f)
                {
                    Vector3 right = Vector3.Up.Cross(point - last).Normalized();
                    void Strip(MeshBatch mesh, float offset, float half, Color tint)
                    {
                        Vector3 a = right * (offset - half), b = right * (offset + half);
                        mesh.Quad(last+a, point+a, point+b, last+b, tint, Vector3.Up);
                    }
                    if (width < 0) { Strip(rails, -.5f, .052f, new Color("#93999c")); Strip(rails, .5f, .052f, new Color("#93999c")); }
                    else
                    {
                        Strip(roads, 0, width * .5f, new Color("#6a6e74"));
                        markings.AddStreet(last, point, width);
                    }
                }
                last = point;
            }
        }
        world.BuildZurichPaint(markings);
        roads.Commit(world,"ZurichStreets",PbrMaterialLibrary.StreetFinish("smooth_pale_concrete"),false);
        rails.Commit(world,"ZurichTram",PbrMaterialLibrary.StreetFinish("satin_brushed_metal",.8f),false);
    }
}
