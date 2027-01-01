using Godot;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace ApexOverflowNative;

public static class EndlessCitySliceKit
{
    private const string HkRoot = "res://assets/models/hongkong/";

    private static readonly Color[] SwissPalette =
    {
        new("#decdb9"), new("#c4bab0"), new("#f2e6ca"), new("#c2c9ce"), new("#d1af93"),
    };

    private static readonly Color[] HkPalette =
    {
        new("#d0c5ac"), new("#b7c2c8"), new("#99afae"), new("#e3d4bc"),
        new("#b6b5ac"), new("#bda8a1"), new("#c5c8cc"), new("#9cabb4"),
    };

    private sealed class SwissData
    {
        public readonly List<(Vector2[] Ring, float Height, int Index)> Blocks = new();
        public readonly List<(bool Bank, Vector2[] Points)> Shore = new();
        public readonly List<(float Width, Vector2[] Points)> Roads = new();
        public readonly List<(Vector2 Point, float Height)> Trees = new();
    }

    private sealed class HkData
    {
        public readonly List<(Vector2[] Ring, float Height, Color Tint, Vector2 Key)> Blocks = new();
        public readonly List<(float HalfWidth, Vector2[] Points)> Roads = new();
        public readonly List<(Vector2 Point, float Height)> Trees = new();
    }

    private sealed class SourceIndex
    {
        private const float CellSize = 128f;
        private const float Reach = 320f;
        private readonly Vector2[] _points;
        private readonly float[] _arc;
        private readonly Dictionary<(int X, int Z), List<int>> _cells = new();

        public SourceIndex(Vector2[] points)
        {
            _points = points ?? Array.Empty<Vector2>();
            _arc = new float[_points.Length];
            for (int i = 1; i < _points.Length; i++)
                _arc[i] = _arc[i - 1] + _points[i - 1].DistanceTo(_points[i]);
            for (int i = 0; i + 1 < _points.Length; i++)
            {
                Vector2 a = _points[i], b = _points[i + 1];
                int x0 = Mathf.FloorToInt((Mathf.Min(a.X, b.X) - Reach) / CellSize);
                int x1 = Mathf.FloorToInt((Mathf.Max(a.X, b.X) + Reach) / CellSize);
                int z0 = Mathf.FloorToInt((Mathf.Min(a.Y, b.Y) - Reach) / CellSize);
                int z1 = Mathf.FloorToInt((Mathf.Max(a.Y, b.Y) + Reach) / CellSize);
                for (int x = x0; x <= x1; x++)
                for (int z = z0; z <= z1; z++)
                {
                    var key = (x, z);
                    if (!_cells.TryGetValue(key, out List<int>? list))
                        _cells[key] = list = new List<int>();
                    list.Add(i);
                }
            }
        }

        public (float Distance, float Arc) Query(Vector2 p)
        {
            var key = (Mathf.FloorToInt(p.X / CellSize), Mathf.FloorToInt(p.Y / CellSize));
            if (!_cells.TryGetValue(key, out List<int>? bucket)) return (float.MaxValue, 0f);
            float bestSq = float.MaxValue;
            float bestArc = 0f;
            foreach (int i in bucket)
            {
                Vector2 a = _points[i], b = _points[i + 1];
                float vx = b.X - a.X, vz = b.Y - a.Y;
                float vv = vx * vx + vz * vz;
                float t = vv > 1e-8f ? Mathf.Clamp(((p.X - a.X) * vx + (p.Y - a.Y) * vz) / vv, 0f, 1f) : 0f;
                float dx = p.X - (a.X + vx * t), dz = p.Y - (a.Y + vz * t);
                float dSq = dx * dx + dz * dz;
                if (dSq < bestSq)
                {
                    bestSq = dSq;
                    bestArc = _arc[i] + t * Mathf.Sqrt(vv);
                }
            }
            return bestSq < float.MaxValue ? (Mathf.Sqrt(bestSq), bestArc) : (float.MaxValue, 0f);
        }
    }

    private sealed class WaterMask
    {
        private const float CellSize = 48f;
        private readonly List<(Rect2 Box, Vector2[] Poly)> _polys = new();
        private readonly Dictionary<(int X, int Z), List<int>> _cells = new();

        public void Add(Vector2[] poly)
        {
            if (poly.Length < 3) return;
            float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
            foreach (Vector2 p in poly)
            {
                minX = Mathf.Min(minX, p.X); maxX = Mathf.Max(maxX, p.X);
                minY = Mathf.Min(minY, p.Y); maxY = Mathf.Max(maxY, p.Y);
            }
            int index = _polys.Count;
            _polys.Add((new Rect2(minX, minY, maxX - minX, maxY - minY), poly));
            int x0 = Mathf.FloorToInt(minX / CellSize), x1 = Mathf.FloorToInt(maxX / CellSize);
            int z0 = Mathf.FloorToInt(minY / CellSize), z1 = Mathf.FloorToInt(maxY / CellSize);
            for (int x = x0; x <= x1; x++)
            for (int z = z0; z <= z1; z++)
            {
                var key = (x, z);
                if (!_cells.TryGetValue(key, out List<int>? list))
                    _cells[key] = list = new List<int>();
                list.Add(index);
            }
        }

        public bool Contains(Vector2 p)
        {
            var key = (Mathf.FloorToInt(p.X / CellSize), Mathf.FloorToInt(p.Y / CellSize));
            if (!_cells.TryGetValue(key, out List<int>? bucket)) return false;
            foreach (int index in bucket)
            {
                var (box, poly) = _polys[index];
                if (box.HasPoint(p) && Geometry2D.IsPointInPolygon(p, poly)) return true;
            }
            return false;
        }
    }

    private sealed class RoadCorridor
    {
        private const float CellSize = 64f;
        private readonly List<(Vector2 A, Vector2 B, float HalfWidth)> _segments = new();
        private readonly Dictionary<(int X, int Z), List<int>> _cells = new();

        public void AddPath(Vector2[] sourcePoints, float halfWidth, TrackRoute.EndlessCitySlice slice,
            SourceIndex sourceIndex)
        {
            for (int i = 1; i < sourcePoints.Length; i++)
            {
                Vector2 sourceMid = (sourcePoints[i - 1] + sourcePoints[i]) * 0.5f;
                if (sourceIndex.Query(sourceMid).Distance > 270f) continue;
                Vector3 wa3 = slice.MapSource(new Vector3(sourcePoints[i - 1].X, slice.SourceGroundY, sourcePoints[i - 1].Y));
                Vector3 wb3 = slice.MapSource(new Vector3(sourcePoints[i].X, slice.SourceGroundY, sourcePoints[i].Y));
                Vector2 a = new(wa3.X, wa3.Z), b = new(wb3.X, wb3.Z);
                if (a.DistanceSquaredTo(b) < 0.04f) continue;
                int index = _segments.Count;
                _segments.Add((a, b, Mathf.Max(0.5f, halfWidth)));
                float reach = Mathf.Max(0.5f, halfWidth) + 34f;
                int x0 = Mathf.FloorToInt((Mathf.Min(a.X, b.X) - reach) / CellSize);
                int x1 = Mathf.FloorToInt((Mathf.Max(a.X, b.X) + reach) / CellSize);
                int z0 = Mathf.FloorToInt((Mathf.Min(a.Y, b.Y) - reach) / CellSize);
                int z1 = Mathf.FloorToInt((Mathf.Max(a.Y, b.Y) + reach) / CellSize);
                for (int x = x0; x <= x1; x++)
                for (int z = z0; z <= z1; z++)
                {
                    var key = (x, z);
                    if (!_cells.TryGetValue(key, out List<int>? list))
                        _cells[key] = list = new List<int>();
                    list.Add(index);
                }
            }
        }

        public float Clearance(Vector2 p)
        {
            var key = (Mathf.FloorToInt(p.X / CellSize), Mathf.FloorToInt(p.Y / CellSize));
            if (!_cells.TryGetValue(key, out List<int>? bucket)) return float.MaxValue;
            float best = float.MaxValue;
            foreach (int index in bucket)
            {
                var (a, b, halfWidth) = _segments[index];
                Vector2 ab = b - a;
                float lenSq = ab.LengthSquared();
                float t = lenSq > 1e-8f ? Mathf.Clamp((p - a).Dot(ab) / lenSq, 0f, 1f) : 0f;
                float distance = p.DistanceTo(a + ab * t) - halfWidth;
                if (distance < best) best = distance;
            }
            return best;
        }
    }

