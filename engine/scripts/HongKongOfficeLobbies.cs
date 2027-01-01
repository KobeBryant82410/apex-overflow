using Godot;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace ApexOverflowNative;

/// <summary>
/// 香港写字楼一楼高模挑高大堂（仅 IsOfficeGroup 判定为 office 的写字楼，住宅由另一套店招负责）。
/// 所有点位与墙面朝向由离线脚本生成（office-lobbies.csv），离线已按最新 KowloonMesh.IsOfficeGroup、
/// kowloon.bin / night-district.bin 与路线 HalfWidth / ClearOfCarriageway 核验；运行时再用
/// HarbourPublicSpace.ClearOfCarriageway 做二次包络避让。
/// 每个大堂为闭合三维构造：花岗岩柱廊（基座/凹槽柱身/柱头线脚/檐口齿饰）+ 香槟金幕墙框与竖向金属翼板
/// + 真三维旋转门（上下金属圆环、中心轴、三/四翼交叉玻璃翼门、弧形玻璃侧围）+ 成对玻璃平开门（拉手、地弹簧）
/// + 内凹闭合门斗盒子（石材侧墙/顶板/抛光地面/室内透视背景板/吊顶灯带/发光背景）+ 外挑大雨棚
/// （嵌入式筒灯、灯槽、金属包边、钢拉杆、细钢柱）+ "大堂 LOBBY" 发光灯牌与楼名灯箱 + 门前花坛灌木、不锈钢矮柱。
/// </summary>
internal static class HongKongOfficeLobbies
{
    private const string CsvPath = HongKongCircuit.Root + "routes/office-lobbies.csv";
    private const string TexDir = HongKongCircuit.Root + "routes/office_lobby_tex/";
    private const float Ground = 4.78f;
    private const float FloorY = 5.00f;
    private const float GlassZ = 2.20f;      // 门斗玻璃门线（局部 Z，外法线方向）
    private const float BackZ = 0.50f;       // 室内背景板（玻璃后 1.70m 纵深）
    private const float CanopyY = 9.48f;     // 雨棚下沿绝对标高（距地面 4.70m 净高 >= 4.2m）

    // 与 KowloonMesh.IsOfficeGroup 完全一致的公式（离线生成器已逐点验证，此处保留供交叉核对）。
    internal static bool IsOfficeGroup(float seed, float x, float z)
    {
        float family = Mathf.PosMod(seed * 41.39f, 1f);
        bool central = z > 2480f && z < 3630f && x < 160f && x > -1250f;
        bool waterfront = (z > 2550f && z < 3200f) || (z > 1300f && z < 1900f) || (x < 0f && z > 400f && z < 1200f);
        bool curtain = family > (central ? 0.80f : 0.90f) && (central || waterfront);
        return curtain || family > (central ? 0.56f : 0.73f) || seed > 0.92f;
    }

    private sealed record LobbyRow(
        int Id, string Src, float Seed, float Cx, float Cz, float Nx, float Nz,
        float Width, float CanopyLen, float BldH, int Variant, int StreetNo,
        int BMask, int PMask, bool ColOk, float RouteS, float RouteDist, float Facing,
        string Name, bool ParapetMode);

    private sealed record Segment(Vector2 A, Vector2 B, Vector2 N, Vector2 Right, float HalfW);
    private static List<Segment>? _segments;

    /// <summary>供主进程 / A 店招过滤调用：pos 是否落在某写字楼大堂占用立面区间及前方门斗投影内。</summary>
    internal static bool OverlapsOfficeLobby(Vector3 pos, float extraLateral = 1.5f)
    {
        EnsureSegments();
        var p = new Vector2(pos.X, pos.Z);
        foreach (var s in _segments!)
        {
            Vector2 d = p - (s.A + s.B) * 0.5f;
            float side = Mathf.Abs(d.Dot(s.Right));
            float fwd = d.Dot(s.N);
            if (side < s.HalfW + extraLateral && fwd > -1.4f && fwd < 5.6f)
                return true;
        }
        return false;
    }

    private static void EnsureSegments()
    {
        if (_segments != null) return;
        _segments = new List<Segment>();
        string path = RuntimeAssets.Resolve(CsvPath);
        if (!File.Exists(path)) return;
        foreach (string raw in File.ReadLines(path))
        {
            string line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            string[] f = line.Split(',');
            if (f.Length < 22) continue;
            float F(int i) => float.Parse(f[i], CultureInfo.InvariantCulture);
            var n = new Vector2(F(5), F(6)).Normalized();
            var right = new Vector2(n.Y, -n.X);
            float w = F(7);
            _segments.Add(new Segment(
                new Vector2(F(18), F(19)), new Vector2(F(20), F(21)), n, right, w * 0.5f));
        }
    }

    private sealed class LobbyBuilder
    {
        public readonly Vector3 Origin;
        public readonly Vector3 Normal;
        public readonly Vector3 Right;
        public readonly float Yaw;
        public readonly Basis Orient;

        public LobbyBuilder(float cx, float cz, float nx, float nz)
        {
            Origin = new Vector3(cx, 0f, cz);
            Normal = new Vector3(nx, 0f, nz).Normalized();
            Right = Vector3.Up.Cross(Normal).Normalized();
            Yaw = Mathf.Atan2(Normal.X, Normal.Z);
            Orient = new Basis(Right, Vector3.Up, Normal);
        }

        public Vector3 P(float x, float y, float z) => Origin + Right * x + Vector3.Up * y + Normal * z;

        public Vector3 Local(Vector3 v) => Orient * v;

        public void Box(MeshBatch b, Vector3 localCenter, Vector3 size, Color color, float uvScale = 0.34f)
            => BoxB(b, P(localCenter.X, localCenter.Y, localCenter.Z), size, Orient, color, uvScale);

