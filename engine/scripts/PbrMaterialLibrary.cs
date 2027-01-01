using Godot;
using System;
using System.Collections.Generic;
using System.Text.Json;

namespace ApexOverflowNative;

/// <summary>
/// 17 套 ambientCG CC0 PBR 材质的一行式运行时接入。
/// 贴图位于 res://assets/materials/pbr_library/&lt;key&gt;/（albedo/normal/ORM 均为 JPG，运行时读取无需 Godot 导入缓存）。
/// 用法：
///   var mat = PbrMaterialLibrary.Create("painted_white_brick");
///   var wallMat = PbrMaterialLibrary.CreateWorld("peeling_limewash"); // 无需 UV，按真实米制平铺
///   PbrMaterialLibrary.SetWetness(mat, 0.5f);                         // 雨天湿润
/// </summary>
public static class PbrMaterialLibrary
{
    private const string Root = "res://assets/materials/pbr_library/";

    public sealed record Entry(
        string Key,
        string Title,
        string Category,
        Vector2 TileSize,
        float NormalStrength,
        Vector3 MeanLinear,
        float MeanRoughness,
        float MeanMetallic,
        string SourceUrl,
        string License);

    private static readonly Dictionary<string, Entry> ByKey = new(StringComparer.OrdinalIgnoreCase);
    private static readonly List<Entry> OrderedEntries = new();
    private static readonly Dictionary<string, Texture2D> TextureCache = new(StringComparer.OrdinalIgnoreCase);
    private static Shader? _shader;

    private static Shader? _detailShader;
    private static bool _catalogLoaded;

    public static IReadOnlyList<Entry> Entries
    {
        get { EnsureCatalog(); return OrderedEntries; }
    }

    public static IReadOnlyCollection<string> Keys
    {
        get { EnsureCatalog(); return ByKey.Keys; }
    }

    public static bool TryGet(string key, out Entry? entry)
    {
        EnsureCatalog();
        if (ByKey.TryGetValue(key, out var found))
        {
            entry = found;
            return true;
        }
        entry = null;
        return false;
    }

    /// <summary>按网格自身 UV 创建材质；uvScale 默认 (1,1) 表示 UV 0..1 覆盖一块物理砖/板。</summary>
    public static ShaderMaterial? Create(string key, Vector2? uvScale = null, Color? tint = null, float wetness = 0f)
    {
        return Build(key, uvScale ?? Vector2.One, tint, wetness, false);
    }

    /// <summary>网格 UV 已经是米制坐标（1 单位 = 1 米）时使用；自动按 tile_size 缩放 UV。</summary>
    public static ShaderMaterial? CreateMetric(string key, Color? tint = null, float wetness = 0f)
    {
        if (!TryGet(key, out var entry) || entry == null) return null;
        return Build(key, new Vector2(1f / Mathf.Max(0.05f, entry.TileSize.X), 1f / Mathf.Max(0.05f, entry.TileSize.Y)),
            tint, wetness, false);
    }

    /// <summary>世界空间三面投影材质：不需要模型有 UV，按材质物理尺寸（米）平铺，适合建筑外壳与地形挡墙。</summary>
    public static ShaderMaterial? CreateWorld(string key, Color? tint = null, float wetness = 0f)
    {
        if (!TryGet(key, out var entry) || entry == null) return null;
        return Build(key, new Vector2(1f / Mathf.Max(0.05f, entry.TileSize.X), 1f / Mathf.Max(0.05f, entry.TileSize.Y)),
            tint, wetness, true);
    }

    public static void SetWetness(ShaderMaterial material, float wetness)
    {
        material.SetShaderParameter("wetness", Mathf.Clamp(wetness, 0f, 1f));
    }

    // The generated street meshes carry sRGB paint and MultiMesh instance tints.
    // Preserve those colours while applying physical-scale detail on each face.
    private static readonly Dictionary<string, Material> StreetCache = new(StringComparer.OrdinalIgnoreCase);

