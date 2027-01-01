using Godot;
using System;
using System.Collections.Generic;

namespace ApexOverflowNative;

internal sealed class RouteClearance
{
    private const float Cell = 64f;
    private readonly Dictionary<(int X, int Z), List<Vector2>> _grid = new();
    private readonly List<Vector2> _all = new();

    public RouteClearance(TrackRoute route)
    {
        int stride = Math.Max(1, route.Samples.Length / 1400);
        for (int i = 0; i < route.Samples.Length; i += stride)
        {
            RouteSample smp = route.Samples[i];
            var p = new Vector2(smp.Pos.X, smp.Pos.Z);
            _all.Add(p);
            var key = ((int)MathF.Floor(p.X / Cell), (int)MathF.Floor(p.Y / Cell));
            if (!_grid.TryGetValue(key, out List<Vector2>? bucket))
                _grid[key] = bucket = new List<Vector2>();
            bucket.Add(p);
        }
    }

    public float Distance(Vector3 p)
    {
        int cx = (int)MathF.Floor(p.X / Cell);
        int cz = (int)MathF.Floor(p.Z / Cell);
        float best = float.MaxValue;
        float bestSq = float.MaxValue;
        for (int dx = -2; dx <= 2; dx++)
        for (int dz = -2; dz <= 2; dz++)
        {
            if (!_grid.TryGetValue((cx + dx, cz + dz), out List<Vector2>? bucket)) continue;
            for (int i = 0; i < bucket.Count; i++)
            {
                float ddx = bucket[i].X - p.X, ddz = bucket[i].Y - p.Z;
                float d = ddx * ddx + ddz * ddz;
                if (d < bestSq) { bestSq = d; best = MathF.Sqrt(d); }
            }
        }
        if (best < float.MaxValue) return best;
        for (int i = 0; i < _all.Count; i++)
        {
            float ddx = _all[i].X - p.X, ddz = _all[i].Y - p.Z;
            float d = ddx * ddx + ddz * ddz;
            if (d < bestSq) { bestSq = d; best = MathF.Sqrt(d); }
        }
        return best;
    }

    public float NearestSample(Vector3 p, TrackRoute route, out int sampleIndex)
    {
        sampleIndex = 0;
        float best = float.MaxValue;
        int count = route.Samples.Length;
        for (int i = 0; i < count; i += 6)
        {
            Vector3 s = route.Samples[i].Pos;
            float dx = s.X - p.X, dz = s.Z - p.Z;
            float d = dx * dx + dz * dz;
            if (d < best) { best = d; sampleIndex = i; }
        }
        return MathF.Sqrt(best);
    }
}

/// <summary>
/// 路线折线的精确 XZ 距离探针：线段写入空间网格，路侧对象用 O(1) 网格查询得到像素级净空，
/// 避免粗采样把“已经压到路缘”的对象误判为安全。远离城区的对象回退为保守下界 64m。
/// </summary>
internal sealed class RoutePolylineClearance
{
    private const float Cell = 64f;
    private readonly TrackRoute _route;
    private readonly int _count;
    private readonly int _minCellX;
    private readonly int _minCellZ;
    private readonly int _gridWidth;
    private readonly int _gridHeight;
    private readonly List<int>?[] _cells;

    public RoutePolylineClearance(TrackRoute route)
    {
        _route = route;
        _count = route.Samples.Length;
        float minX = float.MaxValue, minZ = float.MaxValue;
        float maxX = float.MinValue, maxZ = float.MinValue;
        for (int i = 0; i < _count; i++)
        {
            Vector3 p = route.Samples[i].Pos;
            minX = MathF.Min(minX, p.X);
            minZ = MathF.Min(minZ, p.Z);
            maxX = MathF.Max(maxX, p.X);
            maxZ = MathF.Max(maxZ, p.Z);
        }
        _minCellX = (int)MathF.Floor(minX / Cell) - 1;
        _minCellZ = (int)MathF.Floor(minZ / Cell) - 1;
        int maxCellX = (int)MathF.Floor(maxX / Cell) + 1;
        int maxCellZ = (int)MathF.Floor(maxZ / Cell) + 1;
        _gridWidth = maxCellX - _minCellX + 1;
        _gridHeight = maxCellZ - _minCellZ + 1;
        _cells = new List<int>?[Math.Max(0, _gridWidth * _gridHeight)];
        int segments = route.Closed ? _count : Math.Max(0, _count - 1);
        for (int i = 0; i < segments; i++)
        {
            Vector3 a = route.Samples[i].Pos;
            Vector3 b = route.Samples[(i + 1) % _count].Pos;
            int x0 = (int)MathF.Floor(MathF.Min(a.X, b.X) / Cell);
            int x1 = (int)MathF.Floor(MathF.Max(a.X, b.X) / Cell);
            int z0 = (int)MathF.Floor(MathF.Min(a.Z, b.Z) / Cell);
            int z1 = (int)MathF.Floor(MathF.Max(a.Z, b.Z) / Cell);
            for (int x = x0; x <= x1; x++)
            for (int z = z0; z <= z1; z++)
            {
                int lx = x - _minCellX;
                int lz = z - _minCellZ;
                if ((uint)lx >= (uint)_gridWidth || (uint)lz >= (uint)_gridHeight) continue;
                int index = lz * _gridWidth + lx;
                List<int>? bucket = _cells[index];
                if (bucket == null) _cells[index] = bucket = new List<int>();
                bucket.Add(i);
            }
        }
    }

    public float Distance(Vector3 p)
        => Query(p, out _, out _);

    /// <summary>
    /// 2D OBB 与路线折线的保守相交测试：只有线段进入“OBB + threshold”才继续逐顶点检查。
    /// 相比只测盒子中心距离，可避免把 300 米高楼的百万顶点全部扫一遍；相比只测八个角，
    /// 又不会漏掉从盒子内部穿过的弯道路段。
    /// </summary>
    public bool MayIntersectObbXZ(
        float centerX, float centerZ, Vector2 axisX, Vector2 axisZ,
        float halfX, float halfZ, float threshold)
    {
        float margin = threshold + 0.05f;
        float ex = halfX + margin;
        float ez = halfZ + margin;
        float extentX = MathF.Abs(axisX.X) * ex + MathF.Abs(axisZ.X) * ez;
        float extentZ = MathF.Abs(axisX.Y) * ex + MathF.Abs(axisZ.Y) * ez;
        int x0 = (int)MathF.Floor((centerX - extentX) / Cell) - _minCellX;
        int x1 = (int)MathF.Floor((centerX + extentX) / Cell) - _minCellX;
        int z0 = (int)MathF.Floor((centerZ - extentZ) / Cell) - _minCellZ;
        int z1 = (int)MathF.Floor((centerZ + extentZ) / Cell) - _minCellZ;
        x0 = Math.Max(0, x0);
        x1 = Math.Min(_gridWidth - 1, x1);
        z0 = Math.Max(0, z0);
        z1 = Math.Min(_gridHeight - 1, z1);
        if (x0 > x1 || z0 > z1) return false;

        int segments = _route.Closed ? _count : Math.Max(0, _count - 1);
        float boxMinX = -halfX - margin, boxMaxX = halfX + margin;
        float boxMinZ = -halfZ - margin, boxMaxZ = halfZ + margin;
        for (int z = z0; z <= z1; z++)
        for (int x = x0; x <= x1; x++)
        {
            List<int>? bucket = _cells[z * _gridWidth + x];
            if (bucket == null) continue;
            for (int k = 0; k < bucket.Count; k++)
            {
                int i = bucket[k];
                if ((uint)i >= (uint)segments) continue;
                Vector3 a = _route.Samples[i].Pos;
                Vector3 b = _route.Samples[(i + 1) % _count].Pos;
                float adx = a.X - centerX, adz = a.Z - centerZ;
                float bdx = b.X - centerX, bdz = b.Z - centerZ;
                float ax = adx * axisX.X + adz * axisX.Y;
                float az = adx * axisZ.X + adz * axisZ.Y;
                float bx = bdx * axisX.X + bdz * axisX.Y;
                float bz = bdx * axisZ.X + bdz * axisZ.Y;
                if (SegmentIntersectsAabb(ax, az, bx, bz, boxMinX, boxMaxX, boxMinZ, boxMaxZ))
                    return true;
            }
        }
        return false;
    }

    private static bool SegmentIntersectsAabb(
        float ax, float az, float bx, float bz,
        float minX, float maxX, float minZ, float maxZ)
    {
        float t0 = 0f, t1 = 1f;
        float dx = bx - ax, dz = bz - az;
        if (!ClipSlab(ax, dx, minX, maxX, ref t0, ref t1)) return false;
        if (!ClipSlab(az, dz, minZ, maxZ, ref t0, ref t1)) return false;
        return t0 <= t1;
    }

    private static bool ClipSlab(float origin, float delta, float min, float max, ref float t0, ref float t1)
    {
        if (MathF.Abs(delta) < 1e-7f) return origin >= min && origin <= max;
        float inv = 1f / delta;
        float near = (min - origin) * inv;
        float far = (max - origin) * inv;
        if (near > far) (near, far) = (far, near);
        t0 = MathF.Max(t0, near);
        t1 = MathF.Min(t1, far);
        return t0 <= t1;
    }

    public float Query(Vector3 p, out float roadY, out float routeS)
    {
        roadY = p.Y;
        routeS = 0f;
        int cx = (int)MathF.Floor(p.X / Cell);
        int cz = (int)MathF.Floor(p.Z / Cell);
        float bestSq = float.MaxValue;
        int bestSegment = -1;
        float bestT = 0f;
        int baseX = cx - _minCellX;
        int baseZ = cz - _minCellZ;
        for (int dx = -1; dx <= 1; dx++)
        for (int dz = -1; dz <= 1; dz++)
        {
            int gx = baseX + dx;
            int gz = baseZ + dz;
            if ((uint)gx >= (uint)_gridWidth || (uint)gz >= (uint)_gridHeight) continue;
            List<int>? bucket = _cells[gz * _gridWidth + gx];
            if (bucket == null) continue;
            for (int k = 0; k < bucket.Count; k++)
            {
                int i = bucket[k];
                Vector3 a = _route.Samples[i].Pos;
                Vector3 b = _route.Samples[(i + 1) % _count].Pos;
                float vx = b.X - a.X, vz = b.Z - a.Z;
                float wx = p.X - a.X, wz = p.Z - a.Z;
                float vv = vx * vx + vz * vz;
                float t = vv > 1e-8f ? Mathf.Clamp((wx * vx + wz * vz) / vv, 0f, 1f) : 0f;
                float rx = wx - vx * t, rz = wz - vz * t;
                float d = rx * rx + rz * rz;
                if (d < bestSq)
                {
                    bestSq = d;
                    bestSegment = i;
                    bestT = t;
                }
            }
        }
        if (bestSegment >= 0)
        {
            Vector3 a = _route.Samples[bestSegment].Pos;
            Vector3 b = _route.Samples[(bestSegment + 1) % _count].Pos;
            roadY = Mathf.Lerp(a.Y, b.Y, bestT);
            routeS = (bestSegment + bestT) * _route.Ds;
        }
        // 3×3 邻域覆盖至少 64m；没有命中说明对象远在路侧，64m 已远高于所有净空阈值。
        return bestSq < float.MaxValue ? MathF.Sqrt(bestSq) : Cell;
    }
}

internal sealed class ReservedZone
{
    public Vector3 Center;
    public float Rx, Rz;
    public bool Rectangular;
    public float Extra;

    public bool Contains(Vector3 p, float pad = 0f)
    {
        float dx = p.X - Center.X, dz = p.Z - Center.Z;
        float ex = Rx + Extra + pad, ez = Rz + Extra + pad;
        if (Rectangular) return MathF.Abs(dx) < ex && MathF.Abs(dz) < ez;
        if (ex <= 0f || ez <= 0f) return false;
        float qx = dx / ex, qz = dz / ez;
        return qx * qx + qz * qz < 1f;
    }
}

internal sealed class OccupiedGrid
{
    private const float Cell = 72f;
    private readonly Dictionary<(int X, int Z), List<(Vector3 P, float R)>> _grid = new();

    public void Add(Vector3 p, float radius)
    {
        var key = ((int)MathF.Floor(p.X / Cell), (int)MathF.Floor(p.Z / Cell));
        if (!_grid.TryGetValue(key, out var bucket)) _grid[key] = bucket = new List<(Vector3, float)>();
        bucket.Add((p, radius));
    }

    public bool Overlaps(Vector3 p, float radius, float gap = 1.5f)
    {
        int cx = (int)MathF.Floor(p.X / Cell);
        int cz = (int)MathF.Floor(p.Z / Cell);
        for (int dx = -2; dx <= 2; dx++)
        for (int dz = -2; dz <= 2; dz++)
        {
            if (!_grid.TryGetValue((cx + dx, cz + dz), out var bucket)) continue;
            for (int i = 0; i < bucket.Count; i++)
            {
                float rr = radius + bucket[i].R + gap;
                float ex = bucket[i].P.X - p.X, ez = bucket[i].P.Z - p.Z;
                if (ex * ex + ez * ez < rr * rr) return true;
            }
        }
        return false;
    }
}

/// <summary>
/// 高密度城市立面合批：四个侧面按真实尺寸展开模块化 UV，片元着色器生成窗格、
/// 玻璃幕墙、砖石分缝和底层店面，避免为每扇窗增加独立几何体。
/// </summary>
internal sealed class FacadeBatch
{
    private readonly SurfaceTool _st = new();
    private bool _streetChannels;
    private int _vertCount;
    public bool IsEmpty => _vertCount == 0;

    public FacadeBatch() => _st.Begin(Mesh.PrimitiveType.Triangles);

    private static Vector3 Rot(float x, float y, float z, float yaw)
    {
        float c = MathF.Cos(yaw), s = MathF.Sin(yaw);
        return new Vector3(x * c + z * s, y, -x * s + z * c);
    }

    public static Color EncodeStyle(Color wall, int style)
        => new(wall.R, wall.G, wall.B, (Mathf.Clamp(style, 0, 7) + 0.5f) / 8f);

    private void Vert(Vector3 world, Vector3 normal, Vector2 uv, Color color)
    {
        _vertCount++;
        _st.SetColor(color);
        _st.SetNormal(normal);
        _st.SetUV(uv);
        _st.AddVertex(world);
    }

    private void Quad(Vector3 center, float yaw, Vector3 l0, Vector3 l1, Vector3 l2, Vector3 l3,
        Vector2 u0, Vector2 u1, Vector2 u2, Vector2 u3, Color color, Vector3 localNormal)
    {
        Vector3 n = Rot(localNormal.X, localNormal.Y, localNormal.Z, yaw).Normalized();
        Vector3 a = center + Rot(l0.X, l0.Y, l0.Z, yaw);
        Vector3 b = center + Rot(l1.X, l1.Y, l1.Z, yaw);
        Vector3 c = center + Rot(l2.X, l2.Y, l2.Z, yaw);
        Vector3 d = center + Rot(l3.X, l3.Y, l3.Z, yaw);
        Vert(a, n, u0, color); Vert(b, n, u1, color); Vert(c, n, u2, color);
        Vert(a, n, u0, color); Vert(c, n, u2, color); Vert(d, n, u3, color);
    }

    public void StreetWall(Vector3 a, Vector3 b, float height, Color tint, GenevaFrontage.FacadeStyle style,
        float storey, int wallMaterial, float offset, float perimeter)
    {
        Vector3 top = Vector3.Up * height;
        Vector3 normal = top.Cross(b - a).Normalized();
        float length = a.DistanceTo(b);
        var (bays, margin) = GenevaFrontage.Layout(length);
        float u0 = -margin / GenevaFrontage.Bay, u1 = (length - margin) / GenevaFrontage.Bay;
        float v = height / storey;
        if (!_streetChannels)
        {
            _st.SetCustomFormat(0, SurfaceTool.CustomFormat.Rgba8Unorm);
            _st.SetCustomFormat(1, SurfaceTool.CustomFormat.Rgba8Unorm);
            _st.SetCustomFormat(2, SurfaceTool.CustomFormat.RgFloat);
            _streetChannels = true;
        }
        Vector3 window = style.Opening;
        _st.SetCustom(0, new Color(window.X, window.Y, window.Z, style.Glazing));
        _st.SetCustom(1, new Color(style.Texture, style.ShopChance, ExteriorWallMaterial.EncodeHint(wallMaterial), style.Seed));
        _st.SetCustom(2, new Color(offset + margin, perimeter, 0f));
        _st.SetUV2(new Vector2(bays, v));
        Quad(Vector3.Zero, 0f, a, b, b + top, a + top,
            new(u0, 0), new(u1, 0), new(u1, v), new(u0, v), EncodeStyle(tint, style.Type), normal);
    }

    public void BoxWalls(Vector3 center, float w, float h, float d, float yaw, Color wall, int style, float baseY)
    {
        Color color = EncodeStyle(wall, style);
        float y0 = center.Y - h * 0.5f, y1 = center.Y + h * 0.5f;
        float x0 = -w * 0.5f, x1 = w * 0.5f, z0 = -d * 0.5f, z1 = d * 0.5f;
        float v0 = (y0 - baseY) / 3.2f, v1 = (y1 - baseY) / 3.2f;
        float ux = w / 3.2f, uz = d / 3.2f;
        Vector3 lc = new(center.X, 0f, center.Z);
        // +Z 面
        Quad(lc, yaw, new(x0, y0, z1), new(x1, y0, z1), new(x1, y1, z1), new(x0, y1, z1),
            new(0, v0), new(ux, v0), new(ux, v1), new(0, v1), color, Vector3.Back);
        // -Z 面
        Quad(lc, yaw, new(x1, y0, z0), new(x0, y0, z0), new(x0, y1, z0), new(x1, y1, z0),
            new(0, v0), new(ux, v0), new(ux, v1), new(0, v1), color, Vector3.Forward);
        // +X 面
        Quad(lc, yaw, new(x1, y0, z1), new(x1, y0, z0), new(x1, y1, z0), new(x1, y1, z1),
            new(0, v0), new(uz, v0), new(uz, v1), new(0, v1), color, Vector3.Right);
        // -X 面
        Quad(lc, yaw, new(x0, y0, z0), new(x0, y0, z1), new(x0, y1, z1), new(x0, y1, z0),
            new(0, v0), new(uz, v0), new(uz, v1), new(0, v1), color, Vector3.Left);
    }

    public void GableEnd(Vector3 center, float w, float d, float eaveY, float rise, float yaw,
        bool positiveX, Color wall, int style, float baseY)
    {
        Color color = EncodeStyle(wall, style);
        float x = positiveX ? w * 0.5f : -w * 0.5f;
        Vector3 nLocal = positiveX ? Vector3.Right : Vector3.Left;
        Vector3 n = Rot(nLocal.X, nLocal.Y, nLocal.Z, yaw);
        Vector3 a, b, c;
        Vector2 ua, ub, uc;
        float v0 = (eaveY - baseY) / 3.2f;
        float uEnd = d / 3.2f;
        if (positiveX)
        {
            a = new(x, eaveY, d * 0.5f); b = new(x, eaveY, -d * 0.5f); c = new(x, eaveY + rise, 0f);
            ua = new(0, v0); ub = new(uEnd, v0); uc = new(uEnd * 0.5f, (eaveY + rise - baseY) / 3.2f);
        }
        else
        {
            a = new(x, eaveY, -d * 0.5f); b = new(x, eaveY, d * 0.5f); c = new(x, eaveY + rise, 0f);
            ua = new(0, v0); ub = new(uEnd, v0); uc = new(uEnd * 0.5f, (eaveY + rise - baseY) / 3.2f);
        }
        Vector3 lc = new(center.X, 0f, center.Z);
        Vector3 wa = lc + Rot(a.X, a.Y, a.Z, yaw);
        Vector3 wb = lc + Rot(b.X, b.Y, b.Z, yaw);
        Vector3 wc = lc + Rot(c.X, c.Y, c.Z, yaw);
        Vert(wa, n, ua, color); Vert(wb, n, ub, color); Vert(wc, n, uc, color);
    }

    public MeshInstance3D Commit(Node parent, ShaderMaterial? material = null, bool castShadow = true)
    {
        ArrayMesh mesh = _st.Commit();
        if (material == null)
        {
            material = new ShaderMaterial
            {
                ResourceName = "VisionFacadeMaterial",
                Shader = new Shader { Code = FacadeShaderCode },
            };
            material.SetShaderParameter("seed", 0.173f);
        }
        var mi = new MeshInstance3D
        {
            Name = material.ResourceName == "VisionFacadeMaterial" ? "VisionCityFacades" : material.ResourceName,
            Mesh = mesh,
            MaterialOverride = material,
            CastShadow = castShadow ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off,
        };
        parent.AddChild(mi);
        return mi;
    }

    private const string FacadeShaderCode = """
shader_type spatial;
render_mode cull_back, diffuse_burley, specular_schlick_ggx;

varying vec3 v_base;
varying float v_style;
varying vec3 v_local_n;
uniform float seed = 0.173;

float fhash(vec2 p) {
	vec3 p3 = fract(vec3(p.xyx) * 0.1031);
	p3 += dot(p3, p3.yzx + 33.33);
	return fract((p3.x + p3.y) * p3.z);
}

float fnoise(vec2 p) {
	vec2 i = floor(p), f = fract(p);
	vec2 u = f * f * (3.0 - 2.0 * f);
	return mix(mix(fhash(i), fhash(i + vec2(1.0, 0.0)), u.x),
		mix(fhash(i + vec2(0.0, 1.0)), fhash(i + vec2(1.0, 1.0)), u.x), u.y);
}

void vertex() {
	v_base = COLOR.rgb;
	v_style = floor(COLOR.a * 8.0 + 0.01);
	v_local_n = NORMAL;
}

void fragment() {
	vec3 wall = v_base;
	float macro = fnoise(UV * vec2(0.38, 0.27) + seed * 17.0);
	if (v_local_n.y > 0.55) {
		vec3 roof = wall * (0.50 + 0.08 * macro);
		ALBEDO = roof;
		ROUGHNESS = 0.82;
		METALLIC = 0.10;
		SPECULAR = 0.38;
		EMISSION = roof * vec3(1.0, 0.9, 0.78) * 0.022;
	} else {
	vec2 uv = UV;
	float fwidth_uv = max(fwidth(uv.x), fwidth(uv.y));
	float fine = 1.0 - smoothstep(0.34, 0.95, fwidth_uv);
	float floor_id = floor(uv.y);
	float fy = fract(uv.y);
	float fx = fract(uv.x);
	vec3 glass_cool = mix(vec3(0.040, 0.075, 0.120), vec3(0.22, 0.37, 0.52), smoothstep(0.0, 0.9, fract(uv.y * 0.071 + uv.x * 0.033 + seed)));
	vec3 frame = mix(wall, vec3(0.13, 0.15, 0.16), 0.56);
	vec3 albedo;
	float rough;
	float metal;
	float spec;
	vec3 em = vec3(0.0);

	if (v_style > 1.5 && v_style < 2.5) {
		// 玻璃幕墙：1.6m 宽竖向窗格 + 每层一条楼板压线。
		vec2 cell = vec2(uv.x * 2.0, uv.y);
		vec2 cf = fract(cell);
		float edge_x = min(cf.x, 1.0 - cf.x) * 2.0;
		float edge_y = min(cf.y, 1.0 - cf.y);
		float mull = 1.0 - smoothstep(0.035, 0.085, min(edge_x, edge_y * 0.82));
		float rnd = fhash(floor(cell) + seed * 37.0);
		float band = 0.30 + 0.42 * smoothstep(0.0, 0.85, fract(uv.y * 0.29 + uv.x * 0.07)) + 0.28 * rnd;
		vec3 pane = mix(glass_cool, wall * 1.10, 0.42);
		pane = mix(pane * 0.68, pane * 1.22 + vec3(0.05, 0.075, 0.10), band);
		float lod = 1.0 - smoothstep(0.55, 1.7, max(fwidth(cell.x), fwidth(cell.y)));
		albedo = mix(mix(pane, frame, 0.22), mix(pane, frame, mull * 0.90), lod);
		rough = mix(0.065 + 0.05 * rnd, 0.42, mull * lod);
		metal = mix(0.52, 0.20, mull * lod);
		spec = mix(0.76, 0.46, mull * lod);
		em = pane * (0.055 + 0.055 * band) * lod;
	} else {
		float half_win = 0.25;
		float wy0 = 0.25, wy1 = 0.79;
		if (v_style > 3.5 && v_style < 4.5) {
			half_win = 0.42; wy0 = 0.30; wy1 = 0.76;
		} else if (v_style > 0.5 && v_style < 1.5) {
			half_win = 0.215; wy0 = 0.27; wy1 = 0.80;
		} else if (v_style > 2.5 && v_style < 3.5) {
			half_win = 0.33; wy0 = 0.25; wy1 = 0.77;
		} else if (v_style > 4.5) {
			half_win = 0.17; wy0 = 0.18; wy1 = 0.83;
		}
		float wx = 1.0 - smoothstep(half_win - 0.028, half_win + 0.008, abs(fx - 0.5));
		float wy = smoothstep(wy0 - 0.03, wy0 + 0.02, fy) * (1.0 - smoothstep(wy1 - 0.02, wy1 + 0.035, fy));
		// 底层大橱窗 / 大堂。
		if (floor_id < 0.5) {
			float gx = 1.0 - smoothstep(0.34, 0.40, abs(fx - 0.5));
			float gy = smoothstep(0.08, 0.14, fy) * (1.0 - smoothstep(0.79, 0.86, fy));
			half_win = mix(half_win, 0.38, 0.8);
			wx = mix(wx, gx, 0.85);
			wy = mix(wy, gy, 0.92);
		}
		float win = wx * wy;
		vec2 wid = vec2(floor(uv.x) + seed * 31.0, floor(uv.y) + seed * 13.0);
		float wr = fhash(wid + 2.17);
		float wr2 = fhash(wid + 9.43);
		vec3 pane = glass_cool * (0.78 + 0.38 * wr);
		if (wr2 > 0.78) pane = mix(pane, vec3(0.56, 0.49, 0.37), 0.42);
		if (wr < 0.14) pane *= 0.56;
		// 窗框与窗台投下的细阴影。
		float sill = (1.0 - smoothstep(0.018, 0.05, abs(fy - (wy0 - 0.035)))) * smoothstep(0.14, 0.25, abs(fx - 0.5));
		vec3 masonry = wall * (0.93 + 0.10 * macro + 0.045 * fnoise(vec2(uv.x * 2.2, uv.y * 2.7) + seed * 8.0));
		if (v_style > 0.5 && v_style < 1.5) {
			masonry *= 0.96 + 0.06 * smoothstep(0.78, 0.96, fract(uv.y * 8.0));
		}
		masonry *= 1.0 - sill * 0.16;
		albedo = mix(masonry, pane, win * 0.96);
		rough = mix(0.84 + 0.08 * macro, 0.085 + 0.07 * wr, win);
		metal = mix(0.02, 0.48, win);
		spec = mix(0.36, 0.72, win);
		em = pane * win * (0.05 + 0.05 * wr);
		// 远处将窗格平滑成平均反射，消除闪烁。
		vec3 far_albedo = mix(masonry, pane * 0.84, 0.27);
		albedo = mix(far_albedo, albedo, fine);
		rough = mix(mix(0.80, 0.20, 0.27), rough, fine);
		metal = mix(mix(0.02, 0.42, 0.27), metal, fine);
		em = mix(pane * 0.045, em, fine);
	}

	ALBEDO = albedo;
	ROUGHNESS = clamp(rough, 0.045, 1.0);
	METALLIC = clamp(metal, 0.0, 1.0);
	SPECULAR = clamp(spec, 0.0, 1.0);
	EMISSION = em;
	}
}
""";
}

