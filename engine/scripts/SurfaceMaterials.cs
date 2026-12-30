using Godot;
using System;
using System.Collections.Generic;

namespace ApexOverflowNative;

/// <summary>
/// Shared spatial ShaderMaterial factories for road, roadside terrain and DEM
/// mountains. Runtime textures are loaded through <see cref="RuntimeAssets"/>
/// so the exact same materials work in the editor and in the exported game.
/// </summary>
public static class SurfaceMaterials
{
    private const string GroundRoot = "res://assets/nature/ground_tex/";
    private const string ReferenceRockDetail = GroundRoot + "forest_ground_04";
    private const string ReferenceGrassRock = GroundRoot + "aerial_grass_rock";
    private const string ReferenceAsphalt = GroundRoot + "clean_asphalt";

    private const float AsphaltReferenceLuma = 0.0607f;
    private const float GrassRockReferenceLuma = 0.1228f;
    private const float ForestReferenceLuma = 0.1074f;
    private const float RedSandReferenceLuma = 0.1230f;
    private const float SnowReferenceLuma = 0.3776f;

    private static readonly Dictionary<string, Texture2D?> TextureCache = new();

    private static readonly Shader RoadShader = new() { Code = RoadShaderCode };
    private static readonly Shader TerrainShader = new() { Code = TerrainShaderCode };
    private static readonly Shader TerrainPlaneShader = new()
    {
        Code = TerrainShaderCode.Replace("render_mode cull_disabled,", "render_mode cull_back,"),
    };
    private static readonly Shader MountainShader = new() { Code = MountainShaderCode };

    /* ------------------------------------------------------------------ */
    /* Road                                                               */
    /* ------------------------------------------------------------------ */

    public static ShaderMaterial CreateRoadMaterial(float roughness, float metallic)
    {
        var material = new ShaderMaterial
        {
            ResourceName = "RoadAsphaltSpatial",
            Shader = RoadShader,
        };
        BindTexture(material, "albedo_tex", TexturePath("clean_asphalt", "diff"));
        BindTexture(material, "normal_tex", TexturePath("clean_asphalt", "nor"));
        material.SetShaderParameter("roughness_value", Mathf.Clamp(roughness, 0.04f, 0.96f));
        material.SetShaderParameter("metallic_value", Mathf.Clamp(metallic, 0.0f, 0.85f));
        material.SetShaderParameter("brightness", 0.082f);
        material.SetShaderParameter("wet_amount", 0.0f);
        material.SetShaderParameter("snow_amount", 0.0f);
        material.SetShaderParameter("dust_amount", 0.0f);
        material.SetShaderParameter("night_amount", 0.0f);
        return material;
    }

    public static void SetRoadStyle(ShaderMaterial material, ThemeStyle style)
        => SetRoadStyle(material, style, style.AccentA, style.AccentB, -1f);

    public static void SetRoadStyle(ShaderMaterial material, ThemeStyle style, Color accentA, Color accentB, float rain = -1f)
    {
        if (material == null || style == null) return;
        material.SetShaderParameter("accent_a", accentA.SrgbToLinear());
        material.SetShaderParameter("accent_b", accentB.SrgbToLinear());
        material.SetShaderParameter("roughness_value", Mathf.Clamp(style.Roughness * 0.86f, 0.045f, 0.95f));
        // Wet asphalt and standing water are dielectric. Raising metallic here
        // tints F0 by the almost-black asphalt albedo and kills SSR instead of
        // strengthening it; reflectance comes from SPECULAR and low roughness.
        material.SetShaderParameter("metallic_value", 0.0f);
        float wetAmount;
        if (rain >= 0f)
        {
            wetAmount = style.Wet
                ? Mathf.Clamp(0.46f + rain * 0.76f, 0.46f, 1.0f)
                : Mathf.Clamp(rain * 1.08f + (rain > 0.01f ? 0.06f : 0f), 0.0f, 1.0f);
            if (style.Snow) wetAmount = Mathf.Max(wetAmount, 0.035f);
        }
        else
        {
            wetAmount = style.Wet ? 1.0f : (style.Snow ? 0.035f : 0.0f);
        }
        material.SetShaderParameter("wet_amount", wetAmount);
        material.SetShaderParameter("rain_activity", rain >= 0f ? Mathf.Clamp(rain, 0.0f, 1.0f) : (style.Wet ? 0.42f : 0.0f));
        material.SetShaderParameter("snow_amount", style.Snow ? 0.055f : 0.0f);
        material.SetShaderParameter("dust_amount", style.Theme == TrackTheme.Dune ? 0.18f : 0.0f);
        material.SetShaderParameter("night_amount", style.Night ? 1.0f : 0.0f);
        material.SetShaderParameter("dust_color", style.GroundNear.SrgbToLinear());
        float roadBrightness = style.Theme switch
        {
            TrackTheme.Alpine => 0.032f,
            TrackTheme.Redwood => 0.082f,
            TrackTheme.Dune => 0.042f,
            TrackTheme.City => 0.085f,
            _ => 0.072f,
        };
        material.SetShaderParameter("brightness", roadBrightness);
    }

    /* ------------------------------------------------------------------ */
    /* Terrain                                                            */
    /* ------------------------------------------------------------------ */

    public static ShaderMaterial CreateTerrainMaterial(string textureId, float roughness, bool doubleSided = true)
    {
        var material = new ShaderMaterial
        {
            ResourceName = $"Terrain_{textureId}_Spatial",
            Shader = doubleSided ? TerrainShader : TerrainPlaneShader,
        };
        int kind = GuessKindIndex(textureId);
        ApplyTerrainTextures(material, textureId);
        material.SetShaderParameter("terrain_kind", (float)kind);
        material.SetShaderParameter("roughness_value", Mathf.Clamp(roughness, 0.05f, 0.98f));
        material.SetShaderParameter("terrain_gain", DefaultTerrainGain(kind));
        material.SetShaderParameter("tile_scale", DefaultTerrainTileScale(kind));
        material.SetShaderParameter("terrain_tint_chroma", Colors.White);
        material.SetShaderParameter("snow_color", new Color(0.82f, 0.86f, 0.90f));
        material.SetShaderParameter("snow_amount", 0.0f);
        material.SetShaderParameter("wet_amount", kind == 3 ? 1.0f : 0.0f);
        material.SetShaderParameter("tint_mix", 0.26f);
        return material;
    }

    public static void SetTerrainStyle(ShaderMaterial material, ThemeStyle style)
    {
        if (material == null || style == null) return;
        string kind = style.Theme switch
        {
            TrackTheme.Alpine => "Alpine",
            TrackTheme.Redwood => "Redwood",
            TrackTheme.Dune => "Dune",
            TrackTheme.City => "City",
            _ => "Alpine",
        };
        float snowAmount = style.Snow ? 0.78f : 0.0f;
        SetTerrainStyleCore(
            material,
            GroundTextureId(style.Theme),
            kind,
            style.GroundNear,
            style.MountainSnow,
            snowAmount,
            style.Roughness,
            style.Wet ? 1.0f : (style.Snow ? 0.12f : 0.0f));
    }

