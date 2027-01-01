using Godot;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace ApexOverflowNative;

/// <summary>
/// 香港主赛道沿线空地景观：离线布尔避让后的贴地铺装/草地/种植池/社区球场三角网格，
/// 以及高模扫描树、灌木 MultiMesh、真实街具与闭合精细篮球架/五人足球门/场边围网。
///
/// 地面高度层叠：HKPavement=4.78, Parks=4.88, HarbourWalks=4.935–4.972, Streets=4.994,
/// 本景观层 y=5.015（全部材料在同一平面做互斥布尔差，无共面重叠），主赛道沥青顶约 5.035。
/// 多边形已在离线阶段挖去：主赛道 HalfWidth+2.5m（隧道/并行匝道更宽）、OSM 侧路（半宽+2m）、
/// 可见建筑与 hull/地标落地外扩 1.2m、水面外扩 2m、既有树池/座椅/人行道设施与天桥楼梯。
/// </summary>
internal static class HongKongEmptyLotKit
{
    private const string RouteRoot = "res://assets/models/hongkong/routes/";
    private const string TexRoot = RouteRoot + "landscape/";
    private const float SurfaceY = 5.015f;

    private sealed record SurfaceMat(string Stem, float Tile, float Roughness, float NormalScale, bool Repeat);

    private sealed class BatchGroup
    {
        public readonly MeshBatch Stone = new();
        public readonly MeshBatch Metal = new();
        public readonly MeshBatch Paint = new();
        public readonly MeshBatch Glow = new();

        public bool IsEmpty => Stone.IsEmpty && Metal.IsEmpty && Paint.IsEmpty && Glow.IsEmpty;
    }