/// <summary>坡屋顶 / 平屋面合批，UV 按米展开，瓦片与屋面颗粒完全程序化。</summary>
internal sealed class RoofBatch
{
    private readonly SurfaceTool _st = new();

    public RoofBatch() => _st.Begin(Mesh.PrimitiveType.Triangles);

    private void Vert(Vector3 p, Vector3 n, Vector2 uv, Color c)
    {
        _st.SetColor(c); _st.SetNormal(n); _st.SetUV(uv); _st.AddVertex(p);
    }

    public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color color,
        Vector2 ua, Vector2 ub, Vector2 uc, Vector2 ud, Vector3? normal = null)
    {
        Vector3 n = (b - a).Cross(c - a);
        if (n.LengthSquared() < 1e-8f) n = (c - a).Cross(d - a);
        n = n.LengthSquared() > 1e-8f ? n.Normalized() : Vector3.Up;
        if (normal.HasValue && n.Dot(normal.Value) < 0f) { (a, b, c, d) = (d, c, b, a); (ua, ub, uc, ud) = (ud, uc, ub, ua); n = -n; }
        Vert(a, n, ua, color); Vert(b, n, ub, color); Vert(c, n, uc, color);
        Vert(a, n, ua, color); Vert(c, n, uc, color); Vert(d, n, ud, color);
    }

    public void Tri(Vector3 a, Vector3 b, Vector3 c, Color color, Vector2 ua, Vector2 ub, Vector2 uc)
    {
        Vector3 n = (b - a).Cross(c - a);
        n = n.LengthSquared() > 1e-8f ? n.Normalized() : Vector3.Up;
        Vert(a, n, ua, color); Vert(b, n, ub, color); Vert(c, n, uc, color);
    }

    public MeshInstance3D Commit(Node parent)
    {
        ArrayMesh mesh = _st.Commit();
        var mat = new ShaderMaterial
        {
            ResourceName = "VisionRoofMaterial",
            Shader = new Shader { Code = RoofShaderCode },
        };
        var mi = new MeshInstance3D
        {
            Name = "VisionCityRoofs",
            Mesh = mesh,
            MaterialOverride = mat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
        };
        parent.AddChild(mi);
        return mi;
    }

    private const string RoofShaderCode = """
shader_type spatial;
render_mode cull_back, diffuse_burley, specular_schlick_ggx;
varying vec3 v_col;
float rhash(vec2 p) {
	vec3 p3 = fract(vec3(p.xyx) * 0.1031);
	p3 += dot(p3, p3.yzx + 33.33);
	return fract((p3.x + p3.y) * p3.z);
}
void vertex() { v_col = COLOR.rgb; }
void fragment() {
	vec2 uv = UV;
	vec2 cell = floor(uv);
	vec2 f = fract(uv);
	float seam_x = 1.0 - smoothstep(0.025, 0.075, min(f.x, 1.0 - f.x));
	float seam_y = 1.0 - smoothstep(0.035, 0.095, min(f.y, 1.0 - f.y));
	float fade = 1.0 - smoothstep(0.25, 0.8, max(fwidth(uv.x), fwidth(uv.y)));
	float tile = rhash(cell);
	float grain = rhash(floor(uv * 3.1));
	float seam = max(seam_x, seam_y) * fade;
	vec3 albedo = v_col * (0.88 + 0.18 * tile + 0.08 * grain) * (1.0 - seam * 0.22);
	ALBEDO = albedo;
	ROUGHNESS = 0.86 + 0.08 * grain;
	METALLIC = 0.02;
	SPECULAR = 0.34;
	EMISSION = albedo * vec3(1.0, 0.88, 0.74) * 0.02;
}
""";
}

public sealed partial class CityVisionPreview
{
    private const float GridPitchX = 112f;
    private const float GridPitchZ = 92f;
    private const float BlockWidth = 94f;
    private const float BlockDepth = 74f;
    private const int GridColumns = 56;
    private const int GridRowsMax = 56;
    private int GridRows => _routeCenteredMap ? GridRowsMax : 38;

    private FacadeBatch _facadeBatch = null!;
    private RoofBatch _roofBatch = null!;
    private MeshBatch _detailBatch = null!;
    private MeshBatch _treeBatch = null!;
    private MeshBatch _greenBatch = null!;
    private MeshBatch _streetBatch = null!;
    private OccupiedGrid _occupied = null!;
    private readonly Random _cityRng = new(7319);
    private readonly bool[,] _activeBlocks = new bool[GridColumns, GridRowsMax];
    private readonly List<(Vector3 Center, int District)> _builtBlocks = new();
    private readonly List<(Vector3 Pos, float Yaw, string Profile, float W, float H, float D)> _canyonTowerSites = new();
    private int _previewTowerCount;
    private int _previewStreetBlockCount;
    private int _previewBuildingCount;
    private int _previewTreeCount;
    private Vector3 _lakeCenter;
    private float _lakeRx, _lakeRz;
    private Vector3 _oldParkCenter;
    private float _oldParkRx, _oldParkRz;
    private Vector3 _stationCenter;
    private Vector3 _stadiumCenter;
    private Vector3 _ferrisCenter;
    private Vector3 _heroTowerCenter;
    private Vector3 _gridOrigin;
    private bool _towersBuilt;
    private readonly Dictionary<string, List<CityStreetfrontKit.InstanceSpec>> _streetKitBatches = new();
    private readonly List<(Vector3 Pos, int District, int Col, int Row)> _detailTowerSites = new();
    private int _streetKitCount;
    private int _streetKitCrownCount;
    private int _streetKitNearCount;
    private int _streetKitTowerCount;
    private int _streetKitSkylineCount;
    private readonly List<CityTreeKit.TreeSpec> _heroTreeSpecs = new();
    private readonly List<CityTreeKit.TreeSpec> _streetTreeSpecs = new();
    private readonly List<CityTreeKit.TreeSpec> _farTreeSpecs = new();
    private RoutePolylineClearance _exactClearance = null!;
    private readonly List<(Vector3 Center, Vector3 Size, float Yaw, string Label)> _gateSolids = new();
    private bool _roadClearanceAudited;
    private int _furnitureViolations;
    private int _gateViolations;
    private int _treeViolations;
    private int _groundViolations;
    private int _checkpointGateViolations;
    private const float GuardCell = 1.5f;
    private bool[] _routeGuardMask = Array.Empty<bool>();
    private float _guardOriginX, _guardOriginZ;
    private int _guardCols, _guardRows;
    private float RouteGroundGuard => HalfW + SidewalkWidth + 1.5f;

    internal int CorridorViolationCount =>
        _furnitureViolations + _gateViolations + _treeViolations +
        _groundViolations + _checkpointGateViolations;

    private static readonly Color[] StreetTints =
    {
        new(1.00f, 0.96f, 0.86f), new(1.00f, 0.82f, 0.68f), new(0.88f, 0.95f, 0.88f),
        new(0.88f, 0.93f, 1.00f), new(1.00f, 0.90f, 0.78f), new(0.94f, 0.88f, 0.96f),
        new(1.00f, 0.99f, 0.95f),
    };

    private static readonly (float IX, float IY, string Profile, float W, float H, float D, float Yaw)[] PlannedTowers =
    {
        (1210f, 290f, "spire", 32f, 190f, 32f, 0.12f),
        (1308f, 308f, "tall", 36f, 160f, 36f, -0.22f),
        (1382f, 352f, "terraces", 42f, 144f, 38f, 0.18f),
        (1478f, 382f, "twin", 38f, 132f, 38f, 0.36f),
        (1085f, 286f, "cantilever", 32f, 118f, 32f, -0.25f),
        (1405f, 395f, "slab", 44f, 110f, 34f, 0.08f),
        (1555f, 405f, "mid", 34f, 98f, 34f, 0.25f),
        (1530f, 490f, "tall", 34f, 145f, 34f, 0.20f),
        (1530f, 550f, "cantilever", 32f, 118f, 32f, -0.15f),
        (1520f, 610f, "terraces", 40f, 104f, 36f, 0.25f),
        (1590f, 450f, "slab", 38f, 122f, 32f, 0.40f),
        (1935f, 560f, "twin", 36f, 138f, 36f, -0.28f),
        (1935f, 640f, "mid", 36f, 114f, 36f, 0.15f),
        (1235f, 132f, "spire", 40f, 205f, 40f, 0.08f),
    };

    private static readonly Color[] ResidentialWalls =
    {
        new("#e0d1ba"), new("#d2bea0"), new("#ead7b9"), new("#cdb08c"),
        new("#b7c3c5"), new("#d9bea1"), new("#c8a788"), new("#e2ceae"),
        new("#b9a791"), new("#c8bcae"),
    };

    private static readonly Color[] MidriseWalls =
    {
        new("#d2c7b2"), new("#b8ab97"), new("#99adb6"), new("#c39e84"),
        new("#bbb7af"), new("#a6b5bc"), new("#cbb9a2"), new("#999389"),
    };

    private static readonly Color[] TowerWalls =
    {
        new("#a9b8c1"), new("#97abb8"), new("#c8bca7"), new("#7f919c"),
        new("#bda991"), new("#829ba8"), new("#b09b89"), new("#b8c2c1"),
    };

    private static readonly Color[] RoofWarm =
    {
        new("#a8472b"), new("#b85434"), new("#943e2b"), new("#bf603c"),
        new("#853629"), new("#a45038"), new("#755b50"), new("#816a5b"),
    };

    private static readonly Color[] RoofCool =
    {
        new("#53646e"), new("#5e7079"), new("#6e6860"), new("#4b5660"),
        new("#675e57"), new("#aa5a3d"), new("#526d6b"),
    };

    private static readonly Color[] TreeGreens =
    {
        new("#24502e"), new("#2f6032"), new("#3a6f37"), new("#477c3c"),
        new("#598944"), new("#366637"), new("#2b5a32"), new("#689246"),
    };

    private float Rand(float min, float max) => min + (max - min) * (float)_cityRng.NextDouble();

    private T Pick<T>(T[] values) => values[_cityRng.Next(values.Length)];

    private static Vector3 RotY(Vector3 local, float yaw)
    {
        float c = MathF.Cos(yaw), s = MathF.Sin(yaw);
        return new Vector3(local.X * c + local.Z * s, local.Y, -local.X * s + local.Z * c);
    }

    private static Vector3 Flat(Vector3 p, float y = GroundY) => new(p.X, y, p.Z);

    private static Vector3[] FootprintSamples(Vector3 center, float w, float d, float yaw)
    {
        float hx = w * 0.5f, hz = d * 0.5f;
        var result = new Vector3[9];
        int k = 0;
        for (int ix = -1; ix <= 1; ix++)
        for (int iz = -1; iz <= 1; iz++)
            result[k++] = Flat(center) + RotY(new Vector3(ix * hx, 0f, iz * hz), yaw);
        return result;
    }

    private void OccupyRect(Vector3 center, float w, float d, float yaw, float pad = 0.5f)
    {
        foreach (Vector3 sample in FootprintSamples(center, w, d, yaw))
            _occupied.Add(sample, pad);
    }

    private bool OccupiedClear(Vector3 center, float w, float d, float yaw, float gap = 1.25f)
    {
        foreach (Vector3 sample in FootprintSamples(center, w, d, yaw))
            if (_occupied.Overlaps(sample, 0.72f, gap)) return false;
        return true;
    }

    private bool ReservedContains(Vector3 p, float pad = 0f)
    {
        for (int i = 0; i < _reservedZones.Count; i++)
            if (_reservedZones[i].Contains(p, pad)) return true;
        return false;
    }

    private bool RectClear(Vector3 center, float w, float d, float yaw, bool checkOccupied = true,
        float routePad = 4.4f, float reservedPad = 0.5f, float occupiedGap = 1.25f)
    {
        float minRoute = HalfW + SidewalkWidth + routePad;
        foreach (Vector3 sample in FootprintSamples(center, w, d, yaw))
        {
            if (_clearance.Distance(sample) < minRoute) return false;
            if (ReservedContains(sample, reservedPad)) return false;
        }
        if (checkOccupied && !OccupiedClear(center, w, d, yaw, occupiedGap)) return false;
        return true;
    }

    private int NearestDistrict(Vector3 center, out float distance)
    {
        distance = _clearance.NearestSample(center, _route, out int sampleIndex);
        float s = sampleIndex * _route.Ds;
        return DistrictIndexAt(s / _route.Length);
    }

    /// <summary>
    /// 赛道走廊保护带：把行车道 + 人行道 + 外侧缓冲带栅格化为 O(1) 查询的掩码。
    /// 背景路网、街坊地坪、广场与公园的所有地面多边形都必须避开该区域，
    /// 从根上杜绝支路/铺装/标线叠到正式赛道表面上。
    /// </summary>
    private void BuildRouteGuardMask()
    {
        float guard = RouteGroundGuard;
        float stampRadius = guard + GuardCell * 1.1f;
        float x0 = _gridOrigin.X - 60f, z0 = _gridOrigin.Z - 60f;
        float w = GridColumns * GridPitchX + 120f, h = GridRows * GridPitchZ + 120f;
        _guardOriginX = x0;
        _guardOriginZ = z0;
        _guardCols = Mathf.CeilToInt(w / GuardCell);
        _guardRows = Mathf.CeilToInt(h / GuardCell);
        _routeGuardMask = new bool[_guardCols * _guardRows];
        int reach = Mathf.CeilToInt(stampRadius / GuardCell);
        int stamped = 0;
        for (int i = 0; i < _route.Samples.Length; i++)
        {
            Vector3 pos = _route.Samples[i].Pos;
            int cx = Mathf.FloorToInt((pos.X - x0) / GuardCell);
            int cz = Mathf.FloorToInt((pos.Z - z0) / GuardCell);
            for (int dz = -reach; dz <= reach; dz++)
            {
                int iz = cz + dz;
                if (iz < 0 || iz >= _guardRows) continue;
                float wz = z0 + (iz + 0.5f) * GuardCell;
                float ddz = wz - pos.Z;
                int row = iz * _guardCols;
                for (int dx = -reach; dx <= reach; dx++)
                {
                    int ix = cx + dx;
                    if (ix < 0 || ix >= _guardCols) continue;
                    float wx = x0 + (ix + 0.5f) * GuardCell;
                    float ddx = wx - pos.X;
                    if (ddx * ddx + ddz * ddz > stampRadius * stampRadius) continue;
                    if (!_routeGuardMask[row + ix])
                    {
                        _routeGuardMask[row + ix] = true;
                        stamped++;
                    }
                }
            }
        }
        GD.Print($"[CityVisionPreview] route ground guard cells={stamped} guard={guard:0.0}m stamp={stampRadius:0.0}m grid={_guardCols}x{_guardRows}");
    }

    private bool RouteGuardHit(float x, float z)
    {
        if (_routeGuardMask.Length == 0) return false;
        int ix = Mathf.FloorToInt((x - _guardOriginX) / GuardCell);
        int iz = Mathf.FloorToInt((z - _guardOriginZ) / GuardCell);
        if (ix < 0 || ix >= _guardCols || iz < 0 || iz >= _guardRows) return false;
        return _routeGuardMask[iz * _guardCols + ix];
    }