    public static void SetTerrainStyle(
        ShaderMaterial material, string textureId, string kind, Color tint, Color snowColor, float snowAmount)
    {
        if (material == null) return;
        int kindIndex = ParseKindIndex(kind, textureId);
        float roughness = kindIndex == 3 ? 0.13f : 0.88f;
        float wet = kindIndex == 3 ? 1.0f : (kindIndex == 0 ? 0.12f : 0.0f);
        SetTerrainStyleCore(material, textureId, kind, tint, snowColor, snowAmount, roughness, wet);
    }

    private static void SetTerrainStyleCore(
        ShaderMaterial material, string textureId, string kind, Color tint, Color snowColor,
        float snowAmount, float roughness, float wetAmount)
    {
        int kindIndex = ParseKindIndex(kind, textureId);
        ApplyTerrainTextures(material, textureId);
        material.SetShaderParameter("terrain_kind", (float)kindIndex);
        material.SetShaderParameter("roughness_value", Mathf.Clamp(roughness, 0.045f, 0.98f));
        material.SetShaderParameter("terrain_gain", DefaultTerrainGain(kindIndex));
        material.SetShaderParameter("tile_scale", DefaultTerrainTileScale(kindIndex));
        material.SetShaderParameter("terrain_tint_chroma", Chroma(tint));
        material.SetShaderParameter("tint_mix", kindIndex switch { 0 => 0.30f, 1 => 0.26f, 2 => 0.18f, _ => 0.34f });
        material.SetShaderParameter("snow_color", snowColor.SrgbToLinear());
        material.SetShaderParameter("snow_amount", kindIndex == 0 ? Mathf.Clamp(snowAmount, 0.0f, 1.0f) : 0.0f);
        material.SetShaderParameter("wet_amount", Mathf.Clamp(wetAmount, 0.0f, 1.0f));
    }

    private static void ApplyTerrainTextures(ShaderMaterial material, string textureId)
    {
        string main = string.IsNullOrWhiteSpace(textureId) ? "snow_02" : textureId;
        BindTexture(material, "albedo_tex", TexturePath(main, "diff"));
        BindTexture(material, "normal_tex", TexturePath(main, "nor"));
        material.SetShaderParameter("detail_reference", ReferenceLuma(main));

        if (main == "snow_02")
        {
            BindTexture(material, "secondary_tex", GroundRoot + "rock_albedo.jpg");
            BindTexture(material, "secondary_nor", "res://assets/nature/rocks/rock_face_02/textures/rock_face_02_nor_gl_2k.jpg");
            material.SetShaderParameter("secondary_reference", .278f);
            return;
        }
        string secondary = main switch { "clean_asphalt" => "clean_asphalt", "red_sand" => "bicolour_gravel", _ => "aerial_grass_rock" };
        BindTexture(material, "secondary_tex", main == "forest_ground_04" ? GroundRoot + "grass.webp" : TexturePath(secondary, "diff"));
        BindTexture(material, "secondary_nor", TexturePath(secondary, "nor"));
        material.SetShaderParameter(
            "secondary_reference",
            main == "forest_ground_04" ? .36f : secondary == "clean_asphalt" ? AsphaltReferenceLuma : GrassRockReferenceLuma);
    }

    /* ------------------------------------------------------------------ */
    /* DEM mountains                                                      */
    /* ------------------------------------------------------------------ */

    public static ShaderMaterial CreateMountainMaterial(
        Color tint, float snowAmount, Color rockColor, Color snowColor, string kind = "Alpine")
    {
        var material = new ShaderMaterial
        {
            ResourceName = $"DemMountain_{kind}_Spatial",
            Shader = MountainShader,
        };
        BindTexture(material, "detail_tex", GroundRoot + "rock_albedo.jpg");
        BindTexture(material, "detail_nor", "res://assets/nature/rocks/rock_face_02/textures/rock_face_02_nor_gl_2k.jpg");
        SetMountainStyle(material, tint, snowAmount, rockColor, snowColor, kind);
        return material;
    }

    public static ShaderMaterial CreateMountainMaterial(ThemeStyle style)
    {
        int mode = ThemeMode(style.Theme);
        string kind = ThemeKindName(style.Theme);
        Color rock = mode switch
        {
            1 => style.RockColor.Lerp(new Color("#6b6658"), 0.35f),
            2 => style.RockColor,
            _ => style.RockColor,
        };
        float snow = mode == 0 ? 0.82f : 0.0f;
        return CreateMountainMaterial(style.MountainColor, snow, rock, style.MountainSnow, kind);
    }

    public static void SetMountainStyle(ShaderMaterial material, ThemeStyle style)
    {
        if (material == null || style == null) return;
        int mode = ThemeMode(style.Theme);
        string kind = ThemeKindName(style.Theme);
        Color rock = mode == 1 ? style.RockColor.Lerp(new Color("#6b6658"), 0.35f) : style.RockColor;
        float snow = mode == 0 ? 0.82f : 0.0f;
        SetMountainStyle(material, style.MountainColor, snow, rock, style.MountainSnow, kind);
    }

    public static void SetMountainStyle(
        ShaderMaterial material, Color tint, float snowAmount, Color rockColor, Color snowColor, string kind = "Alpine")
    {
        if (material == null) return;
        int mode = ParseKindIndex(kind, "");
        material.SetShaderParameter("mountain_mode", (float)mode);
        material.SetShaderParameter("tint_color", tint.SrgbToLinear());
        material.SetShaderParameter("rock_color", rockColor.SrgbToLinear());
        material.SetShaderParameter("snow_color", snowColor.SrgbToLinear());
        material.SetShaderParameter("snow_amount", mode == 0 ? Mathf.Clamp(snowAmount, 0.0f, 1.0f) : 0.0f);
        material.SetShaderParameter("detail_scale", mode switch { 0 => 0.0105f, 1 => 0.0120f, 2 => 0.0135f, _ => 0.0110f });
        material.SetShaderParameter("normal_strength", mode switch { 0 => 0.74f, 1 => 0.68f, 2 => 0.92f, _ => 0.46f });
        material.SetShaderParameter("strata_weight", mode switch { 0 => 0.26f, 1 => 0.18f, 2 => 0.62f, _ => 0.15f });
        material.ResourceName = $"DemMountain_{kind}_Spatial";
    }

    /* ------------------------------------------------------------------ */
    /* Shared helpers                                                     */
    /* ------------------------------------------------------------------ */

