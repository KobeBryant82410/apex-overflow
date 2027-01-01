using Godot;
using System;
using System.Collections.Generic;
using System.IO;

namespace ApexOverflowNative;

/// <summary>
/// 共享原創貼圖與高模幾何小工具（供 HongKongGroundFloor / HongKongCurbsideProps 使用）。
/// 貼圖從正式外部目錄用 Image.LoadFromFile 加載並 GenerateMipmaps；FaceQuad 保證文字正向不鏡像。
/// </summary>
internal static class StreetArt
{
    internal const string TextureRoot = "res://assets/models/hongkong/routes/streetscape/";
    internal static readonly Vector3 BasePos = new(0f, 4.80f, 0f);

    private static readonly Dictionary<string, ImageTexture> TexCache = new();
    private static readonly Dictionary<string, Material> MatCache = new();

    internal static ImageTexture? LoadTex(string file)
    {
        if (TexCache.TryGetValue(file, out var cached) && GodotObject.IsInstanceValid(cached)) return cached;
        string path = RuntimeAssets.Resolve(TextureRoot + file);
        if (!File.Exists(path))
        {
            GD.PushError($"[StreetArt] missing texture {path}");
            return null;
        }
        using var img = Image.LoadFromFile(path);
        if (img == null || img.IsEmpty())
        {
            GD.PushError($"[StreetArt] failed to load {path}");
            return null;
        }
        img.GenerateMipmaps();
        var tex = ImageTexture.CreateFromImage(img);
        TexCache[file] = tex;
        return tex;
    }

    internal static Material TexturedMaterial(string cacheKey, string file, float nightEmission, bool transparent = false, float alpha = 1f, float roughness = 0.45f, float metallic = 0.04f)
    {
        string key = cacheKey + (transparent ? "_tr" : "_op") + nightEmission.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
        if (MatCache.TryGetValue(key, out var m) && GodotObject.IsInstanceValid(m)) return m;
        var tex = LoadTex(file);
        var mat = new StandardMaterial3D
        {
            AlbedoColor = transparent ? new Color(1f, 1f, 1f, alpha) : Colors.White,
            AlbedoTexture = tex,
            Roughness = roughness,
            Metallic = metallic,
            MetallicSpecular = 0.5f,
            TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        };
        if (transparent)
        {
            mat.Transparency = BaseMaterial3D.TransparencyEnum.Alpha;
            mat.DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.OpaqueOnly;
        }
        if (nightEmission > 0.001f && tex != null)
        {
            mat.EmissionEnabled = true;
            mat.EmissionOperator = BaseMaterial3D.EmissionOperatorEnum.Multiply;
            mat.Emission = Colors.White;
            mat.EmissionTexture = tex;
            mat.EmissionEnergyMultiplier = nightEmission;
        }
        MatCache[key] = mat;
        return mat;
    }

    internal static Material GlassMaterial(bool night)
    {
        string key = night ? "glass_night" : "glass_day";
        if (MatCache.TryGetValue(key, out var m) && GodotObject.IsInstanceValid(m)) return m;
        var mat = new StandardMaterial3D
        {
            AlbedoColor = night ? new Color(0.62f, 0.80f, 0.88f, 0.11f) : new Color(0.56f, 0.74f, 0.79f, 0.10f),
            Roughness = 0.07f,
            Metallic = 0.03f,
            MetallicSpecular = 0.38f,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.OpaqueOnly,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        };
        MatCache[key] = mat;
        return mat;
    }

    internal static Material InteriorMaterial(string file, float glow)
    {
        string key = $"interior_{file}_{glow:0.00}";
        if (MatCache.TryGetValue(key, out var m) && GodotObject.IsInstanceValid(m)) return m;
        var tex = LoadTex(file);
        var mat = new ShaderMaterial { Shader = new Shader { Code = """
            shader_type spatial;
            render_mode cull_disabled;
            uniform sampler2D tex : source_color, filter_linear_mipmap_anisotropic, repeat_disable;
            uniform float glow = 0.1;
            void fragment(){
                vec3 c = texture(tex, UV).rgb;
                ALBEDO = c;
                EMISSION = c * glow;
                ROUGHNESS = 0.78;
                SPECULAR = 0.25;
            }
            """ } };
        if (tex != null) mat.SetShaderParameter("tex", tex);
        mat.SetShaderParameter("glow", glow);
        MatCache[key] = mat;
        return mat;
    }

