using Godot;
using System;
using System.Collections.Generic;

namespace ApexOverflowNative;

/// <summary>轻量三角形合批工具：道路、地形、岩层与城市体量全部合并为少量 draw call。</summary>
public sealed class MeshBatch
{
    private readonly List<Vector3> _vertices = new();
    private readonly List<Vector3> _normals = new();
    private readonly List<Vector2> _uv = new();
    private readonly List<Color> _colors = new();
    private readonly List<int> _indices = new();
    public bool IsEmpty => _indices.Count == 0;

    private void Vertex(Vector3 position, Vector3 normal, Vector2 uv, Color color)
    {
        _vertices.Add(position);
        _normals.Add(normal);
        _uv.Add(uv);
        _colors.Add(color);
    }

    public void Tri(Vector3 a, Vector3 b, Vector3 c, Color color, Vector3? desiredNormal = null)
    {
        Vector3 n = (b - a).Cross(c - a);
        if (n.LengthSquared() < 1e-10f) return;
        n = n.Normalized();
        if (desiredNormal.HasValue && n.Dot(desiredNormal.Value) < 0f)
        {
            (b, c) = (c, b);
            n = -n;
        }
        int first = _vertices.Count;
        Vertex(a, n, new Vector2(0f, 0f), color);
        Vertex(b, n, new Vector2(1f, 0f), color);
        Vertex(c, n, new Vector2(0.5f, 1f), color);
        _indices.Add(first);
        _indices.Add(first + 1);
        _indices.Add(first + 2);
    }