    internal static void Build(RaceWorld world)
    {
        // A/B inspection switch (unset by default; set HK_LANDSCAPE_DISABLE=1 to render the pre-change scene).
        if (string.Equals(System.Environment.GetEnvironmentVariable("HK_LANDSCAPE_DISABLE"), "1", StringComparison.Ordinal))
            return;
        if (world.GetNodeOrNull("HongKongEmptyLotLandscape") != null)
            return;

        var root = new Node3D { Name = "HongKongEmptyLotLandscape" };
        world.AddChild(root);

        string surfaceFile = RuntimeAssets.Resolve(RouteRoot + "empty-lot-surfaces.bin");
        string propsFile = RuntimeAssets.Resolve(RouteRoot + "empty-lot-props.csv");
        if (!File.Exists(surfaceFile) || !File.Exists(propsFile))
        {
            GD.PushWarning("[EmptyLot] data missing; root created without landscape");
            return;
        }

        int surfaceChunks = 0, surfaceTris = 0;
        try
        {
            (surfaceChunks, surfaceTris) = LoadSurfaces(root, surfaceFile);
        }
        catch (Exception ex)
        {
            GD.PushError($"[EmptyLot] surface load failed: {ex}");
            return;
        }

        var treeSpecs = new List<CityTreeKit.TreeSpec>();
        var shrubs = new List<(Vector3 Pos, float Yaw, float Height, float Spread)>();
        var groups = new Dictionary<(int, int), BatchGroup>();
        BatchGroup GroupFor(Vector3 p)
        {
            var key = (Mathf.FloorToInt(p.X / 96f), Mathf.FloorToInt(p.Z / 96f));
            if (!groups.TryGetValue(key, out var g)) groups[key] = g = new BatchGroup();
            return g;
        }

        int[] furnitureCount = new int[6];
        try
        {
            foreach (string raw in File.ReadLines(propsFile))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith('#')) continue;
                string[] f = line.Split(',');
                if (f.Length < 8) continue;
                float V(int i) => float.Parse(f[i], CultureInfo.InvariantCulture);
                int kind = int.Parse(f[0], CultureInfo.InvariantCulture);
                float x = V(1), y = V(2), z = V(3), yaw = V(4), p0 = V(5), p1 = V(6), p2 = V(7);
                var pos = new Vector3(x, y, z);
                var basis = new Basis(Vector3.Up, yaw);
                var group = GroupFor(pos);
                switch (kind)
                {
                    case 1:
                        if (p2 < 10f) break; // Non-park / street-side trees omitted; potted species only in parks.
                        var sp = CityTreeKit.TreeSpecies.Oak;
                        int variantIdx = Mathf.PosMod((int)p2 - 10, 2);
                        treeSpecs.Add(new CityTreeKit.TreeSpec(pos, p0, p1, yaw, sp, variantIdx));
                        break;
                    case 2:
                        if (CityFurnitureKit.PlaceBench(root, pos, yaw) != null) furnitureCount[0]++;
                        break;
                    case 3:
                        if (CityFurnitureKit.PlaceLamp(root, pos, yaw) != null) furnitureCount[1]++;
                        break;
                    case 4:
                        if (CityFurnitureKit.PlacePlanter(root, pos, yaw) != null) furnitureCount[2]++;
                        break;
                    case 5:
                        if (CityFurnitureKit.PlaceTrashCan(root, pos, yaw) != null) furnitureCount[3]++;
                        break;
                    case 6:
                        AddBox(group.Stone, pos + Vector3.Up * (p2 * .5f), new Vector3(p0, p2, p1), basis, new Color("#c5c0b5"));
                        break;
                    case 7:
                        BuildBasketballHoop(group, pos, yaw);
                        break;
                    case 8:
                        AddClosedCylinder(group.Metal, pos, p1 * 1.18f, p1, p0, 12, new Color("#3b6759"));
                        // Post cap finial
                        AddBox(group.Metal, pos + Vector3.Up * (p0 + .025f), new Vector3(p1 * 2.5f, .05f, p1 * 2.5f), Basis.Identity, new Color("#4b7c6c"));
                        break;
                    case 9:
                        AddBox(group.Metal, pos, new Vector3(p0, p1, p2), basis, new Color("#467569"));
                        break;
                    case 10:
                        BuildFutsalGoal(group, pos, yaw, p0, p1, p2);
                        break;
                    case 11:
                        AddClosedCylinder(group.Metal, pos, .095f, .082f, Mathf.Max(.2f, p0 - .11f), 14, new Color("#3f484e"));
                        AddClosedCylinder(group.Metal, pos + Vector3.Up * .03f, .125f, .125f, .06f, 14, new Color("#2f363b"));
                        AddClosedCylinder(group.Glow, pos + Vector3.Up * (p0 - .13f), .078f, .078f, .085f, 14, new Color("#ffe0a6"));
                        break;
                    case 12:
                        shrubs.Add((pos, yaw, Mathf.Clamp(p0, .35f, 1.8f), Mathf.Clamp(p1, .5f, 1.5f)));
                        break;
                }
            }
        }
        catch (Exception ex)
        {
            GD.PushError($"[EmptyLot] prop load failed after partial build: {ex}");
        }

        // Commit closed 3D landscape detail meshes in 96m spatial cells.
        var stoneMat = MeshBatch.VertexColorMaterial(.86f, 0f, true);
        var metalMat = MeshBatch.VertexColorMaterial(.42f, .55f, true);
        var paintMat = MeshBatch.VertexColorMaterial(.56f, .04f, true);
        var glowMat = MeshBatch.EmissiveMaterial(new Color("#ffd38a"), 2.3f, .35f);
        int detailNodes = 0;
        foreach (var kv in groups)
        {
            string tag = $"{kv.Key.Item1}_{kv.Key.Item2}";
            CommitDetail(root, kv.Value.Stone, $"HongKongEmptyLotLandscape_Stone_{tag}", stoneMat, true, 1300f, ref detailNodes);
            CommitDetail(root, kv.Value.Metal, $"HongKongEmptyLotLandscape_Metal_{tag}", metalMat, true, 1350f, ref detailNodes);
            CommitDetail(root, kv.Value.Paint, $"HongKongEmptyLotLandscape_Paint_{tag}", paintMat, true, 1250f, ref detailNodes);
            CommitDetail(root, kv.Value.Glow, $"HongKongEmptyLotLandscape_Glow_{tag}", glowMat, false, 900f, ref detailNodes);
        }

        int treeLodNodes = 0;
        if (treeSpecs.Count > 0)
        {
            var treeRoot = new Node3D { Name = "HongKongEmptyLotLandscape_ScanTrees" };
            root.AddChild(treeRoot);
            // Uses full Poly Haven tree_small_02 scan with geometric LODs: near >=35k tris, far >=10k tris.
            treeLodNodes = CityTreeKit.BuildLayered(CityTreeKit.TreeLod.Street, treeSpecs, treeRoot, compactStreetFar: true);
        }
        int shrubInstances = BuildShrubMultiMeshes(root, shrubs);
        GD.Print($"[EmptyLot] built chunks={surfaceChunks} groundTris={surfaceTris:N0} trees={treeSpecs.Count} (lodNodes={treeLodNodes}) " +
                 $"shrubs={shrubInstances} benches={furnitureCount[0]} lamps={furnitureCount[1]} planters={furnitureCount[2]} bins={furnitureCount[3]} detailNodes={detailNodes}");
    }

    private static (int, int) LoadSurfaces(Node3D root, string file)
    {
        var materials = new List<SurfaceMat>();
        var godotMats = new List<StandardMaterial3D>();
        int chunks = 0, totalTris = 0;
        using var stream = new MemoryStream(File.ReadAllBytes(file), false);
        using var reader = new BinaryReader(stream);
        string magic = new string(reader.ReadChars(4));
        int version = reader.ReadInt32();
        if (magic != "HKL1" || version != 1) throw new InvalidDataException($"Invalid landscape mesh header {magic}/{version}");
        int matCount = reader.ReadInt32();
        for (int i = 0; i < matCount; i++)
        {
            int byteLen = reader.ReadInt32();
            string stem = System.Text.Encoding.UTF8.GetString(reader.ReadBytes(byteLen));
            float tile = reader.ReadSingle(), rough = reader.ReadSingle(), nScale = reader.ReadSingle();
            int rep = reader.ReadInt32();
            materials.Add(new SurfaceMat(stem, tile, rough, nScale, rep != 0));
            godotMats.Add(CreateSurfaceMaterial(stem, rough, nScale, rep != 0));
        }
        int chunkCount = reader.ReadInt32();
        for (int c = 0; c < chunkCount; c++)
        {
            int mIdx = reader.ReadInt32();
            int vCount = reader.ReadInt32();
            int iCount = reader.ReadInt32();
            if (mIdx < 0 || mIdx >= godotMats.Count || vCount < 3 || iCount < 3)
                throw new InvalidDataException($"Bad surface chunk {c}");
            var verts = new Vector3[vCount];
            var uvs = new Vector2[vCount];
            var normals = new Vector3[vCount];
            for (int v = 0; v < vCount; v++)
            {
                float x = reader.ReadSingle(), y = reader.ReadSingle(), z = reader.ReadSingle();
                float u = reader.ReadSingle(), w = reader.ReadSingle();
                verts[v] = new Vector3(x, y, z);
                uvs[v] = new Vector2(u, w);
                normals[v] = Vector3.Up;
            }
            var indices = new int[iCount];
            for (int i = 0; i < iCount; i++) indices[i] = reader.ReadInt32();

            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = verts;
            arrays[(int)Mesh.ArrayType.Normal] = normals;
            arrays[(int)Mesh.ArrayType.TexUV] = uvs;
            arrays[(int)Mesh.ArrayType.Index] = indices;
            var mesh = new ArrayMesh();
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            var mi = new MeshInstance3D
            {
                Name = $"HongKongEmptyLotLandscape_Surface_{c:0000}_M{mIdx}",
                Mesh = mesh,
                MaterialOverride = godotMats[mIdx],
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                VisibilityRangeEnd = 2800f,
                VisibilityRangeFadeMode = GeometryInstance3D.VisibilityRangeFadeModeEnum.Disabled,
                ExtraCullMargin = 6f,
            };
            root.AddChild(mi);
            chunks++;
            totalTris += iCount / 3;
        }
        return (chunks, totalTris);
    }

    private static StandardMaterial3D CreateSurfaceMaterial(string stem, float roughness, float normalScale, bool repeat)
    {
        var mat = new StandardMaterial3D
        {
            AlbedoTexture = LoadPngTexture(stem + ".png", true),
            Roughness = roughness,
            Metallic = 0f,
            TextureRepeat = repeat,
            TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        };
        if (normalScale > 0.01f)
        {
            string normalName = stem + "_n.png";
            if (File.Exists(RuntimeAssets.Resolve(TexRoot + normalName)))
            {
                mat.NormalEnabled = true;
                mat.NormalTexture = LoadPngTexture(normalName, true);
                mat.NormalScale = normalScale;
            }
        }
        return mat;
    }

    private static Texture2D LoadPngTexture(string fileName, bool mipmaps)
    {
        string path = RuntimeAssets.Resolve(TexRoot + fileName);
        using var image = Image.LoadFromFile(path);
        if (image == null || image.IsEmpty())
            throw new FileNotFoundException("Landscape PNG missing or unreadable", path);
        if (mipmaps && !image.HasMipmaps()) image.GenerateMipmaps();
        return ImageTexture.CreateFromImage(image);
    }

    private static void CommitDetail(Node3D root, MeshBatch batch, string name, Material mat, bool shadow, float visEnd, ref int count)
    {
        if (batch.IsEmpty) return;
        var node = batch.Commit(root, name, mat, shadow, true);
        node.VisibilityRangeEnd = visEnd;
        node.VisibilityRangeFadeMode = GeometryInstance3D.VisibilityRangeFadeModeEnum.Disabled;
        count++;
    }

    private static int BuildShrubMultiMeshes(Node3D root, List<(Vector3 Pos, float Yaw, float Height, float Spread)> shrubs)
    {
        if (shrubs.Count == 0) return 0;
        const string path = "res://assets/nature/plants/shrub_04/shrub_04_2k.gltf";
        Node3D? template = RuntimeAssets.InstantiateFittedFull(path, new Vector3(1.25f, 1f, 1.25f), false, 0f, false);
        if (template == null) return 0;
        var meshParts = new List<(Mesh Mesh, Transform3D Local)>();
        CollectMeshParts(template, Transform3D.Identity, meshParts);
        template.Free();
        if (meshParts.Count == 0) return 0;
        var tunedParts = new List<(Mesh Mesh, Transform3D Local)>();
        for (int i = 0; i < meshParts.Count; i++)
        {
            Mesh m = meshParts[i].Mesh;
            if (MidgroundLod.BuildReduced(m, 8_000, out _) is Mesh reduced)
                m = reduced;
            for (int s = 0; s < m.GetSurfaceCount(); s++)
            {
                if (m.SurfaceGetMaterial(s) is BaseMaterial3D sm)
                {
                    sm.Transparency = BaseMaterial3D.TransparencyEnum.AlphaScissor;
                    sm.AlphaScissorThreshold = 0.38f;
                    sm.CullMode = BaseMaterial3D.CullModeEnum.Disabled;
                    sm.AlbedoColor = new Color(1f, 1f, 1f, 1f);
                    sm.Roughness = 0.85f;
                }
            }
            tunedParts.Add((m, meshParts[i].Local));
        }
        meshParts = tunedParts;

        var buckets = new Dictionary<(int Part, int Cx, int Cz), List<(Vector3 Pos, float Yaw, float Height, float Spread)>>();
        foreach (var s in shrubs)
        {
            var key = (0, Mathf.FloorToInt(s.Pos.X / 48f), Mathf.FloorToInt(s.Pos.Z / 48f));
            if (!buckets.TryGetValue(key, out var list)) buckets[key] = list = new();
            list.Add(s);
        }
        int instances = 0;
        for (int partIdx = 0; partIdx < meshParts.Count; partIdx++)
        {
            var (mesh, localXform) = meshParts[partIdx];
            foreach (var kv in buckets)
            {
                var list = kv.Value;
                var center = new Vector3((kv.Key.Item2 + .5f) * 48f, 0f, (kv.Key.Item3 + .5f) * 48f);
                var mm = new MultiMesh
                {
                    TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                    Mesh = mesh,
                    InstanceCount = list.Count,
                };
                Aabb bounds = default;
                bool hasBounds = false;
                for (int i = 0; i < list.Count; i++)
                {
                    var s = list[i];
                    var scaleBasis = Basis.FromScale(new Vector3(s.Spread, s.Height, s.Spread));
                    var world = new Transform3D(new Basis(Vector3.Up, s.Yaw) * scaleBasis, s.Pos) * localXform;
                    var local = new Transform3D(world.Basis, world.Origin - center);
                    mm.SetInstanceTransform(i, local);
                    Aabb b = local * mesh.GetAabb();
                    bounds = hasBounds ? bounds.Merge(b) : b;
                    hasBounds = true;
                }
                var node = new MultiMeshInstance3D
                {
                    Name = $"HongKongEmptyLotLandscape_Shrubs_P{partIdx}_{kv.Key.Item2}_{kv.Key.Item3}",
                    Multimesh = mm,
                    Position = center,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                    VisibilityRangeEnd = 142f,
                    VisibilityRangeFadeMode = GeometryInstance3D.VisibilityRangeFadeModeEnum.Disabled,
                    CustomAabb = hasBounds ? bounds.Grow(.8f) : new Aabb(-Vector3.One, Vector3.One * 4f),
                };
                root.AddChild(node);
                instances += list.Count;
            }
        }
        return instances;
    }

    private static void CollectMeshParts(Node node, Transform3D parentXform, List<(Mesh, Transform3D)> output)
    {
        foreach (Node child in node.GetChildren())
        {
            if (child is not Node3D n3) continue;
            Transform3D worldXform = parentXform * n3.Transform;
            if (n3 is MeshInstance3D mi && mi.Mesh != null) output.Add((mi.Mesh, worldXform));
            CollectMeshParts(n3, worldXform, output);
        }
    }

    // ---------------- Closed procedural landscape equipment geometry ----------------

    private static void AddBox(MeshBatch b, Vector3 center, Vector3 size, Basis basis, Color color)
    {
        Vector3 h = size * .5f;
        Vector3 W(float x, float y, float z) => center + basis * new Vector3(x * h.X, y * h.Y, z * h.Z);
        void Face(Vector3 a, Vector3 c, Vector3 d, Vector3 e, Vector3 normal) =>
            b.Quad(a, c, d, e, color, basis * normal);
        Face(W(-1,-1,-1), W(-1,1,-1), W(-1,1,1), W(-1,-1,1), Vector3.Left);
        Face(W(1,-1,-1), W(1,-1,1), W(1,1,1), W(1,1,-1), Vector3.Right);
        Face(W(-1,-1,-1), W(1,-1,-1), W(1,-1,1), W(-1,-1,1), Vector3.Down);
        Face(W(-1,1,-1), W(-1,1,1), W(1,1,1), W(1,1,-1), Vector3.Up);
        Face(W(-1,-1,-1), W(1,-1,-1), W(1,1,-1), W(-1,1,-1), Vector3.Forward);
        Face(W(-1,-1,1), W(-1,1,1), W(1,1,1), W(1,-1,1), Vector3.Back);
    }

    private static void AddClosedCylinder(MeshBatch b, Vector3 baseCenter, float rBottom, float rTop, float height, int sides, Color color)
    {
        Vector3 top = baseCenter + Vector3.Up * height;
        for (int i = 0; i < sides; i++)
        {
            float a0 = Mathf.Tau * i / sides, a1 = Mathf.Tau * (i + 1) / sides;
            Vector3 d0 = new(Mathf.Cos(a0), 0f, Mathf.Sin(a0)), d1 = new(Mathf.Cos(a1), 0f, Mathf.Sin(a1));
            Vector3 b0 = baseCenter + d0 * rBottom, b1 = baseCenter + d1 * rBottom;
            Vector3 t0 = top + d0 * rTop, t1 = top + d1 * rTop;
            Vector3 outward = (d0 + d1).Normalized();
            b.Quad(b0, b1, t1, t0, color, outward);
            b.Tri(top, t0, t1, color, Vector3.Up);
            b.Tri(baseCenter, b1, b0, color, Vector3.Down);
        }
    }

    private static void AddRod(MeshBatch b, Vector3 a, Vector3 z, float radius, Color color, int sides = 10)
    {
        Vector3 axis = z - a;
        float len = axis.Length();
        if (len < 1e-4f || radius < 1e-4f) return;
        Vector3 dir = axis / len;
        Vector3 refUp = Mathf.Abs(dir.Y) < .92f ? Vector3.Up : Vector3.Right;
        Vector3 u = dir.Cross(refUp).Normalized();
        Vector3 v = dir.Cross(u).Normalized();
        var ra = new Vector3[sides];
        var rz = new Vector3[sides];
        for (int i = 0; i < sides; i++)
        {
            float t = Mathf.Tau * i / sides;
            Vector3 off = u * (Mathf.Cos(t) * radius) + v * (Mathf.Sin(t) * radius);
            ra[i] = a + off;
            rz[i] = z + off;
        }
        for (int i = 0; i < sides; i++)
        {
            int j = (i + 1) % sides;
            Vector3 outN = ((ra[i] + ra[j]) * .5f - a).Normalized();
            b.Quad(ra[i], ra[j], rz[j], rz[i], color, outN);
            b.Tri(a, ra[j], ra[i], color, -dir);
            b.Tri(z, rz[i], rz[j], color, dir);
        }
    }

    private static void AddTorus(MeshBatch b, Vector3 center, Basis basis, float majorR, float minorR,
        int majorSeg, int minorSeg, Color color)
    {
        Vector3 P(int i, int j)
        {
            float u = Mathf.Tau * (i % majorSeg) / majorSeg;
            float v = Mathf.Tau * (j % minorSeg) / minorSeg;
            float r = majorR + minorR * Mathf.Cos(v);
            return center + basis * new Vector3(r * Mathf.Cos(u), minorR * Mathf.Sin(v), r * Mathf.Sin(u));
        }
        for (int i = 0; i < majorSeg; i++)
        {
            for (int j = 0; j < minorSeg; j++)
            {
                Vector3 a = P(i, j), c = P(i + 1, j), d = P(i + 1, j + 1), e = P(i, j + 1);
                float um = Mathf.Tau * (i + .5f) / majorSeg;
                Vector3 tubeCenter = center + basis * new Vector3(majorR * Mathf.Cos(um), 0f, majorR * Mathf.Sin(um));
                Vector3 n = (a + c + d + e) * .25f - tubeCenter;
                b.Quad(a, c, d, e, color, n.Normalized());
            }
        }
    }

    private static void BuildBasketballHoop(BatchGroup g, Vector3 origin, float yaw)
    {
        Basis yawB = new Basis(Vector3.Up, yaw);
        Vector3 P(float lx, float ly, float lz) => origin + yawB * new Vector3(lx, ly, lz);
        Color navy = new("#24557d"), pad = new("#1d436b"), steel = new("#5a6870"), white = new("#eef1ea"),
            orange = new("#e66628"), rimRed = new("#d95326");

        // Closed padded base + anchor plate
        AddBox(g.Paint, P(-.15f, .18f, 0f), new Vector3(.78f, .36f, .95f), yawB, pad);
        AddBox(g.Metal, P(-.15f, .025f, 0f), new Vector3(.88f, .05f, 1.06f), yawB, steel);
        // Stanchion vertical column and engineered double boom truss
        AddRod(g.Metal, P(-.32f, .3f, 0f), P(-.32f, 2.5f, 0f), .105f, steel, 16);
        AddBox(g.Paint, P(-.32f, 1.2f, 0f), new Vector3(.25f, 1.35f, .25f), yawB, pad); // front padded wrap
        AddRod(g.Metal, P(-.32f, 2.25f, 0f), P(1.28f, 3.74f, 0f), .068f, steel, 12);
        AddRod(g.Metal, P(-.32f, 3.18f, 0f), P(1.28f, 3.36f, 0f), .055f, steel, 12);
        foreach (float side in new[] { -.52f, .52f })
        {
            AddRod(g.Metal, P(.98f, 3.65f, side), P(1.29f, 3.65f, side), .036f, steel, 8);
            AddRod(g.Metal, P(.98f, 3.12f, side), P(1.29f, 3.12f, side), .032f, steel, 8);
            AddRod(g.Metal, P(1.1f, 3.12f, side), P(1.1f, 3.65f, side), .026f, steel, 8);
        }

        // Tempered acrylic backboard with perimeter frame and orange shooter square
        AddBox(g.Paint, P(1.30f, 3.425f, 0f), new Vector3(.06f, 1.05f, 1.80f), yawB, white);
        AddBox(g.Metal, P(1.30f, 3.935f, 0f), new Vector3(.08f, .055f, 1.86f), yawB, navy);
        AddBox(g.Metal, P(1.30f, 2.915f, 0f), new Vector3(.08f, .055f, 1.86f), yawB, navy);
        AddBox(g.Metal, P(1.30f, 3.425f, -.905f), new Vector3(.08f, 1.08f, .05f), yawB, navy);
        AddBox(g.Metal, P(1.30f, 3.425f, .905f), new Vector3(.08f, 1.08f, .05f), yawB, navy);
        // Shooter square on inner face (facing court)
        AddBox(g.Paint, P(1.333f, 3.49f, 0f), new Vector3(.012f, .026f, .62f), yawB, orange);
        AddBox(g.Paint, P(1.333f, 3.055f, 0f), new Vector3(.012f, .026f, .62f), yawB, orange);
        AddBox(g.Paint, P(1.333f, 3.272f, -.30f), new Vector3(.012f, .45f, .026f), yawB, orange);
        AddBox(g.Paint, P(1.333f, 3.272f, .30f), new Vector3(.012f, .45f, .026f), yawB, orange);

        // Rim mounting neck + 36-segment torus rim + braided net strands and lower ring
        AddBox(g.Paint, P(1.415f, 3.05f, 0f), new Vector3(.17f, .07f, .11f), yawB, orange);
        AddTorus(g.Paint, P(1.73f, 3.05f, 0f), yawB, .228f, .014f, 36, 8, rimRed);
        AddTorus(g.Paint, P(1.73f, 2.65f, 0f), yawB, .145f, .006f, 24, 6, white);
        const int netN = 12;
        for (int i = 0; i < netN; i++)
        {
            float a0 = Mathf.Tau * i / netN;
            float aMid = a0 + Mathf.Tau / (netN * 2);
            float a1 = a0 + Mathf.Tau / netN;
            Vector3 topP = P(1.73f + .228f * Mathf.Cos(a0), 3.04f, .228f * Mathf.Sin(a0));
            Vector3 midP = P(1.73f + .185f * Mathf.Cos(aMid), 2.85f, .185f * Mathf.Sin(aMid));
            Vector3 botP = P(1.73f + .145f * Mathf.Cos(a1), 2.65f, .145f * Mathf.Sin(a1));
            AddRod(g.Paint, topP, midP, .0065f, white, 5);
            AddRod(g.Paint, midP, botP, .0065f, white, 5);
        }
    }

    private static void BuildFutsalGoal(BatchGroup g, Vector3 origin, float yaw, float width, float height, float depth)
    {
        Basis yawB = new Basis(Vector3.Up, yaw);
        Vector3 P(float lx, float ly, float lz) => origin + yawB * new Vector3(lx, ly, lz);
        Color white = new("#f1f2ec"), teamRed = new("#c94737"), darkSteel = new("#525c63");
        float hw = width * .5f;
        // Front goal frame (official round posts and crossbar, closed tubes)
        AddRod(g.Paint, P(0f, 0f, -hw), P(0f, height, -hw), .06f, white, 16);
        AddRod(g.Paint, P(0f, 0f, hw), P(0f, height, hw), .06f, white, 16);
        AddRod(g.Paint, P(0f, height, -hw), P(0f, height, hw), .06f, white, 16);
        // Ground anchors and rear frame in team red
        AddBox(g.Metal, P(0f, .025f, -hw), new Vector3(.3f, .05f, .26f), yawB, darkSteel);
        AddBox(g.Metal, P(0f, .025f, hw), new Vector3(.3f, .05f, .26f), yawB, darkSteel);
        AddRod(g.Paint, P(0f, .045f, -hw), P(-depth, .045f, -hw), .04f, teamRed, 10);
        AddRod(g.Paint, P(0f, .045f, hw), P(-depth, .045f, hw), .04f, teamRed, 10);
        AddRod(g.Paint, P(-depth, .045f, -hw), P(-depth, .045f, hw), .04f, teamRed, 10);
        AddRod(g.Paint, P(-depth, .05f, -hw), P(-depth, height - .06f, -hw), .035f, teamRed, 10);
        AddRod(g.Paint, P(-depth, .05f, hw), P(-depth, height - .06f, hw), .035f, teamRed, 10);
        AddRod(g.Paint, P(0f, height - .02f, -hw), P(-depth, height - .06f, -hw), .028f, white, 8);
        AddRod(g.Paint, P(0f, height - .02f, hw), P(-depth, height - .06f, hw), .028f, white, 8);
        AddRod(g.Paint, P(-depth, height - .06f, -hw), P(-depth, height - .06f, hw), .028f, white, 8);

        // Closed tube net cords (back panel, roof, side panels)
        Color netCol = new("#dde4df");
        for (float z = -hw + .25f; z <= hw - .24f; z += .48f)
            AddRod(g.Paint, P(-depth, .05f, z), P(-depth, height - .06f, z), .008f, netCol, 5);
        for (float yy = .22f; yy < height - .1f; yy += .34f)
            AddRod(g.Paint, P(-depth, yy, -hw), P(-depth, yy, hw), .008f, netCol, 5);
        for (float z = -hw + .25f; z <= hw - .24f; z += .48f)
            AddRod(g.Paint, P(0f, height, z), P(-depth, height - .06f, z), .007f, netCol, 5);
        foreach (float side in new[] { -hw, hw })
            for (float x = -.3f; x > -depth + .1f; x -= .3f)
                AddRod(g.Paint, P(x, .05f, side), P(x, height - .04f + x / depth * .04f, side), .007f, netCol, 5);
    }
}
