using Godot;

namespace ApexOverflowNative;

internal static class GenevaLake
{
    public static void AddQuay(MeshBatch stone, Vector2[] points, RoutePolylineClearance? clearance = null)
    {
        for (int i = 1; i < points.Length; i++)
        {
            Vector2 d = points[i] - points[i - 1];
            float length = d.Length();
            if (length < 0.1f) continue;
            float yaw = Mathf.Atan2(d.X, d.Y);
            Vector2 along = d / length;
            int sections = Mathf.CeilToInt(length / 2.4f);
            float span = length / sections;
            for (int j = 0; j < sections; j++)
            {
                var p = points[i - 1] + d * ((j + 0.5f) / sections);
                // Test the complete coping and base against each workshop route,
                // including the ends of oblique sections crossing a bridge ramp.
                if (clearance != null && clearance.MayIntersectObbXZ(
                    p.X, p.Y, along, along.Orthogonal(), (span + 0.01f) * 0.5f, 0.275f, 6.7f)) continue;
                var stoneColor = new Color("#897e70").Lightened((j * 13 + i) % 7 * 0.018f);
                stone.Box(new(p.X, 4.96f, p.Y), new(0.46f, 0.44f, span + 0.01f), stoneColor.Darkened(0.28f), yaw);
                stone.Box(new(p.X, 5.24f, p.Y), new(0.55f, 0.12f, span - 0.012f), stoneColor, yaw);
            }
        }
    }

    private static Shader? _lakeShader;

    public static ShaderMaterial CreateMaterial() => new()
    {
        Shader = _lakeShader ??= new Shader { Code = """
            shader_type spatial;
            render_mode cull_disabled, specular_schlick_ggx;
            uniform float rain = 0.0;
            uniform float wave_height = 0.0;
            varying vec2 metres;
            varying vec2 swell;
            void vertex() {
                metres = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xz;
                vec2 a = vec2(.64, .48), b = vec2(-.48, 1.12);
                float phase_a = dot(metres, a) + TIME * 2.80;
                float phase_b = dot(metres, b) + TIME * 3.46;
                VERTEX.y += wave_height * (.62 * sin(phase_a) + .38 * sin(phase_b));
                swell = wave_height * (.62 * a * cos(phase_a) + .38 * b * cos(phase_b));
            }
            // Attenuate capillary waves once one pixel covers more than half a cycle.
            vec2 slope(vec2 k, float speed, float amplitude) {
                float phase = dot(metres, k) + speed * TIME;
                float filterWeight = 1.0 - smoothstep(0.6, 3.1, fwidth(phase));
                return normalize(k) * amplitude * cos(phase) * filterWeight;
            }
            void fragment() {
                vec2 tilt = slope(vec2(1.7, 2.8), 2.1, 0.046)
                          + slope(vec2(3.4, 0.8), 2.7, 0.026)
                          + slope(vec2(7.1, 10.6), 4.1, 0.038)
                          + slope(vec2(-12.7, 16.8), 5.7, 0.031)
                          + slope(vec2(27.0, 23.4), 7.3, 0.026 + rain * 0.04)
                          + slope(vec2(19.1, -46.5), 9.0, 0.018 + rain * 0.04);
                tilt = swell + tilt * (1.0 + rain * 0.48);
                NORMAL = normalize(mat3(VIEW_MATRIX) * vec3(-tilt.x, 1.0, -tilt.y));
                float depth_tint = smoothstep(0.0, 1.0, dot(NORMAL, VIEW));
                ALBEDO = mix(vec3(0.009, 0.058, 0.078), vec3(0.017, 0.166, 0.155), depth_tint);
                ROUGHNESS = 0.135 + rain * 0.12;
                SPECULAR = 0.29;
            }
            """ },
    };
}
