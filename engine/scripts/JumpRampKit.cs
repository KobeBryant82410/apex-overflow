using Godot;
using System;
using System.Collections.Generic;

namespace ApexOverflowNative;

/// <summary>
/// 全赛道飞坡规划与高模坡体生成器。坡面剖面直接复用 VehiclePhysics.RampHeightAt / RampSlopeAt，
/// 因此视觉坡面、物理抬升与腾空起跳完全同源；所有坡体仅占目标侧车道，不侵入相邻车道。
/// </summary>
public static class JumpRampKit
{
    public const int MinRamps = 10;
    public const int MaxRamps = 16;
    public const float LaneCenter = VehiclePhysics.LaneOffset;
    public const float RampHalfWidth = 2.25f;

    public static int LastBuiltRamps { get; private set; }
    public static int LastBuiltTriangles { get; private set; }
    public static int LastBuiltMinTriangles { get; private set; }
    public static int LastBuiltMaxTriangles { get; private set; }

    public static bool IsRampFreeCity(TrackDef def) =>
        def.Layout == "city-vision" || (def.Layout == "workshop" && def.Theme == TrackTheme.City);
    public static string LastSummary =>
        $"[JumpRampKit] ramps={LastBuiltRamps} tris={LastBuiltTriangles:N0} min={LastBuiltMinTriangles:N0} max={LastBuiltMaxTriangles:N0}";

    private const float Tau = MathF.PI * 2f;

    private readonly struct Frame
    {
        public readonly Vector3 P;
        public readonly Vector3 R;
        public readonly Vector3 T;
        public readonly Vector3 U;
        public readonly float H;

        public Frame(Vector3 p, Vector3 r, Vector3 t, Vector3 u, float h)
        {
            P = p;
            R = r;
            T = t;
            U = u;
            H = h;
        }
    }

    private readonly struct TrimPalette
    {
        public readonly Color Deck;
        public readonly Color DeckAlt;
        public readonly Color Body;
        public readonly Color BodyAlt;
        public readonly Color Metal;
        public readonly Color MetalDark;
        public readonly Color StripeA;
        public readonly Color StripeB;
        public readonly Color Slat;
        public readonly Color SignBg;
        public readonly Color Text;

        public TrimPalette(Color deck, Color deckAlt, Color body, Color bodyAlt, Color metal, Color metalDark,
            Color stripeA, Color stripeB, Color slat, Color signBg, Color text)
        {
            Deck = deck;
            DeckAlt = deckAlt;
            Body = body;
            BodyAlt = bodyAlt;
            Metal = metal;
            MetalDark = metalDark;
            StripeA = stripeA;
            StripeB = stripeB;
            Slat = slat;
            SignBg = signBg;
            Text = text;
        }
    }

    /// <summary>
    /// 为一条赛道规划 10-16 个飞坡，覆盖全程、左右交替，并避开起点 135m、终点留白与所有门架前后至少 30m。
    /// 优先选择低曲率、低纵坡路段，保证起跳后直线飞行仍落在赛道范围内。
    /// </summary>
    public static List<RouteJumpRamp> PlanAll(TrackRoute route, TrackDef def)
    {
        ArgumentNullException.ThrowIfNull(route);
        ArgumentNullException.ThrowIfNull(def);
        var ramps = new List<RouteJumpRamp>();
        float length = route.Length;
        if (IsRampFreeCity(def)) return ramps;
        if (length < 500f) return ramps;

        int gateCount = def.IsEndless ? route.ZoneThemes.Length : 8;
        var gateS = new List<float>(gateCount);
        gateS.Add(route.WrapS(46f));
        for (int g = 1; g < gateCount; g++)
        {
            float gs = def.IsEndless ? length * (g + 0.5f) / gateCount : length * g / gateCount;
            if (!def.IsEndless && !route.Closed && g == gateCount - 1) gs = length - 18f;
            gateS.Add(route.WrapS(gs));
        }

        int target = def.IsEndless ? 16 : 14;
        target = Mathf.Clamp(target, MinRamps, MaxRamps);
        float usableStart = 150f;
        float usableEnd = Mathf.Max(usableStart + 100f, length - 155f);
        float usable = usableEnd - usableStart;
        int seed = def.Seed ^ 0x4A554D50;

        for (int slot = 0; slot < target; slot++)
        {
            float slot0 = usableStart + usable * slot / target;
            float slot1 = usableStart + usable * (slot + 1) / target;
            float minS = slot0 + 20f;
            float maxS = slot1 - 42f;
            if (maxS <= minS) continue;

            bool placed = false;
            for (int pass = 0; pass < 3 && !placed; pass++)
            {
                float maxCurv = pass == 0 ? 0.0048f : pass == 1 ? 0.010f : 0.022f;
                float maxSlope = pass == 0 ? 0.060f : pass == 1 ? 0.090f : 0.135f;
                int attempts = pass == 0 ? 26 : 18;
                for (int attempt = 0; attempt < attempts; attempt++)
                {
                    float hash = Hash01(seed + slot * 977 + attempt * 131 + pass * 17);
                    float s = attempt == 0
                        ? (minS + maxS) * 0.5f
                        : Mathf.Lerp(minS, maxS, 0.08f + 0.84f * hash);
                    float variant = Hash01(seed + slot * 313 + attempt * 47 + 9);
                    float rampLength = 12.4f + variant * 1.7f + (def.Theme == TrackTheme.Dune ? 0.4f : 0f);
                    float rampHeight = 1.58f + Hash01(seed + slot * 173 + attempt * 29) * 0.34f
                                       + (def.IsEndless && route.ThemeAt(s) == TrackTheme.Dune ? 0.12f : 0f);
                    if (def.IsEndless && (route.ThemeAt(s) == TrackTheme.City || route.ThemeAt(s + rampLength) == TrackTheme.City)) continue;
                    if (!IsSiteValid(route, gateS, s, rampLength, maxCurv, maxSlope)) continue;
                    float lateral = ((ramps.Count & 1) == 0 ? 1f : -1f) * LaneCenter;
                    ramps.Add(new RouteJumpRamp
                    {
                        S = s,
                        Length = rampLength,
                        Lateral = lateral,
                        HalfWidth = RampHalfWidth,
                        Height = rampHeight,
                        Label = $"飞坡 {ramps.Count + 1:00} · {(lateral > 0f ? "右" : "左")}道",
                    });
                    placed = true;
                    break;
                }
            }
        }
        ramps.Sort((a, b) => a.S.CompareTo(b.S));
        if (ramps.Count < MinRamps && length > 4000f)
            GD.PushWarning($"[JumpRampKit] only planned {ramps.Count} ramps for {def.Id} (target {target})");
        return ramps;
    }

