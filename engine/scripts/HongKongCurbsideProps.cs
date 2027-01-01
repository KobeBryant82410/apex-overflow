using Godot;
using System;
using System.Collections.Generic;
using System.Globalization;

namespace ApexOverflowNative;

/// <summary>
/// 香港临街真实街具與空地景觀填充（全部按真實香港街景參考尺寸與配色高模建模，部件閉合，落地並避讓車道）。
/// 讀取離線生成的 curbside-props.csv（已排除水面、瀝青路面、建築輪廓、隧道與既有樹木/長椅/燈杆），
/// 運行時再通過 HarbourPublicSpace.ClearOfCarriageway 對中心與關鍵端點做二次道路包絡校驗。
/// </summary>
internal static class HongKongCurbsideProps
{
    private const float GroundY = 4.80f;
    private const string SignAtlas = "curbside_signs_atlas.png";
    private const string PropAtlas = "street_props_atlas.png";

    // curbside_signs_atlas.png (2048x2048)
    private static readonly (int x, int y, int w, int h)[] BusFlagRects =
    [
        (0, 0, 512, 256), (512, 0, 512, 256), (1024, 0, 512, 256), (1536, 0, 512, 256),
    ];
    private static readonly (int x, int y, int w, int h)[] BusTimetableRects = [(0, 256, 512, 512), (512, 256, 512, 512)];
    private static readonly (int x, int y, int w, int h)[] BusRoundelRects = [(1024, 256, 512, 512), (1536, 256, 512, 512)];
    private static readonly (int x, int y, int w, int h)[] AdPosterRects =
    [
        (0, 768, 512, 1024), (512, 768, 512, 1024), (1024, 768, 512, 1024), (1536, 768, 512, 1024),
    ];
    private static readonly (int x, int y, int w, int h)[] StreetNameRects =
    [
        (0, 1792, 512, 128), (512, 1792, 512, 128), (1024, 1792, 512, 128), (1536, 1792, 512, 128),
        (0, 1920, 512, 128), (512, 1920, 512, 128), (1024, 1920, 512, 128), (1536, 1920, 512, 128),
    ];

    // street_props_atlas.png (1024x1024)
    private static readonly (int x, int y, int w, int h)[] BlueDirRects =
    [
        (0, 0, 512, 128), (512, 0, 512, 128), (0, 128, 512, 128), (512, 128, 512, 128),
    ];
    private static readonly (int x, int y, int w, int h)[] PostboxLabelRects = [(256, 256, 256, 256), (512, 256, 256, 256)];

