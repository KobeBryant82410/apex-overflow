using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

namespace ApexOverflowNative;

/// <summary>Geneva's surveyed carriageways, traffic islands, kerbs and road paint in local LV95 metres.</summary>
internal static class GenevaRoadway
{
    private const string Root = "res://assets/models/geneva/";
    // Keep the survey paint visible across the 5.035 m race deck, with kerbs below it.
    private const float Asphalt = 4.94f, Surface = 5.052f, Paint = 5.068f, Island = 4.984f, Kerb = 5.00f;
    private static readonly Color Road = new("#72767c"), Stone = new("#a89f94"), Edge = new("#c7c0b8");
    private static readonly Color[] PaintColors =
    {
        new("#e9e6dc"), new("#f2c200"), new("#2f6fd0"), new("#a8382c"), new("#3f8c4a"), new("#c48a3a"),
    };
    private static readonly float[] LineWidths = { 0.15f, 0.12f, 0.10f };

    public static bool Build(RaceWorld world)
    {
        // Local survey files are independent. Losing one must not suppress the other.
        var streets = new District(world.Route);
        bool Load(string file, bool paint)
        {
            if (!RuntimeAssets.Exists(Root + file)) return false;
            try
            {
                var bytes = RuntimeAssets.GetBytes(Root + file);
                if (paint) ReadPaint(streets, bytes);
                else ReadRoads(streets, bytes);
                return true;
            }
            catch (Exception e) when (e is InvalidDataException or ArgumentOutOfRangeException or IndexOutOfRangeException)
            {
                GD.PushWarning($"[GenevaRoadway] {file}: {e.Message}");
                return false;
            }
        }
        bool roads = Load("roadway.bin", false);
        bool paint = Load("roadmarks.bin", true);
        streets.Commit(world);
        var guides = new ZurichMarkings(world.Route);
        guides.Build(streets.HasPaint).Commit(world, "RoadMarkings_GenevaGuides", world.SwissPaint, false);
        GD.Print($"[GenevaRoadway] roads={roads} surveyPaint={paint} guides=true");
        return roads;
    }

    // Both files pack little-endian columns on four-byte boundaries. Keep the column views
    // on the input buffer so most of the survey can be culled before allocating any mesh data.
    private static ReadOnlySpan<T> Take<T>(ref ReadOnlySpan<byte> data, int count) where T : unmanaged
    {
        var values = MemoryMarshal.Cast<byte, T>(data)[..count];
        int length = MemoryMarshal.AsBytes(values).Length;
        data = data[((length + 3) & ~3)..];
        return values;
    }

    private static void ReadRoads(District district, ReadOnlySpan<byte> data)
    {
        var header = Take<int>(ref data, 10);
        if (header[0] != 0x59575247 || header[1] != 1) throw new InvalidDataException("Expected GRWY v1");
        int count = header[2];
        var offsets = Take<int>(ref data, count + 1);
        var classes = Take<byte>(ref data, count);
        var holes = Take<byte>(ref data, count);
        var points = Take<Vector2>(ref data, header[3]);
        for (int first = 0; first < count;)
        {
            int end = first + 1;
            while (end < count && holes[end] == 1) end++;
            bool island = classes[first] == 1;
            district.Fill(points, offsets[first..(end + 1)], island ? Island : Asphalt, island ? Stone : Road);
            first = end;
        }
        var kerbOffsets = Take<int>(ref data, header[4] + 1);
        var kerbs = Take<Vector2>(ref data, header[5]);
        for (int i = 0; i < header[4]; i++)
        {
            var line = kerbs[kerbOffsets[i]..kerbOffsets[i + 1]];
            district.Stroke(line, 0.16f, Kerb, Edge);
            district.Pavement.AddKerb(line);
        }
        district.Pavement.FindJunctions(data, header[6], header[7], new(header[8], header[9]));
    }

