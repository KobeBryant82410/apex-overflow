using Godot;
using System;
using System.Collections.Generic;

namespace ApexOverflowNative;

/// <summary>
/// 路线空间预载导演：显式分块和城市中带可见距离的几何都按空间格注册。相机前方大窗口
/// 提前激活，回头弯侧向近邻按空间半径保留；相机瞬移、倒计时切镜或重开时立即重新计算。
/// </summary>
public sealed partial class SceneStreamingDirector : Node
{
    private sealed class RangeNode
    {
        public GeometryInstance3D Geometry = null!;
        public bool BaseVisible;
    }

    private sealed class Entry
    {
        public Node3D? Node;
        public readonly List<RangeNode> RangeNodes = new();
        public Vector3 Center;
        public float RouteS;
        public float SpatialRadius;
        public float PreloadAhead;
        public float RetainBehind;
        public bool Visible = true;

        public void SetVisible(bool visible)
        {
            if (Visible == visible) return;
            Visible = visible;
            if (Node != null && GodotObject.IsInstanceValid(Node)) Node.Visible = visible;
            foreach (RangeNode range in RangeNodes)
            {
                if (GodotObject.IsInstanceValid(range.Geometry))
                    range.Geometry.Visible = visible && range.BaseVisible;
            }
        }
    }

    public int RegisteredChunks { get; private set; }
    public int ImplicitCells { get; private set; }
    public int ActiveChunks { get; private set; }
    public int PrewarmedAhead { get; private set; }
    public float LastPlayerS { get; private set; } = -1f;
    public string Summary =>
        $"registered={RegisteredChunks} implicitCells={ImplicitCells} active={ActiveChunks} " +
        $"prewarmedAhead={PrewarmedAhead} s={LastPlayerS:0.0}";

    private readonly TrackRoute _route;
    private readonly List<Entry> _entries = new();
    private readonly List<GeometryInstance3D> _implicitRangeGeometry = new();
    private int _projectionHint;
    private bool _initialized;
    private bool _hasCameraSample;
    private Vector3 _lastCameraPosition;
    private Vector3 _lastCameraForward = Vector3.Back;

    public SceneStreamingDirector(TrackRoute route)
    {
        _route = route;
        Name = "SceneStreamingDirector";
        ProcessMode = ProcessModeEnum.Always;
        SetProcess(true);
    }

    public override void _Ready()
    {
        Initialize();
        Refresh(true);
    }

    public void Initialize()
    {
        if (_initialized) return;
        _initialized = true;
        Node? world = GetParent();
        if (world == null) return;
        Walk(world, false);
        BuildImplicitCells();
        RegisteredChunks = _entries.Count;
        GD.Print($"[SceneStreaming] registered={_entries.Count} explicit={_entries.Count - ImplicitCells} " +
                 $"implicitCells={ImplicitCells} rangeGeometry={_implicitRangeGeometry.Count} " +
                 $"ahead={SceneLayerPolicy.PreloadAhead:0}m behind={SceneLayerPolicy.RetainBehind:0}m");
    }

    private void Walk(Node node, bool insideChunk)
    {
        if (node is Node3D n3 && n3.HasMeta("apex_stream_chunk"))
        {
            if (n3.GetMeta("apex_stream_chunk").AsBool()) AddExplicitEntry(n3);
            foreach (Node child in node.GetChildren()) Walk(child, true);
            return;
        }
        if (!insideChunk && node is GeometryInstance3D gi && gi.VisibilityRangeEnd > 0f)
            _implicitRangeGeometry.Add(gi);
        foreach (Node child in node.GetChildren()) Walk(child, insideChunk);
    }

    private void AddExplicitEntry(Node3D node)
    {
        float preload = node.HasMeta("apex_preload_ahead")
            ? node.GetMeta("apex_preload_ahead").AsSingle()
            : SceneLayerPolicy.PreloadAhead;
        float retain = node.HasMeta("apex_retain_behind")
            ? node.GetMeta("apex_retain_behind").AsSingle()
            : SceneLayerPolicy.RetainBehind;
        float spatial = node.HasMeta("apex_preload_radius")
            ? node.GetMeta("apex_preload_radius").AsSingle()
            : SceneLayerPolicy.SpatialKeepRadius;
        Vector3 center = node.HasMeta("apex_stream_center")
            ? node.GetMeta("apex_stream_center").AsVector3()
            : node.GlobalPosition;
        RouteProjection projection = _route.Project(center, -1, 0);
        _entries.Add(new Entry
        {
            Node = node,
            Center = center,
            RouteS = projection.S,
            SpatialRadius = Mathf.Clamp(spatial, 40f, 2400f),
            PreloadAhead = Mathf.Max(preload, 160f),
            RetainBehind = Mathf.Clamp(retain, 40f, 520f),
        });
    }