    private sealed class SkylinePlacement
    {
        public Vector3 Position;
        public float Width;
        public float Depth;
        public float Height;
        public float Yaw;
        public int Profile;
    }

    public static IEnumerable<string> BuildStages(RaceWorld world, TrackRoute.EndlessCitySlice slice)
    {
        string cityId = slice.CityId;
        bool hk = cityId == "hongkong";
        float halfWidth = world.Route.HalfWidth;
        var clearance = new RoutePolylineClearance(world.Route);
        var sourceIndex = new SourceIndex(slice.SourcePoints);
        Transform3D sliceTransform = MakeSourceTransform(slice);
        var footprints = new List<(Rect2 Box, Vector2[] Poly)>();
        var waterMask = new WaterMask();

        foreach (string stage in CityTreeKit.LoadStages()) yield return stage;
        yield return "整理切片建筑与岸线";

        var swissRoads = new List<(float Width, Vector2[] Points)>();
        var hkRoads = new List<(float HalfWidth, Vector2[] Points)>();
        var sourceTrees = new List<(Vector2 Point, float Height)>();

        if (!hk)
        {
            string root = $"res://assets/models/{cityId}/";
            SwissData data = ReadSwiss(root);
            swissRoads.AddRange(data.Roads);
            sourceTrees.AddRange(data.Trees);

            var waterBuckets = new Dictionary<Vector2I, MeshBatch>();
            var quayBuckets = new Dictionary<Vector2I, MeshBatch>();
            foreach (var (bank, points) in data.Shore)
            {
                if (points.Length < 2) continue;
                if (bank)
                {
                    for (int i = 1; i < points.Length; i++)
                    {
                        Vector2 mid = (points[i - 1] + points[i]) * 0.5f;
                        if (sourceIndex.Query(mid).Distance > 270f) continue;
                        Vector3 wa = MapFlat(slice, points[i - 1], slice.RoadY - 0.04f);
                        Vector3 wb = MapFlat(slice, points[i], slice.RoadY - 0.04f);
                        Vector3 midW = (wa + wb) * 0.5f;
                        if (!WaterTriClear(wa, wb, midW, clearance, halfWidth + 3f)) continue;
                        Vector3 aBot = new(wa.X, slice.RoadY - 1.2f, wa.Z);
                        Vector3 bBot = new(wb.X, slice.RoadY - 1.2f, wb.Z);
                        var cell = CellOf(mid, 280f);
                        if (!quayBuckets.TryGetValue(cell, out MeshBatch? qb))
                            quayBuckets[cell] = qb = new MeshBatch();
                        qb.Quad(aBot, bBot, wb, wa, Colors.White);
                    }
                }
                else if (points.Length >= 3)
                {
                    Vector2 centroid = Centroid(points);
                    if (sourceIndex.Query(centroid).Distance > 360f) continue;
                    waterMask.Add(points);
                    int[] indices = Geometry2D.TriangulatePolygon(points);
                    if (indices.Length < 3) continue;
                    var cell = CellOf(centroid, 280f);
                    if (!waterBuckets.TryGetValue(cell, out MeshBatch? wb))
                        waterBuckets[cell] = wb = new MeshBatch();
                    for (int k = 0; k + 2 < indices.Length; k += 3)
                    {
                        Vector3 p0 = MapFlat(slice, points[indices[k]], slice.RoadY - 0.55f);
                        Vector3 p1 = MapFlat(slice, points[indices[k + 1]], slice.RoadY - 0.55f);
                        Vector3 p2 = MapFlat(slice, points[indices[k + 2]], slice.RoadY - 0.55f);
                        if (!WaterTriClear(p0, p1, p2, clearance, halfWidth + 5f)) continue;
                        wb.Tri(p0, p1, p2, Colors.White, Vector3.Up);
                    }
                }
            }

            var buckets = new Dictionary<Vector2I, List<(Vector2[] Ring, float Height, int Index)>>();
            foreach (var block in data.Blocks)
            {
                if (!AcceptBuilding(block.Ring, sourceIndex, clearance, halfWidth, slice)) continue;
                AddFootprint(footprints, block.Ring, slice, slice.SourceGroundY - 0.08f);
                var cell = CellOf(block.Ring[0], 270f);
                if (!buckets.TryGetValue(cell, out var list))
                    buckets[cell] = list = new List<(Vector2[] Ring, float Height, int Index)>();
                list.Add(block);
            }

            ShaderMaterial facadeMat = GenevaFrontage.CreateMaterial(cityId);
            Material roofMat = GenevaRoofMaterial.Create();
            yield return $"构建{cityId}切片立面 ({buckets.Count} 组)";
            var frontage = new GenevaFrontage(world);
            foreach (var kv in buckets)
            {
                Vector3 center = BucketWorldCenter(slice, kv.Value, slice.SourceGroundY - 0.08f);
                Node3D chunk = CreateChunk(world, $"SliceSwissBuildings_{kv.Key.X}_{kv.Key.Y}", center);
                var walls = new FacadeBatch();
                var roofs = new MeshBatch();
                foreach (var (ring, height, index) in kv.Value)
                {
                    var (tint, style, storey) = cityId switch
                    {
                        "zurich" => ZurichCircuit.Appearance(ring[0], height, index),
                        "lausanne" => GenevaFrontage.LausanneAppearance(ring[0], height, index),
                        _ => GenevaFrontage.Appearance(ring, index, SwissPalette[index % SwissPalette.Length], height),
                    };
                    int wallMaterial = ExteriorWallMaterial.SelectSwiss(cityId, ring[0], height, style, index);
                    tint = ExteriorWallMaterial.MatchTint(wallMaterial, tint, index);
                    var baseWorld = new Vector3[ring.Length];
                    float perimeter = 0f;
                    for (int j = 0; j < ring.Length; j++)
                    {
                        baseWorld[j] = MapFlat(slice, ring[j], slice.RoadY - 0.08f);
                        perimeter += baseWorld[j].DistanceTo(MapFlat(slice, ring[(j + 1) % ring.Length], slice.RoadY - 0.08f));
                    }
                    float offset = 0f;
                    for (int j = 0; j < ring.Length; j++)
                    {
                        int next = (j + 1) % ring.Length;
                        float length = baseWorld[j].DistanceTo(baseWorld[next]);
                        if (length < 1e-3f) continue;
                        walls.StreetWall(baseWorld[j], baseWorld[next], height + 0.08f, tint, style, storey,
                            wallMaterial, offset, perimeter);
                        offset += length;
                    }
                    var worldRing = new Vector2[baseWorld.Length];
                    for (int j = 0; j < baseWorld.Length; j++)
                        worldRing[j] = new Vector2(baseWorld[j].X, baseWorld[j].Z);
                    frontage.Add(worldRing, height + 0.08f, index, tint, style, storey, baseWorld[0].Y, cityId);
                    GenevaRoofMaterial.SelectRoof(cityId, ring[0], height, index, out Color tile, out int layer, true);
                    Color roofColor = GenevaRoofMaterial.EncodeTile(tile, layer);
                    int[] indices = Geometry2D.TriangulatePolygon(ring);
                    for (int k = 0; k + 2 < indices.Length; k += 3)
                    {
                        Vector2 a = ring[indices[k]], b = ring[indices[k + 1]], c = ring[indices[k + 2]];
                        Vector3 wa = slice.MapSource(new Vector3(a.X, slice.SourceGroundY + height, a.Y));
                        Vector3 wb = slice.MapSource(new Vector3(b.X, slice.SourceGroundY + height, b.Y));
                        Vector3 wc = slice.MapSource(new Vector3(c.X, slice.SourceGroundY + height, c.Y));
                        roofs.Tri(wa, wb, wc, roofColor, Vector3.Up);
                    }
                }
                if (!walls.IsEmpty)
                {
                    MeshInstance3D wallMi = walls.Commit(chunk, facadeMat, castShadow: false);
                    wallMi.VisibilityRangeEnd = 0f;
                }
                if (!roofs.IsEmpty)
                {
                    MeshInstance3D roofMi = roofs.Commit(chunk, "SliceRoofs_" + cityId, roofMat, false);
                    roofMi.VisibilityRangeEnd = 0f;
                }
                yield return "铺设切片街区立面";
            }
            frontage.Commit();

            Material lakeMat = GenevaLake.CreateMaterial();
            Material quayMat = PbrMaterialLibrary.StreetFinish("smooth_pale_concrete");
            foreach (var kv in waterBuckets)
            {
                Vector3 center = MapFlat(slice, new Vector2((kv.Key.X + 0.5f) * 280f, (kv.Key.Y + 0.5f) * 280f),
                    slice.RoadY - 0.55f);
                Node3D chunk = CreateChunk(world, $"SliceWater_{cityId}_{kv.Key.X}_{kv.Key.Y}", center);
                MeshInstance3D mi = kv.Value.Commit(chunk, "SliceLakeWater", lakeMat, false);
                mi.VisibilityRangeEnd = 0f;
            }
            foreach (var kv in quayBuckets)
            {
                Vector3 center = slice.MapSource(new Vector3((kv.Key.X + 0.5f) * 280f, slice.SourceGroundY, (kv.Key.Y + 0.5f) * 280f));
                center.Y = slice.RoadY - 0.6f;
                Node3D chunk = CreateChunk(world, $"SliceQuay_{cityId}_{kv.Key.X}_{kv.Key.Y}", center);
                MeshInstance3D mi = kv.Value.Commit(chunk, "SliceQuayStone", quayMat, false);
                mi.VisibilityRangeEnd = 0f;
            }
        }
        else
        {
            HkData data = ReadHk(HkRoot + "routes/night-district.bin");
            hkRoads.AddRange(data.Roads);
            sourceTrees.AddRange(data.Trees);

            Material wallMat = KowloonMesh.CreateDistrictWallMaterial(false, 95f, 320f);
            Material hkRoofMat = PbrMaterialLibrary.StreetFinish("smooth_pale_concrete");
            var buckets = new Dictionary<Vector2I, List<(Vector2[] Ring, float Height, Color Tint, Vector2 Key)>>();
            foreach (var block in data.Blocks)
            {
                if (!AcceptBuilding(block.Ring, sourceIndex, clearance, halfWidth, slice)) continue;
                AddFootprint(footprints, block.Ring, slice, slice.SourceGroundY);
                var cell = CellOf(block.Ring[0], 280f);
                if (!buckets.TryGetValue(cell, out var list))
                    buckets[cell] = list = new List<(Vector2[] Ring, float Height, Color Tint, Vector2 Key)>();
                list.Add(block);
            }
            yield return $"构建香港切片塔楼 ({buckets.Count} 组)";
            foreach (var kv in buckets)
            {
                Vector3 sum = Vector3.Zero;
                foreach (var item in kv.Value) sum += slice.MapSource(new Vector3(item.Ring[0].X, slice.SourceGroundY, item.Ring[0].Y));
                Vector3 center = sum / Mathf.Max(1, kv.Value.Count);
                Node3D chunk = CreateChunk(world, $"SliceHkBuildings_{kv.Key.X}_{kv.Key.Y}", center);
                var localRoot = new Node3D { Name = "SourceLocal", Transform = sliceTransform };
                chunk.AddChild(localRoot);
                var walls = new MeshBatch();
                var roofs = new MeshBatch();
                foreach (var (ring, height, tint, key) in kv.Value)
                {
                    float y0 = slice.SourceGroundY, y1 = slice.SourceGroundY + height;
                    for (int j = 0; j < ring.Length; j++)
                    {
                        int next = (j + 1) % ring.Length;
                        Vector3 a = new(ring[j].X, y0, ring[j].Y);
                        Vector3 b = new(ring[next].X, y0, ring[next].Y);
                        Vector3 c = new(ring[next].X, y1, ring[next].Y);
                        Vector3 d = new(ring[j].X, y1, ring[j].Y);
                        walls.QuadUV(a, b, c, d, key, key, key, key, tint);
                    }
                    int[] indices = Geometry2D.TriangulatePolygon(ring);
                    for (int k = 0; k + 2 < indices.Length; k += 3)
                    {
                        Vector2 pa = ring[indices[k]], pb = ring[indices[k + 1]], pc = ring[indices[k + 2]];
                        roofs.Tri(new Vector3(pa.X, y1, pa.Y), new Vector3(pb.X, y1, pb.Y),
                            new Vector3(pc.X, y1, pc.Y), tint.Darkened(0.48f), Vector3.Up);
                    }
                }
                if (!walls.IsEmpty)
                {
                    MeshInstance3D wallMi = walls.Commit(localRoot, "SliceHkWalls", wallMat, false);
                    wallMi.VisibilityRangeEnd = 0f;
                }
                if (!roofs.IsEmpty)
                {
                    MeshInstance3D roofMi = roofs.Commit(localRoot, "SliceHkRoofs", hkRoofMat, false);
                    roofMi.VisibilityRangeEnd = 0f;
                }
                yield return "铺设香港切片塔楼";
            }

            foreach (string stage in BuildHkWater(world, slice, sourceIndex, waterMask)) yield return stage;
            foreach (string stage in BuildHkLandmarks(world, slice, sourceIndex, sliceTransform, clearance, halfWidth)) yield return stage;
        }

        var roadCorridor = new RoadCorridor();
        foreach (var (width, points) in swissRoads)
            roadCorridor.AddPath(points, Mathf.Abs(width) * 0.5f, slice, sourceIndex);
        foreach (var (halfWidthRoad, points) in hkRoads)
            roadCorridor.AddPath(points, halfWidthRoad, slice, sourceIndex);
        foreach (string stage in BuildSkyline(world, slice, footprints, waterMask, roadCorridor, clearance, halfWidth))
            yield return stage;

        foreach (string stage in BuildGroundAndStreetsStages(world, slice, sourceIndex, waterMask, clearance, halfWidth, swissRoads, hkRoads, footprints, roadCorridor))
            yield return stage;
        foreach (string stage in BuildTreesStages(world, slice, sourceTrees, sourceIndex, footprints, clearance, halfWidth))
            yield return stage;
    }

