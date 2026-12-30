using Godot;
using System;

namespace ApexOverflowNative;

/// <summary>Full resolution racing deck, including both drainage channels and shoulders.</summary>
internal static class SwissRoadSurface
{
    private const int Steps = 4, LanesAcross = 24, ShoulderSteps = 4;
    private const int Columns = LanesAcross + 2 * ShoulderSteps + 1;
    private const int SegmentsPerBlock = 128;
    internal const float Deck = 0.035f;
    internal const float LineHeight = Deck + .025f;

    // Keep the surface below the history overlay (+10 mm) and the survey paint.
    // The four shallow wheel ruts follow the same lateral UVs as the asphalt shader.
    private static float Profile(float u)
    {
        if (u < 0f || u > 1f) return 0f;
        float x = Mathf.Min(u, 1f - u);
        float rut = Mathf.Min(Mathf.Abs(x - .155f), Mathf.Abs(x - .365f)) / .04f;
        return .006f * (4f * x * (1f - x)) - .004f * Mathf.Exp(-rut * rut);
    }

    internal static void Build(RaceWorld world, ShaderMaterial material, Color tint)
    {
        var route = world.Route;
        var samples = route.Samples;
        int segments = route.Closed ? samples.Length : samples.Length - 1;
        int blocks = 0;
        var blendShapes = new Godot.Collections.Array<Godot.Collections.Array>();
        using var lods = new Godot.Collections.Dictionary();
        var section = new float[Columns];
        for (int col = 0; col < Columns; col++) section[col] = Profile((col - ShoulderSteps) / (float)LanesAcross);
        for (int start = 0; start < segments; start += SegmentsPerBlock)
        {
            int rows = Math.Min(SegmentsPerBlock, segments - start) * Steps + 1;
            int count = rows * Columns;
            var vertices = new Vector3[count];
            var normals = new Vector3[count];
            var colors = new Color[count];
            var uv = new Vector2[count];
            var indices = new int[(rows - 1) * (Columns - 1) * 6];
            int cursor = 0;
            for (int row = 0; row < rows; row++)
            {
                int segment = start + row / Steps;
                var a = samples[segment % samples.Length];
                var b = samples[(segment + 1) % samples.Length];
                float t = (row % Steps) / (float)Steps;
                var center = a.Pos.Lerp(b.Pos, t);
                var right = a.Right.Lerp(b.Right, t);
                float half = Mathf.Lerp(route.HalfWidthAt(a.S), route.HalfWidthAt(b.S), t);
                float along = (segment + t) * route.Ds;
                float wear = .85f + .15f * Mathf.Cos((segment == segments && route.Closed ? 0f : along) * .43f);
                for (int col = 0; col < Columns; col++)
                {
                    int k = row * Columns + col;
                    int side = Math.Min(col, Columns - 1 - col);
                    float u = (col - ShoulderSteps) / (float)LanesAcross;
                    float lateral = (u * 2f - 1f) * half;
                    float lift = section[col] * wear;
                    if (side < ShoulderSteps)
                    {
                        float distance = side switch { 0 => GenevaCircuit.Shoulder, 1 => .72f, 2 => .32f, _ => .15f };
                        lateral = Mathf.Sign(lateral) * (half + distance);
                        lift = side switch { 0 => 0f, 1 => -.006f, 2 => -.009f, _ => -.004f };
                    }
                    vertices[k] = center + right * lateral + Vector3.Up * (Deck + lift);
                    // One asphalt mix all the way to the rail. Only geometry changes at the drain.
                    colors[k] = tint;
                    uv[k] = new Vector2(.5f + lateral / (2f * half), along / 3.6f);
                    if (row == 0 || col == 0) continue;
                    indices[cursor++] = k - Columns - 1;
                    indices[cursor++] = k - Columns;
                    indices[cursor++] = k;
                    indices[cursor++] = k - Columns - 1;
                    indices[cursor++] = k;
                    indices[cursor++] = k - 1;
                }
                for (int col = 0; col < Columns; col++)
                {
                    int k = row * Columns + col;
                    var across = vertices[col == Columns - 1 ? k : k + 1] - vertices[col == 0 ? k : k - 1];
                    normals[k] = right.Cross(Vector3.Up).Cross(across).Normalized();
                }
            }
            using var data = new Godot.Collections.Array();
            data.Resize((int)Mesh.ArrayType.Max);
            data[(int)Mesh.ArrayType.Vertex] = vertices;
            data[(int)Mesh.ArrayType.Normal] = normals;
            data[(int)Mesh.ArrayType.Color] = colors;
            data[(int)Mesh.ArrayType.TexUV] = uv;
            data[(int)Mesh.ArrayType.Index] = indices;
            var mesh = new ArrayMesh();
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, data, blendShapes, lods);
            world.AddChild(new MeshInstance3D { Name = $"RoadSurface_{blocks++}", Mesh = mesh,
                MaterialOverride = material, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        }
        GC.KeepAlive(blendShapes);
        GD.Print($"[SwissRoad] blocks={blocks} triangles={segments * Steps * (Columns - 1) * 2} step={route.Ds / Steps:F3}m strips={Columns - 1}");
    }
}
