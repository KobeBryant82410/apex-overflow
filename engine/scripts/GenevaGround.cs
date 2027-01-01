using Godot;

namespace ApexOverflowNative;

/// <summary>Grass-masked metric stone paving beneath Geneva's modelled streets, parks and lake.</summary>
internal static class GenevaGround
{
    private const string ShaderCode = """
        shader_type spatial;
        render_mode cull_disabled, diffuse_burley, specular_schlick_ggx;

        uniform sampler2D grass_mask : filter_linear_mipmap, repeat_disable;
        uniform vec4 grass_bounds = vec4(-1300.0, -2200.0, 0.0003, 0.00028);
        uniform bool grass_enabled = false;

        uniform sampler2D paving_color : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
        uniform sampler2D paving_normal : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
        uniform sampler2D paving_orm : filter_linear_mipmap_anisotropic, repeat_enable;
        uniform vec2 paving_scale = vec2(0.4);
        uniform bool paved = false;
        varying vec2 world_xz;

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

        float fbm(vec2 p) {
            float sum = 0.0;
            float amp = 0.54;
            for (int i = 0; i < 3; i++) {
                sum += noise2(p) * amp;
                p = p * 2.03 + vec2(17.7, 9.2);
                amp *= 0.5;
            }
            return sum;
        }

        void vertex() {
            world_xz = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xz;
        }

        void fragment() {
            float broad = fbm(world_xz * 0.0085 + vec2(4.1, -7.3));
            float medium = fbm(world_xz * 0.075 + vec2(-11.0, 5.0));
            float grit = 0.5 + 0.25 * sin(world_xz.x * 1.73) * sin(world_xz.y * 1.37);
            vec3 limestone = mix(vec3(0.265, 0.255, 0.235), vec3(0.405, 0.385, 0.345), broad);
            limestone = mix(limestone, vec3(0.34, 0.35, 0.36), smoothstep(0.50, 0.79, medium) * 0.43);
            limestone *= 0.91 + 0.16 * grit;

            // Fine paving joints resolve only while their projected width is larger than a pixel.
            vec2 cell = world_xz / vec2(5.8, 4.9);
            vec2 edge = abs(fract(cell + 0.5) - 0.5);
            float footprint = max(fwidth(cell.x), fwidth(cell.y));
            float joint = 1.0 - smoothstep(0.0, 0.018 + footprint, min(edge.x, edge.y));
            joint *= 1.0 - smoothstep(0.06, 0.24, footprint);
            limestone *= 1.0 - joint * 0.16;
            limestone *= 0.97 + 0.05 * smoothstep(0.35, 0.72, medium);

            float grass_cover = 0.0;
            if (grass_enabled) {
                vec2 grass_uv = (world_xz - grass_bounds.xy) * grass_bounds.zw;
                if (grass_uv.x >= 0.0 && grass_uv.x <= 1.0 && grass_uv.y >= 0.0 && grass_uv.y <= 1.0)
                    grass_cover = texture(grass_mask, grass_uv).r;
            }
            float grass_weight = smoothstep(0.18, 0.72, grass_cover);

            float strand = noise2(world_xz * 2.42 + vec2(3.1, -2.7));
            float fine = 0.5 + 0.5 * sin(world_xz.x * 9.2 + strand * 4.6)
                              * sin(world_xz.y * 10.7 - strand * 2.2);
            float grass_footprint = max(fwidth(world_xz.x), fwidth(world_xz.y));
            float micro = 1.0 - smoothstep(0.055, 0.32, grass_footprint);
            float detail = mix(0.5, 0.43 * strand + 0.57 * fine, micro);
            vec3 grass = mix(vec3(0.030, 0.082, 0.018), vec3(0.175, 0.255, 0.052),
                clamp(0.22 + broad * 0.48 + medium * 0.42, 0.0, 1.0));
            grass = mix(grass, vec3(0.255, 0.30, 0.085), smoothstep(0.58, 0.88, medium) * 0.30);
            grass *= 0.72 + 0.50 * detail;

            float rough = 0.94;
            if (paved) {
                vec2 uv = world_xz * paving_scale;
                vec3 stone = texture(paving_color,uv).rgb;
                vec3 orm = texture(paving_orm,uv).rgb;
                limestone = stone * (0.86 + 0.21 * broad) * mix(0.68,1.0,orm.r);
                rough = clamp(orm.g,0.32,0.98);
                AO = mix(orm.r,1.0,grass_weight);
                vec2 tilt = texture(paving_normal,uv).rg * 2.0 - 1.0;
                vec3 n = normalize(vec3(tilt.x,1.0,-tilt.y));
                NORMAL = normalize(mix((VIEW_MATRIX * vec4(n,0.0)).xyz,NORMAL,grass_weight));
            }
            ALBEDO = mix(limestone, grass, grass_weight);
            ROUGHNESS = mix(rough, 0.90, grass_weight);
            SPECULAR = mix(0.16, 0.12, grass_weight);
        }
        """;

    private static Shader? _groundShader;

    internal static ShaderMaterial CreateMaterial(string pavingKey, Texture2D? grassCoverage = null, Vector4 grassBounds = default)
    {
        _groundShader ??= new Shader { Code = ShaderCode };
        var material = new ShaderMaterial
        {
            ResourceName = "GenevaProceduralPaving",
            Shader = _groundShader,
        };
        string key = pavingKey;
        var paving = PbrMaterialLibrary.CreateWorld(key);
        if (paving != null)
        {
            material.SetShaderParameter("paving_color", paving.GetShaderParameter("albedo_tex"));
            material.SetShaderParameter("paving_normal", paving.GetShaderParameter("normal_tex"));
            material.SetShaderParameter("paving_orm", paving.GetShaderParameter("orm_tex"));
            material.SetShaderParameter("paving_scale", paving.GetShaderParameter("uv_scale"));
            material.SetShaderParameter("paved", true);
        }
        if (grassCoverage != null)
        {
            material.SetShaderParameter("grass_mask", grassCoverage);
            material.SetShaderParameter("grass_bounds", grassBounds);
            material.SetShaderParameter("grass_enabled", true);
        }
        return material;
    }

    public static void Build(RaceWorld world, Texture2D? grassCoverage = null, Vector4 grassBounds = default)
    {
        string key = world.Def.Id == "zurich" ? "modern_granite_paving" : "historic_fan_cobble";
        Material material = CreateMaterial(key, grassCoverage, grassBounds);
        world.AddChild(new MeshInstance3D
        {
            Name = "GenevaProceduralGround",
            Mesh = new PlaneMesh { Size = new Vector2(world.Def.Id == "lausanne" ? 5600 : 4000, world.Def.Id == "zurich" ? 4000 : 4800) },
            Position = world.Def.Id == "lausanne" ? new Vector3(0,4.79f,-600) : world.Def.Id == "zurich" ? new Vector3(0, 4.79f, 0) : new Vector3(300, 4.79f, -900),
            MaterialOverride = material,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });
    }
}