    private bool GuardQuadClear(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
    {
        if (_routeGuardMask.Length == 0) return true;
        if (RouteGuardHit(a.X, a.Z) || RouteGuardHit(b.X, b.Z) ||
            RouteGuardHit(c.X, c.Z) || RouteGuardHit(d.X, d.Z)) return false;
        if (RouteGuardHit((a.X + c.X) * 0.5f, (a.Z + c.Z) * 0.5f)) return false;
        if (RouteGuardHit((a.X + b.X) * 0.5f, (a.Z + b.Z) * 0.5f)) return false;
        if (RouteGuardHit((b.X + c.X) * 0.5f, (b.Z + c.Z) * 0.5f)) return false;
        if (RouteGuardHit((c.X + d.X) * 0.5f, (c.Z + d.Z) * 0.5f)) return false;
        return !RouteGuardHit((d.X + a.X) * 0.5f, (d.Z + a.Z) * 0.5f);
    }

    private bool RectTouchesGuard(float cx, float cz, float hw, float hd)
    {
        if (_routeGuardMask.Length == 0) return false;
        int ix0 = Mathf.Max(0, Mathf.FloorToInt((cx - hw - _guardOriginX) / GuardCell));
        int ix1 = Mathf.Min(_guardCols - 1, Mathf.FloorToInt((cx + hw - _guardOriginX) / GuardCell));
        int iz0 = Mathf.Max(0, Mathf.FloorToInt((cz - hd - _guardOriginZ) / GuardCell));
        int iz1 = Mathf.Min(_guardRows - 1, Mathf.FloorToInt((cz + hd - _guardOriginZ) / GuardCell));
        for (int iz = iz0; iz <= iz1; iz++)
        {
            int row = iz * _guardCols;
            for (int ix = ix0; ix <= ix1; ix++)
                if (_routeGuardMask[row + ix]) return true;
        }
        return false;
    }

    private bool EllipseTouchesGuard(Vector3 center, float rx, float rz)
    {
        if (_routeGuardMask.Length == 0) return false;
        float gx = rx + RouteGroundGuard + 1.2f, gz = rz + RouteGroundGuard + 1.2f;
        for (int i = 0; i < _route.Samples.Length; i += 2)
        {
            Vector3 p = _route.Samples[i].Pos;
            float dx = (p.X - center.X) / gx, dz = (p.Z - center.Z) / gz;
            if (dx * dx + dz * dz < 1f) return true;
        }
        return false;
    }

    private void EmitGuardedGroundRect(MeshBatch batch, float cx, float cz, float hw, float hd, float y, Color col)
    {
        if (!RectTouchesGuard(cx, cz, hw, hd))
        {
            batch.Quad(new Vector3(cx - hw, y, cz - hd), new Vector3(cx - hw, y, cz + hd),
                new Vector3(cx + hw, y, cz + hd), new Vector3(cx + hw, y, cz - hd), col, Vector3.Up);
            return;
        }
        const float cell = 4f;
        int nx = Math.Max(1, Mathf.CeilToInt(hw * 2f / cell));
        int nz = Math.Max(1, Mathf.CeilToInt(hd * 2f / cell));
        float cw = hw * 2f / nx, cd = hd * 2f / nz;
        for (int iz = 0; iz < nz; iz++)
        for (int ix = 0; ix < nx; ix++)
        {
            float xa = cx - hw + ix * cw, xb = xa + cw;
            float za = cz - hd + iz * cd, zb = za + cd;
            Vector3 p0 = new(xa, y, za), p1 = new(xa, y, zb), p2 = new(xb, y, zb), p3 = new(xb, y, za);
            if (GuardQuadClear(p0, p1, p2, p3)) batch.Quad(p0, p1, p2, p3, col, Vector3.Up);
        }
    }

    private void AddGuardedGroundRing(MeshBatch batch, Vector3 center, float rx0, float rz0,
        float rx1, float rz1, float y, Color color, int segments = 56)
    {
        for (int i = 0; i < segments; i++)
        {
            float a0 = MathF.Tau * i / segments, a1 = MathF.Tau * (i + 1) / segments;
            Vector3 a = new(center.X + MathF.Cos(a0) * rx0, y, center.Z + MathF.Sin(a0) * rz0);
            Vector3 b = new(center.X + MathF.Cos(a1) * rx0, y, center.Z + MathF.Sin(a1) * rz0);
            Vector3 c = new(center.X + MathF.Cos(a1) * rx1, y, center.Z + MathF.Sin(a1) * rz1);
            Vector3 d = new(center.X + MathF.Cos(a0) * rx1, y, center.Z + MathF.Sin(a0) * rz1);
            if (GuardQuadClear(a, b, c, d)) batch.Quad(a, b, c, d, color, Vector3.Up);
        }
    }

    private void InitReservedZones()
    {
        _facadeBatch = new FacadeBatch();
        _roofBatch = new RoofBatch();
        _detailBatch = new MeshBatch();
        _treeBatch = new MeshBatch();
        _greenBatch = new MeshBatch();
        _streetBatch = new MeshBatch();
        _occupied = new OccupiedGrid();
        _exactClearance = new RoutePolylineClearance(_route);

        _lakeCenter = MapToWorld(1675f, 560f);
        _lakeRx = 351f;
        _lakeRz = 465f;
        _oldParkCenter = MapToWorld(405f, 405f);
        _oldParkRx = 335f;
        _oldParkRz = 240f;
        _stationCenter = MapToWorld(860f, 1000f);
        _stadiumCenter = MapToWorld(310f, 1020f);
        _ferrisCenter = MapToWorld(1718f, 686f);
        _heroTowerCenter = MapToWorld(1235f, 132f);
        _gridOrigin = _routeCenteredMap
            ? new Vector3(_mapWorldCenter.X - GridColumns * GridPitchX * 0.5f, GroundY,
                _mapWorldCenter.Y - GridRows * GridPitchZ * 0.5f)
            : MapToWorld(105f, 125f);
        BuildRouteGuardMask();

        if (!_routeCenteredMap || !EllipseTouchesGuard(_lakeCenter, _lakeRx + 34f, _lakeRz + 34f))
            _reservedZones.Add(new ReservedZone { Center = _lakeCenter, Rx = _lakeRx + 14f, Rz = _lakeRz + 14f, Extra = 34f });
        if (!_routeCenteredMap || !EllipseTouchesGuard(_oldParkCenter, _oldParkRx * 1.03f + 4f, _oldParkRz * 1.03f + 4f))
            _reservedZones.Add(new ReservedZone { Center = _oldParkCenter, Rx = _oldParkRx, Rz = _oldParkRz, Extra = 14f });
        if (!_routeCenteredMap || !RectTouchesGuard(_stationCenter.X, _stationCenter.Z, 520f, 210f))
            _reservedZones.Add(new ReservedZone { Center = _stationCenter, Rx = 352f, Rz = 168f, Rectangular = true, Extra = 20f });
        if (!_routeCenteredMap || !RectTouchesGuard(_stadiumCenter.X, _stadiumCenter.Z, 300f, 240f))
            _reservedZones.Add(new ReservedZone { Center = _stadiumCenter, Rx = 300f, Rz = 230f, Extra = 30f });
        if (!_routeCenteredMap || !EllipseTouchesGuard(_ferrisCenter, 86f, 86f))
            _reservedZones.Add(new ReservedZone { Center = _ferrisCenter, Rx = 86f, Rz = 86f, Extra = 18f });
        if (!_routeCenteredMap || !RectTouchesGuard(_heroTowerCenter.X, _heroTowerCenter.Z, 74f, 74f))
            _reservedZones.Add(new ReservedZone { Center = _heroTowerCenter, Rx = 72f, Rz = 72f, Extra = 12f });
        Vector3 skyParkCenter = MapToWorld(930f, 270f);
        if (!_routeCenteredMap || !EllipseTouchesGuard(skyParkCenter, 126f, 102f))
            _reservedZones.Add(new ReservedZone { Center = skyParkCenter, Rx = 122f, Rz = 98f, Extra = 10f });

        foreach (var plan in PlannedTowers)
        {
            float radius = MathF.Max(plan.W, plan.D) * 0.5f + 4f;
            Vector3 planCenter = Flat(MapToWorld(plan.IX, plan.IY));
            float guardRadius = 0.5f * MathF.Sqrt(plan.W * plan.W + plan.D * plan.D) + 3f;
            if (_routeCenteredMap && RectTouchesGuard(planCenter.X, planCenter.Z, guardRadius, guardRadius)) continue;
            _reservedZones.Add(new ReservedZone
            {
                Center = planCenter,
                Rx = radius,
                Rz = radius,
                Extra = 7f,
            });
        }

        string[] canyonProfiles = { "tall", "terraces", "cantilever", "twin", "mid", "slab", "spire", "terraces" };
        float[] canyonT = { 0.594f, 0.610f, 0.627f, 0.644f, 0.661f, 0.678f, 0.695f, 0.713f };
        for (int i = 0; i < canyonT.Length; i++)
        {
            int side = (i & 1) == 0 ? 1 : -1;
            float s = canyonT[i] * _route.Length;
            Vector3 tangent = RoadTangent(s);
            Vector3 p = RoadPoint(s, side * (HalfW + SidewalkWidth + 30f + 24f), 0f);
            p = Flat(p);
            float yaw = MathF.Atan2(tangent.X, tangent.Z) + (side > 0 ? 0.06f : -0.06f);
            float w = i % 3 == 0 ? 38f : 33f;
            float d = 31f + (i % 2) * 5f;
            float h = 92f + (i % 4) * 13f;
            _canyonTowerSites.Add((p, yaw, canyonProfiles[i % canyonProfiles.Length], w, h, d));
            _reservedZones.Add(new ReservedZone
            {
                Center = p,
                Rx = MathF.Max(w, d) * 0.5f + 3f,
                Rz = MathF.Max(w, d) * 0.5f + 3f,
                Extra = 6f,
            });
        }

        for (int r = 0; r < GridRows; r++)
        for (int c = 0; c < GridColumns; c++)
        {
            Vector3 center = Flat(new Vector3(
                _gridOrigin.X + (c + 0.5f) * GridPitchX,
                GroundY,
                _gridOrigin.Z + (r + 0.5f) * GridPitchZ));
            if (BlockHitsReserved(center)) continue;
            float limit = 1280f + 260f * Hash01(c * 73 + r * 131 + 9);
            _activeBlocks[c, r] = _clearance.Distance(center) <= limit;
        }
    }

    private static void AddBeam(MeshBatch batch, Vector3 a, Vector3 b, float radius, Color color, int sides = 6)
    {
        Vector3 axis = b - a;
        float length = axis.Length();
        if (length < 1e-4f) return;
        axis /= length;
        Vector3 reference = MathF.Abs(axis.Y) > 0.9f ? Vector3.Right : Vector3.Up;
        Vector3 u = axis.Cross(reference).Normalized();
        Vector3 v = axis.Cross(u).Normalized();
        for (int i = 0; i < sides; i++)
        {
            float a0 = MathF.Tau * i / sides, a1 = MathF.Tau * (i + 1) / sides;
            Vector3 r0 = (u * MathF.Cos(a0) + v * MathF.Sin(a0));
            Vector3 r1 = (u * MathF.Cos(a1) + v * MathF.Sin(a1));
            Vector3 p00 = a + r0 * radius, p10 = a + r1 * radius;
            Vector3 p11 = b + r1 * radius, p01 = b + r0 * radius;
            batch.Quad(p00, p10, p11, p01, color, (r0 + r1).Normalized());
        }
    }

    private static void AddDiscFacing(MeshBatch batch, Vector3 center, Vector3 axisU, Vector3 axisV,
        float u0, float u1, float v0, float v1, float radius, int segments, Color color)
    {
        Vector3 normal = axisU.Cross(axisV).Normalized();
        Vector3 prev = center + axisU * radius + axisV * (v0 + (v1 - v0) * 0.5f);
        for (int i = 1; i <= segments; i++)
        {
            float angle = MathF.Tau * i / segments;
            float u = (u0 + (u1 - u0) * (MathF.Cos(angle) * 0.5f + 0.5f));
            float v = (v0 + (v1 - v0) * (MathF.Sin(angle) * 0.5f + 0.5f));
            Vector3 p = center + axisU * (u * radius) + axisV * (v * radius);
            batch.Tri(center, prev, p, color, normal);
            prev = p;
        }
    }

    private static void AddEllipseFan(MeshBatch batch, Vector3 center, float rx, float rz, float y,
        Color color, int segments = 56)
    {
        Vector3 c = new(center.X, y, center.Z);
        Vector3 prev = new(center.X + rx, y, center.Z);
        for (int i = 1; i <= segments; i++)
        {
            float a = MathF.Tau * i / segments;
            Vector3 p = new(center.X + MathF.Cos(a) * rx, y, center.Z + MathF.Sin(a) * rz);
            batch.Tri(c, prev, p, color, Vector3.Up);
            prev = p;
        }
    }

    private static void AddEllipseRing(MeshBatch batch, Vector3 center, float rx0, float rz0,
        float rx1, float rz1, float y, Color color, int segments = 56)
    {
        for (int i = 0; i < segments; i++)
        {
            float a0 = MathF.Tau * i / segments, a1 = MathF.Tau * (i + 1) / segments;
            Vector3 a = new(center.X + MathF.Cos(a0) * rx0, y, center.Z + MathF.Sin(a0) * rz0);
            Vector3 b = new(center.X + MathF.Cos(a1) * rx0, y, center.Z + MathF.Sin(a1) * rz0);
            Vector3 c = new(center.X + MathF.Cos(a1) * rx1, y, center.Z + MathF.Sin(a1) * rz1);
            Vector3 d = new(center.X + MathF.Cos(a0) * rx1, y, center.Z + MathF.Sin(a0) * rz1);
            batch.Quad(a, b, c, d, color, Vector3.Up);
        }
    }

    /* ------------------------------------------------------------------ */
    /* 云湾港与滨水倒影                                                     */
    /* ------------------------------------------------------------------ */

    private void BuildHarbor()
    {
        if (_routeCenteredMap && EllipseTouchesGuard(_lakeCenter, _lakeRx + 34f, _lakeRz + 34f))
        {
            GD.Print("[CityVisionPreview] harbor skipped: route corridor overlap");
            return;
        }
        var waterShader = new Shader { Code = VisionWaterShaderCode };
        _waterMat = new ShaderMaterial { Shader = waterShader, ResourceName = "VisionBayWater" };
        _waterMat.SetShaderParameter("deep_color", new Color("#24576b"));
        _waterMat.SetShaderParameter("shallow_color", new Color("#61a2a5"));

        var water = new MeshBatch();
        if (!EllipseTouchesGuard(_lakeCenter, _lakeRx, _lakeRz))
            AddEllipseFan(water, _lakeCenter, _lakeRx, _lakeRz, GroundY + 0.045f, new Color("#4d97a2"), 72);
        water.Commit(this, "VisionBayWater", _waterMat, false, true);

        Color quay = new("#c7c0b2");
        Color promenade = new("#d4cbbb");
        AddGuardedGroundRing(_detailBatch, _lakeCenter, _lakeRx + 1.0f, _lakeRz + 1.0f,
            _lakeRx + 5.2f, _lakeRz + 5.2f, GroundY + 0.16f, quay, 72);
        AddGuardedGroundRing(_greenBatch, _lakeCenter, _lakeRx + 5.0f, _lakeRz + 5.0f,
            _lakeRx + 18f, _lakeRz + 18f, GroundY + 0.12f, promenade, 72);
        AddGuardedGroundRing(_greenBatch, _lakeCenter, _lakeRx + 18f, _lakeRz + 18f,
            _lakeRx + 26f, _lakeRz + 26f, GroundY + 0.105f, new Color("#6f905f"), 72);

        // 亲水岸墙：内壁垂直压入水面，浅色压顶在日照下勾出清晰湖岸线。
        for (int i = 0; i < 72; i++)
        {
            float a0 = MathF.Tau * i / 72f, a1 = MathF.Tau * (i + 1) / 72f;
            Vector3 r0 = new(MathF.Cos(a0) * _lakeRx, 0f, MathF.Sin(a0) * _lakeRz);
            Vector3 r1 = new(MathF.Cos(a1) * _lakeRx, 0f, MathF.Sin(a1) * _lakeRz);
            Vector3 p0 = new(_lakeCenter.X + r0.X, GroundY - 0.08f, _lakeCenter.Z + r0.Z);
            Vector3 p1 = new(_lakeCenter.X + r1.X, GroundY - 0.08f, _lakeCenter.Z + r1.Z);
            Vector3 q0 = p0 + Vector3.Up * 0.34f, q1 = p1 + Vector3.Up * 0.34f;
            Vector3 inward = new Vector3(-r0.X / _lakeRx, 0f, -r0.Z / _lakeRz).Normalized();
            _detailBatch.Quad(p0, p1, q1, q0, i % 2 == 0 ? new Color("#aaa59a") : new Color("#b6b0a4"), inward);
            // 栏杆立柱与压顶。
            if (i % 2 == 0)
            {
                Vector3 railBase = new(_lakeCenter.X + MathF.Cos(a0) * (_lakeRx + 1.7f), GroundY + 0.16f,
                    _lakeCenter.Z + MathF.Sin(a0) * (_lakeRz + 1.7f));
                _detailBatch.Box(railBase + Vector3.Up * 0.55f, new Vector3(0.13f, 1.1f, 0.13f), new Color("#4c555c"));
            }
        }

        // 三座木质栈桥与游艇。
        float[] pierAngles = { 0.56f, 1.18f, 2.14f };
        float[] pierLengths = { 46f, 38f, 34f };
        for (int i = 0; i < pierAngles.Length; i++)
        {
            float a = MathF.PI * pierAngles[i];
            Vector3 dir = new(MathF.Cos(a), 0f, MathF.Sin(a));
            Vector3 edge = new(_lakeCenter.X + dir.X * (_lakeRx + 2f), GroundY + 0.38f,
                _lakeCenter.Z + dir.Z * (_lakeRz + 2f));
            Vector3 end = edge - dir * pierLengths[i];
            float yaw = MathF.Atan2(dir.X, dir.Z);
            Vector3 mid = (edge + end) * 0.5f;
            _detailBatch.Box(mid, new Vector3(5.4f, 0.42f, pierLengths[i]), new Color("#a78a65"), yaw);
            for (float d = 5f; d < pierLengths[i]; d += 8f)
            {
                Vector3 post = edge - dir * d;
                for (int side = -1; side <= 1; side += 2)
                {
                    Vector3 lateral = new(dir.Z, 0f, -dir.X);
                    Vector3 pp = post + lateral * side * 2.6f;
                    _detailBatch.Cylinder(new Vector3(pp.X, GroundY - 0.1f, pp.Z), 0.24f, 0.20f, 2.8f, 6,
                        new Color("#655744"), 0f, true);
                }
            }
        }

        Vector3[] boatSpots =
        {
            _lakeCenter + new Vector3(34f, 0f, 188f),
            _lakeCenter + new Vector3(-112f, 0f, 150f),
            _lakeCenter + new Vector3(160f, 0f, -80f),
            _lakeCenter + new Vector3(-165f, 0f, 45f),
        };
        for (int i = 0; i < boatSpots.Length; i++)
        {
            float yaw = 0.5f + i * 0.83f;
            AddSailboat(boatSpots[i], yaw, i);
        }

        AddFerrisWheel();

        // 滨海步道树带：紧贴外圈草坪，避开主路和码头。
        for (int i = 0; i < 76; i++)
        {
            float a = MathF.Tau * (i + 0.35f * Hash01(i * 13)) / 76f;
            float rx = _lakeRx + 21f + 3.5f * Hash01(i * 17 + 4);
            float rz = _lakeRz + 21f + 3.5f * Hash01(i * 17 + 9);
            Vector3 p = Flat(new Vector3(_lakeCenter.X + MathF.Cos(a) * rx, GroundY, _lakeCenter.Z + MathF.Sin(a) * rz));
            if (_clearance.Distance(p) < HalfW + SidewalkWidth + 3.5f) continue;
            if (MathF.Abs(p.X - _ferrisCenter.X) < 20f && MathF.Abs(p.Z - _ferrisCenter.Z) < 20f) continue;
            AddTree(p, 8.5f + 3.4f * Hash01(i * 23 + 2), 3.2f + 1.0f * Hash01(i * 29 + 7), 9000 + i);
        }

        GD.Print($"[CityVisionPreview] harbor lake center=({_lakeCenter.X:0},{_lakeCenter.Z:0}) rx={_lakeRx:0} rz={_lakeRz:0}");
    }

    private void AddSailboat(Vector3 pos, float yaw, int paletteIndex)
    {
        Vector3 basePos = new(pos.X, GroundY + 0.34f, pos.Z);
        Color hull = paletteIndex % 2 == 0 ? new Color("#f1eee5") : new Color("#32576c");
        _detailBatch.Box(basePos + Vector3.Up * 0.34f, new Vector3(3.0f, 0.72f, 8.2f), hull, yaw);
        _detailBatch.Box(basePos + Vector3.Up * 0.78f + RotY(new Vector3(0f, 0f, -0.9f), yaw),
            new Vector3(2.35f, 0.55f, 4.6f), new Color("#c8bfae"), yaw);
        Vector3 mastBase = basePos + RotY(new Vector3(0f, 0.7f, 0.5f), yaw);
        Vector3 mastTip = mastBase + Vector3.Up * 8.6f;
        AddBeam(_detailBatch, mastBase, mastTip, 0.07f, new Color("#d9d2c2"), 5);
        Vector3 bow = basePos + RotY(new Vector3(0f, 1.25f, -3.7f), yaw);
        Vector3 stern = basePos + RotY(new Vector3(0f, 1.25f, 2.6f), yaw);
        Color sail = paletteIndex % 3 == 0 ? new Color("#f6efe1") : new Color("#e9dcc6");
        _detailBatch.Tri(mastTip, bow, mastBase, sail, RotY(new Vector3(0.9f, 0f, 0.2f), yaw));
        _detailBatch.Tri(mastTip + Vector3.Up * 0.4f, stern, mastBase + Vector3.Up * 0.2f, new Color("#d8c7a8"),
            RotY(new Vector3(-0.8f, 0f, -0.2f), yaw));
    }

    private void AddFerrisWheel()
    {
        Vector3 ground = Flat(_ferrisCenter);
        Vector3 toCamera = (Flat(MapToWorld(1908f, 842f)) - ground);
        Vector3 normal = toCamera.Normalized();
        Vector3 right = Vector3.Up.Cross(normal).Normalized();
        float radius = 38f;
        float hubY = GroundY + 49f;
        Vector3 hub = new(ground.X, hubY, ground.Z);
        Color steel = new("#e6e4dc");
        Color rim = new("#d6d0c4");
        int spokes = 20;
        Vector3 prev = hub + right * radius;
        for (int i = 1; i <= spokes; i++)
        {
            float a = MathF.Tau * i / spokes;
            Vector3 point = hub + (right * MathF.Cos(a) + Vector3.Up * MathF.Sin(a)) * radius;
            AddBeam(_detailBatch, prev, point, 0.22f, rim, 6);
            AddBeam(_detailBatch, hub, point, 0.08f, steel, 5);
            if (i % 2 == 0)
            {
                Color pod = i % 4 == 0 ? new Color("#e69458") : new Color("#65a9b4");
                Vector3 podCenter = point - Vector3.Up * 1.8f;
                _detailBatch.Cylinder(podCenter - Vector3.Up * 1.8f, 1.35f, 1.55f, 3.5f, 10, pod, 0f, true);
                _detailBatch.Cylinder(podCenter + Vector3.Up * 1.7f, 1.55f, 1.1f, 0.8f, 10, new Color("#e8e5dc"), 0f, true);
                AddBeam(_detailBatch, point, podCenter + Vector3.Up * 2.2f, 0.09f, steel, 5);
            }
            prev = point;
        }
        // 内侧第二道加强环。
        Vector3 prevInner = hub + right * (radius * 0.82f);
        for (int i = 1; i <= spokes; i++)
        {
            float a = MathF.Tau * i / spokes;
            Vector3 point = hub + (right * MathF.Cos(a) + Vector3.Up * MathF.Sin(a)) * (radius * 0.82f);
            AddBeam(_detailBatch, prevInner, point, 0.11f, steel, 5);
            prevInner = point;
        }
        AddBeam(_detailBatch, hub - right * 4.2f, hub + right * 4.2f, 2.4f, new Color("#69737a"), 10);
        AddBeam(_detailBatch, hub - normal * 5.2f, hub + normal * 5.2f, 2.0f, new Color("#a7afb2"), 10);

        // 两岸 A 字支架与登轮平台。
        Vector3 legFootA = ground + right * 25f - normal * 10f;
        Vector3 legFootB = ground - right * 25f - normal * 10f;
        AddBeam(_detailBatch, legFootA, hub, 1.1f, new Color("#c4c9c8"), 8);
        AddBeam(_detailBatch, legFootB, hub, 1.1f, new Color("#c4c9c8"), 8);
        Vector3 legFootC = ground + right * 22f + normal * 9f;
        Vector3 legFootD = ground - right * 22f + normal * 9f;
        AddBeam(_detailBatch, legFootC, hub, 0.9f, new Color("#aeb6b8"), 8);
        AddBeam(_detailBatch, legFootD, hub, 0.9f, new Color("#aeb6b8"), 8);
        _detailBatch.Box(ground + normal * 14f + Vector3.Up * 1.2f, new Vector3(28f, 2.1f, 10f), new Color("#d5cfc2"),
            MathF.Atan2(right.X, right.Z));
        _previewTowerCount += 0; // 摩天轮为地标，不占用高模塔数量。
    }

    /* ------------------------------------------------------------------ */
    /* 公园、林荫广场与树木                                                 */
    /* ------------------------------------------------------------------ */

    private void BuildParks()
    {
        BuildOldTownPark();

        Vector3 skyPark = Flat(MapToWorld(930f, 270f));
        BuildParkEllipse(skyPark, 122f, 98f, 0.86f, 36, 0, 31000, true);

        // 南部体育场外侧的树带与口袋绿地。
        AddTreeBeltAround(_stadiumCenter, 330f, 255f, 48, 33000);
        AddTreeBeltAround(_stationCenter, 590f, 212f, 44, 34000, true);
    }

    private void BuildOldTownPark()
    {
        if (_routeCenteredMap && EllipseTouchesGuard(_oldParkCenter, _oldParkRx * 1.03f + 4f, _oldParkRz * 1.03f + 4f))
        {
            GD.Print("[CityVisionPreview] old-town park skipped: route corridor overlap");
            return;
        }
        bool groundClear = true;
        if (groundClear)
        {
            AddEllipseFan(_greenBatch, _oldParkCenter, _oldParkRx, _oldParkRz, GroundY + 0.075f, new Color("#608d59"), 64);
            AddGuardedGroundRing(_greenBatch, _oldParkCenter, _oldParkRx * 0.46f, _oldParkRz * 0.46f,
                _oldParkRx * 0.54f, _oldParkRz * 0.54f, GroundY + 0.085f, new Color("#739b64"), 64);
            AddGuardedGroundRing(_greenBatch, _oldParkCenter, _oldParkRx * 0.96f, _oldParkRz * 0.96f,
                _oldParkRx * 1.03f, _oldParkRz * 1.03f, GroundY + 0.11f, new Color("#c8b99e"), 64);
        }

        // 十字园路与中央圆形喷泉广场。
        Color path = new("#d5c7ac");
        for (int arm = 0; arm < 4 && groundClear; arm++)
        {
            Vector3 dir = arm switch
            {
                0 => Vector3.Right,
                1 => Vector3.Back,
                2 => Vector3.Left,
                _ => Vector3.Forward,
            };
            Vector3 side = new(-dir.Z, 0f, dir.X);
            float len = (arm & 1) == 0 ? _oldParkRx * 0.92f : _oldParkRz * 0.92f;
            Vector3 a = _oldParkCenter + dir * 14f - side * 3.6f + Vector3.Up * (GroundY + 0.13f);
            Vector3 b = _oldParkCenter + dir * len - side * 3.6f + Vector3.Up * (GroundY + 0.13f);
            Vector3 c = _oldParkCenter + dir * len + side * 3.6f + Vector3.Up * (GroundY + 0.13f);
            Vector3 d = _oldParkCenter + dir * 14f + side * 3.6f + Vector3.Up * (GroundY + 0.13f);
            _greenBatch.Quad(a, b, c, d, path, Vector3.Up);
        }
        AddEllipseFan(_detailBatch, _oldParkCenter, 18f, 18f, GroundY + 0.15f, new Color("#c8b596"), 40);
        Vector3 fountain = Flat(_oldParkCenter, GroundY + 0.15f);
        _detailBatch.Cylinder(fountain, 10.8f, 10.1f, 0.8f, 28, new Color("#c2b7a4"), 0f, true);
        _detailBatch.Cylinder(fountain + Vector3.Up * 0.55f, 8.8f, 8.8f, 0.18f, 28, new Color("#3f8194"), 0f, true);
        _detailBatch.Cylinder(fountain + Vector3.Up * 0.35f, 1.1f, 0.75f, 3.0f, 12, new Color("#b4a994"), 0f, true);
        _detailBatch.Cylinder(fountain + Vector3.Up * 3.2f, 3.3f, 3.05f, 0.55f, 20, new Color("#bdb19d"), 0f, true);
        _detailBatch.Cylinder(fountain + Vector3.Up * 3.65f, 2.55f, 2.55f, 0.16f, 20, new Color("#558ea0"), 0f, true);
        _detailBatch.Cone(fountain + Vector3.Up * 4.0f, 0.72f, 3.4f, 10, new Color("#a99e8e"));

        int treeSeed = 29000;
        for (int i = 0; i < 112; i++)
        {
            float a = MathF.Tau * Hash01(treeSeed + i * 7) * (i > 54 ? 1f : 1f);
            float rr = MathF.Sqrt(Hash01(treeSeed + i * 11 + 3)) * 0.88f;
            float x = MathF.Cos(a) * rr * _oldParkRx;
            float z = MathF.Sin(a) * rr * _oldParkRz;
            if (MathF.Abs(x) < 7f || MathF.Abs(z) < 7f || (x * x + z * z) < 26f * 26f) continue;
            Vector3 p = new(_oldParkCenter.X + x, GroundY, _oldParkCenter.Z + z);
            if (_clearance.Distance(p) < HalfW + SidewalkWidth + 3f) continue;
            AddTree(p, 9f + 4.8f * Hash01(treeSeed + i * 17), 3.6f + 1.7f * Hash01(treeSeed + i * 19), treeSeed + i);
        }
        for (int i = 0; i < 12; i++)
        {
            float a = MathF.Tau * i / 12f + 0.12f;
            Vector3 p = new(_oldParkCenter.X + MathF.Cos(a) * 14.5f, GroundY + 0.2f,
                _oldParkCenter.Z + MathF.Sin(a) * 14.5f);
            float yaw = MathF.Atan2(-MathF.Sin(a), MathF.Cos(a));
            _detailBatch.Box(p + Vector3.Up * 0.45f, new Vector3(2.6f, 0.22f, 0.62f), new Color("#8c674a"), yaw);
            _detailBatch.Box(p + Vector3.Up * 0.15f, new Vector3(2.1f, 0.45f, 0.15f), new Color("#4e5557"), yaw);
        }
    }

    private void BuildParkEllipse(Vector3 center, float rx, float rz, float treeRatio, int treeCount,
        int featureSeed, int seedBase, bool diagonalPaths)
    {
        bool groundClear = !EllipseTouchesGuard(center, rx * 1.02f, rz * 1.02f);
        if (groundClear)
        {
            AddEllipseFan(_greenBatch, center, rx, rz, GroundY + 0.08f, new Color("#5d8e58"), 56);
            AddEllipseFan(_greenBatch, center + new Vector3(rx * 0.08f, 0f, -rz * 0.05f), rx * 0.62f, rz * 0.58f,
                GroundY + 0.087f, new Color("#6b9860"), 48);
            AddGuardedGroundRing(_greenBatch, center, rx * 0.95f, rz * 0.95f, rx * 1.02f, rz * 1.02f,
                GroundY + 0.105f, new Color("#c9bba2"), 56);
        }
        Color path = new("#d3c6ad");
        if (groundClear && diagonalPaths)
        {
            for (int d = -1; d <= 1; d += 2)
            {
                Vector3 dir = new Vector3(1f, 0f, d).Normalized();
                Vector3 side = new Vector3(-dir.Z, 0f, dir.X);
                float len = MathF.Min(rx, rz) * 1.02f;
                Vector3 c = center + Vector3.Up * 0.12f;
                _greenBatch.Quad(c - dir * len - side * 2.4f, c + dir * len - side * 2.4f,
                    c + dir * len + side * 2.4f, c - dir * len + side * 2.4f, path, Vector3.Up);
            }
        }
        else if (groundClear)
        {
            for (int axis = 0; axis < 2; axis++)
            {
                Vector3 dir = axis == 0 ? Vector3.Right : Vector3.Back;
                Vector3 side = axis == 0 ? Vector3.Back : Vector3.Right;
                float len = axis == 0 ? rx * 0.93f : rz * 0.93f;
                Vector3 c = center + Vector3.Up * 0.12f;
                _greenBatch.Quad(c - dir * len - side * 2.2f, c + dir * len - side * 2.2f,
                    c + dir * len + side * 2.2f, c - dir * len + side * 2.2f, path, Vector3.Up);
            }
        }
        if (groundClear)
        {
            AddEllipseFan(_detailBatch, center, 13f, 13f, GroundY + 0.14f, new Color("#c6b89d"), 28);
            _detailBatch.Cylinder(Flat(center, GroundY + 0.14f), 2.8f, 2.5f, 1.1f, 16, new Color("#b9b09e"), 0f, true);
            _detailBatch.Cylinder(Flat(center, GroundY + 1.24f), 1.2f, 0.9f, 2.3f, 10, new Color("#bcb49f"), 0f, true);
        }

        int made = 0;
        for (int i = 0; i < treeCount * 3 && made < treeCount; i++)
        {
            float a = MathF.Tau * Hash01(seedBase + i * 13) * 1f;
            float rr = 0.20f + 0.74f * MathF.Sqrt(Hash01(seedBase + i * 17 + 5));
            Vector3 p = new(center.X + MathF.Cos(a) * rr * rx, GroundY, center.Z + MathF.Sin(a) * rr * rz);
            if (MathF.Abs(p.X - center.X) < 5.2f || MathF.Abs(p.Z - center.Z) < 5.2f) continue;
            if (_clearance.Distance(p) < HalfW + SidewalkWidth + 3f) continue;
            if (_occupied.Overlaps(p, 2.2f, 1.4f)) continue;
            AddTree(p, 9f + 4.2f * Hash01(seedBase + i * 19), 3.4f + 1.5f * Hash01(seedBase + i * 23), seedBase + i);
            made++;
        }
    }

    private void AddTreeBeltAround(Vector3 center, float rx, float rz, int count, int seedBase, bool rectangle = false)
    {
        for (int i = 0; i < count; i++)
        {
            Vector3 p;
            if (rectangle)
            {
                int side = i % 4;
                float f = Hash01(seedBase + i * 11) * 2f - 1f;
                float jitter = 8f + 22f * Hash01(seedBase + i * 17 + 2);
                if (side == 0) p = center + new Vector3(f * rx, 0f, -rz - jitter);
                else if (side == 1) p = center + new Vector3(f * rx, 0f, rz + jitter);
                else if (side == 2) p = center + new Vector3(-rx - jitter, 0f, f * rz);
                else p = center + new Vector3(rx + jitter, 0f, f * rz);
            }
            else
            {
                float a = MathF.Tau * (i + 0.5f * Hash01(seedBase + i * 3)) / count;
                float jitter = 8f + 24f * Hash01(seedBase + i * 7 + 1);
                p = center + new Vector3(MathF.Cos(a) * (rx + jitter), 0f, MathF.Sin(a) * (rz + jitter));
            }
            p = Flat(p);
            if (_clearance.Distance(p) < HalfW + SidewalkWidth + 3f) continue;
            if (ReservedContains(p, 4f) && !NearReservedEdgeAllowance(p, center)) continue;
            if (_occupied.Overlaps(p, 1.8f, 1.5f)) continue;
            AddTree(p, 9f + 4.5f * Hash01(seedBase + i * 13), 3.4f + 1.5f * Hash01(seedBase + i * 19), seedBase + i);
        }
    }

    private bool NearReservedEdgeAllowance(Vector3 p, Vector3 center)
    {
        // 体育场/车站外沿树带本身位于对应预留区内，允许在离开主体建筑后种植。
        Vector3 diff = p - center;
        if ((center - _stadiumCenter).LengthSquared() < 1f) return diff.Length() > 270f;
        if ((center - _stationCenter).LengthSquared() < 1f) return MathF.Abs(diff.Z) > 150f || MathF.Abs(diff.X) > 330f;
        return false;
    }

    private void AddTree(Vector3 basePos, float height, float crownRadius, int seed, bool columnar = false, int lodOverride = 0)
    {
        Vector3 ground = Flat(basePos, GroundY + 0.03f);
        _exactClearance ??= new RoutePolylineClearance(_route);
        float clearance = _exactClearance.Distance(ground);
        if (clearance < HalfW + 2.6f) return;
        if (_occupied.Overlaps(ground, MathF.Min(crownRadius, 2.3f), 1.0f)) return;
        CityTreeKit.TreeLod lod = lodOverride switch
        {
            1 => CityTreeKit.TreeLod.Hero,
            2 => CityTreeKit.TreeLod.Street,
            3 => CityTreeKit.TreeLod.Far,
            _ => clearance < 125f ? CityTreeKit.TreeLod.Street : CityTreeKit.TreeLod.Far,
        };
        // 使用前作 Poly Haven 实拍扫描高模树：圆冠阔叶树为主，多干丛生树与冷杉做节奏变化。
        float treeHeight = height * (columnar ? 1.04f : 1.10f);
        float pick = Hash01(seed * 11 + 5);
        // 都会行道树统一使用完整扫描阔叶树（正圆冠/窄冠两套同源高模），
        // 不再混入面数高但远景只能退回纸片的针叶替身。
        CityTreeKit.TreeSpecies species = pick < 0.62f
            ? CityTreeKit.TreeSpecies.Oak
            : CityTreeKit.TreeSpecies.Aspen;
        int variant = seed & 1;
        float radiusAtSpreadOne = CityTreeKit.CanopyRadius(species, variant, treeHeight, 1f);
        float rawSpread = crownRadius / Mathf.Max(0.1f, radiusAtSpreadOne);
        if (columnar) rawSpread *= 0.88f;
        // 净空硬约束：用扫描树真实水平 AABB 包络，树冠任何一帧都不允许越过路缘进入行车道。
        // 若原始冠幅会侵入则先收窄，收窄到 CityTreeKit 最小系数仍越界时直接不种。
        const float canopyRoadMargin = 0.85f;
        float maxCanopyHalf = clearance - HalfW - canopyRoadMargin;
        float maxSpread = maxCanopyHalf / Mathf.Max(0.1f, radiusAtSpreadOne);
        float spread = Mathf.Clamp(Mathf.Min(rawSpread, maxSpread), 0.60f, 1.32f);
        float actualCanopyHalf = radiusAtSpreadOne * spread;
        if (actualCanopyHalf > maxCanopyHalf + 0.015f) return;
        float yaw = Mathf.Tau * Hash01(seed * 13 + 7);
        var spec = new CityTreeKit.TreeSpec(ground, treeHeight, spread, yaw, species, variant);
        if (lod == CityTreeKit.TreeLod.Hero) _heroTreeSpecs.Add(spec);
        else if (lod == CityTreeKit.TreeLod.Street) _streetTreeSpecs.Add(spec);
        else _farTreeSpecs.Add(spec);
        _previewTreeCount++;
    }

    private void CommitCityTrees()
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        CityTreeKit.EnsureLoaded();
        long assetsMs = watch.ElapsedMilliseconds;
        int heroNodes = CityTreeKit.BuildLayered(CityTreeKit.TreeLod.Hero, _heroTreeSpecs, this);
        long heroMs = watch.ElapsedMilliseconds;
        int streetNodes = CityTreeKit.BuildLayered(CityTreeKit.TreeLod.Street, _streetTreeSpecs, this);
        long streetMs = watch.ElapsedMilliseconds;
        int farNodes = CityTreeKit.BuildLayered(CityTreeKit.TreeLod.Far, _farTreeSpecs, this);
        long farMs = watch.ElapsedMilliseconds;
        GD.Print($"[CityTreeKitProfile] assets={assetsMs} hero={heroMs - assetsMs} " +
                 $"street={streetMs - heroMs} far={farMs - streetMs} total={farMs}");
        GD.Print($"[CityVisionPreview] high-detail city trees hero={_heroTreeSpecs.Count}/{heroNodes} nodes " +
                 $"street={_streetTreeSpecs.Count}/{streetNodes} nodes far={_farTreeSpecs.Count}/{farNodes} nodes");
    }

