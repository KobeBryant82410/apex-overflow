using Godot;
using System;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace ApexOverflowNative;

/// <summary>
/// Blender 烘焙共享外墙 PBR 材质库。所有材质装进 3 张 Texture2DArray
/// (albedo / normal / ORM)，所以不论 8 种材质如何混用，每个着色器都只绑定
/// 3 个 sampler2DArray，不增加 Draw Call，也不会因材质数量撑爆纹理槽。
/// </summary>
internal static class ExteriorWallMaterial
{
    internal const int Plaster = 0;
    internal const int Stucco = 1;
    internal const int Limestone = 2;
    internal const int Rusticated = 3;
    internal const int Brick = 4;
    internal const int Concrete = 5;
    internal const int BoardConcrete = 6;
    internal const int Rubble = 7;

    private const int LayerCount = 8;
    private const string Root = "res://assets/materials/exterior_wall/";
    private static readonly string[] Keys =
        { "plaster", "stucco", "limestone", "rusticated", "brick", "concrete", "board_concrete", "rubble" };
    private static readonly float[] DefaultTileSizes = { 3.2f, 2.8f, 2.4f, 3.2f, 2.4f, 3.6f, 3.6f, 2.8f };
    private static readonly Vector3[] DefaultMeans =
    {
        new(0.66f, 0.63f, 0.57f), new(0.70f, 0.68f, 0.64f), new(0.59f, 0.52f, 0.41f),
        new(0.49f, 0.45f, 0.37f), new(0.315f, 0.137f, 0.085f), new(0.40f, 0.39f, 0.37f),
        new(0.30f, 0.28f, 0.25f), new(0.32f, 0.31f, 0.26f),
    };
    private static bool _loaded;
    private static bool _ready;
    private static Texture2DArray? _albedo;
    private static Texture2DArray? _normal;
    private static Texture2DArray? _orm;
    private static string? _shaderLibrary;
    private sealed record LayerInfo(string Key, float TileSize, Vector3 MeanLinear);

    public static string ShaderLibrary
    {
        get
        {
            EnsureLoaded();
            return _shaderLibrary ??= BuildShaderLibrary(ReadLayerInfo());
        }
    }

    /// <summary>非零编码用于 CUSTOM1.b；0 保留给按风格自动挑选材质的建筑。</summary>
    internal static float EncodeHint(int layer) => (Mathf.Clamp(layer, 0, LayerCount - 1) + 1) / 8f;

    internal static void Bind(ShaderMaterial material)
    {
        EnsureLoaded();
        if (_albedo != null) material.SetShaderParameter("eh_albedo_tex", _albedo);
        if (_normal != null) material.SetShaderParameter("eh_normal_tex", _normal);
        if (_orm != null) material.SetShaderParameter("eh_orm_tex", _orm);
        material.SetShaderParameter("eh_tex_ready", _ready ? 1.0f : 0.0f);
        material.SetShaderParameter("eh_detail_quality", RenderQuality.IsMultiplayerLite ? 0.4f : 1.0f);
    }

    private static float Hash01(int index, Vector2 anchor, uint salt)
    {
        unchecked
        {
            uint h = (uint)(index + 1) * 2654435761u ^ (uint)Mathf.RoundToInt(anchor.X * 2.37f) * 2246822519u
                     ^ (uint)Mathf.RoundToInt(anchor.Y * 3.19f) * 3266489917u ^ salt;
            h ^= h >> 16;
            h *= 2246822519u;
            h ^= h >> 13;
            return (h & 0x00FFFFFFu) / 16777216f;
        }
    }

    private static int Pick(float r, params (float Limit, int Layer)[] bands)
    {
        foreach (var (limit, layer) in bands)
            if (r < limit) return layer;
        return bands.Length > 0 ? bands[^1].Layer : Plaster;
    }

    internal static int SelectSwiss(bool zurich, Vector2 anchor, float height,
        GenevaFrontage.FacadeStyle style, int index)
    {
        float r = Hash01(index, anchor, 0x51F15EEDu);
        int type = style.Type;
        if (!zurich)
        {
            if (type is 2 or 4)
                return Pick(r, (0.58f, Concrete), (0.78f, BoardConcrete), (1.0f, Limestone));
            if (type == 5)
                return Pick(r, (0.52f, Limestone), (0.84f, Plaster), (1.0f, Stucco));
            if (type == 1)
                return Pick(r, (0.42f, Plaster), (0.78f, Stucco), (0.93f, Limestone), (1.0f, Brick));
            return Pick(r, (0.50f, Plaster), (0.82f, Stucco), (0.93f, Limestone), (1.0f, Brick));
        }
        bool old = anchor.X > 40 && anchor.X < 720 && anchor.Y > -240 && anchor.Y < 760;
        bool west = anchor.X < -820 && anchor.Y < -450;
        if (old)
            return Pick(r, (0.58f, Stucco), (0.80f, Plaster), (0.95f, Limestone), (1.0f, Rubble));
        if (west)
        {
            if (type is 2 or 4 || height > 32f)
                return Pick(r, (0.54f, Concrete), (0.84f, Brick), (1.0f, BoardConcrete));
            return Pick(r, (0.76f, Brick), (0.90f, Concrete), (1.0f, BoardConcrete));
        }
        if (type is 2 or 4)
            return Pick(r, (0.66f, Concrete), (0.84f, BoardConcrete), (1.0f, Plaster));
        return Pick(r, (0.40f, Plaster), (0.74f, Stucco), (0.88f, Limestone), (1.0f, Rubble));
    }