    private static SwissData ReadSwiss(string root)
    {
        var data = new SwissData();
        using var reader = new BinaryReader(new MemoryStream(RuntimeAssets.GetBytes(root + "district.bin")));
        string magic = new(reader.ReadChars(4));
        if (magic != "GVA2" && magic != "ZRH1") throw new InvalidDataException("Unsupported Swiss district version: " + magic);
        int bc = reader.ReadInt32();
        for (int i = 0; i < bc; i++)
        {
            float height = reader.ReadSingle();
            data.Blocks.Add((ReadPoints(reader), height, i));
        }
        int shoreCount = reader.ReadInt32();
        for (int i = 0; i < shoreCount; i++)
        {
            bool bank = reader.ReadSingle() > 0.5f;
            data.Shore.Add((bank, ReadPoints(reader)));
        }
        int roadCount = reader.ReadInt32();
        for (int i = 0; i < roadCount; i++)
        {
            float width = reader.ReadSingle();
            data.Roads.Add((width, ReadPoints(reader)));
        }
        int treeCount = reader.ReadInt32();
        for (int i = 0; i < treeCount; i++)
        {
            float x = reader.ReadSingle(), z = reader.ReadSingle(), h = reader.ReadSingle();
            data.Trees.Add((new Vector2(x, z), h));
        }
        return data;
    }

    private static HkData ReadHk(string path)
    {
        var data = new HkData();
        using var reader = new BinaryReader(new MemoryStream(RuntimeAssets.GetBytes(path)));
        string magic = new(reader.ReadChars(4));
        if (magic != "HKD1") throw new InvalidDataException("Unsupported HK district version: " + magic);
        int tc = reader.ReadInt32();
        for (int i = 0; i < tc; i++)
        {
            float height = reader.ReadSingle();
            reader.ReadSingle();
            reader.ReadByte();
            int paletteIndex = reader.ReadByte();
            ushort n = reader.ReadUInt16();
            var ring = new Vector2[n];
            for (int j = 0; j < n; j++) ring[j] = new Vector2(reader.ReadSingle(), reader.ReadSingle());
            Color tint = HkPalette[paletteIndex % HkPalette.Length];
            Vector2 key = new(Mathf.PosMod(ring.Length > 0 ? ring[0].X * .01371f + ring[0].Y * .04313f : 0f, 1f), height);
            data.Blocks.Add((ring, height, tint, key));
        }
        int hcount = reader.ReadInt32();
        reader.BaseStream.Position += hcount * 24L;
        int pcount = reader.ReadInt32();
        reader.BaseStream.Position += pcount * 24L;
        int pkcount = reader.ReadInt32();
        reader.BaseStream.Position += pkcount * 24L;
        int bankCount = reader.ReadInt32();
        for (int i = 0; i < bankCount; i++)
        {
            ushort n = reader.ReadUInt16();
            reader.BaseStream.Position += n * 8L;
        }
        int roadCount = reader.ReadInt32();
        for (int i = 0; i < roadCount; i++)
        {
            float halfWidth = reader.ReadSingle();
            ushort n = reader.ReadUInt16();
            var points = new Vector2[n];
            for (int j = 0; j < n; j++) points[j] = new Vector2(reader.ReadSingle(), reader.ReadSingle());
            data.Roads.Add((halfWidth, points));
        }
        int treeCount = reader.ReadInt32();
        for (int i = 0; i < treeCount; i++)
        {
            float x = reader.ReadSingle(), z = reader.ReadSingle();
            data.Trees.Add((new Vector2(x, z), 6.7f + (i * 17) % 5));
        }
        return data;
    }