    private static void AddBlob(MeshBatch batch, Vector3 center, Vector3 radii, Color baseColor, int seed,
        int sides = 7, int rings = 4)
    {
        float latStart = -0.82f, latEnd = 1.40f;
        for (int r = 0; r < rings; r++)
        {
            float lat0 = latStart + (latEnd - latStart) * r / rings;
            float lat1 = latStart + (latEnd - latStart) * (r + 1) / rings;
            for (int s = 0; s < sides; s++)
            {
                float a0 = MathF.Tau * s / sides, a1 = MathF.Tau * (s + 1) / sides;
                float j00 = 0.88f + 0.22f * Hash01(seed * 31 + r * 11 + s * 5 + 1);
                float j10 = 0.88f + 0.22f * Hash01(seed * 31 + r * 11 + ((s + 1) % sides) * 5 + 1);
                float j01 = 0.88f + 0.22f * Hash01(seed * 31 + (r + 1) * 11 + s * 5 + 1);
                float j11 = 0.88f + 0.22f * Hash01(seed * 31 + (r + 1) * 11 + ((s + 1) % sides) * 5 + 1);
                Vector3 Local(float lat, float a, float j) => new(
                    MathF.Cos(lat) * MathF.Cos(a) * radii.X * j,
                    MathF.Sin(lat) * radii.Y * j,
                    MathF.Cos(lat) * MathF.Sin(a) * radii.Z * j);
                Vector3 p00 = center + Local(lat0, a0, j00);
                Vector3 p10 = center + Local(lat0, a1, j10);
                Vector3 p11 = center + Local(lat1, a1, j11);
                Vector3 p01 = center + Local(lat1, a0, j01);
                Vector3 n = new Vector3((p00.X + p10.X + p11.X + p01.X) * 0.25f - center.X,
                    (p00.Y + p10.Y + p11.Y + p01.Y) * 0.25f - center.Y + radii.Y * 0.3f,
                    (p00.Z + p10.Z + p11.Z + p01.Z) * 0.25f - center.Z);
                if (n.LengthSquared() < 1e-6f) n = Vector3.Up;
                float shade = 0.84f + 0.22f * Hash01(seed * 17 + r * 7 + s * 3);
                Color color = baseColor.Darkened(1f - shade);
                batch.Quad(p00, p10, p11, p01, color, n.Normalized());
            }
        }
    }

    private const string VisionWaterShaderCode = """
shader_type spatial;
render_mode cull_disabled, diffuse_burley, specular_schlick_ggx;
uniform vec3 deep_color = vec3(0.10, 0.26, 0.34);
uniform vec3 shallow_color = vec3(0.38, 0.64, 0.66);
varying vec3 wpos;
float whash(vec2 p) {
	vec3 p3 = fract(vec3(p.xyx) * 0.1031);
	p3 += dot(p3, p3.yzx + 33.33);
	return fract((p3.x + p3.y) * p3.z);
}
void vertex() { wpos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz; }
void fragment() {
	vec2 p = wpos.xz;
	float t = TIME * 0.22;
	float wave = sin(p.x * 0.075 + t) * 0.45 + sin(p.y * 0.105 - t * 1.35) * 0.33
		+ sin((p.x + p.y) * 0.041 + t * 0.72) * 0.28 + sin((p.x - p.y) * 0.19 - t * 1.9) * 0.10;
	float ripple = clamp(wave * 0.36 + 0.48, 0.0, 1.0);
	vec3 col = mix(deep_color, shallow_color, ripple * 0.30 + 0.08);
	float glint = smoothstep(0.76, 0.96, ripple + 0.14 * whash(floor(p * 0.55 + vec2(t * 9.0, -t * 6.0))));
	ALBEDO = col * 0.72 + vec3(0.15, 0.19, 0.19) * glint;
	ROUGHNESS = 0.022 + 0.030 * ripple + 0.012 * glint;
	METALLIC = 0.74;
	SPECULAR = 1.0;
	EMISSION = col * 0.018;
}
""";
}

public sealed partial class CityVisionPreview
{
    private const int StreetKitBudget = 18000;

    /* ------------------------------------------------------------------ */
    /* 路网、街墙与高密度街坊                                               */
    /* ------------------------------------------------------------------ */

    private void BuildStreetfront()
    {
        BuildGroundStreetGridActive();
        CityStreetfrontKit.EnsureLoaded();

        // 沿主赛道两侧连续高细节街屋：橱窗、招牌、雨棚、阳台、空调与屋顶水箱全部为真实几何。
        BuildRouteStreetfrontDetailed();

        // 城市网格街坊：住宅坡顶、混合中层与商务塔楼裙房。
        for (int r = 0; r < GridRows; r++)
        {
            for (int c = 0; c < GridColumns; c++)
            {
                if (!_activeBlocks[c, r]) continue;
                Vector3 center = Flat(new Vector3(
                    _gridOrigin.X + (c + 0.5f) * GridPitchX,
                    GroundY,
                    _gridOrigin.Z + (r + 0.5f) * GridPitchZ));

                int di = NearestDistrict(center, out float distToRoute);
                float parkRoll = Hash01(c * 31 + r * 67 + 5);
                float parkChance = di == 6 ? 0.062f : (di == 0 ? 0.055f : (di == 3 ? 0.045f : 0.028f));
                if (parkRoll < parkChance && AddPocketPark(center, di))
                {
                    _previewStreetBlockCount++;
                    continue;
                }

                int before = _previewBuildingCount;
                float kitRadius = di == 0 || di == 6 ? 560f : (di == 1 || di == 4 ? 780f : 580f);
                int kitPlaced = distToRoute <= kitRadius ? TryBuildDetailedKitBlock(center, c, r, di) : 0;
                if (kitPlaced > 0)
                {
                    _previewBuildingCount += kitPlaced;
                }
                else if (AddPocketPark(center, di))
                {
                    // 无法再容纳街屋的边角街坊改为高模乔木庭院，不再回退到程序化低细节楼体。
                    _previewStreetBlockCount++;
                    AddBlockGround(center, di);
                    continue;
                }

                if (_previewBuildingCount > before)
                {
                    _builtBlocks.Add((center, di));
                    _previewStreetBlockCount++;
                    AddBlockGround(center, di);
                }
            }
        }
    }

    private void AddStreetKitBuilding(Vector3 center, float frontage, float height, float depth, float yaw, string variant, Color tint)
    {
        Basis rot = Basis.FromEuler(new Vector3(0f, yaw, 0f));
        Basis basis = new(rot.X * frontage, rot.Y * height, rot.Z * depth);
        var transform = new Transform3D(basis, new Vector3(center.X, GroundY, center.Z));
        if (!_streetKitBatches.TryGetValue(variant, out List<CityStreetfrontKit.InstanceSpec>? list))
            _streetKitBatches[variant] = list = new List<CityStreetfrontKit.InstanceSpec>();
        list.Add(new CityStreetfrontKit.InstanceSpec(transform, tint));
        _streetKitCount++;

        // 高层街屋不是孤立方盒：在精品裙房/街墙上方叠加真实退台高模塔楼，形成丰富的混合用途天际线。
        bool towerBase = variant is "flagship_crown" or "flagship_indigo" or "flagship_copper"
            or "residential_sand_tower" or "residential_brick_tower" or "residential_sage_tower";
        float crownRoll = Hash01(_streetKitCount * 97 + 31);
        if (towerBase && crownRoll < RenderQuality.CityCrownChance)
        {
            float extraH = variant switch
            {
                "flagship_indigo" => Rand(34f, 58f),
                "residential_brick_tower" => Rand(30f, 52f),
                "flagship_crown" => Rand(26f, 44f),
                "flagship_copper" => Rand(23f, 39f),
                "residential_sand_tower" => Rand(22f, 36f),
                _ => Rand(20f, 32f),
            };
            string profile = (int)(Hash01(_streetKitCount * 43 + 7) * 7f) switch
            {
                0 => "tall",
                1 => "terraces",
                2 => "twin",
                3 => "cantilever",
                4 => "slab",
                5 => "mid",
                _ => "spire",
            };
            Vector3 crownPos = new(center.X, GroundY + height * 0.955f, center.Z);
            // 屋顶退台冠部在街面视角主要作为远景轮廓出现，统一使用 10 万面级远塔原型，
            // 避免数百座 30 万面冠部在 1 km 内同时进入主通道与阴影通道。
            MeshInstance3D? crown = HighPolyCityTowerKit.CreateTower(profile, false, crownPos,
                frontage * Rand(0.62f, 0.76f), extraH, depth * Rand(0.66f, 0.82f), yaw, this, false);
            if (crown != null)
            {
                crown.VisibilityRangeEnd = 420f;
                crown.VisibilityRangeEndMargin = 0f;
                crown.ExtraCullMargin = 40f;
                _streetKitCrownCount++;
                _previewTowerCount++;
            }
        }
    }

    /// <summary>按片区挑选高细节街屋变体与实际楼层高度（保持标准层高，不做夸张纵向拉伸）。</summary>
    private void PickStreetKitBuilding(int di, float roll, out string variant, out float height)
    {
        string[] pool = di switch
        {
            0 or 6 => new[]
            {
                "residential_sage", "residential_cream", "residential_rose", "residential_grey",
                "residential_blue", "awning_brick", "awning_cream", "awning_brown",
                "izakaya_brick", "izakaya_wood", "izakaya_cream", "market_brick",
                "market_ochre", "flagship_copper", "residential_sand_tower", "residential_sage_tower",
                "residential_brick_tower", "flagship_crown", "residential_rose", "awning_brick",
            },
            1 or 4 => new[]
            {
                "flagship_indigo", "flagship_crown", "flagship_copper", "flagship_teal",
                "flagship_slate", "flagship_sand", "flagship_plaza", "residential_brick_tower",
                "residential_sand_tower", "residential_sage_tower", "flagship_indigo", "flagship_crown",
                "residential_blue", "flagship_copper", "residential_rose", "flagship_teal",
                "flagship_plaza", "flagship_crown", "residential_brick_tower", "flagship_indigo",
            },
            _ => new[]
            {
                "flagship_plaza", "flagship_teal", "flagship_sand", "flagship_slate",
                "residential_blue", "residential_sage", "residential_cream", "residential_rose",
                "residential_sage_tower", "residential_sand_tower", "flagship_copper", "flagship_crown",
                "flagship_indigo", "awning_cream", "awning_brick", "izakaya_cream",
                "flagship_crown", "residential_brick_tower", "flagship_plaza", "residential_rose",
            },
        };
        int index = Mathf.Clamp((int)(roll * pool.Length), 0, pool.Length - 1);
        variant = pool[index];
        height = variant switch
        {
            "flagship_indigo" => 44.5f,
            "residential_brick_tower" => 42f,
            "flagship_crown" => 36f,
            "flagship_copper" => 31f,
            "residential_sand_tower" => 33f,
            "residential_sage_tower" => 29f,
            "residential_rose" => 24.5f,
            "flagship_teal" => 20f,
            "flagship_slate" or "flagship_sand" => 16f,
            "flagship_plaza" => 15f,
            "awning_brown" or "awning_cream" or "awning_brick" => 12.2f,
            "izakaya_wood" or "izakaya_brick" or "izakaya_cream" => 11.2f,
            "market_slate" or "market_brick" or "market_ochre" => 8.8f,
            _ => 20f,
        };
        height *= 0.94f + roll * 0.13f;
    }

    private void BuildRouteStreetfrontDetailed()
    {
        const float slot = 15.6f;
        float s = 6f;
        int rowIndex = 0;
        while (s < _route.Length - 9f)
        {
            for (int side = -1; side <= 1; side += 2)
            {
                float centerS = s + slot * 0.5f;
                if (centerS > _route.Length - 6f) continue;
                int di = DistrictIndexAt(centerS / _route.Length);
                float depth = Rand(11.6f, 15.2f);
                float frontage = slot - Rand(0.35f, 1.2f);
                // 给行道树冠、街角广场与建筑立面之间留出呼吸空间，避免树冠吞掉整条街墙。
                float setback = Rand(5.8f, 8.4f);
                Vector3 tangent = RoadTangent(centerS);
                Vector3 center = Flat(RoadPoint(centerS, side * (HalfW + SidewalkWidth + setback + depth * 0.5f)));
                // 街屋本地面朝 +Z：旋转后面向车道一侧。
                float faceYaw = MathF.Atan2(-tangent.Z * side, tangent.X * side);
                if (!RectClear(center, frontage, depth, faceYaw, true, 1.4f, 0.4f, 1.05f))
                {
                    frontage -= 3.0f;
                    if (frontage < 8.6f) continue;
                    center = Flat(RoadPoint(centerS, side * (HalfW + SidewalkWidth + setback + depth * 0.5f)));
                    if (!RectClear(center, frontage, depth, faceYaw, true, 1.0f, 0.4f, 1.05f)) continue;
                }
                float roll = Hash01(rowIndex * 37 + side * 11 + di * 53 + 7);
                PickStreetKitBuilding(di, roll, out string variant, out float height);
                Color tint = StreetTints[(int)(Hash01(rowIndex * 61 + side * 3 + di * 17 + 5) * StreetTints.Length) % StreetTints.Length];
                AddStreetKitBuilding(center, frontage, height, depth, faceYaw, variant, tint);
                OccupyRect(center, frontage, depth, faceYaw, 0.55f);
                rowIndex++;
            }
            s += slot;
        }
        GD.Print($"[CityVisionPreview] route streetfront kit placed={_streetKitCount} rows={rowIndex}");
    }

    /// <summary>
    /// 高细节街坊：沿街坊四条临街边铺满街屋，中间留出庭院与乔木；
    /// 商务带街坊在一角预留高模塔楼基座，形成「裙房街墙 + 塔楼」的完整街区。
    /// </summary>
    private int TryBuildDetailedKitBlock(Vector3 center, int c, int r, int di)
    {
        if (_streetKitCount >= StreetKitBudget) return 0;
        float usableX = BlockWidth * 0.5f - 7.4f;
        float usableZ = BlockDepth * 0.5f - 7.4f;
        bool reserveTower = ((di == 1 || di == 4) && Hash01(c * 61 + r * 89 + 23) < 0.34f)
                            || (di == 3 && Hash01(c * 61 + r * 89 + 23) < 0.14f);
        Vector3 towerSite = default;
        if (reserveTower)
        {
            int quad = ((c * 3 + r * 5) & 3);
            float sx = (quad & 1) == 0 ? -1f : 1f;
            float sz = quad < 2 ? -1f : 1f;
            towerSite = center + new Vector3(sx * (usableX - 15.5f), 0f, sz * (usableZ - 13.5f));
        }
        int placed = 0;
        int serialBase = c * 977 + r * 313;

        for (int edge = 0; edge < 2; edge++)
        {
            float sign = edge == 0 ? -1f : 1f;
            float faceYaw = sign < 0 ? MathF.PI : 0f;
            float x = -usableX + 0.9f;
            while (x < usableX - 6f)
            {
                float frontage = Rand(12.4f, 17.4f);
                if (x + frontage > usableX) frontage = usableX - x;
                if (frontage < 9.4f) break;
                float depth = Rand(11.6f, 14.0f);
                Vector3 p = center + new Vector3(x + frontage * 0.5f, 0f, sign * (usableZ - depth * 0.5f));
                x += frontage + Rand(0.0f, 0.55f);
                if (reserveTower && new Vector2(p.X - towerSite.X, p.Z - towerSite.Z).Length() < 29f) continue;
                if (!RectClear(p, frontage, depth, faceYaw, true, 0.8f, 0.5f, 0.9f)) continue;
                int serial = serialBase + edge * 131 + placed * 7;
                PickStreetKitBuilding(di, Hash01(serial * 13 + 3), out string variant, out float height);
                Color tint = StreetTints[(int)(Hash01(serial * 17 + 9) * StreetTints.Length) % StreetTints.Length];
                AddStreetKitBuilding(p, frontage, height, depth, faceYaw, variant, tint);
                OccupyRect(p, frontage, depth, faceYaw, 0.5f);
                placed++;
            }
        }

        float zLimit = usableZ - 15.9f;
        for (int edge = 0; edge < 2; edge++)
        {
            float sign = edge == 0 ? -1f : 1f;
            float faceYaw = sign > 0 ? MathF.PI * 0.5f : -MathF.PI * 0.5f;
            float z = -zLimit + 0.8f;
            while (z < zLimit - 6f)
            {
                float frontage = Rand(11.4f, 14.2f);
                if (z + frontage > zLimit) frontage = zLimit - z;
                if (frontage < 8.6f) break;
                float depth = Rand(11.6f, 14.0f);
                Vector3 p = center + new Vector3(sign * (usableX - depth * 0.5f), 0f, z + frontage * 0.5f);
                z += frontage + Rand(0.0f, 0.55f);
                if (reserveTower && new Vector2(p.X - towerSite.X, p.Z - towerSite.Z).Length() < 29f) continue;
                if (!RectClear(p, frontage, depth, faceYaw, true, 0.8f, 0.5f, 0.9f)) continue;
                int serial = serialBase + 500 + edge * 131 + placed * 7;
                PickStreetKitBuilding(di, Hash01(serial * 13 + 3), out string variant, out float height);
                Color tint = StreetTints[(int)(Hash01(serial * 17 + 9) * StreetTints.Length) % StreetTints.Length];
                AddStreetKitBuilding(p, frontage, height, depth, faceYaw, variant, tint);
                OccupyRect(p, frontage, depth, faceYaw, 0.5f);
                placed++;
            }
        }

        if (placed > 0)
        {
            if (reserveTower) _detailTowerSites.Add((towerSite, di, c, r));
            // 庭院乔木：为高密度街坊留出成片绿荫。
            int treeSeed = serialBase * 3 + 11;
            int trees = 3 + (int)(Hash01(serialBase + 7) * 3f);
            for (int i = 0; i < trees; i++)
            {
                float tx = Rand(-16f, 16f), tz = Rand(-8.5f, 8.5f);
                Vector3 tp = center + new Vector3(tx, 0f, tz);
                if (reserveTower && new Vector2(tp.X - towerSite.X, tp.Z - towerSite.Z).Length() < 19f) continue;
                AddTree(tp, Rand(7.0f, 10.2f), Rand(2.6f, 3.5f), 81000 + treeSeed + i);
            }
        }
        return placed;
    }

    private void CommitStreetKitBatches()
    {
        if (_streetKitBatches.Count == 0) return;
        CityStreetfrontKit.SetDaylight(1.34f, 0.34f, 0.86f, 0.70f, 0.47f);
        // 街屋主体只负责 800m 内的街景可读性；让 420m 大格一直画到 1.7km 会把
        // 整城 6200 余栋街屋同时送进主通道与阴影通道，是城市帧耗的主要来源。
        const float cell = 260f;
        int nodes = 0;
        foreach (KeyValuePair<string, List<CityStreetfrontKit.InstanceSpec>> kv in _streetKitBatches)
        {
            var chunks = new Dictionary<(int X, int Z), List<CityStreetfrontKit.InstanceSpec>>();
            foreach (CityStreetfrontKit.InstanceSpec inst in kv.Value)
            {
                Vector3 origin = inst.Transform.Origin;
                var key = ((int)MathF.Floor(origin.X / cell), (int)MathF.Floor(origin.Z / cell));
                if (!chunks.TryGetValue(key, out List<CityStreetfrontKit.InstanceSpec>? bucket))
                    chunks[key] = bucket = new List<CityStreetfrontKit.InstanceSpec>();
                bucket.Add(inst);
            }
            foreach (KeyValuePair<(int X, int Z), List<CityStreetfrontKit.InstanceSpec>> chunk in chunks)
            {
                CityStreetfrontKit.CreateBatch(kv.Key, chunk.Value, this,
                    $"Streetfront_{kv.Key}_{chunk.Key.X}_{chunk.Key.Z}", 460f, true);
                nodes++;
            }
        }
        GD.Print($"[CityVisionPreview] streetfront high-detail instances={_streetKitCount} variants={_streetKitBatches.Count} " +
                 $"multimeshNodes={nodes} highRiseCrowns={_streetKitCrownCount}");
    }

