using Godot;
using System;
using System.Collections.Generic;

namespace ApexOverflowNative;

/// <summary>大厅背景压暗层：保证 3D 展台通透的同时让标题与信息卡保持清晰。</summary>
public sealed partial class LobbyBackdrop : Control
{
    private Color _accentA = new("#56dff5");
    private Color _accentB = new("#ff54ad");

    public void SetAccent(Color a, Color b)
    {
        _accentA = a;
        _accentB = b;
        QueueRedraw();
    }

    public override void _Draw()
    {
        float w = Size.X;
        float h = Size.Y;
        if (w < 2f || h < 2f) return;

        DrawGradientQuad(
            new Rect2(0f, 0f, w, 132f),
            new Color(0.006f, 0.011f, 0.024f, 0.92f),
            new Color(0.006f, 0.011f, 0.024f, 0f),
            true);
        DrawGradientQuad(
            new Rect2(0f, h - 270f, w, 270f),
            new Color(0.005f, 0.009f, 0.020f, 0f),
            new Color(0.005f, 0.009f, 0.020f, 0.94f),
            true);
        DrawGradientQuad(
            new Rect2(0f, 0f, 440f, h),
            new Color(0.006f, 0.011f, 0.025f, 0.58f),
            new Color(0.006f, 0.011f, 0.025f, 0f),
            false);
        DrawGradientQuad(
            new Rect2(w - 410f, 0f, 410f, h),
            new Color(0.006f, 0.011f, 0.025f, 0f),
            new Color(0.006f, 0.011f, 0.025f, 0.62f),
            false);

        DrawColoredPolygon(
            new[]
            {
                new Vector2(w - 520f, 0f), new Vector2(w, 0f),
                new Vector2(w, 150f), new Vector2(w - 250f, 0f),
            },
            new Color(_accentA.R, _accentA.G, _accentA.B, 0.035f));
        DrawColoredPolygon(
            new[]
            {
                new Vector2(0f, 150f), new Vector2(250f, 0f), new Vector2(0f, 0f),
            },
            new Color(_accentB.R, _accentB.G, _accentB.B, 0.028f));

        DrawLine(new Vector2(36f, 124f), new Vector2(w - 36f, 124f), new Color(1f, 1f, 1f, 0.11f), 1f);
        DrawLine(new Vector2(36f, 124f), new Vector2(112f, 124f), new Color(_accentA.R, _accentA.G, _accentA.B, 0.9f), 2f);
    }

    private void DrawGradientQuad(Rect2 r, Color start, Color end, bool vertical)
    {
        Vector2[] pts;
        Color[] cols;
        if (vertical)
        {
            pts = new[]
            {
                r.Position, new Vector2(r.End.X, r.Position.Y),
                r.End, new Vector2(r.Position.X, r.End.Y),
            };
            cols = new[] { start, start, end, end };
        }
        else
        {
            pts = new[]
            {
                r.Position, new Vector2(r.End.X, r.Position.Y),
                r.End, new Vector2(r.Position.X, r.End.Y),
            };
            cols = new[] { start, end, end, start };
        }
        DrawPolygon(pts, cols);
    }
}

/// <summary>大厅车辆侧影：按车型绘制超跑、拉力房车、越野皮卡与宽体街道跑车。</summary>
public sealed partial class LobbyCarGlyph : Control
{
    private VehicleDef? _vehicle;
    private Color _accent = new("#56dff5");
    private bool _highlight;