        public void BoxB(MeshBatch b, Vector3 worldCenter, Vector3 size, Basis rot, Color color, float uvScale = 0.34f)
        {
            Vector3 hx = rot.X * (size.X * 0.5f);
            Vector3 hy = rot.Y * (size.Y * 0.5f);
            Vector3 hz = rot.Z * (size.Z * 0.5f);
            Vector3 p000 = worldCenter - hx - hy - hz;
            Vector3 p001 = worldCenter - hx - hy + hz;
            Vector3 p010 = worldCenter - hx + hy - hz;
            Vector3 p011 = worldCenter - hx + hy + hz;
            Vector3 p100 = worldCenter + hx - hy - hz;
            Vector3 p101 = worldCenter + hx - hy + hz;
            Vector3 p110 = worldCenter + hx + hy - hz;
            Vector3 p111 = worldCenter + hx + hy + hz;

            float ux = Mathf.Max(0.02f, size.X * uvScale), uz = Mathf.Max(0.02f, size.Z * uvScale), uy = Mathf.Max(0.02f, size.Y * uvScale);
            void Q(Vector3 a, Vector3 c1, Vector3 d, Vector3 e, Vector2 ua, Vector2 uc, Vector2 ud, Vector2 ue, Vector3 n)
                => b.QuadUV(a, c1, d, e, ua, uc, ud, ue, color, n);

            // +Z (front), -Z, +X, -X, +Y, -Y
            Q(p001, p101, p111, p011, new(0, 0), new(ux, 0), new(ux, uy), new(0, uy), rot.Z);
            Q(p100, p000, p010, p110, new(0, 0), new(ux, 0), new(ux, uy), new(0, uy), -rot.Z);
            Q(p101, p100, p110, p111, new(0, 0), new(uz, 0), new(uz, uy), new(0, uy), rot.X);
            Q(p000, p001, p011, p010, new(0, 0), new(uz, 0), new(uz, uy), new(0, uy), -rot.X);
            Q(p011, p111, p110, p010, new(0, 0), new(ux, 0), new(ux, uz), new(0, uz), rot.Y);
            Q(p000, p100, p101, p001, new(0, 0), new(ux, 0), new(ux, uz), new(0, uz), -rot.Y);
        }

        public void Cyl(MeshBatch b, Vector3 localBase, float rBot, float rTop, float h, int sides, Color col, bool capBottom = true)
        {
            Vector3 bc = P(localBase.X, localBase.Y, localBase.Z);
            Vector3 tc = bc + Vector3.Up * h;
            for (int i = 0; i < sides; i++)
            {
                float a0 = Mathf.Tau * i / sides, a1 = Mathf.Tau * (i + 1) / sides;
                Vector3 d0 = new(Mathf.Cos(a0), 0f, Mathf.Sin(a0));
                Vector3 d1 = new(Mathf.Cos(a1), 0f, Mathf.Sin(a1));
                Vector3 b0 = bc + d0 * rBot, b1 = bc + d1 * rBot;
                Vector3 t0 = tc + d0 * rTop, t1 = tc + d1 * rTop;
                Vector3 rad = (d0 + d1).Normalized();
                if (rTop < 0.002f) b.Tri(b0, b1, tc, col, rad);
                else b.Quad(b0, b1, t1, t0, col, rad);
                if (capBottom) b.Tri(bc, b1, b0, col, Vector3.Down);
                b.Tri(tc, t0, t1, col, Vector3.Up);
            }
        }

        public void ArcShell(MeshBatch b, Vector3 localCenter, float rIn, float rOut, float y0, float h,
            float deg0, float deg1, int segs, Color col)
        {
            Vector3 c = P(localCenter.X, y0, localCenter.Z);
            for (int i = 0; i < segs; i++)
            {
                float a0 = Mathf.DegToRad(deg0 + (deg1 - deg0) * i / segs);
                float a1 = Mathf.DegToRad(deg0 + (deg1 - deg0) * (i + 1) / segs);
                Vector3 d0 = new(Mathf.Cos(a0), 0f, Mathf.Sin(a0));
                Vector3 d1 = new(Mathf.Cos(a1), 0f, Mathf.Sin(a1));
                Vector3 o0 = c + d0 * rOut, o1 = c + d1 * rOut;
                Vector3 i0 = c + d0 * rIn, i1 = c + d1 * rIn;
                Vector3 u = Vector3.Up * h;
                // outer face, inner face, top ring, bottom ring
                b.Quad(o0, o1, o1 + u, o0 + u, col, (d0 + d1).Normalized());
                b.Quad(i1, i0, i0 + u, i1 + u, col, -(d0 + d1).Normalized());
                b.Quad(o0 + u, o1 + u, i1 + u, i0 + u, col, Vector3.Up);
                b.Quad(i0, i1, o1, o0, col, Vector3.Down);
                if (i == 0) b.Quad(i0, o0, o0 + u, i0 + u, col, -new Vector3(-d0.Z, 0f, d0.X));
                if (i == segs - 1) b.Quad(o1, i1, i1 + u, o1 + u, col, new Vector3(-d1.Z, 0f, d1.X));
            }
        }

        public void Rod(MeshBatch b, Vector3 a, Vector3 c, float r, int sides, Color col)
        {
            Vector3 dir = (c - a).Normalized();
            Vector3 refUp = Mathf.Abs(dir.Dot(Vector3.Up)) > 0.94f ? Vector3.Back : Vector3.Up;
            Vector3 u = refUp.Cross(dir).Normalized();
            Vector3 v = dir.Cross(u).Normalized();
            for (int i = 0; i < sides; i++)
            {
                float a0 = Mathf.Tau * i / sides, a1 = Mathf.Tau * (i + 1) / sides;
                Vector3 p0 = a + (u * Mathf.Cos(a0) + v * Mathf.Sin(a0)) * r;
                Vector3 p1 = a + (u * Mathf.Cos(a1) + v * Mathf.Sin(a1)) * r;
                Vector3 q0 = p0 + (c - a), q1 = p1 + (c - a);
                b.Quad(p0, p1, q1, q0, col, (u * Mathf.Cos((a0 + a1) * 0.5f) + v * Mathf.Sin((a0 + a1) * 0.5f)));
                b.Tri(a, p1, p0, col, -dir);
                b.Tri(c, q0, q1, col, dir);
            }
        }
    }

    private sealed class BatchSet
    {
        public readonly MeshBatch Stone = new();
        public readonly MeshBatch MetalGold = new();
        public readonly MeshBatch MetalDark = new();
        public readonly MeshBatch Glass = new();
        public readonly MeshBatch Floor = new();
        public readonly MeshBatch Glow = new();
        public readonly MeshBatch Shrub = new();
        public readonly MeshBatch Interior = new();
    }

    private static ImageTexture? LoadTex(string fileName)
    {
        string path = RuntimeAssets.Resolve(TexDir + fileName);
        if (!File.Exists(path)) return null;
        var img = Image.LoadFromFile(path);
        if (img == null || img.IsEmpty()) return null;
        img.GenerateMipmaps();
        return ImageTexture.CreateFromImage(img);
    }

    internal static void EnsureBuilt(RaceWorld world) => Build(world);