    private static string TexturePath(string textureId, string kind)
    {
        string suffix = kind == "diff" ? "_diff_2k.jpg" : "_nor_gl_2k.jpg";
        return $"{GroundRoot}{textureId}{suffix}";
    }

    private static void BindTexture(ShaderMaterial material, string uniformName, string resPath)
    {
        Texture2D? texture = LoadTexture(resPath);
        if (texture != null) material.SetShaderParameter(uniformName, texture);
    }

    private static Texture2D? LoadTexture(string resPath)
    {
        if (TextureCache.TryGetValue(resPath, out Texture2D? cached)) return cached;
        Texture2D? texture = null;
        if (!RuntimeAssets.Exists(resPath))
        {
            GD.PushWarning($"[SurfaceMaterials] 贴图不存在: {resPath}");
            TextureCache[resPath] = null;
            return null;
        }
        try
        {
            byte[] bytes = RuntimeAssets.GetBytes(resPath);
            if (bytes != null && bytes.Length > 0)
            {
                var image = new Image();
                if ((resPath.EndsWith(".webp") ? image.LoadWebpFromBuffer(bytes) : image.LoadJpgFromBuffer(bytes)) == Error.Ok)
                {
                    image.GenerateMipmaps();
                    texture = ImageTexture.CreateFromImage(image);
                }
                else
                {
                    GD.PushWarning($"[SurfaceMaterials] JPG 解码失败: {resPath}");
                }
            }
        }
        catch (Exception ex)
        {
            GD.PushWarning($"[SurfaceMaterials] 贴图读取异常 {resPath}: {ex.Message}");
        }
        TextureCache[resPath] = texture;
        return texture;
    }

    private static Color Chroma(Color srgbTint)
    {
        Color linear = srgbTint.SrgbToLinear();
        float max = Mathf.Max(linear.R, Mathf.Max(linear.G, linear.B));
        if (max < 1e-4f) return Colors.White;
        float inv = 1.0f / max;
        return new Color(
            Mathf.Clamp(linear.R * inv, 0.0f, 1.35f),
            Mathf.Clamp(linear.G * inv, 0.0f, 1.35f),
            Mathf.Clamp(linear.B * inv, 0.0f, 1.35f),
            1.0f);
    }

    private static string GroundTextureId(TrackTheme theme) => theme switch
    {
        TrackTheme.Alpine => "snow_02",
        TrackTheme.Redwood => "forest_ground_04",
        TrackTheme.Dune => "red_sand",
        _ => "clean_asphalt",
    };

    private static float ReferenceLuma(string textureId) => textureId switch
    {
        "clean_asphalt" => AsphaltReferenceLuma,
        "forest_ground_04" => ForestReferenceLuma,
        "red_sand" => RedSandReferenceLuma,
        "snow_02" => SnowReferenceLuma,
        "aerial_grass_rock" => GrassRockReferenceLuma,
        _ => ForestReferenceLuma,
    };

    private static int GuessKindIndex(string textureId) => textureId switch
    {
        "snow_02" => 0,
        "forest_ground_04" => 1,
        "red_sand" => 2,
        "clean_asphalt" => 3,
        _ => 0,
    };

    private static float DefaultTerrainGain(int kind) => kind switch
    {
        0 => 0.50f,
        1 => 0.36f,
        2 => 0.50f,
        _ => 0.12f,
    };

    private static float DefaultTerrainTileScale(int kind) => kind switch
    {
        0 => 0.064f,
        1 => 0.058f,
        2 => 0.060f,
        _ => 0.080f,
    };

    private static int ThemeMode(TrackTheme theme) => theme switch
    {
        TrackTheme.Alpine => 0,
        TrackTheme.Redwood => 1,
        TrackTheme.Dune => 2,
        TrackTheme.City => 3,
        _ => 0,
    };

    private static string ThemeKindName(TrackTheme theme) => theme switch
    {
        TrackTheme.Alpine => "Alpine",
        TrackTheme.Redwood => "Redwood",
        TrackTheme.Dune => "Dune",
        TrackTheme.City => "City",
        _ => "Alpine",
    };

    private static int ParseKindIndex(string kind, string textureId)
    {
        if (!string.IsNullOrWhiteSpace(kind))
        {
            switch (kind.Trim().ToLowerInvariant())
            {
                case "0":
                case "alpine":
                case "endless":
                case "snow":
                    return 0;
                case "1":
                case "redwood":
                case "forest":
                    return 1;
                case "2":
                case "dune":
                case "sand":
                case "desert":
                    return 2;
                case "3":
                case "city":
                case "neon":
                    return 3;
            }
        }
        return GuessKindIndex(textureId);
    }

    /* ------------------------------------------------------------------ */
    /* Shaders                                                            */
    /* ------------------------------------------------------------------ */

    private const string SharedNoiseCode = """
float hash21(vec2 p) {
	vec3 p3 = fract(vec3(p.xyx) * 0.1031);
	p3 += dot(p3, p3.yzx + 33.33);
	return fract((p3.x + p3.y) * p3.z);
}

// Runtime ImageTexture instances do not carry an imported sRGB decode flag,
// so albedo JPEGs must be converted explicitly before lighting and ratios.
vec3 albedo_linear(vec3 srgb) {
	return mix(srgb / 12.92, pow((srgb + vec3(0.055)) / 1.055, vec3(2.4)), step(vec3(0.04045), srgb));
}

float vnoise(vec2 p) {
	vec2 i = floor(p);
	vec2 f = fract(p);
	vec2 u = f * f * (3.0 - 2.0 * f);
	float a = hash21(i);
	float b = hash21(i + vec2(1.0, 0.0));
	float c = hash21(i + vec2(0.0, 1.0));
	float d = hash21(i + vec2(1.0, 1.0));
	return mix(mix(a, b, u.x), mix(c, d, u.x), u.y);
}

float fbm3(vec2 p) {
	float sum = 0.0;
	float amp = 0.52;
	float norm = 0.0;
	mat2 rot = mat2(vec2(0.80, 0.60), vec2(-0.60, 0.80));
	for (int i = 0; i < 3; i++) {
		sum += amp * vnoise(p);
		norm += amp;
		p = rot * p * 2.04 + vec2(17.3, 9.1);
		amp *= 0.50;
	}
	return sum / max(norm, 0.001);
}
""";

    private const string ViewBasisVertexCode = """
v_world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
v_world_normal = normalize(MODEL_NORMAL_MATRIX * NORMAL);
v_color = COLOR.rgb;
v_uv = UV;
mat3 view_rot = mat3(VIEW_MATRIX);
v_view_x = view_rot * vec3(1.0, 0.0, 0.0);
v_view_y = view_rot * vec3(0.0, 1.0, 0.0);
v_view_z = view_rot * vec3(0.0, 0.0, 1.0);
""";

