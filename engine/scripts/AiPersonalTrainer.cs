using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace ApexOverflowNative;

public readonly record struct RaceStyle(float Apex, float Corner, float Brake, float Look, float Nitro, float Pass)
{
    public static readonly RaceStyle Default = new(1,1,1,1,1,1);
    internal float[] Values => [Apex, Corner, Brake, Look, Nitro, Pass];
    internal static RaceStyle From(float[] x) => new(Math.Clamp(x[0],0.4f,1.8f), Math.Clamp(x[1],0.65f,1.5f),
        Math.Clamp(x[2],0.65f,1.4f), Math.Clamp(x[3],0.65f,1.4f), Math.Clamp(x[4],0.4f,2f), Math.Clamp(x[5],0.6f,1.6f));
}

internal readonly record struct RaceResult(float Time, int Rails, float Offroad, float Contact)
{
    // Costs in seconds. A clean faster finish always scores higher, even beyond the PB.
    public float Reward(float pb)
    {
        if (!(Time > 0 && pb > 0 && float.IsFinite(Time) && float.IsFinite(pb))) return -10;
        float margin = (pb - Time) / pb;
        float cost = (0.12f * Rails + 0.5f * Offroad + 3f * Contact) / pb;
        return Math.Clamp(margin + 0.03f * MathF.Tanh(20 * margin) - cost, -2f, 1.03f);
    }
}

public static partial class AiOvertakeTrainer
{
    private sealed record Target(string Key, TrackRoute Route, VehicleDef Car, float Seconds, bool Valid);