    private void BuildGroundStreetGridLegacy()
    {
        float x0 = _gridOrigin.X, z0 = _gridOrigin.Z;
        float x1 = x0 + GridColumns * GridPitchX;
        float z1 = z0 + GridRows * GridPitchZ;
        float roadHalf = 5.25f;
        float walkCenter = roadHalf + 1.875f;
        float walkHalf = 1.875f;
        Color asphalt = new("#4a5056");
        Color asphaltAlt = new("#50565c");
        Color walkA = new("#bdb7aa");
        Color walkB = new("#c7c1b4");
        Color dash = new("#d9bf77");
        Color edge = new("#dcd6c8");

        // 南北向支路（每条街贯穿城市网格）。
        for (int c = 0; c <= GridColumns; c++)
        {
            float x = x0 + c * GridPitchX;
            float yRoad = GroundY + 0.016f + 0.001f * (c % 3);
            Color roadCol = (c & 1) == 0 ? asphalt : asphaltAlt;
            _streetBatch.Quad(new Vector3(x - roadHalf, yRoad, z0), new Vector3(x - roadHalf, yRoad, z1),
                new Vector3(x + roadHalf, yRoad, z1), new Vector3(x + roadHalf, yRoad, z0), roadCol, Vector3.Up);
            for (int side = -1; side <= 1; side += 2)
            {
                float wc = x + side * walkCenter;
                float yWalk = GroundY + 0.029f + 0.0007f * (c % 4);
                Color wcCol = ((c + side) & 1) == 0 ? walkA : walkB;
                _streetBatch.Quad(new Vector3(wc - walkHalf, yWalk, z0), new Vector3(wc - walkHalf, yWalk, z1),
                    new Vector3(wc + walkHalf, yWalk, z1), new Vector3(wc + walkHalf, yWalk, z0), wcCol, Vector3.Up);
                // 路缘石细线。
                float edgeX = x + side * (roadHalf + 0.08f);
                _streetBatch.Quad(new Vector3(edgeX - 0.08f, yWalk + 0.004f, z0), new Vector3(edgeX - 0.08f, yWalk + 0.004f, z1),
                    new Vector3(edgeX + 0.08f, yWalk + 0.004f, z1), new Vector3(edgeX + 0.08f, yWalk + 0.004f, z0),
                    new Color("#ddd8cd"), Vector3.Up);
            }
            for (float z = z0 + 10f; z < z1 - 10f; z += 23f)
            {
                _streetBatch.Quad(new Vector3(x - 0.10f, yRoad + 0.008f, z), new Vector3(x - 0.10f, yRoad + 0.008f, z + 5.2f),
                    new Vector3(x + 0.10f, yRoad + 0.008f, z + 5.2f), new Vector3(x + 0.10f, yRoad + 0.008f, z),
                    dash, Vector3.Up);
            }
        }

        // 东西向支路。
        for (int r = 0; r <= GridRows; r++)
        {
            float z = z0 + r * GridPitchZ;
            float yRoad = GroundY + 0.021f + 0.001f * (r % 3);
            Color roadCol = (r & 1) == 0 ? asphaltAlt : asphalt;
            _streetBatch.Quad(new Vector3(x0, yRoad, z - roadHalf), new Vector3(x1, yRoad, z - roadHalf),
                new Vector3(x1, yRoad, z + roadHalf), new Vector3(x0, yRoad, z + roadHalf), roadCol, Vector3.Up);
            for (int side = -1; side <= 1; side += 2)
            {
                float wc = z + side * walkCenter;
                float yWalk = GroundY + 0.034f + 0.0007f * (r % 4);
                Color wcCol = ((r + side) & 1) == 0 ? walkB : walkA;
                _streetBatch.Quad(new Vector3(x0, yWalk, wc - walkHalf), new Vector3(x1, yWalk, wc - walkHalf),
                    new Vector3(x1, yWalk, wc + walkHalf), new Vector3(x0, yWalk, wc + walkHalf), wcCol, Vector3.Up);
                float edgeZ = z + side * (roadHalf + 0.08f);
                _streetBatch.Quad(new Vector3(x0, yWalk + 0.004f, edgeZ - 0.08f), new Vector3(x1, yWalk + 0.004f, edgeZ - 0.08f),
                    new Vector3(x1, yWalk + 0.004f, edgeZ + 0.08f), new Vector3(x0, yWalk + 0.004f, edgeZ + 0.08f),
                    new Color("#ddd8cd"), Vector3.Up);
            }
            for (float x = x0 + 12f; x < x1 - 12f; x += 25f)
            {
                _streetBatch.Quad(new Vector3(x, yRoad + 0.008f, z - 0.10f), new Vector3(x + 5.6f, yRoad + 0.008f, z - 0.10f),
                    new Vector3(x + 5.6f, yRoad + 0.008f, z + 0.10f), new Vector3(x, yRoad + 0.008f, z + 0.10f),
                    dash, Vector3.Up);
            }
        }
        // 局部停车带标线，给近景街区增加尺度感。
        int stripe = 0;
        for (int r = 0; r < GridRows; r += 3)
        for (int c = 0; c < GridColumns; c += 4)
        {
            if (((c + r + stripe) & 3) != 0) continue;
            float z = z0 + r * GridPitchZ;
            float x = x0 + (c + 0.5f) * GridPitchX;
            for (int k = 0; k < 5; k++)
            {
                float px = x - 20f + k * 10f;
                _streetBatch.Quad(new Vector3(px - 0.07f, GroundY + 0.040f, z - 4.9f),
                    new Vector3(px - 0.07f, GroundY + 0.040f, z - 2.2f),
                    new Vector3(px + 0.07f, GroundY + 0.040f, z - 2.2f),
                    new Vector3(px + 0.07f, GroundY + 0.040f, z - 4.9f), edge, Vector3.Up);
            }
        }
    }

    private void BuildGroundStreetGridActive()
    {
        float x0 = _gridOrigin.X, z0 = _gridOrigin.Z;
        float roadHalf = 5.25f;
        float walkCenter = roadHalf + 1.875f;
        float walkHalf = 1.875f;
        Color asphalt = new("#4a5056");
        Color asphaltAlt = new("#51575d");
        Color walkA = new("#bdb7aa");
        Color walkB = new("#c8c2b5");
        Color dash = new("#d7be79");
        Color curb = new("#ddd8cd");
        const float slice = 2f;
        int emittedRuns = 0, clippedCells = 0, dashCount = 0;

        // 沿纵向切 2m 薄片探测保护带，再把连续安全片合并成少量大四边形：
        // 远离赛道的支路仍是一次成面，靠近赛道走廊的支路/人行道/标线在走廊外干净收口。
        void EmitZRun(float xa, float xb, float y, float za, float zb, Color col)
        {
            float runStart = float.NaN;
            for (float z = za; z < zb - 1e-4f;)
            {
                float z1 = Mathf.Min(z + slice, zb);
                Vector3 p0 = new(xa, y, z), p1 = new(xa, y, z1), p2 = new(xb, y, z1), p3 = new(xb, y, z);
                bool clear = GuardQuadClear(p0, p1, p2, p3);
                if (!clear) clippedCells++;
                if (clear && float.IsNaN(runStart)) runStart = z;
                if (!clear && !float.IsNaN(runStart))
                {
                    _streetBatch.Quad(new Vector3(xa, y, runStart), new Vector3(xa, y, z),
                        new Vector3(xb, y, z), new Vector3(xb, y, runStart), col, Vector3.Up);
                    emittedRuns++;
                    runStart = float.NaN;
                }
                z = z1;
            }
            if (!float.IsNaN(runStart))
            {
                _streetBatch.Quad(new Vector3(xa, y, runStart), new Vector3(xa, y, zb),
                    new Vector3(xb, y, zb), new Vector3(xb, y, runStart), col, Vector3.Up);
                emittedRuns++;
            }
        }

        void EmitXRun(float za, float zb, float y, float xa, float xb, Color col)
        {
            float runStart = float.NaN;
            for (float x = xa; x < xb - 1e-4f;)
            {
                float x1 = Mathf.Min(x + slice, xb);
                Vector3 p0 = new(x, y, za), p1 = new(x, y, zb), p2 = new(x1, y, zb), p3 = new(x1, y, za);
                bool clear = GuardQuadClear(p0, p1, p2, p3);
                if (!clear) clippedCells++;
                if (clear && float.IsNaN(runStart)) runStart = x;
                if (!clear && !float.IsNaN(runStart))
                {
                    _streetBatch.Quad(new Vector3(runStart, y, za), new Vector3(runStart, y, zb),
                        new Vector3(x, y, zb), new Vector3(x, y, za), col, Vector3.Up);
                    emittedRuns++;
                    runStart = float.NaN;
                }
                x = x1;
            }
            if (!float.IsNaN(runStart))
            {
                _streetBatch.Quad(new Vector3(runStart, y, za), new Vector3(runStart, y, zb),
                    new Vector3(xb, y, zb), new Vector3(xb, y, za), col, Vector3.Up);
                emittedRuns++;
            }
        }

        void VerticalSegment(int c, int r)
        {
            float x = x0 + c * GridPitchX;
            float za = z0 + r * GridPitchZ, zb = za + GridPitchZ;
            float yRoad = GroundY + 0.016f + 0.001f * (c % 3);
            Color roadCol = (c & 1) == 0 ? asphalt : asphaltAlt;
            EmitZRun(x - roadHalf, x + roadHalf, yRoad, za, zb, roadCol);
            for (int side = -1; side <= 1; side += 2)
            {
                float wc = x + side * walkCenter;
                float yWalk = GroundY + 0.030f + 0.0007f * (c % 4);
                Color wcCol = ((c + side + r) & 1) == 0 ? walkA : walkB;
                EmitZRun(wc - walkHalf, wc + walkHalf, yWalk, za, zb, wcCol);
                float ex = x + side * (roadHalf + 0.08f);
                EmitZRun(ex - 0.08f, ex + 0.08f, yWalk + 0.004f, za, zb, curb);
            }
            for (float z = za + 15f; z < zb - 8f; z += 24f)
            {
                Vector3 p0 = new(x - 0.10f, yRoad + 0.008f, z), p1 = new(x - 0.10f, yRoad + 0.008f, z + 5.4f);
                Vector3 p2 = new(x + 0.10f, yRoad + 0.008f, z + 5.4f), p3 = new(x + 0.10f, yRoad + 0.008f, z);
                if (!GuardQuadClear(p0, p1, p2, p3)) { clippedCells++; continue; }
                _streetBatch.Quad(p0, p1, p2, p3, dash, Vector3.Up);
                dashCount++;
            }
        }

        void HorizontalSegment(int r, int c)
        {
            float z = z0 + r * GridPitchZ;
            float xa = x0 + c * GridPitchX, xb = xa + GridPitchX;
            float yRoad = GroundY + 0.021f + 0.001f * (r % 3);
            Color roadCol = (r & 1) == 0 ? asphaltAlt : asphalt;
            EmitXRun(z - roadHalf, z + roadHalf, yRoad, xa, xb, roadCol);
            for (int side = -1; side <= 1; side += 2)
            {
                float wc = z + side * walkCenter;
                float yWalk = GroundY + 0.035f + 0.0007f * (r % 4);
                Color wcCol = ((r + side + c) & 1) == 0 ? walkB : walkA;
                EmitXRun(wc - walkHalf, wc + walkHalf, yWalk, xa, xb, wcCol);
                float ez = z + side * (roadHalf + 0.08f);
                EmitXRun(ez - 0.08f, ez + 0.08f, yWalk + 0.004f, xa, xb, curb);
            }
            for (float x = xa + 18f; x < xb - 10f; x += 26f)
            {
                Vector3 p0 = new(x, yRoad + 0.008f, z - 0.10f), p1 = new(x + 5.8f, yRoad + 0.008f, z - 0.10f);
                Vector3 p2 = new(x + 5.8f, yRoad + 0.008f, z + 0.10f), p3 = new(x, yRoad + 0.008f, z + 0.10f);
                if (!GuardQuadClear(p0, p1, p2, p3)) { clippedCells++; continue; }
                _streetBatch.Quad(p0, p1, p2, p3, dash, Vector3.Up);
                dashCount++;
            }
        }

        // 只铺设紧邻有效街区的路段，城市边缘随主赛道走廊自然收束。
        for (int c = 0; c <= GridColumns; c++)
        for (int r = 0; r < GridRows; r++)
        {
            bool active = (c > 0 && _activeBlocks[c - 1, r]) || (c < GridColumns && _activeBlocks[c, r]);
            if (active) VerticalSegment(c, r);
        }
        for (int r = 0; r <= GridRows; r++)
        for (int c = 0; c < GridColumns; c++)
        {
            bool active = (r > 0 && _activeBlocks[c, r - 1]) || (r < GridRows && _activeBlocks[c, r]);
            if (active) HorizontalSegment(r, c);
        }
        GD.Print($"[CityVisionPreview] grid street guard runs={emittedRuns} dashes={dashCount} clippedSlices={clippedCells}");
    }

    private bool BlockHitsReserved(Vector3 center)
    {
        foreach (Vector3 sample in FootprintSamples(center, BlockWidth, BlockDepth, 0f))
            if (ReservedContains(sample, 12f)) return true;
        return false;
    }

    private bool TryPlaceRowHouse(float s, int side, int di, float yaw, int rowIndex, out int created)
    {
        created = 0;
        float depth = Rand(10.8f, 14.6f);
        float frontage = Rand(16.5f, 22.5f);
        float setback = 4.1f;
        Vector3 center = Flat(RoadPoint(s, side * (HalfW + SidewalkWidth + setback + depth * 0.5f)));
        float yawJ = yaw + Rand(-0.016f, 0.016f);
        float eave = Rand(7.2f, 10.6f);
        float rise = Rand(3.4f, 5.6f);
        Color wall = Pick(ResidentialWalls);
        Color roof = di == 0
            ? (Hash01(rowIndex * 17 + 3) < 0.70f ? Pick(RoofWarm) : Pick(RoofCool))
            : (Hash01(rowIndex * 17 + 3) < 0.42f ? Pick(RoofWarm) : Pick(RoofCool));
        int style = Hash01(rowIndex * 29 + 5) < 0.28f ? 1 : (Hash01(rowIndex * 31 + 7) < 0.22f ? 5 : 0);
        if (!TryAddGabled(center, depth, frontage, eave, rise, yawJ, wall, style, roof, rowIndex * 13 + 17))
            return false;
        created = 1;
        return true;
    }

    private bool TryPlaceRowMidrise(float s, int side, int di, float yaw, int rowIndex, out int created)
    {
        created = 0;
        float depth = Rand(15.5f, 22.5f);
        float frontage = Rand(18.5f, 27.5f);
        float setback = 4.2f;
        Vector3 center = Flat(RoadPoint(s, side * (HalfW + SidewalkWidth + setback + depth * 0.5f)));
        float yawJ = yaw + Rand(-0.012f, 0.012f);
        Color wall = Pick(MidriseWalls);
        float h = di == 2 ? Rand(12f, 25f) : (di == 5 ? Rand(11f, 25f) : Rand(15f, 35f));
        int style = h > 22f ? (Hash01(rowIndex * 19 + 1) < 0.46f ? 2 : 3)
            : (Hash01(rowIndex * 19 + 1) < 0.42f ? 1 : (Hash01(rowIndex * 23 + 2) < 0.55f ? 4 : 0));
        Color roof = Pick(FlatRoofs);
        if (!TryAddFlat(center, depth, h, frontage, yawJ, wall, style, roof, true)) return false;
        created = 1;
        return true;
    }

    private bool TryPlaceRowBusiness(float s, int side, int di, float yaw, int rowIndex, out int created)
    {
        created = 0;
        float depth = Rand(18.5f, 26f);
        float frontage = Rand(20.5f, 31f);
        float setback = 4.5f;
        Vector3 center = Flat(RoadPoint(s, side * (HalfW + SidewalkWidth + setback + depth * 0.5f)));
        float yawJ = yaw + Rand(-0.010f, 0.010f);
        float totalH = di == 1 ? Rand(30f, 66f) : Rand(26f, 58f);
        Color wall = Pick(TowerWalls);
        int style = Hash01(rowIndex * 37 + 6) < 0.56f ? 2 : 3;
        Color roof = Pick(FlatRoofs);
        if (!RectClear(center, depth, frontage, yawJ)) return false;
        bool setbackStep = totalH > 36f && Hash01(rowIndex * 43 + 8) < 0.62f;
        if (setbackStep)
        {
            float baseH = Rand(8.5f, 13.5f);
            float topH = totalH - baseH;
            AddFlatBuilding(center, depth, baseH, frontage, yawJ, wall, 4, roof, false, GroundY);
            AddFlatBuilding(center, depth * 0.72f, topH, frontage * 0.72f, yawJ, wall.Lightened(0.04f),
                style, roof, true, GroundY + baseH);
        }
        else
        {
            AddFlatBuilding(center, depth, totalH, frontage, yawJ, wall, style, roof, true, GroundY);
        }
        OccupyRect(center, depth, frontage, yawJ);
        created = 1;
        return true;
    }

    private static readonly Color[] FlatRoofs =
    {
        new("#52595e"), new("#61635e"), new("#464e54"), new("#69645c"),
        new("#565e60"), new("#625b54"), new("#3f484e"),
    };

    private void BuildResidentialBlock(Vector3 center, int c, int r)
    {
        bool rowHouses = Hash01(c * 47 + r * 59 + 11) < 0.64f;
        if (rowHouses)
        {
            const int cols = 3, rows = 2;
            float lotW = (BlockWidth - 4f - 8f) / cols;
            float lotD = (BlockDepth - 4f - 4f) / rows;
            for (int row = 0; row < rows; row++)
            for (int col = 0; col < cols; col++)
            {
                int serial = c * 977 + r * 313 + row * 19 + col * 5;
                Vector3 p = center + new Vector3((col - 1) * (lotW + 4f), 0f, (row - 0.5f) * (lotD + 4f));
                if (Hash01(serial * 7 + 2) > 0.89f)
                {
                    if (Hash01(serial * 11 + 4) < 0.55f)
                        AddTree(p, Rand(7.2f, 9.8f), Rand(2.6f, 3.5f), 50000 + serial);
                    continue;
                }
                float w = Rand(lotW - 5.5f, lotW - 1.5f);
                float d = Rand(lotD - 5.2f, lotD - 2.0f);
                float eave = Rand(7.0f, 10.8f);
                float rise = Rand(3.4f, 5.7f);
                Color wall = Pick(ResidentialWalls);
                Color roof = Hash01(serial * 13 + 3) < 0.66f ? Pick(RoofWarm) : Pick(RoofCool);
                int style = Hash01(serial * 17 + 5) < 0.26f ? 1 : (Hash01(serial * 19 + 7) < 0.20f ? 5 : 0);
                float yaw = Rand(-0.022f, 0.022f);
                if (!TryAddGabled(p, w, d, eave, rise, yaw, wall, style, roof, serial)) 
                {
                    if (Hash01(serial * 23 + 9) < 0.32f)
                        AddTree(p, Rand(7f, 9.5f), Rand(2.4f, 3.2f), 52000 + serial);
                }
            }
        }
        else
        {
            const int cols = 2, rows = 2;
            float lotW = (BlockWidth - 4f - 4f) / cols;
            float lotD = (BlockDepth - 4f - 4f) / rows;
            for (int row = 0; row < rows; row++)
            for (int col = 0; col < cols; col++)
            {
                int serial = c * 613 + r * 271 + row * 23 + col * 7;
                Vector3 p = center + new Vector3((col - 0.5f) * (lotW + 4f), 0f, (row - 0.5f) * (lotD + 4f));
                float w = Rand(lotW - 9.5f, lotW - 4.0f);
                float d = Rand(lotD - 8.5f, lotD - 3.5f);
                float h = Rand(11.5f, 20.5f);
                Color wall = Pick(ResidentialWalls).Lerp(Pick(MidriseWalls), 0.35f);
                int style = Hash01(serial * 29 + 1) < 0.40f ? 1 : (Hash01(serial * 31 + 2) < 0.30f ? 3 : 0);
                Color roof = Pick(FlatRoofs);
                TryAddFlat(p, w, h, d, Rand(-0.02f, 0.02f), wall, style, roof, true);
            }
            if (Hash01(c * 17 + r * 41 + 5) < 0.70f)
                AddTree(center, Rand(8f, 11f), Rand(3.0f, 3.9f), 56000 + c * 31 + r);
        }
    }

    private void BuildMixedBlock(Vector3 center, int c, int r, int di)
    {
        const int cols = 2, rows = 2;
        float lotW = (BlockWidth - 4f - 4f) / cols;
        float lotD = (BlockDepth - 4f - 4f) / rows;
        for (int row = 0; row < rows; row++)
        for (int col = 0; col < cols; col++)
        {
            int serial = c * 701 + r * 293 + row * 29 + col * 11;
            Vector3 p = center + new Vector3((col - 0.5f) * (lotW + 4f), 0f, (row - 0.5f) * (lotD + 4f));
            if (Hash01(serial * 7 + 3) > 0.89f)
            {
                if (Hash01(serial * 11 + 2) < 0.45f)
                    AddTree(p, Rand(7.5f, 10f), Rand(2.7f, 3.6f), 60000 + serial);
                continue;
            }
            bool townhouses = (di == 3 && Hash01(serial * 13 + 4) < 0.20f)
                              || (di == 2 && Hash01(serial * 13 + 4) < 0.12f)
                              || (di == 5 && Hash01(serial * 13 + 4) < 0.16f);
            if (townhouses)
            {
                float w = Rand(lotW - 18f, lotW - 12f);
                float d = Rand(lotD - 8f, lotD - 3f);
                Color wall = Pick(ResidentialWalls);
                Color houseRoof = Hash01(serial * 19 + 5) < 0.35f ? Pick(RoofWarm) : Pick(RoofCool);
                if (!TryAddGabled(p, w, d, Rand(7.8f, 10.8f), Rand(3.5f, 5.2f), Rand(-0.02f, 0.02f),
                        wall, 0, houseRoof, 62000 + serial))
                    AddTree(p, 8.5f, 3f, 63000 + serial);
                continue;
            }
            float bw = Rand(lotW - 10f, lotW - 4.5f);
            float bd = Rand(lotD - 8.5f, lotD - 3.5f);
            float h = di == 2 ? Rand(13f, 26f) : (di == 3 ? Rand(16f, 36f) : Rand(12f, 26f));
            Color bwall = Pick(MidriseWalls);
            int style = h > 23f
                ? (Hash01(serial * 17 + 6) < 0.42f ? 2 : 3)
                : (Hash01(serial * 17 + 6) < 0.38f ? 1 : (Hash01(serial * 19 + 8) < 0.56f ? 4 : 0));
            Color roof = Pick(FlatRoofs);
            float yaw = Rand(-0.02f, 0.02f);
            if (!TryAddFlat(p, bw, h, bd, yaw, bwall, style, roof, true))
            {
                if (Hash01(serial * 23 + 9) < 0.30f)
                    AddTree(p, 8f, 2.8f, 64000 + serial);
            }
        }
        if (Hash01(c * 23 + r * 37 + 7) < 0.47f)
            AddTree(center, Rand(8f, 11.5f), Rand(3.0f, 3.8f), 66000 + c * 41 + r);
    }

    private void BuildBusinessBlock(Vector3 center, int c, int r, int di)
    {
        const int cols = 2, rows = 2;
        float lotW = (BlockWidth - 4f - 4f) / cols;
        float lotD = (BlockDepth - 4f - 4f) / rows;
        for (int row = 0; row < rows; row++)
        for (int col = 0; col < cols; col++)
        {
            int serial = c * 811 + r * 317 + row * 31 + col * 13;
            Vector3 p = center + new Vector3((col - 0.5f) * (lotW + 4f), 0f, (row - 0.5f) * (lotD + 4f));
            if (Hash01(serial * 7 + 1) > 0.92f)
            {
                if (Hash01(serial * 11 + 3) < 0.55f)
                    AddTree(p, Rand(8f, 10.5f), Rand(2.8f, 3.6f), 70000 + serial, true);
                continue;
            }
            float w = Rand(lotW - 10f, lotW - 4.0f);
            float d = Rand(lotD - 8.5f, lotD - 3.8f);
            float totalH = di == 1 ? Rand(27f, 60f) : Rand(25f, 54f);
            Color wall = Pick(TowerWalls);
            int style = Hash01(serial * 17 + 2) < 0.55f ? 2 : 3;
            Color roof = Pick(FlatRoofs);
            float yaw = Rand(-0.018f, 0.018f);
            if (!RectClear(p, w, d, yaw)) continue;
            bool stepped = totalH > 35f && Hash01(serial * 23 + 6) < 0.64f;
            if (stepped)
            {
                float baseH = Rand(8.5f, 14f);
                AddFlatBuilding(p, w, baseH, d, yaw, wall, 4, roof, false, GroundY);
                float topW = w * Rand(0.66f, 0.76f);
                float topD = d * Rand(0.66f, 0.76f);
                AddFlatBuilding(p, topW, totalH - baseH, topD, yaw, wall.Lightened(0.04f), style, roof, true, GroundY + baseH);
            }
            else
            {
                AddFlatBuilding(p, w, totalH, d, yaw, wall, style, roof, true, GroundY);
            }
            OccupyRect(p, w, d, yaw);
        }
    }

