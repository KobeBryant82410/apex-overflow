using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace ApexOverflowNative;

/// <summary>
/// 激烈超车与高速过弯的离线强化学习训练器（多核并行 CEM 交叉熵策略搜索）。
/// 目标为纯物理全程平均速度 MeanKph（弯道均速同时观测）；不设碰撞/护栏/越野罚分，
/// 策略层也无碰撞避让护栏，碰撞只通过真实物理接触造成的掉速自然影响适应度。
/// 运行：Horizons.exe --headless -- --train-ai-overtake --rounds=24 --episodes=192 --out=绝对路径.json --bake-cs=绝对路径.cs
/// </summary>
public static partial class AiOvertakeTrainer
{
    private const float Dt = 1f / 30f;
    private const int TotalTicks = 540;
    private const float EgoTopSpeedScale = 1f;
    private const float PassMargin = 6.5f;
    private const float CornerCurvatureThreshold = 0.0045f;

    private readonly record struct RivalSpec(float Gap, float Lane, float Pace,
        float WobbleAmp, float WobbleFreq, int VehicleIndex);

    private sealed record Scenario(int TrackIndex, float StartS, float LaneOrigin, float EgoSpeed,
        VehicleDef EgoVehicle, RivalSpec[] Rivals, AiTrackTuning Tuning);

    private sealed class TrackEntry
    {
        public required TrackRoute Route;
        public required AiTrackTuning Tuning;
        public required float[] CornerStarts;
    }

    private sealed class Trajectory
    {
        public int Passed;
        public int RivalCount;
        public int Collisions;
        public int GuardrailHits;
        public float MeanKph;
        public float CornerKph;
        public int[]? ActionCounts;
    }

    private readonly struct EvalSummary
    {
        public readonly float MeanReward;
        public readonly float PassRate;
        public readonly float FullPassRate;
        public readonly float CollisionsPerEpisode;
        public readonly float GuardrailPerEpisode;
        public readonly float MeanKph;
        public readonly float CornerKph;
        public readonly float[] ActionShare;

        public EvalSummary(float meanReward, float passRate, float fullPassRate, float collisions, float guardrails,
            float meanKph, float cornerKph, float[] actionShare)
        {
            MeanReward = meanReward;
            PassRate = passRate;
            FullPassRate = fullPassRate;
            CollisionsPerEpisode = collisions;
            GuardrailPerEpisode = guardrails;
            MeanKph = meanKph;
            CornerKph = cornerKph;
            ActionShare = actionShare;
        }
    }

    private static float SpeedObjective(float meanKph, float cornerKph) => meanKph;