    internal static Material StreetFinish(string key, float metal = 0f)
    {
        string cacheKey = $"{key}|{metal:0.###}";
        if (StreetCache.TryGetValue(cacheKey, out Material? cached) && GodotObject.IsInstanceValid(cached))
            return cached;
        var material = CreateWorld(key);
        if (material == null || !TryGet(key, out var info) || info == null)
            return MeshBatch.VertexColorMaterial(.72f, metal);
        StreetCache[cacheKey] = material;
        _detailShader ??= new Shader { Code = DetailCode };
        material.Shader = _detailShader;
        material.SetShaderParameter("albedo_tex", LoadTexture(key, "albedo")!);
        material.SetShaderParameter("normal_tex", LoadTexture(key, "normal")!);
        material.SetShaderParameter("orm_tex", LoadTexture(key, "orm")!);
        material.SetShaderParameter("tile_m", info.TileSize);
        material.SetShaderParameter("mean_rgb", info.MeanLinear);
        material.SetShaderParameter("metal_share", metal);
        material.SetShaderParameter("normal_strength", info.NormalStrength);
        return material;
    }

    private const string DetailCode = """
        shader_type spatial;
        render_mode cull_disabled, diffuse_burley, specular_schlick_ggx;
        uniform sampler2D albedo_tex : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
        uniform sampler2D normal_tex : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
        uniform sampler2D orm_tex : filter_linear_mipmap_anisotropic, repeat_enable;
        uniform vec2 tile_m;
        uniform vec3 mean_rgb;
        uniform float metal_share;
        uniform float normal_strength;
        varying vec3 pos;
        varying vec3 wn;
        void vertex() {
            pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
            wn = normalize(MODEL_NORMAL_MATRIX * NORMAL);
        }
        void fragment() {
            vec3 n = normalize(wn);
            vec3 axis = abs(n.y) > 0.8 ? vec3(0.0,0.0,-1.0) : vec3(0.0,1.0,0.0);
            vec3 t = normalize(cross(axis,n));
            vec3 b = cross(n,t);
            vec2 uv = vec2(dot(pos,t),-dot(pos,b)) / tile_m;
            vec3 tex = texture(albedo_tex,uv).rgb;
            vec3 orm = texture(orm_tex,uv).rgb;
            vec2 detail = texture(normal_tex,uv).rg * 2.0 - 1.0;
            vec3 paint = mix(COLOR.rgb / 12.92, pow((COLOR.rgb + 0.055) / 1.055,vec3(2.4)),step(vec3(.04045),COLOR.rgb));
            vec3 grain = clamp(tex / max(mean_rgb,vec3(.02)),vec3(.25),vec3(2.5));
            ALBEDO = clamp(paint * grain,vec3(0.0),vec3(1.0));
            ROUGHNESS = clamp(orm.g, .23, .95);
            METALLIC = orm.b * metal_share;
            AO = orm.r;
            float fade = 1.0 - smoothstep(.09,.36,length(fwidth(uv)));
            NORMAL = normalize(mat3(VIEW_MATRIX) * (n + (t * detail.x + b * detail.y) * normal_strength * fade));
        }
        """;

    private static ShaderMaterial? Build(string key, Vector2 uvScale, Color? tint, float wetness, bool worldTriplanar)
    {
        if (!TryGet(key, out var entry) || entry == null)
        {
            GD.PushWarning($"[PbrLibrary] Unknown material key '{key}'. Call PbrMaterialLibrary.Keys for valid keys.");
            return null;
        }
        var albedo = LoadTexture(entry.Key, "albedo");
        var normal = LoadTexture(entry.Key, "normal");
        var orm = LoadTexture(entry.Key, "orm");
        if (albedo == null || normal == null || orm == null)
        {
            GD.PushWarning($"[PbrLibrary] Texture set incomplete for '{key}' under {Root}");
            return null;
        }
        _shader ??= new Shader { Code = ShaderCode };
        var material = new ShaderMaterial
        {
            ResourceName = "PBR_" + entry.Key,
            Shader = _shader,
        };
        material.SetShaderParameter("albedo_tex", albedo);
        material.SetShaderParameter("normal_tex", normal);
        material.SetShaderParameter("orm_tex", orm);
        material.SetShaderParameter("uv_scale", uvScale);
        material.SetShaderParameter("tint", tint ?? Colors.White);
        material.SetShaderParameter("normal_strength", entry.NormalStrength);
        material.SetShaderParameter("wetness", Mathf.Clamp(wetness, 0f, 1f));
        material.SetShaderParameter("world_triplanar", worldTriplanar ? 1.0f : 0.0f);
        return material;
    }