    private bool AddPocketPark(Vector3 center, int di)
    {
        Color lawn = di == 6 || di == 0 ? new Color("#648f57") : new Color("#5f8d59");
        Color inner = lawn.Lightened(0.07f);
        Color path = new Color("#d0c1a7");
        float w = BlockWidth - 12f, d = BlockDepth - 12f;
        if (RectTouchesGuard(center.X, center.Z, w * 0.5f + 1.2f, d * 0.5f + 1.2f)) return false;
        float y = GroundY + 0.072f;
        Vector3 c = new(center.X, y, center.Z);
        _greenBatch.Quad(c + new Vector3(-w * 0.5f, 0, -d * 0.5f), c + new Vector3(-w * 0.5f, 0, d * 0.5f),
            c + new Vector3(w * 0.5f, 0, d * 0.5f), c + new Vector3(w * 0.5f, 0, -d * 0.5f), lawn, Vector3.Up);
        _greenBatch.Quad(c + new Vector3(-w * 0.31f, 0.006f, -d * 0.30f), c + new Vector3(-w * 0.31f, 0.006f, d * 0.30f),
            c + new Vector3(w * 0.31f, 0.006f, d * 0.30f), c + new Vector3(w * 0.31f, 0.006f, -d * 0.30f), inner, Vector3.Up);
        Vector3 cp = c + Vector3.Up * 0.013f;
        _greenBatch.Quad(cp + new Vector3(-w * 0.47f, 0, -2.2f), cp + new Vector3(-w * 0.47f, 0, 2.2f),
            cp + new Vector3(w * 0.47f, 0, 2.2f), cp + new Vector3(w * 0.47f, 0, -2.2f), path, Vector3.Up);
        _greenBatch.Quad(cp + new Vector3(-2.2f, 0.002f, -d * 0.46f), cp + new Vector3(-2.2f, 0.002f, d * 0.46f),
            cp + new Vector3(2.2f, 0.002f, d * 0.46f), cp + new Vector3(2.2f, 0.002f, -d * 0.46f), path, Vector3.Up);
        _greenBatch.Quad(cp + new Vector3(-8.8f, 0.005f, -8.8f), cp + new Vector3(-8.8f, 0.005f, 8.8f),
            cp + new Vector3(8.8f, 0.005f, 8.8f), cp + new Vector3(8.8f, 0.005f, -8.8f), new Color("#c8b99f"), Vector3.Up);
        _detailBatch.Cylinder(Flat(center, GroundY + 0.14f), 2.6f, 2.2f, 1.0f, 14, new Color("#b7ad99"), 0f, true);

        int seed = (int)(MathF.Abs(center.X * 0.37f + center.Z * 0.71f)) & 0xFFFF;
        int treeCount = 6 + seed % 4;
        for (int i = 0; i < treeCount; i++)
        {
            float x = Rand(-34f, 34f), z = Rand(-24f, 24f);
            if (MathF.Abs(x) < 5.2f || MathF.Abs(z) < 5.2f) continue;
            AddTree(center + new Vector3(x, 0f, z), Rand(8.0f, 11.8f), Rand(3.0f, 4.0f), 72000 + seed * 5 + i);
        }
        for (int i = 0; i < 2; i++)
        {
            Vector3 bench = center + new Vector3((i == 0 ? -1f : 1f) * 13f, 0f, -10.5f);
            _detailBatch.Box(Flat(bench, GroundY + 0.38f), new Vector3(2.4f, 0.2f, 0.6f), new Color("#8d6a4c"));
            _detailBatch.Box(Flat(bench, GroundY + 0.16f), new Vector3(1.9f, 0.42f, 0.14f), new Color("#555c5d"));
        }
        return true;
    }

    private void AddBlockGround(Vector3 center, int di)
    {
        float y = GroundY + 0.024f;
        Color outer = di == 1 || di == 4 ? new Color("#aaa497")
            : (di == 0 || di == 6 ? new Color("#6d845d") : new Color("#778b67"));
        Color inner = di == 1 || di == 4 ? new Color("#b6afa1")
            : (di == 0 || di == 6 ? new Color("#799066") : new Color("#829571"));
        float hw = BlockWidth * 0.5f - 0.4f, hd = BlockDepth * 0.5f - 0.4f;
        EmitGuardedGroundRect(_greenBatch, center.X, center.Z, hw, hd, y, outer);
        EmitGuardedGroundRect(_greenBatch, center.X, center.Z, hw - 6f, hd - 5f, y + 0.004f, inner);
    }

    /* ------------------------------------------------------------------ */
    /* 建筑合批生成                                                         */
    /* ------------------------------------------------------------------ */

    private bool TryAddFlat(Vector3 center, float w, float h, float d, float yaw, Color wall,
        int style, Color roofColor, bool rooftop)
    {
        if (!RectClear(center, w, d, yaw)) return false;
        AddFlatBuilding(center, w, h, d, yaw, wall, style, roofColor, rooftop, GroundY);
        OccupyRect(center, w, d, yaw);
        return true;
    }

    private bool TryAddGabled(Vector3 center, float w, float d, float eaveH, float rise, float yaw,
        Color wall, int style, Color roofColor, int seed)
    {
        if (!RectClear(center, w, d, yaw)) return false;
        AddGabledHouse(center, w, d, eaveH, rise, yaw, wall, style, roofColor, seed);
        OccupyRect(center, w, d, yaw);
        return true;
    }

    private void AddFlatBuilding(Vector3 center, float w, float h, float d, float yaw, Color wall,
        int style, Color roofColor, bool rooftop, float baseY)
    {
        Vector3 wallCenter = new(center.X, baseY + h * 0.5f, center.Z);
        _facadeBatch.BoxWalls(wallCenter, w, h, d, yaw, wall, style, GroundY);

        Color trim = wall.Lightened(0.10f).Lerp(new Color("#e2d9c8"), 0.25f);
        float topY = baseY + h;
        float yawC = MathF.Cos(yaw), yawS = MathF.Sin(yaw);
        Vector3 Rot(float lx, float y, float lz) => new(center.X + lx * yawC + lz * yawS, y, center.Z - lx * yawS + lz * yawC);

        _detailBatch.Box(new Vector3(center.X, topY - 0.12f, center.Z), new Vector3(w + 0.55f, 0.42f, d + 0.55f), trim, yaw);
        float ux = w / 4.2f, uz = d / 4.2f;
        _roofBatch.Quad(Rot(-w * 0.5f, topY + 0.12f, d * 0.5f), Rot(w * 0.5f, topY + 0.12f, d * 0.5f),
            Rot(w * 0.5f, topY + 0.12f, -d * 0.5f), Rot(-w * 0.5f, topY + 0.12f, -d * 0.5f),
            roofColor, new Vector2(0, 0), new Vector2(ux, 0), new Vector2(ux, uz), new Vector2(0, uz), Vector3.Up);

        if (rooftop)
        {
            int serial = _previewBuildingCount * 37 + 11;
            int units = h > 28f ? 2 : 1;
            for (int i = 0; i < units; i++)
            {
                if (units == 1 && Hash01(serial + i * 13) < 0.25f) continue;
                float lx = (Hash01(serial + i * 17 + 3) - 0.5f) * w * 0.46f;
                float lz = (Hash01(serial + i * 19 + 5) - 0.5f) * d * 0.46f;
                float uw = MathF.Min(6.5f, w * 0.24f), ud = MathF.Min(5.2f, d * 0.26f), uh = 1.4f + 1.3f * Hash01(serial + i * 23);
                Color unitCol = Hash01(serial + i * 29) < 0.45f ? new Color("#b8b9b5") : new Color("#828b8e");
                _detailBatch.Box(Rot(lx, topY + 0.14f + uh * 0.5f, lz), new Vector3(uw, uh, ud), unitCol, yaw);
            }
            // 电梯机房/水箱，只在高楼设置。
            if (h > 42f && w > 22f)
            {
                _detailBatch.Box(Rot(-w * 0.17f, topY + 1.7f, -d * 0.14f),
                    new Vector3(w * 0.20f, 3.0f, d * 0.22f), new Color("#9aa1a2"), yaw);
            }
        }
        _previewBuildingCount++;
    }

    private void AddGabledHouse(Vector3 center, float w, float d, float eaveH, float rise, float yaw,
        Color wall, int style, Color roofColor, int seed)
    {
        float baseY = GroundY;
        float eaveY = baseY + eaveH;
        float ridgeY = eaveY + rise;
        _facadeBatch.BoxWalls(new Vector3(center.X, baseY + eaveH * 0.5f, center.Z), w, eaveH, d, yaw, wall, style, baseY);
        _facadeBatch.GableEnd(new Vector3(center.X, baseY, center.Z), w, d, eaveY, rise, yaw, true, wall, style, baseY);
        _facadeBatch.GableEnd(new Vector3(center.X, baseY, center.Z), w, d, eaveY, rise, yaw, false, wall, style, baseY);

        float overhang = 0.58f;
        float hw = w * 0.5f + overhang;
        float hd = d * 0.5f + overhang;
        float eaveRoof = eaveY - 0.16f;
        float slopeLen = MathF.Sqrt(hw * hw + (ridgeY - eaveRoof) * (ridgeY - eaveRoof));
        float yawC = MathF.Cos(yaw), yawS = MathF.Sin(yaw);
        Vector3 Rot(float lx, float y, float lz) => new(center.X + lx * yawC + lz * yawS, y, center.Z - lx * yawS + lz * yawC);
        float tileU = (d + overhang * 2f) / 1.45f;
        float tileV = slopeLen / 1.75f;
        Color roofTone = roofColor.Lightened(0.025f * (Hash01(seed * 7 + 1) - 0.5f));

        _roofBatch.Quad(Rot(-hw, eaveRoof, -hd), Rot(-hw, eaveRoof, hd), Rot(0f, ridgeY, hd), Rot(0f, ridgeY, -hd),
            roofTone, new Vector2(0, 0), new Vector2(tileU, 0), new Vector2(tileU, tileV), new Vector2(0, tileV), Vector3.Up);
        _roofBatch.Quad(Rot(0f, ridgeY, hd), Rot(hw, eaveRoof, hd), Rot(hw, eaveRoof, -hd), Rot(0f, ridgeY, -hd),
            roofTone.Lightened(0.025f), new Vector2(0, tileV), new Vector2(tileU, tileV), new Vector2(tileU, 0), new Vector2(0, 0),
            Vector3.Up);

        // 屋脊压条与檐口，远看有清晰屋顶轮廓。
        Color ridgeCol = roofColor.Darkened(0.17f);
        Vector3 ridgeA = Rot(0f, ridgeY + 0.06f, -hd + 0.2f);
        Vector3 ridgeB = Rot(0f, ridgeY + 0.06f, hd - 0.2f);
        AddBeam(_detailBatch, ridgeA, ridgeB, 0.15f, ridgeCol, 5);
        Color plinth = wall.Darkened(0.10f).Lerp(new Color("#8f8980"), 0.5f);
        _detailBatch.Box(new Vector3(center.X, baseY + 0.26f, center.Z), new Vector3(w + 0.25f, 0.52f, d + 0.25f), plinth, yaw);
        if (Hash01(seed * 11 + 3) < 0.58f)
        {
            float cx = (Hash01(seed * 13 + 5) - 0.5f) * w * 0.32f;
            float cz = (Hash01(seed * 17 + 7) - 0.5f) * d * 0.36f;
            float localSlopeY = ridgeY - MathF.Abs(cx) * ((ridgeY - eaveRoof) / hw);
            Vector3 chimney = Rot(cx, localSlopeY + 0.9f, cz);
            Color chCol = Hash01(seed * 19 + 9) < 0.5f ? new Color("#8a6758") : new Color("#a09587");
            _detailBatch.Box(chimney, new Vector3(0.85f, 1.9f, 0.85f), chCol, yaw);
            _detailBatch.Box(chimney + Vector3.Up * 1.02f, new Vector3(1.05f, 0.18f, 1.05f), chCol.Darkened(0.15f), yaw);
        }
        _previewBuildingCount++;
    }

    /* ------------------------------------------------------------------ */
    /* 高模主塔群                                                           */
    /* ------------------------------------------------------------------ */

    private void BuildTowers()
    {
        if (_towersBuilt) return;
        _towersBuilt = true;
        HighPolyCityTowerKit.EnsureLoaded();

        foreach (var plan in PlannedTowers)
        {
            Vector3 pos = Flat(MapToWorld(plan.IX, plan.IY));
            float guardRadius = 0.5f * MathF.Sqrt(plan.W * plan.W + plan.D * plan.D) + 3f;
            if (_routeCenteredMap && RectTouchesGuard(pos.X, pos.Z, guardRadius, guardRadius)) continue;
            PlaceHighPolyTower(plan.Profile, pos, plan.W, plan.H, plan.D, plan.Yaw);
        }
        foreach (var site in _canyonTowerSites)
        {
            PlaceHighPolyTower(site.Profile, site.Pos, site.W, site.H, site.D, site.Yaw);
        }

        // 高模塔楼全覆盖：商务带/主轴/港口/中城的街坊基座、剩余街区与远景天际线。
        BuildHighPolyTowerField();

        // 主塔/地标塔基座与入口广场。
        AddTowerPlaza(_heroTowerCenter, 58f, new Color("#d4cbbb"), new Color("#6f905d"));
        foreach (var plan in PlannedTowers)
        {
            if (plan.Profile == "spire" || plan.Profile == "tall" || plan.Profile == "twin")
            {
                Vector3 pos = Flat(MapToWorld(plan.IX, plan.IY));
                float guardRadius = 0.5f * MathF.Sqrt(plan.W * plan.W + plan.D * plan.D) + 3f;
                if (!_routeCenteredMap || !RectTouchesGuard(pos.X, pos.Z, guardRadius, guardRadius))
                    AddTowerPlaza(pos, MathF.Max(plan.W, plan.D) * 0.86f, new Color("#c8c1b4"), new Color("#718d63"));
            }
        }
        foreach (var site in _canyonTowerSites)
            AddTowerPlaza(site.Pos, MathF.Max(site.W, site.D) * 0.82f, new Color("#c8c1b4"), new Color("#718d63"));

        CommitStreetKitBatches();
        GD.Print($"[CityVisionPreview] towers highPoly={_previewTowerCount} planned={PlannedTowers.Length} canyon={_canyonTowerSites.Count} " +
                 $"detailSites={_detailTowerSites.Count} field={_streetKitTowerCount} skyline={_streetKitSkylineCount}");
    }

    private void BuildHighPolyTowerField()
    {
        var rng = new Random(4177);
        string[] profiles = { "tall", "terraces", "cantilever", "twin", "slab", "mid", "low", "spire", "mid", "tall" };
        string[] midProfiles = { "mid", "low", "terraces", "slab", "cantilever", "tall", "twin" };
        Vector2[] towerOffsets = { new(0f, 0f), new(-30f, 0f), new(30f, 0f), new(0f, -23f), new(0f, 23f) };
        const int nearBudget = 6;
        const int farBudget = 92;
        int nearLeft = nearBudget, farLeft = farBudget;

        // 1) 街坊预留基座：街墙 + 塔楼的完整街区核心。
        foreach (var site in _detailTowerSites)
        {
            if (nearLeft <= 0 && farLeft <= 0) break;
            bool near = _clearance.Distance(site.Pos) < 330f && nearLeft > 0;
            if (!near && farLeft <= 0) continue;
            float w = site.District == 1 ? 31f + (float)rng.NextDouble() * 6f : 27f + (float)rng.NextDouble() * 6f;
            float d = site.District == 1 ? 28f + (float)rng.NextDouble() * 5f : 25f + (float)rng.NextDouble() * 5f;
            float h = site.District switch
            {
                1 => 88f + (float)rng.NextDouble() * 78f,
                4 => 74f + (float)rng.NextDouble() * 62f,
                _ => 56f + (float)rng.NextDouble() * 40f,
            };
            string profile = profiles[rng.Next(profiles.Length)];
            if (h < 78f && profile == "spire") profile = "terraces";
            float yaw = ((float)rng.NextDouble() - 0.5f) * 0.24f;
            Vector3 pos = new(site.Pos.X, GroundY, site.Pos.Z);
            if (!RectClear(site.Pos, w, d, yaw, true, 3.2f, 0.3f, 0.8f)) continue;
            MeshInstance3D? tower = HighPolyCityTowerKit.CreateTower(profile, near, pos, w, h, d, yaw, this, near || _clearance.Distance(site.Pos) < 300f);
            if (tower == null) continue;
            tower.VisibilityRangeEnd = near ? 500f : 850f;
            tower.VisibilityRangeEndMargin = 48f;
            tower.ExtraCullMargin = 60f;
            OccupyRect(site.Pos, w, d, yaw, 1.6f);
            _previewTowerCount++;
            _streetKitTowerCount++;
            if (near) nearLeft--; else farLeft--;
        }

        // 2) 其余有效街坊补充高模塔楼（街区内部或四角）。
        for (int r = 0; r < GridRows; r++)
        {
            for (int c = 0; c < GridColumns; c++)
            {
                if (!_activeBlocks[c, r]) continue;
                if (farLeft <= 0 && nearLeft <= 0) break;
                Vector3 center = Flat(new Vector3(
                    _gridOrigin.X + (c + 0.5f) * GridPitchX,
                    GroundY,
                    _gridOrigin.Z + (r + 0.5f) * GridPitchZ));
                int di = NearestDistrict(center, out float dist);
                float chance = di switch { 1 => 0.90f, 4 => 0.82f, 3 => 0.56f, 2 => 0.48f, 5 => 0.36f, _ => 0.30f };
                if (Hash01(c * 131 + r * 197 + 17) > chance) continue;
                bool near = dist < 360f && nearLeft > 0;
                if (!near && farLeft <= 0) continue;
                float w = 25f + (float)rng.NextDouble() * 10f;
                float d = 23f + (float)rng.NextDouble() * 10f;
                float h = di switch
                {
                    1 => 78f + (float)rng.NextDouble() * 86f,
                    4 => 68f + (float)rng.NextDouble() * 70f,
                    3 => 54f + (float)rng.NextDouble() * 58f,
                    2 => 46f + (float)rng.NextDouble() * 62f,
                    _ => 38f + (float)rng.NextDouble() * 46f,
                };
                string profile = h < 68f ? midProfiles[rng.Next(midProfiles.Length)] : profiles[rng.Next(profiles.Length)];
                float yaw = ((float)rng.NextDouble() - 0.5f) * 0.5f;
                bool placed = false;
                foreach (Vector2 offset in towerOffsets)
                {
                    Vector3 p = center + new Vector3(offset.X, 0f, offset.Y);
                    if (!RectClear(p, w, d, yaw, true, 4.0f, 0.8f, 1.8f)) continue;
                    MeshInstance3D? tower = HighPolyCityTowerKit.CreateTower(profile, near, new Vector3(p.X, GroundY, p.Z), w, h, d, yaw, this, near || dist < 300f);
                    if (tower == null) continue;
                    tower.VisibilityRangeEnd = near ? 500f : 850f;
                    tower.VisibilityRangeEndMargin = 48f;
                    tower.ExtraCullMargin = 60f;
                    OccupyRect(p, w, d, yaw, 1.6f);
                    _previewTowerCount++;
                    _streetKitTowerCount++;
                    if (near) nearLeft--; else farLeft--;
                    placed = true;
                    break;
                }
                if (placed) continue;
            }
        }

        // 3) 远景天际线环：城区外缘的高模塔群，让地平线延续到远处。
        float gridCenterX = _gridOrigin.X + GridColumns * GridPitchX * 0.5f;
        float gridCenterZ = _gridOrigin.Z + GridRows * GridPitchZ * 0.5f;
        int skylineBudget = 88;
        for (int i = 0; i < 104 && skylineBudget > 0; i++)
        {
            float ang = MathF.Tau * (i + 0.35f * (float)rng.NextDouble()) / 104f;
            float rx = 2550f + (float)rng.NextDouble() * 1050f;
            float rz = 1850f + (float)rng.NextDouble() * 900f;
            Vector3 p = new(gridCenterX + MathF.Cos(ang) * rx, GroundY, gridCenterZ + MathF.Sin(ang) * rz);
            float w = 30f + (float)rng.NextDouble() * 14f;
            float d = 28f + (float)rng.NextDouble() * 12f;
            float h = 82f + (float)rng.NextDouble() * 118f;
            string profile = profiles[rng.Next(profiles.Length)];
            float yaw = (float)rng.NextDouble() * MathF.Tau;
            if (!RectClear(p, w, d, yaw, true, 8f, 2f, 2.0f)) continue;
            MeshInstance3D? tower = HighPolyCityTowerKit.CreateTower(profile, false, new Vector3(p.X, GroundY, p.Z), w, h, d, yaw, this, false);
            if (tower == null) continue;
            tower.VisibilityRangeEnd = 2500f;
            tower.VisibilityRangeEndMargin = 180f;
            tower.ExtraCullMargin = 120f;
            OccupyRect(p, w, d, yaw, 1.6f);
            _previewTowerCount++;
            _streetKitSkylineCount++;
            skylineBudget--;
        }
    }

    private bool PlaceHighPolyTower(string profile, Vector3 pos, float w, float h, float d, float yaw)
    {
        float routeDistance = _clearance.Distance(pos);
        if (routeDistance < HalfW + SidewalkWidth + MathF.Max(w, d) * 0.55f) return false;
        if (!OccupiedClear(pos, w, d, yaw, 2.0f)) return false;
        MeshInstance3D? tower = HighPolyCityTowerKit.CreateTower(profile, routeDistance < 340f, new Vector3(pos.X, GroundY, pos.Z),
            w, h, d, yaw, this, routeDistance < 300f);
        if (tower == null) return false;
        tower.VisibilityRangeEnd = 620f;
        tower.VisibilityRangeEndMargin = 48f;
        tower.ExtraCullMargin = 60f;
        OccupyRect(pos, w, d, yaw, 1.2f);
        _previewTowerCount++;
        return true;
    }

    private void AddTowerPlaza(Vector3 center, float radius, Color paving, Color borderGreen)
    {
        Vector3 c = Flat(center, GroundY + 0.075f);
        float r = radius * 0.5f + 7f;
        float ro = r + 5f;
        // 塔楼广场若与赛道保护走廊相交，宁可取消整块铺装也不把地坪/绿化叠到行车道。
        if (RectTouchesGuard(center.X, center.Z, ro + 1.2f, ro + 1.2f)) return;
        _greenBatch.Quad(c + new Vector3(-r, 0f, -r), c + new Vector3(-r, 0f, r),
            c + new Vector3(r, 0f, r), c + new Vector3(r, 0f, -r), paving, Vector3.Up);
        // 只画绿带外框，避免把广场中心覆盖掉。
        _greenBatch.Quad(c + new Vector3(-ro, 0.004f, -ro), c + new Vector3(-ro, 0.004f, -ro + 5f),
            c + new Vector3(ro, 0.004f, -ro + 5f), c + new Vector3(ro, 0.004f, -ro), borderGreen, Vector3.Up);
        _greenBatch.Quad(c + new Vector3(-ro, 0.004f, ro - 5f), c + new Vector3(-ro, 0.004f, ro),
            c + new Vector3(ro, 0.004f, ro), c + new Vector3(ro, 0.004f, ro - 5f), borderGreen, Vector3.Up);
        _greenBatch.Quad(c + new Vector3(-ro, 0.004f, -ro + 5f), c + new Vector3(-ro, 0.004f, ro - 5f),
            c + new Vector3(-ro + 5f, 0.004f, ro - 5f), c + new Vector3(-ro + 5f, 0.004f, -ro + 5f), borderGreen, Vector3.Up);
        _greenBatch.Quad(c + new Vector3(ro - 5f, 0.004f, -ro + 5f), c + new Vector3(ro - 5f, 0.004f, ro - 5f),
            c + new Vector3(ro, 0.004f, ro - 5f), c + new Vector3(ro, 0.004f, -ro + 5f), borderGreen, Vector3.Up);
        for (int i = 0; i < 4; i++)
        {
            float a = MathF.PI * 0.25f + i * MathF.PI * 0.5f;
            Vector3 p = center + new Vector3(MathF.Cos(a) * (r + 1.5f), 0f, MathF.Sin(a) * (r + 1.5f));
            AddTree(p, 8f + 1.6f * (i & 1), 2.7f, 76000 + (int)(MathF.Abs(center.X + center.Z)) + i, true);
        }
    }

    /* ------------------------------------------------------------------ */
    /* 地标：拱顶南站、椭圆体育场                                           */
    /* ------------------------------------------------------------------ */

    private void BuildLandmarks()
    {
        if (_routeCenteredMap && RectTouchesGuard(_stationCenter.X, _stationCenter.Z, 520f, 210f))
            GD.Print("[CityVisionPreview] south station skipped: route corridor overlap");
        else
            BuildSouthStation();
        if (_routeCenteredMap && RectTouchesGuard(_stadiumCenter.X, _stadiumCenter.Z, 300f, 240f))
            GD.Print("[CityVisionPreview] stadium skipped: route corridor overlap");
        else
            BuildStadium();
        Vector3 civic = _oldParkCenter + new Vector3(-_oldParkRx * 0.56f, 0f, 0f);
        if (_routeCenteredMap && RectTouchesGuard(civic.X, civic.Z, 45f, 45f))
            GD.Print("[CityVisionPreview] civic tower skipped: route corridor overlap");
        else
            BuildCivicTower();
    }

