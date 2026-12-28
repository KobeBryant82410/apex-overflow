using Godot;
using System.Collections.Generic;
using System.IO;

namespace ApexOverflowNative;

internal static class HongKongStreets
{
    private const string StreetShader = """
        shader_type spatial;
        render_mode cull_disabled;
        uniform int surface_kind;
        uniform float rain;
        varying vec3 metres;

        float hash(vec2 coord) {
            vec3 value = fract(vec3(coord.xyx) * 0.1031);
            value += dot(value, value.yzx + 33.33);
            return fract((value.x + value.y) * value.z);
        }

        void vertex() { metres = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz; }

        void fragment() {
            vec2 plane = metres.xz;
            float grit = (hash(floor(plane * 35.0)) - 0.5) * (1.0 - smoothstep(0.006, 0.034, length(fwidth(plane))));
            float fade = 1.0 - smoothstep(0.04, 0.14, length(fwidth(plane)));
            vec3 tint = vec3(0.075, 0.079, 0.082);
            if (surface_kind == 1) {
                vec2 block = plane / vec2(0.43, 0.28);
                block.x += mod(floor(block.y), 2.0) * 0.5;
                vec2 edge = min(fract(block), 1.0 - fract(block));
                float joint = 1.0 - smoothstep(0.018, 0.018 + length(fwidth(block)), min(edge.x, edge.y));
                tint = mix(vec3(0.22, 0.215, 0.192), vec3(0.33, 0.317, 0.28), hash(floor(block)));
                tint *= 1.0 - joint * fade * 0.32;
            }
            if (surface_kind == 2) tint = vec3(0.34, 0.32, 0.27);
            ALBEDO = tint * (1.0 + grit * 0.36) * (1.0 - rain * 0.18);
            ROUGHNESS = mix(0.91, 0.46, rain);
        }
        """;

    internal static void Build(RaceWorld world)
    {
        const string asset = HongKongCircuit.Root + "streets.bin";
        if (!RuntimeAssets.Exists(asset)) return;
        using var stream = new MemoryStream(RuntimeAssets.GetBytes(asset));
        using var reader = new BinaryReader(stream);
        if (new string(reader.ReadChars(4)) != "HKS1") throw new InvalidDataException("Hong Kong street version");
        int chunks = reader.ReadInt32();
        if (chunks < 0 || chunks > 50000) throw new InvalidDataException("Invalid Hong Kong street count");
        var batches = new Dictionary<(int Kind, Vector2I Cell), MeshBatch>();
        var shader = new Shader { Code = StreetShader };
        var materials = new ShaderMaterial[3];
        for (int kind = 0; kind < materials.Length; kind++)
        {
            materials[kind] = new ShaderMaterial { Shader = shader };
            materials[kind].SetShaderParameter("surface_kind", kind);
        }
        world.PavementMaterial = materials[1];
        int triangles = 0;
        Vector3 Vertex() => new(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        for (int chunk = 0; chunk < chunks; chunk++)
        {
            int kind = reader.ReadByte();
            int count = reader.ReadInt32();
            if ((uint)kind >= materials.Length || count < 0 || count * 36L > stream.Length - stream.Position)
                throw new InvalidDataException("Invalid Hong Kong street geometry");
            for (int index = 0; index < count; index++)
            {
                var first = Vertex();
                var second = Vertex();
                var third = Vertex();
                var center = (first + second + third) / (3f * 192f);
                var cell = new Vector2I(Mathf.FloorToInt(center.X), Mathf.FloorToInt(center.Z));
                if (!batches.TryGetValue((kind, cell), out var batch))
                    batches.Add((kind, cell), batch = new MeshBatch());
                batch.Tri(first, second, third, Colors.White, kind < 2 ? Vector3.Up : null);
            }
            triangles += count;
        }
        foreach (var pair in batches)
        {
            var (kind, cell) = pair.Key;
            var mesh = pair.Value.Commit(world, $"HongKongStreet_{kind}_{cell.X}_{cell.Y}", materials[kind], false);
            mesh.VisibilityRangeEnd = kind == 0 ? 840f : 520f;
            mesh.VisibilityRangeEndMargin = 45f;
        }
        GD.Print($"[HongKong] street surfaces triangles={triangles} batches={batches.Count}");
    }
}
