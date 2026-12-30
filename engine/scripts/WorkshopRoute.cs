using Godot;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;

namespace ApexOverflowNative;

public struct WorkshopRunSpec
{
    public int Seed;
    public TrackTheme Theme;
    public float LengthMeters;
    public float TargetTimeSeconds;
    public float HalfWidth;
    public float ElevationAmp;
    public float WorldHalf;
}

/// <summary>
/// 工坊按种子选择点对点穿越或闭合路线。
/// 同 seed + theme + length + halfWidth 的结果完全确定。
/// </summary>
public static class WorkshopRoute
{
    private const float Tau = MathF.PI * 2f;
    private const float ProbeMinRadius = 55f;
    private const float InternalMinRadius = 62f;
    private const float ClearanceMargin = 7.5f;
    // 最小半径 55m 的完整 180° 发卡弧长约 173m；该弧长内的两段视为同一局部发卡，
    // 超出此窗口的不同路段仍必须保持 4*halfwidth+30m 以上净距。
    private const float HairpinAdjacencyArc = 176f;
    private const int MaxAttempts = 40;

    private static long _runSerial;
    private static int _lastFreshSeed;
    private static int _lastRolledTheme = -1;

    public static bool IsSprint(int seed) => (MixSeed(seed, 0x874B31AFu) & 1) != 0;

    // Heading stays inside a forward cone so non-local sections cannot cross.
    private static List<Vector2> BuildSprint(int seed, int theme, float length)
    {
        var rng = new Rng(MixSeed(seed, (uint)theme + 0x3C51D72Bu));
        var points = new List<Vector2> { Vector2.Zero };
        int n = Mathf.RoundToInt(length / 3f);
        float a = rng.NextFloat() * Tau, b = rng.NextFloat() * Tau;
        float pace = .004f + rng.NextFloat() * .002f;
        for (int i = 0; i < n; i++)
        {
            float d = length * i / n;
            float bend = .69f * MathF.Sin(d * .0011f + a) + .42f * MathF.Sin(d * pace + b)
                + .23f * MathF.Sin(d * .014f + .94f * MathF.Sin(d * .0041f + a) + b);
            float apron = Mathf.SmoothStep(0,1,Mathf.Clamp((Mathf.Min(d,length-d)-170)/420,0,1));
            points.Add(points[^1] + Vector2.FromAngle(bend * apron - .72f) * (length / n));
        }
        Vector2 center = points[^1] * .5f;
        for (int i=0; i<points.Count; i++) points[i] -= center;
        return points;
    }

    public static WorkshopRunSpec RollRunSpec(int? forcedSeed = null, int? forcedTheme = null)
    {
        int seed = forcedSeed ?? MakeFreshSeed();
        int? effectiveTheme = forcedTheme.HasValue ? Math.Clamp(forcedTheme.Value, 0, 3) : null;
        if (!effectiveTheme.HasValue && !forcedSeed.HasValue)
        {
            Rng themeRng = new(MixSeed(seed, 0x7A11C0DEu));
            int pick = themeRng.NextInt(4);
            if (_lastRolledTheme >= 0)
                pick = (_lastRolledTheme + 1 + themeRng.NextInt(3)) % 4;
            effectiveTheme = pick;
        }
        WorkshopRunSpec spec = SpecForSeed(seed, effectiveTheme);
        _lastRolledTheme = (int)spec.Theme;
        return spec;
    }

    public static WorkshopRunSpec SpecForSeed(int seed, int? forcedTheme = null)
    {
        int themeIndex = forcedTheme.HasValue
            ? Math.Clamp(forcedTheme.Value, 0, 3)
            : DeriveTheme(seed);
        TrackTheme theme = (TrackTheme)themeIndex;
        Rng rng = new(MixSeed(seed, unchecked(0x5EED0000u + (uint)themeIndex)));
        float length = 10000f + 100f * rng.NextInt(161);
        float halfWidth = 11.2f + 1.8f * rng.NextFloat();
        float elevationAmp = 15f + 9f * rng.NextFloat();
        float referenceSpeed = 9f + 2f * rng.NextFloat();
        float targetTime = Math.Clamp(length / referenceSpeed, 300f, 1200f);
        float worldHalf = IsSprint(seed) ? length * .55f + 550f : MathF.Ceiling((length * 0.23f + 1200f) / 100f) * 100f;
        return new WorkshopRunSpec
        {
            Seed = seed,
            Theme = theme,
            LengthMeters = length,
            TargetTimeSeconds = targetTime,
            HalfWidth = halfWidth,
            ElevationAmp = elevationAmp,
            WorldHalf = worldHalf,
        };
    }