    public void SetVehicle(VehicleDef? def, Color accent, bool highlight)
    {
        _vehicle = def;
        _accent = accent;
        _highlight = highlight;
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (_vehicle == null || Size.X < 8f || Size.Y < 8f) return;
        float w = Size.X;
        float h = Size.Y;
        Vector2 P(float x, float y) => new(x * w, y * h);

        DrawSetTransform(new Vector2(w * 0.5f, h * 0.88f), 0f, new Vector2(1f, 0.27f));
        DrawCircle(Vector2.Zero, w * 0.40f, new Color(0f, 0f, 0f, 0.46f));
        if (_highlight) DrawCircle(Vector2.Zero, w * 0.45f, Alpha(_accent, 0.18f));
        DrawSetTransform(Vector2.Zero, 0f, Vector2.One);

        Color bodyColor = _vehicle.Primary.Lightened(_highlight ? 0.08f : 0.02f);
        Color secondary = _vehicle.Secondary;
        Color accent = _vehicle.Accent;
        Color glass = new(0.025f, 0.048f, 0.082f, 0.96f);
        Color rim = new(0.69f, 0.75f, 0.84f);

        Vector2[] body;
        Vector2[] lower;
        Vector2[] cabin;
        Vector2[] headlight;
        Vector2[] taillight;
        Vector2 wheelL;
        Vector2 wheelR;
        float wheelRadius;

        switch (_vehicle.Id)
        {
            case "redwood-r5":
                body = new[]
                {
                    P(0.04f, 0.64f), P(0.07f, 0.50f), P(0.25f, 0.45f), P(0.34f, 0.27f),
                    P(0.64f, 0.26f), P(0.78f, 0.40f), P(0.94f, 0.45f), P(0.97f, 0.58f),
                    P(0.93f, 0.69f), P(0.80f, 0.73f), P(0.17f, 0.73f), P(0.07f, 0.70f),
                };
                lower = new[] { P(0.10f, 0.63f), P(0.90f, 0.62f), P(0.84f, 0.71f), P(0.14f, 0.71f) };
                cabin = new[] { P(0.35f, 0.31f), P(0.61f, 0.30f), P(0.72f, 0.42f), P(0.31f, 0.42f) };
                headlight = new[] { P(0.86f, 0.52f), P(0.94f, 0.53f), P(0.94f, 0.58f), P(0.86f, 0.57f) };
                taillight = new[] { P(0.05f, 0.55f), P(0.11f, 0.55f), P(0.11f, 0.62f), P(0.05f, 0.62f) };
                wheelL = P(0.23f, 0.76f);
                wheelR = P(0.81f, 0.76f);
                wheelRadius = MathF.Min(h * 0.17f, w * 0.075f);
                rim = new Color(0.84f, 0.87f, 0.92f);
                break;
            case "camaro-ls":
                body = new[]
                {
                    P(0.03f, 0.55f), P(0.06f, 0.43f), P(0.29f, 0.38f), P(0.34f, 0.21f),
                    P(0.62f, 0.19f), P(0.72f, 0.38f), P(0.94f, 0.41f), P(0.98f, 0.56f),
                    P(0.96f, 0.68f), P(0.88f, 0.75f), P(0.13f, 0.75f), P(0.05f, 0.68f),
                };
                lower = new[] { P(0.08f, 0.62f), P(0.92f, 0.62f), P(0.88f, 0.73f), P(0.12f, 0.73f) };
                cabin = new[] { P(0.37f, 0.25f), P(0.58f, 0.23f), P(0.66f, 0.38f), P(0.35f, 0.38f) };
                headlight = new[] { P(0.86f, 0.48f), P(0.94f, 0.49f), P(0.95f, 0.55f), P(0.86f, 0.54f) };
                taillight = new[] { P(0.04f, 0.50f), P(0.09f, 0.50f), P(0.09f, 0.60f), P(0.04f, 0.60f) };
                wheelL = P(0.22f, 0.77f);
                wheelR = P(0.82f, 0.77f);
                wheelRadius = MathF.Min(h * 0.195f, w * 0.085f);
                rim = new Color(0.62f, 0.57f, 0.48f);
                break;
            case "neon-rs":
                body = new[]
                {
                    P(0.04f, 0.65f), P(0.08f, 0.55f), P(0.20f, 0.50f), P(0.31f, 0.44f),
                    P(0.44f, 0.29f), P(0.60f, 0.27f), P(0.78f, 0.39f), P(0.91f, 0.47f),
                    P(0.97f, 0.57f), P(0.94f, 0.68f), P(0.82f, 0.72f), P(0.18f, 0.72f),
                    P(0.08f, 0.70f),
                };
                lower = new[] { P(0.10f, 0.64f), P(0.90f, 0.62f), P(0.84f, 0.70f), P(0.14f, 0.70f) };
                cabin = new[] { P(0.43f, 0.34f), P(0.58f, 0.31f), P(0.72f, 0.42f), P(0.38f, 0.43f) };
                headlight = new[] { P(0.87f, 0.51f), P(0.94f, 0.53f), P(0.96f, 0.58f), P(0.87f, 0.56f) };
                taillight = new[] { P(0.05f, 0.56f), P(0.11f, 0.56f), P(0.11f, 0.62f), P(0.05f, 0.62f) };
                wheelL = P(0.25f, 0.76f);
                wheelR = P(0.79f, 0.76f);
                wheelRadius = MathF.Min(h * 0.17f, w * 0.073f);
                break;
            default:
                body = new[]
                {
                    P(0.04f, 0.65f), P(0.09f, 0.56f), P(0.22f, 0.51f), P(0.34f, 0.46f),
                    P(0.45f, 0.31f), P(0.62f, 0.28f), P(0.77f, 0.40f), P(0.90f, 0.46f),
                    P(0.97f, 0.56f), P(0.95f, 0.66f), P(0.86f, 0.72f), P(0.18f, 0.72f),
                    P(0.08f, 0.70f),
                };
                lower = new[] { P(0.10f, 0.64f), P(0.88f, 0.62f), P(0.84f, 0.70f), P(0.13f, 0.70f) };
                cabin = new[] { P(0.44f, 0.35f), P(0.60f, 0.31f), P(0.72f, 0.41f), P(0.39f, 0.43f) };
                headlight = new[] { P(0.86f, 0.51f), P(0.94f, 0.53f), P(0.96f, 0.58f), P(0.86f, 0.56f) };
                taillight = new[] { P(0.04f, 0.57f), P(0.09f, 0.57f), P(0.09f, 0.63f), P(0.05f, 0.62f) };
                wheelL = P(0.25f, 0.76f);
                wheelR = P(0.79f, 0.76f);
                wheelRadius = MathF.Min(h * 0.17f, w * 0.073f);
                break;
        }

        DrawColoredPolygon(body, bodyColor);
        DrawColoredPolygon(lower, Alpha(secondary, 0.58f));
        DrawPolyline(Closed(body), Alpha(Colors.White, _highlight ? 0.34f : 0.18f), 1.1f, true);
        DrawColoredPolygon(cabin, glass);
        DrawPolyline(Closed(cabin), Alpha(Colors.White, 0.18f), 1f, true);
        DrawLine(P(0.54f, 0.31f), P(0.55f, 0.42f), Alpha(bodyColor.Darkened(0.22f), 0.9f), MathF.Max(1f, w * 0.011f), true);
        DrawLine(P(0.46f, 0.32f), P(0.64f, 0.30f), Alpha(Colors.White, 0.28f), 1f, true);

        float stripeWidth = MathF.Max(1.4f, w * 0.017f);
        if (_vehicle.Id == "camaro-ls")
        {
            DrawLine(P(0.08f, 0.45f), P(0.29f, 0.40f), accent, stripeWidth, true);
            DrawLine(P(0.35f, 0.55f), P(0.66f, 0.53f), accent, stripeWidth, true);
            DrawPolyline(new[] { P(0.29f, 0.40f), P(0.31f, 0.25f), P(0.35f, 0.25f) }, Alpha(Colors.White, 0.32f), MathF.Max(1f, w * 0.012f), true);
            DrawLine(P(0.37f, 0.17f), P(0.61f, 0.16f), accent, MathF.Max(1.4f, w * 0.016f), true);
            for (int i = 0; i < 4; i++)
                DrawCircle(P(0.40f + i * 0.06f, 0.165f), MathF.Max(0.8f, w * 0.008f), new Color("#fff1b8"));
            DrawLine(P(0.04f, 0.48f), P(0.94f, 0.45f), Alpha(Colors.White, 0.14f), 1f, true);
        }
        else if (_vehicle.Id == "redwood-r5")
        {
            DrawLine(P(0.10f, 0.61f), P(0.92f, 0.59f), secondary, MathF.Max(1.8f, w * 0.024f), true);
            DrawLine(P(0.13f, 0.565f), P(0.90f, 0.55f), Alpha(accent, 0.72f), MathF.Max(1f, w * 0.010f), true);
            DrawLine(P(0.03f, 0.46f), P(0.18f, 0.45f), Alpha(secondary.Darkened(0.2f), 0.95f), MathF.Max(1.6f, w * 0.022f), true);
            DrawColoredPolygon(new[] { P(0.87f, 0.54f), P(0.95f, 0.55f), P(0.95f, 0.66f), P(0.87f, 0.66f) }, new Color(0.025f, 0.035f, 0.055f, 0.96f));
            DrawLine(P(0.89f, 0.58f), P(0.93f, 0.58f), Alpha(Colors.White, 0.34f), 1f, true);
            DrawLine(P(0.89f, 0.62f), P(0.93f, 0.62f), Alpha(Colors.White, 0.34f), 1f, true);
        }
        else if (_vehicle.Id == "neon-rs")
        {
            DrawLine(P(0.14f, 0.64f), P(0.88f, 0.61f), accent, stripeWidth, true);
            DrawLine(P(0.03f, 0.48f), P(0.17f, 0.44f), accent, MathF.Max(2f, w * 0.026f), true);
            DrawLine(P(0.08f, 0.49f), P(0.10f, 0.57f), Alpha(accent.Darkened(0.35f), 0.9f), 1.2f, true);
        }
        else
        {
            DrawLine(P(0.14f, 0.64f), P(0.87f, 0.61f), accent, stripeWidth, true);
            DrawLine(P(0.06f, 0.60f), P(0.18f, 0.59f), Alpha(Colors.White, 0.18f), 1f, true);
        }

        DrawColoredPolygon(headlight, new Color("#fff3c4"));
        DrawColoredPolygon(taillight, new Color("#ff4444"));

        if (_vehicle.Id != "camaro-ls")
        {
            DrawLine(P(0.55f, 0.60f), P(0.67f, 0.58f), Alpha(Colors.Black, 0.56f), MathF.Max(1f, w * 0.012f), true);
            DrawLine(P(0.35f, 0.61f), P(0.46f, 0.60f), Alpha(Colors.Black, 0.42f), 1f, true);
        }

        DrawWheel(wheelL, wheelRadius, rim, accent);
        DrawWheel(wheelR, wheelRadius, rim, accent);
    }

