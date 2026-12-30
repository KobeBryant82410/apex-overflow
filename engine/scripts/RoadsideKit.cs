using Godot;
using System;
using System.Collections.Generic;

namespace ApexOverflowNative;

/// <summary>
/// 全赛道高模路侧设施：倒角工字钢/圆管路标柱、法兰底座与螺栓、抱箍、反光牌、
/// 弯道诱导标、里程牌，以及带桁架背框、斜撑、检修梯、射灯和线缆的立体广告牌。
/// 全部布置在护栏外侧，并避让起点、检查点门架和隧道洞口。
/// </summary>
public static class RoadsideKit
{
    private const float Tau = MathF.PI * 2f;

    private static readonly string[] Brands =
    {
        "VERTEX", "NITRO", "KINETIC", "APEX RACING", "SOLARIS", "HYPERION",
        "赤焰机油", "极光能源", "VORTEX", "DRIFT LAB", "GRP-X", "夜行",
    };

    private static readonly string[] SubLines =
    {
        "OFFICIAL CIRCUIT", "TURBO SYSTEMS", "MOTORSPORT", "FLOW DYNAMICS",
        "ENERGY CELL", "PERFORMANCE LAB", "WORLD SERIES", "GRAND TOUR",
        "PIT LANE PARTNER", "NEXT GEN MOBILITY",
    };

    private static readonly Color[] AccentPalette =
    {
        new("#56dcff"), new("#ffd166"), new("#ff5ba8"), new("#7ce8ff"),
        new("#ff8a4c"), new("#c78bff"),
    };

    private sealed class ThemeBatches
    {
        public readonly MeshBatch Body = new();
        public readonly MeshBatch Metal = new();
        public readonly MeshBatch Wood = new();
        public readonly MeshBatch GlowA = new();
        public readonly MeshBatch GlowB = new();
        public readonly MeshBatch Warm = new();
        public Node3D Root = null!;
        public TrackTheme Theme;
        public ThemeStyle Style = null!;
        public int Posts;
        public int Billboards;
    }

    public static List<Node3D> BuildAll(
        Node3D parent,
        TrackRoute route,
        TrackDef def,
        ThemeStyle style,
        IReadOnlyList<CheckpointGateInfo> gates)
    {
        var groupRoot = new Node3D { Name = "RoadsideKit_" + def.Id };
        parent.AddChild(groupRoot);
        var themes = new Dictionary<TrackTheme, ThemeBatches>();
        var ordered = new List<ThemeBatches>();
        int totalPosts = 0;
        int totalBoards = 0;
        int totalLabels = 0;

        ThemeBatches Batch(float s)
        {
            TrackTheme theme = def.IsEndless ? route.ThemeAt(s) : def.Theme;
            if (theme == TrackTheme.Endless) theme = TrackTheme.Alpine;
            if (!themes.TryGetValue(theme, out ThemeBatches? b))
            {
                ThemeStyle ts = GameData.Style(theme);
                var themeRoot = new Node3D { Name = $"Roadside_{theme}" };
                groupRoot.AddChild(themeRoot);
                b = new ThemeBatches { Root = themeRoot, Theme = theme, Style = ts };
                themes[theme] = b;
                ordered.Add(b);
            }
            return b;
        }

        List<TunnelInfo> tunnels = TunnelKit.PlanAll(route, def);
        float length = route.Length;
        bool closed = route.Closed;
        gates ??= Array.Empty<CheckpointGateInfo>();

        float WrapDelta(float a, float b)
        {
            float d = a - b;
            if (closed)
            {
                if (d > length * 0.5f) d -= length;
                else if (d < -length * 0.5f) d += length;
            }
            return d;
        }

        bool Blocked(float s, float gateClearance, float tunnelClearance)
        {
            float wrapped = route.WrapS(s);
            for (int i = 0; i < gates.Count; i++)
            {
                float gs = gates[i].S;
                if (Mathf.Abs(WrapDelta(wrapped, gs)) < gateClearance) return true;
            }
            if (def.IsEndless && wrapped < 26f) return true;
            for (int i = 0; i < tunnels.Count; i++)
            {
                TunnelInfo t = tunnels[i];
                if (wrapped >= t.S0 - tunnelClearance && wrapped <= t.S1 + tunnelClearance) return true;
            }
            return false;
        }

        float SafeS(float s, float gateClearance, float tunnelClearance, out bool ok)
        {
            float[] shifts = { 0f, 22f, -22f, 39f, -39f, 58f, -58f };
            for (int i = 0; i < shifts.Length; i++)
            {
                float candidate = route.WrapS(s + shifts[i]);
                if (!Blocked(candidate, gateClearance, tunnelClearance))
                {
                    ok = true;
                    return candidate;
                }
            }
            ok = false;
            return route.WrapS(s);
        }

        // ── 双侧连续路标柱 / 弯道诱导标 / 里程牌 ───────────────────────────
        float postSpacing = 104f;
        int stations = Mathf.Max(8, Mathf.RoundToInt(length / postSpacing));
        float postStep = length / stations;
        int postIndex = 0;
        for (int i = 0; i < stations; i++)
        {
            for (int side = -1; side <= 1; side += 2)
            {
                float baseS = 68f + (i + (side > 0 ? 0.38f : 0f) + 0.14f * Jitter(def.Seed + i * 31 + side * 7)) * postStep;
                float s = SafeS(baseS, 15f, 8f, out bool ok);
                if (!ok) continue;
                ThemeBatches b = Batch(s);
                AddSignpost(
                    route, b, s, side, postIndex, def.Seed, postStep, postIndex % 9 == 0 || i % 11 == 5, out bool addedLabel);
                b.Posts++;
                totalPosts++;
                if (addedLabel) totalLabels++;
                postIndex++;
            }
        }

        // ── 全程均匀分布的立体广告牌 ────────────────────────────────────────
        // 保持旧版约每 100m 一块的路侧广告密度，同时用高模桁架/灯具替代平面牌；
        // 24km 赛道约 230 块，无尽模式按更长里程自适应增加。
        int targetBoards = Mathf.Clamp(Mathf.RoundToInt(length / (def.IsEndless ? 176f : 156f)), 48, 420);
        float boardStep = length / targetBoards;
        int boardIndex = 0;
        for (int i = 0; i < targetBoards; i++)
        {
            float baseS = 96f + (i + 0.43f * Jitter(def.Seed + i * 67) + 0.11f) * boardStep;
            float s = SafeS(baseS, 21f, 12f, out bool ok);
            if (!ok) continue;
            int side = (i & 1) == 0 ? -1 : 1;
            ThemeBatches b = Batch(s);
            AddBillboard(route, b, s, side, boardIndex, def.Seed, out bool addedLabel);
            b.Billboards++;
            totalBoards++;
            if (addedLabel) totalLabels++;
            boardIndex++;
        }

        // 极端情况下补位，保证每图不少于 45 块广告牌。
        int guard = 0;
        while (totalBoards < 48 && guard < 80)
        {
            float s = SafeS(120f + guard * boardStep * 0.93f, 18f, 10f, out bool ok);
            guard++;
            if (!ok) continue;
            ThemeBatches b = Batch(s);
            AddBillboard(route, b, s, guard % 2 == 0 ? 1 : -1, boardIndex++, def.Seed + guard * 13, out bool addedLabel);
            b.Billboards++;
            totalBoards++;
            if (addedLabel) totalLabels++;
        }

        var result = new List<Node3D>(ordered.Count);
        int totalTriangles = 0;
        foreach (ThemeBatches b in ordered)
        {
            ThemeStyle ts = b.Style;
            b.Body.Commit(b.Root, "RoadsideBodies", MeshBatch.VertexColorMaterial(0.72f, 0.10f), false);
            b.Metal.Commit(b.Root, "RoadsideSteel", MeshBatch.VertexColorMaterial(0.30f, 0.74f), false);
            b.Wood.Commit(b.Root, "RoadsideTimber", MeshBatch.VertexColorMaterial(0.88f, 0.02f), false);
            b.GlowA.Commit(b.Root, "RoadsideWarmReflectors", MeshBatch.EmissiveMaterial(new Color("#efb566"), 1.05f), false);
            b.GlowB.Commit(b.Root, "RoadsideCoolReflectors", MeshBatch.EmissiveMaterial(new Color("#c7d7dd"), 0.92f), false);
            b.Warm.Commit(b.Root, "RoadsideWarmLights", MeshBatch.EmissiveMaterial(new Color("#ffe3b0"), 3.0f), false);
            int tris = RuntimeAssets.CountTriangles(b.Root);
            totalTriangles += tris;
            GD.Print($"[RoadsideKit] theme={b.Theme} posts={b.Posts} billboards={b.Billboards} tris={tris:N0}");
            result.Add(b.Root);
        }
        GD.Print($"[RoadsideKit] track={def.Id} totalPosts={totalPosts} totalBillboards={totalBoards} " +
                 $"labels={totalLabels} totalTris={totalTriangles:N0}");
        return result;
    }