    public static List<Vector2> BuildControlPoints(int seed, TrackTheme theme, float lengthMeters, float halfWidth)
    {
        int themeIndex = NormalizeTheme(theme);
        float length = Math.Clamp(lengthMeters, 8000f, 32000f);
        if (IsSprint(seed)) return BuildSprint(seed, themeIndex, length);
        float width = Math.Clamp(halfWidth, 8f, 16f);
        for (int attempt = 0; attempt < MaxAttempts; attempt++)
        {
            WorkshopDraft draft = BuildDraft(seed, themeIndex, length, attempt);
            float minAllowedRadius = 0.06f + 0.20f * MathF.Min(1f, attempt / 16f);
            if (draft.RawRadiusMin < minAllowedRadius) continue;
            if (!TryValidate(draft.Points, width)) continue;
            return new List<Vector2>(draft.Points);
        }
        WorkshopDraft fallback = BuildSafeFallback(seed, themeIndex, length);
        return new List<Vector2>(fallback.Points);
    }

    public static float ElevationAt(int seed, float elevationAmp, float t, TrackTheme theme = TrackTheme.Alpine)
    {
        float phase = ((uint)seed % 997u) * 0.0137f;
        if (theme == TrackTheme.City)
        {
            float y = 0.37f + 0.09f * MathF.Sin(Tau * t * 2f + phase)
                      + 0.035f * MathF.Sin(Tau * t * 5f + phase * 1.7f);
            return Math.Clamp(y, 0.25f, 0.52f);
        }
        float raw = 0.50f * MathF.Sin(Tau * t * 2f + phase)
                    + 0.29f * MathF.Sin(Tau * t * 5f + phase * 1.63f + 0.70f)
                    + 0.15f * MathF.Sin(Tau * t * 9f + phase * 0.61f + 1.90f)
                    + 0.06f * MathF.Sin(Tau * t * 15f + phase * 2.17f + 0.30f);
        float span = Math.Clamp(elevationAmp * 0.42f, 6.5f, 10.5f);
        return 8.8f + span * raw;
    }

