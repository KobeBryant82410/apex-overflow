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
            {
                vec2 ray=normalize(position_m-CAMERA_POSITION_WORLD.xz);
                float column=atan(ray.y,ray.x)*113.+surface.x*31.;
                float shimmer=pow(max(0.,sin(column)*cos(column*.41)),5.);
                EMISSION=mix(vec3(.07,.29,.48),vec3(.95,.47,.16),step(0.,sin(column*.13)))*shimmer*.32;
            }
        }
        """;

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
