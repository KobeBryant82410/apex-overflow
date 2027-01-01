using Godot;
using System;
using System.Collections.Generic;

namespace ApexOverflowNative;

/// <summary>
/// 真实 DEM 高模山体（Godot 4 原生）。数据来自 Mapzen / AWS Open Data Terrain Tiles
/// 的 Matterhorn / Eiger / Dolomites / Mont Blanc 真实高程，经 tools/build_dem_mountains.py
/// 烘焙为 512×512 的 16-bit 高度图与 sRGB 反照率图（assets/nature/mountains）。
/// 运行期装配为 512×512 规则 XZ 网格：每座 263,169 顶点 / 524,288 三角面，
/// 以 MultiMesh 实例化到远景山环与无尽模式阿尔卑斯章节，替代旧程序化圆锥山。
/// </summary>
public static class DemMountainKit
{
    public const int GridX = 512;
    public const int GridZ = 512;
    public const int TextureSize = 512;
    public const int TrianglesPerVariant = GridX * GridZ * 2;
    public const string Root = "res://assets/nature/mountains";

    public static readonly string[] VariantIds = { "matterhorn", "eiger", "dolomites", "montblanc" };
    public static readonly string[] VariantLabels =
    {
        "Matterhorn / Monte Cervino", "Eiger / Bernese Oberland",
        "Dolomites / Tre Cime", "Mont Blanc / Graian Alps",
    };

    public sealed class Asset
    {
        public string Id = "";
        public string Label = "";
        public ArrayMesh Mesh = null!;
        public ArrayMesh FarMesh = null!;
        public int FarTriangles;
        public int Triangles;
        public int Vertices;
        public float PeakY;
    }

    private static readonly Dictionary<string, Asset?> Cache = new();
    private static StandardMaterial3D? _material;
    private static ImageTexture? _rockNormal;
    private static bool _normalProbed;
    private static readonly float[] SrgbToLinear = BuildSrgbTable();

    public static int LoadedCount { get; private set; }
    public static int LoadedTriangles { get; private set; }
    public static int LastPlacedCount { get; private set; }
    public static int LastPlacedTriangles { get; private set; }
    public static int LastPlacementCalls { get; private set; }

    private static float[] BuildSrgbTable()
    {
        var table = new float[256];
        for (int i = 0; i < 256; i++)
        {
            float c = i / 255f;
            table[i] = c <= 0.04045f ? c / 12.92f : Mathf.Pow((c + 0.055f) / 1.055f, 2.4f);
        }
        return table;
    }

    public static void ResetPlacementStats()
    {
        LastPlacedCount = 0;
        LastPlacedTriangles = 0;
        LastPlacementCalls = 0;
    }

    private static void AddPlacementStats(int instances, int triangles)
    {
        LastPlacedCount += instances;
        LastPlacedTriangles += instances * triangles;
        LastPlacementCalls++;
    }

    public static Asset? GetVariant(int index)
    {
        if (index < 0 || index >= VariantIds.Length) return null;
        return Load(VariantIds[index]);
    }

    public static Asset? Load(string id)
    {
        if (Cache.TryGetValue(id, out var cached)) return cached;
        Asset? asset = BuildAsset(id);
        Cache[id] = asset;
        RecomputeStats();
        return asset;
    }

    public static void Preload()
    {
        foreach (var id in VariantIds) Load(id);
    }

    private static void RecomputeStats()
    {
        int count = 0, tris = 0;
        foreach (var id in VariantIds)
        {
            if (Cache.TryGetValue(id, out var a) && a != null)
            {
                count++;
                tris += a.Triangles;
            }
        }
        LoadedCount = count;
        LoadedTriangles = tris;
    }