    public static string RunProbe(int seedCount = 120)
    {
        seedCount = Math.Clamp(seedCount, 4, 400);
        int[] themeCounts = new int[4];
        int failures = 0;
        int totalIntersections = 0;
        float worstLengthError = 0f;
        float worstRadius = float.MaxValue;
        float worstClearance = float.MaxValue;
        float worstGrade = 0f;
        float minElevation = float.MaxValue;
        float maxElevation = float.MinValue;
        float worstClosureGap = 0f;
        float minLength = float.MaxValue;
        float maxLength = 0f;
        var reasons = new List<string>();

        WorkshopRunSpec detA = SpecForSeed(771113);
        WorkshopRunSpec detB = SpecForSeed(771113);
        bool deterministic = detA.Seed == detB.Seed && detA.Theme == detB.Theme
            && detA.LengthMeters == detB.LengthMeters && detA.TargetTimeSeconds == detB.TargetTimeSeconds
            && detA.HalfWidth == detB.HalfWidth && detA.ElevationAmp == detB.ElevationAmp
            && detA.WorldHalf == detB.WorldHalf;
        if (!deterministic)
        {
            failures++;
            reasons.Add("determinism");
        }

        for (int theme = 0; theme < 4; theme++)
        {
            WorkshopRunSpec forced = SpecForSeed(314159, theme);
            if (forced.Theme != (TrackTheme)theme || forced.Seed != 314159)
            {
                failures++;
                reasons.Add($"forcedTheme{theme}");
            }
        }

        for (int i = 0; i < seedCount; i++)
        {
            int seed = unchecked(50001 + i * 7919);
            WorkshopRunSpec spec = SpecForSeed(seed);
            themeCounts[(int)spec.Theme]++;
            minLength = MathF.Min(minLength, spec.LengthMeters);
            maxLength = MathF.Max(maxLength, spec.LengthMeters);

            var def = new TrackDef
            {
                Id = "workshop-probe",
                Name = "创意工坊",
                ShortName = "创意工坊",
                En = "CREATIVE WORKSHOP",
                Region = "随机世界",
                Mode = IsSprint(spec.Seed) ? "sprint" : "lap",
                Layout = "workshop",
                Theme = spec.Theme,
                LengthMeters = spec.LengthMeters,
                WorldHalf = spec.WorldHalf,
                TargetTimeSeconds = spec.TargetTimeSeconds,
                Laps = 1,
                HalfWidth = spec.HalfWidth,
                ElevationAmp = spec.ElevationAmp,
                Seed = spec.Seed,
                Difficulty = 4,
                CheckpointNames = new string[8],
            };
            TrackRoute route = new(def);
            float lengthError = MathF.Abs(route.Length - spec.LengthMeters);
            worstLengthError = MathF.Max(worstLengthError, lengthError);
            bool ok = true;
            if (route.Closed == IsSprint(spec.Seed))
            {
                ok = false;
                reasons.Add($"seed{seed}:open");
            }
            if (lengthError > MathF.Max(0.75f, spec.LengthMeters * 0.0001f))
            {
                ok = false;
                reasons.Add($"seed{seed}:length");
            }

            AnalyzeSamples(route, spec.HalfWidth, out float minRadius, out float minClearance,
                out int intersections, out float maxGrade, out float localMinY, out float localMaxY,
                out float maxAbsXZ, out float closureGap);
            worstRadius = MathF.Min(worstRadius, minRadius);
            worstClearance = MathF.Min(worstClearance, minClearance);
            totalIntersections += intersections;
            worstGrade = MathF.Max(worstGrade, maxGrade);
            minElevation = MathF.Min(minElevation, localMinY);
            maxElevation = MathF.Max(maxElevation, localMaxY);
            if (route.Closed) worstClosureGap = MathF.Max(worstClosureGap, closureGap);

            float requiredClearance = 4f * spec.HalfWidth + 30f;
            if (minRadius < ProbeMinRadius)
            {
                ok = false;
                reasons.Add($"seed{seed}:radius={minRadius:0.0}");
            }
            if (minClearance < requiredClearance)
            {
                ok = false;
                reasons.Add($"seed{seed}:clearance={minClearance:0.0}");
            }
            if (intersections > 0)
            {
                ok = false;
                reasons.Add($"seed{seed}:crossings={intersections}");
            }
            if (route.Closed ? closureGap > route.Ds * 2.5f : closureGap < 2000f)
            {
                ok = false;
                reasons.Add($"seed{seed}:closure={closureGap:0.0}");
            }
            if (maxGrade > 0.08f)
            {
                ok = false;
                reasons.Add($"seed{seed}:grade={maxGrade:0.000}");
            }
            if (localMinY < -4.5f || localMaxY > 21f)
            {
                ok = false;
                reasons.Add($"seed{seed}:elev={localMinY:0.0}/{localMaxY:0.0}");
            }
            if (spec.WorldHalf < maxAbsXZ + spec.HalfWidth + 120f)
            {
                ok = false;
                reasons.Add($"seed{seed}:worldHalf");
            }
            if (!ok) failures++;
        }

        int minCount = Math.Min(Math.Min(themeCounts[0], themeCounts[1]), Math.Min(themeCounts[2], themeCounts[3]));
        int maxCount = Math.Max(Math.Max(themeCounts[0], themeCounts[1]), Math.Max(themeCounts[2], themeCounts[3]));
        int lowerBound = seedCount >= 20 ? Math.Max(1, seedCount / 10) : 0;
        int upperBound = seedCount >= 20 ? seedCount / 2 : seedCount;
        if (minCount < lowerBound || maxCount > upperBound)
        {
            failures++;
            reasons.Add($"themes={themeCounts[0]}/{themeCounts[1]}/{themeCounts[2]}/{themeCounts[3]}");
        }

        string reasonText = reasons.Count == 0 ? "none" : string.Join(",", reasons.GetRange(0, Math.Min(6, reasons.Count)));
        string result = failures == 0 ? "PASS" : "FAIL";
        return string.Format(CultureInfo.InvariantCulture,
            "WORKSHOP_ROUTE_PROBE {0} seeds={1} failures={2} themes=A:{3},R:{4},D:{5},C:{6} " +
            "length={7:0.0}-{8:0.0}km lenErr={9:0.00}m minRadius={10:0.0}m minClear={11:0.0}m " +
            "crossings={12} closureGap={13:0.00}m elevation={14:0.0}..{15:0.0}m " +
            "maxGrade={16:0.0}% forcedTheme=ok determinism={17} reasons={18}",
            result, seedCount, failures, themeCounts[0], themeCounts[1], themeCounts[2], themeCounts[3],
            minLength / 1000f, maxLength / 1000f, worstLengthError, worstRadius, worstClearance,
            totalIntersections, worstClosureGap, minElevation, maxElevation, worstGrade * 100f,
            deterministic ? "ok" : "bad", reasonText);
    }

