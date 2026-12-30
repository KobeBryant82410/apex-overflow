using Godot;
using System;
using System.Collections.Generic;

namespace ApexOverflowNative;

public sealed class RouteSample
{
    public Vector3 Pos;
    public Vector3 Tan;
    public Vector3 Right;
    public float Curvature;
    public float S;
    public TrackTheme Theme;
    public int ZoneIndex;
}

public struct RouteProjection
{
    public float S;
    public int Index;
    public float Lateral;
    public Vector3 Point;
    public Vector3 Tangent;
    public Vector3 Right;
    public float RoadY;
    public bool Offroad;
    public TrackTheme Theme;
    public int ZoneIndex;
}

/// <summary>
/// 程序化长程路线：闭合环线（经典四图）或开放长距离随机四象路线（无尽）。
/// 路线按 2m 弧长采样，提供路面高度、切线、法线、曲率与快速最近点投影。
/// </summary>
public sealed class TrackRoute
{
    public TrackDef Def { get; }
    public bool Closed { get; }
    public float Length { get; private set; }
    public float Ds { get; private set; }
    public float ControlScale { get; private set; } = 1f;
    public RouteSample[] Samples { get; private set; } = Array.Empty<RouteSample>();
    public float HalfWidth => Def.HalfWidth;
    public float HalfWidthAt(float s) => Def.Id == "hongkong" ? HongKongCircuit.HalfWidth(s) : HalfWidth;
    public TrackTheme[] ZoneThemes { get; }
    public float BlockLength { get; private set; }
    public int ZoneCount => ZoneThemes.Length;
    private sealed class ElevationKey
    {
        public float S;
        public float Y;
    }
    private readonly List<ElevationKey> _elevationKeys = new();
    private float[] _keyT = Array.Empty<float>();
    private float[] _keyY = Array.Empty<float>();

    public TrackRoute(TrackDef def)
    {
        Def = def;
        Closed = def.Mode != "endless" && def.Layout != "redwood";
        if (def.IsEndless)
        {
            // 无尽地平线由 GameData 统一编排四象九章的地形序列；路线几何、地形、中远景
            // 与门架都以这一份 ZoneThemes 为唯一真源，不能在别处再假定全图都是城市。
            TrackTheme[] sequence = GameData.EndlessZoneSequence(def.Seed);
            ZoneThemes = new TrackTheme[Mathf.Max(1, Mathf.Min(RaceRules.EndlessChapterCount, sequence.Length))];
            for (int i = 0; i < ZoneThemes.Length; i++)
                ZoneThemes[i] = sequence[i] == TrackTheme.Endless ? TrackTheme.Alpine : sequence[i];
        }
        else
        {
            ZoneThemes = new[] { def.Theme };
        }
        Build();
    }

    private void Build()
    {
        var def = Def;
        List<Vector2> ctrl;
        bool closed = Closed;
        if (def.Id == "hongkong")
        {
            ctrl = HongKongCircuit.BuildPath();
        }
        else if (def.CityRouteNumber > 0)
        {
            ctrl = CityWorkshop.Read(def.Layout, def.CityRouteNumber);
        }
        else if (def.Layout == "zurich") ctrl = GenevaCircuit.BuildPath(ZurichCircuit.Root);
        else if (def.Layout == "geneva")
        {
            ctrl = GenevaCircuit.BuildPath();
        }
        else if (def.Layout == "workshop")
        {
            ctrl = WorkshopRoute.BuildControlPoints(def.Seed, def.Theme, def.LengthMeters, def.HalfWidth);
        }
        else if (def.Layout == "city")
        {
            ctrl = BuildCityCircuit();
        }
        else if (def.Layout == "city-vision")
        {
            ctrl = BuildCityVisionCircuit();
        }
        else if (def.Layout == "endless")
        {
            ctrl = BuildEndlessHorizon(def.Seed);
        }
        else if (def.Layout == "dune")
        {
            ctrl = BuildHarmonic(1400, theta =>
            {
                float r = 0.68f + 0.19f * Mathf.Cos(4f * theta + 0.30f) + 0.075f * Mathf.Cos(9f * theta + 0.85f)
                          + 0.045f * Mathf.Cos(17f * theta + 1.90f) + 0.038f * Mathf.Cos(23f * theta + 2.40f)
                          + 0.020f * Mathf.Cos(29f * theta + 0.40f) + 0.010f * Mathf.Cos(41f * theta + 1.10f);
                return new Vector2(r * Mathf.Cos(theta) * 1.08f, r * Mathf.Sin(theta) * 0.92f);
            });
        }
        else if (def.Layout == "redwood")
        {
            ctrl = BuildRedwoodPointToPoint();
        }
        else // alpine
        {
            ctrl = BuildHarmonic(1400, theta =>
            {
                float r = 0.69f + 0.160f * Mathf.Cos(2f * theta + 0.35f) + 0.090f * Mathf.Cos(3f * theta + 1.20f)
                          + 0.060f * Mathf.Cos(5f * theta + 2.10f) + 0.042f * Mathf.Cos(8f * theta + 0.70f)
                          + 0.036f * Mathf.Cos(13f * theta + 1.90f) + 0.042f * Mathf.Cos(19f * theta + 0.55f)
                          + 0.024f * Mathf.Cos(29f * theta + 2.35f) + 0.012f * Mathf.Cos(41f * theta + 1.05f)
                          + 0.006f * Mathf.Sin(57f * theta + 0.40f);
                return new Vector2(r * Mathf.Cos(theta) * 1.12f, r * Mathf.Sin(theta) * 0.90f + 0.06f * Mathf.Sin(3f * theta));
            });
        }

        // 先按目标里程整体缩放 XZ，再等弧长重采样。
        float rawLen = PolylineLength(ctrl, closed);
        PrepareElevationProfile(rawLen);
        float scale = !def.IsWorld && rawLen > 1e-3f ? def.LengthMeters / rawLen : 1f;
        ControlScale = scale;
        for (int i = 0; i < ctrl.Count; i++) ctrl[i] *= scale;
        rawLen = PolylineLength(ctrl, closed);

        int segs = Math.Max(16, Mathf.RoundToInt(rawLen / 2f));
        var resampled = new List<Vector2>(segs + 1);
        if (closed)
        {
            Ds = rawLen / segs;
            Length = rawLen;
            var cum = BuildCumulative(ctrl, true);
            int j = 0;
            for (int n = 0; n < segs; n++)
            {
                float s = n * Ds;
                while (j < cum.Count - 2 && cum[j + 1] < s) j++;
                float segLen = Mathf.Max(1e-6f, cum[j + 1] - cum[j]);
                float f = Mathf.Clamp((s - cum[j]) / segLen, 0f, 1f);
                Vector2 a = ctrl[j];
                Vector2 b = ctrl[(j + 1) % ctrl.Count];
                resampled.Add(a.Lerp(b, f));
            }
        }
        else
        {
            Ds = rawLen / segs;
            Length = rawLen;
            var cum = BuildCumulative(ctrl, false);
            int j = 0;
            for (int n = 0; n <= segs; n++)
            {
                float s = n * Ds;
                while (j < cum.Count - 2 && cum[j + 1] < s) j++;
                float segLen = Mathf.Max(1e-6f, cum[j + 1] - cum[j]);
                float f = Mathf.Clamp((s - cum[j]) / segLen, 0f, 1f);
                resampled.Add(ctrl[j].Lerp(ctrl[j + 1], f));
            }
        }

        BuildSamples(resampled);
    }