    private static void ReadPaint(District district, ReadOnlySpan<byte> data)
    {
        var header = Take<int>(ref data, 6);
        if (header[0] != 0x4b4d5247 || header[1] != 1) throw new InvalidDataException("Expected GRMK v1");
        var rows = Take<int>(ref data, header[3] * 4);
        var codes = Take<byte>(ref data, header[4]);
        var flags = Take<byte>(ref data, header[4]);
        var offsets = Take<int>(ref data, header[4] + 1);
        var xy = Take<short>(ref data, header[5] * 2);
        Vector2[] points = new Vector2[header[5]];
        for (int row = 0; row < rows.Length; row += 4)
        {
            Vector2 origin = new Vector2(rows[row] + 0.5f, rows[row + 1] + 0.5f) * header[2];
            int first = rows[row + 2], limit = first + rows[row + 3];
            for (int k = offsets[first]; k < offsets[limit]; k++)
                points[k] = origin + new Vector2(xy[2 * k], xy[2 * k + 1]) * 0.01f;
            for (int i = first; i < limit;)
            {
                int end = i + 1;
                while (end < limit && flags[end] == 2) end++;
                if (district.NearRoute(points[offsets[i]]))
                {
                    int color = codes[i] & 7;
                    if (codes[i] == 1 && flags[i] == 1)
                        district.Pavement.AddCrossing(points.AsSpan(offsets[i], offsets[i + 1] - offsets[i]));
                    if (flags[i] == 1)
                        district.Fill(points, offsets[i..(end + 1)], color >= 3 ? Surface : Paint, PaintColors[color]);
                    else
                        district.Stroke(points.AsSpan(offsets[i], offsets[end] - offsets[i]), LineWidths[codes[i] >> 3], Paint, PaintColors[color]);
                }
                i = end;
            }
        }
    }

    private sealed class District
    {
        private readonly HashSet<Vector2I> _near = new();
        private readonly Dictionary<(Vector2I Cell, int Finish), Tile> _tiles = new();
        private readonly HashSet<Vector2I> _paintCells = new();
        public bool HasPaint(Vector3 point)
        {
            var cell = new Vector2I(Mathf.FloorToInt(point.X), Mathf.FloorToInt(point.Z));
            for (int x = -1; x <= 1; x++)
            for (int z = -1; z <= 1; z++)
                if (_paintCells.Contains(cell + new Vector2I(x,z))) return true;
            return false;
        }
        public GenevaPavement Pavement { get; }

        public District(TrackRoute route)
        {
            Pavement = new GenevaPavement(route);
            foreach (var sample in route.Samples)
            {
                Vector2I cell = Cell(new Vector2(sample.Pos.X, sample.Pos.Z));
                for (int x = -1; x <= 1; x++)
                    for (int z = -1; z <= 1; z++) _near.Add(cell + new Vector2I(x, z));
            }
        }

        private static Vector2I Cell(Vector2 p) => (Vector2I)(p / 128f).Floor();
        public bool NearRoute(Vector2 point) => _near.Contains(Cell(point));

        private void Quad(Vector2 a, Vector2 b, Vector2 c, Vector2 d, float y, Color color)
        {
            var cell = Cell((a + b + c + d) * 0.25f);
            if (!_near.Contains(cell)) return;
            // Reserve the survey footprint before adding racing guides in unpainted areas.
            if (y >= Surface)
            {
                var lo = (Vector2I)a.Min(b).Min(c).Min(d).Floor();
                var hi = (Vector2I)a.Max(b).Max(c).Max(d).Floor();
                for (int x = lo.X; x <= hi.X; x++)
                for (int z = lo.Y; z <= hi.Y; z++) _paintCells.Add(new Vector2I(x,z));
            }
            int finish = y >= Surface ? 2 : y == Asphalt ? 0 : 1;
            if (!_tiles.TryGetValue((cell, finish), out Tile? tile)) _tiles[(cell, finish)] = tile = new Tile();
            tile.Quad(a, b, c, d, y, color);
        }

        public void Stroke(ReadOnlySpan<Vector2> points, float width, float y, Color color)
        {
            for (int i = 1; i < points.Length; i++)
            {
                var a = points[i - 1];
                var b = points[i];
                var cross = (a - b).Orthogonal().Normalized() * (width * 0.5f);
                Quad(a - cross, b - cross, b + cross, a + cross, y, color);
            }
        }

        // Fill the even-odd interior between successive vertex rows. Pairing the crossings
        // of all rings preserves holes around islands and inside painted letters.
        private readonly List<float> _rows = new();
        private readonly List<Vector2> _crossings = new();