    internal static void Build(RaceWorld world)
    {
        const string csv = "res://assets/models/hongkong/routes/curbside-props.csv";
        if (!RuntimeAssets.Exists(csv)) { GD.PushWarning("[HKCurbside] missing curbside-props.csv"); return; }

        bool night = world.CurrentStyle.Night || !HarbourTime.Instance.Day;
        if (Array.Exists(OS.GetCmdlineUserArgs(), a => a == "--hk-day")) night = false;

        var metalMat = MeshBatch.VertexColorMaterial(0.44f, 0.46f, false);
        var paintMat = MeshBatch.VertexColorMaterial(0.72f, 0.04f, false);
        var woodMat = MeshBatch.VertexColorMaterial(0.78f, 0.02f, false);
        var glassMat = StreetArt.GlassMaterial(night);
        var signMat = StreetArt.TexturedMaterial("prop_signs", SignAtlas, night ? 0.62f : 0f, false, 1f, 0.40f, 0.03f);
        var adMat = StreetArt.TexturedMaterial("prop_ads", SignAtlas, night ? 1.05f : 0f, false, 1f, 0.34f, 0.02f);
        var propSignMat = StreetArt.TexturedMaterial("prop_misc", PropAtlas, night ? 0.52f : 0f, false, 1f, 0.42f, 0.03f);
        var lampMat = MeshBatch.EmissiveMaterial(new Color("#ffe3ae"), night ? 2.3f : 0.2f);
        var paveMat = StreetArt.PavingMaterial();

        // Spatial batches keyed by (cellX, cellZ) per material category
        var metalB = new Dictionary<int, MeshBatch>();
        var paintB = new Dictionary<int, MeshBatch>();
        var woodB = new Dictionary<int, MeshBatch>();
        var glassB = new Dictionary<int, MeshBatch>();
        var signB = new Dictionary<int, MeshBatch>();
        var adB = new Dictionary<int, MeshBatch>();
        var propSignB = new Dictionary<int, MeshBatch>();
        var lampB = new Dictionary<int, MeshBatch>();
        var paveB = new Dictionary<int, MeshBatch>();

        static MeshBatch Get(Dictionary<int, MeshBatch> d, int k)
        {
            if (!d.TryGetValue(k, out var b)) d[k] = b = new MeshBatch();
            return b;
        }

        var treeSpecs = new List<CityTreeKit.TreeSpec>();
        int totalRead = 0, totalBuilt = 0, rejClear = 0, rejStruct = 0, rejAsset = 0;
        var counts = new int[13];

        foreach (string raw in HongKongGroundFloor.ReadLines(csv))
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            string[] f = raw.Split(',');
            if (f.Length < 10) continue;
            totalRead++;
            float F(int i) => float.Parse(f[i], CultureInfo.InvariantCulture);
            int kind = Mathf.Clamp((int)F(0), 0, 12);
            float station = F(1), x = F(2), z = F(3), nx = F(4), nz = F(5), a = F(6), b = F(7);
            int variant = (int)F(8), seed = (int)F(9);
            int stationInt = Mathf.Clamp(Mathf.RoundToInt(station), 0, (int)HongKongCircuit.Length - 1);

            var n = new Vector3(nx, 0f, nz);
            n = n.LengthSquared() > 1e-6f ? n.Normalized() : Vector3.Forward;
            var r = Vector3.Up.Cross(n).Normalized();
            float yaw = Mathf.Atan2(n.X, n.Z);
            Vector3 baseC = new(x, GroundY, z);
            Vector3 P(float lx, float ly, float lz) => baseC + r * lx + Vector3.Up * ly + n * lz;

            // Tunnel / flyover protection on all ground props (not flat paving overlays)
            if (kind != 12 && (HongKongCircuit.OnTunnelApproachOrInside(stationInt) ||
                Mathf.Abs(HongKongCircuit.DeckHeight(stationInt) - 5f) > 0.9f))
            { rejStruct++; continue; }

            bool ClearLocal(float lx, float lz, float y, float margin) =>
                HarbourPublicSpace.ClearOfCarriageway(world, new Vector3(x + r.X * lx + n.X * lz, y, z + r.Z * lx + n.Z * lz), margin);

            float footR = kind switch { 0 => 0f, 4 => 0.62f, 7 => 0.85f, 10 => 0.85f, 11 => 0.95f, 12 => 0f, _ => 0.32f };
            float marginReq = kind switch
            {
                0 => 3.0f, 1 => 3.1f, 2 => 3.0f, 3 => 2.9f, 4 => 3.1f, 5 => 2.55f,
                6 => 4.0f, 7 => 3.0f, 8 => 2.8f, 9 => 2.9f, 10 => 4.3f, 11 => 3.2f, _ => 2.8f,
            };
            if (kind != 0 && kind != 12 && kind != 5)
            {
                bool ok = ClearLocal(0f, 0f, GroundY, marginReq);
                if (footR > 0.4f)
                    ok = ok && ClearLocal(-footR, -footR * 0.6f, GroundY, marginReq) && ClearLocal(footR, -footR * 0.6f, GroundY, marginReq)
                         && ClearLocal(-footR, footR * 0.6f, GroundY, marginReq) && ClearLocal(footR, footR * 0.6f, GroundY, marginReq);
                if (!ok) { rejClear++; continue; }
            }

            int key = Mathf.FloorToInt(x / 96f) * 100000 + Mathf.FloorToInt(z / 96f);
            var M = Get(metalB, key);
            var T = Get(paintB, key);
            var W = Get(woodB, key);
            var G = Get(glassB, key);
            var S = Get(signB, key);
            var A = Get(adB, key);
            var PS = Get(propSignB, key);
            var L = Get(lampB, key);

            Color steel = new("#8d969e"), darkSteel = new("#384049"), galv = new("#7f8b92"), bright = new("#cfd5da");

            switch (kind)
            {
                case 0: // 香港巴士站亭：懸挑金屬玻璃頂棚 + 三後柱 + 玻璃背屏 + 雙面廣告燈箱 + 時刻表牌 + 木椅
                {
                    // full 6.8 x 1.9 footprint + roof corners checked against carriageway
                    float L2 = a * 0.5f, D2 = b * 0.5f;
                    bool ok = ClearLocal(-L2, -D2, GroundY, 3.1f) && ClearLocal(L2, -D2, GroundY, 3.1f) &&
                              ClearLocal(-L2, D2, GroundY, 3.1f) && ClearLocal(L2, D2, GroundY, 3.1f) &&
                              ClearLocal(-L2 - 0.15f, D2 + 0.12f, 7.7f, 1.4f) && ClearLocal(L2 + 0.15f, D2 + 0.12f, 7.7f, 1.4f);
                    if (!ok) { rejClear++; continue; }

                    float halfLen = a * 0.5f - 0.25f;
                    // 3 rear structural columns with base plates, bolt details and cantilever roof arms
                    foreach (float cx in new[] { -halfLen, 0f, halfLen })
                    {
                        T.Box(P(cx, 0.065f, -0.78f), new Vector3(0.32f, 0.25f, 0.32f), new Color("#777a78"), yaw);
                        M.Cylinder(P(cx, 0.19f, -0.78f), 0.072f, 0.064f, 2.63f, 14, galv);
                        MBoxRing(M, P, cx, 0.24f, -0.78f, 0.105f, 0.035f, yaw, darkSteel);
                        // cantilever roof beam from back column forward
                        M.Box(P(cx, 2.78f, 0.04f), new Vector3(0.08f, 0.10f, 2.06f), galv, yaw);
                        StreetArt.Rod(M, P(cx, 2.28f, -0.78f), P(cx, 2.76f, 0.42f), 0.026f, 8, galv);
                    }
                    // two-part opaque roof + translucent centre skylight band + fascia trims and roof ribs
                    float rw = a + 0.24f;
                    M.Box(P(0f, 2.87f, -0.61f), new Vector3(rw, 0.075f, 0.72f), new Color("#aeb7bf"), yaw);
                    M.Box(P(0f, 2.87f, 0.69f), new Vector3(rw, 0.075f, 0.68f), new Color("#aeb7bf"), yaw);
                    G.Box(P(0f, 2.875f, 0.04f), new Vector3(rw - 0.05f, 0.03f, 0.64f), Colors.White, yaw);
                    // front and rear fascia bands (dark brushed steel with red accent line like HK shelters)
                    M.Box(P(0f, 2.85f, 1.05f), new Vector3(rw + 0.02f, 0.22f, 0.06f), darkSteel, yaw);
                    T.Box(P(0f, 2.93f, 1.083f), new Vector3(rw, 0.035f, 0.012f), new Color("#c92c34"), yaw);
                    M.Box(P(0f, 2.86f, -0.97f), new Vector3(rw, 0.14f, 0.06f), darkSteel, yaw);
                    for (int rib = -3; rib <= 3; rib++)
                        M.Box(P(rib * (rw / 7.5f), 2.925f, 0f), new Vector3(0.04f, 0.035f, 2.0f), new Color("#c7cfd5"), yaw);

                    // back glass windscreen between 3 columns (top/bottom rails + glass panes + clamps)
                    M.Box(P(0f, 0.42f, -0.78f), new Vector3(halfLen * 2f, 0.05f, 0.06f), galv, yaw);
                    M.Box(P(0f, 2.46f, -0.78f), new Vector3(halfLen * 2f, 0.05f, 0.06f), galv, yaw);
                    for (int pnl = -1; pnl <= 1; pnl++)
                    {
                        float gx = pnl * (halfLen * 0.67f);
                        float gw = pnl == 0 ? halfLen * 0.62f : halfLen * 0.62f;
                        G.Box(P(gx, 1.44f, -0.78f), new Vector3(gw, 2.0f, 0.018f), Colors.White, yaw);
                    }
                    foreach (float sx in new[] { -halfLen * 0.5f, halfLen * 0.5f })
                        M.Box(P(sx, 1.44f, -0.78f), new Vector3(0.035f, 2.02f, 0.04f), steel, yaw);

                    // bench inside shelter (wood slats on steel frame)
                    float bx0 = variant % 2 == 0 ? -0.65f : 0.65f;
                    for (int s = 0; s < 5; s++)
                        W.Box(P(bx0, 0.58f, -0.60f + s * 0.082f), new Vector3(3.2f, 0.045f, 0.072f), new Color("#8b5b36"), yaw);
                    for (int s = 0; s < 3; s++)
                        W.Box(P(bx0, 0.76f + s * 0.10f, -0.70f), new Vector3(3.2f, 0.07f, 0.035f), new Color("#8b5b36"), yaw);
                    foreach (float lx in new[] { bx0 - 1.35f, bx0, bx0 + 1.35f })
                    {
                        M.Box(P(lx, 0.40f, -0.44f), new Vector3(0.06f, 0.38f, 0.36f), darkSteel, yaw);
                        M.Box(P(lx, 0.70f, -0.70f), new Vector3(0.05f, 0.50f, 0.05f), darkSteel, yaw);
                    }

                    // vertical double-sided illuminated ad lightbox at one end (exact 1:2 poster slot ratio)
                    float endX = variant % 2 == 0 ? (a * 0.5f - 0.35f) : (-a * 0.5f + 0.35f);
                    M.Box(P(endX, 1.43f, -0.12f), new Vector3(0.18f, 2.28f, 1.22f), darkSteel, yaw);
                    M.Box(P(endX, 2.60f, -0.12f), new Vector3(0.24f, 0.06f, 1.30f), galv, yaw); // rain cap
                    foreach (float lz in new[] { -0.52f, 0.28f })
                        M.Cylinder(P(endX, 0.19f, lz), 0.032f, 0.032f, 0.31f, 8, darkSteel); // legs to plinth
                    T.Box(P(endX, 0.08f, -0.12f), new Vector3(0.32f, 0.28f, 1.08f), new Color("#6f7377"), yaw); // footing curb
                    var ad = AdPosterRects[variant % 4];
                    StreetArt.FaceQuad(A, P(endX + 0.095f, 1.43f, -0.12f), r, 1.06f, 2.12f, ad.x, ad.y, ad.w, ad.h, 2048, 2048);
                    StreetArt.FaceQuad(A, P(endX - 0.095f, 1.43f, -0.12f), -r, 1.06f, 2.12f, ad.x, ad.y, ad.w, ad.h, 2048, 2048);

                    // timetable lightbox panel on middle column facing road
                    var tt = BusTimetableRects[variant % 2];
                    M.Box(P(0f, 1.52f, -0.71f), new Vector3(0.78f, 0.80f, 0.07f), galv, yaw);
                    StreetArt.FaceQuad(S, P(0f, 1.52f, -0.672f), n, 0.72f, 0.72f, tt.x, tt.y, tt.w, tt.h, 2048, 2048);

                    // "巴士站 BUS STOP" small banner on front fascia
                    M.Box(P(0f, 2.85f, 1.09f), new Vector3(0.92f, 0.24f, 0.03f), galv, yaw);
                    StreetArt.FaceQuad(PS, P(0f, 2.85f, 1.107f), n, 0.88f, 0.22f, 0, 896, 512, 128, 1024, 1024);
                    // small litter bin companion beside shelter outer end (footing included, clear of carriageway)
                    if (ClearLocal(a * 0.5f + 0.75f, 0.1f, GroundY, 2.8f))
                        BuildLitterBin(M, T, P, yaw, n, r, a * 0.5f + 0.75f, 0.1f, variant % 2);
                    counts[0]++;
                    break;
                }

                case 1: // 巴士站牌柱 / 小巴站牌柱：圓筒杆、底座法蘭、月台路線牌、圓形路線徽標、時刻表牌
                {
                    Color poleC = new Color("#89939a");
                    T.Cylinder(baseC + Vector3.Up * -0.06f, 0.15f, 0.15f, 0.25f, 12, new Color("#7d7f7c"));
                    M.Cylinder(baseC + Vector3.Up * 0.14f, 0.095f, 0.095f, 0.04f, 12, poleC);
                    M.Cylinder(baseC + Vector3.Up * 0.18f, 0.055f, 0.05f, 3.18f, 12, poleC); // to y=8.16

                    // top platform flag on cantilever brackets
                    float fx = 0.30f; // offset along r from pole centre
                    M.Box(P(fx * 0.5f, 3.06f, 0f), new Vector3(fx + 0.1f, 0.04f, 0.05f), poleC, yaw);
                    M.Box(P(fx * 0.5f, 2.56f, 0f), new Vector3(fx + 0.1f, 0.04f, 0.05f), poleC, yaw);
                    Vector3 fc = P(fx + 0.34f, 2.81f, 0f);
                    M.Box(fc, new Vector3(1.12f, 0.56f, 0.07f), new Color("#c9252d"), yaw);
                    var bf = BusFlagRects[variant % 4];
                    StreetArt.FaceQuadBoth(S, fc, n, 1.08f, 0.54f, bf.x, bf.y, bf.w, bf.h, 2048, 2048, 0.036f);

                    // route roundel flag below (KMB cream-red or green minibus depending on seed)
                    if (seed % 3 == 2)
                    {
                        Vector3 gc = P(fx, 2.05f, 0f);
                        M.Box(gc, new Vector3(0.66f, 0.66f, 0.06f), new Color("#1c7a48"), yaw);
                        var gb = BusRoundelRects[1];
                        StreetArt.FaceQuadBoth(S, gc, n, 0.62f, 0.62f, gb.x, gb.y, gb.w, gb.h, 2048, 2048, 0.031f);
                    }
                    else
                    {
                        Vector3 rc = P(fx, 2.05f, 0f);
                        M.Box(rc, new Vector3(0.68f, 0.68f, 0.06f), new Color("#b8252d"), yaw);
                        var rb = BusRoundelRects[0];
                        StreetArt.FaceQuadBoth(S, rc, n, 0.64f, 0.64f, rb.x, rb.y, rb.w, rb.h, 2048, 2048, 0.031f);
                    }

                    // red-framed square timetable case at standing eye height
                    Vector3 tc = P(fx * 0.4f, 1.16f, 0.03f);
                    M.Box(tc, new Vector3(0.56f, 0.58f, 0.08f), new Color("#c3232c"), yaw);
                    var tt = BusTimetableRects[seed % 2];
                    StreetArt.FaceQuadBoth(S, tc, n, 0.49f, 0.49f, tt.x, tt.y, tt.w, tt.h, 2048, 2048, 0.041f);
                    // pole cap finial
                    M.Cylinder(baseC + Vector3.Up * 3.36f, 0.058f, 0.03f, 0.08f, 10, poleC);
                    counts[1]++;
                    break;
                }

                case 2: // 白底黑字繁體路名牌 + 藍底方向指示牌（雙面正向 UV）
                {
                    Color pc = new Color("#8d979d");
                    T.Cylinder(baseC + Vector3.Up * -0.06f, 0.13f, 0.13f, 0.25f, 12, new Color("#7d7f7c"));
                    M.Cylinder(baseC + Vector3.Up * 0.14f, 0.075f, 0.075f, 0.035f, 12, pc);
                    M.Cylinder(baseC + Vector3.Up * 0.17f, 0.046f, 0.042f, 2.95f, 12, pc);
                    M.Cylinder(baseC + Vector3.Up * 3.10f, 0.048f, 0.022f, 0.08f, 10, pc);
                    // T-arm & clamps
                    M.Box(P(0f, 2.86f, 0f), new Vector3(1.38f, 0.04f, 0.05f), pc, yaw);
                    // main white bilingual street plate 4:1 exact slot ratio
                    Vector3 sc = P(0f, 2.88f, 0.05f);
                    M.Box(sc, new Vector3(1.50f, 0.40f, 0.055f), new Color("#22272c"), yaw);
                    var sn = StreetNameRects[variant % 8];
                    StreetArt.FaceQuadBoth(S, sc, n, 1.44f, 0.36f, sn.x, sn.y, sn.w, sn.h, 2048, 2048, 0.029f);
                    // blue direction plate below
                    Vector3 dc = P(0f, 2.36f, 0.04f);
                    M.Box(dc, new Vector3(1.18f, 0.32f, 0.05f), galv, yaw);
                    var bd = BlueDirRects[(variant + seed) % 4];
                    StreetArt.FaceQuadBoth(PS, dc, n, 1.12f, 0.28f, bd.x, bd.y, bd.w, bd.h, 1024, 1024, 0.027f);
                    counts[2]++;
                    break;
                }

                case 3: // 香港圓柱郵筒（經典紅 / 香港郵政綠）：底座環、筒身、帽檐、圓頂蓋、投信口、開箱時間牌
                {
                    bool green = variant % 2 == 1;
                    Color bodyC = green ? new Color("#1c7a50") : new Color("#c8262d");
                    T.Cylinder(baseC + Vector3.Up * -0.06f, 0.35f, 0.32f, 0.25f, 18, new Color("#2a2d30")); // black plinth
                    M.Cylinder(baseC + Vector3.Up * 0.18f, 0.30f, 0.295f, 0.07f, 18, bodyC.Darkened(0.18f)); // base moulding
                    M.Cylinder(baseC + Vector3.Up * 0.25f, 0.275f, 0.268f, 1.16f, 20, bodyC); // main barrel
                    M.Cylinder(baseC + Vector3.Up * 1.38f, 0.292f, 0.305f, 0.065f, 20, bodyC.Lightened(0.06f)); // collar under cap
                    M.Cylinder(baseC + Vector3.Up * 1.44f, 0.318f, 0.13f, 0.17f, 20, bodyC); // domed cap
                    M.Cylinder(baseC + Vector3.Up * 1.61f, 0.13f, 0.11f, 0.03f, 16, bodyC.Darkened(0.1f)); // crown disc

                    // posting aperture hood + dark slot + brass lip facing n
                    Vector3 slotC = P(0f, 1.19f, 0.258f);
                    M.Box(slotC, new Vector3(0.32f, 0.10f, 0.07f), new Color("#24282c"), yaw);
                    T.Box(P(0f, 1.195f, 0.295f), new Vector3(0.25f, 0.034f, 0.012f), new Color("#0f1114"), yaw);
                    M.Box(P(0f, 1.255f, 0.268f), new Vector3(0.35f, 0.025f, 0.10f), bodyC.Darkened(0.12f), yaw);
                    // label frame + collection-times plaque
                    M.Box(P(0f, 0.82f, 0.252f), new Vector3(0.20f, 0.21f, 0.03f), bodyC.Darkened(0.22f), yaw);
                    var lb = PostboxLabelRects[green ? 1 : 0];
                    StreetArt.FaceQuad(PS, P(0f, 0.82f, 0.270f), n, 0.182f, 0.182f, lb.x, lb.y, lb.w, lb.h, 1024, 1024);
                    // door hinge and keyhole detail
                    for (int h = 0; h < 3; h++)
                        M.Cylinder(P(-0.20f, 0.42f + h * 0.30f, 0.22f), 0.016f, 0.016f, 0.06f, 8, bright);
                    M.Box(P(0f, 0.58f, 0.272f), new Vector3(0.035f, 0.05f, 0.015f), new Color("#d9c38c"), yaw);
                    counts[3]++;
                    break;
                }

                case 4: // 街頭電話亭：鋼框玻璃房、門框拉手、藍綠燈箱「電話 TELEPHONE」頂楣、內置話機鍵盤聽筒
                {
                    Color kioskC = variant % 2 == 0 ? new Color("#1c7d98") : new Color("#2a5e7e");
                    T.Box(baseC + Vector3.Up * 0.065f, new Vector3(1.30f, 0.25f, 1.30f), new Color("#4c5157"), yaw);
                    // 4 corner steel posts from base pad top (ly=0.19) to header bottom (ly=2.38)
                    foreach (float sx in new[] { -0.54f, 0.54f })
                    foreach (float sz in new[] { -0.54f, 0.54f })
                    {
                        M.Box(P(sx, 1.28f, sz), new Vector3(0.075f, 2.18f, 0.075f), kioskC, yaw);
                        M.Box(P(sx, 0.22f, sz), new Vector3(0.11f, 0.06f, 0.11f), bright, yaw);
                    }
                    // glass walls on back and 2 sides with mid rails
                    G.Box(P(0f, 1.28f, -0.54f), new Vector3(1.02f, 2.10f, 0.018f), Colors.White, yaw);
                    G.Box(P(-0.54f, 1.28f, 0f), new Vector3(0.018f, 2.10f, 1.02f), Colors.White, yaw);
                    G.Box(P(0.54f, 1.28f, 0f), new Vector3(0.018f, 2.10f, 1.02f), Colors.White, yaw);
                    M.Box(P(0f, 1.32f, -0.54f), new Vector3(1.02f, 0.04f, 0.045f), kioskC, yaw);
                    M.Box(P(-0.54f, 1.32f, 0f), new Vector3(0.045f, 0.04f, 1.02f), kioskC, yaw);
                    M.Box(P(0.54f, 1.32f, 0f), new Vector3(0.045f, 0.04f, 1.02f), kioskC, yaw);
                    // front glass door with stiles, bottom kickplate, pull handle & hinges
                    M.Box(P(0f, 0.25f, 0.54f), new Vector3(1.02f, 0.12f, 0.045f), kioskC, yaw);
                    M.Box(P(0f, 2.33f, 0.54f), new Vector3(1.02f, 0.05f, 0.045f), kioskC, yaw);
                    G.Box(P(0f, 1.29f, 0.54f), new Vector3(0.96f, 2.02f, 0.018f), Colors.White, yaw);
                    StreetArt.Rod(M, P(0.36f, 1.06f, 0.58f), P(0.36f, 1.42f, 0.58f), 0.015f, 8, bright);
                    StreetArt.Rod(M, P(0.36f, 1.10f, 0.54f), P(0.36f, 1.10f, 0.585f), 0.01f, 6, bright);
                    StreetArt.Rod(M, P(0.36f, 1.38f, 0.54f), P(0.36f, 1.38f, 0.585f), 0.01f, 6, bright);

                    // header lightbox band + textured faces on 4 sides (all upright)
                    M.Box(P(0f, 2.53f, 0f), new Vector3(1.22f, 0.30f, 1.22f), kioskC, yaw);
                    StreetArt.FaceQuad(PS, P(0f, 2.53f, 0.614f), n, 1.06f, 0.265f, 0, 512, 512, 128, 1024, 1024);
                    StreetArt.FaceQuad(PS, P(0f, 2.53f, -0.614f), -n, 1.06f, 0.265f, 0, 512, 512, 128, 1024, 1024);
                    StreetArt.FaceQuad(PS, P(0.614f, 2.53f, 0f), r, 1.06f, 0.265f, 512, 512, 512, 128, 1024, 1024);
                    StreetArt.FaceQuad(PS, P(-0.614f, 2.53f, 0f), -r, 1.06f, 0.265f, 512, 512, 512, 128, 1024, 1024);
                    // roof cap slab + top finial + interior ceiling light
                    M.Box(P(0f, 2.72f, 0f), new Vector3(1.28f, 0.08f, 1.28f), kioskC.Darkened(0.2f), yaw);
                    M.Cylinder(P(0f, 2.76f, 0f), 0.09f, 0.05f, 0.08f, 10, galv);
                    L.Box(P(0f, 2.375f, 0f), new Vector3(0.52f, 0.016f, 0.52f), Colors.White, yaw);

                    // payphone terminal inside against back wall (facing +n into booth)
                    M.Box(P(0f, 1.38f, -0.46f), new Vector3(0.34f, 0.48f, 0.13f), new Color("#bcc4cc"), yaw);
                    M.Box(P(0f, 1.52f, -0.392f), new Vector3(0.22f, 0.11f, 0.015f), new Color("#204e78"), yaw); // display screen
                    for (int kr = 0; kr < 4; kr++)
                    for (int kc = 0; kc < 3; kc++)
                        M.Box(P(-0.055f + kc * 0.055f, 1.36f - kr * 0.042f, -0.392f), new Vector3(0.036f, 0.028f, 0.012f), new Color("#e8ecef"), yaw);
                    // coin slot & return
                    T.Box(P(0.10f, 1.51f, -0.39f), new Vector3(0.02f, 0.06f, 0.012f), new Color("#1d2228"), yaw);
                    T.Box(P(0.08f, 1.22f, -0.39f), new Vector3(0.07f, 0.04f, 0.015f), new Color("#1d2228"), yaw);
                    // handset + cradle + cord boxes on left of unit
                    M.Box(P(-0.205f, 1.42f, -0.43f), new Vector3(0.06f, 0.28f, 0.08f), new Color("#2b3138"), yaw);
                    M.Box(P(-0.205f, 1.56f, -0.425f), new Vector3(0.08f, 0.05f, 0.09f), new Color("#23282e"), yaw);
                    M.Box(P(-0.205f, 1.28f, -0.425f), new Vector3(0.08f, 0.05f, 0.09f), new Color("#23282e"), yaw);
                    for (int cc = 0; cc < 4; cc++)
                        T.Box(P(-0.20f + (cc % 2 == 0 ? 0.012f : -0.012f), 1.22f - cc * 0.035f, -0.43f), new Vector3(0.016f, 0.028f, 0.016f), new Color("#1d2126"), yaw);
                    // stainless shelf below unit
                    M.Box(P(0f, 1.08f, -0.40f), new Vector3(0.44f, 0.025f, 0.20f), bright, yaw);
                    // instruction decal on door inside top
                    StreetArt.FaceQuad(PS, P(0f, 2.06f, 0.526f), n, 0.30f, 0.30f, 768, 256, 256, 256, 1024, 1024);
                    counts[4]++;
                    break;
                }

                case 5: // 香港行人護欄段（2.4m 長）：立柱底座、圓柱帽、上中下橫杆、11 根豎檔杆，全閉合
                {
                    Color railC = variant % 4 == 1 ? new Color("#bcc5c8") : new Color("#1f5f45");
                    float half = a * 0.5f - 0.04f;
                    Vector3 e0 = new Vector3(x, GroundY, z) - r * (a * 0.5f);
                    Vector3 e1 = new Vector3(x, GroundY, z) + r * (a * 0.5f);
                    if (!HarbourPublicSpace.ClearOfCarriageway(world, e0, 2.5f) ||
                        !HarbourPublicSpace.ClearOfCarriageway(world, e1, 2.5f) ||
                        !ClearLocal(0f, 0f, GroundY, 2.5f))
                    { rejClear++; break; }
                    foreach (float px in new[] { -half, half })
                    {
                        T.Box(P(px, 0.07f, 0f), new Vector3(0.14f, 0.26f, 0.14f), new Color("#8c8a82"), yaw);
                        M.Box(P(px, 0.68f, 0f), new Vector3(0.06f, 1.02f, 0.06f), railC, yaw);
                        M.Cylinder(P(px, 1.19f, 0f), 0.045f, 0.036f, 0.035f, 10, railC.Lightened(0.1f));
                    }
                    M.Box(P(0f, 1.16f, 0f), new Vector3(a - 0.06f, 0.045f, 0.045f), railC, yaw);
                    M.Box(P(0f, 0.27f, 0f), new Vector3(a - 0.08f, 0.038f, 0.038f), railC, yaw);
                    M.Box(P(0f, 0.74f, 0f), new Vector3(a - 0.08f, 0.028f, 0.028f), railC, yaw);
                    for (int i = 0; i < 11; i++)
                    {
                        float bx = -half + 0.11f + i * (a - 0.3f) / 10f;
                        M.Box(P(bx, 0.715f, 0f), new Vector3(0.022f, 0.85f, 0.022f), railC, yaw);
                    }
                    counts[5]++;
                    break;
                }

                case 6: // 矮燈 / 行人步道鑄鐵燈籠柱（3.6m）：底座法蘭、錐形杆身、梯手橫杆、玻璃燈罩與金屬尖頂蓋
                {
                    Color iron = new Color("#22332e");
                    T.Cylinder(baseC + Vector3.Up * -0.06f, 0.22f, 0.20f, 0.26f, 14, new Color("#767873"));
                    M.Cylinder(baseC + Vector3.Up * 0.19f, 0.18f, 0.115f, 0.46f, 14, iron);
                    M.Cylinder(baseC + Vector3.Up * 0.65f, 0.085f, 0.05f, 2.48f, 14, iron);
                    M.Cylinder(baseC + Vector3.Up * 0.70f, 0.13f, 0.13f, 0.045f, 14, iron.Lightened(0.12f));
                    M.Cylinder(baseC + Vector3.Up * 3.06f, 0.085f, 0.085f, 0.05f, 12, iron);
                    // cross ladder bar
                    M.Box(P(0f, 3.08f, 0f), new Vector3(0.56f, 0.03f, 0.03f), iron, yaw);
                    // lantern base tray, glowing inner core + outer glass + 4 corner mullions + pagoda cap + finial
                    M.Box(P(0f, 3.14f, 0f), new Vector3(0.36f, 0.05f, 0.36f), iron, yaw);
                    L.Box(P(0f, 3.33f, 0f), new Vector3(0.19f, 0.28f, 0.19f), Colors.White, yaw);
                    G.Box(P(0f, 3.33f, 0f), new Vector3(0.30f, 0.34f, 0.30f), Colors.White, yaw);
                    foreach (float cx in new[] { -0.155f, 0.155f })
                    foreach (float cz in new[] { -0.155f, 0.155f })
                        M.Box(P(cx, 3.33f, cz), new Vector3(0.028f, 0.36f, 0.028f), iron, yaw);
                    M.Cylinder(baseC + Vector3.Up * 3.50f, 0.25f, 0.045f, 0.20f, 8, iron);
                    M.Cylinder(baseC + Vector3.Up * 3.70f, 0.035f, 0.012f, 0.11f, 10, iron);
                    counts[6]++;
                    break;
                }

                case 7: // 花槽灌木組合：石砌花槽 + 花崗岩壓頂圈邊 + 泥土面 + 掃描高模灌木/花卉（帶程序化備援）
                {
                    float pl = a > 0.5f ? a : 2.3f, pw = b > 0.4f ? b : 0.95f;
                    Color stoneC = variant % 3 == 0 ? new Color("#b8b1a3") : (variant % 3 == 1 ? new Color("#9f9d97") : new Color("#c6bdae"));
                    T.Box(baseC + Vector3.Up * 0.06f, new Vector3(pl, 0.24f, pw), new Color("#8c887e"), yaw);
                    T.Box(P(0f, 0.34f, 0f), new Vector3(pl - 0.06f, 0.34f, pw - 0.06f), stoneC, yaw);
                    // recessed soil surface
                    T.Box(P(0f, 0.505f, 0f), new Vector3(pl - 0.26f, 0.04f, pw - 0.26f), new Color("#3d2e22"), yaw);
                    // granite coping rim strips (overhanging edge)
                    Color capC = stoneC.Lightened(0.12f);
                    foreach (float s in new[] { -1f, 1f })
                    {
                        T.Box(P(0f, 0.53f, s * (pw * 0.5f - 0.06f)), new Vector3(pl + 0.03f, 0.06f, 0.14f), capC, yaw);
                        T.Box(P(s * (pl * 0.5f - 0.06f), 0.53f, 0f), new Vector3(0.14f, 0.06f, pw + 0.03f), capC, yaw);
                    }
                    // high-poly scanned shrubs inside soil bed
                    const string plantRoot = "res://assets/nature/plants/";
                    int nShrub = 5;
                    bool loadedAny = false;
                    for (int i = 0; i < nShrub; i++)
                    {
                        string id = ((i + variant) % 3 == 0) ? "shrub_04" : "shrub_02";
                        string suffix = id == "shrub_04" ? "_2k.gltf" : "_2k.gltf";
                        var plant = RuntimeAssets.InstantiateFittedFull(plantRoot + id + "/" + id + suffix, new Vector3(0.92f, 0.78f, 0.82f), false, 170f, false);
                        float lx = -pl * 0.5f + 0.38f + i * (pl - 0.76f) / (nShrub - 1);
                        if (plant != null)
                        {
                            plant.Name = $"CurbsideShrub_{key}_{builtLocal(pl)}";
                            plant.Position = P(lx, 0.49f, (i % 2 == 0 ? -0.10f : 0.10f));
                            plant.Rotation = new Vector3(0f, i * 1.9f + seed * 0.7f, 0f);
                            StreetArt.ConfigureFurniture(plant, 170f, false);
                            world.AddChild(plant);
                            loadedAny = true;
                        }
                        else
                        {
                            StreetArt.Ellipsoid(T, P(lx, 0.72f, (i % 2 == 0 ? -0.10f : 0.10f)), new Vector3(0.46f, 0.34f, 0.40f), i % 2 == 0 ? new Color("#3c7a3e") : new Color("#2e6735"));
                        }
                    }
                    if (!loadedAny) rejAsset++;
                    // dense closed boxwood/hedge foliage mounds in rich greens (grounded in soil, above coping)
                    for (int m = 0; m < 6; m++)
                    {
                        float mx = -pl * 0.5f + 0.34f + m * (pl - 0.68f) / 5f;
                        float mz = (m % 2 == 0 ? -0.11f : 0.11f);
                        Color gc = m % 3 == 0 ? new Color("#2f7038") : (m % 3 == 1 ? new Color("#3e8644") : new Color("#265c30"));
                        StreetArt.Ellipsoid(T, P(mx, 0.63f, mz), new Vector3(0.30f, 0.24f, 0.27f), gc, 6, 10);
                    }
                    counts[7]++;
                    break;
                }

                case 8: // 香港有蓋垃圾桶（紫灰 / 橙棕）：底座盤、環形箍身、圓蓋帽檐、四側投擲口、圓徽牌
                    BuildLitterBin(M, T, P, yaw, n, r, 0f, 0f, variant % 3);
                counts[8]++;
                break;

                case 9: // 消防栓：黃色底座環、紅色栓身、三向出水口與頂帽螺母
                {
                    Color red = new Color("#c92b2b"), yel = new Color("#e5bd34");
                    T.Cylinder(baseC + Vector3.Up * -0.06f, 0.24f, 0.24f, 0.25f, 14, yel);
                    M.Cylinder(baseC + Vector3.Up * 0.19f, 0.15f, 0.145f, 0.62f, 14, red);
                    M.Cylinder(baseC + Vector3.Up * 0.79f, 0.165f, 0.085f, 0.11f, 14, red.Lightened(0.06f));
                    M.Box(P(0f, 0.93f, 0f), new Vector3(0.06f, 0.06f, 0.06f), bright, yaw);
                    // two side nozzles and one front pumper nozzle via closed Rod prisms
                    foreach (float s in new[] { -1f, 1f })
                    {
                        StreetArt.Rod(M, P(s * 0.11f, 0.62f, 0f), P(s * 0.23f, 0.62f, 0f), 0.055f, 10, red);
                        StreetArt.Rod(M, P(s * 0.23f, 0.62f, 0f), P(s * 0.255f, 0.62f, 0f), 0.064f, 10, bright);
                    }
                    StreetArt.Rod(M, P(0f, 0.53f, 0.11f), P(0f, 0.53f, 0.27f), 0.072f, 12, red);
                    StreetArt.Rod(M, P(0f, 0.53f, 0.27f), P(0f, 0.53f, 0.30f), 0.08f, 12, bright);
                    M.Cylinder(baseC + Vector3.Up * 0.28f, 0.165f, 0.165f, 0.05f, 14, yel);
                    counts[9]++;
                    break;
                }

                case 10: // 行道樹樹池（花崗岩樹池邊 + 樹蓋板格柵 + 高模掃描橡樹）
                {
                    T.Box(P(0f, 0.13f, 0f), new Vector3(1.28f, 0.28f, 1.28f), new Color("#473626"), yaw); // dark soil pad y 4.79..5.07m
                    // overwrite soil top cleanly: use kerb ring around perimeter (closed boxes) + soil pad inside
                    foreach (float s in new[] { -1f, 1f })
                    {
                        T.Box(P(0f, 0.14f, s * 0.72f), new Vector3(1.60f, 0.34f, 0.16f), new Color("#a9a59b"), yaw);
                        T.Box(P(s * 0.72f, 0.14f, 0f), new Vector3(0.16f, 0.34f, 1.28f), new Color("#a9a59b"), yaw);
                    }
                    // steel tree grate crossbars on soil surface
                    for (int g = -2; g <= 2; g++)
                        M.Box(P(g * 0.18f, 0.274f, 0f), new Vector3(0.035f, 0.018f, 1.22f), new Color("#4d5358"), yaw);
                    M.Box(P(0f, 0.274f, -0.42f), new Vector3(1.20f, 0.018f, 0.035f), new Color("#4d5358"), yaw);
                    M.Box(P(0f, 0.274f, 0.42f), new Vector3(1.20f, 0.018f, 0.035f), new Color("#4d5358"), yaw);

                    float th = Mathf.Clamp(a, 5.5f, 8.6f), sp = Mathf.Clamp(b, 0.75f, 1.2f);
                    treeSpecs.Add(new CityTreeKit.TreeSpec(new Vector3(x, 4.86f, z), th, sp, (seed * 1.71f) % Mathf.Tau, CityTreeKit.TreeSpecies.Banyan, variant & 1));
                    counts[10]++;
                    break;
                }

                case 11: // 公園/海濱長椅：石材腳墩、鑄鐵支架與扶手、木座板與靠背板（坐高 0.43m 貼合人行道）
                {
                    bool metalSeat = variant % 2 == 1;
                    Color woodC = metalSeat ? new Color("#25615e") : new Color("#8e5d38");
                    foreach (float s in new[] { -1f, 1f })
                    {
                        T.Box(P(s * 0.88f, 0.12f, 0f), new Vector3(0.26f, 0.36f, 0.60f), new Color("#9c978c"), yaw); // foot block y 4.74..5.10
                        M.Box(P(s * 0.85f, 0.42f, 0f), new Vector3(0.07f, 0.28f, 0.48f), darkSteel, yaw); // leg to seat underside
                        M.Box(P(s * 0.85f, 0.74f, -0.25f), new Vector3(0.05f, 0.62f, 0.055f), darkSteel, yaw); // back post
                        M.Box(P(s * 0.96f, 0.79f, -0.02f), new Vector3(0.045f, 0.04f, 0.46f), darkSteel, yaw); // armrest top
                        M.Box(P(s * 0.96f, 0.68f, 0.18f), new Vector3(0.045f, 0.22f, 0.04f), darkSteel, yaw);
                    }
                    for (int s = 0; s < 5; s++)
                        (metalSeat ? M : W).Box(P(0f, 0.585f, -0.19f + s * 0.095f), new Vector3(1.96f, 0.042f, 0.08f), woodC, yaw);
                    for (int s = 0; s < 3; s++)
                        (metalSeat ? M : W).Box(P(0f, 0.78f + s * 0.11f, -0.27f - s * 0.008f), new Vector3(1.96f, 0.085f, 0.04f), woodC, yaw);
                    counts[11]++;
                    break;
                }

                case 12: // 廣場鋪裝分色塊（0.04m 厚閉合石材鋪裝板，直接坐於 4.78 地面或 4.97 人行道上）或人行道盲道條
                {
                    if (variant == 3)
                    {
                        if (!ClearLocal(0f, 0f, GroundY, 2.8f)) { rejClear++; break; }
                        T.Box(new Vector3(x, 4.981f, z), new Vector3(a, 0.018f, b), new Color("#d8b23e"), yaw);
                        for (int row = -2; row <= 2; row++)
                        for (int k = 0; k < 18; k++)
                        {
                            float lz = -b * 0.45f + b * 0.9f * (k / 17f);
                            M.Cylinder(new Vector3(x, 4.990f, z) + r * (row * a * 0.17f) + n * lz, 0.017f, 0.015f, 0.008f, 6, new Color("#f0cc55"));
                        }
                    }
                    else
                    {
                        float py = variant >= 4 ? 4.992f : 4.800f;
                        if (!HarbourPublicSpace.ClearOfCarriageway(world, new Vector3(x, py, z), 2.75f) ||
                            !ClearLocal(-a * 0.5f, -b * 0.5f, py, 2.3f) || !ClearLocal(a * 0.5f, b * 0.5f, py, 2.3f) ||
                            !ClearLocal(-a * 0.5f, b * 0.5f, py, 2.3f) || !ClearLocal(a * 0.5f, -b * 0.5f, py, 2.3f))
                        { rejClear++; break; }
                        Color col = variant switch { 0 => new Color("#c5bba8"), 1 => new Color("#b9b5ac"), 4 => new Color("#cfc5b2"), _ => new Color("#c3beb4") };
                        Get(paveB, key).Box(new Vector3(x, py, z), new Vector3(a - 0.03f, 0.04f, b - 0.03f), col, yaw);
                    }
                    counts[12]++;
                    break;
                }
            }
            totalBuilt++;
        }