    private static void EnsureCatalog()
    {
        if (_catalogLoaded) return;
        _catalogLoaded = true;
        string path = RuntimeAssets.Resolve(Root + "catalog.json");
        if (!FileAccess.FileExists(path))
        {
            GD.PushWarning($"[PbrLibrary] Missing catalog: {path}");
            return;
        }
        try
        {
            string json = System.Text.Encoding.UTF8.GetString(FileAccess.GetFileAsBytes(path));
            using var doc = JsonDocument.Parse(json);
            foreach (var item in doc.RootElement.GetProperty("materials").EnumerateArray())
            {
                var tile = item.GetProperty("tile_size");
                var mean = item.GetProperty("mean_linear");
                var entry = new Entry(
                    item.GetProperty("key").GetString() ?? "",
                    item.GetProperty("title").GetString() ?? "",
                    item.GetProperty("category").GetString() ?? "",
                    new Vector2(tile[0].GetSingle(), tile[1].GetSingle()),
                    item.GetProperty("normal_strength").GetSingle(),
                    new Vector3(mean[0].GetSingle(), mean[1].GetSingle(), mean[2].GetSingle()),
                    item.GetProperty("mean_roughness").GetSingle(),
                    item.GetProperty("mean_metallic").GetSingle(),
                    item.GetProperty("source_url").GetString() ?? "",
                    item.GetProperty("license").GetString() ?? "CC0-1.0");
                if (entry.Key.Length == 0) continue;
                ByKey[entry.Key] = entry;
                OrderedEntries.Add(entry);
            }
        }
        catch (Exception ex)
        {
            GD.PushWarning($"[PbrLibrary] Failed to parse catalog.json: {ex.Message}");
        }
    }

    private static Texture2D? LoadTexture(string key, string kind)
    {
        string cacheKey = $"{key}/{kind}";
        if (TextureCache.TryGetValue(cacheKey, out var cached)) return cached;
        string path = Root + key + "/" + key + "_" + kind + ".jpg";
        string resolved = RuntimeAssets.Resolve(path);
        if (!FileAccess.FileExists(resolved)) return null;
        var image = new Image();
        Error err = image.LoadJpgFromBuffer(FileAccess.GetFileAsBytes(resolved));
        if (err != Error.Ok) err = image.Load(resolved);
        if (err != Error.Ok) return null;
        image.Convert(Image.Format.Rgba8);
        image.GenerateMipmaps();
        var texture = ImageTexture.CreateFromImage(image);
        TextureCache[cacheKey] = texture;
        return texture;
    }

