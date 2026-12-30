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
    private static readonly Color[] Altstadt = { new("#ebe0c9"), new("#d9c3a4"), new("#d8dfcf"), new("#e6c3ae"), new("#c5d2d4"), new("#e8d4a3") };
    private static readonly Color[] West = { new("#b48770"), new("#c6c3b6"), new("#879ca5"), new("#b3a79e"), new("#b8c4c2") };
    private static readonly Color[] Villas = { new("#e7e0d0"), new("#e1d2b5"), new("#dbc7b9"), new("#c2cbbb"), new("#d0d1cd") };
    private static readonly Color[] Tiles = { new("#9e573d"), new("#a36347"), new("#695956"), new("#8c4835"), new("#6d7072"), new("#ae684c") };
    internal static Color Tile(int index) => Tiles[index % Tiles.Length];
    internal static Color Canvas(int index) => (index % 3) switch { 0 => new("#195f74"), 1 => new("#38584b"), _ => new("#953e38") };

    internal static (Color Tint, GenevaFrontage.FacadeStyle Style, float Storey) Appearance(Vector2 p, float height, int index)
    {
        bool old = p.X > 40 && p.X < 720 && p.Y > -240 && p.Y < 760;
        bool west = p.X < -820 && p.Y < -450;
        int key = (int)(unchecked((uint)index * 2654435761u) >> 10);
        bool office = !old && (height > 32 || (west && key % 3 == 0));
        var palette = old ? Altstadt : west ? West : Villas;
        int style = office ? 2 : old ? (key % 2 == 0 ? 5 : 1) : key % 3 == 0 ? 3 : 0;
        float storey = old ? 3.02f : office ? 3.68f : 3.24f;
        return (palette[key % palette.Length], new(style, office ? .72f : old ? .225f : .29f, west ? .23f : .14f, old ? .83f : .32f), storey);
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
                    void Strip(MeshBatch mesh, float offset, float half)
                    {
                        Vector3 a = right * (offset - half), b = right * (offset + half);
                        mesh.Quad(last+a, point+a, point+b, last+b, Colors.White, Vector3.Up);
                    }
                    if (width < 0) { Strip(rails, -.5f, .052f); Strip(rails, .5f, .052f); }
                    else
                    {
                        Strip(roads, 0, width * .5f);
                        markings.AddStreet(last, point, width);
                    }
                }
                last = point;
            }
        }
        world.BuildZurichPaint(markings);
        roads.Commit(world,"ZurichStreets",MeshBatch.SolidMaterial(new Color("#646768"),.87f,0),false);
        rails.Commit(world,"ZurichTram",MeshBatch.SolidMaterial(new Color("#93999c"),.28f,.8f),false);
    }
}
