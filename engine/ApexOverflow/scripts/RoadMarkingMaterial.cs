using Godot;

namespace ApexOverflowNative;

/// <summary>
/// Worn road paint with aggregate pores, traffic streaks and a wet-film response.
/// Keeps the marking batch to one draw call while replacing the old flat vertex-color
/// quads with a material that reacts coherently to the same sky/neon reflections
/// as the asphalt underneath.
/// </summary>
public static class RoadMarkingMaterial
{
    private static readonly Shader PaintShader = new() { Code = ShaderCode };

    public static ShaderMaterial Create()
    {
        var material = new ShaderMaterial
        {
            ResourceName = "RoadPaintWornSpatial",
            Shader = PaintShader,
        };
        material.SetShaderParameter("wet_amount", 0.0f);
        material.SetShaderParameter("snow_amount", 0.0f);
        material.SetShaderParameter("dust_amount", 0.0f);
        material.SetShaderParameter("night_amount", 0.0f);
        material.SetShaderParameter("paint_gain", 0.58f);
        material.SetShaderParameter("wear_amount", 0.88f);
        return material;
    }

    public static void SetStyle(
        ShaderMaterial material, ThemeStyle style, float rain = -1f)
    {
        if (material == null || style == null) return;
        float wet;
        if (rain >= 0f)
        {
            wet = Mathf.Clamp(rain * (style.Night ? 1.18f : 0.92f), 0.0f, 1.0f);
            if (style.Wet) wet = Mathf.Max(wet, 0.42f);
        }
        else
        {
            wet = style.Wet ? 1.0f : 0.0f;
        }
        material.SetShaderParameter("wet_amount", wet);
        material.SetShaderParameter("snow_amount", style.Snow ? 1.0f : 0.0f);
        material.SetShaderParameter("dust_amount", style.Theme == TrackTheme.Dune ? 1.0f : 0.0f);
        material.SetShaderParameter("night_amount", style.Night ? 1.0f : 0.0f);
        material.SetShaderParameter("paint_gain", style.Night ? 0.62f : 0.56f);
        material.SetShaderParameter("wear_amount", style.Night ? 0.86f : 0.90f);
    }