    private static void AnalyzeSamples(TrackRoute route, float halfWidth,
        out float minRadius, out float minClearance, out int intersections,
        out float maxGrade, out float minY, out float maxY, out float maxAbsXZ, out float closureGap)
    {
        RouteSample[] samples = route.Samples;
        int n = samples.Length;
        float ds = route.Ds;
        float length = route.Length;
        float maxK = 0f;
        minY = float.MaxValue;
        maxY = float.MinValue;
        maxAbsXZ = 0f;
        maxGrade = 0f;
        for (int i = 0; i < n; i++)
        {
            RouteSample a = samples[i];
            RouteSample b = samples[route.Closed ? (i + 1) % n : Math.Min(n - 1, i + 1)];
            maxK = MathF.Max(maxK, MathF.Abs(a.Curvature));
            minY = MathF.Min(minY, a.Pos.Y);
            maxY = MathF.Max(maxY, a.Pos.Y);
            maxAbsXZ = MathF.Max(maxAbsXZ, MathF.Max(MathF.Abs(a.Pos.X), MathF.Abs(a.Pos.Z)));
            float dx = b.Pos.X - a.Pos.X;
            float dz = b.Pos.Z - a.Pos.Z;
            float run = MathF.Sqrt(dx * dx + dz * dz);
            if (run > 0.01f) maxGrade = MathF.Max(maxGrade, MathF.Abs(b.Pos.Y - a.Pos.Y) / run);
        }
        minRadius = maxK > 1e-8f ? 1f / maxK : float.PositiveInfinity;
        closureGap = samples[0].Pos.DistanceTo(samples[^1].Pos);

        int stride = Math.Max(1, (int)MathF.Round(6f / MathF.Max(0.25f, ds)));
        int qCount = (n + stride - 1) / stride;
        Vector2[] q = new Vector2[qCount];
        for (int i = 0; i < qCount; i++)
        {
            RouteSample s = samples[i * stride];
            q[i] = new Vector2(s.Pos.X, s.Pos.Z);
        }

        float clear = 4f * halfWidth + 30f;
        float adjacentArc = MathF.Max(clear * 2f, HairpinAdjacencyArc);
        float searchRadius = MathF.Max(clear * 2.5f, adjacentArc + 40f);
        Vector2[] q2 = q;
        minClearance = MeasureClearance(q2, route.Closed ? length : float.PositiveInfinity, stride * ds, adjacentArc, searchRadius);
        intersections = CountIntersections(q2, route.Closed);
    }

    private static float MeasureClearance(Vector2[] q, float length, float arcPer, float adjacentArc, float searchRadius)
    {
        float minDist = searchRadius;
        float searchSq = searchRadius * searchRadius;
        var grid = new Dictionary<long, List<int>>(q.Length * 2);
        for (int i = 0; i < q.Length; i++)
        {
            int cx = Mathf.FloorToInt(q[i].X / searchRadius);
            int cz = Mathf.FloorToInt(q[i].Y / searchRadius);
            for (int dx = -1; dx <= 1; dx++)
            {
                for (int dz = -1; dz <= 1; dz++)
                {
                    long key = CellKey(cx + dx, cz + dz);
                    if (!grid.TryGetValue(key, out List<int>? bucket)) continue;
                    for (int k = 0; k < bucket.Count; k++)
                    {
                        int j = bucket[k];
                        float dArc = MathF.Abs(i - j) * arcPer;
                        float arcGap = MathF.Min(dArc, length - dArc);
                        if (arcGap <= adjacentArc) continue;
                        float ddx = q[i].X - q[j].X;
                        float ddz = q[i].Y - q[j].Y;
                        float dSq = ddx * ddx + ddz * ddz;
                        if (dSq < searchSq)
                        {
                            float d = MathF.Sqrt(dSq);
                            if (d < minDist) minDist = d;
                        }
                    }
                }
            }
            long own = CellKey(cx, cz);
            if (!grid.TryGetValue(own, out List<int>? ownBucket))
                grid[own] = ownBucket = new List<int>(8);
            ownBucket.Add(i);
        }
        return minDist;
    }