    public static int TrainPersonal(int rounds)
    {
        var targets = new List<Target>();
        foreach (string key in PlayerProfile.SavedTrackIds())
        {
            var record = PlayerProfile.GetRecord(key)!;
            if (!record.HasTime || !float.IsFinite(record.BestTimeSeconds) || record.CompletedRuns < 1) continue;
            var car = GameData.AllVehicles.FirstOrDefault(v => v.Id == record.VehicleId);
            if (car == null) continue;
            var def = GameData.Tracks.FirstOrDefault(t => t.Id == key);
            var match = Regex.Match(key, @"^workshop-s([0-9]+)-t([0-3])-l([0-9]+)$");
            if (match.Success && int.TryParse(match.Groups[1].Value, out int seed))
            {
                GameData.PrepareWorkshopRun(seed, int.Parse(match.Groups[2].Value));
                def = GameData.Track("workshop");
            }
            if (def == null || def.IsEndless || PlayerProfile.RecordKey(def) != key)
            {
                GD.Print($"[PB] unavailable route {key}");
                continue;
            }
            if (record.TopSpeedKph > 0 && def.LengthMeters * 3.6f > record.TopSpeedKph * record.BestTimeSeconds * 1.02f)
            {
                GD.Print($"[PB] incompatible distance {key}");
                continue;
            }
            var route = new TrackRoute(def);
            bool valid = record.TopSpeedKph <= 0 || route.Length * 3.6f / record.BestTimeSeconds <= record.TopSpeedKph * 1.02f;
            targets.Add(new(key, route, car, record.BestTimeSeconds, valid));
            GD.Print($"[PB] {key} {car.Id} meters={route.Length:F0} target={record.BestTimeSeconds:F2} valid={valid}");
        }
        if (!targets.Any(t => t.Valid)) { GD.PrintErr("[PB] No compatible times"); return 1; }
        using var file = new ConfigFile();
        if (FileAccess.FileExists(PersonalPath) && file.Load(PersonalPath) != Error.Ok) return 1;
        var rng = new Random(7701);
        foreach (var t in targets.Where(t => t.Valid))
        {
            (float Score, RaceResult Solo, RaceResult Duel) Run(RaceStyle style, float lane)
            {
                var solo = RaceOpponent.TimeTrial(t.Route, t.Car, style, lane, false);
                var duel = RaceOpponent.TimeTrial(t.Route, t.Car, style, lane, true);
                float a = solo.Reward(t.Seconds), b = duel.Reward(t.Seconds);
                return (0.35f * (a + b) + 0.30f * Math.Min(a,b), solo, duel);
            }
            var start = LoadStyle(t.Route.Def);
            var baseline = Run(start, -2.8f);
            var best = start;
            var result = baseline;
            float[] mean = start.Values, sigma = [0.24f,0.17f,0.14f,0.16f,0.32f,0.24f];
            for (int round = 0; round < rounds; round++)
            {
                var population = new List<(float[] X, float Score)> { (best.Values, result.Score) };
                for (int i = 0; i < 3; i++)
                {
                    var delta = sigma.Select(v => v * NextGaussian(rng)).ToArray();
                    foreach (int sign in new[] { -1, 1 })
                    {
                        var style = RaceStyle.From(mean.Select((v,j) => v + sign * delta[j]).ToArray());
                        var trial = Run(style, -2.8f);
                        population.Add((style.Values, trial.Score));
                        if (trial.Score > result.Score && trial.Solo.Time <= baseline.Solo.Time && trial.Duel.Time <= baseline.Duel.Time)
                            (best, result) = (style, trial);
                    }
                }
                var elite = population.OrderByDescending(c => c.Score).Take(3).ToArray();
                for (int j = 0; j < mean.Length; j++)
                {
                    mean[j] = elite.Average(c => c.X[j]);
                    sigma[j] = Math.Max(0.035f, MathF.Sqrt(elite.Average(c => MathF.Pow(c.X[j] - mean[j], 2))));
                }
            }
            var other = Run(start, 2.8f);
            var check = Run(best, 2.8f);
            bool accept = result.Score > baseline.Score && check.Score > other.Score &&
                check.Solo.Time <= other.Solo.Time && check.Duel.Time <= other.Duel.Time &&
                float.IsFinite(result.Solo.Time + result.Duel.Time + check.Solo.Time + check.Duel.Time);
            GD.Print($"[PB] {t.Key} x1.00 accepted={accept} score={baseline.Score:F4}->{result.Score:F4} solo={baseline.Solo.Time:F2}->{result.Solo.Time:F2} duel={baseline.Duel.Time:F2}->{result.Duel.Time:F2} alternate={other.Solo.Time:F2}->{check.Solo.Time:F2} alternateDuel={other.Duel.Time:F2}->{check.Duel.Time:F2}");
            if (accept) file.SetValue(t.Key, "style", best.Values);
            var actual = accept ? result : baseline;
            var alternate = accept ? check : other;
            GD.Print($"[PB] active {t.Key} solo={actual.Solo.Time:F2} duel={actual.Duel.Time:F2} alternate={alternate.Solo.Time:F2} alternateDuel={alternate.Duel.Time:F2}");
        }
        return file.Save(PersonalPath) == Error.Ok ? 0 : 1;
    }

    private const string PersonalPath = "user://ai_rival_fair_v2.cfg";
    internal static RaceStyle LoadStyle(TrackDef track)
    {
        using var file = new ConfigFile();
        if (!FileAccess.FileExists(PersonalPath) || file.Load(PersonalPath) != Error.Ok) return RaceStyle.Default;
        string key = PlayerProfile.RecordKey(track);
        if (!file.HasSectionKey(key, "style")) return RaceStyle.Default;
        var value = file.GetValue(key, "style");
        if (value.VariantType != Variant.Type.PackedFloat32Array) return RaceStyle.Default;
        var x = value.AsFloat32Array();
        return x.Length == 6 && x.All(float.IsFinite) ? RaceStyle.From(x) : RaceStyle.Default;
    }

    internal static bool RewardProbe()
    {
        float Clean(float s) => new RaceResult(s, 0, 0, 0).Reward(100);
        return Clean(80) > Clean(98) && Clean(98) > Clean(100) && Clean(100) > Clean(110)
            && Clean(110) > Clean(float.PositiveInfinity) && Clean(100) > new RaceResult(100, 1, 1, 1).Reward(100);
    }
}
