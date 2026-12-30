using Godot;
using System.IO;

namespace ApexOverflowNative;

/// <summary>
/// Native sky for Apex Overflow.
///
/// The base layers are four CC0 Poly Haven "Pure Sky" 4K Radiance panoramas
/// (clear, sunset, overcast, night), aligned to the active directional sun and
/// blended continuously by ThemeStyle / WeatherPreset. The sky shader keeps the
/// photographed cloud micro-detail while re-lighting the composition toward the
/// active biome palette, sun halo, horizon scattering, stars and wet neon haze.
///
/// Keep Environment.FogSkyAffect low (0.025): Godot applies sky fog in linear
/// HDR, so the previous 0.28 value washed the zenith into a flat pastel sheet.
/// </summary>
public sealed class SkyAtmosphere
{
    public const float RecommendedFogSkyAffect = 0.025f;

    private const string ClearFile = "kloofendal_48d_partly_cloudy_puresky_4k.hdr";
    private const string SunsetFile = "qwantani_sunset_puresky_4k.hdr";
    private const string OvercastFile = "kloofendal_overcast_puresky_4k.hdr";
    private const string NightFile = "qwantani_night_puresky_4k.hdr";

    // Built-in sun / moon azimuths of the four Pure Sky panoramas (radians).
    private const float ClearBaseAzimuth = 0.598f;
    private const float SunsetBaseAzimuth = 0.628f;
    private const float OvercastBaseAzimuth = 0.511f;
    private const float NightBaseAzimuth = 0.836f;

    private static Texture2D[]? _cachedPanoramas;

    public ShaderMaterial Material { get; }
    public Sky Sky { get; }
    public WeatherPreset? CurrentPreset { get; private set; }

    private Vector3 _sunDirection = new(-0.20f, 0.80f, 0.52f);

    private readonly bool _harbourNight;
    private static Texture2D? _harbourPanorama;

    public SkyAtmosphere(bool harbourNight = false)
    {
        _harbourNight = harbourNight;
        if (harbourNight)
        {
            _harbourPanorama ??= LoadPanorama(NightFile, 2048) ?? CreateFallbackPanorama(3);
            Material = new ShaderMaterial { Shader = new Shader { Code = HarbourSky } };
            Material.SetShaderParameter("panorama", _harbourPanorama);
            Sky = new Sky { SkyMaterial = Material, RadianceSize = Sky.RadianceSizeEnum.Size128,
                ProcessMode = Sky.ProcessModeEnum.Incremental };
            return;
        }
        Texture2D[] panoramas = GetOrLoadPanoramas();
        var shader = new Shader { Code = SkyShaderCode };
        Material = new ShaderMaterial
        {
            ResourceName = "ApexSkyMaterial4K",
            Shader = shader,
        };
        Material.SetShaderParameter("sky_clear", panoramas[0]);
        Material.SetShaderParameter("sky_sunset", panoramas[1]);
        Material.SetShaderParameter("sky_overcast", panoramas[2]);
        Material.SetShaderParameter("sky_night", panoramas[3]);

        Sky = new Sky
        {
            ResourceName = "ApexSky4K",
            SkyMaterial = Material,
            ProcessMode = Sky.ProcessModeEnum.Incremental,
            RadianceSize = Sky.RadianceSizeEnum.Size512,
        };
    }

    public Vector3 SunDirection => _sunDirection;

    public void AttachToEnvironment(Godot.Environment env, ThemeStyle style)
    {
        env.Sky = Sky;
        env.FogSkyAffect = RecommendedFogSkyAffect;
        Apply(style, style.AccentA, style.AccentB);
    }

