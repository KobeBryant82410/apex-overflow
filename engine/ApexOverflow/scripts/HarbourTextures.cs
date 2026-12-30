using Godot;
using System;
using System.Collections.Generic;

namespace ApexOverflowNative;

internal sealed partial class HarbourTextures : Node
{
    // glTF materials are shared with RuntimeAssets templates across race restarts.
    private sealed record Entry(BaseMaterial3D Material, Image Original, ImageTexture Distant, Aabb Bounds)
    {
        public bool Full;
        public float LastDistance;
        private Texture2D? _uploaded;
        public void SetFull(bool full)
        {
            if (full == Full) return;
            var previous = Material.AlbedoTexture;
            Material.AlbedoTexture = full ? ImageTexture.CreateFromImage(Original) : Distant;
            if (Full && previous == _uploaded) _uploaded?.Dispose();
            _uploaded = full ? Material.AlbedoTexture : null;
            Full = full;
        }
    }
    private static readonly Dictionary<ulong, Entry> Cache = new();
    private readonly List<Entry> _entries = new();
    // Start restoring full resolution well before reaching the building.
    // A wider release radius avoids repeated uploads around a bend.
    private const float Radius = 155f;
    private const float ReleaseRadius = Radius + 65f;
    private readonly Vector3[] _approach = new Vector3[4];
    private Vector3 _lastEye;
    private bool _pending;
    private ulong _nextUpload;

    internal void Prepare(TrackRoute route, float startM)
    {
        for (int i = 0; i < _approach.Length; i++)
            _approach[i] = route.SamplePosition(startM + i * 80f);
    }

    internal static void Clear()
    {
        foreach (var entry in Cache.Values) entry.Original.Dispose();
        Cache.Clear();
    }

    internal void Register(Node3D node, Transform3D transform)
    {
        if (node is MeshInstance3D { Mesh: Mesh mesh } instance)
        {
            Aabb box = transform * mesh.GetAabb();
            for (int i = 0; i < mesh.GetSurfaceCount(); i++)
            {
                if (instance.GetActiveMaterial(i) is not BaseMaterial3D { AlbedoTexture: Texture2D texture } mat) continue;

                if (!Cache.TryGetValue(mat.GetInstanceId(), out var entry))
                {
                    if (Math.Max(texture.GetWidth(), texture.GetHeight()) < 2048) continue;
                    var image = texture.GetImage();
                    if (image == null) continue;
                    bool generated = !image.HasMipmaps();
                    if (generated && image.GenerateMipmaps() != Error.Ok) { image.Dispose(); continue; }
                    int w = image.GetWidth(), h = image.GetHeight();
                    using var mip = Image.CreateFromData(Math.Max(1, w / 2), Math.Max(1, h / 2), true, image.GetFormat(),
                        image.GetData().AsSpan((int)image.GetMipmapOffset(1)));
                    if (generated) image.ClearMipmaps();
                    entry = new Entry(mat, image, ImageTexture.CreateFromImage(mip), box) { Full = true };
                    Cache.Add(mat.GetInstanceId(), entry);
                }
                // Preload the first stretch at race load. Retain approaching textures
                // until the camera passes them, even outside the release radius.
                entry.SetFull(Array.Exists(_approach, point => Distance(box, point) < Radius + 45f));
                entry.LastDistance = Distance(box, _approach[0]);
                _entries.Add(entry);
            }
        }
        foreach (Node child in node.GetChildren())
            if (child is Node3D part) Register(part, transform * part.Transform);
    }

    private static float Distance(Aabb box, Vector3 position) => position.DistanceTo(position.Clamp(box.Position, box.End));

    public override void _Ready()
    {
        // Release temporary image byte arrays and stale Godot wrappers while
        // the loading overlay is still up, before driving begins.
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true);
        GD.Print($"[HarbourTextures] count={_entries.Count} near={_entries.FindAll(e => e.Full).Count}");
    }

    public override void _Process(double delta)
    {
        if (GetViewport().GetCamera3D() is not Camera3D camera) return;
        Vector3 eye = camera.GlobalPosition;
        if (!_pending && eye.DistanceSquaredTo(_lastEye) < 4f) return;
        _lastEye = eye;
        _pending = false;
        Entry? nearest = null;
        float best = Radius + 45f;
        foreach (var entry in _entries)
        {
            float distance = Distance(entry.Bounds, eye);
            if (entry.Full && distance > ReleaseRadius && distance > entry.LastDistance + 100f)
                entry.SetFull(false);
            if (!entry.Full && distance < best)
            {
                nearest = entry;
                best = distance;
            }
            entry.LastDistance = entry.Full ? Math.Min(entry.LastDistance, distance) : distance;
        }
        // Limit uploads to one per frame, nearest first after a camera jump.
        if (nearest != null)
        {
            _pending = true;
            // Leave recovery frames between uploads. Bypass pacing on a camera cut.
            ulong now = Time.GetTicksUsec();
            if (now < _nextUpload && best > 95f) return;
            nearest.SetFull(true);
            _nextUpload = now + 65000;
        }
    }
}