    private static bool IsSiteValid(TrackRoute route, List<float> gateS, float s, float rampLength,
        float maxCurv, float maxSlope)
    {
        float endS = s + rampLength;
        if (s < 140f || endS > route.Length - 145f) return false;
        for (int g = 0; g < gateS.Count; g++)
        {
            float gs = gateS[g];
            if (gs >= s - 32f && gs <= endS + 34f) return false;
            if (route.Closed)
            {
                float wrapped = gs + route.Length;
                if (wrapped >= s - 32f && wrapped <= endS + 34f) return false;
            }
        }

        int n = route.Samples.Length;
        int i0 = Mathf.Clamp(Mathf.FloorToInt((s - 14f) / route.Ds), 0, n - 1);
        int i1 = Mathf.Clamp(Mathf.CeilToInt((endS + 48f) / route.Ds), 0, n - 1);
        float worstCurv = 0f;
        for (int i = i0; i <= i1; i++)
            worstCurv = Mathf.Max(worstCurv, Mathf.Abs(route.Samples[i].Curvature));
        if (worstCurv > maxCurv) return false;

        float y0 = route.SamplePosition(s).Y;
        float y1 = route.SamplePosition(endS).Y;
        float grade = Mathf.Abs(y1 - y0) / Mathf.Max(1f, rampLength);
        if (grade > maxSlope) return false;

        // 坡顶后至少保留 32m 低曲率落地区，避免高速飞行撞进发卡弯。
        int lip = Mathf.Clamp(Mathf.RoundToInt(endS / route.Ds), 0, n - 1);
        int landing = Mathf.Clamp(Mathf.RoundToInt((endS + 32f) / route.Ds), 0, n - 1);
        float landingCurv = 0f;
        for (int i = lip; i <= landing; i++)
            landingCurv = Mathf.Max(landingCurv, Mathf.Abs(route.Samples[i].Curvature));
        return landingCurv <= maxCurv * 1.25f + 0.0015f;
    }

    /// <summary>生成全部飞坡高模坡体、桁架、防滑条、警示灯带与路肩标志牌；与 PlanAll 的物理数据完全同剖面。</summary>
    public static Node3D BuildAll(Node3D parent, TrackRoute route, TrackDef def, ThemeStyle style,
        IReadOnlyList<RouteJumpRamp> ramps)
    {
        ArgumentNullException.ThrowIfNull(parent);
        ArgumentNullException.ThrowIfNull(route);
        ArgumentNullException.ThrowIfNull(def);
        ArgumentNullException.ThrowIfNull(style);
        var root = new Node3D { Name = "JumpRamps" };
        parent.AddChild(root);
        LastBuiltRamps = 0;
        LastBuiltTriangles = 0;
        LastBuiltMinTriangles = 0;
        LastBuiltMaxTriangles = 0;
        if (ramps == null) return root;

        int minTris = int.MaxValue;
        int maxTris = 0;
        int totalTris = 0;
        for (int i = 0; i < ramps.Count; i++)
        {
            RouteJumpRamp ramp = ramps[i];
            TrackTheme theme = def.IsEndless ? route.ThemeAt(ramp.S) : def.Theme;
            if (theme == TrackTheme.Endless) theme = TrackTheme.Alpine;
            ThemeStyle rampStyle = style.Theme == theme ? style : GameData.Style(theme);
            TrimPalette palette = PaletteFor(theme, rampStyle);
            var holder = new Node3D { Name = $"JumpRamp_{i:00}_{theme}" };
            root.AddChild(holder);

            var deck = new MeshBatch();
            var body = new MeshBatch();
            var metal = new MeshBatch();
            var glowA = new MeshBatch();
            var glowB = new MeshBatch();
            BuildRamp(holder, route, ramp, rampStyle, theme, palette, deck, body, metal, glowA, glowB, i);

            deck.Commit(holder, "Deck", MeshBatch.VertexColorMaterial(0.80f, 0.10f));
            body.Commit(holder, "Body", MeshBatch.VertexColorMaterial(0.62f, 0.24f));
            metal.Commit(holder, "TrussMetal", MeshBatch.VertexColorMaterial(0.29f, 0.74f));
            glowA.Commit(holder, "GlowA", MeshBatch.EmissiveMaterial(rampStyle.AccentA.Lerp(Colors.White, 0.22f), 4.2f), false);
            glowB.Commit(holder, "GlowB", MeshBatch.EmissiveMaterial(rampStyle.AccentB.Lerp(Colors.White, 0.16f), 4.5f), false);

            int tris = RuntimeAssets.CountTriangles(holder);
            minTris = Math.Min(minTris, tris);
            maxTris = Math.Max(maxTris, tris);
            totalTris += tris;
        }
        LastBuiltRamps = ramps.Count;
        LastBuiltTriangles = totalTris;
        LastBuiltMinTriangles = ramps.Count > 0 ? minTris : 0;
        LastBuiltMaxTriangles = maxTris;
        GD.Print($"[JumpRampKit] built={LastBuiltRamps} tris={totalTris:N0} min={LastBuiltMinTriangles:N0} max={LastBuiltMaxTriangles:N0} track={def.Id} theme={def.Theme} laneHalfWidth={RampHalfWidth:0.00} laneCenter=±{LaneCenter:0.00}");
        return root;
    }