    internal static Material PavingMaterial()
    {
        if (MatCache.TryGetValue("paving_shader", out var m) && GodotObject.IsInstanceValid(m)) return m;
        var mat = new ShaderMaterial { Shader = new Shader { Code = """
            shader_type spatial;
            render_mode cull_disabled;
            varying vec3 wp;
            varying vec3 col;
            void vertex(){ wp = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz; col = COLOR.rgb; }
            void fragment(){
                vec2 p = wp.xz;
                vec2 grid = p / vec2(0.60, 0.30);
                grid.x += mod(floor(grid.y), 2.0) * 0.5;
                vec2 edge = abs(fract(grid) - 0.5);
                vec2 joint = smoothstep(vec2(0.465), vec2(0.5), edge);
                float grain = fract(sin(dot(floor(grid), vec2(7.31, 19.532))) * 348.12);
                float fade = 1.0 - smoothstep(10.0, 65.0, length(VERTEX));
                vec2 band = abs(fract(p / 3.6) - 0.5);
                float border = smoothstep(0.465, 0.485, max(band.x, band.y)) * (1.0 - smoothstep(25.0, 90.0, length(VERTEX)));
                float joint_m = max(joint.x, joint.y) * fade;
                vec3 base = pow(col, vec3(2.2)) * (0.94 + 0.12 * grain * fade);
                base *= 1.0 - 0.28 * joint_m - 0.12 * border;
                ALBEDO = base;
                ROUGHNESS = 0.84;
                SPECULAR = 0.32;
            }
            """ } };
        MatCache["paving_shader"] = mat;
        return mat;
    }

    internal static (Vector2 uv0, Vector2 uv1) SlotUv(int x, int y, int w, int h, int texW, int texH)
    {
        float pad = 2.5f;
        return (new Vector2((x + pad) / texW, (y + pad) / texH),
                new Vector2((x + w - pad) / texW, (y + h - pad) / texH));
    }

    /// <summary>Quad with exact UVs and upright non-mirrored text viewed from outside along normal.</summary>
    internal static void FaceQuad(MeshBatch b, Vector3 center, Vector3 normal, float w, float h, int x, int y, int rw, int rh, int texW, int texH)
    {
        normal = new Vector3(normal.X, 0f, normal.Z).Normalized();
        Vector3 r = Vector3.Up.Cross(normal).Normalized();
        Vector3 tl = center - r * (w * 0.5f) + Vector3.Up * (h * 0.5f);
        Vector3 tr = center + r * (w * 0.5f) + Vector3.Up * (h * 0.5f);
        Vector3 br = center + r * (w * 0.5f) - Vector3.Up * (h * 0.5f);
        Vector3 bl = center - r * (w * 0.5f) - Vector3.Up * (h * 0.5f);
        var (u0, u1) = SlotUv(x, y, rw, rh, texW, texH);
        b.QuadUV(tl, tr, br, bl,
            new Vector2(u0.X, u0.Y), new Vector2(u1.X, u0.Y), new Vector2(u1.X, u1.Y), new Vector2(u0.X, u1.Y),
            Colors.White, normal);
    }

    internal static void FaceQuadBoth(MeshBatch b, Vector3 center, Vector3 normal, float w, float h, int x, int y, int rw, int rh, int texW, int texH, float halfThick = 0.03f)
    {
        Vector3 n = new Vector3(normal.X, 0f, normal.Z).Normalized();
        FaceQuad(b, center + n * (halfThick + 0.006f), n, w, h, x, y, rw, rh, texW, texH);
        FaceQuad(b, center - n * (halfThick + 0.006f), -n, w, h, x, y, rw, rh, texW, texH);
    }