    private static int CountIntersections(Vector2[] q, bool closed = true)
    {
        int segCount = closed ? q.Length : q.Length - 1;
        if (segCount < 4) return 0;
        const float cellSize = 36f;
        var cells = new Dictionary<long, List<int>>(segCount * 2);
        for (int i = 0; i < segCount; i++)
        {
            Vector2 a = q[i];
            Vector2 b = q[(i + 1) % q.Length];
            int minX = Mathf.FloorToInt(MathF.Min(a.X, b.X) / cellSize);
            int maxX = Mathf.FloorToInt(MathF.Max(a.X, b.X) / cellSize);
            int minZ = Mathf.FloorToInt(MathF.Min(a.Y, b.Y) / cellSize);
            int maxZ = Mathf.FloorToInt(MathF.Max(a.Y, b.Y) / cellSize);
            for (int cx = minX; cx <= maxX; cx++)
            {
                for (int cz = minZ; cz <= maxZ; cz++)
                {
                    long key = CellKey(cx, cz);
                    if (!cells.TryGetValue(key, out List<int>? bucket))
                        cells[key] = bucket = new List<int>(8);
                    bucket.Add(i);
                }
            }
        }

        int crossings = 0;
        foreach (List<int> bucket in cells.Values)
        {
            for (int x = 0; x < bucket.Count; x++)
            {
                int sa = bucket[x];
                Vector2 a0 = q[sa];
                Vector2 a1 = q[(sa + 1) % q.Length];
                for (int y = x + 1; y < bucket.Count; y++)
                {
                    int sb = bucket[y];
                    int gap = Math.Abs(sa - sb);
                    if (closed) gap = Math.Min(gap, segCount - gap);
                    if (gap <= 1) continue;
                    Vector2 b0 = q[sb];
                    Vector2 b1 = q[(sb + 1) % q.Length];
                    if (SegmentsIntersect(a0, a1, b0, b1)) crossings++;
                }
            }
        }
        return crossings;
    }

