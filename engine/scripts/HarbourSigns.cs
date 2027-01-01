using System.Collections.Generic;
using Godot;

namespace ApexOverflowNative;

internal static class HarbourSigns
{
    private static readonly (string English,string Chinese,string Other,string Second)[] Places =
    [
        ("Man Yiu Street","民 耀 街","Central","中 環"),
        ("Chater Road","遮 打 道","Admiralty","金 鐘"),
        ("Hennessy Road","軒 尼 詩 道","Wan Chai","灣 仔"),
        ("Convention Avenue","會 議 道","Cross Harbour Tunnel","海 底 隧 道"),
        ("Chatham Road South","漆 咸 道 南","Tsim Sha Tsui","尖 沙 咀"),
        ("Canton Road","廣 東 道","Ferry Street","渡 船 街"),
        ("Cherry Street","櫻 桃 街","West Kowloon","西 九 龍"),
        ("West Kowloon Highway","西 九 龍 公 路","Western Crossing","西 區 海 底 隧 道")
    ];
    internal static CheckpointGate Build(CheckpointGate gate)
    {
        var info=gate.Info;
        info.PostRadius=.32f; info.PostHeight=9.25f; info.ArchClearance=5.82f;
        var metal=new MeshBatch();var face=new MeshBatch();var lights=new MeshBatch();
        Color steel=new("#87929c"), rim=new("#e3ecec"), bolt=new("#485765"),blue=new("#054789");
        float span=info.HalfSpan;
        void Beam(Vector3 a,Vector3 b,float radius)
        {
            var v=(b-a).Normalized();var u=v.Cross(Vector3.Up).Normalized();var w=v.Cross(u);
            Vector3 Edge(int i)=>radius*(u*Mathf.Cos(i*Mathf.Tau/16)+w*Mathf.Sin(i*Mathf.Tau/16));
            for(int i=0;i<16;i++) metal.Quad(a+Edge(i),b+Edge(i),b+Edge(i+1),a+Edge(i+1),steel);
        }
        foreach(int side in new[]{-1,1})
        {
            float x=span*side;
            metal.Cylinder(new(x,-.32f,0),.26f,.21f,9.58f,48,steel);
            for(int i=0;i<6;i++)
            {
                float y=i==0?.08f:5.6f+i*.68f;
                metal.Cylinder(new(x,y,0),.32f,.32f,.075f,48,rim);
                for(int j=0;j<12;j++)metal.Cylinder(new(x+.281f*Mathf.Cos(j*Mathf.Pi/6),y+.075f,.281f*Mathf.Sin(j*Mathf.Pi/6)),.024f,.024f,.04f,10,bolt);
            }
            metal.Box(new(x,.38f,0),new(.62f,.82f,.7f),new("#babab2"));
            for(int j=0;j<4;j++)metal.Box(new(x,.16f+j*.18f,-.36f),new(.61f,.17f,.035f),j%2==0?new("#ffd33a"):new("#1a2124"));
        }
        foreach(float z in new[]{-.24f,.24f})
        {
            foreach(float y in new[]{6.21f,8.78f}) Beam(new(-span,y,z),new(span,y,z),.105f);
            for(int i=0;i<18;i++)
            {
                float x=-span+i*span/9f;
                Beam(new(x,6.21f,z),new(x+span/9,8.78f,z),.047f);
                Beam(new(x,8.78f,z),new(x+span/9,6.21f,z),.047f);
            }
        }
        var dest=Places[info.Index];
        void Text(string text,float x,float y,float height)
        {
            var font=AppFonts.SansBold;
            float width=font.GetStringSize(text,HorizontalAlignment.Left,-1,88).X;
            gate.AddChild(new Label3D{Text=text,Font=font,FontSize=88,PixelSize=Mathf.Min(height/88,5.54f/width),
                Position=new(x,y,-.687f),Rotation=new(0,Mathf.Pi,0),DoubleSided=false,OutlineSize=0,VisibilityRangeEnd=280});
        }
        for(int i=0;i<2;i++)
        {
            float x=i==0?3.08f:-3.08f;
            metal.Box(new(x,7.54f,-.42f),new(6.1f,3.45f,.17f),steel);
            face.Box(new(x,7.54f,-.535f),new(6.04f,3.39f,.07f),rim);
            face.Box(new(x,7.54f,-.60f),new(5.88f,3.23f,.075f),blue);
            Text(i==0?dest.English:dest.Other,x,8.54f,.62f);
            Text(i==0?dest.Chinese:dest.Second,x,7.6f,.71f);
            face.Box(new(x,6.76f,-.653f),new(.18f,.49f,.025f),Colors.White);
            face.Tri(new(x-.47f,6.64f,-.67f),new(x+.47f,6.64f,-.67f),new(x,6.15f,-.67f),Colors.White,Vector3.Forward);
            for(int j=0;j<9;j++)
            {
                float u=x+(j-4)*.68f;
                metal.Box(new(u,7.54f,-.31f),new(.057f,3.4f,.11f),rim);
                for(int k=0;k<8;k++)metal.Cylinder(new(u,6.01f+k*.42f,-.24f),.024f,.024f,.035f,12,bolt);
            }
            for(int j=-1;j<=1;j++)
            {
                metal.Box(new(x+j*1.85f,9.38f,-.8f),new(.085f,.09f,1.7f),steel);
                metal.Box(new(x+j*1.85f,9.32f,-1.55f),new(.87f,.15f,.28f),bolt);
                lights.Box(new(x+j*1.85f,9.23f,-1.55f),new(.8f,.04f,.23f),Colors.White);
            }
        }
        metal.Commit(gate,"GantrySteel",MeshBatch.VertexColorMaterial(.48f,.46f));
        var sheeting=MeshBatch.VertexColorMaterial(.58f);sheeting.ShadingMode=BaseMaterial3D.ShadingModeEnum.Unshaded;
        face.Commit(gate,"ReflectivePanels",sheeting,false);
        var light=MeshBatch.EmissiveMaterial(Colors.White,1.3f);
        lights.Commit(gate,"PanelLamps",light,false);
        gate.BindLabelState(Colors.White,Colors.White,Colors.White,Colors.White,null,null,null,null);
        gate.BindLightMaterials(light,light,light);
        gate.TriangleCount=RuntimeAssets.CountTriangles(gate);
        return gate;
    }
}