    private void BuildSouthStation()
    {
        Vector3 c = Flat(_stationCenter);
        Color stone = new("#d8cbb4");
        Color stoneWarm = new("#cbbba2");
        Color copper = new("#6f8e8a");
        Color slate = new("#56666b");

        // 站前礼仪广场：棋盘石材、中轴落客带、法式树阵花坛与喷泉。
        float plazaY = GroundY + 0.085f;
        float pLeft = c.X - 500f, pRight = c.X + 500f;
        float pTop = c.Z - 176f, pBottom = c.Z - 38f;
        _greenBatch.Quad(new Vector3(pLeft, plazaY, pTop), new Vector3(pLeft, plazaY, pBottom),
            new Vector3(pRight, plazaY, pBottom), new Vector3(pRight, plazaY, pTop), new Color("#c3b9a8"), Vector3.Up);
        for (int row = 0; row < 3; row++)
        for (int col = 0; col < 8; col++)
        {
            float xa = pLeft + col * 125f, xb = xa + 125f;
            float za = pTop + row * 46f, zb = za + 46f;
            Color tile = ((row + col) & 1) == 0 ? new Color("#cec4b3") : new Color("#bcb2a1");
            tile = tile.Lightened(0.025f * Hash01(row * 17 + col * 23 + 4));
            _greenBatch.Quad(new Vector3(xa, plazaY + 0.004f, za), new Vector3(xa, plazaY + 0.004f, zb),
                new Vector3(xb, plazaY + 0.004f, zb), new Vector3(xb, plazaY + 0.004f, za), tile, Vector3.Up);
        }
        _greenBatch.Quad(new Vector3(c.X - 68f, plazaY + 0.011f, pTop + 2f), new Vector3(c.X - 68f, plazaY + 0.011f, pBottom),
            new Vector3(c.X + 68f, plazaY + 0.011f, pBottom), new Vector3(c.X + 68f, plazaY + 0.011f, pTop + 2f),
            new Color("#ded7ca"), Vector3.Up);
        for (int side = -1; side <= 1; side += 2)
        {
            Vector3 laneEdge = new(c.X + side * 69f, plazaY + 0.015f, (pTop + pBottom) * 0.5f);
            _detailBatch.Box(laneEdge, new Vector3(1.4f, 0.07f, pBottom - pTop - 4f), new Color("#a99d89"));
            for (int col = 0; col < 3; col++)
            for (int row = 0; row < 2; row++)
            {
                Vector3 lp = c + new Vector3(side * (182f + col * 124f), 0f, -116f + row * 52f);
                const float gw = 45f, gd = 16.5f;
                _greenBatch.Quad(Flat(lp, plazaY + 0.007f) + new Vector3(-gw - 4f, 0, -gd - 4f),
                    Flat(lp, plazaY + 0.007f) + new Vector3(-gw - 4f, 0, gd + 4f),
                    Flat(lp, plazaY + 0.007f) + new Vector3(gw + 4f, 0, gd + 4f),
                    Flat(lp, plazaY + 0.007f) + new Vector3(gw + 4f, 0, -gd - 4f), new Color("#b1a794"), Vector3.Up);
                Color lawn = ((col + row) & 1) == 0 ? new Color("#668b59") : new Color("#5f8554");
                _greenBatch.Quad(Flat(lp, plazaY + 0.011f) + new Vector3(-gw, 0, -gd),
                    Flat(lp, plazaY + 0.011f) + new Vector3(-gw, 0, gd),
                    Flat(lp, plazaY + 0.011f) + new Vector3(gw, 0, gd),
                    Flat(lp, plazaY + 0.011f) + new Vector3(gw, 0, -gd), lawn, Vector3.Up);
                // 低矮修剪绿篱围合花坛。
                Color hedge = new("#466a43");
                _detailBatch.Box(Flat(lp + new Vector3(0f, 0f, -gd - 1.2f), GroundY + 0.34f), new Vector3(gw * 2f + 2.8f, 0.68f, 1.3f), hedge);
                _detailBatch.Box(Flat(lp + new Vector3(0f, 0f, gd + 1.2f), GroundY + 0.34f), new Vector3(gw * 2f + 2.8f, 0.68f, 1.3f), hedge);
                _detailBatch.Box(Flat(lp + new Vector3(-gw - 0.8f, 0f, 0f), GroundY + 0.34f), new Vector3(1.3f, 0.68f, gd * 2f), hedge);
                _detailBatch.Box(Flat(lp + new Vector3(gw + 0.8f, 0f, 0f), GroundY + 0.34f), new Vector3(1.3f, 0.68f, gd * 2f), hedge);
                for (int k = 0; k < 4; k++)
                {
                    Vector3 tp = lp + new Vector3(-30f + k * 20f, 0f, (k % 2 == 0 ? -5.2f : 5.2f));
                    AddTree(tp, 8.4f + 1.4f * Hash01(col * 31 + row * 17 + k * 7 + side * 3), 2.9f,
                        80000 + (side + 1) * 500 + col * 47 + row * 23 + k, true);
                }
            }
            Vector3 fp = c + new Vector3(side * 103f, 0f, -116f);
            _detailBatch.Cylinder(Flat(fp, GroundY + 0.17f), 7.4f, 6.8f, 0.8f, 20, new Color("#c4b8a4"), 0f, true);
            _detailBatch.Cylinder(Flat(fp, GroundY + 0.75f), 6.0f, 6.0f, 0.16f, 20, new Color("#3f8397"), 0f, true);
            _detailBatch.Cylinder(Flat(fp, GroundY + 0.7f), 1.25f, 0.8f, 2.3f, 12, new Color("#b8ad9a"), 0f, true);
            _detailBatch.Cylinder(Flat(fp, GroundY + 3.05f), 2.7f, 2.35f, 0.4f, 16, new Color("#c7bca8"), 0f, true);
            _detailBatch.Cylinder(Flat(fp, GroundY + 3.4f), 2.1f, 2.1f, 0.13f, 16, new Color("#5b9cb0"), 0f, true);
            // 中轴灯柱。
            for (int k = 0; k < 4; k++)
            {
                Vector3 lp = c + new Vector3(side * 75f, GroundY + 0.18f, -160f + k * 39f);
                _detailBatch.Cylinder(lp, 0.15f, 0.10f, 5.1f, 7, new Color("#303a41"));
                _detailBatch.Box(lp + Vector3.Up * 5.05f, new Vector3(0.5f, 0.5f, 0.5f), new Color("#f0dfbd"));
            }
        }

        // 主站房。
        Vector3 hall = c + new Vector3(0f, 0f, 2f);
        float hallW = 252f, hallD = 62f, hallH = 25f;
        _detailBatch.Box(new Vector3(hall.X, GroundY + 0.8f, hall.Z), new Vector3(296f, 1.6f, 98f), new Color("#b9b0a1"));
        _facadeBatch.BoxWalls(new Vector3(hall.X, GroundY + 1.6f + hallH * 0.5f, hall.Z), hallW, hallH, hallD, 0f,
            stone, 5, GroundY + 1.4f);
        AddBarrelVaultX(new Vector3(hall.X, GroundY + 1.6f + hallH, hall.Z), hallW + 2f, hallD * 0.5f + 0.8f,
            copper, 12, 20);

        // 两侧副楼与屋顶。
        for (int side = -1; side <= 1; side += 2)
        {
            Vector3 wing = c + new Vector3(side * 172f, 0f, 12f);
            _facadeBatch.BoxWalls(new Vector3(wing.X, GroundY + 1.6f + 10.5f, wing.Z), 82f, 21f, 52f, 0f,
                stoneWarm, 5, GroundY + 1.4f);
            AddGableRoofSimple(wing, 82f, 52f, GroundY + 22.6f, 8.5f, 0f, slate);
        }

        // 中央钟楼：面向站前广场（-Z）。
        Vector3 tower = c + new Vector3(0f, 0f, -39f);
        float towerH = 52f, towerW = 31f, towerD = 27f;
        _facadeBatch.BoxWalls(new Vector3(tower.X, GroundY + 1.6f + towerH * 0.5f, tower.Z), towerW, towerH, towerD, 0f,
            stone.Lightened(0.04f), 5, GroundY + 1.4f);
        _detailBatch.Box(new Vector3(tower.X, GroundY + 1.6f + towerH + 0.7f, tower.Z), new Vector3(towerW + 2.8f, 1.4f, towerD + 2.8f),
            new Color("#c1b49e"));
        _detailBatch.Cylinder(new Vector3(tower.X, GroundY + 1.6f + towerH + 1.4f, tower.Z), 19.5f, 0f, 19f, 4,
            copper, Mathf.Pi * 0.25f, false);
        AddBeam(_detailBatch, new Vector3(tower.X, GroundY + 1.6f + towerH + 20f, tower.Z),
            new Vector3(tower.X, GroundY + 1.6f + towerH + 29f, tower.Z), 0.22f, new Color("#d3b466"), 6);

        // 钟面与指针。
        Vector3 clockCenter = new(tower.X, GroundY + 1.6f + towerH - 9.5f, tower.Z - towerD * 0.5f - 0.20f);
        Vector3 faceNormal = Vector3.Back;
        AddClockFace(_detailBatch, clockCenter, faceNormal, 7.6f, new Color("#c7a65a"), new Color("#f2ead9"));
        Vector3 minuteDir = new Vector3(0.35f, 0.94f, 0f).Normalized();
        Vector3 hourDir = new Vector3(-0.70f, 0.45f, 0f).Normalized();
        AddBeam(_detailBatch, clockCenter + Vector3.Back * 0.15f, clockCenter + Vector3.Back * 0.15f + minuteDir * 5.5f,
            0.18f, new Color("#3d4448"), 5);
        AddBeam(_detailBatch, clockCenter + Vector3.Back * 0.16f, clockCenter + Vector3.Back * 0.16f + hourDir * 3.8f,
            0.24f, new Color("#3d4448"), 5);

        // 站后雨棚与轨道方向体量。
        for (int i = 0; i < 4; i++)
        {
            float zz = c.Z + 54f + i * 18f;
            _detailBatch.Box(new Vector3(c.X, GroundY + 6.2f, zz), new Vector3(270f, 0.5f, 9.5f), new Color("#8b999d"));
            for (int k = -5; k <= 5; k++)
            {
                Vector3 post = new(c.X + k * 25f, GroundY + 3.0f, zz);
                _detailBatch.Cylinder(new Vector3(post.X, GroundY, post.Z), 0.32f, 0.26f, 6.2f, 6, new Color("#6e7a7e"));
            }
        }
    }

    private void AddBarrelVaultX(Vector3 springCenter, float length, float radius, Color color, int arcSegments, int xSegments)
    {
        // 以 RoofBatch 的合批方式生成半圆拱顶，沿 X 方向展开。
        Vector3 center = springCenter;
        for (int x = 0; x < xSegments; x++)
        {
            float x0 = center.X - length * 0.5f + length * x / xSegments;
            float x1 = center.X - length * 0.5f + length * (x + 1) / xSegments;
            for (int s = 0; s < arcSegments; s++)
            {
                float a0 = MathF.PI * s / arcSegments;
                float a1 = MathF.PI * (s + 1) / arcSegments;
                Vector3 p00 = new(x0, center.Y + MathF.Sin(a0) * radius, center.Z + MathF.Cos(a0) * radius);
                Vector3 p10 = new(x0, center.Y + MathF.Sin(a1) * radius, center.Z + MathF.Cos(a1) * radius);
                Vector3 p11 = new(x1, center.Y + MathF.Sin(a1) * radius, center.Z + MathF.Cos(a1) * radius);
                Vector3 p01 = new(x1, center.Y + MathF.Sin(a0) * radius, center.Z + MathF.Cos(a0) * radius);
                Vector3 n = new(0f, MathF.Sin((a0 + a1) * 0.5f), MathF.Cos((a0 + a1) * 0.5f));
                _roofBatch.Quad(p00, p10, p11, p01, color,
                    new Vector2(x * length / xSegments / 2.2f, a0 * radius / 1.7f),
                    new Vector2(x * length / xSegments / 2.2f, a1 * radius / 1.7f),
                    new Vector2((x + 1) * length / xSegments / 2.2f, a1 * radius / 1.7f),
                    new Vector2((x + 1) * length / xSegments / 2.2f, a0 * radius / 1.7f), n);
            }
        }
    }

    private void AddGableRoofSimple(Vector3 center, float w, float d, float eaveY, float rise, float yaw, Color color)
    {
        Vector3 half = new(w * 0.5f, 0f, d * 0.5f);
        _roofBatch.Quad(center + RotY(new Vector3(-half.X, 0f, -half.Z), yaw) + Vector3.Up * (eaveY - center.Y),
            center + RotY(new Vector3(0f, 0f, -half.Z), yaw) + Vector3.Up * (eaveY + rise - center.Y),
            center + RotY(new Vector3(0f, 0f, half.Z), yaw) + Vector3.Up * (eaveY + rise - center.Y),
            center + RotY(new Vector3(-half.X, 0f, half.Z), yaw) + Vector3.Up * (eaveY - center.Y), color,
            new Vector2(0f, 0f), new Vector2(0f, rise / 1.7f), new Vector2(d / 1.5f, rise / 1.7f), new Vector2(d / 1.5f, 0f),
            Vector3.Up);
        _roofBatch.Quad(center + RotY(new Vector3(half.X, 0f, -half.Z), yaw) + Vector3.Up * (eaveY - center.Y),
            center + RotY(new Vector3(half.X, 0f, half.Z), yaw) + Vector3.Up * (eaveY - center.Y),
            center + RotY(new Vector3(0f, 0f, half.Z), yaw) + Vector3.Up * (eaveY + rise - center.Y),
            center + RotY(new Vector3(0f, 0f, -half.Z), yaw) + Vector3.Up * (eaveY + rise - center.Y),
            color.Lightened(0.03f), new Vector2(0f, 0f), new Vector2(d / 1.5f, 0f),
            new Vector2(d / 1.5f, rise / 1.7f), new Vector2(0f, rise / 1.7f), Vector3.Up);
    }

    private static void AddClockFace(MeshBatch batch, Vector3 center, Vector3 normal, float radius, Color rim, Color face)
    {
        // 构造面向 -Z 的圆盘（法线朝站前广场）。
        Vector3 right = Vector3.Right;
        Vector3 up = Vector3.Up;
        Vector3 prevRim = center + right * (radius + 0.85f);
        Vector3 prevFace = center + right * radius;
        float rimOuter = radius + 0.85f;
        for (int i = 1; i <= 28; i++)
        {
            float a = MathF.Tau * i / 28f;
            Vector3 dir = right * MathF.Cos(a) + up * MathF.Sin(a);
            Vector3 pRim = center + dir * rimOuter;
            Vector3 pFace = center + dir * radius;
            // 只画外圈环带，避免圆盘重叠导致钟面被遮住。
            batch.Tri(prevFace, prevRim, pRim, rim, normal);
            batch.Tri(prevFace, pRim, pFace, rim, normal);
            batch.Tri(center, prevFace, pFace, face, normal);
            prevRim = pRim;
            prevFace = pFace;
        }
    }

    private void BuildStadium()
    {
        Vector3 c = Flat(_stadiumCenter);
        Color concrete = new("#d1c7b5");
        Color concreteDark = new("#a69b89");
        Color canopy = new("#e4ddd0");
        Color canopyEdge = new("#4f7771");
        Color track = new("#b8614e");
        Color fieldA = new("#4e8b50");
        Color fieldB = new("#5b9758");
        float rx = 232f, rz = 174f;

        // 场芯：草坪与环形跑道。
        AddEllipseFan(_greenBatch, c, rx * 0.74f, rz * 0.74f, GroundY + 0.10f, new Color("#758174"), 64);
        AddEllipseRing(_greenBatch, c, 92f, 60f, 106f, 72f, GroundY + 0.115f, track, 64);
        AddEllipseRing(_greenBatch, c, 103f, 69f, 108f, 74f, GroundY + 0.12f, new Color("#d8c8b1"), 64);
        AddEllipseFan(_greenBatch, c, 91f, 59f, GroundY + 0.13f, fieldA, 64);
        for (int i = -4; i <= 4; i++)
        {
            float z0 = c.Z + i * 12.5f - 5f;
            float z1 = z0 + 10f;
            float zz0 = (z0 - c.Z) / 59f, zz1 = (z1 - c.Z) / 59f;
            float half0 = 91f * MathF.Sqrt(MathF.Max(0f, 1f - zz0 * zz0)) * 0.86f;
            float half1 = 91f * MathF.Sqrt(MathF.Max(0f, 1f - zz1 * zz1)) * 0.86f;
            Color stripe = (i & 1) == 0 ? fieldA : fieldB;
            _greenBatch.Quad(new Vector3(c.X - half0, GroundY + 0.138f, z0), new Vector3(c.X + half0, GroundY + 0.138f, z0),
                new Vector3(c.X + half1, GroundY + 0.138f, z1), new Vector3(c.X - half1, GroundY + 0.138f, z1), stripe, Vector3.Up);
        }
        // 中线与中圈。
        _greenBatch.Quad(new Vector3(c.X - 0.18f, GroundY + 0.145f, c.Z - 59f), new Vector3(c.X + 0.18f, GroundY + 0.145f, c.Z - 59f),
            new Vector3(c.X + 0.18f, GroundY + 0.145f, c.Z + 59f), new Vector3(c.X - 0.18f, GroundY + 0.145f, c.Z + 59f),
            new Color("#e4e0d3"), Vector3.Up);
        AddEllipseRing(_greenBatch, c, 13.6f, 13.6f, 14.1f, 14.1f, GroundY + 0.145f, new Color("#e4e0d3"), 36);
        for (int side = -1; side <= 1; side += 2)
        {
            Vector3 goal = new(c.X + side * 80f, GroundY + 0.14f, c.Z);
            for (int k = 0; k < 3; k++)
            {
                Vector3 gp = goal + new Vector3(side * k * 0.35f, 0.1f + k * 3.4f, 0f);
                AddBeam(_detailBatch, gp + new Vector3(0f, 0f, -8.5f), gp + new Vector3(0f, 0f, 8.5f), 0.13f, new Color("#f1eee5"), 5);
            }
        }

        // 看台内坡：分环、分扇区着色。
        const int seg = 64;
        for (int band = 0; band < 5; band++)
        {
            float f0 = band / 5f, f1 = (band + 1) / 5f;
            float inRx = Mathf.Lerp(112f, rx * 0.93f, f0), inRz = Mathf.Lerp(78f, rz * 0.93f, f0);
            float outRx = Mathf.Lerp(112f, rx * 0.93f, f1), outRz = Mathf.Lerp(78f, rz * 0.93f, f1);
            float y0 = GroundY + Mathf.Lerp(1.6f, 23f, f0), y1 = GroundY + Mathf.Lerp(1.6f, 23f, f1);
            for (int i = 0; i < seg; i++)
            {
                float a0 = MathF.Tau * i / seg, a1 = MathF.Tau * (i + 1) / seg;
                Vector3 p00 = new(c.X + MathF.Cos(a0) * inRx, y0, c.Z + MathF.Sin(a0) * inRz);
                Vector3 p10 = new(c.X + MathF.Cos(a1) * inRx, y0, c.Z + MathF.Sin(a1) * inRz);
                Vector3 p11 = new(c.X + MathF.Cos(a1) * outRx, y1, c.Z + MathF.Sin(a1) * outRz);
                Vector3 p01 = new(c.X + MathF.Cos(a0) * outRx, y1, c.Z + MathF.Sin(a0) * outRz);
                Color seat = ((i / 4 + band) & 1) == 0 ? new Color("#3e6478") : new Color("#a25548");
                if (band == 4) seat = new Color("#d2c5ae");
                Vector3 n = new(-MathF.Cos((a0 + a1) * 0.5f), 0.9f, -MathF.Sin((a0 + a1) * 0.5f));
                _detailBatch.Quad(p00, p10, p11, p01, seat, n);
            }
        }
        // 放射状疏散通道。
        for (int i = 0; i < 16; i++)
        {
            float a = MathF.Tau * i / 16f + MathF.PI / 16f;
            Vector3 dir = new(MathF.Cos(a), 0f, MathF.Sin(a));
            Vector3 pIn = new(c.X + dir.X * 114f, GroundY + 2.2f, c.Z + dir.Z * 80f);
            Vector3 pOut = new(c.X + dir.X * rx * 0.93f, GroundY + 23.6f, c.Z + dir.Z * rz * 0.93f);
            // 用窄长浅色条表现通道，沿椭圆外扩方向铺设。
            Vector3 side = new(-dir.Z, 0f, dir.X);
            Vector3 pInL = pIn - side * 1.2f, pInR = pIn + side * 1.2f;
            Vector3 pOutL = pOut - side * 1.2f, pOutR = pOut + side * 1.2f;
            _detailBatch.Quad(pInL, pInR, pOutR, pOutL, new Color("#d6ccb8"), Vector3.Up);
        }

        // 外立面与屋顶环。
        float wallRx = rx * 1.02f, wallRz = rz * 1.02f, wallH = 27.5f;
        for (int i = 0; i < seg; i++)
        {
            float a0 = MathF.Tau * i / seg, a1 = MathF.Tau * (i + 1) / seg;
            Vector3 d0 = new(MathF.Cos(a0), 0f, MathF.Sin(a0));
            Vector3 d1 = new(MathF.Cos(a1), 0f, MathF.Sin(a1));
            Vector3 b0 = new(c.X + d0.X * wallRx, GroundY + 0.1f, c.Z + d0.Z * wallRz);
            Vector3 b1 = new(c.X + d1.X * wallRx, GroundY + 0.1f, c.Z + d1.Z * wallRz);
            Vector3 t0 = b0 + Vector3.Up * wallH, t1 = b1 + Vector3.Up * wallH;
            Color wallCol = (i % 4 == 0) ? concreteDark : (i % 2 == 0 ? concrete : concrete.Lightened(0.04f));
            _detailBatch.Quad(b0, b1, t1, t0, wallCol, (d0 + d1).Normalized());
            if (i % 4 == 0)
            {
                Vector3 pil0 = new(c.X + d0.X * (wallRx + 1.4f), GroundY, c.Z + d0.Z * (wallRz + 1.4f));
                _detailBatch.Box(pil0 + Vector3.Up * (wallH * 0.5f + 0.5f), new Vector3(3.5f, wallH + 1.2f, 3.5f), concreteDark);
            }
        }
        // 顶棚：外挑环形屋盖，带绿色收边。
        AddEllipseRing(_detailBatch, c, rx * 0.88f, rz * 0.88f, rx * 1.095f, rz * 1.095f, GroundY + wallH + 3.2f, canopy, seg);
        AddEllipseRing(_detailBatch, c, rx * 1.095f, rz * 1.095f, rx * 1.105f, rz * 1.105f, GroundY + wallH + 2.2f, canopyEdge, seg);
        for (int i = 0; i < seg; i += 4)
        {
            float a = MathF.Tau * i / seg;
            Vector3 top = new(c.X + MathF.Cos(a) * rx * 1.03f, GroundY + wallH + 3.0f, c.Z + MathF.Sin(a) * rz * 1.03f);
            Vector3 foot = new(c.X + MathF.Cos(a) * rx * 1.01f, GroundY + 9.5f, c.Z + MathF.Sin(a) * rz * 1.01f);
            AddBeam(_detailBatch, top, foot, 0.65f, new Color("#6f7f80"), 6);
        }
        // 四角灯塔。
        for (int i = 0; i < 4; i++)
        {
            float a = MathF.PI * 0.25f + i * MathF.PI * 0.5f;
            Vector3 foot = new(c.X + MathF.Cos(a) * (rx + 26f), GroundY, c.Z + MathF.Sin(a) * (rz + 26f));
            float h = 52f;
            AddBeam(_detailBatch, foot, foot + Vector3.Up * h, 0.75f, new Color("#7b8587"), 8);
            Vector3 head = foot + Vector3.Up * (h + 2.8f);
            _detailBatch.Box(head, new Vector3(9.5f, 2.6f, 4.2f), new Color("#e8e4da"), MathF.Atan2(-MathF.Sin(a), -MathF.Cos(a)));
            _detailBatch.Box(head + new Vector3(-MathF.Cos(a) * 0.3f, 0.1f, -MathF.Sin(a) * 0.3f), new Vector3(7.4f, 1.7f, 4.25f),
                new Color("#fff4d2"), MathF.Atan2(-MathF.Sin(a), -MathF.Cos(a)));
        }
        _detailBatch.Box(new Vector3(c.X, GroundY + 3.4f, c.Z + rz + 29f), new Vector3(25f, 6.8f, 1.5f), new Color("#4c636d"));
        _detailBatch.Box(new Vector3(c.X, GroundY + 4.1f, c.Z + rz + 28.1f), new Vector3(20f, 4.5f, 0.4f), new Color("#2b414c"));
    }

    private void BuildCivicTower()
    {
        // 老城钟楼/市政厅：位于梧桐里公园北缘，补充中低层街区的公共地标。
        Vector3 c = Flat(_oldParkCenter + new Vector3(-_oldParkRx * 0.56f, 0f, 0f));
        Color wall = new("#d7c9b1");
        float w = 22f, d = 17f, h = 26f;
        _facadeBatch.BoxWalls(new Vector3(c.X, GroundY + h * 0.5f, c.Z), w, h, d, 0.08f, wall, 5, GroundY);
        AddGableRoofSimple(c, w + 1.4f, d + 1.4f, GroundY + h, 7.6f, 0.08f, new Color("#805a4d"));
        float th = 19f;
        Vector3 tw = c + new Vector3(0f, 0f, -d * 0.52f);
        _facadeBatch.BoxWalls(new Vector3(tw.X, GroundY + h * 0.5f + th * 0.5f, tw.Z), 8.6f, th, 8.6f, 0.08f,
            wall.Lightened(0.05f), 5, GroundY);
        _detailBatch.Cylinder(new Vector3(tw.X, GroundY + h + th, tw.Z), 7.6f, 0f, 10.5f, 4, new Color("#6f7f7c"), Mathf.Pi * 0.25f, false);
        AddClockFace(_detailBatch, new Vector3(tw.X, GroundY + h + th - 4.2f, tw.Z - 4.45f), Vector3.Back, 2.5f,
            new Color("#b8964f"), new Color("#f1e8d6"));
        _occupied.Add(c, 1f);
    }

    /* ------------------------------------------------------------------ */
    /* 行道树、街具、门架与合批提交                                          */
    /* ------------------------------------------------------------------ */