    private static Asset? BuildAsset(string id)
    {
        ulong t0 = Time.GetTicksMsec();
        string baseDir = $"{Root}/{id}";
        string heightPath = $"{baseDir}/height.png";
        string albedoPath = $"{baseDir}/albedo.png";
        if (!RuntimeAssets.Exists(heightPath) || !RuntimeAssets.Exists(albedoPath))
        {
            GD.PrintErr($"[DemMountainKit] 缺少 DEM 贴图: {baseDir}");
            return null;
        }
        byte[] heightBytes = RuntimeAssets.GetBytes(heightPath);
        byte[] albedoBytes = RuntimeAssets.GetBytes(albedoPath);
        if (heightBytes == null || albedoBytes == null || heightBytes.Length == 0 || albedoBytes.Length == 0)
        {
            GD.PrintErr($"[DemMountainKit] DEM 贴图读取失败: {baseDir}");
            return null;
        }
        var heightImage = new Image();
        if (heightImage.LoadPngFromBuffer(heightBytes) != Error.Ok)
        {
            GD.PrintErr($"[DemMountainKit] height.png 解码失败: {baseDir}");
            return null;
        }
        var albedoImage = new Image();
        if (albedoImage.LoadPngFromBuffer(albedoBytes) != Error.Ok)
        {
            GD.PrintErr($"[DemMountainKit] albedo.png 解码失败: {baseDir}");
            return null;
        }
        int size = TextureSize;
        if (heightImage.GetWidth() != size || heightImage.GetHeight() != size ||
            albedoImage.GetWidth() != size || albedoImage.GetHeight() != size)
        {
            GD.PrintErr($"[DemMountainKit] 贴图尺寸必须为 {size}×{size}: {baseDir}");
            return null;
        }
        heightImage.Convert(Image.Format.Rgba8);
        albedoImage.Convert(Image.Format.Rgba8);
        byte[] hd = heightImage.GetData();
        byte[] ad = albedoImage.GetData();

        int texels = size * size;
        float[] heights = new float[texels];
        for (int i = 0; i < texels; i++)
        {
            int o = i * 4;
            heights[i] = (hd[o] * 256f + hd[o + 1]) / 65535f;
        }

        // Carve secondary ridges into the elevation samples before deriving normals.
        // Keep the zero skirt and preserve the measured summit elevation.
        using var erosion = new FastNoiseLite
        {
            Seed = 7381 + Array.IndexOf(VariantIds, id) * 83,
            Frequency = .026f, FractalType = FastNoiseLite.FractalTypeEnum.Ridged,
            FractalOctaves = 5, FractalGain = .49f, FractalLacunarity = 2.16f,
            DomainWarpEnabled = true, DomainWarpAmplitude = 13f, DomainWarpFrequency = .012f
        };
        for (int z = 0; z < size; z++)
        for (int x = 0; x < size; x++)
        {
            int k = z * size + x;
            float h = heights[k];
            float mask = Mathf.SmoothStep(.012f, .19f, h) * (1f - Mathf.SmoothStep(.88f, 1f, h));
            float flutes = erosion.GetNoise2D(x, z * .68f + h * 17f);
            heights[k] = Mathf.Clamp(h + mask * (.076f * flutes - .012f), 0f, 1f);
        }

        int vx = GridX + 1;
        int vz = GridZ + 1;
        int vertexCount = vx * vz;
        var vertices = new Vector3[vertexCount];
        var normals = new Vector3[vertexCount];
        var colors = new Color[vertexCount];
        var uvs = new Vector2[vertexCount];
        float maxHeight = 0f;

        float BilinearHeight(float px, float py)
        {
            px = Mathf.Clamp(px, 0f, size - 1.001f);
            py = Mathf.Clamp(py, 0f, size - 1.001f);
            int x0 = (int)px, y0 = (int)py;
            float fx = px - x0, fy = py - y0;
            int x1 = Mathf.Min(size - 1, x0 + 1);
            int y1 = Mathf.Min(size - 1, y0 + 1);
            float a = heights[y0 * size + x0];
            float b = heights[y0 * size + x1];
            float c = heights[y1 * size + x0];
            float d = heights[y1 * size + x1];
            return Mathf.Lerp(Mathf.Lerp(a, b, fx), Mathf.Lerp(c, d, fx), fy);
        }

        for (int j = 0; j < vz; j++)
        {
            float z = -1f + 2f * j / GridZ;
            float py = j * (size - 1f) / GridZ;
            for (int i = 0; i < vx; i++)
            {
                float x = -1f + 2f * i / GridX;
                float px = i * (size - 1f) / GridX;
                int v = j * vx + i;
                float h = BilinearHeight(px, py);
                maxHeight = Mathf.Max(maxHeight, h);
                vertices[v] = new Vector3(x, h, z);

                float hL = BilinearHeight(Mathf.Max(0f, px - 1f), py);
                float hR = BilinearHeight(Mathf.Min(size - 1f, px + 1f), py);
                float hU = BilinearHeight(px, Mathf.Max(0f, py - 1f));
                float hD = BilinearHeight(px, Mathf.Min(size - 1f, py + 1f));
                // Height is stored in 0..1 and x/z span -1..1. Sampling one
                // texel apart therefore needs (size-1)/4 scaling to recover
                // dh/dx, then ~1.35x for the placed mountain aspect ratio.
                // The old divide-by-pixel step flattened every normal toward
                // +Y, which made the 524k-triangle DEMs look like flat cutouts.
                const float slopeScale = 160f;
                float fx = (hR - hL) * slopeScale;
                float fz = (hD - hU) * slopeScale;
                normals[v] = new Vector3(-fx, 1f, -fz).Normalized();
                uvs[v] = new Vector2(x * 0.5f + 0.5f, z * 0.5f + 0.5f);

                int ix = Mathf.Min(size - 1, (int)Mathf.Round(px));
                int iy = Mathf.Min(size - 1, (int)Mathf.Round(py));
                int ao = (iy * size + ix) * 4;
                colors[v] = new Color(
                    SrgbToLinear[ad[ao]],
                    SrgbToLinear[ad[ao + 1]],
                    SrgbToLinear[ad[ao + 2]],
                    1f);
            }
        }

        var indices = new int[GridX * GridZ * 6];
        int ptr = 0;
        for (int j = 0; j < GridZ; j++)
        {
            for (int i = 0; i < GridX; i++)
            {
                int a = j * vx + i;
                int b = a + vx;
                int c = a + 1;
                int d = c + vx;
                indices[ptr++] = a; indices[ptr++] = c; indices[ptr++] = b;
                indices[ptr++] = b; indices[ptr++] = c; indices[ptr++] = d;
            }
        }

        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = vertices;
        arrays[(int)Mesh.ArrayType.Normal] = normals;
        arrays[(int)Mesh.ArrayType.Color] = colors;
        arrays[(int)Mesh.ArrayType.TexUV] = uvs;
        arrays[(int)Mesh.ArrayType.Index] = indices;
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        mesh.ResourceName = $"DemMountain_{id}";

        const int farGrid = 128;
        int farStride = GridX / farGrid;
        int farVx = farGrid + 1;
        var farVerts = new Vector3[farVx * farVx];
        var farNormals = new Vector3[farVx * farVx];
        var farColors = new Color[farVx * farVx];
        var farUvs = new Vector2[farVx * farVx];
        for (int j = 0; j <= farGrid; j++)
        for (int i = 0; i <= farGrid; i++)
        {
            int srcIdx = j * farStride * vx + i * farStride;
            int dstIdx = j * farVx + i;
            farVerts[dstIdx] = vertices[srcIdx];
            farNormals[dstIdx] = normals[srcIdx];
            farColors[dstIdx] = colors[srcIdx];
            farUvs[dstIdx] = uvs[srcIdx];
        }
        var farIndices = new int[farGrid * farGrid * 6];
        int farPtr = 0;
        for (int j = 0; j < farGrid; j++)
        for (int i = 0; i < farGrid; i++)
        {
            int a = j * farVx + i;
            int b = a + farVx;
            int c = a + 1;
            int d = c + farVx;
            farIndices[farPtr++] = a; farIndices[farPtr++] = c; farIndices[farPtr++] = b;
            farIndices[farPtr++] = b; farIndices[farPtr++] = c; farIndices[farPtr++] = d;
        }
        var farArrays = new Godot.Collections.Array();
        farArrays.Resize((int)Mesh.ArrayType.Max);
        farArrays[(int)Mesh.ArrayType.Vertex] = farVerts;
        farArrays[(int)Mesh.ArrayType.Normal] = farNormals;
        farArrays[(int)Mesh.ArrayType.Color] = farColors;
        farArrays[(int)Mesh.ArrayType.TexUV] = farUvs;
        farArrays[(int)Mesh.ArrayType.Index] = farIndices;
        var farMesh = new ArrayMesh { ResourceName = $"DemMountainFar_{id}" };
        farMesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, farArrays);