    private const string WorldNormalToViewCode = """
vec3 to_view_normal(vec3 world_n) {
	return normalize(world_n.x * v_view_x + world_n.y * v_view_y + world_n.z * v_view_z);
}
""";

    private const string RoadShaderCode = """
shader_type spatial;
render_mode cull_disabled, diffuse_burley, specular_schlick_ggx;

uniform sampler2D albedo_tex : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D normal_tex : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform vec3 accent_a = vec3(0.2, 0.65, 1.0);
uniform vec3 accent_b = vec3(1.0, 0.4, 0.65);
uniform vec3 dust_color = vec3(0.35, 0.16, 0.08);
uniform float roughness_value : hint_range(0.03, 1.0) = 0.72;
uniform float metallic_value : hint_range(0.0, 1.0) = 0.0;
uniform float wet_amount : hint_range(0.0, 1.0) = 0.0;
uniform float rain_activity : hint_range(0.0, 1.0) = 0.0;
uniform float snow_amount : hint_range(0.0, 1.0) = 0.0;
uniform float dust_amount : hint_range(0.0, 1.0) = 0.0;
uniform float night_amount : hint_range(0.0, 1.0) = 0.0;
uniform float brightness : hint_range(0.02, 0.5) = 0.082;
uniform bool hk_road_paint = false;
uniform sampler2D hk_tst : filter_linear_mipmap_anisotropic, repeat_disable;
uniform sampler2D hk_central : filter_linear_mipmap_anisotropic, repeat_disable;

varying vec3 v_world_pos;
varying vec3 v_world_normal;
varying vec3 v_view_x;
varying vec3 v_view_y;
varying vec3 v_view_z;
varying vec3 v_color;
varying vec2 v_uv;

""" + SharedNoiseCode + WorldNormalToViewCode + """

void vertex() {
""" + ViewBasisVertexCode + """
}

vec2 rain_ripple_layer(vec2 p, float scale, float seed) {
	vec2 q = p * scale + vec2(seed, seed * 1.73);
	vec2 cell = floor(q);
	vec2 f = fract(q) - 0.5;
	float rnd = hash21(cell + vec2(seed, 3.1));
	vec2 center = (vec2(hash21(cell + vec2(7.1, 1.3)), hash21(cell + vec2(2.7, 9.4))) - 0.5) * 0.42;
	float age = fract(TIME * (0.72 + rnd * 0.42) + rnd * 11.7);
	float radius = 0.045 + age * 0.40;
	vec2 d = f - center;
	float dist = length(d);
	float band = abs(dist - radius);
	float ring = sin((dist - radius) * 52.0) * exp(-band * 34.0) * smoothstep(0.14, 0.0, band);
	ring *= (1.0 - age) * (1.0 - age) * smoothstep(0.0, 0.10, age);
	return d / max(dist, 0.001) * ring;
}

void fragment() {
	vec3 wn = normalize(v_world_normal);
	vec2 p = v_world_pos.xz;
	float cam_dist = length(VERTEX);
	float near_f = 1.0 - smoothstep(18.0, 58.0, cam_dist);
	float lateral = clamp(v_uv.x, 0.0, 1.0);
	float along = max(v_uv.y, 0.0);
	float edge_f = smoothstep(0.30, 0.50, abs(lateral - 0.5));

	// Four worn wheel tracks: the asphalt is polished and slightly darker where
	// tyres run, with long streaks instead of uniform noise across the lanes.
	float track_a = exp(-pow((lateral - 0.155) / 0.040, 2.0));
	float track_b = exp(-pow((lateral - 0.365) / 0.038, 2.0));
	float track_c = exp(-pow((lateral - 0.635) / 0.038, 2.0));
	float track_d = exp(-pow((lateral - 0.845) / 0.040, 2.0));
	float wear = clamp(track_a + track_b + track_c + track_d, 0.0, 1.0);
	float streaks = vnoise(vec2(lateral * 54.0, along * 0.42 + 3.7));
	float long_fade = 1.0 - smoothstep(120.0, 310.0, cam_dist);

	// Two scales: broad weathered asphalt plus fine aggregate visible near the car.
	mat2 rot0 = mat2(vec2(0.80, 0.60), vec2(-0.60, 0.80));
	mat2 rot1 = mat2(vec2(0.60, -0.80), vec2(0.80, 0.60));
	vec2 uv0 = rot0 * p * 0.086;
	vec2 uv1 = rot1 * p * 0.43 + vec2(0.17, 0.31);
	vec3 t0 = albedo_linear(texture(albedo_tex, uv0).rgb);
	vec3 t1 = albedo_linear(texture(albedo_tex, uv1).rgb);
	vec3 tx = mix(t0, t1, 0.30 + 0.24 * near_f) / 0.0607;
	tx = clamp(tx, vec3(0.25), vec3(2.35));

	float macro = fbm3(p * 0.045 + vec2(3.1, 8.4));
	float meso = fbm3(p * 0.185 + vec2(11.7, 2.3));
	float patch = smoothstep(0.32, 0.72, macro);
	float speck = (hash21(floor(p * 15.0)) - 0.5) * near_f;
	float speck2 = (hash21(floor(p * 33.0) + vec2(5.0, 9.0)) - 0.5) * near_f;
	float grain = 0.79 + 0.34 * patch + 0.10 * (meso - 0.5)
		+ 0.18 * speck + 0.10 * speck2;
	grain *= 1.0 + (streaks - 0.5) * 0.14 * mix(0.35, 1.0, long_fade);

	vec3 albedo = v_color * tx * grain * brightness;
	if (abs(COLOR.a - 0.5) < 0.01) {
		float joint = abs(fract(along * (3.6 / 5.5) + 0.5) - 0.5) * 5.5;
		float cut = (1.0 - smoothstep(0.01, 0.035, joint)) * near_f;
		albedo = vec3(0.172, 0.175, 0.17) * mix(vec3(1.0), tx, 0.23) * grain * (1.0 - 0.62 * cut);
	}
	if (hk_road_paint) {
		vec2 tst_uv = (p - vec2(774.512, 1672.257)) / vec2(80.6394, 27.0577);
		vec2 central_uv = (p - vec2(-483.049, 2698.257)) / vec2(43.8773, 41.8538);
		float paint = 0.0;
		if (abs(v_world_pos.y - 3.73) < 1.5 && all(lessThan(abs(tst_uv - 0.5), vec2(0.5)))) {
			paint = texture(hk_tst, tst_uv).r;
		} else if (abs(v_world_pos.y - 5.55) < 1.5 && all(lessThan(abs(central_uv - 0.5), vec2(0.5)))) {
			paint = texture(hk_central, central_uv).r;
		}
		albedo = mix(albedo, vec3(0.69, 0.42, 0.050) * grain, 0.88 * paint * long_fade);
	}
	albedo *= 1.0 - wear * (0.11 + 0.05 * streaks);
	// Fine rumble grooves just inside both edge lines give the carriageway a
	// constructed, tactile shoulder without adding flat decals.
	float edge_band = smoothstep(0.435, 0.458, abs(lateral - 0.5)) * (1.0 - smoothstep(0.476, 0.492, abs(lateral - 0.5)));
	float rumble = (0.5 + 0.5 * sin(along * 8.9)) * edge_band * (1.0 - night_amount) * long_fade;
	albedo *= 1.0 - rumble * 0.13;

	// Sparse tar seams / repaired cracks, faded out with distance to avoid aliasing.
	float seam_n = vnoise(p * 0.47 + vec2(4.6, 1.9));
	float seam = smoothstep(0.028, 0.0, abs(seam_n - 0.5)) * near_f;
	albedo *= 1.0 - seam * 0.15;

	// Wet film and connected puddles: a continuous dielectric film darkens the
	// asphalt, while broad sheets collect in the wheel ruts and low spots. The
	// two layers have deliberately different roughness so SSR stays coherent
	// instead of breaking into glitter under the fine aggregate.
	float wetness = clamp(wet_amount, 0.0, 1.0);
	float puddle = 0.0;
	float film = 0.0;
	if (wet_amount > 0.0) {
		float puddle_n = fbm3(vec2(lateral * 3.8, along * 0.16) + vec2(21.0, 6.0));
		float puddle_n2 = fbm3(p * 0.044 + vec2(8.2, 13.1));
		float puddle_signal = puddle_n * 0.58 + puddle_n2 * 0.19 + wear * 0.15
			+ (streaks - 0.5) * 0.10 + 0.085;
		puddle = smoothstep(0.385, 0.545, puddle_signal) * wet_amount;
		film = wetness * (0.62 + 0.30 * smoothstep(0.32, 0.68, puddle_n2 * 0.5 + puddle_n * 0.5));
		albedo *= mix(1.0, 0.90, wetness * 0.72);
		albedo *= mix(1.0, 0.82, puddle * 0.90);
		albedo += (accent_a * 0.0025 + accent_b * 0.0015) * puddle * night_amount * (0.40 + 0.60 * meso);
	}

	float frost = 0.0;
	if (snow_amount > 0.0) {
		frost = smoothstep(0.59, 0.86, fbm3(p * 0.155 + vec2(4.0, 15.0))) * snow_amount;
		frost *= mix(0.28, 1.0, edge_f) * mix(1.0, 0.42, wear);
		vec3 frost_col = vec3(0.47, 0.53, 0.60) * (0.72 + 0.30 * clamp(tx.g, 0.4, 1.8));
		albedo = mix(albedo, frost_col, frost * 0.64);
	}

	float dust = 0.0;
	if (dust_amount > 0.0) {
		dust = smoothstep(0.54, 0.82, fbm3(p * 0.135 + vec2(15.0, 2.0))) * dust_amount;
		dust *= mix(0.18, 1.0, edge_f) * mix(1.0, 0.48, wear);
		vec3 dust_albedo = dust_color * (0.32 + 0.25 * clamp(tx.r, 0.4, 1.8));
		albedo = mix(albedo, dust_albedo, dust * 0.58);
	}

	vec3 nm0 = texture(normal_tex, uv0).xyz * 2.0 - 1.0;
	vec3 nm1 = texture(normal_tex, uv1).xyz * 2.0 - 1.0;
	vec2 nxy = nm0.xy * 0.48 + nm1.xy * 0.36;
	float smooth_water = clamp(film, 0.0, 1.0);
	nxy *= mix(0.40, 1.0, near_f) * mix(0.72, 0.16, smooth_water);
	nxy *= mix(1.0, 0.22, puddle);
	// Slow, low-amplitude surface undulation gives standing water a slight live
	// distortion without the high-frequency sparkle of the asphalt normal map.
	vec2 water_wave = vec2(
		vnoise(vec2(lateral * 10.0 + along * 0.11, along * 0.21) + vec2(3.0, 8.0)),
		vnoise(vec2(lateral * 9.0 - along * 0.08, along * 0.18) + vec2(13.0, 2.0))
	) - 0.5;
	nxy += water_wave * mix(0.006, 0.026, puddle);
	if (rain_activity > 0.0 && wet_amount > 0.0) {
		vec2 ripples = rain_ripple_layer(p, 1.75, 2.0) + rain_ripple_layer(p + vec2(3.7, 1.9), 2.65, 7.0) * 0.72;
		nxy += ripples * puddle * rain_activity * 0.100;
	}
	vec3 tangent = normalize(vec3(1.0, 0.0, 0.0) - wn * wn.x + vec3(0.0001, 0.0, 0.0));
	vec3 bitangent = normalize(cross(tangent, wn));
	vec3 aggregate = vec3(speck * 0.15, 0.0, speck2 * 0.13) * mix(0.035, 1.0, 1.0 - smooth_water) * mix(1.0, 0.18, puddle);
	vec3 wn_pert = normalize(wn + tangent * nxy.x + bitangent * nxy.y + aggregate);
	NORMAL = to_view_normal(wn_pert);

	float dry_rough = roughness_value + (macro - 0.5) * 0.10 + (meso - 0.5) * 0.050;
	float film_rough = 0.120 - wear * 0.028 * (0.65 + 0.35 * streaks) + (streaks - 0.5) * 0.036;
	float roughness = mix(dry_rough, film_rough, clamp(wetness * 0.94, 0.0, 0.94));
	float puddle_rough = 0.040 + (0.50 - meso) * 0.014 - wear * 0.008;
	roughness = mix(roughness, puddle_rough, puddle * 0.96);
	roughness -= wear * 0.035 * wetness * (1.0 - puddle);
	roughness = mix(roughness, 0.58, frost * 0.42);
	roughness = mix(roughness, 0.93, dust * 0.64);

	ALBEDO = max(albedo, vec3(0.0));
	ROUGHNESS = clamp(roughness, 0.038, 0.985);
	METALLIC = 0.0;
	SPECULAR = clamp(mix(0.30, 0.72, wetness) + film * 0.10 + puddle * 0.10, 0.0, 0.95);
}
""";