    private static Vector2[] ReadPoints(BinaryReader reader)
    {
        int n = reader.ReadInt32();
        var points = new Vector2[n];
        for (int i = 0; i < n; i++) points[i] = new Vector2(reader.ReadSingle(), reader.ReadSingle());
        return points;
    }

    private static IEnumerable<string> BuildSkyline(RaceWorld world, TrackRoute.EndlessCitySlice slice,
        List<(Rect2 Box, Vector2[] Poly)> footprints, WaterMask waterMask, RoadCorridor roads,
        RoutePolylineClearance clearance, float halfWidth)
    {
        var spec = SkylineConfig(slice.CityId);
        TrackRoute route = world.Route;
        var rng = new Random(unchecked(world.Def.Seed * 31 + slice.ZoneIndex * 997));
        var placed = new List<SkylinePlacement>();
        var occupied = new List<(Vector2 Center, float Radius)>();
        float start = slice.StartStation + 24f;
        float end = slice.EndStation - 24f;
        int attempts = 0;

        for (int side = -1; side <= 1; side += 2)
        {
            float phase = side > 0 ? 0.27f : 0.73f;
            for (float station = start + spec.Spacing * phase; station < end - 8f; station += spec.Spacing)
            {
                for (int attempt = 0; attempt < 6; attempt++)
                {
                    attempts++;
                    float s = Mathf.Clamp(station + ((float)rng.NextDouble() - 0.5f) * spec.Spacing * 0.60f,
                        start, end);
                    int sampleIndex = Mathf.Clamp(Mathf.RoundToInt(s / route.Ds), 0, route.Samples.Length - 1);
                    RouteSample sample = route.Samples[sampleIndex];
                    float lateral = Mathf.Lerp(spec.MinLat, spec.MaxLat, Mathf.Pow((float)rng.NextDouble(), 1.15f));
                    Vector3 position = sample.Pos + sample.Right * (side * (halfWidth + lateral));
                    position.Y = slice.RoadY - 0.08f;
                    float width = Mathf.Lerp(spec.MinWidth, spec.MaxWidth, (float)rng.NextDouble());
                    float depth = width * (0.72f + (float)rng.NextDouble() * 0.42f);
                    float radius = MathF.Sqrt(width * width + depth * depth) * 0.5f;
                    Vector2 xz = new(position.X, position.Z);

                    if (waterMask.Contains(MapWorldXZToSource(slice, position))) continue;
                    if (NearFootprint(footprints, xz, radius * 0.60f)) continue;
                    if (roads.Clearance(xz) < radius * 0.68f + 2f) continue;
                    if (!TowerClear(position, width, depth, sample.Tan, clearance, halfWidth + 7f)) continue;

                    bool overlaps = false;
                    for (int i = 0; i < occupied.Count; i++)
                    {
                        if (occupied[i].Center.DistanceSquaredTo(xz) < MathF.Pow(occupied[i].Radius + radius + 8f, 2f))
                        {
                            overlaps = true;
                            break;
                        }
                    }
                    if (overlaps) continue;

                    float yaw = Mathf.Atan2(sample.Tan.X, sample.Tan.Z)
                                + ((float)rng.NextDouble() - 0.5f) * 0.34f;
                    float height = Mathf.Lerp(spec.MinHeight, spec.MaxHeight,
                        Mathf.Pow((float)rng.NextDouble(), 1.18f));
                    if (rng.NextDouble() < spec.TallChance)
                        height *= 1.16f + (float)rng.NextDouble() * 0.24f;
                    placed.Add(new SkylinePlacement
                    {
                        Position = position,
                        Width = width,
                        Depth = depth,
                        Height = height,
                        Yaw = yaw,
                        Profile = rng.Next(CityTowerKit.ArchetypeCount),
                    });
                    occupied.Add((xz, radius));
                    AddWorldFootprint(footprints, xz, width, depth, yaw);
                    break;
                }
            }
        }

        var groups = new Dictionary<Vector2I, List<SkylinePlacement>>();
        foreach (SkylinePlacement tower in placed)
        {
            Vector2I key = CellOf(new Vector2(tower.Position.X, tower.Position.Z), 280f);
            if (!groups.TryGetValue(key, out List<SkylinePlacement>? group))
                groups[key] = group = new List<SkylinePlacement>();
            group.Add(tower);
        }

        ThemeStyle style = CloudBayDistricts.StyleFor(spec.StyleZone);
        Material towerBodyMat = PbrMaterialLibrary.CreateWorld(
            slice.CityId switch
            {
                "zurich" => "grey_clinker_brick",
                "lausanne" => "peeling_limewash",
                "hongkong" => "smooth_pale_concrete",
                _ => "painted_white_brick",
            },
            slice.CityId switch
            {
                "zurich" => new Color("#e0dcd4"),
                "lausanne" => new Color("#e6e0d4"),
                "hongkong" => new Color("#d6dade"),
                _ => new Color("#ece2d2"),
            }) ?? PbrMaterialLibrary.StreetFinish("smooth_pale_concrete");
        foreach (KeyValuePair<Vector2I, List<SkylinePlacement>> kv in groups)
        {
            Vector3 center = Vector3.Zero;
            foreach (SkylinePlacement tower in kv.Value) center += tower.Position;
            center /= Mathf.Max(1, kv.Value.Count);
            Node3D chunk = CreateChunk(world, $"SliceSkyline_{slice.CityId}_{kv.Key.X}_{kv.Key.Y}", center);
            var batch = new CityTowerKit.Batches();
            var towerRng = new Random(unchecked(world.Def.Seed + slice.ZoneIndex * 911
                                                + kv.Key.X * 31 + kv.Key.Y * 17));
            for (int i = 0; i < kv.Value.Count; i++)
            {
                SkylinePlacement tower = kv.Value[i];
                CityTowerKit.Build(batch, tower.Position, tower.Width, tower.Depth, tower.Height,
                    tower.Yaw, towerRng, style, i + spec.ProfileOffset);
            }
            batch.Commit(chunk, slice.ZoneIndex * 1000 + Mathf.Abs(kv.Key.X * 31 + kv.Key.Y * 17), style,
                castShadow: false, daylight: true, visibilityEnd: 0f, bodyMaterial: towerBodyMat);
            yield return "铺设城市合批天际线";
        }
        GD.Print($"[EndlessCitySliceKit] skyline city={slice.CityId} zone={slice.ZoneIndex} " +
                 $"placed={placed.Count} chunks={groups.Count} attempts={attempts} daylight=True shadow=False streamChunk=True texturedBody=True");
    }

    private static (float Spacing, float MinLat, float MaxLat, float MinWidth, float MaxWidth,
        float MinHeight, float MaxHeight, float TallChance, int StyleZone, int ProfileOffset)
        SkylineConfig(string cityId)
    {
        return cityId switch
        {
            "hongkong" => (110f, 138f, 245f, 20f, 36f, 58f, 165f, 0.34f, 1, 0),
            "zurich" => (144f, 135f, 250f, 18f, 30f, 36f, 92f, 0.20f, 3, 1),
            "lausanne" => (158f, 130f, 240f, 17f, 28f, 26f, 68f, 0.10f, 2, 3),
            _ => (152f, 135f, 250f, 17f, 29f, 30f, 82f, 0.14f, 0, 2),
        };
    }

    private static bool TowerClear(Vector3 position, float width, float depth, Vector3 tangent,
        RoutePolylineClearance clearance, float minClearance)
    {
        if (clearance.Distance(position) < minClearance) return false;
        float yaw = Mathf.Atan2(tangent.X, tangent.Z);
        float c = Mathf.Cos(yaw), s = Mathf.Sin(yaw);
        for (int ix = -1; ix <= 1; ix += 2)
        for (int iz = -1; iz <= 1; iz += 2)
        {
            float lx = ix * width * 0.5f, lz = iz * depth * 0.5f;
            Vector3 corner = new(position.X + lx * c + lz * s, position.Y,
                position.Z - lx * s + lz * c);
            if (clearance.Distance(corner) < minClearance) return false;
        }
        return true;
    }

