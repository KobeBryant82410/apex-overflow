using Godot;
using System;
using System.Collections.Generic;

namespace ApexOverflowNative;

/// <summary>
/// 道具模式加速路块：与飞坡同数量、布置在飞坡间隙并偏向另一条车道。
/// 视觉采用贴合路面的高细分几何与三层发光材质，不依赖贴图或低模面片。
/// </summary>
public static class SpeedPadKit
{
    public const float PadLength = 6.8f;
    public const float PadHalfWidth = 1.78f;
    public const float BoostDuration = 6f;
    public const float BoostMultiplier = 1.10f;
    public const int FallbackCityPadCount = 14;

    public static int LastBuiltPads { get; private set; }
    public static int LastBuiltTriangles { get; private set; }
    public static int LastBuiltMinTriangles { get; private set; }
    public static int LastBuiltMaxTriangles { get; private set; }

    public static bool IsEnabled => PlayerProfile.ItemModeEnabled || OS.GetEnvironment("APEX_ITEM_MODE") == "1";

    private readonly struct Frame
    {
        public readonly Vector3 P, R, T, U;
        public Frame(Vector3 p, Vector3 r, Vector3 t, Vector3 u) { P = p; R = r; T = t; U = u; }
    }

    public static List<RouteSpeedPad> PlanAll(TrackRoute route, TrackDef def,
        IReadOnlyList<RouteJumpRamp> ramps, IReadOnlyList<TunnelInfo>? tunnels = null)
    {
        ArgumentNullException.ThrowIfNull(route);
        ArgumentNullException.ThrowIfNull(def);
        var pads = new List<RouteSpeedPad>();
        if (!IsEnabled) return pads;
        float length = route.Length;
        if (length < 500f) return pads;

        if (ramps != null && ramps.Count > 0)
        {
            for (int i = 0; i < ramps.Count; i++)
            {
                RouteJumpRamp ramp = ramps[i];
                float prevEnd = ramp.S + ramp.Length;
                float nextStart;
                if (i + 1 < ramps.Count) nextStart = ramps[i + 1].S;
                else if (route.Closed) nextStart = ramps[0].S + length;
                else nextStart = length - 70f;
                float s = prevEnd + (nextStart - prevEnd) * 0.5f - PadLength * 0.5f;
                if (route.Closed)
                {
                    if (s > length - 70f - PadLength) s = length - 70f - PadLength;
                    s = route.WrapS(s);
                }
                else s = Mathf.Clamp(s, prevEnd + 8f, length - 78f - PadLength);
                s = AvoidTunnels(s, length, tunnels, prevEnd + 8f, nextStart - PadLength - 8f, route.Closed);
                float lateral = Mathf.Abs(ramp.Lateral) > 0.1f ? -Mathf.Sign(ramp.Lateral) * Mathf.Abs(VehiclePhysics.LaneOffset) : VehiclePhysics.LaneOffset;
                pads.Add(MakePad(s, lateral, pads.Count));
            }
        }
        else
        {
            int target = def.IsEndless ? 16 : FallbackCityPadCount;
            float usableStart = 170f;
            float usableEnd = Mathf.Max(usableStart + 200f, length - 170f);
            int gateCount = def.IsEndless ? Mathf.Max(7, route.ZoneThemes.Length) : 8;
            var gateS = new List<float>(gateCount);
            for (int g = 0; g < gateCount; g++)
                gateS.Add(route.WrapS(g == 0 ? 46f : length * g / gateCount));
            int seed = def.Seed ^ 0x50414421;
            for (int slot = 0; slot < target; slot++)
            {
                float center = usableStart + (usableEnd - usableStart) * (slot + 0.5f) / target;
                float chosen = center;
                for (int attempt = 0; attempt < 12; attempt++)
                {
                    float jitter = attempt == 0 ? 0f : (Hash01(seed + slot * 613 + attempt * 97) - 0.5f) * 260f;
                    float s = Mathf.Clamp(center + jitter, usableStart, usableEnd - PadLength);
                    if (NearGate(route, gateS, s, PadLength, 24f)) continue;
                    int idx = Mathf.Clamp(Mathf.RoundToInt(s / route.Ds), 0, route.Samples.Length - 1);
                    if (Mathf.Abs(route.Samples[idx].Curvature) > 0.018f && attempt < 8) continue;
                    chosen = s;
                    break;
                }
                chosen = AvoidTunnels(chosen, length, tunnels, usableStart, usableEnd - PadLength, route.Closed);
                float lateral = ((slot & 1) == 0 ? 1f : -1f) * VehiclePhysics.LaneOffset;
                pads.Add(MakePad(chosen, lateral, pads.Count));
            }
        }
        pads.Sort((a, b) => a.S.CompareTo(b.S));
        return pads;
    }

