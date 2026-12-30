using Godot;
using System.IO;

namespace ApexOverflowNative;

internal static class HongKongGround
{
    internal static void Build(RaceWorld world)
    {
        const string asset = HongKongCircuit.Root + "ground.bin";
        if (!RuntimeAssets.Exists(asset)) return;
        using var stream = new MemoryStream(RuntimeAssets.GetBytes(asset));
        using var reader = new BinaryReader(stream);
        if (new string(reader.ReadChars(4)) != "HKG2") throw new InvalidDataException("Hong Kong ground version");
        int columns = reader.ReadInt32(), rows = reader.ReadInt32();
        int east = reader.ReadInt32(), south = reader.ReadInt32();
        float spacing = reader.ReadSingle();
        if (columns < 2 || rows < 2 || spacing <= 0f || stream.Length != 24L + 4L * columns * rows)
            throw new InvalidDataException("Invalid Hong Kong ground grid");
        var height = new float[rows, columns];
        for (int row = 0; row < rows; row++)
        for (int column = 0; column < columns; column++)
            height[row, column] = reader.ReadSingle();

        var material = MeshBatch.VertexColorMaterial(.94f, 0f);
        Color urban = new("#74746b"), scrub = new("#55604b");
        int triangles = 0;
        Vector3 Vertex(int row, int column) => new(east + column * spacing, height[row, column], south + row * spacing);
        for (int startRow = 0; startRow < rows - 1; startRow += 80)
        for (int startColumn = 0; startColumn < columns - 1; startColumn += 80)
        {
            int lastRow = Mathf.Min(startRow + 80, rows - 1);
            int lastColumn = Mathf.Min(startColumn + 80, columns - 1);
            var batch = new MeshBatch();
            int tileTriangles = 0;
            void Triangle(Vector3 first, Vector3 second, Vector3 third)
            {
                if (Mathf.Min(first.Y, Mathf.Min(second.Y, third.Y)) < -100f) return;
                float elevation = (first.Y + second.Y + third.Y) / 3f;
                float slope = new Vector2(first.Y - second.Y, first.Y - third.Y).Length() / spacing;
                float hillside = Mathf.SmoothStep(24f, 115f, elevation) * Mathf.SmoothStep(.10f, .48f, slope);
                batch.Tri(first, second, third, urban.Lerp(scrub, hillside), Vector3.Up);
                tileTriangles++;
            }
            for (int row = startRow; row < lastRow; row++)
            for (int column = startColumn; column < lastColumn; column++)
            {
                var northwest = Vertex(row, column);
                var northeast = Vertex(row, column + 1);
                var southeast = Vertex(row + 1, column + 1);
                var southwest = Vertex(row + 1, column);
                Triangle(northwest, northeast, southeast);
                Triangle(northwest, southeast, southwest);
            }
            if (tileTriangles == 0) continue;
            batch.Commit(world, $"HongKongGround_{startRow}_{startColumn}", material, false);
            triangles += tileTriangles;
        }
        GD.Print($"[HongKong] DTM ground triangles={triangles}");
    }
}