    private static void BuildRamp(Node3D holder, TrackRoute route, RouteJumpRamp ramp, ThemeStyle style,
        TrackTheme theme, TrimPalette p, MeshBatch deck, MeshBatch body, MeshBatch metal,
        MeshBatch glowA, MeshBatch glowB, int index)
    {
        float s0 = ramp.S;
        float s1 = ramp.S + ramp.Length;
        float lat = ramp.Lateral;
        float hw = ramp.HalfWidth;
        float inner = hw - 0.20f;
        int steps = Mathf.Clamp(Mathf.CeilToInt(ramp.Length / 0.42f), 16, 44);
        var frames = new Frame[steps + 1];
        for (int i = 0; i <= steps; i++)
        {
            float s = Mathf.Lerp(s0, s1, i / (float)steps);
            frames[i] = SampleFrame(route, ramp, s);
        }

        // 连续曲面坡顶板：四道纵向板带 + 细微色差，避免低模大三角片感。
        float[] xs = { -inner, -inner * 0.42f, 0f, inner * 0.42f, inner };
        Color[] deckCols =
        {
            p.DeckAlt, p.Deck, p.Deck.Darkened(0.05f), p.Deck, p.DeckAlt,
        };
        for (int i = 0; i < steps; i++)
        {
            Frame a = frames[i], b = frames[i + 1];
            Vector3 nMid = (a.U + b.U).Normalized();
            for (int strip = 0; strip < xs.Length - 1; strip++)
            {
                float x0 = xs[strip], x1 = xs[strip + 1];
                Vector3 a0 = TopPoint(a, lat, x0, 0.022f);
                Vector3 a1 = TopPoint(a, lat, x1, 0.022f);
                Vector3 b0 = TopPoint(b, lat, x0, 0.022f);
                Vector3 b1 = TopPoint(b, lat, x1, 0.022f);
                deck.Quad(a0, a1, b1, b0, deckCols[strip], nMid);
            }
            // 两侧裙板：随坡高变化的实体侧壁 + 分段装甲色差。
            for (int side = -1; side <= 1; side += 2)
            {
                float x = side * (hw - 0.055f);
                Vector3 aTop = TopPoint(a, lat, x, 0.02f);
                Vector3 bTop = TopPoint(b, lat, x, 0.02f);
                Vector3 aBot = RoadPoint(a, lat, x, -0.055f);
                Vector3 bBot = RoadPoint(b, lat, x, -0.055f);
                Color skirt = ((i / 3 + (side > 0 ? 1 : 0)) & 1) == 0 ? p.Body : p.BodyAlt;
                body.Quad(aBot, bBot, bTop, aTop, skirt, a.R * side);
                if (i % 4 == 0)
                {
                    Vector3 panelA = RoadPoint(a, lat, x + side * 0.012f, 0.02f + (a.H - 0.04f) * 0.12f);
                    Vector3 panelB = RoadPoint(b, lat, x + side * 0.012f, 0.02f + (b.H - 0.04f) * 0.12f);
                    Vector3 panelC = TopPoint(b, lat, x + side * 0.012f, -0.045f);
                    Vector3 panelD = TopPoint(a, lat, x + side * 0.012f, -0.045f);
                    body.Quad(panelA, panelB, panelC, panelD, p.MetalDark, a.R * side);
                }
            }
        }

        // 坡顶入口与坡顶抛台端面：封闭实体、金属唇口、防滑齿。
        Frame entry = frames[0];
        Frame lipFrame = frames[steps];
        Vector3 lipLeft = TopPoint(lipFrame, lat, -hw + 0.04f, 0.02f);
        Vector3 lipRight = TopPoint(lipFrame, lat, hw - 0.04f, 0.02f);
        Vector3 lipLeftBot = RoadPoint(lipFrame, lat, -hw + 0.04f, -0.055f);
        Vector3 lipRightBot = RoadPoint(lipFrame, lat, hw - 0.04f, -0.055f);
        metal.Quad(lipLeftBot, lipRightBot, lipRight, lipLeft, p.MetalDark, lipFrame.T);
        for (int rib = 0; rib < 5; rib++)
        {
            float t = (rib + 0.5f) / 5f;
            Vector3 ribBase = lipLeftBot.Lerp(lipRightBot, t);
            Vector3 ribTop = lipLeft.Lerp(lipRight, t);
            AddPrism(metal, ribBase + lipFrame.T * 0.015f, ribTop + lipFrame.T * 0.015f, 0.036f, 8, p.Metal, true);
        }
        AddBeam(metal, lipLeft - lipFrame.T * 0.03f, lipRight - lipFrame.T * 0.03f, lipFrame.T,
            0.19f, 0.24f, p.Metal, 0.32f);
        AddBeam(glowB, lipFrame.P + lipFrame.R * (lat - hw + 0.16f) + lipFrame.U * (lipFrame.H + 0.105f) - lipFrame.T * 0.02f,
            lipFrame.P + lipFrame.R * (lat + hw - 0.16f) + lipFrame.U * (lipFrame.H + 0.105f) - lipFrame.T * 0.02f,
            lipFrame.T, 0.032f, 0.075f, Colors.White, 0.35f);
        for (int tooth = 0; tooth < 9; tooth++)
        {
            float x = Mathf.Lerp(-inner + 0.15f, inner - 0.15f, tooth / 8f);
            Vector3 c = lipFrame.P + lipFrame.R * (lat + x) + lipFrame.U * (lipFrame.H + 0.115f) - lipFrame.T * 0.04f;
            AddOrientedBox(metal, c, lipFrame.R, lipFrame.U, lipFrame.T, new Vector3(0.12f, 0.045f, 0.25f), p.Slat);
        }
        Vector3 entryLeft = RoadPoint(entry, lat, -hw + 0.07f, 0.012f);
        Vector3 entryRight = RoadPoint(entry, lat, hw - 0.07f, 0.012f);
        AddBeam(metal, entryLeft, entryRight, entry.T, 0.055f, 0.22f, p.Metal, 0.30f);

        // 两侧路缘：随坡度延伸的倒角梁 + 黑黄/主题警示段 + 内侧发光边线。
        for (int i = 0; i < steps; i++)
        {
            Frame a = frames[i], b = frames[i + 1];
            Vector3 rMid = (a.R + b.R).Normalized();
            for (int side = -1; side <= 1; side += 2)
            {
                float x = side * (hw - 0.105f);
                Vector3 aTop = TopPoint(a, lat, x, 0.085f);
                Vector3 bTop = TopPoint(b, lat, x, 0.085f);
                bool alt = ((i / 2 + (side > 0 ? 1 : 0)) & 1) == 0;
                AddBeam(body, aTop, bTop, rMid, 0.135f, 0.19f, alt ? p.StripeA : p.StripeB, 0.28f);
                Vector3 aGlow = TopPoint(a, lat, side * (hw - 0.255f), 0.052f);
                Vector3 bGlow = TopPoint(b, lat, side * (hw - 0.255f), 0.052f);
                MeshBatch glow = ((i / 3 + (side > 0 ? 1 : 0)) & 1) == 0 ? glowA : glowB;
                AddBeam(glow, aGlow, bGlow, rMid, 0.028f, 0.050f, Colors.White, 0.34f);
                if (a.H > 0.12f)
                {
                    float skirtLift = -0.055f + (a.H + 0.075f) * 0.56f;
                    Vector3 boltBase = RoadPoint(a, lat, side * (hw - 0.055f), skirtLift) + a.R * side * 0.004f;
                    AddPrism(metal, boltBase, boltBase + a.R * side * 0.030f, 0.031f, 8,
                        p.Metal.Lightened(0.12f), true);
                }
                if ((i & 1) == 0)
                {
                    Vector3 bracket = TopPoint(a, lat, side * (hw - 0.03f), 0.045f) + a.R * side * 0.040f;
                    AddOrientedBox(metal, bracket, a.R, a.U, a.T, new Vector3(0.095f, 0.055f, 0.23f), p.MetalDark);
                    Vector3 bracketBolt = bracket + a.R * side * 0.043f + a.U * 0.008f;
                    AddPrism(metal, bracketBolt, bracketBolt + a.R * side * 0.026f, 0.027f, 8,
                        p.Metal.Lightened(0.18f), true);
                }
            }
        }

        // 防滑金属/陶瓷横条与实体防滑铆钉，沿坡面等距布置并顺着坡面法线抬升。
        int slats = Mathf.Max(12, Mathf.FloorToInt(ramp.Length / 0.52f));
        for (int k = 1; k < slats; k++)
        {
            float s = Mathf.Lerp(s0 + 0.35f, s1 - 0.22f, k / (float)slats);
            Frame f = SampleFrame(route, ramp, s);
            Vector3 c = f.P + f.R * lat + f.U * (f.H + 0.046f);
            Color slatCol = (k & 1) == 0 ? p.Slat : p.Slat.Darkened(0.16f);
            AddOrientedBox(deck, c, f.R, f.U, f.T, new Vector3(inner * 2f - 0.26f, 0.030f, 0.075f), slatCol);
            const int studCount = 13;
            float stagger = ((k & 1) == 0 ? 1f : -1f) * 0.014f;
            for (int stud = 0; stud < studCount; stud++)
            {
                float x = Mathf.Lerp(-inner + 0.27f, inner - 0.27f, stud / (studCount - 1f));
                Vector3 studBase = f.P + f.R * (lat + x) + f.T * stagger + f.U * (f.H + 0.061f);
                float studHeight = 0.017f + 0.004f * Hash01(index * 97 + k * 31 + stud);
                Color studColor = ((k + stud) & 1) == 0 ? p.Metal.Lightened(0.11f) : p.Metal;
                AddPrism(metal, studBase, studBase + f.U * studHeight, 0.029f, 8, studColor, true);
            }
            Vector3 clampOffset = f.R * (inner - 0.035f);
            for (int side = -1; side <= 1; side += 2)
            {
                Vector3 clamp = c + clampOffset * side + f.U * 0.012f;
                AddOrientedBox(metal, clamp, f.R, f.U, f.T, new Vector3(0.075f, 0.052f, 0.135f), p.MetalDark);
                Vector3 clampBolt = clamp + f.R * side * 0.038f + f.U * 0.031f;
                AddPrism(metal, clampBolt, clampBolt + f.U * 0.018f, 0.024f, 8, p.Metal.Lightened(0.17f), true);
            }
        }

        // 坡面中央的发光雪佛龙箭头，连续指引起跳方向。
        const int arrowCount = 6;
        for (int a = 0; a < arrowCount; a++)
        {
            float u = 0.17f + 0.66f * a / (arrowCount - 1f);
            float s = Mathf.Lerp(s0, s1, u);
            Frame f = SampleFrame(route, ramp, s);
            Vector3 basePos = f.P + f.R * lat + f.U * (f.H + 0.070f);
            MeshBatch glow = (a & 1) == 0 ? glowA : glowB;
            for (int wing = -1; wing <= 1; wing += 2)
            {
                Vector3 wingDir = (f.T * 0.76f - f.R * (wing * 0.65f)).Normalized();
                Vector3 wingCenter = basePos - f.T * 0.18f + f.R * (wing * 0.22f);
                Vector3 wingX = f.U.Cross(wingDir).Normalized();
                AddOrientedBox(glow, wingCenter, wingX, f.U, wingDir, new Vector3(0.115f, 0.028f, 0.64f), Colors.White);
            }
        }

        // 坡下桁架：纵向主梁、横向分配梁、立柱、底板、螺栓、斜撑与节点板。
        for (int i = 0; i < steps; i++)
        {
            Frame a = frames[i], b = frames[i + 1];
            Vector3 rMid = (a.R + b.R).Normalized();
            for (int side = -1; side <= 1; side += 2)
            {
                float x = side * (inner - 0.05f);
                Vector3 aBeam = a.P + a.R * (lat + x) + a.U * Mathf.Max(-0.015f, a.H - 0.115f);
                Vector3 bBeam = b.P + b.R * (lat + x) + b.U * Mathf.Max(-0.015f, b.H - 0.115f);
                AddBeam(metal, aBeam, bBeam, rMid, 0.15f, 0.17f, (i & 1) == 0 ? p.Metal : p.MetalDark, 0.30f);
                float stringerX = side * inner * 0.54f;
                Vector3 aStringer = a.P + a.R * (lat + stringerX) + a.U * Mathf.Max(-0.02f, a.H - 0.16f);
                Vector3 bStringer = b.P + b.R * (lat + stringerX) + b.U * Mathf.Max(-0.02f, b.H - 0.16f);
                AddBeam(metal, aStringer, bStringer, rMid, 0.105f, 0.12f,
                    (i & 1) == 0 ? p.MetalDark : p.Metal, 0.30f);
            }
            Vector3 ac = a.P + a.R * lat + a.U * Mathf.Max(-0.02f, a.H - 0.20f);
            Vector3 bc = b.P + b.R * lat + b.U * Mathf.Max(-0.02f, b.H - 0.20f);
            AddBeam(metal, ac, bc, rMid, 0.11f, 0.13f, p.MetalDark, 0.28f);
        }

        int crossCount = Mathf.Max(5, Mathf.CeilToInt(ramp.Length / 1.25f));
        int joistCount = crossCount * 2;
        for (int c = 0; c <= joistCount; c++)
        {
            float s = Mathf.Lerp(s0 + 0.28f, s1 - 0.22f, c / (float)joistCount);
            Frame f = SampleFrame(route, ramp, s);
            Vector3 left = f.P + f.R * (lat - inner + 0.02f) + f.U * Mathf.Max(-0.01f, f.H - 0.17f);
            Vector3 right = f.P + f.R * (lat + inner - 0.02f) + f.U * Mathf.Max(-0.01f, f.H - 0.17f);
            bool primary = (c & 1) == 0;
            AddBeam(metal, left, right, f.T, primary ? 0.105f : 0.070f, primary ? 0.12f : 0.085f,
                primary && (c % 4 == 0) ? p.Metal : p.MetalDark, 0.28f);
            if (!primary)
            {
                for (int bay = -1; bay <= 1; bay++)
                {
                    float fromX = (bay - 0.5f) * inner * 0.54f;
                    float toX = (bay + 0.5f) * inner * 0.54f;
                    Vector3 gussetA = f.P + f.R * (lat + fromX) + f.U * Mathf.Max(-0.015f, f.H - 0.205f);
                    Vector3 gussetB = f.P + f.R * (lat + toX) + f.U * Mathf.Max(-0.015f, f.H - 0.155f);
                    AddPrism(metal, gussetA, gussetB, 0.028f, 8, p.Metal.Lightened(0.05f), true);
                }
            }
        }

        // 底架横向 X 形抗扭斜撑，连接主纵梁与内侧分配梁。
        for (int c = 0; c <= crossCount; c++)
        {
            float t0 = Mathf.Clamp((c + 0.08f) / (crossCount + 0.08f), 0f, 1f);
            float t1 = Mathf.Clamp((c + 0.92f) / (crossCount + 0.08f), 0f, 1f);
            Frame fa = SampleFrame(route, ramp, Mathf.Lerp(s0 + 0.28f, s1 - 0.22f, t0));
            Frame fb = SampleFrame(route, ramp, Mathf.Lerp(s0 + 0.28f, s1 - 0.22f, t1));
            Vector3 aLeft = fa.P + fa.R * (lat - inner + 0.04f) + fa.U * Mathf.Max(-0.02f, fa.H - 0.20f);
            Vector3 aRight = fa.P + fa.R * (lat + inner - 0.04f) + fa.U * Mathf.Max(-0.02f, fa.H - 0.20f);
            Vector3 bLeft = fb.P + fb.R * (lat - inner + 0.04f) + fb.U * Mathf.Max(-0.02f, fb.H - 0.20f);
            Vector3 bRight = fb.P + fb.R * (lat + inner - 0.04f) + fb.U * Mathf.Max(-0.02f, fb.H - 0.20f);
            AddPrism(metal, aLeft, bRight, 0.029f, 8, p.MetalDark, true);
            AddPrism(metal, aRight, bLeft, 0.029f, 8, p.Metal, true);
        }

        float[] postUs = { 0.30f, 0.44f, 0.58f, 0.72f, 0.86f, 0.975f };
        for (int side = -1; side <= 1; side += 2)
        {
            float x = side * (inner - 0.05f);
            var posts = new List<(Vector3 Base, Vector3 Top)>();
            for (int k = 0; k < postUs.Length; k++)
            {
                float s = Mathf.Lerp(s0, s1, postUs[k]);
                Frame f = SampleFrame(route, ramp, s);
                if (f.H < 0.20f) continue;
                Vector3 basePos = f.P + f.R * (lat + x) + Vector3.Up * 0.0f;
                Vector3 topPos = f.P + f.R * (lat + x) + Vector3.Up * Mathf.Max(0.08f, f.H - 0.10f);
                AddBeam(metal, basePos, topPos, f.R, 0.15f, 0.17f, k % 2 == 0 ? p.Metal : p.MetalDark, 0.30f);
                AddOrientedBox(metal, basePos + f.U * 0.03f, f.R, f.U, f.T, new Vector3(0.38f, 0.06f, 0.44f), p.MetalDark);
                for (int bx = -1; bx <= 1; bx += 2)
                for (int bz = -1; bz <= 1; bz += 2)
                {
                    Vector3 boltBase = basePos + f.R * (bx * 0.125f) + f.T * (bz * 0.15f) + f.U * 0.065f;
                    AddPrism(metal, boltBase, boltBase + f.U * 0.035f, 0.034f, 8, p.Metal.Lightened(0.18f), true);
                }
                AddOrientedBox(metal, topPos - f.U * 0.05f + f.R * side * -0.045f, f.R, f.U, f.T,
                    new Vector3(0.055f, 0.26f, 0.24f), p.MetalDark);
                AddPrism(metal, topPos - f.R * side * 0.105f, topPos + f.R * side * 0.035f, 0.052f, 8, p.Metal, true);
                posts.Add((basePos + f.U * 0.08f, topPos - f.U * 0.08f));
            }
            for (int k = 0; k + 1 < posts.Count; k++)
            {
                Vector3 a0 = posts[k].Base, a1 = posts[k].Top;
                Vector3 b0 = posts[k + 1].Base, b1 = posts[k + 1].Top;
                AddPrism(metal, a0, b1, 0.044f, 8, p.MetalDark, true);
                if (side == -1 || k % 2 == 0)
                    AddPrism(metal, a1, b0, 0.040f, 8, p.MetalDark, true);
                // 节点处铆钉。
                AddPrism(metal, b1 - Vector3.Up * 0.03f, b1 + Vector3.Up * 0.03f, 0.050f, 8, p.Metal, true);
            }
        }

        // 坡体侧面编号铭牌 + 入口路肩高模标志牌与坡顶诱导柱。
        BuildSigns(holder, route, ramp, style, theme, p, metal, body, glowA, glowB, index);
    }