    private static RouteSpeedPad MakePad(float s, float lateral, int index) => new()
    {
        S = s,
        Length = PadLength,
        Lateral = lateral,
        HalfWidth = PadHalfWidth,
        Duration = BoostDuration,
        Multiplier = BoostMultiplier,
        Label = $"加速路块 {index + 1:00} · {(lateral > 0f ? "右" : "左")}道",
    };

    private static bool NearGate(TrackRoute route, List<float> gates, float s, float len, float margin)
    {
        foreach (float g in gates)
        {
            if (g >= s - margin && g <= s + len + margin) return true;
            if (route.Closed && g + route.Length >= s - margin && g + route.Length <= s + len + margin) return true;
        }
        return false;
    }

    private static float AvoidTunnels(float s, float length, IReadOnlyList<TunnelInfo>? tunnels,
        float minS, float maxS, bool closed)
    {
        if (tunnels == null || tunnels.Count == 0) return s;
        for (int i = 0; i < tunnels.Count; i++)
        {
            TunnelInfo t = tunnels[i];
            if (s + PadLength < t.S0 - 10f || s > t.S1 + 10f) continue;
            float before = t.S0 - 12f - PadLength;
            float after = t.S1 + 12f;
            bool beforeOk = before >= minS && before <= maxS;
            bool afterOk = after >= minS && after <= maxS;
            if (beforeOk && afterOk) return Mathf.Abs(before - s) <= Mathf.Abs(after - s) ? before : after;
            if (beforeOk) return before;
            if (afterOk) return after;
        }
        return closed ? Mathf.Clamp(s, 0f, length - PadLength - 4f) : Mathf.Clamp(s, minS, maxS);
    }

    public static Node3D BuildAll(Node3D parent, TrackRoute route, TrackDef def, ThemeStyle style,
        IReadOnlyList<RouteSpeedPad> pads)
    {
        ArgumentNullException.ThrowIfNull(parent);
        ArgumentNullException.ThrowIfNull(route);
        ArgumentNullException.ThrowIfNull(pads);
        var root = new Node3D { Name = "SpeedPads" };
        parent.AddChild(root);
        LastBuiltPads = 0;
        LastBuiltTriangles = 0;
        LastBuiltMinTriangles = 0;
        LastBuiltMaxTriangles = 0;
        if (pads.Count == 0)
        {
            GD.Print($"[SpeedPadKit] built=0 tris=0 track={def.Id} itemMode=off");
            return root;
        }
        int minTris = int.MaxValue, maxTris = 0, totalTris = 0;
        for (int i = 0; i < pads.Count; i++)
        {
            RouteSpeedPad pad = pads[i];
            var holder = new Node3D { Name = $"SpeedPad_{i:00}" };
            root.AddChild(holder);
            BuildPad(holder, route, pad, i);
            int tris = RuntimeAssets.CountTriangles(holder);
            minTris = Math.Min(minTris, tris);
            maxTris = Math.Max(maxTris, tris);
            totalTris += tris;
        }
        LastBuiltPads = pads.Count;
        LastBuiltTriangles = totalTris;
        LastBuiltMinTriangles = minTris;
        LastBuiltMaxTriangles = maxTris;
        GD.Print($"[SpeedPadKit] built={LastBuiltPads} tris={totalTris:N0} min={minTris:N0} max={maxTris:N0} track={def.Id} itemMode=on duration={BoostDuration:0.#}s multiplier=+{(BoostMultiplier - 1f) * 100f:0}%");
        return root;
    }