    private void DrawWheel(Vector2 c, float r, Color rim, Color caliper)
    {
        DrawCircle(c, r * 1.28f, new Color(0.012f, 0.018f, 0.030f, 0.98f));
        DrawCircle(c, r, new Color(0.035f, 0.045f, 0.060f, 1f));
        DrawCircle(c, r * 0.68f, new Color(0.085f, 0.11f, 0.15f, 1f));
        DrawCircle(c, r * 0.56f, rim);
        DrawCircle(c, r * 0.18f, new Color(0.04f, 0.055f, 0.08f, 1f));
        for (int i = 0; i < 5; i++)
        {
            float a = i * Mathf.Tau / 5f + 0.31f;
            Vector2 d = new(MathF.Cos(a), MathF.Sin(a));
            DrawLine(c, c + d * r * 0.50f, rim.Lightened(0.24f), MathF.Max(1f, r * 0.11f), true);
        }
        DrawCircle(c + new Vector2(r * 0.34f, -r * 0.20f), r * 0.20f, caliper);
    }

    private static Vector2[] Closed(Vector2[] pts)
    {
        var copy = new Vector2[pts.Length + 1];
        Array.Copy(pts, copy, pts.Length);
        copy[^1] = pts[0];
        return copy;
    }

    private static Color Alpha(Color c, float a) => new(c.R, c.G, c.B, a);
}