    private static void AddSignpost(
        TrackRoute route,
        ThemeBatches b,
        float s,
        int side,
        int index,
        int seed,
        float spacing,
        bool allowLabel,
        out bool addedLabel)
    {
        addedLabel = false;
        float wrapped = route.WrapS(s);
        int idx = Mathf.Clamp(Mathf.RoundToInt(wrapped / route.Ds), 0, route.Samples.Length - 1);
        RouteSample smp = route.Samples[idx];
        Vector3 right = smp.Right;
        Vector3 tan = smp.Tan;
        Vector3 outward = right * side;
        // 让出外侧飞坡占用的 ±5.05m 车道带，路标柱固定在坡体外侧 0.6m 以上。
        float latDist = route.HalfWidth + 5.65f + 0.18f * Jitter(seed + index * 41 + side * 3);
        Vector3 basePos = smp.Pos + outward * latDist;
        basePos.Y = smp.Pos.Y - 0.05f;
        Vector3 normal = (-tan - outward * 0.10f).Normalized();
        float yaw = Mathf.Atan2(normal.X, normal.Z);
        Vector3 across = new(Mathf.Cos(yaw), 0f, -Mathf.Sin(yaw));
        float height = b.Theme switch
        {
            TrackTheme.City => 3.05f,
            TrackTheme.Alpine => 2.92f,
            TrackTheme.Dune => 2.76f,
            TrackTheme.Redwood => 2.68f,
            _ => 2.85f,
        };
        Color darkMetal = b.Theme switch
        {
            TrackTheme.Dune => new Color("#66402f"),
            TrackTheme.Redwood => new Color("#4f4134"),
            TrackTheme.City => new Color("#516b8d"),
            _ => new Color("#526b81"),
        };
        Color lightMetal = darkMetal.Lightened(0.28f);
        Color plaqueBg = b.Theme switch
        {
            TrackTheme.Dune => new Color("#40221a"),
            TrackTheme.Redwood => new Color("#281a12"),
            TrackTheme.City => new Color("#09111e"),
            _ => new Color("#101e2e"),
        };
        Color glowPrimary = new Color("#efb566");
        Color glowSecondary = new Color("#c7d7dd");

        // 倒角混凝土基础 + 钢法兰 + 四颗六角螺栓，底座埋入地形以下，避免坡面悬空。
        AddBeam(b.Body, basePos + Vector3.Down * 1.15f, basePos + Vector3.Up * 0.16f, normal,
            0.62f, 0.62f, new Color("#333b45").Lerp(plaqueBg, 0.25f), 0.22f);
        AddBeam(b.Metal, basePos + Vector3.Up * 0.16f, basePos + Vector3.Up * 0.24f, normal,
            0.52f, 0.52f, lightMetal.Darkened(0.18f), 0.25f);
        for (int bx = -1; bx <= 1; bx += 2)
        for (int bz = -1; bz <= 1; bz += 2)
        {
            Vector3 bp = basePos + across * (bx * 0.185f) + normal * (bz * 0.185f) + Vector3.Up * 0.255f;
            AddBolt(b.Metal, bp, Vector3.Up, 0.050f, 0.045f, lightMetal.Lightened(0.16f));
        }

        Vector3 postBottom = basePos + Vector3.Up * 0.24f;
        Vector3 postTop = basePos + Vector3.Up * height;
        if (b.Theme == TrackTheme.City)
        {
            b.Metal.Cylinder(postBottom, 0.105f, 0.088f, height - 0.24f, 12, darkMetal, 0f, true);
            b.Metal.Cylinder(postBottom + Vector3.Up * 0.10f, 0.155f, 0.155f, 0.15f, 12, lightMetal, 0f, true);
            b.Metal.Cylinder(postTop - Vector3.Up * 0.08f, 0.142f, 0.11f, 0.18f, 12, lightMetal, 0f, true);
            b.GlowA.Cylinder(postTop + Vector3.Up * 0.11f, 0.082f, 0.082f, 0.12f, 12, Colors.White, 0f, true);
            AddBeam(b.Metal, postBottom + Vector3.Up * 0.72f, postBottom + Vector3.Up * 0.82f, normal,
                0.36f, 0.36f, lightMetal, 0.24f);
            AddBolt(b.Metal, postBottom + Vector3.Up * 0.77f + normal * 0.19f, normal, 0.052f, 0.05f, Colors.White);
        }
        else if (b.Theme == TrackTheme.Redwood)
        {
            AddBeam(b.Wood, postBottom, postTop, normal, 0.19f, 0.19f, new Color("#67482f"), 0.22f);
            for (int k = 0; k < 3; k++)
            {
                float y = 0.58f + k * 0.78f;
                AddBeam(b.Metal, basePos + Vector3.Up * (y - 0.045f), basePos + Vector3.Up * (y + 0.045f), normal,
                    0.25f, 0.25f, darkMetal, 0.25f);
                AddBolt(b.Metal, basePos + Vector3.Up * y + normal * 0.135f, normal, 0.042f, 0.042f, lightMetal);
            }
            AddBeam(b.Metal, postTop - Vector3.Up * 0.11f, postTop + Vector3.Up * 0.08f, normal,
                0.28f, 0.28f, lightMetal, 0.26f);
        }
        else
        {
            AddIBeam(b.Metal, postBottom, postTop, normal, 0.20f, 0.17f, 0.095f, darkMetal);
            for (int k = 0; k < 2; k++)
            {
                float y = 0.68f + k * 0.58f;
                AddBeam(b.Metal, basePos + Vector3.Up * (y - 0.055f), basePos + Vector3.Up * (y + 0.055f), normal,
                    0.29f, 0.27f, lightMetal.Darkened(0.05f), 0.25f);
                AddBolt(b.Metal, basePos + Vector3.Up * y + normal * 0.145f, normal, 0.044f, 0.042f, Colors.White.Darkened(0.18f));
            }
            AddBeam(b.Metal, postTop - Vector3.Up * 0.09f, postTop + Vector3.Up * 0.10f, normal,
                0.30f, 0.29f, lightMetal, 0.27f);
        }

        // 柱身反光标识块和主题色环。
        for (int k = 0; k < 3; k++)
        {
            float y = 0.92f + k * 0.26f;
            float h = k == 1 ? 0.10f : 0.075f;
            Color c = k == 1 ? glowSecondary : glowPrimary;
            if (k == 1 && b.Theme != TrackTheme.City)
                b.Body.Box(basePos + Vector3.Up * y + normal * 0.115f, new Vector3(0.21f, 0.10f, 0.06f), plaqueBg, yaw);
            b.GlowA.Box(basePos + Vector3.Up * y + normal * 0.128f, new Vector3(0.17f, h, 0.045f),
                c == glowSecondary ? new Color(0.92f, 0.92f, 0.92f) : Colors.White, yaw);
            if (k == 1)
            {
                b.GlowB.Box(basePos + Vector3.Up * y + normal * 0.14f, new Vector3(0.13f, 0.07f, 0.035f),
                    Colors.White, yaw);
            }
        }

        bool bendSign = route.MaxCurvatureAhead(wrapped, 38f, 8) > 0.0042f && index % 2 == 0;
        float boardY = height + 0.25f;
        Vector3 boardCenter = basePos + Vector3.Up * boardY + normal * 0.16f;
        float boardW = bendSign ? 1.34f : 0.72f;
        float boardH = bendSign ? 0.76f : 0.92f;

        // 牌面采用加厚背板 + 四边倒角钢框 + 双层内衬，非单片方盒。
        AddBeam(b.Body, boardCenter - across * (boardW * 0.5f), boardCenter + across * (boardW * 0.5f), normal,
            boardH * 0.92f, 0.10f, plaqueBg, 0.18f);
        // AddBeam 的宽沿环向、深沿法线；这里横向牌面用垂直/水平四梁围出厚度。
        AddBeam(b.Metal,
            boardCenter - across * (boardW * 0.5f + 0.07f) + Vector3.Up * (boardH * 0.5f + 0.06f),
            boardCenter + across * (boardW * 0.5f + 0.07f) + Vector3.Up * (boardH * 0.5f + 0.06f),
            normal, 0.095f, 0.22f, lightMetal, 0.28f);
        AddBeam(b.Metal,
            boardCenter - across * (boardW * 0.5f + 0.07f) - Vector3.Up * (boardH * 0.5f + 0.06f),
            boardCenter + across * (boardW * 0.5f + 0.07f) - Vector3.Up * (boardH * 0.5f + 0.06f),
            normal, 0.095f, 0.22f, lightMetal, 0.28f);
        AddBeam(b.Metal,
            boardCenter - across * (boardW * 0.5f + 0.07f) - Vector3.Up * (boardH * 0.5f + 0.02f),
            boardCenter - across * (boardW * 0.5f + 0.07f) + Vector3.Up * (boardH * 0.5f + 0.02f),
            normal, 0.10f, 0.22f, lightMetal, 0.28f);
        AddBeam(b.Metal,
            boardCenter + across * (boardW * 0.5f + 0.07f) - Vector3.Up * (boardH * 0.5f + 0.02f),
            boardCenter + across * (boardW * 0.5f + 0.07f) + Vector3.Up * (boardH * 0.5f + 0.02f),
            normal, 0.10f, 0.22f, lightMetal, 0.28f);
        b.Body.Box(boardCenter + normal * 0.065f, new Vector3(boardW - 0.10f, boardH - 0.10f, 0.055f),
            plaqueBg.Lightened(0.08f), yaw);
        b.GlowA.Box(boardCenter + normal * 0.102f + Vector3.Up * (boardH * 0.5f - 0.075f),
            new Vector3(boardW - 0.22f, 0.045f, 0.035f), Colors.White, yaw);
        b.GlowB.Box(boardCenter + normal * 0.102f - Vector3.Up * (boardH * 0.5f - 0.075f),
            new Vector3(boardW - 0.22f, 0.038f, 0.035f), Colors.White, yaw);

        AddBeam(b.Metal,
            boardCenter - Vector3.Up * (boardH * 0.5f - 0.02f) - normal * 0.02f,
            boardCenter - Vector3.Up * (0.16f) - normal * 0.02f,
            across, 0.065f, 0.076f, lightMetal.Darkened(0.15f), 0.3f);
        for (int k = 0; k < 2; k++)
        {
            Vector3 clampPos = boardCenter - Vector3.Up * (0.20f + k * 0.26f) - normal * 0.07f;
            AddBeam(b.Metal, clampPos - across * 0.14f, clampPos + across * 0.14f, normal,
                0.075f, 0.085f, lightMetal, 0.28f);
            AddBolt(b.Metal, clampPos + normal * 0.07f, normal, 0.038f, 0.04f, Colors.White.Darkened(0.15f));
        }

        if (bendSign)
        {
            float sAhead = route.WrapS(wrapped + 7f);
            Vector3 tanAhead = route.SampleTangent(sAhead);
            float signedTurn = tan.Z * tanAhead.X - tan.X * tanAhead.Z;
            float arrowSign = signedTurn >= 0f ? 1f : -1f;
            for (int k = -1; k <= 1; k++)
            {
                Vector3 c = boardCenter + normal * 0.125f + Vector3.Up * (k * 0.205f);
                Vector3 tip = c + across * (-arrowSign * 0.19f);
                Vector3 left = c + across * (arrowSign * 0.17f) + Vector3.Up * 0.135f;
                Vector3 rightWing = c + across * (arrowSign * 0.17f) - Vector3.Up * 0.135f;
                AddBeam(b.GlowA, left, tip, normal, 0.080f, 0.042f, Colors.White, 0.35f);
                AddBeam(b.GlowA, rightWing, tip, normal, 0.080f, 0.042f, Colors.White, 0.35f);
            }
        }
        else
        {
            // 里程牌：三道信息条 + 菱形凸起 + 主题色识别块。
            for (int k = 0; k < 3; k++)
            {
                float w = k == 0 ? 0.40f : k == 1 ? 0.46f : 0.30f;
                Color c = k == 1 ? glowPrimary : new Color(0.78f, 0.82f, 0.86f);
                b.Body.Box(boardCenter + normal * 0.105f + Vector3.Up * (0.19f - k * 0.19f),
                    new Vector3(w, 0.062f, 0.035f), c, yaw);
            }
            Vector3 diamond = boardCenter + normal * 0.112f + Vector3.Up * 0.01f;
            b.GlowB.Box(diamond, new Vector3(0.12f, 0.12f, 0.035f), Colors.White, yaw + Mathf.Pi * 0.25f);
            if (b.Theme == TrackTheme.Alpine)
            {
                AddBeam(b.Metal, boardCenter + Vector3.Up * (boardH * 0.5f + 0.1f),
                    boardCenter + Vector3.Up * (boardH * 0.5f + 0.37f), normal, 0.17f, 0.17f, lightMetal, 0.4f);
                AddBeam(b.Body, boardCenter + Vector3.Up * (boardH * 0.5f + 0.25f), boardCenter + Vector3.Up * (boardH * 0.5f + 0.35f),
                    normal, 0.40f, 0.12f, new Color("#e8eff7"), 0.32f);
            }
            else if (b.Theme == TrackTheme.Dune)
            {
                AddBeam(b.Body, boardCenter + Vector3.Up * (boardH * 0.5f + 0.13f) - across * 0.18f,
                    boardCenter + Vector3.Up * (boardH * 0.5f + 0.30f), normal, 0.25f, 0.12f,
                    new Color("#9d583b"), 0.32f);
                AddBeam(b.Body, boardCenter + Vector3.Up * (boardH * 0.5f + 0.13f) + across * 0.18f,
                    boardCenter + Vector3.Up * (boardH * 0.5f + 0.30f), normal, 0.25f, 0.12f,
                    new Color("#9d583b"), 0.32f);
            }
            else if (b.Theme == TrackTheme.City)
            {
                b.GlowB.Box(boardCenter + normal * 0.115f + Vector3.Up * (boardH * 0.5f + 0.20f),
                    new Vector3(0.42f, 0.045f, 0.035f), Colors.White, yaw);
            }
        }

        if (allowLabel)
        {
            var label = new Label3D
            {
                Name = $"RoadsideKm_{index:000}",
                Text = $"{wrapped / 1000f:00.0} KM",
                Font = AppFonts.Numeric,
                FontSize = bendSign ? 28 : 38,
                PixelSize = bendSign ? 0.0062f : 0.0074f,
                Modulate = glowPrimary.Lerp(Colors.White, 0.55f),
                OutlineSize = 6,
                OutlineModulate = new Color(0.01f, 0.015f, 0.028f, 0.92f),
                Position = boardCenter + normal * 0.155f + Vector3.Up * -0.01f,
                Rotation = new Vector3(0f, yaw, 0f),
            };
            b.Root.AddChild(label);
            addedLabel = true;
        }
    }