    public static int Run(string outputPath, int rounds = 24, int episodesPerRound = 192, int seed = 20261230,
        string? bakeCsPath = null, string? compareAgainst = null)
    {
        ulong t0 = Time.GetTicksMsec();
        string[] trackIds = { "neon-metropolis", "redwood-rally", "dune-canyon", "geneva", "zurich" };
        var tracks = trackIds.Select(id =>
        {
            var route = new TrackRoute(GameData.Track(id));
            return new TrackEntry
            {
                Route = route,
                Tuning = AiTrackTuning.ForTrack(id),
                CornerStarts = FindCornerStarts(route),
            };
        }).ToList();

        VehicleDef[] egoDeck =
        {
            GameData.Vehicle("porsche-911-gt3"),
            GameData.Vehicle("mclaren-720s"),
            GameData.Vehicle("redwood-r5"),
            GameData.Vehicle("nissan-gtr-r35"),
            GameData.Vehicle("bmw-m4-cs"),
        };
        if (compareAgainst != null)
        {
            float[]? baseline = TryLoadWeightsFromJson(compareAgainst);
            float[]? candidate = TryLoadWeightsFromJson(outputPath);
            if (baseline == null || candidate == null)
            {
                GD.PrintErr("[RL] comparison requires two valid policy files");
                return 1;
            }
            // Keep this independent sample out of the CEM search and checkpoint selection.
            Scenario[] audit = Enumerable.Range(0, 2048)
                .Select(i => BuildScenario(tracks, egoDeck, -120000000 - i * 3571)).ToArray();
            EvalSummary before = Evaluate(new AiOvertakePolicy(baseline), audit, tracks);
            EvalSummary after = Evaluate(new AiOvertakePolicy(candidate), audit, tracks);
            GD.Print($"[RL] audit n={audit.Length} before={FormatSummary(before)} after={FormatSummary(after)}");
            return after.MeanKph > before.MeanKph ? 0 : 1;
        }

        Scenario[] valPool = Enumerable.Range(0, 192)
            .Select(i => BuildScenario(tracks, egoDeck, 700000 + i * 6151)).ToArray();
        Scenario[] testPool = Enumerable.Range(0, 128)
            .Select(i => BuildScenario(tracks, egoDeck, 910000 + i * 4201)).ToArray();

        GD.Print($"[RL] start tracks={string.Join(",", trackIds)} params={AiOvertakePolicy.ParamCount} " +
                 $"trainScenarios={episodesPerRound} val={valPool.Length} test={testPool.Length} " +
                 $"duration={TotalTicks * Dt:0.0}s cornerSeeds={string.Join(",", tracks.Select(t => t.CornerStarts.Length))}");

        float[]? warmWeights = TryLoadWeightsFromJson(outputPath);
        bool warmStart = warmWeights != null || AiOvertakePolicy.Shared.Trained;
        float[] startWeights = warmWeights ?? AiOvertakePolicy.Shared.Weights;
        var startPolicy = new AiOvertakePolicy(startWeights, trained: false);

        const int population = 40;
        const int eliteCount = 8;
        int parallelWorkers = Mathf.Clamp(System.Environment.ProcessorCount - 2, 2, 20);
        float[] mu = (float[])startPolicy.Weights.Clone();
        float[] sigma = Enumerable.Repeat(warmStart ? 0.18f : 0.32f, AiOvertakePolicy.ParamCount).ToArray();
        float[] bestWeights = (float[])mu.Clone();
        EvalSummary startVal = Evaluate(startPolicy, valPool, tracks);
        float bestScore = SpeedObjective(startVal.MeanKph, startVal.CornerKph);
        GD.Print($"[RL] {(warmStart ? "warm-start" : "prior-restart")} val={FormatSummary(startVal)}");

        for (int round = 1; round <= rounds; round++)
        {
            // Rotate scenarios between rounds, keeping them identical across candidates.
            Scenario[] fitnessPool = Enumerable.Range(0, episodesPerRound)
                .Select(i => BuildScenario(tracks, egoDeck, unchecked(seed + ((round - 1) * episodesPerRound + i) * 7919)))
                .ToArray();
            var rng = new Random(unchecked(seed + round * 104729));
            var candidates = new float[population][];
            candidates[0] = (float[])mu.Clone();
            candidates[1] = bestWeights;
            // Mirror each perturbation around the current mean.
            for (int c = 2; c < population; c += 2)
            {
                var plus = candidates[c] = new float[mu.Length];
                var minus = candidates[c + 1] = new float[mu.Length];
                for (int p = 0; p < mu.Length; p++)
                {
                    float delta = sigma[p] * NextGaussian(rng);
                    plus[p] = mu[p] + delta;
                    minus[p] = mu[p] - delta;
                }
            }

            var fitResults = new (float meanKph, float cornerKph)[population];
            Parallel.For(0, population, new ParallelOptions { MaxDegreeOfParallelism = parallelWorkers }, c =>
            {
                var candidatePolicy = new AiOvertakePolicy(candidates[c]);
                float kphSum = 0f, cornerSum = 0f;
                foreach (Scenario scenario in fitnessPool)
                {
                    Trajectory t = RunEpisode(candidatePolicy, scenario, tracks[scenario.TrackIndex]);
                    kphSum += t.MeanKph;
                    cornerSum += t.CornerKph;
                }
                fitResults[c] = (kphSum / fitnessPool.Length, cornerSum / fitnessPool.Length);
            });

            var ranked = Enumerable.Range(0, population)
                .Select(c => (weights: candidates[c], fitness: SpeedObjective(fitResults[c].meanKph, fitResults[c].cornerKph),
                    meanKph: fitResults[c].meanKph, cornerKph: fitResults[c].cornerKph))
                .OrderByDescending(x => x.fitness).ToList();
            var elites = ranked.Take(eliteCount).ToList();
            for (int p = 0; p < AiOvertakePolicy.ParamCount; p++)
            {
                float eliteMean = (float)elites.Average(e => e.weights[p]);
                float eliteStd = (float)Mathf.Sqrt(elites.Average(e => (e.weights[p] - eliteMean) * (e.weights[p] - eliteMean)));
                mu[p] = eliteMean;
                sigma[p] = Mathf.Max(0.045f, eliteStd * 0.85f + sigma[p] * 0.15f);
            }

            var meanPolicy = new AiOvertakePolicy(mu);
            EvalSummary meanVal = Evaluate(meanPolicy, valPool, tracks);
            var bestElitePolicy = new AiOvertakePolicy(elites[0].weights);
            EvalSummary eliteVal = Evaluate(bestElitePolicy, valPool, tracks);
            bool useElite = SpeedObjective(eliteVal.MeanKph, eliteVal.CornerKph) >=
                            SpeedObjective(meanVal.MeanKph, meanVal.CornerKph);
            EvalSummary val = useElite ? eliteVal : meanVal;
            AiOvertakePolicy roundPolicy = useElite ? bestElitePolicy : meanPolicy;
            float score = SpeedObjective(val.MeanKph, val.CornerKph);
            string marker = "";
            if (score > bestScore)
            {
                bestScore = score;
                bestWeights = (float[])roundPolicy.Weights.Clone();
                marker = " *best";
            }
            GD.Print($"[RL] round={round:00}/{rounds} eliteKph={elites.Average(e => e.meanKph):0.00} " +
                     $"eliteCornerKph={elites.Average(e => e.cornerKph):0.00} bestFitKph={ranked[0].meanKph:0.00}/{ranked[0].cornerKph:0.00} " +
                     $"meanSigma={sigma.Average():0.000} | greedyVal {FormatSummary(val)}{marker}");
        }

        var trainedPolicy = new AiOvertakePolicy(bestWeights, trained: true);
        EvalSummary baselineTest = Evaluate(startPolicy, testPool, tracks);
        GD.Print($"[RL] incumbent test={FormatSummary(baselineTest)}");
        EvalSummary afterVal = Evaluate(trainedPolicy, valPool, tracks);
        EvalSummary afterTest = Evaluate(trainedPolicy, testPool, tracks);
        GD.Print($"[RL] eval-after val={FormatSummary(afterVal)} test={FormatSummary(afterTest)}");
        GD.Print($"[RL] test-action-share {FormatActionShare(afterTest.ActionShare)}");
        if (!(afterTest.MeanKph > baselineTest.MeanKph && bestScore > startVal.MeanKph))
        {
            GD.Print("[RL-RESULT] incumbent retained, files unchanged");
            return 0;
        }
        AiOvertakePolicy.SaveWeights(outputPath, bestWeights, rounds, episodesPerRound, baselineTest.MeanReward, afterTest.MeanReward,
            baselineTest.MeanKph, afterTest.MeanKph, baselineTest.CornerKph, afterTest.CornerKph,
            baselineTest.CollisionsPerEpisode, afterTest.CollisionsPerEpisode);
        if (!string.IsNullOrWhiteSpace(bakeCsPath)) WriteBakedCs(bakeCsPath, bestWeights);
        GD.Print($"[RL-RESULT] DONE saved={outputPath} elapsed={(Time.GetTicksMsec() - t0) / 1000.0:0.0}s " +
                 $"incumbentTestKph {baselineTest.MeanKph:0.00}->{afterTest.MeanKph:0.00} " +
                 $"incumbentTestCornerKph {baselineTest.CornerKph:0.00}->{afterTest.CornerKph:0.00} " +
                 $"testPass {baselineTest.PassRate * 100f:0.0}%->{afterTest.PassRate * 100f:0.0}% " +
                 $"testColl/ep {baselineTest.CollisionsPerEpisode:0.00}->{afterTest.CollisionsPerEpisode:0.00}");
        return 0;
    }

