using Godot;
using System;
using System.Collections.Generic;

namespace ApexOverflowNative;

public sealed class TunnelInfo
{
    public float S0;
    public float S1;
    public string Name = "";
    public TrackTheme Theme;
    public int Triangles;
    public float Clearance;
    public float HalfWidth;
}

/// <summary>
/// 原生高模穿山隧道：沿真实路线切线生成马蹄形衬砌、加厚岩壳、倒角钢拱肋、
/// 主题化洞门砌块、警示翼墙、管线、检修道、连续顶灯与真实点光源。
/// 内净宽始终大于护栏外侧，保证车辆与追尾镜头不会穿入或碰壁。
/// </summary>
public static class TunnelKit
{
    private const float Tau = MathF.PI * 2f;
    private const int ArchSegments = 44;
    private const float ShellStep = 1.25f;
    private const float WallSpring = 3.65f;
    private const float ArchRise = 4.95f;
    private const float ShellThickness = 1.25f;

    private sealed class Frame
    {
        public float S;
        public Vector3 Pos;
        public Vector3 Tan;
        public Vector3 Right;
    }

    private readonly struct Palette
    {
        public readonly Color Lining;
        public readonly Color LiningDark;
        public readonly Color Portal;
        public readonly Color PortalLight;
        public readonly Color Rock;
        public readonly Color Metal;
        public readonly Color Lamp;
        public readonly Color Accent;
        public readonly Color Curb;
        public readonly Color Pipe;

        public Palette(Color lining, Color liningDark, Color portal, Color portalLight, Color rock,
            Color metal, Color lamp, Color accent, Color curb, Color pipe)
        {
            Lining = lining;
            LiningDark = liningDark;
            Portal = portal;
            PortalLight = portalLight;
            Rock = rock;
            Metal = metal;
            Lamp = lamp;
            Accent = accent;
            Curb = curb;
            Pipe = pipe;
        }
    }

    public static List<TunnelInfo> PlanAll(TrackRoute route, TrackDef def)
    {
        var list = new List<TunnelInfo>();
        void Add(float s0, float length, string name, TrackTheme? themeOverride = null)
        {
            float start = route.WrapS(s0);
            float end = def.IsEndless ? Mathf.Min(route.Length - 40f, start + length) : start + length;
            if (end - start < 70f) return;
            TrackTheme theme = themeOverride ?? (def.IsEndless ? route.ThemeAt(start) : def.Theme);
            if (theme == TrackTheme.Endless) theme = TrackTheme.Alpine;
            list.Add(new TunnelInfo { S0 = start, S1 = end, Name = name, Theme = theme });
        }

        if (def.IsEndless)
        {
            for (int zone = 2; zone <= 6 && zone < route.ZoneThemes.Length; zone += 2)
            {
                if (route.ZoneThemes[zone] == TrackTheme.City) continue;
                float z0 = route.ZoneStart(zone), z1 = route.ZoneEnd(zone);
                float s0 = 0.5f * (z0 + z1) - 61f;
                if (s0 < z0 + 120f || s0 + 122f > z1 - 120f) continue;
                TrackTheme theme = route.ThemeAt(s0);
                if (theme == TrackTheme.Endless) theme = TrackTheme.Alpine;
                string label = theme switch
                {
                    TrackTheme.Redwood => $"章节 {zone + 1:00} · 红杉根隧",
                    TrackTheme.Dune => $"章节 {zone + 1:00} · 风蚀岩廊",
                    TrackTheme.City => $"章节 {zone + 1:00} · 云湾地下通道",
                    _ => $"章节 {zone + 1:00} · 冰川岩隧",
                };
                Add(s0, 122f, label, theme);
            }
            return list;
        }

        switch (def.Theme)
        {
            case TrackTheme.Alpine:
                Add(7350f, 132f, "冰川岩隧 · GLACIER ARCH");
                Add(18170f, 158f, "北坡隧道 · NORTH PASS");
                break;
            case TrackTheme.Redwood:
                Add(8120f, 128f, "红杉根隧 · REDWOOD ROOTWAY");
                break;
            case TrackTheme.Dune:
                Add(5180f, 142f, "风蚀岩廊 · WIND CARVED GALLERY");
                break;
            case TrackTheme.City:
                Add(6620f, 156f, "云湾地下通道 · CLOUD BAY UNDERPASS");
                break;
        }
        return list;
    }

