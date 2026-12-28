using Godot;
using System;
using System.Collections.Generic;

namespace ApexOverflowNative;

/// <summary>Match the race corridor to the surveyed footway on each side of the road.</summary>
internal sealed class GenevaPavement
{
    private const float MaxOffset = 14f;
    private const float Width = 0.92f;
    private const float KerbWidth = 0.18f;
    private readonly TrackRoute _route;
    private readonly float _clearance;
    private readonly Dictionary<Vector2I, List<Section>> _grid = new();
    private readonly Section[][] _sides;

    private sealed class Section
    {
        public Vector2 Center, Outward;
        public float Offset = MaxOffset;
        public bool Open, Crossing;
        public Vector2 Edge => Center + Outward * Offset;
    }

    private static Vector2I Cell(Vector2 point) => (Vector2I)(point / 16f).Floor();

    public GenevaPavement(TrackRoute route)
    {
        _route = route;
        _clearance = route.HalfWidth + GenevaCircuit.Shoulder + 0.04f;
        _sides = new[] { new Section[route.Samples.Length], new Section[route.Samples.Length] };
        for (int side = 0; side < 2; side++)
        {
            for (int i = 0; i < route.Samples.Length; i++)
            {
                var sample = route.Samples[i];
                var section = new Section
                {
                    Center = new(sample.Pos.X, sample.Pos.Z),
                    Outward = new Vector2(sample.Right.X, sample.Right.Z) * (2 * side - 1),
                };
                _sides[side][i] = section;
                var cell = Cell(section.Center + section.Outward * 8f);
                if (!_grid.TryGetValue(cell, out var list)) _grid[cell] = list = new();
                list.Add(section);
            }
        }
    }

    public void AddKerb(ReadOnlySpan<Vector2> line)
    {
        // GRWY lines are oriented with the carriageway on (-dz, dx). Cast a ray
        // out of the road, ignoring inward-facing edges and near-perpendicular spurs.
        for (int i = 1; i < line.Length; i++)
        {
            Vector2 a = line[i - 1], b = line[i], delta = b - a;
            float threshold = delta.Length() * 0.42f;
            var lo = Cell(a.Min(b) - Vector2.One * 7f);
            var hi = Cell(a.Max(b) + Vector2.One * 7f);
            for (int x = lo.X; x <= hi.X; x++)
            for (int z = lo.Y; z <= hi.Y; z++)
            {
                if (!_grid.TryGetValue(new(x, z), out var list)) continue;
                foreach (var section in list)
                {
                    float cross = section.Outward.Cross(delta);
                    if (cross <= threshold) continue;
                    Vector2 ray = a - section.Center;
                    float t = ray.Cross(section.Outward) / cross;
                    if (t < 0f || t > 1f) continue;
                    float distance = ray.Cross(delta) / cross;
                    if (distance >= 1f && distance < section.Offset) section.Offset = distance;
                }
            }
        }
    }

    public void FindJunctions(ReadOnlySpan<byte> carriageway, int width, int height, Vector2 origin)
    {
        // The final GRWY column is a one-bit carriageway mask at metre resolution.
        // An unbroken road past the outer edge, with no kerb hit, leaves a side street open.
        foreach (var side in _sides)
        foreach (var section in side)
        {
            if (section.Offset < MaxOffset) continue;
            section.Open = true;
            for (float d = _clearance + 0.5f; d < MaxOffset; d += 1f)
            {
                Vector2I p = (Vector2I)(section.Center + section.Outward * d - origin).Floor();
                if ((uint)p.X >= width || (uint)p.Y >= height) { section.Open = false; break; }
                int bit = p.Y * width + p.X;
                if ((carriageway[bit >> 3] & (1 << (bit & 7))) == 0) { section.Open = false; break; }
            }
            section.Offset = _clearance;
        }
    }

