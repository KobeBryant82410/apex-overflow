using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace ApexOverflowNative;

internal sealed partial class HongKongScenery : Node3D
{
    private const string ManifestPath = HongKongCircuit.Root + "manifest.json";
    private const long MiB = 1024 * 1024;
    private const int MinimumTrianglesExclusive = 100;
    private const int MaxRequests = 4;
    private sealed record Catalogue(int Version, int[] Origin, bool Complete, string[] Sheets, Model[] Models);
    private sealed record Model(string Path, string Kind, string Sheet, float[] Bounds, long Bytes,
        long Triangles, long TextureBytes, long DecodedTextureBytes, long NearTextureBytes, long FarTextureBytes)
    {
        public string Source => HongKongCircuit.Root + Path;
        public string Hero => System.IO.Path.ChangeExtension(Source, "hero.scn");
        public string Near => System.IO.Path.ChangeExtension(Source, "near.scn");
        public string Far => System.IO.Path.ChangeExtension(Source, "far.scn");
    }

    private sealed record Asset(string Path, long Bytes, bool Packed);

    private sealed class Item(Model model)
    {
        public readonly Model Model = model;
        public Node3D? Node;
        public Asset? Current;
        public Asset? Wanted;
        public Asset? Pending;
        public float Priority;
        public float Distance;
        public bool Failed;
        private Asset? _hero;
        private Asset? _near;
        public bool IsNear => Current != null && (Current == _near || Current == _hero);
        private Asset? _far;

        public float DistanceTo(Vector3 point)
        {
            float[] bounds = Model.Bounds;
            float east = Mathf.Clamp(point.X, bounds[0], bounds[3]) - point.X;
            float south = Mathf.Clamp(point.Z, bounds[2], bounds[5]) - point.Z;
            return Mathf.Sqrt(east * east + south * south);
        }

        public Asset Variant(bool near, long remaining)
        {
            if (_near == null || _far == null)
            {
                long geometry = Math.Max(Model.Bytes - Model.TextureBytes, Model.Triangles * 36);
                long original = Math.Max(Model.DecodedTextureBytes, Model.TextureBytes * 8);
                var source = new Asset(Model.Source, geometry + original, false);
                if (RuntimeAssets.Exists(Model.Hero))
                    _hero = new Asset(Model.Hero, geometry + (Model.NearTextureBytes > 0 ? 4 * Model.NearTextureBytes : original), true);
                _near = RuntimeAssets.Exists(Model.Near)
                    ? new Asset(Model.Near, geometry + (Model.NearTextureBytes > 0 ? Model.NearTextureBytes : original / 4), true)
                    : source;
                _far = RuntimeAssets.Exists(Model.Far)
                    ? new Asset(Model.Far, geometry + (Model.FarTextureBytes > 0 ? Model.FarTextureBytes : original / 16), true)
                    : _near;
                if (!_near.Packed && _far.Packed) _near = _far;
            }
            if (near && _hero != null && _hero.Bytes <= remaining) return _hero;
            return near && _near.Bytes <= remaining ? _near : _far;
        }
    }

    private TrackRoute _route = null!;
    private Item[] _items = [];
    private readonly List<Item> _visible = new();
    private readonly List<Item> _pending = new(MaxRequests);
    private readonly Queue<Item> _requests = new();
    private Vector3 _lastPosition;
    private Vector3 _lastDirection;
    private int _hint = -1;
    private long _targetBytes;
    private bool _fullLoad;
    internal bool Settled => _requests.Count == 0 && _pending.Count == 0;