    public static List<TunnelInfo> BuildAll(
        Node3D parent,
        TrackRoute route,
        TrackDef def,
        ThemeStyle style,
        Func<float, ThemeStyle>? styleAt = null)
    {
        List<TunnelInfo> plans = PlanAll(route, def);
        int totalTriangles = 0;
        for (int i = 0; i < plans.Count; i++)
        {
            TunnelInfo info = plans[i];
            ThemeStyle tunnelStyle = styleAt?.Invoke(info.S0) ?? (style.Theme == info.Theme ? style : GameData.Style(info.Theme));
            if (info.Theme != TrackTheme.Endless && tunnelStyle.Theme != info.Theme)
                tunnelStyle = GameData.Style(info.Theme);
            BuildOne(parent, route, info, tunnelStyle, i);
            totalTriangles += info.Triangles;
        }
        GD.Print($"[TunnelKit] tunnels={plans.Count} totalTris={totalTriangles:N0} routes={def.Id}");
        return plans;
    }

    private static void BuildOne(Node3D parent, TrackRoute route, TunnelInfo info, ThemeStyle style, int index)
    {
        Palette p = PaletteFor(info.Theme, style);
        float halfW = route.HalfWidth + 4.35f;
        float archHeight = WallSpring + ArchRise;
        info.HalfWidth = halfW;
        info.Clearance = archHeight;

        var root = new Node3D { Name = $"Tunnel_{index:00}_{info.Theme}" };
        parent.AddChild(root);
        var shell = new MeshBatch();
        var rock = new MeshBatch();
        var metal = new MeshBatch();
        var stone = new MeshBatch();
        var lamps = new MeshBatch();
        var accent = new MeshBatch();
        var curb = new MeshBatch();
        var pipes = new MeshBatch();

        List<Frame> frames = BuildFrames(route, info.S0, info.S1);
        BuildShell(shell, rock, frames, halfW, p, info.S0);
        BuildRibsAndServices(root, metal, lamps, accent, curb, pipes, frames, halfW, p, info.S0);
        BuildPortal(root, stone, metal, rock, lamps, accent, frames[0], halfW, p, info.Name, -1, index, style, info.Theme);
        BuildPortal(root, stone, metal, rock, lamps, accent, frames[^1], halfW, p, info.Name, 1, index + 17, style, info.Theme);

        shell.Commit(root, "TunnelLining", MeshBatch.VertexColorMaterial(0.82f, 0.04f), false);
        rock.Commit(root, "TunnelRockMass", MeshBatch.VertexColorMaterial(0.94f, 0f), false);
        stone.Commit(root, "TunnelPortalMasonry", MeshBatch.VertexColorMaterial(0.78f, 0.08f), false);
        metal.Commit(root, "TunnelSteelRibs", MeshBatch.VertexColorMaterial(0.30f, 0.74f), false);
        curb.Commit(root, "TunnelServiceWalk", MeshBatch.VertexColorMaterial(0.76f, 0.08f), false);
        pipes.Commit(root, "TunnelConduits", MeshBatch.VertexColorMaterial(0.34f, 0.62f), false);
        lamps.Commit(root, "TunnelLamps", MeshBatch.EmissiveMaterial(p.Lamp, 4.6f), false);
        accent.Commit(root, "TunnelGuideLights", MeshBatch.EmissiveMaterial(p.Accent, 4.2f), false);

        info.Triangles = RuntimeAssets.CountTriangles(root);
        GD.Print($"[Tunnel] theme={info.Theme} s={info.S0:0}-{info.S1:0} len={info.S1 - info.S0:0}m " +
                 $"clearance={archHeight:0.00}m halfSpan={halfW:0.00}m tris={info.Triangles:N0} name=\"{info.Name}\"");
    }