    private static void AddBillboard(
        TrackRoute route,
        ThemeBatches b,
        float s,
        int side,
        int index,
        int seed,
        out bool addedLabel)
    {
        addedLabel = false;
        float wrapped = route.WrapS(s);
        int idx = Mathf.Clamp(Mathf.RoundToInt(wrapped / route.Ds), 0, route.Samples.Length - 1);
        RouteSample smp = route.Samples[idx];
        Vector3 right = smp.Right;
        Vector3 tan = smp.Tan;
        Vector3 outward = right * side;
        float latDist = route.HalfWidth + 6.75f + 1.85f * Jitter(seed + index * 73 + side * 11);
        Vector3 basePos = smp.Pos + outward * latDist;
        basePos.Y = smp.Pos.Y - 0.07f;
        Vector3 normal = (-tan - outward * 0.16f).Normalized();
        float yaw = Mathf.Atan2(normal.X, normal.Z);
        Vector3 across = new(Mathf.Cos(yaw), 0f, -Mathf.Sin(yaw));
        float panelW = 7.15f + 0.55f * Jitter(seed + index * 19);
        float panelH = 2.45f + 0.25f * Jitter(seed + index * 29);
        float mountH = 5.35f + 0.55f * Jitter(seed + index * 43);
        float thick = 0.28f;
        Vector3 center = basePos + Vector3.Up * mountH + normal * 0.22f;

        Color panelBg = b.Theme switch
        {
            TrackTheme.Redwood => new Color("#21150f"),
            TrackTheme.Dune => new Color("#321d17"),
            TrackTheme.City => new Color("#080f1d"),
            _ => new Color("#0d1927"),
        };
        Color frameColor = b.Theme switch
        {
            TrackTheme.Redwood => new Color("#82603e"),
            TrackTheme.Dune => new Color("#8d583e"),
            TrackTheme.City => new Color("#59789b"),
            _ => new Color("#7894ae"),
        };
        Color frameDark = frameColor.Darkened(0.35f);
        Color accent = AccentPalette[(index + seed) % AccentPalette.Length];
        if (b.Theme == TrackTheme.City) accent = index % 2 == 0 ? new Color("#c98b55") : new Color("#789ba6");
        else if (b.Theme == TrackTheme.Dune && index % 2 == 0) accent = new Color("#ffb067");
        else if (b.Theme == TrackTheme.Alpine && index % 3 == 0) accent = new Color("#bfe7ff");
        Color frameBatchColor = frameColor;

        // 主板体：加厚倒角边框 + 双层牌面 + 四角连接节点。
        AddBeam(b.Body, center - across * panelW * 0.5f, center + across * panelW * 0.5f, normal,
            panelH, thick, panelBg, 0.08f);
        Vector3 top = center + Vector3.Up * (panelH * 0.5f);
        Vector3 bottom = center - Vector3.Up * (panelH * 0.5f);
        Vector3 left = center - across * (panelW * 0.5f);
        Vector3 rightEdge = center + across * (panelW * 0.5f);
        AddBeam(b.Metal, top - across * (panelW * 0.5f + 0.10f), top + across * (panelW * 0.5f + 0.10f),
            normal, 0.24f, 0.48f, frameBatchColor, 0.26f);
        AddBeam(b.Metal, bottom - across * (panelW * 0.5f + 0.10f), bottom + across * (panelW * 0.5f + 0.10f),
            normal, 0.24f, 0.48f, frameBatchColor, 0.26f);
        AddBeam(b.Metal, left - Vector3.Up * (panelH * 0.5f + 0.07f), left + Vector3.Up * (panelH * 0.5f + 0.07f),
            normal, 0.23f, 0.48f, frameBatchColor, 0.26f);
        AddBeam(b.Metal, rightEdge - Vector3.Up * (panelH * 0.5f + 0.07f), rightEdge + Vector3.Up * (panelH * 0.5f + 0.07f),
            normal, 0.23f, 0.48f, frameBatchColor, 0.26f);
        b.Body.Box(center + normal * 0.155f, new Vector3(panelW - 0.34f, panelH - 0.32f, 0.075f),
            panelBg.Lightened(0.06f), yaw);
        b.Body.Box(center + normal * 0.205f + Vector3.Up * 0.34f, new Vector3(panelW - 0.85f, 0.44f, 0.055f),
            accent.Darkened(0.57f), yaw);
        b.GlowA.Box(center + normal * 0.25f + Vector3.Up * (panelH * 0.5f - 0.22f),
            new Vector3(panelW - 0.62f, 0.055f, 0.038f), Colors.White, yaw);
        b.GlowB.Box(center + normal * 0.25f - Vector3.Up * (panelH * 0.5f - 0.22f),
            new Vector3(panelW - 0.62f, 0.045f, 0.038f), Colors.White, yaw);
        for (int cx = -1; cx <= 1; cx += 2)
        for (int cy = -1; cy <= 1; cy += 2)
        {
            Vector3 corner = center + across * (cx * (panelW * 0.5f - 0.11f)) + Vector3.Up * (cy * (panelH * 0.5f - 0.11f))
                             + normal * 0.24f;
            AddBolt(b.Metal, corner, normal, 0.072f, 0.07f, frameColor.Lightened(0.25f));
        }
        // 前脸主题装饰：斜切色带和两端箭头块。
        for (int sideEdge = -1; sideEdge <= 1; sideEdge += 2)
        {
            Vector3 e = center + across * (sideEdge * (panelW * 0.5f - 0.63f)) + normal * 0.255f + Vector3.Up * 0.26f;
            AddBeam(b.Body, e - across * 0.20f - Vector3.Up * 0.28f, e + across * 0.20f + Vector3.Up * 0.28f,
                normal, 0.10f, 0.045f, accent.Lightened(0.1f), 0.34f);
            AddBeam(b.Body, e - across * 0.20f + Vector3.Up * 0.28f, e + across * 0.20f - Vector3.Up * 0.28f,
                normal, 0.10f, 0.045f, accent.Darkened(0.12f), 0.34f);
        }

        // 后方桁架背框：双立柱 + 上下弦 + 交叉斜撑，具有真实进深。
        float backZ = thick * 0.5f + 0.34f;
        float trussW = panelW * 0.72f;
        float trussH = panelH * 0.72f;
        for (int sx = -1; sx <= 1; sx += 2)
        {
            Vector3 cPost = center + across * (sx * trussW * 0.5f) - normal * backZ;
            AddBeam(b.Metal, cPost - Vector3.Up * (trussH * 0.5f), cPost + Vector3.Up * (trussH * 0.5f),
                normal, 0.16f, 0.22f, frameDark.Lerp(frameColor, 0.42f), 0.28f);
        }
        for (int sy = -1; sy <= 1; sy += 2)
        {
            Vector3 cChord = center + Vector3.Up * (sy * trussH * 0.5f) - normal * backZ;
            AddBeam(b.Metal, cChord - across * (trussW * 0.5f + 0.06f), cChord + across * (trussW * 0.5f + 0.06f),
                normal, 0.15f, 0.20f, frameDark.Lerp(frameColor, 0.34f), 0.28f);
        }
        float diagStep = trussW / 3f;
        for (int d = 0; d < 3; d++)
        {
            float x0 = -trussW * 0.5f + d * diagStep;
            float x1 = x0 + diagStep;
            float ySign = (d & 1) == 0 ? 1f : -1f;
            Vector3 a = center + across * x0 + Vector3.Up * (ySign * trussH * 0.5f) - normal * (backZ + 0.02f);
            Vector3 c = center + across * x1 + Vector3.Up * (-ySign * trussH * 0.5f) - normal * (backZ + 0.02f);
            AddBeam(b.Metal, a, c, normal, 0.085f, 0.12f, frameDark.Lightened(0.08f), 0.3f);
        }
        for (int h = -1; h <= 1; h += 2)
        {
            Vector3 linkA = center + across * (h * panelW * 0.37f) - normal * (thick * 0.5f + 0.03f);
            Vector3 linkB = linkA - normal * 0.40f;
            AddBeam(b.Metal, linkA + Vector3.Up * (panelH * 0.31f), linkB + Vector3.Up * (panelH * 0.31f),
                Vector3.Up, 0.11f, 0.12f, frameColor, 0.28f);
            AddBeam(b.Metal, linkA - Vector3.Up * (panelH * 0.31f), linkB - Vector3.Up * (panelH * 0.31f),
                Vector3.Up, 0.11f, 0.12f, frameColor, 0.28f);
        }

        // 双主立柱、混凝土基础、法兰、螺栓与斜向落地撑。
        int columnUsesWood = b.Theme == TrackTheme.Redwood ? 1 : 0;
        for (int sx = -1; sx <= 1; sx += 2)
        {
            Vector3 colBase = basePos + across * (sx * panelW * 0.31f);
            Vector3 colTop = colBase + Vector3.Up * (mountH + panelH * 0.56f);
            AddBeam(b.Body, colBase + Vector3.Down * 1.45f, colBase + Vector3.Up * 0.18f, normal,
                0.84f, 0.80f, new Color("#333942").Lerp(panelBg, 0.22f), 0.20f);
            AddBeam(b.Metal, colBase + Vector3.Up * 0.18f, colBase + Vector3.Up * 0.28f, normal,
                0.67f, 0.64f, frameColor.Darkened(0.18f), 0.24f);
            for (int bx = -1; bx <= 1; bx += 2)
            for (int bz = -1; bz <= 1; bz += 2)
            {
                Vector3 bp = colBase + across * (bx * 0.255f) + normal * (bz * 0.245f) + Vector3.Up * 0.295f;
                AddBolt(b.Metal, bp, Vector3.Up, 0.060f, 0.05f, frameColor.Lightened(0.28f));
            }
            if (columnUsesWood == 1)
            {
                AddBeam(b.Wood, colBase + Vector3.Up * 0.28f, colTop, normal, 0.27f, 0.25f,
                    new Color("#6a4a32"), 0.20f);
                for (int band = 0; band < 4; band++)
                {
                    float yy = 1.0f + band * 1.48f;
                    AddBeam(b.Metal, colBase + Vector3.Up * (yy - 0.06f), colBase + Vector3.Up * (yy + 0.06f),
                        normal, 0.34f, 0.32f, frameColor.Darkened(0.1f), 0.25f);
                }
            }
            else
            {
                AddIBeam(b.Metal, colBase + Vector3.Up * 0.28f, colTop, normal, 0.27f, 0.23f, 0.12f,
                    frameColor.Lerp(frameDark, 0.28f));
                for (int band = 0; band < 3; band++)
                {
                    float yy = 1.25f + band * 1.75f;
                    AddBeam(b.Metal, colBase + Vector3.Up * (yy - 0.065f), colBase + Vector3.Up * (yy + 0.065f),
                        normal, 0.37f, 0.34f, frameColor.Darkened(0.08f), 0.25f);
                    AddBolt(b.Metal, colBase + Vector3.Up * yy + normal * 0.18f, normal, 0.045f, 0.045f, Colors.White.Darkened(0.2f));
                }
            }
            Vector3 kickStart = colBase + across * (sx * 1.55f) + Vector3.Up * 0.12f;
            Vector3 kickEnd = colBase + Vector3.Up * (mountH * 0.74f) - normal * 0.08f;
            AddBeam(b.Metal, kickStart, kickEnd, normal, 0.17f, 0.17f, frameColor.Darkened(0.12f), 0.30f);
            AddBeam(b.Body, kickStart + Vector3.Down * 0.90f, kickStart + Vector3.Up * 0.10f, normal,
                0.58f, 0.58f, new Color("#323840").Lerp(panelBg, 0.2f), 0.22f);
        }

        // 顶部检修平台、三个射灯支架与遮光罩。
        Vector3 catwalk = center + Vector3.Up * (panelH * 0.5f + 0.34f) - normal * 0.48f;
        AddBeam(b.Metal, catwalk - across * (panelW * 0.53f), catwalk + across * (panelW * 0.53f),
            normal, 0.11f, 0.62f, frameDark.Lightened(0.12f), 0.24f);
        for (int g = 0; g < 11; g++)
        {
            float gx = Mathf.Lerp(-panelW * 0.47f, panelW * 0.47f, g / 10f);
            AddBeam(b.Metal, catwalk + across * gx + normal * 0.27f, catwalk + across * gx - normal * 0.27f,
                Vector3.Up, 0.045f, 0.055f, frameColor.Darkened(0.16f), 0.34f);
        }
        for (int l = 0; l < 3; l++)
        {
            float lx = (l - 1) * panelW * 0.31f;
            Vector3 lampBase = center + across * lx + Vector3.Up * (panelH * 0.5f + 0.64f) - normal * 0.08f;
            AddBeam(b.Metal, lampBase - Vector3.Up * 0.28f, lampBase + Vector3.Up * 0.08f, normal,
                0.12f, 0.12f, frameColor, 0.30f);
            Vector3 housing = lampBase + normal * 0.22f;
            AddBeam(b.Metal, housing - normal * 0.16f, housing + normal * 0.16f, Vector3.Up,
                0.36f, 0.28f, frameColor.Darkened(0.22f), 0.28f);
            b.Warm.Box(housing + normal * 0.185f + Vector3.Down * 0.04f, new Vector3(0.26f, 0.16f, 0.045f),
                Colors.White, yaw);
            AddBeam(b.Metal, housing + normal * 0.08f, housing + normal * 0.30f + Vector3.Up * 0.10f,
                across, 0.34f, 0.055f, frameColor.Darkened(0.30f), 0.34f);
        }

        // 检修梯：双轨 + 连续横档。
        float ladderSide = panelW * 0.5f + 0.46f;
        for (int rail = -1; rail <= 1; rail += 2)
        {
            Vector3 r0 = basePos + across * (ladderSide + rail * 0.18f) - normal * 0.58f + Vector3.Up * 0.05f;
            Vector3 r1 = r0 + Vector3.Up * (mountH + panelH * 0.57f);
            AddBeam(b.Metal, r0, r1, normal, 0.060f, 0.070f, frameColor.Lightened(0.08f), 0.33f);
        }
        int rungCount = Mathf.FloorToInt((mountH + panelH * 0.50f) / 0.40f);
        for (int r = 1; r <= rungCount; r++)
        {
            Vector3 rc = basePos + across * ladderSide - normal * 0.58f + Vector3.Up * (0.18f + r * 0.40f);
            AddBeam(b.Metal, rc - across * 0.19f, rc + across * 0.19f, normal, 0.042f, 0.042f,
                frameColor.Darkened(0.06f), 0.36f);
        }

        // 背后接线盒与两条自然下垂电缆。
        Vector3 junction = basePos + across * (-panelW * 0.30f) - normal * 0.36f + Vector3.Up * 1.32f;
        b.Body.Box(junction, new Vector3(0.46f, 0.58f, 0.24f), panelBg.Lightened(0.14f), yaw);
        b.GlowA.Box(junction + normal * (-0.135f) + Vector3.Up * 0.16f, new Vector3(0.20f, 0.045f, 0.035f), Colors.White, yaw);
        for (int cable = 0; cable < 2; cable++)
        {
            Vector3 cStart = center + across * ((cable == 0 ? 1f : -1f) * panelW * 0.22f) - normal * (backZ + 0.04f) - Vector3.Up * (panelH * 0.42f);
            Vector3 cEnd = junction + Vector3.Up * (cable == 0 ? 0.20f : -0.08f);
            Vector3 prev = cStart;
            for (int seg = 1; seg <= 5; seg++)
            {
                float t = seg / 5f;
                Vector3 point = cStart.Lerp(cEnd, t) + Vector3.Down * (MathF.Sin(t * MathF.PI) * (0.26f + cable * 0.10f));
                AddBeam(b.Body, prev, point, normal, 0.032f, 0.032f, new Color("#11151d"), 0.42f);
                prev = point;
            }
        }

        // 真实文本牌面与副标。
        string title = Brands[(index + seed) % Brands.Length];
        string subtitle = SubLines[(index * 3 + seed) % SubLines.Length];
        int titleSize = 118;
        Font display = AppFonts.Display;
        Vector2 measured = display.GetStringSize(title, HorizontalAlignment.Left, -1f, titleSize);
        float pixel = Mathf.Min(0.0118f, (panelW - 2.15f) / Mathf.Max(1f, measured.X));
        var titleLabel = new Label3D
        {
            Name = $"BillboardTitle_{index:000}",
            Text = title,
            Font = display,
            FontSize = titleSize,
            PixelSize = pixel,
            Modulate = accent.Lerp(Colors.White, 0.65f),
            OutlineSize = 16,
            OutlineModulate = new Color(0.008f, 0.012f, 0.024f, 0.96f),
            Position = center + normal * 0.30f + Vector3.Up * 0.26f,
            Rotation = new Vector3(0f, yaw, 0f),
        };
        b.Root.AddChild(titleLabel);
        var subLabel = new Label3D
        {
            Name = $"BillboardSub_{index:000}",
            Text = subtitle,
            Font = AppFonts.SansBold,
            FontSize = 46,
            PixelSize = 0.0095f,
            Modulate = accent.Lightened(0.14f),
            OutlineSize = 8,
            OutlineModulate = new Color(0.008f, 0.012f, 0.024f, 0.94f),
            Position = center + normal * 0.295f - Vector3.Up * 0.54f,
            Rotation = new Vector3(0f, yaw, 0f),
        };
        b.Root.AddChild(subLabel);
        addedLabel = true;
    }