    private const string ShaderCode = """
        shader_type spatial;
        render_mode cull_disabled, diffuse_burley, specular_schlick_ggx;

        uniform sampler2D albedo_tex : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
        uniform sampler2D normal_tex : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
        uniform sampler2D orm_tex : filter_linear_mipmap_anisotropic, repeat_enable;
        uniform vec2 uv_scale = vec2(1.0);
        uniform vec2 uv_offset = vec2(0.0);
        uniform vec4 tint : source_color = vec4(1.0);
        uniform float normal_strength = 1.0;
        uniform float wetness : hint_range(0.0, 1.0) = 0.0;
        uniform float world_triplanar : hint_range(0.0, 1.0) = 0.0;
        uniform float macro_variation : hint_range(0.0, 0.3) = 0.06;

        varying vec3 world_pos;
        varying vec3 world_n;

        float pl_hash(vec2 p) {
            vec3 q = fract(vec3(p.xyx) * vec3(0.1031, 0.1030, 0.0973));
            q += dot(q, q.yzx + 33.33);
            return fract((q.x + q.y) * q.z);
        }

        float pl_noise(vec2 p) {
            vec2 i = floor(p);
            vec2 f = fract(p);
            vec2 u = f * f * (3.0 - 2.0 * f);
            return mix(mix(pl_hash(i), pl_hash(i + vec2(1.0, 0.0)), u.x),
                mix(pl_hash(i + vec2(0.0, 1.0)), pl_hash(i + vec2(1.0, 1.0)), u.x), u.y);
        }

        void vertex() {
            world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
            world_n = normalize(mat3(MODEL_MATRIX) * NORMAL);
        }

        void fragment() {
            vec2 uv = UV * uv_scale + uv_offset;
            vec3 w = pow(abs(normalize(world_n)), vec3(4.0));
            w /= max(w.x + w.y + w.z, 0.0001);
            vec2 uv_x = world_pos.zy * uv_scale + uv_offset;
            vec2 uv_y = world_pos.xz * uv_scale + uv_offset;
            vec2 uv_z = world_pos.xy * uv_scale + uv_offset;

            vec3 alb_uv = texture(albedo_tex, uv).rgb;
            vec3 alb_tri = texture(albedo_tex, uv_x).rgb * w.x
                         + texture(albedo_tex, uv_y).rgb * w.y
                         + texture(albedo_tex, uv_z).rgb * w.z;
            vec3 orm_uv = texture(orm_tex, uv).rgb;
            vec3 orm_tri = texture(orm_tex, uv_x).rgb * w.x
                         + texture(orm_tex, uv_y).rgb * w.y
                         + texture(orm_tex, uv_z).rgb * w.z;

            vec2 nx = texture(normal_tex, uv_x).xy * 2.0 - 1.0;
            vec2 ny = texture(normal_tex, uv_y).xy * 2.0 - 1.0;
            vec2 nz = texture(normal_tex, uv_z).xy * 2.0 - 1.0;
            vec3 tri_n_ts = normalize(vec3(nx * w.x + ny * w.y + nz * w.z, 1.0));
            vec3 uv_n_ts = texture(normal_tex, uv).xyz * 2.0 - 1.0;

            float macro = pl_noise((world_pos.xz + world_pos.xy * 0.5) * 0.31) - 0.5;
            vec3 base = mix(alb_uv, alb_tri, world_triplanar) * tint.rgb;
            base *= (1.0 + macro * macro_variation * 2.0) * mix(1.0, 0.64, wetness);
            vec3 orm = mix(orm_uv, orm_tri, world_triplanar);
            float dry_rough = clamp(orm.g, 0.06, 1.0);
            float wet_rough = max(0.05, dry_rough * 0.34);

            ALBEDO = base;
            ROUGHNESS = mix(dry_rough, wet_rough, wetness);
            METALLIC = clamp(orm.b, 0.0, 1.0);
            AO = mix(1.0, orm.r, 0.85);
            SPECULAR = mix(0.45, 0.60, wetness);
            vec3 wn = normalize(world_n);
            if (dot(wn, normalize(CAMERA_POSITION_WORLD - world_pos)) < 0.0) wn = -wn;
            vec3 ts_n = normalize(mix(uv_n_ts, tri_n_ts, world_triplanar));
            vec3 axis = abs(wn.y) > 0.85 ? vec3(0.0, 0.0, -1.0) : vec3(0.0, 1.0, 0.0);
            vec3 t = normalize(cross(axis, wn));
            vec3 b = cross(wn, t);
            float detail_fade = 1.0 - smoothstep(0.06, 0.22, length(fwidth(uv)));
            vec3 perturbed = normalize(wn + (t * ts_n.x + b * ts_n.y) * normal_strength * 0.65 * detail_fade);
            NORMAL = normalize(mat3(VIEW_MATRIX) * perturbed);
        }
        """;
}