    private static bool NearFootprint(List<(Rect2 Box, Vector2[] Poly)> footprints, Vector2 p, float radius)
    {
        for (int i = 0; i < footprints.Count; i++)
            if (footprints[i].Box.Grow(radius).HasPoint(p)) return true;
        return false;
    }

    private static void AddWorldFootprint(List<(Rect2 Box, Vector2[] Poly)> footprints,
        Vector2 center, float width, float depth, float yaw)
    {
        float c = Mathf.Cos(yaw), s = Mathf.Sin(yaw);
        var poly = new Vector2[4];
        float minX = float.MaxValue, minZ = float.MaxValue, maxX = float.MinValue, maxZ = float.MinValue;
        for (int i = 0; i < 4; i++)
        {
            float lx = (i is 0 or 3 ? -0.5f : 0.5f) * width;
            float lz = (i is 0 or 1 ? -0.5f : 0.5f) * depth;
            Vector2 p = new(center.X + lx * c + lz * s, center.Y - lx * s + lz * c);
            poly[i] = p;
            minX = Mathf.Min(minX, p.X); maxX = Mathf.Max(maxX, p.X);
            minZ = Mathf.Min(minZ, p.Y); maxZ = Mathf.Max(maxZ, p.Y);
        }
        footprints.Add((new Rect2(minX, minZ, maxX - minX, maxZ - minZ), poly));
    }

    private static Vector2 MapWorldXZToSource(TrackRoute.EndlessCitySlice slice, Vector3 world)
    {
        float c = Mathf.Cos(slice.YawRad), s = Mathf.Sin(slice.YawRad);
        float wx = world.X / Mathf.Max(0.0001f, slice.Scale) - slice.RawAnchor.X;
        float wz = world.Z / Mathf.Max(0.0001f, slice.Scale) - slice.RawAnchor.Y;
        return slice.SourceOrigin + new Vector2(c * wx + s * wz, -s * wx + c * wz);
    }

    private static IEnumerable<string> BuildHkWater(RaceWorld world, TrackRoute.EndlessCitySlice slice,
        SourceIndex sourceIndex, WaterMask waterMask)
    {
        const string path = HkRoot + "routes/harbour.bin";
        var buckets = new Dictionary<Vector2I, List<(Vector3 A, Vector3 B, Vector3 C, float E0, float E1, float E2)>>();
        float waterY = slice.RoadY - 0.55f;
        using (var reader = new BinaryReader(new MemoryStream(RuntimeAssets.GetBytes(path))))
        {
            string magic = new(reader.ReadChars(4));
            if (magic != "HKW2") throw new InvalidDataException("Unsupported harbour version: " + magic);
            reader.ReadSingle();
            int count = reader.ReadInt32();
            for (int i = 0; i < count; i++)
            {
                float x0 = reader.ReadSingle(), z0 = reader.ReadSingle(), e0 = reader.ReadSingle();
                float x1 = reader.ReadSingle(), z1 = reader.ReadSingle(), e1 = reader.ReadSingle();
                float x2 = reader.ReadSingle(), z2 = reader.ReadSingle(), e2 = reader.ReadSingle();
                var centroid = new Vector2((x0 + x1 + x2) / 3f, (z0 + z1 + z2) / 3f);
                float near = sourceIndex.Query(centroid).Distance;
                if (near > 220f) continue;
                waterMask.Add(new[] { new Vector2(x0, z0), new Vector2(x1, z1), new Vector2(x2, z2) });
                Vector3 pa = MapFlat(slice, new Vector2(x0, z0), waterY);
                Vector3 pb = MapFlat(slice, new Vector2(x1, z1), waterY);
                Vector3 pc = MapFlat(slice, new Vector2(x2, z2), waterY);
                var cell = CellOf(centroid, 300f);
                if (!buckets.TryGetValue(cell, out var list))
                    buckets[cell] = list = new List<(Vector3, Vector3, Vector3, float, float, float)>();
                list.Add((pa, pb, pc, e0, e1, e2));
            }
        }

        Material waterMat = HongKongHarbour.CreateMaterial(waterY, false);
        foreach (var kv in buckets)
        {
            var st = new SurfaceTool();
            st.Begin(Mesh.PrimitiveType.Triangles);
            Vector3 sum = Vector3.Zero;
            foreach (var (a, b, c, e0, e1, e2) in kv.Value)
            {
                sum += (a + b + c) / 3f;
                st.SetNormal(Vector3.Up); st.SetUV(new Vector2(e0, 0f)); st.AddVertex(a);
                st.SetNormal(Vector3.Up); st.SetUV(new Vector2(e1, 0f)); st.AddVertex(b);
                st.SetNormal(Vector3.Up); st.SetUV(new Vector2(e2, 0f)); st.AddVertex(c);
            }
            Node3D chunk = CreateChunk(world, $"SliceHkHarbour_{kv.Key.X}_{kv.Key.Y}", sum / Mathf.Max(1, kv.Value.Count));
            var mi = new MeshInstance3D
            {
                Name = "SliceHarbourWater",
                Mesh = st.Commit(),
                MaterialOverride = waterMat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                VisibilityRangeEnd = 0f,
            };
            chunk.AddChild(mi);
            yield return "注入切片维多利亚港水面";
        }
    }

    private static IEnumerable<string> BuildHkLandmarks(RaceWorld world, TrackRoute.EndlessCitySlice slice,
        SourceIndex sourceIndex, Transform3D sliceTransform, RoutePolylineClearance clearance, float halfWidth)
    {
        var placed = new List<(Node3D Model, Vector3 WorldCenter)>();
        foreach (string[] fields in HongKongWorkshop.Rows("routes/harbour.csv"))
        {
            if (placed.Count >= 14) break;
            if (fields.Length < 4) continue;
            string id = fields[0];
            float dy = float.Parse(fields[1], CultureInfo.InvariantCulture);
            float dx = float.Parse(fields[2], CultureInfo.InvariantCulture);
            float dz = float.Parse(fields[3], CultureInfo.InvariantCulture);
            if (sourceIndex.Query(new Vector2(dx, dz)).Distance > 280f) continue;

            Node3D? model = HongKongWorkshop.LoadNightResource<PackedScene>(id + ".scn")?.Instantiate<Node3D>();
            model ??= RuntimeAssets.Instantiate(HkRoot + "workshop/" + id + "/" + id + ".gltf", castShadows: false);
            if (model == null) continue;
            model.Name = "SliceLandmark_" + CleanName(id);
            model.Position += new Vector3(dx, dy, dz);
            Aabb localBox = RuntimeAssets.ComputeAabb(model);
            Transform3D modelWorld = sliceTransform * model.Transform;
            Aabb worldBox = modelWorld * localBox;
            Vector3 p = worldBox.Position, e = worldBox.End;
            bool blocked = false;
            for (int mask = 0; mask < 8 && !blocked; mask++)
            {
                var corner = new Vector3((mask & 1) != 0 ? e.X : p.X, (mask & 2) != 0 ? e.Y : p.Y,
                    (mask & 4) != 0 ? e.Z : p.Z);
                if (clearance.Distance(corner) < halfWidth + 5f) blocked = true;
            }
            Vector3 center = worldBox.Position + worldBox.Size * 0.5f;
            if (blocked || clearance.Distance(center) < halfWidth + 5f)
            {
                model.Free();
                continue;
            }
            SetVisibilityZero(model);
            SetShadowsOff(model);
            placed.Add((model, center));
            yield return "载入切片香港地标";
        }

        var groups = new Dictionary<Vector2I, List<(Node3D Model, Vector3 WorldCenter)>>();
        foreach (var item in placed)
        {
            var key = new Vector2I(Mathf.FloorToInt(item.WorldCenter.X / 300f), Mathf.FloorToInt(item.WorldCenter.Z / 300f));
            if (!groups.TryGetValue(key, out var list))
                groups[key] = list = new List<(Node3D, Vector3)>();
            list.Add(item);
        }
        int treeGroupIndex = 0;
        foreach (var kv in groups)
        {
            if (++treeGroupIndex % 5 == 0) yield return "种植切片行道树";
            Vector3 sum = Vector3.Zero;
            foreach (var item in kv.Value) sum += item.WorldCenter;
            Node3D chunk = CreateChunk(world, $"SliceHkLandmarks_{kv.Key.X}_{kv.Key.Y}", sum / Mathf.Max(1, kv.Value.Count));
            var localRoot = new Node3D { Name = "SourceLocal", Transform = sliceTransform };
            chunk.AddChild(localRoot);
            foreach (var (model, _) in kv.Value) localRoot.AddChild(model);
        }
    }