    private void BuildSamples(IReadOnlyList<Vector2> resampled, Vector3[]? surveyed = null)
    {
        bool closed = Closed;
        int count = resampled.Count;
        BlockLength = Length / ZoneThemes.Length;
        var samples = new RouteSample[count];
        for (int i = 0; i < count; i++)
        {
            float s = i * Ds;
            float t = s / Length;
            Vector2 p = resampled[i];
            Vector2 prev = resampled[closed ? (i - 1 + count) % count : Math.Max(0, i - 1)];
            Vector2 next = resampled[closed ? (i + 1) % count : Math.Min(count - 1, i + 1)];
            Vector2 d = next - prev;
            if (d.LengthSquared() < 1e-10f) d = new Vector2(1f, 0f);
            d = d.Normalized();
            int zIdx = Mathf.Clamp((int)(s / BlockLength), 0, ZoneThemes.Length - 1);
            samples[i] = new RouteSample
            {
                Pos = surveyed?[i] ?? new Vector3(p.X, ElevationAt(t, s), p.Y),
                Tan = new Vector3(d.X, 0f, d.Y),
                Right = new Vector3(d.Y, 0f, -d.X),
                S = s,
                Theme = ZoneThemes[zIdx],
                ZoneIndex = zIdx,
            };
        }
        for (int i = 0; i < count; i++)
        {
            Vector3 t0 = samples[i].Tan;
            Vector3 t1 = samples[closed ? (i + 1) % count : Math.Min(count - 1, i + 1)].Tan;
            float cross = t0.X * t1.Z - t0.Z * t1.X;
            float dot = Mathf.Clamp(t0.X * t1.X + t0.Z * t1.Z, -1f, 1f);
            samples[i].Curvature = Mathf.Atan2(cross, dot) / Ds;
        }
        Samples = samples;
    }

    private float ZoneAmpFactor(TrackTheme theme) => theme switch
    {
        TrackTheme.Alpine => 1.15f,
        TrackTheme.Redwood => 0.9f,
        TrackTheme.Dune => 1.0f,
        TrackTheme.City => 0.14f,
        _ => 1f,
    };

    private float ElevationAt(float t, float s)
    {
        if (Def.Id == "hongkong") return HongKongCircuit.DeckHeight(s);
        if (Def.Layout == "workshop")
            return WorkshopRoute.ElevationAt(Def.Seed, Def.ElevationAmp, t, Def.Theme);
        if (_keyT.Length > 0)
        {
            float y = EvaluateElevationKeys(t);
            // 轻微纵向起伏只用于避免长直道过于机械；振幅和坡度都不影响车辆通过性。
            if (Def.Layout == "city")
                y += 0.16f * Mathf.Sin(Tau * t * 8f + 0.35f);
            else if (Def.Layout == "endless")
                y += 0.45f * Mathf.Sin(Tau * t * 47f + 0.70f);
            return y;
        }
        float seedPhase = (Def.Seed % 97) * 0.071f;
        float waves = 0.55f * Mathf.Sin(Tau * t * 3f + seedPhase)
                      + 0.28f * Mathf.Sin(Tau * t * 7f + seedPhase * 1.7f)
                      + 0.14f * Mathf.Sin(Tau * t * 13f + seedPhase * 2.3f)
                      + 0.03f * Mathf.Sin(Tau * t * 31f + seedPhase * 0.9f);
        float amp = Def.ElevationAmp;
        if (Def.IsEndless)
        {
            // 街区交界处用 350m 平滑过渡振幅，避免路面高度在主题切换处跳变。
            float zf = (s / BlockLength) % 1f;
            int zi = Mathf.Clamp((int)(s / BlockLength), 0, ZoneThemes.Length - 1);
            int zn = Mathf.Min(zi + 1, ZoneThemes.Length - 1);
            float cur = ZoneAmpFactor(ZoneThemes[zi]);
            float nxt = ZoneAmpFactor(ZoneThemes[zn]);
            float blendStart = 0.90f;
            float k = zf > blendStart ? Mathf.SmoothStep(0f, 1f, (zf - blendStart) / (1f - blendStart)) : 0f;
            amp *= Mathf.Lerp(cur, nxt, k);
        }
        else
        {
            amp *= ZoneAmpFactor(Def.Theme);
        }
        // 全域地面平面固定在 y=-7.5m。此前直接以 5m 为基准叠加 ±34m 高差，会让长下坡路段
        // 沉到地面平面以下，视觉上出现「一层地面盖住跑道」。这里按最大起伏整体抬升基准，
        // 保持弯道高差与坡度不变，同时保证全线最低点 ≥ -6m（始终高于地面平面 1.5m）。
        float envelopeAmp = Def.ElevationAmp * (Def.IsEndless ? 1.15f : ZoneAmpFactor(Def.Theme));
        float clearanceLift = Mathf.Max(0f, envelopeAmp - 11f);
        return 5f + clearanceLift + amp * waves;
    }