    private static WorkshopDraft BuildDraft(int seed, int themeIndex, float length, int attempt)
    {
        Rng rng = new(MixSeed(seed, unchecked((uint)(themeIndex + 1) * 0x9E3779B1u
            ^ (uint)(attempt + 1) * 0x85EBCA6Bu ^ 0xA341316Cu)));
        float soft = MathF.Min(1f, attempt / 10f);
        float late = MathF.Min(1f, MathF.Max(0f, attempt - 10) / 10f);
        float harmonicScale = 1f - 0.25f * soft - 0.25f * late;
        float bumpScale = 1f - 0.25f * soft - 0.30f * late;
        float widthScale = 1f + 0.25f * soft + 0.55f * late;
        float warpScale = 1f - 0.35f * soft - 0.35f * late;

        int[] ks = { 1, 2, 3, 4, 5, 7, 10 };
        float[] lo = { 0.025f, 0.11f, 0.09f, 0.06f, 0.035f, 0.015f, 0.005f };
        float[] hi = { 0.065f, 0.19f, 0.16f, 0.115f, 0.070f, 0.035f, 0.015f };
        float[] amps = new float[ks.Length];
        float[] phases = new float[ks.Length];
        for (int i = 0; i < ks.Length; i++)
        {
            amps[i] = rng.Range(lo[i], hi[i]) * harmonicScale;
            phases[i] = rng.Range(0f, Tau);
        }

        int[] warpChoices = { 3, 4, 5, 6 };
        int warpK = warpChoices[rng.NextInt(warpChoices.Length)];
        float maxWarp = MathF.Min(0.36f, 0.82f / warpK);
        float warpAmp = rng.Range(maxWarp * 0.58f, maxWarp) * warpScale;
        float warpPhase = rng.Range(0f, Tau);

        float c0 = rng.Range(0f, Tau);
        float c1 = WrapAngle(c0 + rng.Range(2.0f, 4.3f));
        float c2 = WrapAngle(c0 + rng.Range(0.85f, 2.1f));
        float[] powerChoicesA = { 2.5f, 3f, 3.5f, 4f };
        float[] powerChoicesB = { 2f, 2.5f, 3f };
        float b0Amp = rng.Range(0.52f, 0.78f) * bumpScale;
        float b0Width = rng.Range(0.062f, 0.088f) * widthScale;
        float b0Power = powerChoicesA[rng.NextInt(powerChoicesA.Length)];
        float b1Amp = -rng.Range(0.26f, 0.46f) * bumpScale;
        float b1Width = rng.Range(0.078f, 0.125f) * widthScale;
        float b1Power = powerChoicesB[rng.NextInt(powerChoicesB.Length)];
        float b2Sign = rng.NextInt(2) == 0 ? -1f : 1f;
        float b2Amp = b2Sign * rng.Range(0.24f, 0.44f) * bumpScale;
        float b2Width = rng.Range(0.072f, 0.120f) * widthScale;
        float b2Power = powerChoicesB[rng.NextInt(powerChoicesB.Length)];

        int count = Math.Clamp((int)MathF.Round(length / 2.5f), 2800, 10400);
        Vector2[] pts = new Vector2[count];
        float rMin = float.MaxValue;
        float minX = float.MaxValue, maxX = float.MinValue;
        float minZ = float.MaxValue, maxZ = float.MinValue;
        for (int i = 0; i < count; i++)
        {
            float phi = Tau * i / count;
            float theta = phi + warpAmp * MathF.Sin(warpK * phi + warpPhase);
            float r = 0.98f;
            for (int k = 0; k < ks.Length; k++)
                r += amps[k] * MathF.Cos(ks[k] * theta + phases[k]);
            r += Bump(theta, c0, b0Amp, b0Width, b0Power);
            r += Bump(theta, c1, b1Amp, b1Width, b1Power);
            r += Bump(theta, c2, b2Amp, b2Width, b2Power);
            if (r < rMin) rMin = r;
            float x = r * MathF.Cos(theta);
            float z = r * MathF.Sin(theta);
            pts[i] = new Vector2(x, z);
            if (x < minX) minX = x;
            if (x > maxX) maxX = x;
            if (z < minZ) minZ = z;
            if (z > maxZ) maxZ = z;
        }

        Vector2 center = new((minX + maxX) * 0.5f, (minZ + maxZ) * 0.5f);
        for (int i = 0; i < count; i++) pts[i] -= center;
        ScaleClosedToLength(pts, length);
        return new WorkshopDraft { Points = pts, RawRadiusMin = rMin };
    }

    private static WorkshopDraft BuildSafeFallback(int seed, int themeIndex, float length)
    {
        Rng rng = new(MixSeed(seed, unchecked((uint)(themeIndex + 1) * 0x27D4EB2Fu ^ 0xFA11BACCu)));
        float p2 = rng.Range(0f, Tau);
        float p3 = rng.Range(0f, Tau);
        float p5 = rng.Range(0f, Tau);
        int count = Math.Clamp((int)MathF.Round(length / 2.5f), 2800, 10400);
        Vector2[] pts = new Vector2[count];
        float minX = float.MaxValue, maxX = float.MinValue;
        float minZ = float.MaxValue, maxZ = float.MinValue;
        for (int i = 0; i < count; i++)
        {
            float theta = Tau * i / count;
            float r = 1f + 0.12f * MathF.Cos(2f * theta + p2)
                         + 0.085f * MathF.Cos(3f * theta + p3)
                         + 0.040f * MathF.Cos(5f * theta + p5);
            float x = r * MathF.Cos(theta);
            float z = r * MathF.Sin(theta);
            pts[i] = new Vector2(x, z);
            if (x < minX) minX = x;
            if (x > maxX) maxX = x;
            if (z < minZ) minZ = z;
            if (z > maxZ) maxZ = z;
        }
        Vector2 center = new((minX + maxX) * 0.5f, (minZ + maxZ) * 0.5f);
        for (int i = 0; i < count; i++) pts[i] -= center;
        ScaleClosedToLength(pts, length);
        return new WorkshopDraft { Points = pts, RawRadiusMin = 0.7f };
    }