    private void BuildFurniture()
    {
        // 主赛道两侧密植林荫大道：连续双排全精度扫描高模树，形成饱满树冠穹顶。
        float s = 10f;
        int serial = 0;
        while (s < _route.Length - 10f)
        {
            int di = DistrictIndexAt(s / _route.Length);
            float mod = Mathf.PosMod(s, 48f);
            bool lampZone = mod > 21.0f && mod < 25.0f;
            if (!lampZone)
            {
                for (int side = -1; side <= 1; side += 2)
                {
                    // 树列略靠外侧绿化带，给 11-13m 宽树冠留出离车道 1m 以上的净空。
                    float lateral = side * (HalfW + SidewalkWidth - 1.45f - 0.25f * (serial & 1));
                    Vector3 p = RoadPoint(s, lateral, 0.15f);
                    Vector3 flat = Flat(p, p.Y);
                    bool columnar = di == 1 || di == 4;
                    float h = columnar ? Rand(12.8f, 15.8f) : Rand(11.4f, 14.4f);
                    // 保持 10.4m 株距不变，把阔叶树冠扩到 11.5m 以上，让相邻树冠连续叠合。
                    float crown = columnar ? Rand(3.8f, 4.6f) : Rand(5.7f, 6.5f);
                    int before = _previewTreeCount;
                    AddTree(flat, h, crown, 86000 + serial++, columnar, serial <= 118 ? 1 : 2);
                    if (_previewTreeCount == before && side < 0)
                    {
                        // 一侧被门架/桥墩占用时，另一侧仍继续尝试。
                    }
                }
            }
            s += 10.4f;
        }

        // 网格街区人行道树：每个街角随机补 2-4 株，形成连续的林荫街道。
        for (int i = 0; i < _builtBlocks.Count; i++)
        {
            var (center, di) = _builtBlocks[i];
            int seed = 90000 + i * 17;
            int count = 5 + (int)(Hash01(seed * 3 + 1) * 4.0);
            for (int k = 0; k < count; k++)
            {
                int side = (k + (int)(Hash01(seed * 5 + 3) * 4f)) & 3;
                float along = Rand(-31f, 31f);
                Vector3 p;
                if (side == 0) p = center + new Vector3(along, 0f, -(BlockDepth * 0.5f + 4.3f));
                else if (side == 1) p = center + new Vector3(along, 0f, BlockDepth * 0.5f + 4.3f);
                else if (side == 2) p = center + new Vector3(-(BlockWidth * 0.5f + 4.3f), 0f, along * 0.72f);
                else p = center + new Vector3(BlockWidth * 0.5f + 4.3f, 0f, along * 0.72f);
                bool columnar = di == 1 || di == 4;
                AddTree(p, columnar ? Rand(9.8f, 12.6f) : Rand(9.2f, 12.8f), columnar ? Rand(3.2f, 3.9f) : Rand(4.4f, 5.3f),
                    seed * 3 + k, columnar);
            }
        }

        // 街角公交候车亭与报刊亭，给街景提供人尺度参照。
        for (int i = 0; i < _builtBlocks.Count; i += 7)
        {
            var (center, _) = _builtBlocks[i];
            float sx = Hash01(i * 29 + 3) < 0.5f ? -1f : 1f;
            Vector3 p = center + new Vector3(sx * (BlockWidth * 0.5f + 4.2f), 0f, Rand(-22f, 22f));
            if (_clearance.Distance(p) < HalfW + SidewalkWidth + 3.5f) continue;
            float yaw = sx > 0 ? MathF.PI * 0.5f : -MathF.PI * 0.5f;
            _detailBatch.Box(Flat(p, GroundY + 2.55f), new Vector3(4.6f, 0.18f, 1.7f), new Color("#5f787f"), yaw);
            for (int k = -1; k <= 1; k += 2)
                _detailBatch.Box(Flat(p + new Vector3(k * 2.1f, 0f, 0f), GroundY + 1.3f), new Vector3(0.13f, 2.6f, 1.5f),
                    new Color("#536168"), yaw);
            _detailBatch.Box(Flat(p + new Vector3(0f, 0f, 0f), GroundY + 0.55f), new Vector3(3.1f, 0.12f, 0.55f), new Color("#a07958"), yaw);
        }

        BuildBoulevardFurniture();
    }

    private float AlongYawFacingInward(float s, int side, out Vector3 inward)
    {
        Vector3 tangent = RoadTangent(s);
        inward = -RoadRight(s) * side;
        float yaw = MathF.Atan2(-tangent.Z, tangent.X);
        if (RotY(Vector3.Back, yaw).Dot(inward) < 0f) yaw += MathF.PI;
        return yaw;
    }

    private void BuildBoulevardFurniture()
    {
        Vector3 SidePos(float s, int side, float fromCenter, float up = 0.166f)
            => RoadPoint(s, side * (HalfW + fromCenter), up);
        float length = _route.Length;

        // 高模铸铁路灯：两侧每 43m 一盏，灯臂朝向车道。
        for (float s = 22f; s < length - 14f; s += 43f)
        {
            for (int side = -1; side <= 1; side += 2)
            {
                Vector3 inward = -RoadRight(s) * side;
                float yaw = MathF.Atan2(inward.X, inward.Z);
                CityFurnitureKit.PlaceLamp(this, SidePos(s, side, 4.45f), yaw);
            }
        }

        // 长椅与垃圾桶成组出现，沿人行道中段每 145m 一组。
        for (float s = 48f; s < length - 16f; s += 145f)
        {
            for (int side = -1; side <= 1; side += 2)
            {
                float yaw = AlongYawFacingInward(s, side, out _);
                CityFurnitureKit.PlaceBench(this, SidePos(s, side, 3.25f), yaw);
                CityFurnitureKit.PlaceTrashCan(this, SidePos(s + 4.2f, side, 3.15f), yaw);
            }
        }

        // 木花箱与陶盆观叶植物交替布置，填满树池与街墙之间的近景细节。
        for (float s = 26f; s < length - 14f; s += 58f)
        {
            for (int side = -1; side <= 1; side += 2)
            {
                float yaw = AlongYawFacingInward(s, side, out _);
                CityFurnitureKit.PlacePlanter(this, SidePos(s, side, 4.1f), yaw);
            }
        }
        for (float s = 57f; s < length - 14f; s += 116f)
        {
            for (int side = -1; side <= 1; side += 2)
            {
                float yaw = Hash01((int)(s * 7f) + side * 13) * Mathf.Tau;
                CityFurnitureKit.PlacePottedPlant(this, SidePos(s, side, 2.45f), yaw);
            }
        }

        // 消防栓、公共电话与配电箱按真实街道服务半径稀疏分布。
        for (float s = 38f; s < length - 14f; s += 176f)
        {
            for (int side = -1; side <= 1; side += 2)
            {
                Vector3 inward = -RoadRight(s) * side;
                float yaw = MathF.Atan2(inward.X, inward.Z);
                CityFurnitureKit.PlaceHydrant(this, SidePos(s, side, 1.35f), yaw);
            }
        }
        for (float s = 84f; s < length - 18f; s += 338f)
        {
            int side = ((int)(s / 338f) & 1) == 0 ? -1 : 1;
            Vector3 inward = -RoadRight(s) * side;
            float yaw = MathF.Atan2(inward.X, inward.Z);
            CityFurnitureKit.PlacePayphone(this, SidePos(s, side, 2.65f), yaw);
        }
        for (float s = 31f; s < length - 14f; s += 211f)
        {
            for (int side = -1; side <= 1; side += 2)
            {
                Vector3 inward = -RoadRight(s) * side;
                float yaw = MathF.Atan2(inward.X, inward.Z);
                CityFurnitureKit.PlaceUtilityBox(this, SidePos(s, side, 4.35f), yaw);
            }
        }
        GD.Print($"[CityVisionPreview] boulevard furniture lamps={CityFurnitureKit.LampCount} " +
                 $"full3D={CityFurnitureKit.FurnishedCount}");
    }

    private void BuildGates()
    {
        // 各片区入口门架：不设中央立柱，保证车辆净空；顶部以片区名称识别。
        for (int i = 1; i < Districts.Length; i++)
        {
            VisionDistrict d = Districts[i];
            float s = d.From * _route.Length;
            AddDistrictGate(s, d.Index, d.Name, d.En, d.Accent);
        }
        AddStartFinishGantry();
        CommitCityTrees();

        _facadeBatch.Commit(this);
        _roofBatch.Commit(this);
        _detailBatch.Commit(this, "VisionCityDetails", MeshBatch.VertexColorMaterial(0.72f, 0.08f, true), true, true);
        _treeBatch.Commit(this, "VisionCityTrees", MeshBatch.VertexColorMaterial(0.94f, 0f, true), true, true);
        _greenBatch.Commit(this, "VisionCityGreensAndPlazas", MeshBatch.VertexColorMaterial(0.90f, 0f, true), false, true);
        _streetBatch.Commit(this, "VisionCityStreetNetwork", MeshBatch.VertexColorMaterial(0.87f, 0.02f, true), false, true);
        RunRoadClearanceAudit();
        AuditGroundCorridorClearance();
        GD.Print($"[CityVisionPreview] city built buildings={_previewBuildingCount} blocks={_previewStreetBlockCount} " +
                 $"trees={_previewTreeCount} towers={_previewTowerCount}");
    }

    /// <summary>
    /// 赛道净空硬审计：逐一检查高模街具、街区门架/起终点柱脚和全部树冠。
    /// 使用路线折线的精确 XZ 距离与扫描树真实包络，任何实体越过路缘进入 12.5m 半宽行车道都会报 FAIL。
    /// </summary>
    internal void RunRoadClearanceAudit()
    {
        if (_roadClearanceAudited) return;
        _roadClearanceAudited = true;
        _exactClearance ??= new RoutePolylineClearance(_route);
        float laneHalf = _route.HalfWidth;
        float furnitureThreshold = laneHalf + 0.45f;
        float gateThreshold = laneHalf + 0.45f;
        float canopyThreshold = laneHalf + 0.50f;
        const int maxWarningsPerKind = 12;
        Transform3D previewTransform = Transform;

        float minFurnitureDist = float.MaxValue;
        string worstFurniture = "none";
        int furnitureViolations = 0;
        int furnitureChecked = 0;
        int furnitureWarnings = 0;
        void AuditFurniture(Node parent, Transform3D parentToWorld)
        {
            foreach (Node child in parent.GetChildren())
            {
                Transform3D childToWorld = parentToWorld;
                if (child is Node3D node)
                {
                    childToWorld = parentToWorld * node.Transform;
                    if (node.Name.ToString().StartsWith("Furniture_", StringComparison.Ordinal))
                    {
                        furnitureChecked++;
                        Aabb box = RuntimeAssets.ComputeAabb(node);
                        float nearest = float.MaxValue;
                        for (int c = 0; c < 8; c++)
                        {
                            Vector3 local = box.Position + new Vector3(
                                (c & 1) == 0 ? 0f : box.Size.X,
                                (c & 2) == 0 ? 0f : box.Size.Y,
                                (c & 4) == 0 ? 0f : box.Size.Z);
                            Vector3 world = childToWorld * local;
                            float d = _exactClearance.Distance(new Vector3(world.X, GroundY, world.Z));
                            if (d < nearest) nearest = d;
                        }
                        if (nearest < minFurnitureDist)
                        {
                            minFurnitureDist = nearest;
                            worstFurniture = node.Name;
                        }
                        if (nearest < furnitureThreshold)
                        {
                            furnitureViolations++;
                            if (furnitureWarnings++ < maxWarningsPerKind)
                                GD.PushWarning($"[ROAD_CLEARANCE] furniture intrudes lane: {node.Name} nearestCenterDist={nearest:0.00}m laneHalf={laneHalf:0.00}m");
                        }
                    }
                }
                AuditFurniture(child, childToWorld);
            }
        }
        AuditFurniture(this, previewTransform);

        float minGateDist = float.MaxValue;
        string worstGate = "none";
        int gateViolations = 0;
        int gateWarnings = 0;
        foreach (var solid in _gateSolids)
        {
            float halfX = solid.Size.X * 0.5f, halfZ = solid.Size.Z * 0.5f;
            float cs = MathF.Cos(solid.Yaw), sn = MathF.Sin(solid.Yaw);
            float nearest = float.MaxValue;
            for (int ix = -1; ix <= 1; ix += 2)
            for (int iz = -1; iz <= 1; iz += 2)
            {
                float lx = ix * halfX, lz = iz * halfZ;
                Vector3 corner = new(
                    solid.Center.X + lx * cs + lz * sn,
                    GroundY,
                    solid.Center.Z - lx * sn + lz * cs);
                float d = _exactClearance.Distance(corner);
                if (d < nearest) nearest = d;
            }
            if (nearest < minGateDist)
            {
                minGateDist = nearest;
                worstGate = solid.Label;
            }
            if (nearest < gateThreshold)
            {
                gateViolations++;
                if (gateWarnings++ < maxWarningsPerKind)
                    GD.PushWarning($"[ROAD_CLEARANCE] gate solid intrudes lane: {solid.Label} nearestCenterDist={nearest:0.00}m laneHalf={laneHalf:0.00}m");
            }
        }

        float minCanopyEdge = float.MaxValue;
        int treeViolations = 0;
        int treesChecked = 0;
        int treeWarnings = 0;
        string worstTree = "none";
        void AuditTrees(List<CityTreeKit.TreeSpec> specs)
        {
            foreach (CityTreeKit.TreeSpec spec in specs)
            {
                treesChecked++;
                float canopyHalf = CityTreeKit.CanopyRadius(spec.Species, spec.Variant, spec.Height, spec.Spread);
                Vector3 baseWorld = previewTransform * new Vector3(spec.BasePosition.X, GroundY, spec.BasePosition.Z);
                float centerDist = _exactClearance.Distance(baseWorld);
                float edgeDist = centerDist - canopyHalf;
                if (edgeDist < minCanopyEdge)
                {
                    minCanopyEdge = edgeDist;
                    worstTree = $"{spec.Species}@({baseWorld.X:0},{baseWorld.Z:0}) r={canopyHalf:0.00}";
                }
                if (edgeDist < canopyThreshold)
                {
                    treeViolations++;
                    if (treeWarnings++ < maxWarningsPerKind)
                        GD.PushWarning($"[ROAD_CLEARANCE] tree canopy intrudes lane: {spec.Species} base=({baseWorld.X:0.0},{baseWorld.Z:0.0}) radius={canopyHalf:0.00} edge={edgeDist:0.00}m");
                }
            }
        }
        AuditTrees(_heroTreeSpecs);
        AuditTrees(_streetTreeSpecs);
        AuditTrees(_farTreeSpecs);

        int violations = furnitureViolations + gateViolations + treeViolations;
        _furnitureViolations = furnitureViolations;
        _gateViolations = gateViolations;
        _treeViolations = treeViolations;
        string status = violations == 0 ? "PASS" : "FAIL";
        string gateEdgeText = _gateSolids.Count > 0 ? $"{minGateDist - laneHalf:0.00}m" : "n/a";
        string treeEdgeText = treesChecked > 0 ? $"{minCanopyEdge - laneHalf:0.00}m" : "n/a";
        GD.Print($"[ROAD_CLEARANCE_AUDIT] {status} laneHalf={laneHalf:0.0}m " +
                 $"furniture={furnitureChecked} minEdge={minFurnitureDist - laneHalf:0.00}m worst={worstFurniture} " +
                 $"gates={_gateSolids.Count} minGateEdge={gateEdgeText} worstGate={worstGate} " +
                 $"trees={treesChecked} minCanopyEdge={treeEdgeText} worstTree={worstTree} " +
                 $"thresholds=furniture/gate>=0.45m,canopy>=0.50m violations={violations}");
    }

    /// <summary>
    /// 地坪/支路走廊审计：逐顶点检查背景街网与绿地广场合批网格，
    /// 任何支路、路面、人行道、标线或铺装顶点进入主赛道走廊都会直接报 FAIL。
    /// </summary>
    internal void AuditGroundCorridorClearance()
    {
        _exactClearance ??= new RoutePolylineClearance(_route);
        float threshold = HalfW + SidewalkWidth + 0.25f;
        string[] layers = { "VisionCityStreetNetwork", "VisionCityGreensAndPlazas" };
        int checkedVerts = 0, violations = 0, layersFound = 0;
        int warnings = 0;
        float minDist = float.MaxValue;
        string worst = "none";
        foreach (string layer in layers)
        {
            var mi = FindChild(layer, true, false) as MeshInstance3D;
            if (mi?.Mesh is not ArrayMesh mesh) continue;
            layersFound++;
            for (int surface = 0; surface < mesh.GetSurfaceCount(); surface++)
            {
                Godot.Collections.Array arrays = mesh.SurfaceGetArrays(surface);
                if (arrays.Count <= (int)Mesh.ArrayType.Vertex) continue;
                Vector3[] verts = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
                for (int i = 0; i < verts.Length; i++)
                {
                    Vector3 v = verts[i];
                    checkedVerts++;
                    float d = _exactClearance.Distance(v);
                    if (d < minDist)
                    {
                        minDist = d;
                        worst = layer;
                    }
                    if (d < threshold)
                    {
                        violations++;
                        if (warnings++ < 12)
                            GD.Print($"[ROAD_CLEARANCE_GROUND_DETAIL] {layer} v=({v.X:0.0},{v.Y:0.00},{v.Z:0.0}) dist={d:0.00}m");
                    }
                }
            }
        }
        string status = violations == 0 && layersFound == layers.Length ? "PASS" : "FAIL";
        _groundViolations = violations;
        GD.Print($"[ROAD_CLEARANCE_AUDIT_GROUND] {status} layers={layersFound}/{layers.Length} vertices={checkedVerts} " +
                 $"minCenterDist={minDist:0.00}m worst={worst} threshold>={threshold:0.00}m violations={violations}");
    }

    /// <summary>
    /// 正式 RaceWorld 的检查点门架在 City 构建完成后才生成，单独审计其完整视觉 AABB，
    /// 防止斜撑、翼柱或看台边缘越过路缘侵入行车道。
    /// </summary>
    internal void AuditCheckpointGates(IReadOnlyList<CheckpointGate> gates)
    {
        _exactClearance ??= new RoutePolylineClearance(_route);
        float laneHalf = _route.HalfWidth;
        float threshold = laneHalf + 0.45f;
        float minDist = float.MaxValue;
        string worstGate = "none";
        int violations = 0;
        int warnings = 0;
        foreach (CheckpointGate gate in gates)
        {
            Aabb box = RuntimeAssets.ComputeAabb(gate);
            Transform3D toRoute = Transform * gate.Transform;
            float nearest = float.MaxValue;
            for (int c = 0; c < 8; c++)
            {
                Vector3 local = box.Position + new Vector3(
                    (c & 1) == 0 ? 0f : box.Size.X,
                    (c & 2) == 0 ? 0f : box.Size.Y,
                    (c & 4) == 0 ? 0f : box.Size.Z);
                Vector3 p = toRoute * local;
                float d = _exactClearance.Distance(new Vector3(p.X, GroundY, p.Z));
                if (d < nearest) nearest = d;
            }
            if (nearest < minDist)
            {
                minDist = nearest;
                worstGate = gate.Name;
            }
            if (nearest < threshold)
            {
                violations++;
                if (warnings++ < 12)
                    GD.PushWarning($"[ROAD_CLEARANCE] checkpoint gate intrudes lane: {gate.Name} nearestCenterDist={nearest:0.00}m laneHalf={laneHalf:0.00}m");
            }
        }
        string status = violations == 0 ? "PASS" : "FAIL";
        _checkpointGateViolations = violations;
        string edgeText = gates.Count > 0 ? $"{minDist - laneHalf:0.00}m" : "n/a";
        GD.Print($"[ROAD_CLEARANCE_AUDIT_GATES] {status} checkpointGates={gates.Count} " +
                 $"minEdge={edgeText} worst={worstGate} threshold>=0.45m violations={violations}");
    }

    private void AddDistrictGate(float s, string index, string name, string en, Color accent)
    {
        Vector3 tangent = RoadTangent(s);
        Vector3 right = RoadRight(s);
        int idx = Mathf.Clamp(Mathf.RoundToInt(s / _route.Ds), 0, _route.Samples.Length - 1);
        float roadY = _route.Samples[idx].Pos.Y + 0.12f;
        // 门架柱脚整体外移到人行道内缘，底座内侧面离车道至少 1.2m。
        float half = _route.HalfWidth + 2.20f;
        float height = 10.2f;
        float yaw = MathF.Atan2(tangent.X, tangent.Z);
        Color pillar = new("#35454d");
        Vector3 center = new(_route.Samples[idx].Pos.X, roadY, _route.Samples[idx].Pos.Z);
        for (int side = -1; side <= 1; side += 2)
        {
            Vector3 foot = center + right * side * half;
            Vector3 pillarCenter = foot + Vector3.Up * (height * 0.5f + 0.25f);
            Vector3 plinthCenter = foot + Vector3.Up * 0.65f;
            _detailBatch.Box(pillarCenter, new Vector3(1.05f, height + 0.5f, 1.05f), pillar, yaw);
            _detailBatch.Box(plinthCenter, new Vector3(1.85f, 1.3f, 1.85f), new Color("#d7d0c3"), yaw);
            _detailBatch.Box(foot + Vector3.Up * (height - 0.7f), new Vector3(0.22f, height - 2.4f, 1.08f), accent, yaw);
            _gateSolids.Add((pillarCenter, new Vector3(1.05f, height + 0.5f, 1.05f), yaw, $"DistrictGate_{index}_{side}_pillar"));
            _gateSolids.Add((plinthCenter, new Vector3(1.85f, 1.3f, 1.85f), yaw, $"DistrictGate_{index}_{side}_plinth"));
        }
        Vector3 beamCenter = center + Vector3.Up * (height + 0.1f);
        // yaw 使局部 Z 对齐赛道切线、局部 X 对齐道路横向，横梁长度必须放在 X 轴。
        _detailBatch.Box(beamCenter, new Vector3(half * 2f + 1.5f, 0.95f, 1.25f), pillar, yaw);
        _detailBatch.Box(beamCenter + Vector3.Up * 0.54f, new Vector3(half * 2f + 1.6f, 0.14f, 1.32f), accent, yaw);
        _detailBatch.Box(beamCenter + Vector3.Down * 0.5f, new Vector3(half * 2f + 0.4f, 0.12f, 0.99f), new Color("#f1eadc"), yaw);

        string text = $"{index}  {name}   {en}";
        AddGateLabel(beamCenter - tangent * 0.78f + Vector3.Up * 0.16f, text, tangent, 74, accent.Lightened(0.36f));
        // 两侧旗帜。
        for (int side = -1; side <= 1; side += 2)
        {
            Vector3 foot = center + right * side * (half + 0.15f);
            AddBeam(_detailBatch, foot + Vector3.Up * 4.6f, foot + Vector3.Up * 10.5f, 0.08f, new Color("#c9c7be"), 5);
            _detailBatch.Box(foot + Vector3.Up * 9.7f + right * side * 0.85f, new Vector3(0.10f, 1.1f, 1.6f), accent, yaw);
        }
    }

    private void AddStartFinishGantry()
    {
        int idx = 0;
        RouteSample smp = _route.Samples[idx];
        Vector3 tangent = smp.Tan, right = smp.Right;
        Vector3 center = new(smp.Pos.X, smp.Pos.Y + 0.12f, smp.Pos.Z);
        float half = _route.HalfWidth + 2.05f;
        float yaw = MathF.Atan2(tangent.X, tangent.Z);
        Color white = new("#f4f1e8"), dark = new("#303b42");
        for (int side = -1; side <= 1; side += 2)
        {
            Vector3 foot = center + right * side * half;
            Vector3 pillarCenter = foot + Vector3.Up * 4.65f;
            _detailBatch.Box(pillarCenter, new Vector3(1.15f, 9.3f, 1.15f), white, yaw);
            _detailBatch.Box(foot + Vector3.Up * 4.65f + tangent * 0.58f, new Vector3(0.52f, 8.5f, 0.1f), dark, yaw);
            _gateSolids.Add((pillarCenter, new Vector3(1.15f, 9.3f, 1.15f), yaw, $"StartFinish_{side}_pillar"));
        }
        Vector3 beam = center + Vector3.Up * 9.15f;
        _detailBatch.Box(beam, new Vector3(half * 2f + 1.6f, 1.3f, 1.3f), dark, yaw);
        // 方格起终点横幅。
        const int checks = 16;
        float span = half * 2f;
        for (int row = 0; row < 2; row++)
        for (int col = 0; col < checks; col++)
        {
            float x = -span * 0.5f + span * (col + 0.5f) / checks;
            Vector3 p = beam + RotY(new Vector3(x, -0.15f + row * 0.32f, 0f), yaw);
            _detailBatch.Box(p, new Vector3(span / checks + 0.02f, 0.30f, 1.36f), ((row + col) & 1) == 0 ? white : dark, yaw);
        }
        AddGateLabel(beam - tangent * 0.78f, "CLOUD BAY  ·  START / FINISH", tangent, 58, new Color("#fff5df"));
    }

    private void AddGateLabel(Vector3 pos, string text, Vector3 tangent, int fontSize, Color color)
    {
        // Label3D 默认朝向 +Z；将 +Z 对准来车方向（-tangent）。
        float yaw = MathF.Atan2(-tangent.X, -tangent.Z);
        var label = new Label3D
        {
            Text = text,
            Position = pos + Vector3.Up * 0.95f,
            Rotation = new Vector3(0f, yaw, 0f),
            Font = _fontDisplay,
            FontSize = fontSize,
            PixelSize = 0.011f,
            Modulate = color,
            OutlineSize = 8,
            OutlineModulate = new Color(0.07f, 0.11f, 0.13f, 0.90f),
            NoDepthTest = false,
            Shaded = false,
            DoubleSided = true,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        AddChild(label);
    }
}