    /// <summary>Closed cylinder prism between arbitrary 3D points (both end caps included).</summary>
    internal static void Rod(MeshBatch b, Vector3 a, Vector3 z, float radius, int sides, Color color)
    {
        Vector3 axis = z - a;
        float len = axis.Length();
        if (len < 1e-4f) return;
        axis /= len;
        Vector3 help = Mathf.Abs(axis.Y) < 0.92f ? Vector3.Up : Vector3.Right;
        Vector3 u = axis.Cross(help).Normalized();
        Vector3 v = axis.Cross(u).Normalized();
        var ringA = new Vector3[sides];
        var ringB = new Vector3[sides];
        for (int i = 0; i < sides; i++)
        {
            float t = Mathf.Tau * i / sides;
            Vector3 off = (u * Mathf.Cos(t) + v * Mathf.Sin(t)) * radius;
            ringA[i] = a + off;
            ringB[i] = z + off;
        }
        for (int i = 0; i < sides; i++)
        {
            int j = (i + 1) % sides;
            Vector3 outN = (u * Mathf.Cos(Mathf.Tau * (i + 0.5f) / sides) + v * Mathf.Sin(Mathf.Tau * (i + 0.5f) / sides));
            b.Quad(ringA[i], ringA[j], ringB[j], ringB[i], color, outN);
            b.Tri(a, ringA[i], ringA[j], color.Darkened(0.08f), -axis);
            b.Tri(z, ringB[j], ringB[i], color.Lightened(0.05f), axis);
        }
    }

    /// <summary>Closed rounded foliage/ornament ellipsoid with flat-shaded facets.</summary>
    internal static void Ellipsoid(MeshBatch b, Vector3 center, Vector3 radii, Color color, int rings = 7, int segs = 12)
    {
        Vector3 P(int r, int s)
        {
            float th = Mathf.Pi * r / rings;
            float ph = Mathf.Tau * s / segs;
            return center + new Vector3(Mathf.Sin(th) * Mathf.Cos(ph) * radii.X, Mathf.Cos(th) * radii.Y, Mathf.Sin(th) * Mathf.Sin(ph) * radii.Z);
        }
        for (int r = 0; r < rings; r++)
        {
            for (int s = 0; s < segs; s++)
            {
                int s1 = (s + 1) % segs;
                Color tint = color.Lightened(0.04f * ((r * 3 + s * 7) % 3 - 1));
                if (r == 0)
                    b.Tri(P(0, s), P(1, s1), P(1, s), tint, Vector3.Up);
                else if (r == rings - 1)
                    b.Tri(P(r, s), P(r, s1), P(r + 1, s), tint, Vector3.Down);
                else
                    b.Quad(P(r, s), P(r, s1), P(r + 1, s1), P(r + 1, s), tint);
            }
        }
    }

    internal static void ConfigureFurniture(Node node, float visibilityEnd, bool castShadow)
    {
        if (node is GeometryInstance3D gi)
        {
            gi.VisibilityRangeEnd = visibilityEnd;
            gi.VisibilityRangeEndMargin = 0f;
            gi.VisibilityRangeFadeMode = GeometryInstance3D.VisibilityRangeFadeModeEnum.Disabled;
            gi.CastShadow = castShadow ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off;
        }
        foreach (Node child in node.GetChildren()) ConfigureFurniture(child, visibilityEnd, castShadow);
    }

    /// <summary>Standard local placement frame: r = Up x n, yaw matches MeshBatch.Box local axes (X=r, Z=n).</summary>
    internal static (Vector3 R, float Yaw) Frame(Vector3 n, out Vector3 N)
    {
        N = new Vector3(n.X, 0f, n.Z).Normalized();
        Vector3 r = Vector3.Up.Cross(N).Normalized();
        float yaw = Mathf.Atan2(N.X, N.Z);
        return (r, yaw);
    }
}