    private static Palette PaletteFor(TrackTheme theme, ThemeStyle st)
    {
        return theme switch
        {
            TrackTheme.Redwood => new Palette(
                new Color("#2b211b"), new Color("#160f0c"), new Color("#503728"), new Color("#87613d"),
                new Color("#2d2a20"), new Color("#40352c"), new Color("#ffd08a"), st.AccentA,
                new Color("#554333"), new Color("#5d4634")),
            TrackTheme.Dune => new Palette(
                new Color("#39241d"), new Color("#1e1210"), new Color("#7c442e"), new Color("#b87349"),
                new Color("#4f3324"), new Color("#49362c"), new Color("#ffbd78"), st.AccentA,
                new Color("#684534"), new Color("#553a2c")),
            TrackTheme.City => new Palette(
                new Color("#101823"), new Color("#070b12"), new Color("#1b283b"), new Color("#507092"),
                new Color("#151c27"), new Color("#4e6a86"), new Color("#d7edff"), st.AccentB,
                new Color("#2a3546"), new Color("#33435a")),
            _ => new Palette(
                new Color("#202b36"), new Color("#10171e"), new Color("#3f4e5c"), new Color("#71889b"),
                new Color("#343d42"), new Color("#4f6375"), new Color("#ffe2a8"), st.AccentA,
                new Color("#46535e"), new Color("#384b5b")),
        };
    }

    private static List<Frame> BuildFrames(TrackRoute route, float s0, float s1)
    {
        float length = s1 - s0;
        int count = Mathf.Max(8, Mathf.CeilToInt(length / ShellStep));
        var frames = new List<Frame>(count + 1);
        for (int i = 0; i <= count; i++)
        {
            float s = s0 + length * i / count;
            frames.Add(SampleFrame(route, s));
        }
        return frames;
    }

    private static Frame SampleFrame(TrackRoute route, float s)
    {
        float wrapped = route.WrapS(s);
        Vector3 pos = route.SamplePosition(wrapped);
        Vector3 tan = route.SampleTangent(wrapped);
        tan.Y = 0f;
        if (tan.LengthSquared() < 1e-5f) tan = Vector3.Forward;
        tan = tan.Normalized();
        Vector3 right = new(tan.Z, 0f, -tan.X);
        return new Frame { S = wrapped, Pos = pos, Tan = tan, Right = right };
    }

    private static void ProfilePoint(float halfW, int segment, out float u, out float v, out float nu, out float nv)
    {
        if (segment == 0)
        {
            u = -halfW;
            v = 0.08f;
            nu = -1f;
            nv = 0f;
            return;
        }
        if (segment == ArchSegments + 2)
        {
            u = halfW;
            v = 0.08f;
            nu = 1f;
            nv = 0f;
            return;
        }
        float t = (segment - 1) / (float)ArchSegments;
        float theta = Mathf.Pi * (1f - t);
        float c = MathF.Cos(theta);
        float s = MathF.Sin(theta);
        u = halfW * c;
        v = WallSpring + ArchRise * s;
        float nx = c / halfW;
        float ny = s / ArchRise;
        float inv = 1f / MathF.Max(1e-5f, MathF.Sqrt(nx * nx + ny * ny));
        nu = nx * inv;
        nv = ny * inv;
    }

    private static void BuildShell(MeshBatch shell, MeshBatch rock, List<Frame> frames,
        float halfW, Palette p, float baseS)
    {
        int points = ArchSegments + 3;
        const float outerAdd = ShellThickness;
        for (int i = 0; i < frames.Count - 1; i++)
        {
            Frame f0 = frames[i];
            Frame f1 = frames[i + 1];
            int ring = i;
            for (int j = 0; j < points - 1; j++)
            {
                ProfilePoint(halfW, j, out float u00, out float v00, out float nu00, out float nv00);
                ProfilePoint(halfW, j + 1, out float u01, out float v01, out float nu01, out float nv01);
                Vector3 n0 = (f0.Right * nu00 + Vector3.Up * nv00).Normalized();
                Vector3 n1 = (f0.Right * nu01 + Vector3.Up * nv01).Normalized();
                Vector3 a = f0.Pos + f0.Right * u00 + Vector3.Up * v00;
                Vector3 b = f0.Pos + f0.Right * u01 + Vector3.Up * v01;
                Vector3 c = f1.Pos + f1.Right * u01 + Vector3.Up * v01;
                Vector3 d = f1.Pos + f1.Right * u00 + Vector3.Up * v00;
                float band = 0.9f + 0.1f * Hash01(ring * 17 + j * 7 + (int)baseS);
                bool seam = (ring % 4 == 0);
                Color col = p.Lining.Lerp(p.LiningDark, seam ? 0.52f : 0.12f + 0.2f * Hash01(ring * 29 + j * 11));
                col = col.Darkened((1f - band) * 0.25f);
                Vector3 inward = -(n0 + n1).Normalized();
                shell.Quad(a, b, c, d, col, inward);

                float u10 = u00 + MathF.Sign(u00) * outerAdd * (j == 0 ? 1f : MathF.Abs(u00) / halfW);
                float v10 = j == 0 ? -0.35f : v00 + outerAdd * (nv00 > 0f ? 1f : 0.3f);
                float u11 = u01 + MathF.Sign(u01) * outerAdd * (j + 1 == points - 1 ? 1f : MathF.Abs(u01) / halfW);
                float v11 = j + 1 == points - 1 ? -0.35f : v01 + outerAdd * (nv01 > 0f ? 1f : 0.3f);
                Vector3 oa = f0.Pos + f0.Right * u10 + Vector3.Up * v10;
                Vector3 ob = f0.Pos + f0.Right * u11 + Vector3.Up * v11;
                Vector3 oc = f1.Pos + f1.Right * u11 + Vector3.Up * v11;
                Vector3 od = f1.Pos + f1.Right * u10 + Vector3.Up * v10;
                Color rockCol = p.Rock.Lerp(p.Portal, 0.15f + 0.32f * Hash01(ring * 41 + j * 13));
                rockCol = rockCol.Darkened(0.10f + 0.15f * Hash01(ring * 53 + j * 5));
                rock.Quad(oa, ob, oc, od, rockCol, (n0 + n1).Normalized());
            }
        }
    }