    private static void BuildSigns(Node3D holder, TrackRoute route, RouteJumpRamp ramp, ThemeStyle style,
        TrackTheme theme, TrimPalette p, MeshBatch metal, MeshBatch body, MeshBatch glowA, MeshBatch glowB, int index)
    {
        int outerSide = ramp.Lateral >= 0f ? 1 : -1;
        float signS = ramp.S - 2.85f;
        Frame f = SampleFrame(route, ramp, signS);
        float shoulderLat = outerSide * (route.HalfWidth + 2.32f);
        Vector3 baseCenter = f.P + f.R * shoulderLat;
        Vector3 boardCenter = baseCenter + Vector3.Up * 2.78f;

        // 双立柱 + 法兰盘 + 斜撑 + 横梁。
        for (int k = -1; k <= 1; k += 2)
        {
            Vector3 poleBase = baseCenter + f.R * (k * 0.74f);
            Vector3 poleTop = poleBase + Vector3.Up * 3.28f;
            AddPrism(metal, poleBase, poleTop, 0.062f, 10, p.Metal, true);
            AddOrientedBox(metal, poleBase + f.U * 0.025f, f.R, f.U, f.T, new Vector3(0.34f, 0.05f, 0.38f), p.MetalDark);
            for (int bx = -1; bx <= 1; bx += 2)
            for (int bz = -1; bz <= 1; bz += 2)
            {
                Vector3 b = poleBase + f.R * (bx * 0.11f) + f.T * (bz * 0.13f) + f.U * 0.06f;
                AddPrism(metal, b, b + f.U * 0.032f, 0.032f, 8, p.Metal.Lightened(0.2f), true);
            }
            AddPrism(metal, poleBase + f.T * 0.42f + f.U * 0.05f,
                poleBase + Vector3.Up * 1.45f + f.R * (-k * 0.10f), 0.036f, 8, p.MetalDark, true);
            AddOrientedBox(metal, poleTop + f.U * 0.02f, f.R, f.U, f.T, new Vector3(0.21f, 0.12f, 0.22f), p.MetalDark);
        }
        AddBeam(metal, boardCenter + f.R * -1.14f + Vector3.Up * 0.52f, boardCenter + f.R * 1.14f + Vector3.Up * 0.52f,
            f.T, 0.11f, 0.15f, p.Metal, 0.28f);
        AddBeam(metal, boardCenter + f.R * -1.14f - Vector3.Up * 0.52f, boardCenter + f.R * 1.14f - Vector3.Up * 0.52f,
            f.T, 0.11f, 0.15f, p.Metal, 0.28f);
        for (int sgn = -1; sgn <= 1; sgn += 2)
        {
            AddBeam(metal, boardCenter + f.R * (sgn * 1.12f) - Vector3.Up * 0.55f,
                boardCenter + f.R * (sgn * 1.12f) + Vector3.Up * 0.55f, f.T, 0.11f, 0.15f, p.Metal, 0.28f);
            // 背面斜拉杆。
            AddPrism(metal, boardCenter + f.R * (sgn * 0.94f) + Vector3.Up * 0.38f + f.T * 0.10f,
                baseCenter + f.R * (sgn * 0.74f) + Vector3.Up * 1.25f + f.T * 0.03f, 0.030f, 8, p.MetalDark, true);
        }

        // 主牌面 + 内嵌边框 + 四角螺栓 + 背面加强筋。
        AddOrientedBox(body, boardCenter, f.R, Vector3.Up, f.T, new Vector3(2.18f, 0.94f, 0.085f), p.SignBg);
        AddOrientedBox(metal, boardCenter - f.T * 0.052f, f.R, Vector3.Up, f.T, new Vector3(1.98f, 0.76f, 0.022f), p.MetalDark);
        AddOrientedBox(body, boardCenter - f.T * 0.066f, f.R, Vector3.Up, f.T, new Vector3(1.88f, 0.66f, 0.016f), p.SignBg.Lightened(0.05f));
        for (int sx = -1; sx <= 1; sx += 2)
        for (int sy = -1; sy <= 1; sy += 2)
        {
            Vector3 bp = boardCenter + f.R * (sx * 1.02f) + Vector3.Up * (sy * 0.41f) - f.T * 0.02f;
            AddPrism(metal, bp, bp - f.T * 0.085f, 0.038f, 8, p.Metal.Lightened(0.16f), true);
        }
        // 顶部/底部交替警示块与两侧发光边条。
        for (int k = 0; k < 7; k++)
        {
            float x = Mathf.Lerp(-0.94f, 0.94f, k / 6f);
            Color stripe = (k & 1) == 0 ? p.StripeA : p.StripeB;
            for (int edge = -1; edge <= 1; edge += 2)
            {
                Vector3 c = boardCenter + f.R * x + Vector3.Up * (edge * 0.365f) - f.T * 0.061f;
                AddOrientedBox(body, c, f.R, Vector3.Up, f.T, new Vector3(0.22f, 0.075f, 0.018f), stripe);
            }
        }
        for (int sgn = -1; sgn <= 1; sgn += 2)
        {
            MeshBatch glow = sgn < 0 ? glowA : glowB;
            Vector3 c = boardCenter + f.R * (sgn * 0.985f) - f.T * 0.071f;
            AddOrientedBox(glow, c, f.R, Vector3.Up, f.T, new Vector3(0.036f, 0.62f, 0.018f), Colors.White);
            // 柱顶信号灯。
            Vector3 lamp = baseCenter + f.R * (sgn * 0.74f) + Vector3.Up * 3.31f;
            AddOrientedBox(glow, lamp, f.R, Vector3.Up, f.T, new Vector3(0.15f, 0.09f, 0.15f), Colors.White);
        }
        // 牌面内双雪佛龙发光符号（位于文字两侧）。
        for (int sgn = -1; sgn <= 1; sgn += 2)
        {
            Vector3 arrowCenter = boardCenter + f.R * (sgn * 0.79f) - f.T * 0.078f;
            for (int wing = -1; wing <= 1; wing += 2)
            {
                Vector3 wingDir = (Vector3.Up * 0.74f - f.R * (wing * 0.67f)).Normalized();
                Vector3 wingX = wingDir.Cross(f.T).Normalized();
                Vector3 wc = arrowCenter - Vector3.Up * 0.10f + f.R * (wing * 0.07f);
                AddOrientedBox(sgn < 0 ? glowA : glowB, wc, wingX, wingDir, f.T, new Vector3(0.055f, 0.21f, 0.022f), Colors.White);
            }
        }

        Font font = AppFonts.Display;
        const string title = "▲ 飞坡 JUMP ▲";
        int fontSize = 62;
        Vector2 measured = font.GetStringSize(title, HorizontalAlignment.Left, -1f, fontSize);
        float pixelSize = Mathf.Min(0.0105f, 1.50f / Mathf.Max(1f, measured.X));
        float faceYaw = Mathf.Atan2(-f.T.X, -f.T.Z);
        var label = new Label3D
        {
            Name = $"JumpRampSign_{index:00}",
            Text = title,
            Font = font,
            FontSize = fontSize,
            PixelSize = pixelSize,
            Modulate = style.AccentA.Lerp(p.Text, 0.45f),
            OutlineSize = 14,
            OutlineModulate = new Color(0.015f, 0.02f, 0.03f, 0.96f),
            Position = boardCenter - f.T * 0.086f + Vector3.Up * 0.015f,
            Rotation = new Vector3(0f, faceYaw, 0f),
        };
        holder.AddChild(label);

        // 坡顶两侧诱导柱（位于路肩内、护栏外，不占行车道）。
        Frame lip = SampleFrame(route, ramp, ramp.S + ramp.Length + 0.35f);
        for (int side = -1; side <= 1; side += 2)
        {
            float lat = side * (route.HalfWidth + 2.28f);
            Vector3 poleBase = lip.P + lip.R * lat;
            Vector3 poleTop = poleBase + Vector3.Up * 1.42f;
            AddPrism(metal, poleBase, poleTop, 0.047f, 10, p.Metal, true);
            AddOrientedBox(metal, poleBase + lip.R * 0f + lip.T * 0f + lip.U * 0.025f, lip.R, lip.U, lip.T,
                new Vector3(0.25f, 0.05f, 0.28f), p.MetalDark);
            for (int band = 0; band < 2; band++)
            {
                Vector3 bc = poleBase + Vector3.Up * (0.86f + band * 0.27f);
                AddOrientedBox(band == 0 ? glowA : glowB, bc, lip.R, Vector3.Up, lip.T,
                    new Vector3(0.115f, 0.075f, 0.115f), Colors.White);
            }
            AddOrientedBox(metal, poleTop + Vector3.Up * 0.035f, lip.R, Vector3.Up, lip.T,
                new Vector3(0.13f, 0.07f, 0.13f), p.StripeA);
        }
    }

