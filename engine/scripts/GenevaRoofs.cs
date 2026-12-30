using Godot;
using System;
using System.Buffers.Binary;
using System.Collections.Generic;

namespace ApexOverflowNative;

/// <summary>Surveyed roof faces and gable ends fitted to the racing district at bake time.</summary>
internal sealed class GenevaRoofs
{
    private const string Asset = "res://assets/models/geneva/roofs.bin";
    private readonly record struct Roof(int Index, int Offset, float Height, Vector2[] Ring);

    private readonly RaceWorld _world;
    private readonly Dictionary<int, int> _offsets = new();
    private readonly Dictionary<Vector2I, List<Roof>> _blocks = new();
    private byte[] _bytes = [];
    private int _records, _matched, _faces, _skirts;

    public GenevaRoofs(RaceWorld world, string path = Asset)
    {
        _world = world;
        if (!RuntimeAssets.Exists(path)) return;
        byte[] bytes = RuntimeAssets.GetBytes(path);
        if (bytes.Length < 8 || !bytes.AsSpan(0, 4).SequenceEqual("GVR1"u8)) return;
        _records = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(4));
        int offset = 8;
        for (int record = 0; record < _records; record++)
        {
            if (bytes.Length - offset < 20) break;
            int index = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(offset));
            int faces = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(offset + 12));
            int edges = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(offset + 16));
            long length = 20 + faces * 36L + edges * 24L;
            if (faces < 0 || edges < 0 || length > bytes.Length - offset) break;
            if (index >= 0 && faces > 0) _offsets.TryAdd(index, offset);
            offset += (int)length;
        }
        if (_offsets.Count != _records || offset != bytes.Length)
            GD.PushWarning($"[{world.Def.Layout}Roofs] indexed {_offsets.Count} of {_records} records in {path}");
        _bytes = bytes;
    }

    public bool Add(Vector2[] ring, float height, int index)
    {
        if (ring.Length < 3 || !_offsets.Remove(index, out int offset)) return false;
        var anchor = new Vector2(BinaryPrimitives.ReadSingleLittleEndian(_bytes.AsSpan(offset + 4)),
            BinaryPrimitives.ReadSingleLittleEndian(_bytes.AsSpan(offset + 8)));
        if (!anchor.IsFinite() || anchor.DistanceSquaredTo(ring[0]) >= 0.05f * 0.05f) return false;
        var cell = (Vector2I)(anchor / 260f).Floor();
        if (!_blocks.TryGetValue(cell, out var block)) _blocks[cell] = block = new();
        block.Add(new Roof(index, offset, height, ring));
        _matched++;
        return true;
    }

    private static bool OnPerimeter(Vector2[] ring, Vector3 start, Vector3 end)
    {
        Vector2 first = new(start.X, start.Z), last = new(end.X, end.Z);
        if (first.DistanceSquaredTo(last) < 0.001f * 0.001f) return false;
        Vector2 midpoint = (first + last) * 0.5f;
        Vector2 previous = ring[^1];
        foreach (Vector2 vertex in ring)
        {
            Vector2 edge = vertex - previous;
            Vector2 gap = midpoint - previous;
            float lengthSquared = edge.LengthSquared();
            if (lengthSquared > 0f)
            {
                float along = Mathf.Clamp(gap.Dot(edge) / lengthSquared, 0f, 1f);
                if ((gap - along * edge).LengthSquared() <= 0.75f * 0.75f) return true;
            }
            previous = vertex;
        }
        return false;
    }

    private void Append(MeshBatch batch, Roof roof)
    {
        int faces = BinaryPrimitives.ReadInt32LittleEndian(_bytes.AsSpan(roof.Offset + 12));
        int edges = BinaryPrimitives.ReadInt32LittleEndian(_bytes.AsSpan(roof.Offset + 16));
        int cursor = roof.Offset + 20;
        float cap = roof.Height + GenevaFrontage.BaseY;
        Vector3 Point()
        {
            var point = _bytes.AsSpan(cursor, 12);
            cursor += 12;
            return new(BinaryPrimitives.ReadSingleLittleEndian(point),
                cap + BinaryPrimitives.ReadSingleLittleEndian(point[4..]),
                BinaryPrimitives.ReadSingleLittleEndian(point[8..]));
        }
        GenevaRoofMaterial.SelectRoof(_world.Def.Id, roof.Ring[0], roof.Height, roof.Index,
            out Color tile, out int layer, false);
        Color encoded = GenevaRoofMaterial.EncodeTile(tile, layer);
        for (int face = 0; face < faces; face++)
        {
            Vector3 first = Point(), second = Point(), third = Point();
            float areaTwice = (second.X - first.X) * (third.Z - first.Z)
                            - (second.Z - first.Z) * (third.X - first.X);
            // Narrow clipped faces bridge seams along dormers and irregular eaves.
            if (!float.IsFinite(areaTwice) || Mathf.Abs(areaTwice) < 0.00001f ||
                !float.IsFinite(first.Y + second.Y + third.Y)) continue;
            batch.Tri(first, second, third, encoded, Vector3.Up);
            _faces++;
        }
        Color trim = GenevaRoofMaterial.EncodeTile(tile.Darkened(0.16f), layer);
        for (int edge = 0; edge < edges; edge++)
        {
            Vector3 start = Point(), end = Point();
            if (!start.IsFinite() || !end.IsFinite()) continue;
            // Partial Geneva roofs include exposed terrace edges inside the footprint.
            // Zurich has overlapping shells, so only close its perimeter.
            if (_world.Def.Id == "zurich" && !OnPerimeter(roof.Ring, start, end)) continue;
            batch.Quad(start, end, new(end.X, cap, end.Z), new(start.X, cap, start.Z), trim);
            _skirts++;
        }
    }

    public void Commit(ShaderMaterial material)
    {
        foreach (var block in _blocks.Values)
        {
            var batch = new MeshBatch();
            foreach (Roof roof in block) Append(batch, roof);
            batch.Commit(_world, _world.Def.Layout + "SwissRoofs", material, true).VisibilityRangeEnd = 0f;
        }
        GD.Print($"[{_world.Def.Layout}Roofs] cells={_blocks.Count} matched={_matched} skipped={_records - _matched} faces={_faces} skirts={_skirts}");
        _blocks.Clear();
        _offsets.Clear();
        _bytes = [];
    }
}