    private static void BuildRibsAndServices(
        Node3D root,
        MeshBatch metal,
        MeshBatch lamps,
        MeshBatch accent,
        MeshBatch curb,
        MeshBatch pipes,
        List<Frame> frames,
        float halfW,
        Palette p,
        float baseS)
    {
        float length = frames[^1].Pos.DistanceTo(frames[0].Pos);
        float totalS = Mathf.Max(1f, frames[^1].S - frames[0].S);
        if (totalS < 0f) totalS += 42000f;
        int ribCount = Mathf.Max(6, Mathf.RoundToInt(totalS / 6.4f));
        for (int r = 0; r <= ribCount; r++)
        {
            float s = Mathf.Lerp(frames[0].S, frames[0].S + totalS, r / (float)ribCount);
            Frame f = SampleFrameFromFrames(frames, s);
            float ribInset = 0.13f;
            Vector3 prev = Vector3.Zero;
            for (int j = 1; j <= ArchSegments + 1; j++)
            {
                ProfilePoint(halfW - ribInset, j, out float u, out float v, out _, out _);
                Vector3 pt = f.Pos + f.Right * u + Vector3.Up * v;
                if (j > 1)
                {
                    Color rc = (r % 2 == 0 ? p.Metal : p.Metal.Darkened(0.14f));
                    AddBeam(metal, prev, pt, f.Tan, 0.24f, 0.28f, rc, 0.30f);
                }
                prev = pt;
            }
            for (int side = -1; side <= 1; side += 2)
            {
                Vector3 basePt = f.Pos + f.Right * side * (halfW - ribInset) + Vector3.Up * 0.08f;
                Vector3 springPt = f.Pos + f.Right * side * (halfW - ribInset) + Vector3.Up * WallSpring;
                AddBeam(metal, basePt, springPt, f.Tan, 0.28f, 0.32f, p.Metal, 0.26f);
                Vector3 foot = f.Pos + f.Right * side * (halfW - 0.28f) + Vector3.Up * 0.17f;
                metal.Box(foot, new Vector3(0.72f, 0.30f, 0.96f), p.Metal.Darkened(0.2f), YawOf(f.Tan));
                accent.Box(foot + Vector3.Up * 0.17f + f.Tan * 0.32f, new Vector3(0.22f, 0.055f, 0.20f), Colors.White, YawOf(f.Tan));
            }
        }

        int lampCount = Mathf.Max(4, Mathf.RoundToInt(totalS / 11.5f));
        for (int l = 0; l < lampCount; l++)
        {
            float s = frames[0].S + totalS * (l + 0.45f) / lampCount;
            Frame f = SampleFrameFromFrames(frames, s);
            float yaw = YawOf(f.Tan);
            Vector3 fixture = f.Pos + Vector3.Up * (WallSpring + ArchRise - 0.56f);
            metal.Box(fixture, new Vector3(2.35f, 0.20f, 0.68f), p.Metal.Darkened(0.22f), yaw);
            metal.Box(fixture + Vector3.Down * 0.10f, new Vector3(1.90f, 0.08f, 0.46f), p.Metal.Lightened(0.08f), yaw);
            lamps.Box(fixture + Vector3.Down * 0.185f, new Vector3(1.58f, 0.055f, 0.28f), Colors.White, yaw);
            lamps.Box(fixture + Vector3.Down * 0.19f + f.Tan * 0.42f, new Vector3(0.42f, 0.045f, 0.16f), Colors.White, yaw);
            accent.Box(fixture + Vector3.Down * 0.155f - f.Tan * 0.44f, new Vector3(1.15f, 0.035f, 0.12f), Colors.White, yaw);
            if (l % 2 == 0)
            {
                var light = new OmniLight3D
                {
                    Name = $"TunnelLight_{l:00}",
                    Position = fixture + Vector3.Down * 0.72f,
                    LightColor = p.Lamp.Lerp(p.Accent, 0.18f),
                    LightEnergy = 2.25f,
                    OmniRange = 15.5f,
                    OmniAttenuation = 1.15f,
                    ShadowEnabled = false,
                };
                root.AddChild(light);
            }
        }

        int serviceStep = Mathf.Max(1, frames.Count / 16);
        float walkOffset = halfW - 1.28f;
        for (int i = 0; i < frames.Count - 1; i += serviceStep)
        {
            int i1 = Mathf.Min(frames.Count - 1, i + serviceStep);
            Frame f0 = frames[i];
            Frame f1 = frames[i1];
            for (int side = -1; side <= 1; side += 2)
            {
                Vector3 a = f0.Pos + f0.Right * side * (walkOffset + 0.42f) + Vector3.Up * 0.18f;
                Vector3 b = f1.Pos + f1.Right * side * (walkOffset + 0.42f) + Vector3.Up * 0.18f;
                AddBeam(curb, a, b, Vector3.Up, 1.55f, 0.26f, p.Curb, 0.20f);
                AddBeam(metal, a + Vector3.Up * 0.12f - f0.Right * side * 0.48f, b + Vector3.Up * 0.12f - f1.Right * side * 0.48f,
                    Vector3.Up, 0.12f, 0.08f, p.Metal.Darkened(0.12f), 0.25f);
            }
        }

        for (int i = 0; i < frames.Count - 1; i++)
        {
            Frame f0 = frames[i];
            Frame f1 = frames[i + 1];
            for (int side = -1; side <= 1; side += 2)
            {
                int pipeCount = side < 0 ? 2 : 1;
                for (int k = 0; k < pipeCount; k++)
                {
                    float y = k == 0 ? 2.58f : 3.02f;
                    Vector3 a = f0.Pos + f0.Right * side * (halfW - 0.42f) + Vector3.Up * y;
                    Vector3 b = f1.Pos + f1.Right * side * (halfW - 0.42f) + Vector3.Up * y;
                    AddBeam(pipes, a, b, Vector3.Up, k == 0 ? 0.16f : 0.11f, k == 0 ? 0.16f : 0.11f, p.Pipe, 0.42f);
                }
            }
        }

        int guideCount = Mathf.Max(8, Mathf.RoundToInt(totalS / 5.2f));
        for (int g = 0; g <= guideCount; g++)
        {
            float s = frames[0].S + totalS * g / guideCount;
            Frame f = SampleFrameFromFrames(frames, s);
            float yaw = YawOf(f.Tan);
            for (int side = -1; side <= 1; side += 2)
            {
                Vector3 pMark = f.Pos + f.Right * side * (halfW - 0.16f) + Vector3.Up * 1.02f;
                bool alt = (g & 1) == 0;
                accent.Box(pMark, new Vector3(0.07f, 0.20f, 0.56f), Colors.White, yaw);
                metal.Box(pMark + f.Right * side * 0.04f, new Vector3(0.06f, 0.32f, 0.72f), p.Metal.Darkened(0.25f), yaw);
            }
        }
    }

