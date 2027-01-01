using Godot;
using System;
using System.Collections.Generic;
using System.IO;

namespace ApexOverflowNative;

internal static class GenevaGrass
{
    private const string Path = "res://assets/models/geneva/grass.bin";
    private const int CoverageSize = 4096;

    private static Shader? _grassShader;

    public static ShaderMaterial? Build(RaceWorld world, out ImageTexture? coverage, out Vector4 coverageBounds,
        string path = Path, Func<Vector3, Vector3>? mapRoot = null, Func<Vector3, bool>? acceptWorldRoot = null,
        IReadOnlyList<Vector3[]>? overrideTiles = null, Node? parent = null, string? meshCityId = null)
    {
        coverage = null;
        coverageBounds = new Vector4(0f, 0f, 1f, 1f);
        _grassShader ??= new Shader { Code = GrassShader };
        var material = new ShaderMaterial { Shader = _grassShader };
        (float fadeStart, float fadeEnd, float visibility) = RenderQuality.IsShowcase
            ? (36f, 72f, 92f)
            : RenderQuality.IsMultiplayerLite ? (24f, 44f, 64f) : (30f, 58f, 78f);
        material.SetShaderParameter("fade_start", fadeStart);
        material.SetShaderParameter("fade_end", fadeEnd);
        var mesh = CreateTuft(meshCityId != null ? meshCityId == "zurich" : world.Def.Id == "zurich");
        var random = new Random(1201);
        // The regular course's verges are already cut out in build_geneva_grass.py.
        var clearance = world.Def.CityRouteNumber > 0 ? new RoutePolylineClearance(world.Route) : null;
        float setback = world.Route.HalfWidth + GenevaCircuit.Shoulder + 1.75f;
        var roots = new List<Vector3[]>();
        if (overrideTiles != null)
        {
            foreach (Vector3[] arr in overrideTiles) roots.Add(arr);
        }
        else
        {
            if (!RuntimeAssets.Exists(path)) return null;
            using var input = new BinaryReader(new MemoryStream(RuntimeAssets.GetBytes(path)));
            if (input.ReadUInt32() != 0x31475647) throw new InvalidDataException("Expected GVG1 grass roots");
            int tileCount = input.ReadInt32();
            for (int tile = 0; tile < tileCount; tile++)
            {
                int count = input.ReadInt32();
                if (count <= 0 || count > 4096) throw new InvalidDataException("Invalid Geneva grass tile");
                var tileRoots = new Vector3[count];
                for (int row = 0; row < count; row++)
                {
                    Vector3 r = new Vector3(input.ReadSingle(), input.ReadSingle(), input.ReadSingle());
                    tileRoots[row] = mapRoot != null ? mapRoot(r) : r;
                }
                roots.Add(tileRoots);
            }
        }
        int tiles = roots.Count;
        float minX = float.MaxValue, minZ = float.MaxValue;
        float maxX = float.MinValue, maxZ = float.MinValue;
        foreach (Vector3[] arr in roots)
            foreach (Vector3 r in arr)
            {
                minX = Math.Min(minX, r.X); minZ = Math.Min(minZ, r.Z);
                maxX = Math.Max(maxX, r.X); maxZ = Math.Max(maxZ, r.Z);
            }
        if (roots.Count == 0 || maxX <= minX || maxZ <= minZ)
        {
            GD.Print($"[GenevaGrass] no roots kept for {path}");
            return material;
        }

        const float padding = 2f;
        minX -= padding;
        minZ -= padding;
        maxX += padding;
        maxZ += padding;
        float spanX = maxX - minX, spanZ = maxZ - minZ;
        coverageBounds = new Vector4(minX, minZ, 1f / spanX, 1f / spanZ);
        var pixels = new byte[CoverageSize * CoverageSize];
        float scaleX = (CoverageSize - 1) / spanX;
        float scaleZ = (CoverageSize - 1) / spanZ;
        foreach (Vector3[] tileRoots in roots)
        foreach (Vector3 root in tileRoots)
        {
            int x = Mathf.Clamp(Mathf.RoundToInt((root.X - minX) * scaleX), 1, CoverageSize - 2);
            int z = Mathf.Clamp(Mathf.RoundToInt((root.Z - minZ) * scaleZ), 1, CoverageSize - 2);
            SplatCoverage(pixels, x, z, 255);
            SplatCoverage(pixels, x - 1, z, 175);
            SplatCoverage(pixels, x + 1, z, 175);
            SplatCoverage(pixels, x, z - 1, 175);
            SplatCoverage(pixels, x, z + 1, 175);
            SplatCoverage(pixels, x - 1, z - 1, 72);
            SplatCoverage(pixels, x + 1, z - 1, 72);
            SplatCoverage(pixels, x - 1, z + 1, 72);
            SplatCoverage(pixels, x + 1, z + 1, 72);
        }
        using (var image = Image.CreateFromData(CoverageSize, CoverageSize, false, Image.Format.R8, pixels))
        {
            image.GenerateMipmaps();
            coverage = ImageTexture.CreateFromImage(image);
        }

        int total = 0;
        for (int tile = 0; tile < tiles; tile++)
        {
            Vector3[] tileRoots = roots[tile];
            int count = tileRoots.Length;
            // A single bulk upload per 24 m tile. Godot stores each 3D transform as three rows.
            var buffer = new float[count * 12];
            int kept = 0;
            bool checkRoots = false;
            for (int row = 0; row < count; row++)
            {
                Vector3 root = tileRoots[row];
                float angle = random.NextSingle() * Mathf.Tau;
                float scale = 0.74f + 0.52f * random.NextSingle();
                if (acceptWorldRoot != null && !acceptWorldRoot(root)) continue;
                if (clearance != null)
                {
                    if (row == 0)
                    {
                        float cx = Mathf.Floor(root.X / 24f) * 24f + 12f;
                        float cz = Mathf.Floor(root.Z / 24f) * 24f + 12f;
                        checkRoots = clearance.MayIntersectObbXZ(cx, cz, Vector2.Right, Vector2.Down, 12f, 12f, setback);
                    }
                    if (checkRoots && clearance.Distance(root) < setback) continue;
                }
                int i = kept++ * 12;
                float sine = Mathf.Sin(angle), cosine = Mathf.Cos(angle);
                buffer[i] = cosine;
                buffer[i + 2] = sine;
                buffer[i + 3] = root.X;
                buffer[i + 5] = scale;
                buffer[i + 7] = root.Y;
                buffer[i + 8] = -sine;
                buffer[i + 10] = cosine;
                buffer[i + 11] = root.Z;
            }
            if (kept == 0) continue;
            if (kept != count) Array.Resize(ref buffer, kept * 12);
            var batch = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                Mesh = mesh,
                InstanceCount = kept,
                Buffer = buffer,
            };
            (parent ?? world).AddChild(new MultiMeshInstance3D
            {
                Name = $"GenevaGrass_{tile}",
                Multimesh = batch,
                MaterialOverride = material,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                // The shader recedes into the procedural ground before the tile is culled.
                VisibilityRangeEnd = visibility,
                ExtraCullMargin = 0.1f,
            });
            total += kept;
        }
        GD.Print($"[{world.Def.Layout}Grass] tiles={tiles} clumps={total} trianglesPerClump={mesh.SurfaceGetArrayIndexLen(0) / 3}");
        return material;
    }

    private static void SplatCoverage(byte[] pixels, int x, int z, byte value)
    {
        int index = z * CoverageSize + x;
        if (pixels[index] < value) pixels[index] = value;
    }

    private static ArrayMesh CreateTuft(bool zurich)
    {
        var random = new Random(1216);
        var surface = new SurfaceTool();
        surface.Begin(Mesh.PrimitiveType.Triangles);
        // Tapered, curved ribbons. Rotate the clump per instance to break up repeating silhouettes.
        int[] indices = [0, 2, 1, 1, 2, 3, 2, 4, 3, 3, 4, 5, 4, 6, 5];
        int blades = zurich ? 56 : RenderQuality.IsShowcase ? 44 : RenderQuality.IsMultiplayerLite ? 28 : 36;
        for (int blade = 0; blade < blades; blade++)
        {
            float theta = blade * 2.399963f;
            float radius = 0.436f * Mathf.Sqrt((blade + 0.5f) / blades);
            Vector3 root = new Vector3(Mathf.Cos(theta), 0, Mathf.Sin(theta)) * radius;
            float angle = random.NextSingle() * Mathf.Tau;
            Vector3 direction = new(Mathf.Cos(angle), 0, Mathf.Sin(angle));
            Vector3 across = Vector3.Up.Cross(direction);
            float height = 0.155f + 0.135f * random.NextSingle();
            float bend = 0.04f + 0.078f * random.NextSingle();
            float width = 0.012f + 0.011f * random.NextSingle();
            float tint = random.NextSingle();
            for (int level = 0; level <= 3; level++)
            {
                float t = level / 3f;
                float y = Mathf.Lerp(-0.077f, height, t);
                Vector3 spine = root + direction * (bend * t * t) + Vector3.Up * y;
                surface.SetUV(new Vector2(tint, t));
                surface.SetNormal((Vector3.Up + direction * (0.76f - t * 0.54f)).Normalized());
                Vector3 edge = across * (width * (1f - t * t));
                surface.AddVertex(spine - edge);
                if (level < 3) surface.AddVertex(spine + edge);
            }
            foreach (int index in indices) surface.AddIndex(7 * blade + index);
        }
        return surface.Commit();
    }

    private const string GrassShader = """
        shader_type spatial;
        render_mode cull_disabled, world_vertex_coords, diffuse_lambert_wrap;
        uniform float rain = 0.0;
        uniform float fade_start = 36.0;
        uniform float fade_end = 72.0;
        varying vec3 blade_color;

        void vertex() {
            vec3 root = MODEL_MATRIX[3].xyz;
            float fade = smoothstep(fade_start, fade_end, distance(root, CAMERA_POSITION_WORLD));
            float patch_tone = 0.5 + 0.25 * sin(dot(root.xz, vec2(0.65, 0.36)))
                                   + 0.25 * sin(dot(root.xz, vec2(-0.16, 0.49)));
            float wave = sin(dot(VERTEX.xz, vec2(1.4, 0.57)) - TIME * 2.6);
            float gust = sin(dot(VERTEX.xz, vec2(-0.62, 0.89)) + TIME * 3.8);
            float flex = UV.y * UV.y * (0.018 + rain * 0.023);
            VERTEX.xz += vec2(wave + 0.34, gust * 0.45) * flex;
            VERTEX = mix(VERTEX, root - vec3(0.0, 0.085, 0.0), fade);
            vec3 tip = mix(vec3(0.056, 0.162, 0.032), vec3(0.215, 0.275, 0.052), patch_tone);
            tip = mix(tip, vec3(0.38, 0.313, 0.117), smoothstep(0.89, 1.0, UV.x) * 0.68);
            blade_color = mix(vec3(0.014, 0.031, 0.009), tip, UV.y * UV.y) * (0.8 + UV.x * 0.34);
        }

        void fragment() {
            if (!FRONT_FACING) NORMAL = -NORMAL;
            ALBEDO = blade_color * (1.0 - rain * 0.22);
            BACKLIGHT = blade_color * 0.32;
            ROUGHNESS = 0.84 - rain * 0.36;
            SPECULAR = 0.15 + rain * 0.16;
        }
        """;
}