    public void Apply(ThemeStyle style, Color? accentA = null, Color? accentB = null, WeatherPreset? weather = null)
    {
        Color a = accentA ?? style.AccentA;
        Color b = accentB ?? style.AccentB;
        CurrentPreset = weather;

        Basis lightBasis = Basis.FromEuler(new Vector3(
            Mathf.DegToRad(style.SunPitchDeg),
            Mathf.DegToRad(style.SunYawDeg),
            0f));
        _sunDirection = lightBasis.Z.Normalized();
        if (_sunDirection.LengthSquared() < 0.5f) _sunDirection = Vector3.Up;
        float sunAzimuth = Mathf.Atan2(_sunDirection.Z, _sunDirection.X);
        if (_harbourNight)
        {
            Material.SetShaderParameter("rotation_offset", NightBaseAzimuth - sunAzimuth);
            Material.SetShaderParameter("cloud", weather?.LargeCloudCover ?? 0.26f);
            return;
        }


        // All drivers below are continuous functions of ThemeStyle, so endless
        // theme blends crossfade panoramas, grade and atmosphere without a pop.
        float horizonLum = Luminance(style.SkyHorizon);
        float night = 1f - SmoothStep01(0.22f, 0.42f, horizonLum);
        float warm = Mathf.Clamp((style.SkyHorizon.R - style.SkyHorizon.B) * 1.55f, 0f, 1f);
        float heat = Mathf.Clamp((style.SkyHorizon.R - style.SkyHorizon.G) * 3.8f, 0f, 1f);
        float warmAmount = Mathf.Clamp(warm * 1.55f, 0f, 1f);
        float warmLevel = SmoothStep01(0.14f, 0.42f, warm);
        float duneMix = SmoothStep01(0.55f, 0.80f, heat);
        float fogT = SmoothStep01(0.00016f, 0.00110f, style.FogDensity);
        float wet = Mathf.Clamp((0.46f - style.Roughness) / 0.28f, 0f, 1f);
        float weatherRain = Mathf.Clamp(weather?.Rain ?? 0f, 0f, 1f);
        float rain = weatherRain * wet;
        float haze = Mathf.Clamp(weather?.Haze ?? (fogT * 0.65f + 0.16f), 0f, 1f);

        float sunsetMix = Mathf.Clamp((warm - 0.12f) * 1.72f, 0f, 1f) * (1f - night);
        float overcastBase = Mathf.Clamp(0.02f + fogT * 0.12f + haze * 0.10f + rain * 0.25f, 0f, 0.75f);
        float nightStorm = night * Mathf.Clamp(
            rain * 0.55f + Mathf.Max(0f, (weather?.LargeCloudCover ?? 0.40f) - 0.30f) * 0.22f,
            0f,
            0.42f);
        float overcastDay = (1f - night) * overcastBase * (1f - 0.45f * sunsetMix);
        float wNight = night - nightStorm;
        float wOvercast = overcastDay + nightStorm;
        float wSunset = sunsetMix;
        float wClear = (1f - night) * (1f - sunsetMix) * (1f - 0.55f * overcastDay);
        float wTotal = Mathf.Max(wClear + wSunset + wOvercast + wNight, 0.0001f);
        Vector4 weights = new(wClear / wTotal, wSunset / wTotal, wOvercast / wTotal, wNight / wTotal);

        Vector3 gradeClear = new Vector3(0.72f, 0.86f, 1.02f).Lerp(
            new Vector3(0.54f, 0.78f, 0.92f).Lerp(new Vector3(0.58f, 0.46f, 0.58f), duneMix),
            warmAmount);
        Vector3 gradeSunset = new Vector3(0.82f, 0.46f, 0.29f).Lerp(new Vector3(0.098f, 0.080f, 0.116f), duneMix);
        Vector3 gradeOvercast = new Vector3(0.20f, 0.24f, 0.30f).Lerp(new Vector3(0.035f, 0.048f, 0.085f), night);
        Vector3 gradeNight = new(0.085f, 0.108f, 0.175f);

        float sunsetBoost = Mathf.Clamp(weather?.SunsetWarmth ?? 0f, 0f, 0.4f);
        float paletteDay = Mathf.Lerp(0.08f, Mathf.Lerp(0.40f, 0.14f, duneMix) + sunsetBoost * 0.08f, warmLevel);
        float paletteMix = Mathf.Clamp(Mathf.Lerp(paletteDay, 0.16f, night), 0f, 0.92f);
        float topDeepen = Mathf.Lerp(Mathf.Lerp(0.38f, Mathf.Lerp(0.38f, 0.44f, duneMix), warmAmount), 0.10f, night);
        float horizonGlow = Mathf.Clamp(
            Mathf.Lerp(Mathf.Lerp(0.68f, Mathf.Lerp(0.72f, 0.78f, duneMix) + haze * 0.18f, warmAmount), 0.52f, night),
            0.40f,
            1.05f);
        float rayStrength = Mathf.Lerp(
            Mathf.Lerp(0.22f, Mathf.Lerp(0.52f, 0.58f, duneMix), warmAmount),
            0.10f,
            night);
        rayStrength *= 1f - 0.32f * Mathf.Clamp(weather?.LargeCloudCover ?? 0.35f, 0f, 1f);
        float exposureScale = Mathf.Lerp(1.0f, 0.92f, night);
        float sunEnergy = Mathf.Clamp(
            style.SunEnergy / 1.65f * (weather?.SunEnergyScale ?? 1f),
            0.22f,
            1.5f);
        float shaderWarmth = Mathf.Lerp(0f, Mathf.Lerp(0.16f, 0.10f, duneMix), warmAmount) + sunsetBoost * 0.4f;
        float starStrength = Mathf.Clamp((night - 0.55f) * 0.55f, 0f, 0.24f);

        Vector4 rotations = new(
            ClearBaseAzimuth - sunAzimuth,
            SunsetBaseAzimuth - sunAzimuth,
            OvercastBaseAzimuth - sunAzimuth,
            NightBaseAzimuth - sunAzimuth);

        Material.SetShaderParameter("weights", weights);
        Material.SetShaderParameter("rotations", rotations);
        Material.SetShaderParameter("grade_clear", gradeClear);
        Material.SetShaderParameter("grade_sunset", gradeSunset);
        Material.SetShaderParameter("grade_overcast", gradeOvercast);
        Material.SetShaderParameter("grade_night", gradeNight);
        Material.SetShaderParameter("sky_top_color", style.SkyTop.SrgbToLinear());
        Material.SetShaderParameter("sky_horizon_color", style.SkyHorizon.SrgbToLinear());
        Material.SetShaderParameter("sun_color", style.SunColor.SrgbToLinear());
        Material.SetShaderParameter("accent_a", a.SrgbToLinear());
        Material.SetShaderParameter("accent_b", b.SrgbToLinear());
        Material.SetShaderParameter("sun_dir", _sunDirection);
        Material.SetShaderParameter("night", night);
        Material.SetShaderParameter("wet", wet);
        Material.SetShaderParameter("rain", rain);
        Material.SetShaderParameter("sun_energy", sunEnergy);
        Material.SetShaderParameter("horizon_glow", horizonGlow);
        Material.SetShaderParameter("sunset_warmth", shaderWarmth);
        Material.SetShaderParameter("star_strength", starStrength);
        Material.SetShaderParameter("top_deepen", topDeepen);
        Material.SetShaderParameter("ray_strength", rayStrength);
        Material.SetShaderParameter("exposure_scale", exposureScale);
        Material.SetShaderParameter("palette_mix", paletteMix);
        Material.SetShaderParameter("haze", haze);
        if (OS.HasEnvironment("APEX_SKY_DEBUG"))
            GD.Print($"[SkyDbg] theme={style.Theme} night={night:0.00} warm={warm:0.00} w={weights} pal={paletteMix:0.00} top={style.SkyTop.ToHtml(false)} hor={style.SkyHorizon.ToHtml(false)}");
    }