/// <summary>
/// 香港街頭店鋪招牌生成器：分業態水平檐口燈箱、懸挑豎招牌/橫燈箱與押店葫蘆金錢招牌。
/// 貼圖來自 tools/03_materials/hongkong_signs/generate_sign_atlas.py 生成的原創繁體中文圖集，
/// 每個圖集槽位與實體招牌面保持精確相同的寬高比，字不重樣、不拉伸、正反兩面均正向不鏡像。
/// </summary>
internal static class HarbourShopSigns
{
    internal readonly struct Bay
    {
        internal readonly Vector3 P, Normal, Right;
        internal readonly float Yaw, GroundY, FasciaLift, Width;
        internal readonly int Station, Key, Stamp;
        internal Bay(Vector3 p, Vector3 normal, float yaw, int station, int key, int stamp,
            float groundY = -999f, float fasciaLift = 1.17f, float width = 0f)
        {
            P = p; Normal = normal; Right = Vector3.Up.Cross(normal).Normalized();
            Yaw = yaw; Station = station; Key = key; Stamp = stamp;
            GroundY = groundY < -100f ? p.Y - 1.45f : groundY;
            FasciaLift = fasciaLift;
            Width = width;
        }
    }

    private static ImageTexture? _fasciaTex, _bladeTex;

    private static ImageTexture? LoadAtlas(string resPath, ref ImageTexture? cache)
    {
        if (cache != null) return cache;
        string path = RuntimeAssets.Resolve(resPath);
        if (!System.IO.File.Exists(path)) { GD.PushError($"[HarbourSigns] missing texture {path}"); return null; }
        using var img = Image.LoadFromFile(path);
        if (img == null || img.IsEmpty()) { GD.PushError($"[HarbourSigns] failed to load {path}"); return null; }
        img.GenerateMipmaps();
        cache = ImageTexture.CreateFromImage(img);
        return cache;
    }

    // Slot rectangles in pixel space (2048x2048), identical to generate_sign_atlas.py.
    private static readonly (int X, int Y, int W, int H)[] FasciaRects =
    [
        (0,0,1024,256),(1024,0,1024,256),(0,256,1024,256),(1024,256,1024,256),
        (0,512,1024,288),(1024,512,1024,288),(0,800,1024,288),(1024,800,1024,288),
        (0,1088,1024,320),(1024,1088,1024,320),(0,1408,1024,320),(1024,1408,1024,320),
        (0,1728,1024,320),(1024,1728,1024,320)
    ];
    private static readonly (int X, int Y, int W, int H)[] BladeRects =
    [
        (8,0,320,1120),(348,0,320,1120),(688,0,320,1120),(1028,0,320,1120),(1368,0,320,1120),(1708,0,320,1120),
        (0,1136,672,480),(688,1136,672,480),(1376,1136,672,480),
        (16,1632,384,384),(420,1632,384,384),(824,1632,384,384),(1228,1632,384,384),(1632,1632,384,384)
    ];