    private static void BuildPad(Node3D holder, TrackRoute route, RouteSpeedPad pad, int index)
    {
        float s0 = pad.S;
        float len = pad.Length;
        float hw = pad.HalfWidth;
        const float baseLift = 0.024f;
        const float thick = 0.038f;
        const float chamferMeters = 0.62f;
        float ChamferHalfWidth(float u)
        {
            float d = Mathf.Min(u, 1f - u) * len;
            float t = Mathf.Clamp(d / chamferMeters, 0f, 1f);
            return hw - (1f - t) * 0.36f;
        }

        var deck = new MeshBatch();
        var armor = new MeshBatch();
        var metal = new MeshBatch();
        var cyan = new MeshBatch();
        var amber = new MeshBatch();
        var core = new MeshBatch();

        Color deckEdge = new("#1a222c");
        Color deckMid = new("#3d4d5c");
        Color skirtDark = new("#11161c");
        Color railDark = new("#222c37");
        Color railLight = new("#6a7c8f");

        const int ns = 26, nx = 10;
        var frames = new Frame[ns + 1];
        var widths = new float[ns + 1];
        for (int i = 0; i <= ns; i++)
        {
            float u = i / (float)ns;
            frames[i] = SampleFrame(route, s0 + u * len);
            widths[i] = ChamferHalfWidth(u);
        }
        for (int i = 0; i < ns; i++)
        {
            Frame fa = frames[i], fb = frames[i + 1];
            Vector3 nTop = (fa.U + fb.U).Normalized();
            float wa = widths[i], wb = widths[i + 1];
            for (int j = 0; j < nx; j++)
            {
                float t0 = -1f + 2f * j / nx;
                float t1 = -1f + 2f * (j + 1) / nx;
                Vector3 a0 = Point(fa, pad.Lateral + wa * t0, baseLift);
                Vector3 a1 = Point(fa, pad.Lateral + wa * t1, baseLift);
                Vector3 b0 = Point(fb, pad.Lateral + wb * t0, baseLift);
                Vector3 b1 = Point(fb, pad.Lateral + wb * t1, baseLift);
                float center = 1f - Mathf.Abs((t0 + t1) * 0.5f);
                Color c = deckEdge.Lerp(deckMid, center * 0.86f + 0.08f * ((i & 1) == 0 ? 1f : 0f));
                deck.Quad(a0, a1, b1, b0, c, nTop);
            }
            for (int side = -1; side <= 1; side += 2)
            {
                float wA = wa * side, wB = wb * side;
                Vector3 aTop = Point(fa, pad.Lateral + wA, baseLift);
                Vector3 bTop = Point(fb, pad.Lateral + wB, baseLift);
                Vector3 aBot = Point(fa, pad.Lateral + wA, baseLift - thick);
                Vector3 bBot = Point(fb, pad.Lateral + wB, baseLift - thick);
                deck.Quad(aBot, bBot, bTop, aTop, skirtDark, fa.R * side);
            }
        }
        for (int end = 0; end < 2; end++)
        {
            int i = end == 0 ? 0 : ns;
            Frame f = frames[i];
            float sEdge = end == 0 ? s0 : s0 + len;
            Vector3 normal = end == 0 ? -f.T : f.T;
            Vector3 lo = Point(f, pad.Lateral - widths[i], baseLift);
            Vector3 ro = Point(f, pad.Lateral + widths[i], baseLift);
            Vector3 li = Point(f, pad.Lateral - widths[i], baseLift - thick);
            Vector3 ri = Point(f, pad.Lateral + widths[i], baseLift - thick);
            deck.Quad(li, ri, ro, lo, skirtDark, normal);
        }

        // 第二层：两侧枪灰色装甲压条，压住底板边缘。
        for (int side = -1; side <= 1; side += 2)
        {
            for (int i = 0; i < ns; i++)
            {
                Frame fa = frames[i], fb = frames[i + 1];
                Vector3 nTop = (fa.U + fb.U).Normalized();
                float wa = widths[i], wb = widths[i + 1];
                float xa0 = wa - 0.27f, xa1 = wa - 0.075f;
                float xb0 = wb - 0.27f, xb1 = wb - 0.075f;
                Vector3 a0 = Point(fa, pad.Lateral + side * xa0, baseLift + 0.022f);
                Vector3 a1 = Point(fa, pad.Lateral + side * xa1, baseLift + 0.030f);
                Vector3 b0 = Point(fb, pad.Lateral + side * xb0, baseLift + 0.022f);
                Vector3 b1 = Point(fb, pad.Lateral + side * xb1, baseLift + 0.030f);
                armor.Quad(a0, a1, b1, b0, railDark, nTop);
                Vector3 m0 = Point(fa, pad.Lateral + side * (wa - 0.16f), baseLift + 0.034f);
                Vector3 m1 = Point(fb, pad.Lateral + side * (wb - 0.16f), baseLift + 0.034f);
                Vector3 m0w = Point(fa, pad.Lateral + side * xa0, baseLift + 0.022f);
                Vector3 m1w = Point(fb, pad.Lateral + side * xb0, baseLift + 0.022f);
                armor.Quad(m0w, m0, m1, m1w, railLight, nTop);
            }
        }

        // 第三层：青色能量包边 + 入口暖色灯带。
        for (int side = -1; side <= 1; side += 2)
        {
            for (int i = 0; i < ns; i++)
            {
                Frame fa = frames[i], fb = frames[i + 1];
                Vector3 nTop = (fa.U + fb.U).Normalized();
                float ya = widths[i], yb = widths[i + 1];
                Vector3 a0 = Point(fa, pad.Lateral + side * (ya - 0.052f), baseLift + 0.034f);
                Vector3 a1 = Point(fa, pad.Lateral + side * (ya - 0.012f), baseLift + 0.034f);
                Vector3 b0 = Point(fb, pad.Lateral + side * (yb - 0.052f), baseLift + 0.034f);
                Vector3 b1 = Point(fb, pad.Lateral + side * (yb - 0.012f), baseLift + 0.034f);
                cyan.Quad(a0, a1, b1, b0, Colors.White, nTop);
            }
        }
        AddTransverseBand(cyan, route, pad, s0 + 0.15f, s0 + 0.24f, baseLift + 0.036f, 0.32f);
        AddTransverseBand(cyan, route, pad, s0 + len - 0.24f, s0 + len - 0.15f, baseLift + 0.036f, 0.32f);
        AddTransverseBand(amber, route, pad, s0 + 0.58f, s0 + 0.72f, baseLift + 0.040f, 0.34f);

        // 第四层：三道前向箭头，外层琥珀发光，内芯暖白高亮。
        for (int k = 0; k < 3; k++)
        {
            float tipS = s0 + len * (0.345f + k * 0.205f);
            BuildChevron(amber, route, pad, tipS, 0.86f, 0.66f, 0.165f, baseLift + 0.040f, 0.060f, 24, 5);
            BuildChevron(core, route, pad, tipS + 0.01f, 0.72f, 0.56f, 0.052f, baseLift + 0.064f, 0.038f, 24, 4);
        }

        // 金属铆钉与入口防滑细节。
        for (int end = 0; end < 2; end++)
        {
            float u = end == 0 ? 0.085f : 0.915f;
            float s = s0 + u * len;
            Frame f = SampleFrame(route, s);
            float w = ChamferHalfWidth(u) - 0.17f;
            for (int side = -1; side <= 1; side += 2)
            {
                Vector3 basePos = Point(f, pad.Lateral + side * w, baseLift + 0.024f);
                metal.Cylinder(basePos, 0.043f, 0.036f, 0.024f, 10, railLight);
            }
        }
        for (int k = 0; k < 4; k++)
        {
            float u = 0.115f + k * 0.022f;
            Frame f = SampleFrame(route, s0 + u * len);
            float w = ChamferHalfWidth(u) - 0.42f;
            Vector3 a = Point(f, pad.Lateral - w, baseLift + 0.034f);
            Vector3 b = Point(f, pad.Lateral + w, baseLift + 0.034f);
            AddCrossRib(metal, f, a, b, 0.026f, railDark);
        }

        deck.Commit(holder, "Deck", MeshBatch.VertexColorMaterial(0.44f, 0.58f), false);
        armor.Commit(holder, "Armor", MeshBatch.VertexColorMaterial(0.34f, 0.76f), false);
        metal.Commit(holder, "Rivets", MeshBatch.VertexColorMaterial(0.26f, 0.86f), false);
        cyan.Commit(holder, "CyanEnergy", MeshBatch.EmissiveMaterial(new Color("#36e6ff"), 4.3f, 0.20f), false);
        amber.Commit(holder, "AmberChevron", MeshBatch.EmissiveMaterial(new Color("#ffb347"), 5.2f, 0.20f), false);
        core.Commit(holder, "WhiteCore", MeshBatch.EmissiveMaterial(new Color("#fff1c8"), 6.4f, 0.16f), false);
    }