    private static float Bump(float theta, float center, float amp, float width, float power)
    {
        float d = WrapAngle(theta - center);
        float e = MathF.Pow(MathF.Abs(d / width), power);
        return amp * MathF.Exp(-0.5f * e);
    }

    private static void ScaleClosedToLength(Vector2[] pts, float targetLength)
    {
        int n = pts.Length;
        float rawLen = 0f;
        for (int i = 0; i < n; i++)
            rawLen += pts[i].DistanceTo(pts[(i + 1) % n]);
        if (rawLen <= 1e-4f) return;
        float scale = targetLength / rawLen;
        for (int i = 0; i < n; i++) pts[i] *= scale;
    }

    private static bool TryValidate(Vector2[] control, float halfWidth)
    {
        Vector2[] dense = ResampleClosed(control, 2f, out float ds, out float length);
        int n = dense.Length;
        Vector2[] tans = new Vector2[n];
        for (int i = 0; i < n; i++)
        {
            Vector2 d = dense[(i + 1) % n] - dense[(i - 1 + n) % n];
            float len = d.Length();
            tans[i] = len > 1e-7f ? d / len : new Vector2(1f, 0f);
        }
        float maxK = 0f;
        for (int i = 0; i < n; i++)
        {
            Vector2 t0 = tans[i];
            Vector2 t1 = tans[(i + 1) % n];
            float cross = t0.X * t1.Y - t0.Y * t1.X;
            float dot = Math.Clamp(t0.X * t1.X + t0.Y * t1.Y, -1f, 1f);
            float k = MathF.Abs(MathF.Atan2(cross, dot) / ds);
            if (k > maxK) maxK = k;
        }
        float minRadius = maxK > 1e-8f ? 1f / maxK : float.PositiveInfinity;
        if (minRadius < InternalMinRadius) return false;

        float clear = 4f * halfWidth + 30f;
        float required = clear + ClearanceMargin;
        float adjacentArc = MathF.Max(clear * 2f, HairpinAdjacencyArc);
        int stride = Math.Max(1, (int)MathF.Round(6f / MathF.Max(0.25f, ds)));
        int qCount = (n + stride - 1) / stride;
        Vector2[] q = new Vector2[qCount];
        for (int i = 0; i < qCount; i++) q[i] = dense[i * stride];
        float arcPer = stride * ds;
        float requiredSq = required * required;
        var grid = new Dictionary<long, List<int>>(qCount * 2);
        for (int i = 0; i < qCount; i++)
        {
            int cx = Mathf.FloorToInt(q[i].X / required);
            int cz = Mathf.FloorToInt(q[i].Y / required);
            for (int dx = -1; dx <= 1; dx++)
            {
                for (int dz = -1; dz <= 1; dz++)
                {
                    long key = CellKey(cx + dx, cz + dz);
                    if (!grid.TryGetValue(key, out List<int>? bucket)) continue;
                    for (int k = 0; k < bucket.Count; k++)
                    {
                        int j = bucket[k];
                        float dArc = MathF.Abs(i - j) * arcPer;
                        float arcGap = MathF.Min(dArc, length - dArc);
                        if (arcGap <= adjacentArc) continue;
                        float ddx = q[i].X - q[j].X;
                        float ddz = q[i].Y - q[j].Y;
                        if (ddx * ddx + ddz * ddz < requiredSq) return false;
                    }
                }
            }
            long own = CellKey(cx, cz);
            if (!grid.TryGetValue(own, out List<int>? ownBucket))
                grid[own] = ownBucket = new List<int>(8);
            ownBucket.Add(i);
        }
        return true;
    }

    private static Vector2[] ResampleClosed(Vector2[] pts, float targetSpacing, out float ds, out float rawLength)
    {
        int n = pts.Length;
        float[] seg = new float[n];
        float[] cum = new float[n + 1];
        for (int i = 0; i < n; i++)
        {
            seg[i] = pts[i].DistanceTo(pts[(i + 1) % n]);
            cum[i + 1] = cum[i] + seg[i];
        }
        rawLength = cum[n];
        int segs = Math.Max(16, (int)MathF.Round(rawLength / targetSpacing));
        ds = rawLength / segs;
        Vector2[] result = new Vector2[segs];
        int j = 0;
        for (int k = 0; k < segs; k++)
        {
            float s = k * ds;
            while (j < n - 1 && cum[j + 1] < s) j++;
            float segLen = MathF.Max(1e-6f, seg[j]);
            float f = Math.Clamp((s - cum[j]) / segLen, 0f, 1f);
            result[k] = pts[j].Lerp(pts[(j + 1) % n], f);
        }
        return result;
    }