    private static Frame SampleFrame(TrackRoute route, RouteJumpRamp ramp, float s)
    {
        Vector3 p = route.SamplePosition(s);
        Vector3 t2 = route.SampleTangent(s);
        Vector3 r = new(t2.Z, 0f, -t2.X);
        if (r.LengthSquared() < 1e-6f) r = Vector3.Right;
        r = r.Normalized();
        Vector3 pa = route.SamplePosition(s - 0.28f);
        Vector3 pb = route.SamplePosition(s + 0.28f);
        Vector3 travel = pb - pa;
        if (travel.LengthSquared() < 1e-8f) travel = t2;
        travel = travel.Normalized();
        Vector3 up = travel.Cross(r);
        if (up.Y < 0f) up = -up;
        if (up.LengthSquared() < 1e-6f) up = Vector3.Up;
        up = up.Normalized();
        return new Frame(p, r, travel, up, VehiclePhysics.RampHeightAt(ramp, s));
    }

    private static Vector3 TopPoint(in Frame f, float lateral, float across, float lift)
        => f.P + f.R * (lateral + across) + f.U * (f.H + lift);

    private static Vector3 RoadPoint(in Frame f, float lateral, float across, float lift)
        => f.P + f.R * (lateral + across) + f.U * lift;

    private static TrimPalette PaletteFor(TrackTheme theme, ThemeStyle style)
    {
        return theme switch
        {
            TrackTheme.Redwood => new TrimPalette(
                new Color("#241d17"), new Color("#2f251c"), new Color("#684329"), new Color("#452c1c"),
                new Color("#be925b"), new Color("#624a31"), new Color("#f2bd58"), new Color("#1c1511"),
                new Color("#4c5761"), new Color("#20150f"), new Color("#fff0ca")),
            TrackTheme.Dune => new TrimPalette(
                new Color("#3b2a21"), new Color("#493328"), new Color("#8d5339"), new Color("#633a2b"),
                new Color("#cfaa80"), new Color("#785c44"), new Color("#ffc157"), new Color("#241610"),
                new Color("#6c655d"), new Color("#2c1811"), new Color("#fff1d6")),
            TrackTheme.City => new TrimPalette(
                new Color("#0b111a"), new Color("#121a26"), new Color("#243148"), new Color("#121b2d"),
                new Color("#9eb5d7"), new Color("#3b4d6b"), style.AccentA, style.AccentB,
                new Color("#3c4f68"), new Color("#09101a"), new Color("#effcff")),
            _ => new TrimPalette(
                new Color("#18212c"), new Color("#202c3a"), new Color("#314961"), new Color("#1c2c3d"),
                new Color("#a8bfd4"), new Color("#536b83"), new Color("#ffd166"), new Color("#131a23"),
                new Color("#4a5c6f"), new Color("#101a25"), new Color("#f5fbff")),
        };
    }

