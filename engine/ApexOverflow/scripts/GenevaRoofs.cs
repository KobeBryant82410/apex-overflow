using Godot;
using System;
using System.Collections.Generic;
using System.IO;

namespace ApexOverflowNative;

/// <summary>Surveyed roof faces and gable ends fitted to the racing district at bake time.</summary>
internal sealed class GenevaRoofs
{
    private const string Asset = "res://assets/models/geneva/roofs.bin";
    private static readonly Color[] Palette =
    {
        new("#815b4c"), new("#896152"), new("#666567"), new("#995f48"),
        new("#5d6268"), new("#725850"), new("#916c5c"), new("#6b6866"),
    };

    private readonly RaceWorld _world;
    private readonly Dictionary<Vector2I, MeshBatch> _batches = new();
    private readonly BinaryReader? _reader;
    private int _remaining;
    private int _next = -1;

    public GenevaRoofs(RaceWorld world, string path = Asset)
    {
        _world = world;
        if (!RuntimeAssets.Exists(path)) return;
        byte[] bytes = RuntimeAssets.GetBytes(path);
        if (bytes.Length < 8 || !bytes.AsSpan(0, 4).SequenceEqual("GVR1"u8)) return;
        _reader = new BinaryReader(new MemoryStream(bytes));
        _reader.BaseStream.Position = 4;
        _remaining = _reader.ReadInt32();
        Advance();
    }

    private void Advance()
    {
        _next = -1;
        if (_reader == null || _remaining <= 0) return;
        if (_reader.BaseStream.Length - _reader.BaseStream.Position < 20) return;
        _next = _reader.ReadInt32();
        _remaining--;
    }

    public void Add(Vector2[] ring, float height, int index)
    {
        if (index != _next || _reader == null) return;
        var anchor = new Vector2(_reader.ReadSingle(), _reader.ReadSingle());
        int faces = _reader.ReadInt32();
        int edges = _reader.ReadInt32();
        long length = faces * 36L + edges * 24L;
        if (faces <= 0 || edges < 0 || length > _reader.BaseStream.Length - _reader.BaseStream.Position) return;
        // A different district bake may have moved or split the original footprint.
        if (anchor != ring[0])
        {
            _reader.BaseStream.Position += length;
            Advance();
            return;
        }

        var cell = (Vector2I)(anchor / 260f).Floor();
        if (!_batches.TryGetValue(cell, out var batch)) _batches[cell] = batch = new MeshBatch();
        float cap = height + 4.7f;
        Vector3 Point() => new(_reader.ReadSingle(), cap + _reader.ReadSingle(), _reader.ReadSingle());
        Color tile = _world.Def.Id == "zurich" ? ZurichCircuit.Tile(index) : Palette[index % Palette.Length];
        for (int i = 0; i < faces; i++) batch.Tri(Point(), Point(), Point(), tile, Vector3.Up);
        Color trim = tile.Darkened(0.18f);
        for (int i = 0; i < edges; i++)
        {
            Vector3 a = Point(), b = Point();
            batch.Quad(a, b, new(b.X, cap - 0.04f, b.Z), new(a.X, cap - 0.04f, a.Z), trim);
        }
        Advance();
    }

    public void Commit()
    {
        _reader?.Dispose();
        var material = MeshBatch.VertexColorMaterial(0.81f, 0.06f);
        foreach (var batch in _batches.Values)
        {
            var roofs = batch.Commit(_world, _world.Def.Layout + "SwissRoofs", material);
            if (_world.Def.Id == "zurich") roofs.VisibilityRangeEnd = 1050f;
        }
    }
}
