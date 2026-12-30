using Godot;
using System;
using System.Collections.Generic;

namespace ApexOverflowNative;

/// <summary>碰撞与观众布置所需的检查点门架几何信息（均为世界坐标/米）。</summary>
public sealed class CheckpointGateInfo
{
    public float S;
    public float HalfSpan;
    public float PostRadius;
    public float PostHeight;
    public float CenterLateral;
    public float ArchClearance;
    public Vector3 Center;
    public Vector3 LeftBase;
    public Vector3 RightBase;
    public bool IsStart;
    public bool IsFinish;
    public string Title = "";
    public int Index;
    public int Count;
    public TrackTheme Theme;
    public float TangentYaw;
}

/// <summary>
/// 单个检查点门架节点。门架网格使用局部坐标：X 沿路线右法线，Y 向上，Z 沿行驶切线；
/// 节点本身位于 Info.Center，并已按路线切向旋转。
/// </summary>
public sealed partial class CheckpointGate : Node3D
{
    public CheckpointGateInfo Info { get; internal set; } = new();
    public bool Passed { get; private set; }
    public int TriangleCount { get; internal set; }
    public float VisualBlend => _visualBlend;

    private StandardMaterial3D? _lightMatA;
    private StandardMaterial3D? _lightMatB;
    private StandardMaterial3D? _statusMat;
    private Label3D? _titleFront;
    private Label3D? _titleBack;
    private Label3D? _statusFront;
    private Label3D? _statusBack;
    private Color _waitA = Colors.Cyan;
    private Color _waitB = Colors.Magenta;
    private Color _passA = new("#ffd166");
    private Color _passB = new("#fff5d6");
    private Color _statusWait = Colors.Cyan;
    private Color _statusPass = new("#ffe9a8");
    private Color _titleWait = Colors.White;
    private Color _titlePass = new("#fff8e3");
    private float _waitEnergyA = 4.4f;
    private float _waitEnergyB = 4.4f;
    private float _passEnergyA = 6.8f;
    private float _passEnergyB = 7.4f;
    private float _visualBlend;
    private Tween? _transition;

    internal void BindLabelState(
        Color waitA,
        Color waitB,
        Color statusWait,
        Color titleWait,
        Label3D? titleFront,
        Label3D? titleBack,
        Label3D? statusFront,
        Label3D? statusBack)
    {
        _waitA = waitA;
        _waitB = waitB;
        _statusWait = statusWait;
        _titleWait = titleWait;
        _titleFront = titleFront;
        _titleBack = titleBack;
        _statusFront = statusFront;
        _statusBack = statusBack;
        UpdateStatusText();
    }

    internal void BindLightMaterials(
        StandardMaterial3D lightA,
        StandardMaterial3D lightB,
        StandardMaterial3D status)
    {
        _lightMatA = lightA;
        _lightMatB = lightB;
        _statusMat = status;
        _visualBlend = 0f;
        ApplyVisualBlend(0f);
    }

    public void SetPassed(bool passed) => SetPassed(passed, true);

    public void SetPassed(bool passed, bool animate)
    {
        Passed = passed;
        UpdateStatusText();
        if (_transition != null && _transition.IsValid()) _transition.Kill();
        float target = passed ? 1f : 0f;
        if (!animate || !IsInsideTree())
        {
            ApplyVisualBlend(target);
            return;
        }
        _transition = CreateTween();
        _transition.TweenMethod(Callable.From<float>(ApplyVisualBlend), _visualBlend, target, 0.58f)
            .SetTrans(Tween.TransitionType.Cubic)
            .SetEase(Tween.EaseType.Out);
    }

    private void UpdateStatusText()
    {
        string text = Info.IsFinish
            ? (Passed ? "FINISH · COMPLETE" : "FINISH · AHEAD")
            : Info.IsStart
                ? (Passed ? "START · GO" : "START · READY")
                : (Passed ? "CHECKPOINT · PASSED" : "CHECKPOINT · PENDING");
        if (_statusFront != null) _statusFront.Text = text;
        if (_statusBack != null) _statusBack.Text = text;
    }

    private void ApplyVisualBlend(float blend)
    {
        _visualBlend = Mathf.Clamp(blend, 0f, 1f);
        Color a = _waitA.Lerp(_passA, _visualBlend);
        Color b = _waitB.Lerp(_passB, _visualBlend);
        Color status = _statusWait.Lerp(_statusPass, _visualBlend);
        ApplyLight(_lightMatA, a, Mathf.Lerp(_waitEnergyA, _passEnergyA, _visualBlend));
        ApplyLight(_lightMatB, b, Mathf.Lerp(_waitEnergyB, _passEnergyB, _visualBlend));
        ApplyLight(_statusMat, status, Mathf.Lerp(3.6f, 7.2f, _visualBlend));
        Color title = _titleWait.Lerp(_titlePass, _visualBlend);
        if (_titleFront != null) _titleFront.Modulate = title;
        if (_titleBack != null) _titleBack.Modulate = title;
        if (_statusFront != null) _statusFront.Modulate = status.Lightened(0.18f);
        if (_statusBack != null) _statusBack.Modulate = status.Lightened(0.18f);
    }

    private static void ApplyLight(StandardMaterial3D? material, Color color, float energy)
    {
        if (material == null) return;
        material.AlbedoColor = color.Darkened(0.42f);
        material.Emission = color;
        material.EmissionEnergyMultiplier = energy;
    }
}

/// <summary>
/// 多主题高模检查点门架生成器。每座门架按主题生成本地化高模轮廓并合批为 6 个网格实例，
/// 同时返回可供物理碰撞和观众看台使用的精确 CheckpointGateInfo。
/// </summary>
public static class CheckpointGateKit
{
    internal static float Station(TrackRoute route, int index, int count)
    {
        if (route.Def.IsEndless) return index <= 0 ? 46f : index < route.ZoneThemes.Length ? 0.5f * (route.ZoneStart(index) + route.ZoneEnd(index)) : route.Length * (index + .5f) / count;
        if (index == 0) return 46f;
        if (route.Def.CheckpointStations.Length > 0) return route.Def.CheckpointStations[index - 1];
        return !route.Closed && index == count - 1 ? route.Length - 18f : route.Length * index / count;
    }

    public const int MinimumTriangles = 30_000;
    public const int TargetMaximumTriangles = 80_000;

    private sealed class GateBatches
    {
        public readonly MeshBatch Body = new();
        public readonly MeshBatch Metal = new();
        public readonly MeshBatch Soft = new();
        public readonly MeshBatch LightA = new();
        public readonly MeshBatch LightB = new();
        public readonly MeshBatch Status = new();
    }

    private readonly struct GatePalette
    {
        public readonly Color Body;
        public readonly Color BodyDark;
        public readonly Color BodyLight;
        public readonly Color Metal;
        public readonly Color MetalDark;
        public readonly Color Sign;
        public readonly Color Text;
        public readonly Color AccentA;
        public readonly Color AccentB;

        public GatePalette(
            Color body,
            Color bodyDark,
            Color bodyLight,
            Color metal,
            Color metalDark,
            Color sign,
            Color text,
            Color accentA,
            Color accentB)
        {
            Body = body;
            BodyDark = bodyDark;
            BodyLight = bodyLight;
            Metal = metal;
            MetalDark = metalDark;
            Sign = sign;
            Text = text;
            AccentA = accentA;
            AccentB = accentB;
        }
    }

    private static readonly Lazy<StandardMaterial3D> BodyMaterial = new(() => MeshBatch.VertexColorMaterial(0.72f, 0.08f));
    private static readonly Lazy<StandardMaterial3D> MetalMaterial = new(() => MeshBatch.VertexColorMaterial(0.30f, 0.72f));
    private static readonly Lazy<StandardMaterial3D> SoftMaterial = new(() => MeshBatch.VertexColorMaterial(0.92f, 0.0f));

    /// <summary>
    /// 按现有赛程节奏生成全部门架（经典四图 8 座，无尽九章 9 座门），返回门架节点列表。
    /// </summary>
    public static List<CheckpointGate> BuildAll(
        Node3D parent,
        TrackDef def,
        TrackRoute route,
        ThemeStyle style,
        Func<float, ThemeStyle>? styleAt = null)
    {
        var gates = new List<CheckpointGate>();
        int gateCount = def.IsEndless ? route.ZoneThemes.Length
            : def.CheckpointStations.Length > 0 ? def.CheckpointStations.Length + 1 : 8;
        for (int g = 0; g < gateCount; g++)
        {
            // 章节门放在各自章节中段，避免浮点取整把边界门归到上一章导致末章主题缺失。
            bool openStage = !def.IsEndless && !route.Closed;
            bool isFinish = openStage && g == gateCount - 1;
            bool flagship = g == 0 || isFinish;
            float s = Station(route, g, gateCount);
            ThemeStyle gateStyle = styleAt?.Invoke(s) ?? style;
            string title;
            if (def.IsEndless)
            {
                if (g == 0) title = "START · 无尽地平线";
                else
                {
                    string chapter = def.CheckpointNames.Length > 0
                        ? def.CheckpointNames[g % def.CheckpointNames.Length]
                        : route.ThemeAt(s).ToString();
                    title = $"章节 {g + 1:00} · {chapter}";
                }
            }
            else if (g == 0) title = $"START · {def.ShortName}";
            else if (isFinish) title = $"FINISH · {def.ShortName}";
            else title = $"{g:00} · {def.CheckpointNames[(g - 1) % def.CheckpointNames.Length]}";
            gates.Add(Build(parent, def, route, gateStyle, g, gateCount, s, title, g == 0, flagship, isFinish));
        }
        int totalTris = 0;
        int minTris = int.MaxValue;
        int maxTris = 0;
        foreach (var gate in gates)
        {
            totalTris += gate.TriangleCount;
            minTris = Math.Min(minTris, gate.TriangleCount);
            maxTris = Math.Max(maxTris, gate.TriangleCount);
        }
        GD.Print($"[CheckpointGateKit] built={gates.Count} theme={def.Theme} totalTris={totalTris:N0} min={minTris:N0} max={maxTris:N0}");
        return gates;
    }

    public static List<CheckpointGate> BuildAll(
        Node3D parent,
        TrackRoute route,
        ThemeStyle style,
        Func<float, ThemeStyle>? styleAt = null)
        => BuildAll(parent, route.Def, route, style, styleAt);

    /// <summary>
    /// 构建单座主题门架。s 为沿路线弧长；title 为门架主标题，isStart 决定 START/READY 状态文案。
    /// </summary>
    public static CheckpointGate Build(
        Node3D parent,
        TrackDef def,
        TrackRoute route,
        ThemeStyle style,
        int index,
        int count,
        float s,
        string title,
        bool isStart,
        bool flagship = false,
        bool isFinish = false)
    {
        if (!isStart) flagship |= isFinish;
        float wrappedS = route.WrapS(s);
        int sampleIdx = Mathf.Clamp(Mathf.RoundToInt(wrappedS / route.Ds), 0, route.Samples.Length - 1);
        RouteSample smp = route.Samples[sampleIdx];
        TrackTheme resolvedTheme = route.Def.IsEndless ? route.ThemeAt(wrappedS) : def.Theme;
        if (resolvedTheme == TrackTheme.Endless)
            resolvedTheme = style.Theme == TrackTheme.Endless ? TrackTheme.Alpine : style.Theme;
        ThemeStyle themeStyle = style.Theme == resolvedTheme ? style : GameData.Style(resolvedTheme);

        float halfSpan = route.HalfWidthAt(wrappedS) + (def.IsWorld ? 1.45f : 2.95f);
        const float shoulderLift = 0.035f;
        Vector3 roadBase = new(smp.Pos.X, smp.Pos.Y + shoulderLift, smp.Pos.Z);
        Vector3 leftBase = roadBase - smp.Right * halfSpan;
        Vector3 rightBase = roadBase + smp.Right * halfSpan;
        float tangentYaw = Mathf.Atan2(smp.Tan.X, smp.Tan.Z);

        var gate = new CheckpointGate { Name = $"CheckpointGate_{index:00}_{resolvedTheme}" };
        parent.AddChild(gate);
        gate.Position = roadBase;
        gate.Rotation = new Vector3(0f, tangentYaw, 0f);

        GatePalette palette = PaletteFor(resolvedTheme, themeStyle);
        var batches = new GateBatches();
        int seed = unchecked(route.Def.Seed ^ (index * 73856093) ^ (flagship ? 0x2F6E2B1 : 0x517CC1B7));
        float startBoost = flagship ? 0.32f : 0f;
        float postRadius;
        float postHeight;
        float clearance;
        var info = new CheckpointGateInfo
        {
            S = wrappedS,
            HalfSpan = halfSpan,
            CenterLateral = 0f,
            Center = roadBase,
            LeftBase = leftBase,
            RightBase = rightBase,
            IsStart = isStart,
            IsFinish = isFinish,
            Title = title,
            Index = index,
            Count = count,
            Theme = resolvedTheme,
            TangentYaw = tangentYaw,
        };
        gate.Info = info;
        if(def.Id=="hongkong") return HarbourSigns.Build(gate);

        switch (resolvedTheme)
        {
            case TrackTheme.Redwood:
                postRadius = 0.56f;
                postHeight = 9.62f + startBoost;
                clearance = BuildRedwood(gate, batches, halfSpan, postHeight, seed, index, flagship, palette);
                break;
            case TrackTheme.Dune:
                postRadius = 0.60f;
                postHeight = 9.48f + startBoost;
                clearance = BuildDune(gate, batches, halfSpan, postHeight, seed, index, flagship, palette);
                break;
            case TrackTheme.City:
                postRadius = 0.50f;
                postHeight = 9.92f + startBoost;
                clearance = BuildCity(gate, batches, halfSpan, postHeight, seed, index, flagship, palette);
                break;
            default:
                postRadius = 0.50f;
                postHeight = 9.72f + startBoost;
                clearance = BuildAlpine(gate, batches, halfSpan, postHeight, seed, index, flagship, palette);
                break;
        }
        info.PostRadius = postRadius;
        info.PostHeight = postHeight;
        info.ArchClearance = clearance;

        batches.Body.Commit(gate, "GateBody", BodyMaterial.Value, true, true);
        batches.Metal.Commit(gate, "GateMetal", MetalMaterial.Value, true, true);
        if (resolvedTheme is TrackTheme.Alpine or TrackTheme.Redwood)
            batches.Soft.Commit(gate, "GateSoft", SoftMaterial.Value, true, true);

        var matLightA = NewLightMaterial(palette.AccentA, 4.4f);
        var matLightB = NewLightMaterial(palette.AccentB, 4.4f);
        var matStatus = NewLightMaterial(palette.AccentA.Lerp(Colors.White, 0.32f), 3.6f);
        batches.LightA.Commit(gate, "GateLightsA", matLightA, false, false);
        batches.LightB.Commit(gate, "GateLightsB", matLightB, false, false);
        batches.Status.Commit(gate, "GateStatus", matStatus, false, false);
        gate.BindLightMaterials(matLightA, matLightB, matStatus);

        gate.TriangleCount = RuntimeAssets.CountTriangles(gate);
        if (gate.TriangleCount < MinimumTriangles)
            GD.PushWarning($"[CheckpointGateKit] gate {index} {resolvedTheme} triangles {gate.TriangleCount} < {MinimumTriangles}");

        GD.Print($"[CheckpointGate] {resolvedTheme} index={index} start={isStart} span={halfSpan:0.00} postH={postHeight:0.00} " +
                 $"r={postRadius:0.00} clearance={clearance:0.00} tris={gate.TriangleCount:N0} title=\"{title}\"");
        return gate;
    }

    private static StandardMaterial3D NewLightMaterial(Color color, float energy)
    {
        return new StandardMaterial3D
        {
            AlbedoColor = color.Darkened(0.42f),
            Roughness = 0.24f,
            Metallic = 0.15f,
            EmissionEnabled = true,
            Emission = color,
            EmissionEnergyMultiplier = energy,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        };
    }

    private static GatePalette PaletteFor(TrackTheme theme, ThemeStyle st)
    {
        Color a = st.AccentA;
        Color b = st.AccentB;
        return theme switch
        {
            TrackTheme.Redwood => new GatePalette(
                new Color("#553320"), new Color("#2b170f"), new Color("#8a5934"),
                new Color("#b7894e"), new Color("#5f4228"), new Color("#28150f"),
                new Color("#ffe7b7"), a, b),
            TrackTheme.Dune => new GatePalette(
                new Color("#b96f4b"), new Color("#6d3829"), new Color("#dfa171"),
                new Color("#836440"), new Color("#4d3828"), new Color("#3a211a"),
                new Color("#ffebc7"), a, b),
            TrackTheme.City => new GatePalette(
                new Color("#d9d1c0"), new Color("#817d73"), new Color("#f3ecdf"),
                new Color("#9f7c60"), new Color("#596d74"), new Color("#30434b"),
                new Color("#fff8ea"), a, b),
            _ => new GatePalette(
                new Color("#304760"), new Color("#172638"), new Color("#7f9cb8"),
                new Color("#9db7cd"), new Color("#526b82"), new Color("#121d2c"),
                new Color("#f5fbff"), a, b),
        };
    }