        CommitAll(world, metalB, "HKPropMetal", metalMat, 210f, true);
        CommitAll(world, paintB, "HKPropPaint", paintMat, 210f, true);
        CommitAll(world, woodB, "HKPropWood", woodMat, 190f, true);
        CommitAll(world, glassB, "HKPropGlass", glassMat, 170f, false);
        CommitAll(world, signB, "HKPropSignFace", signMat, 220f, false);
        CommitAll(world, adB, "HKPropAdFace", adMat, 260f, false);
        CommitAll(world, propSignB, "HKPropMiscFace", propSignMat, 200f, false);
        CommitAll(world, lampB, "HKPropLampGlow", lampMat, 210f, false);
        CommitAll(world, paveB, "HKPropPaving", paveMat, 250f, false);

        // High-poly scanned harbour oak trees in new pocket tree pits (LOD-chunked by CityTreeKit)
        if (treeSpecs.Count > 0 && CityTreeKit.LoadHarbourTree())
            CityTreeKit.BuildHarbourTrees(treeSpecs, world);

        GD.Print($"[HKCurbside] read={totalRead} built={totalBuilt} kinds=[{string.Join(",", counts)}] trees={treeSpecs.Count} rejClear={rejClear} rejStruct={rejStruct} night={night}");
    }

    private static int builtLocal(float pl) => Mathf.RoundToInt(pl * 100);

    private static void MBoxRing(MeshBatch M, Func<float, float, float, Vector3> P, float cx, float y, float cz, float r, float h, float yaw, Color c)
        => M.Cylinder(P(cx, y, cz), r, r, h, 12, c);

    private static void CommitAll(Node parent, Dictionary<int, MeshBatch> batches, string prefix, Material mat, float visEnd, bool shadow)
    {
        foreach (var kv in batches)
        {
            if (kv.Value.IsEmpty) continue;
            kv.Value.Commit(parent, $"{prefix}_{kv.Key}", mat, shadow, true).VisibilityRangeEnd = visEnd;
        }
    }

    private static void BuildLitterBin(MeshBatch M, MeshBatch T, Func<float, float, float, Vector3> P, float yaw, Vector3 n, Vector3 r, float ox, float oz, int variant)
    {
        Color body = variant == 0 ? new Color("#3e3c49") : (variant == 1 ? new Color("#d37732") : new Color("#2f5d4c"));
        Vector3 Off(float lx, float ly, float lz) => P(lx + ox, ly, lz + oz);
        T.Cylinder(Off(0f, -0.06f, 0f), 0.34f, 0.34f, 0.25f, 14, new Color("#767a78")); // footing disc
        M.Cylinder(Off(0f, 0.19f, 0f), 0.27f, 0.285f, 0.82f, 16, body); // barrel body
        M.Cylinder(Off(0f, 0.32f, 0f), 0.288f, 0.288f, 0.025f, 16, body.Darkened(0.18f));
        M.Cylinder(Off(0f, 0.78f, 0f), 0.295f, 0.295f, 0.025f, 16, body.Darkened(0.18f));
        // hood roof dome with overhanging rim
        M.Cylinder(Off(0f, 0.99f, 0f), 0.33f, 0.24f, 0.20f, 16, body.Lightened(0.05f));
        M.Cylinder(Off(0f, 1.19f, 0f), 0.24f, 0.21f, 0.04f, 16, body.Lightened(0.1f));
        // 4 dark side disposal openings under hood (oriented boxes around circumference)
        for (int k = 0; k < 4; k++)
        {
            float ang = k * Mathf.Pi * 0.5f + yaw;
            Vector3 dir = new Vector3(Mathf.Sin(ang), 0f, Mathf.Cos(ang));
            Vector3 p = Off(0f, 0f, 0f) + new Vector3(dir.X * 0.265f, 0.92f, dir.Z * 0.265f);
            T.Box(p, new Vector3(0.15f, 0.10f, 0.07f), new Color("#15181c"), ang);
        }
        // front silver emblem plaque + inner dot
        T.Box(Off(0f, 0.60f, 0f) + new Vector3(n.X * 0.283f, 0f, n.Z * 0.283f), new Vector3(0.10f, 0.10f, 0.014f), new Color("#d4d8db"), yaw);
        T.Box(Off(0f, 0.60f, 0f) + new Vector3(n.X * 0.292f, 0f, n.Z * 0.292f), new Vector3(0.04f, 0.04f, 0.01f), body, yaw);
    }
}