    private static float Luminance(Color c) => c.R * 0.2126f + c.G * 0.7152f + c.B * 0.0722f;

    private static float SmoothStep01(float edge0, float edge1, float value)
    {
        float t = Mathf.Clamp((value - edge0) / (edge1 - edge0), 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    private static Texture2D[] GetOrLoadPanoramas()
    {
        if (_cachedPanoramas != null) return _cachedPanoramas;

        string[] files = { ClearFile, SunsetFile, OvercastFile, NightFile };
        var loaded = new Texture2D[4];
        for (int i = 0; i < loaded.Length; i++)
            loaded[i] = LoadPanorama(files[i]) ?? CreateFallbackPanorama(i);
        _cachedPanoramas = loaded;
        return loaded;
    }

    private const string HarbourSky = """
        shader_type sky;
        uniform sampler2D panorama : source_color, filter_linear_mipmap, repeat_enable;
        uniform float rotation_offset;
        uniform float cloud;
        void sky() {
            vec2 uv = SKY_COORDS;
            uv.x += rotation_offset * 0.15915494;
            vec3 photo = textureLod(panorama, uv, 0.0).rgb * vec3(0.085, 0.108, 0.175);
            float horizon = 1.0 - smoothstep(0.0, 0.38, EYEDIR.y);
            vec3 haze = mix(vec3(0.012, 0.025, 0.085), vec3(0.12, 0.21, 0.40), horizon);
            COLOR = mix(photo, haze, 0.20 + cloud * 0.55) + haze * horizon;
        }
        """;

    private static Texture2D? LoadPanorama(string file, int maxWidth = 0)
    {
        string resPath = "res://assets/sky/" + file;
        string appDir = ProjectSettings.GlobalizePath("res://");
        string[] rawCandidates =
        {
            ProjectSettings.GlobalizePath(resPath),
            Path.GetFullPath(Path.Combine(appDir, "../../engine/ApexOverflow/assets/sky", file)),
        };
        foreach (string candidate in rawCandidates)
        {
            if (!File.Exists(candidate)) continue;
            var image = new Image();
            if (image.Load(candidate) == Error.Ok && !image.IsEmpty())
            {
                if (maxWidth > 0 && image.GetWidth() > maxWidth) image.Resize(maxWidth, maxWidth / 2);
                if (!image.HasMipmaps()) image.GenerateMipmaps();
                return ImageTexture.CreateFromImage(image);
            }
        }

        if (ResourceLoader.Exists(resPath))
        {
            Texture2D? imported = ResourceLoader.Load<Texture2D>(resPath);
            if (imported != null) return imported;
        }
        GD.PushWarning($"[SkyAtmosphere] 4K sky missing, using palette fallback: {file}");
        return null;
    }

    private static ImageTexture CreateFallbackPanorama(int layer)
    {
        var image = Image.CreateEmpty(4, 4, false, Image.Format.Rgba8);
        Color top = layer switch
        {
            1 => new Color(0.26f, 0.20f, 0.28f),
            2 => new Color(0.32f, 0.35f, 0.40f),
            3 => new Color(0.025f, 0.035f, 0.075f),
            _ => new Color(0.12f, 0.25f, 0.48f),
        };
        Color bottom = layer == 3 ? new Color(0.05f, 0.06f, 0.11f) : new Color(0.72f, 0.68f, 0.62f);
        for (int y = 0; y < 4; y++)
        {
            Color row = top.Lerp(bottom, y / 3f);
            for (int x = 0; x < 4; x++) image.SetPixel(x, y, row);
        }
        return ImageTexture.CreateFromImage(image);
    }

    private const string SkyShaderCode = """
shader_type sky;
#define SKY_PHASE TIME

uniform sampler2D sky_clear : source_color, filter_linear_mipmap, repeat_enable;
uniform sampler2D sky_sunset : source_color, filter_linear_mipmap, repeat_enable;
uniform sampler2D sky_overcast : source_color, filter_linear_mipmap, repeat_enable;
uniform sampler2D sky_night : source_color, filter_linear_mipmap, repeat_enable;
uniform vec4 weights = vec4(1.0, 0.0, 0.0, 0.0);
uniform vec4 rotations = vec4(0.0);
uniform vec3 grade_clear = vec3(1.0);
uniform vec3 grade_sunset = vec3(1.0);
uniform vec3 grade_overcast = vec3(1.0);
uniform vec3 grade_night = vec3(1.0);
uniform vec3 sky_top_color = vec3(0.01, 0.08, 0.3);
uniform vec3 sky_horizon_color = vec3(0.8, 0.9, 1.0);
uniform vec3 sun_color = vec3(1.0, 0.9, 0.75);
uniform vec3 accent_a = vec3(0.2, 0.75, 1.0);
uniform vec3 accent_b = vec3(1.0, 0.25, 0.65);
uniform vec3 sun_dir = vec3(-0.5, 0.3, 0.4);
uniform float night = 0.0;
uniform float wet = 0.0;
uniform float rain = 0.0;
uniform float sun_energy = 1.0;
uniform float horizon_glow = 0.8;
uniform float sunset_warmth = 0.0;
uniform float star_strength = 0.0;
uniform float top_deepen = 0.35;
uniform float ray_strength = 0.35;
uniform float exposure_scale = 1.0;
uniform float palette_mix = 0.0;
uniform float haze = 0.2;

float hash21(vec2 p) {
	vec3 p3 = fract(vec3(p.xyx) * 0.1031);
	p3 += dot(p3, p3.yzx + 33.33);
	return fract((p3.x + p3.y) * p3.z);
}

float gnoise(vec2 p) {
	vec2 i = floor(p);
	vec2 f = fract(p);
	vec2 u = f * f * f * (f * (f * 6.0 - 15.0) + 10.0);
	float a = hash21(i);
	float b = hash21(i + vec2(1.0, 0.0));
	float c = hash21(i + vec2(0.0, 1.0));
	float d = hash21(i + vec2(1.0, 1.0));
	return mix(mix(a, b, u.x), mix(c, d, u.x), u.y);
}

float fbm3(vec2 p) {
	float s = gnoise(p) * 0.55;
	p = mat2(vec2(0.8, 0.6), vec2(-0.6, 0.8)) * p * 2.03 + vec2(7.1, 3.4);
	s += gnoise(p) * 0.29;
	p = mat2(vec2(0.8, 0.6), vec2(-0.6, 0.8)) * p * 2.03 + vec2(2.7, 9.2);
	s += gnoise(p) * 0.16;
	return s;
}

float star_field(vec3 dir, float time) {
	float az = atan(dir.z, dir.x);
	float el = asin(clamp(dir.y, -1.0, 1.0));
	vec2 grid = vec2(az * 56.0, el * 92.0);
	vec2 cell = floor(grid);
	vec2 local = fract(grid) - 0.5;
	float seed = hash21(cell);
	float present = smoothstep(0.935, 0.982, seed);
	vec2 jitter = vec2(hash21(cell + 7.3), hash21(cell + 13.7)) - 0.5;
	float dist = length(local - jitter * 0.62);
	float radius = mix(0.022, 0.064, hash21(cell + 19.1));
	float core = smoothstep(radius, 0.0, dist);
	float twinkle = 0.72 + 0.28 * sin(time * (1.2 + seed * 3.7) + seed * 19.0);
	return (core * core + smoothstep(radius * 2.8, 0.0, dist) * 0.12) * twinkle * present;
}

vec3 sample_pano_lod(sampler2D tex, vec3 dir, float rot, float lod) {
	float az = atan(dir.z, dir.x) + rot;
	vec2 uv = vec2(az * 0.15915494 + 0.5, 0.5 - asin(clamp(dir.y, -1.0, 1.0)) * 0.31830989);
	return textureLod(tex, uv, lod).rgb;
}

vec3 sample_pano(sampler2D tex, vec3 dir, float rot) {
	return sample_pano_lod(tex, dir, rot, 0.0);
}

void sky() {
	vec3 dir = normalize(EYEDIR);
	vec3 sdir = normalize(sun_dir);
	vec4 w = max(weights, vec4(0.0));
	w /= max(dot(w, vec4(1.0)), 0.0001);

	vec3 photo = vec3(0.0);
	if (w.x > 0.001) photo += sample_pano(sky_clear, dir, rotations.x) * grade_clear * w.x;
	if (w.y > 0.001) photo += sample_pano(sky_sunset, dir, rotations.y) * grade_sunset * w.y;
	if (w.z > 0.001) photo += sample_pano(sky_overcast, dir, rotations.z) * grade_overcast * w.z;
	if (w.w > 0.001) photo += sample_pano(sky_night, dir, rotations.w) * grade_night * w.w;

	// A low mip is the local cloud/atmosphere luminance envelope. Comparing
	// the panorama against it preserves real cloud structure without leaking
	// raw 8-20 nit sunset pixels into the biome-tinted palette.
	vec3 photo_blur = vec3(0.0);
	if (w.x > 0.001) photo_blur += sample_pano_lod(sky_clear, dir, rotations.x, 4.0) * grade_clear * w.x;
	if (w.y > 0.001) photo_blur += sample_pano_lod(sky_sunset, dir, rotations.y, 4.0) * grade_sunset * w.y;
	if (w.z > 0.001) photo_blur += sample_pano_lod(sky_overcast, dir, rotations.z, 4.0) * grade_overcast * w.z;
	if (w.w > 0.001) photo_blur += sample_pano_lod(sky_night, dir, rotations.w, 4.0) * grade_night * w.w;

	float up = max(dir.y, 0.0);
	vec3 luma_weights = vec3(0.2126, 0.7152, 0.0722);
	float lum = dot(photo, luma_weights);
	float base_lum = dot(photo_blur, luma_weights);
	float local_ratio = lum / max(base_lum, 0.025);
	float detail_tone = clamp(local_ratio, 0.30, 2.35);

	// Retain photographed cloud/star micro-detail while steering the whole sky
	// continuously toward the active biome palette. A chase camera only sees
	// roughly 4-17 degrees above the horizon, so the violet-blue zenith has to
	// establish itself below 10 degrees instead of only at the top of a skybox.
	float g1 = smoothstep(0.0, 0.040, up);
	float g2 = smoothstep(0.015, 0.105, up);
	// AgX intentionally compresses saturated blue highlights; pre-compensate
	// the zenith chroma so Indigo / teal / alpine blue survive the filmic curve.
	float shader_dune = smoothstep(0.24, 0.38, sky_horizon_color.r - sky_horizon_color.g);
	vec3 zenith_factor = mix(vec3(0.62, 1.15, 1.05), vec3(0.28, 0.72, 1.10), shader_dune);
	vec3 zenith_color = max(sky_top_color * zenith_factor, vec3(0.0));
	vec3 palette = mix(sky_horizon_color, mix(sky_horizon_color, zenith_color, 0.72), g1);
	palette = mix(palette, zenith_color, g2);
	// Keep the palette at a stable photographic exposure independent of the
	// source panorama's absolute nit level; local_ratio carries the clouds.
	float tone = clamp(0.55 + 0.65 * detail_tone, 0.68, 2.05);
	vec3 colorized = palette * tone * exposure_scale;

	// Roll off raw HDR highlights before the palette blend. Previously even a
	// 15% residual of the 8-20 nit sunset panorama overpowered the deep-blue
	// palette and turned the entire Dune/Redwood sky into flat peach haze.
	vec3 photo_balanced = photo / (1.0 + max(photo - vec3(1.15), vec3(0.0)) * 0.78);
	photo_balanced *= exposure_scale;
	float palette_weight = smoothstep(0.0, 0.78, clamp(palette_mix, 0.0, 1.0));
	vec3 col = mix(photo_balanced, colorized, palette_weight);
	col = mix(vec3(dot(col, vec3(0.2126, 0.7152, 0.0722))), col, mix(1.0, 1.24, palette_mix));
	// Desert sunset: steepen the photographed cloud/sky contrast a touch so the
	// mauve upper deck and molten horizon keep depth under AgX instead of
	// flattening into a pastel gradient.
	float dune_photo = shader_dune * (1.0 - night);
	col = max(col, vec3(0.0));
	vec3 dune_graded = pow(col / (1.0 + col * 0.20), vec3(1.42)) * 1.22;
	col = mix(col, dune_graded, dune_photo * 0.74);

	// Deepen blue sky pixels only; real clouds keep their photographed texture.
	float blue_mask = smoothstep(0.015, 0.16, col.b - col.r) * smoothstep(0.04, 0.55, up);
	vec3 top_tint = sky_top_color / max(length(sky_top_color), 0.01) * max(length(sky_horizon_color), 0.05);
	col *= mix(vec3(1.0), top_tint, blue_mask * top_deepen);
	col += sky_top_color * smoothstep(0.22, 0.90, up) * (0.18 * top_deepen);

	// Match the ground hemisphere to the biome and hide the pure-sky seam.
	vec3 ground_col = mix(sky_horizon_color, sky_top_color, 0.58) * mix(0.64, 0.22, night);
	col = mix(col, ground_col, smoothstep(-0.01, 0.16, -dir.y) * 0.94);
	float seam = exp(-abs(dir.y) * 34.0);
	col = mix(col, mix(sky_horizon_color, col, 0.42), seam * 0.36);

	vec2 dir_xz = normalize(dir.xz + vec2(1e-5));
	vec2 sun_xz = normalize(sdir.xz + vec2(1e-5));
	float sun_az = clamp(dot(dir_xz, sun_xz) * 0.5 + 0.5, 0.0, 1.0);
	float ang = acos(clamp(dot(dir, sdir), -1.0, 1.0));

	// Broad Mie scattering and restrained crepuscular rays. The tight core is
	// intentionally left to the aligned photographed sun, avoiding a second dot.
	float aureole = exp(-ang * 9.0) * 0.155 + exp(-ang * 3.6) * 0.026;
	vec3 tx_ref = normalize(cross(abs(sdir.y) > 0.95 ? vec3(1.0, 0.0, 0.0) : vec3(0.0, 1.0, 0.0), sdir));
	vec3 ty_ref = cross(sdir, tx_ref);
	float th = atan(dot(dir, ty_ref), dot(dir, tx_ref));
	float rays = pow(0.5 + 0.5 * sin(th * 7.0 + SKY_PHASE * 0.05), 2.0)
		* pow(0.5 + 0.5 * sin(th * 13.0 - SKY_PHASE * 0.037 + 1.7), 2.0)
		* pow(0.5 + 0.5 * sin(th * 3.0 + 0.6), 2.0);
	float ray_mask = exp(-ang * 2.5) * smoothstep(0.10, 0.32, ang);
	col += sun_color * (aureole + rays * ray_mask * ray_strength * 0.72) * sun_energy * mix(1.0, 0.30, night);

	// Horizon scattering: broad cool band plus warm sun-aligned corona.
	float horizon_band = pow(1.0 - up, 11.0) * smoothstep(-0.03, 0.035, dir.y);
	float warm_az = pow(sun_az, 2.2);
	vec3 haze_col = mix(sky_horizon_color, sun_color, 0.30 + 0.25 * sunset_warmth);
	col += haze_col * horizon_band * horizon_glow * (0.04 + 0.11 * warm_az) * mix(1.0, 0.30, night);
	col += sun_color * pow(1.0 - up, 24.0) * pow(sun_az, 6.0) * horizon_glow * sun_energy * 0.26 * (1.0 - night * 0.72);
	// Atmospheric veil near the horizon: dusty desert air and humid coastal
	// weather lift the lowest sky toward a soft self-lit haze band while the
	// zenith keeps its photographed cloud structure.
	float veil = pow(1.0 - up, 3.4) * smoothstep(-0.03, 0.07, dir.y);
	vec3 veil_col = mix(sky_horizon_color, sun_color, 0.34) * (0.74 + 0.34 * detail_tone) * exposure_scale;
	col = mix(col, veil_col, clamp(veil * haze * 0.40 * mix(1.0, 0.55, night), 0.0, 0.42));

	// Rain softens contrast without flattening the photographed sky.
	col = mix(col, col * vec3(0.78, 0.84, 0.96), rain * 0.22 * smoothstep(0.10, 0.85, up));

	// Stars and a thin galactic band, occluded by bright clouds.
	if (star_strength > 0.002 && dir.y > 0.015) {
		float star = star_field(dir, SKY_PHASE);
		float cloud_mask = smoothstep(0.08, 0.45, dot(photo, vec3(0.2126, 0.7152, 0.0722)));
		float fade = smoothstep(0.02, 0.22, dir.y) * (1.0 - cloud_mask);
		col += mix(vec3(0.74, 0.84, 1.0), accent_a, 0.16) * star * star_strength * fade * 1.55;
		vec2 gp = vec2(atan(dir.z, dir.x) * 2.2, dir.y * 4.8);
		float dust = smoothstep(0.50, 0.78, fbm3(gp + vec2(2.3, -1.8)));
		float band = exp(-pow((dir.y - 0.46 + 0.22 * sin(atan(dir.z, dir.x) * 1.3)) * 5.2, 2.0));
		col += mix(vec3(0.10, 0.16, 0.34), accent_a, 0.25) * dust * band * star_strength * fade * 0.22;
	}

	// Wet neon horizon: a thin cyan/magenta shelf under the night cloud deck.
	if (night > 0.01 && wet > 0.01) {
		col += mix(sky_horizon_color, accent_b, 0.36) * pow(1.0 - up, 7.0)
			* smoothstep(-0.02, 0.04, dir.y) * night * wet * 0.52;
		float band = pow(1.0 - up, 14.0) * smoothstep(-0.01, 0.035, dir.y);
		float side_mix = clamp(dot(dir_xz, normalize(vec2(-0.88, 0.47))) * 0.5 + 0.5, 0.0, 1.0);
		col += mix(accent_a, accent_b, side_mix) * band * night * wet * 0.40;
	}

	COLOR = max(col, vec3(0.0));
}
""";
}