    private const float Tau = MathF.PI * 2f;

    private static List<Vector2> BuildHarmonic(int count, Func<float, Vector2> shape)
    {
        var pts = new List<Vector2>(count);
        for (int i = 0; i < count; i++)
        {
            float theta = Tau * i / count;
            pts.Add(shape(theta));
        }
        return pts;
    }

    /// <summary>
    /// 以直线与圆弧拼接真实道路中线；圆弧保持切线连续，最终再按 2m 弧长统一采样。
    /// 直线/圆弧每约 6m 记录一个控制点，既保留几何精度，也让重采样开销保持线性。
    /// </summary>
    private sealed class RouteSketch
    {
        public readonly List<Vector2> Points = new();
        public readonly List<ElevationKey> Keys = new();
        public Vector2 Pos;
        public float Heading;
        public float Raw;

        public RouteSketch(Vector2 start, float headingDegrees)
        {
            Pos = start;
            Heading = headingDegrees * MathF.PI / 180f;
            Points.Add(start);
        }

        public void Line(float length)
        {
            if (length <= 1e-4f) return;
            Vector2 start = Pos;
            Vector2 direction = new(MathF.Cos(Heading), MathF.Sin(Heading));
            int steps = Math.Max(1, Mathf.CeilToInt(length / 6f));
            for (int i = 1; i <= steps; i++)
                AddPoint(start + direction * (length * i / steps));
        }

        public void Turn(float radius, float degrees)
        {
            if (MathF.Abs(degrees) <= 1e-4f) return;
            float angle = degrees * MathF.PI / 180f;
            Vector2 right = new(-MathF.Sin(Heading), MathF.Cos(Heading));
            Vector2 center = Pos + right * (radius * (angle > 0f ? 1f : -1f));
            Vector2 offset = Pos - center;
            int steps = Math.Max(4, Mathf.CeilToInt(MathF.Abs(angle) * radius / 6f));
            for (int i = 1; i <= steps; i++)
            {
                float theta = angle * i / steps;
                float cos = MathF.Cos(theta);
                float sin = MathF.Sin(theta);
                Vector2 p = center + new Vector2(
                    offset.X * cos - offset.Y * sin,
                    offset.X * sin + offset.Y * cos);
                AddPoint(p);
            }
            Heading += angle;
        }

        public void Key(float y)
        {
            Keys.Add(new ElevationKey { S = Raw, Y = y });
        }

        public void InsertKey(float s, float y)
        {
            for (int i = 0; i < Keys.Count; i++)
            {
                if (MathF.Abs(Keys[i].S - s) < 0.05f)
                {
                    Keys[i].Y = y;
                    return;
                }
                if (Keys[i].S > s)
                {
                    Keys.Insert(i, new ElevationKey { S = s, Y = y });
                    return;
                }
            }
            Keys.Add(new ElevationKey { S = s, Y = y });
        }

        private void AddPoint(Vector2 p)
        {
            Raw += Pos.DistanceTo(p);
            Pos = p;
            Points.Add(p);
        }
    }

    private static void SketchSwitchback(RouteSketch sk, float entry, float back, float exit, float radius, float direction)
    {
        sk.Line(entry);
        sk.Turn(radius, 180f * direction);
        sk.Line(back);
        sk.Turn(radius, -180f * direction);
        sk.Line(exit);
    }

    private static void SketchRidgeS(RouteSketch sk, float entry, float leg1, float leg2, float exit,
        float radius, float angle, float direction)
    {
        sk.Line(entry);
        sk.Turn(radius, angle * direction);
        sk.Line(leg1);
        sk.Turn(radius, -2f * angle * direction);
        sk.Line(leg2);
        sk.Turn(radius, angle * direction);
        sk.Line(exit);
    }

    private static void SketchCloverPetal(RouteSketch sk, float entry, float back, float exit,
        float loopRadius, float pinchRadius, float returnRadius, float direction)
    {
        sk.Line(entry);
        sk.Turn(loopRadius, 270f * direction);
        sk.Turn(pinchRadius, -90f * direction);
        sk.Line(back);
        sk.Turn(returnRadius, 180f * direction);
        sk.Line(exit);
    }

    private static void SketchStairBox(RouteSketch sk, float entry, float leg1, float bridge, float leg2,
        float exit, float radius, float direction)
    {
        sk.Line(entry);
        sk.Turn(radius, 90f * direction);
        sk.Line(leg1);
        sk.Turn(radius, -90f * direction);
        sk.Line(bridge);
        sk.Turn(radius, -90f * direction);
        sk.Line(leg2);
        sk.Turn(radius, 90f * direction);
        sk.Line(exit);
    }

    private static void Recenter(List<Vector2> pts)
    {
        if (pts.Count == 0) return;
        float minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;
        for (int i = 0; i < pts.Count; i++)
        {
            minX = MathF.Min(minX, pts[i].X);
            maxX = MathF.Max(maxX, pts[i].X);
            minZ = MathF.Min(minZ, pts[i].Y);
            maxZ = MathF.Max(maxZ, pts[i].Y);
        }
        Vector2 center = new((minX + maxX) * 0.5f, (minZ + maxZ) * 0.5f);
        for (int i = 0; i < pts.Count; i++) pts[i] -= center;
    }

