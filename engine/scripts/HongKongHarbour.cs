using Godot;
using System.IO;

namespace ApexOverflowNative;

internal static class HongKongHarbour
{
    private const string Coast = "res://assets/models/hongkong/routes/harbour.bin";
    private const string Reflections = """
        shader_type spatial;
        render_mode cull_disabled, specular_schlick_ggx;
        uniform float sea_level;
        uniform float rain = 0.0;
        uniform bool night = false;
        // Approximate elongated specular returns along the actual camera-to-tower ray.
        float streak(vec2 origin,vec2 ray,vec2 target,float depth,float ripple,float radius){
            vec2 delta=target-origin;
            float along=dot(delta,ray);
            float across=dot(delta,vec2(-ray.y,ray.x));
            float width=radius+abs(along)*.016;
            float d=abs(across+ripple*width)/width;
            return smoothstep(depth-12.,depth+32.,along)*(1.-smoothstep(.01,1.35,d));
        }
        varying vec2 position_m;
        void vertex() {
            position_m = VERTEX.xz;
            VERTEX.y+=UV.x*(.15*sin(dot(position_m,vec2(.21,.16))+TIME*1.6)+.09*sin(dot(position_m,vec2(-.16,.36))-TIME*1.94));
        }
        vec2 slope(vec2 direction, float frequency, float speed, float steepness) {
            float phase = dot(position_m, direction) * frequency + TIME * speed;
            float footprint = fwidth(phase);
            return direction * (steepness * cos(phase) * (1.0 - smoothstep(0.7, 3.0, footprint)));
        }
        void fragment() {
            if (CAMERA_POSITION_WORLD.y <= sea_level) discard;
            vec2 surface = slope(vec2(0.8, 0.6), 0.33, 1.8, 0.025)
                         + slope(vec2(-0.32, 0.95), 0.89, -2.95, 0.026)
                         + slope(vec2(0.92, 0.39), 3.55, 5.9, 0.046)
                         + slope(vec2(-0.55, 0.83), 8.8, -9.3, 0.042)
                         + slope(vec2(0.15, 0.99), 27.0, 16.3, 0.03 + 0.07 * rain);
            float exposure = smoothstep(0.0, 1.0, UV.x);
            surface *= mix(0.25, 1.0, exposure) * (1.0 + 0.43 * rain);
            vec3 direction = normalize(vec3(-surface.x, 1.0, -surface.y));
            NORMAL = normalize(mat3(VIEW_MATRIX) * direction);
            float grazing = pow(1.0 - clamp(dot(NORMAL, VIEW), 0.0, 1.0), 4.0);
            vec3 tint = mix(vec3(0.030, 0.145, 0.135), vec3(0.014, 0.093, 0.11), exposure);
            ALBEDO = mix(tint, vec3(0.027, 0.077, 0.092), grazing)*.44;
            ROUGHNESS = 0.19 + 0.13 * rain;
            SPECULAR = 0.46;
            EMISSION=vec3(0.);
            vec2 eye=CAMERA_POSITION_WORLD.xz;
            vec2 ray=normalize(position_m-eye);
            float depth=length(position_m-eye);
            float ripple=dot(surface,vec2(7.,-9.));
            float facets=smoothstep(-.55,1.1,ripple+.28*sin(position_m.x*1.3+TIME));
            if(night){
                vec3 cool=vec3(.26,.57,.86);
                vec3 gold=vec3(1.,.61,.27);
                vec3 reflected=cool*streak(eye,ray,vec2(-545.,2727.),depth,ripple,34.)
                    +gold*streak(eye,ray,vec2(-291.,2733.),depth,ripple,21.)
                    +vec3(.75,.82,1.)*streak(eye,ray,vec2(-309.,3400.),depth,ripple,31.)
                    +gold*streak(eye,ray,vec2(928.,3307.),depth,ripple,38.)
                    +cool*streak(eye,ray,vec2(874.,2975.),depth,ripple,83.)
                    +cool*streak(eye,ray,vec2(-450.,735.),depth,ripple,46.)
                    +gold*streak(eye,ray,vec2(512.,1815.),depth,ripple,27.)
                    +vec3(.72,.35,.19)*streak(eye,ray,vec2(-560.,1009.),depth,ripple,57.);
                EMISSION=vec3(.003,.012,.023)+reflected*(.034+.47*facets*facets)*(.35+.65*grazing);
                ALBEDO*=.53;
            }else{
                ALBEDO=mix(vec3(.022,.15,.145),vec3(.082,.19,.23),grazing)*(.83+.22*facets);
                EMISSION=vec3(.034,.052,.065)*grazing;
            }
        }
        """;

    internal static ShaderMaterial CreateMaterial(float seaLevel, bool night)
    {
        var water = new ShaderMaterial { Shader = new Shader { Code = Reflections } };
        water.SetShaderParameter("sea_level", seaLevel);
        water.SetShaderParameter("night", night);
        return water;
    }

    internal static void Build(RaceWorld world)
    {
        if (!RuntimeAssets.Exists(Coast))
        {
            GD.PushWarning("[HongKong] Missing harbour.bin");
            return;
        }
        using var stream = new MemoryStream(RuntimeAssets.GetBytes(Coast));
        using var reader = new BinaryReader(stream);
        if (new string(reader.ReadChars(4)) != "HKW2") throw new InvalidDataException("Unsupported harbour version");
        float seaLevel = reader.ReadSingle();
        int count = reader.ReadInt32();
        if (!float.IsFinite(seaLevel) || count <= 0 || stream.Length != 12L + count * 36L)
            throw new InvalidDataException("Invalid harbour geometry");

        using var surface = new SurfaceTool();
        surface.Begin(Mesh.PrimitiveType.Triangles);
        for (int index = 0; index < count * 3; index++)
        {
            var vertex = new Vector3(reader.ReadSingle(), seaLevel, reader.ReadSingle());
            float exposure = reader.ReadSingle();
            if (!vertex.IsFinite() || !(exposure >= 0 && exposure <= 1))
                throw new InvalidDataException("Invalid harbour vertex");
            surface.SetUV(new Vector2(exposure, 0f));
            surface.SetNormal(Vector3.Up);
            surface.AddVertex(vertex);
        }

        // Index the full vertex (including wave exposure) without moving the coastline.
        surface.Index();
        var water = new ShaderMaterial { Shader = new Shader { Code = Reflections } };
        water.SetShaderParameter("sea_level", seaLevel);
        water.SetShaderParameter("night",world.CurrentStyle.Night);
        world.LakeMaterial = water;
        world.AddChild(new MeshInstance3D
        {
            Name = "VictoriaHarbour",
            Mesh = surface.Commit(),
            MaterialOverride = water,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });
        GD.Print($"[HongKong] Victoria Harbour triangles={count} HKPD={seaLevel:F2}m");
    }
}
