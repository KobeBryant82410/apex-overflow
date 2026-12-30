using Godot;
using System;

namespace ApexOverflowNative;

internal static class GenevaHarbor
{
    private const float Water = 4.82f;
    private static readonly Color Concrete = new("#acaaa2");
    private static readonly Color Enamel = new("#eeeae2");
    private static readonly Color Aluminum = new("#afb8bc");
    private static readonly Color[] Canvas = [new("#173654"), new("#245667"), new("#7b3937"), new("#425262")];

    public static void Build(RaceWorld world)
    {
        // Jetée du Jet-d'Eau and nozzle in the same local metric coordinates as the lake.
        Vector3 nozzle = new(1000.7f, Water, -136.3f);
        Vector3 bend = new(1011.6f, Water, -139.7f);
        Vector3 shore = new(1125.3f, Water, 30.4f);
        var jetty = new MeshBatch();
        Beam(jetty, shore, bend, 4.5f, 1.5f, Concrete);
        Beam(jetty, bend, new Vector3(1010.8f, Water, -204.8f), 3f, 1.5f, Concrete);
        Beam(jetty, bend, nozzle, 3.6f, 1.5f, Concrete);
        jetty.Cylinder(nozzle, 5.8f, 5.4f, 0.86f, 24, Concrete);
        jetty.Cylinder(nozzle + Vector3.Up * 0.86f, 1.4f, 0.6f, 0.96f, 16, Aluminum);
        var rng = new Random(1207);
        Vector3 offshore = new Vector3(-0.555f, 0f, -0.832f).Normalized();
        Vector3 along = offshore.Cross(Vector3.Up);
        for (int i = 0; i < 105; i++)
        {
            float size = 1.6f + 1.2f * rng.NextSingle();
            Vector3 center = shore.Lerp(bend, i / 105f) + along * (2.1f + rng.NextSingle());
            jetty.Rock(center, new Vector3(size, size * 0.77f, size), i, Concrete.Darkened(rng.NextSingle() * 0.48f), 7, 3);
        }
        jetty.Commit(world, "GenevaBreakwater", PbrMaterialLibrary.StreetFinish("smooth_pale_concrete")).VisibilityRangeEnd = 1300f;

        var marina = new MeshBatch();
        Vector3[] piers = [new(1025f, Water, 90f), new(915f, Water, 163f), new(1275f, Water, -80f)];
        foreach (Vector3 start in piers)
        {
            Vector3 dock = start + Vector3.Up * 0.19f;
            Beam(marina, dock - offshore * 5f, dock + offshore * 86f, 2.1f, 0.48f, new Color("#877b6f"));
            for (int i = 0; i < 14; i++)
            {
                Vector3 berth = start + offshore * (12f + 5.4f * i);
                marina.Cylinder(berth, 0.12f, 0.12f, 1.3f, 6, Aluminum);
                for (int side = -1; side <= 1; side += 2)
                {
                    if (rng.NextSingle() < 0.29f) continue;
                    float scale = 0.78f + 0.46f * rng.NextSingle();
                    Vector3 bow = along * side;
                    Vector3 center = berth + bow * (1.8f + 5f * scale);
                    Yacht(marina, center, bow, scale, Canvas[rng.Next(Canvas.Length)]);
                }
            }
        }
        marina.Commit(world, "EauxVivesMarina", PbrMaterialLibrary.StreetFinish("satin_brushed_metal", .16f)).VisibilityRangeEnd = 950f;
        AddJet(world, nozzle + Vector3.Up * 1.8f);
    }

    private static void Beam(MeshBatch batch, Vector3 from, Vector3 to, float width, float height, Color color)
    {
        Vector3 axis = to - from;
        batch.Box((from + to) * 0.5f, new Vector3(width, height, axis.Length()), color, Mathf.Atan2(axis.X, axis.Z));
    }