    private static IEnumerable<string> BuildGroundAndStreetsStages(RaceWorld world, TrackRoute.EndlessCitySlice slice,
        SourceIndex sourceIndex, WaterMask waterMask, RoutePolylineClearance clearance, float halfWidth,
        List<(float Width, Vector2[] Points)> swissRoads, List<(float HalfWidth, Vector2[] Points)> hkRoads,
        List<(Rect2 Box, Vector2[] Poly)> footprints, RoadCorridor roadCorridor)
    {
        TrackRoute sliceRoute = world.Route;
        Vector2[] pts = slice.SourcePoints;
        float minX = float.MaxValue, minZ = float.MaxValue, maxX = float.MinValue, maxZ = float.MinValue;
        foreach (Vector2 p in pts)
        {
            minX = Mathf.Min(minX, p.X); maxX = Mathf.Max(maxX, p.X);
            minZ = Mathf.Min(minZ, p.Y); maxZ = Mathf.Max(maxZ, p.Y);
        }
        const float cellSize = 24f;
        const float bucketSize = 240f;
        int gx0 = Mathf.FloorToInt((minX - 220f) / cellSize), gx1 = Mathf.FloorToInt((maxX + 220f) / cellSize);
        int gz0 = Mathf.FloorToInt((minZ - 220f) / cellSize), gz1 = Mathf.FloorToInt((maxZ + 220f) / cellSize);
        var emitted = new HashSet<(int X, int Z)>();
        var bucketByCell = new Dictionary<(int X, int Z), Vector2I>();
        var groundBuckets = new Dictionary<Vector2I, MeshBatch>();
        float topY = slice.RoadY - 0.07f, skirtBottomY = slice.RoadY - 26f;
        bool hk = slice.CityId == "hongkong";
        Color stoneA = hk ? new Color("#d4d1c8") : new Color("#e2dccd");
        Color stoneB = hk ? new Color("#c6c2b8") : new Color("#d5cdbd");

        Vector2I WorldBucket(Vector2 sourcePoint)
        {
            Vector3 wp = MapFlat(slice, sourcePoint, topY);
            return new Vector2I(Mathf.FloorToInt(wp.X / bucketSize), Mathf.FloorToInt(wp.Z / bucketSize));
        }

        for (int gx = gx0; gx <= gx1; gx++)
        {
            for (int gz = gz0; gz <= gz1; gz++)
            {
                float x0 = gx * cellSize, z0 = gz * cellSize;
                var center = new Vector2(x0 + cellSize * 0.5f, z0 + cellSize * 0.5f);
                var (dist, arc) = sourceIndex.Query(center);
                if (dist > 205f || arc < -10f || arc > 5410f) continue;
                Vector2 p00 = new(x0, z0), p10 = new(x0 + cellSize, z0);
                Vector2 p11 = new(x0 + cellSize, z0 + cellSize), p01 = new(x0, z0 + cellSize);
                if (waterMask.Contains(center) || waterMask.Contains(p00) || waterMask.Contains(p10) ||
                    waterMask.Contains(p11) || waterMask.Contains(p01)) continue;
                Vector3 w00 = MapFlat(slice, p00, topY), w10 = MapFlat(slice, p10, topY);
                Vector3 w11 = MapFlat(slice, p11, topY), w01 = MapFlat(slice, p01, topY);
                bool roadClash = false;
                foreach (Vector3 wp in new[] { w00, w10, w11, w01 })
                {
                    float d = clearance.Query(wp, out float roadY, out _);
                    if (d < halfWidth + 16f && Mathf.Abs(roadY - slice.RoadY) > 1.5f) { roadClash = true; break; }
                }
                if (roadClash) continue;
                float shade = ExteriorWallMaterial.Hash01(gx * 31 + gz, center, 0x77A51u);
                Vector2I bucket = WorldBucket(center);
                if (!groundBuckets.TryGetValue(bucket, out MeshBatch? gb))
                    groundBuckets[bucket] = gb = new MeshBatch();
                gb.Quad(w00, w10, w11, w01, stoneA.Lerp(stoneB, shade), Vector3.Up);
                emitted.Add((gx, gz));
                bucketByCell[(gx, gz)] = bucket;
            }
            if ((gx - gx0) % 8 == 7) yield return "铺设切片铺装地块";
        }

        Color skirtColor = stoneB.Darkened(0.12f);
        foreach (var (gx, gz) in emitted)
        {
            float x0 = gx * cellSize, z0 = gz * cellSize;
            MeshBatch ground = groundBuckets[bucketByCell[(gx, gz)]];
            EmitSkirt(gx + 1, gz, new Vector2(x0 + cellSize, z0), new Vector2(x0 + cellSize, z0 + cellSize));
            EmitSkirt(gx, gz + 1, new Vector2(x0 + cellSize, z0 + cellSize), new Vector2(x0, z0 + cellSize));
            EmitSkirt(gx - 1, gz, new Vector2(x0, z0 + cellSize), new Vector2(x0, z0));
            EmitSkirt(gx, gz - 1, new Vector2(x0, z0), new Vector2(x0 + cellSize, z0));

            void EmitSkirt(int nx, int nz, Vector2 a, Vector2 b)
            {
                if (emitted.Contains((nx, nz))) return;
                Vector3 ta = MapFlat(slice, a, topY), tb = MapFlat(slice, b, topY);
                Vector3 ba = new(ta.X, skirtBottomY, ta.Z), bb = new(tb.X, skirtBottomY, tb.Z);
                ground.Quad(ta, tb, bb, ba, skirtColor);
            }
        }

        Node3D grassRoot = new Node3D { Name = $"SliceGrassRoot_{slice.CityId}" };
        world.AddChild(grassRoot);
        ImageTexture? grassCoverage = null;
        Vector4 grassBounds = new Vector4(0f, 0f, 1f, 1f);
        float grassY = slice.RoadY - 0.045f;
        ShaderMaterial? sliceGrassMat;
        if (hk)
        {
            var cellRoots = new Dictionary<Vector2I, List<Vector3>>();
            var grassRng = new Random(unchecked(world.Def.Seed + slice.ZoneIndex * 331));
            for (float st = slice.StartStation + 16f; st < slice.EndStation - 16f; st += 3.2f)
            {
                if (world.IsInsideTunnel(st)) continue;
                int si = Mathf.Clamp(Mathf.RoundToInt(st / sliceRoute.Ds), 0, sliceRoute.Samples.Length - 1);
                RouteSample rs = sliceRoute.Samples[si];
                if (Mathf.Abs(rs.Pos.Y - slice.RoadY) > 2.5f) continue;
                foreach (float side in new[] { -1f, 1f })
                {
                    for (float lat = halfWidth + 4.6f; lat <= halfWidth + 13.5f; lat += 1.9f)
                    {
                        Vector3 p = rs.Pos + rs.Right * (side * (lat + (grassRng.NextSingle() - 0.5f) * 0.8f));
                        p.Y = grassY;
                        Vector2 pxz = new Vector2(p.X, p.Z);
                        Vector2 src = MapWorldXZToSource(slice, p);
                        var q = sourceIndex.Query(src);
                        if (q.Distance > 200f || q.Arc < 12f || q.Arc > 5390f) continue;
                        if (clearance.Distance(p) < halfWidth + 4.2f) continue;
                        if (roadCorridor.Clearance(pxz) < 4.0f) continue;
                        if (waterMask.Contains(src)) continue;
                        if (NearFootprint(footprints, pxz, 1.2f)) continue;
                        Vector2I cell = CellOf(pxz, 24f);
                        if (!cellRoots.TryGetValue(cell, out List<Vector3>? list))
                            cellRoots[cell] = list = new List<Vector3>();
                        list.Add(p);
                    }
                }
            }
            var tiles = new List<Vector3[]>();
            foreach (var kv in cellRoots) tiles.Add(kv.Value.ToArray());
            sliceGrassMat = GenevaGrass.Build(world, out grassCoverage, out grassBounds,
                overrideTiles: tiles, parent: grassRoot, meshCityId: slice.CityId);
        }
        else
        {
            sliceGrassMat = GenevaGrass.Build(world, out grassCoverage, out grassBounds,
                $"res://assets/models/{slice.CityId}/grass.bin",
                mapRoot: r => MapFlat(slice, new Vector2(r.X, r.Z), grassY),
                acceptWorldRoot: w =>
                {
                    Vector2 pxz = new Vector2(w.X, w.Z);
                    Vector2 src = MapWorldXZToSource(slice, w);
                    var q = sourceIndex.Query(src);
                    if (q.Distance > 205f || q.Arc < 12f || q.Arc > 5390f) return false;
                    if (clearance.Distance(w) < halfWidth + 4.2f) return false;
                    if (roadCorridor.Clearance(pxz) < 3.5f) return false;
                    if (waterMask.Contains(src)) return false;
                    if (NearFootprint(footprints, pxz, 1.0f)) return false;
                    return true;
                },
                parent: grassRoot, meshCityId: slice.CityId);
        }
        if (sliceGrassMat != null) world.GrassMaterial = sliceGrassMat;
        yield return "铺设切片真实草带与草簇";

        string groundPavingKey = slice.CityId == "lausanne" ? "historic_fan_cobble" : "modern_granite_paving";
        Material groundMat = GenevaGround.CreateMaterial(groundPavingKey, grassCoverage, grassBounds);
        Material streetMat = PbrMaterialLibrary.StreetFinish(hk ? "smooth_pale_concrete" : "modern_granite_paving");

        foreach (var kv in groundBuckets)
        {
            Vector3 center = new((kv.Key.X + 0.5f) * bucketSize, topY - 4f, (kv.Key.Y + 0.5f) * bucketSize);
            Node3D chunk = CreateChunk(world, $"SliceGroundChunk_{slice.CityId}_{kv.Key.X}_{kv.Key.Y}", center);
            MeshInstance3D mi = kv.Value.Commit(chunk, $"GroundPlane_Slice_{slice.CityId}_{kv.Key.X}_{kv.Key.Y}", groundMat, false);
            mi.VisibilityRangeEnd = 0f;
        }
        yield return "铺设带贴图城市地坪";

        var streetBuckets = new Dictionary<Vector2I, MeshBatch>();
        Color asphalt = new("#8c9094"), railColor = new("#b4b8bc");
        float streetY = slice.RoadY - 0.04f;
        MeshBatch StreetBucketFor(Vector3 a, Vector3 b)
        {
            Vector3 midW = (a + b) * 0.5f;
            var key = new Vector2I(Mathf.FloorToInt(midW.X / bucketSize), Mathf.FloorToInt(midW.Z / bucketSize));
            if (!streetBuckets.TryGetValue(key, out MeshBatch? mb))
                streetBuckets[key] = mb = new MeshBatch();
            return mb;
        }
        void StreetQuad(Vector3 a, Vector3 b, Vector3 leftOff, Vector3 rightOff, Color color)
        {
            float length = a.DistanceTo(b);
            if (length < 0.05f) return;
            float v0 = 0f, v1 = length / 3.6f;
            StreetBucketFor(a, b).QuadUV(a + leftOff, b + leftOff, b + rightOff, a + rightOff,
                new Vector2(0f, v0), new Vector2(0f, v1), new Vector2(1f, v1), new Vector2(1f, v0), color, Vector3.Up);
        }
        bool StreetClear(Vector3 a, Vector3 b, float extra)
        {
            Vector3 m = (a + b) * 0.5f;
            Vector3 q = a.Lerp(b, 0.25f), r = a.Lerp(b, 0.75f);
            return clearance.Distance(a) >= extra && clearance.Distance(q) >= extra
                   && clearance.Distance(m) >= extra && clearance.Distance(r) >= extra
                   && clearance.Distance(b) >= extra;
        }
        int swissRoadCounter = 0;
        foreach (var (width, path) in swissRoads)
        {
            for (int i = 1; i < path.Length; i++)
            {
                Vector2 a2 = path[i - 1], b2 = path[i];
                Vector2 mid = (a2 + b2) * 0.5f;
                if (sourceIndex.Query(mid).Distance > 240f) continue;
                if (width > 0f)
                {
                    Vector3 a = MapFlat(slice, a2, streetY), b = MapFlat(slice, b2, streetY);
                    Vector3 d = b - a; d.Y = 0f;
                    if (d.LengthSquared() < 0.04f) continue;
                    Vector3 dir = d.Normalized();
                    Vector3 perp = new Vector3(-dir.Z, 0f, dir.X);
                    if (!StreetClear(a, b, halfWidth + width * 0.5f + 2.5f)) continue;
                    Vector3 off = perp * (width * 0.5f);
                    StreetQuad(a, b, -off, off, asphalt);
                }
                else if (width < 0f)
                {
                    float railY = slice.RoadY - 0.03f;
                    Vector3 a = MapFlat(slice, a2, railY), b = MapFlat(slice, b2, railY);
                    Vector3 d = b - a; d.Y = 0f;
                    if (d.LengthSquared() < 0.04f) continue;
                    Vector3 dir = d.Normalized();
                    Vector3 perp = new Vector3(-dir.Z, 0f, dir.X);
                    if (!StreetClear(a, b, halfWidth + 3f)) continue;
                    foreach (float side in new[] { -0.5f, 0.5f })
                    {
                        Vector3 ro = perp * 0.045f;
                        StreetQuad(a + perp * side, b + perp * side, -ro, ro, railColor);
                    }
                }
            }
            if (++swissRoadCounter % 32 == 0) yield return "铺设切片支路与轨道";
        }
        int hkRoadCounter = 0;
        foreach (var (halfW, path) in hkRoads)
        {
            for (int i = 1; i < path.Length; i++)
            {
                Vector2 a2 = path[i - 1], b2 = path[i];
                if (sourceIndex.Query((a2 + b2) * 0.5f).Distance > 240f) continue;
                Vector3 a = MapFlat(slice, a2, streetY), b = MapFlat(slice, b2, streetY);
                Vector3 d = b - a; d.Y = 0f;
                if (d.LengthSquared() < 0.04f) continue;
                Vector3 dir = d.Normalized();
                Vector3 perp = new Vector3(-dir.Z, 0f, dir.X);
                if (!StreetClear(a, b, halfWidth + halfW + 2.5f)) continue;
                Vector3 off = perp * halfW;
                StreetQuad(a, b, -off, off, asphalt);
            }
            if (++hkRoadCounter % 32 == 0) yield return "铺设香港切片街道";
        }
        foreach (var kv in streetBuckets)
        {
            Vector3 center = new((kv.Key.X + 0.5f) * bucketSize, streetY, (kv.Key.Y + 0.5f) * bucketSize);
            Node3D chunk = CreateChunk(world, $"SliceStreetChunk_{slice.CityId}_{kv.Key.X}_{kv.Key.Y}", center);
            MeshInstance3D mi = kv.Value.Commit(chunk, $"RoadShoulders_SliceStreet_{slice.CityId}_{kv.Key.X}_{kv.Key.Y}", streetMat, false);
            mi.VisibilityRangeEnd = 0f;
        }
        yield return "提交切片支路";
    }