    /// <summary>
    /// 霓虹都会：南侧中央大道发车，经东岸金融带爬升到东北斜向霓虹天桥，沿北侧高架进入
    /// 市中心峡谷回环（下沉再折返），随后接西区高架、江岸长坡与南侧主直道闭合。
    /// 所有近距平行路段保持 24m 以上净距；高架与地面层通过约 1–3% 的纵坡连续衔接。
    /// </summary>
    private List<Vector2> BuildCityCircuit()
    {
        const float startX = -1800f;
        const float startZ = 1300f;
        var sk = new RouteSketch(new Vector2(startX, startZ), 0f);

        sk.Key(4.60f);
        sk.Line(1550f); sk.Key(4.35f);
        sk.Line(1550f); sk.Key(4.70f);
        sk.Turn(240f, -90f); sk.Key(5.10f);
        sk.Line(850f); sk.Key(13.60f);
        sk.Turn(420f, -55f); sk.Key(17.20f);
        sk.Line(1100f); sk.Key(22.40f);
        sk.Turn(430f, -35f); sk.Key(22.20f);
        sk.Line(500f); sk.Key(21.00f);
        sk.Turn(120f, -90f); sk.Key(20.20f);
        sk.Line(700f); sk.Key(7.20f);
        sk.Line(880f); sk.Key(6.20f);
        sk.Turn(160f, 180f); sk.Key(6.40f);
        sk.Line(600f); sk.Key(15.20f);
        sk.Line(850f); sk.Key(16.40f);
        sk.Turn(160f, -90f); sk.Key(15.70f);

        // 用闭合方程反推西侧两条直线的长度，确保终点精确回到发车点与 +X 切线。
        float x12 = sk.Pos.X;
        float z12 = sk.Pos.Y;
        float westExit = x12 - 220f + 300f - startX;
        float outerSouth = startZ - 300f - (z12 + 220f);

        sk.Line(westExit); sk.Key(12.20f);
        sk.Turn(220f, -90f); sk.Key(11.50f);
        sk.Line(800f); sk.Key(7.40f);
        sk.Line(outerSouth - 800f); sk.Key(4.90f);
        sk.Turn(300f, -90f); sk.Key(4.60f);

        Recenter(sk.Points);
        _elevationKeys.AddRange(sk.Keys);
        return sk.Points;
    }