    private static void AddOrientedBox(MeshBatch batch, Vector3 center, Vector3 axisX, Vector3 axisY, Vector3 axisZ,
        Vector3 size, Color color)
    {
        axisX = axisX.LengthSquared() > 1e-8f ? axisX.Normalized() : Vector3.Right;
        axisY = axisY.LengthSquared() > 1e-8f ? axisY.Normalized() : Vector3.Up;
        axisZ = axisZ.LengthSquared() > 1e-8f ? axisZ.Normalized() : Vector3.Back;
        Vector3 h = size * 0.5f;
        Vector3 P(float x, float y, float z)
            => center + axisX * (x * h.X) + axisY * (y * h.Y) + axisZ * (z * h.Z);
        Vector3 p000 = P(-1, -1, -1), p001 = P(-1, -1, 1), p010 = P(-1, 1, -1), p011 = P(-1, 1, 1);
        Vector3 p100 = P(1, -1, -1), p101 = P(1, -1, 1), p110 = P(1, 1, -1), p111 = P(1, 1, 1);
        batch.Quad(p000, p001, p011, p010, color, -axisX);
        batch.Quad(p100, p110, p111, p101, color, axisX);
        batch.Quad(p000, p100, p101, p001, color.Darkened(0.10f), -axisY);
        batch.Quad(p010, p011, p111, p110, color.Lightened(0.05f), axisY);
        batch.Quad(p000, p010, p110, p100, color.Darkened(0.06f), -axisZ);
        batch.Quad(p001, p101, p111, p011, color.Lightened(0.03f), axisZ);
    }