    private static StandardMaterial3D SignMaterial(Texture2D tex, float nightEmission)
    {
        return new StandardMaterial3D
        {
            AlbedoTexture = tex,
            Roughness = 0.40f,
            Metallic = 0.03f,
            MetallicSpecular = 0.24f,
            TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic,
            EmissionEnabled = nightEmission > 0.001f,
            EmissionOperator = BaseMaterial3D.EmissionOperatorEnum.Multiply,
            Emission = Colors.White,
            EmissionTexture = tex,
            EmissionEnergyMultiplier = nightEmission,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled
        };
    }

    private static void SlotUv((int X, int Y, int W, int H) r, out Vector2 uv0, out Vector2 uv1)
    {
        const float inv = 1f / 2048f;
        // 3px inset avoids any cross-slot bleeding with mipmap filtering.
        uv0 = new Vector2((r.X + 3) * inv, (r.Y + 3) * inv);
        uv1 = new Vector2((r.X + r.W - 3) * inv, (r.Y + r.H - 3) * inv);
    }

    // Quad with exact corner-to-UV binding; MeshBatch.QuadUV preserves this pairing when fixing winding.
    private static void FaceQuad(MeshBatch b, Vector3 center, Vector3 normal, float w, float h,
        (int X, int Y, int W, int H) rect)
    {
        Vector3 r = Vector3.Up.Cross(normal).Normalized();
        Vector3 tl = center - r * (w * 0.5f) + Vector3.Up * (h * 0.5f);
        Vector3 tr = center + r * (w * 0.5f) + Vector3.Up * (h * 0.5f);
        Vector3 br = center + r * (w * 0.5f) - Vector3.Up * (h * 0.5f);
        Vector3 bl = center - r * (w * 0.5f) - Vector3.Up * (h * 0.5f);
        SlotUv(rect, out Vector2 u0, out Vector2 u1);
        b.QuadUV(tl, tr, br, bl, new Vector2(u0.X, u0.Y), new Vector2(u1.X, u0.Y),
            new Vector2(u1.X, u1.Y), new Vector2(u0.X, u1.Y), Colors.White, normal);
    }

    private static int HashOf(float a, float b, int c)
    {
        unchecked
        {
            uint h = (uint)(int)(a * 13.7f) * 374761393u + (uint)(int)(b * 17.3f) * 668265263u + (uint)c * 2246822519u;
            h ^= h >> 13; h *= 1274126177u; h ^= h >> 16;
            return (int)(h & 0x7fffffff);
        }
    }