    private static LayerInfo[] ReadLayerInfo()
    {
        var result = new LayerInfo[LayerCount];
        for (int i = 0; i < LayerCount; i++)
            result[i] = new LayerInfo(Keys[i], DefaultTileSizes[i], DefaultMeans[i]);
        try
        {
            string path = Root + "exterior_wall_manifest.json";
            if (!RuntimeAssets.Exists(path)) return result;
            using var doc = JsonDocument.Parse(RuntimeAssets.GetBytes(path));
            foreach (var item in doc.RootElement.GetProperty("layers").EnumerateArray())
            {
                int layer = item.GetProperty("layer").GetInt32();
                if (layer < 0 || layer >= LayerCount) continue;
                float tile = item.GetProperty("tile_size").GetSingle();
                var mean = item.GetProperty("mean_linear");
                result[layer] = new LayerInfo(
                    item.GetProperty("key").GetString() ?? Keys[layer],
                    Mathf.Max(0.5f, tile),
                    new Vector3(Mathf.Max(0.02f, mean[0].GetSingle()),
                        Mathf.Max(0.02f, mean[1].GetSingle()), Mathf.Max(0.02f, mean[2].GetSingle())));
            }
        }
        catch (Exception ex)
        {
            GD.PushWarning($"[ExteriorWall] manifest fallback: {ex.Message}");
        }
        return result;
    }

    private static void EnsureLoaded()
    {
        if (_loaded) return;
        _loaded = true;
        ulong start = Time.GetTicksMsec();
        LayerInfo[] info = ReadLayerInfo();
        string[] keys = new string[LayerCount];
        for (int i = 0; i < LayerCount; i++) keys[i] = info[i].Key;
        Image[] albedo = new Image[LayerCount];
        Image[] normal = new Image[LayerCount];
        Image[] orm = new Image[LayerCount];
        bool ok = true;
        for (int i = 0; i < LayerCount; i++)
        {
            albedo[i] = LoadImage(keys[i] + "_albedo.jpg", true)!;
            normal[i] = LoadImage(keys[i] + "_normal.png", false)!;
            orm[i] = LoadImage(keys[i] + "_orm.jpg", false)!;
            if (albedo[i] == null || normal[i] == null || orm[i] == null) ok = false;
        }
        if (!ok)
        {
            GD.PushWarning("[ExteriorWall] PBR texture arrays incomplete; shaders use flat fallback.");
            return;
        }
        _albedo = new Texture2DArray();
        _normal = new Texture2DArray();
        _orm = new Texture2DArray();
        Error ea = _albedo.CreateFromImages(new Godot.Collections.Array<Image>(albedo));
        Error en = _normal.CreateFromImages(new Godot.Collections.Array<Image>(normal));
        Error eo = _orm.CreateFromImages(new Godot.Collections.Array<Image>(orm));
        _ready = ea == Error.Ok && en == Error.Ok && eo == Error.Ok;
        if (!_ready)
        {
            GD.PushError($"[ExteriorWall] Texture2DArray creation failed: {ea}, {en}, {eo}");
            return;
        }
        GD.Print($"[ExteriorWall] loaded 8-layer PBR Texture2DArrays ({albedo[0].GetWidth()}px, 3 samplers) " +
                 $"in {Time.GetTicksMsec() - start}ms");
    }

    private static Image? LoadImage(string file, bool jpg)
    {
        string path = Root + file;
        try
        {
            if (!RuntimeAssets.Exists(path)) return null;
            string resolved = RuntimeAssets.Resolve(path);
            var image = new Image();
            if (System.IO.Path.IsPathRooted(resolved))
            {
                Error direct = image.Load(resolved);
                if (direct != Error.Ok)
                {
                    GD.PushError($"[ExteriorWall] image load failed {resolved} err={direct}");
                    return null;
                }
            }
            else
            {
                byte[] bytes = FileAccess.GetFileAsBytes(resolved);
                Error err = jpg ? image.LoadJpgFromBuffer(bytes) : image.LoadPngFromBuffer(bytes);
                if (err != Error.Ok)
                {
                    GD.PushError($"[ExteriorWall] image decode failed {path} bytes={bytes.Length} err={err}");
                    return null;
                }
            }
            image.Convert(Image.Format.Rgba8);
            image.GenerateMipmaps();
            return image;
        }
        catch (Exception ex)
        {
            GD.PushWarning($"[ExteriorWall] failed reading {path}: {ex.Message}");
            return null;
        }
    }

