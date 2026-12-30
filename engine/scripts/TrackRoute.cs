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
/// 程序化长程路线：闭合环线（经典赛道）或开放长距离三境路线（无尽）。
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
    private float[] _zoneStartS = Array.Empty<float>();
    private float[] _rawZoneCum = Array.Empty<float>();

    public sealed class EndlessCitySlice
    {
        public string CityId = "";
        public int ZoneIndex;
        public float SourceS0;
        public float SourceLength = 5400f;
        public Vector2 SourceOrigin;
        public Vector2 RawAnchor;
        public float Scale = 1f;
        public float YawRad;
        public float RoadY;
        public float SourceGroundY;
        public float StartStation;
        public float EndStation;
        public Vector2[] SourcePoints = Array.Empty<Vector2>();

        public Vector3 MapSource(Vector3 srcLocal)
        {
            float c = MathF.Cos(YawRad), s = MathF.Sin(YawRad);
            float dx = srcLocal.X - SourceOrigin.X, dz = srcLocal.Z - SourceOrigin.Y;
            return new Vector3(
                Scale * (RawAnchor.X + c * dx - s * dz),
                RoadY + (srcLocal.Y - SourceGroundY),
                Scale * (RawAnchor.Y + s * dx + c * dz));
        }
    }

    public List<EndlessCitySlice> EndlessCitySlices { get; } = new();

    public float ZoneStart(int zone)
    {
        if (!Def.IsEndless || _zoneStartS.Length != ZoneThemes.Length + 1) return 0f;
        zone = Mathf.Clamp(zone, 0, ZoneThemes.Length - 1);
        return _zoneStartS[zone];
    }

    public float ZoneEnd(int zone)
    {
        if (!Def.IsEndless || _zoneStartS.Length != ZoneThemes.Length + 1) return Length;
        zone = Mathf.Clamp(zone, 0, ZoneThemes.Length - 1);
        return _zoneStartS[zone + 1];
    }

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
        Closed = def.Mode is not ("endless" or "sprint");
        if (def.IsEndless)
        {
            // 无尽地平线由 GameData 统一编排三境九章的地形序列；路线几何、地形、中远景
            // 与门架都以这一份 ZoneThemes 为唯一真源，不能在别处再假定全图都是城市。
            TrackTheme[] sequence = GameData.EndlessZoneSequence(def.Seed);
            ZoneThemes = new TrackTheme[Mathf.Max(1, Mathf.Min(RaceRules.EndlessChapterCount, sequence.Length))];
            for (int i = 0; i < ZoneThemes.Length; i++)
                ZoneThemes[i] = sequence[i];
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
        else if (def.Layout == "lausanne") ctrl = GenevaCircuit.BuildPath(GenevaCircuit.LausanneRoot);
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
            ctrl = RacingLine(false, [new(0,0), new(660,0), new(1110,265), new(1700,140), new(2160,560), new(2680,530),
                new(3350,-160), new(3650,-1020), new(4100,-1450), new(4710,-1270), new(5560,-1520), new(5910,-1190),
                new(5740,-940), new(4920,-690), new(4800,-380), new(5420,-120),
                new(6520,-120), new(7240,-630), new(7320,-1540), new(6780,-2260), new(6940,-2680),
                new(7940,-3140), new(8430,-3460), new(8170,-3770), new(7490,-3800),
                new(7280,-4150), new(7850,-4420), new(8740,-4140), new(9390,-4220), new(9780,-5110), new(9560,-5760),
                new(9890,-6310), new(10510,-6580), new(11110,-6350), new(11600,-7210), new(12300,-7580)], 203);
        }
        else if (def.Layout == "redwood")
        {
            ctrl = RacingLine(false, [new(0,0), new(790,0), new(1170,-250), new(1510,-140),
                new(1860,-460), new(2030,-1190), new(2510,-1540), new(3050,-1560), new(3480,-2020),
                new(3290,-2400), new(2310,-2690), new(2050,-3020), new(2270,-3480), new(3030,-3800),
                new(3610,-3690), new(3960,-3960), new(4180,-4630), new(4930,-4930), new(5520,-4810),
                new(5800,-5120), new(5470,-5320), new(4740,-5350), new(4520,-5670), new(5030,-5940), new(5760,-5630),
                new(6150,-5790), new(6060,-6320), new(6520,-6620), new(7140,-6540), new(7320,-6840),
                new(6990,-7100), new(6410,-7120), new(6230,-7440), new(6840,-7660), new(7560,-7040), new(8150,-6780),
                new(8510,-7700), new(9120,-8020), new(9850,-7890), new(10370,-8250), new(10630,-9030),
                new(10540,-9430), new(10950,-9900), new(11950,-10200)], 163);
            // Shape only the two long straights. Keep the existing arc radii and tangent points.
            for (int i = ctrl.Count - 1; i > 1; i--)
            {
                Vector2 a = ctrl[i - 1], delta = ctrl[i] - a;
                float length = delta.Length();
                if (length < 790f || i == ctrl.Count - 1) continue;
                Vector2 lateral = delta.Orthogonal().Normalized();
                float offset = delta.X < 0f ? 41f : -32f;
                int steps = Mathf.CeilToInt(length / 2f);
                var bend = new List<Vector2>(steps - 1);
                for (int j = 1; j < steps; j++)
                {
                    float u = (float)j / steps;
                    // sin^4 joins the straight with zero slope and zero curvature at both ends.
                    float wave = Mathf.Sin(Mathf.Pi * u);
                    bend.Add(a + delta * u + lateral * (offset * wave * wave * wave * wave));
                }
                ctrl.InsertRange(i, bend);
            }
        }
        else
        {
            ctrl = BuildCityCircuit();
        }

        // 先按目标里程整体缩放 XZ，再等弧长重采样。
        float rawLen = PolylineLength(ctrl, closed);
        PrepareElevationProfile(rawLen);
        float scale = !def.IsWorld && rawLen > 1e-3f ? def.LengthMeters / rawLen : 1f;
        ControlScale = scale;
        for (int i = 0; i < ctrl.Count; i++) ctrl[i] *= scale;
        rawLen = PolylineLength(ctrl, closed);
        if (def.IsEndless) FinalizeEndlessZoneStations(scale);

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

        if(def.Id=="hongkong")
        {
            // Use one surveyed station grid for physics, road mesh, furniture and rail panels.
            var aligned=new List<Vector2>();
            foreach(var row in HongKongWorkshop.Rows("routes/road-centres.csv"))aligned.Add(new(row[0].ToFloat(),row[1].ToFloat()));
            if(aligned.Count!=segs)throw new System.IO.InvalidDataException("Central B station count");
            resampled=aligned;
        }
        if (def.IsEndless)
        {
            FinalizeEndlessZoneStations(scale);
            float minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;
            foreach (Vector2 p in resampled)
            {
                minX = Mathf.Min(minX, p.X); maxX = Mathf.Max(maxX, p.X);
                minZ = Mathf.Min(minZ, p.Y); maxZ = Mathf.Max(maxZ, p.Y);
            }
            float extent = Mathf.Max(Mathf.Max(Mathf.Abs(minX), Mathf.Abs(maxX)), Mathf.Max(Mathf.Abs(minZ), Mathf.Abs(maxZ)));
            def.WorldHalf = Mathf.Max(def.WorldHalf, extent + 900f);
        }
        BuildSamples(resampled);
    }

    private void FinalizeEndlessZoneStations(float scale)
    {
        if (_rawZoneCum.Length != ZoneThemes.Length + 1) return;
        _zoneStartS = new float[ZoneThemes.Length + 1];
        for (int i = 0; i < _zoneStartS.Length; i++) _zoneStartS[i] = _rawZoneCum[i] * scale;
        _zoneStartS[^1] = Length;
        foreach (var slice in EndlessCitySlices)
        {
            slice.Scale = scale;
            slice.StartStation = _zoneStartS[slice.ZoneIndex];
            slice.EndStation = _zoneStartS[slice.ZoneIndex + 1];
        }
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
            int zIdx = ZoneAt(s);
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
            // Endless city slices use exact flat elevation plateaus; connectors carry all slopes.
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

    // Each corner is tangent to its approach and exit. Retain straight braking zones.
    private static List<Vector2> RacingLine(bool loop, Vector2[] nodes, float radius)
    {
        var points = new List<Vector2>();
        for (int i = 0; i < nodes.Length; i++)
        {
            Vector2 p = nodes[i];
            if (!loop && (i == 0 || i == nodes.Length - 1)) { points.Add(p); continue; }
            Vector2 incoming = p - nodes[(i + nodes.Length - 1) % nodes.Length];
            Vector2 outgoing = nodes[(i + 1) % nodes.Length] - p;
            float angle = incoming.AngleTo(outgoing);
            if (Mathf.Abs(angle) < .01f) { points.Add(p); continue; }
            float tan = Mathf.Tan(Mathf.Abs(angle) * .5f);
            float r = Mathf.Min(radius * (i % 5 == 1 ? .68f : i % 3 == 0 ? 1.32f : 1f), .46f * Mathf.Min(incoming.Length(), outgoing.Length()) / tan);
            Vector2 start = p - incoming.Normalized() * (r * tan);
            Vector2 center = start + incoming.Normalized().Rotated(Mathf.Sign(angle) * Mathf.Pi * .5f) * r;
            int steps = Mathf.Max(4, Mathf.CeilToInt(r * Mathf.Abs(angle) / 2f));
            for (int k = 0; k <= steps; k++)
                points.Add(center + (start - center).Rotated(angle * k / steps));
        }
        Recenter(points);
        return points;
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
        // Break the long opening acceleration zone with a tangent-continuous S.
        const float arc = 165f, angle = 47f;
        float lead = (exit - 4 * arc * Mathf.DegToRad(angle)) * .5f;
        sk.Line(lead);
        sk.Turn(arc, direction * angle);
        sk.Turn(arc, -direction * 2 * angle);
        sk.Turn(arc, direction * angle);
        sk.Line(lead);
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
        // Keep the waterfront and district anchors in map coordinates.
        var pts = RacingLine(true, [new(350,300), new(631,300), new(701,384), new(989,384),
            new(1090,310), new(1150,202), new(1350,222), new(1550,334), new(1700,380),
            new(1856,553), new(1840,712), new(1730,765), new(1490,765), new(1410,610),
            new(1180,576), new(1160,501), new(1250,430), new(1200,365), new(1100,365),
            new(921,515), new(721,706), new(568,870), new(195,897), new(239,683),
            new(320,625), new(541,625), new(577,531), new(282,490), new(202,300)], 52);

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
        // Align the simplified route with the same district origin as MapToWorld.
        for (int i = 0; i < pts.Count; i++) pts[i] += new Vector2(2.9f,3.9f);
        return pts;
    }

    private sealed class RoutePointGrid
    {
        private const float Cell = 32f;
        private readonly List<Vector2> _pts = new();
        private readonly List<float> _arc = new();
        private readonly Dictionary<long, List<int>> _map = new();
        private static long Key(int x, int z) => ((long)x << 32) ^ (uint)z;

        public void Add(Vector2 p, float arc)
        {
            int idx = _pts.Count;
            _pts.Add(p);
            _arc.Add(arc);
            long k = Key(Mathf.FloorToInt(p.X / Cell), Mathf.FloorToInt(p.Y / Cell));
            if (!_map.TryGetValue(k, out var list)) _map[k] = list = new List<int>();
            list.Add(idx);
        }

        public bool HasConflict(Vector2 p, float radius, float arc, float arcExclusion)
        {
            int cx = Mathf.FloorToInt(p.X / Cell), cz = Mathf.FloorToInt(p.Y / Cell);
            float r2 = radius * radius;
            for (int dx = -1; dx <= 1; dx++)
            for (int dz = -1; dz <= 1; dz++)
            {
                if (!_map.TryGetValue(Key(cx + dx, cz + dz), out var list)) continue;
                for (int i = 0; i < list.Count; i++)
                {
                    int idx = list[i];
                    if (arcExclusion > 0f && Mathf.Abs(_arc[idx] - arc) <= arcExclusion) continue;
                    float ddx = _pts[idx].X - p.X, ddz = _pts[idx].Y - p.Y;
                    if (ddx * ddx + ddz * ddz < r2) return true;
                }
            }
            return false;
        }

        public float MinDistance(Vector2 p, float arc, float arcExclusion)
        {
            int cx = Mathf.FloorToInt(p.X / Cell), cz = Mathf.FloorToInt(p.Y / Cell);
            float bestSq = float.MaxValue;
            for (int dx = -1; dx <= 1; dx++)
            for (int dz = -1; dz <= 1; dz++)
            {
                if (!_map.TryGetValue(Key(cx + dx, cz + dz), out var list)) continue;
                for (int i = 0; i < list.Count; i++)
                {
                    int idx = list[i];
                    if (arcExclusion > 0f && Mathf.Abs(_arc[idx] - arc) <= arcExclusion) continue;
                    float ddx = _pts[idx].X - p.X, ddz = _pts[idx].Y - p.Y;
                    float d2 = ddx * ddx + ddz * ddz;
                    if (d2 < bestSq) bestSq = d2;
                }
            }
            return bestSq < float.MaxValue ? MathF.Sqrt(bestSq) : 999f;
        }
    }

    private readonly struct BendBump
    {
        public readonly float Uc, W, Amp;
        public BendBump(float uc, float w, float amp) { Uc = uc; W = w; Amp = amp; }
    }

    private sealed class ConnectorProfile
    {
        public int N = 1;
        public float Step = 5f, Length = 1f;
        public float[] Kw0 = Array.Empty<float>(), Kw1 = Array.Empty<float>(), Env = Array.Empty<float>();
        public float[] Flav = Array.Empty<float>();
        public float[,] B = new float[1, 6];

        public void Init(float length, BendBump[] bumps)
        {
            Length = length;
            N = Math.Max(8, Mathf.RoundToInt(length / 5f));
            Step = length / N;
            Kw0 = new float[N]; Kw1 = new float[N]; Env = new float[N];
            Flav = new float[N]; B = new float[N, 6];
            for (int i = 0; i < N; i++)
            {
                float u = (i + 0.5f) / N;
                float ue = 90f / length;
                Kw0[i] = u < ue ? (1f - u / ue) * (1f - u / ue) : 0f;
                Kw1[i] = u > 1f - ue ? (1f - (1f - u) / ue) * (1f - (1f - u) / ue) : 0f;
                float sp = MathF.Sin(MathF.PI * u);
                Env[i] = sp * sp;
                float fl = 0f;
                for (int b = 0; b < bumps.Length; b++)
                {
                    float t = (u - bumps[b].Uc) / bumps[b].W;
                    if (t > -1f && t < 1f) { float q = 1f - t * t; fl += bumps[b].Amp * q * q; }
                }
                Flav[i] = fl;
                for (int m = 0; m < 6; m++) B[i, m] = MathF.Sin((m + 1) * MathF.PI * u);
            }
        }

        public Vector2 Integrate(float h0, Vector2 p0, float k0, float k1, float[] c, Vector2[]? pts, out float hend, out float maxAbsK)
        {
            Vector2 pos = p0;
            float h = h0;
            if (pts != null) pts[0] = p0;
            float mk = 0f;
            for (int i = 0; i < N; i++)
            {
                float cb = c[0] * B[i, 0] + c[1] * B[i, 1] + c[2] * B[i, 2]
                           + c[3] * B[i, 3] + c[4] * B[i, 4] + c[5] * B[i, 5];
                float k = k0 * Kw0[i] + k1 * Kw1[i] + Env[i] * (cb + Flav[i]);
                float ak = MathF.Abs(k);
                if (ak > mk) mk = ak;
                float hm = h + 0.5f * k * Step;
                pos = new Vector2(pos.X + Step * MathF.Cos(hm), pos.Y + Step * MathF.Sin(hm));
                h += k * Step;
                if (pts != null) pts[i + 1] = pos;
            }
            hend = h;
            maxAbsK = mk;
            return pos;
        }
    }

    private static float WrapAngleDiff(float a, float b)
        => MathF.Atan2(MathF.Sin(a - b), MathF.Cos(a - b));

    private static BendBump[] MakeBendBumps(Random rng, float ampScale)
    {
        int nb = 10 + rng.Next(5);
        var bumps = new BendBump[nb];
        for (int j = 0; j < nb; j++)
        {
            float uc = (j + 0.5f + (float)rng.NextDouble() * 0.5f - 0.25f) / nb;
            float w = (float)(0.04 + rng.NextDouble() * 0.045);
            float amp = (float)(0.003 + rng.NextDouble() * 0.0055) * ((j & 1) == 0 ? 1f : -1f) * ampScale;
            bumps[j] = new BendBump(uc, w, amp);
        }
        return bumps;
    }

    private static Vector2[] SolveEndlessConnector(float length, Vector2 p0, float h0, float k0,
        Vector2 p1, float h1, float k1, Random rng, out float maxK, out float endErr)
    {
        var prof = new ConnectorProfile();
        prof.Init(length, MakeBendBumps(rng, 1f));
        var c = new float[6];
        Vector2 end = p0;
        float hend = h0, mk = 0f;
        var res = new double[3];
        var J = new double[3, 6];
        const double eps = 2e-5;
        for (int it = 0; it < 32; it++)
        {
            end = prof.Integrate(h0, p0, k0, k1, c, null, out hend, out mk);
            float dh = h1 - hend;
            res[0] = p1.X - end.X; res[1] = p1.Y - end.Y; res[2] = dh * length * 0.1f;
            double norm = Math.Sqrt(res[0] * res[0] + res[1] * res[1]) + Math.Abs(dh) * length * 0.1;
            endErr = (float)Math.Sqrt(res[0] * res[0] + res[1] * res[1]);
            if (endErr < 0.05f && MathF.Abs(dh) < 3e-4f) break;
            for (int j = 0; j < 6; j++)
            {
                c[j] += (float)eps;
                Vector2 q = prof.Integrate(h0, p0, k0, k1, c, null, out float hq, out _);
                c[j] -= (float)eps;
                J[0, j] = (q.X - end.X) / eps;
                J[1, j] = (q.Y - end.Y) / eps;
                J[2, j] = ((hq - hend) / (float)eps) * (double)(length * 0.1f);
            }
            double[,] a = new double[3, 3];
            double maxDiag = 1e-9;
            for (int r = 0; r < 3; r++)
            for (int c2 = 0; c2 < 3; c2++)
            {
                double s = 0;
                for (int j = 0; j < 6; j++) s += J[r, j] * J[c2, j];
                a[r, c2] = s;
                if (r == c2 && s > maxDiag) maxDiag = s;
            }
            double lam = 1e-3 * maxDiag;
            for (int r = 0; r < 3; r++) a[r, r] += lam;
            if (!TrySolve3(a, res, out double y0, out double y1, out double y2)) break;
            var dc = new double[6];
            double mx = 0;
            for (int j = 0; j < 6; j++)
            {
                dc[j] = J[0, j] * y0 + J[1, j] * y1 + J[2, j] * y2;
                if (Math.Abs(dc[j]) > mx) mx = Math.Abs(dc[j]);
            }
            if (mx > 0.001) for (int j = 0; j < 6; j++) dc[j] *= 0.001 / mx;
            bool improved = false;
            foreach (double alpha in new[] { 1.0, 0.5, 0.25, 0.1, 0.03 })
            {
                var cn = new float[6];
                for (int j = 0; j < 6; j++) cn[j] = (float)(c[j] + alpha * dc[j]);
                Vector2 qn = prof.Integrate(h0, p0, k0, k1, cn, null, out float hn, out _);
                double rn = qn.DistanceTo(p1) + Math.Abs(h1 - hn) * length * 0.1;
                if (rn < norm) { c = cn; improved = true; break; }
            }
            if (!improved)
            {
                for (int j = 0; j < 6; j++)
                {
                    double u1 = Math.Max(1e-9, rng.NextDouble()), u2 = rng.NextDouble();
                    double gauss = Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2);
                    c[j] += (float)(gauss * 0.0004);
                }
            }
        }
        var pts = new Vector2[prof.N + 1];
        end = prof.Integrate(h0, p0, k0, k1, c, pts, out hend, out mk);
        maxK = mk;
        endErr = end.DistanceTo(p1);
        return pts;
    }

    private static bool TrySolve3(double[,] a, double[] b, out double x0, out double x1, out double x2)
    {
        double Det(double[,] m) =>
            m[0, 0] * (m[1, 1] * m[2, 2] - m[1, 2] * m[2, 1])
            - m[0, 1] * (m[1, 0] * m[2, 2] - m[1, 2] * m[2, 0])
            + m[0, 2] * (m[1, 0] * m[2, 1] - m[1, 1] * m[2, 0]);
        double d = Det(a);
        if (Math.Abs(d) < 1e-12) { x0 = x1 = x2 = 0; return false; }
        var m0 = (double[,])a.Clone();
        var m1 = (double[,])a.Clone();
        var m2 = (double[,])a.Clone();
        for (int r = 0; r < 3; r++) { m0[r, 0] = b[r]; m1[r, 1] = b[r]; m2[r, 2] = b[r]; }
        x0 = Det(m0) / d; x1 = Det(m1) / d; x2 = Det(m2) / d;
        return true;
    }

    private static Vector2 Rotate2D(Vector2 v, float yaw)
    {
        float c = MathF.Cos(yaw), s = MathF.Sin(yaw);
        return new Vector2(c * v.X - s * v.Y, s * v.X + c * v.Y);
    }

    private static Vector2[] SampleClosedSlice(List<Vector2> loop, float s0, float length, float step = 3f)
    {
        var closed = new List<Vector2>(loop.Count + 1);
        closed.AddRange(loop);
        closed.Add(loop[0]);
        var cum = BuildCumulative(closed, false);
        float total = cum[^1];
        int n = Mathf.RoundToInt(length / step);
        var pts = new Vector2[n + 1];
        int seg = 0;
        for (int i = 0; i <= n; i++)
        {
            float s = (s0 + i * (length / n)) % total;
            if (s < 0f) s += total;
            while (seg < cum.Count - 2 && cum[seg + 1] < s) seg++;
            while (seg > 0 && cum[seg] > s) seg--;
            float span = MathF.Max(1e-6f, cum[seg + 1] - cum[seg]);
            pts[i] = closed[seg].Lerp(closed[seg + 1], Mathf.Clamp((s - cum[seg]) / span, 0f, 1f));
        }
        return pts;
    }

    private static float SliceSelfMinSep(Vector2[] pts)
    {
        var grid = new RoutePointGrid();
        float arc = 0f;
        for (int i = 0; i < pts.Length; i++)
        {
            if (i > 0) arc += pts[i].DistanceTo(pts[i - 1]);
            grid.Add(pts[i], arc);
        }
        var cum = BuildCumulative(pts, false);
        float best = 999f;
        for (int i = 0; i < pts.Length; i += 2)
        {
            float d = grid.MinDistance(pts[i], cum[i], 150f);
            if (d < best) best = d;
        }
        return best;
    }

    private List<Vector2> BuildEndlessHorizon(int seed)
    {
        EndlessCitySlices.Clear();
        _elevationKeys.Clear();
        var rng = new Random(unchecked(seed * 397 ^ 0x4C1D77B9));

        string[] cityIds = { "geneva", "hongkong", "zurich", "lausanne" };
        float[] preferredS0 = { 15400f, 12600f, 18200f, 13200f };
        float[] roadYs = { 20f, 22f, 18f, 24f };
        List<Vector2>[] loops =
        {
            GenevaCircuit.BuildPath(),
            HongKongCircuit.BuildPath(),
            GenevaCircuit.BuildPath(ZurichCircuit.Root),
            GenevaCircuit.BuildPath(GenevaCircuit.LausanneRoot),
        };

        var srcSlices = new Vector2[4][];
        var srcA0 = new float[4];
        var srcK0 = new float[4];
        for (int i = 0; i < 4; i++)
        {
            Vector2[] chosen = SampleClosedSlice(loops[i], preferredS0[i], 5400f, 3f);
            if (SliceSelfMinSep(chosen) < 23f)
            {
                for (float delta = 150f; delta <= 1800f; delta += 150f)
                {
                    foreach (float sign in new[] { 1f, -1f })
                    {
                        var cand = SampleClosedSlice(loops[i], preferredS0[i] + sign * delta, 5400f, 3f);
                        if (SliceSelfMinSep(cand) >= 23.5f) { chosen = cand; preferredS0[i] += sign * delta; delta = 9999f; break; }
                    }
                }
            }
            srcSlices[i] = chosen;
            Vector2 t0 = chosen[5] - chosen[0];
            Vector2 t1 = chosen[10] - chosen[5];
            float hA = MathF.Atan2(t0.Y, t0.X), hB = MathF.Atan2(t1.Y, t1.X);
            srcA0[i] = MathF.Atan2(t0.Y, t0.X);
            srcK0[i] = Mathf.Clamp(WrapAngleDiff(hB, hA) / MathF.Max(1f, t1.Length()), -0.01f, 0.01f);
        }

        float[] connLens = { 5800f, 6800f, 6400f, 6900f, 6500f };
        var ctrl = new List<Vector2> { Vector2.Zero };
        var zoneCum = new List<float> { 0f };
        float rawCum = 0f;
        var globalGrid = new RoutePointGrid();
        globalGrid.Add(Vector2.Zero, 0f);
        Vector2 curPos = Vector2.Zero;
        float curH = Mathf.DegToRad(18f), curK = 0f;
        float curGlobalArc = 0f;

        static Vector2[] MapSlicePoints(Vector2[] src, Vector2 origin, Vector2 anchor, float yaw)
        {
            var res = new Vector2[src.Length];
            for (int i = 0; i < src.Length; i++) res[i] = anchor + Rotate2D(src[i] - origin, yaw);
            return res;
        }

        static float AppendPiece(List<Vector2> ctrlList, RoutePointGrid grid, Vector2[] piece, float startArc, out float pieceLen)
        {
            float len = 0f;
            for (int i = 1; i < piece.Length; i++)
            {
                float segLen = piece[i - 1].DistanceTo(piece[i]);
                len += segLen;
                ctrlList.Add(piece[i]);
                grid.Add(piece[i], startArc + len);
            }
            pieceLen = len;
            return startArc + len;
        }

        for (int ci = 0; ci < 4; ci++)
        {
            float L = connLens[ci];
            Vector2[] src = srcSlices[ci];
            Vector2 origin = src[0];
            Vector2[]? chosenConn = null, chosenWorld = null;
            float chosenYaw = 0f;
            Vector2 chosenAnchor = Vector2.Zero;

            int rejSlice = 0, rejCurve = 0, rejSelf = 0, rejGlobal = 0, rejSliceNear = 0;
            float lastMaxK = 0f, lastEndErr = 0f;
            for (int attempt = 0; attempt < 240 && chosenConn == null; attempt++)
            {
                float rangeDeg = attempt < 70 ? 45f : 63f;
                float macroDeg = 18f + (float)(rng.NextDouble() * 2.0 - 1.0) * rangeDeg;
                float macro = Mathf.DegToRad(macroDeg);
                float distMin = attempt < 90 ? 0.72f : 0.68f;
                float dist = L * (float)(distMin + rng.NextDouble() * (0.94 - distMin));
                Vector2 posB = curPos + new Vector2(MathF.Cos(macro), MathF.Sin(macro)) * dist;
                float yaw = macro + Mathf.DegToRad((float)(rng.NextDouble() * 2.0 - 1.0) * (attempt < 90 ? 26f : 40f)) - srcA0[ci];
                Vector2[] world = MapSlicePoints(src, origin, posB, yaw);

                bool sliceOk = true;
                for (int j = 0; j < world.Length; j += 3)
                {
                    if (globalGrid.HasConflict(world[j], 25f, curGlobalArc + L + j * 3f, 150f)) { sliceOk = false; break; }
                }
                if (!sliceOk) { rejSlice++; continue; }

                var sliceGrid = new RoutePointGrid();
                float sArc = L;
                for (int j = 0; j < world.Length; j++)
                {
                    if (j > 0) sArc += world[j - 1].DistanceTo(world[j]);
                    sliceGrid.Add(world[j], sArc);
                }

                for (int ca = 0; ca < 2; ca++)
                {
                    Vector2 v0 = world[5] - world[0];
                    float hB = MathF.Atan2(v0.Y, v0.X);
                    Vector2[] conn = SolveEndlessConnector(L, curPos, curH, curK, posB, hB, srcK0[ci], rng, out float maxK, out float endErr);
                    lastMaxK = maxK; lastEndErr = endErr;
                    if (endErr > 0.25f || maxK > 1f / 55f) { rejCurve++; continue; }

                    var connCum = BuildCumulative(conn, false);
                    float plen = connCum[^1];
                    var selfGrid = new RoutePointGrid();
                    for (int i = 0; i < conn.Length; i++) selfGrid.Add(conn[i], connCum[i]);
                    bool bad = false;
                    for (int i = 0; i < conn.Length; i += 4)
                        if (selfGrid.HasConflict(conn[i], 25f, connCum[i], 150f)) { bad = true; break; }
                    if (bad) { rejSelf++; continue; }

                    for (int i = 0; i < conn.Length; i += 2)
                        if (globalGrid.HasConflict(conn[i], 26f, curGlobalArc + connCum[i], 150f)) { bad = true; break; }
                    if (bad) { rejGlobal++; continue; }

                    for (int i = 0; i < conn.Length; i += 2)
                        if (sliceGrid.HasConflict(conn[i], 25f, connCum[i], 170f)) { bad = true; break; }
                    if (bad) { rejSliceNear++; continue; }

                    chosenConn = conn;
                    chosenAnchor = conn[^1];
                    chosenYaw = yaw;
                    chosenWorld = MapSlicePoints(src, origin, chosenAnchor, chosenYaw);
                    break;
                }
            }

            if (chosenConn == null || chosenWorld == null)
            {
                GD.PushWarning($"[TrackRoute] endless slice {cityIds[ci]} fallback sliceConf={rejSlice} curve={rejCurve} self={rejSelf} glob={rejGlobal} near={rejSliceNear} lastMaxK={lastMaxK:0.0000} lastErr={lastEndErr:0.00}");
                // Last-resort straight-ish forward placement (never throws in gameplay).
                Vector2 dir = new(MathF.Cos(curH), MathF.Sin(curH));
                Vector2 posB = curPos + dir * (L * 0.78f);
                chosenYaw = curH - srcA0[ci];
                chosenAnchor = posB;
                chosenWorld = MapSlicePoints(src, origin, chosenAnchor, chosenYaw);
                chosenConn = new Vector2[131];
                for (int k = 0; k <= 130; k++) chosenConn[k] = curPos.Lerp(posB, k / 130f);
            }

            rawCum = AppendPiece(ctrl, globalGrid, chosenConn, rawCum, out _);
            curGlobalArc = rawCum;
            zoneCum.Add(rawCum);

            rawCum = AppendPiece(ctrl, globalGrid, chosenWorld, rawCum, out _);
            curGlobalArc = rawCum;
            zoneCum.Add(rawCum);

            int zoneIdx = 2 * ci + 1;
            EndlessCitySlices.Add(new EndlessCitySlice
            {
                CityId = cityIds[ci],
                ZoneIndex = zoneIdx,
                SourceS0 = preferredS0[ci],
                SourceLength = 5400f,
                SourceOrigin = origin,
                RawAnchor = chosenAnchor,
                YawRad = chosenYaw,
                RoadY = roadYs[ci],
                SourceGroundY = ci == 1 ? 4.78f : 4.7f,
                SourcePoints = src,
            });

            Vector2 e1 = chosenWorld[^1] - chosenWorld[^6];
            Vector2 e0 = chosenWorld[^6] - chosenWorld[^11];
            curPos = chosenWorld[^1];
            curH = MathF.Atan2(e1.Y, e1.X);
            float hPrev = MathF.Atan2(e0.Y, e0.X);
            curK = Mathf.Clamp(WrapAngleDiff(curH, hPrev) / MathF.Max(1f, e0.Length()), -0.01f, 0.01f);
            GD.Print($"[TrackRoute] placed endless slice {cityIds[ci]} zone={zoneIdx} endRawS={rawCum:0.0} yaw={Mathf.RadToDeg(chosenYaw):0.0}");
        }

        // Final open natural connector (zone 8), free end pose, exact arc length via fixed step integration.
        float targetFinalLen = Mathf.Max(4000f, Def.LengthMeters - rawCum);
        float nominalLF = targetFinalLen;
        float LF = nominalLF;
        Vector2[]? finalPts = null;
        for (int attempt = 0; attempt < 160 && finalPts == null; attempt++)
        {
            LF = nominalLF;
            var bumps = MakeBendBumps(rng, attempt < 70 ? 1f : 0.6f);
            var prof = new ConnectorProfile();
            prof.Init(LF, bumps);
            var pts = new Vector2[prof.N + 1];
            prof.Integrate(curH, curPos, curK, 0f, new float[6], pts, out _, out float mk);
            if (mk > 1f / 52f) continue;
            var cum = BuildCumulative(pts, false);
            var selfGrid = new RoutePointGrid();
            for (int i = 0; i < pts.Length; i++) selfGrid.Add(pts[i], cum[i]);
            bool bad = false;
            for (int i = 0; i < pts.Length; i += 4)
                if (selfGrid.HasConflict(pts[i], 25f, cum[i], 150f)) { bad = true; break; }
            if (bad) continue;
            for (int i = 0; i < pts.Length; i += 2)
                if (globalGrid.HasConflict(pts[i], 26f, curGlobalArc + cum[i], 150f)) { bad = true; break; }
            if (!bad)
            {
                // Fixed-point correction on integration length so polyline chord length lands on exact remaining meters.
                for (int it = 0; it < 4; it++)
                {
                    cum = BuildCumulative(pts, false);
                    float pl = cum[^1];
                    float delta = targetFinalLen - pl;
                    if (Mathf.Abs(delta) < 0.01f) break;
                    LF += delta;
                    prof.Init(LF, bumps);
                    pts = new Vector2[prof.N + 1];
                    prof.Integrate(curH, curPos, curK, 0f, new float[6], pts, out _, out _);
                }
                finalPts = pts;
            }
        }
        if (finalPts == null)
        {
            finalPts = new Vector2[1301];
            Vector2 d = new(MathF.Cos(curH), MathF.Sin(curH));
            for (int i = 0; i <= 1300; i++) finalPts[i] = curPos + d * (LF * i / 1300f);
        }
        rawCum = AppendPiece(ctrl, globalGrid, finalPts, rawCum, out _);
        zoneCum.Add(rawCum);
        _rawZoneCum = zoneCum.ToArray();

        // Recenter route and slice anchors together so rigid transforms stay exact.
        float minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;
        foreach (Vector2 p in ctrl)
        {
            minX = Mathf.Min(minX, p.X); maxX = Mathf.Max(maxX, p.X);
            minZ = Mathf.Min(minZ, p.Y); maxZ = Mathf.Max(maxZ, p.Y);
        }
        Vector2 center = new((minX + maxX) * 0.5f, (minZ + maxZ) * 0.5f);
        for (int i = 0; i < ctrl.Count; i++) ctrl[i] -= center;
        foreach (var s in EndlessCitySlices) s.RawAnchor -= center;

        float[] zc = _rawZoneCum;
        float total = zc[^1];
        var keys = new List<(float S, float Y)> { (0f, 22f), (0.25f * zc[1], 28.5f), (0.62f * zc[1], 17.5f) };
        for (int ci = 0; ci < 4; ci++)
        {
            int z = 2 * ci + 1;
            float H = roadYs[ci];
            keys.Add((zc[z] - 60f, H));
            keys.Add((zc[z + 1] + 60f, H));
            int nz = z + 1;
            if (nz < ZoneThemes.Length)
            {
                float zLen = zc[nz + 1] - zc[nz];
                float baseH = (H + (ci + 1 < 4 ? roadYs[ci + 1] : 23f)) * 0.5f;
                float hA = Mathf.Clamp(baseH + (ci % 2 == 0 ? 8.5f : -7.5f), 15f, 32f);
                float hB = Mathf.Clamp(baseH + (ci % 2 == 0 ? -6.5f : 8f), 15f, 32f);
                keys.Add((zc[nz] + 0.30f * zLen, hA));
                keys.Add((zc[nz] + 0.66f * zLen, hB));
            }
        }
        keys.Add((total - 5f, 23f));
        foreach (var kv in keys)
        {
            if (_elevationKeys.Count > 0 && kv.S <= _elevationKeys[^1].S + 5f) continue;
            _elevationKeys.Add(new ElevationKey { S = Mathf.Clamp(kv.S, 0f, total), Y = kv.Y });
        }

        GD.Print($"[TrackRoute] endless 4-slice route rawLen={total:0.00} target={Def.LengthMeters:0.0} points={ctrl.Count} " +
                 $"s0=[{string.Join(",", preferredS0)}]");
        return ctrl;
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
        return ZoneThemes[ZoneAt(s)];
    }

    public int ZoneAt(float s)
    {
        if (!Def.IsEndless) return 0;
        s = Mathf.Clamp(s, 0f, Length - 0.001f);
        if (_zoneStartS.Length == ZoneThemes.Length + 1)
        {
            for (int i = 1; i < ZoneThemes.Length; i++)
                if (s < _zoneStartS[i]) return i - 1;
            return ZoneThemes.Length - 1;
        }
        return Mathf.Clamp((int)(s / Mathf.Max(1f, BlockLength)), 0, ZoneThemes.Length - 1);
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