    internal static void Build(RaceWorld world, List<Bay> bays)
    {
        if (bays.Count == 0) return;
        const string root = "res://assets/models/hongkong/routes/signs/";
        var fasciaTex = LoadAtlas(root + "sign_fascia_atlas.png", ref _fasciaTex);
        var bladeTex = LoadAtlas(root + "sign_blade_atlas.png", ref _bladeTex);
        if (fasciaTex == null || bladeTex == null) return;

        bool night = world.CurrentStyle.Night || !HarbourTime.Instance.Day;
        // With --hk-day both are false; without it both indicate night. Guard against partial setting.
        if (System.Array.Exists(OS.GetCmdlineUserArgs(), a => a == "--hk-day")) night = false;
        var fasciaMat = SignMaterial(fasciaTex, night ? 0.62f : 0.0f);
        var bladeLightMat = SignMaterial(bladeTex, night ? 0.72f : 0.0f);
        var bladeNeonMat = SignMaterial(bladeTex, night ? 1.85f : 0.0f);
        static bool IsNeonBlade(int brand) => brand is 0 or 2 or 4 or 13;
        var cabinetMat = MeshBatch.VertexColorMaterial(.46f, .34f);

        var cabinets = new Dictionary<int, MeshBatch>();
        var fasciaFaces = new Dictionary<int, MeshBatch>();
        var bladeFaces = new Dictionary<int, MeshBatch>();
        var bladeNeonFaces = new Dictionary<int, MeshBatch>();
        MeshBatch Cab(int key) { if (!cabinets.TryGetValue(key, out var b)) cabinets[key] = b = new MeshBatch(); return b; }
        MeshBatch FF(int key) { if (!fasciaFaces.TryGetValue(key, out var b)) fasciaFaces[key] = b = new MeshBatch(); return b; }
        MeshBatch BF(int key, int brand)
        {
            if (IsNeonBlade(brand))
            {
                if (!bladeNeonFaces.TryGetValue(key, out var nb)) bladeNeonFaces[key] = nb = new MeshBatch();
                return nb;
            }
            if (!bladeFaces.TryGetValue(key, out var b)) bladeFaces[key] = b = new MeshBatch();
            return b;
        }

        Color lightRim = new("#b7bec6"), darkRim = new("#353b44"), bronze = new("#6f5a36");
        Color RimFor(int brand) => brand switch
        {
            4 or 9 or 11 or 12 => bronze,
            0 or 1 or 6 or 13 => darkRim,
            _ => lightRim
        };

        // Spatial hash over ground-floor retail bays for O(N) collinear bay clustering.
        var grid = new Dictionary<(int, int), List<int>>();
        static (int, int) Cell(Vector3 p) => ((int)Mathf.Floor(p.X / 8f), (int)Mathf.Floor(p.Z / 8f));
        for (int i = 0; i < bays.Count; i++)
        {
            var c = Cell(bays[i].P);
            if (!grid.TryGetValue(c, out var list)) grid[c] = list = new List<int>();
            list.Add(i);
        }

        var used = new bool[bays.Count];
        var placedFascia = new List<(Vector3 P, int Brand)>();
        // Oriented 2D footprint on the street plane: (center, right, normal, halfRight, halfNormal, minY, maxY)
        var placedBlades = new List<(Vector2 C, Vector2 R, Vector2 N, float HR, float HN, float MinY, float MaxY)>();
        static bool Overlap2D(Vector2 aC, Vector2 aR, Vector2 aN, float aHR, float aHN,
            Vector2 bC, Vector2 bR, Vector2 bN, float bHR, float bHN)
        {
            Vector2 d = bC - aC;
            for (int k = 0; k < 4; k++)
            {
                Vector2 ax = k switch { 0 => aR, 1 => aN, 2 => bR, _ => bN };
                float proj = Mathf.Abs(d.Dot(ax));
                float ra = aHR * Mathf.Abs(aR.Dot(ax)) + aHN * Mathf.Abs(aN.Dot(ax));
                float rb = bHR * Mathf.Abs(bR.Dot(ax)) + bHN * Mathf.Abs(bN.Dot(ax));
                if (proj > ra + rb) return false;
            }
            return true;
        }
        int fasciaCount = 0, bladeCount = 0, rejRoute = 0, rejOverlap = 0;

        void AddBlade(int brand, Vector3 wallBase, Vector3 normal, float yaw, int key, int seed, float rightOffset, float groundY, float clearAboveGroundRef)
        {
            var right = Vector3.Up.Cross(normal).Normalized();
            int hsh = HashOf(wallBase.X + rightOffset * 7.1f, wallBase.Z, seed + 91);
            float h, faceW, zInner, thick;
            if (brand < 6)
            {
                h = 4.2f + (hsh % 5) * 0.18f;                 // 4.2–4.92m tall blade
                faceW = h * (2f / 7f);                         // exact 320:1120 slot ratio
                zInner = 1.05f; thick = 0.44f;
            }
            else if (brand < 9)
            {
                h = 1.70f + (hsh % 3) * 0.10f;                 // 1.70–1.90m tall compact lightbox
                faceW = h * 1.4f;                              // exact 672:480 ratio
                zInner = 0.95f; thick = 0.46f;
            }
            else
            {
                h = 1.80f + (hsh % 3) * 0.12f;                 // 1.80–2.04m square badge
                faceW = h; thick = 0.44f;
                zInner = 1.0f;
            }
            // Hong Kong street clearance: >=5.8m over carriageway; we hold >=6.2m above pavement.
            // Unified ground-floor bays sit above a 3.15m fascia band: keep blades closer above fascia.
            bool unified = clearAboveGroundRef > 2f;
            float clearAboveGround = unified
                ? 5.65f + ((hsh >> 3) % 5) * 0.34f
                : 6.2f + ((hsh >> 3) % 7) * 1.05f;
            float bottomY = groundY + clearAboveGround;
            float centerY = bottomY + h * 0.5f;
            float zc = zInner + faceW * 0.5f;
            Vector3 center = wallBase + right * rightOffset + normal * zc;
            center.Y = centerY;

            // Keep clear of main carriageway envelope horizontally and vertically.
            Vector3 outer = center + normal * (faceW * 0.5f);
            Vector3 inner = center - normal * (faceW * 0.5f);
            var ro = world.Route.Project(outer);
            var ri = world.Route.Project(inner);
            float halfW = Mathf.Max(world.Route.HalfWidthAt(ro.S), world.Route.HalfWidthAt(ri.S));
            float dOut = new Vector2(outer.X - ro.Point.X, outer.Z - ro.Point.Z).Length();
            float dIn = new Vector2(inner.X - ri.Point.X, inner.Z - ri.Point.Z).Length();
            if (Mathf.Min(dOut, dIn) < halfW + 1.5f || bottomY - groundY < 5.6f)
            { rejRoute++; return; }

            // Oriented footprint overlap check (allows staggered upper/lower layers like Mong Kok).
            Vector2 r2 = new Vector2(right.X, right.Z), n2 = new Vector2(normal.X, normal.Z);
            Vector2 c2 = new Vector2(center.X, center.Z);
            float hr = thick * 0.5f + 0.35f, hn = faceW * 0.5f + 0.45f;
            float minY = bottomY - 0.35f, maxY = bottomY + h + 0.35f;
            Vector2 bc2 = c2;
            for (int i = 0; i < placedBlades.Count; i++)
            {
                var b = placedBlades[i];
                if (maxY < b.MinY || minY > b.MaxY) continue;
                if (Overlap2D(c2, r2, n2, hr, hn, b.C, b.R, b.N, b.HR, b.HN))
                { rejOverlap++; return; }
            }
            var box = (bc2, r2, n2, hr, hn, minY, maxY);

            placedBlades.Add(box);
            var cab = Cab(key);
            Color rim = RimFor(brand);
            cab.Box(center, new Vector3(thick, h + 0.06f, faceW + 0.06f), rim, yaw);
            var bf = BF(key, brand);
            // Two large faces (+right / -right) — viewer-right is Up x outwardNormal so neither is mirrored.
            FaceQuad(bf, center + right * (thick * 0.5f + 0.008f), right, faceW, h, BladeRects[brand]);
            FaceQuad(bf, center - right * (thick * 0.5f + 0.008f), -right, faceW, h, BladeRects[brand]);

            // Galvanized steel support frame: two horizontal arms + wall mounting stanchion plate.
            Color steel = new("#3f464e");
            Vector3 armA = wallBase + right * rightOffset + Vector3.Up * (centerY + h * 0.33f - wallBase.Y);
            Vector3 armB = wallBase + right * rightOffset + Vector3.Up * (centerY - h * 0.33f - wallBase.Y);
            float armLen = zInner + faceW * 0.36f;
            foreach (Vector3 armBase in new[] { armA, armB })
            {
                Vector3 ac = armBase + normal * (armLen * 0.5f);
                cab.Box(ac, new Vector3(0.065f, 0.065f, armLen), steel, yaw);
            }
            Vector3 stanchion = wallBase + right * rightOffset + Vector3.Up * (centerY - wallBase.Y) + normal * 0.12f;
            cab.Box(stanchion, new Vector3(0.11f, h * 0.72f, 0.10f), steel, yaw);
            bladeCount++;
        }

        for (int i = 0; i < bays.Count; i++)
        {
            if (used[i]) continue;
            Bay a = bays[i];
            bool individual = a.FasciaLift > 2f;
            var ci = Cell(a.P);
            var neighbors = new List<(int Idx, float T)>();
            if (!individual)
            for (int ox = -1; ox <= 1; ox++)
            for (int oz = -1; oz <= 1; oz++)
            {
                if (!grid.TryGetValue((ci.Item1 + ox, ci.Item2 + oz), out var list)) continue;
                foreach (int j in list)
                {
                    if (j == i || used[j]) continue;
                    Bay b = bays[j];
                    Vector3 d = b.P - a.P;
                    d.Y = 0;
                    if (d.LengthSquared() > 7.5f * 7.5f) continue;
                    if (Mathf.Abs(a.Normal.Dot(b.Normal)) < 0.985f) continue;
                    if (Mathf.Abs(d.Dot(a.Normal)) > 0.85f) continue; // same facade plane
                    float t = d.Dot(a.Right);
                    if (Mathf.Abs(t) > 7.2f) continue;
                    neighbors.Add((j, t));
                }
            }
            neighbors.Sort((x, y) => Mathf.Abs(x.T).CompareTo(Mathf.Abs(y.T)));
            var members = new List<int> { i };
            float minT = 0f, maxT = 0f;
            foreach (var (idx, t) in neighbors)
            {
                if (members.Count >= 3) break;
                float nMin = Mathf.Min(minT, t), nMax = Mathf.Max(maxT, t);
                if (nMax - nMin > 5.4f) continue;
                members.Add(idx); minT = nMin; maxT = nMax;
            }
            foreach (int m in members) used[m] = true;

            int hash = HashOf(a.P.X, a.P.Z, a.Station);
            int brand = hash % 14;
            foreach (var (fp, fb) in placedFascia)
                if (fp.DistanceSquaredTo(a.P) < 14f * 14f && fb == brand) { brand = (brand + 5) % 14; break; }
            placedFascia.Add((a.P, brand));

            // Fascia dimensions exactly preserve the slot's aspect ratio.
            var slot = FasciaRects[brand];
            float ar = slot.W / (float)slot.H;
            float fh, fw, maxW;
            if (individual)
            {
                // One fascia sign directly centred over each shop bay, sized to fit its module width.
                maxW = a.Width > 1f ? a.Width + 0.18f : 5.4f;
                fh = Mathf.Clamp(1.34f + (hash % 4) * 0.04f, 0.95f, 1.48f);
                fw = fh * ar;
                if (fw > maxW) { fw = maxW; fh = fw / ar; }
                if (fh < 0.88f) continue;
            }
            else
            {
                fh = 1.28f + (hash % 5) * 0.055f;
                fw = fh * ar;
                maxW = (maxT - minT) + 3.7f;
                if (fw > maxW) { fw = maxW; fh = fw / ar; }
                if (fh < 1.02f) continue;
            }

            float midT = (minT + maxT) * 0.5f;
            Vector3 baseP = new Vector3(a.P.X, a.GroundY, a.P.Z) + a.Right * midT;
            float ycLocal = a.FasciaLift + fh * 0.5f;  // sits on the shopfront cornice ledge at FasciaLift
            Vector3 g = baseP + Vector3.Up * ycLocal + a.Normal * 0.84f;
            var cab = Cab(a.Key);
            cab.Box(g, new Vector3(fw + 0.07f, fh + 0.07f, 0.32f), RimFor(brand), a.Yaw);
            // Short support stubs between cornice and sign bottom (anchored on the cornice top).
            foreach (float sx in new[] { -fw * 0.34f, fw * 0.34f })
                cab.Box(baseP + a.Right * sx + Vector3.Up * (a.FasciaLift - 0.08f) + a.Normal * 0.78f, new Vector3(0.08f, 0.16f, 0.36f), darkRim, a.Yaw);
            FaceQuad(FF(a.Key), g + a.Normal * 0.168f, a.Normal, fw, fh, slot);
            fasciaCount++;

            // Projecting blade attached to the same shop: probability & brand matched to trade.
            bool dense = a.Station >= 8000 && a.Station < 14500;
            int chance = Mathf.Abs(HashOf(a.P.Z, a.P.X, brand * 31)) % 100;
            if (chance < (dense ? 82 : 70))
            {
                float off = (chance % 3 == 0) ? (fw * 0.5f + 0.15f) * (chance % 2 == 0 ? 1f : -1f) : midT * 0.35f;
                AddBlade(brand, baseP, a.Normal, a.Yaw, a.Key, hash, off, a.GroundY, a.FasciaLift);
            }
        }

        foreach (var kv in cabinets)
            kv.Value.Commit(world, $"HKSignCabinet_{kv.Key}", cabinetMat, true).VisibilityRangeEnd = 320f;
        foreach (var kv in fasciaFaces)
            kv.Value.Commit(world, $"HKSignFascia_{kv.Key}", fasciaMat, false).VisibilityRangeEnd = 360f;
        foreach (var kv in bladeFaces)
            kv.Value.Commit(world, $"HKSignBlade_{kv.Key}", bladeLightMat, false).VisibilityRangeEnd = 440f;
        foreach (var kv in bladeNeonFaces)
            kv.Value.Commit(world, $"HKSignNeon_{kv.Key}", bladeNeonMat, false).VisibilityRangeEnd = 480f;

        GD.Print($"[HarbourSigns] bays={bays.Count} fascia={fasciaCount} blades={bladeCount} night={night} rejRoute={rejRoute} rejOverlap={rejOverlap}");
    }
}