    private static void AddTransverseBand(MeshBatch batch, TrackRoute route, RouteSpeedPad pad,
        float sA, float sB, float lift, float edgeInset)
    {
        Frame fa = SampleFrame(route, sA);
        Frame fb = SampleFrame(route, sB);
        Vector3 n = (fa.U + fb.U).Normalized();
        float wa = HalfWidthAt(route, pad, sA) - edgeInset;
        float wb = HalfWidthAt(route, pad, sB) - edgeInset;
        const int seg = 10;
        for (int j = 0; j < seg; j++)
        {
            float t0 = -1f + 2f * j / seg;
            float t1 = -1f + 2f * (j + 1) / seg;
            batch.Quad(
                Point(fa, pad.Lateral + wa * t0, lift),
                Point(fa, pad.Lateral + wa * t1, lift),
                Point(fb, pad.Lateral + wb * t1, lift),
                Point(fb, pad.Lateral + wb * t0, lift),
                Colors.White, n);
        }
    }

    private static void BuildChevron(MeshBatch batch, TrackRoute route, RouteSpeedPad pad,
        float tipS, float halfSpan, float depth, float halfThickness, float lift, float ridge, int seg, int across)
    {
        var pts = new Vector3[seg + 1, across + 1];
        for (int i = 0; i <= seg; i++)
        {
            float v = Mathf.Lerp(-halfSpan, halfSpan, i / (float)seg);
            float sCenter = tipS - depth * Mathf.Abs(v) / halfSpan;
            for (int j = 0; j <= across; j++)
            {
                float t = -1f + 2f * j / across;
                float s = sCenter + t * halfThickness;
                Frame f = SampleFrame(route, s);
                float y = lift + ridge * (1f - t * t);
                pts[i, j] = Point(f, pad.Lateral + v, y);
            }
        }
        for (int i = 0; i < seg; i++)
        {
            Frame f = SampleFrame(route, tipS);
            for (int j = 0; j < across; j++)
                batch.Quad(pts[i, j], pts[i + 1, j], pts[i + 1, j + 1], pts[i, j + 1], Colors.White, f.U);
        }
    }