    private static Frame SampleFrameFromFrames(List<Frame> frames, float s)
    {
        float s0 = frames[0].S;
        float s1 = frames[^1].S;
        float total = s1 - s0;
        if (total < 0f) total += 42000f;
        float u = Mathf.Clamp((s - s0) / Mathf.Max(1f, total), 0f, 1f);
        int idx = Mathf.Clamp(Mathf.FloorToInt(u * (frames.Count - 1)), 0, frames.Count - 2);
        float local = u * (frames.Count - 1) - idx;
        Frame a = frames[idx];
        Frame b = frames[idx + 1];
        Vector3 pos = a.Pos.Lerp(b.Pos, local);
        Vector3 tan = a.Tan.Lerp(b.Tan, local);
        if (tan.LengthSquared() < 1e-5f) tan = a.Tan;
        tan = tan.Normalized();
        Vector3 right = new(tan.Z, 0f, -tan.X);
        return new Frame { S = s, Pos = pos, Tan = tan, Right = right };
    }

    private static void BuildPortal(
        Node3D root,
        MeshBatch stone,
        MeshBatch metal,
        MeshBatch rock,
        MeshBatch lamps,
        MeshBatch accent,
        Frame frame,
        float halfW,
        Palette p,
        string name,
        int outwardSign,
        int seed,
        ThemeStyle style,
        TrackTheme theme)
    {
        float yaw = YawOf(frame.Tan);
        Vector3 faceNormal = frame.Tan * outwardSign;
        float depth = 1.72f;
        float radial = 1.38f;
        int blocks = 30;
        float arcHalf = Mathf.Pi * (halfW + ArchRise) * 0.5f;
        float blockWidth = arcHalf / blocks;
        Color steel = p.Metal.Lerp(p.PortalLight, 0.18f);

        for (int i = 0; i < blocks; i++)
        {
            float t = (i + 0.5f) / blocks;
            float theta = Mathf.Pi * (1f - t);
            float c = MathF.Cos(theta);
            float s = MathF.Sin(theta);
            Vector3 radialDir = (frame.Right * c + Vector3.Up * s).Normalized();
            Vector3 center = frame.Pos + frame.Right * (halfW + 0.62f) * c
                             + Vector3.Up * (WallSpring + (ArchRise + 0.62f) * s);
            Color bc = (i == blocks / 2 ? p.PortalLight : p.Portal)
                .Lerp(steel, i % 3 == 0 ? 0.34f : 0.12f)
                .Darkened(0.06f + 0.12f * Hash01(seed + i * 23));
            Vector3 a = center - frame.Tan * (depth * 0.5f);
            Vector3 b = center + frame.Tan * (depth * 0.5f);
            AddBeam(stone, a, b, radialDir, blockWidth * 0.94f, radial, bc, 0.30f);
            Vector3 boltPos = center + faceNormal * (depth * 0.5f + 0.015f);
            AddBolt(metal, boltPos + radialDir * 0.34f, faceNormal, 0.075f, 0.075f, p.Metal.Lightened(0.22f));
            AddBolt(metal, boltPos - radialDir * 0.34f, faceNormal, 0.075f, 0.075f, p.Metal.Lightened(0.22f));
            if (i % 3 == 1)
            {
                Vector3 stripPos = center + radialDir * (radial * 0.5f + 0.035f);
                accent.Box(stripPos, new Vector3(0.12f, 0.16f, blockWidth * 0.52f), Colors.White, yaw);
            }
        }

        for (int side = -1; side <= 1; side += 2)
        {
            Vector3 center = frame.Pos + frame.Right * side * (halfW + 0.72f) + Vector3.Up * ((WallSpring + 0.2f) * 0.5f);
            Vector3 a = center - Vector3.Up * (WallSpring * 0.5f);
            Vector3 b = center + Vector3.Up * (WallSpring * 0.5f + 0.35f);
            AddBeam(stone, a, b, frame.Right * side, depth + 1.55f, 1.72f, p.Portal.Lerp(p.PortalLight, 0.2f), 0.28f);
            Vector3 plinth = frame.Pos + frame.Right * side * (halfW + 0.72f) + Vector3.Up * 0.28f;
            stone.Box(plinth, new Vector3(2.50f, 0.60f, 2.28f), p.Portal.Darkened(0.2f), yaw);
            metal.Box(plinth + Vector3.Up * 0.34f, new Vector3(2.10f, 0.10f, 2.02f), p.Metal.Darkened(0.25f), yaw);
            for (int k = 0; k < 5; k++)
            {
                float y = 0.85f + k * 0.52f;
                Vector3 stripe = frame.Pos + frame.Right * side * (halfW - 0.16f) + Vector3.Up * y + faceNormal * 0.86f;
                accent.Box(stripe, new Vector3(0.10f, 0.20f, 0.78f), Colors.White, yaw);
            }
            // 翼墙采用连续叠涩倒角砌块，配合外侧 Poly Haven 高模岩体，不再使用低面数孤立石头。
            for (int k = 0; k < 5; k++)
            {
                Vector3 wallBase = frame.Pos + frame.Right * side * (halfW + 2.45f + k * 1.34f)
                                   + Vector3.Up * (1.05f + k * 0.20f) - faceNormal * (0.3f + k * 0.34f);
                Vector3 wallTop = wallBase + Vector3.Up * (2.35f + k * 0.26f);
                Color wc = p.Portal.Darkened(0.08f + 0.05f * k).Lerp(p.PortalLight, 0.12f);
                AddBeam(stone, wallBase, wallTop, frame.Right * side, 2.0f, 1.75f - k * 0.10f, wc, 0.24f);
            }
        }

        PlacePortalRockMass(root, frame, halfW, theme, faceNormal, seed);

        Vector3 signCenter = frame.Pos + Vector3.Up * (WallSpring + ArchRise + 1.68f) + faceNormal * (depth * 0.5f + 0.38f);
        metal.Box(signCenter, new Vector3(9.6f, 1.36f, 0.32f), p.Metal.Darkened(0.26f), yaw);
        metal.Box(signCenter + faceNormal * 0.18f, new Vector3(8.8f, 1.02f, 0.08f), p.Portal.Darkened(0.3f), yaw);
        accent.Box(signCenter + faceNormal * 0.23f + Vector3.Up * 0.48f, new Vector3(8.55f, 0.06f, 0.045f), Colors.White, yaw);
        accent.Box(signCenter + faceNormal * 0.23f - Vector3.Up * 0.48f, new Vector3(8.55f, 0.06f, 0.045f), Colors.White, yaw);
        float labelYaw = Mathf.Atan2(faceNormal.X, faceNormal.Z);
        var label = new Label3D
        {
            Name = "TunnelPortalLabel",
            Text = name,
            Font = AppFonts.Display,
            FontSize = 76,
            PixelSize = 0.0108f,
            Modulate = p.Lamp.Lerp(Colors.White, 0.4f),
            OutlineSize = 14,
            OutlineModulate = new Color(0.015f, 0.02f, 0.035f, 0.95f),
            Position = signCenter + faceNormal * 0.27f,
            Rotation = new Vector3(0f, labelYaw, 0f),
        };
        root.AddChild(label);

        for (int side = -1; side <= 1; side += 2)
        {
            Vector3 lampPoint = frame.Pos + frame.Right * side * (halfW + 0.26f) + Vector3.Up * (WallSpring + 0.65f)
                                + faceNormal * (depth * 0.5f + 0.16f);
            metal.Box(lampPoint, new Vector3(0.42f, 0.56f, 0.34f), p.Metal.Darkened(0.25f), yaw);
            lamps.Box(lampPoint + faceNormal * 0.20f, new Vector3(0.24f, 0.38f, 0.06f), Colors.White, yaw);
        }
    }