    private static IEnumerable<string> BuildTreesStages(RaceWorld world, TrackRoute.EndlessCitySlice slice,
        List<(Vector2 Point, float Height)> sourceTrees, SourceIndex sourceIndex,
        List<(Rect2 Box, Vector2[] Poly)> footprints, RoutePolylineClearance clearance, float halfWidth)
    {
        var specs = new List<CityTreeKit.TreeSpec>();
        for (int i = 0; i < sourceTrees.Count; i++)
        {
            Vector2 p = sourceTrees[i].Point;
            var (dist, _) = sourceIndex.Query(p);
            if (dist > 215f) continue;
            Vector3 pos = slice.MapSource(new Vector3(p.X, slice.SourceGroundY - 0.08f, p.Y));
            pos.Y = slice.RoadY - 0.08f;
            if (clearance.Distance(pos) < halfWidth + 7.5f || InsideFootprints(footprints, pos)) continue;
            float h = Mathf.Clamp(sourceTrees[i].Height, 4.5f, 24f);
            specs.Add(new CityTreeKit.TreeSpec(pos, h, 0.82f, i * 2.4f, CityTreeKit.TreeSpecies.Oak, i & 1));
        }

        RouteSample[] samples = world.Route.Samples;
        float startS = slice.StartStation + 30f, endS = slice.EndStation - 30f;
        if (samples.Length > 1 && endS > startS)
        {
            float ds = world.Route.Ds > 0.01f ? world.Route.Ds : 2f;
            for (int k = 0; startS + k * 50f <= endS; k++)
            {
                float s = startS + k * 50f;
                int idx = Mathf.Clamp(Mathf.RoundToInt(s / ds), 0, samples.Length - 1);
                RouteSample smp = samples[idx];
                float side = k % 2 == 0 ? 1f : -1f;
                Vector3 pos = smp.Pos + smp.Right * (side * (halfWidth + 6.5f));
                pos.Y = slice.RoadY - 0.08f;
                if (clearance.Distance(pos) < halfWidth + 5.5f || InsideFootprints(footprints, pos)) continue;
                specs.Add(new CityTreeKit.TreeSpec(pos, 7.5f + (k % 4) * 0.55f, 0.85f, k * 2.4f,
                    CityTreeKit.TreeSpecies.Oak, k & 1));
            }
        }

        var groups = new Dictionary<Vector2I, List<CityTreeKit.TreeSpec>>();
        foreach (CityTreeKit.TreeSpec spec in specs)
        {
            var key = new Vector2I(Mathf.FloorToInt(spec.BasePosition.X / 280f), Mathf.FloorToInt(spec.BasePosition.Z / 280f));
            if (!groups.TryGetValue(key, out var list))
                groups[key] = list = new List<CityTreeKit.TreeSpec>();
            list.Add(spec);
        }
        int treeGroupIndex = 0;
        foreach (var kv in groups)
        {
            Vector3 sum = Vector3.Zero;
            foreach (CityTreeKit.TreeSpec spec in kv.Value) sum += spec.BasePosition;
            Node3D chunk = CreateChunk(world, $"SliceTrees_{slice.CityId}_{kv.Key.X}_{kv.Key.Y}", sum / Mathf.Max(1, kv.Value.Count));
            treeGroupIndex++;
            var parentIdentityNodeAddedToWorld = new Node3D { Name = "SliceTreeIdentityRoot_" + slice.CityId };
            chunk.AddChild(parentIdentityNodeAddedToWorld);
            CityTreeKit.BuildLayered(CityTreeKit.TreeLod.Street, kv.Value, parentIdentityNodeAddedToWorld, compactStreetFar: true);
            if (treeGroupIndex % 5 == 0) yield return "种植切片行道树";
        }
        yield return "切片行道树完成";
    }