    /// <summary>八边形倒角梁：比普通方盒更接近真实焊制/挤压钢结构，端面封闭。</summary>
    private static void AddBeam(MeshBatch batch, Vector3 a, Vector3 c, Vector3 planeNormal,
        float width, float depth, Color color, float chamferRatio = 0.25f)
    {
        Vector3 delta = c - a;
        float length = delta.Length();
        if (length < 1e-4f) return;
        Vector3 dir = delta / length;
        Vector3 v = planeNormal.Normalized();
        if (Mathf.Abs(v.Dot(dir)) > 0.96f)
            v = Mathf.Abs(dir.Y) < 0.88f ? Vector3.Up : Vector3.Back;
        v = (v - dir * v.Dot(dir)).Normalized();
        if (v.LengthSquared() < 1e-6f) v = Vector3.Up;
        Vector3 u = v.Cross(dir).Normalized();

        float hw = width * 0.5f;
        float hd = depth * 0.5f;
        float ch = Mathf.Clamp(chamferRatio, 0.04f, 0.46f) * Mathf.Min(width, depth);
        float[] us = { hw - ch, -hw + ch, -hw, -hw, -hw + ch, hw - ch, hw, hw };
        float[] vs = { hd, hd, hd - ch, -hd + ch, -hd, -hd, -hd + ch, hd - ch };
        Vector3[] r0 = new Vector3[8];
        Vector3[] r1 = new Vector3[8];
        for (int i = 0; i < 8; i++)
        {
            Vector3 off = u * us[i] + v * vs[i];
            r0[i] = a + off;
            r1[i] = c + off;
        }
        for (int i = 0; i < 8; i++)
        {
            int j = (i + 1) % 8;
            Vector3 radial = (u * (us[i] + us[j]) + v * (vs[i] + vs[j])).Normalized();
            batch.Quad(r0[i], r0[j], r1[j], r1[i], color, radial);
            batch.Tri(a, r0[i], r0[j], color.Darkened(0.10f), -dir);
            batch.Tri(c, r1[i], r1[j], color.Lightened(0.04f), dir);
        }
    }

