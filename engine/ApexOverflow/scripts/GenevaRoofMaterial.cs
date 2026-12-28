using Godot;

namespace ApexOverflowNative;

/// <summary>Texture-free roof courses and weathering shared by the procedural Geneva blocks.</summary>
internal static class GenevaRoofMaterial
{
    private const string ShaderCode = """
        shader_type spatial;
        render_mode diffuse_burley, specular_schlick_ggx;

        varying vec3 roof_color;
        varying vec2 roof_xz;

        float hash21(vec2 p) {
            vec3 q = fract(vec3(p.xyx) * vec3(0.1031, 0.1030, 0.0973));
            q += dot(q, q.yzx + 33.33);
            return fract((q.x + q.y) * q.z);
        }

        float noise2(vec2 p) {
            vec2 i = floor(p);
            vec2 f = fract(p);
            vec2 u = f * f * (3.0 - 2.0 * f);
            return mix(mix(hash21(i), hash21(i + vec2(1.0, 0.0)), u.x),
                mix(hash21(i + vec2(0.0, 1.0)), hash21(i + vec2(1.0, 1.0)), u.x), u.y);
        }

        void vertex() {
            roof_color = pow(max(COLOR.rgb, vec3(0.001)), vec3(2.2));
            roof_xz = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xz;
        }

        void fragment() {
            float px = max(fwidth(roof_xz.x), fwidth(roof_xz.y));
            float detail = 1.0 - smoothstep(0.06, 0.34, px);
            vec2 tile = vec2(roof_xz.x * 0.74 + roof_xz.y * 0.18, roof_xz.y * 1.42);
            vec2 cell = fract(tile);
            float course = smoothstep(0.06, 0.0, abs(cell.y - 0.03));
            float joint = smoothstep(0.035, 0.0, abs(fract(tile.x + floor(tile.y) * 0.5) - 0.5));
            float variation = hash21(floor(tile) * 1.71 + 13.0);
            vec3 base = roof_color * (0.86 + 0.19 * variation);
            base *= 1.0 - detail * (course * 0.24 + joint * 0.12);
            float weather = noise2(roof_xz * 0.055) * (1.0 - detail * 0.5);
            base = mix(base, base * vec3(0.70, 0.78, 0.67), smoothstep(0.59, 0.84, weather) * 0.34);
            base *= 0.94 + 0.10 * noise2(roof_xz * 0.43);
            ALBEDO = base;
            ROUGHNESS = mix(0.78, 0.91, smoothstep(0.55, 0.86, weather));
            METALLIC = 0.08;
            SPECULAR = 0.28;
        }
        """;

    public static ShaderMaterial Create() => new()
    {
        ResourceName = "GenevaRoofTiles",
        Shader = new Shader { Code = ShaderCode },
    };
}