    private static void PlacePortalRockMass(
        Node3D root,
        Frame frame,
        float halfW,
        TrackTheme theme,
        Vector3 faceNormal,
        int seed)
    {
        if (theme == TrackTheme.City) return;

        bool dune = theme == TrackTheme.Dune;
        string asset = dune
            ? "res://assets/nature/scans/rock_boulder_dry/rock_boulder_dry_1k.gltf"
            : "res://assets/nature/rocks/mountainside/mountainside_solid_2k.gltf";
        // Poly Haven 资产原始包围盒的 宽:高:深，保持原比例避免峭壁被横向压扁。
        float ratioW = dune ? 8.279043f / 4.961063f : 10.209299f / 10.522144f;
        float ratioD = dune ? 4.390134f / 4.961063f : 5.246895f / 10.522144f;
        Color tint = theme switch
        {
            TrackTheme.Redwood => new Color(0.68f, 0.66f, 0.52f, 1f),
            TrackTheme.Dune => new Color(1.00f, 0.82f, 0.68f, 1f),
            _ => new Color(0.74f, 0.81f, 0.90f, 1f),
        };

        var holder = new Node3D { Name = $"PortalRockMass_{seed:00}" };
        float baseYaw = Mathf.Atan2(faceNormal.X, faceNormal.Z);

        void AddCliff(string suffix, float height, float lateral, float baseLift, float backOffset, float yawOffset)
        {
            float width = height * ratioW;
            float depth = height * ratioD;
            var targetSize = new Vector3(width + 0.02f, height, depth + 0.02f);
            var cliff = RuntimeAssets.InstantiateFitted(asset, targetSize, false, 0);
            if (cliff == null) return;
            cliff.Name = $"PortalCliff_{suffix}_{seed:00}";
            cliff.Position = frame.Pos + frame.Right * lateral + Vector3.Up * baseLift - faceNormal * backOffset;
            cliff.Rotation = new Vector3(0f, baseYaw + yawOffset, 0f);
            TintPortalRock(cliff, tint);
            ApplyPortalRockRange(cliff);
            holder.AddChild(cliff);
        }

        float mainH = dune ? 17.5f : 21.5f;
        float mainW = mainH * ratioW;
        float mainD = mainH * ratioD;
        float sideOffset = halfW + mainW * 0.5f + 0.78f;
        for (int side = -1; side <= 1; side += 2)
        {
            AddCliff(side < 0 ? "L" : "R", mainH, side * sideOffset, -1.30f,
                mainD * 0.5f + 0.28f, -side * 0.105f);

            float shoulderH = mainH * 0.82f;
            float shoulderW = shoulderH * ratioW;
            float shoulderD = shoulderH * ratioD;
            float shoulderOffset = halfW + mainW + shoulderW * 0.32f;
            AddCliff(side < 0 ? "LShoulder" : "RShoulder", shoulderH, side * shoulderOffset,
                -1.85f, shoulderD * 0.5f + 3.75f, -side * 0.28f);
        }

        // 拱顶上方再压一层扫描岩体，只放在洞门背后且底面高于拱顶净空，
        // 既遮住程序化外壳的折面轮廓，也不会把车或镜头关进岩壁里。
        float crownH = dune ? mainH * 1.34f : mainH * 1.58f;
        float crownD = crownH * ratioD;
        AddCliff("Crown", crownH, 0f, WallSpring + ArchRise - 0.55f,
            crownD * 0.5f + 0.48f, 0f);

        root.AddChild(holder);
    }