    private static void AddLabels(
        CheckpointGate gate,
        GatePalette palette,
        float signY,
        float signFrontZ,
        float signBackZ,
        float signWidth,
        float statusY,
        float statusFrontZ,
        float statusBackZ)
    {
        Font font = AppFonts.Display;
        bool flagship = gate.Info.IsStart || gate.Info.IsFinish;
        int fontSize = flagship ? 82 : 72;
        Vector2 measured = font.GetStringSize(gate.Info.Title, HorizontalAlignment.Left, -1f, fontSize);
        float titlePixel = Mathf.Min(flagship ? 0.0152f : 0.0142f, (signWidth - 1.25f) / Mathf.Max(1f, measured.X));
        Color outline = new(0.012f, 0.016f, 0.028f, 0.96f);
        var titleFront = new Label3D
        {
            Name = "GateTitleFront",
            Text = gate.Info.Title,
            Font = font,
            FontSize = fontSize,
            PixelSize = titlePixel,
            Modulate = palette.Text,
            OutlineSize = 18,
            OutlineModulate = outline,
            Position = new Vector3(0f, signY, signFrontZ),
            Rotation = new Vector3(0f, Mathf.Pi, 0f),
        };
        gate.AddChild(titleFront);
        var titleBack = new Label3D
        {
            Name = "GateTitleBack",
            Text = gate.Info.Title,
            Font = font,
            FontSize = fontSize,
            PixelSize = titlePixel,
            Modulate = palette.Text,
            OutlineSize = 18,
            OutlineModulate = outline,
            Position = new Vector3(0f, signY, signBackZ),
            Rotation = Vector3.Zero,
        };
        gate.AddChild(titleBack);

        string statusText = gate.Info.IsFinish ? "FINISH · AHEAD" : gate.Info.IsStart ? "START · READY" : "CHECKPOINT · PENDING";
        var statusFront = new Label3D
        {
            Name = "GateStatusFront",
            Text = statusText,
            Font = font,
            FontSize = 44,
            PixelSize = 0.0102f,
            Modulate = palette.AccentA.Lerp(Colors.White, 0.35f),
            OutlineSize = 12,
            OutlineModulate = outline,
            Position = new Vector3(0f, statusY, statusFrontZ),
            Rotation = new Vector3(0f, Mathf.Pi, 0f),
        };
        gate.AddChild(statusFront);
        var statusBack = new Label3D
        {
            Name = "GateStatusBack",
            Text = statusText,
            Font = font,
            FontSize = 44,
            PixelSize = 0.0102f,
            Modulate = palette.AccentA.Lerp(Colors.White, 0.35f),
            OutlineSize = 12,
            OutlineModulate = outline,
            Position = new Vector3(0f, statusY, statusBackZ),
            Rotation = Vector3.Zero,
        };
        gate.AddChild(statusBack);

        gate.BindLabelState(
            palette.AccentA,
            palette.AccentB,
            palette.AccentA.Lerp(Colors.White, 0.28f),
            palette.Text,
            titleFront,
            titleBack,
            statusFront,
            statusBack);
    }

    /* ------------------------------------------------------------------ */
    /* 共用高模几何工具                                                     */
    /* ------------------------------------------------------------------ */

    private static float Hash01(int v)
    {
        unchecked
        {
            uint x = (uint)v * 747796405u + 2891336453u;
            x = ((x >> ((int)(x >> 28) + 4)) ^ x) * 277803737u;
            x = (x >> 22) ^ x;
            return (x & 0xFFFFFFu) / 16777215f;
        }
    }

    private static Color Mix(Color a, Color b, float t) => a.Lerp(b, Mathf.Clamp(t, 0f, 1f));

    private static void AddBox(MeshBatch batch, float x, float y, float z, float sx, float sy, float sz, Color color)
        => batch.Box(new Vector3(x, y, z), new Vector3(sx, sy, sz), color, 0f);

    /// <summary>生成带 45° 倒角截面的八边形梁；planeNormal 为梁所在平面的法线。</summary>
    private static void AddBeam(
        MeshBatch batch,
        Vector3 a,
        Vector3 c,
        Vector3 planeNormal,
        float width,
        float depth,
        Color color,
        float chamferRatio = 0.24f,
        float surfaceJitter = 0f,
        int jitterSeed = 0)
    {
        Vector3 delta = c - a;
        float length = delta.Length();
        if (length < 1e-4f) return;
        Vector3 dir = delta / length;
        Vector3 v = planeNormal.Normalized();
        if (Mathf.Abs(v.Dot(dir)) > 0.96f)
            v = Mathf.Abs(dir.Y) < 0.88f ? Vector3.Up : Vector3.Back;
        v = (v - dir * v.Dot(dir)).Normalized();
        Vector3 u = v.Cross(dir).Normalized();

        float hw = width * 0.5f;
        float hd = depth * 0.5f;
        float ch = Mathf.Clamp(chamferRatio, 0.03f, 0.48f) * Mathf.Min(width, depth);
        float[] us = { hw - ch, -hw + ch, -hw, -hw, -hw + ch, hw - ch, hw, hw };
        float[] vs = { hd, hd, hd - ch, -hd + ch, -hd, -hd, -hd + ch, hd - ch };
        Vector3[] r0 = new Vector3[8];
        Vector3[] r1 = new Vector3[8];
        for (int i = 0; i < 8; i++)
        {
            float jitter = surfaceJitter * (Hash01(jitterSeed + i * 37) - 0.5f);
            Vector3 off = u * (us[i] + jitter) + v * (vs[i] - jitter * 0.6f);
            r0[i] = a + off;
            r1[i] = c + off;
        }
        for (int i = 0; i < 8; i++)
        {
            int j = (i + 1) % 8;
            Vector3 radial = (u * (us[i] + us[j]) + v * (vs[i] + vs[j])).Normalized();
            batch.Quad(r0[i], r0[j], r1[j], r1[i], color, radial);
            batch.Tri(a, r0[i], r0[j], color.Darkened(0.08f), -dir);
            batch.Tri(c, r1[i], r1[j], color.Darkened(0.08f), dir);
        }
    }

    /// <summary>生成倒角方柱（axis 必须为归一化方向）。</summary>
    private static void AddPostBeam(
        MeshBatch batch,
        Vector3 baseCenter,
        Vector3 axis,
        float length,
        float width,
        float depth,
        Color color,
        float chamferRatio = 0.24f)
    {
        Vector3 planeNormal = Mathf.Abs(axis.Y) > 0.9f ? Vector3.Back : Vector3.Up;
        AddBeam(batch, baseCenter, baseCenter + axis.Normalized() * length, planeNormal, width, depth, color, chamferRatio);
    }

    /// <summary>沿折线扫掠圆管/电缆，支持变径与逐段颜色。</summary>
    private static void AddTube(
        MeshBatch batch,
        IReadOnlyList<Vector3> pts,
        float r0,
        float r1,
        int sides,
        Func<float, Color> colorAt,
        bool caps = true,
        Func<float, float>? radiusScale = null)
    {
        int n = pts.Count;
        if (n < 2) return;
        sides = Mathf.Max(3, sides);
        var tangents = new Vector3[n];
        for (int i = 0; i < n; i++)
        {
            Vector3 prev = pts[Math.Max(0, i - 1)];
            Vector3 next = pts[Math.Min(n - 1, i + 1)];
            Vector3 t = next - prev;
            tangents[i] = t.LengthSquared() > 1e-10f ? t.Normalized() : Vector3.Back;
        }
        Vector3 u = tangents[0].Cross(Mathf.Abs(tangents[0].Y) < 0.9f ? Vector3.Up : Vector3.Back);
        if (u.LengthSquared() < 1e-8f) u = Vector3.Right;
        u = u.Normalized();
        var rings = new Vector3[n, sides];
        var ringRadial = new Vector3[n, sides];
        var ringColors = new Color[n];
        for (int i = 0; i < n; i++)
        {
            Vector3 t = tangents[i];
            u = (u - t * u.Dot(t));
            if (u.LengthSquared() < 1e-8f) u = t.Cross(Vector3.Back).Normalized();
            else u = u.Normalized();
            Vector3 v = t.Cross(u).Normalized();
            float f = i / (float)(n - 1);
            float radius = Mathf.Lerp(r0, r1, f) * (radiusScale?.Invoke(f) ?? 1f);
            ringColors[i] = colorAt(f);
            for (int s = 0; s < sides; s++)
            {
                float angle = Mathf.Tau * s / sides;
                Vector3 radial = u * Mathf.Cos(angle) + v * Mathf.Sin(angle);
                rings[i, s] = pts[i] + radial * radius;
                ringRadial[i, s] = radial;
            }
        }
        for (int i = 0; i < n - 1; i++)
        {
            for (int s = 0; s < sides; s++)
            {
                int s1 = (s + 1) % sides;
                Vector3 radial = (ringRadial[i, s] + ringRadial[i, s1] + ringRadial[i + 1, s] + ringRadial[i + 1, s1]).Normalized();
                Color col = Mix(ringColors[i], ringColors[i + 1], 0.5f);
                batch.Quad(rings[i, s], rings[i, s1], rings[i + 1, s1], rings[i + 1, s], col, radial);
            }
        }
        if (caps)
        {
            for (int s = 0; s < sides; s++)
            {
                int s1 = (s + 1) % sides;
                batch.Tri(pts[0], rings[0, s1], rings[0, s], ringColors[0].Darkened(0.08f), -tangents[0]);
                batch.Tri(pts[n - 1], rings[n - 1, s], rings[n - 1, s1], ringColors[n - 1].Darkened(0.08f), tangents[n - 1]);
            }
        }
    }

    private static void AddTube(
        MeshBatch batch,
        IReadOnlyList<Vector3> pts,
        float r0,
        float r1,
        int sides,
        Color c0,
        Color c1,
        bool caps = true,
        Func<float, float>? radiusScale = null)
        => AddTube(batch, pts, r0, r1, sides, f => c0.Lerp(c1, f), caps, radiusScale);

    /// <summary>生成不规则截面的岩石/树干/沙岩扫掠体，用于侵蚀拱与巨木轮廓。</summary>
    private static void AddOrganicSweep(
        MeshBatch batch,
        IReadOnlyList<Vector3> spine,
        Func<float, float> radiusU,
        Func<float, float> radiusV,
        int sides,
        Func<float, int, Color> colorAt,
        int seed,
        float roughness = 0.12f,
        bool caps = true)
    {
        int n = spine.Count;
        if (n < 2) return;
        sides = Mathf.Max(5, sides);
        var tangents = new Vector3[n];
        for (int i = 0; i < n; i++)
        {
            Vector3 t = spine[Math.Min(n - 1, i + 1)] - spine[Math.Max(0, i - 1)];
            tangents[i] = t.LengthSquared() > 1e-10f ? t.Normalized() : Vector3.Up;
        }
        Vector3 u = tangents[0].Cross(Mathf.Abs(tangents[0].Y) < 0.9f ? Vector3.Up : Vector3.Back);
        if (u.LengthSquared() < 1e-8f) u = Vector3.Right;
        u = u.Normalized();
        var rings = new Vector3[n, sides];
        var radialDirs = new Vector3[n, sides];
        var colors = new Color[n, sides];
        for (int i = 0; i < n; i++)
        {
            Vector3 t = tangents[i];
            u = u - t * u.Dot(t);
            u = u.LengthSquared() < 1e-8f ? t.Cross(Vector3.Back).Normalized() : u.Normalized();
            Vector3 v = t.Cross(u).Normalized();
            float f = i / (float)(n - 1);
            float ru = radiusU(f);
            float rv = radiusV(f);
            float phase = f * 6.4f + seed * 0.173f;
            for (int s = 0; s < sides; s++)
            {
                float angle = Mathf.Tau * s / sides;
                float lump = 1f + roughness * (
                    0.46f * Mathf.Sin(angle * 3f + phase) +
                    0.27f * Mathf.Sin(angle * 5f - phase * 1.7f) +
                    0.27f * (Hash01(seed + i * 97 + s * 31) * 2f - 1f));
                Vector3 offset = u * (Mathf.Cos(angle) * ru) + v * (Mathf.Sin(angle) * rv);
                radialDirs[i, s] = offset.Normalized();
                rings[i, s] = spine[i] + offset * lump;
                colors[i, s] = colorAt(f, s);
            }
        }
        for (int i = 0; i < n - 1; i++)
        {
            for (int s = 0; s < sides; s++)
            {
                int s1 = (s + 1) % sides;
                Vector3 radial = (radialDirs[i, s] + radialDirs[i, s1] + radialDirs[i + 1, s] + radialDirs[i + 1, s1]).Normalized();
                Color col = colors[i, s].Lerp(colors[i + 1, s1], 0.42f);
                batch.Quad(rings[i, s], rings[i, s1], rings[i + 1, s1], rings[i + 1, s], col, radial);
            }
        }
        if (caps)
        {
            Color c0 = colorAt(0f, 0).Darkened(0.1f);
            Color c1 = colorAt(1f, 0).Darkened(0.1f);
            for (int s = 0; s < sides; s++)
            {
                int s1 = (s + 1) % sides;
                batch.Tri(spine[0], rings[0, s1], rings[0, s], c0, -tangents[0]);
                batch.Tri(spine[n - 1], rings[n - 1, s], rings[n - 1, s1], c1, tangents[n - 1]);
            }
        }
    }

    private static void AddSphere(MeshBatch batch, Vector3 center, float radius, int rings, int sectors, Color color)
    {
        rings = Mathf.Max(3, rings);
        sectors = Mathf.Max(4, sectors);
        for (int r = 0; r < rings; r++)
        {
            float v0 = Mathf.Pi * r / rings;
            float v1 = Mathf.Pi * (r + 1) / rings;
            float y0 = Mathf.Cos(v0), y1 = Mathf.Cos(v1);
            float rad0 = Mathf.Sin(v0), rad1 = Mathf.Sin(v1);
            for (int s = 0; s < sectors; s++)
            {
                float a0 = Mathf.Tau * s / sectors;
                float a1 = Mathf.Tau * (s + 1) / sectors;
                Vector3 d00 = new(rad0 * Mathf.Cos(a0), y0, rad0 * Mathf.Sin(a0));
                Vector3 d01 = new(rad0 * Mathf.Cos(a1), y0, rad0 * Mathf.Sin(a1));
                Vector3 d10 = new(rad1 * Mathf.Cos(a0), y1, rad1 * Mathf.Sin(a0));
                Vector3 d11 = new(rad1 * Mathf.Cos(a1), y1, rad1 * Mathf.Sin(a1));
                Vector3 p00 = center + d00 * radius;
                Vector3 p01 = center + d01 * radius;
                Vector3 p10 = center + d10 * radius;
                Vector3 p11 = center + d11 * radius;
                Vector3 n = (d00 + d01 + d10 + d11).Normalized();
                if (r == 0)
                    batch.Tri(p00, p10, p11, color, n);
                else if (r == rings - 1)
                    batch.Tri(p00, p10, p01, color, n);
                else
                    batch.Quad(p00, p10, p11, p01, color, n);
            }
        }
    }

    /// <summary>锥形尖刺：冰雪冰凌、岩石棘、火焰/天线。</summary>
    private static void AddCone(MeshBatch batch, Vector3 baseCenter, Vector3 tip, float radius, int sides, Color color)
    {
        Vector3 axis = tip - baseCenter;
        if (axis.LengthSquared() < 1e-8f) return;
        Vector3 dir = axis.Normalized();
        Vector3 refAxis = Mathf.Abs(dir.Y) < 0.9f ? Vector3.Up : Vector3.Back;
        Vector3 u = dir.Cross(refAxis).Normalized();
        Vector3 v = dir.Cross(u).Normalized();
        sides = Mathf.Max(4, sides);
        Vector3[] ring = new Vector3[sides];
        for (int s = 0; s < sides; s++)
        {
            float a = Mathf.Tau * s / sides;
            ring[s] = baseCenter + (u * Mathf.Cos(a) + v * Mathf.Sin(a)) * radius;
        }
        for (int s = 0; s < sides; s++)
        {
            int s1 = (s + 1) % sides;
            Vector3 radial = (ring[s] + ring[s1] - baseCenter * 2f).Normalized();
            batch.Tri(ring[s], tip, ring[s1], color, radial);
            batch.Tri(baseCenter, ring[s1], ring[s], color.Darkened(0.12f), -dir);
        }
    }

    /// <summary>双层六角铆钉/螺栓（垫圈 + 钉头）。</summary>
    private static void AddBolt(MeshBatch batch, Vector3 center, Vector3 normal, float radius, float length, Color color, bool washer = true)
    {
        normal = normal.Normalized();
        Vector3 refAxis = Mathf.Abs(normal.Y) < 0.9f ? Vector3.Up : Vector3.Right;
        Vector3 u = normal.Cross(refAxis).Normalized();
        Vector3 v = normal.Cross(u).Normalized();
        const int sides = 6;
        void Cap(float r, float startOffset, float len, Color col)
        {
            Vector3 start = center + normal * startOffset;
            Vector3 end = start + normal * len;
            var ring = new Vector3[sides];
            var radial = new Vector3[sides];
            for (int s = 0; s < sides; s++)
            {
                float a = Mathf.Tau * s / sides;
                radial[s] = u * Mathf.Cos(a) + v * Mathf.Sin(a);
                ring[s] = start + radial[s] * r;
            }
            for (int s = 0; s < sides; s++)
            {
                int s1 = (s + 1) % sides;
                Vector3 rn = (radial[s] + radial[s1]).Normalized();
                batch.Quad(ring[s], ring[s1], ring[s1] + normal * len, ring[s] + normal * len, col, rn);
                batch.Tri(end, ring[s] + normal * len, ring[s1] + normal * len, col.Lightened(0.08f), normal);
            }
        }
        if (washer) Cap(radius * 1.52f, -0.012f, Mathf.Min(0.022f, length * 0.42f), color.Darkened(0.22f));
        Cap(radius, 0f, length, color);
    }