    private static string Vec3Literal(Vector3 v) =>
        string.Create(CultureInfo.InvariantCulture, $"vec3({v.X:0.#####},{v.Y:0.#####},{v.Z:0.#####})");

    private static string BuildShaderLibrary(LayerInfo[] info)
    {
        var tiles = new StringBuilder();
        var means = new StringBuilder();
        for (int i = 0; i < LayerCount; i++)
        {
            tiles.Append(CultureInfo.InvariantCulture, $"    if (layer == {i}) return {info[i].TileSize:0.####};\n");
            means.Append(CultureInfo.InvariantCulture, $"    if (layer == {i}) return {Vec3Literal(info[i].MeanLinear)};\n");
        }
        return $$"""
uniform sampler2DArray eh_albedo_tex : filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2DArray eh_normal_tex : filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2DArray eh_orm_tex : filter_linear_mipmap_anisotropic, repeat_enable;
uniform float eh_tex_ready = 0.0;
uniform float eh_detail_quality = 1.0;

struct EhSurface {
    vec3 albedo;
    vec3 normal_ts;
    float roughness;
    float ao;
};

vec3 eh_srgb_to_linear(vec3 c) {
    return mix(c / 12.92, pow((c + vec3(0.055)) / 1.055, vec3(2.4)), step(vec3(0.04045), c));
}

float eh_tile_size(int layer) {
{{tiles}}    return 3.2;
}

vec3 eh_mean_color(int layer) {
{{means}}    return vec3(0.65);
}

vec2 eh_wall_planar_uv(vec3 world_pos, vec3 world_normal) {
    vec3 wn = normalize(world_normal);
    vec3 tangent = cross(vec3(0.0, 1.0, 0.0), wn);
    tangent = length(tangent) > 0.05 ? normalize(tangent) : vec3(1.0, 0.0, 0.0);
    return vec2(dot(world_pos, tangent), world_pos.y);
}

EhSurface eh_sample_wall(int layer, vec2 uv_m, vec3 tint_linear, float seed, float normal_fade) {
    EhSurface result;
    vec3 mean_color = eh_mean_color(layer);
    vec2 uv = (uv_m + vec2(fract(seed * 7.13) * 3.1, fract(seed * 3.71) * 2.3)) / eh_tile_size(layer);
    vec3 tex_linear = eh_srgb_to_linear(texture(eh_albedo_tex, vec3(uv, float(layer))).rgb);
    vec3 orm = texture(eh_orm_tex, vec3(uv, float(layer))).rgb;
    vec3 tinted = tex_linear;
    if (layer == 0 || layer == 1) {
        tinted = (tex_linear / mean_color) * tint_linear;
    } else if (layer == 2 || layer == 3) {
        vec3 ratio = clamp(tint_linear / mean_color, vec3(0.6), vec3(1.4));
        tinted = tex_linear * mix(vec3(1.0), ratio, 0.38) * mix(0.92, 1.08, fract(seed * 5.17));
    } else if (layer == 4) {
        vec3 ratio = clamp(tint_linear / mean_color, vec3(0.65), vec3(1.35));
        tinted = tex_linear * mix(vec3(1.0), ratio, 0.22) * mix(0.90, 1.10, fract(seed * 5.17));
    } else {
        vec3 ratio = clamp(tint_linear / mean_color, vec3(0.6), vec3(1.4));
        tinted = tex_linear * mix(vec3(1.0), ratio, 0.24) * mix(0.94, 1.06, fract(seed * 5.17));
    }
    vec3 normal_ts = vec3(0.0, 0.0, 1.0);
    if (eh_detail_quality > 0.6 && eh_tex_ready > 0.5) {
        normal_ts = texture(eh_normal_tex, vec3(uv, float(layer))).xyz * 2.0 - 1.0;
    }
    result.albedo = mix(tint_linear, clamp(tinted, vec3(0.0), vec3(1.0)), eh_tex_ready);
    result.normal_ts = mix(vec3(0.0, 0.0, 1.0), normal_ts, eh_tex_ready * clamp(normal_fade, 0.0, 1.0));
    result.roughness = mix(0.86, clamp(orm.g, 0.35, 1.0), eh_tex_ready);
    result.ao = mix(1.0, mix(1.0, orm.r, 0.7), eh_tex_ready);
    return result;
}

vec3 eh_perturb_normal(vec3 world_normal, vec3 tangent_normal, float strength) {
    vec3 n = normalize(world_normal);
    float vertical = 1.0 - smoothstep(0.35, 0.72, abs(n.y));
    float amount = max(strength * vertical, 0.0);
    if (amount < 0.002) return n;
    vec3 t = cross(vec3(0.0, 1.0, 0.0), n);
    t = length(t) > 0.05 ? normalize(t) : vec3(1.0, 0.0, 0.0);
    vec3 b = normalize(cross(n, t));
    vec3 ts = tangent_normal;
    ts.xy *= amount;
    ts.z = max(ts.z, 0.25);
    return normalize(t * ts.x + b * ts.y + n * ts.z);
}
""";
    }
}