    private static void Yacht(MeshBatch batch, Vector3 center, Vector3 bow, float scale, Color canvas)
    {
        Vector3 across = Vector3.Up.Cross(bow);
        Vector3 P(float x, float y, float z) => center + (across * x + Vector3.Up * y + bow * z) * scale;
        // Section width, sheer and longitudinal position from transom to bow.
        ReadOnlySpan<Vector3> sections = [new(1.08f, 0.93f, -5f), new(1.48f, 0.8f, -2.5f),
            new(1.6f, 0.83f, 0f), new(1.18f, 0.98f, 2.6f), new(0f, 1.22f, 5f)];
        for (int i = 1; i < sections.Length; i++)
        {
            Vector3 a = sections[i - 1], b = sections[i];
            batch.Quad(P(-a.X, a.Y, a.Z), P(a.X, a.Y, a.Z), P(b.X, b.Y, b.Z), P(-b.X, b.Y, b.Z), Enamel, Vector3.Up);
            for (int side = -1; side <= 1; side += 2)
            {
                Vector3 topA = P(a.X * side, a.Y, a.Z), topB = P(b.X * side, b.Y, b.Z);
                Vector3 baseA = P(a.X * side * 0.8f, -0.28f, a.Z * 0.9f), baseB = P(b.X * side * 0.8f, -0.28f, b.Z * 0.9f);
                Vector3 lineA = topA.Lerp(baseA, 0.14f), lineB = topB.Lerp(baseB, 0.14f);
                batch.Quad(topA, topB, lineB, lineA, canvas, across * side);
                batch.Quad(lineA, lineB, baseB, baseA, Enamel, across * side);
            }
        }
        batch.Quad(P(-1.08f, 0.93f, -5f), P(1.08f, 0.93f, -5f), P(0.864f, -0.28f, -4.5f), P(-0.864f, -0.28f, -4.5f), Enamel, -bow);
        float yaw = Mathf.Atan2(bow.X, bow.Z);
        batch.Box(P(0, 1.04f, -0.5f), new Vector3(2.06f, 0.59f, 3.4f) * scale, new Color("#284154"), yaw);
        batch.Box(P(0, 1.4f, -0.5f), new Vector3(2.17f, 0.14f, 3.55f) * scale, Enamel, yaw);
        batch.Cylinder(P(0, 1.45f, 0.8f), 0.094f * scale, 0.052f * scale, 12f * scale, 6, Aluminum);
        Beam(batch, P(0, 2.25f, -3.4f), P(0, 2.25f, 0.8f), 0.23f * scale, 0.32f * scale, canvas);
        Vector3 tip = P(0, 13.4f, 0.8f);
        foreach (float z in new[] { -4.95f, 4.95f })
        {
            Vector3 end = P(0, 1f, z);
            Vector3 wire = across * 0.018f;
            batch.Quad(tip - wire, tip + wire, end + wire, end - wire, Aluminum);
        }
    }

    private static void AddJet(RaceWorld world, Vector3 nozzle)
    {
        // A 52 m/s jet peaks ~138 m above its nozzle. Crosswind splits the falling veil from the core.
        var spray = new ShaderMaterial { Shader = new Shader { Code = """
            shader_type spatial;
            render_mode cull_disabled, depth_draw_never, blend_mix, diffuse_lambert_wrap, specular_disabled;
            varying float opacity;
            void vertex() {
                float altitude = clamp((MODEL_MATRIX[3].y - 6.62) / 138.0, 0.0, 1.0);
                float diameter = mix(1.25, 6.5, altitude * altitude);
                float drift = abs(MODEL_MATRIX[3].x - 1000.7);
                float veil = smoothstep(5.0, 21.0, drift);
                diameter += 5.5 * veil;
                opacity = mix(0.42, 0.075, altitude) * mix(1.0, 0.21, veil);
                MODELVIEW_MATRIX = VIEW_MATRIX * mat4(INV_VIEW_MATRIX[0], INV_VIEW_MATRIX[1], INV_VIEW_MATRIX[2], MODEL_MATRIX[3]);
                MODELVIEW_NORMAL_MATRIX = mat3(MODELVIEW_MATRIX);
                VERTEX.xy *= vec2(diameter, diameter * 1.6 + 3.0);
            }
            void fragment() {
                vec2 p = UV * 2.0 - 1.0;
                float radial = max(0.0, 1.0 - dot(p,p));
                ALBEDO = vec3(0.9, 0.96, 1.0);
                EMISSION = vec3(0.17, 0.20, 0.23);
                ALPHA = radial * radial * opacity;
            }
            """ } };
        world.AddChild(new GpuParticles3D
        {
            Name = "JetDEau",
            Position = nozzle,
            Amount = 2100,
            Lifetime = 10.7,
            Preprocess = 10.7,
            FixedFps = 30,
            Interpolate = true,
            LocalCoords = true,
            ProcessMaterial = new ParticleProcessMaterial
            {
                Direction = Vector3.Up,
                Spread = 0.85f,
                InitialVelocityMin = 50.8f,
                InitialVelocityMax = 52.2f,
                Gravity = new Vector3(0.4f, -9.81f, -0.12f),
            },
            DrawPass1 = new QuadMesh { Size = Vector2.One, Material = spray },
            VisibilityAabb = new Aabb(new Vector3(-15, -12, -25), new Vector3(58, 166, 45)),
            VisibilityRangeEnd = 1850f,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Emitting = true,
        });
    }
}