    /// <summary>
    /// 云湾都会线路：按手绘城市线网提炼出一条无平面交叉的闭环赛道。
    /// 保留原图外轮廓、西北老城折角、北部山脊高点、东侧大回环、中央回廊、
    /// 斜向林荫大道与西南连续折返；在顶部、山脊、大道与南侧加入连续 S 弯，
    /// 其余线网保留为街区支路与城市肌理。最小曲率半径约 42m，最小自间距约 132m。
    /// </summary>
    private List<Vector2> BuildCityVisionCircuit()
    {
        var control = new[]
        {
            new Vector2(255f, 300f), new Vector2(310f, 292f), new Vector2(350f, 286f), new Vector2(395f, 306f),
            new Vector2(445f, 312f), new Vector2(500f, 298f), new Vector2(560f, 294f), new Vector2(600f, 300f),
            new Vector2(635f, 307f), new Vector2(662f, 333f), new Vector2(680f, 360f), new Vector2(704f, 386f),
            new Vector2(744f, 389f), new Vector2(782f, 368f), new Vector2(818f, 392f), new Vector2(856f, 378f),
            new Vector2(900f, 352f), new Vector2(948f, 372f), new Vector2(986f, 390f), new Vector2(1028f, 366f),
            new Vector2(1054f, 330f), new Vector2(1080f, 322f), new Vector2(1102f, 314f), new Vector2(1116f, 296f),
            new Vector2(1128f, 270f), new Vector2(1137f, 245f), new Vector2(1160f, 212f), new Vector2(1195f, 200f),
            new Vector2(1235f, 212f), new Vector2(1285f, 248f), new Vector2(1320f, 222f), new Vector2(1365f, 235f),
            new Vector2(1405f, 272f), new Vector2(1450f, 297f), new Vector2(1500f, 284f), new Vector2(1540f, 320f),
            new Vector2(1570f, 348f), new Vector2(1620f, 352f), new Vector2(1660f, 390f), new Vector2(1700f, 382f),
            new Vector2(1740f, 430f), new Vector2(1780f, 450f), new Vector2(1820f, 480f), new Vector2(1850f, 525f),
            new Vector2(1860f, 580f), new Vector2(1856f, 640f), new Vector2(1835f, 695f), new Vector2(1800f, 735f),
            new Vector2(1755f, 756f), new Vector2(1690f, 762f), new Vector2(1600f, 763f), new Vector2(1530f, 765f),
            new Vector2(1490f, 755f), new Vector2(1455f, 720f), new Vector2(1435f, 670f), new Vector2(1420f, 632f),
            new Vector2(1380f, 608f), new Vector2(1320f, 606f), new Vector2(1260f, 598f), new Vector2(1230f, 565f),
            new Vector2(1195f, 560f), new Vector2(1170f, 535f), new Vector2(1165f, 500f), new Vector2(1190f, 460f),
            new Vector2(1240f, 450f), new Vector2(1250f, 410f), new Vector2(1215f, 375f), new Vector2(1170f, 360f),
            new Vector2(1125f, 355f), new Vector2(1067f, 382f), new Vector2(1032f, 468f), new Vector2(944f, 495f),
            new Vector2(909f, 581f), new Vector2(822f, 610f), new Vector2(784f, 693f), new Vector2(698f, 723f),
            new Vector2(661f, 806f), new Vector2(595f, 848f), new Vector2(565f, 870f), new Vector2(520f, 880f),
            new Vector2(480f, 872f), new Vector2(430f, 900f), new Vector2(385f, 878f), new Vector2(335f, 902f),
            new Vector2(285f, 880f), new Vector2(235f, 890f), new Vector2(198f, 876f), new Vector2(185f, 846f),
            new Vector2(192f, 806f), new Vector2(212f, 748f), new Vector2(230f, 693f), new Vector2(255f, 657f),
            new Vector2(285f, 636f), new Vector2(318f, 628f), new Vector2(352f, 613f), new Vector2(395f, 634f),
            new Vector2(445f, 615f), new Vector2(490f, 636f), new Vector2(520f, 630f), new Vector2(552f, 612f),
            new Vector2(570f, 580f), new Vector2(560f, 548f), new Vector2(530f, 522f), new Vector2(495f, 505f),
            new Vector2(430f, 500f), new Vector2(340f, 500f), new Vector2(295f, 490f), new Vector2(262f, 462f),
            new Vector2(238f, 422f), new Vector2(218f, 389f), new Vector2(207f, 357f), new Vector2(207f, 332f),
            new Vector2(220f, 310f),
        };

        const int stepsPerSpan = 8;
        var pts = new List<Vector2>(control.Length * stepsPerSpan + 1);
        for (int i = 0; i < control.Length; i++)
        {
            Vector2 p0 = control[(i - 1 + control.Length) % control.Length];
            Vector2 p1 = control[i];
            Vector2 p2 = control[(i + 1) % control.Length];
            Vector2 p3 = control[(i + 2) % control.Length];
            for (int step = 0; step < stepsPerSpan; step++)
            {
                float t = step / (float)stepsPerSpan;
                float t2 = t * t;
                float t3 = t2 * t;
                pts.Add(0.5f * ((2f * p1) + (-p0 + p2) * t
                    + (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2
                    + (-p0 + 3f * p1 - 3f * p2 + p3) * t3));
            }
        }

        // 都会核心保持贴地街道标高：云脊商务带仅做 0.27m 的缓坡起伏，
        // 保证建筑首层、人行道、树池与车道始终对齐，不出现悬空或长挡墙。
        float total = PolylineLength(pts, true);
        var keys = new (float T, float Y)[]
        {
            (0.00f, 0.25f), (0.10f, 0.28f), (0.165f, 0.36f), (0.20f, 0.48f), (0.235f, 0.52f),
            (0.285f, 0.45f), (0.34f, 0.40f), (0.395f, 0.36f), (0.435f, 0.38f), (0.485f, 0.46f),
            (0.535f, 0.44f), (0.575f, 0.38f), (0.625f, 0.34f), (0.72f, 0.29f), (0.785f, 0.25f),
            (0.86f, 0.27f), (0.93f, 0.31f), (0.97f, 0.28f), (1.00f, 0.25f),
        };
        var cumulative = BuildCumulative(pts, true);
        int cursor = 0;
        foreach (var (t, y) in keys)
        {
            float target = total * t;
            while (cursor + 1 < cumulative.Count - 1 && cumulative[cursor + 1] < target) cursor++;
            _elevationKeys.Add(new ElevationKey { S = target, Y = y });
        }
        // 将手绘图坐标原点平移到路线包围盒中心，MapToWorld 使用同一中心后
        // 城市街区、湖泊、地标与玩家驾驶的赛道坐标完全对齐。
        var mapCenter = new Vector2(1022.6f, 545.6f);
        for (int i = 0; i < pts.Count; i++) pts[i] -= mapCenter;
        return pts;
    }

    /// <summary>
    /// 赤杉拉力：开放式点对点大 S 赛段。三排林区长廊各含三段 55° 反向急弯，
    /// 排间由双 90° 发卡折返衔接，末段再向高地甩出一记高速回旋；起终点相距约 7km，
    /// 不回环、无自交，26km 纵贯整片红杉林区。
    /// </summary>
    private List<Vector2> BuildRedwoodPointToPoint()
    {
        var sk = new RouteSketch(new Vector2(-2200f, -1400f), 0f);

        void SMeander(float sign)
        {
            const float radius = 95f;
            const float angle = 55f;
            const float leg = 620f;
            sk.Turn(radius, angle * sign);
            sk.Line(leg);
            sk.Turn(radius, -2f * angle * sign);
            sk.Line(leg);
            sk.Turn(radius, angle * sign);
        }

        void Row(float sign)
        {
            sk.Line(450f);
            SMeander(sign);
            sk.Line(450f);
            SMeander(sign);
            sk.Line(450f);
            SMeander(sign);
            sk.Line(450f);
        }

        Row(1f);
        sk.Turn(100f, 90f);
        sk.Line(420f);
        sk.Turn(100f, 90f);
        Row(-1f);
        sk.Turn(100f, -90f);
        sk.Line(420f);
        sk.Turn(100f, -90f);
        Row(1f);
        sk.Turn(100f, 90f);
        sk.Line(800f);
        sk.Turn(100f, -90f);
        sk.Line(900f);

        Recenter(sk.Points);
        return sk.Points;
    }

    /// <summary>
    /// 四象九章：九个约 4.7km 的连续地形分区沿一条舒展的弧线向前展开。每章按 ZoneThemes
    /// 使用雪峰、红木、赤漠或云湾的不同平面母题（滨水回环、大道 S 弯、阶梯滨廊、双回头等），
    /// 保持连续坡度且避免相邻章节自交。
    /// </summary>
    private List<Vector2> BuildEndlessHorizon(int seed)
    {
        int zoneCount = ZoneThemes.Length;
        const float zoneTarget = 3000f;
        const float turnRadius = 300f;
        const float startHeading = -90f;
        const float endHeading = 90f;
        float headingStep = zoneCount > 1 ? (endHeading - startHeading) / (zoneCount - 1) : 0f;
        float arcLen = headingStep * MathF.PI / 180f * turnRadius;

        var rng = new Random(unchecked(seed * 397 ^ 0x51ED270B));
        float phase = (float)rng.NextDouble() * Tau;
        float[] baseHeight = new float[zoneCount + 1];
        for (int i = 0; i <= zoneCount; i++)
        {
            baseHeight[i] = 15.5f + 2.1f * MathF.Sin((i + 0.5f) * 0.91f + phase)
                            + 0.65f * MathF.Sin(i * 0.47f + phase * 0.7f);
        }

        var sk = new RouteSketch(Vector2.Zero, startHeading);
        int[] occurrences = new int[4];
        float corridorZ = 0f;
        for (int i = 0; i < zoneCount; i++)
        {
            sk.Key(baseHeight[i]);
            TrackTheme theme = ZoneThemes[i];
            int occ = occurrences[(int)theme]++;
            string kind;
            if (i == 0)
                kind = "loop";
            else if (theme == TrackTheme.Dune)
                kind = occ is 0 or 2 ? "sweep" : (occ == 4 ? "stair" : "switch");
            else if (theme == TrackTheme.Redwood)
                kind = "switch";
            else if (theme == TrackTheme.Alpine)
                kind = occ is 1 or 2 ? "sweep" : "switch";
            else
                kind = "stair";
            float baseDirection = corridorZ > 110f ? -1f : (corridorZ < -110f ? 1f : ((i & 1) == 0 ? 1f : -1f));
            float direction = baseDirection;
            float blockStart = sk.Raw;
            float localDz = 0f;

            if (kind == "switch")
            {
                float entry, back, exit, radius;
                if (theme == TrackTheme.Alpine)
                {
                    radius = 170f + rng.Next(-4, 4);
                    entry = 610f; back = 430f; exit = 610f;
                }
                else if (theme == TrackTheme.Dune)
                {
                    radius = 165f + rng.Next(-2, 2);
                    entry = 590f; back = 420f; exit = 590f;
                }
                else
                {
                    int tier = Math.Min(occ, 3);
                    radius = 150f + tier * 8f + rng.Next(-3, 3);
                    entry = 520f + tier * 25f;
                    back = 360f + tier * 15f;
                    exit = 530f + tier * 30f;
                }
                SketchSwitchback(sk, entry, back, exit, radius, direction);
                localDz = 4f * radius * direction;
            }
            else if (kind == "loop")
            {
                float entry = 170f + rng.Next(-8, 9);
                float back = 380f + rng.Next(-8, 9);
                float exit = 1500f + rng.Next(-8, 9);
                float loopRadius, pinchRadius, returnRadius;
                if (theme == TrackTheme.Redwood)
                {
                    loopRadius = 98f + rng.Next(-2, 3);
                    pinchRadius = 48f + rng.Next(-2, 3);
                    returnRadius = 92f + rng.Next(-2, 3);
                }
                else if (theme == TrackTheme.City)
                {
                    loopRadius = 90f + rng.Next(-2, 3);
                    pinchRadius = 46f + rng.Next(-2, 3);
                    returnRadius = 86f + rng.Next(-2, 3);
                }
                else if (theme == TrackTheme.Alpine)
                {
                    loopRadius = 96f + rng.Next(-2, 3);
                    pinchRadius = 50f + rng.Next(-2, 3);
                    returnRadius = 91f + rng.Next(-2, 3);
                }
                else
                {
                    loopRadius = 95f + rng.Next(-2, 3);
                    pinchRadius = 50f + rng.Next(-2, 3);
                    returnRadius = 90f + rng.Next(-2, 3);
                }
                SketchCloverPetal(sk, entry, back, exit, loopRadius, pinchRadius, returnRadius, direction);
                localDz = (loopRadius - pinchRadius - 2f * returnRadius) * direction;
            }
            else if (kind == "sweep")
            {
                float entry, leg1, leg2, exit, radius, angle;
                if (theme == TrackTheme.Alpine)
                {
                    entry = 125f; leg1 = 760f; leg2 = 750f; exit = 245f; radius = 145f; angle = 88f;
                }
                else if (occ == 0)
                {
                    entry = 170f; leg1 = 730f; leg2 = 740f; exit = 230f; radius = 155f; angle = 87f;
                }
                else
                {
                    entry = 135f; leg1 = 760f; leg2 = 750f; exit = 225f; radius = 160f; angle = 88f;
                }
                leg1 += rng.Next(-12, 13);
                leg2 += rng.Next(-12, 13);
                exit += rng.Next(-8, 9);
                SketchRidgeS(sk, entry, leg1, leg2, exit, radius, angle, direction);
            }
            else
            {
                float entry, leg1, bridge, leg2, exit, radius;
                if (theme == TrackTheme.City && occ == 0)
                {
                    entry = 85f; leg1 = 920f; bridge = 150f; leg2 = 760f; exit = 95f; radius = 130f;
                }
                else if (theme == TrackTheme.City)
                {
                    entry = 75f; leg1 = 930f; bridge = 230f; leg2 = 760f; exit = 90f; radius = 120f;
                }
                else
                {
                    entry = 70f; leg1 = 1000f; bridge = 180f; leg2 = 800f; exit = 75f; radius = 120f;
                }
                leg1 += rng.Next(-12, 13);
                leg2 += rng.Next(-12, 13);
                bridge += rng.Next(-8, 9);
                SketchStairBox(sk, entry, leg1, bridge, leg2, exit, radius, direction);
                localDz = (leg1 - leg2) * direction;
            }

            float moduleSpan = sk.Raw - blockStart;
            float bump = theme switch
            {
                TrackTheme.Alpine => 12f,
                TrackTheme.Dune => 8f,
                TrackTheme.Redwood => 6f,
                TrackTheme.City => 3f,
                _ => 3.0f,
            };
            sk.InsertKey(blockStart + moduleSpan * 0.5f,
                0.5f * (baseHeight[i] + baseHeight[i + 1]) + bump);
            corridorZ += localDz;

            float pad = zoneTarget - moduleSpan - (i < zoneCount - 1 ? arcLen : 0f);
            if (pad > 0f) sk.Line(pad);
            if (i < zoneCount - 1) sk.Turn(turnRadius, headingStep);
        }
        sk.Key(baseHeight[zoneCount]);

        Recenter(sk.Points);
        _elevationKeys.AddRange(sk.Keys);
        return sk.Points;
    }

    private void PrepareElevationProfile(float rawLen)
    {
        if (_elevationKeys.Count == 0 || rawLen <= 1e-3f) return;
        var normalized = new List<ElevationKey>(_elevationKeys.Count);
        for (int i = 0; i < _elevationKeys.Count; i++)
        {
            ElevationKey k = _elevationKeys[i];
            if (normalized.Count > 0 && k.S <= normalized[^1].S + 0.05f) continue;
            normalized.Add(new ElevationKey { S = Mathf.Clamp(k.S / rawLen, 0f, 1f), Y = k.Y });
        }
        if (normalized.Count == 0) return;
        if (normalized[0].S > 0.00001f) normalized.Insert(0, new ElevationKey { S = 0f, Y = normalized[0].Y });
        _keyT = new float[normalized.Count];
        _keyY = new float[normalized.Count];
        for (int i = 0; i < normalized.Count; i++)
        {
            _keyT[i] = normalized[i].S;
            _keyY[i] = normalized[i].Y;
        }
    }

    private float EvaluateElevationKeys(float t)
    {
        if (_keyT.Length == 1 || t <= _keyT[0]) return _keyY[0];
        int last = _keyT.Length - 1;
        if (t >= _keyT[last]) return _keyY[last];
        int lo = 0, hi = last;
        while (lo + 1 < hi)
        {
            int mid = (lo + hi) >> 1;
            if (_keyT[mid] <= t) lo = mid;
            else hi = mid;
        }
        float span = MathF.Max(1e-6f, _keyT[hi] - _keyT[lo]);
        float u = Mathf.Clamp((t - _keyT[lo]) / span, 0f, 1f);
        u = u * u * (3f - 2f * u);
        return Mathf.Lerp(_keyY[lo], _keyY[hi], u);
    }

    /// <summary>
    /// 都会/无尽专用的多排蛇形干道：长直道叠加行内 S 弯扰动 + 两端回头弯。
    /// 无尽模式下不闭合（开放的长距离单程），经典都会模式首尾相接。
    /// </summary>
    private static List<Vector2> BuildSerpentine(int rows, float rowSpan, float xHalf, float waveAmp, float waveCycles, bool closedLoop, int seed)
    {
        var rng = new Random(seed);
        float zMin = -rowSpan * 0.5f;
        float dz = rowSpan / (rows - 1);
        float radius = dz * 0.5f;
        var pts = new List<Vector2>(rows * 90);
        const int rowSamples = 64;
        const int arcSamples = 20;
        float phaseBase = (float)(rng.NextDouble() * 6.28);
        for (int r = 0; r < rows; r++)
        {
            bool leftToRight = r % 2 == 0;
            float z = zMin + r * dz;
            for (int i = 0; i <= rowSamples; i++)
            {
                float p = i / (float)rowSamples;
                float x = leftToRight ? Mathf.Lerp(-xHalf, xHalf, p) : Mathf.Lerp(xHalf, -xHalf, p);
                // 以世界 X 方向相位统一弯折整片山路：相邻行同向摆动，既能形成连续 S 弯/发卡，
                // 又不会因为各行反向摆动而互相挤压、重叠。
                float u = Mathf.Clamp((x + xHalf) / (2f * xHalf), 0f, 1f);
                float edgeFade = Mathf.Sin(u * Mathf.Pi);
                edgeFade = Mathf.Pow(Mathf.Max(0f, edgeFade), 0.55f);
                float wave = Mathf.Sin(u * Tau * waveCycles + phaseBase + r * 0.55f) * waveAmp * edgeFade
                             + Mathf.Sin(u * Tau * (waveCycles * 2.15f) + phaseBase * 0.5f + r * 0.90f) * waveAmp * 0.30f * edgeFade;
                if (i == rowSamples && r < rows - 1) continue; // 交给回头弯生成
                pts.Add(new Vector2(x, z + wave));
            }
            if (r >= rows - 1) continue;
            bool atRight = leftToRight;
            float midZ = z + dz * 0.5f;
            for (int a = 1; a < arcSamples; a++)
            {
                float alpha = -Mathf.Pi * 0.5f + Mathf.Pi * (a / (float)arcSamples);
                float cx = atRight ? xHalf + radius * Mathf.Cos(alpha) : -xHalf - radius * Mathf.Cos(alpha);
                float cz = midZ + radius * Mathf.Sin(alpha);
                pts.Add(new Vector2(cx, cz));
            }
        }
        // 闭合：最后一行末端绕到地图外侧，再回到第一行起点 (-xHalf, zMin)（切线 +x）。
        if (closedLoop)
        {
            float lastZ = zMin + (rows - 1) * dz;
            bool lastLeftToRight = (rows - 1) % 2 == 0;
            float rc = dz * 1.3f;
            int closeArc = 28;
            void AddArc(Vector2 center, float r, float a0, float a1)
            {
                for (int a = 1; a <= closeArc; a++)
                {
                    float ang = Mathf.Lerp(a0, a1, a / (float)closeArc);
                    pts.Add(new Vector2(center.X + r * Mathf.Cos(ang), center.Y + r * Mathf.Sin(ang)));
                }
            }
            void AddLine(Vector2 from, Vector2 to, int seg = 12)
            {
                for (int i = 1; i <= seg; i++) pts.Add(from.Lerp(to, i / (float)seg));
            }
            if (lastLeftToRight)
            {
                // 终点 (xHalf, lastZ) 朝 +x：右上方半圆 → 顶部外侧横穿 → 左侧下行 → 左下方半圆接回起点。
                float zTop = lastZ + 2f * rc;
                AddArc(new Vector2(xHalf, lastZ + rc), rc, -Mathf.Pi * 0.5f, Mathf.Pi * 0.5f);
                AddLine(new Vector2(xHalf, zTop), new Vector2(-xHalf - rc, zTop));
                AddArc(new Vector2(-xHalf - rc, zTop - rc), rc, Mathf.Pi * 0.5f, Mathf.Pi);
                AddLine(new Vector2(-xHalf - 2f * rc, zTop - rc), new Vector2(-xHalf - 2f * rc, zMin + rc));
                AddArc(new Vector2(-xHalf - rc, zMin + rc), rc, Mathf.Pi, Mathf.Pi * 1.5f);
                AddLine(new Vector2(-xHalf - rc, zMin), new Vector2(-xHalf, zMin));
            }
            else
            {
                // 终点 (-xHalf, lastZ) 朝 -x：左侧下行 → 左下方四分之一圆直接接回起点。
                AddArc(new Vector2(-xHalf, lastZ - rc), rc, Mathf.Pi * 0.5f, Mathf.Pi);
                AddLine(new Vector2(-xHalf - rc, lastZ - rc), new Vector2(-xHalf - rc, zMin + rc));
                AddArc(new Vector2(-xHalf, zMin + rc), rc, Mathf.Pi, Mathf.Pi * 1.5f);
            }
        }
        return pts;
    }

    private static float PolylineLength(IReadOnlyList<Vector2> pts, bool closed)
    {
        float len = 0f;
        for (int i = 0; i < pts.Count - 1; i++) len += pts[i].DistanceTo(pts[i + 1]);
        if (closed && pts.Count > 1) len += pts[^1].DistanceTo(pts[0]);
        return len;
    }

    private static List<float> BuildCumulative(IReadOnlyList<Vector2> pts, bool closed)
    {
        var cum = new List<float>(pts.Count + 1) { 0f };
        float acc = 0f;
        for (int i = 0; i < pts.Count - 1; i++)
        {
            acc += pts[i].DistanceTo(pts[i + 1]);
            cum.Add(acc);
        }
        if (closed && pts.Count > 1)
        {
            acc += pts[^1].DistanceTo(pts[0]);
            cum.Add(acc);
        }
        return cum;
    }

    public float WrapS(float s)
    {
        if (!Closed) return Mathf.Clamp(s, 0f, Length);
        s %= Length;
        if (s < 0f) s += Length;
        return s;
    }

    public Vector3 SamplePosition(float s)
    {
        s = WrapS(s);
        float f = s / Ds;
        int n = Samples.Length;
        int i0 = Mathf.Clamp((int)Mathf.Floor(f), 0, n - 1);
        int i1 = Closed ? (i0 + 1) % n : Mathf.Min(n - 1, i0 + 1);
        float a = Mathf.Clamp(f - i0, 0f, 1f);
        return Samples[i0].Pos.Lerp(Samples[i1].Pos, a);
    }

    public Vector3 SampleTangent(float s)
    {
        s = WrapS(s);
        int n = Samples.Length;
        int i = Mathf.Clamp((int)Mathf.Round(s / Ds), 0, n - 1);
        return Samples[i].Tan;
    }

    public TrackTheme ThemeAt(float s)
    {
        if (!Def.IsEndless) return Def.Theme;
        s = Mathf.Clamp(s, 0f, Length - 0.001f);
        int idx = Mathf.Clamp((int)(s / BlockLength), 0, ZoneThemes.Length - 1);
        return ZoneThemes[idx];
    }

    public int ZoneAt(float s)
    {
        if (!Def.IsEndless) return 0;
        s = Mathf.Clamp(s, 0f, Length - 0.001f);
        return Mathf.Clamp((int)(s / BlockLength), 0, ZoneThemes.Length - 1);
    }

    /// <summary>最近路线采样点投影；hint 为上一帧索引时只搜索局部窗口，O(1) 开销。</summary>
    public RouteProjection Project(Vector3 worldPos, int hint = -1, int window = 56)
    {
        int n = Samples.Length;
        int best = 0;
        float bestD = float.MaxValue;
        if (hint < 0)
        {
            for (int i = 0; i < n; i++)
            {
                float dx = Samples[i].Pos.X - worldPos.X;
                float dz = Samples[i].Pos.Z - worldPos.Z;
                float d = dx * dx + dz * dz;
                if (d < bestD) { bestD = d; best = i; }
            }
        }
        else
        {
            for (int k = -window; k <= window; k++)
            {
                int i = hint + k;
                if (Closed) i = ((i % n) + n) % n;
                else if (i < 0 || i >= n) continue;
                float dx = Samples[i].Pos.X - worldPos.X;
                float dz = Samples[i].Pos.Z - worldPos.Z;
                float d = dx * dx + dz * dz;
                if (d < bestD) { bestD = d; best = i; }
            }
        }
        var smp = Samples[best];
        Vector3 delta = worldPos - smp.Pos;
        float lateral = delta.X * smp.Right.X + delta.Z * smp.Right.Z;
        float along = delta.X * smp.Tan.X + delta.Z * smp.Tan.Z;
        float s = smp.S + Mathf.Clamp(along, -Ds * 0.5f, Ds * 0.5f);
        if (Closed)
        {
            s = WrapS(s);
            // 起跑线处沿切线投影的微小负误差会绕回 100%，这里贴回起跑点。
            if (best == 0 && s > Length - Ds * 1.5f) s = 0f;
        }
        else s = Mathf.Clamp(s, 0f, Length);
        Vector3 point = Def.Id == "hongkong" ? SamplePosition(s) : smp.Pos;
        return new RouteProjection
        {
            S = s,
            Index = best,
            Lateral = lateral,
            Point = point,
            Tangent = smp.Tan,
            Right = smp.Right,
            RoadY = point.Y,
            Offroad = Mathf.Abs(lateral) > HalfWidthAt(s) + 0.4f,
            Theme = smp.Theme,
            ZoneIndex = smp.ZoneIndex,
        };
    }

    /// <summary>从 s 处向前看一段弧长内最大的绝对曲率，供自动驾驶/弯道预警使用。</summary>
    public float MaxCurvatureAhead(float s, float lookMeters, int steps = 12)
    {
        int n = Samples.Length;
        float maxK = 0f;
        for (int i = 1; i <= steps; i++)
        {
            float ss = s + lookMeters * (i / (float)steps);
            if (Closed) ss = WrapS(ss);
            else if (ss >= Length) break;
            int idx = Mathf.Clamp((int)Mathf.Round(ss / Ds), 0, n - 1);
            maxK = Mathf.Max(maxK, Mathf.Abs(Samples[idx].Curvature));
        }
        return maxK;
    }
}