    private static bool AcceptBuilding(Vector2[] ring, SourceIndex sourceIndex,
        RoutePolylineClearance clearance, float halfWidth, TrackRoute.EndlessCitySlice slice)
    {
        if (ring.Length < 3) return false;
        Vector2 centroid = Centroid(ring);
        var (dist, arc) = sourceIndex.Query(centroid);
        if (dist > 210f || arc < 15f || arc > 5385f) return false;
        float limit = halfWidth + 4f;
        for (int j = 0; j < ring.Length; j++)
        {
            Vector2 a2 = ring[j], b2 = ring[(j + 1) % ring.Length];
            Vector3 a = slice.MapSource(new Vector3(a2.X, slice.SourceGroundY - 0.08f, a2.Y));
            Vector3 b = slice.MapSource(new Vector3(b2.X, slice.SourceGroundY - 0.08f, b2.Y));
            float length = a.DistanceTo(b);
            int steps = Mathf.Max(1, Mathf.CeilToInt(length / 3f));
            for (int s = 0; s <= steps; s++)
                if (clearance.Distance(a.Lerp(b, (float)s / steps)) < limit) return false;
        }
        return true;
    }

    private static void AddFootprint(List<(Rect2 Box, Vector2[] Poly)> footprints,
        Vector2[] ring, TrackRoute.EndlessCitySlice slice, float baseY)
    {
        var poly = new Vector2[ring.Length];
        float minX = float.MaxValue, minZ = float.MaxValue, maxX = float.MinValue, maxZ = float.MinValue;
        for (int i = 0; i < ring.Length; i++)
        {
            Vector3 w = slice.MapSource(new Vector3(ring[i].X, slice.SourceGroundY, ring[i].Y));
            poly[i] = new Vector2(w.X, w.Z);
            minX = Mathf.Min(minX, poly[i].X); maxX = Mathf.Max(maxX, poly[i].X);
            minZ = Mathf.Min(minZ, poly[i].Y); maxZ = Mathf.Max(maxZ, poly[i].Y);
        }
        footprints.Add((new Rect2(minX, minZ, maxX - minX, maxZ - minZ), poly));
    }

    private static bool InsideFootprints(List<(Rect2 Box, Vector2[] Poly)> footprints, Vector3 pos)
    {
        var p = new Vector2(pos.X, pos.Z);
        foreach (var (box, poly) in footprints)
            if (box.HasPoint(p) && Geometry2D.IsPointInPolygon(p, poly)) return true;
        return false;
    }

    private static Vector3 BucketWorldCenter(TrackRoute.EndlessCitySlice slice,
        List<(Vector2[] Ring, float Height, int Index)> items, float sourceY)
    {
        Vector3 sum = Vector3.Zero;
        foreach (var item in items)
        {
            Vector2 c = Centroid(item.Ring);
            sum += slice.MapSource(new Vector3(c.X, sourceY, c.Y));
        }
        return sum / Mathf.Max(1, items.Count);
    }

    private static Vector3 MapFlat(TrackRoute.EndlessCitySlice slice, Vector2 xz, float worldY)
    {
        Vector3 m = slice.MapSource(new Vector3(xz.X, slice.SourceGroundY, xz.Y));
        return new Vector3(m.X, worldY, m.Z);
    }

    private static Vector2 Centroid(Vector2[] ring)
    {
        Vector2 sum = Vector2.Zero;
        foreach (Vector2 p in ring) sum += p;
        return ring.Length > 0 ? sum / ring.Length : Vector2.Zero;
    }

    private static Vector2I CellOf(Vector2 p, float cellSize) =>
        new(Mathf.FloorToInt(p.X / cellSize), Mathf.FloorToInt(p.Y / cellSize));

    private static Transform3D MakeSourceTransform(TrackRoute.EndlessCitySlice slice)
    {
        float c = Mathf.Cos(slice.YawRad), s = Mathf.Sin(slice.YawRad), scale = slice.Scale;
        Vector2 so = slice.SourceOrigin, ra = slice.RawAnchor;
        var basis = new Basis(new Vector3(scale * c, 0f, scale * s), Vector3.Up, new Vector3(-scale * s, 0f, scale * c));
        var origin = new Vector3(scale * (ra.X - (c * so.X - s * so.Y)), slice.RoadY - slice.SourceGroundY,
            scale * (ra.Y - (s * so.X + c * so.Y)));
        return new Transform3D(basis, origin);
    }

    private static Node3D CreateChunk(RaceWorld world, string name, Vector3 center)
    {
        var chunk = new Node3D { Name = name };
        SetChunkMeta(chunk, center);
        world.AddChild(chunk);
        return chunk;
    }

    private static void SetChunkMeta(Node3D chunk, Vector3 center)
    {
        chunk.SetMeta("apex_stream_chunk", true);
        chunk.SetMeta("apex_stream_center", center);
        chunk.SetMeta("apex_preload_ahead", 900f);
        chunk.SetMeta("apex_retain_behind", 240f);
        chunk.SetMeta("apex_preload_radius", 420f);
    }

    private static void SetShadowsOff(Node node)
    {
        if (node is GeometryInstance3D gi) gi.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        foreach (Node child in node.GetChildren()) SetShadowsOff(child);
    }

    private static void SetVisibilityZero(Node node)
    {
        if (node is GeometryInstance3D gi) gi.VisibilityRangeEnd = 0f;
        foreach (Node child in node.GetChildren()) SetVisibilityZero(child);
    }

    private static bool WaterTriClear(Vector3 p0, Vector3 p1, Vector3 p2, RoutePolylineClearance clearance, float minDist)
    {
        float maxEdge = Mathf.Max(p0.DistanceTo(p1), Mathf.Max(p1.DistanceTo(p2), p2.DistanceTo(p0)));
        int n = Mathf.Clamp(Mathf.CeilToInt(maxEdge / 35f), 2, 16);
        for (int i = 0; i <= n; i++)
        for (int j = 0; j <= n - i; j++)
        {
            float b0 = (float)i / n, b1 = (float)j / n, b2 = 1f - b0 - b1;
            Vector3 q = p0 * b0 + p1 * b1 + p2 * b2;
            if (clearance.Distance(q) < minDist) return false;
        }
        return true;
    }

    private static string CleanName(string id)
    {
        var chars = id.ToCharArray();
        for (int i = 0; i < chars.Length; i++)
            if (!char.IsLetterOrDigit(chars[i])) chars[i] = '_';
        return new string(chars);
    }
}