    private static void AddBoltRow(
        MeshBatch batch,
        Vector3 start,
        Vector3 end,
        int count,
        Vector3 normal,
        float radius,
        float length,
        Color color)
    {
        for (int i = 0; i < count; i++)
        {
            float f = count <= 1 ? 0.5f : i / (float)(count - 1);
            AddBolt(batch, start.Lerp(end, f), normal, radius, length, color);
        }
    }

    private static List<Vector3> ArchSpine(float halfSpan, float springY, float rise, float z, int segments, float exponent)
    {
        var pts = new List<Vector3>(segments + 1);
        for (int i = 0; i <= segments; i++)
        {
            float t = i / (float)segments;
            float x = Mathf.Lerp(-halfSpan, halfSpan, t);
            float arch = Mathf.Pow(Mathf.Max(0f, Mathf.Sin(t * Mathf.Pi)), exponent);
            pts.Add(new Vector3(x, springY + rise * arch, z));
        }
        return pts;
    }

    private static void AddLeafCluster(
        MeshBatch soft,
        Vector3 center,
        Vector3 radii,
        int leaves,
        int seed,
        Color colorA,
        Color colorB,
        float leafLength = 0.68f)
    {
        for (int i = 0; i < leaves; i++)
        {
            float h1 = Hash01(seed + i * 73 + 11);
            float h2 = Hash01(seed + i * 131 + 29);
            float theta = Mathf.Tau * h1;
            float y = Mathf.Lerp(-0.25f, 1f, h2);
            float rr = Mathf.Sqrt(Mathf.Max(0f, 1f - y * y * 0.65f));
            Vector3 dir = new Vector3(Mathf.Cos(theta) * rr, y, Mathf.Sin(theta) * rr).Normalized();
            Vector3 p = center + new Vector3(dir.X * radii.X, dir.Y * radii.Y, dir.Z * radii.Z) * Mathf.Lerp(0.72f, 1.04f, h1);
            Vector3 outward = new Vector3(dir.X / Mathf.Max(0.1f, radii.X), dir.Y / Mathf.Max(0.1f, radii.Y), dir.Z / Mathf.Max(0.1f, radii.Z)).Normalized();
            Vector3 sideAxis = outward.Cross(Vector3.Up);
            if (sideAxis.LengthSquared() < 1e-5f) sideAxis = Vector3.Right;
            sideAxis = sideAxis.Normalized();
            float len = leafLength * Mathf.Lerp(0.72f, 1.28f, Hash01(seed + i * 197 + 5));
            float wid = len * Mathf.Lerp(0.38f, 0.54f, h2);
            Vector3 tipDir = (outward * 0.72f + Vector3.Down * Mathf.Lerp(0.08f, 0.42f, h1) + sideAxis * (h2 - 0.5f) * 0.4f).Normalized();
            Vector3 baseP = p;
            Vector3 tip = p + tipDir * len;
            Vector3 mid = p + tipDir * (len * 0.46f);
            Vector3 side = sideAxis * wid;
            Color col = colorA.Lerp(colorB, Hash01(seed + i * 223 + 17)).Darkened(0.04f + Hash01(seed + i * 251) * 0.14f);
            Vector3 normal = sideAxis.Cross(tipDir).Normalized();
            soft.Quad(baseP, mid + side, tip, mid - side, col, normal);
        }
    }

    private static void AddRockBlob(
        MeshBatch batch,
        Vector3 center,
        float radius,
        float height,
        int seed,
        Color a,
        Color b,
        int segments = 7,
        int sides = 9)
    {
        var spine = new List<Vector3>(segments + 1);
        for (int i = 0; i <= segments; i++)
        {
            float t = i / (float)segments;
            float wobble = (Hash01(seed + i * 19) - 0.5f) * radius * 0.22f;
            spine.Add(center + new Vector3(wobble, (t - 0.5f) * height, wobble * 0.7f));
        }
        AddOrganicSweep(
            batch,
            spine,
            t => radius * (0.42f + 0.64f * Mathf.Sin(Mathf.Clamp(t, 0.04f, 0.96f) * Mathf.Pi)),
            t => radius * (0.40f + 0.58f * Mathf.Sin(Mathf.Clamp(t, 0.04f, 0.96f) * Mathf.Pi)),
            sides,
            (t, s) => a.Lerp(b, Hash01(seed + s * 17 + (int)(t * 5f)) * 0.72f),
            seed,
            0.18f,
            true);
    }

    /* ------------------------------------------------------------------ */
    /* Alpine：钢构雪峰 / 斜拉桁架门                                        */
    /* ------------------------------------------------------------------ */

    private static float BuildAlpine(
        CheckpointGate gate,
        GateBatches b,
        float halfSpan,
        float postHeight,
        int seed,
        int index,
        bool isStart,
        GatePalette p)
    {
        float lowerChordY = 8.25f;
        float peakY = postHeight + 1.66f;
        float trussDepth = 1.62f;
        Color snow = new Color("#eaf3fb");
        Color snowB = new Color("#b9d3e8");
        Color ice = new Color("#b7dfef");
        Color steelLight = p.Metal.Lightened(0.08f);

        for (int side = -1; side <= 1; side += 2)
        {
            float x = side * halfSpan;
            // 基座与加劲底板。
            AddBeam(b.Metal, new Vector3(x, -0.28f, 0f), new Vector3(x, 0.42f, 0f), Vector3.Back, 1.42f, 1.42f, p.BodyDark, 0.22f);
            AddBeam(b.Metal, new Vector3(x, 0.42f, 0f), new Vector3(x, 0.78f, 0f), Vector3.Back, 1.18f, 1.18f, steelLight, 0.24f);
            AddBeam(b.Metal, new Vector3(x, 0.78f, 0f), new Vector3(x, 1.02f, 0f), Vector3.Back, 1.32f, 1.32f, p.MetalDark, 0.18f);
            // 主立柱（碰撞半径 0.50m，与视觉核心一致）。
            AddBeam(b.Body, new Vector3(x, 1.0f, 0f), new Vector3(x, postHeight, 0f), Vector3.Back, 1.0f, 1.0f, p.Body, 0.24f);
            AddBeam(b.Body, new Vector3(x, postHeight - 0.16f, 0f), new Vector3(x, postHeight + 0.25f, 0f), Vector3.Back, 1.14f, 1.14f, steelLight, 0.26f);
            AddCone(b.Metal, new Vector3(x, postHeight + 0.24f, 0f), new Vector3(x, postHeight + 0.95f, 0f), 0.25f, 8, steelLight);

            // 立柱分层法兰、观察平台与侧面加劲肋。
            for (int k = 0; k < 5; k++)
            {
                float bandY = 1.45f + k * 1.78f;
                AddBeam(b.Metal, new Vector3(x, bandY, 0f), new Vector3(x, bandY + 0.18f, 0f), Vector3.Back, 1.18f, 1.18f, p.MetalDark, 0.18f);
                AddBeam(b.Metal, new Vector3(x + side * 0.54f, bandY - 0.02f, 0f), new Vector3(x + side * 0.82f, bandY + 0.02f, 0f), Vector3.Up, 0.34f, 0.56f, p.Metal, 0.2f);
                AddBolt(b.Metal, new Vector3(x + side * 0.82f, bandY + 0.02f, -0.2f), Vector3.Back, 0.055f, 0.055f, steelLight);
                AddBolt(b.Metal, new Vector3(x + side * 0.82f, bandY + 0.02f, 0.2f), Vector3.Back, 0.055f, 0.055f, steelLight);
            }

            // 立柱四面的成排铆钉与中心装饰肋。
            foreach (float zFace in new[] { -0.515f, 0.515f })
            {
                Vector3 normal = zFace < 0f ? Vector3.Back : Vector3.Forward;
                int rows = 19;
                for (int col = -1; col <= 1; col += 2)
                {
                    AddBoltRow(b.Metal,
                        new Vector3(x + col * 0.34f, 1.18f, zFace),
                        new Vector3(x + col * 0.34f, postHeight - 0.28f, zFace),
                        rows, normal, 0.047f, 0.052f, steelLight);
                }
                AddBeam(b.Metal, new Vector3(x, 1.12f, zFace * 1.04f), new Vector3(x, postHeight - 0.36f, zFace * 1.04f), Vector3.Up, 0.11f, 0.075f, p.BodyDark, 0.25f);
            }
            foreach (float zSide in new[] { -0.515f, 0.515f })
            {
                Vector3 normal = new(-side, 0f, 0f);
                AddBoltRow(b.Metal,
                    new Vector3(x + side * 0.515f, 1.35f, zSide * 0.55f),
                    new Vector3(x + side * 0.515f, postHeight - 0.35f, zSide * 0.55f),
                    13, normal, 0.045f, 0.05f, steelLight);
            }

            // 立柱前后灯带，分段交错。
            for (int face = -1; face <= 1; face += 2)
            {
                float z = face * 0.545f;
                int segs = 9;
                float y0 = 1.42f, y1 = postHeight - 0.48f;
                float segLen = (y1 - y0) / segs;
                for (int k = 0; k < segs; k++)
                {
                    float cy = y0 + (k + 0.5f) * segLen;
                    MeshBatch lb = ((k + index + (side > 0 ? 1 : 0)) & 1) == 0 ? b.LightA : b.LightB;
                    AddBox(lb, x, cy, z, 0.105f, segLen - 0.08f, 0.075f, Colors.White);
                    AddBox(b.Metal, x, cy, z - face * 0.025f, 0.17f, 0.055f, 0.035f, p.MetalDark);
                }
                AddSphere(b.Status, new Vector3(x, postHeight + 0.43f, face * 0.28f), 0.13f, 6, 9, Colors.White);
            }
        }

        // 双平面钢桁架：下弦 + 内侧斜弦 + 外侧雪峰屋顶斜弦。
        for (int face = -1; face <= 1; face += 2)
        {
            float z = face * 0.62f;
            AddBeam(b.Body, new Vector3(-halfSpan, lowerChordY, z), new Vector3(halfSpan, lowerChordY, z), Vector3.Back, 0.48f, 0.42f, p.Body, 0.26f);
            AddBeam(b.Metal, new Vector3(-halfSpan, lowerChordY - 0.25f, z), new Vector3(halfSpan, lowerChordY - 0.25f, z), Vector3.Back, 0.12f, 0.62f, p.MetalDark, 0.22f);

            Vector3 peakOuter = new(0f, peakY, z);
            Vector3 peakInner = new(0f, peakY - trussDepth, z);
            for (int side = -1; side <= 1; side += 2)
            {
                Vector3 outerSpring = new(side * halfSpan, lowerChordY + 0.22f, z);
                Vector3 innerSpring = new(side * halfSpan, lowerChordY + 0.05f, z);
                AddBeam(b.Body, outerSpring, peakOuter, Vector3.Back, 0.48f, 0.40f, p.Body, 0.28f);
                AddBeam(b.Metal, innerSpring, peakInner, Vector3.Back, 0.34f, 0.32f, p.MetalDark.Lerp(p.Body, 0.4f), 0.27f);

                // 上/下弦间竖腹杆与交叉斜撑。
                int bays = 8;
                Vector3 prevOuter = outerSpring;
                Vector3 prevInner = innerSpring;
                for (int k = 1; k <= bays; k++)
                {
                    float t = k / (float)bays;
                    Vector3 o = outerSpring.Lerp(peakOuter, t);
                    Vector3 inn = innerSpring.Lerp(peakInner, t);
                    AddBeam(b.Metal, inn, o, Vector3.Back, 0.17f, 0.24f, steelLight, 0.25f);
                    if (k < bays)
                    {
                        AddBeam(b.Metal, prevInner, o, Vector3.Back, 0.14f, 0.21f, p.Metal, 0.22f);
                        AddBeam(b.Metal, prevOuter, inn, Vector3.Back, 0.14f, 0.21f, p.MetalDark, 0.22f);
                    }
                    // 节点板 + 铆钉。
                    float plateY = o.Y + 0.02f;
                    AddBox(b.Metal, o.X, plateY, z - face * 0.23f, 0.56f, 0.32f, 0.075f, p.MetalDark);
                    for (int r = 0; r < 4; r++)
                    {
                        float ox = ((r & 1) == 0 ? -0.18f : 0.18f);
                        float oy = ((r & 2) == 0 ? -0.075f : 0.075f);
                        AddBolt(b.Metal, new Vector3(o.X + ox, plateY + oy, z - face * 0.275f), new Vector3(0f, 0f, -face), 0.045f, 0.052f, steelLight);
                    }
                    AddBoltRow(b.Metal,
                        new Vector3(Mathf.Lerp(prevOuter.X, o.X, 0.18f), Mathf.Lerp(prevOuter.Y, o.Y, 0.18f) - 0.16f, z - face * 0.22f),
                        new Vector3(Mathf.Lerp(prevOuter.X, o.X, 0.82f), Mathf.Lerp(prevOuter.Y, o.Y, 0.82f) - 0.16f, z - face * 0.22f),
                        6, new Vector3(0f, 0f, -face), 0.043f, 0.05f, steelLight);
                    AddBoltRow(b.Metal,
                        new Vector3(Mathf.Lerp(prevInner.X, inn.X, 0.18f), Mathf.Lerp(prevInner.Y, inn.Y, 0.18f) + 0.12f, z - face * 0.18f),
                        new Vector3(Mathf.Lerp(prevInner.X, inn.X, 0.82f), Mathf.Lerp(prevInner.Y, inn.Y, 0.82f) + 0.12f, z - face * 0.18f),
                        5, new Vector3(0f, 0f, -face), 0.041f, 0.048f, steelLight);
                    prevOuter = o;
                    prevInner = inn;
                }

                // 屋顶积雪与冰凌。
                Vector3 snowA0 = outerSpring + new Vector3(0f, 0.31f, 0f) + new Vector3(0f, 0f, -face * 0.08f);
                Vector3 snowA1 = peakOuter + new Vector3(0f, 0.27f, 0f) + new Vector3(0f, 0f, -face * 0.08f);
                AddBeam(b.Soft, snowA0, snowA1, Vector3.Back, 0.34f, 0.52f, snow, 0.34f, 0.06f, seed + face * 31 + side * 13);
                for (int ic = 0; ic < 5; ic++)
                {
                    float f = 0.16f + ic * 0.17f;
                    Vector3 baseP = snowA0.Lerp(snowA1, f) + new Vector3(0f, 0.05f, -face * 0.22f);
                    float len = 0.32f + Hash01(seed + face * 19 + side * 11 + ic * 23) * 0.58f;
                    AddCone(b.Soft, baseP, baseP + new Vector3(0.04f * (Hash01(ic + seed) - 0.5f), -len, 0f), 0.085f, 6, snow);
                    AddCone(b.Soft, baseP + new Vector3(0f, 0.02f, -face * 0.13f), baseP + new Vector3(0f, -len * 0.72f, -face * 0.13f), 0.068f, 6, snowB);
                }

                // 屋顶两段外沿灯带。
                int slopeSegs = 9;
                for (int k = 0; k < slopeSegs; k++)
                {
                    float t0 = (k + 0.12f) / slopeSegs;
                    float t1 = (k + 0.88f) / slopeSegs;
                    Vector3 a0 = outerSpring.Lerp(peakOuter, t0) + new Vector3(0f, 0.42f, face * 0.23f);
                    Vector3 a1 = outerSpring.Lerp(peakOuter, t1) + new Vector3(0f, 0.42f, face * 0.23f);
                    MeshBatch lb = ((k + (side > 0 ? 1 : 0) + index) & 1) == 0 ? b.LightA : b.LightB;
                    AddBeam(lb, a0, a1, Vector3.Back, 0.095f, 0.075f, Colors.White, 0.34f);
                }
            }
        }

        // 前后桁架横向连接与雪峰脊梁。
        for (int k = 0; k <= 10; k++)
        {
            float t = k / 10f;
            float x = Mathf.Lerp(-halfSpan, halfSpan, t);
            float roofY = lowerChordY + (peakY - 0.22f - lowerChordY) * (1f - Mathf.Abs(x) / halfSpan);
            AddBeam(b.Metal, new Vector3(x, roofY, -0.62f), new Vector3(x, roofY, 0.62f), Vector3.Up, 0.24f, 0.22f, steelLight, 0.24f);
            AddBeam(b.Metal, new Vector3(x, lowerChordY, -0.62f), new Vector3(x, lowerChordY, 0.62f), Vector3.Up, 0.22f, 0.20f, p.MetalDark, 0.24f);
        }
        AddBeam(b.Metal, new Vector3(-halfSpan, lowerChordY, -0.62f), new Vector3(-halfSpan, lowerChordY, 0.62f), Vector3.Up, 0.38f, 0.34f, p.MetalDark, 0.22f);
        AddBeam(b.Metal, new Vector3(halfSpan, lowerChordY, -0.62f), new Vector3(halfSpan, lowerChordY, 0.62f), Vector3.Up, 0.38f, 0.34f, p.MetalDark, 0.22f);

        // 中央雪峰塔尖与 16 根斜拉索。
        float spireBase = peakY - 0.1f;
        float spireTop = peakY + 1.72f;
        AddBeam(b.Metal, new Vector3(0f, spireBase - 0.35f, 0f), new Vector3(0f, spireTop, 0f), Vector3.Back, 0.34f, 0.34f, steelLight, 0.22f);
        AddBeam(b.Metal, new Vector3(0f, spireTop - 0.18f, 0f), new Vector3(0f, spireTop + 0.12f, 0f), Vector3.Back, 0.62f, 0.62f, p.MetalDark, 0.22f);
        AddCone(b.Metal, new Vector3(0f, spireTop + 0.12f, 0f), new Vector3(0f, spireTop + 1.02f, 0f), 0.14f, 6, steelLight);
        AddSphere(b.Status, new Vector3(0f, spireTop + 0.36f, 0f), 0.22f, 8, 12, Colors.White);
        for (int face = -1; face <= 1; face += 2)
        {
            for (int side = -1; side <= 1; side += 2)
            {
                for (int c = 0; c < 4; c++)
                {
                    float tx = side * Mathf.Lerp(0.20f, 0.80f, c / 3f) * halfSpan;
                    Vector3 top = new(0f, spireTop - 0.06f - c * 0.16f, face * 0.12f);
                    Vector3 anchor = new(tx, lowerChordY + 0.27f, face * 0.70f);
                    var cable = new List<Vector3>(12);
                    for (int q = 0; q <= 11; q++)
                    {
                        float f = q / 11f;
                        Vector3 pt = top.Lerp(anchor, f);
                        pt.Y -= Mathf.Sin(f * Mathf.Pi) * 0.38f;
                        cable.Add(pt);
                    }
                    Color cableCol = c % 2 == 0 ? steelLight : p.Metal;
                    AddTube(b.Metal, cable, 0.056f, 0.048f, 6, cableCol, cableCol, true);
                    AddBolt(b.Metal, anchor + new Vector3(0f, 0f, -face * 0.14f), new Vector3(0f, 0f, -face), 0.085f, 0.075f, p.MetalDark);
                    // 拉索中段金属索夹。
                    Vector3 clip = cable[6];
                    AddBeam(b.Metal, clip - new Vector3(0.15f, 0f, 0f), clip + new Vector3(0.15f, 0f, 0f), Vector3.Back, 0.16f, 0.15f, p.MetalDark, 0.3f);
                }
            }
        }

        // 下弦前后面成排铆钉与分段灯带。
        for (int face = -1; face <= 1; face += 2)
        {
            float z = face * 0.84f;
            Vector3 normal = new(0f, 0f, face);
            AddBoltRow(b.Metal, new Vector3(-halfSpan + 0.56f, lowerChordY + 0.12f, z), new Vector3(halfSpan - 0.56f, lowerChordY + 0.12f, z), 42, normal, 0.044f, 0.05f, steelLight);
            AddBoltRow(b.Metal, new Vector3(-halfSpan + 0.56f, lowerChordY - 0.12f, z), new Vector3(halfSpan - 0.56f, lowerChordY - 0.12f, z), 42, normal, 0.044f, 0.05f, steelLight);
            int segs = 18;
            float step = (halfSpan * 2f - 1.1f) / segs;
            for (int k = 0; k < segs; k++)
            {
                float cx = -halfSpan + 0.55f + (k + 0.5f) * step;
                MeshBatch lb = ((k + index) & 1) == 0 ? b.LightA : b.LightB;
                AddBox(lb, cx, lowerChordY, z + face * 0.015f, step - 0.10f, 0.095f, 0.07f, Colors.White);
            }
        }

        // 主标题牌 + 雪峰铭牌框。
        const float signY = 8.93f;
        float signW = Mathf.Min(10.6f, halfSpan * 0.78f);
        AddBox(b.Body, 0f, signY, -0.30f, signW, 1.36f, 0.26f, p.Sign);
        AddBeam(b.Metal, new Vector3(-signW * 0.5f, signY + 0.73f, -0.30f), new Vector3(signW * 0.5f, signY + 0.73f, -0.30f), Vector3.Back, 0.16f, 0.32f, steelLight, 0.28f);
        AddBeam(b.Metal, new Vector3(-signW * 0.5f, signY - 0.73f, -0.30f), new Vector3(signW * 0.5f, signY - 0.73f, -0.30f), Vector3.Back, 0.16f, 0.32f, steelLight, 0.28f);
        for (int side = -1; side <= 1; side += 2)
        {
            float sx = side * signW * 0.5f;
            AddBeam(b.Metal, new Vector3(sx, signY - 0.73f, -0.30f), new Vector3(sx, signY + 0.73f, -0.30f), Vector3.Back, 0.16f, 0.32f, steelLight, 0.28f);
            for (int r = 0; r < 4; r++)
                AddBolt(b.Metal, new Vector3(sx + side * 0.09f, signY - 0.52f + r * 0.35f, -0.49f), Vector3.Back, 0.048f, 0.05f, p.MetalDark);
        }
        for (int f = -1; f <= 1; f += 2)
        {
            float zf = f < 0 ? -0.475f : 0.475f;
            AddBox(b.LightA, 0f, signY + 0.56f, zf, signW - 0.85f, 0.065f, 0.055f, Colors.White);
            AddBox(b.LightB, 0f, signY - 0.56f, zf, signW - 0.85f, 0.065f, 0.055f, Colors.White);
        }
        // 背后铭牌为实体背板，双面均可读。
        AddBox(b.Metal, 0f, signY, 0.30f, signW + 0.12f, 1.48f, 0.12f, p.BodyDark);

        AddLabels(gate, p, signY, -0.455f, 0.38f, signW, 10.42f, -0.82f, 0.82f);
        return lowerChordY - 0.30f;
    }

