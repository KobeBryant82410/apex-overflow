using Godot;
using System;
using System.Collections.Generic;

namespace ApexOverflowNative;

// Project transverse side streets onto the closed racing line. All paint shares
// the race material, so live weather changes also affect crossings and arrows.
internal sealed class ZurichMarkings
{
    private readonly TrackRoute _route;
    private readonly Dictionary<Vector2I, List<int>> _grid = new();
    private readonly Dictionary<int, float> _candidates = new();
    private readonly MeshBatch _paint = new();
    private static readonly Color White = new("#f4f2df"), Yellow = new("#ffbf06");
    private static Vector2I Cell(Vector3 p) => new(Mathf.FloorToInt(p.X / 24), Mathf.FloorToInt(p.Z / 24));

    public ZurichMarkings(TrackRoute route)
    {
        _route = route;
        for (int i = 0; i < route.Samples.Length; i++)
        {
            var key = Cell(route.Samples[i].Pos);
            if (!_grid.TryGetValue(key, out var list)) _grid[key] = list = new();
            list.Add(i);
        }
    }

    public void AddStreet(Vector3 a, Vector3 b, float width)
    {
        if (width < 5) return;
        Vector3 direction = (b - a).Normalized();
        // A street meeting either outer pavement qualifies, including T junctions.
        int steps = Mathf.CeilToInt(a.DistanceTo(b) / 5f);
        for (int k = 0; k <= steps; k++)
        {
            var p = a.Lerp(b, (float)k / steps);
            var cell = Cell(p);
            for (int x = -1; x <= 1; x++)
            for (int z = -1; z <= 1; z++)
            {
                if (!_grid.TryGetValue(cell + new Vector2I(x,z), out var list)) continue;
                foreach (int i in list)
                {
                    var sample = _route.Samples[i];
                    float cross = Mathf.Abs(direction.Dot(sample.Right));
                    if (cross < .72f || sample.S < 95 || sample.S > _route.Length - 55) continue;
                    Vector3 delta = p - sample.Pos;
                    float lateral = Mathf.Abs(delta.Dot(sample.Right));
                    float along = Mathf.Abs(delta.Dot(sample.Tan));
                    if (lateral < 5 || lateral > 11 || along > 1.2f) continue;
                    float score = width * cross - along;
                    if (score > _candidates.GetValueOrDefault(i)) _candidates[i] = score;
                }
            }
        }
    }

    private Vector3 Point(float s, float x)
    {
        float f = _route.WrapS(s) / _route.Ds;
        var samples = _route.Samples;
        int i = Mathf.FloorToInt(f);
        Vector3 right = samples[i % samples.Length].Right.Lerp(samples[(i + 1) % samples.Length].Right, f - i);
        return _route.SamplePosition(s) + Vector3.Up * SwissRoadSurface.LineHeight + right * x;
    }

    private void Band(float s, float end, float x, float width, Color color)
    {
        float l = x - width / 2, r = x + width / 2;
        for (; s < end; s += 2)
        {
            float t = Mathf.Min(s + 2, end);
            _paint.Quad(Point(s,l), Point(t,l), Point(t,r), Point(s,r), color, Vector3.Up);
        }
    }

    private void Arrow(float s, float x, int turn)
    {
        if (turn == 0)
        {
            Band(s-5, s-1.9f, x, .24f, White);
            _paint.Tri(Point(s,x), Point(s-1.9f,x-.65f), Point(s-1.9f,x+.65f), White, Vector3.Up);
            return;
        }
        float stem = x - turn * .65f;
        Band(s-5, s-1.5f, stem, .27f, White);
        Band(s-1.5f, s-1.05f, stem + turn * .43f, 1.13f, White);
        _paint.Tri(Point(s-1.28f,x+turn*1.25f), Point(s,x+turn*.34f), Point(s-2.55f,x+turn*.34f), White, Vector3.Up);
    }

    internal MeshBatch Build(Func<Vector3, bool>? surveyed = null)
    {
        var sites = new List<int>();
        var ranked = new List<int>(_candidates.Keys);
        ranked.Sort((a,b) => _candidates[a] == _candidates[b] ? a.CompareTo(b) : _candidates[b].CompareTo(_candidates[a]));
        foreach (int i in ranked)
            if (!sites.Exists(j => Math.Abs(i-j) * _route.Ds < 76)) sites.Add(i);
        sites.Sort();
        int crossings = 0, turns = 0;
        var samples = _route.Samples;
        var gap = new bool[samples.Length];
        foreach (int i in sites)
        {
            float s = samples[i].S;
            for (int j = i-7; j <= i+3; j++) gap[j] = true;
            float bend = _route.SampleTangent(s+18).Dot(samples[i-10].Right);
            int turn = Mathf.Abs(bend) > .35f ? Math.Sign(bend) : 0;
            if (turn != 0) turns++;
            Arrow(s-23, -2.45f, turn);
            Arrow(s-23, 2.45f, turn);
            if (_candidates[i] >= 6.5f || turn == 0)
            {
                crossings++;
                for (int stripe = -5; stripe <= 5; stripe++) Band(s-10, s-6, stripe*.9f, .48f, Yellow);
                Band(s-12.5f, s-12.05f, 0, 10, White);
            }
            else
            {
                for (int tooth = -5; tooth <= 5; tooth++)
                {
                    float x = tooth * .9f;
                    _paint.Tri(Point(s-8,x-.36f), Point(s-8,x+.36f), Point(s-9.15f,x), White, Vector3.Up);
                }
            }
        }
        float edge = _route.HalfWidth - .39f;
        for (int i = 0; i < samples.Length; i++)
        {
            float s = samples[i].S, end = s + _route.Ds;
            float mid = (s + end) * .5f;
            if (surveyed == null || !surveyed(Point(mid,-edge))) Band(s,end,-edge,.14f,White);
            if (surveyed == null || !surveyed(Point(mid, edge))) Band(s,end, edge,.14f,White);
            if (gap[i]) continue;
            if (surveyed != null && surveyed(Point(mid,0))) continue;
            float curve = Mathf.Abs(samples[i].Curvature);
            if (curve > .011f || i % 6 < 2) Band(s,end,0,.15f,White);
            if (surveyed == null && curve < .004f && i % 3 == 0)
            {
                Band(s,s+1.3f,-4.05f,.12f,Yellow);
                Band(s,s+1.3f, 4.05f,.12f,Yellow);
            }
        }
        if (surveyed == null)
            GD.Print($"[ZurichPaint] sites={sites.Count} crossings={crossings} yields={sites.Count-crossings} turns={turns} first={ (sites.Count > 0 ? samples[sites[0]].S : 0):F0}");
        return _paint;
    }
}