    public void AddCrossing(ReadOnlySpan<Vector2> paint)
    {
        // Swiss crossing stripes are yellow bars about 50 cm wide. Other yellow
        // markings include stop boxes, bus lettering and cycling symbols.
        if (paint.Length != 4) return;
        Vector2 axis = paint[1] - paint[0], across = paint[3] - paint[0];
        if (axis.LengthSquared() < across.LengthSquared()) (axis, across) = (across, axis);
        if (across.Length() is < 0.35f or > 0.65f || axis.Length() is < 1.9f or > 7f) return;
        var center = (paint[0] + paint[1] + paint[2] + paint[3]) * 0.25f;
        Vector2I lo = Cell(center - Vector2.One * 12f), hi = Cell(center + Vector2.One * 12f);
        for (int x = lo.X; x <= hi.X; x++)
        for (int z = lo.Y; z <= hi.Y; z++)
        {
            if (!_grid.TryGetValue(new(x, z), out var list)) continue;
            foreach (var section in list)
            {
                // A narrow surveyed street may have been widened for racing.
                // Match the stripes against the original edge before applying clearance.
                Vector2 gap = center - section.Edge;
                if (Mathf.Abs(gap.Dot(section.Outward)) <= 2.75f &&
                    Mathf.Abs(gap.Cross(section.Outward)) <= axis.Length() * 0.5f + 0.35f)
                    section.Crossing = true;
            }
        }
    }

    public void Commit(RaceWorld world)
    {
        world.PavementMaterial = new ShaderMaterial { Shader = new Shader { Code = StoneShader } };
        int chunk = Mathf.RoundToInt(210f / _route.Ds);
        int slabs = 0, crossings = 0;
        foreach (var side in _sides)
        foreach (var section in side)
            section.Offset = section.Offset == MaxOffset ? _clearance : Mathf.Max(section.Offset, _clearance);

        for (int start = 0; start < _route.Samples.Length; start += chunk)
        {
            var batch = new MeshBatch();
            int before = slabs;
            foreach (var side in _sides)
            {
                int end = Math.Min(start + chunk, side.Length);
                for (int i = start; i < end; i++)
                {
                    int j = (i + 1) % side.Length;
                    Section a = side[i], b = side[j];
                    if (!Connected(a, b)) continue;
                    bool first = !Connected(side[(i + side.Length - 1) % side.Length], a);
                    bool last = !Connected(b, side[(j + 1) % side.Length]);
                    AddPavement(batch, a, b, first, last, _route.Samples[i].S, _route.Samples[i].Pos.Y);
                    if (a.Crossing && b.Crossing) crossings++;
                    slabs++;
                }
            }
            if (slabs == before) continue;
            var mesh = batch.Commit(world, $"GenevaWalk_{start}", world.PavementMaterial, false);
            mesh.VisibilityRangeEnd = SceneLayerPolicy.ActorVisibility(620f);
            mesh.VisibilityRangeEndMargin = SceneLayerPolicy.ActorFade(mesh.VisibilityRangeEnd);
        }
        GD.Print($"[GenevaPavement] sections={slabs} crossingSections={crossings}");
    }

    private static bool Connected(Section a, Section b) =>
        !a.Open && !b.Open && Mathf.Abs(a.Offset - b.Offset) < 2.1f;