    private const string ShaderCode = """
shader_type spatial;
render_mode cull_disabled, diffuse_burley, specular_schlick_ggx;

uniform float wet_amount : hint_range(0.0, 1.0) = 0.0;
uniform float snow_amount : hint_range(0.0, 1.0) = 0.0;
uniform float dust_amount : hint_range(0.0, 1.0) = 0.0;
uniform float night_amount : hint_range(0.0, 1.0) = 0.0;
uniform float paint_gain : hint_range(0.3, 1.4) = 0.68;
uniform float wear_amount : hint_range(0.0, 1.0) = 0.82;

varying vec3 v_world_pos;
varying vec3 v_world_normal;
varying vec3 v_color;
varying vec3 v_view_x;
varying vec3 v_view_y;
varying vec3 v_view_z;

float hash21(vec2 p) {
	vec3 p3 = fract(vec3(p.xyx) * 0.1031);
	p3 += dot(p3, p3.yzx + 33.33);
	return fract((p3.x + p3.y) * p3.z);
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

void vertex() {
	v_world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	v_world_normal = normalize(MODEL_NORMAL_MATRIX * NORMAL);
	v_color = COLOR.rgb;
	mat3 view_rot = mat3(VIEW_MATRIX);
	v_view_x = view_rot * vec3(1.0, 0.0, 0.0);
	v_view_y = view_rot * vec3(0.0, 1.0, 0.0);
	v_view_z = view_rot * vec3(0.0, 0.0, 1.0);
}

void fragment() {
	vec3 wn = normalize(v_world_normal);
	vec2 p = v_world_pos.xz;
	float cam_dist = length(VERTEX);
	float near_f = 1.0 - smoothstep(34.0, 135.0, cam_dist);

	// Long traffic streaks thin the paint; larger noise fields make repair
	// patches and broad worn bands instead of uniform alpha noise.
	float broad = fbm3(p * 0.31 + vec2(7.3, 2.1));
	float grain = fbm3(p * 2.9 + vec2(11.0, 4.7));
	float streak = vnoise(vec2(p.x * 1.85 + p.y * 0.27, p.y * 0.115 + 5.3));
	float thin = smoothstep(0.39, 0.72, broad * 0.54 + streak * 0.31 + (grain - 0.5) * 0.34);
	thin *= mix(0.35, 1.0, near_f) * wear_amount;

	// Tiny aggregate pinholes where tyres and grit have chipped the paint.
	float pores = smoothstep(0.58, 0.78, grain * 0.62 + vnoise(p * 8.2) * 0.38);
	pores *= near_f * (0.24 + 0.34 * thin);

	vec3 paint = v_color;
	vec3 asphalt = vec3(0.026, 0.028, 0.033) * (0.72 + 0.42 * broad);
	vec3 albedo = paint * paint_gain * (0.82 + 0.24 * grain);
	albedo *= 1.0 - thin * 0.42;
	// Sparse dusty grit along faded edges and a little snow packed into the pores.
	float grit = smoothstep(0.52, 0.80, broad * 0.5 + grain * 0.5);
	albedo = mix(albedo, albedo * vec3(0.76, 0.72, 0.65), grit * 0.16 * (1.0 - wet_amount * 0.6));
	albedo = mix(albedo, asphalt, clamp(thin * 0.24 + pores * 0.62 + smoothstep(0.76, 0.92, grain) * 0.38 * thin, 0.0, 0.92));

	float frost = smoothstep(0.56, 0.84, fbm3(p * 0.24 + vec2(2.2, 8.4))) * snow_amount;
	frost *= mix(0.26, 1.0, thin) * near_f;
	albedo = mix(albedo, vec3(0.46, 0.52, 0.59), frost * 0.56);

	float dust = smoothstep(0.52, 0.82, fbm3(p * 0.19 + vec2(13.0, 3.4))) * dust_amount;
	dust *= mix(0.18, 1.0, thin) * near_f;
	albedo = mix(albedo, vec3(0.29, 0.19, 0.14), dust * 0.48);

	// Fine, almost-flat aggregate normal: paint follows the same crowns and pores
	// as the asphalt, but does not add the strong striped normal of a decal.
	vec2 eps = vec2(0.06, 0.0);
	float h0 = fbm3(p * 5.6);
	float hx = fbm3((p + eps.xy) * 5.6);
	float hz = fbm3((p + eps.yx) * 5.6);
	vec2 micro = vec2(hx - h0, hz - h0) * (0.40 + 0.34 * (1.0 - wet_amount)) * mix(0.3, 1.0, near_f);
	vec3 tangent = normalize(vec3(1.0, 0.0, 0.0) - wn * wn.x + vec3(0.0001, 0.0, 0.0));
	vec3 bitangent = normalize(cross(tangent, wn));
	vec3 wn_pert = normalize(wn + tangent * micro.x + bitangent * micro.y);
	NORMAL = normalize(vec3(
		dot(wn_pert, v_view_x),
		dot(wn_pert, v_view_y),
		dot(wn_pert, v_view_z)));

	float wet = clamp(wet_amount, 0.0, 1.0);
	float wet_film = wet * (0.62 + 0.38 * smoothstep(0.36, 0.68, broad));
	float rough = mix(0.54, 0.22, wet_film);
	rough += (1.0 - thin) * 0.15 + (grain - 0.5) * 0.08;
	rough = mix(rough, 0.78, frost * 0.35);
	rough = mix(rough, 0.86, dust * 0.45);

	ALBEDO = max(albedo, vec3(0.0));
	ROUGHNESS = clamp(rough, 0.12, 0.95);
	METALLIC = 0.0;
	SPECULAR = mix(0.30, 0.66, wet_film);
}
""";
}
