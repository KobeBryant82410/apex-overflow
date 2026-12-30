using Godot;

namespace ApexOverflowNative;

/// <summary>
/// Lightweight transparent surface for road history: faded rubber, oil weeping,
/// and tar repair patches. Geometry carries a deterministic vertex alpha; this
/// material breaks the decal into natural, world-space streaks and worn edges so
/// repeated road segments never read as stamped rectangles.
/// </summary>
public static class RoadDetailMaterial
{
    private static readonly Shader DetailShader = new() { Code = ShaderCode };

    public static ShaderMaterial Create()
    {
        var material = new ShaderMaterial
        {
            ResourceName = "RoadHistoryOverlaySpatial",
            Shader = DetailShader,
        };
        material.SetShaderParameter("wet_amount", 0.0f);
        material.SetShaderParameter("night_amount", 0.0f);
        return material;
    }

    public static void SetStyle(ShaderMaterial material, ThemeStyle style, float rain = -1f)
    {
        if (material == null || style == null) return;
        float wet = rain >= 0f ? Mathf.Clamp(rain, 0.0f, 1.0f) : (style.Wet ? 1.0f : 0.0f);
        material.SetShaderParameter("wet_amount", wet);
        material.SetShaderParameter("night_amount", style.Night ? 1.0f : 0.0f);
    }

    private const string ShaderCode = """
shader_type spatial;
render_mode blend_mix, depth_draw_never, cull_disabled, diffuse_burley, specular_schlick_ggx;

uniform float wet_amount : hint_range(0.0, 1.0) = 0.0;
uniform float night_amount : hint_range(0.0, 1.0) = 0.0;

varying vec3 v_world_pos;
varying vec3 v_world_normal;
varying vec3 v_color;
varying float v_alpha;
varying vec2 v_uv;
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
	return mix(
		mix(hash21(i), hash21(i + vec2(1.0, 0.0)), u.x),
		mix(hash21(i + vec2(0.0, 1.0)), hash21(i + vec2(1.0, 1.0)), u.x),
		u.y);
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
	v_alpha = COLOR.a;
	v_uv = UV;
	mat3 view_rot = mat3(VIEW_MATRIX);
	v_view_x = view_rot * vec3(1.0, 0.0, 0.0);
	v_view_y = view_rot * vec3(0.0, 1.0, 0.0);
	v_view_z = view_rot * vec3(0.0, 0.0, 1.0);
}

void fragment() {
	vec3 wn = normalize(v_world_normal);
	vec2 p = v_world_pos.xz;
	float edge_x = sin(clamp(v_uv.x, 0.0, 1.0) * 3.14159265);
	float cam_dist = length(VERTEX);
	float near_f = 1.0 - smoothstep(55.0, 155.0, cam_dist);

	// Rubber / oil streaks elongate along the driving direction. Two rotated
	// noise fields make their body uneven while keeping the centre dense.
	float streak_a = vnoise(vec2(p.x * 2.3 + p.y * 0.42, p.y * 0.24 + 8.0));
	float streak_b = vnoise(vec2(p.x * 6.7 - p.y * 0.88, p.y * 0.85 + 2.0));
	float body = fbm3(p * 0.62 + vec2(4.7, 1.3));
	float feather = fbm3(p * 4.4 + vec2(12.0, 5.5));
	float alpha = v_alpha * (0.44 + 0.42 * streak_a + 0.24 * body);
	alpha *= smoothstep(0.18, 0.52, feather + 0.22 * edge_x + 0.08 * v_alpha);
	alpha *= smoothstep(0.05, 0.22, edge_x);
	alpha *= mix(0.26, 1.0, near_f);
	// Wet asphalt spreads oil and rubber slightly through the film; it stays
	// visible as a dark, soft stain rather than a painted stripe.
	alpha *= mix(1.0, 0.80, wet_amount);

	float pore = vnoise(p * 16.0);
	vec3 stain = v_color.rgb * (0.72 + 0.38 * body + 0.15 * (streak_b - 0.5));
	stain *= 1.0 - pore * 0.18;

	vec2 micro = vec2(vnoise(p * 11.0) - 0.5, vnoise(p * 11.0 + vec2(7.1, 2.9)) - 0.5) * 0.05;
	vec3 tangent = normalize(vec3(1.0, 0.0, 0.0) - wn * wn.x + vec3(0.0001, 0.0, 0.0));
	vec3 bitangent = normalize(cross(tangent, wn));
	vec3 wn_pert = normalize(wn + tangent * micro.x + bitangent * micro.y);
	NORMAL = normalize(vec3(
		dot(wn_pert, v_view_x),
		dot(wn_pert, v_view_y),
		dot(wn_pert, v_view_z)));

	ALBEDO = max(stain, vec3(0.0));
	ALPHA = clamp(alpha, 0.0, 1.0);
	ROUGHNESS = mix(0.46, 0.16, wet_amount) + (1.0 - near_f) * 0.18;
	METALLIC = 0.0;
	SPECULAR = mix(0.26, 0.56, wet_amount);
}
""";
}