    internal static void Build(RaceWorld world)
    {
        if (world.GetNodeOrNull("HongKongOfficeLobbies") != null) return;
        string csvFull = RuntimeAssets.Resolve(CsvPath);
        if (!File.Exists(csvFull))
        {
            GD.PushWarning($"[OfficeLobby] CSV missing: {csvFull}");
            return;
        }

        var root = new Node3D { Name = "HongKongOfficeLobbies" };
        world.AddChild(root);
        bool night = world.CurrentStyle.Night;

        // Materials
        var granite = LoadTex("stone_granite.png");
        var stoneMat = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.88f, 0.86f, 0.82f),
            AlbedoTexture = granite,
            Roughness = 0.52f,
            Metallic = 0.03f,
            VertexColorUseAsAlbedo = true,
            CullMode = BaseMaterial3D.CullModeEnum.Back,
            TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic,
        };
        var metalDarkMat = new StandardMaterial3D
        {
            AlbedoColor = Colors.White, Roughness = 0.30f, Metallic = 0.70f,
            VertexColorUseAsAlbedo = true, CullMode = BaseMaterial3D.CullModeEnum.Back,
        };
        var metalGoldMat = new StandardMaterial3D
        {
            AlbedoColor = Colors.White, Roughness = 0.24f, Metallic = 0.82f,
            VertexColorUseAsAlbedo = true, CullMode = BaseMaterial3D.CullModeEnum.Back,
        };
        var glassMat = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.44f, 0.62f, 0.72f, 0.27f),
            Roughness = 0.08f, Metallic = 0.46f,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            CullMode = BaseMaterial3D.CullModeEnum.Back,
            TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic,
        };
        var floorMat = new StandardMaterial3D
        {
            AlbedoColor = Colors.White, Roughness = 0.15f, Metallic = 0.16f,
            VertexColorUseAsAlbedo = true, CullMode = BaseMaterial3D.CullModeEnum.Back,
        };
        var shrubMat = new StandardMaterial3D
        {
            AlbedoColor = Colors.White, Roughness = 0.88f, Metallic = 0.0f,
            VertexColorUseAsAlbedo = true, CullMode = BaseMaterial3D.CullModeEnum.Back,
        };
        var glowMat = new ShaderMaterial
        {
            Shader = new Shader
            {
                Code = """
                    shader_type spatial;
                    render_mode cull_disabled;
                    uniform float night = 0.0;
                    void fragment(){
                        ALBEDO = vec3(0.98, 0.90, 0.76);
                        ROUGHNESS = 0.25;
                        EMISSION = vec3(1.0, 0.80, 0.48) * mix(0.55, 3.4, night);
                    }
                    """
            }
        };
        glowMat.SetShaderParameter("night", night ? 1f : 0f);

        var interiorMats = new ShaderMaterial[3];
        for (int i = 0; i < 3; i++)
        {
            var tex = LoadTex($"lobby_interior_{i}.png");
            var m = new ShaderMaterial
            {
                Shader = new Shader
                {
                    Code = """
                        shader_type spatial;
                        render_mode cull_disabled;
                        uniform sampler2D tex : source_color, filter_linear_mipmap_anisotropic, repeat_disable;
                        uniform float night = 0.0;
                        void fragment(){
                            vec3 c = texture(tex, UV).rgb;
                            ALBEDO = c * 0.86;
                            ROUGHNESS = 0.40;
                            METALLIC = 0.03;
                            EMISSION = c * mix(0.30, 1.38, night);
                        }
                        """
                }
            };
            if (tex != null) m.SetShaderParameter("tex", tex);
            m.SetShaderParameter("night", night ? 1f : 0f);
            interiorMats[i] = m;
        }

        // Parse rows
        var rows = new List<LobbyRow>();
        foreach (string raw in File.ReadLines(csvFull))
        {
            string line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            string[] f = line.Split(',');
            if (f.Length < 23 || !int.TryParse(f[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int id)) continue;
            float F(int i) => float.Parse(f[i], CultureInfo.InvariantCulture);
            rows.Add(new LobbyRow(id, f[1], F(2), F(3), F(4), F(5), F(6), F(7), F(8), F(9),
                (int)F(10), (int)F(11), (int)F(12), (int)F(13), f[14] == "1", F(15), F(16), F(17), f[22],
                f.Length <= 23 || f[23] == "1"));
        }

        // Spatial batch cells (160m) for shared PBR materials; interior meshes per lobby for its mural texture.
        var cells = new Dictionary<(int, int), BatchSet>();
        BatchSet CellFor(Vector3 p)
        {
            var k = (Mathf.FloorToInt(p.X / 160f), Mathf.FloorToInt(p.Z / 160f));
            if (!cells.TryGetValue(k, out var cs)) cells[k] = cs = new BatchSet();
            return cs;
        }

        Color stoneLight = new("#efe2cb"), stoneWarm = new("#cbb595"), stoneMid = new("#ad9d85"), stoneDark = new("#746b60");
        Color bronze = new("#4a4036"), darkSteel = new("#2d3237"), champagne = new("#c5ad82"), steel = new("#c9ced2");

        int built = 0, skippedEnvelope = 0, lightsPlaced = 0;
        var labelNodes = new List<Label3D>();

        foreach (var r in rows)
        {
            var lb = new LobbyBuilder(r.Cx, r.Cz, r.Nx, r.Nz);
            // Runtime secondary safety check: canopy outer envelope must clear carriageway.
            bool envelopeOk = true;
            float hwC = r.Width * 0.5f + 0.85f;
            foreach (float sgn in new[] { -1f, 1f })
            {
                Vector3 cp = lb.P(sgn * hwC, Ground + 0.1f, r.CanopyLen);
                if (!HarbourPublicSpace.ClearOfCarriageway(world, cp, 1.35f)) envelopeOk = false;
            }
            if (!envelopeOk) { skippedEnvelope++; continue; }

            var g = CellFor(lb.Origin);
            var ib = new BatchSet(); // per-lobby interior detail (shrub & glow use shared; interior mesh separate)

            float w = r.Width;
            float halfW = w * 0.5f;
            float wIn = w - 2.30f; // inner span between outer monumental piers
            float zGlass = GlassZ;
            float topGlass = 9.28f;

            // ---------- 1. Closed vestibule floor, plinth, side walls, back box ----------
            // Base course (贴地 4.80-4.90m) and polished interior floor slab to 5.00m
            lb.Box(g.Stone, new(0f, 4.85f, 1.50f), new(w + 0.65f, 0.14f, 3.35f), stoneDark);
            lb.Box(g.Floor, new(0f, 4.95f, 1.38f), new(w - 0.30f, 0.10f, 2.62f), new("#9a9288"));
            // Front threshold step apron in front of glass door line
            lb.Box(g.Stone, new(0f, 4.87f, zGlass + 0.34f), new(w + 0.30f, 0.18f, 0.62f), stoneMid);

            // Back closure solid wall (behind mural) + mural quad (inset 1.70m behind glass)
            lb.Box(g.Stone, new(0f, 7.12f, BackZ - 0.12f), new(w + 0.25f, 5.05f, 0.24f), stoneMid);
            {
                float bw = w - 1.15f, bh = 4.28f;
                float y0 = FloorY, y1 = FloorY + bh;
                float aspect = bw / bh, texAspect = 2.5f;
                float uSpan = 1f, vSpan = 1f;
                if (aspect > texAspect) vSpan = texAspect / aspect; else uSpan = aspect / texAspect;
                float u0 = (1f - uSpan) * 0.5f, v0 = (1f - vSpan) * 0.5f;
                Vector3 bl = lb.P(-bw * 0.5f, y0, BackZ), br = lb.P(bw * 0.5f, y0, BackZ);
                Vector3 tr = lb.P(bw * 0.5f, y1, BackZ), tl = lb.P(-bw * 0.5f, y1, BackZ);
                ib.Interior.QuadUV(bl, br, tr, tl, new(u0, v0 + vSpan), new(u0 + uSpan, v0 + vSpan),
                    new(u0 + uSpan, v0), new(u0, v0), Colors.White, lb.Normal);
            }

            // Closed granite side box walls (from host facade to glass plane) with interior warm lining & exterior pilaster
            foreach (float sgn in new[] { -1f, 1f })
            {
                float lx = sgn * (halfW - 0.32f);
                lb.Box(g.Stone, new(lx, 7.10f, (0.25f + zGlass) * 0.5f + 0.05f), new(0.64f, 4.76f, zGlass - 0.18f), stoneWarm);
                // interior stone lining panel + warm vertical LED strip inside side wall
                lb.Box(g.Stone, new(lx - sgn * 0.34f, 7.12f, 1.25f), new(0.06f, 4.2f, 1.55f), stoneLight);
                lb.Box(g.Glow, new(lx - sgn * 0.38f, 7.12f, 1.25f), new(0.025f, 3.6f, 0.045f), Colors.White);
                // Exterior side wall vertical fluted ribs (visible from side angles)
                for (int k = -1; k <= 1; k++)
                    lb.Box(g.Stone, new(lx + sgn * 0.34f, 7.12f, 1.30f + k * 0.48f), new(0.05f, 4.1f, 0.09f), stoneLight);
            }
            // Interior ceiling slab + warm coffered light strips
            lb.Box(g.Stone, new(0f, 9.33f, 1.28f), new(w - 0.3f, 0.14f, 2.25f), stoneLight);
            for (int ci = -2; ci <= 2; ci++)
                lb.Box(g.Glow, new(ci * (w - 2f) / 5f, 9.25f, 1.32f), new(0.09f, 0.03f, 1.65f), Colors.White);

            // ---------- 2. Monumental granite colonnade piers (base / fluted shaft / capital) ----------
            float pierLz = zGlass + 0.42f;
            void BuildPier(float px, float pw, float pd)
            {
                // 3-tier stepped plinth base from y=4.80 (never floats)
                lb.Box(g.Stone, new(px, 4.88f, pierLz), new(pw + 0.34f, 0.16f, pd + 0.34f), stoneDark);
                lb.Box(g.Stone, new(px, 5.03f, pierLz), new(pw + 0.22f, 0.14f, pd + 0.22f), stoneMid);
                lb.Box(g.Stone, new(px, 5.17f, pierLz), new(pw + 0.10f, 0.14f, pd + 0.10f), stoneLight);
                // shaft
                float shBot = 5.24f, shTop = 8.70f;
                lb.Box(g.Stone, new(px, (shBot + shTop) * 0.5f, pierLz), new(pw, shTop - shBot, pd), stoneWarm);
                // 3 fluted raised fillets on front face and side faces
                for (int f = -1; f <= 1; f++)
                {
                    lb.Box(g.Stone, new(px + f * pw * 0.27f, (shBot + shTop) * 0.5f, pierLz + pd * 0.5f + 0.016f),
                        new(0.085f, shTop - shBot - 0.10f, 0.034f), stoneLight);
                    lb.Box(g.Stone, new(px + f * pw * 0.27f, (shBot + shTop) * 0.5f, pierLz - pd * 0.5f - 0.016f),
                        new(0.085f, shTop - shBot - 0.10f, 0.034f), stoneMid);
                }
                foreach (float sgn in new[] { -1f, 1f })
                    for (int f = -1; f <= 1; f++)
                        lb.Box(g.Stone, new(px + sgn * (pw * 0.5f + 0.016f), (shBot + shTop) * 0.5f, pierLz + f * pd * 0.27f),
                            new(0.032f, shTop - shBot - 0.10f, 0.075f), stoneMid);
                // necking + 3-tier capital
                lb.Box(g.MetalGold, new(px, 8.72f, pierLz), new(pw + 0.05f, 0.045f, pd + 0.05f), champagne);
                lb.Box(g.Stone, new(px, 8.80f, pierLz), new(pw + 0.14f, 0.14f, pd + 0.14f), stoneLight);
                lb.Box(g.Stone, new(px, 8.94f, pierLz), new(pw + 0.28f, 0.14f, pd + 0.28f), stoneWarm);
                lb.Box(g.Stone, new(px, 9.08f, pierLz), new(pw + 0.44f, 0.16f, pd + 0.44f), stoneLight);
            }
            BuildPier(-(halfW - 0.62f), 1.14f, 1.16f);
            BuildPier(halfW - 0.62f, 1.14f, 1.16f);

            // ---------- 3. Revolving door openings & swing door / curtain glass bays ----------
            int nRev = w >= 14.8f ? 2 : 1;
            float[] revCenters = nRev == 2 ? new[] { -3.55f, 3.55f } : new[] { 0f };
            float revHalf = 1.44f;

            // Portal surround + transom over revolving doors
            foreach (float rcx in revCenters)
            {
                BuildRevolvingDoor(lb, g, rcx, zGlass - 0.22f, 1.23f, r.Variant, r.Id);
                // metal jambs + head frame around revolving unit
                foreach (float sgn in new[] { -1f, 1f })
                    lb.Box(g.MetalDark, new(rcx + sgn * revHalf, 6.58f, zGlass), new(0.11f, 3.16f, 0.16f), darkSteel);
                lb.Box(g.MetalDark, new(rcx, 8.15f, zGlass), new(revHalf * 2f + 0.12f, 0.14f, 0.18f), darkSteel);
                // transom glass above revolving door up to canopy beam
                float th = topGlass - 8.22f;
                lb.Box(g.Glass, new(rcx, 8.22f + th * 0.5f, zGlass), new(revHalf * 2f, th, 0.028f), Colors.White);
                lb.Box(g.MetalGold, new(rcx, topGlass - 0.03f, zGlass), new(revHalf * 2f, 0.06f, 0.09f), champagne);
            }

            // Remaining intervals along inner glass line
            float left = -wIn * 0.5f, right = wIn * 0.5f;
            var cuts = new List<float> { left };
            foreach (float rcx in revCenters) { cuts.Add(rcx - revHalf); cuts.Add(rcx + revHalf); }
            cuts.Add(right);
            cuts.Sort();
            int zoneIdx = 0;
            for (int i = 0; i < cuts.Count; i += 2)
            {
                float a = cuts[i], b = cuts[i + 1];
                float len = b - a;
                if (len < 0.45f) continue;
                zoneIdx++;
                if (len < 1.45f)
                {
                    AddFixedGlassBay(lb, g, a, b, zGlass, topGlass, true);
                    continue;
                }
                int nb = Mathf.Max(1, Mathf.RoundToInt(len / 1.80f));
                float bw = len / nb;
                for (int j = 0; j < nb; j++)
                {
                    float ba = a + j * bw, bb = ba + bw;
                    bool makeDoor = nb == 1 || (j % 2 == zoneIdx % 2) || len > 4.2f && (j == 0 || j == nb - 1);
                    if (makeDoor) AddSwingDoorPair(lb, g, (ba + bb) * 0.5f, bw - 0.05f, zGlass);
                    else AddFixedGlassBay(lb, g, ba, bb, zGlass, topGlass, true);
                }
            }

            // ---------- 4. Stone lintel / entablature / dentils & grand canopy ----------
            // Stone lintel connecting piers directly above glass transom under canopy
            lb.Box(g.Stone, new(0f, 9.28f, pierLz), new(w + 0.55f, 0.28f, 1.24f), stoneLight);

            float wCan = w + 1.70f;
            float cLen = r.CanopyLen;
            float czMid = (0.20f + cLen) * 0.5f;
            float cDepth = cLen - 0.20f;
            // Canopy core slab (soffit bottom = CanopyY = 9.48 -> clear height 4.70m)
            lb.Box(g.Stone, new(0f, CanopyY + 0.16f, czMid), new(wCan, 0.32f, cDepth), stoneWarm);
            // Dark metal drip fascia + champagne edge band wrapping outer & side edges
            lb.Box(g.MetalDark, new(0f, CanopyY + 0.17f, cLen + 0.015f), new(wCan + 0.06f, 0.35f, 0.08f), darkSteel);
            lb.Box(g.MetalGold, new(0f, CanopyY + 0.02f, cLen + 0.05f), new(wCan + 0.08f, 0.045f, 0.04f), champagne);
            foreach (float sgn in new[] { -1f, 1f })
            {
                lb.Box(g.MetalDark, new(sgn * (wCan * 0.5f + 0.01f), CanopyY + 0.17f, czMid), new(0.08f, 0.35f, cDepth), darkSteel);
                lb.Box(g.MetalGold, new(sgn * (wCan * 0.5f + 0.03f), CanopyY + 0.02f, czMid), new(0.04f, 0.045f, cDepth), champagne);
            }
            // Coffer ribs under soffit (visible depth detail) + recessed glowing downlight disks
            int nx = Mathf.Clamp(Mathf.RoundToInt(wCan / 2.1f), 4, 9);
            for (int i = 0; i <= nx; i++)
            {
                float x = -wCan * 0.5f + 0.45f + (wCan - 0.9f) * i / nx;
                lb.Box(g.MetalDark, new(x, CanopyY - 0.015f, czMid), new(0.07f, 0.06f, cDepth - 0.3f), bronze);
            }
            for (int zi = 0; zi < 4; zi++)
            {
                float zc = zGlass + 0.55f + (cLen - zGlass - 1.25f) * zi / 3f;
                for (int xi = 0; xi < nx; xi++)
                {
                    float xc = -wCan * 0.5f + 0.45f + (wCan - 0.9f) * (xi + 0.5f) / nx;
                    lb.Cyl(g.Glow, new(xc, CanopyY - 0.02f, zc), 0.085f, 0.085f, 0.035f, 16, Colors.White);
                }
            }

            // Upper entablature / sign band: stepped architrave + frieze + dentil mouldings + projecting cornice
            lb.Box(g.Stone, new(0f, 9.92f, cLen - 0.06f), new(wCan, 0.24f, 0.34f), stoneLight);
            lb.Box(g.Stone, new(0f, 10.38f, cLen - 0.08f), new(wCan - 0.1f, 0.68f, 0.28f), stoneMid);
            // Dentil blocks under cornice (real geometry, classic HK granite portico detail)
            int nd = Mathf.Clamp(Mathf.FloorToInt((wCan - 0.4f) / 0.30f), 20, 70);
            for (int di = 0; di < nd; di++)
            {
                float dx = -(nd - 1) * 0.30f * 0.5f + di * 0.30f;
                lb.Box(g.Stone, new(dx, 10.78f, cLen + 0.02f), new(0.14f, 0.13f, 0.16f), stoneLight);
            }
            lb.Box(g.Stone, new(0f, 10.91f, cLen + 0.06f), new(wCan + 0.34f, 0.13f, 0.56f), stoneLight);
            lb.Box(g.Stone, new(0f, 11.04f, cLen - 0.08f), new(wCan + 0.12f, 0.13f, 0.34f), stoneWarm);
            // Entablature side return wings back to building facade (closed cornice around portico)
            foreach (float sgn in new[] { -1f, 1f })
                lb.Box(g.Stone, new(sgn * (wCan * 0.5f - 0.14f), 10.20f, czMid), new(0.28f, 1.45f, cDepth), stoneWarm);
            // Flat top roof closure slab of entablature box (prevents seeing hollow top from elevated view)
            lb.Box(g.Stone, new(0f, 10.90f, czMid), new(wCan - 0.2f, 0.10f, cDepth - 0.2f), stoneMid);

            // Rear parapet + tie rods ONLY when host wall backing is ray-verified at y=11.65m (no floating geometry);
            // otherwise pure cantilevered glass-and-stone roof terrace coping on canopy top slab.
            if (r.ParapetMode)
            {
                lb.Box(g.Stone, new(0f, 11.55f, 0.34f), new(wCan - 0.6f, 1.85f, 0.36f), stoneMid);
                lb.Box(g.MetalDark, new(0f, 12.50f, 0.34f), new(wCan - 0.5f, 0.07f, 0.42f), darkSteel);
                int nfins = Mathf.Clamp(Mathf.RoundToInt((wCan - 2f) / 1.35f), 8, 14);
                for (int fi = 0; fi < nfins; fi++)
                {
                    float fx = -(wCan - 2.4f) * 0.5f + (wCan - 2.4f) * fi / Mathf.Max(1, nfins - 1);
                    lb.Box(g.Stone, new(fx, 11.55f, 0.56f), new(0.22f, 1.80f, 0.14f), stoneLight);
                }
                for (int ti = -2; ti <= 2; ti++)
                {
                    float tx = ti * (wCan - 2.6f) / 4f;
                    Vector3 topA = lb.P(tx, 12.28f, 0.54f);
                    Vector3 botB = lb.P(tx, CanopyY + 0.34f, cLen - 0.42f);
                    lb.Rod(g.MetalGold, topA, botB, 0.028f, 10, steel);
                    lb.BoxB(g.MetalGold, topA, new(0.16f, 0.16f, 0.08f), lb.Orient, champagne);
                }
            }
            else
            {
                // Clean skylight ridge + perimeter metal parapet rail on flat canopy roof (fully closed, no floating wall)
                lb.Box(g.Glass, new(0f, 11.02f, (2.2f + cLen) * 0.5f), new(wCan - 3.0f, 0.14f, Mathf.Max(0.6f, cLen - 2.6f)), Colors.White);
                lb.Box(g.MetalGold, new(0f, 11.12f, 2.2f), new(wCan - 2.9f, 0.06f, 0.08f), champagne);
            }

            // Slender round steel columns near canopy outer corners (checked by ClearOfCarriageway)
            if (r.ColOk)
            {
                foreach (float sgn in new[] { -1f, 1f })
                {
                    float cxL = sgn * (halfW - 0.55f), czL = cLen - 0.55f;
                    Vector3 foot = lb.P(cxL, Ground + 0.05f, czL);
                    if (!HarbourPublicSpace.ClearOfCarriageway(world, foot, 1.45f)) continue;
                    lb.Cyl(g.MetalGold, new(cxL, Ground, czL), 0.15f, 0.15f, 0.12f, 24, steel);
                    lb.Cyl(g.MetalGold, new(cxL, Ground + 0.12f, czL), 0.115f, 0.11f, CanopyY - Ground - 0.22f, 28, steel);
                    lb.Cyl(g.MetalGold, new(cxL, CanopyY - 0.11f, czL), 0.15f, 0.15f, 0.11f, 24, steel);
                    // brass base plinth under column shoe
                    lb.Box(g.Stone, new(cxL, 4.85f, czL), new(0.46f, 0.14f, 0.46f), stoneMid);
                }
            }

            // ---------- 5. Signage lightbox + Label3D ("大堂  LOBBY" + English tower name) ----------
            float signZ = cLen + 0.13f;
            lb.Box(g.MetalGold, new(0f, 10.40f, cLen + 0.07f), new(6.55f, 1.20f, 0.14f), champagne);
            lb.Box(g.MetalDark, new(0f, 10.40f, cLen + 0.14f), new(6.34f, 1.02f, 0.06f), new("#1b1f26"));
            // small glowing accent bars on lightbox ends
            foreach (float sgn in new[] { -1f, 1f })
                lb.Box(g.Glow, new(sgn * 3.02f, 10.40f, cLen + 0.18f), new(0.045f, 0.78f, 0.03f), Colors.White);

            var mainLabel = MakeLabel(lb, "大堂  LOBBY", new Vector3(0f, 10.57f, signZ + 0.045f), 0.54f, 5.7f,
                new Color("#fff1d2"), AppFonts.SansBold);
            root.AddChild(mainLabel);
            labelNodes.Add(mainLabel);
            var subLabel = MakeLabel(lb, r.Name, new Vector3(0f, 10.14f, signZ + 0.045f), 0.22f, 5.7f,
                new Color("#e6cf9d"), AppFonts.SansBold);
            root.AddChild(subLabel);
            labelNodes.Add(subLabel);

            // Brass building-number plaque on right outer pier front face
            float pxR = halfW - 0.62f;
            lb.Box(g.MetalGold, new(pxR + 0.28f, 6.52f, pierLz + 0.535f), new(0.34f, 0.48f, 0.03f), champagne);
            var numLabel = MakeLabel(lb, r.StreetNo.ToString(CultureInfo.InvariantCulture),
                new Vector3(pxR + 0.28f, 6.52f, pierLz + 0.555f), 0.24f, 0.30f, new Color("#2c2216"), AppFonts.SansBold);
            root.AddChild(numLabel);
            labelNodes.Add(numLabel);

            // ---------- 6. Planters with shrubs & stainless bollards ----------
            Color[] greens = { new("#2f5230"), new("#3d6a3b"), new("#4d7c45"), new("#356038") };
            for (int pi = 0; pi < 2; pi++)
            {
                if ((r.PMask & (1 << pi)) == 0) continue;
                float sgn = pi == 0 ? -1f : 1f;
                float px = sgn * (halfW + 0.35f), pz = 3.30f;
                Vector3 foot = lb.P(px, Ground, pz);
                if (!HarbourPublicSpace.ClearOfCarriageway(world, foot, 1.4f)) continue;
                // hollow granite planter: 4 walls + base + rim lip + dark soil + shrub blobs
                lb.Box(g.Stone, new(px, 4.82f + 0.31f, pz), new(1.82f, 0.62f, 0.86f), stoneMid);
                lb.Box(g.Stone, new(px, 5.46f, pz), new(1.94f, 0.09f, 0.98f), stoneLight);
                lb.Box(g.Stone, new(px, 5.49f, pz), new(1.66f, 0.03f, 0.72f), new("#3a3026"));
                for (int k = 0; k < 5; k++)
                {
                    float bx = px + (k - 2) * 0.33f;
                    float bz = pz + (k % 2 == 0 ? 0.06f : -0.06f);
                    Vector3 wc = lb.P(bx, 5.72f + (k % 2) * 0.07f, bz);
                    g.Shrub.Rock(wc, new Vector3(0.52f, 0.52f, 0.54f), r.Id * 31 + k * 7 + pi, greens[(k + pi) % greens.Length], 10, 5);
                }
            }
            for (int bi = 0; bi < 15; bi++)
            {
                if ((r.BMask & (1 << bi)) == 0) continue;
                float xoff = (bi - 7) * 1.8f, zoff = 3.65f;
                Vector3 foot = lb.P(xoff, Ground, zoff);
                if (!HarbourPublicSpace.ClearOfCarriageway(world, foot, 1.55f)) continue;
                lb.Cyl(g.MetalGold, new(xoff, Ground, zoff), 0.115f, 0.115f, 0.07f, 20, steel);
                lb.Cyl(g.MetalGold, new(xoff, Ground + 0.06f, zoff), 0.082f, 0.078f, 0.80f, 24, steel);
                lb.Cyl(g.MetalDark, new(xoff, Ground + 0.78f, zoff), 0.081f, 0.081f, 0.045f, 24, darkSteel);
                lb.Cyl(g.MetalGold, new(xoff, Ground + 0.86f, zoff), 0.078f, 0.05f, 0.05f, 24, steel);
                lb.Cyl(g.MetalGold, new(xoff, Ground + 0.91f, zoff), 0.05f, 0.015f, 0.035f, 24, steel);
            }

            // Interior backdrop mesh committed per lobby with its mural material
            int vIdx = Mathf.Clamp(r.Variant, 0, 2);
            if (!ib.Interior.IsEmpty)
                ib.Interior.Commit(root, $"OfficeLobbyInterior_{r.Id:00}", interiorMats[vIdx], false, true)
                    .VisibilityRangeEnd = 260f;

            // Soft warm porch OmniLight for important near-route lobbies (bounded range & distance fade)
            if (r.RouteDist < 72f && lightsPlaced < 26)
            {
                root.AddChild(new OmniLight3D
                {
                    Name = $"LobbyLight_{r.Id:00}",
                    Position = lb.P(0f, CanopyY - 0.55f, zGlass + 1.15f),
                    LightColor = new Color("#ffd59a"),
                    LightEnergy = night ? 2.3f : 0.85f,
                    OmniRange = 11.0f,
                    OmniAttenuation = 1.35f,
                    ShadowEnabled = false,
                    DistanceFadeEnabled = true,
                    DistanceFadeBegin = 90f,
                    DistanceFadeLength = 35f,
                });
                lightsPlaced++;
            }
            built++;
        }

        // Commit spatially grouped PBR batches
        int drawMeshes = 0;
        foreach (var kv in cells)
        {
            var c = kv.Value;
            string tag = $"{kv.Key.Item1}_{kv.Key.Item2}";
            void Commit(MeshBatch b, string sub, Material m, bool shadow, float rangeEnd)
            {
                if (b.IsEmpty) return;
                b.Commit(root, $"OfficeLobby_{sub}_{tag}", m, shadow, true).VisibilityRangeEnd = rangeEnd;
                drawMeshes++;
            }
            Commit(c.Stone, "Stone", stoneMat, true, 480f);
            Commit(c.MetalGold, "MetalGold", metalGoldMat, true, 420f);
            Commit(c.MetalDark, "MetalDark", metalDarkMat, false, 380f);
            Commit(c.Glass, "Glass", glassMat, false, 340f);
            Commit(c.Floor, "Floor", floorMat, false, 260f);
            Commit(c.Glow, "Glow", glowMat, false, 320f);
            Commit(c.Shrub, "Shrub", shrubMat, true, 220f);
        }

        GD.Print($"[OfficeLobby] built={built} skippedEnvelope={skippedEnvelope} csvRows={rows.Count} " +
                 $"night={night} omniLights={lightsPlaced} sharedMeshes={drawMeshes} labels={labelNodes.Count} " +
                 $"within25_120={rows.Count(x => x.RouteDist >= 25f && x.RouteDist <= 120f)}");
    }

    private static Label3D MakeLabel(LobbyBuilder lb, string text, Vector3 localPos, float height, float maxWidth,
        Color color, Font font)
    {
        const int fontSize = 72;
        Vector2 sz = font.GetStringSize(text, HorizontalAlignment.Left, -1f, fontSize);
        float pixel = Mathf.Min(height / fontSize, maxWidth / Mathf.Max(1f, sz.X));
        return new Label3D
        {
            Font = font,
            Text = text,
            FontSize = fontSize,
            PixelSize = pixel,
            Position = lb.P(localPos.X, localPos.Y, localPos.Z),
            Rotation = new Vector3(0f, lb.Yaw, 0f),
            Modulate = color,
            Shaded = false,
            DoubleSided = false,
            OutlineSize = 0,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            VisibilityRangeEnd = 175f,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
    }

    private static void AddFixedGlassBay(LobbyBuilder lb, BatchSet g, float a, float b, float z, float topY, bool midTransom)
    {
        float w = b - a;
        if (w < 0.18f) return;
        float cx = (a + b) * 0.5f;
        float h = topY - FloorY;
        lb.Box(g.Glass, new(cx, FloorY + h * 0.5f, z), new(w - 0.05f, h - 0.06f, 0.028f), Colors.White);
        // mullions both sides
        lb.Box(g.MetalDark, new(a + 0.03f, FloorY + h * 0.5f, z), new(0.06f, h, 0.11f), new("#34393e"));
        // champagne vertical accent fin on front
        lb.Box(g.MetalGold, new(a + 0.03f, FloorY + h * 0.5f, z + 0.09f), new(0.075f, h, 0.12f), new("#c2a879"));
        if (midTransom)
            lb.Box(g.MetalGold, new(cx, 6.62f, z + 0.015f), new(w, 0.055f, 0.10f), new("#c2a879"));
        lb.Box(g.MetalDark, new(cx, topY - 0.03f, z), new(w, 0.07f, 0.11f), new("#34393e"));
        // low granite kick plinth below curtain glass
        lb.Box(g.Stone, new(cx, FloorY + 0.14f, z), new(w, 0.28f, 0.16f), new("#cfc6b8"));
    }

    private static void AddSwingDoorPair(LobbyBuilder lb, BatchSet g, float cx, float totalW, float z)
    {
        if (totalW < 1.1f)
        {
            AddFixedGlassBay(lb, g, cx - totalW * 0.5f, cx + totalW * 0.5f, z, 9.28f, true);
            return;
        }
        float doorH = 3.16f, yMid = FloorY + doorH * 0.5f;
        float leafW = totalW * 0.5f;
        Color frame = new("#363c42"), gold = new("#bfa574");

        // Outer frame surround + over-door transom glass up to canopy lintel
        lb.Box(g.MetalDark, new(cx, FloorY + doorH + 0.06f, z), new(totalW + 0.08f, 0.12f, 0.15f), frame);
        float thBot = FloorY + doorH + 0.12f, thTop = 9.22f;
        if (thTop > thBot + 0.05f)
            lb.Box(g.Glass, new(cx, (thBot + thTop) * 0.5f, z), new(totalW, thTop - thBot, 0.028f), Colors.White);
        lb.Box(g.MetalDark, new(cx, thTop, z), new(totalW + 0.04f, 0.06f, 0.10f), frame);
        // granite threshold / floor spring plate
        lb.Box(g.Stone, new(cx, FloorY + 0.012f, z), new(totalW + 0.08f, 0.03f, 0.26f), new("#a9a196"));

        for (int side = -1; side <= 1; side += 2)
        {
            float lx = cx + side * (leafW * 0.5f);
            // glass leaf panel (closed thin box)
            lb.Box(g.Glass, new(lx, yMid + 0.04f, z), new(leafW - 0.13f, doorH - 0.24f, 0.026f), Colors.White);
            // outer stile + meeting stile (gold bronze frame)
            lb.Box(g.MetalGold, new(lx - side * (leafW * 0.5f - 0.035f), yMid, z), new(0.07f, doorH, 0.075f), gold);
            lb.Box(g.MetalGold, new(lx + side * (leafW * 0.5f - 0.035f), yMid, z), new(0.07f, doorH, 0.075f), gold);
            // top & bottom kick rails
            lb.Box(g.MetalGold, new(lx, FloorY + doorH - 0.045f, z), new(leafW, 0.09f, 0.075f), gold);
            lb.Box(g.MetalGold, new(lx, FloorY + 0.09f, z), new(leafW, 0.18f, 0.075f), gold);
            // floor spring pivot cap
            lb.Cyl(g.MetalGold, new(lx - side * (leafW * 0.5f - 0.06f), FloorY, z + 0.045f), 0.03f, 0.03f, 0.02f, 12, gold);

            // Vertical stainless pull handle on each leaf near meeting stile (real 3D bar + standoffs)
            float hx = cx + side * 0.14f;
            Vector3 h0 = lb.P(hx, FloorY + 1.05f, z + 0.095f);
            Vector3 h1 = lb.P(hx, FloorY + 1.85f, z + 0.095f);
            lb.Rod(g.MetalGold, h0, h1, 0.017f, 12, new("#dde2e6"));
            foreach (float hy in new[] { FloorY + 1.12f, FloorY + 1.78f })
            {
                Vector3 a0 = lb.P(hx, hy, z + 0.035f), b0 = lb.P(hx, hy, z + 0.095f);
                lb.Rod(g.MetalGold, a0, b0, 0.012f, 10, new("#dde2e6"));
            }
        }
    }

    private static void BuildRevolvingDoor(LobbyBuilder lb, BatchSet g, float cx, float cz, float radius, int variant, int id)
    {
        float y0 = FloorY + 0.04f, h = 3.05f;
        Color gold = new("#c6ac7e"), steel = new("#d4d8dc");

        // Bottom & top stainless annular rings (closed manifold rings, 32 segments)
        lb.ArcShell(g.MetalGold, new(cx, 0f, cz), radius - 0.085f, radius + 0.065f, y0 - 0.04f, 0.075f, 0f, 360f, 32, steel);
        lb.ArcShell(g.MetalGold, new(cx, 0f, cz), radius - 0.11f, radius + 0.09f, y0 + h - 0.10f, 0.14f, 0f, 360f, 32, gold);
        // Top drum cap disk (closed cylinder, 32 sides)
        lb.Cyl(g.MetalGold, new(cx, y0 + h + 0.03f, cz), radius + 0.13f, radius + 0.13f, 0.14f, 32, gold);

        // Curved glass drum enclosure on two opposite flanks (leaves front & back pedestrian openings)
        lb.ArcShell(g.Glass, new(cx, 0f, cz), radius - 0.018f, radius + 0.018f, y0 + 0.03f, h - 0.15f, -52f, 52f, 14, Colors.White);
        lb.ArcShell(g.Glass, new(cx, 0f, cz), radius - 0.018f, radius + 0.018f, y0 + 0.03f, h - 0.15f, 128f, 232f, 14, Colors.White);
        // Vertical drum posts at arc ends
        foreach (float deg in new[] { -52f, 52f, 128f, 232f })
        {
            float a = Mathf.DegToRad(deg);
            float px = cx + Mathf.Cos(a) * radius, pz = cz + Mathf.Sin(a) * radius;
            lb.Cyl(g.MetalGold, new(px, y0, pz), 0.032f, 0.032f, h - 0.10f, 14, steel);
        }

        // Center shaft + pivot hubs
        lb.Cyl(g.MetalGold, new(cx, y0, cz), 0.058f, 0.058f, h - 0.06f, 24, steel);
        lb.Cyl(g.MetalGold, new(cx, y0 + h - 0.11f, cz), 0.26f, 0.26f, 0.05f, 24, gold);
        lb.Cyl(g.MetalGold, new(cx, y0, cz), 0.24f, 0.24f, 0.035f, 24, gold);

        // 3 or 4 real 3D cross glass wings (thin closed glass boxes + leading stiles + rails)
        int wings = variant % 2 == 0 ? 4 : 3;
        float baseDeg = (id * 37) % 120;
        float span = radius - 0.11f, rMid = 0.065f + span * 0.5f;
        for (int k = 0; k < wings; k++)
        {
            float a = Mathf.DegToRad(baseDeg + k * 360f / wings);
            Vector3 dir = new(Mathf.Cos(a), 0f, Mathf.Sin(a));
            Vector3 wingCenter = lb.P(cx, 0f, cz) + new Vector3(dir.X, 0f, dir.Z) * rMid;
            wingCenter.Y = y0 + h * 0.5f - 0.02f;
            // local X along radial direction -> rotation basis with X = dir
            Vector3 wz = Vector3.Up.Cross(dir).Normalized();
            var rot = new Basis(dir, Vector3.Up, wz);
            // glass wing pane (closed box)
            lb.BoxB(g.Glass, wingCenter, new(span, h - 0.18f, 0.024f), rot, Colors.White);
            // outer tip leading edge stile
            Vector3 tip = lb.P(cx, 0f, cz) + new Vector3(dir.X, 0f, dir.Z) * (radius - 0.065f);
            tip.Y = wingCenter.Y;
            lb.BoxB(g.MetalGold, tip, new(0.045f, h - 0.12f, 0.042f), rot, gold);
            // wing top and bottom rails
            foreach (float ry in new[] { y0 + 0.07f, y0 + h - 0.14f })
            {
                Vector3 rp = lb.P(cx, ry, cz) + new Vector3(dir.X, 0f, dir.Z) * rMid;
                lb.BoxB(g.MetalGold, rp, new(span, 0.045f, 0.04f), rot, gold);
            }
        }
    }
}