        int tris = indices.Length / 3;
        var asset = new Asset
        {
            Id = id,
            Label = Array.IndexOf(VariantIds, id) is int idx && idx >= 0 ? VariantLabels[idx] : id,
            Mesh = mesh,
            FarMesh = farMesh,
            FarTriangles = farIndices.Length / 3,
            Triangles = tris,
            Vertices = vertexCount,
            PeakY = maxHeight,
        };
        GD.Print($"[DemMountainKit] 载入 {id}: {vertexCount:N0} 顶点 / {tris:N0} 面 / peakY={maxHeight:0.000} / {Time.GetTicksMsec() - t0}ms");
        return asset;
    }

    private static ImageTexture? LoadRockNormal()
    {
        if (_normalProbed) return _rockNormal;
        _normalProbed = true;
        const string path = "res://assets/nature/rocks/rock_face_02/textures/rock_face_02_nor_gl_2k.jpg";
        try
        {
            if (!RuntimeAssets.Exists(path)) return null;
            byte[] bytes = RuntimeAssets.GetBytes(path);
            if (bytes == null || bytes.Length == 0) return null;
            var img = new Image();
            if (img.LoadJpgFromBuffer(bytes) != Error.Ok) return null;
            _rockNormal = ImageTexture.CreateFromImage(img);
            return _rockNormal;
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[DemMountainKit] 岩石法线贴图加载失败: {ex.Message}");
            return null;
        }
    }

    public static StandardMaterial3D GetMaterial()
    {
        if (_material != null) return _material;
        _material = new StandardMaterial3D
        {
            ResourceName = "DemMountainSnowRock",
            AlbedoColor = Colors.White,
            VertexColorUseAsAlbedo = true,
            Roughness = 0.9f,
            Metallic = 0f,
            MetallicSpecular = 0.32f,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic,
        };
        var normal = LoadRockNormal();
        if (normal != null)
        {
            _material.NormalEnabled = true;
            _material.NormalTexture = normal;
            _material.NormalScale = 1.15f;
            _material.Uv1Scale = new Vector3(4f, 4f, 1f);
        }
        return _material;
    }

    private static void SpawnBatches(Node3D parent, string namePrefix, List<Transform3D>[] buckets,
        bool castShadow = false, Color? tint = null, ThemeStyle? style = null)
    {
        ShaderMaterial material;
        if (style != null)
        {
            material = SurfaceMaterials.CreateMountainMaterial(style);
        }
        else
        {
            Color mountainTint = tint ?? new Color("#7a8796");
            material = SurfaceMaterials.CreateMountainMaterial(
                mountainTint, 0.82f, new Color("#6d7680"), new Color("#eef4f8"), "Alpine");
        }
        for (int v = 0; v < VariantIds.Length; v++)
        {
            var list = buckets[v];
            if (list.Count == 0) continue;
            var asset = GetVariant(v);
            if (asset == null) continue;
            // Distant peaks share geometry but span opposite sides of a route.
            // Give each a culling box so looking ahead does not submit the whole ring.
            for (int k = 0; k < list.Count; k++)
            {
                Transform3D placement = list[k];
                var localPlacement = new Transform3D(placement.Basis, Vector3.Zero);
                var mm = new MultiMesh
                {
                    TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                    Mesh = asset.FarMesh, InstanceCount = 1
                };
                mm.SetInstanceTransform(0, localPlacement);
                parent.AddChild(new MultiMeshInstance3D
                {
                    Name = $"{namePrefix}_{asset.Id}_{k}", Position = placement.Origin,
                    Multimesh = mm, MaterialOverride = material,
                    VisibilityRangeEnd = 5000f, VisibilityRangeEndMargin = 300f,
                    VisibilityRangeFadeMode = GeometryInstance3D.VisibilityRangeFadeModeEnum.Disabled,
                    CastShadow = castShadow ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off
                });
            }
            AddPlacementStats(list.Count, asset.FarTriangles);
        }
    }

    /// <summary>
    /// 在给定中心/半径范围的外圈布置真实 DEM 山体。full ring 用于阿尔卑斯主图；
    /// 弧形扇区用于无尽模式对应章节。
    /// </summary>
    public static int PlaceRing(
        Node3D parent, string namePrefix, Vector3 center, float extent, System.Random rng,
        Func<Vector3, float> minRouteDistance, int count, float baseY,
        float minHeight = 470f, float maxHeight = 1020f,
        float startAngle = 0f, float arcSpan = MathF.PI * 2f,
        float radiusStart = 1.08f, float radiusEnd = 1.58f, int variantOffset = 0,
        Color? tint = null, ThemeStyle? style = null)
    {
        Preload();
        if (LoadedCount == 0) return 0;
        var buckets = new List<Transform3D>[VariantIds.Length];
        for (int i = 0; i < buckets.Length; i++) buckets[i] = new List<Transform3D>();
        float full = MathF.PI * 2f;
        for (int i = 0; i < count; i++)
        {
            float rd = (float)rng.NextDouble();
            float r2 = (float)rng.NextDouble();
            float h = Mathf.Lerp(minHeight, maxHeight, Mathf.Pow(rd, 0.82f));
            // Wider shoulders reveal the erosion channels instead of vertical spikes.
            float halfW = h * Mathf.Lerp(1.85f, 2.56f, r2);
            float halfZ = halfW * Mathf.Lerp(0.78f, 1.02f, (float)rng.NextDouble());
            float jitter = ((float)rng.NextDouble() - 0.5f) * (full / Mathf.Max(1, count)) * 0.55f;
            float ang = startAngle + arcSpan * (i + 0.5f + jitter / full * count * 0.5f) / count;
            if (arcSpan >= full - 0.01f) ang = startAngle + full * (i + (float)rng.NextDouble() * 0.62f) / count;
            float radiusScale = arcSpan >= full - 0.01f
                ? Mathf.Lerp(radiusStart, radiusEnd, rd)
                : Mathf.Lerp(radiusStart, radiusStart + 0.34f, rd);
            float radius = extent * radiusScale + halfW * 0.18f;
            var pos = new Vector3(center.X + Mathf.Cos(ang) * radius, 0f, center.Z + Mathf.Sin(ang) * radius);
            if (minRouteDistance != null)
            {
                // Use the full footprint bounding circle, not just the longest
                // half-axis: rotated mountain corners can otherwise reach the
                // carriageway even when the centre passes the old 1.16× test.
                float need = Mathf.Sqrt(halfW * halfW + halfZ * halfZ) + 115f;
                int guard = 0;
                while (minRouteDistance(pos) < need && guard++ < 72)
                {
                    radius += 38f;
                    pos = new Vector3(center.X + Mathf.Cos(ang) * radius, 0f, center.Z + Mathf.Sin(ang) * radius);
                }
                if (minRouteDistance(pos) < need) continue;
            }
            float yaw = (float)rng.NextDouble() * full;
            var basis = new Basis(Vector3.Up, yaw) * Basis.FromScale(new Vector3(halfW, h, halfZ));
            int variant = ((i + variantOffset) % VariantIds.Length + VariantIds.Length) % VariantIds.Length;
            buckets[variant].Add(new Transform3D(basis, new Vector3(pos.X, baseY, pos.Z)));
        }
        SpawnBatches(parent, namePrefix, buckets, false, tint, style);
        return count;
    }
}