    private static void AddPrism(MeshBatch batch, Vector3 a, Vector3 b, float radius, int sides, Color color, bool caps)
    {
        Vector3 delta = b - a;
        float length = delta.Length();
        if (length < 1e-4f) return;
        Vector3 dir = delta / length;
        Vector3 u = Mathf.Abs(dir.Y) < 0.92f ? Vector3.Up : Vector3.Right;
        u = (u - dir * u.Dot(dir)).Normalized();
        Vector3 v = dir.Cross(u).Normalized();
        sides = Mathf.Clamp(sides, 5, 16);
        for (int i = 0; i < sides; i++)
        {
            float a0 = Tau * i / sides;
            float a1 = Tau * (i + 1) / sides;
            Vector3 r0 = u * MathF.Cos(a0) + v * MathF.Sin(a0);
            Vector3 r1 = u * MathF.Cos(a1) + v * MathF.Sin(a1);
            Vector3 a0p = a + r0 * radius, a1p = a + r1 * radius;
            Vector3 b0p = b + r0 * radius, b1p = b + r1 * radius;
            batch.Quad(a0p, a1p, b1p, b0p, color, (r0 + r1).Normalized());
            if (caps)
            {
                batch.Tri(a, a0p, a1p, color.Darkened(0.10f), -dir);
                batch.Tri(b, b1p, b0p, color.Lightened(0.05f), dir);
            }
        }
    }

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
}