    private static void TintPortalRock(Node root, Color tint)
    {
        void Walk(Node node)
        {
            if (node is MeshInstance3D { Mesh: not null } mi)
            {
                int surfaces = mi.Mesh.GetSurfaceCount();
                for (int s = 0; s < surfaces; s++)
                {
                    if (mi.GetActiveMaterial(s) is not StandardMaterial3D source) continue;
                    var mat = source.Duplicate() as StandardMaterial3D;
                    if (mat == null) continue;
                    Color albedo = mat.AlbedoColor;
                    mat.AlbedoColor = new Color(albedo.R * tint.R, albedo.G * tint.G,
                        albedo.B * tint.B, albedo.A);
                    mat.Metallic = 0f;
                    mat.Roughness = Mathf.Max(mat.Roughness, 0.90f);
                    mi.SetSurfaceOverrideMaterial(s, mat);
                }
            }
            foreach (Node child in node.GetChildren()) Walk(child);
        }
        Walk(root);
    }

    private static void ApplyPortalRockRange(Node node)
    {
        if (node is GeometryInstance3D gi)
        {
            gi.CastShadow = GeometryInstance3D.ShadowCastingSetting.On;
            gi.VisibilityRangeEnd = 1800f;
            gi.VisibilityRangeEndMargin = 0f;
            gi.VisibilityRangeFadeMode = GeometryInstance3D.VisibilityRangeFadeModeEnum.Disabled;
            gi.ExtraCullMargin = 96f;
        }
        foreach (Node child in node.GetChildren()) ApplyPortalRockRange(child);
    }

    private static void AddBolt(MeshBatch batch, Vector3 center, Vector3 normal, float radius, float depth, Color color)
    {
        Vector3 n = normal.Normalized();
        Vector3 up = Mathf.Abs(n.Y) < 0.86f ? Vector3.Up : Vector3.Forward;
        Vector3 u = n.Cross(up).Normalized();
        Vector3 v = n.Cross(u).Normalized();
        int sides = 8;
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
            batch.Quad(b0, b1, f1, f0, color.Darkened(0.14f), (d0 + d1).Normalized());
            batch.Tri(front, f0, f1, color.Lightened(0.12f), n);
        }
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

    private static float YawOf(Vector3 tangent) => Mathf.Atan2(tangent.X, tangent.Z);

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