    /// <summary>
    /// 城市树、街墙和塔楼直接按 VisibilityRangeEnd 裁剪，过去不会进入导演的显式分块。
    /// 这里按 320 米空间格合成虚拟分块，统一提前激活，同时保留各几何自身的 LOD 距离。
    /// </summary>
    private void BuildImplicitCells()
    {
        if (_implicitRangeGeometry.Count == 0) return;
        var cells = new Dictionary<(int X, int Z), List<(GeometryInstance3D Geometry, Vector3 Center, float Range)>>();
        foreach (GeometryInstance3D gi in _implicitRangeGeometry)
        {
            if (!GodotObject.IsInstanceValid(gi) || !gi.IsInsideTree()) continue;
            Aabb box = SceneLayerPolicy.WorldBounds(gi);
            Vector3 center = box.GetCenter();
            var key = (
                Mathf.FloorToInt(center.X / SceneLayerPolicy.ActorCell),
                Mathf.FloorToInt(center.Z / SceneLayerPolicy.ActorCell));
            if (!cells.TryGetValue(key, out var list))
                cells[key] = list = new List<(GeometryInstance3D, Vector3, float)>();
            list.Add((gi, center, gi.VisibilityRangeEnd));
        }
        foreach (var kv in cells)
        {
            Vector3 center = Vector3.Zero;
            float maxRange = 0f;
            foreach (var item in kv.Value)
            {
                center += item.Center;
                maxRange = Mathf.Max(maxRange, item.Range);
            }
            center /= kv.Value.Count;
            float preload = Mathf.Max(240f, maxRange + SceneLayerPolicy.PrewarmMargin);
            RouteProjection projection = _route.Project(center, -1, 0);
            var entry = new Entry
            {
                Center = center,
                RouteS = projection.S,
                SpatialRadius = Mathf.Clamp(maxRange * 0.75f, 120f, 900f),
                PreloadAhead = preload,
                RetainBehind = 300f,
            };
            foreach (var item in kv.Value)
            {
                entry.RangeNodes.Add(new RangeNode { Geometry = item.Geometry, BaseVisible = item.Geometry.Visible });
                item.Geometry.SetMeta("apex_stream_implicit", true);
                item.Geometry.SetMeta("apex_prewarm_ahead", preload);
            }
            _entries.Add(entry);
        }
        ImplicitCells = cells.Count;
        _implicitRangeGeometry.Clear();
    }

    private bool _dirtySweep;

    public override void _Process(double delta)
    {
        if (!_initialized || _entries.Count == 0) return;
        if (GetViewport()?.GetCamera3D() == null) return;
        Refresh(false);
    }

    private void Refresh(bool force)
    {
        Camera3D? camera = GetViewport()?.GetCamera3D();
        Vector3 cameraPos = camera?.GlobalPosition ?? Vector3.Zero;
        Vector3 cameraForward = camera != null
            ? -camera.GlobalTransform.Basis.Z.Normalized()
            : Vector3.Back;
        bool cameraChanged = !_hasCameraSample
                            || cameraPos.DistanceTo(_lastCameraPosition) >= SceneLayerPolicy.CameraRefreshDistance
                            || cameraForward.Dot(_lastCameraForward) < 0.84f;
        // 首次采样或跨城市/大跳点时，局部投影窗口找不到正确分块，必须全局投影。
        bool globalProjection = force || !_hasCameraSample
            || cameraPos.DistanceSquaredTo(_lastCameraPosition) > 120f * 120f;
        RouteProjection projection = _route.Project(cameraPos,
            globalProjection ? -1 : _projectionHint,
            globalProjection ? 0 : 80);
        float travel = LastPlayerS < 0f
            ? float.MaxValue
            : Mathf.Abs(Mathf.PosMod(projection.S - LastPlayerS + _route.Length * 0.5f, _route.Length) -
                        _route.Length * 0.5f);
        if (!force && !_dirtySweep && !cameraChanged && travel < SceneLayerPolicy.VisibilityRefreshDistance) return;
        _projectionHint = projection.Index;
        LastPlayerS = projection.S;
        _lastCameraPosition = cameraPos;
        _lastCameraForward = cameraForward;
        _hasCameraSample = camera != null;
        int active = 0;
        int prewarmed = 0;
        int budget = force ? int.MaxValue : 96;
        bool remainingChanges = false;
        for (int i = 0; i < _entries.Count; i++)
        {
            Entry entry = _entries[i];
            float spatialDistance = cameraPos.DistanceTo(entry.Center);
            float along;
            if (_route.Closed)
            {
                float forward = Mathf.PosMod(entry.RouteS - projection.S, _route.Length);
                along = forward <= entry.PreloadAhead ? forward : -(_route.Length - forward);
            }
            else
            {
                along = entry.RouteS - projection.S;
            }
            // 迟滞带：已显示的分块在边缘多保留一段距离再隐藏，避免相机轻微摆动导致整块树木闪烁。
            float alongPad = entry.Visible ? 140f : 0f;
            float spatialPad = entry.Visible ? 90f : 0f;
            bool inWindow = along >= -entry.RetainBehind - alongPad && along <= entry.PreloadAhead + alongPad;
            bool close = entry.SpatialRadius > 0f && spatialDistance <= entry.SpatialRadius + spatialPad;
            bool visible = inWindow || close;
            if (entry.Visible != visible)
            {
                if (budget > 0)
                {
                    entry.SetVisible(visible);
                    budget--;
                }
                else remainingChanges = true;
            }
            if (visible)
            {
                active++;
                if (along > SceneLayerPolicy.MidEnd || close && spatialDistance > SceneLayerPolicy.MidEnd)
                    prewarmed++;
            }
        }
        _dirtySweep = remainingChanges;
        ActiveChunks = active;
        PrewarmedAhead = prewarmed;
        if (force)
            GD.Print($"[SceneStreaming] window active={ActiveChunks} prewarmedAhead={PrewarmedAhead} " +
                     $"s={LastPlayerS:0.0} camera={cameraPos}");
    }

    public void RefreshNow()
    {
        Initialize();
        Refresh(true);
    }
}