    private static void AddIBeam(
        MeshBatch batch,
        Vector3 a,
        Vector3 b,
        Vector3 planeNormal,
        float depth,
        float flangeWidth,
        float webWidth,
        Color color)
    {
        Vector3 dir = b - a;
        float len = dir.Length();
        if (len < 1e-4f) return;
        dir /= len;
        Vector3 v = planeNormal - dir * planeNormal.Dot(dir);
        if (v.LengthSquared() < 1e-6f) v = Mathf.Abs(dir.Y) < 0.88f ? Vector3.Up : Vector3.Back;
        v = v.Normalized();
        Vector3 u = v.Cross(dir).Normalized();
        AddBeam(batch, a, b, v, webWidth, depth, color, 0.22f);
        float off = flangeWidth * 0.5f - webWidth * 0.38f;
        AddBeam(batch, a + u * off, b + u * off, v, flangeWidth * 0.30f, depth + 0.035f, color.Lightened(0.04f), 0.26f);
        AddBeam(batch, a - u * off, b - u * off, v, flangeWidth * 0.30f, depth + 0.035f, color.Darkened(0.04f), 0.26f);
    }

    private static void AddBeam(
        MeshBatch batch,
        Vector3 a,
        Vector3 c,
        Vector3 planeNormal,
        float width,
        float depth,
        Color color,
        float chamferRatio = 0.24f)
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
            Vector3 off = u * us[i] + v * vs[i];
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