    /* ------------------------------------------------------------------ */
    /* Redwood：巨木 / 树根木拱门                                           */
    /* ------------------------------------------------------------------ */

    private static float BuildRedwood(
        CheckpointGate gate,
        GateBatches b,
        float halfSpan,
        float postHeight,
        int seed,
        int index,
        bool isStart,
        GatePalette p)
    {
        const float postRadius = 0.56f;
        float springY = 8.68f;
        float rise = 2.08f + (isStart ? 0.10f : 0f);
        Color bark = p.Body;
        Color barkDark = p.BodyDark;
        Color barkLight = p.BodyLight;
        Color moss = new Color("#657e3d");
        Color leafDark = new Color("#285032");
        Color leafMid = new Color("#4d7d42");
        Color leafGold = p.AccentA.Lerp(new Color("#d69a43"), 0.46f);

        Vector3 TrunkPoint(int side, float t)
        {
            float y = Mathf.Lerp(-0.28f, postHeight, t);
            float env = Mathf.Sin(Mathf.Clamp(t, 0f, 1f) * Mathf.Pi);
            float x = side * halfSpan + side * 0.16f * env * Mathf.Sin(t * 9.6f + side * 0.4f);
            float z = 0.13f * env * Mathf.Sin(t * 7.4f + side * 1.15f + 0.3f);
            return new Vector3(x, y, z);
        }

        float TrunkRadius(float t)
        {
            float flare = 0.19f * Mathf.Pow(1f - t, 5.2f);
            float knots = 0.026f * Mathf.Sin(t * 21f + seed * 0.13f) + 0.016f * Mathf.Sin(t * 39f + 1.7f);
            return postRadius + flare + knots * Mathf.Clamp(t * 6f, 0f, 1f);
        }

        for (int side = -1; side <= 1; side += 2)
        {
            float x = side * halfSpan;
            var trunk = new List<Vector3>(33);
            for (int i = 0; i <= 32; i++) trunk.Add(TrunkPoint(side, i / 32f));
            AddOrganicSweep(
                b.Body,
                trunk,
                TrunkRadius,
                t => TrunkRadius(t) * 0.94f,
                12,
                (t, s) =>
                {
                    int band = (int)(t * 25f + seed * 0.03f + side * 2f);
                    Color baseCol = bark.Lerp(barkDark, Hash01(seed + side * 41 + band * 17) * 0.56f);
                    return baseCol.Lerp(barkLight, Hash01(seed + band * 23 + s * 7) * 0.24f);
                },
                seed + side * 19,
                0.095f);

            // 基部巨石与苔藓团。
            for (int r = 0; r < 7; r++)
            {
                float z = Mathf.Lerp(-2.15f, 2.15f, r / 6f);
                float outX = side * (0.72f + 0.34f * Hash01(seed + r * 37 + side * 5));
                float rad = 0.34f + 0.19f * Hash01(seed + r * 59 + 4);
                Vector3 center = new(x + outX, 0.14f, z * 0.67f);
                AddRockBlob(b.Metal, center, rad, rad * 1.18f, seed + r * 71 + side * 9, barkDark.Lerp(p.MetalDark, 0.4f), barkLight.Lerp(moss, 0.5f), 6, 9);
            }
            for (int r = 0; r < 5; r++)
            {
                float z = Mathf.Lerp(-1.75f, 1.75f, r / 4f);
                Vector3 c = new(x + side * 0.58f, 0.44f + 0.06f * r, z * 0.72f);
                AddRockBlob(b.Soft, c, 0.26f + 0.08f * Hash01(seed + r * 31), 0.22f, seed + side * 17 + r * 61, moss.Darkened(0.1f), leafMid.Lightened(0.12f), 5, 8);
            }

            // 向赛道纵向与路肩外侧伸展的盘根，限制外伸距离避免侵入观众看台。
            for (int r = 0; r < 10; r++)
            {
                int zSign = (r & 1) == 0 ? 1 : -1;
                int tier = r / 2;
                float zReach = 1.35f + tier * 0.48f + 0.28f * Hash01(seed + r * 23 + side * 3);
                float xReach = (0.28f + 0.23f * tier + 0.18f * Hash01(seed + r * 47 + 8)) * side;
                float startY = 0.46f - 0.04f * tier;
                var root = new List<Vector3>(8);
                for (int q = 0; q <= 7; q++)
                {
                    float f = q / 7f;
                    float ease = f * f * (3f - 2f * f);
                    float wave = Mathf.Sin(f * Mathf.Pi * 1.3f + r * 0.7f) * 0.17f;
                    root.Add(new Vector3(
                        x + xReach * ease + side * wave * 0.58f,
                        Mathf.Lerp(startY, -0.06f, ease) + Mathf.Sin(f * Mathf.Pi) * 0.22f,
                        zSign * zReach * ease + wave * 0.62f));
                }
                float rootRadius = 0.25f - 0.014f * tier;
                AddTube(
                    b.Body,
                    root,
                    rootRadius,
                    0.026f,
                    8,
                    f => barkDark.Lerp(bark, 0.2f + 0.45f * Hash01(seed + r * 11 + (int)(f * 7f))).Lerp(moss, f > 0.68f ? 0.22f : 0f),
                    true,
                    f => 1f + 0.16f * Mathf.Sin(f * 13f + r));
                // 分枝根须。
                for (int br = 0; br < 2; br++)
                {
                    float f0 = br == 0 ? 0.42f : 0.67f;
                    Vector3 origin = root[Mathf.RoundToInt(f0 * 7f)];
                    var twig = new List<Vector3>(5);
                    float zBias = zSign * (br == 0 ? 0.64f : 0.30f);
                    float xBias = side * (br == 0 ? 0.78f : 0.26f);
                    for (int q = 0; q <= 4; q++)
                    {
                        float f = q / 4f;
                        twig.Add(origin + new Vector3(xBias * f + Mathf.Sin(f * 4f + br) * 0.09f, -0.16f * f + Mathf.Sin(f * Mathf.Pi) * 0.09f, zBias * f));
                    }
                    AddTube(b.Body, twig, rootRadius * 0.42f, 0.016f, 6, f => barkDark.Lerp(barkLight, 0.2f + f * 0.25f), true);
                }
            }

            // 树皮纵向沟脊。
            for (int ridge = 0; ridge < 18; ridge++)
            {
                float baseAngle = Mathf.Tau * ridge / 18f + (Hash01(seed + ridge * 31 + side) - 0.5f) * 0.16f;
                var line = new List<Vector3>(10);
                for (int q = 0; q <= 9; q++)
                {
                    float t = Mathf.Lerp(0.045f, 0.965f, q / 9f);
                    float angle = baseAngle + 0.25f * Mathf.Sin(t * 8.6f + ridge * 1.3f + side);
                    float rad = TrunkRadius(t) + 0.022f + 0.018f * Mathf.Sin(t * 24f + ridge);
                    Vector3 center = TrunkPoint(side, t);
                    line.Add(center + new Vector3(Mathf.Cos(angle) * rad, 0f, Mathf.Sin(angle) * rad));
                }
                Color ridgeCol = (ridge + side + seed) % 3 == 0 ? barkLight : barkDark.Lerp(bark, 0.25f + 0.45f * Hash01(seed + ridge * 17));
                AddTube(b.Body, line, 0.047f, 0.027f, 5, f => ridgeCol.Lerp(barkDark, 0.15f + f * 0.25f), true, f => 0.82f + 0.3f * Mathf.Sin(f * Mathf.Pi));
            }

            // 树瘤与节疤。
            for (int k = 0; k < 7; k++)
            {
                float t = 0.16f + k * 0.115f;
                float angle = Mathf.Tau * Hash01(seed + side * 31 + k * 67);
                Vector3 center = TrunkPoint(side, t);
                float r = TrunkRadius(t) - 0.02f;
                Vector3 pos = center + new Vector3(Mathf.Cos(angle) * r, 0f, Mathf.Sin(angle) * r);
                float size = 0.17f + 0.11f * Hash01(seed + k * 43);
                AddSphere(b.Body, pos, size, 6, 9, bark.Lerp(barkDark, 0.35f + k * 0.04f));
                AddSphere(b.Metal, pos + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * (size * 0.62f), size * 0.43f, 5, 8, p.MetalDark);
            }

            // 铜箍带与铆钉。
            for (int k = 0; k < 6; k++)
            {
                float t = 0.11f + k * 0.155f;
                Vector3 center = TrunkPoint(side, t);
                float rad = TrunkRadius(t) + 0.035f;
                AddBeam(b.Metal, center + new Vector3(0f, -0.10f, 0f), center + new Vector3(0f, 0.10f, 0f), Vector3.Back, rad * 2f, rad * 2f, p.Metal, 0.31f);
                for (int r = 0; r < 6; r++)
                {
                    float angle = Mathf.Tau * r / 6f + 0.4f;
                    Vector3 dir = new(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                    AddBolt(b.Metal, center + dir * (rad + 0.01f) + Vector3.Up * 0.015f, dir, 0.046f, 0.052f, p.MetalDark.Lerp(p.Metal, 0.42f));
                }
            }

            // 树干嵌灯与顶部状态晶灯。
            for (int face = -1; face <= 1; face += 2)
            {
                float z = face * (postRadius + 0.13f);
                int segs = 8;
                float y0 = 1.05f, y1 = postHeight - 0.85f;
                float segLen = (y1 - y0) / segs;
                AddBeam(b.Metal, new Vector3(x, y0 - 0.12f, z), new Vector3(x, y1 + 0.12f, z), Vector3.Up, 0.12f, 0.08f, p.MetalDark, 0.25f);
                for (int k = 0; k < segs; k++)
                {
                    float cy = y0 + (k + 0.5f) * segLen;
                    MeshBatch lb = ((k + index + (side > 0 ? 1 : 0)) & 1) == 0 ? b.LightA : b.LightB;
                    AddBox(lb, x, cy, z + face * 0.055f, 0.085f, segLen - 0.10f, 0.07f, Colors.White);
                }
                AddBeam(b.Metal, new Vector3(x, postHeight - 0.22f, face * 0.25f), new Vector3(x, postHeight + 0.35f, face * 0.25f), Vector3.Back, 0.32f, 0.32f, p.MetalDark, 0.24f);
                AddSphere(b.Status, new Vector3(x, postHeight + 0.48f, face * 0.25f), 0.145f, 7, 10, Colors.White);
            }
        }

        // 双主拱肋 + 中央交织副拱。
        for (int face = -1; face <= 1; face += 2)
        {
            float z = face * 0.58f;
            var arch = ArchSpine(halfSpan, springY, rise, z, 38, 0.86f);
            AddOrganicSweep(
                b.Body,
                arch,
                t => 0.66f + 0.065f * Mathf.Sin(t * 11f + seed * 0.07f),
                t => 0.55f + 0.04f * Mathf.Sin(t * 16f + face),
                13,
                (t, s) =>
                {
                    int band = (int)(t * 31f + face * 5 + seed * 0.02f);
                    Color col = bark.Lerp(barkDark, Hash01(seed + band * 29 + s * 7) * 0.54f);
                    if (Hash01(seed + band * 37 + 3) > 0.76f) col = col.Lerp(moss, 0.32f);
                    return col.Lerp(barkLight, Hash01(seed + band * 53 + s) * 0.22f);
                },
                seed + face * 113,
                0.105f);

            // 沿拱肋的铜箍卡扣与铆钉。
            for (int k = 2; k <= 36; k += 6)
            {
                Vector3 c = arch[k];
                float zSurf = face * (0.58f + 0.58f);
                AddBeam(b.Metal, new Vector3(c.X, c.Y - 0.72f, zSurf), new Vector3(c.X, c.Y + 0.72f, zSurf), Vector3.Back, 0.22f, 0.16f, p.Metal, 0.25f);
                AddBeam(b.Metal, new Vector3(c.X, c.Y - 0.74f, face * 0.21f), new Vector3(c.X, c.Y + 0.74f, face * 0.21f), Vector3.Right, 0.22f, 0.17f, p.MetalDark, 0.24f);
                for (int r = -1; r <= 1; r += 2)
                    AddBolt(b.Metal, new Vector3(c.X + r * 0.51f, c.Y, zSurf + face * 0.09f), new Vector3(0f, 0f, face), 0.05f, 0.055f, p.MetalDark.Lerp(p.Metal, 0.4f));
            }

            // 发光木纹灯带（前拱暖金、后拱薄荷）。
            var glowLine = new List<Vector3>();
            for (int k = 2; k < 37; k++)
                glowLine.Add(arch[k] + new Vector3(0f, -0.12f, face * 0.60f));
            AddTube(face < 0 ? b.LightA : b.LightB, glowLine, 0.052f, 0.052f, 6, Colors.White, Colors.White, true);
        }

        // 中央交织副拱，形成三层木拱层次。
        var centerArch = ArchSpine(halfSpan * 0.965f, springY + 0.12f, rise + 0.02f, 0f, 34, 0.84f);
        AddOrganicSweep(
            b.Body,
            centerArch,
            t => 0.36f + 0.04f * Mathf.Sin(t * 13f),
            t => 0.32f + 0.03f * Mathf.Cos(t * 15f),
            10,
            (t, s) => bark.Lerp(barkLight, 0.18f + 0.32f * Hash01(seed + (int)(t * 28f) * 17 + s)),
            seed + 919,
            0.11f);

        // 前后主拱间的木质横撑与斜撑。
        for (int k = 3; k <= 35; k += 4)
        {
            Vector3 c = ArchSpine(halfSpan, springY, rise, 0f, 38, 0.86f)[k];
            AddBeam(b.Body, new Vector3(c.X, c.Y, -0.72f), new Vector3(c.X, c.Y, 0.72f), Vector3.Up, 0.23f, 0.22f, barkDark.Lerp(bark, 0.32f), 0.28f);
            AddBolt(b.Metal, new Vector3(c.X, c.Y, -0.86f), Vector3.Back, 0.06f, 0.065f, p.Metal);
            AddBolt(b.Metal, new Vector3(c.X, c.Y, 0.86f), Vector3.Forward, 0.06f, 0.065f, p.Metal);
        }
        var archRef = ArchSpine(halfSpan, springY, rise, 0f, 38, 0.86f);
        for (int k = 4; k <= 32; k += 8)
        {
            Vector3 a = archRef[k];
            Vector3 c = archRef[Mathf.Min(38, k + 6)];
            AddBeam(b.Body, new Vector3(a.X, a.Y, -0.66f), new Vector3(c.X, c.Y, 0.66f), Vector3.Up, 0.15f, 0.15f, barkDark.Lerp(barkLight, 0.25f), 0.28f);
            AddBeam(b.Body, new Vector3(a.X, a.Y, 0.66f), new Vector3(c.X, c.Y, -0.66f), Vector3.Up, 0.15f, 0.15f, barkDark.Lerp(barkLight, 0.25f), 0.28f);
        }

        // 从树干向拱肋生长的斜撑枝干。
        for (int side = -1; side <= 1; side += 2)
        {
            for (int face = -1; face <= 1; face += 2)
            {
                for (int k = 0; k < 2; k++)
                {
                    Vector3 start = new(side * (halfSpan - 0.12f), 6.25f + k * 0.72f, face * 0.38f);
                    Vector3 end = new(side * halfSpan * (0.72f - k * 0.14f), 9.53f + k * 0.30f, face * 0.66f);
                    var brace = new List<Vector3>(8);
                    for (int q = 0; q <= 7; q++)
                    {
                        float f = q / 7f;
                        Vector3 pt = start.Lerp(end, f);
                        pt.Y += Mathf.Sin(f * Mathf.Pi) * (0.24f + k * 0.09f);
                        pt.Z += Mathf.Sin(f * Mathf.Pi * 1.4f) * face * 0.22f;
                        brace.Add(pt);
                    }
                    AddTube(b.Body, brace, 0.17f - k * 0.035f, 0.075f, 8, f => bark.Lerp(barkLight, 0.14f + f * 0.16f), true);
                    AddBolt(b.Metal, start + new Vector3(0f, 0f, face * 0.20f), new Vector3(0f, 0f, face), 0.075f, 0.065f, p.Metal);
                    AddBolt(b.Metal, end + new Vector3(0f, 0f, face * 0.18f), new Vector3(0f, 0f, face), 0.07f, 0.06f, p.Metal);
                }
            }
        }

        // 树冠叶簇：拱顶、柱顶与侧枝。
        for (int k = 0; k < 15; k++)
        {
            float t = 0.08f + k * 0.06f;
            Vector3 c = archRef[Mathf.Clamp(Mathf.RoundToInt(t * 38f), 0, 38)];
            for (int face = -1; face <= 1; face += 2)
            {
                Vector3 leafCenter = c + new Vector3((Hash01(seed + k * 31 + face) - 0.5f) * 0.8f, 0.58f + 0.25f * Hash01(seed + k * 53), face * (0.62f + 0.22f * Hash01(seed + k * 19)));
                AddLeafCluster(b.Soft, leafCenter, new Vector3(1.08f, 0.58f, 0.72f), 15, seed + k * 131 + face * 31, leafDark, leafMid, 0.72f);
                if (k % 2 == 0)
                    AddLeafCluster(b.Soft, leafCenter + new Vector3(0.45f * face, 0.24f, 0.34f), new Vector3(0.78f, 0.48f, 0.60f), 8, seed + k * 173 + face * 17, leafMid, leafGold, 0.58f);
            }
        }
        for (int side = -1; side <= 1; side += 2)
        {
            Vector3 top = TrunkPoint(side, 0.92f);
            for (int cluster = 0; cluster < 4; cluster++)
            {
                Vector3 c = top + new Vector3(side * (0.35f + cluster * 0.28f), 0.38f + 0.25f * cluster, -0.72f + cluster * 0.48f);
                AddLeafCluster(b.Soft, c, new Vector3(0.98f, 0.68f, 0.86f), 18, seed + side * 197 + cluster * 89, leafDark, cluster == 3 ? leafGold : leafMid, 0.74f);
            }
        }

        // 垂藤与叶团。
        for (int k = 0; k < 14; k++)
        {
            float t = 0.13f + k * 0.056f;
            int idx = Mathf.Clamp(Mathf.RoundToInt(t * 38f), 2, 36);
            Vector3 c = archRef[idx];
            float available = Mathf.Max(0.18f, c.Y - 0.72f - 8.12f);
            float len = Mathf.Min(available, 0.55f + 0.72f * Hash01(seed + k * 47));
            int face = (k & 1) == 0 ? -1 : 1;
            var vine = new List<Vector3>(6);
            for (int q = 0; q <= 5; q++)
            {
                float f = q / 5f;
                vine.Add(c + new Vector3(Mathf.Sin(f * 2.8f + k) * 0.22f * f, -0.56f - len * f, face * (0.80f + 0.10f * Mathf.Sin(f * Mathf.Pi))));
            }
            Color vineCol = leafDark.Lerp(moss, 0.34f);
            AddTube(b.Soft, vine, 0.032f, 0.019f, 5, vineCol, vineCol, true);
            AddLeafCluster(b.Soft, vine[5] + new Vector3(0f, 0.08f, 0f), new Vector3(0.34f, 0.24f, 0.34f), 7, seed + k * 83, leafDark, leafGold, 0.44f);
        }

        // 七盏悬挂森林灯，底部始终保持在 8.15m 以上。
        for (int k = 0; k < 7; k++)
        {
            float t = 0.16f + k * 0.113f;
            int idx = Mathf.Clamp(Mathf.RoundToInt(t * 38f), 2, 36);
            Vector3 anchor = archRef[idx];
            float centerY = Mathf.Max(8.48f, anchor.Y - 1.12f);
            float z = -0.94f;
            Vector3 top = new(anchor.X, Mathf.Max(centerY + 0.36f, anchor.Y - 0.62f), z);
            AddTube(b.Metal, new[] { top, new Vector3(anchor.X, centerY + 0.34f, z) }, 0.022f, 0.022f, 5, p.MetalDark, p.MetalDark, true);
            Vector3 center = new(anchor.X, centerY, z);
            MeshBatch glow = (k & 1) == 0 ? b.LightA : b.LightB;
            AddSphere(glow, center, 0.19f, 7, 10, Colors.White);
            AddCone(b.Metal, center + new Vector3(0f, 0.16f, 0f), center + new Vector3(0f, 0.46f, 0f), 0.25f, 7, p.MetalDark);
            AddCone(b.Metal, center + new Vector3(0f, -0.14f, 0f), center + new Vector3(0f, -0.38f, 0f), 0.18f, 7, p.Metal);
            for (int q = 0; q < 4; q++)
            {
                float a = Mathf.Tau * q / 4f + 0.6f;
                Vector3 off = new(Mathf.Cos(a) * 0.205f, 0f, Mathf.Sin(a) * 0.205f);
                AddBeam(b.Metal, center + off + Vector3.Down * 0.19f, center + off + Vector3.Up * 0.19f, Vector3.Back, 0.045f, 0.045f, p.MetalDark, 0.32f);
            }
        }

        // 前后木制标题牌（双面），由铜箍吊挂。
        const float signY = 8.82f;
        float signW = Mathf.Min(10.0f, halfSpan * 0.74f);
        const float signH = 1.24f;
        for (int face = -1; face <= 1; face += 2)
        {
            float zc = face * 1.30f;
            float zFront = face * (1.30f + 0.16f);
            AddBox(b.Body, 0f, signY, zc, signW, signH, 0.24f, p.Sign);
            // 木板拼缝与木纹压条。
            for (int seam = -1; seam <= 1; seam++)
            {
                float sy = signY + seam * 0.33f;
                AddBeam(b.Body, new Vector3(-signW * 0.48f, sy, zFront - face * 0.01f), new Vector3(signW * 0.48f, sy, zFront - face * 0.01f), Vector3.Back, 0.035f, 0.04f, p.BodyDark, 0.32f);
            }
            for (int r = 0; r < 9; r++)
            {
                float sx = Mathf.Lerp(-signW * 0.44f, signW * 0.44f, r / 8f);
                AddBolt(b.Metal, new Vector3(sx, signY + signH * 0.42f, zFront), new Vector3(0f, 0f, face), 0.045f, 0.052f, p.Metal);
                AddBolt(b.Metal, new Vector3(sx, signY - signH * 0.42f, zFront), new Vector3(0f, 0f, face), 0.045f, 0.052f, p.Metal);
            }
            // 原木边框。
            AddBeam(b.Body, new Vector3(-signW * 0.5f - 0.05f, signY + signH * 0.5f + 0.06f, zc), new Vector3(signW * 0.5f + 0.05f, signY + signH * 0.5f + 0.06f, zc), Vector3.Back, 0.21f, 0.34f, p.BodyLight, 0.32f);
            AddBeam(b.Body, new Vector3(-signW * 0.5f - 0.05f, signY - signH * 0.5f - 0.06f, zc), new Vector3(signW * 0.5f + 0.05f, signY - signH * 0.5f - 0.06f, zc), Vector3.Back, 0.21f, 0.34f, p.BodyLight, 0.32f);
            for (int sx = -1; sx <= 1; sx += 2)
            {
                float x = sx * (signW * 0.5f + 0.05f);
                AddBeam(b.Body, new Vector3(x, signY - signH * 0.5f - 0.08f, zc), new Vector3(x, signY + signH * 0.5f + 0.08f, zc), Vector3.Back, 0.22f, 0.34f, p.BodyLight, 0.32f);
                AddBolt(b.Metal, new Vector3(x, signY + signH * 0.5f + 0.06f, zFront), new Vector3(0f, 0f, face), 0.07f, 0.07f, p.MetalDark);
                AddBolt(b.Metal, new Vector3(x, signY - signH * 0.5f - 0.06f, zFront), new Vector3(0f, 0f, face), 0.07f, 0.07f, p.MetalDark);
                // 吊索至主拱。
                Vector3 archHook = new(x * 0.82f, 10.24f + Mathf.Abs(x) * 0.06f, face * 0.68f);
                Vector3 plaqueHook = new(x * 0.84f, signY + signH * 0.5f + 0.10f, zc);
                var rope = new List<Vector3> { plaqueHook, plaqueHook.Lerp(archHook, 0.5f) + new Vector3(0f, -0.05f, face * 0.12f), archHook };
                AddTube(b.Metal, rope, 0.035f, 0.032f, 6, p.MetalDark, p.Metal, true);
                AddBolt(b.Metal, archHook + new Vector3(0f, 0f, face * 0.10f), new Vector3(0f, 0f, face), 0.075f, 0.07f, p.MetalDark);
            }
            // 牌匾下沿暖色灯条与两端叶饰。
            AddBox(face < 0 ? b.LightA : b.LightB, 0f, signY - signH * 0.5f - 0.19f, zFront, signW - 1.2f, 0.075f, 0.06f, Colors.White);
            AddLeafCluster(b.Soft, new Vector3(-signW * 0.5f - 0.12f, signY + signH * 0.48f, zc + face * 0.10f), new Vector3(0.44f, 0.34f, 0.30f), 8, seed + face * 71 + 11, leafMid, leafGold, 0.45f);
            AddLeafCluster(b.Soft, new Vector3(signW * 0.5f + 0.12f, signY + signH * 0.48f, zc + face * 0.10f), new Vector3(0.44f, 0.34f, 0.30f), 8, seed + face * 89 + 17, leafMid, leafGold, 0.45f);
        }

        // 拱顶状态徽牌，使 START / CHECKPOINT 文案保持清晰。
        const float badgeY = 10.76f;
        for (int face = -1; face <= 1; face += 2)
        {
            float zc = face * 1.22f;
            AddBox(b.Body, 0f, badgeY, zc, 4.25f, 0.58f, 0.17f, p.Sign);
            AddBeam(b.Metal, new Vector3(-2.1f, badgeY + 0.29f, zc), new Vector3(2.1f, badgeY + 0.29f, zc), Vector3.Back, 0.095f, 0.23f, p.Metal, 0.25f);
            AddBeam(b.Metal, new Vector3(-2.1f, badgeY - 0.29f, zc), new Vector3(2.1f, badgeY - 0.29f, zc), Vector3.Back, 0.095f, 0.23f, p.Metal, 0.25f);
            for (int sx = -1; sx <= 1; sx += 2)
                AddBolt(b.Metal, new Vector3(sx * 1.92f, badgeY, zc + face * 0.10f), new Vector3(0f, 0f, face), 0.06f, 0.055f, p.MetalDark);
        }
        AddSphere(b.Status, new Vector3(0f, 11.44f, 0f), 0.21f, 8, 11, Colors.White);
        AddCone(b.Metal, new Vector3(0f, 11.48f, 0f), new Vector3(0f, 12.04f, 0f), 0.16f, 7, p.Metal);

        AddLabels(gate, p, signY, -1.475f, 1.475f, signW, badgeY, -1.325f, 1.325f);
        return springY - 0.64f;
    }

    /* ------------------------------------------------------------------ */
    /* Dune：风蚀砂岩双拱 / 沙丘拱门                                        */
    /* ------------------------------------------------------------------ */

    private static float BuildDune(
        CheckpointGate gate,
        GateBatches b,
        float halfSpan,
        float postHeight,
        int seed,
        int index,
        bool isStart,
        GatePalette p)
    {
        Color rustDeep = new("#733b2c");
        Color rust = new("#b96c48");
        Color ochre = new("#d2925e");
        Color sandPale = new("#edbb89");
        Color shadow = new("#4a2d27");
        Color bronze = p.Metal;
        float springY = 8.82f;
        float rise = 2.02f + (isStart ? 0.08f : 0f);

        Color Strata(float y, int s, float tone, int salt)
        {
            int band = Mathf.FloorToInt((y + 0.8f) / 0.57f + seed * 0.017f + salt * 0.04f);
            Color baseCol = (band & 3) switch
            {
                0 => rust,
                1 => ochre,
                2 => rustDeep.Lerp(rust, 0.52f),
                _ => sandPale.Lerp(ochre, 0.42f),
            };
            float grain = Hash01(seed + band * 131 + s * 29 + salt * 17);
            return baseCol.Lerp(grain > 0.56f ? sandPale : shadow, (grain - 0.5f) * 0.34f * tone + 0.06f * tone);
        }

        Vector3 PillarPoint(int side, float t)
        {
            float y = Mathf.Lerp(-0.32f, postHeight + 0.24f, t);
            float env = Mathf.Sin(Mathf.Clamp(t, 0f, 1f) * Mathf.Pi);
            float x = side * halfSpan + side * 0.11f * env * Mathf.Sin(t * 10.2f + side * 0.6f);
            float z = 0.10f * env * Mathf.Sin(t * 8.4f + 1.2f + side * 0.35f);
            return new Vector3(x, y, z);
        }

        float PillarRadiusU(float t)
        {
            float baseFlare = 0.26f * Mathf.Pow(1f - t, 3.3f) + 0.10f * Mathf.Pow(t, 5f);
            float strataStep = 0.038f * Mathf.Sin(t * 37f + seed * 0.08f) + 0.026f * Mathf.Sin(t * 61f + 1.3f);
            return 0.63f + baseFlare + strataStep;
        }

        for (int side = -1; side <= 1; side += 2)
        {
            float x = side * halfSpan;
            var pillar = new List<Vector3>(29);
            for (int i = 0; i <= 28; i++) pillar.Add(PillarPoint(side, i / 28f));
            AddOrganicSweep(
                b.Body,
                pillar,
                PillarRadiusU,
                t => PillarRadiusU(t) * 0.90f,
                14,
                (t, s) =>
                {
                    float y = Mathf.Lerp(-0.32f, postHeight + 0.24f, t) + 0.06f * Mathf.Sin(s * 2.1f + t * 8f);
                    return Strata(y, s, 1f, side);
                },
                seed + side * 37,
                0.14f);

            // 风蚀水平岩层凸台。
            int ledges = 10;
            for (int k = 0; k < ledges; k++)
            {
                float t = (k + 0.55f) / ledges;
                float y = Mathf.Lerp(0.35f, postHeight - 0.35f, k / (float)(ledges - 1));
                float wobbleX = (Hash01(seed + k * 43 + side * 11) - 0.5f) * 0.18f;
                float wobbleZ = (Hash01(seed + k * 59 + side * 7) - 0.5f) * 0.16f;
                float w = 1.54f + 0.28f * Hash01(seed + k * 31 + side) + (1f - t) * 0.18f;
                float d = 1.30f + 0.23f * Hash01(seed + k * 71 + side);
                float thick = 0.12f + 0.055f * Hash01(seed + k * 17 + side * 3);
                Color col = k % 3 == 0 ? ochre.Lerp(sandPale, 0.35f) : k % 3 == 1 ? rustDeep.Lerp(rust, 0.48f) : rust.Lerp(ochre, 0.48f);
                AddBeam(b.Body,
                    new Vector3(x + wobbleX, y, wobbleZ),
                    new Vector3(x + wobbleX, y + thick, wobbleZ),
                    Vector3.Back, w, d, col, 0.29f, 0.035f, seed + k * 23 + side);
                // 凸台边缘剥蚀小石块。
                for (int chip = 0; chip < 3; chip++)
                {
                    float cz = Mathf.Lerp(-d * 0.36f, d * 0.36f, chip / 2f);
                    float cx = x + (side * (w * 0.52f + 0.06f)) + (Hash01(seed + k * 83 + chip) - 0.5f) * 0.18f;
                    AddRockBlob(b.Body, new Vector3(cx, y + thick * 0.46f, wobbleZ + cz), 0.15f + 0.06f * Hash01(seed + k * 37 + chip * 5), 0.24f, seed + k * 19 + chip * 7 + side * 3, col.Darkened(0.08f), col.Lightened(0.12f), 4, 7);
                }
            }

            // 垂直风蚀沟脊与石壁细层。
            float[] ridgeAngles = { -2.55f, -1.72f, -0.78f, 0.22f, 1.18f, 2.10f };
            for (int r = 0; r < ridgeAngles.Length; r++)
            {
                float angle = ridgeAngles[r] + (Hash01(seed + r * 71 + side * 3) - 0.5f) * 0.16f;
                var ridge = new List<Vector3>(13);
                for (int q = 0; q <= 12; q++)
                {
                    float t = Mathf.Lerp(0.06f, 0.955f, q / 12f);
                    Vector3 center = PillarPoint(side, t);
                    float ru = PillarRadiusU(t) + 0.035f;
                    float rv = ru * 0.90f;
                    ridge.Add(new Vector3(center.X + Mathf.Cos(angle) * ru, center.Y, center.Z + Mathf.Sin(angle) * rv));
                }
                Color ridgeCol = r % 2 == 0 ? ochre.Lerp(sandPale, 0.26f) : rustDeep.Lerp(rust, 0.35f);
                AddTube(b.Body, ridge, 0.12f - r * 0.007f, 0.07f, 7,
                    f => Strata(Mathf.Lerp(0.8f, postHeight, f), r, 0.88f, side + r).Lerp(ridgeCol, 0.35f),
                    true,
                    f => 0.78f + 0.34f * Mathf.Sin(f * Mathf.Pi) + 0.12f * Mathf.Sin(f * 31f + r));
            }

            // 柱脚风化碎岩。
            for (int rock = 0; rock < 11; rock++)
            {
                float z = Mathf.Lerp(-2.2f, 2.2f, rock / 10f);
                float outX = side * (0.68f + 0.58f * Hash01(seed + rock * 29 + side * 5));
                float radius = 0.30f + 0.24f * Hash01(seed + rock * 47 + 9);
                float height = 0.44f + 0.32f * Hash01(seed + rock * 61 + 3);
                Vector3 c = new(x + outX, height * 0.42f - 0.02f, z * 0.72f + (Hash01(seed + rock * 79) - 0.5f) * 0.24f);
                Color ra = Strata(c.Y + 0.4f, rock, 0.9f, side + 9);
                AddRockBlob(b.Body, c, radius, height, seed + rock * 53 + side * 11, ra.Darkened(0.06f), ra.Lightened(0.12f), 6, 9);
            }

            // 柱顶叠石与风蚀噲口。
            AddBeam(b.Body, new Vector3(x, postHeight + 0.16f, 0f), new Vector3(x, postHeight + 0.50f, 0f), Vector3.Back, 1.68f, 1.48f, ochre.Lerp(sandPale, 0.42f), 0.24f, 0.04f, seed + side * 31);
            AddBeam(b.Body, new Vector3(x, postHeight + 0.48f, 0f), new Vector3(x, postHeight + 0.77f, 0f), Vector3.Back, 1.34f, 1.18f, rust.Lerp(ochre, 0.44f), 0.25f, 0.04f, seed + side * 41);
            AddBeam(b.Metal, new Vector3(x, postHeight + 0.76f, 0f), new Vector3(x, postHeight + 0.91f, 0f), Vector3.Back, 1.15f, 1.04f, bronze.Darkened(0.14f), 0.2f);
            for (int q = 0; q < 4; q++)
            {
                float a = Mathf.Tau * q / 4f + 0.45f;
                Vector3 off = new(Mathf.Cos(a) * 0.44f, 0f, Mathf.Sin(a) * 0.44f);
                AddCone(b.Metal, new Vector3(x, postHeight + 0.89f, 0f) + off * 0.86f, new Vector3(x, postHeight + 1.25f, 0f) + off * 0.88f, 0.12f, 6, bronze);
            }
            AddSphere(b.Status, new Vector3(x, postHeight + 1.12f, 0f), 0.20f, 8, 11, Colors.White);
            AddCone(b.LightB, new Vector3(x, postHeight + 1.19f, 0f), new Vector3(x, postHeight + 1.52f, 0f), 0.125f, 7, Colors.White);

            // 柱身前后嵌铜灯槽与铆钉。
            for (int face = -1; face <= 1; face += 2)
            {
                float z = face * 0.75f;
                float carrierTop = postHeight - 0.58f;
                AddBeam(b.Metal, new Vector3(x, 1.02f, z), new Vector3(x, carrierTop, z), Vector3.Up, 0.19f, 0.095f, bronze.Darkened(0.2f), 0.26f);
                int segs = 8;
                float y0 = 1.22f, y1 = carrierTop - 0.18f;
                float segLen = (y1 - y0) / segs;
                for (int k = 0; k < segs; k++)
                {
                    MeshBatch lb = ((k + index + (side > 0 ? 1 : 0)) & 1) == 0 ? b.LightA : b.LightB;
                    AddBox(lb, x, y0 + (k + 0.5f) * segLen, z + face * 0.065f, 0.095f, segLen - 0.10f, 0.07f, Colors.White);
                }
                // 铜制太阳纹铆钉/浮雕在柱面两侧。
                for (int r = 0; r < 7; r++)
                {
                    float y = 1.32f + r * 1.08f;
                    for (int c = -1; c <= 1; c += 2)
                    {
                        Vector3 bp = new(x + c * 0.45f, y, z + face * 0.01f);
                        AddSphere(b.Body, bp, 0.105f, 5, 8, ochre.Lerp(sandPale, 0.35f));
                        AddBolt(b.Metal, bp + new Vector3(0f, 0f, face * 0.10f), new Vector3(0f, 0f, face), 0.052f, 0.05f, bronze);
                    }
                }
            }
            // 柱外侧竖向日照铜条。
            for (int sideFace = -1; sideFace <= 1; sideFace += 2)
            {
                float zc = sideFace * 0.26f;
                float outerX = x + side * 0.77f;
                AddBeam(b.Metal, new Vector3(outerX, 1.05f, zc), new Vector3(outerX, postHeight - 0.62f, zc), Vector3.Back, 0.11f, 0.22f, bronze.Darkened(0.14f), 0.28f);
                AddBoltRow(b.Metal, new Vector3(outerX + side * 0.065f, 1.35f, zc), new Vector3(outerX + side * 0.065f, postHeight - 0.9f, zc), 9, new Vector3(side, 0f, 0f), 0.045f, 0.048f, bronze);
            }
        }

        // 主双拱肋（前后双平面），风蚀不规则截面与岩层色带。
        for (int face = -1; face <= 1; face += 2)
        {
            float z = face * 0.62f;
            var arch = ArchSpine(halfSpan, springY, rise, z, 40, 0.74f);
            AddOrganicSweep(
                b.Body,
                arch,
                t => 0.70f + 0.055f * Mathf.Sin(t * 13f + seed * 0.1f),
                t => 0.54f + 0.038f * Mathf.Sin(t * 17f + face * 0.9f),
                14,
                (t, s) =>
                {
                    float y = springY + rise * Mathf.Pow(Mathf.Max(0f, Mathf.Sin(t * Mathf.Pi)), 0.74f) + 0.20f * Mathf.Sin(s * 1.7f + t * 9f);
                    return Strata(y, s, 1f, face + 5);
                },
                seed + face * 149,
                0.16f);

            // 拱肋前后面的凸出拱石榫块与铜钉。
            for (int k = 3; k <= 37; k += 4)
            {
                Vector3 c = arch[k];
                float zFace = z + face * 0.60f;
                Color keyCol = Strata(c.Y + 0.2f, k, 0.9f, face + 3).Lightened(0.06f);
                Vector3 p0 = new(c.X, c.Y - 0.53f, zFace);
                Vector3 p1 = new(c.X, c.Y + 0.53f, zFace);
                AddBeam(b.Body, p0, p1, Vector3.Right, 0.68f, 0.25f, keyCol, 0.30f, 0.04f, seed + k * 37 + face);
                AddBolt(b.Metal, new Vector3(c.X, c.Y, zFace + face * 0.14f), new Vector3(0f, 0f, face), 0.075f, 0.06f, bronze);
                AddSphere(b.Body, new Vector3(c.X, c.Y, zFace + face * 0.07f), 0.19f, 5, 8, keyCol.Darkened(0.06f));
            }
            // 拱肋前后面的纵向铜嵌条。
            for (int row = -1; row <= 1; row += 2)
            {
                var trim = new List<Vector3>(31);
                for (int k = 2; k <= 38; k += 3)
                {
                    Vector3 c = arch[k];
                    trim.Add(new Vector3(c.X, c.Y + row * 0.48f, z + face * 0.62f));
                }
                AddTube(b.Metal, trim, 0.055f, 0.05f, 6, bronze.Darkened(0.12f), bronze.Lightened(0.08f), true);
            }
        }

        // 前侧外层风化副拱，构成醒目的双拱轮廓。
        float outerHalf = halfSpan * 0.905f;
        var outerArch = ArchSpine(outerHalf, 8.78f, 1.56f + (isStart ? 0.05f : 0f), -1.14f, 36, 0.68f);
        AddOrganicSweep(
            b.Body,
            outerArch,
            t => 0.43f + 0.04f * Mathf.Sin(t * 15f),
            t => 0.40f + 0.035f * Mathf.Cos(t * 12f + 1.4f),
            12,
            (t, s) =>
            {
                float y = 8.78f + 1.56f * Mathf.Pow(Mathf.Max(0f, Mathf.Sin(t * Mathf.Pi)), 0.68f) + 0.15f * Mathf.Sin(s * 2f + t * 10f);
                return Strata(y + 0.8f, s + 4, 1.12f, 11).Lightened(0.035f);
            },
            seed + 7331,
            0.17f);
        for (int k = 2; k <= 34; k += 4)
        {
            Vector3 c = outerArch[k];
            AddBeam(b.Body, new Vector3(c.X, c.Y - 0.34f, -1.56f), new Vector3(c.X, c.Y + 0.34f, -1.56f), Vector3.Right, 0.46f, 0.18f, ochre.Lerp(sandPale, 0.42f), 0.3f, 0.04f, seed + k * 19);
            AddBolt(b.Metal, new Vector3(c.X, c.Y, -1.66f), Vector3.Back, 0.06f, 0.055f, bronze);
        }

        // 前后主拱之间的整石横梁。
        var mainRef = ArchSpine(halfSpan, springY, rise, 0f, 40, 0.74f);
        for (int k = 3; k <= 37; k += 3)
        {
            Vector3 c = mainRef[k];
            Color tieCol = Strata(c.Y, k, 0.84f, 2);
            AddBeam(b.Body, new Vector3(c.X, c.Y, -0.72f), new Vector3(c.X, c.Y, 0.72f), Vector3.Up, 0.27f, 0.24f, tieCol, 0.3f, 0.045f, seed + k * 31);
            AddBolt(b.Metal, new Vector3(c.X, c.Y, -0.86f), Vector3.Back, 0.065f, 0.065f, bronze.Darkened(0.12f));
            AddBolt(b.Metal, new Vector3(c.X, c.Y, 0.86f), Vector3.Forward, 0.065f, 0.065f, bronze.Darkened(0.12f));
        }

        // 主拱顶上的风蚀石柱群，中央留出状态徽牌。
        int[] spireIdx = { 5, 9, 13, 17, 23, 27, 31, 35 };
        for (int q = 0; q < spireIdx.Length; q++)
        {
            Vector3 c = mainRef[spireIdx[q]];
            float h = 0.55f + 0.55f * Hash01(seed + q * 41);
            var spine = new List<Vector3>(7);
            for (int i = 0; i <= 6; i++)
            {
                float f = i / 6f;
                spine.Add(new Vector3(c.X + Mathf.Sin(f * 3.2f + q) * 0.10f, c.Y + 0.42f + h * f, -0.62f + (Hash01(seed + q * 23) - 0.5f) * 0.3f));
            }
            AddOrganicSweep(
                b.Body,
                spine,
                f => Mathf.Lerp(0.29f, 0.085f, f) * (0.86f + 0.24f * Mathf.Sin(f * 11f + q)),
                f => Mathf.Lerp(0.25f, 0.075f, f) * (0.9f + 0.2f * Mathf.Sin(f * 13f + q)),
                8,
                (f, s) => Strata(c.Y + f * h, s + q, 0.9f, 5),
                seed + q * 131,
                0.17f);
        }

        // 发光岩缝：前副拱外沿、主拱前后沿与后拱灯线。
        var outerGlow = new List<Vector3>();
        for (int k = 1; k < 35; k++) outerGlow.Add(outerArch[k] + new Vector3(0f, 0.04f, -0.42f));
        AddTube(b.LightA, outerGlow, 0.055f, 0.055f, 6, Colors.White, Colors.White, true);
        for (int face = -1; face <= 1; face += 2)
        {
            var glow = new List<Vector3>();
            for (int k = 1; k < 39; k++) glow.Add(mainRef[k] + new Vector3(0f, -0.30f, face * (0.66f + 0.59f)));
            AddTube(face < 0 ? b.LightB : b.LightA, glow, 0.048f, 0.048f, 6, Colors.White, Colors.White, true);
        }
        // 主拱下沿细铜灯带与垂饰。
        for (int k = 4; k <= 36; k += 4)
        {
            Vector3 c = mainRef[k];
            float bottom = c.Y - 0.80f;
            if (bottom < 7.92f) continue;
            AddCone(b.Metal, new Vector3(c.X, bottom, -0.68f), new Vector3(c.X, bottom - 0.28f, -0.68f), 0.085f, 6, bronze);
            AddSphere(k % 8 == 0 ? b.Status : b.LightB, new Vector3(c.X, bottom - 0.27f, -0.68f), 0.085f, 5, 8, Colors.White);
        }

        // 双面石雕标题牌。
        const float signY = 8.90f;
        float signW = Mathf.Min(10.2f, halfSpan * 0.75f);
        const float signH = 1.24f;
        for (int face = -1; face <= 1; face += 2)
        {
            float zc = face * 1.43f;
            float zFace = face * 1.59f;
            // 后层铜框承托。
            AddBeam(b.Metal, new Vector3(-signW * 0.54f, signY, zc), new Vector3(signW * 0.54f, signY, zc), Vector3.Back, signH + 0.36f, 0.22f, bronze.Darkened(0.22f), 0.23f);
            // 前层砂岩牌面。
            AddBeam(b.Body, new Vector3(-signW * 0.5f, signY, zFace - face * 0.06f), new Vector3(signW * 0.5f, signY, zFace - face * 0.06f), Vector3.Back, signH, 0.26f, shadow.Lerp(rustDeep, 0.44f), 0.27f, 0.02f, seed + face * 17);
            // 上下砂岩压条与角石。
            for (int edge = -1; edge <= 1; edge += 2)
            {
                float ey = signY + edge * (signH * 0.5f + 0.095f);
                AddBeam(b.Body, new Vector3(-signW * 0.52f, ey, zFace), new Vector3(signW * 0.52f, ey, zFace), Vector3.Back, 0.24f, 0.38f, ochre.Lerp(sandPale, edge > 0 ? 0.55f : 0.26f), 0.31f, 0.04f, seed + face * 43 + edge);
                for (int corner = -1; corner <= 1; corner += 2)
                {
                    Vector3 cc = new(corner * (signW * 0.5f + 0.06f), ey, zFace + face * 0.02f);
                    AddRockBlob(b.Body, cc, 0.27f, 0.46f, seed + face * 61 + edge * 13 + corner * 7, rust, sandPale, 5, 8);
                    AddBolt(b.Metal, cc + new Vector3(0f, 0f, face * 0.22f), new Vector3(0f, 0f, face), 0.075f, 0.06f, bronze);
                }
                AddBox(edge > 0 ? b.LightA : b.LightB, 0f, ey, zFace + face * 0.205f, signW - 1.05f, 0.055f, 0.045f, Colors.White);
            }
            // 边框铜钉与断裂嵌缝。
            for (int r = 0; r < 8; r++)
            {
                float sx = Mathf.Lerp(-signW * 0.43f, signW * 0.43f, r / 7f);
                AddBolt(b.Metal, new Vector3(sx, signY + signH * 0.42f, zFace + face * 0.005f), new Vector3(0f, 0f, face), 0.04f, 0.045f, bronze.Darkened(0.05f));
                AddBolt(b.Metal, new Vector3(sx, signY - signH * 0.42f, zFace + face * 0.005f), new Vector3(0f, 0f, face), 0.04f, 0.045f, bronze.Darkened(0.05f));
            }
            // 吊挂铜链至拱肋。
            for (int sx = -1; sx <= 1; sx += 2)
            {
                float hx = sx * signW * 0.42f;
                Vector3 plaqueHook = new(hx, signY + signH * 0.5f + 0.18f, zc);
                Vector3 archHook = new(hx, 10.16f + 0.25f * Mathf.Abs(hx) / signW, face * 0.65f);
                var chain = new List<Vector3>(7);
                for (int q = 0; q <= 6; q++)
                {
                    float f = q / 6f;
                    chain.Add(plaqueHook.Lerp(archHook, f) + new Vector3(0f, -Mathf.Sin(f * Mathf.Pi) * 0.10f, face * 0.10f * f));
                }
                AddTube(b.Metal, chain, 0.04f, 0.035f, 6, f => (int)(f * 7f) % 2 == 0 ? bronze : bronze.Darkened(0.24f), true);
                AddSphere(b.Metal, plaqueHook, 0.09f, 5, 8, bronze);
            }
        }

        // 拱顶状态徽牌（前侧安装在副拱上，后侧安装在主拱上）。
        const float badgeY = 10.43f;
        for (int face = -1; face <= 1; face += 2)
        {
            float zc = face < 0 ? -1.55f : 1.35f;
            AddBeam(b.Metal, new Vector3(-2.35f, badgeY, zc), new Vector3(2.35f, badgeY, zc), Vector3.Back, 0.64f, 0.24f, bronze.Darkened(0.24f), 0.28f);
            AddBeam(b.Body, new Vector3(-2.12f, badgeY, zc + face * 0.10f), new Vector3(2.12f, badgeY, zc + face * 0.10f), Vector3.Back, 0.46f, 0.18f, shadow.Lerp(rustDeep, 0.4f), 0.26f);
            for (int sx = -1; sx <= 1; sx += 2)
                AddBolt(b.Metal, new Vector3(sx * 2.16f, badgeY, zc + face * 0.13f), new Vector3(0f, 0f, face), 0.075f, 0.065f, bronze);
        }
        // 主拱顶部的中央状态日轮。
        AddSphere(b.Metal, new Vector3(0f, 11.22f, 0f), 0.38f, 8, 12, bronze.Darkened(0.12f));
        AddSphere(b.Status, new Vector3(0f, 11.22f, 0f), 0.25f, 8, 12, Colors.White);
        for (int ray = 0; ray < 8; ray++)
        {
            float a = Mathf.Tau * ray / 8f;
            Vector3 dir = new(Mathf.Cos(a), 0f, Mathf.Sin(a));
            AddCone(b.Metal, new Vector3(0f, 11.22f, 0f) + dir * 0.40f, new Vector3(0f, 11.22f, 0f) + dir * 0.88f, 0.10f, 5, bronze);
        }

        AddLabels(gate, p, signY, -1.70f, 1.70f, signW, badgeY, -1.78f, 1.58f);
        return 7.94f;
    }

    /* ------------------------------------------------------------------ */
    /* City：钢桁架全息霓虹门                                               */
    /* ------------------------------------------------------------------ */

    private static float BuildCity(
        CheckpointGate gate,
        GateBatches b,
        float halfSpan,
        float postHeight,
        int seed,
        int index,
        bool isStart,
        GatePalette p)
    {
        float lowerChordY = 8.26f;
        float upperChordY = 9.68f;
        Color steel = p.Body;
        Color steelDark = p.BodyDark;
        Color steelLight = p.BodyLight;
        Color metal = p.Metal;
        Color metalDark = p.MetalDark;
        Color black = new("#070b13");

        for (int side = -1; side <= 1; side += 2)
        {
            float x = side * halfSpan;
            // 基座、加劲法兰与外侧斜撑。
            AddBeam(b.Metal, new Vector3(x, -0.30f, 0f), new Vector3(x, 0.38f, 0f), Vector3.Back, 1.56f, 1.52f, steelDark, 0.24f);
            AddBeam(b.Metal, new Vector3(x, 0.38f, 0f), new Vector3(x, 0.78f, 0f), Vector3.Back, 1.28f, 1.28f, metalDark, 0.22f);
            AddBeam(b.Metal, new Vector3(x, 0.78f, 0f), new Vector3(x, 1.02f, 0f), Vector3.Back, 1.44f, 1.40f, metal, 0.2f);
            AddBeam(b.Body, new Vector3(x, 0.98f, 0f), new Vector3(x, postHeight, 0f), Vector3.Back, 1.02f, 1.02f, steel, 0.24f);
            AddBeam(b.Metal, new Vector3(x, postHeight - 0.18f, 0f), new Vector3(x, postHeight + 0.20f, 0f), Vector3.Back, 1.18f, 1.18f, metal, 0.25f);

            // 外侧装甲翼柱（不侵入路肩观众区）。
            float wingX = x + side * 0.78f;
            AddBeam(b.Body, new Vector3(wingX, 1.0f, 0f), new Vector3(wingX, postHeight + 0.46f, 0f), Vector3.Back, 0.34f, 0.78f, steelDark.Lerp(steel, 0.36f), 0.28f);
            AddBeam(b.Metal, new Vector3(wingX, postHeight + 0.30f, 0f), new Vector3(wingX, postHeight + 0.64f, 0f), Vector3.Back, 0.54f, 0.92f, metalDark, 0.25f);
            AddCone(b.Metal, new Vector3(wingX, postHeight + 0.62f, 0f), new Vector3(wingX, postHeight + 1.38f, 0f), 0.17f, 6, metal);
            AddCone(b.Metal, new Vector3(x, postHeight + 0.42f, -0.24f), new Vector3(x, postHeight + 1.02f, -0.24f), 0.12f, 5, metal);
            AddCone(b.Metal, new Vector3(x, postHeight + 0.42f, 0.24f), new Vector3(x, postHeight + 1.02f, 0.24f), 0.12f, 5, metal);

            // 下段重斜撑与上段悬臂斜撑。
            Vector3 buttA0 = new(x + side * 1.08f, 0.24f, 0f);
            Vector3 buttA1 = new(x + side * 0.52f, 3.15f, 0f);
            AddBeam(b.Body, buttA0, buttA1, Vector3.Back, 0.50f, 0.66f, steelDark.Lerp(steel, 0.34f), 0.27f);
            AddBeam(b.Metal, new Vector3(x + side * 1.01f, 0.10f, 0f), new Vector3(x + side * 1.10f, 0.42f, 0f), Vector3.Back, 0.76f, 0.84f, metalDark, 0.25f);
            Vector3 buttB0 = new(x + side * 0.88f, 4.74f, 0f);
            Vector3 buttB1 = new(x + side * 0.51f, 6.55f, 0f);
            AddBeam(b.Metal, buttB0, buttB1, Vector3.Back, 0.32f, 0.54f, metalDark, 0.27f);
            // 斜撑前后的暖色/冷白示廓灯带。
            for (int face = -1; face <= 1; face += 2)
            {
                float zf = face * 0.35f;
                AddBeam(face < 0 ? b.LightA : b.LightB,
                    buttA0 + new Vector3(-side * 0.04f, 0.04f, zf),
                    buttA1 + new Vector3(-side * 0.04f, -0.04f, zf),
                    Vector3.Back, 0.075f, 0.065f, Colors.White, 0.32f);
                AddBeam(face < 0 ? b.LightB : b.LightA,
                    buttB0 + new Vector3(0f, 0.02f, face * 0.29f),
                    buttB1 + new Vector3(0f, -0.02f, face * 0.29f),
                    Vector3.Back, 0.07f, 0.06f, Colors.White, 0.32f);
            }
            // 斜撑端板与螺栓。
            AddBeam(b.Metal, buttA0 + Vector3.Up * 0.08f, buttA0 + Vector3.Up * 0.42f, Vector3.Back, 0.80f, 0.82f, metalDark, 0.26f);
            AddBeam(b.Metal, buttA1 + Vector3.Down * 0.18f, buttA1 + Vector3.Up * 0.22f, Vector3.Back, 0.78f, 0.78f, metal, 0.24f);
            for (int face = -1; face <= 1; face += 2)
            {
                Vector3 normal = new(0f, 0f, face);
                AddBolt(b.Metal, new Vector3(x + side * 0.74f, 3.02f, face * 0.405f), normal, 0.07f, 0.065f, steelLight);
                AddBolt(b.Metal, new Vector3(x + side * 0.43f, 1.28f, face * 0.35f), normal, 0.065f, 0.06f, steelLight);
                AddBolt(b.Metal, new Vector3(x + side * 0.72f, 5.16f, face * 0.30f), normal, 0.06f, 0.058f, steelLight);
                AddBolt(b.Metal, new Vector3(x + side * 0.47f, 6.20f, face * 0.30f), normal, 0.06f, 0.058f, steelLight);
            }

            // 立柱金属箍与装甲肋板。
            for (int k = 0; k < 6; k++)
            {
                float y = 1.62f + k * 1.37f;
                AddBeam(b.Metal, new Vector3(x, y, 0f), new Vector3(x, y + 0.16f, 0f), Vector3.Back, 1.19f, 1.19f, metalDark, 0.21f);
                AddBeam(b.Metal, new Vector3(x + side * 0.55f, y - 0.03f, 0f), new Vector3(x + side * 0.86f, y + 0.01f, 0f), Vector3.Up, 0.35f, 0.56f, metal, 0.25f);
                AddBolt(b.Metal, new Vector3(x + side * 0.86f, y + 0.01f, -0.19f), Vector3.Back, 0.06f, 0.06f, steelLight);
                AddBolt(b.Metal, new Vector3(x + side * 0.86f, y + 0.01f, 0.19f), Vector3.Forward, 0.06f, 0.06f, steelLight);
            }
            // 基座通风百叶。
            for (int face = -1; face <= 1; face += 2)
            {
                for (int slat = 0; slat < 4; slat++)
                    AddBox(b.Metal, x, 0.22f + slat * 0.13f, face * 0.775f, 0.86f, 0.055f, 0.055f, metal);
            }

            // 立柱四面的铆钉列。
            foreach (float zFace in new[] { -0.525f, 0.525f })
            {
                Vector3 normal = zFace < 0f ? Vector3.Back : Vector3.Forward;
                for (int col = -1; col <= 1; col += 2)
                {
                    AddBoltRow(b.Metal,
                        new Vector3(x + col * 0.34f, 1.16f, zFace),
                        new Vector3(x + col * 0.34f, postHeight - 0.22f, zFace),
                        18, normal, 0.047f, 0.052f, steelLight);
                }
            }
            foreach (float zCenter in new[] { -0.28f, 0.28f })
            {
                AddBoltRow(b.Metal,
                    new Vector3(x + side * 0.525f, 1.22f, zCenter),
                    new Vector3(x + side * 0.525f, postHeight - 0.22f, zCenter),
                    15, new Vector3(side, 0f, 0f), 0.045f, 0.05f, steelLight);
            }

            // 立柱正反面灯槽（分段交错）与翼柱刃灯。
            for (int face = -1; face <= 1; face += 2)
            {
                float z = face * 0.555f;
                int segs = 10;
                float y0 = 1.16f, y1 = postHeight - 0.42f;
                float segLen = (y1 - y0) / segs;
                AddBeam(b.Metal, new Vector3(x, y0 - 0.09f, z), new Vector3(x, y1 + 0.09f, z), Vector3.Up, 0.20f, 0.085f, metalDark, 0.26f);
                for (int k = 0; k < segs; k++)
                {
                    MeshBatch lb = ((k + index + (side > 0 ? 1 : 0)) & 1) == 0 ? b.LightA : b.LightB;
                    AddBox(lb, x, y0 + (k + 0.5f) * segLen, z + face * 0.058f, 0.105f, segLen - 0.085f, 0.065f, Colors.White);
                }
                // 翼柱侧面分段灯。
                for (int k = 0; k < 8; k++)
                {
                    float cy = 1.42f + k * 1.03f;
                    MeshBatch lb = ((k + (face > 0 ? 1 : 0)) & 1) == 0 ? b.LightB : b.LightA;
                    AddBox(lb, wingX, cy, face * 0.415f, 0.11f, 0.76f, 0.065f, Colors.White);
                }
                // 状态灯。
                AddSphere(b.Status, new Vector3(wingX, postHeight + 0.86f, face * 0.20f), 0.135f, 7, 10, Colors.White);
                AddSphere(b.Status, new Vector3(x, postHeight + 0.55f, face * 0.36f), 0.105f, 6, 9, Colors.White);
            }
            // 内侧细灯条。
            for (int k = 0; k < 9; k++)
            {
                float cy = 1.48f + k * 0.87f;
                MeshBatch lb = (k & 1) == 0 ? b.LightA : b.LightB;
                AddBox(lb, x - side * 0.545f, cy, 0f, 0.065f, 0.64f, 0.11f, Colors.White);
            }
        }

        // 上部双平面箱形桁架。
        int bays = Mathf.Clamp(Mathf.RoundToInt(halfSpan * 2f / 1.22f), 18, 24);
        float nodeStart = -halfSpan + 0.56f;
        float nodeEnd = halfSpan - 0.56f;
        for (int face = -1; face <= 1; face += 2)
        {
            float z = face * 0.64f;
            // 上下弦与翼缘。
            AddBeam(b.Body, new Vector3(-halfSpan, lowerChordY, z), new Vector3(halfSpan, lowerChordY, z), Vector3.Back, 0.46f, 0.42f, steel, 0.27f);
            AddBeam(b.Metal, new Vector3(-halfSpan, lowerChordY - 0.275f, z), new Vector3(halfSpan, lowerChordY - 0.275f, z), Vector3.Back, 0.13f, 0.62f, metalDark, 0.22f);
            AddBeam(b.Body, new Vector3(-halfSpan, upperChordY, z), new Vector3(halfSpan, upperChordY, z), Vector3.Back, 0.54f, 0.46f, steel.Lightened(0.035f), 0.27f);
            AddBeam(b.Metal, new Vector3(-halfSpan, upperChordY + 0.31f, z), new Vector3(halfSpan, upperChordY + 0.31f, z), Vector3.Back, 0.14f, 0.66f, metal, 0.22f);
            // 两端封头与中央加强套。
            AddBeam(b.Metal, new Vector3(-halfSpan, lowerChordY - 0.15f, z), new Vector3(-halfSpan, upperChordY + 0.15f, z), Vector3.Back, 0.86f, 0.56f, metalDark, 0.25f);
            AddBeam(b.Metal, new Vector3(halfSpan, lowerChordY - 0.15f, z), new Vector3(halfSpan, upperChordY + 0.15f, z), Vector3.Back, 0.86f, 0.56f, metalDark, 0.25f);

            // 沃伦式腹杆与交叉斜撑。
            Vector3[] lower = new Vector3[bays + 1];
            Vector3[] upper = new Vector3[bays + 1];
            for (int k = 0; k <= bays; k++)
            {
                float nx = Mathf.Lerp(nodeStart, nodeEnd, k / (float)bays);
                lower[k] = new Vector3(nx, lowerChordY, z);
                upper[k] = new Vector3(nx, upperChordY, z);
            }
            for (int k = 0; k < bays; k++)
            {
                Vector3 a = (k & 1) == 0 ? lower[k] : upper[k];
                Vector3 c = (k & 1) == 0 ? upper[k + 1] : lower[k + 1];
                AddBeam(b.Metal, a, c, Vector3.Back, 0.16f, 0.22f, k % 3 == 0 ? steelLight : metal, 0.27f);
                if (k > 0 && k < bays - 1 && k % 2 == 1)
                    AddBeam(b.Metal, upper[k], lower[k], Vector3.Back, 0.15f, 0.21f, metalDark, 0.27f);
            }

            // 节点板 + 两枚铆钉。
            for (int k = 0; k <= bays; k++)
            {
                float plateZ = z + face * 0.255f;
                Vector3 lp = lower[k];
                Vector3 up = upper[k];
                AddBeam(b.Metal, lp + Vector3.Down * 0.19f, lp + Vector3.Up * 0.21f, Vector3.Back, 0.56f, 0.095f, metalDark.Lerp(steelLight, 0.24f), 0.24f);
                AddBolt(b.Metal, lp + new Vector3(-0.17f, 0f, face * 0.05f), new Vector3(0f, 0f, face), 0.048f, 0.055f, steelLight);
                AddBolt(b.Metal, lp + new Vector3(0.17f, 0f, face * 0.05f), new Vector3(0f, 0f, face), 0.048f, 0.055f, steelLight);
                AddBeam(b.Metal, up + Vector3.Down * 0.20f, up + Vector3.Up * 0.20f, Vector3.Back, 0.56f, 0.095f, metalDark.Lerp(steelLight, 0.24f), 0.24f);
                AddBolt(b.Metal, up + new Vector3(-0.17f, 0f, face * 0.05f), new Vector3(0f, 0f, face), 0.048f, 0.055f, steelLight);
                AddBolt(b.Metal, up + new Vector3(0.17f, 0f, face * 0.05f), new Vector3(0f, 0f, face), 0.048f, 0.055f, steelLight);
            }

            // 弦杆铆钉列。
            Vector3 normal = new(0f, 0f, face);
            float rz = z + face * 0.23f;
            AddBoltRow(b.Metal, new Vector3(-halfSpan + 0.66f, lowerChordY - 0.02f, rz), new Vector3(halfSpan - 0.66f, lowerChordY - 0.02f, rz), 38, normal, 0.043f, 0.05f, steelLight);
            AddBoltRow(b.Metal, new Vector3(-halfSpan + 0.68f, upperChordY + 0.03f, rz + face * 0.015f), new Vector3(halfSpan - 0.68f, upperChordY + 0.03f, rz + face * 0.015f), 34, normal, 0.043f, 0.05f, steelLight);

            // 上/下弦连续分段灯带。
            int stripSegs = 20;
            float segStart = -halfSpan + 0.82f, segEnd = halfSpan - 0.82f;
            float segStep = (segEnd - segStart) / stripSegs;
            for (int k = 0; k < stripSegs; k++)
            {
                float cx = segStart + (k + 0.5f) * segStep;
                MeshBatch lowerBatch = ((k + index + (face > 0 ? 1 : 0)) & 1) == 0 ? b.LightA : b.LightB;
                MeshBatch upperBatch = ((k + index + (face > 0 ? 0 : 1)) & 1) == 0 ? b.LightB : b.LightA;
                AddBox(lowerBatch, cx, lowerChordY, z + face * 0.245f, segStep - 0.085f, 0.085f, 0.07f, Colors.White);
                AddBox(upperBatch, cx, upperChordY, z + face * 0.265f, segStep - 0.085f, 0.085f, 0.07f, Colors.White);
            }
        }

        // 前后桁架间的横撑与顶部水平斜撑。
        var tieIndices = new List<int>();
        for (int k = 0; k <= bays; k += 3) tieIndices.Add(k);
        if (!tieIndices.Contains(bays)) tieIndices.Add(bays);
        foreach (int k in tieIndices)
        {
            float nx = Mathf.Lerp(nodeStart, nodeEnd, k / (float)bays);
            AddBeam(b.Metal, new Vector3(nx, lowerChordY, -0.72f), new Vector3(nx, lowerChordY, 0.72f), Vector3.Up, 0.24f, 0.23f, metalDark, 0.28f);
            AddBeam(b.Metal, new Vector3(nx, upperChordY, -0.72f), new Vector3(nx, upperChordY, 0.72f), Vector3.Up, 0.25f, 0.24f, metal, 0.28f);
            AddBolt(b.Metal, new Vector3(nx, lowerChordY, -0.86f), Vector3.Back, 0.056f, 0.06f, steelLight);
            AddBolt(b.Metal, new Vector3(nx, upperChordY, -0.88f), Vector3.Back, 0.056f, 0.06f, steelLight);
        }
        for (int k = 0; k < tieIndices.Count - 1; k++)
        {
            float x0 = Mathf.Lerp(nodeStart, nodeEnd, tieIndices[k] / (float)bays);
            float x1 = Mathf.Lerp(nodeStart, nodeEnd, tieIndices[k + 1] / (float)bays);
            if ((k & 1) == 0)
                AddBeam(b.Metal, new Vector3(x0, upperChordY + 0.31f, -0.68f), new Vector3(x1, upperChordY + 0.31f, 0.68f), Vector3.Up, 0.15f, 0.15f, metalDark, 0.28f);
            else
                AddBeam(b.Metal, new Vector3(x0, upperChordY + 0.31f, 0.68f), new Vector3(x1, upperChordY + 0.31f, -0.68f), Vector3.Up, 0.15f, 0.15f, metalDark, 0.28f);
        }

        // 内侧全息门环：两侧竖框 + 顶部横框（净空 7.67m）。
        const float haloXOffset = 1.08f;
        const float haloTopY = 7.79f;
        float haloX = halfSpan - haloXOffset;
        for (int side = -1; side <= 1; side += 2)
        {
            float hx = side * haloX;
            for (int face = -1; face <= 1; face += 2)
            {
                float zc = face * 0.26f;
                AddBeam(b.Metal, new Vector3(hx, 0.72f, zc), new Vector3(hx, haloTopY, zc), Vector3.Back, 0.17f, 0.23f, metalDark, 0.28f);
                AddBeam(b.Metal, new Vector3(hx + side * 0.15f, 0.46f, zc), new Vector3(hx + side * 0.15f, 1.18f, zc), Vector3.Back, 0.44f, 0.40f, metal, 0.25f);
                for (int k = 0; k < 9; k++)
                {
                    float y0 = 1.20f, y1 = haloTopY - 0.22f;
                    float cy = Mathf.Lerp(y0 + 0.18f, y1 - 0.18f, k / 8f);
                    MeshBatch lb = ((k + (face > 0 ? 1 : 0) + (side > 0 ? 1 : 0) + index) & 1) == 0 ? b.LightA : b.LightB;
                    AddBox(lb, hx + side * 0.045f, cy, zc, 0.07f, 0.95f, 0.105f, Colors.White);
                }
                AddSphere(b.Status, new Vector3(hx, 0.72f, zc + face * 0.16f), 0.10f, 6, 8, Colors.White);
            }
            // 竖框与顶梁角部连接件。
            AddBeam(b.Metal, new Vector3(hx, haloTopY - 0.22f, -0.34f), new Vector3(hx, haloTopY - 0.22f, 0.34f), Vector3.Up, 0.31f, 0.36f, steelLight, 0.26f);
            AddBeam(b.Metal, new Vector3(hx, 0.62f, -0.32f), new Vector3(hx, 0.62f, 0.32f), Vector3.Up, 0.38f, 0.44f, steelDark, 0.26f);
        }
        for (int face = -1; face <= 1; face += 2)
        {
            float zc = face * 0.26f;
            AddBeam(b.Metal, new Vector3(-haloX, haloTopY, zc), new Vector3(haloX, haloTopY, zc), Vector3.Back, 0.19f, 0.25f, metalDark, 0.28f);
            int segs = 16;
            float usable = haloX * 2f - 0.70f;
            float step = usable / segs;
            for (int k = 0; k < segs; k++)
            {
                float cx = -usable * 0.5f + (k + 0.5f) * step;
                MeshBatch lb = ((k + (face > 0 ? 1 : 0) + index) & 1) == 0 ? b.LightA : b.LightB;
                AddBox(lb, cx, haloTopY, zc + face * 0.02f, step - 0.085f, 0.09f, 0.105f, Colors.White);
            }
        }
        // 全息环顶部与主桁架悬挂吊杆。
        for (int side = -1; side <= 1; side += 2)
        {
            float hx = side * haloX;
            for (int face = -1; face <= 1; face += 2)
            {
                AddBeam(b.Metal, new Vector3(hx, haloTopY + 0.18f, face * 0.32f), new Vector3(hx * 0.92f, lowerChordY - 0.22f, face * 0.50f), Vector3.Back, 0.10f, 0.14f, metal, 0.28f);
                AddBolt(b.Metal, new Vector3(hx, haloTopY + 0.22f, face * 0.37f), new Vector3(0f, 0f, face), 0.06f, 0.055f, steelLight);
            }
        }

        // 顶部全息鳍片、信息塔与横贯全息梁。
        float crownY = upperChordY + 1.58f;
        float[] finX = { -0.86f, -0.52f, 0.52f, 0.86f };
        for (int q = 0; q < finX.Length; q++)
        {
            float fx = finX[q] * halfSpan;
            float lean = Mathf.Sign(fx) * 0.44f + fx / halfSpan * 0.20f;
            Vector3 baseP = new(fx, upperChordY + 0.30f, 0f);
            Vector3 topP = new(fx + lean, crownY + (q == 1 || q == 2 ? 0.30f : -0.06f), 0f);
            AddBeam(b.Body, baseP, topP, Vector3.Back, 0.28f, 0.40f, steelDark.Lerp(steel, 0.36f), 0.28f);
            AddBeam(b.Metal, baseP + Vector3.Down * 0.14f, baseP + Vector3.Up * 0.20f, Vector3.Back, 0.48f, 0.56f, metalDark, 0.25f);
            AddBeam(b.Metal, topP - Vector3.Up * 0.14f, topP + Vector3.Up * 0.20f, Vector3.Back, 0.36f, 0.46f, metal, 0.28f);
            for (int face = -1; face <= 1; face += 2)
            {
                Vector3 a = baseP + (topP - baseP).Normalized() * 0.24f + new Vector3(0f, 0f, face * 0.215f);
                Vector3 c = topP - (topP - baseP).Normalized() * 0.22f + new Vector3(0f, 0f, face * 0.215f);
                AddBeam(((q + (face > 0 ? 1 : 0)) & 1) == 0 ? b.LightA : b.LightB, a, c, Vector3.Back, 0.085f, 0.065f, Colors.White, 0.32f);
                AddBox(b.Metal, Mathf.Lerp(a.X, c.X, 0.34f), Mathf.Lerp(a.Y, c.Y, 0.34f), face * 0.248f, 0.36f, 0.09f, 0.055f, metalDark);
                AddBox(b.Metal, Mathf.Lerp(a.X, c.X, 0.66f), Mathf.Lerp(a.Y, c.Y, 0.66f), face * 0.248f, 0.36f, 0.09f, 0.055f, metalDark);
            }
            AddSphere(b.Status, topP + Vector3.Up * 0.27f, 0.12f, 6, 9, Colors.White);
        }
        AddBeam(b.Metal, new Vector3(-halfSpan * 0.90f, crownY + 0.10f, 0f), new Vector3(halfSpan * 0.90f, crownY + 0.10f, 0f), Vector3.Back, 0.23f, 0.32f, metalDark, 0.28f);
        AddBeam(b.Metal, new Vector3(-halfSpan * 0.61f, crownY + 0.56f, 0f), new Vector3(halfSpan * 0.61f, crownY + 0.56f, 0f), Vector3.Back, 0.18f, 0.28f, steelDark.Lerp(steel, 0.42f), 0.28f);
        for (int face = -1; face <= 1; face += 2)
        {
            int segs = 18;
            float x0 = -halfSpan * 0.87f, x1 = halfSpan * 0.87f;
            float step = (x1 - x0) / segs;
            for (int k = 0; k < segs; k++)
            {
                float cx = x0 + (k + 0.5f) * step;
                MeshBatch lb = ((k + index + (face > 0 ? 1 : 0)) & 1) == 0 ? b.LightB : b.LightA;
                AddBox(lb, cx, crownY + 0.10f, face * 0.175f, step - 0.085f, 0.075f, 0.065f, Colors.White);
            }
            int segs2 = 12;
            float span2 = halfSpan * 1.18f;
            float step2 = span2 / segs2;
            for (int k = 0; k < segs2; k++)
            {
                float cx = -span2 * 0.5f + (k + 0.5f) * step2;
                MeshBatch lb = ((k + (face > 0 ? 1 : 0)) & 1) == 0 ? b.LightA : b.LightB;
                AddBox(lb, cx, crownY + 0.56f, face * 0.155f, step2 - 0.11f, 0.065f, 0.06f, Colors.White);
            }
        }
        // 中央天线冠与状态核心。
        AddBeam(b.Metal, new Vector3(0f, upperChordY + 0.25f, 0f), new Vector3(0f, crownY + 1.14f, 0f), Vector3.Back, 0.30f, 0.36f, steelLight, 0.28f);
        AddSphere(b.Metal, new Vector3(0f, crownY + 0.98f, 0f), 0.46f, 9, 14, metalDark);
        AddSphere(b.Status, new Vector3(0f, crownY + 0.98f, 0f), 0.30f, 9, 14, Colors.White);
        for (int ray = 0; ray < 6; ray++)
        {
            float a = Mathf.Tau * ray / 6f;
            Vector3 dir = new(Mathf.Cos(a), 0f, Mathf.Sin(a));
            AddCone(b.Metal, new Vector3(0f, crownY + 0.98f, 0f) + dir * 0.44f, new Vector3(0f, crownY + 0.98f, 0f) + dir * 0.94f, 0.095f, 5, metal);
        }
        AddCone(b.Metal, new Vector3(0f, crownY + 1.18f, 0f), new Vector3(0f, crownY + 2.02f, 0f), 0.13f, 6, steelLight);
        AddSphere(b.Status, new Vector3(0f, crownY + 1.82f, 0f), 0.12f, 6, 9, Colors.White);

        // 双面全息主标题屏。
        const float signY = 8.90f;
        float signW = Mathf.Min(10.8f, halfSpan * 0.78f);
        const float signH = 1.36f;
        for (int face = -1; face <= 1; face += 2)
        {
            float zc = face * 0.91f;
            float zFace = face * 1.02f;
            AddBeam(b.Metal, new Vector3(-signW * 0.52f, signY, zc), new Vector3(signW * 0.52f, signY, zc), Vector3.Back, signH + 0.28f, 0.20f, metalDark, 0.24f);
            AddBeam(b.Metal, new Vector3(-signW * 0.5f, signY, zFace - face * 0.04f), new Vector3(signW * 0.5f, signY, zFace - face * 0.04f), Vector3.Back, signH, 0.14f, p.Sign, 0.2f);
            // 全息屏上下沿分段灯带。
            for (int edge = -1; edge <= 1; edge += 2)
            {
                float ey = signY + edge * (signH * 0.5f + 0.105f);
                AddBeam(b.Metal, new Vector3(-signW * 0.52f, ey, zFace), new Vector3(signW * 0.52f, ey, zFace), Vector3.Back, 0.14f, 0.24f, black, 0.24f);
                int segs = 16;
                float usable = signW - 0.70f;
                float step = usable / segs;
                for (int k = 0; k < segs; k++)
                {
                    float cx = -usable * 0.5f + (k + 0.5f) * step;
                    MeshBatch lb = ((k + index + (edge > 0 ? 1 : 0) + (face > 0 ? 1 : 0)) & 1) == 0 ? b.LightA : b.LightB;
                    AddBox(lb, cx, ey, zFace + face * 0.13f, step - 0.085f, 0.07f, 0.055f, Colors.White);
                }
            }
            // 竖向边框、角件与铆钉。
            for (int sx = -1; sx <= 1; sx += 2)
            {
                float fx = sx * (signW * 0.5f + 0.095f);
                AddBeam(b.Metal, new Vector3(fx, signY - signH * 0.5f - 0.16f, zc), new Vector3(fx, signY + signH * 0.5f + 0.16f, zc), Vector3.Back, 0.22f, 0.30f, metal, 0.28f);
                for (int k = 0; k < 4; k++)
                {
                    float cy = signY - signH * 0.33f + k * (signH * 0.66f / 3f);
                    AddBox((k & 1) == 0 ? b.LightA : b.LightB, fx, cy, zFace + face * 0.115f, 0.065f, 0.27f, 0.06f, Colors.White);
                }
                AddBolt(b.Metal, new Vector3(fx, signY + signH * 0.5f + 0.12f, zFace + face * 0.06f), new Vector3(0f, 0f, face), 0.062f, 0.058f, steelLight);
                AddBolt(b.Metal, new Vector3(fx, signY - signH * 0.5f - 0.12f, zFace + face * 0.06f), new Vector3(0f, 0f, face), 0.062f, 0.058f, steelLight);
                // 侧面遥测条。
                float panelX = sx * (signW * 0.5f + 0.62f);
                AddBeam(b.Metal, new Vector3(panelX, signY - 0.43f, zc), new Vector3(panelX, signY + 0.43f, zc), Vector3.Back, 0.92f, 0.14f, metalDark, 0.25f);
                for (int bar = 0; bar < 5; bar++)
                {
                    float bx = panelX + sx * (Hash01(seed + bar * 31 + face + sx) - 0.5f) * 0.25f;
                    float bw = 0.22f + 0.58f * Hash01(seed + bar * 47 + face + sx * 3);
                    MeshBatch lb = ((bar + sx + face + index) & 1) == 0 ? b.LightA : b.LightB;
                    AddBox(lb, bx, signY + 0.34f - bar * 0.17f, zFace + face * 0.01f, bw, 0.065f, 0.055f, Colors.White);
                }
            }
            // 屏幕背后的悬挂臂。
            for (int sx = -1; sx <= 1; sx += 2)
            {
                float hx = sx * signW * 0.38f;
                AddBeam(b.Metal, new Vector3(hx, signY + signH * 0.5f + 0.06f, zc + face * 0.14f), new Vector3(hx, upperChordY - 0.25f, zc + face * 0.34f), Vector3.Up, 0.15f, 0.20f, metalDark, 0.27f);
                AddBolt(b.Metal, new Vector3(hx, signY + signH * 0.5f + 0.20f, zFace + face * 0.10f), new Vector3(0f, 0f, face), 0.062f, 0.058f, steelLight);
            }
            // 屏下细长状态条。
            AddBox(b.Status, 0f, signY - signH * 0.5f - 0.22f, zFace + face * 0.10f, signW - 1.4f, 0.045f, 0.05f, Colors.White);
        }

        AddLabels(gate, p, signY, -1.075f, 1.075f, signW, 10.31f, -0.84f, 0.84f);
        return 7.67f;
    }
}