    public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color color, Vector3? desiredNormal = null)
    {
        QuadUV(a, b, c, d, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f), color, desiredNormal);
    }

    public void QuadUV(Vector3 a, Vector3 b, Vector3 c, Vector3 d,
        Vector2 ua, Vector2 ub, Vector2 uc, Vector2 ud, Color color, Vector3? desiredNormal = null)
    {
        Vector3 n = (b - a).Cross(c - a);
        if (n.LengthSquared() < 1e-10f) n = (c - a).Cross(d - a);
        if (n.LengthSquared() < 1e-10f) return;
        n = n.Normalized();
        if (desiredNormal.HasValue && n.Dot(desiredNormal.Value) < 0f)
        {
            (b, d) = (d, b);
            (ub, ud) = (ud, ub);
            n = -n;
        }
        // Keep ABC, DAC winding and share only within one face to preserve UV and normal seams.
        int first = _vertices.Count;
        Vertex(a, n, ua, color);
        Vertex(b, n, ub, color);
        Vertex(c, n, uc, color);
        Vertex(d, n, ud, color);
        _indices.Add(first);
        _indices.Add(first + 1);
        _indices.Add(first + 2);
        _indices.Add(first + 3);
        _indices.Add(first);
        _indices.Add(first + 2);
    }

    public void Box(Vector3 center, Vector3 size, Color color, float yaw = 0f)
    {
        Vector3 h = size * 0.5f;
        float cs = Mathf.Cos(yaw), sn = Mathf.Sin(yaw);
        Vector3 R(Vector3 p) => new(center.X + p.X * cs + p.Z * sn, center.Y + p.Y, center.Z - p.X * sn + p.Z * cs);
        Vector3 p000 = R(new Vector3(-h.X, -h.Y, -h.Z));
        Vector3 p001 = R(new Vector3(-h.X, -h.Y, h.Z));
        Vector3 p010 = R(new Vector3(-h.X, h.Y, -h.Z));
        Vector3 p011 = R(new Vector3(-h.X, h.Y, h.Z));
        Vector3 p100 = R(new Vector3(h.X, -h.Y, -h.Z));
        Vector3 p101 = R(new Vector3(h.X, -h.Y, h.Z));
        Vector3 p110 = R(new Vector3(h.X, h.Y, -h.Z));
        Vector3 p111 = R(new Vector3(h.X, h.Y, h.Z));
        Vector3 ax = new(cs, 0f, -sn);
        Vector3 az = new(sn, 0f, cs);
        Quad(p001, p101, p111, p011, color, az);
        Quad(p100, p000, p010, p110, color, -az);
        Quad(p101, p100, p110, p111, color, ax);
        Quad(p000, p001, p011, p010, color, -ax);
        Quad(p010, p011, p111, p110, color, Vector3.Up);
        Quad(p000, p100, p101, p001, color, Vector3.Down);
    }

    public void Cylinder(Vector3 baseCenter, float rBottom, float rTop, float height, int sides, Color color, float yaw = 0f, bool cap = true)
    {
        sides = Mathf.Max(3, sides);
        Vector3 topCenter = baseCenter + Vector3.Up * height;
        for (int i = 0; i < sides; i++)
        {
            float a0 = Tau * i / sides + yaw;
            float a1 = Tau * (i + 1) / sides + yaw;
            Vector3 d0 = new(Mathf.Cos(a0), 0f, Mathf.Sin(a0));
            Vector3 d1 = new(Mathf.Cos(a1), 0f, Mathf.Sin(a1));
            Vector3 b0 = baseCenter + d0 * rBottom;
            Vector3 b1 = baseCenter + d1 * rBottom;
            Vector3 t0 = topCenter + d0 * rTop;
            Vector3 t1 = topCenter + d1 * rTop;
            Vector3 radial = (d0 + d1).Normalized();
            if (rTop < 0.001f)
            {
                Tri(b0, b1, topCenter, color, radial);
            }
            else
            {
                Quad(b0, b1, t1, t0, color, radial);
                if (cap) Tri(topCenter, t0, t1, color, Vector3.Up);
            }
        }
    }

    public void Cone(Vector3 baseCenter, float radius, float height, int sides, Color color, float yaw = 0f)
        => Cylinder(baseCenter, radius, 0f, height, sides, color, yaw, false);

    public void Rock(Vector3 center, Vector3 size, int seed, Color color, int sides = 12, int tiers = 4)
    {
        var rng = new Random(seed);
        sides = Mathf.Max(7, sides);
        tiers = Mathf.Max(2, tiers);
        float[] radii = new float[tiers + 1];
        for (int k = 0; k <= tiers; k++)
        {
            float f = k / (float)tiers;
            radii[k] = Mathf.Sin(Mathf.Clamp(f, 0.04f, 0.96f) * Mathf.Pi) * (0.82f + (float)rng.NextDouble() * 0.34f);
        }
        var phase = new float[tiers + 1, sides + 1];
        for (int k = 0; k <= tiers; k++)
        {
            for (int i = 0; i <= sides; i++)
                phase[k, i] = 0.84f + (float)rng.NextDouble() * 0.34f;
            // 环向首尾使用同一扰动，封闭经线接缝；否则绕石一周会留下可见裂口。
            phase[k, sides] = phase[k, 0];
        }
        for (int k = 0; k < tiers; k++)
        {
            float y0 = center.Y - size.Y * 0.5f + size.Y * k / tiers;
            float y1 = center.Y - size.Y * 0.5f + size.Y * (k + 1) / tiers;
            float r0 = radii[k], r1 = radii[k + 1];
            for (int i = 0; i < sides; i++)
            {
                float a0 = Tau * i / sides, a1 = Tau * (i + 1) / sides;
                Vector3 n0 = new(Mathf.Cos(a0), 0f, Mathf.Sin(a0));
                Vector3 n1 = new(Mathf.Cos(a1), 0f, Mathf.Sin(a1));
                Vector3 p00 = new(center.X + n0.X * size.X * 0.5f * r0 * phase[k, i], y0, center.Z + n0.Z * size.Z * 0.5f * r0 * phase[k, i]);
                Vector3 p10 = new(center.X + n1.X * size.X * 0.5f * r0 * phase[k, i + 1], y0, center.Z + n1.Z * size.Z * 0.5f * r0 * phase[k, i + 1]);
                Vector3 p01 = new(center.X + n0.X * size.X * 0.5f * r1 * phase[k + 1, i], y1, center.Z + n0.Z * size.Z * 0.5f * r1 * phase[k + 1, i]);
                Vector3 p11 = new(center.X + n1.X * size.X * 0.5f * r1 * phase[k + 1, i + 1], y1, center.Z + n1.Z * size.Z * 0.5f * r1 * phase[k + 1, i + 1]);
                Vector3 radial = (n0 + n1).Normalized() + Vector3.Up * (0.12f * (k - tiers * 0.5f));
                Color shade = color.Darkened(0.12f * (1f - k / (float)tiers));
                Quad(p00, p10, p11, p01, shade, radial.Normalized());
            }
        }
        // 上下封口补齐为闭合岩壳，避免仰视/坡面视角只剩一圈侧面。
        float bottomY = center.Y - size.Y * 0.5f;
        float topY = center.Y + size.Y * 0.5f;
        Vector3 bottomCenter = new(center.X, bottomY, center.Z);
        Vector3 topCenter = new(center.X, topY, center.Z);
        for (int i = 0; i < sides; i++)
        {
            float a0 = Tau * i / sides, a1 = Tau * (i + 1) / sides;
            Vector3 b0 = new(center.X + Mathf.Cos(a0) * size.X * 0.5f * radii[0] * phase[0, i], bottomY,
                center.Z + Mathf.Sin(a0) * size.Z * 0.5f * radii[0] * phase[0, i]);
            Vector3 b1 = new(center.X + Mathf.Cos(a1) * size.X * 0.5f * radii[0] * phase[0, i + 1], bottomY,
                center.Z + Mathf.Sin(a1) * size.Z * 0.5f * radii[0] * phase[0, i + 1]);
            Vector3 t0 = new(center.X + Mathf.Cos(a0) * size.X * 0.5f * radii[tiers] * phase[tiers, i], topY,
                center.Z + Mathf.Sin(a0) * size.Z * 0.5f * radii[tiers] * phase[tiers, i]);
            Vector3 t1 = new(center.X + Mathf.Cos(a1) * size.X * 0.5f * radii[tiers] * phase[tiers, i + 1], topY,
                center.Z + Mathf.Sin(a1) * size.Z * 0.5f * radii[tiers] * phase[tiers, i + 1]);
            Tri(bottomCenter, b1, b0, color.Darkened(0.18f), Vector3.Down);
            Tri(topCenter, t0, t1, color.Lightened(0.08f), Vector3.Up);
        }
    }

    public ArrayMesh BuildMesh(string resourceName = "MeshBatch")
    {
        var mesh = new ArrayMesh { ResourceName = resourceName };
        if (_vertices.Count == 0) return mesh;
        using var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = _vertices.ToArray();
        arrays[(int)Mesh.ArrayType.Normal] = _normals.ToArray();
        arrays[(int)Mesh.ArrayType.TexUV] = _uv.ToArray();
        arrays[(int)Mesh.ArrayType.Color] = _colors.ToArray();
        arrays[(int)Mesh.ArrayType.Index] = _indices.ToArray();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }

    public MeshInstance3D Commit(Node parent, string name, Material material, bool castShadow = true, bool receiveShadow = true)
    {
        ArrayMesh mesh = BuildMesh(name);
        var mi = new MeshInstance3D
        {
            Name = name,
            Mesh = mesh,
            MaterialOverride = material,
            CastShadow = castShadow ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off,
        };
        parent.AddChild(mi);
        return mi;
    }

    private const float Tau = MathF.PI * 2f;

    public static StandardMaterial3D VertexColorMaterial(float roughness = 0.78f, float metallic = 0f, bool cullDisabled = true)
    {
        var mat = new StandardMaterial3D
        {
            AlbedoColor = Colors.White,
            Roughness = roughness,
            Metallic = metallic,
            VertexColorUseAsAlbedo = true,
            CullMode = cullDisabled ? BaseMaterial3D.CullModeEnum.Disabled : BaseMaterial3D.CullModeEnum.Back,
        };
        return mat;
    }

    public static StandardMaterial3D SolidMaterial(Color color, float roughness = 0.65f, float metallic = 0f)
    {
        return new StandardMaterial3D
        {
            AlbedoColor = color,
            Roughness = roughness,
            Metallic = metallic,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        };
    }

    public static StandardMaterial3D EmissiveMaterial(Color color, float energy = 3.5f, float roughness = 0.3f)
    {
        return new StandardMaterial3D
        {
            AlbedoColor = color.Darkened(0.35f),
            Roughness = roughness,
            EmissionEnabled = true,
            Emission = color,
            EmissionEnergyMultiplier = energy,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        };
    }
}
