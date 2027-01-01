using Godot;
using System;
using System.Collections.Generic;
using System.Globalization;

namespace ApexOverflowNative;

/// <summary>
/// 香港統一一樓門面系統：讀取離線從 kowloon.bin / night-district.bin 真實牆面與落地面輪廓計算並通過
/// 牆體射線支撐、道路包絡、視線可達檢查的 curbside-shops.csv。
/// 每個鋪位都是自帶深色閉合背板（貼緊外牆 lz=0）、側壁/柱網、地面門檻、頂楣與腰線的閉合小模塊：
///   kind 0 零售玻璃櫥窗鋪（內景貼圖+3D 展台商品+鋁框玻璃門+把柄+筒燈，部分帶條紋雨棚）
///   kind 1 餐飲茶餐廳鋪（內景+3D 展台+條紋伸縮雨棚與斜撑杆）
///   kind 2 寫字樓/住宅大堂入口（石材柱框、雙開玻璃門、電梯大堂內景、大堂銘牌）——約20% 真實間隔
///   kind 3 捲閘鋪（原創高清金屬捲閘貼圖、捲閘箱罩、導槽、地鎖、告示貼，多數帶上方店招）
///   kind 4 服務/裝卸門（百葉鋼門、門框、電錶箱、檐口線腳）
/// 零售/餐飲/部分捲閘鋪接入現有 HarbourShopSigns 橫招牌與豎招牌圖集，吊燈箱位置與頂楣線腳精確對齊。
/// </summary>
internal static class HongKongGroundFloor
{
    private const float GroundY = 4.80f;
    private const float FasciaLift = 3.15f;   // fascia bottom above ground -> sits on cornice top at ly=3.15

    // shopfront_atlas.png slots (2048x2048)
    private static readonly (int x, int y, int w, int h)[] InteriorRects =
    [
        (0, 0, 1024, 512), (1024, 0, 1024, 512),
        (0, 512, 1024, 512), (1024, 512, 1024, 512),
        (0, 1024, 1024, 512), (1024, 1024, 1024, 512),
        (0, 1536, 1024, 512), // 6 = lift lobby interior
    ];
    // notice stickers (1024,1792..) in shopfront_atlas.png
    private static readonly (int x, int y, int w, int h)[] NoticeRects =
    [
        (1024, 1792, 256, 256), (1280, 1792, 256, 256), (1536, 1792, 256, 256), (1792, 1792, 256, 256),
    ];
    // shop_shutters.png slots (1024x1024)
    private static readonly (int x, int y, int w, int h)[] ShutterRects =
    [
        (0, 0, 512, 512), (512, 0, 512, 512), (0, 512, 512, 512), (512, 512, 512, 512),
    ];

    private static readonly Color[] PilasterPalette =
    [
        new("#cbc2b0"), new("#454a52"), new("#1f5b4d"), new("#866c4b"), new("#d5cfc2"), new("#333b42"),
    ];
    private static readonly Color[] EntabPalette =
    [
        new("#3a332c"), new("#223d38"), new("#2d3648"), new("#5a2724"), new("#6e5b3d"), new("#2b3036"),
    ];
    private static readonly Color[] AccentPalette =
    [
        new("#b62a2e"), new("#1b7a5e"), new("#24589e"), new("#d39128"), new("#833a8c"), new("#2c7d8c"),
    ];
    private static readonly Color[] AwningA =
    [
        new("#b92e32"), new("#1d6b57"), new("#284f8c"), new("#d58c26"), new("#7c2e3a"),
    ];