/// <summary>
/// 车库五维属性：细线轨道 + 中性白→极光青渐变填充，末端右对齐等宽数值。
/// 旧版橙/粉主题色条已彻底移除，橙色仅保留给难度点与警示。
/// </summary>
public sealed partial class LobbyStatBars : Control
{
    private VehicleDef? _vehicle;

    public void SetVehicle(VehicleDef? def, Color accentA, Color accentB)
    {
        _vehicle = def;
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (_vehicle == null || Size.X < 120f || Size.Y < 40f) return;
        string[] names = { "速度", "加速", "操控", "越野", "漂移" };
        string[] caps = { "SPEED", "ACCEL", "HANDLING", "OFFROAD", "DRIFT" };
        float[] values = { _vehicle.SpeedRating, _vehicle.AccelRating, _vehicle.HandlingRating, _vehicle.OffroadRating, _vehicle.DriftRating };
        float rowH = Size.Y / names.Length;
        float barX = 102f;
        float valueW = 34f;
        float barW = MathF.Max(60f, Size.X - barX - valueW - 10f);
        Color track = LobbyPalette.A(LobbyPalette.Text, 0.11f);
        Color white = new(0.918f, 0.949f, 1.0f, 0.92f);
        Color cyan = LobbyPalette.Cyan;
        for (int i = 0; i < names.Length; i++)
        {
            float cy = i * rowH + rowH * 0.5f;
            LobbyDraw.TextCenteredV(this, LobbyFonts.CjkRegular, names[i], 0f, cy, 12, LobbyPalette.A(LobbyPalette.Muted, 0.96f));
            float labelW = LobbyDraw.Measure(LobbyFonts.CjkRegular, names[i], 12);
            LobbyDraw.TextCenteredV(this, LobbyFonts.Caps, caps[i], labelW + 6f, cy + 0.4f, 10, LobbyPalette.A(LobbyPalette.MutedDim, 0.86f));

            float y = cy - 2f;
            var rail = new Rect2(barX, y, barW, 4f);
            DrawRect(rail, track);
            // 极细的刻度端点，暗示 0–5 满值而非额外描边。
            DrawRect(new Rect2(barX + barW - 0.5f, y - 1.5f, 1f, 7f), LobbyPalette.A(LobbyPalette.Text, 0.18f));

            float v = Mathf.Clamp(values[i], 0f, 5f);
            float frac = v / 5f;
            if (frac > 0.001f)
            {
                float x1 = barX + barW * frac;
                var pts = new[]
                {
                    new Vector2(barX, y), new Vector2(x1, y),
                    new Vector2(x1, y + 4f), new Vector2(barX, y + 4f),
                };
                Color right = white.Lerp(cyan, Mathf.Clamp(frac * 1.05f, 0.35f, 1f));
                DrawPolygon(pts, new[] { white, right, right, white });
                DrawCircle(new Vector2(x1, y + 2f), 3.1f, LobbyPalette.Bg);
                DrawCircle(new Vector2(x1, y + 2f), 2.1f, right);
            }
            LobbyDraw.TextCenteredV(this, LobbyFonts.Numeric, $"{v:0.0}", Size.X - valueW, cy, 13, LobbyPalette.Text,
                valueW, HorizontalAlignment.Right);
        }
    }
}