    private void AddPavement(MeshBatch batch, Section a, Section b, bool first, bool last, float s, float y)
    {
        Vector3 Point(Section section, bool end)
        {
            float top = section.Crossing || end ? 0.05f : 0.16f;
            return new(section.Edge.X, y + top, section.Edge.Y);
        }
        Vector3 p = Point(a, first), q = Point(b, last);
        Vector3 right = new(a.Outward.X, 0, a.Outward.Y), next = new(b.Outward.X, 0, b.Outward.Y);
        Vector3 bevel = Vector3.Down * 0.024f, bottom = Vector3.Down * 0.45f;
        Vector3 pOuter = p + right * Width, qOuter = q + next * Width;
        var granite = new Color(0.43f, 0.42f, 0.40f);
        var slab = new Color(0.345f, 0.329f, 0.30f, a.Crossing && b.Crossing ? 0.5f : 1f);
        float u = s % 12f, v = u + _route.Ds;
        void Strip(Vector3 p0, Vector3 q0, Vector3 q1, Vector3 p1, float x0, float x1, Color color, Vector3 normal)
        {
            batch.QuadUV(p0, q0, q1, p1, new(u, x0), new(v, x0), new(v, x1), new(u, x1), color, normal);
        }
        Strip(p + bottom, q + bottom, q + bevel, p + bevel, -0.45f, -0.024f, granite, -right);
        Strip(p + bevel, q + bevel, q + next * 0.025f, p + right * 0.025f, -0.024f, 0.025f, granite, Vector3.Up);
        Strip(p + right * 0.025f, q + next * 0.025f, q + next * KerbWidth, p + right * KerbWidth, 0.025f, KerbWidth, granite, Vector3.Up);
        Strip(p + right * KerbWidth, q + next * KerbWidth, qOuter, pOuter, KerbWidth, Width, slab, Vector3.Up);
        Strip(pOuter, qOuter, qOuter + bottom, pOuter + bottom, 0f, -0.45f, slab, right);
        if (first) batch.Quad(p, pOuter, pOuter + bottom, p + bottom, granite, p - q);
        if (last) batch.Quad(q, qOuter, qOuter + bottom, q + bottom, granite, q - p);
    }

    private const string StoneShader = """
        shader_type spatial;
        render_mode cull_disabled, diffuse_burley, specular_schlick_ggx;
        uniform float rain = 0.0;
        float grain(vec2 p) {
            vec3 h = fract(vec3(p.xyx) * vec3(0.1031, 0.1030, 0.0973));
            h += dot(h, h.yzx + 33.33);
            return fract((h.x + h.y) * h.z);
        }
        void fragment() {
            // MeshBatch orients normals by cross product, opposite Godot's clockwise winding.
            if (!FRONT_FACING) NORMAL = -NORMAL;
            // UVs are metres along the route and across the stone, including the bevel.
            vec2 pixel = max(fwidth(UV), vec2(0.0002));
            float stone = step(0.18, UV.y);
            float row = floor((UV.y - 0.18) / 0.37);
            vec2 pitch = vec2(mix(1.2, 0.6, stone), 0.37);
            vec2 tile = (UV - vec2(0.3 * stone * row, 0.18)) / pitch;
            vec2 edge = (0.5 - abs(fract(tile) - 0.5)) * pitch;
            vec2 seam = (1.0 - smoothstep(vec2(0.002), 0.006 + pixel, edge)) * min(vec2(1.0), 0.012 / pixel);
            float joint = max(seam.x, seam.y * stone);
            float detail = 1.0 - smoothstep(0.006, 0.04, max(pixel.x, pixel.y));
            float fleck = (grain(floor(UV * 180.0)) - 0.5) * detail;
            float tone = 0.93 + 0.14 * grain(vec2(floor(tile.x), mix(-1.0, row, stone))) + 0.24 * fleck;
            vec3 base = COLOR.rgb * tone * (1.0 - joint * 0.62);
            if (COLOR.a < 0.75 && UV.y > 0.18 && UV.y < 0.55) {
                float studs = 1.0 - smoothstep(0.14, 0.25, length(fract(UV / 0.06) - 0.5));
                base *= vec3(1.36, 1.38, 1.39) * (1.0 + 0.45 * studs * detail);
            }
            float wet = clamp(rain * 2.8, 0.0, 1.0);
            ALBEDO = base * (1.0 - 0.29 * wet);
            ROUGHNESS = mix(0.84, 0.38, wet) + fleck * 0.10;
            SPECULAR = 0.25 + 0.14 * wet;
        }
        """;
}