    private static void AddCrossRib(MeshBatch batch, in Frame f, Vector3 a, Vector3 b, float height, Color color)
    {
        Vector3 up = f.U * height;
        batch.Quad(a, b, b + up, a + up, color, f.T);
    }

    private static float HalfWidthAt(TrackRoute route, RouteSpeedPad pad, float s)
    {
        float u = Mathf.Clamp((s - pad.S) / Mathf.Max(0.01f, pad.Length), 0f, 1f);
        float d = Mathf.Min(u, 1f - u) * pad.Length;
        float t = Mathf.Clamp(d / 0.62f, 0f, 1f);
        return pad.HalfWidth - (1f - t) * 0.36f;
    }

    private static Frame SampleFrame(TrackRoute route, float s)
    {
        Vector3 p = route.SamplePosition(s);
        Vector3 t2 = route.SampleTangent(s);
        Vector3 r = new(t2.Z, 0f, -t2.X);
        if (r.LengthSquared() < 1e-6f) r = Vector3.Right;
        r = r.Normalized();
        Vector3 pa = route.SamplePosition(s - 0.26f);
        Vector3 pb = route.SamplePosition(s + 0.26f);
        Vector3 travel = pb - pa;
        if (travel.LengthSquared() < 1e-8f) travel = t2;
        travel = travel.Normalized();
        Vector3 up = travel.Cross(r);
        if (up.Y < 0f) up = -up;
        if (up.LengthSquared() < 1e-6f) up = Vector3.Up;
        up = up.Normalized();
        return new Frame(p, r, travel, up);
    }

    private static Vector3 Point(in Frame f, float lateral, float lift)
        => f.P + f.R * lateral + f.U * lift;

    private static float Hash01(int n)
    {
        uint x = unchecked((uint)n);
        x ^= x >> 16; x *= 0x7feb352dU;
        x ^= x >> 15; x *= 0x846ca68bU;
        x ^= x >> 16;
        return (x & 0xFFFFFF) / (float)0x1000000;
    }
}