    private static string FormatActionShare(float[] share)
    {
        string[] names = { "Follow", "PassL", "PassR", "Surge", "FlatOut", "Apex" };
        return string.Join(" ", names.Select((n, i) => $"{n}:{share[i] * 100f:0.0}%"));
    }

    private static float NextGaussian(Random rng)
    {
        double u1 = 1.0 - rng.NextDouble();
        double u2 = rng.NextDouble();
        return (float)(Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2));
    }

    private static float[]? TryLoadWeightsFromJson(string path)
    {
        try
        {
            if (!System.IO.File.Exists(path)) return null;
            using var doc = System.Text.Json.JsonDocument.Parse(System.IO.File.ReadAllText(path));
            if (!doc.RootElement.TryGetProperty("weights", out var array) ||
                array.ValueKind != System.Text.Json.JsonValueKind.Array ||
                array.GetArrayLength() != AiOvertakePolicy.ParamCount) return null;
            var weights = new float[AiOvertakePolicy.ParamCount];
            int i = 0;
            foreach (var item in array.EnumerateArray()) weights[i++] = item.GetSingle();
            return weights.All(float.IsFinite) ? weights : null;
        }
        catch
        {
            return null;
        }
    }
    private static void WriteBakedCs(string path, float[] weights)
    {
        string? dir = System.IO.Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) System.IO.Directory.CreateDirectory(dir);
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var lines = weights.Select(w => w.ToString("0.######", inv) + "f");
        string body =
            "namespace ApexOverflowNative;\n\n" +
            "public sealed partial class AiOvertakePolicy\n{\n" +
            "    private static readonly float[] BakedTrainedWeights =\n    {\n        " +
            string.Join(", ", lines) + "\n    };\n}\n";
        System.IO.File.WriteAllText(path, body, new System.Text.UTF8Encoding(false));
    }

    public static string RunPolicyAudit()
    {
        string[] trackIds = { "neon-metropolis", "redwood-rally", "dune-canyon", "geneva", "zurich" };
        var tracks = trackIds.Select(id =>
        {
            var route = new TrackRoute(GameData.Track(id));
            return new TrackEntry
            {
                Route = route,
                Tuning = AiTrackTuning.ForTrack(id),
                CornerStarts = FindCornerStarts(route),
            };
        }).ToList();
        VehicleDef[] egoDeck =
        {
            GameData.Vehicle("porsche-911-gt3"),
            GameData.Vehicle("mclaren-720s"),
            GameData.Vehicle("redwood-r5"),
            GameData.Vehicle("nissan-gtr-r35"),
            GameData.Vehicle("bmw-m4-cs"),
        };
        Scenario[] pool = Enumerable.Range(0, 48)
            .Select(i => BuildScenario(tracks, egoDeck, 330000 + i * 2717)).ToArray();
        var learned = AiOvertakePolicy.Shared;
        EvalSummary before = Evaluate(learned, pool, tracks, legacyBaseline: true);
        EvalSummary after = Evaluate(learned, pool, tracks);
        bool ok = learned.Trained && after.MeanKph > before.MeanKph + 0.5f;
        return $"AI_RL_PROBE {(ok ? "PASS" : "FAIL")} trained={learned.Trained} " +
               $"speedKph={before.MeanKph:0.00}->{after.MeanKph:0.00} cornerKph={before.CornerKph:0.00}->{after.CornerKph:0.00} " +
               $"pass={before.PassRate * 100f:0.0}%->{after.PassRate * 100f:0.0}% " +
               $"coll/ep={before.CollisionsPerEpisode:0.00}->{after.CollisionsPerEpisode:0.00} (unpenalized)";
    }

    private static string FormatSummary(EvalSummary s)
        => $"kph={s.MeanKph:0.00} cornerKph={s.CornerKph:0.00} reward={s.MeanReward:0.00} pass={s.PassRate * 100f:0.0}% " +
           $"fullPass={s.FullPassRate * 100f:0.0}% coll/ep={s.CollisionsPerEpisode:0.00} rail/ep={s.GuardrailPerEpisode:0.00}";

    private static float[] FindCornerStarts(TrackRoute route)
    {
        var list = new List<float>();
        float last = -10000f;
        for (float s = 700f; s < route.Length - 800f; s += 25f)
        {
            if (s - last < 240f) continue;
            if (route.MaxCurvatureAhead(s, 115f, 12) >= 0.0055f)
            {
                list.Add(s);
                last = s;
            }
        }
        if (list.Count == 0) list.Add(route.Length * 0.25f);
        return list.ToArray();
    }

    private static Scenario BuildScenario(List<TrackEntry> tracks, VehicleDef[] egoDeck, int seed)
    {
        var rng = new Random(seed);
        int trackIndex = rng.Next(tracks.Count);
        TrackRoute route = tracks[trackIndex].Route;
        float startS;
        if (rng.NextDouble() < 0.55)
        {
            float[] seeds = tracks[trackIndex].CornerStarts;
            float cornerS = seeds[rng.Next(seeds.Length)];
            startS = cornerS - 65f - (float)rng.NextDouble() * 55f;
        }
        else
        {
            startS = 600f + (float)rng.NextDouble() * Mathf.Max(1000f, route.Length - 2400f);
        }
        if (!route.Closed)
            startS = Mathf.Clamp(startS, 600f, Mathf.Max(601f, route.Length - 2200f));
        else
            startS = route.WrapS(startS < 250f ? startS + 500f : startS);

        float routeLimit = Mathf.Max(2.4f, route.HalfWidth - 2.35f);
        float laneSpread = Mathf.Min(3.3f, routeLimit * 0.65f);
        float[] origins = { -laneSpread * 0.85f, 0f, laneSpread * 0.85f };
        float laneOrigin = origins[rng.Next(origins.Length)];
        float egoSpeed = 25f + (float)rng.NextDouble() * 28f;
        int rivalCount = rng.Next(2, 6);
        var lanes = new List<float> { -laneSpread, 0f, laneSpread }.OrderBy(_ => rng.Next()).ToList();
        var rivals = new RivalSpec[rivalCount];
        float gap = 10f + (float)rng.NextDouble() * 16f;
        for (int i = 0; i < rivalCount; i++)
        {
            float lane = lanes[i % lanes.Count] + (float)(rng.NextDouble() - 0.5) * 0.8f;
            float pace = 0.70f + (float)rng.NextDouble() * 0.26f;
            float wobbleAmp = rng.NextDouble() < 0.4f ? 0.3f + (float)rng.NextDouble() * 0.65f : 0f;
            float wobbleFreq = 0.4f + (float)rng.NextDouble() * 0.5f;
            rivals[i] = new RivalSpec(gap, lane, pace, wobbleAmp, wobbleFreq, rng.Next(GameData.Vehicles.Length));
            gap += 15f + (float)rng.NextDouble() * 22f;
        }
        VehicleDef egoVehicle = egoDeck[rng.Next(egoDeck.Length)];
        return new Scenario(trackIndex, startS, laneOrigin, egoSpeed, egoVehicle, rivals, tracks[trackIndex].Tuning);
    }

    private static void PlaceAt(VehiclePhysics car, TrackRoute route, float rawS, float lateral, float speed)
    {
        float s = route.WrapS(rawS);
        car.ResetAt(s, refuel: true, lateral);
        Vector3 tangent = car.Proj.Tangent;
        tangent.Y = 0f;
        tangent = tangent.Normalized();
        car.Yaw = Mathf.Atan2(tangent.X, tangent.Z);
        car.Velocity = tangent * speed;
    }

    private static float CurvatureAt(TrackRoute route, float rawS)
    {
        float s = route.WrapS(rawS);
        int idx = Mathf.Clamp(Mathf.RoundToInt(s / route.Ds), 0, route.Samples.Length - 1);
        return route.Samples[idx].Curvature;
    }

    private static Trajectory RunEpisode(AiOvertakePolicy policy, Scenario scenario, TrackEntry track,
        bool legacyBaseline = false, bool collectActionStats = false)
    {
        TrackRoute route = track.Route;
        AiStrategy strategy = AiStrategies.Get(AiStrategies.Attack).AdaptTo(scenario.Tuning);
        var ego = new VehiclePhysics(scenario.EgoVehicle, route) { TopSpeedScale = EgoTopSpeedScale };
        PlaceAt(ego, route, scenario.StartS, scenario.LaneOrigin, scenario.EgoSpeed);

        var rivals = new VehiclePhysics[scenario.Rivals.Length];
        var rivalProgress = new float[scenario.Rivals.Length];
        for (int i = 0; i < scenario.Rivals.Length; i++)
        {
            RivalSpec spec = scenario.Rivals[i];
            rivals[i] = new VehiclePhysics(GameData.Vehicles[spec.VehicleIndex % GameData.Vehicles.Length], route);
            PlaceAt(rivals[i], route, scenario.StartS + spec.Gap, spec.Lane, scenario.EgoSpeed * 0.78f);
        }

        var traj = new Trajectory
        {
            RivalCount = scenario.Rivals.Length,
            ActionCounts = collectActionStats ? new int[AiOvertakePolicy.ActionCount] : null,
        };
        var initialGaps = scenario.Rivals.Select(r => r.Gap).ToArray();
        var prevRivalS = scenario.Rivals.Select((_, i) => rivals[i].Proj.S).ToArray();
        var passed = new bool[scenario.Rivals.Length];
        var maxGain = new float[scenario.Rivals.Length];
        var collisionCooldown = new float[scenario.Rivals.Length];
        var neighbors = new List<AiTrafficNeighbor>(6);
        float egoProgress = 0f, prevEgoS = ego.Proj.S, trafficOffset = 0f, cornerSpeedSum = 0f, time = 0f;
        int cornerTicks = 0, prevGuardrailHits = ego.GuardrailHits;

        for (int tick = 0; tick < TotalTicks; tick++)
        {
            float routeLimit = Mathf.Max(2.4f, route.HalfWidth - 2.35f);
            neighbors.Clear();
            for (int i = 0; i < rivals.Length; i++)
                neighbors.Add(new AiTrafficNeighbor(initialGaps[i] + rivalProgress[i] - egoProgress,
                    rivals[i].Proj.Lateral, rivals[i].ForwardSpeed, i));

            float currentLateral = Mathf.Clamp(scenario.LaneOrigin + trafficOffset, -routeLimit, routeLimit);
            float curvature = route.MaxCurvatureAhead(ego.Proj.S, Mathf.Clamp(ego.ForwardSpeed * 2.2f, 48f, 165f), 16);
            float signedCurv = CurvatureAt(route, ego.Proj.S + Mathf.Clamp(ego.ForwardSpeed * 1.25f, 22f, 75f));
            int heldAction = AiOvertakePolicy.ActionSurgeIdx;
            if (!legacyBaseline)
            {
                float[] features = AiOvertakePolicy.ExtractFeatures(currentLateral, routeLimit,
                    ego.ForwardSpeed, neighbors, curvature, signedCurv);
                heldAction = policy.SelectAction(currentLateral, neighbors, features);
                if (traj.ActionCounts != null) traj.ActionCounts[heldAction]++;
            }

            AiTrafficDecision decision;
            if (legacyBaseline)
            {
                float legacyPace = 1f;
                string legacyAction = AiTrafficAdvisor.ActionClear;
                for (int i = 0; i < neighbors.Count; i++)
                {
                    var n = neighbors[i];
                    if (n.DeltaS > 1.5f && n.DeltaS < 46f && Mathf.Abs(n.Lateral - scenario.LaneOrigin) < 2.6f)
                    {
                        float followGap = 6f + ego.ForwardSpeed * 0.1f;
                        float desiredGap = 7.5f + ego.ForwardSpeed * 0.24f;
                        float prox = 1f - Mathf.Clamp((n.DeltaS - followGap) / Mathf.Max(1f, desiredGap - followGap), 0f, 1f);
                        legacyPace = Mathf.Lerp(0.98f, 0.84f, prox);
                        legacyAction = AiTrafficAdvisor.ActionFollow;
                        break;
                    }
                }
                decision = new AiTrafficDecision(0f, legacyPace, legacyAction);
            }
            else
            {
                decision = AiOvertakePolicy.BuildFromAction(heldAction, currentLateral, routeLimit,
                    ego.ForwardSpeed, neighbors, Dt, scenario.Tuning, curvature, signedCurv);
            }

            float targetLane;
            if (legacyBaseline)
            {
                trafficOffset = AiTrafficAdvisor.SmoothTrafficOffset(trafficOffset, decision, scenario.LaneOrigin, Dt, neighbors);
                targetLane = Mathf.Clamp(scenario.LaneOrigin + trafficOffset, -routeLimit, routeLimit);
            }
            else
            {
                trafficOffset = AiOvertakePolicy.NextTrafficOffset(trafficOffset, decision, Dt);
                targetLane = Mathf.Clamp(scenario.LaneOrigin + trafficOffset, -routeLimit, routeLimit);
            }

            DriveInput input;
            if (legacyBaseline)
            {
                float pace = Mathf.Clamp(strategy.SpeedScale * decision.PaceScale, 0.68f, 1.0f);
                input = ego.AutoPilot(pace, strategy.CornerAggression + decision.AggressionDelta, targetLane, planBraking: true);
                float curveAhead = route.MaxCurvatureAhead(ego.Proj.S, Mathf.Clamp(ego.ForwardSpeed * 2.8f, 56f, 240f), 16);
                input.Boost = ego.NitroReady && ego.ForwardSpeed > 16f &&
                              curveAhead <= 0.0036f * scenario.Tuning.StraightLimitScale &&
                              input.Brake == 0f && !ego.Offroad && decision.Action != AiTrafficAdvisor.ActionFollow;
            }
            else
            {
                input = AiOvertakePolicy.ComputeAttackDrive(ego, targetLane, decision, scenario.Tuning);
            }
            ego.Update(Dt, input);

            for (int i = 0; i < rivals.Length; i++)
            {
                RivalSpec spec = scenario.Rivals[i];
                float rivalLane = Mathf.Clamp(spec.Lane + Mathf.Sin(time * spec.WobbleFreq + i * 1.7f) * spec.WobbleAmp,
                    -routeLimit, routeLimit);
                DriveInput rInput = rivals[i].AutoPilot(spec.Pace, 1.35f, rivalLane, planBraking: true);
                rivals[i].Update(Dt, rInput);
            }

            float dEgo = ego.Proj.S - prevEgoS;
            if (dEgo < -route.Length * 0.5f) dEgo += route.Length;
            else if (dEgo > route.Length * 0.5f) dEgo -= route.Length;
            prevEgoS = ego.Proj.S;
            egoProgress += dEgo;

            float localK = Mathf.Abs(CurvatureAt(route, ego.Proj.S));
            if (localK >= CornerCurvatureThreshold)
            {
                cornerTicks++;
                cornerSpeedSum += Mathf.Max(0f, ego.ForwardSpeed);
            }

            for (int i = 0; i < rivals.Length; i++)
            {
                float ds = rivals[i].Proj.S - prevRivalS[i];
                if (ds < -route.Length * 0.5f) ds += route.Length;
                else if (ds > route.Length * 0.5f) ds -= route.Length;
                prevRivalS[i] = rivals[i].Proj.S;
                rivalProgress[i] += ds;

                float relativeGap = initialGaps[i] + rivalProgress[i] - egoProgress;
                float gain = -relativeGap + initialGaps[i];
                maxGain[i] = Mathf.Max(maxGain[i], gain);
                if (!passed[i] && maxGain[i] > initialGaps[i] + PassMargin)
                {
                    passed[i] = true;
                    traj.Passed++;
                }

                collisionCooldown[i] = Mathf.Max(0f, collisionCooldown[i] - Dt);
                if (VehiclePhysics.ResolveVehicleCollision(ego, rivals[i]) && collisionCooldown[i] <= 0f)
                {
                    // 只统计碰撞次数供观测，不施加任何奖励/适应度罚分（碰撞只通过物理掉速自然反馈）。
                    traj.Collisions++;
                    collisionCooldown[i] = 0.45f;
                }
            }

            if (ego.GuardrailHits > prevGuardrailHits)
            {
                traj.GuardrailHits += ego.GuardrailHits - prevGuardrailHits;
                prevGuardrailHits = ego.GuardrailHits;
            }
            time += Dt;
        }

        traj.MeanKph = egoProgress / (TotalTicks * Dt) * 3.6f;
        traj.CornerKph = cornerTicks >= 15 ? cornerSpeedSum / cornerTicks * 3.6f : traj.MeanKph;
        return traj;
    }

    private static EvalSummary Evaluate(AiOvertakePolicy policy, Scenario[] pool, List<TrackEntry> tracks,
        bool legacyBaseline = false)
    {
        float passSum = 0f, fullPass = 0f, collisions = 0f, guardrails = 0f, kphSum = 0f, cornerSum = 0f;
        var actionTotals = new int[AiOvertakePolicy.ActionCount];
        long actionCountSum = 0;
        // Preserve summation order across worker counts.
        var results = new Trajectory[pool.Length];
        Parallel.For(0, pool.Length, new ParallelOptions { MaxDegreeOfParallelism = Mathf.Clamp(System.Environment.ProcessorCount - 2, 2, 20) }, i =>
        {
            Scenario scenario = pool[i];
            results[i] = RunEpisode(policy, scenario, tracks[scenario.TrackIndex], legacyBaseline, collectActionStats: true);
        });
        foreach (Trajectory t in results)
        {
            passSum += t.Passed / (float)Mathf.Max(1, t.RivalCount);
            fullPass += t.Passed == t.RivalCount ? 1f : 0f;
            collisions += t.Collisions;
            guardrails += t.GuardrailHits;
            kphSum += t.MeanKph;
            cornerSum += t.CornerKph;
            if (t.ActionCounts != null)
            {
                for (int a = 0; a < actionTotals.Length; a++) actionTotals[a] += t.ActionCounts[a];
                actionCountSum += t.ActionCounts.Sum(x => (long)x);
            }
        }
        float meanKph = kphSum / pool.Length;
        float meanCornerKph = cornerSum / pool.Length;
        var share = new float[AiOvertakePolicy.ActionCount];
        for (int a = 0; a < share.Length; a++)
            share[a] = actionCountSum > 0 ? actionTotals[a] / (float)actionCountSum : 0f;
        return new EvalSummary(SpeedObjective(meanKph, meanCornerKph), passSum / pool.Length, fullPass / pool.Length,
            collisions / pool.Length, guardrails / pool.Length, meanKph, meanCornerKph, share);
    }
}