    private const string TerrainShaderCode = """
shader_type spatial;
render_mode cull_disabled, diffuse_burley, specular_schlick_ggx;

uniform sampler2D albedo_tex : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D normal_tex : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D secondary_tex : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D secondary_nor : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform vec3 terrain_tint_chroma = vec3(1.0);
uniform vec3 snow_color = vec3(0.8, 0.85, 0.9);
uniform float terrain_kind : hint_range(0.0, 3.0) = 0.0;
uniform float roughness_value : hint_range(0.03, 1.0) = 0.88;
uniform float terrain_gain : hint_range(0.02, 1.5) = 0.78;
uniform float tile_scale : hint_range(0.01, 0.4) = 0.064;
uniform float detail_reference : hint_range(0.02, 1.0) = 0.3776;
uniform float secondary_reference : hint_range(0.02, 1.0) = 0.1228;
uniform float snow_amount : hint_range(0.0, 1.0) = 0.0;
uniform float wet_amount : hint_range(0.0, 1.0) = 0.0;
uniform float tint_mix : hint_range(0.0, 1.0) = 0.28;

varying vec3 v_world_pos;
varying vec3 v_world_normal;
varying vec3 v_view_x;
varying vec3 v_view_y;
varying vec3 v_view_z;
varying vec3 v_color;
varying vec2 v_uv;

""" + SharedNoiseCode + WorldNormalToViewCode + """

void vertex() {
""" + ViewBasisVertexCode + """
}

void fragment() {
	vec3 wn = normalize(v_world_normal);
	vec2 p = v_world_pos.xz;
	float cam_dist = length(VERTEX);
	float near_f = 1.0 - smoothstep(45.0, 150.0, cam_dist);

	mat2 rot0 = mat2(vec2(0.80, 0.60), vec2(-0.60, 0.80));
	mat2 rot1 = mat2(vec2(0.60, -0.80), vec2(0.80, 0.60));
	vec2 uv0 = rot0 * p * tile_scale;
	vec2 uv1 = rot1 * p * tile_scale * 2.37 + vec2(0.27, 0.61);
	vec3 t0 = albedo_linear(texture(albedo_tex, uv0).rgb);
	vec3 t1 = albedo_linear(texture(albedo_tex, uv1).rgb);
	vec3 main_col = (t0 * 0.62 + t1 * 0.38) / max(detail_reference, 0.01);
	main_col = clamp(main_col, vec3(0.22), vec3(2.45));
	float main_luma = dot(main_col, vec3(0.2126, 0.7152, 0.0722));
	main_col = mix(vec3(main_luma), main_col, 0.72);

	vec2 suv0 = rot1 * p * tile_scale * 0.53 + vec2(0.13, 0.41);
	vec2 suv1 = rot0 * p * tile_scale * 1.31 + vec2(0.67, 0.23);
	vec3 s0 = albedo_linear(texture(secondary_tex, suv0).rgb);
	vec3 s1 = albedo_linear(texture(secondary_tex, suv1).rgb);
	vec3 sec_col = (s0 * 0.62 + s1 * 0.38) / max(secondary_reference, 0.01);
	sec_col = clamp(sec_col, vec3(0.20), vec3(2.60));
	float sec_luma = dot(sec_col, vec3(0.2126, 0.7152, 0.0722));

	vec3 base_color = mix(v_color, v_color * terrain_tint_chroma * 1.12, tint_mix);
	float macro = fbm3(p * 0.017 + vec2(2.7, 8.1));
	float meso = fbm3(p * 0.072 + vec2(19.1, 4.3));
	float fine = vnoise(p * 0.52 + vec2(4.3, 9.7));

	float ridge = 0.0;
	vec3 albedo;
	float snow_mix = 0.0;
	float puddle = 0.0;
	float micro_normal = 0.0;

	if (terrain_kind < 0.5) {
		// Alpine snowfield with exposed rock shelves and wind-scoured patches.
		vec3 snow_base = base_color * main_col * terrain_gain * (0.78 + 0.38 * meso + 0.14 * (fine - 0.5));
        float relief = 1.0 - abs(wn.y);
        float strata = v_world_pos.y + dot(p,vec2(.12,-.08)) + 2.3*meso;
        float fracture = abs(sin(strata*1.13 + fine*.74));
        float face = smoothstep(.17,.39,relief + .15*(meso-.5) + .055*(fine-.5) + .055*(fracture-.5) + .07*(.95-sec_luma));
        float bedding = .68 + .40*fracture + .27*macro;
        vec3 rock = vec3(.15,.168,.19)*bedding*clamp(sec_luma,.34,1.8);
        snow_mix = snow_amount * (1.0-face);
        vec3 cap = snow_color * (.42 + .16*clamp(main_col.g,.55,1.45)) * (.86 + .20*fine);
        albedo = mix(mix(snow_base,cap,snow_amount*.74),rock,face);
        micro_normal = .32+1.8*face;
	} else if (terrain_kind < 1.5) {
		// Redwood forest floor: leaf litter, damp soil, moss and rock flecks.
		vec3 floor_col = base_color * main_col * terrain_gain;
		floor_col *= 0.82 + 0.36 * macro + 0.10 * (fine - 0.5);
		float moss = smoothstep(0.40, 0.72, meso * 0.58 + macro * 0.42);
		vec3 moss_col = vec3(0.082, 0.128, 0.045) * clamp(0.45 + sec_luma * 0.70, 0.38, 1.7);
		float blade = clamp(sec_luma,.46,1.36);
        vec3 meadow = mix(vec3(.027,.053,.016),vec3(.108,.142,.047),smoothstep(.28,.72,macro)) * (.23+.77*blade);
        float cover = smoothstep(.24,.64,macro*.56+meso*.34+fine*.10) * smoothstep(.64,.98,wn.y);
        albedo = mix(mix(floor_col,moss_col,.32*moss),meadow,.52+.44*cover) * (.76+.43*meso);
		float leaf = smoothstep(0.58, 0.82, fbm3(p * 0.21 + vec2(7.0, 2.0)));
		albedo *= 1.0 - leaf * 0.18;
		micro_normal = 0.75;
	} else if (terrain_kind < 2.5) {
		// Dune sand: wind ripples, warm mineral variation and soft crests.
		vec3 sand = base_color * main_col * terrain_gain;
		sand *= 0.84 + 0.31 * macro + 0.10 * (fine - 0.5);
		float sec_mix = smoothstep(0.42, 0.74, meso);
		vec3 mineral = sand * (0.58 + 0.48 * sec_luma) * vec3(1.08, 0.97, 0.86);
		float gravel = smoothstep(.36,.73,meso*.69+fine*.31)*near_f;
        sand = mix(sand, mineral, .24*sec_mix+.64*gravel);
        sand *= 1.0 + gravel * (clamp(sec_luma,.24,1.72)-1.0)*.48;
		float warp = fbm3(p * 0.041 + vec2(5.2, 2.6));
		float phase = (p.x * 0.92 + p.y * 0.38) + warp * 5.4;
		float ripple = sin(phase * 2.15 + meso * 2.0);
		float ripple_mask = (0.35 + 0.65 * smoothstep(0.28, 0.72, macro)) * mix(0.36, 1.0, near_f);
		sand *= 1.0 + ripple * 0.050 * ripple_mask;
		float strata = v_world_pos.y + dot(p,vec2(.065,-.018)) + 3.2*meso+1.5*fine;
        float seam = smoothstep(.15,.68,abs(sin(strata*1.6+.45*fine)));
        float cliff = smoothstep(.023,.22,1.0-abs(wn.y)+.11*(meso-.5));
        vec3 ochre = mix(vec3(.135,.048,.023),vec3(.30,.133,.064),macro);
        albedo = mix(sand, ochre*(.76+.18*seam+.24*(fine-.5))*clamp(.25+.69*sec_luma,.47,1.42),cliff*.72);
		// Grade the sand and shoulders together, fading into the sunlit far mesas.
        float foreground = 1.0 - smoothstep(68.0, 205.0, cam_dist);
        albedo *= mix(vec3(1.0), vec3(.72,.565,.50), foreground);
        ridge = cos(phase * 2.15 + meso * 2.0) * 0.11 * ripple_mask;
		micro_normal = .62 + gravel*.8;
	} else {
		// Neon wet ground: fine asphalt grain, concrete seams and mirror puddles.
		vec3 wet_base = base_color * main_col * terrain_gain;
		wet_base *= 0.78 + 0.35 * macro + 0.12 * (fine - 0.5);
		float seam = smoothstep(0.038, 0.0, abs(vnoise(p * 0.20 + vec2(3.0, 7.0)) - 0.5)) * near_f;
		wet_base *= 1.0 - seam * 0.35;
		puddle = smoothstep(0.46, 0.69, fbm3(p * 0.034 + vec2(31.0, 8.0))) * wet_amount;
		wet_base *= mix(1.0, 0.58, puddle * 0.92);
		albedo = wet_base;
		micro_normal = 0.70;
	}

	// Global irregular snow dusting (mainly useful on alpine roadside shelves).
	if (terrain_kind > 0.5 && snow_amount > 0.01) {
		float dust_snow = smoothstep(0.60, 0.84, snow_amount + (macro - 0.5) * 0.52) * 0.82;
		vec3 snow_cap = snow_color * (0.68 + 0.22 * clamp(main_col.g, 0.55, 1.4));
		albedo = mix(albedo, snow_cap, dust_snow);
		snow_mix = max(snow_mix, dust_snow);
	}

	// Shared multi-scale normal mapping in world X/Z space.
	vec3 nm0 = texture(normal_tex, uv0).xyz * 2.0 - 1.0;
	vec3 nm1 = texture(normal_tex, uv1).xyz * 2.0 - 1.0;
	vec3 sn0 = texture(secondary_nor, suv0).xyz * 2.0 - 1.0;
	vec3 sn1 = texture(secondary_nor, suv1).xyz * 2.0 - 1.0;
	vec2 nxy = nm0.xy * 0.72 + nm1.xy * 0.56 + (sn0.xy * 0.26 + sn1.xy * 0.18) * micro_normal;
	nxy *= mix(0.52, 1.0, near_f) * 0.90;

	vec3 tangent = normalize(vec3(1.0, 0.0, 0.0) - wn * wn.x + vec3(0.0001, 0.0, 0.0));
	vec3 bitangent = normalize(cross(tangent, wn));
	vec3 wn_pert = normalize(wn + tangent * (nxy.x + ridge) + bitangent * nxy.y);
	NORMAL = to_view_normal(wn_pert);

	float roughness = roughness_value;
	if (terrain_kind >= 2.5) {
		roughness = mix(roughness_value, 0.032, puddle * 0.95);
		roughness = mix(roughness, roughness * 0.86, wet_amount * (1.0 - puddle) * 0.55);
	} else if (terrain_kind < 0.5) {
		roughness = mix(roughness_value, 0.58, snow_mix * 0.75);
	} else if (terrain_kind < 1.5) {
		roughness = mix(roughness_value, 0.68, 0.28 + 0.25 * macro);
	}

	ALBEDO = max(albedo, vec3(0.0));
	ROUGHNESS = clamp(roughness, 0.025, 0.985);
	METALLIC = terrain_kind >= 2.5 ? clamp(0.05 + puddle * 0.22, 0.0, 0.40) : 0.0;
	SPECULAR = 0.42 + puddle * 0.38;
}
""";