/// <summary>大厅赛道预览：缓存真实路线轮廓，在大卡片里绘制检查点与俯视车辆标记。</summary>
public sealed partial class LobbyRoutePreview : Control
{
    private sealed class RouteShape
    {
        public bool Closed;
        public Vector2[] Points = Array.Empty<Vector2>();
    }

    private static readonly Dictionary<string, RouteShape> ShapeCache = new();
    private Vector2[] _points = Array.Empty<Vector2>();
    private bool _closed;
    private bool _compact;
    private bool _dense;
    private Color _accentA = new("#56dff5");
    private Color _accentB = new("#ff54ad");

    public void SetRoute(TrackDef def, Color accentA, Color accentB, bool compact)
    {
        _accentA = accentA;
        _accentB = accentB;
        _compact = compact;
        if (!ShapeCache.TryGetValue(def.Id, out var shape))
        {
            var route = new TrackRoute(def);
            int target = def.IsEndless ? (compact ? 72 : 180) : (compact ? 108 : 210);
            int stride = Math.Max(1, route.Samples.Length / target);
            var pts = new List<Vector2>();
            for (int i = 0; i < route.Samples.Length; i += stride)
                pts.Add(new Vector2(route.Samples[i].Pos.X, route.Samples[i].Pos.Z));
            if (route.Closed && pts.Count > 0) pts.Add(pts[0]);
            else if (!route.Closed && route.Samples.Length > 0)
            {
                var tail = new Vector2(route.Samples[^1].Pos.X, route.Samples[^1].Pos.Z);
                if (pts.Count == 0 || pts[^1].DistanceTo(tail) > 0.5f) pts.Add(tail);
            }
            shape = new RouteShape { Closed = route.Closed, Points = pts.ToArray() };
            ShapeCache[def.Id] = shape;
        }
        _points = shape.Points;
        _closed = shape.Closed;
        _dense = def.IsEndless || _points.Length > 120;
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (_points.Length < 2 || Size.X < 10f || Size.Y < 10f) return;

        float padX = _compact ? 3f : 10f;
        float padY = _compact ? 3f : 8f;
        var box = new Rect2(padX, padY, Size.X - padX * 2f, Size.Y - padY * 2f);

        float minX = float.MaxValue, maxX = float.MinValue;
        float minZ = float.MaxValue, maxZ = float.MinValue;
        foreach (Vector2 p in _points)
        {
            minX = MathF.Min(minX, p.X);
            maxX = MathF.Max(maxX, p.X);
            minZ = MathF.Min(minZ, p.Y);
            maxZ = MathF.Max(maxZ, p.Y);
        }
        float rangeX = MathF.Max(1f, maxX - minX);
        float rangeZ = MathF.Max(1f, maxZ - minZ);
        float scale = MathF.Min(box.Size.X / rangeX, box.Size.Y / rangeZ) * (_compact ? 0.94f : 0.88f);
        Vector2 center = new(minX + rangeX * 0.5f, minZ + rangeZ * 0.5f);
        Vector2 origin = box.Position + box.Size * 0.5f;
        Vector2 Map(Vector2 p) => origin + new Vector2((p.X - center.X) * scale, (p.Y - center.Y) * scale);

        if (!_compact)
        {
            for (int i = 1; i < 5; i++)
            {
                float gx = box.Position.X + box.Size.X * i / 5f;
                DrawLine(new Vector2(gx, box.Position.Y), new Vector2(gx, box.End.Y), new Color(0.65f, 0.80f, 1f, 0.05f), 1f);
            }
            for (int i = 1; i < 4; i++)
            {
                float gy = box.Position.Y + box.Size.Y * i / 4f;
                DrawLine(new Vector2(box.Position.X, gy), new Vector2(box.End.X, gy), new Color(0.65f, 0.80f, 1f, 0.05f), 1f);
            }
            DrawRect(box, new Color(1f, 1f, 1f, 0.055f), false, 1f);
        }

        var mapped = new Vector2[_points.Length];
        for (int i = 0; i < _points.Length; i++) mapped[i] = Map(_points[i]);

        if (_compact)
        {
            float glow = _dense ? 4.8f : 7.5f;
            float baseW = _dense ? 2.9f : 4.4f;
            float coreW = _dense ? 1.25f : 1.7f;
            DrawPolyline(mapped, Alpha(_accentA, _dense ? 0.09f : 0.14f), glow, true);
            DrawPolyline(mapped, new Color(0.015f, 0.03f, 0.06f, 0.97f), baseW, true);
            DrawPolyline(mapped, Alpha(_accentA, 0.90f), coreW, true);
            DrawCircle(mapped[0], 2.4f, _accentB.Lightened(0.18f));
            return;
        }

        DrawPolyline(mapped, Alpha(_accentA, 0.11f), 17f, true);
        DrawPolyline(mapped, new Color(0f, 0f, 0f, 0.60f), 9.5f, true);
        DrawPolyline(mapped, new Color(0.035f, 0.065f, 0.115f, 1f), 6.2f, true);
        DrawPolyline(mapped, new Color(0.69f, 0.82f, 0.97f, 0.72f), 2.8f, true);
        DrawPolyline(mapped, Alpha(_accentA, 0.90f), 1.25f, true);

        int span = mapped.Length - 1;
        for (int k = 1; k <= 6; k++)
        {
            int idx = Mathf.Clamp(Mathf.RoundToInt(span * k / 7f), 0, span);
            Vector2 cp = mapped[idx];
            DrawCircle(cp, 4.1f, new Color(0.018f, 0.032f, 0.06f, 0.98f));
            DrawArc(cp, 4.1f, 0f, MathF.Tau, 18, Alpha(_accentA, 0.92f), 1.4f, true);
        }

        Vector2 start = mapped[0];
        DrawCircle(start, 6.2f, new Color(0.015f, 0.028f, 0.05f, 0.98f));
        DrawCircle(start, 4.3f, new Color(0.96f, 0.94f, 0.84f, 0.98f));
        DrawCircle(start, 2.2f, _accentB);

        int carIdx = _closed ? Math.Max(1, mapped.Length / 6) : Math.Max(1, mapped.Length / 8);
        carIdx = Math.Min(carIdx, mapped.Length - 2);
        Vector2 car = mapped[carIdx];
        Vector2 dir = (mapped[carIdx + 1] - mapped[carIdx - 1]);
        dir = dir.LengthSquared() > 1e-5f ? dir.Normalized() : Vector2.Right;
        Vector2 side = new(-dir.Y, dir.X);
        DrawCircle(car, 13f, Alpha(_accentA, 0.12f));
        DrawCircle(car, 9f, Alpha(_accentA, 0.24f));
        var carBody = new[]
        {
            car + dir * 9.5f, car + dir * 6f + side * 3.8f, car - dir * 3f + side * 4.1f,
            car - dir * 7.2f + side * 3.0f, car - dir * 7.2f - side * 3.0f,
            car - dir * 3f - side * 4.1f, car + dir * 6f - side * 3.8f,
        };
        DrawColoredPolygon(carBody, _accentB.Lerp(Colors.White, 0.22f));
        DrawLine(car + dir * 3.1f + side * 2.6f, car + dir * 3.1f - side * 2.6f, new Color(0.03f, 0.055f, 0.095f, 0.94f), 3.2f, true);
        DrawCircle(car + dir * 7.0f + side * 1.8f, 1.15f, new Color("#fff0b8"));
        DrawCircle(car + dir * 7.0f - side * 1.8f, 1.15f, new Color("#fff0b8"));
    }

    private static Color Alpha(Color c, float a) => new(c.R, c.G, c.B, a);
}