    internal static void Build(RaceWorld world, List<HarbourShopSigns.Bay> signBays)
    {
        const string csv = "res://assets/models/hongkong/routes/curbside-shops.csv";
        if (!RuntimeAssets.Exists(csv)) { GD.PushWarning("[HKGroundFloor] missing curbside-shops.csv"); return; }

        bool night = world.CurrentStyle.Night || !HarbourTime.Instance.Day;
        if (Array.Exists(OS.GetCmdlineUserArgs(), a => a == "--hk-day")) night = false;

        var frameMat = MeshBatch.VertexColorMaterial(0.58f, 0.14f, false);
        var metalMat = MeshBatch.VertexColorMaterial(0.42f, 0.58f, false);
        var shutterMat = StreetArt.TexturedMaterial("shutter", "shop_shutters.png", 0f, false, 1f, 0.46f, 0.38f);
        var interiorMat = StreetArt.InteriorMaterial("shopfront_atlas.png", night ? 1.08f : 0.10f);
        var stickerMat = StreetArt.TexturedMaterial("shop_sticker", "shopfront_atlas.png", night ? 0.30f : 0f, false, 1f, 0.55f, 0.02f);
        var glassMat = StreetArt.GlassMaterial(night);
        var lampMat = MeshBatch.EmissiveMaterial(new Color("#ffe1a6"), night ? 2.4f : 0.18f);

        var opaque = new Dictionary<int, MeshBatch>();
        var metal = new Dictionary<int, MeshBatch>();
        var shutters = new Dictionary<int, MeshBatch>();
        var interiors = new Dictionary<int, MeshBatch>();
        var stickers = new Dictionary<int, MeshBatch>();
        var glass = new Dictionary<int, MeshBatch>();
        var lamps = new Dictionary<int, MeshBatch>();

        static MeshBatch Get(Dictionary<int, MeshBatch> d, int k)
        {
            if (!d.TryGetValue(k, out var b)) d[k] = b = new MeshBatch();
            return b;
        }

        // runtime dedup guard so near-duplicate bay anchors never overlap even after parallel geometry edits
        var placedGrid = new Dictionary<(int, int), List<Vector3>>();
        static (int, int) CellOf(float x, float z) => ((int)Mathf.Floor(x / 8f), (int)Mathf.Floor(z / 8f));

        int read = 0, built = 0, rejClear = 0, rejDedup = 0, rejStruct = 0;
        var kinds = new int[5];
        var officeLobbyCenters = new List<(float X, float Z)>();
        const string lobbyCsv = "res://assets/models/hongkong/routes/office-lobbies.csv";
        if (RuntimeAssets.Exists(lobbyCsv))
        {
            foreach (string l in ReadLines(lobbyCsv))
            {
                if (string.IsNullOrWhiteSpace(l) || l.StartsWith('#')) continue;
                string[] lf = l.Split(',');
                if (lf.Length < 5) continue;
                if (!float.TryParse(lf[3], NumberStyles.Float, CultureInfo.InvariantCulture, out float lx) ||
                    !float.TryParse(lf[4], NumberStyles.Float, CultureInfo.InvariantCulture, out float lz)) continue;
                officeLobbyCenters.Add((lx, lz));
            }
        }

        foreach (string raw in ReadLines(csv))
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            string[] f = raw.Split(',');
            if (f.Length < 9) continue;
            read++;
            float F(int i) => float.Parse(f[i], CultureInfo.InvariantCulture);
            int kind = Mathf.Clamp((int)F(0), 0, 4);
            float station = F(1);
            float x = F(2), z = F(3), nx = F(4), nz = F(5), w = F(6);
            bool nearHighPolyLobby = false;
            foreach (var lc in officeLobbyCenters)
                if ((lc.X - x) * (lc.X - x) + (lc.Z - z) * (lc.Z - z) < 11f * 11f) { nearHighPolyLobby = true; break; }
            if (nearHighPolyLobby) { rejDedup++; continue; }
            int brand = (int)F(7), variant = (int)F(8);
            int stationInt = Mathf.Clamp(Mathf.RoundToInt(station), 0, (int)HongKongCircuit.Length - 1);

            if (HongKongCircuit.NearStructure(stationInt) || HongKongCircuit.OnTunnelApproachOrInside(stationInt) ||
                Mathf.Abs(HongKongCircuit.DeckHeight(stationInt) - 5f) > 0.85f)
            { rejStruct++; continue; }

            var wall = new Vector3(x, GroundY, z);
            var n = new Vector3(nx, 0f, nz).Normalized();
            var r = Vector3.Up.Cross(n).Normalized();
            float yaw = Mathf.Atan2(n.X, n.Z);

            // carriageway envelope checks: ground module corners and awning overhang corners
            bool ClearPt(float lx, float lz, float y, float margin) =>
                HarbourPublicSpace.ClearOfCarriageway(world, new Vector3(wall.X + r.X * lx + n.X * lz, y, wall.Z + r.Z * lx + n.Z * lz), margin);
            float hwid = w * 0.5f;
            if (!ClearPt(-hwid, 0.65f, GroundY, 1.9f) || !ClearPt(hwid, 0.65f, GroundY, 1.9f) ||
                !ClearPt(-hwid, 2.15f, 7.7f, 1.15f) || !ClearPt(hwid, 2.15f, 7.7f, 1.15f))
            { rejClear++; continue; }

            var ck = CellOf(x, z);
            bool dup = false;
            for (int dx = -1; dx <= 1 && !dup; dx++)
            for (int dz = -1; dz <= 1 && !dup; dz++)
            {
                if (!placedGrid.TryGetValue((ck.Item1 + dx, ck.Item2 + dz), out var list)) continue;
                foreach (var q in list)
                    if (new Vector2(q.X - x, q.Z - z).LengthSquared() < 2.45f * 2.45f) { dup = true; break; }
            }
            if (dup) { rejDedup++; continue; }
            if (!placedGrid.TryGetValue(ck, out var pl)) placedGrid[ck] = pl = new List<Vector3>();
            pl.Add(new Vector3(x, 0f, z));

            int bkey = Mathf.FloorToInt(x / 120f) * 100000 + Mathf.FloorToInt(z / 120f);
            var B = Get(opaque, bkey);
            var M = Get(metal, bkey);

            Vector3 P(float lx, float ly, float lz) => wall + r * lx + Vector3.Up * ly + n * lz;
            void Box(float lx, float ly, float lz, float sx, float sy, float sz, Color c) => B.Box(P(lx, ly, lz), new Vector3(sx, sy, sz), c, yaw);
            void MBox(float lx, float ly, float lz, float sx, float sy, float sz, Color c) => M.Box(P(lx, ly, lz), new Vector3(sx, sy, sz), c, yaw);
            void GBox(float lx, float ly, float lz, float sx, float sy, float sz) => Get(glass, bkey).Box(P(lx, ly, lz), new Vector3(sx, sy, sz), Colors.White, yaw);

            Color pilCol = PilasterPalette[Math.Abs(brand + variant) % PilasterPalette.Length];
            Color entCol = EntabPalette[Math.Abs(brand) % EntabPalette.Length];
            Color accent = AccentPalette[Math.Abs(brand) % AccentPalette.Length];
            Color frameCol = variant % 3 == 0 ? new Color("#3b4249") : (variant % 3 == 1 ? new Color("#c3c8cc") : new Color("#5b4b38"));

            // ---- Unified plinth, closed back wall, pilasters and continuous entablature order ----
            // ground pad bottom at y=4.74 (embedded below both 4.78 ground and 4.97 walks -> never floats)
            Box(0f, -0.03f, 0.33f, w + 0.08f, 0.12f, 0.70f, new Color("#7c7870"));
            // stone threshold/plinth up to ly=0.22 (top world 5.02m, just above pavement 4.97)
            Box(0f, 0.11f, 0.31f, w + 0.02f, 0.22f, 0.62f, pilCol.Darkened(0.10f));
            // closed dark interior back box flush against wall surface (lz 0..0.075)
            Box(0f, 1.57f, 0.038f, w, 2.74f, 0.076f, new Color("#2a2623"));
            // two end pilasters forming a continuous ground-floor column grid (inner clear width W-0.60)
            foreach (float side in new[] { -1f, 1f })
            {
                float px = side * (w * 0.5f - 0.15f);
                Box(px, 1.50f, 0.31f, 0.30f, 2.60f, 0.62f, pilCol);
                Box(px, 0.26f, 0.33f, 0.36f, 0.12f, 0.68f, pilCol.Lightened(0.08f)); // pilaster base block
                Box(px, 2.79f, 0.33f, 0.36f, 0.10f, 0.68f, pilCol.Lightened(0.06f)); // capital block
            }
            // entablature main band ly 2.84..3.12 + moulding + cornice top cap at ly=3.15 (supports fascia)
            Box(0f, 2.98f, 0.50f, w + 0.02f, 0.28f, 1.00f, entCol);
            Box(0f, 2.84f, 0.45f, w + 0.04f, 0.05f, 0.90f, pilCol.Darkened(0.18f));
            Box(0f, 3.12f, 0.53f, w + 0.05f, 0.06f, 1.08f, pilCol.Lightened(0.05f));

            float innerW = w - 0.64f;
            float topGlassY = 2.80f;

            if (kind == 0 || kind == 1)
            {
                kinds[kind]++;
                var slot = InteriorRects[Math.Abs(brand + variant) % 6];
                StreetArt.FaceQuad(Get(interiors, bkey), P(0f, 1.54f, 0.080f), n, innerW, 2.56f, slot.x, slot.y, slot.w, slot.h, 2048, 2048);

                // interior ceiling pelmet + 3 warm recessed downlight discs inside the 0.5m showcase depth
                Box(0f, 2.81f, 0.31f, innerW, 0.05f, 0.46f, new Color("#e7dec9"));
                for (int i = -1; i <= 1; i++)
                {
                    var lm = Get(lamps, bkey);
                    lm.Cylinder(P(i * innerW * 0.3f, 2.775f, 0.28f), 0.05f, 0.05f, 0.012f, 10, Colors.White);
                }

                // 3D merchandising counters/display islands inside showcase (parallax depth in front of texture)
                float doorX = (variant % 2 == 0) ? (w * 0.5f - 0.95f) : (-w * 0.5f + 0.95f);
                float dispSide = doorX > 0f ? -1f : 1f;
                float dxCentre = dispSide * (w * 0.5f - 1.10f);
                Color bodyC = brand % 3 == 0 ? new Color("#7a5334") : (brand % 3 == 1 ? new Color("#e6e1d6") : accent.Darkened(0.18f));
                Box(dxCentre, 0.56f, 0.28f, 1.45f, 0.62f, 0.24f, bodyC);
                Box(dxCentre, 0.89f, 0.28f, 1.52f, 0.05f, 0.28f, new Color("#efe9dc"));
                // product rows on counter (boxes, jars, folded goods)
                for (int j = -3; j <= 3; j++)
                {
                    float jx = dxCentre + j * 0.20f;
                    Color pc = AccentPalette[Math.Abs(j * 3 + brand + j * j) % AccentPalette.Length];
                    if ((j + brand) % 2 == 0)
                        B.Cylinder(P(jx, 0.915f, 0.28f), 0.05f, 0.045f, 0.13f + 0.03f * ((j + 6) % 3), 8, pc);
                    else
                        Box(jx, 0.975f, 0.28f, 0.12f, 0.12f, 0.13f, pc.Lightened(0.18f));
                }
                // a second taller display stand against back wall for silhouette richness
                float stX = -dxCentre * 0.55f;
                Box(stX, 0.86f, 0.14f, 0.52f, 1.20f, 0.10f, bodyC.Darkened(0.12f));
                Box(stX, 1.48f, 0.16f, 0.56f, 0.04f, 0.14f, new Color("#efe9dc"));

                // shopfront aluminium/bronze frame at lz=0.585
                float left = -innerW * 0.5f;
                float doorHalf = 0.50f;
                float d0 = doorX - doorHalf, d1 = doorX + doorHalf;
                // transom bar, sill rail, head rail
                MBox(0f, 2.43f, 0.585f, innerW, 0.055f, 0.075f, frameCol);
                MBox(0f, 2.79f, 0.585f, innerW, 0.05f, 0.07f, frameCol);
                MBox(0f, 0.235f, 0.585f, innerW, 0.05f, 0.07f, frameCol);
                // mullions splitting display windows and door
                // simpler explicit mullions at regular divisions plus door jambs
                foreach (float mx in new[] { left + 0.02f, d0 - 0.03f, d1 + 0.03f, -left - 0.02f })
                    if (Mathf.Abs(mx) <= innerW * 0.5f - 0.01f)
                        MBox(mx, 1.51f, 0.585f, 0.05f, 2.52f, 0.07f, frameCol);
                // extra mid mullion in wider display zone
                float winCx = doorX < 0f ? (d1 + (-left)) * 0.5f : (left + d0) * 0.5f;
                MBox(winCx, 1.34f, 0.585f, 0.042f, 2.14f, 0.06f, frameCol);
                // door leaf frame: stiles, mid rail, kickplate, pull handles
                MBox(doorX - 0.45f, 1.33f, 0.59f, 0.045f, 2.15f, 0.055f, frameCol);
                MBox(doorX + 0.45f, 1.33f, 0.59f, 0.045f, 2.15f, 0.055f, frameCol);
                MBox(doorX, 2.37f, 0.59f, 0.94f, 0.05f, 0.055f, frameCol);
                MBox(doorX, 0.30f, 0.595f, 0.90f, 0.15f, 0.03f, frameCol);
                float hx = doorX + (doorX > 0f ? -0.34f : 0.34f);
                M.Cylinder(P(hx, 1.10f, 0.64f), 0.016f, 0.016f, 0.46f, 8, new Color("#d9dde0"));
                StreetArt.Rod(M, P(hx, 1.14f, 0.59f), P(hx, 1.14f, 0.645f), 0.012f, 6, new Color("#d9dde0"));
                StreetArt.Rod(M, P(hx, 1.52f, 0.59f), P(hx, 1.52f, 0.645f), 0.012f, 6, new Color("#d9dde0"));

                // glass panes (closed thin boxes) on display windows, door leaf and transom strip
                // compute display pane bounds explicitly
                if (doorX > 0f)
                {
                    // left display pane from left to d0
                    float pw = (d0 - 0.04f) - (left + 0.03f);
                    GBox((left + 0.03f + d0 - 0.04f) * 0.5f, 1.33f, 0.578f, pw, 2.12f, 0.016f);
                }
                else
                {
                    // right display pane from d1 to right
                    float pw = ((-left - 0.03f) - (d1 + 0.04f));
                    GBox(((left * -1f - 0.03f) + d1 + 0.04f) * 0.5f, 1.33f, 0.578f, pw, 2.12f, 0.016f);
                }
                GBox(doorX, 1.35f, 0.578f, 0.86f, 2.04f, 0.016f);
                GBox(0f, 2.61f, 0.578f, innerW - 0.04f, 0.32f, 0.016f);

                // OPEN / business-hours sticker on door glass
                var ns = NoticeRects[0];
                StreetArt.FaceQuad(Get(stickers, bkey), P(doorX - 0.18f, 1.48f, 0.602f), n, 0.27f, 0.27f, ns.x, ns.y, ns.w, ns.h, 2048, 2048);

                // row of under-cornice shop spot lamps (iconic HK shopfront light row)
                int nLamp = Mathf.Clamp(Mathf.RoundToInt(w / 1.0f), 3, 5);
                for (int i = 0; i < nLamp; i++)
                {
                    float lx = -innerW * 0.42f + innerW * 0.84f * (i / (float)(nLamp - 1));
                    Box(lx, 2.82f, 0.74f, 0.13f, 0.07f, 0.16f, new Color("#2b3036"));
                    Get(lamps, bkey).Box(P(lx, 2.783f, 0.76f), new Vector3(0.09f, 0.012f, 0.11f), Colors.White, yaw);
                    StreetArt.Rod(M, P(lx, 2.85f, 0.62f), P(lx, 2.83f, 0.74f), 0.011f, 6, new Color("#2b3036"));
                }

                // sign bays for HarbourShopSigns fascia + blade signs
                signBays.Add(new HarbourShopSigns.Bay(wall, n, yaw, stationInt, Mathf.FloorToInt(station / 96f), built, GroundY, FasciaLift, w));

                // awning on cafes and 1/3 of retail bays (closed striped sloped prisms + diagonal steel struts)
                if (kind == 1 || variant % 3 == 0)
                {
                    Color awA = AwningA[Math.Abs(brand) % AwningA.Length];
                    Color awB = new Color("#efe5d0");
                    int stripes = 12;
                    float awW = w - 0.14f;
                    float sw = awW / stripes;
                    for (int s = 0; s < stripes; s++)
                    {
                        float x0 = -awW * 0.5f + s * sw + 0.006f;
                        float x1 = x0 + sw - 0.012f;
                        // closed sloped panel quad prism: back high (lz=0.64, ly=3.02) -> front low (lz=1.98, ly=2.86)
                        Vector3 b00 = P(x0, 3.02f, 0.64f), b10 = P(x1, 3.02f, 0.64f), b11 = P(x1, 2.86f, 1.98f), b01 = P(x0, 2.86f, 1.98f);
                        Vector3 d = Vector3.Up * 0.032f;
                        Color c = s % 2 == 0 ? awA : awB;
                        Vector3 upN = n * 0.13f + Vector3.Up;
                        B.Quad(b00, b10, b11, b01, c, upN);
                        B.Quad(b00 - d, b01 - d, b11 - d, b10 - d, c.Darkened(0.16f), -upN);
                        B.Quad(b11, b01, b01 - d, b11 - d, c.Darkened(0.08f), n);
                        B.Quad(b00, b00 - d, b10 - d, b10, c, -n);
                        B.Quad(b01, b01 - d, b00 - d, b00, c.Darkened(0.12f), -r);
                        B.Quad(b10, b10 - d, b11 - d, b11, c.Darkened(0.12f), r);
                        // scalloped front valance strip
                        Box((x0 + x1) * 0.5f, 2.78f, 1.965f, sw - 0.012f, 0.16f, 0.04f, c);
                    }
                    // front support bar + diagonal steel struts anchored to pilasters (no floating awning)
                    MBox(0f, 2.855f, 1.99f, awW + 0.04f, 0.035f, 0.035f, new Color("#363d44"));
                    foreach (float sx in new[] { -awW * 0.5f + 0.08f, awW * 0.5f - 0.08f })
                        StreetArt.Rod(M, P(sx, 2.56f, 0.62f), P(sx, 2.85f, 1.94f), 0.02f, 8, new Color("#363d44"));
                }
            }
            else if (kind == 2)
            {
                // Lobby entrance: stone piers, double glazed doors, lift lobby interior, brass "大堂 LOBBY" header
                kinds[2]++;
                var slot = InteriorRects[6];
                StreetArt.FaceQuad(Get(interiors, bkey), P(0f, 1.54f, 0.080f), n, innerW, 2.56f, slot.x, slot.y, slot.w, slot.h, 2048, 2048);
                Color stone2 = new Color("#d0c7b8");
                foreach (float side in new[] { -1f, 1f })
                    Box(side * (innerW * 0.5f - 0.09f), 1.51f, 0.34f, 0.18f, 2.54f, 0.66f, stone2);
                // lobby door mullions & transom (stainless steel)
                Color steel = new Color("#c8cdd2");
                foreach (float mx in new[] { -0.92f, -0.45f, 0.45f, 0.92f })
                    MBox(mx, 1.50f, 0.59f, 0.045f, 2.50f, 0.06f, steel);
                MBox(0f, 2.40f, 0.59f, innerW - 0.1f, 0.06f, 0.07f, steel);
                MBox(0f, 0.25f, 0.59f, innerW - 0.1f, 0.05f, 0.07f, steel);
                // side fixed glass panes + centre pair of doors + transom glass
                GBox(-0.68f, 1.32f, 0.578f, 0.40f, 2.12f, 0.016f);
                GBox(0.68f, 1.32f, 0.578f, 0.40f, 2.12f, 0.016f);
                GBox(-0.22f, 1.32f, 0.582f, 0.41f, 2.10f, 0.016f);
                GBox(0.22f, 1.32f, 0.582f, 0.41f, 2.10f, 0.016f);
                GBox(0f, 2.62f, 0.578f, innerW - 0.08f, 0.36f, 0.016f);
                // four stainless pull handles
                foreach (float hx in new[] { -0.34f, -0.10f, 0.10f, 0.34f })
                    StreetArt.Rod(M, P(hx, 1.10f, 0.63f), P(hx, 1.50f, 0.63f), 0.014f, 8, steel);
                // intercom panel beside door
                MBox(-1.12f, 1.36f, 0.61f, 0.12f, 0.24f, 0.03f, new Color("#a8adb2"));
                // warm lobby canopy light strip under cornice
                Get(lamps, bkey).Box(P(0f, 2.825f, 0.74f), new Vector3(innerW * 0.6f, 0.016f, 0.12f), Colors.White, yaw);
                world.AddChild(new Label3D
                {
                    Font = AppFonts.SansBold, FontSize = 64, PixelSize = 0.17f / 64f, OutlineSize = 0,
                    Text = "大 堂   LOBBY", Modulate = new Color("#f0d9a6"), Position = P(0f, 2.98f, 1.012f),
                    Rotation = new Vector3(0f, yaw, 0f), DoubleSided = false, VisibilityRangeEnd = 90f,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                });
            }
            else if (kind == 3)
            {
                // Roller shutter unit with corrugated metallic texture, drum hood, channels and notice sticker
                kinds[3]++;
                var slot = ShutterRects[Math.Abs(brand + variant) % 4];
                StreetArt.FaceQuad(Get(shutters, bkey), P(0f, 1.52f, 0.48f), n, innerW, 2.52f, slot.x, slot.y, slot.w, slot.h, 1024, 1024);
                Color shCol = variant % 4 == 0 ? new Color("#a9aeb2") : (variant % 4 == 1 ? new Color("#768e88") : (variant % 4 == 2 ? new Color("#b6ac96") : new Color("#6e767e")));
                // dark reveal backing directly behind shutter face so no gaps
                Box(0f, 1.52f, 0.30f, innerW, 2.52f, 0.30f, shCol.Darkened(0.35f));
                // roller drum hood box above shutter, side U-channels, bottom bar & lock plate
                MBox(0f, 2.80f, 0.50f, innerW + 0.06f, 0.14f, 0.24f, shCol);
                foreach (float side in new[] { -1f, 1f })
                    MBox(side * (innerW * 0.5f + 0.02f), 1.52f, 0.48f, 0.07f, 2.56f, 0.11f, shCol.Darkened(0.16f));
                MBox(0f, 0.26f, 0.49f, innerW, 0.07f, 0.12f, shCol.Darkened(0.22f));
                MBox(0f, 0.40f, 0.495f, 0.12f, 0.11f, 0.03f, new Color("#2b2f34"));
                var ns = NoticeRects[variant % 2 == 0 ? 2 : 3];
                StreetArt.FaceQuad(Get(stickers, bkey), P(-innerW * 0.24f, 1.42f, 0.492f), n, 0.36f, 0.36f, ns.x, ns.y, ns.w, ns.h, 2048, 2048);
                // under-cornice hood lamp strip
                Get(lamps, bkey).Box(P(0f, 2.825f, 0.68f), new Vector3(innerW * 0.5f, 0.014f, 0.09f), Colors.White, yaw);
                if (variant % 5 < 3)
                    signBays.Add(new HarbourShopSigns.Bay(wall, n, yaw, stationInt, Mathf.FloorToInt(station / 96f), built, GroundY, FasciaLift, w));
            }
            else
            {
                // Service / loading double steel door with louvers and meter cabinet, plus plinth and cornice
                kinds[4]++;
                Color doorC = variant % 2 == 0 ? new Color("#3f474f") : new Color("#545c62");
                Box(0f, 1.50f, 0.30f, innerW, 2.56f, 0.58f, pilCol.Darkened(0.30f));
                float dw = Mathf.Min(1.95f, innerW * 0.62f);
                MBox(0f, 1.33f, 0.595f, dw, 2.14f, 0.05f, doorC);
                MBox(0f, 1.33f, 0.625f, 0.035f, 2.12f, 0.02f, new Color("#252a30"));
                // door frame jambs & lintel
                foreach (float side in new[] { -1f, 1f })
                    MBox(side * (dw * 0.5f + 0.045f), 1.33f, 0.60f, 0.08f, 2.20f, 0.09f, doorC.Lightened(0.12f));
                MBox(0f, 2.43f, 0.60f, dw + 0.18f, 0.08f, 0.09f, doorC.Lightened(0.12f));
                // louver slats near top of door
                for (int s = 0; s < 9; s++)
                    MBox(0f, 2.22f - s * 0.048f, 0.628f, dw * 0.56f, 0.022f, 0.025f, new Color("#252a30"));
                // handle & warning strip
                MBox(dw * 0.36f, 1.12f, 0.635f, 0.04f, 0.16f, 0.05f, new Color("#c8cdd2"));
                MBox(0f, 0.32f, 0.628f, dw, 0.07f, 0.02f, new Color("#d8b436"));
                // utility meter box on side wall
                MBox(innerW * 0.36f, 1.38f, 0.61f, 0.34f, 0.48f, 0.14f, new Color("#8f969c"));
                MBox(innerW * 0.36f, 1.38f, 0.685f, 0.06f, 0.06f, 0.02f, new Color("#2f353b"));
                var ns = NoticeRects[3];
                StreetArt.FaceQuad(Get(stickers, bkey), P(-dw * 0.24f, 1.20f, 0.632f), n, 0.30f, 0.30f, ns.x, ns.y, ns.w, ns.h, 2048, 2048);
            }

            built++;
        }