    private static Catalogue ReadManifest()
    {
        if (!RuntimeAssets.Exists(ManifestPath)) throw new FileNotFoundException(ManifestPath);
        var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        var data = JsonSerializer.Deserialize<Catalogue>(RuntimeAssets.GetBytes(ManifestPath), options);
        if (data is not { Version: 1, Origin: [835000, 819000], Sheets.Length: > 0, Models.Length: > 0 })
            throw new InvalidDataException("Invalid Hong Kong sheet manifest or HK80 origin");
        var sheets = data.Sheets.ToHashSet(StringComparer.Ordinal);
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Model model in data.Models)
        {
            if (string.IsNullOrEmpty(model.Path) || model.Path.IndexOfAny([':', '\\']) >= 0 ||
                model.Path.Split('/').Any(part => part is "" or ".." or ".") ||
                System.IO.Path.GetExtension(model.Path) is not (".gltf" or ".glb") ||
                !paths.Add(model.Path) || !sheets.Contains(model.Sheet) || model.Kind != "BUILDING" ||
                model.Bounds is not { Length: 6 } || !model.Bounds.All(float.IsFinite) ||
                model.Bounds[0] > model.Bounds[3] || model.Bounds[1] > model.Bounds[4] || model.Bounds[2] > model.Bounds[5] ||
                model.Bytes <= 0 || model.Triangles <= MinimumTrianglesExclusive)
                throw new InvalidDataException($"Invalid Hong Kong model {model.Path}");
        }
        return data;
    }

    internal static bool IsComplete()
    {
        if (!RuntimeAssets.Exists(ManifestPath)) return false;
        Catalogue data = ReadManifest();
        return data.Complete && data.Models.All(model => RuntimeAssets.Exists(model.Near) && RuntimeAssets.Exists(model.Far));
    }

    internal static float[][] CoverageBounds()
    {
        if (!RuntimeAssets.Exists(ManifestPath)) return [];
        return ReadManifest().Models.Select(model => model.Bounds).ToArray();
    }

    internal static IEnumerable<string> Build(RaceWorld world, float startM)
    {
        Catalogue data = ReadManifest();
        GD.Print($"[HongKong] coverage={(data.Complete ? "complete" : "preview")} sheets={data.Sheets.Length} models={data.Models.Length}");
        if (DisplayServer.GetName() == "headless")
        {
            GD.Print($"[HongKong] sheets={data.Sheets.Length} models={data.Models.Length} loaded=0 start={startM:F1} headless=true");
            yield break;
        }
        var stream = new HongKongScenery
        {
            Name = "HongKongOpen3Dhk",
            _route = world.Route,
            _fullLoad = true,
            _items = data.Models.Select(model => new Item(model)).ToArray(),
        };
        world.AddChild(stream);
        if (stream._fullLoad)
        {
            int previewLoaded = 0;
            long previewBytes = 0;
            foreach (Item item in stream._items)
            {
                Asset asset = item.Variant(false, long.MaxValue);
                stream.Attach(item, asset, asset.Packed ? LoadScene(asset.Path) : LoadSource(asset.Path));
                previewLoaded++;
                previewBytes += asset.Bytes;
                if (previewLoaded % 20 == 0 || previewLoaded == stream._items.Length)
                    yield return $"载入香港高模街区  {previewLoaded} / {stream._items.Length}";
            }
            long previewTriangles = stream._items.Sum(item => item.Model.Triangles);
            GD.Print($"[HongKong] full-load models={previewLoaded} highPolyOnly=true persistent=true " +
                     $"triangles={previewTriangles} baseMiB={previewBytes / MiB} nearUpgrades=on-demand");
            yield break;
        }
        stream.Plan(world.Route.SamplePosition(startM), world.Route.SampleTangent(startM));
        int loaded = 0;
        int planned = stream._requests.Count(item => item.Priority <= 500f);
        int baked = 0;
        int heroes = 0;
        long initialBytes = 0;
        ulong lastStage = Time.GetTicksMsec();
        while (stream._requests.TryPeek(out var item) && item.Priority <= 500f)
        {
            stream._requests.Dequeue();
            Asset asset = item.Wanted!;
            stream.Attach(item, asset, asset.Packed ? LoadScene(asset.Path) : LoadSource(asset.Path));
            loaded++;
            if (asset.Packed) baked++;
            if (asset.Path.EndsWith(".hero.scn", StringComparison.Ordinal)) heroes++;
            initialBytes += asset.Bytes;
            if (Time.GetTicksMsec() - lastStage >= 16)
            {
                yield return $"载入香港实景街区  {loaded} / {planned}";
                lastStage = Time.GetTicksMsec();
            }
        }
        GD.Print($"[HongKong] sheets={data.Sheets.Length} models={data.Models.Length} loaded={loaded} start={startM:F1} " +
                 $"baked={baked} initialMiB={initialBytes / MiB} targetMiB={stream._targetBytes / MiB} heroes={heroes}");
    }

    private void Plan(Vector3 position, Vector3 forward)
    {
        if (position.DistanceSquaredTo(_lastPosition) > 100f * 100f) _hint = -1;
        RouteProjection projection = _route.Project(position, _hint, 90);
        if (position.DistanceSquaredTo(projection.Point) > 160f * 160f) return;
        _hint = projection.Index;
        _lastPosition = position;
        _lastDirection = forward;
        var ahead = _route.SamplePosition(projection.S + 300);
        var bend = _route.SamplePosition(projection.S + 650);
        var distant = _route.SamplePosition(projection.S + 1050);
        _visible.Clear();
        _requests.Clear();
        foreach (Item item in _items)
        {
            item.Wanted = null;
            if (item.Failed) continue;
            float distance = item.DistanceTo(position);
            float[] bounds = item.Model.Bounds;
            float height = bounds[4] - bounds[1];
            bool tower = height > 70f;
            float radius = tower ? Mathf.Clamp(height * 17f, 950f, 2400f) : 520f;
            if (item.Node != null) radius += 100;
            if (distance > Mathf.Max(radius, SceneLayerPolicy.PreloadAhead)) continue;
            float approach = Mathf.Min(item.DistanceTo(ahead), Mathf.Min(item.DistanceTo(bend) + 50, item.DistanceTo(distant) + 100));
            if (distance > radius && approach > 225) continue;
            var center = new Vector3(bounds[0] + bounds[3], 0, bounds[2] + bounds[5]) * .5f;
            float behind = (center - position).Dot(forward) < 0 ? 1.35f : 1f;
            float rank = distance * behind;
            if (tower) rank *= .45f;
            item.Distance = distance;
            item.Priority = Mathf.Min(rank, approach + 310f) - (item.Node != null ? 35f : 0f);
            _visible.Add(item);
        }
        _visible.Sort((first, second) => first.Priority.CompareTo(second.Priority));
        long budget = (RenderQuality.IsMultiplayerLite ? 1280 : 2400) * MiB;
        _targetBytes = 0;
        foreach (Item item in _visible)
        {
            Asset asset = item.Variant(item.Distance < (item.IsNear ? 215f : 160f), budget - _targetBytes);
            if (asset.Bytes + _targetBytes > budget) continue;
            item.Wanted = asset;
            _targetBytes += asset.Bytes;
            if (item.Current != asset && item.Pending == null) _requests.Enqueue(item);
        }
        foreach (Item item in _items)
        {
            if (item.Node == null || item.Wanted != null) continue;
            if (!_fullLoad)
            {
                item.Node.QueueFree();
                item.Node = null;
                item.Current = null;
                continue;
            }
            Asset baseline = item.Variant(false, long.MaxValue);
            item.Wanted = baseline;
            if (item.Current != baseline && item.Pending == null) _requests.Enqueue(item);
        }
    }

    private static Node3D LoadScene(string path)
    {
        using var scene = ResourceLoader.Load<PackedScene>(RuntimeAssets.Resolve(path), "PackedScene", ResourceLoader.CacheMode.Ignore);
        return scene?.Instantiate<Node3D>() ?? throw new InvalidDataException($"[HongKong] load failed {path}");
    }

    private static Node3D LoadSource(string path)
    {
        using var document = new GltfDocument();
        using var state = new GltfState();
        Error error = RuntimeAssets.AppendGltf(document, state, RuntimeAssets.Resolve(path));
        if (error != Error.Ok || document.GenerateScene(state) is not Node3D node)
            throw new InvalidDataException($"[HongKong] load failed {path}: {error}");
        foreach (MeshInstance3D mesh in node.FindChildren("*", "MeshInstance3D", true, false))
        {
            for (int surface = 0; surface < mesh.Mesh.GetSurfaceCount(); surface++)
            {
                if (mesh.GetActiveMaterial(surface) is not StandardMaterial3D material) continue;
                material.TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic;
                material.Metallic = .04f;
                material.Roughness = .89f;
                material.AlbedoColor *= new Color(.9f, .9f, .9f);
            }
        }
        return node;
    }

    private void Attach(Item item, Asset asset, Node3D node)
    {
        item.Node?.QueueFree();
        node.Name = System.IO.Path.GetFileNameWithoutExtension(item.Model.Path);
        AddChild(node);
        item.Node = node;
        item.Current = asset;
    }

    public override void _Process(double delta)
    {
        Camera3D? camera = GetViewport().GetCamera3D();
        if (camera == null) return;
        Vector3 position = camera.GlobalPosition;
        Vector3 forward = -camera.GlobalTransform.Basis.Z;
        if (position.DistanceTo(_lastPosition) >= SceneLayerPolicy.VisibilityRefreshDistance || forward.Dot(_lastDirection) < .8f)
            Plan(position, forward);
        ulong started = Time.GetTicksUsec();
        for (int index = _pending.Count - 1; index >= 0; index--)
        {
            Item item = _pending[index];
            Asset asset = item.Pending!;
            string path = RuntimeAssets.Resolve(asset.Path);
            if (ResourceLoader.LoadThreadedGetStatus(path) == ResourceLoader.ThreadLoadStatus.InProgress) continue;
            _pending.RemoveAt(index);
            item.Pending = null;
            using var scene = ResourceLoader.LoadThreadedGet(path) as PackedScene;
            if (scene == null) Fail(item, path);
            else if (item.Wanted == asset) Attach(item, asset, scene.Instantiate<Node3D>());
            else if (item.Wanted != null && item.Wanted != item.Current) _requests.Enqueue(item);
            if (Time.GetTicksUsec() - started > 2500) return;
        }
        int maxRequests = _fullLoad ? 12 : MaxRequests;
        while (_pending.Count < maxRequests && _requests.TryDequeue(out Item? item))
        {
            Asset asset = item.Wanted!;
            if (!asset.Packed)
            {
                try { Attach(item, asset, LoadSource(asset.Path)); }
                catch (Exception error) { Fail(item, error.Message); }
                return;
            }
            Error result = ResourceLoader.LoadThreadedRequest(RuntimeAssets.Resolve(asset.Path), "PackedScene", false, ResourceLoader.CacheMode.Ignore);
            if (result != Error.Ok)
            {
                Fail(item, $"{asset.Path}: {result}");
                continue;
            }
            item.Pending = asset;
            _pending.Add(item);
        }
    }

    private static void Fail(Item item, string reason)
    {
        item.Failed = true;
        GD.PushError($"[HongKong] load failed {reason}");
    }

    public override void _ExitTree()
    {
        foreach (Item item in _pending)
            ResourceLoader.LoadThreadedGet(RuntimeAssets.Resolve(item.Pending!.Path))?.Dispose();
        _pending.Clear();
    }
}