    private static bool SegmentsIntersect(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
    {
        float d1 = Cross(a, b, c);
        float d2 = Cross(a, b, d);
        float d3 = Cross(c, d, a);
        float d4 = Cross(c, d, b);
        const float eps = 1e-5f;
        if (((d1 > eps && d2 < -eps) || (d1 < -eps && d2 > eps))
            && ((d3 > eps && d4 < -eps) || (d3 < -eps && d4 > eps)))
            return true;
        if (MathF.Abs(d1) <= eps && OnSegment(a, b, c)) return true;
        if (MathF.Abs(d2) <= eps && OnSegment(a, b, d)) return true;
        if (MathF.Abs(d3) <= eps && OnSegment(c, d, a)) return true;
        if (MathF.Abs(d4) <= eps && OnSegment(c, d, b)) return true;
        return false;
    }

    private static float Cross(Vector2 a, Vector2 b, Vector2 c) =>
        (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);

    private static bool OnSegment(Vector2 a, Vector2 b, Vector2 p)
    {
        const float eps = 1e-4f;
        return p.X >= MathF.Min(a.X, b.X) - eps && p.X <= MathF.Max(a.X, b.X) + eps
            && p.Y >= MathF.Min(a.Y, b.Y) - eps && p.Y <= MathF.Max(a.Y, b.Y) + eps;
    }

    private static long CellKey(int cx, int cz) => unchecked(((long)cx << 32) ^ (uint)cz);

    private static float WrapAngle(float angle)
    {
        angle = (angle + MathF.PI) % Tau;
        if (angle < 0f) angle += Tau;
        return angle - MathF.PI;
    }

    private static int NormalizeTheme(TrackTheme theme) => theme switch
    {
        TrackTheme.Alpine => 0,
        TrackTheme.Redwood => 1,
        TrackTheme.Dune => 2,
        TrackTheme.City => 3,
        _ => 0,
    };

    private static int DeriveTheme(int seed) => new Rng(MixSeed(seed, 0x7A11C0DEu)).NextInt(4);

    private static int MakeFreshSeed()
    {
        long serial = Interlocked.Increment(ref _runSerial);
        ulong x = unchecked((ulong)DateTime.UtcNow.Ticks ^ ((ulong)serial * 0x9E3779B97F4A7C15UL));
        x ^= x >> 30;
        x *= 0xBF58476D1CE4E5B9UL;
        x ^= x >> 27;
        x *= 0x94D049BB133111EBUL;
        x ^= x >> 31;
        int seed = (int)(x & 0x7FFFFFFFUL);
        if (seed == 0) seed = 1;
        if (seed == _lastFreshSeed) seed = seed == int.MaxValue ? 1 : seed + 1;
        _lastFreshSeed = seed;
        return seed;
    }

    private static uint MixSeed(int seed, uint salt)
    {
        unchecked
        {
            uint x = (uint)seed + salt * 0x9E3779B1u;
            x ^= salt >> 16;
            x ^= x >> 16;
            x *= 0x7FEB352Du;
            x ^= x >> 15;
            x *= 0x846CA68Bu;
            x ^= x >> 16;
            return x;
        }
    }

    private sealed class WorkshopDraft
    {
        public Vector2[] Points = Array.Empty<Vector2>();
        public float RawRadiusMin;
    }

    private struct Rng
    {
        private uint _state;

        public Rng(uint seed)
        {
            _state = seed == 0u ? 0xA341316Cu : seed;
        }

        public uint NextUInt()
        {
            uint z = unchecked(_state += 0x9E3779B9u);
            z = unchecked((z ^ (z >> 16)) * 0x85EBCA6Bu);
            z = unchecked((z ^ (z >> 13)) * 0xC2B2AE35u);
            return z ^ (z >> 16);
        }

        public float NextFloat() => (NextUInt() >> 8) * (1f / 16777216f);

        public float Range(float min, float max) => min + (max - min) * NextFloat();

        public int NextInt(int maxExclusive) =>
            maxExclusive <= 0 ? 0 : (int)(((ulong)NextUInt() * (uint)maxExclusive) >> 32);
    }
}
