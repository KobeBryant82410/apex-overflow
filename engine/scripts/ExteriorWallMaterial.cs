using Godot;
using System;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace ApexOverflowNative;

/// <summary>
/// Blender 烘焙共享外墙 PBR 材质库。所有材质装进 3 张 Texture2DArray
/// (albedo / normal / ORM)，所以不论材质如何混用，每个着色器都只绑定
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
    internal const int WhiteBrick = 8;
    internal const int BuffBrick = 9;
    internal const int PaleConcrete = 10;
    internal const int CreamTile = 11;
    internal const int GreyClinker = 12;
    internal const int AgedCeramic = 13;

    private const int LayerCount = 14;
    private const string Root = "res://assets/materials/exterior_wall/";
    private static readonly string[] Keys =
        { "plaster", "stucco", "limestone", "rusticated", "brick", "concrete", "board_concrete", "rubble",
          "white_brick", "buff_brick", "pale_concrete", "cream_tile", "grey_clinker", "aged_ceramic" };
    private static readonly Vector2[] DefaultTileSizes =
    {
        new(3.2f, 3.2f), new(2.8f, 2.8f), new(2.4f, 2.4f), new(3.2f, 3.2f),
        new(2.4f, 2.4f), new(3.6f, 3.6f), new(3.6f, 3.6f), new(2.8f, 2.8f),
        new(1.05f, 1.05f), new(1.3f, 1.3f), new(1.1f, 0.55f), new(1.5f, 1.5f),
        new(1.05f, 1.05f), new(2.0f, 2.0f),
    };
    private static readonly Vector3[] DefaultMeans =
    {
        new(0.660f, 0.631f, 0.570f), new(0.706f, 0.686f, 0.649f), new(0.590f, 0.525f, 0.410f),
        new(0.492f, 0.448f, 0.368f), new(0.315f, 0.143f, 0.092f), new(0.418f, 0.408f, 0.384f),
        new(0.230f, 0.214f, 0.187f), new(0.193f, 0.182f, 0.155f), new(0.725f, 0.684f, 0.657f),
        new(0.558f, 0.491f, 0.363f), new(0.482f, 0.482f, 0.482f), new(0.524f, 0.523f, 0.523f),
        new(0.31944f, 0.3146f, 0.30456f), new(0.65415f, 0.59771f, 0.54681f),
    };
    private static bool _loaded;
    private static bool _ready;
    private static Texture2DArray? _albedo;
    private static Texture2DArray? _normal;
    private static Texture2DArray? _orm;
    private static string? _shaderLibrary;
    private sealed record LayerInfo(string Key, Vector2 TileSize, Vector3 MeanLinear);

    public static string ShaderLibrary
    {
        get
        {
            EnsureLoaded();
            return _shaderLibrary ??= BuildShaderLibrary(ReadLayerInfo());
        }
    }

    /// <summary>非零编码用于 CUSTOM1.b；0 保留给按风格自动挑选材质的建筑。</summary>
    internal static float EncodeHint(int layer) => (Mathf.Clamp(layer, 0, LayerCount - 1) + 1) / (float)LayerCount;

    internal static void Bind(ShaderMaterial material)
    {
        EnsureLoaded();
        if (_albedo != null) material.SetShaderParameter("eh_albedo_tex", _albedo);
        if (_normal != null) material.SetShaderParameter("eh_normal_tex", _normal);
        if (_orm != null) material.SetShaderParameter("eh_orm_tex", _orm);
        material.SetShaderParameter("eh_tex_ready", _ready ? 1.0f : 0.0f);
        material.SetShaderParameter("eh_detail_quality", RenderQuality.IsMultiplayerLite ? 0.4f : 1.0f);
    }

    internal static float Hash01(int index, Vector2 anchor, uint salt)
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

    private static readonly Color[] RedBrickTints = { new("#ac6b53"), new("#b4745c"), new("#a56553"), new("#bd8065") };
    private static readonly Color[] ClinkerTints = { new("#a8a59f"), new("#b8b6b2"), new("#c3bfb7"), new("#b1ada7") };

    internal static Color MatchTint(int layer, Color tint, int index) => layer switch
    {
        Brick => RedBrickTints[index % RedBrickTints.Length].Lerp(tint, .08f),
        GreyClinker => ClinkerTints[index % ClinkerTints.Length].Lerp(tint, .12f),
        WhiteBrick => tint.Lerp(new Color("#eae8e0"), .82f),
        BuffBrick => tint.Lerp(new Color("#dbc395"), .64f),
        Concrete or BoardConcrete => tint.Lerp(new Color("#bebfbd"), .62f),
        PaleConcrete => tint.Lerp(new Color("#dbdcd9"), .70f),
        _ => tint,
    };

    internal static int SelectSwiss(bool zurich, Vector2 anchor, float height,
        GenevaFrontage.FacadeStyle style, int index) =>
        SelectSwiss(zurich ? "zurich" : "geneva", anchor, height, style, index);

    internal static int SelectSwiss(string cityId, Vector2 anchor, float height,
        GenevaFrontage.FacadeStyle style, int index)
    {
        float choice = Hash01(index, anchor, 0x51F15EEDu);
        bool modern = style.Type is 2 or 4 || height > 32f;
        if (cityId == "zurich")
        {
            if (SwissDistrict.ZurichWest(anchor))
                return choice switch
                {
                    < .40f => GreyClinker, < .60f => Brick, < .77f => PaleConcrete,
                    < .90f => Concrete, _ => WhiteBrick,
                };
            if (SwissDistrict.Altstadt(anchor))
                return choice switch { < .44f => Stucco, < .80f => Plaster, < .92f => Limestone, _ => BuffBrick };
            if (!modern)
                return choice switch
                {
                    < .40f => Plaster, < .76f => Stucco, < .86f => Limestone, < .92f => BuffBrick,
                    < .97f => WhiteBrick, _ => anchor.X < 0 && anchor.Y < 0 ? Brick : Plaster,
                };
        }
        else if (cityId == "lausanne")
        {
            if (SwissDistrict.Flon(anchor))
                return choice switch
                {
                    < .32f => GreyClinker, < .60f => Brick, < .72f => BuffBrick,
                    < .90f => PaleConcrete, < .95f => Stucco, _ => WhiteBrick,
                };
            if (SwissDistrict.Cite(anchor))
                return choice switch { < .46f => Plaster, < .80f => Stucco, < .92f => Limestone, < .97f => BuffBrick, _ => AgedCeramic };
            if (SwissDistrict.Ouchy(anchor))
                return choice switch { < .51f => Plaster, < .78f => Stucco, < .96f => Limestone, _ => AgedCeramic };
        }
        else if (SwissDistrict.GenevaOldTown(anchor) && style.Type is 0 or 1 or 5)
            return choice switch { < .53f => Plaster, < .82f => Stucco, < .96f => Limestone, _ => BuffBrick };

        if (modern || (cityId == "geneva" && SwissDistrict.Nations(anchor)))
            return choice switch
            {
                < .38f => PaleConcrete, < .63f => Concrete, < .76f => Plaster, < .86f => Limestone,
                < .91f => GreyClinker, < .97f => CreamTile, _ => BoardConcrete,
            };
        return choice switch
        {
            < .41f => Plaster, < .74f => Stucco, < .88f => Limestone,
            < .93f => AgedCeramic, < .96f => BuffBrick, _ => WhiteBrick,
        };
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
                Vector2 tileSize = new(Mathf.Max(0.2f, tile), Mathf.Max(0.2f, tile));
                if (item.TryGetProperty("tile_size_xy", out var tileXY) && tileXY.ValueKind == JsonValueKind.Array && tileXY.GetArrayLength() == 2)
                    tileSize = new Vector2(Mathf.Max(0.2f, tileXY[0].GetSingle()), Mathf.Max(0.2f, tileXY[1].GetSingle()));
                var mean = item.GetProperty("mean_linear");
                result[layer] = new LayerInfo(
                    item.GetProperty("key").GetString() ?? Keys[layer],
                    tileSize,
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
        Image[] albedo = new Image[LayerCount];
        Image[] normal = new Image[LayerCount];
        Image[] orm = new Image[LayerCount];
        bool ok = true;
        for (int i = 0; i < LayerCount; i++)
        {
            string source = Root + info[i].Key;
            string? library = i switch { GreyClinker => "grey_clinker_brick", AgedCeramic => "aged_square_ceramic", _ => null };
            bool shared = library != null && !RuntimeAssets.Exists(source + "_normal.png");
            if (shared) source = $"res://assets/materials/pbr_library/{library}/{library}";
            albedo[i] = LoadImage(source + "_albedo.jpg")!;
            normal[i] = LoadImage(source + (shared ? "_normal.jpg" : "_normal.png"))!;
            orm[i] = LoadImage(source + "_orm.jpg")!;
            if (albedo[i] != null && normal[i] != null && orm[i] != null) continue;
            if (i == Plaster) { ok = false; break; }
            // A missing optional finish must not disable every other surface.
            int substitute = i == GreyClinker ? Brick : i == AgedCeramic ? CreamTile : Plaster;
            GD.PushWarning($"[ExteriorWall] incomplete {source}, using {info[substitute].Key}");
            albedo[i] = albedo[substitute];
            normal[i] = normal[substitute];
            orm[i] = orm[substitute];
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
        GD.Print($"[ExteriorWall] loaded {LayerCount}-layer PBR Texture2DArrays ({albedo[0].GetWidth()}px, 3 samplers) " +
                 $"in {Time.GetTicksMsec() - start}ms");
    }

    private static Image? LoadImage(string path)
    {
        bool jpg = path.EndsWith(".jpg", StringComparison.Ordinal);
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
            // All slices must match, even while the material library is being refreshed.
            if (image.GetWidth() != 1024 || image.GetHeight() != 1024)
                image.Resize(1024, 1024, Image.Interpolation.Lanczos);
            image.GenerateMipmaps(path.Contains("_normal.", StringComparison.Ordinal));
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
            tiles.Append(CultureInfo.InvariantCulture, $"    if (layer == {i}) return vec2({info[i].TileSize.X:0.####},{info[i].TileSize.Y:0.####});\n");
            means.Append(CultureInfo.InvariantCulture, $"    if (layer == {i}) return {Vec3Literal(info[i].MeanLinear)};\n");
        }
        return $$"""
uniform sampler2DArray eh_albedo_tex : filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2DArray eh_normal_tex : filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2DArray eh_orm_tex : filter_linear_mipmap_anisotropic, repeat_enable;
uniform float eh_tex_ready = 0.0;
uniform float eh_detail_quality = 1.0;

int eh_decode_layer(float hint, int fallback) {
    int encoded = int(floor(hint * float({{LayerCount}}) + 0.5));
    return encoded == 0 ? fallback : clamp(encoded - 1, 0, {{LayerCount - 1}});
}

struct EhSurface {
    vec3 albedo;
    vec3 normal_ts;
    float roughness;
    float ao;
    float specular;
};

vec3 eh_srgb_to_linear(vec3 c) {
    return mix(c / 12.92, pow((c + vec3(0.055)) / 1.055, vec3(2.4)), step(vec3(0.04045), c));
}

vec2 eh_tile_size(int layer) {
{{tiles}}    return vec2(3.2);
}

vec3 eh_mean_color(int layer) {
{{means}}    return vec3(0.65);
}

float eh_hash21(vec2 p) {
    vec3 q = fract(vec3(p.xyx) * vec3(0.1031, 0.1030, 0.0973));
    q += dot(q, q.yzx + 33.33);
    return fract((q.x + q.y) * q.z);
}

float eh_value_noise(vec2 p) {
    vec2 i = floor(p);
    vec2 f = fract(p);
    vec2 u = f * f * (3.0 - 2.0 * f);
    return mix(mix(eh_hash21(i), eh_hash21(i + vec2(1.0, 0.0)), u.x),
        mix(eh_hash21(i + vec2(0.0, 1.0)), eh_hash21(i + vec2(1.0, 1.0)), u.x), u.y);
}

vec2 eh_wall_planar_uv(vec3 world_pos, vec3 world_normal) {
    vec3 wn = normalize(world_normal);
    vec3 tangent = cross(vec3(0.0, 1.0, 0.0), wn);
    tangent = length(tangent) > 0.05 ? normalize(tangent) : vec3(1.0, 0.0, 0.0);
    return vec2(dot(world_pos, tangent), -world_pos.y);
}

EhSurface eh_sample_wall(int layer, vec2 uv_m, vec3 tint_linear, float seed) {
    EhSurface result;
    vec3 mean_color = eh_mean_color(layer);
    vec2 tile = max(eh_tile_size(layer), vec2(0.2));
    float normal_fade = 1.0 - smoothstep(0.06, 0.28, length(fwidth(uv_m) / tile));
    vec2 uv = (uv_m + vec2(fract(seed * 7.13) * 3.1, fract(seed * 3.71) * 2.3)) / tile;
    vec3 tex_linear = eh_srgb_to_linear(texture(eh_albedo_tex, vec3(uv, float(layer))).rgb);
    vec3 orm = texture(eh_orm_tex, vec3(uv, float(layer))).rgb;
    float macro = eh_value_noise(uv_m * 0.13 + vec2(seed * 23.1, seed * 11.7));
    vec3 luma = vec3(0.2126, 0.7152, 0.0722);
    float brightness = dot(tex_linear, luma);
    float mean_luma = max(dot(mean_color, luma), 0.02);
    bool brick = layer == {{Brick}} || layer == {{BuffBrick}} || layer == {{GreyClinker}};
    float shade = pow(clamp(brightness / mean_luma, 0.35, 2.6), layer <= 1 ? 0.96 : 0.80);
    vec3 chroma = tex_linear / max(brightness, 0.004) - mean_color / mean_luma;
    vec3 tinted = tint_linear * shade * (vec3(1.0) + chroma * (brick ? 0.24 : 0.12));
    tinted *= mix(0.95, 1.05, macro);
    vec3 normal_ts = vec3(0.0, 0.0, 1.0);
    if (eh_detail_quality > 0.6 && eh_tex_ready > 0.5) {
        normal_ts = texture(eh_normal_tex, vec3(uv, float(layer))).xyz * 2.0 - 1.0;
    }
    result.albedo = mix(tint_linear, clamp(tinted, vec3(0.0), vec3(1.0)), eh_tex_ready);
    result.normal_ts = mix(vec3(0.0, 0.0, 1.0), normal_ts, eh_tex_ready * clamp(normal_fade, 0.0, 1.0));
    float min_rough = layer == {{CreamTile}} ? 0.14 : (layer == {{AgedCeramic}} ? 0.25 : 0.35);
    result.roughness = mix(0.86, clamp(orm.g + (macro - 0.5) * 0.06, min_rough, 1.0), eh_tex_ready);
    result.ao = mix(1.0, mix(1.0, orm.r, 0.7), eh_tex_ready);
    result.specular = layer == 11 ? 0.56 : (layer == 5 || layer == 10 ? 0.38 : 0.32);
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