    private static void AddBolt(MeshBatch batch, Vector3 center, Vector3 normal, float radius, float depth, Color color)
    {
        Vector3 n = normal.Normalized();
        Vector3 up = Mathf.Abs(n.Y) < 0.86f ? Vector3.Up : Vector3.Forward;
        Vector3 u = n.Cross(up).Normalized();
        Vector3 v = n.Cross(u).Normalized();
        const int sides = 8;
        Vector3 front = center + n * depth * 0.5f;
        Vector3 back = center - n * depth * 0.5f;
        for (int i = 0; i < sides; i++)
        {
            float a0 = Tau * i / sides;
            float a1 = Tau * (i + 1) / sides;
            Vector3 d0 = u * MathF.Cos(a0) + v * MathF.Sin(a0);
            Vector3 d1 = u * MathF.Cos(a1) + v * MathF.Sin(a1);
            Vector3 f0 = front + d0 * radius;
            Vector3 f1 = front + d1 * radius;
            Vector3 b0 = back + d0 * radius;
            Vector3 b1 = back + d1 * radius;
            batch.Quad(b0, b1, f1, f0, color.Darkened(0.16f), (d0 + d1).Normalized());
            batch.Tri(front, f0, f1, color.Lightened(0.12f), n);
        }
    }

    private static float Jitter(int seed)
    {
        unchecked
        {
            uint x = (uint)seed * 747796405u + 2891336453u;
            x = ((x >> ((int)(x >> 28) + 4)) ^ x) * 277803737u;
            x = (x >> 22) ^ x;
            float a = (x & 0xFFFFFFu) / 16777215f;
            x ^= x << 13;
            x ^= x >> 17;
            x ^= x << 5;
            float b = (x & 0xFFFFFFu) / 16777215f;
            return a * 2f - 1f + (b - 0.5f) * 0.28f;
        }
    }
}
