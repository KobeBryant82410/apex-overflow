using Godot;
using System;

namespace ApexOverflowNative;

// World-space erosion is shared by the renderer and procedural placement.
internal static class NaturalTerrain
{
    private static readonly FastNoiseLite Erosion = new()
    {
        Seed = 681, Frequency = .008f, FractalOctaves = 4, FractalGain = .46f,
        FractalType = FastNoiseLite.FractalTypeEnum.Ridged,
        DomainWarpEnabled = true, DomainWarpFrequency = .009f, DomainWarpAmplitude = 19f
    };

    internal static float Relief(Vector3 p, TrackTheme theme)
    {
        float x = p.X * .85f + p.Z * .53f, z = p.Z * .85f - p.X * .53f;
        float gully = Erosion.GetNoise2D(x * 1.65f, z * .75f);
        float fissure = Erosion.GetNoise2D(x * 4.8f, z * 2.7f);
        float rock = gully + .28f * fissure;
        return theme switch
        {
            TrackTheme.Alpine => 14f * rock + 6f * Mathf.SmoothStep(.06f,.38f,rock),
            TrackTheme.Redwood => 6f * gully + 2.6f * fissure,
            _ => rock * 5f + 3.7f * Mathf.SmoothStep(.1f,.32f,rock) + 2.3f*fissure
        };
    }

    internal const int CanyonStep = 3;
    internal static readonly float[] CanyonRows = MakeRows();
    private static float[] MakeRows()
    {
        var rows = new System.Collections.Generic.List<float>();
        for (int r = 96; r < 520; r += r < 340 ? 7 : 12) rows.Add(r);
        rows.Add(520);
        return rows.ToArray();
    }

    internal static float CanyonHeight(Vector3 p, float lat)
    {
        float apron = Mathf.SmoothStep(96, 192, lat) * (1 - Mathf.SmoothStep(364,520,lat));
        float mass = Erosion.GetNoise2D(p.X * .39f, p.Z * .32f);
        float bed = 11 + mass * 23 + Relief(p, TrackTheme.Dune);
        float shelf = Mathf.Floor(bed / 9f);
        float fraction = bed / 9f - shelf;
        float terrace = 9f * (shelf + Mathf.SmoothStep(.30f,.70f,fraction));
        return apron * Mathf.Max(0, Mathf.Lerp(bed,terrace,.66f));
    }

    // Duplicate just the boundary ring. Original normals match across all tile edges.
    internal static void Submit(Node3D parent, string name, Material material, int width,
        int intervals, int tileSize, Vector3[] vertices, Vector3[] normals, Color[] colors, Vector2[] uvs)
    {
        for (int start = 0; start < intervals; start += tileSize)
        {
            int length = Math.Min(tileSize, intervals - start);
            int count = (length + 1) * width;
            T[] Slice<T>(T[] source)
            {
                var data = new T[count];
                int offset = start * width;
                int first = Math.Min(count, source.Length - offset);
                Array.Copy(source, offset, data, 0, first);
                if (first < count) Array.Copy(source, 0, data, first, count - first);
                return data;
            }
            var indices = new int[length * (width - 1) * 6];
            int ptr = 0;
            for (int row = 0; row < length; row++)
            for (int col = 0; col < width - 1; col++)
            {
                int a = row * width + col, b = a + width;
                indices[ptr++] = a; indices[ptr++] = b; indices[ptr++] = a + 1;
                indices[ptr++] = b; indices[ptr++] = b + 1; indices[ptr++] = a + 1;
            }
            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = Slice(vertices);
            arrays[(int)Mesh.ArrayType.Normal] = Slice(normals);
            arrays[(int)Mesh.ArrayType.Color] = Slice(colors);
            arrays[(int)Mesh.ArrayType.TexUV] = Slice(uvs);
            arrays[(int)Mesh.ArrayType.Index] = indices;
            var mesh = new ArrayMesh();
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            parent.AddChild(new MeshInstance3D {
                Name = start == 0 ? name : $"{name}_{start}", Mesh = mesh, MaterialOverride = material,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            });
        }
    }
}