        foreach (var kv in opaque) kv.Value.Commit(world, $"HKGroundFrame_{kv.Key}", frameMat, true).VisibilityRangeEnd = 310f;
        foreach (var kv in metal) kv.Value.Commit(world, $"HKGroundMetal_{kv.Key}", metalMat, true).VisibilityRangeEnd = 280f;
        foreach (var kv in shutters) kv.Value.Commit(world, $"HKGroundShutter_{kv.Key}", shutterMat, false).VisibilityRangeEnd = 240f;
        foreach (var kv in interiors) kv.Value.Commit(world, $"HKGroundInterior_{kv.Key}", interiorMat, false).VisibilityRangeEnd = 260f;
        foreach (var kv in stickers) kv.Value.Commit(world, $"HKGroundSticker_{kv.Key}", stickerMat, false).VisibilityRangeEnd = 150f;
        foreach (var kv in glass) kv.Value.Commit(world, $"HKGroundGlass_{kv.Key}", glassMat, false).VisibilityRangeEnd = 230f;
        foreach (var kv in lamps) kv.Value.Commit(world, $"HKGroundLamp_{kv.Key}", lampMat, false).VisibilityRangeEnd = 220f;

        GD.Print($"[HKGroundFloor] read={read} built={built} kinds=[{string.Join(",", kinds)}] rejClear={rejClear} rejDedup={rejDedup} rejStruct={rejStruct} signBays={signBays.Count} night={night}");
    }

    internal static IEnumerable<string> ReadLines(string resPath)
    {
        byte[] bytes = RuntimeAssets.GetBytes(resPath);
        using var ms = new System.IO.MemoryStream(bytes);
        using var sr = new System.IO.StreamReader(ms);
        while (sr.ReadLine() is string line) yield return line;
    }
}