    private const string MountainShaderCode = """
shader_type spatial;
render_mode cull_disabled, diffuse_burley, specular_schlick_ggx;

uniform sampler2D detail_tex : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D detail_nor : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform vec3 tint_color = vec3(0.14, 0.18, 0.24);
uniform vec3 rock_color = vec3(0.08, 0.09, 0.11);
uniform vec3 snow_color = vec3(0.82, 0.86, 0.90);
uniform float snow_amount : hint_range(0.0, 1.0) = 0.82;
uniform float mountain_mode : hint_range(0.0, 3.0) = 0.0;
uniform float detail_scale : hint_range(0.001, 0.05) = 0.0105;
uniform float normal_strength : hint_range(0.0, 2.0) = 0.74;
uniform vec3 range_weights = vec3(0.0);
uniform float strata_weight : hint_range(0.0, 1.5) = 0.26;

varying vec3 v_world_pos;
varying vec3 v_world_normal;
varying vec3 v_view_x;
varying vec3 v_view_y;
varying vec3 v_view_z;
varying vec3 v_color;
varying vec2 v_uv;
varying float v_local_height;

""" + SharedNoiseCode + WorldNormalToViewCode + """

void vertex() {
	v_local_height = VERTEX.y;
""" + ViewBasisVertexCode + """
}

vec3 triplanar_normal(vec3 p, vec3 bw, float scale) {
	vec3 nx = texture(detail_nor, p.zy * scale).xyz * 2.0 - 1.0;
	vec3 ny = texture(detail_nor, p.xz * scale).xyz * 2.0 - 1.0;
	vec3 nz = texture(detail_nor, p.xy * scale).xyz * 2.0 - 1.0;
	vec3 bump = vec3(0.0);
	bump += bw.x * vec3(0.0, nx.y, nx.x);
	bump += bw.y * vec3(ny.x, 0.0, ny.y);
	bump += bw.z * vec3(nz.x, nz.y, 0.0);
	return bump;
}

void fragment() {
	vec3 wn = normalize(v_world_normal);
	vec3 p = v_world_pos;
	float h01 = clamp(v_local_height, 0.0, 1.0);
	float cam_dist = length(VERTEX);
	float far_f = smoothstep(1800.0, 5600.0, cam_dist);
	float detail_fade = 1.0 - far_f * 0.26;

	vec3 bw = pow(abs(wn), vec3(4.0));
	bw /= max(bw.x + bw.y + bw.z, 0.0001);

	vec3 dX = albedo_linear(texture(detail_tex, p.zy * detail_scale).rgb);
	vec3 dY = albedo_linear(texture(detail_tex, p.xz * detail_scale).rgb);
	vec3 dZ = albedo_linear(texture(detail_tex, p.xy * detail_scale).rgb);
	vec3 dcol = dX * bw.x + dY * bw.y + dZ * bw.z;
	float dl = dot(dcol, vec3(0.2126, 0.7152, 0.0722)) / 0.1074;
	float det = clamp(mix(1.0, dl, 0.94 * detail_fade), 0.36, 2.25);

	// Very large-scale weathering plus medium-scale erosion albedo variation.
	float n1 = fbm3(p.xz * 0.0042 + p.y * vec2(0.0022, 0.0014) + vec2(2.1, 7.3));
	float n2 = fbm3(p.xz * 0.0150 + p.y * vec2(0.0060, 0.0030) + vec2(19.4, 4.8));

	float strata_arg = p.y * 0.063 + n1 * 13.0 + n2 * 5.0 + p.x * 0.019 - p.z * 0.027;
	float strata_sin = sin(strata_arg);
	float strata01 = mountain_mode < 1.5 ? mix(n1, n2, 0.68) : 0.5 + 0.5 * strata_sin;
	float strata_fine = 0.5 + 0.5 * sin(strata_arg * 2.07 + n2 * 2.2);
	float crevice = smoothstep(0.52, 0.78, n2) * 0.42 + smoothstep(0.55, 0.82, strata_fine) * 0.26;
	float slope = clamp(1.0 - wn.y, 0.0, 1.0);

	vec3 rock_mix = mix(rock_color, tint_color, clamp(0.30 + 0.46 * n1 + 0.18 * n2 + 0.16 * slope, 0.0, 1.0));
	float rock_det = (0.66 + 0.52 * strata01) * (0.72 + 0.50 * det) * (1.0 - 0.23 * crevice);
	vec3 rock_albedo = rock_mix * rock_det;

	vec3 albedo;
	float snow_mix = 0.0;
	float cos_strata = mountain_mode < 1.5 ? (n2 - n1) : cos(strata_arg);

	if (mountain_mode < 0.5) {
		// Alpine: DEM snow distribution drives real snow gullies, with steep
		// wind-scoured rock walls breaking through the snow cap.
		float dem_l = dot(v_color, vec3(0.2126, 0.7152, 0.0722));
		float dem_snow = smoothstep(0.27, 0.58, dem_l);
		float alt = smoothstep(0.15, 0.76, h01 + (n1 - 0.5) * 0.23);
		float flatness = smoothstep(0.42, 0.91, wn.y + (n2 - 0.5) * 0.21);
		float cap = smoothstep(0.035, 0.22, h01);
		float sn = snow_amount * cap * flatness * (0.30 + 0.95 * alt) * (0.26 + 0.94 * dem_snow);
		sn = sn * (0.72 + 0.55 * n2) + smoothstep(0.72, 0.93, alt) * dem_snow * snow_amount * 0.27;
		float snowline = smoothstep(0.32, 0.74, h01 + 0.38 * (n1 - 0.5) + 0.15 * (n2 - 0.5));
        snow_mix = clamp(max(sn, snowline * (0.10 + 0.90 * flatness) * snow_amount), 0.0, 0.96);

		vec3 snow_alb = snow_color * (0.48 + 0.22 * clamp(det, 0.55, 1.50)) * (0.86 + 0.18 * n2);
		albedo = mix(rock_albedo * 0.63, snow_alb * 1.21, smoothstep(0.17, 0.79, snow_mix));
	} else if (mountain_mode < 1.5) {
		// Redwood: forested lower slopes, exposed grey-brown rock along ridges.
		vec3 forest_rock = (rock_mix * 1.28 + vec3(0.018, 0.022, 0.016)) * rock_det;
		vec3 foliage = vec3(0.028, 0.052, 0.022) * (0.72 + 0.58 * det) * (0.80 + 0.36 * n2);
		float veg = smoothstep(0.24, 0.72, wn.y + (n2 - 0.5) * 0.35) * smoothstep(0.03, 0.20, h01);
		albedo = mix(forest_rock, foliage, veg * 0.68) * (1.0 - 0.13 * crevice);
	} else if (mountain_mode < 2.5) {
		// Dune canyon: warm sandstone strata and pale wind-scoured ledges.
		vec3 warm_band = tint_color * vec3(1.32,1.19,1.07);
		float band = smoothstep(0.24, 0.80, strata01 * 0.72 + n2 * 0.28);
		vec3 canyon = mix(rock_mix, warm_band, band * 0.50);
		canyon *= (0.72 + 0.48 * det) * (0.76 + 0.30 * strata01) * (1.0 - 0.16 * crevice);
		albedo = canyon * vec3(1.04,1.21,1.33) * mix(1.0,0.81,far_f);
	} else {
		// Night city backdrop (rarely used): deep indigo stone.
		vec3 city_rock = mix(rock_color, tint_color, clamp(0.35 + 0.45 * n1, 0.0, 1.0));
		albedo = city_rock * 0.62 * (0.70 + 0.48 * det) * (1.0 - 0.22 * crevice);
	}

	// Blend the zero-elevation mesh skirt into the surrounding ground colour.
	float skirt = 1.0 - smoothstep(0.0, 0.075, h01);
	vec3 skirt_color = tint_color * (0.74 + 0.34 * det);
	albedo = mix(albedo, skirt_color, skirt * 0.76);
    // The distant silhouette must not inherit the palette of a different chapter.
    if (dot(range_weights,vec3(1.0)) > 0.5) {
        vec3 fir = mix(vec3(.032,.068,.046),vec3(.106,.119,.12),smoothstep(.25,.73,slope+.25*n2));
        vec3 sandstone = mix(vec3(.13,.045,.026),vec3(.29,.115,.06),n1*.56+n2*.44);
        albedo = albedo*range_weights.x + (fir*range_weights.y + sandstone*range_weights.z)*rock_det;
        snow_mix *= range_weights.x;
    }
    // Air perspective separates the near spur from the distant range.
    float haze = smoothstep(950.0, 7500.0, cam_dist) * 0.28;
    vec3 air = mix(vec3(.33,.44,.59),vec3(.21,.096,.069),max(step(1.5,mountain_mode),range_weights.z));
    albedo = mix(albedo,air,haze);

	vec3 bump = triplanar_normal(p, bw, detail_scale * 2.15);
	float strata_tilt = cos_strata * strata_weight;
	bump += vec3(strata_tilt * 0.42, 0.0, -strata_tilt * 0.20);
	float ns = normal_strength * mix(1.0, 0.46, snow_mix) * (1.0 - 0.8 * far_f);
	vec3 wn_pert = normalize(wn + bump * ns);
	NORMAL = to_view_normal(wn_pert);

	ALBEDO = max(albedo, vec3(0.0));
	ROUGHNESS = clamp(mix(0.90, 0.58, snow_mix), 0.35, 0.985);
	METALLIC = 0.0;
	SPECULAR = mix(0.34, 0.52, snow_mix);
}
""";
}