        public void Fill(ReadOnlySpan<Vector2> points, ReadOnlySpan<int> offsets, float y, Color color)
        {
            _rows.Clear();
            foreach (Vector2 p in points[offsets[0]..offsets[^1]]) _rows.Add(p.Y);
            _rows.Sort();
            for (int row = 1; row < _rows.Count; row++)
            {
                float z0 = _rows[row - 1], z1 = _rows[row];
                if (z0 == z1) continue;
                _crossings.Clear();
                for (int ring = 1; ring < offsets.Length; ring++)
                {
                    Vector2 a = points[offsets[ring] - 1];
                    foreach (Vector2 b in points[offsets[ring - 1]..offsets[ring]])
                    {
                        if ((a.Y <= z0) != (b.Y <= z0))
                        {
                            float slope = (b.X - a.X) / (b.Y - a.Y);
                            _crossings.Add(new(a.X + slope * (z0 - a.Y), a.X + slope * (z1 - a.Y)));
                        }
                        a = b;
                    }
                }
                _crossings.Sort(static (a, b) => (a.X + a.Y).CompareTo(b.X + b.Y));
                for (int i = 1; i < _crossings.Count; i += 2)
                {
                    Vector2 left = _crossings[i - 1], right = _crossings[i];
                    Quad(new(left.X, z0), new(right.X, z0), new(right.Y, z1), new(left.Y, z1), y, color);
                }
            }
        }

        public bool Commit(RaceWorld world)
        {
            var asphalt = PbrMaterialLibrary.StreetFinish("smooth_pale_concrete");
            var stone = PbrMaterialLibrary.StreetFinish("modern_granite_paving");
            int triangles = 0;
            foreach (var (key, tile) in _tiles)
            {
                Material material = key.Finish switch { 0 => asphalt, 1 => stone, _ => world.SwissPaint };
                triangles += tile.Commit(world, $"RoadMarkings_Geneva_{key.Finish}_{key.Cell.X}_{key.Cell.Y}", material);
            }
            GD.Print($"[GenevaRoadway] tiles={_tiles.Count} triangles={triangles}");
            return triangles > 0;
        }
    }

    // Upload indexed geometry once per tile, keeping surveying data off the physics path.
    private sealed class Tile
    {
        private readonly List<Vector3> _vertices = new();
        private readonly List<Color> _colors = new();
        private readonly List<int> _indices = new();

        public void Quad(Vector2 a, Vector2 b, Vector2 c, Vector2 d, float y, Color color)
        {
            int start = _vertices.Count;
            _vertices.Add(new(a.X, y, a.Y));
            _vertices.Add(new(b.X, y, b.Y));
            _vertices.Add(new(c.X, y, c.Y));
            _vertices.Add(new(d.X, y, d.Y));
            for (int i = 0; i < 4; i++) _colors.Add(color);
            if (a != b)
            {
                _indices.Add(start);
                _indices.Add(start + 1);
                _indices.Add(start + 2);
            }
            if (c != d)
            {
                _indices.Add(start);
                _indices.Add(start + 2);
                _indices.Add(start + 3);
            }
        }

        public int Commit(Node parent, string name, Material material)
        {
            if (_indices.Count == 0) return 0;
            var normals = new Vector3[_vertices.Count];
            Array.Fill(normals, Vector3.Up);
            using var data = new Godot.Collections.Array();
            data.Resize((int)Mesh.ArrayType.Max);
            data[(int)Mesh.ArrayType.Vertex] = _vertices.ToArray();
            data[(int)Mesh.ArrayType.Normal] = normals;
            data[(int)Mesh.ArrayType.Color] = _colors.ToArray();
            data[(int)Mesh.ArrayType.Index] = _indices.ToArray();
            var mesh = new ArrayMesh();
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, data);
            parent.AddChild(new MeshInstance3D
            {
                Name = name, Mesh = mesh, MaterialOverride = material,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                VisibilityRangeEnd = SceneLayerPolicy.ActorVisibility(470f),
                VisibilityRangeEndMargin = 46f,
            });
            return _indices.Count / 3;
        }
    }
}
